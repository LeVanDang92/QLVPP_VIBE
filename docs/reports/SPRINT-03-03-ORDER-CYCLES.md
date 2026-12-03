# S3.3 — Kỳ đặt hàng tháng

Ngày kiểm tra 28/11/2026. **Hoàn tất S3.3-T01 đến T15 trên môi trường kiểm thử.** Kiểm tra SQL ghi thử chỉ chạy trên `VPP_VIBE_TEST_DB`. Điều kiện phát hành môi trường chung vẫn gồm SEC-01 và phê duyệt riêng cho migration.

## A. Phần đã triển khai

- Mô hình `OrderCycle` dùng Guid v7, mã tháng `YYYY-MM` hợp lệ, `DeadlineAt` UTC, các trạng thái Draft/Open/Closed, lý do mở lại nullable và các cột audit chuẩn. EF dùng `rowversion`, CHECK mã và trạng thái cùng unique index `UX_OrderCycles_Code`. Migration `20261128030842_AddOrderCycles` chỉ tạo `procurement.OrderCycles`, không seed kỳ.
- `GET /api/v1/order-cycles` và `GET /api/v1/order-cycles/{id}` áp dụng đúng cặp `cycles.view All`. Danh sách hỗ trợ tìm theo mã, lọc trạng thái, phân trang mặc định 25 và tối đa 100, sắp xếp whitelist với ID làm khóa phụ. Detail trả ETag. List và detail trả version. Không có route đọc dành riêng cho SystemAdmin.
- API ghi yêu cầu `cycles.manage All` độc lập với quyền đọc. POST tạo trả 201 và Location. PUT và POST hành động trả 200. Các thao tác ghi trả ETag, dùng CSRF, If-Match cho tài nguyên hiện có và Idempotency-Key cho POST. Quyền được kiểm lại trong giao dịch trước khi trả replay. Key khác payload hoặc version trả 409, version cũ ở thao tác mới trả 412, thiếu If-Match trả 428.
- Angular có danh sách, chi tiết, form tạo/sửa, hộp thoại mở/đóng/mở lại/gia hạn dưới `/requests/cycles`. Quyền và trạng thái điều khiển nút hiển thị. UI chuyển đổi giờ `Asia/Ho_Chi_Minh`, giữ bảy chữ số phần giây, giữ Idempotency-Key khi retry cùng intent và cho đối chiếu khi ETag cũ.
- SQL Server 2016 `13.0.1742.0`, compatibility 130, có đúng 7 grant `cycles.view All` cho các role nghiệp vụ và `cycles.manage All` cho PurchasingStaff ở cả hai database. Không sửa seed quyền.

## B. Quyết định đã duyệt và giao dịch ghi

| Phần | Quyết định đã thực hiện |
|---|---|
| Draft và lifecycle | Cho đổi mã ở Draft, tạo/sửa Draft với hạn quá khứ, đồng thời mở nhiều kỳ khác tháng. Mở yêu cầu hạn tương lai và không hạn chế theo tháng của Code. Đóng sớm được phép, lý do tùy chọn. Open quá hạn giữ nguyên trạng thái và mất điều kiện nhận yêu cầu. |
| D06/D07 | `POST /api/v1/order-cycles/{id}/extend-deadline` dùng cho Open kể cả đã quá hạn. Hạn mới lớn hơn cả hạn cũ và giờ server. Reopen dùng cho Closed và yêu cầu hạn tương lai. Cả hai có lý do không trống tối đa 1.000 ký tự. Gia hạn giữ lý do mở lại gần nhất. |
| D15 cho OrderCycle | Phát `order-cycle.opened`, `order-cycle.reopened`, `order-cycle.deadline-extended`. Snapshot tài khoản đang hoạt động và đã đổi mật khẩu lần đầu, có nhân viên/phòng ban hoạt động, `requisitions.submit Own` và `cycles.view All`. Audit ID là occurrence, payload v1 có mã, trạng thái và hạn trước/sau. |

