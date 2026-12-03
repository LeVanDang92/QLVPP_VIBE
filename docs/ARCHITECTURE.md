# System architecture
Status: mandatory baseline v1.0.

## Stack
.NET 9 / ASP.NET Core 9 / C# 13, SDK 9.0.321 baseline; EF Core SQL Server 9.0.23; SQL Server 2016 with database compatibility level 130 for QLVPP. Angular/CLI/Material 22.x; Node 24 LTS >=24.15.0 within 24.x; TypeScript 6.0.x, RxJS 7.x >=7.4.0. Choose latest compatible stable patch when bootstrapping, never previews. See ADR-07 for Visual Studio 2022 compatibility. Source: https://dotnet.microsoft.com/en-us/platform/support/policy ; https://angular.dev/reference/versions ; https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.SqlServer/9.0.23 .

Use built-in DI, Identity, antiforgery, OpenAPI, TimeProvider; FluentValidation (explicit invocation), Serilog, Hangfire with SQL storage, MailKit SMTP, OpenTelemetry; xUnit, WebApplicationFactory, Vitest and Playwright. SQL integration checks use an installed SQL Server instance. Verify compatible stable versions/licenses in Phase 0; no paid package by default, no MediatR/AutoMapper/NgRx/Redis unless ADR justifies. Manual mappings and explicit handlers. VS Code supports local development. Lock exact versions in manifests; docs describe constraints.

## Deployment and boundaries
```mermaid
flowchart LR
 U[Browser Angular] -->|HTTPS same origin| P[Reverse proxy]
 P --> A[ASP.NET Core API]
 A --> SQL[(SQL Server)]
 A --> J[Hangfire / Outbox worker]
 J --> SQL
 J --> M[SMTP]
 A --> F[Private file storage]
```
One deployable backend, one business database with module schemas; logical modules in layer DLLs, not independently deployed services. No claim of strict module isolation: enforce cross-module access through use cases/interfaces, not controllers or other modules' repositories. A single transaction may span modules. Serve SPA and /api through same origin; dev Angular proxy routes /api to HTTPS backend. SQL and job dashboard private. Persist Data Protection keys and files across restarts; production secrets outside repo. Separate dev/staging/prod databases. Deploy migrations via reviewed script/bundle before app startup; no automatic production migration. Daily encrypted backup and restore drill; readiness checks DB, liveness checks process. Structured logs/traces, no secrets.

## Repository and dependency rules
```text
OfficeSupplyManagement.slnx
src/backend/OfficeSupply.{Api,Application,Domain,Infrastructure,Persistence,Contracts}/
src/frontend/office-supply-web/
tests/OfficeSupply.{Domain.Tests,Application.Tests,Api.IntegrationTests,Architecture.Tests}/
docs/  deploy/  .vscode/
```
| Project | Responsibility | References |
|---|---|---|
| Domain | Entities, invariants, value objects, domain events | none |
| Contracts | Public request/response records | none |
| Application | Feature handlers, validators, ports, transaction orchestration | Domain |
| Persistence | DbContext, Identity stores, EF configurations, migrations, repository/query adapters | Application, Domain |
| Infrastructure | SMTP, file storage, background jobs, system integrations | Application, Domain |
| Api | Controllers, mapping Contracts ↔ Application, middleware, DI composition root | Application, Contracts, Persistence, Infrastructure |

Domain must not depend on EF/HTTP/Identity. Application uses feature-specific query/repository interfaces and IUnitOfWork; EF DbContext implements unit of work in Persistence. Avoid generic repository wrappers for every entity. Api registers dependencies via AddApplication/AddPersistence/AddInfrastructure. Scoped DbContext/handlers, singleton only thread-safe services. Identity account operations via Application port implemented by Persistence. Use explicit transaction on multi-write workflows; SQL concurrency/locks per DATA-SCHEMA. Use cases receive CancellationToken. Domain events only when useful; outbox persists notifications in same transaction. Hangfire claims outbox rows with lease, retries with backoff, dead-letters after 5 attempts; SMTP delivery at-least-once (duplicates possible on crash after send). Deduplicate in-app deliveries by unique key. Scheduled jobs use business timezone and unique event keys.

## Backend feature layout

Document numbering joins the caller's explicit transaction on the scoped Persistence DbContext. The generator locks the counter row or its missing key range on the composite primary key until the transaction completes. The owning operation handles idempotency before allocation and commits the counter with the document and its required audit, outbox and replay records. Retry SQL deadlocks at the whole idempotent operation boundary. The resulting document number stays immutable after commit. See the [S3.1 integration handoff](reports/SPRINT-03-01-DOCUMENT-NUMBERING.md).

