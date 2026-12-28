using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameBackend.Models;
using GameBackend.Services;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MimeKit;

namespace GameBackend.Controllers
{
    /// <summary>
    /// Controller xử lý toàn bộ luồng xác thực người chơi:
    /// Đăng ký, Đăng nhập (gộp JWT + Nakama + PlayFab), Đổi mật khẩu, Quên mật khẩu & Đặt lại mật khẩu.
    /// Áp dụng Rate Limiting "AuthPolicy" để chống brute-force và spam.
    /// </summary>
    [EnableRateLimiting("AuthPolicy")]
    [Route("api/[controller]")]
    [ApiController]
    public class AuthController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IConfiguration _configuration;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<AuthController> _logger;
        private readonly INakamaService _nakamaService;
        private readonly UserAuthStateCache _authStateCache;

        private static readonly TimeSpan DefaultResetTokenLifetime = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

        public AuthController(
            AppDbContext context,
            IConfiguration configuration,
            IHttpClientFactory httpClientFactory,
            IWebHostEnvironment env,
            ILogger<AuthController> logger,
            INakamaService nakamaService,
            UserAuthStateCache authStateCache)
        {
            _context = context;
            _configuration = configuration;
            _httpClientFactory = httpClientFactory;
            _env = env;
            _logger = logger;
            _nakamaService = nakamaService;
            _authStateCache = authStateCache;
        }

        /// <summary>Đọc thời hạn hiệu lực mã OTP đặt lại mật khẩu (mặc định 15 phút nếu không cấu hình Auth:ResetTokenMinutes).</summary>
        private TimeSpan GetResetTokenLifetime()
        {
            var minutes = _configuration.GetValue<int?>("Auth:ResetTokenMinutes");
            return (minutes.HasValue && minutes.Value > 0)
                ? TimeSpan.FromMinutes(minutes.Value)
                : DefaultResetTokenLifetime;
        }

        /// <summary>Kiểm tra mã OTP khôi phục mật khẩu của người dùng có bị trống hoặc đã quá hạn hay chưa.</summary>
        private static bool IsResetTokenExpired(User user, DateTime utcNow)
        {
            return string.IsNullOrWhiteSpace(user.ResetToken) ||
                   !user.ResetTokenExpiry.HasValue ||
                   user.ResetTokenExpiry.Value <= utcNow;
        }

        /// <summary>Xóa sạch mã OTP khôi phục, thời hạn và bộ đếm số lần nhập sai của tài khoản sau khi dùng hoặc hết hạn.</summary>
        private async Task ClearResetTokenAsync(User user, bool saveChanges = true)
        {
            user.ResetToken = null;
            user.ResetTokenExpiry = null;
            user.ResetTokenFailedAttempts = 0;

            if (saveChanges)
                await _context.SaveChangesAsync();
        }

        /// <summary>Đọc bộ thông số máy chủ SMTP (Gmail/EmailSettings) để phục vụ gửi email OTP khôi phục mật khẩu.</summary>
        private (string? Server, int Port, string? SenderName, string? SenderEmail, string? AppPassword) GetEmailSettings()
        {
            // Ưu tiên nhóm key EmailSettings:*, fallback sang Smtp:* để tương thích cấu hình cũ
            var server = _configuration["EmailSettings:SmtpServer"] ?? _configuration["Smtp:Host"];
            var portRaw = _configuration["EmailSettings:SmtpPort"] ?? _configuration["Smtp:Port"];
            var senderName = _configuration["EmailSettings:SenderName"] ?? _configuration["Smtp:SenderName"];
            var senderEmail = _configuration["EmailSettings:SenderEmail"] ?? _configuration["Smtp:SenderEmail"];
            var appPassword = _configuration["EmailSettings:AppPassword"] ?? _configuration["Smtp:Password"];

            var port = int.TryParse(portRaw, out var parsedPort) ? parsedPort : 587;
            return (server, port, senderName, senderEmail, appPassword);
        }

