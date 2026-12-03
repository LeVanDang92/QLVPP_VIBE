# S5.3 — Lịch sử giá nhà cung cấp

## Hạng mục triển khai

| Hạng mục | Kết quả |
|---|---|
| T01–T04 · Mô hình và schema | Tạo bảng `supplier.SupplierProductPrices` với Guid v7, ba FK Restrict, `decimal(19,4)`, `char(3)`, ngày kiểu `date`, cột audit chuẩn và rowversion. Check SQL bảo vệ giá dương, mã tiền tệ và thứ tự ngày. Index duy nhất bảo vệ mốc bắt đầu theo khóa giá. |
| T05–T06 · Tra cứu và nguồn | GET hỗ trợ lịch sử và tra cứu theo ngày. `ISupplierPriceStore.FindEffectiveAsync` dùng lại trong luồng mua hàng. API kiểm tra quyền trước khi đối chiếu báo giá Accepted, NCC, vật phẩm, VND, giá, đơn vị cơ sở và hạn vào ngày ghi. |
| T07–T08 · Khóa và ghi | Thử nghiệm SQL xác nhận Index Seek và khóa cả khóa đã tồn tại lẫn khóa chưa có bản ghi. Giao dịch đóng kỳ cũ, ghi kỳ mới, audit, outbox và replay nguyên tử. Khi deadlock SQL 1205, đọc lại dữ liệu trong lần thử mới. |
| T09 · Chấp nhận báo giá | API Accept S5.2 tiếp tục hoạt động theo chính sách độc lập đã duyệt. Giá hiệu lực được tạo bằng POST riêng. |
| T10–T11 · API và thông báo | GET và POST có OpenAPI. Ghi và replay yêu cầu quyền hiện hành. Audit và outbox loại trừ đơn giá. API yêu cầu CSRF và Idempotency-Key khi ghi, kèm quyền bổ sung khi có nguồn báo giá. |
| T12–T13 · Kiểm thử và bàn giao | Kiểm thử SQL thật cho hiệu lực, bảo mật, cạnh tranh, deadlock và rollback. Tài liệu hợp đồng, schema, bảo mật và changelog có bản tiếng Anh và tiếng Việt. |

Các tệp chính gồm [mô hình giá](../../src/backend/OfficeSupply.Domain/Suppliers/SupplierProductPrice.cs), [dịch vụ ứng dụng](../../src/backend/OfficeSupply.Application/Features/SupplierPrices), [DTO](../../src/backend/OfficeSupply.Contracts/SupplierPrices), [controller](../../src/backend/OfficeSupply.Api/Controllers/Suppliers/SupplierPricesController.cs), [giao dịch ghi](../../src/backend/OfficeSupply.Persistence/Suppliers/SupplierPriceStore.cs), [tra cứu SQL](../../src/backend/OfficeSupply.Persistence/Suppliers/SupplierPriceStore.Read.cs), [migration](../../src/backend/OfficeSupply.Persistence/Migrations/20261201162220_AddSupplierProductPrices.cs), [test API](../../tests/OfficeSupply.Api.IntegrationTests/QuotationSqlTests.SupplierPrices.cs), [test cạnh tranh SQL](../../tests/OfficeSupply.Api.IntegrationTests/QuotationSqlTests.SupplierPriceConcurrency.cs) và [test domain](../../tests/OfficeSupply.Domain.Tests/SupplierProductPriceTests.cs).

## Quy tắc giá đã duyệt

- Khóa giá gồm NCC, vật phẩm và tiền tệ. S5.3 chỉ chấp nhận VND. Đơn giá dương với tối đa bốn chữ số lẻ, truyền bằng chuỗi thập phân và lưu chính xác. NCC, vật phẩm và đơn vị cơ sở phải còn hoạt động khi ghi.
- Kỳ `[EffectiveFrom, EffectiveTo)` dùng ngày Việt Nam. Giá có hiệu lực từ đầu ngày bắt đầu và hết hiệu lực vào đầu ngày kết thúc. Ghi từ hôm nay trở đi và sau mốc bắt đầu cuối cùng, gồm cả mốc lập lịch tương lai. Ngày trùng hoặc chèn chen trả xung đột.
- Giao dịch chỉ rút ngắn kỳ cuối khi kỳ đó bao phủ mốc mới. Khoảng trống lịch sử được giữ nguyên. Giữ ID, khóa, giá, nguồn và ngày bắt đầu của bản ghi cũ. Chồng kỳ trong dữ liệu đã lưu trả 409. Khi tra theo ngày không có kỳ hiệu lực, danh sách trả rỗng và lookup nội bộ trả kết quả không có giá.
- GET `/api/v1/supplier-prices` yêu cầu `prices.view All`. POST yêu cầu `prices.manage All`, CSRF, Idempotency-Key UUID và lý do đã trim tối đa 1.000 ký tự. Có `quotationItemId` cần thêm `prices.view All` và `quotations.manage All`. POST trả 201 với ETag và Location về danh sách lọc theo khóa và ngày giá. Phản hồi và replay lọc đơn giá và mã dòng báo giá theo quyền hiện hành.

## Bằng chứng SQL và giới hạn

