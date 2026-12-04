# Quản lý Văn phòng phẩm (QLVPP)

Ứng dụng nội bộ quản lý đặt hàng, duyệt, mua, tồn kho và theo dõi thanh toán. Sprint 1 có xác thực phiên, khôi phục tài khoản, quản trị người dùng, vai trò, quyền, phòng ban và nhân viên, cùng giao diện phân công trưởng phòng và nhật ký kiểm toán.

Sprint 2 có danh mục, đơn vị tính, vật phẩm, nhà cung cấp, kho và phân công kho cho người dùng. Xem [báo cáo nghiệm thu Sprint 2](../reports/SPRINT-02-ACCEPTANCE.md) để tra cứu kết quả kiểm thử và các điều kiện triển khai.

Sprint 3 triển khai kỳ đặt hàng tháng và luồng yêu cầu từ bản nháp đến gửi duyệt, phê duyệt, trả về, gửi lại, từ chối và hủy đủ điều kiện. Xem kết quả nghiệm thu và kiểm chứng database trước khi lập kế hoạch phát hành hoặc tích hợp nghiệp vụ tiếp theo. [Báo cáo nghiệm thu Sprint 3](../reports/SPRINT-03-ACCEPTANCE.md)

## Công cụ phát triển

- .NET SDK 9.0.321 hoặc bản vá ổn định cùng feature band theo [global.json](../../global.json).
- Node.js 24 LTS từ 24.15.0 đến dưới 25, với npm 11. Dùng Angular CLI của workspace qua npm scripts.
- VS Code, Git và quyền truy cập SQL Server phát triển đã được phê duyệt. Dùng cơ sở dữ liệu kiểm thử riêng cho kiểm thử tích hợp.

## Chạy trên máy phát triển

Chạy từ thư mục gốc dự án trong PowerShell.

```powershell
dotnet restore OfficeSupplyManagement.slnx --locked-mode
dotnet tool restore
dotnet dev-certs https --trust
```

File dùng chung trong source `src/backend/OfficeSupply.Api/appsettings.Development.json` lưu chuỗi kết nối đến `VPP_VIBE_DB`. Đặt tài khoản và mật khẩu SQL trong `ConnectionStrings:DefaultConnection` rồi chạy API với profile `https`. Cách này dùng một cấu hình chung và không cần tạo User Secrets hay biến môi trường trên từng máy. File dùng cho Development và được loại khỏi gói publish.

Bật mã hóa, đặt `Persist Security Info=False` và timeout kết nối 15 giây. Chỉ dùng `TrustServerCertificate=True` trong môi trường phát triển đã được phê duyệt khi chưa có chứng chỉ SQL đáng tin cậy. Production phải xác thực chứng chỉ. Kiểm tra phiên bản SQL Server, compatibility level và schema thực tế trước khi tạo migration.

```powershell
dotnet run --project src/backend/OfficeSupply.Api --launch-profile https
```

Mở terminal thứ hai ở thư mục gốc.

```powershell
Set-Location src/frontend/office-supply-web
npm ci
npm start
```

- Angular chạy ở `http://localhost:4200`. Proxy chuyển `/api/**` đến `https://localhost:7081`.
- `/health/live` kiểm tra tiến trình API. `/health/ready` trả 503 nếu không kết nối được SQL hoặc database có compatibility level thấp hơn 130.
- `/openapi/v1.json` cung cấp tài liệu OpenAPI trong Development.
- `GET /api/v1/auth/csrf` cấp cookie antiforgery. Yêu cầu ghi qua API controller phải gửi `X-XSRF-TOKEN`.

Trong VS Code, mở thư mục gốc dự án, vào **Run and Debug**, chọn **Office Supply (API + Angular)** rồi nhấn **F5**.

Trong Visual Studio Community 2022 17.14, mở `OfficeSupplyManagement.slnx`, đặt `OfficeSupply.Api` làm startup project, chọn profile `https` rồi nhấn **F5**. Chạy Angular riêng bằng `npm start` theo hướng dẫn trên.

### Sinh Angular API client

