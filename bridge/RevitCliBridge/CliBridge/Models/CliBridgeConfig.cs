using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;

namespace RevitCliBridge.Models
{
    /// <summary>
    /// Represents the configuration for the CLI bridge.
    /// </summary>
    public class CliBridgeConfig
    {
        /// <summary>
        /// Default of <see cref="MaxRequestBodySizeBytes"/>: 10 MiB.
        /// </summary>
        public const long DefaultMaxRequestBodySizeBytes = 10L * 1024 * 1024;

        /// <summary>
        /// Default of <see cref="MaxPageSizeBytes"/>: 4 MiB.
        /// </summary>
        public const long DefaultMaxPageSizeBytes = 4L * 1024 * 1024;

        /// <summary>
        /// Default of <see cref="WarningPolicy"/>.
        /// </summary>
        public const string DefaultWarningPolicy = "suppress";

        /// <summary>
        /// Default of <see cref="HangThresholdSeconds"/>: one minute.
        /// </summary>
        public const int DefaultHangThresholdSeconds = 60;

        /// <summary>
        /// Default of <see cref="DialogWaitSeconds"/>.
        /// </summary>
        public const int DefaultDialogWaitSeconds = 15;

        /// <summary>
        /// Default of <see cref="DecisionTtlSeconds"/>: five minutes.
        /// </summary>
        public const int DefaultDecisionTtlSeconds = 300;

        /// <summary>
        /// Default of <see cref="NotifyCommand"/>: off.
        /// </summary>
        public const string DefaultNotifyCommand = "";

        /// <summary>
        /// Schema version for future config format migrations.
        /// Current version: 1.
        /// </summary>
        [JsonProperty("schema_version", NullValueHandling = NullValueHandling.Ignore)]
        public string? SchemaVersion { get; set; }

        /// <summary>
        /// Whether the CLI bridge is enabled.
        /// </summary>
        [JsonProperty("enabled")]
        public bool Enabled { get; set; }

        /// <summary>
        /// TCP port to listen on.
        /// </summary>
        [JsonProperty("port")]
        public int Port { get; set; }

        /// <summary>
        /// Timeout in seconds for a command whose request names none.
        /// The request field <c>timeout_seconds</c> overrides it per command.
        /// </summary>
        [JsonProperty("default_timeout_seconds")]
        public int TimeoutSeconds { get; set; }

        /// <summary>
        /// Maximum size of the command queue.
        /// </summary>
        [JsonProperty("max_command_queue_size")]
        public int MaxCommandQueueSize { get; set; }

        /// <summary>
        /// How long completed tasks are kept after completion, in seconds.
        /// Failed and timed-out tasks are kept longer (one hour) because CLI
        /// clients poll late exactly when something went wrong.
        /// Default: 900.
        /// </summary>
        [JsonProperty("task_retention_seconds")]
        public int TaskRetentionSeconds { get; set; } = 900;

        /// <summary>
        /// Seconds of main-window silence behind a running task before the
        /// host state reads <c>unresponsive</c>. Advisory: the task is never
        /// touched. Minimum 1; the loader refuses a lower value at load and
        /// at reload with a named error.
        /// </summary>
        [JsonProperty("hang_threshold_seconds")]
        public int HangThresholdSeconds { get; set; } = DefaultHangThresholdSeconds;

        /// <summary>
        /// How long the bridge holds a dialog the ladder does not answer,
        /// in seconds, while a person or a client answers it through
        /// <c>POST /api/task/{id}/answer</c>. After the hold the dialog
        /// goes native. A request's <c>dialog_wait_seconds</c> overrides
        /// it per command. Default: 15.
        /// </summary>
        [JsonProperty("dialog_wait_seconds")]
        public int DialogWaitSeconds { get; set; } = DefaultDialogWaitSeconds;

