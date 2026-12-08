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

        private static readonly TimeSpan DefaultResetTokenLifetime = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

        public AuthController(
            AppDbContext context,
            IConfiguration configuration,
            IHttpClientFactory httpClientFactory,
            IWebHostEnvironment env,
            ILogger<AuthController> logger,
            INakamaService nakamaService)
        {
            _context = context;
            _configuration = configuration;
            _httpClientFactory = httpClientFactory;
            _env = env;
            _logger = logger;
            _nakamaService = nakamaService;
        }

        private TimeSpan GetResetTokenLifetime()
        {
            var minutes = _configuration.GetValue<int?>("Auth:ResetTokenMinutes");
            return (minutes.HasValue && minutes.Value > 0)
                ? TimeSpan.FromMinutes(minutes.Value)
                : DefaultResetTokenLifetime;
        }

        private static bool IsResetTokenExpired(User user, DateTime utcNow)
        {
            return string.IsNullOrWhiteSpace(user.ResetToken) ||
                   !user.ResetTokenExpiry.HasValue ||
                   user.ResetTokenExpiry.Value <= utcNow;
        }

        private async Task ClearResetTokenAsync(User user)
        {
            user.ResetToken = null;
            user.ResetTokenExpiry = null;
            await _context.SaveChangesAsync();
        }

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

        private bool HasValidEmailConfig()
        {
            var (_, _, _, senderEmail, appPassword) = GetEmailSettings();

            return !string.IsNullOrWhiteSpace(senderEmail) &&
                   !string.IsNullOrWhiteSpace(appPassword) &&
                   appPassword != "16_KY_TU_APP_PASSWORD_GMAIL";
        }

        // ==================== 1. API ĐĂNG KÝ ====================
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

            // Khởi tạo User mới với TokenVersion = 1 và IsActive = true
            var user = new User
            {
                Id = await GenerateUniqueSixDigitIdAsync(),
                Email = normalizedEmail,
                Username = normalizedUsername,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
                TokenVersion = 1,
                IsActive = true
            };

            // Thử lại tối đa 5 lần nếu xảy ra race-condition trùng UserId 6 chữ số hoặc unique constraint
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
                    user.Id = await GenerateUniqueSixDigitIdAsync();
                }
            }

            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Hệ thống đang bận khi tạo tài khoản, vui lòng thử lại." });
        }

        // ==================== 2. API ĐĂNG NHẬP (GỘP LUỒNG NAKAMA & PLAYFAB) ====================
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            var normalizedEmail = request.Email.Trim().ToLowerInvariant();
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail);

            if (user == null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
                return Unauthorized(new { message = "Sai email hoặc mật khẩu!" });

            if (!user.IsActive)
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "Tài khoản đã bị vô hiệu hóa!" });

            // Hỗ trợ cả PlayFab:SecretKey (chuẩn) và PlayFab:DeveloperSecretKey (legacy user-secrets)
            var titleId = _configuration["PlayFab:TitleId"];
            var secretKey = _configuration["PlayFab:SecretKey"] ?? _configuration["PlayFab:DeveloperSecretKey"];

            if (string.IsNullOrWhiteSpace(titleId) || string.IsNullOrWhiteSpace(secretKey))
                return StatusCode(500, new { message = "Thiếu cấu hình PlayFab TitleId hoặc SecretKey." });

            // Bước A: Đồng bộ / khởi tạo tài khoản bên Nakama qua custom ID (gb_{UserId})
            var nakamaSession = await _nakamaService.EnsureNakamaAccountAsync(user, HttpContext.RequestAborted);
            if (nakamaSession != null &&
                !string.IsNullOrWhiteSpace(nakamaSession.NakamaUserId) &&
                Guid.TryParse(nakamaSession.NakamaUserId, out var parsedNakamaId) &&
                user.NakamaUserId != parsedNakamaId)
            {
                user.NakamaUserId = parsedNakamaId;
                await _context.SaveChangesAsync(HttpContext.RequestAborted);
            }

            // Bước B: Sinh JWT nội bộ của GameBackend (kèm token_version để hỗ trợ thu hồi phiên)
            var jwtToken = GenerateJwtToken(user);

            // Bước C: Đăng nhập ServerCustomId sang PlayFab và lưu lại PlayFabId nếu chưa có
            try
            {
                var client = _httpClientFactory.CreateClient("PlayFab");
                using var playFabHttpRequest = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"https://{titleId}.playfabapi.com/Server/LoginWithServerCustomId");
                playFabHttpRequest.Headers.Add("X-SecretKey", secretKey);
                playFabHttpRequest.Content = JsonContent.Create(new
                {
                    ServerCustomId = $"Player_{user.Id}",
                    CreateAccount = true
                });

                using var response = await client.SendAsync(playFabHttpRequest, HttpContext.RequestAborted);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync(HttpContext.RequestAborted);
                    _logger.LogWarning("PlayFab LoginWithServerCustomId thất bại ({StatusCode}) cho User {UserId}: {Error}",
                        (int)response.StatusCode, user.Id, error);
                    return StatusCode(StatusCodes.Status502BadGateway,
                        new { message = "Không thể kết nối dịch vụ PlayFab." });
                }

                await using var stream = await response.Content.ReadAsStreamAsync(HttpContext.RequestAborted);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: HttpContext.RequestAborted);

                if (!doc.RootElement.TryGetProperty("data", out var data))
                {
                    _logger.LogWarning("Phản hồi PlayFab thiếu trường 'data' cho User {UserId}", user.Id);
                    return StatusCode(StatusCodes.Status502BadGateway,
                        new { message = "Phản hồi từ dịch vụ PlayFab không hợp lệ." });
                }

                var playFabId = data.TryGetProperty("PlayFabId", out var pfId) ? pfId.GetString() : null;
                if (!string.IsNullOrWhiteSpace(playFabId) && user.PlayFabId != playFabId)
                {
                    user.PlayFabId = playFabId;
                    await _context.SaveChangesAsync(HttpContext.RequestAborted);
                }

                string? entityToken = null;
                if (data.TryGetProperty("EntityToken", out var entityTokenObj) &&
                    entityTokenObj.TryGetProperty("EntityToken", out var entityTokenProp))
                {
                    entityToken = entityTokenProp.GetString();
                }

                return Ok(new
                {
                    token = jwtToken,
                    userId = user.Id,
                    username = user.Username,
                    nakamaUserId = user.NakamaUserId?.ToString() ?? nakamaSession?.NakamaUserId,
                    nakamaToken = nakamaSession?.Token,
                    nakamaRefreshToken = nakamaSession?.RefreshToken,
                    playFabId = user.PlayFabId ?? playFabId,
                    sessionTicket = data.TryGetProperty("SessionTicket", out var ticket) ? ticket.GetString() : null,
                    entityToken
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogError(ex, "Lỗi giao tiếp PlayFab khi đăng nhập User {UserId}", user.Id);
                return StatusCode(StatusCodes.Status502BadGateway,
                    new { message = "Dịch vụ PlayFab tạm thời không phản hồi, vui lòng thử lại sau." });
            }
        }

        // ==================== 3. API ĐỔI MẬT KHẨU (YÊU CẦU JWT) ====================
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

            // Cập nhật hash mật khẩu mới và tăng TokenVersion để đồng bộ sang Nakama
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
            user.TokenVersion += 1;
            await _context.SaveChangesAsync(HttpContext.RequestAborted);

            await _nakamaService.SyncAccountStatusAsync(
                user.Id,
                user.NakamaUserId?.ToString(),
                user.IsActive,
                user.TokenVersion,
                HttpContext.RequestAborted);

            return Ok(new { message = "Đổi mật khẩu thành công!" });
        }

        // ==================== 4. API QUÊN MẬT KHẨU (GỬI MAILKIT) ====================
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

            // Dọn token cũ nếu đã quá hạn
            if (!string.IsNullOrEmpty(user.ResetToken) && IsResetTokenExpired(user, now))
            {
                await ClearResetTokenAsync(user);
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

            if (!string.Equals(user.ResetToken.Trim(), normalizedToken, StringComparison.Ordinal))
                return BadRequest(new { message = "Mã xác nhận không chính xác!" });

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
            user.ResetToken = null;
            user.ResetTokenExpiry = null;
            user.TokenVersion += 1;
            await _context.SaveChangesAsync(HttpContext.RequestAborted);

            await _nakamaService.SyncAccountStatusAsync(
                user.Id,
                user.NakamaUserId?.ToString(),
                user.IsActive,
                user.TokenVersion,
                HttpContext.RequestAborted);

            return Ok(new { message = "Đổi mật khẩu thành công!" });
        }

        // ==================== HÀM PHỤ TRỢ: SINH ID 6 CHỮ SỐ, TẠO JWT & GỬI EMAIL ====================
        private async Task<string> GenerateUniqueSixDigitIdAsync()
        {
            while (true)
            {
                var candidate = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString("D6");
                var exists = await _context.Users.AnyAsync(u => u.Id == candidate);
                if (!exists)
                    return candidate;
            }
        }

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
}
