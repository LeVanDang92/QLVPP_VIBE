# Kiến trúc mã nguồn và công nghệ QLVPP

QLVPP là hệ thống quản lý văn phòng phẩm nội bộ cho một công ty có nhiều phòng ban, một kho trung tâm và các kho phòng ban. Giao diện Angular gọi REST API của ASP.NET Core. Backend được tổ chức theo kiến trúc **monolith phân tầng và chia mô-đun**. Mua hàng, kho và phê duyệt cùng chạy trong một ứng dụng API, lưu dữ liệu nghiệp vụ vào một cơ sở dữ liệu SQL Server và có thể tham gia cùng một giao dịch SQL.

[Tài liệu thiết kế kiến trúc](ARCHITECTURE.md) lưu các quyết định đã duyệt. Tài liệu này mô tả cách mã nguồn hiện tại hiện thực các quyết định đó. [Bản tiếng Anh](../../SOURCE-ARCHITECTURE.md)

## Sơ đồ hệ thống

```mermaid
flowchart LR
    U[Nhân viên và bộ phận nghiệp vụ] --> UI[Angular SPA]
    UI -->|REST qua HTTPS và cookie phiên| API[ASP.NET Core API]
    API --> APP[Handler trong Application]
    APP --> DOMAIN[Mô hình nghiệp vụ trong Domain]
    APP -->|Interface theo nghiệp vụ| P[EF Core và truy vấn SQL]
    P --> DB[(SQL Server)]
    API --> R[Tác vụ nền khôi phục tài khoản]
    R --> SMTP[MailKit SMTP khi bật gửi thư]
```

Khi publish lên IIS, bản build Angular được đưa vào `wwwroot` của API. Giao diện và `/api/v1` dùng chung origin HTTPS, còn cơ chế fallback trả trang Angular khi truy cập trực tiếp một đường dẫn giao diện. Khi phát triển, Angular chuyển tiếp các yêu cầu tương đối `/api/**` đến `https://localhost:7081`. `/health/live` kiểm tra tiến trình API. `/health/ready` kiểm tra kết nối SQL và mức tương thích của cơ sở dữ liệu. OpenAPI được mở trong môi trường Development. Migration được áp dụng riêng trước khi chạy bản triển khai mới. [Điểm khởi động API](../../../src/backend/OfficeSupply.Api/Program.cs) · [Proxy phát triển](../../../src/frontend/office-supply-web/proxy.conf.json) · [Hướng dẫn chạy và publish](../../../README.md)

## Công nghệ đang sử dụng

| Thành phần | Công nghệ trong mã nguồn |
| --- | --- |
| Backend | C# và ASP.NET Core 9, đích `net9.0`. Solution ghim SDK .NET 9.0.321 và cho phép chọn bản vá phù hợp. DI tích hợp đăng ký trực tiếp các handler. |
| Cơ sở dữ liệu | SQL Server 2016 là đích được duyệt. EF Core SQL Server 9.0.23 sinh SQL theo mức tương thích 130. Một số luồng ghi sử dụng khóa SQL tường minh trong Persistence. |
| Frontend | Angular, CLI, Material và CDK 22.3.0, TypeScript 6.0.3 và RxJS 7.8.2. Manifest yêu cầu Node `>=24.15.0 <25` và npm 11. |
| Xác thực và vận hành | ASP.NET Core Identity và antiforgery, Serilog cho log yêu cầu HTTP, OpenTelemetry cho trace ASP.NET Core, MailKit gửi email tài khoản. |
| Kiểm thử | xUnit v3 cho Domain, Application và chiều phụ thuộc, `WebApplicationFactory` và SQL Server cho kiểm thử tích hợp API, Vitest cho Angular và Playwright cho luồng trình duyệt. |

