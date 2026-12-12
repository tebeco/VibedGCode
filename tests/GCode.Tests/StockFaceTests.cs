using System.Numerics;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class StockFaceTests
{
    private static readonly Cutter Mill = new(CutterKind.Mill, 1, .5f, .5f);

    [Theory]
    [InlineData(StockFace.Top,    10, 7, 5, 2, 1, 3)]
    [InlineData(StockFace.Bottom, 10, 7, 5, 2, 5, 1)]
    [InlineData(StockFace.Front,  10, 5, 7, 2, 3, 5)]
    [InlineData(StockFace.Back,   10, 5, 7, 7, 3, 1)]
    [InlineData(StockFace.Left,    7, 5, 10, 5, 3, 7)]
    [InlineData(StockFace.Right,   7, 5, 10, 1, 3, 2)]
    public void Face_is_absolute_from_every_previous_mount(StockFace face, int nx, int ny, int nz,
        int x, int y, int z)
    {
        // Distinct axis lengths and pitches expose both transposition and resampling errors.
        var stock = VoxelStock.Box(new(10, 7.25f, 4.75f), 10);
        var tip = stock.Min + new Vector3(2.5f, 1.5f, 3.5f) * stock.CellSize - .25f * Vector3.UnitZ;
        Assert.True(stock.Cut(tip, tip, Mill));
        var marked = stock.Cells.ToArray();
        int remaining = stock.RemainingCells;

        foreach (var previous in Enum.GetValues<StockFace>())
        {
            stock.Orient(previous);
            int version = stock.Version;
            stock.Orient(face);
            Assert.Equal(face, stock.Face);
            Assert.Equal(version + (previous == face ? 0 : 1), stock.Version);
            Assert.Equal((nx, ny, nz), (stock.CountX, stock.CountY, stock.CountZ));
            Assert.Equal(new Vector3(-Length(nx) / 2, -Length(ny) / 2, -Length(nz)), stock.Min);
            Assert.Equal(new Vector3(Length(nx) / 2, Length(ny) / 2, 0), stock.Max);
            Assert.Equal(new Vector3(Length(nx) / nx, Length(ny) / ny, Length(nz) / nz), stock.CellSize);
            Assert.True(stock.IsCut(x, y, z));
            Assert.Equal(remaining, stock.RemainingCells);
            if (previous != face)
                Assert.Equal((0, 0, 0, nx - 1, ny - 1, nz - 1), stock.ChangedBounds);
            stock.Orient(StockFace.Top);
            Assert.True(stock.Cells.SequenceEqual(marked));
        }

        static float Length(int count) => count switch { 10 => 10, 7 => 7.25f, 5 => 4.75f, _ => throw new ArgumentException() };
    }

    [Fact]
    public void Cutting_each_face_at_local_Z_zero_preserves_six_distinct_features()
    {
        var stock = VoxelStock.Box(new(10, 8, 6), 10);
        var start = new Vector3(.5f, .5f, 0);
        foreach (var face in Enum.GetValues<StockFace>())
        {
            stock.Orient(face);
            Assert.True(stock.Cut(start, start - Vector3.UnitZ, Mill));
        }

        stock.Orient(StockFace.Top);
        Assert.Equal(10 * 8 * 6 - 6, stock.RemainingCells);
        Assert.True(stock.IsCut(5, 4, 5)); // Top
        Assert.True(stock.IsCut(5, 3, 0)); // Bottom
        Assert.True(stock.IsCut(5, 0, 3)); // Front
        Assert.True(stock.IsCut(4, 7, 3)); // Back
        Assert.True(stock.IsCut(0, 3, 3)); // Left
        Assert.True(stock.IsCut(9, 4, 3)); // Right
    }

    [Fact]
    public void Original_copy_and_reset_restore_the_initial_face_and_preserve_mesh_voids()
    {
        var x = 10 * Vector3.UnitX;
        var y = 8 * Vector3.UnitY;
        var z = 6 * Vector3.UnitZ;
        var stock = VoxelStock.FromMesh(
            [new(default, y, x), new(default, x, z), new(default, z, y), new(x, y, z)], 10);
        var original = stock.Cells.ToArray();
        int initial = stock.RemainingCells;
        var tip = stock.Min + new Vector3(.5f, .5f, .25f);
        Assert.True(stock.Cut(tip, tip, Mill));
        stock.Orient(StockFace.Right);
        int version = stock.Version;

        var copy = stock.OriginalCopy();
        Assert.Equal(StockFace.Top, copy.Face);
        Assert.Equal(initial, copy.RemainingCells);
        Assert.True(copy.Cells.SequenceEqual(original));
        Assert.Equal(StockFace.Right, stock.Face);
        Assert.Equal(initial - 1, stock.RemainingCells);
        Assert.True(stock.IsCut(0, 0, 0));
        Assert.Equal(version, stock.Version);

        stock.Reset();
        Assert.Equal(StockFace.Top, stock.Face);
        Assert.Equal(initial, stock.RemainingCells);
        Assert.True(stock.Cells.SequenceEqual(original));
        Assert.Equal((0, 0, 0, 9, 7, 5), stock.ChangedBounds);
        Assert.Equal(version + 1, stock.Version);
    }

    [Fact]
    public void Invalid_mount_leaves_stock_unchanged_and_an_uncut_stock_still_resets_to_top()
    {
        var stock = VoxelStock.Box(new(10, 8, 6), 10);
        stock.Orient(StockFace.Left);
        Assert.Throws<ArgumentOutOfRangeException>(() => stock.Orient((StockFace)100));
        Assert.Equal(StockFace.Left, stock.Face);
        Assert.Equal(1, stock.Version);
        stock.Reset();
        Assert.Equal(StockFace.Top, stock.Face);
        Assert.Equal(2, stock.Version);
        Assert.Equal((10, 8, 6), (stock.CountX, stock.CountY, stock.CountZ));
    }
}
