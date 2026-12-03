# Kiến trúc hệ thống
Trạng thái: baseline bắt buộc v1.0.

## Công nghệ
.NET 9 / ASP.NET Core 9 / C# 13, SDK baseline 9.0.321; EF Core SQL Server 9.0.23; SQL Server 2016 với compatibility level 130 cho QLVPP. Angular/CLI/Material 22.x; Node 24 LTS >=24.15.0 trong nhánh 24.x; TypeScript 6.0.x, RxJS 7.x >=7.4.0. Chọn bản vá stable tương thích mới nhất khi khởi tạo, không preview. Xem ADR-07 về tương thích Visual Studio 2022. Nguồn: https://dotnet.microsoft.com/en-us/platform/support/policy ; https://angular.dev/reference/versions ; https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.SqlServer/9.0.23 .

Dùng DI, Identity, antiforgery, OpenAPI, TimeProvider tích hợp; FluentValidation (gọi tường minh), Serilog, Hangfire lưu SQL, MailKit SMTP, OpenTelemetry; xUnit, WebApplicationFactory, Vitest và Playwright. Kiểm thử tích hợp SQL dùng cơ sở dữ liệu kiểm thử đã được phê duyệt. Kiểm tra phiên bản stable tương thích/giấy phép tại Phase 0; mặc định không package trả phí, không MediatR/AutoMapper/NgRx/Redis nếu chưa có ADR. Mapping thủ công và handler tường minh. Dùng VS Code để phát triển cục bộ. Khóa phiên bản trong manifest; tài liệu mô tả ràng buộc.

## Triển khai và ranh giới
```mermaid
flowchart LR
 U[Browser Angular] -->|HTTPS cùng origin| P[Reverse proxy]
 P --> A[ASP.NET Core API]
 A --> SQL[(SQL Server)]
 A --> J[Hangfire / Outbox worker]
 J --> SQL
 J --> M[SMTP]
 A --> F[Lưu trữ file riêng]
```
Một backend triển khai, một database nghiệp vụ chia schema; module logic trong DLL theo layer, không phải service độc lập. Không tuyên bố cô lập module tuyệt đối: giao tiếp qua use case/interface, không gọi controller/repository module khác. Một transaction có thể qua nhiều module. SPA và /api cùng origin; dev Angular proxy chuyển /api đến backend HTTPS. SQL và dashboard job không công khai. Lưu bền Data Protection keys và file; secret production ngoài repo. Database dev/staging/prod tách riêng. Migration bằng script/bundle đã review trước khởi chạy, không tự migrate production. Backup mã hóa hằng ngày, diễn tập restore; readiness kiểm DB, liveness kiểm process. Log/trace có cấu trúc, không secret.

## Repository và chiều phụ thuộc
```text
OfficeSupplyManagement.slnx
src/backend/OfficeSupply.{Api,Application,Domain,Infrastructure,Persistence,Contracts}/
src/frontend/office-supply-web/
tests/OfficeSupply.{Domain.Tests,Application.Tests,Api.IntegrationTests,Architecture.Tests}/
docs/  deploy/  .vscode/
```
| Project | Trách nhiệm | Tham chiếu |
|---|---|---|
| Domain | Entity, invariant, value object, domain event | Không |
| Contracts | Record request/response public | Không |
| Application | Handler, validator, port, điều phối transaction | Domain |
| Persistence | DbContext, Identity store, EF config, migration, adapter repository/query | Application, Domain |
| Infrastructure | SMTP, file, background job, tích hợp | Application, Domain |
| Api | Controller, mapping Contracts ↔ Application, middleware, DI composition root | Application, Contracts, Persistence, Infrastructure |

Domain không phụ thuộc EF/HTTP/Identity. Application dùng interface query/repository theo feature và IUnitOfWork; EF DbContext triển khai unit of work tại Persistence. Tránh generic repository bọc mọi entity. Api đăng ký qua AddApplication/AddPersistence/AddInfrastructure. DbContext/handler scoped; singleton chỉ khi thread-safe. Tài khoản Identity qua port Application do Persistence triển khai. Transaction tường minh cho luồng nhiều ghi; khóa SQL/concurrency theo DATA-SCHEMA. Use case nhận CancellationToken. Domain event chỉ khi cần; outbox cùng transaction với nghiệp vụ. Hangfire claim outbox bằng lease, retry backoff, dead-letter sau 5 lần; SMTP at-least-once (có thể trùng nếu crash sau gửi). Chống trùng thông báo in-app bằng unique key. Job định kỳ theo múi giờ nghiệp vụ và khóa sự kiện duy nhất.

