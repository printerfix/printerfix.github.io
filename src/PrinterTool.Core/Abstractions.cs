using PrinterTool.Core.Models;

namespace PrinterTool.Core;

public interface IPrintManagementAdapter
{
    Task<RawInventory> GetInventoryAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PrintJobInfo>> GetJobsAsync(string queueName, CancellationToken ct = default);
    Task<JobClearOutcome> CancelJobsAsync(string queueName, CancellationToken ct = default);
    Task ClearSpoolerAndQuarantineAsync(string quarantineFolder, CancellationToken ct = default);
    Task RemoveQueueAsync(string queueName, CancellationToken ct = default);
    Task AddQueueAsync(QueueAddSpec spec, CancellationToken ct = default);
    Task UpdateQueueAsync(QueueUpdateSpec spec, CancellationToken ct = default);
    Task<IReadOnlyList<string>> RestoreConfigurationAsync(string queueName, PrintConfiguration config, CancellationToken ct = default);
    Task AddTcpPortAsync(PortDetails port, CancellationToken ct = default);
    Task RemovePortAsync(string portName, CancellationToken ct = default);
    Task AddConnectionAsync(string sharePath, CancellationToken ct = default);
    Task<bool> QueueExistsAsync(string queueName, CancellationToken ct = default);
    Task<bool> PortExistsAsync(string portName, CancellationToken ct = default);
    Task<PortDetails?> GetPortDetailsAsync(string portName, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetQueuesUsingPortAsync(string portName, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetQueuesUsingDriverAsync(string driverName, CancellationToken ct = default);
    Task RegisterDriverAsync(string modelName, CancellationToken ct = default);
    Task<bool> DriverRegisteredAsync(string modelName, CancellationToken ct = default);
    Task PrintTestPageAsync(string queueName, CancellationToken ct = default);
    Task AddIppPrinterAsync(string queueName, string ippUrl, CancellationToken ct = default);
}

public sealed class QueueAddSpec
{
    public string Name { get; set; } = "";
    public string DriverName { get; set; } = "";
    public string PortName { get; set; } = "";
    public string ConnectionName { get; set; } = "";
    public string Comment { get; set; } = "";
    public string Location { get; set; } = "";
    public string ShareName { get; set; } = "";
    public bool Shared { get; set; }
    public bool Published { get; set; }
    public string PrintProcessor { get; set; } = "";
    public string DataType { get; set; } = "";
    public int? Priority { get; set; }
    public bool? KeepPrintedJobs { get; set; }
    public string StartTime { get; set; } = "";
    public string UntilTime { get; set; } = "";
    public string SeparatorFile { get; set; } = "";
    public string PermissionSddl { get; set; } = "";
}

public sealed class QueueUpdateSpec
{
    public string Name { get; set; } = "";
    public bool Shared { get; set; }
    public string ShareName { get; set; } = "";
    public bool Published { get; set; }
    public string Comment { get; set; } = "";
    public string Location { get; set; } = "";
    public string PrintProcessor { get; set; } = "";
    public string DataType { get; set; } = "";
    public int Priority { get; set; } = 1;
    public bool KeepPrintedJobs { get; set; }
    public string StartTime { get; set; } = "";
    public string UntilTime { get; set; } = "";
    public string SeparatorFile { get; set; } = "";
    public string PermissionSddl { get; set; } = "";
}

public interface IPnputilAdapter
{
    Task<IReadOnlyList<PublishedDriver>> EnumDriversAsync(CancellationToken ct = default);
    Task StageDriverAsync(string infPath, CancellationToken ct = default);
    Task DeleteDriverAsync(string publishedName, CancellationToken ct = default);
    Task ExportDriverAsync(string publishedName, string targetFolder, CancellationToken ct = default);
}

public sealed class PublishedDriver
{
    public string PublishedName { get; set; } = "";
    public string OriginalName { get; set; } = "";
    public string Provider { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string Version { get; set; } = "";
}

public interface INetworkProbe
{
    Task<bool> ProbeTcpAsync(string address, int port, int timeoutMs = 900, CancellationToken ct = default);
    bool IsInternetAvailable();
}

public interface IRegistryAddressReader
{
    Task<IReadOnlyList<string>> FindWsdCandidatesAsync(PrinterQueue queue, CancellationToken ct = default);
}

public interface ICommandRunner
{
    Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, string? workingDirectory = null, int timeoutMs = 120000, CancellationToken ct = default);
}

public sealed class CommandResult
{
    public int ExitCode { get; set; }
    public string StdOut { get; set; } = "";
    public string StdErr { get; set; } = "";
    public bool TimedOut { get; set; }
}

public interface IDriverCatalogService
{
    Catalog Catalog { get; }
    Task<Catalog> LoadAsync(CancellationToken ct = default);
    Task<CatalogUpdateResult> UpdateAsync(CancellationToken ct = default);
    CatalogEntry? Match(PrinterQueue queue);
    DriverCandidate? Resolve(PrinterQueue queue);

    // Matching for a printer that is not installed yet, using its detected brand, model, and name.
    CatalogEntry? MatchDevice(string brand, string modelText, string deviceName);
    DriverCandidate? ResolveDevice(string brand, string modelText, string deviceName);
}

public sealed class CatalogUpdateResult
{
    public bool Updated { get; set; }
    public string Message { get; set; } = "";
}

public interface IDriverFetchService
{
    Task<DriverCandidate> AcquireAsync(CatalogEntry entry, string deviceModel, IProgress<DriverDownloadProgress>? progress = null, CancellationToken ct = default);
}

public sealed class DriverDownloadProgress
{
    public long BytesReceived { get; set; }
    public long TotalBytes { get; set; }
    public string Stage { get; set; } = "";
}

public sealed class DriverValidationException : Exception
{
    public string Code { get; }
    public DriverValidationException(string code, string message) : base(message) { Code = code; }
}

public interface IManualDriverScanner
{
    Task<ManualDriverScanResult> ScanAsync(string folder, CancellationToken ct = default);
    Task<DriverCandidate> ValidateAsync(string infPath, string? modelName, string? requestedModel, bool acceptUnsigned, CancellationToken ct = default);
}

public sealed class ManualDriverScanResult
{
    public string Folder { get; set; } = "";
    public List<ManualInfCandidate> Files { get; set; } = new();
    public string Message { get; set; } = "";
}

public sealed class ManualInfCandidate
{
    public string InfPath { get; set; } = "";
    public string FileName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public List<string> Models { get; set; } = new();
    public bool SignatureValid { get; set; }
    public string SignatureMessage { get; set; } = "";
}
