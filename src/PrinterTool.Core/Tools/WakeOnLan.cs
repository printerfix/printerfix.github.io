using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Tools;

/// <summary>
/// Builds and sends a Wake on LAN magic packet: six 0xFF bytes, then sixteen copies of the MAC address.
/// The packet goes to UDP ports 9 and 7 as a broadcast on the local network.
/// </summary>
public static class WakeOnLan
{
    public const string DefaultAddress = "255.255.255.255";
    public const string MacFormatHint = "Enter a MAC address with 12 hex digits, for example AA:BB:CC:DD:EE:FF.";
    public const string AddressFormatHint = "Enter an IPv4 send address, for example 255.255.255.255.";
    public static readonly int[] SendPorts = { 9, 7 };

    public static bool TryParseMac(string? text, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(text)) return false;
        var digits = new StringBuilder(12);
        foreach (var ch in text.Trim())
        {
            if (ch is ':' or '-' or '.' or ' ') continue;
            if (!Uri.IsHexDigit(ch)) return false;
            digits.Append(ch);
        }
        if (digits.Length != 12) return false;
        var result = new byte[6];
        for (var i = 0; i < 6; i++)
            result[i] = Convert.ToByte(digits.ToString(i * 2, 2), 16);
        bytes = result;
        return true;
    }

    public static string FormatMac(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 6) throw new ArgumentException("A MAC address has 6 bytes.", nameof(bytes));
        return string.Join(":", bytes.ToArray().Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }

    public static byte[] BuildMagicPacket(string macAddress)
    {
        if (!TryParseMac(macAddress, out var mac)) throw new ArgumentException(MacFormatHint, nameof(macAddress));
        return BuildPacket(mac);
    }

    public static bool TryValidateAddress(string? text, out string address, out string error)
    {
        address = string.IsNullOrWhiteSpace(text) ? DefaultAddress : text.Trim();
        error = "";
        if (address.Split('.').Length == 4 && IPAddress.TryParse(address, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork)
            return true;
        address = "";
        error = AddressFormatHint;
        return false;
    }

    public static async Task<WakeOnLanResult> SendAsync(string mac, string? address = null, CancellationToken ct = default)
    {
        if (!TryParseMac(mac, out var macBytes))
            return new WakeOnLanResult { Success = false, Message = MacFormatHint };
        if (!TryValidateAddress(address, out var target, out var addressError))
            return new WakeOnLanResult { Success = false, Message = addressError };

        var formatted = FormatMac(macBytes);
        var packet = BuildPacket(macBytes);
        var ip = IPAddress.Parse(target);
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            var sent = 0;
            foreach (var port in SendPorts)
            {
                try
                {
                    await udp.SendAsync(packet, new IPEndPoint(ip, port), ct).ConfigureAwait(false);
                    sent++;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { /* Port 7 is optional when port 9 worked. */ }
            }
            if (sent == 0)
            {
                return new WakeOnLanResult
                {
                    Success = false,
                    MacAddress = formatted,
                    Address = target,
                    Message = $"Windows could not send the wake packet through {target}. Check the network connection and the send address."
                };
            }
            return new WakeOnLanResult
            {
                Success = true,
                MacAddress = formatted,
                Address = target,
                Message = $"Wake packet sent to {formatted} through {target}."
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return new WakeOnLanResult
            {
                Success = false,
                MacAddress = formatted,
                Address = target,
                Message = $"Windows could not send the wake packet through {target}. Check the network connection and the send address."
            };
        }
    }

    private static byte[] BuildPacket(byte[] mac)
    {
        var packet = new byte[6 + 16 * 6];
        for (var i = 0; i < 6; i++) packet[i] = 0xFF;
        for (var rep = 0; rep < 16; rep++)
            Buffer.BlockCopy(mac, 0, packet, 6 + rep * 6, 6);
        return packet;
    }
}
