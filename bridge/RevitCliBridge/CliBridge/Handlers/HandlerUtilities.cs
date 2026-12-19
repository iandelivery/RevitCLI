using Autodesk.Revit.DB;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.HandlerSupport;

namespace RevitCliBridge.Handlers
{
    public static class HandlerUtilities
    {
        /// <summary>
        /// ViewType names a view_id can carry under some ViewPolicy. Undefined and
        /// Internal never name a view a caller can address, and ProjectBrowser and
        /// SystemBrowser are never printable, so every policy rejects them.
        /// </summary>
        public static readonly string[] ViewTypeNames = Enum.GetNames(typeof(ViewType))
            .Where(name => name != nameof(ViewType.Undefined)
                        && name != nameof(ViewType.Internal)
                        && name != nameof(ViewType.ProjectBrowser)
                        && name != nameof(ViewType.SystemBrowser))
            .ToArray();

        public static void ConfigureFailureHandling(this Transaction t)
        {
            ApplyFailureHandling(t, new CliFailurePreprocessor());
        }

        /// <summary>
        /// Same as the parameterless overload, but every resolved error
        /// description is appended to <paramref name="resolvedErrors"/> so
        /// the handler can report it as resolved_failures.
        /// </summary>
        public static void ConfigureFailureHandling(this Transaction t, List<string> resolvedErrors)
        {
            ApplyFailureHandling(t, new CliFailurePreprocessor(resolvedErrors));
        }

