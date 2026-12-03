# S5.11 — Nghiệm thu tích hợp báo giá và mua hàng

Ngày kiểm tra 03/12/2026.

- **Sprint 5 — BLOCKED.** Đã bổ sung lệnh sinh Angular client từ OpenAPI. Còn lệch hợp đồng về sự hiện diện của trường giá khi phản hồi được lọc theo quyền. Các kết quả runtime bên dưới áp dụng cho các adapter hiện hành.
- **Sprint 6 — CONDITIONALLY READY.** Có thể bắt đầu rà soát thiết kế nhận hàng. Cần đóng cổng nghiệm thu Sprint 5, duyệt hành vi nhận từng phần và chứng minh giao dịch nhập kho trước khi bật luồng ghi.
- Phạm vi gồm source, migration, test và metadata SQL. Fixture có ghi dữ liệu dùng các catalog cách ly. Kiểm tra `VPP_VIBE_DB` giới hạn ở metadata với cấu hình IIS. S5.11 không ghi vào database này và không triển khai IIS.

## Đối chiếu S5.0–S5.10

| Mini-sprint | Quyết định và bằng chứng được rà soát |
| --- | --- |
| [S5.0](SPRINT-05-READINESS.md) | Các quyết định D01–D16 được đọc cùng các phê duyệt ở những mini-sprint kế tiếp. Chủ trương phân quyền, khóa SQL và giữ lịch sử được kiểm tra lại trong source và test. |
| [S5.1](SPRINT-05-01-QUOTATION-DRAFT.md) | Nháp VND có thể chưa có dòng, số `QTN-YYYYMM-…` cấp lúc tạo theo tháng Việt Nam. Item được nhận diện theo vật phẩm. Đơn vị trên dòng được giữ làm tham chiếu lịch sử. |
| [S5.2](SPRINT-05-02-QUOTATION-LIFECYCLE.md) | Draft → Submitted → Accepted/Rejected và Draft → Cancelled. Kiểm hạn hết ngày Việt Nam và danh mục ở Submit/Accept. Reject/Cancel có lý do bắt buộc. Accept ghi trạng thái và audit độc lập với kỳ giá. |
| [S5.3](SPRINT-05-03-SUPPLIER-PRICE-HISTORY.md) | Khoảng giá `[EffectiveFrom, EffectiveTo)`, khóa theo nhà cung cấp, vật phẩm và VND. Cho lập lịch tương lai và kiểm tra nguồn báo giá theo quyền bổ sung. Giá đầu tiên hoặc kỳ mới cùng giá chỉ ghi audit. BR-09 chốt người nhận lúc phát sinh, payload không chứa đơn giá. |
| [S5.4](SPRINT-05-04-QUOTATION-PRICE-UI.md) | Màn nháp, vòng đời và lịch sử giá. Adapter Angular cung cấp bộ lọc as-of, hiển thị quyền hiện hành và xử lý xung đột. |
| [S5.5](SPRINT-05-05-PURCHASE-ORDER-FOUNDATION.md) | Kho trung tâm đang hoạt động, số lượng `decimal(18,3)`, giá `decimal(19,4)`, VND. Làm tròn từng dòng đến đồng theo AwayFromZero rồi cộng. Giữ giá và nguồn đã chốt trong lịch sử. |
| [S5.6](SPRINT-05-06-PURCHASE-DRAFTS.md) | Số PO cấp ở Draft theo ngày Việt Nam. Draft phân bổ đủ nhưng chưa tính vào coverage. Mua lần đầu cần báo giá Accepted hợp lệ theo cặp NCC–vật phẩm. Dấu `OrderedAt` và nguồn báo giá vẫn có giá trị khi PO sau đó bị hủy. |
| [S5.7](SPRINT-05-07-PURCHASE-CONFIRMATION.md) | Confirm kiểm lại giá, nguồn, đơn vị và phần nhu cầu còn thiếu dưới khóa. `PO_PRICE_PREVIEW_CHANGED` yêu cầu sửa nháp khi giá hoặc nguồn đổi. Confirm chỉ kích hoạt phần mua đã phân bổ. |
| [S5.8](SPRINT-05-08-PURCHASE-CANCELLATION.md) | Hủy Draft bảo toàn phân bổ và counter 0. Hủy Confirmed giữ dấu lịch sử và tăng CancelledQuantity bằng lượng còn mở. BR-03 tiếp tục chặn hủy yêu cầu khi đã từng xác nhận PO. Guard chặn khi có dấu nhận hàng hoặc schema chưa được xác minh. |
| [S5.9](SPRINT-05-09-PURCHASE-ORDER-UI.md) | Workspace nhóm theo NCC, lưu từng nhóm, sửa theo phiên bản, xử lý retry, stale và phạm vi kho Assigned. |
| [S5.10](SPRINT-05-10-VENDOR-EXPORT.md) | CSV theo một PO có OrderedAt và trạng thái đủ điều kiện. Cần `purchase-orders.view All`, `purchase-orders.manage All` và `prices.view All`. Dùng giá PO đã chốt, mã đơn vị trên nhu cầu và mã/tên hiện hành của NCC/vật phẩm. |

