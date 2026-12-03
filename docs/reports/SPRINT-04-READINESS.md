# Sprint 4 — Điều kiện và thiết kế tồn kho, giữ hàng

Ngày kiểm tra 01/12/2026. Phạm vi S4.0 gồm rà soát, truy vấn SQL chỉ đọc và lập kế hoạch.

**CONDITIONALLY READY** cho các phần thiết kế và triển khai cách ly có điều kiện trong kế hoạch. **BLOCKED** đối với môi trường dùng chung do SEC-01 và database chính thiếu nền Sprint 2–3. Mọi thao tác ghi giữ hàng phụ thuộc cổng BR-03 tại S4.5. Vận hành với hàng thật còn cần phương án nhập tồn đầu được duyệt.

## T01–T03 · Điều kiện đã xác minh

| Hạng mục | Bằng chứng và hệ quả |
| --- | --- |
| Nghiệm thu Sprint 3 | Báo cáo S3.9 ghi `BLOCKED` do SEC-01. Log backend xác nhận 204 đạt, 0 lỗi hoặc skip. Báo cáo ghi 25 Angular, 34 Playwright và luồng thật Chromium + SQL TEST. Hai lỗi UI về replay trạng thái kỳ và focus đã sửa. Các kết quả này thuộc S3.9. Việc cấp quyền Department bổ sung cho đúng một quản lý đủ điều kiện và xử lý yêu cầu mồ côi người duyệt vẫn là điều kiện vận hành Sprint 3. [Nghiệm thu Sprint 3](SPRINT-03-ACCEPTANCE.md) |
| SQL hiện tại | `SELECT` xác nhận hai catalog cùng SQL Server 2016 `13.0.1742.0`, compatibility 130, RCSI và snapshot isolation đều tắt. Kết nối cấu hình hiện là `sysadmin=1`, `db_owner=1` trên cả hai. `VPP_VIBE_DB` có 5 migration, chưa có bảng Warehouses, UserWarehouseAssignments hoặc Requisitions. `VPP_VIBE_TEST_DB` có 18 migration đến `AddRequisitionSubmissionHistory` và cả ba bảng nền. Cả hai chưa có StockBalances, StockMovements, StockReservations hoặc PurchaseAllocations. |
| Kho và phân công | TEST có 1 kho trung tâm hoạt động `WH-CENTRAL`, 0 kho phòng ban hoạt động và 0 phân công. EF áp dụng mã kho duy nhất, tối đa một kho trung tâm hoạt động và một kho hoạt động mỗi phòng. `DepartmentId` không đổi sau tạo. Phân công có PK ghép và hai FK Restrict. Thay đổi tập phân công cập nhật PermissionVersion và vô hiệu phiên cũ. Có thể ngừng kho trung tâm cuối theo quyết định S2.5, nên phải xác minh kho đang hoạt động lúc ghi. Thiếu kho/phân công mẫu trong TEST cần được giải quyết bằng fixture cách ly ở sprint sau. [Nghiệm thu Sprint 2](SPRINT-02-ACCEPTANCE.md) · [Cấu hình kho](../../src/backend/OfficeSupply.Persistence/Configurations/WarehouseConfiguration.cs) |
| Vật phẩm và đơn vị | TEST có 6 đơn vị hoạt động và 0 vật phẩm hoạt động. EF có FK Restrict và `decimal(18,3)` cho ngưỡng tồn và số lượng yêu cầu. Mã Product hiện cho đổi đơn vị cơ sở và lưu tham chiếu cũ. Gửi duyệt kiểm tra đơn vị hiện tại khớp đơn vị dòng, còn quyết định phê duyệt kiểm tra trạng thái và người duyệt, không kiểm lại đơn vị. Đổi đơn vị giữa lúc gửi và duyệt hoặc sau khi Approved có thể tạo chênh nghĩa. Phải có quy tắc ở D08 và kiểm tra dưới khóa trước khi cấp giữ hàng. [ProductStore](../../src/backend/OfficeSupply.Persistence/Catalog/ProductStore.cs) · [Gửi duyệt](../../src/backend/OfficeSupply.Persistence/Procurement/RequisitionStore.Submit.cs) · [Quyết định](../../src/backend/OfficeSupply.Persistence/Procurement/RequisitionStore.Decide.cs) |
| Nguồn nhu cầu | Mỗi dòng có ID, ProductId, đơn vị chốt khi thêm và số lượng dương, cùng liên kết yêu cầu → phòng/kỳ. ID giữ nguyên khi sửa vẫn giữ vật phẩm, xóa rồi thêm tạo ID mới. Domain chỉ sửa số lượng ở Draft. EF có unique `(RequisitionId, ProductId)` và rowversion. Approved có thể chuyển Cancelled theo BR-03, nên mọi thao tác hậu cần khóa và đọc lại trạng thái cha. TEST hiện 0 Approved và 0 dòng Approved, do đó số chênh đơn vị bằng 0 chưa phải bằng chứng về dữ liệu nghiệp vụ thật. [Aggregate](../../src/backend/OfficeSupply.Domain/Procurement/Requisition.cs) · [Mapping dòng](../../src/backend/OfficeSupply.Persistence/Configurations/RequisitionItemConfiguration.cs) |

