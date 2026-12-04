# QLVPP source code architecture

The Office Supply Management system is an internal application for one company with multiple departments, a central warehouse and departmental warehouses. An Angular single-page application calls an ASP.NET Core REST API. The backend is a layered modular monolith with one API host and one SQL Server business database. Purchasing, inventory and approvals are logical modules within this host and can share a SQL transaction.

The [architecture baseline](ARCHITECTURE.md) captures approved design decisions. The sections below describe the repository as implemented. [Vietnamese version](VI/docs/SOURCE-ARCHITECTURE.md)

## System layout

```mermaid
flowchart LR
    U[Employees and operational staff] --> UI[Angular SPA]
    UI -->|HTTPS REST and session cookie| API[ASP.NET Core API]
    API --> APP[Application handlers]
    APP --> DOMAIN[Domain models]
    APP -->|Feature-specific ports| P[EF Core and SQL adapters]
    P --> DB[(SQL Server)]
    API --> R[Account recovery background service]
    R --> SMTP[MailKit SMTP when enabled]
```

For IIS, the publish workflow places the Angular build in the API's `wwwroot`, so the SPA and `/api/v1` share an HTTPS origin. The fallback serves Angular deep links. In development the Angular proxy sends relative `/api/**` requests to `https://localhost:7081`. `/health/live` checks API availability and `/health/ready` verifies the configured SQL connection and compatibility level. OpenAPI is mapped in Development. Migrations are applied separately from API startup. [API startup](../src/backend/OfficeSupply.Api/Program.cs) · [Development proxy](../src/frontend/office-supply-web/proxy.conf.json) · [Run and publish guide](../README.md)

## Technology stack

| Area | Technology in this checkout |
| --- | --- |
| Backend | C# and ASP.NET Core 9 targeting `net9.0`. The solution pins .NET SDK 9.0.321 with patch roll-forward. Built-in dependency injection wires explicit handlers. |
| Database | SQL Server 2016 is the approved target. EF Core SQL Server 9.0.23 generates SQL for compatibility level 130. Some write paths use explicit SQL locks through Persistence. |
| Frontend | Angular, CLI, Material and CDK 22.3.0, TypeScript 6.0.3, RxJS 7.8.2. The package manifest requires Node `>=24.15.0 <25` and npm 11. |
| Authentication and operations | ASP.NET Core Identity and antiforgery, Serilog request logging, OpenTelemetry ASP.NET Core tracing instrumentation and MailKit for account email. |
| Testing | xUnit v3 for Domain, Application and dependency checks, `WebApplicationFactory` and SQL Server for API integration, Vitest for Angular and Playwright for browser workflows. |

