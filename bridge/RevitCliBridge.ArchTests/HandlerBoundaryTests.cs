using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The two rules that keep the destructive gate honest, read from the
    /// compiled assembly. A handler never calls another handler's
    /// <c>Handle</c> directly, so every write passes the router and its
    /// gate; <c>BatchHandler</c> sends its sub-commands through
    /// <c>CommandRouter.Execute</c>. And every write handler, one without
    /// <c>IReadOnlyCommand</c>, is either <c>IDestructiveCommand</c>, so
    /// the gate asks a person, or listed as safe with its reason. A new
    /// write handler fails the second rule until someone classifies it,
    /// which is the point: unclassified writes are not refused at runtime,
    /// because that would block every new command until classified.
    /// </summary>
    public class HandlerBoundaryTests
    {
        private const string HandlersPrefix = "RevitCliBridge.Handlers";
        private const string BridgeCommand = "RevitCliBridge.Abstractions.IBridgeCommand";
        private const string ReadOnly = "RevitCliBridge.Abstractions.IReadOnlyCommand";
        private const string Destructive = "RevitCliBridge.Abstractions.IDestructiveCommand";

        /// <summary>
        /// The write handlers the gate does not ask about, each with the
        /// reason its write is safe to run unattended.
        /// </summary>
        private static readonly Dictionary<string, string> SafeWrites = new(StringComparer.Ordinal)
        {
            ["RevitCliBridge.Handlers.Views.ApplyViewTemplateHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.DuplicateViewHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.ExportElementSnapshotHandler"] = "writes an export file and may replace a file of the same name; the model is unchanged",
            ["RevitCliBridge.Handlers.Views.ExportViewHandler"] = "writes an export file and may replace a file of the same name; the model is unchanged",
            ["RevitCliBridge.Handlers.Views.MoveViewportHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.OffsetViewportHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.PlaceOnSheetHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.RemoveViewFromSheetHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.SetActiveViewHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.SetSectionBoxHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.TagRoomsHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.ToggleSectionBoxHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Views.ZoomToFitHandler"] = "changes a view or sheet; undo reverses it",
            ["RevitCliBridge.Handlers.Structural.CreateBeamHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Structural.CreateStructuralColumnHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Structural.ModifyBeamHandler"] = "changes one element; undo reverses it",
            ["RevitCliBridge.Handlers.Structural.ModifyStructuralColumnHandler"] = "changes one element; undo reverses it",
            ["RevitCliBridge.Handlers.Piping.CreateCrossFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Piping.CreateElbowFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Piping.CreatePipeHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Piping.CreateTakeoffFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Piping.CreateTeeFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Piping.CreateTransitionFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Piping.CreateUnionFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Piping.ModifyPipeHandler"] = "changes one element; undo reverses it",
            ["RevitCliBridge.Handlers.Parameters.BatchSetParamHandler"] = "writes parameter values; undo reverses it",
            ["RevitCliBridge.Handlers.Parameters.SetParameterByIdHandler"] = "writes parameter values; undo reverses it",
            ["RevitCliBridge.Handlers.Parameters.SetParameterHandler"] = "writes parameter values; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.ClearTemporaryIsolateHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.CopyElementHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.DeleteElementHandler"] = "deletes the element ids the request names; undo restores them",
            ["RevitCliBridge.Handlers.Modification.HideElementsHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.IsolateElementsHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.MirrorElementHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.MoveElementHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.RotateElementHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.SelectElementsHandler"] = "changes the selection only; no model change",
            ["RevitCliBridge.Handlers.Modification.SetOffsetHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Modification.UnhideElementsHandler"] = "changes elements in the model; undo reverses it",
            ["RevitCliBridge.Handlers.Mep.CreateMepFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Mechanical.CreateCrossFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Mechanical.CreateDuctHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Mechanical.CreateElbowFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Mechanical.CreateTakeoffFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Mechanical.CreateTeeFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Mechanical.CreateTransitionFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Mechanical.CreateUnionFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Mechanical.ModifyDuctHandler"] = "changes one element; undo reverses it",
            ["RevitCliBridge.Handlers.General.UndoHandler"] = "reverses one step; Redo restores it",
            ["RevitCliBridge.Handlers.Raw.ExecuteRawHandler"] = "runs arbitrary C# the operator chose to send; unattended raw execution is an operator decision, not a handler property",
            ["RevitCliBridge.Handlers.Electrical.CreateCableTrayHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Electrical.CreateCrossFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Electrical.CreateElbowFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Electrical.CreateTeeFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Electrical.CreateTransitionFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Electrical.CreateUnionFittingHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Electrical.ModifyCableTrayHandler"] = "changes one element; undo reverses it",
            ["RevitCliBridge.Handlers.Documents.DocOpenHandler"] = "opens a document; no model change",
            ["RevitCliBridge.Handlers.Documents.DocSaveHandler"] = "saves the active document to its own file; the save is the change",
            ["RevitCliBridge.Handlers.Documents.DocSyncHandler"] = "synchronizes with the central model; Revit keeps the history and the local file",
            ["RevitCliBridge.Handlers.Creation.CreateDimensionsHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateDoorHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateFamilyInstanceHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateGridHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateRoomHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateSheetHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateViewHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateWallHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateWallsHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Creation.CreateWindowHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Batch.BatchExportHandler"] = "writes export files and may replace a file of the same name; the model is unchanged",
            ["RevitCliBridge.Handlers.Batch.BatchHandler"] = "routes every sub-command through the router, where a destructive sub-command meets the gate",
            ["RevitCliBridge.Handlers.Architecture.SetWallConstraintHandler"] = "changes wall constraints; undo reverses it",
            ["RevitCliBridge.Handlers.Architecture.SetWallsConstraintHandler"] = "changes wall constraints; undo reverses it",
            ["RevitCliBridge.Handlers.Annotation.CreateDetailLinesHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Annotation.CreateFilledRegionHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Annotation.CreateSpotCoordinateHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Annotation.CreateSpotElevationHandler"] = "adds a new element; undo reverses it",
            ["RevitCliBridge.Handlers.Annotation.CreateTextNoteHandler"] = "adds a new element; undo reverses it",

        };

        [Fact]
        public void Handlers_NeverCallAnotherHandlersHandleDirectly()
        {
            var violations = new List<string>();
            using var assembly = Load();
            foreach (var type in HandlerTypes(assembly))
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (var instruction in method.Body.Instructions)
                    {
                        if (instruction.Operand is MethodReference call
                            && call.Name == "Handle"
                            && call.DeclaringType.FullName == BridgeCommand)
                            violations.Add($"{type.FullName}.{method.Name}");
                    }
                }
            }
            Assert.True(violations.Count == 0,
                "A handler calls IBridgeCommand.Handle directly, so the write bypasses the router's gate: "
                + string.Join(", ", violations));
        }

        [Fact]
        public void EveryWriteHandler_IsDestructiveOrListedSafeWithItsReason()
        {
            var unclassified = new List<string>();
            var stale = new List<string>(SafeWrites.Keys);
            using var assembly = Load();
            foreach (var type in HandlerTypes(assembly))
            {
                if (type.IsAbstract || !Implements(type, BridgeCommand)) continue;
                if (Implements(type, ReadOnly)) continue;
                stale.Remove(type.FullName);
                if (Implements(type, Destructive)) continue;
                if (SafeWrites.TryGetValue(type.FullName, out var reason) && reason.Trim().Length > 0) continue;
                unclassified.Add(type.FullName);
            }
            Assert.True(unclassified.Count == 0,
                "Write handlers that are neither IDestructiveCommand nor listed safe with a reason: "
                + string.Join(", ", unclassified));
            Assert.True(stale.Count == 0, "Safe names no handler carries any more: " + string.Join(", ", stale));
        }

        private static AssemblyDefinition Load() =>
            AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));

        private static IEnumerable<TypeDefinition> HandlerTypes(AssemblyDefinition assembly) =>
            AllTypes(assembly.MainModule.Types).Where(type => (type.Namespace ?? string.Empty).StartsWith(HandlersPrefix, StringComparison.Ordinal));

        private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
        {
            foreach (var type in types)
            {
                yield return type;
                foreach (var nested in AllTypes(type.NestedTypes))
                    yield return nested;
            }
        }

        private static bool Implements(TypeDefinition type, string fullName)
        {
            for (TypeDefinition? current = type; current is not null;
                 current = current.BaseType is null ? null : Resolve(current.BaseType))
            {
                if (current.FullName == fullName) return true;
                foreach (var implemented in current.Interfaces)
                {
                    var leaf = implemented.InterfaceType;
                    while (leaf is TypeSpecification specification) leaf = specification.ElementType;
                    if (leaf.FullName == fullName) return true;
                }
            }
            return false;
        }

        private static TypeDefinition? Resolve(TypeReference type)
        {
            try { return type.Resolve(); }
            catch { return null; }
        }
    }
}
