var results = new List<Dictionary<string, object>>();
var uiDoc = app.ActiveUIDocument;

System.Func<BuiltInCategory, ElementId> categoryId = c => new ElementId(c);
System.Func<ViewFamily, ElementId> familyType = f => new FilteredElementCollector(doc)
    .OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
    .Where(t => t.ViewFamily == f).Select(t => t.Id).FirstOrDefault();
var levelId = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
    .OrderBy(l => l.Elevation).Select(l => l.Id).FirstOrDefault();

var box = new BoundingBoxXYZ();
{
    double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
    foreach (var w in new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>())
    {
        var b = w.get_BoundingBox(null);
        if (b == null) continue;
        minX = Math.Min(minX, b.Min.X); minY = Math.Min(minY, b.Min.Y); minZ = Math.Min(minZ, b.Min.Z);
        maxX = Math.Max(maxX, b.Max.X); maxY = Math.Max(maxY, b.Max.Y); maxZ = Math.Max(maxZ, b.Max.Z);
    }
    box.Min = new XYZ(minX, minY, minZ);
    box.Max = new XYZ(maxX, maxY, maxZ);
}
var mid = (box.Min + box.Max) * 0.5;

System.Action<string, string, System.Func<View>> attempt = (viewType, via, create) =>
{
    try
    {
        var v = create();
        if (v == null) { results.Add(new Dictionary<string, object> { { "view_type", viewType }, { "via", via }, { "error", "create returned null" } }); return; }
        try { v.Name = "VIEWCAP " + viewType; } catch (Exception) { }
        doc.Regenerate();
        results.Add(new Dictionary<string, object> { { "view_type", v.ViewType.ToString() }, { "via", via }, { "name", v.Name }, { "requested", viewType } });
    }
    catch (Exception ex)
    {
        results.Add(new Dictionary<string, object> { { "view_type", viewType }, { "via", via }, { "error", ex.GetType().Name + ": " + ex.Message } });
    }
};