## Cấu trúc feature backend

Cấp số chứng từ tham gia giao dịch tường minh của bên gọi trên Persistence DbContext cùng scope. Bộ cấp số giữ khóa bản ghi hoặc khoảng khóa chưa tồn tại trên khóa chính ghép đến khi giao dịch kết thúc. Use case xử lý replay trước khi cấp số và commit counter cùng chứng từ, audit, outbox và kết quả replay nếu áp dụng. Retry deadlock SQL ở ranh giới toàn bộ use case có idempotency. Số đã commit giữ nguyên suốt vòng đời chứng từ. Xem [bàn giao S3.1](../../reports/SPRINT-03-01-DOCUMENT-NUMBERING.md).

`IOutboxWriter.Stage` thêm sự kiện theo người nhận vào DbContext cùng scope trong giao dịch đang mở. Bên gọi lưu và commit cùng bản ghi nghiệp vụ, lịch sử, audit và kết quả idempotency. Chốt UserId người nhận lúc phát sinh và giữ ID lần phát sinh ổn định cho mỗi hành động commit. Khóa EventKey duy nhất từ chối bản trùng, bên gọi rollback khi lỗi lưu. Replay thành công trả kết quả trước khi stage. Xem [bàn giao producer và worker S3.2](../../reports/SPRINT-03-02-TRANSACTIONAL-OUTBOX.md).

Ghi kỳ đặt hàng lấy khóa idempotency nếu áp dụng rồi khóa cập nhật trên PK của kỳ. Sau khi nhận khóa kỳ, dùng `TimeProvider` để đánh giá hạn. Luồng gửi duyệt lấy cùng khóa kỳ trước khóa yêu cầu, đọc trạng thái đã commit và kiểm tra hạn loại trừ trước khi ghi các thay đổi. [Bàn giao S3.3](../../reports/SPRINT-03-03-ORDER-CYCLES.md)

Ghi bản nháp lấy khóa idempotency nếu áp dụng, rồi khóa kỳ và khóa yêu cầu khi sửa. Hạn loại trừ được kiểm tra khi đang giữ khóa kỳ. Cấp số, tạo aggregate, ghi audit và lưu phản hồi replay dùng cùng một giao dịch. Mỗi lần lưu bản nháp tăng phiên bản của yêu cầu, kể cả khi chỉ sửa dòng. [Báo cáo S3.4](../../reports/SPRINT-03-04-REQUISITION-DRAFT.md)

Gửi duyệt lấy khóa idempotency trước rồi dùng cùng thứ tự khóa kỳ và yêu cầu. Giao dịch Serializable bảo vệ quan hệ nhân viên, phân công quản lý, quyền và tính hợp lệ của vật phẩm đến lúc commit. Lấy giờ server ngay trước khi chuyển trạng thái để xét hạn. Yêu cầu, ApprovalAction bất biến, audit, outbox cho người nhận và phản hồi replay commit cùng nhau. ID ApprovalAction định danh lần phát sinh sự kiện. [Báo cáo S3.5](../../reports/SPRINT-03-05-REQUISITION-SUBMISSION.md)
Quyết định lấy khóa idempotency theo ý định và khóa cập nhật trên khóa chính của yêu cầu. Đọc Serializable bảo vệ phòng ban, nhân viên, phân công quản lý và quyền hiện tại đến lúc commit. Cửa sổ gửi của kỳ không chặn quyết định. Trạng thái yêu cầu, lịch sử bất biến, audit, outbox theo người nhận và phản hồi replay dùng chung giao dịch. Hàng đợi áp dụng phạm vi trước khi đếm và phân trang trong cùng một giao dịch đọc Serializable. [Báo cáo S3.6](../../reports/SPRINT-03-06-APPROVAL-WORKFLOW.md)

Mở lại bản nháp và gửi duyệt dùng cùng thứ tự khóa idempotency, xác minh quyền người tạo, khóa kỳ rồi khóa yêu cầu. Server đọc trạng thái kỳ và kiểm hạn UTC trong vùng khóa. Mở lại bản nháp commit cùng lịch sử, audit và phản hồi replay. Lần gửi sau chọn lại người duyệt và tạo lần phát sinh outbox mới. [Báo cáo S3.7](../../reports/SPRINT-03-07-RETURNED-RESUBMISSION.md)

