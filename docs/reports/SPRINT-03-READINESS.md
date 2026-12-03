# Sẵn sàng Sprint 3 — QLVPP

Ngày rà soát 28/11/2026. Phạm vi S3.0 gồm các điều kiện tiên quyết của FR-03, FR-04 và thiết kế luồng yêu cầu, phê duyệt. Các đề xuất trong báo cáo chờ phê duyệt. Tài liệu chuẩn vẫn là PRD, Architecture, Data Schema, API Contracts, Security và UI Design. Tìm trong workspace không thấy `ROADMAP.md`, nên dùng thứ tự mini-sprint trong yêu cầu S3.0.

## A. Kết luận điều hành

**CONDITIONALLY READY** cho công việc nền và kiểm chứng kỹ thuật trên SQL cách ly. **BLOCKED** đối với tích hợp trên môi trường dùng chung cho đến khi xử lý SEC-01 và có phê duyệt riêng cho 8 migration Sprint 2. Chưa thể hoàn thiện luồng nghiệp vụ cho đến khi chốt quy tắc về cấp số, thời hạn, tính hợp lệ vật phẩm, người duyệt và sự kiện outbox. Phần nghiệp vụ Requisition & Approval hiện ở mức thiết kế. Các permission tương ứng đã được seed.

## B. Bằng chứng nghiệm thu Sprint 2 (T01)

- S2.7 đã xác minh chức năng danh mục, đơn vị, vật phẩm, nhà cung cấp, kho và phân công kho trên SQL cách ly, cùng Identity, Organization và audit. Kết quả cuối kỳ gồm 101 backend, 22 Angular, 24 Playwright mô phỏng và 7 luồng Chromium HTTPS với SQL thật. S3.0 kiểm tra lại `OfficeSupplyManagement.slnx`, `OfficeSupplyDbContext`, thư mục migration, controller API, routes Angular và test hiện hữu. Sáu project backend vẫn có mặt. Model, API và UI Sprint 3 chưa có. [Báo cáo Sprint 2](SPRINT-02-ACCEPTANCE.md)
- TX-01, API-01 và TEST-01 đã có bản sửa trong mã. `WarehouseWriteLocks`, `SqlDeadlockRetry`, `MutationOpenApiHeaders` và cấu hình Playwright proxy rỗng ở cổng 4201 vẫn hiện diện. SEC-01 còn mở. UX-01 gồm shell, cảnh báo form chưa lưu và độ bao phủ accessibility, sẽ ảnh hưởng màn Requests. Chưa đo coverage và tải, chưa xác minh IIS staging, MFA quản trị, proxy/certificate và giữ khóa qua recycle, backup/restore môi trường phát hành hoặc SMTP thật. Trạng thái nghiệp vụ đã kiểm thử trên TEST tách với trạng thái nghiệm thu toàn Sprint 2, hiện **BLOCKED**.
- Các điều kiện chuyển tiếp gồm migration thiếu trên database dùng chung, áp dụng nguyên tắc quyền SQL tối thiểu và chốt vòng đời sản phẩm/đơn vị khi bước sang giao dịch. Sáu seed đơn vị và kho trung tâm đã có bằng chứng trên TEST. Mã nguồn không có metadata Git, nên không xác minh được lịch sử hoặc diff của workspace.

## C. Identity và Organization (T02)

| Điều kiện | Bằng chứng và kết luận |
|---|---|
| Người thao tác | Controller lấy `NameIdentifier` từ principal đã xác thực và truyền `ActorId`. `SessionAuthentication.GetCurrentUserAsync` trả hồ sơ `/auth/me`. `IPermissionReader` đọc quyền theo từng key và phòng ban đang hoạt động từ SQL. Chưa có một cổng Application `ICurrentUser` dùng chung. Có thể giữ cách truyền actor hiện tại. |
| Quan hệ tổ chức | `Users.EmployeeId` nullable và unique có lọc. Nhân viên có FK bắt buộc sang phòng ban. `GetActiveDepartmentAsync` yêu cầu user hoạt động, đã đổi mật khẩu lần đầu, nhân viên và phòng ban hoạt động. User thiếu liên kết vẫn có thể đăng nhập khi đủ điều kiện tài khoản nhưng không có ngữ cảnh Department. |
| Phiên và quyền | `UserSessionStore` và xác thực cookie đối chiếu active, security stamp, phiên bản quyền và thời hạn idle/tuyệt đối. Quản trị Role/Permission có seed và kiểm tra delegation. `AdministrationPermissionHandler`, `OrganizationAccess` và `WarehouseAccess` là mẫu kiểm tra quyền và tài nguyên, kết hợp lọc SQL trước đếm/phân trang. Chưa có kiểm tra trên tài nguyên Requisition. |
| Trưởng phòng | `DepartmentManagers` dùng PK `(DepartmentId, UserId)`. `DepartmentManagerWriter` cho thay tập rỗng hoặc nhiều người, dùng If-Match của phòng ban và ghi audit trong giao dịch. Candidate phải có tài khoản hoạt động, nhân viên hoạt động cùng phòng và `requisitions.approve Assigned`. Phòng ban phải hoạt động khi có tập ứng viên. Kiểm tra lúc gán không bảo đảm đủ điều kiện tại thời điểm quyết định, và truy vấn gán hiện không lọc `MustChangePassword` như `IPermissionReader`. Model đủ biểu diễn tập ứng viên và schema dự kiến có một `AssignedApproverId` trên yêu cầu. Chưa có cách chọn duy nhất hoặc trường ưu tiên. |

