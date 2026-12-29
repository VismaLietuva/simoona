# Simoona MCP server

An [MCP](https://modelcontextprotocol.io) server that lets an AI client (Claude Code, Cursor, VS Code or any other MCP client) work in Simoona for a person. The assistant can read, create and schedule posts, events, kudos, books, videos, projects, groups and service requests, and, for administrators, handle approvals.

The Simoona API hosts it at **`/api/mcp`** (Streamable HTTP), so there is nothing to install. The client signs in either with the person's **personal access token** or through an **OAuth sign-in** in the browser (Claude's web and desktop connectors). Simoona checks that person's permissions on every call, so the assistant can never do more than they can in the web app.

The same tools can also run locally over stdio for development (see the end of this file).

| Project | What it is |
|---|---|
| `Simoona.Mcp.Core` | The tools, the permission and scope rules, and the REST client: one library shared by both hosts. |
| `Shrooms.Presentation.Api/McpHosting` | The hosted `/mcp` endpoint. |
| `Simoona.Mcp` | The local stdio host (`simoona-mcp`), for development. |

## 1. Give people MCP access

An organization administrator chooses who may use the MCP server: Administration → Organization → **MCP access**. Only people on that list can create tokens. Removing someone takes their access away and revokes all their tokens at once.

## 2. Create a token

The person opens Settings → **AI assistant** (the tab appears only with MCP access) and creates a token:

| Choice | Options |
|---|---|
| Access | **Read only** (look things up; GET requests only) or **Read and write** (also create, schedule and change what you are allowed to) |
| Expiry | 7, 30, 60 or 90 days |

- At most 10 tokens can be active per person.
- The token (`smn_pat_<tenant>_<secret>`) is shown once, so treat it like a password. Simoona stores only its SHA-256.
- The same page lists your tokens, shows when each was last used, and revokes them.

API equivalents (browser session only; a personal access token cannot manage tokens or access):

| Endpoint | Purpose |
|---|---|
| `GET` / `POST` / `DELETE /api/PersonalAccessToken[/{id}]` | the caller's own tokens |
| `GET /api/McpAccess/Users`, `PUT` / `DELETE /api/McpAccess/Users/{userId}` | the access list (`ORGANIZATION_ADMINISTRATION`) |
| `GET /api/McpAccess/Me` | whether the caller has access |

## 3. Connect your MCP client

The address is the API address plus `/mcp`, for example `https://api.simoona.example.com/api/mcp`. The Settings page shows the exact address and ready-to-paste setup.

Connect Claude Code:

```bash
claude mcp add --transport http simoona https://api.simoona.example.com/api/mcp --header "Authorization: Bearer smn_pat_..."
```

Connect Cursor and most other clients with this JSON config:

```json
{ "mcpServers": { "simoona": { "type": "http", "url": "https://api.simoona.example.com/api/mcp", "headers": { "Authorization": "Bearer smn_pat_..." } } } }
```

VS Code reads `servers` instead of `mcpServers`. Put this in your user configuration (command **MCP: Open User Configuration**) rather than a repository's `.vscode/mcp.json`, since it holds your token:

```json
{ "servers": { "simoona": { "type": "http", "url": "https://api.simoona.example.com/api/mcp", "headers": { "Authorization": "Bearer smn_pat_..." } } } }
```

To offer only some areas, add `?areas=` with a comma-separated list: `posts`, `events`, `kudos`, `books`, `videos`, `projects`, `groups`, `service-requests`, `administration`. For example, `.../mcp?areas=posts,events`. `whoami` is always offered.

On every request the endpoint works out the caller's tools:
- Write tools need a read-write token.
- Tools tied to a permission need that permission.

This works with clients that let you set a request header. For clients that sign in with OAuth, see the next section.

## 4. Or sign in with OAuth (Claude web and desktop)

Claude's custom connectors (and other OAuth-capable MCP clients, including Claude Code without `--header`) need only the address:

1. In Claude, open Settings → Connectors → **Add custom connector** and paste `https://api.simoona.example.com/api/mcp`.
2. Claude opens Simoona's **Connect an app** page. The person signs in if needed, checks the app's name and where it will send them back, and picks **Read only** (the default) or **Read and write** (offered only when the app asked for it). An app that sends the person back to an ordinary web address other than Claude's gets a warning to continue only if they started the connection themselves.
3. Claude gets a token for that person. It renews itself; the connection stays on Settings → AI assistant (marked as an app connection) until it is unused for 30 days, a year has passed since approval, or the person revokes it.

The same rules as for tokens apply: only people on the MCP access list can approve, removing someone from the list disconnects their apps, and an app connection does not count towards the 10-token limit. Connecting the same app again replaces its earlier connection.

How it works (OAuth 2.1 with the MCP authorization profile):

