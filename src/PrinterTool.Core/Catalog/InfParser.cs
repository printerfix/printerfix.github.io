using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using PrinterTool.Core.Models;

namespace PrinterTool.Core.Drivers;

public sealed class InfInfo
{
    public string InfPath { get; set; } = "";
    public string InfName { get; set; } = "";
    public string Provider { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string DriverVersion { get; set; } = "";
    public DateTime? DriverDate { get; set; }
    public string DriverDateRaw { get; set; } = "";
    public List<string> Models { get; set; } = new();
    public List<string> RequiredFiles { get; set; } = new();
    public List<string> CatalogFiles { get; set; } = new();
    public List<string> PackageCabs { get; set; } = new();
}

public static class InfParser
{
    private static readonly string[] DateFormats =
    {
        "MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy", "yyyy-MM-dd", "yyyy/MM/dd", "dd-MM-yyyy"
    };

    public static InfInfo Parse(string infPath)
    {
        if (!File.Exists(infPath)) throw new FileNotFoundException("The driver file was not found.", infPath);
        return ParseText(File.ReadAllText(infPath, Encoding.UTF8), infPath);
    }

    public static InfInfo ParseText(string text, string infPath = "")
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = StripComment(raw).Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = line[1..^1].Trim();
                if (!sections.ContainsKey(current)) sections[current] = new List<string>();
                continue;
            }
            if (current != null) sections[current].Add(line);
        }

        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, lines) in sections)
        {
            if (!name.Equals("Strings", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Strings.", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var line in lines)
            {
                var idx = line.IndexOf('=');
                if (idx <= 0) continue;
                var key = line[..idx].Trim();
                var value = Unquote(line[(idx + 1)..].Trim());
                if (key.Length > 0) strings[key] = value;
            }
        }

        string Resolve(string value)
        {
            var v = Unquote(value.Trim());
            if (v.StartsWith('%') && v.EndsWith('%') && v.Length > 2)
            {
                var key = v[1..^1];
                return strings.TryGetValue(key, out var resolved) ? resolved : v;
            }
            return v;
        }

        var info = new InfInfo { InfPath = infPath, InfName = string.IsNullOrEmpty(infPath) ? "" : Path.GetFileName(infPath) };

        foreach (var line in AllLines(sections))
        {
            var m = Regex.Match(line, @"^DriverVer\s*=\s*([^,]+),\s*([^,\s]+)", RegexOptions.IgnoreCase);
            if (m.Success && info.DriverVersion.Length == 0)
            {
                info.DriverDateRaw = m.Groups[1].Value.Trim();
                info.DriverVersion = m.Groups[2].Value.Trim();
                if (DateTime.TryParseExact(info.DriverDateRaw, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    info.DriverDate = d;
            }
            var p = Regex.Match(line, @"^Provider\s*=\s*(.+)$", RegexOptions.IgnoreCase);
            if (p.Success && info.Provider.Length == 0) info.Provider = Resolve(p.Groups[1].Value);
            var c = Regex.Match(line, @"^Class\s*=\s*(.+)$", RegexOptions.IgnoreCase);
            if (c.Success && info.ClassName.Length == 0) info.ClassName = Resolve(c.Groups[1].Value);
            var cat = Regex.Match(line, @"^CatalogFile(\.\w+)?\s*=\s*(.+)$", RegexOptions.IgnoreCase);
            if (cat.Success)
            {
                var f = Unquote(cat.Groups[2].Value.Trim());
                if (f.Length > 0 && !info.CatalogFiles.Contains(f, StringComparer.OrdinalIgnoreCase)) info.CatalogFiles.Add(f);
            }
        }

        // Models come from model sections referenced by [Manufacturer].
        var modelSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, lines) in sections)
        {
            if (!name.Equals("Manufacturer", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var line in lines)
            {
                var idx = line.IndexOf('=');
                if (idx <= 0) continue;
                var rhs = line[(idx + 1)..].Trim();
                var baseName = rhs.Split(',')[0].Trim();
                if (baseName.Length > 0) modelSections.Add(baseName);
            }
        }

        var models = new List<string>();
        foreach (var (name, lines) in sections)
        {
            var isModelSection = modelSections.Any(b => name.Equals(b, StringComparison.OrdinalIgnoreCase) || name.StartsWith(b + ".", StringComparison.OrdinalIgnoreCase));
            if (!isModelSection) continue;
            foreach (var line in lines)
            {
                var idx = line.IndexOf('=');
                if (idx <= 0) continue;
                var lhs = line[..idx].Trim();
                if (lhs.StartsWith("ExcludeFromSelect", StringComparison.OrdinalIgnoreCase)) continue;
                var model = Resolve(lhs);
                if (model.StartsWith('%')) continue;
                if (model.Length > 0 && !models.Contains(model, StringComparer.OrdinalIgnoreCase)) models.Add(model);
            }
        }
        info.Models = models;

        // Vendor cabinets referenced by [SourceDisksNames].
        foreach (var (name, lines) in sections)
        {
            if (!name.StartsWith("SourceDisksNames", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var line in lines)
            {
                foreach (Match cab in Regex.Matches(line, @"(?i)([^,\s]+\.cab)"))
                {
                    var f = Unquote(cab.Groups[1].Value.Trim());
                    if (f.Length > 0 && !info.PackageCabs.Contains(f, StringComparer.OrdinalIgnoreCase)) info.PackageCabs.Add(f);
                }
            }
        }

        // Files that the package says it ships.
        var req = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, lines) in sections)
        {
            if (!name.StartsWith("SourceDisksFiles", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var line in lines)
            {
                var idx = line.IndexOf('=');
                if (idx <= 0) continue;
                var rhsParts = line[(idx + 1)..].Split(',');
                // Files with their own destination folder are optional utilities or localized extras.
                if (rhsParts.Length >= 2 && !string.IsNullOrWhiteSpace(rhsParts[1])) continue;
                var file = Unquote(line[..idx].Trim());
                if (file.Length > 0) req.Add(file);
            }
        }
        foreach (var catFile in info.CatalogFiles) req.Add(catFile);
        info.RequiredFiles = req.ToList();
        return info;
    }

    private static readonly HashSet<string> InboxDriverFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "unidrv.dll", "unidrv.hlp", "unidrvui.dll", "unidrvui.hlp", "pscript.dll", "pscript.hlp", "pscriptui.dll",
        "pscrptfe.dll", "pscrptui.dll", "mxdwdrv.dll", "ntprint.dll", "ntprint.inf", "printui.dll", "sti.dll",
        "usbmon.dll", "tcpmon.dll", "wsdmon.dll", "winsplp.dll", "winprint.dll", "filterpipelineprintproc.dll"
    };

    public static List<string> FindMissingRequiredFiles(InfInfo info, string packageRoot)
    {
        var missing = new List<string>();
        if (!Directory.Exists(packageRoot)) return new List<string> { "package folder" };
        var files = Directory.EnumerateFiles(packageRoot, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Where(n => n != null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hasVendorCab = info.PackageCabs.Any(c => files.Contains(Path.GetFileName(c)));
        var infDir = Path.GetDirectoryName(info.InfPath) ?? packageRoot;
        foreach (var rel in info.RequiredFiles)
        {
            var name = Path.GetFileName(rel.Replace('/', '\\'));
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (files.Contains(name)) continue;
            if (InboxDriverFiles.Contains(name)) continue;
            var compressed = CompressedName(name);
            if (compressed != null && files.Contains(compressed)) continue;
            if (hasVendorCab) continue;
            // Some packages list files with different casing or in subfolders.
            if (File.Exists(Path.Combine(infDir, rel))) continue;
            missing.Add(rel);
        }
        return missing;
    }

    private static string? CompressedName(string name)
    {
        var ext = Path.GetExtension(name);
        if (ext.Length < 2) return null;
        return Path.GetFileNameWithoutExtension(name) + "." + ext[1..^1] + "_";
    }

    public static string? ResolveModel(CatalogModelSpec spec, string deviceModel, IReadOnlyList<string> models)
    {
        string? wanted = null;
        if (!string.IsNullOrWhiteSpace(spec.Literal)) wanted = spec.Literal!.Trim();
        else if (!string.IsNullOrWhiteSpace(spec.Template))
        {
            var device = string.IsNullOrWhiteSpace(deviceModel) ? "" : deviceModel.Trim();
            if (device.Length == 0) return null;
            wanted = spec.Template!.Replace("${deviceModel}", device, StringComparison.OrdinalIgnoreCase).Trim();
        }
        if (string.IsNullOrWhiteSpace(wanted)) return null;
        if (models.Count == 0) return null;
        var exact = models.FirstOrDefault(m => m.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;
        // INF models sometimes append a language or driver suffix in brackets.
        return models.FirstOrDefault(m => m.StartsWith(wanted + " ", StringComparison.OrdinalIgnoreCase));
    }

    public static string WildcardToRegex(string wildcard)
    {
        var w = wildcard.Trim();
        var sb = new System.Text.StringBuilder("^");
        for (var i = 0; i < w.Length; i++)
        {
            var c = w[i];
            if (c == '*') sb.Append(".*");
            else if (c == '?') sb.Append('.');
            else if (c == '#' && i + 2 < w.Length && w[i + 1] == '#' && w[i + 2] == '#')
            {
                sb.Append("\\d{3}");
                i += 2;
            }
            else sb.Append(Regex.Escape(c.ToString()));
        }
        sb.Append('$');
        return sb.ToString();
    }

    private static IEnumerable<string> AllLines(Dictionary<string, List<string>> sections) => sections.Values.SelectMany(v => v);

    private static string StripComment(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') inQuotes = !inQuotes;
            else if (line[i] == ';' && !inQuotes) return line[..i];
        }
        return line;
    }

    private static string Unquote(string value)
    {
        var v = value.Trim();
        if (v.Length >= 2 && v[0] == '"' && v[^1] == '"') return v[1..^1];
        return v;
    }
}
