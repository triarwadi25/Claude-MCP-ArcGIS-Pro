# Claude MCP for ArcGIS Pro

Add-in ArcGIS Pro (3.0 – 3.4, diuji targetnya untuk **3.4.0**) yang menghubungkan **Claude Desktop** ke ArcGIS Pro lewat
Model Context Protocol (MCP) dengan **kontrol langsung (live)** pada project yang sedang terbuka.

```
Claude Desktop ──stdio──► uvx arcgis-pro-mcp ──Named Pipe lokal──► Add-in di dalam ArcGIS Pro
  (MCP client)            (paket Python, tanpa dependensi)          (MCP server + eksekutor tools)
```

* **Add-in** (`.esriAddinX`) berjalan di dalam proses Pro dan mengeksekusi semua perintah (peta, layout, tabel berubah langsung di layar).
* **Bridge** adalah paket Python kecil `arcgis-pro-mcp` yang dijalankan Claude Desktop lewat **`uvx`**. Ia hanya meneruskan pesan
  stdio ⇄ named pipe `\\.\pipe\ArcGisProMcp` (hanya bisa diakses dari komputer lokal & user yang sama, tanpa port jaringan).
* Bridge tetap hidup walau Pro belum di-Start, lalu tersambung otomatis dan memberi tahu Claude agar memuat ulang daftar tools.

