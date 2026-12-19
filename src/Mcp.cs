using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace TommyFries;

/// <summary>
/// "TommyFries.exe --mcp": what Claude Code / Claude Desktop start. It does no browsing itself: it connects to
/// the TommyFries window (opening one if none is running) over a named pipe that only this Windows user can
/// open, and copies MCP messages between the AI app's stdin/stdout and that pipe. Nothing listens on the network.
/// </summary>
static class McpConnector
{
    public static int Run(string dataDir)
    {
        string name = McpServer.PipeName(dataDir);
        var pipe = Connect(name, 1500);
        if (pipe == null)
        {
            try
            {
                // UseShellExecute: the window must not inherit the AI app's stdio pipes.
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--data \"{dataDir}\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Console.Error.WriteLine("TommyFries: could not start the browser: " + ex.Message); return 1; }
            var until = DateTime.Now.AddSeconds(60);
            while (pipe == null && DateTime.Now < until) pipe = Connect(name, 1000);
        }
        if (pipe == null) { Console.Error.WriteLine("TommyFries: the browser window did not answer."); return 1; }

        using (pipe)
        using (var stdin = Console.OpenStandardInput())
        using (var stdout = Console.OpenStandardOutput())
        {
            var up = Pump(stdin, pipe);
            var down = Pump(pipe, stdout);
            Task.WaitAny(up, down);   // either side closing ends the connection
        }
        return 0;
    }

    static NamedPipeClientStream? Connect(string name, int ms)
    {
        var c = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { c.Connect(ms); return c; }
        catch { c.Dispose(); return null; }
    }

    static async Task Pump(Stream from, Stream to)
    {
        var buf = new byte[65536];
        try
        {
            int n;
            while ((n = await from.ReadAsync(buf)) > 0)
            {
                await to.WriteAsync(buf.AsMemory(0, n));
                await to.FlushAsync();
            }
        }
        catch { }
    }
}

/// <summary>Thrown by a tool to give the AI a plain error message.</summary>
sealed class McpError(string message) : Exception(message);

/// <summary>The MCP protocol (JSON-RPC 2.0, one message per line) on the window's side of the pipe.</summary>
sealed class McpServer : IDisposable
{
    public const string Version = "2025-06-18";
    static readonly string[] Known = { "2024-11-05", "2025-03-26", "2025-06-18" };

    readonly string name;
    readonly JsonArray tools;
    readonly string instructions;
    readonly Func<string, JsonObject, Task<JsonObject>> call;
    readonly CancellationTokenSource cts = new();
    public int Connections;

    /// <summary>The pipe name comes from the data folder, so the connector finds the window that owns that data.</summary>
    public static string PipeName(string dataDir)
    {
        string key = Path.GetFullPath(dataDir).TrimEnd('\\', '/').ToLowerInvariant();
        return "TommyFries.mcp." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
    }

    public McpServer(string dataDir, JsonArray tools, string instructions, Func<string, JsonObject, Task<JsonObject>> call)
    {
        name = PipeName(dataDir);
        this.tools = tools;
        this.instructions = instructions;
        this.call = call;
        _ = Accept();
    }

    async Task Accept()
    {
        while (!cts.IsCancellationRequested)
        {
            NamedPipeServerStream p;
            try
            {
                p = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch { return; }
            try { await p.WaitForConnectionAsync(cts.Token); }
            catch { p.Dispose(); return; }
            _ = Serve(p);
        }
    }

    async Task Serve(NamedPipeServerStream p)
    {
        Interlocked.Increment(ref Connections);
        try
        {
            using (p)
            {
                var utf8 = new UTF8Encoding(false);
                using var reader = new StreamReader(p, utf8);
                using var writer = new StreamWriter(p, utf8) { AutoFlush = true, NewLine = "\n" };
                string? line;
                while ((line = await reader.ReadLineAsync(cts.Token)) != null)
                {
                    if (line.Trim().Length == 0) continue;
                    var reply = await Handle(line);
                    if (reply != null) await writer.WriteLineAsync(reply.ToJsonString());
                }
            }
        }
        catch { }
        finally { Interlocked.Decrement(ref Connections); }
    }

    async Task<JsonObject?> Handle(string line)
    {
        JsonObject msg;
        try { msg = JsonNode.Parse(line)!.AsObject(); }
        catch { return Error(null, -32700, "Parse error"); }

        var id = msg["id"]?.DeepClone();
        string method = (string?)msg["method"] ?? "";
        if (id == null) return null;   // notifications (initialized, cancelled, ...) get no reply
        var prm = msg["params"] as JsonObject ?? new JsonObject();

        switch (method)
        {
            case "initialize":
                string asked = (string?)prm["protocolVersion"] ?? Version;
                return Result(id, new JsonObject
                {
                    ["protocolVersion"] = Known.Contains(asked) ? asked : Version,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "tommyfries", ["title"] = "TommyFries", ["version"] = Application.ProductVersion.Split('+')[0] },
                    ["instructions"] = instructions,
                });
            case "ping":
                return Result(id, new JsonObject());
            case "tools/list":
                return Result(id, new JsonObject { ["tools"] = tools.DeepClone() });
            case "tools/call":
                string tool = (string?)prm["name"] ?? "";
                var args = prm["arguments"] as JsonObject ?? new JsonObject();
                JsonObject res;
                try { res = await call(tool, args); }
                catch (Exception ex) { res = ToolError(ex is McpError ? ex.Message : "TommyFries error: " + ex.Message); }
                return Result(id, res);
            default:
                return Error(id, -32601, "Method not found: " + method);
        }
    }

    public static JsonObject ToolText(string text, bool error = false) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = error,
    };

    public static JsonObject ToolError(string text) => ToolText(text, true);

    static JsonObject Result(JsonNode? id, JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    public void Dispose() => cts.Cancel();
}
