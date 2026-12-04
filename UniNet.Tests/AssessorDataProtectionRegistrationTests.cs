using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Text.Json;
using UniNet.API.Services;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Infrastructure.Data;
using Xunit;

namespace UniNet.Tests;

public sealed class AssessorDataProtectionRegistrationTests
{
    [Fact]
    public async Task RealConsumersKeepProfileAndQueuedInvitationCompatibleAfterDiRestart()
    {
        using var fixture = new RingFixture();
        using (var legacy = fixture.Provider("UniNet")) legacy.GetRequiredService<IDataProtectionProvider>().CreateProtector("seed").Protect("synthetic");
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        var handler = new BrevoFixtureHandler();
        var freshCutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
        ServiceProvider Make()
        {
            var s = new ServiceCollection(); s.AddLogging();
            s.AddDataProtection().SetApplicationName("UniNet.GitHubIntegration").PersistKeysToFileSystem(new DirectoryInfo(fixture.Keys));
            s.AddDbContext<UniNetDbContext>(o => o.UseSqlite(connection).ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>());
            s.AddSingleton(TimeProvider.System);
            s.AddSingleton<IOptions<AssessorContractOptions>>(Options.Create(new AssessorContractOptions { Enabled = true, FreshDataOnly = true, FreshDataFromUtc = freshCutoff, PublicBaseUrl = "https://example.test", TemplateVersion = "V2-fixture", SignatureStatement = "fixture-consent" }));
            s.AddSingleton<IAssessorContractFiles, ContractFixture>();
            s.AddSingleton<IAssessorOnboardingMailSender>(new AssessorBrevoSender(new HttpClient(handler, false), Options.Create(new AssessorBrevoOptions { ApiKey = "synthetic", From = "sender@example.test" }), NullLogger<AssessorBrevoSender>.Instance));
            s.AddScoped<AssessorOnboardingEmailQueue>(); s.AddScoped<AssessorContractService>();
            s.AddAssessorDataProtection(fixture.Configuration);
            return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        }
        string cipher;
        using (var first = Make())
        using (var scope = first.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UniNetDbContext>(); await db.Database.EnsureCreatedAsync();
            var admin = new Account { Email = "admin@example.test", Role = AccountRole.Admin, Status = AccountStatus.Active }; db.Add(admin); await db.SaveChangesAsync();
            // An older, due, unreadable item must not starve fresh work or consume a retry.
            var excluded = new AssessorOnboarding { EmailNormalized = "excluded@example.test", CreatedByAccountId = admin.Id,
                CreatedAt = freshCutoff.AddDays(-1), ProfileTokenHash = "excluded", Status = AssessorOnboardingStatus.ProfileSubmitted,
                SensitiveProfileCiphertext = "unreadable-legacy" };
            db.Add(excluded);
            db.Add(new AssessorOnboardingEmail { OnboardingId = excluded.Id, Kind = "Contract", DeduplicationKey = "excluded",
                CreatedAt = freshCutoff.AddDays(-1), NextAttemptAt = freshCutoff.AddDays(-1), ExpiresAt = DateTimeOffset.UtcNow.AddDays(1), PayloadCiphertext = "unreadable-legacy" });
            await db.SaveChangesAsync();
            var onboarding = scope.ServiceProvider.GetRequiredService<AssessorOnboardingService>();
            var invitation = await onboarding.Invite(admin.Id, new("assessor@example.test"), default);
            Assert.Equal(2, await db.AssessorOnboardingEmails.CountAsync());
            await scope.ServiceProvider.GetRequiredService<AssessorContractTasks>().SendNext(default);
            Assert.Equal(1, handler.Sends);
            var token = invitation.ProfileLink.Split("#token=")[1];
            await onboarding.Submit(new(token, "Synthetic Assessor", "000000000000", "Test Bank", "123456", "Synthetic Assessor"), default);
            var fresh = await db.AssessorOnboardings.SingleAsync(x => x.EmailNormalized == "assessor@example.test");
            cipher = fresh.SensitiveProfileCiphertext!;
            // Persist another queued contract notification to be processed by a new DI instance.
            scope.ServiceProvider.GetRequiredService<AssessorContractService>().QueueContractLink(fresh);
            await db.SaveChangesAsync();
        }
        using (var restarted = Make())
        using (var scope = restarted.CreateScope())
        {
            var text = restarted.GetRequiredService<AssessorDataProtectionProvider>().CreateProtector("UniNet.AssessorOnboarding.Profile.v1").Unprotect(cipher);
            Assert.Equal("000000000000", JsonSerializer.Deserialize<ContractProfile>(text)!.CitizenId);
            await scope.ServiceProvider.GetRequiredService<AssessorContractTasks>().SendNext(default);
            Assert.Equal(2, handler.Sends);
            var db = scope.ServiceProvider.GetRequiredService<UniNetDbContext>();
            Assert.All(await db.AssessorOnboardingEmails.Where(x => x.CreatedAt >= freshCutoff).ToListAsync(), e => Assert.NotNull(e.SentAt));
            var excluded = await db.AssessorOnboardingEmails.SingleAsync(x => x.DeduplicationKey == "excluded");
            Assert.Null(excluded.SentAt); Assert.Null(excluded.CancelledAt); Assert.Equal(0, excluded.Attempts);
        }
    }

