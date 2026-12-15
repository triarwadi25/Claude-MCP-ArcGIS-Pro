using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class GeoprocessingTools
    {
        public static void Register(ToolRegistry r)
        {
            r.Add("gp_run",
                "Run ANY ArcGIS Pro geoprocessing tool (analysis, management, conversion, spatial analyst, 3D, network ...). 'tool' is e.g. 'analysis.Buffer' or 'Buffer_analysis'. " +
                "'arguments' is the ORDERED parameter list exactly as in the tool's syntax (see gp_tool_help); use \"\" to skip an optional parameter. " +
                "Layer names refer to the active map. Output is added to the active map by default.",
                S("tool,arguments", ("tool", "string", "Tool name, e.g. analysis.Buffer"), ("arguments", "array", "Ordered parameter values (strings/numbers); lists are joined with ';'"),
                    ("environments", "object", "Environment settings, e.g. {\"workspace\":\"C:/x.gdb\",\"outputCoordinateSystem\":\"32748\"}"),
                    ("add_to_map", "boolean", "Add outputs to the active map (default true)"), ("overwrite", "boolean", "Overwrite existing outputs (default true)")),
                async a =>
                {
                    var tool = a.ReqStr("tool");
                    var args = a.StrList("arguments");
                    var env = a.Obj("environments").ToDictionary(k => k.Key, k => Args.Scalar(k.Value));
                    var o = await Gp.RunAsync(tool, args, env, a.Bool("add_to_map", true), a.Bool("overwrite", true));
                    var msgs = o.Messages.Where(m => !string.IsNullOrWhiteSpace(m)).ToList();
                    if (o.Failed) throw new ToolException($"'{tool}' gagal:\n" + string.Join("\n", msgs.TakeLast(20)));
                    return new { success = true, tool, returnValue = o.ReturnValue, messages = msgs.TakeLast(20) };
                });

            r.Add("gp_search_tools", "Search geoprocessing tool names (runs arcpy in a separate process; takes a few seconds).",
                S("query", ("query", "string", "Words, e.g. 'buffer' or 'raster calculator'")),
                async a =>
                {
                    const string code =
                        "import arcpy, os, json\n" +
                        "q = os.environ.get('MCP_ARG','').lower().split()\n" +
                        "names = arcpy.ListTools()\n" +
                        "res = [n for n in names if all(w in n.lower() for w in q)]\n" +
                        "print(json.dumps({'count': len(res), 'tools': res[:150]}))\n";
                    var (c, so, se, to) = await Py.RunAsync(code, 120, new Dictionary<string, string> { ["MCP_ARG"] = a.ReqStr("query") });
                    if (to) throw new ToolException("Pencarian melewati batas waktu.");
                    if (c != 0) throw new ToolException("arcpy gagal:\n" + se);
                    return so.Trim();
                });

            r.Add("gp_tool_help", "Syntax and ordered parameter list of a geoprocessing tool (arcpy.Usage). Call before gp_run.",
                S("tool", ("tool", "string", "Tool name, e.g. Buffer_analysis")),
                async a =>
                {
                    const string code =
                        "import arcpy, os\n" +
                        "t = os.environ['MCP_ARG']\n" +
                        "print(arcpy.Usage(t))\n";
                    var (c, so, se, to) = await Py.RunAsync(code, 120, new Dictionary<string, string> { ["MCP_ARG"] = a.ReqStr("tool") });
                    if (to) throw new ToolException("Permintaan melewati batas waktu.");
                    if (c != 0) throw new ToolException("arcpy gagal:\n" + se);
                    return so.Trim();
                });

            r.Add("arcpy_run",
                "Run arbitrary Python (arcpy) in a separate ArcGIS Pro Python process. Disabled unless the user enables it in the add-in. It cannot control the open project live " +
                "(use native tools for that); env var MCP_PROJECT_PATH holds the .aprx path.",
                S("code", ("code", "string", "Python code; print() output is returned"), ("timeout_seconds", "integer", "Default 300")),
                async a =>
                {
                    var (c, so, se, to) = await Py.RunAsync(a.ReqStr("code"), Math.Max(5, a.Int("timeout_seconds", 300)));
                    return new { exitCode = c, timedOut = to, stdout = so, stderr = se };
                },
                () => Settings.Data.AllowArcpy);
        }
    }
}
