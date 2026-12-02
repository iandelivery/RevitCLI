using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge
{
    [System.CodeDom.Compiler.GeneratedCodeAttribute("ViewEligibilityGen", "1")]
    public enum ViewPolicy
    {
        TextNote,
        DetailCurve,
        FilledRegion,
        Dimension,
        SpotElevation,
        SpotCoordinate,
        RoomTag,
        Viewport,
        BoundingBox,
        ElementCollector,
        Duplicate,
        ExportImage,
        ElementSnapshot,
        Activate,
        ZoomToFit,
        IsolateTemporary,
        HideElements,
        DisableTemporaryViewMode,
    }

    [System.CodeDom.Compiler.GeneratedCodeAttribute("ViewEligibilityGen", "1")]
    public enum ViewRejection
    {
        None,
        Template,
        UnsupportedViewType,
        Throws,
        Crash,
        Product
    }

    public sealed class ViewFacts
    {
        public string ViewType { get; }
        public bool IsTemplate { get; }
        public bool CanBePrinted { get; }
        public bool IsSheet { get; }
        public bool IsPerspective { get; }
        public bool IsLocked { get; }

        public ViewFacts(string viewType, bool isTemplate, bool canBePrinted, bool isSheet, bool isPerspective, bool isLocked)
        {
            ViewType = viewType;
            IsTemplate = isTemplate;
            CanBePrinted = canBePrinted;
            IsSheet = isSheet;
            IsPerspective = isPerspective;
            IsLocked = isLocked;
        }
    }

    public sealed class ViewPolicyRow
    {
        public ViewPolicy Policy { get; }
        public IReadOnlyList<string>? ViewTypes { get; }
        public bool IsTemplate { get; }
        public bool? IsPerspective { get; }
        public bool? IsLocked { get; }
        public ViewRejection Rejection { get; }

        public ViewPolicyRow(ViewPolicy policy, string[]? viewTypes, bool isTemplate, bool? isPerspective, bool? isLocked, ViewRejection rejection)
        {
            Policy = policy;
            ViewTypes = viewTypes;
            IsTemplate = isTemplate;
            IsPerspective = isPerspective;
            IsLocked = isLocked;
            Rejection = rejection;
        }

        public bool Matches(ViewFacts facts)
        {
            if (IsTemplate != facts.IsTemplate) return false;
            if (IsPerspective.HasValue && IsPerspective.Value != facts.IsPerspective) return false;
            if (IsLocked.HasValue && IsLocked.Value != facts.IsLocked) return false;
            if (ViewTypes is null) return true;
            return ViewTypes.Contains(facts.ViewType);
        }
    }

    [System.CodeDom.Compiler.GeneratedCodeAttribute("ViewEligibilityGen", "1")]
    public static class ViewEligibility
    {
        public const string HitPolicy = "first row in declaration order whose policy and facts match decides; every policy opens with a template row and closes with a catch-all row";

        public static readonly string[] MeasuredVersions = { "2019" };

        public static readonly string[] KnownViewTypes =
        {
            "Undefined", "FloorPlan", "CeilingPlan", "Elevation",
            "ThreeD", "Schedule", "DrawingSheet", "ProjectBrowser",
            "Report", "DraftingView", "Legend", "SystemBrowser",
            "EngineeringPlan", "AreaPlan", "Section", "Detail",
            "CostReport", "LoadsReport", "PresureLossReport", "ColumnSchedule",
            "PanelSchedule", "Walkthrough", "Rendering", "Internal",
        };

        private static readonly ViewPolicyRow[] Rows =
        {
            new ViewPolicyRow(ViewPolicy.TextNote, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.TextNote, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "DrawingSheet", "DraftingView", "EngineeringPlan", "AreaPlan",
                    "Section", "Detail", "PanelSchedule", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.TextNote, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.TextNote, new[] { "Schedule" }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.TextNote, new[] { "ThreeD" }, false, true, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.TextNote, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.DetailCurve, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.DetailCurve, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "DrawingSheet",
                    "DraftingView", "EngineeringPlan", "AreaPlan", "Section",
                    "Detail", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.DetailCurve, new[]
                {
                    "ThreeD", "Schedule", "PanelSchedule",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.DetailCurve, new[] { "ThreeD" }, false, false, true, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.DetailCurve, new[] { "ThreeD" }, false, true, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.DetailCurve, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.FilledRegion, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.FilledRegion, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "DrawingSheet",
                    "DraftingView", "EngineeringPlan", "AreaPlan", "Section",
                    "Detail", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.FilledRegion, new[]
                {
                    "ThreeD", "Schedule", "PanelSchedule",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.FilledRegion, new[] { "ThreeD" }, false, false, true, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.FilledRegion, new[] { "ThreeD" }, false, true, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.FilledRegion, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.Dimension, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.Dimension, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "Schedule", "DrawingSheet", "DraftingView", "EngineeringPlan",
                    "AreaPlan", "Section", "Detail", "PanelSchedule",
                    "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Dimension, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Dimension, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Dimension, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.SpotElevation, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.SpotElevation, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "EngineeringPlan", "AreaPlan",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.SpotElevation, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.SpotElevation, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.SpotElevation, new[]
                {
                    "Schedule", "DrawingSheet", "DraftingView", "Section",
                    "Detail", "PanelSchedule", "Rendering",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.SpotElevation, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.SpotCoordinate, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.SpotCoordinate, new[]
                {
                    "FloorPlan", "CeilingPlan", "ThreeD", "EngineeringPlan",
                    "AreaPlan",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.SpotCoordinate, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.SpotCoordinate, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.SpotCoordinate, new[]
                {
                    "Elevation", "Schedule", "DrawingSheet", "DraftingView",
                    "Section", "Detail", "PanelSchedule", "Rendering",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.SpotCoordinate, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.RoomTag, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.RoomTag, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "Schedule",
                    "DrawingSheet", "DraftingView", "EngineeringPlan", "AreaPlan",
                    "Section", "Detail", "PanelSchedule", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.RoomTag, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.RoomTag, new[] { "ThreeD" }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.RoomTag, new[] { "ThreeD" }, false, true, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.RoomTag, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.Viewport, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.Viewport, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "DraftingView", "EngineeringPlan", "AreaPlan", "Section",
                    "Detail",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Viewport, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Viewport, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Viewport, new[]
                {
                    "Schedule", "PanelSchedule", "Rendering",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.Viewport, new[]
                {
                    "DrawingSheet",
                }, false, false, false, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.Viewport, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.BoundingBox, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.BoundingBox, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "Schedule", "DrawingSheet", "DraftingView", "EngineeringPlan",
                    "AreaPlan", "Section", "Detail", "PanelSchedule",
                    "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.BoundingBox, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.BoundingBox, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.BoundingBox, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.ElementCollector, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.ElementCollector, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "Schedule", "DrawingSheet", "DraftingView", "EngineeringPlan",
                    "AreaPlan", "Section", "Detail", "PanelSchedule",
                    "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ElementCollector, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ElementCollector, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ElementCollector, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.Duplicate, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.Duplicate, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "Schedule", "DraftingView", "EngineeringPlan", "AreaPlan",
                    "Section", "Detail", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Duplicate, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Duplicate, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Duplicate, new[]
                {
                    "DrawingSheet", "PanelSchedule",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.Duplicate, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.ExportImage, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.ExportImage, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "DrawingSheet", "DraftingView", "EngineeringPlan", "AreaPlan",
                    "Section", "Detail", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ExportImage, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ExportImage, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ExportImage, new[]
                {
                    "Schedule", "PanelSchedule",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.ExportImage, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.ElementSnapshot, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.ElementSnapshot, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "DraftingView", "EngineeringPlan", "AreaPlan", "Section",
                    "Detail", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ElementSnapshot, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ElementSnapshot, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ElementSnapshot, new[]
                {
                    "DrawingSheet",
                }, false, false, false, ViewRejection.Product),
            new ViewPolicyRow(ViewPolicy.ElementSnapshot, new[]
                {
                    "Schedule", "PanelSchedule",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.ElementSnapshot, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.Activate, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.Activate, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "Schedule", "DrawingSheet", "DraftingView", "EngineeringPlan",
                    "AreaPlan", "Section", "Detail", "PanelSchedule",
                    "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Activate, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Activate, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.Activate, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.ZoomToFit, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.ZoomToFit, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "DrawingSheet", "DraftingView", "EngineeringPlan", "AreaPlan",
                    "Section", "Detail", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ZoomToFit, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ZoomToFit, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.ZoomToFit, new[]
                {
                    "Schedule", "PanelSchedule",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.ZoomToFit, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.IsolateTemporary, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.IsolateTemporary, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "Schedule", "DrawingSheet", "DraftingView", "EngineeringPlan",
                    "AreaPlan", "Section", "Detail", "PanelSchedule",
                    "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.IsolateTemporary, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.IsolateTemporary, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.IsolateTemporary, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.HideElements, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.HideElements, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "Schedule", "DrawingSheet", "DraftingView", "EngineeringPlan",
                    "AreaPlan", "Section", "Detail", "PanelSchedule",
                    "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.HideElements, new[] { "ThreeD" }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.HideElements, new[] { "ThreeD" }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.HideElements, null, false, null, null, ViewRejection.UnsupportedViewType),
            new ViewPolicyRow(ViewPolicy.DisableTemporaryViewMode, null, true, null, null, ViewRejection.Template),
            new ViewPolicyRow(ViewPolicy.DisableTemporaryViewMode, new[]
                {
                    "FloorPlan", "CeilingPlan", "Elevation", "ThreeD",
                    "DrawingSheet", "DraftingView", "EngineeringPlan", "AreaPlan",
                    "Section", "Detail", "Rendering",
                }, false, false, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.DisableTemporaryViewMode, new[]
                {
                    "ThreeD",
                }, false, false, true, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.DisableTemporaryViewMode, new[]
                {
                    "ThreeD",
                }, false, true, false, ViewRejection.None),
            new ViewPolicyRow(ViewPolicy.DisableTemporaryViewMode, new[]
                {
                    "Schedule", "PanelSchedule",
                }, false, false, false, ViewRejection.Throws),
            new ViewPolicyRow(ViewPolicy.DisableTemporaryViewMode, null, false, null, null, ViewRejection.UnsupportedViewType),
        };

        public static ViewRejection Evaluate(ViewPolicy policy, ViewFacts facts)
        {
            if (facts is null) throw new ArgumentNullException(nameof(facts));
            if (Array.IndexOf(KnownViewTypes, facts.ViewType) < 0) return ViewRejection.UnsupportedViewType;
            if (!Enum.IsDefined(typeof(ViewPolicy), policy)) throw new ArgumentOutOfRangeException(nameof(policy), policy, "Unknown view policy.");
            foreach (var row in Rows)
            {
                if (row.Policy != policy || !row.Matches(facts)) continue;
                return row.Rejection;
            }
            return ViewRejection.UnsupportedViewType;
        }

        public static IReadOnlyList<ViewPolicyRow> PolicyRows(ViewPolicy policy)
        {
            return Rows.Where(r => r.Policy == policy).ToArray();
        }

        public static IReadOnlyList<string> EligibleViewTypes(ViewPolicy policy)
        {
            return KnownViewTypes.Where(v => Evaluate(policy, new ViewFacts(v, false, true, false, false, false)) == ViewRejection.None).ToArray();
        }

        public static string RejectionKind(ViewRejection rejection)
        {
            return rejection switch
            {
                ViewRejection.Template => "template",
                ViewRejection.UnsupportedViewType => "unsupported_view_type",
                ViewRejection.Throws => "throws",
                ViewRejection.Crash => "crash",
                ViewRejection.Product => "product",
                _ => "none"
            };
        }
    }
}
