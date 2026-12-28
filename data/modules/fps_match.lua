local nk = require("nakama")

-- ============================================================================
-- OpCode Contract (Thống nhất 1..10 với Unity NakamaManager & NakamaMatchSync)
-- ============================================================================
local OP_MOVE         = 1
local OP_SHOOT        = 2
local OP_DAMAGE       = 3
local OP_RESPAWN      = 4
local OP_ENDED        = 5
local OP_STATE_SYNC   = 6
local OP_PLAYER_READY = 7
local OP_CHAT         = 8
local OP_BUY          = 9
local OP_EQUIP        = 10

local CHAT_COOLDOWN_TICKS = 16  -- ~0.8s ở 20 TPS để chống spam chat
local CHAT_MAX_LENGTH     = 160
local CHAT_MAX_BYTES      = 480 -- ~160 ký tự UTF-8
local CHAT_BURST          = 3
local CHAT_REFILL_TICKS   = 20

-- ============================================================================
-- Match Phases & Round-Based Tactical Economy Constants
-- ============================================================================
local PHASE_WAITING     = "Waiting"
local PHASE_COUNTDOWN   = "Countdown"
local PHASE_BUY         = "BuyPhase"
local PHASE_IN_PROGRESS = "InProgress"
local PHASE_ROUND_END   = "RoundEnd"
local PHASE_ENDED       = "Ended"

local TICK_RATE                   = 20
local MAX_PLAYERS                 = 16
local ROUNDS_TO_WIN               = 5                -- First to 5 rounds thắng trận
local BUY_PHASE_TICKS             = 10 * TICK_RATE   -- 10 giây mua đồ đầu mỗi round
local SOLO_BUY_PHASE_TICKS        = 5 * TICK_RATE    -- 5 giây khi Solo Test (1P)
local ROUND_DURATION_TICKS        = 90 * TICK_RATE   -- 90 giây mỗi round
local ROUND_END_TICKS             = 4 * TICK_RATE    -- 4 giây hiển thị kết quả round + tiền thưởng
local BUY_IN_PROGRESS_GRACE_TICKS = 10 * TICK_RATE   -- 10 giây ân hạn đầu round để mua kịp
local END_GRACE_TICKS             = 3 * TICK_RATE    -- 3 giây giữ phòng sau OP_ENDED để client kịp nhận
local EMPTY_IN_PROGRESS_TICKS     = 15 * TICK_RATE   -- 15 giây chờ reconnect nếu phòng trống giữa trận
local EMPTY_WAITING_TICKS         = 60 * TICK_RATE   -- 60 giây chờ người chơi trong sảnh chờ
local LATE_JOIN_CUTOFF_TICKS      = 60 * TICK_RATE   -- Không mở thêm late-join khi sắp hết round

-- Kinh tế & Giáp (Round-Based Tactical Economy)
local STARTING_MONEY       = 1000
local MAX_MONEY            = 16000
local KILL_REWARD          = 300
local HEADSHOT_KILL_BONUS  = 100
local BUY_COOLDOWN_TICKS   = 2
local WIN_ROUND_BASE       = 2500
local WIN_STREAK_STEP      = 300
local WIN_STREAK_MAX_BONUS = 900   -- Chuỗi thắng tối đa: $2500 -> $2800 -> $3100 -> $3400
local LOSS_ROUND_BASE      = 1900
local LOSS_STREAK_STEP     = 500
local LOSS_STREAK_MAX_BONUS= 1500  -- Chuỗi thua tối đa: $1900 -> $2400 -> $2900 -> $3400
local DRAW_ROUND_REWARD    = 2000

local ARMOR_MAX            = 50
local ARMOR_PRICE          = 650
local ARMOR_REPAIR_PRICE   = 350
local ARMOR_REDUCTION      = 0.35

local SYSTEM_USER_ID    = "00000000-0000-0000-0000-000000000000"
local OUTBOX_COLLECTION = "failed_match_sync"

-- Giới hạn chống gian lận di chuyển (mở rộng cho Map1 2.4x & DesertArena 10.5x)
local MAP_MIN_X, MAP_MAX_X = -340, 340
local MAP_MIN_Y, MAP_MAX_Y = -15, 180
local MAP_MIN_Z, MAP_MAX_Z = -340, 340
local MAX_MOVE_SPEED = 65.0        -- m/s (sprint + jump + rơi từ tháp cao)
local TELEPORT_TOLERANCE = 8.0     -- dung sai cho jitter mạng mỗi gói
local ASSIST_WINDOW_TICKS = 10 * TICK_RATE

-- Bảng vũ khí chuẩn phía Server (không tin sát thương client gửi lên)
local WEAPONS = {
    ak47          = { class = "rifle",   price = 2700, baseDamage = 38,  headshotMultiplier = 2.5, fireIntervalSec = 0.098, maxRange = 500, maxTargetsPerShot = 1, spreadDeg = 0.75 },
    m16a1         = { class = "rifle",   price = 2900, baseDamage = 30,  headshotMultiplier = 2.2, fireIntervalSec = 0.085, maxRange = 500, maxTargetsPerShot = 1, spreadDeg = 0.75 },
    hk_mp5        = { class = "smg",     price = 1500, baseDamage = 20,  headshotMultiplier = 1.8, fireIntervalSec = 0.072, maxRange = 500, maxTargetsPerShot = 1, spreadDeg = 0.75 },
    fn_five_seven = { class = "pistol",  price = 500,  baseDamage = 28,  headshotMultiplier = 2.2, fireIntervalSec = 0.136, maxRange = 500, maxTargetsPerShot = 1, spreadDeg = 0.75 },
    shotgun       = { class = "shotgun", price = 1800, baseDamage = 48,  headshotMultiplier = 1.8, fireIntervalSec = 0.66,  maxRange = 150, maxTargetsPerShot = 3, spreadDeg = 16.0 },
    barrett_m82a1 = { class = "sniper",  price = 4750, baseDamage = 110, headshotMultiplier = 2.5, fireIntervalSec = 0.98,  maxRange = 500, maxTargetsPerShot = 1, spreadDeg = 0.5  }
}

local WEAPON_ALIASES = {
    ak47 = "ak47", m16a1 = "m16a1", hk_mp5 = "hk_mp5", mp5 = "hk_mp5",
    fn_five_seven = "fn_five_seven", shotgun = "shotgun", barrett_m82a1 = "barrett_m82a1",
    rifle = "ak47", smg = "hk_mp5", pistol = "fn_five_seven", sniper = "barrett_m82a1"
}
local WEAPON_CLASSES = { rifle = true, smg = true, pistol = true, shotgun = true, sniper = true }
local DEFAULT_WEAPON = "fn_five_seven"

local WEAPON_SWITCH_TICKS = 6
local SHOT_BURST_TOKENS   = 2
local SHOT_VALID_TICKS    = 60
local DAMAGE_BURST_TOKENS = 3
local SHOT_HISTORY_SIZE   = 16
local SHOT_HISTORY_TTL_TICKS = 80
local SHOT_RELAY_BURST    = 6
local VIEW_CONE_MIN_COS   = 0.766

-- Hình học nhân vật đồng bộ với RemotePlayer.prefab (scale = 5) & Player (scale = 5)
local BODY_CENTER_Y       = 5.25
local BODY_RADIUS         = 3.2
local HEAD_CENTER_Y       = 9.60
local HEAD_RADIUS         = 2.6
local MUZZLE_HEIGHT_Y     = 3.0
local MUZZLE_MAX_OFFSET   = 16.0
local LAG_BASE_TOLERANCE  = 1.2
local LAG_SECONDS         = 0.2
local OCCLUDER_SHRINK     = 0.15

local MAP_OCCLUDERS = {}
do
    local ok_occ, occ_data = pcall(require, "map_occluders")
    if ok_occ and type(occ_data) == "table" then
        MAP_OCCLUDERS = occ_data
    end
end

-- Cửa hàng Shop PvP (khớp giá với WeaponData assets trong Unity)
local SHOP_ITEMS = {
    fn_five_seven = { price = 0,    weaponType = "pistol"  },
    hk_mp5        = { price = 1500, weaponType = "smg"     },
    shotgun       = { price = 1800, weaponType = "shotgun" },
    ak47          = { price = 2700, weaponType = "rifle"   },
    m16a1         = { price = 2900, weaponType = "rifle"   },
    barrett_m82a1 = { price = 4750, weaponType = "sniper"  }
}

