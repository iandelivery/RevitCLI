using System;
using System.Collections.Generic;
using RevitCliBridge.Decisions;
using RevitCliBridge.Models;

namespace RevitCliBridge.Transport
{
    /// <summary>
    /// Authentication policy for the HTTP API: decides which paths require a
    /// Bearer token. Public paths stay open so clients can discover and probe
    /// the bridge before presenting credentials.
    /// </summary>
    public static class AuthPolicy
    {
        private static readonly HashSet<string> PublicPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "/api/health",
            "/api/identity",
            "/api/auth/status"
        };

        /// <summary>
        /// Returns true if the given path requires Bearer token authentication.
        /// Public paths (health, identity, auth status) are always open.
        /// Non-/api paths (e.g. static files) do not require auth either.
        /// </summary>
        public static bool IsAuthRequired(string path)
        {
            if (!CliBridgeConfigLoader.IsAuthEnabled)
                return false;
            if (PublicPaths.Contains(path))
                return false;
            return path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True for <c>POST /api/decisions/{id}/decide</c> when the bearer
        /// has the shape of a decision token
        /// (<see cref="DecisionToken.IsShaped"/>): the one way a caller
        /// reaches the handler without the API key, to answer with the
        /// decision's single-use token. The handler checks the token against
        /// the decision and counts the failures; a wrong token still
        /// answers 401. A bearer of any other shape is refused at the gate
        /// like on every other path, so it is never counted and cannot burn
        /// the token.
        /// </summary>
        public static bool AcceptsDecisionToken(string path, string method, string? authorization) =>
            string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)
            && path.StartsWith("/api/decisions/", StringComparison.OrdinalIgnoreCase)
            && path.EndsWith("/decide", StringComparison.OrdinalIgnoreCase)
            && DecisionToken.IsShaped(BearerOf(authorization));

        /// <summary>
        /// The bearer of an Authorization header without the
        /// <c>Bearer</c> scheme, or null when the header is empty or names
        /// no token.
        /// </summary>
        internal static string? BearerOf(string? header)
        {
            if (string.IsNullOrWhiteSpace(header)) return null;
            string text = header!.Trim();
            if (text.StartsWith("Bearer", StringComparison.OrdinalIgnoreCase) && (text.Length == 6 || text[6] == ' '))
                text = text.Substring(6).Trim();
            return text.Length == 0 ? null : text;
        }
    }
}