Hủy dùng cùng khóa idempotency, khóa kỳ và khóa yêu cầu với luồng của người tạo. Khóa kỳ tuần tự hóa với việc tạo yêu cầu thay thế. Trạng thái và hạn của kỳ không chặn hủy. Từ S4.5, hủy kiểm tra mọi dòng để tìm lịch sử giữ hàng dưới khóa yêu cầu. Các catalog cũ đã xác minh vẫn cho phép hủy khi chưa có phụ thuộc. Schema chưa biết hoặc thiếu quyền đọc metadata làm thao tác bị chặn. [Báo cáo S3.8](../../reports/SPRINT-03-08-REQUISITION-CANCELLATION.md)

Luồng ghi tồn nhận toàn bộ lô biến động vật lý trong giao dịch sở hữu và cùng scoped DbContext. Engine seek PK ghép StockBalances với UPDLOCK/HOLDLOCK và khóa theo kho rồi vật phẩm theo thứ tự so sánh Guid của .NET. Engine đọc lại số dư, kiểm tra khóa nguồn và thời điểm biến động đã commit dưới khóa, rồi đưa ledger và số dư vào cùng giao dịch. Chấp nhận cùng thời điểm UTC. Lịch sử sắp theo OccurredAt rồi thứ tự ID của SQL. Luồng sở hữu commit cùng trạng thái nghiệp vụ, audit, outbox và idempotency được yêu cầu, đồng thời dùng retry giới hạn quanh toàn giao dịch khi SQL deadlock. Luồng liên quan yêu cầu hoặc phân bổ lấy các khóa idempotency, kỳ, yêu cầu và nhu cầu/phụ thuộc thích hợp trước khóa tồn. [Báo cáo S4.3](../../reports/SPRINT-04-03-INVENTORY-TRANSACTION.md)

Giữ hàng lấy khóa idempotency, kiểm quyền hiện hành, khóa PK yêu cầu rồi đọc lại dòng và điều kiện danh mục dưới Serializable. Khóa chung ở yêu cầu bảo vệ cả lần giữ đầu tiên và các lần tiếp theo trên mọi dòng. Khóa cặp kho–vật phẩm dùng lại chiến lược S4.3 trước khi kiểm tồn và tăng Reserved. Reservation, số dư, audit và kết quả idempotency commit cùng nhau. Nhả hàng, phân bổ mua và hoàn thành nhu cầu phải giữ thứ tự khóa và bổ sung kiểm tra lịch sử liên quan trước khi bật ghi. [Báo cáo S4.5](../../reports/SPRINT-04-05-STOCK-RESERVATION.md)

Nhả hàng lấy khóa intent, kiểm quyền hiện hành, định vị nhu cầu bằng lượt đọc Read Committed rồi lấy khóa cập nhật PK yêu cầu. Sau đó đọc lại dòng, khóa PK bản ghi giữ hàng và khóa cặp kho–vật phẩm. Kiểm tra replay hợp lệ trước phiên bản và số lượng còn giữ. Một giao dịch cập nhật phiên bản bản ghi giữ hàng và số dư, rồi lưu audit và kết quả idempotency. Lịch sử giữ hàng tiếp tục chặn hủy. [Báo cáo S4.6](../../reports/SPRINT-04-06-RESERVATION-RELEASE.md)

Tra cứu thiếu hàng kiểm độ bao phủ, đếm và đọc trang trong cùng giao dịch Serializable với khóa chia sẻ. SQL tổng hợp riêng lượng còn giữ và lượng đang mua theo dòng trước phân trang. Luồng đọc và ghi dùng chung biểu thức nguồn và phép tính domain. Cổng schema xác minh nguồn được hỗ trợ. Phân hệ sau tổng hợp nguồn của mình theo RequisitionItemId và dùng chung ranh giới ghi được bảo vệ. [Báo cáo S4.7](../../reports/SPRINT-04-07-DEMAND-SHORTAGE.md)

Xác nhận PO dùng một giao dịch Serializable. Sau khóa idempotency và kiểm quyền, xác định các dòng nhu cầu bằng read-committed, khóa các gốc requisition theo GUID rồi khóa gốc PO. Kiểm lại version và toàn bộ tập khóa nhu cầu. Sau khi kiểm độ bao phủ, khóa gốc báo giá theo GUID rồi khóa khoảng giá NCC/vật phẩm/tiền tệ như S5.3. Giữ và nhả hàng dùng chung khóa requisition trước khi khóa cặp tồn. Trạng thái PO, audit và kết quả replay commit cùng nhau. [Báo cáo S5.7](../../reports/SPRINT-05-07-PURCHASE-CONFIRMATION.md)

