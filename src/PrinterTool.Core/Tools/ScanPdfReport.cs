using System.Globalization;
using System.Text;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Tools;

/// <summary>
/// Writes a small plain-text PDF 1.4 report for a network scan. No third-party library is used.
/// The report uses the built-in Helvetica fonts and characters that the PDF base fonts can show.
/// </summary>
public static class ScanPdfReport
{
    public const double PageWidth = 595;
    public const double PageHeight = 842;

    private const double MarginX = 36;
    private const double FooterY = 28;
    private const double RowHeight = 16;
    private const double ColIp = 36, ColHost = 136, ColState = 262, ColPorts = 320, ColQueue = 448;
    private const int FirstPageRows = 41;
    private const int NextPageRows = 45;

    public static byte[] Build(NetworkScanResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new PdfWriter().Write(BuildPages(result), result.FinishedAt);
    }

    private static List<string> BuildPages(NetworkScanResult result)
    {
        var hosts = result.Hosts ?? new List<ScanHostResult>();
        var range = string.IsNullOrWhiteSpace(result.RangeText) ? "-" : result.RangeText.Trim();
        var finished = result.FinishedAt == default ? DateTimeOffset.Now : result.FinishedAt;
        var printerCount = hosts.Count(h => h.IsPrinter);

        var rows = hosts.Select(h => new[]
        {
            Fit(h.IpAddress, 18),
            Fit(h.HostName, 24),
            h.IsPrinter ? "Printer" : "Online",
            Fit(h.OpenPorts is { Count: > 0 } ? string.Join(", ", h.OpenPorts) : "", 26),
            Fit(h.QueueName, 22)
        }).ToList();

        var pages = new List<string>();
        if (rows.Count == 0)
        {
            var single = new StringBuilder();
            DrawFirstHeader(single, result, range, finished, 0, 0);
            single.Append(Text("F1", 9.5, MarginX, 708, "No devices answered on this range."));
            DrawFooter(single, 1, 1);
            pages.Add(single.ToString());
            return pages;
        }

        var pageCount = 1 + (int)Math.Ceiling(Math.Max(0, rows.Count - FirstPageRows) / (double)NextPageRows);
        var index = 0;
        for (var page = 0; page < pageCount; page++)
        {
            var sb = new StringBuilder();
            double y;
            if (page == 0)
            {
                DrawFirstHeader(sb, result, range, finished, hosts.Count, printerCount);
                y = 708;
            }
            else
            {
                sb.Append("0 g\n");
                sb.Append(Text("F2", 11, MarginX, 812, "PrinterTool network scan (continued)"));
                DrawTableHeader(sb, 782);
                y = 768;
            }

            var take = page == 0 ? Math.Min(FirstPageRows, rows.Count) : Math.Min(NextPageRows, rows.Count - index);
            for (var i = 0; i < take; i++, index++)
            {
                var row = rows[index];
                sb.Append(Text("F1", 9, ColIp, y, row[0]));
                sb.Append(Text("F1", 9, ColHost, y, row[1]));
                sb.Append(Text("F1", 9, ColState, y, row[2]));
                sb.Append(Text("F1", 9, ColPorts, y, row[3]));
                sb.Append(Text("F1", 9, ColQueue, y, row[4]));
                y -= RowHeight;
            }
            DrawFooter(sb, page + 1, pageCount);
            pages.Add(sb.ToString());
        }
        return pages;
    }

    private static void DrawFirstHeader(StringBuilder sb, NetworkScanResult result, string range, DateTimeOffset finished, int deviceCount, int printerCount)
    {
        var addresses = result.AddressCount > 0 ? result.AddressCount.ToString(CultureInfo.InvariantCulture) : "-";
        sb.Append("0 g\n");
        sb.Append(Text("F2", 17, MarginX, 792, "PrinterTool network scan"));
        sb.Append("0.25 g\n");
        sb.Append(Text("F1", 9.5, MarginX, 770, $"Range: {range}    Addresses: {addresses}"));
        var summary = $"Finished: {finished.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}    Devices found: {deviceCount}    Printers: {printerCount}";
        if (result.Cancelled)
        {
            var checkedCount = result.AddressCount > 0 ? Math.Clamp(result.ScannedCount, 0, result.AddressCount) : Math.Max(0, result.ScannedCount);
            summary += $"    Checked: {checkedCount.ToString(CultureInfo.InvariantCulture)} of {addresses} (stopped early)";
        }
        sb.Append(Text("F1", 9.5, MarginX, 755, summary));
        DrawTableHeader(sb, 722);
    }

    private static void DrawTableHeader(StringBuilder sb, double bandBottom)
    {
        sb.Append(FormattableString.Invariant($"0.93 g {MarginX} {bandBottom} {PageWidth - 2 * MarginX} 15 re f\n"));
        sb.Append("0.35 g\n");
        var baseline = bandBottom + 4.5;
        sb.Append(Text("F2", 8.5, ColIp, baseline, "IP ADDRESS"));
        sb.Append(Text("F2", 8.5, ColHost, baseline, "NAME"));
        sb.Append(Text("F2", 8.5, ColState, baseline, "STATE"));
        sb.Append(Text("F2", 8.5, ColPorts, baseline, "OPEN PORTS"));
        sb.Append(Text("F2", 8.5, ColQueue, baseline, "PRINTER QUEUE"));
        sb.Append("0 g\n");
    }

