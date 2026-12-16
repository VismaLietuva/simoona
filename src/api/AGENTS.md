# Agents: backend API (`src/api`)

Instructions for AI coding agents working on the ASP.NET Core API. The frontend is the Next.js app in the `simoona-nextjs` repository; it has its own `AGENTS.md`.

## Cancellation on GET requests

When the browser gives up on a request, the Next.js route handler aborts its backend fetch, and ASP.NET Core cancels `HttpContext.RequestAborted`. GET endpoints pass that token down so the SQL stops too.

- **GET actions** take `CancellationToken cancellationToken = default` as the last parameter and pass it to the service they call.
- **Service methods** on a GET path take the same optional last parameter and pass it to every async EF call (`ToListAsync(cancellationToken)`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `ToDictionaryAsync`, `FindAsync(keys, cancellationToken)`, `ToPagedListAsync(page, size, null, cancellationToken)`) and to the helper services they call (`RoleService.GetRoleIdByNameAsync`, `PermissionService.UserHasPermissionAsync`, ...). Keep the parameter optional (`= default`) so other callers and existing NSubstitute setups keep working.
- **GET only.** Do not pass the token to `SaveChangesAsync` or any write: a write stopped halfway is worse than one that finishes after the caller left.
- **Avoid calls that cannot take a token** on a GET path, for example `UserManager.GetUsersInRoleAsync`. Express them as an EF filter in the same query instead (`RoleService.OnlyUsersWithRoleName`, `ExcludeUsersWithRole`).
- **Do not catch `OperationCanceledException`** in actions or services. `RequestAbortedExceptionFilter` answers it with 499 when the caller is gone and logs it at Debug level.
- **CA2016 is a build warning** (`src/api/.editorconfig`). A CA2016 warning means a token was dropped somewhere on the path; fix it rather than suppressing it.

### Tests

- Mocked DbSets (`MockDbSetForAsync`, `SetDbSetDataForAsync`, `MockDbContext`) honour a cancelled token the way EF does. A new or changed GET service method gets a test that passes `new CancellationToken(true)` and expects `Throws.InstanceOf<OperationCanceledException>()`.
- Stub methods that take a token with `Arg.Any<CancellationToken>()`. A stub without it only matches `CancellationToken.None` and silently returns a default value once a test passes a real token.

## Permissions and restricted roles

Roles are built from module permissions, and some leave most modules out, for example a role with only `VACATIONS_BASIC` and `TIMEREGISTRATION_BASIC`. "Holds permission X" always means what `PermissionService.GetUserPermissionsAsync` returns: a permission of any of the user's roles, in a module that is active for the organization.

### Notifications go only to people who can open the module

