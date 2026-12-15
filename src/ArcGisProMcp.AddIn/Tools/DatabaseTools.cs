using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Core.Data;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class DatabaseTools
    {
        public static void Register(ToolRegistry r)
        {
            r.Add("db_create_gdb", "Create a file geodatabase (.gdb) or mobile geodatabase (.geodatabase).",
                S("folder,name", ("folder", "string", "Existing folder"), ("name", "string", "Database name"), ("type", "string", "file (default) or mobile")),
                async a =>
                {
                    var mobile = string.Equals(a.Str("type", "file"), "mobile", StringComparison.OrdinalIgnoreCase);
                    var name = a.ReqStr("name");
                    var ext = mobile ? ".geodatabase" : ".gdb";
                    if (!name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name += ext;
                    Directory.CreateDirectory(a.ReqStr("folder"));
                    await Gp.RunOrThrowAsync(mobile ? "management.CreateMobileGDB" : "management.CreateFileGDB", new List<string> { a.ReqStr("folder"), name }, null, false);
                    return new { created = Path.Combine(a.ReqStr("folder"), name) };
                });

            r.Add("db_create_feature_class", "Create an empty feature class (optionally with fields) in a geodatabase.",
                S("workspace,name,geometry_type", ("workspace", "string", "Path to .gdb/.geodatabase or feature dataset"), ("name", "string", "Feature class name"),
                    ("geometry_type", "string", "POINT, MULTIPOINT, POLYLINE, POLYGON"), ("wkid", "integer", "Spatial reference WKID (e.g. 4326, 32748)"),
                    ("has_z", "boolean", "Z values"), ("has_m", "boolean", "M values"),
                    ("fields", "objects", "[{\"name\":\"NAMA\",\"type\":\"TEXT\",\"length\":100,\"alias\":\"Nama\"}, ...]")),
                async a =>
                {
                    var ws = a.ReqStr("workspace"); var name = a.ReqStr("name");
                    await Gp.RunOrThrowAsync("management.CreateFeatureclass", new List<string> {
                        ws, name, a.ReqStr("geometry_type").ToUpperInvariant(), "", a.Bool("has_m", false) ? "ENABLED" : "DISABLED", a.Bool("has_z", false) ? "ENABLED" : "DISABLED", a.Str("wkid", "") }, null, false);
                    var fc = Path.Combine(ws, name);
                    foreach (var f in a.ObjList("fields"))
                    {
                        string G(string k) => f.TryGetProperty(k, out var v) ? Args.Scalar(v) : "";
                        await Gp.RunOrThrowAsync("management.AddField", new List<string> { fc, G("name"), G("type") == "" ? "TEXT" : G("type"), "", "", G("length"), G("alias") }, null, false);
                    }
                    return new { created = fc };
                });

            r.Add("db_create_table", "Create an empty table in a geodatabase.", S("workspace,name", ("workspace", "string", "Path to .gdb/.geodatabase"), ("name", "string", "Table name"),
                    ("fields", "objects", "[{\"name\":\"ID\",\"type\":\"LONG\"}, ...]")),
                async a =>
                {
                    var ws = a.ReqStr("workspace"); var name = a.ReqStr("name");
                    await Gp.RunOrThrowAsync("management.CreateTable", new List<string> { ws, name }, null, false);
                    var t = Path.Combine(ws, name);
                    foreach (var f in a.ObjList("fields"))
                    {
                        string G(string k) => f.TryGetProperty(k, out var v) ? Args.Scalar(v) : "";
                        await Gp.RunOrThrowAsync("management.AddField", new List<string> { t, G("name"), G("type") == "" ? "TEXT" : G("type"), "", "", G("length"), G("alias") }, null, false);
                    }
                    return new { created = t };
                });

            r.Add("db_create_domain", "Create a coded-value or range domain in a geodatabase.",
                S("workspace,name,field_type,domain_type", ("workspace", "string", "Path to .gdb"), ("name", "string", "Domain name"), ("description", "string", "Description"),
                    ("field_type", "string", "TEXT, SHORT, LONG, FLOAT, DOUBLE, DATE"), ("domain_type", "string", "CODED or RANGE"),
                    ("coded_values", "object", "{\"1\":\"Active\",\"2\":\"Inactive\"} for CODED"), ("min", "number", "RANGE minimum"), ("max", "number", "RANGE maximum")),
                async a =>
                {
                    var ws = a.ReqStr("workspace"); var name = a.ReqStr("name");
                    var coded = string.Equals(a.ReqStr("domain_type"), "CODED", StringComparison.OrdinalIgnoreCase);
                    await Gp.RunOrThrowAsync("management.CreateDomain", new List<string> { ws, name, a.Str("description", name), a.ReqStr("field_type"), coded ? "CODED" : "RANGE" }, null, false);
                    if (coded)
                        foreach (var kv in a.Obj("coded_values"))
                            await Gp.RunOrThrowAsync("management.AddCodedValueToDomain", new List<string> { ws, name, kv.Key, Args.Scalar(kv.Value) }, null, false);
                    else
                        await Gp.RunOrThrowAsync("management.SetValueForRangeDomain", new List<string> { ws, name, a.Str("min", "0"), a.Str("max", "0") }, null, false);
                    return new { domain = name, type = coded ? "CODED" : "RANGE" };
                });

            r.Add("db_list_contents", "List feature classes, tables and feature datasets of a file or mobile geodatabase.", S("path", ("path", "string", "Path to .gdb or .geodatabase/.sqlite")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var path = a.ReqStr("path");
                    var mobile = path.EndsWith(".geodatabase", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase);
                    using (var gdb = mobile ? new Geodatabase(new MobileGeodatabaseConnectionPath(new Uri(path))) : new Geodatabase(new FileGeodatabaseConnectionPath(new Uri(path))))
                    {
                        return new
                        {
                            featureClasses = gdb.GetDefinitions<FeatureClassDefinition>().Select(d => new { name = d.GetName(), shape = d.GetShapeType().ToString() }).ToList(),
                            tables = gdb.GetDefinitions<TableDefinition>().Select(d => d.GetName()).ToList(),
                            featureDatasets = gdb.GetDefinitions<FeatureDatasetDefinition>().Select(d => d.GetName()).ToList()
                        };
                    }
                }));

            r.Add("db_export", "Copy feature classes (and tables) from map layers or paths into a geodatabase.",
                S("workspace", ("feature_classes", "array", "Layer names or paths of feature classes"), ("tables", "array", "Layer names or paths of tables"), ("workspace", "string", "Target .gdb/.geodatabase (created if missing for .gdb)")),
                async a =>
                {
                    var ws = a.ReqStr("workspace");
                    if (!Directory.Exists(ws) && !File.Exists(ws) && ws.EndsWith(".gdb", StringComparison.OrdinalIgnoreCase))
                        await Gp.RunOrThrowAsync("management.CreateFileGDB", new List<string> { Path.GetDirectoryName(ws), Path.GetFileName(ws) }, null, false);
                    var done = new List<string>();
                    if (a.StrList("feature_classes").Count > 0)
                    {
                        await Gp.RunOrThrowAsync("conversion.FeatureClassToGeodatabase", new List<string> { string.Join(";", a.StrList("feature_classes")), ws }, null, false);
                        done.AddRange(a.StrList("feature_classes"));
                    }
                    if (a.StrList("tables").Count > 0)
                    {
                        await Gp.RunOrThrowAsync("conversion.TableToGeodatabase", new List<string> { string.Join(";", a.StrList("tables")), ws }, null, false);
                        done.AddRange(a.StrList("tables"));
                    }
                    return new { workspace = ws, exported = done };
                });

            r.Add("db_delete", "Delete a dataset or geodatabase (irreversible).", S("path", ("path", "string", "Path to delete")),
                async a =>
                {
                    await Gp.RunOrThrowAsync("management.Delete", new List<string> { a.ReqStr("path") }, null, false);
                    return new { deleted = a.Str("path") };
                });
        }
    }
}
