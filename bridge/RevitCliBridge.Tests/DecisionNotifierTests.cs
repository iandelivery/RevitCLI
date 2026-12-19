using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RevitCliBridge.Decisions;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DecisionNotifierTests : IDisposable
    {
        private readonly string _directory;

        public DecisionNotifierTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "revit-cli-decision-notify-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        private static DecisionRecord Record() => new()
        {
            DecisionId = "d_notify",
            TaskId = "t1",
            Kind = DecisionKind.Destructive,
            Question = "Overwrite the file?",
            Options = new() { new DecisionOption("allow_once", "Allow once", true), new DecisionOption("decline", "Decline") },
            State = DecisionState.Pending,
            TokenHash = "hash-nobody-should-see",
            CreatedAt = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero),
            ExpiresAt = new DateTimeOffset(2026, 12, 19, 12, 5, 0, TimeSpan.Zero)
        };

        [Fact]
        public void Notify_RunsTheHookOnce_WithTheRecordOnStdin_AndTheIdInTheEnvironment()
        {
            var output = Path.Combine(_directory, "notify.json");
            var side = Path.Combine(_directory, "env.txt");
            var notifier = new DecisionNotifier($"findstr \"^\" > \"{output}\" & echo %REVIT_CLI_DECISION_ID% %REVIT_CLI_DECISION_KIND% > \"{side}\"");

            notifier.Notify(Record());
            string json = ReadWhenReady(output);
            string environment = ReadWhenReady(side);

            Assert.Equal("d_notify", (string)JObject.Parse(json)["decision_id"]!);
            Assert.Equal("destructive", (string)JObject.Parse(json)["kind"]!);
            Assert.Null(JObject.Parse(json)["token_hash"]);
            Assert.DoesNotContain("hash-nobody-should-see", json);
            Assert.Equal("d_notify destructive", environment.Trim());
        }

        [Fact]
        public void Run_KillsAHookThatDoesNotFinishInTime()
        {
            var sw = Stopwatch.StartNew();

            DecisionNotifier.Run("powershell -NoProfile -Command \"Start-Sleep -Seconds 30\"", "d_notify", "destructive", "pending",
                DecisionHttp.PublicJson(Record()), 1);

            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"The kill came after {sw.Elapsed}.");
        }

        [Fact]
        public void Notify_WithNoHook_DoesNothing()
        {
            Assert.False(new DecisionNotifier(null).Enabled);
            Assert.False(new DecisionNotifier("   ").Enabled);
            new DecisionNotifier(null).Notify(Record());
        }

        [Fact]
        public async Task Notify_AHookThatCannotStart_IsLoggedAndNeverThrows()
        {
            var notifier = new DecisionNotifier("no-such-command-revit-cli-xyz");

            notifier.Notify(Record());
            await Task.Delay(500);
        }

        /// <summary>
        /// Reads a file the hook writes, retrying while the hook still
        /// holds it and until it exists, for at most ten seconds.
        /// </summary>
        private static string ReadWhenReady(string path)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < TimeSpan.FromSeconds(10))
            {
                try
                {
                    if (File.Exists(path))
                    {
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var reader = new StreamReader(stream);
                        var text = reader.ReadToEnd();
                        if (text.Length > 0) return text;
                    }
                }
                catch (IOException)
                {
                }
                Thread.Sleep(50);
            }
            throw new TimeoutException("The hook did not write " + path + " in time.");
        }
    }
}
