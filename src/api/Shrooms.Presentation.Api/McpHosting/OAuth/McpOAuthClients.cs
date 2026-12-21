using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Shrooms.Domain.Services.PersonalAccessTokens;

namespace Shrooms.Presentation.Api.McpHosting.OAuth
{
    /// <summary>An OAuth client of the MCP sign-in, however it identified itself.</summary>
    public sealed class McpOAuthClient
    {
        public string ClientId { get; init; }

        public string Name { get; init; }

        public string Uri { get; init; }

        public IReadOnlyList<string> RedirectUris { get; init; }

        /// <summary>"none" (public client using PKCE only), "client_secret_post" or "client_secret_basic".</summary>
        public string TokenEndpointAuthMethod { get; init; }

        /// <summary>SHA-256 of the client secret, for confidential clients.</summary>
        public string SecretHash { get; init; }

        public bool IsConfidential => SecretHash != null;
    }

    /// <summary>
    /// Resolves and registers OAuth clients without a database (there is no organization yet at this point):
    /// dynamically registered clients (RFC 7591) get a sealed client_id that carries their registration, and
    /// clients identified by an https URL are read from their Client ID Metadata Document.
    /// </summary>
    public sealed class McpOAuthClients
    {
        public const string RegisteredClientPrefix = "smn_client_";
        public const string MetadataHttpClientName = "SimoonaMcpOAuthClientMetadata";
        public const int MaxRedirectUris = 10;
        public const int MaxClientNameLength = 100;
        public const int MaxUriLength = 512;
        public const int MaxClientIdLength = 4096;

        private static readonly TimeSpan RegistrationLifetime = TimeSpan.FromDays(3650);
        private static readonly TimeSpan MetadataCacheTime = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan FailedMetadataCacheTime = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan MetadataFetchDeadline = TimeSpan.FromSeconds(5);
        private static readonly McpOAuthClient NoClient = new McpOAuthClient();
        private static readonly string[] AuthMethods = { "none", "client_secret_post", "client_secret_basic" };
        private static readonly HashSet<string> ForbiddenSchemes = new(StringComparer.OrdinalIgnoreCase)
        {
            "javascript", "data", "file", "vbscript", "ftp", "ws", "wss", "about", "blob"
        };

        private readonly McpOAuthProtector _protector;
        private readonly IHttpClientFactory _httpClientFactory;

