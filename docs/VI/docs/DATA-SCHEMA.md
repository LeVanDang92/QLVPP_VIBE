# Thiết kế dữ liệu
Schema logic bắt buộc v1.0. Migration EF Core Code First định nghĩa schema vật lý cho SQL Server 2016 ở compatibility level 130. Tên bảng và cột dùng tiếng Anh thống nhất ở cả hai bản.

## Quy ước
Bảng số nhiều PascalCase, schema chữ thường, cột PascalCase; PK_{Table}, FK_{Table}_{Target}_{Column}, UX_/IX_/CK_. Id uniqueidentifier (Guid v7 sinh ở app); FK cùng kiểu. Bảng nghiệp vụ trừ dòng bất biến/sự kiện/liên kết có CreatedAt datetimeoffset(7) UTC, CreatedBy Guid user nullable, UpdatedAt/UpdatedBy nullable, RowVersion rowversion; dòng bất biến chỉ có trường tạo. Chuỗi nvarchar có giới hạn; mã 50, tên 200, ghi chú 1000, email 256; status nvarchar(32) enum có CHECK. Quantity decimal(18,3), UnitPrice decimal(19,4), Money decimal(19,4), Currency char(3), Date date, timestamp datetimeoffset(7). Không null trừ dấu ?; số lượng dương trừ movement có dấu, tồn có thể 0. Đơn vị cơ sở, làm tròn VND theo PRD. Không cascade xóa lịch sử, Restrict; IsActive cho master data, không soft delete ledger đã ghi. Collation mã không phân biệt hoa thường, trim/normalize trước unique. Unique mã/số chứng từ theo loại. Số TYPE-YYYYMM-000001 qua counter transaction, không MAX+1.

## Bảng và trường
Mỗi dòng có Id trừ PK composite; XId tham chiếu entity X đúng schema. Các trường bắt buộc trừ ?; trường chung ngầm định. Trường mật khẩu/token Identity theo mapping chuẩn ASP.NET Core Identity (không tự hash).

