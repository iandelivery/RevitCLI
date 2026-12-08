using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Handlers;
using RevitCliBridge.Handlers.Mep;
using RevitCliBridge.Units;

namespace RevitCliBridge.Handlers.Electrical
{
    /// <summary>
    /// Creates a tee fitting where a branch cable tray meets a main cable
    /// tray. The main is auto-split by Revit when the same main connector is
    /// passed twice to <c>NewTeeFitting</c> — no manual pre-splitting is
    /// required. The branch must be approximately perpendicular to the main
    /// (within 1°).
    /// </summary>
    public class CreateTeeFittingHandler : DocumentCommandBase
    {
        private static readonly IReadOnlyDictionary<string, string> FieldKinds =
            new Dictionary<string, string>
            {
                ["x"] = UnitKinds.Length,
                ["y"] = UnitKinds.Length,
                ["z"] = UnitKinds.Length
            };

        public override string CommandName => "create_tee_fitting";
        public override string Description => "Creates a tee fitting where a branch cable tray meets a main cable tray";
        public override string Category => "Create";
        public override string[] Aliases => new[] { "tee_fitting" };
        public override bool SupportsDryRun => true;
        public override IReadOnlyDictionary<string, string> ResponseFieldKinds => FieldKinds;

        public override CommandParamSchema[] Parameters => new[]
        {
            new CommandParamSchema { Name = "main_element_id", Type = "int", Required = true, Description = "Main cable tray element ID (will be auto-split at the intersection)" },
            new CommandParamSchema { Name = "branch_element_id", Type = "int", Required = true, Description = "Branch cable tray element ID" },
            new CommandParamSchema { Name = "branch_connector_index", Type = "int", Required = false, Description = "Connector index on the branch (default: auto-closest to intersection)" }
        };

        public override string[] Examples => new[]
        {
            "{ \"command\": \"create_tee_fitting\", \"parameters\": { \"main_element_id\": 12345, \"branch_element_id\": 12346 } }"
        };

        protected override string Execute(UIApplication app, Document doc, Dictionary<string, object> parameters, QueuedCommand cmd)
        {
            var p = TryBind<TeeParams>(cmd, out var error);
            if (p is null) return error!;

            if (p.MainElementId == p.BranchElementId)
                return CommandResponse.Error(cmd.TaskId, "Main and branch element IDs must be different.").ToJson();

            var main = doc.GetElement(ElementIdCompat.FromValue(p.MainElementId)) as CableTray;
            var branch = doc.GetElement(ElementIdCompat.FromValue(p.BranchElementId)) as CableTray;
            if (main is null || branch is null)
                return CommandResponse.Error(cmd.TaskId, "One or both element IDs do not refer to a cable tray.").ToJson();

            var mainCurve = (main.Location as LocationCurve)?.Curve;
            var branchCurve = (branch.Location as LocationCurve)?.Curve;
            if (mainCurve is null || branchCurve is null)
                return CommandResponse.Error(cmd.TaskId, "Cable tray has no location curve.").ToJson();

            var intersection = MepCurveGeometry.ComputeIntersection(mainCurve, branchCurve);
            if (intersection is null)
                return CommandResponse.Error(cmd.TaskId, "Branch cable tray does not intersect the main cable tray.").ToJson();

            var mainConnector = MepCurveGeometry.FindClosestConnector(main, intersection);
            Connector? branchConnector;
            if (p.BranchConnectorIndex.HasValue)
            {
                var list = new List<Connector>();
                foreach (Connector c in branch.ConnectorManager.Connectors)
                    list.Add(c);
                int idx = p.BranchConnectorIndex.Value;
                if (idx < 0 || idx >= list.Count)
                    return CommandResponse.Error(cmd.TaskId, $"branch_connector_index={idx} is out of range (0–{list.Count - 1}).").ToJson();
                branchConnector = list[idx];
            }
            else
            {
                branchConnector = MepCurveGeometry.FindClosestConnector(branch, intersection);
            }

            if (mainConnector is null || branchConnector is null)
                return CommandResponse.Error(cmd.TaskId, "Could not resolve connectors at the intersection point.").ToJson();

            if (mainConnector.Domain != branchConnector.Domain)
                return CommandResponse.Error(cmd.TaskId, "Main and branch connectors are in different domains.").ToJson();

            double angle = MepCurveGeometry.AngleBetweenDegrees(mainConnector, branchConnector);
            var mainDir = mainCurve.GetEndPoint(1).Subtract(mainCurve.GetEndPoint(0)).Normalize();
            var branchDir = branchCurve.GetEndPoint(1).Subtract(branchCurve.GetEndPoint(0)).Normalize();
            double curveDot = Math.Abs(mainDir.DotProduct(branchDir));
            double intersectionAngleDeg = Math.Acos(Math.Min(1.0, curveDot)) * 180.0 / Math.PI;
            if (Math.Abs(intersectionAngleDeg - 90.0) > MepCurveGeometry.PerpendicularityToleranceDeg)
                return CommandResponse.Error(cmd.TaskId,
                    $"Branch is not perpendicular to the main (angle={intersectionAngleDeg:F1}°, required 89°–91°).").ToJson();

            using var tx = new DryRunTransaction(doc, "CLI Create Tee Fitting", cmd.DryRun);
            try
            {
                tx.ConfigureFailureHandling();
                var fitting = doc.Create.NewTeeFitting(mainConnector, mainConnector, branchConnector);
                var fittingId = tx.Commit(() => ElementIdCompat.ValueOf(fitting.Id));

                return CommandResponse.SuccessWithResolvedFailures(cmd.TaskId,
                    new
                    {
                        fitting_id = fittingId,
                        intersection = new
                        {
                            x = intersection.X,
                            y = intersection.Y,
                            z = intersection.Z
                        }
                    },
                    "Tee fitting created successfully.", tx.ResolvedFailures).ToJson();
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex)
            {
                return CommandResponse.Error(cmd.TaskId, $"Revit rejected the tee: {ex.Message}").ToJson();
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
            {
                return CommandResponse.Error(cmd.TaskId, $"Revit could not create the tee: {ex.Message}").ToJson();
            }
        }
    }

    public class TeeParams
    {
        [Param("main_element_id", Required = true)]
        public int MainElementId { get; set; }

        [Param("branch_element_id", Required = true)]
        public int BranchElementId { get; set; }

        [Param("branch_connector_index")]
        public int? BranchConnectorIndex { get; set; }
    }
}
