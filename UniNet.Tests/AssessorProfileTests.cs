using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using UniNet.Application;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Entities;
using UniNet.Infrastructure.Data;
using Xunit;

namespace UniNet.Tests;

public sealed class AssessorProfileTests
{
    private static AssessorProfileRequest Request() => new("Expert", "expert", null, null, "Biography", "expert@example.test", "0968110347", "HCMC",
        new("Engineer", "Company", 7, ["Backend", "Cloud"], "Master", "University", "https://www.linkedin.com/in/expert", "https://github.com/expert", "https://expert.test"));

    private static void AddExpertiseCatalog(UniNetDbContext db) => db.Specializations.AddRange(
        new Specialization { Code = "BACKEND", Name = "Backend" },
        new Specialization { Code = "CLOUD", Name = "Cloud" });

    [Fact]
    public async Task ActiveStudentCanReadFullAssessorProfileAndSpecializationsButNotOtherRoles()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
        await db.Database.EnsureCreatedAsync();
        var assessor = new Account { Email = "private-login@example.test", Role = AccountRole.Assessor, Profile = new() { FullName = "Expert", Nickname = "expert", IsVerified = true } };
        var student = new Account { Email = "student@example.test", Role = AccountRole.Student, Profile = new() { FullName = "Student", Nickname = "student" } };
        db.AddRange(assessor, student); AddExpertiseCatalog(db);
        db.AssessorSpecializations.Add(new() { Assessor = assessor.Profile!, Specialization = new() { Code = "IT", Name = "Software Engineering" } });
        await db.SaveChangesAsync();
        var service = new ProfileService(db);
        await service.Assessor(assessor.Id, Request(), default);
        var profile = await service.GetAssessorProfileAsync(assessor.Profile!.Id, student.Id, default);
        Assert.Equal(assessor.Profile.Id, profile.Id);
        Assert.Equal(Request().ContactEmail, profile.ContactEmail);
        Assert.Equivalent(Request().AssessorJson, profile.AssessorJson);
        Assert.Equal(new[] { "BACKEND", "CLOUD" }, profile.Specializations.Select(s => s.Code));
        Assert.True(profile.IsVerified);
        Assert.DoesNotContain("private-login@example.test", System.Text.Json.JsonSerializer.Serialize(profile));
        Assert.Equal(404, (await Assert.ThrowsAsync<AuthException>(() => service.GetAssessorProfileAsync(student.Profile!.Id, student.Id, default))).Status);
        assessor.Status = AccountStatus.Suspended; await db.SaveChangesAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<AuthException>(() => service.GetAssessorProfileAsync(assessor.Profile.Id, student.Id, default))).Status);
    }

    [Fact]
    public async Task AllFieldsRoundTripAndClearingPreservesCommonIdentityAndOtherUsers()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
        await db.Database.EnsureCreatedAsync();
        var owner = new Account { Email = "expert@example.test", Role = AccountRole.Assessor, Profile = new() { FullName = "Before", Nickname = "before", IsVerified = true } };
        var other = new Account { Email = "other@example.test", Role = AccountRole.Assessor, Profile = new() { FullName = "Other", Nickname = "other" } };
        db.AddRange(owner, other); AddExpertiseCatalog(db); await db.SaveChangesAsync();
        var service = new ProfileService(db);
        var saved = await service.Assessor(owner.Id, Request(), default);
        Assert.Equal("Engineer", saved.Profile!.AssessorJson!.JobTitle);
        db.ChangeTracker.Clear();
        var reloaded = AuthMapping.ToResponse(await db.Accounts.Include(a => a.Profile).SingleAsync(a => a.Id == owner.Id));
        Assert.Equivalent(Request().AssessorJson, reloaded.Profile!.AssessorJson);
        Assert.Equal(new[] { "Backend", "Cloud" }, reloaded.Profile.AssessorJson!.Expertise);
        Assert.Equal("expert@example.test", reloaded.Profile.ContactEmail);
        Assert.True(reloaded.Profile.IsVerified);
        Assert.Null((await db.Accounts.Include(a => a.Profile).SingleAsync(a => a.Id == other.Id)).Profile!.AssessorJson);
        var cleared = await service.ClearAssessor(owner.Id, default);
        Assert.Null(cleared.Profile!.AssessorJson);
        Assert.Equal("Expert", cleared.Profile.FullName); Assert.Equal("Biography", cleared.Profile.Bio);
        db.ChangeTracker.Clear(); Assert.Null((await db.UserProfiles.SingleAsync(p => p.AccountId == owner.Id)).AssessorJson);
    }

    [Fact]
    public async Task ExpertiseUpdatesOwnAssignmentSpecializationsAndRejectsInvalidSelections()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
        await db.Database.EnsureCreatedAsync();
        var account = new Account { Email = "expertise@example.test", Role = AccountRole.Assessor, Profile = new() { FullName = "Original", Nickname = "original" } };
        var backend = new Specialization { Code = "BACKEND", Name = "Backend" };
        var cloud = new Specialization { Code = "CLOUD", Name = "Cloud" };
        var inactive = new Specialization { Code = "INACTIVE", Name = "Inactive", IsActive = false };
        db.AddRange(account, backend, cloud, inactive);
        db.AssessorSpecializations.Add(new() { Assessor = account.Profile!, Specialization = backend });
        await db.SaveChangesAsync();
        var service = new ProfileService(db);
        var request = Request();
        AssessorProfileRequest WithExpertise(string[]? values) =>
            request with { AssessorJson = request.AssessorJson! with { Expertise = values } };

        var saved = await service.Assessor(account.Id, WithExpertise([cloud.Id.ToString(), " backend ", cloud.Id.ToString()]), default);
        Assert.Equal(new[] { "Cloud", "Backend" }, saved.Profile!.AssessorJson!.Expertise);
        Assert.Equal(new[] { backend.Id, cloud.Id }.OrderBy(id => id), (await db.AssessorSpecializations.Select(s => s.SpecializationId).ToListAsync()).OrderBy(id => id));

        foreach (var invalid in new string[][] { ["Not in catalog"], [Guid.NewGuid().ToString()], [inactive.Id.ToString()], ["Inactive"], [""], [Guid.Empty.ToString()], [null!], Enumerable.Repeat("Backend", 31).ToArray() })
        {
            var error = await Assert.ThrowsAsync<AuthException>(() => service.Assessor(account.Id,
                WithExpertise(invalid) with { FullName = "Should not save" }, default));
            Assert.Equal("INVALID_EXPERTISE", error.Code);
            Assert.Equal(400, error.Status);
        }
        db.ChangeTracker.Clear();
        var profile = await db.UserProfiles.SingleAsync();
        Assert.Equal(request.FullName, profile.FullName);
        Assert.Equal(new[] { "Cloud", "Backend" }, profile.AssessorJson!.Expertise);
        var preserved = await service.Assessor(account.Id, WithExpertise(null), default);
        Assert.Equal(new[] { "Cloud", "Backend" }, preserved.Profile!.AssessorJson!.Expertise);
        Assert.Equal(2, await db.AssessorSpecializations.CountAsync());
        var cleared = await service.Assessor(account.Id, WithExpertise([]), default);
        Assert.Empty(cleared.Profile!.AssessorJson!.Expertise!);
        Assert.Empty(await db.AssessorSpecializations.ToListAsync());
    }

    [Theory]
    [InlineData(AccountRole.Student)] [InlineData(AccountRole.Partner)] [InlineData(AccountRole.Verifier)]
    [InlineData(AccountRole.Moderator)] [InlineData(AccountRole.Accountant)] [InlineData(AccountRole.Admin)]
    public async Task OtherRolesCannotWriteOrClearAssessorData(AccountRole role)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
        await db.Database.EnsureCreatedAsync();
        var account = new Account { Email = "role@example.test", Role = role, Profile = new() { FullName = "User", Nickname = "user" } };
        db.Add(account); await db.SaveChangesAsync(); var service = new ProfileService(db);
        Assert.Equal(403, (await Assert.ThrowsAsync<AuthException>(() => service.Assessor(account.Id, Request(), default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<AuthException>(() => service.ClearAssessor(account.Id, default))).Status);
    }

    [Theory]
    [InlineData(-1, "https://github.com/expert")]
    [InlineData(81, "https://github.com/expert")]
    [InlineData(5, "javascript:alert(1)")]
    public async Task InvalidProfessionalDataDoesNotPartiallySave(int years, string url)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
        await db.Database.EnsureCreatedAsync();
        var account = new Account { Email = "expert@example.test", Role = AccountRole.Assessor, Profile = new() { FullName = "Original", Nickname = "original" } };
        db.Add(account); AddExpertiseCatalog(db); await db.SaveChangesAsync(); var request = Request();
        await Assert.ThrowsAsync<AuthException>(() => new ProfileService(db).Assessor(account.Id, request with { AssessorJson = request.AssessorJson! with { YearsOfExperience = years, GitHubUrl = url } }, default));
        db.ChangeTracker.Clear(); var profile = await db.UserProfiles.SingleAsync();
        Assert.Equal("Original", profile.FullName); Assert.Null(profile.AssessorJson);
    }
}
