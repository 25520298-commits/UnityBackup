using GameBackend.Data;
using GameBackend.Models;
using Microsoft.EntityFrameworkCore;

namespace GameBackend.Services;

public record ParticipantResultDto(
    int UserId,
    string Team,
    int Score,
    int Kills,
    int Deaths,
    int Assists,
    int RatingDelta,
    bool IsWinner);

public class GameHubService
{
    private readonly GameDbContext _db;

    public GameHubService(GameDbContext db)
    {
        _db = db;
    }

    public async Task<bool> CompleteMatchAndUpdateLeaderboardAsync(
        Guid matchId,
        int seasonId,
        string queueType,
        int? winnerUserId,
        IReadOnlyList<ParticipantResultDto> results,
        CancellationToken ct = default)
    {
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
            match.WinnerUserId = winnerUserId;
            match.EndedAt = DateTime.UtcNow;

            foreach (var item in results)
            {
                var team = string.IsNullOrWhiteSpace(item.Team) ? "Solo" : item.Team.Trim();
                if (team.Length > 16)
                    team = team[..16];

                var participant = match.Participants.FirstOrDefault(p => p.UserId == item.UserId);
                if (participant == null)
                {
                    participant = new MatchParticipant
                    {
                        MatchId = match.MatchId,
                        UserId = item.UserId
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
                    [item.UserId, seasonId, queueType], ct);

                if (ratingRow == null)
                {
                    ratingRow = new PlayerRating
                    {
                        UserId = item.UserId,
                        SeasonId = seasonId,
                        QueueType = queueType,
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

    public Task<List<PlayerRating>> GetTopLeaderboardAsync(
        int seasonId,
        string queueType,
        int limit = 50,
        CancellationToken ct = default)
    {
        return _db.PlayerRatings
            .AsNoTracking()
            .Where(r => r.SeasonId == seasonId && r.QueueType == queueType)
            .OrderByDescending(r => r.Rating)
            .ThenByDescending(r => r.Wins)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct);
    }

    public async Task<ChatMessage> SendChatMessageAsync(
        Guid channelId,
        int senderUserId,
        string content,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Chat message cannot be empty.", nameof(content));

        var trimmed = content.Trim();
        if (trimmed.Length > 1000)
            trimmed = trimmed[..1000];

        var channelExists = await _db.ChatChannels.AnyAsync(c => c.ChannelId == channelId, ct);
        if (!channelExists)
            throw new KeyNotFoundException("Không tìm thấy kênh chat.");

        var message = new ChatMessage
        {
            ChannelId = channelId,
            SenderUserId = senderUserId,
            Content = trimmed,
            CreatedAt = DateTime.UtcNow
        };

        _db.ChatMessages.Add(message);
        await _db.SaveChangesAsync(ct);
        return message;
    }
}
