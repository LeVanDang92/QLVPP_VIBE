# S3.1 — Cấp số chứng từ và bàn giao S3.4

Ngày kiểm tra 28/11/2026. Phạm vi là hạ tầng backend. SQL ghi thử chỉ trên `VPP_VIBE_TEST_DB`.

**DONE trên môi trường kiểm thử.** Hoàn thành S3.1-T01 đến T10. Việc áp dụng lên `VPP_VIBE_DB` cần phê duyệt riêng và xử lý SEC-01.

## A. Quyết định đã duyệt

| Nội dung | Quyết định |
|---|---|
| Loại và kỳ | `DocumentType.Requisition` ánh xạ `REQ`. Dùng `OrderCycle.Code` dạng `YYYY-MM` để xác định kỳ, kể cả khi thời điểm tạo rơi vào tháng khác. Ví dụ kỳ `2026-11` cho `REQ-202611-000001`. |
| Dãy số | Mỗi cặp loại/kỳ bắt đầu từ 1 khi cấp lần đầu. Sáu chữ số là độ rộng tối thiểu. `1000000` vẫn dùng được. Giá trị cao nhất là `9223372036854775807`. Lượt cấp kế tiếp lỗi `OverflowException`, giữ nguyên counter và rowversion. |
| Schema | `system.DocumentCounters` dùng PK `(DocumentType, Period)`, `nvarchar(50)` và `char(6)` hợp lệ dạng `YYYYMM`. Có `LastNumber bigint` với CHECK ≥ 1, `RowVersion rowversion`, `CreatedAt` bắt buộc và `CreatedBy`, `UpdatedAt`, `UpdatedBy` nullable. Giữ nguyên audit tạo khi tăng, cập nhật audit sửa bằng giờ UTC từ `TimeProvider` và actor của bên gọi. |
| Vòng đời số | Rollback có thể trả lại số từ giao dịch chưa commit. Chứng từ đã commit giữ nguyên số kể cả khi huỷ. Mỗi loại chứng từ vẫn cần unique index trên `Number`. |

S3.0 D01/D02 được giải quyết bằng xác nhận trực tiếp trong S3.1. `Asia/Ho_Chi_Minh` vẫn là múi giờ nghiệp vụ cho kỳ và hạn luồng sau. Cấp số theo mã kỳ nên tháng của đồng hồ UTC hoặc đồng hồ IIS không xác định kỳ cấp số. Kiểm thử TimeProvider xác minh timestamp audit độc lập với kỳ truyền vào.

## B. Triển khai và thử nghiệm kỹ thuật

