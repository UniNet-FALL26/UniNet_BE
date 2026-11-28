using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

// Synthetic-only executable. No application/EF/Npgsql references and no production backup reader.
try
{
    var arguments = args.Chunk(2).ToDictionary(x => x[0], x => x.Length == 2 ? x[1] : throw new ArgumentException());
    var phase = arguments["--phase"];
    var root = Path.GetFullPath(arguments["--root"]);
    var fixture = arguments.GetValueOrDefault("--windows-fixture") == "true";
    if (phase is not ("seed" or "verify")) throw new ArgumentException();
    if (fixture)
    {
        if (!OperatingSystem.IsWindows() || !root.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(root).StartsWith("uninet-dp-rehearsal-", StringComparison.Ordinal)) throw new ArgumentException();
    }
    else if (!OperatingSystem.IsLinux() || !System.Text.RegularExpressions.Regex.IsMatch(root,
                 @"^/mnt/uninet/github-keyring/rehearsal/[a-z0-9-]{1,60}$") || Native.getuid() != 1654 || Native.getgid() != 1654)
        throw new ArgumentException();

    // Synthetic namespace only; never use the production ring at the mount root.
    Directory.CreateDirectory(root);
    if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new IOException();
    if (OperatingSystem.IsLinux())
    {
        var mode = File.GetUnixFileMode(root);
        if ((mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                     UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0) throw new IOException();
    }
    var rw = Path.Combine(root, "rw-" + Guid.NewGuid().ToString("N"));
    var bytes = RandomNumberGenerator.GetBytes(32);
    using (var write = new FileStream(rw, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { write.Write(bytes); write.Flush(true); }
    if (!CryptographicOperations.FixedTimeEquals(bytes, File.ReadAllBytes(rw))) throw new IOException();
    if (OperatingSystem.IsLinux() && (File.GetUnixFileMode(rw) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite)) != 0)
        throw new IOException();
    File.Delete(rw);

    var ring = Path.Combine(root, "keys");
    var statePath = Path.Combine(root, "synthetic-state.json");
    if ((phase == "seed" && Directory.Exists(ring)) || (phase == "verify" && !Directory.Exists(ring))) throw new IOException();
    Directory.CreateDirectory(ring);
    var provider = DataProtectionProvider.Create(new DirectoryInfo(ring), x =>
    {
        x.SetApplicationName("UniNet.GitHubIntegration");
        if (phase == "verify") x.DisableAutomaticKeyGeneration();
    });
    var github = provider.CreateProtector("UniNet.GitHubOAuth.Token.v1");
    var assessor = provider.CreateProtector("UniNet.AssessorOnboarding.Credentials.v1");
    if (phase == "seed")
    {
        var value = "SYNTHETIC-ONLY-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var state = new State(true, github.Protect(value), assessor.Protect(value), Hash(value),
            Directory.GetFiles(ring, "key-*.xml").Select(Path.GetFileName).Order().ToArray());
        using var file = new FileStream(statePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(file, state);
    }
    else
    {
        var state = JsonSerializer.Deserialize<State>(File.ReadAllText(statePath)) ?? throw new IOException();
        if (!state.SyntheticOnly || Hash(github.Unprotect(state.GitHubPayload)) != state.ExpectedHash ||
            Hash(assessor.Unprotect(state.AssessorPayload)) != state.ExpectedHash ||
            !state.KeyNames.SequenceEqual(Directory.GetFiles(ring, "key-*.xml").Select(Path.GetFileName).Order())) throw new CryptographicException();
        var rejected = false;
        try { provider.CreateProtector("WRONG-SYNTHETIC-PURPOSE").Unprotect(state.GitHubPayload); }
        catch (CryptographicException) { rejected = true; }
        if (!rejected) throw new CryptographicException();
        var otherApplication = DataProtectionProvider.Create(new DirectoryInfo(ring), x =>
            x.SetApplicationName("WRONG-SYNTHETIC-APP").DisableAutomaticKeyGeneration());
        rejected = false;
        try { otherApplication.CreateProtector("UniNet.GitHubOAuth.Token.v1").Unprotect(state.GitHubPayload); }
        catch (CryptographicException) { rejected = true; }
        if (!rejected) throw new CryptographicException();
    }
    Console.WriteLine(JsonSerializer.Serialize(new { Status = "PASS", Phase = phase, SyntheticOnly = true,
        ReadWriteCreate = true, PersistedPayloadVerified = phase == "verify", LinuxUidGidAndModesVerified = !fixture,
        WindowsProcessFixture = fixture, ProductionDataUsed = false, KeyMaterialLogged = false }));
    return 0;
}
catch
{
    Console.WriteLine("{\"Status\":\"FAIL\",\"SyntheticOnly\":true,\"DetailsWithheld\":true}");
    return 1;
}
static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
record State(bool SyntheticOnly, string GitHubPayload, string AssessorPayload, string ExpectedHash, string?[] KeyNames);
static class Native
{
    [DllImport("libc")] internal static extern uint getuid();
    [DllImport("libc")] internal static extern uint getgid();
}
