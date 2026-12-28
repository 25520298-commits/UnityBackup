local nk = require("nakama")

local SYSTEM_USER_ID = "00000000-0000-0000-0000-000000000000"
local OUTBOX_COLLECTION = "failed_match_sync"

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

local GAME_BACKEND_URL = get_env_or_default("GAME_BACKEND_URL", "http://host.docker.internal:5259")
local INTERNAL_SYNC_KEY = get_env_or_default("INTERNAL_SYNC_KEY", "")

-- [Hàm tiện ích] Tính mã băm HMAC-SHA256 dạng chuỗi hex chữ thường (64 ký tự) để xác thực chữ ký từ GameBackend.
local function hmac_sha256_hex(input, key)
    local raw = nk.hmac_sha256_hash(input, key)
    return (string.gsub(raw, ".", function(c)
        return string.format("%02x", string.byte(c))
    end))
end

-- Startup self-test: verify Nakama HMAC-SHA256 hex output (64 lowercase hex chars)
assert(
    hmac_sha256_hex("The quick brown fox jumps over the lazy dog", "key")
        == "f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8",
    "HMAC-SHA256 self-test failed"
)

-- [Bảo mật] So sánh hai chuỗi theo thời gian hằng (constant-time) nhằm chống tấn công timing attack khi kiểm tra chữ ký.
local function constant_time_equals(a, b)
    if type(a) ~= "string" or type(b) ~= "string" or #a ~= #b then
        return false
    end
    local diff = 0
    for i = 1, #a do
        local ba = string.byte(a, i)
        local bb = string.byte(b, i)
        if ba ~= bb then
            diff = diff + 1
        end
    end
    return diff == 0
end

-- [Before Hook - Bảo mật] Chặn mọi yêu cầu đăng nhập trực tiếp từ Client vào Nakama (Device/Email/OAuth) bằng ServerKey.
local function before_block_direct_auth(context, payload)
    error("Direct client authentication is disabled. Please sign in via GameBackend.")
end

-- [Before Hook - Bảo mật] Xác minh chữ ký HMAC-SHA256 (backend_sig, backend_ts trong cửa sổ ±300s) từ GameBackend trước khi cấp Nakama session.
local function before_authenticate_custom_verify_backend(context, payload)
    local env = (type(context) == "table" and type(context.env) == "table") and context.env or {}
    local sync_key = (type(env.INTERNAL_SYNC_KEY) == "string" and env.INTERNAL_SYNC_KEY ~= "")
        and env.INTERNAL_SYNC_KEY or INTERNAL_SYNC_KEY

    if sync_key == "" then
        error("Server misconfigured: missing INTERNAL_SYNC_KEY")
    end

    if type(payload) ~= "table" or type(payload.account) ~= "table" then
        error("Forbidden: invalid AuthenticateCustom payload")
    end

    local custom_id = tostring(payload.account.id or "")
    local vars = type(payload.account.vars) == "table" and payload.account.vars or {}
    local backend_uid = tostring(vars.game_backend_user_id or "")
    local ts_str = tostring(vars.backend_ts or "")
    local ts = tonumber(ts_str)
    local sig = tostring(vars.backend_sig or "")

    if string.sub(custom_id, 1, 3) ~= "gb_" or ts == nil or math.abs(os.time() - ts) > 300 then
        error("Forbidden: AuthenticateCustom requires valid GameBackend signature")
    end

    local expected_sig = hmac_sha256_hex(string.format("%s|%s|%s", custom_id, backend_uid, ts_str), sync_key)
    if not constant_time_equals(sig, expected_sig) then
        error("Forbidden: AuthenticateCustom requires valid GameBackend signature")
    end

    -- Strip signature fields before Nakama embeds vars into session JWT
    vars.backend_sig = nil
    vars.backend_ts = nil
    return payload
end

-- Hàm lấy IP chuẩn của client từ context (hỗ trợ lọc trường hợp chuỗi IP qua proxy)
local function extract_client_ip(context)
    if type(context) ~= "table" then
        return "unknown"
    end
    local raw_ip = context.client_ip
    if type(raw_ip) ~= "string" or raw_ip == "" then
        return "unknown"
    end
    local first_ip = string.match(raw_ip, "^([^,%s]+)")
    return first_ip or raw_ip
end

-- [Hàm tiện ích] Giải mã payload JSON gửi vào RPC (hỗ trợ cả JSON bọc 1 lớp và JSON string bọc 2 lớp từ HTTP RPC).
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