        /// <summary>Xác nhận cấu hình email SMTP đã điền đủ SenderEmail và AppPassword hợp lệ hay chưa.</summary>
        private bool HasValidEmailConfig()
        {
            var (_, _, _, senderEmail, appPassword) = GetEmailSettings();

            return !string.IsNullOrWhiteSpace(senderEmail) &&
                   !string.IsNullOrWhiteSpace(appPassword) &&
                   appPassword != "16_KY_TU_APP_PASSWORD_GMAIL";
        }

        // ==================== 1. API ĐĂNG KÝ ====================
        /// <summary>
        /// POST /api/Auth/register — Tạo tài khoản mới: chuẩn hóa email/username, kiểm tra trùng lặp,
        /// sinh UserId 12 ký tự hex (chữ + số), băm mật khẩu bằng BCrypt và lưu vào PostgreSQL (có retry khi trùng ID).
        /// </summary>
        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            // Chuẩn hóa Email (lowercase) và Username trước khi truy vấn AppDbContext trên PostgreSQL
            var normalizedEmail = request.Email.Trim().ToLowerInvariant();
            var normalizedUsername = request.Username.Trim();

            if (await _context.Users.AnyAsync(u => u.Email == normalizedEmail))
                return Conflict(new { message = "Email đã được sử dụng!" });

            if (await _context.Users.AnyAsync(u => u.Username == normalizedUsername))
                return Conflict(new { message = "Tên người dùng đã tồn tại!" });

            // Khởi tạo User mới với UserId 12 ký tự hex (chữ + số), TokenVersion = 1, IsActive = true và lưu vết IP đăng ký
            var user = new User
            {
                Id = await GenerateUniqueUserIdAsync(),
                Email = normalizedEmail,
                Username = normalizedUsername,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
                TokenVersion = 1,
                IsActive = true,
                LastLoginIp = GetClientIpAddress(),
                LastLoginAt = DateTime.UtcNow
            };

