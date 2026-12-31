namespace UniNet.Application;

public record MeetingJoinResponse(Guid AssignmentId, Guid ProjectVerificationId, string JoinUrl, string? Provider = null);

public record MeetingResponse(Guid AssignmentId, Guid ProjectVerificationId, string? RoomName,
    string? JoinUrl, DateTimeOffset? ScheduledStartAt, DateTimeOffset? ScheduledEndAt,
    DateTimeOffset? MeetingStartAt, DateTimeOffset? MeetingEndAt, string? Provider = null,
    IReadOnlyList<string>? AvailableProviders = null);

public record SwitchMeetingProviderRequest(string Provider, string? ExpectedProvider = null);
