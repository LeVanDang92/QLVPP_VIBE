# Office Supply Management (QLVPP)

Internal stationery ordering, approvals, purchasing, inventory and payment tracking. Sprint 1 provides Identity sessions, account recovery, user and role administration, department and employee administration, department manager assignment and an audit log.

Sprint 2 implements categories, units of measure, products, suppliers, warehouses and user warehouse assignments. See the [Sprint 2 acceptance report](docs/reports/SPRINT-02-ACCEPTANCE.md) for test evidence and release prerequisites.

Sprint 3 implements monthly order cycles and the requisition workflow from draft through submission, approval, return, resubmission, rejection and eligible cancellation. Review the acceptance status and database evidence before planning release or downstream work. [Sprint 3 acceptance report](docs/reports/SPRINT-03-ACCEPTANCE.md)

## Prerequisites

- .NET SDK 9.0.321 or a stable patch in its feature band. See [global.json](global.json).
- Node.js 24 LTS, at least 24.15.0 and below 25, with npm 11. The verified Node version is in [.node-version](.node-version). Use the workspace Angular CLI through npm scripts.
- Access to the approved development SQL Server for API readiness. Use a separate authorized test database for SQL integration tests. Builds, liveness and the other tests can run without SQL Server.
- VS Code and Git. Accept the workspace extension recommendations for C# Dev Kit, Angular Language Service, ESLint and Prettier.

Check from the project root using PowerShell.

```powershell
dotnet --version
node --version
npm --version
git --version
```

Use `dotnet --version` to confirm the .NET 9 SDK from `global.json`. If using workspace-local Node, prepend it to the PowerShell path from the project root.

```powershell
$env:Path = "$(Resolve-Path .local/node-v24.22.3-win-x64);$env:Path"
```

## Start the API and frontend

From the project root, restore locked packages and trust the ASP.NET Core development certificate.

```powershell
dotnet restore OfficeSupplyManagement.slnx --locked-mode
dotnet tool restore
dotnet dev-certs https --trust
```

The shared source file `src/backend/OfficeSupply.Api/appsettings.Development.json` holds the SQL connection string for `VPP_VIBE_DB`. Set the SQL username and password in `ConnectionStrings:DefaultConnection` and start the API with the `https` launch profile. This setup requires no per-machine User Secrets or environment variable. The file is used in Development and excluded from publish output.

Enable encryption, set `Persist Security Info=False`, and use a 15-second connection timeout. The approved development environment may use `TrustServerCertificate=True` if it lacks a trusted SQL certificate. Production requires certificate validation. Review the actual server version, compatibility level and schema before generating a migration.

Start the API.

```powershell
dotnet run --project src/backend/OfficeSupply.Api --launch-profile https
```

In a second terminal:

```powershell
Set-Location src/frontend/office-supply-web
npm ci
npm start
```

- Angular serves at `http://localhost:4200`. The dev proxy forwards relative `/api/**` requests to `https://localhost:7081`. Certificate verification is relaxed for this loopback proxy target only.
- `https://localhost:7081/health/live` checks whether the API process can serve requests.
- `https://localhost:7081/health/ready` checks the configured SQL connection and database compatibility level. It returns HTTP 503 if SQL is unreachable or the database compatibility level is below 130.
- `https://localhost:7081/openapi/v1.json` exposes the development OpenAPI document.
- `GET /api/v1/auth/csrf` issues the antiforgery cookies. Unsafe controller requests must send `X-XSRF-TOKEN`.

To debug in VS Code, open the project root, run the restores above, and select **Office Supply (API + Angular)** in **Run and Debug**. The compound builds the API and starts Angular, then opens Edge for frontend debugging.

In Visual Studio Community 2022 17.14, open `OfficeSupplyManagement.slnx`, set `OfficeSupply.Api` as the startup project, choose the `https` profile, then press **F5**. Start Angular separately with `npm start` as shown above.

### Generate the Angular API client

Start the Development API with the `https` profile and trust its development certificate as shown above. Run these commands from the repository root.

```powershell
Set-Location src/frontend/office-supply-web
npm ci
npm run api:generate
```

The command reads `https://localhost:7081/openapi/v1.json` by default and replaces the generated services and models under `src/app/core/api/generated`. This directory is regenerated locally. To use a saved OpenAPI file, run `npm run api:generate -- --input path/to/openapi.json`.

When adopting a generated service, register `provideDefaultClient({ basePath: '' })` for same-origin requests. Keep Angular's existing XSRF configuration and pass `If-Match` and `Idempotency-Key` through `HttpHeaders` in the request options when required by the contract. The current application screens still use their existing API adapters.

## Publish QLVPP to IIS

This build targets .NET 9 for compatibility with Visual Studio 2022. Microsoft ended .NET 9 support on November 10, 2026. For an IIS environment approved to run this build, the matching hosting bundle is .NET 9. [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) Build the API and copy the production Angular assets under the same site's web root. Run these commands from the repository root with Node 24 on the path.

```powershell
dotnet publish src/backend/OfficeSupply.Api/OfficeSupply.Api.csproj -c Release -o .local/publish/iis-api
Push-Location src/frontend/office-supply-web
npm run build
Pop-Location
New-Item -ItemType Directory -Force .local/publish/iis-api/wwwroot
Copy-Item src/frontend/office-supply-web/dist/office-supply-web/browser/* .local/publish/iis-api/wwwroot -Recurse -Force
```

