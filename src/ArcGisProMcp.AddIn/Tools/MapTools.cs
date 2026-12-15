using System;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Core.CIM;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class MapTools
    {
        private static readonly (string, string, string) MapP = ("map", "string", "Map name (default: active map)");

        public static void Register(ToolRegistry r)
        {
            r.Add("map_list", "List maps in the project.", S(""),
                async a => await QueuedTask.Run<object>(() =>
                {
                    Pro.RequireProject();
                    return new { activeMap = MapView.Active?.Map?.Name, maps = Project.Current.GetItems<MapProjectItem>().Select(i => i.Name).ToList() };
                }));

            r.Add("map_create", "Create a new map and open it. basemap examples: Streets, Imagery, Topographic, DarkGray, LightGray, Oceans (see error text for the full list).",
                S("name", ("name", "string", "Map name"), ("basemap", "string", "Basemap name or 'none'")),
                async a =>
                {
                    var name = a.ReqStr("name");
                    var bmArg = a.Str("basemap");
                    var map = await QueuedTask.Run(() =>
                    {
                        Pro.RequireProject();
                        var bm = default(Basemap);
                        if (!string.IsNullOrWhiteSpace(bmArg) && !bmArg.Equals("none", StringComparison.OrdinalIgnoreCase)) bm = Rf.ParseEnum<Basemap>(bmArg, default);
                        else if (string.IsNullOrWhiteSpace(bmArg)) { try { bm = (Basemap)Enum.Parse(typeof(Basemap), "ProjectDefault"); } catch { } }
                        return MapFactory.Instance.CreateMap(name, MapType.Map, MapViewingMode.Map, bm);
                    });
                    await Pro.OnUi(async () => { await FrameworkApplication.Panes.CreateMapPaneAsync(map); return 0; });
                    return new { created = name };
                });

            r.Add("map_open", "Open (activate) a map in the main view so it becomes the active map.", S("map", ("map", "string", "Map name")),
                async a =>
                {
                    var map = await QueuedTask.Run(() => Pro.GetMap(a.ReqStr("map")));
                    await Pro.ActivateMapAsync(map);
                    return new { active = map.Name };
                });

            r.Add("map_delete", "Remove a map from the project.", S("map", ("map", "string", "Map name")),
                async a =>
                {
                    var name = a.ReqStr("map");
                    return await QueuedTask.Run<object>(() =>
                    {
                        var it = Project.Current.GetItems<MapProjectItem>().FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase))
                                 ?? throw new ToolException("Map tidak ditemukan: " + name);
                        Project.Current.RemoveItem(it);
                        return new { removed = name };
                    });
                });

            r.Add("map_info", "Map details: spatial reference, layer count, current extent and scale (if the map is open).", S("", MapP),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var map = Pro.GetMap(a.Str("map"));
                    var sr = map.SpatialReference;
                    var mv = MapView.Active != null && MapView.Active.Map.URI == map.URI ? MapView.Active : null;
                    var ext = mv?.Extent;
                    return new
                    {
                        name = map.Name, mapType = map.MapType.ToString(),
                        spatialReference = sr == null ? null : new { sr.Name, sr.Wkid },
                        layerCount = map.GetLayersAsFlattenedList().Count,
                        tableCount = map.GetStandaloneTablesAsFlattenedList().Count,
                        isActiveView = mv != null,
                        scale = mv?.Camera.Scale,
                        extent = ext == null ? null : new { ext.XMin, ext.YMin, ext.XMax, ext.YMax }
                    };
                }));

            r.Add("map_zoom_to_layer", "Zoom the map view to a layer (or its selected features).",
                S("layer", MapP, ("layer", "string", "Layer name"), ("selected_only", "boolean", "Zoom to selected features only")),
                async a =>
                {
                    var map = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var layer = await QueuedTask.Run(() => Pro.GetLayer(map, a.ReqStr("layer")));
                    var mv = await Pro.ActivateMapAsync(map);
                    await mv.ZoomToAsync(layer, a.Bool("selected_only", false));
                    return new { zoomedTo = layer.Name };
                });

            r.Add("map_set_extent", "Zoom to an extent. Coordinates are in the map's spatial reference unless wkid is given.",
                S("xmin,ymin,xmax,ymax", MapP, ("xmin", "number", ""), ("ymin", "number", ""), ("xmax", "number", ""), ("ymax", "number", ""), ("wkid", "integer", "WKID of the coordinates (e.g. 4326)")),
                async a =>
                {
                    var map = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var mv = await Pro.ActivateMapAsync(map);
                    var env = await QueuedTask.Run(() =>
                    {
                        var wkid = a.Int("wkid", 0);
                        var sr = wkid > 0 ? SpatialReferenceBuilder.CreateSpatialReference(wkid) : map.SpatialReference;
                        return EnvelopeBuilderEx.CreateEnvelope(a.ReqDbl("xmin"), a.ReqDbl("ymin"), a.ReqDbl("xmax"), a.ReqDbl("ymax"), sr);
                    });
                    await mv.ZoomToAsync(env);
                    return new { ok = true };
                });

            r.Add("map_set_scale", "Set the map view scale (e.g. 50000 for 1:50,000).", S("scale", MapP, ("scale", "number", "Scale denominator")),
                async a =>
                {
                    var map = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var mv = await Pro.ActivateMapAsync(map);
                    var cam = mv.Camera;
                    cam.Scale = a.ReqDbl("scale");
                    var t = await QueuedTask.Run(() => Rf.Invoke(mv, null, new[] { "ZoomToAsync", "SetCameraAsync" }, new object[] { cam, TimeSpan.Zero }));
                    await Rf.AwaitResult(t);
                    return new { scale = a.Dbl("scale", 0) };
                });

            r.Add("map_set_basemap", "Change the basemap of a map (requires portal sign-in for online basemaps).", S("basemap", MapP, ("basemap", "string", "Streets, Imagery, Topographic, DarkGray, LightGray, Oceans ...")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var map = Pro.GetMap(a.Str("map"));
                    map.SetBasemapLayers(Rf.ParseEnum<Basemap>(a.ReqStr("basemap"), default));
                    return new { basemap = a.Str("basemap") };
                }));
        }
    }
}
