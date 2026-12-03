# S4.9 — Nghiệm thu Inventory Core & Reservation

Ngày kiểm tra: 01/12/2026. Phạm vi: hồi quy S0–S4, kiểm tra SQL Server 2016 và Chromium qua HTTPS localhost. Dữ liệu ghi thuộc catalog kiểm thử. `VPP_VIBE_DB` chỉ được truy vấn metadata.

**Sprint 4: BLOCKED.** Cấu hình SQL runtime dùng chung không đạt SEC-01. Tài khoản hiện có thể sửa hoặc xóa dữ liệu ledger trực tiếp. **Sprint 5: CONDITIONALLY READY** cho thiết kế và triển khai cách ly sau khi thống nhất hợp đồng mua hàng. Việc tích hợp hoặc bật luồng ghi dùng chung phụ thuộc SEC-01 và các cổng toàn vẹn ở cuối báo cáo.

## Phạm vi đã kiểm tra

| Mini-sprint | Kết quả kiểm tra |
| --- | --- |
| S4.0 | Cổng BR-03 được hiện thực ở S4.5. Baseline S3 đã có trên database chính. SEC-01 và phương án tồn đầu vẫn mở. [Readiness](SPRINT-04-READINESS.md) |
| S4.1 | SQL từ chối số dư sai, khóa trùng, FK sai và cập nhật dùng phiên bản cũ. [StockBalance](SPRINT-04-01-STOCK-BALANCE.md) |
| S4.2 | Ledger chỉ có đường append/read trong ứng dụng. SQL bảo vệ khóa nguồn, tham chiếu và dấu số lượng. Quyền DB dùng chung chưa bảo vệ được lịch sử. [StockMovement](SPRINT-04-02-STOCK-MOVEMENT.md) |
| S4.3 | Harness ghi ledger và số dư trong transaction của chứng từ, kiểm tra mất projection, trùng nguồn, backdating, lỗi sau flush và deadlock. [Transaction engine](SPRINT-04-03-INVENTORY-TRANSACTION.md) |
| S4.4 | SQL/API kiểm tra scope kho, phạm vi ngày Việt Nam, phân trang và đường đọc. UI có nhãn tiếng Việt, định dạng ba chữ số thập phân và các trạng thái tải, rỗng, lỗi. [Inventory queries](SPRINT-04-04-INVENTORY-QUERIES.md) |
| S4.5–S4.6 | Giữ hàng trung tâm trong giới hạn tồn và nhu cầu đã duyệt. Nhả toàn bộ phần đang giữ, lưu lý do và giữ nguyên dòng gốc. Lịch sử còn hiệu lực với BR-03 sau khi nhả hết. [Reserve](SPRINT-04-05-STOCK-RESERVATION.md) · [Release](SPRINT-04-06-RESERVATION-RELEASE.md) |
| S4.7–S4.8 | Truy vấn độ bao phủ theo dòng, lọc thiếu trước phân trang, lịch sử đã lưu và màn Tổng hợp nhu cầu. [Shortages](SPRINT-04-07-DEMAND-SHORTAGE.md) · [Workspace](SPRINT-04-08-CONSOLIDATION.md) |

FR-05 đã có nhu cầu Approved, phần thiếu, giữ và nhả tại kho trung tâm. BR-03 kiểm soát hủy trên lịch sử giữ. BR-04 kiểm soát lượng khả dụng và phần nhu cầu đã bao phủ. BR-06 có bất biến chống số dư âm, BR-07 có nền append và chặn backdating, BR-09 có outbox giao dịch cho các sự kiện đã duyệt của yêu cầu. Nhóm thiếu theo nhà cung cấp, báo giá, PO, phân bổ mua, xuất danh sách NCC, nhập/chuyển/xuất/kiểm kê/đảo, cập nhật fulfillment và gửi thông báo thuộc các sprint sau.

## Kết quả theo hạng mục

