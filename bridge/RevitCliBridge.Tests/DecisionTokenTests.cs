using System;
using System.Linq;
using RevitCliBridge.Decisions;
using Xunit;

namespace RevitCliBridge.Tests
{
    public sealed class DecisionTokenTests
    {
        [Fact]
        public void Issue_ReturnsFortyThreeUrlSafeCharacters_WithoutPadding()
        {
            var (token, hash) = DecisionToken.Issue();

            Assert.Equal(43, token.Length);
            Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
            Assert.DoesNotContain("=", token);
            Assert.Equal(DecisionToken.HashOf(token), hash);
        }

        [Fact]
        public void Issue_Twice_ReturnsTwoDifferentTokens()
        {
            var first = DecisionToken.Issue();
            var second = DecisionToken.Issue();

            Assert.NotEqual(first.Token, second.Token);
            Assert.NotEqual(first.Hash, second.Hash);
        }

        [Fact]
        public void HashOf_IsTheLowercaseHexSha256OfTheUtf8Bytes()
        {
            string hash = DecisionToken.HashOf("abc");

            Assert.Equal(64, hash.Length);
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash);
            Assert.Equal(hash, hash.ToLowerInvariant());
            Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", DecisionToken.HashOf(string.Empty));
        }

        [Fact]
        public void HashOf_IsDeterministic_ForTheSameToken()
        {
            string token = DecisionToken.Issue().Token;

            Assert.Equal(DecisionToken.HashOf(token), DecisionToken.HashOf(token));
            Assert.NotEqual(DecisionToken.HashOf(token), DecisionToken.HashOf(token + "x"));
        }

        [Fact]
        public void Matches_TrueOnlyForTheTokenBehindTheHash()
        {
            var (token, hash) = DecisionToken.Issue();

            Assert.True(DecisionToken.Matches(token, hash));
            Assert.False(DecisionToken.Matches(token + "0", hash));
            Assert.False(DecisionToken.Matches(token, DecisionToken.Issue().Hash));
            Assert.False(DecisionToken.Matches(token, string.Empty));
            Assert.False(DecisionToken.Matches(token, hash.ToUpperInvariant()));
        }

        [Fact]
        public void FailureLimit_IsFive()
        {
            Assert.Equal(5, DecisionToken.FailureLimit);
        }
    }
}
