using System.Net;
using System.Text.RegularExpressions;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Tools;

/// <summary>
/// Turns a network scan into a list of printers. A host counts as a printer when port 9100, 515,
/// or 631 is open. The printer's own IPP answer gives the name and model when it has one; the
/// host name and address are used when it does not.
/// </summary>
public static class PrinterDiscovery
{
    public static readonly (string Name, string Pattern)[] BrandPatterns =
    {
        ("HP", @"\bhp\b|hewlett[- ]packard|laserjet|officejet|pagewide|deskjet|envy"),
        ("Canon", @"canon|imagerunner|pixma|imageclass|maxify|i-?sensys|\blbp\b|selphy"),
        ("Kyocera", @"kyocera|taskalfa|ecosys"),
        ("Xerox", @"xerox|versalink|altalink|workcentre|phaser"),
        ("Brother", @"brother|\bhl-|\bmfc-|\bdcp-"),
        ("Epson", @"epson|workforce|ecotank"),
        ("Ricoh", @"ricoh|imagistics|lanier|savin"),
        ("Lexmark", @"lexmark"),
        ("Samsung", @"samsung|scx-|clx-"),
        ("Sharp", @"sharp"),
        ("Konica Minolta", @"konica|bizhub"),
        ("Dell", @"dell")
    };

    public static string DetectBrand(string? text)
    {
        var hay = (text ?? "").ToLowerInvariant();
        if (hay.Length == 0) return "Other";
        return BrandPatterns.FirstOrDefault(b => Regex.IsMatch(hay, b.Pattern, RegexOptions.IgnoreCase)).Name ?? "Other";
    }

    public static List<DiscoveredPrinter> FromScan(NetworkScanResult? scan, IReadOnlyDictionary<string, string>? installedByIp = null,
        Func<string, IppPrinterInfo?>? identify = null)
    {
        var list = new List<DiscoveredPrinter>();
        if (scan == null) return list;
        foreach (var host in scan.Hosts)
        {
            if (!host.IsPrinter) continue;
            var ip = (host.IpAddress ?? "").Trim();
            if (!IpAddressValidator.IsValid(ip)) continue;
            IppPrinterInfo? ipp = null;
            try { ipp = identify?.Invoke(ip); }
            catch { ipp = null; }
            string? queue = null;
            installedByIp?.TryGetValue(ip, out queue);
            if (string.IsNullOrWhiteSpace(queue)) queue = host.QueueName;
            list.Add(Create(ip, host.HostName, host.OpenPorts, ipp, queue));
        }
        return list
            .OrderBy(p => p.IsInstalled ? 1 : 0)
            .ThenBy(p => IpToNumber(p.IpAddress))
            .ThenBy(p => p.IpAddress, StringComparer.Ordinal)
            .ToList();
    }

    public static DiscoveredPrinter Create(string ipAddress, string? hostName, IEnumerable<int>? openPorts, IppPrinterInfo? ipp, string? installedQueueName)
    {
        var ip = (ipAddress ?? "").Trim();
        var host = Clean(hostName, 120);
        var model = Clean(ipp?.MakeAndModel, 90);
        var name = CleanName(ipp?.PrinterName, 80);
        if (name.Length == 0) name = CleanName(model, 80);
        if (name.Length == 0) name = CleanName(host, 80);
        if (name.Length == 0) name = $"Printer {ip}";

        var brand = model.Length > 0 ? DetectBrand($"{model} {name}") : DetectBrand($"{name} {host}");
        if (brand == "Other" && host.Length > 0) brand = DetectBrand(host);

        var ippOk = ipp?.Success == true && !string.IsNullOrWhiteSpace(ipp.IppUri);
        return new DiscoveredPrinter
        {
            IpAddress = ip,
            HostName = host,
            Name = name,
            Model = model,
            Brand = brand,
            IppSupported = ippOk,
            IppUri = ippOk ? ipp!.IppUri : "",
            OpenPorts = (openPorts ?? Enumerable.Empty<int>()).Distinct().OrderBy(p => p).ToList(),
            InstalledQueueName = Clean(installedQueueName, 120)
        };
    }

    /// <summary>The IPv4 host of an IPP port name such as http://192.168.1.60:631/ipp/print, or an empty string.</summary>
    public static string IppHostFromPortName(string? portName)
    {
        var m = Regex.Match(portName ?? "", @"^(?:https?|ipp)://((?:\d{1,3}\.){3}\d{1,3})", RegexOptions.IgnoreCase);
        return m.Success && IpAddressValidator.IsValid(m.Groups[1].Value) ? m.Groups[1].Value : "";
    }

    /// <summary>True when the address is part of the given IPv4 range, for example 192.168.1.0/24.</summary>
    public static bool IsInRange(IpRange range, string ipAddress) =>
        IPAddress.TryParse(ipAddress, out var address) && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
        && IpToNumber(ipAddress) >= range.Start && IpToNumber(ipAddress) <= range.End;

    public static uint IpToNumber(string ipAddress)
    {
        if (!IPAddress.TryParse(ipAddress, out var address)) return 0;
        var b = address.GetAddressBytes();
        if (b.Length != 4) return 0;
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }

    private static string CleanName(string? text, int maxLength)
    {
        var value = Clean(text, maxLength);
        if (value.Length == 0) return "";
        var sb = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value)
        {
            var c = ch is '\\' or '/' or ',' or ';' or '|' or ':' ? ' ' : ch;
            sb.Append(c);
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim().TrimEnd('.').Trim();
    }

    private static string Clean(string? text, int maxLength)
    {
        var raw = (text ?? "").Trim();
        if (raw.Length == 0) return "";
        var sb = new System.Text.StringBuilder(Math.Min(raw.Length, maxLength));
        var lastSpace = false;
        foreach (var ch in raw)
        {
            var c = char.IsControl(ch) ? ' ' : ch;
            if (c == ' ')
            {
                if (lastSpace) continue;
                lastSpace = true;
            }
            else lastSpace = false;
            sb.Append(c);
            if (sb.Length >= maxLength) break;
        }
        return sb.ToString().Trim();
    }
}
