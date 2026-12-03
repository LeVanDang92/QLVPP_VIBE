# Nghiệm thu Sprint 2 — QLVPP

Ngày kiểm tra 28/11/2026. Phạm vi gồm Foundation, Identity, Organization và Master Data theo FR-01 và FR-02.

## A. Kết luận

| Quyết định | Kết quả |
|---|---|
| Nghiệm thu Sprint 2 | **BLOCKED**. Các luồng nghiệp vụ và kiểm thử trên database cách ly đạt. Kiểm tra an toàn tài khoản SQL của ứng dụng chưa đạt vì tài khoản đang cấu hình có quyền `sysadmin` và `db_owner`. |
| Sẵn sàng Sprint 3 | **CONDITIONALLY READY**. Có thể chuẩn bị thiết kế và làm thử nghiệm độc lập trên SQL cách ly. Chốt hợp đồng ghi và chính sách phê duyệt trước khi tích hợp FR-03/FR-04. |

Lượt hồi quy đầu phát hiện một lỗi deadlock thực tế giữa phân công và ngừng cùng một kho. Bản sửa dùng cùng khóa bản ghi và thử lại có giới hạn toàn bộ giao dịch idempotent khi SQL Server trả 1205. Sáu lượt kiểm thử SQL liên tiếp và bộ hồi quy cuối cùng đạt. Đã sửa metadata OpenAPI và tách Playwright mô phỏng khỏi proxy API phát triển.

Bước tiếp theo là cấp tài khoản SQL runtime quyền tối thiểu và tài khoản migration riêng, cập nhật cấu hình theo quy trình đã duyệt, rồi kiểm tra lại readiness, đăng nhập và một luồng ghi có audit trên môi trường tích hợp.

## B. Tiến độ S2.7

| Mục | Kết quả | Bằng chứng hoặc phần còn lại |
|---|---|---|
| S2.7-T01 Repository | Xong | Kiểm tra solution, manifest, lockfile, cấu hình VS Code, tài liệu và cây mã. Workspace thiếu metadata Git nên `git status --short --branch` thất bại. |
| S2.7-T02 Kiến trúc | Xong | Sáu project và 6 ca Architecture đạt. |
| S2.7-T03 Database và migration | Xong trên SQL kiểm thử | Đọc metadata hai database, chạy chuỗi 13 migration trên SQL Express cục bộ, kiểm tra nâng cấp và chạy lại. |
| S2.7-T04 Xác thực | Xong trên môi trường kiểm thử | Cookie, giới hạn phiên, lockout, rate limit và khôi phục qua thư giả. |
| S2.7-T05 Quyền và phạm vi | Xong | Đối chiếu 103 bộ role–permission–scope trên mỗi database, kiểm tra hồ sơ và các trường hợp từ chối. |
| S2.7-T06 API và OpenAPI | Xong | Kiểm tra 41 path và 60 operation, sửa metadata của mã thành công và header bắt buộc. |
| S2.7-T07 Giao dịch | Xong | Kiểm tra rollback, idempotency, tranh chấp phiên bản và khóa kho trên SQL Server 2016. |
| S2.7-T08 Frontend và UX | Xong phần kiểm tra tập trung | Playwright, luồng API thật và kiểm tra bàn phím trên màn đại diện. Rà soát WCAG đầy đủ còn mở. |
| S2.7-T09 Chất lượng mã | Xong | Rà soát ranh giới controller, SQL projection, phân trang, vòng đời subscription và typed client. |
| S2.7-T10 Hồi quy đầu | Xong | Backend 99 đạt, 1 lỗi. Frontend đạt sau khi chạy lại npm ci. |
| S2.7-T11 Bảo mật và dependency | Đã rà soát, còn blocker | NuGet/npm không báo lỗ hổng. Quyền tài khoản SQL cần DBA xử lý. |
| S2.7-T12 Sửa lỗi | Xong phần sửa trong repo | TX-01, API-01 và TEST-01 trong sổ lỗi. |
| S2.7-T13 Hồi quy cuối | Xong phần kiểm thử cách ly | Backend 101/101, Angular 22/22 và Playwright 24/24. |
| S2.7-T14 Tài liệu | Xong | README và changelog đồng bộ hai ngôn ngữ, một báo cáo nghiệm thu. |
| S2.7-T15 Sẵn sàng Sprint 3 | Xong | Điều kiện và thứ tự ở mục K. |
| S2.7-T16 Báo cáo | Xong | Trạng thái nghiệm thu ở mục A. |

