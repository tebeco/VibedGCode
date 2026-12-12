using GCode.Simulation;

namespace GCode.Editor;

public static class EditorCommandLine
{
    private const string Usage = """
        Usage: GCode.Editor [--model <path> | --project <path>]
          --model <path>   Open a stock model. ASCII and binary STL are supported.
          --project <path> Open a .gcodeproj playlist and its stock.
          -h, --help       Show this help.

        Example: GCode.Editor --model Example.stl
        """;

    public static int Run(string[] args, Func<StockModel?, GCodeProject?, int> launch,
        TextWriter? output = null, TextWriter? error = null)
    {
        if (args.Length == 0) return launch(null, null);
        if (args is ["-h" or "--help"])
        {
            (output ?? Console.Out).WriteLine(Usage);
            return 0;
        }

        var (option, path) = args switch
        {
            [var key, var value] when !value.StartsWith("--", StringComparison.Ordinal) => (key, value),
            [var arg] when arg.Split('=', 2) is [var key, var value] => (key, value),
            _ => ("", "")
        };
        if (option is not ("--model" or "--project") || string.IsNullOrWhiteSpace(path))
        {
            (error ?? Console.Error).WriteLine($"Expected --model or --project followed by a file path.{Environment.NewLine}{Usage}");
            return 2;
        }

        StockModel? model = null;
        GCodeProject? project = null;
        try
        {
            if (option == "--project")
                project = GCodeProject.Load(ResolvePath(path));
            else
                model = StockModel.Load(ResolvePath(path));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            (error ?? Console.Error).WriteLine($"Cannot open {option[2..]} '{path}'. {ex.Message}");
            return 1;
        }
        return launch(model, project);
    }

    private static string ResolvePath(string path)
    {
        // Prefer the caller's file. Only bare names may resolve to a bundled model.
        string fullPath = Path.GetFullPath(path);
        if (Path.GetFileName(path) == path && !File.Exists(fullPath))
        {
            string bundled = Path.Combine(AppContext.BaseDirectory, path);
            if (File.Exists(bundled)) return bundled;
        }
        return fullPath;
    }
}
