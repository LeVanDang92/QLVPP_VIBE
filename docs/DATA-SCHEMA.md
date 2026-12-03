# Data schema
Mandatory logical schema v1.0. EF Core Code First migrations define the physical schema for SQL Server 2016 at compatibility level 130. Identifiers below are English in both languages.

## Conventions
Plural PascalCase tables, lower-case schemas, PascalCase columns; PK_{Table}, FK_{Table}_{Target}_{Column}, UX_/IX_/CK_. Id uniqueidentifier (application-generated Guid v7); FK same type. All business tables except immutable/event/link rows have CreatedAt datetimeoffset(7) UTC, CreatedBy nullable Guid user, UpdatedAt/UpdatedBy nullable, RowVersion rowversion; immutable rows have creation fields only. Strings nvarchar bounded; codes nvarchar(50), names 200, notes 1000, email 256; status nvarchar(32) enum with CHECK. Quantity decimal(18,3), UnitPrice decimal(19,4), Money decimal(19,4), Currency char(3), Date date, timestamp datetimeoffset(7). Nonnullable unless marked ?; quantities positive except signed movement, zero valid balance. Use base units, VND rounding in PRD. No cascading delete of business history, use Restrict; IsActive for master data, never soft-delete posted ledgers. Database collation case-insensitive for codes, trim/normalize before uniqueness. Unique indexes on codes and document numbers per type. Number format TYPE-YYYYMM-000001 via transactional counter, never MAX+1.

## Tables and fields
Every row has Id unless composite PK noted. FK shorthand `XId` targets X entity in appropriate schema. All listed fields required unless `?`; common fields above implicit. Identity built-in password/token fields follow ASP.NET Core Identity mapping (do not recreate hashing).

