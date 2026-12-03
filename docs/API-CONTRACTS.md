# API contracts
Mandatory baseline v1.0. OpenAPI generated from implementation is the executable contract; changes to these intended semantics require review.

## General
Same-origin HTTPS, `/api/v1`, plural kebab-case resource names, GUID path IDs. GET reads only, POST creates or executes named domain actions, PUT replaces editable draft fields, PATCH limited to explicitly modeled actions (prefer POST action), DELETE only unreferenced drafts if specified. No generic status update endpoint. JSON camelCase, English string enums exactly as PRD, ISO 8601 UTC timestamps, yyyy-MM-dd business dates, GUID strings; quantity/price/money encoded as decimal strings (no JS floating-point financial math). Null explicit for optional properties; omit sensitive fields entirely. Server owns IDs, timestamps, actor, totals, status and department from validated scope; never bind entities directly.

List query: `page=1&pageSize=25&sort=-createdAt&search=paper`; max 100, stable secondary Id sort, allowlisted filters/sorts, no raw expressions. Response `{ "items": [], "page": 1, "pageSize": 25, "totalCount": 0 }`. Filters vary by resource: status, cycleId, departmentId, warehouseId, productId, supplierId, from, to. Date ranges [from,to) converted from business timezone. 200 read/action with result; 201 create + Location; 204 no body; 400 malformed/validation/CSRF; 401 no session; 403 missing permission; 404 missing or inaccessible resource; 409 business/state or idempotency conflict; 412 stale If-Match; 428 required If-Match missing; 429 throttled; 500 generic unexpected error. Problem Details (RFC 9457) fields type, title, status, detail, instance, code, traceId, errors (field → string[] where relevant). Stable error codes: VALIDATION_FAILED, INVALID_STATE, DEADLINE_EXCEEDED, INSUFFICIENT_STOCK, ALLOCATION_EXCEEDED, QUOTATION_REQUIRED, CONCURRENCY_CONFLICT, IDEMPOTENCY_CONFLICT, PAYMENT_EXCEEDED, CSRF_INVALID. No internal exception messages.

Mutating existing versioned documents requires `If-Match: "<base64 rowVersion>"`; return ETag for single-resource reads/mutations and version in list rows. New/side-effecting POST (including actions, payments, posting, reversal, consolidation) requires `Idempotency-Key` UUID except auth, notification read and profile endpoints. Scope key to user+operation+key; hash canonical request incl resource ID and version; same hash replay prior successful result after current authorization, different hash 409; transaction persists result with effects. Failure rolls back reservation of key; do not cache 5xx. Durable document/movement uniqueness independent of cache. All unsafe methods require X-XSRF-TOKEN (SECURITY.md).

## Endpoint inventory
Paths relative to /api/v1. `GET list/detail` means collection and /{id}. `POST /{id}/action` uses action named below; all mutations require relevant permission and resource scope. CRUD means GET, POST create, PUT edit, POST /{id}/deactivate where supported, not hard delete. Each mutation returns updated DTO (or newly created DTO). DTO fields follow DATA-SCHEMA but omit internal persistence fields.

| Resource/path | Methods/actions and permission |
|---|---|
| /auth/csrf, /auth/login, /auth/logout, /auth/me, /auth/forgot-password, /auth/reset-password, /auth/change-password | GET csrf/me, POST others; anonymous csrf/login/forgot/reset; authenticated others; me returns userId, displayName, departmentId, role names, permission-scope pairs |
| /auth/confirm-email | Anonymous POST with antiforgery protection. Confirms email ownership for an admin-provisioned account using a one-time Identity token. |
| /users, /roles | GET list/detail, POST create, PUT edit, POST deactivate for users; identity.manage; POST /users/{id}/roles replaces assigned roles, POST /users/{id}/warehouses replaces assignments; PUT /roles/{id}/permissions replaces allowed grants |
| /users/{id}/warehouse-options | GET paginated active warehouse metadata for assignment. Requires identity.manage All and authority over the target user. |
| /permissions, /audit-logs | GET; identity.manage / audit.view respectively |
| /departments, /employees | CRUD; organization.manage; GET limited department options for authenticated business users (only scoped) |
| /departments/{id}/managers | GET current assignments and PUT replacement list. Both require `organization.manage` and department resource access. PUT requires `If-Match`. |
| /categories, /units, /products | GET catalog.view; mutations catalog.manage |
| /suppliers, /supplier-prices | GET suppliers.view / prices.view; mutations suppliers.manage / prices.manage; price POST creates effective record and closes previous range, no historic edits |
| /warehouses | GET list/detail with scoped organization.manage or inventory.view. POST create, PUT update and POST /{id}/deactivate with scoped organization.manage. |
| /order-cycles | GET list/detail uses `cycles.view All`. POST create, PUT draft and POST open/close/reopen/extend-deadline use `cycles.manage All`. |
| /requisitions | GET requisitions.view; POST create, PUT edit, POST submit/cancel corresponding requisitions.*; POST approve/reject/return requisitions.approve; POST /{id}/edit-returned requisitions.edit |
| /consolidations/shortages | GET requisitions.consolidate; returns requested/fulfilled/reserved/openPurchase/shortage per line |
| /consolidations/reservations | POST requisitions.consolidate; body requisitionItemId, warehouseId, quantity; POST /{id}/release with reason |
| /quotations | GET/POST/PUT draft, POST submit/accept/reject/cancel quotations.manage |
| /purchase-orders | GET purchase-orders.view; POST create (supplierId, warehouseId, currency, items with allocations), PUT draft, POST confirm/cancel/close purchase-orders.manage; GET /{id}/vendor-list export |
| /goods-receipts | GET inventory.view; POST create, PUT draft, POST post/cancel inventory.receive; POST reverse inventory.reverse |
| /stock-transfers | GET inventory.view; POST create, PUT draft, POST post/cancel inventory.transfer; POST reverse inventory.reverse |
| /stock-issues | GET inventory.view; POST create, PUT draft, POST post/cancel inventory.issue; POST reverse inventory.reverse |
| /stocktakes | GET inventory.view; POST create, PUT draft, POST submit inventory.stocktake; POST approve/reject/post inventory.stocktake.approve |
| /stock-balances, /stock-movements, /stock-balances/options | GET inventory.view |
| /supplier-invoices | GET finance.view; POST, PUT draft, POST approve/cancel finance.manage |
| /supplier-invoices/{id}/payments | GET finance.view; POST finance.manage (amount, paidDate, externalReference); no delete |
| /notifications | GET notifications.view; POST /{id}/read notifications.read |
| /reports/inventory, /reports/consumption, /reports/purchasing, /reports/payments | GET reports.view with type-specific data permission; GET /export reports.export and same filters/scope |
| /attachments | POST multipart resourceType, resourceId, file; permission to edit parent; GET /{id} authorized parent read, scan passed only |