## T04 · Schema và phạm vi nghiệp vụ

ADR-03 giữ sổ biến động vật lý bất biến và số dư chiếu từ giao dịch. FR-05 là phạm vi giữ hàng và xác định thiếu. FR-07/08, BR-06/07/10 ràng buộc phần mở rộng cho nhận, chuyển, xuất, đảo và kiểm kê. Các tài liệu PRD còn đánh số phase theo lịch cũ. Thứ tự S4.1–S4.9 bên dưới là kế hoạch đề xuất theo phạm vi S4.0 hiện tại. [PRD](../PRD.md) · [Kiến trúc](../ARCHITECTURE.md) · [Schema](../DATA-SCHEMA.md)

| Bảng logic | Mapping và bất biến cần xác minh |
| --- | --- |
| `inventory.StockBalances` | PK `(WarehouseId, ProductId)`, FK Restrict, OnHand/Reserved `decimal(18,3)`, rowversion. Viết CHECK SQL `OnHand >= Reserved AND Reserved >= 0`. OnHand phải bằng tổng delta vật lý đã ghi, Reserved bằng tổng giữ còn hiệu lực của cặp kho/vật phẩm. Hai bất biến liên bảng cần giao dịch và kiểm thử đối soát. |
| `inventory.StockMovements` | Dòng append-only, FK kho/vật phẩm và self-FK đảo, delta có dấu và khác 0 theo đề xuất D10. Giữ SourceType, SourceId, SourceItemId, Leg và OccurredAt UTC. Unique `(SourceType, SourceItemId, Leg)` chống ghi kép sau khi replay hết hạn. Unique filtered trên `ReversesMovementId` và kiểm tra tham chiếu/dấu/đủ tồn trong giao dịch đảo. Index `(WarehouseId, ProductId, OccurredAt, Id)` và `(OccurredAt, WarehouseId)`. Nghiệp vụ posting sau này phải kiểm thứ tự thời gian theo BR-07. |
| `inventory.StockReservations` | FK Restrict tới RequisitionItem và Warehouse, lấy ProductId từ dòng nhu cầu theo model logic. Quantity dương, ConsumedQuantity và ReleasedQuantity không âm, tổng hai phần không vượt Quantity, tất cả `decimal(18,3)`. Rowversion cho release. Đề xuất index theo RequisitionItemId và WarehouseId hỗ trợ đọc lịch sử, phạm vi và khóa dải. Giữ lại bản ghi đã giải phóng hoặc tiêu thụ hết. |
| `procurement.PurchaseAllocations` | Phụ thuộc tương lai. Theo DATA-SCHEMA, unique `(PurchaseOrderItemId, RequisitionItemId)` và các lượng Received/Cancelled không âm, tổng không quá Quantity. Chỉ nối khi có workflow sở hữu. S4 chỉ dùng giá trị mua mở bằng 0 khi xác minh chính xác module chưa tồn tại. |

