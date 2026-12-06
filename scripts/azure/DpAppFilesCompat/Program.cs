using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Win32.SafeHandles;

// Regular Container App synthetic-only probe: no Backend, database, production key or backup dependency.
try
{
    if (args.SequenceEqual(new[] { "--guard-self-test" }))
    {
        foreach (var action in new Action[] { () => Guards.Linux(false, 1654, 1654, true),
                     () => Guards.Linux(true, 0, 1654, true), () => Guards.Linux(true, 1654, 1654, false) })
        {
            var rejected = false;
            try { action(); } catch (InvalidOperationException) { rejected = true; }
            Guards.Require(rejected);
        }
        Guards.Negative(() => throw new CryptographicException());
        var otherRejected = false;
        try { Guards.Negative(() => throw new IOException()); } catch (IOException) { otherRejected = true; }
        Guards.Require(otherRejected);
        Console.WriteLine("{\"GuardFixture\":true,\"Status\":\"PASS\",\"AzureRuntimeVerified\":false}");
        return 0;
    }
    var options = args.Chunk(2).ToDictionary(x => x[0], x => x.Length == 2 ? x[1] : throw new ArgumentException());
    var phase = options["--phase"];
    Guards.Require(phase is "seed" or "verify");
    var run = Input.Hex("SYNTHETIC_RUN_ID", 32);
    var challenge = Input.Hex("SYNTHETIC_CHALLENGE", 64);
    var image = Input.Value("SYNTHETIC_IMAGE");
    Guards.Require(Regex.IsMatch(image, @"^docker\.io/trangtanduoc/uninet-dp-rehearsal@sha256:[a-f0-9]{64}$"));
    var revision = Input.Value("CONTAINER_APP_REVISION");
    var execution = Input.Value("HOSTNAME");
    Guards.Require(Input.Value("CONTAINER_APP_NAME") == "uninet-dp-files-compat" &&
        Regex.IsMatch(revision, @"^uninet-dp-files-compat--[a-z0-9-]{1,60}$") &&
        execution.StartsWith(revision + "-", StringComparison.Ordinal) && Regex.IsMatch(execution, @"^[a-z0-9-]{1,160}$"));
    var root = Path.GetFullPath(options["--root"]);
    var fixture = options.GetValueOrDefault("--windows-fixture") == "true";
    if (fixture)
        Guards.Require(OperatingSystem.IsWindows() && root.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)
                       && Path.GetFileName(root) == "uninet-dp-app-" + run);
    else
        Guards.Require(OperatingSystem.IsLinux() && root == "/mnt/uninet/github-keyring/rehearsal/" + run);
    using var signer = ECDsa.Create();
    var signingBytes = Convert.FromBase64String(Input.Value("SYNTHETIC_SIGNING_KEY"));
    try { signer.ImportPkcs8PrivateKey(signingBytes, out var consumed); Guards.Require(consumed == signingBytes.Length); }
    finally { CryptographicOperations.ZeroMemory(signingBytes); Environment.SetEnvironmentVariable("SYNTHETIC_SIGNING_KEY", null); }
    Guards.Require(signer.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7");

    Files.NoLinks(root);
    if (!fixture) Guards.Linux(Guards.Cifs(File.ReadAllLines("/proc/self/mountinfo")), Native.getuid(), Native.getgid(), Files.PrivateMode("/mnt/uninet/github-keyring", true));
    if (phase == "seed")
    {
        Guards.Require(!Directory.Exists(root));
        Files.PrivateDirectory(root);
    }
    Guards.Require(Directory.Exists(root));
    Files.NoLinks(root);
    if (!fixture)
        Guards.Linux(Guards.Cifs(File.ReadAllLines("/proc/self/mountinfo")), Native.getuid(), Native.getgid(), Files.PrivateMode(root, true));
    var receipts = Path.Combine(root, "receipts");
    if (phase == "seed") Files.PrivateDirectory(receipts);
    Files.NoLinks(receipts);
    Guards.Require(Directory.Exists(receipts));
    Guards.Require(Directory.GetDirectories(receipts).Length == 0);
    var receiptPath = Path.Combine(receipts, execution + ".json");
    Guards.Require(!File.Exists(receiptPath));

    var seedDigest = "";
    var expectedManifest = "";
    if (phase == "verify")
    {
        var seedExecution = Input.Value("SYNTHETIC_SEED_EXECUTION");
        Guards.Require(Regex.IsMatch(seedExecution, @"^uninet-dp-files-compat--[a-z0-9-]{1,160}$") && seedExecution != execution);
        var seedPath = Path.Combine(receipts, seedExecution + ".json");
        Guards.Require(Directory.GetFiles(receipts).Select(Path.GetFileName).SequenceEqual(new[] { seedExecution + ".json" }));
        var seedBytes = Files.Bounded(seedPath);
        seedDigest = Canonical.Hash(seedBytes);
        Guards.Require(seedDigest == Input.Hex("SYNTHETIC_SEED_RECEIPT_DIGEST", 64));
        var seed = Canonical.Verify(seedBytes, Input.Value("SYNTHETIC_SEED_PUBLIC_KEY"));
        Guards.Require(seed["schemaVersion"]!.GetValue<int>() == 2 && seed["runId"]!.GetValue<string>() == run &&
                       seed["phase"]!.GetValue<string>() == "seed" && seed["challenge"]!.GetValue<string>() == Input.Hex("SYNTHETIC_SEED_CHALLENGE", 64) &&
                       seed["executionId"]!.GetValue<string>() == seedExecution && seed["revisionId"]!.GetValue<string>() != revision && seed["imageDigest"]!.GetValue<string>() == image &&
                       seed["runtime"]!.GetValue<string>() == (fixture ? "windows-fixture" : "azure-linux-cifs"));
        Guards.Require(Canonical.Encode(seed["checks"]!) == Canonical.Encode(Guards.Checks(!fixture, "seed")));
        expectedManifest = seed["artifactManifestDigest"]!.GetValue<string>();
        Guards.Require(Files.Manifest(root) == expectedManifest);
    }
    else Guards.Require(Directory.GetFiles(receipts).Length == 0);

    var rw = Path.Combine(root, "rw-" + Guid.NewGuid().ToString("N"));
    var random = RandomNumberGenerator.GetBytes(32);
    Files.WritePrivate(rw, random);
    Guards.Require(CryptographicOperations.FixedTimeEquals(random, Files.Bounded(rw)) && (fixture || Files.PrivateMode(rw, false)));
    File.Delete(rw);
    var ring = Path.Combine(root, "keys");
    var statePath = Path.Combine(root, "synthetic-state.json");
    if (phase == "seed") { Guards.Require(!Directory.Exists(ring)); Files.PrivateDirectory(ring); }
    Files.NoLinks(ring);
    Guards.Require(Directory.Exists(ring));
    var provider = DataProtectionProvider.Create(new DirectoryInfo(ring), x => {
        x.SetApplicationName("UniNet.GitHubIntegration");
        if (phase == "verify") x.DisableAutomaticKeyGeneration();
    });
    var github = provider.CreateProtector("UniNet.GitHubOAuth.Token.v1");
    var assessor = provider.CreateProtector("UniNet.AssessorOnboarding.Credentials.v1");
    var profile = provider.CreateProtector("UniNet.AssessorOnboarding.Profile.v1");
    if (phase == "seed")
    {
        var value = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); // Not the public run challenge.
        Files.WritePrivate(statePath, JsonSerializer.SerializeToUtf8Bytes(new SyntheticState(true, github.Protect(value), assessor.Protect(value), profile.Protect(value), Canonical.Hash(Encoding.UTF8.GetBytes(value)))));
    }
    var state = JsonSerializer.Deserialize<SyntheticState>(Files.Bounded(statePath)) ?? throw new IOException();
    Guards.Require(state.SyntheticOnly && Canonical.Hash(Encoding.UTF8.GetBytes(github.Unprotect(state.GitHub))) == state.ExpectedHash &&
                   Canonical.Hash(Encoding.UTF8.GetBytes(assessor.Unprotect(state.Assessor))) == state.ExpectedHash &&
                   Canonical.Hash(Encoding.UTF8.GetBytes(profile.Unprotect(state.Profile))) == state.ExpectedHash);
    Guards.Negative(() => provider.CreateProtector("WRONG-SYNTHETIC-PURPOSE").Unprotect(state.GitHub));
    var wrongApp = DataProtectionProvider.Create(new DirectoryInfo(ring), x => x.SetApplicationName("WRONG-SYNTHETIC-APP").DisableAutomaticKeyGeneration());
    Guards.Negative(() => wrongApp.CreateProtector("UniNet.GitHubOAuth.Token.v1").Unprotect(state.GitHub));
    var manifest = Files.Manifest(root);
    if (phase == "verify") Guards.Require(manifest == expectedManifest);
    if (!fixture)
    {
        Guards.Require(Files.PrivateMode(receipts, true) && Files.PrivateMode(ring, true));
        foreach (var file in Directory.GetFiles(ring).Append(statePath)) Guards.Require(Files.PrivateMode(file, false));
    }
    var payload = new JsonObject {
        ["schemaVersion"] = 2, ["runId"] = run, ["phase"] = phase, ["challenge"] = challenge,
        ["executionId"] = execution, ["revisionId"] = revision, ["processInstanceId"] = Guid.NewGuid().ToString("N"), ["imageDigest"] = image,
        ["artifactManifestDigest"] = manifest, ["seedReceiptDigest"] = seedDigest,
        ["runtime"] = fixture ? "windows-fixture" : "azure-linux-cifs", ["checks"] = Guards.Checks(!fixture, phase)
    };
    var signature = signer.SignData(Encoding.UTF8.GetBytes(Canonical.Encode(payload)), HashAlgorithmName.SHA256,
                                   DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    var envelope = new JsonObject { ["algorithm"] = "ES256-P1363", ["payload"] = payload, ["signature"] = Convert.ToBase64String(signature) };
    Files.AtomicReceipt(receiptPath, Encoding.UTF8.GetBytes(Canonical.Encode(envelope)));
    Console.WriteLine(JsonSerializer.Serialize(new { Status = "PASS", ReceiptWritten = true, Phase = phase, SyntheticOnly = true, AzureRuntimeVerified = !fixture }));
    if (!fixture) Thread.Sleep(TimeSpan.FromMinutes(20)); // bounded observation window; no repeated seed
    return 0;
}
catch { Console.WriteLine("{\"Status\":\"FAIL\",\"SyntheticOnly\":true,\"DetailsWithheld\":true}"); if (OperatingSystem.IsLinux()) Thread.Sleep(TimeSpan.FromMinutes(20)); return 1; }