## Purchase order drafts (S5.6)

- GET `/purchase-orders` and `/purchase-orders/{id}` require the current `purchase-orders.view All` or `Assigned` grant. Assigned scope reads orders that have been confirmed at an active assigned warehouse. List filters accept `supplierId`, `warehouseId`, `productId`, `status`, `search` by order or supplier, and `from`/exclusive `to` on ExpectedDate. Sort is CreatedAt descending and ID ascending. Assigned scope omits notes and allocations. `prices.view All` controls monetary fields and PriceId. QuotationItemId additionally requires `quotations.manage All`.
- POST and PUT use a complete draft body with `supplierId`, `warehouseId`, optional `currency` (VND), `expectedDate`, `notes`, and 1–200 `items`. Each item has `productId`, positive `quantity` as a decimal string, optional `quotationItemId` and `priceId`, and `allocations` with `requisitionItemId` and decimal-string `quantity`. The draft allows at most 1,000 allocations. Quantities have up to three fractional digits. The server chooses unit prices and requires full allocation to eligible demand.
- Writes require `purchase-orders.manage All`, `prices.view All` and CSRF. An explicit quotation source requires `quotations.manage All`. POST uses Idempotency-Key and returns 201 with Location and ETag. PUT uses If-Match and returns 200 with the current ETag. The header keeps supplier, warehouse and currency. Existing IDs follow ProductId and RequisitionItemId. Draft allocations contribute zero to coverage. Draft validation checks the remaining demand after active reservations and confirmed allocations.
- A first purchase requires an Accepted quotation item valid on the recording day in Vietnam. Later purchases can use the effective price for that day. An optional PriceId asserts that previewed source. A new price on an existing draft requires an explicit selection. Errors include `QUOTATION_REQUIRED`, `PO_SOURCE_INELIGIBLE`, `PO_PRICE_PREVIEW_CHANGED`, `PO_DEMAND_INELIGIBLE`, `ALLOCATION_TOTAL_MISMATCH`, and `ALLOCATION_EXCEEDED`. Quantities and money are returned as decimal strings.

## Purchase order confirmation (S5.7)

- `POST /purchase-orders/{id}/confirm` takes an empty request body and requires CSRF, strong If-Match, UUID Idempotency-Key, `purchase-orders.manage All` and `prices.view All`. A draft with a direct quotation item also requires `quotations.manage All`. Success returns 200 with the confirmed detail and new ETag. The server sets UTC OrderedAt and preserves the draft number, item and allocation identities, and validated prices and sources.
- Confirmation rechecks catalog and central warehouse eligibility, Approved demand and its saved unit, full line allocation and remaining demand. First purchase is scoped to supplier and product and requires explicit Accepted quotation evidence valid through the Vietnamese business date. Later orders may use that quotation path or the effective price, as selected in the draft. If the effective price or source changed, 409 `PO_PRICE_PREVIEW_CHANGED` requires an explicit draft update and a new confirmation intent. Other 409 codes include `INVALID_STATE`, `QUOTATION_REQUIRED`, `PO_SOURCE_INELIGIBLE`, `PO_MASTER_DATA_INELIGIBLE`, `PO_DEMAND_INELIGIBLE`, `ALLOCATION_TOTAL_MISMATCH`, `ALLOCATION_EXCEEDED`, `PO_AMOUNT_OVERFLOW`, `DEMAND_COVERAGE_INCONSISTENT` and `DEMAND_COVERAGE_SCHEMA_UNSUPPORTED`.
- Missing If-Match returns 428. A stale version on a new intent returns 412. Authorized replay with the same order and original version returns the committed detail even after confirmation advances the ETag. Conflicting key reuse returns 409 `IDEMPOTENCY_CONFLICT`. Confirmation activates purchase coverage in the same transaction as status, audit and replay. It produces no stock movement or reservation.

## Purchase order cancellation (S5.8)

