using Microsoft.EntityFrameworkCore;
using UniNet.Application;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Domain.Enums;
using Xunit;

namespace UniNet.Tests;

public sealed partial class ProjectVerificationTests
{
    private static async Task<Account> ClearCalendarAsync(Fixture f)
    {
        var staff = await f.Db.Accounts.Include(a => a.Profile).SingleAsync(a => a.Role == AccountRole.Assessor);
        f.Db.VerificatorAvailabilities.RemoveRange(await f.Db.VerificatorAvailabilities.ToListAsync());
        await f.Db.SaveChangesAsync();
        return staff;
    }

    [Fact]
    public async Task AvailabilityCrudNormalizesUtcAndEnforcesOwnershipAndActiveRole()
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        var service = new VerificatorAvailabilityService(f.Db);
        var slot = Fixture.Slot();
        await Error("FORBIDDEN", () => service.SaveAsync(f.Owner.Id, null, new(slot.StartAt, slot.EndAt)));
        var created = await service.SaveAsync(staff.Id, null,
            new(slot.StartAt.ToOffset(TimeSpan.FromHours(7)), slot.EndAt.ToOffset(TimeSpan.FromHours(7))));
        Assert.Equal(TimeSpan.Zero, created.StartAt.Offset);
        Assert.Equal(slot.StartAt, created.StartAt);
        Assert.Equal(created.Id, Assert.Single(await service.ListAsync(staff.Id, slot.StartAt, slot.EndAt)).Id);
        var otherStaff = Fixture.Account("OtherStaff", AccountRole.Assessor);
        f.Db.Accounts.Add(otherStaff);
        await f.Db.SaveChangesAsync();
        await Error("AVAILABILITY_NOT_FOUND", () => service.SaveAsync(otherStaff.Id, created.Id, new(slot.StartAt, slot.EndAt)));
        await Error("AVAILABILITY_NOT_FOUND", () => service.DeleteAsync(otherStaff.Id, created.Id));
        var updated = await service.SaveAsync(staff.Id, created.Id, new(slot.StartAt, slot.EndAt.AddHours(1)));
        Assert.Equal(slot.EndAt.AddHours(1), updated.EndAt);
        staff.Status = AccountStatus.Suspended;
        await f.Db.SaveChangesAsync();
        await Error("FORBIDDEN", () => service.ListAsync(staff.Id, slot.StartAt, slot.EndAt));
        staff.Status = AccountStatus.Active;
        await f.Db.SaveChangesAsync();
        await service.DeleteAsync(staff.Id, created.Id);
        Assert.Empty(await service.ListAsync(staff.Id, slot.StartAt, slot.EndAt));
    }

    [Fact]
    public async Task AvailabilityRejectsInvalidIntervalsAndOverlapButAllowsAdjacentWindows()
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        var service = new VerificatorAvailabilityService(f.Db);
        var slot = Fixture.Slot();
        foreach (var request in new SaveVerificatorAvailabilityRequest[]
        {
            new(slot.EndAt, slot.StartAt), new(slot.StartAt, slot.StartAt),
            new(DateTimeOffset.UtcNow.AddHours(-1), slot.EndAt),
            new(slot.StartAt, slot.StartAt.AddDays(32)), new(slot.StartAt.AddDays(365), slot.EndAt.AddDays(365))
        }) await Error("INVALID_AVAILABILITY_INTERVAL", () => service.SaveAsync(staff.Id, null, request));
        await Error("INVALID_AVAILABILITY_RANGE", () => service.ListAsync(staff.Id, slot.StartAt, slot.StartAt.AddDays(32)));
        await service.SaveAsync(staff.Id, null, new(slot.StartAt, slot.EndAt));
        await Error("AVAILABILITY_OVERLAP", () => service.SaveAsync(staff.Id, null, new(slot.StartAt.AddMinutes(1), slot.EndAt.AddMinutes(1))));
        await service.SaveAsync(staff.Id, null, new(slot.EndAt, slot.EndAt.AddHours(1)));
        Assert.Equal(2, (await service.ListAsync(staff.Id, slot.StartAt, slot.EndAt.AddHours(1))).Count);
    }

    [Fact]
    public async Task BookingRequiresAvailabilityCoveringWholeSlotAndProtectsActiveHold()
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        var slot = Fixture.Slot();
        Assert.Empty((await f.Service.GetAvailableMeetingSlotsAsync(id, f.Owner.Id, slot.StartAt, slot.EndAt)).Slots);
        await Error("MEETING_SLOT_UNAVAILABLE", () => f.Service.ScheduleMeetingAsync(id, f.Owner.Id, slot));
        var service = new VerificatorAvailabilityService(f.Db);
        var window = await service.SaveAsync(staff.Id, null, new(slot.StartAt.AddMinutes(1), slot.EndAt));
        Assert.Empty((await f.Service.GetAvailableMeetingSlotsAsync(id, f.Owner.Id, slot.StartAt, slot.EndAt)).Slots);
        await service.SaveAsync(staff.Id, window.Id, new(slot.StartAt, slot.EndAt));
        Assert.Single((await f.Service.GetAvailableMeetingSlotsAsync(id, f.Owner.Id, slot.StartAt, slot.EndAt)).Slots);
        await f.Service.ScheduleMeetingAsync(id, f.Owner.Id, slot);
        Assert.Equal(staff.Profile!.Id, (await f.Db.ProjectVerifications.SingleAsync()).ReservedVerificatorUserId);
        await Error("AVAILABILITY_IN_USE", () => service.DeleteAsync(staff.Id, window.Id));
        await Error("AVAILABILITY_IN_USE", () => service.SaveAsync(staff.Id, window.Id, new(slot.StartAt.AddMinutes(1), slot.EndAt)));
        await service.SaveAsync(staff.Id, window.Id, new(slot.StartAt.AddHours(-1), slot.EndAt.AddHours(1)));
        await f.Service.CancelAsync(id, f.Owner.Id, new("Cancel reservation"));
        await service.DeleteAsync(staff.Id, window.Id);
    }

    [Fact]
    public async Task ManualAssignmentRejectsUnmatchedAndPermissionRevokedAssessors()
    {
        await using var f = await Fixture.CreateAsync();
        f.Other.Role = AccountRole.Admin;
        var wrong = Fixture.Account("Wrong specialization", AccountRole.Assessor);
        f.Db.Accounts.Add(wrong);
        var denied = f.AddMatchingAssessor("Revoked permission");
        f.Db.Set<NotificationPermissionOverride>().Add(new() { AccountId = denied.Id,
            Permission = NotificationPermissionPolicy.EvidenceReview, IsGranted = false });
        await f.Db.SaveChangesAsync();
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        await f.PayAsync(id, f.Owner);
        var service = new AssignmentService(f.Db);
        Assert.Single(await service.GetSuitableVerificatorsAsync(id, f.Other.Id));
        foreach (var staff in new[] { wrong, denied })
            Assert.Equal("VERIFICATOR_UNAVAILABLE", (await Assert.ThrowsAsync<AssignmentException>(() =>
                service.CreateAsync(f.Other.Id, new(id, staff.Profile!.Id)))).Code);
    }

    [Fact]
    public async Task StudentCanReserveAnOffGridSlotAnchoredToAssessorAvailabilityWithoutOverlap()
    {
        await using var f = await Fixture.CreateAsync();
        f.Configuration["ProjectVerification:SlotStepMinutes"] = "30";
        var staff = await ClearCalendarAsync(f);
        var service = new VerificatorAvailabilityService(f.Db);
        var firstStart = Fixture.Slot().StartAt.AddMinutes(15);
        var secondStart = firstStart.AddMinutes(30);
        var end = secondStart.AddHours(1);
        await service.SaveAsync(staff.Id, null, new(firstStart, end));
        var first = (await f.CreateVerificationAsync()).Verification.Id;
        var second = (await f.CreateOtherVerificationAsync()).Verification.Id;

        var available = await f.Service.GetAvailableMeetingSlotsAsync(first, f.Owner.Id, firstStart, end);
        Assert.Equal(firstStart, Assert.Single(available.Slots).StartAt);
        var narrowed = await f.Service.GetAvailableMeetingSlotsAsync(first, f.Owner.Id, firstStart.AddMinutes(5), end);
        Assert.Empty(narrowed.Slots);
        await Error("INVALID_MEETING_SLOT", () => f.Service.ScheduleMeetingAsync(first, f.Owner.Id, new(secondStart, end)));

        var held = await f.Service.ScheduleMeetingAsync(first, f.Owner.Id, new(firstStart, firstStart.AddHours(1)));
        Assert.Equal(VerificationBookingStatus.Held, held.Verification.BookingStatus);
        Assert.Empty((await f.Service.GetAvailableMeetingSlotsAsync(second, f.Other.Id, secondStart, end)).Slots);
        await Error("MEETING_SLOT_UNAVAILABLE", () => f.Service.ScheduleMeetingAsync(second, f.Other.Id, new(secondStart, end)));
    }

    [Theory]
    [InlineData(30, 0)]
    [InlineData(60, 1)]
    [InlineData(90, 1)]
    [InlineData(120, 2)]
    [InlineData(150, 2)]
    [InlineData(180, 3)]
    public async Task ContinuousAvailabilityProducesOnlyFullNonOverlappingSlots(int minutes, int expected)
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        var start = Fixture.Slot().StartAt.AddMinutes(30);
        await new VerificatorAvailabilityService(f.Db).SaveAsync(staff.Id, null, new(start, start.AddMinutes(minutes)));
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        var slots = (await f.Service.GetAvailableMeetingSlotsAsync(id, f.Owner.Id, start, start.AddMinutes(minutes))).Slots;
        Assert.Equal(expected, slots.Count);
        for (var i = 0; i < expected; i++)
        {
            Assert.Equal(start.AddHours(i), slots[i].StartAt);
            Assert.Equal(start.AddHours(i + 1), slots[i].EndAt);
            Assert.Equal(1, slots[i].RemainingCapacity);
        }
    }

    [Fact]
    public async Task AdjacentAvailabilityCanCoverOneBookingAndBothRecordsAreProtected()
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        var start = Fixture.Slot().StartAt;
        var service = new VerificatorAvailabilityService(f.Db);
        var left = await service.SaveAsync(staff.Id, null, new(start, start.AddMinutes(30)));
        var right = await service.SaveAsync(staff.Id, null, new(start.AddMinutes(30), start.AddHours(1)));
        await service.SaveAsync(staff.Id, null, new(start.AddHours(1).AddMinutes(10), start.AddHours(1).AddMinutes(40)));
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        var slot = Assert.Single((await f.Service.GetAvailableMeetingSlotsAsync(id, f.Owner.Id, start, start.AddHours(2))).Slots);
        Assert.Equal(start, slot.StartAt);
        await f.Service.ScheduleMeetingAsync(id, f.Owner.Id, new(slot.StartAt, slot.EndAt));
        await Error("AVAILABILITY_IN_USE", () => service.DeleteAsync(staff.Id, left.Id));
        await Error("AVAILABILITY_IN_USE", () => service.DeleteAsync(staff.Id, right.Id));
        await Error("AVAILABILITY_IN_USE", () => service.SaveAsync(staff.Id, right.Id, new(start.AddMinutes(31), start.AddHours(1))));
        await f.Service.CancelAsync(id, f.Owner.Id, new("Cancel reservation"));
        await service.DeleteAsync(staff.Id, right.Id);
    }

    [Fact]
    public async Task VietnamSundaySlotsStayInsideWorkingHoursEvenWithOvernightAvailability()
    {
        await using var f = await Fixture.CreateAsync();
        f.Configuration["ProjectVerification:TimeZoneId"] = "Asia/Ho_Chi_Minh";
        f.Configuration["ProjectVerification:WorkdayStart"] = "08:00:00";
        f.Configuration["ProjectVerification:WorkdayEnd"] = "22:00:00";
        var staff = await ClearCalendarAsync(f);
        var sunday = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(2);
        while (sunday.DayOfWeek != DayOfWeek.Sunday) sunday = sunday.AddDays(1);
        var start = new DateTimeOffset(sunday.AddHours(7).AddMinutes(30), TimeSpan.FromHours(7));
        var end = start.AddHours(24).AddMinutes(90);
        await new VerificatorAvailabilityService(f.Db).SaveAsync(staff.Id, null, new(start, end));
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        var slots = (await f.Service.GetAvailableMeetingSlotsAsync(id, f.Owner.Id, start, end)).Slots;
        Assert.Equal(15, slots.Count);
        Assert.Equal(start.Date.AddHours(8), slots[0].StartAt.ToOffset(TimeSpan.FromHours(7)).DateTime);
        Assert.Equal(start.Date.AddHours(22), slots[13].EndAt.ToOffset(TimeSpan.FromHours(7)).DateTime);
        Assert.Equal(start.Date.AddDays(1).AddHours(8), slots[14].StartAt.ToOffset(TimeSpan.FromHours(7)).DateTime);
    }

    [Fact]
    public async Task ExistingOffGridHoldReanchorsFreeSlotsAndExpiryRestoresOriginalGrid()
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        var start = Fixture.Slot().StartAt;
        await new VerificatorAvailabilityService(f.Db).SaveAsync(staff.Id, null, new(start, start.AddHours(3)));
        var first = (await f.CreateVerificationAsync()).Verification.Id;
        var second = (await f.CreateOtherVerificationAsync()).Verification.Id;
        // Simulate a still-valid reservation created by the old 30-minute grid.
        var hold = await f.Db.ProjectVerifications.SingleAsync(v => v.Id == first);
        hold.BookingStatus = VerificationBookingStatus.Held;
        hold.ReservationId = Guid.NewGuid();
        hold.ReservedVerificatorUserId = staff.Profile!.Id;
        hold.ReservedUntil = DateTimeOffset.UtcNow.AddMinutes(30);
        hold.ScheduledStartAt = start.AddMinutes(30);
        hold.ScheduledEndAt = start.AddMinutes(90);
        await f.Db.SaveChangesAsync();
        var available = await f.Service.GetAvailableMeetingSlotsAsync(second, f.Other.Id, start, start.AddHours(3));
        var slot = Assert.Single(available.Slots);
        Assert.Equal(start.AddMinutes(90), slot.StartAt);
        var narrow = await f.Service.GetAvailableMeetingSlotsAsync(second, f.Other.Id, slot.StartAt, slot.EndAt);
        Assert.Equal(slot.StartAt, Assert.Single(narrow.Slots).StartAt);
        await f.Service.ScheduleMeetingAsync(second, f.Other.Id, new(slot.StartAt, slot.EndAt));
        hold.ReservedUntil = DateTimeOffset.UtcNow.AddSeconds(-1);
        await f.Db.SaveChangesAsync();
        await f.Service.CancelAsync(second, f.Other.Id, new("Cancel reservation"));
        var restored = await f.Service.GetAvailableMeetingSlotsAsync(first, f.Owner.Id, start, start.AddHours(3));
        Assert.Equal(new[] { start, start.AddHours(1), start.AddHours(2) }, restored.Slots.Select(s => s.StartAt));
    }

    [Fact]
    public async Task DifferentAssessorGridsOfferOnlyTheirOwnSlotsAndKeepOtherAssessorAvailable()
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        var other = Fixture.Account("Offset assessor", AccountRole.Assessor);
        other.Profile!.VerificatorAvailabilities.Clear();
        f.Db.Accounts.Add(other);
        f.Db.AssessorSpecializations.Add(new() { Assessor = other.Profile, SpecializationId = f.Project.SpecializationId!.Value });
        await f.Db.SaveChangesAsync();
        var start = Fixture.Slot().StartAt;
        var service = new VerificatorAvailabilityService(f.Db);
        await service.SaveAsync(staff.Id, null, new(start, start.AddHours(2)));
        await service.SaveAsync(other.Id, null, new(start.AddMinutes(30), start.AddMinutes(150)));
        var first = (await f.CreateVerificationAsync()).Verification.Id;
        var second = (await f.CreateOtherVerificationAsync()).Verification.Id;
        var slots = (await f.Service.GetAvailableMeetingSlotsAsync(first, f.Owner.Id, start, start.AddMinutes(150))).Slots;
        Assert.Equal(new[] { start, start.AddMinutes(30), start.AddHours(1), start.AddMinutes(90) }, slots.Select(s => s.StartAt));
        Assert.All(slots, s => Assert.Equal(1, s.RemainingCapacity));
        await f.Service.ScheduleMeetingAsync(first, f.Owner.Id, new(start.AddMinutes(30), start.AddMinutes(90)));
        Assert.Equal(other.Profile.Id, (await f.Db.ProjectVerifications.SingleAsync(v => v.Id == first)).ReservedVerificatorUserId);
        var remaining = (await f.Service.GetAvailableMeetingSlotsAsync(second, f.Other.Id, start, start.AddMinutes(150))).Slots;
        Assert.Equal(new[] { start, start.AddHours(1), start.AddMinutes(90) }, remaining.Select(s => s.StartAt));
        await f.Service.ScheduleMeetingAsync(second, f.Other.Id, new(start, start.AddHours(1)));
        Assert.Equal(staff.Profile!.Id, (await f.Db.ProjectVerifications.SingleAsync(v => v.Id == second)).ReservedVerificatorUserId);
    }

    [Fact]
    public async Task ExpiredHoldDoesNotPreventRemovingAvailability()
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        var slot = Fixture.Slot();
        var service = new VerificatorAvailabilityService(f.Db);
        var window = await service.SaveAsync(staff.Id, null, new(slot.StartAt, slot.EndAt));
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        await f.Service.ScheduleMeetingAsync(id, f.Owner.Id, slot);
        (await f.Db.ProjectVerifications.SingleAsync()).ReservedUntil = DateTimeOffset.UtcNow.AddSeconds(-1);
        await f.Db.SaveChangesAsync();
        await service.DeleteAsync(staff.Id, window.Id);
        Assert.Empty((await f.Service.GetAvailableMeetingSlotsAsync(id, f.Owner.Id, slot.StartAt, slot.EndAt)).Slots);
    }

    [Fact]
    public async Task NamedResourcePreventsDoubleBookingEvenWhenGlobalCapacityIsHigher()
    {
        await using var f = await Fixture.CreateAsync();
        // Legacy configuration must not cap dynamic assessor capacity.
        f.Configuration["ProjectVerification:Capacity"] = "1";
        var staff = await ClearCalendarAsync(f);
        var service = new VerificatorAvailabilityService(f.Db);
        var slot = Fixture.Slot();
        await service.SaveAsync(staff.Id, null, new(slot.StartAt, slot.EndAt));
        var first = (await f.CreateVerificationAsync()).Verification.Id;
        var second = (await f.CreateOtherVerificationAsync()).Verification.Id;
        await f.Service.ScheduleMeetingAsync(first, f.Owner.Id, slot);
        Assert.Empty((await f.Service.GetAvailableMeetingSlotsAsync(second, f.Other.Id, slot.StartAt, slot.EndAt)).Slots);
        await Error("MEETING_SLOT_UNAVAILABLE", () => f.Service.ScheduleMeetingAsync(second, f.Other.Id, slot));
        var another = Fixture.Account("Another", AccountRole.Assessor);
        f.Db.Accounts.Add(another);
        f.Db.AssessorSpecializations.Add(new() { Assessor = another.Profile!, SpecializationId = f.Project.SpecializationId!.Value });
        await f.Db.SaveChangesAsync();
        var available = await f.Service.GetAvailableMeetingSlotsAsync(second, f.Other.Id, slot.StartAt, slot.EndAt);
        Assert.Equal(1, Assert.Single(available.Slots).RemainingCapacity);
        await f.Service.ScheduleMeetingAsync(second, f.Other.Id, slot);
        Assert.Equal(2, (await f.Db.ProjectVerifications.Select(v => v.ReservedVerificatorUserId).Distinct().ToListAsync()).Count);
    }

    [Fact]
    public async Task ProjectMemberCannotSupplyBookingAvailability()
    {
        await using var f = await Fixture.CreateAsync(passed: false);
        var staff = await f.Db.UserProfiles.SingleAsync(p => p.Account.Role == AccountRole.Assessor);
        f.Db.ProjectMembers.Add(new() { Id = Guid.NewGuid(), ProjectId = f.Project.Id, UserId = staff.Id, Role = "Member" });
        await f.Db.SaveChangesAsync();
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        var slot = Fixture.Slot();
        Assert.Empty((await f.Service.GetAvailableMeetingSlotsAsync(id, f.Owner.Id, slot.StartAt, slot.EndAt)).Slots);
        await Error("MEETING_SLOT_UNAVAILABLE", () => f.Service.ScheduleMeetingAsync(id, f.Owner.Id, slot));
    }

    [Fact]
    public async Task AssignmentAndReplacementRequireAvailabilityAndProtectConfirmedCalendar()
    {
        await using var f = await Fixture.CreateAsync();
        var staff = await ClearCalendarAsync(f);
        f.Other.Role = AccountRole.Admin;
        await f.Db.SaveChangesAsync();
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        await f.PayAsync(id, f.Owner);
        var assignments = new AssignmentService(f.Db, f.Configuration);
        Assert.Empty(await assignments.GetSuitableVerificatorsAsync(id, f.Other.Id));
        Assert.Equal("VERIFICATOR_UNAVAILABLE", (await Assert.ThrowsAsync<AssignmentException>(() =>
            assignments.CreateAsync(f.Other.Id, new(id, staff.Profile!.Id)))).Code);
        var slot = Fixture.Slot();
        var service = new VerificatorAvailabilityService(f.Db);
        var window = await service.SaveAsync(staff.Id, null, new(slot.StartAt, slot.EndAt));
        var assigned = await assignments.CreateAsync(f.Other.Id, new(id, staff.Profile!.Id));
        await Error("AVAILABILITY_IN_USE", () => service.DeleteAsync(staff.Id, window.Id));
        var next = Fixture.Account("Next", AccountRole.Assessor);
        next.Profile!.VerificatorAvailabilities.Clear();
        f.Db.Accounts.Add(next);
        f.Db.AssessorSpecializations.Add(new() { Assessor = next.Profile, SpecializationId = f.Project.SpecializationId!.Value });
        await f.Db.SaveChangesAsync();
        Assert.Equal("VERIFICATOR_UNAVAILABLE", (await Assert.ThrowsAsync<AssignmentException>(() =>
            assignments.ReplaceVerificatorAsync(assigned.Id, f.Other.Id, new(next.Profile.Id, "Change staff")))).Code);
        await service.SaveAsync(next.Id, null, new(slot.StartAt, slot.EndAt));
        await assignments.ReplaceVerificatorAsync(assigned.Id, f.Other.Id, new(next.Profile.Id, "Change staff"));
        Assert.Equal(next.Profile.Id, (await f.Db.ProjectVerifications.SingleAsync()).ReservedVerificatorUserId);
        await service.DeleteAsync(staff.Id, window.Id);
    }
}
