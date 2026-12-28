using System.Net;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using GameBackend;
using GameBackend.Configuration;
using GameBackend.Data;
using GameBackend.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddUserSecrets<Program>(optional: true);
builder.Configuration.AddEnvironmentVariables();

// Đọc chuỗi kết nối PostgreSQL (ưu tiên biến môi trường / user-secrets, sau đó đến appsettings*.json).
// Lưu ý môi trường Docker local trên Windows: container fps-nakama-postgres map sang 127.0.0.1:5433
// (tránh xung đột port 5432 trên host) và tắt TLS nội bộ bằng SSL Mode=Disable để tránh lỗi handshake stream.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Thiếu ConnectionStrings:DefaultConnection");

// Cấu hình retry và timeout cho Npgsql 10 khi kết nối tới PostgreSQL 16 (gameauthdb).
static void ConfigurePostgreSql(NpgsqlDbContextOptionsBuilder npgsql)
{
    npgsql.EnableRetryOnFailure(
        maxRetryCount: 5,
        maxRetryDelay: TimeSpan.FromSeconds(10),
        errorCodesToAdd: null);
    npgsql.CommandTimeout(30);
}

// 1. Đăng ký 2 DbContext tách biệt nghiệp vụ nhưng dùng chung database PostgreSQL 'gameauthdb':
//    - AppDbContext: bảng Users (Auth, PlayFabId, NakamaUserId, ResetToken)
//    - GameDbContext: bảng Matches, MatchParticipants, Seasons, PlayerRatings, ChatChannels, ChatMessages
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString, ConfigurePostgreSql));

builder.Services.AddDbContext<GameDbContext>(options =>
    options.UseNpgsql(connectionString, ConfigurePostgreSql));

// 2. Cấu hình xác thực JWT Bearer (kiểm tra fail-fast ngay lúc khởi động nếu thiếu Key/Issuer/Audience)
var jwtKey = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Thiếu Jwt:Key");
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? throw new InvalidOperationException("Thiếu Jwt:Issuer");
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? throw new InvalidOperationException("Thiếu Jwt:Audience");
var key = Encoding.UTF8.GetBytes(jwtKey);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(key),
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        // Kiểm tra TokenVersion & IsActive để thu hồi ngay JWT cũ khi user đổi mật khẩu hoặc bị khóa tài khoản
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var tokenVerStr = context.Principal?.FindFirstValue("token_version");

                if (string.IsNullOrWhiteSpace(userId) || !int.TryParse(tokenVerStr, out var tokenVer))
                {
                    context.Fail("Token thiếu thông tin định danh hoặc token_version.");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var authCache = context.HttpContext.RequestServices.GetRequiredService<UserAuthStateCache>();
                var userState = await authCache.GetOrFetchAsync(userId, db, context.HttpContext.RequestAborted);

                if (userState == null || !userState.IsActive || userState.TokenVersion != tokenVer)
                {
                    context.Fail("Phiên đăng nhập đã bị thu hồi hoặc tài khoản đã bị vô hiệu hóa.");
                }
            }
        };
    });

builder.Services.AddAuthorization();

