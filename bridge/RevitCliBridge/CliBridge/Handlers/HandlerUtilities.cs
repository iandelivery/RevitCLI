using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers
{
    public static class HandlerUtilities
    {
        public static void ConfigureFailureHandling(this Transaction t)
        {
            var options = t.GetFailureHandlingOptions();
            options.SetFailuresPreprocessor(new CliFailurePreprocessor());
            t.SetFailureHandlingOptions(options);
        }

        /// <summary>
        /// Same as the parameterless overload, but every resolved error
        /// description is appended to <paramref name="resolvedErrors"/> so
        /// the handler can report it as resolved_failures.
        /// </summary>
        public static void ConfigureFailureHandling(this Transaction t, List<string> resolvedErrors)
        {
            var options = t.GetFailureHandlingOptions();
            options.SetFailuresPreprocessor(new CliFailurePreprocessor(resolvedErrors));
            t.SetFailureHandlingOptions(options);
        }

        public static double? GetDoubleOrNull(Dictionary<string, object>? parameters, string key)
        {
            if (parameters is null)
                return null;

            if (parameters.TryGetValue(key, out var val) && val is not null)
            {
                try { return Convert.ToDouble(val); }
                catch { return null; }
            }
            return null;
        }

        public static int? GetIntOrNull(Dictionary<string, object>? parameters, string key)
        {
            if (parameters is null)
                return null;

            if (parameters.TryGetValue(key, out var val) && val is not null)
            {
                try { return Convert.ToInt32(val); }
                catch { return null; }
            }
            return null;
        }

        public static bool? GetBoolOrNull(Dictionary<string, object>? parameters, string key)
        {
            if (parameters is null)
                return null;

            if (parameters.TryGetValue(key, out var val) && val is not null)
            {
                if (val is bool b) return b;
                try { return Convert.ToBoolean(val); }
                catch { return null; }
            }
            return null;
        }

        public static string? GetStringOrNull(Dictionary<string, object>? parameters, string key)
        {
            if (parameters is null)
                return null;

            if (parameters.TryGetValue(key, out var val) && val is not null)
            {
                return val.ToString();
            }
            return null;
        }

        /// <summary>
        /// Resolves the view a command acts on, the <c>view_id</c> parameter
        /// when present and otherwise the active view, and applies the
        /// command's view policy to it. With <paramref name="optional"/>, a
        /// request without <c>view_id</c> resolves to no view at all, for
        /// commands that default to model space. A template resolves like
        /// any other view and is rejected by the policy, so callers report
        /// it instead of "not found".
        /// </summary>
        public static bool TryResolveView(
            Document doc,
            Dictionary<string, object> parameters,
            ViewPolicy policy,
            out View? view,
            out ViewRejection rejection,
            out string? error,
            bool optional = false)
        {
            view = null;
            rejection = ViewRejection.None;
            error = null;

            int? viewId = GetIntOrNull(parameters, "view_id");
            if (viewId is not null)
            {
                var element = doc.GetElement(ElementIdCompat.FromValue(viewId.Value));
                if (!(element is View v))
                {
                    error = $"View with ID {viewId.Value} not found.";
                    return false;
                }
                view = v;
            }
            else if (optional)
            {
                return true;
            }
            else
            {
                view = doc.ActiveView;
                if (view is null)
                {
                    error = "No active view.";
                    return false;
                }
            }

            return IsViewEligible(policy, view, out rejection);
        }

        public static bool IsViewEligible(ViewPolicy policy, View view, out ViewRejection rejection)
        {
            rejection = ViewEligibility.Evaluate(policy, ViewFactsOf(view));
            return rejection == ViewRejection.None;
        }

        public static ViewFacts ViewFactsOf(View view)
        {
            var v3 = view.IsTemplate ? null : view as View3D;
            return new ViewFacts(
                view.ViewType.ToString(),
                view.IsTemplate,
                view.CanBePrinted,
                view is ViewSheet,
                v3 != null && v3.IsPerspective,
                v3 != null && v3.IsLocked);
        }

        /// <summary>
        /// Builds the error response for a view the command's policy
        /// rejects: the rejected view, the rejection kind and the view
        /// types the policy accepts, so the caller can pick another view.
        /// </summary>
        public static string ViewRejectionError(string taskId, string command, View view, ViewPolicy policy, ViewRejection rejection)
        {
            var label = view.IsTemplate ? $"{view.ViewType} template" : view.ViewType.ToString();
            if (view is View3D v3 && !view.IsTemplate && v3.IsPerspective)
                label += ", perspective";
            return CommandResponse.Error(taskId,
                $"{command} cannot use view '{view.Name}' ({label}): {DescribeRejection(rejection)}. Eligible view types: {string.Join(", ", ViewEligibility.EligibleViewTypes(policy))}.",
                rejectionKind: ViewEligibility.RejectionKind(rejection),
                eligibleViewTypes: ViewEligibility.EligibleViewTypes(policy)).ToJson();
        }

        private static string DescribeRejection(ViewRejection rejection)
        {
            return rejection switch
            {
                ViewRejection.Template => "a view template is never a target",
                ViewRejection.UnsupportedViewType => "this view type is not supported",
                ViewRejection.Throws => "Revit rejects the operation in this view type",
                ViewRejection.Crash => "Revit crashes on this operation in this view type",
                _ => "this view type is excluded by product policy"
            };
        }

        public static int[]? GetIntArrayOrNull(Dictionary<string, object> parameters, string key)
        {
            if (parameters.TryGetValue(key, out var val) && val is not null)
            {
                try
                {
                    if (val is System.Collections.IEnumerable enumerable && val is not string)
                    {
                        var list = new List<int>();
                        foreach (var item in enumerable)
                        {
                            list.Add(Convert.ToInt32(item));
                        }
                        return list.ToArray();
                    }
                    return null;
                }
                catch { return null; }
            }
            return null;
        }

        /// <summary>
        /// Parses a raw `link` parameter value into an instance-id selector
        /// or an exact-name selector. Delegates the pure string logic to
        /// <see cref="LinkSelectorParser.ResolveLinkSelector"/> (linked into
        /// the test project; see LinkSelectorParser.cs).
        /// </summary>
        public static LinkSelector? ResolveLinkSelector(string? raw)
        {
            return LinkSelectorParser.ResolveLinkSelector(raw);
        }

        /// <summary>
        /// Returns the linked document of a RevitLinkInstance, falling back
        /// to a lookup in Application.Documents by the link type's external
        /// file path. Revit 2019 can leave GetLinkDocument() null even while
        /// the linked document is open and queryable (observed for
        /// API-created link types, persisting across save/reopen); the path
        /// match recovers those cases. Returns null when the link is
        /// genuinely not loaded (no open document carries its path).
        /// </summary>
        public static Document? GetLinkDocumentSafe(Document hostDoc, RevitLinkInstance instance)
        {
            var linkDoc = instance.GetLinkDocument();
            if (linkDoc is not null)
                return linkDoc;

            var type = hostDoc.GetElement(instance.GetTypeId()) as RevitLinkType;
            var absPath = type?.GetExternalFileReference()?.GetAbsolutePath();
            if (absPath is null)
                return null;

            var expected = NormalizePath(ModelPathUtils.ConvertModelPathToUserVisiblePath(absPath));
            foreach (Document d in hostDoc.Application.Documents)
            {
                if (!d.IsLinked || string.IsNullOrEmpty(d.PathName))
                    continue;
                if (string.Equals(NormalizePath(d.PathName), expected, StringComparison.Ordinal))
                    return d;
            }
            return null;
        }

        private static string NormalizePath(string path)
        {
            return path.Replace('/', '\\').Trim().TrimEnd('\\').ToLowerInvariant();
        }

        /// <summary>
        /// Resolves the target document for a query: the host document when
        /// no `link` parameter is present, otherwise the linked document of
        /// the named or id-addressed RevitLinkInstance. Returns null with
        /// linkLabel set when the link exists but is not loaded.
        /// </summary>
        public static Document? TryResolveTargetDocument(
            Document hostDoc,
            Dictionary<string, object> parameters,
            out string? linkLabel)
        {
            linkLabel = null;
            var selector = ResolveLinkSelector(GetStringOrNull(parameters, "link"));
            if (selector is null)
                return hostDoc;

            var instances = new FilteredElementCollector(hostDoc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .ToList();

            RevitLinkInstance? match = selector.InstanceId.HasValue
                ? instances.FirstOrDefault(l => ElementIdCompat.ValueOf(l.Id) == selector.InstanceId.Value)
                : instances.FirstOrDefault(l =>
                    string.Equals(l.Name, selector.Name, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                linkLabel = $"no placed link matches {LinkSelectorParser.Describe(selector)}";
                return null;
            }

            linkLabel = $"{match.Name} (id {ElementIdCompat.ValueOf(match.Id)})";
            return GetLinkDocumentSafe(hostDoc, match);
        }
    }
}
