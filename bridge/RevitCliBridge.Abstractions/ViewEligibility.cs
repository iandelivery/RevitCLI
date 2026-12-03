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
    }
}
