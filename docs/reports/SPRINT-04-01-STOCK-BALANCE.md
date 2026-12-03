# S4.1 — Nền tảng StockBalance

Ngày kiểm tra 01/12/2026.

**S4.1 hoàn tất trên môi trường cách ly.** T01–T09 đã hoàn thành. Điều kiện rollout dùng chung vẫn mở.

## Hạng mục thực hiện

| Hạng mục | Kết quả |
| --- | --- |
| T01 · Rà điều kiện | Rà baseline S4.0 và mã nguồn hiện hành. D02 về trả tồn 0 khi thiếu bản ghi vẫn là đề xuất. SQL dùng chung tiếp tục vướng SEC-01 và cổng tương thích hủy S3.8. [Báo cáo S4.0](SPRINT-04-READINESS.md) |
| T02–T03 · Domain | `StockBalance` dùng cặp WarehouseId/ProductId bất biến, hàm `CreateZero` tạo đối tượng zero với audit UTC. Materialization kiểm tra số không âm, tối đa `999999999999999.999`, scale ≤ 3 và `Reserved <= OnHand`. Available lấy chính xác từ `OnHand - Reserved`. Với hai toán hạng hợp lệ, phép trừ không thể tràn. |
| T04–T05 · EF và SQL | Mapping dùng PK ghép, hai FK bắt buộc Restrict, trường audit chuẩn, `decimal(18,3)`, CHECK `OnHand >= Reserved AND Reserved >= 0` và rowversion SQL làm concurrency token. Available tính tại domain. Bảng không có ID thay thế hoặc unique index trùng PK. |
| T06 · Persistence | `IStockBalanceReader` và EF adapter scoped với DbContext hiện có. Tra cứu bằng hai ID trong một truy vấn AsNoTracking. Kết quả phân biệt tham chiếu thiếu với cặp có tham chiếu hợp lệ nhưng chưa có hàng số dư. Caller phải kiểm quyền kho trước khi gọi. Adapter không tạo hàng, thay đổi tồn hoặc commit. Repo chưa có interface `IUnitOfWork`. DbContext và giao dịch do Persistence sở hữu theo mã hiện hành. |
| T07 · Migration | EF sinh `20261201011518_AddStockBalances` và snapshot. SQL Up chỉ tạo bảng, index ProductId phục vụ FK và ghi EF migration history. Hai FK Restrict sinh `ON DELETE NO ACTION` trên SQL Server. Script không seed tồn đầu. |
| T08–T09 · Xác minh | Xem kết quả lệnh, kiểm thử và điều kiện bàn giao bên dưới. |

## Bằng chứng và kết quả lệnh

