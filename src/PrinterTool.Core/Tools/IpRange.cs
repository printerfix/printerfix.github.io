using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PrinterTool.Core.Tools;

/// <summary>
/// An inclusive IPv4 address range for the network scanner. Supports one address, a short range
/// such as 192.168.1.1-254, a full range, and CIDR such as 192.168.1.0/24. The limit is 1024 addresses.
/// </summary>
public sealed class IpRange
{
    public const int MaxAddresses = 1024;
    public const string DefaultRange = "192.168.1.1-254";
    public const string FormatHint = "Use an IPv4 range, for example 192.168.1.1-254 or 192.168.1.0/24.";

    public uint Start { get; }
    public uint End { get; }

    private IpRange(uint start, uint end)
    {
        Start = start;
        End = end;
    }

    public int Count => (int)(End - Start + 1);
    public string StartText => ToText(Start);
    public string EndText => ToText(End);

    public string DisplayText
    {
        get
        {
            if (Start == End) return StartText;
            if ((Start >> 8) == (End >> 8))
                return string.Create(CultureInfo.InvariantCulture, $"{(Start >> 24) & 255}.{(Start >> 16) & 255}.{(Start >> 8) & 255}.{Start & 255}-{End & 255}");
            return $"{StartText}-{EndText}";
        }
    }

    public IEnumerable<IPAddress> Addresses()
    {
        for (var i = Start; ; i++)
        {
            yield return FromUInt(i);
            if (i == End) yield break;
        }
    }

    public static bool TryParse(string? text, out IpRange range, out string error)
    {
        range = null!;
        error = "";
        var input = (text ?? "").Trim();
        if (input.Length == 0)
        {
            error = $"Enter an address range, for example {DefaultRange}.";
            return false;
        }

        uint start, end;
        if (input.Contains('/'))
        {
            var parts = input.Split('/');
            if (parts.Length != 2 || !TryParseAddress(parts[0].Trim(), out var ip) || !TryParseNumber(parts[1].Trim(), out var prefix) || prefix > 32)
            {
                error = FormatHint;
                return false;
            }
            var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
            start = ip & mask;
            end = start | ~mask;
        }
        else if (input.Contains('-'))
        {
            var parts = input.Split('-');
            if (parts.Length != 2 || !TryParseAddress(parts[0].Trim(), out start))
            {
                error = FormatHint;
                return false;
            }
            var right = parts[1].Trim();
            if (right.Contains('.'))
            {
                if (!TryParseAddress(right, out end))
                {
                    error = FormatHint;
                    return false;
                }
            }
            else
            {
                if (!TryParseNumber(right, out var last) || last > 255)
                {
                    error = FormatHint;
                    return false;
                }
                end = (start & 0xFFFFFF00) | (uint)last;
            }
        }
        else
        {
            if (!TryParseAddress(input, out start))
            {
                error = FormatHint;
                return false;
            }
            end = start;
        }

        if (end < start)
        {
            error = "The last address must not be before the first address.";
            return false;
        }
        if ((ulong)end - start + 1 > MaxAddresses)
        {
            error = $"The range has more than {MaxAddresses} addresses. Use a smaller range, for example {DefaultRange}.";
            return false;
        }

        range = new IpRange(start, end);
        return true;
    }

    /// <summary>
    /// Returns the local IPv4 subnet as a range text. Large subnets are cut to the /24 around this PC.
    /// Returns null when no usable network adapter is found.
    /// </summary>
    public static string? SuggestLocalRange()
    {
        try
        {
            string? fallback = null;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var props = nic.GetIPProperties();
                var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                    var bytes = ua.Address.GetAddressBytes();
                    if (bytes[0] == 127 || (bytes[0] == 169 && bytes[1] == 254)) continue;
                    var ip = ToUInt(ua.Address);
                    var mask = ToUInt(ua.IPv4Mask);
                    var network = ip & mask;
                    var broadcast = network | ~mask;
                    if (broadcast <= network + 1) continue;
                    uint start = network + 1, end = broadcast - 1;
                    if ((ulong)end - start + 1 > MaxAddresses)
                    {
                        start = (ip & 0xFFFFFF00) | 1;
                        end = (ip & 0xFFFFFF00) | 254;
                    }
                    var text = new IpRange(start, end).DisplayText;
                    if (hasGateway) return text;
                    fallback ??= text;
                }
            }
            return fallback;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseAddress(string text, out uint value)
    {
        value = 0;
        var parts = text.Split('.');
        if (parts.Length != 4) return false;
        foreach (var part in parts)
        {
            if (!TryParseNumber(part, out var n) || n > 255) return false;
            value = (value << 8) | (uint)n;
        }
        return true;
    }

    private static bool TryParseNumber(string text, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text) || text.Length > 3) return false;
        foreach (var c in text) if (c < '0' || c > '9') return false;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static IPAddress FromUInt(uint value) => new(new[]
    {
        (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value
    });

    private static uint ToUInt(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }

    private static string ToText(uint value) =>
        string.Create(CultureInfo.InvariantCulture, $"{(value >> 24) & 255}.{(value >> 16) & 255}.{(value >> 8) & 255}.{value & 255}");
}
