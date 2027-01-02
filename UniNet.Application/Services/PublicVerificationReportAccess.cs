using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;

namespace UniNet.Application.Services;

internal static class PublicVerificationReportAccess
{
    internal static bool IsPublicCompleted(ProjectVisibility visibility, ProjectStatus status) =>
        visibility == ProjectVisibility.Public && status == ProjectStatus.Completed;

    // The client may choose to display only passed results. Both finalized outcomes
    // can be read through the report API, but pending/cancelled cases stay private.
    internal static bool CanRead(AccountRole role, ProjectVerification verification) =>
        (role is AccountRole.Student or AccountRole.Partner) &&
        (verification.Status is ProjectVerificationStatus.Verified or ProjectVerificationStatus.Failed) &&
        IsPublicCompleted(verification.Project.Visibility, verification.Project.Status);
}
