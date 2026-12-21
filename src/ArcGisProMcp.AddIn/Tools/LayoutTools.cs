using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Core.CIM;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class LayoutTools
    {
        private static readonly string[] Factories = { "ArcGIS.Desktop.Layouts.ElementFactory", "ArcGIS.Desktop.Layouts.LayoutElementFactory" };

        private static readonly Dictionary<string, (double w, double h)> PageMm = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase)
        {
            ["A0"] = (841, 1189), ["A1"] = (594, 841), ["A2"] = (420, 594), ["A3"] = (297, 420), ["A4"] = (210, 297), ["A5"] = (148, 210),
            ["Letter"] = (215.9, 279.4), ["Legal"] = (215.9, 355.6), ["Tabloid"] = (279.4, 431.8)
        };

        internal static Layout GetLayout(string name)
        {
            Pro.RequireProject();
            if (string.IsNullOrWhiteSpace(name))
            {
                var v = LayoutView.Active;
                if (v?.Layout != null) return v.Layout;
            }
            var items = Project.Current.GetItems<LayoutProjectItem>().ToList();
            var it = string.IsNullOrWhiteSpace(name) ? items.FirstOrDefault() : items.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
            if (it == null) throw new ToolException(string.IsNullOrWhiteSpace(name) ? "Project belum memiliki layout. Gunakan layout_create." : $"Layout '{name}' tidak ditemukan. Ada: {string.Join(", ", items.Select(i => i.Name))}");
            return it.GetLayout();
        }

        private static MapFrame GetFrame(Layout layout, string name)
        {
            var frames = layout.GetElementsAsFlattenedList().OfType<MapFrame>().ToList();
            var f = string.IsNullOrWhiteSpace(name) ? frames.FirstOrDefault() : frames.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            return f ?? throw new ToolException(string.IsNullOrWhiteSpace(name) ? "Layout tidak punya map frame." : $"Map frame '{name}' tidak ditemukan. Ada: {string.Join(", ", frames.Select(x => x.Name))}");
        }

        private static NorthArrowStyleItem FindNorthArrowStyle(string preferred)
        {
            var styles = Project.Current.GetItems<StyleProjectItem>().OrderBy(x => x.Name == "ArcGIS 2D" ? 0 : 1).ToList();
            foreach (var q in new[] { preferred, "" })
                foreach (var st in styles)
                {
                    try
                    {
                        var r = st.SearchNorthArrows(q);
                        if (r != null && r.Count > 0) return r.FirstOrDefault(i => string.Equals(i.Name, preferred, StringComparison.OrdinalIgnoreCase)) ?? r[0];
                    }
                    catch { }
                }
            return null;
        }

        private static ScaleBarStyleItem FindScaleBarStyle(string preferred)
        {
            var styles = Project.Current.GetItems<StyleProjectItem>().OrderBy(x => x.Name == "ArcGIS 2D" ? 0 : 1).ToList();
            foreach (var q in new[] { preferred, "" })
                foreach (var st in styles)
                {
                    try
                    {
                        var r = st.SearchScaleBars(q);
                        if (r != null && r.Count > 0) return r.FirstOrDefault(i => string.Equals(i.Name, preferred, StringComparison.OrdinalIgnoreCase)) ?? r[0];
                    }
                    catch { }
                }
            return null;
        }

        /// <summary>Envelope bila width/height diisi, selain itu titik (Pro menghitung ukuran default).</summary>
        private static Geometry Place(Args a)
        {
            double x = a.ReqDbl("x"), y = a.ReqDbl("y");
            if (a.Has("width") && a.Has("height"))
                return EnvelopeBuilderEx.CreateEnvelope(x, y, x + a.Dbl("width", 0), y + a.Dbl("height", 0));
            return MapPointBuilderEx.CreateMapPoint(x, y);
        }

        /// <summary>Legenda, north arrow, dan scale bar dibuat lewat satu perintah sejak Pro 3.0 (bukan CreateLegend/CreateNorthArrow/CreateScaleBar versi 2.x).</summary>
        private static string AddSurround(Layout layout, Geometry geom, MapSurroundInfo info, string name)
        {
            var el = ElementFactory.Instance.CreateMapSurroundElement(layout, geom, info, string.IsNullOrWhiteSpace(name) ? null : name);
            if (el == null) throw new ToolException("Elemen tidak berhasil dibuat.");
            return el.Name;
        }

        private static Dictionary<string, object> Strs(string name, string text = null)
        {
            var d = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(name)) d["name"] = name;
            if (text != null) d["text"] = text;
            return d;
        }

        private static object Elem(Layout layout, string[] methods, object[] cands, string name, string text = null)
        {
            var el = Rf.CallFactory(Factories, methods, cands, Strs(name, text));
            if (el is Element e && !string.IsNullOrWhiteSpace(name)) { try { e.SetName(name); } catch { } }
            return el;
        }

        public static void Register(ToolRegistry r)
        {
            var lay = ("layout", "string", "Layout name (default: active layout)");
            var nm = ("name", "string", "Element name (optional)");
            var xywh = new[] { ("x", "number", "Left position in layout page units"), ("y", "number", "Bottom position"), ("width", "number", "Width"), ("height", "number", "Height") };

            r.Add("layout_list", "List layouts in the project.", S(""),
                async a => await QueuedTask.Run<object>(() =>
                {
                    Pro.RequireProject();
                    return new { active = LayoutView.Active?.Layout?.Name, layouts = Project.Current.GetItems<LayoutProjectItem>().Select(i => i.Name).ToList() };
                }));

            r.Add("layout_create", "Create a new layout and open it. Page sizes: A0-A5, Letter, Legal, Tabloid or custom width/height.",
                S("name", ("name", "string", "Layout name"), ("page_size", "string", "A4 (default), A3, Letter ..."), ("orientation", "string", "landscape (default) or portrait"),
                    ("width", "number", "Custom width (overrides page_size)"), ("height", "number", "Custom height"), ("units", "string", "cm (default), mm, in, pt")),
                async a =>
                {
                    var layout = await QueuedTask.Run(() =>
                    {
                        Pro.RequireProject();
                        var units = (a.Str("units", "cm") ?? "cm").ToLowerInvariant();
                        double mmPer = units == "mm" ? 1 : units == "in" || units == "inch" || units == "inches" ? 25.4 : units == "pt" || units == "points" ? 25.4 / 72 : 10;
                        var lu = units == "mm" ? LinearUnit.Millimeters : units == "in" || units == "inch" || units == "inches" ? LinearUnit.Inches : units == "pt" || units == "points" ? LinearUnit.Points : LinearUnit.Centimeters;
                        double w, h;
                        if (a.Has("width") && a.Has("height")) { w = a.Dbl("width", 0); h = a.Dbl("height", 0); }
                        else
                        {
                            var ps = a.Str("page_size", "A4");
                            if (!PageMm.TryGetValue(ps, out var sz)) throw new ToolException($"page_size '{ps}' tidak dikenal: {string.Join(", ", PageMm.Keys)}");
                            w = sz.w / mmPer; h = sz.h / mmPer;
                            if (string.Equals(a.Str("orientation", "landscape"), "landscape", StringComparison.OrdinalIgnoreCase)) { var t = w; w = Math.Max(w, h); h = Math.Min(t, h); }
                            else { var t = w; w = Math.Min(w, h); h = Math.Max(t, h); }
                        }
                        var l = LayoutFactory.Instance.CreateLayout(w, h, lu);
                        l.SetName(a.ReqStr("name"));
                        return l;
                    });
                    await Pro.OnUi(async () => { await FrameworkApplication.Panes.CreateLayoutPaneAsync(layout); return 0; });
                    return new { created = a.Str("name") };
                });

            r.Add("layout_open", "Open (activate) a layout view.", S("layout", lay),
                async a =>
                {
                    var layout = await QueuedTask.Run(() => GetLayout(a.Str("layout")));
                    await Pro.OnUi(async () => { await FrameworkApplication.Panes.CreateLayoutPaneAsync(layout); return 0; });
                    return new { opened = layout.Name };
                });

            r.Add("layout_list_elements", "List elements (map frames, text, legends, north arrows, scale bars ...) of a layout.", S("layout", lay),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var pg = layout.GetPage();
                    return new
                    {
                        layout = layout.Name,
                        page = new { pg.Width, pg.Height, units = pg.Units?.ToString() },
                        elements = layout.GetElementsAsFlattenedList().Select(e =>
                        {
                            var b = Pro.Safe(() => e.GetBounds()) as Envelope;
                            return new { name = e.Name, type = e.GetType().Name, x = b?.XMin, y = b?.YMin, width = b?.Width, height = b?.Height };
                        }).ToList()
                    };
                }));

            r.Add("layout_add_mapframe", "Add a map frame showing a map. Position/size in layout page units (see layout_list_elements for the page size).",
                S("x,y,width,height", new[] { lay, ("map", "string", "Map to show (default: active map)"), nm, xywh[0], xywh[1], xywh[2], xywh[3], ("zoom_to_layer", "string", "Zoom the frame to this layer"), ("scale", "number", "Set frame scale") }),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var map = Pro.GetMap(a.Str("map"));
                    var x = a.ReqDbl("x"); var y = a.ReqDbl("y");
                    var env = EnvelopeBuilderEx.CreateEnvelope(x, y, x + a.ReqDbl("width"), y + a.ReqDbl("height"));
                    var el = Elem(layout, new[] { "CreateMapFrameElement", "CreateMapFrame" }, new object[] { layout, env, map }, a.Str("name"));
                    var frame = el as MapFrame ?? throw new ToolException("Map frame tidak terbuat.");
                    if (a.Has("zoom_to_layer"))
                    {
                        var l = Pro.GetLayer(map, a.Str("zoom_to_layer"));
                        var ext = (l as FeatureLayer)?.QueryExtent() ?? throw new ToolException("zoom_to_layer hanya untuk feature layer.");
                        Rf.Invoke(frame, null, new[] { "SetCamera" }, new object[] { l, ext });
                    }
                    if (a.Has("scale")) { var cam = frame.Camera; cam.Scale = a.Dbl("scale", 0); frame.SetCamera(cam); }
                    return new { added = frame.Name, map = map.Name };
                }));

            r.Add("layout_set_mapframe", "Change a map frame: show another map, zoom to a layer, or set scale.",
                S("", lay, ("map_frame", "string", "Map frame name (default: first)"), ("map", "string", "Switch to this map"), ("zoom_to_layer", "string", "Layer to zoom to"), ("scale", "number", "Scale denominator")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var frame = GetFrame(layout, a.Str("map_frame"));
                    if (a.Has("map")) frame.SetMap(Pro.GetMap(a.Str("map")));
                    var map = frame.Map;
                    if (a.Has("zoom_to_layer"))
                    {
                        var l = Pro.GetLayer(map, a.Str("zoom_to_layer"));
                        var ext = (l as FeatureLayer)?.QueryExtent() ?? throw new ToolException("zoom_to_layer hanya untuk feature layer.");
                        Rf.Invoke(frame, null, new[] { "SetCamera" }, new object[] { l, ext });
                    }
                    if (a.Has("scale")) { var cam = frame.Camera; cam.Scale = a.Dbl("scale", 0); frame.SetCamera(cam); }
                    return new { frame = frame.Name, map = map?.Name, scale = frame.Camera?.Scale };
                }));

            r.Add("layout_add_text", "Add a text element (title, subtitle, note) at a position.",
                S("text,x,y", lay, nm, ("text", "string", "Text content"), ("x", "number", "X position (page units)"), ("y", "number", "Y position (page units)"),
                    ("size", "number", "Font size pt (default 14)"), ("font", "string", "Font family (default Arial)"), ("font_style", "string", "Regular, Bold ..."), ("color", "string", "Text color")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var ts = SymbolFactory.Instance.ConstructTextSymbol(Pro.Color(a.Str("color"), "#000000"), a.Dbl("size", 14), a.Str("font", "Arial"), a.Str("font_style", "Regular"));
                    var coord = new Coordinate2D(a.ReqDbl("x"), a.ReqDbl("y"));
                    var pt = MapPointBuilderEx.CreateMapPoint(coord.X, coord.Y);
                    var cands = new List<object> { layout, coord, pt, ts };
                    var tt = Rf.FindType("ArcGIS.Desktop.Layouts.TextType");
                    if (tt != null && Enum.GetNames(tt).Contains("PointText")) cands.Add(Enum.Parse(tt, "PointText"));
                    var el = Elem(layout, new[] { "CreatePointTextGraphicElement", "CreateTextGraphicElement" }, cands.ToArray(), a.Str("name"), a.ReqStr("text"));
                    if (el is GraphicElement ge && ge.GetGraphic() is CIMTextGraphic g && g.Text != a.Str("text")) { g.Text = a.Str("text"); ge.SetGraphic(g); }
                    return new { added = (el as Element)?.Name };
                }));

            r.Add("layout_update_text", "Change the text of an existing text element.", S("element,text", lay, ("element", "string", "Element name"), ("text", "string", "New text")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var ge = layout.FindElement(a.ReqStr("element")) as GraphicElement ?? throw new ToolException("Elemen teks tidak ditemukan.");
                    var g = ge.GetGraphic() as CIMTextGraphic ?? throw new ToolException("Elemen bukan teks.");
                    g.Text = a.ReqStr("text");
                    ge.SetGraphic(g);
                    return new { updated = ge.Name };
                }));

            var optSize = new[] { ("width", "number", "Width (optional; if omitted Pro picks a default size)"), ("height", "number", "Height (optional)") };

            r.Add("layout_add_legend", "Add a legend linked to a map frame. x,y = lower-left corner; width/height optional.",
                S("x,y", new[] { lay, ("map_frame", "string", "Map frame name (default: first)"), nm, xywh[0], xywh[1], optSize[0], optSize[1] }),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var frame = GetFrame(layout, a.Str("map_frame"));
                    var info = new LegendInfo { MapFrameName = frame.Name };
                    return new { added = AddSurround(layout, Place(a), info, a.Str("name")), mapFrame = frame.Name };
                }));

            r.Add("layout_add_north_arrow", "Add a north arrow linked to a map frame. x,y = lower-left corner; width/height optional.",
                S("x,y", new[] { lay, ("map_frame", "string", "Map frame name (default: first)"), nm, xywh[0], xywh[1], optSize[0], optSize[1], ("style", "string", "Style name, default 'ArcGIS North 10'") }),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var frame = GetFrame(layout, a.Str("map_frame"));
                    var info = new NorthArrowInfo { MapFrameName = frame.Name };
                    var style = FindNorthArrowStyle(a.Str("style", "ArcGIS North 10"));
                    if (style != null) info.NorthArrowStyleItem = style;
                    return new { added = AddSurround(layout, Place(a), info, a.Str("name")), mapFrame = frame.Name, style = style?.Name };
                }));

            r.Add("layout_add_scale_bar", "Add a scale bar linked to a map frame. x,y = lower-left corner; width/height optional.",
                S("x,y", new[] { lay, ("map_frame", "string", "Map frame name (default: first)"), nm, xywh[0], xywh[1], optSize[0], optSize[1], ("style", "string", "Style name, default 'Alternating Scale Bar 1'") }),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var frame = GetFrame(layout, a.Str("map_frame"));
                    var info = new ScaleBarInfo { MapFrameName = frame.Name };
                    var style = FindScaleBarStyle(a.Str("style", "Alternating Scale Bar 1"));
                    if (style != null) info.ScaleBarStyleItem = style;
                    return new { added = AddSurround(layout, Place(a), info, a.Str("name")), mapFrame = frame.Name, style = style?.Name };
                }));

            r.Add("layout_remove_element", "Delete an element from a layout.", S("element", lay, ("element", "string", "Element name")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var layout = GetLayout(a.Str("layout"));
                    var e = layout.FindElement(a.ReqStr("element")) ?? throw new ToolException("Elemen tidak ditemukan.");
                    layout.DeleteElement(e);
                    return new { removed = a.Str("element") };
                }));
        }
    }
}