| Hạng mục | Kết quả và bằng chứng |
| --- | --- |
| T01 · Kiến trúc | Đạt trên checkout hiện tại. Sáu dự án backend và 6 kiểm thử kiến trúc đạt. Domain giữ bất biến, Persistence sở hữu giao dịch SQL, controller chuyển hợp đồng HTTP. Đối chiếu S3.9 và quyết định S4.0–S4.8. |
| T02 · Schema và migration | Đạt. SQL Server LocalDB `13.0.4001.0`, compatibility 130. Catalog mới: 0 → 21. Catalog nâng cấp: baseline Sprint 3 có 18 migration → 21, áp dụng lại idempotent giữ 21. Warehouse đổi tên từ fixture baseline được giữ nguyên, cùng seed 6 đơn vị và 8 vai trò. Catalog nâng cấp bổ sung giữ nguyên bản nháp Sprint 3, ghi chú, lý do, vật phẩm, đơn vị và lượng `3.125`. Tất cả kết thúc tại `20261201061816_AddStockReservations`. |
| T03 · Số dư | Đạt. PK `(WarehouseId, ProductId)`, FK kho/vật phẩm `NO_ACTION`, `decimal(18,3)` và `rowversion` do SQL sinh. `OnHand >= Reserved >= 0`; Available là giá trị tính từ hai cột. Có chỉ mục ProductId cho tra cứu. |
| T04 · Ledger | Đạt về schema và đường ghi ứng dụng, bị chặn về quyền SQL dùng chung. Metadata xác nhận unique `(SourceType, SourceItemId, Leg)`, unique `ReversesMovementId` lọc NOT NULL, chỉ mục theo cặp SKU/kho/thời điểm/ID và theo ngày/kho. FK và CHECK đều enabled và trusted. Trùng nguồn bền vững bị từ chối kể cả với key replay khác. |
| T05 · Đối soát | Đạt trên fixture SQL thật. 0 sai lệch cả khi đang giữ và sau khi nhả hết. |
| T06 · Khóa SQL | Đạt trên SQL thật. `UPDLOCK/HOLDLOCK` trên PK bảo vệ cả dòng có sẵn và khoảng trống. Khử trùng và sắp kho rồi vật phẩm trước khóa nhiều cặp. Reserve/release cùng dùng thứ tự demand → reservation → stock, lấy dữ liệu hiện hành sau khóa. Hai kết nối/DbContext kiểm tra khởi tạo đúng một balance, cạnh tranh tăng/giảm, bản ghi EF cũ, backdating sau chờ khóa, nguồn trùng và rollback sau flush. SQL 1205 thử lại cả giao dịch tối đa hai lần sau lượt đầu. [Inventory SQL](../../tests/OfficeSupply.Api.IntegrationTests/InventoryTransactionSqlTests.cs) · [Transaction harness](../../tests/OfficeSupply.Api.IntegrationTests/InventoryTransactionSqlTests.Transactions.cs) |
| T07 · Giữ và nhả | Đạt. Hai phiên tranh tồn, tranh cùng demand, nhả cùng dòng và giữ đồng thời với nhả đều có ca SQL xác nhận trạng thái commit. Nhả tổng ActiveHeld giữ Quantity, bản ghi và lịch sử. Ca dữ liệu đã consumed xác minh chỉ nhả lượng còn giữ. Ca audit/idempotency thất bại xác nhận rollback. [Reserve SQL](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.cs) · [Release SQL](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.Release.cs) |
| T08 · Cancel–Reserve | Đạt. Hủy commit trước thì lần giữ đầu bị từ chối. Giữ commit trước thì hủy bị chặn. Reservation lịch sử ở dòng khác, kể cả nhả hết, vẫn chặn. Hủy và giữ cùng tuần tự hóa trên yêu cầu. Schema phụ thuộc không xác minh được kích hoạt chặn an toàn. [BR-03 SQL](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.cs) |
| T09 · Bao phủ và thiếu | Đạt. `ActiveHeld = Quantity - ConsumedQuantity - ReleasedQuantity`. `DemandCoverage = Fulfilled + Reserved + OpenPurchase` và `Shortage = Requested - DemandCoverage`. Với schema hiện tại, Fulfilled/OpenPurchase bằng 0. Aggregate giữ theo dòng trước khi join, không cộng Available vào coverage. Kiểm tra vượt Requested trước lọc trạng thái và phân trang, đọc count/page cùng một góc nhìn nhất quán. SQL test có nhiều dòng giữ, đã nhả, covered, giới hạn scale 3 và đọc cạnh tranh. Actual execution plan trên fixture dùng Index Seek `IX_StockReservations_RequisitionItemId_WarehouseId` với 1 hàng đọc và 4 logical reads tại operator. [Shortage SQL](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.Shortage.cs) · [Actual plan](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.ShortagePlan.cs) |
| T10 · Bảo mật và API | Kiểm thử SQL/API đạt cho Assigned/Department/All của `inventory.view`, `requisitions.consolidate All`, scope trước count/page, ID lồng, quyền/phân công hiện tại, CSRF và từ chối mặc định của SystemAdmin. API/Angular dùng decimal string, Problem Details và pagination. Release yêu cầu If-Match; version và ETag thay đổi sau commit. Phần cấp quyền DB xem SEC-01. [Stock API](../../tests/OfficeSupply.Api.IntegrationTests/InventoryQueryApiTests.cs) · [Release API](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.ReleaseApi.cs) |
| T11 · Tác động bền vững | Đạt hồi quy SQL. Replay kiểm tra quyền trước khi trả kết quả lưu. Cùng key/nội dung trả kết quả đã commit, khác nội dung bị 409; intent mới có phiên bản cũ bị 412. Audit và record idempotency commit cùng giữ/nhả. Chỉ submit/approve tạo outbox theo ma trận được duyệt. EventKey của các lần hợp lệ dùng occurrence ID riêng. |
| T12 · E2E | Đạt 1/1 qua Chromium, API HTTPS thật và SQL. Xác nhận tác động lưu bền sau khi trình duyệt chạy xong. |
| T13 · Hồi quy | Backend 312/312, Angular 30/30, Playwright API giả lập 37/37. Xem thêm mục lệnh kiểm tra. |
| T14 · Tài liệu | Báo cáo này và changelog Anh/Việt đã cập nhật, giữ nguyên các yêu cầu đã duyệt. |
| T15 · Sprint 5 | CONDITIONALLY READY cho nhánh cách ly. Xem cổng tích hợp bên dưới. |
| T16 · Nghiệm thu | BLOCKED vì SEC-01. |

