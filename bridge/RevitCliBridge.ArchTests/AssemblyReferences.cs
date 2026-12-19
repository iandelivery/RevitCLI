using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

namespace RevitCliBridge.ArchTests
{
    internal enum Module
    {
        Root,
        Units,
        HandlerSupport,
        Tasks,
        Transport,
        Discovery,
        Hosting,
        Host,
        Dialogs,
        Decisions,
        Handlers,
        Models,
        Abstractions,
        External
    }

    /// <summary>
    /// Reads RevitCliBridge.dll as metadata with Mono.Cecil and reduces every
    /// type to the modules it references. The assembly is never loaded, so
    /// the Revit-typed types never enter the test host. A module is the
    /// namespace a type lives in: RevitCliBridge itself is the root, each
    /// RevitCliBridge.&lt;Module&gt; namespace is one module, and every
    /// RevitCliBridge.Handlers.* namespace belongs to the handlers.
    /// </summary>
    internal static class AssemblyReferences
    {
        internal sealed class Edge
        {
            public Module From { get; }
            public Module To { get; }
            public string FromType { get; }
            public string ToType { get; }

            public Edge(Module from, Module to, string fromType, string toType)
            {
                From = from;
                To = to;
                FromType = fromType;
                ToType = toType;
            }
        }

        private sealed class Graph
        {
            public IReadOnlyList<Edge> Edges { get; }
            public IReadOnlyList<string> Namespaces { get; }
            public IReadOnlyDictionary<Module, int> TypeCounts { get; }
            public IReadOnlyList<(Module Module, string Name)> TopLevelTypes { get; }

            public Graph(IReadOnlyList<Edge> edges, IReadOnlyList<string> namespaces,
                IReadOnlyDictionary<Module, int> typeCounts, IReadOnlyList<(Module, string)> topLevelTypes)
            {
                Edges = edges;
                Namespaces = namespaces;
                TypeCounts = typeCounts;
                TopLevelTypes = topLevelTypes;
            }
        }

        private static readonly Lazy<Graph> GraphValue = new Lazy<Graph>(Load);

        /// <summary>Every distinct reference from one module to another, ordered by type name.</summary>
        internal static IReadOnlyList<Edge> Edges => GraphValue.Value.Edges;

        /// <summary>Every RevitCliBridge namespace declared in the assembly.</summary>
        internal static IReadOnlyList<string> Namespaces => GraphValue.Value.Namespaces;

        /// <summary>How many types each module declares, nested types included.</summary>
        internal static IReadOnlyDictionary<Module, int> TypeCounts => GraphValue.Value.TypeCounts;

        /// <summary>
        /// Every top-level type with its module, ordered by name. Nested types
        /// count as part of their declaring type.
        /// </summary>
        internal static IReadOnlyList<(Module Module, string Name)> TopLevelTypes => GraphValue.Value.TopLevelTypes;

        /// <summary>The module a namespace belongs to, or External for anything outside RevitCliBridge.</summary>
        internal static Module ModuleOf(string ns)
        {
            if (ns == "RevitCliBridge") return Module.Root;
            if (ns == "RevitCliBridge.Units") return Module.Units;
            if (ns == "RevitCliBridge.HandlerSupport") return Module.HandlerSupport;
            if (ns == "RevitCliBridge.Tasks") return Module.Tasks;
            if (ns == "RevitCliBridge.Transport") return Module.Transport;
            if (ns == "RevitCliBridge.Discovery") return Module.Discovery;
            if (ns == "RevitCliBridge.Hosting") return Module.Hosting;
            if (ns == "RevitCliBridge.Host") return Module.Host;
            if (ns == "RevitCliBridge.Dialogs") return Module.Dialogs;
            if (ns == "RevitCliBridge.Decisions") return Module.Decisions;
            if (ns == "RevitCliBridge.Models") return Module.Models;
            if (IsWithin(ns, "RevitCliBridge.Handlers")) return Module.Handlers;
            if (IsWithin(ns, "RevitCliBridge.Abstractions")) return Module.Abstractions;
            return Module.External;
        }

        private static bool IsWithin(string ns, string prefix)
        {
            return ns == prefix || ns.StartsWith(prefix + ".", StringComparison.Ordinal);
        }

        private static Graph Load()
        {
            var edges = new Dictionary<string, Edge>(StringComparer.Ordinal);
            var namespaces = new SortedSet<string>(StringComparer.Ordinal);
            var typeCounts = new Dictionary<Module, int>();
            var topLevelTypes = new List<(Module, string)>();

            using (var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "RevitCliBridge.dll")))
            {
                foreach (var type in AllTypes(assembly.MainModule.Types))
                {
                    var module = ModuleOf(NamespaceOf(type));
                    typeCounts[module] = typeCounts.TryGetValue(module, out var count) ? count + 1 : 1;

                    if (type.DeclaringType is null)
                        topLevelTypes.Add((module, Name(type)));

                    var ns = NamespaceOf(type);
                    if (ns.StartsWith("RevitCliBridge", StringComparison.Ordinal))
                        namespaces.Add(ns);

                    Collect(type, edges);
                }
            }

