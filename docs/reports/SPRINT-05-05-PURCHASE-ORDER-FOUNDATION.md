# S5.5 — Nền tảng đơn mua hàng

## Hạng mục hoàn thành

| Hạng mục | Kết quả |
|---|---|
| T01 | Đối chiếu FR-05, BR-04–06, trạng thái PRD, schema, phân quyền và các bước S5.1–S5.4. Chốt tiền VND, nguồn giá và kho trung tâm theo quyết định của người dùng. |
| T02–T04 | Aggregate nội bộ tạo ở trạng thái Draft, giữ định danh Guid v7, số đơn, nhà cung cấp, kho và tiền tệ. Dòng cùng ProductId giữ ID khi thay đổi. Đủ sáu giá trị trạng thái đã duyệt. Đơn ngoài Draft từ chối thay đổi dòng. |
| T05–T06 | Kiểm số lượng và đơn giá chính xác trước khi thay đổi aggregate. Kiểm tràn số khi nhân, làm tròn hoặc cộng. Giá lưu trên dòng là giá đã chọn, kèm nguồn tùy chọn. |
| T07 | Migration 24 thêm đúng hai bảng PO, các FK Restrict, CHECK, unique index và rowversion. Hàng rào schema nhận đúng hai bảng mới ở migration 24 để tiếp tục hỗ trợ hủy yêu cầu và giữ/nhả hàng. |
| T08 | Store dùng chung DbContext cho kiểm tra tham chiếu, nạp aggregate có version và stage ghi. Hàm cập nhật dòng yêu cầu phiên bản cha và buộc cập nhật rowversion cha khi có thay đổi. Giao dịch và lệnh lưu thuộc caller. |
| T09–T10 | Kiểm thử domain, constraint, giao dịch và concurrency trên SQL Server cô lập. Hợp đồng về hành vi đặt mua và phân bổ được bàn giao cho các mini-sprint tiếp theo. |

## Quy tắc được duyệt

- VND mặc định và là tiền tệ được hỗ trợ ở S5.5. `Quantity decimal(18,3)` và `UnitPrice decimal(19,4)` phải dương và biểu diễn chính xác. Từng dòng tính `Quantity × UnitPrice`, làm tròn tới đồng bằng `MidpointRounding.AwayFromZero`, sau đó cộng. Hai dòng có thành tiền thô 1,5 đồng cho tổng 4 đồng. Kiểm biên `decimal(19,4)` cho thành tiền và tổng. Cột đơn giá lưu chính xác, thành tiền và tổng được tính khi cần.
- Nền tảng kiểm tra NCC, vật phẩm, đơn vị cơ sở và kho trung tâm đang hoạt động trước khi dùng cho nháp mới. Kho trung tâm được nhận diện theo `DepartmentId IS NULL`. Đọc PO cũ giữ tham chiếu khi danh mục ngừng hoạt động.
- `QuotationItemId` và `PriceId` đều tùy chọn. Nguồn đã chọn phải khớp nhà cung cấp, vật phẩm, tiền tệ, chính xác đơn giá và đơn vị cơ sở nếu nguồn có thông tin đơn vị. Khi có cả hai, giá hiệu lực phải trỏ về đúng dòng báo giá đó. Bảng giá nhập tay chưa có cột đơn vị lịch sử. Việc chọn giá, đối chiếu hiệu lực, trạng thái và hạn báo giá, cũng như bắt buộc báo giá khi mua lần đầu thuộc giao dịch tương lai.
- Nạp và chỉnh dòng qua `IPurchaseOrderStore` bảo toàn cùng DbContext. Store kiểm token của bản đã nạp và EF dùng token gốc cho điều kiện UPDATE. Sửa chỉ dòng vẫn buộc cha đổi phiên bản nếu nội dung thay đổi, kể cả khi thời điểm audit trùng nhau. Các lớp persistence hiện có dùng DbContext làm ranh giới unit of work. `IUnitOfWork` được nhắc trong kiến trúc nhưng chưa có giao diện trong mã nguồn.

## Schema và phạm vi

Migration `20261202011022_AddPurchaseOrderFoundation` chạy thành công trên SQL Server 2016 LocalDB `13.0.4001.0`, compatibility 130, theo hai đường cài mới 0→24 và nâng cấp 23→24. Chạy lại delta thành công. So sánh dữ liệu trước và sau xác nhận ID, trạng thái, giá, lượng, tồn và rowversion trong mẫu báo giá, kỳ giá, yêu cầu và số dư vẫn giữ nguyên. Metadata xác nhận hai rowversion, số thập phân đúng precision, business date và timestamp, sáu FK NO_ACTION, hai unique index và index (SupplierId, Status). Hai bảng phân bổ và phiếu nhận hàng nằm ngoài schema này.

