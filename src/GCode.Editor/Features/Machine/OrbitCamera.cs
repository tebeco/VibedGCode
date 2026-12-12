using System.Numerics;
using GCode.Simulation;

namespace GCode.Editor.Features.Machine;

/// <summary>Orthographic Z-up camera. Pan is in viewport units, before display scaling.</summary>
public sealed class OrbitCamera
{
    private const float HomeYaw = 0.57f, HomePitch = 0.61f;
    private Vector3 _fitTip, _travelMin, _travelMax;
    private float _yaw = HomeYaw, _pitch = HomePitch;
    public Vector2 Pan { get; private set; }
    public float Zoom { get; private set; } = 1;
    public Vector3 Right => new(MathF.Cos(_yaw), MathF.Sin(_yaw), 0);
    public Vector3 Up => new(-MathF.Sin(_yaw) * MathF.Sin(_pitch), MathF.Cos(_yaw) * MathF.Sin(_pitch), MathF.Cos(_pitch));
    public Vector3 TowardViewer => Vector3.Cross(Right, Up);
    internal event Action? Changed;

    public void Rotate(float dx, float dy)
    {
        _yaw = MathF.IEEERemainder(_yaw - dx * .009f, MathF.Tau);
        _pitch = Math.Clamp(_pitch + dy * .009f, -MathF.PI / 2, MathF.PI / 2);
        Changed?.Invoke();
    }

    public void Translate(float dx, float dy)
    {
        Pan += new Vector2(dx, dy);
        Changed?.Invoke();
    }

    public void Magnify(float verticalDrag)
    {
        Zoom = Math.Clamp(Zoom * MathF.Exp(-verticalDrag * .009f), .1f, 20f);
        Changed?.Invoke();
    }

    public void Fit(Vector3 tip, bool resetAxes = false)
    {
        if (resetAxes)
            (_yaw, _pitch) = (HomeYaw, HomePitch);
        _fitTip = tip;
        Zoom = 1;
        Pan = Vector2.Zero;
        Changed?.Invoke();
    }

    // Include all programmed travel in a single stable frame, so the top of
    // the collet stays visible on retracts and moves toward the back of the bed.
    internal void SetTravel(Vector3 start, IReadOnlyList<Motion> motions)
    {
        _fitTip = _travelMin = _travelMax = start;
        foreach (var motion in motions)
        {
            _travelMin = Vector3.Min(_travelMin, motion.End);
            _travelMax = Vector3.Max(_travelMax, motion.End);
        }
        Changed?.Invoke();
    }

    internal Projection Project(PreviewKind preview, Vector3 size, Cutter tool, bool rotary,
        int width, int height, float scale)
    {
        var right = Right;
        var up = Up;
        var half = new Vector3(size.X * .62f, size.Y * .65f, (size.Z + TableMesh.Thickness(size)) / 2);
        // Isolated previews ignore travel and tip position from the paused program.
        var toolMin = preview == PreviewKind.Playback ? Vector3.Min(_fitTip, _travelMin) : Vector3.Zero;
        var toolMax = preview == PreviewKind.Playback ? Vector3.Max(_fitTip, _travelMax) : Vector3.Zero;
        toolMax.Z += ToolMesh.Height(tool);
        float radius = ToolMesh.Radius(tool);
        (float Mid, float Span) Extent(Vector3 axis)
        {
            if (preview == PreviewKind.Stock)
                return (-size.Z / 2 * axis.Z, Vector3.Dot(Vector3.Abs(axis), size));
            float radial = MathF.Sqrt(axis.X * axis.X + axis.Y * axis.Y);
            float toolCenter = Vector3.Dot(axis, (toolMin + toolMax) / 2);
            float toolReach = Vector3.Dot(Vector3.Abs(axis), (toolMax - toolMin) / 2);
            float edge = radius * radial;
            if (preview == PreviewKind.Tool)
                return (toolCenter, 2 * (toolReach + edge));

            float center = -half.Z * axis.Z;
            float reach = rotary ? TableMesh.RotaryRadius(size) * radial + Math.Abs(center)
                : Vector3.Dot(Vector3.Abs(axis), half);
            float min = Math.Min(center - reach, toolCenter - toolReach - edge);
            float max = Math.Max(center + reach, toolCenter + toolReach + edge);
            if (preview == PreviewKind.Machine)
            {
                float guide = Vector3.Dot(axis, new Vector3(-size.X / 2, -size.Y / 2, size.Z));
                min = Math.Min(min, guide);
                max = Math.Max(max, guide);
            }
            return ((min + max) / 2, max - min);
        }
        var x = Extent(right);
        var y = Extent(up);
        float factor = Math.Min(width * .89f / x.Span, height * .88f / y.Span) * Zoom;
        var offset = new Vector2(width * .5f - x.Mid * factor, height * .5f + y.Mid * factor) + Pan * scale;
        return new Projection(right, up, TowardViewer, offset, factor);
    }
}

internal readonly record struct Projection(Vector3 Right, Vector3 Up, Vector3 Eye, Vector2 Offset, float Scale)
{
    internal Vector3 Point(Vector3 p) => new(Offset.X + Scale * Vector3.Dot(p, Right),
        Offset.Y - Scale * Vector3.Dot(p, Up), Vector3.Dot(p, Eye));
}