        // Its own bounded cache: the client ids it holds come from anonymous requests.
        private readonly MemoryCache _cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 1000 });

        public McpOAuthClients(McpOAuthProtector protector, IHttpClientFactory httpClientFactory)
        {
            _protector = protector;
            _httpClientFactory = httpClientFactory;
        }

        /// <summary>The registration, or an RFC 7591 error ("invalid_redirect_uri", "invalid_client_metadata").</summary>
        public (McpOAuthClient Client, string Secret, string Error, string Description) Register(
            IReadOnlyList<string> redirectUris,
            string clientName,
            string clientUri,
            string tokenEndpointAuthMethod,
            IReadOnlyList<string> grantTypes,
            IReadOnlyList<string> responseTypes)
        {
            if (redirectUris == null || redirectUris.Count == 0 || redirectUris.Count > MaxRedirectUris)
            {
                return (null, null, "invalid_redirect_uri", $"Give 1 to {MaxRedirectUris} redirect_uris.");
            }

            var uris = redirectUris.Select(uri => uri?.Trim()).Where(uri => !string.IsNullOrEmpty(uri)).Distinct(StringComparer.Ordinal).ToList();
            if (uris.Count == 0)
            {
                return (null, null, "invalid_redirect_uri", $"Give 1 to {MaxRedirectUris} redirect_uris.");
            }

            var badUri = uris.FirstOrDefault(uri => ValidateRedirectUri(uri) != null);
            if (badUri != null)
            {
                return (null, null, "invalid_redirect_uri", $"{badUri}: {ValidateRedirectUri(badUri)}");
            }

            var method = string.IsNullOrWhiteSpace(tokenEndpointAuthMethod) ? "none" : tokenEndpointAuthMethod.Trim();
            if (!AuthMethods.Contains(method, StringComparer.Ordinal))
            {
                return (null, null, "invalid_client_metadata", $"token_endpoint_auth_method must be one of: {string.Join(", ", AuthMethods)}.");
            }

            if (grantTypes != null && grantTypes.Any(type => type != "authorization_code" && type != "refresh_token"))
            {
                return (null, null, "invalid_client_metadata", "Only the authorization_code and refresh_token grant types are supported.");
            }

            if (responseTypes != null && responseTypes.Any(type => type != "code"))
            {
                return (null, null, "invalid_client_metadata", "Only the code response type is supported.");
            }

            string normalizedClientUri = null;
            if (!string.IsNullOrWhiteSpace(clientUri))
            {
                if (clientUri.Length > MaxUriLength || !System.Uri.TryCreate(clientUri.Trim(), UriKind.Absolute, out var parsedUri) || parsedUri.Scheme != System.Uri.UriSchemeHttps)
                {
                    return (null, null, "invalid_client_metadata", "client_uri must be an https URL.");
                }

                normalizedClientUri = parsedUri.ToString();
            }

            var secret = method == "none" ? null : Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var registration = new Registration
            {
                Name = Trim(clientName, MaxClientNameLength),
                Uri = normalizedClientUri,
                RedirectUris = uris,
                Method = method,
                SecretHash = secret == null ? null : PersonalAccessTokenFormat.Hash(secret),
            };

            var clientId = RegisteredClientPrefix + _protector.Protect(McpOAuthProtector.ClientPurpose, registration, RegistrationLifetime);
            if (clientId.Length > MaxClientIdLength)
            {
                return (null, null, "invalid_client_metadata", "The registration is too large.");
            }

            return (ToClient(clientId, registration), secret, null, null);
        }

        public async Task<McpOAuthClient> ResolveAsync(string clientId, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(clientId) || clientId.Length > MaxClientIdLength)
            {
                return null;
            }

            if (clientId.StartsWith(RegisteredClientPrefix, StringComparison.Ordinal))
            {
                return _protector.TryUnprotect<Registration>(McpOAuthProtector.ClientPurpose, clientId[RegisteredClientPrefix.Length..], out var registration)
                    ? ToClient(clientId, registration)
                    : null;
            }

            return IsMetadataDocumentUrl(clientId) ? await FetchMetadataDocumentAsync(clientId, cancellationToken) : null;
        }

        /// <summary>Null when the redirect URI is acceptable, otherwise why not.</summary>
        public static string ValidateRedirectUri(string value)
        {
            if (value == null || value.Length > MaxUriLength)
            {
                return $"must be at most {MaxUriLength} characters";
            }

            if (!System.Uri.TryCreate(value, UriKind.Absolute, out var uri))
            {
                return "not an absolute URI";
            }

            if (!string.IsNullOrEmpty(uri.Fragment))
            {
                return "must not contain a fragment";
            }

            if (ForbiddenSchemes.Contains(uri.Scheme))
            {
                return "this scheme is not allowed";
            }

            if (uri.Scheme == System.Uri.UriSchemeHttp && !IsLoopbackHost(uri.Host))
            {
                return "plain http is only allowed for localhost";
            }

            if ((uri.Scheme == System.Uri.UriSchemeHttp || uri.Scheme == System.Uri.UriSchemeHttps) && !string.IsNullOrEmpty(uri.UserInfo))
            {
                return "must not contain user information";
            }

            return null;
        }

        /// <summary>
        /// Whether the redirect URI an authorization request names is one the client registered: an exact
        /// match, or, for a plain-http loopback redirect, the same address on any port. Native apps such as
        /// Claude Code register http://localhost/callback and listen on a free port they pick each time,
        /// which RFC 8252 §7.3 requires the server to accept. Host, path and query must still match exactly.
        /// </summary>
        public static bool RedirectMatches(string registered, string requested)
        {
            if (string.IsNullOrEmpty(registered) || string.IsNullOrEmpty(requested))
            {
                return false;
            }

            if (string.Equals(registered, requested, StringComparison.Ordinal))
            {
                return true;
            }

            if (!System.Uri.TryCreate(registered, UriKind.Absolute, out var expected) ||
                !System.Uri.TryCreate(requested, UriKind.Absolute, out var actual) ||
                expected.Scheme != System.Uri.UriSchemeHttp ||
                actual.Scheme != System.Uri.UriSchemeHttp ||
                !IsLoopbackHost(expected.Host) ||
                ValidateRedirectUri(requested) != null)
            {
                return false;
            }

            return string.Equals(expected.Host, actual.Host, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(expected.AbsolutePath, actual.AbsolutePath, StringComparison.Ordinal) &&
                   string.Equals(expected.Query, actual.Query, StringComparison.Ordinal);
        }

        /// <summary>A Client ID Metadata Document URL: https, with a path, no fragment and no user information.</summary>
        public static bool IsMetadataDocumentUrl(string clientId)
        {
            return clientId != null && clientId.Length <= MaxUriLength &&
                   System.Uri.TryCreate(clientId, UriKind.Absolute, out var uri) &&
                   uri.Scheme == System.Uri.UriSchemeHttps &&
                   uri.AbsolutePath.Length > 1 &&
                   string.IsNullOrEmpty(uri.Fragment) &&
                   string.IsNullOrEmpty(uri.UserInfo);
        }

        /// <summary>Addresses a metadata fetch may connect to: public unicast only (no loopback, private, link-local, etc.).</summary>
        public static bool IsPublicAddress(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
                address.Equals(IPAddress.Broadcast) || address.Equals(IPAddress.IPv6None))
            {
                return false;
            }

            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = address.GetAddressBytes();
                return !(b[0] == 0 || b[0] == 10 || b[0] == 127 ||
                         (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||
                         (b[0] == 169 && b[1] == 254) ||
                         (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                         (b[0] == 192 && b[1] == 168) ||
                         (b[0] == 192 && b[1] == 0 && b[2] == 0) ||
                         (b[0] == 198 && (b[1] == 18 || b[1] == 19)) ||
                         b[0] >= 224);
            }

            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var b = address.GetAddressBytes();
                var ipv4Compatible = b.Take(12).All(octet => octet == 0);
                var nat64 = b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b;
                var sixToFour = b[0] == 0x20 && b[1] == 0x02;
                var teredo = b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00;
                var discard = b[0] == 0x01 && b[1] == 0x00 && b.Skip(2).Take(6).All(octet => octet == 0);

                // These embed or route to IPv4 (or nowhere), so the IPv4 checks above would be bypassed.
                return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6UniqueLocal ||
                         (b[0] & 0xfe) == 0xfc || ipv4Compatible || nat64 || sixToFour || teredo || discard);
            }

            return false;
        }

        /// <summary>Connects only to public addresses, so a metadata URL cannot reach the internal network.</summary>
        public static async ValueTask<Stream> ConnectToPublicAddressAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
            var allowed = addresses.Where(IsPublicAddress).ToList();
            if (allowed.Count == 0 || allowed.Count != addresses.Length)
            {
                throw new HttpRequestException($"Client metadata host {context.DnsEndPoint.Host} does not resolve to public addresses only.");
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed.ToArray(), context.DnsEndPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        /// <summary>Validates a fetched Client ID Metadata Document; null when it is not acceptable.</summary>
        public static McpOAuthClient FromMetadataDocument(string clientId, string json)
        {
            MetadataDocument document;
            try
            {
                document = JsonSerializer.Deserialize<MetadataDocument>(json);
            }
            catch (JsonException)
            {
                return null;
            }

            if (document == null || !string.Equals(document.ClientId, clientId, StringComparison.Ordinal))
            {
                return null;
            }

            var uris = (document.RedirectUris ?? new List<string>()).Where(uri => !string.IsNullOrWhiteSpace(uri)).Distinct(StringComparer.Ordinal).ToList();
            if (uris.Count == 0 || uris.Count > MaxRedirectUris || uris.Any(uri => ValidateRedirectUri(uri) != null))
            {
                return null;
            }

            // Metadata-document clients are public clients (PKCE): key-based client authentication is not
            // supported. A client may prefer a key and still offer "none" in its list, as ChatGPT does.
            if (!CanAuthenticateWithoutSecret(document))
            {
                return null;
            }

            return new McpOAuthClient
            {
                ClientId = clientId,
                Name = Trim(document.ClientName, MaxClientNameLength) ?? new Uri(clientId).Host,
                Uri = System.Uri.TryCreate(document.ClientUri, UriKind.Absolute, out var clientUri) && clientUri.Scheme == System.Uri.UriSchemeHttps ? clientUri.ToString() : null,
                RedirectUris = uris,
                TokenEndpointAuthMethod = "none",
                SecretHash = null,
            };
        }

        private async Task<McpOAuthClient> FetchMetadataDocumentAsync(string clientId, CancellationToken cancellationToken)
        {
            if (_cache.TryGetValue(clientId, out McpOAuthClient cached))
            {
                return ReferenceEquals(cached, NoClient) ? null : cached;
            }

            var client = await FetchAsync(clientId, cancellationToken);
            _cache.Set(clientId, client ?? NoClient, new MemoryCacheEntryOptions
            {
                Size = 1,
                AbsoluteExpirationRelativeToNow = client == null ? FailedMetadataCacheTime : MetadataCacheTime,
            });
            return client;
        }

        private async Task<McpOAuthClient> FetchAsync(string clientId, CancellationToken cancellationToken)
        {
            // One deadline for connecting, headers and body: a slow sender cannot hold the request open.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(MetadataFetchDeadline);
            try
            {
                var http = _httpClientFactory.CreateClient(MetadataHttpClientName);
                using var response = await http.GetAsync(clientId, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
                var buffer = new byte[32 * 1024];
                var total = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), deadline.Token)) > 0)
                {
                    total += read;
                    if (total == buffer.Length)
                    {
                        return null;
                    }
                }

                return FromMetadataDocument(clientId, Encoding.UTF8.GetString(buffer, 0, total));
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or SocketException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return null;
            }
        }

        private static bool CanAuthenticateWithoutSecret(MetadataDocument document)
        {
            return string.IsNullOrEmpty(document.TokenEndpointAuthMethod) ||
                   document.TokenEndpointAuthMethod == "none" ||
                   document.TokenEndpointAuthMethodsSupported?.Contains("none", StringComparer.Ordinal) == true;
        }

        private static McpOAuthClient ToClient(string clientId, Registration registration)
        {
            return new McpOAuthClient
            {
                ClientId = clientId,
                Name = registration.Name ?? "MCP client",
                Uri = registration.Uri,
                RedirectUris = registration.RedirectUris ?? new List<string>(),
                TokenEndpointAuthMethod = registration.Method ?? "none",
                SecretHash = registration.SecretHash,
            };
        }

        private static bool IsLoopbackHost(string host)
        {
            return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                   (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));
        }

        /// <summary>Plain, short, single-line text: no control or formatting (bidi) characters that could disguise a name.</summary>
        public static string Trim(string value, int maxLength)
        {
            if (value == null)
            {
                return null;
            }

            var clean = new string(value.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
            return string.IsNullOrEmpty(clean) ? null : clean.Length > maxLength ? clean[..maxLength] : clean;
        }

        private sealed class Registration
        {
            [JsonPropertyName("n")]
            public string Name { get; set; }

            [JsonPropertyName("u")]
            public string Uri { get; set; }

            [JsonPropertyName("r")]
            public List<string> RedirectUris { get; set; }

            [JsonPropertyName("m")]
            public string Method { get; set; }

            [JsonPropertyName("s")]
            public string SecretHash { get; set; }
        }

        private sealed class MetadataDocument
        {
            [JsonPropertyName("client_id")]
            public string ClientId { get; set; }

            [JsonPropertyName("client_name")]
            public string ClientName { get; set; }

            [JsonPropertyName("client_uri")]
            public string ClientUri { get; set; }

            [JsonPropertyName("redirect_uris")]
            public List<string> RedirectUris { get; set; }

            [JsonPropertyName("token_endpoint_auth_method")]
            public string TokenEndpointAuthMethod { get; set; }

            [JsonPropertyName("token_endpoint_auth_methods_supported")]
            public List<string> TokenEndpointAuthMethodsSupported { get; set; }
        }
    }
}