Giữ hàng và giải phóng cập nhật Reserved trong cùng giao dịch với reservation, audit, idempotency và outbox nếu sự kiện được duyệt. OnHand và StockMovements chỉ thay đổi khi có nghiệp vụ thay đổi vật lý. Phép cộng dùng decimal chính xác và kiểm tràn ở ranh giới lưu. Số âm hoặc độ bao phủ vượt nhu cầu là lỗi toàn vẹn cần chặn và điều tra.

## T05 · Phân quyền kho và hợp đồng đọc

- Tồn và lịch sử chỉ xét `inventory.view`. Department giới hạn kho thuộc phòng hiện tại của nhân viên đang hoạt động. Assigned yêu cầu liên kết trực tiếp và kho đang hoạt động theo baseline phân công. All xem toàn công ty trong phạm vi quyền đó. Hợp nhiều scope của **cùng quyền** được phép. Lọc trước paging, totalCount và DTO. `Own` không có nghĩa đối với kho.
- `WarehouseAccess` hiện gộp các quyền cho **metadata kho**, nên giữ lại predicate theo tài nguyên và truy vấn phân công, đồng thời tách cách chọn permission cho dữ liệu tồn. `organization.manage` và tên SystemAdmin chỉ có hiệu lực đã duyệt cho metadata. Seed `PurchasingStaff` có `requisitions.consolidate All`, Dept staff/manager có `inventory.view Department`, và warehouse staff/manager có Assigned. Các endpoint tồn/giữ hàng chưa có để xác minh runtime.
- Reserve, release, shortage cần `requisitions.consolidate` và scope hợp lệ trên nhu cầu, kho và ID lồng nhau theo thao tác. V1 đề xuất chỉ nhận `All` đã seed cho điều phối kho trung tâm. Các scope hẹp chưa có ánh xạ được duyệt mặc định bị từ chối, kể cả khi người dùng có `inventory.view`. Đọc 403 nếu thiếu grant phù hợp, 404 nếu ngoài phạm vi tài nguyên. Kiểm điều kiện và quyền hiện tại trước replay. POST yêu cầu CSRF và UUID Idempotency-Key. Release đề xuất If-Match của reservation, kiểm `412/428`. [SECURITY](../SECURITY.md) · [API](../API-CONTRACTS.md)
- UI S4.8 dựa trên Inventory Balance/Movement và Purchasing Shortage, có trang, lọc, decimal chuỗi theo API, lý do release, refresh khi stale, thử lại cùng key và các trạng thái loading/empty/error. Giá trị khả dụng/thiếu do server tính. Link đọc và thao tác theo quyền. [UI-DESIGN](../UI-DESIGN.md)

## T06 · Tồn đầu kỳ

**Chọn fixture cách ly cho kiểm thử Sprint 4.** Tạo kho trung tâm, kho phòng ban, phân công, vật phẩm/đơn vị hoạt động, nhu cầu Approved và các trường hợp lệch đơn vị bằng dữ liệu tổng hợp. Khi cần tồn dương, fixture thiết lập nguồn vật lý và số dư khớp trong cùng giao dịch trên catalog SQL 2016 được cấp quyền, với SourceItemId riêng và kiểm tra đối soát. Harness có thể chèn bộ fixture đồng nhất trước khi application posting tồn tại. Fixture dùng TEST riêng hoặc LocalDB SQL Server 2016, có định danh rõ và thu dọn dữ liệu của chính nó.

