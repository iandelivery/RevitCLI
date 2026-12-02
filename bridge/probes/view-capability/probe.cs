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

var allViews = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().ToList();
var views = allViews
    .Where(v => v.Name.StartsWith("VIEWCAP ") || v.IsTemplate || v.ViewType == ViewType.Rendering)
    .OrderBy(v => v.ViewType.ToString()).ThenBy(v => v.Name).ToList();
var renderings = views.Where(v => v.ViewType == ViewType.Rendering).ToList();
for (int i = 1; i < renderings.Count; i++) views.Remove(renderings[i]);

var wall = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>()
    .OrderBy(w => w.Name).ThenBy(w => w.Id.IntegerValue).FirstOrDefault();
var room = new FilteredElementCollector(doc).OfClass(typeof(SpatialElement)).Cast<SpatialElement>()
    .Where(r => r is Autodesk.Revit.DB.Architecture.Room && r.Location != null).OrderBy(r => r.Name).ThenBy(r => r.Id.IntegerValue).FirstOrDefault();
var sheet = views.Where(v => v is ViewSheet && !v.IsTemplate).Select(v => (ViewSheet)v).FirstOrDefault();
var filledRegionType = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>()
    .OrderBy(t => t.Name).Select(t => t.Id).FirstOrDefault();
var intersectorView = allViews.Where(v => v.Name == "VIEWCAP ThreeD").Select(v => v as View3D).FirstOrDefault();

System.Func<View, double, double, XYZ> at = (v, r, u) => (v.Origin ?? XYZ.Zero) + v.RightDirection * r + v.UpDirection * u;
System.Func<View, double, double, double, double, Line> seg = (v, r1, u1, r2, u2) => Line.CreateBound(at(v, r1, u1), at(v, r2, u2));
System.Func<View, XYZ> viewNormal = v => { try { return v.UpDirection.CrossProduct(v.RightDirection); } catch (Exception) { return null; } };

System.Func<Dictionary<string, object>> productionReference = () =>
{
    var r = new Dictionary<string, object>();
    var bb = wall.get_BoundingBox(intersectorView);
    var c = (bb.Min + bb.Max) * 0.5;
    var start = new XYZ(c.X, c.Y, bb.Max.Z + 10);
    var hit = new ReferenceIntersector(intersectorView).Find(start, XYZ.BasisZ.Negate()).Cast<ReferenceWithContext>()
        .Where(h => h.GetReference().ElementId == wall.Id).OrderBy(h => h.Proximity).FirstOrDefault();
    if (hit == null) throw new InvalidOperationException("no wall hit from above in " + intersectorView.Name);
    r["ref"] = hit.GetReference();
    r["point"] = start + XYZ.BasisZ.Negate() * hit.Proximity;
    return r;
};

System.Func<View, List<Dictionary<string, object>>> faceRefs = v =>
{
    var list = new List<Dictionary<string, object>>();
    var opts = new Options { ComputeReferences = true, View = v };
    foreach (Element e in new FilteredElementCollector(doc).WhereElementIsNotElementType())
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
                list.Add(new Dictionary<string, object> { { "ref", f.Reference }, { "normal", pf.FaceNormal }, { "plane", pf.Origin }, { "category", e.Category.Name } });
            }
        }
    }
    return list;
};

System.Func<View, List<Dictionary<string, object>>, List<Dictionary<string, object>>> dimensionPairs = (v, refs) =>
{
    var vn = viewNormal(v);
    var pairs = new List<Dictionary<string, object>>();
    if (refs == null || vn == null || refs.Count > 1500) return pairs;
    var inPlane = new List<Dictionary<string, object>>();
    var other = new List<Dictionary<string, object>>();
    for (int i = 0; i < refs.Count; i++)
        for (int j = i + 1; j < refs.Count; j++)
        {
            var nA = (XYZ)refs[i]["normal"];
            var nB = (XYZ)refs[j]["normal"];
            if (Math.Abs(nA.DotProduct(nB)) < 0.99) continue;
            var pA = (XYZ)refs[i]["plane"];
            var dist = Math.Abs((pA - (XYZ)refs[j]["plane"]).DotProduct(nB));
            if (dist < 0.2) continue;
            var pair = new Dictionary<string, object> { { "a", refs[i] }, { "b", refs[j] }, { "dist", dist }, { "in_plane", Math.Abs(nA.DotProduct(vn)) < 0.1 } };
            if ((bool)pair["in_plane"]) { if (inPlane.Count < 200) inPlane.Add(pair); }
            else if (other.Count < 200) other.Add(pair);
        }
    pairs.AddRange(inPlane);
    pairs.AddRange(other);
    return pairs;
};

