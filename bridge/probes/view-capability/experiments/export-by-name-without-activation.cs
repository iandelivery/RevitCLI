var uiDoc = app.ActiveUIDocument;
System.Func<string, string> norm = m => System.Text.RegularExpressions.Regex.Replace((m ?? "").Replace("\r", ""), @"\d{5,}", "#");

var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "viewcap-exp-export");
if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
System.IO.Directory.CreateDirectory(dir);

var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
    .Where(v => v.Name.StartsWith("VIEWCAP ") || v.IsTemplate)
    .OrderBy(v => v.ViewType.ToString()).ThenBy(v => v.Name).ToList();
System.Func<string, View> findView = n => views.Where(v => v.Name == n).FirstOrDefault();
var template = views.Where(v => v.IsTemplate).FirstOrDefault();
var cells = new List<Dictionary<string, object>>();

System.Func<string, View, bool, bool, Dictionary<string, object>> export = (label, view, activate, byName) =>
{
    var cell = new Dictionary<string, object> { { "label", label }, { "view", view.Name }, { "view_type", view.ViewType.ToString() }, { "activate", activate }, { "by_name", byName } };
    var path = System.IO.Path.Combine(dir, label + ".png");
    var prevView = uiDoc.ActiveView;
    if (activate && prevView.Id != view.Id)
    {
        try { uiDoc.ActiveView = view; cell["activate_outcome"] = "ok"; }
        catch (Exception ex) { cell["activate_outcome"] = "throws " + ex.GetType().Name + ": " + norm(ex.Message); }
    }
    try
    {
        var o = new ImageExportOptions { FilePath = path, ExportRange = ExportRange.CurrentView, ZoomType = ZoomFitType.FitToPage, PixelSize = 200, ImageResolution = ImageResolution.DPI_72, HLRandWFViewsFileType = ImageFileType.PNG };
        if (byName) o.ViewName = view.Name;
        doc.ExportImage(o);
        cell["export_outcome"] = "ok";
    }
    catch (Exception ex) { cell["export_outcome"] = "throws " + ex.GetType().Name + ": " + norm(ex.Message); }
    int waited = 0;
    while (waited < 8000 && System.IO.Directory.GetFiles(dir).Length == 0) { System.Threading.Thread.Sleep(250); waited += 250; }
    cell["waited_ms"] = waited;
    cell["files"] = System.IO.Directory.GetFiles(dir).Select(f => System.IO.Path.GetFileName(f) + ":" + new System.IO.FileInfo(f).Length).ToArray();
    if (activate && prevView != null && prevView.Id != view.Id) { try { uiDoc.ActiveView = prevView; } catch (Exception) { } }
    foreach (var f in System.IO.Directory.GetFiles(dir)) { try { System.IO.File.Delete(f); } catch (Exception) { } }
    return cell;
};

cells.Add(export("active-floorplan-byname", findView("VIEWCAP FloorPlan"), true, true));
cells.Add(export("inactive-floorplan-byname", findView("VIEWCAP FloorPlan"), false, true));
cells.Add(export("active-floorplan-noname", findView("VIEWCAP FloorPlan"), true, false));
cells.Add(export("inactive-threed-byname", findView("VIEWCAP ThreeD"), false, true));
cells.Add(export("inactive-perspective-byname", findView("VIEWCAP ThreeDPerspective"), false, true));
cells.Add(export("inactive-sheet-byname", findView("VIEWCAP DrawingSheet"), false, true));
cells.Add(export("inactive-detail-byname", findView("VIEWCAP Detail"), false, true));
cells.Add(export("inactive-schedule-byname", findView("VIEWCAP Schedule"), false, true));
cells.Add(export("template-byname", template, false, true));
cells.Add(export("template-activate", template, true, true));

var afterRestore = uiDoc.ActiveView;
var payload = new Dictionary<string, object>
{
    { "cells", cells },
    { "active_view_at_end", afterRestore == null ? null : afterRestore.Name },
    { "files_at_end", System.IO.Directory.GetFiles(dir).Select(f => System.IO.Path.GetFileName(f) + ":" + new System.IO.FileInfo(f).Length).ToArray() }
};
return Newtonsoft.Json.JsonConvert.SerializeObject(payload, Newtonsoft.Json.Formatting.None);
