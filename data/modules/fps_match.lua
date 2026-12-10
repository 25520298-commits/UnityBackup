local nk = require("nakama")

-- ============================================================================
-- OpCode Contract (Thống nhất 1..8 với Unity NakamaManager & NakamaMatchSync)
-- ============================================================================
local OP_MOVE         = 1
local OP_SHOOT        = 2
local OP_DAMAGE       = 3
local OP_RESPAWN      = 4
local OP_ENDED        = 5
local OP_STATE_SYNC   = 6
local OP_PLAYER_READY = 7
local OP_CHAT         = 8

local CHAT_COOLDOWN_TICKS = 16  -- ~0.8s ở 20 TPS để chống spam chat
local CHAT_MAX_LENGTH     = 160

-- ============================================================================
-- Match Phases & Constants
-- ============================================================================
local PHASE_WAITING     = "Waiting"
local PHASE_COUNTDOWN   = "Countdown"
local PHASE_IN_PROGRESS = "InProgress"
local PHASE_ENDED       = "Ended"

local TICK_RATE               = 20
local MAX_PLAYERS             = 16
local MAX_KILLS_TO_WIN        = 10
local TDM_SCORE_TO_WIN        = 25
local COUNTDOWN_TICKS         = 5 * TICK_RATE    -- 5 giây chuẩn bị
local MATCH_DURATION_TICKS    = 300 * TICK_RATE  -- 5 phút thi đấu
local END_GRACE_TICKS         = 3 * TICK_RATE    -- 3 giây giữ phòng sau OP_ENDED để client kịp nhận
local EMPTY_IN_PROGRESS_TICKS = 15 * TICK_RATE   -- 15 giây chờ reconnect nếu phòng trống giữa trận
local EMPTY_WAITING_TICKS     = 60 * TICK_RATE   -- 60 giây chờ người chơi trong sảnh chờ
local RESPAWN_TICKS           = 3 * TICK_RATE    -- 3 giây hồi sinh
local SPAWN_SHIELD_TICKS      = 2 * TICK_RATE    -- 2 giây bất tử sau hồi sinh
local LATE_JOIN_CUTOFF_TICKS  = 60 * TICK_RATE   -- Khóa join khi trận còn <= 60 giây

local SYSTEM_USER_ID    = "00000000-0000-0000-0000-000000000000"
local OUTBOX_COLLECTION = "failed_match_sync"

-- Giới hạn chống gian lận di chuyển
local MAP_MIN_X, MAP_MAX_X = -120, 120
local MAP_MIN_Y, MAP_MAX_Y = -10, 60
local MAP_MIN_Z, MAP_MAX_Z = -120, 120
local MAX_MOVE_SPEED = 48.0        -- m/s (runSpeed = 40 với nhân vật 5x + buffer)
local TELEPORT_TOLERANCE = 8.0     -- dung sai cho jitter mạng mỗi gói

-- Bảng vũ khí chuẩn phía Server (không tin sát thương client gửi lên)
local WEAPONS = {
    rifle   = { baseDamage = 25, headshotMultiplier = 2.0, minIntervalTicks = 2, maxRange = 120 },
    smg     = { baseDamage = 18, headshotMultiplier = 1.8, minIntervalTicks = 1, maxRange = 75  },
    pistol  = { baseDamage = 20, headshotMultiplier = 2.0, minIntervalTicks = 3, maxRange = 80  },
    sniper  = { baseDamage = 70, headshotMultiplier = 1.5, minIntervalTicks = 15, maxRange = 250 },
    shotgun = { baseDamage = 45, headshotMultiplier = 1.5, minIntervalTicks = 10, maxRange = 35  }
}

