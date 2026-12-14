using System.Collections.Generic;
using Autodesk.Revit.DB;
using RevitCliBridge.Models;

namespace RevitCliBridge.Handlers
{
    /// <summary>
    /// Handles the failures Revit posts during Transaction operations, so a
    /// command never waits on a modal dialog. Under the default
    /// warning_policy=suppress it deletes every warning, resolves every
    /// error, and collects the description of every resolved error so
    /// handlers can surface it as resolved_failures in the response. Under
    /// warning_policy=rollback it records every failure and asks Revit to
    /// roll the transaction back instead. Every handled failure also goes to
    /// the command's WarningCapture scope, so the router logs it and turns
    /// a rolled-back success into an error.
    /// </summary>
    public class CliFailurePreprocessor : IFailuresPreprocessor
    {
        /// <summary>
        /// Descriptions of the errors this preprocessor resolved. Callers
        /// that want the collection pass their own list through
        /// <c>ConfigureFailureHandling(transaction, list)</c>.
        /// </summary>
        public List<string> ResolvedErrors { get; }

        public CliFailurePreprocessor(List<string>? resolvedErrors = null)
        {
            ResolvedErrors = resolvedErrors ?? new List<string>();
        }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            if (CliBridgeConfigLoader.Config.RollbackOnFailures)
                return RollBack(failuresAccessor);

            bool resolvedError = false;

            foreach (var failure in failuresAccessor.GetFailureMessages())
            {
                var severity = failure.GetSeverity();

                if (severity == FailureSeverity.Warning)
                {
                    WarningCapture.Add(failure.GetDescriptionText());
                    failuresAccessor.DeleteWarning(failure);
                }
                else if (severity == FailureSeverity.Error)
                {
                    ResolvedErrors.Add(failure.GetDescriptionText());
                    WarningCapture.AddResolvedError(failure.GetDescriptionText());
                    failuresAccessor.ResolveFailure(failure);
                    resolvedError = true;
                }
            }

            return resolvedError
                ? FailureProcessingResult.ProceedWithCommit
                : FailureProcessingResult.Continue;
        }

        /// <summary>
        /// The warning_policy=rollback path: records every failure of every
        /// severity and returns ProceedWithRollBack, which ends the
        /// transaction as rolled back when the handler commits. Nothing is
        /// deleted or resolved, because the rollback discards the whole
        /// change. A failure that is not a warning is recorded with its
        /// severity, so an error reads as one in the response. Returns
        /// Continue when there is no failure.
        /// </summary>
        private static FailureProcessingResult RollBack(FailuresAccessor failuresAccessor)
        {
            bool anyFailure = false;

            foreach (var failure in failuresAccessor.GetFailureMessages())
            {
                var text = failure.GetDescriptionText();
                var severity = failure.GetSeverity();
                WarningCapture.AddRollbackFailure(
                    severity == FailureSeverity.Warning ? text : $"{severity}: {text}");
                anyFailure = true;
            }

            return anyFailure
                ? FailureProcessingResult.ProceedWithRollBack
                : FailureProcessingResult.Continue;
        }
    }
}
