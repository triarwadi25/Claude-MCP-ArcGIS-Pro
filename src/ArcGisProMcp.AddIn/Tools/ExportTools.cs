using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class ExportTools
    {
        private static ExportFormat MakeFormat(string fmt, string path, int dpi)
        {
            switch ((fmt ?? "").ToLowerInvariant().TrimStart('.'))
            {
                case "pdf": return new PDFFormat { OutputFileName = path, Resolution = dpi };
                case "png": return new PNGFormat { OutputFileName = path, Resolution = dpi };
                case "jpg": case "jpeg": return new JPEGFormat { OutputFileName = path, Resolution = dpi };
                case "tif": case "tiff": return new TIFFFormat { OutputFileName = path, Resolution = dpi };
                default: throw new ToolException("Format ekspor didukung: pdf, png, jpg, tif.");
            }
        }

        private static string FormatFromPath(string path, string fmt) =>
            string.IsNullOrWhiteSpace(fmt) ? Path.GetExtension(path) : fmt;

        public static void Register(ToolRegistry r)
        {
            var map = ("map", "string", "Map name (default: active map)");

            r.Add("export_layout", "Export a layout to PDF/PNG/JPG/TIF.",
                S("path", ("layout", "string", "Layout name (default: active)"), ("path", "string", @"Output file, e.g. C:\out\map.pdf"), ("format", "string", "pdf, png, jpg, tif (default: from extension)"), ("dpi", "integer", "Resolution (default 300)")),
                async a =>
                {
                    var path = a.ReqStr("path");
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                    await QueuedTask.Run(() =>
                    {
                        var layout = LayoutTools.GetLayout(a.Str("layout"));
                        layout.Export(MakeFormat(FormatFromPath(path, a.Str("format")), path, a.Int("dpi", 300)));
                    });
                    return new { exported = path, bytes = new FileInfo(path).Length };
                });

            r.Add("export_map", "Export the map view (not a layout) to PDF/PNG/JPG/TIF.",
                S("path", map, ("path", "string", "Output file"), ("format", "string", "pdf, png, jpg, tif"), ("dpi", "integer", "Resolution (default 150)"), ("width", "integer", "Pixel width (optional)"), ("height", "integer", "Pixel height (optional)")),
                async a =>
                {
                    var path = a.ReqStr("path");
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var mv = await Pro.ActivateMapAsync(m);
                    await QueuedTask.Run(() =>
                    {
                        var f = MakeFormat(FormatFromPath(path, a.Str("format")), path, a.Int("dpi", 150));
                        if (a.Has("width")) Rf.TrySet(f, new[] { "Width" }, a.Int("width", 0));
                        if (a.Has("height")) Rf.TrySet(f, new[] { "Height" }, a.Int("height", 0));
                        mv.Export(f);
                    });
                    return new { exported = path, bytes = new FileInfo(path).Length };
                });

            r.Add("map_screenshot", "Capture the current map view as an image so you can visually check symbology, extent and labels.",
                S("", map, ("width", "integer", "Pixel width (default 1280)")),
                async a =>
                {
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var mv = await Pro.ActivateMapAsync(m);
                    var tmp = Pro.TempFile(".png");
                    try
                    {
                        await QueuedTask.Run(() =>
                        {
                            var f = new PNGFormat { OutputFileName = tmp, Resolution = 96 };
                            Rf.TrySet(f, new[] { "Width" }, a.Int("width", 1280));
                            mv.Export(f);
                        });
                        return new McpImage { Data = File.ReadAllBytes(tmp), Text = "Map '" + m.Name + "'" };
                    }
                    finally { try { File.Delete(tmp); } catch { } }
                });

            r.Add("layout_screenshot", "Render a layout to an image to check its composition.",
                S("", ("layout", "string", "Layout name (default: active)"), ("dpi", "integer", "Default 72")),
                async a =>
                {
                    var tmp = Pro.TempFile(".png");
                    try
                    {
                        string nm = null;
                        await QueuedTask.Run(() =>
                        {
                            var layout = LayoutTools.GetLayout(a.Str("layout"));
                            nm = layout.Name;
                            layout.Export(MakeFormat("png", tmp, a.Int("dpi", 72)));
                        });
                        return new McpImage { Data = File.ReadAllBytes(tmp), Text = "Layout '" + nm + "'" };
                    }
                    finally { try { File.Delete(tmp); } catch { } }
                });

            r.Add("export_layer",
                "Export a layer/table to a file or geodatabase: .shp, a feature class path inside .gdb/.geodatabase, .csv/.dbf, .xlsx, or .geojson/.json. Exports selected features if a selection exists.",
                S("layer,output", map, ("layer", "string", "Layer or table name"), ("output", "string", @"Output path, e.g. C:\out\roads.shp, C:\data\my.gdb\roads, C:\out\table.csv, C:\out\t.xlsx"), ("where", "string", "Optional SQL filter")),
                async a =>
                {
                    var layer = a.ReqStr("layer"); var output = a.ReqStr("output"); var where = a.Str("where", "");
                    var ext = Path.GetExtension(output).ToLowerInvariant();
                    var dir = Path.GetDirectoryName(Path.GetFullPath(output));
                    if (!output.Contains(".gdb") && !output.Contains(".geodatabase")) Directory.CreateDirectory(dir);
                    string tool; System.Collections.Generic.List<string> args;
                    switch (ext)
                    {
                        case ".csv": case ".dbf": tool = "conversion.ExportTable"; args = new System.Collections.Generic.List<string> { layer, output, where }; break;
                        case ".xlsx": case ".xls": tool = "conversion.TableToExcel"; args = new System.Collections.Generic.List<string> { layer, output }; break;
                        case ".geojson": case ".json": tool = "conversion.FeaturesToJSON"; args = new System.Collections.Generic.List<string> { layer, output, "FORMATTED", "NO_Z_VALUES", "NO_M_VALUES", "GEOJSON" }; break;
                        default: tool = "conversion.ExportFeatures"; args = new System.Collections.Generic.List<string> { layer, output, where }; break;
                    }
                    var o = await Gp.RunOrThrowAsync(tool, args, null, false);
                    return new { exported = output, tool, messages = o.Messages.TakeLast(4) };
                });
        }
    }
}
