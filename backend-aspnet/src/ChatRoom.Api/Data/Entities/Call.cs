namespace ChatRoom.Api.Data.Entities;

public static class CallStatuses
{
    public const string Ringing = "ringing";
    public const string Active = "active";
    public const string Ended = "ended";
    public const string Missed = "missed";
    public const string Declined = "declined";
    public const string Cancelled = "cancelled";
    public const string Busy = "busy";
}

public static class CallParticipantStatuses
{
    public const string Waiting = "waiting";
    public const string Ringing = "ringing";
    public const string Joined = "joined";
    public const string Declined = "declined";
    public const string Busy = "busy";
    public const string Left = "left";
    public const string Removed = "removed";
    public const string Missed = "missed";
    public const string Cancelled = "cancelled";
}

public class Call
{
    public Guid Id { get; set; }
    public long RoomId { get; set; }
    public string Status { get; set; } = CallStatuses.Ringing;
    public string Type { get; set; } = "video";
    public long StartedBy { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? AnsweredAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? EndReason { get; set; }
    public DateTime? WarningSentAt { get; set; }

    public Room Room { get; set; } = null!;
    public User Starter { get; set; } = null!;
    public ICollection<CallParticipant> Participants { get; set; } = new List<CallParticipant>();
}

public class CallParticipant
{
    public Guid CallId { get; set; }
    public long UserId { get; set; }
    public string Status { get; set; } = CallParticipantStatuses.Waiting;
    public DateTime InvitedAt { get; set; }
    public DateTime? AnsweredAt { get; set; }
    public DateTime? ConnectedAt { get; set; }
    public DateTime? DisconnectedAt { get; set; }
    public long ConnectedSeconds { get; set; }
    public DateTime? RemovedAt { get; set; }
    public long? RemovedBy { get; set; }

    public Call Call { get; set; } = null!;
    public User User { get; set; } = null!;
}

public class CallUsage
{
    public long UserId { get; set; }
    public DateOnly MonthUtc { get; set; }
    public decimal ParticipantMinutes { get; set; }

    public User User { get; set; } = null!;
}