## Kiến trúc và SQL Server

- Sáu project và chuỗi tham chiếu được kiểm bằng 6 architecture tests. Controller chịu trách nhiệm HTTP, header và phép chiếu. Quy tắc thuộc Domain/Application. Store theo tính năng ở Persistence sở hữu biên transaction và chia sẻ `OfficeSupplyDbContext` trong thao tác ghi. Audit, idempotency và outbox dùng cùng transaction với nghiệp vụ ở các đường ghi được kiểm tra. Kiểm tra thuộc mô hình và các luồng Sprint 5, chưa phải chứng nhận kiến trúc của mọi tích hợp tương lai.
- SQL Server 2016 LocalDB `13.0.4001.0`, compatibility 130. Cài mới 0 → 25 và nâng cấp từ `20261201061816_AddStockReservations` đến `20261202014004_AddPurchaseAllocations` đều thành công. Chạy lại script nâng cấp idempotent thành công. Bản ghi mẫu identity, phòng ban, NCC, vật phẩm, yêu cầu, giữ hàng, số dư và ledger đối chiếu trước/sau giữ nguyên ID, giá trị và RowVersion đã chọn.
- Cả hai catalog có đúng 25 ID migration theo source và 10 CHECK đang bật và trusted trên sáu bảng Sprint 5. Kiểm SQL cho thấy số lượng ba chữ số lẻ, giá bốn chữ số lẻ, ngày nghiệp vụ `date`, thời điểm `datetimeoffset`, RowVersion ở header và dòng, FK allocation `NO_ACTION`, index unique cho cặp dòng PO và dòng nhu cầu, index đọc theo nhu cầu. EF báo model khớp snapshot. Chưa có bảng nhận hàng.
- Đọc metadata `VPP_VIBE_DB` bằng principal cấu hình IIS thấy SQL Server 2016 `13.0.1742.0`, compatibility 130 và 25 migration. Principal hiện tại có SELECT/INSERT ledger và đọc metadata schema, không có UPDATE/DELETE/ALTER ledger, sysadmin hay db_owner. Kết quả SEC-01 áp dụng cho principal vừa đo. Phát hành dùng chung còn cần nghiệm thu vận hành riêng.

## Toàn vẹn, khóa và rollback

