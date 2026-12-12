using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using GCode.LanguageServer;
using Xunit;

namespace GCode.Tests;

public sealed class LanguageServerTests
{
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""";

    [Fact]
    public void Full_document_changes_replace_diagnostics_and_close_clears_them()
    {
        var messages = Exchange(
            Initialize,
            """{"jsonrpc":"2.0","method":"initialized","params":{}}""",
            """{"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///test.nc","text":"; café\r\nG0 X"}}}""",
            """{"jsonrpc":"2.0","method":"textDocument/didChange","params":{"textDocument":{"uri":"file:///test.nc","version":2},"contentChanges":[{"text":"G0 X2"}]}}""",
            """{"jsonrpc":"2.0","method":"textDocument/didClose","params":{"textDocument":{"uri":"file:///test.nc"}}}""");

        var capabilities = messages[0]["result"]!["capabilities"]!;
        Assert.Equal(1, capabilities["textDocumentSync"]!["change"]!.GetValue<int>());
        Assert.NotNull(capabilities["completionProvider"]);
        Assert.Equal("textDocument/publishDiagnostics", messages[1]["method"]!.GetValue<string>());
        var error = Assert.Single(messages[1]["params"]!["diagnostics"]!.AsArray());
        var start = error!["range"]!["start"]!;
        Assert.Equal(1, start["line"]!.GetValue<int>());
        Assert.Equal(3, start["character"]!.GetValue<int>());
        Assert.Empty(messages[2]["params"]!["diagnostics"]!.AsArray());
        Assert.Empty(messages[3]["params"]!["diagnostics"]!.AsArray());
    }

    [Fact]
    public void Completion_edits_replace_the_current_prefix_at_UTF16_offsets()
    {
        var messages = Exchange(
            Initialize,
            """{"jsonrpc":"2.0","method":"textDocument/didOpen","params":{"textDocument":{"uri":"file:///a.nc","text":"G90"}}}""",
            """{"jsonrpc":"2.0","method":"textDocument/didChange","params":{"textDocument":{"uri":"file:///a.nc","version":2},"contentChanges":[{"text":"G90\r\n(🛠) G"}]}}""",
            """{"jsonrpc":"2.0","id":"abc","method":"textDocument/completion","params":{"textDocument":{"uri":"file:///a.nc"},"position":{"line":1,"character":6}}}""");

        Assert.Equal("abc", messages[3]["id"]!.GetValue<string>());
        var items = messages[3]["result"]!.AsArray();
        var rapid = Assert.Single(items, item => item!["label"]!.GetValue<string>() == "G0");
        var edit = rapid!["textEdit"]!;
        Assert.Equal("G0", edit["newText"]!.GetValue<string>());
        Assert.Equal(1, edit["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(5, edit["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(6, edit["range"]!["end"]!["character"]!.GetValue<int>());
    }

    [Fact]
    public void Invalid_requests_do_not_break_later_messages()
    {
        var messages = Exchange(
            """{"jsonrpc":"2.0","id":0,"method":"textDocument/completion"}""",
            Initialize,
            "{",
            """{"jsonrpc":"2.0","id":2,"method":"textDocument/completion","params":{}}""",
            """{"jsonrpc":"2.0","id":3,"method":"unknown"}""");

        Assert.Equal(-32002, messages[0]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32700, messages[2]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, messages[3]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32601, messages[4]["error"]!["code"]!.GetValue<int>());
    }

    private static List<JsonNode> Exchange(params string[] packets)
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        foreach (var packet in packets
            .Append("""{"jsonrpc":"2.0","id":99,"method":"shutdown"}""")
            .Append("""{"jsonrpc":"2.0","method":"exit"}"""))
        {
            byte[] body = Encoding.UTF8.GetBytes(packet);
            input.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\nContent-Type: application/vscode-jsonrpc; charset=utf-8\r\n\r\n"));
            input.Write(body);
        }

        input.Position = 0;
        Assert.Equal(0, GCodeServer.Run(input, output));
        var messages = new List<JsonNode>();
        ReadOnlySpan<byte> bytes = output.ToArray();
        while (!bytes.IsEmpty)
        {
            int headerEnd = bytes.IndexOf("\r\n\r\n"u8);
            int length = int.Parse(bytes["Content-Length: "u8.Length..headerEnd], CultureInfo.InvariantCulture);
            bytes = bytes[(headerEnd + 4)..];
            messages.Add(JsonNode.Parse(bytes[..length])!);
            bytes = bytes[length..];
        }

        Assert.Equal(99, messages[^1]["id"]!.GetValue<int>());
        Assert.Null(messages[^1]["result"]);
        return messages;
    }
}
