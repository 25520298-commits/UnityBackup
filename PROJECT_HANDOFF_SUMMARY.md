# Project Handoff Summary — Isometric FPS Multiplayer

Tài liệu này tổng hợp đầy đủ kiến trúc, trạng thái hiện tại, hợp đồng mạng Nakama và các bước tiếp theo để bạn có thể đính kèm trực tiếp vào **Gemini bản web** (`gemini.google.com`) mà không cần giải thích lại từ đầu.

---

## 1. Kiến trúc 3 Workspace & Stack Kỹ thuật

1. **Unity Client (`C:\Users\datcf\Isometric`)**
   - **Engine:** Unity `6000.3.25f1` (URP, Cinemachine 3.x, TextMeshPro, C# 9.0 `<LangVersion>9.0</LangVersion>`)
   - **Nhân vật:** Sweet Potato không tay chân (`Assets/Prefab/Characters/SweetPotatoCharacter.prefab`) với súng lơ lửng (`FloatingWeaponController`), `BodyHitbox`, `HeadHitbox` và `SweetPotatoVisualController`.
   - **Scenes chính:**
     - `Assets/Scenes/LoginUI.unity`
     - `Assets/Scenes/MainMenuUI.unity`
     - `Assets/Scenes/TestPlace.unity` (Training Ground offline với bot & Buy Menu)
     - `Assets/Scenes/Map1.unity` (PvP Multiplayer qua Nakama)
     - `Assets/Scenes/Map_DesertArena.unity`, `Assets/Scenes/Map_CSDeathmatch.unity`

2. **Nakama Server (`C:\Users\datcf\NakamaBackend`)**
   - **Runtime:** Docker (`fps-nakama-1`, `fps-nakama-postgres`), cổng HTTP/WS `7350`
   - **Authoritative Match Module (Lua, 20Hz):** `C:\Users\datcf\NakamaBackend\data\modules\fps_match.lua`

3. **Game Backend (`C:\Users\datcf\GameBackend\BackendProject`)**
   - ASP.NET Core Web API quản lý Auth / PlayFab / JWT / đồng bộ `NakamaToken` & `NakamaRefreshToken` cho client.

---

## 2. Những Hệ thống Đã Hoàn thiện

### A. Súng, Đạn, Camera & Di chuyển (Training Ground & Core Combat)
- **`Assets/Script_Contain/Player/Controller.cs`**:
  - Sửa lỗi văng lên trời khi đi cầu thang (`Physics.gravity` trong `ProjectSettings/DynamicsManager.asset` từng bị lệch sang `-Z`, đã ép chuẩn `-Y` + slope projection + `RigidbodyConstraints.FreezeRotation`).
- **`Assets/Script_Contain/Player/FloatingWeaponController.cs`**:
  - Súng lơ lửng theo góc nhìn camera qua `LateUpdate()` (`SetExternalAimWorldRotation`), giật lùi theo trục nòng (`-Z`), có 2 bước dò tường chống xuyên vật thể (`ComputeWallAvoidance`), dừng khi Pause Menu mở.
- **`Assets/Script_Contain/Player/Shooting.cs` & `Bullet.cs` & `WeaponData.cs`**:
  - Chuẩn hóa trục `+Z` cho toàn bộ bộ súng `PolyOne/Free Gun`, đặt `muzzleLocalOffset` ngay đầu nòng, căn `localScale` và `localPositionOffset` cho từng khẩu (`Weapon_AK47`, `Weapon_M16A1`, `Weapon_HK_MP5`, `Weapon_FN_Five_Seven`, `Weapon_Shotgun`, `Weapon_Barrett_M82A1`).
  - `ResolveAimPoint`: hội tụ đường đạn 3rd-person từ tâm camera về đầu nòng và bám hitbox.
  - `Bullet`: `SphereCastAll` + `CheckPointBlankOverlap` ở cự ly gần, tách rõ `HeadHitbox` và `BodyHitbox`.
- **`Assets/Script_Contain/NakamaAndGameSync/GameManager.cs`**:
  - Điều phối `IsGameplayPaused`, `FreezeCameraAndPlayerForMenu()` (tránh nhân vật xoay vòng khi mở `ESC`), cấu hình `CinemachineDeoccluder` Layer `Environment`.
- **Map ngoài (`Assets/MapAssets/` — Read-Only):**
  - `Assets/Editor/BuildExternalMapsTool.cs` setup 2 scene `Map_DesertArena.unity` và `Map_CSDeathmatch.unity` không đụng file gốc.

### B. UI Đăng nhập & Menu
- **`Assets/Script_Contain/UI_Script/LoginUi.cs`**:
  - Đã sửa lỗi sau khi đăng nhập sai / báo lỗi trên MessageBox bấm **OK** bị mất trắng form: thêm theo dõi `currentActivePanel` trong `ShowOnlyPanel(...)`, bỏ dòng ghi đè `pendingNextPanel = null` trong `ShowMessageBox(...)`, và `CloseMessageBox()` luôn fallback về `currentActivePanel` / `loginFormGroup`.
- **`Assets/Script_Contain/UI_Script/MainMenuUI.cs` & `Assets/Editor/ApplyGameUITheme.cs`**:
  - Tách 2 nút rõ ràng: **PLAY MATCH** (`OnPlayMatchClicked` → load `Map1`) và **TRAINING GROUND** (`OnPlayGameClicked` → load `TestPlace`).
  - `OnLogoutClicked()` gọi `NakamaManager.Instance.DisconnectAsync()` trước khi đăng xuất.
- **`SettingsMenuController.cs` & `TrainingManager.cs`**:
  - Khi thoát ra `MainMenuUI`, gọi `await NakamaManager.Instance.LeaveMatchAsync()` nếu đang trong trận (`IsInMatch`) và luôn mở khóa chuột (`Cursor.visible = true; Cursor.lockState = CursorLockMode.None;`).

### C. Giai đoạn 2 — Multiplayer PvP qua Nakama (Unity + `fps_match.lua`)
1. **`Assets/Script_Contain/NakamaAndGameSync/RemotePlayerIdentity.cs`**:
   - Component cho nhân vật đối thủ (`RemotePlayer.prefab`): lưu `UserId`, `Username`, `Team`, `CurrentHp`, `MaxHp`, `IsDead`; tự tạo WorldSpace Overhead HUD (tên + thanh máu quay về camera); xử lý `Initialize`, `ApplyServerDamage` (tắt toàn bộ collider + `PlayDeathAnimation` khi chết), `ApplyServerRespawn` (bật lại collider + reset visual/weapon), `SyncStateFromServer`, `PlayRemoteShootFeedback`.
2. **`Assets/Script_Contain/NakamaAndGameSync/MatchGameplayBridge.cs`**:
   - Gắn trên `NakamaNetworkRoot` cùng `NakamaMatchSync` trong `Map1.unity`.
   - Tự kết nối socket (nếu có `AuthManager.Instance.NakamaToken`) và gọi `FindAndJoinMatchAsync("deathmatch", "Map1")`.
   - Lắng nghe & xử lý 5 OpCode: `OP_STATE_SYNC`, `OP_DAMAGE`, `OP_RESPAWN`, `OP_ENDED`, `OP_SHOOT`.
   - Render PvP HUD qua `OnGUI`: đồng hồ/phase trận đấu, Kill Feed, banner hồi sinh 3s khi chết, nhấn giữ `Tab` xem Scoreboard, và bảng tổng kết cuối trận kèm nút **RETURN TO MAIN MENU**.
3. **`Assets/Script_Contain/NakamaAndGameSync/NakamaMatchSync.cs`**:
   - Gắn `ActiveInstance`, `BindToNakamaManager()` ngay từ `Awake()`.
   - Khởi tạo `RemotePlayerIdentity.Initialize(...)` khi spawn đối thủ, cung cấp `TryGetRemotePlayer` / `GetRemotePlayerTransform`.
   - Thêm `ShootPayload`, `OnShootReceived`, `SendShootAsync(Vector3 origin, Vector3 direction, string weaponId)`, và `case OP_SHOOT:` trong `HandleMatchState`.
   - `ApplyRemoteRespawn`: raycast đặt chân xuống sàn (`SnapSpawnToGround`), gọi `GetHit.ApplyServerRespawn(...)` cho local player và `RemotePlayerIdentity.ApplyServerRespawn(...)` cho đối thủ.
4. **`Assets/Script_Contain/Player/gethit.cs` & `HealthBar.cs`**:
   - `HealthBar.SetHealth(float)` cập nhật trực tiếp máu từ server.
   - `GetHit.serverControlledHealth`: khi bật (`true` trên `Map1`), bỏ qua va chạm trừ máu offline và coroutine respawn 2s; dùng `ApplyServerHealthUpdate(...)` và `ApplyServerRespawn(...)` theo lệnh server (3s).
5. **`Assets/Script_Contain/Player/Bullet.cs` & `Shooting.cs`**:
   - Hỗ trợ bắn trúng `RemotePlayerIdentity` + `HeadHitbox` → gọi `SendDamageAsync` với `weaponId` đã map (`rifle`, `pistol`, `smg`, `shotgun`, `sniper`).
   - Chống spam 6 gói `OP_DMG` cùng lúc cho Shotgun bằng `HashSet<string> volleyReportedTargets` dùng chung trong 1 phát bắn `FireSingleShot`.
   - `Bullet.isVisualOnly = true` dùng cho đạn visual từ `OP_SHOOT` (không gây sát thương / không gửi packet).
   - `Shooting.ResolveAimPoint`: raycast bám hitbox của cả `EnemyController` lẫn `RemotePlayerIdentity` (bỏ qua mục tiêu đã chết).
6. **`C:\Users\datcf\NakamaBackend\data\modules\fps_match.lua`**:
   - Thêm `smg = { baseDamage = 18, headshotMultiplier = 1.8, minIntervalTicks = 1, maxRange = 75 }` vào bảng `WEAPONS`.
   - Điều chỉnh throttle `OP_SHOOT` từ `>= 2` xuống `>= 1` tick.
7. **`Assets/Editor/SetupPvPMultiplayerTool.cs` & `Assembly-CSharp.csproj`**:
   - Editor tool sinh `Assets/Prefab/Characters/RemotePlayer.prefab`, setup `Map1.unity`, thêm `Map1.unity` vào Build Settings, và gọi rebuild `MainMenuUI.unity`.

---

## 3. OpCode Contract & Weapon Mapping (`fps_match.lua` ↔ Unity)

| OpCode | Giá trị | Hướng | Nội dung chính |
|---|---:|---|---|
| `OP_MOVE` | `1` | C → S → C | Vị trí (`x,y,z`), quaternion/yaw (`ry`), vận tốc 20Hz |
| `OP_SHOOT` | `2` | C → S → C | `{ userId, weaponId, ox, oy, oz, dx, dy, dz }` (đạn visual đối thủ) |
| `OP_DAMAGE` (`OP_DMG`) | `3` | C → S → C | `{ attackerId, targetId, targetUserId, weaponId, hitZone, isHeadshot, damage, newHp, killed }` |
| `OP_RESPAWN` | `4` | S → C | `{ userId, hp, x, y, z, ry }` (sau `RESPAWN_TICKS = 60` = 3s) |
| `OP_ENDED` | `5` | S → C | `{ matchId, gameMode, mapName, winnerId, scoreboard, mmrSynced }` |
| `OP_STATE_SYNC` | `6` | S → C | `{ phase, gameMode, mapName, ticksRemaining, countdownTicks, players }` |
| `OP_PLAYER_READY` | `7` | C → S | Tín hiệu sẵn sàng |

**Weapon ID Mapping (`Shooting.GetServerWeaponId` → `fps_match.lua` `WEAPONS`):**
- `ak47`, `m16a1` → `rifle`
- `hk_mp5` → `smg`
- `fn_five_seven` → `pistol`
- `shotgun` → `shotgun`
- `barrett_m82a1` → `sniper`

---

## 4. Các Bước Người dùng Cần Chạy Tiếp / Lưu ý Khi Làm Việc Tiếp

### Việc cần thao tác ngay để chạy test PvP
1. Trong Unity Editor, mở menu:
   - `Tools → Multiplayer → Setup All Phase 2 PvP (RemotePlayer + Map1 + MainMenu)`
   *(Nếu chưa mở Scene `Map1.unity` sau khi build, tool sẽ tự dựng `RemotePlayer.prefab`, setup `Map1.unity`, thêm vào Build Settings và rebuild `MainMenuUI.unity`.)*
2. Khởi động lại container Nakama để nạp `fps_match.lua` vừa cập nhật:
   - `docker restart fps-nakama-1`
3. Chạy Play từ `LoginUI` (hoặc Play trong Editor đã đăng nhập), vào `MainMenuUI` và chọn **PLAY MATCH** (`Map1`), test bắn / trúng đạn / headshot / chết / hồi sinh 3s / thoát trận giữa 2 client.

### Quy tắc kỹ thuật cần giữ khi tiếp tục phát triển
- **Không sửa trực tiếp YAML** của file `.unity` / `.prefab` khi Unity Editor đang mở (`Temp/UnityLockfile`); hãy viết hoặc dùng Editor script trong `Assets/Editor/`.
- **C# 9.0 strict** (`Assembly-CSharp.csproj` dùng `<LangVersion>9.0</LangVersion>`) và sử dụng API chuẩn Unity 6 (`FindFirstObjectByType`, `FindObjectsByType`, `Rigidbody.linearVelocity`, `StopEmittingAndClear`, `TMP_Text.textWrappingMode`). Không dùng `Newtonsoft.Json` vì dự án đang dùng `JsonUtility`.
- **Read-Only** đối với tài nguyên gốc trong `Assets/MapAssets/`.