        /// <summary>
        /// Installs <paramref name="preprocessor"/> on <paramref name="t"/>.
        /// Under warning_policy=rollback the options also clear the failures
        /// after the rollback: Revit 2019 otherwise shows the pending
        /// warnings in a modal dialog that blocks Commit until someone
        /// dismisses it (probed on a disposable instance, 2026-12-14).
        /// </summary>
        private static void ApplyFailureHandling(Transaction t, CliFailurePreprocessor preprocessor)
        {
            var options = t.GetFailureHandlingOptions();
            options.SetFailuresPreprocessor(preprocessor);
            if (CliBridgeConfigLoader.Config.RollbackOnFailures)
                options.SetClearAfterRollback(true);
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
        /// Resolves the <c>view_id</c> parameter (or the active view) and judges
        /// it under <paramref name="policy"/>. When the view cannot be resolved,
        /// <paramref name="failure"/> names why (<see cref="ViewRejectionKind.NotFound"/>
        /// or <see cref="ViewRejectionKind.NoActiveView"/>) with the message; when
        /// the policy refuses it, <paramref name="rejection"/> names the reason
        /// and <paramref name="view"/> holds the refused view.
        /// </summary>
        public static bool TryResolveView(
            Document doc,
            Dictionary<string, object> parameters,
            ViewPolicy policy,
            out View? view,
            out ViewRejection rejection,
            out (ViewRejectionKind Kind, string Message)? failure)
        {
            view = null;
            rejection = ViewRejection.None;
            failure = null;

            int? viewId = GetIntOrNull(parameters, "view_id");
            if (viewId is not null)
            {
                if (!(doc.GetElement(ElementIdCompat.FromValue(viewId.Value)) is View v))
                {
                    failure = (ViewRejectionKind.NotFound, $"View with ID {viewId.Value} not found.");
                    return false;
                }
                view = v;
            }
            else
            {
                return TryResolveActiveView(doc, policy, out view, out rejection, out failure);
            }

            rejection = ViewEligibility.Evaluate(policy, ViewFactsOf(view));
            return rejection == ViewRejection.None;
        }

        /// <summary>
        /// Resolves the active view and judges it under <paramref name="policy"/>.
        /// Reads no parameter, so it serves a command whose schema declares no
        /// <c>view_id</c>. When there is no active view, <paramref name="failure"/>
        /// names why (<see cref="ViewRejectionKind.NoActiveView"/>) with the message;
        /// when the policy refuses the view, <paramref name="rejection"/> names the
        /// reason and <paramref name="view"/> holds the refused view.
        /// </summary>
        public static bool TryResolveActiveView(
            Document doc,
            ViewPolicy policy,
            out View? view,
            out ViewRejection rejection,
            out (ViewRejectionKind Kind, string Message)? failure)
        {
            view = doc.ActiveView;
            rejection = ViewRejection.None;
            failure = null;

            if (view is null)
            {
                failure = (ViewRejectionKind.NoActiveView, "No active view.");
                return false;
            }

            rejection = ViewEligibility.Evaluate(policy, ViewFactsOf(view));
            return rejection == ViewRejection.None;
        }

        public static ViewFacts ViewFactsOf(View view)
        {
            return new ViewFacts(
                view.ViewType.ToString(),
                view.IsTemplate,
                view.CanBePrinted,
                view is ViewSheet,
                view is View3D v3 && v3.IsPerspective);
        }

        /// <summary>
        /// Resolves an optional explicit <c>view_id</c> and judges it under
        /// <paramref name="policy"/>. Unlike <see cref="TryResolveView"/>, a
        /// missing view_id leaves <paramref name="view"/> null instead of
        /// falling back to the active view, for commands where null is
        /// meaningful (model space, whole document). Returns false when the
        /// id is present but does not name a usable view.
        /// </summary>
        public static bool TryResolveOptionalView(
            Document doc,
            Dictionary<string, object> parameters,
            ViewPolicy policy,
            out View? view,
            out ViewRejection rejection,
            out (ViewRejectionKind Kind, string Message)? failure)
        {
            view = null;
            rejection = ViewRejection.None;
            failure = null;

            int? viewId = GetIntOrNull(parameters, "view_id");
            if (viewId is null)
                return true;

            if (!(doc.GetElement(ElementIdCompat.FromValue(viewId.Value)) is View v))
            {
                failure = (ViewRejectionKind.NotFound, $"View with ID {viewId.Value} not found.");
                return false;
            }

            view = v;
            rejection = ViewEligibility.Evaluate(policy, ViewFactsOf(view));
            return rejection == ViewRejection.None;
        }

        /// <summary>
        /// The error response for a refused view. <paramref name="failure"/> is
        /// set when the view could not be resolved and carries its kind and
        /// message; a <see cref="ViewRejection.Template"/> verdict carries its
        /// own shared message; otherwise <paramref name="prose"/> builds the
        /// handler's message from the resolved view. The structured
        /// <c>rejection</c> field carries the kind, the policy, the refused
        /// view (when one was resolved) and the policy's eligible view types.
        /// </summary>
        public static CommandResponse ViewRejected(
            QueuedCommand cmd, ViewPolicy policy, ViewRejection rejection, View? view,
            (ViewRejectionKind Kind, string Message)? failure, Func<string> prose)
        {
            var eligible = ViewEligibility.EligibleViewTypes(policy, ViewTypeNames);
            if (failure is { } f)
            {
                return CommandResponse.ViewRejected(cmd.TaskId, f.Message,
                    new ViewRejectionInfo(f.Kind, rejection, policy, eligible));
            }
            if (rejection == ViewRejection.Template && view is not null)
            {
                return CommandResponse.ViewRejected(cmd.TaskId, ViewEligibility.TemplateMessage(ElementIdCompat.ValueOf(view.Id)),
                    new ViewRejectionInfo(ViewRejectionKind.Product, rejection, policy, eligible,
                        view.ViewType.ToString(), ElementIdCompat.ValueOf(view.Id)));
            }
            return CommandResponse.ViewRejected(cmd.TaskId, prose(),
                new ViewRejectionInfo(ViewEligibility.KindOf(policy, rejection), rejection, policy, eligible,
                    view!.ViewType.ToString(), ElementIdCompat.ValueOf(view.Id)));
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