    private static void DrawFooter(StringBuilder sb, int page, int pageCount)
    {
        sb.Append("0.45 g\n");
        sb.Append(Text("F1", 8, MarginX, FooterY, "PrinterTool network scan"));
        var label = $"Page {page} of {pageCount}";
        sb.Append(Text("F1", 8, PageWidth - MarginX - label.Length * 4.0, FooterY, label));
        sb.Append("0 g\n");
    }

    private static string Text(string font, double size, double x, double y, string? text) =>
        string.Create(CultureInfo.InvariantCulture, $"BT /{font} {size:0.##} Tf 1 0 0 1 {x:0.##} {y:0.##} Tm ({Escape(text)}) Tj ET\n");

    private static string Escape(string? text)
    {
        var clean = Clean(text);
        return clean.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
    }

    private static string Fit(string? text, int maxChars)
    {
        var clean = Clean(text).Trim();
        if (clean.Length == 0) return "-";
        if (clean.Length <= maxChars) return clean;
        return clean[..Math.Max(1, maxChars - 3)].TrimEnd() + "...";
    }

    // Keep text inside the WinAnsi/base-font set so the PDF needs no embedded font.
    private static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '\n' or '\r' or '\t') sb.Append(' ');
            else if (ch is '–' or '—' or '−') sb.Append('-');
            else if (ch is '‘' or '’') sb.Append('\'');
            else if (ch is '“' or '”') sb.Append('"');
            else if (ch == '…') sb.Append("...");
            else if (ch is '•' or '·') sb.Append('-');
            else if (ch >= 32 && ch <= 126) sb.Append(ch);
            else if (ch >= 160 && ch <= 255) sb.Append(ch);
            else sb.Append('?');
        }
        return sb.ToString();
    }

    private sealed class PdfWriter
    {
        private static readonly byte[] BinaryMark = { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A };
        private readonly MemoryStream _buffer = new();

        public byte[] Write(List<string> pageContents, DateTimeOffset created)
        {
            // Object 1: catalog, 2: page tree, 3: document info, then a page and content pair per page, then the two fonts.
            var nextId = 4;
            var pageIds = new List<(int Page, int Content)>();
            foreach (var _ in pageContents)
            {
                pageIds.Add((nextId, nextId + 1));
                nextId += 2;
            }
            var fontRegularId = nextId;
            var fontBoldId = nextId + 1;

            var objects = new List<byte[]>
            {
                Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
                Ascii($"<< /Type /Pages /Kids [{string.Join(" ", pageIds.Select(p => $"{p.Page} 0 R"))}] /Count {pageIds.Count} >>"),
                Ascii($"<< /Title (PrinterTool network scan) /Producer (PrinterTool) /CreationDate ({PdfDate(created)}) >>")
            };
            for (var i = 0; i < pageContents.Count; i++)
            {
                var content = Encoding.Latin1.GetBytes(pageContents[i]);
                objects.Add(Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth.ToString("0.##", CultureInfo.InvariantCulture)} {PageHeight.ToString("0.##", CultureInfo.InvariantCulture)}] " +
                                  $"/Resources << /Font << /F1 {fontRegularId} 0 R /F2 {fontBoldId} 0 R >> >> /Contents {pageIds[i].Content} 0 R >>"));
                var stream = new byte[Encoding.Latin1.GetByteCount($"<< /Length {content.Length} >>\nstream\n") + content.Length + "\nendstream".Length];
                var head = Ascii($"<< /Length {content.Length} >>\nstream\n");
                Buffer.BlockCopy(head, 0, stream, 0, head.Length);
                Buffer.BlockCopy(content, 0, stream, head.Length, content.Length);
                var tail = Ascii("\nendstream");
                Buffer.BlockCopy(tail, 0, stream, head.Length + content.Length, tail.Length);
                objects.Add(stream);
            }
            objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
            objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));

            WriteRaw(Ascii("%PDF-1.4\n"));
            WriteRaw(BinaryMark);
            var offsets = new long[objects.Count + 1];
            for (var i = 0; i < objects.Count; i++)
            {
                offsets[i + 1] = _buffer.Position;
                WriteRaw(Ascii($"{i + 1} 0 obj\n"));
                WriteRaw(objects[i]);
                WriteRaw(Ascii("\nendobj\n"));
            }
            var xrefPosition = _buffer.Position;
            WriteRaw(Ascii($"xref\n0 {objects.Count + 1}\n"));
            WriteRaw(Ascii("0000000000 65535 f \n"));
            for (var i = 1; i <= objects.Count; i++)
                WriteRaw(Ascii($"{offsets[i]:0000000000} 00000 n \n"));
            WriteRaw(Ascii($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info 3 0 R >>\nstartxref\n{xrefPosition}\n%%EOF\n"));
            return _buffer.ToArray();
        }

        private static string PdfDate(DateTimeOffset value)
        {
            var local = value == default ? DateTimeOffset.Now : value;
            var offset = local.Offset;
            var sign = offset < TimeSpan.Zero ? "-" : "+";
            var abs = offset.Duration();
            var stamp = local.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            return string.Create(CultureInfo.InvariantCulture, $"D:{stamp}{sign}{abs.Hours:00}'{abs.Minutes:00}'");
        }

        private static byte[] Ascii(string text) => Encoding.Latin1.GetBytes(text);

        private void WriteRaw(byte[] bytes) => _buffer.Write(bytes, 0, bytes.Length);
    }
}
