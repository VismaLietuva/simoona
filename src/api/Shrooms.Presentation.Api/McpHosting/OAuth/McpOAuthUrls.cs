using System;

namespace Shrooms.Presentation.Api.McpHosting.OAuth
{
    /// <summary>
    /// Every public URL of the MCP OAuth setup, derived from configuration (ApiUrl, ClientUrl) and never from
    /// the request. The issuer is the API address with its /api path base (ApiUrl may leave it out); the
    /// protected resource is the hosted MCP endpoint under it, the address the web app's setup page shows.
    /// The API also answers without the path base, so the endpoint has a second, equivalent address.
    /// </summary>
    public sealed class McpOAuthUrls
    {
        private const string PathBase = "/api";
        private const string ProtectedResourceWellKnown = "/.well-known/oauth-protected-resource";

        private readonly string _origin;
        private readonly string _pathBeforeBase;

        private McpOAuthUrls(Uri api, Uri client)
        {
            _origin = api.GetLeftPart(UriPartial.Authority);
            var path = api.AbsolutePath.TrimEnd('/');
            _pathBeforeBase = path.EndsWith(PathBase, StringComparison.OrdinalIgnoreCase) ? path[..^PathBase.Length] : path;

            Issuer = $"{_origin}{_pathBeforeBase}{PathBase}";
            Resource = ResourceFor(viaPathBase: true);
            ProtectedResourceMetadata = ProtectedResourceMetadataFor(viaPathBase: true);
            AuthorizationEndpoint = $"{Issuer}/oauth/authorize";
            TokenEndpoint = $"{Issuer}/oauth/token";
            RegistrationEndpoint = $"{Issuer}/oauth/register";
            ConsentPage = $"{client.GetLeftPart(UriPartial.Path).TrimEnd('/')}/oauth/consent";
        }

        public string Issuer { get; }

        /// <summary>The canonical MCP endpoint URI: the RFC 8707 resource tokens are issued for.</summary>
        public string Resource { get; }

        public string ProtectedResourceMetadata { get; }

        public string AuthorizationEndpoint { get; }

        public string TokenEndpoint { get; }

        public string RegistrationEndpoint { get; }

        /// <summary>The web app page where the user signs in and approves or denies.</summary>
        public string ConsentPage { get; }

        public static bool TryCreate(string apiUrl, string clientUrl, out McpOAuthUrls urls)
        {
            urls = null;
            if (!IsHttpUrl(apiUrl, out var api) || !IsHttpUrl(clientUrl, out var client))
            {
                return false;
            }

            urls = new McpOAuthUrls(api, client);
            return true;
        }

        /// <summary>The MCP endpoint's address, with or without the /api path base, as the client connected to it.</summary>
        public string ResourceFor(bool viaPathBase)
        {
            return $"{_origin}{_pathBeforeBase}{(viaPathBase ? PathBase : string.Empty)}{HostedMcpExtensions.Path}";
        }

        /// <summary>RFC 9728 §3.1: the well-known segment goes between the host and the resource's path.</summary>
        public string ProtectedResourceMetadataFor(bool viaPathBase)
        {
            return $"{_origin}{ProtectedResourceWellKnown}{new Uri(ResourceFor(viaPathBase)).AbsolutePath}";
        }

        /// <summary>Which address a protected-resource metadata request asked about, from the path after the well-known segment.</summary>
        public bool IsMetadataPathViaPathBase(string pathAfterWellKnown)
        {
            var asked = "/" + (pathAfterWellKnown ?? string.Empty).Trim('/');
            return !string.Equals(asked, new Uri(ResourceFor(viaPathBase: false)).AbsolutePath, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The resource a client names matches ours, ignoring a trailing slash, the /api path base and the case of scheme and host.</summary>
        public bool IsOurResource(string resource)
        {
            if (!Uri.TryCreate(resource?.Trim(), UriKind.Absolute, out var named) || !string.IsNullOrEmpty(named.Query) || !string.IsNullOrEmpty(named.Fragment))
            {
                return false;
            }

            var path = named.AbsolutePath.TrimEnd('/');
            return string.Equals(named.GetLeftPart(UriPartial.Authority), _origin, StringComparison.OrdinalIgnoreCase) &&
                   (string.Equals(path, new Uri(ResourceFor(true)).AbsolutePath, StringComparison.Ordinal) ||
                    string.Equals(path, new Uri(ResourceFor(false)).AbsolutePath, StringComparison.Ordinal));
        }

        private static bool IsHttpUrl(string value, out Uri uri)
        {
            return Uri.TryCreate(value?.Trim(), UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        }
    }
}