- `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, build solution với `--no-restore -warnaserror` và `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` đạt. Build cuối có 0 warning và 0 error. Lượt đầu phát hiện hai tham số actor sai kiểu trong fixture và line ending CRLF của file EF sinh trên Windows. Đã sửa fixture, chuẩn hóa LF và kiểm tra lại.
- `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build` báo snapshot khớp. Sinh và rà SQL idempotent cho cài mới, baseline và nâng cấp. `sqlcmd -b -I` chạy cài mới trên `QLVPP_S41_93947b0014_Clean` và nâng từ 18 lên 19 migration trên `QLVPP_S41_93947b0014_Upgrade`, cùng SQL Server 2016 LocalDB `13.0.4001.0`, compatibility 130. Chạy lại script nâng cấp thành công. SHA-256 của 13 bảng mẫu Identity, Organization, Catalog, Warehouse, Requisition và Audit giữ nguyên. Cả hai catalog có đúng một unique index của StockBalances là PK. Sau test, số hàng balance còn lại là 0.
- `dotnet test --solution OfficeSupplyManagement.slnx --no-build` đạt 218, gồm 92 Domain, 59 Application, 6 Architecture và 61 API Integration. Có 13 ca Domain StockBalance và 1 test SQL Server mới. Tổng lỗi 0, skip 0. Test SQL thực chạy kiểm tra cặp khóa trùng/hợp lệ, FK sai, xóa Warehouse/Product đang được tham chiếu, CHECK khi ghi thẳng SQL, tràn `decimal(18,3)`, kiểu rowversion và EF từ chối phiên bản cũ. Đọc lại xác nhận dữ liệu thắng được giữ.
- `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check` và `npm test -- --watch=false` đạt. Vitest 25/25. `npm run e2e -- --workers=1 --timeout=90000` đạt 34/34 trên bộ Playwright giả lập hiện hữu. npm ci báo bốn script cài đặt chưa có trong allow-list và vẫn thành công.
- `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` không tìm thấy dependency có lỗ hổng từ nguồn kiểm tra. `npm audit --audit-level=high --fetch-retries=0` báo 0 lỗ hổng.
- SQL metadata chỉ đọc xác nhận `VPP_VIBE_DB` vẫn có 5 migration và `VPP_VIBE_TEST_DB` vẫn có 18. Migration StockBalances chỉ áp dụng trong hai catalog LocalDB cách ly.

Ca SQL StockBalance dùng fixture rollback trong catalog LocalDB cách ly. Các ca hồi quy Sprint 0–3 dùng TEST baseline 18 migration. `QLVPP_SQL_STOCK_BALANCE_TEST_CONNECTION_STRING` phải trỏ tới LocalDB `QLVPP_S41_…` và catalog thử đã migration; integration test từ chối các đích khác.

## Phạm vi và bàn giao

- **Thiếu bản ghi số dư** hiện trả tham chiếu hợp lệ cùng `Balance=null`. ID không tồn tại trả `ReferencesExist=false`. Caller của API tương lai phải từ chối yêu cầu ngoài phạm vi trước khi tra cứu. Cách trả tồn 0 ở API và việc khởi tạo bền vững chưa chốt trong D02. Hàm tạo zero chỉ khởi tạo đối tượng, các FK kiểm tham chiếu nếu giao dịch được duyệt sau này lưu nó.
- **RowVersion** phát hiện thao tác ghi dùng phiên bản cũ của một hàng. Khóa dải cho cặp chưa có, khởi tạo đồng thời và bất biến liên hàng thuộc S4.3. S4.3 dùng transaction cùng DbContext cho ledger/balance và tác động phụ, kiểm khóa hàng và khóa dải trước khi đưa vào ghi thật.
- **S4.2** nhận nền tảng composite key và quantity invariant để thiết kế StockMovement bất biến, khóa nguồn durable và kiểu movement đã duyệt. Kế hoạch bàn giao theo thứ tự S4.2 StockMovement, S4.3 Transaction Engine, S4.4 query, như phạm vi S4.1 hiện hành.
- **Dùng chung còn bị chặn.** `RequisitionCancellationBoundary` hiện chỉ chấp nhận 18 migration và schema cũ. Schema mới sẽ làm hủy yêu cầu fail-closed. Chỉ rollout sau khi xử lý cổng tương thích/hậu cần theo S4.5 và SEC-01, với phê duyệt migration riêng. S4.1 không sửa guard.
- Công việc dừng ở S4.1. Kiểm tra Git working tree không thực hiện được do workspace thiếu `.git`.

## Tệp thay đổi

- [Domain StockBalance](../../src/backend/OfficeSupply.Domain/Inventory/StockBalance.cs) và [cấu hình quyền truy cập nội bộ cho Domain.Tests](../../src/backend/OfficeSupply.Domain/OfficeSupply.Domain.csproj).
- [Reader port](../../src/backend/OfficeSupply.Application/Features/Inventory/IStockBalanceReader.cs), [kết quả tra cứu](../../src/backend/OfficeSupply.Application/Features/Inventory/StockBalanceLookup.cs), [EF adapter](../../src/backend/OfficeSupply.Persistence/Inventory/StockBalanceReader.cs) và [DI](../../src/backend/OfficeSupply.Persistence/DependencyInjection.cs).
- [EF mapping](../../src/backend/OfficeSupply.Persistence/Configurations/StockBalanceConfiguration.cs), [migration](../../src/backend/OfficeSupply.Persistence/Migrations/20261201011518_AddStockBalances.cs), [designer](../../src/backend/OfficeSupply.Persistence/Migrations/20261201011518_AddStockBalances.Designer.cs) và [model snapshot](../../src/backend/OfficeSupply.Persistence/Migrations/OfficeSupplyDbContextModelSnapshot.cs).
- [Domain tests](../../tests/OfficeSupply.Domain.Tests/StockBalanceTests.cs), [SQL Server test](../../tests/OfficeSupply.Api.IntegrationTests/StockBalanceSqlTests.cs), DATA-SCHEMA và CHANGELOG tiếng Anh/Việt, cùng báo cáo này.

