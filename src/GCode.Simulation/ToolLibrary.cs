namespace GCode.Simulation;

/// <summary>Reusable cutter geometry, independent of the machine's tool numbers.</summary>
public sealed record ToolModel(string Id, string Name, Cutter Cutter);

/// <summary>The shared catalog. A project references selected models by ID in its machine tool sets.</summary>
public static class ToolLibrary
{
    public static IReadOnlyList<ToolModel> Models { get; } =
    [
        new("mill-2", "End mill", new(CutterKind.Mill, 2, 2, 18)),
        new("mill-5", "End mill", new(CutterKind.Mill, 3, 5, 18)),
        new("mill-6", "End mill", new(CutterKind.Mill, 2, 6, 18)),
        new("mill-8", "End mill", new(CutterKind.Mill, 2, 8, 18)),
        new("drill-3", "Drill", new(CutterKind.Drill, 2, 3, 18)),
        new("drill-5", "Drill", new(CutterKind.Drill, 2, 5, 18)),
        new("drill-8", "Drill", new(CutterKind.Drill, 2, 8, 18)),
        new("drill-10", "Drill", new(CutterKind.Drill, 2, 10, 18)),
        new("turn-2", "Cutting tool", new(CutterKind.Turn, 1, 2, 18)),
        new("turn-3", "Cutting tool", new(CutterKind.Turn, 1, 3, 18)),
        new("turn-6", "Cutting tool", new(CutterKind.Turn, 1, 6, 18)),
        new("turn-8", "Cutting tool", new(CutterKind.Turn, 1, 8, 18))
    ];

    public static ToolModel Get(string id) => Models.FirstOrDefault(model => model.Id == id)
        ?? throw new InvalidOperationException($"Unknown ToolModel '{id}' in the tool library.");
}

/// <summary>A numbered instance of a catalog model assigned to one machine in a project.</summary>
public sealed record Tool(int Id, ToolModel Model)
{
    public Cutter Cutter => Model.Cutter;
}

/// <summary>The tools available to programs running on a particular machine definition.</summary>
public sealed class ToolSet
{
    private readonly Dictionary<int, Tool> _byId = [];

    public string Id { get; }
    public MachineDefinition Machine { get; }
    public IReadOnlyList<Tool> Tools { get; }

    public ToolSet(MachineDefinition machine, IReadOnlyList<Tool> tools, string? id = null)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(tools);
        if (tools.Count == 0)
            throw new ArgumentException("A ToolSet requires at least one Tool.", nameof(tools));
        if (id is not null) ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id ?? machine.Name;
        Machine = machine;
        Tools = [.. tools];
        foreach (var tool in Tools)
        {
            if (tool.Id <= 0)
                throw new ArgumentException("Tool IDs must be positive integers.", nameof(tools));
            if (!_byId.TryAdd(tool.Id, tool))
                throw new ArgumentException($"Duplicate tool ID T{tool.Id} on '{machine.Name}'.", nameof(tools));
            if (!machine.Type.Tools.Contains(tool.Cutter.Kind))
                throw new ArgumentException($"Machine '{machine.Name}' cannot use T{tool.Id} ({tool.Model.Id}).", nameof(tools));
        }
    }

    public Tool Get(int id) => _byId.TryGetValue(id, out var tool) ? tool :
        throw new InvalidOperationException($"Tool T{id} is not in the ToolSet for '{Machine.Name}'.");
}
