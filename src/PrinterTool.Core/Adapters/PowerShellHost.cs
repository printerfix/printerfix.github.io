using System.Reflection;
using System.Text;
using System.Text.Json;

namespace PrinterTool.Core.Adapters;

public class PowerShellScriptException : Exception
{
    public string Code { get; }
    public string StdOut { get; }
    public string StdErr { get; }
    public PowerShellScriptException(string code, string message, string stdout = "", string stderr = "") : base(message)
    { Code = code; StdOut = stdout; StdErr = stderr; }
}

public interface IPowerShellHost
{
    Task<JsonElement> InvokeAsync(string scriptName, object request, int timeoutMs = 180000, CancellationToken ct = default);
}

/// <summary>Runs embedded Windows PowerShell 5.1 scripts with a JSON request and response file.</summary>
public sealed class PowerShellHost : IPowerShellHost
{
    private readonly string _scriptDir;

    public PowerShellHost(string? scriptDir = null)
    {
        _scriptDir = scriptDir ?? Path.Combine(AppPaths.RunDir, "scripts");
    }

    private static string? FindPowerShell()
    {
        var win = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        return File.Exists(win) ? win : "powershell.exe";
    }

    public async Task<JsonElement> InvokeAsync(string scriptName, object request, int timeoutMs = 180000, CancellationToken ct = default)
    {
        EnsureScript(scriptName);
        var scriptPath = Path.Combine(_scriptDir, scriptName);
        var work = Path.Combine(AppPaths.RunDir, "calls", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var requestPath = Path.Combine(work, "request.json");
        var responsePath = Path.Combine(work, "response.json");
        File.WriteAllText(requestPath, JsonSerializer.Serialize(request, Json.Compact), new UTF8Encoding(false));

        try
        {
            var args = new List<string>
            {
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                "-File", scriptPath, "-Request", requestPath, "-Response", responsePath
            };
            var result = await ProcessHelper.RunAsync(FindPowerShell(), args, AppPaths.RunDir, timeoutMs, ct).ConfigureAwait(false);
            if (result.TimedOut)
                throw new PowerShellScriptException("Timeout", "Windows did not answer in time. Try again.", result.StdOut, result.StdErr);

            if (File.Exists(responsePath))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(responsePath, Encoding.UTF8));
                    var root = doc.RootElement.Clone();
                    if (root.TryGetProperty("ok", out var okProp) && okProp.ValueKind == JsonValueKind.True)
                    {
                        return root.TryGetProperty("data", out var data) ? data.Clone() : default;
                    }
                    var err = root.TryGetProperty("error", out var e) ? e.ToString() : "The Windows operation failed.";
                    var code = root.TryGetProperty("code", out var c) ? c.ToString() : "OperationFailed";
                    throw new PowerShellScriptException(code, err, result.StdOut, result.StdErr);
                }
                catch (JsonException ex)
                {
                    throw new PowerShellScriptException("BadResponse", "Windows returned an unexpected answer.", result.StdOut, result.StdErr + " " + ex.Message);
                }
            }

            var combined = (result.StdOut + "\n" + result.StdErr).Trim();
            if (combined.Contains("running scripts is disabled", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("ExecutionPolicy", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("not digitally signed", StringComparison.OrdinalIgnoreCase))
                throw new PowerShellScriptException("PolicyBlocked", "Windows policy blocks PrinterTool. Ask your administrator.", result.StdOut, result.StdErr);

            throw new PowerShellScriptException("NoResponse", string.IsNullOrWhiteSpace(combined) ? "Windows did not answer." : combined, result.StdOut, result.StdErr);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    private void EnsureScript(string scriptName)
    {
        Directory.CreateDirectory(_scriptDir);
        var target = Path.Combine(_scriptDir, scriptName);
        var asm = Assembly.GetExecutingAssembly();
        var suffix = "." + scriptName;
        var resource = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (resource == null) throw new PowerShellScriptException("MissingScript", $"Embedded script {scriptName} was not found.");
        using var stream = asm.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = reader.ReadToEnd();
        if (!File.Exists(target) || !string.Equals(File.ReadAllText(target, Encoding.UTF8), text, StringComparison.Ordinal))
            File.WriteAllText(target, text, new UTF8Encoding(false));
    }
}
