using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge.Handlers.Annotation
{
    public class CreateSpotCoordinateHandler : DocumentCommandBase
    {
        public override string CommandName => "create_spot_coordinate";
        public override ViewPolicy? ViewPolicy => RevitCliBridge.ViewPolicy.SpotCoordinate;
        public override string Description => "Creates a spot coordinate bound to the top face of one element; the face is found by a downward ray from above the element";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => SpotDimensionSupport.FieldKinds;
        public override CommandParamSchema[] Parameters => SpotDimensionSupport.Parameters;

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_spot_coordinate\", \"parameters\": { \"element_id\": 176804, \"view_id\": 312 } }",
            "{ \"command\": \"create_spot_coordinate\", \"parameters\": { \"element_id\": 176804, \"x\": 3000, \"y\": 2000 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            return SpotDimensionSupport.Execute(doc, parameters, cmd, RequiredViewPolicy,
                "CLI Create Spot Coordinate",
                "[DRY-RUN] Spot coordinate validated and rolled back.",
                "Spot coordinate created.",
                (view, reference, origin, bend, end, hasLeader) =>
                    doc.Create.NewSpotCoordinate(view, reference, origin, bend, end, origin, hasLeader),
                (spot, origin, elementId, dryRun) => new
                {
                    spot_id = ElementIdCompat.ValueOf(spot.Id),
                    view_id = ElementIdCompat.ValueOf(spot.OwnerViewId),
                    element_id = elementId,
                    x = origin.X,
                    y = origin.Y,
                    z = origin.Z,
                    value_string = spot.LookupParameter("Single/Upper Value") is { } v ? (v.AsValueString() ?? v.AsString() ?? string.Empty) : string.Empty,
                    lower_value_string = spot.LookupParameter("Lower Value") is { } l ? (l.AsValueString() ?? l.AsString() ?? string.Empty) : string.Empty,
                    leader = spot.LookupParameter("Leader")?.AsInteger() == 1,
                    dry_run = dryRun
                });
        }
    }
}
