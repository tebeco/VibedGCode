using System.Diagnostics;
using System.Numerics;

namespace GCode.Simulation;

/// <summary>Advances one or more timed programs over a single workpiece, independently of the UI clock.</summary>
public sealed class ProgramPlayer
{
    private readonly VoxelStock _stock;
    private readonly IReadOnlyList<Plan> _plans;
    private readonly record struct Plan(Cutter Cutter, IReadOnlyList<Motion> Motions, StockFace Face, Tool? InitialTool = null);
    private IReadOnlyList<Motion> Motions => _plans[MachiningIndex].Motions;
    private readonly Vector3 _start;
    private readonly double _duration;
    private int _index;
    private int _nextLineIndex;
    private double _completedSeconds;
    private double _segmentSeconds;

    /// <summary>Creates a player at the initial tool tip with the supplied stock.</summary>
    public ProgramPlayer(VoxelStock stock, Cutter tool, IReadOnlyList<Motion> motions, Vector3 start)
        : this(stock, [new Plan(tool, motions, stock.Face)], start) { }

    /// <summary>Loads the original stock once and remounts each machining output for the next operation.</summary>
    public ProgramPlayer(GCodeProject project)
        : this(project.Model.Stock, project.Playlist.Select(p => new Plan(p.InitialTool.Cutter,
            p.Motions, p.InputModel.Face, p.InitialTool)).ToArray(), MachineDefinition.Start, resetStock: true) { }

    private ProgramPlayer(VoxelStock stock, IReadOnlyList<Plan> plans, Vector3 start, bool resetStock = false)
    {
        _stock = stock;
        _plans = plans;
        _start = start;
        foreach (var machining in plans)
        foreach (var motion in machining.Motions)
        {
            if (!double.IsFinite(motion.Seconds) || motion.Seconds < 0)
                throw new ArgumentOutOfRangeException(nameof(plans), "Motion durations must be finite and nonnegative.");
            _duration += motion.Seconds;
        }
        if (resetStock) stock.Reset();
        BeginMachining(0);
    }

    /// <summary>Zero-based index in the playlist, remaining on its last operation after completion.</summary>
    public int MachiningIndex { get; private set; }

    /// <summary>Tool currently mounted by the project, or null in a manual preview.</summary>
    public Tool? ActiveTool { get; private set; }

    /// <summary>Current tool-tip position in millimeters.</summary>
    public Vector3 Position { get; private set; }

    /// <summary>One-based line being executed, or null between source lines.</summary>
    public int? ActiveLine => _index < _nextLineIndex ? Motions[_index].LineNumber : null;

    /// <summary>Next distinct source line still to start, skipping any intervening comments.</summary>
    public int? NextLine => _nextLineIndex < Motions.Count ? Motions[_nextLineIndex].LineNumber : null;

    /// <summary>Fraction of planned time completed, from zero to one.</summary>
    public double Progress => IsComplete && Motions.Count != 0 ? 1 :
        _duration > 0 ? Math.Clamp((_completedSeconds + _segmentSeconds) / _duration, 0, 1) : 0;

    /// <summary>True when no motions remain.</summary>
    public bool IsComplete => _index == Motions.Count;

    /// <summary>Consumes simulated seconds, carrying unused time over to subsequent motions.</summary>
    public void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));

        // Consume zero-duration blocks at a boundary even if the frame has no time left.
        while (!IsComplete && (seconds > 0 || Motions[_index].Seconds == 0))
        {
            BeginLine();
            var motion = Motions[_index];
            double remaining = motion.Seconds - _segmentSeconds;
            // Avoid leaving a rounding residue on either side of a frame boundary.
            const double tolerance = 1e-10;
            if (seconds < remaining - tolerance)
            {
                _segmentSeconds += seconds;
                MoveTo(motion, Vector3.Lerp(motion.Start, motion.End, (float)(_segmentSeconds / motion.Seconds)));
                return;
            }

            FinishSegment();
            seconds -= remaining;
            if (seconds < tolerance)
                seconds = 0;
        }
    }

    /// <summary>Finishes the active or next source line, including all segments of an arc or cycle.</summary>
    public void Step()
    {
        BeginLine();
        while (_index < _nextLineIndex)
            FinishSegment();
    }

    /// <summary>Restores the original stock, tip position and program cursor.</summary>
    public void Reset()
    {
        _stock.Reset();
        BeginMachining(0);
        _completedSeconds = _segmentSeconds = 0;
    }

    /// <summary>Restore the input to a machining operation by applying every preceding program to the original stock.</summary>
    public async Task SeekMachiningAsync(int index, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _plans.Count);
        cancellationToken.ThrowIfCancellationRequested();
        Reset();
        // Yield between batches of sweeps so the editor can repaint even for long programs.
        // Stock stays on the calling context, just as it does during normal playback.
        var timer = Stopwatch.StartNew();
        while (MachiningIndex < index)
        {
            FinishSegment();
            if (MachiningIndex == index || timer.ElapsedMilliseconds < 16) continue;
            _nextLineIndex = _index;
            await Task.Delay(1, cancellationToken);
            timer.Restart();
        }
    }

    private void BeginMachining(int index)
    {
        MachiningIndex = index;
        // The loader guarantees a linear input chain. Remount the existing cells,
        // keeping all earlier cuts in the coordinate system of the original STL.
        _stock.Orient(_plans[index].Face);
        ActiveTool = _plans[index].InitialTool;
        // A setup change never cuts a path from the previous tool's final position.
        Position = _start;
        _index = _nextLineIndex = 0;
    }

    private void BeginLine()
    {
        while (_nextLineIndex < Motions.Count && Motions[_nextLineIndex].LineNumber == Motions[_index].LineNumber)
            _nextLineIndex++;
    }

    private void FinishSegment()
    {
        var motion = Motions[_index++];
        MoveTo(motion, motion.End);
        _completedSeconds += motion.Seconds;
        _segmentSeconds = 0;
        if (_index == Motions.Count && MachiningIndex + 1 < _plans.Count)
            BeginMachining(MachiningIndex + 1);
    }

    private void MoveTo(Motion motion, Vector3 target)
    {
        ActiveTool = motion.Tool;
        if (target != Position)
            _stock.Cut(Position, target, ActiveTool?.Cutter ?? _plans[MachiningIndex].Cutter);
        Position = target;
    }
}