            var orderedEdges = edges.Values
                .OrderBy(e => e.FromType, StringComparer.Ordinal)
                .ThenBy(e => e.ToType, StringComparer.Ordinal)
                .ToList();
            var orderedTypes = topLevelTypes
                .OrderBy(t => t.Item2, StringComparer.Ordinal)
                .ToList();
            return new Graph(orderedEdges, namespaces.ToList(), typeCounts, orderedTypes);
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

        private static void Collect(TypeDefinition type, Dictionary<string, Edge> edges)
        {
            var from = ModuleOf(NamespaceOf(type));
            foreach (var reference in ReferencedTypes(type))
            {
                foreach (var leaf in Leaves(reference))
                {
                    var to = ModuleOf(NamespaceOf(leaf));
                    if (to == Module.External || to == from)
                        continue;

                    var edge = new Edge(from, to, Name(type), Name(leaf));
                    var key = edge.FromType + " -> " + edge.ToType;
                    if (!edges.ContainsKey(key))
                        edges[key] = edge;
                }
            }
        }

        private static IEnumerable<TypeReference> ReferencedTypes(TypeDefinition type)
        {
            yield return type.BaseType;

            foreach (var implemented in type.Interfaces)
                yield return implemented.InterfaceType;

            foreach (var attribute in type.CustomAttributes)
                foreach (var referenced in TypesInAttribute(attribute))
                    yield return referenced;

            foreach (var generic in type.GenericParameters)
                foreach (var constraint in generic.Constraints)
                    yield return constraint.ConstraintType;

            foreach (var field in type.Fields)
            {
                yield return field.FieldType;
                foreach (var attribute in field.CustomAttributes)
                    foreach (var referenced in TypesInAttribute(attribute))
                        yield return referenced;
            }

            foreach (var property in type.Properties)
            {
                yield return property.PropertyType;
                foreach (var attribute in property.CustomAttributes)
                    foreach (var referenced in TypesInAttribute(attribute))
                        yield return referenced;
            }

            foreach (var @event in type.Events)
                yield return @event.EventType;

            foreach (var method in type.Methods)
            {
                yield return method.ReturnType;

                foreach (var parameter in method.Parameters)
                {
                    yield return parameter.ParameterType;
                    foreach (var attribute in parameter.CustomAttributes)
                        foreach (var referenced in TypesInAttribute(attribute))
                            yield return referenced;
                }

                foreach (var attribute in method.CustomAttributes)
                    foreach (var referenced in TypesInAttribute(attribute))
                        yield return referenced;

                foreach (var overridden in method.Overrides)
                {
                    yield return overridden.DeclaringType;
                    yield return overridden.ReturnType;
                    foreach (var parameter in overridden.Parameters)
                        yield return parameter.ParameterType;
                }

                foreach (var generic in method.GenericParameters)
                    foreach (var constraint in generic.Constraints)
                        yield return constraint.ConstraintType;

                if (!method.HasBody)
                    continue;

                foreach (var instruction in method.Body.Instructions)
                    foreach (var referenced in TypesInOperand(instruction.Operand))
                        yield return referenced;
            }
        }

        private static IEnumerable<TypeReference> TypesInAttribute(CustomAttribute attribute)
        {
            yield return attribute.AttributeType;
        }

        private static IEnumerable<TypeReference> TypesInOperand(object? operand)
        {
            switch (operand)
            {
                case TypeReference type:
                    yield return type;
                    break;
                case MethodReference method:
                    yield return method.DeclaringType;
                    yield return method.ReturnType;
                    foreach (var parameter in method.Parameters)
                        yield return parameter.ParameterType;
                    break;
                case FieldReference field:
                    yield return field.DeclaringType;
                    yield return field.FieldType;
                    break;
            }
        }

        private static IEnumerable<TypeReference> Leaves(TypeReference? type)
        {
            switch (type)
            {
                case GenericInstanceType generic:
                    foreach (var argument in generic.GenericArguments)
                        foreach (var leaf in Leaves(argument))
                            yield return leaf;
                    break;
                case TypeSpecification specification:
                    foreach (var leaf in Leaves(specification.ElementType))
                        yield return leaf;
                    break;
                case GenericParameter:
                    break;
                case TypeReference concrete:
                    yield return concrete;
                    break;
            }
        }

        private static string NamespaceOf(TypeReference type)
        {
            var top = type;
            while (top.DeclaringType is not null)
                top = top.DeclaringType;
            return top.Namespace ?? string.Empty;
        }

        private static string Name(TypeReference type)
        {
            return type.FullName.Replace('/', '.');
        }
    }
}
