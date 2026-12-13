using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using RevitCliBridge.HandlerSupport;

namespace RevitCliBridge.Handlers.Query
{
    public class SearchElementsHandler : PaginatedQueryHandler<object>, IReadOnlyCommand
    {
        public override string CommandName => "search_elements";
        public override string Description => "Searches elements by category and parameter value with various comparison operators";
        public override string Category => "Query";

        protected override string ItemsProperty => "elements";
        protected override string SuccessMessage(int count) => $"Found {count} elements matching criteria.";

        protected override CommandParamSchema[] BaseParameters => new[]
        {
            new CommandParamSchema { Name = "category", Type = "string", Required = true, Description = "BuiltInCategory enum value (e.g. 'OST_Walls')" },
            new CommandParamSchema { Name = "param_name", Type = "string", Required = true, Description = "Parameter name to search on" },
            new CommandParamSchema { Name = "param_value", Type = "string", Required = false, Description = "Parameter value to compare (not required for 'empty' operator)" },
            new CommandParamSchema { Name = "param_operator", Type = "string", Required = false, Description = "Comparison operator. Numeric parameters (Integer, Double, ElementId) compare numerically when param_value parses as a number; text parameters compare as case-insensitive text.", EnumValues = new[] { "eq", "neq", "contains", "gt", "lt", "empty", "notempty" }, Default = "eq" },
            new CommandParamSchema { Name = "link", Type = "string", Required = false, Description = "Linked document to query: RevitLinkInstance id or exact link name (see get_links). Default: the host document." }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"search_elements\", \"parameters\": { \"category\": \"OST_Walls\", \"param_name\": \"Comments\", \"param_value\": \"Review\", \"param_operator\": \"contains\" } }",
            "{ \"command\": \"search_elements\", \"parameters\": { \"category\": \"OST_Doors\", \"param_name\": \"Mark\", \"param_value\": \"A-1\", \"param_operator\": \"eq\" } }",
            "{ \"command\": \"search_elements\", \"parameters\": { \"category\": \"OST_Walls\", \"param_name\": \"Comments\", \"param_operator\": \"empty\" } }",
            "{ \"command\": \"search_elements\", \"parameters\": { \"category\": \"OST_Walls\", \"param_name\": \"Comments\", \"param_operator\": \"contains\", \"param_value\": \"Review\", \"limit\": 100, \"offset\": 100 } }"
        };

        protected override string? Validate(Dictionary<string, object> parameters)
        {
            string? category = HandlerUtilities.GetStringOrNull(parameters, "category");
            string? paramName = HandlerUtilities.GetStringOrNull(parameters, "param_name");
            string? paramValue = HandlerUtilities.GetStringOrNull(parameters, "param_value");
            string? paramOperator = HandlerUtilities.GetStringOrNull(parameters, "param_operator") ?? "eq";

            if (string.IsNullOrEmpty(category))
                return "Missing 'category' parameter.";

            if (string.IsNullOrEmpty(paramName))
                return "Missing 'param_name' parameter.";

            if (paramValue is null && paramOperator != "empty")
                return "Missing 'param_value' parameter.";

            if (!Enum.TryParse(category, out BuiltInCategory _))
                return $"Invalid category: {category}";

            var linkError = GetElementsHandler.ValidateLinkOrNull(parameters);
            if (linkError is not null)
                return linkError;

            return null;
        }

        protected override void MergeExtraFields(Dictionary<string, object> result,
            IReadOnlyList<object> allRows, Dictionary<string, object> parameters)
        {
            result["category"] = HandlerUtilities.GetStringOrNull(parameters, "category") ?? "";
            result["param_name"] = HandlerUtilities.GetStringOrNull(parameters, "param_name") ?? "";
            result["param_operator"] = HandlerUtilities.GetStringOrNull(parameters, "param_operator") ?? "eq";
            result["param_value"] = (object?)HandlerUtilities.GetStringOrNull(parameters, "param_value") ?? "";
        }

        protected override IEnumerable<object> QuerySource(UIApplication app, Document doc, Dictionary<string, object> parameters)
        {
            string? category = HandlerUtilities.GetStringOrNull(parameters, "category");
            string? paramName = HandlerUtilities.GetStringOrNull(parameters, "param_name");
            string? paramValue = HandlerUtilities.GetStringOrNull(parameters, "param_value");
            string? paramOperator = HandlerUtilities.GetStringOrNull(parameters, "param_operator") ?? "eq";

            var bic = (BuiltInCategory)Enum.Parse(typeof(BuiltInCategory), category);

            var target = HandlerUtilities.TryResolveTargetDocument(doc, parameters, out var linkLabel);
            if (target is null)
                throw new InvalidOperationException($"Linked document not loaded or not found: {linkLabel}");

            var selector = HandlerUtilities.ResolveLinkSelector(
                HandlerUtilities.GetStringOrNull(parameters, "link"));
            var instance = selector is null ? null : GetElementsHandler.FindInstance(doc, selector);

            var collector = new FilteredElementCollector(target)
                .OfCategory(bic)
                .WhereElementIsNotElementType();

            return collector
                .Where(e => MatchesParameter(e, paramName!, paramValue, paramOperator))
                .Select(e => new
                {
                    id = ElementIdCompat.ValueOf(e.Id),
                    name = e.Name,
                    category = e.Category?.Name,
                    class_type = e.GetType().Name,
                    link_id = ElementIdCompat.ValueOf(instance?.Id),
                    link_name = instance?.Name
                })
                .OrderBy(e => e.id)
                .Select(e => (object)e);
        }

        private bool MatchesParameter(Element element, string paramName, string? paramValue, string op)
        {
            var parameter = element.LookupParameter(paramName);
            if (parameter is null)
                return op == "empty";

            var storage = parameter.StorageType;
            string? textValue = storage == StorageType.String ? parameter.AsString() : parameter.AsValueString();
            double? numericValue = null;
            if (storage == StorageType.Integer)
                numericValue = parameter.AsInteger();
            else if (storage == StorageType.Double)
                numericValue = parameter.AsDouble();
            else if (storage == StorageType.ElementId)
                numericValue = ElementIdCompat.ValueOf(parameter.AsElementId());

            switch (op.ToLower())
            {
                case "eq":
                    return ParamMatcher.EqualsTarget(textValue, numericValue, paramValue);

                case "neq":
                    return !ParamMatcher.EqualsTarget(textValue, numericValue, paramValue);

                case "contains":
                    return textValue is not null && textValue.IndexOf(paramValue ?? "", StringComparison.OrdinalIgnoreCase) >= 0;

                case "gt":
                    return ParamMatcher.Compare(textValue, numericValue, paramValue) > 0;

                case "lt":
                    return ParamMatcher.Compare(textValue, numericValue, paramValue) < 0;

                case "empty":
                    return string.IsNullOrEmpty(textValue);

                case "notempty":
                    return !string.IsNullOrEmpty(textValue);

                default:
                    return ParamMatcher.EqualsTarget(textValue, numericValue, paramValue);
            }
        }
    }
}
