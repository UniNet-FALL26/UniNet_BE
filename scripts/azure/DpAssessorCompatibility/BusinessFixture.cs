// Local Docker acceptance only. Fixed synthetic target; never accepts a connection argument or ENV.
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using UniNet.API.Services;
using UniNet.Application.Services;
using UniNet.Domain;
using UniNet.Infrastructure.Data;

internal static class BusinessFixture
{
    internal const string CutoffText = "2026-01-01T00:00:00Z"; // Synthetic only, fixed across containers.
    private const string Connection = "Host=uninet-assessor-dp-fixture-db;Database=synthetic_business;Username=fixture;Password=synthetic-fixture-only;Timeout=10;Command Timeout=20";
    public static async Task Run(string mode)
    {
        if (!OperatingSystem.IsLinux() || Environment.UserName == "root" || !Directory.Exists("/fixture"))
            throw new InvalidOperationException("Non-root isolated Linux fixture required.");
        if (mode == "health")
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var response = await client.GetAsync("http://127.0.0.1:10000/health");
            Need(response.StatusCode == HttpStatusCode.OK);
            Console.WriteLine("SYNTHETIC_API_HEALTH_200"); return;
        }
        var cutoff = DateTimeOffset.Parse(CutoffText);
        if (mode == "flow-seed")
        {
            await using var master = new NpgsqlConnection(Connection.Replace("Database=synthetic_business", "Database=synthetic"));
            await master.OpenAsync();
            // Deliberately fail rather than replay if the owned acceptance database already exists.
            await using var create = new NpgsqlCommand("CREATE DATABASE synthetic_business OWNER fixture", master);
            await create.ExecuteNonQueryAsync();
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["AssessorOnboarding:Enabled"] = "true", ["GitHub:KeyRingPath"] = "/fixture/keys",
            ["GitHub:KeyRingCertificatePath"] = "/fixture/synthetic.pfx", ["GitHub:KeyRingCertificatePassword"] = "synthetic-fixture-only"
        }).Build();
        using var cert = new System.Security.Cryptography.X509Certificates.X509Certificate2("/fixture/synthetic.pfx", "synthetic-fixture-only");
        var handler = new FakeBrevo();
        var services = new ServiceCollection(); services.AddLogging();
        services.AddDataProtection().SetApplicationName("UniNet.GitHubIntegration").PersistKeysToFileSystem(new DirectoryInfo("/fixture/keys")).ProtectKeysWithCertificate(cert);
        services.AddDbContext<UniNetDbContext>(o => o.UseNpgsql(Connection));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IOptions<AssessorContractOptions>>(Options.Create(new AssessorContractOptions {
            Enabled = true, FreshDataOnly = true, FreshDataFromUtc = cutoff, PublicBaseUrl = "https://example.test",
            TemplatePath = "/app/Contracts/assessor-agreement-v2.txt", TemplateVersion = "ASSESSOR-AGREEMENT-V2",
            FontPath = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", SignatureStatement = "Synthetic consent",
            CompanyName = "Synthetic Company", CompanyTaxCode = "000000", CompanyAddress = "Synthetic Address",
            RepresentativeName = "Synthetic Representative", RepresentativePosition = "Synthetic Role",
            CompanyEmail = "company@example.test", CompanyPhone = "0000000000", MinimumWithdrawalAmount = "1000", PaymentProcessingDays = "7"
        }));
        services.AddSingleton<IAssessorContractFiles, AssessorContractFiles>();
        services.AddSingleton<IAssessorOnboardingMailSender>(new AssessorBrevoSender(new HttpClient(handler),
            Options.Create(new AssessorBrevoOptions { ApiKey = "synthetic-only", From = "sender@example.test" }), NullLogger<AssessorBrevoSender>.Instance));
        services.AddScoped<AssessorOnboardingEmailQueue>(); services.AddScoped<AssessorContractService>(); services.AddScoped<AssessorActivationService>();
        services.AddAssessorDataProtection(config);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UniNetDbContext>();
        if (mode == "flow-seed")
        {
            await db.Database.EnsureCreatedAsync(); // Only the fixed, newly created disposable database.
            var admin = new Account { Email = "admin@example.test", Role = AccountRole.Admin, Status = AccountStatus.Active };
            db.Add(admin); await db.SaveChangesAsync();
            var old = new AssessorOnboarding { EmailNormalized = "old@example.test", CreatedByAccountId = admin.Id,
                CreatedAt = cutoff.AddDays(-1), SubmittedAt = cutoff.AddDays(-1), ProfileTokenHash = "old", Status = AssessorOnboardingStatus.ProfileSubmitted,
                SensitiveProfileCiphertext = "unreadable-legacy" };
            var approval = new AssessorOnboarding { EmailNormalized = "old-approval@example.test", CreatedByAccountId = admin.Id,
                CreatedAt = cutoff.AddDays(-1), ProfileTokenHash = "approval", Status = AssessorOnboardingStatus.AwaitingApproval,
                AutoApprove = true, AutoApproveAt = cutoff, SignedAt = cutoff, EmailConfirmedAt = cutoff, ContractSha256 = "synthetic", FullName = "Old", SignedName = "Old" };
            db.AddRange(old, approval);
            foreach (var created in new[] { cutoff.AddDays(-1), DateTimeOffset.UtcNow })
                db.Add(new AssessorOnboardingEmail { OnboardingId = old.Id, Kind = "Contract", DeduplicationKey = Guid.NewGuid().ToString(),
                    CreatedAt = created, NextAttemptAt = cutoff, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1), PayloadCiphertext = "unreadable-old-queue" });
            await db.SaveChangesAsync();
            var onboarding = scope.ServiceProvider.GetRequiredService<AssessorOnboardingService>();
            var invitation = await onboarding.Invite(admin.Id, new("fresh@example.test"), default);
            await scope.ServiceProvider.GetRequiredService<AssessorContractTasks>().SendNext(default);
            Need(handler.Sends == 1);
            await onboarding.Submit(new(invitation.ProfileLink.Split("#token=")[1], "Synthetic Person", "000000000000", "Synthetic Bank", "000123456", "Synthetic Person"), default);
            var fresh = await db.AssessorOnboardings.SingleAsync(x => x.EmailNormalized == "fresh@example.test");
            Need(fresh.ContractOriginalPdf is { Length: > 1000 });
            // Simulate persisted pending generation for the background path, retaining its protected profile/token.
            fresh.Status = AssessorOnboardingStatus.ProfileSubmitted;
            await db.SaveChangesAsync();
            Console.WriteLine("SYNTHETIC_POSTGRES_NEW_PROFILE_PDF_AND_INVITATION_PASS");
        }
        else if (mode == "worker-verify")
        {
            var admin = await db.Accounts.SingleAsync(x => x.Role == AccountRole.Admin);
            var invitation = await scope.ServiceProvider.GetRequiredService<AssessorOnboardingService>()
                .Invite(admin.Id, new("worker@example.test"), default);
            using var worker = new AssessorContractWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<AssessorContractWorker>.Instance);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await worker.StartAsync(deadline.Token);
            try
            {
                while (!await db.AssessorOnboardingEmails.AsNoTracking().AnyAsync(x => x.OnboardingId == invitation.Id && x.SentAt != null, deadline.Token))
                    await Task.Delay(100, deadline.Token);
                Need(handler.Sends == 1);
            }
            finally { await worker.StopAsync(CancellationToken.None); }
            var oldIds = db.AssessorOnboardings.Where(x => x.CreatedAt < cutoff).Select(x => x.Id);
            Need(!await db.AssessorOnboardingEmails.AnyAsync(x => oldIds.Contains(x.OnboardingId) &&
                (x.SentAt != null || x.CancelledAt != null || x.Attempts != 0 || x.LeaseId != null)));
            Need(!await db.AssessorOnboardings.AnyAsync(x => x.CreatedAt < cutoff && (x.GenerationAttempts != 0 || x.AccountId != null)));
            Console.WriteLine("SYNTHETIC_ACTUAL_ASSESSOR_BACKGROUND_WORKER_FRESH_SEND_OLD_EXCLUSION_PASS");
        }
        else
        {
            var fresh = await db.AssessorOnboardings.SingleAsync(x => x.EmailNormalized == "fresh@example.test");
            var text = provider.GetRequiredService<AssessorDataProtectionProvider>().CreateProtector("UniNet.AssessorOnboarding.Profile.v1").Unprotect(fresh.SensitiveProfileCiphertext!);
            Need(JsonSerializer.Deserialize<ContractProfile>(text)!.CitizenId == "000000000000");
            var tasks = scope.ServiceProvider.GetRequiredService<AssessorContractTasks>();
            await tasks.GenerateNext(default);
            await scope.ServiceProvider.GetRequiredService<AssessorActivationService>().ApproveNext(default);
            await tasks.SendNext(default);
            db.ChangeTracker.Clear();
            fresh = await db.AssessorOnboardings.SingleAsync(x => x.EmailNormalized == "fresh@example.test");
            Need(fresh.Status == AssessorOnboardingStatus.AwaitingSignature && fresh.ContractOriginalPdf is { Length: > 1000 });
            Need(await db.AssessorOnboardingEmails.AnyAsync(x => x.OnboardingId == fresh.Id && x.Kind == "Contract" && x.SentAt != null && x.PayloadCiphertext == null));
            var old = await db.AssessorOnboardings.SingleAsync(x => x.EmailNormalized == "old@example.test");
            Need(old.GenerationAttempts == 0 && old.GenerationErrorCode == null && old.Status == AssessorOnboardingStatus.ProfileSubmitted);
            var excluded = await db.AssessorOnboardingEmails.Where(x => x.OnboardingId == old.Id).ToListAsync();
            Need(excluded.Count == 2 && excluded.All(x => x.Attempts == 0 && x.LeaseId == null && x.SentAt == null && x.CancelledAt == null && x.PayloadCiphertext == "unreadable-old-queue"));
            Need(await db.Accounts.CountAsync() == 1);
            Need((await db.AssessorOnboardings.SingleAsync(x => x.EmailNormalized == "old-approval@example.test")).Status == AssessorOnboardingStatus.AwaitingApproval);
            // A repeated verify/restart must not send a duplicate already completed notification.
            Need(handler.Sends is 0 or 1);
            Console.WriteLine($"SYNTHETIC_POSTGRES_RESTART_FRESH_PROFILE_QUEUE_PDF_AND_OLD_EXCLUSION_PASS; fakeSends={handler.Sends}");
        }
    }
    private static void Need(bool value) { if (!value) throw new InvalidOperationException("Synthetic acceptance assertion failed."); }
    private sealed class FakeBrevo : HttpMessageHandler
    {
        public int Sends { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Need(request.RequestUri?.ToString() == "https://api.brevo.com/v3/smtp/email");
            Need(request.Headers.GetValues("api-key").Single() == "synthetic-only");
            Sends++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
        }
    }
}
