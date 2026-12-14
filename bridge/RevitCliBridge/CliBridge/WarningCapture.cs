using System;
using System.Collections.Generic;

namespace RevitCliBridge
{
    /// <summary>
    /// The failures CliFailurePreprocessor removes during one command: the
    /// warnings it deletes and the errors it resolves. One scope per thread,
    /// because each command runs on the Revit thread. The router opens a
    /// scope around each command and reads both lists afterwards.
    /// </summary>
    public static class WarningCapture
    {
        /// <summary>
        /// One command's captured texts. <see cref="Warnings"/> holds the
        /// deleted warning descriptions and <see cref="ResolvedErrors"/> the
        /// resolved error descriptions, each with line breaks collapsed.
        /// </summary>
        public sealed class Scope
        {
            public List<string> Warnings { get; } = new();
            public List<string> ResolvedErrors { get; } = new();
        }

        [ThreadStatic] private static Scope? _current;

        public static Scope? Current => _current;

        public static Scope Open() => _current = new Scope();

        public static void Restore(Scope? previous) => _current = previous;

        public static void Add(string text) => AddTo(_current?.Warnings, text);

        public static void AddResolvedError(string text) => AddTo(_current?.ResolvedErrors, text);

        private static void AddTo(List<string>? list, string text) =>
            list?.Add(text.Replace("\r", " ").Replace("\n", " "));
    }
}
