var op = __OP__;
var exportDir = __EXPORT_DIR__;
var uiDoc = app.ActiveUIDocument;
var dialogs = new List<string>();
System.Action<object, Autodesk.Revit.UI.Events.DialogBoxShowingEventArgs> onDialogLambda = (s, e) =>
{
    dialogs.Add(e.DialogId);
    e.OverrideResult(1);
};
var dialogEvent = typeof(Autodesk.Revit.UI.UIApplication).GetEvent("DialogBoxShowing");
var onDialog = System.Delegate.CreateDelegate(dialogEvent.EventHandlerType, onDialogLambda.Target, onDialogLambda.Method);
dialogEvent.AddEventHandler(app, onDialog);

System.Func<string, string> norm = m => System.Text.RegularExpressions.Regex.Replace((m ?? "").Replace("\r", ""), @"\d{5,}", "#");

var templateName = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
    .Where(v => v.IsTemplate).OrderBy(v => v.Name).Select(v => v.Name).FirstOrDefault();
var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
    .Where(v => v.Name.StartsWith("VIEWCAP ") || (templateName != null && v.Name == templateName))
    .OrderBy(v => v.ViewType.ToString()).ThenBy(v => v.Name).ToList();

var wall = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>()
    .OrderBy(w => w.Name).ThenBy(w => w.Id.IntegerValue).FirstOrDefault();
var room = new FilteredElementCollector(doc).OfClass(typeof(SpatialElement)).Cast<SpatialElement>()
    .Where(r => r is Autodesk.Revit.DB.Architecture.Room && r.Location != null).OrderBy(r => r.Name).ThenBy(r => r.Id.IntegerValue).FirstOrDefault();
var sheet = views.Where(v => v is ViewSheet).Select(v => (ViewSheet)v).FirstOrDefault();
var filledRegionType = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>()
    .OrderBy(t => t.Name).Select(t => t.Id).FirstOrDefault();

System.Func<View, double, double, XYZ> at = (v, r, u) => (v.Origin ?? XYZ.Zero) + v.RightDirection * r + v.UpDirection * u;
System.Func<View, double, double, double, double, Line> seg = (v, r1, u1, r2, u2) => Line.CreateBound(at(v, r1, u1), at(v, r2, u2));

System.Func<View, List<Dictionary<string, object>>> faceRefs = v =>
{
    var list = new List<Dictionary<string, object>>();
    var opts = new Options { ComputeReferences = true, View = v };
    foreach (Element e in new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType())
    {
        GeometryElement ge = null;
        try { ge = e.get_Geometry(opts); } catch (Exception) { }
        if (ge == null) continue;
        foreach (GeometryObject go in ge)
        {
            var solid = go as Solid;
            if (solid == null || solid.Faces.IsEmpty) continue;
            foreach (Face f in solid.Faces)
            {
                if (f.Reference == null) continue;
                var pf = f as PlanarFace;
                if (pf == null) continue;
                var eb = e.get_BoundingBox(null);
                var seed = eb == null ? XYZ.Zero : (eb.Min + eb.Max) * 0.5;
                IntersectionResult ir = null;
                try { ir = f.Project(seed); } catch (Exception) { }
                list.Add(new Dictionary<string, object> { { "ref", f.Reference }, { "point", ir == null ? seed : ir.XYZPoint }, { "normal", pf.FaceNormal }, { "plane", pf.Origin }, { "category", e.Category.Name } });
                if (list.Count >= 6) return list;
            }
        }
    }
    return list;
};

System.Func<View, List<Dictionary<string, object>>, Dictionary<string, object>> pickFace = (v, refs) =>
{
    var vn = v.UpDirection.CrossProduct(v.RightDirection);
    foreach (var r in refs) { if (Math.Abs(((XYZ)r["normal"]).DotProduct(vn)) > 0.9) return r; }
    return refs.Count > 0 ? refs[0] : null;
};

System.Func<System.Func<object>, object> safe = f => { try { return f(); } catch (Exception ex) { return "throws " + ex.GetType().Name; } };

