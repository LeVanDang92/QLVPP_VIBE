# S4.8 — Tổng hợp nhu cầu

Ngày kiểm tra 01/12/2026.

**Hoàn tất T01–T11 trên môi trường kiểm thử cách ly.**

| Hạng mục | Kết quả triển khai |
| --- | --- |
| T01–T04 | Đối chiếu OpenAPI. Bổ sung route `/purchasing/consolidation`, liên kết Tài khoản và kiểm quyền điều phối. Bảng dùng dữ liệu server, tìm và chọn theo kỳ/phòng/vật phẩm, lọc trạng thái thiếu, sắp xếp và phân trang. |
| T05–T08 | Đọc kho trung tâm và tồn theo quyền riêng. Hộp thoại giữ gửi số lượng chính xác. Lịch sử đọc bản ghi thật theo dòng và giữ cả bản ghi đã nhả. Hộp thoại nhả dùng lý do và phiên bản hiện hành. |
| T09 | Khi kết quả ghi chưa rõ, thử lại đúng khóa, nội dung và version cũ. Khi 412, cho tải lại và yêu cầu xác nhận lệnh mới. Sau thành công, đọc lại bảng, dòng, lịch sử và tồn khả dụng. Lỗi làm mới hiển thị riêng. |

## Hợp đồng đã duyệt

- `GET /api/v1/consolidations/requisition-items/{id}/reservations` cần `requisitions.consolidate All`, phân trang và sắp ngày tạo rồi ID giảm dần. DTO gồm ID bản ghi, ID dòng, kho, lượng gốc/đã tiêu thụ/đã nhả/còn giữ, thời điểm UTC và rowversion base64. Nhả toàn bộ giữ nguyên bản ghi và phụ thuộc BR-03.
- `GET /api/v1/consolidations/shortages/options?kind=cycle|department|product` cần cùng quyền, tìm theo mã/tên và phân trang. Chỉ lấy tùy chọn có dòng Approved. Không cần grant quản trị phòng ban.
- Hộp thoại giữ xác định kho trung tâm từ phân loại kho hiện hành và kiểm lại ID qua bộ chọn kho theo `inventory.view` trước khi đọc số dư. Cặp hợp lệ không có bản ghi hiển thị `0.000`. Màn và thao tác nhả dùng quyền điều phối độc lập. [API](../VI/docs/API-CONTRACTS.md) · [Bảo mật](../VI/docs/SECURITY.md)
- Số lượng từ API vẫn là chuỗi. UI dùng trình chuẩn hóa decimal hiện có và so sánh BigInt theo đơn vị phần nghìn. Không tính lại thiếu hoặc khả dụng trên trình duyệt. Nếu dòng hết thiếu sau thao tác, bảng lấy lại trang còn hợp lệ và vẫn hiển thị chi tiết dòng đã chọn từ truy vấn `shortageStatus=all`.

## Kiểm tra T10–T11

