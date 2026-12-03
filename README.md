# FPS Multiplayer Game Backend & Sync System

Hệ thống backend và đồng bộ thời gian thực cho game bắn súng góc nhìn Isometric/FPS, kết hợp giữa **Unity Client (`Isometric`)**, **Nakama Server (Authoritative Lua Runtime)**, **ASP.NET Core Web API (`GameBackend`)** và **PostgreSQL 16**.

---

## 1. Kiến trúc hệ thống

Hệ thống bao gồm 4 thành phần chính giao tiếp với nhau:

* **Unity Client (`Isometric`):** Xử lý gameplay, gửi/nhận trạng thái trận đấu 20Hz qua Nakama WebSocket (`NakamaMatchSync.cs`) và xác thực người chơi qua REST API (`AuthManager.cs`).
* **GameBackend (`ASP.NET Core 10` - Port `5259`):**
  * Quản lý đăng ký, đăng nhập (chạy song song JWT + Nakama; PlayFab ở chế độ optional/graceful degradation), đổi/quên mật khẩu (có giới hạn 5 lần nhập sai OTP), thu hồi phiên (`TokenVersion`, xóa Refresh Token, gọi `nk.session_logout`) và lưu vết IP (`LastLoginIp`, `LastLoginAt`).
  * Cung cấp Internal Sync API (`/api/internal/sync/*`) và ghi trận (`/api/game/matches*`) được bảo vệ bằng `[InternalServerKey]` (header `X-Server-Key` so sánh constant-time), hỗ trợ idempotency chống trùng (`ExternalMatchId` & `IdempotencyKey`), tính điểm MMR/ELO, cập nhật `WinnerUserId`, `RatingDelta`, `WinStreak`.
  * Chạy worker nền `PendingMatchRetryService` (60 giây/lần) gọi Nakama RPC `retry_pending_match_results` để đồng bộ lại các trận nằm trong Outbox nếu `GameBackend` từng tạm gián đoạn.
  * Cung cấp endpoint `/health` kiểm tra kết nối PostgreSQL thực tế qua `PostgresHealthCheck`.
* **Nakama Server (`Docker` - Lua Runtime):**
  * `sync_bridge.lua`: Bắt IP người chơi khi xác thực (`security_audit`), đồng bộ trạng thái tài khoản & thu hồi phiên (`sync_account_status`, `pull_account_from_server`), cung cấp RPC tìm/tạo phòng lọc theo chế độ & map (`find_or_create_fps_match`) và RPC server-only (`submit_match_to_server`, `retry_pending_match_results`).
  * `fps_match.lua`: Authoritative Match Loop **20Hz** với State Machine 4 pha (`Waiting` → `Countdown` 5s → `InProgress` 300s → `Ended` 8s post-match), hỗ trợ chế độ **FFA (`Solo`)** và **TDM (`Red`/`Blue`)**, chống gian lận phía server (bảng vũ khí `WEAPONS`, kiểm tra khoảng cách/tốc độ bắn/spawn shield 2s/anti-teleport `OP_MOVE`), điểm spawn an toàn theo map và cơ chế **Outbox Storage (`pending_match_results`)** trước khi đẩy kết quả sang `GameBackend`.
* **PostgreSQL 16 (`Docker` - Port `127.0.0.1:5433`):**
  * `gameauthdb`: Chứa 2 DbContext của `GameBackend` (`AppDbContext` cho bảng `Users`; `GameDbContext` cho `Seasons`, `Matches`, `MatchParticipants`, `PlayerRatings`, `ChatChannels`, `ChatMessages`).
  * `nakama`: Database nội bộ của Nakama Server (lưu `storage`, `users`, `security_audit`, `pending_match_results`...).

---

## 2. Yêu cầu môi trường (Prerequisites)

Trước khi chạy local, hãy đảm bảo máy đã cài đặt:

