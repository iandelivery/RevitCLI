var uiDoc = app.ActiveUIDocument;
System.Func<string, string> norm = m => System.Text.RegularExpressions.Regex.Replace((m ?? "").Replace("\r", ""), @"\d{5,}", "#");

var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
    .Where(v => v.Name.StartsWith("VIEWCAP ") || v.IsTemplate)
    .OrderBy(v => v.ViewType.ToString()).ThenBy(v => v.Name).ToList();
var wall = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>()
    .OrderBy(w => w.Name).ThenBy(w => w.Id.IntegerValue).FirstOrDefault();
var v3 = views.Where(v => v.Name == "VIEWCAP ThreeD").Select(v => v as View3D).FirstOrDefault();

System.Func<View, XYZ> viewNormal = v => { try { return v.UpDirection.CrossProduct(v.RightDirection); } catch (Exception) { return null; } };
System.Func<View, XYZ> upDir = v => { try { return v.UpDirection; } catch (Exception) { return XYZ.BasisZ; } };

System.Func<Dictionary<string, object>, System.Action, Dictionary<string, object>> run = (cell, call) =>
{
    cell["outcome"] = "ok";
    var before = new FilteredElementCollector(doc).GetElementCount();
    using (var t = new Transaction(doc, "viewcap experiment"))
    {
        t.Start();
        try { call(); }
        catch (Exception ex) { cell["outcome"] = "throws"; cell["exception_type"] = ex.GetType().Name; cell["message"] = norm(ex.Message); }
        finally
        {
            try { cell["elements_created"] = new FilteredElementCollector(doc).GetElementCount() - before; } catch (Exception) { }
            if (t.HasStarted()) { try { t.RollBack(); } catch (Exception) { } }
        }
    }
    return cell;
};

var cells = new List<Dictionary<string, object>>();

System.Func<View, string, Dictionary<string, object>> refOf = (v, kind) =>
{
    var r = new Dictionary<string, object>();
    if (kind == "intersector3D")
    {
        var bb = wall.get_BoundingBox(v3);
        var c = (bb.Min + bb.Max) * 0.5;
        var start = new XYZ(c.X, c.Y, bb.Max.Z + 10);
        var hit = new ReferenceIntersector(v3).Find(start, XYZ.BasisZ.Negate()).Cast<ReferenceWithContext>().Where(h => h.GetReference().ElementId == wall.Id).OrderBy(h => h.Proximity).FirstOrDefault();
        if (hit == null) { r["error"] = "no hit"; return r; }
        r["ref"] = hit.GetReference(); r["point"] = start + XYZ.BasisZ.Negate() * hit.Proximity; r["desc"] = "ReferenceIntersector hit on wall";
        return r;
    }
    var opts = new Options { ComputeReferences = true, View = kind == "viewFace" ? v : v3 };
    PlanarFace best = null; XYZ bestPoint = null; string bestDesc = null;
    var ge = wall.get_Geometry(opts);
    foreach (GeometryObject go in ge)
    {
        var solid = go as Solid;
        if (solid == null) continue;
        foreach (Face f in solid.Faces)
        {
            var pf = f as PlanarFace;
            if (pf == null || f.Reference == null) continue;
            double nz = Math.Abs(pf.FaceNormal.DotProduct(XYZ.BasisZ));
            bool top = kind == "topFace" && nz > 0.9;
            bool vert = kind == "verticalFace" && nz < 0.1;
            if (!top && !vert && kind != "viewFace") continue;
            var bb = pf.GetBoundingBox();
            if (bb == null) continue;
            var p = pf.Evaluate((bb.Min + bb.Max) * 0.5);
            if (best == null || (top && p.Z > bestPoint.Z))
            {
                best = pf; bestPoint = p; bestDesc = "wall planar face, normal z component " + nz.ToString("F2");
            }
        }
    }
    if (best == null) { r["error"] = "no matching face"; return r; }
    r["ref"] = best.Reference; r["point"] = bestPoint; r["desc"] = bestDesc;
    return r;
};

foreach (var v in views)
{
    foreach (var kind in new[] { "intersector3D", "topFace", "verticalFace", "viewFace" })
    {
        Dictionary<string, object> r = null;
        try { r = refOf(v, kind); }
        catch (Exception ex)
        {
            cells.Add(new Dictionary<string, object> { { "part", "A" }, { "view_type", v.ViewType.ToString() }, { "view_name", v.Name }, { "ref_kind", kind }, { "outcome", "no_reference" }, { "message", norm(ex.Message) } });
            continue;
        }
        if (!r.ContainsKey("ref"))
        {
            cells.Add(new Dictionary<string, object> { { "part", "A" }, { "view_type", v.ViewType.ToString() }, { "view_name", v.Name }, { "ref_kind", kind }, { "outcome", "no_reference" }, { "message", r["error"] } });
            continue;
        }
        var reference = (Reference)r["ref"];
        var p = (XYZ)r["point"];
        var up = upDir(v);
        foreach (var opName in new[] { "NewSpotElevation", "NewSpotCoordinate" })
        {
            var cell = new Dictionary<string, object> { { "part", "A" }, { "op", opName }, { "view_type", v.ViewType.ToString() }, { "view_name", v.Name }, { "ref_kind", kind }, { "ref_desc", r["desc"] } };
            run(cell, () =>
            {
                if (opName == "NewSpotElevation") doc.Create.NewSpotElevation(v, reference, p, p + up * 2, p + up * 4, p, false);
                else doc.Create.NewSpotCoordinate(v, reference, p, p + up * 2, p + up * 4, p, false);
            });
            cells.Add(cell);
        }
    }
}

