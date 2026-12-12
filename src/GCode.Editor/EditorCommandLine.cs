using GCode.Simulation;

namespace GCode.Editor;

public static class EditorCommandLine
{
    private const string Usage = """
        Usage: GCode.Editor [--model <path>]
          --model <path>   Open a stock model. ASCII and binary STL are supported.
          -h, --help       Show this help.

        Example: GCode.Editor --model Example.stl
        """;

    public static int Run(string[] args, Func<StockModel?, int> launch,
        TextWriter? output = null, TextWriter? error = null)
    {
        if (args.Length == 0) return launch(null);
        if (args is ["-h" or "--help"])
        {
            (output ?? Console.Out).WriteLine(Usage);
            return 0;
        }

        var path = args switch
        {
            ["--model", var value] when !value.StartsWith("--", StringComparison.Ordinal) => value,
            [var option] when option.StartsWith("--model=", StringComparison.Ordinal) => option["--model=".Length..],
            _ => null
        };
        if (string.IsNullOrWhiteSpace(path))
        {
            (error ?? Console.Error).WriteLine($"Expected --model followed by a file path.{Environment.NewLine}{Usage}");
            return 2;
        }

        StockModel model;
        try
        {
            model = StockModel.Load(ResolvePath(path));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            (error ?? Console.Error).WriteLine($"Cannot open model '{path}'. {ex.Message}");
            return 1;
        }
        return launch(model);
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