System.Func<View, Dictionary<string, object>> facts = v =>
{
    var v3 = v as View3D;
    return new Dictionary<string, object>
    {
        { "op", op },
        { "view_type", v.ViewType.ToString() },
        { "view_name", v.Name },
        { "is_template", v.IsTemplate },
        { "is_perspective", safe(() => v3 != null && v3.IsPerspective) },
        { "is_locked", safe(() => v3 != null && v3.IsLocked) },
        { "is_sheet", v is ViewSheet },
        { "can_be_printed", safe(() => v.CanBePrinted) },
        { "can_use_temp_visibility", safe(() => v.CanUseTemporaryVisibilityModes()) },
        { "origin", safe(() => v.Origin.ToString()) }
    };
};

System.Func<View, string, System.Action, Dictionary<string, object>> run = (v, notes, call) =>
{
    var cell = facts(v);
    cell["notes"] = notes;
    cell["outcome"] = "ok";
    var before = new FilteredElementCollector(doc).GetElementCount();
    using (var t = new Transaction(doc, "viewcap " + op))
    {
        t.Start();
        try { call(); }
        catch (Exception ex)
        {
            cell["outcome"] = ex is AccessViolationException ? "crash" : "throws";
            cell["exception_type"] = ex.GetType().Name;
            cell["message"] = norm(ex.Message);
        }
        finally
        {
            try { cell["elements_created"] = new FilteredElementCollector(doc).GetElementCount() - before; } catch (Exception) { cell["elements_created"] = null; }
            if (t.HasStarted()) { try { t.RollBack(); } catch (Exception) { } }
        }
    }
    var usable = false;
    try { using (var t2 = new Transaction(doc, "viewcap usable")) { t2.Start(); t2.RollBack(); } usable = doc.IsValidObject && doc.ActiveView != null; } catch (Exception) { }
    cell["doc_usable_after"] = usable;
    return cell;
};