## SQL dùng chung và các điểm còn mở

Truy vấn metadata `VPP_VIBE_DB` xác nhận SQL Server `13.0.1742.0`, compatibility 130, 21 migration, kết thúc tại `20261201061816_AddStockReservations`. Principal từ cấu hình runtime có `sysadmin=1`, `db_owner=1` và có cả SELECT, INSERT, UPDATE, DELETE hiệu lực trên `inventory.StockMovements`. Nghiệm thu không áp dụng migration, cấp lại quyền hoặc ghi dữ liệu vào catalog này.

Trên LocalDB, một principal thử với SELECT/INSERT và DENY UPDATE/DELETE cho kết quả quyền hiệu lực `1/1/0/0`. Transaction thử được rollback. Probe này chỉ xác nhận quyền trên đối tượng ledger, chưa thay thế smoke của ứng dụng với principal mới trên môi trường đích.

| Mức | Phát hiện | Hành động |
| --- | --- | --- |
| P1 · Chặn nghiệm thu | SEC-01: quyền hiệu lực của principal runtime vượt mức bảo vệ ledger đã duyệt. | Tách principal migration và runtime. Xác nhận runtime chỉ có SELECT/INSERT trên ledger qua kết nối thật và chạy smoke đọc/ghi đã duyệt bằng principal mới trước khi bật posting. [SEC-01](../SECURITY.md) |
| P2 · Cổng vận hành | D01: chưa chốt cách thiết lập số lượng tồn đầu bằng chứng từ. D08: thay đơn vị cơ sở vẫn theo danh mục hiện tại; dòng snapshot lệch bị từ chối khi giữ mới. | Duyệt quy trình tồn đầu và chính sách đổi đơn vị trước khi dùng tồn thật. Giữ nguyên lịch sử. |
| P2 · Cấu hình nghiệp vụ | Role `DepartmentManager` mặc định có Assigned cho `requisitions.approve`; quy tắc đã duyệt yêu cầu thêm Department và đúng một người hợp lệ. | Cấp scope đúng theo phòng và kiểm tra cấu hình trước bàn giao. [Kết luận S3.9](SPRINT-03-ACCEPTANCE.md) |
| P2 · Hiệu năng phát hành | SQL Server có thể khóa chung khoảng trống PK và escalation khi tải cao. Execution plan và hành vi khóa đã đo trên fixture. | Đo lại trên cardinality và đồng thời đại diện, nhất là query thiếu hàng và batch nhiều kho/vật phẩm. |
| P3 · Retry | Cache idempotency hiện giữ bảy ngày. Sau commit nhưng mất phản hồi, gửi lại cùng key và nội dung trong thời gian lưu. Sau hết hạn, key của reserve/release có thể được xử lý như intent mới trong giới hạn nghiệp vụ. | Giữ nhận diện intent qua retry, kiểm tra lịch sử nếu không chắc kết quả. Ledger vật lý có unique nguồn lâu dài. |

