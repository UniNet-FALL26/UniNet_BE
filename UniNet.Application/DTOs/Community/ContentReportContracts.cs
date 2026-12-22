using System.Text.Json.Serialization;
using UniNet.Application.DTOs.Projects;

namespace UniNet.Application.DTOs.Community;

public sealed record ReviewContentReportRequest(bool? IsViolation);

public sealed record ContentReportResponse(
    Guid Id, Guid? PostId, Guid ReporterUserId, string ReporterName, string Reason,
    short Status, DateTimeOffset CreatedAt, short? PostStatus, bool IsPostDeleted,
    Guid AuthorUserId, string AuthorName, string? Description, List<string> MediaUrls,
    Guid? ProjectId = null, string TargetType = "Post", string? ProjectTitle = null, short? ProjectStatus = null)
{
    // Only the individual report detail endpoint includes the full project.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HubProject? Project { get; init; }
}