## C. Ma trận mô-đun

| Mô-đun | Backend / database / API | Phân quyền | Frontend / bằng chứng |
|---|---|---|---|
| Foundation | 6 project, liveness/readiness và OpenAPI | HTTPS, CSP, HSTS theo môi trường | Gói Release và shell Angular |
| Xác thực | Identity, đăng nhập, đăng xuất, đổi mật khẩu, khôi phục bằng mail giả | Cookie, CSRF, hết hạn, thu hồi, lockout và 429 | `SessionFlowTests`, `AccountRecoveryTests`, `AntiforgeryTests`, Playwright |
| Identity | Người dùng, vai trò, danh mục quyền và audit hành động | `identity.manage All`, giới hạn quyền có thể cấp, giữ quản trị viên cuối | `IdentityPersistenceTests`, `AdministrationAccessTests`, editor Angular |
| Organization | Phòng ban, nhân viên, trưởng phòng và FK | All/Department, kiểm tra ID và thành viên phía server | `OrganizationTests`, `AdministrationAccessTests`, Playwright quản trị |
| Audit | Sự kiện an ninh và quản trị, danh sách phân trang | `audit.view All`, từ chối truy cập trái quyền | `AdministrationAccessTests`, các test ghi audit và màn audit |
| Danh mục | Mã duy nhất, version, ngừng hoạt động | `catalog.view/manage All` | `CategoryApiTests`, Playwright |
| Đơn vị tính | Mã duy nhất, 6 seed, version, ngừng hoạt động | `catalog.view/manage All` | `UnitOfMeasureApiTests`, Playwright |
| Vật phẩm | FK danh mục và đơn vị, decimal chính xác, giữ tham chiếu khi ngừng | `catalog.view/manage All` | `ProductApiTests`, Playwright chọn danh mục/đơn vị |
| Nhà cung cấp | Liên hệ tùy chọn, mã duy nhất, version | `suppliers.view/manage All`, quyền catalog riêng lẻ bị từ chối | `SupplierApiTests`, Playwright |
| Kho | Nullable DepartmentId, FK, chỉ mục lọc, seed trung tâm | Đọc theo quyền và phạm vi áp dụng. Ghi dùng quyền tổ chức. | `WarehouseApiTests`, Playwright |
| Phân công kho | Khóa ghép, thay tập nguyên tử, version, audit, idempotency | `identity.manage All` và quyền trên tài khoản đích. Assigned đọc kho được giao. | `UserWarehouseAssignmentApiTests`, `UserWarehouseAssignmentSchemaTests`, Playwright |

Truy vết REG-01–03 và REG-24 qua Identity, Session và Administration. REG-04–08 qua Product, Category, Unit và Supplier. REG-09–19, REG-25 qua Warehouse và Assignment. REG-20–23 qua Assignment và các ca idempotency/concurrency của Master Data. Ranh giới quyền nghiệp vụ kho tương lai được đối chiếu bằng quyền hiện có, vì các endpoint nghiệp vụ đó thuộc các sprint sau.

## D. Database và migration

