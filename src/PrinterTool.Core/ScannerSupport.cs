using System.Text.RegularExpressions;
using PrinterTool.Core.Models;

namespace PrinterTool.Core;

/// <summary>
/// Detects multifunction (print/scan/copy) printers and matches installed Windows imaging devices to a queue.
/// The driver catalog holds print drivers only. Scanner drivers and scan software are separate vendor
/// packages, so PrinterTool reports them and leaves them alone.
/// </summary>
public static class ScannerSupport
{
    private static readonly Regex GenericMfp = new(
        @"(?i)\bMFP\b|multifunction|multi-function|all[- ]in[- ]one|\bAIO\b", RegexOptions.CultureInvariant);

    // Known print-only models whose family name looks like a multifunction family.
    private static readonly Regex PrintOnly = new(
        @"(?i)\bdeskjet\s+1112\b|\bofficejet\s+pro\s+82\d{2}\b|\bpixma\s+(ts\s*202|tr\s*150|g\s*1020|g\s*5020)\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex HpAio = new(
        @"(?i)\b(OfficeJet|DeskJet|ENVY|Smart\s*Tank|Photosmart)\b|\bLaserJet\b.*\bM\d{2,4}[A-Z]*F[A-Z]*\b", RegexOptions.CultureInvariant);

    private static readonly Regex CanonAio = new(
        @"(?i)\bimageRUNNER\b|\bimageCLASS\b.*\bMF\d|\bi-?SENSYS\s+MF\d|\bMAXIFY\s+(MB|GX)\d|\bPIXMA\s+(MG|MX|TS|TR|G)\w*",
        RegexOptions.CultureInvariant);

    private static readonly Regex KyoceraAio = new(
        @"(?i)\bTASKalfa\b|\bECOSYS\s+M[A-Z]?\d", RegexOptions.CultureInvariant);

    private static readonly Regex BrotherAio = new(
        @"(?i)\b(MFC|DCP)-[A-Z0-9]|\bHL-L(2390DW|2395DW|3295CDW|3290CDW)\b", RegexOptions.CultureInvariant);

    private static readonly Regex Chunk = new(@"[A-Za-z0-9]+", RegexOptions.CultureInvariant);
    private static readonly Regex TokenShape = new(@"^([A-Z]*)(\d+)([A-Z]*)$", RegexOptions.CultureInvariant);

    public static bool IsMultifunction(PrinterQueue queue) =>
        IsMultifunction(queue.Brand, queue.Model, queue.Name, queue.DriverName);

    public static bool IsMultifunction(string? brand, string? model, string? queueName = null, string? driverName = null)
    {
        var text = string.Join(" ", new[] { model, queueName, driverName }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (text.Length == 0) return false;
        if (GenericMfp.IsMatch(text)) return true;
        if (PrintOnly.IsMatch(text)) return false;
        var b = (brand ?? "").Trim();
        if (b.Equals("HP", StringComparison.OrdinalIgnoreCase)) return HpAio.IsMatch(text);
        if (b.Equals("Canon", StringComparison.OrdinalIgnoreCase)) return CanonAio.IsMatch(text);
        if (b.Equals("Kyocera", StringComparison.OrdinalIgnoreCase)) return KyoceraAio.IsMatch(text);
        if (b.Equals("Brother", StringComparison.OrdinalIgnoreCase)) return BrotherAio.IsMatch(text);
        return false;
    }

    /// <summary>Full sentence for the user when no installed scanner matches a multifunction printer.</summary>
    public static string ScanPackageHint(string? brand, string? model)
    {
        var b = (brand ?? "").Trim();
        var m = model ?? "";
        if (b.Equals("HP", StringComparison.OrdinalIgnoreCase))
            return "To scan, install HP Full Feature Software or HP Scan Software.";
        if (b.Equals("Canon", StringComparison.OrdinalIgnoreCase))
        {
            if (Regex.IsMatch(m, @"(?i)imageRUNNER|\biR[- ]?ADV\b", RegexOptions.CultureInvariant))
                return "To scan, install Canon Network ScanGear.";
            if (Regex.IsMatch(m, @"(?i)PIXMA|MAXIFY|\bTS\b|\bTR\b|\bMG\b|\bMB\b|\bGX\b", RegexOptions.CultureInvariant))
                return "To scan, install the Canon IJ Scan Utility.";
            if (Regex.IsMatch(m, @"(?i)imageCLASS|i-?SENSYS|\bMF\d", RegexOptions.CultureInvariant))
                return "To scan, install Canon MF Drivers with ScanGear MF and MF Scan Utility.";
            return "To scan, install the Canon full software package with ScanGear and the scan utility.";
        }
        if (b.Equals("Kyocera", StringComparison.OrdinalIgnoreCase))
            return "To scan, install the Kyocera TWAIN/WIA driver and Quick Scan.";
        if (b.Equals("Brother", StringComparison.OrdinalIgnoreCase))
            return "To scan, install the Brother Full Driver & Software Package.";
        return "To scan, install the full software package from the manufacturer.";
    }

    public static List<ScanDeviceInfo> Match(PrinterQueue queue, IEnumerable<ScanDeviceInfo> devices) =>
        queue.Multifunction
            ? Match(queue.Brand, queue.Model, queue.Name, queue.DriverName, devices)
            : new List<ScanDeviceInfo>();

    public static List<ScanDeviceInfo> Match(string? brand, string? model, string? queueName, string? driverName, IEnumerable<ScanDeviceInfo> devices)
    {
        var result = new List<ScanDeviceInfo>();
        var tokens = ModelTokens(model, queueName, driverName);
        if (tokens.Count == 0) return result;
        var b = (brand ?? "").Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices ?? Enumerable.Empty<ScanDeviceInfo>())
        {
            if (string.IsNullOrWhiteSpace(d.Name)) continue;
            var deviceTokens = ExtractTokens(d.Name);
            if (!deviceTokens.Any(dt => tokens.Any(mt => TokenMatches(mt, dt, b)))) continue;
            if (seen.Add(d.Name.Trim())) result.Add(d.Clone());
        }
        return result;
    }

