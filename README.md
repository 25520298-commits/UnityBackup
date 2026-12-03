# FPS Multiplayer Game Backend & Sync System

Hệ thống backend và đồng bộ thời gian thực cho game bắn súng góc nhìn Isometric/FPS, kết hợp giữa **Unity Client**, **Nakama Server (Authoritative Lua Runtime)**, **ASP.NET Core Web API** và **PostgreSQL**.

---

## 1. Kiến trúc hệ thống

Hệ thống bao gồm 4 thành phần chính giao tiếp với nhau:

* **Unity Client (`Isometric`):** Xử lý gameplay, gửi/nhận trạng thái trận đấu 20Hz qua Nakama WebSocket (`NakamaMatchSync.cs`) và xác thực người chơi qua REST API.
* **GameBackend (`ASP.NET Core` - Port `5259`):**
  * Quản lý đăng ký, đăng nhập (tích hợp JWT, PlayFab, Nakama), đổi/quên mật khẩu và lưu vết IP (`LastLoginIp`, `LastLoginAt`).
  * Cung cấp Internal Sync API (`/api/internal/sync/*`, xác thực qua header `X-Server-Key`) để nhận kết quả trận đấu từ Nakama, tính điểm MMR/ELO và lưu vào PostgreSQL.
* **Nakama Server (`Docker` - Lua Runtime):**
  * `sync_bridge.lua`: Bắt IP người chơi khi xác thực, đồng bộ trạng thái tài khoản và cung cấp RPC tìm/tạo phòng (`find_or_create_fps_match`).
  * `fps_match.lua`: Authoritative Match Loop chạy ở tần suất **20Hz**, tính toán sát thương/hồi sinh trên server và tự động đẩy kết quả cuối trận sang `GameBackend`.
* **PostgreSQL 16 (`Docker` - Port `5433`):**
  * `gameauthdb`: Chứa 2 DbContext của `GameBackend` (`AppDbContext` cho bảng `Users`; `GameDbContext` cho `Seasons`, `Matches`, `MatchParticipants`, `PlayerRatings`, `ChatChannels`, `ChatMessages`).
  * `nakama`: Database nội bộ của Nakama Server (lưu `storage`, `users`, `security_audit`,...).

---

## 2. Yêu cầu môi trường (Prerequisites)

Trước khi chạy local, hãy đảm bảo máy đã cài đặt:

