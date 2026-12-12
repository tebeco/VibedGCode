using System.Numerics;

namespace GCode.Simulation;

public readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C);

public enum CutterKind { Mill, Drill }

/// <summary>Rotating cutting envelope. The programmed XYZ point is the lowest point of the tool.</summary>
public sealed record Cutter
{
    public CutterKind Kind { get; }
    public int Flutes { get; }
    public float Radius { get; }
    public float CuttingLength { get; }
    public float TipHeight { get; }

    public Cutter(CutterKind kind, int flutes, float diameter, float cuttingLength)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (flutes is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(flutes));
        if (!float.IsFinite(diameter) || diameter <= 0)
            throw new ArgumentOutOfRangeException(nameof(diameter));
        if (!float.IsFinite(cuttingLength) || cuttingLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(cuttingLength));
        Kind = kind;
        Flutes = flutes;
        Radius = diameter / 2;
        CuttingLength = cuttingLength;
        // A 118-degree included angle for the virtual drill point.
        TipHeight = kind == CutterKind.Drill ? Math.Min(Radius / MathF.Tan(59 * MathF.PI / 180), cuttingLength) : 0;
    }
}
