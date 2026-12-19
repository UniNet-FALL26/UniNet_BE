using Microsoft.EntityFrameworkCore;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;

namespace UniNet.Application.Services;

// Shared eligibility for assignment and booking. Availability must cover the entire meeting.
internal sealed class VerificationAvailabilityCalendar
{
    private sealed record Window(Guid UserId, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset CreatedAt);
    private sealed record Busy(Guid UserId, DateTimeOffset? Start, DateTimeOffset? End, bool InProgress);
    private sealed record Booking(Guid LeaderId, Guid? UserId, DateTimeOffset Start, DateTimeOffset End);
    private sealed record Workload(Guid UserId, int Active, int Total);
    private readonly List<Window> windows;
    private readonly List<Busy> busy;
    private readonly List<Booking> bookings;
    private readonly Dictionary<Guid, Workload> eligible;

    private VerificationAvailabilityCalendar(List<Window> windows, List<Busy> busy, List<Booking> bookings, Dictionary<Guid, Workload> eligible)
        => (this.windows, this.busy, this.bookings, this.eligible) = (windows, busy, bookings, eligible);

    public static IQueryable<UserProfile> EligibleUsers(UniNetDbContext db, ProjectVerification v)
    {
        var permitted = NotificationPermissionPolicy.Recipients(db, NotificationPermissionPolicy.EvidenceReview);
        return db.UserProfiles.Where(p => p.Account.Role == AccountRole.Assessor && p.Account.Status == AccountStatus.Active &&
            permitted.Any(a => a.Id == p.AccountId) &&
            db.AssessorSpecializations.Any(s => s.AssessorUserId == p.Id && s.Specialization.IsActive &&
                db.Projects.Any(project => project.Id == v.ProjectId && project.SpecializationId == s.SpecializationId)) &&
            p.Id != v.RequestByUserId && !db.Projects.Any(project => project.Id == v.ProjectId && project.CreatorId == p.Id) &&
            !db.ProjectMembers.Any(m => m.ProjectId == v.ProjectId && m.UserId == p.Id));
    }

    private static IQueryable<Workload> Workloads(UniNetDbContext db, ProjectVerification v, DateTimeOffset now) =>
        EligibleUsers(db, v).Select(p => new Workload(p.Id,
            db.VerificationAssignments.Count(a => a.AssignedToUserId == p.Id && a.ProjectVerificationId != v.Id &&
                (a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue) &&
                a.ProjectVerification.Status == ProjectVerificationStatus.Pending) +
            db.ProjectVerifications.Count(b => b.Id != v.Id && b.ReservedVerificatorUserId == p.Id &&
                b.Status == ProjectVerificationStatus.Pending &&
                ((b.BookingStatus == VerificationBookingStatus.Held && b.ReservedUntil > now) ||
                 (b.BookingStatus == VerificationBookingStatus.Confirmed && !b.Assignments.Any(a =>
                    a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue)))),
            db.VerificationAssignments.Count(a => a.AssignedToUserId == p.Id && a.ProjectVerificationId != v.Id)));

    public static async Task<List<Guid>> AssignmentCandidatesAsync(UniNetDbContext db, ProjectVerification v,
        bool replacement, DateTimeOffset now, CancellationToken ct)
    {
        List<Guid> candidates;
        // An ended meeting is replaced for report work only, not for a new meeting in the past.
        if (replacement && v.MeetingEndAt.HasValue)
            candidates = (await Workloads(db, v, now).ToListAsync(ct)).OrderBy(x => x.Active).ThenBy(x => x.Total)
                .ThenBy(x => x.UserId).Select(x => x.UserId).ToList();
        else if (v.ScheduledStartAt.HasValue && v.ScheduledEndAt.HasValue)
            candidates = (await LoadAsync(db, v, v.ScheduledStartAt.Value, v.ScheduledEndAt.Value, ct))
                .Candidates(v.ScheduledStartAt.Value, v.ScheduledEndAt.Value);
        else return [];
        if (!replacement) return candidates;
        var previous = (await db.VerificationAssignments.Where(a => a.ProjectVerificationId == v.Id)
            .Select(a => a.AssignedToUserId).ToListAsync(ct)).ToHashSet();
        return candidates.Where(id => !previous.Contains(id)).ToList();
    }

