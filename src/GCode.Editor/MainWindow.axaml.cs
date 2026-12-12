using Avalonia.Controls;
using GCode.Editor.Features.Documents;

namespace GCode.Editor;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new WorkspaceViewModel(new DocumentDialogs(this));
    }
}
