using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using UniNet.Application;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using Xunit;

namespace UniNet.Tests;

public sealed partial class ProjectVerificationTests
{
    [Fact]
    public async Task CatalogAndMatchingUseSharedIdsAndExcludeInactiveUnrelatedAndRevokedAssessors()
    {
        await using var f = await Fixture.CreateAsync();
        f.Other.Role = AccountRole.Admin;
        var people = Enumerable.Range(0, 5).Select(i => Fixture.Account($"Assessor{i}", AccountRole.Assessor)).ToArray();
        people[2].Status = AccountStatus.Suspended;
        f.Db.Accounts.AddRange(people);
        await f.Db.SaveChangesAsync();
        var service = new SpecializationService(f.Db);
        var catalog = await service.ListAsync();
        var software = catalog.Single(s => s.Code == "SOFTWARE_ENGINEERING");
        var ai = catalog.Single(s => s.Code == "ARTIFICIAL_INTELLIGENCE");
        await service.SetProjectAsync(f.Other.Id, f.Project.Id, new(software.Id), default);
        foreach (var person in people.Where((_, i) => i != 1))
            await service.SetAssessorAsync(f.Other.Id, person.Profile!.Id, new([software.Id, software.Id]), default);
        await service.SetAssessorAsync(f.Other.Id, people[1].Profile!.Id, new([ai.Id]), default);
        await AssertProjectError("SPECIALIZATION_IN_USE",
            () => service.SaveAsync(f.Other.Id, ai.Id, new(ai.Code, ai.Name, false), default));
        f.Db.Set<NotificationPermissionOverride>().Add(new()
        {
            AccountId = people[3].Id, Permission = NotificationPermissionPolicy.EvidenceReview, IsGranted = false
        });
        f.Db.ProjectMembers.Add(new()
        {
            ProjectId = f.Project.Id, UserId = people[4].Profile!.Id,
            Role = "Developer", Status = Domain.Enums.ProjectMemberStatus.Active
        });
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        var matches = await service.MatchAsync(f.Other.Id, f.Project.Id);
        var match = Assert.Single(matches.Assessors);
        Assert.Equal(people[0].Profile!.Id, match.UserId);
        Assert.Equal(people[0].Id, match.AccountId);
        Assert.Equal(software.Id, match.Specialization.Id);
        Assert.Equal(1, matches.TotalItems);
        Assert.Empty((await service.MatchAsync(f.Other.Id, f.Project.Id, page: 2)).Assessors);
        Assert.Equal(software.Id, Assert.Single(await service.GetAssessorAsync(f.Other.Id, match.UserId, default)).Id);
        await service.SetAssessorAsync(f.Other.Id, match.UserId, new([]), default);
        Assert.Empty((await service.MatchAsync(f.Other.Id, f.Project.Id)).Assessors);
    }