Giao dịch dùng lại `IdempotencyStore`, khóa dòng `OrderCycleWriteLocks`, `RowVersions`, `AuditLog`, `IOutboxWriter` và `SqlDeadlockRetry` cho thao tác POST có key. Lấy giờ `TimeProvider` sau khi có khóa dòng. Audit ghi trước/sau và lý do với cùng commit của kỳ, outbox và kết quả replay. Retry deadlock giữ cùng audit occurrence cho intent đang thử lại. Replay thành công trả DTO/ETag ban đầu trước khi xét stale, giữ nguyên trạng thái hiện tại và không sinh audit hoặc outbox mới.

Tên sự kiện đã duyệt có dấu gạch nối như `order-cycle.deadline-extended`. Bộ kiểm tra Type của S3.2 chấp nhận dấu gạch nối bên trong đoạn ASCII chữ thường. Cấu trúc khóa `type:occurrenceId:recipientUserId` và giới hạn payload giữ nguyên.

## C. Bàn giao S3.4, S3.5 và Sprint 9

- S3.4 có thể đọc kỳ theo Guid, hiển thị mã và hạn theo giờ Việt Nam từ timestamp UTC. `OrderCycle.Code` là kỳ cấp số REQ đã duyệt ở S3.1. Quy tắc được tạo hoặc sửa Requisition Draft khi kỳ đóng/hết hạn thuộc D08 và cần xác nhận ở phần Requisition.
- S3.5 cần khóa dòng `OrderCycles` theo ID với `OrderCycleWriteLocks.ById` trong giao dịch hiện tại, sau khi xác thực và xử lý khóa idempotency. Đọc lại sau khi khóa được cấp, rồi lấy `TimeProvider.GetUtcNow()` và áp dụng `Status == Open && now < DeadlineAt`. Giữ khóa qua ghi Requisition và các tác động durable. Luồng ghi kỳ tương lai dùng cùng khóa và thứ tự idempotency → kỳ → yêu cầu → các tài nguyên khác. `RowVersion` tiếp tục bắt buộc ở các sửa kỳ để bảo vệ phiên bản do client gửi. Kiểm thử cạnh tranh với Submit thật và biên hạn thuộc S3.5. Quyết định phê duyệt sau hạn có quy tắc riêng.
- Sprint 9 dùng ba type ở mục B, `schemaVersion=1` và `data` gồm `code`, `previousStatus`, `status`, `previousDeadlineAt`, `deadlineAt`. Recipient UserId nằm trong envelope S3.2. Revalidate người nhận và quyền trước khi deliver. Mốc nhắc 7 và 1 ngày tính theo giờ Việt Nam rồi lưu UTC. Kiểm kỳ và hạn hiện hành trước khi gửi sau gia hạn hoặc mở lại. Xác định occurrence riêng cho từng mốc và phiên bản hạn để tránh nhắc theo hạn cũ.

## D. Migration và kiểm chứng

Script idempotent `.local/S33-OrderCycles.sql` được sinh bằng EF từ migration `AddOutboxMessages`. Chạy hai lượt trên `VPP_VIBE_TEST_DB` thành công. TEST có 16 migration và không có kỳ được seed. Số dòng và checksum khớp ở 11 bảng đại diện, gồm `DocumentCounters` và `OutboxMessages`. `VPP_VIBE_DB` chỉ đọc metadata và giữ 5 migration. Cấp quyền SQL runtime tối thiểu và duyệt migration vẫn là điều kiện dùng môi trường chung.

