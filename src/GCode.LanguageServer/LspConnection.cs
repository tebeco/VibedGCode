using System.Text;
using System.Text.Json;

namespace GCode.LanguageServer;

// LSP headers are ASCII, but Content-Length counts the bytes of a UTF-8 payload.
internal sealed class LspConnection(Stream input, Stream output)
{
    private readonly BufferedStream _reader = new(input);

    public byte[]? Read()
    {
        Span<byte> header = stackalloc byte[8192];
        int count = 0;
        while (!header[..count].EndsWith("\r\n\r\n"u8))
        {
            if (count == header.Length)
                throw new InvalidDataException("LSP header too long.");

            int next = _reader.ReadByte();
            if (next < 0 && count == 0)
                return null;
            if (next < 0)
                throw new EndOfStreamException();
            header[count++] = (byte)next;
        }

        const string prefix = "Content-Length:";
        foreach (var line in Encoding.ASCII.GetString(header[..count]).Split("\r\n"))
        {
            if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!int.TryParse(line.AsSpan(prefix.Length), out int length) || length is < 0 or > 128 * 1024 * 1024)
                throw new InvalidDataException("Invalid LSP Content-Length.");

            var payload = new byte[length];
            _reader.ReadExactly(payload);
            return payload;
        }

        throw new InvalidDataException("Missing LSP Content-Length.");
    }

    public void Send(object message)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message);
        output.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
        output.Write(body);
        output.Flush();
    }
}
