using System.Numerics;

namespace GCode.Simulation;

/// <summary>Advances the simulated cutter along a timed plan, independently of the UI clock.</summary>
public sealed class ProgramPlayer
{
    private readonly VoxelStock _stock;
    private readonly Cutter _tool;
    private readonly IReadOnlyList<Motion> _motions;
    private readonly Vector3 _start;
    private readonly double _duration;
    private int _index;
    private int _nextLineIndex;
    private double _completedSeconds;
    private double _segmentSeconds;

    /// <summary>Creates a player at the initial tool tip with the supplied stock.</summary>
    public ProgramPlayer(VoxelStock stock, Cutter tool, IReadOnlyList<Motion> motions, Vector3 start)
    {
        _stock = stock;
        _tool = tool;
        _motions = motions;
        _start = Position = start;
        foreach (var motion in motions)
        {
            if (!double.IsFinite(motion.Seconds) || motion.Seconds < 0)
                throw new ArgumentOutOfRangeException(nameof(motions), "Motion durations must be finite and nonnegative.");
            _duration += motion.Seconds;
        }
    }

    /// <summary>Current tool-tip position in millimeters.</summary>
    public Vector3 Position { get; private set; }

    /// <summary>One-based line being executed, or null between source lines.</summary>
    public int? ActiveLine => _index < _nextLineIndex ? _motions[_index].LineNumber : null;

    /// <summary>Next distinct source line still to start, skipping any intervening comments.</summary>
    public int? NextLine => _nextLineIndex < _motions.Count ? _motions[_nextLineIndex].LineNumber : null;

    /// <summary>Fraction of planned time completed, from zero to one.</summary>
    public double Progress => IsComplete && _motions.Count != 0 ? 1 :
        _duration > 0 ? Math.Clamp((_completedSeconds + _segmentSeconds) / _duration, 0, 1) : 0;

    /// <summary>True when no motions remain.</summary>
    public bool IsComplete => _index == _motions.Count;

    /// <summary>Consumes simulated seconds, carrying unused time over to subsequent motions.</summary>
    public void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));

        // Consume zero-duration blocks at a boundary even if the frame has no time left.
        while (!IsComplete && (seconds > 0 || _motions[_index].Seconds == 0))
        {
            BeginLine();
            var motion = _motions[_index];
            double remaining = motion.Seconds - _segmentSeconds;
            // Avoid leaving a rounding residue on either side of a frame boundary.
            const double tolerance = 1e-10;
            if (seconds < remaining - tolerance)
            {
                _segmentSeconds += seconds;
                MoveTo(Vector3.Lerp(motion.Start, motion.End, (float)(_segmentSeconds / motion.Seconds)));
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
        Position = _start;
        _index = _nextLineIndex = 0;
        _completedSeconds = _segmentSeconds = 0;
    }

    private void BeginLine()
    {
        while (_nextLineIndex < _motions.Count && _motions[_nextLineIndex].LineNumber == _motions[_index].LineNumber)
            _nextLineIndex++;
    }

    private void FinishSegment()
    {
        var motion = _motions[_index++];
        MoveTo(motion.End);
        _completedSeconds += motion.Seconds;
        _segmentSeconds = 0;
    }

    private void MoveTo(Vector3 target)
    {
        if (target != Position)
            _stock.Cut(Position, target, _tool);
        Position = target;
    }
}
