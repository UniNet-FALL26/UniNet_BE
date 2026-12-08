using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using UniNet.Domain.Enums;

namespace UniNet.Application;

public record SaveReportDraftRequest(
    [StringLength(10000)] string? Summary = null,
    [StringLength(30000)] string? Findings = null,
    [StringLength(10000)] string? Recommendations = null,
    JsonElement? Assessment = null);

public record ReportDraftResponse(Guid AssignmentId, SaveReportDraftRequest Draft, DateTimeOffset SavedAt);

public record SubmitReportRequest(Guid AssignmentId,
    [Required, StringLength(10000)] string Summary,
    [Required, StringLength(30000)] string Findings,
    [Required, StringLength(10000)] string Recommendations,
    ProjectVerificationStatus? Outcome = null,
    ProjectAssessmentInput? Assessment = null);

public record ReportResponse(Guid Id, Guid AssignmentId, Guid ProjectVerificationId,
    string Summary, string? Findings, string? Recommendations,
    ProjectVerificationStatus? Outcome, Guid SubmittedByUserId, DateTimeOffset SubmittedAt,
    ProjectAssessmentResult? Assessment = null);