## Prasyarat
* ArcGIS Pro 3.0–3.4 (target utama 3.4.0), Windows.
* [`uv`](https://docs.astral.sh/uv/) terpasang (menyediakan perintah `uvx`): `winget install --id=astral-sh.uv -e`
* Claude Desktop.
* Repo GitHub ini harus **publik** agar `uvx --from git+https://github.com/...` bisa mengunduh paketnya
  (untuk repo privat, `git` di komputer Anda harus punya kredensial ke repo tersebut).

## Pasang
1. Push seluruh isi repo ini ke GitHub (branch `main`). GitHub Actions otomatis membangun add-in (±3–5 menit).
2. Buka tab **Releases → Latest build** dan unduh **`ArcGisProMcp.esriAddinX`** (file langsung, bukan zip).
   Versi bernomor: push tag `v1.0.0` → rilis `v1.0.0`. (Dari tab *Actions → Artifacts* file dibungkus zip oleh GitHub.)
3. Tutup ArcGIS Pro, klik dua kali file `.esriAddinX`, pilih **Install**.
4. Buka ArcGIS Pro → tab **Claude MCP** → **Start**.
5. Klik **Konfigurasi JSON**. JSON sudah terisi alamat repo Anda (dari workflow). Pilih **Salin JSON** atau **Tulis otomatis ke config Claude**.
   Contoh isi:
   ```json
   {
     "mcpServers": {
       "arcgis-pro": {
         "command": "uvx",
         "args": ["--from", "git+https://github.com/OWNER/REPO", "arcgis-pro-mcp"]
       }
     }
   }
   ```
   Letakkan di `claude_desktop_config.json` (jendela konfigurasi menampilkan lokasinya), lalu **restart Claude Desktop**.
6. Indikator berubah menjadi **Terkoneksi**.

## Tombol di ribbon (tab "Claude MCP")
| Tombol | Fungsi |
|---|---|
| **Start** | Menjalankan MCP server di dalam Pro |
| **Stop** | Menghentikan server dan memutus koneksi |
| **Berhenti / Menunggu Claude / Terkoneksi** | Indikator status (ikon berubah); klik untuk detail |
| **Konfigurasi JSON** | JSON siap pakai, salin, tulis otomatis, opsi *auto-start* dan *izinkan arcpy_run* |

## Tools (±84 tool + semua tool geoprocessing)
| Kelompok | Tools |
|---|---|
| Project | `pro_info`, `project_info`, `project_open`, `project_create`, `project_save`, `project_save_as`, `project_add_database` |
| Peta | `map_list/create/open/delete/info`, `map_zoom_to_layer`, `map_set_extent`, `map_set_scale`, `map_set_basemap` |
| Layer | `layer_list/info/add/remove/rename/move`, visibilitas, transparansi, skala, definition query, seleksi |
| Simbologi vektor | `symbology_set_simple`, `_unique_values`, `_graduated_colors`, `_graduated_symbols`, `_get`, `_list_color_ramps` |
| **Raster** | `raster_set_rgb` (preset Landsat 5/7/8/9, Sentinel-2, PlanetScope/SPOT, SuperDove, NAIP, drone), `raster_set_stretch`, `_classify`, `_unique_values`, `_set_colorizer`, `_set_resampling`, `_get_info`, `_calculate_statistics`, `raster_list_presets` |
| Label | `label_enable`, `label_set`, `label_get` |
| Tabel atribut | `table_get_fields/read_rows/count/unique_values/statistics/update_rows/add_field/calculate_field/delete_field/alter_field` |
| Layout | `layout_create/open/list/list_elements`, `_add_mapframe`, `_set_mapframe`, `_add_text`, `_update_text`, `_add_legend`, `_add_north_arrow`, `_add_scale_bar`, `_remove_element` |
| Ekspor | `export_layout`, `export_map`, `export_layer` (shp, gdb, csv, xlsx, geojson), `map_screenshot`, `layout_screenshot` (Claude bisa *melihat* hasilnya) |
| Database | `db_create_gdb` (file/mobile), `db_create_feature_class`, `db_create_table`, `db_create_domain`, `db_list_contents`, `db_export`, `db_delete` |
| Geoprocessing | `gp_run` (**semua** tool GP), `gp_search_tools`, `gp_tool_help` |
| Python | `arcpy_run` (nonaktif secara default, aktifkan di jendela Konfigurasi) |

Band raster pada tool bernomor **1-based**. Preset Sentinel-2 mengasumsikan susunan band standar 10/12/13 band.

## Catatan & keterbatasan
* `arcpy_run` berjalan di proses Python terpisah, jadi tidak mengendalikan project yang terbuka secara live (gunakan tool native). Aktifkan hanya bila percaya, karena mengeksekusi kode bebas.
* Aksi yang butuh interaksi manusia (menggambar sketch dengan mouse) tidak tersedia. Tool GP tunduk pada lisensi Pro Anda.
* Beberapa API (elemen layout, colorizer raster) dipanggil secara adaptif karena tanda tangannya bisa berbeda antar-versi 3.x. Jika satu properti tidak didukung, hasil tool menyebutkannya (`propertiesNotSupportedInThisProVersion`).
* Nilai NoData hanya dapat dibuat transparan (`nodata_transparent`); pengaturan nilai background kustom belum ada.
* Log: `%LOCALAPPDATA%\ArcGISProMCP\logs\addin.log`.

## Build lokal
```powershell
dotnet build src/ArcGisProMcp.AddIn/ArcGisProMcp.AddIn.csproj -c Release
python scripts/package_addin.py --dll src/ArcGisProMcp.AddIn/bin/Release/net6.0-windows/ArcGisProMcp.AddIn.dll `
  --daml src/ArcGisProMcp.AddIn/Config.daml --images src/ArcGisProMcp.AddIn/Images --version 1.0.0 --out dist/ArcGisProMcp.esriAddinX
```
Uji bridge tanpa Claude: `uvx --from . arcgis-pro-mcp` lalu ketik `{"jsonrpc":"2.0","id":1,"method":"tools/list"}`.

## Pemecahan masalah
* **Claude tidak melihat tools** → pastikan `uvx --version` jalan di terminal, JSON sudah di config, Claude Desktop sudah di-restart, dan tombol **Start** sudah ditekan.
* **"Pipe sudah dipakai"** → ada instance Pro lain yang menjalankan server; Stop di sana.
* **Add-in tidak muncul** → Pro harus ditutup saat install; cek *Add-In Manager* (Project → Add-In Manager).

## Pernyataan tanpa jaminan (Disclaimer)

Perangkat lunak ini disediakan **"sebagaimana adanya" (as is), tanpa jaminan dalam bentuk apa pun**, baik tersurat maupun tersirat, termasuk namun tidak terbatas pada jaminan kelayakan untuk diperdagangkan, kesesuaian untuk tujuan tertentu, dan tidak adanya pelanggaran hak.

Add-in ini memungkinkan Claude mengubah, memindahkan, dan menghapus data pada project ArcGIS Pro yang sedang terbuka. Penulis dan kontributor **tidak bertanggung jawab** atas kehilangan atau kerusakan data, kesalahan hasil analisis, atau kerugian lain yang timbul dari penggunaan perangkat lunak ini. Pengguna bertanggung jawab penuh atas penggunaannya.

Disarankan untuk:
- menyimpan **cadangan project dan data** sebelum menjalankan operasi besar;
- memeriksa kembali hasil yang dibuat Claude sebelum dipakai untuk keputusan atau produk resmi;
- mengaktifkan tool `arcpy_run` hanya jika Anda memahami risikonya, karena menjalankan kode Python bebas.

ArcGIS dan ArcGIS Pro adalah merek dagang Esri. Proyek ini tidak berafiliasi dengan, tidak disponsori, dan tidak didukung oleh Esri maupun Anthropic. Penggunaan tool geoprocessing tetap mengikuti ketentuan lisensi ArcGIS Pro Anda.

Dibuat oleh **SegaraGIS**.
Instagram: https://www.instagram.com/segaragis.id/ | YouTube: https://www.youtube.com/@segaragis