| Bảng | Trường chính và ràng buộc |
|---|---|
| identity.Users, Roles, UserRoles, UserClaims, RoleClaims, UserLogins, UserTokens | Mô hình Identity chuẩn; Users EmployeeId? unique filtered, IsActive, PermissionVersion bigint, MustChangePassword bit; tên Role unique |
| identity.Permissions | Key nvarchar(100) unique, Description |
| identity.RolePermissions | PK composite RoleId + PermissionId + Scope; Own/Department/Assigned/All |
| identity.UserWarehouseAssignments | Khóa chính ghép (UserId, WarehouseId), khóa ngoại chặn xóa đến identity.Users.Id và inventory.Warehouses.Id, chỉ mục theo WarehouseId |
| identity.UserSessions | UserId, SecurityStamp, PermissionVersion, CreatedAt, LastSeenAt, RevokedAt? |
| organization.Departments | Code unique, Name, IsActive |
| organization.Employees | Code unique, Name, Email, DepartmentId, IsActive |
| organization.DepartmentManagers | PK composite DepartmentId + UserId |
| catalog.Categories, UnitsOfMeasure | Code unique, Name, IsActive |
| catalog.Products | Code duy nhất, Name, CategoryId và UnitOfMeasureId bắt buộc có FK hạn chế xóa và chỉ mục, Description? nvarchar(1000), MinimumStockLevel decimal(18,3) có CHECK không âm, IsActive |
| supplier.Suppliers | Code duy nhất, Name, Email? nvarchar(256), Phone? nvarchar(32), Address? nvarchar(1000), IsActive |
| supplier.Quotations | Number unique, SupplierId, Status, ValidUntil date, Currency, Notes? |
| supplier.QuotationItems | QuotationId, ProductId, UnitOfMeasureId chốt theo dòng, Quantity, UnitPrice; unique QuotationId+ProductId; FK Restrict |
| supplier.SupplierProductPrices | FK Restrict cho SupplierId, ProductId và QuotationItemId tùy chọn. UnitPrice dương decimal(19,4), Currency char(3), EffectiveFrom date, EffectiveTo? date, cột audit chuẩn và SQL rowversion. Unique (SupplierId, ProductId, Currency, EffectiveFrom). CHECK bắt buộc ngày kết thúc lớn hơn ngày bắt đầu nếu có. Giao dịch khóa theo khóa giá để tránh chồng kỳ nửa mở. |
| procurement.OrderCycles | `Code nvarchar(50)` duy nhất và CHECK `YYYY-MM` hợp lệ, `DeadlineAt datetimeoffset(7)` UTC, `Status nvarchar(32)` gồm Draft/Open/Closed, `ReopenedReason? nvarchar(1000)`, cột audit chuẩn và rowversion SQL. |
| procurement.Requisitions | Number unique, CycleId, DepartmentId, RequestedBy UserId, AssignedApproverId?, Status, SubmittedAt?, Notes?; unique filtered CycleId+DepartmentId với trạng thái khác Cancelled/Rejected |
| procurement.RequisitionItems | RequisitionId, ProductId, UnitOfMeasureId (lưu lúc thêm dòng), Quantity, Reason?; unique RequisitionId+ProductId |
| procurement.ApprovalActions | Lịch sử bất biến với Id Guid v7, FK RequisitionId và ActorId hạn chế xóa, FromStatus và ToStatus nvarchar(32), Reason nvarchar(1000) nullable, OccurredAt và CreatedAt UTC datetimeoffset(7), CreatedBy và index (RequisitionId, OccurredAt, Id). S3.5 thêm một dòng Draft sang PendingApproval cho mỗi lần nộp thành công. S3.6 thêm một dòng quyết định cho mỗi lần chuyển thành công từ PendingApproval sang Approved, Rejected hoặc Returned. S3.7 ghi Returned sang Draft và một lần Draft sang PendingApproval mới cho mỗi lượt gửi lại thành công. Lịch sử lưu chuyển trạng thái của yêu cầu. S3.8 ghi một dòng hủy với lý do và trạng thái trước đó. |
| procurement.PurchaseOrders | Number nvarchar(30) duy nhất, FK Restrict tới SupplierId và WarehouseId, sáu trạng thái PRD, Currency char(3), OrderedAt? datetimeoffset(7), ExpectedDate? date, Notes? nvarchar(1000), audit chuẩn và rowversion. Index (SupplierId, Status). S5.5 hỗ trợ VND. |
| procurement.PurchaseOrderItems | FK Restrict tới PurchaseOrderId, ProductId, QuotationItemId? và PriceId?. Quantity dương decimal(18,3), UnitPrice dương decimal(19,4), audit chuẩn và rowversion. Unique (PurchaseOrderId, ProductId). UnitPrice lưu giá được chọn. Thành tiền và tổng được tính khi cần. |
| procurement.PurchaseAllocations | FK Restrict tới PurchaseOrderItemId và RequisitionItemId. Quantity/ReceivedQuantity/CancelledQuantity decimal(18,3), audit chuẩn và rowversion. Quantity > 0, bộ đếm >= 0, tổng bộ đếm <= Quantity. Unique cặp dòng mua/nhu cầu và index đảo chiều. Phân bổ nháp giữ hai bộ đếm 0 khi hủy. Đơn Confirmed và PartiallyReceived có OrderedAt đóng góp lượng đang mua. Hủy đơn Confirmed chưa nhận cộng phần còn mở vào CancelledQuantity, giữ OrderedAt và phụ thuộc lịch sử. |
| inventory.Warehouses | Id, Code nvarchar(50), Name nvarchar(200), DepartmentId có thể null (kho trung tâm), IsActive, trường audit và RowVersion. Mã duy nhất trên mọi trạng thái. |
| inventory.StockBalances | PK ghép `(WarehouseId, ProductId)`, FK bắt buộc Restrict tới Warehouses và Products, OnHand và Reserved `decimal(18,3)`, trường audit chuẩn và SQL rowversion. CHECK `OnHand >= Reserved AND Reserved >= 0`. Available bằng OnHand trừ Reserved. |
| inventory.StockReservations | RequisitionItemId, WarehouseId, Quantity dương, ConsumedQuantity và ReleasedQuantity không âm và tổng <= Quantity. Hai index không unique (RequisitionItemId, WarehouseId) và (WarehouseId, RequisitionItemId). Lấy ProductId từ dòng yêu cầu và tính ActiveHeld từ ba số lượng. Giữ toàn bộ lịch sử phục vụ kiểm tra hủy. |
| inventory.GoodsReceipts | Number unique, PurchaseOrderId, Status, PostedAt?, ReversedAt?, Reason? |
| inventory.GoodsReceiptItems | GoodsReceiptId, PurchaseOrderItemId, Quantity; unique cặp |
| inventory.ReceiptAllocations | GoodsReceiptItemId, PurchaseAllocationId, StockReservationId, Quantity; unique receipt item/allocation |
| inventory.StockTransfers | Number unique, SourceWarehouseId, DestinationWarehouseId, Status, PostedAt?, ReversedAt?, Reason?; hai kho khác nhau |
| inventory.StockTransferItems | StockTransferId, ProductId, Quantity, StockReservationId?; cần reservation khi cấp nhu cầu |
| inventory.StockIssues | Number unique, WarehouseId, Status, PostedAt?, ReversedAt?, Reason? |
| inventory.StockIssueItems | StockIssueId, ProductId, Quantity; unique cặp |
| inventory.Stocktakes | Number unique, WarehouseId, Status, CountedAt, ApprovedBy?, ApprovedAt?, PostedAt?, Reason? |
| inventory.StocktakeItems | StocktakeId, ProductId, RecordedQuantity, CountedQuantity, BalanceVersion binary(8), Reason?; unique cặp |
| inventory.StockMovements | Dòng bất biến Guid v7 với FK Restrict bắt buộc tới kho/vật phẩm, `QuantityDelta decimal(18,3)` có dấu và khác 0, `OccurredAt datetimeoffset(7)` UTC, định danh nguồn, FK tự tham chiếu Restrict tùy chọn và audit lúc tạo. Khóa unique bền vững `(SourceType, SourceItemId, Leg)` và unique có lọc `ReversesMovementId` khác null. |
| finance.SupplierInvoices | Number, SupplierId, PurchaseOrderId, InvoiceDate, DueDate, Currency, Status; unique SupplierId+Number |
| finance.SupplierInvoiceItems | SupplierInvoiceId, PurchaseOrderItemId, Quantity, UnitPrice, LineAmount; unique cặp; giá bằng PO v1 |
| finance.Payments | SupplierInvoiceId, Amount, PaidDate, ExternalReference, RecordedBy; bất biến, unique SupplierInvoiceId+ExternalReference |
| notification.Notifications | UserId, EventKey nvarchar(200), Title, Body nvarchar(2000), ResourceType?, ResourceId?, ReadAt?; unique UserId+EventKey |
| notification.OutboxMessages | PK Guid v7. EventKey nvarchar(200) duy nhất, Type nvarchar(100), Payload nvarchar(max) với CHECK JSON, Status nvarchar(32) gồm Pending/Processing/Sent/DeadLetter, Attempts int ≥ 0, NextAttemptAt, LeaseUntil?, LeaseId?, SentAt?, LastError? nvarchar(1000), CreatedAt, CreatedBy?. Timestamp UTC dùng datetimeoffset(7). Index `(Status, NextAttemptAt)`. Hàng sự kiện có metadata lúc tạo. |
| system.AuditLogs | ActorId?, Action, ResourceType, ResourceId?, OccurredAt, CorrelationId, BeforeJson?, AfterJson?, Reason?; bất biến |
| system.IdempotencyRecords | UserId, Operation, Key nvarchar(100), RequestHash binary(32), ProtectedPasswordFingerprint? varbinary(max), StatusCode, ResponseJson?, ResourceId?, CreatedAt, ExpiresAt; duy nhất theo UserId+Operation+Key. Dấu vân tay tùy chọn được Data Protection mã hóa và xác thực để đối chiếu yêu cầu tạo tài khoản gửi lại. |
| system.DocumentCounters | PK `(DocumentType nvarchar(50), Period char(6))`, `LastNumber bigint` với CHECK ≥ 1, `RowVersion rowversion`, các cột audit tạo và cập nhật chuẩn. Period là tháng hợp lệ dạng `YYYYMM`. |
| system.Attachments | ResourceType, ResourceId, StorageKey unique, OriginalName, ContentType, SizeBytes bigint, ScanStatus |
| system.Settings | Key unique, ValueJson, Description; không secret |

