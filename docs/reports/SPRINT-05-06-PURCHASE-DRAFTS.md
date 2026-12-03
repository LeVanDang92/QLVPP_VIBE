# S5.6 — Phân bổ mua và bản nháp đơn mua hàng

## Hạng mục

| Hạng mục | Kết quả |
|---|---|
| T01–T03 | Chốt chính sách nháp. Thêm aggregate con PurchaseAllocation, hai FK Restrict, rowversion, CHECK ba đại lượng, unique theo dòng mua/nhu cầu và index đảo để đọc theo nhu cầu. |
| T04–T05 | Khóa các yêu cầu theo ID trước khi đọc lại nhu cầu và số lượng đang giữ. Kiểm Approved, phòng ban và danh mục còn hoạt động, vật phẩm và đơn vị khớp. Kiểm đủ lượng từng dòng và tổng đề xuất theo từng nhu cầu. |
| T06–T07 | Giải nguồn giá bằng chứng cứ mua lần đầu hoặc kỳ giá hiệu lực. Ràng buộc giá báo giá, nhà cung cấp, vật phẩm, VND, đơn vị và ngày ghi tại Việt Nam. |
| T08–T10 | Cấp số PO trong giao dịch và tạo/sửa cả aggregate. Giữ ID cho cùng vật phẩm và nhu cầu, tăng phiên bản cha cả khi chỉ sửa phân bổ. |
| T11–T12 | Bốn tuyến GET/POST/PUT theo hợp đồng, với phân trang theo phạm vi, CSRF, ETag, replay hiện hành và audit không chứa giá. |
| T13–T14 | Các ca SQL cô lập và bàn giao trước khi mở xác nhận. |

## Chính sách draft và giá

- Đơn nháp là đề xuất phân bổ đủ lượng cho từng dòng PO, không giữ nhu cầu. Nhiều nháp có thể đề xuất cùng một nhu cầu. Tổng đề xuất trong cùng một đơn không được vượt `Requested − Fulfilled − ActiveHeld − OpenPurchase`. Đọc giữ hàng và phần mua đang mở riêng theo dòng để tránh nhân bản dữ liệu. Schema S5.6 chưa có nguồn giao hàng để tính Fulfilled.
- Yêu cầu được phép hủy dù có phân bổ nháp. Khi hủy commit trước, tạo/sửa nháp bị từ chối nếu nhu cầu đã hủy. Nếu nháp commit trước, hủy vẫn thành công khi thỏa các phụ thuộc khác. Phân bổ của nháp đã lưu giữ lịch sử chờ người dùng thay thế nhu cầu. S4 tiếp tục đọc giữ hàng và thiếu hàng với OpenPurchase bằng 0 trong schema đã xác minh. Nếu xuất hiện phân bổ đã kích hoạt hay bộ đếm từ bước sau, guard chặn tính thiếu hàng và giữ/nhả hàng cho đến khi có tích hợp coverage. Hủy kiểm lịch sử phân bổ đã kích hoạt của chính yêu cầu.
- Mua lần đầu xét cặp nhà cung cấp và vật phẩm. PO đã xác nhận có `OrderedAt` và bằng chứng báo giá hợp lệ tại ngày xác nhận mới được tính, kể cả trạng thái Cancelled sau đó. Lần mua đầu gửi dòng báo giá Accepted còn hạn đến hết ngày Việt Nam. Lượng báo giá không giới hạn lượng mua. Lần sau dùng báo giá hợp lệ được chỉ định hoặc giá hiệu lực ngày tạo/sửa. `PriceId` đối chiếu nguồn đã xem, cùng nguồn báo giá khi gửi cả hai. Nếu giá hiệu lực của dòng đã lưu đổi, người dùng phải chỉ định nguồn mới. Giá lưu độc lập với bảng giá nguồn.
- Dùng nguyên tắc VND S5.5 và số thập phân chính xác. Số PO `PO-YYYYMM-000001` theo tháng Việt Nam, tối thiểu sáu chữ số. Giữ nguyên NCC, kho trung tâm và tiền tệ khi sửa. Đơn nháp có từ 1 đến 200 dòng, tối đa 1.000 phân bổ, giúp giới hạn kích thước lệnh.

## API và giao dịch

- `GET /api/v1/purchase-orders` và `GET /api/v1/purchase-orders/{id}` áp dụng `purchase-orders.view All|Assigned`. Phạm vi Assigned chỉ đọc đơn đã từng xác nhận tại kho đang hoạt động được gán, loại ghi chú và phân bổ khỏi DTO. Bộ lọc thời gian dùng ExpectedDate theo khoảng nửa mở. Giá và PriceId yêu cầu `prices.view All`. QuotationItemId yêu cầu thêm `quotations.manage All`. Backend áp phạm vi trước đếm và phân trang.
- `POST /api/v1/purchase-orders` và `PUT /api/v1/purchase-orders/{id}` yêu cầu `purchase-orders.manage All`, `prices.view All` và CSRF. Chọn nguồn báo giá cần thêm `quotations.manage All`. POST nhận UUID idempotency, trả 201 kèm Location và ETag. PUT nhận If-Match, trả 200 kèm ETag, 412 cho phiên bản cũ. Máy chủ giữ định danh, bộ đếm phân bổ và giá. Hợp đồng không nhận UnitPrice.
- Một DbContext và giao dịch Serializable giữ quyền, khóa idempotency của POST, khóa gốc nhu cầu theo thứ tự, khóa PO khi sửa, rồi đối chiếu giá và cấp số khi tạo. Mã băm sắp xếp dòng/phân bổ và chuẩn hóa số lượng. Cùng intent dùng lại kết quả sau khi kiểm quyền hiện hành. Lỗi ghi rollback cấp số, đơn, dòng, phân bổ, audit và replay.

