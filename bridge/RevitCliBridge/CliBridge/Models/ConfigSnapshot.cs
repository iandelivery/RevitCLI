using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitCliBridge.Models
{
    /// <summary>
    /// One immutable view of <see cref="CliBridgeConfig"/>. A snapshot is
    /// never mutated after it is published; a change publishes a new one.
    /// <see cref="Checksum"/> covers every mapped value so a reader can
    /// prove the instance it holds was not modified behind its back.
    /// </summary>
    public sealed class ConfigSnapshot
    {
        private static readonly string[] NoOverrides = new string[0];

        /// <summary>The configuration values of this snapshot.</summary>
        public CliBridgeConfig Config { get; }

        /// <summary>
        /// The values the file carried for this generation, before runtime
        /// overrides and restart-only keys were applied. Null for a snapshot
        /// built without one.
        /// </summary>
        public CliBridgeConfig? FileConfig { get; }

        /// <summary>Generation of the reload that produced this snapshot.</summary>
        public int Generation { get; }

        /// <summary>FNV-1a hash over every mapped value of <see cref="Config"/>.</summary>
        public long Checksum { get; }

        /// <summary>
        /// The keys this Revit instance set at runtime. A reload keeps their
        /// values on top of the file's until Revit exits.
        /// </summary>
        public IReadOnlyList<string> RuntimeOverrides { get; }

        public ConfigSnapshot(CliBridgeConfig config, int generation = 0, IReadOnlyList<string>? runtimeOverrides = null,
            CliBridgeConfig? fileConfig = null)
        {
            Config = config;
            FileConfig = fileConfig;
            Generation = generation;
            RuntimeOverrides = runtimeOverrides is { Count: > 0 } ? runtimeOverrides : NoOverrides;
            Checksum = ComputeChecksum(config);
        }

        /// <summary>
        /// True when <see cref="Checksum"/> still matches <see cref="Config"/>.
        /// </summary>
        public bool VerifyChecksum() => Checksum == ComputeChecksum(Config);

        /// <summary>
        /// A snapshot of the next state: <paramref name="change"/> is applied
        /// to a copy of the values, <paramref name="key"/> joins the runtime
        /// overrides, and the generation is kept because no reload happened.
        /// </summary>
        public ConfigSnapshot WithRuntimeOverride(string key, Action<CliBridgeConfig> change)
        {
            var config = Config.Clone();
            change(config);
            var overrides = new List<string>(RuntimeOverrides);
            if (!overrides.Contains(key))
                overrides.Add(key);
            return new ConfigSnapshot(config, Generation, overrides, FileConfig);
        }

        /// <summary>
        /// The same values without <paramref name="key"/> in the runtime
        /// overrides; the snapshot itself when the key was not overridden.
        /// When the file's values are known and the key has a row, the key
        /// returns to the file's value in this snapshot; otherwise the
        /// value stays as it is.
        /// </summary>
        public ConfigSnapshot WithoutRuntimeOverride(string key)
        {
            if (!RuntimeOverrides.Contains(key))
                return this;
            var overrides = RuntimeOverrides.Where(item => item != key).ToList();
            var fileConfig = FileConfig;
            var definition = fileConfig is null ? null : Settings.Find(key);
            if (definition is null || fileConfig is null)
                return new ConfigSnapshot(Config, Generation, overrides, fileConfig);
            var config = Config.Clone();
            definition.Write(config, definition.Read(fileConfig));
            return new ConfigSnapshot(config, Generation, overrides, fileConfig);
        }

        public static long ComputeChecksum(CliBridgeConfig config)
        {
            long hash = unchecked((long)0xcbf29ce484222325UL);
            Mix(ref hash, config.SchemaVersion);
            Mix(ref hash, config.Enabled);
            Mix(ref hash, config.Port);
            Mix(ref hash, config.TimeoutSeconds);
            Mix(ref hash, config.MaxCommandQueueSize);
            Mix(ref hash, config.TaskRetentionSeconds);
            Mix(ref hash, config.AllowRawExecution);
            Mix(ref hash, config.ReadOnly);
            Mix(ref hash, config.RequireExpectedDocument);
            Mix(ref hash, config.WarningPolicy);
            Mix(ref hash, config.AutoPort);
            Mix(ref hash, config.MaxRequestBodySizeBytes);
            Mix(ref hash, config.MaxPageSizeBytes);
            Mix(ref hash, config.ApiKey);
            Mix(ref hash, config.AllowUnsignedPlugins);
            if (config.TrustedPublishers is null)
            {
                Mix(ref hash, long.MinValue);
            }
            else
            {
                Mix(ref hash, config.TrustedPublishers.Length);
                foreach (var publisher in config.TrustedPublishers)
                    Mix(ref hash, publisher);
            }
            return hash;
        }

        private static void Mix(ref long hash, bool value) => Mix(ref hash, value ? 1L : 0L);

        private static void Mix(ref long hash, int value) => Mix(ref hash, (long)value);

        private static void Mix(ref long hash, long value)
        {
            hash ^= value;
            hash *= 0x100000001b3;
        }

        private static void Mix(ref long hash, string? value)
        {
            if (value is null)
            {
                Mix(ref hash, long.MinValue);
                return;
            }
            Mix(ref hash, value.Length);
            foreach (var c in value)
                Mix(ref hash, c);
        }
    }
}
