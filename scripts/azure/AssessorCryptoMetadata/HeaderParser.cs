using System.Text.Json;

namespace UniNet.CryptoMetadata;

internal static class HeaderParser
{
    // Receives only the first <=28 Base64Url characters, not the full payload.
    public static bool TryKey(string prefix, out Guid id)
    {
        id = Guid.Empty;
        if (prefix.Length is < 27 or > 28 || prefix.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_'))) return false;
        try
        {
            var padded = prefix.Replace('-', '+').Replace('_', '/').PadRight((prefix.Length+3)/4*4, '=');
            var bytes = Convert.FromBase64String(padded);
            if (Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_') != prefix || bytes.Length < 20 ||
                !bytes.AsSpan(0,4).SequenceEqual(new byte[] { 0x09,0xf0,0xc9,0xf0 })) return false;
            // .NET DP GUID bytes use little-endian fields, not RFC network-byte order.
            id = new Guid(bytes.AsSpan(4,16), bigEndian:false);
            return id != Guid.Empty;
        }
        catch (FormatException) { return false; }
    }

    public static int SelfTest()
    {
        var passed = 0;
        void Check(bool condition) { if (!condition) throw new InvalidOperationException("Synthetic header fixture failed."); passed++; }
        string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
        var expected = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        byte[] header = [0x09,0xf0,0xc9,0xf0,0x33,0x22,0x11,0x00,0x55,0x44,0x77,0x66,0x88,0x99,0xaa,0xbb,0xcc,0xdd,0xee,0xff];
        Check(TryKey(Encode(header), out var id) && id == expected);
        Check(TryKey(Encode([..header,0xff]),out id) && id == expected);
        foreach (var value in new[] { "", "not-ciphertext", Encode(header)[..26], Encode(header)+"=", Encode(header)+"!", Encode(header)+" ", "https://secret.example.test" }) Check(!TryKey(value,out _));
        var wrongMagic=(byte[])header.Clone();wrongMagic[0]=0;Check(!TryKey(Encode(wrongMagic),out _));
        Check(!TryKey(Encode([0x09,0xf0,0xc9,0xf0,..new byte[16]]),out _));
        var nonCanonical=Encode(header);nonCanonical=nonCanonical[..^1]+"9";Check(!TryKey(nonCanonical,out _));
        for(var n=0;n<100;n++) { var key=Guid.NewGuid();Check(TryKey(Encode([0x09,0xf0,0xc9,0xf0,..key.ToByteArray()]),out id) && id==key); }
        Console.WriteLine(JsonSerializer.Serialize(new { status="SYNTHETIC_HEADER_TESTS_PASS", assertions=passed, databaseConnections=0, decryption=false }));return 0;
    }
}