    [Fact]
    public async Task CatalogValidationAndAdminPermissionsAreEnforced()
    {
        await using var f = await Fixture.CreateAsync();
        var service = new SpecializationService(f.Db);
        await AssertProjectError("FORBIDDEN", () => service.MatchAsync(f.Owner.Id, f.Project.Id));
        await AssertProjectError("FORBIDDEN", () => service.SetAssessorAsync(f.Owner.Id, f.Other.Profile!.Id, new([]), default));
        f.Other.Role = AccountRole.Admin;
        // This scenario explicitly tests a project without a specialization; the shared fixture seeds one.
        f.Project.SpecializationId = null;
        f.Project.Specialization = null;
        await f.Db.SaveChangesAsync();
        await AssertProjectError("SPECIALIZATION_REQUIRED", () => service.MatchAsync(f.Other.Id, f.Project.Id));
        await AssertProjectError("INVALID_PAGINATION", () => service.MatchAsync(f.Other.Id, f.Project.Id, 0));
        await AssertProjectError("PROJECT_NOT_FOUND", () => service.MatchAsync(f.Other.Id, Guid.NewGuid()));
        await AssertProjectError("ASSESSOR_NOT_FOUND", () => service.SetAssessorAsync(f.Other.Id, f.Owner.Profile!.Id, new([]), default));
        await AssertProjectError("INVALID_SPECIALIZATION", () => service.SetProjectAsync(f.Other.Id, f.Project.Id, new(Guid.NewGuid()), default));
        await AssertProjectError("SPECIALIZATION_REQUIRED", () => SpecializationService.ValidateProjectAsync(f.Db, null, default, required: true));
        await AssertProjectError("INVALID_SPECIALIZATION", () => service.SaveAsync(f.Other.Id, null, new("bad-code!", "Bad"), default));
        var created = await service.SaveAsync(f.Other.Id, null, new(" data_science ", "Khoa học dữ liệu"), default);
        Assert.Equal("DATA_SCIENCE", created.Code);
        await AssertProjectError("SPECIALIZATION_CODE_EXISTS", () => service.SaveAsync(f.Other.Id, null, new("data_science", "Duplicate"), default));
        await service.SetProjectAsync(f.Other.Id, f.Project.Id, new(created.Id), default);
        await service.SaveAsync(f.Other.Id, created.Id, new(created.Code, created.Name, false), default);
        Assert.DoesNotContain(await service.ListAsync(), s => s.Id == created.Id);
        Assert.Contains(await service.AdminListAsync(f.Other.Id, default), s => s.Id == created.Id);
        await AssertProjectError("INVALID_SPECIALIZATION", () => SpecializationService.ValidateProjectAsync(f.Db, created.Id, default));
        await AssertProjectError("SPECIALIZATION_INACTIVE", () => service.MatchAsync(f.Other.Id, f.Project.Id));
        f.Other.Status = AccountStatus.Suspended;
        await f.Db.SaveChangesAsync();
        await AssertProjectError("FORBIDDEN", () => service.AdminListAsync(f.Other.Id, default));
    }

    [Fact]
    public async Task ProjectSpecializationRoundTripsInAllProjectViewsWithoutChangingField()
    {
        await using var f = await Fixture.CreateAsync();
        f.Other.Role = AccountRole.Admin;
        await f.Db.SaveChangesAsync();
        var service = new SpecializationService(f.Db);
        var specialization = (await service.ListAsync()).First();
        await service.SetProjectAsync(f.Other.Id, f.Project.Id, new(specialization.Id), default);
        f.Db.ChangeTracker.Clear();
        var project = await f.Db.Projects.Include(p => p.Creator).SingleAsync(p => p.Id == f.Project.Id);
        Assert.Equal(specialization.Id, ProjectMapping.ToDetailResponse(project, null).Specialization!.Id);
        Assert.Equal(specialization.Id, ProjectMapping.ToListItemResponse(project).Specialization!.Id);
        Assert.Equal(specialization.Id, ProjectMapping.ToDiscoveryResponse(project).Specialization!.Id);
        Assert.Equal(f.Project.ProjectField, ProjectMapping.ToDetailResponse(project, null).ProjectField);
        var id = (await f.CreateVerificationAsync()).Verification.Id;
        Assert.Equal(specialization.Id, (await f.Service.GetDetailAsync(id, f.Owner.Id)).Project.Specialization!.Id);
        var anotherId = (await service.ListAsync()).Last().Id;
        await AssertProjectError("PROJECT_VERIFICATION_IN_PROGRESS", () => service.SetProjectAsync(f.Other.Id, f.Project.Id,
            new(anotherId), default));
    }

    [Fact]
    public async Task ProjectHubStoresSpecializationOnCreation()
    {
        await using var f = await Fixture.CreateAsync();
        var specialization = (await new SpecializationService(f.Db).ListAsync()).First();
        var hub = new ProjectHubService(f.Db);
        var project = await hub.CreateAsync(f.Owner.Id, new()
        {
            Title = "Project with specialization", Description = "Project description",
            SpecializationId = specialization.Id
        }, default);
        Assert.Equal(specialization.Id, project.Specialization!.Id);
        Assert.Equal(specialization.Id, await f.Db.Projects.Where(p => p.Id == project.Id)
            .Select(p => p.SpecializationId).SingleAsync());
    }