| Tình huống | Kết luận thiết kế |
|---|---|
| Không có quản lý đủ điều kiện | Theo Security, nộp thất bại có hướng xử lý. Quản trị viên sửa danh sách trưởng phòng bằng quyền tổ chức hiện có. |
| Có nhiều quản lý đủ điều kiện | DB lưu được nhiều. Cách chọn còn mở ở D03. Không suy ra ưu tiên từ thứ tự GUID/tên. |
| Người nộp cũng là quản lý | Loại requester khỏi tập hợp tại submit và kiểm tra lại ở mọi quyết định. Trường hợp chỉ còn người nộp xử lý như thiếu ứng viên. |
| Người đã gán mất active, quan hệ quản lý hoặc quyền Assigned | Chặn quyết định khi điều kiện mất hiệu lực và giữ lịch sử. Một số đường quản trị hiện chặn vô hiệu hóa, đổi liên kết hoặc sửa quyền khi còn phân công trưởng phòng. Vẫn phải kiểm tra lại ngay trong giao dịch vì có thể gỡ phân công trước rồi thay đổi tài khoản/quyền, hoặc quan hệ có thể thay đổi sau request. Xử lý yêu cầu đang chờ theo D04–D05. |

## D. Master Data và giao diện (T03)

- `ProductConfiguration` ánh xạ FK bắt buộc sang `catalog.Categories` và `catalog.UnitsOfMeasure` với Restrict và index. `ProductHandler`/`ProductReferences` kiểm tra tham chiếu hoạt động lúc tạo/đổi và giữ được tham chiếu cũ đã ngừng. Ngừng Category/Unit không tự ngừng Product. Product API có tìm kiếm, `isActive`, `categoryId`, `unitOfMeasureId`, phân trang và `catalog.view All`. Có thể dùng API này cho tra cứu Product sau khi duyệt điều kiện nghiệp vụ D14. Dữ liệu trên form là gợi ý, server phải kiểm tra lại lúc ghi.
- `ProductList` và `ProductReferencePicker` có tìm kiếm hủy request cũ, trạng thái tải/rỗng/lỗi và phân trang. Picker hiện chọn Category/Unit trong editor Product. Có thể tái dùng mẫu này cùng Material table, form và confirm dialog từ các feature hiện có. Cần phát triển riêng picker dòng yêu cầu và timeline quyết định. Chưa có thư mục `src/app/shared` theo cấu trúc dự kiến. UI Requests cần kiểm tra thoát form, focus, bàn phím, lỗi kỳ đóng và đối chiếu dữ liệu mới khi 412.
- `stock-quantity.ts` và Product API dùng chuỗi thập phân, với tối đa 15 chữ số nguyên, 3 phần lẻ và không ép qua số JavaScript. `MinimumStockLevel` cho phép 0. Số lượng yêu cầu phải dương, có giới hạn trước và sau khi gộp dòng. D14 cần quyết định khi sản phẩm hoặc đơn vị ngừng hoặc đơn vị cơ sở thay đổi. Thiết kế hiện chỉ có ProductId ở dòng yêu cầu, nên báo cáo lịch sử có thể đổi ý nghĩa nếu lấy đơn vị hiện thời.
- Kho trung tâm, kho phòng ban và phân công kho là dữ liệu cho Sprint Purchasing/Inventory. Quan hệ phân công kho chỉ cho phép metadata theo các quyền hiện hành. Quan hệ fulfillment chưa tồn tại để cấp `requisitions.view Assigned`.

## E. Database và schema logic (T04)

SQL chỉ đọc dùng `ConnectionStrings:DefaultConnection`, nạp cấu hình Development hiện có vào biến tiến trình. Truy vấn metadata và danh mục quyền đã seed, không đọc dữ liệu giao dịch. Cả hai catalog cùng SQL Server 2016 `13.0.1742.0`, compatibility 130, collation `SQL_Latin1_General_CP1_CI_AS`. Principal hiện có `sysadmin=1` và `db_owner=1` trên cả hai.

| Catalog | Kết quả đọc lại từ SQL |
|---|---|
| `VPP_VIBE_DB` | 15 bảng ứng dụng trong `identity`, `organization`, `system`. 5 migration, cuối `20261127082658_AddAdministrationIdempotency`. Còn 8 migration Sprint 2. |
| `VPP_VIBE_TEST_DB` | 21 bảng ứng dụng trong `identity`, `organization`, `catalog`, `supplier`, `inventory`, `system`. 13 migration, cuối `20261128012259_AddUserWarehouseAssignments`. |

Truy vấn trực tiếp sys.tables trả 0 bảng Sprint 3 ở mỗi catalog. `OfficeSupplyDbContext`, EF snapshot và migration chưa có mapping tương ứng. Cột `Id` theo quy ước Guid v7, FK giữ lịch sử bằng Restrict, trường thời gian UTC `datetimeoffset(7)`, trừ nơi có quy ước riêng. Kiểm tra dưới đây đánh giá schema logic. SQL DDL để xác minh vật lý thuộc mini-sprint triển khai.

