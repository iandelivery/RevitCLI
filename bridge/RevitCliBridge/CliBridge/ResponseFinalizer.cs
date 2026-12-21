using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using RevitCliBridge.Hosting;
using RevitCliBridge.Units;

namespace RevitCliBridge
{
    /// <summary>
    /// The handler-declared response field kinds the finalizer rewrites, read
    /// by <see cref="CommandRouter.Execute"/> without a reference to the
    /// Handlers module, which the module boundaries forbid from Root.
    /// <see cref="Handlers.BridgeCommandBase"/> implements it.
    /// </summary>
    internal interface IResponseFieldKinds
    {
        IReadOnlyDictionary<string, string> ResponseFieldKinds { get; }
    }
    /// <summary>
    /// The one exit of <see cref="CommandRouter.Execute"/>. Stamps, in order,
    /// the rollback rebuild of warning_policy=rollback (in place, keeping
    /// <c>data</c>), <c>resolved_failures</c>, the dry-run mark and the units
    /// echo, each only when its field is absent. Parses the response at most
    /// once, with <see cref="DateParseHandling.None"/> and
    /// <see cref="FloatParseHandling.Decimal"/> so date-like strings and long
    /// decimals keep their spelling, and feeds the classification
    /// (<see cref="FinalizedResponse"/>) from that parse. A result that is
    /// not a JSON object passes through unchanged, logged as
    /// <c>response_not_json</c>; a finalizer exception preserves the response
    /// and is logged as <c>response_finalization_failed</c>. Never turns a
    /// committed success into an error.
    /// </summary>
    public static class ResponseFinalizer
    {
        internal static long TestParseCount = 0;

        private static readonly JsonSerializerSettings LoadSettings = new()
        {
            DateParseHandling = DateParseHandling.None,
            FloatParseHandling = FloatParseHandling.Decimal
        };

        /// <summary>
        /// The single call site is <see cref="CommandRouter.Execute"/>; the
        /// architecture tests pin that. <paramref name="fieldKinds"/> is the
        /// handler's <c>ResponseFieldKinds</c>, <paramref name="rollbackFailures"/>
        /// and <paramref name="resolvedErrors"/> the command's warning capture.
        /// </summary>
        public static FinalizedResponse Run(
            QueuedCommand cmd, string json,
            IReadOnlyDictionary<string, string>? fieldKinds,
            IReadOnlyList<string>? rollbackFailures,
            IReadOnlyList<string>? resolvedErrors)
        {
            if (string.IsNullOrEmpty(json))
                return Classify(json);
            if (NothingDue(cmd, json, fieldKinds, rollbackFailures, resolvedErrors))
                return Classify(json);

            try
            {
                var obj = JsonConvert.DeserializeObject<JObject>(json, LoadSettings)
                    ?? throw new JsonException("response is not a JSON object");
                TestParseCount++;

                ApplyRollback(obj, rollbackFailures);
                ApplyResolvedFailures(obj, resolvedErrors);
                ApplyDryRun(cmd, obj);
                if (fieldKinds is { Count: > 0 } && obj["data"] is JObject data)
                    data.Replace(UnitsJson.RewriteData(data, fieldKinds, kind => UnitFor(cmd, kind)));
                ApplyEcho(cmd, obj);

                return new FinalizedResponse
                {
                    Json = obj.ToString(Formatting.None),
                    IsError = (string?)obj["status"] == "error",
                    Outcome = (string?)obj["outcome"],
                    Message = (string?)obj["message"]
                };
            }
            catch (Exception ex) when (ex is JsonException
                or InvalidCastException
                or (ArgumentException and not ArgumentOutOfRangeException))
            {
                CliLogger.Warn("response_not_json",
                    ("command", cmd.Command), ("task_id", cmd.TaskId), ("error", ex.ToString()));
                return Classify(json);
            }
            catch (Exception ex)
            {
                CliLogger.Warn("response_finalization_failed",
                    ("command", cmd.Command), ("task_id", cmd.TaskId), ("error", ex.ToString()));
                MetricsCollector.RecordFinalizationFailure();
                return Classify(json);
            }
        }

