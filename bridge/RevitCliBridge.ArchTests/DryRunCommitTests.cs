using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// Dry-run rollback rule, written against the compiled assembly so it
    /// holds in CI without Revit. DryRunTransaction.Commit() rolls back under
    /// --dry-run, so a handler that reads the model after the parameterless
    /// commit returns an exception or the reverted state instead of the
    /// preview. Handlers pin the few reads of pre-existing elements that are
    /// safe.
    /// </summary>
    public class DryRunCommitTests
    {
        private const string DryRunTransactionType = "RevitCliBridge.Handlers.DryRunTransaction";
        private const string RevitDbNamespace = "Autodesk.Revit.DB";

        private static readonly (string Type, string Reason)[] PinnedSafe =
        {
            ("RevitCliBridge.Handlers.Architecture.SetWallConstraintHandler", "result holds request ids only"),
            ("RevitCliBridge.Handlers.Architecture.SetWallsConstraintHandler", "result holds request ids only"),
            ("RevitCliBridge.Handlers.Creation.CreateWallsHandler", "ids captured inside the loop, before the commit"),
            ("RevitCliBridge.Handlers.Modification.CopyElementHandler", "new ids come from CopyElement's pre-commit return value"),
            ("RevitCliBridge.Handlers.Modification.DeleteElementHandler", "result holds the request id only"),
            ("RevitCliBridge.Handlers.Modification.HideElementsHandler", "reads the view, which the transaction did not create"),
            ("RevitCliBridge.Handlers.Modification.IsolateElementsHandler", "reads the view, which the transaction did not create"),
            ("RevitCliBridge.Handlers.Modification.MirrorElementHandler", "result holds request values only"),
            ("RevitCliBridge.Handlers.Modification.RotateElementHandler", "result holds request values only"),
            ("RevitCliBridge.Handlers.Modification.SetOffsetHandler", "echoes request values and offsets read before the commit"),
            ("RevitCliBridge.Handlers.Parameters.BatchSetParamHandler", "results collected before the commit"),
            ("RevitCliBridge.Handlers.Parameters.SetParameterByIdHandler", "result holds request values only"),
            ("RevitCliBridge.Handlers.Parameters.SetParameterHandler", "result holds request values only"),
            ("RevitCliBridge.Handlers.Structural.CreateBeamHandler", "snapshot taken before the commit"),
            ("RevitCliBridge.Handlers.Structural.CreateStructuralColumnHandler", "snapshot taken before the commit"),
            ("RevitCliBridge.Handlers.Views.ApplyViewTemplateHandler", "results collected before the commit"),
            ("RevitCliBridge.Handlers.Views.DuplicateViewHandler", "name and id captured before the commit, activation skipped under dry-run"),
            ("RevitCliBridge.Handlers.Views.PlaceOnSheetHandler", "placed list built before the commit"),
            ("RevitCliBridge.Handlers.Views.RemoveViewFromSheetHandler", "results collected before the commit"),
            ("RevitCliBridge.Handlers.Views.SetSectionBoxHandler", "echoes the bounds the request asked for"),
            ("RevitCliBridge.Handlers.Views.TagRoomsHandler", "results collected inside the loop, before the commit"),
            ("RevitCliBridge.Handlers.Views.ToggleSectionBoxHandler", "reads the view, which the transaction did not create"),
        };

        [Fact]
        public void DryRunHandlers_DoNotReadTheModelAfterCommit()
        {
            var violations = new List<string>();

            foreach (var method in HandlerMethodsWithBareCommit())
            {
                var pin = Array.Find(PinnedSafe, p => IsOrIsNestedIn(method.DeclaringType.FullName, p.Type));
                if (pin.Type is not null)
                {
                    continue;
                }

                var offending = InstructionsAfterCommit(method.Body)
                    .Where(ReadsTheModel)
                    .Select(i => i.ToString())
                    .FirstOrDefault();

                if (offending is not null)
                {
                    violations.Add($"{method.DeclaringType.FullName}.{method.Name} reads the model after Commit(): {offending}");
                }
            }

            Assert.True(violations.Count == 0,
                "Handlers call DryRunTransaction.Commit() and then read the model. Under --dry-run the " +
                "commit rolls back, so the read throws InvalidObjectException or returns the reverted state. " +
                "Build the result with Commit(resultSnapshot) instead:" +
                Environment.NewLine + string.Join(Environment.NewLine, violations));
        }

        [Fact]
        public void DryRunPins_StillNameRealHandlers()
        {
            var pinned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var method in HandlerMethodsWithBareCommit())
            {
                var pin = Array.Find(PinnedSafe, p => IsOrIsNestedIn(method.DeclaringType.FullName, p.Type));
                if (pin.Type is not null)
                {
                    pinned.Add(pin.Type);
                }
            }

            var stale = PinnedSafe.Select(p => p.Type).Where(t => !pinned.Contains(t)).ToList();

            Assert.True(stale.Count == 0,
                "Pinned handlers that no longer call the parameterless Commit() (remove the pin):" +
                Environment.NewLine + string.Join(Environment.NewLine, stale));
        }

        private static IReadOnlyList<MethodDefinition> HandlerMethodsWithBareCommit()
        {
            using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));
            return AllMethods(assembly.MainModule.Types)
                .Where(m => m.Body is not null && IndexOfParameterlessCommit(m.Body) >= 0)
                .ToList();
        }

        private static IEnumerable<MethodDefinition> AllMethods(IEnumerable<TypeDefinition> types)
        {
            foreach (var type in types)
            {
                foreach (var method in type.Methods)
                {
                    yield return method;
                }

                foreach (var method in AllMethods(type.NestedTypes))
                {
                    yield return method;
                }
            }
        }

        private static int IndexOfParameterlessCommit(MethodBody body)
        {
            for (var i = 0; i < body.Instructions.Count; i++)
            {
                if (body.Instructions[i].Operand is MethodReference call &&
                    call.Name == "Commit" &&
                    call.DeclaringType.FullName == DryRunTransactionType &&
                    call.Parameters.Count == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        private static IEnumerable<Instruction> InstructionsAfterCommit(MethodBody body)
        {
            return body.Instructions.Skip(IndexOfParameterlessCommit(body) + 1);
        }

        private static bool ReadsTheModel(Instruction instruction)
        {
            if (!(instruction.Operand is MethodReference call))
            {
                return false;
            }

            var owner = call.DeclaringType.FullName;
            if (owner.StartsWith(RevitDbNamespace, StringComparison.Ordinal))
            {
                return true;
            }

            return call.Name.StartsWith("Snapshot", StringComparison.Ordinal) ||
                   call.Name == "GetElementLocation" ||
                   call.Name == "GetBoxCenter";
        }

        private static bool IsOrIsNestedIn(string type, string outer)
        {
            return type == outer ||
                   type.StartsWith(outer + "/", StringComparison.Ordinal) ||
                   type.StartsWith(outer + ".", StringComparison.Ordinal);
        }
    }
}