- `POST /purchase-orders/{id}/cancel` requires `purchase-orders.manage All`, CSRF, a UUID Idempotency-Key and one strong If-Match. The only body field is `reason`, required and limited to 1,000 characters after trimming. Success returns 200, the Cancelled detail and its new ETag.
- Draft and Confirmed without receipt history can be cancelled. Draft allocations remain recorded with zero counters. Confirmed cancellation releases outstanding allocations and retains OrderedAt, quantities, historical prices and source references. An unverified downstream schema or receipt evidence returns 409 `PO_DOWNSTREAM_BLOCKED`. Other conflicts include `INVALID_STATE`, `DEMAND_COVERAGE_INCONSISTENT` and `IDEMPOTENCY_CONFLICT`.
- Missing If-Match returns 428. A stale version on a new intent returns 412. Replay of the same order, original version and normalized reason returns the recorded successful result after checking current permission. Mutations and replays omit monetary fields and PriceId without `prices.view All`. QuotationItemId also requires `quotations.manage All`.

## Vendor purchase order export (S5.10)

- GET `/purchase-orders/{id}/vendor-list` requires the approved combination `purchase-orders.view All`, `purchase-orders.manage All` and `prices.view All`. Missing a grant including an Assigned read scope returns 403. An unknown order returns 404. Confirmed, PartiallyReceived, Received and Closed with OrderedAt are eligible. Draft and Cancelled return 409 `PO_EXPORT_INELIGIBLE`.
- The no-store response is a `text/csv; charset=utf-8` attachment. The CSV has a UTF-8 BOM, comma delimiter, CRLF line endings and one row per product. Columns are `PONumber,SupplierCode,SupplierName,OrderDate,ExpectedDate,ProductCode,ProductName,Unit,Quantity,UnitPrice,Currency,LineAmount,OrderTotal`. The total repeats on each row. OrderDate is the Vietnam business date. ExpectedDate stays a calendar date. Quantity has three fractional digits and prices and amounts have four. Each VND line rounds to a whole dong before summing.
- Descriptions and codes come from current supplier and catalog records. The unit comes from the single historical unit ID found in the PO line's demand allocations. Missing or ambiguous unit evidence returns 409 `PO_EXPORT_DATA_INCONSISTENT`. The renderer uses stored PO quantities and price snapshots. The file contains no internal demand, departmental or price-source identifiers.
- The whole file is generated with limits of 10,000 data rows and 5 MiB, including BOM and headers. Exceeding either returns 409 `PO_EXPORT_LIMIT_EXCEEDED` without a partial attachment. The consistent read serializes with cancellation. A cancellation committed first makes the export ineligible. A completed read may return its confirmed-state file after cancellation commits.

## Quotation drafts (S5.1)

- GET `/quotations` and `/quotations/{id}` require `quotations.manage All`. Detail omits `unitPrice` without `prices.view All`. List summaries and filters contain no price data. List supports `supplierId`, `productId`, `status`, `search` (number and supplier code/name), and `from`/`to` date bounds on ValidUntil, with an exclusive upper bound. Results sort newest CreatedAt first, then Id ascending.
- POST and PUT require both All grants and CSRF. The request fields are `supplierId`, `validUntil`, optional `currency` and `notes`, and a required `items` array of `productId`, `quantity` and `unitPrice`. VND is the default and sole currency in S5.1. Positive quantity and price use decimal strings with up to 3 and 4 fractional digits. Past dates and empty arrays are valid for Draft. Duplicate products and unknown fields fail validation.
- POST requires an Idempotency-Key and returns 201, Location and ETag. Replay rechecks both grants. PUT requires If-Match and returns 200 and a current ETag. Draft edits preserve the number and retain a line ID and snapshotted base unit for the same product. Unavailable lines or lines whose unit changed may be retained unchanged or removed from Draft.

## Quotation lifecycle (S5.2)

- POST `/quotations/{id}/submit`, `/accept`, `/reject` and `/cancel` require `quotations.manage All`, `prices.view All`, CSRF, If-Match and Idempotency-Key. Each successful action returns the quotation and its ETag. Submit/Accept allow an empty body or optional `reason`. Reject/Cancel require a nonblank `reason`. The server trims reasons and accepts up to 1,000 characters.
- Submit moves Draft to Submitted. Accept and Reject move Submitted to Accepted and Rejected. Cancel moves Draft to Cancelled. Submit and Accept require at least one valid line, active supplier, products and units, and matching current base units. ValidUntil includes the entire day in Vietnam. Reject and Cancel remain available for their source states after expiry or catalog deactivation. Accepted, Rejected and Cancelled are terminal. Acceptance records status and audit independently of effective supplier prices.
- All four actions share an idempotency key scope per actor. Replay rechecks both grants before returning the stored successful response, even if the quotation has since changed. A different quotation, action, version or normalized reason conflicts. A fresh request with a missing If-Match returns 428 and one with a stale version returns 412. Business conflicts use `INVALID_STATE`, `QUOTATION_INCOMPLETE`, `QUOTATION_EXPIRED` or `QUOTATION_MASTER_DATA_INELIGIBLE` as applicable.

## Supplier price history (S5.3)

