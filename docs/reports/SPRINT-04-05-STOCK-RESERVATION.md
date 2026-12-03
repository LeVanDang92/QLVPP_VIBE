# S4.5 — Giữ hàng kho trung tâm

Ngày kiểm tra 01/12/2026.

**Hoàn tất T01–T13 trên SQL Server 2016 cách ly.** Điều kiện phát hành dùng chung vẫn mở.

## Triển khai

| Hạng mục | Kết quả |
| --- | --- |
| T01–T03 | Dùng nền S4.0–S4.4, quy tắc danh mục đã được duyệt và BR-03. Thêm bảng `inventory.StockReservations` bằng EF Core. |
| T04–T06 | Chỉ nhận dòng của yêu cầu Approved thuộc phòng đang hoạt động, với vật phẩm và đơn vị hiện hành còn hoạt động và khớp đơn vị đã chốt. Dùng phân loại kho trung tâm và kiểm lượng còn cần, tồn khả dụng cùng độ khớp giữa Reserved và tổng lượng đang giữ. |
| T07–T09 | Dùng khóa cha chung với Hủy, kể cả lần giữ đầu tiên. Tái sử dụng khóa PK ghép của StockBalance. Mọi lần từng giữ hàng đều chặn hủy, kể cả khi đã nhả hết. |
| T10–T11 | Thêm audit và idempotency trong giao dịch sở hữu. API POST yêu cầu `requisitions.consolidate All`, CSRF và khóa UUID, trả 201 và ETag. Ma trận hiện chưa duyệt sự kiện giữ hàng. |

- Migration `20261201061816_AddStockReservations` thêm một bảng, hai FK Restrict, hai index không unique, một CHECK và rowversion. Dùng Guid v7, ba lượng `decimal(18,3)` và cột audit chuẩn. ActiveHeld được tính từ ba lượng. ProductId lấy từ RequisitionItem. Chấp nhận nhiều lần giữ hợp lệ trên cùng dòng.
- Giao dịch lấy khóa intent, kiểm quyền, khóa yêu cầu, đọc lại dòng và giữ trạng thái danh mục bằng Serializable, rồi khóa cặp kho–vật phẩm. SQL kiểm tổng lượng đang giữ trên mọi kho theo dòng và đối soát Reserved theo kho–vật phẩm. Tăng Reserved bằng hành vi domain. Kết quả thiếu hàng không tạo balance. OnHand, StockMovement và trạng thái yêu cầu giữ nguyên.
- Hủy tiếp tục khóa kỳ trước yêu cầu và kiểm tra lịch sử của mọi dòng dưới khóa yêu cầu chung. Reserve không phụ thuộc kỳ nên lấy khóa yêu cầu trực tiếp. Schema S3.8–S4.4 đã biết vẫn cho hủy theo điều kiện hiện có. S4.5 kiểm bảng StockReservations. Unknown schema hoặc thiếu metadata sẽ chặn. Các thành phần OpenPurchase và Fulfilled chỉ vắng trong schema S4.5 đã xác minh.
- API chuẩn hóa lượng khi hash theo dòng, kho và lượng. Cùng khóa chỉ trả lại kết quả đã commit nếu còn quyền, trong thời gian lưu bảy ngày. Sau khi hết hạn, cùng khóa có thể đại diện một lần giữ mới nếu vẫn đủ tồn và nhu cầu. Khi không rõ commit đã thành công, gọi lại bằng chính khóa và nội dung cũ trong thời gian lưu. Tự thử lại tối đa hai lần chỉ với SQL deadlock 1205. [Hợp đồng API](../VI/docs/API-CONTRACTS.md)

## Kiểm tra T12–T13