-- Điểm Spawn an toàn theo từng Map & Team
local MAP_SPAWN_POINTS = {
    Map1 = {
        Solo = {
            { x = -18, y = 1, z = -18, ry = 45  },
            { x =  18, y = 1, z = -18, ry = 315 },
            { x =  18, y = 1, z =  18, ry = 225 },
            { x = -18, y = 1, z =  18, ry = 135 },
            { x =   0, y = 1, z = -24, ry = 0   },
            { x =  24, y = 1, z =   0, ry = 270 },
            { x =   0, y = 1, z =  24, ry = 180 },
            { x = -24, y = 1, z =   0, ry = 90  }
        },
        Red = {
            { x = -22, y = 1, z = -12, ry = 90 },
            { x = -22, y = 1, z =   0, ry = 90 },
            { x = -22, y = 1, z =  12, ry = 90 },
            { x = -16, y = 1, z =  -6, ry = 90 }
        },
        Blue = {
            { x =  22, y = 1, z = -12, ry = 270 },
            { x =  22, y = 1, z =   0, ry = 270 },
            { x =  22, y = 1, z =  12, ry = 270 },
            { x =  16, y = 1, z =   6, ry = 270 }
        }
    },
    Map_DesertArena = {
        Solo = {
            { x = -18, y = 1, z = -18, ry = 45  },
            { x =  18, y = 1, z = -18, ry = 315 },
            { x =  18, y = 1, z =  18, ry = 225 },
            { x = -18, y = 1, z =  18, ry = 135 },
            { x =   0, y = 1, z = -24, ry = 0   },
            { x =  24, y = 1, z =   0, ry = 270 },
            { x =   0, y = 1, z =  24, ry = 180 },
            { x = -24, y = 1, z =   0, ry = 90  }
        },
        Red = {
            { x = -22, y = 1, z = -12, ry = 90 },
            { x = -22, y = 1, z =   0, ry = 90 },
            { x = -22, y = 1, z =  12, ry = 90 },
            { x = -16, y = 1, z =  -6, ry = 90 }
        },
        Blue = {
            { x =  22, y = 1, z = -12, ry = 270 },
            { x =  22, y = 1, z =   0, ry = 270 },
            { x =  22, y = 1, z =  12, ry = 270 },
            { x =  16, y = 1, z =   6, ry = 270 }
        }
    },
    Arena01 = {
        Solo = {
            { x = -18, y = 1, z = -18, ry = 45  },
            { x =  18, y = 1, z = -18, ry = 315 },
            { x =  18, y = 1, z =  18, ry = 225 },
            { x = -18, y = 1, z =  18, ry = 135 },
            { x =   0, y = 1, z = -24, ry = 0   },
            { x =  24, y = 1, z =   0, ry = 270 },
            { x =   0, y = 1, z =  24, ry = 180 },
            { x = -24, y = 1, z =   0, ry = 90  }
        },
        Red = {
            { x = -22, y = 1, z = -12, ry = 90 },
            { x = -22, y = 1, z =   0, ry = 90 },
            { x = -22, y = 1, z =  12, ry = 90 },
            { x = -16, y = 1, z =  -6, ry = 90 }
        },
        Blue = {
            { x =  22, y = 1, z = -12, ry = 270 },
            { x =  22, y = 1, z =   0, ry = 270 },
            { x =  22, y = 1, z =  12, ry = 270 },
            { x =  16, y = 1, z =   6, ry = 270 }
        }
    }
}

math.randomseed(os.time())

local function get_env(key, default_val)
    local ok, ctx = pcall(nk.get_context)
    if ok and type(ctx) == "table" and type(ctx.env) == "table" then
        local v = ctx.env[key]
        if type(v) == "string" and v ~= "" then return v end
    end
    return default_val
end

local GAME_BACKEND_URL = get_env("GAME_BACKEND_URL", "http://host.docker.internal:5259")
local INTERNAL_SYNC_KEY = get_env("INTERNAL_SYNC_KEY", "")

local function is_finite_number(v)
    return type(v) == "number" and v == v and v ~= math.huge and v ~= -math.huge
end

local function clamp(v, min_v, max_v)
    if v < min_v then return min_v end
    if v > max_v then return max_v end
    return v
end

local function count_table_keys(tbl)
    local n = 0
    for _ in pairs(tbl) do n = n + 1 end
    return n
end

local function distance_3d(a, b)
    local dx = (a.x or 0) - (b.x or 0)
    local dy = (a.y or 0) - (b.y or 0)
    local dz = (a.z or 0) - (b.z or 0)
    return math.sqrt(dx * dx + dy * dy + dz * dz)
end

local function is_team_mode(game_mode)
    return game_mode == "TDM"
end

local function assign_team(state)
    if not is_team_mode(state.game_mode) then
        return "Solo"
    end
    local red_count, blue_count = 0, 0
    for uid, _ in pairs(state.presences) do
        local p = state.players[uid]
        if p ~= nil then
            if p.team == "Red" then red_count = red_count + 1
            elseif p.team == "Blue" then blue_count = blue_count + 1 end
        end
    end
    return (red_count <= blue_count) and "Red" or "Blue"
end

