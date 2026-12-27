using System.IO;
using System.Windows;

namespace VRCDebugger.Desktop;

public partial class App : System.Windows.Application
{
    public static bool SmokeTest { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // --smoke-test: used by the build to check that the window really opens.
        SmokeTest = e.Args.Contains("--smoke-test");
        DispatcherUnhandledException += (_, args) =>
        {
            if (SmokeTest)
            {
                Console.Error.WriteLine(args.Exception);
                Environment.Exit(1);
            }
            MessageBox.Show(args.Exception.Message, "VRC Debugger", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        base.OnStartup(e);

        // Usage: VRCDebugger [--config debugger_config.json]
        var i = Array.IndexOf(e.Args, "--config");
        var path = i >= 0 && i + 1 < e.Args.Length
            ? Path.GetFullPath(e.Args[i + 1])
            : Path.Combine(AppContext.BaseDirectory, "debugger_config.json");
        new MainWindow(path).Show();
    }
}