    private static List<string> ModelTokens(string? model, string? queueName, string? driverName)
    {
        var tokens = new List<string>();
        void Take(string? source)
        {
            foreach (var t in ExtractTokens(source))
                if (!tokens.Contains(t, StringComparer.Ordinal)) tokens.Add(t);
        }
        Take(model);
        Take(queueName);
        Take(driverName);
        return tokens;
    }

    // Model-like chunks: at least two digits and at least three characters. This drops words,
    // page languages such as PCL6, and plain numbers.
    private static List<string> ExtractTokens(string? source)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(source)) return tokens;
        foreach (Match m in Chunk.Matches(source))
        {
            var raw = m.Value;
            if (raw.Length < 3 || raw.Length > 24) continue;
            var digits = 0;
            foreach (var c in raw) if (char.IsDigit(c)) digits++;
            if (digits < 2) continue;
            var norm = raw.ToUpperInvariant();
            if (!tokens.Contains(norm, StringComparer.Ordinal)) tokens.Add(norm);
        }
        return tokens;
    }

    // A queue token matches a device token when they are equal, or when they name the same family:
    // the same letters and compatible suffixes (M428F <-> M428FDW, MF750C <-> MF753CDW), with
    // series-name digit rules for HP and Canon (9015 <-> 9010 series, MF445 <-> MF440 series,
    // TS8320 <-> TS8300 series, MB5420 <-> MB5400 series).
    private static bool TokenMatches(string modelToken, string deviceToken, string brand)
    {
        if (modelToken.Equals(deviceToken, StringComparison.Ordinal)) return true;
        if (!TryShape(modelToken, out var ml, out var md, out var ms)) return false;
        if (!TryShape(deviceToken, out var dl, out var dd, out var ds)) return false;
        if (!ml.Equals(dl, StringComparison.Ordinal)) return false;
        if (!ms.StartsWith(ds, StringComparison.Ordinal) && !ds.StartsWith(ms, StringComparison.Ordinal)) return false;
        if (md.Equals(dd, StringComparison.Ordinal)) return true;
        if (md.Length != dd.Length || md.Length < 3) return false;
        var canon = brand.Equals("Canon", StringComparison.OrdinalIgnoreCase);
        var hp = brand.Equals("HP", StringComparison.OrdinalIgnoreCase);
        if ((canon || hp) && md[..^1].Equals(dd[..^1], StringComparison.Ordinal)) return true;
        if (canon && md.Length >= 4 && md[..^2].Equals(dd[..^2], StringComparison.Ordinal)
            && (md.EndsWith("00", StringComparison.Ordinal) || dd.EndsWith("00", StringComparison.Ordinal))) return true;
        return false;
    }

    private static bool TryShape(string token, out string letters, out string digits, out string suffix)
    {
        var m = TokenShape.Match(token);
        if (!m.Success) { letters = digits = suffix = ""; return false; }
        letters = m.Groups[1].Value;
        digits = m.Groups[2].Value;
        suffix = m.Groups[3].Value;
        return true;
    }
}