record SyntheticState(bool SyntheticOnly, string GitHub, string Assessor, string Profile, string ExpectedHash);
static class Input
{
    public static string Value(string name) => Environment.GetEnvironmentVariable(name) ?? throw new ArgumentException();
    public static string Hex(string name, int length) { var value = Value(name); Guards.Require(Regex.IsMatch(value, "^[a-f0-9]{" + length.ToString(CultureInfo.InvariantCulture) + "}$")); return value; }
}
static class Guards
{
    public static void Require(bool value) { if (!value) throw new InvalidOperationException(); }
    public static void Linux(bool cifs, uint uid, uint gid, bool modes) => Require(cifs && uid == 1654 && gid == 1654 && modes);
    public static bool Cifs(IEnumerable<string> lines) => lines.Any(line => {
        var parts = line.Split(' '); var separator = Array.IndexOf(parts, "-");
        return parts.Length > 5 && parts[4] == "/mnt/uninet/github-keyring" && separator > 0 && parts.Length > separator + 1 && parts[separator + 1] == "cifs";
    });
    public static void Negative(Action action) { var rejected = false; try { action(); } catch (CryptographicException) { rejected = true; } Require(rejected); }
    public static JsonObject Checks(bool azure, string phase) => new() {
        ["cifs"] = azure, ["uidGid1654"] = azure, ["privateModes"] = azure, ["noSymlinks"] = true,
        ["readWriteCreateFlushReadback"] = true, ["keyMembership"] = true, ["gitHubUnprotect"] = true,
        ["assessorUnprotect"] = true, ["assessorProfileUnprotect"] = true, ["wrongPurposeRejected"] = true, ["wrongApplicationRejected"] = true,
        ["seedReceiptVerified"] = phase == "verify", ["persistedManifestVerified"] = phase == "verify"
    };
}
static class Canonical
{
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string Encode(JsonNode node) {
        using var buffer = new MemoryStream(); using (var writer = new Utf8JsonWriter(buffer)) Write(writer, node);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
    private static void Write(Utf8JsonWriter writer, JsonNode? node) {
        if (node is JsonObject obj) { writer.WriteStartObject(); foreach (var pair in obj.OrderBy(p => p.Key, StringComparer.Ordinal)) { writer.WritePropertyName(pair.Key); Write(writer, pair.Value); } writer.WriteEndObject(); }
        else if (node is JsonArray array) { writer.WriteStartArray(); foreach (var value in array) Write(writer, value); writer.WriteEndArray(); }
        else if (node is null) writer.WriteNullValue(); else node.WriteTo(writer);
    }
    public static JsonObject Verify(byte[] bytes, string spki) {
        using var document = JsonDocument.Parse(bytes); RejectDuplicates(document.RootElement);
        var envelope = JsonNode.Parse(bytes)!.AsObject();
        Guards.Require(envelope.Count == 3 && envelope["algorithm"]!.GetValue<string>() == "ES256-P1363");
        var payload = envelope["payload"]!.AsObject();
        Guards.Require(payload.Count == 12 && payload.Select(p => p.Key).ToHashSet().SetEquals(new[] {
            "schemaVersion", "runId", "phase", "challenge", "revisionId", "executionId", "processInstanceId", "imageDigest", "artifactManifestDigest", "seedReceiptDigest", "runtime", "checks" }));
        using var verifier = ECDsa.Create(); verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(spki), out _);
        Guards.Require(verifier.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7");
        var signature = Convert.FromBase64String(envelope["signature"]!.GetValue<string>());
        Guards.Require(signature.Length == 64 && verifier.VerifyData(Encoding.UTF8.GetBytes(Encode(payload)), signature,
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        return payload;
    }
    private static void RejectDuplicates(JsonElement element) {
        if (element.ValueKind == JsonValueKind.Object) { var names = new HashSet<string>(); foreach (var p in element.EnumerateObject()) { Guards.Require(names.Add(p.Name)); RejectDuplicates(p.Value); } }
        else if (element.ValueKind == JsonValueKind.Array) foreach (var x in element.EnumerateArray()) RejectDuplicates(x);
    }
}
static class Files
{
    public static void NoLinks(string path) {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            Guards.Require(new FileInfo(current).LinkTarget is null && new DirectoryInfo(current).LinkTarget is null);
            if (Path.Exists(current)) Guards.Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0);
        }
    }
    public static void PrivateDirectory(string path) {
        NoLinks(path);
        if (OperatingSystem.IsLinux()) { using var directory = Anchor(path, true); }
        else Directory.CreateDirectory(path);
        NoLinks(path);
    }
    public static bool PrivateMode(string path, bool directory) {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        NoLinks(path); var mode = File.GetUnixFileMode(path);
        return mode == (UnixFileMode.UserRead | UnixFileMode.UserWrite | (directory ? UnixFileMode.UserExecute : 0));
    }
    // Linux accesses traverse directory FDs with O_NOFOLLOW, closing symlink-swap traversal races.
    private const int DirectoryFlags = 0x10000 | 0x20000 | 0x80000;
    private static SafeFileHandle Handle(int fd) { if (fd < 0) throw new IOException(); return new SafeFileHandle((IntPtr)fd, true); }
    private static SafeFileHandle Anchor(string path, bool create) {
        var current = Handle(Native.open("/", DirectoryFlags, 0));
        try {
            foreach (var part in Path.GetFullPath(path).Split('/', StringSplitOptions.RemoveEmptyEntries)) {
                if (create && Native.mkdirat(current, part, 448) != 0 && Marshal.GetLastPInvokeError() != 17) throw new IOException();
                var next = Handle(Native.openat(current, part, DirectoryFlags, 0)); current.Dispose(); current = next;
            }
            return current;
        } catch { current.Dispose(); throw; }
    }
    public static byte[] Bounded(string path) {
        NoLinks(path);
        if (OperatingSystem.IsLinux()) {
            using var directory = Anchor(Path.GetDirectoryName(path)!, false);
            using var fd = Handle(Native.openat(directory, Path.GetFileName(path), 0x20000 | 0x80000, 0));
            using var file = new FileStream(fd, FileAccess.Read);
            Guards.Require(file.Length is > 0 and <= 65536);
            var bytes = new byte[(int)file.Length]; file.ReadExactly(bytes); Guards.Require(file.ReadByte() == -1); return bytes;
        }
        Guards.Require(new FileInfo(path).Length is > 0 and <= 65536); return File.ReadAllBytes(path);
    }
    public static void WritePrivate(string path, byte[] bytes) {
        NoLinks(path);
        if (OperatingSystem.IsLinux()) {
            using var directory = Anchor(Path.GetDirectoryName(path)!, false);
            using var fd = Handle(Native.openat(directory, Path.GetFileName(path), 1 | 0x40 | 0x80 | 0x20000 | 0x80000, 384));
            using var file = new FileStream(fd, FileAccess.Write); file.Write(bytes); file.Flush(true);
        } else {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); file.Write(bytes); file.Flush(true);
        }
    }
    public static void AtomicReceipt(string path, byte[] bytes) {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, ".pending-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsLinux()) {
            using var directory = Anchor(Path.GetDirectoryName(path)!, false);
            using (var fd = Handle(Native.openat(directory, Path.GetFileName(temp), 1 | 0x40 | 0x80 | 0x20000 | 0x80000, 384)))
            using (var file = new FileStream(fd, FileAccess.Write)) { file.Write(bytes); file.Flush(true); }
            if (Native.renameat2(directory, Path.GetFileName(temp), directory, Path.GetFileName(path), 1) != 0) throw new IOException();
            // Refuse to claim durable publication if the filesystem cannot flush the directory entry.
            if (Native.fsync(directory) != 0) throw new IOException();
        } else { WritePrivate(temp, bytes); File.Move(temp, path, false); }
    }
    public static string Manifest(string root) {
        var keys = Path.Combine(root, "keys"); NoLinks(keys);
        var paths = Directory.GetFiles(keys).OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray();
        Guards.Require(paths.Length is > 0 and <= 16 && paths.All(p => Regex.IsMatch(Path.GetFileName(p), @"^key-[a-fA-F0-9-]{36}\.xml$")));
        Guards.Require(Directory.GetDirectories(keys).Length == 0);
        var obj = new JsonObject { ["synthetic-state.json"] = Canonical.Hash(Bounded(Path.Combine(root, "synthetic-state.json"))) };
        foreach (var path in paths) obj["keys/" + Path.GetFileName(path)] = Canonical.Hash(Bounded(path));
        return Canonical.Hash(Encoding.UTF8.GetBytes(Canonical.Encode(obj)));
    }
}
static class Native {
    [DllImport("libc")] internal static extern uint getuid(); [DllImport("libc")] internal static extern uint getgid();
    [DllImport("libc", SetLastError = true)] internal static extern int open(string path, int flags, uint mode);
    [DllImport("libc", SetLastError = true)] internal static extern int openat(SafeFileHandle directory, string path, int flags, uint mode);
    [DllImport("libc", SetLastError = true)] internal static extern int mkdirat(SafeFileHandle directory, string path, uint mode);
    [DllImport("libc", SetLastError = true)] internal static extern int renameat2(SafeFileHandle oldDirectory, string oldPath, SafeFileHandle newDirectory, string newPath, uint flags);
    [DllImport("libc", SetLastError = true)] internal static extern int fsync(SafeFileHandle file);
}
