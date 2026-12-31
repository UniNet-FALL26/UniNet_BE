using System.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using UniNet.Application.Common;
using UniNet.Application.Interfaces;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

public sealed class MeetingService(UniNetDbContext db, IConfiguration configuration, IMeetingProviderClient? providers = null) : IMeetingService
{
    public async Task<MeetingResponse> GetAsync(Guid assignmentId, Guid accountId, CancellationToken ct = default)
    {
        var assignment = await GetAuthorizedAsync(assignmentId, accountId, false, ct);
        return ToResponse(assignment);
    }

    public async Task<MeetingJoinResponse> JoinAsync(Guid assignmentId, Guid accountId, CancellationToken ct = default)
    {
        var assignment = await GetAuthorizedAsync(assignmentId, accountId, false, ct);
        var verification = assignment.ProjectVerification;
        Require(verification.MeetingEndAt == null, "INVALID_MEETING_STATE", "The meeting has already ended.", 409);
        Require(HasRoom(verification), "MEETING_ROOM_REQUIRED", "Create the meeting room before joining it.", 409);
        var meeting = ToResponse(assignment);
        return new(assignment.Id, verification.Id, meeting.JoinUrl!, meeting.Provider);
    }

    private const string Jitsi = "Jitsi";
    private const string GoogleMeet = "GoogleMeet";
    private static string? CurrentProvider(ProjectVerification v) => v.MeetingProvider ?? (v.MeetingRoomName != null ? Jitsi : null);
    private static bool HasRoom(ProjectVerification v) => CurrentProvider(v) == GoogleMeet
        ? !string.IsNullOrWhiteSpace(v.MeetingJoinUrl) : v.MeetingRoomName != null;
    private bool GoogleConfigured => providers != null && configuration.GetValue<bool>("GoogleMeet:Enabled") &&
        new[] { "ClientId", "ClientSecret", "RefreshToken" }.All(k => !string.IsNullOrWhiteSpace(configuration["GoogleMeet:" + k]));
    private string[] AvailableProviders()
    {
        var values = new List<string>();
        try { RequireBaseUri(); values.Add(Jitsi); } catch (MeetingException) { }
        if (GoogleConfigured) values.Add(GoogleMeet);
        return values.ToArray();
    }

    public Task<MeetingResponse> GetOrCreateRoomAsync(Guid assignmentId, Guid accountId,
        CancellationToken ct = default) => MutateAsync(assignmentId, accountId, false, async assignment =>
    {
        var v = assignment.ProjectVerification;
        Require(v.MeetingEndAt == null, "INVALID_MEETING_STATE", "The meeting has already ended.", 409);
        if (HasRoom(v)) return;
        // Jitsi is always first. If the HTTP probe/configuration fails, try the configured Google fallback.
        try { await CreateRoomAsync(v, Jitsi, ct); }
        catch (MeetingException ex) when (GoogleConfigured && (ex.Code is "JITSI_NOT_CONFIGURED" or "JITSI_UNAVAILABLE"))
        { await CreateRoomAsync(v, GoogleMeet, ct); }
    }, ct);

    public Task<MeetingResponse> SwitchProviderAsync(Guid assignmentId, Guid accountId, SwitchMeetingProviderRequest request,
        CancellationToken ct = default) => MutateAsync(assignmentId, accountId, true, async assignment =>
    {
        var v = assignment.ProjectVerification;
        Require(v.MeetingEndAt == null, "INVALID_MEETING_STATE", "The meeting has already ended.", 409);
        Require(request.Provider is Jitsi or GoogleMeet, "INVALID_MEETING_PROVIDER", "Nền tảng phòng họp không hợp lệ.", 400);
        if (HasRoom(v) && CurrentProvider(v) == request.Provider) return;
        Require(request.ExpectedProvider == null || request.ExpectedProvider == CurrentProvider(v),
            "MEETING_CONFLICT", "Phòng họp đã thay đổi. Vui lòng tải lại.", 409);
        await CreateRoomAsync(v, request.Provider, ct);
    }, ct);

    private async Task CreateRoomAsync(ProjectVerification v, string provider, CancellationToken ct)
    {
        if (provider == Jitsi)
        {
            var name = "uninet-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            var url = new Uri(RequireBaseUri(), Uri.EscapeDataString(name));
            if (providers != null && configuration.GetValue("Jitsi:HealthCheckEnabled", true))
                Require(await providers.IsJitsiAvailableAsync(url, ct), "JITSI_UNAVAILABLE", "Jitsi hiện không khả dụng.", 503);
            v.MeetingRoomName = name;
            v.MeetingJoinUrl = url.AbsoluteUri;
            v.ExternalMeetingId = null;
        }
        else
        {
            Require(GoogleConfigured, "GOOGLE_MEET_NOT_CONFIGURED", "Google Meet chưa được cấu hình.", 503);
            var room = await providers!.CreateGoogleRoomAsync(ct);
            v.MeetingRoomName = null;
            v.MeetingJoinUrl = room.Url;
            v.ExternalMeetingId = room.Id;
        }
        v.MeetingProvider = provider;
        v.UpdatedAt = DateTimeOffset.UtcNow;
    }

