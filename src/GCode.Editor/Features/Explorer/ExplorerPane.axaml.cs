using Avalonia.Controls;
using Avalonia.Input;

namespace GCode.Editor.Features.Explorer;

public partial class ExplorerPane : UserControl
{
    public ExplorerPane() => InitializeComponent();

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (DataContext is ExplorerViewModel { IsPinned: false } explorer)
            explorer.IsOpen = false;
    }
}
