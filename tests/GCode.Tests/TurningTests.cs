using System.Numerics;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class TurningTests
{
    private static readonly Cutter Tool = new(CutterKind.Turn, 1, 1, 1);

    [Fact]
    public void Vertical_turn_cuts_a_ring_and_tracks_only_changed_material()
    {
        var stock = VoxelStock.Box(new(21, 21, 10), 21);
        var start = new Vector3(4, 0, -7);
        var end = new Vector3(4, 0, -4);
        int original = stock.RemainingCells;

        Assert.True(stock.Turn(start, end, Tool));
        Assert.Equal((6, 6, 3, 14, 14, 6), stock.ChangedBounds);
        Assert.True(stock.IsCut(14, 10, 3));
        Assert.True(stock.IsCut(10, 6, 6));
        Assert.True(stock.IsCut(13, 13, 3));
        Assert.True(stock.IsSolid(10, 10, 3)); // Inside the ring
        Assert.True(stock.IsSolid(14, 14, 3)); // Outside the ring
        Assert.True(stock.IsSolid(14, 10, 2)); // Below the tip
        Assert.True(stock.IsSolid(14, 10, 7)); // Above the cutting section

        int remaining = stock.RemainingCells;
        Assert.True(remaining < original);
        Assert.False(stock.Cut(end with { X = -4 }, start with { X = -4 }, Tool));
        Assert.Equal(remaining, stock.RemainingCells);
        Assert.Equal(1, stock.Version);
        stock.Reset();
        Assert.Equal(original, stock.RemainingCells);
        Assert.True(stock.IsSolid(14, 10, 3));
        Assert.Equal((0, 0, 0, 20, 20, 9), stock.ChangedBounds);
    }

    [Fact]
    public void Crossing_the_axis_can_cut_two_distinct_depths_independently_of_frame_rate()
    {
        var single = VoxelStock.Box(new(21, 21, 10), 21);
        var animated = VoxelStock.Box(new(21, 21, 10), 21);
        var start = new Vector3(-8, 0, -9.5f);
        var end = new Vector3(8, 0, -1.5f);
        Assert.True(single.Cut(start, end, Tool));
        Assert.True(single.IsCut(14, 10, 2));
        Assert.True(single.IsCut(14, 10, 6));
        Assert.True(single.IsSolid(14, 10, 4));
        Assert.True(single.IsCut(10, 10, 4));
        Assert.False(single.Turn(end, start, Tool));

        var previous = start;
        for (int i = 1; i <= 32; i++)
        {
            var next = Vector3.Lerp(start, end, i / 32f);
            animated.Turn(previous, next, Tool);
            previous = next;
        }
        Assert.True(single.Cells.SequenceEqual(animated.Cells));
    }

    [Fact]
    public void Turning_requires_a_turning_tool_in_the_XZ_plane()
    {
        var stock = VoxelStock.Box(new(10), 10);
        var drill = new Cutter(CutterKind.Drill, 2, 1, 1);
        Assert.Throws<ArgumentException>(() => stock.Turn(Vector3.Zero, -Vector3.UnitZ, drill));
        Assert.Throws<ArgumentException>(() => stock.Turn(Vector3.UnitY, -Vector3.UnitZ, Tool));
        Assert.Throws<ArgumentException>(() => stock.Cut(-Vector3.UnitZ, Vector3.UnitY, Tool));
        Assert.Equal(0, stock.Version);
    }
}