**Tồn đầu vận hành chưa được duyệt.** Hàng mới từ nhà cung cấp đi qua Receipt khi luồng đó sẵn sàng. Hàng đã có cần phương án kiểm kê có chốt, xét duyệt và chứng từ ledger theo BR-10 hoặc một nghiệp vụ Opening Balance được duyệt riêng. Opening Balance cần người duyệt độc lập, ngày chốt, đối soát, định danh nguồn chống nhập kép và quy trình điều chỉnh. Đề xuất ưu tiên Stocktake cho hàng hiện hữu nếu lịch cho phép, với phê duyệt riêng về cách khởi tạo từ số dư chưa có. Cấm sửa trực tiếp số dư vận hành. Mọi thao tác phụ thuộc tồn thực bị chặn cho đến khi có chứng từ nguồn và đối soát.

## T07–T08 · Khóa SQL, độ bao phủ và hủy

**Hạ tầng hiện có.** `OfficeSupplyDbContext` làm đơn vị công việc thực tế, Persistence sở hữu giao dịch. Mô tả ARCHITECTURE nhắc `IUnitOfWork` nhưng repo hiện chưa có interface này. Tiếp tục các store hiện hữu. `SqlDeadlockRetry` thử lại toàn giao dịch cho SQL 1205, xóa ChangeTracker và có tối đa hai lần retry. `IdempotencyStore` dùng app lock theo người dùng/thao tác/key, lưu kết quả 7 ngày. `SqlOutboxWriter.Stage` yêu cầu transaction đang hoạt động. Counter đã có mẫu khóa hàng và dải khi thiếu bằng UPDLOCK/HOLDLOCK trên PK. [Deadlock retry](../../src/backend/OfficeSupply.Persistence/SqlDeadlockRetry.cs) · [Idempotency](../../src/backend/OfficeSupply.Persistence/Identity/IdempotencyStore.cs) · [Outbox](../../src/backend/OfficeSupply.Persistence/Outbox/SqlOutboxWriter.cs)

**Đề xuất D03.** Giữ một transaction SQL trên cùng DbContext. Dùng UPDLOCK/HOLDLOCK trên khóa và dải đích có index. SERIALIZABLE được ưu tiên khi cần ổn định tập quan hệ/phạm vi khó giới hạn, với kế hoạch thực thi và thời gian giữ khóa đo trên SQL 2016. Locks và constraints bảo vệ tính đúng khi hai người thao tác. RowVersion/ETag bảo vệ phiên bản mà client đã xem. Với balance chưa có, gọi seek theo PK đủ cả hai cột trong transaction để khóa khoảng trống rồi khởi tạo đúng một hàng nếu nghiệp vụ cần. GET không tạo hàng.

Thứ tự đề xuất cho các tác vụ có liên quan. Khóa intent idempotency → khóa kỳ nếu use case hiện hành cần, luôn trước yêu cầu → khóa Requisition → khóa RequisitionItem/dải dòng → xác minh và giữ trạng thái master/điều kiện scope cần ổn định → khóa reservation/dải phụ thuộc theo dòng → khóa StockBalance theo cặp kho/vật phẩm → ghi thay đổi, audit, outbox đã duyệt và kết quả replay → commit. Release lấy ID cha từ locator chỉ đọc rồi đọc lại dữ liệu dưới cùng thứ tự. Tác vụ chỉ có stock bỏ phần khóa nhu cầu. Lệnh nhiều dòng/cặp dùng một quy tắc sắp xếp chung và kiểm khóa thực qua hai session. Kiểm tra deactivation và đổi đơn vị phải tham gia cùng ranh giới, tránh giữ khóa master rồi lấy khóa ngược về nhu cầu. Giữ invariant vật lý và quyền trước replay. Retry lại nguyên transaction khi deadlock, không retry từng statement hoặc phát thông báo ngoài transaction.

