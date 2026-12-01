local nk = require("nakama")

-- Trong Nakama Lua runtime, hàm os.getenv bị khóa vì lý do bảo mật nên pcall(os.getenv, key) luôn lỗi.
-- Phải đọc biến môi trường Docker thông qua nk.get_context().env.
local function get_env_or_default(key, default_val)
    local ok, ctx = pcall(nk.get_context)
    if ok and type(ctx) == "table" and type(ctx.env) == "table" then
        local val = ctx.env[key]
        if type(val) == "string" and val ~= "" then
            return val
        end
    end
    return default_val
end

-- Mặc định trỏ về host.docker.internal:5259 khi chạy local cùng Docker;
-- nếu set biến môi trường GAME_BACKEND_URL trong docker-compose.yml thì sẽ tự động ưu tiên biến đó.
local GAME_BACKEND_URL = get_env_or_default("GAME_BACKEND_URL", "http://host.docker.internal:5259")
local INTERNAL_SYNC_KEY = get_env_or_default("INTERNAL_SYNC_KEY", "meowbelsieubelsieungu")

local function decode_payload(payload)
    if payload == nil or payload == "" then
        return {}
    end
    local ok, decoded = pcall(nk.json_decode, payload)
    if not ok or decoded == nil then
        return {}
    end
    if type(decoded) == "string" then
        local ok2, decoded2 = pcall(nk.json_decode, decoded)
        if ok2 and type(decoded2) == "table" then
            return decoded2
        end
        return {}
    end
    if type(decoded) == "table" then
        return decoded
    end
    return {}
end

local function send_to_game_backend(path, payload_table)
    if INTERNAL_SYNC_KEY == "" then
        nk.logger_error("Thiếu biến môi trường INTERNAL_SYNC_KEY trong Nakama!")
        return nil, "Missing INTERNAL_SYNC_KEY"
    end

    local base_url = string.gsub(GAME_BACKEND_URL, "/+$", "")
    local url = base_url .. path
    local headers = {
        ["Content-Type"] = "application/json",
        ["X-Server-Key"] = INTERNAL_SYNC_KEY
    }
    local body = nk.json_encode(payload_table)

    local ok, code, _, resp_body = pcall(nk.http_request, url, "POST", headers, body, 10000)
    if not ok then
        nk.logger_warn(string.format("Lỗi HTTP khi gọi GameBackend %s: %s", path, tostring(code)))
        return nil, tostring(code)
    end

    if type(code) ~= "number" or code < 200 or code >= 300 then
        nk.logger_warn(string.format("GameBackend %s trả về lỗi (%s): %s", path, tostring(code), tostring(resp_body)))
        return nil, tostring(resp_body)
    end

    local ok_json, decoded = pcall(nk.json_decode, resp_body)
    if not ok_json or type(decoded) ~= "table" then
        return nil, "Invalid JSON from GameBackend"
    end

    return decoded, nil
end

-- 1. Server -> Nakama: Nhận trạng thái tài khoản chuẩn từ GameBackend
local function rpc_sync_account_status(context, payload)
    if context.user_id ~= nil and context.user_id ~= "" then
        error("Forbidden: server-to-server RPC only")
    end

    local data = decode_payload(payload)
    local nakama_user_id = data.nakamaUserId
    if type(nakama_user_id) ~= "string" or nakama_user_id == "" then
        error("Missing nakamaUserId")
    end

    nk.storage_write({
        {
            collection = "system_sync",
            key = "account_status",
            user_id = nakama_user_id,
            value = {
                gameBackendUserId = data.userId,
                isActive = data.isActive == true,
                tokenVersion = data.tokenVersion or 1,
                syncedAtUtc = data.syncedAtUtc or ""
            },
            permission_read = 1,
            permission_write = 0
        }
    })

    if data.isActive == false then
        pcall(nk.account_ban_id, nakama_user_id)
    else
        pcall(nk.account_unban_id, nakama_user_id)
    end

    nk.logger_info(string.format(
        "Đã đồng bộ trạng thái từ GameBackend cho NakamaUser %s (isActive=%s, tokenVersion=%s)",
        nakama_user_id, tostring(data.isActive), tostring(data.tokenVersion)
    ))

    return nk.json_encode({
        synced = true,
        nakamaUserId = nakama_user_id
    })
end

-- 2. Nakama -> Server -> Nakama: Xác minh trạng thái tài khoản từ GameBackend
local function rpc_pull_account_from_server(context, payload)
    local data = decode_payload(payload)
    local target_uid = context.user_id
    if (target_uid == nil or target_uid == "") and type(data.nakamaUserId) == "string" then
        target_uid = data.nakamaUserId
    end

    if type(target_uid) ~= "string" or target_uid == "" then
        error("Missing nakamaUserId")
    end

    local server_data, err = send_to_game_backend("/api/internal/sync/verify-account", {
        nakamaUserId = target_uid
    })
    if err ~= nil then
        error("Sync from GameBackend failed: " .. tostring(err))
    end

    nk.storage_write({
        {
            collection = "system_sync",
            key = "account_status",
            user_id = target_uid,
            value = server_data,
            permission_read = 1,
            permission_write = 0
        }
    })

    return nk.json_encode(server_data)
end

-- 3. Nakama -> Server -> Nakama: Đẩy kết quả trận sang GameBackend để xử lý chính & đồng bộ ngược lại
local function rpc_submit_match_to_server(context, payload)
    local data = decode_payload(payload)
    if type(data.matchId) ~= "string" or data.matchId == "" then
        error("Missing matchId")
    end

    local idempotency_key = data.idempotencyKey
    if type(idempotency_key) ~= "string" or idempotency_key == "" then
        idempotency_key = "match_" .. data.matchId
    end

    local sync_payload = {
        idempotencyKey = idempotency_key,
        matchId = data.matchId,
        players = data.players or {}
    }

    local server_result, err = send_to_game_backend("/api/internal/sync/match-result", sync_payload)
    if err ~= nil then
        error("GameBackend rejected match sync: " .. tostring(err))
    end

    if type(server_result.players) == "table" then
        local writes = {}
        for _, p in ipairs(server_result.players) do
            if type(p) == "table" and type(p.nakamaUserId) == "string" and p.nakamaUserId ~= "" then
                table.insert(writes, {
                    collection = "player_progress",
                    key = "last_match_result",
                    user_id = p.nakamaUserId,
                    value = p,
                    permission_read = 1,
                    permission_write = 0
                })
            end
        end
        if #writes > 0 then
            nk.storage_write(writes)
        end
    end

    return nk.json_encode(server_result)
end

nk.register_rpc(rpc_sync_account_status, "sync_account_status")
nk.register_rpc(rpc_pull_account_from_server, "pull_account_from_server")
nk.register_rpc(rpc_submit_match_to_server, "submit_match_to_server")

nk.logger_info(string.format("sync_bridge.lua loaded -> GAME_BACKEND_URL=%s", GAME_BACKEND_URL))