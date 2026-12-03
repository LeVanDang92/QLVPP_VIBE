# Security design
Mandatory; server is the sole enforcement boundary.

## Authentication
Internal accounts provisioned by admin, no public signup. ASP.NET Core Identity with Guid keys, framework password hashing, unique normalized email/user name; password minimum 12 characters, allow long passphrases (at least 64), no forced periodic change unless compromised. Lock after 5 failed attempts for 15 minutes; generic login/reset responses, rate limit by account and IP (initial 10 login attempts/min/IP, tune behind trusted proxy). Reset token single-use via security stamp, expiry 1 h; email verified before reset. Initial admin seeded from secret only, force change on first login; no default password. Require MFA for admin before production; recovery codes protected. No logging passwords or reset tokens.

Same-origin HTTPS cookie `__Host-qlvpp-session`, Secure, HttpOnly, Path=/, no Domain, SameSite=Lax. Idle 30 min, absolute 8 h (server-enforced), no persistent remember-me in v1. Revalidate user active flag/security stamp and permission version on each request; disable/revoke/role change invalidates existing sessions. Use server-side session ticket store if individual session revocation implemented. API returns 401/403 instead of redirect. Login and logout are POST, logout invalidates session.

GET /api/v1/auth/csrf issues antiforgery cookie (HttpOnly) and readable request token cookie `XSRF-TOKEN` (Secure, SameSite=Lax, Path=/); Angular sends `X-XSRF-TOKEN` on same-origin unsafe methods. Validate server-side for POST/PUT/PATCH/DELETE including login/logout; refresh token after login/logout. No state changes on GET. Do not store credentials/tokens in localStorage. HTTPS/HSTS in production, no wildcard CORS, dev proxy preferred. Trust forwarded headers only from configured proxies.

## Roles, permissions and resource scope
Roles are bundles of explicit permissions; default deny; no implicit admin business access. User may hold multiple roles; union only authorized (permission, scope) pairs, never combine unrelated scope and permission. Department membership required for Department scope; Assigned means explicit assigned approver/warehouse; All means all company records for that permission. Own means creator/recipient. A resource check always follows policy check; list and export filter before query materialization. System roles and permissions catalog seeded; admin may assign roles, cannot grant arbitrary new permission keys or remove last active admin. Audit assignment/revocation.

| Permission | Default roles / scope |
|---|---|
| identity.manage, organization.manage, audit.view | SystemAdmin / All |
| catalog.view, suppliers.view | all authenticated business roles / All (supplier prices restricted separately) |
| catalog.manage, suppliers.manage, prices.view, prices.manage | PurchasingStaff / All; prices.view also Accountant, Management / All |
| cycles.manage, requisitions.consolidate | PurchasingStaff / All |
| cycles.view | all business roles / All |
| requisitions.create, requisitions.edit, requisitions.submit, requisitions.cancel | DepartmentStaff, DepartmentManager / Own within Department |
| requisitions.view | DepartmentStaff / Own; DepartmentManager / Department; PurchasingStaff, Management / All; WarehouseStaff / Assigned fulfillment |
| requisitions.approve | DepartmentManager / Assigned and Department |
| quotations.manage, purchase-orders.manage | PurchasingStaff / All |
| purchase-orders.view | PurchasingStaff, Accountant, Management / All; WarehouseStaff / Assigned warehouse |
| inventory.view | WarehouseStaff, WarehouseManager / Assigned; DepartmentStaff, DepartmentManager / Department; PurchasingStaff, Management / All |
| inventory.receive, inventory.transfer, inventory.issue, inventory.stocktake | WarehouseStaff / Assigned |
| inventory.reverse, inventory.stocktake.approve | WarehouseManager / Assigned |
| finance.view, finance.manage | Accountant / All; finance.view also Management / All |
| reports.view, reports.export | DepartmentManager / Department; WarehouseStaff, WarehouseManager / Assigned; PurchasingStaff, Accountant, Management / All for their authorized report types |
| notifications.view, notifications.read, profile.manage | all authenticated users / Own |

Department manager must be assigned on submission, cannot approve own request, and must still manage the department. If no eligible manager, submission fails with actionable error; admin assigns a different manager. Warehouse manager cannot approve own stocktake. Warehouse transfer requires source authorization and destination assignment or approved requisition destination; never arbitrary destination. Purchasing PO operations do not grant stock posting. Accountant cannot post warehouse movements. Reports never expose prices without prices.view or financial data without finance.view. Explicit checks also apply to IDs nested in request bodies, attachments, exports and counts. Unauthorized guessed IDs outside scope return 404; authenticated missing general permission returns 403.