**Độ bao phủ.** `Available = OnHand - Reserved`. `ActiveHeld = Quantity - ConsumedQuantity - ReleasedQuantity`. `OpenPurchase = Quantity - ReceivedQuantity - CancelledQuantity`. `Coverage = Fulfilled + ActiveHeld + OpenPurchase`. `Shortage = Requested - Coverage`. Reserve chỉ khi lượng dương và không vượt cả Available lẫn Shortage. Việc nhận hàng phân bổ sau này giảm OpenPurchase đồng thời tăng ActiveHeld. Chuyển giao theo yêu cầu giảm ActiveHeld đồng thời tăng Fulfilled. Tiêu dùng tại kho phòng ban không tiếp tục tính vào Fulfilled của nhu cầu. Cùng một đơn vị chỉ xuất hiện một lần trong Coverage.

**Cổng S4.5.** Guard S3.8 khóa cha khi hủy và kiểm cứng 18 migration, danh sách bảng, cùng quyền metadata. Bất kỳ migration mới nào cũng làm guard cũ từ chối hủy, kể cả migration chỉ tạo bảng số dư. Cần chuyển schema và guard đồng bộ trước khi đưa vào môi trường dùng chung. Trong lúc S4.1–S4.4 chỉ diễn tập trên catalog riêng, giữ nguyên guard hiện hành trên môi trường chung. Tại S4.5, thay bằng kiểm tra lịch sử cho tất cả dòng dưới cùng khóa demand mà Reserve dùng. Reservation đã release hết hoặc consume hết vẫn là phụ thuộc lịch sử. Nếu phân hệ mua/xuất chưa có, chỉ chấp nhận sự vắng mặt đã xác minh và tiếp tục fail-closed khi thiếu quyền, gặp schema mới hoặc chưa có truy vấn sở hữu dữ liệu. Sprints mua/xuất mở rộng guard và tham gia cùng thứ tự khóa trước khi bật ghi. [Guard S3.8](../../src/backend/OfficeSupply.Persistence/Procurement/RequisitionCancellationBoundary.cs) · [Bàn giao S3.8](SPRINT-03-08-REQUISITION-CANCELLATION.md)

| Thứ tự commit | Kết quả bắt buộc |
| --- | --- |
| Cancel giữ khóa trước và commit | Reserve chờ rồi đọc Cancelled và từ chối. Số dư, reservation, lịch sử phụ thuộc và phản hồi replay của Reserve không phát sinh. |
| Reserve giữ khóa trước và commit | Cancel chờ rồi thấy phụ thuộc lịch sử và trả xung đột BR-03. Trạng thái giữ Approved. Reserved, audit và replay khớp đúng lần Reserve thành công. |
| Reserve lỗi sau khi stage | Rollback cả reserve và tác động phụ. Cancel chỉ có thể thắng sau khi xác minh không còn phụ thuộc đã commit. |
| Release hết trước khi Cancel | Guard vẫn tìm thấy lịch sử và trả xung đột. Kiểm chứng sau khi hết hạn idempotency của lệnh giữ. |

## T09 · Sổ quyết định nghiệp vụ

Các đề xuất dưới đây cần chốt ở mini-sprint liên quan. Những dòng ghi baseline giữ hiệu lực theo tài liệu đã duyệt.

