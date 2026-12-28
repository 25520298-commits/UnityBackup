using GameBackend.Data;
using GameBackend.Models;
using Microsoft.EntityFrameworkCore;

namespace GameBackend.Services;

public record ParticipantResultDto(
    string UserId,
    string Team,
    int Score,
    int Kills,
    int Deaths,
    int Assists,
    int RatingDelta,
    bool IsWinner);

/// <summary>
/// Service nghiệp vụ cốt lõi cho Game Hub: chốt kết quả trận + cập nhật Bảng xếp hạng trong transaction
/// và lưu tin nhắn chat có kèm ngày hết hạn (ExpiresAt) phục vụ dọn dẹp tự động.
/// </summary>
public class GameHubService
{
    public const int DefaultChatRetentionDays = 7;

    private readonly GameDbContext _db;
    private readonly int _chatRetentionDays;

    public GameHubService(GameDbContext db, IConfiguration configuration)
    {
        _db = db;
        var configuredDays = configuration.GetValue<int?>("Chat:MessageRetentionDays");
        _chatRetentionDays = configuredDays is > 0 and <= 365
            ? configuredDays.Value
            : DefaultChatRetentionDays;
    }

    /// <summary>Chốt trận đấu, cập nhật bảng MatchParticipants và cộng/trừ điểm MMR trên PlayerRatings trong một transaction an toàn.</summary>
    public async Task<bool> CompleteMatchAndUpdateLeaderboardAsync(
        Guid matchId,
        int seasonId,
        string queueType,
        string? winnerUserId,
        IReadOnlyList<ParticipantResultDto> results,
        CancellationToken ct = default)
    {
        var normalizedQueue = string.IsNullOrWhiteSpace(queueType)
            ? "ranked"
            : queueType.Trim().ToLowerInvariant();

        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            var match = await _db.Matches
                .Include(m => m.Participants)
                .FirstOrDefaultAsync(m => m.MatchId == matchId, ct);

            if (match == null)
                return false;

            if (match.Status == MatchStatuses.Completed)
                return true;

            var seasonExists = await _db.Seasons.AnyAsync(s => s.SeasonId == seasonId, ct);
            if (!seasonExists)
                throw new KeyNotFoundException($"SeasonId {seasonId} không tồn tại.");

            match.Status = MatchStatuses.Completed;
            match.WinnerUserId = string.IsNullOrWhiteSpace(winnerUserId) ? null : winnerUserId.Trim();
            match.EndedAt = DateTime.UtcNow;

            foreach (var item in results)
            {
                var normalizedUserId = item.UserId?.Trim();
                if (string.IsNullOrWhiteSpace(normalizedUserId))
                    continue;
                if (normalizedUserId.Length > 16)
                    normalizedUserId = normalizedUserId[..16];

                var team = string.IsNullOrWhiteSpace(item.Team) ? "Solo" : item.Team.Trim();
                if (team.Length > 16)
                    team = team[..16];

                var participant = match.Participants.FirstOrDefault(p => p.UserId == normalizedUserId);
                if (participant == null)
                {
                    participant = new MatchParticipant
                    {
                        MatchId = match.MatchId,
                        UserId = normalizedUserId
                    };
                    match.Participants.Add(participant);
                }

                participant.Team = team;
                participant.Score = item.Score;
                participant.Kills = item.Kills;
                participant.Deaths = item.Deaths;
                participant.Assists = item.Assists;
                participant.RatingDelta = item.RatingDelta;
                participant.IsWinner = item.IsWinner;
                participant.LeftAt ??= DateTime.UtcNow;

                var ratingRow = await _db.PlayerRatings.FindAsync(
                    [normalizedUserId, seasonId, normalizedQueue], ct);

                if (ratingRow == null)
                {
                    ratingRow = new PlayerRating
                    {
                        UserId = normalizedUserId,
                        SeasonId = seasonId,
                        QueueType = normalizedQueue,
                        Rating = 1000
                    };
                    _db.PlayerRatings.Add(ratingRow);
                }

                ratingRow.Rating = Math.Max(0, ratingRow.Rating + item.RatingDelta);
                if (item.IsWinner)
                {
                    ratingRow.Wins += 1;
                    ratingRow.WinStreak = ratingRow.WinStreak >= 0 ? ratingRow.WinStreak + 1 : 1;
                }
                else
                {
                    ratingRow.Losses += 1;
                    ratingRow.WinStreak = ratingRow.WinStreak <= 0 ? ratingRow.WinStreak - 1 : -1;
                }

                ratingRow.UpdatedAt = DateTime.UtcNow;
            }

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        });
    }

    /// <summary>Truy vấn danh sách Top bảng xếp hạng theo SeasonId và QueueType (1v1/2v2) sắp xếp theo Rating giảm dần.</summary>
    public Task<List<PlayerRating>> GetTopLeaderboardAsync(
        int seasonId,
        string queueType,
        int limit = 50,
        CancellationToken ct = default)
    {
        var normalizedQueue = string.IsNullOrWhiteSpace(queueType)
            ? "1v1"
            : queueType.Trim().ToLowerInvariant();

        return _db.PlayerRatings
            .AsNoTracking()
            .Where(r => r.SeasonId == seasonId && r.QueueType == normalizedQueue)
            .OrderByDescending(r => r.Rating)
            .ThenByDescending(r => r.Wins)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct);
    }

    /// <summary>Lưu tin nhắn chat mới vào PostgreSQL kèm thời điểm hết hạn ExpiresAt (mặc định 7 ngày) để tối ưu dung lượng.</summary>
    public async Task<ChatMessage> SendChatMessageAsync(
        Guid channelId,
        string senderUserId,
        string content,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(senderUserId))
            throw new ArgumentException("SenderUserId cannot be empty.", nameof(senderUserId));

        var normalizedSenderId = senderUserId.Trim();
        if (normalizedSenderId.Length > 16)
            throw new ArgumentException("SenderUserId exceeds maximum length of 16.", nameof(senderUserId));

        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Chat message cannot be empty.", nameof(content));

        var trimmed = content.Trim();
        if (trimmed.Length > 1000)
            trimmed = trimmed[..1000];

        var channelExists = await _db.ChatChannels.AnyAsync(c => c.ChannelId == channelId, ct);
        if (!channelExists)
            throw new KeyNotFoundException("Không tìm thấy kênh chat.");

        var now = DateTime.UtcNow;
        var message = new ChatMessage
        {
            ChannelId = channelId,
            SenderUserId = normalizedSenderId,
            Content = trimmed,
            CreatedAt = now,
            ExpiresAt = now.AddDays(_chatRetentionDays)
        };

        _db.ChatMessages.Add(message);
        await _db.SaveChangesAsync(ct);
        return message;
    }
}
