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
    /// One row of the settings table: the JSON key, its default, when a
    /// change applies, and how to read and write the value on a
    /// <see cref="CliBridgeConfig"/> as an invariant string. The words a
    /// user reads live in <see cref="UiText"/>, keyed by this key.
    /// </summary>
    public sealed class SettingDefinition
    {
        internal SettingDefinition(string key, string categoryKey, SettingKind kind, SettingScope scope,
            string defaultValue, Func<CliBridgeConfig, string> read, Action<CliBridgeConfig, string> write,
            string[]? options = null, long? minimum = null)
        {
            Key = key;
            CategoryKey = categoryKey;
            Kind = kind;
            Scope = scope;
            DefaultValue = defaultValue;
            Read = read;
            Write = write;
            Options = options;
            Minimum = minimum;
        }

        public string Key { get; }
        public string CategoryKey { get; }
        public SettingKind Kind { get; }
        public SettingScope Scope { get; }
        public string DefaultValue { get; }
        public string[]? Options { get; }
        public long? Minimum { get; }
        public Func<CliBridgeConfig, string> Read { get; }
        public Action<CliBridgeConfig, string> Write { get; }

        /// <summary>True for the keys a runtime toggle can set ahead of the file.</summary>
        public bool CanBeOverriddenAtRuntime =>
            Key == CliBridgeConfigLoader.ReadOnlyKey || Key == CliBridgeConfigLoader.AllowRawExecutionKey;
    }

    /// <summary>
    /// Every key of <c>cli_bridge_setting.json</c>. The settings window
    /// renders <see cref="All"/>; <see cref="Hidden"/> lists the keys that
    /// have no row and why. The coverage test fails when a key of the
    /// config is in neither list.
    /// </summary>
    public static class Settings
    {
        /// <summary>
        /// Keys the window does not show. <c>enabled</c> is the ribbon
        /// toggle's job, <c>api_key</c> is a secret the bridge generates,
        /// <c>schema_version</c> is a format marker.
        /// </summary>
        public static readonly IReadOnlyList<string> Hidden = new[] { "enabled", "api_key", "schema_version" };

        public static readonly IReadOnlyList<SettingDefinition> All = new[]
        {
            new SettingDefinition("default_timeout_seconds", "category.commands", SettingKind.Int, SettingScope.Live, "180",
                c => c.TimeoutSeconds.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.TimeoutSeconds = int.Parse(v, CultureInfo.InvariantCulture), minimum: 1),
            new SettingDefinition("max_command_queue_size", "category.commands", SettingKind.Int, SettingScope.Live, "100",
                c => c.MaxCommandQueueSize.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.MaxCommandQueueSize = int.Parse(v, CultureInfo.InvariantCulture), minimum: 1),
            new SettingDefinition("task_retention_seconds", "category.commands", SettingKind.Int, SettingScope.Live, "900",
                c => c.TaskRetentionSeconds.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.TaskRetentionSeconds = int.Parse(v, CultureInfo.InvariantCulture), minimum: 1),
            new SettingDefinition("hang_threshold_seconds", "category.commands", SettingKind.Int, SettingScope.Live,
                CliBridgeConfig.DefaultHangThresholdSeconds.ToString(CultureInfo.InvariantCulture),
                c => c.HangThresholdSeconds.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.HangThresholdSeconds = int.Parse(v, CultureInfo.InvariantCulture), minimum: 1),
            new SettingDefinition("dialog_wait_seconds", "category.commands", SettingKind.Int, SettingScope.Live,
                CliBridgeConfig.DefaultDialogWaitSeconds.ToString(CultureInfo.InvariantCulture),
                c => c.DialogWaitSeconds.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.DialogWaitSeconds = int.Parse(v, CultureInfo.InvariantCulture), minimum: 0),
            new SettingDefinition("decision_ttl_seconds", "category.commands", SettingKind.Int, SettingScope.Live,
                CliBridgeConfig.DefaultDecisionTtlSeconds.ToString(CultureInfo.InvariantCulture),
                c => c.DecisionTtlSeconds.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.DecisionTtlSeconds = int.Parse(v, CultureInfo.InvariantCulture), minimum: 1),
            new SettingDefinition("max_request_body_size_bytes", "category.limits", SettingKind.Long, SettingScope.Live,
                CliBridgeConfig.DefaultMaxRequestBodySizeBytes.ToString(CultureInfo.InvariantCulture),
                c => c.MaxRequestBodySizeBytes.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.MaxRequestBodySizeBytes = long.Parse(v, CultureInfo.InvariantCulture)),
            new SettingDefinition("max_page_size_bytes", "category.limits", SettingKind.Long, SettingScope.Live,
                CliBridgeConfig.DefaultMaxPageSizeBytes.ToString(CultureInfo.InvariantCulture),
                c => c.MaxPageSizeBytes.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.MaxPageSizeBytes = long.Parse(v, CultureInfo.InvariantCulture)),
            new SettingDefinition("warning_policy", "category.safety", SettingKind.Choice, SettingScope.Live,
                CliBridgeConfig.DefaultWarningPolicy, c => c.WarningPolicy, (c, v) => c.WarningPolicy = v,
                new[] { "suppress", "rollback" }),
            new SettingDefinition(CliBridgeConfigLoader.ReadOnlyKey, "category.safety", SettingKind.Bool, SettingScope.Live, "false",
                c => c.ReadOnly.ToString().ToLowerInvariant(), (c, v) => c.ReadOnly = bool.Parse(v)),
            new SettingDefinition("require_expected_document", "category.safety", SettingKind.Bool, SettingScope.Live, "false",
                c => c.RequireExpectedDocument.ToString().ToLowerInvariant(), (c, v) => c.RequireExpectedDocument = bool.Parse(v)),
            new SettingDefinition(CliBridgeConfigLoader.AllowRawExecutionKey, "category.safety", SettingKind.Bool, SettingScope.Live, "true",
                c => c.AllowRawExecution.ToString().ToLowerInvariant(), (c, v) => c.AllowRawExecution = bool.Parse(v)),
            new SettingDefinition("notify_command", "category.safety", SettingKind.Text, SettingScope.Live, CliBridgeConfig.DefaultNotifyCommand,
                c => c.NotifyCommand ?? string.Empty, (c, v) => c.NotifyCommand = v.Length == 0 ? null : v),
            new SettingDefinition("port", "category.connection", SettingKind.Int, SettingScope.BridgeRestart, "5000",
                c => c.Port.ToString(CultureInfo.InvariantCulture),
                (c, v) => c.Port = int.Parse(v, CultureInfo.InvariantCulture), minimum: 1),
            new SettingDefinition("auto_port", "category.connection", SettingKind.Bool, SettingScope.BridgeRestart, "true",
                c => c.AutoPort.ToString().ToLowerInvariant(), (c, v) => c.AutoPort = bool.Parse(v)),
            new SettingDefinition("trusted_publishers", "category.plugins", SettingKind.StringList, SettingScope.BridgeRestart, "",
                c => string.Join(", ", c.TrustedPublishers ?? Array.Empty<string>()),
                (c, v) => c.TrustedPublishers = Split(v)),
            new SettingDefinition("allow_unsigned_plugins", "category.plugins", SettingKind.Bool, SettingScope.RevitRestart, "false",
                c => c.AllowUnsignedPlugins.ToString().ToLowerInvariant(), (c, v) => c.AllowUnsignedPlugins = bool.Parse(v)),
        };

        public static SettingDefinition? Find(string key) =>
            All.FirstOrDefault(setting => setting.Key == key);

        public static IEnumerable<string> CategoryKeys =>
            All.Select(setting => setting.CategoryKey).Distinct();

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
