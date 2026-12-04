using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GameBackend.Models;

[Table("Users")]
public class User
{
    [Key]
    [Column("UserId")]
    public string Id { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string? PlayFabId { get; set; }
    public Guid? NakamaUserId { get; set; }
    public string? RefreshTokenHash { get; set; }
    public DateTime? RefreshTokenExpiresAt { get; set; }
    public string? ResetToken { get; set; }

    [Column("ResetTokenExpiresAt")]
    public DateTime? ResetTokenExpiry { get; set; }

    public int ResetTokenFailedAttempts { get; set; } = 0;

    public int TokenVersion { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    [MaxLength(45)]
    public string? LastLoginIp { get; set; }

    // Thời điểm đăng nhập / xác thực gần nhất (UTC)
    public DateTime? LastLoginAt { get; set; }
}