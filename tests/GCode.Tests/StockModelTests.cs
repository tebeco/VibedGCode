using System.Numerics;
using System.Text;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class StockModelTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Detects_STL_contents_without_an_STL_extension(bool binary)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, Tetrahedron(binary));
            var model = StockModel.Load(path);
            Assert.Equal(Path.GetFileName(path), model.Name);
            Assert.Equal(new Vector3(-10, -2, -2), model.Stock.Min);
            Assert.True(model.Stock.IsSolid(0, 0, 0));
            Assert.False(model.Stock.IsSolid(model.Stock.CountX - 1, 0, model.Stock.CountZ - 1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("G0 X1 Y2", "Unsupported model format")]
    [InlineData("solidarity", "Unsupported model format")]
    [InlineData("solid empty\nendsolid empty", "no triangles")]
    public void Distinguishes_unknown_contents_from_a_broken_STL(string text, string expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.stl");
        try
        {
            File.WriteAllText(path, text);
            var error = Assert.Throws<InvalidDataException>(() => StockModel.Load(path));
            Assert.Contains(expected, error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Tetrahedron(bool binary)
    {
        Vector3 o = default, x = new(20, 0, 0), y = new(0, 4, 0), z = new(0, 0, 2);
        Triangle[] faces = [new(o, y, x), new(o, x, z), new(o, z, y), new(x, y, z)];
        if (!binary)
        {
            static string Vertex(Vector3 p) => FormattableString.Invariant($"vertex {p.X} {p.Y} {p.Z}");
            var facets = faces.Select(t => $"facet normal 0 0 0 outer loop {Vertex(t.A)} {Vertex(t.B)} {Vertex(t.C)} endloop endfacet");
            return Encoding.UTF8.GetBytes($"\uFEFF  SoLiD part\n{string.Join('\n', facets)}\nendsolid part\n");
        }

        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(Encoding.ASCII.GetBytes("solid".PadRight(80)));
        writer.Write(faces.Length);
        foreach (var face in faces)
        {
            foreach (var point in new[] { Vector3.Zero, face.A, face.B, face.C })
            {
                writer.Write(point.X);
                writer.Write(point.Y);
                writer.Write(point.Z);
            }
            writer.Write((ushort)0);
        }
        return buffer.ToArray();
    }
}