- Máy SQL dùng chung chạy SQL Server 2016 `13.0.1742.0`, compatibility 130, collation `SQL_Latin1_General_CP1_CI_AS`. `VPP_VIBE_DB` có 5 migration đến `AddAdministrationIdempotency` và 15 bảng thuộc các schema hiện có. `VPP_VIBE_TEST_DB` có 13 migration đến `AddUserWarehouseAssignments` và 21 bảng, gồm các schema `identity`, `organization`, `catalog`, `supplier`, `inventory`, `system`. Trong S2.7 chỉ đọc metadata trên database chính.
- EF snapshot nhất quán. Script EF `migrations script 0 --idempotent` đã diễn tập trên SQL Express cục bộ `15.0.2210.4` với compatibility 130. Áp dụng đủ 13 migration trên database rỗng và nâng cấp mô hình Sprint 1 từ 5 lên 13, giữ nguyên người dùng, role, nhân viên, phòng ban và `PermissionVersion` mẫu. Chạy lại script giữ dữ liệu đơn vị và kho mẫu đã tùy chỉnh. Hai database diễn tập cục bộ được giữ riêng để đối chiếu.
- SQL Server 2016 kiểm thử có 35 permission, 8 role mặc định và 103 bộ quyền/phạm vi. Các mã đơn vị là PCS, BOX, PACK, SET, REAM và ROLL. Có đúng một kho trung tâm hoạt động mã `WH-CENTRAL`. Khởi tạo quản trị viên dùng mật khẩu từ tiến trình và bắt buộc đổi lần đầu. Bảng phân công mới không có seed.
- Đã đối chiếu metadata PK, FK, nullability, kiểu cột, rowversion và check constraint trong phạm vi hiện có. `Products.MinimumStockLevel` là `decimal(18,3)`, bắt buộc và không âm. `UserWarehouseAssignments` có PK `(UserId, WarehouseId)`, chỉ mục theo WarehouseId và hai FK `NO_ACTION`. FK từ kho sang phòng ban cũng `NO_ACTION`. Các cascade thuộc bảng con nội bộ của ASP.NET Identity giữ theo mapping framework.
- Mã kho duy nhất trên mọi trạng thái. `UX_Warehouses_ActiveCentral` dùng `(IsActive)` với `IsActive = 1 AND DepartmentId IS NULL`. `UX_Warehouses_ActiveDepartment` dùng `(DepartmentId)` với `IsActive = 1 AND DepartmentId IS NOT NULL`. Ca cạnh tranh và thay kho kiểm chứng bằng SQL thật.
- Không có migration sửa mới. Database chính còn thiếu 8 migration Sprint 2 theo lịch sử đã đọc. Khi được duyệt cập nhật, dùng script đã rà soát, tập backup và kiểm tra khôi phục trước đó. S2.7 không diễn tập rollback trên database dùng chung.

## E. Bảo mật

| Phạm vi | Bằng chứng |
|---|---|
| Cookie và CSRF | `__Host-qlvpp-session` Secure, HttpOnly, Path=/, SameSite=Lax, cookie phiên. `XSRF-TOKEN` dùng cho request cùng origin. Kiểm thử thiếu token ở login/logout và token sai ở các thao tác ghi. |
| Phiên và tài khoản | Hết hạn idle 30 phút và tuyệt đối 8 giờ, kiểm tra tài khoản đang hoạt động, security stamp và phiên bản quyền. Đổi quyền, đổi mật khẩu hoặc đổi phân công làm phiên cũ mất hiệu lực. |
| Ma trận quyền | 103 bộ quyền/phạm vi khớp migration mặc định trên cả hai database. SystemAdmin đọc metadata kho bằng quyền tổ chức. Assigned chỉ mở kho hoạt động có liên kết, tác động cả danh sách và tổng số. Kho ngoài phạm vi trả 404. Quyền Department/All hợp lệ hoạt động độc lập. |
| Toàn vẹn phân công | Validate ID, thay tập, tăng phiên bản, audit và idempotency trong cùng giao dịch. Kiểm thử lỗi SQL khi ghi phiên bản quyền, audit hoặc idempotency, thử lại và cạnh tranh. |
| Phụ thuộc và cấu hình | NuGet và npm audit đạt. Mật khẩu cấu hình Development được kiểm tra qua cờ có/không. File Development bị loại khỏi gói publish. Quyền SQL hiện tại được ghi ở SEC-01. |