- T01 kiểm tra SQL provider ở compatibility 130, `OfficeSupplyDbContext` scoped, explicit transaction theo các store, `IdempotencyStore`, `SqlDeadlockRetry` và `TimeProvider.System`. Hiện không cấu hình `EnableRetryOnFailure` và không có cổng `IUnitOfWork` dùng chung. Bộ cấp số tham gia `Database.CurrentTransaction` qua chính DbContext và `DbTransaction` của bên gọi. Nó không mở, commit, retry hoặc gọi `SaveChanges` cho giao dịch. Counter được ánh xạ EF cho migration và đọc kiểm thử; đường cấp số dùng SQL tham số, không track counter qua EF.
- T02 thử hai biến thể trên SQL Server 2016 `13.0.1742.0`, compatibility 130. Bảng tạm chia sẻ trong `tempdb` tự dọn khi kết thúc phiên giữ bảng. `UPDLOCK/HOLDLOCK` trên khóa ghép và `sp_getapplock` theo khóa đều thành công với 50 lượt key mới rồi 50 lượt key đã có, lần lượt dải 1–50 và 51–100. Mỗi request dùng connection/transaction riêng. Mỗi biến thể có 100 thành công, 0 lỗi, 0 retry. Thử rollback ở biến thể range lock xác nhận số 101 và số 1 ở kỳ mới được dùng lại sau rollback.
- Chọn khóa PK theo khoảng `UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_DocumentCounters)` vì dùng khóa ngay trên dữ liệu, bảo vệ cả key chưa tồn tại. Sau SELECT có khóa, INSERT hoặc UPDATE trả sequence bằng `OUTPUT inserted.LastNumber`. PK là hàng rào cuối cho duy nhất của counter. Hai key mới cùng khoảng index có thể chờ nhau trong lúc khởi tạo. Giữ transaction ngắn và dùng thứ tự key ổn định nếu một use case tương lai cần nhiều counter. [SQL Server table hints](https://learn.microsoft.com/en-us/sql/t-sql/queries/hints-transact-sql-table?view=sql-server-ver17) · [SQL Server transaction locking](https://learn.microsoft.com/en-us/sql/relational-databases/sql-server-transaction-locking-and-row-versioning-guide?view=sql-server-ver17)
- T03–T08 thêm kiểu và helper định dạng trong Application, model và EF mapping trong Persistence, đăng ký generator scoped. `20261128023406_AddDocumentCounters` chỉ tạo bảng, khóa và CHECK của counter. Xem generated migration và designer trong `OfficeSupply.Persistence/Migrations`. Mã SQL idempotent đã rà soát ở `.local/S31-DocumentCounters.sql`. Khởi tạo theo nhu cầu, không có seed hay API reset.
- `VPP_VIBE_TEST_DB` nâng từ 13 lên 14 migration. Chạy lại script thành công và vẫn có 0 counter trước test. Số dòng và checksum không đổi trên 9 bảng đại diện Identity, Organization và Master Data. `VPP_VIBE_DB` chỉ được đọc metadata và vẫn ở 5 migration Sprint 1. SEC-01 về quyền SQL runtime vẫn mở. Khi áp dụng lên môi trường chung cần xử lý SEC-01 và phê duyệt migration riêng.

## C. Bàn giao S3.4

Application dùng `IDocumentNumberGenerator.GenerateAsync(DocumentType documentType, DateOnly period, Guid? actorId, CancellationToken cancellationToken)`. `AddPersistence` đăng ký `IDocumentNumberGenerator` scoped với `SqlDocumentNumberGenerator`; không cần thay đổi DI ở API. Bên gọi truyền `DocumentType.Requisition` và lấy `period` bằng `DocumentNumber.PeriodFromOrderCycleCode(cycle.Code)` từ kỳ đã được server xác thực. Giữ cùng giá trị kỳ khi thử lại. `TimeProvider` phục vụ audit counter, không điều khiển tháng cấp số. Token hủy được truyền tới SQL. Gọi ngoài giao dịch tường minh trả `InvalidOperationException`; loại không hỗ trợ hoặc code kỳ sai bị từ chối trước SQL; dãy đã cạn trả `OverflowException`. S3.4 quyết định mã Problem Details ở biên API cho lỗi nghiệp vụ này.

Đường tạo tương lai mở một giao dịch trên cùng scoped DbContext, kiểm tra quyền hiện tại và scope tài nguyên rồi tra replay hoặc conflict. Replay hợp lệ trả DTO cũ có số cũ. Lượt mới xác nhận kỳ và tính hợp lệ dữ liệu, cấp số, ghi chứng từ, audit, outbox nếu áp dụng và kết quả idempotency, sau đó mới commit. Nếu cần retry SQL 1205, dùng `SqlDeadlockRetry` tại ranh giới **toàn bộ** thao tác idempotent để mở giao dịch mới. Khi kết quả commit chưa rõ, thử lại bằng khóa idempotency ban đầu và tra kết quả đã lưu trước khi cấp số. Retry phần counter trong giao dịch lỗi sẽ phá vỡ ranh giới này.

S3.4 cần giữ số bất biến và unique index trên `Requisitions.Number`. Dung lượng cột/DTO phải chứa tối thiểu 30 ký tự cho `REQ-YYYYMM-` cộng 19 chữ số bigint. Kiểm thử riêng cần chứng minh replay, rollback khi lỗi ghi chứng từ hoặc event, uniqueness sau khi cache hết hạn và các trường hợp bị từ chối quyền. Các bảng, endpoint và kịch bản đó thuộc Sprint 3 sau S3.1.

## D. Kết quả chất lượng và phạm vi tiếp theo

Ký hiệu test `NUM-DB01/16` được xác minh khi chạy và chạy lại script migration có đối chiếu 9 bảng. Các ca NUM-DB còn lại dùng EF mapping thật trên SQL 2016. Các ca NUM-CON dùng transaction và connection độc lập. Với `NUM-12` (biên tháng UTC theo giờ Việt Nam), quy tắc kỳ theo `OrderCycle.Code` làm ca clock rollover đó không áp dụng. Kỳ tháng, năm và giờ audit vẫn được kiểm tra riêng.

| Kiểm tra thực tế | Kết quả |
|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode` | Đạt. |
| `dotnet build OfficeSupplyManagement.slnx --no-restore … -warnaserror` | Đạt, 0 cảnh báo, 0 lỗi. |
| `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` | Lượt đầu phát hiện xuống dòng CRLF trong migration EF mới. Lượt cuối đạt sau chuẩn hóa LF trên các tệp do EF sinh được thay đổi. |
| `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build --project src/backend/OfficeSupply.Persistence --startup-project src/backend/OfficeSupply.Api` | Đạt. Snapshot khớp model. So sánh target model designer xác nhận phần cũ giữ nguyên sau khi loại block counter mới. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | **127 đạt**, 0 lỗi, 0 bỏ qua. Domain 45, Application 37, Architecture 6, API Integration 39. Bao gồm 16 kiểm thử format, kiểu chứng từ và period, cùng 10 kiểm thử SQL mới. |
| Kiểm thử cạnh tranh trên code thực tế | 50/50 thành công cho khóa mới và 50/50 cho khóa đã có, 0 retry, không trùng. Mỗi wave khớp `LastNumber` 50 và 100. Loại giả lập và các kỳ khác có dãy độc lập. Ba ca chờ commit/rollback kiểm tra số kế tiếp. Ca chủ động gây deadlock thành công sau 1 retry toàn bộ giao dịch. |
| Kiểm thử SQL rollback và overflow | Rollback cả insert đầu tiên và cập nhật. Ghi idempotency đã lưu trong giao dịch bị rollback cùng counter khi lệnh ghi kế tiếp lỗi. Lượt commit lưu counter và bản replay cùng nhau. Overflow giữ nguyên dãy và rowversion. Kiểm tra lại metadata sau suite xác nhận 0 counter và 0 fixture idempotency S3.1 còn trên TEST. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` | Đạt, nguồn quét không báo gói dễ bị tổn thương. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check` | Đều đạt. npm báo bốn install script chưa có trong `allowScripts`; không đổi manifest. |
| `npm test -- --watch=false`, `npm run e2e`, `npm audit --audit-level=high --fetch-retries=0` | 22 Angular, 24 Playwright mô phỏng đạt. npm báo 0 lỗ hổng. |
| Chưa chạy | Migration trên database chính, staging IIS, luồng Requisition thật và giao dịch outbox. Kiểm chứng thời gian UTC trong S3.1 dùng TimeProvider giả ở test. |

S3.2 có thể bắt đầu sau khi duyệt envelope ở D15 của S3.0. Giao dịch explicit và bằng chứng rollback của S3.1 cung cấp mẫu tích hợp, còn tính nguyên tử của outbox phải được kiểm chứng trong S3.2. Không triển khai outbox trong S3.1.

## E. Tệp thay đổi

- Application: `DocumentNumbering/DocumentType.cs`, `DocumentNumbering/DocumentNumber.cs`, `DocumentNumbering/IDocumentNumberGenerator.cs`.
- Persistence: `Numbering/DocumentCounter.cs`, `Numbering/SqlDocumentNumberGenerator.cs`, `Configurations/DocumentCounterConfiguration.cs`, `DependencyInjection.cs`, `OfficeSupply.Persistence.csproj` và `Migrations/20261128023406_AddDocumentCounters{,.Designer}.cs`, `Migrations/OfficeSupplyDbContextModelSnapshot.cs`. Project Persistence cho assembly kiểm thử truy cập nội bộ để chạy nhánh type giả lập và retry thực tế.
- Kiểm thử: `DocumentNumberTests.cs` và `DocumentNumberSqlTests.cs`.
- Tài liệu: báo cáo này cùng README, DATA-SCHEMA, ARCHITECTURE và CHANGELOG ở hai bộ ngôn ngữ. Workspace thiếu `ROADMAP.md` và metadata Git. Không thêm dependency.