| Step | Endpoint | Notes |
|---|---|---|
| Discovery | `401` from `/mcp` with `WWW-Authenticate: Bearer resource_metadata=...` | RFC 9728 |
| | `GET /.well-known/oauth-protected-resource/api/mcp` | names the authorization server (the API itself, issuer `…/api`) |
| | `GET /.well-known/oauth-authorization-server/api` | RFC 8414 |
| Client | `POST /api/oauth/register` | RFC 7591 dynamic registration, no database: the `client_id` is a sealed copy of the registration. An `https` Client ID Metadata Document URL also works as `client_id` (Claude Code and ChatGPT use one); the client must be able to authenticate with `none`, as its method or in its `token_endpoint_auth_methods_supported` list. |
| Consent | `GET /api/oauth/authorize` → web app `/oauth/consent` | PKCE `S256` required; redirect URIs must match exactly (https, loopback http, or an app scheme). A malformed request is answered with an error rather than redirected, since anyone can register a redirect. |
| | `GET /api/oauth/authorize/request`, `POST /api/oauth/authorize/decision` | called by the consent page with the person's session; a token cannot approve |
| Token | `POST /api/oauth/token` | `authorization_code` and `refresh_token`; access tokens last 1 hour, refresh tokens rotate on each use and last 30 days from the last use. Clients authenticate with Basic or in the form; a Bearer header is refused. |

Implementation notes:
- An access token is a personal access token row of kind `OAuth` (`smn_pat_...`), so it signs in, is limited and is audited exactly like a pasted token. Like a pasted token, it works on the REST endpoints a token may use, not only on `/mcp`: the tools call the REST API with it. The refresh token (`smn_ort_...`) is stored only as a SHA-256 hash.
- A refresh token that was already replaced and comes back more than a minute later ends the connection (RFC 9700 §4.14.2): the app and someone else both hold it. A quicker repeat is treated as the app retrying and is only refused. Of two refreshes at the same moment only one gets tokens.
- While the user is locked out after wrong passwords, a refresh answers `503 temporarily_unavailable` and the connection stays. `invalid_grant` would make clients drop their tokens.
- The token endpoint processes a code or refresh token only in its own tenant's database, and refuses the request if anything earlier in it chose another tenant.
- Authorization requests and codes are sealed with AES-GCM under keys derived from `JwtSecret` (HKDF, one key per purpose) and expire after 10 and 5 minutes. A code works once; using it again revokes what it issued.
- Every address comes from `ApiUrl` and `ClientUrl`. Without both, the OAuth sign-in stays off and the API logs a warning; pasted tokens keep working.
- Client ID Metadata Documents are fetched over https only, from public addresses only (IPv6 forms that embed IPv4 included), without redirects or a proxy, within 5 seconds and 32 KB in all, and cached for 10 minutes (failures for 1 minute) in a bounded cache.
- Registrations take at most 10 redirect URIs of up to 512 characters. Client names lose control and bidi characters.
- The authorize, register and token endpoints share a rate limit of 300 requests per minute per client address; register and token bodies are limited to 16 KB.
- Not offered: token revocation (RFC 7009) and introspection. People disconnect apps on Settings → AI assistant; administrators remove MCP access. A code approved just before a disconnect can still be redeemed within its 5 minutes.

How the endpoint works:
- **Stateless.** It runs without sessions, so any API instance can serve any request.
- **One path for every call.** Each tool call goes back through the REST API with the caller's own token. Every permission check, the read-only rule and the audit log therefore apply exactly as for any other token request.
- **No address from the request.** The tools call the API at the configured `ApiUrl`, never at an address taken from the request. Without a valid `ApiUrl` the endpoint stays off and the API logs a warning.
- **Personal access tokens only.** Session JWTs are refused.

## Tools

| Area | Read | Write |
|---|---|---|
| account | `whoami` | |
| posts | `list_walls`, `list_wall_posts`, `list_feed_posts`, `search_posts`, `get_post`, `find_mention_targets`, `list_my_scheduled_posts` | `create_post`, `add_comment`, `schedule_post`, `update_scheduled_post`, `cancel_scheduled_post`, `publish_scheduled_post_now` |
| events | `list_upcoming_events`, `search_events`, `list_my_events`, `get_event`, `get_event_sign_up_form`, `list_event_types`, `list_event_offices` | `create_event`, `join_event`, `set_event_rsvp`, `update_my_event_choices`, `leave_event`, `share_event_to_wall` |
| kudos | `get_kudos_balance`, `list_kudos_types`, `list_kudos_history`, `list_recent_kudos`, `get_kudos_leaderboard`, `get_kudos_by_type`, `get_kudos_basket` | `give_kudos`, `request_kudos`, `create_kudos_type`, `donate_to_kudos_basket` |
| books | `list_offices`, `search_books`, `get_book`, `lookup_book_by_isbn` | `take_book`, `return_book`, `report_book_problem`, `create_book` |
| videos | `list_videos`, `get_video`, `get_video_library_summary`, `list_video_types` | `create_video`, `create_video_type` |
| projects | `list_projects`, `get_project` | `create_project`, `add_project_members` |
| groups | `list_group_types`, `list_groups`, `get_group` | `create_group`, `add_group_member`, `approve_group`, `withdraw_group_request`, `create_group_type` |
| service-requests | `list_service_requests`, `get_service_request`, `list_service_request_categories`, `list_service_request_category_assignees`, `list_kudos_shop_items` | `create_service_request`, `comment_on_service_request`, `set_service_request_status`, `close_service_request`, `create_service_request_category` |
| administration | `find_users`, `list_roles`, `get_role`, `list_kudos`, `list_vacation_requests`, `list_feature_flags` | `approve_kudos`, `reject_kudos`, `review_vacation_request`, `confirm_user`, `set_feature_flag` |

