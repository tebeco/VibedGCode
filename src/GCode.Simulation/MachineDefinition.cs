using System.Numerics;

namespace GCode.Simulation;

/// <summary>Machine family and the tools it can use, independent of axis travel.</summary>
public sealed class MachineType
{
    public static MachineType Mill { get; } = new("Mill", "Mill", CutterKind.Mill);
    public static MachineType Turn { get; } = new("Turn", "Turn", CutterKind.Turn);
    public static IReadOnlyList<MachineType> All { get; } = [Mill, Turn];

    public string Id { get; }
    public string Name { get; }
    public IReadOnlyList<CutterKind> Tools { get; }

    private MachineType(string id, string name, CutterKind primaryTool)
    {
        Id = id;
        Name = name;
        Tools = [primaryTool, CutterKind.Drill];
    }
}

/// <summary>A named machine with maximum absolute tool-tip coordinates in millimeters.</summary>
public sealed record MachineDefinition
{
    public const float DefaultAxisX = 250, DefaultAxisY = 250, DefaultAxisZ = 150;
    public static Vector3 Start => new(0, 0, 6);
    public static MachineDefinition VerticalMill { get; } = new(MachineType.Mill.Id, "Vertical Mill");
    public static MachineDefinition VerticalTurn { get; } = new(MachineType.Turn.Id, "Vertical Turn");

    public MachineType Type { get; }
    public string TypeId => Type.Id;
    public string Name { get; }
    public float AxisX { get; }
    public float AxisY { get; }
    public float AxisZ { get; }

    public MachineDefinition(string typeId, string name, float axisX = DefaultAxisX,
        float axisY = DefaultAxisY, float axisZ = DefaultAxisZ)
    {
        Type = MachineType.All.FirstOrDefault(type => type.Id == typeId)
            ?? throw new ArgumentException($"Unknown machine type '{typeId}'.", nameof(typeId));
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        AxisX = Travel(axisX, nameof(axisX));
        AxisY = Travel(axisY, nameof(axisY));
        AxisZ = Travel(axisZ, nameof(axisZ));

        static float Travel(float value, string parameter) => float.IsFinite(value) && value > 0
            ? value : throw new ArgumentOutOfRangeException(parameter, "Axis travel must be finite and positive.");
    }

    /// <summary>Check all interpolated travel, including arc segments and drilling retracts, before cutting.</summary>
    public IReadOnlyList<Motion> CreatePlan(GCodeProgram program, Cutter tool, Vector3 start) =>
        Plan(program, tool, start, null, null);

    /// <summary>Plan a machining operation with tool selections scoped to this machine.</summary>
    public IReadOnlyList<Motion> CreatePlan(GCodeProgram program, ToolSet toolSet, Tool initialTool, Vector3 start)
    {
        ArgumentNullException.ThrowIfNull(toolSet);
        ArgumentNullException.ThrowIfNull(initialTool);
        if (toolSet.Machine != this || toolSet.Get(initialTool.Id) != initialTool)
            throw new InvalidOperationException($"Tool T{initialTool.Id} must belong to the tool set for {Name}.");
        return Plan(program, initialTool.Cutter, start, toolSet, initialTool);
    }

    private IReadOnlyList<Motion> Plan(GCodeProgram program, Cutter tool, Vector3 start,
        ToolSet? toolSet, Tool? initialTool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (!Type.Tools.Contains(tool.Kind))
            throw new InvalidOperationException($"{Name} cannot use a {tool.Kind} tool.");

        var motions = MotionPlan.Create(program, start, tool.Kind == CutterKind.Turn, toolSet, initialTool);
        CheckTravel(start, start, tool.Kind, 0);
        foreach (var motion in motions)
            CheckTravel(motion.Start, motion.End, motion.Tool?.Cutter.Kind ?? tool.Kind, motion.LineNumber);
        return motions;

        void CheckTravel(Vector3 from, Vector3 point, CutterKind kind, int line)
        {
            string Location() => line == 0 ? "Start" : $"Line {line}";
            if (kind == CutterKind.Turn && (from.Y != 0 || point.Y != 0))
                throw new InvalidOperationException($"{Location()}: Turning uses X and Z only. Use a drill for indexed XY holes.");
            if (Math.Abs(point.X) > AxisX || Math.Abs(point.Y) > AxisY || Math.Abs(point.Z) > AxisZ)
                throw new InvalidOperationException(FormattableString.Invariant(
                    $"{Location()}: Position exceeds {Name} travel (X ±{AxisX}, Y ±{AxisY}, Z ±{AxisZ} mm)."));
        }
    }
}