System.Func<List<Dictionary<string, object>>, int> orderedPairs = pairs =>
{
    var take = Math.Min(pairs.Count, 6);
    for (int i = 0; i < take; i++)
    {
        int best = i;
        for (int j = i + 1; j < pairs.Count; j++)
        {
            var bj = pairs[j]; var bi = pairs[best];
            bool ijIn = (bool)bj["in_plane"]; bool biIn = (bool)bi["in_plane"];
            if (ijIn != biIn) { if (ijIn) best = j; continue; }
            if ((double)bj["dist"] > (double)bi["dist"]) best = j;
        }
        if (best != i) { var tmp = pairs[i]; pairs[i] = pairs[best]; pairs[best] = tmp; }
    }
    return take;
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
object cell_can_duplicate = null;
object cell_result_null = null;
object cell_count = null;
object cell_artifact = null;
object cell_attempts = null;
object cell_active_during = null;
System.Func<Dictionary<string, object>, Dictionary<string, object>> attach = cell =>
{
    if (cell_can_add != null) cell["predicate_can_add"] = cell_can_add;
    if (cell_can_duplicate != null) cell["predicate_can_duplicate"] = cell_can_duplicate;
    if (cell_result_null != null) cell["result_null"] = cell_result_null;
    if (cell_count != null) cell["visible_element_count"] = cell_count;
    if (cell_attempts != null) cell["attempts"] = cell_attempts;
    if (cell_active_during != null) cell["active_view_during_export"] = cell_active_during;
    if (cell_artifact != null) cell["artifact_file"] = System.IO.Path.GetFileName(cell_artifact.ToString());
    cell_can_add = null; cell_can_duplicate = null; cell_result_null = null; cell_count = null; cell_artifact = null; cell_attempts = null; cell_active_during = null;
    return cell;
};

System.Func<string, string> sha256 = path =>
{
    using (var sha = System.Security.Cryptography.SHA256.Create())
    using (var fs = System.IO.File.OpenRead(path))
        return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
};

System.Action clearExportDir = () =>
{
    foreach (var f in System.IO.Directory.GetFiles(exportDir)) { try { System.IO.File.Delete(f); } catch (Exception) { } }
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
                case "TextNote.AddLeader":
                    cells.Add(attach(run(v, "", () =>
                    {
                        var note = TextNote.Create(doc, v.Id, at(v, 1, 1), 2.0, "VIEWCAP", new TextNoteOptions(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)));
                        var leader = note.AddLeader(TextNoteLeaderTypes.TNLT_STRAIGHT_R);
                        leader.End = at(v, 3, 2);
                    })));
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
                    Dictionary<string, object> prod = null;
                    string refError = null;
                    try { prod = productionReference(); } catch (Exception ex) { refError = ex.GetType().Name + ": " + norm(ex.Message); }
                    if (prod == null) { var c1 = facts(v); c1["outcome"] = "no_reference"; c1["notes"] = refError; cells.Add(c1); break; }
                    var r0 = (Reference)prod["ref"]; var p0 = (XYZ)prod["point"];
                    var up = XYZ.BasisZ;
                    try { up = v.UpDirection; } catch (Exception) { }
                    var note = "reference: ReferenceIntersector hit on the wall from above in " + intersectorView.Name;
                    if (op == "NewSpotElevation") cells.Add(attach(run(v, note, () => doc.Create.NewSpotElevation(v, r0, p0, p0 + up * 2, p0 + up * 4, p0, false))));
                    else cells.Add(attach(run(v, note, () => doc.Create.NewSpotCoordinate(v, r0, p0, p0 + up * 2, p0 + up * 4, p0, false))));
                    break;
                }
                case "NewDimension":
                {
                    List<Dictionary<string, object>> refs = null;
                    string refError = null;
                    try { refs = faceRefs(v); } catch (Exception ex) { refError = ex.GetType().Name + ": " + norm(ex.Message); }
                    var pairs = dimensionPairs(v, refs);
                    if (pairs.Count == 0) { var c2 = facts(v); c2["outcome"] = "no_reference"; c2["notes"] = refError ?? "no parallel planar face pair farther than 0.2 ft"; cells.Add(c2); break; }
                    var n = orderedPairs(pairs);
                    var attemptNotes = new List<string>();
                    var failures = new List<string>();
                    var cell = facts(v);
                    cell["outcome"] = "ok";
                    var before = new FilteredElementCollector(doc).GetElementCount();
                    using (var t = new Transaction(doc, "viewcap NewDimension"))
                    {
                        for (int k = 0; k < n; k++)
                        {
                            var a = (Dictionary<string, object>)pairs[k]["a"]; var b = (Dictionary<string, object>)pairs[k]["b"];
                            var desc = (bool)pairs[k]["in_plane"] ? "in-plane" : "any";
                            desc += " " + a["category"] + "/" + b["category"] + " dist " + ((double)pairs[k]["dist"]).ToString("F2");
                            if (t.HasStarted()) { try { t.RollBack(); } catch (Exception) { } }
                            t.Start();
                            try
                            {
                                var nrm = (XYZ)b["normal"];
                                var start = (XYZ)a["plane"];
                                var d = (start - (XYZ)b["plane"]).DotProduct(nrm);
                                var line = Line.CreateBound(start, start - nrm * d);
                                var ra = new ReferenceArray();
                                ra.Append((Reference)a["ref"]); ra.Append((Reference)b["ref"]);
                                doc.Create.NewDimension(v, line, ra);
                                attemptNotes.Add(desc + ": ok");
                                cell["notes"] = "aligned dimension, " + desc;
                                break;
                            }
                            catch (Exception ex)
                            {
                                var msg = ex.GetType().Name + ": " + norm(ex.Message);
                                attemptNotes.Add(desc + ": " + msg);
                                failures.Add(msg);
                            }
                        }
                        if (!cell.ContainsKey("notes"))
                        {
                            cell["outcome"] = "throws";
                            cell["message"] = string.Join(" | ", failures.Distinct().ToArray());
                        }
                        if (t.HasStarted()) { try { t.RollBack(); } catch (Exception) { } }
                    }
                    try { cell["elements_created"] = new FilteredElementCollector(doc).GetElementCount() - before; } catch (Exception) { cell["elements_created"] = null; }
                    var usable = false;
                    try { using (var t2 = new Transaction(doc, "viewcap usable")) { t2.Start(); t2.RollBack(); } usable = doc.IsValidObject && doc.ActiveView != null; } catch (Exception) { }
                    cell["doc_usable_after"] = usable;
                    cell_attempts = attemptNotes;
                    cells.Add(attach(cell));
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
                case "IndependentTag.Create":
                    if (room == null) { var c10 = facts(v); c10["outcome"] = "no_reference"; cells.Add(c10); break; }
                    var roomTagType = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_RoomTags).WhereElementIsElementType().Cast<FamilySymbol>().FirstOrDefault();
                    if (roomTagType == null) { var c11 = facts(v); c11["outcome"] = "no_type"; cells.Add(c11); break; }
                    cells.Add(attach(run(v, "room tag type " + roomTagType.Name, () =>
                    {
                        if (!roomTagType.IsActive) roomTagType.Activate();
                        var p = ((LocationPoint)room.Location).Point;
                        IndependentTag.Create(doc, roomTagType.Id, v.Id, new Reference(room), false, TagOrientation.Horizontal, p);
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
                    cells.Add(attach(run(v, "option Duplicate", () =>
                    {
                        try { cell_can_duplicate = v.CanViewBeDuplicated(ViewDuplicateOption.Duplicate); } catch (Exception ex) { cell_can_duplicate = "throws " + ex.GetType().Name; }
                        v.Duplicate(ViewDuplicateOption.Duplicate);
                    })));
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
                    clearExportDir();
                    var path = System.IO.Path.Combine(exportDir, "viewcap.png");
                    var prev = uiDoc.ActiveView;
                    var parkView = views.FirstOrDefault(x => x.Name == "VIEWCAP DraftingView");
                    if (parkView != null && (prev == null || prev.Id != parkView.Id)) { try { uiDoc.ActiveView = parkView; } catch (Exception) { } }
                    var activeOutcome = "ok";
                    if (uiDoc.ActiveView == null || uiDoc.ActiveView.Id != v.Id)
                    {
                        try { uiDoc.ActiveView = v; }
                        catch (Exception ex) { activeOutcome = "throws " + ex.GetType().Name + ": " + norm(ex.Message); }
                    }
                    Dictionary<string, object> cx;
                    try
                    {
                        cx = attach(run(v, "export by ViewName after parking the active view on the fixture drafting view and activating the target outside the transaction", () =>
                        {
                            cell_active_during = uiDoc.ActiveView == null ? null : uiDoc.ActiveView.Name;
                            var o = new ImageExportOptions { FilePath = path, ViewName = v.Name, ExportRange = ExportRange.CurrentView, ZoomType = ZoomFitType.FitToPage, PixelSize = 200, ImageResolution = ImageResolution.DPI_72, HLRandWFViewsFileType = ImageFileType.PNG };
                            doc.ExportImage(o);
                            cell_artifact = path;
                        }));
                    }
                    finally { if (prev != null && prev.Id != v.Id) { try { uiDoc.ActiveView = prev; } catch (Exception) { } } }
                    cx["active_outcome"] = activeOutcome;
                    cx["view_was_active"] = activeOutcome == "ok";
                    int waited = 0;
                    while (waited < 5000 && System.IO.Directory.GetFiles(exportDir).Length == 0) { System.Threading.Thread.Sleep(100); waited += 100; }
                    cx["artifact_wait_ms"] = waited;
                    var files = System.IO.Directory.GetFiles(exportDir);
                    cx["artifact_files"] = files.Select(f => System.IO.Path.GetFileName(f) + ":" + new System.IO.FileInfo(f).Length).ToArray();
                    if (files.Length > 0)
                    {
                        cx["artifact_bytes"] = new System.IO.FileInfo(files[0]).Length;
                        try { cx["artifact_sha256"] = sha256(files[0]); } catch (Exception ex) { cx["artifact_sha256"] = "throws " + ex.GetType().Name; }
                    }
                    else cx["artifact_bytes"] = 0;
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
    clearExportDir();
}

var payload = new Dictionary<string, object>
{
    { "op", op },
    { "cells", cells },
    { "dialogs", dialogs }
};
return Newtonsoft.Json.JsonConvert.SerializeObject(payload, Newtonsoft.Json.Formatting.None);
