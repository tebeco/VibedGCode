using System.Numerics;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCode.Simulation;

namespace GCode.Editor.Features.Machine;

public sealed partial class MachineViewModel : ObservableObject
{
    private static readonly Vector3 Start = new(0, 0, 6);
    private readonly TextDocument _document;
    private readonly Func<Task<string?>> _pickStock;
    private ProgramPlayer? _player;
    private int _initialCells;

    public MachineViewModel(TextDocument document, Func<Task<string?>> pickStock, StockModel? initialModel = null)
    {
        _document = document;
        _pickStock = pickStock;
        Stock = initialModel?.Stock ?? VoxelStock.Box(new(80, 55, 15));
        StockName = initialModel?.Name ?? "Block";
        _initialCells = Stock.RemainingCells;
        Camera.SetTravel(Start, []);
        Camera.Changed += () =>
        {
            OnPropertyChanged(nameof(AxisX));
            OnPropertyChanged(nameof(AxisY));
            OnPropertyChanged(nameof(AxisZ));
        };
        document.TextChanged += (_, _) => InvalidateProgram();
        if (document.TextLength > 0) Prepare();
        NextLine = _player?.NextLine;
    }

    public OrbitCamera Camera { get; } = new();
    public VoxelStock Stock { get; private set; }
    public Cutter Tool { get; private set; } = new(CutterKind.Drill, 2, 8, 18);
    public Vector3 Position => _player?.Position ?? Start;
    public float Spin { get; private set; }
    public IReadOnlyList<double> Speeds { get; } = [.25, .5, 1, 2, 4, 8];
    public IReadOnlyList<CutterKind> Kinds { get; } = [CutterKind.Drill, CutterKind.Mill];
    public IReadOnlyList<int> FluteCounts { get; } = [1, 2, 3];
    internal event Action? FrameChanged;

