using Newtonsoft.Json;
using System;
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
        /// Timeout in seconds for operations.
        /// </summary>
        [JsonProperty("timeout_seconds")]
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
        /// an "Authorization: Bearer &lt;api_key&gt;" header.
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
            AllowRawExecution = true;
            AutoPort = true;
            MaxRequestBodySizeBytes = DefaultMaxRequestBodySizeBytes;
            MaxPageSizeBytes = DefaultMaxPageSizeBytes;
        }
    }

    /// <summary>
    /// Loads CLI bridge configuration from JSON file.
    /// </summary>
    public static class CliBridgeConfigLoader
    {
        private static CliBridgeConfig? _config;
        private static readonly object _lock = new();

        public static CliBridgeConfig Config
        {
            get
            {
                if (_config is not null)
                    return _config;

                lock (_lock)
                {
                    if (_config is not null)
                        return _config;

                    var configPath = ResolveConfigPath();
                    if (!File.Exists(configPath))
                    {
                        _config = new CliBridgeConfig();
                        EnsureApiKey(_config, configPath);
                        return _config;
                    }

                    var loadedConfig = JsonConvert.DeserializeObject<CliBridgeConfig>(File.ReadAllText(configPath));
                    _config = loadedConfig ?? new CliBridgeConfig();
                    ValidateSizeLimits(_config);
                    ValidateWarningPolicy(_config);
                    EnsureApiKey(_config, configPath);
                    return _config;
                }
            }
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
        private static void PersistConfig(CliBridgeConfig config, string configPath)
        {
            var dir = Path.GetDirectoryName(configPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonConvert.SerializeObject(config, Formatting.Indented);
            var tmpPath = configPath + ".tmp";
            File.WriteAllText(tmpPath, json);
            if (File.Exists(configPath))
                File.Delete(configPath);
            File.Move(tmpPath, configPath);
        }

        /// <summary>
        /// Enable or disable raw execution at runtime without restarting the bridge.
        /// Thread-safe: uses the same lock as Config for safe publication.
        /// </summary>
        public static void SetAllowRawExecution(bool enabled)
        {
            lock (_lock)
            {
                Config.AllowRawExecution = enabled;
            }
        }

        /// <summary>
        /// Turn the read-only lock on or off at runtime without restarting the bridge.
        /// Thread-safe: uses the same lock as Config for safe publication.
        /// </summary>
        public static void SetReadOnly(bool enabled)
        {
            lock (_lock)
            {
                Config.ReadOnly = enabled;
            }
        }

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
