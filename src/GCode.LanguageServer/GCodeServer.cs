using System.Text.Json;
using GCode.Language;

namespace GCode.LanguageServer;

/// <summary>Serves one LSP session using full document synchronization and UTF-16 positions.</summary>
public sealed class GCodeServer
{
    private enum State { Starting, Running, Shutdown }

    private readonly LspConnection _connection;
    private readonly Dictionary<string, string> _documents = new();
    private State _state;

    private GCodeServer(Stream input, Stream output) => _connection = new(input, output);

    private static int Main() => Run(Console.OpenStandardInput(), Console.OpenStandardOutput());

    /// <summary>Processes requests until exit or EOF. The caller retains ownership of both streams.</summary>
    public static int Run(Stream input, Stream output)
    {
        var server = new GCodeServer(input, output);
        try
        {
            while (server._connection.Read() is { } bytes)
            {
                JsonElement message;
                try
                {
                    message = JsonElement.Parse(bytes);
                }
                catch (JsonException)
                {
                    server.Error(null, -32700, "Parse error");
                    continue;
                }

                if (!server.Dispatch(message))
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            // Framing or transport failed. There is no reliable next message boundary.
            return 1;
        }

        return server._state == State.Shutdown ? 0 : 1;
    }

    private bool Dispatch(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object ||
            !message.TryGetProperty("jsonrpc", out var protocol) ||
            protocol.ValueKind != JsonValueKind.String || !protocol.ValueEquals("2.0") ||
            !message.TryGetProperty("method", out var name) || name.ValueKind != JsonValueKind.String)
        {
            Error(null, -32600, "Invalid Request");
            return true;
        }

        string method = name.GetString()!;
        bool request = message.TryGetProperty("id", out var id);
        message.TryGetProperty("params", out var parameters);
        if (!request && method == "exit")
            return false;

        try
        {
            if (request)
                HandleRequest(id, method, parameters);
            else if (_state == State.Running)
                HandleNotification(method, parameters);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            // JSON-RPC notifications never receive replies, even for malformed parameters.
            if (request)
                Error(id, -32602, "Invalid params");
        }

        return true;
    }

    private void HandleRequest(JsonElement id, string method, JsonElement parameters)
    {
        if (id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
            Error(null, -32600, "Invalid request id");
        else if (_state == State.Starting && method == "initialize")
        {
            _state = State.Running;
            Reply(id, new
            {
                capabilities = new
                {
                    positionEncoding = "utf-16",
                    textDocumentSync = new { openClose = true, change = 1 },
                    completionProvider = new { triggerCharacters = new[] { "G", "g", "M", "m", " " } }
                }
            });
        }
        else if (_state == State.Starting)
            Error(id, -32002, "Server not initialized");
        else if (_state == State.Shutdown || method == "initialize")
            Error(id, -32600, "Invalid request for current server state");
        else if (method == "shutdown")
        {
            _state = State.Shutdown;
            Reply(id, null);
        }
        else if (method == "textDocument/completion")
            Reply(id, Complete(parameters));
        else
            Error(id, -32601, "Method not found");
    }

    private void HandleNotification(string method, JsonElement parameters)
    {
        if (method is not ("textDocument/didOpen" or "textDocument/didChange" or "textDocument/didClose"))
            return;

        var document = parameters.GetProperty("textDocument");
        string uri = document.GetProperty("uri").GetString()!;
        if (method == "textDocument/didClose")
        {
            _documents.Remove(uri);
            Publish(uri, []);
            return;
        }

        if (method == "textDocument/didChange")
        {
            var changes = parameters.GetProperty("contentChanges");
            if (!_documents.ContainsKey(uri) || changes.GetArrayLength() == 0)
                return;
            // Each full change supersedes the whole document.
            document = changes[changes.GetArrayLength() - 1];
            if (document.TryGetProperty("range", out _))
                return;
        }

        string text = document.GetProperty("text").GetString() ?? throw new ArgumentException();
        _documents[uri] = text;
        Publish(uri, GCodeLanguage.Diagnose(text));
    }

    private void Publish(string uri, IReadOnlyList<CodeDiagnostic> diagnostics)
    {
        var items = diagnostics.Select(item => new
        {
            range = Range(item.Line, item.Column, item.Length),
            severity = 1,
            source = "GCode",
            message = item.Message
        });
        _connection.Send(new { jsonrpc = "2.0", method = "textDocument/publishDiagnostics", @params = new { uri, diagnostics = items } });
    }

    private object Complete(JsonElement parameters)
    {
        string uri = parameters.GetProperty("textDocument").GetProperty("uri").GetString()!;
        var position = parameters.GetProperty("position");
        int line = position.GetProperty("line").GetInt32();
        int column = position.GetProperty("character").GetInt32();
        ArgumentOutOfRangeException.ThrowIfNegative(column);

        int index = 0;
        foreach (var text in _documents[uri].AsSpan().EnumerateLines())
        {
            if (index++ != line)
                continue;

            var suggestions = GCodeLanguage.Complete(text.ToString(), Math.Min(text.Length, column));
            return suggestions.Select(item => new
            {
                label = item.Label,
                detail = item.Detail,
                kind = 14, // CompletionItemKind.Keyword
                textEdit = new { range = Range(line, item.Start, item.Length), newText = item.InsertText }
            });
        }

        throw new ArgumentOutOfRangeException(nameof(line));
    }

    private static object Range(int line, int column, int length) =>
        new { start = new { line, character = column }, end = new { line, character = column + length } };

    private void Reply(JsonElement id, object? result) =>
        _connection.Send(new { jsonrpc = "2.0", id, result });

    private void Error(JsonElement? id, int code, string message) =>
        _connection.Send(new { jsonrpc = "2.0", id, error = new { code, message } });
}
