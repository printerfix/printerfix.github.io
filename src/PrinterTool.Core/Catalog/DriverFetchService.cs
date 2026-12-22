using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PrinterTool.Core.Adapters;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Drivers;

public sealed class DriverFetchService : IDriverFetchService
{
    private readonly ISignatureVerifier _signature;
    private readonly ILogService _log;
    private readonly HttpMessageHandler? _handler;
    private const long MaxDownloadBytes = 500L * 1024 * 1024;
    private const long MaxExtractBytes = 2L * 1024 * 1024 * 1024;
    // Pinned 7-Zip Extra 25.01 x64 (third_party/7zip/7za.exe), used only for vendor self-extractors.
    private const string SevenZipSha256 = "574bb90d17732f3cc4145fd4ba12d8f29b9d63400881c0e6fe3110c88b0485de";

    public DriverFetchService(ISignatureVerifier signature, ILogService? log = null, HttpMessageHandler? handler = null)
    {
        _signature = signature; _log = log ?? new FileLogService(); _handler = handler;
    }

    public async Task<DriverCandidate> AcquireAsync(CatalogEntry entry, string deviceModel, IProgress<DriverDownloadProgress>? progress = null, CancellationToken ct = default)
    {
        var d = entry.Driver;
        if (!Uri.TryCreate(d.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !DriverCatalogService.AllowedPackageHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            throw new DriverValidationException("BadUrl", "The driver download did not finish safely.");
        if (d.SizeBytes <= 0 || d.SizeBytes > MaxDownloadBytes)
            throw new DriverValidationException("Size", "The driver download did not finish safely.");

        var workRoot = Path.Combine(Path.GetTempPath(), "PrinterTool", Guid.NewGuid().ToString("N"));
        var extractDir = Path.Combine(workRoot, "package");
        Directory.CreateDirectory(extractDir);
        try
        {
            var archivePath = Path.Combine(workRoot, d.Archive == "exe" ? "driver.exe" : "driver.zip");
            using var client = _handler == null
                ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) }
                : new HttpClient(_handler) { Timeout = TimeSpan.FromMinutes(10) };

            await DownloadAsync(client, uri, archivePath, d.SizeBytes, progress, ct).ConfigureAwait(false);

            progress?.Report(new DriverDownloadProgress { Stage = "Checking", BytesReceived = d.SizeBytes, TotalBytes = d.SizeBytes });
            var length = new FileInfo(archivePath).Length;
            if (length != d.SizeBytes)
                throw new DriverValidationException("Checksum", "The driver download did not finish safely.");
            await using (var fs = File.OpenRead(archivePath))
            {
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
                if (!hash.Equals(d.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new DriverValidationException("Checksum", "The driver download did not finish safely.");
            }

            progress?.Report(new DriverDownloadProgress { Stage = "Extracting", BytesReceived = d.SizeBytes, TotalBytes = d.SizeBytes });
            if (d.Archive == "zip") ExtractZipSafe(archivePath, extractDir);
            else ExtractWith7Zip(archivePath, extractDir);

            var infMatches = FindMatchingInfs(extractDir, d.InfName);
            if (infMatches.Count == 0)
                throw new DriverValidationException("InfNotFound", "The driver package does not contain the expected setup file.");
            if (infMatches.Count > 1)
                throw new DriverValidationException("InfAmbiguous", "The driver package contains more than one matching setup file.");
            var infPath = infMatches[0];
            var inf = InfParser.Parse(infPath);
            ExpandReferencedCabs(inf, extractDir, _log);
            var model = InfParser.ResolveModel(d.Model, deviceModel, inf.Models);
            if (string.IsNullOrWhiteSpace(model))
                throw new DriverValidationException("ModelNotFound", "The driver package does not list a matching driver for this printer model. Choose a driver folder instead.");
            var missing = InfParser.FindMissingRequiredFiles(inf, extractDir);
            if (missing.Count > 0)
            {
                _log.Error("Driver package is missing required files: " + string.Join(", ", missing.Take(8)));
                throw new DriverValidationException("Incomplete", "The driver package is incomplete.");
            }
            var sig = await _signature.VerifyAsync(infPath, entry.Brand, ct).ConfigureAwait(false);
            if (!sig.Valid)
                throw new DriverValidationException("Signature", "Windows cannot verify this driver package.");

            _log.Info($"Driver package {entry.Id} downloaded, verified, and extracted at {extractDir}.");
            return new DriverCandidate
            {
                Source = DriverSourceKind.Catalog,
                Brand = entry.Brand,
                DisplayName = d.DisplayName,
                Version = d.Version,
                DriverDateText = d.DriverDate,
                InfName = Path.GetFileName(infPath),
                InfPath = infPath,
                ModelName = model,
                Folder = extractDir,
                InstalledPath = infPath,
                NeedsDownload = false,
                SizeBytes = d.SizeBytes,
                CatalogEntry = entry,
                ShortSource = $"From the online driver list",
                FooterSource = $"{entry.Brand}, from the online driver list"
            };
        }
        finally
        {
            // The extracted package is kept while the app runs; archives and temp request files are removed.
            try { foreach (var f in Directory.EnumerateFiles(workRoot, "driver.*")) File.Delete(f); } catch { }
        }
    }

    private static async Task DownloadAsync(HttpClient client, Uri start, string target, long expectedSize, IProgress<DriverDownloadProgress>? progress, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromMinutes(10));
        var token = linked.Token;
        var current = start;
        for (var redirect = 0; redirect <= 5; redirect++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, current);
            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location != null)
            {
                var next = resp.Headers.Location.IsAbsoluteUri ? resp.Headers.Location : new Uri(current, resp.Headers.Location);
                if (next.Scheme != Uri.UriSchemeHttps || !DriverCatalogService.AllowedPackageHosts.Contains(next.Host, StringComparer.OrdinalIgnoreCase))
                    throw new DriverValidationException("Redirect", "The driver download did not finish safely.");
                current = next;
                continue;
            }
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? expectedSize;
            if (total > MaxDownloadBytes || total != expectedSize)
                throw new DriverValidationException("Size", "The driver download did not finish safely.");
            await using var input = await resp.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            var buffer = new byte[81920];
            long received = 0;
            var lastReport = 0L;
            int read;
            while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                received += read;
                if (received > expectedSize || received > MaxDownloadBytes)
                    throw new DriverValidationException("Size", "The driver download did not finish safely.");
                await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                if (received - lastReport >= 256 * 1024 || received == expectedSize)
                {
                    lastReport = received;
                    progress?.Report(new DriverDownloadProgress { Stage = "Downloading", BytesReceived = received, TotalBytes = expectedSize });
                }
            }
            return;
        }
        throw new DriverValidationException("Redirect", "The driver download did not finish safely.");
    }

    /// <summary>Unpacks vendor cabinets listed in [SourceDisksNames] next to the INF so pnputil can stage flat files.</summary>
    public static void ExpandReferencedCabs(InfInfo inf, string packageRoot, ILogService? log = null)
    {
        if (inf.PackageCabs.Count == 0) return;
        var expand = Path.Combine(Environment.SystemDirectory, "expand.exe");
        if (!File.Exists(expand)) return;
        var infDir = Path.GetDirectoryName(inf.InfPath) ?? packageRoot;
        foreach (var cab in inf.PackageCabs)
        {
            var cabPath = new[] { Path.Combine(infDir, cab), Path.Combine(packageRoot, Path.GetFileName(cab)) }.FirstOrDefault(File.Exists);
            if (cabPath == null) continue;
            try
            {
                var res = ProcessHelper.RunAsync(expand, new[] { "-F:*", cabPath, infDir }, timeoutMs: 120000).GetAwaiter().GetResult();
                if (res.ExitCode != 0) log?.Error($"Vendor cabinet {cab} could not be unpacked: {res.StdErr.Trim()}");
                else log?.Info($"Vendor cabinet {cab} unpacked for {inf.InfName}.");
            }
            catch (Exception ex) { log?.Error($"Vendor cabinet {cab} could not be unpacked.", ex); }
        }
    }

    public static void ExtractZipSafe(string archivePath, string destination)
    {
        Directory.CreateDirectory(destination);
        var fullDest = Path.GetFullPath(destination);
        if (!fullDest.EndsWith(Path.DirectorySeparatorChar)) fullDest += Path.DirectorySeparatorChar;
        long total = 0;
        var count = 0;
        using var zip = ZipFile.OpenRead(archivePath);
        foreach (var entry in zip.Entries)
        {
            if (++count > 10000) throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
            var name = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrEmpty(name) || name.EndsWith('/')) continue;
            ValidateEntryRelativePath(name);
            var dest = Path.GetFullPath(Path.Combine(fullDest, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!dest.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
            if (entry.Length > MaxExtractBytes || total + entry.Length > MaxExtractBytes)
                throw new DriverValidationException("Archive", "The driver package is too large to open safely.");
            total += entry.Length;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, true);
            if ((File.GetAttributes(dest) & FileAttributes.ReparsePoint) != 0)
                throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
        }
    }

    private static void ValidateEntryRelativePath(string name)
    {
        var normalized = name.Replace('\\', '/');
        if (string.IsNullOrEmpty(normalized)) return;
        if (normalized.StartsWith('/') || normalized.Contains(':') || Path.IsPathRooted(normalized)
            || normalized.Split('/').Any(s => s == ".."))
            throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
    }

    private static void ExtractWith7Zip(string archivePath, string destination)
    {
        var tool = Path.Combine(AppContext.BaseDirectory, "third_party", "7zip", "7za.exe");
        if (!File.Exists(tool))
            throw new DriverValidationException("Archive", "This driver package needs an unpacking tool that is not included. Choose a driver folder instead.");
        using (var fs = File.OpenRead(tool))
        {
            var hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            if (!hash.Equals(SevenZipSha256, StringComparison.OrdinalIgnoreCase))
                throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
        }
        // List first so a crafted package cannot write outside the destination directory.
        var list = ProcessHelper.RunAsync(tool, new[] { "l", "-slt", "-ba", archivePath }, timeoutMs: 60000).GetAwaiter().GetResult();
        if (list.ExitCode != 0) throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
        foreach (var raw in list.StdOut.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("Path = ", StringComparison.Ordinal)) continue;
            ValidateEntryRelativePath(line["Path = ".Length..].Trim());
        }
        var result = ProcessHelper.RunAsync(tool, new[] { "x", archivePath, "-o" + destination, "-y" }, timeoutMs: 300000).GetAwaiter().GetResult();
        if (result.ExitCode != 0) throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
        long total = 0;
        var count = 0;
        foreach (var path in Directory.EnumerateFileSystemEntries(destination, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
            if (Directory.Exists(path)) continue;
            if (++count > 10000) throw new DriverValidationException("Archive", "The driver package could not be opened safely.");
            total += new FileInfo(path).Length;
            if (total > MaxExtractBytes) throw new DriverValidationException("Archive", "The driver package is too large to open safely.");
        }
    }

    public static List<string> FindMatchingInfs(string extractDir, string infName)
    {
        var wanted = (infName ?? "").Replace('\\', '/').Trim().TrimStart('/');
        var hasDir = wanted.Contains('/');
        var regex = new Regex(InfParser.WildcardToRegex(hasDir ? wanted.Split('/').Last() : wanted), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var dirRegex = hasDir ? new Regex(InfParser.WildcardToRegex(wanted), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) : null;
        var matches = new List<string>();
        foreach (var file in Directory.EnumerateFiles(extractDir, "*.inf", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(extractDir, file).Replace('\\', '/');
            if (dirRegex != null)
            {
                if (dirRegex.IsMatch(rel)) matches.Add(file);
            }
            else if (regex.IsMatch(Path.GetFileName(file))) matches.Add(file);
        }
        return matches.OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
