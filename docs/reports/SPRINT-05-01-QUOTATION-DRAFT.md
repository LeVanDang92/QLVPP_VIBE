# S5.1 — Nền và API nháp báo giá

Ngày kiểm tra 01/12/2026. **T01–T13 hoàn tất trên môi trường cách ly.** Phạm vi gồm aggregate Quotation, dòng báo giá, schema và bốn API Draft/read. SEC-01 vẫn là cổng cho môi trường dùng chung. [S5.0](SPRINT-05-READINESS.md)

## Quyết định áp dụng

- QTN cấp khi tạo nháp theo tháng của ngày Việt Nam tại server. Dùng counter giao dịch theo prefix/kỳ, bắt đầu từ 1 với tối thiểu sáu chữ số. Id báo giá và dòng là GUID v7. Giữ số, Id, trạng thái và thông tin tạo khi sửa.
- `ValidUntil` là ngày nghiệp vụ, nhận quá khứ ở Draft. Nháp có thể rỗng. Chỉ dùng VND, mặc định nếu bỏ currency, trim và chuẩn hóa hoa. Số lượng dương `decimal(18,3)`, đơn giá dương `decimal(19,4)`, không làm tròn dữ liệu vượt scale. Mỗi Product xuất hiện tối đa một lần.
- Tạo mới hoặc đổi sang NCC khác yêu cầu NCC đang hoạt động. Nháp hiện có được giữ nguyên NCC đã ngừng để bảo toàn tham chiếu. Dòng mới cần Product và đơn vị cơ sở đang hoạt động. Dòng giữ Id theo ProductId và lưu `UnitOfMeasureId` đã chốt. Dòng cũ ngừng hoạt động hoặc lệch đơn vị chỉ được giữ nguyên lượng/giá hoặc bỏ khỏi nháp. Thêm lại sau khi lưu xóa tạo Id mới và chốt theo đơn vị đang đủ điều kiện. Schema S5.1 chưa có nguồn nghiệp vụ tham chiếu dòng Draft. Khi thêm tham chiếu từ giá hoặc PO ở sprint sau, FK Restrict và quy tắc trạng thái phải bảo vệ lịch sử.
- GET yêu cầu `quotations.manage All`. Chi tiết chỉ có `unitPrice` nếu có `prices.view All`. POST và PUT yêu cầu cả hai quyền và CSRF. Hợp đồng giới hạn ở trường nháp được duyệt, field ngoài hợp đồng bị từ chối. [API](../API-CONTRACTS.md#quotation-drafts-s51) · [Bảo mật](../SECURITY.md)

## Thay đổi và bàn giao theo hạng mục

| Hạng mục | Phần đã hiện thực |
| --- | --- |
| T01 | Đối chiếu S5.0, nguồn Supplier/Product/Unit và hợp đồng. Các lựa chọn nháp được người dùng duyệt. Quy tắc giá/mua đầu và thao tác trạng thái thuộc giai đoạn sau. |
| T02–T04 | Domain Quotation/QuotationItem, normalize và validate nháp, quản lý collection qua aggregate, xác minh tham chiếu dưới transaction. |
| T05–T06 | Hai bảng `supplier.Quotations` và `supplier.QuotationItems`, FK Restrict, unique số và cặp quotation/product, SQL date, char(3), precision và RowVersion. Migration `20261201094456_AddQuotationDrafts` và snapshot EF. |
| T07–T09 | Tạo dùng khóa idempotency, quyền hiện hành, counter, lưu header/dòng, audit và kết quả trong một commit. PUT khóa header, xác minh ETag và Draft, hòa giải dòng, buộc parent RowVersion tiến khi sửa dòng. Lỗi sau flush rollback cả aggregate và tác động phụ. |
| T10–T11 | GET list/detail, POST create, PUT replace. List áp dụng scope trước count/page, lọc NCC/trạng thái/vật phẩm/search/hạn `[from,to)`, sắp CreatedAt giảm và Id tăng. POST trả 201 + Location/ETag, PUT trả 200 + ETag, thiếu If-Match trả 428 và stale trả 412. Replay kiểm lại quyền, key xung đột trả 409. OpenAPI công bố header theo quy ước hiện có. |
| T12 | Đạt SQL clean/upgrade, kiểm tra constraint, API/OpenAPI, cạnh tranh và rollback. Hồi quy backend và Angular đạt. |
| T13 | S5.2 tái sử dụng lock header và RowVersion, giữ mã và ID dòng, nạp lại supplier/product/unit và chính sách hết hạn đã được duyệt tại thời điểm chuyển trạng thái. Thiết kế audit/lý do, idempotency và ca cạnh tranh với PUT trong cùng transaction boundary. |

Guard `RequisitionCancellationBoundary` nhận chính xác baseline báo giá 22 cùng baseline 21. Procurement/inventory vẫn phải khớp schema đã biết và quyền đọc metadata. Cho phép migration mới chỉ bổ sung bảng Supplier từ Sprint 5.1, trong khi schema downstream không xác minh vẫn fail closed. Khi triển khai dùng chung, ghép đúng phiên bản API với migration, vì binary S4 nhận baseline 21 và sẽ fail closed trên migration 22.

### Tệp thay đổi

- [Quotation domain](../../src/backend/OfficeSupply.Domain/Suppliers), [use cases](../../src/backend/OfficeSupply.Application/Features/Quotations), [API DTO](../../src/backend/OfficeSupply.Contracts/Quotations) và [controller](../../src/backend/OfficeSupply.Api/Controllers/Suppliers/QuotationsController.cs), cùng DI và số QTN.
- [SQL store](../../src/backend/OfficeSupply.Persistence/Suppliers/QuotationStore.cs), [EF configurations](../../src/backend/OfficeSupply.Persistence/Configurations), [migration](../../src/backend/OfficeSupply.Persistence/Migrations/20261201094456_AddQuotationDrafts.cs), migration designer, model snapshot và [guard tương thích](../../src/backend/OfficeSupply.Persistence/Procurement/RequisitionCancellationBoundary.cs).
- [Kiểm thử domain](../../tests/OfficeSupply.Domain.Tests/QuotationTests.cs), [kiểm thử SQL/API](../../tests/OfficeSupply.Api.IntegrationTests/QuotationSqlTests.cs), báo cáo này và tài liệu API, schema, bảo mật và changelog Anh/Việt.

## Kiểm chứng

SQL Server 2016 LocalDB `13.0.4001.0` compatibility 130. Hai catalog cách ly cài mới 0→22 và nâng cấp 21→22. Chạy lại delta idempotent không thêm lịch sử. Bản nâng cấp giữ sản phẩm mẫu Sprint 4, một biến động và số dư `5.125`. Metadata xác nhận Quantity `18,3`, UnitPrice `19,4`, `date`, `char(3)`, hai RowVersion, hai chỉ mục unique, bốn FK NO_ACTION và ba CHECK enabled/trusted. EF báo mô hình khớp snapshot.

| Kiểm tra | Kết quả thực tế |
| --- | --- |
| `dotnet --info`, Node, npm, Git | SDK 11.0.100, Node 24.22.3, npm 11.19.1, Git 2.30.0.windows.2. |
| Locked restore, build `-warnaserror`, `dotnet format --verify-no-changes`, EF pending-model | Đạt. Build 0 cảnh báo và 0 lỗi. Lượt format đầu báo định dạng trong các tệp mới, đã sửa và xác minh lại. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 319 đạt, 0 lỗi, 0 bỏ qua. 128 Domain, 59 Application, 6 Architecture, 126 API/SQL. |
| `QuotationSqlTests` trên catalog cài mới | 4/4. Có SQL từ chối trùng số/dòng, FK và CHECK, cập nhật cạnh tranh, replay đồng thời, rollback sau flush, lệch đơn vị, quyền bị thu hồi và OpenAPI. Bốn ca cũng đạt trên catalog nâng cấp trong hồi quy solution. |
| `StockReservationSqlTests` trên catalog riêng đã có migration 22 | 42/42, gồm giữ/nhả, hủy yêu cầu, shortage và guard schema không hỗ trợ. |
| npm ci, build, lint, format, Vitest, Playwright | Các lệnh đạt. 30/30 Vitest và 38/38 Playwright dùng API giả lập. npm ci cảnh báo allowScripts cho bốn gói hiện có. |
| NuGet và npm vulnerability checks | 0 lỗ hổng được các nguồn cấu hình báo. |

Không có hạng mục S5.1 bị chặn trong môi trường kiểm thử. Xác minh runtime ít quyền và smoke trên môi trường dùng chung chưa chạy, do SEC-01 chưa đóng.

S5.1 không tạo supplier price, PO, phân bổ, thay đổi tồn hoặc outbox. Chuyển Submit/Accept/Reject/Cancel và giao diện báo giá thuộc phạm vi sau. Bản hiện tại dùng OpenAPI do ứng dụng tạo và các DTO C#, repo chưa có lệnh sinh Angular client cho các API mới. Không áp dụng migration lên `VPP_VIBE_DB` hoặc cập nhật IIS trong đợt này.

## Triển khai sau nghiệm thu

Ngày 01/12/2026, theo xác nhận của người dùng, IIS chuyển sang API S5.1 cùng migration `20261201094456_AddQuotationDrafts` trên `VPP_VIBE_DB`. Kiểm tra từ kết nối mới xác nhận 22 migration, có đủ hai bảng báo giá và bảng StockReservations. Truy vấn chỉ đọc của guard tồn kho và hủy yêu cầu nhận baseline 22. IIS trả 200 cho liveness, readiness và màn đăng nhập, đồng thời trả 401 cho route báo giá và thiếu hàng khi chưa đăng nhập. Lượt này kiểm tra HTTPS với chứng chỉ tự ký và chưa chạy nghiệp vụ xác thực trên database dùng chung.
