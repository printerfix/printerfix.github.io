using System.Text.Json;

namespace PrinterTool.Core.Adapters;

public sealed class SignatureCheckResult
{
    public bool Valid { get; set; }
    public bool HasCatalogFile { get; set; }
    public string Subject { get; set; } = "";
    public string CatalogPath { get; set; } = "";
    public string Message { get; set; } = "";
}

public interface ISignatureVerifier
{
    Task<SignatureCheckResult> VerifyAsync(string infPath, string brandOrMicrosoft, CancellationToken ct = default);
}

public sealed class AuthenticodeVerifier : ISignatureVerifier
{
    private readonly IPowerShellHost _host;
    public AuthenticodeVerifier(IPowerShellHost host) { _host = host; }

    public async Task<SignatureCheckResult> VerifyAsync(string infPath, string brandOrMicrosoft, CancellationToken ct = default)
    {
        var data = await _host.InvokeAsync("check-signature.ps1", new { infPath, brand = brandOrMicrosoft ?? "" }, 60000, ct).ConfigureAwait(false);
        var result = data.ValueKind == JsonValueKind.Undefined ? new SignatureCheckResult() : data.Deserialize<SignatureCheckResult>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new SignatureCheckResult();
        return result;
    }
}
