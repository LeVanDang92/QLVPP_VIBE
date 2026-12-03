# S5.7 — Xác nhận đơn mua và tích hợp độ bao phủ

Kiểm tra ngày 02/12/2026. Phạm vi gồm backend, OpenAPI và tài liệu. Công việc dừng ở S5.7.

## Chính sách đã duyệt

- Xác nhận chuyển Draft → Confirmed và ghi OrderedAt theo thời điểm UTC phía server. Hệ thống giữ số đơn, ID từng dòng và phân bổ, NCC, kho trung tâm, VND, đơn giá và nguồn giá đã kiểm. Đơn vị dùng tham chiếu đã lưu trên dòng nhu cầu và đối chiếu đơn vị cơ sở hiện hành. Quy tắc làm tròn từng dòng đến đồng tiếp tục áp dụng.
- Phân bổ phải đủ lượng đặt ở từng dòng, dùng nhu cầu Approved phù hợp và không vượt phần còn thiếu sau lượng đã giữ và lượng đang mua. Người mua thực hiện bước giữ kho trước theo quy trình. Confirm không tự giữ hàng hoặc từ chối riêng vì còn tồn khả dụng.
- Mua lần đầu xét NCC và vật phẩm. Bằng chứng là đơn đã xác nhận kèm dòng báo giá hợp lệ tại ngày đặt. Draft góp 0 vào lịch sử. Đơn từng xác nhận vẫn là bằng chứng nếu sau đó bị hủy. Báo giá Accepted được dùng đến hết ngày hiệu lực tại Việt Nam và lượng báo giá không giới hạn lượng đặt. Lần sau được dùng giá hiệu lực hoặc báo giá trực tiếp theo nguồn người mua chọn. Nếu giá hoặc nguồn hiệu lực đổi, chỉnh và lưu lại Draft trước khi xác nhận với phiên bản và khóa mới.
- Endpoint nhận yêu cầu rỗng, cần CSRF, If-Match mạnh, Idempotency-Key UUID, quyền `purchase-orders.manage All`, `prices.view All` và `quotations.manage All` khi dùng trực tiếp báo giá. Trả 200 kèm ETag mới. Replay kiểm lại quyền và trả kết quả đã commit cho ý định gốc. Audit lưu các giá trị chốt, actor và correlation ID nội bộ. API nhật ký bỏ phần sau thay đổi có giá. Chưa có sự kiện PO trong ma trận outbox.

## Độ bao phủ và khóa SQL

| Hạng mục | Kết quả triển khai |
| --- | --- |
| T01–T06 | Kiểm điều kiện và version của toàn đơn, báo giá và giá hiệu lực, chứng cứ mua lần đầu. Dùng lượng đang mua thực tế theo phân bổ. |
| T07–T11 | Gộp đề xuất theo dòng nhu cầu, đối chiếu đơn vị và giới hạn dưới khóa. Giữ, hủy yêu cầu, sửa nháp và xác nhận dùng chung ranh giới khóa nhu cầu. |
| T12–T13 | Trạng thái Confirmed kích hoạt độ bao phủ ngay khi commit, cùng audit và idempotency. Trang thiếu, giữ hàng, nháp và xác nhận dùng cùng nguồn độ bao phủ. |

Trên migration 25, OpenPurchase là tổng `Quantity − ReceivedQuantity − CancelledQuantity` của các phân bổ thuộc đơn Confirmed hoặc PartiallyReceived có OrderedAt. Draft và Cancelled có đóng góp 0. SQL cộng lượng giữ và mua theo từng dòng, dùng UNION ALL cho tổng lọc chính xác ba chữ số và tránh nhân bản giữa hai tập. Fulfilled giữ 0 đến Sprint 6. Phạm vi và tính nhất quán được kiểm trước phân trang. Đơn từng xác nhận vẫn chặn hủy yêu cầu dù lượng đang mua đã về 0. Cổng metadata chặn schema lạ hoặc thiếu quyền kiểm chứng.

