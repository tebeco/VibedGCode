using Avalonia.Controls;
using GCode.Editor.Features.Documents;
using GCode.Simulation;

namespace GCode.Editor;

public partial class MainWindow : Window
{
    public MainWindow() : this(null) { }

    public MainWindow(StockModel? initialModel, GCodeProject? initialProject = null)
    {
        InitializeComponent();
        var dialogs = new DocumentDialogs(this);
        DataContext = new WorkspaceViewModel(dialogs, dialogs.OpenStockAsync, initialModel, initialProject);
    }
}
