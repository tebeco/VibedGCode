using System.Numerics;

namespace GCode.Simulation;

/// <summary>One straight segment of tool-tip travel in millimeters, or a pause if its endpoints coincide.</summary>
public sealed record Motion(int LineNumber, Vector3 Start, Vector3 End, double Seconds, bool Rapid)
{
    /// <summary>Mounted tool for this segment. Standalone previews use the manually chosen cutter.</summary>
    public Tool? Tool { get; init; }
}

/// <summary>Converts source blocks to timed moves. Segments of one arc or cycle share a source line.</summary>
public static class MotionPlan
{
    /// <summary>Plans a three-axis preview from the supplied tip position in millimeters.</summary>
    /// <exception cref="InvalidOperationException">A block uses unsupported or inconsistent motion parameters.</exception>
    public static IReadOnlyList<Motion> Create(GCodeProgram program, Vector3 start) =>
        Create(program, start, false, null, null);

    internal static IReadOnlyList<Motion> Create(GCodeProgram program, Vector3 start, bool turning,
        ToolSet? toolSet, Tool? initialTool)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (!float.IsFinite(start.LengthSquared()))
            throw new ArgumentOutOfRangeException(nameof(start));

        var planner = new Planner(start, turning, toolSet, initialTool);
        foreach (var block in program)
        {
            planner.Add(block);
            if (block.HasCode('M', 2) || block.HasCode('M', 30))
                break;
        }

