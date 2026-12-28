using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GameBackend.Services;

/// <summary>
/// Kiểm tra kết nối thực tế tới PostgreSQL (gameauthdb) cho endpoint /health.
/// </summary>
public sealed class PostgresHealthCheck : IHealthCheck
{
    private readonly AppDbContext _db;

    public PostgresHealthCheck(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>Thực thi kiểm tra kết nối trực tiếp tới PostgreSQL cho endpoint GET /health (trả Healthy hoặc Unhealthy).</summary>
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var canConnect = await _db.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? HealthCheckResult.Healthy("PostgreSQL is reachable.")
                : HealthCheckResult.Unhealthy("Cannot connect to PostgreSQL.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL health check failed.", ex);
        }
    }
}
