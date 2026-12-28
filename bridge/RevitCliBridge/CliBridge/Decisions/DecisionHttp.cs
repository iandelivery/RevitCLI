using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// The body of <c>POST /api/decisions</c>: what is asked and the answers
    /// a person may choose. The task and the run are optional, the time to
    /// live is optional, and an unknown key is refused.
    /// </summary>
    [JsonObject(MissingMemberHandling = MissingMemberHandling.Error)]
    public sealed class DecisionRaiseRequest
    {
        [JsonProperty("kind")]
        public string Kind { get; set; } = string.Empty;

        [JsonProperty("question")]
        public string Question { get; set; } = string.Empty;

        [JsonProperty("options")]
        public List<DecisionOption>? Options { get; set; }

        [JsonProperty("task_id", NullValueHandling = NullValueHandling.Ignore)]
        public string? TaskId { get; set; }

        [JsonProperty("run_id", NullValueHandling = NullValueHandling.Ignore)]
        public string? RunId { get; set; }

        /// <summary>
        /// How long the decision waits for an answer. Null means
        /// <see cref="DecisionRegistry.DefaultTtl"/>.
        /// </summary>
        [JsonProperty("ttl_seconds", NullValueHandling = NullValueHandling.Ignore)]
        public int? TtlSeconds { get; set; }

        [JsonProperty("document_fingerprint", NullValueHandling = NullValueHandling.Ignore)]
        public string? DocumentFingerprint { get; set; }

        /// <summary>
        /// The rejection for a body the bridge refuses, or null. The kind
        /// must be a wire name, the question non-blank, the options at least
        /// one with distinct non-blank ids and labels, the time to live
        /// positive and at most <see cref="MaxTtlSeconds"/>, and a document
        /// fingerprint a SHA-256.
        /// </summary>
        public string? Error()
        {
            if (!DecisionEnums.Parse(Kind, out DecisionKind _))
                return "Invalid request: 'kind' must be dialog, destructive, unknown_outcome or review.";
            if (string.IsNullOrWhiteSpace(Question))
                return "Invalid request: 'question' must not be blank.";
            if (Options is null || Options.Count == 0)
                return "Invalid request: 'options' needs at least one {id, label, destructive} entry.";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var option in Options)
            {
                if (string.IsNullOrWhiteSpace(option.Id) || string.IsNullOrWhiteSpace(option.Label))
                    return "Invalid request: every option needs a non-blank id and label.";
                if (!ids.Add(option.Id))
                    return $"Invalid request: the option id '{option.Id}' is repeated.";
            }
            if (TtlSeconds is <= 0 or > MaxTtlSeconds)
                return $"Invalid request: 'ttl_seconds' must be 1 to {MaxTtlSeconds}.";
            if (DocumentFingerprint is not null && !Models.DocumentFingerprint.IsValid(DocumentFingerprint))
                return "Invalid request: 'document_fingerprint' must be the sha256 of the document's title and path, 64 lowercase hex characters.";
            return null;
        }

        /// <summary>The longest time to live a request may name, in seconds.</summary>
        public const int MaxTtlSeconds = 3600;
    }

    /// <summary>
    /// The body of <c>POST /api/decisions/{id}/decide</c>.
    /// </summary>
    [JsonObject(MissingMemberHandling = MissingMemberHandling.Error)]
    public sealed class DecisionDecideRequest
    {
        [JsonProperty("choice")]
        public string Choice { get; set; } = string.Empty;

        [JsonProperty("note", NullValueHandling = NullValueHandling.Ignore)]
        public string? Note { get; set; }

        /// <summary>
        /// What the answer authorizes afterwards: none, once, or task.
        /// </summary>
        [JsonProperty("grant", NullValueHandling = NullValueHandling.Ignore)]
        public string? Grant { get; set; }

        /// <summary>
        /// Who answers: human (the default) or rule. A rule may choose a
        /// destructive option only under a live task grant.
        /// </summary>
        [JsonProperty("by", NullValueHandling = NullValueHandling.Ignore)]
        public string? By { get; set; }

        /// <summary>
        /// Where the answer comes from: cli (the default) or remote, for
        /// an answer that traveled through a tunnel.
        /// </summary>
        [JsonProperty("channel", NullValueHandling = NullValueHandling.Ignore)]
        public string? Channel { get; set; }

        /// <summary>
        /// The single-use token of the decision, for a caller without the
        /// API key. It may also travel as the bearer of the request.
        /// </summary>
        [JsonProperty("token", NullValueHandling = NullValueHandling.Ignore)]
        public string? Token { get; set; }
    }

    /// <summary>
    /// The HTTP side of a decision, apart from the socket: the status and
    /// the error code of every outcome, the record as the client reads it
    /// and as a stream names it while a person is waited for, and the
    /// parsing of a decide body.
    /// </summary>
    public static class DecisionHttp
    {
        /// <summary>Error code of a write refused while a person is needed.</summary>
        public const string WaitingForUser = "host_waiting_for_user";

        /// <summary>Error code of a task a person declined.</summary>
        public const string DeclinedByHuman = "declined_by_human";

        /// <summary>Error code of a task whose decision expired unanswered.</summary>
        public const string DecisionExpired = "decision_expired";

        /// <summary>Error code of a decide a rule sent for a destructive option without a grant.</summary>
        public const string DestructiveNeedsHuman = "destructive_needs_human";

        /// <summary>
        /// The HTTP status of a decide outcome: 200 decided, 404 unknown
        /// decision, 400 unknown choice, 401 a rejected token, 403 a rule
        /// without a grant, 409 every other refusal.
        /// </summary>
        public static int StatusOf(DecideOutcome outcome) => outcome switch
        {
            DecideOutcome.Decided => 200,
            DecideOutcome.UnknownDecision => 404,
            DecideOutcome.UnknownChoice => 400,
            DecideOutcome.TokenRejected => 401,
            DecideOutcome.DestructiveNeedsHuman => 403,
            _ => 409
        };

        /// <summary>
        /// The error code of a decide outcome, the wire name of the outcome
        /// with a decision prefix.
        /// </summary>
        public static string ErrorCodeOf(DecideOutcome outcome) => outcome switch
        {
            DecideOutcome.Conflict => "decision_conflict",
            DecideOutcome.Expired => "decision_expired",
            DecideOutcome.Cancelled => "decision_cancelled",
            DecideOutcome.UnknownDecision => "decision_not_found",
            DecideOutcome.UnknownChoice => "unknown_choice",
            DecideOutcome.TokenRejected => "token_rejected",
            DecideOutcome.TokenBurned => "token_burned",
            DecideOutcome.DestructiveNeedsHuman => DestructiveNeedsHuman,
            _ => "decide_failed"
        };

        /// <summary>
        /// The record as the client reads it: every wire field but the
        /// token hash and the failure count, which nobody outside the
        /// registry needs.
        /// </summary>
        public static JObject PublicPayload(DecisionRecord record)
        {
            var json = JObject.Parse(record.ToJson());
            json.Remove("token_hash");
            json.Remove("token_failures");
            return json;
        }

        /// <summary>
        /// The JSON of <see cref="PublicPayload"/>, compact.
        /// </summary>
        public static string PublicJson(DecisionRecord record) => PublicPayload(record).ToString(Formatting.None);

        /// <summary>
        /// The decision as a stream names it while a person is waited for:
        /// the id, the kind, the question, the options, the two ends of its
        /// time to live and that time in seconds. No state and no token.
        /// </summary>
        public static JObject Summary(DecisionRecord record) => new()
        {
            ["decision_id"] = record.DecisionId,
            ["kind"] = record.Kind.ToWire(),
            ["question"] = record.Question,
            ["options"] = JArray.FromObject(record.Options),
            ["created_at"] = record.CreatedAt.ToString("o"),
            ["expires_at"] = record.ExpiresAt.ToString("o"),
            ["ttl_seconds"] = (int)(record.ExpiresAt - record.CreatedAt).TotalSeconds
        };

        /// <summary>
        /// <see cref="Summary"/> with the task and the whole seconds elapsed
        /// and left at <paramref name="now"/>, neither below zero, so a
        /// reader never derives the countdown from its own clock.
        /// </summary>
        public static JObject SummaryAt(DecisionRecord record, DateTimeOffset now)
        {
            var summary = Summary(record);
            summary["task_id"] = record.TaskId;
            summary["elapsed_seconds"] = Math.Max(0, (int)(now - record.CreatedAt).TotalSeconds);
            summary["remaining_seconds"] = Math.Max(0, (int)(record.ExpiresAt - now).TotalSeconds);
            return summary;
        }

        /// <summary>
        /// Parses a decide body. A text that is not a JSON object or whose
        /// choice is blank is refused. A null grant means what the chosen
        /// option gives, see <see cref="GrantOf"/>; a grant that is not a
        /// wire name is refused. A null by means human and a null channel
        /// means cli; any other text must be a wire name. A token may come
        /// from the body or from <paramref name="bearer"/>, and the body
        /// wins.
        /// </summary>
        public static (DecisionDecideRequest? Request, string? Token, string? Error) ParseDecide(string body, string? bearer)
        {
            DecisionDecideRequest? request;
            try
            {
                request = JsonConvert.DeserializeObject<DecisionDecideRequest>(body);
            }
            catch (Exception)
            {
                request = null;
            }
            if (request is null || string.IsNullOrWhiteSpace(request.Choice))
                return (null, null, "Request body must carry 'choice': the id of one of the decision's options.");
            if (request.Grant is not null && !DecisionEnums.Parse(request.Grant, out DecisionGrant _))
                return (null, null, "Invalid request: 'grant' must be none, once or task.");
            if (request.By is null) request.By = DecidedBy.Human.ToWire();
            else if (!DecisionEnums.Parse(request.By, out DecidedBy _))
                return (null, null, "Invalid request: 'by' must be human or rule.");
            if (request.Channel is null) request.Channel = Channel.Cli.ToWire();
            else if (!DecisionEnums.Parse(request.Channel, out Channel _))
                return (null, null, "Invalid request: 'channel' must be revit, cli or remote.");
            var token = request.Token;
            if (string.IsNullOrWhiteSpace(token)) token = bearer;
            return (request, string.IsNullOrWhiteSpace(token) ? null : token, null);
        }

        /// <summary>
        /// The grant an answer gives: the body's when it names one, else
        /// what the chosen option gives through
        /// <see cref="DecisionGate.GrantOf"/>: task for allow for this
        /// task, once for allow once, none for everything else, including
        /// a choice that is not an option.
        /// </summary>
        public static DecisionGrant GrantOf(DecisionDecideRequest request, DecisionRecord record)
        {
            if (DecisionEnums.Parse(request.Grant, out DecisionGrant named)) return named;
            var option = record.Options.FirstOrDefault(candidate => candidate.Id == request.Choice);
            return option is null ? DecisionGrant.None : DecisionGate.GrantOf(option);
        }
    }
}