- Clean và upgrade đều chạy trên LocalDB engine SQL Server 2016 `13.0.4001.0`, compatibility 130 và có 21 migration. Chạy lại script nâng cấp thành công. Hash các kho seed, đơn vị và grant quyền giống nhau trước và sau. Kiểm tra EF xác nhận snapshot đồng bộ. Metadata xác nhận hai index không unique, hai FK NO ACTION và CHECK đang bật. Sau hồi quy, catalog Upgrade còn 0 reservation fixture. Migration chỉ được áp dụng trên catalog cách ly.
- 20 ca riêng S4.5 chạy trên SQL thật. Hai phiên tranh cùng tồn hoặc cùng nhu cầu chỉ có một lần giữ thành công khi tổng vượt trần. Cùng key trả lại đúng một lần giữ. Cặp kho–vật phẩm khác hoàn tất trong lúc phiên đầu còn giữ khóa. SQL DMV xác nhận lượt chờ ở cả hai thứ tự Hủy và Giữ. Hủy thắng thì Reserve từ chối trạng thái Cancelled. Reserve thắng thì Hủy đọc thấy phụ thuộc và trả 409. Bản ghi đã nhả hết ở dòng khác vẫn chặn hủy.
- Lượt kiểm thử cạnh tranh đầu phát hiện SELECT idempotency giữ khóa khoảng dưới Serializable và truy vấn tổng theo dòng có thể quét bản ghi của dòng khác. Dùng khóa intent có sẵn và đọc theo đúng khóa idempotency/dòng để cặp không liên quan tiếp tục chạy đồng thời. Các thử nghiệm giữ khóa qua điểm trước commit, quan sát phiên chờ bằng DMV và đọc lại dữ liệu đã commit từ phiên thứ ba.
- SQL CHECK từ chối số lượng và counter sai. Fixture có giữ hàng từ kho khác vẫn được tính vào nhu cầu. Gây lỗi audit SQL, lỗi sau khi flush reservation/balance và lỗi sau khi lưu idempotency đều rollback toàn bộ. Deadlock SQL 1205 sau flush buộc chạy lại giao dịch và từ chối vật phẩm vừa bị ngừng. API thật kiểm CSRF, SystemAdmin thiếu quyền, sửa ID, thu hồi quyền trước replay, ETag và OpenAPI. Đối soát số lượng đã giữ, tồn thực tế, số bút toán, trạng thái yêu cầu và audit/idempotency.
- `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, build `-warnaserror`, `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` và toàn bộ `dotnet test --solution OfficeSupplyManagement.slnx --no-build` đạt. Build có 0 cảnh báo và 0 lỗi. Tổng **286/286**, gồm 121 Domain, 59 Application, 6 Architecture và 100 API Integration. Không lỗi hoặc skip.
- `npm ci`, build, lint, Prettier, **25/25 Vitest** và **36/36 Playwright** giả lập đều đạt trên lockfile cuối. npm ci có cảnh báo bốn install script chưa có allow-list. Công cụ kiểm tra gồm .NET SDK 11.0.100, Node 24.22.3, npm 11.19.1 và Git 2.30.0.
- NuGet audit tất cả dependency trực tiếp và gián tiếp không báo lỗ hổng. Lượt npm audit đầu phát hiện lỗi critical Windows trong `cross-spawn`. Cập nhật chính xác bản ghi transitive trong lockfile từ 7.0.6 lên 7.1.2. npm audit chạy lại báo 0 lỗ hổng. [GHSA-ghv9-86vm-4v8m](https://github.com/advisories/GHSA-ghv9-86vm-4v8m)
- `git status --short` cho thấy checkout chưa có commit nền, các tệp đang untracked. Các phép so sánh migration và lockfile dùng trực tiếp snapshot hoặc bản trước thay đổi.

## Tệp thay đổi

- [StockReservation](../../src/backend/OfficeSupply.Domain/Inventory/StockReservation.cs), [StockBalance](../../src/backend/OfficeSupply.Domain/Inventory/StockBalance.cs), [EF mapping](../../src/backend/OfficeSupply.Persistence/Configurations/StockReservationConfiguration.cs), [migration](../../src/backend/OfficeSupply.Persistence/Migrations/20261201061816_AddStockReservations.cs), designer và snapshot.
- [Handler và port](../../src/backend/OfficeSupply.Application/Features/Inventory), [store và khóa tồn](../../src/backend/OfficeSupply.Persistence/Inventory), [khóa yêu cầu và cổng hủy](../../src/backend/OfficeSupply.Persistence/Procurement), [DTO](../../src/backend/OfficeSupply.Contracts/Inventory), [controller](../../src/backend/OfficeSupply.Api/Controllers/Inventory/StockReservationsController.cs), policy và đăng ký DI.
- [SQL/API tests](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.cs), [kiểm tra rollback và deadlock](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.Safety.cs), [domain tests](../../tests/OfficeSupply.Domain.Tests/StockReservationTests.cs). Cập nhật hợp đồng, bảo mật, schema, kiến trúc và changelog tiếng Anh/Việt.
- [Lockfile Angular](../../src/frontend/office-supply-web/package-lock.json) đổi phiên bản transitive cho cổng kiểm tra bảo mật.

## Bàn giao

- **S4.6.** Dùng thứ tự khóa intent → yêu cầu → nhu cầu và reservation → stock. Đọc lại version và phần đang giữ, cập nhật ReleasedQuantity và Reserved cùng giao dịch. Giữ bản ghi để tiếp tục bảo vệ BR-03. Cần duyệt hợp đồng nhả toàn bộ hay một phần và sự kiện nếu có.
- **S4.7.** Chiếu thiếu hàng theo công thức Requested − Fulfilled − ActiveHeld − OpenPurchase, với phạm vi `requisitions.consolidate`. Đọc dữ liệu nhất quán theo phạm vi và giữ độ chính xác decimal.
- **S5/S6.** Trước khi bật phân bổ mua, nhận hàng hoặc xuất đáp ứng, phải bổ sung nguồn OpenPurchase/Fulfilled thực, kiểm lịch sử từng phụ thuộc khi hủy và dùng chung thứ tự khóa. SEC-01, schema môi trường dùng chung và quy tắc đổi đơn vị cơ sở sau khi phát sinh lịch sử vẫn là điều kiện phát hành.
