using Avalonia.Controls;
using Avalonia.Xaml.Interactivity;

namespace GCode.Editor.Features.Documents;

public sealed class DocumentWindowBehavior : Behavior<Window>
{
    private bool _confirmed;

    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject!.Closing += OnClosing;
    }

    protected override void OnDetaching()
    {
        AssociatedObject!.Closing -= OnClosing;
        base.OnDetaching();
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (e.Cancel || _confirmed || AssociatedObject is not { DataContext: WorkspaceViewModel workspace } window)
            return;

        var files = workspace.Files;
        if (!files.IsBusy && !files.IsModified)
            return;

        e.Cancel = true;
        if (await files.CanCloseAsync() && AssociatedObject == window)
        {
            _confirmed = true;
            window.Close();
        }
    }
}
