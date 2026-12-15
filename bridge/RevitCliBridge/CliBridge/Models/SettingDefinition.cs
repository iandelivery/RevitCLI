using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RevitCliBridge.Models
{
    /// <summary>When a change to the setting takes effect.</summary>
    public enum SettingScope
    {
        /// <summary>On the next file reload, within the debounce window.</summary>
        Live,
        /// <summary>When the bridge is next started (the ribbon toggle or Revit).</summary>
        BridgeRestart,
        /// <summary>When Revit is next started.</summary>
        RevitRestart
    }

    /// <summary>The control a setting's value needs and how it is stored.</summary>
    public enum SettingKind { Bool, Int, Long, Choice, Text, StringList }

    /// <summary>
    /// One row of the settings table: the JSON key, what it means to a
    /// user, its default, when a change applies, and how to read and write
    /// the value on a <see cref="CliBridgeConfig"/> as an invariant string.
    /// </summary>
    public sealed class SettingDefinition
    {
        internal SettingDefinition(string key, string category, string title, string description,
            SettingKind kind, SettingScope scope, string defaultValue,
            Func<CliBridgeConfig, string> read, Action<CliBridgeConfig, string> write,
            string[]? options = null, bool isSecret = false)
        {
            Key = key;
            Category = category;
            Title = title;
            Description = description;
            Kind = kind;
            Scope = scope;
            DefaultValue = defaultValue;
            Read = read;
            Write = write;
            Options = options;
            IsSecret = isSecret;
        }

        public string Key { get; }
        public string Category { get; }
        public string Title { get; }
        public string Description { get; }
        public SettingKind Kind { get; }
        public SettingScope Scope { get; }
        public string DefaultValue { get; }
        public string[]? Options { get; }
        public bool IsSecret { get; }
        public Func<CliBridgeConfig, string> Read { get; }
        public Action<CliBridgeConfig, string> Write { get; }

        /// <summary>True for the keys a runtime toggle can set ahead of the file.</summary>
        public bool CanBeOverriddenAtRuntime =>
            Key == CliBridgeConfigLoader.ReadOnlyKey || Key == CliBridgeConfigLoader.AllowRawExecutionKey;
    }

    /// <summary>
    /// Every key of <c>cli_bridge_setting.json</c>. A settings UI renders
    /// this table; a key that is not here has no row, and the coverage test
    /// fails when a key is added to the config without a row.
    /// </summary>
    public static class Settings
    {
        public static readonly IReadOnlyList<SettingDefinition> All = new[]
        {
            new SettingDefinition("default_timeout_seconds", "Commands", "Command timeout",
                "Default budget of a command whose request names none. The report does not stop the command.",
                SettingKind.Int, SettingScope.Live, "180",
                c => c.TimeoutSeconds.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.TimeoutSeconds = int.Parse(v, CultureInfo.InvariantCulture)),
            new SettingDefinition("max_command_queue_size", "Commands", "Max pending commands",
                "A request that finds this many commands queued answers 429.",
                SettingKind.Int, SettingScope.Live, "100",
                c => c.MaxCommandQueueSize.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.MaxCommandQueueSize = int.Parse(v, CultureInfo.InvariantCulture)),
            new SettingDefinition("task_retention_seconds", "Commands", "Keep finished tasks",
                "How long completed tasks stay queryable. Failed and timed-out tasks stay an hour.",
                SettingKind.Int, SettingScope.Live, "900",
                c => c.TaskRetentionSeconds.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.TaskRetentionSeconds = int.Parse(v, CultureInfo.InvariantCulture)),
            new SettingDefinition("max_request_body_size_bytes", "Limits", "Max request body",
                "A larger request body answers 413. Zero or less means the default.",
                SettingKind.Long, SettingScope.Live, CliBridgeConfig.DefaultMaxRequestBodySizeBytes.ToString(CultureInfo.InvariantCulture),
                c => c.MaxRequestBodySizeBytes.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.MaxRequestBodySizeBytes = long.Parse(v, CultureInfo.InvariantCulture)),
            new SettingDefinition("max_page_size_bytes", "Limits", "Max page weight",
                "Rows are dropped from the end of a page heavier than this and the response sets has_more. Zero or less means the default.",
                SettingKind.Long, SettingScope.Live, CliBridgeConfig.DefaultMaxPageSizeBytes.ToString(CultureInfo.InvariantCulture),
                c => c.MaxPageSizeBytes.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.MaxPageSizeBytes = long.Parse(v, CultureInfo.InvariantCulture)),
            new SettingDefinition("warning_policy", "Safety", "Warning policy",
                "What a transaction does when Revit posts a warning: suppress the warnings and commit, or roll back.",
                SettingKind.Choice, SettingScope.Live, CliBridgeConfig.DefaultWarningPolicy,
                c => c.WarningPolicy, (c, v) => c.WarningPolicy = v,
                new[] { "suppress", "rollback" }),
            new SettingDefinition(CliBridgeConfigLoader.ReadOnlyKey, "Safety", "Read-only lock",
                "Refuse every command that is not marked read-only.",
                SettingKind.Bool, SettingScope.Live, "false",
                c => c.ReadOnly.ToString().ToLowerInvariant(), (c, v) => c.ReadOnly = bool.Parse(v)),
            new SettingDefinition("require_expected_document", "Safety", "Require expected document",
                "Refuse a modifying command unless the request names the active document. doc_open is exempt.",
                SettingKind.Bool, SettingScope.Live, "false",
                c => c.RequireExpectedDocument.ToString().ToLowerInvariant(), (c, v) => c.RequireExpectedDocument = bool.Parse(v)),
            new SettingDefinition(CliBridgeConfigLoader.AllowRawExecutionKey, "Safety", "Allow raw execution",
                "Let execute_raw run ad-hoc C# against the Revit API.",
                SettingKind.Bool, SettingScope.Live, "true",
                c => c.AllowRawExecution.ToString().ToLowerInvariant(), (c, v) => c.AllowRawExecution = bool.Parse(v)),
            new SettingDefinition("port", "Connection", "Port",
                "Fallback TCP port when auto_port is off or the Revit version is unknown.",
                SettingKind.Int, SettingScope.BridgeRestart, "5000",
                c => c.Port.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.Port = int.Parse(v, CultureInfo.InvariantCulture)),
            new SettingDefinition("auto_port", "Connection", "Allocate the port by Revit version",
                "Pick a free port from the version's range instead of using port.",
                SettingKind.Bool, SettingScope.BridgeRestart, "true",
                c => c.AutoPort.ToString().ToLowerInvariant(), (c, v) => c.AutoPort = bool.Parse(v)),
            new SettingDefinition("trusted_publishers", "Plugins", "Trusted publishers",
                "Certificate subject CNs a signed plugin must match, separated by commas. Empty accepts any valid signature.",
                SettingKind.StringList, SettingScope.BridgeRestart, "",
                c => string.Join(", ", c.TrustedPublishers ?? Array.Empty<string>()),
                (c, v) => c.TrustedPublishers = Split(v)),
            new SettingDefinition("enabled", "Startup", "Start with Revit",
                "Load the bridge when Revit starts.",
                SettingKind.Bool, SettingScope.RevitRestart, "true",
                c => c.Enabled.ToString().ToLowerInvariant(), (c, v) => c.Enabled = bool.Parse(v)),
            new SettingDefinition("api_key", "Security", "API key",
                "Bearer token every /api endpoint but health, identity and auth status requires. Empty generates one at the next start.",
                SettingKind.Text, SettingScope.RevitRestart, "",
                c => c.ApiKey ?? "", (c, v) => c.ApiKey = v.Length == 0 ? null : v, isSecret: true),
            new SettingDefinition("allow_unsigned_plugins", "Plugins", "Allow unsigned plugins",
                "Load plugin DLLs that carry no Authenticode signature. Development only.",
                SettingKind.Bool, SettingScope.RevitRestart, "false",
                c => c.AllowUnsignedPlugins.ToString().ToLowerInvariant(), (c, v) => c.AllowUnsignedPlugins = bool.Parse(v)),
            new SettingDefinition("schema_version", "Advanced", "Schema version",
                "Format version of this file, for future migrations.",
                SettingKind.Text, SettingScope.RevitRestart, "",
                c => c.SchemaVersion ?? "", (c, v) => c.SchemaVersion = v.Length == 0 ? null : v),
        };

        public static SettingDefinition? Find(string key) =>
            All.FirstOrDefault(setting => setting.Key == key);

        public static IEnumerable<string> Categories =>
            All.Select(setting => setting.Category).Distinct();

        private static string[]? Split(string value)
        {
            var parts = value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim())
                .Where(part => part.Length > 0)
                .ToArray();
            return parts.Length == 0 ? null : parts;
        }
    }
}