## ERD cốt lõi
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

## Toàn vẹn và index

Loại biến động, loại nguồn và leg lưu bằng `nvarchar(32)`. GoodsReceipt dùng Receipt (+) và Single. StockTransfer dùng TransferOut (−) với Source và TransferIn (+) với Destination. StockIssue dùng Issue (−) và Single. Stocktake dùng StocktakeAdjustment (hai dấu) và Single. Reversal chấp nhận hai dấu, giữ định danh chứng từ và dòng gốc, tham chiếu bút toán gốc và dùng leg ReverseSingle, ReverseSource hoặc ReverseDestination tương ứng. Luồng ghi sổ và đảo chịu trách nhiệm xác minh chứng từ và bút toán gốc. Giữ hàng và giải phóng thay đổi lượng giữ mà không phát sinh biến động vật lý. [Báo cáo ledger S4.2](../../reports/SPRINT-04-02-STOCK-MOVEMENT.md)
Transaction tường minh SQL Server SERIALIZABLE hoặc UPDLOCK/HOLDLOCK có mục tiêu trên khóa nhu cầu/tồn/PO/hóa đơn đã index, thứ tự khóa ổn định giảm deadlock; retry cả transaction khi deadlock transient chỉ với idempotency. Khóa range index unique khi thiếu balance hoặc khởi tạo an toàn. RowVersion cho sửa nháp/chuyển trạng thái; so If-Match. Phân bổ nhập tăng ReceivedQuantity và tạo reservation; chuyển kho tiêu thụ reservation; mức đáp ứng nhu cầu = lượng đã cấp + giữ đang hiệu lực + phân bổ mua chưa nhận/chưa hủy. Kiểm tổng theo dòng PO <= lượng đặt, theo nhu cầu <= lượng yêu cầu dưới khóa. Balance là projection; mọi ghi/đảo cập nhật ledger + balance + trạng thái nhu cầu/PO + audit/outbox + idempotency cùng transaction. Kiểm giới hạn lượng hóa đơn và tiền dưới khóa invoice/dòng PO. Tồn đầu kỳ = tổng trước kỳ, giao dịch trong [from,to), cuối = đầu + delta; tách chuyển kho khỏi tiêu hao trong báo cáo. Index StockMovements(WarehouseId,ProductId,OccurredAt,Id), (OccurredAt,WarehouseId); Requisitions(DepartmentId,CycleId,Status), PurchaseOrders(SupplierId,Status), OutboxMessages(Status,NextAttemptAt), SupplierInvoices(Status,DueDate), Notifications(UserId,ReadAt,CreatedAt); FK index khi cần. Chống chồng kỳ giá bằng khóa range, không chỉ unique. Đảo kiểm phụ thuộc và cập nhật counter nguyên tử. Unique nguồn bền vững sau hết cache idempotency (mặc định 7 ngày). Không sửa ledger thủ công.

