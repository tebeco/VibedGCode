using System.Xml.Linq;
using GCode.Editor.Features.Documents;
using GCode.Simulation;
using Xunit;

namespace GCode.Editor.Tests;

[Collection<EditorCollection>]
public sealed class ProjectEditingTests(EditorSession session) : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private readonly Dialogs _dialogs = new();
    private string ProjectPath => Path.Combine(_folder.FullName, "compact-plate.gcodeproj");

    private WorkspaceViewModel Open()
    {
        string examples = Path.Combine(AppContext.BaseDirectory, "examples");
        foreach (string file in Directory.EnumerateFiles(examples, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(_folder.FullName, Path.GetRelativePath(examples, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        return new WorkspaceViewModel(_dialogs, () => throw new InvalidOperationException(),
            initialProject: GCodeProject.Load(ProjectPath));
    }

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public Task Saving_a_removed_program_preserves_the_pending_edit_and_file() => session.OnUIThread(async () =>
    {
        var workspace = Open();
        var tab = workspace.Explorer.SelectedTab!;
        workspace.Explorer.EditCommand.Execute(null);
        workspace.Document.Text = "G90";
        File.WriteAllText(ProjectPath, File.ReadAllText(ProjectPath).Replace("mill.gcode", "drill.gcode"));

        await workspace.Files.SaveCommand.ExecuteAsync(null);

        Assert.Contains("no longer references", _dialogs.Error);
        Assert.Equal(tab.Source, File.ReadAllText(tab.FilePath));
        Assert.Equal("G90", workspace.Document.Text);
        Assert.True(workspace.Files.IsModified);
    });

    [Fact]
    public Task Saving_a_program_updates_the_selected_machining_without_overwriting_the_project() =>
        session.OnUIThread(async () =>
        {
            var workspace = Open();
            var explorer = workspace.Explorer;
            string xml = File.ReadAllText(ProjectPath);
            await explorer.Playlist[1].SelectCommand.ExecuteAsync(null);
            explorer.EditCommand.Execute(null);
            string path = Path.Combine(_folder.FullName, "holes.gcode");
            Assert.Equal(path, workspace.Files.EditPath);
            Assert.True(workspace.Completion.IsEnabled);
            Assert.False(explorer.ShowPlaybackLines);
            const string source = "T3 M6\nG81 X-20 Y-12 R2 Z-7 F420\nG80\nM30";
            workspace.Document.Text = source;

            // Navigation and playback cannot replace the buffer during an edit.
            explorer.ProjectSourceCommand.Execute(null);
            explorer.Playlist[0].SelectCommand.Execute(null);
            workspace.Machine.PlayCommand.Execute(null);
            Assert.False(workspace.Machine.IsPlaying);
            Assert.Equal(source, workspace.Document.Text);
            await workspace.Files.SaveCommand.ExecuteAsync(null);

            Assert.Null(_dialogs.Error);
            Assert.Equal(xml, File.ReadAllText(ProjectPath));
            Assert.Equal(source, File.ReadAllText(path));
            Assert.Equal(source, explorer.SelectedTab?.Source);
            Assert.Equal(source, explorer.Playlist[1].Machining.GCode.Source);
            Assert.Equal(1, workspace.Machine.MachiningIndex);
            Assert.True(workspace.Files.IsReadOnly);
            Assert.False(workspace.Files.IsModified);
            Assert.True(explorer.ShowPlaybackLines);
            Assert.Equal(2, workspace.Machine.ActiveTool?.Id);
            workspace.Machine.StepCommand.Execute(null);
            Assert.Equal(3, workspace.Machine.ActiveTool?.Id);
        });

    [Fact]
    public Task Inserting_a_setup_keeps_the_selected_machining_by_ID_even_with_shared_G_code() =>
        session.OnUIThread(async () =>
        {
            var workspace = Open();
            var explorer = workspace.Explorer;
            explorer.ProjectSourceCommand.Execute(null);
            explorer.EditCommand.Execute(null);
            var xml = XDocument.Parse(workspace.Document.Text);
            var slot = xml.Descendants("Machining").First();
            var underside = new XElement(slot);
            underside.SetAttributeValue("Id", "Underside");
            underside.Element("InputModel")!.SetAttributeValue("Face", "Bottom");
            slot.AddBeforeSelf(underside);
            slot.Element("InputModel")!.ReplaceWith(new XElement("InputModel", new XAttribute("Output", "Underside")));
            workspace.Document.Text = xml.ToString();
            await workspace.Files.SaveCommand.ExecuteAsync(null);

            Assert.Null(_dialogs.Error);
            Assert.Equal("Slot", Assert.Single(explorer.Playlist, row => row.IsCurrent).Machining.Id);
            Assert.True(explorer.IsXml);
            var machine = workspace.Machine;
            Assert.Equal(StockFace.Top, machine.Stock.Face);
            int remaining = machine.Stock.RemainingCells;
            machine.RewindCommand.Execute(null);
            Assert.Equal("Underside", Assert.Single(explorer.Playlist, row => row.IsCurrent).Machining.Id);
            Assert.Equal(StockFace.Bottom, machine.Stock.Face);
            Assert.True(machine.Stock.RemainingCells > remaining);
        });

    [Fact]
    public Task Saving_project_XML_updates_tool_geometry_and_keeps_the_XML_tab_open() =>
        session.OnUIThread(async () =>
        {
            var workspace = Open();
            var explorer = workspace.Explorer;
            var program = explorer.SelectedTab!;
            explorer.ProjectSourceCommand.Execute(null);
            explorer.EditCommand.Execute(null);
            Assert.Equal(ProjectPath, workspace.Files.EditPath);
            Assert.True(workspace.Problems.IsXml);
            Assert.False(workspace.Completion.IsEnabled);
            string xml = workspace.Document.Text.Replace("mill-5", "mill-6");
            workspace.Document.Text = xml;
            await workspace.Files.SaveCommand.ExecuteAsync(null);

            Assert.Null(_dialogs.Error);
            Assert.Equal(xml, File.ReadAllText(ProjectPath));
            Assert.Equal(program.Source, File.ReadAllText(program.FilePath));
            Assert.True(explorer.IsXml);
            Assert.Equal(xml, workspace.Document.Text);
            Assert.Equal("mill-6", explorer.Playlist[0].Machining.InitialTool.Model.Id);
            Assert.Equal(3f, workspace.Machine.Tool.Radius);
            Assert.False(workspace.Files.IsModified);
            workspace.Machine.StepCommand.Execute(null);
            Assert.False(explorer.IsXml);
            Assert.Equal(program.Source, workspace.Document.Text);
        });

    [Theory]
    [InlineData(true, "<Project>")]
    [InlineData(false, "T3 M6\nM30")] // T3 belongs to Bench Mill, not Long Mill.
    public Task A_failed_save_preserves_the_edit_the_previous_plan_and_the_file(bool xml, string invalid) =>
        session.OnUIThread(async () =>
        {
            var workspace = Open();
            var explorer = workspace.Explorer;
            if (xml) explorer.ProjectSourceCommand.Execute(null);
            var tab = explorer.SelectedTab!;
            var plan = explorer.Project;
            var before = File.ReadAllBytes(tab.FilePath);
            explorer.EditCommand.Execute(null);
            workspace.Document.Text = invalid;

            await workspace.Files.SaveCommand.ExecuteAsync(null);

            Assert.NotNull(_dialogs.Error);
            if (!xml) Assert.Contains("T3", _dialogs.Error);
            Assert.Same(plan, explorer.Project);
            Assert.Same(tab, explorer.SelectedTab);
            Assert.Equal(before, File.ReadAllBytes(tab.FilePath));
            Assert.Equal(invalid, workspace.Document.Text);
            Assert.True(workspace.Files.IsModified);
            Assert.True(workspace.Files.IsEditingProject);
            Assert.True(workspace.Files.SaveCommand.CanExecute(null));
        });

    [Theory]
    [InlineData(SaveChoice.Cancel)]
    [InlineData(SaveChoice.Discard)]
    [InlineData(SaveChoice.Save)]
    public Task Ending_an_edit_prompts_for_the_program_and_respects_the_choice(SaveChoice choice) =>
        session.OnUIThread(async () =>
        {
            var workspace = Open();
            var tab = workspace.Explorer.SelectedTab!;
            workspace.Explorer.EditCommand.Execute(null);
            string edited = tab.Source + "\n; new comment";
            workspace.Document.Text = edited;
            _dialogs.Choice = choice;
            await workspace.Explorer.EndEditCommand.ExecuteAsync(null);

            Assert.Equal(tab.Name, _dialogs.PromptedFile);
            Assert.Null(_dialogs.Error);
            Assert.Equal(choice == SaveChoice.Save ? edited : tab.Source, File.ReadAllText(tab.FilePath));
            Assert.Equal(choice == SaveChoice.Discard ? tab.Source : edited, workspace.Document.Text);
            Assert.Equal(choice == SaveChoice.Cancel, workspace.Files.IsEditingProject);
            Assert.Equal(choice == SaveChoice.Cancel, workspace.Files.IsModified);
        });

    private sealed class Dialogs : IDocumentDialogs
    {
        public SaveChoice Choice { get; set; }
        public string? PromptedFile { get; private set; }
        public string? Error { get; private set; }
        public Task<string?> OpenPathAsync() => throw new InvalidOperationException();
        public Task<string?> SavePathAsync(string suggestedName) => throw new InvalidOperationException();
        public Task<SaveChoice> ConfirmSaveAsync(string fileName)
        {
            PromptedFile = fileName;
            return Task.FromResult(Choice);
        }

        public Task ShowErrorAsync(string message)
        {
            Error = message;
            return Task.CompletedTask;
        }
    }
}