Khởi động API Development với profile `https` và thiết lập tin cậy chứng chỉ phát triển theo hướng dẫn trên. Chạy các lệnh sau từ thư mục gốc dự án.

```powershell
Set-Location src/frontend/office-supply-web
npm ci
npm run api:generate
```

Lệnh đọc `https://localhost:7081/openapi/v1.json` theo mặc định và tái sinh service cùng model trong `src/app/core/api/generated`. Nếu đã lưu tài liệu OpenAPI thành file, chạy `npm run api:generate -- --input path/to/openapi.json`.

Khi tích hợp service được sinh, đăng ký `provideDefaultClient({ basePath: '' })` để gọi API cùng origin. Dùng cấu hình XSRF hiện có của Angular và truyền `If-Match`, `Idempotency-Key` bằng `HttpHeaders` trong request options khi hợp đồng yêu cầu. Các màn hình hiện tại vẫn dùng API adapter sẵn có.

## Publish QLVPP lên IIS

Bản build này target .NET 9 để tương thích với Visual Studio 2022. Microsoft đã kết thúc hỗ trợ .NET 9 vào ngày 10/11/2026. Với môi trường IIS đã được phê duyệt chạy bản build này, dùng .NET 9 Hosting Bundle. [Vòng đời .NET](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) Build API và sao chép bản Angular production vào thư mục web của cùng site. Chạy các lệnh từ thư mục gốc dự án với Node 24.

```powershell
dotnet publish src/backend/OfficeSupply.Api/OfficeSupply.Api.csproj -c Release -o .local/publish/iis-api
Push-Location src/frontend/office-supply-web
npm run build
Pop-Location
New-Item -ItemType Directory -Force .local/publish/iis-api/wwwroot
Copy-Item src/frontend/office-supply-web/dist/office-supply-web/browser/* .local/publish/iis-api/wwwroot -Recurse -Force
```

Thư mục publish có `web.config` và `appsettings.Production.json`. Trỏ đường dẫn vật lý của ứng dụng IIS đến thư mục đã triển khai và chạy ở môi trường `Production`. Trước khi khởi động API, điền địa chỉ SQL Server, tên cơ sở dữ liệu, tài khoản và mật khẩu được cấp cho IIS vào `ConnectionStrings:DefaultConnection` trong file `appsettings.Production.json` trên máy IIS. Dùng tên SQL Server khớp với chứng chỉ đáng tin cậy. Giữ lại file đã điền khi triển khai lại để mẫu cấu hình trong gói publish không ghi đè lên file đó.

Áp dụng migration đã rà soát trước khi khởi động bản mới. Dùng tài khoản migration riêng và chỉ cấp các quyền database cần thiết cho tài khoản ứng dụng. Dùng địa chỉ HTTPS ở gốc site và giữ kho khóa Data Protection của tài khoản IIS application pool qua các lần recycle. Kiểm tra `/health/live`, `/health/ready` và mở trực tiếp `/login` trên cùng địa chỉ.

## Kiểm tra cục bộ

Chạy từ thư mục gốc dự án.

```powershell
dotnet restore OfficeSupplyManagement.slnx --locked-mode
dotnet build OfficeSupplyManagement.slnx --no-restore -warnaserror
dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes
dotnet test OfficeSupplyManagement.slnx --no-build
dotnet list OfficeSupplyManagement.slnx package --vulnerable --include-transitive
```

Dùng `VPP_VIBE_TEST_DB` đã áp dụng migration để chạy kiểm thử lưu trữ Identity, seed quyền và SQL readiness. Bài test Identity ghi dữ liệu tạm trong transaction rồi rollback. Đoạn PowerShell sau đọc thông tin đăng nhập từ file JSON Development và chỉ đổi tên database cho lần chạy test.

```powershell
$config = Get-Content 'src/backend/OfficeSupply.Api/appsettings.Development.json' -Raw | ConvertFrom-Json
$sql = New-Object System.Data.SqlClient.SqlConnectionStringBuilder($config.ConnectionStrings.DefaultConnection)
$sql['Initial Catalog'] = 'VPP_VIBE_TEST_DB'
$env:QLVPP_SQL_TEST_CONNECTION_STRING = $sql.ConnectionString
try {
    dotnet test OfficeSupplyManagement.slnx
} finally {
    Remove-Item Env:QLVPP_SQL_TEST_CONNECTION_STRING
}
```