-- Điểm Spawn an toàn theo từng Map & Team (khớp map đã scale)
local MAP_SPAWN_POINTS = {
    Map1 = {
        Solo = {
            { x = -37.6, y = 4.84, z = -68, ry = 45 },
            { x = 85.8, y = 4.84, z = -60.7, ry = 315 },
            { x = 76.8, y = 4.84, z = 86.8, ry = 225 },
            { x = -49.3, y = 4.84, z = 80.1, ry = 135 },
            { x = 36.5, y = 4.84, z = -90.2, ry = 0 },
            { x = 95.4, y = 4.84, z = -7.5, ry = 270 },
            { x = 8.1, y = 4.84, z = 158.29, ry = 180 },
            { x = -85.8, y = 4.84, z = -4, ry = 90 }
        },
        Red = {
            { x = -39.5, y = 4.84, z = 65.9, ry = 180 },
            { x = 33.5, y = 4.84, z = 144.4, ry = 180 },
            { x = 43.3, y = 4.84, z = 72.6, ry = 180 },
            { x = -86.5, y = 4.84, z = 120.1, ry = 180 }
        },
        Blue = {
            { x = 92, y = 4.84, z = -134, ry = 0 },
            { x = 3, y = 4.84, z = -103, ry = 0 },
            { x = -47, y = 4.84, z = -138, ry = 0 },
            { x = -45, y = 4.84, z = -67, ry = 0 }
        }
    },
    Map_DesertArena = {
        Solo = {
            { x = -109.2, y = 1.63, z = -39.6, ry = 45 },
            { x = 90.6, y = 1.63, z = -100.5, ry = 315 },
            { x = -137.3, y = 1.71, z = 91.9, ry = 225 },
            { x = -139.5, y = 1.63, z = -88.4, ry = 135 },
            { x = 31.1, y = 1.63, z = -104.6, ry = 0 },
            { x = 135.3, y = 1.7, z = 16.8, ry = 270 },
            { x = 111.8, y = 1.44, z = 72.8, ry = 180 },
            { x = -47.3, y = 1.72, z = 80.3, ry = 90 }
        },
        Red = {
            { x = -125.5, y = 2.08, z = -17.2, ry = 90 },
            { x = -131.4, y = 1.63, z = 45.9, ry = 90 },
            { x = -111.2, y = 1.63, z = -86.7, ry = 90 },
            { x = -40.8, y = 1.63, z = -97.6, ry = 90 }
        },
        Blue = {
            { x = 106.1, y = 1.62, z = 57.8, ry = 270 },
            { x = 114, y = 2.25, z = -45.8, ry = 270 },
            { x = 139.1, y = 1.63, z = -90.8, ry = 270 },
            { x = 53.6, y = 1.66, z = 72.3, ry = 270 }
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

-- [Cấu hình] Đọc biến môi trường Docker từ nk.get_context().env (do os.getenv bị vô hiệu hóa trong sandbox Lua của Nakama).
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

-- [Toán học/Anti-Cheat] Kiểm tra giá trị số hữu hạn (loại bỏ NaN và +/-Infinity từ gói tin mạng lỗi).
local function is_finite_number(v)
    return type(v) == "number" and v == v and v ~= math.huge and v ~= -math.huge
end

-- [Toán học] Giới hạn giá trị v nằm trong đoạn [min_v, max_v] để kẹp tọa độ hoặc thông số trong biên hợp lệ.
local function clamp(v, min_v, max_v)
    if v < min_v then return min_v end
    if v > max_v then return max_v end
    return v
end

local function round2(v)
    return math.floor(v * 100 + 0.5) / 100
end

local function round3(v)
    return math.floor(v * 1000 + 0.5) / 1000
end

-- [Tiện ích] Đếm tổng số phần tử/khóa hiện có trong một bảng Lua (dùng đếm người chơi đang online).
local function count_table_keys(tbl)
    local n = 0
    for _ in pairs(tbl) do n = n + 1 end
    return n
end

-- [Toán học 3D] Tính khoảng cách Euclid 3 chiều giữa hai tọa độ a và b (dùng kiểm tra tầm bắn, chống teleport và chọn điểm spawn).
local function distance_3d(a, b)
    local dx = (a.x or 0) - (b.x or 0)
    local dy = (a.y or 0) - (b.y or 0)
    local dz = (a.z or 0) - (b.z or 0)
    return math.sqrt(dx * dx + dy * dy + dz * dz)
end

-- [Chế độ chơi] Xác định chế độ hiện tại có phải đấu đội (2v2 hoặc TDM) để bật chia phe Red/Blue và chặn bắn đồng đội.
local function is_team_mode(game_mode)
    if type(game_mode) ~= "string" then
        return false
    end
    local lower = string.lower(game_mode)
    return lower == "2v2" or lower == "tdm"
end

-- [Chia đội 2v2/TDM] Tự động phân bổ người chơi mới vào đội Red hoặc Blue cân bằng (tối đa max_players/2 mỗi phe).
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
    local per_team_cap = math.max(1, math.ceil((state.max_players or 4) / 2))
    if red_count < per_team_cap and red_count <= blue_count then
        return "Red"
    elseif blue_count < per_team_cap then
        return "Blue"
    end
    return (red_count <= blue_count) and "Red" or "Blue"
end

-- [Spawn an toàn] Chọn điểm hồi sinh chưa bị chiếm thuộc đúng đội (Red/Blue/Solo) và xa kẻ địch nhất trên bản đồ hiện tại.
local function pick_safe_spawn(state, team, exclude_uid, used_indices)
    local map_spawns = MAP_SPAWN_POINTS[state.map_name] or MAP_SPAWN_POINTS.Map1
    local team_key = tostring(team or "Solo")
    local candidates = map_spawns[team_key] or map_spawns.Solo

    local best_idx = 1
    local best_pt = candidates[1]
    local best_min_dist = -1

    for i, pt in ipairs(candidates) do
        local zero_based = i - 1
        local used_key = team_key .. ":" .. tostring(zero_based)
        local already_used = (type(used_indices) == "table" and used_indices[used_key] == true)
        if not already_used then
            local min_enemy_dist = 999999
            for uid, pl in pairs(state.players) do
                local is_same_team = is_team_mode(state.game_mode) and pl.team == team_key
                if uid ~= exclude_uid and not is_same_team and state.presences[uid] ~= nil and pl.hp > 0 then
                    local d = distance_3d(pt, pl.pos)
                    if d < min_enemy_dist then
                        min_enemy_dist = d
                    end
                end
            end
            if min_enemy_dist > best_min_dist then
                best_min_dist = min_enemy_dist
                best_pt = pt
                best_idx = i
            end
        end
    end

    if best_min_dist < 0 then
        best_idx = ((count_table_keys(used_indices or {}) % #candidates) + 1)
        best_pt = candidates[best_idx]
    end

    if type(used_indices) == "table" then
        used_indices[team_key .. ":" .. tostring(best_idx - 1)] = true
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

-- [Kinh tế Round] Kiểm tra cửa sổ mua súng/giáp đang mở (trong BuyPhase hoặc 10 giây ân hạn đầu Round InProgress).
local function is_buy_window_open(state)
    if state.phase == PHASE_BUY then
        return true
    end
    if state.phase == PHASE_IN_PROGRESS then
        if state.min_players <= 1 then
            return true
        end
        local elapsed = ROUND_DURATION_TICKS - (state.ticks_remaining or ROUND_DURATION_TICKS)
        return elapsed <= BUY_IN_PROGRESS_GRACE_TICKS
    end
    return false
end

-- [Kho vũ khí] Chuyển bảng sở hữu vũ khí của người chơi thành mảng ID đã sắp xếp để gửi về Client qua OP_STATE_SYNC / OP_BUY.
local function owned_weapons_array(player)
    local arr = {}
    if type(player.owned_weapons) == "table" then
        for wid, owned in pairs(player.owned_weapons) do
            if owned == true then
                table.insert(arr, wid)
            end
        end
    end
    if #arr == 0 then
        table.insert(arr, "fn_five_seven")
    end
    table.sort(arr)
    return arr
end

-- [Matchmaking Label] Tạo chuỗi JSON nhãn phòng (open, mode, map, phase, players, min/maxPlayers) để sync_bridge.lua lọc khi ghép trận.
local function build_match_label(state)
    local online_count = count_table_keys(state.presences)
    local can_join = false
    if state.phase ~= PHASE_ENDED and online_count < state.max_players then
        if state.phase == PHASE_WAITING or state.phase == PHASE_BUY or state.phase == PHASE_COUNTDOWN then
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

-- [Matchmaking Label] Cập nhật nhãn phòng hiện tại lên Nakama Match Registry sau mỗi thay đổi trạng thái hoặc số người chơi.
local function update_label(dispatcher, state)
    pcall(dispatcher.match_label_update, build_match_label(state))
end

-- [Tính điểm] Tính điểm tổng hợp của người chơi: Round thắng x500 + Kill x100 + Assist x25.
local function compute_player_score(p)
    return ((p.round_wins or 0) * 500) + ((p.kills or 0) * 100) + ((p.assists or 0) * 25)
end

-- [Đồng bộ trạng thái] Đóng gói danh sách snapshot toàn bộ người chơi (HP, giáp, tiền, súng, K/D/A, vị trí, đội) gửi xuống Client.
local function build_players_snapshot(state)
    local list = {}
    for uid, p in pairs(state.players) do
        table.insert(list, {
            userId = uid,
            username = p.username,
            team = p.team,
            hp = p.hp,
            armor = p.armor or 0,
            maxArmor = ARMOR_MAX,
            money = p.money or 0,
            roundWins = p.round_wins or 0,
            winStreak = p.win_streak or 0,
            lossStreak = p.loss_streak or 0,
            lastRoundReward = p.last_round_reward or 0,
            lastRewardReason = p.last_reward_reason or "",
            equippedWeapon = p.equipped_weapon or "fn_five_seven",
            ownedWeapons = owned_weapons_array(p),
            kills = p.kills,
            deaths = p.deaths,
            assists = p.assists,
            score = compute_player_score(p),
            isOnline = (state.presences[uid] ~= nil),
            isReady = (p.ready == true),
            pos = p.pos
        })
    end
    return list
end

-- [OP_STATE_SYNC] Phát sóng gói đồng bộ toàn bộ trạng thái trận (phase, round, đồng hồ, tỷ số đội, bảng người chơi) tới Client.
local function broadcast_match_state(dispatcher, state, targets)
    local payload = nk.json_encode({
        phase = state.phase,
        gameMode = state.game_mode,
        isTeamMode = is_team_mode(state.game_mode),
        mapName = state.map_name,
        minPlayers = state.min_players,
        maxPlayers = state.max_players,
        currentRound = state.current_round or 1,
        roundsToWin = state.rounds_to_win or ROUNDS_TO_WIN,
        ticksRemaining = state.ticks_remaining,
        countdownTicks = state.buy_ticks or 0,
        buyTicks = state.buy_ticks or 0,
        roundEndTicks = state.round_end_ticks or 0,
        buyWindowOpen = is_buy_window_open(state),
        lastRoundWinnerId = state.last_round_winner_id or "",
        lastRoundWinnerName = state.last_round_winner_name or "",
        lastRoundReason = state.last_round_reason or "",
        redRoundWins = (state.team_scores and state.team_scores.Red) or 0,
        blueRoundWins = (state.team_scores and state.team_scores.Blue) or 0,
        teamScores = state.team_scores,
        players = build_players_snapshot(state)
    })
    dispatcher.broadcast_message(OP_STATE_SYNC, payload, targets)
end

-- [Bảng điểm] Hàm so sánh sắp xếp thứ hạng người chơi ưu tiên theo: Round thắng -> Kills -> ít Deaths -> Assists -> Score.
local function sort_scoreboard_comparator(a, b)
    if (a.roundWins or 0) ~= (b.roundWins or 0) then return (a.roundWins or 0) > (b.roundWins or 0) end
    if a.kills ~= b.kills then return a.kills > b.kills end
    if a.deaths ~= b.deaths then return a.deaths < b.deaths end
    if a.assists ~= b.assists then return a.assists > b.assists end
    if a.score ~= b.score then return a.score > b.score end
    return tostring(a.nakamaUserId) < tostring(b.nakamaUserId)
end

-- [Kiểm tra hoạt động] Xác nhận trận đấu đã có tương tác thật (qua Round 2 hoặc có kill/death/round win) trước khi ghi DB.
local function has_match_activity(state)
    if (state.current_round or 0) > 1 then
        return true
    end
    for _, pl in pairs(state.players) do
        if pl.kills > 0 or pl.deaths > 0 or (pl.round_wins or 0) > 0 then
            return true
        end
    end
    return false
end

-- ============================================================================
-- Outbox + Sync kết quả trận đấu sang ASP.NET Core GameBackend
-- ============================================================================
-- [Đồng bộ Kết quả & Outbox] Xác định người/đội thắng, lưu bản sao Outbox chống mất dữ liệu rồi POST sang GameBackend cập nhật MMR.
local function save_and_push_match_result(context, match_id, state, forfeit_winner_uid, forfeit_winner_team)
    if state.result_synced or state.result_saved then
        return state.last_winner_uid, state.last_scoreboard, state.result_synced, state.last_mmr_results
    end

    local scoreboard = {}
    for uid, p in pairs(state.players) do
        table.insert(scoreboard, {
            nakamaUserId = uid,
            username = p.username,
            team = p.team or "Solo",
            roundWins = p.round_wins or 0,
            kills = p.kills,
            deaths = p.deaths,
            assists = p.assists,
            score = compute_player_score(p),
            isWinner = false
        })
    end

    if #scoreboard == 0 then
        return nil, {}, false, nil
    end

    table.sort(scoreboard, sort_scoreboard_comparator)

    local winner_uid = nil
    if forfeit_winner_uid ~= nil and forfeit_winner_uid ~= "" then
        winner_uid = forfeit_winner_uid
        local winner_idx = nil
        for idx, item in ipairs(scoreboard) do
            if item.nakamaUserId == forfeit_winner_uid then
                item.isWinner = true
                winner_idx = idx
            else
                item.isWinner = false
            end
        end
        if winner_idx ~= nil and winner_idx > 1 then
            local win_row = table.remove(scoreboard, winner_idx)
            table.insert(scoreboard, 1, win_row)
        end
    elseif forfeit_winner_team ~= nil and forfeit_winner_team ~= "" then
        for _, item in ipairs(scoreboard) do
            if item.team == forfeit_winner_team then
                item.isWinner = true
                if winner_uid == nil then
                    winner_uid = item.nakamaUserId
                end
            else
                item.isWinner = false
            end
        end
    elseif is_team_mode(state.game_mode) then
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
        if (scoreboard[1].roundWins or 0) > 0 or scoreboard[1].kills > 0 then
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
    local env = (type(context) == "table" and type(context.env) == "table") and context.env or {}
    local backend_url = (type(env.GAME_BACKEND_URL) == "string" and env.GAME_BACKEND_URL ~= "")
        and env.GAME_BACKEND_URL or GAME_BACKEND_URL
    local sync_key = (type(env.INTERNAL_SYNC_KEY) == "string" and env.INTERNAL_SYNC_KEY ~= "")
        and env.INTERNAL_SYNC_KEY or INTERNAL_SYNC_KEY

    if sync_key == "" then
        nk.logger_error("Thiếu INTERNAL_SYNC_KEY; kết quả trận " .. match_id .. " đã được giữ trong Outbox.")
    else
        local url = string.gsub(backend_url, "/+$", "") .. "/api/internal/sync/match-result"
        local headers = {
            ["Content-Type"] = "application/json",
            ["X-Server-Key"] = sync_key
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

-- [Kết thúc trận] Chuyển sang PHASE_ENDED, đồng bộ MMR sang GameBackend và phát gói OP_ENDED cho toàn bộ Client hiển thị tổng kết.
local function transition_to_ended(context, dispatcher, state, forfeit_winner_uid, forfeit_winner_team, end_reason)
    if state.phase == PHASE_ENDED then
        return
    end
    state.phase = PHASE_ENDED
    state.post_match_ticks = END_GRACE_TICKS
    update_label(dispatcher, state)

    local winner_uid, scoreboard, mmr_synced, mmr_results =
        save_and_push_match_result(context, context.match_id, state, forfeit_winner_uid, forfeit_winner_team)

    local winning_team = ""
    if is_team_mode(state.game_mode) then
        if forfeit_winner_team ~= nil and forfeit_winner_team ~= "" then
            winning_team = forfeit_winner_team
        else
            local red_s = (state.team_scores and state.team_scores.Red) or 0
            local blue_s = (state.team_scores and state.team_scores.Blue) or 0
            if red_s > blue_s then winning_team = "Red"
            elseif blue_s > red_s then winning_team = "Blue" end
        end
    end

    dispatcher.broadcast_message(OP_ENDED, nk.json_encode({
        matchId = context.match_id,
        gameMode = state.game_mode,
        isTeamMode = is_team_mode(state.game_mode),
        mapName = state.map_name,
        winnerId = winner_uid,
        winningTeam = winning_team,
        redRoundWins = (state.team_scores and state.team_scores.Red) or 0,
        blueRoundWins = (state.team_scores and state.team_scores.Blue) or 0,
        endReason = end_reason or "MatchCompleted",
        teamScores = state.team_scores,
        scoreboard = scoreboard,
        mmrSynced = mmr_synced,
        mmrResults = mmr_results
    }))
end

-- ============================================================================
-- Round & Economy Lifecycle Helpers
-- ============================================================================
-- [Vòng đời Round] Khởi tạo Round mới (PHASE_BUY): giữ súng/giáp cho người sống sót round trước, hồi 100 HP, chọn spawn mới và phát OP_RESPAWN.
local function start_new_round(dispatcher, state, tick)
    state.current_round = (state.current_round or 0) + 1
    state.phase = PHASE_BUY
    state.buy_ticks = (state.min_players <= 1) and SOLO_BUY_PHASE_TICKS or BUY_PHASE_TICKS
    state.ticks_remaining = ROUND_DURATION_TICKS
    state.round_end_ticks = 0

    local used_indices = {}
    for uid, pl in pairs(state.players) do
        if state.presences[uid] ~= nil then
            local keep_loadout = (state.current_round > 1) and (pl.survived_last_round == true)
            if not keep_loadout then
                pl.armor = 0
                pl.equipped_weapon = "fn_five_seven"
                pl.owned_weapons = { fn_five_seven = true }
            end

            pl.hp = 100
            pl.respawn_ticks = 0
            pl.spawn_shield_ticks = 0
            pl.recent_attackers = {}
            pl.survived_last_round = false
            pl.last_shot = nil
            pl.shot_tokens = SHOT_BURST_TOKENS
            pl.damage_tokens = DAMAGE_BURST_TOKENS
            pl.shot_relay_tokens = SHOT_RELAY_BURST
            pl.shot_history = {}
            pl.consumed_seqs = {}
            pl.last_damage_tick = -100
            pl.last_shoot_tick = -100
            pl.move_speed = 0
            pl.weapon_switch_tick = -100
            pl.pos = pick_safe_spawn(state, pl.team, uid, used_indices)
            pl.last_move_tick = tick

            dispatcher.broadcast_message(OP_RESPAWN, nk.json_encode({
                userId = uid,
                team = pl.team,
                hp = pl.hp,
                armor = pl.armor or 0,
                weaponId = pl.equipped_weapon or "fn_five_seven",
                x = pl.pos.x,
                y = pl.pos.y,
                z = pl.pos.z,
                ry = pl.pos.ry,
                spawnIndex = pl.pos.spawnIndex or 0
            }))
        end
    end

    nk.logger_info(string.format("[fps_match] Round %d/%d started on %s (%d players)",
        state.current_round, state.rounds_to_win or ROUNDS_TO_WIN, tostring(state.map_name), count_table_keys(state.presences)))
    broadcast_match_state(dispatcher, state, nil)
    update_label(dispatcher, state)
end

-- [Vòng đời Round] Chốt Round hiện tại (PHASE_ROUND_END): cộng điểm đội/cá nhân, tính tiền thưởng chuỗi thắng/thua và phát OP_STATE_SYNC.
local function finish_round(context, dispatcher, state, winner_uid, winner_team, reason)
    if state.phase == PHASE_ROUND_END or state.phase == PHASE_ENDED then
        return
    end

    for uid, pl in pairs(state.players) do
        pl.survived_last_round = (state.presences[uid] ~= nil and (pl.hp or 0) > 0)
    end

    local is_draw = (winner_uid == nil and winner_team == nil)
    local winner_name = "DRAW"

    if is_team_mode(state.game_mode) and winner_team ~= nil then
        state.team_scores[winner_team] = (state.team_scores[winner_team] or 0) + 1
        winner_name = "TEAM " .. string.upper(winner_team)
    elseif winner_uid ~= nil and state.players[winner_uid] ~= nil then
        winner_name = state.players[winner_uid].username or winner_uid
    end

    for uid, pl in pairs(state.players) do
        if state.presences[uid] ~= nil then
            if is_draw then
                pl.money = math.min(MAX_MONEY, (pl.money or 0) + DRAW_ROUND_REWARD)
                pl.last_round_reward = DRAW_ROUND_REWARD
                pl.last_reward_reason = "Round Draw"
            else
                local is_round_winner = false
                if is_team_mode(state.game_mode) then
                    is_round_winner = (pl.team == winner_team)
                else
                    is_round_winner = (uid == winner_uid)
                end

                if is_round_winner then
                    pl.round_wins = (pl.round_wins or 0) + 1
                    pl.win_streak = (pl.win_streak or 0) + 1
                    pl.loss_streak = 0
                    local bonus = math.min((pl.win_streak - 1) * WIN_STREAK_STEP, WIN_STREAK_MAX_BONUS)
                    local reward = WIN_ROUND_BASE + bonus
                    pl.money = math.min(MAX_MONEY, (pl.money or 0) + reward)
                    pl.last_round_reward = reward
                    pl.last_reward_reason = (pl.win_streak >= 2)
                        and ("Win Streak x" .. tostring(pl.win_streak))
                        or "Round Win"
                else
                    pl.loss_streak = (pl.loss_streak or 0) + 1
                    pl.win_streak = 0
                    local bonus = math.min((pl.loss_streak - 1) * LOSS_STREAK_STEP, LOSS_STREAK_MAX_BONUS)
                    local reward = LOSS_ROUND_BASE + bonus
                    pl.money = math.min(MAX_MONEY, (pl.money or 0) + reward)
                    pl.last_round_reward = reward
                    pl.last_reward_reason = (pl.loss_streak >= 2)
                        and ("Loss Streak x" .. tostring(pl.loss_streak))
                        or "Round Loss"
                end
            end
        end
    end

    state.last_round_winner_id = winner_uid or ""
    state.last_round_winner_name = winner_name
    state.last_round_reason = reason or "Elimination"
    state.phase = PHASE_ROUND_END
    state.round_end_ticks = ROUND_END_TICKS

    nk.logger_info(string.format("[fps_match] Round %d finished -> winner=%s (%s)",
        state.current_round or 1, tostring(winner_name), tostring(state.last_round_reason)))
    broadcast_match_state(dispatcher, state, nil)
    update_label(dispatcher, state)
end

-- [Luật thắng Round] Kiểm tra điều kiện loại sạch đội địch (2v2/TDM) hoặc chỉ còn 1 người sống sót (1v1) để kết thúc Round.
local function check_round_end(context, dispatcher, state)
    if state.phase ~= PHASE_IN_PROGRESS then
        return false
    end

    local online_count = count_table_keys(state.presences)
    if online_count < 2 then
        return false
    end

    if is_team_mode(state.game_mode) then
        local red_online, blue_online = 0, 0
        local red_alive, blue_alive = 0, 0
        for uid, _ in pairs(state.presences) do
            local pl = state.players[uid]
            if pl ~= nil then
                if pl.team == "Red" then
                    red_online = red_online + 1
                    if pl.hp > 0 then red_alive = red_alive + 1 end
                elseif pl.team == "Blue" then
                    blue_online = blue_online + 1
                    if pl.hp > 0 then blue_alive = blue_alive + 1 end
                end
            end
        end

        if red_online > 0 and blue_online > 0 then
            if red_alive == 0 and blue_alive > 0 then
                finish_round(context, dispatcher, state, nil, "Blue", "Elimination")
                return true
            elseif blue_alive == 0 and red_alive > 0 then
                finish_round(context, dispatcher, state, nil, "Red", "Elimination")
                return true
            elseif red_alive == 0 and blue_alive == 0 then
                finish_round(context, dispatcher, state, nil, nil, "Mutual Elimination")
                return true
            end
        end
        return false
    end

    local alive_uids = {}
    for uid, _ in pairs(state.presences) do
        local pl = state.players[uid]
        if pl ~= nil and pl.hp > 0 then
            table.insert(alive_uids, uid)
        end
    end

    if #alive_uids == 1 then
        finish_round(context, dispatcher, state, alive_uids[1], nil, "Elimination")
        return true
    elseif #alive_uids == 0 then
        finish_round(context, dispatcher, state, nil, nil, "Mutual Elimination")
        return true
    end

    return false
end

-- [Luật hết giờ Round] Khi đồng hồ 90s về 0, phân định thắng thua theo số người còn sống -> tổng HP còn lại -> Kills (hoặc Hòa).
local function resolve_timeout_round_winner(context, dispatcher, state)
    if is_team_mode(state.game_mode) then
        local red_alive, blue_alive = 0, 0
        local red_hp, blue_hp = 0, 0
        for uid, _ in pairs(state.presences) do
            local pl = state.players[uid]
            if pl ~= nil and pl.hp > 0 then
                if pl.team == "Red" then
                    red_alive = red_alive + 1
                    red_hp = red_hp + pl.hp
                elseif pl.team == "Blue" then
                    blue_alive = blue_alive + 1
                    blue_hp = blue_hp + pl.hp
                end
            end
        end
        if red_alive > blue_alive or (red_alive == blue_alive and red_hp > blue_hp) then
            finish_round(context, dispatcher, state, nil, "Red", "Time Expired")
        elseif blue_alive > red_alive or (blue_alive == red_alive and blue_hp > red_hp) then
            finish_round(context, dispatcher, state, nil, "Blue", "Time Expired")
        else
            finish_round(context, dispatcher, state, nil, nil, "Time Expired (Draw)")
        end
        return
    end

    local best_uid = nil
    local best_hp = -1
    local best_kills = -1
    local tied = false

    for uid, _ in pairs(state.presences) do
        local pl = state.players[uid]
        if pl ~= nil and pl.hp > 0 then
            local k = pl.kills or 0
            if pl.hp > best_hp or (pl.hp == best_hp and k > best_kills) then
                best_uid = uid
                best_hp = pl.hp
                best_kills = k
                tied = false
            elseif pl.hp == best_hp and k == best_kills then
                tied = true
            end
        end
    end

    if best_uid ~= nil and not tied then
        finish_round(context, dispatcher, state, best_uid, nil, "Time Expired")
    else
        finish_round(context, dispatcher, state, nil, nil, "Time Expired (Draw)")
    end
end

-- [Điều kiện thắng trận] Kiểm tra có đội (2v2) hoặc người chơi (1v1) nào đã đạt đủ ROUNDS_TO_WIN (5 round - FT5) chưa.
local function has_match_winner(state)
    local target = state.rounds_to_win or ROUNDS_TO_WIN
    if is_team_mode(state.game_mode) then
        return (state.team_scores.Red or 0) >= target or (state.team_scores.Blue or 0) >= target
    end
    for _, pl in pairs(state.players) do
        if (pl.round_wins or 0) >= target then
            return true
        end
    end
    return false
end

-- ============================================================================
-- Nakama Match Handler Callbacks
-- ============================================================================
local M = {}

-- [Nakama Callback 1/7] Khởi tạo trạng thái phòng đấu (mode 1v1/2v2, map, sức chứa min/max, phase Waiting, kinh tế ban đầu).
function M.match_init(context, params)
    local p = type(params) == "table" and params or {}
    local raw_mode = (type(p.mode) == "string" and p.mode ~= "") and p.mode or p.gameMode
    local game_mode = (type(raw_mode) == "string" and raw_mode ~= "") and raw_mode or "1v1"
    local mode_lower = string.lower(game_mode)
    if mode_lower == "1v1" then game_mode = "1v1"
    elseif mode_lower == "2v2" then game_mode = "2v2" end

    local map_name = (type(p.mapName) == "string" and p.mapName ~= "") and p.mapName or "Map1"
    local default_max = (game_mode == "1v1") and 2 or ((game_mode == "2v2") and 4 or MAX_PLAYERS)
    local default_min = (game_mode == "2v2") and 4 or 2
    local max_players = clamp(tonumber(p.maxPlayers) or default_max, 2, MAX_PLAYERS)
    if game_mode == "1v1" then max_players = 2
    elseif game_mode == "2v2" then max_players = 4 end
    local min_players = clamp(tonumber(p.minPlayers) or default_min, 1, max_players)

    local state = {
        phase = PHASE_WAITING,
        game_mode = game_mode,
        map_name = map_name,
        max_players = max_players,
        min_players = min_players,
        rounds_to_win = ROUNDS_TO_WIN,
        current_round = 0,
        started_at_utc = os.date("!%Y-%m-%dT%H:%M:%SZ"),
        ticks_remaining = ROUND_DURATION_TICKS,
        buy_ticks = BUY_PHASE_TICKS,
        round_end_ticks = 0,
        post_match_ticks = END_GRACE_TICKS,
        empty_ticks = 0,
        last_round_winner_id = "",
        last_round_winner_name = "",
        last_round_reason = "",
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

-- [Nakama Callback 2/7] Kiểm duyệt người chơi xin vào phòng: chặn nếu trận đã kết thúc, đã đầy người hoặc đang đánh quá Round 1 (trừ reconnect).
function M.match_join_attempt(context, dispatcher, tick, state, presence, metadata)
    if state.phase == PHASE_ENDED then
        return state, false, "Trận đấu đã kết thúc"
    end

    local is_reconnect = (state.players[presence.user_id] ~= nil)
    if not is_reconnect then
        if (state.current_round or 0) > 1 and count_table_keys(state.presences) >= state.min_players then
            return state, false, "Trận đấu theo Round đã bắt đầu"
        end
        if count_table_keys(state.presences) >= state.max_players then
            return state, false, "Phòng đã đầy " .. tostring(state.max_players) .. " người chơi"
        end
    end

    return state, true
end

-- [Nakama Callback 3/7] Thêm người chơi vào phòng, phân đội Red/Blue, cấp điểm spawn & tiền khởi điểm $1000; tự bắt đầu Round 1 khi đủ min_players.
function M.match_join(context, dispatcher, tick, state, presences)
    state.empty_ticks = 0

    local used_indices = {}
    for uid, pl in pairs(state.players) do
        if state.presences[uid] ~= nil and pl.pos ~= nil and pl.pos.spawnIndex ~= nil then
            used_indices[tostring(pl.team or "Solo") .. ":" .. tostring(pl.pos.spawnIndex)] = true
        end
    end

    for _, p in ipairs(presences) do
        state.presences[p.user_id] = p
        local existing = state.players[p.user_id]
        if existing == nil then
            local team = assign_team(state)
            local spawn_pos = pick_safe_spawn(state, team, p.user_id, used_indices)
            local initial_hp = (state.phase == PHASE_WAITING or state.phase == PHASE_BUY) and 100 or 0
            state.players[p.user_id] = {
                userId = p.user_id,
                username = p.username,
                team = team,
                hp = initial_hp,
                armor = 0,
                money = STARTING_MONEY,
                round_wins = 0,
                win_streak = 0,
                loss_streak = 0,
                last_round_reward = 0,
                last_reward_reason = "",
                equipped_weapon = "fn_five_seven",
                owned_weapons = { fn_five_seven = true },
                survived_last_round = false,
                kills = 0,
                deaths = 0,
                assists = 0,
                ready = false,
                respawn_ticks = 0,
                spawn_shield_ticks = 0,
                last_move_tick = tick,
                last_shoot_tick = -100,
                last_damage_tick = -100,
                last_chat_tick = -100,
                last_buy_tick = -100,
                chat_tokens = CHAT_BURST,
                shot_tokens = SHOT_BURST_TOKENS,
                damage_tokens = DAMAGE_BURST_TOKENS,
                shot_relay_tokens = SHOT_RELAY_BURST,
                shot_history = {},
                consumed_seqs = {},
                weapon_switch_tick = -100,
                last_shot = nil,
                move_speed = 0,
                rejected_hits = 0,
                recent_attackers = {},
                pos = spawn_pos
            }
        else
            existing.username = p.username or existing.username
            if state.phase == PHASE_WAITING or state.phase == PHASE_BUY then
                existing.hp = 100
                existing.pos = pick_safe_spawn(state, existing.team, p.user_id, used_indices)
            end
        end

        broadcast_match_state(dispatcher, state, { p })
    end

    if state.phase == PHASE_WAITING and count_table_keys(state.presences) >= state.min_players then
        start_new_round(dispatcher, state, tick)
    else
        broadcast_match_state(dispatcher, state, nil)
        update_label(dispatcher, state)
    end

    return state
end

-- [Nakama Callback 4/7] Xử lý người chơi thoát giữa trận: nếu đội/đối thủ rời hết khi đang PvP thì xử thắng forfeit (OpponentLeft) và lưu MMR.
function M.match_leave(context, dispatcher, tick, state, presences)
    for _, p in ipairs(presences) do
        state.presences[p.user_id] = nil
    end

    local online_count = count_table_keys(state.presences)

    -- Khi đã vào trận PvP (>= 2 người) mà đối thủ out giữa chừng -> kết thúc & xử thắng cho người ở lại
    if state.min_players >= 2 and state.phase ~= PHASE_WAITING and state.phase ~= PHASE_ENDED and online_count >= 1 then
        if is_team_mode(state.game_mode) then
            local red_online, blue_online = 0, 0
            for uid, _ in pairs(state.presences) do
                local pl = state.players[uid]
                if pl ~= nil then
                    if pl.team == "Red" then red_online = red_online + 1
                    elseif pl.team == "Blue" then blue_online = blue_online + 1 end
                end
            end
            if red_online == 0 and blue_online > 0 then
                state.team_scores.Blue = math.max(state.team_scores.Blue or 0, state.rounds_to_win or ROUNDS_TO_WIN)
                nk.logger_info("[fps_match] OpponentLeft -> Team Blue wins by forfeit")
                transition_to_ended(context, dispatcher, state, nil, "Blue", "OpponentLeft")
                return state
            elseif blue_online == 0 and red_online > 0 then
                state.team_scores.Red = math.max(state.team_scores.Red or 0, state.rounds_to_win or ROUNDS_TO_WIN)
                nk.logger_info("[fps_match] OpponentLeft -> Team Red wins by forfeit")
                transition_to_ended(context, dispatcher, state, nil, "Red", "OpponentLeft")
                return state
            end
        elseif online_count == 1 then
            local remaining_uid = next(state.presences)
            if remaining_uid ~= nil and state.players[remaining_uid] ~= nil then
                local pl = state.players[remaining_uid]
                pl.round_wins = math.max(pl.round_wins or 0, state.rounds_to_win or ROUNDS_TO_WIN)
                nk.logger_info(string.format("[fps_match] OpponentLeft -> %s (%s) wins by forfeit",
                    tostring(pl.username), tostring(remaining_uid)))
                transition_to_ended(context, dispatcher, state, remaining_uid, nil, "OpponentLeft")
                return state
            end
        end
    end

    if state.phase == PHASE_BUY and (state.current_round or 0) <= 1 and online_count < state.min_players then
        state.phase = PHASE_WAITING
        state.current_round = 0
        state.buy_ticks = BUY_PHASE_TICKS
    end

    if online_count > 0 then
        broadcast_match_state(dispatcher, state, nil)
    end
    update_label(dispatcher, state)
    return state
end

-- [Anti-Cheat Hitbox] Tính bán kính dung sai bù trễ mạng (lag compensation) dựa trên vận tốc di chuyển hiện tại của mục tiêu.
local function lag_tolerance(target)
    local speed = math.min(target.move_speed or 0, MAX_MOVE_SPEED)
    return LAG_BASE_TOLERANCE + speed * LAG_SECONDS
end

local function clean_key(raw)
    if type(raw) ~= "string" then return nil end
    return string.lower((raw:gsub("^%s+", ""):gsub("%s+$", "")))
end

local function resolve_weapon_id(raw)
    local key = clean_key(raw)
    return key and WEAPON_ALIASES[key] or nil
end

local function vec(x, y, z) return { x = x, y = y, z = z } end
local function vsub(a, b) return vec(a.x - b.x, a.y - b.y, a.z - b.z) end
local function vdot(a, b) return a.x * b.x + a.y * b.y + a.z * b.z end

local function point_ray_distance(origin, dir, p)
    local op = vsub(p, origin)
    local t = vdot(op, dir)
    local cx = origin.x + dir.x * t
    local cy = origin.y + dir.y * t
    local cz = origin.z + dir.z * t
    local dx, dy, dz = p.x - cx, p.y - cy, p.z - cz
    return math.sqrt(dx * dx + dy * dy + dz * dz), t
end

local function rotate_by_inverse(qx, qy, qz, qw, v)
    local ux, uy, uz = -qx, -qy, -qz
    local tx = 2 * (uy * v.z - uz * v.y)
    local ty = 2 * (uz * v.x - ux * v.z)
    local tz = 2 * (ux * v.y - uy * v.x)
    return vec(
        v.x + qw * tx + (uy * tz - uz * ty),
        v.y + qw * ty + (uz * tx - ux * tz),
        v.z + qw * tz + (ux * ty - uy * tx)
    )
end

-- [Anti-Cheat Hình học] Kiểm tra đoạn tia đạn [p0, p1] có bị hộp vật cản OBB (map_occluders.lua) chắn tầm nhìn hay không (chống bắn xuyên tường).
local function segment_hits_box(p0, p1, box)
    local center = vec(box[1], box[2], box[3])
    local hx = math.max(0, box[4] - OCCLUDER_SHRINK)
    local hy = math.max(0, box[5] - OCCLUDER_SHRINK)
    local hz = math.max(0, box[6] - OCCLUDER_SHRINK)
    if hx <= 0 or hy <= 0 or hz <= 0 then return false end

    local qx, qy, qz, qw = box[7] or 0, box[8] or 0, box[9] or 0, box[10] or 1
    local a = rotate_by_inverse(qx, qy, qz, qw, vsub(p0, center))
    local b = rotate_by_inverse(qx, qy, qz, qw, vsub(p1, center))

    if math.abs(a.x) <= hx and math.abs(a.y) <= hy and math.abs(a.z) <= hz then
        return false
    end

    local d = vsub(b, a)
    local tmin, tmax = 0.0, 1.0
    local axes = { { a.x, d.x, hx }, { a.y, d.y, hy }, { a.z, d.z, hz } }
    for i = 1, 3 do
        local s, dd, h = axes[i][1], axes[i][2], axes[i][3]
        if math.abs(dd) < 1e-9 then
            if s < -h or s > h then return false end
        else
            local t1 = (-h - s) / dd
            local t2 = (h - s) / dd
            if t1 > t2 then t1, t2 = t2, t1 end
            if t1 > tmin then tmin = t1 end
            if t2 < tmax then tmax = t2 end
            if tmin > tmax then return false end
        end
    end
    return tmin < 0.98
end

-- [Anti-Cheat Wallhack] Duyệt toàn bộ khối che chắn của bản đồ để xác nhận giữa người bắn và mục tiêu có đường ngắm thẳng (Line of Sight).
local function has_line_of_sight(map_name, p0, p1)
    local boxes = MAP_OCCLUDERS[map_name]
    if type(boxes) ~= "table" then return true end
    for i = 1, #boxes do
        if segment_hits_box(p0, p1, boxes[i]) then
            return false
        end
    end
    return true
end

local function normalize_dir(x, y, z)
    if not (is_finite_number(x) and is_finite_number(y) and is_finite_number(z)) then return nil end
    local len = math.sqrt(x * x + y * y + z * z)
    if len < 1e-4 then return nil end
    return vec(x / len, y / len, z / len)
end

local function equip_weapon(player, weapon_id, tick)
    if weapon_id == nil or WEAPONS[weapon_id] == nil then return false end
    if not (player.owned_weapons and player.owned_weapons[weapon_id]) then return false end
    if player.equipped_weapon ~= weapon_id then
        player.equipped_weapon = weapon_id
    end
    return true
end

local function equip_by_class(player, raw_class, tick)
    local cls = clean_key(raw_class)
    if cls == nil then return end
    if not WEAPON_CLASSES[cls] then
        local id = resolve_weapon_id(cls)
        if id then equip_weapon(player, id, tick) end
        return
    end
    local current = WEAPONS[player.equipped_weapon]
    if current and current.class == cls then return end
    for _, id in ipairs(owned_weapons_array(player)) do
        if WEAPONS[id] and WEAPONS[id].class == cls then
            equip_weapon(player, id, tick)
            return
        end
    end
end

-- [Server-Authoritative Vũ khí] Xác định khẩu súng hợp lệ người chơi đang sở hữu để tra bảng sát thương chuẩn phía Server (không tin damage từ Client).
local function resolve_attacker_weapon(player, claimed_weapon_id)
    local owned = player.owned_weapons or { fn_five_seven = true }
    local key = clean_key(claimed_weapon_id)
    if key ~= nil then
        if WEAPONS[key] ~= nil and owned[key] == true then
            player.equipped_weapon = key
            return key, WEAPONS[key]
        end
        if WEAPON_CLASSES[key] then
            local cur = WEAPONS[player.equipped_weapon]
            if cur ~= nil and cur.class == key and owned[player.equipped_weapon] == true then
                return player.equipped_weapon, cur
            end
            for _, id in ipairs(owned_weapons_array(player)) do
                if WEAPONS[id] ~= nil and WEAPONS[id].class == key then
                    player.equipped_weapon = id
                    return id, WEAPONS[id]
                end
            end
        else
            local alias_id = WEAPON_ALIASES[key]
            if alias_id ~= nil and WEAPONS[alias_id] ~= nil and owned[alias_id] == true then
                player.equipped_weapon = alias_id
                return alias_id, WEAPONS[alias_id]
            end
        end
    end

    local eq_id = player.equipped_weapon
    if eq_id ~= nil and WEAPONS[eq_id] ~= nil and owned[eq_id] == true then
        return eq_id, WEAPONS[eq_id]
    end
    return DEFAULT_WEAPON, WEAPONS[DEFAULT_WEAPON]
end

-- [Anti-Cheat Bắn trúng] Đối chiếu gói OP_DAMAGE với lịch sử phát bắn OP_SHOOT (seq, số mục tiêu tối đa/viên, góc nón ngắm) để chặn hack bắn ảo.
local function verify_shot_for_damage(sender_player, target, target_id, weapon, dmg_seq, dist, tick)
    sender_player.shot_history = sender_player.shot_history or {}
    sender_player.consumed_seqs = sender_player.consumed_seqs or {}

    local matched = nil
    for i = #sender_player.shot_history, 1, -1 do
        local entry = sender_player.shot_history[i]
        if entry ~= nil and (tick - (entry.tick or 0)) <= SHOT_HISTORY_TTL_TICKS then
            if dmg_seq > 0 then
                if entry.seq == dmg_seq then
                    matched = entry
                    break
                end
            else
                if not entry.hits[target_id] and (entry.hit_count or 0) < (weapon.maxTargetsPerShot or 1) then
                    matched = entry
                    break
                end
            end
        end
    end

    if matched ~= nil then
        if matched.hits[target_id] then
            return false, "duplicate_shot_target", nil
        end
        if (matched.hit_count or 0) >= (weapon.maxTargetsPerShot or 1) then
            return false, "max_targets_exceeded", nil
        end

        if dist > 18.0 and matched.dir ~= nil and target.pos ~= nil then
            local tp = target.pos
            local op = matched.origin
            if is_finite_number(tp.x) and is_finite_number(tp.y) and is_finite_number(tp.z)
                and is_finite_number(op.x) and is_finite_number(op.y) and is_finite_number(op.z) then
                local body_vec = vsub(vec(tp.x, tp.y + BODY_CENTER_Y, tp.z), op)
                local head_vec = vsub(vec(tp.x, tp.y + HEAD_CENTER_Y, tp.z), op)
                local body_len = math.sqrt(vdot(body_vec, body_vec))
                local head_len = math.sqrt(vdot(head_vec, head_vec))
                local cos_body = body_len > 0.001 and (vdot(body_vec, matched.dir) / body_len) or 1.0
                local cos_head = head_len > 0.001 and (vdot(head_vec, matched.dir) / head_len) or 1.0
                if math.max(cos_body, cos_head) < VIEW_CONE_MIN_COS then
                    return false, "outside_aim_cone", nil
                end
            end
        end

        matched.hits[target_id] = true
        matched.hit_count = (matched.hit_count or 0) + 1
        if dmg_seq > 0 then
            sender_player.consumed_seqs[dmg_seq] = tick
        end
        return true, nil, matched.origin
    end

    if dmg_seq > 0 and sender_player.consumed_seqs[dmg_seq] == nil and dist <= 25.0 then
        for seq_key, used_tick in pairs(sender_player.consumed_seqs) do
            if (tick - used_tick) > 100 then
                sender_player.consumed_seqs[seq_key] = nil
            end
        end
        sender_player.consumed_seqs[dmg_seq] = tick
        return true, nil, nil
    end

    return false, "missing_shot_record", nil
end

-- [Chat] Lọc ký tự điều khiển và cắt độ dài UTF-8 an toàn tối đa 480 byte trước khi phát tin nhắn chat.
local function sanitize_chat(text)
    if type(text) ~= "string" then return nil end
    text = text:gsub("%c", " "):gsub("^%s+", ""):gsub("%s+$", "")
    if #text > CHAT_MAX_BYTES then
        text = text:sub(1, CHAT_MAX_BYTES)
        local i = #text
        while i > 0 do
            local b = text:byte(i)
            if b < 0x80 then break end
            if b >= 0xC0 then
                local need = (b >= 0xF0 and 4) or (b >= 0xE0 and 3) or 2
                if #text - i + 1 < need then text = text:sub(1, i - 1) end
                break
            end
            i = i - 1
        end
    end
    if text == "" then return nil end
    return text
end

local function validate_hit(state, shooter, target, claimed_headshot, tick)
    local shot = shooter.last_shot
    if shot == nil then return false, false, "no_shot" end
    if tick - shot.tick > SHOT_VALID_TICKS then return false, false, "shot_expired" end
    if shot.hits[target.userId] then return false, false, "duplicate_hit" end

    local weapon = WEAPONS[shot.weapon_id]
    if weapon == nil then return false, false, "bad_weapon" end
    if shot.hit_count >= weapon.maxTargetsPerShot then return false, false, "too_many_targets" end

    local tp = target.pos or {}
    if not (is_finite_number(tp.x) and is_finite_number(tp.y) and is_finite_number(tp.z)) then
        return false, false, "bad_target_pos"
    end

    local body = vec(tp.x, tp.y + BODY_CENTER_Y, tp.z)
    local head = vec(tp.x, tp.y + HEAD_CENTER_Y, tp.z)
    local d_body, t_body = point_ray_distance(shot.origin, shot.dir, body)
    local d_head, t_head = point_ray_distance(shot.origin, shot.dir, head)

    local t_near = math.min(t_body, t_head)
    if t_near < -1.0 then return false, false, "behind_shooter" end
    if t_near > weapon.maxRange + 5 then return false, false, "out_of_range" end

    local spread_tan = math.tan(math.rad(weapon.spreadDeg))
    local lag = lag_tolerance(target)
    local tol_body = BODY_RADIUS + lag + math.max(0, t_body) * spread_tan
    local tol_head = HEAD_RADIUS + lag + math.max(0, t_head) * spread_tan
    local body_on_ray = d_body <= tol_body
    local head_on_ray = d_head <= tol_head
    if not body_on_ray and not head_on_ray then return false, false, "off_ray" end

    local body_visible = body_on_ray and has_line_of_sight(state.map_name, shot.origin, body)
    local head_visible = head_on_ray and has_line_of_sight(state.map_name, shot.origin, head)
    if not body_visible and not head_visible then return false, false, "blocked_by_wall" end

    local is_headshot = (claimed_headshot == true) and head_visible and (d_head <= d_body + 0.35)

    shot.hits[target.userId] = true
    shot.hit_count = shot.hit_count + 1
    return true, is_headshot, nil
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

local function broadcast_player_equip(dispatcher, state, sender_id, weapon_id, sender_presence)
    local targets = {}
    for uid, pres in pairs(state.presences) do
        if uid ~= sender_id then table.insert(targets, pres) end
    end
    if #targets > 0 then
        dispatcher.broadcast_message(OP_EQUIP, nk.json_encode({
            userId = sender_id,
            weaponId = weapon_id or DEFAULT_WEAPON
        }), targets, sender_presence)
    end
end

-- [Shop PvP] Gửi phản hồi riêng (OP_BUY) báo kết quả mua súng/giáp và số tiền/trang bị mới nhất cho đúng người mua.
local function send_buy_response(dispatcher, target_presence, player, ok_flag, item_type, item_id, msg_text)
    dispatcher.broadcast_message(OP_BUY, nk.json_encode({
        ok = ok_flag,
        itemType = item_type or "",
        itemId = item_id or "",
        money = player.money or 0,
        armor = player.armor or 0,
        equippedWeapon = player.equipped_weapon or "fn_five_seven",
        ownedWeapons = owned_weapons_array(player),
        message = msg_text or ""
    }), { target_presence })
end

-- [Nakama Callback 5/7 - Vòng lặp 20Hz] Điều phối vòng đời trận đấu (Waiting/Buy/InProgress/RoundEnd/Ended) và xử lý toàn bộ OpCode 1..10 từ Client.
function M.match_loop(context, dispatcher, tick, state, messages)
    local online_count = count_table_keys(state.presences)

    -- 1. Quản lý phòng trống có grace window cho reconnect
    if online_count == 0 then
        state.empty_ticks = state.empty_ticks + 1
        local max_empty = (state.phase ~= PHASE_WAITING) and EMPTY_IN_PROGRESS_TICKS or EMPTY_WAITING_TICKS
        if state.phase == PHASE_ENDED or state.empty_ticks >= max_empty then
            if has_match_activity(state) and not state.result_saved then
                save_and_push_match_result(context, context.match_id, state)
            end
            return nil
        end
        return state
    end
    state.empty_ticks = 0

    -- 2. Giai đoạn Post-Match (giữ phòng sau OP_ENDED để client kịp nhận MMR)
    if state.phase == PHASE_ENDED then
        state.post_match_ticks = state.post_match_ticks - 1
        if state.post_match_ticks <= 0 then
            return nil
        end
        return state
    end

    -- 3. Giai đoạn BuyPhase -> InProgress
    if state.phase == PHASE_BUY then
        state.buy_ticks = (state.buy_ticks or 0) - 1
        if state.buy_ticks <= 0 then
            state.phase = PHASE_IN_PROGRESS
            state.ticks_remaining = ROUND_DURATION_TICKS
            broadcast_match_state(dispatcher, state, nil)
            update_label(dispatcher, state)
        elseif state.buy_ticks % TICK_RATE == 0 then
            broadcast_match_state(dispatcher, state, nil)
        end
    elseif state.phase == PHASE_ROUND_END then
        state.round_end_ticks = (state.round_end_ticks or 0) - 1
        if state.round_end_ticks <= 0 then
            if has_match_winner(state) then
                transition_to_ended(context, dispatcher, state)
                return state
            else
                start_new_round(dispatcher, state, tick)
            end
        elseif state.round_end_ticks % TICK_RATE == 0 then
            broadcast_match_state(dispatcher, state, nil)
        end
    end

    -- 4. Xử lý gói tin từ client
    for _, msg in ipairs(messages) do
        local sender_id = msg.sender and msg.sender.user_id or nil
        local sender_player = sender_id and state.players[sender_id] or nil

        if sender_player ~= nil and state.presences[sender_id] ~= nil then
            if msg.op_code == OP_PLAYER_READY and (state.phase == PHASE_WAITING or state.phase == PHASE_BUY) then
                sender_player.ready = true
                if state.phase == PHASE_WAITING and online_count >= state.min_players then
                    start_new_round(dispatcher, state, tick)
                elseif state.phase == PHASE_BUY then
                    local all_ready = true
                    for uid, _ in pairs(state.presences) do
                        if not state.players[uid].ready then
                            all_ready = false
                            break
                        end
                    end
                    if all_ready and state.buy_ticks > TICK_RATE then
                        state.buy_ticks = TICK_RATE
                    end
                    broadcast_match_state(dispatcher, state, nil)
                end

            elseif msg.op_code == OP_EQUIP then
                local ok, eq_data = decode_match_json(msg.data)
                if ok and type(eq_data) == "table" then
                    if equip_weapon(sender_player, resolve_weapon_id(eq_data.weaponId), tick) then
                        broadcast_player_equip(dispatcher, state, sender_id, sender_player.equipped_weapon, msg.sender)
                    end
                end

            elseif msg.op_code == OP_BUY then
                local ok, buy_data = decode_match_json(msg.data)
                if ok and type(buy_data) == "table" then
                    local item_type = tostring(buy_data.itemType or "")
                    local item_id = tostring(buy_data.itemId or "")

                    if (tick - (sender_player.last_buy_tick or -100)) < BUY_COOLDOWN_TICKS then
                        send_buy_response(dispatcher, msg.sender, sender_player, false, item_type, item_id, "Mua quá nhanh. Thử lại sau.")
                    elseif sender_player.hp <= 0 then
                        send_buy_response(dispatcher, msg.sender, sender_player, false, item_type, item_id, "Bạn đã bị hạ trong round này.")
                    elseif not is_buy_window_open(state) then
                        send_buy_response(dispatcher, msg.sender, sender_player, false, item_type, item_id, "Đã hết thời gian mua đồ! Chờ Round sau.")
                    else
                        sender_player.last_buy_tick = tick
                        if item_type == "armor" then
                            local cur_armor = sender_player.armor or 0
                            if cur_armor >= ARMOR_MAX then
                                send_buy_response(dispatcher, msg.sender, sender_player, false, "armor", "tactical_armor", "Giáp đã đầy (50/50)!")
                            else
                                local cost = (cur_armor > 0) and ARMOR_REPAIR_PRICE or ARMOR_PRICE
                                if (sender_player.money or 0) < cost then
                                    send_buy_response(dispatcher, msg.sender, sender_player, false, "armor", "tactical_armor",
                                        string.format("Không đủ tiền! Cần $%d.", cost))
                                else
                                    sender_player.money = sender_player.money - cost
                                    sender_player.armor = ARMOR_MAX
                                    send_buy_response(dispatcher, msg.sender, sender_player, true, "armor", "tactical_armor",
                                        string.format("Đã trang bị Giáp (+50 AP) [-$%d]", cost))
                                    broadcast_match_state(dispatcher, state, nil)
                                end
                            end
                        elseif item_type == "weapon" then
                            local shop_entry = SHOP_ITEMS[item_id]
                            if shop_entry == nil then
                                send_buy_response(dispatcher, msg.sender, sender_player, false, "weapon", item_id, "Vũ khí không tồn tại trong Shop.")
                            else
                                sender_player.owned_weapons = sender_player.owned_weapons or { fn_five_seven = true }
                                if sender_player.owned_weapons[item_id] == true then
                                    equip_weapon(sender_player, item_id, tick)
                                    broadcast_player_equip(dispatcher, state, sender_id, sender_player.equipped_weapon, msg.sender)
                                    send_buy_response(dispatcher, msg.sender, sender_player, true, "weapon", item_id, "Đã chuyển sang " .. item_id)
                                    broadcast_match_state(dispatcher, state, nil)
                                elseif (sender_player.money or 0) < shop_entry.price then
                                    send_buy_response(dispatcher, msg.sender, sender_player, false, "weapon", item_id,
                                        string.format("Không đủ tiền! Cần $%d.", shop_entry.price))
                                else
                                    sender_player.money = sender_player.money - shop_entry.price
                                    if item_id ~= "fn_five_seven" then
                                        local new_owned = { fn_five_seven = true }
                                        new_owned[item_id] = true
                                        sender_player.owned_weapons = new_owned
                                    else
                                        sender_player.owned_weapons.fn_five_seven = true
                                        sender_player.owned_weapons[item_id] = true
                                    end
                                    equip_weapon(sender_player, item_id, tick)
                                    broadcast_player_equip(dispatcher, state, sender_id, sender_player.equipped_weapon, msg.sender)
                                    send_buy_response(dispatcher, msg.sender, sender_player, true, "weapon", item_id,
                                        string.format("Đã mua %s [-$%d]", item_id, shop_entry.price))
                                    broadcast_match_state(dispatcher, state, nil)
                                end
                            end
                        end
                    end
                end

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

                        if dist <= max_dist or dt_sec > 2.0 then
                            local prev_pos = sender_player.pos or {}
                            local sanitized = {
                                userId = sender_id,
                                x = round2(new_x),
                                y = round2(new_y),
                                z = round2(new_z),
                                qx = round3(is_finite_number(pos.qx) and pos.qx or 0),
                                qy = round3(is_finite_number(pos.qy) and pos.qy or 0),
                                qz = round3(is_finite_number(pos.qz) and pos.qz or 0),
                                qw = round3(is_finite_number(pos.qw) and pos.qw or 1),
                                vx = round2(is_finite_number(pos.vx) and clamp(pos.vx, -60, 60) or 0),
                                vy = round2(is_finite_number(pos.vy) and clamp(pos.vy, -85, 60) or 0),
                                vz = round2(is_finite_number(pos.vz) and clamp(pos.vz, -60, 60) or 0),
                                ry = round2(is_finite_number(pos.ry) and pos.ry or 0),
                                t = round2(is_finite_number(pos.t) and pos.t or 0)
                            }
                            local inst_speed = (dt_sec <= 2.0) and math.min(dist / dt_sec, MAX_MOVE_SPEED) or 0
                            sender_player.move_speed = 0.6 * (sender_player.move_speed or 0) + 0.4 * inst_speed
                            sender_player.pos = sanitized
                            sender_player.last_move_tick = tick

                            local yaw_delta = math.abs((sanitized.ry or 0) - (prev_pos.ry or 0))
                            local is_idle_move = dist < 0.02 and yaw_delta < 0.8 and math.abs(sanitized.vx) < 0.1 and math.abs(sanitized.vz) < 0.1
                            local since_bcast = tick - (sender_player.last_move_broadcast_tick or -100)
                            if not is_idle_move or since_bcast >= 10 then
                                sender_player.last_move_broadcast_tick = tick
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
                end

            elseif msg.op_code == OP_SHOOT and state.phase == PHASE_IN_PROGRESS then
                if sender_player.hp > 0 then
                    local ok, shot = decode_match_json(msg.data)
                    if ok and type(shot) == "table" then
                        local weapon_id, weapon = resolve_attacker_weapon(sender_player, shot.weaponId)
                        local elapsed_sec = math.max(0, (tick - (sender_player.last_shoot_tick or tick)) / TICK_RATE)
                        local relay_interval = math.max(0.03, (weapon.fireIntervalSec or 0.1) * 0.5)
                        sender_player.shot_relay_tokens = math.min(
                            SHOT_RELAY_BURST,
                            (sender_player.shot_relay_tokens or SHOT_RELAY_BURST) + elapsed_sec / relay_interval
                        )
                        if sender_player.shot_relay_tokens >= 1.0 then
                            sender_player.shot_relay_tokens = sender_player.shot_relay_tokens - 1.0
                            sender_player.last_shoot_tick = tick

                            local ox = is_finite_number(shot.ox) and shot.ox or sender_player.pos.x
                            local oy = is_finite_number(shot.oy) and shot.oy or (sender_player.pos.y + MUZZLE_HEIGHT_Y)
                            local oz = is_finite_number(shot.oz) and shot.oz or sender_player.pos.z
                            local dx = is_finite_number(shot.dx) and shot.dx or 0
                            local dy = is_finite_number(shot.dy) and shot.dy or 0
                            local dz = is_finite_number(shot.dz) and shot.dz or 1
                            local dir = normalize_dir(dx, dy, dz) or vec(0, 0, 1)

                            sender_player.shot_history = sender_player.shot_history or {}
                            table.insert(sender_player.shot_history, {
                                seq = tonumber(shot.seq) or 0,
                                tick = tick,
                                weapon_id = weapon_id,
                                origin = vec(ox, oy, oz),
                                dir = dir,
                                hits = {},
                                hit_count = 0
                            })
                            while #sender_player.shot_history > SHOT_HISTORY_SIZE do
                                table.remove(sender_player.shot_history, 1)
                            end

                            local sanitized_shot = {
                                userId = sender_id,
                                weaponId = weapon.class,
                                ox = ox, oy = oy, oz = oz,
                                dx = dir.x, dy = dir.y, dz = dir.z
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

                        local _, weapon = resolve_attacker_weapon(sender_player, dmg_data.weaponId)

                        local elapsed_sec = math.max(0, (tick - (sender_player.last_damage_tick or tick)) / TICK_RATE)
                        local effective_interval = math.max(0.04, (weapon.fireIntervalSec or 0.1) * 0.70)
                        sender_player.damage_tokens = math.min(
                            DAMAGE_BURST_TOKENS,
                            (sender_player.damage_tokens or DAMAGE_BURST_TOKENS) + elapsed_sec / effective_interval
                        )

                        local fire_ok = sender_player.damage_tokens >= 1.0
                        local dist = distance_3d(sender_player.pos, target.pos)
                        local range_ok = dist <= (weapon.maxRange + 25)
                        local dmg_seq = tonumber(dmg_data.seq) or 0
                        local shot_ok, shot_reject_reason, matched_origin = verify_shot_for_damage(
                            sender_player, target, target_id, weapon, dmg_seq, dist, tick)

                        local los_ok = true
                        local map_boxes = MAP_OCCLUDERS[state.map_name]
                        if type(map_boxes) == "table" and #map_boxes > 0 then
                            local sp = sender_player.pos or {}
                            local tp = target.pos or {}
                            if is_finite_number(sp.x) and is_finite_number(sp.y) and is_finite_number(sp.z)
                                and is_finite_number(tp.x) and is_finite_number(tp.y) and is_finite_number(tp.z) then
                                local eye = vec(sp.x, sp.y + HEAD_CENTER_Y * 0.85, sp.z)
                                local body = vec(tp.x, tp.y + BODY_CENTER_Y, tp.z)
                                local head = vec(tp.x, tp.y + HEAD_CENTER_Y, tp.z)
                                los_ok = has_line_of_sight(state.map_name, eye, body) or has_line_of_sight(state.map_name, eye, head)
                                if not los_ok and matched_origin ~= nil and distance_3d(matched_origin, eye) <= 14.0 then
                                    los_ok = has_line_of_sight(state.map_name, matched_origin, body)
                                        or has_line_of_sight(state.map_name, matched_origin, head)
                                end
                            end
                        end

                        if not fire_ok or not range_ok or not shot_ok or not los_ok then
                            sender_player.rejected_hits = (sender_player.rejected_hits or 0) + 1
                            local reject_reason = not fire_ok and "rate_limit"
                                or (not range_ok and "out_of_range"
                                or (not shot_ok and tostring(shot_reject_reason) or "blocked_by_wall"))
                            nk.logger_warn(string.format("[fps_match] reject hit %s -> %s (%s, dist=%.1f, seq=%d, tokens=%.2f)",
                                tostring(sender_id), tostring(target_id), reject_reason, dist, dmg_seq, tonumber(sender_player.damage_tokens) or 0))
                        else
                            sender_player.damage_tokens = sender_player.damage_tokens - 1
                            sender_player.last_damage_tick = tick
                            local is_headshot = (dmg_data.isHeadshot == true) or (dmg_data.hitZone == "head")
                            local raw_damage = weapon.baseDamage
                            if is_headshot then
                                raw_damage = math.floor(weapon.baseDamage * weapon.headshotMultiplier)
                            end

                            -- Xử lý Giáp: +50 AP, giảm 35% sát thương, có thể bể khi hết giáp
                            local cur_armor = target.armor or 0
                            local armor_absorbed = 0
                            local armor_broken = false
                            local hp_damage = raw_damage
                            if cur_armor > 0 and raw_damage > 0 then
                                local desired_absorb = math.max(1, math.ceil(raw_damage * ARMOR_REDUCTION))
                                armor_absorbed = math.min(cur_armor, desired_absorb)
                                target.armor = cur_armor - armor_absorbed
                                armor_broken = (target.armor == 0)
                                hp_damage = math.max(1, raw_damage - armor_absorbed)
                            end

                            target.recent_attackers = target.recent_attackers or {}
                            target.recent_attackers[sender_id] = tick

                            target.hp = math.max(0, target.hp - hp_damage)
                            local killed = (target.hp == 0)

                            if killed then
                                sender_player.kills = sender_player.kills + 1
                                local reward = KILL_REWARD + (is_headshot and HEADSHOT_KILL_BONUS or 0)
                                sender_player.money = math.min(MAX_MONEY, (sender_player.money or 0) + reward)
                                target.deaths = target.deaths + 1
                                target.respawn_ticks = 0
                                target.armor = 0
                                nk.logger_info(string.format("[fps_match] Kill: %s -> %s (%s, dmg=%d, hs=%s)",
                                    tostring(sender_player.username), tostring(target.username), tostring(weapon.class), hp_damage, tostring(is_headshot)))

                                for assist_uid, hit_tick in pairs(target.recent_attackers) do
                                    if assist_uid ~= sender_id and (tick - hit_tick) <= ASSIST_WINDOW_TICKS then
                                        local assister = state.players[assist_uid]
                                        if assister ~= nil then
                                            assister.assists = (assister.assists or 0) + 1
                                        end
                                    end
                                end
                                target.recent_attackers = {}
                            end

                            local attacker_score = compute_player_score(sender_player)

                            dispatcher.broadcast_message(OP_DAMAGE, nk.json_encode({
                                attackerId = sender_id,
                                targetId = target_id,
                                targetUserId = target_id,
                                weaponId = weapon.class,
                                hitZone = is_headshot and "head" or "body",
                                isHeadshot = is_headshot,
                                damage = hp_damage,
                                newHp = target.hp,
                                newArmor = target.armor or 0,
                                armorAbsorbed = armor_absorbed,
                                armorBroken = armor_broken,
                                attackerMoney = sender_player.money or 0,
                                killed = killed,
                                attackerKills = sender_player.kills,
                                attackerAssists = sender_player.assists or 0,
                                attackerScore = attacker_score,
                                targetDeaths = target.deaths,
                                teamScores = state.team_scores
                            }))

                            if killed then
                                local round_finished = check_round_end(context, dispatcher, state)
                                if not round_finished then
                                    broadcast_match_state(dispatcher, state, nil)
                                end
                            end
                        end
                    end
                end

            elseif msg.op_code == OP_CHAT then
                local elapsed = tick - (sender_player.last_chat_tick or tick)
                sender_player.chat_tokens = math.min(CHAT_BURST,
                    (sender_player.chat_tokens or CHAT_BURST) + elapsed / CHAT_REFILL_TICKS)
                sender_player.last_chat_tick = tick
                if sender_player.chat_tokens >= 1 then
                    local ok, chat_data = decode_match_json(msg.data)
                    local clean = (ok and type(chat_data) == "table") and sanitize_chat(chat_data.text) or nil
                    if clean ~= nil then
                        sender_player.chat_tokens = sender_player.chat_tokens - 1
                        local raw_ch = (type(chat_data.channel) == "string") and string.lower(chat_data.channel) or "all"
                        local is_team_chat = (raw_ch == "team") and is_team_mode(state.game_mode)
                        local recipients = nil
                        if is_team_chat then
                            recipients = {}
                            for uid, pres in pairs(state.presences) do
                                local pl = state.players[uid]
                                if pl ~= nil and pl.team == sender_player.team then
                                    table.insert(recipients, pres)
                                end
                            end
                        end
                        dispatcher.broadcast_message(OP_CHAT, nk.json_encode({
                            userId = sender_id,
                            username = sender_player.username or sender_id,
                            team = sender_player.team or "Solo",
                            channel = is_team_chat and "team" or "all",
                            text = clean,
                            sentAtUnix = os.time()
                        }), recipients)
                    end
                end
            end
        end
    end

    -- 5. Đếm ngược thời gian thi đấu mỗi Round
    if state.phase == PHASE_IN_PROGRESS then
        local prev_grace = is_buy_window_open(state)
        state.ticks_remaining = state.ticks_remaining - 1
        local next_grace = is_buy_window_open(state)
        if prev_grace and not next_grace then
            broadcast_match_state(dispatcher, state, nil)
        end

        if state.ticks_remaining <= 0 then
            resolve_timeout_round_winner(context, dispatcher, state)
            return state
        end
    end

    return state
end

-- [Nakama Callback 6/7] Khi server tắt hoặc hủy phòng đột ngột, kịp thời lưu/đẩy kết quả trận đấu sang GameBackend nếu đã có hoạt động.
function M.match_terminate(context, dispatcher, tick, state, grace_seconds)
    if state ~= nil and has_match_activity(state) and not state.result_saved then
        save_and_push_match_result(context, context.match_id, state)
    end
    return nil
end

-- [Nakama Callback 7/7] Nhận tín hiệu điều khiển ngoài (hiện giữ mặc định để đáp ứng giao diện Match Handler chuẩn Nakama).
function M.match_signal(context, dispatcher, tick, state, data)
    return state, ""
end

return M
