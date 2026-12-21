using System;
using RevitCliBridge.Decisions;
using RevitCliBridge.Transport;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class AuthPolicyTests
    {
        private const string Decide = "/api/decisions/d_1/decide";

        [Theory]
        [InlineData(Decide, "POST", true)]
        [InlineData(Decide, "post", true)]
        [InlineData(Decide, "GET", false)]
        [InlineData("/api/decisions/d_1", "POST", false)]
        [InlineData("/api/decisions", "POST", false)]
        [InlineData("/api/decisions/d_1/x/decide", "POST", true)]
        [InlineData("/api/decisions/d_1/decide/again", "POST", false)]
        [InlineData("/api/task/d_1/decide", "POST", false)]
        [InlineData("/api/execute", "POST", false)]
        public void AcceptsDecisionToken_OnlyTheDecidePath_ForATokenShapedBearer(string path, string method, bool expected)
        {
            Assert.Equal(expected, AuthPolicy.AcceptsDecisionToken(path, method, "Bearer " + DecisionToken.Issue().Token));
        }

        [Fact]
        public void AcceptsDecisionToken_NeedsABearerShapedLikeADecisionToken()
        {
            string token = DecisionToken.Issue().Token;

            Assert.True(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer " + token));
            Assert.True(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "bearer " + token));
            Assert.True(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "  Bearer   " + token + "  "));
            Assert.True(AuthPolicy.AcceptsDecisionToken(Decide, "POST", token));

            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", null));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", ""));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer"));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer "));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer wrong"));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer " + new string('a', DecisionToken.Length - 1)));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer " + new string('a', DecisionToken.Length + 1)));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer " + new string('a', DecisionToken.Length - 1) + "="));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer " + new string('a', DecisionToken.Length - 1) + "+"));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer " + new string('a', DecisionToken.Length / 2) + " " + new string('a', DecisionToken.Length - DecisionToken.Length / 2 - 1)));
            Assert.False(AuthPolicy.AcceptsDecisionToken(Decide, "POST", "Bearer " + new string('a', DecisionToken.Length - 1) + "é"));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("", null)]
        [InlineData("   ", null)]
        [InlineData("Bearer", null)]
        [InlineData("Bearer ", null)]
        [InlineData("Bearer abc", "abc")]
        [InlineData("bearer abc", "abc")]
        [InlineData("  Bearer   abc  ", "abc")]
        [InlineData("abc", "abc")]
        public void BearerOf_StripsTheScheme_AndNamesNoTokenForAnEmptyOne(string? header, string? expected)
        {
            Assert.Equal(expected, AuthPolicy.BearerOf(header));
        }
    }
}
