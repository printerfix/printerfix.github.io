using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using PrinterTool.App.Services;

namespace PrinterTool.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private AppRuntime? _runtime;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var demo = e.Args.Any(a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));

        var mutexName = demo ? @"Local\PrinterTool-Demo" : @"Global\PrinterTool";
        _mutex = new Mutex(true, mutexName, out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show("PrinterTool is already open. Use the open window.", "PrinterTool", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        if (!demo)
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                if (!principal.IsInRole(WindowsBuiltInRole.Administrator))
                {
                    MessageBox.Show("PrinterTool needs administrator rights.\n\nClose PrinterTool, then right-click it and select \"Run as administrator\".", "PrinterTool", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(0);
                    return;
                }
            }
            catch
            {
                MessageBox.Show("PrinterTool could not check administrator rights. Close PrinterTool and run it as administrator.", "PrinterTool", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(0);
                return;
            }
        }

        DispatcherUnhandledException += OnUnhandledException;

        try
        {
            _runtime = demo ? AppRuntime.CreateDemo() : AppRuntime.CreateReal();
        }
        catch (Exception ex)
        {
            MessageBox.Show("PrinterTool could not start. " + ex.Message, "PrinterTool", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var window = new MainWindow(_runtime);
        MainWindow = window;
        window.Show();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try { _runtime?.Log.Error("Unhandled UI exception", e.Exception); } catch { }
        e.Handled = true;
        MessageBox.Show("PrinterTool hit an unexpected problem. The printer was not changed by this error. Details are in the log.", "PrinterTool", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _runtime?.Demo?.Cleanup(); } catch { }
        try { _mutex?.Dispose(); } catch { }
        base.OnExit(e);
    }
}
