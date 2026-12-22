using System.Net;
using System.Text;
using PrinterTool.Core;
using PrinterTool.Core.Models;
using PrinterTool.Core.Tools;
using Xunit;

namespace PrinterTool.Core.Tests;

public class WakeOnLanTests
{
    [Theory]
    [InlineData("AA:BB:CC:DD:EE:FF")]
    [InlineData("aa-bb-cc-dd-ee-ff")]
    [InlineData("AABBCCDDEEFF")]
    [InlineData("aabb.ccdd.eeff")]
    [InlineData(" AA:BB:CC:DD:EE:FF ")]
    public void ParsesCommonMacFormats(string text)
    {
        Assert.True(WakeOnLan.TryParseMac(text, out var bytes));
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF }, bytes);
        Assert.Equal("AA:BB:CC:DD:EE:FF", WakeOnLan.FormatMac(bytes));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("AA:BB:CC:DD:EE")]
    [InlineData("AA:BB:CC:DD:EE:FF:00")]
    [InlineData("GG:BB:CC:DD:EE:FF")]
    [InlineData("hello")]
    public void RejectsBadMac(string? text)
    {
        Assert.False(WakeOnLan.TryParseMac(text, out _));
    }

    [Fact]
    public void BuildsSynValueThen16CopiesOfTheMac()
    {
        var packet = WakeOnLan.BuildMagicPacket("01:02:03:04:05:06");
        Assert.Equal(102, packet.Length);
        Assert.All(packet.Take(6), b => Assert.Equal(0xFF, b));
        var mac = new byte[] { 1, 2, 3, 4, 5, 6 };
        for (var rep = 0; rep < 16; rep++)
            Assert.Equal(mac, packet.Skip(6 + rep * 6).Take(6).ToArray());
    }

    [Fact]
    public void BuildMagicPacketThrowsForInvalidMac()
    {
        Assert.Throws<ArgumentException>(() => WakeOnLan.BuildMagicPacket("not-a-mac"));
    }

    [Theory]
    [InlineData("255.255.255.255")]
    [InlineData("192.168.1.255")]
    [InlineData("192.168.1.50")]
    public void AcceptsIpv4SendAddresses(string text)
    {
        Assert.True(WakeOnLan.TryValidateAddress(text, out var address, out var error));
        Assert.Equal(text, address);
        Assert.Equal("", error);
    }

    [Fact]
    public void EmptySendAddressDefaultsToBroadcast()
    {
        Assert.True(WakeOnLan.TryValidateAddress("", out var address, out _));
        Assert.Equal("255.255.255.255", address);
    }

    [Theory]
    [InlineData("printer.local")]
    [InlineData("192.168.1.999")]
    [InlineData("192.168.1")]
    [InlineData("10")]
    [InlineData("::1")]
    public void RejectsBadSendAddress(string text)
    {
        Assert.False(WakeOnLan.TryValidateAddress(text, out var address, out var error));
        Assert.Equal("", address);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public async Task SendAsyncRejectsBadMacWithoutSending()
    {
        var result = await WakeOnLan.SendAsync("bad-mac", "255.255.255.255");
        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public async Task SendAsyncRejectsBadAddressWithoutSending()
    {
        var result = await WakeOnLan.SendAsync("AA:BB:CC:DD:EE:FF", "not-an-address");
        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }
}

public class IpRangeTests
{
    [Fact]
    public void SingleAddressHasOneEntry()
    {
        Assert.True(IpRange.TryParse("192.168.1.42", out var range, out _));
        Assert.Equal(1, range.Count);
        Assert.Equal("192.168.1.42", range.DisplayText);
        Assert.Equal(new[] { "192.168.1.42" }, range.Addresses().Select(a => a.ToString()).ToArray());
    }

    [Fact]
    public void ShortRangeUsesTheLastOctet()
    {
        Assert.True(IpRange.TryParse("192.168.1.1-254", out var range, out _));
        Assert.Equal(254, range.Count);
        Assert.Equal("192.168.1.1", range.StartText);
        Assert.Equal("192.168.1.254", range.EndText);
        Assert.Equal("192.168.1.1-254", range.DisplayText);
        var list = range.Addresses().ToList();
        Assert.Equal("192.168.1.1", list[0].ToString());
        Assert.Equal("192.168.1.254", list[^1].ToString());
    }

    [Fact]
    public void FullRangeIsInclusive()
    {
        Assert.True(IpRange.TryParse("192.168.1.10-192.168.1.12", out var range, out _));
        Assert.Equal(3, range.Count);
        Assert.Equal("192.168.1.10-12", range.DisplayText);
        Assert.Equal(new[] { "192.168.1.10", "192.168.1.11", "192.168.1.12" }, range.Addresses().Select(a => a.ToString()).ToArray());
    }

    [Fact]
    public void CidrReturnsTheWholeBlock()
    {
        Assert.True(IpRange.TryParse("192.168.1.0/24", out var range, out _));
        Assert.Equal(256, range.Count);
        Assert.Equal("192.168.1.0", range.StartText);
        Assert.Equal("192.168.1.255", range.EndText);
        Assert.Equal("192.168.1.0-255", range.DisplayText);

        Assert.True(IpRange.TryParse("10.0.0.4/30", out var small, out _));
        Assert.Equal(4, small.Count);
        Assert.Equal("10.0.0.4", small.StartText);
        Assert.Equal("10.0.0.7", small.EndText);
    }

    [Fact]
    public void LimitIs1024Addresses()
    {
        Assert.True(IpRange.TryParse("10.0.0.0/22", out var range, out _));
        Assert.Equal(1024, range.Count);

        Assert.False(IpRange.TryParse("10.0.0.0/21", out _, out var cidrError));
        Assert.Contains("1024", cidrError);

        Assert.False(IpRange.TryParse("10.0.0.1-10.4.0.2", out _, out var rangeError));
        Assert.Contains("1024", rangeError);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("printer")]
    [InlineData("192.168.1.256")]
    [InlineData("192.168.1.1-999")]
    [InlineData("192.168.1.0/33")]
    [InlineData("192.168.1.1/24/8")]
    [InlineData("192.168.1.1-proxy")]
    [InlineData("192.168.1.1-192.168.1")]
    public void RejectsBadRanges(string text)
    {
        Assert.False(IpRange.TryParse(text, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void RejectsReversedRange()
    {
        Assert.False(IpRange.TryParse("192.168.1.10-192.168.1.5", out _, out var error));
        Assert.Contains("before", error);
    }

    [Fact]
    public void EmptyRangeAsksForARange()
    {
        Assert.False(IpRange.TryParse("  ", out _, out var error));
        Assert.Contains("range", error, StringComparison.OrdinalIgnoreCase);
    }
}

public class NetworkScannerTests
{
    private sealed class FakeProbe : IHostProbe
    {
        private readonly Dictionary<string, HostProbeResult> _map;
        public FakeProbe(Dictionary<string, HostProbeResult> map) => _map = map;

        public Task<HostProbeResult> ProbeAsync(IPAddress address, CancellationToken ct = default) =>
            Task.FromResult(_map.TryGetValue(address.ToString(), out var result) ? result : new HostProbeResult());
    }

    private sealed class BlockingProbe : IHostProbe
    {
        public async Task<HostProbeResult> ProbeAsync(IPAddress address, CancellationToken ct = default)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HostProbeResult();
        }
    }

    private sealed class FastThenBlockProbe : IHostProbe
    {
        public async Task<HostProbeResult> ProbeAsync(IPAddress address, CancellationToken ct = default)
        {
            if (address.ToString() == "192.168.1.1") return new HostProbeResult { PingOk = true, HostName = "first-host" };
            await Task.Delay(Timeout.Infinite, ct);
            return new HostProbeResult();
        }
    }

    private sealed class ListProgress : IProgress<ScanProgress>
    {
        private readonly List<ScanProgress> _items = new();
        public void Report(ScanProgress value) { lock (_items) _items.Add(value); }
        public List<ScanProgress> Snapshot() { lock (_items) return _items.ToList(); }
    }

    [Fact]
    public async Task FindsPrintersAndOnlineHostsSortedWithQueueMatches()
    {
        var map = new Dictionary<string, HostProbeResult>
        {
            ["192.168.1.10"] = new() { PingOk = true, OpenPorts = { 80 } },
            ["192.168.1.4"] = new() { PingOk = true, OpenPorts = { 9100, 631, 80 }, HostName = "canon.local." },
            ["192.168.1.7"] = new() { PingOk = false, OpenPorts = { 515 } },
            ["192.168.1.9"] = new() { PingOk = false }
        };
        var printers = new Dictionary<string, string> { ["192.168.1.4"] = "Office Canon" };
        var scanner = new NetworkScanner(new FakeProbe(map), maxConcurrency: 4);
        Assert.True(IpRange.TryParse("192.168.1.1-10", out var range, out _));
        var progress = new ListProgress();

        var result = await scanner.ScanAsync(range, printers, progress);

        Assert.False(result.Cancelled);
        Assert.Equal(10, result.AddressCount);
        Assert.Equal(10, result.ScannedCount);
        Assert.Equal("192.168.1.1-10", result.RangeText);
        Assert.Equal(new[] { "192.168.1.4", "192.168.1.7", "192.168.1.10" }, result.Hosts.Select(h => h.IpAddress).ToArray());
        Assert.Equal(2, result.PrinterCount);

        var canon = result.Hosts[0];
        Assert.True(canon.IsOnline);
        Assert.True(canon.IsPrinter);
        Assert.Equal("canon.local", canon.HostName);
        Assert.Equal("Office Canon", canon.QueueName);
        Assert.Equal(new[] { 80, 631, 9100 }, canon.OpenPorts.ToArray());

        var port515 = result.Hosts[1];
        Assert.True(port515.IsPrinter);
        Assert.Equal("", port515.QueueName);
        Assert.Equal("", port515.HostName);

        var onlineOnly = result.Hosts[2];
        Assert.False(onlineOnly.IsPrinter);
        Assert.Equal("", onlineOnly.QueueName);

        var reports = progress.Snapshot();
        Assert.Equal(10, reports.Count);
        Assert.Equal(10, reports[^1].Done);
        Assert.Equal(10, reports[^1].Total);
        Assert.True(result.FinishedAt >= result.StartedAt);
    }

    [Fact]
    public async Task UsesHostNameFromProbeAndClearsIpAsName()
    {
        Assert.True(IpRange.TryParse("10.0.0.1-2", out var range, out _));
        var map = new Dictionary<string, HostProbeResult>
        {
            ["10.0.0.1"] = new() { PingOk = true, HostName = "10.0.0.1" },
            ["10.0.0.2"] = new() { PingOk = true, HostName = "laserjet.lan" }
        };
        var scanner = new NetworkScanner(new FakeProbe(map), 2);
        var result = await scanner.ScanAsync(range);
        Assert.Equal("", result.Hosts[0].HostName);
        Assert.Equal("laserjet.lan", result.Hosts[1].HostName);
    }

    [Fact]
    public async Task ReturnsPartialCancelledResultWhenStopped()
    {
        Assert.True(IpRange.TryParse("192.168.1.1-20", out var range, out _));
        var scanner = new NetworkScanner(new BlockingProbe(), maxConcurrency: 2);
        using var cts = new CancellationTokenSource(100);

        var result = await scanner.ScanAsync(range, null, null, cts.Token);

        Assert.True(result.Cancelled);
        Assert.Empty(result.Hosts);
        Assert.Equal(20, result.AddressCount);
        Assert.Equal(0, result.ScannedCount);
    }

    [Fact]
    public async Task KeepsHostsFoundBeforeStopAndReportsCheckedCount()
    {
        Assert.True(IpRange.TryParse("192.168.1.1-20", out var range, out _));
        var scanner = new NetworkScanner(new FastThenBlockProbe(), maxConcurrency: 2);
        using var cts = new CancellationTokenSource(350);

        var result = await scanner.ScanAsync(range, null, null, cts.Token);

        Assert.True(result.Cancelled);
        var host = Assert.Single(result.Hosts);
        Assert.Equal("192.168.1.1", host.IpAddress);
        Assert.Equal("first-host", host.HostName);
        Assert.Equal(20, result.AddressCount);
        Assert.InRange(result.ScannedCount, 1, 19);
    }

    [Fact]
    public async Task IncludesPingSilentHostWithOnlyWebPort()
    {
        Assert.True(IpRange.TryParse("10.0.0.1-5", out var range, out _));
        var map = new Dictionary<string, HostProbeResult>
        {
            ["10.0.0.5"] = new() { PingOk = false, OpenPorts = { 80 }, HostName = "nas" }
        };
        var scanner = new NetworkScanner(new FakeProbe(map), 2);

        var result = await scanner.ScanAsync(range);

        var host = Assert.Single(result.Hosts);
        Assert.Equal("10.0.0.5", host.IpAddress);
        Assert.True(host.IsOnline);
        Assert.False(host.IsPrinter);
        Assert.Equal(new[] { 80 }, host.OpenPorts.ToArray());
        Assert.Equal(5, result.AddressCount);
        Assert.Equal(5, result.ScannedCount);
    }

    [Fact]
    public async Task ServiceRejectsInvalidRangeWithMessage()
    {
        var service = new NetworkToolService(new FakeProbe(new Dictionary<string, HostProbeResult>()), 4);
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => service.ScanAsync("not a range", new Dictionary<string, string>()));
        Assert.Contains("range", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ServiceScansThroughInjectedProbe()
    {
        var map = new Dictionary<string, HostProbeResult>
        {
            ["192.168.5.2"] = new() { PingOk = true, OpenPorts = { 9100 } }
        };
        var service = new NetworkToolService(new FakeProbe(map), 2);
        var result = await service.ScanAsync("192.168.5.1-3", new Dictionary<string, string> { ["192.168.5.2"] = "Queue" });
        Assert.Single(result.Hosts);
        Assert.Equal("Queue", result.Hosts[0].QueueName);
        Assert.True(result.Hosts[0].IsPrinter);
    }
}

public class ScanPdfReportTests
{
    private static NetworkScanResult Sample()
    {
        var result = new NetworkScanResult
        {
            RangeText = "192.168.1.1-254",
            AddressCount = 254,
            ScannedCount = 254,
            StartedAt = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.FromHours(1)),
            FinishedAt = new DateTimeOffset(2026, 12, 22, 9, 1, 30, TimeSpan.FromHours(1))
        };
        result.Hosts.Add(new ScanHostResult
        {
            IpAddress = "192.168.1.4", HostName = "printer (lab)", IsPrinter = true, IsOnline = true,
            OpenPorts = { 631, 9100 }, QueueName = "Office Canon iR-ADV"
        });
        result.Hosts.Add(new ScanHostResult
        {
            IpAddress = "192.168.1.9", HostName = "nas", IsOnline = true, OpenPorts = { 80, 443 }
        });
        return result;
    }

    private static int CountPages(string pdf) => pdf.Split("/Type /Page ").Length - 1;

    [Fact]
    public void BuildsValidPdfWithResults()
    {
        var text = Encoding.Latin1.GetString(ScanPdfReport.Build(Sample()));

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("%%EOF", text);
        Assert.Contains("xref", text);
        Assert.Contains("/Root 1 0 R", text);
        Assert.Contains("/Info 3 0 R", text);
        Assert.Contains("/BaseFont /Helvetica", text);
        Assert.Contains("/BaseFont /Helvetica-Bold", text);
        Assert.Contains("Page 1 of 1", text);
        Assert.Contains("Range: 192.168.1.1-254", text);
        Assert.Contains("Addresses: 254", text);
        Assert.DoesNotContain("stopped early", text);
        Assert.Contains("Finished: 2026-12-22 09:01", text);
        Assert.Contains("Devices found: 2", text);
        Assert.Contains("Printers: 1", text);
        Assert.Contains("192.168.1.4", text);
        Assert.Contains("printer \\(lab\\)", text);
        Assert.Contains("Office Canon iR-ADV", text);
        Assert.Contains("631, 9100", text);
        Assert.Contains("nas", text);
        Assert.Contains("80, 443", text);
        Assert.Equal(1, CountPages(text));
    }

    [Fact]
    public void XrefOffsetsPointToObjects()
    {
        var bytes = ScanPdfReport.Build(Sample());
        var text = Encoding.Latin1.GetString(bytes);
        var xrefStart = text.LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1;
        Assert.True(xrefStart > 0);
        var lines = text[(xrefStart + "xref\n".Length)..].Split('\n');
        var count = int.Parse(lines[0].Split(' ')[1]);
        for (var i = 1; i < count; i++)
        {
            var offset = int.Parse(lines[1 + i][..10]);
            Assert.StartsWith($"{i} 0 obj", text[offset..]);
        }
        var startxref = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + "startxref\n".Length)..].Split('\n')[0]);
        Assert.Equal(xrefStart, startxref);
    }

    [Fact]
    public void SplitsManyHostsAcrossPagesWithPageNumbers()
    {
        var result = new NetworkScanResult
        {
            RangeText = "10.0.0.1-90",
            AddressCount = 90,
            ScannedCount = 90,
            FinishedAt = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero)
        };
        for (var i = 1; i <= 90; i++)
            result.Hosts.Add(new ScanHostResult { IpAddress = $"10.0.0.{i}", HostName = $"host-{i}", IsOnline = true });

        var text = Encoding.Latin1.GetString(ScanPdfReport.Build(result));

        Assert.Equal(3, CountPages(text));
        Assert.Contains("Page 1 of 3", text);
        Assert.Contains("Page 2 of 3", text);
        Assert.Contains("Page 3 of 3", text);
        Assert.Contains("network scan \\(continued\\)", text);
        Assert.Contains("host-41", text);
        Assert.Contains("host-42", text);
        Assert.Contains("host-90", text);
        for (var i = 1; i <= 90; i++)
            Assert.Contains($"10.0.0.{i}", text);
    }

    [Fact]
    public void EmptyScanSaysNoDevicesAnswered()
    {
        var result = new NetworkScanResult
        {
            RangeText = "192.168.1.1-254",
            AddressCount = 254,
            ScannedCount = 30,
            Cancelled = true,
            FinishedAt = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero)
        };
        var text = Encoding.Latin1.GetString(ScanPdfReport.Build(result));
        Assert.Contains("No devices answered on this range.", text);
        Assert.Contains("Addresses: 254", text);
        Assert.Contains("Devices found: 0", text);
        Assert.Contains("Printers: 0", text);
        Assert.Contains("Checked: 30 of 254 \\(stopped early\\)", text);
        Assert.Contains("Page 1 of 1", text);
    }

    [Fact]
    public void EscapesParenthesesAndBackslashesAndMapsUnicode()
    {
        var result = new NetworkScanResult
        {
            RangeText = "192.168.1.1-2",
            AddressCount = 2,
            ScannedCount = 2,
            FinishedAt = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero)
        };
        result.Hosts.Add(new ScanHostResult { IpAddress = "192.168.1.1", HostName = "Drucker – Büro (Alt)", OpenPorts = { 80 } });
        result.Hosts.Add(new ScanHostResult { IpAddress = "192.168.1.2", HostName = "PC\\PRINT", OpenPorts = { 443 } });

        var text = Encoding.Latin1.GetString(ScanPdfReport.Build(result));

        Assert.Contains("Drucker - Büro \\(Alt\\)", text);
        Assert.Contains("PC\\\\PRINT", text);
        Assert.Contains("-", text);
    }

    [Fact]
    public void LongTextIsCutToFitColumns()
    {
        var result = new NetworkScanResult
        {
            RangeText = "192.168.1.1",
            AddressCount = 1,
            ScannedCount = 1,
            FinishedAt = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero)
        };
        result.Hosts.Add(new ScanHostResult
        {
            IpAddress = "192.168.1.1",
            HostName = "this-is-a-very-long-host-name-that-does-not-fit",
            QueueName = "A very long printer queue name for testing",
            IsPrinter = true,
            OpenPorts = { 80, 443, 515, 631, 9100 }
        });
        var text = Encoding.Latin1.GetString(ScanPdfReport.Build(result));
        Assert.Contains("this-is-a-very-long-h...", text);
        Assert.Contains("A very long printer...", text);
        Assert.Contains("80, 443, 515, 631, 9100", text);
    }
}