| Table | Key fields and constraints |
|---|---|
| identity.Users, Roles, UserRoles, UserClaims, RoleClaims, UserLogins, UserTokens | Identity standard model; Users EmployeeId? unique filtered, IsActive, PermissionVersion bigint, MustChangePassword bit; Role names unique |
| identity.Permissions | Key nvarchar(100) unique, Description |
| identity.RolePermissions | composite RoleId + PermissionId + Scope; scope enum Own/Department/Assigned/All |
| identity.UserWarehouseAssignments | Composite PK (UserId, WarehouseId), restricted FKs to identity.Users.Id and inventory.Warehouses.Id, index on WarehouseId |
| identity.UserSessions | UserId, SecurityStamp, PermissionVersion, CreatedAt, LastSeenAt, RevokedAt? |
| organization.Departments | Code unique, Name, IsActive |
| organization.Employees | Code unique, Name, Email, DepartmentId, IsActive |
| organization.DepartmentManagers | composite DepartmentId + UserId |
| catalog.Categories, UnitsOfMeasure | Code unique, Name, IsActive |
| catalog.Products | Code unique, Name, CategoryId and UnitOfMeasureId required with restrict-delete FKs and indexes, Description? nvarchar(1000), MinimumStockLevel decimal(18,3) with a nonnegative CHECK, IsActive |
| supplier.Suppliers | Code unique, Name, Email? nvarchar(256), Phone? nvarchar(32), Address? nvarchar(1000), IsActive |
| supplier.Quotations | Number unique, SupplierId, Status, ValidUntil date, Currency, Notes? |
| supplier.QuotationItems | QuotationId, ProductId, snapshotted UnitOfMeasureId, Quantity, UnitPrice; unique QuotationId+ProductId; Restrict FKs |
| supplier.SupplierProductPrices | Restrict FKs SupplierId, ProductId and optional QuotationItemId. Positive UnitPrice decimal(19,4), Currency char(3), EffectiveFrom date, EffectiveTo? date, standard audit fields and SQL rowversion. Unique (SupplierId, ProductId, Currency, EffectiveFrom). CHECK requires a later end when present. The price-key transaction prevents overlap across half-open periods. |
| procurement.OrderCycles | Unique `Code nvarchar(50)` with valid `YYYY-MM` check, `DeadlineAt datetimeoffset(7)` UTC, `Status nvarchar(32)` limited to Draft/Open/Closed, `ReopenedReason? nvarchar(1000)` and standard audit columns plus SQL rowversion. |
| procurement.Requisitions | Number unique, CycleId, DepartmentId, RequestedBy UserId, AssignedApproverId?, Status, SubmittedAt?, Notes?; filtered unique CycleId+DepartmentId for non-Cancelled/non-Rejected |
| procurement.RequisitionItems | RequisitionId, ProductId, UnitOfMeasureId (captured on addition), Quantity, Reason?; unique RequisitionId+ProductId |
| procurement.ApprovalActions | Immutable history with Guid v7 Id, restricted RequisitionId and ActorId FKs, FromStatus and ToStatus nvarchar(32), Reason nvarchar(1000) nullable, OccurredAt and CreatedAt UTC datetimeoffset(7), CreatedBy and index (RequisitionId, OccurredAt, Id). S3.5 appends one Draft to PendingApproval entry per successful submission. S3.6 appends one PendingApproval decision per successful transition to Approved, Rejected or Returned. S3.7 appends Returned to Draft and a new Draft to PendingApproval per successful resubmission. History records transitions rather than item revisions. S3.8 appends a cancellation action with the reason and previous state. |
| procurement.PurchaseOrders | Unique Number nvarchar(30), SupplierId and WarehouseId with Restrict FKs, the six PRD statuses, Currency char(3), OrderedAt? datetimeoffset(7), ExpectedDate? date, Notes? nvarchar(1000), standard audit and rowversion. Index (SupplierId, Status). S5.5 supports VND. |
| procurement.PurchaseOrderItems | Restrict FKs PurchaseOrderId, ProductId, QuotationItemId? and PriceId?. Positive Quantity decimal(18,3) and UnitPrice decimal(19,4), standard audit and rowversion. Unique (PurchaseOrderId, ProductId). UnitPrice stores the selected value. Line and order amounts are derived. |
| procurement.PurchaseAllocations | Restrict FKs PurchaseOrderItemId and RequisitionItemId, Quantity/ReceivedQuantity/CancelledQuantity decimal(18,3), standard audit and rowversion. Quantity > 0, counters >= 0, sum <= Quantity. Unique item/demand pair and reverse demand/item index. Draft allocations remain provisional and keep both counters at zero on cancellation. Confirmed and PartiallyReceived orders contribute the outstanding quantity when OrderedAt is set. Cancelling an unreceived Confirmed PO adds the outstanding amount to CancelledQuantity and preserves OrderedAt for historical dependency. |
| inventory.Warehouses | Id, Code nvarchar(50), Name nvarchar(200), nullable DepartmentId (null for central), IsActive, audit fields and RowVersion. Code unique across all statuses. |
| inventory.StockBalances | Composite PK `(WarehouseId, ProductId)`, required Restrict FKs to Warehouses and Products, OnHand and Reserved `decimal(18,3)`, standard audit fields and SQL rowversion. CHECK `OnHand >= Reserved AND Reserved >= 0`. Available is derived as OnHand minus Reserved. |
| inventory.StockReservations | RequisitionItemId, WarehouseId, positive Quantity, nonnegative ConsumedQuantity and ReleasedQuantity whose sum <= Quantity. Nonunique indexes (RequisitionItemId, WarehouseId) and (WarehouseId, RequisitionItemId). Derive ProductId from the requisition item and ActiveHeld from the three quantities. Preserve all reservation history for cancellation checks. |
| inventory.GoodsReceipts | Number unique, PurchaseOrderId, Status, PostedAt?, ReversedAt?, Reason? |
| inventory.GoodsReceiptItems | GoodsReceiptId, PurchaseOrderItemId, Quantity; unique pair |
| inventory.ReceiptAllocations | GoodsReceiptItemId, PurchaseAllocationId, StockReservationId, Quantity; unique receipt item/allocation |
| inventory.StockTransfers | Number unique, SourceWarehouseId, DestinationWarehouseId, Status, PostedAt?, ReversedAt?, Reason?; distinct warehouses |
| inventory.StockTransferItems | StockTransferId, ProductId, Quantity, StockReservationId?; reserve required for demand fulfillment |
| inventory.StockIssues | Number unique, WarehouseId, Status, PostedAt?, ReversedAt?, Reason? |
| inventory.StockIssueItems | StockIssueId, ProductId, Quantity; unique pair |
| inventory.Stocktakes | Number unique, WarehouseId, Status, CountedAt, ApprovedBy?, ApprovedAt?, PostedAt?, Reason? |
| inventory.StocktakeItems | StocktakeId, ProductId, RecordedQuantity, CountedQuantity, BalanceVersion binary(8), Reason?; unique pair |
| inventory.StockMovements | Immutable Guid v7 row with required Restrict Warehouse/Product FKs, nonzero signed `QuantityDelta decimal(18,3)`, UTC `OccurredAt datetimeoffset(7)`, source identity, optional Restrict self-reference and creation audit. Durable unique `(SourceType, SourceItemId, Leg)` and filtered unique non-null `ReversesMovementId`. |
| finance.SupplierInvoices | Number, SupplierId, PurchaseOrderId, InvoiceDate, DueDate, Currency, Status; unique SupplierId+Number |
| finance.SupplierInvoiceItems | SupplierInvoiceId, PurchaseOrderItemId, Quantity, UnitPrice, LineAmount; unique pair; price equals PO v1 |
| finance.Payments | SupplierInvoiceId, Amount, PaidDate, ExternalReference, RecordedBy; immutable, unique SupplierInvoiceId+ExternalReference |
| notification.Notifications | UserId, EventKey nvarchar(200), Title, Body nvarchar(2000), ResourceType?, ResourceId?, ReadAt?; unique UserId+EventKey |
| notification.OutboxMessages | Guid v7 PK. Unique EventKey nvarchar(200), Type nvarchar(100), Payload nvarchar(max) with JSON CHECK, Status nvarchar(32) limited to Pending/Processing/Sent/DeadLetter, Attempts int ≥ 0, NextAttemptAt, LeaseUntil?, LeaseId?, SentAt?, LastError? nvarchar(1000), CreatedAt, CreatedBy?. UTC timestamps use datetimeoffset(7). Index `(Status, NextAttemptAt)`. Event row with creation metadata. |
| system.AuditLogs | ActorId?, Action, ResourceType, ResourceId?, OccurredAt, CorrelationId, BeforeJson?, AfterJson?, Reason?; immutable |
| system.IdempotencyRecords | UserId, Operation, Key nvarchar(100), RequestHash binary(32), ProtectedPasswordFingerprint? varbinary(max), StatusCode, ResponseJson?, ResourceId?, CreatedAt, ExpiresAt; unique UserId+Operation+Key. The optional fingerprint is encrypted and authenticated by Data Protection for replay comparison of account creation requests. |
| system.DocumentCounters | PK `(DocumentType nvarchar(50), Period char(6))`, `LastNumber bigint` with CHECK ≥ 1, `RowVersion rowversion`, standard creation and update audit fields. Period is a valid `YYYYMM` calendar month. |
| system.Attachments | ResourceType, ResourceId, StorageKey unique, OriginalName, ContentType, SizeBytes bigint, ScanStatus |
| system.Settings | Key unique, ValueJson, Description; no secrets |

