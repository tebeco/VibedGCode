using System.Numerics;
using GCode.Simulation;

namespace GCode.Editor.Features.Machine;

/// <summary>Depth-buffered 3D rendering for desktop and headless Avalonia backends.</summary>
internal sealed class SceneRenderer
{
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-.48f, -.7f, 1));
    private readonly StockSurface _surface = new();
    private Mesh _table = null!, _spindle = null!;
    private Cutter? _tool;
    private Vector3 _tableSize;
    private bool _rotary, _closeUp;
    private int _width, _height;
    private int[] _pixels = [];
    private float[] _depth = [];
    private Projection _view;

    public int[] Render(MachineViewModel machine, int width, int height, float scale)
    {
        var stock = machine.Stock;
        var preview = machine.Preview;
        var size = preview == PreviewKind.Machine ? MachineSize(machine.Definition) : stock.Max - stock.Min;
        bool rotary = machine.Definition.TypeId == MachineType.Turn.Id;
        if (preview is PreviewKind.Machine or PreviewKind.Playback && (_tableSize != size || _rotary != rotary))
        {
            _tableSize = size;
            _rotary = rotary;
            _table = rotary ? TableMesh.BuildRotary(size) : TableMesh.Build(size);
        }
        bool closeUp = preview == PreviewKind.Tool;
        if (_tool != machine.Tool || _closeUp != closeUp)
        {
            _tool = machine.Tool;
            _closeUp = closeUp;
            _spindle = ToolMesh.Build(_tool, closeUp);
        }
        if (width != _width || height != _height)
        {
            (_width, _height) = (width, height);
            _pixels = new int[width * height];
            _depth = new float[_pixels.Length];
        }

        _view = machine.Camera.Project(preview, size, _tool, rotary, width, height, scale);
        Array.Fill(_depth, float.NegativeInfinity);
        DrawGrid(preview == PreviewKind.Tool ? -5 : -size.Z - 10);
        if (preview == PreviewKind.Tool)
        {
            Draw(_spindle);
            return _pixels;
        }
        if (preview == PreviewKind.Machine)
        {
            Draw(_table);
            Draw(_spindle);
            DrawTravel(size, scale);
            return _pixels;
        }
        if (preview == PreviewKind.Stock)
        {
            foreach (var mesh in _surface.Update(stock))
                Draw(mesh);
            return _pixels;
        }
        // Turning rotates the material under a fixed tool. A live drill instead
        // works with the table indexed to the programmed XY coordinates.
        bool turning = _tool.Kind == CutterKind.Turn;
        var spin = Matrix4x4.CreateRotationZ(machine.Spin);
        Matrix4x4? workpiece = turning ? spin : null;
        Draw(_table, workpiece);
        foreach (var mesh in _surface.Update(stock))
            Draw(mesh, workpiece);

        Shadow(machine.Position, _tool.Radius);
        var transform = turning ? Matrix4x4.Identity : spin;
        transform.Translation = machine.Position;
        Draw(_spindle, transform);
        return _pixels;
    }

    private static Vector3 MachineSize(MachineDefinition definition)
    {
        // Fit a representative bed to the XY envelope with the table at the negative
        // Z limit. Scale extreme travel ranges to keep the spindle visible.
        var travel = new Vector3(definition.AxisX, definition.AxisY, definition.AxisZ);
        float largest = Math.Max(travel.X, Math.Max(travel.Y, travel.Z));
        travel = travel / largest * Math.Clamp(largest, 20, 150);
        return Vector3.Max(new(5), travel) * new Vector3(2, 2, 1);
    }

    private void DrawTravel(Vector3 size, float scale)
    {
        // Three dimension lines share the left corner of the travel envelope.
        var corner = new Vector3(-size.X / 2, -size.Y / 2, -size.Z);
        var bias = Vector3.UnitZ * (2 * scale); // Keep the guide above coplanar table faces.
        var start = _view.Point(corner) + bias;
        Guide(corner with { X = -corner.X }, 0xFF907E);
        Guide(corner with { Y = -corner.Y }, 0x59DDC3);
        Guide(corner with { Z = size.Z }, 0x74BBFF);

        void Guide(Vector3 end, int color)
        {
            var finish = _view.Point(end) + bias;
            var delta = finish - start;
            var side = new Vector3(-delta.Y, delta.X, 0);
            if (side.LengthSquared() < 1) return;
            side = Vector3.Normalize(side) * scale;
            var along = new Vector3(side.Y, -side.X, 0);
            Stroke(start, finish, side);
            Stroke(finish - 4 * side, finish + 4 * side, along);

            void Stroke(Vector3 a, Vector3 b, Vector3 offset)
            {
                int shade = color | unchecked((int)0xff000000);
                Triangle(a - offset, b - offset, b + offset, shade, false);
                Triangle(a - offset, b + offset, a + offset, shade, false);
            }
        }
    }

    private void Draw(Mesh mesh, Matrix4x4? transform = null)
    {
        // A broad overhead light and a narrower reflection on the turned metal.
        var halfway = Vector3.Normalize(Light + _view.Eye);
        foreach (var face in mesh.Faces)
        {
            var (a, b, c, normal, color) = face;
            if (transform is { } matrix)
            {
                a = Vector3.Transform(a, matrix);
                b = Vector3.Transform(b, matrix);
                c = Vector3.Transform(c, matrix);
                normal = Vector3.TransformNormal(normal, matrix);
            }
            if (Vector3.Dot(normal, _view.Eye) <= 0)
                continue;

            float brightness = .56f + .5f * Math.Max(0, Vector3.Dot(normal, Light)) + .1f * normal.Z;
            float specular = MathF.Pow(Math.Max(0, Vector3.Dot(normal, halfway)), 24);
            int shade = Shade(color, brightness, specular * (mesh == _spindle ? 100 : 22));
            Triangle(_view.Point(a), _view.Point(b), _view.Point(c), shade, color is 0x1D988F or 0x25B6A2);
        }
    }

    private static int Shade(uint color, float light, float highlight = 0)
    {
        int Channel(uint value) => (int)Math.Min(255, (value & 255) * light + highlight);
        return unchecked((int)0xff000000) | Channel(color >> 16) << 16 | Channel(color >> 8) << 8 | Channel(color);
    }

    private void Triangle(Vector3 a, Vector3 b, Vector3 c, int color, bool cut)
    {
        // Interpolate depth along both edges at each scanline, then across the span.
        if (a.Y > b.Y) (a, b) = (b, a);
        if (a.Y > c.Y) (a, c) = (c, a);
        if (b.Y > c.Y) (b, c) = (c, b);
        if (a.Y >= c.Y || c.Y <= 0 || a.Y >= _height)
            return;

        int y0 = (int)MathF.Ceiling(Math.Max(0, a.Y));
        int y1 = (int)MathF.Ceiling(Math.Min(_height, c.Y));
        for (int y = y0; y < y1; y++)
        {
            var left = Vector3.Lerp(a, c, (y - a.Y) / (c.Y - a.Y));
            var right = y < b.Y ? Vector3.Lerp(a, b, (y - a.Y) / (b.Y - a.Y))
                                : Vector3.Lerp(b, c, (y - b.Y) / (c.Y - b.Y));
            if (left.X > right.X)
                (left, right) = (right, left);
            if (left.X >= _width || right.X <= 0 || left.X >= right.X)
                continue;
            int x0 = (int)MathF.Ceiling(Math.Max(0, left.X));
            int x1 = (int)MathF.Ceiling(Math.Min(_width, right.X));
            float dz = (right.Z - left.Z) / (right.X - left.X);
            float z = left.Z + (x0 - left.X) * dz;
            int end = y * _width + x1;
            float elevation = (_view.Offset.Y - y) * _view.Up.Z / _view.Scale;
            for (int i = y * _width + x0; i < end; i++, z += dz)
            {
                if (z <= _depth[i]) continue;
                // Less light reaches material further down a bore or a pocket.
                float height = elevation + z * _view.Eye.Z;
                _pixels[i] = cut ? Shade((uint)color, Math.Clamp(1 + height / (_tool!.Radius * 3), .23f, 1)) : color;
                _depth[i] = z;
            }
        }
    }

    private void DrawGrid(float z)
    {
        Array.Fill(_pixels, unchecked((int)0xff101720));
        if (Math.Abs(_view.Eye.Z) < .05f)
            return;
        float spacing = MathF.Pow(10, MathF.Round(MathF.Log10(45 / _view.Scale)));
        var origin = _view.Point(new Vector3(0, 0, z));
        // Project two families of infinite lines. Index by distance in screen
        // space so panning far from the origin doesn't increase work.
        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY })
        {
            var normal = Vector2.Normalize(new Vector2(Vector3.Dot(axis, _view.Up), Vector3.Dot(axis, _view.Right)));
            float gap = Math.Abs(_view.Eye.Z) * spacing * _view.Scale /
                MathF.Sqrt(1 - MathF.Pow(Vector3.Dot(axis, _view.Eye), 2));
            if (!float.IsFinite(gap) || gap < 4) continue;
            float offset = (normal.X * origin.X + normal.Y * origin.Y) % gap;
            bool vertical = Math.Abs(normal.X) > Math.Abs(normal.Y);
            float major = vertical ? normal.X : normal.Y;
            float slope = -(vertical ? normal.Y : normal.X) / major;
            int length = vertical ? _height : _width, limit = vertical ? _width : _height;
            for (float d = offset - MathF.Ceiling((_width + _height) / gap) * gap; d <= _width + _height; d += gap)
            {
                float begin = d / major;
                for (int i = 0; i < length; i++)
                {
                    int j = (int)(begin + slope * i);
                    if ((uint)j < limit)
                        _pixels[vertical ? i * _width + j : j * _width + i] = unchecked((int)0xff202d3b);
                }
            }
        }
    }

    // A soft contact shadow only on the uncut top plane, never inside a hole.
    private void Shadow(Vector3 tip, float radius)
    {
        if (_view.Eye.Z < .1f) return;
        var center = _view.Point(new Vector3(tip.X, tip.Y, 0));
        float reach = (radius * 1.8f + 2) * _view.Scale;
        float strength = .48f / (1 + Math.Max(0, tip.Z) / 8);
        for (int y = Math.Max(0, (int)(center.Y - reach)); y < Math.Min(_height, center.Y + reach); y++)
        for (int x = Math.Max(0, (int)(center.X - reach)); x < Math.Min(_width, center.X + reach); x++)
        {
            float dx = (x - center.X) / reach, dy = (y - center.Y) / (reach * _view.Eye.Z);
            float weight = 1 - dx * dx - dy * dy;
            int i = y * _width + x;
            float top = center.Z + (y - center.Y) * _view.Up.Z / (_view.Scale * _view.Eye.Z);
            if (weight > 0 && Math.Abs(_depth[i] - top) < .03f)
                _pixels[i] = Shade((uint)_pixels[i], 1 - weight * weight * strength);
        }
    }
}
