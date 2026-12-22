using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PrinterTool.Core.Models;

namespace PrinterTool.Core;

public static class AppPaths
{
    public static string ToolVersion => typeof(AppPaths).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public static string DataRoot
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("PRINTERTOOL_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(overridden)) return overridden;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PrinterTool");
        }
    }

    public static string SnapshotsDir => Path.Combine(DataRoot, "snapshots");
    public static string LogsDir => Path.Combine(DataRoot, "logs");
    public static string RunDir => Path.Combine(DataRoot, "run");
    public static string QuarantineDir => Path.Combine(DataRoot, "quarantine");
    public static string CatalogDir => Path.Combine(AppContext.BaseDirectory, "catalog");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(SnapshotsDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(RunDir);
        Directory.CreateDirectory(QuarantineDir);
    }

    public static string SafeName(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') sb.Append(char.ToLowerInvariant(ch));
            else if (ch == ' ' || ch == '.') sb.Append('-');
        }
        var text = sb.ToString().Trim('-');
        if (text.Length > 40) text = text[..40].Trim('-');
        return string.IsNullOrEmpty(text) ? "printer" : text;
    }

    public static string ShortHash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes)[..8].ToLowerInvariant();
    }

    public static string PrinterKey(string queueName) => $"{SafeName(queueName)}-{ShortHash(queueName.ToLowerInvariant())}";

    public static string FormatFolderTimestamp(DateTimeOffset time) => time.UtcDateTime.ToString("yyyyMMdd-HHmmssZ", CultureInfo.InvariantCulture);
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static readonly JsonSerializerOptions Compact = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public static string Serialize<T>(T value, bool indented = true) => JsonSerializer.Serialize(value, indented ? Options : Compact);
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

    public static void WriteAtomic<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        var json = Serialize(value);
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        var readBack = File.ReadAllText(tmp, Encoding.UTF8);
        _ = Deserialize<T>(readBack) ?? throw new InvalidOperationException("The file could not be read back after writing.");
        File.Move(tmp, path, true);
    }
}

public interface ILogService
{
    void Info(string message);
    void Error(string message, Exception? ex = null);
    string LogDirectory { get; }
}

public sealed class FileLogService : ILogService
{
    private readonly object _gate = new();
    public string LogDirectory { get; }

    public FileLogService(string? logDirectory = null)
    {
        LogDirectory = logDirectory ?? AppPaths.LogsDir;
        try { Directory.CreateDirectory(LogDirectory); } catch { }
        CleanOldLogs();
    }

    private string CurrentFile => Path.Combine(LogDirectory, $"printertool-{DateTime.Now:yyyyMMdd}.log");

    public void Info(string message) => Write("INFO", message, null);
    public void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private void Write(string level, string message, Exception? ex)
    {
        var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] [{level}] {Redact(message)}";
        if (ex is not null) line += Environment.NewLine + Redact(ex.ToString());
        try
        {
            lock (_gate) File.AppendAllText(CurrentFile, line + Environment.NewLine, Encoding.UTF8);
        }
        catch { /* Logging must never break the app. */ }
    }

    private static string Redact(string text)
    {
        // Never write SNMP community strings to the normal log.
        return System.Text.RegularExpressions.Regex.Replace(text, @"(?i)(SNMPCommunity\s*[=:]\s*)\S+", "$1***");
    }

    private void CleanOldLogs()
    {
        try
        {
            if (!Directory.Exists(LogDirectory)) return;
            foreach (var file in Directory.EnumerateFiles(LogDirectory, "printertool-*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-14))
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }
        catch { }
    }
}

public static class IpAddressValidator
{
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var parts = value.Trim().Split('.');
        if (parts.Length != 4) return false;
        var nums = new int[4];
        for (var i = 0; i < 4; i++)
        {
            var p = parts[i];
            if (p.Length < 1 || p.Length > 3 || p.Any(c => c < '0' || c > '9')) return false;
            if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out nums[i])) return false;
            if (nums[i] < 0 || nums[i] > 255) return false;
        }
        return nums[0] != 0 && nums[0] != 255;
    }

    public static string? ExtractFirst(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])"))
        {
            if (IsValid(m.Value)) return m.Value;
        }
        return null;
    }
}

