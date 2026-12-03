# Sprint 3 — Báo cáo nghiệm thu S3.9

Ngày kiểm tra 30/11/2026.

**Sprint 3 — BLOCKED.** Luồng nghiệp vụ đã được kiểm chứng trên SQL Server 2016 TEST. SEC-01 tiếp tục chặn nghiệm thu cho môi trường dùng chung. Tài khoản SQL mà ứng dụng đang cấu hình có cả `sysadmin` và `db_owner`. Cần kiểm tra lại bằng tài khoản runtime quyền tối thiểu và tách tài khoản migration trước khi duyệt sử dụng chung.

**Sprint 4 — CONDITIONALLY READY.** Mô hình yêu cầu đã duyệt, dòng nhu cầu và hạ tầng giao dịch đủ để thiết kế tích hợp trên môi trường cách ly. Việc bật giữ hàng, mua hoặc xuất kho phụ thuộc toàn bộ cổng bắt buộc ở cuối báo cáo.

## Đối chiếu S3.0 đến S3.8

| Phạm vi | Bằng chứng kiểm tra lại |
| --- | --- |
| S3.0 · Điều kiện và thiết kế | Đối chiếu báo cáo thiết kế, các quyết định đã duyệt, ranh giới sáu project và tích hợp Identity, Organization, Catalog. Bộ architecture tests đạt. [Thiết kế](SPRINT-03-READINESS.md) |
| S3.1 · Cấp số | Thử khởi tạo và cấp đồng thời hai đợt 50 số, phân theo kỳ/loại, rollback và retry deadlock. S3.9 đối chiếu số `REQ` dựa theo mã kỳ, giữ nguyên qua sửa, gửi lại và hủy. [Cấp số](SPRINT-03-01-DOCUMENT-NUMBERING.md) |
| S3.2 · Outbox | SQL kiểm tra trùng EventKey, rollback cùng audit và idempotency, đồng thời nhiều kết nối và các lần phát sinh tách biệt. [Outbox](SPRINT-03-02-TRANSACTIONAL-OUTBOX.md) |
| S3.3–S3.4 · FR-03, BR-01, BR-02 | PurchasingStaff mở kỳ. DepartmentStaff chọn kỳ và vật phẩm, tạo và sửa bản nháp. Kiểm tra gộp chính xác, đơn vị cơ sở, một yêu cầu đang hoạt động mỗi cặp kỳ/phòng, `RowVersion` tăng khi sửa dòng và hạn UTC loại trừ. [Kỳ đặt hàng](SPRINT-03-03-ORDER-CYCLES.md) · [Bản nháp](SPRINT-03-04-REQUISITION-DRAFT.md) |
| S3.5–S3.7 · FR-03, FR-04, BR-03, BR-09 | Gửi tới đúng một quản lý hợp lệ. Duyệt, từ chối, trả về, mở lại bản nháp và gửi lại qua cùng endpoint submit. Số lượng sau khi gửi giữ nguyên. Người duyệt vẫn xử lý yêu cầu đã nộp sau khi kỳ đóng. Gửi lại xét lại người duyệt và tạo sự kiện mới. [Gửi duyệt](SPRINT-03-05-REQUISITION-SUBMISSION.md) · [Quyết định](SPRINT-03-06-APPROVAL-WORKFLOW.md) · [Gửi lại](SPRINT-03-07-RETURNED-RESUBMISSION.md) |
| S3.8 · BR-03 | Hủy Draft, Returned và Approved đủ điều kiện, kể cả sau khi kỳ đóng. Lý do bắt buộc, lịch sử được giữ, dữ liệu phụ thuộc chưa xác minh làm thao tác bị chặn. Slot kỳ/phòng chỉ được giải phóng sau commit hủy hoặc từ chối. [Hủy](SPRINT-03-08-REQUISITION-CANCELLATION.md) |

## Kết quả theo hạng mục

