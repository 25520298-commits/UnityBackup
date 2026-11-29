using System.Net;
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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Thiếu ConnectionStrings:DefaultConnection");

static void ConfigureSqlServer(SqlServerDbContextOptionsBuilder sql)
{
    sql.EnableRetryOnFailure(
        maxRetryCount: 5,
        maxRetryDelay: TimeSpan.FromSeconds(10),
        errorNumbersToAdd: null);
    sql.CommandTimeout(30);
}

// 1. Cấu hình Azure SQL Server (GameAuthDB) cho cả Auth và GameHub với retry khi mạng thoáng qua lỗi
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString, ConfigureSqlServer));

builder.Services.AddDbContext<GameDbContext>(options =>
    options.UseSqlServer(connectionString, ConfigureSqlServer));

// 2. Cấu hình xác thực JWT Bearer (fail-fast nếu thiếu cấu hình bắt buộc)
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
    });

builder.Services.AddAuthorization();

// 3. Cấu hình Rate Limiting chống Brute-force / Spam (tối đa 10 request/phút mỗi IP)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AuthPolicy", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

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

builder.Services.AddScoped<INakamaService, NakamaService>();
builder.Services.AddScoped<GameHubService>();
builder.Services.AddHttpClient("PlayFab", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();

var app = builder.Build();

// 4. Chỉ tin cậy Nginx Reverse Proxy trên loopback để lấy IP thật mà không bị giả mạo X-Forwarded-For
var forwardedOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    ForwardLimit = 1
};
forwardedOptions.KnownProxies.Add(IPAddress.Loopback);
forwardedOptions.KnownProxies.Add(IPAddress.IPv6Loopback);
app.UseForwardedHeaders(forwardedOptions);

// 5. Global Exception Handler tránh lộ stack trace hoặc trả 500 trống ở Production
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

var enableSwagger = app.Environment.IsDevelopment() ||
                    builder.Configuration.GetValue<bool>("EnableSwagger");

if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Đã bỏ app.UseHttpsRedirection() vì Nginx đảm nhận HTTPS (cổng 443) bên ngoài
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapControllers();
app.Run();