- Hai ca Chromium chạy bản Angular build qua Kestrel HTTPS và SQL Server 2016 cách ly. Mẫu 27 dòng đi qua bộ lọc kỳ, phòng, vật phẩm và trang 25/2. Mẫu thiếu số dư hiển thị khả dụng 0 và khóa nút giữ. Mẫu có tồn hiển thị đúng số lượng từ API.
- Giao dịch giữ `2.375` đã commit trước khi trình duyệt nhận lỗi giả lập 503. Nút xác nhận bị khóa trong khi chờ, và thử lại cùng key trả thành công với ETag. Khi lần đọc làm mới bị lỗi, màn vẫn báo đã giữ và thao tác tải lại chỉ đọc. Kiểm nhả cần lý do, phiên bản cũ trả 412 khi có một yêu cầu khác nhả trước, và làm mới hiển thị lịch sử đã nhả. SystemAdmin thiếu grant không vào được màn hoặc API.
- Kiểm SQL sau Chromium có hai reservation còn lưu với tổng lượng gốc `3.500`, cả hai đã nhả hết, đúng hai audit giữ và hai audit nhả, bốn idempotency records. Số dư OnHand 10, Reserved 0, ledger vẫn có đúng bút toán nhập fixture và yêu cầu vẫn Approved.
- Lượt thử thực ban đầu phát hiện form dùng sai sự kiện submit, gây tải lại trang trước POST. Đã chuyển sang mẫu xử lý form hiện có và chạy lại thành công. Ca API ban đầu cũng phát hiện EF chưa dịch được sắp xếp trên DTO bộ lọc. Đã chuyển sắp xếp sang projection SQL trước bước ánh xạ DTO.
- `dotnet restore --locked-mode`, build `-warnaserror`, format và kiểm snapshot EF đạt. Backend **312/312**, gồm 125 Domain, 59 Application, 6 Architecture và 122 API Integration. Ca SQL/API mới xác minh thứ tự/phân trang lịch sử, version hiện hành, tùy chọn theo nhu cầu, hai đường dẫn GET trong OpenAPI và thu hồi quyền.
- `npm ci`, Angular build, lint và Prettier đạt. **30/30 Vitest, 37/37 Playwright hồi quy và 2/2 Playwright qua API thật**. Ca hồi quy kiểm riêng thông báo 409 thiếu tồn, vượt nhu cầu và xóa dữ liệu khi mất quyền. NuGet audit và npm audit báo 0 lỗ hổng. npm ci báo bốn install script chưa có allow-list.

## Tệp chính

- [Angular feature](../../src/frontend/office-supply-web/src/app/features/purchasing/consolidation), [route](../../src/frontend/office-supply-web/src/app/app.routes.ts) và [điều hướng tài khoản](../../src/frontend/office-supply-web/src/app/features/auth/account.ts). Dùng Angular Material, bộ chọn hiện có, xác thực cookie và CSRF, formatter thập phân và thời gian Việt Nam, typed client HTTP và hạ tầng idempotency theo intent.
- [Projection SQL](../../src/backend/OfficeSupply.Persistence/Procurement/ShortageQueries.Workspace.cs), [controller](../../src/backend/OfficeSupply.Api/Controllers/Procurement/ShortagesController.cs), [hợp đồng đọc](../../src/backend/OfficeSupply.Contracts/Procurement/ConsolidationReadContracts.cs) và [kiểm thử SQL/API](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.Workspace.cs). Dùng bảng và index hiện có, không sinh migration.
- [Chromium suite](../../src/frontend/office-supply-web/live-e2e/consolidation.spec.ts), [harness LocalDB](../../src/frontend/office-supply-web/live-e2e/Invoke-ConsolidationLive.ps1) và [kiểm thử trạng thái lỗi](../../src/frontend/office-supply-web/e2e/consolidation.spec.ts). Harness dùng trang Angular đã build và API publish cục bộ ở `.local/s48-http` qua HTTPS, tạo catalog mới riêng cho mỗi lượt.

## Bàn giao S4.9

- Tiếp tục đối soát nghiệp vụ và chạy hồi quy trên schema 21 migrations với principal kiểm thử được cấp đúng quyền. SEC-01 và điều kiện phát hành IIS vẫn nằm ở bước nghiệm thu dùng chung.
- Workspace dùng API thực để làm mới sau ghi. Dữ liệu OpenPurchase và Fulfilled của schema Sprint 4 vẫn theo giới hạn S4.7. Việc mở các luồng mua và hoàn thành cần tích hợp nguồn nghiệp vụ tương ứng trong các sprint sau.
- Lịch sử cung cấp bản ghi hiện hành với lượng đã nhả tích lũy và ngày tạo theo D09. Thời điểm hoặc mục lịch sử của từng lần nhả cần hợp đồng riêng nếu được yêu cầu.
- S4.8 không cần migration và chưa triển khai IIS.
