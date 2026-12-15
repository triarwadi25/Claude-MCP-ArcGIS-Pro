using System;
using System.Windows.Media.Imaging;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Dialogs;
using ArcGisProMcp.AddIn.Core;
using ArcGisProMcp.AddIn.UI;

namespace ArcGisProMcp.AddIn
{
    internal class McpModule : Module
    {
        private static McpModule _this;
        public static McpModule Current => _this ??= (McpModule)FrameworkApplication.FindModule("ArcGisProMcp_Module");

        private static BitmapImage Img(string name) =>
            new BitmapImage(new Uri("pack://application:,,,/ArcGisProMcp.AddIn;component/Images/" + name, UriKind.Absolute));

        protected override bool Initialize()
        {
            McpServer.Changed += () => FrameworkApplication.Current.Dispatcher.BeginInvoke((Action)RefreshUi);
            try
            {
                if (Settings.Data.AutoStart)
                {
                    McpServer.Start();
                }
            }
            catch (Exception ex) { Log.Write("AutoStart gagal: " + ex); }
            RefreshUi();
            return true;
        }

        protected override bool CanUnload()
        {
            try { McpServer.Stop(); } catch { }
            return true;
        }

        internal static void RefreshUi()
        {
            try
            {
                bool running = McpServer.IsRunning;
                int n = McpServer.ClientCount;
                if (running) FrameworkApplication.State.Activate("mcp_running_state");
                else FrameworkApplication.State.Deactivate("mcp_running_state");

                string caption, icon;
                if (!running) { caption = "Berhenti"; icon = "StatusOff"; }
                else if (n == 0) { caption = "Menunggu Claude"; icon = "StatusWait"; }
                else { caption = "Terkoneksi"; icon = "StatusOn"; }

                if (FrameworkApplication.GetPlugInWrapper("ArcGisProMcp_StatusButton") is IPlugInWrapper w)
                {
                    w.Caption = caption;
                    w.SmallImage = Img(icon + "16.png");
                    w.LargeImage = Img(icon + "32.png");
                }
            }
            catch (Exception ex) { Log.Write("RefreshUi: " + ex.Message); }
        }
    }

    internal class StartButton : Button
    {
        protected override void OnClick()
        {
            try
            {
                McpServer.Start();
            }
            catch (Exception ex)
            {
                Log.Write("Start gagal: " + ex);
                MessageBox.Show("Gagal menjalankan MCP server:\n" + ex.Message, "Claude MCP");
            }
        }
    }

    internal class StopButton : Button
    {
        protected override void OnClick()
        {
            try { McpServer.Stop(); }
            catch (Exception ex) { MessageBox.Show("Gagal menghentikan server:\n" + ex.Message, "Claude MCP"); }
        }
    }

    internal class StatusButton : Button
    {
        protected override void OnClick()
        {
            string s;
            if (!McpServer.IsRunning) s = "Server BERHENTI.\nKlik 'Start' untuk menjalankan.";
            else if (McpServer.ClientCount == 0) s = "Server berjalan, MENUNGGU Claude Desktop.\nPastikan JSON konfigurasi sudah dipasang lalu restart Claude Desktop.";
            else s = $"TERKONEKSI.\nKlien Claude aktif: {McpServer.ClientCount}\nTools tersedia: {McpServer.VisibleToolCount}";
            MessageBox.Show(s, "Claude MCP - Status");
        }
    }

    internal class ConfigButton : Button
    {
        protected override void OnClick()
        {
            try
            {
                ConfigWindow.ShowSingle();
            }
            catch (Exception ex) { MessageBox.Show("Gagal membuka jendela konfigurasi:\n" + ex.Message, "Claude MCP"); }
        }
    }
}