[.NET SDK](../global.json) · [Backend build settings](../Directory.Build.props) · [NuGet versions](../Directory.Packages.props) · [Frontend package manifest](../src/frontend/office-supply-web/package.json) · [SQL compatibility decision](ARCHITECTURE.md#decisions-and-operations)

## Backend project boundaries

| Project | Responsibility | Direct project references |
| --- | --- | --- |
| `OfficeSupply.Api` | Composition root in `Program.cs`, controllers, HTTP contracts and mapping, authentication policies and middleware. | Application, Contracts, Persistence, Infrastructure |
| `OfficeSupply.Contracts` | Request and response types for the HTTP boundary. | None |
| `OfficeSupply.Application` | Feature handlers, input validation and ports such as `IInventoryQueries` and `IStockReservationStore`. | Domain |
| `OfficeSupply.Domain` | Entities and business rules, such as `Warehouse`, `StockBalance`, `StockMovement` and `StockReservation`. | None |
| `OfficeSupply.Persistence` | `OfficeSupplyDbContext`, Identity stores, EF configurations and migrations, SQL queries and transactional writes. | Application, Domain |
| `OfficeSupply.Infrastructure` | External adapters. The current registration wires `IAccountEmailSender` to the MailKit SMTP sender. | Application, Domain |

Follow the HTTP entry point under `Controllers`, then the handler and port under `Application/Features`, the business rule under `Domain` and the concrete store or query under `Persistence`. `Program.cs` composes these projects with `AddApplication`, `AddPersistence` and `AddInfrastructure`. The architecture tests check project dependencies. [Solution](../OfficeSupplyManagement.slnx) · [Dependency tests](../tests/OfficeSupply.Architecture.Tests/ProjectDependencyTests.cs)

## Angular application

`src/app/app.routes.ts` defines lazy feature routes for catalog, requests, purchasing and inventory. Standalone components use Angular Material, Signals for local state, RxJS and `HttpClient` for data access, and reactive forms. Shared workspace dialogs support list actions while retaining the list context. The source locale is Vietnamese (`vi`). `app.config.ts` configures `HttpClient` to copy `XSRF-TOKEN` into `X-XSRF-TOKEN` on eligible requests. Existing screens call their feature API adapters. The OpenAPI generator can produce a client for future adoption. [Routes](../src/frontend/office-supply-web/src/app/app.routes.ts) · [App configuration](../src/frontend/office-supply-web/src/app/app.config.ts) · [Workspace dialogs](../src/frontend/office-supply-web/src/app/shared/workspace-dialog) · [Client generation](../README.md#generate-the-angular-api-client)

## Request flow through the inventory module

1. On a stock balance read, `InventoryQueriesController` calls `InventoryQueryHandler`. Persistence implements `IInventoryQueries`, applies warehouse scope in SQL before counting and paging, and projects `AsNoTracking` results into read models. The API maps the result to HTTP DTOs. [Controller](../src/backend/OfficeSupply.Api/Controllers/Inventory/InventoryQueriesController.cs) · [Read port](../src/backend/OfficeSupply.Application/Features/Inventory/IInventoryQueries.cs) · [SQL queries](../src/backend/OfficeSupply.Persistence/Inventory/InventoryQueries.cs)
2. To reserve stock, the browser sends `POST /api/v1/consolidations/reservations` with the requisition line, warehouse, quantity, CSRF token and `Idempotency-Key`. `StockReservationsController` reads the HTTP inputs. `StockReservationHandler` validates the identifiers and quantity, builds `CreateStockReservation` and calls `IStockReservationStore`. [Controller](../src/backend/OfficeSupply.Api/Controllers/Inventory/StockReservationsController.cs) · [Handler](../src/backend/OfficeSupply.Application/Features/Inventory/StockReservationHandler.cs) · [Command](../src/backend/OfficeSupply.Application/Features/Inventory/CreateStockReservation.cs)
3. `StockReservationStore` opens a serializable transaction, requires the consolidation permission with `All` scope, and locks the operation key, requisition and affected stock pair as needed. It checks eligibility, remaining demand and available stock before calling the domain rule. Reservation, balance, audit and replay result commit in the same transaction. The response includes an ETag. Releasing held stock is a separate action that takes `If-Match` and `Idempotency-Key`. [SQL store](../src/backend/OfficeSupply.Persistence/Inventory/StockReservationStore.cs) · [Reservation contract](API-CONTRACTS.md#stock-reservation-creation-s45)
4. `StockBalance` represents one warehouse and product pair. `Available = OnHand - Reserved`. Reservations and releases change `Reserved`. `StockMovement` records physical stock changes. The `InventoryTransaction` component stages the ledger and physical balance changes within the caller's transaction. [Domain balance](../src/backend/OfficeSupply.Domain/Inventory/StockBalance.cs) · [Inventory transaction](../src/backend/OfficeSupply.Persistence/Inventory/InventoryTransaction.cs) · [Ledger design](DATA-SCHEMA.md#consistency-and-indexes)

## Data integrity and access control

`Warehouse` illustrates how Domain and Persistence share responsibility. Domain normalizes the code and name, identifies a central warehouse by its null `DepartmentId`, and preserves the warehouse record when deactivating it. `WarehouseConfiguration` maps the entity to `inventory.Warehouses`, keeps codes unique and uses filtered unique indexes to allow at most one active central warehouse and one active warehouse per department. [Warehouse entity](../src/backend/OfficeSupply.Domain/Inventory/Warehouse.cs) · [EF mapping](../src/backend/OfficeSupply.Persistence/Configurations/WarehouseConfiguration.cs)

SQL schemas include `identity`, `organization`, `catalog`, `supplier`, `procurement`, `inventory`, `notification` and `system`. EF configurations define precision, foreign keys, constraints and indexes. Versioned writes use SQL `rowversion` and HTTP ETags where required by the endpoint. Idempotent operations scope replay by user, operation and key. The API reports stale versions with `412` and state or idempotency conflicts with `409` according to the endpoint contract. [EF configurations](../src/backend/OfficeSupply.Persistence/Configurations) · [Migrations](../src/backend/OfficeSupply.Persistence/Migrations) · [HTTP conventions](API-CONTRACTS.md#general)

The API authenticates with a Secure, HttpOnly session cookie and validates the server-side session. Unsafe controller requests pass through the antiforgery filter. Server-side authorization combines permission and resource scope (`Own`, `Department`, `Assigned`, `All`), with warehouse assignments used where relevant. Angular guards guide navigation. API policies and scoped queries control access and can omit sensitive price fields. [API startup](../src/backend/OfficeSupply.Api/Program.cs) · [Permission scopes](../src/backend/OfficeSupply.Domain/Authorization/PermissionScope.cs) · [Security design](SECURITY.md)

## Implemented scope and design backlog

| Area | State in this checkout |
| --- | --- |
| Accounts and master data | Login and recovery, users, roles, departments, employees, manager assignments, audit, categories, units, products, suppliers, warehouses and warehouse assignments. |
| Requests | Ordering cycles, requisition drafts, submission, approval, return for correction, resubmission, rejection and eligible cancellation. |
| Inventory and consolidation | Balance and movement reads, stock reservation and release, and shortage calculation to consolidate approved demand. The physical ledger has infrastructure for posting, while receipt, transfer, issue and stocktake HTTP workflows remain in the design scope. |
| Purchasing | Quotation lifecycle, effective supplier price history, PO drafts and demand allocations, confirmation, eligible cancellation and vendor CSV export. The PO close action appears in the API baseline. Current purchase order controller actions end at confirmation and cancellation. |
| Notifications and downstream work | Selected business actions stage recipient-specific events in the SQL outbox. The registered background service handles account recovery using an in-process queue. Hangfire and business outbox dispatch, the notification inbox, invoices and payments, and general reporting remain design scope. |

[API controllers](../src/backend/OfficeSupply.Api/Controllers) · [SQL outbox writer](../src/backend/OfficeSupply.Persistence/Outbox/SqlOutboxWriter.cs) · [Product scope](PRD.md#2-functional-requirements) · [Sprint 5 acceptance and Sprint 6 handoff](reports/SPRINT-05-ACCEPTANCE.md)

The approved baseline mentions FluentValidation and `IUnitOfWork`. The current code uses explicit validation in handlers and transactions owned by scoped Persistence stores on `OfficeSupplyDbContext`. The Sprint 5 report also records an OpenAPI discrepancy for restricted prices. It reports `unitPrice` as required on some generated models even though the API can omit that field. [Backend baseline](ARCHITECTURE.md#repository-and-dependency-rules) · [Reservation handler](../src/backend/OfficeSupply.Application/Features/Inventory/StockReservationHandler.cs) · [Sprint 5 acceptance](reports/SPRINT-05-ACCEPTANCE.md)

## Verification entry points

The backend solution contains Domain, Application, Architecture and API integration test projects. SQL-dependent tests use a dedicated test database configured through `QLVPP_SQL_TEST_CONNECTION_STRING`. The default Playwright suite serves Angular with mocked API routes. Dedicated Playwright configurations cover selected workflows against a real test API. Repository scripts and local commands are documented in the README. [Backend solution](../OfficeSupplyManagement.slnx) · [Default Playwright configuration](../src/frontend/office-supply-web/playwright.config.ts) · [Quality checks](../README.md#quality-checks)
