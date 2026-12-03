# S5.8 — Hủy đơn mua và giải phóng phân bổ

Ngày kiểm tra 02/12/2026. Phạm vi gồm backend, API, kiểm thử và tài liệu. S5.8 dùng migration 25 hiện có.

## Quy tắc đã duyệt

| Trạng thái ban đầu | Kết quả | Phân bổ và lịch sử |
| --- | --- | --- |
| Draft | Cancelled | Giữ dòng và ID. Hai bộ đếm giữ 0. Số lượng đang mua không đổi. Nháp đã hủy không chặn hủy yêu cầu. |
| Confirmed chưa có lịch sử nhận | Cancelled | Với mỗi phân bổ, cộng phần chưa nhận và chưa hủy vào CancelledQuantity với độ chính xác ba chữ số. Giữ OrderedAt, ID, số lượng, giá và nguồn. Đơn từng xác nhận vẫn chặn hủy yêu cầu và giữ bằng chứng mua lần đầu theo S5.6. |
| PartiallyReceived, Received, Closed hoặc Cancelled | 409 `INVALID_STATE` | Replay hợp lệ được xử lý theo ý định đã commit. |

Chỉ cần `purchase-orders.manage All` để hủy. API nhận lý do bắt buộc dài tối đa 1.000 ký tự sau trim, CSRF, If-Match và Idempotency-Key. API và replay dùng quyền hiện hành để ẩn giá và nguồn. Audit lưu lý do, trạng thái, người thao tác, correlation ID, ID từng phân bổ, bộ đếm trước và sau, cùng lượng giải phóng. Chưa có sự kiện hủy PO được duyệt cho outbox.

## Độ bao phủ và giao dịch

Giao dịch SERIALIZABLE dùng thứ tự khóa idempotency → các gốc yêu cầu theo GUID → gốc PO, theo S5.7. Sau khóa, hệ thống đọc lại phiên bản và toàn bộ tập khóa nhu cầu. Từ cùng phép tổng hợp dùng khi ghi nháp và xác nhận, hệ thống kiểm các bộ đếm, phần đang mua và lượng được giải phóng. Khi commit, truy vấn thiếu và thao tác giữ hàng thấy đơn Cancelled góp 0 vào OpenPurchase. Không ghi đè yêu cầu, nguồn giá, số dư, lượng đã giữ hoặc sổ biến động kho.

| Hạng mục | Kết quả triển khai |
| --- | --- |
| T01–T05 | Hủy Draft và Confirmed, chặn khi có dấu vết nhận hoặc schema chưa được xác minh, giải phóng phân bổ còn mở của Confirmed. |
| T06–T08 | Giữ phép tính duy nhất của S5.7, tiếp tục áp dụng BR-03 và dùng chung ranh giới khóa với xác nhận, sửa nháp, giữ hàng và hủy yêu cầu. |
| T09–T11 | Hủy, bộ đếm, audit và phản hồi idempotency commit hoặc rollback cùng nhau. Hợp đồng HTTP và OpenAPI kiểm quyền, CSRF và phiên bản. |

S5.8 kiểm đúng schema migration 25 đã biết và những đối tượng trong schema procurement và inventory. Khi có đối tượng lạ hoặc thiếu quyền metadata, API trả 409 `PO_DOWNSTREAM_BLOCKED`. Bộ đếm ReceivedQuantity khác 0 cũng chặn hủy. Sprint 6 phải kiểm tra lịch sử nhận có thẩm quyền, kể cả receipt chưa phân bổ và lịch sử còn lại sau đảo, đồng thời dùng chung khóa với hủy PO trước khi bật luồng nhận hàng.

## T12–T13 · Kiểm thử

| Hạng mục | Kết quả |
| --- | --- |
| Hủy PO cô lập | 29/29 trên SQL Server 2016, compatibility 130, catalog nâng từ schema S5.5. |
| Hồi quy backend | 424/424, 0 lỗi, 0 bỏ qua. Restore locked, build với warn-as-error, kiểm định dạng và kiểm EF đều đạt. EF xác nhận model khớp migration cuối. |
| Giữ, nhả và đọc thiếu hàng | 42/42 trên catalog mới đã áp dụng migration 25. |
| Angular | npm ci, production build mặc định, ESLint và Prettier đạt. Vitest 35/35, Playwright với API giả lập 38/38. |
| Phụ thuộc | NuGet và npm audit không báo lỗ hổng từ nguồn đã kiểm. |

Các ca tranh chấp dùng kết nối SQL và DbContext riêng. Bộ kiểm chứng thấy phiên thứ hai thực sự chờ khóa trong `sys.dm_exec_requests` trước khi giải phóng giao dịch đầu. Đã thử cả hai thứ tự với xác nhận, sửa nháp, giữ hàng, xác nhận một PO khác cùng nhu cầu, kiểm hủy yêu cầu và đọc thiếu. Cùng khóa idempotency trả kết quả ban đầu. Khóa khác với phiên bản cũ bị từ chối. Nhiều gốc nhu cầu cùng tham gia một giao dịch và lượng giữ, đang mua, thiếu được đối chiếu sau commit.

Chèn lỗi tại batch cập nhật phân bổ, ghi audit, ghi idempotency và sau cả hai lần flush đều giữ nguyên trạng thái, bộ đếm và độ bao phủ trước hủy. Đã tạo deadlock SQL 1205 và kiểm retry chỉ để lại một audit và một phản hồi idempotency. Bộ API xác minh header OpenAPI, CSRF, quyền All, từ chối scope Assigned và ẩn giá hoặc nguồn theo quyền hiện hành trên cả phản hồi mới lẫn replay. Kiểm thử receipt thật và rollback outbox chưa áp dụng ở giai đoạn này.

## Tệp thay đổi

- `PurchaseOrdersController`, `CancelPurchaseOrder`, `PurchaseOrderHandler` và cổng ghi PO cho hợp đồng API.
- `PurchaseOrder`, `PurchaseAllocation`, `PurchaseOrderDraftStore.Cancel.cs` và nguồn tổng hợp hiện có trong `PurchaseOrderDraftStore.Demand.cs`.
- Kiểm thử Domain và các kiểm thử hủy PO trong `QuotationSqlTests`. Hợp đồng, kiến trúc, dữ liệu, bảo mật và changelog đã đồng bộ Anh–Việt.

## Bàn giao S5.9

- Hiện thao tác hủy cho người có `purchase-orders.manage All` trên bản Draft hoặc Confirmed đã tải. Dùng hộp thoại nhập lý do bắt buộc và báo kết quả từ API.
- Gửi ETag đang xem qua If-Match. Giữ khóa idempotency và nội dung gốc khi thử lại cùng ý định. Khi nhận 412, tải lại chi tiết trước khi người dùng xác nhận ý định mới.
- Sau 200, thay chi tiết và ETag, làm mới danh sách PO và độ bao phủ. Với 409, hiển thị lý do nghiệp vụ, nhất là trạng thái đã thay đổi hoặc có phụ thuộc nhận hàng. Luôn áp dụng trường giá do API trả theo quyền hiện hành.

S5.8 dừng ở backend và bàn giao. Chưa triển khai lên IIS hoặc ghi vào `VPP_VIBE_DB`.