The publish folder includes `web.config` and `appsettings.Production.json`. Point the IIS application's physical path to the deployed files and run the app in the `Production` environment. Before starting the app, replace the SQL placeholders in `ConnectionStrings:DefaultConnection` in the deployed `appsettings.Production.json` with the SQL server, database, username and password approved for IIS. Use the SQL server name that matches its trusted certificate. Retain this configured file when redeploying so the template does not replace it.

Deploy the reviewed database migrations before starting the new release. Use a separate migration identity and give the application login only the database permissions it needs. Bind the site at the HTTPS root and keep a persistent Data Protection key store for the IIS application pool identity across recycles. After startup, check `/health/live`, `/health/ready` and a direct navigation to `/login` on the same origin.

## Quality checks

From the project root:

```powershell
dotnet restore OfficeSupplyManagement.slnx --locked-mode
dotnet build OfficeSupplyManagement.slnx --no-restore -warnaserror
dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes
dotnet test OfficeSupplyManagement.slnx --no-build
dotnet list OfficeSupplyManagement.slnx package --vulnerable --include-transitive
```

The xUnit suite uses Microsoft Testing Platform. To include the Identity store, seed and SQL readiness integration tests, use the dedicated `VPP_VIBE_TEST_DB` with the reviewed migrations already applied. The Identity store test writes temporary records inside a rolled-back transaction. The following PowerShell commands reuse credentials from the development JSON and switch only the database name for the test process.

```powershell
$config = Get-Content 'src/backend/OfficeSupply.Api/appsettings.Development.json' -Raw | ConvertFrom-Json
$sql = New-Object System.Data.SqlClient.SqlConnectionStringBuilder($config.ConnectionStrings.DefaultConnection)
$sql['Initial Catalog'] = 'VPP_VIBE_TEST_DB'
$env:QLVPP_SQL_TEST_CONNECTION_STRING = $sql.ConnectionString
try {
    dotnet test OfficeSupplyManagement.slnx
} finally {
    Remove-Item Env:QLVPP_SQL_TEST_CONNECTION_STRING
}
```

As of 2026-11-30, `VPP_VIBE_DB` has five migrations through `AddAdministrationIdempotency`. `VPP_VIBE_TEST_DB` has 18 migrations through `AddRequisitionSubmissionHistory`. Generate the reviewed idempotent EF deployment script, verify the target's history, and obtain authorization before running it on the main database. API startup does not run migrations. [S3.5 report](docs/reports/SPRINT-03-05-REQUISITION-SUBMISSION.md)

The API supports `POST /api/v1/auth/login`, `GET /api/v1/auth/me`, `POST /api/v1/auth/change-password` and `POST /api/v1/auth/logout`. Fetch `GET /api/v1/auth/csrf` before the first POST and send the latest `XSRF-TOKEN` value in `X-XSRF-TOKEN`. A password change invalidates existing sessions and requires signing in again.

The Angular sign-in page is available at `/login`. First-time accounts are sent to `/change-password` before opening `/account`. After changing the password, sign in again with the new password.

Choose **Quên mật khẩu?** to request account recovery. A user with an unconfirmed email receives a confirmation link first and can request a reset link afterward. Links use the configured `EmailConfiguration:PublicBaseUrl` and are valid for one hour.

Account recovery uses MailKit with STARTTLS and certificate validation. Development reads the SMTP username and password from API User Secrets. On IIS, provide `EmailConfiguration__Username` and `EmailConfiguration__Password` through the server environment. Enable `EmailConfiguration__EnableDelivery` only after validating the SMTP certificate and approving live delivery. The recovery request queue is scoped to the application process. A restart can discard queued requests.

For a newly migrated database, run `dotnet run --project src/backend/OfficeSupply.Api -- provision-admin <database> <username> <email>`. Supply the initial password in the current process as `QLVPP_BOOTSTRAP_ADMIN_PASSWORD`. The command checks the explicit target database and rejects a second administrator bootstrap.

From `src/frontend/office-supply-web`:

```powershell
npm ci
npm run build
npm run lint
npm run format:check
npm test -- --watch=false
npx playwright install chromium
npm run e2e
npm audit --audit-level=high
```

Playwright runs the Vietnamese interface with mocked API routes at `http://localhost:4201` using an empty proxy configuration. To verify real API and database behavior, use the published app on local HTTPS with its connection explicitly set to the authorized test database and live email disabled.

## Approved documentation

| File | Purpose |
| --- | --- |
| [AGENTS.md](AGENTS.md) | Repository workflow |
| [PRD](docs/PRD.md) | Scope, workflows and business rules |
| [Architecture](docs/ARCHITECTURE.md) | Stack and dependency boundaries |
| [Source code architecture](docs/SOURCE-ARCHITECTURE.md) | Current implementation, technology stack and inventory walkthrough ([Tiếng Việt](docs/VI/docs/SOURCE-ARCHITECTURE.md)) |
| [Project rules](docs/PROJECT-RULES.md) | Coding, testing and quality gates |
| [Data schema](docs/DATA-SCHEMA.md) | Logical database model |
| [API contracts](docs/API-CONTRACTS.md) | HTTP semantics |
| [Security](docs/SECURITY.md) | Authentication, permission and data protection |
| [UI design](docs/UI-DESIGN.md) | Layout and interaction guidelines |
| [Changelog](docs/CHANGELOG.md) | Project milestones |
