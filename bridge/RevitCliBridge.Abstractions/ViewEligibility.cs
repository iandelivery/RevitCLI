using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Abstractions
{
    public enum ViewPolicy
    {
        AnyPrintableView,
        Annotation2D,
        Annotation2DWithSheet,
        SpotDimensionView
    }

    public enum ViewRejection
    {
        None,
        Template,
        NotPrintable,
        Sheet,
        ThreeD,
        Perspective
    }

    /// <summary>
    /// Why a <see cref="ViewPolicy"/> refused a view. <c>Crash</c>: the Revit API
    /// faults the process for this view (spot dimensions in a perspective).
    /// <c>Throws</c>: the Revit API throws for this view. <c>Product</c>: the API
    /// would accept the view; the bridge refuses it by policy or because the view
    /// instance cannot be printed. <c>NotFound</c>: no such view, or a template.
    /// <c>NoActiveView</c>: no view was given and none is active.
    /// </summary>
    public enum ViewRejectionKind
    {
        Crash,
        Throws,
        Product,
        NotFound,
        NoActiveView
    }

    /// <summary>
    /// The structured half of a view-guard error: enough for an agent to pick
    /// another view without parsing <c>message</c>.
    /// </summary>
    public sealed class ViewRejectionInfo
    {
        [JsonProperty("kind")]
        [JsonConverter(typeof(StringEnumConverter))]
        public ViewRejectionKind Kind { get; }

        [JsonProperty("reason")]
        [JsonConverter(typeof(StringEnumConverter))]
        public ViewRejection Reason { get; }

        [JsonProperty("policy")]
        [JsonConverter(typeof(StringEnumConverter))]
        public ViewPolicy Policy { get; }

        [JsonProperty("view_type", NullValueHandling = NullValueHandling.Ignore)]
        public string? ViewType { get; }

        [JsonProperty("view_id", NullValueHandling = NullValueHandling.Ignore)]
        public long? ViewId { get; }

        [JsonProperty("eligible_view_types")]
        public string[] EligibleViewTypes { get; }

        public ViewRejectionInfo(ViewRejectionKind kind, ViewRejection reason, ViewPolicy policy,
            string[] eligibleViewTypes, string? viewType = null, long? viewId = null)
        {
            Kind = kind;
            Reason = reason;
            Policy = policy;
            EligibleViewTypes = eligibleViewTypes;
            ViewType = viewType;
            ViewId = viewId;
        }
    }

    public sealed class ViewFacts
    {
        public string ViewType { get; }
        public bool IsTemplate { get; }
        public bool CanBePrinted { get; }
        public bool IsSheet { get; }
        public bool IsPerspective { get; }

        public ViewFacts(string viewType, bool isTemplate, bool canBePrinted, bool isSheet, bool isPerspective)
        {
            ViewType = viewType;
            IsTemplate = isTemplate;
            CanBePrinted = canBePrinted;
            IsSheet = isSheet;
            IsPerspective = isPerspective;
        }
    }

    public static class ViewEligibility
    {
        private const string SheetViewType = "DrawingSheet";

        /// <summary>
        /// The view types each constrained policy admits, measured on Revit 2019.2.6
        /// (issue #147). A type missing from a policy's table is refused before the
        /// API is called, so an unmeasured type is never advertised as eligible.
        /// AnyPrintableView has no table: its run-time rule is CanBePrinted, which
        /// Revit answers for any view.
        /// </summary>
        private static readonly Dictionary<ViewPolicy, string[]> AdmittedViewTypes =
            new Dictionary<ViewPolicy, string[]>
        {
            [ViewPolicy.Annotation2D] = new[]
            {
                "FloorPlan", "CeilingPlan", "AreaPlan", "EngineeringPlan",
                "Section", "Elevation", "Detail", "DraftingView"
            },
            [ViewPolicy.Annotation2DWithSheet] = new[]
            {
                "FloorPlan", "CeilingPlan", "AreaPlan", "EngineeringPlan",
                "Section", "Elevation", "Detail", "DraftingView", "DrawingSheet"
            },
            [ViewPolicy.SpotDimensionView] = new[]
            {
                "FloorPlan", "CeilingPlan", "AreaPlan", "EngineeringPlan",
                "Section", "Elevation", "Detail", "DraftingView", "ThreeD"
            },
        };

        public static ViewRejection Evaluate(ViewPolicy policy, ViewFacts facts)
        {
            if (facts.IsTemplate)
                return ViewRejection.Template;

            switch (policy)
            {
                case ViewPolicy.AnyPrintableView:
                    return facts.CanBePrinted ? ViewRejection.None : ViewRejection.NotPrintable;

                case ViewPolicy.SpotDimensionView:
                    if (facts.IsPerspective) return ViewRejection.Perspective;
                    if (facts.IsSheet) return ViewRejection.Sheet;
                    return facts.CanBePrinted ? ViewRejection.None : ViewRejection.NotPrintable;

                case ViewPolicy.Annotation2DWithSheet:
                    if (facts.ViewType == "ThreeD") return ViewRejection.ThreeD;
                    return facts.CanBePrinted ? ViewRejection.None : ViewRejection.NotPrintable;

                case ViewPolicy.Annotation2D:
                    if (facts.IsSheet) return ViewRejection.Sheet;
                    if (facts.ViewType == "ThreeD") return ViewRejection.ThreeD;
                    return facts.CanBePrinted ? ViewRejection.None : ViewRejection.NotPrintable;

                default:
                    throw new System.ArgumentOutOfRangeException(nameof(policy), policy, "Unknown ViewPolicy.");
            }
        }

        /// <summary>
        /// The subset of <paramref name="viewTypeNames"/> that <paramref name="policy"/>
        /// admits, in order. Constrained policies read their measured table; the
        /// advertised list and the run-time guard share one source. CanBePrinted and
        /// IsPerspective still apply to the actual view at run time.
        /// </summary>
        public static string[] EligibleViewTypes(ViewPolicy policy, IEnumerable<string> viewTypeNames)
        {
            if (AdmittedViewTypes.TryGetValue(policy, out var admitted))
                return viewTypeNames.Where(admitted.Contains).ToArray();

            return viewTypeNames
                .Where(name => Evaluate(policy, IdealFacts(name)) == ViewRejection.None)
                .ToArray();
        }

        private static ViewFacts IdealFacts(string viewType)
        {
            return new ViewFacts(viewType, false, true, viewType == SheetViewType, false);
        }

        /// <summary>
        /// The caller-facing message for a <see cref="ViewRejection.Template"/>
        /// verdict. The id is the caller's own view_id, so the text names the
        /// actual element instead of "not found".
        /// </summary>
        public static string TemplateMessage(long viewId) =>
            $"View {viewId} is a view template. Pass a view that is not a template.";

        /// <summary>
        /// The caller-facing message for a view-name lookup that matched more
        /// than one non-template view. Lists every candidate so the caller can
        /// retry with a unique name or target a view by id.
        /// </summary>
        public static string AmbiguousNameMessage(string requestedName, IReadOnlyList<string> candidates) =>
            $"More than one view is named '{requestedName}'. Pass a unique view name. Candidates: {string.Join("; ", candidates)}";

        /// <summary>
        /// The <see cref="ViewRejectionKind"/> of a non-None verdict from
        /// <see cref="Evaluate"/>. Only SpotDimensionView refuses sheets and
        /// perspectives: NewSpotElevation faults on a perspective and throws on a
        /// sheet, so those two are API limits rather than product choices.
        /// </summary>
        public static ViewRejectionKind KindOf(ViewPolicy policy, ViewRejection rejection)
        {
            if (policy == ViewPolicy.SpotDimensionView)
            {
                if (rejection == ViewRejection.Perspective) return ViewRejectionKind.Crash;
                if (rejection == ViewRejection.Sheet) return ViewRejectionKind.Throws;
            }
            return ViewRejectionKind.Product;
        }
    }
}
