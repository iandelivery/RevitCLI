var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
    .Where(v => v.Name.StartsWith("VIEWCAP ") || v.IsTemplate || v.ViewType == ViewType.Rendering)
    .OrderBy(v => v.ViewType.ToString()).ThenBy(v => v.Name)
    .Select(v => new { name = v.Name, id = v.Id.IntegerValue, type = v.ViewType.ToString(), is_template = v.IsTemplate }).ToList();
var renderings = views.Where(v => v.type == "Rendering").ToList();
for (int i = 1; i < renderings.Count; i++) views.Remove(renderings[i]);
var wall = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().OrderBy(w => w.Name).ThenBy(w => w.Id.IntegerValue).Select(w => w.Id.IntegerValue).FirstOrDefault();
var grids = new FilteredElementCollector(doc).OfClass(typeof(Grid)).Cast<Grid>().OrderBy(g => g.Name).Select(g => g.Id.IntegerValue).Take(2).ToArray();
var symbol = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().Where(s => s.IsActive && s.Category != null && s.Category.Id.IntegerValue == (int)BuiltInCategory.OST_Doors).OrderBy(s => s.Name).Select(s => s.Id.IntegerValue).FirstOrDefault();
var drafting = views.Where(v => v.name == "VIEWCAP DraftingView").Select(v => v.id).FirstOrDefault();
var active = app.ActiveUIDocument.ActiveView == null ? 0 : app.ActiveUIDocument.ActiveView.Id.IntegerValue;
return Newtonsoft.Json.JsonConvert.SerializeObject(new { views, wall, grids, symbol, drafting, active }, Newtonsoft.Json.Formatting.None);
