using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCode.Simulation;

namespace GCode.Editor.Features.Machine;

public enum PreviewKind { Playback, Stock, Machine, Tool }

public sealed partial class MachineViewModel
{
    private MachineDefinition? _previewMachine;
    private Cutter? _previewTool;
    private VoxelStock? _previewStock;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Inspecting), nameof(ShowMachiningLabel))]
    public partial PreviewKind Preview { get; private set; }
    [ObservableProperty] public partial string PreviewTitle { get; private set; } = "";
    [ObservableProperty] public partial string PreviewDetails { get; private set; } = "";
    public bool Inspecting => Preview != PreviewKind.Playback;
    public bool ShowMachiningLabel => IsProject && !Inspecting;

    internal void InspectStock()
    {
        var original = _project!.Model.Stock.OriginalCopy();
        Inspect(PreviewKind.Stock, StockName, FormatSize(original), stock: original);
    }

    internal void InspectMachine(MachineDefinition machine, Tool? tool)
    {
        var cutter = tool?.Cutter ?? new Cutter(machine.Type.Tools[0], 1, 8, 18);
        Inspect(PreviewKind.Machine, machine.Name, FormattableString.Invariant(
            $"{machine.Type.Name}   ·   X ±{machine.AxisX}   Y ±{machine.AxisY}   Z ±{machine.AxisZ} mm"), machine, cutter);
    }

    internal void InspectTool(ToolModel model, MachineDefinition? machine, int? id)
    {
        var tool = model.Cutter;
        string title = id is null ? model.Name : $"T{id}   ·   {model.Name}   ·   {machine!.Name}";
        string size = FormattableString.Invariant($"Ø {tool.Radius * 2:0.##} × {tool.CuttingLength:0.##} mm");
        string flutes = tool.Kind == CutterKind.Turn ? "" : $"   ·   Flutes  {tool.Flutes}";
        Inspect(PreviewKind.Tool, title, $"{model.Id}   ·   {size}{flutes}", machine, tool);
    }

    private void Inspect(PreviewKind kind, string title, string details, MachineDefinition? machine = null,
        Cutter? cutter = null, VoxelStock? stock = null)
    {
        Pause();
        SetupOpen = false;
        PreviewTitle = title;
        PreviewDetails = details;
        _previewMachine = machine;
        _previewTool = cutter;
        _previewStock = stock;
        Preview = kind;
        OnPropertyChanged(nameof(Definition));
        Camera.Fit(Position);
    }

    [RelayCommand]
    internal void ReturnToPlayback()
    {
        if (!Inspecting) return;
        _previewMachine = null;
        _previewTool = null;
        _previewStock = null;
        Preview = PreviewKind.Playback;
        OnPropertyChanged(nameof(Definition));
        Camera.Fit(Position);
    }
}
