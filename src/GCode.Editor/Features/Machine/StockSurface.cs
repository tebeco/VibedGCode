using System.Numerics;
using GCode.Simulation;

namespace GCode.Editor.Features.Machine;

/// <summary>Exposed faces of the stock, cached in independently replaceable chunks.</summary>
internal sealed class StockSurface
{
    private const int Size = 20; // A row of faces fits in a uint.
    private static readonly Vector3[] Axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
    private readonly Dictionary<(int X, int Y, int Z), Mesh> _chunks = [];
    private VoxelStock? _stock;
    private StockFace _face;
    private int _version;

    public IEnumerable<Mesh> Update(VoxelStock stock)
    {
        if (_stock == stock && _version == stock.Version)
            return _chunks.Values;

        int x0 = 0, y0 = 0, z0 = 0;
        int x1 = stock.CountX, y1 = stock.CountY, z1 = stock.CountZ;
        // A new mounting can change both the voxel dimensions and the chunk keys.
        if (_stock == stock && _face == stock.Face && stock.Version == _version + 1)
        {
            // Removing a boundary voxel can expose a face belonging to the next chunk.
            var b = stock.ChangedBounds;
            x0 = Math.Max(0, b.MinX - 1) / Size * Size;
            y0 = Math.Max(0, b.MinY - 1) / Size * Size;
            z0 = Math.Max(0, b.MinZ - 1) / Size * Size;
            x1 = Math.Min(x1, b.MaxX + 2);
            y1 = Math.Min(y1, b.MaxY + 2);
            z1 = Math.Min(z1, b.MaxZ + 2);
        }
        else
        {
            _chunks.Clear();
        }

        for (int y = y0; y < y1; y += Size)
        for (int x = x0; x < x1; x += Size)
        for (int z = z0; z < z1; z += Size)
        {
            if (Build(stock, x, y, z) is { } mesh)
                _chunks[(x, y, z)] = mesh;
            else
                _chunks.Remove((x, y, z));
        }

        _stock = stock;
        _face = stock.Face;
        _version = stock.Version;
        return _chunks.Values;
    }

    private static Mesh? Build(VoxelStock stock, int x0, int y0, int z0)
    {
        // Six orientations for each of the two surface materials. In each plane
        // (depth, u, v) cycles through XYZ, YZX, ZXY so that u × v points outwards on + faces.
        Span<uint> rows = stackalloc uint[12 * Size * Size];
        rows.Clear();
        var cells = stock.Cells;
        int sx = stock.CountZ, sy = stock.CountX * sx;
        int nx = Math.Min(Size, stock.CountX - x0);
        int ny = Math.Min(Size, stock.CountY - y0);
        int nz = Math.Min(Size, stock.CountZ - z0);

        for (int y = 0; y < ny; y++)
        for (int x = 0; x < nx; x++)
        {
            int i = (y0 + y) * sy + (x0 + x) * sx + z0;
            for (int z = 0; z < nz; z++, i++)
            {
                if (cells[i] != 1)
                    continue;

                Mark(rows, 0, x, y, z, x0 + x == 0 ? (byte)0 : cells[i - sx]);
                Mark(rows, 1, x, y, z, x0 + x + 1 == stock.CountX ? (byte)0 : cells[i + sx]);
                Mark(rows, 2, y, z, x, y0 + y == 0 ? (byte)0 : cells[i - sy]);
                Mark(rows, 3, y, z, x, y0 + y + 1 == stock.CountY ? (byte)0 : cells[i + sy]);
                Mark(rows, 4, z, x, y, z0 + z == 0 ? (byte)0 : cells[i - 1]);
                Mark(rows, 5, z, x, y, z0 + z + 1 == stock.CountZ ? (byte)0 : cells[i + 1]);
            }
        }

        Mesh? mesh = null;
        Vector3 origin = new(x0, y0, z0);
        Vector3 World(Vector3 cell) => stock.Min + cell * stock.CellSize;
        for (int row = 0; row < rows.Length; row++)
        {
            while (rows[row] != 0)
            {
                // Grow a horizontal run down the plane while each row covers the entire run.
                int u = BitOperations.TrailingZeroCount(rows[row]);
                int width = BitOperations.TrailingZeroCount(~(rows[row] >> u));
                uint run = ((1u << width) - 1) << u;
                int v = row % Size, height = 0;
                while (v + height < Size && (rows[row + height] & run) == run)
                    rows[row + height++] &= ~run;

                int layer = row / (Size * Size);
                int axis = layer % 6 / 2;
                bool positive = (layer & 1) != 0;
                int depth = row / Size % Size + (positive ? 1 : 0);
                var du = Axes[(axis + 1) % 3];
                var dv = Axes[(axis + 2) % 3];
                var a = origin + depth * Axes[axis] + u * du + v * dv;
                var b = a + width * du;
                var c = b + height * dv;
                var d = a + height * dv;
                uint color = layer < 6 ? 0x98B1C9u : axis == 2 ? 0x25B6A2u : 0x1D988Fu;
                mesh ??= new Mesh();
                if (positive)
                    mesh.Quad(World(a), World(b), World(c), World(d), color);
                else
                    mesh.Quad(World(a), World(d), World(c), World(b), color);
            }
        }
        return mesh;
    }

    private static void Mark(Span<uint> rows, int face, int depth, int u, int v, byte neighbor)
    {
        if (neighbor == 1)
            return;
        if (neighbor == 2)
            face += 6;
        rows[(face * Size + depth) * Size + v] |= 1u << u;
    }
}
