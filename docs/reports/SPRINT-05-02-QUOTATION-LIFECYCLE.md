# S5.2 — Vòng đời báo giá

Ngày kiểm tra 01/12/2026. **T01–T12 hoàn tất trên môi trường cách ly.** Phạm vi gồm Submit, Accept, Reject và Cancel Draft, kế thừa schema 22 của S5.1 và giữ nguyên mô hình EF. [S5.0](SPRINT-05-READINESS.md) · [S5.1](SPRINT-05-01-QUOTATION-DRAFT.md)

## Quyết định đã duyệt

- Draft có thể Submit hoặc Cancel. Submitted có thể Accept hoặc Reject. Accepted, Rejected và Cancelled kết thúc vòng đời. Từ Submitted, header và dòng giữ nguyên nội dung và Id. Aggregate chỉ cho thay đổi dòng ở Draft và cung cấp bộ sưu tập chỉ đọc cho bên gọi.
- Submit và Accept yêu cầu ít nhất một dòng hợp lệ, đúng đơn vị cơ sở hiện hành, nguồn NCC/vật phẩm/đơn vị còn hoạt động và VND. Máy chủ tính ngày Việt Nam sau khi lấy khóa và xác minh danh mục. Ngày ValidUntil được bao gồm. Reject/Cancel dùng được sau hạn hoặc khi danh mục ngừng nếu trạng thái nguồn còn hợp lệ.
- Submit/Accept nhận lý do tùy chọn. Reject/Cancel cần lý do khác rỗng. Lý do được trim và giới hạn 1.000 ký tự trước khi băm intent hoặc lưu audit.
- Accept được duyệt hoạt động **độc lập với giá hiệu lực**. Audit là tác động nghiệp vụ bắt buộc. Chưa có sự kiện lifecycle được phê duyệt, nên lần này chỉ ghi audit và lưu kết quả idempotency cùng trạng thái.

## Hạng mục và nguồn thực hiện

