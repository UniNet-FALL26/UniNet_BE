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
        => (this.windows, this.busy, this.bookings, this.eligible) = (MergeWindows(windows), busy, bookings, eligible);

    private static List<Window> MergeWindows(List<Window> windows)
    {
        var merged = new List<Window>();
        foreach (var group in windows.GroupBy(w => w.UserId))
        {
            foreach (var window in group.OrderBy(w => w.Start).ThenBy(w => w.End))
            {
                if (merged.Count > 0 && merged[^1].UserId == window.UserId && merged[^1].End >= window.Start)
                {
                    var last = merged[^1];
                    merged[^1] = last with { End = last.End > window.End ? last.End : window.End,
                        CreatedAt = last.CreatedAt < window.CreatedAt ? last.CreatedAt : window.CreatedAt };
                }
                else merged.Add(window);
            }
        }
        return merged;
    }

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
        // Read the surrounding working days, not just the requested slice. A prior booking
        // can shift the free-window anchor even when it ends before the requested slot.
        var scanFrom = from > DateTimeOffset.MinValue.AddDays(1) ? from.AddDays(-1) : DateTimeOffset.MinValue;
        var scanTo = to < DateTimeOffset.MaxValue.AddDays(-1) ? to.AddDays(1) : DateTimeOffset.MaxValue;
        var ids = eligible.Keys.ToArray();
        var windows = await db.VerificatorAvailabilities.AsNoTracking().Where(a => ids.Contains(a.UserId) && a.StartAt < scanTo && a.EndAt > scanFrom)
            .Select(a => new Window(a.UserId, a.StartAt, a.EndAt, a.CreatedAt)).ToListAsync(ct);
        var busy = await db.VerificationAssignments.AsNoTracking().Where(a => a.ProjectVerificationId != v.Id && ids.Contains(a.AssignedToUserId) &&
            (a.Status == VerificationAssignmentStatus.Assigned || a.Status == VerificationAssignmentStatus.Overdue) &&
            a.ProjectVerification.Status == ProjectVerificationStatus.Pending &&
            (!a.ProjectVerification.ScheduledStartAt.HasValue || !a.ProjectVerification.ScheduledEndAt.HasValue ||
             (a.ProjectVerification.ScheduledStartAt < scanTo && a.ProjectVerification.ScheduledEndAt > scanFrom) ||
             (a.ProjectVerification.MeetingStartAt.HasValue && !a.ProjectVerification.MeetingEndAt.HasValue)))
            .Select(a => new Busy(a.AssignedToUserId, a.ProjectVerification.ScheduledStartAt,
                a.ProjectVerification.ScheduledEndAt, a.ProjectVerification.MeetingStartAt.HasValue &&
                !a.ProjectVerification.MeetingEndAt.HasValue)).ToListAsync(ct);
        var bookings = await db.ProjectVerifications.AsNoTracking().Where(b => b.Id != v.Id &&
            b.Status != ProjectVerificationStatus.Cancelled &&
            (b.BookingStatus == VerificationBookingStatus.Confirmed || b.BookingStatus == VerificationBookingStatus.Legacy ||
             (b.BookingStatus == VerificationBookingStatus.Held && b.ReservedUntil > now)) &&
            b.ScheduledStartAt < scanTo && b.ScheduledEndAt > scanFrom)
            .Select(b => new Booking(b.Project.CreatorId, b.ReservedVerificatorUserId,
                b.ScheduledStartAt!.Value, b.ScheduledEndAt!.Value)).ToListAsync(ct);
        return new(windows, busy, bookings, eligible);
    }

    public IEnumerable<(DateTimeOffset Start, DateTimeOffset End, List<Guid> Candidates)> GenerateSlots(ProjectVerificationPolicy policy,
        DateTimeOffset from, DateTimeOffset to, DateTimeOffset now, TimeZoneInfo zone) => FreeWindows()
        .SelectMany(w => policy.GenerateSlots(from, to, now, zone, w.Start, w.End)
            .Select(slot => (slot.Start, slot.End, Window: w)))
        .GroupBy(s => (s.Start, s.End))
        .OrderBy(g => g.Key.Start)
        .Select(g => (g.Key.Start, g.Key.End, OrderCandidates(g.Select(s => s.Window))));

    // Split continuous availability around actual commitments before generating slots. Never
    // anchor to a GET range: GET and PUT must agree even when their ranges differ.
    private IEnumerable<Window> FreeWindows()
    {
        foreach (var window in windows)
        {
            var assignments = busy.Where(b => b.UserId == window.UserId).ToList();
            if (assignments.Any(b => b.InProgress || !b.Start.HasValue || !b.End.HasValue)) continue;
            var occupied = assignments.Select(b => (Start: b.Start!.Value, End: b.End!.Value))
                .Concat(bookings.Where(b => b.UserId == window.UserId).Select(b => (b.Start, b.End)))
                .Where(b => b.Start < window.End && b.End > window.Start).OrderBy(b => b.Start);
            var cursor = window.Start;
            foreach (var block in occupied)
            {
                if (block.End <= cursor) continue;
                if (block.Start > cursor) yield return window with { Start = cursor, End = block.Start };
                cursor = block.End;
                if (cursor >= window.End) break;
            }
            if (cursor < window.End) yield return window with { Start = cursor };
        }
    }

    private List<Guid> OrderCandidates(IEnumerable<Window> candidates) => candidates
        .OrderBy(w => eligible[w.UserId].Active).ThenBy(w => eligible[w.UserId].Total)
        .ThenBy(w => w.CreatedAt).ThenBy(w => w.UserId).Select(w => w.UserId).Distinct().ToList();

    public List<Guid> Candidates(DateTimeOffset start, DateTimeOffset end) => OrderCandidates(FreeWindows()
        .Where(w => w.Start <= start && w.End >= end));

    public int Remaining(Guid leaderId, DateTimeOffset start, DateTimeOffset end, int? candidateCount = null)
    {
        var overlapping = bookings.Where(b => b.Start < end && b.End > start).ToList();
        if (overlapping.Any(b => b.LeaderId == leaderId)) return 0;
        // Legacy reservations have no named resource. Reserve their peak occupancy conservatively.
        var unallocated = Peak(overlapping.Where(b => !b.UserId.HasValue), start, end);
        return Math.Max(0, (candidateCount ?? Candidates(start, end).Count) - unallocated);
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
