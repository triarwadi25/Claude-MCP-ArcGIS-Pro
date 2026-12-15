using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Editing;
using ArcGIS.Desktop.Editing.Attributes;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class TableTools
    {
        private static (Table table, MapMember member) Resolve(Args a)
        {
            var map = Pro.GetMap(a.Str("map"));
            var m = Pro.GetMember(map, a.ReqStr("layer"));
            var dt = m as IDisplayTable ?? throw new ToolException("Objek ini bukan feature layer/tabel.");
            var t = dt.GetTable() ?? throw new ToolException("Layer tidak memiliki data tabel (sumber data mungkin rusak).");
            return (t, m);
        }

        private static object Cell(object v)
        {
            if (v == null || v is DBNull) return null;
            if (v is DateTime dt) return dt.ToString("o");
            if (v is DateTimeOffset dto) return dto.ToString("o");
            if (v is Geometry) return "<geometry>";
            if (v is byte[]) return "<blob>";
            if (v is Guid g) return g.ToString();
            if (v is double d && (double.IsNaN(d) || double.IsInfinity(d))) return d.ToString();
            if (v is IConvertible) return v;
            return v.ToString();
        }

        private static object FromJson(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Null: return null;
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number: return e.TryGetInt64(out var l) ? (object)l : e.GetDouble();
                default: return e.GetString();
            }
        }

        public static void Register(ToolRegistry r)
        {
            var map = ("map", "string", "Map name (default: active map)");
            var layer = ("layer", "string", "Layer or standalone table name");

            r.Add("table_get_fields", "List fields (name, alias, type, length) of a layer/table.", S("layer", map, layer),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var (t, _) = Resolve(a);
                    return t.GetDefinition().GetFields().Select(f => new { f.Name, alias = f.AliasName, type = f.FieldType.ToString(), f.Length }).ToList();
                }));

            r.Add("table_count", "Count rows (optionally matching a SQL where clause).", S("layer", map, layer, ("where", "string", "SQL where clause")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var (t, _) = Resolve(a);
                    var n = a.Has("where") ? t.GetCount(new QueryFilter { WhereClause = a.Str("where") }) : t.GetCount();
                    return new { count = n };
                }));

            r.Add("table_read_rows", "Read attribute rows. Geometry columns are omitted. Max 1000 rows per call.",
                S("layer", map, layer, ("where", "string", "SQL where clause"), ("fields", "array", "Fields to return (default all)"),
                    ("max_rows", "integer", "Default 50, max 1000"), ("order_by", "string", "e.g. 'POP DESC'")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var (t, _) = Resolve(a);
                    var max = Math.Min(Math.Max(a.Int("max_rows", 50), 1), 1000);
                    var qf = new QueryFilter { WhereClause = a.Str("where", "") };
                    var fl = a.StrList("fields");
                    if (fl.Count > 0) qf.SubFields = string.Join(",", fl);
                    if (a.Has("order_by")) qf.PostfixClause = "ORDER BY " + a.Str("order_by");
                    var rows = new List<Dictionary<string, object>>();
                    using (var cur = t.Search(qf, false))
                    {
                        while (cur.MoveNext() && rows.Count < max)
                        {
                            using (var row = cur.Current)
                            {
                                var fields = row.GetFields();
                                var rec = new Dictionary<string, object>();
                                for (int i = 0; i < fields.Count; i++)
                                {
                                    if (fields[i].FieldType == FieldType.Geometry) continue;
                                    rec[fields[i].Name] = Cell(row[i]);
                                }
                                rows.Add(rec);
                            }
                        }
                    }
                    return new { returned = rows.Count, rows };
                }));

            r.Add("table_unique_values", "Distinct values of a field (max 500).", S("layer,field", map, layer, ("field", "string", "Field name"), ("where", "string", "SQL where clause")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var (t, _) = Resolve(a);
                    var f = a.ReqStr("field");
                    var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                    using (var cur = t.Search(new QueryFilter { WhereClause = a.Str("where", ""), SubFields = f }, false))
                        while (cur.MoveNext() && set.Count < 500)
                            using (var row = cur.Current) set.Add(Convert.ToString(Cell(row[f])) ?? "<null>");
                    return new { field = f, count = set.Count, values = set.ToList() };
                }));

            r.Add("table_statistics", "Count, min, max, mean, sum of a numeric field.", S("layer,field", map, layer, ("field", "string", "Numeric field"), ("where", "string", "SQL where clause")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var (t, _) = Resolve(a);
                    var f = a.ReqStr("field");
                    long n = 0, nulls = 0; double min = double.MaxValue, max = double.MinValue, sum = 0;
                    using (var cur = t.Search(new QueryFilter { WhereClause = a.Str("where", ""), SubFields = f }, false))
                        while (cur.MoveNext())
                            using (var row = cur.Current)
                            {
                                var v = row[f];
                                if (v == null || v is DBNull) { nulls++; continue; }
                                double d = Convert.ToDouble(v);
                                n++; sum += d; if (d < min) min = d; if (d > max) max = d;
                            }
                    return new { field = f, count = n, nulls, min = n > 0 ? min : (double?)null, max = n > 0 ? max : (double?)null, sum, mean = n > 0 ? sum / n : (double?)null };
                }));

            r.Add("table_update_rows", "Update field values on rows matching a where clause (uses an edit operation, undoable in Pro).",
                S("layer,where,values", map, layer, ("where", "string", "SQL where clause (required to avoid accidental mass edits; use '1=1' for all)"),
                    ("values", "object", "Field -> new value, e.g. {\"STATUS\":\"Active\",\"AREA\":12.5}")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    var (t, member) = Resolve(a);
                    var values = a.Obj("values");
                    if (values.Count == 0) throw new ToolException("'values' kosong.");
                    var oids = new List<long>();
                    using (var cur = t.Search(new QueryFilter { WhereClause = a.ReqStr("where"), SubFields = t.GetDefinition().GetObjectIDField() }, false))
                        while (cur.MoveNext()) using (var row = cur.Current) oids.Add(row.GetObjectID());
                    if (oids.Count == 0) return new { updated = 0 };
                    var insp = new Inspector();
                    insp.Load(member, oids);
                    foreach (var kv in values) insp[kv.Key] = FromJson(kv.Value);
                    var op = new EditOperation { Name = "Claude MCP: update rows" };
                    op.Modify(insp);
                    if (!op.Execute()) throw new ToolException("Edit gagal: " + op.ErrorMessage);
                    return new { updated = oids.Count };
                }));

            r.Add("table_add_field", "Add a field (geoprocessing Add Field).",
                S("layer,name,type", map, layer, ("name", "string", "Field name"), ("type", "string", "TEXT, SHORT, LONG, BIGINTEGER, FLOAT, DOUBLE, DATE, GUID"),
                    ("length", "integer", "Text length"), ("alias", "string", "Alias")),
                async a =>
                {
                    var args = new List<string> { a.ReqStr("layer"), a.ReqStr("name"), a.ReqStr("type"), "", "", a.Str("length", ""), a.Str("alias", "") };
                    await Gp.RunOrThrowAsync("management.AddField", args, null, false);
                    return new { added = a.Str("name") };
                });

            r.Add("table_calculate_field", "Calculate a field with an expression (applies to selected rows only if the layer has a selection).",
                S("layer,field,expression", map, layer, ("field", "string", "Target field"), ("expression", "string", "e.g. !POP!/!AREA! (PYTHON3), $feature.POP (ARCADE)"),
                    ("language", "string", "PYTHON3 (default), ARCADE, SQL"), ("code_block", "string", "Python code block / Arcade functions")),
                async a =>
                {
                    var args = new List<string> { a.ReqStr("layer"), a.ReqStr("field"), a.ReqStr("expression"), a.Str("language", "PYTHON3"), a.Str("code_block", "") };
                    var o = await Gp.RunOrThrowAsync("management.CalculateField", args, null, false);
                    return new { calculated = a.Str("field"), messages = o.Messages.TakeLast(4) };
                });

            r.Add("table_delete_field", "Delete one or more fields.", S("layer,fields", map, layer, ("fields", "array", "Field names to delete")),
                async a =>
                {
                    await Gp.RunOrThrowAsync("management.DeleteField", new List<string> { a.ReqStr("layer"), string.Join(";", a.StrList("fields")) }, null, false);
                    return new { deleted = a.StrList("fields") };
                });

            r.Add("table_alter_field", "Rename a field and/or change its alias.", S("layer,field", map, layer, ("field", "string", "Existing field"), ("new_name", "string", "New field name"), ("new_alias", "string", "New alias")),
                async a =>
                {
                    await Gp.RunOrThrowAsync("management.AlterField", new List<string> { a.ReqStr("layer"), a.ReqStr("field"), a.Str("new_name", ""), a.Str("new_alias", "") }, null, false);
                    return new { altered = a.Str("field") };
                });
        }
    }
}
