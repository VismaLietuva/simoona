using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.IO;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.McpAccess;
using Shrooms.Domain.Services.McpOAuth;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Presentation.Api.McpHosting.OAuth;
using Shrooms.Contracts.Constants;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class McpOAuthTests
    {
        private const string RedirectUri = "https://claude.ai/api/mcp/auth_callback";
        private const string CurrentStamp = "current";
        private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
        private const string Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";

        private DateTime _now;
        private McpOAuthProtector _protector;
        private McpOAuthClients _clients;
        private McpOAuthUrls _urls;

        [SetUp]
        public void SetUp()
        {
            _now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
            var clock = Substitute.For<ISystemClock>();
            clock.UtcNow.Returns(_ => _now);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { ["JwtSecret"] = "a-test-secret-that-is-long-enough-for-hkdf-0123456789" })
                .Build();
            _protector = new McpOAuthProtector(configuration, clock);
            _clients = new McpOAuthClients(_protector, Substitute.For<IHttpClientFactory>());
            Assert.That(McpOAuthUrls.TryCreate("https://api.simoona.example/api", "https://simoona.example/", out _urls), Is.True);
        }

        [Test]
        public void Urls_Follow_The_Configured_Addresses()
        {
            Assert.That(_urls.Issuer, Is.EqualTo("https://api.simoona.example/api"));
            Assert.That(_urls.Resource, Is.EqualTo("https://api.simoona.example/api/mcp"));
            Assert.That(_urls.ProtectedResourceMetadata, Is.EqualTo("https://api.simoona.example/.well-known/oauth-protected-resource/api/mcp"));
            Assert.That(_urls.TokenEndpoint, Is.EqualTo("https://api.simoona.example/api/oauth/token"));
            Assert.That(_urls.ConsentPage, Is.EqualTo("https://simoona.example/oauth/consent"));
            Assert.That(McpOAuthUrls.TryCreate(string.Empty, "https://simoona.example", out _), Is.False);
        }

        [Test]
        public void Urls_Add_The_Api_Path_Base_When_ApiUrl_Leaves_It_Out()
        {
            Assert.That(McpOAuthUrls.TryCreate("http://localhost:50321", "http://localhost:3000/", out var local), Is.True);

            Assert.That(local.Issuer, Is.EqualTo("http://localhost:50321/api"));
            Assert.That(local.Resource, Is.EqualTo("http://localhost:50321/api/mcp"), "the address the setup page shows");
            Assert.That(local.ResourceFor(viaPathBase: false), Is.EqualTo("http://localhost:50321/mcp"));
            Assert.That(local.ProtectedResourceMetadataFor(viaPathBase: false), Is.EqualTo("http://localhost:50321/.well-known/oauth-protected-resource/mcp"));
            Assert.That(local.IsMetadataPathViaPathBase("mcp"), Is.False);
            Assert.That(local.IsMetadataPathViaPathBase("api/mcp"), Is.True);
            Assert.That(local.IsMetadataPathViaPathBase(null), Is.True);
        }

        [TestCase("https://api.simoona.example/api/mcp", true)]
        [TestCase("https://API.simoona.example/api/mcp/", true)]
        [TestCase("https://api.simoona.example/mcp", true)]
        [TestCase("https://api.simoona.example/api/other", false)]
        [TestCase("https://api.simoona.example/api/api/mcp", false)]
        [TestCase("https://api.simoona.example:8443/api/mcp", false)]
        [TestCase("https://evil.example/api/mcp", false)]
        [TestCase("http://api.simoona.example/api/mcp", false)]
        [TestCase("https://api.simoona.example/api/mcp?x=1", false)]
        public void Only_Our_Mcp_Endpoint_Is_Our_Resource(string resource, bool expected)
        {
            Assert.That(_urls.IsOurResource(resource), Is.EqualTo(expected));
        }

        [Test]
        public void Protected_Values_Round_Trip_But_Only_For_Their_Purpose_And_Lifetime()
        {
            var sealedValue = _protector.Protect("one", new Payload { Value = "hello" }, TimeSpan.FromMinutes(5));

            Assert.That(_protector.TryUnprotect<Payload>("one", sealedValue, out var opened), Is.True);
            Assert.That(opened.Value, Is.EqualTo("hello"));
            Assert.That(_protector.TryUnprotect<Payload>("two", sealedValue, out _), Is.False, "another purpose");

            var tampered = (sealedValue[^1] == 'A' ? sealedValue[..^1] + "B" : sealedValue[..^1] + "A");
            Assert.That(_protector.TryUnprotect<Payload>("one", tampered, out _), Is.False, "tampered");

            _now = _now.AddMinutes(6);
            Assert.That(_protector.TryUnprotect<Payload>("one", sealedValue, out _), Is.False, "expired");
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("not base64!")]
        [TestCase("AAAA")]
        public void Garbage_Does_Not_Unprotect(string value)
        {
            Assert.That(_protector.TryUnprotect<Payload>("one", value, out _), Is.False);
        }

        [Test]
        public async Task A_Registered_Public_Client_Resolves_From_Its_Client_Id()
        {
            var (client, secret, error, _) = _clients.Register(new[] { RedirectUri }, "Claude", "https://claude.ai", null, new[] { "authorization_code", "refresh_token" }, new[] { "code" });

            Assert.That(error, Is.Null);
            Assert.That(secret, Is.Null);
            Assert.That(client.ClientId, Does.StartWith(McpOAuthClients.RegisteredClientPrefix));
            Assert.That(client.ClientId.Length, Is.LessThan(400), "kept short enough for URLs");

            var resolved = await _clients.ResolveAsync(client.ClientId, default);
            Assert.That(resolved.Name, Is.EqualTo("Claude"));
            Assert.That(resolved.RedirectUris, Is.EqualTo(new[] { RedirectUri }));
            Assert.That(resolved.IsConfidential, Is.False);
        }

        [Test]
        public async Task A_Confidential_Client_Gets_A_Secret_Once_And_Keeps_Only_Its_Hash()
        {
            var (client, secret, error, _) = _clients.Register(new[] { RedirectUri }, "Claude", null, "client_secret_post", null, null);

            Assert.That(error, Is.Null);
            Assert.That(secret, Has.Length.EqualTo(64));
            Assert.That(client.ClientId, Does.Not.Contain(secret));
            var resolved = await _clients.ResolveAsync(client.ClientId, default);
            Assert.That(resolved.IsConfidential, Is.True);
            Assert.That(resolved.SecretHash, Is.EqualTo(Shrooms.Domain.Services.PersonalAccessTokens.PersonalAccessTokenFormat.Hash(secret)));
        }

        [TestCase("http://claude.ai/callback")]
        [TestCase("https://claude.ai/callback#frag")]
        [TestCase("javascript:alert(1)")]
        [TestCase("data:text/html,hi")]
        [TestCase("/relative/callback")]
        [TestCase("https://user:pass@claude.ai/callback")]
        public void Unsafe_Redirect_Uris_Are_Refused(string uri)
        {
            var (_, _, error, _) = _clients.Register(new[] { uri }, "x", null, null, null, null);

            Assert.That(error, Is.EqualTo("invalid_redirect_uri"));
        }

        [TestCase("http://localhost:33418/callback")]
        [TestCase("http://127.0.0.1:8080/cb")]
        [TestCase("cursor://anysphere.cursor-retrieval/oauth/callback")]
        public void Loopback_And_App_Redirect_Uris_Are_Allowed(string uri)
        {
            var (_, _, error, _) = _clients.Register(new[] { uri }, "x", null, null, null, null);

            Assert.That(error, Is.Null);
        }

        [TestCase("http://localhost/callback", "http://localhost:54321/callback", true)]
        [TestCase("http://127.0.0.1/callback", "http://127.0.0.1:61000/callback", true)]
        [TestCase("http://localhost:3118/callback", "http://localhost:3118/callback", true)]
        [TestCase("http://localhost:3118/callback", "http://localhost:4000/callback", true)]
        [TestCase("http://[::1]/callback", "http://[::1]:5000/callback", true)]
        [TestCase("http://localhost/callback", "http://127.0.0.1:54321/callback", false)]
        [TestCase("http://localhost/callback", "http://localhost:54321/other", false)]
        [TestCase("http://localhost/callback", "http://localhost:54321/callback?x=1", false)]
        [TestCase("http://localhost/callback", "https://localhost:54321/callback", false)]
        [TestCase("http://localhost/callback", "http://evil.example:54321/callback", false)]
        [TestCase("https://claude.ai/api/mcp/auth_callback", "https://claude.ai:8443/api/mcp/auth_callback", false)]
        [TestCase("https://claude.ai/api/mcp/auth_callback", "https://claude.ai/api/mcp/auth_callback", true)]
        [TestCase("cursor://anysphere.cursor-retrieval/oauth/callback", "cursor://anysphere.cursor-retrieval/oauth/callback", true)]
        public void Loopback_Redirects_Match_On_Any_Port_Everything_Else_Exactly(string registered, string requested, bool expected)
        {
            Assert.That(McpOAuthClients.RedirectMatches(registered, requested), Is.EqualTo(expected));
        }

        [Test]
        public async Task Authorize_Accepts_A_Claude_Code_Style_Loopback_Redirect_On_Its_Own_Port()
        {
            var clientId = _clients.Register(new[] { "http://localhost/callback", "http://127.0.0.1/callback" }, "Claude Code", null, null, null, null).Client.ClientId;

            var result = await Authorize(new Dictionary<string, string>
            {
                ["response_type"] = "code",
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://localhost:54321/callback",
                ["code_challenge"] = Challenge,
                ["code_challenge_method"] = "S256",
                ["state"] = "s1",
            });

            Assert.That(((RedirectResult)result).Url, Does.StartWith("https://simoona.example/oauth/consent?request="));
        }

        [Test]
        public void Registration_Refuses_Unsupported_Metadata()
        {
            Assert.That(_clients.Register(Array.Empty<string>(), "x", null, null, null, null).Error, Is.EqualTo("invalid_redirect_uri"));
            Assert.That(_clients.Register(new[] { RedirectUri }, "x", null, "private_key_jwt", null, null).Error, Is.EqualTo("invalid_client_metadata"));
            Assert.That(_clients.Register(new[] { RedirectUri }, "x", null, null, new[] { "client_credentials" }, null).Error, Is.EqualTo("invalid_client_metadata"));
            Assert.That(_clients.Register(new[] { RedirectUri }, "x", null, null, null, new[] { "token" }).Error, Is.EqualTo("invalid_client_metadata"));
            Assert.That(_clients.Register(new[] { RedirectUri }, "x", "http://claude.ai", null, null, null).Error, Is.EqualTo("invalid_client_metadata"));
        }

        [TestCase("smn_client_garbage")]
        [TestCase("unknown-client")]
        [TestCase("http://insecure.example/client.json")]
        [TestCase("https://example.com")]
        public async Task Unknown_Clients_Do_Not_Resolve(string clientId)
        {
            Assert.That(await _clients.ResolveAsync(clientId, default), Is.Null);
        }

        [Test]
        public void A_Metadata_Document_Must_Name_Itself_And_Valid_Redirects()
        {
            const string Url = "https://claude.ai/oauth/mcp-client.json";

            var ok = McpOAuthClients.FromMetadataDocument(Url, $"{{\"client_id\":\"{Url}\",\"client_name\":\"Claude\",\"redirect_uris\":[\"{RedirectUri}\"]}}");
            Assert.That(ok?.Name, Is.EqualTo("Claude"));
            Assert.That(ok.IsConfidential, Is.False);

            Assert.That(McpOAuthClients.FromMetadataDocument(Url, $"{{\"client_id\":\"https://other.example/x\",\"redirect_uris\":[\"{RedirectUri}\"]}}"), Is.Null, "client_id mismatch");
            Assert.That(McpOAuthClients.FromMetadataDocument(Url, $"{{\"client_id\":\"{Url}\",\"redirect_uris\":[]}}"), Is.Null, "no redirects");
            Assert.That(McpOAuthClients.FromMetadataDocument(Url, $"{{\"client_id\":\"{Url}\",\"redirect_uris\":[\"http://claude.ai/cb\"]}}"), Is.Null, "insecure redirect");
            Assert.That(McpOAuthClients.FromMetadataDocument(Url, $"{{\"client_id\":\"{Url}\",\"redirect_uris\":[\"{RedirectUri}\"],\"token_endpoint_auth_method\":\"private_key_jwt\"}}"), Is.Null, "key auth only");
            Assert.That(
                McpOAuthClients.FromMetadataDocument(Url, $"{{\"client_id\":\"{Url}\",\"redirect_uris\":[\"{RedirectUri}\"],\"token_endpoint_auth_method\":\"private_key_jwt\",\"token_endpoint_auth_methods_supported\":[\"private_key_jwt\"]}}"),
                Is.Null,
                "key auth listed, none not");
            Assert.That(McpOAuthClients.FromMetadataDocument(Url, "not json"), Is.Null);
        }

        [Test]
        public void ChatGpts_Published_Client_Document_Is_Accepted_As_A_Public_Client()
        {
            // https://chatgpt.com/oauth/client.json as published on 2026-12-21: it prefers private_key_jwt but also lists none.
            const string Document = """
                {
                  "client_id": "https://chatgpt.com/oauth/client.json",
                  "client_uri": "https://chatgpt.com/",
                  "client_ip_ranges_uri": "https://openai.com/chatgpt-connectors-oauth.json",
                  "redirect_uris": ["https://chatgpt.com/connector_platform_oauth_redirect"],
                  "client_name": "ChatGPT",
                  "logo_uri": "https://persistent.oaistatic.com/sonic/misc/openai-logo.png",
                  "token_endpoint_auth_method": "private_key_jwt",
                  "token_endpoint_auth_methods_supported": ["none", "private_key_jwt"],
                  "grant_types": ["authorization_code", "refresh_token", "urn:ietf:params:oauth:grant-type:jwt-bearer"],
                  "response_types": ["code"],
                  "token_endpoint_auth_signing_alg": "RS256",
                  "jwks_uri": "https://chatgpt.com/oauth/jwks.json"
                }
                """;

            var client = McpOAuthClients.FromMetadataDocument("https://chatgpt.com/oauth/client.json", Document);

            Assert.That(client, Is.Not.Null);
            Assert.That(client.Name, Is.EqualTo("ChatGPT"));
            Assert.That(client.IsConfidential, Is.False);
            Assert.That(client.TokenEndpointAuthMethod, Is.EqualTo("none"));
            Assert.That(client.RedirectUris, Is.EqualTo(new[] { "https://chatgpt.com/connector_platform_oauth_redirect" }));
            Assert.That(McpOAuthController.NeedsRedirectWarning(new Uri(client.RedirectUris[0])), Is.False);
        }

        [TestCase("8.8.8.8", true)]
        [TestCase("2606:4700:4700::1111", true)]
        [TestCase("127.0.0.1", false)]
        [TestCase("10.1.2.3", false)]
        [TestCase("172.20.0.1", false)]
        [TestCase("192.168.1.1", false)]
        [TestCase("169.254.169.254", false)]
        [TestCase("100.64.0.1", false)]
        [TestCase("0.0.0.0", false)]
        [TestCase("::1", false)]
        [TestCase("fe80::1", false)]
        [TestCase("fd00::1", false)]
        [TestCase("::ffff:10.0.0.1", false)]
        [TestCase("::10.0.0.1", false)]
        [TestCase("64:ff9b::a00:1", false)]
        [TestCase("2002:a00:1::1", false)]
        [TestCase("2001:0:4136:e378::1", false)]
        [TestCase("100::1", false)]
        public void Metadata_Fetches_Connect_Only_To_Public_Addresses(string address, bool expected)
        {
            Assert.That(McpOAuthClients.IsPublicAddress(IPAddress.Parse(address)), Is.EqualTo(expected));
        }

        [Test]
        public void Pkce_Follows_Rfc7636()
        {
            // RFC 7636 Appendix B.
            Assert.That(McpOAuthController.PkceMatches("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk", "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"), Is.True);
            Assert.That(McpOAuthController.PkceMatches("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXX", "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"), Is.False);
            Assert.That(McpOAuthController.PkceMatches("short", "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"), Is.False);
            Assert.That(McpOAuthController.PkceMatches(null, "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"), Is.False);
        }

        [Test]
        public void Scopes_Map_To_Token_Scopes()
        {
            Assert.That(McpOAuthController.RequestedScope("mcp:read mcp:write"), Is.EqualTo(PersonalAccessTokenScope.ReadWrite));
            Assert.That(McpOAuthController.RequestedScope("mcp:read"), Is.EqualTo(PersonalAccessTokenScope.ReadOnly));
            Assert.That(McpOAuthController.RequestedScope(null), Is.EqualTo(PersonalAccessTokenScope.ReadOnly));
            Assert.That(McpOAuthController.GrantedScope(PersonalAccessTokenScope.ReadWrite), Is.EqualTo("mcp:read mcp:write"));
            Assert.That(McpOAuthController.GrantedScope(PersonalAccessTokenScope.ReadOnly), Is.EqualTo("mcp:read"));
        }

        [Test]
        public async Task Authorize_Sends_A_Valid_Request_To_The_Consent_Page()
        {
            var clientId = _clients.Register(new[] { RedirectUri }, "Claude", null, null, null, null).Client.ClientId;

            var result = await Authorize(new Dictionary<string, string>
            {
                ["response_type"] = "code",
                ["client_id"] = clientId,
                ["redirect_uri"] = RedirectUri,
                ["code_challenge"] = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
                ["code_challenge_method"] = "S256",
                ["state"] = "xyz",
                ["scope"] = "mcp:read mcp:write",
                ["resource"] = "https://api.simoona.example/api/mcp",
            });

            var redirect = (RedirectResult)result;
            Assert.That(redirect.Url, Does.StartWith("https://simoona.example/oauth/consent?request="));
        }

        [Test]
        public void Registration_Refuses_Oversized_Input_Before_Processing_It()
        {
            var many = Enumerable.Range(0, McpOAuthClients.MaxRedirectUris + 1).Select(i => $"https://claude.ai/cb{i}").ToArray();
            Assert.That(_clients.Register(many, "x", null, null, null, null).Error, Is.EqualTo("invalid_redirect_uri"));
            Assert.That(_clients.Register(new[] { "https://claude.ai/" + new string('a', 600) }, "x", null, null, null, null).Error, Is.EqualTo("invalid_redirect_uri"));
            Assert.That(_clients.Register(new[] { RedirectUri }, "x", "https://claude.ai/" + new string('a', 600), null, null, null).Error, Is.EqualTo("invalid_client_metadata"));
        }

        [Test]
        public void Client_Names_Lose_Control_And_Bidi_Characters()
        {
            Assert.That(McpOAuthClients.Trim("Cla\u202Eude\n\u200B", 100), Is.EqualTo("Claude"));
            Assert.That(McpOAuthClients.Trim("\u202E\u0000", 100), Is.Null);
            Assert.That(McpOAuthClients.Trim(new string('a', 150), 100), Has.Length.EqualTo(100));
        }

        [TestCase("https://claude.ai/api/mcp/auth_callback", false)]
        [TestCase("https://CLAUDE.COM/api/mcp/auth_callback", false)]
        [TestCase("http://127.0.0.1:33418/callback", false)]
        [TestCase("http://localhost:33418/callback", false)]
        [TestCase("cursor://anysphere.cursor-retrieval/oauth/callback", false)]
        [TestCase("https://evil.example/cb", true)]
        [TestCase("https://claude.ai.evil.example/cb", true)]
        public void Ordinary_Web_Redirects_Get_A_Warning(string redirect, bool expected)
        {
            Assert.That(McpOAuthController.NeedsRedirectWarning(new Uri(redirect)), Is.EqualTo(expected));
        }

        [TestCase("https://claude.ai", "https://claude.ai/api/mcp/auth_callback", true)]
        [TestCase("https://example.com", "https://app.example.com/cb", true)]
        [TestCase("https://claude.ai", "https://evil.example/cb", false)]
        [TestCase(null, "https://evil.example/cb", false)]
        public void The_Client_Home_Page_Shows_Only_When_It_Is_The_Redirect_Site(string clientUri, string redirect, bool expected)
        {
            Assert.That(McpOAuthController.SameSite(clientUri, new Uri(redirect)), Is.EqualTo(expected));
        }

        [Test]
        public async Task Authorize_Refuses_Unknown_Clients_And_Redirects_Without_Redirecting()
        {
            var unknownClient = await Authorize(new Dictionary<string, string> { ["client_id"] = "nope", ["redirect_uri"] = RedirectUri });
            Assert.That(((ContentResult)unknownClient).StatusCode, Is.EqualTo(400));

            var clientId = _clients.Register(new[] { RedirectUri }, "Claude", null, null, null, null).Client.ClientId;
            var foreignRedirect = await Authorize(new Dictionary<string, string> { ["client_id"] = clientId, ["redirect_uri"] = "https://evil.example/cb" });
            Assert.That(((ContentResult)foreignRedirect).StatusCode, Is.EqualTo(400));
        }

        [TestCase("token", "S256", "unsupported_response_type")]
        [TestCase("code", "plain", "invalid_request")]
        [TestCase("code", "", "invalid_request")]
        public async Task Authorize_Shows_Request_Errors_Instead_Of_Redirecting(string responseType, string method, string error)
        {
            var clientId = _clients.Register(new[] { RedirectUri }, "Claude", null, null, null, null).Client.ClientId;

            var result = await Authorize(new Dictionary<string, string>
            {
                ["response_type"] = responseType,
                ["client_id"] = clientId,
                ["redirect_uri"] = RedirectUri,
                ["code_challenge"] = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
                ["code_challenge_method"] = method,
                ["state"] = "s1",
            });

            var content = (ContentResult)result;
            Assert.That(content.StatusCode, Is.EqualTo(400), "anyone can register a redirect, so redirecting here would be an open redirect");
            Assert.That(content.Content, Does.Contain($"\"error\":\"{error}\""));
        }

        [Test]
        public async Task Authorize_Refuses_Another_Resource()
        {
            var clientId = _clients.Register(new[] { RedirectUri }, "Claude", null, null, null, null).Client.ClientId;

            var result = await Authorize(new Dictionary<string, string>
            {
                ["response_type"] = "code",
                ["client_id"] = clientId,
                ["redirect_uri"] = RedirectUri,
                ["code_challenge"] = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
                ["code_challenge_method"] = "S256",
                ["resource"] = "https://other.example/mcp",
            });

            Assert.That(((ContentResult)result).Content, Does.Contain("invalid_target"));
        }

        [Test]
        public void The_Challenge_Points_To_The_Protected_Resource_Metadata()
        {
            Assert.That(
                McpOAuthChallengeMiddleware.Challenge(_urls, tokenWasSent: false),
                Is.EqualTo("Bearer resource_metadata=\"https://api.simoona.example/.well-known/oauth-protected-resource/api/mcp\", scope=\"mcp:read mcp:write\""));
            Assert.That(McpOAuthChallengeMiddleware.Challenge(_urls, tokenWasSent: true), Does.EndWith(", error=\"invalid_token\""));
            Assert.That(
                McpOAuthChallengeMiddleware.Challenge(_urls, tokenWasSent: false, viaPathBase: false),
                Does.StartWith("Bearer resource_metadata=\"https://api.simoona.example/.well-known/oauth-protected-resource/mcp\""));
        }

        [Test]
        public void The_Metadata_Documents_Name_Each_Other()
        {
            var resource = Shrooms.Presentation.Api.McpHosting.HostedMcpExtensions.ProtectedResourceMetadata(_urls);
            var server = Shrooms.Presentation.Api.McpHosting.HostedMcpExtensions.AuthorizationServerMetadata(_urls);

            Assert.That(resource["resource"], Is.EqualTo(_urls.Resource));
            Assert.That((string[])resource["authorization_servers"], Is.EqualTo(new[] { (string)server["issuer"] }));
            Assert.That((string[])server["code_challenge_methods_supported"], Is.EqualTo(new[] { "S256" }));
            Assert.That(server["client_id_metadata_document_supported"], Is.True);
            Assert.That(Shrooms.Presentation.Api.McpHosting.HostedMcpExtensions.ProtectedResourceMetadata(_urls, viaPathBase: false)["resource"], Is.EqualTo("https://api.simoona.example/mcp"));
        }

        [Test]
        public async Task Token_Redeems_A_Code_In_The_Codes_Own_Tenant()
        {
            var (clientId, code) = CodeFor("test");
            var grants = Grants();

            var (result, context) = await Token(grants, Form(clientId, code));

            Assert.That(result.StatusCode, Is.EqualTo(200), result.Content);
            Assert.That(context.Items["tenantName"], Is.EqualTo("test"));
            Assert.That(context.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
            await grants.Received(1).IssueAsync(Arg.Is<McpOAuthAuthorization>(a => a.TenantKey == "test" && a.UserId == "owner" && a.ClientId == clientId));
        }

        [Test]
        public async Task Token_Refuses_A_Bearer_Header_Before_Touching_Any_Database()
        {
            var (clientId, code) = CodeFor("test");
            var grants = Grants();

            var (result, _) = await Token(grants, Form(clientId, code), authorization: "Bearer smn_pat_other_" + new string('0', 64));

            Assert.That(result.StatusCode, Is.EqualTo(401));
            Assert.That(result.Content, Does.Contain("invalid_client"));
            await grants.DidNotReceiveWithAnyArgs().IssueAsync(default);
        }

        [Test]
        public async Task Token_Never_Processes_A_Code_In_A_Tenant_Already_Chosen_For_The_Request()
        {
            var (clientId, code) = CodeFor("test");
            var grants = Grants();

            var (result, _) = await Token(grants, Form(clientId, code), presetTenant: "other");

            Assert.That(result.Content, Does.Contain("invalid_grant"));
            await grants.DidNotReceiveWithAnyArgs().IssueAsync(default);
        }

        [Test]
        public async Task Token_Refuses_A_Code_For_An_Unconfigured_Tenant()
        {
            var (clientId, code) = CodeFor("nosuchtenant");
            var grants = Grants();

            var (result, _) = await Token(grants, Form(clientId, code));

            Assert.That(result.Content, Does.Contain("invalid_grant"));
            await grants.DidNotReceiveWithAnyArgs().IssueAsync(default);
        }

        [Test]
        public async Task Token_Binds_The_Code_To_Its_Client_Redirect_And_Verifier()
        {
            var (clientId, code) = CodeFor("test");
            var otherClient = _clients.Register(new[] { RedirectUri }, "Other", null, null, null, null).Client.ClientId;
            var grants = Grants();

            Assert.That((await Token(grants, Form(otherClient, code))).Result.Content, Does.Contain("invalid_grant"), "another client");
            Assert.That((await Token(grants, Form(clientId, code, redirectUri: "https://claude.ai/other"))).Result.Content, Does.Contain("invalid_grant"), "another redirect");
            Assert.That((await Token(grants, Form(clientId, code, verifier: new string('a', 43)))).Result.Content, Does.Contain("invalid_grant"), "wrong verifier");
            Assert.That((await Token(grants, Form(clientId, code, resource: "https://other.example/mcp"))).Result.Content, Does.Contain("invalid_target"), "another resource");
            await grants.DidNotReceiveWithAnyArgs().IssueAsync(default);
        }

        [Test]
        public async Task Token_Accepts_Basic_With_An_Empty_Secret_For_A_Public_Client_But_Not_A_Secret()
        {
            var (clientId, code) = CodeFor("test");
            var form = Form(clientId, code);
            form.Remove("client_id");

            var empty = await Token(Grants(), form, authorization: "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.EscapeDataString(clientId) + ":")));
            Assert.That(empty.Result.StatusCode, Is.EqualTo(200), empty.Result.Content);

            var withSecret = await Token(Grants(), form, authorization: "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.EscapeDataString(clientId) + ":guess")));
            Assert.That(withSecret.Result.StatusCode, Is.EqualTo(401));
        }

        [Test]
        public async Task Token_Requires_The_Secret_Of_A_Confidential_Client()
        {
            var (client, secret, _, _) = _clients.Register(new[] { RedirectUri }, "Server app", null, "client_secret_post", null, null);
            var code = SealCode(client.ClientId, "test");

            var without = await Token(Grants(), Form(client.ClientId, code));
            Assert.That(without.Result.StatusCode, Is.EqualTo(401));

            var form = Form(client.ClientId, code);
            form["client_secret"] = secret;
            Assert.That((await Token(Grants(), form)).Result.StatusCode, Is.EqualTo(200));
        }

        [Test]
        public async Task Token_Answers_A_Lockout_As_Temporary_So_Clients_Keep_Their_Tokens()
        {
            var (clientId, code) = CodeFor("test");
            var grants = Substitute.For<IMcpOAuthGrantService>();
            grants.IssueAsync(default).ReturnsForAnyArgs(McpOAuthGrantResult.TemporarilyUnavailable("Try again later."));

            var (result, _) = await Token(grants, Form(clientId, code));

            Assert.That(result.StatusCode, Is.EqualTo(503));
            Assert.That(result.Content, Does.Contain("temporarily_unavailable"));
        }

        [Test]
        public async Task An_Impersonating_Administrator_Cannot_Connect_An_App_But_Can_Decline()
        {
            var approve = await Decide(approve: true, impersonated: true);
            Assert.That(((ObjectResult)approve).StatusCode, Is.EqualTo(403));
            Assert.That(JsonSerializer.Serialize(((ObjectResult)approve).Value), Does.Contain(ErrorCodes.PersonalAccessTokenWhileImpersonating.ToString()));

            var decline = await Decide(approve: false, impersonated: true);
            Assert.That(((ContentResult)decline).Content, Does.Contain("access_denied"));
        }

        [TestCase("before-the-reset")]
        [TestCase(null)]
        public async Task A_Session_From_Before_A_Password_Reset_Cannot_Connect_An_App_But_Can_Decline(string stamp)
        {
            var approve = await Decide(approve: true, impersonated: false, stamp);
            Assert.That(((ObjectResult)approve).StatusCode, Is.EqualTo(401), "the web app answers a 401 with a new sign-in");

            var decline = await Decide(approve: false, impersonated: false, stamp);
            Assert.That(((ContentResult)decline).Content, Does.Contain("access_denied"));
        }

        [Test]
        public async Task An_Approval_Hands_The_Stamp_Of_Its_Session_To_The_Token_Endpoint()
        {
            var clientId = _clients.Register(new[] { RedirectUri }, "Claude", null, null, null, null).Client.ClientId;

            var approve = (ContentResult)await Decide(approve: true, impersonated: false, CurrentStamp, clientId);
            var callback = JsonDocument.Parse(approve.Content).RootElement.GetProperty("redirectUrl").GetString();
            var code = QueryHelpers.ParseQuery(new Uri(callback).Query)["code"].ToString();
            var grants = Grants();
            var (result, _) = await Token(grants, Form(clientId, code));

            Assert.That(result.StatusCode, Is.EqualTo(200));
            await grants.Received(1).IssueAsync(Arg.Is<McpOAuthAuthorization>(a => a.UserId == "owner" && a.SessionStamp == CurrentStamp));
        }

        [Test]
        public async Task Token_Refuses_Unknown_Grant_Types()
        {
            var (clientId, code) = CodeFor("test");
            var form = Form(clientId, code);
            form["grant_type"] = "password";

            Assert.That((await Token(Grants(), form)).Result.Content, Does.Contain("unsupported_grant_type"));
        }

        private (string ClientId, string Code) CodeFor(string tenant)
        {
            var clientId = _clients.Register(new[] { RedirectUri }, "Claude", null, null, null, null).Client.ClientId;
            return (clientId, SealCode(clientId, tenant));
        }

        private string SealCode(string clientId, string tenant)
        {
            return _protector.Protect(McpOAuthProtector.CodePurpose, new SealedCode
            {
                ClientId = clientId,
                ClientName = "Claude",
                RedirectUri = RedirectUri,
                CodeChallenge = Challenge,
                Scope = PersonalAccessTokenScope.ReadWrite,
                UserId = "owner",
                OrganizationId = 1,
                TenantKey = tenant,
                CodeId = Guid.NewGuid().ToString("N"),
            }, TimeSpan.FromMinutes(5));
        }

        private static Dictionary<string, string> Form(string clientId, string code, string redirectUri = RedirectUri, string verifier = Verifier, string resource = null)
        {
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = redirectUri,
                ["client_id"] = clientId,
                ["code_verifier"] = verifier,
            };
            if (resource != null)
            {
                form["resource"] = resource;
            }

            return form;
        }

        private static IMcpOAuthGrantService Grants()
        {
            var grants = Substitute.For<IMcpOAuthGrantService>();
            grants.IssueAsync(default).ReturnsForAnyArgs(McpOAuthGrantResult.Success(new McpOAuthTokens
            {
                AccessToken = "smn_pat_test_a",
                RefreshToken = "smn_ort_test_r",
                ExpiresInSeconds = 3600,
                Scope = PersonalAccessTokenScope.ReadWrite,
            }));
            return grants;
        }

        private async Task<(ContentResult Result, HttpContext Context)> Token(IMcpOAuthGrantService grants, Dictionary<string, string> form, string authorization = null, string presetTenant = null)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Organizations:test"] = "test",
                    ["ConnectionStrings:test"] = "Server=.;Database=Test",
                    ["Organizations:other"] = "other",
                    ["ConnectionStrings:other"] = "Server=.;Database=Other",
                })
                .Build();
            var controller = new McpOAuthController(_urls, _protector, _clients, configuration);
            var context = new DefaultHttpContext
            {
                RequestServices = new ServiceCollection().AddSingleton(grants).BuildServiceProvider(),
            };
            var body = Encoding.UTF8.GetBytes(string.Join("&", form.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}")));
            context.Request.Method = "POST";
            context.Request.ContentType = "application/x-www-form-urlencoded";
            context.Request.Body = new MemoryStream(body);
            context.Request.ContentLength = body.Length;
            if (authorization != null)
            {
                context.Request.Headers.Authorization = authorization;
            }

            if (presetTenant != null)
            {
                context.Items["tenantName"] = presetTenant;
            }

            controller.ControllerContext = new ControllerContext { HttpContext = context };
            return ((ContentResult)await controller.Token(), context);
        }

        private async Task<IActionResult> Decide(bool approve, bool impersonated, string stamp = CurrentStamp, string clientId = "c")
        {
            var request = _protector.Protect(
                McpOAuthProtector.RequestPurpose,
                new { ClientId = clientId, ClientName = "Claude", RedirectUri, CodeChallenge = Challenge, State = "s", RequestedScope = PersonalAccessTokenScope.ReadOnly },
                TimeSpan.FromMinutes(5));
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "owner"), new(WebApiConstants.ClaimOrganizationId, "1") };
            if (impersonated)
            {
                claims.Add(new Claim(WebApiConstants.ClaimUserImpersonation, true.ToString()));
            }

            if (stamp != null)
            {
                claims.Add(new Claim(WebApiConstants.ClaimSessionStamp, stamp));
            }

            var stamps = Substitute.For<ISessionStampService>();
            stamps.IsCurrentAsync(CurrentStamp, Arg.Is<UserAndOrganizationDto>(u => u.UserId == "owner" && u.OrganizationId == 1)).Returns(true);
            var access = Substitute.For<IMcpAccessService>();
            access.HasAccessAsync(default).ReturnsForAnyArgs(true);

            var controller = new McpOAuthController(_urls, _protector, _clients, new ConfigurationBuilder().Build());
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")),
                    RequestServices = new ServiceCollection().AddSingleton(stamps).AddSingleton(access).BuildServiceProvider(),
                    Items = { ["tenantName"] = "test" },
                },
            };
            return await controller.Decision(new McpOAuthController.DecisionRequest { Request = request, Approve = approve });
        }

        private async Task<IActionResult> Authorize(Dictionary<string, string> query)
        {
            var controller = new McpOAuthController(_urls, _protector, _clients, new ConfigurationBuilder().Build());
            var context = new DefaultHttpContext();
            context.Request.QueryString = QueryString.Create(query.Select(p => new KeyValuePair<string, string>(p.Key, p.Value)));
            controller.ControllerContext = new ControllerContext { HttpContext = context };
            return await controller.Authorize();
        }

        public sealed class Payload
        {
            public string Value { get; set; }
        }

        /// <summary>The same shape as the controller's sealed authorization code.</summary>
        public sealed class SealedCode
        {
            public string ClientId { get; set; }

            public string ClientName { get; set; }

            public string RedirectUri { get; set; }

            public string CodeChallenge { get; set; }

            public PersonalAccessTokenScope Scope { get; set; }

            public string UserId { get; set; }

            public int OrganizationId { get; set; }

            public string TenantKey { get; set; }

            public string CodeId { get; set; }
        }
    }
}
