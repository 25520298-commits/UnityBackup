using GameBackend.Models;
using Microsoft.EntityFrameworkCore;
using GameMatch = GameBackend.Models.Match;
using MatchEntityBuilder = Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<GameBackend.Models.Match>;

namespace GameBackend.Data;

/// <summary>
/// DbContext quản lý dữ liệu gameplay (trận đấu, bảng xếp hạng mùa giải, kênh chat và tin nhắn).
/// Dùng chung database PostgreSQL 'gameauthdb' (container fps-nakama-postgres, port 5433) với AppDbContext
/// để tách biệt ranh giới nghiệp vụ Auth và GameHub nhưng vẫn dùng chung một kết nối vật lý.
/// </summary>
public class GameDbContext : DbContext
{
    public GameDbContext(DbContextOptions<GameDbContext> options) : base(options)
    {
    }

    public DbSet<GameMatch> Matches => Set<GameMatch>();
    public DbSet<MatchParticipant> MatchParticipants => Set<MatchParticipant>();
    public DbSet<Season> Seasons => Set<Season>();
    public DbSet<PlayerRating> PlayerRatings => Set<PlayerRating>();
    public DbSet<ChatChannel> ChatChannels => Set<ChatChannel>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Bảng Matches: dùng gen_random_uuid() và NOW() chuẩn PostgreSQL 16 (thay thế NEWSEQUENTIALID/SYSUTCDATETIME của SQL Server)
        modelBuilder.Entity<GameMatch>((MatchEntityBuilder entity) =>
        {
            entity.HasKey(m => m.MatchId);
            entity.Property(m => m.MatchId).HasDefaultValueSql("gen_random_uuid()");
            entity.Property(m => m.ExternalMatchId).HasMaxLength(64);
            entity.Property(m => m.IdempotencyKey).HasMaxLength(128);
            entity.Property(m => m.GameMode).HasMaxLength(32).IsRequired();
            entity.Property(m => m.MapName).HasMaxLength(64).IsRequired();
            entity.Property(m => m.Status).HasMaxLength(20).HasDefaultValue(MatchStatuses.Pending).IsRequired();
            entity.Property(m => m.WinnerUserId).HasMaxLength(16);
            entity.Property(m => m.StartedAt).HasDefaultValueSql("NOW()");
            // PostgreSQL yêu cầu dấu ngoặc kép "..." cho tên cột phân biệt hoa/thường trong partial index filter
            entity.HasIndex(m => m.ExternalMatchId).IsUnique().HasFilter("\"ExternalMatchId\" IS NOT NULL");
            entity.HasIndex(m => m.IdempotencyKey).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
            entity.HasIndex(m => m.WinnerUserId).HasFilter("\"WinnerUserId\" IS NOT NULL");
            entity.HasIndex(m => new { m.Status, m.StartedAt });
        });

        // Bảng MatchParticipants: lưu chỉ số từng người chơi trong một trận đấu (Unique theo cặp MatchId + UserId)
        modelBuilder.Entity<MatchParticipant>(entity =>
        {
            entity.HasKey(p => p.MatchParticipantId);
            entity.Property(p => p.UserId).HasMaxLength(16).IsRequired();
            entity.Property(p => p.Team).HasMaxLength(16).HasDefaultValue("Solo").IsRequired();
            entity.Property(p => p.JoinedAt).HasDefaultValueSql("NOW()");
            entity.HasOne(p => p.Match)
                  .WithMany(m => m.Participants)
                  .HasForeignKey(p => p.MatchId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(p => new { p.MatchId, p.UserId }).IsUnique();
            entity.HasIndex(p => p.UserId);
        });

        // Bảng Seasons: định nghĩa các mùa giải xếp hạng (chỉ tối đa 1 season active cùng lúc)
        modelBuilder.Entity<Season>(entity =>
        {
            entity.HasKey(s => s.SeasonId);
            entity.Property(s => s.Name).HasMaxLength(64).IsRequired();
            entity.Property(s => s.StartAt).HasDefaultValueSql("NOW()");
            entity.Property(s => s.IsActive).HasDefaultValue(true);
            entity.HasIndex(s => s.IsActive).IsUnique().HasFilter("\"IsActive\" = true");
        });

        // Bảng PlayerRatings: khóa chính tổng hợp (UserId, SeasonId, QueueType) và index giảm dần theo Rating để query top leaderboard
        modelBuilder.Entity<PlayerRating>(entity =>
        {
            entity.HasKey(r => new { r.UserId, r.SeasonId, r.QueueType });
            entity.Property(r => r.UserId).HasMaxLength(16).IsRequired();
            entity.Property(r => r.QueueType).HasMaxLength(32).IsRequired();
            entity.Property(r => r.Rating).HasDefaultValue(1000);
            entity.Property(r => r.UpdatedAt).HasDefaultValueSql("NOW()");
            entity.HasOne(r => r.Season)
                  .WithMany(s => s.PlayerRatings)
                  .HasForeignKey(r => r.SeasonId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => new { r.SeasonId, r.QueueType, r.Rating })
                  .IsDescending(false, false, true);
        });

        // Bảng ChatChannels: phân loại kênh chat (Global, Match, Team, Whisper...)
        modelBuilder.Entity<ChatChannel>(entity =>
        {
            entity.HasKey(c => c.ChannelId);
            entity.Property(c => c.ChannelId).HasDefaultValueSql("gen_random_uuid()");
            entity.Property(c => c.ChannelType).HasMaxLength(20).IsRequired();
            entity.Property(c => c.ReferenceId).HasMaxLength(64);
            entity.Property(c => c.CreatedAt).HasDefaultValueSql("NOW()");
            entity.HasIndex(c => new { c.ChannelType, c.ReferenceId }).IsUnique();
        });

        // Bảng ChatMessages: lưu lịch sử tin nhắn theo kênh, index giảm dần theo CreatedAt và index ExpiresAt để dọn tin hết hạn tối ưu bộ nhớ
        modelBuilder.Entity<ChatMessage>(entity =>
        {
            entity.HasKey(msg => msg.MessageId);
            entity.Property(msg => msg.SenderUserId).HasMaxLength(16).IsRequired();
            entity.Property(msg => msg.Content).HasMaxLength(1000).IsRequired();
            entity.Property(msg => msg.CreatedAt).HasDefaultValueSql("NOW()");
            entity.Property(msg => msg.ExpiresAt).HasDefaultValueSql("NOW() + INTERVAL '7 days'").IsRequired();
            entity.HasOne(msg => msg.Channel)
                  .WithMany(c => c.Messages)
                  .HasForeignKey(msg => msg.ChannelId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(msg => new { msg.ChannelId, msg.CreatedAt })
                  .IsDescending(false, true);
            entity.HasIndex(msg => msg.SenderUserId);
            entity.HasIndex(msg => msg.ExpiresAt);
        });
    }
}