    public static async Task<VerificationAvailabilityCalendar> LoadAsync(UniNetDbContext db, ProjectVerification v,
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var eligible = (await Workloads(db, v, now).ToListAsync(ct)).ToDictionary(x => x.UserId);
        var windows = await db.VerificatorAvailabilities.AsNoTracking().Where(a => a.StartAt < to && a.EndAt > from)
            .Select(a => new Window(a.UserId, a.StartAt, a.EndAt, a.CreatedAt)).ToListAsync(ct);
        var busy = await db.VerificationAssignments.AsNoTracking().Where(a => a.ProjectVerificationId != v.Id &&
            (a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue) &&
            a.ProjectVerification.Status == ProjectVerificationStatus.Pending &&
            (!a.ProjectVerification.ScheduledStartAt.HasValue || !a.ProjectVerification.ScheduledEndAt.HasValue ||
             (a.ProjectVerification.ScheduledStartAt < to && a.ProjectVerification.ScheduledEndAt > from) ||
             (a.ProjectVerification.MeetingStartAt.HasValue && !a.ProjectVerification.MeetingEndAt.HasValue)))
            .Select(a => new Busy(a.AssignedToUserId, a.ProjectVerification.ScheduledStartAt,
                a.ProjectVerification.ScheduledEndAt, a.ProjectVerification.MeetingStartAt.HasValue &&
                !a.ProjectVerification.MeetingEndAt.HasValue)).ToListAsync(ct);
        var bookings = await db.ProjectVerifications.AsNoTracking().Where(b => b.Id != v.Id &&
            b.Status != ProjectVerificationStatus.Cancelled &&
            (b.BookingStatus == VerificationBookingStatus.Confirmed || b.BookingStatus == VerificationBookingStatus.Legacy ||
             (b.BookingStatus == VerificationBookingStatus.Held && b.ReservedUntil > now)) &&
            b.ScheduledStartAt < to && b.ScheduledEndAt > from)
            .Select(b => new Booking(b.Project.CreatorId, b.ReservedVerificatorUserId,
                b.ScheduledStartAt!.Value, b.ScheduledEndAt!.Value)).ToListAsync(ct);
        return new(windows, busy, bookings, eligible);
    }

    public IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> GenerateSlots(ProjectVerificationPolicy policy,
        DateTimeOffset from, DateTimeOffset to, DateTimeOffset now, TimeZoneInfo zone) => windows
        .Where(w => eligible.ContainsKey(w.UserId))
        .SelectMany(w => policy.GenerateSlots(from, to, now, zone, w.Start, w.End))
        .Distinct()
        .OrderBy(slot => slot.Start);

    public List<Guid> Candidates(DateTimeOffset start, DateTimeOffset end) => windows
        .Where(w => w.Start <= start && w.End >= end && eligible.ContainsKey(w.UserId))
        .OrderBy(w => eligible[w.UserId].Active).ThenBy(w => eligible[w.UserId].Total)
        .ThenBy(w => w.CreatedAt).ThenBy(w => w.UserId).Select(w => w.UserId).Distinct()
        .Where(id => !busy.Any(b => b.UserId == id && (b.InProgress || !b.Start.HasValue || !b.End.HasValue ||
                (b.Start < end && b.End > start))) &&
            !bookings.Any(b => b.UserId == id && b.Start < end && b.End > start)).ToList();

    public int Remaining(Guid leaderId, DateTimeOffset start, DateTimeOffset end)
    {
        var overlapping = bookings.Where(b => b.Start < end && b.End > start).ToList();
        if (overlapping.Any(b => b.LeaderId == leaderId)) return 0;
        // Legacy reservations have no named resource. Reserve their peak occupancy conservatively.
        var unallocated = Peak(overlapping.Where(b => !b.UserId.HasValue), start, end);
        return Math.Max(0, Candidates(start, end).Count - unallocated);
    }

    private static int Peak(IEnumerable<Booking> bookings, DateTimeOffset start, DateTimeOffset end)
    {
        var events = bookings.SelectMany(b => new[] { (At: b.Start < start ? start : b.Start, Delta: 1),
            (At: b.End > end ? end : b.End, Delta: -1) }).OrderBy(e => e.At).ThenBy(e => e.Delta);
        var occupancy = 0;
        var peak = 0;
        foreach (var item in events) { occupancy += item.Delta; peak = Math.Max(peak, occupancy); }
        return peak;
    }
}