    private sealed class BrevoFixtureHandler : HttpMessageHandler
    {
        public int Sends { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.brevo.com/v3/smtp/email", request.RequestUri!.ToString());
            Assert.Equal("synthetic", request.Headers.GetValues("api-key").Single());
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Contains("#token=", payload.RootElement.GetProperty("textContent").GetString());
            Sends++; return new(HttpStatusCode.Created);
        }
    }

    [Fact]
    public async Task FreshOnlyDoesNotDecryptLeaseRetryCancelOrApproveLegacyRows()
    {
        using var ring = new RingFixture();
        using (var old = ring.Provider("UniNet")) old.GetRequiredService<IDataProtectionProvider>().CreateProtector("seed").Protect("fixture");
        using var provider = ring.Register();
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new UniNetDbContext(new DbContextOptionsBuilder<UniNetDbContext>().UseSqlite(connection).ReplaceService<IModelCustomizer, UtcSqliteModelCustomizer>().Options);
        await db.Database.EnsureCreatedAsync();
        var now = DateTimeOffset.UtcNow; var cutoff = now.AddDays(-1);
        var options = Options.Create(new AssessorContractOptions { Enabled = true, FreshDataOnly = true, FreshDataFromUtc = cutoff, PublicBaseUrl = "https://example.test" });
        var admin = new Account { Email = "admin@example.test", Role = AccountRole.Admin, Status = AccountStatus.Active }; db.Add(admin); await db.SaveChangesAsync();
        var profile = new AssessorOnboarding { EmailNormalized = "old-profile@example.test", CreatedByAccountId = admin.Id, CreatedAt = cutoff.AddSeconds(-1), SubmittedAt = cutoff.AddDays(-1), ProfileTokenHash = "profile", Status = AssessorOnboardingStatus.ProfileSubmitted, SensitiveProfileCiphertext = "unreadable-old-profile" };
        var approval = new AssessorOnboarding { EmailNormalized = "old-approval@example.test", CreatedByAccountId = admin.Id, CreatedAt = cutoff.AddDays(-1), ProfileTokenHash = "approval", Status = AssessorOnboardingStatus.AwaitingApproval, AutoApprove = true, AutoApproveAt = cutoff, SignedAt = cutoff, EmailConfirmedAt = cutoff, ContractSha256 = "fixture", FullName = "Old", SignedName = "Old" };
        db.AddRange(profile, approval);
        var oldEmail = new AssessorOnboardingEmail { OnboardingId = profile.Id, Kind = "Contract", DeduplicationKey = "old", CreatedAt = cutoff.AddDays(-1), ExpiresAt = now.AddDays(1), NextAttemptAt = cutoff, PayloadCiphertext = "unreadable-old-email" };
        var newEmailForOldProfile = new AssessorOnboardingEmail { OnboardingId = profile.Id, Kind = "Contract", DeduplicationKey = "new-for-old", CreatedAt = now, ExpiresAt = now.AddDays(1), NextAttemptAt = cutoff, PayloadCiphertext = "unreadable-new-email-for-old-profile" };
        db.AddRange(oldEmail, newEmailForOldProfile); await db.SaveChangesAsync();
        var secrets = provider.GetRequiredService<AssessorContractSecrets>(); var queue = new AssessorOnboardingEmailQueue(db, secrets, TimeProvider.System);
        var handler = new BrevoFixtureHandler(); var mail = new AssessorBrevoSender(new HttpClient(handler), Options.Create(new AssessorBrevoOptions()), NullLogger<AssessorBrevoSender>.Instance);
        var contracts = new AssessorContractService(db, new ContractFixture(), options, TimeProvider.System, queue);
        var tasks = new AssessorContractTasks(db, provider.GetRequiredService<AssessorDataProtectionProvider>(), secrets, new ContractFixture(), mail, contracts, options, TimeProvider.System);
        await tasks.GenerateNext(default); await tasks.SendNext(default);
        await new AssessorActivationService(db, queue, options, TimeProvider.System).ApproveNext(default);
        db.ChangeTracker.Clear();
        Assert.Equal(0, handler.Sends); Assert.Single(await db.Accounts.ToListAsync());
        Assert.Equal(AssessorOnboardingStatus.AwaitingApproval, (await db.AssessorOnboardings.SingleAsync(x => x.Id == approval.Id)).Status);
        var oldProfile = await db.AssessorOnboardings.SingleAsync(x => x.Id == profile.Id);
        Assert.Equal(0, oldProfile.GenerationAttempts); Assert.Null(oldProfile.GenerationErrorCode); Assert.Equal(profile.Revision, oldProfile.Revision);
        Assert.All(await db.AssessorOnboardingEmails.ToListAsync(), email => {
            Assert.Null(email.LeaseId); Assert.Null(email.LeaseUntil); Assert.Null(email.CancelledAt); Assert.Null(email.SentAt);
            Assert.Equal(0, email.Attempts); Assert.NotNull(email.PayloadCiphertext);
        });
    }