local function pick_safe_spawn(state, team, exclude_uid)
    local map_spawns = MAP_SPAWN_POINTS[state.map_name] or MAP_SPAWN_POINTS.Map1
    local candidates = map_spawns[team] or map_spawns.Solo

    local best_idx = 1
    local best_pt = candidates[1]
    local best_min_dist = -1

    for i, pt in ipairs(candidates) do
        local min_enemy_dist = 999999
        for uid, pl in pairs(state.players) do
            if uid ~= exclude_uid and state.presences[uid] ~= nil and pl.hp > 0 then
                if team == "Solo" or pl.team ~= team then
                    local d = distance_3d(pt, pl.pos)
                    if d < min_enemy_dist then
                        min_enemy_dist = d
                    end
                end
            end
        end
        if min_enemy_dist > best_min_dist then
            best_min_dist = min_enemy_dist
            best_pt = pt
            best_idx = i
        end
    end

    return {
        x = best_pt.x,
        y = best_pt.y,
        z = best_pt.z,
        qx = 0, qy = 0, qz = 0, qw = 1,
        vx = 0, vy = 0, vz = 0,
        ry = best_pt.ry or 0,
        spawnIndex = best_idx - 1
    }
end

local function build_match_label(state)
    local online_count = count_table_keys(state.presences)
    local can_join = false
    if state.phase ~= PHASE_ENDED and online_count < state.max_players then
        if state.phase == PHASE_WAITING or state.phase == PHASE_COUNTDOWN then
            can_join = true
        elseif state.phase == PHASE_IN_PROGRESS and state.ticks_remaining > LATE_JOIN_CUTOFF_TICKS then
            can_join = true
        end
    end

    return nk.json_encode({
        open = can_join,
        mode = state.game_mode,
        map = state.map_name,
        phase = state.phase,
        players = online_count,
        minPlayers = state.min_players,
        maxPlayers = state.max_players
    })
end

local function update_label(dispatcher, state)
    pcall(dispatcher.match_label_update, build_match_label(state))
end

local function build_players_snapshot(state)
    local list = {}
    for uid, p in pairs(state.players) do
        table.insert(list, {
            userId = uid,
            username = p.username,
            team = p.team,
            hp = p.hp,
            kills = p.kills,
            deaths = p.deaths,
            assists = p.assists,
            score = (p.kills * 100) + (p.assists * 25),
            isOnline = (state.presences[uid] ~= nil),
            isReady = (p.ready == true),
            pos = p.pos
        })
    end
    return list
end

local function broadcast_match_state(dispatcher, state, targets)
    local payload = nk.json_encode({
        phase = state.phase,
        gameMode = state.game_mode,
        mapName = state.map_name,
        minPlayers = state.min_players,
        maxPlayers = state.max_players,
        ticksRemaining = state.ticks_remaining,
        countdownTicks = state.countdown_ticks,
        teamScores = state.team_scores,
        players = build_players_snapshot(state)
    })
    dispatcher.broadcast_message(OP_STATE_SYNC, payload, targets)
end

local function sort_scoreboard_comparator(a, b)
    if a.kills ~= b.kills then return a.kills > b.kills end
    if a.deaths ~= b.deaths then return a.deaths < b.deaths end
    if a.assists ~= b.assists then return a.assists > b.assists end
    if a.score ~= b.score then return a.score > b.score end
    return tostring(a.nakamaUserId) < tostring(b.nakamaUserId)
end

local function has_match_activity(state)
    for _, pl in pairs(state.players) do
        if pl.kills > 0 or pl.deaths > 0 then
            return true
        end
    end
    return false
end

