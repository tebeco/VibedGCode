using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Rendering;
using GCode.Editor.Features.Machine;

namespace GCode.Editor.Features.Editing;

/// <summary>Playback stays behind the selection, syntax colors and editing caret.</summary>
internal sealed class PlaybackLineRenderer(MachineViewModel machine, IBrush active, IBrush next)
    : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;
    public bool IsVisible { get; set; }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!IsVisible) return;
        DrawRow(machine.NextLine, next, 0.18);
        DrawRow(machine.ActiveLine, active, 0.20);

        void DrawRow(int? number, IBrush brush, double opacity)
        {
            if (number is not int line || textView.GetVisualLine(line) is not { } row)
                return;

            double y = row.VisualTop - textView.VerticalOffset;
            using (drawingContext.PushOpacity(opacity))
                drawingContext.DrawRectangle(brush, null, new Rect(0, y, textView.Bounds.Width, row.Height));
            drawingContext.DrawRectangle(brush, null, new Rect(0, y, 3, row.Height));
        }
    }
}