## Migration và bàn giao

Migration `20261202014004_AddPurchaseAllocations` cài mới 0→25 và nâng cấp 24→25 trên SQL Server 2016 LocalDB `13.0.4001.0`, compatibility 130. Chạy lại delta thành công. Dữ liệu và rowversion mẫu của PO, báo giá, giá, nhu cầu và tồn kho giữ nguyên. Metadata xác nhận ba cột decimal(18,3), rowversion, hai FK NO_ACTION, một CHECK và hai index theo khóa dòng mua/nhu cầu.

Các tệp chính gồm [PurchaseAllocation](../../src/backend/OfficeSupply.Domain/Procurement/PurchaseAllocation.cs), [handler](../../src/backend/OfficeSupply.Application/Features/PurchaseOrders/PurchaseOrderHandler.cs), [controller](../../src/backend/OfficeSupply.Api/Controllers/Procurement/PurchaseOrdersController.cs), [giao dịch nháp](../../src/backend/OfficeSupply.Persistence/Procurement/PurchaseOrderDraftStore.cs), [migration](../../src/backend/OfficeSupply.Persistence/Migrations/20261202014004_AddPurchaseAllocations.cs) và [kiểm thử API](../../tests/OfficeSupply.Api.IntegrationTests/QuotationSqlTests.PurchaseDrafts.cs).

## Ghi nhận kiểm thử

| Phạm vi | Kết quả |
|---|---|
| Locked restore, build `-warnaserror`, format, EF pending model | Đạt. Build 0 lỗi, 0 cảnh báo. |
| Backend trên các database kiểm thử | 371 đạt, 0 lỗi, 0 bỏ qua. Gồm 11 ca SQL/API S5.6 trên catalog cài mới cùng ca Domain và Application mới. |
| SQL/API S5.6 trên catalog nâng cấp | 11 đạt. Bao gồm hai phiên độc lập tranh cấp số, replay, sửa phân bổ và hai thứ tự hủy–tạo nháp. Ca hủy dùng ranh giới khóa và guard của hệ thống trên SQL thật. |
| Giữ hàng, nhả hàng và thiếu hàng trên schema 25 | 42 đạt, 0 lỗi, 0 bỏ qua. Actual plan vẫn dùng Index Seek trên index giữ hàng theo nhu cầu. |
| Angular và Playwright giả lập | npm ci, build, lint và Prettier đạt. 35 Vitest và 38 Playwright đạt. npm ci báo allowScripts cho bốn gói hiện có. |
| Hồi quy trình duyệt S5.4 với API thật | 1 kịch bản đạt trên schema 25 sau khi chạy lại. Đối chiếu SQL xác nhận giá và báo giá đã ghi, các bảng PO/phân bổ và tồn kho không phát sinh hiệu ứng. |
| NuGet và npm audit | Nguồn đã cấu hình báo 0 lỗ hổng. |

- Ca API tính tiền ban đầu dùng kỳ vọng làm tròn tổng. Đã chỉnh kỳ vọng theo quy tắc làm tròn từng dòng của S5.5.
- Hồi quy schema 25 phát hiện guard truy vấn thêm phép nối RequisitionItems trong luồng thiếu hàng. Đã bỏ phép nối khỏi kiểm tra toàn cục và giữ điều kiện theo yêu cầu trong đường hủy.
- Lượt trình duyệt đầu hết hạn ở bộ chọn nhà cung cấp của S5.4. Lượt lại với catalog mới đi qua toàn bộ luồng.

S5.7 cần nối OpenPurchase vào thiếu hàng và giữ hàng, giữ đúng thứ tự khóa nhu cầu/PO/giá, kiểm chứng lại trạng thái và đơn vị, giới hạn lượng, điều kiện mua lần đầu và giá hiệu lực trước xác nhận. Cần quyết định snapshot đơn vị của PO, xử lý chênh lệch giá so với nháp và dấu xác nhận bền trước khi mở luồng ghi. S5.6 mới mở API nháp và truy vấn.

## Áp dụng lên VPP_VIBE_DB

Ngày 02/12/2026, đã áp dụng migration `20261202014004_AddPurchaseAllocations` lên `VPP_VIBE_DB` từ baseline 24. Bản sao lưu COPY_ONLY `QLVPP_VPP_VIBE_DB_PreS56_20261202-091815_7451adbb.bak` đã qua `RESTORE VERIFYONLY WITH CHECKSUM`. Kết nối độc lập sau commit xác nhận có 25 migration và bảng `procurement.PurchaseAllocations` có 0 dòng, rowversion, hai khóa ngoại Restrict, một CHECK và hai chỉ mục.

Bản S5.6 chưa triển khai lên IIS. Backend IIS hiện chỉ nhận đến migration 22. Các thao tác hủy yêu cầu, giữ hàng và nhả hàng tiếp tục bị chặn cho đến khi cập nhật backend.
