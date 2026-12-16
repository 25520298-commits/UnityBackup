namespace GameBackend.Models;

public static class MatchStatuses
{
    public const string Pending = "Pending";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

public class Match
{
    public Guid MatchId { get; set; }
    public string? ExternalMatchId { get; set; }
    public string? IdempotencyKey { get; set; }
    public string GameMode { get; set; } = string.Empty;
    public string MapName { get; set; } = string.Empty;
    public string Status { get; set; } = MatchStatuses.Pending;
    public string? WinnerUserId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? MetadataJson { get; set; }

    public ICollection<MatchParticipant> Participants { get; set; } = new List<MatchParticipant>();
}

public class MatchParticipant
{
    public long MatchParticipantId { get; set; }
    public Guid MatchId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Team { get; set; } = "Solo";
    public int Score { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
    public int Assists { get; set; }
    public int RatingDelta { get; set; }
    public bool IsWinner { get; set; }
    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }

    public Match? Match { get; set; }
}

public class Season
{
    public int SeasonId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<PlayerRating> PlayerRatings { get; set; } = new List<PlayerRating>();
}

public class PlayerRating
{
    public string UserId { get; set; } = string.Empty;
    public int SeasonId { get; set; }
    public string QueueType { get; set; } = "ranked";
    public int Rating { get; set; } = 1000;
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int WinStreak { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Season? Season { get; set; }
}

public class ChatChannel
{
    public Guid ChannelId { get; set; }
    public string ChannelType { get; set; } = string.Empty;
    public string? ReferenceId { get; set; }
    public DateTime CreatedAt { get; set; }

    public ICollection<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
}

public class ChatMessage
{
    public long MessageId { get; set; }
    public Guid ChannelId { get; set; }
    public string SenderUserId { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }

    public ChatChannel? Channel { get; set; }
}