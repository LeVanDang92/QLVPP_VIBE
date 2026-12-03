# S4.6 — Nhả giữ hàng

Ngày kiểm tra 01/12/2026.

**Hoàn tất T01–T10 trên SQL Server 2016 cách ly.**

## Hạng mục triển khai

| Hạng mục | Kết quả |
| --- | --- |
| T01–T02 | Duyệt nhả toàn bộ lượng còn giữ, lý do bắt buộc tối đa 1.000 ký tự sau trim. Cho nhả lượng đã giữ khi điều kiện danh mục đã đổi hoặc ngừng. Domain giữ nguyên Quantity và ConsumedQuantity. |
| T03–T04 | Một giao dịch Serializable khóa yêu cầu, đọc lại dòng, khóa reservation và khóa cặp tồn theo S4.3–S4.5. Đối soát Reserved với tổng ActiveHeld trước khi cập nhật. |
| T05 | Bản ghi vẫn tồn tại khi ActiveHeld bằng 0. Cổng BR-03 tiếp tục chặn hủy theo lịch sử của mọi dòng. |
| T06–T08 | API dùng `requisitions.consolidate All`, CSRF, UUID idempotency, If-Match và ETag. Audit ghi số lượng, lý do, actor, thời gian UTC và trước/sau. Ma trận sự kiện chưa duyệt sự kiện nhả. |

## Hợp đồng và khóa

- `POST /api/v1/consolidations/reservations/{id}/release` nhận body chỉ có `reason`. Trả 200, ETag mới và ID, lượng gốc, đã tiêu thụ, đã nhả, đang giữ cùng version. Số lượng là chuỗi thập phân có ba chữ số lẻ. Thiếu If-Match trả 428. Version cũ với lệnh mới trả 412. Hết lượng giữ hoặc lệch số dư trả 409.
- Thứ tự khóa là intent → yêu cầu → dòng nhu cầu → reservation → cặp kho–vật phẩm. Lượt đọc định vị dùng Read Committed. Sau khi khóa cha, giao dịch đọc và kiểm lại ID cùng dữ liệu hiện hành. Khóa tồn dùng PK ghép đã xác minh ở S4.3. Luồng dùng retry giới hạn quanh toàn bộ giao dịch đối với SQL 1205.
- Replay kiểm quyền và sự tồn tại của tài nguyên trước khi kiểm hash gồm ID, version và lý do đã trim. Replay thành công trả bản lưu trong bảy ngày, kể cả version hoặc ActiveHeld đã đổi. Hết hạn replay, request với version cũ vẫn bị từ chối. Hai cập nhật counter, audit và kết quả replay commit cùng nhau. Giữ nguyên OnHand, sổ biến động và trạng thái yêu cầu.

## Kiểm tra T09–T10

- `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, build với `-warnaserror` và `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` đạt. Build có 0 cảnh báo, 0 lỗi. Đã sửa định dạng snapshot audit theo kết quả lượt kiểm đầu. EF `migrations has-pending-model-changes` xác nhận schema hiện có đủ cho S4.6. Không cần migration.
- `dotnet test --solution OfficeSupplyManagement.slnx --no-build` đạt **300/300** gồm 123 Domain, 59 Application, 6 Architecture và 112 API Integration. Không lỗi hoặc skip. S4.6 bổ sung 2 ca domain và 12 ca SQL/API. Catalog LocalDB SQL Server 2016 `13.0.4001.0` có 21 migration, kho seed đã hoạt động và không còn reservation fixture sau suite.
- SQL kiểm nhả `1.750` từ reservation có lượng gốc `3.125`, đã tiêu thụ `1.125` và đã nhả `0.250`, trong khi danh mục bị tắt và đơn vị cơ sở đã đổi. Kết quả ReleasedQuantity là `2.000`, ActiveHeld là 0. Kiểm version của cả reservation và balance, OnHand, ledger, lệch số dư, audit và kết quả idempotency. Kho, vật phẩm, đơn vị và phòng ban không gate việc nhả phần giữ hợp lệ đã có.
- DMV xác nhận phiên cạnh tranh chờ khóa. Cùng key chỉ một lần nhả, key khác từ cùng version cũ trả 412. Cả hai thứ tự giữ–nhả đều cho kết quả đúng. Hủy chờ nhả rồi bị chặn bởi lịch sử. Lỗi audit SQL và lỗi sau hai mốc flush đều rollback. Deadlock SQL 1205 buộc chạy lại và trả 412 nếu phiên bản khách gửi đã cũ.
- API thật kiểm tra cookie, quyền, CSRF, phiên bản, xác thực body chỉ có lý do, ID sai, replay sau khi mất quyền và ba header bắt buộc trong OpenAPI. Bản ghi nhả hết tiếp tục đọc được trong lịch sử lưu trữ và qua replay được cấp quyền.
- `npm ci`, build, lint, Prettier, 25/25 Vitest và 36/36 Playwright giả lập đạt. npm ci báo bốn install script chưa có allow-list. npm audit và kiểm tra dependency trực tiếp, gián tiếp của NuGet không báo lỗ hổng.

## Tệp chính và bàn giao

- [Domain reservation](../../src/backend/OfficeSupply.Domain/Inventory/StockReservation.cs), [domain balance](../../src/backend/OfficeSupply.Domain/Inventory/StockBalance.cs), [store release](../../src/backend/OfficeSupply.Persistence/Inventory/StockReservationStore.Release.cs), [handler và port](../../src/backend/OfficeSupply.Application/Features/Inventory), [API](../../src/backend/OfficeSupply.Api/Controllers/Inventory/StockReservationsController.cs), [DTO](../../src/backend/OfficeSupply.Contracts/Inventory) và [kiểm thử SQL](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.Release.cs) cùng [kiểm thử HTTP](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.ReleaseApi.cs). Tái sử dụng schema S4.5, khóa cha, khóa tồn, cổng metadata, idempotency và audit. Cập nhật API, bảo mật, kiến trúc và changelog tiếng Anh/Việt.
- **S4.7** dùng ActiveHeld đã giảm để tính RemainingDemand tăng theo cùng lượng nhả. Giữ công thức `Requested − Fulfilled − ActiveHeld − OpenPurchase`. OnHand giữ nguyên và Available tăng theo lượng nhả. Cần kết hợp nguồn Fulfilled và OpenPurchase khi các phân hệ tương ứng được bật.
- S4.6 giữ phạm vi nhả toàn bộ. Màn điều phối và truy vấn thiếu hàng thuộc sprint sau. SEC-01 vẫn là điều kiện phát hành dùng chung. S4.6 chưa triển khai lên IIS.
