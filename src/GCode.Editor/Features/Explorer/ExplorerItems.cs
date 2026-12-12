using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCode.Simulation;

namespace GCode.Editor.Features.Explorer;

public sealed partial class SourceTab : ObservableObject
{
    public string FilePath { get; }
    public string Name => Path.GetFileName(FilePath);
    public string Source { get; }
    public bool IsXml { get; }
    public IRelayCommand SelectCommand { get; }
    public IRelayCommand CloseCommand { get; }
    [ObservableProperty] public partial bool IsSelected { get; internal set; }

    internal SourceTab(string filePath, string source, bool xml, Action<SourceTab> select, Action<SourceTab> close)
    {
        FilePath = filePath;
        Source = source;
        IsXml = xml;
        SelectCommand = new RelayCommand(() => select(this));
        CloseCommand = new RelayCommand(() => close(this));
    }
}

public sealed partial class MachiningItem(Machining machining, int index, Func<Task> select) : ObservableObject
{
    public Machining Machining { get; } = machining;
    public string Program => $"{Machining.MachineDefinition.Name} · {Path.GetFileName(Machining.GCode.FilePath)}";
    public string Details
    {
        get
        {
            string input = Machining.InputModel switch
            {
                MachiningInput.Stl stl => $"STL {stl.Name}",
                MachiningInput.Output output => output.MachiningId,
                _ => throw new InvalidOperationException()
            };
            return $"{input} → {Machining.Id}  ·  {Machining.InputModel.Face} face\n" +
                $"{Machining.MachineDefinition.Name}  ·  {Machining.ToolSet.Id}  ·  T{Machining.InitialTool.Id}\n{Machining.GCode.FilePath}";
        }
    }
    public string Number { get; } = (index + 1).ToString("00");
    public IAsyncRelayCommand SelectCommand { get; } = new AsyncRelayCommand(select);
    [ObservableProperty] public partial bool IsCurrent { get; internal set; }
}

public sealed record MachineItem(MachineDefinition Definition, IReadOnlyList<ToolItem> Tools, IRelayCommand InspectCommand);

public sealed partial class ToolItem(ToolModel model, int? id, Action inspect) : ObservableObject
{
    public ToolModel Model { get; } = model;
    public int? Id { get; } = id;
    public string Number => $"T{Id}";
    public string Diameter => FormattableString.Invariant($"Ø {Model.Cutter.Radius * 2:0.##} mm");
    public IRelayCommand InspectCommand { get; } = new RelayCommand(inspect);
    [ObservableProperty] public partial bool IsActive { get; internal set; }
}