    [ObservableProperty] public partial bool IsPlaying { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial double Speed { get; set; } = 1;
    [ObservableProperty] public partial double Progress { get; private set; }
    [ObservableProperty] public partial int? ActiveLine { get; private set; }
    [ObservableProperty] public partial int? NextLine { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }
    [ObservableProperty] public partial bool SetupOpen { get; set; }
    [ObservableProperty] public partial string StockName { get; private set; } = "Block";
    [ObservableProperty] public partial decimal? Width { get; set; } = 80;
    [ObservableProperty] public partial decimal? Depth { get; set; } = 55;
    [ObservableProperty] public partial decimal? Thickness { get; set; } = 15;
    [ObservableProperty] public partial CutterKind Kind { get; set; } = CutterKind.Drill;
    [ObservableProperty] public partial int Flutes { get; set; } = 2;
    [ObservableProperty] public partial decimal? Diameter { get; set; } = 8;
    [ObservableProperty] public partial decimal? Length { get; set; } = 18;

    public string StockSize => FormattableString.Invariant(
        $"{Stock.Max.X * 2:0.##} × {Stock.Max.Y * 2:0.##} × {-Stock.Min.Z:0.##} mm");
    public string ToolSize => FormattableString.Invariant($"Ø {Tool.Radius * 2:0.##} × {Tool.CuttingLength:0.##} mm");
    public string Coordinates => FormattableString.Invariant(
        $"X {Position.X:0.00}    Y {Position.Y:0.00}    Z {Position.Z:0.00}");
    public string Removed => $"{(_initialCells - Stock.RemainingCells) * Stock.CellSize.X * Stock.CellSize.Y * Stock.CellSize.Z:0.#} mm³";
    public string PlayLabel => IsPlaying ? "Pause" : Progress >= 1 ? "Replay" : Progress > 0 ? "Resume" : "Play";
    public string LineLabel => ActiveLine is { } n ? $"Line {n}" : Progress >= 1 ? "Complete" : Progress > 0 ? "Paused" : "Ready";
    public string NextLabel => NextLine is { } n ? $"Next  {n}" : "";
    public bool HasError => Error is not null;
    public Avalonia.Point AxisX => Axis(Vector3.UnitX);
    public Avalonia.Point AxisY => Axis(Vector3.UnitY);
    public Avalonia.Point AxisZ => Axis(Vector3.UnitZ);
    private Avalonia.Point Axis(Vector3 axis) =>
        new(44 + 34 * Vector3.Dot(Camera.Right, axis), 44 - 34 * Vector3.Dot(Camera.Up, axis));

    partial void OnIsPlayingChanged(bool value) => OnPropertyChanged(nameof(PlayLabel));
    partial void OnNextLineChanged(int? value) => OnPropertyChanged(nameof(NextLabel));
    partial void OnSetupOpenChanged(bool value)
    {
        if (value) IsPlaying = false;
        Diameter = (decimal)Tool.Radius * 2;
        Length = (decimal)Tool.CuttingLength;
    }

    partial void OnKindChanged(CutterKind value) => ChangeTool(Tool.Radius * 2, Tool.CuttingLength);
    partial void OnFlutesChanged(int value)
    {
        if (value is >= 1 and <= 3)
            ChangeTool(Tool.Radius * 2, Tool.CuttingLength);
    }

    [RelayCommand]
    private void ApplyTool()
    {
        if (Diameter is not (>= .5m and <= 60) || Length is not (>= 1 and <= 150))
        {
            Error = "Enter a diameter of 0.5–60 mm and a cutting length of 1–150 mm.";
            return;
        }
        ChangeTool((float)Diameter.Value, (float)Length.Value);
        SetupOpen = false;
    }

    private void ChangeTool(float diameter, float length)
    {
        Tool = new Cutter(Kind, Flutes, diameter, length);
        OnPropertyChanged(nameof(ToolSize));
        InvalidateProgram();
        Camera.Fit(Start);
    }

    [RelayCommand]
    private void CreateBlock()
    {
        if (Width is not (>= 1 and <= 500) || Depth is not (>= 1 and <= 500) || Thickness is not (>= 1 and <= 500))
        {
            Error = "Enter a width, depth and thickness between 1 and 500 mm.";
            return;
        }
        SetStock(VoxelStock.Box(new((float)Width.Value, (float)Depth.Value, (float)Thickness.Value)), "Block");
    }

    [RelayCommand]
    private async Task ImportStlAsync()
    {
        IsPlaying = false;
        IsLoading = true;
        SetupOpen = false;
        Error = null;
        try
        {
            if (await _pickStock() is not { } path)
                return;
            var model = await Task.Run(() => StockModel.Load(path));
            SetStock(model.Stock, model.Name);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            Error = $"Cannot import model. {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void SetStock(VoxelStock stock, string name)
    {
        Stock = stock;
        _initialCells = stock.RemainingCells;
        StockName = name;
        OnPropertyChanged(nameof(StockSize));
        SetupOpen = false;
        InvalidateProgram();
        Camera.Fit(Start);
    }

    [RelayCommand] private void Center() => Camera.Fit(Position);
    [RelayCommand] private void ResetView() => Camera.Fit(Position, resetAxes: true);

    [RelayCommand]
    private void Play()
    {
        if (IsPlaying)
        {
            IsPlaying = false;
            return;
        }
        if (!Prepare()) return;
        if (_player!.IsComplete) Rewind();
        IsPlaying = true;
    }

    [RelayCommand]
    private void Step()
    {
        IsPlaying = false;
        if (!Prepare()) return;
        _player!.Step();
        Publish();
    }

    [RelayCommand]
    private void Rewind()
    {
        IsPlaying = false;
        Error = null;
        _player?.Reset();
        Spin = 0;
        Publish();
    }

    public void Advance(double elapsedSeconds)
    {
        if (!IsPlaying || _player is null) return;
        _player.Advance(elapsedSeconds * Speed);
        Spin = (Spin - (float)elapsedSeconds * 7) % MathF.Tau;
        if (_player.IsComplete) IsPlaying = false;
        Publish();
    }

    private bool Prepare()
    {
        Error = null;
        SetupOpen = false;
        if (_player is not null) return true;
        try
        {
            var motions = MotionPlan.Create(GCodeParser.Parse(_document.Text), Start);
            if (motions.Count == 0)
                throw new InvalidOperationException("Enter G-code to start playback.");
            _player = new ProgramPlayer(Stock, Tool, motions, Start);
            Camera.SetTravel(Start, motions);
            return true;
        }
        catch (Exception ex) when (ex is GCodeParseException or InvalidOperationException)
        {
            Error = ex.Message;
            return false;
        }
    }

    private void InvalidateProgram()
    {
        if (_player is not null)
            Camera.SetTravel(Start, []);
        _player = null;
        Stock.Reset();
        Rewind();
    }

    private int? FirstLine()
    {
        foreach (var line in _document.Lines)
        {
            try
            {
                if (GCodeParser.Parse(_document.GetText(line)).Count != 0)
                    return line.LineNumber;
            }
            catch (GCodeParseException) { return null; }
        }
        return null;
    }

    private void Publish()
    {
        Progress = _player?.Progress ?? 0;
        ActiveLine = _player?.ActiveLine;
        NextLine = _player is null ? FirstLine() : _player.NextLine;
        OnPropertyChanged(nameof(PlayLabel));
        OnPropertyChanged(nameof(LineLabel));
        OnPropertyChanged(nameof(Coordinates));
        OnPropertyChanged(nameof(Removed));
        FrameChanged?.Invoke();
    }
}