- Truy vấn đối chiếu độc lập đặt tại [reconcile-purchasing.sql](../../src/frontend/office-supply-web/live-e2e/reconcile-purchasing.sql) và [reconcile-inventory.sql](../../src/frontend/office-supply-web/live-e2e/reconcile-inventory.sql). Truy vấn giá phát hiện khoảng giao nhau theo khóa. Truy vấn allocation kiểm counter, trùng cặp, vật phẩm, trạng thái và đủ lượng theo dòng. `ActiveHeld` và `OpenPurchase` được tổng hợp riêng theo nhu cầu trước khi nối kết quả. `Fulfilled` bằng 0 trong phạm vi Sprint 5. Truy vấn kho đối chiếu tổng delta ledger với OnHand và lượng giữ còn lại với Reserved.
- Khóa thao tác ghi theo intent, lấy requisition root theo thứ tự nhất quán trước PO hiện có, đọc lại phân bổ rồi khóa nguồn và khóa giá theo thứ tự. Luồng giữ hàng dùng chung requisition lock trước số dư. SQL thực tế dùng Index Seek trên `IX_PurchaseAllocations_RequisitionItemId_PurchaseOrderItemId`, `UX_SupplierProductPrices_KeyDate` và index reservation theo nhu cầu. Test có khóa trên khóa giá hiện hữu lẫn khóa còn trống.

| Nhóm ca SQL thật | Kết quả bộ hồi quy |
| --- | --- |
| Submit–Edit, Accept–Reject, Submit–Cancel báo giá | Có test hai thứ tự, kiểm trạng thái, phiên bản, audit và replay. Accept kết hợp tạo giá nguyên tử không áp dụng theo chính sách đã duyệt. |
| Hai lượt tạo giá đầu tiên, hai lượt thay giá, khóa giá độc lập | Có test đợi khóa, xung đột đúng, kỳ giá đã commit và replay. Ca khóa độc lập kiểm hai thao tác hợp lệ cùng commit. |
| Giữ hàng–Confirm, Confirm–Confirm, hủy yêu cầu–Confirm, thay giá–Confirm | Có test nhiều kết nối, cùng nhu cầu và nhiều nhu cầu, hai thứ tự theo từng cặp có thể đảo. Hai PO trong giới hạn cùng commit. Ca mua lần đầu cạnh tranh còn kiểm khóa giá dù nhu cầu và báo giá độc lập. |
| Edit–Confirm/Cancel, Confirm–Cancel, Cancel–Reserve, Cancel–Confirm PO khác | Có kiểm version thua, số lượng và lịch sử sau commit. Kiểm cùng key chỉ có một hiệu ứng và key khác bị từ chối khi trạng thái hoặc phiên bản đã đổi. |
| Deadlock và rollback | Test tạo deadlock SQL thật rồi thử lại, kiểm một lần commit. Kiểm lỗi cập nhật allocation, audit, idempotency, flush trước commit và hoàn nguyên mốc giá, outbox. Giới hạn thử lại đã đọc trong source. Chưa có kết quả ca cưỡng bức hết toàn bộ lượt thử trên PO. |

## Phân quyền, hợp đồng API và CSV