    [Fact]
    public async Task NewInternalProjectRequiresValidSpecializationBeforeWriting()
    {
        await using var f = await Fixture.CreateAsync();
        var service = new ProjectService(f.Db, new ConfigurationBuilder().Build());
        var request = new CreateProjectRequest("New project", "IT", "Description", 3, 2,
            DateTimeOffset.UtcNow.AddDays(1), Domain.Enums.ProjectVisibility.Public);
        await AssertProjectError("SPECIALIZATION_REQUIRED", () => service.CreateProjectAsync(f.Owner.Id, request, default));
        await AssertProjectError("INVALID_SPECIALIZATION", () => service.CreateProjectAsync(f.Owner.Id,
            request with { SpecializationId = Guid.NewGuid() }, default));
    }

    [Fact]
    public async Task AnAssignmentBlocksDeactivationAfterTheAssessorSpecializationIsRemoved()
    {
        await using var f = await Fixture.CreateAsync();
        var data = await PrepareFinalReportAsync(f);
        var service = new SpecializationService(f.Db);
        var specialization = await f.Db.Specializations.SingleAsync(s => s.Id == f.Project.SpecializationId);

        await service.SetAssessorAsync(f.Other.Id, data.Staff.Id, new([]), default);

        await AssertProjectError("SPECIALIZATION_IN_USE", () => service.SaveAsync(f.Other.Id,
            specialization.Id, new(specialization.Code, specialization.Name, false), default));
        Assert.True((await f.Db.Specializations.SingleAsync(s => s.Id == specialization.Id)).IsActive);
    }

    [Fact]
    public async Task AssessorCanSelfSelectForMatchingButCannotRemoveSpecializationWithPendingReservation()
    {
        await using var f = await Fixture.CreateAsync();
        f.Other.Role = AccountRole.Admin;
        var assessor = Fixture.Account("SelfSelect", AccountRole.Assessor);
        f.Db.Accounts.Add(assessor);
        await f.Db.SaveChangesAsync();

        var specializationId = f.Project.SpecializationId!.Value;
        var service = new ProfileService(f.Db);
        var admin = new SpecializationService(f.Db);
        AssessorProfileRequest Request(string[] selections) => new("SelfSelect", "SelfSelect", null, null, null, null, null, null,
            new(null, null, 0, selections, null, null, null, null, null));
        Assert.DoesNotContain((await admin.MatchAsync(f.Other.Id, f.Project.Id)).Assessors, a => a.UserId == assessor.Profile!.Id);
        await service.Assessor(assessor.Id, Request([specializationId.ToString()]), default);
        Assert.Contains((await admin.MatchAsync(f.Other.Id, f.Project.Id)).Assessors, a => a.UserId == assessor.Profile!.Id);

        var booking = await f.CreateVerificationAsync();
        var verification = await f.Db.ProjectVerifications.SingleAsync(v => v.Id == booking.Verification.Id);
        verification.ReservedVerificatorUserId = assessor.Profile!.Id;
        verification.BookingStatus = Domain.Enums.VerificationBookingStatus.Held;
        verification.ReservationId = Guid.NewGuid();
        verification.ScheduledStartAt = Fixture.Slot().StartAt;
        verification.ScheduledEndAt = Fixture.Slot().EndAt;
        verification.ReservedUntil = DateTimeOffset.UtcNow.AddMinutes(30);
        await f.Db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<AuthException>(() => service.Assessor(assessor.Id, Request([]), default));
        Assert.Equal("SPECIALIZATION_IN_USE", error.Code);
        Assert.Equal(409, error.Status);
        Assert.Equal(specializationId, Assert.Single(await admin.GetAssessorAsync(f.Other.Id, assessor.Profile.Id, default)).Id);

        verification.ReservedUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
        await f.Db.SaveChangesAsync();
        await service.Assessor(assessor.Id, Request([]), default);
        Assert.DoesNotContain((await admin.MatchAsync(f.Other.Id, f.Project.Id)).Assessors, a => a.UserId == assessor.Profile.Id);
    }

    private static async Task AssertProjectError(string code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<ProjectException>(action)).Code);
}
