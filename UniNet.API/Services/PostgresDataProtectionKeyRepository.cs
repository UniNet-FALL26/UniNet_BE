using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace UniNet.API.Services;

public sealed class PostgresDataProtectionKeyRepository(IConfiguration configuration) : IXmlRepository
{
    private readonly string connectionString = configuration.GetConnectionString("UniNet")
        ?? throw new InvalidOperationException("ConnectionStrings:UniNet is required.");

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            """SELECT "Xml" FROM "DataProtectionKeys" ORDER BY "Id" """, connection);
        using var reader = command.ExecuteReader();
        var elements = new List<XElement>();
        while (reader.Read())
            elements.Add(XElement.Parse(reader.GetString(0), LoadOptions.PreserveWhitespace));
        return elements;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        Insert(connection, null, element, friendlyName);
    }

    public int ImportFromDirectory(string directory, IConfiguration configuration)
    {
        using var certificate = LoadCertificate(configuration);
        var encryptor = new CertificateXmlEncryptor(certificate, NullLoggerFactory.Instance);
        var source = new FileSystemXmlRepository(new DirectoryInfo(directory), NullLoggerFactory.Instance);
        var elements = source.GetAllElements();
        if (!elements.Any(element => element.Name == "key"))
            throw new InvalidOperationException("The source directory contains no Data Protection keys.");

        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using (var command = new NpgsqlCommand(
            """LOCK TABLE "DataProtectionKeys" IN ACCESS EXCLUSIVE MODE;""", connection, transaction))
            command.ExecuteNonQuery();
        using (var command = new NpgsqlCommand(
            """SELECT EXISTS (SELECT 1 FROM "DataProtectionKeys")""", connection, transaction))
            if (command.ExecuteScalar() is true)
                throw new InvalidOperationException("Import requires an empty DataProtectionKeys table.");

        XNamespace dataProtection = "http://schemas.asp.net/2015/03/dataProtection";
        foreach (var original in elements)
        {
            var element = new XElement(original);
            foreach (var secret in element.Descendants()
                .Where(node => string.Equals((string?)node.Attribute(dataProtection + "requiresEncryption"),
                    "true", StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                var encrypted = encryptor.Encrypt(secret);
                secret.ReplaceWith(new XElement(dataProtection + "encryptedSecret",
                    new XAttribute("decryptorType", encrypted.DecryptorType.AssemblyQualifiedName!),
                    encrypted.EncryptedElement));
            }
            Insert(connection, transaction, element, (string?)element.Attribute("id") ?? element.Name.LocalName);
        }
        transaction.Commit();
        return elements.Count;
    }

    private static void Insert(NpgsqlConnection connection, NpgsqlTransaction? transaction, XElement element,
        string friendlyName)
    {
        using var command = new NpgsqlCommand(
            """INSERT INTO "DataProtectionKeys" ("FriendlyName", "Xml") VALUES (@name, @xml)""", connection, transaction);
        command.Parameters.AddWithValue("name", friendlyName);
        command.Parameters.AddWithValue("xml", element.ToString(SaveOptions.DisableFormatting));
        command.ExecuteNonQuery();
    }

    internal static X509Certificate2 LoadCertificate(IConfiguration configuration)
    {
        var encoded = configuration["AssessorOnboarding:KeyRingCertificateBase64"];
        if (string.IsNullOrWhiteSpace(encoded))
            throw new InvalidOperationException("PostgreSQL onboarding key storage requires AssessorOnboarding:KeyRingCertificateBase64.");

        try
        {
            var bytes = Convert.FromBase64String(encoded);
            try
            {
                var certificate = new X509Certificate2(bytes,
                    configuration["AssessorOnboarding:KeyRingCertificatePassword"], X509KeyStorageFlags.EphemeralKeySet);
                using var privateKey = certificate.GetRSAPrivateKey();
                var now = DateTime.UtcNow;
                if (privateKey is not null && privateKey.KeySize >= 2048 &&
                    certificate.NotBefore.ToUniversalTime() <= now && certificate.NotAfter.ToUniversalTime() > now)
                    return certificate;

                certificate.Dispose();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch (Exception error) when (error is FormatException or CryptographicException)
        {
            // Keep certificate material and password out of startup diagnostics.
        }

        throw new InvalidOperationException("The onboarding key-ring certificate must be a valid RSA PFX with a private key.");
    }
}
