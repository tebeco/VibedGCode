using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GCode.Simulation;

namespace GCode.Editor;

public partial class App : Application
{
    private StockModel? _initialModel;
    private GCodeProject? _initialProject;

    [STAThread]
    public static int Main(string[] args) =>
        EditorCommandLine.Run(args, (model, project) => AppBuilder.Configure(() => new App
            { _initialModel = model, _initialProject = project })
            .UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args));

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(_initialModel, _initialProject);
            _initialModel = null;
            _initialProject = null;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
