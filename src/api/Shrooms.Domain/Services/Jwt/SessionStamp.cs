using System;
using Shrooms.Domain.Services.PersonalAccessTokens;

namespace Shrooms.Domain.Services.Jwt
{
    /// <summary>
    /// Ties a session to the user's security stamp. The stamp changes on a password reset, and also when a
    /// login provider is unlinked or an administrator changes the user's email. The session itself stays
    /// valid until it expires, but it can no longer make tokens or connect apps that outlive it.
    /// </summary>
    public static class SessionStamp
    {
        /// <summary>A hash: anyone can read a JWT, and Identity derives one-time codes from the stamp itself.</summary>
        public static string Of(string securityStamp)
        {
            return PersonalAccessTokenFormat.Hash(securityStamp ?? string.Empty);
        }

        /// <summary>False as well for a session from before sessions carried a stamp.</summary>
        public static bool Matches(string sessionStamp, string securityStamp)
        {
            return string.Equals(sessionStamp, Of(securityStamp), StringComparison.Ordinal);
        }
    }
}
