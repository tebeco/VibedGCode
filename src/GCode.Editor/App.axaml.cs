using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GCode.Simulation;

namespace GCode.Editor;

public partial class App : Application
{
    private StockModel? _initialModel;

    [STAThread]
    public static int Main(string[] args) =>
        EditorCommandLine.Run(args, model => AppBuilder.Configure(() => new App { _initialModel = model })
            .UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args));

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(_initialModel);
            _initialModel = null;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
