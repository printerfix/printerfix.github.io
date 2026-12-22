using PrinterTool.Core.Adapters;
using PrinterTool.Core.Models;

namespace PrinterTool.Core.Drivers;

public sealed class ManualDriverScanner : IManualDriverScanner
{
    private readonly ISignatureVerifier _signature;
    private readonly ILogService _log;

    public ManualDriverScanner(ISignatureVerifier signature, ILogService? log = null)
    { _signature = signature; _log = log ?? new FileLogService(); }

    public async Task<ManualDriverScanResult> ScanAsync(string folder, CancellationToken ct = default)
    {
        var result = new ManualDriverScanResult { Folder = folder };
        if (!Directory.Exists(folder))
        {
            result.Message = "That folder was not found. Choose a different folder or use the saved driver.";
            return result;
        }
        var files = new List<string>();
        try
        {
            files.AddRange(Directory.EnumerateFiles(folder, "*.inf", SearchOption.TopDirectoryOnly));
            if (files.Count < 4)
                files.AddRange(Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Where(f => !files.Contains(f, StringComparer.OrdinalIgnoreCase)).Take(40));
        }
        catch (Exception ex)
        {
            _log.Error("Scanning the driver folder failed.", ex);
            result.Message = "PrinterTool could not read that folder. Choose a different folder or use the saved driver.";
            return result;
        }

        foreach (var infPath in files.Distinct(StringComparer.OrdinalIgnoreCase).Take(50))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var inf = InfParser.Parse(infPath);
                if (inf.Models.Count == 0) continue;
                if (!string.IsNullOrWhiteSpace(inf.ClassName) && !inf.ClassName.Contains("Printer", StringComparison.OrdinalIgnoreCase)) continue;
                var brand = InferBrand(inf);
                var sig = await _signature.VerifyAsync(infPath, brand, ct).ConfigureAwait(false);
                result.Files.Add(new ManualInfCandidate
                {
                    InfPath = infPath,
                    FileName = Path.GetFileName(infPath),
                    DisplayName = inf.Models.FirstOrDefault() ?? Path.GetFileNameWithoutExtension(infPath),
                    Models = inf.Models,
                    SignatureValid = sig.Valid,
                    SignatureMessage = sig.Valid ? "Signed driver package." : (string.IsNullOrWhiteSpace(sig.Message) ? "Windows cannot verify this driver package." : sig.Message)
                });
            }
            catch (Exception ex) { _log.Info($"Skipped {Path.GetFileName(infPath)} while scanning a folder: {ex.Message}"); }
        }
        result.Files = result.Files.OrderByDescending(f => f.SignatureValid).ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase).ToList();
        result.Message = result.Files.Count == 0
            ? "No printer driver file was found in this folder. Choose a different folder or use the saved driver."
            : "";
        return result;
    }

    public async Task<DriverCandidate> ValidateAsync(string infPath, string? modelName, string? requestedModel, bool acceptUnsigned, CancellationToken ct = default)
    {
        if (!File.Exists(infPath)) throw new DriverValidationException("Missing", "The driver file was not found.");
        var inf = InfParser.Parse(infPath);
        if (inf.Models.Count == 0) throw new DriverValidationException("ModelNotFound", "No printer driver was found in this file.");
        DriverFetchService.ExpandReferencedCabs(inf, Path.GetDirectoryName(infPath) ?? "", _log);
        string? model = null;
        if (!string.IsNullOrWhiteSpace(modelName)) model = inf.Models.FirstOrDefault(m => m.Equals(modelName, StringComparison.OrdinalIgnoreCase));
        if (model == null && !string.IsNullOrWhiteSpace(requestedModel))
            model = InfParser.ResolveModel(new CatalogModelSpec { Template = "${deviceModel}" }, requestedModel, inf.Models)
                    ?? inf.Models.FirstOrDefault(m => m.Contains(requestedModel!, StringComparison.OrdinalIgnoreCase));
        if (model == null && inf.Models.Count == 1) model = inf.Models[0];
        if (model == null) model = inf.Models[0];

        var brand = InferBrand(inf);
        var sig = await _signature.VerifyAsync(infPath, brand, ct).ConfigureAwait(false);
        if (!sig.Valid && !acceptUnsigned)
            throw new DriverValidationException("Signature", "Windows cannot verify this driver package.");

        if (string.IsNullOrWhiteSpace(inf.DriverVersion))
            throw new DriverValidationException("NoVersion", "This driver file does not have a readable version.");

        var folder = Path.GetDirectoryName(infPath) ?? "";
        var missing = InfParser.FindMissingRequiredFiles(inf, folder);
        if (missing.Count > 0)
            throw new DriverValidationException("Incomplete", "The driver package is incomplete.");

        return new DriverCandidate
        {
            Source = DriverSourceKind.Manual,
            Brand = brand == "Other" ? "Other" : brand,
            DisplayName = model,
            Version = inf.DriverVersion,
            DriverDateText = inf.DriverDateRaw,
            InfName = inf.InfName,
            ModelName = model,
            InfPath = infPath,
            Folder = folder,
            InstalledPath = infPath,
            NeedsDownload = false,
            ShortSource = $"Chosen folder: {folder}",
            FooterSource = $"{brand}, from the folder you chose"
        };
    }

    private static string InferBrand(InfInfo inf)
    {
        var text = $"{inf.Provider} {string.Join(" ", inf.Models.Take(5))}";
        foreach (var b in new[] { "HP", "Canon", "Kyocera", "Xerox", "Brother", "Epson", "Ricoh", "Lexmark", "Samsung", "Sharp" })
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(text, System.Text.RegularExpressions.Regex.Escape(b), System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return b;
            if (b == "HP" && System.Text.RegularExpressions.Regex.IsMatch(text, @"Hewlett[- ]Packard", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return b;
        }
        return "Other";
    }
}