| ID | Nguồn và trạng thái | Hướng đề xuất và hệ quả | Mốc |
| --- | --- | --- | --- |
| D01 · Tồn đầu | BR-07/10. Cấm sửa tay là baseline. Vận hành mở. | Fixture ledger/balance đồng nhất cho TEST. Ưu tiên Stocktake được duyệt cho hàng hiện hữu, Receipt cho hàng mới. Opening Balance cần hợp đồng riêng nếu tiến độ đòi hỏi. | S4.1–2, S4.9 |
| D02 · Thiếu balance | DATA-SCHEMA. Hợp đồng đọc mở. | Ngữ nghĩa số dư hiệu lực bằng 0 ở cặp hợp lệ có scope, GET không tạo hàng. Danh sách chỉ trả hàng đã có theo bộ lọc đã duyệt. Giữ hàng từ 0 trả thiếu tồn. | S4.1–4 |
| D03 · Khóa | DATA-SCHEMA và S3.9. Nguyên tắc đã duyệt, thứ tự cụ thể đề xuất. | Dùng chiến lược ở trên. Chốt index, range lock, thứ tự chung và kết quả spike trước khi bật ghi. | S4.2, S4.4–7 |
| D04 · Release | API hiện chỉ nêu lý do. Mở về một phần. | Bản đầu giải phóng toàn bộ phần còn hiệu lực, bắt buộc lý do, If-Match và key. Nếu cần partial, bổ sung số lượng decimal và các ca cạnh tranh trước khi chốt API. | S4.5–6 |
| D05 · Số reservation mỗi dòng | DATA-SCHEMA chưa đặt unique theo nhu cầu/kho. Mở. | Cho nhiều lần giữ hợp lệ với ID riêng dưới khóa demand để hỗ trợ đáp ứng từng phần. Mỗi lần có audit và cùng một invariant tổng. Cùng key replay không sinh hàng thứ hai. | S4.4–7 |
| D06 · Hủy sau release | BR-03 và bàn giao S3.8. Baseline lịch sử. | Chặn hủy sau khi từng reserve, kể cả release hết. Sai nghiệp vụ đi theo giao dịch điều chỉnh, chưa có luồng tự động mở lại. | S4.5–6 |
| D07 · Vật phẩm/kho ngừng | S2.5 và API Catalog. Quy tắc hậu cần mở. | Chặn giữ mới khi kho/vật phẩm/đơn vị không hoạt động. Giữ lịch sử và cho giải phóng hợp lệ phần giữ cũ bằng quyền hiện hành. Đề xuất chặn ngừng kho có OnHand hoặc Reserved khác 0. Cần duyệt hành vi và ngoại lệ chỉnh sửa trước khi đổi master data. | S4.2–6 |
| D08 · Đơn vị cơ sở | S2.3 cho đổi đơn vị. S3.4 giữ snapshot. Chính sách kho mở. | Đề xuất khóa đổi UnitOfMeasureId của Product khi bật nghiệp vụ kho và dùng SKU mới khi thực sự đổi cơ sở. Trước khi bật cần rà PendingApproval/Approved đã lệch đơn vị, chặn giữ cho dòng lệch dưới khóa và có cách xử lý được duyệt. Giữ số lượng lịch sử. | S4.1, S4.4–5 |
| D09 · Đọc reservation | API hiện chỉ có POST reserve/release. Mở. | Đề xuất GET danh sách/chi tiết giới hạn bởi quyền consolidate và scope tương ứng, HĐ DTO gồm lượng còn giữ, trạng thái và version. Chốt route, bộ lọc, trang và visibility của bản ghi đã giải phóng trước khi làm UI. | S4.6–8 |
| D10 · MovementType và nguồn | DATA-SCHEMA chốt cột/unique. Danh mục cụ thể mở. | Dùng allowlist source/type/leg theo chứng từ vật lý, ID dòng nguồn bền vững, transfer có hai leg, đảo có liên kết nguồn. Chốt từng loại khi có luồng sở hữu. Không dùng Reserve/Release làm MovementType. | S4.1–3 |
| D11 · Lọc thiếu hàng | API và FR-05 có DTO cơ bản. Mở về bộ lọc. | Đề xuất Approved, hỗ trợ kỳ/phòng/vật phẩm, mặc định chỉ Shortage > 0 và sort ổn định theo khóa. Dòng thiếu điều kiện cần hiển thị lý do có thể xử lý theo scope. Phân nhóm supplier thuộc bước mua. | S4.7–8 |
| D12 · Outbox | BR-09 và envelope S3.2. Sự kiện/người nhận mở. | Audit cho mọi thay đổi có hiệu lực. Đề xuất cân nhắc `reservation.created` và `reservation.released` với người nhận duyệt trước, một occurrence cho mỗi commit và không sinh từ replay. Chưa cam kết mail/worker. | S4.4–6, S4.9 |

