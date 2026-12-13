using Autodesk.Revit.DB;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using RevitCliBridge.Units;
using System;
using System.Collections.Generic;

namespace RevitCliBridge.Handlers.Views
{
    public class OffsetViewportHandler : ViewportMoveHandlerBase
    {
        public override string CommandName => "offset_viewport";
        public override string Description => "Moves each viewport by a relative delta from its current box center. No copy is created.";
        public override string Category => "Modify";
        public override bool SupportsDryRun => true;
        public override string[] Aliases => new[] { "viewport_offset" };
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => CenterFieldKinds;

        protected override string ArrayName => "offsets";
        protected override string CoordXName => "dx";
        protected override string CoordYName => "dy";
        protected override string TransactionName => "CLI Offset Viewports";
        protected override string SuccessMessage(int count) => $"Offset {count} viewports.";

        protected override string FailureMessage(Exception ex)
        {
            return $"Failed to offset viewport: {ex.Message}";
        }

        protected override void ApplyTo(Viewport viewport, PlacementItem item)
        {
            viewport.SetBoxCenter(viewport.GetBoxCenter() + new XYZ(item.X!.Value, item.Y!.Value, 0));
        }

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema
            {
                Name = "offsets", Type = "object", Required = true, UnitKind = UnitKinds.Length, Description = "Array of offsets",
                Properties = new[]
                {
                    new CommandParamSchema { Name = "viewport_id", Type = "int", Required = true, Description = "Viewport element ID (list with get_sheet_viewports)" },
                    new CommandParamSchema { Name = "dx", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Delta X from the current box center (request length unit, default mm)" },
                    new CommandParamSchema { Name = "dy", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Delta Y from the current box center (request length unit, default mm)" }
                }
            }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"offset_viewport\", \"parameters\": { \"offsets\": [ { \"viewport_id\": 12345, \"dx\": 50, \"dy\": -25 } ] } }",
            "{ \"command\": \"offset_viewport\", \"parameters\": { \"offsets\": [ { \"viewport_id\": 12345, \"dx\": 50, \"dy\": 0 }, { \"viewport_id\": 12346, \"dx\": -100, \"dy\": 0 } ] } }"
        };
    }
}