SQL kiểm soát tham chiếu tồn tại, unique, trạng thái, tiền tệ và giá trị dương. Store kiểm hoạt động của danh mục và tương thích của nguồn giá. Aggregate bảo vệ nội dung ngoài Draft. Không có route PO ở S5.5.

Các tệp chính gồm [aggregate](../../src/backend/OfficeSupply.Domain/Procurement/PurchaseOrder.cs), [phép tính](../../src/backend/OfficeSupply.Domain/Procurement/PurchaseOrderMoney.cs), [port](../../src/backend/OfficeSupply.Application/Features/PurchaseOrders/IPurchaseOrderStore.cs), [SQL store](../../src/backend/OfficeSupply.Persistence/Procurement/PurchaseOrderStore.cs), [migration](../../src/backend/OfficeSupply.Persistence/Migrations/20261202011022_AddPurchaseOrderFoundation.cs), [test domain](../../tests/OfficeSupply.Domain.Tests/PurchaseOrderTests.cs) và [test SQL](../../tests/OfficeSupply.Api.IntegrationTests/PurchaseOrderSqlTests.cs).

## Kiểm tra

| Lệnh hoặc phạm vi | Kết quả |
|---|---|
| `dotnet --info`, Node, npm, Git | .NET SDK 11.0.100, Node 24.22.3, npm 11.19.1, Git 2.30.0.windows.2. |
| Locked restore, build `-warnaserror`, format, EF pending-model | Đạt. Build có 0 lỗi và 0 cảnh báo. Snapshot EF khớp mô hình. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 358 đạt, 0 lỗi, 0 bỏ qua. Gồm 10 ca Domain S5.5 và 5 ca PO trên catalog cài mới. |
| `PurchaseOrderSqlTests` trên catalog nâng cấp | 5 đạt, 0 lỗi, 0 bỏ qua. Xác nhận hai DbContext độc lập bảo vệ phiên bản cha, thao tác thất bại không để lại dòng mới và rollback cả aggregate đã flush. |
| `StockReservationSqlTests` trên catalog có migration 24 | 42 đạt, 0 lỗi, 0 bỏ qua. |
| npm ci, Angular build, lint, Prettier, Vitest và Playwright giả lập | Đạt. Vitest 35 ca, Playwright 38 ca. npm ci báo allowScripts ở bốn gói hiện có. |
| `Invoke-QuotationPricesLive.ps1` với ASP.NET Core và SQL thật | 1 kịch bản đạt trên schema 24. SQL xác nhận báo giá, kỳ giá, replay và outbox theo dự kiến, hai bảng PO vẫn rỗng. |
| NuGet và npm audit | Nguồn kiểm tra đã cấu hình báo 0 lỗ hổng. |

Lượt chạy trình duyệt S5.4 đầu tiên dừng ở bước tạo tài khoản fixture vì runner cũ cài đến migration 23. Runner đã chuyển sang migration 24 và kiểm rằng luồng báo giá vẫn để hai bảng PO rỗng.

## Bàn giao S5.6–S5.7

- Kế hoạch S5.0 từng đặt Draft và xem trước giá ở S5.5. Yêu cầu mini-sprint đã chuyển các luồng này sang S5.6. S5.5 giữ phạm vi nền tảng. S5.6 cần chốt thời điểm cấp số và dùng `IDocumentNumberGenerator` trong cùng giao dịch lưu đơn, nối quyền và phiên bản, thực hiện kiểm tra danh mục và xây dựng phân bổ theo nhu cầu.
- S5.7 cần phối hợp khóa nhu cầu và liên kết BR-03/BR-04, tái sử dụng `ISupplierPriceStore.FindEffectiveAsync` theo khóa Supplier/Product/Currency và ngày Việt Nam. Chốt nguồn giá, snapshot đơn vị, BR-05 cho lần mua đầu và ngày tài liệu. Hoàn thiện các kiểm tra này trước khi mở xác nhận. Giữ snapshot bất biến khi xác nhận và áp dụng lại quyền đọc giá tại ranh giới API.

## Áp dụng lên VPP_VIBE_DB

Ngày 02/12/2026, đã áp dụng migration `20261202011022_AddPurchaseOrderFoundation` lên `VPP_VIBE_DB` từ baseline 23. Bản sao lưu COPY_ONLY `QLVPP_VPP_VIBE_DB_PreS55_20261202-083119_44c5abbb.bak` đã qua `RESTORE VERIFYONLY WITH CHECKSUM`. Kết nối độc lập sau commit xác nhận có 24 migration và hai bảng PO đều rỗng, với hai rowversion, sáu khóa ngoại Restrict, ba CHECK và hai chỉ mục unique.

IIS vẫn dùng backend chỉ nhận đến migration 22. Các thao tác hủy yêu cầu, giữ hàng và nhả hàng tiếp tục bị chặn cho đến khi cập nhật backend tương thích với schema hiện hành.