        /// <summary>
        /// How long a raised decision waits for an answer when its caller
        /// names none, in seconds. A destructive command parks on a person
        /// for this long before it fails not started. Minimum 1; the loader
        /// refuses a lower value at load and at reload with a named error.
        /// </summary>
        [JsonProperty("decision_ttl_seconds")]
        public int DecisionTtlSeconds { get; set; } = DefaultDecisionTtlSeconds;

        /// <summary>
        /// An outbound command run once for every raised decision, with the
        /// decision on its stdin and <c>REVIT_CLI_DECISION_ID</c> in its
        /// environment. It is killed after ten seconds and never retried.
        /// Null or empty turns the hook off. Default: off.
        /// </summary>
        [JsonProperty("notify_command", NullValueHandling = NullValueHandling.Ignore)]
        public string? NotifyCommand { get; set; }

        [JsonProperty("allow_raw_execution")]
        public bool AllowRawExecution { get; set; }

        /// <summary>
        /// Session read-only lock. While true, the router refuses every
        /// command whose handler does not carry IReadOnlyCommand. Default:
        /// false — the lock is off unless the config file or
        /// <see cref="SetReadOnly"/> turns it on.
        /// </summary>
        [JsonProperty("read_only")]
        public bool ReadOnly { get; set; }

        /// <summary>
        /// When true, the router refuses every command that does not carry
        /// <c>IReadOnlyCommand</c> unless the request names the active
        /// document in <c>expected_document</c>. Only <c>doc_open</c> is exempt,
        /// because its target document is not open yet. Default: false.
        /// </summary>
        [JsonProperty("require_expected_document")]
        public bool RequireExpectedDocument { get; set; }

        /// <summary>
        /// What a transaction does when Revit posts a warning or an error
        /// while it commits. <c>suppress</c> (default) deletes every warning,
        /// resolves every error and commits. <c>rollback</c> rolls the
        /// transaction back instead and the command answers an error that
        /// names the texts, unless the warning was already in the document
        /// before the transaction. The value ignores case. A null or empty
        /// value is the default; any other value falls back to
        /// <c>rollback</c> when the config loads, because nobody writes the
        /// key to get the default.
        /// </summary>
        [JsonProperty("warning_policy")]
        public string WarningPolicy { get; set; } = DefaultWarningPolicy;

