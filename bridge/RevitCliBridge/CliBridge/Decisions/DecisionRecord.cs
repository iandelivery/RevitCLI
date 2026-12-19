using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// Why a person is needed: a dialog the bridge will not answer, a
    /// destructive operation, an unknown outcome, or a change to review.
    /// </summary>
    public enum DecisionKind
    {
        Dialog,
        Destructive,
        UnknownOutcome,
        Review
    }

    /// <summary>
    /// Where a decision stands. <see cref="Pending"/> is the only state a
    /// person can still answer; the other three are final.
    /// </summary>
    public enum DecisionState
    {
        Pending,
        Decided,
        Expired,
        Cancelled
    }

    /// <summary>
    /// Who answered: a person, or a rule acting for the bridge.
    /// </summary>
    public enum DecidedBy
    {
        Human,
        Rule
    }

    /// <summary>
    /// Where the answer came from.
    /// </summary>
    public enum Channel
    {
        Revit,
        Cli,
        Remote
    }

    /// <summary>
    /// What an answer authorizes afterwards. <see cref="None"/> authorizes
    /// nothing, <see cref="Once"/> covers the one operation the decision is
    /// about, and <see cref="Task"/> lets a rule answer a destructive
    /// decision of the same task and document for five minutes. There is no
    /// grant that lasts longer.
    /// </summary>
    public enum DecisionGrant
    {
        None,
        Once,
        Task
    }

    /// <summary>
    /// What the caller does with the answer.
    /// </summary>
    public enum FollowUp
    {
        Accept,
        Rollback,
        Retry
    }

    /// <summary>
    /// The wire names of the decision enumerations.
    /// </summary>
    public static class DecisionEnums
    {
        /// <summary>The name the client reads on the wire.</summary>
        public static string ToWire(this DecisionKind kind) => kind switch
        {
            DecisionKind.Dialog => "dialog",
            DecisionKind.Destructive => "destructive",
            DecisionKind.UnknownOutcome => "unknown_outcome",
            DecisionKind.Review => "review",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        };

        /// <summary>
        /// Parses a wire name exactly as written. Returns false, with
        /// <paramref name="kind"/> set to its default, for any other text.
        /// </summary>
        public static bool Parse(string? text, out DecisionKind kind)
        {
            switch (text)
            {
                case "dialog": kind = DecisionKind.Dialog; return true;
                case "destructive": kind = DecisionKind.Destructive; return true;
                case "unknown_outcome": kind = DecisionKind.UnknownOutcome; return true;
                case "review": kind = DecisionKind.Review; return true;
                default: kind = default; return false;
            }
        }

        /// <summary>The name the client reads on the wire.</summary>
        public static string ToWire(this DecisionState state) => state switch
        {
            DecisionState.Pending => "pending",
            DecisionState.Decided => "decided",
            DecisionState.Expired => "expired",
            DecisionState.Cancelled => "cancelled",
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
        };

        /// <summary>
        /// Parses a wire name exactly as written. Returns false, with
        /// <paramref name="state"/> set to its default, for any other text.
        /// </summary>
        public static bool Parse(string? text, out DecisionState state)
        {
            switch (text)
            {
                case "pending": state = DecisionState.Pending; return true;
                case "decided": state = DecisionState.Decided; return true;
                case "expired": state = DecisionState.Expired; return true;
                case "cancelled": state = DecisionState.Cancelled; return true;
                default: state = default; return false;
            }
        }

        /// <summary>The name the client reads on the wire.</summary>
        public static string ToWire(this DecidedBy by) => by switch
        {
            DecidedBy.Human => "human",
            DecidedBy.Rule => "rule",
            _ => throw new ArgumentOutOfRangeException(nameof(by), by, null)
        };

        /// <summary>
        /// Parses a wire name exactly as written. Returns false, with
        /// <paramref name="by"/> set to its default, for any other text.
        /// </summary>
        public static bool Parse(string? text, out DecidedBy by)
        {
            switch (text)
            {
                case "human": by = DecidedBy.Human; return true;
                case "rule": by = DecidedBy.Rule; return true;
                default: by = default; return false;
            }
        }

        /// <summary>The name the client reads on the wire.</summary>
        public static string ToWire(this Channel channel) => channel switch
        {
            Channel.Revit => "revit",
            Channel.Cli => "cli",
            Channel.Remote => "remote",
            _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, null)
        };

        /// <summary>
        /// Parses a wire name exactly as written. Returns false, with
        /// <paramref name="channel"/> set to its default, for any other text.
        /// </summary>
        public static bool Parse(string? text, out Channel channel)
        {
            switch (text)
            {
                case "revit": channel = Channel.Revit; return true;
                case "cli": channel = Channel.Cli; return true;
                case "remote": channel = Channel.Remote; return true;
                default: channel = default; return false;
            }
        }

        /// <summary>The name the client reads on the wire.</summary>
        public static string ToWire(this DecisionGrant grant) => grant switch
        {
            DecisionGrant.None => "none",
            DecisionGrant.Once => "once",
            DecisionGrant.Task => "task",
            _ => throw new ArgumentOutOfRangeException(nameof(grant), grant, null)
        };

        /// <summary>
        /// Parses a wire name exactly as written. Returns false, with
        /// <paramref name="grant"/> set to its default, for any other text.
        /// </summary>
        public static bool Parse(string? text, out DecisionGrant grant)
        {
            switch (text)
            {
                case "none": grant = DecisionGrant.None; return true;
                case "once": grant = DecisionGrant.Once; return true;
                case "task": grant = DecisionGrant.Task; return true;
                default: grant = default; return false;
            }
        }

        /// <summary>The name the client reads on the wire.</summary>
        public static string ToWire(this FollowUp followUp) => followUp switch
        {
            FollowUp.Accept => "accept",
            FollowUp.Rollback => "rollback",
            FollowUp.Retry => "retry",
            _ => throw new ArgumentOutOfRangeException(nameof(followUp), followUp, null)
        };

        /// <summary>
        /// Parses a wire name exactly as written. Returns false, with
        /// <paramref name="followUp"/> set to its default, for any other text.
        /// </summary>
        public static bool Parse(string? text, out FollowUp followUp)
        {
            switch (text)
            {
                case "accept": followUp = FollowUp.Accept; return true;
                case "rollback": followUp = FollowUp.Rollback; return true;
                case "retry": followUp = FollowUp.Retry; return true;
                default: followUp = default; return false;
            }
        }

        internal static bool IsWireEnum(Type type) =>
            type == typeof(DecisionKind) || type == typeof(DecisionState) || type == typeof(DecidedBy)
            || type == typeof(Channel) || type == typeof(DecisionGrant) || type == typeof(FollowUp);

        internal static string ToWire(object value) => value switch
        {
            DecisionKind kind => kind.ToWire(),
            DecisionState state => state.ToWire(),
            DecidedBy by => by.ToWire(),
            Channel channel => channel.ToWire(),
            DecisionGrant grant => grant.ToWire(),
            FollowUp followUp => followUp.ToWire(),
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, null)
        };

        internal static bool Parse(string? text, Type type, out object? value)
        {
            if (type == typeof(DecisionKind) && Parse(text, out DecisionKind kind)) { value = kind; return true; }
            if (type == typeof(DecisionState) && Parse(text, out DecisionState state)) { value = state; return true; }
            if (type == typeof(DecidedBy) && Parse(text, out DecidedBy by)) { value = by; return true; }
            if (type == typeof(Channel) && Parse(text, out Channel channel)) { value = channel; return true; }
            if (type == typeof(DecisionGrant) && Parse(text, out DecisionGrant grant)) { value = grant; return true; }
            if (type == typeof(FollowUp) && Parse(text, out FollowUp followUp)) { value = followUp; return true; }
            value = null;
            return false;
        }
    }

    /// <summary>
    /// Writes a decision enumeration as its wire name and reads it back. A
    /// null stays null, and any text that is not a wire name fails the read.
    /// </summary>
    public sealed class DecisionEnumConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) =>
            DecisionEnums.IsWireEnum(Nullable.GetUnderlyingType(objectType) ?? objectType);

        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            if (value is null) writer.WriteNull();
            else writer.WriteValue(DecisionEnums.ToWire(value));
        }

        public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            var type = Nullable.GetUnderlyingType(objectType) ?? objectType;
            if (reader.TokenType == JsonToken.String
                && DecisionEnums.Parse(reader.Value as string, type, out var value))
                return value;
            throw new JsonSerializationException("Unknown " + type.Name + " value: " + reader.Value);
        }
    }

    /// <summary>
    /// One answer a person may choose. A refusal is an option like any other.
    /// <see cref="Destructive"/> marks the options a rule may not choose
    /// without a task grant.
    /// </summary>
    public sealed class DecisionOption
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("label")]
        public string Label { get; set; } = string.Empty;

        [JsonProperty("destructive")]
        public bool Destructive { get; set; }

        public DecisionOption()
        {
        }

        public DecisionOption(string id, string label, bool destructive = false)
        {
            Id = id;
            Label = label;
            Destructive = destructive;
        }
    }

    /// <summary>
    /// One decision a person owes: what is asked, the answers, the state,
    /// and who decided through which channel with what grant. The property
    /// order is the wire order. A null field is written as null so a client
    /// reads it instead of looking for it.
    /// </summary>
    public sealed class DecisionRecord
    {
        [JsonProperty("decision_id")]
        public string DecisionId { get; set; } = string.Empty;

        [JsonProperty("task_id")]
        public string? TaskId { get; set; }

        [JsonProperty("run_id")]
        public string? RunId { get; set; }

        [JsonProperty("kind")]
        [JsonConverter(typeof(DecisionEnumConverter))]
        public DecisionKind Kind { get; set; }

        [JsonProperty("question")]
        public string Question { get; set; } = string.Empty;

        [JsonProperty("options")]
        public List<DecisionOption> Options { get; set; } = new();

        [JsonProperty("state")]
        [JsonConverter(typeof(DecisionEnumConverter))]
        public DecisionState State { get; set; }

        [JsonProperty("choice")]
        public string? Choice { get; set; }

        [JsonProperty("note")]
        public string? Note { get; set; }

        [JsonProperty("decided_by")]
        [JsonConverter(typeof(DecisionEnumConverter))]
        public DecidedBy? DecidedBy { get; set; }

        [JsonProperty("channel")]
        [JsonConverter(typeof(DecisionEnumConverter))]
        public Channel? Channel { get; set; }

        [JsonProperty("grant")]
        [JsonConverter(typeof(DecisionEnumConverter))]
        public DecisionGrant Grant { get; set; }

        [JsonProperty("document_fingerprint")]
        public string? DocumentFingerprint { get; set; }

        [JsonProperty("token_hash")]
        public string TokenHash { get; set; } = string.Empty;

        [JsonProperty("token_burned")]
        public bool TokenBurned { get; set; }

        [JsonProperty("token_failures")]
        public int TokenFailures { get; set; }

        [JsonProperty("follow_up")]
        [JsonConverter(typeof(DecisionEnumConverter))]
        public FollowUp? FollowUp { get; set; }

        [JsonProperty("created_at")]
        public DateTimeOffset CreatedAt { get; set; }

        [JsonProperty("expires_at")]
        public DateTimeOffset ExpiresAt { get; set; }

        [JsonProperty("decided_at")]
        public DateTimeOffset? DecidedAt { get; set; }

        /// <summary>
        /// The record in the wire form, every field present.
        /// </summary>
        public string ToJson() => JsonConvert.SerializeObject(this);

        /// <summary>
        /// The record <paramref name="json"/> describes, in the wire form
        /// <see cref="ToJson"/> writes. Throws when the text is not a record
        /// or names a value that is not a wire name.
        /// </summary>
        public static DecisionRecord FromJson(string json) =>
            JsonConvert.DeserializeObject<DecisionRecord>(json)
            ?? throw new JsonSerializationException("The text is not a decision record.");
    }
}