`IOutboxWriter.Stage` adds a recipient-specific event to the caller's scoped DbContext inside an active transaction. The caller saves and commits it with the business mutation, history, audit and idempotency result. Capture recipient user IDs when the event occurs and use a stable occurrence ID per committed action. The unique EventKey rejects duplicates, and the caller rolls back on persistence failure. A successful command replay returns before staging. See the [S3.2 producer and worker handoff](reports/SPRINT-03-02-TRANSACTIONAL-OUTBOX.md).

Order-cycle writes use the operation's idempotency lock, when applicable, and then an update lock on the cycle's primary key. The writer evaluates deadline rules with `TimeProvider` after obtaining the cycle lock. Requisition submission takes the same cycle lock before its requisition lock, reads the committed state and evaluates the exclusive deadline before staging its effects. [S3.3 integration handoff](reports/SPRINT-03-03-ORDER-CYCLES.md)

Requisition draft writes take the applicable idempotency lock, then the cycle lock and the requisition lock when editing. They enforce the exclusive deadline under the cycle lock. Document numbering, aggregate insertion, the audit record and the replay response share one transaction. Every draft save advances the parent row version, including line-only edits. [S3.4 report](reports/SPRINT-03-04-REQUISITION-DRAFT.md)

Submission takes the same cycle and requisition locks after the idempotency lock. A serializable transaction protects current membership, manager assignments, grants and item eligibility through commit. The server evaluates the deadline immediately before the protected transition. The aggregate update, immutable ApprovalAction, audit, recipient-specific outbox event and replay result commit together. The ApprovalAction ID identifies the event occurrence. [S3.5 report](reports/SPRINT-03-05-REQUISITION-SUBMISSION.md)
A decision acquires the per-intent idempotency lock and the requisition primary-key update lock. Serializable reads protect the current department, employee, manager assignment and grants through commit. The cycle's submission window does not gate decisions. The root state, immutable history, audit, recipient outbox and replay response share a transaction. The actionable queue applies its scope before counting and paging in one serializable read. [S3.6 report](reports/SPRINT-03-06-APPROVAL-WORKFLOW.md)

Edit returned and submission share the transaction order of idempotency lock, current requester authorization, cycle lock and requisition lock. The server reads the open cycle and samples UTC under the locks. Edit returned commits the draft transition with history, audit and the replay response. A later submit re-resolves the approver and stages a fresh occurrence in the outbox. [S3.7 report](reports/SPRINT-03-07-RETURNED-RESUBMISSION.md)

Cancellation takes the same idempotency, cycle and requisition locks as owner workflows. The cycle lock coordinates with replacement creation. Cycle status and deadline do not gate cancellation. Starting in S4.5, cancellation checks every line for any historical reservation while holding the parent lock. Recognized earlier catalogs still allow cancellation when dependencies are absent. Unknown schema or missing metadata visibility blocks guarded operations. [S3.8 report](reports/SPRINT-03-08-REQUISITION-CANCELLATION.md)

Inventory posting accepts a complete physical movement batch inside the owning transaction and shared scoped DbContext. The engine seeks the StockBalances composite PK with UPDLOCK/HOLDLOCK and takes keys in warehouse then product order using .NET Guid comparison. It reads fresh balances, verifies durable sources and the latest committed movement time under those locks, and stages ledger rows and balance projections together. Equal UTC times are allowed. Ledger history uses OccurredAt then SQL identifier ordering. The owner includes required business state, audit, outbox and idempotency effects in its commit, and retries the entire operation on SQL deadlock through the existing bounded retry. For a flow involving requisitions or allocations, acquire the applicable idempotency, cycle, requisition and demand/dependency locks before stock keys. [S4.3 report](reports/SPRINT-04-03-INVENTORY-TRANSACTION.md)

Reservation creation takes the idempotency lock, checks current authority, locks the requisition PK and reads the demand line and current eligibility under Serializable. The shared parent lock protects the first reservation and later writes for all lines. The stock pair uses the S4.3 composite lock before stock validation and updating Reserved. The reservation, balance, audit and idempotency response commit together. Release, purchase allocation and fulfillment must preserve demand and stock locking and extend historical cancellation checks before their writes are enabled. [S4.5 report](reports/SPRINT-04-05-STOCK-RESERVATION.md)

Reservation release takes the intent lock and current grant, locates demand using read-committed reads and takes the requisition PK update lock. It reads the line, locks the reservation by PK and then takes the shared stock-pair lock. Authorized replay precedes version and exhaustion checks. One transaction advances reservation and balance versions and commits the audit and idempotency result. Release retains the historical dependency for cancellation. [S4.6 report](reports/SPRINT-04-06-RESERVATION-RELEASE.md)