using (var t = new Transaction(doc, "viewcap fixture"))
{
    t.Start();
    var markers = new FilteredElementCollector(doc).OfClass(typeof(ElevationMarker)).Cast<ElevationMarker>().ToList();
    var parkView = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
        .Where(v => !v.IsTemplate && !v.Name.StartsWith("VIEWCAP ") && v.ViewType != ViewType.ProjectBrowser && v.ViewType != ViewType.SystemBrowser)
        .OrderBy(v => v.Name).FirstOrDefault();
    if (parkView != null && uiDoc.ActiveView != null && uiDoc.ActiveView.Name.StartsWith("VIEWCAP "))
    {
        try { uiDoc.ActiveView = parkView; } catch (Exception) { }
    }
    System.Func<ElementId, ElevationMarker> ownerOf = viewId =>
    {
        foreach (var m in markers)
        {
            try
            {
                for (int i = 0; i < m.MaximumViewCount; i++)
                {
                    ElementId vid;
                    try { vid = m.GetViewId(i); } catch (Exception) { continue; }
                    if (vid != null && vid != ElementId.InvalidElementId && vid == viewId) return m;
                }
            }
            catch (Exception) { }
        }
        return null;
    };
    foreach (var oldId in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.Name.StartsWith("VIEWCAP ")).Select(v => v.Id).ToList())
    {
        var marker = ownerOf(oldId);
        if (marker != null) { try { doc.Delete(marker.Id); continue; } catch (Exception) { } }
        try { doc.Delete(oldId); } catch (Exception) { }
    }
    doc.Regenerate();

    attempt("FloorPlan", "ViewPlan.Create(FloorPlan)", () => ViewPlan.Create(doc, familyType(ViewFamily.FloorPlan), levelId));
    attempt("CeilingPlan", "ViewPlan.Create(CeilingPlan)", () => ViewPlan.Create(doc, familyType(ViewFamily.CeilingPlan), levelId));
    attempt("EngineeringPlan", "ViewPlan.Create(StructuralPlan)", () => ViewPlan.Create(doc, familyType(ViewFamily.StructuralPlan), levelId));
    var areaSchemeId = new FilteredElementCollector(doc).OfClass(typeof(AreaScheme)).Cast<AreaScheme>().Select(a => a.Id).FirstOrDefault();
    if (areaSchemeId == null) results.Add(new Dictionary<string, object> { { "view_type", "AreaPlan" }, { "via", "ViewPlan.CreateAreaPlan" }, { "error", "no AreaScheme element in the fixture document" } });
    else attempt("AreaPlan", "ViewPlan.CreateAreaPlan", () => ViewPlan.CreateAreaPlan(doc, areaSchemeId, levelId));

    var sectionBox = new BoundingBoxXYZ { Min = new XYZ(box.Min.X - 5, mid.Y - 5, box.Min.Z), Max = new XYZ(box.Max.X + 5, mid.Y + 5, box.Max.Z), Transform = Transform.Identity };
    attempt("Section", "ViewSection.CreateSection", () => ViewSection.CreateSection(doc, familyType(ViewFamily.Section), sectionBox));
    var detailBox = new BoundingBoxXYZ { Min = new XYZ(box.Min.X - 5, box.Min.Y - 5, box.Min.Z), Max = new XYZ(box.Min.X + 40, box.Min.Y + 40, box.Min.Z + 15), Transform = Transform.Identity };
    attempt("Detail", "ViewSection.CreateDetail", () => ViewSection.CreateDetail(doc, familyType(ViewFamily.Detail), detailBox));
    var floorPlan = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(v => v.Name == "VIEWCAP FloorPlan").Select(v => v.Id).FirstOrDefault();
    if (floorPlan == null) results.Add(new Dictionary<string, object> { { "view_type", "Call" }, { "via", "ViewSection.CreateCallout" }, { "error", "no VIEWCAP FloorPlan parent" } });
    else attempt("Call", "ViewSection.CreateCallout", () => ViewSection.CreateCallout(doc, floorPlan, familyType(ViewFamily.Detail), new XYZ(box.Min.X - 5, box.Min.Y - 5, 0), new XYZ(box.Min.X + 40, box.Min.Y + 40, 0)));

    attempt("Elevation", "ElevationMarker.CreateElevationMarker", () =>
    {
        var marker = ElevationMarker.CreateElevationMarker(doc, familyType(ViewFamily.Elevation), new XYZ(mid.X, box.Min.Y - 30, box.Min.Z), 1);
        return marker.CreateElevation(doc, floorPlan, 0);
    });

    attempt("ThreeD", "View3D.CreateIsometric", () => View3D.CreateIsometric(doc, familyType(ViewFamily.ThreeDimensional)));
    attempt("ThreeD", "View3D.CreatePerspective", () => { var v = View3D.CreatePerspective(doc, familyType(ViewFamily.ThreeDimensional)); v.Name = "VIEWCAP ThreeDPerspective"; return v; });
    attempt("ThreeD", "View3D.CreateIsometric+SaveOrientationAndLock", () => { var v = View3D.CreateIsometric(doc, familyType(ViewFamily.ThreeDimensional)); v.SaveOrientationAndLock(); v.Name = "VIEWCAP ThreeDLocked"; return v; });

    attempt("DraftingView", "ViewDrafting.Create", () => ViewDrafting.Create(doc, familyType(ViewFamily.Drafting)));

    var titleBlock = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType().Select(e => e.Id).FirstOrDefault();
    if (titleBlock == null) results.Add(new Dictionary<string, object> { { "view_type", "DrawingSheet" }, { "via", "ViewSheet.Create" }, { "error", "no title block family type in the fixture document" } });
    else attempt("DrawingSheet", "ViewSheet.Create", () => { var vs = ViewSheet.Create(doc, titleBlock); try { vs.SheetNumber = "VIEWCAP"; } catch (Exception) { } return vs; });

    attempt("Schedule", "ViewSchedule.CreateSchedule(OST_Doors)", () => ViewSchedule.CreateSchedule(doc, categoryId(BuiltInCategory.OST_Doors)));
    attempt("ColumnSchedule", "ViewSchedule.CreateSchedule(OST_Columns)", () => ViewSchedule.CreateSchedule(doc, categoryId(BuiltInCategory.OST_Columns), ElementId.InvalidElementId));

    var panel = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_ElectricalEquipment).WhereElementIsNotElementType().Select(e => e.Id).FirstOrDefault();
    if (panel == null) results.Add(new Dictionary<string, object> { { "view_type", "PanelSchedule" }, { "via", "PanelScheduleView.CreateInstanceView" }, { "error", "no electrical equipment in the fixture document" } });
    else attempt("PanelSchedule", "PanelScheduleView.CreateInstanceView", () => Autodesk.Revit.DB.Electrical.PanelScheduleView.CreateInstanceView(doc, panel));

    var attempted = results.Select(r => (string)r["view_type"]).Distinct().ToList();
    foreach (var vt in Enum.GetNames(typeof(ViewType)))
    {
        if (attempted.Contains(vt)) continue;
        var existing = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.ViewType.ToString() == vt && !v.IsTemplate).Select(v => v.Name).FirstOrDefault();
        var row = new Dictionary<string, object> { { "view_type", vt }, { "via", "none" }, { "error", "no public create method in this Revit version" } };
        if (existing != null) row["existing_in_document"] = existing;
        results.Add(row);
    }

    var committed = t.Commit() == TransactionStatus.Committed;
    if (!committed) results.Add(new Dictionary<string, object> { { "view_type", "*" }, { "via", "fixture transaction" }, { "error", "fixture transaction did not commit" } });
}

var templates = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate)
    .OrderBy(v => v.ViewType.ToString()).ThenBy(v => v.Name)
    .Select(v => new Dictionary<string, object> { { "view_type", v.ViewType.ToString() }, { "name", v.Name } }).ToList();
var template = templates.FirstOrDefault();
var templateInfo = template == null
    ? new Dictionary<string, object> { { "view_type", "Template" }, { "error", "no view template in the fixture document" } }
    : new Dictionary<string, object> { { "view_type", "Template" }, { "via", "existing" }, { "name", template["name"] } };

var payload = new Dictionary<string, object>
{
    { "revit_version", app.Application.VersionNumber },
    { "revit_build", app.Application.VersionBuild },
    { "view_types", Enum.GetNames(typeof(ViewType)) },
    { "view_families", Enum.GetNames(typeof(ViewFamily)) },
    { "template", templateInfo },
    { "templates", templates },
    { "fixture", results }
};
return Newtonsoft.Json.JsonConvert.SerializeObject(payload, Newtonsoft.Json.Formatting.None);
