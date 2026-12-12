using System.Numerics;

namespace GCode.Simulation;

/// <summary>Face of the original STL to present to the spindle. Front is −Y and right is +X.</summary>
public enum StockFace { Top, Bottom, Front, Back, Left, Right }

/// <summary>Solid material sampled at cell centers, with the top of the stock at Z=0.</summary>
public sealed class VoxelStock
{
    private const byte Solid = 1, Removed = 2;
    private byte[] _cells;
    private int _originalCount;

    public StockFace Face { get; private set; }
    public Vector3 Min { get; private set; }
    public Vector3 Max { get; private set; }
    public Vector3 CellSize { get; private set; }
    public int CountX { get; private set; }
    public int CountY { get; private set; }
    public int CountZ { get; private set; }
    public int RemainingCells { get; private set; }
    public int Version { get; private set; }

    /// <summary>Inclusive bounds of the last change. Rebuild the whole surface if more than one version elapsed.</summary>
    public (int MinX, int MinY, int MinZ, int MaxX, int MaxY, int MaxZ) ChangedBounds { get; private set; }

    /// <summary>0 = empty, 1 = solid, 2 = cut. Index with (y * CountX + x) * CountZ + z.</summary>
    public ReadOnlySpan<byte> Cells => _cells;

    private VoxelStock(Vector3 size, int resolution)
    {
        if (resolution is < 1 or > 256)
            throw new ArgumentOutOfRangeException(nameof(resolution));
        if (!ValidSize(size))
            throw new ArgumentOutOfRangeException(nameof(size), "Stock dimensions must be finite and positive.");

        float longest = Math.Max(size.X, Math.Max(size.Y, size.Z));
        int Count(float length) => Math.Max(1, (int)Math.Round(length / longest * resolution));
        SetDimensions(size, Count(size.X), Count(size.Y), Count(size.Z));
        _cells = new byte[CountX * CountY * CountZ];
    }

    private void SetDimensions(Vector3 size, int nx, int ny, int nz)
    {
        Min = new(-size.X / 2, -size.Y / 2, -size.Z);
        Max = new(size.X / 2, size.Y / 2, 0);
        (CountX, CountY, CountZ) = (nx, ny, nz);
        CellSize = size / new Vector3(nx, ny, nz);
        ChangedBounds = (0, 0, 0, CountX - 1, CountY - 1, CountZ - 1);
    }

    public static VoxelStock Box(Vector3 size, int resolution = 192)
    {
        var stock = new VoxelStock(size, resolution);
        Array.Fill(stock._cells, Solid);
        stock.RemainingCells = stock._originalCount = stock._cells.Length;
        return stock;
    }

    /// <summary>Shows the original mesh in its top orientation independently of cuts made by the player.</summary>
    public VoxelStock OriginalCopy()
    {
        var (x, y, z) = Layout(StockFace.Top);
        var copy = new VoxelStock(new(x.Length, y.Length, z.Length), Math.Max(x.Count, Math.Max(y.Count, z.Count)));
        CopyCells(copy._cells, x, y, z);
        copy._cells.AsSpan().Replace(Removed, Solid);
        copy.RemainingCells = copy._originalCount = _originalCount;
        return copy;
    }

    /// <summary>Remounts the same workpiece with an absolute STL face up, centered in XY with Z=0 on that face.</summary>
    public void Orient(StockFace face)
    {
        if (face == Face) return;
        var (x, y, z) = Layout(face);
        var mounted = new byte[_cells.Length];
        CopyCells(mounted, x, y, z);
        _cells = mounted;
        SetDimensions(new(x.Length, y.Length, z.Length), x.Count, y.Count, z.Count);
        Face = face;
        Version++;
    }

    // Machine-local X, Y, Z expressed as signed original axes. All six bases are right-handed.
    private static (int X, int Y, int Z) Axes(StockFace face) => face switch
    {
        StockFace.Top    => ( 1,  2,  3),
        StockFace.Bottom => ( 1, -2, -3),
        StockFace.Front  => ( 1,  3, -2),
        StockFace.Back   => (-1,  3,  2),
        StockFace.Left   => (-2,  3, -1),
        StockFace.Right  => ( 2,  3,  1),
        _ => throw new ArgumentOutOfRangeException(nameof(face))
    };

    private readonly record struct Axis(float Length, int Count, int Stride)
    {
        public int Start => Stride < 0 ? (1 - Count) * Stride : 0;
    }

    private (Axis X, Axis Y, Axis Z) Layout(StockFace face)
    {
        var source = Axes(Face);
        var target = Axes(face);
        var size = Max - Min;
        return (Find(target.X), Find(target.Y), Find(target.Z));

        // A step along each target axis is one signed stride in the current array.
        Axis Find(int direction)
        {
            if (Math.Abs(direction) == Math.Abs(source.X))
                return new(size.X, CountX, direction == source.X ? CountZ : -CountZ);
            if (Math.Abs(direction) == Math.Abs(source.Y))
                return new(size.Y, CountY, direction == source.Y ? CountX * CountZ : -CountX * CountZ);
            return new(size.Z, CountZ, direction == source.Z ? 1 : -1);
        }
    }

