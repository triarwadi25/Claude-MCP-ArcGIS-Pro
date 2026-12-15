using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Desktop.Core.Geoprocessing;

namespace ArcGisProMcp.AddIn.Core
{
    internal static class Gp
    {
        public sealed class Outcome
        {
            public bool Failed;
            public string ReturnValue;
            public List<string> Messages = new List<string>();
        }

        public static async Task<Outcome> RunAsync(string tool, IList<string> args, IDictionary<string, string> env = null, bool addToMap = true, bool overwrite = true)
        {
            var envs = new List<KeyValuePair<string, string>>();
            if (env != null) foreach (var kv in env) envs.Add(kv);
            if (overwrite && !envs.Any(k => string.Equals(k.Key, "overwriteOutput", StringComparison.OrdinalIgnoreCase)))
                envs.Add(new KeyValuePair<string, string>("overwriteOutput", "true"));

            var values = Geoprocessing.MakeValueArray(args.Cast<object>().ToArray());
            var flags = addToMap ? GPExecuteToolFlags.Default : GPExecuteToolFlags.None;
            var result = await Geoprocessing.ExecuteToolAsync(tool, values, envs, null, null, flags);

            var o = new Outcome { Failed = result.IsFailed, ReturnValue = result.ReturnValue };
            if (result.Messages != null)
                foreach (var m in result.Messages) o.Messages.Add(m.Text);
            return o;
        }

        public static async Task<Outcome> RunOrThrowAsync(string tool, IList<string> args, IDictionary<string, string> env = null, bool addToMap = true)
        {
            var o = await RunAsync(tool, args, env, addToMap);
            if (o.Failed)
                throw new ToolException($"Geoprocessing '{tool}' gagal:\n" + string.Join("\n", o.Messages.Where(m => !string.IsNullOrWhiteSpace(m)).TakeLast(15)));
            return o;
        }
    }
}
