# S4.7 — Độ bao phủ nhu cầu và thiếu hàng

Ngày kiểm tra 01/12/2026.

**Hoàn tất T01–T10 trên SQL Server 2016 cách ly.**

| Hạng mục | Kết quả triển khai |
| --- | --- |
| T01–T03 | Áp dụng quyết định D11 đã duyệt. Truy vấn từng dòng Approved, kể cả kỳ đóng. SQL cộng lượng còn giữ theo RequisitionItemId trên mọi kho. |
| T04–T05 | Dùng chung biểu thức lượng còn giữ và phép tính domain giữa Tra cứu thiếu và Giữ hàng. Xác minh nguồn mua và hoàn thành chưa có trước khi trả hai thành phần bằng 0. |
| T06–T08 | Kiểm cùng một tập dữ liệu với Serializable, quyền điều phối hiện hành, bộ lọc tài nguyên, bộ lọc trạng thái thiếu, phân trang và OpenAPI chỉ đọc. |

## Công thức và hợp đồng

- `ActiveHeld = Quantity − ConsumedQuantity − ReleasedQuantity`. `Reserved` của dòng là tổng ActiveHeld của các reservation của dòng, bao gồm lượng còn giữ tại kho đã ngừng. `Shortage = Requested − Fulfilled − Reserved − OpenPurchase`. Tồn vật lý đang khả dụng chỉ tham gia khi tạo một lần giữ hợp lệ.
- Kiểm Requested dương, các thành phần không âm và tổng không vượt Requested. Dữ liệu sai trong tập đã được cấp quyền và lọc theo tài nguyên trả 409 `DEMAND_COVERAGE_INCONSISTENT` trước khi lọc trạng thái thiếu, đếm hoặc phân trang. Cột số lượng trả về là chuỗi đúng ba chữ số. Giữ hàng tiếp tục kiểm cùng công thức và tồn khả dụng dưới các khóa ghi đã có.
- `GET /api/v1/consolidations/shortages` cần `requisitions.consolidate All`. Bộ lọc gồm kỳ, phòng ban, vật phẩm và yêu cầu. `shortageStatus=shortage|covered|all`, mặc định chỉ dòng thiếu dương. Sắp số yêu cầu tăng hoặc giảm, ID dòng tăng để phân xử trùng. Có thông tin kỳ, phòng, vật phẩm và đơn vị đã chốt trên dòng. Các mã đủ điều kiện ở dòng giúp UI giải thích catalog đã ngừng hoặc đơn vị đã đổi. [Hợp đồng API](../VI/docs/API-CONTRACTS.md)
- Giao dịch Serializable bao gồm kiểm quyền, xác minh schema, kiểm dữ liệu, đếm và đọc trang. SQL đọc bằng AsNoTracking, khóa chia sẻ và tổng hợp theo dòng trước khi chiếu trang. Retry toàn bộ truy vấn khi SQL deadlock theo giới hạn hiện có. SQL Server 2016 kiểm thử và `VPP_VIBE_DB` cùng compatibility 130, đều tắt RCSI và snapshot. Metadata database chính được đọc riêng.

## Kiểm tra T09–T10

