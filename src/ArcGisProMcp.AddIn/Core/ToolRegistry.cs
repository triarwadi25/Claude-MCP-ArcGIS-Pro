using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace ArcGisProMcp.AddIn.Core
{
    public sealed class ToolException : Exception
    {
        public ToolException(string message) : base(message) { }
    }

    /// <summary>Hasil tool berupa gambar (mis. screenshot peta) agar Claude bisa "melihat" hasilnya.</summary>
    public sealed class McpImage
    {
        public byte[] Data;
        public string MimeType = "image/png";
        public string Text;
    }

    public sealed class Tool
    {
        public string Name;
        public string Description;
        public JsonObject Schema;
        public Func<Args, Task<object>> Handler;
        public Func<bool> Enabled;
    }

    public sealed class Args
    {
        private readonly JsonElement _root;
        public Args(JsonElement root) { _root = root; }

        private bool TryGet(string name, out JsonElement v)
        {
            v = default;
            if (_root.ValueKind != JsonValueKind.Object) return false;
            if (!_root.TryGetProperty(name, out v)) return false;
            return v.ValueKind != JsonValueKind.Null && v.ValueKind != JsonValueKind.Undefined;
        }

        public bool Has(string name) => TryGet(name, out _);

        public static string Scalar(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                case JsonValueKind.Null: case JsonValueKind.Undefined: return "";
                case JsonValueKind.Array: return string.Join(";", e.EnumerateArray().Select(Scalar));
                default: return e.GetRawText();
            }
        }

        public string Str(string name, string def = null) => TryGet(name, out var v) ? Scalar(v) : def;
        public string ReqStr(string name) => Str(name) ?? throw new ToolException($"Parameter wajib '{name}' tidak diisi.");

        public double Dbl(string name, double def)
        {
            if (!TryGet(name, out var v)) return def;
            if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
            return double.Parse(Scalar(v), CultureInfo.InvariantCulture);
        }
        public double ReqDbl(string name) => Has(name) ? Dbl(name, 0) : throw new ToolException($"Parameter wajib '{name}' tidak diisi.");

        public int Int(string name, int def) => (int)Math.Round(Dbl(name, def));

        public bool Bool(string name, bool def)
        {
            if (!TryGet(name, out var v)) return def;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            var s = Scalar(v).Trim().ToLowerInvariant();
            return s == "true" || s == "1" || s == "yes" || s == "ya";
        }

        public List<string> StrList(string name)
        {
            var list = new List<string>();
            if (!TryGet(name, out var v)) return list;
            if (v.ValueKind == JsonValueKind.Array) foreach (var e in v.EnumerateArray()) list.Add(Scalar(e));
            else list.Add(Scalar(v));
            return list;
        }

        public List<JsonElement> ObjList(string name)
        {
            var list = new List<JsonElement>();
            if (TryGet(name, out var v) && v.ValueKind == JsonValueKind.Array) list.AddRange(v.EnumerateArray());
            return list;
        }

        public Dictionary<string, JsonElement> Obj(string name)
        {
            var d = new Dictionary<string, JsonElement>();
            if (TryGet(name, out var v) && v.ValueKind == JsonValueKind.Object)
                foreach (var p in v.EnumerateObject()) d[p.Name] = p.Value;
            return d;
        }
    }

    public sealed class ToolRegistry
    {
        public readonly Dictionary<string, Tool> Tools = new Dictionary<string, Tool>(StringComparer.Ordinal);

        public void Add(string name, string description, JsonObject schema, Func<Args, Task<object>> handler, Func<bool> enabled = null)
        {
            Tools[name] = new Tool { Name = name, Description = description, Schema = schema, Handler = handler, Enabled = enabled };
        }

        /// <summary>Skema JSON ringkas. required: "a,b". Tipe: string, number, integer, boolean, object, array (string), objects (array objek), numbers.</summary>
        public static JsonObject S(string required, params (string name, string type, string desc)[] props)
        {
            var properties = new JsonObject();
            foreach (var p in props)
            {
                var o = new JsonObject();
                switch (p.type)
                {
                    case "array": o["type"] = "array"; o["items"] = new JsonObject { ["type"] = "string" }; break;
                    case "objects": o["type"] = "array"; o["items"] = new JsonObject { ["type"] = "object" }; break;
                    case "numbers": o["type"] = "array"; o["items"] = new JsonObject { ["type"] = "number" }; break;
                    default: o["type"] = p.type; break;
                }
                o["description"] = p.desc;
                properties[p.name] = o;
            }
            var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
            var req = (required ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();
            if (req.Length > 0)
            {
                var arr = new JsonArray();
                foreach (var r in req) arr.Add(r);
                schema["required"] = arr;
            }
            return schema;
        }
    }
}
