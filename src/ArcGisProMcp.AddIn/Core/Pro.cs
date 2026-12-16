using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Core.CIM;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Mapping;

namespace ArcGisProMcp.AddIn.Core
{
    internal static class Pro
    {
        public static void RequireProject()
        {
            if (Project.Current == null) throw new ToolException("Tidak ada project yang terbuka di ArcGIS Pro. Gunakan project_open atau project_create.");
        }

        private static bool Eq(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>Harus dipanggil di dalam QueuedTask. Tanpa nama: map aktif, atau map pertama di project.</summary>
        public static Map GetMap(string name)
        {
            RequireProject();
            if (string.IsNullOrWhiteSpace(name))
            {
                var active = MapView.Active?.Map;
                if (active != null) return active;
                var first = Project.Current.GetItems<MapProjectItem>().FirstOrDefault()?.GetMap();
                return first ?? throw new ToolException("Project tidak memiliki map. Gunakan map_create.");
            }
            var item = Project.Current.GetItems<MapProjectItem>().FirstOrDefault(i => Eq(i.Name, name));
            if (item == null)
            {
                var names = string.Join(", ", Project.Current.GetItems<MapProjectItem>().Select(i => i.Name));
                throw new ToolException($"Map '{name}' tidak ditemukan. Map yang ada: {names}");
            }
            return item.GetMap();
        }

        public static Layer GetLayer(Map map, string name)
        {
            var layers = map.GetLayersAsFlattenedList();
            var l = layers.FirstOrDefault(x => Eq(x.Name, name));
            if (l == null)
                throw new ToolException($"Layer '{name}' tidak ditemukan di map '{map.Name}'. Layer yang ada: {string.Join(", ", layers.Select(x => x.Name))}");
            return l;
        }

        public static FeatureLayer GetFeatureLayer(Map map, string name)
        {
            return GetLayer(map, name) as FeatureLayer ?? throw new ToolException($"Layer '{name}' bukan feature layer.");
        }

        /// <summary>Layer atau standalone table.</summary>
        public static MapMember GetMember(Map map, string name)
        {
            var l = map.GetLayersAsFlattenedList().FirstOrDefault(x => Eq(x.Name, name));
            if (l != null) return l;
            var t = map.GetStandaloneTablesAsFlattenedList().FirstOrDefault(x => Eq(x.Name, name));
            if (t != null) return t;
            var all = map.GetLayersAsFlattenedList().Select(x => x.Name).Concat(map.GetStandaloneTablesAsFlattenedList().Select(x => x.Name));
            throw new ToolException($"Layer/tabel '{name}' tidak ditemukan di map '{map.Name}'. Yang ada: {string.Join(", ", all)}");
        }

        public static T ParseEnum<T>(string s, T def) where T : struct => Rf.ParseEnum(s, def);

        public static CIMColor Color(string s, string def = "#000000")
        {
            s = string.IsNullOrWhiteSpace(s) ? def : s.Trim();
            double r = 0, g = 0, b = 0, a = 100;
            var lower = s.ToLowerInvariant();
            var named = new Dictionary<string, string>
            {
                ["red"] = "#FF0000", ["green"] = "#00A000", ["blue"] = "#0000FF", ["yellow"] = "#FFFF00", ["black"] = "#000000",
                ["white"] = "#FFFFFF", ["gray"] = "#808080", ["grey"] = "#808080", ["orange"] = "#FFA500", ["purple"] = "#800080",
                ["cyan"] = "#00FFFF", ["magenta"] = "#FF00FF", ["brown"] = "#8B4513", ["pink"] = "#FFC0CB", ["lime"] = "#00FF00",
                ["navy"] = "#000080", ["teal"] = "#008080", ["transparent"] = "#00000000", ["none"] = "#00000000"
            };
            if (named.TryGetValue(lower, out var hex)) lower = hex.ToLowerInvariant();
            if (lower.StartsWith("#"))
            {
                var h = lower.Substring(1);
                if (h.Length == 3) h = string.Concat(h.Select(c => new string(c, 2)));
                if (h.Length != 6 && h.Length != 8) throw new ToolException($"Warna tidak valid: '{s}'. Gunakan #RRGGBB, #RRGGBBAA, 'r,g,b', atau nama warna.");
                r = Convert.ToInt32(h.Substring(0, 2), 16); g = Convert.ToInt32(h.Substring(2, 2), 16); b = Convert.ToInt32(h.Substring(4, 2), 16);
                if (h.Length == 8) a = Convert.ToInt32(h.Substring(6, 2), 16) / 255.0 * 100.0;
            }
            else
            {
                var parts = lower.Split(',').Select(x => double.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToArray();
                if (parts.Length < 3) throw new ToolException($"Warna tidak valid: '{s}'.");
                r = parts[0]; g = parts[1]; b = parts[2];
                if (parts.Length > 3) a = parts[3];
            }
            return ColorFactory.Instance.CreateRGBColor(r, g, b, a);
        }

        public static Task OnUi(Action a) => FrameworkApplication.Current.Dispatcher.InvokeAsync(a).Task;

        public static async Task<T> OnUi<T>(Func<Task<T>> f)
        {
            return await await FrameworkApplication.Current.Dispatcher.InvokeAsync(f);
        }

        /// <summary>Memastikan map tampil (aktif) di sebuah map view, membukanya bila perlu.</summary>
        public static async Task<MapView> ActivateMapAsync(Map map)
        {
            var mv = MapView.Active;
            if (mv?.Map != null && mv.Map.URI == map.URI) return mv;
            await OnUi(async () =>
            {
                var existing = FrameworkApplication.Panes.OfType<IMapPane>().FirstOrDefault(p => p.MapView?.Map?.URI == map.URI);
                if (existing != null) (existing as ArcGIS.Desktop.Framework.Contracts.Pane)?.Activate();
                else await FrameworkApplication.Panes.CreateMapPaneAsync(map);
                return 0;
            });
            for (int i = 0; i < 60; i++)
            {
                mv = MapView.Active;
                if (mv?.Map != null && mv.Map.URI == map.URI) return mv;
                await Task.Delay(100);
            }
            throw new ToolException($"Gagal mengaktifkan map '{map.Name}' di tampilan.");
        }

        public static string TempFile(string ext)
        {
            var dir = Path.Combine(Path.GetTempPath(), "ArcGisProMcp");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, Guid.NewGuid().ToString("N") + ext);
        }

        public static object Safe(Func<object> f) { try { return f(); } catch { return null; } }
    }
}
