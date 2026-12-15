using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Controls;
using ArcGisProMcp.AddIn.Core;

namespace ArcGisProMcp.AddIn.UI
{
    internal class ConfigWindow : ProWindow
    {
        private static ConfigWindow _instance;
        private readonly TextBox _json;
        private readonly TextBox _source;

        public static void ShowSingle()
        {
            if (_instance != null) { _instance.Activate(); return; }
            _instance = new ConfigWindow();
            _instance.Closed += (s, e) => _instance = null;
            _instance.Show();
        }

        public ConfigWindow()
        {
            Title = "Claude MCP - Konfigurasi JSON";
            Width = 760; Height = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try { Owner = FrameworkApplication.Current.MainWindow; } catch { }

            var root = new StackPanel { Margin = new Thickness(14) };

            root.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Tempel JSON di bawah ke claude_desktop_config.json lalu restart Claude Desktop. " +
                       "Perlu 'uv' terpasang (https://docs.astral.sh/uv/) agar perintah 'uvx' tersedia."
            });

            root.Children.Add(new TextBlock { Text = "Sumber paket uvx (repo GitHub Anda):", Margin = new Thickness(0, 10, 0, 2) });
            _source = new TextBox { Text = Settings.PackageSource };
            _source.TextChanged += (s, e) =>
            {
                Settings.Data.PackageSource = _source.Text;
                Settings.Save();
                _json.Text = Settings.BuildConfigJson();
            };
            root.Children.Add(_source);

            _json = new TextBox
            {
                Text = Settings.BuildConfigJson(), IsReadOnly = true, FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 190, Margin = new Thickness(0, 10, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            root.Children.Add(_json);

            var path = Settings.FindClaudeConfig();
            root.Children.Add(new TextBlock { Text = "Lokasi file konfigurasi Claude Desktop:", Margin = new Thickness(0, 10, 0, 2) });
            root.Children.Add(new TextBox { Text = path, IsReadOnly = true });

            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(Btn("Salin JSON", () =>
            {
                Clipboard.SetText(_json.Text);
                System.Windows.MessageBox.Show("JSON disalin ke clipboard.", "Claude MCP");
            }));
            row.Children.Add(Btn("Tulis otomatis ke config Claude", () =>
            {
                try
                {
                    var p = Settings.MergeIntoClaudeConfig();
                    System.Windows.MessageBox.Show("Entri 'arcgis-pro' ditambahkan ke:\n" + p + "\n(backup .bak dibuat). Restart Claude Desktop.", "Claude MCP");
                }
                catch (Exception ex) { System.Windows.MessageBox.Show("Gagal menulis config:\n" + ex.Message, "Claude MCP"); }
            }));
            row.Children.Add(Btn("Buka folder config", () =>
            {
                var dir = Path.GetDirectoryName(path);
                if (Directory.Exists(dir)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
                else System.Windows.MessageBox.Show("Folder belum ada: " + dir, "Claude MCP");
            }));
            root.Children.Add(row);

            var auto = new CheckBox { Content = "Jalankan server otomatis saat ArcGIS Pro dibuka", IsChecked = Settings.Data.AutoStart, Margin = new Thickness(0, 14, 0, 0) };
            auto.Checked += (s, e) => { Settings.Data.AutoStart = true; Settings.Save(); };
            auto.Unchecked += (s, e) => { Settings.Data.AutoStart = false; Settings.Save(); };
            root.Children.Add(auto);

            var arcpy = new CheckBox { Content = "Izinkan tool arcpy_run (menjalankan kode Python bebas - hanya aktifkan jika Anda percaya)", IsChecked = Settings.Data.AllowArcpy, Margin = new Thickness(0, 8, 0, 0) };
            arcpy.Checked += (s, e) =>
            {
                var ok = System.Windows.MessageBox.Show("arcpy_run membuat Claude dapat mengeksekusi kode Python di komputer Anda. Lanjutkan?",
                    "Claude MCP", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (ok != MessageBoxResult.Yes) { arcpy.IsChecked = false; return; }
                Settings.Data.AllowArcpy = true; Settings.Save(); McpServer.NotifyToolsChanged();
            };
            arcpy.Unchecked += (s, e) => { Settings.Data.AllowArcpy = false; Settings.Save(); McpServer.NotifyToolsChanged(); };
            root.Children.Add(arcpy);

            Content = root;
        }

        private static Button Btn(string text, Action a)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 6) };
            b.Click += (s, e) => a();
            return b;
        }
    }
}
