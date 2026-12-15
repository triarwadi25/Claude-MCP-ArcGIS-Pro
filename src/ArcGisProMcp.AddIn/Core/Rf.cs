using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace ArcGisProMcp.AddIn.Core
{
    /// <summary>
    /// Pembantu refleksi untuk API Pro SDK yang tanda tangannya berbeda antar-versi 3.0 sampai 3.4
    /// (factory elemen layout, colorizer raster, dsb). Jika anggota tidak ada, hasilnya galat yang jelas, bukan crash.
    /// </summary>
    internal static class Rf
    {
        private const BindingFlags Inst = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;

        public static Type FindType(params string[] fullNames)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var an = asm.GetName().Name;
                if (an == null || !an.StartsWith("ArcGIS.", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var f in fullNames)
                {
                    try { var t = asm.GetType(f, false); if (t != null) return t; } catch { }
                }
            }
            return null;
        }

        public static object Get(object o, params string[] names)
        {
            if (o == null) return null;
            foreach (var n in names)
            {
                var p = o.GetType().GetProperty(n, Inst);
                if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
                {
                    try { return p.GetValue(o); } catch { }
                }
            }
            return null;
        }

        private static string Norm(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        private static readonly Dictionary<string, string> Alias = new Dictionary<string, string>
        {
            ["stddev"] = "standarddeviation", ["stdev"] = "standarddeviation", ["sd"] = "standarddeviation", ["std"] = "standarddeviation",
            ["minmax"] = "minimummaximum", ["minimummax"] = "minimummaximum",
            ["histogram"] = "histogramequalize", ["equalize"] = "histogramequalize", ["histogramequalization"] = "histogramequalize",
            ["clip"] = "percentclip", ["nearest"] = "nearestneighbor", ["cubic"] = "cubicconvolution", ["esri"] = "esri"
        };

        public static object ParseEnum(Type t, string s)
        {
            var n = Norm(s);
            if (Alias.TryGetValue(n, out var al)) n = al;
            var names = Enum.GetNames(t);
            foreach (var name in names) if (Norm(name) == n) return Enum.Parse(t, name);
            if (n.Length > 2) foreach (var name in names) if (Norm(name).Contains(n)) return Enum.Parse(t, name);
            throw new ToolException($"Nilai '{s}' tidak valid untuk {t.Name}. Pilihan: {string.Join(", ", names)}");
        }

        public static T ParseEnum<T>(string s, T def) where T : struct
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            return (T)ParseEnum(typeof(T), s);
        }

        private static object ConvertTo(object value, Type t)
        {
            var u = Nullable.GetUnderlyingType(t) ?? t;
            if (u.IsInstanceOfType(value)) return value;
            if (u.IsEnum)
            {
                if (value is string es) return ParseEnum(u, es);
                return Enum.ToObject(u, value);
            }
            if (u == typeof(string)) return Convert.ToString(value, CultureInfo.InvariantCulture);
            if (u == typeof(bool)) return value is string bs ? (bs == "true" || bs == "1") : Convert.ToBoolean(value, CultureInfo.InvariantCulture);
            return Convert.ChangeType(value, u, CultureInfo.InvariantCulture);
        }

        /// <summary>Mengisi properti jika ada. Mengembalikan true bila berhasil; mencatat ke applied/skipped.</summary>
        public static bool TrySet(object o, string[] names, object value, ICollection<string> applied = null, ICollection<string> skipped = null, string label = null)
        {
            if (o == null || value == null) return false;
            PropertyInfo p = null;
            foreach (var n in names)
            {
                var c = o.GetType().GetProperty(n, Inst);
                if (c != null && c.CanWrite && c.GetIndexParameters().Length == 0) { p = c; break; }
            }
            if (p == null) { skipped?.Add(label ?? names[0]); return false; }
            try
            {
                object v;
                if (p.PropertyType.IsArray && !(value is Array))
                {
                    var et = p.PropertyType.GetElementType();
                    int len = 3;
                    if (p.CanRead && p.GetValue(o) is Array cur && cur.Length > 0) len = cur.Length;
                    var arr = Array.CreateInstance(et, len);
                    for (int i = 0; i < len; i++) arr.SetValue(ConvertTo(value, et), i);
                    v = arr;
                }
                else v = ConvertTo(value, p.PropertyType);
                p.SetValue(o, v);
                applied?.Add(label ?? p.Name);
                return true;
            }
            catch { skipped?.Add(label ?? p.Name); return false; }
        }

        private static bool TryBind(ParameterInfo[] ps, object[] cands, IDictionary<string, object> strs, out object[] bound, out int score)
        {
            bound = new object[ps.Length];
            score = 0;
            var used = new bool[cands.Length];
            var usedStr = new HashSet<string>();
            for (int i = 0; i < ps.Length; i++)
            {
                var p = ps[i];
                bool got = false;
                if (p.ParameterType == typeof(string) && strs != null)
                {
                    foreach (var kv in strs)
                    {
                        if (kv.Value == null || usedStr.Contains(kv.Key)) continue;
                        if (p.Name != null && p.Name.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                        { bound[i] = kv.Value; usedStr.Add(kv.Key); got = true; score++; break; }
                    }
                }
                if (!got)
                {
                    for (int j = 0; j < cands.Length; j++)
                    {
                        if (used[j] || cands[j] == null) continue;
                        if (p.ParameterType.IsInstanceOfType(cands[j])) { bound[i] = cands[j]; used[j] = true; got = true; score++; break; }
                    }
                }
                if (!got)
                {
                    if (p.IsOptional || p.HasDefaultValue)
                    {
                        var dv = p.DefaultValue;
                        if (dv == null || dv is DBNull || dv == Type.Missing)
                            dv = p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null;
                        bound[i] = dv;
                    }
                    else return false;
                }
            }
            return true;
        }

        /// <summary>Memanggil metode (instance atau static) dengan pencocokan argumen berdasarkan tipe.</summary>
        public static object Invoke(object target, Type staticType, string[] methods, object[] cands, IDictionary<string, object> strs = null)
        {
            var type = staticType ?? target.GetType();
            var flags = BindingFlags.Public | (target == null ? BindingFlags.Static : BindingFlags.Instance);
            MethodInfo best = null; object[] bestArgs = null; int bestScore = -1;
            foreach (var name in methods)
            {
                foreach (var m in type.GetMethods(flags))
                {
                    if (!string.Equals(m.Name, name, StringComparison.Ordinal) || m.IsGenericMethodDefinition) continue;
                    if (!TryBind(m.GetParameters(), cands, strs, out var bound, out var score)) continue;
                    if (score > bestScore) { best = m; bestArgs = bound; bestScore = score; }
                }
                if (best != null) break;
            }
            if (best == null)
                throw new ToolException($"API tidak tersedia/cocok di versi Pro ini: {type.Name}.{string.Join("/", methods)}");
            try { return best.Invoke(target, bestArgs); }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
                throw;
            }
        }

        public static object Call(object target, string method, params object[] args) =>
            Invoke(target, null, new[] { method }, args);

        public static async Task<object> AwaitResult(object r)
        {
            if (r is Task t)
            {
                await t.ConfigureAwait(false);
                var rp = t.GetType().GetProperty("Result");
                if (rp == null) return null;
                var v = rp.GetValue(t);
                return v != null && v.GetType().Name == "VoidTaskResult" ? null : v;
            }
            return r;
        }

        /// <summary>Memanggil metode pada factory (Instance) di salah satu tipe kandidat.</summary>
        public static object CallFactory(string[] factoryTypeNames, string[] methods, object[] cands, IDictionary<string, object> strs = null)
        {
            var ft = FindType(factoryTypeNames) ?? throw new ToolException("Tipe factory tidak ditemukan: " + string.Join("/", factoryTypeNames));
            var inst = ft.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            return Invoke(inst, ft, methods, cands, strs);
        }

        /// <summary>Membuat instance: konstruktor tanpa parameter, atau konstruktor lain dengan nilai default.</summary>
        public static object CreateDefault(Type t)
        {
            try { return Activator.CreateInstance(t); } catch { }
            foreach (var c in t.GetConstructors().OrderBy(x => x.GetParameters().Length))
            {
                try
                {
                    var args = c.GetParameters().Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
                    return c.Invoke(args);
                }
                catch { }
            }
            throw new ToolException("Tidak dapat membuat instance " + t.Name);
        }

        public static Dictionary<string, object> Dump(object o)
        {
            var d = new Dictionary<string, object>();
            if (o == null) return d;
            foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0 || !p.CanRead) continue;
                var pt = p.PropertyType;
                if (!(pt.IsPrimitive || pt.IsEnum || pt == typeof(string) || pt == typeof(decimal) || Nullable.GetUnderlyingType(pt) != null)) continue;
                try
                {
                    var v = p.GetValue(o);
                    if (v is double dv && (double.IsNaN(dv) || double.IsInfinity(dv))) v = dv.ToString(CultureInfo.InvariantCulture);
                    d[p.Name] = v is Enum ? v.ToString() : v;
                }
                catch { }
            }
            return d;
        }

        public static IEnumerable<object> AsEnumerable(object o) => (o as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();
    }
}