        /// <summary>
        /// Whether <see cref="WarningPolicy"/> is <c>rollback</c>.
        /// </summary>
        [JsonIgnore]
        public bool RollbackOnFailures =>
            string.Equals(WarningPolicy, "rollback", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Whether to auto-detect an available port based on the Revit version.
        /// When true, the bridge ignores the hardcoded Port value and uses PortAllocator instead.
        /// </summary>
        [JsonProperty("auto_port")]
        public bool AutoPort { get; set; } = true;

        /// <summary>
        /// Maximum size, in bytes, of an incoming HTTP request body.
        /// Requests larger than this are rejected with HTTP 413.
        /// Default: 10 MiB. The loader replaces a value of 0 or less with
        /// the default.
        /// </summary>
        [JsonProperty("max_request_body_size_bytes")]
        public long MaxRequestBodySizeBytes { get; set; }

        /// <summary>
        /// Maximum weight, in bytes, of the serialized rows in one page of a
        /// paged command. Rows are dropped from the end of the page while the
        /// page is heavier, and the response sets has_more. The first row of a
        /// page always stays.
        /// Default: 4 MiB. The loader replaces a value of 0 or less with
        /// the default.
        /// </summary>
        [JsonProperty("max_page_size_bytes")]
        public long MaxPageSizeBytes { get; set; }

        /// <summary>
        /// API key for authenticating CLI requests. When non-empty, all
        /// /api/* endpoints (except /api/health, /api/identity and
        /// /api/auth/status) require
        /// an "Authorization: Bearer &lt;api_key&gt;" header. The public
        /// /api/health answers liveness only unless the request carries the key.
        /// A null or empty value is replaced by a generated key when the
        /// config loads, so authentication is never disabled by the file.
        /// </summary>
        [JsonProperty("api_key", NullValueHandling = NullValueHandling.Ignore)]
        public string? ApiKey { get; set; }

        /// <summary>
        /// Whether unsigned plugins can be loaded from the CliBridgePlugins
        /// directory. When false (default), only DLLs with a valid Authenticode
        /// signature from a trusted publisher are loaded. Set to true for
        /// development environments where DLLs are self-compiled.
        /// </summary>
        [JsonProperty("allow_unsigned_plugins")]
        public bool AllowUnsignedPlugins { get; set; } = false;

        /// <summary>
        /// List of trusted publisher certificate subject CNs (e.g.
        /// "CN=Your Company Name"). When a plugin DLL is signed, its
        /// publisher must match one of these entries. Ignored when
        /// <see cref="AllowUnsignedPlugins"/> is true.
        /// Empty list = accept any valid signature.
        /// </summary>
        [JsonProperty("trusted_publishers", NullValueHandling = NullValueHandling.Ignore)]
        public string[]? TrustedPublishers { get; set; }

        /// <summary>
        /// Default values aligned with `cli_bridge_setting.json`.
        /// </summary>
        public CliBridgeConfig()
        {
            Enabled = true;
            Port = 5000;
            TimeoutSeconds = 180;
            MaxCommandQueueSize = 100;
            TaskRetentionSeconds = 900;
            HangThresholdSeconds = DefaultHangThresholdSeconds;
            DialogWaitSeconds = DefaultDialogWaitSeconds;
            DecisionTtlSeconds = DefaultDecisionTtlSeconds;
            NotifyCommand = DefaultNotifyCommand;
            AllowRawExecution = true;
            AutoPort = true;
            MaxRequestBodySizeBytes = DefaultMaxRequestBodySizeBytes;
            MaxPageSizeBytes = DefaultMaxPageSizeBytes;
        }

        /// <summary>
        /// A field-by-field copy. Snapshots are never mutated after
        /// publication, so a change always starts from a copy.
        /// </summary>
        public CliBridgeConfig Clone() => (CliBridgeConfig)MemberwiseClone();
    }

    /// <summary>
    /// Loads CLI bridge configuration from JSON file.
    /// </summary>
    public static class CliBridgeConfigLoader
    {
        /// <summary>Override key of <see cref="CliBridgeConfig.ReadOnly"/>.</summary>
        public const string ReadOnlyKey = "read_only";

        /// <summary>Override key of <see cref="CliBridgeConfig.AllowRawExecution"/>.</summary>
        public const string AllowRawExecutionKey = "allow_raw_execution";

        private static readonly ConfigSnapshotStore Store = new();
        private static readonly object _lock = new();

        /// <summary>
        /// The store every <see cref="Config"/> read goes through. The reload
        /// coordinator and the runtime setters publish into it.
        /// </summary>
        public static ConfigSnapshotStore Snapshots => Store;

        /// <summary>
        /// The integer settings the loader refuses below their minimum.
        /// The minimum of each row is mirrored on its
        /// <see cref="SettingDefinition"/>.
        /// </summary>
        internal static readonly (string Key, long Minimum, Action<CliBridgeConfig, long> Set, Func<CliBridgeConfig, long> Read)[] Minimums =
        {
            ("default_timeout_seconds", 1, (c, v) => c.TimeoutSeconds = (int)v, c => c.TimeoutSeconds),
            ("max_command_queue_size", 1, (c, v) => c.MaxCommandQueueSize = (int)v, c => c.MaxCommandQueueSize),
            ("task_retention_seconds", 1, (c, v) => c.TaskRetentionSeconds = (int)v, c => c.TaskRetentionSeconds),
            ("hang_threshold_seconds", 1, (c, v) => c.HangThresholdSeconds = (int)v, c => c.HangThresholdSeconds),
            ("dialog_wait_seconds", 0, (c, v) => c.DialogWaitSeconds = (int)v, c => c.DialogWaitSeconds),
            ("decision_ttl_seconds", 1, (c, v) => c.DecisionTtlSeconds = (int)v, c => c.DecisionTtlSeconds),
            ("port", 1, (c, v) => c.Port = (int)v, c => c.Port),
        };