        return planner.Moves.AsReadOnly();
    }

    private sealed class Planner(Vector3 start, bool turning, ToolSet? toolSet, Tool? initialTool)
    {
        private const double RapidRate = 3000;
        private const double BlockPause = 0.18;
        private Vector3 _position = start;
        private Tool? _mounted = initialTool;
        private Tool? _selected;
        private int _line;
        private int _mode; // Default to G0.
        private bool _incremental;
        private double _unit = 1;
        private double _feed = 600;
        private bool _returnToInitial = true;
        private DrillCycle? _cycle;
        private sealed record DrillCycle(float InitialZ, float RetractZ, float BottomZ);

        public List<Motion> Moves { get; } = [];

        public void Add(GCodeBlock block)
        {
            _line = block.LineNumber;
            // M6 applies before motion and plane selection in the same block, regardless of word order.
            if (toolSet is not null)
                SelectTool(block, toolSet);
            int? motion = null;
            bool dwell = false;
            if ((block.HasCode('G', 20) && block.HasCode('G', 21)) ||
                (block.HasCode('G', 90) && block.HasCode('G', 91)) ||
                (block.HasCode('G', 98) && block.HasCode('G', 99)))
                throw Error("Conflicting modes in the same block.");
            foreach (var word in block.Words)
            {
                switch (word)
                {
                    case ('G', 0 or 1 or 2 or 3 or 80 or 81):
                        if (motion.HasValue)
                            throw Error("Multiple motion commands in one block.");
                        motion = (int)word.Value;
                        break;
                    case ('G', 4): dwell = true; break;
                    case ('G', 20 or 21): _unit = word.Value == 20 ? 25.4 : 1; break;
                    case ('G', 90 or 91): _incremental = word.Value == 91; break;
                    case ('G', 98 or 99): _returnToInitial = word.Value == 98; break;
                    // Fixed plane per tool, no compensation, relative arc centers and feed per minute.
                    case ('G', 17) when !turning:
                    case ('G', 18) when turning:
                    case ('J', _) when !turning:
                    case ('K', _) when turning:
                    case ('G', 40 or 49 or 91.1m or 94):
                    case ('M', 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 30):
                    case ('N' or 'O' or 'S' or 'T' or 'F' or 'X' or 'Y' or 'Z' or 'I' or 'L' or 'R' or 'P', _):
                        break;
                    default: throw Error($"Unsupported simulation word {word}.");
                }
            }

            if (block['F'] is { } feed)
                _feed = feed > 0 ? (double)feed * _unit : throw Error("Feed rate must be positive.");

            bool axes = block.X.HasValue || block.Y.HasValue || block.Z.HasValue;
            bool center = block['I'].HasValue || block[turning ? 'K' : 'J'].HasValue;
            bool drillParameters = block['R'].HasValue || block['L'].HasValue;
            if (dwell)
            {
                if (axes || center || drillParameters || motion.HasValue || block['P'] is not { } seconds || seconds < 0)
                    throw Error("Use G4 P with a nonnegative duration in seconds on its own line.");
                Append(_position, (double)seconds, false);
                return;
            }

            _mode = motion ?? _mode;
            if (_mode != 81)
                _cycle = null;
            if (block['P'].HasValue || (_mode != 81 && drillParameters) || (_mode is not (2 or 3) && center))
                throw Error(turning ? "Unexpected motion parameter. Use I/K for XZ arcs and P for G4."
                    : "Unexpected motion parameter. Use I/J for XY arcs, R/L for G81 and P for G4.");

            int before = Moves.Count;
            if (_mode == 81 && (axes || drillParameters || motion.HasValue))
            {
                if (turning)
                    throw Error("Select a drill for G81 on the turning machine.");
                Drill(block);
            }
            else if (_mode is 2 or 3 && (axes || center))
                Arc(block);
            else if (axes)
            {
                if (_mode == 80)
                    throw Error("Specify a motion command after G80.");
                Move(Target(block), _mode == 0);
            }

            // Mode changes and zero-length moves still get a visible turn in the player.
            if (Moves.Count == before)
                Append(_position, BlockPause, _mode == 0);
        }

        private void SelectTool(GCodeBlock block, ToolSet tools)
        {
            bool select = false, change = false;
            foreach (var word in block.Words)
            {
                if (word.Letter == 'T')
                {
                    if (select)
                        throw Error("Multiple tool selections in one block.");
                    select = true;
                    if (word.Value is <= 0 or > int.MaxValue || word.Value != decimal.Truncate(word.Value))
                        throw Error("T requires a positive integer tool ID.");
                    try { _selected = tools.Get((int)word.Value); }
                    catch (InvalidOperationException ex) { throw Error(ex.Message); }
                }
                else if (word is ('M', 6))
                {
                    if (change)
                        throw Error("Multiple tool changes in one block.");
                    change = true;
                }
            }

            if (!change) return;
            _mounted = _selected ?? throw Error("M6 requires a tool selected with T.");
            _selected = null;
            turning = _mounted.Cutter.Kind == CutterKind.Turn;
        }

        private float Distance(decimal value) => (float)((double)value * _unit);
        private float Axis(decimal? value, float old) => value.HasValue
            ? Distance(value.Value) + (_incremental ? old : 0) : old;

        private Vector3 Target(GCodeBlock block) =>
            new(Axis(block.X, _position.X), Axis(block.Y, _position.Y), Axis(block.Z, _position.Z));

        private void Move(Vector3 end, bool rapid)
        {
            if (end == _position)
                return;
            double distance = Vector3.Distance(_position, end);
            if (!double.IsFinite(distance))
                throw Error("Coordinates exceed the supported range.");
            Append(end, distance * 60 / (rapid ? RapidRate : _feed), rapid);
        }

        private void Append(Vector3 end, double seconds, bool rapid)
        {
            // Repeated cycles and arcs can expand a small input into a very large plan.
            if (Moves.Count >= 1_000_000)
                throw Error("Preview exceeds one million motion segments.");
            Moves.Add(new(_line, _position, end, seconds, rapid) { Tool = _mounted });
            _position = end;
        }

        private void Drill(GCodeBlock block)
        {
            float initial = _cycle?.InitialZ ?? _position.Z;
            float retract = block['R'] is { } r ? Axis(r, _position.Z)
                : _cycle?.RetractZ ?? throw Error("G81 requires an R retract plane.");
            float bottom = block.Z is { } z ? Axis(z, retract)
                : _cycle?.BottomZ ?? throw Error("G81 requires a Z depth.");
            if (bottom >= retract)
                throw Error("G81 depth must be below its retract plane.");
            decimal repeat = block['L'] ?? 1;
            if (repeat is < 1 or > 10000 || repeat != decimal.Truncate(repeat))
                throw Error("G81 repeat count L must be an integer from 1 to 10000.");

            _cycle = new(initial, retract, bottom);
            float clear = _returnToInitial ? Math.Max(initial, retract) : retract;
            if (_position.Z < retract)
                Move(_position with { Z = retract }, true);

            for (int i = 0; i < (int)repeat; i++)
            {
                Move(Target(block) with { Z = _position.Z }, true);
                Move(_position with { Z = retract }, true);
                Move(_position with { Z = bottom }, false);
                Move(_position with { Z = clear }, true);
            }
        }

        private void Arc(GCodeBlock block)
        {
            // Use a right-handed coordinate frame. G18 rotates about +Y, so its plane axes are Z then X.
            Vector3 InPlane(Vector3 p) => turning ? new(p.Z, p.X, p.Y) : p;
            var origin = InPlane(_position);
            var end = Target(block);
            var target = InPlane(end);
            double i = Distance(block[turning ? 'K' : 'I'] ?? 0);
            double j = Distance(block[turning ? 'I' : 'J'] ?? 0);
            double cx = origin.X + i, cy = origin.Y + j;
            double radius = double.Hypot(i, j);
            if (radius == 0)
                throw Error(turning ? "An XZ arc needs a nonzero I or K center offset."
                    : "An XY arc needs a nonzero I or J center offset.");
            if (Math.Abs(double.Hypot(target.X - cx, target.Y - cy) - radius) > Math.Max(0.01, radius * 0.001))
                throw Error("Arc endpoint is not on the circle defined by the center offsets.");

            double first = Math.Atan2(-j, -i);
            double sweep = Math.Atan2(target.Y - cy, target.X - cx) - first;
            if (target.X == origin.X && target.Y == origin.Y)
                sweep = 0;
            if (_mode == 2 && sweep >= 0)
                sweep -= Math.Tau;
            if (_mode == 3 && sweep <= 0)
                sweep += Math.Tau;

            // Bound chord error to 0.02 mm, with at most five degrees between points.
            double angle = Math.Min(Math.PI / 36, 2 * Math.Acos(Math.Max(-1, 1 - 0.02 / radius)));
            double segments = Math.Ceiling(Math.Abs(sweep) / angle);
            if (!double.IsFinite(segments) || segments > 10000)
                throw Error("Arc exceeds the supported preview resolution.");
            for (int n = 1; n < segments; n++)
            {
                double t = n / segments;
                var (sin, cos) = Math.SinCos(first + sweep * t);
                var point = new Vector3((float)(cx + radius * cos), (float)(cy + radius * sin),
                    (float)(origin.Z + (target.Z - origin.Z) * t));
                Move(turning ? new(point.Y, point.Z, point.X) : point, false);
            }
            Move(end, false);
        }

        private InvalidOperationException Error(string reason) => new($"Line {_line}: {reason}");
    }
}