| Hạng mục | Thay đổi |
| --- | --- |
| T01–T05 | Đối chiếu PRD/S5.0, chốt ba nhóm quyết định, thực hiện bốn chuyển trạng thái. |
| T06–T07 | Bảo vệ aggregate và dòng sau Submit; xác minh danh mục và thời hạn lại trong giao dịch Submit/Accept. [Domain](../../src/backend/OfficeSupply.Domain/Suppliers/Quotation.cs) |
| T08–T09 | Transaction SQL SERIALIZABLE lấy khóa idempotency rồi khóa header theo PK `UPDLOCK` đã dùng ở S5.1. Kiểm lại cả hai quyền trước replay, so expected RowVersion cho intent mới và tăng phiên bản khi đổi trạng thái. Cùng khóa các thao tác lifecycle theo actor, băm Id báo giá, tên hành động, version và reason đã chuẩn hóa. Ghi trạng thái, audit trước/sau, actor, UTC, correlation ID, reason và kết quả replay trong cùng commit. SQL 1205 dùng retry toàn giao dịch có giới hạn. [SQL store](../../src/backend/OfficeSupply.Persistence/Suppliers/QuotationStore.Lifecycle.cs) |
| T10 | POST `/api/v1/quotations/{id}/submit`, `/accept`, `/reject`, `/cancel`. Yêu cầu `quotations.manage All`, `prices.view All`, CSRF, If-Match và Idempotency-Key. Trả 200 và ETag khi thành công, 428 khi thiếu If-Match, 412 khi intent mới dùng phiên bản cũ, 409 khi xung đột nghiệp vụ hoặc dùng lại key cho intent khác. [Hợp đồng](../API-CONTRACTS.md#quotation-lifecycle-s52) |
| T11 | Kết quả lệnh và SQL bên dưới. |
| T12 | Bàn giao S5.3 ở cuối báo cáo. |

Các tệp thay đổi tập trung ở [Domain Supplier](../../src/backend/OfficeSupply.Domain/Suppliers), [Quotation application](../../src/backend/OfficeSupply.Application/Features/Quotations), [DTO](../../src/backend/OfficeSupply.Contracts/Quotations), [controller](../../src/backend/OfficeSupply.Api/Controllers/Suppliers/QuotationsController.cs), SQL store, [domain tests](../../tests/OfficeSupply.Domain.Tests/QuotationTests.cs), [SQL/API tests](../../tests/OfficeSupply.Api.IntegrationTests/QuotationSqlTests.Lifecycle.cs) và tài liệu API, bảo mật, changelog Anh/Việt.

## Kiểm chứng

Các ca SQL dùng LocalDB SQL Server 2016 compatibility 130 và catalog S5.1 đã nâng cấp. Hàng đợi cạnh tranh dùng hai DbContext/kết nối độc lập, giữ transaction thắng trước commit và quan sát SQL Server báo request thứ hai đang chờ khóa. Kiểm cả hai thứ tự cho Submit–Edit, Accept–Reject, Submit–Cancel. Đối chiếu trạng thái, Id và lượng dòng, phiên bản, audit và replay đã commit. Ca bị lỗi sau lần flush thứ nhất hoặc thứ hai kiểm tra không có tác động bền, rồi chạy hai intent cùng key để xác nhận chỉ một biến động nghiệp vụ được ghi.

Lượt hồi quy đầu phát hiện assertion dùng thứ tự GUID do SQL sắp để suy ra thứ tự audit trong fixture cùng timestamp. Kiểm thử đã sửa để tìm từng sự kiện theo action và xác minh độc lập actor, UTC, trạng thái trước/sau và reason.

Một lượt kiểm thử bổ sung phát hiện Cancel bỏ body trả 415 từ model binding. Hai action bắt buộc lý do đã chuyển sang xử lý thiếu body như lỗi validation 400. API tiếp tục yêu cầu kiểu nội dung phù hợp khi có body.

| Lệnh và phạm vi | Kết quả |
| --- | --- |
| `dotnet --info`, Node, npm, Git | SDK 11.0.100, Node 24.22.3, npm 11.19.1, Git 2.30.0.windows.2. |
| Locked restore, build `-warnaserror`, dotnet format, EF pending-model | Đạt. Build 0 cảnh báo và 0 lỗi. EF xác nhận mô hình khớp migration 22. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 331 đạt, 0 lỗi, 0 bỏ qua. Bao gồm 10 ca SQL/API mới cho lifecycle và 2 ca Domain mới. |
| `QuotationSqlTests` trên catalog cài mới | 14 đạt, 0 lỗi, 0 bỏ qua. Lượt cuối xác nhận body Cancel bị thiếu trả 400 và CSRF sai bị từ chối. |
| npm ci, Angular build/lint/format, Vitest, Playwright | Đạt. 30 ca Vitest và 38 ca Playwright dùng API giả lập. npm ci còn cảnh báo allowScripts ở bốn gói hiện có. |
| NuGet và npm vulnerability checks | 0 lỗ hổng được các nguồn cấu hình báo. |

SQL xác minh snapshot tồn, ledger, reservation và outbox của actor không thay đổi qua các thao tác. Bảng SupplierProductPrices chưa có trên catalog kiểm thử. Không có tác động outbox bắt buộc trong S5.2 để thử rollback. Kiểm thử audit và idempotency sau flush đã đạt.

## Bàn giao S5.3 và giới hạn

S5.3 thực hiện hạ tầng lịch sử giá độc lập. Khi chốt hợp đồng tạo giá, cần xác định điều kiện dùng dòng Accepted làm nguồn, quan hệ Supplier/Product/Currency, cách kiểm hạn và ngày hiệu lực của chính thao tác giá. Giữ báo giá Accepted bất biến. Dùng khóa hiện hữu cho báo giá khi cần đọc nhất quán và xác minh khóa range mới cho Supplier/Product/Currency trước khi ghi giá. Chỉ đóng kỳ trước và thêm kỳ mới trong cùng giao dịch. Chính sách sự kiện, người nhận và thời điểm thông báo cần duyệt riêng trước khi ghi outbox giá. Không có cổng giá hiệu lực trì hoãn Accept của S5.2.

S5.2 chưa triển khai sang IIS. Kiểm thử nền sử dụng DB cách ly. Không thêm migration hay tạo bảng giá, PO hoặc phân bổ. SEC-01 vẫn là điều kiện môi trường dùng chung. Dừng ở S5.2.