[Phiên bản SDK](../../../global.json) · [Cấu hình build .NET](../../../Directory.Build.props) · [Phiên bản NuGet](../../../Directory.Packages.props) · [Manifest frontend](../../../src/frontend/office-supply-web/package.json) · [Quyết định tương thích SQL](ARCHITECTURE.md#quyết-định-và-vận-hành)

## Sáu project backend

| Project | Trách nhiệm | Phụ thuộc project trực tiếp |
| --- | --- | --- |
| `OfficeSupply.Api` | `Program.cs` lắp ghép ứng dụng. Controller tiếp nhận HTTP, ánh xạ DTO và áp dụng chính sách xác thực, phân quyền. | Application, Contracts, Persistence, Infrastructure |
| `OfficeSupply.Contracts` | Kiểu dữ liệu request và response tại ranh giới HTTP. | Không có |
| `OfficeSupply.Application` | Handler, kiểm tra đầu vào và interface theo chức năng như `IInventoryQueries`, `IStockReservationStore`. | Domain |
| `OfficeSupply.Domain` | Thực thể và quy tắc nghiệp vụ như `Warehouse`, `StockBalance`, `StockMovement`, `StockReservation`. | Không có |
| `OfficeSupply.Persistence` | `OfficeSupplyDbContext`, lưu trữ Identity, cấu hình EF, migration, truy vấn và giao dịch SQL. | Application, Domain |
| `OfficeSupply.Infrastructure` | Tích hợp hệ thống ngoài. Đăng ký hiện tại kết nối `IAccountEmailSender` với bộ gửi SMTP dùng MailKit. | Application, Domain |

Để lần theo một chức năng, bắt đầu từ `Controllers`, tìm handler và interface trong `Application/Features`, sau đó đọc quy tắc trong `Domain` và truy vấn hoặc store trong `Persistence`. `Program.cs` kết nối các phần qua `AddApplication`, `AddPersistence` và `AddInfrastructure`. Project `OfficeSupply.Architecture.Tests` kiểm tra chiều phụ thuộc. [Solution](../../../OfficeSupplyManagement.slnx) · [Kiểm thử phụ thuộc](../../../tests/OfficeSupply.Architecture.Tests/ProjectDependencyTests.cs)

## Cấu trúc frontend

`src/app/app.routes.ts` tổ chức các route lazy-load cho danh mục, yêu cầu, mua hàng và kho. Các component standalone dùng Angular Material, Signals cho trạng thái màn hình, RxJS và `HttpClient` cho truy cập dữ liệu, cùng biểu mẫu reactive. Hộp thoại dùng chung hỗ trợ thao tác trên danh sách và giữ ngữ cảnh khi đóng. Ngôn ngữ nguồn là tiếng Việt (`vi`). `app.config.ts` cấu hình `HttpClient` đưa giá trị cookie `XSRF-TOKEN` vào header `X-XSRF-TOKEN` cho các yêu cầu phù hợp. Màn hình hiện tại gọi API qua bộ truy cập dữ liệu theo chức năng. Dự án có lệnh sinh client từ OpenAPI. [Router](../../../src/frontend/office-supply-web/src/app/app.routes.ts) · [Cấu hình ứng dụng](../../../src/frontend/office-supply-web/src/app/app.config.ts) · [Hộp thoại dùng chung](../../../src/frontend/office-supply-web/src/app/shared/workspace-dialog) · [Cách sinh client](../../../README.md#generate-the-angular-api-client)

## Luồng đọc tồn kho và giữ hàng

1. Khi đọc tồn kho, `InventoryQueriesController` gọi `InventoryQueryHandler`. Persistence hiện thực `IInventoryQueries`, áp dụng phạm vi kho ngay trong SQL trước khi đếm và phân trang, rồi chiếu dữ liệu từ truy vấn `AsNoTracking` sang mô hình đọc. API chuyển kết quả thành DTO trả về. [Controller](../../../src/backend/OfficeSupply.Api/Controllers/Inventory/InventoryQueriesController.cs) · [Interface đọc](../../../src/backend/OfficeSupply.Application/Features/Inventory/IInventoryQueries.cs) · [Truy vấn SQL](../../../src/backend/OfficeSupply.Persistence/Inventory/InventoryQueries.cs)
2. Khi giữ hàng, giao diện gửi `POST /api/v1/consolidations/reservations` với dòng yêu cầu, kho, số lượng, token CSRF và `Idempotency-Key`. `StockReservationsController` đọc dữ liệu HTTP. `StockReservationHandler` kiểm tra mã định danh và số lượng, tạo lệnh `CreateStockReservation` rồi gọi `IStockReservationStore`. [Controller](../../../src/backend/OfficeSupply.Api/Controllers/Inventory/StockReservationsController.cs) · [Handler](../../../src/backend/OfficeSupply.Application/Features/Inventory/StockReservationHandler.cs) · [Lệnh giữ hàng](../../../src/backend/OfficeSupply.Application/Features/Inventory/CreateStockReservation.cs)
3. `StockReservationStore` mở giao dịch `Serializable`, yêu cầu quyền tổng hợp nhu cầu ở phạm vi `All` và lấy khóa theo mã chống ghi lặp, phiếu yêu cầu và cặp kho–sản phẩm liên quan khi cần. Store kiểm tra điều kiện giữ hàng, nhu cầu còn thiếu và tồn khả dụng trước khi gọi quy tắc Domain. Bản ghi giữ hàng, số dư, audit và kết quả dùng để phản hồi lần thử lại được commit trong cùng giao dịch. API trả ETag. Nhả hàng là hành động riêng có `If-Match` và `Idempotency-Key`. [Store](../../../src/backend/OfficeSupply.Persistence/Inventory/StockReservationStore.cs) · [Hợp đồng giữ hàng](API-CONTRACTS.md#tạo-giữ-hàng-s45)
4. `StockBalance` biểu diễn số dư của một cặp kho–sản phẩm. `Available = OnHand - Reserved`. Giữ và nhả hàng thay đổi `Reserved`. `StockMovement` lưu biến động tồn thực tế. `InventoryTransaction` chuẩn bị ghi biến động và cập nhật tồn thực tế trong giao dịch do bên gọi mở. [Mô hình số dư](../../../src/backend/OfficeSupply.Domain/Inventory/StockBalance.cs) · [Giao dịch kho](../../../src/backend/OfficeSupply.Persistence/Inventory/InventoryTransaction.cs) · [Thiết kế sổ biến động](DATA-SCHEMA.md#toàn-vẹn-và-index)

## Toàn vẹn dữ liệu và phân quyền

`Warehouse` cho thấy cách Domain và Persistence cùng bảo vệ dữ liệu. Domain chuẩn hóa mã và tên, dùng `DepartmentId` rỗng để nhận diện kho trung tâm và giữ lại bản ghi khi ngừng sử dụng. `WarehouseConfiguration` ánh xạ thực thể sang `inventory.Warehouses`, giữ mã kho duy nhất và dùng chỉ mục duy nhất có bộ lọc để giới hạn tối đa một kho trung tâm đang hoạt động và một kho đang hoạt động cho mỗi phòng ban. [Thực thể Warehouse](../../../src/backend/OfficeSupply.Domain/Inventory/Warehouse.cs) · [Cấu hình EF](../../../src/backend/OfficeSupply.Persistence/Configurations/WarehouseConfiguration.cs)

SQL Server có các schema `identity`, `organization`, `catalog`, `supplier`, `procurement`, `inventory`, `notification` và `system`. Cấu hình EF định nghĩa độ chính xác số, khóa ngoại, ràng buộc và chỉ mục. Các endpoint có yêu cầu kiểm tra phiên bản dùng `rowversion` của SQL Server và ETag. Những thao tác hỗ trợ thử lại định danh yêu cầu theo người dùng, loại thao tác và khóa chống ghi lặp. API trả `412` cho phiên bản cũ và `409` cho xung đột trạng thái hoặc khóa chống ghi lặp theo hợp đồng của từng endpoint. [Cấu hình EF](../../../src/backend/OfficeSupply.Persistence/Configurations) · [Migration](../../../src/backend/OfficeSupply.Persistence/Migrations) · [Quy ước API](API-CONTRACTS.md#quy-chuẩn)

API dùng cookie phiên `Secure`, `HttpOnly` và kiểm tra phiên ở máy chủ. Bộ lọc antiforgery kiểm tra các yêu cầu controller có phương thức thay đổi dữ liệu. Phân quyền máy chủ kết hợp quyền thao tác với phạm vi tài nguyên (`Own`, `Department`, `Assigned`, `All`) và phân công kho khi áp dụng. Angular route guard điều hướng người dùng theo quyền. API và truy vấn theo phạm vi quyết định dữ liệu trả về, bao gồm việc lược bỏ giá đối với người thiếu quyền xem. [Cấu hình API](../../../src/backend/OfficeSupply.Api/Program.cs) · [Kiểu phạm vi quyền](../../../src/backend/OfficeSupply.Domain/Authorization/PermissionScope.cs) · [Thiết kế bảo mật](SECURITY.md)

## Phạm vi hiện có và phần còn trong thiết kế

| Nhóm nghiệp vụ | Trạng thái trong mã nguồn |
| --- | --- |
| Tài khoản và danh mục | Đăng nhập, khôi phục tài khoản, người dùng, vai trò, phòng ban, nhân viên, phân công quản lý, audit, nhóm hàng, đơn vị tính, sản phẩm, nhà cung cấp, kho và phân công kho. |
| Yêu cầu văn phòng phẩm | Kỳ đặt hàng, tạo nháp, gửi duyệt, phê duyệt, trả sửa, gửi lại, từ chối và hủy khi đủ điều kiện. |
| Kho và tổng hợp nhu cầu | Tra cứu số dư và biến động, giữ và nhả hàng, tính phần còn thiếu để gom nhu cầu đã duyệt. Đã có hạ tầng ghi sổ biến động. API nhận hàng, chuyển kho, xuất dùng và kiểm kê còn trong thiết kế. |
| Mua hàng | Vòng đời báo giá, lịch sử giá theo hiệu lực, đơn mua nháp và phân bổ nhu cầu, xác nhận, hủy khi đủ điều kiện và xuất CSV gửi nhà cung cấp. Tài liệu API có hành động đóng đơn. Controller hiện tại triển khai xác nhận và hủy. |
| Thông báo và công đoạn sau | Một số thao tác ghi sự kiện theo người nhận vào outbox SQL. Tác vụ nền đã đăng ký phục vụ khôi phục tài khoản bằng hàng đợi trong tiến trình API. Hangfire, bộ gửi sự kiện nghiệp vụ từ outbox, hộp thư thông báo, hóa đơn, thanh toán và báo cáo tổng hợp còn trong thiết kế. |

[Danh sách controller](../../../src/backend/OfficeSupply.Api/Controllers) · [Bộ ghi outbox SQL](../../../src/backend/OfficeSupply.Persistence/Outbox/SqlOutboxWriter.cs) · [Phạm vi sản phẩm](PRD.md#2-yêu-cầu-chức-năng) · [Nghiệm thu Sprint 5 và bàn giao Sprint 6](../../reports/SPRINT-05-ACCEPTANCE.md)

Thiết kế kiến trúc có đề cập FluentValidation và `IUnitOfWork`. Mã hiện tại kiểm tra đầu vào trực tiếp trong handler và quản lý giao dịch trong các store Persistence dùng `OfficeSupplyDbContext` theo scope. Báo cáo Sprint 5 ghi nhận một chênh lệch OpenAPI liên quan đến quyền xem giá. Một số mô hình khai báo `unitPrice` bắt buộc dù API có thể lược bỏ trường này. [Ranh giới backend theo thiết kế](ARCHITECTURE.md#repository-và-chiều-phụ-thuộc) · [Handler giữ hàng](../../../src/backend/OfficeSupply.Application/Features/Inventory/StockReservationHandler.cs) · [Nghiệm thu Sprint 5](../../reports/SPRINT-05-ACCEPTANCE.md)

## Vị trí kiểm thử

Solution có bốn project kiểm thử Domain, Application, Architecture và tích hợp API. Những ca cần SQL sử dụng cơ sở dữ liệu kiểm thử riêng qua `QLVPP_SQL_TEST_CONNECTION_STRING`. Cấu hình Playwright mặc định chạy Angular với API mô phỏng. Các cấu hình Playwright riêng chạy một số luồng với API kiểm thử thật. README liệt kê các lệnh chạy và kiểm tra chất lượng. [Solution backend](../../../OfficeSupplyManagement.slnx) · [Playwright mặc định](../../../src/frontend/office-supply-web/playwright.config.ts) · [Lệnh kiểm tra](../../../README.md#quality-checks)
