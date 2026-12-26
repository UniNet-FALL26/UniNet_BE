namespace UniNet.Domain.Entities;

public sealed class ProjectVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public int VersionNumber { get; set; }
    public string SnapshotJson { get; set; } = null!;
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
