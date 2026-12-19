using Newtonsoft.Json;
using RevitCliBridge.Models;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class RevitCommandInputTests
    {
        [Fact]
        public void Unknown_top_level_key_is_refused()
        {
            Assert.ThrowsAny<JsonException>(() =>
                JsonConvert.DeserializeObject<RevitCommandInput>("{\"command\":\"execute_raw\",\"dryRun\":true}"));
        }

        [Fact]
        public void Known_top_level_keys_still_bind()
        {
            var input = JsonConvert.DeserializeObject<RevitCommandInput>(
                "{\"command\":\"create_wall\",\"dry_run\":true,\"timeout_seconds\":30,\"async\":true,\"units\":\"project\",\"expected_document\":\"x\"}");
            Assert.NotNull(input);
            Assert.Equal("create_wall", input!.Command);
            Assert.True(input.DryRun);
            Assert.Equal(30, input.TimeoutSeconds);
            Assert.True(input.Async);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(1)]
        [InlineData(180)]
        public void TimeoutSecondsError_AbsentOrPositive_ReturnsNull(int? seconds)
        {
            Assert.Null(new RevitCommandInput { TimeoutSeconds = seconds }.TimeoutSecondsError());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void TimeoutSecondsError_ZeroOrNegative_NamesTheField(int? seconds)
        {
            var error = new RevitCommandInput { TimeoutSeconds = seconds }.TimeoutSecondsError();

            Assert.Equal("Invalid request: 'timeout_seconds' must be greater than 0.", error);
        }

        [Fact]
        public void DocumentFingerprint_BindsFromTheWire_AndOnlyAsAsha256()
        {
            var input = JsonConvert.DeserializeObject<RevitCommandInput>(
                "{\"command\":\"delete_element\",\"document_fingerprint\":\"" + DocumentFingerprint.Of("P", @"C:\p.rvt") + "\"}");

            Assert.Equal(DocumentFingerprint.Of("P", @"C:\p.rvt"), input!.Fingerprint);
            Assert.Null(input.FingerprintError());
            Assert.Null(new RevitCommandInput().FingerprintError());

            input.Fingerprint = "ABC";
            Assert.Equal("Invalid request: 'document_fingerprint' must be the sha256 of the document's title and path, 64 lowercase hex characters.", input.FingerprintError());
        }
    }
}
