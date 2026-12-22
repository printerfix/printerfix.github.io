using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace PrinterTool.Core.Tools;

/// <summary>
/// Reads the MAC address of an IPv4 host on the local network from the Windows ARP table.
/// The host is pinged first so Windows has a chance to fill its ARP cache.
/// </summary>
public static class MacAddressResolver
{
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] macAddr, ref uint physicalAddrLen);

    public static async Task<string?> ResolveAsync(string ipAddress, CancellationToken ct = default)
    {
        if (!IPAddress.TryParse((ipAddress ?? "").Trim(), out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return null;
        try
        {
            using var ping = new Ping();
            await ping.SendPingAsync(ip, 500).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // A failed ping does not stop the lookup. The ARP cache may still hold the entry.
        }
        try
        {
            return await Task.Run(() => SendArp(ip), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static string? SendArp(IPAddress ip)
    {
        try
        {
            var dest = BitConverter.ToUInt32(ip.GetAddressBytes(), 0);
            var mac = new byte[6];
            uint length = 6;
            var result = SendARP(dest, 0, mac, ref length);
            if (result != 0 || length != 6 || mac.All(b => b == 0)) return null;
            return WakeOnLan.FormatMac(mac);
        }
        catch
        {
            return null;
        }
    }
}
