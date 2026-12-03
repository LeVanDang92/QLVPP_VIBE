# S3.2 — Hạ tầng Transactional Outbox

Ngày kiểm tra 28/11/2026. Báo cáo dành cho các luồng phát sinh sự kiện S3.3–S3.8 và worker ở Sprint 9.

**DONE trên môi trường kiểm thử.** Hoàn thành S3.2-T01 đến T12. Áp dụng lên `VPP_VIBE_DB` cần phê duyệt riêng và xử lý SEC-01.

## A. Quyết định đã duyệt

| Chủ đề | Quyết định |
|---|---|
| Người nhận và lần phát sinh | Mỗi row dành cho một người nhận. Producer xác định UserId nội bộ khi chuyển trạng thái. OccurrenceId nhận diện một hành động nghiệp vụ, ví dụ ID của bản ghi quyết định bất biến. Giữ ID khi retry cùng hành động. Nộp lại sau khi bị trả về là occurrence mới. |
| EventKey | `type:occurrenceId:recipientUserId`. Type gồm các đoạn chữ thường ASCII và chữ số, mỗi đoạn bắt đầu bằng chữ, phân tách bằng dấu chấm. GUID dạng `N` chữ thường. Với Type tối đa 100, khóa sinh tối đa 166 ký tự, nằm trong cột nvarchar(200). Không đưa email hoặc tên người dùng vào key. SQL dùng collation mặc định không phân biệt hoa thường, nên ghi trực tiếp khác casing vẫn bị unique index chặn. |
| Payload | JSON camelCase với `schemaVersion` dương, `resourceId`, `occurrenceId`, `recipientUserId`, `occurredAt` UTC và `data` là object theo DTO tường minh. Giới hạn 16 KiB tính trên UTF-8 của toàn bộ envelope sau serialization. Lưu SQL bằng `nvarchar(max)`. `CreatedBy` nằm ở metadata SQL và có thể null. |
| Trạng thái ban đầu | `Pending`, `Attempts = 0`, `NextAttemptAt` và `CreatedAt` lấy cùng giá trị UTC từ TimeProvider. `LeaseUntil`, `LeaseId`, `SentAt` và `LastError` null. `OccurredAt` do producer truyền và lưu UTC. Vocabulary đầy đủ `Pending`, `Processing`, `Sent`, `DeadLetter`. |
| Xung đột | Mọi duplicate EventKey bị từ chối dù payload giống hay khác. Giữ message cũ. Bên gọi rollback toàn bộ giao dịch. Replay hợp lệ qua idempotency trả kết quả đã lưu trước khi stage outbox. |

Phần envelope của D15 đã chốt. Danh sách sự kiện, tên Type, phiên bản và người nhận theo nghiệp vụ vẫn thuộc mini-sprint sở hữu. Các giá trị `test.*` chỉ tồn tại trong mã kiểm thử.

S3.3 đã duyệt các type có dấu gạch nối như `order-cycle.deadline-extended`. Bộ kiểm tra tiếp tục yêu cầu các đoạn ASCII chữ thường phân tách bằng dấu chấm và cho phép dấu gạch nối bên trong mỗi đoạn. Quy tắc EventKey, giới hạn độ dài và dedup giữ nguyên. [Quản lý kỳ đặt hàng S3.3](SPRINT-03-03-ORDER-CYCLES.md)

## B. Thiết kế, spike và migration

