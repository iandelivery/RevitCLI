using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace RevitCliBridge.ArchTests
{
    /// <summary>
    /// The #356 geometry boundary, read from the compiled assembly: the
    /// handler base answers Revit's ArgumentsInconsistentException with a
    /// plain error before the router can attach a stack, and every handler
    /// that calls a geometry factory does so inside a try region. A call
    /// outside a try lets the router wrap the exception with error_details,
    /// which is the stack leak the issue names.
    /// </summary>
    public class GeometryCreateBoundaryTests
    {
        private const string Base = "RevitCliBridge.Handlers.BridgeCommandBase";
        private const string Inconsistent = "Autodesk.Revit.Exceptions.ArgumentsInconsistentException";

        private static readonly (string Declaring, string Method)[] Factories =
        {
            ("Autodesk.Revit.DB.Line", "CreateBound"),
            ("Autodesk.Revit.DB.Arc", "Create"),
            ("Autodesk.Revit.DB.Plane", "CreateByThreePoints"),
            ("Autodesk.Revit.DB.Plane", "CreateByNormalAndCross"),
            ("Autodesk.Revit.DB.Plane", "CreateByOriginAndBasis"),
        };

        private static AssemblyDefinition Bridge() => AssemblyDefinition.ReadAssembly(
            Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));

        [Fact]
        public void Base_CatchesArgumentsInconsistentException()
        {
            using var assembly = Bridge();
            var handle = assembly.MainModule.GetType(Base).Methods
                .Single(m => m.Name == "Handle");

            Assert.True(handle.Body.ExceptionHandlers.Any(IsInconsistentCatch),
                "BridgeCommandBase.Handle has no catch for ArgumentsInconsistentException; " +
                "a geometry factory that throws escapes to the router catch, which attaches error_details.");
        }

        // The exception is public in every Revit API this bridge compiles
        // against, so the typed catch is the shape that matches today; the
        // filter branch stays for any future SDK that needs it.
        private static bool IsInconsistentCatch(ExceptionHandler handler)
        {
            if (handler.CatchType?.FullName == Inconsistent)
                return true;
            if (handler.FilterStart == null)
                return false;
            for (var instruction = handler.FilterStart;
                 instruction != null && instruction != handler.HandlerStart;
                 instruction = instruction.Next)
            {
                if (instruction.OpCode == OpCodes.Ldstr
                    && instruction.Operand as string == "ArgumentsInconsistentException")
                    return true;
            }
            return false;
        }

        [Fact]
        public void HandlerGeometryFactories_RunInsideTryRegions()
        {
            using var assembly = Bridge();
            var offenders = new System.Collections.Generic.List<string>();
            var callCount = 0;

            foreach (var type in assembly.MainModule.GetTypes())
            {
                if (type.FullName.StartsWith("RevitCliBridge.Handlers.") == false)
                    continue;
                foreach (var method in type.Methods.Where(m => m.HasBody))
                {
                    foreach (var instruction in method.Body.Instructions)
                    {
                        if (!IsGeometryFactoryCall(instruction))
                            continue;
                        callCount++;
                        if (!InsideCatchRegion(method.Body, instruction))
                            offenders.Add($"{type.Name}.{method.Name} calls {instruction.Operand} outside a try/catch");
                    }
                }
            }

            Assert.True(callCount > 0,
                "the sweep matched no geometry factory calls, so the rule is vacuous");
            Assert.True(offenders.Count == 0,
                "Geometry factory calls outside a try leak a stack through the router catch:\n" +
                string.Join("\n", offenders));
        }

        private static bool IsGeometryFactoryCall(Instruction instruction)
        {
            if (instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt)
                return false;
            if (instruction.Operand is not MethodReference method)
                return false;
            return Factories.Any(f => method.DeclaringType?.FullName == f.Declaring
                                      && method.Name == f.Method);
        }

        // A `using` block compiles to a try/finally, which does not stop the
        // exception from escaping to the router catch. Only a catch region
        // answers it locally; a filtered catch (the type-name filter the
        // internal 2019 exception needs) is recorded as a Filter-typed
        // handler and counts the same.
        private static bool InsideCatchRegion(MethodBody body, Instruction instruction)
        {
            foreach (var handler in body.ExceptionHandlers)
            {
                if (handler.HandlerType != ExceptionHandlerType.Catch
                    && handler.HandlerType != ExceptionHandlerType.Filter)
                    continue;
                if (instruction.Offset >= handler.TryStart.Offset
                    && instruction.Offset < handler.TryEnd.Offset)
                    return true;
            }
            return false;
        }
    }
}
