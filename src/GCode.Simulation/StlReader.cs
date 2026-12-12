using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace GCode.Simulation;

/// <summary>Reads ASCII and little-endian binary STL meshes without changing their coordinates.</summary>
public static class StlReader
{
    private const int MaxBytes = 64 * 1024 * 1024;
    private const int MaxFacets = 1_000_000;

    /// <summary>Reads an STL from the current stream position and leaves the stream open.</summary>
    /// <exception cref="InvalidDataException">Malformed STL, or more than 64 MiB or one million facets.</exception>
    public static IReadOnlyList<Triangle> Read(Stream stream) =>
        ReadIfRecognized(stream) ?? throw new InvalidDataException("Expected an ASCII or binary STL file.");

    // Unknown formats return null. Recognized but damaged files keep their STL-specific errors.
    internal static IReadOnlyList<Triangle>? ReadIfRecognized(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        long length = stream.CanSeek ? stream.Length - stream.Position : 0;
        if (length is < 0 or > MaxBytes)
            throw new InvalidDataException("STL files must be at most 64 MiB.");

        using var buffer = new MemoryStream((int)length);
        Span<byte> chunk = stackalloc byte[8192];
        int read;
        while ((read = stream.Read(chunk)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
                throw new InvalidDataException("STL files must be at most 64 MiB.");
            buffer.Write(chunk[..read]);
        }

        ReadOnlySpan<byte> data = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        // Binary headers are arbitrary and can also begin with "solid".
        if (data.Length >= 84 && 84L + 50L * BinaryPrimitives.ReadUInt32LittleEndian(data[80..]) == data.Length)
            return ReadBinary(data[84..]);

        if (data.StartsWith(Encoding.UTF8.Preamble))
            data = data[Encoding.UTF8.Preamble.Length..];
        if (!new Tokens(data).Take("solid"u8))
            return null;
        if (data.Contains((byte)0))
            throw new InvalidDataException("Invalid STL header or binary triangle count.");

        return ReadAscii(data);
    }

    private static Triangle[] ReadBinary(ReadOnlySpan<byte> data)
    {
        int count = data.Length / 50;
        if (count is 0 or > MaxFacets)
            throw new InvalidDataException("An STL must contain between 1 and 1,000,000 triangles.");

        var triangles = new Triangle[count];
        for (int i = 0; i < count; i++, data = data[50..])
        {
            // Validate the normal but preserve the file's vertex winding.
            _ = Vector(data);
            triangles[i] = new(Vector(data[12..]), Vector(data[24..]), Vector(data[36..]));
        }
        return triangles;

        static Vector3 Vector(ReadOnlySpan<byte> bytes) => Validate(
            BinaryPrimitives.ReadSingleLittleEndian(bytes),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[4..]),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[8..]));
    }

    private static List<Triangle> ReadAscii(ReadOnlySpan<byte> data)
    {
        var reader = new Tokens(data);
        var triangles = new List<Triangle>();
        while (!reader.AtEnd)
        {
            reader.Expect("solid"u8);
            reader.SkipName();
            while (!reader.Take("endsolid"u8))
            {
                if (triangles.Count >= MaxFacets)
                    throw new InvalidDataException("An STL may contain at most 1,000,000 triangles.");
                reader.Expect("facet"u8);
                reader.Expect("normal"u8);
                _ = reader.Vector();
                reader.Expect("outer"u8);
                reader.Expect("loop"u8);
                triangles.Add(new(reader.Vertex(), reader.Vertex(), reader.Vertex()));
                reader.Expect("endloop"u8);
                reader.Expect("endfacet"u8);
            }
            reader.SkipName();
        }

        if (triangles.Count == 0)
            throw new InvalidDataException("The STL contains no triangles.");
        return triangles;
    }

    private static Vector3 Validate(float x, float y, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
            throw new InvalidDataException("STL vertices and normals must be finite.");
        return new(x, y, z);
    }

    private ref struct Tokens(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _remaining = data;
        private static ReadOnlySpan<byte> Whitespace => " \t\r\n"u8;
        public readonly bool AtEnd => _remaining.TrimStart(Whitespace).IsEmpty;

        public void SkipName()
        {
            int end = _remaining.IndexOfAny((byte)'\r', (byte)'\n');
            _remaining = end < 0 ? [] : _remaining[end..];
        }

        private ReadOnlySpan<byte> PeekToken()
        {
            _remaining = _remaining.TrimStart(Whitespace);
            int end = _remaining.IndexOfAny(Whitespace);
            return end < 0 ? _remaining : _remaining[..end];
        }

        public bool Take(ReadOnlySpan<byte> keyword)
        {
            if (!Ascii.EqualsIgnoreCase(PeekToken(), keyword))
                return false;
            _remaining = _remaining[keyword.Length..];
            return true;
        }

        public void Expect(ReadOnlySpan<byte> keyword)
        {
            if (!Take(keyword))
                throw new InvalidDataException($"Expected '{Encoding.ASCII.GetString(keyword)}' in ASCII STL.");
        }

        public Vector3 Vertex()
        {
            Expect("vertex"u8);
            return Vector();
        }

        public Vector3 Vector() => Validate(Number(), Number(), Number());

        private float Number()
        {
            var token = PeekToken();
            if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("Invalid coordinate in ASCII STL.");
            _remaining = _remaining[token.Length..];
            return value;
        }
    }
}