-- ============================================================================
-- Outbox + Sync kết quả trận đấu sang ASP.NET Core GameBackend
-- ============================================================================
local function save_and_push_match_result(match_id, state)
    if state.result_synced or state.result_saved then
        return state.last_winner_uid, state.last_scoreboard, state.result_synced, state.last_mmr_results
    end

    local scoreboard = {}
    for uid, p in pairs(state.players) do
        table.insert(scoreboard, {
            nakamaUserId = uid,
            username = p.username,
            team = p.team or "Solo",
            kills = p.kills,
            deaths = p.deaths,
            assists = p.assists,
            score = (p.kills * 100) + (p.assists * 25),
            isWinner = false
        })
    end

    if #scoreboard == 0 then
        return nil, {}, false, nil
    end

    table.sort(scoreboard, sort_scoreboard_comparator)

    local winner_uid = nil
    if is_team_mode(state.game_mode) then
        local red_s = state.team_scores.Red or 0
        local blue_s = state.team_scores.Blue or 0
        local winning_team = nil
        if red_s > blue_s then
            winning_team = "Red"
        elseif blue_s > red_s then
            winning_team = "Blue"
        end
        if winning_team ~= nil then
            for _, item in ipairs(scoreboard) do
                if item.team == winning_team then
                    item.isWinner = true
                    if winner_uid == nil then
                        winner_uid = item.nakamaUserId
                    end
                end
            end
        end
    else
        if scoreboard[1].kills > 0 then
            scoreboard[1].isWinner = true
            winner_uid = scoreboard[1].nakamaUserId
        end
    end

    local players_payload = {}
    for _, item in ipairs(scoreboard) do
        table.insert(players_payload, {
            nakamaUserId = item.nakamaUserId,
            team = item.team,
            kills = item.kills,
            deaths = item.deaths,
            assists = item.assists,
            score = item.score,
            isWinner = item.isWinner
        })
    end

    local sync_payload = {
        idempotencyKey = "match_" .. match_id,
        matchId = match_id,
        gameMode = state.game_mode,
        mapName = state.map_name,
        startedAtUtc = state.started_at_utc,
        endedAtUtc = os.date("!%Y-%m-%dT%H:%M:%SZ"),
        players = players_payload
    }

    -- 1. Luôn lưu Outbox trước khi gọi HTTP để không bao giờ mất trận khi GameBackend tắt/timeout
    local ok_outbox, outbox_err = pcall(nk.storage_write, {
        {
            collection = OUTBOX_COLLECTION,
            key = match_id,
            user_id = SYSTEM_USER_ID,
            value = {
                payload = sync_payload,
                attempts = 0,
                createdAtUnix = os.time()
            },
            permission_read = 0,
            permission_write = 0
        }
    })
    if not ok_outbox then
        nk.logger_error(string.format("Lỗi ghi Outbox cho trận %s: %s", match_id, tostring(outbox_err)))
    else
        state.result_saved = true
    end

    -- 2. Gọi HTTP đồng bộ sang GameBackend (timeout ngắn 4000ms tránh block match_loop quá lâu)
    local mmr_results = nil
    if INTERNAL_SYNC_KEY == "" then
        nk.logger_error("Thiếu INTERNAL_SYNC_KEY; kết quả trận " .. match_id .. " đã được giữ trong Outbox.")
    else
        local url = string.gsub(GAME_BACKEND_URL, "/+$", "") .. "/api/internal/sync/match-result"
        local headers = {
            ["Content-Type"] = "application/json",
            ["X-Server-Key"] = INTERNAL_SYNC_KEY
        }
        local body = nk.json_encode(sync_payload)

        local ok, code, _, resp = pcall(nk.http_request, url, "POST", headers, body, 4000)
        if ok and type(code) == "number" and code >= 200 and code < 300 then
            state.result_synced = true
            local ok_json, decoded = pcall(nk.json_decode, resp)
            if ok_json and type(decoded) == "table" and type(decoded.players) == "table" then
                mmr_results = decoded.players
                local writes = {}
                for _, p in ipairs(mmr_results) do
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
                    pcall(nk.storage_write, writes)
                end
            end

            -- Đã đồng bộ thành công vào PostgreSQL -> xóa khỏi Outbox
            pcall(nk.storage_delete, {
                { collection = OUTBOX_COLLECTION, key = match_id, user_id = SYSTEM_USER_ID }
            })
            nk.logger_info(string.format("Đã đồng bộ trận %s sang PostgreSQL thành công!", match_id))
        else
            nk.logger_warn(string.format("GameBackend tạm không phản hồi khi đẩy trận %s (%s). Đã lưu Outbox để retry.",
                match_id, tostring(code)))
        end
    end

    state.last_winner_uid = winner_uid
    state.last_scoreboard = scoreboard
    state.last_mmr_results = mmr_results
    return winner_uid, scoreboard, state.result_synced, mmr_results
end

local function transition_to_ended(context, dispatcher, state)
    if state.phase == PHASE_ENDED then
        return
    end
    state.phase = PHASE_ENDED
    state.post_match_ticks = END_GRACE_TICKS
    update_label(dispatcher, state)

    local winner_uid, scoreboard, mmr_synced, mmr_results = save_and_push_match_result(context.match_id, state)
    dispatcher.broadcast_message(OP_ENDED, nk.json_encode({
        matchId = context.match_id,
        gameMode = state.game_mode,
        mapName = state.map_name,
        winnerId = winner_uid,
        teamScores = state.team_scores,
        scoreboard = scoreboard,
        mmrSynced = mmr_synced,
        mmrResults = mmr_results
    }))
end

-- ============================================================================
-- Nakama Match Handler Callbacks
-- ============================================================================
local M = {}

