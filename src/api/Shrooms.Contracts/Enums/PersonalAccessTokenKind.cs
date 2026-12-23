namespace Shrooms.Contracts.Enums
{
    public enum PersonalAccessTokenKind
    {
        /// <summary>Made by the user in Settings, AI assistant, and pasted into a client.</summary>
        Personal = 0,

        /// <summary>
        /// An app the user connected through the MCP OAuth sign-in (e.g. a Claude connector). Its access token
        /// is short-lived and renewed with a rotating refresh token.
        /// </summary>
        OAuth = 1
    }
}
