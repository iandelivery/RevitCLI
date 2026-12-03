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
                    return ViewRejection.None;
            }
        }

        /// <summary>
        /// The subset of <paramref name="viewTypeNames"/> that <paramref name="policy"/>
        /// admits, in order. Each name is judged by <see cref="Evaluate"/> as a printable,
        /// non-template, orthographic view of that type, so the list is the guard's verdict,
        /// not a second description of it. CanBePrinted and IsPerspective still apply to
        /// the actual view at run time.
        /// </summary>
        public static string[] EligibleViewTypes(ViewPolicy policy, IEnumerable<string> viewTypeNames)
        {
            return viewTypeNames
                .Where(name => Evaluate(policy, IdealFacts(name)) == ViewRejection.None)
                .ToArray();
        }

        private static ViewFacts IdealFacts(string viewType)
        {
            return new ViewFacts(viewType, false, true, viewType == SheetViewType, false);
        }
    }
}