| Hạng mục | Kết quả |
| --- | --- |
| T01–T02 · Điều kiện, kiến trúc | Sáu project và hướng tham chiếu theo kiến trúc. Controller chuyển tiếp qua handler. Persistence sở hữu giao dịch ghi, dùng chung DbContext cho cấp số, audit, outbox và replay. Thư mục workspace thiếu `.git` nên kiểm tra Git working tree và diff theo commit chưa thực hiện được. |
| T03 · Migration | Cài từ rỗng, nâng từ 13 migration Sprint 2 lên 18, chạy lại script nâng cấp và so dấu SHA-256 dữ liệu mẫu trước/sau trên SQL Server 2016 LocalDB. EF báo model không có thay đổi chờ migration. |
| T04–T05 · Vòng đời, hạn | Chạy các nhánh duyệt, từ chối, trả về và gửi lại, hủy, tạo thay thế. Kiểm tra thời điểm hết hạn bằng TimeProvider khi chờ khóa, ngay tại hạn và ngay trước hạn. Kiểm tra mở lại và gia hạn có lý do. Chromium ở America/Los_Angeles kiểm tra giờ Việt Nam đến bảy chữ số phần giây. Playwright giả lập thêm Asia/Tokyo. |
| T06 · Phân quyền | Kiểm tra Own, Department và All, lọc trước phân trang và totalCount, Assigned fulfillment bị giới hạn, SystemAdmin không có quyền nghiệp vụ mặc định, quản lý thiếu một trong hai scope hoặc mất phân công bị từ chối. Kiểm tra thu hồi tài khoản, quyền và phiên, loại tự duyệt, CSRF, 401/403/404 và kiểm tra lại quyền trước replay. SEC-01 còn mở ở cấp cấu hình SQL dùng chung. |
| T07 · Đồng thời, giao dịch | Chạy trên SQL 2016 TEST qua nhiều kết nối. Bao gồm cạnh tranh cấp số/tạo yêu cầu, edit–submit, close–submit, đổi điều kiện quản lý, approve–reject–return, mở lại bản nháp–submit và hủy cạnh tranh với edit hoặc submit. Kiểm tra `412` cho phiên bản cũ, trạng thái và số lượng đã commit, khóa ở ranh giới hạn, slot uniqueness sau commit/rollback và tác động phụ khi lỗi. |
| T08–T09 · Lịch sử, audit, outbox, idempotency | ApprovalActions được thêm theo mỗi lần chuyển trạng thái và đọc theo UTC rồi ID. Các ca SQL kiểm tra lịch sử, audit, EventKey, số và bản ghi replay cùng giao dịch. Cùng key và ý định trả kết quả cũ sau kiểm tra quyền. Đổi ý định cùng key bị từ chối. GET sau replay xác nhận trạng thái, số lượng và người duyệt hiện hành giữ đúng. |
| T10 · Hợp đồng | Đối chiếu OpenAPI chạy thật với GET/POST danh sách, GET/PUT chi tiết và các action của kỳ/yêu cầu. Header bắt buộc của action gồm `If-Match`, `Idempotency-Key` và `X-XSRF-TOKEN`. Angular dùng các lớp API TypeScript viết tay. Khả năng tái tạo client từ OpenAPI còn là khoảng trống tài liệu và công cụ. |
| T11–T12 · Giao diện và sửa lỗi | Rà danh sách, bộ chọn, biểu mẫu nhập số Việt Nam, trạng thái loading/empty/error, stale, retry, lý do và timeline đã lưu. Bổ sung hồi quy cảnh báo dữ liệu chưa lưu và bàn phím. Sửa trạng thái kỳ cũ sau replay và mất focus khi đóng hộp thoại bằng Escape. |
| T13–T16 · Chất lượng, tài liệu, bàn giao | Kết quả lệnh bên dưới. README, kiến trúc, thiết kế UI và changelog tiếng Anh/Việt đã đồng bộ. Báo cáo ghi điều kiện nghiệm thu và các cổng Sprint 4. |

## Database và kết quả thực thi

