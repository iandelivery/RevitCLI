using Autodesk.Revit.DB;
using RevitCliBridge.Abstractions;
using RevitCliBridge.HandlerSupport;
using RevitCliBridge.Units;
using System.Collections.Generic;

namespace RevitCliBridge.Handlers.Views
{
    public class MoveViewportHandler : ViewportMoveHandlerBase
    {
        public override string CommandName => "move_viewport";
        public override string Description => "Sets each viewport's box center to absolute sheet coordinates. Not a relative offset.";
        public override string Category => "Modify";
        public override bool SupportsDryRun => true;
        public override string[] Aliases => new[] { "viewport_move" };
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => CenterFieldKinds;

        protected override string ArrayName => "moves";
        protected override string CoordXName => "x";
        protected override string CoordYName => "y";
        protected override string TransactionName => "CLI Move Viewports";
        protected override string SuccessMessage(int count) => $"Moved {count} viewports.";

        protected override void ApplyTo(Viewport viewport, PlacementItem item)
        {
            viewport.SetBoxCenter(new XYZ(item.X!.Value, item.Y!.Value, 0));
        }

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema
            {
                Name = "moves", Type = "object", Required = true, UnitKind = UnitKinds.Length, Description = "Array of moves",
                Properties = new[]
                {
                    new CommandParamSchema { Name = "viewport_id", Type = "int", Required = true, Description = "Viewport element ID (list with get_sheet_viewports)" },
                    new CommandParamSchema { Name = "x", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Absolute box center X on sheet (request length unit, default mm)" },
                    new CommandParamSchema { Name = "y", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Absolute box center Y on sheet (request length unit, default mm)" }
                }
            }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"move_viewport\", \"parameters\": { \"moves\": [ { \"viewport_id\": 12345, \"x\": 300, \"y\": 200 } ] } }",
            "{ \"command\": \"move_viewport\", \"parameters\": { \"moves\": [ { \"viewport_id\": 12345, \"x\": 300, \"y\": 200 }, { \"viewport_id\": 12346, \"x\": 600, \"y\": 200 } ] } }"
        };
    }
}