-- [Bảo mật] Đảm bảo RPC chỉ được gọi từ Server-to-Server (http_key), từ chối nếu có context.user_id từ Client.
local function assert_server_only(context)
    if context ~= nil and context.user_id ~= nil and context.user_id ~= "" then
        error("Forbidden: server-to-server RPC only")
    end
end

-- [Kết nối Nakama -> GameBackend] Gửi HTTP POST nội bộ kèm header X-Server-Key tới ASP.NET Core GameBackend và parse JSON trả về.
local function send_to_game_backend(path, payload_table, timeout_ms)
    if INTERNAL_SYNC_KEY == "" then
        nk.logger_error("Thiếu biến môi trường INTERNAL_SYNC_KEY trong Nakama! Từ chối gọi GameBackend.")
        return nil, "Missing INTERNAL_SYNC_KEY"
    end

    local base_url = string.gsub(GAME_BACKEND_URL, "/+$", "")
    local url = base_url .. path
    local headers = {
        ["Content-Type"] = "application/json",
        ["X-Server-Key"] = INTERNAL_SYNC_KEY
    }
    local body = nk.json_encode(payload_table)

    local ok, code, _, resp_body = pcall(nk.http_request, url, "POST", headers, body, timeout_ms or 5000)
    if not ok then
        nk.logger_warn(string.format("Lỗi HTTP khi gọi GameBackend %s: %s", path, tostring(code)))
        return nil, tostring(code)
    end

    if type(code) ~= "number" or code < 200 or code >= 300 then
        nk.logger_warn(string.format("GameBackend %s trả về lỗi (%s): %s", path, tostring(code), tostring(resp_body)))
        return nil, string.format("HTTP %s: %s", tostring(code), tostring(resp_body))
    end

    local ok_json, decoded = pcall(nk.json_decode, resp_body)
    if not ok_json or type(decoded) ~= "table" then
        return nil, "Invalid JSON from GameBackend"
    end

    return decoded, nil
end

-- [Lưu trữ Nakama Storage] Ghi kết quả MMR trận gần nhất của từng người chơi vào collection player_progress để Client đọc được.
local function write_player_progress_records(players)
    if type(players) ~= "table" then
        return
    end
    local writes = {}
    for _, p in ipairs(players) do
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
        local ok_write, err_write = pcall(nk.storage_write, writes)
        if not ok_write then
            nk.logger_warn("Không thể ghi player_progress/last_match_result: " .. tostring(err_write))
        end
    end
end

-- ============================================================================
-- 0. After Hook: Tự động ghi nhận IP mỗi khi người chơi Authenticate thành công
-- ============================================================================
-- [After Hook - Audit] Ghi nhận địa chỉ IP & port đăng nhập gần nhất của người chơi vào collection security_audit.
local function after_authenticate_capture_ip(context, payload)
    local user_id = context.user_id
    if type(user_id) ~= "string" or user_id == "" then
        return
    end

    local client_ip = extract_client_ip(context)
    local client_port = tostring(context.client_port or "")

    nk.logger_info(string.format(
        "User %s xác thực thành công từ IP: %s (port=%s)",
        user_id, client_ip, client_port
    ))

    local ok_write, write_err = pcall(nk.storage_write, {
        {
            collection = "security_audit",
            key = "last_login_ip",
            user_id = user_id,
            value = {
                ip = client_ip,
                port = client_port,
                updatedAtUnix = os.time()
            },
            permission_read = 0,
            permission_write = 0
        }
    })

    if not ok_write then
        nk.logger_warn("Không thể ghi security_audit/last_login_ip: " .. tostring(write_err))
    end
end