- GET `/supplier-prices` requires `prices.view All`. Filter by `supplierId`, `productId`, `currency` or Vietnam business date `asOf`. Omitting `asOf` returns history. An effective row satisfies `effectiveFrom <= asOf` and has no end or `asOf < effectiveTo`. Results sort by EffectiveFrom descending, then ID ascending. Standard paging applies. Overlap within the selected keys returns 409 `PRICE_PERIOD_INCONSISTENT` before paging.
- POST `/supplier-prices` requires `prices.manage All`, CSRF and a UUID Idempotency-Key. The body has `supplierId`, `productId`, `unitPrice` as a positive decimal string with up to four fractional digits, `effectiveFrom` and a nonblank trimmed `reason` of up to 1,000 characters. `currency` defaults to VND, the only supported currency. Optional `quotationItemId` additionally requires `prices.view All` and `quotations.manage All`. The source must be an Accepted quotation valid on the recording day in Vietnam, matching supplier, product, currency, unit price and current base unit.
- Successful creation returns 201 with ETag and Location pointing to the filtered collection for the created key and date. POST has no If-Match requirement. Responses and successful replays omit `unitPrice` without `prices.view All` and omit `quotationItemId` without both price and quotation read access. Replay rechecks `prices.manage All`. History has no generic update or delete operation.
- New starts must be today or later in Vietnam and strictly later than the last start, including a scheduled start. The transaction closes only the previous overlapping period. Existing gaps remain. Business conflicts include `PRICE_PERIOD_CONFLICT`, `PRICE_BACKDATED`, `PRICE_MASTER_DATA_INELIGIBLE` and `PRICE_QUOTATION_INELIGIBLE`.

## Order cycle contract

- List supports `search` by code, `status` of Draft, Open or Closed, and `sort` of `code`, `-code`, `deadlineAt` or `-deadlineAt`. Paging defaults to 25 and caps at 100, with default sort `-code` and ID as a tie-breaker. Detail and mutations return a strong ETag. The cycle representation includes `id`, `code`, `deadlineAt`, `status`, `reopenedReason`, `createdAt`, `updatedAt` and `version`. Create returns 201 with Location.
- POST create and PUT `/{id}` accept `{code, deadlineAt}`. Codes are valid calendar months in `YYYY-MM` and may change while Draft. Draft deadlines can be in the past. Deadline inputs use explicit UTC ISO 8601 with seconds and up to seven fractional digits.
- POST `/{id}/open` opens a Draft with a future deadline. POST `/{id}/close` closes Open, including before the deadline, and accepts an optional trimmed reason up to 1,000 characters. Different monthly cycles can be Open concurrently. An elapsed deadline leaves the cycle Open and makes it ineligible for submission.
- POST `/{id}/reopen` accepts `{deadlineAt, reason}` for a Closed cycle with a future deadline. POST `/{id}/extend-deadline` uses the same payload for an Open cycle, including one past its deadline. An extension must be strictly later than both the current deadline and the current server time. Both require a nonblank trimmed reason up to 1,000 characters. Reopen updates `reopenedReason`, and extension records its reason in audit.
- All writes require CSRF. The PUT and action POSTs require If-Match. Every POST requires Idempotency-Key. A successful same-key replay returns the cached result after rechecking current authorization. Errors include `DUPLICATE_VALUE`, `INVALID_STATE`, `DEADLINE_EXCEEDED`, `DEADLINE_NOT_EXTENDED`, `CONCURRENCY_CONFLICT` and `IDEMPOTENCY_CONFLICT`.

## Sprint 1 contract details

- `GET /auth/csrf` returns 204 with a Secure, HttpOnly antiforgery cookie and a Secure, readable `XSRF-TOKEN` cookie. Responses are non-cacheable. An unsafe controller request without a valid `X-XSRF-TOKEN` header and matching antiforgery cookie receives 400 Problem Details with `code: CSRF_INVALID`.
- `POST /auth/confirm-email` accepts `userId` and `token`. It returns 204 on confirmation and a generic 400 for an invalid, expired or reused token or an unknown account. Confirmation tokens are issued to the email address on the admin-provisioned account. Password reset requires a confirmed email address.
- `POST /auth/forgot-password` accepts `email`. It returns the same 204 for all syntactically valid addresses while delivery is enabled, or 503 when delivery is disabled. An active unconfirmed account receives a confirmation link. An active confirmed account receives a reset link. `POST /auth/reset-password` accepts `userId`, `token` and `newPassword`. It returns 204 on success or a generic 400 on failure. Both email links carry URL-safe tokens in the fragment.
- `GET /departments/{id}/managers` returns `departmentId`, `managerUserIds` and the department `version`, with its ETag. PUT accepts the full `managerUserIds` list. Validate each ID against current department membership and account eligibility. An empty list removes all assignments. Update the department version and audit the replacement in one transaction. Return the updated list and ETag. Return 404 for a missing or inaccessible department.
- The administration lists for users, roles, permissions, departments and employees accept `page`, `pageSize`, `search` and `sort=name|-name`. Each row contains `id`, `name`, and nullable `code`, `details` and `isActive`. Identity directories require the `All` scope of `identity.manage`. Organization directories restrict department-scoped grants to the caller's active department.
- Administration detail and mutation responses include `id`, `name`, `version` and the applicable fields (`code`, `email`, `isActive`, `departmentId`, `employeeId`, `roleIds`, `grants`) plus an ETag. POST operations require an `Idempotency-Key` and versioned mutations require `If-Match`. User creation accepts `initialPassword` as write-only. Role and grant replacements accept `roleIds` and `grants` respectively. A grant has `permission` and `scope`.
- `GET /departments?options=true` returns only the authenticated user's active department for business forms. `GET /departments/{id}/managers` includes a paginated `candidates` directory of eligible users within that department. Its search filters candidates while the assignment list remains complete.
- `GET /audit-logs` requires the `All` scope of `audit.view`. Results are paginated, newest first, and searchable by action, resource type and correlation ID. The response contains safe before/after data and has no write endpoints.

