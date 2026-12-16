using System;

namespace Shrooms.Presentation.Common.Filters
{
    /// <summary>
    /// Endpoint metadata read by PersonalAccessTokenGuardMiddleware. When a class and an action both
    /// carry one, the action's wins (ASP.NET Core lists action metadata after controller metadata).
    /// </summary>
    public interface IPersonalAccessTokenPolicy
    {
        bool AllowsPersonalAccessToken { get; }
    }

    /// <summary>
    /// A request signed in with a personal access token is refused here with 403, whatever the token's
    /// scope. Put it on endpoints that hand out or change credentials (passwords, logins, impersonation,
    /// new tokens) or reach outside Simoona (sending email), so a leaked token cannot be turned into a
    /// stronger one.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class DisallowPersonalAccessTokenAttribute : Attribute, IPersonalAccessTokenPolicy
    {
        public bool AllowsPersonalAccessToken => false;
    }

    /// <summary>Re-opens one action inside a controller marked DisallowPersonalAccessToken.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class AllowPersonalAccessTokenAttribute : Attribute, IPersonalAccessTokenPolicy
    {
        public bool AllowsPersonalAccessToken => true;
    }

    /// <summary>
    /// Lets read-only personal access tokens use any HTTP method here, for endpoints that enforce the token's
    /// scope themselves. The hosted MCP endpoint is one: every MCP message is a POST, but each tool call goes
    /// back through the API with the same token, where read-only tokens are still kept to GET.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class PersonalAccessTokenAnyMethodAttribute : Attribute
    {
    }
}