Warehouse metadata reads accept either `organization.manage` or `inventory.view`. Each grant carries its own scope. `All` covers central and departmental warehouses. `Department` covers only the caller's active department and requires an active employee link. Both returned items and counts are scoped. Writes use only `organization.manage`, including authorization for the existing warehouse or requested department before replay. SystemAdmin uses its existing organization grant for metadata. Inventory balances and transactions continue to require their own permissions.

`WarehouseAccess` enables the Assigned branch of a valid Warehouse metadata permission. The SQL predicate checks an explicit link for the authenticated user and an active warehouse before applying paging or counting. Independent `Department` and `All` grants retain their scope. `Own` is inapplicable to warehouses. Assignment management and its active-warehouse selector require `identity.manage` with `All` and existing target-user management authority. Self-assignment follows the same checks. A user may be assigned before receiving an applicable Assigned grant.

An effective assignment change advances the target user's `PermissionVersion` and rowversion in the existing administration transaction. The existing per-request session check rejects older versions, including the administrator's own sessions after an effective self-assignment. An identical set has no invalidation side effects. The audit event `user.warehouses` stores the before and after warehouse IDs. Future inventory, purchasing, requisition and reporting actions must check their own permission with the applicable scope and resource. Transfers must verify the source and assigned or approved requisition destination.

Verify the application SQL principal has effective SELECT and INSERT permissions only on `inventory.StockMovements` before enabling posting. Keep the migration principal separate. This ledger relies on the SEC-01 permission check for protection against direct SQL changes by the application principal.

Draft creation and editing require the corresponding Own grant, an active employee in the requisition department, and `cycles.view All`. An existing draft also requires requester ownership. Department transfers preserve Own reads and end edits in the former department. Requisition reads apply the union of active Own, Department and All scopes before filtering and paging. Warehouse Assigned contributes no scope until fulfillment assignments exist.

Submission requires the requester's own active department membership and the explicit Own grant for `requisitions.submit`, including on replay. The assignee must be an active manager of the same active department, have active employee membership and hold both Assigned and Department scopes for `requisitions.approve`. Exclude the requester. No candidate or multiple candidates block submission. The existing DepartmentManager seed grants Assigned. Administrators must explicitly configure the companion Department grant for eligible managers.

A decision requires both approval scopes, assigned approver identity, membership in the active requisition department, current manager association and a different requester. Recheck these conditions in the transaction and before replay. Ineligible managers lose access to the actionable queue. Existing requisition read permissions still control detail and history access.

Edit returned requires the requester’s current Own edit grant and active membership of the requisition department. Resubmission independently rechecks the submit grant and resolves the current eligible assignee. Authorization is checked before replay. Existing read permissions continue to apply to expired or closed requests.

Cancellation requires the owner's current cancel grant with Own scope and active membership of the document department, including on replay. The S3.8 compatibility check needs SELECT on the migration history and VIEW DEFINITION on the procurement and inventory schemas. Insufficient visibility blocks cancellation.

S4.4 stock balances, movement history and filter options use only the caller's current `inventory.view` scopes. `Assigned` requires an active warehouse with an explicit assignment. `Department` requires an active employee in an active department and permits reads for that department's inactive warehouses. `All` includes inactive warehouses. Inactive products remain visible in history. Resource filtering runs in SQL before counts and paging. Movement source metadata is limited to its type until document-level authorization is available. A reversal includes the original movement ID only if the original warehouse is also readable.

S4.5 creates reservations with `requisitions.consolidate All`. The owning transaction checks the current grant and resolves both resource IDs before an idempotent replay. Inventory viewing, warehouse assignments and the SystemAdmin role grant no reservation access by themselves. Reservation writes use CSRF. Cancellation checks reservation history for every item under the same requisition lock. A fully released or consumed record still blocks cancellation. Unknown purchasing or inventory schema and insufficient metadata visibility block guarded operations until the relevant dependency checks exist.

S4.6 release uses the same permission and CSRF checks. The transaction resolves the reservation before replay and validates its rowversion for each new release intent. Inactive catalog records remain eligible for release of existing holdings. An audit record captures the released amount and reason.

S4.7 shortage queries verify current `requisitions.consolidate All` before reading demand, counts or filters. Other grants and narrower consolidation scopes provide no access. The authorized population is filtered before coverage validation and paging. Query failures omit individual identifiers and quantities.