Chưa xác minh IIS staging, chứng chỉ SQL production, proxy tin cậy, giữ khóa qua recycle, triển khai MFA quản trị, gửi SMTP thật hoặc diễn tập backup/restore production. Giữ các điều kiện này trước phát hành. Upload, export, tự duyệt và nghiệp vụ sổ kho nằm ngoài phạm vi S2 hiện tại.

## F. API, frontend và khả năng tiếp cận

- OpenAPI 3.2 thực tế ở Development có 41 path và 60 operation dưới `/api/v1`. Bản metadata khai báo 201 cho create, 204 cho các action xác thực trả rỗng và các header XSRF, idempotency, If-Match tương ứng. Production ẩn OpenAPI qua test host.
- Các client Angular hiện hữu dùng DTO TypeScript và URL tương đối. Product duy trì số lượng dưới dạng chuỗi thập phân qua API. CRUD checks bao gồm ETag, Location, validation, lỗi xung đột, traceId cho CSRF và nhân viên/role/kho theo quyền. OpenAPI chưa mô tả đầy đủ response headers và mọi mã lỗi nghiệp vụ. Hợp đồng viết và test runtime cung cấp đối chiếu cho các phần đó.
- Giao diện đã xem gồm danh sách, form, chi tiết, xác nhận, tải/rỗng/lỗi và so sánh phiên bản. Bộ chọn phân công giữ đủ ID qua tìm kiếm và phân trang. Điều khiển Angular là hỗ trợ UX và API kiểm tra lại quyền. Shell tài khoản hiện có và shared layout đáp ứng các luồng đã kiểm tra. Sidebar/drawer theo wireframe, cảnh báo khi rời form chưa lưu, ma trận tương phản và đọc màn hình còn cần rà soát riêng.
- Bảy luồng Chromium dùng HTTPS và SQL Server 2016 thật đã qua. Năm màn Master Data chạy tạo, tìm, sửa và ngừng. Luồng phân công xác nhận phiên WarehouseStaff cũ nhận 401, đăng nhập lại có quyền với kho được giao và nhận 404 sau khi gỡ. Luồng quản trị bổ sung chạy tạo vai trò và cấp quyền, tạo phòng ban/nhân viên, cấp vai trò cho người dùng mới và đăng xuất.
- Trên màn danh mục, đã dùng bàn phím mở hộp thoại, kiểm tra focus nhìn thấy, Escape và trả focus về nút gốc. Ở chiều rộng 390 px, bảng không làm trang tràn ngang. Browser storage trống trong luồng này. Tỷ lệ tương phản của ba cặp màu trong CSS là 17,06:1 cho chữ chính, 6,47:1 cho lỗi trên nền trắng và 5,91:1 cho mục điều hướng được chọn.
- SQL áp dụng bộ lọc quyền trước `Count`/phân trang, dùng thứ tự phụ theo ID và projection. Phép tìm chứa chuỗi có thể scan khi dữ liệu lớn. Phạm vi kiểm tra là dữ liệu mẫu trên SQL kiểm thử, chưa đo tải sản xuất hoặc đặt ngưỡng thời gian truy vấn.

## G. Sổ lỗi

