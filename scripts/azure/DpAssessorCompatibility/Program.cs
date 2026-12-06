// Synthetic-only fixture: fixed local Docker hostname, no ENV/root credentials or Production keys.
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using UniNet.API.Services;
using UniNet.Application.Services;

if (args.Length == 1 && args[0] is "flow-seed" or "flow-verify" or "worker-verify" or "health")
{
    await BusinessFixture.Run(args[0]);
    return;
}
if (args.Length != 1 || args[0] is not ("seed" or "verify")) throw new InvalidOperationException("Specify synthetic fixture mode.");
const string root = "/fixture";
const string keys = root + "/keys";
const string pfx = root + "/synthetic.pfx";
const string pass = "synthetic-fixture-only";
const string connection = "Host=uninet-assessor-dp-fixture-db;Database=synthetic;Username=fixture;Password=synthetic-fixture-only;Timeout=10";
if (!OperatingSystem.IsLinux() || !Directory.Exists(root) || Environment.UserName == "root") throw new InvalidOperationException("Isolated non-root Linux fixture required.");
if (args[0] == "seed")
{
    if (File.Exists(pfx) || Directory.Exists(keys)) throw new InvalidOperationException("No seed replay.");
    Directory.CreateDirectory(keys);
    File.SetUnixFileMode(keys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    using var rsa = RSA.Create(2048);
    using var cert = new CertificateRequest("CN=synthetic-assessor-only", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
        .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(2));
    File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx, pass));
    File.SetUnixFileMode(pfx, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    using var legacy = Make("UniNet", cert);
    using var github = Make("UniNet.GitHubIntegration", cert);
    var profile = legacy.GetRequiredService<IDataProtectionProvider>().CreateProtector("UniNet.AssessorOnboarding.Profile.v1").Protect("synthetic-profile");
    var email = new AssessorContractSecrets(legacy.GetRequiredService<IDataProtectionProvider>()).Protect("synthetic-email");
    var git = new GitHubTokenProtector(github.GetRequiredService<IDataProtectionProvider>()).Protect("synthetic-github");
    using var db = new NpgsqlConnection(connection); db.Open();
    using var command = new NpgsqlCommand("CREATE TABLE synthetic_receipts(profile text,email text,git text); INSERT INTO synthetic_receipts VALUES(@p,@e,@g)", db);
    command.Parameters.AddWithValue("p", profile); command.Parameters.AddWithValue("e", email); command.Parameters.AddWithValue("g", git); command.ExecuteNonQuery();
    Console.WriteLine("SYNTHETIC_SEED_PASS");
}
else
{
    using var cert = new X509Certificate2(pfx, pass, X509KeyStorageFlags.EphemeralKeySet);
    var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
        ["AssessorOnboarding:Enabled"]="true", ["GitHub:KeyRingPath"]=keys,
        ["GitHub:KeyRingCertificatePath"]=pfx, ["GitHub:KeyRingCertificatePassword"]=pass
    }).Build();
    var services = new ServiceCollection(); services.AddLogging();
    services.AddDataProtection().SetApplicationName("UniNet.GitHubIntegration").PersistKeysToFileSystem(new DirectoryInfo(keys)).ProtectKeysWithCertificate(cert);
    services.AddAssessorDataProtection(config);
    using var provider = services.BuildServiceProvider();
    using var db = new NpgsqlConnection(connection); db.Open();
    using var command = new NpgsqlCommand("SELECT profile,email,git FROM synthetic_receipts", db); using var reader = command.ExecuteReader();
    if (!reader.Read()) throw new InvalidOperationException("Synthetic receipt missing.");
    var assessor = provider.GetRequiredService<AssessorDataProtectionProvider>();
    if (assessor.CreateProtector("UniNet.AssessorOnboarding.Profile.v1").Unprotect(reader.GetString(0)) != "synthetic-profile" ||
        provider.GetRequiredService<AssessorContractSecrets>().Unprotect(reader.GetString(1)) != "synthetic-email" ||
        new GitHubTokenProtector(provider.GetRequiredService<IDataProtectionProvider>()).Unprotect(reader.GetString(2)) != "synthetic-github") throw new InvalidOperationException("Synthetic mismatch.");
    Reject(() => provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("UniNet.AssessorOnboarding.Profile.v1").Unprotect(reader.GetString(0)));
    Reject(() => assessor.CreateProtector("wrong").Unprotect(reader.GetString(0)));
    Console.WriteLine("SYNTHETIC_POSTGRES_RESTART_THREE_PURPOSES_AND_ISOLATION_PASS");
}
static ServiceProvider Make(string name, X509Certificate2 cert)
{
    var s = new ServiceCollection(); s.AddLogging(); s.AddDataProtection().SetApplicationName(name).PersistKeysToFileSystem(new DirectoryInfo(keys)).ProtectKeysWithCertificate(cert); return s.BuildServiceProvider();
}
static void Reject(Func<string> action)
{
    try { action(); } catch (CryptographicException) { return; }
    throw new InvalidOperationException("Expected cryptographic rejection.");
}