Không ghi nhận P0 trong phạm vi kiểm tra. Cấu hình IIS staging, benchmark dữ liệu đại diện, smoke với runtime principal mới, gửi SMTP thật và kiểm thử chứng từ tương lai chưa thực hiện.

## Chromium và đối soát SQL

Kịch bản qua HTTPS, Angular, API thật và SQL Server 2016. Buyer đăng nhập, tạo yêu cầu nháp cho kỳ mở và gửi duyệt. Quản lý đăng nhập bằng cookie riêng, nhận yêu cầu trên hàng đợi và phê duyệt. Buyer mở Tổng hợp nhu cầu, đổi kỳ/phòng/vật phẩm và phân trang. Dòng chưa có tồn khả dụng hiển thị 0 và khóa thao tác giữ; dòng mới được duyệt giữ `2.375` từ tồn `10.000` và lượng thiếu/khả dụng còn `7.625`. Sau đó nhả với lý do, giữ thêm `1.125`, và xác nhận nhả từ một phiên khác trước thao tác dùng phiên bản cũ.

Kiểm tra phản hồi thành công bằng API thật và mô phỏng thất lạc tại ranh giới trình duyệt sau khi server đã commit. Bấm lặp khi đang chờ bị chặn, retry dùng đúng key cũ. Lỗi tải lại sau mutation chỉ yêu cầu tải lại dữ liệu. API thật từ chối vượt nhu cầu và thiếu tồn bằng 409, từ chối bản phát hành cũ bằng 412, trả ETag mới cho lần nhả commit. SystemAdmin có quyền duyệt yêu cầu nhưng thiếu quyền điều phối bị 403. Khi thu hồi vai trò buyer trong fixture, lần tải lại đưa trình duyệt về đăng nhập, API trả 401 và bảng biến mất. Hai màn tồn và biến động hiển thị dữ liệu SQL thật. OpenAPI thật có 6 route GET và 2 POST, đúng header CSRF, Idempotency-Key và If-Match trên release.

SQL ở trạng thái cuối xác nhận 2 ApprovalActions, 2 outbox đúng người nhận với occurrence ID của history, 2 reservation đã nhả hết vẫn giữ nguyên tổng lượng gốc `3.500`, 4 audit thao tác (hai lý do nhả) và 4 idempotency record. Requisition giữ Approved. Tồn `10.000`, Reserved `0.000`, Available `10.000` và một biến động mở fixture `+10.000`. Giữ, replay và nhả không tăng số ledger. Đối soát từ read transaction SERIALIZABLE trả 0 sai lệch ở hai thời điểm, khi Reserved còn `2.375` và sau khi về `0.000`. Truy vấn kiểm tra tập khóa từ balance, ledger và reservation, projection thiếu, FK mồ côi, count trùng nguồn/đảo, counter sai, tổng delta và tổng ActiveHeld. Dữ liệu fixture mở bằng một delta đã commit, không cần sửa hoặc tái tạo số dư. Catalog lượt cuối là `QLVPP_S48_77ca33a993_Browser`.