| ID | Mức | Mô-đun / phát hiện | Trạng thái và bằng chứng |
|---|---|---|---|
| TX-01 | P1 | Phân công và ngừng cùng kho đồng thời có thể trả HTTP 500. Lượt đầu ghi SQL 1205 lúc đọc trạng thái kho. | **Đã sửa**. Cùng khóa PK hàng cho kiểm tra và đột biến kho, retry tối đa hai lần trên giao dịch có idempotency. Sáu lần chạy ca tích hợp đã đạt. |
| TEST-01 | P1 | Playwright dùng chung server dev và proxy, nên request thiếu mock có khả năng tới API cấu hình database chính. | **Đã sửa**. Cổng 4201, không dùng lại server, proxy rỗng. 24 kịch bản đạt. |
| API-01 | P2 | OpenAPI báo 200 cho một số API trả 201/204 và thiếu header ghi bắt buộc. | **Đã sửa**. Trích tài liệu từ HTTPS thực tế và thêm `OpenApi_DeclaresActualSuccessResponsesAndRequiredMutationHeaders`. |
| SEC-01 | P1 | Cấu hình Development có credential thực. Metadata cho thấy login là `sysadmin` và `db_owner`, dùng `TrustServerCertificate=True`. | **Blocked**. DBA cần cung cấp tài khoản runtime quyền tối thiểu và tài khoản migration riêng. Rà soát phạm vi đã chia sẻ cấu hình và xoay credential nếu từng phân phối ngoài nhóm được phép. Thiếu Git metadata để xác minh lịch sử. |
| UX-01 | P2 | Shell, trạng thái form chưa lưu và bao phủ accessibility chưa đủ để xác nhận toàn bộ wireframe hoặc WCAG 2.2 AA. | **Còn mở**. Rà soát UI rộng hơn, tránh đổi giao diện ngoài phạm vi S2.7. |
| DOC-01 | P3 | README chỉ mô tả Sprint 1 và mô tả Playwright chưa đầy đủ. | **Đã sửa** cả hai ngôn ngữ. |

## H. Quality gate

Môi trường Windows x64, .NET SDK 11.0.100, runtime 11.0.0, dotnet-ef 11.0.0, Node 24.22.3, npm 11.19.1, Git 2.30.0. Backend SQL integration trỏ đúng `VPP_VIBE_TEST_DB`, SMTP thật tắt. Frontend Playwright mô phỏng chạy Chromium. Luồng trình duyệt thật chạy qua gói publish với API HTTPS cùng origin.