        /// <summary>
        /// Throws <see cref="ArgumentException"/> naming the first setting
        /// whose value sits below its minimum. The load and every reload
        /// go through this, so a value below a minimum never goes live:
        /// startup fails with the named error, and a reload keeps the
        /// last good file.
        /// </summary>
        public static void RefuseBelowMinimum(CliBridgeConfig config)
        {
            foreach (var row in Minimums)
            {
                var value = row.Read(config);
                if (value >= row.Minimum)
                    continue;
                var floor = row.Minimum == 0 ? "0 or greater" : $"{row.Minimum} or greater";
                throw new ArgumentException($"Setting '{row.Key}' must be {floor}. Got '{value}'.", row.Key);
            }
        }

        public static CliBridgeConfig Config => (Store.Current ?? Bootstrap()).Config;

        private static ConfigSnapshot Bootstrap()
        {
            lock (_lock)
            {
                var current = Store.Current;
                if (current is not null)
                    return current;

                var configPath = ResolveConfigPath();
                var config = File.Exists(configPath)
                    ? LoadFromFile(configPath, null)
                    : new CliBridgeConfig();
                EnsureApiKey(config, configPath);
                var snapshot = new ConfigSnapshot(config, fileConfig: config.Clone());
                Store.Publish(snapshot);
                return snapshot;
            }
        }

        /// <summary>
        /// Reads, deserializes and normalizes the file at <paramref name="path"/>.
        /// Both the first load and every reload go through here, so the three
        /// normalization rules apply to both. An empty <c>api_key</c> takes
        /// <paramref name="previousApiKey"/> when there is one, so a reload
        /// never rotates the key a client already holds and never writes the
        /// file; only the first load generates and persists one.
        /// </summary>
        public static CliBridgeConfig LoadFromFile(string path, string? previousApiKey)
        {
            var config = ReadJson(ReadShared(path)).ToObject<CliBridgeConfig>()
                ?? new CliBridgeConfig();
            ValidateSizeLimits(config);
            ValidateWarningPolicy(config);
            RefuseBelowMinimum(config);
            if (string.IsNullOrEmpty(config.ApiKey) && !string.IsNullOrEmpty(previousApiKey))
            {
                CliLogger.Info("config_api_key_carried_over");
                config.ApiKey = previousApiKey;
            }
            return config;
        }

        /// <summary>
        /// Reads the file while allowing an editor to hold it open for
        /// writing or to replace it; a sharing violation is not a parse
        /// failure. A half-written file is still rejected by the parser.
        /// </summary>
        private static string ReadShared(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }

        /// <summary>
        /// Parses the file and maps a legacy <c>timeout_seconds</c> key onto
        /// <c>default_timeout_seconds</c>. A file that carries both keeps
        /// <c>default_timeout_seconds</c>.
        /// </summary>
        private static JObject ReadJson(string text)
        {
            var json = JObject.Parse(text);
            var legacy = json.Property("timeout_seconds");
            if (legacy is null || json.Property("default_timeout_seconds") is not null)
                return json;
            CliLogger.Warn("config_key_renamed", ("key", "timeout_seconds"), ("use", "default_timeout_seconds"));
            legacy.AddBeforeSelf(new JProperty("default_timeout_seconds", legacy.Value));
            legacy.Remove();
            return json;
        }

        /// <summary>
        /// A loader bound to the resolved config path, for the reload
        /// coordinator. Each call reads the file and carries the published
        /// API key over when the file has none.
        /// </summary>
        public static Func<CliBridgeConfig> CreateFileLoader()
        {
            var path = ResolveConfigPath();
            return () => LoadFromFile(path, Store.Current?.Config.ApiKey);
        }

