using System;
using System.Collections.Generic;
using RevitCliBridge.Abstractions;

namespace RevitCliBridge
{
    public sealed class FinalizedResponse
    {
        public string Json { get; set; } = string.Empty;
        public bool IsError { get; set; }
        public string? Outcome { get; set; }
        public string? Message { get; set; }
    }

    public static class ResponseFinalizer
    {
        internal static long TestParseCount = 0;

        public static FinalizedResponse Run(
            QueuedCommand cmd, string json,
            IReadOnlyDictionary<string, string>? fieldKinds,
            IReadOnlyList<string>? rollbackFailures,
            IReadOnlyList<string>? resolvedErrors)
        {
            throw new NotImplementedException("implemented in the next commit");
        }
    }
}
