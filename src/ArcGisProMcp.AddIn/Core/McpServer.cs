using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ArcGisProMcp.AddIn.Tools;

namespace ArcGisProMcp.AddIn.Core
{
    /// <summary>MCP server (JSON-RPC 2.0, satu pesan per baris) di atas named pipe lokal, berjalan di dalam proses ArcGIS Pro.</summary>
    internal static class McpServer
    {
        public const string PipeName = "ArcGisProMcp";
        public const string Version = "1.0.0";
        private static readonly string[] SupportedVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };

        private static readonly object Gate = new object();
        private static readonly List<ClientConn> Clients = new List<ClientConn>();
        private static readonly SemaphoreSlim ExecGate = new SemaphoreSlim(1, 1);
        private static CancellationTokenSource _cts;
        private static ToolRegistry _registry;

        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };

        public static event Action Changed;

        public static ToolRegistry Registry => _registry ??= Build();

        private static ToolRegistry Build()
        {
            var r = new ToolRegistry();
            ProjectTools.Register(r);
            MapTools.Register(r);
            LayerTools.Register(r);
            SymbologyTools.Register(r);
            RasterTools.Register(r);
            LabelTools.Register(r);
            TableTools.Register(r);
            LayoutTools.Register(r);
            ExportTools.Register(r);
            DatabaseTools.Register(r);
            GeoprocessingTools.Register(r);
            return r;
        }

        private static IEnumerable<Tool> VisibleTools => Registry.Tools.Values.Where(t => t.Enabled == null || t.Enabled()).OrderBy(t => t.Name);
        public static int VisibleToolCount => VisibleTools.Count();

        public static bool IsRunning { get { lock (Gate) return _cts != null; } }
        public static int ClientCount { get { lock (Gate) return Clients.Count; } }

        private static NamedPipeServerStream CreatePipe() =>
            new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        private static bool PipeExists()
        {
            try { return Directory.GetFiles(@"\\.\pipe\").Any(f => f.EndsWith(PipeName, StringComparison.OrdinalIgnoreCase)); }
            catch { return false; }
        }

        public static void Start()
        {
            lock (Gate)
            {
                if (_cts != null) return;
                if (PipeExists())
                    throw new InvalidOperationException("Pipe 'ArcGisProMcp' sudah dipakai (mungkin ada ArcGIS Pro lain yang sedang menjalankan server). Stop di instance tersebut dulu.");
                var first = CreatePipe();
                _cts = new CancellationTokenSource();
                var ct = _cts.Token;
                _ = Task.Run(() => AcceptLoop(first, ct));
            }
            Log.Write("Server dimulai.");
            Changed?.Invoke();
        }

        public static void Stop()
        {
            List<ClientConn> copy;
            lock (Gate)
            {
                if (_cts == null) return;
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
                copy = Clients.ToList();
                Clients.Clear();
            }
            foreach (var c in copy) c.Dispose();
            Log.Write("Server dihentikan.");
            Changed?.Invoke();
        }

        private static async Task AcceptLoop(NamedPipeServerStream pipe, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    var client = new ClientConn(pipe);
                    lock (Gate) Clients.Add(client);
                    Changed?.Invoke();
                    _ = Task.Run(() => client.RunAsync(ct));
                    pipe = CreatePipe();
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Log.Write("AcceptLoop: " + ex.Message);
                    try { pipe?.Dispose(); } catch { }
                    try { await Task.Delay(500, ct).ConfigureAwait(false); pipe = CreatePipe(); }
                    catch { break; }
                }
            }
            try { pipe?.Dispose(); } catch { }
        }

        public static void NotifyToolsChanged()
        {
            List<ClientConn> copy;
            lock (Gate) copy = Clients.ToList();
            foreach (var c in copy) _ = c.SendAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\"}");
        }

        private static void Remove(ClientConn c)
        {
            lock (Gate) Clients.Remove(c);
            c.Dispose();
            Changed?.Invoke();
        }

        // ---------- JSON-RPC ----------
        private static string Ok(JsonNode id, JsonNode result) =>
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString(JsonOpts);

        private static string Err(JsonNode id, int code, string msg) =>
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = msg } }.ToJsonString(JsonOpts);

        private const string Instructions =
            "Live control of ArcGIS Pro (3.x). Start with pro_info / project_info / map_info / layer_list to learn the current state. " +
            "Prefer the native tools (layer_*, symbology_*, raster_*, label_*, table_*, layout_*, export_*, db_*); use gp_run for any geoprocessing tool " +
            "(gp_search_tools to find it, gp_tool_help for the ordered parameter list). Layer names refer to the active map unless 'map' is given. " +
            "Band indices in raster tools are 1-based. Use map_screenshot / layout_screenshot to visually verify results.";

        private sealed class ClientConn : IDisposable
        {
            private readonly NamedPipeServerStream _pipe;
            private readonly StreamReader _r;
            private readonly StreamWriter _w;
            private readonly SemaphoreSlim _wl = new SemaphoreSlim(1, 1);
            private int _disposed;

            public ClientConn(NamedPipeServerStream pipe)
            {
                _pipe = pipe;
                var enc = new UTF8Encoding(false);
                _r = new StreamReader(pipe, enc);
                _w = new StreamWriter(pipe, enc) { AutoFlush = true, NewLine = "\n" };
            }

            public async Task RunAsync(CancellationToken ct)
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        var line = await _r.ReadLineAsync().WaitAsync(ct).ConfigureAwait(false);
                        if (line == null) break;
                        if (line.Length == 0) continue;
                        _ = Task.Run(() => HandleAsync(line));
                    }
                }
                catch { }
                finally { Remove(this); }
            }

            public async Task SendAsync(string json)
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                await _wl.WaitAsync().ConfigureAwait(false);
                try { await _w.WriteLineAsync(json).ConfigureAwait(false); }
                catch { }
                finally { _wl.Release(); }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
                try { _pipe.Dispose(); } catch { }
            }

            private async Task HandleAsync(string line)
            {
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); }
                catch { await SendAsync(Err(null, -32700, "Parse error")); return; }

                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) return;
                    string method = root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                    JsonNode id = null;
                    if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind != JsonValueKind.Null) id = JsonNode.Parse(idEl.GetRawText());
                    if (method == null) return;
                    JsonElement prms = root.TryGetProperty("params", out var p) ? p : default;

                    try
                    {
                        JsonNode result;
                        switch (method)
                        {
                            case "initialize": result = Initialize(prms); break;
                            case "ping": result = new JsonObject(); break;
                            case "tools/list": result = ListTools(); break;
                            case "tools/call": result = await CallToolAsync(prms).ConfigureAwait(false); break;
                            case "resources/list": result = new JsonObject { ["resources"] = new JsonArray() }; break;
                            case "resources/templates/list": result = new JsonObject { ["resourceTemplates"] = new JsonArray() }; break;
                            case "prompts/list": result = new JsonObject { ["prompts"] = new JsonArray() }; break;
                            default:
                                if (id != null) await SendAsync(Err(id, -32601, "Method not found: " + method));
                                return;
                        }
                        if (id != null) await SendAsync(Ok(id, result));
                    }
                    catch (Exception ex)
                    {
                        Log.Write($"{method}: {ex}");
                        if (id != null) await SendAsync(Err(id, -32603, ex.Message));
                    }
                }
            }
        }

        private static JsonNode Initialize(JsonElement prms)
        {
            string req = null;
            if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("protocolVersion", out var pv) && pv.ValueKind == JsonValueKind.String) req = pv.GetString();
            var ver = req != null && SupportedVersions.Contains(req) ? req : SupportedVersions[0];
            return new JsonObject
            {
                ["protocolVersion"] = ver,
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = true } },
                ["serverInfo"] = new JsonObject { ["name"] = "arcgis-pro", ["version"] = Version },
                ["instructions"] = Instructions
            };
        }

        private static JsonNode ListTools()
        {
            var arr = new JsonArray();
            foreach (var t in VisibleTools)
                arr.Add(new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = JsonNode.Parse(t.Schema.ToJsonString()) });
            return new JsonObject { ["tools"] = arr };
        }

        private static JsonObject TextResult(string text, bool isError) => new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["isError"] = isError
        };

        private static async Task<JsonNode> CallToolAsync(JsonElement prms)
        {
            if (prms.ValueKind != JsonValueKind.Object || !prms.TryGetProperty("name", out var nm)) throw new ArgumentException("Parameter 'name' wajib.");
            var name = nm.GetString();
            if (!Registry.Tools.TryGetValue(name, out var tool) || (tool.Enabled != null && !tool.Enabled()))
            {
                var hint = name == "arcpy_run" ? " (aktifkan lewat tombol 'Konfigurasi JSON' > 'Izinkan arcpy_run')" : "";
                return TextResult($"Tool '{name}' tidak tersedia{hint}.", true);
            }
            var args = new Args(prms.TryGetProperty("arguments", out var a) ? a : default);

            await ExecGate.WaitAsync().ConfigureAwait(false);
            try
            {
                var obj = await tool.Handler(args).ConfigureAwait(false);
                if (obj is McpImage img)
                {
                    var content = new JsonArray(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(img.Data), ["mimeType"] = img.MimeType });
                    if (!string.IsNullOrEmpty(img.Text)) content.Add(new JsonObject { ["type"] = "text", ["text"] = img.Text });
                    return new JsonObject { ["content"] = content, ["isError"] = false };
                }
                var text = obj as string ?? JsonSerializer.Serialize(obj, JsonOpts);
                if (text.Length > 150000) text = text.Substring(0, 150000) + "\n...[hasil dipotong]";
                return TextResult(text, false);
            }
            catch (Exception ex)
            {
                var e = ex is AggregateException ae ? ae.GetBaseException() : ex is TargetInvocationException ti && ti.InnerException != null ? ti.InnerException : ex;
                Log.Write($"tool {name}: {e}");
                return TextResult(e is ToolException ? e.Message : $"{e.GetType().Name}: {e.Message}", true);
            }
            finally { ExecGate.Release(); }
        }
    }
}
