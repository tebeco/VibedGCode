using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Xaml.Interactivity;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;

namespace GCode.Editor.Features.Completion;

/// <summary>Anchors the AXAML suggestion list to the caret and handles keys while it is open.</summary>
public sealed class CompletionBehavior : Behavior<TextEditor>
{
    private CompletionViewModel _model = null!;
    private Window _window = null!;
    public static readonly StyledProperty<ListBox> SuggestionListProperty =
        AvaloniaProperty.Register<CompletionBehavior, ListBox>(nameof(SuggestionList));

    public ListBox SuggestionList
    {
        get => GetValue(SuggestionListProperty);
        set => SetValue(SuggestionListProperty, value);
    }

    protected override void OnAttachedToVisualTree()
    {
        var editor = AssociatedObject!;
        _model = ((WorkspaceViewModel)editor.DataContext!).Completion;
        _model.Opened += PlaceList;
        _window = (Window)TopLevel.GetTopLevel(editor)!;
        _window.Deactivated += Dismiss;
        _window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        editor.AddHandler(InputElement.PointerPressedEvent, Dismiss, RoutingStrategies.Tunnel);
        editor.TextArea.TextEntered += OnTextEntered;
        editor.TextArea.TextView.ScrollOffsetChanged += Dismiss;
    }

    protected override void OnDetachedFromVisualTree()
    {
        var editor = AssociatedObject!;
        _model.Opened -= PlaceList;
        _window.Deactivated -= Dismiss;
        _window.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        editor.RemoveHandler(InputElement.PointerPressedEvent, Dismiss);
        editor.TextArea.TextEntered -= OnTextEntered;
        editor.TextArea.TextView.ScrollOffsetChanged -= Dismiss;
    }

    private void Dismiss(object? sender, EventArgs e) => _model.Dismiss();

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (e.Text is { Length: 1 } && (char.IsAsciiLetterOrDigit(e.Text[0]) || e.Text is "." or " "))
            _model.Show(automatic: true);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_model.IsOpen || e.KeyModifiers != KeyModifiers.None)
            return;

        switch (e.Key)
        {
            case Key.Down:
            case Key.Up:
                int next = _model.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                _model.SelectedIndex = Math.Clamp(next, 0, _model.Items.Count - 1);
                SuggestionList.ScrollIntoView(_model.SelectedIndex);
                break;
            case Key.Escape:
                _model.Dismiss();
                AssociatedObject!.TextArea.Focus();
                break;
            case Key.Tab:
            case Key.Enter:
                if (_model.SelectedIndex < 0)
                    return;
                _model.Accept(_model.Items[_model.SelectedIndex]);
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void PlaceList()
    {
        var area = AssociatedObject!.TextArea;
        area.Focus();
        var view = area.TextView;
        var panel = (Border)SuggestionList.Parent!;
        var surface = (Grid)panel.Parent!;
        var position = view.GetVisualPosition(area.Caret.Position, VisualYPosition.LineBottom);
        var point = view.TranslatePoint(position - view.ScrollOffset, surface);
        if (point is not { } caret)
            return;

        SuggestionList.ScrollIntoView(0);
        panel.Margin = default;
        panel.Measure(surface.Bounds.Size);
        var size = panel.DesiredSize;
        double x = Math.Max(0, Math.Min(caret.X, surface.Bounds.Width - size.Width));
        double y = caret.Y + 4;
        if (y + size.Height > surface.Bounds.Height)
            y = Math.Max(0, caret.Y - view.DefaultLineHeight - size.Height - 4);
        panel.Margin = new Thickness(x, y, 0, 0);
    }
}
