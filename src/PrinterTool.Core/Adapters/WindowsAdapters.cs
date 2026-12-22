using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Adapters;

public sealed class PnputilAdapter : IPnputilAdapter
{
    private readonly ILogService _log;
    public PnputilAdapter(ILogService? log = null) { _log = log ?? new FileLogService(); }

    private static string PnputilPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "pnputil.exe");

    public async Task<IReadOnlyList<PublishedDriver>> EnumDriversAsync(CancellationToken ct = default)
    {
        var res = await ProcessHelper.RunAsync(PnputilPath, new[] { "/enum-drivers" }, timeoutMs: 60000, ct: ct).ConfigureAwait(false);
        if (res.ExitCode != 0) return new List<PublishedDriver>();
        return ParseEnumDrivers(res.StdOut);
    }

    public static List<PublishedDriver> ParseEnumDrivers(string text)
    {
        var list = new List<PublishedDriver>();
        PublishedDriver? current = null;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { current = null; continue; }
            var idx = line.IndexOf(':');
            if (idx <= 0) continue;
            var key = line[..idx].Trim();
            var value = line[(idx + 1)..].Trim();
            if (key.Equals("Published Name", StringComparison.OrdinalIgnoreCase))
            {
                current = new PublishedDriver { PublishedName = value };
                list.Add(current);
            }
            else if (current != null)
            {
                if (key.Equals("Original Name", StringComparison.OrdinalIgnoreCase)) current.OriginalName = value;
                else if (key.Equals("Provider Name", StringComparison.OrdinalIgnoreCase)) current.Provider = value;
                else if (key.Equals("Class Name", StringComparison.OrdinalIgnoreCase)) current.ClassName = value;
                else if (key.Equals("Driver Version", StringComparison.OrdinalIgnoreCase)) current.Version = value;
            }
        }
        return list;
    }

    public async Task StageDriverAsync(string infPath, CancellationToken ct = default)
    {
        if (!File.Exists(infPath)) throw new FileNotFoundException("The driver setup file was not found.", infPath);
        var res = await ProcessHelper.RunAsync(PnputilPath, new[] { "/add-driver", infPath }, timeoutMs: 180000, ct: ct).ConfigureAwait(false);
        _log.Info($"pnputil /add-driver \"{Path.GetFileName(infPath)}\" exit {res.ExitCode}: {res.StdOut.Trim()} {res.StdErr.Trim()}");
        if (res.ExitCode != 0 && res.ExitCode != 3010)
            throw new InvalidOperationException("Windows could not add the driver package to its driver store.");
    }

    public async Task DeleteDriverAsync(string publishedName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(publishedName)) throw new InvalidOperationException("The published driver name is missing.");
        var res = await ProcessHelper.RunAsync(PnputilPath, new[] { "/delete-driver", publishedName, "/uninstall" }, timeoutMs: 120000, ct: ct).ConfigureAwait(false);
        _log.Info($"pnputil /delete-driver {publishedName} /uninstall exit {res.ExitCode}: {res.StdOut.Trim()} {res.StdErr.Trim()}");
        if (res.ExitCode != 0) throw new InvalidOperationException("The old driver package could not be removed.");
    }

    public async Task ExportDriverAsync(string publishedName, string targetFolder, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(publishedName)) throw new InvalidOperationException("The published driver name is missing.");
        Directory.CreateDirectory(targetFolder);
        var res = await ProcessHelper.RunAsync(PnputilPath, new[] { "/export-driver", publishedName, targetFolder }, timeoutMs: 120000, ct: ct).ConfigureAwait(false);
        _log.Info($"pnputil /export-driver {publishedName} exit {res.ExitCode}: {res.StdOut.Trim()} {res.StdErr.Trim()}");
        if (res.ExitCode != 0) throw new InvalidOperationException("The old driver could not be saved to the snapshot folder.");
    }
}

public sealed class NetworkProbe : INetworkProbe
{
    public async Task<bool> ProbeTcpAsync(string address, int port, int timeoutMs = 900, CancellationToken ct = default)
    {
        if (!IpAddressValidator.IsValid(address)) return false;
        try
        {
            using var client = new TcpClient();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeoutMs);
            await client.ConnectAsync(address, port, linked.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
        catch (SocketException) { return false; }
        catch (Exception) { return false; }
    }

    public bool IsInternetAvailable()
    {
        try { return NetworkInterface.GetIsNetworkAvailable(); }
        catch { return true; }
    }
}

public sealed class RegistryAddressReader : IRegistryAddressReader
{
    private readonly IPowerShellHost _host;
    public RegistryAddressReader(IPowerShellHost host) { _host = host; }

    public async Task<IReadOnlyList<string>> FindWsdCandidatesAsync(PrinterQueue queue, CancellationToken ct = default)
    {
        try
        {
            var data = await _host.InvokeAsync("wsd-registry.ps1", new { queueName = queue.Name, portName = queue.PortName }, 45000, ct).ConfigureAwait(false);
            var addresses = new List<string>();
            var fallback = new List<string>();
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("candidates", out var arr))
            {
                var items = arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray().ToList() : new List<JsonElement> { arr };
                foreach (var item in items)
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var addr = item.TryGetProperty("address", out var a) ? a.GetString() : null;
                    if (!IpAddressValidator.IsValid(addr)) continue;
                    var matched = item.TryGetProperty("matched", out var m) && m.ValueKind == JsonValueKind.True;
                    if (matched) { if (!addresses.Contains(addr!)) addresses.Add(addr!); }
                    else if (!fallback.Contains(addr!)) fallback.Add(addr!);
                }
            }
            // Low-confidence candidates are only accepted when there is exactly one candidate.
            if (addresses.Count == 0 && fallback.Count == 1) addresses.Add(fallback[0]);
            return addresses;
        }
        catch { return Array.Empty<string>(); }
    }
}
