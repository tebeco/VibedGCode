namespace GCode.Simulation;

/// <summary>A named solid ready to use as simulation stock.</summary>
public sealed record StockModel(string Name, VoxelStock Stock)
{
    /// <summary>Detects the mesh format from the file contents and converts it to cuttable stock.</summary>
    public static StockModel Load(string path)
    {
        using var file = File.OpenRead(path);
        var triangles = StlReader.ReadIfRecognized(file)
            ?? throw new InvalidDataException("Unsupported model format. Use a closed ASCII or binary STL solid.");
        return new StockModel(Path.GetFileName(path), VoxelStock.FromMesh(triangles));
    }
}
