using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Tools;

/// <summary>
/// Asks a network printer for its name and model with one IPP Get-Printer-Attributes request.
/// IPP is a binary request over HTTP on port 631. Most network printers answer on /ipp/print,
/// /ipp/printer, or /. A printer that does not answer IPP is not an error: the caller falls back
/// to the address and host name from the scan.
/// </summary>
public sealed class IppProbe
{
    public const int DefaultPort = 631;
    public const int DefaultTimeoutMs = 1600;
    public static readonly string[] CandidatePaths = { "/ipp/print", "/ipp/printer", "/" };
    private static readonly string[] RequestedAttributes =
    {
        "printer-name", "printer-make-and-model", "printer-info", "printer-state", "printer-state-message"
    };

    private readonly HttpMessageHandler? _handler;
    private readonly int _timeoutMs;

    public IppProbe(HttpMessageHandler? handler = null, int timeoutMs = DefaultTimeoutMs)
    {
        _handler = handler;
        _timeoutMs = Math.Max(200, timeoutMs);
    }

    public async Task<IppPrinterInfo> ProbeAsync(string ipAddress, CancellationToken ct = default)
    {
        var ip = (ipAddress ?? "").Trim();
        if (!IpAddressValidator.IsValid(ip)) return new IppPrinterInfo();
        using var client = CreateClient();
        foreach (var path in CandidatePaths)
        {
            ct.ThrowIfCancellationRequested();
            var ippUri = $"ipp://{ip}:{DefaultPort}{path}";
            var httpUri = $"http://{ip}:{DefaultPort}{path}";
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, httpUri);
                request.Content = new ByteArrayContent(BuildGetPrinterAttributes(ippUri));
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) continue;
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                var info = ParseResponse(bytes, httpUri);
                if (info.Success) return info;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // This path did not answer IPP. Try the next common path.
            }
        }
        return new IppPrinterInfo();
    }

    private HttpClient CreateClient()
    {
        var client = _handler == null
            ? new HttpClient(new HttpClientHandler { UseProxy = false }, disposeHandler: true)
            : new HttpClient(_handler, disposeHandler: false);
        client.Timeout = TimeSpan.FromMilliseconds(_timeoutMs);
        return client;
    }

    /// <summary>Builds an IPP/1.1 Get-Printer-Attributes request for the printer URI.</summary>
    public static byte[] BuildGetPrinterAttributes(string printerUri)
    {
        var bytes = new List<byte>(200);
        bytes.Add(0x01); bytes.Add(0x01);                         // IPP version 1.1
        bytes.Add(0x00); bytes.Add(0x0B);                         // Get-Printer-Attributes
        bytes.Add(0x00); bytes.Add(0x00); bytes.Add(0x00); bytes.Add(0x01); // request id 1
        bytes.Add(0x01);                                          // operation-attributes-tag
        AddAttribute(bytes, 0x47, "attributes-charset", Encoding.ASCII.GetBytes("utf-8"));
        AddAttribute(bytes, 0x48, "attributes-natural-language", Encoding.ASCII.GetBytes("en"));
        AddAttribute(bytes, 0x45, "printer-uri", Encoding.UTF8.GetBytes(printerUri ?? ""));
        for (var i = 0; i < RequestedAttributes.Length; i++)
        {
            var value = Encoding.ASCII.GetBytes(RequestedAttributes[i]);
            if (i == 0) AddAttribute(bytes, 0x44, "requested-attributes", value);
            else AddAdditionalValue(bytes, 0x44, value);
        }
        bytes.Add(0x03);                                          // end-of-attributes-tag
        return bytes.ToArray();
    }

    private static void AddAttribute(List<byte> bytes, byte valueTag, string name, byte[] value)
    {
        bytes.Add(valueTag);
        WriteUInt16(bytes, name.Length);
        bytes.AddRange(Encoding.ASCII.GetBytes(name));
        WriteUInt16(bytes, value.Length);
        bytes.AddRange(value);
    }

    private static void AddAdditionalValue(List<byte> bytes, byte valueTag, byte[] value)
    {
        bytes.Add(valueTag);
        WriteUInt16(bytes, 0);
        WriteUInt16(bytes, value.Length);
        bytes.AddRange(value);
    }

    private static void WriteUInt16(List<byte> bytes, int value)
    {
        bytes.Add((byte)((value >> 8) & 0xFF));
        bytes.Add((byte)(value & 0xFF));
    }

    /// <summary>
    /// Reads the IPP response. Only a successful status (0x0000-0x00FF) counts. Group tags separate
    /// attributes; a value with no name belongs to the attribute before it and is ignored.
    /// </summary>
    public static IppPrinterInfo ParseResponse(byte[]? bytes, string ippUri)
    {
        var info = new IppPrinterInfo();
        if (bytes == null || bytes.Length < 10) return info;
        var status = (bytes[2] << 8) | bytes[3];
        if (status >= 0x0100) return info;

        var pos = 8;
        while (pos < bytes.Length)
        {
            var tag = bytes[pos++];
            if (tag == 0x03) break;                 // end-of-attributes-tag
            if (tag <= 0x05) continue;              // operation, job, printer, and unsupported group tags
            if (pos + 2 > bytes.Length) return info; // cut off in the middle of an attribute: not a valid answer
            var nameLen = (bytes[pos] << 8) | bytes[pos + 1];
            pos += 2;
            if (pos + nameLen + 2 > bytes.Length) return info;
            var name = Encoding.ASCII.GetString(bytes, pos, nameLen);
            pos += nameLen;
            var valueLen = (bytes[pos] << 8) | bytes[pos + 1];
            pos += 2;
            if (pos + valueLen > bytes.Length) return info;
            var valueStart = pos;
            pos += valueLen;
            if (nameLen == 0) continue;             // only the first value of each attribute is used

            string? text = null;
            switch (tag)
            {
                case 0x41: case 0x42: case 0x44: case 0x45: case 0x47: case 0x48:
                    text = Encoding.UTF8.GetString(bytes, valueStart, valueLen);
                    break;
                case 0x4A: case 0x4B:
                    text = ReadTextWithLanguage(bytes, valueStart, valueLen);
                    break;
                case 0x23:
                    if (name == "printer-state" && valueLen == 4)
                        info.State = (bytes[valueStart] << 24) | (bytes[valueStart + 1] << 16) | (bytes[valueStart + 2] << 8) | bytes[valueStart + 3];
                    break;
            }
            if (text == null) continue;
            switch (name)
            {
                case "printer-name":
                    if (info.PrinterName.Length == 0) info.PrinterName = Clean(text, 90);
                    break;
                case "printer-make-and-model":
                    if (info.MakeAndModel.Length == 0) info.MakeAndModel = Clean(text, 90);
                    break;
                case "printer-info":
                    if (info.PrinterInfo.Length == 0) info.PrinterInfo = Clean(text, 160);
                    break;
                case "printer-state-message":
                    if (info.StateMessage.Length == 0) info.StateMessage = Clean(text, 160);
                    break;
            }
        }
        info.Success = true;
        info.IppUri = ippUri ?? "";
        return info;
    }

    private static string? ReadTextWithLanguage(byte[] bytes, int start, int length)
    {
        // textWithLanguage / nameWithLanguage: language-length, language, text-length, text.
        if (length < 4) return null;
        var langLen = (bytes[start] << 8) | bytes[start + 1];
        var pos = start + 2 + langLen;
        if (pos + 2 > start + length) return null;
        var textLen = (bytes[pos] << 8) | bytes[pos + 1];
        pos += 2;
        if (pos + textLen > start + length) return null;
        return Encoding.UTF8.GetString(bytes, pos, textLen);
    }

    private static string Clean(string? text, int maxLength)
    {
        var raw = (text ?? "").Trim();
        if (raw.Length == 0) return "";
        var sb = new StringBuilder(Math.Min(raw.Length, maxLength));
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
