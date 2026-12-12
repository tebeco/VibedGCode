using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCode.Editor.Features.Documents;
using GCode.Editor.Features.Machine;
using GCode.Simulation;

namespace GCode.Editor.Features.Explorer;

/// <summary>Project navigation, open source tabs and the live machine's numbered tools.</summary>
public sealed partial class ExplorerViewModel : ObservableObject
{
    private readonly MachineViewModel _machine;
    public DocumentViewModel Files { get; }
    public ObservableCollection<SourceTab> Tabs { get; } = [];
    public IReadOnlyList<ToolItem> Library { get; }

    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DockColumn))]
    public partial bool IsPinned { get; set; } = true;
    public int DockColumn => IsPinned ? 1 : 0;
    [ObservableProperty] public partial bool IsLibrary { get; private set; } = true;
    [ObservableProperty] public partial GCodeProject? Project { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<MachiningItem> Playlist { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<MachineItem> Machines { get; private set; } = [];
    [ObservableProperty] public partial MachineItem? CurrentMachine { get; private set; }
    [ObservableProperty] public partial ToolItem? MountedTool { get; private set; }
    [ObservableProperty] public partial SourceTab? SelectedTab { get; private set; }
    [ObservableProperty] public partial bool IsXml { get; private set; }
    [ObservableProperty] public partial bool ShowPlaybackLines { get; private set; } = true;

    public ExplorerViewModel(DocumentViewModel files, MachineViewModel machine)
    {
        Files = files;
        _machine = machine;
        Library = ToolLibrary.Models.Select(model =>
            new ToolItem(model, null, () => machine.InspectTool(model, null, null))).ToArray();
        files.ProjectOpenedAsync = OpenAsync;
        files.ProjectClosed += () => Load(null);
        files.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(files.IsEditingProject)) return;
            machine.EditLocked = files.IsEditingProject;
            UpdatePlaybackLines();
        };
        machine.FollowProgram += FollowProgram;
        machine.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(machine.Definition) && Project is not null)
            {
                CurrentMachine = Machines.FirstOrDefault(item => item.Definition == machine.Definition);
                HighlightTool();
            }
            if (e.PropertyName == nameof(machine.ActiveTool)) HighlightTool();
        };
    }

    internal void Start(GCodeProject project)
    {
        Files.SetProjectPath(project.FilePath);
        Load(project);
    }

    private async Task OpenAsync(GCodeProject project)
    {
        bool reloading = Project?.FilePath == project.FilePath;
        string? reopen = reloading ? SelectedTab?.FilePath : null;
        // A program may appear several times, and XML edits can reorder the setups.
        string? previousId = reloading ? Playlist.FirstOrDefault(p => p.IsCurrent)?.Machining.Id : null;
        Load(project, reloading);
        if (previousId is not null)
        {
            int index = Playlist.TakeWhile(item => item.Machining.Id != previousId).Count();
            if (index > 0 && index < Playlist.Count) await _machine.SeekMachiningAsync(index);
        }
        if (Tabs.FirstOrDefault(t => t.FilePath == reopen) is { } tab) Select(tab);
    }

    private void Load(GCodeProject? project, bool reloading = false)
    {
        var openPaths = reloading ? Tabs.Select(t => t.FilePath).ToHashSet() : [];
        Project = project;
        SelectedTab = null;
        Tabs.Clear();
        IsXml = false;
        CurrentMachine = null;
        MountedTool = null;
        IsLibrary = project is null;
        if (!reloading) IsOpen = project is not null;
        if (project is null)
        {
            Machines = [];
            Playlist = [];
            ShowPlaybackLines = true;
            _machine.SetProject(null);
            return;
        }

        Machines = project.Machines.Select(definition =>
        {
            var set = project.ToolSets.FirstOrDefault(s => s.Machine == definition);
            var tools = set?.Tools.Select(tool => new ToolItem(tool.Model, tool.Id,
                () => _machine.InspectTool(tool.Model, definition, tool.Id))).ToArray() ?? [];
            return new MachineItem(definition, tools, new RelayCommand(() =>
                _machine.InspectMachine(definition, set?.Tools[0])));
        }).ToArray();
        Playlist = project.Playlist.Select((machining, index) =>
            new MachiningItem(machining, index, () => _machine.SeekMachiningAsync(index))).ToArray();
        OpenTab(project.FilePath, project.Source, xml: true);
        foreach (var machining in project.Playlist)
            if (openPaths.Contains(machining.GCode.FilePath)) OpenTab(machining.GCode.FilePath, machining.GCode.Source);

        _machine.SetProject(project);
    }

    private void FollowProgram()
    {
        var current = Playlist[_machine.MachiningIndex];
        if (!current.IsCurrent)
        {
            foreach (var item in Playlist) item.IsCurrent = item == current;
            CurrentMachine = Machines.First(m => m.Definition == current.Machining.MachineDefinition);
            HighlightTool();
        }
        Select(OpenTab(current.Machining.GCode.FilePath, current.Machining.GCode.Source), follow: true);
    }

    private void HighlightTool()
    {
        if (MountedTool is not null) MountedTool.IsActive = false;
        MountedTool = CurrentMachine?.Tools.FirstOrDefault(item => item.Id == _machine.ActiveTool?.Id);
        if (MountedTool is not null) MountedTool.IsActive = true;
    }

    private SourceTab OpenTab(string path, string source, bool xml = false)
    {
        var tab = Tabs.FirstOrDefault(item => item.FilePath == path);
        if (tab is not null) return tab;
        tab = new SourceTab(path, source, xml, item => Select(item), CloseTab);
        Tabs.Add(tab);
        return tab;
    }

    private void Select(SourceTab tab, bool follow = false)
    {
        if (Files.IsEditingProject) return;
        if (!follow) _machine.Pause();
        if (SelectedTab != tab)
        {
            if (SelectedTab is not null) SelectedTab.IsSelected = false;
            SelectedTab = tab;
            tab.IsSelected = true;
            IsXml = tab.IsXml;
            Files.SetText(tab.Source);
        }
        UpdatePlaybackLines();
    }

    private void UpdatePlaybackLines() => ShowPlaybackLines = Project is null ||
        (!Files.IsEditingProject && !IsXml && _machine.MachiningIndex >= 0 &&
         _machine.MachiningIndex < Playlist.Count && SelectedTab?.FilePath == Playlist[_machine.MachiningIndex].Machining.GCode.FilePath);

    private void CloseTab(SourceTab tab)
    {
        if (Files.IsEditingProject || tab.IsXml) return;
        if (SelectedTab == tab) Select(Tabs[Tabs.IndexOf(tab) - 1]);
        Tabs.Remove(tab);
    }

    [RelayCommand] private void ShowProject() => IsLibrary = false;
    [RelayCommand] private void ShowLibrary() => IsLibrary = true;
    [RelayCommand] private void TogglePanel() => IsOpen = !IsOpen;
    [RelayCommand] private void TogglePin() => IsPinned = !IsPinned;
    [RelayCommand] private void ProjectSource() => Select(Tabs[0]);
    [RelayCommand] private void Stock() => _machine.InspectStock();

    [RelayCommand]
    private void Edit()
    {
        if (SelectedTab is null || Files.IsEditingProject) return;
        _machine.Pause();
        Files.BeginEdit(SelectedTab.FilePath);
    }

    [RelayCommand]
    private Task EndEditAsync() => Files.EndEditAsync(SelectedTab!.Source);
}
