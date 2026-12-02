var uiDoc = app.ActiveUIDocument;
System.Func<string, string> norm = m => System.Text.RegularExpressions.Regex.Replace((m ?? "").Replace("\r", ""), @"\d{5,}", "#");

var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
    .Where(v => v.Name.StartsWith("VIEWCAP ") && !v.IsTemplate)
    .OrderBy(v => v.ViewType.ToString()).ThenBy(v => v.Name).ToList();
var cells = new List<Dictionary<string, object>>();

foreach (var v in views)
{
    XYZ vn = null;
    try { vn = v.UpDirection.CrossProduct(v.RightDirection); } catch (Exception) { }
    var refs = new List<Dictionary<string, object>>();
    var opts = new Options { ComputeReferences = true, View = v };
    try
    {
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
                    refs.Add(new Dictionary<string, object> { { "ref", f.Reference }, { "normal", pf.FaceNormal }, { "plane", pf.Origin }, { "category", e.Category.Name }, { "id", e.Id.IntegerValue }, { "elem", e } });
                }
            }
        }
    }
    catch (Exception ex) { cells.Add(new Dictionary<string, object> { { "view", v.Name }, { "outcome", "no_reference" }, { "message", norm(ex.Message) } }); continue; }

    var pairs = new List<Dictionary<string, object>>();
    for (int i = 0; i < refs.Count && pairs.Count < 12; i++)
        for (int j = i + 1; j < refs.Count && pairs.Count < 12; j++)
        {
            var nA = (XYZ)refs[i]["normal"]; var nB = (XYZ)refs[j]["normal"];
            if (Math.Abs(nA.DotProduct(nB)) < 0.99) continue;
            bool inPlane = vn != null && Math.Abs(nA.DotProduct(vn)) < 0.1;
            if (!(v is View3D) && !inPlane) continue;
            var pA2 = (XYZ)refs[i]["plane"];
            var dist = Math.Abs((pA2 - (XYZ)refs[j]["plane"]).DotProduct(nB));
            if (dist < 0.2) continue;
            pairs.Add(new Dictionary<string, object> { { "a", refs[i] }, { "b", refs[j] }, { "dist", dist } });
        }

    foreach (var pair in pairs)
    {
        var a = (Dictionary<string, object>)pair["a"]; var b = (Dictionary<string, object>)pair["b"];
        var cell = new Dictionary<string, object> { { "view", v.Name }, { "view_type", v.ViewType.ToString() } };
        cell["pair"] = a["category"] + "#" + a["id"] + "/" + b["category"] + "#" + b["id"] + " nA=" + ((XYZ)a["normal"]).ToString() + " nB=" + ((XYZ)b["normal"]).ToString() + " dist=" + ((double)pair["dist"]).ToString("F2");
        using (var t = new Transaction(doc, "viewcap dimension pair"))
        {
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
                cell["outcome"] = "ok";
            }
            catch (Exception ex) { cell["outcome"] = "throws"; cell["exception_type"] = ex.GetType().Name; cell["message"] = norm(ex.Message); }
            finally { if (t.HasStarted()) { try { t.RollBack(); } catch (Exception) { } } }
        }
        cells.Add(cell);
    }
    if (pairs.Count == 0) cells.Add(new Dictionary<string, object> { { "view", v.Name }, { "view_type", v.ViewType.ToString() }, { "outcome", "no_pair" } });
}
return Newtonsoft.Json.JsonConvert.SerializeObject(new Dictionary<string, object> { { "cells", cells } }, Newtonsoft.Json.Formatting.None);