* [Docker Desktop](https://www.docker.com/products/docker-desktop/) (hỗ trợ `docker compose`)
* [.NET SDK 10](https://dotnet.microsoft.com/download) & `dotnet-ef` CLI (`dotnet tool install --global dotnet-ef`)
* [Unity Editor](https://unity.com/) (khuyến nghị bản `6000.3.25f1` trở lên) & JetBrains Rider / Visual Studio
* [DBeaver](https://dbeaver.io/) (tùy chọn, dùng để kiểm tra dữ liệu PostgreSQL trực quan)

---

## 3. Hướng dẫn chạy Local

### Bước 1: Cấu hình `.env` & Khởi chạy PostgreSQL + Nakama Server (Docker)

1. Mở terminal tại thư mục `NakamaBackend`.
2. Tạo file `.env` từ `.env.example` (nếu chưa có) và điền đầy đủ các biến bắt buộc (không dùng key mặc định):
   * `POSTGRES_PASSWORD`, `NAKAMA_SOCKET_SERVER_KEY`, `NAKAMA_RUNTIME_HTTP_KEY`, `INTERNAL_SYNC_KEY`
   * `NAKAMA_SESSION_ENCRYPTION_KEY`, `NAKAMA_SESSION_REFRESH_ENCRYPTION_KEY` (chuỗi ngẫu nhiên >= 32 ký tự)
   * `NAKAMA_CONSOLE_USERNAME`, `NAKAMA_CONSOLE_PASSWORD`, `NAKAMA_CONSOLE_SIGNING_KEY`
   * `GAME_BACKEND_URL=http://host.docker.internal:5259`
3. Khởi chạy container:

```bash
cd NakamaBackend
docker compose up -d
```

> **Lưu ý bảo mật cổng:** Port `7350` (HTTP/WebSocket client) mở cho client kết nối; gRPC (`7349`), Console (`7351`) và PostgreSQL (`5433`) chỉ bind vào `127.0.0.1` trên máy host.

4. Kiểm tra log để chắc chắn module Lua đã nạp thành công và healthcheck ổn định:

```bash
docker compose logs --tail 25 nakama
```
> **Kết quả mong đợi:** Xuất hiện dòng `sync_bridge.lua loaded -> GAME_BACKEND_URL=http://host.docker.internal:5259, hasSyncKey=true` và không có lỗi syntax Lua.

*(Lưu ý: Nếu bạn vừa chỉnh sửa `sync_bridge.lua` hoặc `fps_match.lua`, chạy `docker compose restart nakama` để nạp lại).*

---

### Bước 2: Cấu hình Database & Chạy ASP.NET Core `GameBackend`

1. Mở terminal tại thư mục `GameBackend/BackendProject`.
2. Copy `appsettings.Example.json` sang `appsettings.json` (hoặc dùng `dotnet user-secrets` / biến môi trường), đảm bảo cấu hình đúng:
   * `ConnectionStrings:DefaultConnection` trỏ về `Host=127.0.0.1;Port=5433;Database=gameauthdb;Username=postgres;Password=<POSTGRES_PASSWORD>;SSL Mode=Disable`
   * `Nakama:ServerKey`, `Nakama:HttpKey`, `Nakama:InternalSyncKey` trùng khớp với các biến tương ứng trong `NakamaBackend/.env`.
   * `Jwt:Key`, `Jwt:Issuer`, `Jwt:Audience` và `EmailSettings` (nếu test gửi mail thật).
   * `PlayFab:Enabled` (mặc định `true` nếu có `TitleId` & `SecretKey`; đặt `false` hoặc bỏ qua nếu không dùng PlayFab — đăng nhập vẫn hoạt động bình thường nhờ graceful degradation).
3. Chạy EF Core Migrations để khởi tạo/cập nhật toàn bộ bảng và index xuống `gameauthdb`:

```powershell
# Cập nhật bảng Users (bao gồm LastLoginIp, LastLoginAt, ResetTokenFailedAttempts và các index)
dotnet ef database update --context AppDbContext

# Cập nhật các bảng gameplay (Matches, IdempotencyKey, MatchParticipants, Seasons, PlayerRatings, Chat...)
dotnet ef database update --context GameDbContext
```

4. Khởi chạy server mở trên `0.0.0.0:5259` (bắt buộc dùng `0.0.0.0` thay vì `localhost` để container Nakama trong Docker có thể gọi vào qua `host.docker.internal:5259`):

```powershell
dotnet run --urls "http://0.0.0.0:5259"
```

* Kiểm tra Healthcheck (xác nhận kết nối PostgreSQL): `http://localhost:5259/health`
* Truy cập Swagger UI tại: `http://localhost:5259/swagger`

---

### Bước 3: Thiết lập và chạy Unity Client (`Isometric`)

1. Mở dự án `Isometric` bằng **Unity Hub**.
2. **Cài đặt Nakama SDK (nếu chưa có):**
   * Vào **Window → Package Manager** → bấm dấu **`+`** → **Install package from git URL...**
   * Nhập URL: `https://github.com/heroiclabs/nakama-unity.git?path=/Packages/Nakama` → bấm **Install**.
   * *(Không cài gói `NakamaClient` qua NuGet trong Rider vì Unity sẽ ghi đè `.csproj` khi refresh).*
3. **Đồng bộ IDE (nếu dùng JetBrains Rider):**
   * Vào **Edit → Preferences → External Tools** → bấm **Regenerate project files**.
4. Gắn script `Assets/Script_Contain/NakamaAndGameSync/NakamaMatchSync.cs` vào `GameManager` trong Scene gameplay, cấu hình kết nối tới Nakama local (`127.0.0.1`, port `7350`). *(Lưu ý: nâng cấp đồng bộ đầy đủ OpCode Contract v1 và UI gameplay trên Unity sẽ thực hiện ở Giai đoạn 3).*

---

## 4. Kiểm thử End-to-End (Testing)

### A. Kiểm tra xác thực, lưu vết IP & thu hồi phiên
1. Gọi `POST /api/Auth/register` và `POST /api/Auth/login` trên Swagger (`http://localhost:5259/swagger`).
2. Kiểm tra JSON trả về có `token`, `refreshToken`, `nakamaUserId`, `nakamaToken`, `nakamaConnected: true` (và `playFabConnected`).
3. Mở **DBeaver** → kết nối `127.0.0.1:5433` → `gameauthdb` → `Schemas` → `public` → `Tables` → `Users` (nhấn `F5` để refresh):
   * Xác nhận các cột `NakamaUserId`, `LastLoginIp` và `LastLoginAt` đã có dữ liệu.
4. Gọi `POST /api/Auth/logout` (hoặc `change-password`) với JWT → xác nhận Refresh Token bị xóa và token cũ bị từ chối khi gọi `GET /api/Auth/me`.

### B. Kiểm tra bảo mật phân quyền
* Gọi `POST /api/game/matches` hoặc `POST /api/game/matches/complete` chỉ với JWT người chơi (không có `X-Server-Key`) → phải bị từ chối (`401 Unauthorized`).
* Dùng Nakama client session gọi RPC `submit_match_to_server` hoặc `retry_pending_match_results` → phải bị từ chối (`Forbidden: server-to-server RPC only`).

### C. Kiểm tra đồng bộ kết quả trận đấu, Idempotency & Outbox
1. Trên Swagger, gọi `POST /api/internal/sync/match-result` kèm header `X-Server-Key` và body mẫu (thay `<NAKAMA_USER_ID>` bằng ID vừa đăng nhập):
```json
{
  "idempotencyKey": "match_test-match-001",
  "matchId": "test-match-001",
  "gameMode": "Ranked",
  "mapName": "Arena01",
  "players": [
    {
      "nakamaUserId": "<NAKAMA_USER_ID>",
      "team": "Blue",
      "kills": 10,
      "deaths": 4,
      "assists": 3,
      "score": 1500,
      "isWinner": true
    }
  ]
}
```
2. Kiểm tra trên DBeaver (`gameauthdb`):
   * Bảng `Seasons` tự động tạo `Season 1` (chỉ duy nhất 1 season active).
   * Bảng `Matches` ghi đủ `WinnerUserId`, `IdempotencyKey`, `Status = Completed`.
   * Bảng `MatchParticipants` ghi đủ `RatingDelta`, `LeftAt`.
   * Bảng `PlayerRatings` cập nhật `Rating` (từ `1000` lên `1031`), `Wins` và `WinStreak`.
3. Gửi lại request y hệt lần thứ 2 với cùng `matchId` / `idempotencyKey` → xác nhận API trả về `"alreadyProcessed": true` và không cộng trùng điểm.
4. *(Test Outbox)* Tạm tắt `GameBackend` khi trận trên Nakama kết thúc → kiểm tra bảng `storage` của database `nakama` thấy record trong `collection = 'pending_match_results'`. Bật lại `GameBackend`, trong vòng 60s `PendingMatchRetryService` sẽ tự động đồng bộ lại sang `gameauthdb` và xóa record Outbox.

---

## 5. Tham chiếu giao thức Realtime (OpCode Contract v1 — `fps_match.lua`)

| OpCode | Tên sự kiện | Hướng truyền | Mô tả |
| :--- | :--- | :--- | :--- |
| `1` | `OP_MOVE` | Client → Server → Clients | Đồng bộ vị trí `(x, y, z)`, rotation `(qx..qw, ry)` và vận tốc `(vx..vz)` ở 20Hz; server sanitize & anti-teleport, giữ nguyên `msg.sender` |
| `2` | `OP_SHOOT` | Client → Server → Clients | Phát sự kiện bắn đạn tới các người chơi khác khi đang `InProgress` và còn sống (có throttle tốc độ bắn) |
| `3` | `OP_DAMAGE` | Client → Server → All Clients | Server tự tính damage theo bảng `WEAPONS` (`rifle`, `pistol`, `sniper`, `shotgun`), kiểm tra khoảng cách/cooldown/spawn shield/team, cập nhật HP, Kills, Deaths & teamScores |
| `4` | `OP_RESPAWN` | Server → All Clients | Hồi sinh người chơi đang online sau 3 giây (`60` ticks) tại điểm spawn an toàn xa địch nhất + 2 giây spawn shield |
| `5` | `OP_MATCH_STATE` | Server → Client(s) | Gửi snapshot trạng thái trận (`phase`, `ticksRemaining`, `countdownTicks`, `teamScores`, `players`) khi join, reconnect hoặc chuyển pha |
| `6` | `OP_ENDED` | Server → All Clients & Backend | Kết thúc trận, lưu Outbox & đẩy sang `GameBackend`, phát bảng điểm + biến động MMR và giữ phòng 8 giây trước khi đóng |
| `7` | `OP_PLAYER_READY` | Client → Server | Báo sẵn sàng trong pha `Waiting`/`Countdown` để rút ngắn thời gian đếm ngược khi tất cả đều Ready |

---

## 6. Xử lý sự cố thường gặp (Troubleshooting)

* **Nakama container không khởi động được do thiếu biến `.env`:** Kiểm tra đã copy `NakamaBackend/.env.example` thành `NakamaBackend/.env` và điền đủ các biến bắt buộc (`:?Must be set in .env` trong `docker-compose.yml`).
* **Nakama không gọi được vào `GameBackend` (Connection Refused):** Đảm bảo `GameBackend` đang chạy với tham số `--urls "http://0.0.0.0:5259"`, `GAME_BACKEND_URL` trỏ về `http://host.docker.internal:5259` và `INTERNAL_SYNC_KEY` khớp với `Nakama:InternalSyncKey`.
* **Endpoint `/health` trả `Unhealthy`:** Kiểm tra container `fps-nakama-postgres` đã chạy (`docker compose ps`) và chuỗi kết nối `ConnectionStrings:DefaultConnection` trỏ đúng port `5433`.
* **Lỗi `using Nakama;` màu đỏ trong Rider:** Mở Unity Editor để cài gói qua UPM và chạy **Regenerate project files** trong *External Tools*.
* **Thiếu bảng hoặc index mới trên DBeaver:** Chạy lại `dotnet ef database update --context AppDbContext` và `dotnet ef database update --context GameDbContext`, sau đó nhấn `F5` trên DBeaver.
