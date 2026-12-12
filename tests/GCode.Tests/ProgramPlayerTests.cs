using System.Numerics;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class ProgramPlayerTests
{
    private static readonly Vector3 Start = new(0, 0, 4);
    private static readonly Cutter Drill = new(CutterKind.Drill, 2, 4, 12);
    private readonly VoxelStock _stock = VoxelStock.Box(new(20, 20, 10), 64);

    [Fact]
    public void Plunge_cuts_during_playback_and_retraction_leaves_the_hole_until_reset()
    {
        var plan = MotionPlan.Create(GCodeParser.Parse("; setup\nG1 Z-6 F300\n\nG0 Z4"), Start);
        var player = new ProgramPlayer(_stock, Drill, plan, Start);
        int original = _stock.RemainingCells;
        Assert.Equal(2, player.NextLine);
        Assert.Null(player.ActiveLine);

        player.Advance(1.2);
        Assert.Equal(-2f, player.Position.Z, 5);
        Assert.Equal(2, player.ActiveLine);
        Assert.Equal(4, player.NextLine);
        int partiallyCut = _stock.RemainingCells;
        Assert.True(partiallyCut < original);

        player.Step();
        int drilled = _stock.RemainingCells;
        Assert.True(drilled < partiallyCut);
        Assert.Null(player.ActiveLine);
        Assert.Equal(4, player.NextLine);
        player.Advance(1);
        Assert.True(player.IsComplete);
        Assert.Null(player.NextLine);
        Assert.Equal(Start, player.Position);
        Assert.Equal(drilled, _stock.RemainingCells);
        Assert.False(_stock.IsSolid(32, 32, 31));
        Assert.True(_stock.IsSolid(32, 32, 0));

        player.Reset();
        Assert.Equal(original, _stock.RemainingCells);
        Assert.True(_stock.IsSolid(32, 32, 31));
        Assert.Equal(2, player.NextLine);
        Assert.Equal(0, player.Progress);
    }

    [Fact]
    public void One_step_finishes_the_whole_drilling_cycle_even_when_partly_played()
    {
        var plan = MotionPlan.Create(GCodeParser.Parse("G81 X5 Z-5 R1 F300\nG80"), Start);
        var player = new ProgramPlayer(_stock, Drill, plan, Start);
        player.Advance(0.1);
        Assert.Equal(1, player.ActiveLine);
        Assert.Equal(2, player.NextLine);
        player.Step();
        Assert.Equal(new Vector3(5, 0, 4), player.Position);
        Assert.False(_stock.IsSolid(48, 32, 31));
        Assert.Null(player.ActiveLine);
        Assert.Equal(2, player.NextLine);
        player.Step();
        Assert.True(player.IsComplete);
    }

    [Fact]
    public void One_frame_can_span_multiple_motions_and_land_exactly_between_lines()
    {
        var middle = new Vector3(3, 0, 4);
        var end = new Vector3(6, 0, 4);
        var player = new ProgramPlayer(_stock, Drill, [
            new(1, Start, Start, 0, false),
            new(2, Start, middle, 0.1, true),
            new(3, middle, end, 0.2, false),
            new(4, end, Start, 0.3, true),
            new(5, Start, Start, 0, false)
        ], Start);

        player.Advance(0.3);
        Assert.Equal(end, player.Position);
        Assert.Null(player.ActiveLine);
        Assert.Equal(4, player.NextLine);
        Assert.Equal(0.5, player.Progress, 10);
        player.Advance(0.15);
        Assert.Equal(middle, player.Position);
        Assert.Equal(4, player.ActiveLine);
        Assert.Equal(5, player.NextLine);
        player.Advance(0.15);
        Assert.True(player.IsComplete);
        Assert.Null(player.NextLine);
        player.Step();
        Assert.Equal(1, player.Progress);
        Assert.Null(player.ActiveLine);
    }

    [Fact]
    public void Empty_plan_is_already_finished_and_rejects_invalid_time()
    {
        var player = new ProgramPlayer(_stock, Drill, [], Start);
        player.Advance(1);
        player.Step();
        Assert.True(player.IsComplete);
        Assert.Null(player.NextLine);
        Assert.Equal(0, player.Progress);
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Advance(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Advance(double.NaN));
    }
}
