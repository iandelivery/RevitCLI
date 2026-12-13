using Newtonsoft.Json;
using System;

namespace RevitCliBridge.Abstractions
{
    /// <summary>
    /// Builds the response for an execute_raw dry run. The handler compiles
    /// the script (Revit-coupled) and hands the outcome here, so the
    /// response decision stays Revit-free and unit-testable.
    /// </summary>
    public static class ExecuteRawDryRun
    {
        /// <summary>
        /// Builds the dry-run response JSON. A non-null
        /// <paramref name="compileErrors"/> answers the compilation failure.
        /// Otherwise a closed document answers the same error a real run
        /// gives, and an open document answers success with the code length.
        /// The code is never executed on a dry run.
        /// </summary>
        public static string Response(string taskId, string language, int codeLength,
            string? compileErrors, bool hasActiveDocument)
        {
            if (compileErrors is not null)
                return CommandResponse.Error(taskId, $"C# compilation failed:\n{compileErrors}").ToJson();
            if (!hasActiveDocument)
                return CommandResponse.Error(taskId, "Active document not found.").ToJson();
            return CommandResponse.Success(taskId, new
            {
                dry_run = true,
                language,
                code_length = codeLength,
                message = "[DRY-RUN] Code compiled without errors. Nothing was executed."
            }).ToJson();
        }
    }
}