System.Func<View, bool, List<Dictionary<string, object>>> faceRefs = (v, modelGeometry) =>
{
    var list = new List<Dictionary<string, object>>();
    var opts = new Options { ComputeReferences = true, View = modelGeometry ? null : v };
    var collector = modelGeometry ? new FilteredElementCollector(doc, v.Id) : new FilteredElementCollector(doc);
    foreach (Element e in collector.WhereElementIsNotElementType())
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
                if (list.Count >= 2000) return list;
            }
        }
    }
    return list;
};

foreach (var v in views)
{
    var vn = viewNormal(v);
    foreach (var source in new[] { "viewGeometry", "modelGeometry" })
    {
        List<Dictionary<string, object>> refs = null;
        string refError = null;
        try { refs = faceRefs(v, source == "modelGeometry"); }
        catch (Exception ex) { refError = ex.GetType().Name + ": " + norm(ex.Message); }
        Dictionary<string, object> a = null, b = null;
        string pairKind = null;
        double best = -1;
        if (refs != null)
        {
            for (int i = 0; i < refs.Count; i++)
                for (int j = i + 1; j < refs.Count; j++)
                {
                    var nA = (XYZ)refs[i]["normal"];
                    var nB = (XYZ)refs[j]["normal"];
                    if (Math.Abs(nA.DotProduct(nB)) < 0.99) continue;
                    bool inPlane = vn != null && Math.Abs(nA.DotProduct(vn)) < 0.1;
                    if (!(v is View3D) && !inPlane) continue;
                    var pA = (XYZ)refs[i]["point"];
                    var dist = Math.Abs((pA - (XYZ)refs[j]["plane"]).DotProduct(nB));
                    if (dist < 0.2) continue;
                    if (dist > best) { best = dist; a = refs[i]; b = refs[j]; pairKind = inPlane ? "normal in view plane" : "any pair (3D view)"; }
                }
        }
        var cell = new Dictionary<string, object> { { "part", "B" }, { "op", "NewDimension" }, { "view_type", v.ViewType.ToString() }, { "view_name", v.Name }, { "source", source } };
        if (a == null)
        {
            cell["outcome"] = "no_reference";
            cell["notes"] = refError ?? "no parallel planar face pair with normal in the view plane farther than 0.2 ft";
            cells.Add(cell);
            continue;
        }
        var rA = (Reference)a["ref"];
        var rB = (Reference)b["ref"];
        var nrm = (XYZ)b["normal"];
        var start = (XYZ)a["point"];
        var d = (start - (XYZ)b["plane"]).DotProduct(nrm);
        var line = Line.CreateBound(start, start - nrm * d);
        cell["notes"] = pairKind + ": " + a["category"] + "/" + b["category"] + " dist " + Math.Abs(d).ToString("F2");
        run(cell, () => { var ra = new ReferenceArray(); ra.Append(rA); ra.Append(rB); doc.Create.NewDimension(v, line, ra); });
        cells.Add(cell);
    }
}

var textType = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
var titleBlock = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType().Select(e => e.Id).FirstOrDefault();
Dictionary<string, object> prodRef = null;
try { prodRef = refOf(v3, "intersector3D"); } catch (Exception) { }

foreach (var fixture in new[] { "AssemblyViewUtils.CreateSheet" })
{
    foreach (var opName in new[] { "TextNote.Create", "NewSpotElevation", "View.Duplicate", "NewDetailCurve", "ExportImage" })
    {
        var cell = new Dictionary<string, object> { { "part", "F" }, { "op", opName }, { "fixture", fixture } };
        var exportPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "viewcap-exp-export", "assembly-" + fixture + ".png");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(exportPath));
        run(cell, () =>
        {
            var asm = AssemblyInstance.Create(doc, new List<ElementId> { wall.Id }, wall.Category.Id);
            doc.Regenerate();
            View av = AssemblyViewUtils.CreateSheet(doc, asm.Id, titleBlock);
            doc.Regenerate();
            cell["view_type"] = av.ViewType.ToString();
            cell["view_name"] = av.Name;
            cell["is_assembly_view"] = av.IsAssemblyView;
            cell["is_template"] = av.IsTemplate;
            cell["can_be_printed"] = av.CanBePrinted;
            switch (opName)
            {
                case "TextNote.Create":
                    TextNote.Create(doc, av.Id, av.Origin + av.RightDirection + av.UpDirection, 2.0, "VIEWCAP", new TextNoteOptions(textType));
                    break;
                case "NewSpotElevation":
                    {
                        var pr = (Reference)prodRef["ref"]; var pp = (XYZ)prodRef["point"]; var up = upDir(av);
                        doc.Create.NewSpotElevation(av, pr, pp, pp + up * 2, pp + up * 4, pp, false);
                        break;
                    }
                case "View.Duplicate":
                    av.Duplicate(ViewDuplicateOption.Duplicate);
                    break;
                case "NewDetailCurve":
                    {
                        var o = av.Origin;
                        doc.Create.NewDetailCurve(av, Line.CreateBound(o + av.RightDirection, o + av.RightDirection + av.UpDirection));
                        break;
                    }
                case "ExportImage":
                    {
                        var o = new ImageExportOptions { FilePath = exportPath, ViewName = av.Name, ExportRange = ExportRange.CurrentView, ZoomType = ZoomFitType.FitToPage, PixelSize = 200, ImageResolution = ImageResolution.DPI_72, HLRandWFViewsFileType = ImageFileType.PNG };
                        doc.ExportImage(o);
                        break;
                    }
            }
        });
        cells.Add(cell);
    }
}

return Newtonsoft.Json.JsonConvert.SerializeObject(new Dictionary<string, object> { { "cells", cells } }, Newtonsoft.Json.Formatting.None);