- **Email services derive from `NotificationServiceBase`.** A module's service passes its basic permission to the base constructor, for example `base(appSettings, mailTemplate, mailingService, permissionService, BasicPermissions.Event)`, and the base drops receivers without it before rendering. A new module email service does the same.
- **Wall posts, comments and mentions** need `WallReadPermission.For(wallType)`: `EVENT_BASIC` on event walls, `WALL_BASIC` elsewhere. Roles such as External read event walls on the event page without `WALL_BASIC`.
- **Bell notifications** filter their recipient ids in `NotificationService` (core and premium) with the same permission as the matching email.
- **Any other recipient list** goes through `IPermissionService.FilterEmailsByPermissionAsync` or `FilterUserIdsByPermissionAsync`, which look users up in batches. Do not check permissions one recipient at a time.
- **Being involved does not exempt an email.** Kudos received, a report joining an event (sent to the manager) and a book taken all need the module's permission: the recipient could not open the link otherwise.
- **Keep these exempt:** vacation and overtime (managers get them by being the manager, whatever their own role), service requests (marker roles such as `ServiceRequestNotification` carry no module permission), and birthday, support and account mail (administrators or the account's own user). The web app's notification settings always show the vacation and time registration toggles for that reason.

### Lists of users

To list only users who hold a permission, add `PermissionService.OnlyUsersWithPermission(permission)` to the users query, as `EmployeeListingService` does, so paging and counting stay in SQL.

### Endpoints about one user

- **A user's own record does not need the module permission.** When the user id is in the route or query string, name it in the attribute: `[PermissionAuthorize(Permission = BasicPermissions.ApplicationUser, OwnUserIdParameter = "id")]` lets callers in for their own id and keeps the permission for anyone else.
- **When the id is in the body,** the attribute cannot see it. Check "the user themself or an `APPLICATIONUSER_ADMINISTRATION` holder" in the action, as `PutPersonalInfo` (`CanAccessAsync`), `PutJobInfo`, `PutOfficeInfo` and `PutExams` do, and leave the basic-permission attribute off.
- **Endpoints that only read or change the signed-in user** (`User/GeneralSettings`, `User/Notifications`, `User/Logins`) take the user from the token and need only `[Authorize]`.

### The employee list

`EMPLOYEELIST_BASIC` marks the people on the employee list. Only they:

- request their own vacations (`POST` and `PUT Vacations/Requests` carry the permission);
- keep their own time table and overtime. Every time registration action on the caller's own record goes through `TimeRegistrationSupport.ThrowIfNotEmployeeAsync`, either through `ResolveAsync` or called directly;
- appear in time registration's employee lists (`EmployeeIdsAsync`, a manager's team), and so get the month-end "submit your time" reminder. Someone off the list still has a time table in a month they logged time in, so their months stay reviewable after a role change. `ActiveEmployeeIdsAsync` (the employee list plus `LoggedEmployeeIdsAsync`) is that set: lists, the report, auto-fill on lock and the manager reminder use it;
- save job info and show working hours on their profile. New users who are not confirmed yet (`NewUser` role) can too, so they can fill in their profile.

A manager without it still manages their reports: team vacations, team time tables, overtime review, and the "approve your team's time" reminder.

### Welcome kudos

Confirming a new user always adds the `User` role and a pending welcome kudos, and administrators often switch to a restricted role afterwards. `KudosService.RemoveWelcomeKudosWithoutPermissionAsync` removes pending welcome kudos of the given users when they do not hold `KUDOS_BASIC`. Pass only the users whose roles changed: the confirmed user, the `PutJobInfo` target, users taken off a role and members of a deleted role. Changing a role's permissions does not call it, so unticking a permission by mistake removes nothing. A new endpoint that takes users off roles calls it too.

### Organization filter

`EfRepository` scopes `IOrganization` entities to the signed-in user's `OrganizationId` claim, and falls back to the `DefaultOrganizationId` setting only when there is no request user (background work). One local API serves tenants whose organizations have different ids, so do not filter request data by `DefaultOrganizationId`.

## NuGet packages

Every version is set in `Directory.Packages.props`; project files name a package without a version.

- **List what is behind** with `dotnet list Shrooms.Net10.slnx package --outdated --highest-minor`. It shows the newest release inside each current major; without `--highest-minor` it shows new majors.
- **Check the license of every new version before taking it,** patch and minor releases included: PDFsharp went from MIT to AGPL in a minor release. The license is the `<license>` element of `%USERPROFILE%\.nuget\packages\<id>\<version>\<id>.nuspec`. When it names a file, read the file. Take a version only when it is MIT, Apache-2.0 or BSD, or carries the license the package already had.
- **Two packages are not permissive today:** EPPlus (Polyform Noncommercial 1.0.0) and Hangfire (LGPL v3, or a commercial license). A new version of either keeps that status only while its license file is unchanged.
- **Keep the Microsoft platform group on one version,** and `Aspire.AppHost.Sdk` in `Simoona.AppHost.csproj` on the version of the `Aspire.Hosting.*` packages.
- **After a bump,** build the solution and run the three test projects. They do not start the API, so after a major bump of something that only works at runtime (SQL client, Swagger, telemetry) start the API and check it as well.
- **A package that is held back** gets a row in the table below, with the reason. Remove the row when the reason is gone.