Tính đến 30/11/2026, `VPP_VIBE_DB` có 5 migration đến `AddAdministrationIdempotency`. `VPP_VIBE_TEST_DB` có 18 migration đến `AddRequisitionSubmissionHistory`. Sinh script EF idempotent, kiểm tra lịch sử database đích và xin phê duyệt trước khi chạy trên database chính. API không tự chạy migration khi khởi động. [Báo cáo S3.5](../reports/SPRINT-03-05-REQUISITION-SUBMISSION.md)

API hỗ trợ `POST /api/v1/auth/login`, `GET /api/v1/auth/me`, `POST /api/v1/auth/change-password` và `POST /api/v1/auth/logout`. Gọi `GET /api/v1/auth/csrf` trước POST đầu tiên và gửi giá trị `XSRF-TOKEN` mới nhất trong header `X-XSRF-TOKEN`. Sau khi đổi mật khẩu, người dùng cần đăng nhập lại vì các phiên cũ đã bị thu hồi.

Mở `/login` trên Angular để đăng nhập. Tài khoản dùng lần đầu được chuyển tới `/change-password` trước khi truy cập `/account`. Sau khi đổi mật khẩu, đăng nhập lại bằng mật khẩu mới.

Chọn **Quên mật khẩu?** để khôi phục tài khoản. Nếu email chưa được xác nhận, hệ thống gửi link xác nhận trước. Sau khi xác nhận, người dùng có thể yêu cầu link đặt lại mật khẩu. Link lấy URL gốc từ `EmailConfiguration:PublicBaseUrl` và có hiệu lực một giờ.

Khôi phục tài khoản dùng MailKit với STARTTLS và xác thực chứng chỉ SMTP. Môi trường Development đọc tài khoản và mật khẩu SMTP từ .NET User Secrets của API. Trên IIS, cấp `EmailConfiguration__Username` và `EmailConfiguration__Password` qua môi trường máy chủ. Chỉ bật `EmailConfiguration__EnableDelivery` sau khi chứng chỉ SMTP hợp lệ và việc gửi thư thật được chấp thuận. Hàng đợi yêu cầu nằm trong tiến trình API nên các yêu cầu đang chờ có thể mất khi tiến trình khởi động lại.

Với database mới đã áp dụng migration, chạy `dotnet run --project src/backend/OfficeSupply.Api -- provision-admin <database> <username> <email>` để tạo quản trị viên đầu tiên. Cấp mật khẩu qua `QLVPP_BOOTSTRAP_ADMIN_PASSWORD` trong tiến trình chạy lệnh. Lệnh kiểm tra tên database đích và chặn khởi tạo quản trị viên lần hai.

Chạy từ `src/frontend/office-supply-web`.

```powershell
npm ci
npm run build
npm run lint
npm run format:check
npm test -- --watch=false
npx playwright install chromium
npm run e2e
npm audit --audit-level=high
```

Playwright dùng API mô phỏng tại `http://localhost:4201` và cấu hình proxy rỗng. Để kiểm tra API và SQL thật, chạy gói publish trên HTTPS cục bộ, trỏ rõ vào database kiểm thử đã được phê duyệt và tắt gửi thư thật.

## Tài liệu

- [AGENTS.md](AGENTS.md)
- [Yêu cầu sản phẩm](docs/PRD.md)
- [Kiến trúc](docs/ARCHITECTURE.md)
- [Kiến trúc mã nguồn và công nghệ](docs/SOURCE-ARCHITECTURE.md)
- [Quy tắc dự án](docs/PROJECT-RULES.md)
- [Mô hình dữ liệu](docs/DATA-SCHEMA.md)
- [Hợp đồng API](docs/API-CONTRACTS.md)
- [Bảo mật](docs/SECURITY.md)
- [Thiết kế UI](docs/UI-DESIGN.md)
- [Lịch sử thay đổi](docs/CHANGELOG.md)
