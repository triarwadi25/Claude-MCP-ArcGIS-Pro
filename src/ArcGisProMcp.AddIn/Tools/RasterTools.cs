using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    /// <summary>Simbologi raster (RGB composite, stretch, classify, unique values) lewat colorizer Pro SDK.</summary>
    internal static class RasterTools
    {
        private sealed class Preset { public string Desc; public Func<int, int[]> Resolve; }

        private static Preset P(string desc, params int[] bands) => new Preset { Desc = desc, Resolve = n => bands };

        private static Preset S2(string desc, params string[] labels) => new Preset
        {
            Desc = desc + " (susunan band Sentinel-2 standar 10/12/13 band: B1..B8,B8A,B9,[B10],B11,B12)",
            Resolve = n =>
            {
                string[] o13 = { "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8", "B8A", "B9", "B10", "B11", "B12" };
                string[] o12 = { "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8", "B8A", "B9", "B11", "B12" };
                string[] o10 = { "B2", "B3", "B4", "B5", "B6", "B7", "B8", "B8A", "B11", "B12" };
                var o = n == 13 ? o13 : n == 12 ? o12 : n == 10 ? o10 : null;
                if (o == null) throw new ToolException($"Raster memiliki {n} band; susunan Sentinel-2 tidak dikenali. Isi red/green/blue secara manual.");
                return labels.Select(l => { var i = Array.IndexOf(o, l); if (i < 0) throw new ToolException($"Band {l} tidak ada pada raster {n}-band."); return i + 1; }).ToArray();
            }
        };

        private static readonly Dictionary<string, Preset> Presets = new Dictionary<string, Preset>(StringComparer.OrdinalIgnoreCase)
        {
            ["landsat8_true_color"] = P("Landsat 8/9 True Color (4-3-2)", 4, 3, 2),
            ["landsat8_false_color"] = P("Landsat 8/9 False Color Infrared (5-4-3)", 5, 4, 3),
            ["landsat8_agriculture"] = P("Landsat 8/9 Agriculture (6-5-2)", 6, 5, 2),
            ["landsat8_swir"] = P("Landsat 8/9 Short-wave Infrared (7-6-4)", 7, 6, 4),
            ["landsat8_vegetation"] = P("Landsat 8/9 Vegetation Analysis (6-5-4)", 6, 5, 4),
            ["landsat8_land_water"] = P("Landsat 8/9 Land/Water (5-6-4)", 5, 6, 4),
            ["landsat8_natural_penetration"] = P("Landsat 8/9 Natural with Atmospheric Penetration (7-6-5)", 7, 6, 5),
            ["landsat5_true_color"] = P("Landsat 4-5 TM / 7 ETM+ True Color (3-2-1)", 3, 2, 1),
            ["landsat5_false_color"] = P("Landsat 4-5 TM / 7 ETM+ False Color Infrared (4-3-2)", 4, 3, 2),
            ["sentinel2_true_color"] = S2("Sentinel-2 True Color (B4-B3-B2)", "B4", "B3", "B2"),
            ["sentinel2_false_color"] = S2("Sentinel-2 False Color Infrared (B8-B4-B3)", "B8", "B4", "B3"),
            ["sentinel2_swir"] = S2("Sentinel-2 Short-wave Infrared (B12-B8-B4)", "B12", "B8", "B4"),
            ["sentinel2_agriculture"] = S2("Sentinel-2 Agriculture (B11-B8-B2)", "B11", "B8", "B2"),
            ["sentinel2_urban"] = S2("Sentinel-2 Urban (B12-B11-B4)", "B12", "B11", "B4"),
            ["planetscope_true_color"] = P("PlanetScope/SPOT 4-band (B,G,R,NIR) True Color (3-2-1)", 3, 2, 1),
            ["planetscope_false_color"] = P("PlanetScope/SPOT 4-band (B,G,R,NIR) False Color (4-3-2)", 4, 3, 2),
            ["superdove_true_color"] = P("PlanetScope SuperDove 8-band True Color (6-4-2)", 6, 4, 2),
            ["superdove_false_color"] = P("PlanetScope SuperDove 8-band False Color (8-6-4)", 8, 6, 4),
            ["naip_true_color"] = P("NAIP 4-band (R,G,B,NIR) True Color (1-2-3)", 1, 2, 3),
            ["naip_color_infrared"] = P("NAIP 4-band Color Infrared (4-1-2)", 4, 1, 2),
            ["drone_micasense_true_color"] = P("Drone multispectral (B,G,R,RedEdge,NIR) True Color (3-2-1)", 3, 2, 1),
            ["drone_micasense_false_color"] = P("Drone multispectral (B,G,R,RedEdge,NIR) Color Infrared (5-3-2)", 5, 3, 2),
        };

        private static Layer GetRasterLayer(Map map, string name)
        {
            var l = Pro.GetLayer(map, name);
            var tn = l.GetType().Name;
            if (!(tn.Contains("Raster") || tn.Contains("ImageService") || tn.Contains("Mosaic")))
                throw new ToolException($"Layer '{name}' bukan layer raster (tipe: {tn}).");
            return l;
        }

        /// <summary>Memanggil API Pro (bisa sinkron/async) dari MCT lalu menunggu hasilnya.</summary>
        private static async Task<object> Mct(Func<object> f)
        {
            var r = await QueuedTask.Run<object>(f);
            return await Rf.AwaitResult(r);
        }

        private static async Task<object> Apply(Layer layer, string typeName, Action<object> cfgDef, Action<object> cfgCol)
        {
            var t = Rf.FindType("ArcGIS.Desktop.Mapping." + typeName) ?? throw new ToolException($"Tipe {typeName} tidak tersedia di versi ArcGIS Pro ini.");
            var def = await QueuedTask.Run<object>(() => { var d = Rf.CreateDefault(t); cfgDef(d); return d; });
            var col = await Mct(() => Rf.Invoke(layer, null, new[] { "CreateColorizerAsync", "CreateColorizer" }, new[] { def }));
            if (col == null) throw new ToolException("Colorizer gagal dibuat.");
            cfgCol(col);
            await Mct(() => Rf.Invoke(layer, null, new[] { "SetColorizerAsync", "SetColorizer" }, new[] { col }));
            return col;
        }

        private static void CommonColorizerProps(Args a, object col, List<string> ok, List<string> skip)
        {
            if (a.Has("stretch_type")) Rf.TrySet(col, new[] { "StretchType" }, a.Str("stretch_type"), ok, skip, "stretch_type");
            if (a.Has("min_percent")) Rf.TrySet(col, new[] { "MinPercent" }, a.Dbl("min_percent", 0), ok, skip, "min_percent");
            if (a.Has("max_percent")) Rf.TrySet(col, new[] { "MaxPercent" }, a.Dbl("max_percent", 0), ok, skip, "max_percent");
            if (a.Has("std_dev")) Rf.TrySet(col, new[] { "StandardDeviationParam", "StdDevParam" }, a.Dbl("std_dev", 2), ok, skip, "std_dev");
            if (a.Has("gamma")) { Rf.TrySet(col, new[] { "UseGamma" }, true, null, null); Rf.TrySet(col, new[] { "Gamma", "GammaValue" }, a.Dbl("gamma", 1), ok, skip, "gamma"); }
            if (a.Has("brightness")) Rf.TrySet(col, new[] { "Brightness" }, a.Dbl("brightness", 0), ok, skip, "brightness");
            if (a.Has("contrast")) Rf.TrySet(col, new[] { "Contrast" }, a.Dbl("contrast", 0), ok, skip, "contrast");
            if (a.Has("dra")) Rf.TrySet(col, new[] { "DynamicRangeAdjustment", "UseDRA", "DRA" }, a.Bool("dra", false), ok, skip, "dra");
            if (a.Bool("nodata_transparent", false)) Rf.TrySet(col, new[] { "NoDataColor" }, Pro.Color("transparent"), ok, skip, "nodata_transparent");
        }

        private static readonly (string, string, string)[] Common =
        {
            ("stretch_type", "string", "None, MinimumMaximum, StandardDeviation, HistogramEqualize, PercentClip, ESRI ..."),
            ("min_percent", "number", "Percent Clip: lower % (e.g. 2)"), ("max_percent", "number", "Percent Clip: upper % (e.g. 2)"),
            ("std_dev", "number", "Standard Deviation: n (e.g. 2)"), ("gamma", "number", "Gamma (1 = none)"),
            ("brightness", "number", "Brightness"), ("contrast", "number", "Contrast"),
            ("dra", "boolean", "Dynamic Range Adjustment"), ("nodata_transparent", "boolean", "Make NoData/background transparent")
        };

        private static object Result(string layer, string kind, object col, List<string> ok, List<string> skip) => new
        {
            layer, applied = kind, colorizer = col?.GetType().Name, propertiesApplied = ok, propertiesNotSupportedInThisProVersion = skip
        };

        public static void Register(ToolRegistry r)
        {
            var map = ("map", "string", "Map name (default: active map)");
            var layer = ("layer", "string", "Raster layer name");

            r.Add("raster_list_presets", "List built-in RGB band presets (Landsat 5/7/8/9, Sentinel-2, PlanetScope/SPOT, SuperDove, NAIP, drone multispectral).", S(""),
                async a => await Task.FromResult<object>(new { presets = Presets.Select(p => new { name = p.Key, description = p.Value.Desc }).ToList() }));

            r.Add("raster_get_info", "Raster layer info: band count, size, pixel type, spatial reference, cell size, per-band statistics (if computed) and current colorizer.",
                S("layer", map, layer),
                async a =>
                {
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var l = await QueuedTask.Run(() => GetRasterLayer(m, a.ReqStr("layer")));
                    var info = await QueuedTask.Run<Dictionary<string, object>>(() =>
                    {
                        var d = new Dictionary<string, object> { ["layer"] = l.Name, ["type"] = l.GetType().Name };
                        object raster = null;
                        try { raster = Rf.Call(l, "GetRaster"); } catch (Exception ex) { d["rasterError"] = ex.Message; return d; }
                        int bc = Convert.ToInt32(Rf.Call(raster, "GetBandCount"));
                        d["bandCount"] = bc;
                        d["width"] = Pro.Safe(() => Rf.Call(raster, "GetWidth"));
                        d["height"] = Pro.Safe(() => Rf.Call(raster, "GetHeight"));
                        d["pixelType"] = Pro.Safe(() => Rf.Call(raster, "GetPixelType")?.ToString());
                        d["cellSize"] = Pro.Safe(() => Rf.Call(raster, "GetMeanCellSize")?.ToString());
                        var sr = Pro.Safe(() => Rf.Call(raster, "GetSpatialReference"));
                        d["spatialReference"] = new { name = Rf.Get(sr, "Name"), wkid = Rf.Get(sr, "Wkid") };
                        var bands = new List<object>();
                        for (int i = 0; i < bc; i++)
                        {
                            var idx = i;
                            var band = Pro.Safe(() => Rf.Call(raster, "GetBand", idx));
                            var def = Pro.Safe(() => Rf.Call(band, "GetDefinition"));
                            var nm = Pro.Safe(() => Rf.Call(def, "GetName"));
                            var st = Pro.Safe(() => Rf.Call(band, "GetStatistics"));
                            bands.Add(new { band = i + 1, name = nm, statistics = st == null ? null : Rf.Dump(st) });
                        }
                        d["bands"] = bands;
                        return d;
                    });
                    try
                    {
                        var col = await Mct(() => Rf.Invoke(l, null, new[] { "GetColorizerAsync", "GetColorizer" }, new object[0]));
                        info["colorizer"] = new { type = col?.GetType().Name, properties = Rf.Dump(col) };
                    }
                    catch (Exception ex) { info["colorizerError"] = ex.Message; }
                    return info;
                });

            r.Add("raster_set_rgb",
                "Apply an RGB composite to a multiband raster (satellite imagery). Give a preset (see raster_list_presets) or explicit 1-based red/green/blue band numbers. " +
                "Stretch defaults to PercentClip 2%/2%.",
                S("layer", new[] { map, layer, ("preset", "string", "e.g. landsat8_true_color, landsat8_false_color, sentinel2_swir"),
                    ("red", "integer", "Red band number (1-based)"), ("green", "integer", "Green band number (1-based)"), ("blue", "integer", "Blue band number (1-based)") }.Concat(Common).ToArray()),
                async a =>
                {
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var l = await QueuedTask.Run(() => GetRasterLayer(m, a.ReqStr("layer")));
                    int bc = await QueuedTask.Run(() => Convert.ToInt32(Rf.Call(Rf.Call(l, "GetRaster"), "GetBandCount")));
                    int[] bands;
                    var pn = a.Str("preset");
                    if (!string.IsNullOrWhiteSpace(pn))
                    {
                        if (!Presets.TryGetValue(pn, out var preset)) throw new ToolException($"Preset '{pn}' tidak dikenal. Gunakan raster_list_presets.");
                        bands = preset.Resolve(bc);
                    }
                    else
                    {
                        if (!a.Has("red") || !a.Has("green") || !a.Has("blue")) throw new ToolException("Isi 'preset' atau ketiga parameter red, green, dan blue.");
                        bands = new[] { a.Int("red", 1), a.Int("green", 2), a.Int("blue", 3) };
                    }
                    if (bands.Any(b => b < 1 || b > bc)) throw new ToolException($"Nomor band harus 1..{bc} (raster ini punya {bc} band). Dipilih: {string.Join(",", bands)}");

                    var ok = new List<string>(); var skip = new List<string>();
                    var stretch = a.Str("stretch_type", "PercentClip");
                    var col = await Apply(l, "RGBColorizerDefinition",
                        d =>
                        {
                            Rf.TrySet(d, new[] { "RedBandIndex" }, bands[0] - 1);
                            Rf.TrySet(d, new[] { "GreenBandIndex" }, bands[1] - 1);
                            Rf.TrySet(d, new[] { "BlueBandIndex" }, bands[2] - 1);
                            Rf.TrySet(d, new[] { "StretchType" }, stretch);
                        },
                        c =>
                        {
                            Rf.TrySet(c, new[] { "RedBandIndex" }, bands[0] - 1, ok, skip, "red");
                            Rf.TrySet(c, new[] { "GreenBandIndex" }, bands[1] - 1, ok, skip, "green");
                            Rf.TrySet(c, new[] { "BlueBandIndex" }, bands[2] - 1, ok, skip, "blue");
                            Rf.TrySet(c, new[] { "StretchType" }, stretch, ok, skip, "stretch_type");
                            if (stretch.Replace(" ", "").Equals("PercentClip", StringComparison.OrdinalIgnoreCase))
                            {
                                if (!a.Has("min_percent")) Rf.TrySet(c, new[] { "MinPercent" }, 2.0, ok, skip, "min_percent(default 2)");
                                if (!a.Has("max_percent")) Rf.TrySet(c, new[] { "MaxPercent" }, 2.0, ok, skip, "max_percent(default 2)");
                            }
                            CommonColorizerProps(a, c, ok, skip);
                        });
                    return Result(l.Name, $"RGB composite R={bands[0]} G={bands[1]} B={bands[2]}", col, ok, skip);
                });

            r.Add("raster_set_stretch", "Single-band stretched (continuous) symbology with a color ramp, e.g. DEM or NDVI.",
                S("layer", new[] { map, layer, ("band", "integer", "Band number (1-based, default 1)"), ("color_ramp", "string", "Color ramp name (default 'Black to White')"), ("invert", "boolean", "Invert the color ramp") }.Concat(Common).ToArray()),
                async a =>
                {
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var l = await QueuedTask.Run(() => GetRasterLayer(m, a.ReqStr("layer")));
                    var ok = new List<string>(); var skip = new List<string>();
                    var stretch = a.Str("stretch_type", "StandardDeviation");
                    var col = await Apply(l, "StretchColorizerDefinition",
                        d =>
                        {
                            Rf.TrySet(d, new[] { "BandIndex" }, a.Int("band", 1) - 1);
                            Rf.TrySet(d, new[] { "StretchType" }, stretch);
                            Rf.TrySet(d, new[] { "ColorRamp" }, SymbologyTools.GetRamp(a.Str("color_ramp"), "Black to White"));
                        },
                        c =>
                        {
                            Rf.TrySet(c, new[] { "StretchType" }, stretch, ok, skip, "stretch_type");
                            if (a.Has("invert")) Rf.TrySet(c, new[] { "Invert", "InvertColorRamp", "UseInvertedColorRamp" }, a.Bool("invert", false), ok, skip, "invert");
                            CommonColorizerProps(a, c, ok, skip);
                        });
                    return Result(l.Name, "Stretched", col, ok, skip);
                });

            r.Add("raster_set_classify", "Classified (class breaks) symbology for a single-band raster.",
                S("layer", map, layer, ("field", "string", "Field to classify, default 'Value'"), ("method", "string", "NaturalBreaks, EqualInterval, Quantile, StandardDeviation, GeometricalInterval"),
                    ("classes", "integer", "Number of classes (default 5)"), ("color_ramp", "string", "Color ramp name")),
                async a =>
                {
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var l = await QueuedTask.Run(() => GetRasterLayer(m, a.ReqStr("layer")));
                    var ok = new List<string>(); var skip = new List<string>();
                    var col = await Apply(l, "ClassifyColorizerDefinition",
                        d =>
                        {
                            Rf.TrySet(d, new[] { "ClassificationField", "Field" }, a.Str("field", "Value"), ok, skip, "field");
                            Rf.TrySet(d, new[] { "ClassificationMethod" }, a.Str("method", "NaturalBreaks"), ok, skip, "method");
                            Rf.TrySet(d, new[] { "BreakCount", "ClassCount" }, a.Int("classes", 5), ok, skip, "classes");
                            Rf.TrySet(d, new[] { "ColorRamp" }, SymbologyTools.GetRamp(a.Str("color_ramp"), "Yellow to Red"), ok, skip, "color_ramp");
                        }, c => { });
                    return Result(l.Name, "Classify", col, ok, skip);
                });

            r.Add("raster_set_unique_values", "Unique-value symbology for a discrete raster such as land cover.",
                S("layer", map, layer, ("field", "string", "Field, default 'Value'"), ("color_ramp", "string", "Color ramp name (default 'Basic Random')")),
                async a =>
                {
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var l = await QueuedTask.Run(() => GetRasterLayer(m, a.ReqStr("layer")));
                    var ok = new List<string>(); var skip = new List<string>();
                    var col = await Apply(l, "UniqueValueColorizerDefinition",
                        d =>
                        {
                            Rf.TrySet(d, new[] { "Field", "ValueField", "UniqueValueField" }, a.Str("field", "Value"), ok, skip, "field");
                            Rf.TrySet(d, new[] { "ColorRamp" }, SymbologyTools.GetRamp(a.Str("color_ramp"), "Basic Random"), ok, skip, "color_ramp");
                        }, c => { });
                    return Result(l.Name, "UniqueValues", col, ok, skip);
                });

            r.Add("raster_set_colorizer",
                "Advanced: apply any raster colorizer definition by type name (e.g. DiscreteColorizerDefinition, ColormapColorizerDefinition, VectorFieldColorizerDefinition) with a properties object. Property names are the SDK's.",
                S("layer,definition_type", map, layer, ("definition_type", "string", "Type in ArcGIS.Desktop.Mapping, e.g. DiscreteColorizerDefinition"),
                    ("properties", "object", "Property name -> value; names containing 'ramp' are resolved as color ramp names")),
                async a =>
                {
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var l = await QueuedTask.Run(() => GetRasterLayer(m, a.ReqStr("layer")));
                    var ok = new List<string>(); var skip = new List<string>();
                    var props = a.Obj("properties");
                    var col = await Apply(l, a.ReqStr("definition_type"),
                        d =>
                        {
                            foreach (var kv in props)
                            {
                                object v = kv.Key.IndexOf("ramp", StringComparison.OrdinalIgnoreCase) >= 0
                                    ? SymbologyTools.GetRamp(ArcGisProMcp.AddIn.Core.Args.Scalar(kv.Value), null)
                                    : (object)ArcGisProMcp.AddIn.Core.Args.Scalar(kv.Value);
                                Rf.TrySet(d, new[] { kv.Key }, v, ok, skip);
                            }
                        }, c => { });
                    return Result(l.Name, a.Str("definition_type"), col, ok, skip);
                });

            r.Add("raster_set_resampling", "Set resampling method of a raster layer: NearestNeighbor, Bilinear, CubicConvolution.",
                S("layer,method", map, layer, ("method", "string", "NearestNeighbor | Bilinear | CubicConvolution")),
                async a =>
                {
                    var m = await QueuedTask.Run(() => Pro.GetMap(a.Str("map")));
                    var l = await QueuedTask.Run(() => GetRasterLayer(m, a.ReqStr("layer")));
                    var mi = l.GetType().GetMethods().FirstOrDefault(x => x.Name == "SetResamplingType" && x.GetParameters().Length == 1)
                             ?? throw new ToolException("SetResamplingType tidak tersedia untuk layer ini.");
                    var val = Rf.ParseEnum(mi.GetParameters()[0].ParameterType, a.ReqStr("method"));
                    await Mct(() => mi.Invoke(l, new[] { val }));
                    return new { layer = l.Name, resampling = val.ToString() };
                });

            r.Add("raster_calculate_statistics", "Calculate raster statistics (needed by percent-clip / standard-deviation stretches). May be slow on very large rasters.",
                S("layer", map, layer),
                async a =>
                {
                    var o = await Gp.RunOrThrowAsync("management.CalculateStatistics", new List<string> { a.ReqStr("layer") }, null, false);
                    return new { success = true, messages = o.Messages.TakeLast(5) };
                });
        }
    }
}
