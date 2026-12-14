using System;
using System.Collections.Generic;

namespace RevitCliBridge
{
    /// <summary>
    /// The failures CliFailurePreprocessor dealt with during one command: the
    /// warnings it deleted, the errors it resolved, and the failures that
    /// warning_policy=rollback rolled a transaction back for. One scope per
    /// thread, because each command runs on the Revit thread. The router
    /// opens a scope around each command and reads the lists afterwards.
    /// </summary>
    public static class WarningCapture
    {
        /// <summary>
        /// One command's captured texts. <see cref="Warnings"/> holds the
        /// deleted warning descriptions, <see cref="ResolvedErrors"/> the
        /// resolved error descriptions, and <see cref="RollbackFailures"/>
        /// the failures recorded under warning_policy=rollback, each with
        /// line breaks collapsed.
        /// </summary>
        public sealed class Scope
        {
            public List<string> Warnings { get; } = new();
            public List<string> ResolvedErrors { get; } = new();
            public List<string> RollbackFailures { get; } = new();
        }

        [ThreadStatic] private static Scope? _current;

        public static Scope? Current => _current;

        public static Scope Open() => _current = new Scope();

        public static void Restore(Scope? previous) => _current = previous;

        public static void Add(string text) => AddTo(_current?.Warnings, text);

        public static void AddResolvedError(string text) => AddTo(_current?.ResolvedErrors, text);

        public static void AddRollbackFailure(string text) => AddTo(_current?.RollbackFailures, text);

        private static void AddTo(List<string>? list, string text) =>
            list?.Add(text.Replace("\r", " ").Replace("\n", " "));
    }
}