-- ============================================================================
-- 1. Server -> Nakama: Nhận trạng thái tài khoản chuẩn từ GameBackend
-- ============================================================================
-- [RPC Server-Only] Nhận trạng thái IsActive/TokenVersion từ GameBackend; khóa tài khoản hoặc thu hồi phiên Nakama khi đổi mật khẩu/đăng xuất.
local function rpc_sync_account_status(context, payload)
    assert_server_only(context)

    local data = decode_payload(payload)
    local nakama_user_id = data.nakamaUserId
    if type(nakama_user_id) ~= "string" or nakama_user_id == "" then
        error("Missing nakamaUserId")
    end

    -- Đọc tokenVersion trước đó để phát hiện đổi mật khẩu / thu hồi phiên
    local prev_ver = nil
    local ok_read, existing_records = pcall(nk.storage_read, {
        {
            collection = "system_sync",
            key = "account_status",
            user_id = nakama_user_id
        }
    })
    if ok_read and type(existing_records) == "table" and #existing_records > 0 then
        local val = existing_records[1].value
        if type(val) == "table" and tonumber(val.tokenVersion) ~= nil then
            prev_ver = tonumber(val.tokenVersion)
        end
    end

    local new_ver = tonumber(data.tokenVersion) or 1
    local is_active = (data.isActive == true)

    nk.storage_write({
        {
            collection = "system_sync",
            key = "account_status",
            user_id = nakama_user_id,
            value = {
                gameBackendUserId = data.userId,
                isActive = is_active,
                tokenVersion = new_ver,
                syncedAtUtc = data.syncedAtUtc or ""
            },
            permission_read = 1,
            permission_write = 0
        }
    })

    if not is_active then
        pcall(nk.account_ban_id, nakama_user_id)
        pcall(nk.session_logout, nakama_user_id)
    else
        pcall(nk.account_unban_id, nakama_user_id)
        if data.revokeSessions == true or (prev_ver ~= nil and new_ver > prev_ver) then
            pcall(nk.session_logout, nakama_user_id)
        end
    end

    nk.logger_info(string.format(
        "Đã đồng bộ trạng thái từ GameBackend cho NakamaUser %s (isActive=%s, tokenVersion=%s, revoke=%s)",
        nakama_user_id, tostring(is_active), tostring(new_ver), tostring(data.revokeSessions)
    ))

    return nk.json_encode({
        synced = true,
        nakamaUserId = nakama_user_id
    })
end

-- ============================================================================
-- 2. Nakama -> Server -> Nakama: Xác minh trạng thái tài khoản & gửi kèm IP client
-- ============================================================================
-- [RPC Đồng bộ] Kéo trạng thái tài khoản mới nhất từ GameBackend (/api/internal/sync/verify-account) kèm IP client hiện tại.
local function rpc_pull_account_from_server(context, payload)
    local data = decode_payload(payload)
    local target_uid = context.user_id
    if (target_uid == nil or target_uid == "") and type(data.nakamaUserId) == "string" then
        target_uid = data.nakamaUserId
    end

    if type(target_uid) ~= "string" or target_uid == "" then
        error("Missing nakamaUserId")
    end

    local client_ip = extract_client_ip(context)

    local server_data, err = send_to_game_backend("/api/internal/sync/verify-account", {
        nakamaUserId = target_uid,
        clientIp = client_ip
    }, 5000)
    if err ~= nil then
        error("Sync from GameBackend failed: " .. tostring(err))
    end

    server_data.lastClientIp = client_ip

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

    if server_data.isActive == false then
        pcall(nk.account_ban_id, target_uid)
        pcall(nk.session_logout, target_uid)
    end

    return nk.json_encode(server_data)
end

-- ============================================================================
-- 3. Server-Only RPC: Đẩy kết quả trận sang GameBackend (chặn tuyệt đối Client)
-- ============================================================================
-- [RPC Server-Only] Đẩy kết quả trận đấu (kèm IdempotencyKey) sang GameBackend để ghi PostgreSQL và cập nhật MMR.
local function rpc_submit_match_to_server(context, payload)
    assert_server_only(context)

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
        gameMode = data.gameMode or "Ranked",
        mapName = data.mapName or "Arena01",
        startedAtUtc = data.startedAtUtc,
        endedAtUtc = data.endedAtUtc,
        players = data.players or {}
    }

    local server_result, err = send_to_game_backend("/api/internal/sync/match-result", sync_payload, 5000)
    if err ~= nil then
        error("GameBackend rejected match sync: " .. tostring(err))
    end

    write_player_progress_records(server_result.players)
    return nk.json_encode(server_result)
end