## Product category contract

- `GET /categories` and `GET /categories/{id}` require `catalog.view` with scope `All`. The list supports `page`, `pageSize`, `search` by code or name, and `sort=code|-code|name|-name` with `code` as the default. `isActive=true|false` filters by status. Omitting it includes both statuses.
- `POST /categories`, `PUT /categories/{id}` and `POST /categories/{id}/deactivate` require `catalog.manage` with scope `All`. Create and update accept `code` and `name`. Codes are trimmed and uppercased. Names are trimmed. Category codes remain unique across all statuses.
- Responses include `id`, `code`, `name`, `isActive`, `createdAt`, `updatedAt` and `version`. Apply the standard ETag, If-Match and POST Idempotency-Key rules. Duplicate codes return 409 with `DUPLICATE_VALUE`.
- New categories are active. Deactivation preserves the record. A repeat with a fresh key and the current version returns the inactive record with its existing version and audit history. A replay with the original key and precondition returns the original successful response.

## Units of measure contract

- `GET /units` and `GET /units/{id}` require `catalog.view` with scope `All`. The list uses the category pagination, code or name search, sorting and `isActive` contract. Use `isActive=true` for active-unit selection.
- `POST /units`, `PUT /units/{id}` and `POST /units/{id}/deactivate` require `catalog.manage` with scope `All`. Create and update accept `code` and `name`. Responses, ETag, If-Match, Idempotency-Key and duplicate-code handling follow the category contract.
- Units start active. Deactivation keeps the record. Repeating deactivation with a fresh key and the current version keeps its version and audit history. Unit codes remain unique across all statuses.

## Product contract

- `GET /products` and `GET /products/{id}` require `catalog.view` with scope `All`. The list supports the category pagination, code or name search, sorting and `isActive` contract, plus GUID filters `categoryId` and `unitOfMeasureId`.
- `POST /products`, `PUT /products/{id}` and `POST /products/{id}/deactivate` require `catalog.manage` with scope `All`. Create and update accept `code`, `name`, `categoryId`, `unitOfMeasureId`, nullable `description` up to 1,000 characters and `minimumStockLevel`. Apply the standard ETag, If-Match, POST Idempotency-Key and duplicate-code rules.
- `minimumStockLevel` is a nonnegative JSON decimal string with up to 15 integral digits and 3 fractional digits, using a period for the decimal separator. Responses use three fractional digits. The value is a configured threshold.
- Responses include the editable fields, `id`, `categoryName`, `unitOfMeasureName`, `categoryIsActive`, `unitOfMeasureIsActive`, `isActive`, `createdAt`, `updatedAt` and `version`. An existing inactive reference may be retained when editing. Creating or changing a reference requires an active category or unit. Deactivation preserves the product and its references. A repeat with a fresh key and the current version keeps the version and audit history.

## Supplier contract

- `GET /suppliers` and `GET /suppliers/{id}` require `suppliers.view` with scope `All`. The list uses the category pagination, code or name search, sorting and `isActive` contract. Use `isActive=true` for active-supplier selection.
- `POST /suppliers`, `PUT /suppliers/{id}` and `POST /suppliers/{id}/deactivate` require `suppliers.manage` with scope `All`. Create and update accept required `code` and `name`, plus optional `email` (256 characters), `phone` (32 characters) and `address` (1,000 characters). Omitted, null and blank contacts are stored as null. Phone is a string and preserves leading zeros and international prefixes.
- Responses add `id`, `isActive`, `createdAt`, `updatedAt` and `version` to the editable fields. Apply the standard ETag, If-Match, POST Idempotency-Key and duplicate-code rules.
- Suppliers start active. Deactivation preserves the record and inactive suppliers remain readable to authorized users. A repeat with a fresh key and the current version keeps the version and audit history. Supplier codes remain unique across all statuses.
- Purchasing and finance still need to define how existing quotations, purchase orders and invoices behave after supplier deactivation.

## User warehouse assignment contract

- `GET /users/{id}` returns the complete `warehouseAssignments` array to callers allowed to manage the target user's assignments. Existing inactive warehouses are included. Each entry contains `warehouseId`, `warehouseCode`, `warehouseName`, `departmentId`, `departmentName` and `isActive`.
- `POST /users/{id}/warehouses` replaces the complete set using `{ "warehouseIds": [...] }`. An explicit empty array clears all assignments. Missing, null, invalid and duplicate IDs are rejected. The request requires CSRF, the target user's current `If-Match`, and an `Idempotency-Key`. Canonical hashing sorts the requested IDs and includes the target and user version. A replay returns the original response after rechecking current authorization. A current identical set leaves the version, audit and sessions intact.
- The POST returns the updated User DTO with `warehouseAssignments`, `version` and ETag. Missing or inaccessible targets return 404. `INVALID_WAREHOUSE_ASSIGNMENTS` and `INVALID_ASSIGNMENT_WAREHOUSE` return 400. `INACTIVE_ASSIGNMENT_USER` returns 409 when a request adds an assignment to an inactive user.
- `GET /users/{id}/warehouse-options` uses the same target-user access check. It accepts bounded `page`, `pageSize`, `sort=name|-name` and `search` by warehouse code or name. It returns the assignment metadata fields for active warehouses only, and an empty page for an inactive target.

## Warehouse metadata contract