var cells = new List<Dictionary<string, object>>();
object cell_can_add = null;
object cell_result_null = null;
object cell_count = null;
object cell_artifact = null;
System.Func<Dictionary<string, object>, Dictionary<string, object>> attach = cell =>
{
    if (cell_can_add != null) cell["predicate_can_add"] = cell_can_add;
    if (cell_result_null != null) cell["result_null"] = cell_result_null;
    if (cell_count != null) cell["visible_element_count"] = cell_count;
    if (cell_artifact != null) cell["artifact_file"] = System.IO.Path.GetFileName(cell_artifact.ToString());
    cell_can_add = null; cell_result_null = null; cell_count = null; cell_artifact = null;
    return cell;
};
try
{
    foreach (var v in views)
    {
        try
        {
        switch (op)
        {
            case "TextNote.Create":
                cells.Add(attach(run(v, "", () => TextNote.Create(doc, v.Id, at(v, 1, 1), 2.0, "VIEWCAP", new TextNoteOptions(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType))))));
                break;
            case "NewDetailCurve":
                cells.Add(attach(run(v, "", () => doc.Create.NewDetailCurve(v, seg(v, 1, 1, 3, 2)))));
                break;
            case "FilledRegion.Create":
                if (filledRegionType == null) { var c0 = facts(v); c0["outcome"] = "no_type"; cells.Add(c0); break; }
                cells.Add(attach(run(v, "", () =>
                {
                    var loop = new CurveLoop();
                    loop.Append(seg(v, 1, 1, 3, 1)); loop.Append(seg(v, 3, 1, 3, 3)); loop.Append(seg(v, 3, 3, 1, 3)); loop.Append(seg(v, 1, 3, 1, 1));
                    FilledRegion.Create(doc, filledRegionType, v.Id, new List<CurveLoop> { loop });
                })));
                break;
            case "NewSpotElevation":
            case "NewSpotCoordinate":
            {
                List<Dictionary<string, object>> refs = null;
                string refError = null;
                try { refs = faceRefs(v); } catch (Exception ex) { refError = ex.GetType().Name + ": " + norm(ex.Message); }
                var pick = refs == null ? null : pickFace(v, refs);
                if (pick == null) { var c1 = facts(v); c1["outcome"] = "no_reference"; c1["notes"] = refError; cells.Add(c1); break; }
                var r0 = (Reference)pick["ref"]; var p0 = (XYZ)pick["point"];
                var note = "reference: " + pick["category"] + " planar face";
                var bend = p0 + v.UpDirection * 2; var end = bend + v.UpDirection * 2;
                if (op == "NewSpotElevation") cells.Add(attach(run(v, note, () => doc.Create.NewSpotElevation(v, r0, p0, bend, end, p0, false))));
                else cells.Add(attach(run(v, note, () => doc.Create.NewSpotCoordinate(v, r0, p0, bend, end, p0, false))));
                break;
            }
            case "NewDimension":
            {
                List<Dictionary<string, object>> refs = null;
                string refError = null;
                try { refs = faceRefs(v); } catch (Exception ex) { refError = ex.GetType().Name + ": " + norm(ex.Message); }
                Dictionary<string, object> a = null; Dictionary<string, object> b = null;
                if (refs != null)
                {
                    for (int i = 0; i < refs.Count && a == null; i++)
                        for (int j = i + 1; j < refs.Count; j++)
                        {
                            var nA = (XYZ)refs[i]["normal"]; var nB = (XYZ)refs[j]["normal"];
                            if (Math.Abs(nA.DotProduct(nB)) < 0.99) continue;
                            var pA = (XYZ)refs[i]["point"];
                            var dist = (pA - (XYZ)refs[j]["plane"]).DotProduct(nB);
                            if (Math.Abs(dist) < 0.2) continue;
                            a = refs[i]; b = refs[j]; break;
                        }
                }
                if (a == null) { var c2 = facts(v); c2["outcome"] = "no_reference"; c2["notes"] = refError ?? "no parallel planar face pair farther than 0.2 ft"; cells.Add(c2); break; }
                var rA = (Reference)a["ref"]; var rB = (Reference)b["ref"];
                var nrm = (XYZ)b["normal"]; var start = (XYZ)a["point"];
                var line = Line.CreateBound(start, start - nrm * ((start - (XYZ)b["plane"]).DotProduct(nrm)));
                var noteD = "aligned dimension between parallel " + a["category"] + " and " + b["category"] + " faces";
                cells.Add(attach(run(v, noteD, () =>
                {
                    var ra = new ReferenceArray();
                    ra.Append(rA); ra.Append(rB);
                    doc.Create.NewDimension(v, line, ra);
                })));
                break;
            }
            case "NewRoomTag":
                if (room == null) { var c3 = facts(v); c3["outcome"] = "no_reference"; cells.Add(c3); break; }
                cells.Add(attach(run(v, "", () =>
                {
                    var p = ((LocationPoint)room.Location).Point;
                    doc.Create.NewRoomTag(new LinkElementId(room.Id), new UV(p.X, p.Y), v.Id);
                })));
                break;
            case "Viewport.Create":
                if (sheet == null || v.Id == sheet.Id) { var c4 = facts(v); c4["outcome"] = "skipped"; c4["notes"] = "no fixture sheet or the view is the sheet"; cells.Add(c4); break; }
                cells.Add(attach(run(v, "", () =>
                {
                    try { cell_can_add = Viewport.CanAddViewToSheet(doc, sheet.Id, v.Id); } catch (Exception ex) { cell_can_add = "throws " + ex.GetType().Name; }
                    Viewport.Create(doc, sheet.Id, v.Id, sheet.Origin + new XYZ(1, 1, 0));
                })));
                break;
            case "get_BoundingBox":
                if (wall == null) { var c5 = facts(v); c5["outcome"] = "no_reference"; cells.Add(c5); break; }
                cells.Add(attach(run(v, "", () => { cell_result_null = wall.get_BoundingBox(v) == null; })));
                break;
            case "FilteredElementCollector(viewId)":
                cells.Add(attach(run(v, "", () => { cell_count = new FilteredElementCollector(doc, v.Id).GetElementCount(); })));
                break;
            case "View.Duplicate":
                cells.Add(attach(run(v, "option Duplicate", () => v.Duplicate(ViewDuplicateOption.Duplicate))));
                break;
            case "ActiveView.set":
            {
                var c6 = facts(v); c6["outcome"] = "ok";
                var prev = uiDoc.ActiveView;
                try { uiDoc.ActiveView = v; }
                catch (Exception ex) { c6["outcome"] = "throws"; c6["exception_type"] = ex.GetType().Name; c6["message"] = norm(ex.Message); }
                finally { if (prev != null && prev.Id != v.Id) { try { uiDoc.ActiveView = prev; } catch (Exception ex) { c6["restore_error"] = norm(ex.Message); } } }
                cells.Add(c6);
                break;
            }
            case "ZoomToFit":
            {
                var c7 = facts(v); c7["outcome"] = "ok";
                var prev = uiDoc.ActiveView;
                try
                {
                    uiDoc.ActiveView = v;
                    var uv = uiDoc.GetOpenUIViews().FirstOrDefault(x => x.ViewId == v.Id);
                    if (uv == null) c7["outcome"] = "not_open";
                    else uv.ZoomToFit();
                }
                catch (Exception ex) { c7["outcome"] = "throws"; c7["exception_type"] = ex.GetType().Name; c7["message"] = norm(ex.Message); }
                finally { if (prev != null && prev.Id != v.Id) { try { uiDoc.ActiveView = prev; } catch (Exception ex) { c7["restore_error"] = norm(ex.Message); } } }
                cells.Add(c7);
                break;
            }
            case "ExportImage":
            {
                var path = System.IO.Path.Combine(exportDir, v.ViewType + "-" + v.Name.Replace(" ", "_") + ".png");
                var prev = uiDoc.ActiveView;
                var activeOutcome = "ok";
                try { uiDoc.ActiveView = v; }
                catch (Exception ex) { activeOutcome = "throws " + ex.GetType().Name + ": " + norm(ex.Message); }
                Dictionary<string, object> cx;
                try
                {
                    cx = attach(run(v, "active view set before the transaction, as the API requires", () =>
                    {
                        var o = new ImageExportOptions { FilePath = path, ViewName = v.Name, ExportRange = ExportRange.CurrentView, ZoomType = ZoomFitType.FitToPage, PixelSize = 200, ImageResolution = ImageResolution.DPI_72 };
                        doc.ExportImage(o);
                        cell_artifact = path;
                    }));
                }
                finally { if (prev != null && prev.Id != v.Id) { try { uiDoc.ActiveView = prev; } catch (Exception) { } } }
                cx["active_outcome"] = activeOutcome;
                var fi = new System.IO.FileInfo(path);
                cx["artifact_bytes"] = fi.Exists ? fi.Length : 0;
                cells.Add(cx);
                break;
            }
            case "IsolateElementsTemporary":
                if (wall == null) { var c8 = facts(v); c8["outcome"] = "no_reference"; cells.Add(c8); break; }
                cells.Add(attach(run(v, "", () => v.IsolateElementsTemporary(new HashSet<ElementId> { wall.Id }))));
                break;
            case "HideElements":
                if (wall == null) { var c9 = facts(v); c9["outcome"] = "no_reference"; cells.Add(c9); break; }
                cells.Add(attach(run(v, "", () => v.HideElements(new HashSet<ElementId> { wall.Id }))));
                break;
            case "ClearTemporaryHideIsolate":
                cells.Add(attach(run(v, "", () => v.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate))));
                break;
            default:
                cells.Add(new Dictionary<string, object> { { "op", op }, { "outcome", "unknown_op" } });
                break;
        }
        }
        catch (Exception hx)
        {
            var he = facts(v);
            he["outcome"] = "harness_error";
            he["message"] = norm(hx.GetType().Name + ": " + hx.Message);
            he["stack"] = norm(hx.StackTrace ?? "").Substring(0, Math.Min(400, norm(hx.StackTrace ?? "").Length));
            cells.Add(he);
        }
    }
}
finally
{
    dialogEvent.RemoveEventHandler(app, onDialog);
}

var payload = new Dictionary<string, object>
{
    { "op", op },
    { "cells", cells },
    { "dialogs", dialogs }
};
return Newtonsoft.Json.JsonConvert.SerializeObject(payload, Newtonsoft.Json.Formatting.None);