            // Thử lại tối đa 5 lần nếu xảy ra race-condition trùng UserId hoặc unique constraint
            const int maxRetries = 5;
            for (var attempt = 0; attempt < maxRetries; attempt++)
            {
                try
                {
                    _context.Users.Add(user);
                    await _context.SaveChangesAsync();
                    return Ok(new { message = "Đăng ký thành công!", userId = user.Id });
                }
                catch (DbUpdateException ex)
                {
                    _context.Entry(user).State = EntityState.Detached;

                    if (await _context.Users.AnyAsync(u => u.Email == normalizedEmail))
                        return Conflict(new { message = "Email đã được sử dụng!" });

                    if (await _context.Users.AnyAsync(u => u.Username == normalizedUsername))
                        return Conflict(new { message = "Tên người dùng đã tồn tại!" });

                    _logger.LogWarning(ex, "Trùng UserId khi đăng ký ở lần thử {Attempt}", attempt + 1);
                    user.Id = await GenerateUniqueUserIdAsync();
                }
            }

            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Hệ thống đang bận khi tạo tài khoản, vui lòng thử lại." });
        }

        // ==================== 2. API ĐĂNG NHẬP (SONG SONG NAKAMA & PLAYFAB) ====================
        /// <summary>
        /// POST /api/Auth/login — Xác thực mật khẩu BCrypt, kiểm tra trạng thái IsActive, đồng thời gọi song song
        /// Nakama (kèm chữ ký HMAC-SHA256) và PlayFab để cấp cặp JWT + RefreshToken và Nakama Session Token cho Unity.
        /// </summary>
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            var ct = HttpContext.RequestAborted;
            var normalizedEmail = request.Email.Trim().ToLowerInvariant();
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);

            if (user == null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
                return Unauthorized(new { message = "Sai email hoặc mật khẩu!" });

            if (!user.IsActive)
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "Tài khoản đã bị vô hiệu hóa!" });

            // Hỗ trợ cả PlayFab:SecretKey (chuẩn) và PlayFab:DeveloperSecretKey (legacy user-secrets)
            var playFabEnabled = _configuration.GetValue<bool?>("PlayFab:Enabled") ?? true;
            var titleId = _configuration["PlayFab:TitleId"];
            var secretKey = _configuration["PlayFab:SecretKey"] ?? _configuration["PlayFab:DeveloperSecretKey"];
            var canCallPlayFab = playFabEnabled &&
                                 !string.IsNullOrWhiteSpace(titleId) &&
                                 !string.IsNullOrWhiteSpace(secretKey);

            // Chạy song song Nakama & PlayFab (PlayFab lỗi/timeout không làm sập đăng nhập)
            var nakamaTask = _nakamaService.EnsureNakamaAccountAsync(user, ct);
            var playFabTask = canCallPlayFab
                ? LoginPlayFabAsync(user.Id, titleId!, secretKey!, ct)
                : Task.FromResult<PlayFabLoginResult?>(null);

            await Task.WhenAll(nakamaTask, playFabTask);

            var nakamaSession = await nakamaTask;
            var playFabResult = await playFabTask;

            if (nakamaSession != null &&
                !string.IsNullOrWhiteSpace(nakamaSession.NakamaUserId) &&
                Guid.TryParse(nakamaSession.NakamaUserId, out var parsedNakamaId) &&
                user.NakamaUserId != parsedNakamaId)
            {
                user.NakamaUserId = parsedNakamaId;
            }

            if (playFabResult != null &&
                !string.IsNullOrWhiteSpace(playFabResult.PlayFabId) &&
                user.PlayFabId != playFabResult.PlayFabId)
            {
                user.PlayFabId = playFabResult.PlayFabId;
            }

            // Cập nhật IP, thời gian đăng nhập và cấp Refresh Token mới (gom 1 lần SaveChangesAsync)
            user.LastLoginIp = GetClientIpAddress();
            user.LastLoginAt = DateTime.UtcNow;
            var rawRefreshToken = IssueRefreshToken(user);
            await _context.SaveChangesAsync(ct);

            // Sinh JWT nội bộ của GameBackend (kèm token_version để hỗ trợ thu hồi phiên)
            var jwtToken = GenerateJwtToken(user);

            return Ok(new
            {
                token = jwtToken,
                refreshToken = rawRefreshToken,
                userId = user.Id,
                username = user.Username,
                nakamaConnected = nakamaSession != null,
                nakamaUserId = user.NakamaUserId?.ToString() ?? nakamaSession?.NakamaUserId,
                nakamaToken = nakamaSession?.Token,
                nakamaRefreshToken = nakamaSession?.RefreshToken,
                playFabConnected = playFabResult != null,
                playFabId = user.PlayFabId ?? playFabResult?.PlayFabId,
                sessionTicket = playFabResult?.SessionTicket,
                entityToken = playFabResult?.EntityToken
            });
        }

        /// <summary>Gọi PlayFab Server API LoginWithServerCustomId (chế độ graceful degradation: lỗi PlayFab không làm gián đoạn đăng nhập).</summary>
        private async Task<PlayFabLoginResult?> LoginPlayFabAsync(
            string userId,
            string titleId,
            string secretKey,
            CancellationToken ct)
        {
            try
            {
                var client = _httpClientFactory.CreateClient("PlayFab");
                using var playFabHttpRequest = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"https://{titleId}.playfabapi.com/Server/LoginWithServerCustomId");
                playFabHttpRequest.Headers.Add("X-SecretKey", secretKey);
                playFabHttpRequest.Content = JsonContent.Create(new
                {
                    ServerCustomId = $"Player_{userId}",
                    CreateAccount = true
                });

                using var response = await client.SendAsync(playFabHttpRequest, ct);
                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync(ct);
                    _logger.LogWarning("PlayFab LoginWithServerCustomId thất bại ({StatusCode}) cho User {UserId}: {Error}",
                        (int)response.StatusCode, userId, error);
                    return null;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (!doc.RootElement.TryGetProperty("data", out var data))
                {
                    _logger.LogWarning("Phản hồi PlayFab thiếu trường 'data' cho User {UserId}", userId);
                    return null;
                }

                var playFabId = data.TryGetProperty("PlayFabId", out var pfId) ? pfId.GetString() : null;
                var sessionTicket = data.TryGetProperty("SessionTicket", out var ticket) ? ticket.GetString() : null;
                string? entityToken = null;
                if (data.TryGetProperty("EntityToken", out var entityTokenObj) &&
                    entityTokenObj.TryGetProperty("EntityToken", out var entityTokenProp))
                {
                    entityToken = entityTokenProp.GetString();
                }

                return new PlayFabLoginResult(playFabId, sessionTicket, entityToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "PlayFab tạm thời không phản hồi khi đăng nhập User {UserId} (graceful degradation).", userId);
                return null;
            }
        }

        private sealed record PlayFabLoginResult(string? PlayFabId, string? SessionTicket, string? EntityToken);

        // ==================== 3. API ĐỔI MẬT KHẨU (YÊU CẦU JWT) ====================
        /// <summary>
        /// POST /api/Auth/change-password — Xác minh mật khẩu cũ, cập nhật hash BCrypt mới, tăng TokenVersion,
        /// xóa cache auth và đồng bộ thu hồi phiên sang Nakama để đá các thiết bị cũ.
        /// </summary>
        [Authorize]
        [HttpPost("change-password")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
        {
            var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId))
                return Unauthorized(new { message = "Token không hợp lệ!" });

            var user = await _context.Users.FindAsync(userId);
            if (user == null)
                return Unauthorized(new { message = "Tài khoản không tồn tại!" });

            if (!user.IsActive)
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "Tài khoản đã bị vô hiệu hóa!" });

            if (!BCrypt.Net.BCrypt.Verify(request.OldPassword, user.PasswordHash))
                return BadRequest(new { message = "Mật khẩu hiện tại không chính xác!" });

            // Cập nhật hash mật khẩu mới, xóa Refresh Token và tăng TokenVersion để thu hồi toàn bộ phiên cũ
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
            user.RefreshTokenHash = null;
            user.RefreshTokenExpiresAt = null;
            user.TokenVersion += 1;
            await _context.SaveChangesAsync(HttpContext.RequestAborted);
            _authStateCache.Invalidate(user.Id);

            await _nakamaService.SyncAccountStatusAsync(
                user.Id,
                user.NakamaUserId?.ToString(),
                user.IsActive,
                user.TokenVersion,
                revokeSessions: true,
                HttpContext.RequestAborted);

            return Ok(new { message = "Đổi mật khẩu thành công!" });
        }

        // ==================== 4. API QUÊN MẬT KHẨU (GỬI MAILKIT) ====================
        /// <summary>
        /// POST /api/Auth/forgot-password — Sinh mã OTP 6 chữ số bằng CSPRNG, áp dụng cooldown 60 giây chống spam,
        /// lưu hạn sử dụng và gửi mã qua SMTP (MailKit) mà không tiết lộ email có tồn tại hay không.
        /// </summary>
        [HttpPost("forgot-password")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
        {
            var normalizedEmail = request.Email.Trim().ToLowerInvariant();
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail);

            // Không tiết lộ sự tồn tại hay trạng thái khóa của email cho client
            if (user == null || !user.IsActive)
                return Ok(new { message = "Nếu email tồn tại, mã khôi phục đã được gửi!" });

            var now = DateTime.UtcNow;
            var lifetime = GetResetTokenLifetime();

            // Dọn token cũ trong memory nếu đã quá hạn (tránh SaveChanges dư thừa trước khi ghi token mới)
            if (!string.IsNullOrEmpty(user.ResetToken) && IsResetTokenExpired(user, now))
            {
                await ClearResetTokenAsync(user, saveChanges: false);
            }

            // Chặn gửi trùng trong khoảng thời gian cooldown 60s khi token vẫn còn hiệu lực
            if (!string.IsNullOrEmpty(user.ResetToken) &&
                user.ResetTokenExpiry.HasValue &&
                user.ResetTokenExpiry.Value > now &&
                user.ResetTokenExpiry.Value > now.Add(lifetime - ResendCooldown))
            {
                return Ok(new { message = "Mã khôi phục đã được gửi trước đó. Vui lòng kiểm tra hộp thư hoặc thử lại sau 1 phút!" });
            }

            var newToken = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString("D6");
            var expiresAt = now.Add(lifetime);

            user.ResetToken = newToken;
            user.ResetTokenExpiry = expiresAt;
            user.ResetTokenFailedAttempts = 0;
            await _context.SaveChangesAsync();

            if (HasValidEmailConfig())
            {
                try
                {
                    await SendResetEmailAsync(user.Email, user.ResetToken, (int)lifetime.TotalMinutes, HttpContext.RequestAborted);
                    return Ok(new
                    {
                        message = "Nếu email tồn tại, mã khôi phục đã được gửi!",
                        expiresAtUtc = expiresAt
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Gửi email khôi phục mật khẩu thất bại tới {Email}", user.Email);
                    return StatusCode(StatusCodes.Status502BadGateway,
                        new { message = "Không thể gửi email khôi phục lúc này, vui lòng thử lại sau." });
                }
            }

            if (_env.IsDevelopment())
            {
                return Ok(new
                {
                    message = "Chế độ Dev: Chưa cấu hình SMTP, dùng mã bên dưới để test.",
                    devToken = user.ResetToken,
                    expiresAtUtc = expiresAt
                });
            }

            return StatusCode(500, new { message = "Dịch vụ gửi email chưa được cấu hình trên server." });
        }

        // ==================== 5. API ĐẶT LẠI MẬT KHẨU ====================
        /// <summary>
        /// POST /api/Auth/reset-password — Xác thực mã OTP bằng so sánh constant-time (tối đa 5 lần sai),
        /// cập nhật mật khẩu mới, tăng TokenVersion và đồng bộ đăng xuất toàn bộ phiên Nakama cũ.
        /// </summary>
        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
        {
            var normalizedToken = request.Token.Trim();
            if (string.IsNullOrWhiteSpace(normalizedToken))
                return BadRequest(new { message = "Vui lòng nhập mã xác nhận!" });

            // Bắt buộc tra cứu theo Email + Token để tránh trùng mã OTP 6 chữ số giữa các tài khoản
            var normalizedEmail = request.Email.Trim().ToLowerInvariant();
            var now = DateTime.UtcNow;

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail);

            if (user == null || !user.IsActive || string.IsNullOrWhiteSpace(user.ResetToken))
                return BadRequest(new { message = "Mã xác nhận không hợp lệ hoặc đã hết hạn!" });

            // Kiểm tra hết hạn trước và xóa token hết hạn khỏi DB
            if (IsResetTokenExpired(user, now))
            {
                await ClearResetTokenAsync(user);
                return BadRequest(new { message = "Mã xác nhận đã hết hạn! Vui lòng yêu cầu gửi lại mã mới." });
            }

            var expectedBytes = Encoding.UTF8.GetBytes(user.ResetToken.Trim());
            var providedBytes = Encoding.UTF8.GetBytes(normalizedToken);
            var isMatch = expectedBytes.Length == providedBytes.Length &&
                          CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);

            if (!isMatch)
            {
                user.ResetTokenFailedAttempts += 1;
                if (user.ResetTokenFailedAttempts >= 5)
                {
                    await ClearResetTokenAsync(user, saveChanges: true);
                    return BadRequest(new { message = "Bạn đã nhập sai mã quá 5 lần. Vui lòng yêu cầu gửi lại mã mới." });
                }

                await _context.SaveChangesAsync(HttpContext.RequestAborted);
                return BadRequest(new { message = "Mã xác nhận không chính xác!" });
            }

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
            user.ResetToken = null;
            user.ResetTokenExpiry = null;
            user.ResetTokenFailedAttempts = 0;
            user.RefreshTokenHash = null;
            user.RefreshTokenExpiresAt = null;
            user.TokenVersion += 1;
            await _context.SaveChangesAsync(HttpContext.RequestAborted);
            _authStateCache.Invalidate(user.Id);

            await _nakamaService.SyncAccountStatusAsync(
                user.Id,
                user.NakamaUserId?.ToString(),
                user.IsActive,
                user.TokenVersion,
                revokeSessions: true,
                HttpContext.RequestAborted);

            return Ok(new { message = "Đổi mật khẩu thành công!" });
        }

        // ==================== 6. API REFRESH TOKEN, LOGOUT & PROFILE (/me) ====================
        /// <summary>
        /// POST /api/Auth/refresh — Xác thực hash SHA-256 của Refresh Token và xoay vòng (rotate) cấp cặp JWT + Refresh Token mới.
        /// </summary>
        [HttpPost("refresh")]
        public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request)
        {
            var incomingHash = HashRefreshToken(request.RefreshToken.Trim());
            var now = DateTime.UtcNow;

            var user = await _context.Users.FirstOrDefaultAsync(
                u => u.RefreshTokenHash == incomingHash,
                HttpContext.RequestAborted);

            if (user == null ||
                !user.IsActive ||
                !user.RefreshTokenExpiresAt.HasValue ||
                user.RefreshTokenExpiresAt.Value <= now)
            {
                return Unauthorized(new { message = "Refresh token không hợp lệ hoặc đã hết hạn." });
            }

            // Xoay vòng Refresh Token (token cũ bị vô hiệu hóa ngay sau khi dùng)
            var newRefreshToken = IssueRefreshToken(user);
            user.LastLoginIp = GetClientIpAddress();
            user.LastLoginAt = now;
            await _context.SaveChangesAsync(HttpContext.RequestAborted);

            var newJwt = GenerateJwtToken(user);
            return Ok(new
            {
                token = newJwt,
                refreshToken = newRefreshToken,
                userId = user.Id,
                username = user.Username
            });
        }

        /// <summary>
        /// POST /api/Auth/logout — Xóa Refresh Token, tăng TokenVersion để thu hồi ngay mọi JWT cũ và đồng bộ đăng xuất sang Nakama.
        /// </summary>
        [Authorize]
        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                return Unauthorized(new { message = "Token không hợp lệ!" });

            var user = await _context.Users.FindAsync(new object[] { userId }, HttpContext.RequestAborted);
            if (user == null)
                return NotFound(new { message = "Tài khoản không tồn tại!" });

            // Thu hồi cả Refresh Token lẫn mọi Access Token đang lưu hành bằng cách tăng TokenVersion
            user.RefreshTokenHash = null;
            user.RefreshTokenExpiresAt = null;
            user.TokenVersion += 1;
            await _context.SaveChangesAsync(HttpContext.RequestAborted);
            _authStateCache.Invalidate(user.Id);

            await _nakamaService.SyncAccountStatusAsync(
                user.Id,
                user.NakamaUserId?.ToString(),
                user.IsActive,
                user.TokenVersion,
                revokeSessions: true,
                HttpContext.RequestAborted);

            return Ok(new { message = "Đăng xuất thành công!" });
        }

        /// <summary>
        /// GET /api/Auth/me — Trả về thông tin hồ sơ người chơi hiện tại (UserId, Username, Email, NakamaUserId, LastLoginIp) từ JWT.
        /// </summary>
        [Authorize]
        [HttpGet("me")]
        public async Task<IActionResult> GetProfile()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                return Unauthorized(new { message = "Token không hợp lệ!" });

            var user = await _context.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new
                {
                    userId = u.Id,
                    u.Username,
                    u.Email,
                    nakamaUserId = u.NakamaUserId != null ? u.NakamaUserId.ToString() : null,
                    u.PlayFabId,
                    u.IsActive,
                    u.TokenVersion,
                    u.LastLoginIp,
                    u.LastLoginAt
                })
                .FirstOrDefaultAsync(HttpContext.RequestAborted);

            if (user == null)
                return NotFound(new { message = "Tài khoản không tồn tại!" });

            return Ok(user);
        }

        // ==================== HÀM PHỤ TRỢ: LẤY IP CLIENT, REFRESH TOKEN, SINH ID, JWT & EMAIL ====================
        /// <summary>Lấy địa chỉ IP thật của client sau middleware ForwardedHeaders an toàn (chống giả mạo header).</summary>
        private string GetClientIpAddress()
        {
            // Chỉ tin cậy RemoteIpAddress (đã được UseForwardedHeaders chuẩn hóa an toàn từ KnownProxies = Loopback),
            // tuyệt đối không đọc trực tiếp CF-Connecting-IP / X-Forwarded-For từ client để chống giả mạo IP.
            var remoteIp = HttpContext.Connection.RemoteIpAddress;
            if (remoteIp == null)
                return "unknown";

            if (remoteIp.IsIPv4MappedToIPv6)
                remoteIp = remoteIp.MapToIPv4();

            var ip = remoteIp.ToString();
            return ip.Length > 45 ? ip[..45] : ip;
        }

        /// <summary>Sinh Refresh Token ngẫu nhiên 48 byte (hạn 14 ngày) và chỉ lưu bản băm SHA-256 vào DB.</summary>
        private string IssueRefreshToken(User user)
        {
            var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
            user.RefreshTokenHash = HashRefreshToken(rawToken);
            user.RefreshTokenExpiresAt = DateTime.UtcNow.AddDays(14);
            return rawToken;
        }

        /// <summary>Băm chuỗi Refresh Token thô bằng SHA-256 trước khi lưu hoặc tra cứu trong PostgreSQL.</summary>
        private static string HashRefreshToken(string rawToken)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
            return Convert.ToHexString(bytes);
        }

        /// <summary>Sinh UserId duy nhất 12 ký tự hex chữ thường đảm bảo chứa cả chữ cái (a-f) lẫn chữ số (0-9).</summary>
        private async Task<string> GenerateUniqueUserIdAsync()
        {
            const int maxAttempts = 50;
            for (var i = 0; i < maxAttempts; i++)
            {
                // 6 byte ngẫu nhiên = 12 ký tự hex chữ thường (ví dụ: 4a5d68e87df6)
                var candidate = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

                // Đảm bảo UserId luôn chứa cả chữ cái (a-f) lẫn chữ số (0-9)
                if (!candidate.Any(char.IsLetter) || !candidate.Any(char.IsDigit))
                    continue;

                var exists = await _context.Users.AnyAsync(u => u.Id == candidate);
                if (!exists)
                    return candidate;
            }

            throw new InvalidOperationException("Không thể sinh UserId 12 ký tự chữ + số duy nhất sau 50 lần thử.");
        }

        /// <summary>Tạo JSON Web Token (HMAC-SHA256, hiệu lực 2 giờ) chứa UserId, Email, Username và claim token_version.</summary>
        private string GenerateJwtToken(User user)
        {
            var jwtKey = _configuration["Jwt:Key"] ?? throw new InvalidOperationException("Thiếu Jwt:Key");
            var jwtIssuer = _configuration["Jwt:Issuer"] ?? throw new InvalidOperationException("Thiếu Jwt:Issuer");
            var jwtAudience = _configuration["Jwt:Audience"] ?? throw new InvalidOperationException("Thiếu Jwt:Audience");

            var tokenHandler = new JwtSecurityTokenHandler();
            var key = Encoding.UTF8.GetBytes(jwtKey);

            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, user.Id),
                    new Claim(ClaimTypes.Email, user.Email),
                    new Claim(ClaimTypes.Name, user.Username),
                    new Claim("token_version", user.TokenVersion.ToString())
                }),
                Expires = DateTime.UtcNow.AddHours(2),
                Issuer = jwtIssuer,
                Audience = jwtAudience,
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
            };

            var token = tokenHandler.CreateToken(tokenDescriptor);
            return tokenHandler.WriteToken(token);
        }

        /// <summary>Kết nối SMTP (STARTTLS cổng 587, timeout 10s) bằng MailKit để gửi email HTML chứa mã OTP khôi phục mật khẩu.</summary>
        private async Task SendResetEmailAsync(string toEmail, string resetToken, int expireMinutes, CancellationToken ct)
        {
            var (smtpServer, smtpPort, senderName, senderEmail, appPassword) = GetEmailSettings();

            if (string.IsNullOrWhiteSpace(senderName))
                senderName = "Game Support";

            if (string.IsNullOrWhiteSpace(senderEmail))
                throw new InvalidOperationException("Thiếu cấu hình EmailSettings:SenderEmail");

            if (string.IsNullOrWhiteSpace(appPassword))
                throw new InvalidOperationException("Thiếu cấu hình EmailSettings:AppPassword");

            if (string.IsNullOrWhiteSpace(smtpServer))
                smtpServer = "smtp.gmail.com";

            var email = new MimeMessage();
            email.From.Add(new MailboxAddress(senderName, senderEmail));
            email.To.Add(MailboxAddress.Parse(toEmail));
            email.Subject = "Mã khôi phục mật khẩu tài khoản Game";
            email.Body = new TextPart("html")
            {
                Text = $@"
                    <h3>Yêu cầu đặt lại mật khẩu</h3>
                    <p>Mã xác nhận của bạn là: <b>{resetToken}</b></p>
                    <p>Mã có hiệu lực trong {expireMinutes} phút. Vui lòng không chia sẻ mã này cho bất kỳ ai.</p>"
            };

            // Đặt Timeout 10 giây tránh treo worker Kestrel/Nginx nếu SMTP bị chặn cổng 587
            using var smtp = new SmtpClient { Timeout = 10_000 };
            await smtp.ConnectAsync(smtpServer, smtpPort, SecureSocketOptions.StartTls, ct);
            await smtp.AuthenticateAsync(senderEmail, appPassword, ct);
            await smtp.SendAsync(email, ct);
            await smtp.DisconnectAsync(true, ct);
        }
    }

    // ==================== DTOs CÓ VALIDATION ====================
    public class RegisterRequest
    {
        [Required][EmailAddress][MaxLength(256)] public string Email { get; set; } = string.Empty;
        [Required][MinLength(3)][MaxLength(100)] public string Username { get; set; } = string.Empty;
        [Required][MinLength(6)][MaxLength(72)] public string Password { get; set; } = string.Empty;
    }

    public class LoginRequest
    {
        [Required][EmailAddress][MaxLength(256)] public string Email { get; set; } = string.Empty;
        [Required][MaxLength(72)] public string Password { get; set; } = string.Empty;
    }

    public class ChangePasswordRequest
    {
        [Required][MaxLength(72)] public string OldPassword { get; set; } = string.Empty;
        [Required][MinLength(6)][MaxLength(72)] public string NewPassword { get; set; } = string.Empty;
    }

    public class ForgotPasswordRequest
    {
        [Required][EmailAddress][MaxLength(256)] public string Email { get; set; } = string.Empty;
    }

    public class ResetPasswordRequest
    {
        [Required][EmailAddress][MaxLength(256)] public string Email { get; set; } = string.Empty;
        [Required][MaxLength(32)] public string Token { get; set; } = string.Empty;
        [Required][MinLength(6)][MaxLength(72)] public string NewPassword { get; set; } = string.Empty;
    }

    public class RefreshTokenRequest
    {
        [Required][MaxLength(256)] public string RefreshToken { get; set; } = string.Empty;
    }
}