Xác nhận lấy khóa idempotency và kiểm quyền, đọc khóa nhu cầu bằng các phép định vị read-committed, khóa requisition theo GUID rồi khóa PO theo PK, đọc lại version và toàn bộ khóa nhu cầu. Sau khi kiểm các phân bổ, khóa các gốc báo giá theo GUID rồi khóa theo NCC/vật phẩm/tiền tệ bằng `UPDLOCK/HOLDLOCK` trên chỉ mục giá. Thứ tự báo giá trước giá tương thích với S5.3. Khóa giá của mọi dòng, kể cả mua trực tiếp từ báo giá và khi chưa có lịch sử giá, bảo vệ truy vấn lần mua đầu. Giữ và nhả hàng lấy khóa cặp tồn sau khóa requisition. Xác nhận dùng khóa requisition cho độ bao phủ và chỉ ghi trạng thái PO. Toàn bộ giao dịch SERIALIZABLE có retry giới hạn khi SQL Server trả lỗi 1205.

## Bằng chứng SQL và phạm vi kiểm tra

- Dùng SQL Server 2016 LocalDB (13.0.4001.0, compatibility 130) và các catalog cô lập. Kiểm khóa bằng kết nối độc lập và `sys.dm_exec_requests` trước khi nhả giao dịch đi trước. Kiểm cả thứ tự giữ/xác nhận, hủy yêu cầu/xác nhận, sửa nháp/xác nhận, giá/xác nhận và đọc thiếu/xác nhận. Kiểm hai đơn cùng nhu cầu và nhiều khóa, đơn cùng khóa idempotency, khóa khác và lần mua đầu chung cặp NCC/vật phẩm.
- Actual execution plan từ `SET STATISTICS XML ON` xác nhận Index Seek trên `IX_PurchaseAllocations_RequisitionItemId_PurchaseOrderItemId` và `UX_SupplierProductPrices_KeyDate`. Kiểm thử tạo deadlock SQL 1205 xác nhận retry chỉ commit một audit và một bản ghi phản hồi. Hai điểm lỗi sau flush kiểm chứng rollback toàn đơn, audit, idempotency và độ bao phủ. API test kiểm CSRF, phiên bản, quyền hiện hành, replay và giấu giá khỏi audit quản trị.
- Luồng Accept báo giá của S5.2 độc lập với ghi giá. Xác nhận chỉ dùng báo giá đã Accepted, là trạng thái cuối. Tranh chấp thay thế giá được kiểm với API lưu kỳ giá S5.3. Rollback outbox cho PO không áp dụng vì xác nhận chưa có sự kiện đã duyệt.

| Kiểm tra T14–T15 | Kết quả |
| --- | --- |
| SDK, công cụ, restore, build, định dạng | .NET SDK 11.0.100, Node 24.22.3, npm 11.19.1, Git 2.30.0. Restore locked, build warn-as-error và dotnet format verify đều đạt. Build có 0 lỗi và 0 cảnh báo. EF không phát hiện thay đổi model. |
| Toàn bộ backend | 393/393 đạt, 0 lỗi, 0 bỏ qua. Gồm 185 integration, 142 Domain, 60 Application và 6 Architecture. |
| Nhóm PO trên catalog nâng từ S5.5 | 33/33 ca nháp và xác nhận đạt. Năm ca riêng của schema S5.5 bị bỏ qua do bộ lọc rộng trong lần chạy này và đã chạy trong bộ toàn bộ backend. |
| Tồn kho và thiếu hàng trên migration 25 | 42/42 đạt trên catalog mới. |
| Frontend | npm ci, build, lint và Prettier đều đạt. Vitest 35/35. Playwright với API giả lập 38/38. |
| Chromium qua HTTPS và SQL Server thật | 1/1 luồng tạo → trình → duyệt → giữ → nhả qua API của bản S5.7 trên migration 25. Đối soát SQL có 0 sai lệch tồn kho. |
| Phụ thuộc và hợp đồng | NuGet và npm audit không báo lỗ hổng. OpenAPI thử xác nhận ba header CSRF, If-Match và Idempotency-Key bắt buộc. |

