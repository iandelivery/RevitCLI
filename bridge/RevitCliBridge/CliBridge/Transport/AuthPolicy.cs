using System;
using System.Collections.Generic;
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
        /// True for <c>POST /api/decisions/{id}/decide</c>, the one path a
        /// caller may reach with a decision's single-use token instead of
        /// the API key. The handler checks the token against the decision
        /// and counts the failures; a wrong token still answers 401.
        /// </summary>
        public static bool AcceptsDecisionToken(string path, string method) =>
            string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)
            && path.StartsWith("/api/decisions/", StringComparison.OrdinalIgnoreCase)
            && path.EndsWith("/decide", StringComparison.OrdinalIgnoreCase);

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

        /// <summary>
        /// The token path with the bearer in hand: the decide path for a
        /// caller whose bearer is checked against the decision's token.
        /// </summary>
        public static bool AcceptsDecisionToken(string path, string method, string? authorization) =>
            AcceptsDecisionToken(path, method);
    }
}