    private void CopyCells(byte[] destination, Axis x, Axis y, Axis z)
    {
        int first = x.Start + y.Start + z.Start;
        int next = 0;
        for (int j = 0; j < y.Count; j++)
        for (int i = 0; i < x.Count; i++)
        {
            int source = first + j * y.Stride + i * x.Stride;
            for (int k = 0; k < z.Count; k++, source += z.Stride)
                destination[next++] = _cells[source];
        }
    }

    /// <summary>Centers a closed triangle mesh in XY and fills its interior using even-odd crossings.</summary>
    public static VoxelStock FromMesh(IReadOnlyList<Triangle> triangles, int resolution = 192)
    {
        ArgumentNullException.ThrowIfNull(triangles);
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var t in triangles)
        {
            if (!Finite(t.A) || !Finite(t.B) || !Finite(t.C))
                throw new InvalidDataException("A mesh vertex has an invalid coordinate.");
            min = Vector3.Min(min, Vector3.Min(t.A, Vector3.Min(t.B, t.C)));
            max = Vector3.Max(max, Vector3.Max(t.A, Vector3.Max(t.B, t.C)));
        }

        var size = max - min;
        if (!ValidSize(size))
            throw new InvalidDataException("The mesh must enclose a three-dimensional volume.");

        var stock = new VoxelStock(size, resolution);
        var parity = new bool[stock.CountX * stock.CountY];
        Vector3 GridPoint(Vector3 p) => (p - min) / stock.CellSize;
        // Bound the work even on meshes with thousands of overlapping full-size faces.
        int budget = 80_000_000;
        foreach (var t in triangles)
            stock.MarkCrossings(GridPoint(t.A), GridPoint(t.B), GridPoint(t.C), parity, ref budget);

        if (parity.Contains(true))
            throw new InvalidDataException("An open surface was detected. Import a closed STL solid.");

        // Prefix XOR converts crossing flags to solid runs without sorting or storing per-ray hit lists.
        for (int column = 0; column < stock._cells.Length; column += stock.CountZ)
        {
            byte inside = 0;
            for (int z = column; z < column + stock.CountZ; z++)
            {
                inside ^= stock._cells[z];
                stock._cells[z] = inside;
                stock.RemainingCells += inside;
            }
        }