// 3. Cấu hình CORS cho Swagger UI và Unity WebGL/Client gọi API ổn định
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
var hasCorsOrigins = allowedOrigins is { Length: > 0 };
builder.Services.AddCors(options =>
{
    options.AddPolicy("GameClientCors", policy =>
    {
        if (hasCorsOrigins)
        {
            policy.WithOrigins(allowedOrigins!)
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
        else if (builder.Environment.IsDevelopment())
        {
            policy.AllowAnyOrigin()
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
    });
});

// 4. Cấu hình Rate Limiting chống Brute-force / Spam trên Auth, Chat và Leaderboard
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    static string GetClientKey(HttpContext httpContext)
    {
        var userId = httpContext.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
            return $"uid:{userId}";

        var ip = httpContext.Connection.RemoteIpAddress;
        if (ip is { IsIPv4MappedToIPv6: true })
            ip = ip.MapToIPv4();
        return $"ip:{ip?.ToString() ?? "unknown"}";
    }

    options.AddPolicy("AuthPolicy", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress;
        if (ip is { IsIPv4MappedToIPv6: true })
            ip = ip.MapToIPv4();

        return RateLimitPartition.GetSlidingWindowLimiter(
            partitionKey: ip?.ToString() ?? "unknown",
            factory: _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0
            });
    });

    options.AddPolicy("ChatPolicy", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetClientKey(httpContext),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("LeaderboardPolicy", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetClientKey(httpContext),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 40,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

// 5. Cấu hình tích hợp Nakama (HTTP API & Internal Sync) và PlayFab HTTP Client
builder.Services.Configure<NakamaOptions>(
    builder.Configuration.GetSection(NakamaOptions.SectionName));

builder.Services.AddHttpClient(NakamaService.HttpClientName, (sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<NakamaOptions>>().Value;
    if (!string.IsNullOrWhiteSpace(opts.BaseUrl))
    {
        client.BaseAddress = new Uri(opts.BaseUrl.TrimEnd('/'));
    }

    var timeoutSec = opts.TimeoutSeconds > 0 ? opts.TimeoutSeconds : 10;
    client.Timeout = TimeSpan.FromSeconds(timeoutSec);
});

builder.Services.AddMemoryCache();
builder.Services.AddSingleton<UserAuthStateCache>();
builder.Services.AddScoped<INakamaService, NakamaService>();
builder.Services.AddScoped<GameHubService>();
builder.Services.AddHostedService<PendingMatchRetryService>();
builder.Services.AddHostedService<ChatMessageCleanupService>();
builder.Services.AddHostedService<AuthTokenCleanupService>();
builder.Services.AddHttpClient("PlayFab", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
});

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgresql");

var app = builder.Build();

// Cảnh báo sớm khi thiếu cấu hình đồng bộ Nakama hoặc CORS ở Production
var nakamaOpts = app.Services.GetRequiredService<IOptions<NakamaOptions>>().Value;
var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
if (string.IsNullOrWhiteSpace(nakamaOpts.InternalSyncKey) || string.IsNullOrWhiteSpace(nakamaOpts.HttpKey))
{
    startupLogger.LogWarning("Nakama:InternalSyncKey hoặc Nakama:HttpKey đang trống; các endpoint/RPC đồng bộ nội bộ sẽ bị từ chối.");
}
if (!app.Environment.IsDevelopment() && !hasCorsOrigins)
{
    startupLogger.LogWarning("Cors:AllowedOrigins đang trống trong môi trường {Environment}; CORS cross-origin bị khóa mặc định.", app.Environment.EnvironmentName);
}

// 6. Chỉ tin cậy Nginx/Cloudflared proxy nội bộ (loopback + Docker bridge 172.16.0.0/12) để lấy IP thật của người chơi
var forwardedOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    ForwardLimit = 2
};
forwardedOptions.KnownProxies.Add(IPAddress.Loopback);
forwardedOptions.KnownProxies.Add(IPAddress.IPv6Loopback);
forwardedOptions.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
app.UseForwardedHeaders(forwardedOptions);

// 7. Global Exception Handler tránh lộ stack trace hoặc trả 500 trống ở Production
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exceptionFeature = context.Features.Get<IExceptionHandlerFeature>();
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("GlobalException");
        if (exceptionFeature?.Error != null)
        {
            logger.LogError(exceptionFeature.Error, "Unhandled exception on {Method} {Path}",
                context.Request.Method, context.Request.Path);
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new
        {
            message = "Đã xảy ra lỗi hệ thống, vui lòng thử lại sau."
        });
    });
});

// Cho phép bật Swagger khi ở Development hoặc cấu hình EnableSwagger=true
var enableSwagger = app.Environment.IsDevelopment() ||
                    builder.Configuration.GetValue<bool>("EnableSwagger");
if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Đã bỏ app.UseHttpsRedirection() vì Nginx đảm nhận TLS/HTTPS (cổng 443) bên ngoài
app.UseCors("GameClientCors");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapControllers();
app.Run();