## T09 · Spike SQL Server

Chạy trên SQL Server 2016 compatibility 130 với schema của mini-sprint, fixture riêng và ít nhất hai kết nối độc lập cho ca cạnh tranh. Dùng hàng rào đồng bộ và xác minh lượt chờ khóa, tránh chỉ dựa vào timing. Đối chiếu trạng thái bền vững từ kết nối thứ ba sau commit/rollback. Dùng xUnit, WebApplicationFactory và các mẫu đã có ở DocumentNumberSqlTests, OutboxSqlTests, RequisitionDraftApiTests.Cancellation. Các spike sau đây chưa chạy trong S4.0.

| Spike | Mốc và phụ thuộc | Điều kiện đạt |
| --- | --- | --- |
| Khóa ghép, FK và CHECK | S4.1, sau D02/D10 | Migration mới và nâng từ baseline 18 trên catalog riêng. FK sai, trùng key, lượng âm và counter vượt Quantity bị SQL từ chối. Kiểm scale 3, quantity 0 theo loại hàng, immutable history. |
| Unique nguồn ledger | S4.1–2, có bảng movement | Hai lần ghi cùng source item và leg, kể cả sau khi xóa/hết hạn replay thử, chỉ có một movement. Một lần đảo cho mỗi movement gốc. Hai leg hợp lệ không xung đột. |
| Khóa hàng/dải và khởi tạo | S4.2, có PK balance | Hai kết nối vào cặp có sẵn và chưa có. Lượt hai chờ và đọc lại dữ liệu committed. Một balance duy nhất, cả hai khóa khác cặp vận hành đúng theo kế hoạch; ghi nhận hành vi trên index seek. |
| Atomic rollback ledger/balance | S4.2, có writer giao dịch thử | Tiêm lỗi sau khi flush từng pha gồm movement, balance, audit/outbox và replay. Đọc lại thấy không còn tác động của bên thất bại. Chạy lại intent hợp lệ commit đúng một lần. |
| Giữ hàng đồng thời | S4.4, sau spike khóa và D05/D08 | Tồn 10, hai yêu cầu giữ 7 trên cùng cặp cho kết quả tối đa một thành công. Hai thao tác cùng nhu cầu cũng không vượt Requested, kể cả cross-warehouse khi có thao tác tương lai. Replay không tăng Reserved. |
| Cancel và Reserve | S4.5, guard lịch sử và khóa chung | Kiểm cả hai thứ tự và rollback theo ma trận T08. Kiểm thêm đã release hết, thiếu quyền metadata và schema không được nhận diện. So hàng audit/outbox/replay. |
| Release cạnh tranh | S4.6, hợp đồng D04/D09 | Hai release cùng version hoặc release đối đầu reserve. Kiểm 412/key conflict, Reserved không âm, replay không giải phóng lặp, một lịch sử audit theo mỗi lần hiệu lực. |
| Coverage và đếm trùng | S4.7, công thức BR-04 | Ví dụ Requested 10, Fulfilled 2, ActiveHeld 3, OpenPurchase 4 thì Shortage 1. Mô phỏng nhận 2 chuyển OpenPurchase sang ActiveHeld và chuyển 1 sang Fulfilled, Shortage giữ 1. Đầu vào vượt nhu cầu bị từ chối. Chưa cần tạo bảng mua để chạy các kiểm thử công thức. |
| Deadlock và retry | S4.2 và S4.9, writer idempotent và tích hợp | Tạo deadlock 1205 có kiểm soát. Kiểm rollback, transaction chạy lại từ đầu, kết quả bền vững đúng một lần và lỗi sau khi hết retry không để side effects. Timeout và lỗi ngoài 1205 không bị coi là retry thành công. |

## T10 · Kế hoạch S4.1–S4.9 theo phụ thuộc

