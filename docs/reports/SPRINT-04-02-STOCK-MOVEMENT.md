# S4.2 — Ledger biến động tồn kho bất biến

Ngày kiểm tra 01/12/2026.

**S4.2 hoàn tất trên môi trường cách ly.** T01–T11 đã hoàn thành trong phạm vi ledger. Rollout dùng chung tiếp tục bị chặn.

## Hạng mục thực hiện

| Hạng mục | Kết quả |
| --- | --- |
| T01 · Điều kiện | Đối chiếu ADR-03, D10 và S4.1. Người dùng duyệt bộ mã, mapping và quyền SQL SELECT/INSERT với principal migration riêng. [S4.0](SPRINT-04-READINESS.md) · [S4.1](SPRINT-04-01-STOCK-BALANCE.md) |
| T02–T03 · Domain | Guid v7 do ứng dụng tạo, chỉ có metadata lúc tạo, UTC, `QuantityDelta` có dấu và khác 0. Kiểm biên `decimal(18,3)`, scale, dấu, ID nguồn và cặp loại/leg. |
| T04–T07 · SQL và EF | StockMovements có FK tới Warehouse/Product và self-FK đảo với Restrict. Hai unique index độc lập bảo vệ khóa nguồn và chỉ cho một tham chiếu đảo khác null trên mỗi bút toán gốc. SQL CHECK chặn tự đảo, sai dấu, sai mapping, source ID rỗng và offset khác UTC. Index lịch sử theo kho/vật phẩm/thời điểm/ID và thời điểm/kho. |
| T08 · Persistence | Adapter scoped dùng DbContext hiện có. `Stage` yêu cầu transaction đang hoạt động và thêm bút toán vào ChangeTracker. `FindAsync` đọc theo WarehouseId và movement ID, dùng AsNoTracking. Caller xác minh quyền kho trước khi đọc. Adapter không gọi SaveChanges hoặc commit. Repo hiện dùng DbContext làm đơn vị công việc, chưa có interface `IUnitOfWork`. |
| T09 · Migration | `20261201021918_AddStockMovements` và snapshot sinh bằng EF. SQL nâng cấp chỉ tạo ledger, CHECK, FK, index và ghi lịch sử migration. Không seed ledger. |
| T10–T11 · Kiểm thử và bàn giao | Xem kết quả chạy và điều kiện bàn giao bên dưới. |

## Quy ước đã duyệt

`MovementType`, `SourceType` và `Leg` lưu bằng `nvarchar(32)`. Mỗi lần ghi giữ SourceId của chứng từ và SourceItemId của dòng.

| SourceType | MovementType | Leg | Dấu |
| --- | --- | --- | --- |
| GoodsReceipt | Receipt | Single | Dương |
| StockTransfer | TransferOut | Source | Âm |
| StockTransfer | TransferIn | Destination | Dương |
| StockIssue | Issue | Single | Âm |
| Stocktake | StocktakeAdjustment | Single | Dương hoặc âm |
| Loại nguồn của bút toán gốc | Reversal | ReverseSingle, ReverseSource hoặc ReverseDestination tương ứng | Dương hoặc âm |

Ledger lưu tham chiếu đảo và giữ định danh chứng từ/dòng gốc theo hợp đồng. Mapping tại S4.2 kiểm tra hình dạng của bản ghi. Workflow đảo tương lai phải đọc bản ghi gốc để đối chiếu định danh và leg, xác minh điều kiện đảo, tính lượng bù và kiểm tra phụ thuộc. Reservation và release thuộc lượng giữ. [Schema](../DATA-SCHEMA.md)

## Kiểm tra đã chạy

