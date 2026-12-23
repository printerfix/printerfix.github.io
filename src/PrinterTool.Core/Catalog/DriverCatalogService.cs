using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Drivers;

public sealed class DriverCatalogService : IDriverCatalogService
{
    private readonly string _catalogDir;
    private readonly string? _updateUrl;
    private readonly ILogService _log;
    private readonly HttpMessageHandler? _handler;
    private Catalog _catalog = new();
    private bool _loaded;

    public static readonly string[] AllowedPackageHosts =
    {
        "ftp.hp.com", "www.kyoceradocumentsolutions.us", "www.kyoceradocumentsolutions.eu",
        "www.kyoceradocumentsolutions.com", "downloads.kyocera.com", "download.brother.com"
    };

    public DriverCatalogService(string? catalogDir = null, string? updateUrl = null, ILogService? log = null, HttpMessageHandler? handler = null)
    {
        _catalogDir = catalogDir ?? AppPaths.CatalogDir;
        _updateUrl = updateUrl ?? Environment.GetEnvironmentVariable("PRINTERTOOL_CATALOG_URL");
        _log = log ?? new FileLogService();
        _handler = handler;
    }

    public Catalog Catalog => _catalog;
    private string CatalogFile => Path.Combine(_catalogDir, "drivers.json");
    private string SignatureFile => Path.Combine(_catalogDir, "drivers.json.sig");

    public async Task<Catalog> LoadAsync(CancellationToken ct = default)
    {
        if (_loaded) return _catalog;
        if (!File.Exists(CatalogFile)) throw new FileNotFoundException("The driver list is missing.", CatalogFile);
        var bytes = await File.ReadAllBytesAsync(CatalogFile, ct).ConfigureAwait(false);
        var sigText = await File.ReadAllTextAsync(SignatureFile, ct).ConfigureAwait(false);
        var sig = Convert.FromBase64String(sigText.Trim());
        if (!CatalogSignature.Verify(bytes, sig)) throw new InvalidDataException("Windows cannot verify the driver list. The saved list was not changed.");
        var catalog = ParseAndValidate(Encoding.UTF8.GetString(bytes));
        _catalog = catalog;
        _loaded = true;
        return catalog;
    }