Hủy PO dùng chung thứ tự khóa idempotency, các gốc requisition theo GUID và gốc PO. Kiểm schema chưa có dữ liệu nhận và đọc lại phiên bản, phân bổ cùng độ bao phủ dưới khóa. Trạng thái hủy, bộ đếm, audit và replay commit cùng nhau. Sprint 6 phải thay cổng theo giai đoạn bằng kiểm tra lịch sử nhận hàng thật dưới cùng ranh giới khóa. [Báo cáo S5.8](../../reports/SPRINT-05-08-PURCHASE-CANCELLATION.md)

Xuất danh sách nhà cung cấp sở hữu giao dịch đọc Serializable, kiểm quyền hiện hành và lấy cùng khóa gốc PO mà luồng hủy sử dụng. SQL trả tập trường cho nhà cung cấp đã giới hạn số dòng và đối chiếu đơn vị lịch sử. Ứng dụng tạo CSV giới hạn dung lượng sau khi đọc xong. [Báo cáo S5.10](../../reports/SPRINT-05-10-VENDOR-EXPORT.md)

Application/Features/{Module}/{UseCase}/ chứa command/query, validator, handler, result; Domain/{Module}/ chứa mô hình. Module: Identity, Organization, Catalog, Suppliers, Requisitions, Approvals, Purchasing, Inventory, Payments, Notifications, Reports. Api/Controllers theo module. Persistence/Configurations theo module; migration ở Persistence. Luồng: controller → policy và mapping DTO → handler validation và kiểm quyền resource → domain rule → transaction persistence/outbox → result → response. Query projection DTO, AsNoTracking, lọc scope trước materialize; không serialize entity. Global exception handler dùng Problem Details; API /api/v1. TimeProvider cho UTC dễ test; ngày nghiệp vụ theo Asia/Ho_Chi_Minh cấu hình.

## Angular
src/app/core/{auth,interceptors,config}; shared/{components,directives,pipes}; layout; features/{module}/{pages,components,data-access,models}; app.routes.ts, app.config.ts. Standalone, lazy route, zoneless mặc định; Signals cho state local, RxJS cho HTTP/cancellation; typed reactive forms. Sinh API client từ OpenAPI khi hữu ích; tách facade feature khỏi HTTP client. Cookie session với URL tương đối; XSRF theo SECURITY. Không coi quyền UI là biên bảo mật. Angular Material với design token, chưa dùng global store.

## Quyết định và vận hành
ADR-01: monolith module theo layer thay microservices: đơn giản triển khai/transaction, chỉ tách khi có nhu cầu vận hành. ADR-02: cookie cùng origin thay JWT browser: giảm lộ token, cần CSRF. ADR-03: sổ kho + bảng số dư: audit tốt, đọc nhanh, bắt buộc cập nhật nguyên tử. ADR-04: handler tường minh thay mediator. ADR-05: .NET 11 STS stable mới, không LTS; theo dõi hỗ trợ. ADR mới ghi bối cảnh/phương án/quyết định/hệ quả tại file này. Khôi phục gói theo lockfile, build, test, lint và quét lỗ hổng trên máy phát triển. Triển khai thủ công sau khi rà soát. Giữ thông tin xác thực production ngoài môi trường phát triển.

ADR-06. QLVPP dùng máy chủ SQL Server 2016 đã được phê duyệt và cấu hình EF Core 9 sinh SQL theo compatibility level 130. Microsoft liệt kê SQL Server từ 2019 trở lên trong phạm vi hỗ trợ của provider EF Core hiện tại. Rà soát migration và kiểm tra các luồng tích hợp trên cơ sở dữ liệu SQL Server 2016 kiểm thử riêng đã được cấp quyền trước khi áp dụng thay đổi schema. [EF Core SQL Server provider](https://learn.microsoft.com/ef/core/providers/sql-server/)

ADR-07. Target .NET 9 để debug QLVPP trong Visual Studio 2022 17.14 và VS Code. Quyết định này thay ADR-05 về phiên bản runtime. Microsoft đã kết thúc hỗ trợ .NET 9 vào ngày 10/11/2026. Rà soát phiên bản runtime trước khi phát hành. [Vòng đời .NET](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
