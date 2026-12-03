# S3.4 — Bản nháp yêu cầu vật phẩm

Ngày kiểm tra 28/11/2026. **S3.4-T01 đến T18 hoàn tất trên môi trường kiểm thử** với SQL Server 2016 và compatibility level 130. Phạm vi nghiệm thu là bản nháp yêu cầu vật phẩm.

## A. Hạng mục và quyết định đã duyệt

| Hạng mục | Kết quả |
|---|---|
| T01–T03 | Rà soát S3.0–S3.3 và các thành phần dùng lại. Kiểm chứng filtered unique index trên SQL 2016, số lượng thập phân chính xác và cập nhật đồng thời. |
| T04–T07 | Mô hình yêu cầu và dòng, ràng buộc dữ liệu, migration và cấp số REQ trong giao dịch. |
| T08–T13 | API tạo, sửa, danh sách và chi tiết. Quyền theo phạm vi, khóa đồng thời, replay, audit và hợp đồng OpenAPI. |
| T14–T16 | Angular Yêu cầu của tôi, tạo, sửa, chi tiết, dòng động và tra cứu kỳ/vật phẩm theo trang. |
| T17–T18 | Kiểm thử hồi quy, thử Chromium qua HTTPS trên SQL TEST, cập nhật tài liệu và bàn giao S3.5. |

- Tạo và sửa cần kỳ Open, giờ server còn trước hạn và tối thiểu một dòng. Kỳ, phòng ban, người tạo và số yêu cầu cố định. Khi chuyển phòng, người tạo giữ quyền đọc Own và mất quyền sửa ở phòng cũ. `mine=true` chỉ thu hẹp kết quả theo người tạo hiện tại. Bản nháp ghi audit.
- Dòng giữ ID theo vật phẩm. Các số lượng hợp lệ được cộng bằng `decimal`. Các lý do đã chuẩn hóa, khác nhau được sắp thứ tự Ordinal và nối bằng ký tự xuống dòng. Vượt độ dài 1.000 hoặc vượt giới hạn số lượng thì yêu cầu bị từ chối.
- Mỗi dòng lưu `UnitOfMeasureId` lúc thêm. Dòng có vật phẩm hoặc đơn vị ngừng hoạt động hay có đơn vị cơ sở đã đổi chỉ được giữ nguyên hoặc xóa. Lần lưu thêm lại dùng đơn vị cơ sở mới. DTO trả mã kỳ cùng mã và tên phòng ban, vật phẩm và đơn vị. Xung đột giữa hai yêu cầu cùng kỳ/phòng trả 409 `ACTIVE_REQUISITION_EXISTS`.

## B. Mô hình, giao dịch và quyền

- `Requisition` có GUID v7, `Number` duy nhất, FK kỳ, phòng ban, người tạo và người duyệt nullable. `AssignedApproverId` và `SubmittedAt` rỗng ở Draft. SQL chấp nhận các trạng thái Draft, PendingApproval, Approved, Rejected, Returned, Cancelled, PartiallyFulfilled và Fulfilled. S3.4 tạo và cập nhật bản nháp.
- `RequisitionItem` có GUID v7, FK yêu cầu/vật phẩm/đơn vị, cặp yêu cầu–vật phẩm duy nhất, `decimal(18,3)` dương, lý do tùy chọn và audit chuẩn. Cả hai bảng có `rowversion`. Sửa riêng dòng vẫn tăng phiên bản aggregate. Thử hai PUT cùng phiên bản cho đúng một HTTP 200 và một HTTP 412.
- Filtered unique index giữ một yêu cầu chưa Cancelled/Rejected theo cặp kỳ/phòng. Spike SQL chứng minh Draft và Fulfilled chiếm chỗ, Cancelled và Rejected giải phóng chỗ, các cặp kỳ/phòng khác có thể cùng tồn tại. Hai POST cạnh tranh trên API cho một HTTP 201, một HTTP 409 và một lần cấp số.
- Ghi tuần tự theo khóa idempotency khi áp dụng, khóa kỳ theo PK rồi khóa yêu cầu nếu sửa. Sau khóa kỳ, `TimeProvider` kiểm tra hạn loại trừ. Cấp số REQ theo kỳ S3.1, lưu yêu cầu, audit và phản hồi idempotency dùng chung giao dịch. Ép lỗi sau khi đã cấp số xác nhận hoàn tác số. Replay payload tương đương trả số gốc sau khi xác minh quyền hiện tại. Audit ghi một bản cho Create và một bản cho từng PUT thành công. Không có sự kiện outbox của bản nháp trong ca kiểm thử.
- Đọc áp dụng Own, Department hoặc All trước khi lọc và phân trang. Warehouse Assigned thiếu liên kết cấp phát nên trả rỗng hoặc 404. SystemAdmin mặc định thiếu quyền nghiệp vụ bị từ chối. Ghi yêu cầu đúng quyền Own, phòng ban hoạt động của nhân viên hiện tại và quyền đọc kỳ toàn cục. PUT còn yêu cầu đúng người tạo.

## C. API và Angular

| API dưới `/api/v1` | Kết quả |
|---|---|
| `GET /requisitions` | Danh sách phân trang, tìm số yêu cầu, lọc kỳ/phòng/trạng thái và `mine`. |
| `GET /requisitions/{id}` | Chi tiết có dòng, đơn vị lịch sử và ETag. |
| `POST /requisitions` | Bản nháp mới, 201 và Location/ETag. Yêu cầu CSRF và UUID Idempotency-Key. |
| `PUT /requisitions/{id}` | Thay ghi chú và tập dòng, 200 với ETag mới. Yêu cầu CSRF và If-Match. |

