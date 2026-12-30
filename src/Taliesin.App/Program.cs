using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Taliesin.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .UseWaylandWithFallback()
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);
}

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            // A file manager passes the double-clicked document as the first argument.
            desktop.MainWindow = new MainWindow { StartupPath = desktop.Args is [var path, ..] ? path : null };
        base.OnFrameworkInitializationCompleted();
    }
}