function M.match_init(context, params)
    local p = type(params) == "table" and params or {}
    local raw_mode = (type(p.mode) == "string" and p.mode ~= "") and p.mode or p.gameMode
    local game_mode = (type(raw_mode) == "string" and raw_mode ~= "") and raw_mode or "deathmatch"
    local map_name = (type(p.mapName) == "string" and p.mapName ~= "") and p.mapName or "Map1"
    local max_players = clamp(tonumber(p.maxPlayers) or MAX_PLAYERS, 2, MAX_PLAYERS)
    local min_players = clamp(tonumber(p.minPlayers) or 2, 1, max_players)

    local state = {
        phase = PHASE_WAITING,
        game_mode = game_mode,
        map_name = map_name,
        max_players = max_players,
        min_players = min_players,
        started_at_utc = os.date("!%Y-%m-%dT%H:%M:%SZ"),
        ticks_remaining = MATCH_DURATION_TICKS,
        countdown_ticks = COUNTDOWN_TICKS,
        post_match_ticks = END_GRACE_TICKS,
        empty_ticks = 0,
        team_scores = { Red = 0, Blue = 0 },
        players = {},
        presences = {},
        result_saved = false,
        result_synced = false,
        last_winner_uid = nil,
        last_scoreboard = nil,
        last_mmr_results = nil
    }

    return state, TICK_RATE, build_match_label(state)
end

function M.match_join_attempt(context, dispatcher, tick, state, presence, metadata)
    if state.phase == PHASE_ENDED then
        return state, false, "Trận đấu đã kết thúc"
    end

    -- Cho phép người chơi cũ reconnect kể cả khi trận gần hết giờ
    local is_reconnect = (state.players[presence.user_id] ~= nil)
    if not is_reconnect then
        if state.phase == PHASE_IN_PROGRESS and state.ticks_remaining <= LATE_JOIN_CUTOFF_TICKS then
            return state, false, "Trận đấu sắp kết thúc, không thể tham gia muộn"
        end
        if count_table_keys(state.presences) >= state.max_players then
            return state, false, "Phòng đã đầy " .. tostring(state.max_players) .. " người chơi"
        end
    end

    return state, true
end

function M.match_join(context, dispatcher, tick, state, presences)
    state.empty_ticks = 0
    for _, p in ipairs(presences) do
        state.presences[p.user_id] = p
        local existing = state.players[p.user_id]
        if existing == nil then
            local team = assign_team(state)
            local spawn_pos = pick_safe_spawn(state, team, p.user_id)
            state.players[p.user_id] = {
                userId = p.user_id,
                username = p.username,
                team = team,
                hp = 100,
                kills = 0,
                deaths = 0,
                assists = 0,
                ready = false,
                respawn_ticks = 0,
                spawn_shield_ticks = SPAWN_SHIELD_TICKS,
                last_move_tick = tick,
                last_shoot_tick = -100,
                last_damage_tick = -100,
                last_chat_tick = -100,
                pos = spawn_pos
            }
        else
            existing.username = p.username or existing.username
            if existing.hp <= 0 and existing.respawn_ticks <= 0 then
                existing.hp = 100
                existing.pos = pick_safe_spawn(state, existing.team, p.user_id)
                existing.spawn_shield_ticks = SPAWN_SHIELD_TICKS
            end
        end

        -- Gửi snapshot trạng thái trận cho người vừa vào / reconnect
        broadcast_match_state(dispatcher, state, { p })
    end

    -- Kiểm tra chuyển Waiting -> InProgress (khi min_players == 1) hoặc Countdown (min_players >= 2)
    if state.phase == PHASE_WAITING and count_table_keys(state.presences) >= state.min_players then
        if state.min_players <= 1 then
            state.phase = PHASE_IN_PROGRESS
            state.started_at_utc = os.date("!%Y-%m-%dT%H:%M:%SZ")
            state.ticks_remaining = MATCH_DURATION_TICKS
        else
            state.phase = PHASE_COUNTDOWN
            state.countdown_ticks = COUNTDOWN_TICKS
        end
        broadcast_match_state(dispatcher, state, nil)
    else
        -- Thông báo người chơi mới cho phòng
        broadcast_match_state(dispatcher, state, nil)
    end

    update_label(dispatcher, state)
    return state
end

function M.match_leave(context, dispatcher, tick, state, presences)
    for _, p in ipairs(presences) do
        state.presences[p.user_id] = nil
    end

    local online_count = count_table_keys(state.presences)
    if state.phase == PHASE_COUNTDOWN and online_count < state.min_players then
        state.phase = PHASE_WAITING
        state.countdown_ticks = COUNTDOWN_TICKS
    end

    if online_count > 0 then
        broadcast_match_state(dispatcher, state, nil)
    end
    update_label(dispatcher, state)
    return state
