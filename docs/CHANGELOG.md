# Changelog
Optional; use Keep a Changelog categories and Semantic Versioning for application releases. Record meaningful user-visible or operational changes, not every commit. No application has been released yet.

## [Unreleased]
### Security
- S5.11 verified that the current IIS SQL principal can read and append stock ledger entries, with UPDATE, DELETE and ALTER denied. [Sprint 5 acceptance report](reports/SPRINT-05-ACCEPTANCE.md)
- S4.9 recorded UPDATE and DELETE access to the stock ledger under the SQL runtime then in use and blocked Sprint 4 acceptance pending SEC-01. [Sprint 4 acceptance report](reports/SPRINT-04-ACCEPTANCE.md)

### Added
- S5.10 adds access-controlled vendor CSV export from confirmed purchase order snapshots. [S5.10 report](reports/SPRINT-05-10-VENDOR-EXPORT.md)
- S5.9 adds the Angular purchasing workspace, order list, draft editor and detail, including supplier grouping, price source selection and versioned confirm/cancel actions. [S5.9 report](reports/SPRINT-05-09-PURCHASE-ORDER-UI.md)
- S5.8 adds atomic purchase order cancellation with outstanding allocation release, retained purchase history and receipt-schema protection. [S5.8 report](reports/SPRINT-05-08-PURCHASE-CANCELLATION.md)
- S5.7 adds atomic purchase order confirmation and integrates confirmed purchase allocation coverage into shortage, draft, reservation and requisition cancellation checks. [S5.7 report](reports/SPRINT-05-07-PURCHASE-CONFIRMATION.md)
- S5.6 adds purchase order draft APIs, transactional numbering, authoritative price selection and provisional demand allocations. [S5.6 report](reports/SPRINT-05-06-PURCHASE-DRAFTS.md)
- S5.5 adds the purchase-order aggregate, VND monetary invariants, optional price provenance and additive SQL schema. [S5.5 report](reports/SPRINT-05-05-PURCHASE-ORDER-FOUNDATION.md)
- S5.4 adds Angular quotation draft and lifecycle screens, plus permission-aware supplier price history, as-of filtering and a price creation dialog. [S5.4 report](reports/SPRINT-05-04-QUOTATION-PRICE-UI.md)
- S5.3 adds authorized supplier price history and effective lookup, transactionally reconciles price periods and stages scheduled BR-09 events. [S5.3 report](reports/SPRINT-05-03-SUPPLIER-PRICE-HISTORY.md)
- S5.2 adds quotation submission, acceptance, rejection and draft cancellation with version checks, replay and transactional audit. Acceptance leaves effective supplier prices untouched. [S5.2 report](reports/SPRINT-05-02-QUOTATION-LIFECYCLE.md)
- S5.1 adds quotation draft APIs, QTN document numbering, base-unit snapshots, versioned edits and permission-filtered price detail. Lifecycle actions and effective prices are scheduled separately. [S5.1 report](reports/SPRINT-05-01-QUOTATION-DRAFT.md)
- S4.8 adds the Angular consolidation workspace, scoped selectors, persisted reservation history and reserve/release dialogs. [S4.8 report](reports/SPRINT-04-08-CONSOLIDATION.md)
- S4.7 adds read-only shortage queries with consistent per-line coverage, SQL filtering and paging, and current consolidation authorization. [S4.7 report](reports/SPRINT-04-07-DEMAND-SHORTAGE.md)
- S4.6 releases the full unconsumed holding through a versioned, audited operation in the existing reservation schema. Released records remain in cancellation history. [S4.6 report](reports/SPRINT-04-06-RESERVATION-RELEASE.md)
- S4.5 adds transactional central stock reservation for approved demand and a cancellation guard that reads reservation history under the shared requisition lock. [S4.5 report](reports/SPRINT-04-05-STOCK-RESERVATION.md)
- S4.4 adds warehouse-scoped stock balances, movement history and filter options through read-only APIs and two Vietnamese Angular pages. [S4.4 report](reports/SPRINT-04-04-INVENTORY-QUERIES.md)
- S4.3 stages physical stock movements and exact balance changes in the owner's transaction with ordered SQL stock-key locks, source conflict detection and backdating checks. [S4.3 report](reports/SPRINT-04-03-INVENTORY-TRANSACTION.md)
- S4.2 adds the immutable stock movement ledger with signed quantities, durable source keys, reversal references and indexed history. Posting workflows will stage the ledger in their owning transaction. [S4.2 report](reports/SPRINT-04-02-STOCK-MOVEMENT.md)
- S4.1 adds the StockBalance model and migration with a warehouse–product key, exact quantities and SQL rowversion. The internal lookup distinguishes missing references from a pair without a balance row. [S4.1 report](reports/SPRINT-04-01-STOCK-BALANCE.md)
- S3.8 adds eligible owner cancellation with immutable history, transactional notifications, active-slot release and a check for unsupported downstream schemas. [S3.8 report](reports/SPRINT-03-08-REQUISITION-CANCELLATION.md)
- S3.7 reopens returned requests for correction and resubmits them through the existing submit action with current approver selection and immutable history. [S3.7 report](reports/SPRINT-03-07-RETURNED-RESUBMISSION.md)
- S3.6 adds single-level approval, rejection and return, with a scoped queue, immutable history and transactionally recorded notification events. [S3.6 report](reports/SPRINT-03-06-APPROVAL-WORKFLOW.md)
- S3.5 submits saved requisition drafts to one eligible department manager and records the transition, audit and notification outbox event in one transaction. [S3.5 report](reports/SPRINT-03-05-REQUISITION-SUBMISSION.md)
- S3.4 adds scoped requisition draft creation and editing with transactional numbering, exact quantity merging, historical units and aggregate version checks. [S3.4 report](reports/SPRINT-03-04-REQUISITION-DRAFT.md)
- S3.3 adds monthly cycle management with Vietnam-local deadlines, explicit lifecycle actions, transactional audit and recipient-specific outbox events. [S3.3 report](reports/SPRINT-03-03-ORDER-CYCLES.md)
- S3.2 adds recipient-specific outbox staging and durable EventKey uniqueness. Verified atomic commits, rollback, duplicate rejection and idempotency replay compatibility on SQL Server 2016 TEST. [S3.2 report and handoff](reports/SPRINT-03-02-TRANSACTIONAL-OUTBOX.md)
- S3.1 adds transactional document numbering. The `REQ` period comes from the order cycle, and the counter supports sequences from 1 through the bigint limit. Verified initialization, concurrency and rollback on SQL Server 2016 TEST. [S3.1 report and handoff](reports/SPRINT-03-01-DOCUMENT-NUMBERING.md)
- Approved v1.0 documentation baseline: PRD, architecture, project rules, data schema, API contracts, security and UI design; bilingual companion set.
- Phase 0 implementation plan and VS Code setup instructions.
- Department, employee and department manager domain models with unit coverage.
- Identity and organization migrations and a default permission catalog. Verified against the dedicated SQL Server 2016 test database.
- Initial administrator provisioning and Identity session endpoints for login, profile, password change and logout.
- Angular screens for sign-in, mandatory first password change, account details and logout.
- Email confirmation and password recovery using the existing Identity stores, with an SMTP transport and fake-mail test coverage.
- Permission-checked administration directories and department manager assignment with ETag and transactional audit.
- Administration forms, user and role changes with session revocation, organization changes, protected audit viewing and SQL-backed idempotency for administrative POST operations.
- Product category management with a searchable and filterable list, versioned changes, audited deactivation and SQL-backed idempotency. The additive category migration was verified on the dedicated SQL Server test database.
- Unit of measure management with the catalog permission policies, an active-status filter, versioned changes and audit history. Verified the schema and six approved seed units on the dedicated SQL Server test database, including preservation of customized records on seed replay.
- Product management with category and unit selectors, exact decimal stock thresholds, versioned mutations and audit history. Verified the product migration and preservation of inactive references on the dedicated SQL Server test database.
- Supplier management with optional contact information, supplier-specific permissions, active-status filtering, versioned mutations and audit history. Verified the additive supplier migration on the dedicated SQL Server test database.
- Warehouse management with scoped metadata reads, a department selector, audited versioned changes and SQL-backed idempotency. Verified the schema, concurrent uniqueness and approved central warehouse seed on the dedicated SQL Server test database.
- User Management supports audited replacement of warehouse assignments. Explicit assignments scope warehouse metadata reads when paired with an applicable grant, and effective changes invalidate the target user's existing sessions.
### Fixed
- Workspace panels and tables span the available content width. List filters use aligned text, selection and date controls, and requisition and order-cycle empty lists show a dedicated status. [Layout guidance](UI-DESIGN.md#layout-and-navigation)
- S3.9 reloads the current order cycle after a successful retry and restores keyboard focus when a requisition action dialog is dismissed. [Sprint 3 acceptance report](reports/SPRINT-03-ACCEPTANCE.md)
- Warehouse assignment and deactivation now take consistent row locks and retry a deadlock victim's idempotent transaction.
- OpenAPI declares successful creation and authentication responses and the headers required for mutations. Playwright's mocked suite uses an isolated frontend server without the development API proxy.
### Changed
- List actions open routed dialogs in catalog, suppliers, warehouses, requests, purchasing and administration. Closing refreshes the list with its current filters and page.
- Added `npm run api:generate` to regenerate Angular services and models from the Development OpenAPI document or a saved specification. [Local generation instructions](../README.md#generate-the-angular-api-client)
- S5.11 verified the end-to-end purchasing workflow and the Sprint 4-to-5 migration on isolated SQL Server 2016. The acceptance report tracks the remaining API contract checks. [Sprint 5 acceptance report](reports/SPRINT-05-ACCEPTANCE.md)
- Runtime target changed from original .NET 9 to supported .NET 11 STS; exact package patches to be locked at bootstrap.
### Security
- Same-origin session cookie, permission scopes and audit requirements specified.
- Added antiforgery cookie issuance and request validation for unsafe API controller methods. Test-host coverage verifies secure cookie attributes and the `CSRF_INVALID` response.

For each future release add version and ISO date; use Added, Changed, Deprecated, Removed, Fixed, Security headings only when relevant. Note breaking API/schema changes and migration/rollback instructions. Do not label documentation completion as a shipped application.
