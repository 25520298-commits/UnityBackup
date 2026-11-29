using GameBackend.Models;
using Microsoft.EntityFrameworkCore;
using GameMatch = GameBackend.Models.Match;
using MatchEntityBuilder = Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<GameBackend.Models.Match>;

namespace GameBackend.Data;

public class GameDbContext : DbContext
{
    public GameDbContext(DbContextOptions<GameDbContext> options) : base(options)
    {
    }

    // Giữ nguyên các DbSet hiện có của bạn (ví dụ Users)
    public DbSet<GameMatch> Matches => Set<GameMatch>();
    public DbSet<MatchParticipant> MatchParticipants => Set<MatchParticipant>();
    public DbSet<Season> Seasons => Set<Season>();
    public DbSet<PlayerRating> PlayerRatings => Set<PlayerRating>();
    public DbSet<ChatChannel> ChatChannels => Set<ChatChannel>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<GameMatch>((MatchEntityBuilder entity) =>
        {
            entity.HasKey(m => m.MatchId);
            entity.Property(m => m.MatchId).HasDefaultValueSql("NEWSEQUENTIALID()");
            entity.Property(m => m.ExternalMatchId).HasMaxLength(64);
            entity.Property(m => m.GameMode).HasMaxLength(32).IsRequired();
            entity.Property(m => m.MapName).HasMaxLength(64).IsRequired();
            entity.Property(m => m.Status).HasMaxLength(20).HasDefaultValue(MatchStatuses.Pending).IsRequired();
            entity.Property(m => m.StartedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.HasIndex(m => m.ExternalMatchId).IsUnique().HasFilter("[ExternalMatchId] IS NOT NULL");
            entity.HasIndex(m => new { m.Status, m.StartedAt });
        });

        modelBuilder.Entity<MatchParticipant>(entity =>
        {
            entity.HasKey(p => p.MatchParticipantId);
            entity.Property(p => p.Team).HasMaxLength(16).HasDefaultValue("Solo").IsRequired();
            entity.Property(p => p.JoinedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.HasOne(p => p.Match)
                  .WithMany(m => m.Participants)
                  .HasForeignKey(p => p.MatchId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(p => new { p.MatchId, p.UserId }).IsUnique();
            entity.HasIndex(p => p.UserId);
        });

        modelBuilder.Entity<Season>(entity =>
        {
            entity.HasKey(s => s.SeasonId);
            entity.Property(s => s.Name).HasMaxLength(64).IsRequired();
            entity.Property(s => s.StartAt).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.Property(s => s.IsActive).HasDefaultValue(true);
        });

        modelBuilder.Entity<PlayerRating>(entity =>
        {
            entity.HasKey(r => new { r.UserId, r.SeasonId, r.QueueType });
            entity.Property(r => r.QueueType).HasMaxLength(32).IsRequired();
            entity.Property(r => r.Rating).HasDefaultValue(1000);
            entity.Property(r => r.UpdatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.HasOne(r => r.Season)
                  .WithMany(s => s.PlayerRatings)
                  .HasForeignKey(r => r.SeasonId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => new { r.SeasonId, r.QueueType, r.Rating })
                  .IsDescending(false, false, true);
        });

        modelBuilder.Entity<ChatChannel>(entity =>
        {
            entity.HasKey(c => c.ChannelId);
            entity.Property(c => c.ChannelId).HasDefaultValueSql("NEWSEQUENTIALID()");
            entity.Property(c => c.ChannelType).HasMaxLength(20).IsRequired();
            entity.Property(c => c.ReferenceId).HasMaxLength(64);
            entity.Property(c => c.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.HasIndex(c => new { c.ChannelType, c.ReferenceId });
        });

        modelBuilder.Entity<ChatMessage>(entity =>
        {
            entity.HasKey(msg => msg.MessageId);
            entity.Property(msg => msg.Content).HasMaxLength(1000).IsRequired();
            entity.Property(msg => msg.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            entity.HasOne(msg => msg.Channel)
                  .WithMany(c => c.Messages)
                  .HasForeignKey(msg => msg.ChannelId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(msg => new { msg.ChannelId, msg.CreatedAt })
                  .IsDescending(false, true);
            entity.HasIndex(msg => msg.SenderUserId);
        });
    }
}