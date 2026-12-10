namespace ChatRoom.Api.Dtos;

public sealed class StartCallRequest
{
    public string RoomSlug { get; set; } = "";
    public string Type { get; set; } = "video";
}

public sealed class InviteCallRequest
{
    public List<long> UserIds { get; set; } = new();
}

public sealed class CallDto
{
    public Guid Id { get; set; }
    public string RoomSlug { get; set; } = "";
    public string Type { get; set; } = "";
    public string Status { get; set; } = "";
    public long StartedBy { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? AnsweredAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? EndReason { get; set; }
    public int ParticipantCount { get; set; }
}

public sealed class CallTokenDto
{
    public CallDto Call { get; set; } = new();
    public string Token { get; set; } = "";
    public string ServerUrl { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
}
