using GameBackend.Models;
using Microsoft.EntityFrameworkCore;

namespace GameBackend;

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
            entity.ToTable("Users");
            entity.HasKey(u => u.Id);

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

            entity.Property(u => u.NakamaUserId);

            entity.Property(u => u.RefreshTokenHash)
                .HasMaxLength(256);

            entity.Property(u => u.RefreshTokenExpiresAt);

            entity.Property(u => u.ResetToken)
                .HasMaxLength(32);

            entity.Property(u => u.ResetTokenExpiry)
                .HasColumnName("ResetTokenExpiresAt");

            entity.Property(u => u.TokenVersion)
                .HasDefaultValue(1)
                .ValueGeneratedNever()
                .IsRequired();

            entity.Property(u => u.IsActive)
                .HasDefaultValue(true)
                .ValueGeneratedNever()
                .IsRequired();

            entity.HasIndex(u => u.Email)
                .IsUnique();

            entity.HasIndex(u => u.Username)
                .IsUnique();
        });
    }
}