- Chín ca SQL/API S4.7 đạt trên LocalDB SQL Server 2016 `13.0.4001.0`. Xác nhận dòng chưa giữ, nhiều reservation theo dòng và kho, thiếu bằng 0, số đã tiêu thụ/nhả, nhả toàn bộ, dòng cùng vật phẩm nhưng khác yêu cầu, độ chính xác tới `0.001` tại giới hạn decimal(18,3), số liệu vượt nhu cầu và counter âm có tổng hợp lệ giả. Counter âm được tạo và phục hồi trên catalog cách ly để thử kiểm tra tính toàn vẹn.
- Phiên đọc chờ đến khi giữ hoặc nhả commit. DMV còn xác nhận lệnh giữ chờ trong lúc truy vấn đã đếm nhưng chưa lấy trang. Sau khi lệnh giữ commit, GET mới thấy dòng đủ lượng và loại đúng theo bộ lọc. API kiểm quyền đối với khách chưa đăng nhập, SystemAdmin có phân kho, quyền Department và grant bị thu hồi. OpenAPI công bố một GET với năm trường lượng kiểu string. GET lặp lại giữ nguyên hash dữ liệu nghiệp vụ.
- Với 2.049 reservation fixture, gồm 2.048 ở một dòng ngoài bộ lọc, truy vấn SQL thực của trang một dòng có `SUM`, `OFFSET/FETCH` và tổng ba lệnh dữ liệu là kiểm sai lệch, đếm, đọc trang. Plan ban đầu dùng hai clustered scan với 40 logical reads mỗi operator. Dùng seek theo chỉ mục sẵn có `IX_StockReservations_RequisitionItemId_WarehouseId` cho truy vấn tương quan giảm còn 3 logical reads mỗi seek trên cùng mẫu. Hai clustered seek lấy các cột cần thiết. Không thêm index và chưa đo tải môi trường dùng chung.
- Hai ca domain kiểm cả ba thành phần độ bao phủ, gồm mô phỏng nhận hàng chuyển OpenPurchase sang Reserved và xuất giao chuyển Reserved sang Fulfilled. Hai phép chuyển giữ nguyên Shortage và kiểm giới hạn thập phân. Đây là kiểm thử công thức.
- `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, build với `-warnaserror`, `dotnet format --no-restore --verify-no-changes` và kiểm snapshot EF đều đạt. Build có 0 cảnh báo và 0 lỗi. Toàn bộ backend **311/311** gồm 125 Domain, 59 Application, 6 Architecture và 121 API Integration. Không lỗi hoặc skip ở lượt cuối. Đã sửa các vấn đề ở fixture quyền và cách đọc XML của lượt đầu.
- `npm ci`, build, lint, Prettier, **25/25 Vitest** và **36/36 Playwright** giả lập đều đạt. npm ci có cảnh báo bốn install script chưa có allow-list. npm audit và NuGet audit trực tiếp lẫn gián tiếp báo 0 lỗ hổng.
- S4.7 dùng schema hiện có, không thêm migration và chưa triển khai IIS. Database chính chỉ được đọc metadata isolation.

## Tệp chính

- [Phép tính domain](../../src/backend/OfficeSupply.Domain/Procurement/DemandCoverage.cs), [biểu thức và nguồn giữ hiện hành](../../src/backend/OfficeSupply.Persistence/Inventory/ReservationDemandCoverage.cs), [luồng giữ](../../src/backend/OfficeSupply.Persistence/Inventory/StockReservationStore.cs) và [SQL query](../../src/backend/OfficeSupply.Persistence/Procurement/ShortageQueries.cs).
- [Ứng dụng và query port](../../src/backend/OfficeSupply.Application/Features/Requisitions), [DTO](../../src/backend/OfficeSupply.Contracts/Procurement), [API](../../src/backend/OfficeSupply.Api/Controllers/Procurement/ShortagesController.cs) và đăng ký DI. Cập nhật API, bảo mật, kiến trúc và changelog tiếng Anh/Việt.
- [Kiểm thử công thức](../../tests/OfficeSupply.Domain.Tests/DemandCoverageTests.cs), [SQL và lock](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.Shortage.cs), [API](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.ShortageApi.cs) và [actual plan](../../tests/OfficeSupply.Api.IntegrationTests/StockReservationSqlTests.ShortagePlan.cs).

## Bàn giao S4.8 và S5/S6

- S4.8 dùng trang thiếu theo dòng, hiển thị chuỗi thập phân và mã `reservationEligibilityIssues`. Làm mới sau giữ hoặc nhả. Giữ hàng vẫn kiểm quyền, tồn và nhu cầu ngay trong giao dịch ghi. API tra cứu dùng cho hiển thị dữ liệu tại thời điểm đọc.
- S5 phải cung cấp tổng OpenPurchase theo RequisitionItemId, bằng phần phân bổ chưa nhận và chưa hủy, xác minh scale và giá trị. Khi nhận hàng đã phân bổ, giảm OpenPurchase và tăng Reserved theo cùng lượng trong một giao dịch. S6 phải cung cấp Fulfilled theo lượng đã giao đáp ứng dòng, cùng ranh giới khóa nhu cầu, và giảm Reserved đồng thời. Các nguồn phải được tổng hợp riêng theo dòng trước khi ghép để tránh nhân dòng. Dùng chung phép kiểm độ bao phủ cho truy vấn và lệnh ghi.
- Chỉ mở PartiallyFulfilled khi nguồn hoàn thành thực tế tham gia và quy tắc về giao một phần đã được duyệt. Phải bổ sung kiểm lịch sử BR-03 cho mọi phụ thuộc mới. Schema chưa được nhận diện sẽ trả 409 đến khi có ánh xạ nguồn. Các ca nhận và giao trong S4.7 chỉ mô phỏng công thức.