-- ============================================================================
-- 4. Server-Only RPC: Retry hàng đợi Outbox pending_match_results
-- ============================================================================
-- [RPC Server-Only - Outbox] Quét tối đa maxBatch trận đấu bị lỗi đồng bộ trước đó trong collection failed_match_sync và gửi lại sang GameBackend.
local function rpc_retry_pending_match_results(context, payload)
    assert_server_only(context)

    local data = decode_payload(payload)
    local max_batch = tonumber(data.maxBatch) or 20
    if max_batch < 1 then max_batch = 1 end
    if max_batch > 100 then max_batch = 100 end

    local ok_list, objects = pcall(nk.storage_list, SYSTEM_USER_ID, OUTBOX_COLLECTION, max_batch)
    if not ok_list or type(objects) ~= "table" then
        nk.logger_warn("Không thể đọc Outbox pending_match_results: " .. tostring(objects))
        return nk.json_encode({ processed = 0, succeeded = 0, failed = 0 })
    end

    local processed = 0
    local succeeded = 0
    local failed = 0

    for _, rec in ipairs(objects) do
        processed = processed + 1
        local val = type(rec.value) == "table" and rec.value or {}
        local match_payload = type(val.payload) == "table" and val.payload or val

        if type(match_payload.matchId) ~= "string" or match_payload.matchId == "" then
            pcall(nk.storage_delete, {
                { collection = OUTBOX_COLLECTION, key = rec.key, user_id = SYSTEM_USER_ID }
            })
        else
            local server_result, err = send_to_game_backend("/api/internal/sync/match-result", match_payload, 5000)
            if err == nil and type(server_result) == "table" then
                succeeded = succeeded + 1
                write_player_progress_records(server_result.players)
                pcall(nk.storage_delete, {
                    { collection = OUTBOX_COLLECTION, key = rec.key, user_id = SYSTEM_USER_ID }
                })
                nk.logger_info(string.format("Retry Outbox thành công cho trận %s", tostring(rec.key)))
            else
                failed = failed + 1
                pcall(nk.storage_write, {
                    {
                        collection = OUTBOX_COLLECTION,
                        key = rec.key,
                        user_id = SYSTEM_USER_ID,
                        value = {
                            payload = match_payload,
                            attempts = (tonumber(val.attempts) or 0) + 1,
                            lastError = tostring(err),
                            lastAttemptAtUnix = os.time(),
                            createdAtUnix = val.createdAtUnix or os.time()
                        },
                        permission_read = 0,
                        permission_write = 0
                    }
                })
            end
        end
    end

    return nk.json_encode({
        processed = processed,
        succeeded = succeeded,
        failed = failed
    })
end

-- ============================================================================
-- 5. Client -> Nakama: Đọc / khởi tạo trang bị mặc định của người chơi
-- ============================================================================
-- [RPC Client] Đọc trang bị mặc định của người chơi trong Nakama Storage; nếu chưa có thì khởi tạo bộ vũ khí khởi đầu.
local function rpc_get_loadout(context, payload)
    if type(context.user_id) ~= "string" or context.user_id == "" then
        error("Unauthorized: missing user_id")
    end

    local ok_read, records = pcall(nk.storage_read, {
        {
            collection = "player_data",
            key = "loadout",
            user_id = context.user_id
        }
    })
    if ok_read and type(records) == "table" and #records > 0 and type(records[1].value) == "table" then
        return nk.json_encode(records[1].value)
    end

    local default_loadout = {
        primaryWeapon = "AK47",
        secondaryWeapon = "Glock17",
        unlockedWeapons = { "AK47", "M4A1", "Glock17" }
    }

    pcall(nk.storage_write, {
        {
            collection = "player_data",
            key = "loadout",
            user_id = context.user_id,
            value = default_loadout,
            permission_read = 1,
            permission_write = 0
        }
    })

    return nk.json_encode(default_loadout)
end

-- ============================================================================
-- 6. Client -> Nakama: Tìm phòng fps_match phù hợp hoặc tạo phòng mới
-- ============================================================================
local ALLOWED_MODES = {
    ["1v1"] = "1v1",
    ["2v2"] = "2v2",
    deathmatch = "deathmatch",
    ffa = "FFA",
    tdm = "TDM",
    ranked = "Ranked"
}

local MODE_LIMITS = {
    ["1v1"] = { default_min = 2, max_players = 2, fixed_max = true },
    ["2v2"] = { default_min = 4, max_players = 4, fixed_max = true },
    deathmatch = { default_min = 2, max_players = 16, fixed_max = false },
    FFA = { default_min = 2, max_players = 16, fixed_max = false },
    TDM = { default_min = 4, max_players = 16, fixed_max = false },
    Ranked = { default_min = 2, max_players = 2, fixed_max = false }
}

-- [Matchmaking] Chuẩn hóa tên chế độ chơi hợp lệ (1v1, 2v2, deathmatch, TDM, FFA, Ranked), mặc định về "1v1".
local function sanitize_game_mode(raw)
    if type(raw) ~= "string" or raw == "" then
        return "1v1"
    end
    local lower = string.lower((raw:gsub("^%s+", ""):gsub("%s+$", "")))
    return ALLOWED_MODES[lower] or "1v1"
end