## ERD core
```mermaid
erDiagram
 DEPARTMENT ||--o{ REQUISITION : requests
 ORDER_CYCLE ||--o{ REQUISITION : contains
 REQUISITION ||--|{ REQUISITION_ITEM : contains
 REQUISITION_ITEM ||--o{ PURCHASE_ALLOCATION : allocated
 PURCHASE_ORDER ||--|{ PURCHASE_ORDER_ITEM : contains
 PURCHASE_ORDER_ITEM ||--o{ PURCHASE_ALLOCATION : covers
 PURCHASE_ORDER ||--o{ GOODS_RECEIPT : receives
 GOODS_RECEIPT ||--|{ GOODS_RECEIPT_ITEM : contains
 GOODS_RECEIPT_ITEM ||--o{ RECEIPT_ALLOCATION : distributes
 PURCHASE_ALLOCATION ||--o{ RECEIPT_ALLOCATION : received
 REQUISITION_ITEM ||--o{ STOCK_RESERVATION : reserves
 WAREHOUSE ||--o{ STOCK_BALANCE : holds
 PRODUCT ||--o{ STOCK_BALANCE : counted
 WAREHOUSE ||--o{ STOCK_MOVEMENT : records
 PRODUCT ||--o{ STOCK_MOVEMENT : moves
 PURCHASE_ORDER ||--o{ SUPPLIER_INVOICE : billed
 SUPPLIER_INVOICE ||--o{ PAYMENT : settled
```