Shortage reads validate coverage, count and project the page under one Serializable transaction with shared locks. SQL aggregates active reservations and open purchase allocations independently per demand line before paging. The queries and writers share the source expressions and domain coverage calculation. The phase-specific schema guard controls source availability. Future downstream modules must aggregate their own components by RequisitionItemId and use the protected write boundary. [S4.7 report](reports/SPRINT-04-07-DEMAND-SHORTAGE.md)

PO confirmation owns one Serializable transaction. After locking the idempotency intent and checking grants, it locates demand without retaining child locks, locks sorted requisition roots, and takes the PO root update lock. It rechecks rowversion and the full demand-key set, then validates coverage and eligibility. It locks direct quotation roots in sorted order before sorting and locking Supplier/Product/Currency price ranges. S5.3 price creation uses the same quotation-before-price order. Reservation and release share the requisition boundary and take stock-pair locks later. Confirmation needs no stock-pair lock because it changes demand coverage only. Audit, confirmed status and replay commit together. [S5.7 report](reports/SPRINT-05-07-PURCHASE-CONFIRMATION.md)

PO cancellation uses the same idempotency, sorted requisition-root and PO-root lock sequence. It verifies the known receipt-free schema before loading the aggregate, checks allocation coverage under the locks, and commits the cancellation, counter updates, audit and replay together. The Sprint 6 receipt integration must replace the phase-specific gate with an authoritative receipt dependency check under compatible requisition and PO locks. [S5.8 report](reports/SPRINT-05-08-PURCHASE-CANCELLATION.md)

Vendor export owns a Serializable read transaction that checks current grants and locks the same PO root used by cancellation. SQL returns a bounded vendor projection and resolves the historical unit per line. The application serializes the completed projection into a bounded CSV after the transaction. [S5.10 report](reports/SPRINT-05-10-VENDOR-EXPORT.md)

Application/Features/{Module}/{UseCase}/ contains command/query, validator, handler, result; Domain/{Module}/ contains business models. Modules: Identity, Organization, Catalog, Suppliers, Requisitions, Approvals, Purchasing, Inventory, Payments, Notifications, Reports. Api/Controllers grouped by module. Persistence/Configurations by module; migrations in Persistence. Flow: controller → policy + DTO mapping → handler validation and resource authorization → domain rule → persistence/outbox transaction → result → response. Read queries project to DTOs with AsNoTracking, filter scope before materialization; no entity serialization. Global exception handler uses Problem Details; API version /api/v1. Use TimeProvider for testable UTC; business dates use configured Asia/Ho_Chi_Minh.

## Angular
src/app/core/{auth,interceptors,config}; shared/{components,directives,pipes}; layout; features/{module}/{pages,components,data-access,models}; app.routes.ts, app.config.ts. Standalone, lazy routes, zoneless default; Signals for local state, RxJS for HTTP/cancellation; typed reactive forms. API client generated from OpenAPI where useful; separate feature facade from HTTP client. Cookie session via relative URLs; XSRF convention in SECURITY. Never duplicate business authorization in UI as security boundary. Angular Material with design tokens, no global store until justified.

## Decisions and operations
ADR-01: layered modular monolith instead of microservices: simple deployment/transactions; split only on real operational need. ADR-02: same-origin cookie instead of browser JWT: smaller token exposure, requires CSRF. ADR-03: ledger plus balance projection for inventory: reliable audit and fast reads, atomic updates mandatory. ADR-04: explicit handlers instead of mediator dependency. ADR-05: latest stable .NET 11 STS, not LTS; monitor support. Add new ADR entry with context/options/decision/consequences in this file. Run locked restore, build, tests, lint and dependency scans locally. Deploy manually after review. Keep production credentials out of development environments.

ADR-06. Use the approved SQL Server 2016 server for QLVPP and configure EF Core 9 to generate SQL for compatibility level 130. Microsoft's current EF Core SQL Server provider lists SQL Server 2019 and later. Review migrations and validate SQL Server integration scenarios on a separate authorized SQL Server 2016 test database before applying schema changes. [EF Core SQL Server provider](https://learn.microsoft.com/ef/core/providers/sql-server/)

ADR-07. Target .NET 9 for debugging QLVPP in Visual Studio 2022 17.14 and VS Code. This supersedes the runtime version decision in ADR-05. Microsoft ended .NET 9 support on November 10, 2026. Review the runtime version before release. [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