Các lỗi đầu lượt chạy nằm ở setup và assertion của bộ nghiệm thu. Quản lý phải hoàn thành đổi mật khẩu lần đầu trước khi requester gửi duyệt. Sau khi thu hồi phiên, UI chuyển sang đăng nhập thay vì giữ thông báo trên màn. Đã sửa harness để xác nhận trạng thái đúng. Không phát hiện lỗi ứng dụng buộc sửa trong phạm vi S4.9. Kiểm tra bàn phím và trình đọc màn hình chuyên sâu chưa chạy.

## Lệnh và kết quả

| Lệnh hoặc nhóm lệnh | Kết quả |
| --- | --- |
| `dotnet --info`, `node --version`, `npm --version`, `git --version` | SDK 11.0.100, Node 24.22.3, npm 11.19.1, Git 2.30.0.windows.2. Working tree hiện chưa có commit nền, nên không có diff lịch sử để đối chiếu. |
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode`; `dotnet build OfficeSupplyManagement.slnx --no-restore -warnaserror` | Đạt, 0 cảnh báo/0 lỗi. |
| `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes`; `dotnet tool run dotnet-ef migrations has-pending-model-changes` | Đạt, model khớp migration. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 312 đạt, 0 lỗi, 0 skip. Domain 125, Application 59, Architecture 6, API Integration 122. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` | Kho NuGet đã cấu hình báo không có gói bị ảnh hưởng. |
| `npm ci`; `npm run build`; `npm run lint`; `npm run format:check` | Đạt. npm ghi cảnh báo allowScripts cho bốn gói. |
| `npm test -- --watch=false`; `npm run e2e -- --workers=1 --timeout=90000`; `npm audit --audit-level=high --fetch-retries=0` | Vitest 30/30, Playwright route giả lập 37/37, npm audit báo 0 lỗ hổng. |
| `Invoke-ConsolidationLive.ps1` | Kịch bản Playwright tích hợp trên SQL Server 2016 qua API HTTPS cục bộ đạt 1/1. |

Các tệp nghiệm thu thay đổi gồm [PowerShell fixture](../../src/frontend/office-supply-web/live-e2e/Invoke-ConsolidationLive.ps1), [Playwright live spec](../../src/frontend/office-supply-web/live-e2e/consolidation.spec.ts), [truy vấn đối soát](../../src/frontend/office-supply-web/live-e2e/reconcile-inventory.sql), báo cáo này và changelog [Anh](../CHANGELOG.md), [Việt](../VI/docs/CHANGELOG.md).

## Bàn giao Sprint 5

Tái sử dụng dòng nhu cầu Approved và đơn vị snapshot, aggregate RemainingDemand/Shortage, locks demand và tồn, primitives giao dịch, Supplier/Product, cấp số, audit, outbox và idempotency. Chốt dữ liệu báo giá được chấp nhận cho lần mua đầu, khoảng hiệu lực giá không giao nhau, snapshot giá/currency/số lượng/NCC trên PO, mặc định VND và quy tắc làm tròn BR-05 trước khi triển khai xác nhận PO.

1. PurchaseAllocation phải đóng góp OpenPurchase thực vào coverage. Xác nhận PO lấy cùng khóa nhu cầu, đọc lại remaining hiện tại, và có ca cạnh tranh với reserve chứng minh tổng coverage luôn trong Requested.
2. Hủy PO phải nhả phần allocation còn hiệu lực. Mở rộng BR-03 dưới cùng khóa để lịch sử mua tiếp tục chặn hủy yêu cầu. Cập nhật guard và migration đồng bộ trước khi bật luồng ghi.
3. Nhận hàng chuyển phần đã nhận từ OpenPurchase sang Reserved cùng transaction, bảo toàn coverage và tránh đếm hai lần. Luồng fulfillment sau này tiêu thụ đúng phần đã giữ và ghi trạng thái thực tế.
4. Đóng SEC-01 và chạy kiểm thử tích hợp/SQL cho các cổng trên trước môi trường dùng chung.

Không tạo bảng hay handler mua hàng trong S4.9.