| Kiểm tra đã chạy | Kết quả |
|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode` và `dotnet build OfficeSupplyManagement.slnx --no-restore … -warnaserror` | Đạt. Build cuối 0 cảnh báo, 0 lỗi. |
| `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` và `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build …` | Đạt. Lượt format trung gian báo cách xuống dòng trong fixture, đã sửa. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | **169 đạt, 0 lỗi, 0 bỏ qua**. Domain 52, Application 57, Architecture 6, API Integration 54. Hồi quy Identity, Master Data, S3.1 và S3.2 nằm trong suite. |
| SQL thật trên TEST | 8 insert cạnh tranh cùng mã cho 1 commit, 7 lỗi trùng 2601 dự kiến. SQL từ chối tháng sai, xác minh `datetimeoffset(7)` và `rowversion`. Ca khóa dòng thứ hai chờ Close commit rồi đọc trạng thái Closed. Trước đúng 1 tick còn hạn, tại hạn và sau hạn đều hết điều kiện, trong khi status vẫn Open đến khi đóng. Dọn fixture xong, TEST còn 0 kỳ. |
| API đọc với cookie và SQL thật | Kiểm tra 401 anonymous, 403 SystemAdmin mặc định, 404 bản ghi thiếu, validation page/filter/sort, tìm theo mã, ETag và bảy chữ số phần giây round-trip. |
| API ghi với cookie và SQL thật | Kiểm đầy đủ vòng đời, Draft quá hạn, mở bị từ chối khi hết hạn, chỉ sửa mã ở Draft, đóng sớm, bắt buộc lý do mở lại, gia hạn không rút ngắn, 403 với role đọc, 400 CSRF, 428 thiếu If-Match, 412 stale. Hai lệnh gia hạn cùng phiên bản cho 1 thành công và 1 HTTP 412. OpenAPI khai báo 201 và các header mutation. |
| Audit, outbox và replay | Kiểm sáu audit, ba event cho fixture đủ điều kiện, không có event cho actor chỉ có PurchasingStaff, audit ID khớp occurrence. Replay Create/Open giữ response gốc và không làm sống lại kỳ đã đóng. Ép trùng EventKey ở SQL hoàn tác phiên bản, hạn, audit và kết quả idempotency. |
| `.NET TimeZoneInfo` và Playwright | Windows/.NET 11 phân giải `Asia/Ho_Chi_Minh`. `30/11/2026 17:00` đổi thành `10:00 UTC`. Hai ca Chromium dùng `America/Los_Angeles` và `Asia/Tokyo` hiển thị cùng hạn giờ Việt Nam. Playwright mock HTTP cho hai ca này, SQL/API phía backend được kiểm riêng. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false`, `npm run e2e` | Lượt `npm ci` đầu của phần nền lỗi Windows EBUSY và đã chạy lại thành công. Với bản hoàn tất, build, lint, format, **24 ca Angular và 27 Playwright** đạt. Ca UI lifecycle mô phỏng lỗi 503 và xác nhận retry giữ key. |
| Chromium thật + ASP.NET HTTPS + SQL Server 2016 TEST | Đăng nhập fixture, đổi mật khẩu, tạo, sửa, mở, gia hạn, đóng và mở lại. Đọc lại thấy Open và hạn UTC đúng trong trình duyệt cấu hình Los Angeles. Lượt đầu kẹt ở locator tiếng Việt do mã hóa PowerShell. Lượt chạy lại với UTF-8 đạt và dọn fixture. |
| `dotnet package list … --vulnerable --include-transitive` và `npm audit --audit-level=high --fetch-retries=0` | Đạt, nguồn quét không báo lỗ hổng. |
| Chưa chạy | IIS staging, migration database chính, nộp Requisition thật và worker thông báo. |

S3.4 có hợp đồng và dữ liệu kỳ để tích hợp. Các quyết định riêng của Requisition Draft như D08–D10 và D14 vẫn thuộc S3.4. Công việc dừng ở S3.3.

## E. Tệp thay đổi

- Domain: `Procurement/OrderCycle.cs` và `OrderCycleStatus.cs`. Application: `Features/OrderCycles/` gồm hợp đồng store, projection, query và parse UTC.
- Persistence: `OrderCycleConfiguration.cs`, `Procurement/OrderCycleStore.cs`, `OrderCycleWriteLocks.cs`, đăng ký scoped, `OfficeSupplyDbContext` và EF migration/designer/snapshot.
- Contracts/API: `Contracts/Procurement/` của OrderCycle, `OrderCyclesController` và chính sách quyền trong `Program.cs`.
- Angular: `features/requests/cycles/`, lazy route và liên kết tài khoản theo quyền. Kiểm thử bổ sung ở `OrderCycleTests`, `OrderCycleDeadlineTests`, `OrderCycleApiTests`, `cycle-deadline.spec.ts` và `e2e/cycles.spec.ts`.
- Tài liệu song ngữ: README, DATA-SCHEMA, API-CONTRACTS, ARCHITECTURE, UI-DESIGN, CHANGELOG. Báo cáo S3.2 thêm ghi chú tương thích tên event. Workspace thiếu Git metadata và ROADMAP.