Các lần hồi quy trước phát hiện bộ thu kế hoạch giá thiếu tham số thật, kỳ fixture ngẫu nhiên trùng và bản ghi audit có thể nằm ngoài trang đầu. Bộ kiểm tra đã chuyển sang thu SQL có kiểu tham số thật, chọn kỳ còn trống và lọc nhật ký theo correlation ID. Kết quả ở bảng là lần chạy lại sau các sửa đổi đó.

## Tệp thay đổi

- Tầng API và Application có `PurchaseOrdersController`, `ConfirmPurchaseOrder`, `PurchaseOrderHandler` và cổng lưu PO. Domain có chuyển trạng thái trong `PurchaseOrder`.
- Persistence có phần Confirm và khóa nhu cầu trong `PurchaseOrderDraftStore`, nguồn `PurchaseDemandCoverage`, `ShortageQueries`, `StockReservationStore`, `RequisitionCancellationBoundary` và phép chiếu `AuditReader`.
- Các bộ kiểm thử SQL/API của `QuotationSqlTests` và bộ thu kế hoạch SQL của Shortage. Tài liệu hợp đồng, kiến trúc, schema, bảo mật và changelog đã cập nhật ở cả hai bản ngôn ngữ.

## Bàn giao S5.8

- Giữ OrderedAt, phân bổ và giá lịch sử khi bổ sung hủy PO. Kiểm tra lịch sử nhận hàng trước khi cho hủy đơn đã xác nhận. Giải phóng lượng đang mua, ghi trạng thái và audit dưới cùng ranh giới khóa, kiểm tra retry và cập nhật Shortage sau commit.
- Khi tích hợp nhập hàng, giảm OpenPurchase và tăng ActiveHeld tương ứng trong cùng giao dịch ghi nhận receipt, với khóa nhu cầu, PO và khóa tồn tương thích. Duy trì kiểm tra phụ thuộc lịch sử cho ReceiptAllocation và các bước xuất/đảo sau này.
- S5.7 dùng migration 25 hiện có. Kiểm thử nghiệp vụ ghi dữ liệu chạy trên các catalog kiểm thử. Xem kết quả triển khai và kiểm quyền runtime bên dưới.

## Triển khai IIS ngày 02/12/2026

- Đã triển khai API Release của S5.7 và Angular production vào `E:\Codex AI\IIS_VPP`. Giữ `web.config` hiện có. Đã đối chiếu SHA-256 của DLL API, DLL Persistence và trang Angular với gói Release. Bản sao lưu ứng dụng ngay trước lần triển khai thành công nằm ở `.local/s57-iis-rollback-20261202-131102-f33c1c`.
- `VPP_VIBE_DB` có 25 migration, kết thúc tại `20261202014004_AddPurchaseAllocations`. Phiên bản SQL Server 13.0.1742.0, compatibility 130. Thay đổi SQL đợt này là cấp tài khoản runtime riêng cho IIS, vai trò và quyền đối tượng. Không có migration chờ áp dụng hoặc thay đổi dữ liệu nghiệp vụ.
- IIS dùng `qlvpp_iis_runtime` từ `appsettings.Production.json` đã giới hạn quyền đọc. Xác nhận trực tiếp trên SQL Server có phiên IIS bằng tài khoản này. Tài khoản không có vai trò sysadmin hoặc db_owner. Trên `inventory.StockMovements`, SELECT và INSERT có hiệu lực, UPDATE, DELETE và ALTER bị từ chối. Tài khoản migration giữ riêng.
- HTTPS đã trả 200 cho `/health/live`, `/health/ready` và `/login`, 204 cho `/api/v1/auth/csrf` và 401 cho POST xác nhận không đăng nhập. Không tạo đơn hoặc xác nhận đơn thật trên môi trường dùng chung. Các lần triển khai thử trước đó đã tự khôi phục khi phép smoke gặp mã HTTP hoặc ACL ngoài dự kiến.
