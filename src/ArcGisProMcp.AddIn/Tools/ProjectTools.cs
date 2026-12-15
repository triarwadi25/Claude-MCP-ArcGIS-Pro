using System;
using System.Linq;
using System.Threading.Tasks;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;
using ArcGisProMcp.AddIn.Core;
using static ArcGisProMcp.AddIn.Core.ToolRegistry;

namespace ArcGisProMcp.AddIn.Tools
{
    internal static class ProjectTools
    {
        public static void Register(ToolRegistry r)
        {
            r.Add("pro_info", "ArcGIS Pro version, whether a project is open, active map and active pane.", S(""),
                async a => await QueuedTask.Run<object>(() => new
                {
                    version = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(FrameworkApplication).Assembly.Location).ProductVersion,
                    projectOpen = Project.Current != null,
                    projectPath = Project.Current?.Path,
                    activeMap = MapView.Active?.Map?.Name,
                    activeLayout = LayoutView.Active?.Layout?.Name,
                    mcpServer = McpServerInfo.Version
                }));

            r.Add("project_info", "Details of the open project: name, path, maps, layouts, default geodatabase, home folder, unsaved changes.", S(""),
                async a => await QueuedTask.Run<object>(() =>
                {
                    Pro.RequireProject();
                    var p = Project.Current;
                    return new
                    {
                        name = p.Name, path = p.Path, isDirty = p.IsDirty,
                        defaultGeodatabase = p.DefaultGeodatabasePath, homeFolder = p.HomeFolderPath,
                        maps = p.GetItems<MapProjectItem>().Select(i => i.Name).ToList(),
                        layouts = p.GetItems<LayoutProjectItem>().Select(i => i.Name).ToList()
                    };
                }));

            r.Add("project_open", "Open an existing .aprx project.", S("path", ("path", "string", "Full path to the .aprx file")),
                async a =>
                {
                    var path = a.ReqStr("path");
                    await Pro.OnUi(async () => { await Project.OpenAsync(path); return 0; });
                    return new { opened = path };
                });

            r.Add("project_create", "Create a new project in a folder.", S("name,folder",
                ("name", "string", "Project name (without extension)"), ("folder", "string", "Folder to create the project in"),
                ("template", "string", "Map (default), Scene, Catalog")),
                async a =>
                {
                    var s = new CreateProjectSettings { Name = a.ReqStr("name"), LocationPath = a.ReqStr("folder") };
                    Rf.TrySet(s, new[] { "TemplateType" }, a.Str("template", "Map"));
                    await Pro.OnUi(async () => { await Project.CreateAsync(s); return 0; });
                    return new { created = System.IO.Path.Combine(s.LocationPath, s.Name) };
                });

            r.Add("project_save", "Save the current project.", S(""),
                async a => { Pro.RequireProject(); var ok = await Project.Current.SaveAsync(); return new { saved = ok }; });

            r.Add("project_save_as", "Save the current project under a new path.", S("path", ("path", "string", "New .aprx path")),
                async a => { Pro.RequireProject(); var ok = await Project.Current.SaveAsAsync(a.ReqStr("path")); return new { saved = ok }; });

            r.Add("project_add_database", "Add a geodatabase/folder/toolbox to the project so it appears in the Catalog.", S("path", ("path", "string", "Path to .gdb, .geodatabase, folder, .tbx ...")),
                async a => await QueuedTask.Run<object>(() =>
                {
                    Pro.RequireProject();
                    var item = ItemFactory.Instance.Create(a.ReqStr("path"));
                    if (item is IProjectItem pi) { Project.Current.AddItem(pi); return new { added = a.Str("path") }; }
                    throw new ToolException("Path tidak dapat ditambahkan ke project.");
                }));
        }
    }

    internal static class McpServerInfo { public const string Version = ArcGisProMcp.AddIn.Core.McpServer.Version; }
}