Mã kho được cắt khoảng trắng và viết hoa. Chỉ mục duy nhất trên `Code` áp dụng cho mọi trạng thái. Chỉ mục duy nhất có điều kiện trên `IsActive` áp dụng cho kho đang hoạt động với `DepartmentId` null. Chỉ mục duy nhất có điều kiện trên `DepartmentId` áp dụng cho kho đang hoạt động có phòng ban. Khóa ngoại đến `organization.Departments.Id` chặn xóa phòng ban đã có kho. Khi tạo kho phòng ban phải chọn phòng ban đang hoạt động. Kho giữ nguyên phòng ban sau khi tạo. Có thể ngừng kho trung tâm cuối cùng. Ngừng hoạt động giữ mã, định danh và phòng ban của kho.

Seed tạo `WH-CENTRAL` (Kho trung tâm) khi chưa có kho trung tâm đang hoạt động. Nếu đã có kho trung tâm đang hoạt động, seed giữ dữ liệu hiện có. Seed báo xung đột nếu mã thuộc kho phòng ban hoặc kho đã ngừng.

Phân công được thay toàn bộ theo rowversion của người dùng. Giữ liên kết cũ tới kho đã ngừng để xem hoặc gỡ. Chỉ được thêm kho đang hoạt động cho tài khoản đang hoạt động. Tài khoản đã ngừng có thể giữ hoặc gỡ các phân công cũ. Thay đổi liên kết, tăng phiên bản quyền, ghi audit và lưu idempotency trong cùng giao dịch.

## Migration và vòng đời
EF Fluent API mỗi entity, schema/precision/constraint/index rõ. Seed permission, role mặc định, kho trung tâm và đơn vị ban đầu; admin credential từ secret. Review SQL sinh ra và thay đổi phá hủy; test migration DB trống và DB phiên bản trước đại diện. Expand-contract khi breaking; backup trước migrate production, rollback app tương thích hoặc restore đã test; không drop DB tùy tiện. Backup hằng ngày, test restore định kỳ. Test constraint/concurrency với SQL Server thật, không EF InMemory.

Đơn vị tính khởi tạo đã duyệt gồm `PCS` (Cái), `BOX` (Hộp), `PACK` (Gói), `SET` (Bộ), `REAM` (Ram) và `ROLL` (Cuộn). Seed chỉ bổ sung đơn vị còn thiếu và giữ nguyên các bản ghi trùng mã khởi tạo hoặc ID seed, kể cả bản ghi đã đổi tên hoặc ngừng hoạt động.

Khi tạo vật phẩm hoặc đổi tham chiếu phải chọn danh mục hoặc đơn vị tính đang hoạt động. Tham chiếu giữ nguyên có thể ở trạng thái ngừng hoạt động. Ngừng danh mục hoặc đơn vị tính giữ nguyên vật phẩm và tham chiếu. Ràng buộc khi đổi đơn vị cơ sở đã có lịch sử giao dịch sẽ được chốt ở phần mua hàng và tồn kho.
