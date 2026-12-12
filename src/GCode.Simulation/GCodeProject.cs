using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GCode.Simulation;

/// <summary>The workpiece source and the face to mount upwards in this setup.</summary>
public abstract record MachiningInput(StockFace Face)
{
    public sealed record Stl(string Name, StockFace Face) : MachiningInput(Face);
    public sealed record Output(string MachiningId, StockFace Face) : MachiningInput(Face);
}

public sealed record GCodeSource(string FilePath, string Source);

/// <summary>One setup in the chain, with its own program and a tool set bound to a single machine.</summary>
public sealed record Machining(string Id, MachiningInput InputModel, ToolSet ToolSet, Tool InitialTool,
    GCodeSource GCode, IReadOnlyList<Motion> Motions)
{
    public MachineDefinition MachineDefinition => ToolSet.Machine;
}

/// <summary>An STL solid, reusable machine definitions and an ordered chain of machining operations.</summary>
public sealed class GCodeProject
{
    private const int MaxXmlCharacters = 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, throwOnInvalidBytes: true);

    public string FilePath { get; }
    public string Source { get; }
    public string ModelPath { get; }
    public StockModel Model { get; }
    public IReadOnlyList<MachineDefinition> Machines { get; }
    public IReadOnlyList<ToolSet> ToolSets { get; }
    public IReadOnlyList<Machining> Playlist { get; }

    /// <summary>Resolves Includes relative to the project and validates each setup before playback.</summary>
    public static GCodeProject Load(string path) => new(Path.GetFullPath(path), null, string.Empty);

    /// <summary>Validate a pending project or G-code edit, including each setup referencing the same file.</summary>
    public static GCodeProject Load(string path, string editedPath, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(Path.GetFullPath(path), Path.GetFullPath(editedPath), text);
    }

    private GCodeProject(string path, string? editedPath, string text)
    {
        FilePath = path;
        string directory = Path.GetDirectoryName(path)!;
        string Resolve(XElement item) => Path.GetFullPath(Required(item, "Include"), directory);

        Source = editedPath == path ? text : ReadXmlSource(path);
        var root = ReadXml(Source, "Project");
        Validate(root, ["ItemGroup", "ToolSet", "Playlist"]);
        var items = Single(root, "ItemGroup");
        var playlist = Single(root, "Playlist");
        Validate(items, ["Stl", "MachineDefinition"]);
        if (playlist.Element("Pass") is not null)
            throw new InvalidDataException("Replace each <Pass> with a named <Machining> referencing its ToolSet, " +
                "with <InputModel> and <GCode> children.");
        Validate(playlist, ["Machining"]);
        var stl = Single(items, "Stl");
        Validate(stl, [], "Include", "Name");
        string stlName = Attribute(stl, "Name", "Stock");

        var machines = new Dictionary<string, MachineDefinition>(StringComparer.Ordinal);
        foreach (var item in items.Elements("MachineDefinition"))
        {
            Validate(item, [], "Include");
            string file = Resolve(item);
            var machine = ReadReference(file, () => ReadMachine(file));
            if (!machines.TryAdd(machine.Name, machine))
                throw new InvalidDataException($"Duplicate machine definition '{machine.Name}'.");
        }
        if (machines.Count == 0)
            throw new InvalidDataException("Include at least one MachineDefinition.");
        Machines = [.. machines.Values];

        var toolSets = new Dictionary<string, ToolSet>(StringComparer.Ordinal);
        var equipped = new HashSet<string>(StringComparer.Ordinal);
        var toolIds = new HashSet<int>();
        foreach (var item in root.Elements("ToolSet"))
        {
            Validate(item, ["Tool"], "Id", "MachineDefinition");
            string id = Required(item, "Id");
            string name = Required(item, "MachineDefinition");
            if (!machines.TryGetValue(name, out var machine))
                throw new InvalidDataException($"Unknown machine definition '{name}' in ToolSet '{id}'.");
            var set = ReadReference($"ToolSet '{id}' for '{name}'", () =>
                new ToolSet(machine, item.Elements("Tool").Select(ReadTool).ToArray(), id));
            if (!toolSets.TryAdd(id, set))
                throw new InvalidDataException($"Duplicate ToolSet ID '{id}'.");
            if (!equipped.Add(name))
                throw new InvalidDataException($"Duplicate ToolSet for machine '{name}'.");
            foreach (var tool in set.Tools)
                if (!toolIds.Add(tool.Id))
                    throw new InvalidDataException($"Duplicate tool ID T{tool.Id}. Assign each ID to only one machine.");
        }
        ToolSets = [.. toolSets.Values];

        var operations = new List<Machining>();
        var machiningIds = new HashSet<string>(StringComparer.Ordinal);
        int remainingMotions = 1_000_000;
        long remainingBytes = 64 * 1024 * 1024;
        foreach (var item in playlist.Elements("Machining"))
        {
            string label = $"Machining {operations.Count + 1}";
            if (item.Attribute("Id") is { } id) label += $" '{id.Value}'";
            if (item.Element("GCode")?.Attribute("Include") is { } file) label += $" ({file.Value})";
            operations.Add(ReadReference(label, () => ReadMachining(item)));
        }
        if (operations.Count == 0)
            throw new InvalidDataException("Include at least one Machining in the Playlist.");
        if (editedPath is not null && editedPath != path && operations.All(o => o.GCode.FilePath != editedPath))
            throw new InvalidDataException($"The project no longer references '{editedPath}'. Reopen the project before saving.");
        Playlist = operations.AsReadOnly();

        ModelPath = Resolve(stl);
        Model = ReadReference(ModelPath, () => StockModel.Load(ModelPath));

        Machining ReadMachining(XElement item)
        {
            Validate(item, ["InputModel", "GCode"], "Id", "MachineDefinition", "ToolSet");
            string id = Required(item, "Id");
            if (!machiningIds.Add(id))
                throw new InvalidDataException($"Duplicate Machining ID '{id}'.");
            string name = Required(item, "MachineDefinition");
            if (!machines.TryGetValue(name, out var machine))
                throw new InvalidDataException($"Unknown machine definition '{name}'.");
            string setId = Required(item, "ToolSet");
            if (!toolSets.TryGetValue(setId, out var set))
                throw new InvalidDataException($"Unknown ToolSet '{setId}'.");
            if (set.Machine != machine)
                throw new InvalidDataException($"ToolSet '{setId}' belongs to '{set.Machine.Name}' and cannot be used on '{name}'.");

            var input = ReadInput(Single(item, "InputModel"), stlName, operations.LastOrDefault()?.Id);
            var code = Single(item, "GCode");
            Validate(code, [], "Include", "ToolId");
            string file = Resolve(code);
            var initialTool = code.Attribute("ToolId") is null ? set.Tools[0] : set.Get(ToolId(code, "ToolId"));
            string source = ReadProgram(file);
            var motions = machine.CreatePlan(GCodeParser.Parse(source), set, initialTool, MachineDefinition.Start);
            if (motions.Count == 0)
                throw new InvalidDataException("The G-code file has no executable blocks.");
            remainingMotions -= motions.Count;
            if (remainingMotions < 0)
                throw new InvalidDataException("Playlist exceeds one million motion segments.");
            return new Machining(id, input, set, initialTool, new GCodeSource(file, source), motions);
        }

        string ReadProgram(string file)
        {
            using var stream = file == editedPath ? null : File.OpenRead(file);
            remainingBytes -= stream?.Length ?? Utf8.GetByteCount(text);
            if (remainingBytes < 0)
                throw new InvalidDataException("Playlist exceeds 64 MiB of G-code.");
            if (stream is null) return text;
            using var reader = new StreamReader(stream, Utf8);
            return reader.ReadToEnd();
        }
    }

    private static MachiningInput ReadInput(XElement item, string stlName, string? previousId)
    {
        Validate(item, [], "Stl", "Output", "Face");
        string value = Attribute(item, "Face", nameof(StockFace.Top));
        if (!Enum.TryParse<StockFace>(value, out var face) || Enum.GetName(face) != value)
            throw new InvalidDataException($"Unknown Face '{value}'. Use Top, Bottom, Front, Back, Left or Right.");

        if (previousId is null)
        {
            if (item.Attribute("Output") is not null || Required(item, "Stl") != stlName)
                throw new InvalidDataException($"The first InputModel must reference only Stl='{stlName}'.");
            return new MachiningInput.Stl(stlName, face);
        }
        if (item.Attribute("Stl") is not null || Required(item, "Output") != previousId)
            throw new InvalidDataException($"InputModel must reference the previous Machining with Output='{previousId}'.");
        return new MachiningInput.Output(previousId, face);
    }

    private static MachineDefinition ReadMachine(string file)
    {
        var machine = ReadXml(ReadXmlSource(file), "MachineDefinition");
        Validate(machine, [], "TypeId", "Name", "AxisX", "AxisY", "AxisZ");
        return new(Required(machine, "TypeId"), Required(machine, "Name"),
            Number(machine, "AxisX", MachineDefinition.DefaultAxisX),
            Number(machine, "AxisY", MachineDefinition.DefaultAxisY),
            Number(machine, "AxisZ", MachineDefinition.DefaultAxisZ));
    }

    private static Tool ReadTool(XElement item)
    {
        Validate(item, [], "Id", "ToolModel");
        return new(ToolId(item, "Id"), ToolLibrary.Get(Required(item, "ToolModel")));
    }

    private static int ToolId(XElement item, XName name) =>
        int.TryParse(Required(item, name), NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0
            ? id : throw new InvalidDataException($"'{name}' must be a positive integer tool ID.");

    private static T ReadReference<T>(string label, Func<T> load)
    {
        try { return load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                   or ArgumentException or GCodeParseException or InvalidOperationException)
        {
            throw new InvalidDataException($"{label}: {ex.Message}", ex);
        }
    }

    private static string ReadXmlSource(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > MaxXmlCharacters * 4 + 4)
            throw new InvalidDataException("XML exceeds the project size limit.");
        using var reader = new StreamReader(file, Utf8);
        return reader.ReadToEnd();
    }

    private static XElement ReadXml(string source, XName expected)
    {
        try
        {
            using var input = new StringReader(source);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxXmlCharacters
            });
            var root = XDocument.Load(reader).Root!;
            if (root.Name != expected)
                throw new InvalidDataException($"Expected <{expected}> as the root element.");
            return root;
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    private static void Validate(XElement element, XName[] children, params XName[] attributes)
    {
        foreach (var child in element.Elements())
            if (!children.Contains(child.Name))
                throw new InvalidDataException($"Unexpected <{child.Name}> in <{element.Name}>.");
        foreach (var attribute in element.Attributes())
            if (!attributes.Contains(attribute.Name))
                throw new InvalidDataException($"Unexpected attribute '{attribute.Name}' on <{element.Name}>.");
        if (element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw new InvalidDataException($"Unexpected text in <{element.Name}>.");
    }

    private static XElement Single(XElement parent, XName name) =>
        parent.Elements(name).Take(2).ToArray() is [var item] ? item :
            throw new InvalidDataException($"Expected exactly one <{name}> in <{parent.Name}>.");

    private static string Required(XElement item, XName name) =>
        item.Attribute(name)?.Value.Trim() is { Length: > 0 } value ? value :
            throw new InvalidDataException($"<{item.Name}> requires a nonempty '{name}' attribute.");

    private static string Attribute(XElement item, XName name, string fallback) =>
        item.Attribute(name) is null ? fallback : Required(item, name);

    private static float Number(XElement item, XName name, float fallback)
    {
        if (item.Attribute(name) is not { } value) return fallback;
        if (float.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
            && float.IsFinite(number))
            return number;
        throw new InvalidDataException($"'{name}' must be a finite number.");
    }
}