| Bảng đích | Ràng buộc đã duyệt | Điểm cần xác minh trước migration |
|---|---|---|
| `system.DocumentCounters` | PK `(DocumentType, Period)`, `LastNumber bigint`, `RowVersion` bắt buộc. Dạng `TYPE-YYYYMM-000001`, cấp trong giao dịch. | Chuẩn hóa key, xác định nguồn period, kiểu/độ dài và xử lý tràn. Thử khởi tạo đồng thời và rollback. Ràng buộc số duy nhất trên bảng chứng từ độc lập với counter. |
| `notification.OutboxMessages` | PK `Id`, unique `EventKey`, bắt buộc Type, Payload, Status, Attempts, NextAttemptAt. LeaseUntil, LeaseId, SentAt, LastError nullable. Index `(Status, NextAttemptAt)`. | Giới hạn/dạng key, payload version, enum CHECK và phân loại rowversion cho hàng sẽ được worker cập nhật cần chốt. Sprint này chỉ lưu event. |
| `procurement.OrderCycles` | PK `Id`, unique Code `YYYY-MM`, DeadlineAt và Status bắt buộc, ReopenedReason nullable, RowVersion. CHECK enum Draft/Open/Closed. | Kiểm tra tháng hợp lệ `01`–`12`, timezone, lý do và audit lúc đổi hạn. CHECK enum không thực thi transition. |
| `procurement.Requisitions` | PK `Id`, unique Number, FK CycleId/DepartmentId/RequestedBy bắt buộc, AssignedApproverId nullable là FK user, SubmittedAt và Notes nullable, Status CHECK và RowVersion. Index `(DepartmentId,CycleId,Status)`, filtered unique `(CycleId,DepartmentId)` loại `Cancelled` và `Rejected`. | Thử filter với hai điều kiện `<>` nối `AND` trên SQL 2016, theo đúng CHECK trạng thái. Các trạng thái fulfillment tương lai vẫn chiếm slot. Kiểm chứng cạnh tranh cùng kỳ/phòng, chuyển terminal mở slot, chuyển Returned→Draft giữ slot. |
| `procurement.RequisitionItems` | PK `Id`, FK RequisitionId/ProductId bắt buộc, unique `(RequisitionId,ProductId)`, Quantity `decimal(18,3)` CHECK > 0, Reason nullable. Quy ước mutable row có RowVersion. | Mọi thay đổi dòng phải kiểm tra và tăng RowVersion của cha trong giao dịch. D14 cần quyết định lưu/khóa đơn vị lịch sử. |
| `procurement.ApprovalActions` | PK `Id`, FK RequisitionId/ActorId bắt buộc, FromStatus/ToStatus/OccurredAt bắt buộc, Reason nullable theo hành động. Lịch sử append-only, dùng trường tạo, không có token sửa. | Chốt coverage ở D12, CHECK trạng thái/lý do phù hợp, thứ tự lịch sử ổn định theo OccurredAt và Id. Gắn quyền SQL và đường ghi để bảo vệ lịch sử. |

