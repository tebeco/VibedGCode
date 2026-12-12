# GCode

Edit G-code with syntax highlighting, autocomplete and live error reporting.
The Avalonia desktop editor includes a block inspector that explains each
word on the current line. You can also use the [parser library](#parser-library)
in a .NET application or connect another editor to the [language server](#language-server).

![GCode editor suggesting Z after G0 X10 Y5, with the three words explained in the block inspector](docs/images/gcode-editor.png)

## Desktop editor

With the **.NET 11 SDK** installed, run this command from the repository root.

```sh
dotnet run --project src/GCode.Editor
```

### Try the built-in example

The editor opens with this sample and the cursor just after `Y5` on line 2.

```gcode
G90
G0 X10 Y5
G0 X1 Y2
```

1. **Inspect line 2.** The **Block inspector** identifies `G0` as rapid positioning and shows the X and Y coordinates.
2. **Add a Z coordinate.** Press **Ctrl+Space** or click **Suggest** to open the list shown above. Press **Tab** to accept `Z`, then type `3`. Line 2 now reads `G0 X10 Y5 Z3`.
3. **Find and fix an error.** Delete the `2` from `Y2` on line 3. **Problems** reports “Expected a decimal value for Y.” Click the message to select `Y`, then type `Y2` to replace it. The error clears.
4. **Save your work.** Click **Save**, choose a folder and name the file `example.gcode`. Use **Open** to load it again.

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