local PVP_MAP_POOL = { "Map1", "Map_DesertArena" }
local _random_seeded = false

-- [Matchmaking] Chọn ngẫu nhiên một bản đồ PvP trong danh sách PVP_MAP_POOL (Map1 hoặc Map_DesertArena).
local function pick_random_pvp_map()
    if not _random_seeded then
        math.randomseed(os.time())
        math.random()
        _random_seeded = true
    end
    return PVP_MAP_POOL[math.random(1, #PVP_MAP_POOL)]
end

-- [Matchmaking] Trích xuất tên bản đồ thực tế từ chuỗi JSON label của một phòng trận đang mở.
local function extract_map_from_label(lbl, fallback_map)
    if type(lbl) == "string" and lbl ~= "" then
        local ok, decoded = pcall(nk.json_decode, lbl)
        if ok and type(decoded) == "table" and type(decoded.map) == "string" and decoded.map ~= "" then
            return decoded.map
        end
    end
    return fallback_map
end

-- [Matchmaking] Kiểm tra và lọc tên bản đồ hợp lệ (chống ký tự lạ / vượt quá 32 ký tự), mặc định "Random".
local function sanitize_map_name(raw)
    if type(raw) ~= "string" or raw == "" then
        return "Random"
    end
    local lower = string.lower(raw)
    if lower == "random" or lower == "any" then
        return "Random"
    end
    local clean = string.match(raw, "^([%w_%-]+)$")
    if clean == nil or #clean > 32 then
        return "Random"
    end
    return clean
end

local MATCH_RPC_COOLDOWN_SEC = 3
local MAX_CONCURRENT_MATCHES = 80
local RATE_LIMIT_COLLECTION = "rate_limit"

-- [Chống spam Matchmaking] Giới hạn mỗi người chơi chỉ được gọi RPC tìm trận tối đa 1 lần mỗi 3 giây.
local function enforce_match_rpc_rate_limit(user_id)
    local now = os.time()
    local ok_read, records = pcall(nk.storage_read, {
        {
            collection = RATE_LIMIT_COLLECTION,
            key = "find_match",
            user_id = user_id
        }
    })
    if ok_read and type(records) == "table" and #records > 0 and type(records[1].value) == "table" then
        local last_ts = tonumber(records[1].value.lastRequestUnix) or 0
        local elapsed = now - last_ts
        if elapsed < MATCH_RPC_COOLDOWN_SEC then
            local wait_sec = MATCH_RPC_COOLDOWN_SEC - elapsed
            error(string.format("Rate limited: vui lòng đợi %ds trước khi tìm trận lại", wait_sec))
        end
    end

    pcall(nk.storage_write, {
        {
            collection = RATE_LIMIT_COLLECTION,
            key = "find_match",
            user_id = user_id,
            value = { lastRequestUnix = now },
            permission_read = 0,
            permission_write = 0
        }
    })
end

-- [RPC Client - Matchmaking] Tìm phòng đang mở khớp chế độ (1v1 = 2P, 2v2 = 4P) hoặc tạo phòng fps_match mới (có tách biệt Solo Test 1P & giới hạn 30 phòng).
local function rpc_find_or_create_fps_match(context, payload)
    if type(context.user_id) ~= "string" or context.user_id == "" then
        error("Unauthorized: missing user_id")
    end

    enforce_match_rpc_rate_limit(context.user_id)

    local data = decode_payload(payload)
    local game_mode = sanitize_game_mode(data.mode or data.gameMode)
    local requested_map = sanitize_map_name(data.mapName)
    local wants_random = (requested_map == "Random")

    local cfg = MODE_LIMITS[game_mode] or { default_min = 2, max_players = 16, fixed_max = false }
    local max_players = cfg.fixed_max and cfg.max_players or (tonumber(data.maxPlayers) or cfg.max_players)
    if max_players < 2 then max_players = 2 end
    if max_players > 16 then max_players = 16 end

    local requested_min = tonumber(data.minPlayers)
    local min_players
    if requested_min == 1 then
        -- Cho phép Solo Test (1P) trên bất kỳ mode nào (1v1 / 2v2 / deathmatch)
        min_players = 1
    elseif cfg.fixed_max then
        min_players = cfg.default_min
    else
        min_players = requested_min or cfg.default_min
    end
    if min_players < 1 then min_players = 1 end
    if min_players > max_players then min_players = max_players end

    if min_players >= 2 then
        local query = string.format("+label.open:T +label.mode:%s", game_mode)
        local matches = nk.match_list(10, true, nil, 1, max_players - 1, query)
        if type(matches) == "table" and #matches > 0 then
            -- Không ghép chung vào phòng Solo Test (minPlayers = 1) hoặc phòng khác sức chứa; trả đúng map thực tế
            local fallback_match = nil
            for _, m in ipairs(matches) do
                local lbl = type(m.label) == "string" and m.label or ""
                local ok_lbl, dec_lbl = pcall(nk.json_decode, lbl)
                local lbl_min = (ok_lbl and type(dec_lbl) == "table") and tonumber(dec_lbl.minPlayers) or 2
                local lbl_max = (ok_lbl and type(dec_lbl) == "table") and tonumber(dec_lbl.maxPlayers) or max_players
                if lbl_min ~= 1 and lbl_max == max_players then
                    local actual_map = extract_map_from_label(lbl, "Map1")
                    if wants_random or actual_map == requested_map then
                        return nk.json_encode({
                            matchId = m.match_id,
                            mode = game_mode,
                            gameMode = game_mode,
                            mapName = actual_map,
                            minPlayers = min_players,
                            maxPlayers = max_players
                        })
                    end
                    if fallback_match == nil then
                        fallback_match = { match = m, map = actual_map }
                    end
                end
            end

            if fallback_match ~= nil then
                return nk.json_encode({
                    matchId = fallback_match.match.match_id,
                    mode = game_mode,
                    gameMode = game_mode,
                    mapName = fallback_match.map,
                    minPlayers = min_players,
                    maxPlayers = max_players
                })
            end
        end
    end

    -- Giới hạn tổng số phòng đang hoạt động để bảo vệ CPU/RAM server
    local active_matches = nk.match_list(MAX_CONCURRENT_MATCHES, true, nil, 0, 16, nil)
    if type(active_matches) == "table" and #active_matches >= MAX_CONCURRENT_MATCHES then
        error("Server đang đạt giới hạn phòng đấu đồng thời, vui lòng thử lại sau ít giây")
    end

    local chosen_map = wants_random and pick_random_pvp_map() or requested_map

    local new_match_id = nk.match_create("fps_match", {
        mode = game_mode,
        gameMode = game_mode,
        mapName = chosen_map,
        maxPlayers = max_players,
        minPlayers = min_players
    })
    nk.logger_info(string.format("Created fps_match %s -> mode=%s, map=%s, minPlayers=%d",
        tostring(new_match_id), game_mode, chosen_map, min_players))

    return nk.json_encode({
        matchId = new_match_id,
        mode = game_mode,
        gameMode = game_mode,
        mapName = chosen_map,
        minPlayers = min_players,
        maxPlayers = max_players
    })
end

-- Đăng ký các RPC
nk.register_rpc(rpc_sync_account_status, "sync_account_status")
nk.register_rpc(rpc_pull_account_from_server, "pull_account_from_server")
nk.register_rpc(rpc_submit_match_to_server, "submit_match_to_server")
nk.register_rpc(rpc_retry_pending_match_results, "retry_pending_match_results")
nk.register_rpc(rpc_get_loadout, "get_loadout")
nk.register_rpc(rpc_find_or_create_fps_match, "find_or_create_fps_match")
nk.register_rpc(rpc_find_or_create_fps_match, "find_or_create_match")

-- Đăng ký Before Hook chặn client đăng nhập trực tiếp Nakama bằng ServerKey
nk.register_req_before(before_block_direct_auth, "AuthenticateDevice")
nk.register_req_before(before_block_direct_auth, "AuthenticateEmail")
nk.register_req_before(before_block_direct_auth, "AuthenticateGoogle")
nk.register_req_before(before_block_direct_auth, "AuthenticateApple")
nk.register_req_before(before_block_direct_auth, "AuthenticateFacebook")
nk.register_req_before(before_block_direct_auth, "AuthenticateSteam")
nk.register_req_before(before_authenticate_custom_verify_backend, "AuthenticateCustom")

-- Đăng ký After Hook bắt IP khi đăng nhập
nk.register_req_after(after_authenticate_capture_ip, "AuthenticateEmail")
nk.register_req_after(after_authenticate_capture_ip, "AuthenticateCustom")
nk.register_req_after(after_authenticate_capture_ip, "AuthenticateDevice")

nk.logger_info(string.format("sync_bridge.lua loaded -> GAME_BACKEND_URL=%s, hasSyncKey=%s",
    GAME_BACKEND_URL, tostring(INTERNAL_SYNC_KEY ~= "")))
