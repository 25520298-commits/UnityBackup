using GameBackend.Models;
using Microsoft.EntityFrameworkCore;

namespace GameBackend;

/// <summary>
/// DbContext quản lý xác thực tài khoản và liên kết định danh (PlayFab, Nakama).
/// Dùng chung database PostgreSQL 'gameauthdb' (container fps-nakama-postgres, port 5433) với GameDbContext
/// nhưng tách riêng migration tại thư mục Migrations/App để độc lập với schema gameplay.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(u => u.LastLoginIp).HasMaxLength(45);
            entity.Property(u => u.LastLoginAt);
            entity.ToTable("Users");
            entity.HasKey(u => u.Id);

            // Ánh xạ property Id (mã 12 ký tự hex chữ + số dạng chuỗi, ví dụ 4a5d68e87df6) sang cột UserId trong PostgreSQL
            entity.Property(u => u.Id)
                .HasColumnName("UserId")
                .HasMaxLength(16)
                .IsRequired();

            entity.Property(u => u.Email)
                .HasMaxLength(256)
                .IsRequired();

            entity.Property(u => u.Username)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(u => u.PasswordHash)
                .IsRequired();

            entity.Property(u => u.PlayFabId)
                .HasMaxLength(32);

            // UUID người dùng bên Nakama được đồng bộ sau khi đăng nhập thành công
            entity.Property(u => u.NakamaUserId);

            entity.Property(u => u.RefreshTokenHash)
                .HasMaxLength(256);

            entity.Property(u => u.RefreshTokenExpiresAt);

            entity.Property(u => u.ResetToken)
                .HasMaxLength(32);

            // Giữ tên cột ResetTokenExpiresAt nhất quán với schema hiện có
            entity.Property(u => u.ResetTokenExpiry)
                .HasColumnName("ResetTokenExpiresAt");

            entity.Property(u => u.ResetTokenFailedAttempts)
                .HasDefaultValue(0)
                .ValueGeneratedNever()
                .IsRequired();

            // Dùng ValueGeneratedNever để EF Core luôn gửi giá trị từ ứng dụng, tránh ghi đè ngoài ý muốn bởi sentinel của bool/int
            entity.Property(u => u.TokenVersion)
                .HasDefaultValue(1)
                .ValueGeneratedNever()
                .IsRequired();

            entity.Property(u => u.IsActive)
                .HasDefaultValue(true)
                .ValueGeneratedNever()
                .IsRequired();

            // Ràng buộc duy nhất cho Email, Username, NakamaUserId và index tìm kiếm RefreshTokenHash
            entity.HasIndex(u => u.Email)
                .IsUnique();

            entity.HasIndex(u => u.Username)
                .IsUnique();

            entity.HasIndex(u => u.NakamaUserId)
                .IsUnique()
                .HasFilter("\"NakamaUserId\" IS NOT NULL");

            entity.HasIndex(u => u.RefreshTokenHash)
                .HasFilter("\"RefreshTokenHash\" IS NOT NULL");
        });
    }
}
