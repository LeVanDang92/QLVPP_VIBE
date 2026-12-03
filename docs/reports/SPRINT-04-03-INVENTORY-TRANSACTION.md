# S4.3 — Giao dịch tồn kho

Ngày kiểm tra 01/12/2026.

**S4.3 hoàn tất trên SQL Server 2016 cách ly.** T01–T12 đã hoàn thành. Vận hành dùng chung tiếp tục bị chặn bởi SEC-01 và cổng BR-03.

## Hạng mục và quyết định

| Mục | Kết quả |
| --- | --- |
| T01–T02 · Điều kiện và spike | Dùng nền S4.1/S4.2. Chọn `UPDLOCK/HOLDLOCK` theo duyệt có điều kiện và kết quả đo bên dưới. Chấp nhận UTC bằng thời điểm cuối. Chỉ replay cùng key, cùng nội dung và quyền hiện hành. [Báo cáo S4.2](SPRINT-04-02-STOCK-MOVEMENT.md) |
| T03–T05 · Khóa và khởi tạo | Seek PK ghép trong giao dịch sở hữu. Khử trùng cặp, khóa tuần tự theo Guid kho rồi Guid vật phẩm theo .NET. Bỏ bản tracked sạch của các cặp liên quan trước khi đọc dưới khóa. Từ chối thay đổi đang chờ của các cặp trong batch. EF tiếp tục dùng RowVersion cho UPDATE. Với cặp thiếu hàng, xác minh FK logic rồi tính từ số dư zero trong bộ nhớ. Từ chối khởi tạo nếu đã có ledger mà không có balance. |
| T06–T07 · Engine | `IInventoryTransaction.StageAsync` nhận toàn bộ lô đã được caller xác thực. Chấp nhận giao dịch ReadCommitted, RepeatableRead hoặc Serializable trên cùng scoped DbContext. Tính và kiểm tra tất cả số dư trước khi stage, cập nhật OnHand chính xác và giữ Reserved. Ledger, balance và tác động nghiệp vụ do owner lưu và commit. |
| T08–T09 · Nguồn và thời điểm | Unique `(SourceType, SourceItemId, Leg)` là cơ chế bảo vệ cuối. Trùng nguồn dưới key khác trả `STOCK_MOVEMENT_SOURCE_CONFLICT`, kể cả cùng content. Đọc thời điểm cuối của mỗi cặp sau khi khóa. Cấm sớm hơn và cho phép bằng. Thứ tự trong batch và lịch sử là `OccurredAt, Id` theo thứ tự uniqueidentifier SQL khi hòa. |
| T10–T12 · Retry, đối soát và hồi quy | Xem kết quả SQL, kiểm thử rollback, đối soát, giới hạn và bàn giao bên dưới. |

## Spike SQL Server 2016

Catalog `QLVPP_S43_80d3b798d0_Test` trên LocalDB `13.0.4001.0`, compatibility 130, dựng từ 20 migration S4.2. SELECT hai tham số uniqueidentifier lấy actual plan bằng `SET STATISTICS XML ON`. Dùng phiên độc lập và DMV để quan sát khóa được cấp và lượt chờ.

| Chiến lược | Cặp | Kế hoạch và kết quả |
| --- | --- | --- |
| SERIALIZABLE với SELECT thường | Có hàng | Clustered Index Seek trên PK. Khóa S. Phiên đọc thứ hai cùng cặp đi tiếp. |
| SERIALIZABLE với SELECT thường | Thiếu hàng | Clustered Index Seek. Khóa RangeS-S. Phiên đọc thứ hai cùng khoảng đi tiếp. |
| UPDLOCK/HOLDLOCK/ROWLOCK + PK, READ COMMITTED | Có hàng | Clustered Index Seek. Khóa U. Phiên cùng cặp chờ `LCK_M_U`. Cặp khác ngoài vùng khóa đi tiếp. |
| UPDLOCK/HOLDLOCK/ROWLOCK + PK, READ COMMITTED | Thiếu hàng | Clustered Index Seek. Khóa RangeS-U. Phiên chèn cùng cặp chờ `LCK_M_RIn_NL`. Cặp khác ngoài vùng khóa đi tiếp. |

