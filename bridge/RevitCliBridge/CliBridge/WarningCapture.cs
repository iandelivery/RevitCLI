using System;
using System.Collections.Generic;

namespace RevitCliBridge
{
    /// <summary>
    /// The warnings that CliFailurePreprocessor deletes during one command.
    /// One list per thread, because each command runs on the Revit thread.
    /// </summary>
    public static class WarningCapture
    {
        [ThreadStatic] private static List<string>? _current;

        public static List<string>? Current => _current;

        public static List<string> Open() => _current = new List<string>();

        public static void Restore(List<string>? previous) => _current = previous;

        public static void Add(string text) =>
            _current?.Add(text.Replace("\r", " ").Replace("\n", " "));
    }
}