        if (stock.RemainingCells == 0)
            throw new InvalidDataException("The mesh has no solid material at this resolution.");
        stock._originalCount = stock.RemainingCells;
        return stock;
    }

    private void MarkCrossings(Vector3 a, Vector3 b, Vector3 c, bool[] parity, ref int budget)
    {
        double area = Edge(a, b, c.X, c.Y);
        if (area == 0)
            return; // A vertical face has no projected area.
        if (area < 0)
        {
            (b, c) = (c, b);
            area = -area;
        }

        Vector3 min = Vector3.Min(a, Vector3.Min(b, c));
        Vector3 max = Vector3.Max(a, Vector3.Max(b, c));
        var (x0, x1) = Range(min.X, max.X, 0, 1, CountX);
        var (y0, y1) = Range(min.Y, max.Y, 0, 1, CountY);
        budget -= (x1 - x0 + 1) * (y1 - y0 + 1);
        if (budget < 0)
            throw new InvalidDataException("The mesh is too complex to sample. Simplify the STL first.");

        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            double wa = Edge(b, c, x + .5, y + .5);
            double wb = Edge(c, a, x + .5, y + .5);
            double wc = Edge(a, b, x + .5, y + .5);
            if (!Inside(wa, b, c) || !Inside(wb, c, a) || !Inside(wc, a, b))
                continue;

            int column = y * CountX + x;
            parity[column] = !parity[column];
            double height = (wa * a.Z + wb * b.Z + wc * c.Z) / area;
            int firstAbove = (int)Math.Clamp(Math.Ceiling(height - .5), 0, CountZ);
            if (firstAbove < CountZ)
                _cells[column * CountZ + firstAbove] ^= 1;
        }
    }

    private static double Edge(Vector3 a, Vector3 b, double x, double y) =>
        ((double)b.X - a.X) * (y - a.Y) - ((double)b.Y - a.Y) * (x - a.X);

    // Half-open triangle boundaries assign a sample on a shared edge to exactly one facet.
    private static bool Inside(double weight, Vector3 a, Vector3 b) =>
        weight > 0 || (weight == 0 && (a.Y < b.Y || (a.Y == b.Y && a.X > b.X)));

    public bool IsSolid(int x, int y, int z) => State(x, y, z) == Solid;
    public bool IsCut(int x, int y, int z) => State(x, y, z) == Removed;

    private byte State(int x, int y, int z) =>
        (uint)x < CountX && (uint)y < CountY && (uint)z < CountZ
            ? _cells[(y * CountX + x) * CountZ + z] : (byte)0;

    public void Reset()
    {
        if (RemainingCells != _originalCount)
        {
            _cells.AsSpan().Replace(Removed, Solid);
            RemainingCells = _originalCount;
            if (Face == StockFace.Top)
            {
                ChangedBounds = (0, 0, 0, CountX - 1, CountY - 1, CountZ - 1);
                Version++;
            }
        }
        Orient(StockFace.Top);
    }

    /// <summary>Turns the workpiece about Z, with X specifying a signed radius in millimeters.</summary>
    public bool Turn(Vector3 start, Vector3 end, Cutter tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (tool.Kind != CutterKind.Turn)
            throw new ArgumentException("Turning requires a turning tool.", nameof(tool));
        return Cut(start, end, tool);
    }

    /// <summary>Subtracts the continuous tool sweep, revolving the stock for a turning tool.</summary>
    public bool Cut(Vector3 start, Vector3 end, Cutter tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (!Finite(start) || !Finite(end))
            throw new ArgumentException("Tool positions must be finite.");
        bool turning = tool.Kind == CutterKind.Turn;
        if (turning && (start.Y != 0 || end.Y != 0))
            throw new ArgumentException("The turning tool travels in X and Z only. Use Y = 0.");
        // Sweeping the same segment in reverse produces exactly the same solid.
        if (start.Z > end.Z)
            (start, end) = (end, start);
        if (start.Z >= Max.Z || end.Z + tool.CuttingLength <= Min.Z || RemainingCells == 0)
            return false;

        double radius = tool.Radius;
        double outer = Math.Max(Math.Abs(start.X), Math.Abs(end.X)) + radius;
        (int, int) Bounds(float a, float b, float origin, float step, int count) => turning
            ? Range(-outer, outer, origin, step, count)
            : Range(Math.Min(a, b) - radius, Math.Max(a, b) + radius, origin, step, count);
        var (x0, x1) = Bounds(start.X, end.X, Min.X, CellSize.X, CountX);
        var (y0, y1) = Bounds(start.Y, end.Y, Min.Y, CellSize.Y, CountY);
        double dx = (double)end.X - start.X, dy = (double)end.Y - start.Y;
        double travel = Math.Sqrt(dx * dx + dy * dy);
        double slope = travel > 0 ? ((double)end.Z - start.Z) / travel : 0;
        double taper = tool.TipHeight / radius;
        double offset = slope < taper ? slope / Math.Sqrt(taper * taper - slope * slope) : 0;
        int minX = CountX, minY = CountY, minZ = CountZ, maxX = -1, maxY = -1, maxZ = -1;

        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            double px = Min.X + (x + .5) * CellSize.X;
            double py = Min.Y + (y + .5) * CellSize.Y;
            if (!turning)
            {
                SweepColumn(x, y, px, py);
                continue;
            }

            // Each column revolves past the tool at both +r and -r. Crossing the
            // spindle axis can cut two separate depth intervals at the same radius.
            double r = Math.Sqrt(px * px + py * py);
            if (start.X >= 0 || end.X >= 0)
                SweepColumn(x, y, r, 0);
            if (start.X < 0 || end.X < 0)
                SweepColumn(x, y, -r, 0);
        }

        if (maxX < 0)
            return false;
        ChangedBounds = (minX, minY, minZ, maxX, maxY, maxZ);
        Version++;
        return true;

        void SweepColumn(int x, int y, double px, double py)
        {
            // Project the column onto the XY path to find its interval of contact.
            px -= start.X;
            py -= start.Y;
            double along = travel > 0 ? (px * dx + py * dy) / travel : 0;
            double across = travel > 0 ? Math.Abs(px * dy - py * dx) / travel : Math.Sqrt(px * px + py * py);
            if (across > radius)
                return;

            double reach = Math.Sqrt(radius * radius - across * across);
            double enter = Math.Max(0, along - reach);
            double exit = Math.Min(travel, along + reach);
            if (exit < enter)
                return;

            // Minimize tip Z + taper * distance to axis. A flat tool always cuts deepest at entry.
            double deepest = slope < taper ? Math.Clamp(along - across * offset, enter, exit) : enter;
            double delta = along - deepest;
            double floor = start.Z + slope * deepest + taper * Math.Sqrt(across * across + delta * delta);
            double ceiling = (travel > 0 ? start.Z + slope * exit : end.Z) + tool.CuttingLength;
            var (z0, z1) = Range(floor, ceiling, Min.Z, CellSize.Z, CountZ);
            int column = (y * CountX + x) * CountZ;
            int previous = RemainingCells;
            for (int z = z0; z <= z1; z++)
            {
                if (_cells[column + z] != Solid)
                    continue;
                _cells[column + z] = Removed;
                RemainingCells--;
                minZ = Math.Min(minZ, z);
                maxZ = Math.Max(maxZ, z);
            }
            if (RemainingCells == previous)
                return;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }
    }

    private static (int First, int Last) Range(double low, double high, float origin, float step, int count) =>
        ((int)Math.Clamp(Math.Ceiling((low - origin) / step - .5), 0, count),
         (int)Math.Clamp(Math.Floor((high - origin) / step - .5), -1, count - 1));

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    // Subnormal extents could round the grid pitch to zero.
    private static bool ValidSize(Vector3 v) => v.X > 0 && v.Y > 0 && v.Z > 0 &&
        float.IsNormal(v.X) && float.IsNormal(v.Y) && float.IsNormal(v.Z);
}
