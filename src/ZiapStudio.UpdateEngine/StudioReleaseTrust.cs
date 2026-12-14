using System.Security.Cryptography;
using System.Text.Json;

namespace ZiapStudio.Services.Updates;

/// <summary>Trust comes from keys shipped with Studio, never from the catalog or the update job.</summary>
public sealed class StudioReleaseTrust
{
    private readonly IReadOnlyDictionary<string, string> _keys;
    public static StudioReleaseTrust Default { get; } = new(LoadEmbeddedKeys());

    public StudioReleaseTrust(IReadOnlyDictionary<string, string> keys) => _keys = keys;

    public StudioBuildManifest Verify(StudioSignedManifest signed, StudioBuildManifest? expected = null)
    {
        try
        {
            var signature = signed.Signature;
            if (signed.ManifestBase64.Length > 180000 || signature is null || signature.SchemaVersion != 1 ||
                signature.Algorithm != "RSA-PSS-SHA256" || !_keys.TryGetValue(signature.KeyId, out var pem) ||
                signature.Signature.Length > 2048)
                throw new StudioUpdateException("Firma della release assente, non valida o non attendibile.");
            var bytes = Convert.FromBase64String(signed.ManifestBase64);
            if (bytes.Length is 0 or > 131072 || !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), signature.ManifestSha256, StringComparison.OrdinalIgnoreCase))
                throw new StudioUpdateException("Il manifest firmato è stato modificato.");
            using var rsa = RSA.Create();
            rsa.ImportFromPem(pem);
            if (rsa.KeySize < 3072 || !rsa.VerifyData(bytes, Convert.FromBase64String(signature.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                throw new StudioUpdateException("La firma della release non è valida.");
            var manifest = JsonSerializer.Deserialize(bytes, StudioUpdateJsonContext.Default.StudioBuildManifest)
                ?? throw new StudioUpdateException("Manifest firmato vuoto.");
            manifest.Validate();
            if (expected is not null && !JsonSerializer.SerializeToUtf8Bytes(manifest, StudioUpdateJsonContext.Default.StudioBuildManifest)
                    .AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(expected, StudioUpdateJsonContext.Default.StudioBuildManifest)))
                throw new StudioUpdateException("Il manifest firmato non corrisponde alla versione selezionata.");
            return manifest;
        }
        catch (Exception e) when (e is FormatException or CryptographicException or JsonException or ArgumentException or NullReferenceException)
        {
            throw new StudioUpdateException("Firma o manifest della release non validi.", e);
        }
    }

    private static Dictionary<string, string> LoadEmbeddedKeys()
    {
        var assembly = typeof(StudioReleaseTrust).Assembly;
        const string prefix = "ZiapStudio.UpdateEngine.Keys.";
        return assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".pem", StringComparison.Ordinal))
            .ToDictionary(n => n[prefix.Length..^4], n =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(n)!);
                return reader.ReadToEnd();
            }, StringComparer.Ordinal);
    }
}
