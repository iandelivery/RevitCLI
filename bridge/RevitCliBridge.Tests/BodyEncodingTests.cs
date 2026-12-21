using System.Text;
using Xunit;
using RevitCliBridge.Transport;

namespace RevitCliBridge.Tests
{
    /// <summary>
    /// A JSON body is UTF-8 unless its Content-Type names a charset. Read
    /// with the ANSI codepage instead, a Chinese path arrives as mojibake
    /// and the file is not found (#330).
    /// </summary>
    public class BodyEncodingTests
    {
        private const string Chinese = "公制通用模型.rft";
        private static readonly string Json = "{\"path\":\"" + Chinese + "\"}";

        [Theory]
        [InlineData(null)]
        [InlineData("application/json")]
        [InlineData("application/json; charset=utf-8")]
        [InlineData("application/json;charset=UTF-8")]
        [InlineData("application/json; charset=\"utf-8\"")]
        [InlineData("application/json; charset=nosuch-charset")]
        [InlineData("text/plain")]
        public void WithoutANamedCharset_AUtf8BodyDecodesIntact(string? contentType)
        {
            var bytes = Encoding.UTF8.GetBytes(Json);

            Assert.Equal(Json, BodyEncoding.Resolve(contentType).GetString(bytes));
        }

        [Fact]
        public void ANamedCharset_IsHonored()
        {
            var gbk = Encoding.GetEncoding("gbk");
            var bytes = gbk.GetBytes(Json);

            Assert.Equal(Json, BodyEncoding.Resolve("application/json; charset=gbk").GetString(bytes));
        }

        [Fact]
        public void Utf8BytesUnderTheAnsiCodepage_DoNotDecodeIntact()
        {
            var bytes = Encoding.UTF8.GetBytes(Json);

            Assert.NotEqual(Json, Encoding.GetEncoding("gbk").GetString(bytes));
        }
    }
}