## Consistency and indexes

Stock movement types, source types and legs use `nvarchar(32)`. GoodsReceipt uses Receipt (+) and Single. StockTransfer uses TransferOut (−) with Source and TransferIn (+) with Destination. StockIssue uses Issue (−) and Single. Stocktake uses StocktakeAdjustment (either sign) and Single. Reversal can use either sign and carries the original source document and line identity, a reference to the original movement and the corresponding ReverseSingle, ReverseSource or ReverseDestination leg. The posting and reversal workflows own verification against the original document and movement. Reservations and releases affect held quantities without adding physical ledger entries. [S4.2 ledger report](reports/SPRINT-04-02-STOCK-MOVEMENT.md)
Warehouse codes are trimmed and uppercased. The unique index on `Code` covers active and inactive rows. A filtered unique index on `IsActive` covers active rows with null `DepartmentId`. A filtered unique index on `DepartmentId` covers active rows with non-null `DepartmentId`. The restricted foreign key to `organization.Departments.Id` preserves history. New departmental warehouses require an active department and keep that department for their lifetime. Deactivation may leave zero active central warehouses and preserves identity, code and department. The seed creates `WH-CENTRAL` (Kho trung tâm) when no active central warehouse exists. It preserves the existing active central warehouse and reports a conflict if the approved code belongs to an inactive or departmental warehouse.

Assignments are replaced as a set under the parent user's rowversion. Both foreign keys restrict deletion. Existing links to inactive warehouses remain available for review or removal. Only active warehouses may be added to active users. Inactive users may retain or remove existing links. Assignment changes, user permission-version updates, audit and idempotency commit in one transaction.

Use explicit transaction with SQL Server SERIALIZABLE or targeted UPDLOCK/HOLDLOCK over indexed demand/stock/PO/invoice keys, ordered by stable key to reduce deadlocks; retry entire transaction on transient deadlock only with idempotency protection. Lock missing balance key via unique index range or initialize balance safely. RowVersion for draft edits and state changes; compare If-Match. A receipt allocation increases ReceivedQuantity and creates reservation; transfer consumes reservation; demand coverage = fulfilled quantity + active held quantity + unreceived uncancelled purchase allocation. Verify sum per PO line <= ordered and per demand <= requested under lock. Stock balance is projection; every posting/reversal updates ledger + balance + demand/PO statuses + audit/outbox + idempotency in same transaction. Invoice quantity and payment caps checked under invoice/PO line locks. Derive historical opening from sum before interval, movements within [from,to), closing = opening + delta; reports separate inbound/outbound transfers from consumption. Index StockMovements(WarehouseId,ProductId,OccurredAt,Id), (OccurredAt,WarehouseId); Requisitions(DepartmentId,CycleId,Status), PurchaseOrders(SupplierId,Status), OutboxMessages(Status,NextAttemptAt), SupplierInvoices(Status,DueDate), Notifications(UserId,ReadAt,CreatedAt); FK indexes as needed. Price overlap guarded by key-range lock, not just unique index. Reversal checks dependent records and updates counters atomically. Durable source uniqueness survives idempotency cache expiry (default 7 days). Never mutate ledger manually.

## Migration and lifecycle
EF Fluent API per entity, explicit schema/precision/constraints/indexes. Seed permission catalog, default roles, initial central warehouse and units only; admin credentials from secrets. Review generated SQL and destructive changes; test migration on empty and representative prior DB. Use expand-contract for breaking schema; backup before production migration, rollback by compatible app or tested restore; never blindly drop database. Daily backups and periodic restore test. Test real SQL Server constraints/concurrency, not EF InMemory.

Approved initial units are `PCS` (Cái), `BOX` (Hộp), `PACK` (Gói), `SET` (Bộ), `REAM` (Ram) and `ROLL` (Cuộn). The seed inserts missing units and preserves records that match the initial code or seed ID, including renamed and inactive records.

Product creation and replacement references require an active category or unit. An unchanged reference may remain inactive. Deactivating a category or unit leaves products and their references available. Transaction history restrictions for changing a base unit will be defined with purchasing and inventory.