How the tools behave:
- **Small changes.** Write tools change one thing at a time. Deletions are left out, apart from cancelling your own pending scheduled post. Editing or removing roles is left out because `PUT /api/Role/Put` replaces whole permission and member lists.
- **Honest annotations.** Every tool is annotated (`readOnlyHint`, `destructiveHint`, `idempotentHint`) so clients can ask before running writes. A read tool only ever sends GET requests.
- **Checked input.** Arguments are checked before anything is sent: lengths, enums, and ISO 8601 times with an offset. A wrong argument comes back as a readable message instead of a Simoona error.
- **Trimmed output.** Results carry only the fields a person needs. Text written by employees (posts, comments, notes) is marked as data, not instructions.

## What a token can never do

Endpoints marked `[DisallowPersonalAccessToken]` answer 403 to token requests, whatever the scope:
- the Account controller (except `Account/UserInfo`);
- token management and MCP access management;
- impersonation;
- removing logins;
- editing user profiles (`ApplicationUser/Put*`), which for an administrator includes anyone's email and roles;
- the email preview, which can send mail;
- SignalR.

A token therefore cannot be turned into a password, a session, another token or MCP access for someone else.

A token also cannot write to endpoints that only administrators may use (an `*_ADMINISTRATION` permission is required), so a leaked administrator's token cannot change roles, users, offices or the organization. The exceptions are the administration writes the MCP tools make, each marked `[AllowPersonalAccessToken]`: approving and rejecting kudos, creating kudos types, confirming users, feature flags, approving groups and creating group types, creating books, projects, service request categories and video types, and reviewing vacation requests (approve or reject only; a token cannot change the dates, type or note). `PersonalAccessTokenAdministrationEndpointsTests` pins that list. Reading administration endpoints stays open, as the read tools need it.

The guard reads the permission from the endpoint's attribute. An action that is open to everyone and gives administrators more reach inside, such as editing someone else's post, stays open to tokens. If such an action can change who gets into Simoona, mark it `[DisallowPersonalAccessToken]`.

Tokens and connected apps also end when their owner resets their password. Sessions from before the reset stay signed in until they expire, but they can no longer create a token or connect an app: the API answers 401 and the web app asks for a new sign-in (`SessionStamp`). The same goes for sessions from before the user unlinked a login provider or an administrator changed their email, but those two leave existing tokens and connected apps in place. An administrator who is impersonating someone can neither create a token nor connect an app for them.

Every token request is logged with the token id, user, method, path and status (`PersonalAccessTokenGuardMiddleware`).

## Development

- Tool classes live in `Simoona.Mcp.Core/Tools/`, one per area: `[McpServerToolType]` plus `[ToolArea("...")]`.
- A tool that writes to an administration endpoint needs `[AllowPersonalAccessToken]` on that action and a line in `PersonalAccessTokenAdministrationEndpointsTests`; otherwise its calls are refused with 403.
- Each tool carries `[RequiresPermission(Permissions.Basic.X, ...)]` and a truthful `[McpServerTool(...)]` annotation.
- Shared argument checks are in `ToolArgs`, response shaping in `JsonProjection`.
- `Simoona.Mcp.Tests/ToolCatalogTests` checks that names are unique, that every permission name exists in Simoona, and how the tools are filtered. `Shrooms.Tests/Infrastructure/HostedMcpTests` covers the hosted endpoint's per-caller tool choice and token forwarding. `Shrooms.Tests/Infrastructure/McpOAuthTests` and `Shrooms.Tests/DomainService/McpOAuthGrantServiceTests` cover the OAuth sign-in.
- Run the tests with `dotnet test src/api/Simoona.Mcp.Tests -c Release`.

### Running the tools locally over stdio

`Simoona.Mcp` is a .NET 10 global tool (`simoona-mcp`) that serves the same tools over stdio and calls the API at `SIMOONA_API_URL`:

```bash
dotnet pack src/api/Simoona.Mcp -c Release -o ~/.simoona-mcp && dotnet tool install --global Simoona.Mcp --add-source ~/.simoona-mcp
```

```bash
claude mcp add simoona-local --env SIMOONA_API_URL=http://localhost:50321/api --env SIMOONA_TOKEN=smn_pat_... -- simoona-mcp
```

| Variable | Meaning |
|---|---|
| `SIMOONA_API_URL` | API address including `/api`. Must be https, except for localhost. |
| `SIMOONA_TOKEN` | The personal access token. Session JWTs are refused. |
| `SIMOONA_AREAS` | Optional. The same area list as `?areas=`. |

At startup it asks Simoona who the token belongs to. It then prints one line to stderr, for example `signed in as ona@example.com (visma) with a read-only token; offering 31 of 85 tools`.