### Held back on purpose (checked 2026-12-10)

| Package | Stays on | Newer | Why |
| --- | --- | --- | --- |
| PDFsharp | 6.2.4 | 6.5.0 | 6.5.0 is AGPL-3.0-only. 6.2.4 is the last MIT release. |
| SixLabors.ImageSharp, SixLabors.ImageSharp.Web | 2.x | 4.x | 2.x is Apache-2.0. 4.x ships its own license file instead; read it before upgrading. 2.1.13 still has open security advisories that only a newer major fixes. |
| EPPlus | 7.x | 8.x | The 8.x license file has not been reviewed. |
| Microsoft ASP.NET Core and EF Core, LinqKit.Microsoft.EntityFrameworkCore | 10.x | 11.x | 11.x targets `net11.0` only. |
| Microsoft.Data.SqlClient | 7.1.x | 8.0.0 | EF Core 10's SQL Server provider is built against 6.1. 8.0 also stops bringing in `System.IdentityModel.Tokens.Jwt`, which `JwtTokenService` gets through it. Not tried against a database. |
| Microsoft.ApplicationInsights.AspNetCore | 2.x | 3.x | 3.x runs on OpenTelemetry and throws "A connection string was not found" when none is set. That is the default here (`EnableAITelemetry` false, empty `AIInstrumentationKey`), and nine mail tests fail on it. |
| Aspire.Hosting.*, Aspire.AppHost.Sdk | 13.x | 17.x | 17 marks `Aspire.AppHost.Sdk` and `AddProject<T>` obsolete (ASPIRE012). The AppHost has to move to `Microsoft.NET.Sdk`, `Aspire.Hosting.Dotnet` and `AddDotnetProject` first. |

## Async assertions in tests (NUnit 5)

`Assert.ThrowsAsync`, `Assert.CatchAsync` and `Assert.DoesNotThrowAsync` return a task. **Always `await` them**, in an `async Task` test:

```csharp
[Test]
public async Task Save_Invalid_Throws()
{
    var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _sut.SaveAsync(dto, userOrg));
    Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.UiPreferencesInvalid));
}
```

- **Without `await` the test passes whatever happens.** The call returns a task nobody looks at, and the compiler says nothing when the test method is `void`.
- **The same goes for a helper that asserts.** A helper that awaits one of these calls returns `Task`, and every caller awaits it (see `AssertInvalid` in `UiPreferencesServiceTests`).
- **Await NSubstitute checks on async members** too (`await _uow.DidNotReceive().SaveChangesAsync(...)`), so CS4014 stays at zero and a real missing `await` stands out.
- `Assert.That(async () => ..., Throws.InstanceOf<T>())` still evaluates in place and needs no `await`.

## Object mapping (Mapster)

Maps are Mapster `IRegister` classes in `Shrooms.Presentation.ModelMappings/Profiles` and `Shrooms.Premium/Presentation/ModelMappings/Profiles`. Controllers and services inject `MapsterMapper.IMapper`, which is `ShroomsMapper` over `MapsterConfiguration.Create()`.

- **Every map has a snapshot** in `Shrooms.Premium.Tests/ModelMappings/Snapshots`: what it gives on generated, empty and hand-written samples, mapped onto a new object and onto an existing one. `MappingSnapshotTests` fails when a result changes.
- **When the change is meant,** run `dotnet test Shrooms.Premium.Tests --filter "FullyQualifiedName~MappingSnapshotTests.Regenerate"`, then rebuild, and review the snapshot diff as part of the change. A new register needs this too: `EveryRegisteredPair_HasASnapshot` fails until its snapshot exists.
- **A map that needs a certain input** (a JSON string, a cycle, an abstract source) gets a sample in `HandWrittenSamples`.