- `GET /warehouses` and `GET /warehouses/{id}` accept `organization.manage` or `inventory.view` with the scope granted for that permission. `All` covers every warehouse. `Department` covers warehouses of the caller's active department. `Assigned` covers active warehouses explicitly assigned to the caller, with an empty page if there are no matching assignments. Scope applies to items and `totalCount`. Out-of-scope details return 404 and a missing eligible permission returns 403.
- The list supports `page` (default 1), `pageSize` (default 25, maximum 100), `search` by code or name, `sort=code|-code|name|-name`, `isActive=true|false`, `departmentId` (GUID) and `warehouseKind=central|departmental`. Omitted status and classification filters include all values within scope.
- `POST /warehouses` accepts `code` (50 characters), `name` (200 characters) and nullable `departmentId`. Null selects a central warehouse. A departmental warehouse requires an active department. `PUT /warehouses/{id}` accepts only `code` and `name`. `POST /warehouses/{id}/deactivate` preserves the warehouse. Writes require `organization.manage` with `All` or the matching active `Department` scope. Only `All` can create or change a central warehouse.
- Responses return `id`, `code`, `name`, `departmentId`, `departmentName`, `isActive`, `createdAt`, `updatedAt` and `version`. A successful create returns 201 with `Location`. Single-resource reads and mutations return an ETag. Updates and deactivation require `If-Match`. Both POST operations require `Idempotency-Key` and check current scope before replay. A fresh deactivation with the current inactive version returns the existing version and leaves audit history intact.
- Duplicate codes return 409 `DUPLICATE_VALUE`. Active warehouse conflicts return 409 `CENTRAL_WAREHOUSE_ALREADY_ACTIVE` or `DEPARTMENT_WAREHOUSE_ALREADY_ACTIVE`. An invalid or inactive department on create returns 400 `INVALID_WAREHOUSE_DEPARTMENT` within the caller's authorized scope.

## Requisition drafts (S3.4)

- `GET /requisitions` accepts `search` by number, `cycleId`, `departmentId`, `status`, `mine`, pagination and `sort` by `createdAt` or `number` with an optional descending minus prefix. The default is `-createdAt`. `mine=true` narrows the authorized result. `GET /requisitions/{id}` returns a strong ETag. Reads honor `requisitions.view` with Own, Department or All scope. Outside-scope detail returns 404. Assigned-only returns an empty list and 404 for detail.
- `POST /requisitions` returns 201, Location and ETag and requires an Idempotency-Key UUID. `PUT /requisitions/{id}` replaces notes and the full line collection, returns 200 and a new ETag, and requires If-Match (428 missing, 412 stale). Both require CSRF, the corresponding Own mutation permission, an active employee and department, `cycles.view All`, and an Open cycle strictly before its deadline. An owner who transfers departments can still read through Own. Editing requires the original department. Cycle, department, requester and number are fixed.
- At least one line is required. Each positive quantity is a decimal string with up to three fractional digits. Duplicate products merge exactly and distinct trimmed reasons are sorted and joined by newline within 1,000 characters. An edit retains line IDs for retained products. Each line captures its unit ID on addition. A line whose product or unit becomes inactive or whose base unit changes can be retained unchanged or removed. An add after removal uses the current active base unit.
- List and detail include cycle code and department code and name. Detail adds notes and lines with product code and name, unit ID, code and name, and `canChangeLine`. A conflicting active requisition returns 409 `ACTIVE_REQUISITION_EXISTS`. Other conflicts include `INVALID_STATE`, `DEADLINE_EXCEEDED`, `CONCURRENCY_CONFLICT` and `IDEMPOTENCY_CONFLICT`. Draft mutations append audit records.

## Requisition submission (S3.5)

- `POST /requisitions/{id}/submit` accepts an optional body with `reason`. Blank or omitted reason becomes null. The trimmed reason is limited to 1,000 characters. Other body fields are rejected. The requester needs `requisitions.submit` with Own scope and current active membership of the requisition department.
- Requires CSRF, UUID Idempotency-Key and a strong If-Match for the saved draft. Returns 200, the updated detail DTO and a new ETag. The response includes the selected `assignedApproverId` and UTC `submittedAt`. Missing If-Match returns 428 and a stale version returns 412 for a new submission.
- Conflict codes include `INVALID_STATE`, `DEADLINE_EXCEEDED`, `NO_ELIGIBLE_APPROVER`, `AMBIGUOUS_APPROVER`, `REQUISITION_ITEMS_NOT_SUBMITTABLE` and `IDEMPOTENCY_CONFLICT`. The same canonical request and key replay the committed response after checking current requester authorization. A replay keeps the original version, timestamp and approver.

## Approval decisions (S3.6)

- `POST /requisitions/{id}/approve`, `/reject` and `/return` require CSRF, UUID Idempotency-Key, strong If-Match and the currently eligible assigned manager. Approve accepts an optional reason. Reject and return require a nonblank reason, up to 1,000 characters after trimming. The action accepts only the reason. Returns 200 with updated detail and a new ETag, 428 for missing If-Match, 412 for stale versions, or 409 for an invalid current state or mismatched idempotency intent. An authorized replay returns the original committed result.
- `GET /requisitions?assignedToMe=true` intersects the existing read scope with current manager eligibility, Assigned and Department approval scopes, assigned identity, PendingApproval and the self-approval exclusion. Existing filters, stable sort and page controls apply to the authorized set.
- Detail includes `approvalHistory` entries with `actorId`, `fromStatus`, `toStatus`, `reason` and `occurredAt`. Entries are ordered by occurrence time and internal row ID. Access follows the requisition's read scope.