* [Docker Desktop](https://www.docker.com/products/docker-desktop/) (hỗ trợ `docker compose`)
* [.NET SDK 8/9/10](https://dotnet.microsoft.com/download) & `dotnet-ef` CLI (`dotnet tool install --global dotnet-ef`)
* [Unity Editor](https://unity.com/) (khuyến nghị bản `6000.3.25f1` trở lên) & JetBrains Rider / Visual Studio
* [DBeaver](https://dbeaver.io/) (tùy chọn, dùng để kiểm tra dữ liệu PostgreSQL trực quan)

---

## 3. Hướng dẫn chạy Local

### Bước 1: Khởi chạy PostgreSQL và Nakama Server (Docker)

Mở terminal (Git Bash hoặc PowerShell) tại thư mục `NakamaBackend`:

```bash
cd NakamaBackend
docker compose up -d
```

Kiểm tra log để chắc chắn module Lua đã nạp thành công và kết nối đúng địa chỉ `GameBackend`:

```bash
docker compose logs --tail 25 nakama
```
> **Kết quả mong đợi:** Xuất hiện dòng `sync_bridge.lua loaded -> GAME_BACKEND_URL=http://host.docker.internal:5259` và không có lỗi syntax Lua.

*(Lưu ý: Nếu bạn vừa chỉnh sửa `sync_bridge.lua` hoặc `fps_match.lua`, chỉ cần chạy `docker compose restart nakama` để nạp lại).*

---

### Bước 2: Cấu hình Database & Chạy ASP.NET Core `GameBackend`

1. Mở terminal tại thư mục `GameBackend/BackendProject`.
2. Kiểm tra file `appsettings.json` (hoặc `User Secrets`), đảm bảo cấu hình đúng:
   * Chuỗi kết nối PostgreSQL trỏ về `Host=localhost;Port=5433;Database=gameauthdb;...`
   * `Nakama:InternalSyncKey` trùng khớp với biến môi trường `INTERNAL_SYNC_KEY` trong `docker-compose.yml` của Nakama.
   * Cấu hình `Jwt` và `PlayFab` (`TitleId`, `SecretKey`).
3. Chạy EF Core Migrations để khởi tạo/cập nhật toàn bộ bảng xuống `gameauthdb`:

```powershell
# Cập nhật bảng Users (bao gồm LastLoginIp, LastLoginAt)
dotnet ef database update --context AppDbContext

# Cập nhật các bảng gameplay (Matches, MatchParticipants, Seasons, PlayerRatings...)
dotnet ef database update --context GameDbContext
```

4. Khởi chạy server mở trên `0.0.0.0:5259` (bắt buộc dùng `0.0.0.0` thay vì `localhost` để container Nakama trong Docker có thể gọi vào qua `host.docker.internal:5259`):

```powershell
dotnet run --urls "http://0.0.0.0:5259"
```

Truy cập Swagger UI tại: `http://localhost:5259/swagger`

---

### Bước 3: Thiết lập và chạy Unity Client (`Isometric`)

1. Mở dự án `Isometric` bằng **Unity Hub**.
2. **Cài đặt Nakama SDK (nếu chưa có):**
   * Vào **Window → Package Manager** → bấm dấu **`+`** → **Install package from git URL...**
   * Nhập URL: `https://github.com/heroiclabs/nakama-unity.git?path=/Packages/Nakama` → bấm **Install**.
   * *(Không cài gói `NakamaClient` qua NuGet trong Rider vì Unity sẽ ghi đè `.csproj` khi refresh).*
3. **Đồng bộ IDE (nếu dùng JetBrains Rider):**
   * Vào **Edit → Preferences → External Tools** → bấm **Regenerate project files**.
4. Gắn script `Assets/Script_Contain/NakamaAndGameSync/NakamaMatchSync.cs` vào `GameManager` trong Scene gameplay, cấu hình kết nối tới Nakama local (`127.0.0.1`, port `7350`) và nhấn **Play** để kiểm thử.

---

## 4. Kiểm thử End-to-End (Testing)

### A. Kiểm tra xác thực & lưu vết IP
1. Gọi `POST /api/Auth/register` và `POST /api/Auth/login` trên Swagger (`http://localhost:5259/swagger`).
2. Mở **DBeaver** → kết nối `127.0.0.1:5433` → `gameauthdb` → `Schemas` → `public` → `Tables` → `Users` (nhấn `F5` để refresh):
   * Xác nhận các cột `NakamaUserId`, `LastLoginIp` và `LastLoginAt` đã có dữ liệu.

### B. Kiểm tra đồng bộ kết quả trận đấu & Idempotency
1. Trên Swagger, gọi `POST /api/internal/sync/match-result` kèm header `X-Server-Key` và body mẫu (thay `<NAKAMA_USER_ID>` bằng ID vừa đăng nhập):
```json
{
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
   * Bảng `Seasons` tự động tạo `Season 1` (nếu chưa có).
   * Bảng `Matches`, `MatchParticipants` và `PlayerRatings` (điểm tăng từ `1000` lên `1031`) đã được ghi nhận.
3. Gửi lại request y hệt lần thứ 2 với cùng `matchId` để xác nhận API trả về `"alreadyProcessed": true` và không cộng trùng điểm.

---

## 5. Tham chiếu giao thức Realtime (`fps_match.lua` ↔ `NakamaMatchSync.cs`)

| OpCode | Tên sự kiện | Hướng truyền | Mô tả |
| :--- | :--- | :--- | :--- |
| `1` | `OP_MOVE` | Client → Server → Clients | Đồng bộ vị trí `(x, y, z)` và góc xoay `ry` ở tần suất 20Hz |
| `2` | `OP_SHOOT` | Client → Server → Clients | Phát sự kiện bắn đạn tới các người chơi khác |
| `3` | `OP_DAMAGE` | Client → Server → Clients | Server tính trừ HP, cộng Kills/Deaths và kiểm tra điều kiện thắng |
| `4` | `OP_RESPAWN` | Server → All Clients | Hồi sinh người chơi sau 3 giây (`60` ticks) kèm tọa độ mới |
| `5` | `OP_ENDED` | Server → All Clients & Backend | Kết thúc trận, đẩy kết quả sang `GameBackend` và gửi bảng điểm |

---

## 6. Xử lý sự cố thường gặp (Troubleshooting)

* **Nakama không gọi được vào `GameBackend` (Connection Refused):** Đảm bảo `GameBackend` đang chạy với tham số `--urls "http://0.0.0.0:5259"` và `GAME_BACKEND_URL` trong Docker trỏ về `http://host.docker.internal:5259`.
* **Lỗi `using Nakama;` màu đỏ trong Rider:** Mở Unity Editor để cài gói qua UPM và chạy **Regenerate project files** trong *External Tools*.
* **Không thấy cột `LastLoginIp` trên DBeaver:** Chạy lại `dotnet ef migrations add AddUserLoginTracking --context AppDbContext` và `dotnet ef database update --context AppDbContext`, sau đó nhấn `F5` trên DBeaver.
