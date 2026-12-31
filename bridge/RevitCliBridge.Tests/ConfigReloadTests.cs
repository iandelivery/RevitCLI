using RevitCliBridge.Hosting;
using RevitCliBridge.Models;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// Tests for the config hot reload: the snapshot store, the reload
    /// coordinator's generation guard, the debounce coalescing, last-good on
    /// failure, the normalization rules on reload, subscriber isolation and
    /// the cost of the read path. Every test uses its own temp directory and
    /// store; the logger is redirected to the same temp directory so the
    /// log lines can be asserted and the real log file is never touched.
    /// </summary>
    [Collection("StaticStateSerial")]
    public class ConfigReloadTests : IDisposable
    {
        private static readonly FieldInfo LogDirectoryField =
            typeof(CliLogger).GetField("_logDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;
        private static readonly FieldInfo WriterField =
            typeof(CliLogger).GetField("_writer", BindingFlags.NonPublic | BindingFlags.Static)!;
        private static readonly FieldInfo CurrentLogFileField =
            typeof(CliLogger).GetField("_currentLogFile", BindingFlags.NonPublic | BindingFlags.Static)!;

        private readonly string _dir;
        private readonly string _path;
        private readonly ConfigSnapshotStore _store = new();
        private readonly ITestOutputHelper _output;

        public ConfigReloadTests(ITestOutputHelper output)
        {
            _output = output;
            _dir = Path.Combine(Path.GetTempPath(), "revit-cli-config-reload-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _path = Path.Combine(_dir, "cli_bridge_setting.json");
            ResetLogger(_dir);
        }

        public void Dispose()
        {
            CliLogger.Shutdown();
            ResetLogger(TestLogFolder.Folder);
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private static void ResetLogger(string? dir)
        {
            WriterField.SetValue(null, null);
            CurrentLogFileField.SetValue(null, null);
            LogDirectoryField.SetValue(null, dir);
        }

        private string LogText()
        {
            CliLogger.Shutdown();
            var file = Directory.GetFiles(_dir, "cli_bridge_*.log").Single();
            var text = File.ReadAllText(file);
            _output.WriteLine(text);
            return text;
        }

        private ConfigReloadCoordinator Coordinator(Func<CliBridgeConfig> loader, TimeSpan? debounce = null)
        {
            var coordinator = new ConfigReloadCoordinator(_path, _store, loader,
                new FileSystemWatcherDetector(_path), debounce ?? ConfigReloadCoordinator.DefaultDebounce);
            return coordinator;
        }

        private static string Json(int timeoutSeconds, string? apiKey = "\"k\"", bool readOnly = false) =>
            "{\"default_timeout_seconds\":" + timeoutSeconds + ",\"api_key\":" + (apiKey ?? "null") +
            ",\"read_only\":" + (readOnly ? "true" : "false") + "}";

        [Fact]
        public void Load_MapsTheLegacyTimeoutKey_AndKeepsTheNewNameWhenBothArePresent()
        {
            File.WriteAllText(_path, "{\"timeout_seconds\": 77}");
            Assert.Equal(77, CliBridgeConfigLoader.LoadFromFile(_path, null).TimeoutSeconds);
            Assert.Contains("config_key_renamed key=timeout_seconds use=default_timeout_seconds", LogText());

            File.WriteAllText(_path, "{\"timeout_seconds\": 77, \"default_timeout_seconds\": 88}");
            Assert.Equal(88, CliBridgeConfigLoader.LoadFromFile(_path, null).TimeoutSeconds);
        }

        private void Bootstrap(int timeoutSeconds = 180)
        {
            File.WriteAllText(_path, Json(timeoutSeconds));
            _store.Publish(new ConfigSnapshot(CliBridgeConfigLoader.LoadFromFile(_path, null)));
        }

        [Fact]
        public void Reload_AppliesTheThreeNormalizations_AndCarriesTheKeyOver_WithoutRewritingTheFile()
        {
            Bootstrap();
            File.WriteAllText(_path,
                "{\"max_page_size_bytes\":0,\"max_request_body_size_bytes\":-5,\"warning_policy\":\"bogus\",\"api_key\":null}");
            var before = File.ReadAllText(_path);

            var coordinator = Coordinator(() => CliBridgeConfigLoader.LoadFromFile(_path, _store.Current?.Config.ApiKey));
            Assert.True(coordinator.Reload(FileStamp.Capture(_path)));

            var config = _store.Current!.Config;
            Assert.Equal(CliBridgeConfig.DefaultMaxPageSizeBytes, config.MaxPageSizeBytes);
            Assert.Equal(CliBridgeConfig.DefaultMaxRequestBodySizeBytes, config.MaxRequestBodySizeBytes);
            Assert.Equal("rollback", config.WarningPolicy);
            Assert.Equal("k", config.ApiKey);
            Assert.Equal(before, File.ReadAllText(_path));
            var log = LogText();
            Assert.Contains("config_reloaded", log);
            Assert.Contains("changed=warning_policy overrides=-", log);
            Assert.Contains("config_api_key_carried_over", log);
            Assert.Equal(3, log.Split(new[] { "config_value_invalid" }, StringSplitOptions.None).Length - 1);
        }

        [Fact]
        public async Task Reload_CorruptFile_KeepsLastGood_ThenRecovers()
        {
            Bootstrap(180);
            var coordinator = Coordinator(() => CliBridgeConfigLoader.LoadFromFile(_path, _store.Current?.Config.ApiKey));

            File.WriteAllText(_path, "{\"timeout_seconds\": 5,");
            Assert.False(await Task.Run(() => coordinator.Reload(FileStamp.Capture(_path))));
            Assert.Equal(180, _store.Current!.Config.TimeoutSeconds);
            Assert.Equal(0, _store.Current.Generation);

            File.WriteAllText(_path, Json(5));
            Assert.True(await Task.Run(() => coordinator.Reload(FileStamp.Capture(_path))));
            Assert.Equal(5, _store.Current.Config.TimeoutSeconds);
            Assert.Equal(2, _store.Current.Generation);

            var log = LogText();
            Assert.Contains("config_reload_failed", log);
            Assert.Contains("reason=parse_failed", log);
            Assert.Contains("config_reloaded", log);
            Assert.Contains("changed=default_timeout_seconds", log);
            Assert.Matches("revit_thread=(True|False)", log);
        }

        [Fact]
        public void Reload_MissingFile_PublishesTheDefaultsWithThePublishedKey()
        {
            Bootstrap(7);
            _store.Apply(previous => previous.WithRuntimeOverride(CliBridgeConfigLoader.ReadOnlyKey, c => c.ReadOnly = true));
            var coordinator = Coordinator(() => CliBridgeConfigLoader.LoadFromFile(_path, _store.Current?.Config.ApiKey));

            File.Delete(_path);
            Assert.True(coordinator.Reload(FileStamp.Capture(_path)));
            var config = _store.Current!.Config;
            Assert.Equal(180, config.TimeoutSeconds);
            Assert.Equal("k", config.ApiKey);
            Assert.True(config.ReadOnly);
            Assert.Equal(1, coordinator.Reloads);
            var log = LogText();
            Assert.Contains("config_reloaded", log);
            Assert.Contains("reason=file_missing", log);
            Assert.Contains("changed=default_timeout_seconds", log);
            Assert.DoesNotContain("config_reload_failed", log);

            File.WriteAllText(_path, Json(9));
            Assert.True(coordinator.Reload(FileStamp.Capture(_path)));
            Assert.Equal(9, _store.Current.Config.TimeoutSeconds);
        }

        [Fact]
        public async Task StaleParse_DelayedA_LosesToB()
        {
            Bootstrap();
            var release = new ManualResetEventSlim(false);
            var started = new ManualResetEventSlim(false);
            var calls = 0;
            var coordinator = Coordinator(() =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    started.Set();
                    release.Wait(TimeSpan.FromSeconds(10));
                    return Values(1);
                }
                return Values(2);
            });

            var a = Task.Run(() => coordinator.Reload(FileStamp.Capture(_path)));
            Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
            Assert.True(coordinator.Reload(FileStamp.Capture(_path)));
            release.Set();
            var finished = await Task.WhenAny(a, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.Same(a, finished);

            Assert.Equal(2, _store.Current!.Config.TimeoutSeconds);
            Assert.Equal(2, _store.Current.Generation);
            Assert.Equal(1, coordinator.Reloads);
            Assert.Contains("config_reload_discarded", LogText());
        }

        [Fact]
        public void RuntimeOverride_SurvivesEveryReload_UntilRevitExits()
        {
            Bootstrap();
            var coordinator = Coordinator(() => CliBridgeConfigLoader.LoadFromFile(_path, _store.Current?.Config.ApiKey));

            _store.Apply(previous => previous.WithRuntimeOverride(CliBridgeConfigLoader.ReadOnlyKey, c => c.ReadOnly = true));
            _store.Apply(previous => previous.WithRuntimeOverride("default_timeout_seconds", c => c.TimeoutSeconds = 42));
            Assert.True(_store.Current!.Config.ReadOnly);
            Assert.Equal(42, _store.Current.Config.TimeoutSeconds);
            Assert.Equal(new[] { CliBridgeConfigLoader.ReadOnlyKey, "default_timeout_seconds" }, _store.Current.RuntimeOverrides);

            File.WriteAllText(_path, Json(7));
            Assert.True(coordinator.Reload(FileStamp.Capture(_path)));
            Assert.Equal(42, _store.Current.Config.TimeoutSeconds);
            Assert.Equal(7, _store.Current.FileConfig!.TimeoutSeconds);
            Assert.True(_store.Current.Config.ReadOnly);
            Assert.Equal(new[] { CliBridgeConfigLoader.ReadOnlyKey, "default_timeout_seconds" }, _store.Current.RuntimeOverrides);

            File.WriteAllText(_path, Json(8, readOnly: false));
            Assert.True(coordinator.Reload(FileStamp.Capture(_path)));
            Assert.Equal(42, _store.Current.Config.TimeoutSeconds);
            Assert.Equal(8, _store.Current.FileConfig!.TimeoutSeconds);
            Assert.True(_store.Current.Config.ReadOnly);
            Assert.Equal(new[] { CliBridgeConfigLoader.ReadOnlyKey, "default_timeout_seconds" }, _store.Current.RuntimeOverrides);
            Assert.Contains("overrides=read_only,default_timeout_seconds", LogText());
        }

        [Fact]
        public void Reload_KeepsTheRestartOnlyKeysRevitStartedWith_AndNamesTheDeferredOnes()
        {
            File.WriteAllText(_path,
                "{\"timeout_seconds\":180,\"api_key\":\"k\",\"allow_unsigned_plugins\":true,\"enabled\":true,\"schema_version\":\"1\"}");
            _store.Publish(new ConfigSnapshot(CliBridgeConfigLoader.LoadFromFile(_path, null)));
            var coordinator = Coordinator(() => CliBridgeConfigLoader.LoadFromFile(_path, _store.Current?.Config.ApiKey));

            File.WriteAllText(_path,
                "{\"timeout_seconds\":5,\"api_key\":\"rotated\",\"allow_unsigned_plugins\":false,\"enabled\":false,\"schema_version\":\"2\"}");
            Assert.True(coordinator.Reload(FileStamp.Capture(_path)));

            var config = _store.Current!.Config;
            Assert.Equal(5, config.TimeoutSeconds);
            Assert.True(config.AllowUnsignedPlugins);
            Assert.True(config.Enabled);
            Assert.Equal("k", config.ApiKey);
            Assert.Equal("1", config.SchemaVersion);
            Assert.Equal("rotated", _store.Current.FileConfig!.ApiKey);
            Assert.Equal("2", _store.Current.FileConfig.SchemaVersion);
            var log = LogText();
            Assert.Contains("config_key_deferred key=api_key reason=restart_required", log);
            Assert.Contains("config_key_deferred key=allow_unsigned_plugins reason=restart_required", log);
            Assert.Contains("config_key_deferred key=enabled reason=restart_required", log);
            Assert.Contains("changed=default_timeout_seconds overrides=-", log);
        }

        [Fact]
        public void Subscriber_ThatThrows_DoesNotStopTheOthers_AndIsLogged_AndUnsubscribeStopsDelivery()
        {
            Bootstrap();
            var coordinator = Coordinator(() => CliBridgeConfigLoader.LoadFromFile(_path, _store.Current?.Config.ApiKey));
            var first = 0;
            var last = 0;
            ConfigSnapshot? seenPrevious = null, seenCurrent = null;
            using (coordinator.Subscribe((p, c) => { first++; seenPrevious = p; seenCurrent = c; }))
            using (coordinator.Subscribe((_, _) => throw new InvalidOperationException("boom")))
            using (coordinator.Subscribe((_, _) => last++))
            {
                File.WriteAllText(_path, Json(3));
                Assert.True(coordinator.Reload(FileStamp.Capture(_path)));
            }

            Assert.Equal(1, first);
            Assert.Equal(1, last);
            Assert.Equal(180, seenPrevious!.Config.TimeoutSeconds);
            Assert.Equal(3, seenCurrent!.Config.TimeoutSeconds);

            File.WriteAllText(_path, Json(4));
            Assert.True(coordinator.Reload(FileStamp.Capture(_path)));
            Assert.Equal(1, first);
            Assert.Equal(1, last);

            var log = LogText();
            Assert.Single(log.Split(new[] { "config_subscriber_failed" }, StringSplitOptions.None).Skip(1));
            Assert.Contains("error=boom", log);
        }

        [Fact]
        public async Task Burst_HundredWritesInOneSecond_PublishesOnceAfterTheQuietWindow()
        {
            Bootstrap();
            const int debounceMs = 250;
            var coordinator = Coordinator(() => CliBridgeConfigLoader.LoadFromFile(_path, _store.Current?.Config.ApiKey),
                TimeSpan.FromMilliseconds(debounceMs));
            coordinator.Start();
            try
            {
                var visible = new TaskCompletionSource<(int Value, long Ticks)>(TaskCreationOptions.RunContinuationsAsynchronously);
                coordinator.Subscribe((_, current) => visible.TrySetResult((current.Config.TimeoutSeconds, DateTime.UtcNow.Ticks)));
                var publishes = 0;
                coordinator.Subscribe((_, _) => Interlocked.Increment(ref publishes));

                var lastWriteAt = 0L;
                for (var i = 1; i <= 100; i++)
                {
                    File.WriteAllText(_path, Json(i));
                    lastWriteAt = DateTime.UtcNow.Ticks;
                    await Task.Delay(10);
                }
                var (value, visibleAt) = await visible.Task;
                var latencyMs = TimeSpan.FromTicks(visibleAt - lastWriteAt).TotalMilliseconds;
                Assert.Equal(100, value);
                await Task.Delay(1500);
                Assert.Equal(1, publishes);
                Assert.Equal(1, coordinator.Reloads);
                Assert.Equal(100, _store.Current!.Config.TimeoutSeconds);
                var log = LogText();
                Assert.DoesNotContain("config_reload_failed", log);
                Assert.DoesNotContain("config_reload_superseded", log);
                _output.WriteLine($"last write to visible: {latencyMs:F0} ms (debounce {debounceMs} ms)");
                Assert.True(latencyMs >= debounceMs * 0.8 && latencyMs < debounceMs + 500, latencyMs + " ms");
            }
            finally
            {
                coordinator.Dispose();
            }
        }

        [Fact]
        public async Task TornRead_TenReadersForTenSeconds_EveryReadSelfConsistent()
        {
            _store.Publish(new ConfigSnapshot(Values(0)));
            var swapping = true;
            var swaps = 0;
            var failures = 0;
            var reads = 0;

            var swapper = Task.Run(() =>
            {
                while (swapping)
                {
                    var i = Interlocked.Increment(ref swaps);
                    _store.Apply(previous => new ConfigSnapshot(Values(i), previous.Generation + 1));
                    Thread.SpinWait(50);
                }
            });

            var readers = Enumerable.Range(0, 10).Select(_ => Task.Run(() =>
            {
                while (swapping)
                {
                    var snapshot = _store.Current!;
                    Interlocked.Increment(ref reads);
                    var config = snapshot.Config;
                    if (!snapshot.VerifyChecksum()
                        || config.Port != config.TimeoutSeconds
                        || config.TimeoutSeconds != config.MaxPageSizeBytes
                        || config.ApiKey != "k" + config.Port
                        || snapshot.Generation != config.Port)
                    {
                        Interlocked.Increment(ref failures);
                    }
                }
            })).ToArray();

            await Task.Delay(TimeSpan.FromSeconds(10));
            swapping = false;
            await swapper;
            await Task.WhenAll(readers);

            Assert.Equal(0, failures);
            Assert.True(swaps > 1000, "swaps: " + swaps);
            _output.WriteLine($"reads={reads} swaps={swaps} failures={failures}");
        }

        [Fact]
        public void ReadPath_IsOneVolatileRead_WithZeroAllocations()
        {
            _store.Publish(new ConfigSnapshot(Values(1)));
            const int iterations = 10_000_000;
            CliBridgeConfig last = null!;
            for (var i = 0; i < 100_000; i++)
                last = _store.Current!.Config;

            var bestNs = double.MaxValue;
            var bestAllocated = long.MaxValue;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var stopwatch = new Stopwatch();
                var before = GC.GetAllocatedBytesForCurrentThread();
                stopwatch.Start();
                for (var i = 0; i < iterations; i++)
                    last = _store.Current!.Config;
                stopwatch.Stop();
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                bestNs = Math.Min(bestNs, stopwatch.Elapsed.Ticks * (100.0 / iterations));
                bestAllocated = Math.Min(bestAllocated, allocated);
            }

            Assert.Equal(1, last.Port);
            Assert.Equal(0, bestAllocated);
            _output.WriteLine($"{bestNs:F2} ns per Config access over {iterations} reads, {bestAllocated} bytes allocated");
            Assert.True(bestNs < 100, bestNs + " ns per access");
        }

        private static CliBridgeConfig Values(int i) => new()
        {
            SchemaVersion = "s" + i,
            Enabled = i % 2 == 0,
            Port = i,
            TimeoutSeconds = i,
            MaxCommandQueueSize = i,
            TaskRetentionSeconds = i,
            AllowRawExecution = i % 2 == 0,
            ReadOnly = i % 3 == 0,
            RequireExpectedDocument = i % 5 == 0,
            WarningPolicy = "p" + i,
            AutoPort = i % 7 == 0,
            MaxRequestBodySizeBytes = i,
            MaxPageSizeBytes = i,
            ApiKey = "k" + i,
            AllowUnsignedPlugins = i % 11 == 0,
            TrustedPublishers = new[] { "cn" + i }
        };
    }
}
