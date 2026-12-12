using System.Numerics;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class VoxelStockTests
{
    [Fact]
    public void Drilled_hole_survives_retraction_until_reset()
    {
        var stock = VoxelStock.Box(new(16, 16, 8), 64);
        var drill = new Cutter(CutterKind.Drill, 2, 4, 6);
        var above = new Vector3(0, 0, 2);
        var bottom = new Vector3(0, 0, -5);
        int original = stock.RemainingCells;

        Assert.False(stock.Cut(above, above + Vector3.UnitX, drill));
        Assert.True(stock.Cut(above, bottom, drill));
        int drilled = stock.RemainingCells;
        int version = stock.Version;
        Assert.True(drilled < original);

        Assert.False(stock.Cut(bottom, above, drill));
        Assert.Equal(drilled, stock.RemainingCells);
        Assert.Equal(version, stock.Version);
        Assert.True(stock.IsCut(32, 32, 31));
        Assert.False(stock.IsSolid(32, 32, 22));
        Assert.True(stock.IsSolid(32, 32, 9)); // Below the tip
        Assert.True(stock.IsSolid(44, 32, 31)); // Beyond the cutting radius

        stock.Reset();
        Assert.True(stock.Version > version);
        Assert.Equal(original, stock.RemainingCells);
        Assert.True(stock.IsSolid(32, 32, 31));
        Assert.False(stock.IsCut(32, 32, 31));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void Mill_sweeps_a_continuous_channel_only_with_its_cutting_section(bool diagonal, int flutes)
    {
        var stock = VoxelStock.Box(new(16, 16, 8), 64);
        var mill = new Cutter(CutterKind.Mill, flutes, 1.5f, 2);
        var start = new Vector3(-10, diagonal ? -10 : 0, -6);
        var end = new Vector3(10, diagonal ? 10 : 0, diagonal ? -3 : -6);

        Assert.True(stock.Cut(start, end, mill));
        for (int x = 0; x < stock.CountX; x++)
        {
            float center = stock.Min.X + (x + 0.5f) * stock.CellSize.X;
            var tip = Vector3.Lerp(start, end, (center - start.X) / (end.X - start.X));
            int y = diagonal ? x : stock.CountY / 2;
            int layer = (int)((tip.Z - stock.Min.Z) / stock.CellSize.Z);
            Assert.True(stock.IsSolid(x, y, layer - 3)); // Below the cutter
            Assert.True(stock.IsCut(x, y, layer + 4));
            Assert.True(stock.IsSolid(x, y, layer + 11)); // Non-cutting shank
        }
    }

    [Fact]
    public void Drill_leaves_a_tapered_floor_where_the_mill_leaves_a_flat_floor()
    {
        var drilled = VoxelStock.Box(new(16, 16, 8), 64);
        var milled = VoxelStock.Box(new(16, 16, 8), 64);
        var tip = new Vector3(0.125f, 0.125f, -5); // Aligned with a voxel center in XY
        var above = tip + 7 * Vector3.UnitZ;

        drilled.Cut(above, tip, new Cutter(CutterKind.Drill, 2, 6, 6));
        milled.Cut(above, tip, new Cutter(CutterKind.Mill, 2, 6, 6));

        Assert.True(drilled.IsCut(32, 32, 12));
        Assert.True(drilled.IsSolid(41, 32, 12));
        Assert.True(drilled.IsCut(41, 32, 25));
        Assert.True(milled.IsCut(41, 32, 12));
        Assert.True(milled.IsSolid(41, 32, 11));
    }

    [Fact]
    public void Sloping_drill_sweep_is_independent_of_playback_frame_rate()
    {
        var single = VoxelStock.Box(new(16, 16, 8), 64);
        var animated = VoxelStock.Box(new(16, 16, 8), 64);
        var drill = new Cutter(CutterKind.Drill, 3, 3.25f, 4);
        var start = new Vector3(-6, -2, -6);
        var end = new Vector3(6, 3, -2);
        Assert.True(single.Cut(start, end, drill));
        var previous = start;
        for (int i = 1; i <= 32; i++)
        {
            var next = Vector3.Lerp(start, end, i / 32f);
            animated.Cut(previous, next, drill);
            previous = next;
        }

        Assert.True(single.Cells.SequenceEqual(animated.Cells));
        Assert.False(single.Cut(end, start, drill));
    }

    [Fact]
    public void Update_bounds_cover_new_cuts_and_reset_restores_the_whole_stock()
    {
        var stock = VoxelStock.Box(new(8), 8);
        var tool = new Cutter(CutterKind.Mill, 1, 1, 2);
        var center = new Vector3(.5f, -1.5f, -4);
        Assert.True(stock.Cut(center, center, tool));
        Assert.Equal((4, 2, 4, 4, 2, 5), stock.ChangedBounds);
        Assert.Equal(2, stock.Cells[(2 * 8 + 4) * 8 + 4]);
        stock.Reset();
        Assert.Equal((0, 0, 0, 7, 7, 7), stock.ChangedBounds);
    }

    [Fact]
    public void Mesh_import_recenters_stock_and_counts_shared_diagonal_crossings_once()
    {
        var corner = new Vector3(80, -20, 70);
        var outer = Cube(corner, 8);
        var inner = Cube(corner + new Vector3(2), 4).Select(t => new Triangle(t.A, t.C, t.B));
        var stock = VoxelStock.FromMesh([.. outer, .. inner], 48);

        Assert.Equal(new Vector3(-4, -4, -8), stock.Min);
        Assert.Equal(new Vector3(4, 4, 0), stock.Max);
        Assert.Equal(48 * 48 * 48 - 24 * 24 * 24, stock.RemainingCells);
        Assert.True(stock.IsSolid(24, 24, 47));
        Assert.False(stock.IsSolid(24, 24, 24));
        Assert.False(stock.IsCut(24, 24, 24)); // The original cavity is not a cut
        Assert.True(stock.IsSolid(24, 24, 0));
        Assert.False(stock.IsSolid(24, 24, -1));
    }

    [Fact]
    public void Mesh_missing_a_face_is_rejected()
    {
        var openCube = Cube(Vector3.Zero, 8)[..^2];
        Assert.Throws<InvalidDataException>(() => VoxelStock.FromMesh(openCube, 48));
    }

    private static Triangle[] Cube(Vector3 a, float size)
    {
        var x = size * Vector3.UnitX;
        var y = size * Vector3.UnitY;
        var z = size * Vector3.UnitZ;
        var faces = new List<Triangle>();
        void Face(Vector3 origin, Vector3 u, Vector3 v)
        {
            faces.Add(new(origin, origin + u, origin + u + v));
            faces.Add(new(origin, origin + u + v, origin + v));
        }

        Face(a, y, x);
        Face(a, x, z);
        Face(a, z, y);
        Face(a + x, y, z);
        Face(a + y, z, x);
        Face(a + z, x, y);
        return faces.ToArray();
    }
}
