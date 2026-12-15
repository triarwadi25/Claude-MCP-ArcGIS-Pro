using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Core.CIM;
using ArcGIS.Core.Data;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class LayerTools
    {
        private static readonly (string, string, string) MapP = ("map", "string", "Map name (default: active map)");
        private static readonly (string, string, string) LayerP = ("layer", "string", "Layer name");

        public static void Register(ToolRegistry r)
        {
            r.Add("layer_list", "List layers and standalone tables in a map with type, visibility, scale range.", S("", MapP),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var map = Pro.GetMap(a.Str("map"));
                    var layers = map.GetLayersAsFlattenedList().Select((l, i) => new
                    {
                        index = i, name = l.Name, type = l.GetType().Name, visible = l.IsVisible,
                        shape = (l as FeatureLayer)?.ShapeType.ToString(),
                        minScale = l.MinScale, maxScale = l.MaxScale
                    }).ToList();
                    var tables = map.GetStandaloneTablesAsFlattenedList().Select(t => new { name = t.Name, type = "StandaloneTable" }).ToList();
                    return new { map = map.Name, layers, tables };
                }));

            r.Add("layer_info", "Details of a layer: fields, feature count, geometry type, spatial reference, definition query, selection count.",
                S("layer", MapP, LayerP),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var map = Pro.GetMap(a.Str("map"));
                    var l = Pro.GetLayer(map, a.ReqStr("layer"));
                    var sr = Pro.Safe(() => l.GetSpatialReference()) as ArcGIS.Core.Geometry.SpatialReference;
                    if (l is FeatureLayer fl)
                    {
                        var table = fl.GetTable();
                        var fields = table.GetDefinition().GetFields().Select(f => new { f.Name, alias = f.AliasName, type = f.FieldType.ToString(), f.Length }).ToList();
                        return new
                        {
                            name = fl.Name, type = "FeatureLayer", shape = fl.ShapeType.ToString(),
                            count = table.GetCount(), selected = fl.GetSelection().GetCount(),
                            definitionQuery = fl.DefinitionQuery, visible = fl.IsVisible,
                            spatialReference = sr == null ? null : new { sr.Name, sr.Wkid }, fields
                        };
                    }
                    return new { name = l.Name, type = l.GetType().Name, visible = l.IsVisible, spatialReference = sr == null ? null : new { sr.Name, sr.Wkid }, fields = (object)null, shape = (string)null, count = 0L, selected = 0L, definitionQuery = (string)null };
                }));

            r.Add("layer_add", "Add data to a map: feature class/table path in a geodatabase, shapefile, raster file, .lyrx, or a service URL.",
                S("path", MapP, ("path", "string", @"Path or URL, e.g. C:\data\roads.shp or C:\data\my.gdb\parcels"), ("name", "string", "Optional layer name")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var map = Pro.GetMap(a.Str("map"));
                    var uri = new Uri(a.ReqStr("path"));
                    var layer = LayerFactory.Instance.CreateLayer(uri, map);
                    if (layer == null) throw new ToolException("Layer gagal dibuat dari: " + uri);
                    if (!string.IsNullOrWhiteSpace(a.Str("name"))) layer.SetName(a.Str("name"));
                    return new { added = layer.Name, type = layer.GetType().Name };
                }));

            r.Add("layer_remove", "Remove a layer from a map.", S("layer", MapP, LayerP),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var map = Pro.GetMap(a.Str("map"));
                    var l = Pro.GetLayer(map, a.ReqStr("layer"));
                    map.RemoveLayer(l);
                    return new { removed = a.Str("layer") };
                }));

            r.Add("layer_rename", "Rename a layer.", S("layer,new_name", MapP, LayerP, ("new_name", "string", "New name")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var l = Pro.GetLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    l.SetName(a.ReqStr("new_name"));
                    return new { renamed = a.Str("new_name") };
                }));

            r.Add("layer_set_visibility", "Show or hide a layer.", S("layer,visible", MapP, LayerP, ("visible", "boolean", "true = show")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var l = Pro.GetLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    l.SetVisibility(a.Bool("visible", true));
                    return new { layer = l.Name, visible = a.Bool("visible", true) };
                }));

            r.Add("layer_move", "Change draw order: move a layer to an index in the map's top-level layer list (0 = top).", S("layer,index", MapP, LayerP, ("index", "integer", "Target index (0 = top)")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var map = Pro.GetMap(a.Str("map"));
                    var l = Pro.GetLayer(map, a.ReqStr("layer"));
                    map.MoveLayer(l, a.Int("index", 0));
                    return new { moved = l.Name, index = a.Int("index", 0) };
                }));

            r.Add("layer_set_transparency", "Layer transparency 0 (opaque) to 100 (invisible).", S("layer,transparency", MapP, LayerP, ("transparency", "number", "0-100")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var l = Pro.GetLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    l.SetTransparency(Math.Max(0, Math.Min(100, a.Dbl("transparency", 0))));
                    return new { layer = l.Name, transparency = a.Dbl("transparency", 0) };
                }));

            r.Add("layer_set_scale_range", "Set visibility scale range (0 = no limit).", S("layer", MapP, LayerP, ("min_scale", "number", "Zoomed-out limit, e.g. 100000 (0 = none)"), ("max_scale", "number", "Zoomed-in limit (0 = none)")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var l = Pro.GetLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    if (a.Has("min_scale")) l.SetMinScale(a.Dbl("min_scale", 0));
                    if (a.Has("max_scale")) l.SetMaxScale(a.Dbl("max_scale", 0));
                    return new { layer = l.Name, minScale = l.MinScale, maxScale = l.MaxScale };
                }));

            r.Add("layer_set_definition_query", "Set (or clear with empty string) the definition query (SQL where clause) of a feature layer.", S("layer,query", MapP, LayerP, ("query", "string", "SQL where clause, e.g. \"POP > 1000\"; empty clears")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    fl.SetDefinitionQuery(a.Str("query", ""));
                    return new { layer = fl.Name, definitionQuery = fl.DefinitionQuery };
                }));

            r.Add("layer_select", "Select features by attribute (SQL where clause).", S("layer,where", MapP, LayerP, ("where", "string", "SQL where clause"), ("method", "string", "New (default), Add, Remove, Subset")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    var method = Rf.ParseEnum(a.Str("method"), SelectionCombinationMethod.New);
                    var sel = fl.Select(new QueryFilter { WhereClause = a.ReqStr("where") }, method);
                    return new { layer = fl.Name, selected = sel.GetCount() };
                }));

            r.Add("layer_clear_selection", "Clear the selection of a layer.", S("layer", MapP, LayerP),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    fl.Select(new QueryFilter { WhereClause = "1=0" }, SelectionCombinationMethod.New);
                    return new { layer = fl.Name, selected = 0 };
                }));
        }
    }
}
