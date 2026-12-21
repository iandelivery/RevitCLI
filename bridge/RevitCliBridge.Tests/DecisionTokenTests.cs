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

        [Fact]
        public void IsShaped_AcceptsWhatIssueGives()
        {
            for (int i = 0; i < 20; i++)
                Assert.True(DecisionToken.IsShaped(DecisionToken.Issue().Token));
            Assert.True(DecisionToken.IsShaped(new string('a', DecisionToken.Length)));
            Assert.True(DecisionToken.IsShaped(new string('Z', DecisionToken.Length)));
            Assert.True(DecisionToken.IsShaped(new string('0', DecisionToken.Length)));
            Assert.True(DecisionToken.IsShaped(new string('-', DecisionToken.Length)));
            Assert.True(DecisionToken.IsShaped(new string('_', DecisionToken.Length)));
            Assert.True(DecisionToken.IsShaped(new string('a', DecisionToken.Length - 4) + "Z0-_"));
        }

        [Theory]
        [InlineData('+')]
        [InlineData('/')]
        [InlineData('=')]
        [InlineData(' ')]
        [InlineData('.')]
        [InlineData('ä')]
        public void IsShaped_RefusesACharacterOutsideTheAlphabet(char odd)
        {
            string token = new string('a', DecisionToken.Length / 2) + odd + new string('a', DecisionToken.Length - DecisionToken.Length / 2 - 1);

            Assert.Equal(DecisionToken.Length, token.Length);
            Assert.False(DecisionToken.IsShaped(token));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("not-a-token")]
        public void IsShaped_RefusesATextOfAnotherLength(string? token)
        {
            Assert.False(DecisionToken.IsShaped(token));
            Assert.False(DecisionToken.IsShaped(new string('a', DecisionToken.Length - 1)));
            Assert.False(DecisionToken.IsShaped(new string('a', DecisionToken.Length + 1)));
        }
    }
}
