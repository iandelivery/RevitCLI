var asm = typeof(Autodesk.Revit.DB.Document).Assembly;
var asmUi = typeof(Autodesk.Revit.UI.UIApplication).Assembly;
var viewType = typeof(Autodesk.Revit.DB.View);
var eidType = typeof(Autodesk.Revit.DB.ElementId);
var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
    | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;

System.Func<System.Reflection.ParameterInfo, string> kind = p =>
{
    var pt = p.ParameterType;
    if (viewType.IsAssignableFrom(pt)) return "view";
    if (pt == eidType && System.Text.RegularExpressions.Regex.IsMatch(p.Name, "^(viewId|view_id|targetViewId|sourceViewId)$")) return "viewId";
    if (pt.Name == "ViewSet") return "views";
    if (pt.IsGenericType && pt.GetGenericArguments().Length == 1 && viewType.IsAssignableFrom(pt.GetGenericArguments()[0])) return "views";
    return null;
};

var rows = new List<Dictionary<string, object>>();
foreach (var a in new[] { asm, asmUi })
{
    foreach (var t in a.GetTypes())
    {
        if (!t.IsPublic) continue;
        foreach (var m in t.GetMethods(flags))
        {
            var kinds = new List<string>();
            foreach (var p in m.GetParameters())
            {
                var k = kind(p);
                if (k != null) kinds.Add(p.Name + ":" + k);
            }
            if (kinds.Count == 0) continue;
            var ps = m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name).ToArray();
            rows.Add(new Dictionary<string, object>
            {
                { "type", t.FullName },
                { "member", m.Name },
                { "static", m.IsStatic },
                { "returns", m.ReturnType.Name },
                { "params", ps },
                { "viewParams", kinds.ToArray() }
            });
        }
        foreach (var p in t.GetProperties(flags))
        {
            var setter = p.GetSetMethod();
            if (setter == null) continue;
            var k = kind(setter.GetParameters()[0]);
            if (k == null) continue;
            rows.Add(new Dictionary<string, object>
            {
                { "type", t.FullName },
                { "member", "set_" + p.Name },
                { "static", setter.IsStatic },
                { "returns", "Void" },
                { "params", new[] { p.PropertyType.Name + " value" } },
                { "viewParams", new[] { "value:" + k } }
            });
        }
    }
}

var sorted = rows
    .OrderBy(r => (string)r["type"])
    .ThenBy(r => (string)r["member"])
    .ThenBy(r => string.Join(",", (string[])r["params"]))
    .ToList();

var payload = new Dictionary<string, object>
{
    { "revit_version", app.Application.VersionNumber },
    { "revit_build", app.Application.VersionBuild },
    { "assembly", asm.GetName().Version.ToString() },
    { "assembly_ui", asmUi.GetName().Version.ToString() },
    { "count", sorted.Count },
    { "members", sorted }
};
return Newtonsoft.Json.JsonConvert.SerializeObject(payload, Newtonsoft.Json.Formatting.None);
