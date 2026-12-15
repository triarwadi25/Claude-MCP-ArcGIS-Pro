using System;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Core.CIM;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class LabelTools
    {
        public static void Register(ToolRegistry r)
        {
            var map = ("map", "string", "Map name (default: active map)");

            r.Add("label_enable", "Turn labels on or off for a feature layer.", S("layer,enabled", map, ("layer", "string", "Layer name"), ("enabled", "boolean", "true = show labels")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    fl.SetLabelVisibility(a.Bool("enabled", true));
                    return new { layer = fl.Name, labels = a.Bool("enabled", true) };
                }));

            r.Add("label_set", "Configure labeling of a feature layer: label field or Arcade expression, font, size, color, where clause. Also turns labels on.",
                S("layer", map, ("layer", "string", "Layer name"), ("field", "string", "Field to label with"), ("expression", "string", "Arcade expression, e.g. $feature.NAME + TextFormatting.NewLine + $feature.POP"),
                    ("font", "string", "Font family, e.g. Arial"), ("font_style", "string", "Regular, Bold, Italic"), ("size", "number", "Font size in points"),
                    ("color", "string", "Text color"), ("where", "string", "Only label features matching this SQL")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    var def = fl.GetDefinition() as CIMFeatureLayer ?? throw new ToolException("Definisi layer tidak tersedia.");
                    var lc = def.LabelClasses?.FirstOrDefault();
                    if (lc == null)
                    {
                        lc = new CIMLabelClass { Name = "Class 1", Visibility = true };
                        def.LabelClasses = new[] { lc };
                    }
                    string expr = a.Str("expression");
                    if (expr == null && a.Str("field") != null) expr = "$feature[\"" + a.Str("field").Replace("\"", "") + "\"]";
                    if (expr != null) { lc.ExpressionEngine = LabelExpressionEngine.Arcade; lc.Expression = expr; }
                    if (a.Has("where")) lc.WhereClause = a.Str("where");
                    if (a.Has("font") || a.Has("size") || a.Has("color") || a.Has("font_style"))
                    {
                        var ts = SymbolFactory.Instance.ConstructTextSymbol(Pro.Color(a.Str("color"), "#000000"), a.Dbl("size", 10), a.Str("font", "Arial"), a.Str("font_style", "Regular"));
                        lc.TextSymbol = ts.MakeSymbolReference();
                    }
                    lc.Visibility = true;
                    def.LabelVisibility = true;
                    fl.SetDefinition(def);
                    fl.SetLabelVisibility(true);
                    return new { layer = fl.Name, expression = lc.Expression, labels = true };
                }));

            r.Add("label_get", "Show the current label settings of a feature layer.", S("layer", map, ("layer", "string", "Layer name")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var fl = Pro.GetFeatureLayer(Pro.GetMap(a.Str("map")), a.ReqStr("layer"));
                    var def = fl.GetDefinition() as CIMFeatureLayer;
                    return new
                    {
                        layer = fl.Name, labelsVisible = def?.LabelVisibility,
                        classes = def?.LabelClasses?.Select(c => new { c.Name, c.Expression, engine = c.ExpressionEngine.ToString(), c.WhereClause, c.Visibility }).ToList()
                    };
                }));
        }
    }
}