        /// <summary>
        /// Replaces a non-positive <see cref="CliBridgeConfig.MaxPageSizeBytes"/>
        /// or <see cref="CliBridgeConfig.MaxRequestBodySizeBytes"/> with its
        /// default and logs a warning that names the key and the replaced
        /// value. A page budget that is not positive keeps one row per page,
        /// and a request budget that is not positive answers 413 to every body.
        /// </summary>
        public static void ValidateSizeLimits(CliBridgeConfig config)
        {
            if (config.MaxPageSizeBytes <= 0)
            {
                CliLogger.Warn("config_value_invalid",
                    ("key", "max_page_size_bytes"),
                    ("value", config.MaxPageSizeBytes),
                    ("fallback", CliBridgeConfig.DefaultMaxPageSizeBytes));
                config.MaxPageSizeBytes = CliBridgeConfig.DefaultMaxPageSizeBytes;
            }

            if (config.MaxRequestBodySizeBytes <= 0)
            {
                CliLogger.Warn("config_value_invalid",
                    ("key", "max_request_body_size_bytes"),
                    ("value", config.MaxRequestBodySizeBytes),
                    ("fallback", CliBridgeConfig.DefaultMaxRequestBodySizeBytes));
                config.MaxRequestBodySizeBytes = CliBridgeConfig.DefaultMaxRequestBodySizeBytes;
            }
        }

        /// <summary>
        /// Normalizes <see cref="CliBridgeConfig.WarningPolicy"/>. A null,
        /// empty or whitespace value is the default, <c>suppress</c>, set
        /// silently. A value that is neither <c>suppress</c> nor
        /// <c>rollback</c> (case-insensitive) is a misspelling of the only
        /// non-default choice, so it resolves to <c>rollback</c> and logs
        /// a warning that names the key and the replaced value.
        /// </summary>
        public static void ValidateWarningPolicy(CliBridgeConfig config)
        {
            var policy = config.WarningPolicy;
            if (string.IsNullOrWhiteSpace(policy))
            {
                config.WarningPolicy = CliBridgeConfig.DefaultWarningPolicy;
                return;
            }
            if (string.Equals(policy, CliBridgeConfig.DefaultWarningPolicy, StringComparison.OrdinalIgnoreCase)
                || config.RollbackOnFailures)
                return;

            CliLogger.Warn("config_value_invalid",
                ("key", "warning_policy"),
                ("value", policy),
                ("fallback", "rollback"));
            config.WarningPolicy = "rollback";
        }

        /// <summary>
        /// Path to the configuration file. Resolved relative to the executing
        /// assembly directory: &lt;assemblyDir&gt;/.config/cli_bridge_setting.json
        /// </summary>
        public static string ResolveConfigPath()
        {
            return Path.Combine(
                Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "",
                ".config",
                "cli_bridge_setting.json");
        }

        /// <summary>
        /// Ensures the ApiKey is set. If it is null or empty, a random
        /// 32-byte URL-safe token is generated and persisted back to the
        /// config file so subsequent loads remain stable. Persistence failures
        /// are logged but do not block startup — the in-memory key is still
        /// used for the current session.
        /// </summary>
        private static void EnsureApiKey(CliBridgeConfig config, string configPath)
        {
            if (!string.IsNullOrEmpty(config.ApiKey))
                return;

            config.ApiKey = GenerateApiKey();
            try
            {
                PersistConfig(config, configPath);
                CliLogger.Info($"Generated API key and persisted to {configPath}");
            }
            catch (Exception ex)
            {
                CliLogger.Warn($"Generated API key but failed to persist config: {ex.Message}. " +
                               "Key will be used for this session only.");
            }
        }

        /// <summary>
        /// Generates a 32-byte random API key as a URL-safe Base64 string.
        /// </summary>
        public static string GenerateApiKey()
        {
            var bytes = new byte[32];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }

        /// <summary>
        /// Persists the config back to disk atomically (temp file + rename).
        /// </summary>
        private static void PersistConfig(CliBridgeConfig config, string configPath) =>
            PersistJson(JObject.FromObject(config), configPath);