## Returned requests and resubmission (S3.7)

- `POST /requisitions/{id}/edit-returned` requires `requisitions.edit Own`, current active membership of the requester's department, CSRF, UUID Idempotency-Key and strong If-Match. An omitted body or an optional `reason` is accepted. Trimmed reasons are limited to 1,000 characters. Other fields are rejected.
- A successful edit-returned returns 200 and a new ETag. Returned becomes Draft, the current approver and submission time become null, and identity, number, lines and prior history are preserved. The current cycle must be Open and strictly before its deadline. A closed cycle or unsupported state returns 409 `INVALID_STATE`, and an expired open cycle returns 409 `DEADLINE_EXCEEDED`. Existing read scope still allows detail and history.
- Save corrections with the existing PUT and resubmit with POST `/submit`, a fresh intent key and the version of the saved draft. Submit selects a currently eligible approver and freezes the corrected lines. A successful replay returns its committed representation after checking current authorization. Reload detail to see the current state.

## Requisition cancellation (S3.8)

- `POST /requisitions/{id}/cancel` accepts only a required nonblank `reason` up to 1,000 characters after trimming. Requires `requisitions.cancel Own`, the creator’s current active membership of the requisition department, CSRF, UUID Idempotency-Key and strong If-Match.
- Draft, Returned and Approved may be cancelled after the cycle deadline or closure if the downstream check passes. Returns 200 with the updated detail and ETag. Other lifecycle states return 409 `INVALID_STATE`. Unknown or unsupported downstream state returns 409 `REQUISITION_DOWNSTREAM_BLOCKED`.
- History exposes the cancellation reason under the existing read scope. Successful replay checks current authorization and returns the saved result without persisting another cancellation.

## Demand shortages (S4.7)

`GET /api/v1/consolidations/shortages` requires `requisitions.consolidate All`. Filter by `cycleId`, `departmentId`, `productId` and `requisitionId`. Valid IDs with no eligible match return an empty page. `shortageStatus=shortage|covered|all` defaults to `shortage` (positive shortage). `covered` returns zero shortage. Sort by `requisitionNumber` (default) or `-requisitionNumber`, then ascending requisition-item ID. Standard paging defaults to 25 rows and allows up to 100.

Each row returns `requisitionItemId`, `requisitionId`, `requisitionNumber`, `cycleId`, `cycleCode`, and `department`, `product` and `unitOfMeasure` references shaped as `{id, code, name}`. Quantities `requested`, `fulfilled`, `reserved`, `openPurchase` and `shortage` are three-decimal strings. `reserved` sums active holdings from all warehouses for this line. From migration 25, `openPurchase` sums quantity less received and cancelled quantity for Confirmed and PartiallyReceived orders with OrderedAt set. Draft and Cancelled orders contribute zero. `fulfilled` remains zero until the fulfillment source is implemented. Unreserved stock does not enter the calculation.

The line's saved unit and approved demand remain visible after the cycle closes or the catalog changes. `reservationEligibilityIssues` identifies line-level blockers with `DEPARTMENT_INACTIVE`, `PRODUCT_INACTIVE`, `UNIT_INACTIVE` and `BASE_UNIT_CHANGED`. Recheck current stock and warehouse eligibility when reserving. Invalid coverage in the authorized resource-filtered population returns 409 `DEMAND_COVERAGE_INCONSISTENT` before applying the shortage-status filter or paging. Unverified coverage sources return 409 `DEMAND_COVERAGE_SCHEMA_UNSUPPORTED`.

## Consolidation workspace reads (S4.8)

`GET /api/v1/consolidations/shortages/options?kind=cycle|department|product` requires `requisitions.consolidate All`. It accepts optional `search` (up to 100 characters), `page` and `pageSize`. It returns distinct references `{id, code, name}` present in Approved demand, ordered by code then ID. Cycle references use the cycle code for both display fields.

`GET /api/v1/consolidations/requisition-items/{id}/reservations` uses the same permission and paging. A missing line returns 404. Rows are sorted by creation time descending then ID descending. Each row contains `id`, `requisitionItemId`, `warehouse` as `{id, code, name}`, `quantity`, `consumedQuantity`, `releasedQuantity`, `activeHeld`, UTC `createdAt` and current base64 `version`. Quantities are strings with three fractional digits. Records with zero active holding remain in the result. `version` is the token used in release If-Match.

The reservation dialog uses the existing warehouse list and scoped stock-balance warehouse options to establish the active central warehouse under inventory authorization, then reads the exact warehouse–product balance. Authorized pairs without a persisted balance show zero available stock. Insufficient inventory scope prevents opening the reserve dialog.

## Stock reservation creation (S4.5)

`POST /api/v1/consolidations/reservations` requires `requisitions.consolidate` with `All`, a valid CSRF token and an `Idempotency-Key` UUID. The body is `{requisitionItemId, warehouseId, quantity}`. Quantity is a positive decimal string with at most 15 whole digits and three fractional digits. The warehouse must be an active central warehouse. The line must belong to an Approved requisition in an active department and identify an active product and base unit matching the saved unit. Cycle deadlines do not affect previously approved demand.

Success returns 201, a strong ETag and `{id, requisitionItemId, warehouseId, quantity, activeHeld, version}`. Quantities return as three-decimal strings and version is base64 rowversion. The creation response has no Location and needs no If-Match. The same key and canonical request replay the original result for an authorized caller for seven days. A different request under that key returns 409 `IDEMPOTENCY_CONFLICT`. A new key creates a new reservation if stock and demand still allow it.

