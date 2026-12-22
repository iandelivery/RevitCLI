using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Handlers.Parameters;
using RevitCliBridge.HandlerSupport;
using RevitCliBridge.Units;

namespace RevitCliBridge.Handlers.Annotation
{
    public class CreateTextNoteHandler : DocumentCommandBase, IViewPolicyCommand
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["x"] = UnitKinds.Length,
                ["y"] = UnitKinds.Length,
                ["z"] = UnitKinds.Length,
                ["width"] = UnitKinds.Length,
                ["height"] = UnitKinds.Length
            };

        public override string CommandName => "create_text_note";
        public override string Description => "Creates a text note in a view or on a sheet, with optional paper width, text type, alignment, rotation, and leader";
        public override string Category => "Create";
        public override bool SupportsDryRun => true;
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;
        public ViewPolicy ViewPolicy => ViewPolicy.Annotation2DWithSheet;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "text", Type = "string", Required = true, Description = "Note text" },
            new CommandParamSchema { Name = "x", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Note origin X in model space, or on the sheet when view_id is a sheet (request length unit, default mm)" },
            new CommandParamSchema { Name = "y", Type = "double", Required = true, UnitKind = UnitKinds.Length, Description = "Note origin Y (request length unit, default mm)" },
            new CommandParamSchema { Name = "z", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Origin Z for section and elevation views (request length unit, default mm)", Default = 0 },
            new CommandParamSchema { Name = "view_id", Type = "int", Required = false, Description = "View or ViewSheet element ID (defaults to active view)" },
            new CommandParamSchema { Name = "width", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Paper width (request length unit, default mm); wraps the text. Omit for one unwrapped line" },
            new CommandParamSchema { Name = "type_id", Type = "int", Required = false, Description = "TextNoteType element ID (defaults to the document default text type)" },
            new CommandParamSchema { Name = "rotation", Type = "double", Required = false, UnitKind = UnitKinds.Angle, Description = "Rotation counter-clockwise (request angle unit, default deg)", Default = 0 },
            new CommandParamSchema { Name = "horizontal_alignment", Type = "string", Required = false, EnumValues = ParameterEnums.HorizontalAlignment, Description = "Horizontal text alignment (default left)" },
            new CommandParamSchema { Name = "vertical_alignment", Type = "string", Required = false, EnumValues = ParameterEnums.VerticalAlignment, Description = "Vertical text alignment (default top)" },
            new CommandParamSchema { Name = "leader", Type = "string", Required = false, EnumValues = new[] { "none", "straight", "arc" }, Description = "Leader shape (default none)" },
            new CommandParamSchema { Name = "leader_side", Type = "string", Required = false, EnumValues = new[] { "left", "right" }, Description = "Side the leader attaches to (default right)" },
            new CommandParamSchema { Name = "leader_end_x", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader end X, required when leader is not none (request length unit, default mm)" },
            new CommandParamSchema { Name = "leader_end_y", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader end Y, required when leader is not none (request length unit, default mm)" },
            new CommandParamSchema { Name = "leader_end_z", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader end Z (request length unit, default mm)", Default = 0 },
            new CommandParamSchema { Name = "elbow_x", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader elbow X, straight leaders only (request length unit, default mm)" },
            new CommandParamSchema { Name = "elbow_y", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader elbow Y, straight leaders only (request length unit, default mm)" },
            new CommandParamSchema { Name = "elbow_z", Type = "double", Required = false, UnitKind = UnitKinds.Length, Description = "Leader elbow Z, straight leaders only (request length unit, default mm)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_text_note\", \"parameters\": { \"text\": \"Kitchen note\", \"x\": 3000, \"y\": 2000 } }",
            "{ \"command\": \"create_text_note\", \"parameters\": { \"text\": \"Wide note\", \"x\": 3000, \"y\": 4000, \"width\": 300 } }",
            "{ \"command\": \"create_text_note\", \"parameters\": { \"text\": \"Tagged\", \"x\": 3000, \"y\": 5000, \"leader\": \"straight\", \"leader_end_x\": 2500, \"leader_end_y\": 4500 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var p = TryBind<CreateTextNoteParams>(cmd, out var error);
            if (p is null) return error!;

            if (string.IsNullOrWhiteSpace(p.Text))
                return CommandResponse.Error(cmd.TaskId, "text must be a non-empty string.").ToJson();

            if (!HandlerUtilities.TryResolveView(doc, parameters, ViewPolicy, out var view, out var rejection, out var failure))
                return HandlerUtilities.ViewRejected(cmd, ViewPolicy, rejection, view, failure,
                    () => $"Text notes cannot be placed in view '{view!.Name}' ({view.ViewType}).").ToJson();

            ElementId typeId;
            if (p.TypeId is int typeIdValue)
            {
                var typeElement = doc.GetElement(ElementIdCompat.FromValue(typeIdValue));
                if (!(typeElement is TextNoteType))
                    return CommandResponse.Error(cmd.TaskId, $"Element {typeIdValue} is not a text type.").ToJson();
                typeId = typeElement.Id;
            }
            else
            {
                typeId = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
            }

            double? widthFt = null;
            if (p.Width is double requestedFt)
            {
                var minFt = TextElement.GetMinimumAllowedWidth(doc, typeId);
                var maxFt = TextElement.GetMaximumAllowedWidth(doc, typeId);
                if (requestedFt < minFt || requestedFt > maxFt)
                {
                    var unit = ParameterUnits.UnitFor(cmd.ResolvedUnits, UnitKinds.Length);
                    return CommandResponse.Error(cmd.TaskId,
                        $"width {UnitContracts.FromInternal(UnitKinds.Length, unit, requestedFt)} {unit} is outside the allowed range {UnitContracts.FromInternal(UnitKinds.Length, unit, minFt)} to {UnitContracts.FromInternal(UnitKinds.Length, unit, maxFt)} {unit} for text type '{doc.GetElement(typeId).Name}'.").ToJson();
                }
                widthFt = requestedFt;
            }

            bool hasLeader = !string.IsNullOrWhiteSpace(p.Leader) &&
                !string.Equals(p.Leader, "none", StringComparison.OrdinalIgnoreCase);
            if (hasLeader && (!p.LeaderEndX.HasValue || !p.LeaderEndY.HasValue))
                return CommandResponse.Error(cmd.TaskId,
                    "leader_end_x and leader_end_y are required when leader is not none.").ToJson();

            var options = new TextNoteOptions(typeId)
            {
                HorizontalAlignment = MapHorizontalAlignment(p.HorizontalAlignment),
                VerticalAlignment = MapVerticalAlignment(p.VerticalAlignment),
                Rotation = p.Rotation,
                KeepRotatedTextReadable = true
            };

            var origin = new XYZ(p.X, p.Y, p.Z ?? 0);

            TextNote note;

            List<string> resolvedFailures;

            using (var t = new DryRunTransaction(doc, "CLI Create Text Note", cmd.DryRun))
            {
                t.ConfigureFailureHandling();

                try
                {
                    note = widthFt.HasValue
                        ? TextNote.Create(doc, view!.Id, origin, widthFt.Value, p.Text, options)
                        : TextNote.Create(doc, view!.Id, origin, p.Text, options);

                    if (hasLeader)
                    {
                        var leader = note.AddLeader(MapLeaderType(p.Leader!, p.LeaderSide));
                        leader.End = new XYZ(p.LeaderEndX!.Value, p.LeaderEndY!.Value, p.LeaderEndZ ?? 0);
                        if (p.ElbowX.HasValue && p.ElbowY.HasValue && string.Equals(p.Leader, "straight", StringComparison.OrdinalIgnoreCase))
                            leader.Elbow = new XYZ(p.ElbowX.Value, p.ElbowY.Value, p.ElbowZ ?? 0);
                    }
                }
                catch (Exception ex)
                {
                    return CommandResponse.Error(cmd.TaskId, $"Failed to create text note: {ex.Message}").ToJson();
                }

                var result = t.Commit(() => new
                {
                    text_note_id = ElementIdCompat.ValueOf(note.Id),
                    view_id = ElementIdCompat.ValueOf(view.Id),
                    owner_view_id = ElementIdCompat.ValueOf(note.OwnerViewId),
                    text = note.Text,
                    x = note.Coord.X,
                    y = note.Coord.Y,
                    z = note.Coord.Z,
                    width = note.Width,
                    height = note.Height,
                    leader_count = note.LeaderCount,
                    dry_run = t.IsDryRun
                });

                resolvedFailures = t.ResolvedFailures;

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId, result,
                    t.Describe("[DRY-RUN] Text note validated and rolled back.",
                               "Text note created."), resolvedFailures).ToJson();
            }
        }

        private static HorizontalTextAlignment MapHorizontalAlignment(string? value)
        {
            switch (value?.ToLowerInvariant())
            {
                case null:
                case "left": return HorizontalTextAlignment.Left;
                case "center": return HorizontalTextAlignment.Center;
                case "right": return HorizontalTextAlignment.Right;
                default: throw ParameterReader.NotOneOf("horizontal_alignment", ParameterEnums.HorizontalAlignment);
            }
        }

        private static VerticalTextAlignment MapVerticalAlignment(string? value)
        {
            switch (value?.ToLowerInvariant())
            {
                case null:
                case "top": return VerticalTextAlignment.Top;
                case "middle": return VerticalTextAlignment.Middle;
                case "bottom": return VerticalTextAlignment.Bottom;
                default: throw ParameterReader.NotOneOf("vertical_alignment", ParameterEnums.VerticalAlignment);
            }
        }

        private static TextNoteLeaderTypes MapLeaderType(string leader, string? side)
        {
            bool left = string.Equals(side, "left", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(leader, "arc", StringComparison.OrdinalIgnoreCase))
                return left ? TextNoteLeaderTypes.TNLT_ARC_L : TextNoteLeaderTypes.TNLT_ARC_R;
            return left ? TextNoteLeaderTypes.TNLT_STRAIGHT_L : TextNoteLeaderTypes.TNLT_STRAIGHT_R;
        }
    }

    public class CreateTextNoteParams
    {
        [Param("text", Required = true)]
        public string Text { get; set; } = string.Empty;

        [Param("x", Required = true)]
        public double X { get; set; }

        [Param("y", Required = true)]
        public double Y { get; set; }

        [Param("z")]
        public double? Z { get; set; }

        [Param("width")]
        public double? Width { get; set; }

        [Param("type_id")]
        public int? TypeId { get; set; }

        [Param("rotation")]
        public double Rotation { get; set; }

        [Param("horizontal_alignment")]
        public string? HorizontalAlignment { get; set; }

        [Param("vertical_alignment")]
        public string? VerticalAlignment { get; set; }

        [Param("leader")]
        public string? Leader { get; set; }

        [Param("leader_side")]
        public string? LeaderSide { get; set; }

        [Param("leader_end_x")]
        public double? LeaderEndX { get; set; }

        [Param("leader_end_y")]
        public double? LeaderEndY { get; set; }

        [Param("leader_end_z")]
        public double? LeaderEndZ { get; set; }

        [Param("elbow_x")]
        public double? ElbowX { get; set; }

        [Param("elbow_y")]
        public double? ElbowY { get; set; }

        [Param("elbow_z")]
        public double? ElbowZ { get; set; }
    }
}
