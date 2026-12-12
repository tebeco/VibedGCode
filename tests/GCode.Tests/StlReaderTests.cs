using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using GCode.Simulation;
using Xunit;

namespace GCode.Tests;

public sealed class StlReaderTests
{
    private const string AsciiFacet = """
        solid test plate
          facet normal 0 0 1
            outer loop
              vertex -1.25e1 1 4
              vertex 2 1 4
              vertex 2 3 4
            endloop
          endfacet
        endsolid test plate
        """;

    private static readonly Triangle Expected = new(new(-12.5f, 1, 4), new(2, 1, 4), new(2, 3, 4));

    [Fact]
    public void Reads_multiple_ascii_solids_with_bom_and_exponents()
    {
        string text = $"\uFEFF{AsciiFacet}\r\n{AsciiFacet.ToUpperInvariant()}";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        Assert.Equal(new[] { Expected, Expected }, StlReader.Read(stream));
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void Binary_header_starting_with_solid_is_not_confused_with_text()
    {
        using var stream = new ShortReadStream(BinaryFacet());
        Assert.Equal(Expected, Assert.Single(StlReader.Read(stream)));
        Assert.True(stream.CanRead);
    }

    // A storage provider need not offer random access or fill the caller's entire buffer.
    private sealed class ShortReadStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 7)]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("solid empty\nendsolid empty")]
    [InlineData("solid invalid\nvertex 0 0 1\nendsolid invalid")]
    [InlineData("this is not an STL")]
    public void Rejects_empty_or_malformed_input(string text)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        Assert.Throws<InvalidDataException>(() => StlReader.Read(stream));
    }

    [Fact]
    public void Rejects_invalid_numbers_and_incomplete_facets()
    {
        AssertInvalid(Encoding.UTF8.GetBytes(AsciiFacet.Replace("-1.25e1", "NaN")));
        AssertInvalid(Encoding.UTF8.GetBytes(AsciiFacet.Replace("vertex 2 3 4", "")));
        AssertInvalid(BinaryFacet()[..^1]);
        var binary = BinaryFacet();
        BinaryPrimitives.WriteSingleLittleEndian(binary.AsSpan(96), float.PositiveInfinity);
        AssertInvalid(binary);

        static void AssertInvalid(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            Assert.Throws<InvalidDataException>(() => StlReader.Read(stream));
        }
    }

    private static byte[] BinaryFacet()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes("solid".PadRight(80)));
        writer.Write(1u);
        foreach (var vector in new[] { Vector3.UnitZ, Expected.A, Expected.B, Expected.C })
        {
            writer.Write(vector.X);
            writer.Write(vector.Y);
            writer.Write(vector.Z);
        }
        writer.Write((ushort)0);
        return stream.ToArray();
    }
}
