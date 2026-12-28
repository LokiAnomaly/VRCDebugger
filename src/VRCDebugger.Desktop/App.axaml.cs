using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace VRCDebugger.Desktop;

public partial class App : Application
{
    public static bool SmokeTest { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // --smoke-test: used by the build to check that the window really opens.
            var args = desktop.Args ?? [];
            SmokeTest = args.Contains("--smoke-test");

            // Usage: VRCDebugger [--config debugger_config.json]
            var i = Array.IndexOf(args, "--config");
            var path = i >= 0 && i + 1 < args.Length
                ? Path.GetFullPath(args[i + 1])
                : Path.Combine(AppContext.BaseDirectory, "debugger_config.json");
            var window = new MainWindow(path);
            desktop.MainWindow = window;

            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                if (SmokeTest)
                {
                    Console.Error.WriteLine(e.Exception);
                    Environment.Exit(1);
                }
                window.ShowError(e.Exception.Message, retry: false);
                e.Handled = true;
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
