namespace ChatRoom.Api.Services;

public sealed class CallsOptions
{
    public bool EnablePublicRooms { get; set; }
    public int RingTimeoutSeconds { get; set; } = 45;
    public int MaxRingRecipients { get; set; } = 20;
    public int MaxParticipants { get; set; } = 8;
    public int MaxDurationMinutes { get; set; } = 60;
    public int WarningAtMinutes { get; set; } = 55;
    public int InviteActionsPerMinute { get; set; } = 10;
    public int GlobalMonthlyParticipantMinutes { get; set; } = 5000;
    public int PerUserMonthlyParticipantMinutes { get; set; } = 600;
    public int UsageGatePercent { get; set; } = 80;
    public int TokenTtlMinutes { get; set; } = 10;
    public int ReconcileIntervalSeconds { get; set; } = 30;
}

public sealed class LiveKitOptions
{
    public string Url { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string ApiSecret { get; set; } = "";
}