| Check / lệnh thực tế | Đầu kỳ | Cuối kỳ |
|---|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, `dotnet tool restore` | 0 | 0 |
| `dotnet build OfficeSupplyManagement.slnx --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false -warnaserror` | 0 | 0, không warning/error |
| `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` | 0 | 0 |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 2, 99 đạt, 1 lỗi, 0 bỏ qua | 0, 101 đạt, 0 lỗi, 0 bỏ qua |
| `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build --project src/backend/OfficeSupply.Persistence --startup-project src/backend/OfficeSupply.Api` | 0 | 0, model không đổi |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` | 0, không phát hiện lỗ hổng | 0, không phát hiện lỗ hổng |
| `npm ci --prefer-offline` | Windows EBUSY, chạy lại 0 | Windows EBUSY, chạy lại 0 |
| `npm run build`, `npm run lint`, `npm run format:check` | 0 | 0 |
| `npm test -- --watch=false` | 0, 22 đạt | 0, 22 đạt |
| `npm run e2e` | 0, 24 đạt | 0, 24 đạt |
| Chromium trực tiếp qua HTTPS cục bộ và SQL kiểm thử | — | 0, 7/7 luồng |
| `npm audit --audit-level=high` | 0, không phát hiện lỗ hổng | 0, không phát hiện lỗ hổng |
| `dotnet publish src/backend/OfficeSupply.Api --no-restore -c Release --disable-build-servers -m:1 -p:UseSharedCompilation=false -o .local/s27-http` | — | 0. Có web.config, mẫu Production, loại Development. |

Kiểm thử backend cuối gồm 45 Domain, 21 Application, 6 Architecture và 29 Integration. Coverage phần trăm chưa đo, tiêu chí 80% vẫn là mục tiêu chẩn đoán. Các lượt Chromium thật đầu tiên vướng việc chưa ghép Angular vào package và biến kết nối còn từ lượt trước. Sau khi sửa cấu hình kiểm thử cục bộ, chạy lại sáu lượt và thêm một lượt quản trị, tất cả đều đạt và đã dọn dữ liệu fixture. Không chạy tương tranh, test ghi hay kiểm tra tải trên database chính.

## I. Tài liệu đã đồng bộ

- `README.md` và `docs/VI/README.md` bổ sung Master Data, trạng thái migration, phạm vi Playwright và yêu cầu tách SQL runtime/migration.
- `docs/CHANGELOG.md` và `docs/VI/docs/CHANGELOG.md` ghi sửa tương tranh, OpenAPI và cách ly Playwright.
- API Contracts, Data Schema, Security, PRD và Architecture vẫn là chuẩn nghiệp vụ. Các điểm chưa chốt được ghi trong báo cáo. Workspace không có ROADMAP.

## J. Giới hạn còn lại

- SEC-01 cần xử lý trước khi nghiệm thu sử dụng môi trường chung. Quyền SQL, rotation và cập nhật cấu hình là thay đổi vận hành cần DBA và chủ sở hữu phê duyệt.
- Lượt diễn tập sạch/nâng cấp dùng SQL Express 15 với compatibility 130. Lượt tích hợp và kiểm tra ràng buộc dùng SQL Server 2016. Kiểm tra backup/restore, IIS staging, live SMTP, MFA và tương thích proxy vẫn là các gate môi trường.
- Chưa xác minh thao tác deploy migration Sprint 2 lên `VPP_VIBE_DB`, toàn bộ WCAG, kiểm thử tải và coverage phần trăm.
- Quy tắc sản phẩm, nhà cung cấp và kho đã ngừng khi gắn với đơn hàng hoặc giao dịch kho sẽ được chốt ở sprint nghiệp vụ liên quan.

## K. Sẵn sàng Sprint 3

Đã xác minh tài khoản đang hoạt động, liên kết nhân viên/phòng ban, phân công trưởng phòng, permission–scope, audit, phiên, danh mục và đơn vị của vật phẩm, truy vấn vật phẩm hoạt động có phân trang, validation, Problem Details, TimeProvider, rowversion, idempotency và giao dịch. Seed trưởng phòng có `requisitions.approve Assigned`. Điều kiện đang quản lý đúng phòng ban cần được kiểm tra cùng liên kết khi thiết kế nghiệp vụ phê duyệt, thay vì suy ra quyền từ tên vai trò.

Thứ tự đề xuất:

1. Chốt quy tắc thời hạn loại trừ theo `Asia/Ho_Chi_Minh`, cấp số, phạm vi “một yêu cầu hoạt động mỗi phòng ban mỗi kỳ”, hành vi sửa sau khi bị trả lại và thời điểm kiểm tra hiệu lực sản phẩm.
2. Spike S3-SP01–04 cho cấp số đồng thời, chỉ mục theo trạng thái hoạt động, thời gian và cạnh tranh phiên bản. Spike S3-SP10 cho số lượng dương theo đơn vị cơ sở và gộp dòng trùng.
3. Spike S3-SP05–08 cho trưởng phòng được phân công, phòng ban hiện tại, cấm tự duyệt, gửi lại action và lưu quyết định cùng audit. Spike S3-SP09 cho outbox theo phạm vi được duyệt.
4. Sau khi chốt hợp đồng, triển khai kỳ đặt hàng, bản nháp yêu cầu, nộp và luồng quyết định theo thứ tự trên database cách ly. Hoãn tích hợp vào môi trường chung cho đến khi giải quyết SEC-01 và phê duyệt migration.

## L. Tệp thay đổi

- Backend: thêm `SqlDeadlockRetry.cs`, `WarehouseWriteLocks.cs`, `MutationOpenApiHeaders.cs`. Nối khóa và retry trong `IdentityAdministration.cs`, `AdministrationWriter.cs`, `WarehouseStore.cs`. Cập nhật metadata ở `Program.cs` và các controller Auth, Catalog, Suppliers, Identity và Organization.
- Kiểm thử: cập nhật `ApiFoundationTests.cs`, `SessionFlowTests.cs`, `playwright.config.ts`, `e2e/app.spec.ts`. Thêm `e2e/proxy.conf.json`.
- Tài liệu: báo cáo này, hai README và hai CHANGELOG. Không có tệp bị xóa, migration mới hoặc thay đổi dependency. Workspace thiếu `.git`, nên không thể cung cấp diff theo branch.