S4.8 filter options and per-line reservation history use the same current consolidation grant. History grants access to held quantities and the history warehouse reference for that demand line. Central stock availability continues to use the independently scoped `inventory.view` permission.

Quotation reads require `quotations.manage All`. Price-bearing detail additionally requires `prices.view All`. Draft mutations, lifecycle actions and idempotent replay recheck both permissions. List counts and filters use no price data. Quotation audit omits unit-price values and draft notes. Lifecycle audit records the action reason and status changes, with no price snapshot.

Supplier price queries check `prices.view All` before history, effective values or counts. Creation and replay check `prices.manage All`. A new price with a quotation source also checks `prices.view All` and `quotations.manage All` before testing the source or matching its amount. Successful responses and replay filter the fields by current grants. Audit records price identities, periods, source and reason without monetary values. BR-09 stages one event per eligible user per changed price, with no monetary values. Future events use Vietnam midnight as their earliest dispatch time.

Purchase drafts require current purchase management and price-view All grants. A caller selecting quotation evidence also needs quotation management All, including on replay. Read scope is applied before counting and paging. Assigned reads require an active explicit warehouse assignment and a previously confirmed order. They omit notes and demand allocations. Price fields require price-view All and quotation provenance additionally requires quotation management All. Audit excludes monetary amounts, notes and source references.

PO confirmation checks the same three grants where applicable, including current grants before replay. The internal confirmation audit retains monetary snapshots and provenance for controlled database access. The administrative audit API omits the after-state payload for this action and returns the action, actor, resource and correlation metadata. Confirmation creates no outbox message.

PO cancellation requires `purchase-orders.manage All` on the initial request and on replay. Current price and quotation grants control the fields returned. Cancellation audit records actor, reason, transition and allocation counters. It omits monetary values and price provenance.

Vendor CSV export checks PO read All, PO management All and price read All in the owning read transaction before loading order, supplier or product data. The attachment uses a server-generated ASCII filename and no-store. Text is CSV escaped, and spreadsheet formula triggers and leading control or format characters are neutralized. The file excludes requisitions, departments, allocations, price-source IDs and audit data.

## Data and operational protection
Use parameterized EF/SQL; DTO allowlists prevent overposting. Angular escaping, avoid bypassSecurityTrustHtml; CSP restrict scripts, frame-ancestors none, nosniff and strict referrer policy. Rate limit sensitive endpoints; max request sizes. Attachments allow PDF/JPEG/PNG, max 10 MiB each, verify signatures, quarantine/scan before access, random storage keys outside web root, authorized streaming with safe Content-Disposition. CSV export neutralizes formula prefixes (=,+,-,@, tabs). Secrets in user-secrets/local ignored env or production secret store; SQL least privilege, separate migration identity, encrypted connections and backups. Audit security events, approvals, price changes, stock posting/reversal, payment and settings; actor, action, object ID, UTC, correlation ID, safe before/after and reason. Append-only application audit; read restricted; proposed retention 365 days, confirm policy before production. Do not expose stack traces or secrets in logs.

The API sends a restrictive Content Security Policy with frame embedding disabled, `X-Content-Type-Options: nosniff` and `Referrer-Policy: no-referrer`. The Angular shell served by the publish package permits same-origin scripts and inline styles required by Angular Material. It sets `no-referrer` for links that may contain account confirmation or recovery parameters.

Account audit records include successful and failed logins, logout, password changes and resets, and email confirmation. Failed sign-ins are recorded without the attempted name. Administrative changes and their audit records are committed together. Identity operators delegated through a custom role can manage only permission and scope pairs they already hold. The reserved SystemAdmin role can delegate approved pairs and grants no implicit business access.

Outbox producers are authorized server-side use cases. Use minimal typed event data and the recipient's internal user ID. Exclude credentials, authentication tokens and cookies, confidential data outside the event purpose and raw entity snapshots. Keep payloads out of application logs and public responses. Before future delivery, revalidate the snapshotted recipient's eligibility and use the resource's server-side authorization on every link.

## Security verification
Integration tests: anonymous 401, missing permission 403, cross-scope 404, body-ID tampering, self-approval denied, stale session revoked, missing/invalid CSRF rejected, password enumeration prevented, upload bypass rejected, export scope/CSV injection, rate limit and audit. Verify proxy TLS, cookies, headers and MFA in staging. No production release with known critical/high exploitable findings.