ADR-06 giữ SQL 2016/130. Cấu hình compatibility tác động SQL do EF sinh, nên migration và SQL phát sinh vẫn phải chạy trên SQL Server 2016 cách ly. [Tài liệu provider EF Core](https://learn.microsoft.com/ef/core/providers/sql-server/) · [Cú pháp filtered index](https://learn.microsoft.com/en-us/sql/t-sql/statements/create-index-transact-sql?view=sql-server-ver17)

## F. Ma trận chuyển trạng thái (T05)

Trạng thái, quyền, điều kiện thời hạn khi nộp, duyệt sau hạn và lý do reject/return/cancel lấy từ PRD, Security và API Contracts. Các ô có **ĐX** là đề xuất. `V` = If-Match của aggregate và ETag mới. Tất cả POST ghi có CSRF + Idempotency-Key, mọi PUT ghi có CSRF. Audit ghi actor, tài nguyên, thời điểm UTC, trace và lý do khi có. `D15` quyết định event/recipient cho từng hành động. FR-10 yêu cầu thông báo quyết định, BR-09 yêu cầu tạo event tương ứng trong giao dịch. Lưu event và ghi ApprovalActions có mục đích riêng.

| Nguồn | Hành động | Đích | Quyền và tài nguyên | Lý do | Hạn/kỳ | Đồng thời | Audit | ApprovalActions | Outbox | Sprint |
|---|---|---|---|---|---|---|---|---|---|---|
| Chưa có kỳ | Create | Draft | `cycles.manage All` | — | **ĐX** kiểm tra định dạng code và deadline | Unique code + idem | **ĐX** có | — | D15 | S3.3 |
| Draft kỳ | Edit | Draft | `cycles.manage All` | — | **ĐX** cho sửa deadline trước open | V | **ĐX** có | — | D15 | S3.3 |
| Draft kỳ | Open | Open | `cycles.manage All` | Chưa quy định | **ĐX** deadline phải ở tương lai | V | **ĐX** có | — | D15 | S3.3 |
| Open | Close | Closed | `cycles.manage All` | Chưa quy định | **ĐX** cho đóng sớm, giữ quyết định Pending | V | **ĐX** có | — | D15 | S3.3 |
| Open | Extend | Open | `cycles.manage All` | Bắt buộc BR-02 | **ĐX** hạn mới lớn hơn hạn cũ và hiện tại | V | Bắt buộc | — | D15 | S3.3 |
| Closed | Reopen | Open | `cycles.manage All` | Bắt buộc BR-02 | **ĐX** deadline mới phải ở tương lai | V | Bắt buộc | — | D15 | S3.3 |
| Chưa có yêu cầu | Create | Draft | `requisitions.create`, Own trong phòng hoạt động | Reason dòng tùy chọn | D08 **ĐX** Open và trước hạn | Slot duy nhất + idem | **ĐX** có | D12 | D15 | S3.4 |
| Draft | Edit / thay dòng | Draft | `requisitions.edit`, Own trong phòng hoạt động | Reason dòng tùy chọn | D08 **ĐX** Open và trước hạn | V, kể cả chỉ sửa dòng | **ĐX** có | D12 | D15 | S3.4 |
| Draft | Submit | PendingApproval | `requisitions.submit`, Own trong phòng hoạt động | Tùy chọn | Open và `now < DeadlineAt` | V, khóa kỳ/ứng viên theo thiết kế | **ĐX** có | D12 | D15 | S3.5 |
| PendingApproval | Approve | Approved | `requisitions.approve`, đúng người được gán, còn quản lý phòng, khác requester | Tùy chọn | Duyệt được sau hạn | V | Bắt buộc | Bắt buộc | Có, D15 | S3.6 |
| PendingApproval | Reject | Rejected | Như Approve | Bắt buộc | Duyệt được sau hạn | V, giải phóng slot | Bắt buộc | Bắt buộc | Có, D15 | S3.6 |
| PendingApproval | Return | Returned | Như Approve | Bắt buộc | Duyệt được sau hạn | V, giữ slot | Bắt buộc | Bắt buộc | Có, D15 | S3.6 |
| Returned | Edit-returned | Draft | `requisitions.edit`, Own trong phòng hoạt động | Chưa quy định | Theo cửa sổ sửa/gửi lại BR-03, D08 | V, giữ slot | **ĐX** có | D12 | D15 | S3.7 |
| Draft sau khi trả | Submit lại | PendingApproval | `requisitions.submit`, Own trong phòng hoạt động | Tùy chọn | Open và trước hạn hiện hành, kể cả sau reopen được phép | V | **ĐX** có | D12 | D15 | S3.7 |
| Draft, Returned hoặc Approved | Cancel | Cancelled | `requisitions.cancel`, Own trong phòng hoạt động | Bắt buộc | BR-03 yêu cầu trước reservation/purchase/issue, chưa quy định cổng deadline | V, khóa trên demand khi tích hợp | **ĐX** có | D12 | D15 | S3.8 |
| Approved hoặc PartiallyFulfilled | Posting fulfillment | PartiallyFulfilled hoặc Fulfilled theo PRD | Quyền Inventory và quan hệ fulfillment ở sprint sau | Theo loại giao dịch | Ràng buộc posting sprint sau | V + khóa demand/stock | Theo posting | Ngoài phạm vi | Theo posting | Inventory |

Rejected/Cancelled là terminal. PendingApproval không nằm trong nguồn được cancel. Approved giữ nguyên dòng và số lượng. Đóng hoặc hết hạn kỳ không khóa việc ra quyết định với yêu cầu đã nộp. Cancel phải bảo vệ lịch sử. Khi có `StockReservations`, `PurchaseAllocations` và nguồn fulfillment, cần giao thức chung để cancel kiểm tra cùng khóa demand với thao tác tạo dependency, kể cả tình huống dependency chưa tồn tại lúc bắt đầu. Dùng test cạnh tranh để chứng minh. Chốt trong S3.8 cách kiểm tra “đã từng” dựa trên dữ liệu lịch sử, thay vì mặc định lượng ròng 0 cho phép cancel. [PRD](../PRD.md) · [Data Schema](../DATA-SCHEMA.md)

## G. Ma trận phân quyền tài nguyên (T07)

Hai catalog cùng có 35 permission, 103 cặp grant thuộc 8 role mặc định, trong đó 23 grant cho 9 quyền dưới đây. Số liệu khớp migration seed `AddDefaultPermissionCatalog`. `PermissionScope` chỉ biểu diễn `Own`, `Department`, `Assigned`, `All`. Cụm từ điều kiện kết hợp thuộc quy tắc từng use case. Không ghép quyền và phạm vi từ hai permission khác nhau. Giữ 403 khi thiếu quyền chung và 404 với ID ngoài scope. Tất cả bộ lọc nghiệp vụ và tổng đếm phải dùng cùng phạm vi.

| Quyền | Seed thực tế | Ràng buộc tài nguyên Sprint 3 |
|---|---|---|
| `cycles.view` | 7 role nghiệp vụ / All | Kỳ của toàn công ty. Quy tắc hiển thị Draft cho cả bảy role cần xác nhận trong hợp đồng list nếu thu hẹp. |
| `cycles.manage` | PurchasingStaff / All | Tất cả kỳ, với action/state được phép. |
| `requisitions.view` | DepartmentStaff / Own; DepartmentManager / Department; PurchasingStaff, Management / All; WarehouseStaff / Assigned | Own = người tạo. Department = phòng hiện tại đang hoạt động. All = toàn công ty cho quyền đọc tương ứng. Assigned fulfillment phải xác minh quan hệ nghiệp vụ tới kho được giao, nhánh này mặc định trả danh sách rỗng/404 cho đến khi có quan hệ. Grant độc lập khác vẫn áp dụng đúng scope của chính nó. |
| `requisitions.create` | DepartmentStaff, DepartmentManager / Own | Xác định người tạo và phòng từ server, kiểm tra `departmentId` trong ví dụ payload nếu giữ lại. |
| `requisitions.edit` | DepartmentStaff, DepartmentManager / Own | Người tạo và đúng phòng đang hoạt động, áp dụng cả edit-returned. |
| `requisitions.submit` | DepartmentStaff, DepartmentManager / Own | Người tạo và đúng phòng đang hoạt động, chọn một approver hợp lệ trên server. |
| `requisitions.cancel` | DepartmentStaff, DepartmentManager / Own | Người tạo và đúng phòng đang hoạt động, thêm trạng thái và dependency BR-03. |
| `requisitions.approve` | DepartmentManager / Assigned | Cùng permission phải có Assigned, actor đúng `AssignedApproverId`, vẫn thuộc và quản lý phòng hoạt động, user/employee hoạt động và khác requester. Không yêu cầu ghép thêm một grant Department. Áp dụng cả approve, reject, return. |
| `requisitions.consolidate` | PurchasingStaff / All | Dành cho Purchasing sau Sprint 3. Quyền này không tự cấp `requisitions.view` hay quyền ra quyết định. |

SystemAdmin mặc định không có các grant trong bảng. Quản trị viên có quyền tổ chức sửa danh sách DepartmentManagers theo phạm vi, nhưng không thể dùng quyền đó để phê duyệt hoặc thay approver của một yêu cầu. Danh sách yêu cầu đang chờ cần áp dụng cùng kiểm tra eligibility với write. Khi trả idempotency replay, kiểm lại quyền và phạm vi hiện tại trước khi trả DTO đã lưu. [Security](../SECURITY.md) · [API Contracts](../API-CONTRACTS.md)

## H. Khoảng trống API (T06)

Các endpoint dưới `/api/v1` mới ở inventory thiết kế. `/order-cycles` có GET, POST create, PUT draft, POST `/{id}/open`, `/close`, `/reopen`. `/requisitions` có GET, POST create, PUT edit, POST `/{id}/submit`, `/cancel`, `/approve`, `/reject`, `/return`, `/edit-returned`. Quy ước cần tái dùng gồm DTO riêng, lỗi Problem Details, pagination, decimal string, 201 + Location cho create, ETag cho detail/mutation, phiên bản ở list, 412/428 theo If-Match, UUID Idempotency-Key cho POST và CSRF mọi request ghi.

| Khoảng trống | Đề xuất tối thiểu cần duyệt |
|---|---|
| Extend khi Open | PRD BR-02 cho phép nhưng inventory thiếu action. D06 đề xuất `POST /order-cycles/{id}/extend` với `deadlineAt`, `reason`. |
| Reopen | Giữ action hiện có, D07 chốt `deadlineAt` và `reason` bắt buộc, UTC trên API, hiển thị theo timezone nghiệp vụ. |
| Approval queue | D16 cân nhắc bộ lọc `assignedToMe=true` trên GET requisitions với `status=PendingApproval`, không mở route riêng hoặc chấp nhận input actor từ client. |
| Reassignment | Chưa có action hoặc permission được duyệt. D05 tách chính sách hồi phục request đang chờ khỏi quản trị danh sách trưởng phòng. |
| Resubmit | D11 đề xuất giữ `edit-returned` → PUT draft → `submit`, gửi ETag mới ở từng bước. Cùng intent dùng lại key, lần nộp mới dùng key mới. |
| Decision history | D12 đề xuất timeline đã lọc theo quyền đọc của chứng từ, thứ tự `(OccurredAt, Id)`, trả actor/status/reason với thông tin cá nhân tối thiểu. Chốt liệu có đưa cùng detail hay tách phân trang khi lịch sử dài. |
| Xung đột payload phòng ban | API ví dụ gửi `departmentId`, quy ước tổng quát giao server quyền xác định department. Đề xuất giữ để đối chiếu, từ chối ID khác phòng được server xác nhận. Không dùng trường này để mở phạm vi. |
| Lý do quyết định | FR-04 mô tả quy trình duyệt/từ chối/trả lại có lý do. Ví dụ API nêu lý do approve là tùy chọn và reject/return là bắt buộc. Xác nhận với chủ nghiệp vụ và chủ API trước S3.6; ma trận đang phản ánh quy tắc API chi tiết. |
| Xung đột trạng thái và hợp đồng lỗi | Đề xuất chốt mã máy đọc được cho không có approver đủ điều kiện, duplicate active requisition, trạng thái/hạn và tham chiếu đã ngừng. Dùng existing `DEADLINE_EXCEEDED`, `INVALID_STATE`, `CONCURRENCY_CONFLICT`, `IDEMPOTENCY_CONFLICT` nơi phù hợp. Chốt filters, sort, danh sách cột DTO và mã lỗi trước OpenAPI contract tests. |

## I. Hạ tầng tái sử dụng (T08)

| Khu vực | Đã có và phần còn thiếu |
|---|---|
| Transaction | `AdministrationWriter` và các store Master Data mở giao dịch trên `OfficeSupplyDbContext`, staging audit và idempotency, commit sau khi ghi xong. Dùng explicit transaction theo feature hiện có. Architecture nhắc IUnitOfWork nhưng chưa có interface/implementation mang tên này. Cùng DbContext và transaction có thể lưu aggregate, counter khi cần, audit, history, outbox và replay. Tính nguyên tử với các bảng mới cần SQL tests. |
| Audit và replay | `IdempotencyStore` lưu theo actor/operation/key và hash, TTL 7 ngày, trả lại thành công đã ghi sau kiểm tra quyền, khác hash xung đột. Tái dùng quy ước và adapter nếu phù hợp. ApprovalActions phục vụ lịch sử quyết định riêng. Cần test retry sau khi version đã đổi, replay sau thu hồi quyền và khác version cùng key. Unique number/slot/EventKey bảo vệ dữ liệu lâu hơn TTL. |
| Khóa và cạnh tranh | RowVersion, ETag/If-Match và 412/428 đã dùng ở Product, Warehouse và quản trị. `SqlDeadlockRetry` là mẫu retry có giới hạn cho hai thao tác kho idempotent. Cần định thứ tự khóa giữa cycle, yêu cầu, membership và role, tránh sao chép global administration lock. Khi chỉ sửa dòng, phải ép update cha với phiên bản gốc và trả ETag mới. |
| Giờ | Application DI có `TimeProvider.System`, test phiên có clock điều khiển. Chưa thấy cấu hình business timezone hoặc dịch vụ chuyển đổi ngày trong code. Cần kiểm chứng `Asia/Ho_Chi_Minh` trên Windows/IIS, lưu UTC, chụp thời điểm kiểm tra sau khi lấy khóa nếu được duyệt. Chặn submit tại đúng deadline. |
| API và truy vấn | Controllers và Contracts tách DTO, `ValidateApiAntiforgeryFilter`, lỗi Problem Details, `MutationOpenApiHeaders`, validation và phân trang có sẵn. `WarehouseAccess`/`PermissionReader` làm mẫu kiểm tra nhiều cặp quyền và lọc trước Count. Angular clients hiện tại là DTO TypeScript viết tay. |
| SQL integration | WebApplicationFactory, SQL thật compatibility 130, `QLVPP_SQL_TEST_CONNECTION_STRING`, fake email, fixture và test cạnh tranh/rollback hiện có. Dùng TEST được ủy quyền. Các mẫu test hiện tại chưa xác nhận những bất biến Sprint 3. |

### Kiểm chứng kỹ thuật cần thực hiện trong các mini-sprint kế tiếp

1. **Cấp số S3.1**. Dùng khóa khoảng trên PK `(DocumentType, Period)` hoặc cô lập tương đương, trong cùng transaction của chứng từ. Kiểm tra key chưa tồn tại với nhiều kết nối đồng thời, cấp trên key đã có, tách type và period, chuyển tháng, rollback sau cấp số, retry cùng key, giới hạn bigint và unique number sau khi replay hết hạn. Đo tranh chấp theo counter key, giữ transaction ngắn.
2. **Outbox S3.2**. Giả lập lỗi khi ghi business, audit, approval history, outbox và replay ở từng bước. Sau rollback không còn side effect, retry thành công chỉ có một event cho một occurrence và recipient. Approval xảy ra nhiều lần qua các chu kỳ return/resubmit nên key phải phân biệt occurrence. Đo kích thước payload và xác minh unique/index trên SQL 2016. Chưa xây worker, scheduler, SMTP hay Inbox.
3. **Thời hạn và slot S3.3–S3.5**. Kiểm chứng trước, đúng và sau hạn, reopen, múi giờ và submit cùng lúc với close/extend. Kiểm tra migration filtered unique index, hai create cùng phòng/kỳ, giải phóng slot khi terminal, kiểm tra mã lỗi có thể dùng lại. Test thay đổi dòng bằng request đồng thời để chứng minh ETag aggregate. Kiểm tra gộp tổng chính xác tối đa `999999999999999.999` và từ chối vượt scale/range.
4. **Eligibility và lịch sử S3.5–S3.7**. Test hủy phân công, revoke quyền, đổi trạng thái tài khoản, người nộp là quản lý, nhiều ứng viên, quyết định kép, retry sau mất quyền, quyết định sau deadline, resubmit và concurrency với quản trị. Kiểm tra transaction đọc/ghi đảm bảo liên kết hiện hành tới lúc commit và lịch sử bất biến.
5. **Cancel S3.8 và liên kết hậu cần**. Chứng minh cancel sai trạng thái bị từ chối, slot giải phóng đúng và lịch sử giữ nguyên. Đặt test tích hợp giao thức khóa cho Sprint Purchasing/Inventory khi bảng dependency xuất hiện. Chốt điều kiện triển khai giữa các sprint trước khi bật các đường ghi liên quan.

## J. Sổ quyết định nghiệp vụ (T09)

Mọi hàng là đề xuất chờ duyệt. “Chặn” áp dụng cho phần triển khai cụ thể trong cột tác động. Có thể làm độc lập phần kỹ thuật chưa phụ thuộc quyết định đó.

| ID | Nguồn và quy tắc đã duyệt | Khoảng trống và đề xuất | Tác động bảo mật/toàn vẹn | Mốc và phê duyệt cần thiết |
|---|---|---|---|---|
| D01 | Data Schema, `TYPE-YYYYMM-000001` | Mã TYPE chưa quy định. Đề xuất `REQ`, sáu chữ số là độ rộng tối thiểu, cấp ở create như API mẫu. | Duy nhất và truy vết ổn định. Không sửa số khi submit. | Chủ nghiệp vụ + kiến trúc. Chặn hợp đồng số S3.1/S3.4. |
| D02 | Data Schema, BR-02 | YYYYMM chưa có nguồn. Đề xuất với Requisition lấy `OrderCycle.Code`, chuẩn hóa thành YYYYMM, kể cả khi nhập muộn ở tháng khác. Counter chung nhận period đã xác định bởi use case. | Tránh đổi nhóm chứng từ qua tháng hoặc theo timezone máy chủ. | Chủ nghiệp vụ + kiến trúc. Chặn tích hợp cấp số S3.4, counter tổng quát có thể thử riêng S3.1. |
| D03 | BR-03, Security | Một approver và cấm tự duyệt. Chưa có thứ tự hoặc trưởng phòng chính. Đề xuất nộp khi còn đúng một ứng viên hợp lệ, từ chối có hướng xử lý nếu còn nhiều, chờ quy tắc ưu tiên nếu tổ chức cần nhiều ứng viên đồng thời. | Tránh chọn ngầm theo GUID và đưa sai người vào luồng. | Chủ nghiệp vụ + Security. Chặn submit S3.5. |
| D04 | Security | Thiếu ứng viên khi submit phải thất bại. Pending mất approver chưa có đường hồi phục. Đề xuất fail closed, vẫn cho đọc theo scope, ghi nhận lý do vận hành và định thời điểm đưa vào quy trình D05. | Không dùng approver cũ hoặc tự động cấp quyền cho người khác. | Chủ nghiệp vụ + Security. Chặn nghiệm thu luồng Pending bị kẹt S3.6/S3.9. |
| D05 | Security, API Contracts | Chưa có quyền/route reassignment. Đề xuất duyệt chính sách phục hồi riêng, chỉ khi Pending và approver không còn hợp lệ, dùng quyền tường minh, lý do, eligibility, If-Match, CSRF, idempotency và audit; chốt actor và event trước khi mở hợp đồng. | Giữ dấu vết và ngăn SystemAdmin có quyền duyệt mặc định. | Chủ nghiệp vụ + Security + chủ API. Chặn tính năng reassignment và nghiệm thu vận hành nếu chưa có phương án phục hồi được duyệt. |
| D06 | BR-02, API Contracts | Extend có lý do/audit, chưa có route. Đề xuất action riêng `extend`, chỉ Open, hạn mới lớn hơn hạn hiện tại và lớn hơn giờ server. | Chống cập nhật ngầm và tranh chấp với close/submit. | Chủ nghiệp vụ + chủ API. Chặn extend và nghiệm thu BR-02 ở S3.3. |
| D07 | BR-02/03, State, API Contracts | Reopen phải lý do/audit. Đề xuất nhận deadline mới trong tương lai, giữ Code và lịch sử quyết định, không đổi yêu cầu Pending. | Hạn mới được audit, không hồi sinh yêu cầu terminal. | Chủ nghiệp vụ + chủ API. Chặn reopen S3.3 và luồng S3.7. |
| D08 | FR-03, BR-02/03 | Thiếu cửa sổ create/edit draft. Đề xuất chỉ Open và trước hạn cho create/edit/edit-returned, vẫn đọc khi đóng/hết hạn. | Không trượt cửa sổ bởi request đồng thời; giữ bản nháp và lịch sử. | Chủ nghiệp vụ. Chặn S3.4/S3.7. |
| D09 | BR-01, Data Schema | Phải gộp Product trùng. Đề xuất cộng decimal chính xác; giữ một lý do nếu chỉ có một lý do khác rỗng hoặc các lý do giống nhau; báo lỗi khi lý do mâu thuẫn để người dùng hợp nhất rõ ràng. | Giữ unique pair, không mất lý do hoặc tràn số. Chốt chuẩn hóa hash trước khi replay. | Chủ nghiệp vụ + chủ API. Chặn S3.4. |
| D10 | FR-03, BR-01, ERD | Chưa rõ Draft trống, ERD vẽ ít nhất một dòng. Đề xuất yêu cầu ≥1 dòng cả create/update và submit cho v1, giữ form chưa lưu khi chưa có dòng. | Một Draft trống không chiếm slot cả phòng. | Chủ nghiệp vụ. Chặn S3.4/S3.5. |
| D11 | BR-03, State, API Contracts | Resubmit được phép. Đề xuất dùng `/submit` sau Returned→Draft, cập nhật `SubmittedAt` lần gần nhất, chọn lại approver theo D03, giữ thông tin lần trước qua lịch sử theo D12. | Tránh tái dùng người duyệt đã mất quyền, giữ thời gian từng lần. | Chủ nghiệp vụ + Security + chủ API. Chặn S3.7; quyết định shape lịch sử trước S3.5. |
| D12 | FR-04, Data Schema, UI Design | Quyết định bắt buộc có history. Đề xuất thêm submit, edit-returned, resubmit, cancel và reassignment nếu có, giữ riêng audit; không thêm mỗi lần sửa nháp. Chốt lịch sử lần submit đầu/gán trước khi thiết kế DTO. | Append-only, tránh lộ dữ liệu người ngoài phạm vi, phân biệt lần nộp/cùng trạng thái. | Chủ nghiệp vụ + Security + chủ API. Chặn schema/DTO history S3.5–S3.8. |
| D13 | BR-02, State | Hết hạn loại trừ, không có auto-close. Đề xuất trạng thái vẫn Open tới thao tác close; đọc có thể hiển thị hết hạn suy ra từ giờ, chặn submit và áp dụng D08 cho draft. | Không tạo ghi ẩn hoặc bypass hạn; Pending vẫn review được. | Chủ nghiệp vụ + chủ API. Chặn quy tắc deadline S3.3–S3.5. |
| D14 | BR-01/03, FR-02, baseline Product | Product/Unit có thể ngừng, base unit có thể đổi; dòng chưa snapshot. Đề xuất yêu cầu Product và Unit hoạt động khi thêm dòng và trước submit/resubmit. Giữ đọc lịch sử, yêu cầu người dùng sửa draft không hợp lệ. Chọn snapshot Unit ID và quy tắc khi unit thay đổi trong draft, hoặc cơ chế khóa thay đổi có truy vết, trước khi khóa schema. Giữ quyết định Pending theo số lượng/đơn vị đã nộp. | Tránh diễn giải lại nhu cầu đã chốt và ngăn race giữa deactivation/đổi unit với submit. | Chủ nghiệp vụ + kiến trúc. Chặn schema/validator S3.4–S3.7. |
| D15 | BR-09, FR-10, Architecture, Data Schema | Event có dedup từng recipient/event, danh sách sự kiện và recipients chưa đóng. Đề xuất `eventType + occurrenceId + recipientUserId`, payload có version, ID, trạng thái và UTC tối thiểu; xác nhận recipient cho submit, quyết định, reopen/extend và cancel. Decision gửi requester, đề xuất notify approver lúc submit/resubmit. | Không nhân đôi hoặc gộp nhầm lần gửi lại, hạn chế PII, workers sau này kiểm tra quyền truy cập link. | Chủ nghiệp vụ + Security + kiến trúc. Envelope chặn S3.2; danh sách recipient chặn action tương ứng S3.3–S3.8. |
| D16 | UI Design, API Contracts, Security | Có màn approval queue, chưa có filters. Đề xuất GET hiện có với `status=PendingApproval`, `assignedToMe=true`, cycleId và paging. Scope áp dụng trước count; server xác minh cả eligibility. | Tránh lộ tài liệu ngoài phân công hoặc suy luận qua totals. | Chủ API + Security + chủ nghiệp vụ. Chặn màn queue S3.6; backend quyết định có thể thiết kế độc lập. |

Quyết định bổ sung cần đóng tại S3.8 là căn cứ “trước reservation/purchase/issue” và hợp đồng khóa phía downstream. Cần chủ nghiệp vụ Purchasing/Inventory và kiến trúc duyệt trước khi tích hợp các module đó.

## K. Blocker và thứ tự Sprint 3 (T10)

| Vấn đề | Mức ảnh hưởng | Điều kiện xử lý |
|---|---|---|
| SEC-01 | Chặn nghiệm thu Sprint 2 và dùng môi trường chung | DBA cấp tài khoản runtime quyền tối thiểu và tài khoản migration riêng. Xác minh bằng metadata và smoke trên môi trường tích hợp đã được cho phép. |
| 8 migration Sprint 2 chưa lên `VPP_VIBE_DB` | Chặn tích hợp nghiệp vụ Sprint 3 trên database chung | Phê duyệt riêng. Xác minh backup/restore và script upgrade đã rà soát. |
| D01–D16 và API mở rộng từ baseline | Chặn theo mốc phụ thuộc | Chủ nghiệp vụ, Security, kiến trúc và chủ API duyệt theo từng hàng. Cập nhật tài liệu chuẩn sau phê duyệt. |
| Race, transaction và mapping mới chưa có bằng chứng | Chặn nghiệm thu từng feature | Chạy kiểm chứng trên SQL Server 2016 TEST, gồm rollback, khóa, duplicate, replay và deny cases. |
| WarehouseStaff Assigned fulfillment | Ngoài phạm vi Sprint 3 | Giữ nhánh Assigned đóng với Requisition đến khi có quan hệ fulfillment có thể kiểm chứng. |
| UX-01, coverage, tải, IIS, backup, MFA, proxy và mail thật | Chưa xác minh toàn diện. Chặn theo cổng nghiệm thu UX hoặc phát hành tương ứng | Kế thừa bằng chứng Sprint 2, bổ sung kiểm tra khi feature/môi trường tương ứng được phép. Live SMTP nằm ngoài sprint này. |
| Workspace thiếu Git metadata | Hạn chế truy vết | Báo cáo dựa vào file hiện tại và kết quả trực tiếp. |

| Mini-sprint | Đầu vào và điều kiện cho phép bắt đầu |
|---|---|
| S3.1 Document Numbering | Giữ đầu roadmap. Có thể thử counter độc lập trên TEST. Hoàn tất hợp đồng số sau D01/D02. |
| S3.2 Transactional Outbox | Độc lập với counter ở tầng persistence. Giữ thứ tự dự kiến. Chốt envelope D15 và transaction tests trước use case đầu tiên có business event, kể cả cycle nếu D15 chọn. |
| S3.3 Monthly Order Cycles | Chốt D06/D07/D13 và kiểm tra timezone. S3.2 phải có trước mọi action kỳ cần outbox. |
| S3.4 Requisition Draft | Dùng S3.1, S3.3, Master Data Sprint 2, D08–D10 và D14. Xác minh filtered unique slot và parent rowversion. |
| S3.5 Requisition Submission | Dùng S3.2–S3.4, chốt D03/D04/D12/D14/D15 và kiểm tra deadline, đóng băng dòng, eligibility trong transaction. |
| S3.6 Approval Workflow | Dùng S3.5, chốt D04/D05/D12/D15/D16 theo phần liên quan. Kiểm tra tự duyệt và thu hồi eligibility. |
| S3.7 Returned Requests | Dùng S3.3/S3.5/S3.6, chốt D08/D11/D12/D14 và test event riêng từng lần submit. |
| S3.8 Requisition Cancellation | Dùng state và scope đã xác minh, chốt D12/D15 và điểm tích hợp reservation/purchase/issue. |
| S3.9 Integration and Final Review | E2E qua SQL 2016 TEST, kiểm tra migration từ baseline Sprint 2, deny cases, rollback/outbox và tương tranh. Nếu đưa lên môi trường chung, xử lý SEC-01 và điều kiện migration trước. |

## L. Kết quả thực thi và bước tiếp theo (T10)

Windows x64, .NET SDK `11.0.100`, Node `24.22.3`, npm `11.19.1`, Git `2.30.0.windows.2`. Mọi biến kết nối của lượt chạy integration test trỏ riêng `VPP_VIBE_TEST_DB`, SMTP thật tắt. Hai kiểm tra metadata SQL là SELECT. Các lượt đạt trong bảng được chạy ở S3.0, trừ dòng ghi rõ kế thừa.

| Kiểm tra | Kết quả thực tế |
|---|---|
| `git status --short` | Thất bại 128, thiếu metadata Git. |
| SQL connectivity, schema, lịch sử migration và seed | Đạt trên hai catalog. Kiểm tra quyền SQL runtime **không đạt** vì `sysadmin` và `db_owner`. |
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode` | Lượt sandbox lỗi MSBuild server rồi NU1301 khi xác minh NuGet. Lượt dùng cache mặc định và truy cập NuGet trả 0 với cảnh báo NU1900. |
| `dotnet build OfficeSupplyManagement.slnx --no-restore … -warnaserror -warnNotAsError:NU1900` | 0, build thành công, 0 lỗi, 7 cảnh báo NU1900 từ metadata restore. Chỉ hạ mức cảnh báo tải dữ liệu vulnerability cho lượt build này. |
| Lượt cuối `dotnet restore --locked-mode` và `dotnet build --no-restore … -warnaserror` | Cả hai trả 0. Build 0 cảnh báo, 0 lỗi. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 0, **101 đạt, 0 lỗi, 0 bỏ qua**. Domain 45, Application 21, Architecture 6, API Integration 29. |
| `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` | 0, workspace load có cảnh báo. |
| `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build --project src/backend/OfficeSupply.Persistence --startup-project src/backend/OfficeSupply.Api` | 0, model khớp migration cuối. Không chạy update. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` | 0, NuGet không báo gói có lỗ hổng trong cả 10 project ở lần scan riêng. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0` | Lượt sandbox gặp EBUSY/EPERM, lượt chạy lại trả 0 và cài 392 gói. npm cảnh báo bốn install script chưa có trong allowScripts. Không thay manifest. |
| `npm run build`, `npm run lint`, `npm run format:check` | Đều đạt. |
| `npm test -- --watch=false` | 0, **22 đạt** qua 6 file. |
| `npm run e2e` | 0, **24 đạt**, Chromium mô phỏng. |
| `npm audit --audit-level=high --fetch-retries=0` | 0, `found 0 vulnerabilities`. |
| Chromium thật qua HTTPS, kịch bản SQL migrate/upgrade sạch | Tái sử dụng bằng chứng S2.7, gồm 7 smoke trình duyệt và hai catalog diễn tập. Không chạy lại trong S3.0. |
| Thử ghi DDL/dữ liệu Sprint 3, kiểm thử counter/outbox/approval mới | Chưa chạy. Thuộc các mini-sprint triển khai. |
| IIS staging, full WCAG, coverage, tải, backup/restore production, MFA và SMTP thật | Chưa chạy. Xem phạm vi ở mục B/K. |

Tệp báo cáo là tài liệu mới duy nhất. Trong một lượt chẩn đoán NuGet, `--force-evaluate` đã ghi lại 10 tệp `packages.lock.json` và phát NU1512 vì cờ này ưu tiên hơn `--locked-mode`. Lượt xác minh cuối đã bỏ `--force-evaluate`. Mọi gói và phiên bản runtime có trong bản API publish S2.7 (39 mục) đều còn trong manifest build S3.0. Workspace thiếu metadata Git và bản lockfile trước lượt chạy để so sánh byte từng tệp. Không chỉnh manifest phụ thuộc.

**Bước đề xuất** là duyệt D01/D02 để khóa hợp đồng cấp số và xác nhận các ca cạnh tranh S3.1 trên database cách ly. DBA có thể xử lý SEC-01 song song. Công việc tại S3.0 dừng ở báo cáo và sổ quyết định. Không có thay đổi mã nghiệp vụ, migration, dữ liệu `VPP_VIBE_DB` hoặc hợp đồng được duyệt.