Khóa được giữ đến khi transaction kết thúc. Hai cặp thiếu cùng nằm trong một gap có thể chờ nhau. Spike kiểm tra tính đúng và mức tranh chấp trên catalog nhỏ. Cần đo tải và hành vi escalation với cardinality thực trước khi phát hành. Lượt đầu System.Data.SqlClient báo LocalDB không hỗ trợ tùy chọn Encrypt. Chạy lại qua named pipe cục bộ với Windows authentication đã thành công. Cấu hình kết nối SQL dùng chung giữ nguyên.

## Kết quả lệnh và kiểm thử

- `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, `dotnet build OfficeSupplyManagement.slnx --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false -warnaserror`, `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` và EF `migrations has-pending-model-changes` đạt. Build có 0 cảnh báo và 0 lỗi. Snapshot không đổi và S4.3 không cần migration. Đã sửa lỗi ghép script PowerShell và định dạng test phát hiện ở lượt đầu.
- `dotnet test --solution OfficeSupplyManagement.slnx --no-build` đạt 263, gồm 119 Domain, 59 Application, 6 Architecture, 79 API Integration. Không lỗi hoặc skip. S4.3 bổ sung 2 ca domain và 16 ca SQL Server. Các ca SQL S4.1, S4.2 và S4.3 dùng catalog LocalDB riêng. Các ca Sprint 0–3 dùng TEST baseline.
- SQL xác nhận khi balance chưa có và chưa flush lần đầu, phiên cạnh tranh phải chờ. Cặp được tạo đúng một lần và hai mức tăng `5.125 + 3.125` thành `8.250`. Hai mức giảm cạnh tranh chỉ có một thành công. Cặp ngoài vùng khóa vẫn được ghi. Kiểm tra ngưỡng Reserved, hai thứ tự đầu vào cho chuyển kho, cặp tham chiếu sai, tracker cũ, ledger thiếu projection, hòa thời điểm và backdating sau khi chờ khóa.
- Hai phiên trên hai cặp khác nhau cùng qua xác minh nguồn trước flush. Phiên thua chờ unique index và SQL báo 2601 sau khi phiên thắng commit. Đối soát sau đó giữ đúng một delta của khóa nguồn. Harness replay kiểm tra key/hash/quyền, trường hợp mất phản hồi sau commit, reuse khác key và record hết hạn. Quyền được mô phỏng trong harness để kiểm thứ tự thực thi.
- Rollback sau stage, sau flush và khi từng ghi audit, outbox hoặc idempotency thất bại. Kiểm từ kết nối khác xác nhận không còn ledger, balance mới hoặc tác động phụ lỗi. Deadlock SQL 1205 được tạo sau flush. Một deadlock làm chạy lại toàn giao dịch thành công, ba deadlock làm dừng ở lượt thứ ba và không có posting đã commit. Các lỗi nghiệp vụ chỉ chạy một lần.
- Đối soát dưới SERIALIZABLE trên view đã commit xác nhận `OnHand = SUM(QuantityDelta)` cho các fixture hợp lệ. Reserved trong thử nghiệm ngưỡng được thiết lập riêng trong fixture. SELECT sau suite xác nhận 3 hàng zero của spike giữ nguyên, 0 movement/audit/outbox/replay fixture và lịch sử vẫn có 20 migration.
- `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false` và `npm run e2e -- --workers=1 --timeout=90000` đạt. Vitest 25 và Playwright giả lập 34, không lỗi. npm ci có cảnh báo bốn install script chưa có allow-list.
- `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` và `npm audit --audit-level=high --fetch-retries=0` báo 0 lỗ hổng. Metadata SQL chỉ đọc xác nhận `VPP_VIBE_DB` giữ 5 migration và `VPP_VIBE_TEST_DB` giữ 18. Kiểm tra `git status --short` chưa thực hiện được do workspace thiếu metadata Git.

## Hợp đồng caller và bàn giao

- **Giao dịch sở hữu.** Caller xác thực quyền theo kho và nghiệp vụ, lấy các khóa cấp trên, truyền UTC tin cậy và gửi đầy đủ các movement trong một batch. Engine dùng thời điểm TimeProvider sau khi lấy khóa cho audit số dư. Owner cùng DbContext lưu trạng thái chứng từ, audit, outbox nếu có và idempotency. Rollback toàn bộ khi một bước thất bại. Repo đang dùng DbContext như đơn vị công việc và chưa có interface `IUnitOfWork`.
- **Retry và phục hồi kết quả.** Bọc toàn bộ thao tác bằng `SqlInventoryPosting.RunAsync`, với transaction mở/đóng bên trong callback. Tái sử dụng `SqlDeadlockRetry` cho SQL 1205 tối đa hai lượt thử lại, nạp dữ liệu và kiểm tra lại toàn bộ. Giữ source và intent ổn định. Validation, thiếu tồn, backdating, xung đột và lỗi commit không rõ kết quả không tự retry. Sau kết quả không rõ, owner dùng committed idempotency record với key/nội dung/quyền hiện hành để phục hồi, và unique index của ledger tiếp tục ngăn ghi kép khi replay hết hạn.
- **Thứ tự liên mô-đun.** Khóa intent, tiếp đến kỳ nếu quy trình cần, requisition, demand và phụ thuộc reservation/allocation nếu có, rồi toàn bộ cặp stock theo thứ tự chuẩn. Reserve ở S4.5 và Release sau đó phải cùng khóa stock, cập nhật Reserved trong giao dịch sở hữu và giữ kiểm tra lịch sử hủy dưới khóa demand. S4.5 cần kiểm hai thứ tự thắng giữa Cancel và Reserve. Receipt/Transfer/Issue/Reversal sau này tự kiểm nguồn, quyền, phụ thuộc và tạo leg trước khi gọi engine. Luồng chuyển/đảo nhiều leg phải stage một lần trong cùng transaction.
- **S4.4.** Truy vấn read-only tiếp tục phân quyền `inventory.view` theo warehouse scope và sắp lịch sử `OccurredAt, Id`. Đọc vẫn trả riêng valid-key/missing-row và invalid reference. Hợp đồng API để trình bày tồn 0 vẫn cần chốt ở S4.4.
- **Giới hạn.** Quy tắc active warehouse/product, đơn vị cơ sở và nguồn tồn vận hành còn cần chốt cho workflow thật. SEC-01 và cổng BR-03 còn chặn dùng chung. Harness thử lỗi/audit/outbox/idempotency dùng môi trường cách ly, chưa thay thế kiểm thử bên trong handler nghiệp vụ tương lai. Dừng ở S4.3.

## Tệp thay đổi

- [StockBalance](../../src/backend/OfficeSupply.Domain/Inventory/StockBalance.cs), [port nội bộ](../../src/backend/OfficeSupply.Application/Features/Inventory/IInventoryTransaction.cs) và [posting errors](../../src/backend/OfficeSupply.Application/Features/Inventory/InventoryPostingException.cs).
- [InventoryTransaction](../../src/backend/OfficeSupply.Persistence/Inventory/InventoryTransaction.cs), [retry boundary](../../src/backend/OfficeSupply.Persistence/Inventory/SqlInventoryPosting.cs) và [DI](../../src/backend/OfficeSupply.Persistence/DependencyInjection.cs).
- [Domain tests](../../tests/OfficeSupply.Domain.Tests/StockBalanceTests.cs), [SQL concurrency](../../tests/OfficeSupply.Api.IntegrationTests/InventoryTransactionSqlTests.cs) và [SQL transaction harness](../../tests/OfficeSupply.Api.IntegrationTests/InventoryTransactionSqlTests.Transactions.cs). ARCHITECTURE và CHANGELOG tiếng Anh/Việt cùng báo cáo này.