Angular dùng form kiểu hóa và tra cứu phân trang qua dữ liệu kỳ/vật phẩm có quyền đọc. Số thập phân nhập theo giao diện tiếng Việt và gửi dạng chuỗi. Khi gặp 412, form giữ dữ liệu đang nhập và cho đối chiếu với bản trên máy chủ. Đường dẫn là `/requests/requisitions`.

## D. Migration và xác minh

Migration `20261128035010_AddRequisitionDrafts` tạo hai bảng và các ràng buộc. Sinh script bằng `dotnet tool run dotnet-ef migrations script AddOrderCycles AddRequisitionDrafts --idempotent` với project Persistence và startup Api, rồi chạy hai lượt trên `VPP_VIBE_TEST_DB`. Số dòng và checksum giữ nguyên ở 12 bảng đại diện. TEST có 17 migration. Bản chính chỉ được đọc metadata và có 5 migration đến `AddAdministrationIdempotency`.

| Kiểm tra đã chạy | Kết quả |
|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, `dotnet build OfficeSupplyManagement.slnx --no-restore -warnaserror` | Đạt. 0 cảnh báo và 0 lỗi build. |
| `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` và `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build` với project Persistence và startup Api | Đạt. EF snapshot khớp mô hình. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 183 đạt, 0 lỗi, 0 bỏ qua. Domain 63, Application 59, Architecture 6 và API Integration 55. Bao gồm hồi quy Sprint 1, Sprint 2 và S3.1–S3.3. |
| Kiểm thử API Draft với SQL thật | Xác minh audit, số lượng, phiên bản, replay sau khi chuyển phòng, phạm vi đọc, từ chối sửa khi kỳ hết hạn, kỳ đã đóng hoặc yêu cầu ở Returned. OpenAPI khai báo 201, CSRF, Idempotency-Key và If-Match ở các thao tác tương ứng. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false` | Đạt. 25 ca Angular. |
| `npm run e2e` | 29 đạt, 0 lỗi, 0 bỏ qua. Các ca Draft kiểm tra chọn kỳ/vật phẩm, số lượng sai, xóa dòng bằng phím Enter, phiên bản cũ, retry danh sách và phạm vi chỉ đọc bằng HTTP giả lập. |
| `dotnet publish src/backend/OfficeSupply.Api --no-restore -c Release` và Playwright Chromium với ASP.NET HTTPS cục bộ | Đạt. Đăng nhập, đổi mật khẩu lần đầu, chọn kỳ và vật phẩm, gộp 2,500 + 3,250 thành 5,750, tạo HTTP 201, sửa HTTP 200 với ID dòng giữ nguyên và ETag mới, tải lại chi tiết và mở Yêu cầu của tôi. Dữ liệu thử đã được dọn. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive`, `npm audit --audit-level=high --fetch-retries=0` | Nguồn quét báo 0 lỗ hổng. |

Lượt đầu `npm ci` gặp EBUSY trên Windows và chạy lại thành công. Bộ chọn Playwright ban đầu khớp nhiều phần tử, đã chỉnh để tìm theo vai trò và đúng dòng. Một fixture SQL gặp xung đột tracking khi đọc và ghi qua hai cách khác nhau. Ca này đã chuyển sang cập nhật trực tiếp fixture và dọn theo ID trong một giao dịch. Môi trường làm việc thiếu metadata Git nên chưa thể kiểm tra Git diff.

Chưa chạy migration database chính, IIS staging, gửi mail thật hoặc nghiệm thu FR-03/FR-04 đầy đủ. Chưa thực hiện kiểm tra hỗ trợ tiếp cận toàn diện bằng trình đọc màn hình.

## E. Tệp thay đổi

- Backend gồm `Domain/Procurement/Requisition*.cs`, `Application/Features/Requisitions/`, `Contracts/Procurement/*Requisition*.cs` và `Api/Controllers/Procurement/RequisitionsController.cs`. Tái sử dụng chính sách permission, CSRF, audit, idempotency và đăng ký DI hiện có.
- Persistence gồm `Configurations/Requisition*Configuration.cs`, `Procurement/RequisitionStore*.cs`, migration và EF snapshot. Tái sử dụng S3.1 cấp số, S3.3 khóa kỳ và dữ liệu danh mục Sprint 2.
- Frontend gồm `features/requests/requisitions/`, route chính và liên kết tài khoản. Kiểm thử gồm `RequisitionQuantityTests.cs`, `DraftLinesTests.cs`, `RequisitionDraftApiTests.cs`, kiểm tra OpenAPI, spec Angular và `e2e/requisitions.spec.ts`.
- Cập nhật README, DATA-SCHEMA, API-CONTRACTS, ARCHITECTURE, SECURITY, UI-DESIGN và CHANGELOG ở bản Anh và Việt.

## F. Bàn giao S3.5

S3.5 có thể bắt đầu trên TEST. Giữ số yêu cầu và tham chiếu gốc. Dùng cùng thứ tự khóa kỳ trước yêu cầu và cùng phiên bản aggregate để tuần tự hóa Submit với Edit và Close Cycle. Kiểm lại quyền hiện tại trước replay. Luồng nộp cần chuyển Draft sang PendingApproval, kiểm tra hạn loại trừ, xác định quản lý đủ điều kiện, chặn tự duyệt, đóng băng số lượng, lưu lịch sử ApprovalAction theo hợp đồng và thêm outbox theo người nhận cùng giao dịch.

Triển khai lên môi trường chung còn cần xử lý SEC-01 về quyền SQL runtime và phê duyệt áp dụng migration. Công việc dừng ở S3.4.
