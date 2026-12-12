using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.Xaml.Interactivity;

namespace GCode.Editor.Features.Machine;

/// <summary>Drives the play clock, camera gestures and bitmap for an AXAML Image.</summary>
public sealed class ViewportBehavior : Behavior<Image>
{
    private readonly SceneRenderer _renderer = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1000d / 30) };
    private readonly Stopwatch _clock = new();
    private MachineViewModel _model = null!;
    private Control _surface = null!;
    private WriteableBitmap? _bitmap;
    private IPointer? _pointer;
    private Point _last;
    private bool _queued;

    protected override void OnAttachedToVisualTree()
    {
        var image = AssociatedObject!;
        _model = (MachineViewModel)image.DataContext!;
        _model.Camera.Changed += RequestFrame;
        _model.FrameChanged += RequestFrame;
        _model.PropertyChanged += PlaybackChanged;
        _timer.Tick += Tick;
        // An Image has no intrinsic size until its first frame is supplied.
        _surface = (Control)image.Parent!;
        _surface.SizeChanged += SizeChanged;
        image.PointerPressed += Pressed;
        image.PointerMoved += Moved;
        image.PointerReleased += Released;
        image.PointerCaptureLost += Lost;
        image.PointerWheelChanged += Wheel;
        RequestFrame();
    }

    protected override void OnDetachedFromVisualTree()
    {
        var image = AssociatedObject!;
        _timer.Stop();
        _timer.Tick -= Tick;
        _model.Camera.Changed -= RequestFrame;
        _model.FrameChanged -= RequestFrame;
        _model.PropertyChanged -= PlaybackChanged;
        _surface.SizeChanged -= SizeChanged;
        image.PointerPressed -= Pressed;
        image.PointerMoved -= Moved;
        image.PointerReleased -= Released;
        image.PointerCaptureLost -= Lost;
        image.PointerWheelChanged -= Wheel;
        image.Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
        _queued = false;
    }

    private void PlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MachineViewModel.IsPlaying)) return;
        if (_model.IsPlaying)
        {
            _clock.Restart();
            _timer.Start();
        }
        else _timer.Stop();
    }

    private void Tick(object? sender, EventArgs e)
    {
        double seconds = _clock.Elapsed.TotalSeconds;
        _clock.Restart();
        _model.Advance(Math.Min(.1, seconds));
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(AssociatedObject);
        if (!point.Properties.IsLeftButtonPressed &&
            !(point.Properties.IsRightButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Control)))
            return;
        _last = point.Position;
        _pointer = e.Pointer;
        _pointer.Capture(AssociatedObject);
        e.Handled = true;
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (_pointer != e.Pointer) return;
        var position = e.GetPosition(AssociatedObject);
        var delta = position - _last;
        _last = position;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            _model.Camera.Magnify((float)delta.Y);
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            _model.Camera.Translate((float)delta.X, (float)delta.Y);
        else
            _model.Camera.Rotate((float)delta.X, (float)delta.Y);
        e.Handled = true;
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_pointer != e.Pointer) return;
        _pointer.Capture(null);
        _pointer = null;
        e.Handled = true;
    }

    private void Lost(object? sender, PointerCaptureLostEventArgs e) => _pointer = null;

    private void Wheel(object? sender, PointerWheelEventArgs e)
    {
        _model.Camera.Magnify((float)(-e.Delta.Y * 13));
        e.Handled = true;
    }

    private void SizeChanged(object? sender, SizeChangedEventArgs e) => RequestFrame();

    private void RequestFrame()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(RenderFrame, DispatcherPriority.Render);
    }

    private void RenderFrame()
    {
        if (!_queued || AssociatedObject is not { } image) return;
        _queued = false;
        var size = _surface.Bounds.Size;
        if (size.Width < 1 || size.Height < 1) return;
        // Supersample small views, but cap the number of pixels on large HiDPI screens.
        float scale = (float)Math.Min(1.75, Math.Sqrt(1_100_000 / (size.Width * size.Height)));
        int w = Math.Max(1, (int)Math.Round(size.Width * scale)), h = Math.Max(1, (int)Math.Round(size.Height * scale));
        if (_bitmap is null || _bitmap.PixelSize != new PixelSize(w, h))
        {
            var old = _bitmap;
            _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            image.Source = _bitmap;
            old?.Dispose();
        }
        var pixels = _renderer.Render(_model, w, h, scale);
        using (var buffer = _bitmap.Lock())
        {
            if (buffer.RowBytes == w * sizeof(int))
                Marshal.Copy(pixels, 0, buffer.Address, pixels.Length);
            else
                for (int y = 0; y < h; y++)
                    Marshal.Copy(pixels, y * w, buffer.Address + y * buffer.RowBytes, w);
        }
        image.InvalidateVisual();
    }
}
