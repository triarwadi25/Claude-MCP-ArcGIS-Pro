using System;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArcGisProMcp.AddIn.Core
{
    internal static class Log
    {
        public static void Write(string msg)
        {
            try
            {
                Directory.CreateDirectory(Settings.LogDir);
                File.AppendAllText(Path.Combine(Settings.LogDir, "addin.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
            catch { }
        }
    }

    internal sealed class SettingsData
    {
        public bool AllowArcpy { get; set; }
        public bool AutoStart { get; set; }
        public string PackageSource { get; set; }
    }

    internal static class Settings
    {
        public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArcGISProMCP");
        public static string LogDir => Path.Combine(Root, "logs");
        private static string SettingsFile => Path.Combine(Root, "settings.json");

        private static SettingsData _data;
        public static SettingsData Data => _data ??= Load();

        private static SettingsData Load()
        {
            try { if (File.Exists(SettingsFile)) return JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(SettingsFile)) ?? new SettingsData(); }
            catch { }
            return new SettingsData();
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Root);
                File.WriteAllText(SettingsFile, JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) { Log.Write("Simpan settings gagal: " + ex.Message); }
        }

        /// <summary>Sumber paket uvx, mis. git+https://github.com/OWNER/REPO (diisi otomatis oleh workflow saat build).</summary>
        public static string DefaultPackageSource()
        {
            try
            {
                using var st = typeof(Settings).Assembly.GetManifestResourceStream("repo.txt");
                if (st != null)
                {
                    var slug = new StreamReader(st).ReadToEnd().Trim();
                    if (slug.Length > 0 && !slug.StartsWith("OWNER", StringComparison.OrdinalIgnoreCase)) return "git+https://github.com/" + slug;
                }
            }
            catch { }
            return "git+https://github.com/OWNER/REPO";
        }

        public static string PackageSource =>
            string.IsNullOrWhiteSpace(Data.PackageSource) ? DefaultPackageSource() : Data.PackageSource.Trim();

        private static readonly JsonSerializerOptions Pretty = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static JsonObject ServerEntry() => new JsonObject
        {
            ["command"] = "uvx",
            ["args"] = new JsonArray("--from", PackageSource, "arcgis-pro-mcp")
        };

        public static string BuildConfigJson()
        {
            var root = new JsonObject { ["mcpServers"] = new JsonObject { ["arcgis-pro"] = ServerEntry() } };
            return root.ToJsonString(Pretty);
        }

        public static string FindClaudeConfig()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            try
            {
                var pk = Path.Combine(local, "Packages");
                if (Directory.Exists(pk))
                    foreach (var d in Directory.GetDirectories(pk, "Claude_*"))
                    {
                        var p = Path.Combine(d, "LocalCache", "Roaming", "Claude", "claude_desktop_config.json");
                        if (Directory.Exists(Path.GetDirectoryName(p))) return p;
                    }
            }
            catch { }
            return Path.Combine(roaming, "Claude", "claude_desktop_config.json");
        }

        /// <summary>Menggabungkan entri arcgis-pro ke claude_desktop_config.json (backup dibuat lebih dulu).</summary>
        public static string MergeIntoClaudeConfig()
        {
            var path = FindClaudeConfig();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            JsonObject root = null;
            if (File.Exists(path))
            {
                File.Copy(path, path + $".bak-{DateTime.Now:yyyyMMddHHmmss}", true);
                var text = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(text))
                    root = JsonNode.Parse(text, null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
            }
            root ??= new JsonObject();
            var servers = root["mcpServers"] as JsonObject;
            if (servers == null) { servers = new JsonObject(); root["mcpServers"] = servers; }
            servers["arcgis-pro"] = ServerEntry();
            File.WriteAllText(path, root.ToJsonString(Pretty));
            return path;
        }
    }
}
