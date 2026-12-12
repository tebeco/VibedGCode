using System.Numerics;

namespace GCode.Editor.Features.Machine;

internal sealed class Mesh
{
    public readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal, uint Color);
    public List<Face> Faces { get; } = [];
    public int Count => Faces.Count;

    public void Add(Vector3 a, Vector3 b, Vector3 c, uint color)
    {
        var normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() > 0)
            Faces.Add(new Face(a, b, c, Vector3.Normalize(normal), color));
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, uint color)
    {
        Add(a, b, c, color);
        Add(a, c, d, color);
    }
}
