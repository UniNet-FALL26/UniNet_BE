using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using UniNet.Application.DTOs.Partner;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Domain.Enums;
using UniNet.Infrastructure.Data;
using Xunit;

namespace UniNet.Tests;

public sealed class PartnerJobStartTimeTests
{
    private static async Task<(SqliteConnection connection, UniNetDbContext db, Account partner)> CreateDatabaseAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection)
            .ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
        await db.Database.EnsureCreatedAsync();
        var partner = new Account
        {
            Email = "partner@example.test",
            Role = AccountRole.Partner,
            Profile = new UserProfile
            {
                FullName = "Test Partner",
                Nickname = "test-partner",
                IsVerified = true
            }
        };
        db.Accounts.Add(partner);
        await db.SaveChangesAsync();
        db.UserVerifications.Add(new UserVerification
        {
            UserId = partner.Profile!.Id,
            User = partner.Profile,
            VerificationType = VerificationType.Partner,
            Status = VerificationStatus.Approved
        });
        await db.SaveChangesAsync();
        return (connection, db, partner);
    }

    private static SavePartnerJobRequest Request(PartnerJobStatus status, DateTimeOffset? startAt = null) => new(
        "Backend Developer", JobWorkType.Office, JobEmploymentType.FullTime, "Software Development",
        null, null, "Ho Chi Minh City", "Build backend services", startAt,
        DateTimeOffset.UtcNow.AddDays(10), status);

    [Fact]
    public async Task PublishingWithoutStartTimeStoresCurrentTime()
    {
        var (connection, db, partner) = await CreateDatabaseAsync();
        await using (connection)
        await using (db)
        {
            var beforePublish = DateTimeOffset.UtcNow;
            var created = await new PartnerService(db).CreateJobAsync(partner.Id, Request(PartnerJobStatus.Published), default);
            var afterPublish = DateTimeOffset.UtcNow;

            Assert.NotNull(created.StartAt);
            Assert.InRange(created.StartAt!.Value, beforePublish, afterPublish);
            Assert.Equal(created.StartAt, await db.Jobs.Where(x => x.Id == created.Id).Select(x => x.StartAt).SingleAsync());
        }
    }

    [Fact]
    public async Task SavingDraftWithoutStartTimeKeepsItNull()
    {
        var (connection, db, partner) = await CreateDatabaseAsync();
        await using (connection)
        await using (db)
        {
            var draft = await new PartnerService(db).CreateJobAsync(partner.Id, Request(PartnerJobStatus.Draft), default);

            Assert.Null(draft.StartAt);
            Assert.Null(await db.Jobs.Where(x => x.Id == draft.Id).Select(x => x.StartAt).SingleAsync());
        }
    }

    [Fact]
    public async Task ReopeningClosedJobDoesNotValidatePastStartTime()
    {
        var (connection, db, partner) = await CreateDatabaseAsync();
        await using (connection)
        await using (db)
        {
            var job = new UniNet.Domain.Entities.Job
            {
                PartnerId = partner.Profile!.Id,
                Partner = partner.Profile,
                Title = "Closed job",
                WorkType = (short)JobWorkType.Office,
                EmploymentType = (short)JobEmploymentType.FullTime,
                JobField = "Software Development",
                Location = "Ho Chi Minh City",
                Description = "Build backend services",
                Status = (short)PartnerJobStatus.Closed,
                StartAt = DateTimeOffset.UtcNow.AddDays(-1),
                Deadline = DateTimeOffset.UtcNow.AddDays(10)
            };
            db.Jobs.Add(job);
            await db.SaveChangesAsync();

            var reopened = await new PartnerService(db).UpdateJobStatusAsync(partner.Id, job.Id, PartnerJobStatus.Published, default);

            Assert.Equal(PartnerJobStatus.Published, reopened.Status);
            Assert.Equal(job.StartAt, reopened.StartAt);
        }
    }
    [Fact]
    public async Task PublishingDraftWithoutStartTimeStoresCurrentTime()
    {
        var (connection, db, partner) = await CreateDatabaseAsync();
        await using (connection)
        await using (db)
        {
            var service = new PartnerService(db);
            var draft = await service.CreateJobAsync(partner.Id, Request(PartnerJobStatus.Draft), default);
            var beforePublish = DateTimeOffset.UtcNow;

            var published = await service.UpdateJobAsync(partner.Id, draft.Id, Request(PartnerJobStatus.Published), default);
            var afterPublish = DateTimeOffset.UtcNow;

            Assert.NotNull(published.StartAt);
            Assert.InRange(published.StartAt!.Value, beforePublish, afterPublish);
        }
    }
}