        /// <summary>
        /// Writes keys into the file in one step, keeping every other key as
        /// the file has it, atomically (temp file + replace). A null value
        /// removes its key, so the default applies. The reload coordinator
        /// picks the change up like any editor's save. A file that is not
        /// valid JSON throws, so the caller can say so instead of wiping it.
        /// </summary>
        public static void WriteSettings(string configPath, IReadOnlyDictionary<string, JToken?> values)
        {
            var json = File.Exists(configPath) ? ReadJson(ReadShared(configPath)) : new JObject();
            foreach (var pair in values)
            {
                if (pair.Value is null)
                    json.Remove(pair.Key);
                else
                    json[pair.Key] = pair.Value;
            }
            PersistJson(json, configPath);
        }

        private static void PersistJson(JObject json, string configPath)
        {
            var dir = Path.GetDirectoryName(configPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var tmpPath = configPath + ".tmp";
            File.WriteAllText(tmpPath, json.ToString(Formatting.Indented));
            if (File.Exists(configPath))
                File.Replace(tmpPath, configPath, null);
            else
                File.Move(tmpPath, configPath);
        }

        /// <summary>
        /// Drops an instance value so the file governs the key again: the
        /// key's value returns to the file's value in the same publication,
        /// and the next file reload (or an edit made through the settings
        /// window) governs it from there.
        /// </summary>
        public static void ClearRuntimeOverride(string key)
        {
            _ = Config;
            Store.Apply(previous => previous.WithoutRuntimeOverride(key));
        }

        /// <summary>
        /// Sets an instance-level key for this running Revit instance.
        /// Publishes a copy of the current snapshot with the key marked as
        /// an instance value; the next file reload keeps it on top of the
        /// file, nothing is written to the file, and it is gone when Revit
        /// exits. Throws <see cref="ArgumentException"/> naming the key when
        /// the row is <see cref="SettingLevel.Plugin"/>.
        /// </summary>
        public static void SetInstanceValue(SettingDefinition definition, string value)
        {
            if (definition.Level != SettingLevel.Instance)
                throw new ArgumentException($"Setting '{definition.Key}' is a plugin-level setting and cannot be set per instance.", definition.Key);
            _ = Config;
            Store.Apply(previous => previous.WithRuntimeOverride(definition.Key, config => definition.Write(config, value)));
        }

        /// <summary>
        /// Turn raw execution on or off for this Revit instance without
        /// restarting the bridge. The value is an instance value: the next
        /// file reload keeps it on top of the file until Revit exits, and
        /// nothing is written to the file.
        /// </summary>
        public static void SetAllowRawExecution(bool enabled) =>
            SetInstanceValue(Settings.AllowRawExecution, enabled ? "true" : "false");

        /// <summary>
        /// Turn the read-only lock on or off for this Revit instance without
        /// restarting the bridge. The value is an instance value: the next
        /// file reload keeps it on top of the file until Revit exits, and
        /// nothing is written to the file.
        /// </summary>
        public static void SetReadOnly(bool enabled) =>
            SetInstanceValue(Settings.ReadOnly, enabled ? "true" : "false");

        /// <summary>
        /// Returns true if API key authentication is active (api_key is set).
        /// </summary>
        public static bool IsAuthEnabled => !string.IsNullOrEmpty(Config.ApiKey);

        /// <summary>
        /// Validates a bearer token against the configured API key.
        /// Returns true if authentication is disabled OR the token matches.
        /// </summary>
        public static bool ValidateToken(string? bearerToken)
        {
            var key = Config.ApiKey;
            if (string.IsNullOrEmpty(key))
                return true;

            if (string.IsNullOrEmpty(bearerToken))
                return false;

            var token = bearerToken!.Trim();
            if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                token = token.Substring("Bearer ".Length).Trim();

            return ConstantTimeEquals(token, key!);
        }

        /// <summary>
        /// Constant-time string comparison to mitigate timing attacks.
        /// </summary>
        private static bool ConstantTimeEquals(string a, string b)
        {
            if (a is null || b is null) return ReferenceEquals(a, b);
            if (a.Length != b.Length)
                return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }
}