Unknown IDs return 404. The reservation checks current demand coverage including open purchases under the requisition lock. Important 409 codes include `INVALID_STATE`, `RESERVATION_INELIGIBLE`, `INSUFFICIENT_STOCK`, `ALLOCATION_EXCEEDED`, `DEMAND_COVERAGE_INCONSISTENT`, `STOCK_RESERVATION_INCONSISTENT` and `RESERVATION_SCHEMA_UNSUPPORTED`.

## Stock reservation release (S4.6)

`POST /api/v1/consolidations/reservations/{id}/release` requires `requisitions.consolidate All`, CSRF, an `Idempotency-Key` UUID and one strong reservation `If-Match`. The body contains only `reason`, required and limited to 1,000 characters after trimming. The server releases all current unconsumed held quantity. The operation allows existing holdings when the warehouse, department, product or unit is inactive or the product's base unit has changed.

Success returns 200, the new strong ETag and `{id, requisitionItemId, warehouseId, quantity, consumedQuantity, releasedQuantity, activeHeld, version}`. Quantities are decimal strings with three fractional digits. Authorized replay of the same ID, version and trimmed reason under the same key returns the saved response for seven days, even after the reservation version advances. A different request under that key returns 409 `IDEMPOTENCY_CONFLICT`.

Missing If-Match returns 428. Malformed headers or body return 400, unknown reservations return 404 and a stale version for a new intent returns 412 `CONCURRENCY_CONFLICT`. Other 409 codes include `RESERVATION_EXHAUSTED`, `STOCK_RESERVATION_INCONSISTENT`, `RESERVATION_SCHEMA_UNSUPPORTED` and `INVALID_STATE`.

## Inventory queries (S4.4)

- `GET /api/v1/stock-balances` lists persisted warehouse-product pairs, including recorded zero balances. It accepts `warehouseId`, `departmentId`, `productId` and `search` over product code or name. Sort by `code` (default) or `-code`, with warehouse ID and product ID as tie breakers. Each row returns `item` and `onHand`, `reserved`, `available` as fixed three-decimal strings. Available is on hand minus reserved.
- `GET /api/v1/stock-movements` accepts `warehouseId`, `productId`, `movementType` and optional Vietnam business dates `from` and `to` in `YYYY-MM-DD`. From is inclusive and to is exclusive. The API converts each bound to UTC independently. Sort by `-occurredAt` (default) or `occurredAt`, with movement ID in the same direction for ties. Each row returns `id`, `item`, `movementType`, signed `quantityDelta` as a three-decimal string, UTC `occurredAt`, `sourceType` and nullable `reversesMovementId` when the original movement is in scope.
- Shared `item` identifies the warehouse, nullable department, product and current product unit. It includes warehouse and product active flags. A unit displayed for a historical movement comes from the current product catalog.
- `GET /api/v1/stock-balances/options` accepts required `kind=warehouse|product`, `view=balance|movement` (default `balance`), `search` by code or name and optional `warehouseId`. Warehouse options follow the current inventory scope. Product options come from balances or movements in that scope according to `view`. Each option returns `id`, `code`, `name`, ordered by code then ID.
- All three routes return `{items, page, pageSize, totalCount}` and accept `page` (default 1) and `pageSize` (default 25, max 100). Search is limited to 100 characters. The server applies `inventory.view` before filters, counts or paging. Missing permission returns 403 and an out-of-scope filter returns an empty page. Invalid dates, enumerated filters or paging return 400.

## Example contracts
Create requisition: POST /requisitions, idempotency key and CSRF header. Request:
```json
{"cycleId":"00000000-0000-0000-0000-000000000001","departmentId":"00000000-0000-0000-0000-000000000002","notes":"Monthly supplies","items":[{"productId":"00000000-0000-0000-0000-000000000003","quantity":"10.000","reason":"Office use"}]}
```
201 + Location, ETag; response includes id, number, cycleId, departmentId, status Draft, requestedBy, items with line IDs, version. Submit/approve action body `{ "reason": "..." }` (required for reject/return/cancel/reverse; optional approve/submit). No client-provided status. Receipt create body purchaseOrderId, items[{purchaseOrderItemId, quantity, allocations:[{purchaseAllocationId, quantity}]}]; post validates allocations and posts atomically. Transfer create body sourceWarehouseId, destinationWarehouseId, items[{productId, quantity, stockReservationId?}]. Issue body warehouseId, items[{productId,quantity}]. Server computes invoice amounts and report totals; reject decimal scale overflow.

Example conflict:
```json
{"type":"about:blank","title":"Business rule violation","status":409,"detail":"Available stock is insufficient.","code":"INSUFFICIENT_STOCK","traceId":"example"}
```

## Contract lifecycle
Use ASP.NET OpenAPI, protect UI/docs in production, generate typed Angular client and commit generated artifact or regenerate deterministically with local tooling. Contract tests check schemas, status codes, headers, permission scopes and backward compatibility. Never expose password hashes, tokens, audit secrets or supplier price to users lacking prices.view. Large reports use bounded synchronous export in v1 (max 10,000 rows, reject with narrower-filter guidance); CSV formula protection. File uploads follow SECURITY. Document full DTOs in generated OpenAPI as each feature is built; inventory above is design baseline, not claim that endpoints exist.
