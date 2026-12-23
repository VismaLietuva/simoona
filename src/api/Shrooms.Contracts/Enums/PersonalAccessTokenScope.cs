namespace Shrooms.Contracts.Enums
{
    public enum PersonalAccessTokenScope
    {
        /// <summary>GET and HEAD requests only.</summary>
        ReadOnly = 0,

        /// <summary>Everything the owner may do, except the endpoints marked DisallowPersonalAccessToken.</summary>
        ReadWrite = 1
    }
}