    public Task<MeetingResponse> StartAsync(Guid assignmentId, Guid accountId, CancellationToken ct = default) =>
        MutateAsync(assignmentId, accountId, true, assignment =>
        {
            Require(HasRoom(assignment.ProjectVerification),
                "MEETING_ROOM_REQUIRED", "Create the meeting room before starting it.", 409);
            VerificationMeetingLifecycle.Start(assignment, DateTimeOffset.UtcNow, allowRepeated: true);
            return Task.CompletedTask;
        }, ct);

    public Task<MeetingResponse> EndAsync(Guid assignmentId, Guid accountId, CancellationToken ct = default) =>
        MutateAsync(assignmentId, accountId, true, assignment =>
        {
            VerificationMeetingLifecycle.End(assignment, DateTimeOffset.UtcNow, allowRepeated: true);
            return Task.CompletedTask;
        }, ct);
    private async Task<VerificationAssignment> GetAuthorizedAsync(Guid assignmentId, Guid accountId,
        bool verificatorOnly, CancellationToken ct, bool allowMembers = true)
    {
        var user = await db.UserProfiles.Include(p => p.Account)
            .FirstOrDefaultAsync(p => p.AccountId == accountId, ct)
            ?? throw new MeetingException("PROFILE_NOT_FOUND", "User profile not found.", 404);
        Require(user.Account.Status == AccountStatus.Active, "FORBIDDEN", "An active account is required.", 403);
        var assignment = await db.VerificationAssignments.Include(a => a.ProjectVerification).ThenInclude(v => v.Project)
            .Include(a => a.ReplacedBy).FirstOrDefaultAsync(a => a.Id == assignmentId, ct)
            ?? throw new MeetingException("ASSIGNMENT_NOT_FOUND", "Assignment not found.", 404);
        var assigned = user.Account.Role == AccountRole.Assessor && assignment.AssignedToUserId == user.Id;
        var participant = !verificatorOnly && (assignment.ProjectVerification.Project.CreatorId == user.Id ||
            allowMembers && await ProjectMembership.IsEffectiveMemberAsync(db, assignment.ProjectVerification.ProjectId, user.Id, ct));
        Require(assigned || participant, "FORBIDDEN", "Only active project members or the assigned assessor can access this meeting.", 403);
        try { VerificationMeetingLifecycle.RequireActive(assignment); }
        catch (AssignmentException ex) { throw new MeetingException(ex.Code, ex.Message, ex.Status); }
        var verification = assignment.ProjectVerification;
        Require(verification.BookingStatus == VerificationBookingStatus.Confirmed && verification.BookingConfirmedAt.HasValue,
            "BOOKING_NOT_CONFIRMED", "A confirmed booking is required.", 409);
        Require(verification.ScheduledStartAt.HasValue && verification.ScheduledEndAt > verification.ScheduledStartAt,
            "INVALID_VERIFICATION_SCHEDULE", "A valid meeting schedule is required.", 409);
        return assignment;
    }

    private MeetingResponse ToResponse(VerificationAssignment assignment)
    {
        var verification = assignment.ProjectVerification;
        // Finished meetings retain metadata, but no longer advertise a join URL.
        var provider = CurrentProvider(verification);
        var joinUrl = HasRoom(verification) && verification.MeetingEndAt == null
            ? verification.MeetingJoinUrl ?? new Uri(RequireBaseUri(), Uri.EscapeDataString(verification.MeetingRoomName!)).AbsoluteUri : null;
        // roomName remains a nonempty readiness marker for older clients; Google uses resource name.
        return new(assignment.Id, verification.Id, verification.MeetingRoomName ?? verification.ExternalMeetingId, joinUrl,
            verification.ScheduledStartAt, verification.ScheduledEndAt, verification.MeetingStartAt, verification.MeetingEndAt,
            provider, AvailableProviders());
    }
    private Uri RequireBaseUri()
    {
        var value = configuration["Jitsi:BaseUrl"];
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
            throw new MeetingException("JITSI_NOT_CONFIGURED", "Configure Jitsi:BaseUrl as an HTTPS origin without credentials, query or fragment.", 503);
        return uri;
    }

    private async Task<MeetingResponse> MutateAsync(Guid assignmentId, Guid accountId, bool verificatorOnly,
        Func<VerificationAssignment, Task> action, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            if (db.Database.IsNpgsql())
            {
                var locked = await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({assignmentId.ToString()}, 0)) AS \"Value\"").SingleAsync(ct);
                Require(locked, "MEETING_CONFLICT", "Phòng họp đang được cập nhật. Vui lòng thử lại.", 409);
            }
            var assignment = await GetAuthorizedAsync(assignmentId, accountId, verificatorOnly, ct, allowMembers: false);

            await action(assignment);
            var result = ToResponse(assignment);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (AssignmentException ex) { throw new MeetingException(ex.Code, ex.Message, ex.Status); }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException ||
            ex is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected } ||
            ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected } })
        {
            throw new MeetingException("MEETING_CONFLICT", "Meeting data changed concurrently. Reload and try again.", 409);
        }
    }

    private static void Require(bool condition, string code, string message, int status)
    {
        if (!condition) throw new MeetingException(code, message, status);
    }
}