- T01 kiểm tra `OfficeSupplyDbContext` scoped, transaction tường minh, `IdempotencyStore`, `AuditLog`, `SqlDeadlockRetry` và `TimeProvider`. Cấu hình dùng EF SQL Server compatibility 130, không bật execution strategy tự retry. S3.2 dùng cùng transaction với S3.1 và tái dùng SQL deadlock retry ở ranh giới giao dịch khi phù hợp. Không cần một unit of work riêng.
- T02 thử SQL trên hai bảng tạm tên duy nhất trong `tempdb`, gắn phiên kiểm tra catalog TEST. Mỗi request dùng kết nối/giao dịch độc lập. Với 16 insert cùng key, một commit và 15 lỗi 2601 dự kiến. Với 16 key khác nhau, 16 commit. Giao dịch đang chờ cùng key insert thành công sau khi giao dịch giữ khóa rollback. Bản ghi mô phỏng tác động nghiệp vụ trong giao dịch rollback cũng biến mất. Chọn unique index và fail transaction để tránh precheck còn race và tránh đường xử lý phục hồi trùng trong giao dịch lỗi. [Mã lỗi SQL Server](https://learn.microsoft.com/en-us/sql/relational-databases/errors-events/database-engine-events-and-errors-2000-to-2999)
- T03–T09 thêm contract và bộ serialize trong Application. Persistence kiểm tra có giao dịch, tạo Guid v7 và stage row với EF. SQL bảo vệ bằng PK `Id`, `UX_OutboxMessages_EventKey`, CHECK tên trạng thái và Attempts ≥ 0. `ISJSON` trên SQL 2016 kiểm tra JSON object hoặc array hợp lệ. Writer luôn sinh envelope object có các trường đã duyệt. Chỉ mục worker `IX_OutboxMessages_Status_NextAttemptAt` có key đúng thứ tự. Bảng có `CreatedAt` và `CreatedBy`, cùng các trường lease/delivery đã duyệt. [ISJSON](https://learn.microsoft.com/en-us/sql/t-sql/functions/isjson-transact-sql?view=sql-server-ver17)
- Migration `20261128025008_AddOutboxMessages` sinh bằng EF. Script idempotent được rà soát tại `.local/S32-OutboxMessages.sql`. Script chỉ bổ sung schema `notification`, bảng `OutboxMessages`, PK, hai index, CHECK và bản ghi lịch sử EF. TEST SQL Server 2016 `13.0.1742.0`, compatibility 130, nâng từ 14 lên 15 migration và chạy lại thành công. Số dòng và checksum khớp ở 10 bảng đại diện, trong đó `DocumentCounters` có fixture đã commit được giữ qua cả hai lượt rồi dọn theo key. Không có outbox seed.

## C. Bàn giao producer S3.3–S3.8

`IOutboxWriter.Stage<TData>(OutboxEvent message, TData data, CancellationToken cancellationToken) where TData : class` được đăng ký scoped trong `AddPersistence`. Nó thêm entity vào change tracker của DbContext cùng scope. Nó yêu cầu `Database.CurrentTransaction` và chỉ kiểm tra hủy, validate, serialize và stage. **Bên gọi phải gọi `SaveChangesAsync` và commit trong chính giao dịch đang mở.** Gọi ngoài giao dịch lỗi `InvalidOperationException`, hủy ném `OperationCanceledException`, input sai ném lỗi validation hoặc serialization tương ứng. Ở `SaveChangesAsync`, unique-index conflict truyền `DbUpdateException` có lỗi SQL 2601. Xác định đúng index nếu ánh xạ thành lỗi nghiệp vụ. Rollback khi ghi lỗi và dispose scope hoặc clear tracker trước khi dùng tiếp.

Thứ tự tích hợp là xác thực, kiểm quyền hiện tại, mở giao dịch, khóa và tra idempotency, rồi mới thực hiện tác động nghiệp vụ mới. Một intent mới xác nhận quy tắc nghiệp vụ và dùng occurrence ID ổn định. Lưu cùng giao dịch thay đổi nghiệp vụ, lịch sử, audit, outbox và kết quả replay. Nếu SQL 1205, retry có giới hạn toàn bộ thao tác có idempotency và bắt đầu transaction mới bằng `SqlDeadlockRetry` khi phù hợp. Nếu kết quả commit không rõ, tra kết quả bằng idempotency key ban đầu sau khi kiểm lại quyền. Giữ EventKey miễn là nó còn cần thiết để chống sinh lại event sau khi idempotency hết hạn.

Producer quyết định event và recipient theo nghiệp vụ được duyệt. Không phát mặc định ở mọi CRUD. Nộp lần đầu và từng lần nộp lại có occurrence khác nhau ngay cả khi cùng resource và người nhận. Server tạo DTO với dữ liệu tối thiểu và kiểm quyền trước khi tạo sự kiện. Generic writer kiểm shape và kích thước JSON. Việc loại thông tin xác thực, bí mật, dữ liệu tài chính ngoài mục đích hoặc entity graphs thuộc DTO review và test của producer. Writer không log payload. Kiểm tra source xác nhận EF sensitive-data logging chưa được bật.

## D. Bàn giao worker Sprint 9

- Đọc `notification.OutboxMessages` qua `(Status, NextAttemptAt)`, chỉ claim message đủ điều kiện bằng một giao dịch có cơ chế cạnh tranh phù hợp. Dùng `LeaseId` để phân biệt chủ lease và kiểm lại token trước khi ghi nhận kết quả. `LeaseUntil` là thời điểm lease hết hạn theo UTC. Chốt thời lượng, timeout, truy vấn claim và xử lý lease hết hạn ở Sprint 9.
- `Attempts` đếm lượt xử lý của worker. Cần kiểm backoff, quy tắc tăng lượt và dead-letter sau 5 lần, ghi `LastError` đã lọc dữ liệu nhạy cảm. Dùng Type và `schemaVersion` để chọn DTO tường minh. Chốt hỗ trợ phiên bản cũ, lỗi payload, unknown Type và giới hạn batch ở Sprint 9.
- Người nhận là UserId trong payload từ thời điểm phát sinh. Kiểm lại active và quyền thích hợp trước khi gửi hoặc hiển thị. Link vẫn chịu kiểm tra quyền tài nguyên phía server. Bảng Inbox tương lai cần unique `(UserId, EventKey)` với key đã lưu.
- SMTP có ngữ nghĩa at-least-once. Worker có thể gửi trùng khi dừng sau khi SMTP nhận nhưng trước khi ghi nhận thành công. Chốt retention, xử lý lỗi và lưu bằng chứng dedup trước mọi cơ chế dọn hoặc lưu trữ. Pending ở hiện trạng không có worker xử lý. Giữ những row này cho đến khi có luồng được duyệt.

## E. Kết quả kiểm tra

Các kiểm thử dùng DTO và tác động dữ liệu dành riêng cho test. Luồng replay đi qua `IdempotencyStore` thật với cổng quyền mô phỏng. Kiểm thử quyền thực tế của OrderCycle/Requisition, replay của API nghiệp vụ và quyền truy cập link là điều kiện bàn giao ở sprint sở hữu. Các luồng đó chưa chạy trong S3.2.

| Kiểm tra | Kết quả thực tế |
|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode --disable-build-servers -m:1` | Đạt. |
| `dotnet build OfficeSupplyManagement.slnx --no-restore … -warnaserror` | Lượt đầu xUnit analyzer từ chối dữ liệu null của tham số test non-nullable. Đã bỏ ca lặp với kiểm tra type rỗng. Lượt cuối đạt, 0 cảnh báo, 0 lỗi. |
| `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` | Đạt. |
| `dotnet tool run dotnet-ef migrations script 20261128023406_AddDocumentCounters 20261128025008_AddOutboxMessages --idempotent --no-build …` và `migrations has-pending-model-changes` | Sinh SQL đạt, chạy hai lượt trên TEST, snapshot khớp. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | **150 đạt**, 0 lỗi, 0 bỏ qua. Domain 45, Application 49, Architecture 6, API Integration 50. Gồm 12 ca Application mới và 11 ca SQL thực tế mới. |
| Schema và serialization | SQL xác nhận PK, unique EventKey, thứ tự Status/NextAttemptAt, kiểu và nullability 13 cột, CHECK JSON/trạng thái/Attempts. Kiểm tra trạng thái Pending, Attempts 0, lease/delivery null, Guid v7, TimeProvider UTC, đọc lại đúng Unicode tiếng Việt, camelCase và đúng biên 16 KiB. |
| Tương tranh và trùng | Qua writer thật, 16 lượt cùng key có 1 commit và 15 lỗi unique dự kiến. 16 khóa khác nhau có 16 commit. Cùng key với payload giống hoặc khác đều lỗi. Ca đợi sau rollback thành công. Lần phát sinh mới và người nhận khác có key riêng. |
| Giao dịch, rollback và idempotency | Một giao dịch ghi cùng counter, audit, outbox và replay. Lỗi SQL ở tác động nghiệp vụ hoàn tác hai outbox message và các tác động còn lại. Duplicate outbox giữ row cũ và hoàn tác counter/audit/replay của lượt thua. Deadlock SQL 1205 sau flush thử lại toàn bộ một lần, ghi đúng một logical event. Replay hợp lệ và request khác payload đều giữ nguyên số event. |
| OpenAPI, log và kiến trúc | Test tài liệu OpenAPI xác nhận không có path outbox. Các project tham chiếu đúng ranh giới. DTO test chứa dữ liệu tối thiểu và tìm dấu nhận diện payload trong backend log không có kết quả. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` | Đạt, không phát hiện gói dễ bị tổn thương từ nguồn quét. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check` | Lượt `npm ci` đầu gặp EBUSY của Windows, lượt chạy lại và ba cổng đều đạt. npm vẫn cảnh báo bốn install script chưa nằm trong `allowScripts`. |
| `npm test -- --watch=false`, `npm run e2e`, `npm audit --audit-level=high --fetch-retries=0` | 22 Angular và 24 Playwright mô phỏng đạt. npm audit báo 0 lỗ hổng. |
| Chưa chạy | Claim/lease, worker, SMTP, Inbox, kiểm thử các event thật, staging IIS và migration trên database chính. |

Kiểm tra metadata sau hồi quy xác nhận `VPP_VIBE_DB` vẫn có 5 migration và 0 bảng notification. `VPP_VIBE_TEST_DB` có 15 migration, một bảng OutboxMessages và 0 row còn lại. Các fixture audit, idempotency và counter đã được dọn. Designer model trước migration khớp khi bỏ block entity OutboxMessage mới.

## F. Tệp thay đổi và điều kiện S3.3

- Application: `Outbox/OutboxEvent.cs`, `Outbox/OutboxPayload.cs`, `Outbox/OutboxContent.cs` và `Outbox/IOutboxWriter.cs`.
- Persistence: `Outbox/OutboxMessage.cs`, `Outbox/OutboxStatus.cs`, `Outbox/SqlOutboxWriter.cs`, `Configurations/OutboxMessageConfiguration.cs`, `DependencyInjection.cs` và migration/Designer/EF snapshot.
- Kiểm thử: `OutboxContentTests.cs`, `OutboxSqlTests.cs`, `ApiFoundationTests.cs`.
- Tài liệu: báo cáo này và hai bản README, DATA-SCHEMA, ARCHITECTURE, SECURITY, CHANGELOG. Workspace không có `ROADMAP.md` hay Git metadata.

S3.3 có hạ tầng outbox trên TEST để tiếp tục khi duyệt D06/D07/D13 về gia hạn và mở lại kỳ, cùng phần danh sách sự kiện và người nhận OrderCycle của D15 nếu kỳ phát sinh event. SEC-01 và migration còn thiếu vẫn chặn tích hợp trên `VPP_VIBE_DB`. Công việc dừng ở S3.2.
