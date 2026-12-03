# S4.4 — Tra cứu tồn kho và lịch sử biến động

Ngày kiểm tra 01/12/2026.

**Hoàn tất T01–T10 trên SQL Server 2016 cách ly.** S4.4 không có hạng mục triển khai bị chặn. Các điều kiện phát hành dùng chung vẫn mở.

| Hạng mục | Kết quả triển khai |
| --- | --- |
| T01 | Đối chiếu S4.0–S4.3 và áp dụng ba quyết định được duyệt cho hợp đồng truy vấn, phạm vi lịch sử và bộ chọn. |
| T02 | Tái sử dụng `PermissionReader`, `WarehouseAccess`, liên kết phân công và điều kiện SQL theo kho. Chỉ quyền `inventory.view` cấp phạm vi tồn kho. |
| T03–T05 | Truy vấn EF chỉ đọc, chiếu DTO và tính khả dụng từ số dư SQL. Áp dụng bộ lọc và phạm vi trước khi đếm và phân trang. Thứ tự có khóa phụ để xử lý giá trị trùng. |
| T06 | Ba GET có OpenAPI và hợp đồng phân trang. Endpoint tra cứu dùng cùng phạm vi tồn kho. Không thêm migration cho S4.4. |
| T07–T08 | Hai màn tiếng Việt dùng Angular Material, điều hướng theo quyền, bộ lọc phân trang, tải lại và xử lý yêu cầu tìm kiếm cũ. Màn lịch sử chuyển cách hiển thị thời gian sang giờ Việt Nam. |

## Hợp đồng và phân quyền

- `GET /api/v1/stock-balances` trả các cặp kho–vật phẩm đã lưu, bao gồm số dư 0. Bản ghi có `item` và ba chuỗi `onHand`, `reserved`, `available` với đúng ba chữ số thập phân. `available = onHand − reserved`. Lọc theo kho, phòng ban, vật phẩm và mã hoặc tên. Mặc định sắp mã vật phẩm rồi ID kho và vật phẩm.
- `GET /api/v1/stock-movements` lọc theo kho, vật phẩm, loại và khoảng ngày Việt Nam `[from,to)`. Mặc định sắp thời điểm UTC và ID giảm dần. Trả ID bút toán, `item`, loại, số lượng có dấu, thời điểm UTC, loại chứng từ nguồn và ID gốc khi được phép. Chứng từ nguồn chờ phân quyền theo tài nguyên trước khi lộ định danh hoặc liên kết.
- `GET /api/v1/stock-balances/options` trả `id`, `code`, `name` theo `kind=warehouse|product` và `view=balance|movement`. Vật phẩm trong bộ chọn đến từ dữ liệu của màn và kho đã chọn trong phạm vi. Ba GET trả `items`, `page`, `pageSize`, `totalCount`. Mặc định 25, tối đa 100 dòng.
- `Assigned` đọc kho đang hoạt động đã phân công. `Department` yêu cầu nhân viên và phòng ban đang hoạt động và bao gồm kho đã ngừng trong phòng. `All` bao gồm mọi kho. Vật phẩm ngừng vẫn hiển thị trong lịch sử. Bộ lọc ngoài phạm vi trả trang rỗng. Thiếu quyền trả 403. Việc có phân công hoặc vai trò SystemAdmin riêng lẻ không cấp quyền tồn kho. [Hợp đồng API](../VI/docs/API-CONTRACTS.md) · [Bảo mật](../VI/docs/SECURITY.md) · [Thiết kế giao diện](../VI/docs/UI-DESIGN.md)

## Tệp chính

- Backend thêm [Application query port, handler và kiểu đọc](../../src/backend/OfficeSupply.Application/Features/Inventory), [Contracts](../../src/backend/OfficeSupply.Contracts/Inventory), [truy vấn EF](../../src/backend/OfficeSupply.Persistence/Inventory/InventoryQueries.cs), [API](../../src/backend/OfficeSupply.Api/Controllers/Inventory/InventoryQueriesController.cs) và đăng ký DI ở Application/Persistence. Tái sử dụng [điều kiện kho](../../src/backend/OfficeSupply.Persistence/Inventory/WarehouseStore.cs), [giải phạm vi](../../src/backend/OfficeSupply.Application/Features/Warehouses/WarehouseAccess.cs) và kiểu phân trang hiện có.
- Frontend thêm [màn hình, bộ chọn và HTTP client định kiểu](../../src/frontend/office-supply-web/src/app/features/inventory/stock), cập nhật [điều hướng và route guard](../../src/frontend/office-supply-web/src/app/app.routes.ts) cùng [màn tài khoản](../../src/frontend/office-supply-web/src/app/features/auth/account.ts). Tái sử dụng định dạng chuỗi số lượng và thời điểm Việt Nam. HTTP client định kiểu theo hợp đồng JSON hiện có của dự án.
- Kiểm thử tại [SQL/API](../../tests/OfficeSupply.Api.IntegrationTests/InventoryQueryApiTests.cs) và [Playwright](../../src/frontend/office-supply-web/e2e/inventory.spec.ts). Cập nhật API, bảo mật, UI và changelog tiếng Anh/Việt.