public static class ProcessHelper
{
    public static async Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, string? workingDirectory = null, int timeoutMs = 120000, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
        if (!proc.Start()) throw new InvalidOperationException($"Could not start {fileName}.");
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeoutMs);
        try
        {
            await proc.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            proc.WaitForExit();
            return new CommandResult { ExitCode = proc.ExitCode, StdOut = stdout.ToString(), StdErr = stderr.ToString() };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            return new CommandResult { ExitCode = -1, StdOut = stdout.ToString(), StdErr = stderr.ToString(), TimedOut = true };
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            throw;
        }
    }
}

public static class DriverVersions
{
    /// <summary>Compares dotted or packed Windows driver versions as numbers ("01.10.01.0" equals "1.10.1.0").</summary>
    public static bool Same(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;
        var a = Parse(left);
        var b = Parse(right);
        if (a == null || b == null) return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
        for (var i = 0; i < 4; i++) if (a[i] != b[i]) return false;
        return true;
    }

    public static int[]? Parse(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.Length == 0) return null;
        if (s.All(char.IsDigit))
        {
            if (!ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var packed)) return null;
            // Get-PrinterDriver reports the packed four-word driver version as one number on some systems.
            if (s.Length <= 5) return new[] { (int)packed, 0, 0, 0 };
            return new[]
            {
                (int)((packed >> 48) & 0xFFFF), (int)((packed >> 32) & 0xFFFF),
                (int)((packed >> 16) & 0xFFFF), (int)(packed & 0xFFFF)
            };
        }
        var parts = s.Split('.');
        if (parts.Length > 4) return null;
        var v = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0 || !parts[i].All(char.IsDigit)
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out v[i])) return null;
        }
        return v;
    }
}

public static class PlainText
{
    public static string ConnectionDescription(PrinterQueue p, bool offline)
    {
        if (p.Removed) return "This printer was removed from this PC. Its settings and old driver are saved if you want to add it back.";
        if (p.Connection == ConnectionKind.SharedFromAnotherPc)
            return $"This printer is shared from {p.SharedFrom}. PrinterTool can reconnect it without changing the address.";
        if (p.Connection == ConnectionKind.Usb)
            return "This printer is connected by USB. PrinterTool can reinstall the driver and add the printer back to the same USB port.";
        if (p.Connection == ConnectionKind.Network)
        {
            if (p.Wsd)
                return "This printer connects through Windows network discovery. That connection is often unreliable. PrinterTool can add it back with a fixed network address, which is more stable.";
            if (offline)
                return $"Windows cannot reach this printer at {p.IpAddress} right now. Check that it is turned on and connected. You can still reinstall it if you know the address will stay the same.";
            return HealthyDescription(p);
        }
        return $"Windows lists this printer on the local port {p.PortName}. Its driver and settings can be reinstalled on the same port.";
    }

    public static string HealthyDescription(PrinterQueue p)
    {
        if (p.Connection == ConnectionKind.SharedFromAnotherPc)
            return $"This printer is shared from {p.SharedFrom}. Its connection and settings are up to date.";
        var state = p.CatalogMatch != null && !DriverVersions.Same(p.Driver.Version, p.CatalogMatch.Driver.Version)
            ? $"The driver list offers {p.CatalogMatch.Driver.DisplayName}, version {p.CatalogMatch.Driver.Version}."
            : "Its driver and settings are up to date.";
        if (p.Connection == ConnectionKind.Usb)
            return "This printer is connected by USB. " + state;
        if (p.Connection == ConnectionKind.Network)
            return $"Windows finds this printer at {p.IpAddress}. " + state + (p.Shared ? $" It is shared with other PCs as {p.ShareName}." : "");
        return $"Windows lists this printer on the local port {p.PortName}. " + state;
    }

    public static string StepName(FlowMode mode) => mode switch
    {
        FlowMode.RemoveOnly => "Removing",
        FlowMode.Reinstall => "Reinstalling",
        FlowMode.Rollback => "Restoring",
        _ => "Fixing"
    };
}
