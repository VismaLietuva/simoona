using System;
using System.Security.Cryptography;
using System.Text;
using Shrooms.Contracts.Constants;

namespace Shrooms.Domain.Services.PersonalAccessTokens
{
    /// <summary>
    /// Tokens look like <c>smn_pat_{tenant}_{64 lowercase hex chars}</c>. Each tenant has its own
    /// database and the token rows live there, so the tenant has to be readable before the lookup.
    /// The secret is hex, so the last underscore always separates it from the tenant.
    /// </summary>
    public static class PersonalAccessTokenFormat
    {
        private const int SecretLength = PersonalAccessTokenConstants.SecretByteLength * 2;

        public static bool HasPrefix(string value)
        {
            return HasPrefix(value, PersonalAccessTokenConstants.TokenPrefix);
        }

        public static string Create(string tenantKey)
        {
            return Create(PersonalAccessTokenConstants.TokenPrefix, tenantKey);
        }

        public static bool TryGetTenant(string token, out string tenantKey)
        {
            return TryGetTenant(PersonalAccessTokenConstants.TokenPrefix, token, out tenantKey);
        }

        /// <summary>An OAuth refresh token: <c>smn_ort_{tenant}_{secret}</c>, the same shape with another prefix.</summary>
        public static string CreateRefreshToken(string tenantKey)
        {
            return Create(PersonalAccessTokenConstants.RefreshTokenPrefix, tenantKey);
        }

        public static bool TryGetRefreshTokenTenant(string token, out string tenantKey)
        {
            return TryGetTenant(PersonalAccessTokenConstants.RefreshTokenPrefix, token, out tenantKey);
        }

        private static bool HasPrefix(string value, string prefix)
        {
            return value != null && value.StartsWith(prefix, StringComparison.Ordinal);
        }

        private static string Create(string prefix, string tenantKey)
        {
            if (!IsValidTenantKey(tenantKey))
            {
                throw new ArgumentException("Tenant key must be non-empty and must not contain whitespace.", nameof(tenantKey));
            }

            var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(PersonalAccessTokenConstants.SecretByteLength));
            return $"{prefix}{tenantKey}_{secret}";
        }

        private static bool TryGetTenant(string prefix, string token, out string tenantKey)
        {
            tenantKey = null;

            if (!HasPrefix(token, prefix))
            {
                return false;
            }

            var separator = token.LastIndexOf('_');
            var tenantStart = prefix.Length;
            if (separator <= tenantStart || token.Length - separator - 1 != SecretLength)
            {
                return false;
            }

            for (var i = separator + 1; i < token.Length; i++)
            {
                if (!char.IsAsciiHexDigitLower(token[i]))
                {
                    return false;
                }
            }

            var tenant = token.Substring(tenantStart, separator - tenantStart);
            if (!IsValidTenantKey(tenant))
            {
                return false;
            }

            tenantKey = tenant;
            return true;
        }

        /// <summary>The secret has 256 random bits, so a plain SHA-256 is enough; no salt or slow hash needed.</summary>
        public static string Hash(string token)
        {
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        }

        private static bool IsValidTenantKey(string tenantKey)
        {
            if (string.IsNullOrEmpty(tenantKey))
            {
                return false;
            }

            foreach (var c in tenantKey)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
