using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RevitCliBridge;
using RevitCliBridge.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace RevitCliBridge.Tests
{
    public class ResponseFinalizerTests
    {
        private static QueuedCommand Cmd(bool dryRun = false, IReadOnlyDictionary<string, string>? resolved = null) =>
            new QueuedCommand { TaskId = "t1", Command = "create_wall", DryRun = dryRun, ResolvedUnits = resolved };

        private static Dictionary<string, string> Resolved(params (string kind, string unit)[] pairs)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (kind, unit) in pairs) map[kind] = unit;
            return map;
        }

        [Fact]
        public void ErrorResponse_CarriesResolvedUnitsEcho()
        {
            var json = CommandResponse.Error("t1", "limit must be an integer.").ToJson();
            var cmd = Cmd(resolved: Resolved(("length", "ft"), ("area", "ft2")));

            var finalized = ResponseFinalizer.Run(cmd, json, null, null, null);

            var obj = JObject.Parse(finalized.Json);
            Assert.Equal("ft", (string?)obj["units"]?["length"]);
            Assert.Equal("ft2", (string?)obj["units"]?["area"]);
        }

        [Fact]
        public void ErrorResponse_WithoutResolvedUnits_CarriesCanonicalEcho()
        {
            var json = CommandResponse.Error("t1", "no document.").ToJson();

            var finalized = ResponseFinalizer.Run(Cmd(), json, null, null, null);

            var obj = JObject.Parse(finalized.Json);
            Assert.Equal("mm", (string?)obj["units"]?["length"]);
            Assert.Equal("m2", (string?)obj["units"]?["area"]);
            Assert.Equal("m3", (string?)obj["units"]?["volume"]);
            Assert.Equal("deg", (string?)obj["units"]?["angle"]);
        }

        [Fact]
        public void Echo_Present_AndNoOtherStampDue_BodyComesBackUnchanged()
        {
            var obj = new JObject { ["task_id"] = "t1", ["status"] = "success", ["message"] = "ok", ["units"] = new JObject { ["length"] = "in" } };
            var json = obj.ToString(Newtonsoft.Json.Formatting.None);
            var before = ResponseFinalizer.TestParseCount;

            var finalized = ResponseFinalizer.Run(Cmd(), json, null, null, null);

            Assert.Equal(json, finalized.Json);
            Assert.Equal(before + 1, ResponseFinalizer.TestParseCount);
            Assert.False(finalized.IsError);
        }

        [Fact]
        public void Body_ContainingTheUnitsText_InAValue_StillGetsItsEchoStamped()
        {
            var obj = new JObject { ["task_id"] = "t1", ["status"] = "success", ["message"] = "ok", ["data"] = new JObject { ["note"] = "units" } };
            var json = obj.ToString(Newtonsoft.Json.Formatting.None);

            var finalized = ResponseFinalizer.Run(Cmd(), json, null, null, null);

            var outObj = JObject.Parse(finalized.Json);
            Assert.Equal("units", (string?)outObj["data"]?["note"]);
            Assert.Equal("mm", (string?)outObj["units"]?["length"]);
        }

        [Fact]
        public void RollbackByPolicy_KeepsData_AndStampsUnits()
        {
            var json = CommandResponse.Success("t1", new { created = 7 }).ToJson();
            var cmd = Cmd(resolved: Resolved(("length", "ft")));

            var finalized = ResponseFinalizer.Run(cmd, json, null,
                new List<string> { "walls overlap" }, null);

            var obj = JObject.Parse(finalized.Json);
            Assert.Equal("error", (string?)obj["status"]);
            Assert.Equal("rolled_back", (string?)obj["outcome"]);
            Assert.Equal("Rolled back by warning_policy=rollback: 1 warning(s): walls overlap", (string?)obj["message"]);
            Assert.NotNull(obj["data"]);
            Assert.Equal("ft", (string?)obj["units"]?["length"]);
            Assert.True(finalized.IsError);
        }

        [Fact]
        public void RollbackByPolicy_RemovesFieldsTheFreshEnvelopeNeverCarried()
        {
            var obj = new JObject
            {
                ["task_id"] = "t1",
                ["status"] = "success",
                ["message"] = "ok",
                ["data"] = new JObject { ["created"] = 7 },
                ["error_code"] = "leftover",
                ["resolved_failures"] = new JArray("x")
            };
            var json = obj.ToString(Newtonsoft.Json.Formatting.None);

            var finalized = ResponseFinalizer.Run(Cmd(), json, null,
                new List<string> { "overlap" }, null);

            var outObj = JObject.Parse(finalized.Json);
            Assert.Null(outObj["error_code"]);
            Assert.Null(outObj["resolved_failures"]);
            Assert.Null(outObj["rejection"]);
            Assert.Null(outObj["document_mismatch"]);
            Assert.Equal("rolled_back", (string?)outObj["outcome"]);
        }

        [Fact]
        public void RollbackByPolicy_RunsFirst_SoResolvedFailuresAreNotStamped()
        {
            var json = CommandResponse.Success("t1", new { created = 7 }).ToJson();

            var finalized = ResponseFinalizer.Run(Cmd(), json, null,
                new List<string> { "overlap" },
                new List<string> { "short walls resolved" });

            var obj = JObject.Parse(finalized.Json);
            Assert.Equal("rolled_back", (string?)obj["outcome"]);
            Assert.Null(obj["resolved_failures"]);
        }

        [Fact]
        public void ResolvedFailures_StampedOnSuccess_WithMessageSuffix()
        {
            var json = CommandResponse.Success("t1", new { count = 1 }).ToJson();

            var finalized = ResponseFinalizer.Run(Cmd(), json, null, null,
                new List<string> { "short wall resolved" });

            var obj = JObject.Parse(finalized.Json);
            Assert.Equal("success", (string?)obj["status"]);
            Assert.NotNull(obj["resolved_failures"]);
            Assert.Contains("Revit auto-resolved 1 error(s)", (string?)obj["message"]);
        }

        [Fact]
        public void ResolvedFailures_Skipped_WhenFieldAlreadyPresent()
        {
            var json = CommandResponse.Success("t1", new { count = 1 }, "Done", new List<string> { "already there" }).ToJson();

            var finalized = ResponseFinalizer.Run(Cmd(), json, null, null,
                new List<string> { "another" });

            var obj = JObject.Parse(finalized.Json);
            Assert.Equal("Done", (string?)obj["message"]);
            Assert.Single((JArray)obj["resolved_failures"]!);
        }

        [Fact]
        public void DryRun_MarksObjectData()
        {
            var json = CommandResponse.Success("t1", new { created = 1 }).ToJson();

            var finalized = ResponseFinalizer.Run(Cmd(dryRun: true), json, null, null, null);

            var obj = JObject.Parse(finalized.Json);
            Assert.True((bool?)obj["data"]?["dry_run"]);
        }

        [Fact]
        public void DryRun_CreatesData_WhenAbsent()
        {
            var json = CommandResponse.Success("t1", null).ToJson();

            var finalized = ResponseFinalizer.Run(Cmd(dryRun: true), json, null, null, null);

            var obj = JObject.Parse(finalized.Json);
            Assert.True((bool?)obj["data"]?["dry_run"]);
        }

        [Fact]
        public void DryRun_ArrayData_KeepsNoMark()
        {
            var obj = new JObject { ["task_id"] = "t1", ["status"] = "success", ["message"] = "ok", ["data"] = new JArray(1, 2) };
            var json = obj.ToString(Newtonsoft.Json.Formatting.None);

            var finalized = ResponseFinalizer.Run(Cmd(dryRun: true), json, null, null, null);

            var outObj = JObject.Parse(finalized.Json);
            Assert.Null(outObj["data"]!.SelectToken("dry_run"));
        }

        [Fact]
        public void DryRun_OnRolledBackBody_KeepsDryRunMark()
        {
            var json = CommandResponse.Success("t1", new { created = 1 }).ToJson();

            var finalized = ResponseFinalizer.Run(Cmd(dryRun: true), json, null,
                new List<string> { "overlap" }, null);

            var obj = JObject.Parse(finalized.Json);
            Assert.Equal("rolled_back", (string?)obj["outcome"]);
            Assert.True((bool?)obj["data"]?["dry_run"]);
        }

        [Fact]
        public void DryRun_ErrorResponse_KeepsNoMark_ButCarriesEcho()
        {
            var json = CommandResponse.Error("t1", "nope").ToJson();

            var finalized = ResponseFinalizer.Run(Cmd(dryRun: true), json, null, null, null);

            var obj = JObject.Parse(finalized.Json);
            Assert.Null(obj["data"]);
            Assert.NotNull(obj["units"]);
            Assert.True(finalized.IsError);
        }

        [Fact]
        public void Stamps_AreIdempotent_RunTwiceEqualsRunOnce()
        {
            var json = CommandResponse.Success("t1", new { count = 1 }, "Done", new List<string> { "one" }).ToJson();

            var once = ResponseFinalizer.Run(Cmd(dryRun: true), json, null, null, new List<string> { "two" });
            var twice = ResponseFinalizer.Run(Cmd(dryRun: true), once.Json, null, null, new List<string> { "two" });

            Assert.Equal(once.Json, twice.Json);
        }

        [Fact]
        public void NonJsonResult_PassesThrough_AndClassifiesAsSuccess()
        {
            const string json = "handler printed plain text";

            var finalized = ResponseFinalizer.Run(Cmd(), json, null, null, null);

            Assert.Equal(json, finalized.Json);
            Assert.False(finalized.IsError);
            Assert.Null(finalized.Outcome);
        }

        [Fact]
        public void FinalizerException_PreservesResponse()
        {
            var json = CommandResponse.Success("t1", new { length_m = 1.0 }).ToJson();
            var kinds = new Dictionary<string, string> { ["length_m"] = "not-a-kind" };

            var finalized = ResponseFinalizer.Run(Cmd(), json, kinds, null, null);

            Assert.Equal(json, finalized.Json);
            Assert.False(finalized.IsError);
        }

        [Fact]
        public void DateAndLongDecimal_LiteralsRoundTripUnchanged()
        {
            const string json = "{\"task_id\":\"t1\",\"status\":\"success\",\"message\":\"ok\"," +
                "\"data\":{\"stamp\":\"2024-01-01T00:00:00+00:00\",\"big\":1234567890123456789012345678.9}}";

            var finalized = ResponseFinalizer.Run(Cmd(resolved: Resolved(("length", "ft"))), json, null, null, null);

            Assert.Contains("2024-01-01T00:00:00+00:00", finalized.Json);
            Assert.Contains("1234567890123456789012345678.9", finalized.Json);
        }

        [Fact]
        public void FieldRewrite_AppliedExactlyOnce_ThroughTheExit()
        {
            var internalFeet = 3.280839895013123;
            var json = CommandResponse.Success("t1", new { length_m = internalFeet }).ToJson();
            var kinds = new Dictionary<string, string> { ["length_m"] = "length" };
            var cmd = Cmd(resolved: Resolved(("length", "m")));

            var finalized = ResponseFinalizer.Run(cmd, json, kinds, null, null);

            var value = (double?)JObject.Parse(finalized.Json)["data"]?["length_m"];
            Assert.NotNull(value);
            Assert.Equal(1.0, value!.Value, precision: 3);
            Assert.NotEqual(0.093, value.Value, precision: 2);
        }

        [Fact]
        public void ParseCount_AtMostOneParse_WhenEveryStampIsDue()
        {
            var json = CommandResponse.Success("t1", new { length_m = 3.280839895013123 }, "Done").ToJson();
            var kinds = new Dictionary<string, string> { ["length_m"] = "length" };
            var cmd = Cmd(dryRun: true, resolved: Resolved(("length", "m")));
            var before = ResponseFinalizer.TestParseCount;

            ResponseFinalizer.Run(cmd, json, kinds,
                new List<string> { "overlap" }, new List<string> { "resolved" });

            Assert.Equal(before + 1, ResponseFinalizer.TestParseCount);
        }

        [Fact]
        public void FinalizedResponse_ExposesClassification()
        {
            var ok = ResponseFinalizer.Run(Cmd(), CommandResponse.Success("t1", null).ToJson(), null, null, null);
            Assert.False(ok.IsError);
            Assert.Null(ok.Outcome);
            Assert.Equal("Success", ok.Message);

            var bad = ResponseFinalizer.Run(Cmd(), CommandResponse.Error("t1", "nope").ToJson(), null, null, null);
            Assert.True(bad.IsError);
            Assert.Equal("nope", bad.Message);
        }

        private static string BigPage()
        {
            var rows = new JArray();
            for (var i = 0; i < 12700; i++)
            {
                rows.Add(new JObject
                {
                    ["name"] = $"Element {i:D6}",
                    ["id"] = 100000 + i,
                    ["category"] = "Walls",
                    ["type"] = "Basic Wall: Generic - 200mm",
                    ["level"] = "Level 1",
                    ["area"] = 12.34 + i * 0.001,
                    ["volume"] = 56.78 + i * 0.001,
                    ["note"] = "generated row for the parse benchmark, padded to a realistic page size"
                });
            }
            return new JObject { ["task_id"] = "perf", ["status"] = "success", ["message"] = "Success", ["data"] = rows }
                .ToString(Newtonsoft.Json.Formatting.None);
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_TrunkPipeline_SuccessPath_Baseline()
        {
            var output = _output ?? throw new InvalidOperationException("ITestOutputHelper missing");
            var page = BigPage();
            var samples = new List<double>();
            for (var i = 0; i < 15; i++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var obj = JObject.Parse(page);
                obj["units"] = new JObject { ["length"] = "mm", ["area"] = "m2", ["volume"] = "m3", ["angle"] = "deg" };
                var written = obj.ToString(Newtonsoft.Json.Formatting.None);
                CommandResponse.IsError(page);
                CommandResponse.IsError(written);
                sw.Stop();
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            output.WriteLine($"page {page.Length} bytes; trunk pipeline median {samples[7]:F1} ms; min {samples[0]:F1}; max {samples[14]:F1}");
        }

        [Trait("Category", "Perf")]
        [Fact]
        public void Perf_ResponseFinalizer_AllStampsDue()
        {
            var output = _output ?? throw new InvalidOperationException("ITestOutputHelper missing");
            var page = BigPage();
            var cmd = Cmd(dryRun: true, resolved: Resolved(("length", "mm")));
            var resolved = new List<string> { "short wall resolved" };
            var samples = new List<double>();
            for (var i = 0; i < 15; i++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var finalized = ResponseFinalizer.Run(cmd, page, null, null, resolved);
                sw.Stop();
                Assert.True(finalized.IsError == false);
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            output.WriteLine($"page {page.Length} bytes; ResponseFinalizer median {samples[7]:F1} ms; min {samples[0]:F1}; max {samples[14]:F1}");
        }

        public ResponseFinalizerTests(ITestOutputHelper output) => _output = output;
        private readonly ITestOutputHelper _output;
    }
}
