using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace ArcGisProMcp.AddIn.Core
{
    /// <summary>Menjalankan skrip Python (arcpy) memakai propy.bat bawaan ArcGIS Pro di proses terpisah.</summary>
    internal static class Py
    {
        public static string ProBin => Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
        public static string Propy => Path.Combine(ProBin, "Python", "Scripts", "propy.bat");

        public static async Task<(int code, string stdout, string stderr, bool timedOut)> RunAsync(string code, int timeoutSec, IDictionary<string, string> env = null)
        {
            if (!File.Exists(Propy)) throw new ToolException("propy.bat tidak ditemukan di: " + Propy);
            var script = Path.Combine(Path.GetTempPath(), "ArcGisProMcp", Guid.NewGuid().ToString("N") + ".py");
            Directory.CreateDirectory(Path.GetDirectoryName(script));
            File.WriteAllText(script, "import sys\ntry:\n    sys.stdout.reconfigure(encoding='utf-8'); sys.stderr.reconfigure(encoding='utf-8')\nexcept Exception:\n    pass\n" + code, new UTF8Encoding(false));

            var psi = new ProcessStartInfo("cmd.exe", "/c \"\"" + Propy + "\" \"" + script + "\"\"")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            try { var p = ArcGIS.Desktop.Core.Project.Current?.Path; if (p != null) psi.Environment["MCP_PROJECT_PATH"] = p; } catch { }
            if (env != null) foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;

            using var proc = new Process { StartInfo = psi };
            var so = new StringBuilder(); var se = new StringBuilder();
            proc.OutputDataReceived += (s, e) => { if (e.Data != null) so.AppendLine(e.Data); };
            proc.ErrorDataReceived += (s, e) => { if (e.Data != null) se.AppendLine(e.Data); };
            proc.Start();
            proc.BeginOutputReadLine(); proc.BeginErrorReadLine();

            var exited = await Task.Run(() => proc.WaitForExit(timeoutSec * 1000));
            if (!exited) { try { proc.Kill(true); } catch { } }
            else proc.WaitForExit();
            try { File.Delete(script); } catch { }
            return (exited ? proc.ExitCode : -1, Trunc(so.ToString()), Trunc(se.ToString()), !exited);
        }

        private static string Trunc(string s) => s.Length > 30000 ? s.Substring(0, 30000) + "\n...[dipotong]" : s;
    }
}