- Test API kiểm quyền All/Assigned, người dùng không đủ quyền kể cả SystemAdmin, thu hồi quyền/phiên, CSRF, request overposting, ETag lỗi hoặc cũ và replay dưới quyền hiện hành. Kiểm phép chiếu DTO, dữ liệu gắn với báo giá, nhật ký được phép xem và payload BR-09. Quyết định giá còn xác minh riêng quyền đọc khi tạo kỳ giá từ nguồn quote để tránh suy ra giá ẩn. PO/Quotation ghi audit. Ma trận sự kiện PO chưa được duyệt.
- Test xuất CSV kiểm dữ liệu nhà cung cấp của đơn, BOM, Content-Type/Disposition, số lượng chính xác, làm tròn, tên tệp, escaping và formula injection, giới hạn bản ghi/dung lượng, lỗi trạng thái và các thứ tự export–cancel. Test kiểm dữ liệu nội bộ của allocation và giá bị chặn đúng quyền. OpenAPI runtime đã trả thông tin write header và phản hồi CSV dạng binary.
- Hợp đồng API và quy tắc dự án yêu cầu client Angular có thể tái sinh. Lệnh `npm run api:generate` dùng phiên bản `ng-openapi` đã khóa và sinh service/model từ OpenAPI 3.2. Các thao tác ghi nhận header đặc thù qua request options. [Hướng dẫn](../../README.md#generate-the-angular-api-client) · [Hợp đồng API](../API-CONTRACTS.md)
- Kiểm tra lệnh mới từ HTTPS localhost và file OpenAPI thu được cùng 27 đường dẫn và SHA-256 khớp từng file. Lần tái sinh loại bỏ file mẫu đã cũ. Đầu vào không hợp lệ báo lỗi và giữ kết quả lần thành công trước. TypeScript kiểm tra được kiểu số lượng, ngày nghiệp vụ, `HttpHeaders`, ETag và phản hồi CSV dạng `Blob`.
- **Chặn nghiệm thu hợp đồng client.** OpenAPI liệt kê `unitPrice` trong `required` ở `PurchaseOrderItemResponse`, `QuotationItemResponse` và `SupplierPriceResponse`. API thực tế bỏ trường này khi tài khoản thiếu quyền xem giá. Client sinh theo tài liệu sẽ mô tả thuộc tính có mặt dù có thể nhận phản hồi thiếu thuộc tính. Cần sửa metadata OpenAPI cho các trường bị lược bỏ và kiểm bằng contract test trước khi chuyển các màn hình sang client được sinh.

## Luồng trình duyệt và dữ liệu đã commit

- Playwright đăng nhập, tạo và gửi yêu cầu 9.000, rồi duyệt bằng tài khoản quản lý. Giữ 0.125 làm lượng thiếu còn 8.875. Sau khi nhả, người mua tạo, gửi và chấp nhận báo giá qua UI, kiểm kỳ giá hiệu lực có sẵn vẫn giữ nguyên.
- Người mua gộp nhu cầu của hai phòng ban, chọn NCC, tạo và sửa PO. Xác nhận làm dòng nhu cầu mới có OpenPurchase 1.234 và Shortage 7.766. Tải CSV qua nút ở chi tiết, kiểm BOM, lượng gộp 2.235, giá chốt 100.0001 và tiền VND 224. Hủy đơn đưa OpenPurchase về 0.000 và Shortage về 9.000. Xuất từ trang cũ sau hủy trả 409.
- Test thực kiểm retry khi mất phản hồi, ETag cũ, giữ hàng cạnh tranh, giá hiệu lực đổi, lỗi một nhóm NCC, refresh thất bại và scope kho bị thu hồi. SQL độc lập báo 0 vi phạm khi PO có OpenPurchase dương và sau khi hủy. SQL cuối xác nhận giữ lịch sử PO, lượng còn mở đã đóng, OnHand 25, Reserved 0 và một bút toán gốc.
- Ca báo giá và lịch sử giá qua trình duyệt cũng đạt. SQL xác nhận báo giá Accepted, đúng số lượng và đơn giá, hai khoảng hiệu lực đúng và đúng một sự kiện đổi giá. Kho và PO giữ nguyên trong ca này.

## Kiểm tra đã chạy

| Lệnh | Kết quả |
| --- | --- |
| `dotnet --info`, `node --version`, `npm --version`, `git --version` | Exit 0. SDK .NET 11.0.100, Node 24.22.3, npm 11.19.1, Git 2.30.0. |
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode` | Exit 0. |
| `dotnet build OfficeSupplyManagement.slnx --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false -warnaserror` | Lần cuối exit 0, 0 warning, 0 error. |
| `dotnet tool run dotnet-ef migrations has-pending-model-changes … --no-build`, `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` | Exit 0. Model không có thay đổi chờ migration. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | Lần cuối exit 0. 443 đạt gồm 144 Domain, 72 Application, 6 Architecture, 221 API/SQL. 0 lỗi, 0 bỏ qua. Tăng một ca SQL so với baseline 442. |
| `dotnet test --project tests/OfficeSupply.Api.IntegrationTests --no-build --filter-class '*StockReservationSqlTests'` | Exit 0. 42 đạt trên catalog SQL 2016 cài đủ 25 migration, 0 lỗi, 0 bỏ qua. |
| `dotnet tool run dotnet-ef migrations script … --idempotent` và `sqlcmd -E -I -b -f 65001 -i …` | Exit 0 cho clean, upgrade và replay trên hai catalog cách ly. |
| `dotnet package list --project OfficeSupplyManagement.slnx --include-transitive --vulnerable --no-restore` | Exit 0. Nguồn NuGet không báo gói có lỗ hổng ở 10 project. |
| `npm ci`, `npm run build`, `npm audit --audit-level=high` | Exit 0. Build ra bundle production, npm báo 0 lỗ hổng. npm cảnh báo bốn install script chưa có trong allowScripts. |
| `npm run lint`, `npm run format:check`, `npm test -- --watch=false` | Exit 0 sau khi định dạng test mới. 42/42 Angular unit test. |
| `npm run e2e -- --workers=1 --timeout=90000` | Exit 0. 38/38 mocked Playwright. |
| `Invoke-PurchaseOrdersLive.ps1` | Exit 0 ở lần chạy lại. 1/1 kịch bản browser → API → SQL qua toàn bộ vòng đời. Hai đối chiếu SQL đều đạt. |
| `Invoke-QuotationPricesLive.ps1` | Lần chạy riêng cuối exit 0. 1/1 kịch bản browser → API → SQL. OpenAPI và dữ liệu đã commit được xác minh. |

## Thay đổi và giới hạn kiểm chứng

- Mở rộng fixture và Playwright hiện có để trực tiếp tạo/duyệt yêu cầu và tạo/chấp nhận báo giá. Bổ sung đối chiếu SQL giá, phân bổ và coverage. Ca SQL hủy PO với key đã hết hạn đạt, xác nhận trả 409 `INVALID_STATE` với version hiện hành, giữ một audit hủy và lượng thiếu đã khôi phục.
- Các lần chạy browser đầu hết thời gian ở trang đăng nhập hoặc tra cứu NCC. Cả hai ca đạt trong lần chạy riêng. Các kết quả dùng bộ dữ liệu kiểm thử. Kiểm tải đại diện và gửi thông báo ra ngoài chưa được thực hiện.
- Snapshot dữ liệu sau migration đã kiểm trên fixture đại diện. Repo hiện chưa có baseline Git của các file source để đối chiếu đầy đủ bằng `git diff`. Kết quả không xác nhận triển khai IIS hoặc khả năng khôi phục vận hành.

## Handoff Sprint 6

1. Duyệt phạm vi nhận hàng từng phần, quy tắc đóng PO và xử lý phần còn lại sau nhận một phần. Chốt chính sách snapshot/đổi đơn vị cơ sở và ma trận thông báo cho receipt, transfer, đóng PO. Xác minh giới hạn trên tổng từng dòng PO và từng allocation, dùng ID dòng và allocation đã ổn định.
2. Thiết kế guard receipt dựa trên dữ liệu thực gồm dấu vết nhận từng có, kể cả sau bút toán đảo. Chứng minh Receipt Posting–PO Cancellation ở cả hai thứ tự và theo nguyên tắc giữ lịch sử BR-03. Thay guard schema hiện tại khi có luồng receipt thật.
3. Một transaction ghi receipt, số đã nhận, stock balance, immutable ledger, và chuyển đúng lượng từ OpenPurchase sang ActiveHeld. Kiểm hai lượt receipt cùng nhu cầu, rollback sau mỗi flush và retry chỉ sinh một hiệu ứng audit/outbox/idempotency. Chứng minh thiếu quyền thì toàn transaction không ghi.
4. Transfer phải tiêu thụ reservation và cập nhật Fulfilled theo thiết kế đã duyệt. Tiêu thụ nội bộ phòng ban là thao tác riêng. Sau mỗi posting và reversal, đối chiếu số dư, lượng giữ, ledger và coverage theo các đẳng thức trong báo cáo.
5. Chạy test SQL và E2E receipt với SQL Server 2016 cách ly, cùng smoke bằng principal runtime đích theo SEC-01. Chốt triển khai riêng sau khi có kiểm chứng TLS, backup/restore và môi trường thực phù hợp.