| Mini-sprint | Phạm vi và tiêu chí bàn giao |
| --- | --- |
| S4.1 · Schema tồn kho | Chốt quyết định schema liên quan, trạng thái migration S3.8 và hợp đồng tương thích rollout. Mapping balance, ledger, reservation và các constraints theo schema đã duyệt. Diễn tập upgrade trong catalog cách ly. |
| S4.2 · Giao dịch tồn kho | Xác minh khóa hàng/dải, khởi tạo balance, append-only, rollback và retry. Tạo fixture tồn đầu cân bằng. S4.1 là điều kiện đầu vào. |
| S4.3 · Query tồn và biến động | Sau khi có schema và đối soát S4.2, thực hiện query có phạm vi đích, paging và contract. Thử cả ba scope, giao của filter và scope, SystemAdmin không có quyền nghiệp vụ mặc định, và trường hợp không có balance. |
| S4.4 · Reserve trên môi trường cách ly | Sau khi rõ D05/D07/D08, cài giữ kho trung tâm, checks tồn/nhu cầu và audit. Kiểm cạnh tranh, replay, mismatch đơn vị. Giữ endpoint ghi tắt cho môi trường dùng chung trong lúc chờ S4.5. |
| **S4.5 · Cổng BR-03** | Sau S4.4, tích hợp guard lịch sử và cùng khóa demand cho hai hướng. Chạy spike Cancel–Reserve, kể cả rollback và release hết theo fixture lịch sử. Duy trì fail-closed cho phụ thuộc chưa xác minh. |
| S4.6 · Release và đọc reservation | Sau S4.5 và phê duyệt D04/D09/D12, kiểm giải phóng số dư, lý do, version, quyền, vòng đời và lịch sử. |
| S4.7 · Shortage | Sau S4.4–6, chốt D11. Tính từ nhu cầu đủ điều kiện và các số liệu server, đối soát scope/paging/coverage. Chốt điểm nối với mua/nhận/chuyển trước khi tích hợp các sprint đó. |
| S4.8 · Angular Inventory và Consolidation | Sau khi hợp đồng đọc, giữ, release, shortage đã chốt. Kiểm keyboard, phân quyền, dữ liệu rỗng, 409/412, retry và luồng trình duyệt thật trên TEST. |
| S4.9 · Kiểm tra tích hợp và nghiệm thu | Chạy ma trận migration, hồi quy Sprint 0–4, race/rollback, đối soát ledger/balance và smoke principal SQL quyền tối thiểu. Đối chiếu tài liệu và điều kiện nhập tồn thực trước khi đề xuất mở môi trường dùng chung. |

**Gates tiếp theo.** SEC-01 yêu cầu tài khoản runtime tối thiểu, tài khoản migration riêng và smoke dùng principal mới. Cần duyệt migration Sprint 2–3 và rollout đồng bộ schema/guard trước môi trường chung. D03, D07–D08 và ca cạnh tranh là điều kiện triển khai thao tác ghi bị ảnh hưởng. D01 vận hành, D04, D09–D12 cần phê duyệt tại mốc sử dụng. S4.5 bắt buộc trước khi bật giữ hàng hoặc bất kỳ luồng mua/xuất có thể xung đột với hủy. Mỗi phân hệ sau phải kiểm lịch sử của chính nó dưới khóa chung trước khi ghi.

**Kiểm tra đã chạy.** `git status --short` trả lỗi workspace thiếu metadata Git. Đọc tài liệu, source, snapshot, migration, test và log S3.9 qua PowerShell và `rg`. SQL `SELECT` metadata chạy trên hai catalog. SELECT dữ liệu tổng hợp TEST ban đầu lỗi khi schema identity chưa được đặt trong dấu ngoặc vuông, sau khi sửa đã trả đầy đủ số liệu. Build, test suite và spike ghi SQL chưa chạy lại trong mini-sprint chỉ đọc này. Tệp bàn giao là báo cáo này. Dừng tại S4.0.

