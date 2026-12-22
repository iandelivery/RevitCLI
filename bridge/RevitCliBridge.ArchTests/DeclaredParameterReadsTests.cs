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
    /// The parameter-read rule, read from the compiled assembly so it holds
    /// in CI without Revit. The Go client rejects a flag the command's
    /// schema does not declare before it sends anything, so a key a handler
    /// reads without declaring is a switch no CLI caller can reach (#242,
    /// #247). Every concrete handler declares each key it reads from its
    /// <c>parameters</c> dictionary: in its own methods and the base classes
    /// under <c>BridgeCommandBase</c>, through a helper it hands the
    /// dictionary to, and through the <c>[Param]</c> names of a POCO bound
    /// with <c>TryBind</c>. The keys of an object parameter's items, such as
    /// <c>viewport_id</c> inside a <c>moves</c> item, are not reads. A key a
    /// handler computes at run time fails the rule as well, because the
    /// schema cannot be checked against it.
    /// </summary>
    public class DeclaredParameterReadsTests
    {
        private const string CommandBase = "RevitCliBridge.Handlers.BridgeCommandBase";
        private const string BridgeCommand = "RevitCliBridge.Abstractions.IBridgeCommand";
        private const string SchemaType = "RevitCliBridge.Abstractions.CommandParamSchema";
        private const string ParamAttribute = "RevitCliBridge.Abstractions.ParamAttribute";
        private const string QueuedCommandType = "RevitCliBridge.Abstractions.QueuedCommand";
        private const string HandlerUtilitiesType = "RevitCliBridge.Handlers.HandlerUtilities";
        private const string DictionaryType = "System.Collections.Generic.Dictionary`2";

        /// <summary>
        /// The keys <c>PaginatedQueryHandler.Parameters</c> adds to every
        /// paged command. <c>PagedResultBuilder.PagingParameters</c> builds
        /// them in the Abstractions assembly, which this test's output
        /// folder does not carry, so their names are written out here.
        /// </summary>
        private static readonly string[] PagingParameters = { "limit", "offset" };

        [Fact]
        public void EveryKeyAHandlerReads_IsDeclaredInItsSchema()
        {
            var sweep = Sweep(Load());
            var violations = sweep.Handlers.SelectMany(Undeclared).ToList();

            Assert.True(violations.Count == 0,
                "A handler reads a key its Parameters schema does not declare, so the client rejects the flag " +
                "with `unknown parameter` before the bridge sees it. Declare the key or drop the read:" +
                Environment.NewLine + string.Join(Environment.NewLine, violations));
        }

        [Fact]
        public void Sweep_ReachesEveryConcreteHandlerAndItsReadSites()
        {
            var sweep = Sweep(Load());
            var counted = $"The sweep found {sweep.Handlers.Count} handlers and {sweep.ReadSites} read sites. " +
                "It found 112 and 223 when this rule was written, so a much smaller count means it stopped seeing handlers or reads.";

            Assert.True(sweep.Handlers.Count >= 100, counted);
            Assert.True(sweep.ReadSites >= 200, counted);
        }

        [Fact]
        public void Undeclared_NamesEachReadOutsideTheSchemaAndNothingElse()
        {
            var declared = new HashSet<string>(StringComparer.Ordinal) { "count" };

            var violating = new HandlerReads
            {
                Command = "undo",
                Declared = declared,
                Read = new HashSet<string>(StringComparer.Ordinal) { "steps", "count" },
                Computed = new List<string> { "Execute reads a key it computes at run time" },
                SchemaUnreadable = true
            };
            var clean = new HandlerReads { Command = "undo", Declared = declared, Read = new HashSet<string>(StringComparer.Ordinal) { "count" } };

            Assert.Equal(
                new[] { "undo reads 'steps'", "undo: Execute reads a key it computes at run time", "undo declares a schema entry the sweep could not read" },
                Undeclared(violating).ToList());
            Assert.Empty(Undeclared(clean));
        }

        internal sealed class HandlerReads
        {
            public string Type = string.Empty;
            public string Command = string.Empty;
            public HashSet<string> Declared = new(StringComparer.Ordinal);
            public HashSet<string> Read = new(StringComparer.Ordinal);
            public List<string> Computed = new();
            public bool SchemaUnreadable;
        }

        internal sealed class SweepResult
        {
            public List<HandlerReads> Handlers = new();
            public HashSet<(string Method, string Key)> Sites = new();
            public int ReadSites => Sites.Count;
        }

        private enum Kind { None, Parameters, Literal, SchemaList, SchemaElement }

        private struct Slot
        {
            public Kind Kind;
            public string Text;
            public HashSet<string> Names;

            public static readonly Slot None = new Slot { Kind = Kind.None };
            public static Slot Parameters() => new Slot { Kind = Kind.Parameters };
            public static Slot Literal(string text) => new Slot { Kind = Kind.Literal, Text = text };
            public static Slot List() => new Slot { Kind = Kind.SchemaList, Names = new HashSet<string>(StringComparer.Ordinal) };
            public static Slot Element() => new Slot { Kind = Kind.SchemaElement, Names = new HashSet<string>(StringComparer.Ordinal) };
        }

        private sealed class Analysis
        {
            public readonly SweepResult Result = new();
            public readonly HashSet<(MethodDefinition, int)> Visited = new();
            public readonly Queue<(MethodDefinition, int)> Queue = new();
            public readonly HashSet<MethodDefinition> SchemaInFlight = new();
            public readonly Dictionary<string, TypeDefinition?> Types = new(StringComparer.Ordinal);
            public readonly Dictionary<string, MethodDefinition?> Methods = new(StringComparer.Ordinal);
            public string AssemblyName = string.Empty;
            public HandlerReads Current = new();
            public List<TypeDefinition> Hierarchy = new();
        }

        internal static AssemblyDefinition Load() =>
            AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll"));

        internal static SweepResult Sweep(AssemblyDefinition assembly)
        {
            var analysis = new Analysis { AssemblyName = assembly.Name.Name };
            var handlers = AllTypes(assembly.MainModule.Types)
                .Where(t => !t.IsAbstract && Implements(t, BridgeCommand, analysis))
                .ToList();

            foreach (var handler in handlers)
                analysis.Result.Handlers.Add(ReadsOf(analysis, handler));

            return analysis.Result;
        }

        private static IEnumerable<string> Undeclared(HandlerReads handler)
        {
            foreach (var key in handler.Read.OrderBy(k => k, StringComparer.Ordinal).Where(k => !handler.Declared.Contains(k)))
                yield return $"{handler.Command} reads '{key}'";
            foreach (var computed in handler.Computed)
                yield return $"{handler.Command}: {computed}";
            if (handler.SchemaUnreadable)
                yield return $"{handler.Command} declares a schema entry the sweep could not read";
        }

        private static HandlerReads ReadsOf(Analysis analysis, TypeDefinition handler)
        {
            var reads = new HandlerReads();
            analysis.Hierarchy = Hierarchy(handler, analysis);
            reads.Type = handler.FullName;
            reads.Command = CommandName(analysis.Hierarchy, handler);

            analysis.Current = new HandlerReads();
            analysis.Visited.Clear();
            analysis.Queue.Clear();
            analysis.SchemaInFlight.Clear();
            foreach (var type in analysis.Hierarchy.TakeWhile(t => t.FullName != CommandBase).SelectMany(WithNested))
                foreach (var method in type.Methods.Where(m => m.HasBody))
                    analysis.Queue.Enqueue((method, SeedMask(method)));

            while (analysis.Queue.Count > 0)
            {
                var (method, mask) = analysis.Queue.Dequeue();
                if (analysis.Visited.Add((method, mask)))
                    Simulate(method, mask, analysis);
            }

            reads.Read = analysis.Current.Read;
            reads.Computed = analysis.Current.Computed;
            (reads.Declared, reads.SchemaUnreadable) = DeclaredNames(analysis);
            return reads;
        }

        private static (HashSet<string> Names, bool Unreadable) DeclaredNames(Analysis analysis)
        {
            var getter = ResolveVirtual(analysis.Hierarchy, "get_Parameters");
            if (getter is null || !getter.HasBody)
                return (new HashSet<string>(StringComparer.Ordinal), true);

            var returned = Simulate(getter, 0, analysis);
            return returned.Kind == Kind.SchemaList
                ? (returned.Names, false)
                : (new HashSet<string>(StringComparer.Ordinal), true);
        }

        private static Slot Simulate(MethodDefinition method, int mask, Analysis analysis)
        {
            var stack = new Stack<Slot>();
            var locals = new Slot[method.Body.Variables.Count];
            Slot returned = Slot.None;

            foreach (var instruction in method.Body.Instructions)
            {
                switch (instruction.OpCode.Code)
                {
                    case Code.Ldarg_0:
                    case Code.Ldarg_1:
                    case Code.Ldarg_2:
                    case Code.Ldarg_3:
                    case Code.Ldarg:
                    case Code.Ldarg_S:
                    case Code.Ldarga:
                    case Code.Ldarga_S:
                        stack.Push(SlotOfArgument(method, mask, ArgumentIndex(method, instruction)));
                        break;
                    case Code.Ldloc_0:
                    case Code.Ldloc_1:
                    case Code.Ldloc_2:
                    case Code.Ldloc_3:
                    case Code.Ldloc:
                    case Code.Ldloc_S:
                    case Code.Ldloca:
                    case Code.Ldloca_S:
                        stack.Push(locals[LocalIndex(instruction)]);
                        break;
                    case Code.Stloc_0:
                    case Code.Stloc_1:
                    case Code.Stloc_2:
                    case Code.Stloc_3:
                    case Code.Stloc:
                    case Code.Stloc_S:
                        locals[LocalIndex(instruction)] = Pop(stack);
                        break;
                    case Code.Ldstr:
                        stack.Push(Slot.Literal((string)instruction.Operand));
                        break;
                    case Code.Dup:
                    {
                        var top = Pop(stack);
                        stack.Push(top);
                        stack.Push(top);
                        break;
                    }
                    case Code.Pop:
                        Pop(stack);
                        break;
                    case Code.Isinst:
                    case Code.Castclass:
                    case Code.Unbox_Any:
                        stack.Push(Pop(stack));
                        break;
                    case Code.Ldfld:
                    {
                        var field = (FieldReference)instruction.Operand;
                        Pop(stack);
                        stack.Push(field.Name == "parameters" && IsParametersDictionary(field.FieldType) ? Slot.Parameters() : Slot.None);
                        break;
                    }
                    case Code.Newarr when TypeKey((TypeReference)instruction.Operand) == SchemaType:
                        Pop(stack);
                        stack.Push(Slot.List());
                        break;
                    case Code.Stelem_Ref:
                    case Code.Stelem_Any:
                    case Code.Ldelem_Ref:
                    case Code.Ldelem_Any:
                        MoveElement(instruction, stack);
                        break;
                    case Code.Call:
                    case Code.Callvirt:
                    case Code.Newobj:
                        HandleCall(instruction, method, analysis, stack);
                        break;
                    case Code.Ret:
                        returned = stack.Count > 0 ? Pop(stack) : Slot.None;
                        stack.Clear();
                        break;
                    case Code.Leave:
                    case Code.Leave_S:
                    case Code.Endfinally:
                    case Code.Throw:
                    case Code.Rethrow:
                        stack.Clear();
                        break;
                    default:
                        ApplyStackBehaviour(instruction.OpCode, stack);
                        break;
                }
            }

            return returned;
        }

        private static void MoveElement(Instruction instruction, Stack<Slot> stack)
        {
            var storing = instruction.OpCode.Code is Code.Stelem_Ref or Code.Stelem_Any;
            var value = storing ? Pop(stack) : Slot.None;
            Pop(stack);
            var array = Pop(stack);

            if (array.Kind != Kind.SchemaList)
            {
                if (!storing)
                    stack.Push(Slot.None);
                return;
            }

            if (storing)
            {
                if (value.Kind == Kind.SchemaElement)
                    array.Names.UnionWith(value.Names);
                return;
            }

            var any = Slot.Element();
            any.Names.UnionWith(array.Names);
            stack.Push(any);
        }

        private static void HandleCall(Instruction instruction, MethodDefinition caller, Analysis analysis, Stack<Slot> stack)
        {
            var reference = instruction.Operand as MethodReference;
            if (reference is null)
            {
                stack.Push(Slot.None);
                return;
            }

            var generic = reference as GenericInstanceMethod;
            var target = generic?.ElementMethod ?? reference;
            var declaring = TypeKey(target.DeclaringType);
            var isConstructor = instruction.OpCode.Code == Code.Newobj;

            if (!isConstructor && declaring == SchemaType && target.Name.StartsWith("set_", StringComparison.Ordinal))
            {
                var value = Pop(stack);
                var element = Pop(stack);
                if (target.Name == "set_Name" && element.Kind == Kind.SchemaElement && value.Kind == Kind.Literal)
                    element.Names.Add(value.Text);
                return;
            }

            var args = new Slot[target.Parameters.Count];
            for (var i = args.Length - 1; i >= 0; i--)
                args[i] = Pop(stack);
            var receiver = target.HasThis && !isConstructor ? Pop(stack) : Slot.None;

            if (isConstructor && declaring == SchemaType)
            {
                stack.Push(Slot.Element());
                return;
            }

            if (IsBind(declaring, target.Name))
            {
                foreach (var name in BoundNames(generic?.GenericArguments[0] ?? target.ReturnType, analysis))
                    analysis.Current.Read.Add(name);
                stack.Push(Slot.None);
                return;
            }

            var accessor = declaring == HandlerUtilitiesType && target.Name.EndsWith("OrNull", StringComparison.Ordinal);
            if (accessor || IsParametersDictionary(target.DeclaringType) && target.Name is "TryGetValue" or "ContainsKey" or "get_Item")
            {
                RecordRead(caller, accessor ? Argument(args, 0) : receiver, accessor ? Argument(args, 1) : Argument(args, 0), target.Name, analysis);
                stack.Push(Slot.None);
                return;
            }

            if (declaring == QueuedCommandType && target.Name == "get_Parameters"
                || isConstructor && IsParametersDictionary(target.DeclaringType) && args.Length == 0)
            {
                stack.Push(Slot.Parameters());
                return;
            }

            if (IsConstantGetter(target, instruction.OpCode.Code, analysis, out var constant))
            {
                stack.Push(Slot.Literal(constant));
                return;
            }

            if (IsSchemaArray(ReturnTypeOf(generic, target)))
            {
                stack.Push(SchemaSource(target, instruction.OpCode.Code, analysis));
                return;
            }

            var callee = ResolveMethod(target, analysis);
            if (callee is not null && callee.HasBody)
            {
                var calleeMask = 0;
                for (var i = 0; i < args.Length; i++)
                    if (args[i].Kind == Kind.Parameters)
                        calleeMask |= 1 << i;
                if (calleeMask != 0)
                    analysis.Queue.Enqueue((callee, calleeMask));
            }

            if (isConstructor || target.ReturnType.FullName != "System.Void")
                stack.Push(Slot.None);
        }

        private static void RecordRead(MethodDefinition caller, Slot dictionary, Slot key, string through, Analysis analysis)
        {
            if (dictionary.Kind != Kind.Parameters)
                return;
            if (key.Kind != Kind.Literal)
            {
                analysis.Current.Computed.Add($"{caller.DeclaringType.Name}.{caller.Name} reads a key it computes at run time through {through}");
                return;
            }

            analysis.Current.Read.Add(key.Text);
            analysis.Result.Sites.Add((caller.FullName, key.Text));
        }

        private static Slot SchemaSource(MethodReference target, Code code, Analysis analysis)
        {
            var declaring = TypeKey(target.DeclaringType);
            if (declaring is "System.Array" or "System.Linq.Enumerable" && target.Name == "Empty")
                return Slot.List();
            if (declaring == "RevitCliBridge.Abstractions.PagedResultBuilder" && target.Name == "PagingParameters")
            {
                var paging = Slot.List();
                paging.Names.UnionWith(PagingParameters);
                return paging;
            }

            var definition = ResolveMethod(target, analysis);
            if (code == Code.Callvirt && analysis.Hierarchy.Any(t => t.FullName == declaring))
                definition = ResolveVirtual(analysis.Hierarchy, target.Name) ?? definition;
            if (definition is null || !definition.HasBody || !analysis.SchemaInFlight.Add(definition))
                return Slot.List();

            var returned = Simulate(definition, 0, analysis);
            analysis.SchemaInFlight.Remove(definition);
            return returned.Kind == Kind.SchemaList ? returned : Slot.List();
        }

        private static Slot Argument(Slot[] args, int index) => index < args.Length ? args[index] : Slot.None;

        private static TypeReference ReturnTypeOf(GenericInstanceMethod? generic, MethodReference target)
        {
            var type = target.ReturnType;
            if (generic is null || type is not ArrayType array || array.ElementType is not GenericParameter parameter || parameter.Position >= generic.GenericArguments.Count)
                return type;
            return new ArrayType(generic.GenericArguments[parameter.Position]);
        }

        private static void ApplyStackBehaviour(OpCode opCode, Stack<Slot> stack)
        {
            var pops = opCode.StackBehaviourPop.ToString().Split('_').Count(IsOperand);
            var pushes = opCode.StackBehaviourPush.ToString().Split('_').Count(IsOperand);

            for (var i = 0; i < pops; i++)
                Pop(stack);
            for (var i = 0; i < pushes; i++)
                stack.Push(Slot.None);
        }

        private static bool IsOperand(string behaviour) =>
            behaviour != "Pop0" && behaviour != "Push0"
            && (behaviour.StartsWith("Pop", StringComparison.Ordinal) || behaviour.StartsWith("Push", StringComparison.Ordinal));

        private static Slot Pop(Stack<Slot> stack) => stack.Count > 0 ? stack.Pop() : Slot.None;

        private static Slot SlotOfArgument(MethodDefinition method, int mask, int index)
        {
            return index >= 0 && index < method.Parameters.Count && (mask & (1 << index)) != 0
                ? Slot.Parameters()
                : Slot.None;
        }

        private static int ArgumentIndex(MethodDefinition method, Instruction instruction) =>
            instruction.OpCode.Code is Code.Ldarg or Code.Ldarg_S or Code.Ldarga or Code.Ldarga_S
                ? ((ParameterDefinition)instruction.Operand).Index
                : instruction.OpCode.Code - Code.Ldarg_0 - (method.HasThis ? 1 : 0);

        private static int LocalIndex(Instruction instruction) =>
            instruction.OpCode.Code switch
            {
                Code.Ldloc_0 or Code.Stloc_0 => 0,
                Code.Ldloc_1 or Code.Stloc_1 => 1,
                Code.Ldloc_2 or Code.Stloc_2 => 2,
                Code.Ldloc_3 or Code.Stloc_3 => 3,
                _ => ((VariableDefinition)instruction.Operand).Index
            };

        private static int SeedMask(MethodDefinition method)
        {
            var mask = 0;
            for (var i = 0; i < method.Parameters.Count; i++)
                if (method.Parameters[i].Name == "parameters" && IsParametersDictionary(method.Parameters[i].ParameterType))
                    mask |= 1 << i;
            return mask;
        }

        private static bool IsBind(string declaring, string name) =>
            declaring == CommandBase && name == "TryBind" || declaring == "RevitCliBridge.Abstractions.ParameterBinder" && name == "Bind";

        private static IEnumerable<string> BoundNames(TypeReference poco, Analysis analysis)
        {
            for (var current = ResolveType(poco, analysis); current is not null; current = ResolveType(current.BaseType, analysis))
            {
                foreach (var property in current.Properties)
                {
                    var attribute = property.CustomAttributes.FirstOrDefault(a => TypeKey(a.AttributeType) == ParamAttribute);
                    if (attribute is null)
                        continue;
                    var name = attribute.ConstructorArguments.Count > 0 ? attribute.ConstructorArguments[0].Value as string : null;
                    yield return name is { Length: > 0 } ? name : SnakeCase(property.Name);
                }
            }
        }

        private static string SnakeCase(string name)
        {
            var text = string.Empty;
            for (var i = 0; i < name.Length; i++)
                text += i > 0 && char.IsUpper(name[i]) ? "_" + char.ToLowerInvariant(name[i]) : char.ToLowerInvariant(name[i]).ToString();
            return text;
        }

        private static bool IsConstantGetter(MethodReference target, Code code, Analysis analysis, out string constant)
        {
            constant = string.Empty;
            if (target.Parameters.Count != 0 || target.ReturnType.FullName != "System.String")
                return false;

            var definition = ResolveMethod(target, analysis);
            if (code == Code.Callvirt && analysis.Hierarchy.Any(t => t.FullName == TypeKey(target.DeclaringType)))
                definition = ResolveVirtual(analysis.Hierarchy, target.Name) ?? definition;
            if (definition is null || !definition.HasBody)
                return false;

            constant = ConstantString(definition) ?? string.Empty;
            return constant.Length > 0;
        }

        private static string? ConstantString(MethodDefinition method)
        {
            if (!method.HasBody)
                return null;
            var instructions = method.Body.Instructions.Where(i => i.OpCode != OpCodes.Nop).ToList();
            return instructions.Count == 2 && instructions[0].OpCode == OpCodes.Ldstr && instructions[1].OpCode == OpCodes.Ret
                ? (string)instructions[0].Operand
                : null;
        }

        private static bool IsSchemaArray(TypeReference type) =>
            type is ArrayType array && TypeKey(array.ElementType) == SchemaType;

        private static bool IsParametersDictionary(TypeReference type) =>
            type is GenericInstanceType generic
            && TypeKey(generic) == DictionaryType
            && generic.GenericArguments.Count == 2
            && generic.GenericArguments[0].FullName == "System.String"
            && generic.GenericArguments[1].FullName == "System.Object";

        private static string CommandName(List<TypeDefinition> hierarchy, TypeDefinition handler)
        {
            var getter = ResolveVirtual(hierarchy, "get_CommandName");
            return getter is null ? handler.Name : ConstantString(getter) ?? handler.Name;
        }

        private static IEnumerable<TypeDefinition> WithNested(TypeDefinition type)
        {
            yield return type;
            foreach (var nested in type.NestedTypes.SelectMany(WithNested))
                yield return nested;
        }

        private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
        {
            foreach (var type in types)
            {
                yield return type;
                foreach (var nested in AllTypes(type.NestedTypes))
                    yield return nested;
            }
        }

        private static List<TypeDefinition> Hierarchy(TypeDefinition type, Analysis analysis)
        {
            var chain = new List<TypeDefinition>();
            for (var current = type; current is not null; current = ResolveType(current.BaseType, analysis))
                chain.Add(current);
            return chain;
        }

        private static MethodDefinition? ResolveVirtual(List<TypeDefinition> hierarchy, string name) =>
            hierarchy.SelectMany(t => t.Methods).FirstOrDefault(m => m.Name == name && !m.HasParameters);

        private static TypeDefinition? ResolveType(TypeReference? reference, Analysis analysis)
        {
            if (reference is null || !IsLocal(reference, analysis))
                return null;
            var key = TypeKey(reference);
            if (analysis.Types.TryGetValue(key, out var cached))
                return cached;
            var definition = SafeResolve(reference);
            analysis.Types[key] = definition;
            return definition;
        }

        private static MethodDefinition? ResolveMethod(MethodReference reference, Analysis analysis)
        {
            if (!IsLocal(reference.DeclaringType, analysis))
                return null;
            var key = TypeKey(reference.DeclaringType) + "::" + reference.Name + "/" + reference.Parameters.Count;
            if (analysis.Methods.TryGetValue(key, out var cached))
                return cached;
            var definition = reference is MethodDefinition method ? method : SafeResolve(reference);
            analysis.Methods[key] = definition;
            return definition;
        }

        private static TypeDefinition? SafeResolve(TypeReference reference)
        {
            try { return reference.Resolve(); }
            catch { return null; }
        }

        private static MethodDefinition? SafeResolve(MethodReference reference)
        {
            try { return reference.Resolve(); }
            catch { return null; }
        }

        private static bool IsLocal(TypeReference type, Analysis analysis)
        {
            var scope = (type as GenericInstanceType)?.ElementType ?? type;
            return scope is TypeDefinition || scope.Scope is ModuleDefinition
                || scope.Scope is AssemblyNameReference name && name.Name == analysis.AssemblyName;
        }

        private static string TypeKey(TypeReference type) =>
            (type as GenericInstanceType)?.ElementType.FullName ?? type.FullName ?? string.Empty;

        private static bool Implements(TypeDefinition type, string interfaceName, Analysis analysis)
        {
            foreach (var current in Hierarchy(type, analysis))
            {
                if (current.FullName == interfaceName)
                    return true;
                foreach (var implemented in current.Interfaces)
                {
                    var leaf = implemented.InterfaceType;
                    while (leaf is TypeSpecification specification)
                        leaf = specification.ElementType;
                    if (leaf.FullName == interfaceName)
                        return true;
                }
            }
            return false;
        }
    }
}