    [Fact]
    public void FreshOnlyRequiresExplicitUtcCutoff()
    {
        Assert.Null(new AssessorContractOptions().ProcessingCutoff());
        Assert.Throws<InvalidOperationException>(() => new AssessorContractOptions { FreshDataOnly = true }.ProcessingCutoff());
        Assert.Throws<InvalidOperationException>(() => new AssessorContractOptions { FreshDataOnly = true, FreshDataFromUtc = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)) }.ProcessingCutoff());
        var cutoff = DateTimeOffset.UtcNow;
        Assert.Equal(cutoff, new AssessorContractOptions { FreshDataOnly = true, FreshDataFromUtc = cutoff }.ProcessingCutoff());
    }
    private sealed class ContractFixture : IAssessorContractFiles
    {
        public Task<StoredAssessorContract> Generate(AssessorOnboarding row, ContractProfile profile, CancellationToken ct) => Task.FromResult(new StoredAssessorContract("synthetic.pdf", "fixture-hash", "fixture-text", [1, 2, 3]));
        public Task<byte[]> Read(string key, string sha256, CancellationToken ct) => throw new NotSupportedException();
        public Task<byte[]> Export(AssessorOnboarding row, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public void EnabledWithoutBase64PreservesBothDiscriminatorsAcrossRestart()
    {
        using var fixture = new RingFixture();
        string profile, email, github;
        using (var legacy = fixture.Provider("UniNet"))
        using (var git = fixture.Provider("UniNet.GitHubIntegration"))
        {
            profile = legacy.GetRequiredService<IDataProtectionProvider>().CreateProtector("UniNet.AssessorOnboarding.Profile.v1").Protect("synthetic-profile");
            email = new AssessorContractSecrets(legacy.GetRequiredService<IDataProtectionProvider>()).Protect("synthetic-email-token");
            github = new GitHubTokenProtector(git.GetRequiredService<IDataProtectionProvider>()).Protect("synthetic-github");
        }
        for (var restart = 0; restart < 2; restart++)
        {
            using var services = fixture.Register();
            Assert.Equal("UniNet.GitHubIntegration", services.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator);
            Assert.Equal("synthetic-github", new GitHubTokenProtector(services.GetRequiredService<IDataProtectionProvider>()).Unprotect(github));
            var assessor = services.GetRequiredService<AssessorDataProtectionProvider>();
            Assert.Equal("synthetic-profile", assessor.CreateProtector("UniNet.AssessorOnboarding.Profile.v1").Unprotect(profile));
            Assert.Equal("synthetic-email-token", services.GetRequiredService<AssessorContractSecrets>().Unprotect(email));
            Assert.Throws<CryptographicException>(() => assessor.CreateProtector("wrong-purpose").Unprotect(profile));
            Assert.Throws<CryptographicException>(() => services.GetRequiredService<IDataProtectionProvider>().CreateProtector("UniNet.AssessorOnboarding.Profile.v1").Unprotect(profile));
            Assert.Throws<CryptographicException>(() => assessor.CreateProtector("UniNet.GitHubOAuth.Token.v1").Unprotect(github));
            email = services.GetRequiredService<AssessorContractSecrets>().Protect("synthetic-email-token");
        }
    }

    [Fact]
    public void EmptyRingFailsClosedWithoutGeneratingReplacement()
    {
        using var fixture = new RingFixture();
        Assert.Throws<InvalidOperationException>(() => fixture.Register());
        Assert.Empty(Directory.GetFiles(fixture.Keys, "*.xml"));
    }

    [Fact]
    public void DisabledNeedsNoAssessorCertificateAndDoesNotOverrideGitHub()
    {
        var services = new ServiceCollection(); services.AddLogging();
        services.AddDataProtection().SetApplicationName("UniNet.GitHubIntegration");
        services.AddAssessorDataProtection(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        Assert.Equal("UniNet.GitHubIntegration", provider.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator);
    }

    [Fact]
    public void MissingCertificateFailsWithSanitizedError()
    {
        using var fixture = new RingFixture();
        using (var legacy = fixture.Provider("UniNet")) legacy.GetRequiredService<IDataProtectionProvider>().CreateProtector("fixture").Protect("fixture");
        fixture.Configuration["GitHub:KeyRingCertificatePath"] = Path.Combine(fixture.Keys, "missing-secret-file.pfx");
        var error = Assert.Throws<InvalidOperationException>(() => fixture.Register());
        Assert.DoesNotContain("missing-secret-file", error.Message);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void HistoricalPayloadWithMissingKeyIsRejectedWithoutFallback()
    {
        using var oldRing = new RingFixture();
        using var otherRing = new RingFixture();
        string old;
        using (var legacy = oldRing.Provider("UniNet"))
            old = new AssessorContractSecrets(legacy.GetRequiredService<IDataProtectionProvider>()).Protect("synthetic-old-email");
        using (var other = otherRing.Provider("UniNet"))
            other.GetRequiredService<IDataProtectionProvider>().CreateProtector("seed").Protect("synthetic");
        using var registered = otherRing.Register();
        Assert.Throws<CryptographicException>(() => registered.GetRequiredService<AssessorContractSecrets>().Unprotect(old));
    }

    internal sealed class RingFixture : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "uninet-assessor-dp-" + Guid.NewGuid().ToString("N"));
        public string Keys { get; }
        private readonly X509Certificate2 certificate;
        public IConfiguration Configuration { get; }
        public RingFixture()
        {
            Keys = Path.Combine(root, "keys"); Directory.CreateDirectory(Keys);
            using var rsa = RSA.Create(2048);
            certificate = new CertificateRequest("CN=synthetic-only", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(2));
            var path = Path.Combine(root, "fixture.pfx"); File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, "fixture-only"));
            Configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
                ["AssessorOnboarding:Enabled"] = "true", ["GitHub:KeyRingPath"] = Keys,
                ["GitHub:KeyRingCertificatePath"] = path, ["GitHub:KeyRingCertificatePassword"] = "fixture-only"
            }).Build();
        }
        public ServiceProvider Provider(string name)
        {
            var services = new ServiceCollection(); services.AddLogging();
            services.AddDataProtection().SetApplicationName(name).PersistKeysToFileSystem(new DirectoryInfo(Keys)).ProtectKeysWithCertificate(certificate);
            return services.BuildServiceProvider();
        }
        public ServiceProvider Register()
        {
            var services = new ServiceCollection(); services.AddLogging();
            services.AddDataProtection().SetApplicationName("UniNet.GitHubIntegration").PersistKeysToFileSystem(new DirectoryInfo(Keys)).ProtectKeysWithCertificate(certificate);
            services.AddAssessorDataProtection(Configuration);
            return services.BuildServiceProvider();
        }
        public void Dispose() { certificate.Dispose(); Directory.Delete(root, true); }
    }
}