## Kiểm tra T09–T10

- `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, build với `-warnaserror`, `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` và EF `migrations has-pending-model-changes` đạt. Build có 0 cảnh báo, 0 lỗi. `dotnet test --solution OfficeSupplyManagement.slnx --no-build` đạt **264/264**, gồm 119 Domain, 59 Application, 6 Architecture và 80 API Integration. Suite dùng các catalog LocalDB cách ly cho S4.1–S4.4 và TEST được cấp cho hồi quy Sprint 0–3.
- Ca API S4.4 xác nhận SQL trả đúng `6.876 − 1.125 = 5.751` và giữ nguyên `999999999999999.999`. Kiểm quyền Assigned, Department, All, thiếu quyền, hủy phân công trong cùng phiên, trang và tổng dòng theo phạm vi, ranh giới ngày, bút toán cùng thời điểm, bản ghi đã ngừng và ID gốc bị ẩn. GET lặp lại giữ nguyên ảnh chụp dữ liệu tồn, ledger và các chỉ dấu audit, outbox, cấp số và idempotency. OpenAPI công bố đúng ba GET. Lượt đầu fixture vướng yêu cầu đổi mật khẩu lần đầu. Sau khi đặt đúng trạng thái tài khoản kiểm thử, toàn bộ suite đạt.
- `npm ci`, Angular build, lint, Prettier, `npm test -- --watch=false` và `npm run e2e -- --workers=1 --timeout=90000` đạt với **25/25 Vitest** và **36/36 Playwright** (giả lập API). npm ci báo bốn install script chưa có allow-list. NuGet transitive audit và npm audit trả 0 lỗ hổng. Công cụ kiểm tra gồm .NET SDK 11.0.100, Node 24.22.3, npm 11.19.1 và Git 2.30.0.
- Chromium chạy ứng dụng Angular bản build qua HTTPS, đăng nhập, đổi mật khẩu lần đầu rồi đọc hai màn qua API thật. Xác minh tồn khả dụng `3,375`, chọn kho/vật phẩm trong phạm vi, kho ngoài quyền trả 0 kết quả, lịch sử hiện `-1,250` lúc 00:00 giờ Việt Nam trên trình duyệt đặt ở Los Angeles, và khoảng ngày loại đúng biến động trước mốc. Hash của số dư và ledger giữ nguyên qua các thao tác.
- SQL Server LocalDB `13.0.4001.0`, compatibility 130, 20 migration. Trace EF của trang tồn có hai truy vấn tồn kho là đếm và đọc trang bằng `OFFSET`. Actual plan của SELECT đại diện lọc kho/vật phẩm/ngày trên fixture nhỏ dùng seek tại `PK_StockBalances`, `PK_UserWarehouseAssignments` và `IX_StockMovements_WarehouseId_ProductId_OccurredAt_Id`. Lịch sử đọc thêm cột qua PK ledger. Mỗi operator nêu trên ghi nhận 2 logical reads ở mẫu này. Không thêm index. Kết quả chỉ áp dụng cho fixture cách ly.
- `git status --short` chạy được. Checkout chưa có commit nền, nên các tệp hiện dưới dạng untracked và chưa thể đối chiếu với baseline Git.

## Giới hạn và bàn giao S4.5

- Lịch sử hiển thị đơn vị hiện hành của vật phẩm và ghi rõ trên bảng. Ledger S4.2 không lưu snapshot đơn vị. Cần chốt D08 và xử lý các dòng nhu cầu lệch đơn vị dưới khóa trước khi bật luồng ghi kho.
- Bản kế hoạch S4.0 cũ đặt Reserve ở S4.4. Hồ sơ S4.4 hiện hành dành S4.4 cho tra cứu. Quyết định D05/D07 và thử cạnh tranh của Reserve vẫn cần xử lý ở phạm vi ghi tiếp theo.
- Cổng BR-03 cần kiểm hai thứ tự thắng giữa Hủy và Giữ hàng. Giữ/nhả hàng phải dùng khóa cặp kho–vật phẩm theo S4.3, kiểm nhu cầu và tồn khả dụng trong giao dịch sở hữu. SEC-01 và nền schema còn thiếu trên database chính tiếp tục chặn dùng chung. S4.4 dừng ở luồng chỉ đọc. [Thiết kế Sprint 4](SPRINT-04-READINESS.md) · [Giao dịch tồn kho S4.3](SPRINT-04-03-INVENTORY-TRANSACTION.md)