- SQL Server 2016 dùng chung là `13.0.1742.0`, compatibility 130. `VPP_VIBE_DB` chỉ đọc metadata, có 5 migration đến `AddAdministrationIdempotency` và 0 bảng procurement. `VPP_VIBE_TEST_DB` có 18 migration đến `20261128042321_AddRequisitionSubmissionHistory` và 4 bảng procurement.
- SQL Server 2016 LocalDB `13.0.4001.0`, compatibility 130. Hai catalog riêng chạy cài mới và nâng cấp, kiểm tra lại trên SQL Express 2019 compatibility 130. Script sinh bằng `dotnet tool run dotnet-ef migrations script --idempotent`, chạy bằng `sqlcmd -b -I`. So SHA-256 trên Identity, Organization, Product Categories, Products, Units và Warehouses, có dữ liệu phòng ban, nhân viên, danh mục và vật phẩm tạo trước nâng cấp. Lượt SQL Express đầu với tùy chọn sqlcmd mặc định dừng ở filtered index do QUOTED_IDENTIFIER. Chạy với `-I` thành công. Hai catalog LocalDB `QLVPP_S39_fb9f7b9a3d_Clean` và `QLVPP_S39_fb9f7b9a3d_Upgrade` được giữ để đối chiếu.
- Đối chiếu FK của kỳ, phòng, người yêu cầu, người duyệt, vật phẩm, đơn vị và lịch sử. Xác nhận CHECK trạng thái, kỳ, số lượng dương và dữ liệu outbox, unique cycle code, requisition number, cặp dòng yêu cầu/vật phẩm và EventKey. Metadata TEST xác nhận PK counter theo `(DocumentType, Period)` và PK idempotency theo `(UserId, Operation, Key)`. Unique index của yêu cầu đang hoạt động loại Cancelled và Rejected. Số lượng `decimal(18,3)`, rowversion SQL ở kỳ, yêu cầu và dòng.
- Chromium qua HTTPS và API thật trên TEST. PurchasingStaff mở kỳ. DepartmentStaff tạo, sửa, gửi. Manager trả về, owner sửa, gửi lại, manager duyệt sau khi đóng kỳ, owner hủy. Kỳ mở lại để gửi và từ chối yêu cầu thứ hai có lý do, tạo và duyệt yêu cầu thay thế. SQL xác nhận 3 yêu cầu commit, 10 ApprovalActions và 9 cặp sự kiện/người nhận, counter ở 3. Đối chiếu trực tiếp replay, CSRF, stale và WarehouseStaff chỉ có Assigned nhận danh sách rỗng với totalCount 0 và chi tiết 404. Fixture được dọn.
- `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, `dotnet build OfficeSupplyManagement.slnx --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false -warnaserror` và `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` đạt. Build không có warning hoặc error. `dotnet test --solution OfficeSupplyManagement.slnx --no-build` đạt 204, gồm 79 Domain, 59 Application, 6 Architecture và 60 API Integration. Không fail hoặc skip. Publish Release để chạy localhost HTTPS đạt.
- Node 24.22.3, npm 11.19.1, Angular 22.3.0, .NET SDK 11.0.100, Git 2.30.0.windows.2. `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false` và Playwright đạt trên lượt xác minh cuối. Vitest 25 ca. Playwright giả lập 34 ca. Lượt 2 worker ban đầu có 31 đạt, hai navigation timeout và một dialog kỳ giữ mở do lỗi validation. Lượt tái hiện có 8/10 đạt, thất bại đúng ở trạng thái cũ và focus. Lượt cuối `npm run e2e -- --workers=1 --timeout=90000` có 34 đạt, 0 lỗi, 0 skip. `npm run test:ci` trả “Missing script”. AGENTS.md trong repo và README chỉ định `npm test -- --watch=false`.
- `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` và `npm audit --audit-level=high --fetch-retries=0` báo 0 lỗ hổng từ nguồn kiểm tra. npm ci có cảnh báo bốn install script chưa có allow-list. Cài đặt và build vẫn thành công.

## Phát hiện, giới hạn và điều kiện dùng chung

| Mức | Trạng thái | Phát hiện |
| --- | --- | --- |
| P0 | Chưa phát hiện trong phạm vi kiểm tra | Các ca đã chạy không phát hiện trạng thái nghiệp vụ commit sai hoặc truy cập vượt quyền ứng dụng. |
| P1 | Mở · SEC-01 | SQL login hiện là sysadmin/db_owner. Tách principal migration và cấp quyền runtime tối thiểu. Cổng BR-03 hiện cần đọc EF migration history và VIEW DEFINITION trên hai schema procurement, inventory. Xác minh quyền thực tế và chạy lại smoke dùng principal mới. |
| P2 | Đã sửa | Retry action kỳ có thể hiển thị trạng thái cũ từ phản hồi đã lưu. Chi tiết hiện đọc lại server sau thành công. Hộp thoại yêu cầu làm nút mở bị disabled khi cần trả focus. Nút giữ focus được và handler vẫn giới hạn một hộp thoại. |
| P3 | Mở | API-CONTRACTS mô tả sinh Angular client, ARCHITECTURE cho phép sinh khi hữu ích. Workspace hiện dùng các lớp typed viết tay. Chưa có lệnh sinh hoặc artifact để đối chiếu. |
| P3 | Đã sửa | Kiến trúc còn mô tả khóa submit ở thì tương lai. Đã cập nhật hai bản ngôn ngữ theo mã hiện hành. |

Cấu hình nghiệp vụ cần xác nhận trước khi dùng chung. Seed DepartmentManager hiện cấp Assigned cho `requisitions.approve`. Quản lý được phép cần thêm Department. Xác nhận từng phòng có đúng một quản lý hợp lệ sau khi loại người gửi. Quy tắc xử lý yêu cầu chờ duyệt khi quản lý mất điều kiện vẫn cần quyết định nghiệp vụ. Nghiệm thu trên môi trường dùng chung còn cần duyệt migration lên DB chính và xác minh IIS staging. Kiểm tra tải, backup/restore và gửi email thật chưa chạy. BR-09 đã kiểm tra lưu sự kiện Sprint 3, worker và nhắc định kỳ thuộc phạm vi sau.

## Sprint 4 và cổng bắt buộc

- Dùng yêu cầu `Approved` làm nguồn nhu cầu. `RequisitionItem.Id` ổn định qua chỉnh sửa giữ cùng vật phẩm, `ProductId` và đơn vị cơ sở đã chốt có FK, số lượng đã duyệt được khóa. Giữ liên kết phòng và kỳ, đồng thời xác minh điều kiện hiện hành ở thời điểm phân bổ.
- Xác định mô hình kho trung tâm, ledger và số dư. Hàng khả dụng bằng tồn thực trừ giữ hàng đang hiệu lực. Tính độ bao phủ theo từng dòng gồm lượng đã xuất, đang giữ và phần mua mở còn lại. Kiểm tra phía server trong cùng giao dịch để tổng không vượt nhu cầu và không đếm hai lần khi nhận hoặc chuyển đổi phân bổ.
- Chốt thứ tự khóa thống nhất trên yêu cầu/dòng nhu cầu rồi kho/vật phẩm, bao gồm khóa khi chưa có bản ghi. Kiểm thử hai thứ tự commit giữa hủy và giữ hàng/phân bổ mua/xuất kho bằng kết nối SQL độc lập.
- Thay kiểm tra theo baseline schema S3.8 bằng kiểm tra lịch sử hậu cần trong vùng khóa trước khi bật thao tác. Kiểm tra cả bản ghi từng tồn tại đã giải phóng, hủy hoặc đảo. Xác minh rollback và tính duy nhất bền vững sau khi bản ghi replay hết hạn, cùng audit, outbox và idempotency theo giao dịch.
- Thực hiện SEC-01 trước khi dùng môi trường chung. Công việc S3.9 dừng ở đây theo phạm vi đã duyệt.

## Tệp thay đổi

- [Kiểm thử gửi duyệt SQL](../../tests/OfficeSupply.Api.IntegrationTests/RequisitionDraftApiTests.Submit.cs) và [kiểm thử gửi lại SQL](../../tests/OfficeSupply.Api.IntegrationTests/RequisitionDraftApiTests.Resubmission.cs).
- [Chi tiết kỳ](../../src/frontend/office-supply-web/src/app/features/requests/cycles/cycle-detail.ts), [component chi tiết yêu cầu](../../src/frontend/office-supply-web/src/app/features/requests/requisitions/requisition-detail.ts), [template chi tiết yêu cầu](../../src/frontend/office-supply-web/src/app/features/requests/requisitions/requisition-detail.html), [Playwright kỳ](../../src/frontend/office-supply-web/e2e/cycles.spec.ts) và [Playwright yêu cầu](../../src/frontend/office-supply-web/e2e/requisitions.spec.ts).
- README, ARCHITECTURE, UI-DESIGN, CHANGELOG tiếng Anh/Việt và báo cáo này. Không phát sinh migration, thay đổi quyền nghiệp vụ, tính năng Sprint 4 hoặc thay đổi dữ liệu database chính.

