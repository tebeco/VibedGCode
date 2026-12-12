# GCode

Edit G-code on the right and watch the tool remove material in the 3D machine
on the left. Choose a mill or a vertical turning machine, drill on either, or
[run several programs on one STL](#run-a-project). Drag the divider to resize the views. The Avalonia editor includes
syntax highlighting, autocomplete and live error reporting. You can also use the
[parser library](#parser-library) independently or connect another editor to
the [language server](#language-server).

![Drill demo paused after three holes. The current line is teal and the next line is amber.](docs/images/gcode-editor.png)

## Desktop editor

With the **.NET 11 SDK** installed, run this command from the repository root.

```sh
dotnet run --project src/GCode.Editor -c Release
```

### Open a model at startup

Pass `--model <path>` after the `dotnet run` separator. To start with the
[example plate](examples/stock.stl) already loaded, run

```sh
dotnet run --project src/GCode.Editor -c Release -- --model Example.stl
```

Replace `Example.stl` with an absolute or relative path to your own model.
Quote paths containing spaces, for example `--model "parts/test plate.stl"`.
The editor looks in your working directory first. For a bare filename, it
also checks the application directory, where the build includes `Example.stl`.

The loader identifies ASCII and binary STL by file contents. Unsupported
formats and unreadable files produce an error before the window opens.
The drill program stays loaded and paused on **Vertical Mill**. Omit `--model`
for the rectangular block.

### Run a project

Select **Open** and choose [plate.gcodeproj](examples/plate.gcodeproj), or launch it directly.

```sh
dotnet run --project src/GCode.Editor -c Release -- --project examples/plate.gcodeproj
```

Press **Play** to machine a [150 × 84 × 20 mm plate](examples/large-plate/blank.stl)
with rounded corners and beveled edges. The 12 operations cover **all six faces**
in about **6 min 17 s** at 1×. Both mill stages use the same Long Mill definition
and tool set.

| Steps | Machine | Face | Operations |
| --- | --- | --- | --- |
| 1–2 | Long Mill | Top | Cut the perimeter channel, then pilot and enlarge eight mounting holes. |
| 3–5 | Vertical Turn | Top | Turn the recess and seal groove, bore the hub and drill a bolt circle. |
| 6 | Long Mill | Bottom | Finish the mounting holes from below and mill an oval seating groove. |
| 7–8 | Long Mill | Front, back | Use the same program to cut three slots and two holes on each long edge. |
| 9–10 | Long Mill | Left, right | Drill two holes and mill a locating slot on each end. |
| 11–12 | Long Mill | Top | Mill two mirrored pockets and reuse T1 to counterbore the mounting holes. |

**Step** advances one source line at a time. The editor follows the active
file, and the progress bar and **Removed** counter cover the whole playlist.
**Rewind** restores the original STL and returns to the first setup.
For a shorter run, open [compact-plate.gcodeproj](examples/compact-plate.gcodeproj)
to play four top-face operations on the 80 × 55 × 15 mm plate in about 49 seconds.

![The finished plate back on Long Mill with a recessed hub, bolt circle, side pockets and eight counterbores](docs/images/plate-project.png)

Each `Machining` starts at (0, 0, 6) mm with fresh G-code modes. M2 and M30
end only that program. The next setup takes the preceding output and mounts
the requested face upwards. All cuts remain in the workpiece. Changing setups
leaves no connecting cut.

### Machining another face

Select **FrontSlots** in the playlist to jump to the first edge operation.
The editor applies the six earlier programs, then presents the front edge to
the tool. **BackSlots** reuses [side-slots.gcode](examples/large-plate/side-slots.gcode)
on the opposite edge. The two operations have separate IDs and share a source tab.

![Front slots cut into the long edge with the previous underside groove still visible](docs/images/front-slots.png)

`Face` is absolute relative to the original STL axes. The simulator centers
the mounted bounding box in XY and puts its upper plane at Z = 0. Negative
local Z goes into the workpiece. Each row gives the directions of the local
axes in the original model.

| Face | Local X | Local Y | Local Z (outward) |
| --- | --- | --- | --- |
| Top | +X | +Y | +Z |
| Bottom | +X | −Y | −Z |
| Front | +X | +Z | −Y |
| Back | −X | +Z | +Y |
| Left | −Y | +Z | −X |
| Right | +Y | +Z | +X |

These six mountings rearrange the existing voxel grid without resampling
it. Camera rotation changes only the view.

### Explorer and editor tabs

**Explorer** toggles the right panel. Pin it to reserve space, or unpin it to
overlay the editor and hide it when the pointer leaves.

- Select the **project filename** to view the XML. Select a **playlist entry** to open its G-code tab and preview its input, including earlier cuts. Hover over the entry for its input, tool set and initial tool.
- Click an open **tab** to read its source without changing the playback position. **Play** and **Step** return to the active program.
- Select the **STL** to see the original solid, a **machine** to see its table and axis travel, or a **tool** to inspect its geometry. These views pause playback. **Back to program** restores the previous cuts and position.
- **Edit** unlocks the selected XML or G-code tab and pauses playback. **Save** validates the entire chain before writing, reloads the project and restores the selected operation by ID. Invalid edits stay in the editor for correction. **Done** lets you finish or discard an edit.

### Tool library and tool changes

**Explorer → Library** lists the shared [ToolLibrary](src/GCode.Simulation/ToolLibrary.cs),
even with no project open. Each `ToolModel` has a stable ID and fixed cutter
geometry. Each machine's `ToolSet` assigns positive integer IDs to the models
used by its programs. IDs must be unique across the project. The same model
can have several IDs. In [plate.gcodeproj](examples/plate.gcodeproj), the
`drill-3` model is T2 on Long Mill and T7 on Vertical Turn.

During playback, **Tool set** shows the machine's tools and highlights the
mounted one. In [mounts.gcode](examples/large-plate/mounts.gcode), `T3 M6` changes the
3 mm pilot drill to an 8 mm drill. You can also put `T3` on an earlier line
to preselect it. The cutter changes when the player reaches `M6`. Position
and modal settings carry over. A foreign or unknown tool ID fails validation
with the machining ID and source line.

![Long Mill switches to T3 at line 15, with T3 highlighted in the tool set](docs/images/tool-change.png)

### Project XML

Create a `.gcodeproj` alongside your programs. This shorter playlist uses
the files in [examples](examples).

```xml
<Project>
  <ItemGroup>
    <Stl Include="large-plate/blank.stl" Name="Plate" />
    <MachineDefinition Include="machines/long-mill.xml" />
    <MachineDefinition Include="machines/vertical-turn.xml" />
  </ItemGroup>
  <ToolSet Id="MillTools" MachineDefinition="Long Mill">
    <Tool Id="1" ToolModel="mill-5" />
    <Tool Id="2" ToolModel="drill-3" />
    <Tool Id="3" ToolModel="drill-8" />
  </ToolSet>
  <ToolSet Id="TurnTools" MachineDefinition="Vertical Turn">
    <Tool Id="5" ToolModel="turn-6" />
  </ToolSet>
  <Playlist>
    <Machining Id="Mounts" MachineDefinition="Long Mill" ToolSet="MillTools">
      <InputModel Stl="Plate" Face="Top" />
      <GCode Include="large-plate/mounts.gcode" ToolId="2" />
    </Machining>
    <Machining Id="Recess" MachineDefinition="Vertical Turn" ToolSet="TurnTools">
      <InputModel Output="Mounts" Face="Top" />
      <GCode Include="large-plate/recess.gcode" ToolId="5" />
    </Machining>
    <Machining Id="Underside" MachineDefinition="Long Mill" ToolSet="MillTools">
      <InputModel Output="Recess" Face="Bottom" />
      <GCode Include="large-plate/underside.gcode" ToolId="3" />
    </Machining>
  </Playlist>
</Project>
```

- One `ItemGroup` references exactly one `Stl` and one or more machine definition files. Relative paths resolve from the project directory.
- One `Playlist` contains one or more `Machining` elements in execution order. Give each a unique `Id`, a `MachineDefinition` matching the definition's name, and the ID of its `ToolSet`. References are case-sensitive.
- Each operation has exactly one `InputModel`. The first requires `Stl` matching the model name (`Stock` if unnamed). Every later operation requires `Output` matching the **immediately preceding** machining ID. `Face` defaults to `Top`.
- Each machine used in the playlist needs one named, nonempty `ToolSet`. A Mill accepts end mills and drills. A Turn accepts turning cutters and drills. A set can include multiple sizes of each.
- Each operation has one `GCode` file. Its optional `ToolId` selects the initial tool and defaults to the first tool in the set. Reuse a program by referencing its path in multiple operations.

To migrate an older project, give every `ToolSet` an `Id`. Replace each
`Pass` with a `Machining` as shown above, move `Include` and `ToolId` to
`GCode` and replace `Input` with the corresponding `InputModel`.

Machine types have an `Id` and a `Name`. The built-in IDs are `Mill` and
`Turn`. A definition gives a type a machine name and axis limits. For example,
[Long Mill](examples/machines/long-mill.xml) has more travel than
[Bench Mill](examples/machines/bench-mill.xml).

```xml
<MachineDefinition TypeId="Mill" Name="Long Mill" AxisX="75" AxisY="35" AxisZ="40" />
```

Each axis value is the maximum absolute tool-tip coordinate in millimeters.
For example, `AxisX="75"` allows X from −75 through +75. Omitted X, Y and Z
limits default to 250, 250 and 150 mm respectively. Checks include the
starting position, sampled arcs and drilling retracts.

### Drill a hole and retract

The [drill demo](examples/drill.gcode) opens with an 80 × 55 × 15 mm block.
Choose **Vertical Mill** or **Vertical Turn** in the machine selector.
**Drill demo** keeps the selected machine and equips the drill.
Press **Play** to drill four holes, or press **Step** four times to follow
the first plunge and retraction.

```gcode
G90
G0 X-20 Y-12
G1 Z-10 F420
G0 Z6
```

The stock is centered in XY with its top at Z = 0. The virtual tool tip
starts at (0, 0, 6) mm. After line 4, the tip is back at Z = 6 and the
hole remains. Rotate the view to look inside.

- **Teal** marks the line in motion. **Amber** marks the next executable line.
- **Pause** stops mid-move. **Step** finishes the current line or executes the next one.
- **Rewind** restores the original material. **Replay** starts the program over.
- The speed selector ranges from 0.25× to 8×. Editing the program or changing the stock or cutter resets the simulation.

### Mill an STL solid

1. Select **Import STL** and open the [chamfered plate](examples/stock.stl). Use a closed ASCII or binary STL with coordinates in millimeters. The importer centers it in XY and moves its top to Z = 0.
2. Select **Mill demo** to load the [slot program](examples/mill.gcode) and switch to a flat mill. Choose **3** under **Flutes** and press **Play**.
3. Inspect the channel after the tool lifts. **Setup** lets you change the cutter diameter and cutting length or replace the STL with a new rectangular block.

![A three-flute mill above a closed channel cut into the imported STL plate](docs/images/milled-stock.png)

### Turn a groove

Choose **Turn demo** to load [turn.gcode](examples/turn.gcode) on **Vertical Turn**.
The table and stock rotate about Z under a stationary turning tool. X is
the signed radius from the spindle center, Y stays zero and Z sets depth.
G2 and G3 use the XZ plane (G18) with relative I and K center offsets.
Switch to **Drill** to hold the table still and use the same XYZ moves
and G81 cycles as on a mill. Changing the tool manually rewinds the stock.
Use a project to keep cuts between tools.

### Camera

| Action | Control |
| --- | --- |
| Rotate | Click and drag |
| Pan | Ctrl + drag |
| Zoom in or out | Cmd + drag up or down, or use the scroll wheel |
| Fit without changing the viewing angle | **Re-center** |
| Fit and restore the original Z-up orientation | **Reset view** |

### Simulation scope

The [simulation library](src/GCode.Simulation) uses a flat cylindrical
cutting section for milling and a tapered point for drilling. Turning
sweeps a flat tool through full revolutions of the workpiece, approximating
a continuous radial profile. The shank and holder never cut.
One, two or three flutes change the rotating tool geometry. The swept diameter
stays the same. The **Removed** counter estimates volume from the removed
cells. The longest side spans 192 cells, so small features and curved
surfaces are approximate.

Playback supports modal G0/G1, XY arcs and helices with G2/G3 and relative
I/J centers for milling and drilling, XZ arcs for turning, G4 P pauses,
G20/G21 units, G90/G91 positioning, and G81 drilling with G80, G98 and G99.
Standalone programs use the manually selected tool. Projects support T and
M6 changes within each operation.
The preview removes material whenever the cutting section intersects stock,
including on rapid moves. Tool changes are instantaneous. Spindle speed,
collisions, tool changer motion and controller-specific behavior are outside
the preview. It never sends commands to hardware.

### Edit the program

1. In **Drill demo**, click the end of line 2. The **Block inspector** shows the positioning command and its coordinates.
2. Press **Ctrl+Space** or click **Suggest**. Press **Tab** to accept `Z`, then type `3`. The line now reads `G0 X-20 Y-12 Z3`.
3. Delete the `3`. Click the message in **Problems** to select the incomplete `Z`, then type `Z3` to replace it.
4. Click **Save**, choose a folder and name the file `example.gcode`. Use **Open** to load it again.

To try automatic suggestions, type `G9` on a new line. The list includes
`G90` for absolute positioning and `G91` for incremental positioning.
The parser also accepts numeric codes outside the completion catalog.

### Keyboard shortcuts

| Action | Shortcut |
| --- | --- |
| New, Open, Save | Ctrl+N, Ctrl+O, Ctrl+S |
| Save as | Ctrl+Shift+S |
| Show completions | Ctrl+Space or **Suggest** |
| Select a suggestion | Up or Down |
| Insert or dismiss | Tab or Enter to insert, Esc to dismiss |

On macOS, Command also works in place of Ctrl. The editor reads and writes
local UTF-8 files and asks before discarding unsaved changes.

### Syntax colors

G codes are blue, M codes are purple, parameter letters are green, values
are amber and comments are muted.

### Editor structure

The editor uses Vertical Slice Architecture. Each folder in
[`Features`](src/GCode.Editor/Features) keeps the view model and related
AXAML or behaviors for one feature together.

| Slice | Responsibility |
| --- | --- |
| Documents | Program and project files, native pickers, save prompts and close confirmation |
| Explorer | Project navigation, source tabs, tool library and active tool set |
| Editing | Shared text buffer, caret position, undo, redo and syntax coloring |
| Machine | Machine definitions, stock, tools, 3D rendering, camera gestures and playlist playback |
| Completion | Suggestions, replacement edits and keyboard handling |
| Inspection | Descriptions of the words on the active line |
| Diagnostics | Debounced syntax checks and navigation to errors |

[`WorkspaceViewModel`](src/GCode.Editor/WorkspaceViewModel.cs) connects
the slices to one AvaloniaEdit document. CommunityToolkit.Mvvm provides
observable properties and relay commands. AXAML defines the layout,
item templates, dialogs, shortcuts and styles. Behaviors connect the view
models to the caret, rendering, focus and window lifecycle APIs.

## Language server

The editor calls `GCode.Language` in-process. Other editors can use the
same diagnostics and completions through the standalone LSP server.
Build it once with the following command.

```sh
dotnet build src/GCode.LanguageServer -c Release
```

Configure your LSP client for G-code files with transport **stdio**, command
`dotnet`, and the absolute path to
`src/GCode.LanguageServer/bin/Release/net11.0/GCode.LanguageServer.dll`
as its sole argument. Using the built DLL keeps build output off the protocol stream.

The server accepts full-document synchronization (`didOpen`, `didChange`,
`didClose`), publishes the first syntax error on each invalid line, and
returns completion edits for `textDocument/completion`. Positions use
zero-based UTF-16 offsets.

## Parser library

Reference
[`src/GCode/GCode.csproj`](src/GCode/GCode.csproj) from your application.
The library has no external package dependencies.

```csharp
using GCode;

var gCode = """
    G90
    G0 X10 Y5
    G0 X1 Y2
    """;

var program = GCodeParser.Parse(gCode);

foreach (var block in program.G(0))
    Console.WriteLine($"Line {block.LineNumber}  X={block.X}  Y={block.Y}");

// Line 2  X=10  Y=5
// Line 3  X=1  Y=2
```

### Traversal

`GCodeProgram` is a read-only list of blocks in source order. Each block
groups all the words on a line. A word is a letter and a decimal value.

```csharp
foreach (var block in program)
{
    if (block.HasCode('G', 90))
        Console.WriteLine("Absolute positioning");

    foreach (var (letter, value) in block.Words)
        Console.WriteLine($"{letter} = {value}");
}
```

- `program[0]` selects the first block. `LineNumber` counts physical lines from 1.
- `program.G(0)` matches both `G0` and `G00`. `program.M(3)` selects blocks containing `M3`. Both filters support LINQ.
- `block.X`, `block.Y` and `block.Z` return nullable decimals. Use `block['F']` for feed rate or any other letter. Lookups ignore case and return the last matching value, or `null` if absent.
- `G90 G0 X10` is one block and matches both `G(90)` and `G(0)`. A later line containing only `X5` is a separate block with no explicit G code. The parser does not infer machine state or compute tool paths.

### Input and errors

The parser accepts ASCII letters, signed decimal numbers with a period,
compact words such as `g01x-.5y2`, and whitespace. It skips blank lines,
standalone `%` delimiters, `;` comments to the end of a line, and
non-nested `(comments)` between words. `E` starts another word, including
in `X1E2`. Macros, expressions, checksums and text commands are unsupported.

Malformed input throws `GCodeParseException` with one-based `LineNumber`
and `Column`. Numeric codes are preserved without controller-specific validation.

## Tests

Run `dotnet test` from this directory. The editor tests use Avalonia's
headless backend, so they don't open a desktop window.