    public static Catalog ParseAndValidate(string json)
    {
        Catalog? catalog;
        try { catalog = JsonSerializer.Deserialize<Catalog>(json, Json.Options); }
        catch (JsonException ex) { throw new InvalidDataException("The driver list has an invalid format.", ex); }
        if (catalog == null) throw new InvalidDataException("The driver list is empty.");
        if (catalog.SchemaVersion != 1) throw new InvalidDataException("The driver list uses an unsupported schema.");
        if (string.IsNullOrWhiteSpace(catalog.CatalogVersion)) throw new InvalidDataException("The driver list has no version.");
        if (catalog.Entries == null || catalog.Entries.Count == 0) throw new InvalidDataException("The driver list has no entries.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in catalog.Entries)
        {
            if (string.IsNullOrWhiteSpace(e.Id) || !ids.Add(e.Id)) throw new InvalidDataException("A driver list entry has a missing or duplicate id.");
            if (string.IsNullOrWhiteSpace(e.Brand) || !e.Arch.Equals("x64", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Driver list entry {e.Id} is not valid for this PC.");
            if (e.Windows == null || e.Windows.Count == 0) throw new InvalidDataException($"Driver list entry {e.Id} has no Windows versions.");
            var d = e.Driver ?? throw new InvalidDataException($"Driver list entry {e.Id} has no driver.");
            if (string.IsNullOrWhiteSpace(d.DisplayName) || string.IsNullOrWhiteSpace(d.Version) || string.IsNullOrWhiteSpace(d.InfName))
                throw new InvalidDataException($"Driver list entry {e.Id} is missing driver details.");
            if (!Uri.TryCreate(d.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !AllowedPackageHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException($"Driver list entry {e.Id} points to a host that is not allowed.");
            if (d.Sha256 == null || !Regex.IsMatch(d.Sha256, "^[0-9a-fA-F]{64}$"))
                throw new InvalidDataException($"Driver list entry {e.Id} has no valid SHA-256 checksum.");
            if (d.SizeBytes <= 0 || d.SizeBytes > 500L * 1024 * 1024)
                throw new InvalidDataException($"Driver list entry {e.Id} has an invalid package size.");
            if (d.Archive != "zip" && d.Archive != "exe")
                throw new InvalidDataException($"Driver list entry {e.Id} has an unsupported archive.");
            if (e.Match == null || string.IsNullOrWhiteSpace(e.Match.DriverNameRegex) || string.IsNullOrWhiteSpace(e.Match.ModelRegex))
                throw new InvalidDataException($"Driver list entry {e.Id} has no match rule.");
            try { _ = new Regex(e.Match.DriverNameRegex, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); _ = new Regex(e.Match.ModelRegex, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); }
            catch (ArgumentException) { throw new InvalidDataException($"Driver list entry {e.Id} has an invalid match rule."); }
            if (d.Model == null || (string.IsNullOrWhiteSpace(d.Model.Literal) && string.IsNullOrWhiteSpace(d.Model.Template)))
                throw new InvalidDataException($"Driver list entry {e.Id} has no driver model.");
        }
        return catalog;
    }

    public async Task<CatalogUpdateResult> UpdateAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_updateUrl))
            return new CatalogUpdateResult { Updated = false, Message = "No update source is configured. The saved driver list is still in use." };
        if (!Uri.TryCreate(_updateUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return new CatalogUpdateResult { Updated = false, Message = "The update address is not valid. The saved driver list is still in use." };
        try
        {
            using var client = _handler == null ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) } : new HttpClient(_handler) { Timeout = TimeSpan.FromSeconds(30) };
            var bytes = await client.GetByteArrayAsync(uri, ct).ConfigureAwait(false);
            var sigBytes = await client.GetByteArrayAsync(new Uri(uri + ".sig"), ct).ConfigureAwait(false);
            var sig = Convert.FromBase64String(Encoding.UTF8.GetString(sigBytes).Trim());
            if (!CatalogSignature.Verify(bytes, sig)) throw new InvalidDataException("Windows cannot verify the driver list.");
            var parsed = ParseAndValidate(Encoding.UTF8.GetString(bytes));
            try
            {
                Directory.CreateDirectory(_catalogDir);
                File.WriteAllBytes(CatalogFile, bytes);
                File.WriteAllText(SignatureFile, Convert.ToBase64String(sig), new UTF8Encoding(false));
            }
            catch (Exception ex) { _log.Error("The verified driver list could not be saved to disk; it stays active for this session.", ex); }
            _catalog = parsed;
            _loaded = true;
            _log.Info($"Driver list updated to {parsed.CatalogVersion}.");
            return new CatalogUpdateResult { Updated = true, Message = "Up to date. Checked just now." };
        }
        catch (Exception ex)
        {
            _log.Error("Driver list update failed.", ex);
            return new CatalogUpdateResult { Updated = false, Message = "The driver list could not be updated. The current list is still in use." };
        }
    }

    public static string OsFamilyName()
    {
        var v = Environment.OSVersion.Version;
        var product = Environment.GetEnvironmentVariable("PRINTERTOOL_OS_FAMILY");
        if (!string.IsNullOrWhiteSpace(product)) return product;
        if (v.Build >= 22000) return "11";
        if (v.Build >= 20348) return "server2022";
        if (v.Build >= 17763) return "10";
        return "server2019";
    }

    private static bool SupportsOs(CatalogEntry e)
    {
        var os = OsFamilyName();
        if (e.Windows.Any(w => w.Equals(os, StringComparison.OrdinalIgnoreCase))) return true;
        if (os == "server2022" && e.Windows.Any(w => w.Equals("10", StringComparison.OrdinalIgnoreCase) || w.Equals("server2019", StringComparison.OrdinalIgnoreCase))) return true;
        if (os == "10" && e.Windows.Any(w => w.Equals("server2019", StringComparison.OrdinalIgnoreCase) || w.Equals("server2022", StringComparison.OrdinalIgnoreCase))) return true;
        return false;
    }

    public CatalogEntry? Match(PrinterQueue queue)
    {
        if (_catalog.Entries.Count == 0) return null;
        var hay = $"{queue.DriverName} {queue.Driver.Manufacturer} {queue.Name} {queue.Model}";
        CatalogEntry? best = null;
        foreach (var entry in _catalog.Entries)
        {
            if (!SupportsOs(entry)) continue;
            if (!entry.Brand.Equals(queue.Brand, StringComparison.OrdinalIgnoreCase)) continue;
            if (entry.Match == null) continue;
            if (!string.IsNullOrWhiteSpace(entry.Match.RequiresDriverPageLanguage)
                && !queue.DriverName.Contains(entry.Match.RequiresDriverPageLanguage, StringComparison.OrdinalIgnoreCase)) continue;
            bool driverOk, modelOk;
            try
            {
                driverOk = Regex.IsMatch(hay, entry.Match.DriverNameRegex, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
                modelOk = Regex.IsMatch($"{queue.Model} {queue.Name}", entry.Match.ModelRegex, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
            }
            catch { continue; }
            if (!driverOk || !modelOk) continue;
            if (entry.Driver.Model?.Template != null && string.IsNullOrWhiteSpace(queue.Model)) continue;
            if (best == null || entry.Rank > best.Rank) best = entry;
        }
        return best;
    }

    public DriverCandidate? Resolve(PrinterQueue queue)
    {
        if (_loaded == false || _catalog.Entries.Count == 0) return null;
        var entry = Match(queue);
        if (entry == null) return null;
        var d = entry.Driver;
        var model = !string.IsNullOrWhiteSpace(d.Model.Literal)
            ? d.Model.Literal!
            : d.Model.Template!.Replace("${deviceModel}", queue.Model);
        var updated = _catalog.GeneratedAt == default ? "" : _catalog.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd");
        var installedVersion = queue.Driver.Version;
        var sameVersion = DriverVersions.Same(installedVersion, d.Version);
        var needsDownload = !sameVersion;
        var listName = needsDownload ? "online driver list" : "saved driver list";
        return new DriverCandidate
        {
            Source = DriverSourceKind.Catalog,
            Brand = d.DisplayName.StartsWith("HP", StringComparison.OrdinalIgnoreCase) ? "HP" : entry.Brand,
            DisplayName = d.DisplayName,
            Version = d.Version,
            DriverDateText = d.DriverDate,
            InfName = d.InfName,
            ModelName = model,
            InfPath = sameVersion ? queue.Driver.InfPath : "",
            InstalledPath = sameVersion ? queue.Driver.InfPath : "",
            NeedsDownload = needsDownload,
            SizeBytes = d.SizeBytes,
            CatalogEntry = entry,
            Catalog = _catalog,
            ShortSource = $"From the {listName} (updated {updated})".Trim(),
            FooterSource = $"{entry.Brand}, from the {listName} (updated {updated})".Trim()
        };
    }

    /// <summary>
    /// The model text that fills the ${deviceModel} template of a catalog entry. The printer's own
    /// model can include the brand ("Kyocera TASKalfa 3554ci") or the template suffix (" KX").
    /// </summary>
    public static string TemplateDeviceModel(CatalogEntry entry, string? modelText)
    {
        var model = (modelText ?? "").Trim();
        var template = entry.Driver?.Model?.Template ?? "";
        // A literal model ignores the device model, so the text is passed on unchanged.
        if (template.Length == 0) return model;
        var brand = (entry.Brand ?? "").Trim();
        if (brand.Length > 0 && model.StartsWith(brand + " ", StringComparison.OrdinalIgnoreCase))
            model = model[(brand.Length + 1)..].Trim();
        const string suffix = " KX";
        if (template.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && model.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            model = model[..^suffix.Length].Trim();
        return model;
    }

    public CatalogEntry? MatchDevice(string brand, string modelText, string deviceName) =>
        MatchDevice(_catalog, brand, modelText, deviceName);

    /// <summary>Finds the best catalog entry for a printer that is not installed yet.</summary>
    public static CatalogEntry? MatchDevice(Catalog catalog, string brand, string modelText, string deviceName)
    {
        if (catalog.Entries.Count == 0) return null;
        var b = string.IsNullOrWhiteSpace(brand) ? "Other" : brand.Trim();
        var model = (modelText ?? "").Trim();
        var name = (deviceName ?? "").Trim();
        var hay = $"{b} {model} {name}";
        CatalogEntry? best = null;
        foreach (var entry in catalog.Entries)
        {
            if (!SupportsOs(entry)) continue;
            if (!entry.Brand.Equals(b, StringComparison.OrdinalIgnoreCase)) continue;
            if (entry.Match == null || string.IsNullOrWhiteSpace(entry.Match.DriverNameRegex) || string.IsNullOrWhiteSpace(entry.Match.ModelRegex)) continue;
            if (!string.IsNullOrWhiteSpace(entry.Match.RequiresDriverPageLanguage)) continue;
            bool driverOk, modelOk;
            try
            {
                driverOk = Regex.IsMatch(hay, entry.Match.DriverNameRegex, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
                modelOk = Regex.IsMatch($"{model} {name}", entry.Match.ModelRegex, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
            }
            catch { continue; }
            if (!driverOk || !modelOk) continue;
            if (entry.Driver.Model?.Template != null && model.Length == 0) continue;
            if (best == null || entry.Rank > best.Rank) best = entry;
        }
        return best;
    }

    public DriverCandidate? ResolveDevice(string brand, string modelText, string deviceName)
    {
        if (!_loaded || _catalog.Entries.Count == 0) return null;
        var entry = MatchDevice(_catalog, brand, modelText, deviceName);
        if (entry == null) return null;
        var d = entry.Driver;
        var model = !string.IsNullOrWhiteSpace(d.Model.Literal)
            ? d.Model.Literal!.Trim()
            : d.Model.Template!.Replace("${deviceModel}", TemplateDeviceModel(entry, modelText), StringComparison.OrdinalIgnoreCase).Trim();
        if (string.IsNullOrWhiteSpace(model)) return null;
        var updated = _catalog.GeneratedAt == default ? "" : _catalog.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd");
        return new DriverCandidate
        {
            Source = DriverSourceKind.Catalog,
            Brand = d.DisplayName.StartsWith("HP", StringComparison.OrdinalIgnoreCase) ? "HP" : entry.Brand,
            DisplayName = d.DisplayName,
            Version = d.Version,
            DriverDateText = d.DriverDate,
            InfName = d.InfName,
            ModelName = model,
            InfPath = "",
            InstalledPath = "",
            NeedsDownload = true,
            SizeBytes = d.SizeBytes,
            CatalogEntry = entry,
            Catalog = _catalog,
            ShortSource = $"From the online driver list (updated {updated})".Trim(),
            FooterSource = $"{entry.Brand}, from the online driver list (updated {updated})".Trim()
        };
    }
}
