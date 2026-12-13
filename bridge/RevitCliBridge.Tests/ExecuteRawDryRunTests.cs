using Newtonsoft.Json.Linq;
using RevitCliBridge.Abstractions;
using Xunit;

namespace RevitCliBridge.Tests
{
    public class ExecuteRawDryRunTests
    {
        private static JObject Run(string? compileErrors, bool hasActiveDocument)
        {
            var json = ExecuteRawDryRun.Response("t1", "csharp", 12, compileErrors, hasActiveDocument);
            return JObject.Parse(json);
        }

        [Fact]
        public void Failed_compilation_answers_the_compile_error()
        {
            var r = Run("error CS1002: ; expected", hasActiveDocument: true);
            Assert.Equal("error", (string?)r["status"]);
            Assert.StartsWith("C# compilation failed:", (string?)r["message"]);
        }

        [Fact]
        public void Closed_document_answers_the_real_run_error()
        {
            var r = Run(null, hasActiveDocument: false);
            Assert.Equal("error", (string?)r["status"]);
            Assert.Equal("Active document not found.", (string?)r["message"]);
            Assert.Null(r["data"]);
        }

        [Fact]
        public void Compiled_code_with_a_document_answers_success_without_executing()
        {
            var r = Run(null, hasActiveDocument: true);
            Assert.Equal("success", (string?)r["status"]);
            var data = Assert.IsType<JObject>(r["data"]);
            Assert.Equal(true, (bool?)data["dry_run"]);
            Assert.Equal(12, (int?)data["code_length"]);
            Assert.Equal("csharp", (string?)data["language"]);
            Assert.False(data.ContainsKey("result"));
            Assert.False(data.ContainsKey("output"));
        }
    }
}
