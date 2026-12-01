using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using UniNet.Application.Services;

namespace UniNet.API.Services;

/// <summary>Assessor's legacy discriminator over the explicitly configured persistent ring.</summary>
public sealed class AssessorDataProtectionProvider : IDataProtectionProvider, IDisposable
{
    private readonly ServiceProvider services;
    private readonly List<X509Certificate2> certificates = [];

    public AssessorDataProtectionProvider(IConfiguration configuration)
    {
        try
        {
            var directory = Validate(configuration);
            var current = GitHubDeploymentReadiness.LoadCertificate(configuration);
            certificates.Add(current);
            foreach (var item in configuration.GetSection("GitHub:KeyRingPreviousCertificates").GetChildren())
                certificates.Add(new X509Certificate2(item["Path"]!, item["Password"], X509KeyStorageFlags.EphemeralKeySet));
            var collection = new ServiceCollection();
            collection.AddLogging();
            var builder = collection.AddDataProtection().SetApplicationName("UniNet")
                .PersistKeysToFileSystem(new DirectoryInfo(directory)).ProtectKeysWithCertificate(current);
            builder.UnprotectKeysWithAnyCertificate(certificates.ToArray());
            services = collection.BuildServiceProvider();
        }
        catch
        {
            foreach (var certificate in certificates) certificate.Dispose();
            throw new InvalidOperationException("Assessor persistent Data Protection configuration is unavailable or invalid.");
        }
    }

    public IDataProtector CreateProtector(string purpose) => services.GetRequiredService<IDataProtectionProvider>().CreateProtector(purpose);

    public static string Validate(IConfiguration configuration)
    {
        var legacy = configuration["AssessorOnboarding:KeyRingPath"];
        var path = string.IsNullOrWhiteSpace(legacy) ? configuration["GitHub:KeyRingPath"] : legacy;
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path) ||
                !Directory.EnumerateFiles(path, "key-*.xml", SearchOption.TopDirectoryOnly).Any())
                throw new InvalidOperationException();
            using var certificate = GitHubDeploymentReadiness.LoadCertificate(configuration);
            using var key = certificate.GetRSAPrivateKey();
            if (key is null || key.KeySize < 2048 || certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow ||
                certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
                throw new CryptographicException();
            foreach (var item in configuration.GetSection("GitHub:KeyRingPreviousCertificates").GetChildren())
            {
                using var previous = new X509Certificate2(item["Path"]!, item["Password"], X509KeyStorageFlags.EphemeralKeySet);
                using var previousKey = previous.GetRSAPrivateKey();
                if (previousKey is null) throw new CryptographicException();
            }
            return path;
        }
        catch
        {
            // No key bytes, password, path or provider exception is included in startup diagnostics.
            throw new InvalidOperationException("Enabled assessor onboarding requires an existing persistent key ring and compatible GitHub key-ring certificates.");
        }
    }

    public void Dispose()
    {
        services.Dispose();
        foreach (var certificate in certificates) certificate.Dispose();
    }
}

public static class AssessorDataProtectionRegistration
{
    public static IServiceCollection AddAssessorDataProtection(this IServiceCollection services, IConfiguration configuration)
    {
        var enabled = configuration.GetValue<bool>("AssessorOnboarding:Enabled");
        if (enabled) AssessorDataProtectionProvider.Validate(configuration);
        services.AddSingleton<AssessorDataProtectionProvider>(_ => new(configuration));
        IDataProtectionProvider Provider(IServiceProvider provider) => enabled
            ? provider.GetRequiredService<AssessorDataProtectionProvider>()
            : provider.GetRequiredService<IDataProtectionProvider>();
        services.AddSingleton(provider => new AssessorContractSecrets(Provider(provider)));
        services.AddScoped(provider => ActivatorUtilities.CreateInstance<AssessorOnboardingService>(provider, Provider(provider)));
        services.AddScoped(provider => ActivatorUtilities.CreateInstance<AssessorContractTasks>(provider, Provider(provider)));
        return services;
    }
}
