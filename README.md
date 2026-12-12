# GCode

Edit G-code on the right and watch the tool remove material in the 3D machine
on the left. Drag the divider to resize the views. The Avalonia editor includes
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
The drill program stays loaded and paused. Omit `--model` for the rectangular block.

### Drill a hole and retract

The [drill demo](examples/drill.gcode) opens with an 80 × 55 × 15 mm block.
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

### Camera

| Action | Control |
| --- | --- |
| Rotate | Click and drag |
| Pan | Ctrl + drag |
| Zoom in or out | Cmd + drag up or down, or use the scroll wheel |
| Fit without changing the viewing angle | **Re-center** |
| Fit and restore the original Z-up orientation | **Reset view** |

### Simulation scope

The [simulation library](src/GCode.Simulation) models a vertical three-axis
machine. The gold cutting section sweeps a flat cylinder for the mill or a
cylinder with a tapered point for the drill. The shank and holder never cut.
One, two or three flutes change the rotating geometry. The swept diameter
stays the same. The **Removed** counter estimates volume from the removed
cells. The longest side spans 192 cells, so small features and curved
surfaces are approximate.

Playback supports modal G0/G1, XY arcs and helices with G2/G3 and relative
I/J centers, G4 P pauses, G20/G21 units, G90/G91 positioning, and G81 drilling
with G80, G98 and G99. M2 and M30 end playback. Tool selection is manual.
The preview removes material whenever the cutting section intersects stock,
including on rapid moves. It does not model spindle speed, collisions, tool
changes or controller-specific behavior. It never sends commands to hardware.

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
| Documents | File commands, native pickers, save prompts and close confirmation |
| Editing | Shared text buffer, caret position, undo, redo and syntax coloring |
| Machine | Stock, tools, 3D rendering, camera gestures and playback |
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