end

local function decode_match_json(raw_data)
    if type(raw_data) ~= "string" or raw_data == "" then
        return false, nil
    end
    local ok, decoded = pcall(nk.json_decode, raw_data)
    if not ok or type(decoded) ~= "table" then
        return false, nil
    end
    return true, decoded
end

function M.match_loop(context, dispatcher, tick, state, messages)
    local online_count = count_table_keys(state.presences)

    -- 1. Quản lý phòng trống có grace window cho reconnect
    if online_count == 0 then
        state.empty_ticks = state.empty_ticks + 1
        local max_empty = (state.phase == PHASE_IN_PROGRESS) and EMPTY_IN_PROGRESS_TICKS or EMPTY_WAITING_TICKS
        if state.phase == PHASE_ENDED or state.empty_ticks >= max_empty then
            if state.phase == PHASE_IN_PROGRESS and has_match_activity(state) and not state.result_saved then
                save_and_push_match_result(context.match_id, state)
            end
            return nil
        end
        return state
    end
    state.empty_ticks = 0

    -- 2. Giai đoạn Post-Match (giữ phòng 8 giây sau OP_ENDED)
    if state.phase == PHASE_ENDED then
        state.post_match_ticks = state.post_match_ticks - 1
        if state.post_match_ticks <= 0 then
            return nil
        end
        return state
    end

    -- 3. Giai đoạn Countdown -> InProgress
    if state.phase == PHASE_COUNTDOWN then
        state.countdown_ticks = state.countdown_ticks - 1
        if state.countdown_ticks <= 0 then
            state.phase = PHASE_IN_PROGRESS
            state.started_at_utc = os.date("!%Y-%m-%dT%H:%M:%SZ")
            state.ticks_remaining = MATCH_DURATION_TICKS
            for uid, pl in pairs(state.players) do
                if state.presences[uid] ~= nil then
                    pl.hp = 100
                    pl.respawn_ticks = 0
                    pl.spawn_shield_ticks = SPAWN_SHIELD_TICKS
                    pl.pos = pick_safe_spawn(state, pl.team, uid)
                    pl.last_move_tick = tick
                end
            end
            broadcast_match_state(dispatcher, state, nil)
            update_label(dispatcher, state)
        elseif state.countdown_ticks % TICK_RATE == 0 then
            -- Phát nhịp đếm ngược mỗi giây để client vừa load vào Map1 đồng bộ chuẩn
            broadcast_match_state(dispatcher, state, nil)
        end
    end

    -- 4. Giảm spawn shield & hồi sinh cho người chơi đang online
    if state.phase == PHASE_IN_PROGRESS then
        for uid, p in pairs(state.players) do
            if state.presences[uid] ~= nil then
                if p.spawn_shield_ticks > 0 then
                    p.spawn_shield_ticks = p.spawn_shield_ticks - 1
                end
                if p.respawn_ticks > 0 then
                    p.respawn_ticks = p.respawn_ticks - 1
                    if p.respawn_ticks == 0 then
                        p.hp = 100
                        p.spawn_shield_ticks = SPAWN_SHIELD_TICKS
                        p.pos = pick_safe_spawn(state, p.team, uid)
                        p.last_move_tick = tick
                        dispatcher.broadcast_message(OP_RESPAWN, nk.json_encode({
                            userId = uid,
                            team = p.team,
                            hp = p.hp,
                            x = p.pos.x,
                            y = p.pos.y,
                            z = p.pos.z,
                            ry = p.pos.ry,
                            spawnIndex = p.pos.spawnIndex or 0
                        }))
                    end
                end
            end
        end
    end

    -- 5. Xử lý gói tin từ client
    for _, msg in ipairs(messages) do
        local sender_id = msg.sender and msg.sender.user_id or nil
        local sender_player = sender_id and state.players[sender_id] or nil

        if sender_player ~= nil and state.presences[sender_id] ~= nil then
            if msg.op_code == OP_PLAYER_READY and (state.phase == PHASE_WAITING or state.phase == PHASE_COUNTDOWN) then
                sender_player.ready = true
                if state.phase == PHASE_WAITING and online_count >= state.min_players then
                    state.phase = PHASE_COUNTDOWN
                    state.countdown_ticks = COUNTDOWN_TICKS
                end
                if state.phase == PHASE_COUNTDOWN then
                    local all_ready = true
                    for uid, _ in pairs(state.presences) do
                        if not state.players[uid].ready then
                            all_ready = false
                            break
                        end
                    end
                    if all_ready and state.countdown_ticks > TICK_RATE then
                        state.countdown_ticks = TICK_RATE
                    end
                end
                broadcast_match_state(dispatcher, state, nil)

            elseif msg.op_code == OP_MOVE then
                if sender_player.hp > 0 then
                    local ok, pos = decode_match_json(msg.data)
                    if ok and type(pos) == "table"
                        and is_finite_number(pos.x) and is_finite_number(pos.y) and is_finite_number(pos.z) then

                        local new_x = clamp(pos.x, MAP_MIN_X, MAP_MAX_X)
                        local new_y = clamp(pos.y, MAP_MIN_Y, MAP_MAX_Y)
                        local new_z = clamp(pos.z, MAP_MIN_Z, MAP_MAX_Z)

                        local dt_ticks = math.max(1, tick - (sender_player.last_move_tick or tick))
                        local dt_sec = dt_ticks / TICK_RATE
                        local max_dist = (MAX_MOVE_SPEED * dt_sec) + TELEPORT_TOLERANCE
                        local dist = distance_3d(sender_player.pos, { x = new_x, y = new_y, z = new_z })

                        -- Bỏ qua gói teleport bất thường (trừ khi vừa spawn/chưa di chuyển)
                        if dist <= max_dist or dt_sec > 2.0 then
                            local sanitized = {
                                userId = sender_id,
                                x = new_x,
                                y = new_y,
                                z = new_z,
                                qx = is_finite_number(pos.qx) and pos.qx or 0,
                                qy = is_finite_number(pos.qy) and pos.qy or 0,
                                qz = is_finite_number(pos.qz) and pos.qz or 0,
                                qw = is_finite_number(pos.qw) and pos.qw or 1,
                                vx = is_finite_number(pos.vx) and clamp(pos.vx, -60, 60) or 0,
                                vy = is_finite_number(pos.vy) and clamp(pos.vy, -60, 60) or 0,
                                vz = is_finite_number(pos.vz) and clamp(pos.vz, -60, 60) or 0,
                                ry = is_finite_number(pos.ry) and pos.ry or 0,
                                t = is_finite_number(pos.t) and pos.t or 0
                            }
                            sender_player.pos = sanitized
                            sender_player.last_move_tick = tick

                            local targets = {}
                            for uid, pres in pairs(state.presences) do
                                if uid ~= sender_id then table.insert(targets, pres) end
                            end
                            if #targets > 0 then
                                dispatcher.broadcast_message(OP_MOVE, nk.json_encode(sanitized), targets, msg.sender)
                            end
                        end
                    end
                end

            elseif msg.op_code == OP_SHOOT and state.phase == PHASE_IN_PROGRESS then
                if sender_player.hp > 0 and (tick - sender_player.last_shoot_tick) >= 1 then
                    local ok, shot = decode_match_json(msg.data)
                    if ok and type(shot) == "table" then
                        sender_player.last_shoot_tick = tick
                        local weapon_id = (type(shot.weaponId) == "string" and WEAPONS[shot.weaponId] ~= nil)
                            and shot.weaponId or "rifle"
                        local sanitized_shot = {
                            userId = sender_id,
                            weaponId = weapon_id,
                            ox = is_finite_number(shot.ox) and shot.ox or sender_player.pos.x,
                            oy = is_finite_number(shot.oy) and shot.oy or sender_player.pos.y,
                            oz = is_finite_number(shot.oz) and shot.oz or sender_player.pos.z,
                            dx = is_finite_number(shot.dx) and shot.dx or 0,
                            dy = is_finite_number(shot.dy) and shot.dy or 0,
                            dz = is_finite_number(shot.dz) and shot.dz or 1
                        }
                        local targets = {}
                        for uid, pres in pairs(state.presences) do
                            if uid ~= sender_id then table.insert(targets, pres) end
                        end
                        if #targets > 0 then
                            dispatcher.broadcast_message(OP_SHOOT, nk.json_encode(sanitized_shot), targets, msg.sender)
                        end
                    end
                end

            elseif msg.op_code == OP_DAMAGE and state.phase == PHASE_IN_PROGRESS then
                local ok, dmg_data = decode_match_json(msg.data)
                if ok and type(dmg_data) == "table" then
                    local target_id = dmg_data.targetId or dmg_data.targetUserId
                    local target = (type(target_id) == "string" and target_id ~= sender_id)
                        and state.players[target_id] or nil

                    local valid_team = (target ~= nil) and
                        (not is_team_mode(state.game_mode) or target.team ~= sender_player.team)

                    if target ~= nil
                        and valid_team
                        and state.presences[target_id] ~= nil
                        and target.hp > 0
                        and target.spawn_shield_ticks <= 0
                        and sender_player.hp > 0 then

                        local weapon_id = (type(dmg_data.weaponId) == "string" and WEAPONS[dmg_data.weaponId] ~= nil)
                            and dmg_data.weaponId or "rifle"
                        local weapon = WEAPONS[weapon_id]

                        local fire_ok = (tick - sender_player.last_damage_tick) >= weapon.minIntervalTicks
                        local dist = distance_3d(sender_player.pos, target.pos)
                        local range_ok = dist <= (weapon.maxRange + 15)

                        if fire_ok and range_ok then
                            sender_player.last_damage_tick = tick
                            local is_headshot = (dmg_data.isHeadshot == true) or (dmg_data.hitZone == "head")
                            local damage
                            if type(dmg_data.weaponId) == "string" and WEAPONS[dmg_data.weaponId] ~= nil then
                                damage = weapon.baseDamage
                                if is_headshot then
                                    damage = math.floor(weapon.baseDamage * weapon.headshotMultiplier)
                                end
                            elseif tonumber(dmg_data.damage) ~= nil then
                                damage = math.floor(clamp(tonumber(dmg_data.damage), 1, 100))
                            elseif is_headshot then
                                damage = 100
                            else
                                damage = weapon.baseDamage
                            end

                            target.hp = math.max(0, target.hp - damage)
                            local killed = (target.hp == 0)

                            if killed then
                                sender_player.kills = sender_player.kills + 1
                                target.deaths = target.deaths + 1
                                target.respawn_ticks = RESPAWN_TICKS

                                if is_team_mode(state.game_mode) then
                                    local t = sender_player.team
                                    state.team_scores[t] = (state.team_scores[t] or 0) + 1
                                end
                            end

                            dispatcher.broadcast_message(OP_DAMAGE, nk.json_encode({
                                attackerId = sender_id,
                                targetId = target_id,
                                targetUserId = target_id,
                                weaponId = weapon_id,
                                hitZone = is_headshot and "head" or "body",
                                isHeadshot = is_headshot,
                                damage = damage,
                                newHp = target.hp,
                                killed = killed,
                                attackerKills = sender_player.kills,
                                targetDeaths = target.deaths,
                                teamScores = state.team_scores
                            }))

                            if is_team_mode(state.game_mode) then
                                local team_score = state.team_scores[sender_player.team] or 0
                                if team_score >= TDM_SCORE_TO_WIN then
                                    transition_to_ended(context, dispatcher, state)
                                    return state
                                end
                            elseif sender_player.kills >= MAX_KILLS_TO_WIN then
                                transition_to_ended(context, dispatcher, state)
                                return state
                            end
                        end
                    end
                end

            elseif msg.op_code == OP_CHAT then
                if (tick - (sender_player.last_chat_tick or -100)) >= CHAT_COOLDOWN_TICKS then
                    local ok, chat_data = decode_match_json(msg.data)
                    if ok and type(chat_data) == "table" and type(chat_data.text) == "string" then
                        local clean = string.gsub(chat_data.text, "[\r\n]+", " ")
                        clean = string.match(clean, "^%s*(.-)%s*$") or ""
                        if clean ~= "" then
                            if #clean > CHAT_MAX_LENGTH then
                                clean = string.sub(clean, 1, CHAT_MAX_LENGTH)
                            end
                            sender_player.last_chat_tick = tick
                            dispatcher.broadcast_message(OP_CHAT, nk.json_encode({
                                userId = sender_id,
                                username = sender_player.username or sender_id,
                                team = sender_player.team or "Solo",
                                text = clean,
                                sentAtUnix = os.time()
                            }))
                        end
                    end
                end
            end
        end
    end

    -- 6. Đếm ngược thời gian thi đấu
    if state.phase == PHASE_IN_PROGRESS then
        state.ticks_remaining = state.ticks_remaining - 1
        if state.ticks_remaining == LATE_JOIN_CUTOFF_TICKS then
            update_label(dispatcher, state)
        end
        if state.ticks_remaining <= 0 then
            transition_to_ended(context, dispatcher, state)
            return state
        end
    end

    return state
end

function M.match_terminate(context, dispatcher, tick, state, grace_seconds)
    if state ~= nil and state.phase == PHASE_IN_PROGRESS and has_match_activity(state) and not state.result_saved then
        save_and_push_match_result(context.match_id, state)
    end
    return nil
end

function M.match_signal(context, dispatcher, tick, state, data)
    return state, ""
end

return M