- Migration `20261201162220_AddSupplierProductPrices` chỉ tạo bảng mới và các ràng buộc, index đi kèm. Baseline S5.2 có 22 migration và chưa có bảng giá. SQL Server 2016 LocalDB `13.0.4001.0`, compatibility 130, đã chạy thành công cài mới tới migration 23 và nâng cấp từ 22 lên 23. Chạy lại script nâng cấp thành công. Bản ghi nhà cung cấp tạo ở baseline vẫn giữ nguyên. Metadata xác nhận ba FK `NO_ACTION`, unique index khóa giá/ngày, ba CHECK và rowversion.
- Thử nghiệm với các kết nối SQL độc lập xác nhận plan Index Seek và giao dịch khác phải chờ khi ghi cùng khóa hiện có hoặc vắng. Hai khóa khác nhau cùng khoảng trống index cũng có thể chờ nhau. Hai khoảng trống riêng chạy độc lập. Kiểm thử tích hợp xác nhận hai khóa khác nhau vẫn commit thành các chuỗi giá độc lập.
- Luồng ghi lấy khóa idempotency trước, khóa báo giá cha nếu có, rồi lấy khóa khoảng giá bằng `UPDLOCK,HOLDLOCK,ROWLOCK` với index khóa giá. Đọc dữ liệu giá và nguồn dưới giao dịch. Unique index bảo vệ mốc trùng. Bất biến không chồng khoảng phụ thuộc đường ghi trong giao dịch. Tra cứu từ chối dữ liệu chồng kỳ nếu phát hiện.
- Bộ SQL quan sát lock thật, tạo deadlock có kiểm soát và xác nhận lần thử đọc được kỳ do giao dịch đối thủ commit. Các ca lỗi sau từng lần flush xác nhận cùng rollback kỳ đã đóng, bản ghi mới, audit, outbox và idempotency.

## BR-09 và bàn giao

- `supplier-price.changed` phát sinh khi giá khác kỳ trước. Giá đầu tiên hoặc kỳ có cùng đơn giá chỉ ghi audit. Sự kiện dùng ID giá mới làm occurrenceId và khử trùng theo UserId. Người nhận được chốt lúc ghi gồm tài khoản hoạt động đã đổi mật khẩu và có `prices.manage All`, cộng tài khoản hoạt động của nhân viên/phòng ban hoạt động có yêu cầu chứa vật phẩm đã gửi trong 12 tháng trước. Yêu cầu đang Draft bị loại.
- Từ S5.3, audit gửi yêu cầu lưu tập vật phẩm theo ID lần gửi. Với bản ghi cũ, hệ thống dùng audit bản nháp gần nhất trước lần gửi. Nếu thiếu cả audit và snapshot, dùng dòng hiện có cho lần gửi cuối cùng. Độ chính xác của lịch sử cũ phụ thuộc dữ liệu audit còn lưu, đặc biệt khi nhiều bản chỉnh sửa có cùng timestamp.
- Outbox lưu ở trạng thái Pending. Giá tương lai đặt `NextAttemptAt` từ đầu ngày hiệu lực tại Việt Nam. Payload chỉ gồm định danh khóa giá và ngày hiệu lực theo envelope S3.2. S5.4 có thể dùng hợp đồng này cho UI giá và xử lý thông báo theo quyền hiện hành. Việc giao thông báo thực tế thuộc luồng delivery.
- S5.5 có thể dùng `FindEffectiveAsync` cho giá xem trước. Trước khi xác nhận mua, luồng S5.6–S5.7 cần áp dụng BR-05 bắt buộc nguồn báo giá hợp lệ khi mua lần đầu, tra giá dưới khóa trong giao dịch và lưu tham chiếu `PriceId` cùng snapshot đơn giá bất biến. Sắp xếp khóa giá thống nhất trước khi xử lý nhiều dòng.

## Kết quả kiểm tra

| Kiểm tra | Kết quả |
|---|---|
| Bộ công cụ | .NET SDK 11.0.100, Node 24.22.3, npm 11.19.1, Git 2.30.0.windows.2. |
| Backend restore, build, format, EF pending-model | Đạt. Restore khóa phiên bản, build `-warnaserror` với 0 cảnh báo và 0 lỗi. Mô hình EF khớp migration 23. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 343 đạt, 0 lỗi, 0 bỏ qua. Gồm 147 API/Integration, 131 Domain, 59 Application và 6 Architecture. |
| API/SQL S5.1–S5.3 trên database nâng cấp | 25 đạt, 0 lỗi, 0 bỏ qua |
| `StockReservationSqlTests` trên database có schema S5.3 | 42 đạt, 0 lỗi, 0 bỏ qua |
| Frontend | npm ci, build, lint, Prettier đạt. Vitest 30 đạt và Playwright giả lập API 38 đạt. npm ci cảnh báo allowScripts ở bốn gói hiện có. |
| Kiểm tra phụ thuộc | NuGet và npm audit báo 0 lỗ hổng từ các nguồn đã cấu hình. |

Sau kiểm thử giá trên database cô lập đã nâng cấp, metadata xác nhận chưa có bảng PO hoặc phân bổ. Các bảng số dư, sổ biến động và giữ hàng vẫn rỗng.

## Áp dụng lên VPP_VIBE_DB

Ngày 02/12/2026, đã áp dụng riêng migration `20261201162220_AddSupplierProductPrices` lên `VPP_VIBE_DB` từ baseline 22. Bản sao lưu đầy đủ COPY_ONLY `QLVPP_VPP_VIBE_DB_PreS53_20261202-000342_72f22f07.bak` đã qua `RESTORE VERIFYONLY WITH CHECKSUM` trước khi cập nhật. Kết nối độc lập sau commit xác nhận lịch sử có 23 migration và bảng mới có rowversion, ba khóa ngoại, ba CHECK, unique index khóa giá và 0 dòng. IIS vẫn dùng bản backend cũ. Bản đó sẽ chặn hủy yêu cầu, giữ hàng và nhả hàng khi cơ sở dữ liệu ở migration 23.
