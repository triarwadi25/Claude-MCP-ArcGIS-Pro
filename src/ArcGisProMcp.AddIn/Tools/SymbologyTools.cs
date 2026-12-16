using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Core.CIM;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class SymbologyTools
    {
        /// <summary>Mencari color ramp berdasarkan nama di semua style project (QueuedTask).</summary>
        public static CIMColorRamp GetRamp(string name, string fallbackName)
        {
            var styles = Project.Current.GetItems<StyleProjectItem>().ToList();
            styles = styles.OrderBy(s => s.Name == "ArcGIS Colors" ? 0 : 1).ToList();
            foreach (var wanted in new[] { name, fallbackName })
            {
                if (string.IsNullOrWhiteSpace(wanted)) continue;
                foreach (var st in styles)
                {
                    var found = st.SearchColorRamps(wanted);
                    var exact = found.FirstOrDefault(f => string.Equals(f.Name, wanted, StringComparison.OrdinalIgnoreCase)) ?? found.FirstOrDefault();
                    if (exact != null) return exact.ColorRamp;
                }
            }
            foreach (var st in styles)
            {
                var any = st.SearchColorRamps("").FirstOrDefault();
                if (any != null) return any.ColorRamp;
            }
            throw new ToolException("Color ramp tidak ditemukan. Gunakan symbology_list_color_ramps untuk melihat nama yang tersedia.");
        }

        private static CIMSymbolReference Template(FeatureLayer fl, string color, string outline, double size, double width, double outlineWidth)
        {
            var c = Pro.Color(color, "#4A90D9");
            switch (fl.ShapeType)
            {
                case esriGeometryType.esriGeometryPoint:
                case esriGeometryType.esriGeometryMultipoint:
                    return SymbolFactory.Instance.ConstructPointSymbol(c, size, SimpleMarkerStyle.Circle).MakeSymbolReference();
                case esriGeometryType.esriGeometryPolyline:
                    return SymbolFactory.Instance.ConstructLineSymbol(c, width, SimpleLineStyle.Solid).MakeSymbolReference();
                default:
                    var stroke = SymbolFactory.Instance.ConstructStroke(Pro.Color(outline, "#404040"), outlineWidth, SimpleLineStyle.Solid);
                    return SymbolFactory.Instance.ConstructPolygonSymbol(c, SimpleFillStyle.Solid, stroke).MakeSymbolReference();
            }
        }

        public static void Register(ToolRegistry r)
        {
            var map = ("map", "string", "Map name (default: active map)");
            var layer = ("layer", "string", "Feature layer name");
            var ramp = ("color_ramp", "string", "Color ramp name, e.g. 'Yellow to Red' (see symbology_list_color_ramps)");

            r.Add("symbology_list_color_ramps", "Search color ramp names available in the project styles.", S("", ("search", "string", "Search text (empty = first 60)")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    Pro.RequireProject();
                    var names = new List<string>();
                    foreach (var st in Project.Current.GetItems<StyleProjectItem>())
                        foreach (var cr in st.SearchColorRamps(a.Str("search", ""))) names.Add(cr.Name);
                    return new { count = names.Count, names = names.Distinct().Take(60).ToList() };
                }));

            r.Add("symbology_get", "Describe the current renderer of a layer (feature or raster).", S("layer", map, ("layer", "string", "Layer name")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var l = Pro.GetLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    if (l is FeatureLayer fl)
                    {
                        var rend = fl.GetRenderer();
                        string[] flds = null; int? cls = null;
                        if (rend is CIMUniqueValueRenderer uv) { flds = uv.Fields; cls = uv.Groups?.Sum(g => g.Classes?.Length ?? 0); }
                        else if (rend is CIMClassBreaksRenderer cb) { flds = new[] { cb.Field }; cls = cb.Breaks?.Length; }
                        return new { layer = fl.Name, renderer = rend?.GetType().Name, fields = flds, classes = cls };
                    }
                    return new { layer = l.Name, renderer = "gunakan raster_get_info untuk layer raster", fields = (string[])null, classes = (int?)null };
                }));

            r.Add("symbology_set_simple", "Single-symbol renderer for a feature layer. Colors: #RRGGBB, #RRGGBBAA, 'r,g,b' or names (red, blue, none...).",
                S("layer", map, layer, ("color", "string", "Fill/marker/line color"), ("outline_color", "string", "Polygon outline color"),
                    ("outline_width", "number", "Polygon outline width (pt)"), ("size", "number", "Point size (pt)"), ("width", "number", "Line width (pt)"),
                    ("marker_style", "string", "Circle, Square, Diamond, Triangle, Cross, X ..."), ("line_style", "string", "Solid, Dash, Dot, DashDot ..."),
                    ("fill_style", "string", "Solid, Null (hollow), ForwardDiagonal, Cross ...")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    var c = Pro.Color(a.Str("color"), "#4A90D9");
                    CIMSymbol sym;
                    switch (fl.ShapeType)
                    {
                        case esriGeometryType.esriGeometryPoint:
                        case esriGeometryType.esriGeometryMultipoint:
                            sym = SymbolFactory.Instance.ConstructPointSymbol(c, a.Dbl("size", 6), Rf.ParseEnum(a.Str("marker_style"), SimpleMarkerStyle.Circle)); break;
                        case esriGeometryType.esriGeometryPolyline:
                            sym = SymbolFactory.Instance.ConstructLineSymbol(c, a.Dbl("width", 1.5), Rf.ParseEnum(a.Str("line_style"), SimpleLineStyle.Solid)); break;
                        default:
                            var stroke = SymbolFactory.Instance.ConstructStroke(Pro.Color(a.Str("outline_color"), "#404040"), a.Dbl("outline_width", 0.8), SimpleLineStyle.Solid);
                            sym = SymbolFactory.Instance.ConstructPolygonSymbol(c, Rf.ParseEnum(a.Str("fill_style"), SimpleFillStyle.Solid), stroke); break;
                    }
                    fl.SetRenderer(new CIMSimpleRenderer { Symbol = sym.MakeSymbolReference() });
                    return new { layer = fl.Name, renderer = "SimpleRenderer" };
                }));

            r.Add("symbology_unique_values", "Unique-value renderer (categories) on one or more fields.",
                S("layer,fields", map, layer, ("fields", "array", "Field name(s)"), ramp, ("color", "string", "Template color (optional)")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    var fields = a.StrList("fields").ToArray();
                    var def = new UniqueValueRendererDefinition(fields.ToList(), Template(fl, a.Str("color"), null, 6, 1.5, 0.8), GetRamp(a.Str("color_ramp"), "Basic Random"));
                    fl.SetRenderer(fl.CreateRenderer(def));
                    return new { layer = fl.Name, renderer = "UniqueValueRenderer", fields };
                }));

            r.Add("symbology_graduated_colors", "Graduated-colors renderer (choropleth) on a numeric field.",
                S("layer,field", map, layer, ("field", "string", "Numeric field"), ("method", "string", "NaturalBreaks (default), EqualInterval, Quantile, StandardDeviation, GeometricalInterval, DefinedInterval"),
                    ("classes", "integer", "Number of classes (default 5)"), ramp, ("exclusion_clause", "string", "SQL for values to exclude, e.g. \"POP < 0\"")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    var def = new GraduatedColorsRendererDefinition
                    {
                        ClassificationField = a.ReqStr("field"),
                        ClassificationMethod = Rf.ParseEnum(a.Str("method"), ClassificationMethod.NaturalBreaks),
                        BreakCount = a.Int("classes", 5),
                        ColorRamp = GetRamp(a.Str("color_ramp"), "Yellow to Red"),
                        SymbolTemplate = Template(fl, null, null, 6, 1.5, 0.4)
                    };
                    if (a.Has("exclusion_clause")) def.ExclusionClause = a.Str("exclusion_clause");
                    fl.SetRenderer(fl.CreateRenderer(def));
                    return new { layer = fl.Name, renderer = "GraduatedColors", field = def.ClassificationField, classes = def.BreakCount };
                }));

            r.Add("symbology_graduated_symbols", "Graduated-symbols renderer (size by value) on a numeric field.",
                S("layer,field", map, layer, ("field", "string", "Numeric field"), ("method", "string", "NaturalBreaks (default), EqualInterval, Quantile ..."),
                    ("classes", "integer", "Number of classes (default 5)"), ("min_size", "number", "Smallest symbol size (default 4)"), ("max_size", "number", "Largest symbol size (default 20)"), ramp, ("color", "string", "Symbol color")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    var def = new GraduatedSymbolsRendererDefinition
                    {
                        ClassificationField = a.ReqStr("field"),
                        ClassificationMethod = Rf.ParseEnum(a.Str("method"), ClassificationMethod.NaturalBreaks),
                        BreakCount = a.Int("classes", 5),
                        MinimumSymbolSize = a.Dbl("min_size", 4),
                        MaximumSymbolSize = a.Dbl("max_size", 20),
                        SymbolTemplate = Template(fl, a.Str("color"), null, 6, 1.5, 0.4)
                    };
                    if (a.Has("color_ramp")) Rf.TrySet(def, new[] { "ColorRamp" }, GetRamp(a.Str("color_ramp"), null));
                    fl.SetRenderer(fl.CreateRenderer(def));
                    return new { layer = fl.Name, renderer = "GraduatedSymbols", field = def.ClassificationField, classes = def.BreakCount };
                }));
        }
    }
}