        private static bool NothingDue(
            QueuedCommand cmd, string json,
            IReadOnlyDictionary<string, string>? fieldKinds,
            IReadOnlyList<string>? rollbackFailures,
            IReadOnlyList<string>? resolvedErrors)
        {
            return (rollbackFailures is null || rollbackFailures.Count == 0)
                && (resolvedErrors is null || resolvedErrors.Count == 0)
                && !cmd.DryRun
                && (fieldKinds is null || fieldKinds.Count == 0)
                && json.IndexOf("\"units\"", StringComparison.Ordinal) >= 0;
        }

        private static FinalizedResponse Classify(string json)
        {
            return new FinalizedResponse
            {
                Json = json,
                IsError = CommandResponse.IsError(json),
                Outcome = CommandResponse.OutcomeOf(json),
                Message = CommandResponse.MessageOf(json)
            };
        }

        private static void ApplyRollback(JObject obj, IReadOnlyList<string>? rollbackFailures)
        {
            if (rollbackFailures is null || rollbackFailures.Count == 0)
                return;
            if ((string?)obj["status"] != "success")
                return;

            var texts = rollbackFailures.Distinct().ToList();
            obj["status"] = "error";
            obj["message"] = $"Rolled back by warning_policy=rollback: {texts.Count} warning(s): {string.Join(" | ", texts)}";
            obj["outcome"] = CommandResponse.OutcomeRolledBack;
            obj.Remove("error_details");
            obj.Remove("error_code");
            obj.Remove("rejection");
            obj.Remove("document_mismatch");
            obj.Remove("resolved_failures");
        }

        private static void ApplyResolvedFailures(JObject obj, IReadOnlyList<string>? resolvedErrors)
        {
            if (resolvedErrors is null || resolvedErrors.Count == 0)
                return;
            if ((string?)obj["status"] != "success" || obj["resolved_failures"] is not null)
                return;

            obj["message"] = CommandResponse.ResolvedSuffix((string?)obj["message"] ?? string.Empty, resolvedErrors.Count);
            obj["resolved_failures"] = new JArray(resolvedErrors.Select(text => (JToken)text).ToArray());
        }

        private static void ApplyDryRun(QueuedCommand cmd, JObject obj)
        {
            if (!cmd.DryRun)
                return;
            if ((string?)obj["status"] != "success" && (string?)obj["outcome"] != CommandResponse.OutcomeRolledBack)
                return;

            var data = obj["data"];
            if (data is JObject bag)
            {
                if (bag["dry_run"] is null)
                    bag["dry_run"] = true;
            }
            else if (data is null || data.Type == JTokenType.Null)
            {
                obj["data"] = new JObject { ["dry_run"] = true };
            }
        }

        private static void ApplyEcho(QueuedCommand cmd, JObject obj)
        {
            if (obj["units"] is not null)
                return;

            var echo = new JObject();
            foreach (var pair in cmd.ResolvedUnits ?? UnitContracts.CanonicalUnits)
                echo[pair.Key] = pair.Value;
            obj["units"] = echo;
        }

        private static string UnitFor(QueuedCommand cmd, string kind)
        {
            return cmd.ResolvedUnits is not null && cmd.ResolvedUnits.TryGetValue(kind, out var unit)
                ? unit
                : UnitContracts.CanonicalUnits[kind];
        }
    }

    /// <summary>
    /// The finalizer's product: the response text plus the classification
    /// read from its one parse, so the router's metrics, log and journal
    /// never parse the body a second time.
    /// </summary>
    public sealed class FinalizedResponse
    {
        public string Json { get; set; } = string.Empty;
        public bool IsError { get; set; }
        public string? Outcome { get; set; }
        public string? Message { get; set; }
    }
}
