using System.Security.Cryptography;

namespace PrinterTool.Core.Drivers;

/// <summary>Verifies the detached ECDSA P-256 signature of the shipped driver catalog.</summary>
public static class CatalogSignature
{
    // Public key embedded in the app. The private key is kept offline by the maintainer.
    public const string PublicKeySpkiBase64 = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEqEGXuraOGEkJoc/N/BeeFmJZI6RAUQXuzNX+/sQBx2vR3lhDT/D7fXe1vB1mO34qzBjWF15zL4VK1xlbpQAILQ==";

    public static bool Verify(byte[] data, byte[] signature)
    {
        try
        {
            if (signature.Length == 0 || PublicKeySpkiBase64.StartsWith("__", StringComparison.Ordinal)) return false;
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKeySpkiBase64), out _);
            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch { return false; }
    }

    public static byte[] SignForMaintainer(byte[] data, string privateKeyPkcs8Base64)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKeyPkcs8Base64), out _);
        return ecdsa.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    public static (string PrivateKeyPkcs8Base64, string PublicKeySpkiBase64) GenerateKeyPairForMaintainer()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (Convert.ToBase64String(ecdsa.ExportPkcs8PrivateKey()), Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()));
    }
}