- `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, `dotnet build OfficeSupplyManagement.slnx --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false -warnaserror` và `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` đạt. Build có 0 warning và 0 error. EF `migrations has-pending-model-changes` xác nhận snapshot khớp.
- Sinh SQL bằng `dotnet tool run dotnet-ef migrations script --idempotent` cho clean, baseline và upgrade. Rà script trước khi chạy `sqlcmd -b -I` trên LocalDB SQL Server 2016 `13.0.4001.0`, compatibility 130. Catalog `QLVPP_S42_e9f9658ca4_Clean` cài mới thành công và `QLVPP_S42_e9f9658ca4_Upgrade` nâng từ 19 lên 20 migration. Chạy lại upgrade thành công. SHA-256 của 14 bảng mẫu, gồm Warehouse, Product, Requisition và StockBalance, giữ nguyên. Metadata xác nhận thứ tự cột index, filter đảo, 5 CHECK hoạt động và 3 FK NO ACTION.
- `dotnet test --solution OfficeSupplyManagement.slnx --no-build` đạt 245, gồm 117 Domain, 59 Application, 6 Architecture và 63 API Integration. Không lỗi hoặc skip. Có 25 ca domain ledger và 2 ca SQL Server ledger mới. SQL thử trực tiếp dấu sai, delta zero/tràn, khóa trùng với SourceId khác, hai leg cùng dòng, null reversal, đảo trùng, tham chiếu sai, tự tham chiếu và xóa bản ghi được tham chiếu. Hai kết nối riêng tranh chấp cùng khóa nguồn. DMV xác nhận lượt hai chờ, sau khi lượt đầu commit thì SQL trả 2601 cho lượt hai, kết nối thứ ba đếm đúng một hàng.
- Principal thử được cấp SELECT/INSERT trong transaction LocalDB. Kiểm tra quyền hiệu lực xác nhận có SELECT/INSERT và thiếu UPDATE/DELETE. Truy vấn sau suite cho thấy còn 0 movement fixture, 0 principal thử và một StockBalance mẫu giữ nguyên `OnHand=0`, `Reserved=0`. Test ledger dùng `QLVPP_SQL_STOCK_MOVEMENT_TEST_CONNECTION_STRING` trỏ đến catalog LocalDB S4.2. Test balance dùng catalog S4.1 riêng. Hồi quy Sprint 0–3 dùng `VPP_VIBE_TEST_DB` baseline.
- `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false` và `npm run e2e -- --workers=1 --timeout=90000` đạt. Vitest 25/25 và Playwright giả lập 34/34. npm ci có cảnh báo bốn install script chưa có allow-list.
- `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` và `npm audit --audit-level=high --fetch-retries=0` báo 0 lỗ hổng từ nguồn kiểm tra. Chỉ đọc metadata SQL dùng chung. `VPP_VIBE_DB` giữ 5 migration và `VPP_VIBE_TEST_DB` giữ 18.

## Giới hạn và bàn giao S4.3

- Adapter chỉ có append và read. Bảo vệ trước thao tác SQL của ứng dụng dựa vào quyền SELECT/INSERT đã duyệt, với principal migration riêng. Migration không cấp quyền trên môi trường dùng chung. Phải xác minh quyền hiệu lực của principal chạy thật theo SEC-01. Tài khoản đặc quyền vẫn có thể sửa SQL trực tiếp vì thiết kế dùng phân quyền thay cho trigger. [Bảo mật](../SECURITY.md)
- S4.3 sở hữu transaction cùng scoped DbContext để khóa kho/vật phẩm, kiểm tra thời điểm theo BR-07, tính số dư, stage 1 hoặc nhiều dòng ledger, rồi ghi balance, audit/outbox/idempotency được yêu cầu và commit cùng nhau. Cần kiểm thử rollback sau từng pha, hai leg chuyển kho và tranh chấp khởi tạo balance.
- S4.2 chứng minh unique bền vững của ledger và giới hạn ở cùng một bút toán vật lý. Hệ quả đối với balance, tính nguyên tử ledger/balance, lựa chọn chứng từ nguồn thật và phạm vi quyền API thuộc các mốc tiếp theo.
- Giữ rollout dùng chung bị chặn cho tới khi xử lý SEC-01 và cập nhật cổng hủy theo S4.5. Schema mới sẽ làm guard S3.8 fail-closed. Dừng tại S4.2. Workspace không có metadata `.git` để kiểm tra diff theo commit.

## Tệp thay đổi

- [StockMovement](../../src/backend/OfficeSupply.Domain/Inventory/StockMovement.cs), [MovementType](../../src/backend/OfficeSupply.Domain/Inventory/StockMovementType.cs), [SourceType](../../src/backend/OfficeSupply.Domain/Inventory/StockMovementSourceType.cs) và [Leg](../../src/backend/OfficeSupply.Domain/Inventory/StockMovementLeg.cs).
- [Persistence port](../../src/backend/OfficeSupply.Application/Features/Inventory/IStockMovementStore.cs), [EF adapter](../../src/backend/OfficeSupply.Persistence/Inventory/StockMovementStore.cs), [mapping](../../src/backend/OfficeSupply.Persistence/Configurations/StockMovementConfiguration.cs) và [DI](../../src/backend/OfficeSupply.Persistence/DependencyInjection.cs).
- [Migration](../../src/backend/OfficeSupply.Persistence/Migrations/20261201021918_AddStockMovements.cs), [designer](../../src/backend/OfficeSupply.Persistence/Migrations/20261201021918_AddStockMovements.Designer.cs) và [snapshot](../../src/backend/OfficeSupply.Persistence/Migrations/OfficeSupplyDbContextModelSnapshot.cs).
- [Domain tests](../../tests/OfficeSupply.Domain.Tests/StockMovementTests.cs), [SQL Server tests](../../tests/OfficeSupply.Api.IntegrationTests/StockMovementSqlTests.cs), DATA-SCHEMA, SECURITY và CHANGELOG tiếng Anh/Việt, cùng báo cáo này.

