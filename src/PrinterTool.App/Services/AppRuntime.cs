using System.IO;
using PrinterTool.App.Demo;
using PrinterTool.Core;
using PrinterTool.Core.Adapters;
using PrinterTool.Core.Drivers;
using PrinterTool.Core.Services;
using PrinterTool.Core.Tools;

namespace PrinterTool.App.Services;

/// <summary>
/// Owns the service graph for one run. Real mode talks to Windows through the embedded PowerShell
/// scripts and pnputil. Demo mode uses the same services with in-memory adapters.
/// </summary>
public sealed class AppRuntime
{
    public bool IsDemo { get; private init; }
    public ILogService Log { get; private init; } = null!;
    public IPrintManagementAdapter Windows { get; private init; } = null!;
    public IPnputilAdapter Pnputil { get; private init; } = null!;
    public ISnapshotService Snapshots { get; private init; } = null!;
    public IInventoryService Inventory { get; private init; } = null!;
    public IDriverCatalogService Catalog { get; private init; } = null!;
    public IDriverFetchService Fetch { get; private init; } = null!;
    public IManualDriverScanner? Manual { get; private init; }
    public FixPlanService Planner { get; private init; } = null!;
    public IFixService Fix { get; private init; } = null!;
    public IRollbackService Rollback { get; private init; } = null!;
    public INetworkProbe Probe { get; private init; } = null!;
    public IRegistryAddressReader WsdRegistry { get; private init; } = null!;
    public IToolNetworkService Tools { get; private init; } = null!;
    public DemoEnvironment? Demo { get; private init; }

    public string DataLabel => IsDemo ? "Demo data" : AppPaths.DataRoot;

    public static AppRuntime CreateReal()
    {
        AppPaths.EnsureCreated();
        var log = new FileLogService();
        var host = new PowerShellHost();
        var signature = new AuthenticodeVerifier(host);
        var windows = new PrintManagementAdapter(host);
        var pnputil = new PnputilAdapter(log);
        var snapshots = new SnapshotService(pnputil, log, restrictAcl: true);
        var catalog = new DriverCatalogService(log: log);
        var fetch = new DriverFetchService(signature, log);
        var manual = new ManualDriverScanner(signature, log);
        var probe = new NetworkProbe();
        return new AppRuntime
        {
            IsDemo = false,
            Log = log,
            Windows = windows,
            Pnputil = pnputil,
            Snapshots = snapshots,
            Inventory = new InventoryService(windows, snapshots, probe, catalog, log),
            Catalog = catalog,
            Fetch = fetch,
            Manual = manual,
            Planner = new FixPlanService(windows),
            Fix = new FixService(windows, pnputil, snapshots, fetch, log),
            Rollback = new RollbackService(windows, pnputil, snapshots, fetch, log),
            Probe = probe,
            WsdRegistry = new RegistryAddressReader(host),
            Tools = new NetworkToolService()
        };
    }

    public static AppRuntime CreateDemo()
    {
        var log = new FileLogService(Path.Combine(Path.GetTempPath(), "PrinterToolDemo", "logs"));
        var demo = new DemoEnvironment(log);
        return new AppRuntime
        {
            IsDemo = true,
            Log = log,
            Demo = demo,
            Windows = demo.Adapter,
            Pnputil = demo.Pnputil,
            Snapshots = demo.Snapshots,
            Inventory = new InventoryService(demo.Adapter, demo.Snapshots, demo.Probe, demo.Catalog, log),
            Catalog = demo.Catalog,
            Fetch = demo.Fetch,
            Manual = null,
            Planner = new FixPlanService(demo.Adapter),
            Fix = new FixService(demo.Adapter, demo.Pnputil, demo.Snapshots, demo.Fetch, log),
            Rollback = new RollbackService(demo.Adapter, demo.Pnputil, demo.Snapshots, demo.Fetch, log),
            Probe = demo.Probe,
            WsdRegistry = new EmptyWsdReader(),
            Tools = new DemoToolNetworkService()
        };
    }
}

internal sealed class EmptyWsdReader : IRegistryAddressReader
{
    public Task<IReadOnlyList<string>> FindWsdCandidatesAsync(PrinterTool.Core.Models.PrinterQueue queue, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
}
