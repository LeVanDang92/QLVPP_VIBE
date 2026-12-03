# S3.5 — Gửi yêu cầu phê duyệt

Ngày báo cáo 30/11/2026. **Luồng gửi bản nháp sang Chờ phê duyệt đã nghiệm thu trên SQL Server 2016 TEST**. Bộ kiểm thử cuối xác minh quyền, hạn, giao dịch và trình duyệt qua API thật.

## A. Hạng mục và quyết định

| Hạng mục | Kết quả |
|---|---|
| T01–T03 | Đối chiếu S3.1–S3.4 và kiểm tra khóa SQL, thời điểm xét hạn và phân công quản lý. |
| T04–T07 | Chuyển Draft sang PendingApproval, giữ nguyên các dòng và đơn vị lịch sử, chọn đúng một quản lý hợp lệ, thêm bảng lịch sử. |
| T08–T13 | Tích hợp xác thực và phạm vi, khóa kỳ/yêu cầu, If-Match, idempotency, lịch sử, audit, outbox và OpenAPI. |
| T14–T15 | Hộp thoại gửi bản đã lưu, xử lý tải lại và thử lại, hiển thị nội dung đã nộp ở chế độ chỉ đọc. |
| T16–T17 | Hồi quy, kiểm tra trình duyệt với SQL TEST, đồng bộ tài liệu và bàn giao. |

- Người nộp cần `requisitions.submit Own`, đúng người tạo và đang thuộc phòng ban của yêu cầu. Phòng ban, nhân viên và tài khoản phải đang hoạt động. Replay cũng kiểm tra quyền hiện tại.
- Loại người nộp khỏi ứng viên. Người duyệt cần được phân công quản lý đúng phòng, có tài khoản và nhân viên hợp lệ, cùng cả Assigned và Department cho `requisitions.approve`. Chỉ chấp nhận đúng một người. Nếu kết quả là 0 hoặc nhiều hơn 1, Draft giữ nguyên và API lần lượt trả `NO_ELIGIBLE_APPROVER` hoặc `AMBIGUOUS_APPROVER`.
- Bản nháp phải có ít nhất một dòng. Vật phẩm và đơn vị đã lưu phải đang hoạt động, và đơn vị phải còn là đơn vị cơ sở của vật phẩm. Lỗi trả `REQUISITION_ITEMS_NOT_SUBMITTABLE` để người dùng sửa bản nháp.
- Sau khi lấy khóa và đọc dữ liệu hiện hành, giờ UTC do server cung cấp quyết định còn hạn hay hết hạn. Tại hạn là quá hạn. Server dùng cùng thời điểm cho `SubmittedAt`, lịch sử và audit. Commit có thể hoàn tất sau thời điểm xét hạn.
- Mỗi lần nộp thành công thêm một dòng ApprovalAction bất biến từ Draft sang PendingApproval. Lý do tùy chọn được chuẩn hóa, tối đa 1.000 ký tự. Sự kiện `requisition.submitted` dùng ID lịch sử làm occurrenceId và chỉ gửi vào outbox của quản lý được gán. Payload v1 dùng envelope S3.2 và dữ liệu sự kiện gồm số yêu cầu, trạng thái. Lịch sử, audit và outbox commit cùng yêu cầu và kết quả replay.

## B. API, khóa và dữ liệu

`POST /api/v1/requisitions/{id}/submit` nhận `{reason}` tùy chọn, CSRF, Idempotency-Key UUID và If-Match mạnh. Thành công trả 200, chi tiết và ETag mới. POST chỉ chuyển trạng thái và lưu metadata nộp, giữ số chứng từ, ID dòng, vật phẩm, số lượng và đơn vị. Requisition detail trả mã người duyệt trong phạm vi đọc hiện có.

Dùng cùng khóa kỳ với S3.3/S3.4 và khóa requisition sau khóa kỳ. Giao dịch Serializable giữ nhất quán tập quản lý, quan hệ nhân viên, trạng thái master data và quyền trong lúc ghi. Thứ tự lấy khóa chính là idempotency, dữ liệu quyền người nộp, kỳ rồi yêu cầu và dữ liệu kiểm tra nghiệp vụ. Nếu SQL Server chọn giao dịch làm deadlock victim, hệ thống retry cả giao dịch bằng cơ chế hiện có và đọc lại giờ server. Người duyệt vẫn có thể mất quyền sau commit.

Migration `20261128042321_AddRequisitionSubmissionHistory` tạo `procurement.ApprovalActions` với hai FK hạn chế xóa, trạng thái theo từ vựng yêu cầu và chỉ mục lịch sử. Script `.local/S35-RequisitionSubmissionHistory.sql` sinh bằng `dotnet tool run dotnet-ef migrations script AddRequisitionDrafts AddRequisitionSubmissionHistory --idempotent`. Hai lượt chạy trên `VPP_VIBE_TEST_DB` thành công. TEST có 18 migration, bốn bảng procurement và không seed dòng lịch sử. Số dòng và checksum khớp ở 14 bảng đang có.

## C. Kiểm tra

| Đã chạy | Kết quả |
|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, `dotnet build OfficeSupplyManagement.slnx --no-restore -warnaserror`, `dotnet format OfficeSupplyManagement.slnx --no-restore --verify-no-changes` | Restore và build đạt. Build 0 cảnh báo và 0 lỗi. |
| `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build` | EF snapshot khớp model. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 186 đạt, 0 lỗi, 0 bỏ qua. Domain 65, Application 59, Architecture 6, API Integration 56. Có hồi quy Identity, Master Data và S3.1–S3.4. |
| SQL Server 2016 trong suite API | Kiểm tra HTTP đang chờ khóa bằng DMV. Đóng kỳ hoặc gỡ quản lý thắng trước thì nộp bị từ chối, sửa thắng trước thì If-Match bị cũ, deadline đến lúc đang chờ thì bị từ chối. Đúng hạn bị từ chối, trước một tick nộp được. Hai POST cạnh tranh cho một 200 và một 412. Ép lỗi ghi trùng outbox giữ nguyên Draft, RowVersion, lịch sử, audit và idempotency. Replay sau khi kỳ đóng trả kết quả cũ, mất quyền replay bị từ chối. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false` | Đạt. 25 ca Angular. |
| `npm run e2e -- --workers=2 --timeout=60000` | 30 đạt, 0 lỗi, 0 bỏ qua ở lượt cuối. Ca nộp dùng HTTP mô phỏng để kiểm tra hủy hộp thoại, 412 và tải lại, xác nhận lại khi nội dung thay đổi, giữ key sau lỗi mạng và hiển thị chỉ đọc. Lượt trước có bốn ca hồi quy chạm timeout khi tải Angular. |
| `dotnet publish src/backend/OfficeSupply.Api --no-restore -c Release` và Chromium qua HTTPS trên TEST | Đạt. Đăng nhập, tạo, sửa, xác nhận nộp, kiểm tra đúng quản lý, thời gian nộp, ETag mới và chi tiết chỉ đọc sau khi tải lại. SQL có đúng một lịch sử và một outbox cho người duyệt. Counter REQ vẫn là 1 sau khi nộp. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` và `npm audit --audit-level=high --fetch-retries=0` | Hai nguồn quét báo không có gói có lỗ hổng. |

Chưa thực hiện migration trên database chính, IIS staging, giao email thật, kiểm thử tải trên dữ liệu vận hành hoặc quy trình phê duyệt S3.6. Chưa chạy riêng các ca gia hạn hoặc mở lại đúng lúc nộp, thu hồi grant đúng lúc nộp, hoặc ép lỗi riêng tại bảng lịch sử và audit. Ca hoàn tác đã chạy bằng lỗi ghi trùng outbox. Workspace thiếu metadata Git nên chưa có Git diff.

## D. Tệp thay đổi

- Domain `Requisition.cs` và `ApprovalAction.cs`. Application dùng `RequisitionSubmission.cs`, handler, quyền và store hiện có. API thêm DTO và action Submit, mở rộng kiểm tra OpenAPI.
- Persistence gồm `RequisitionStore.Submit.cs`, cấu hình ApprovalAction, migration và EF snapshot. Tái sử dụng EF rowversion, khóa kỳ, quyền, audit, outbox và idempotency hiện có.
- Angular thay đổi trong `features/requests/requisitions/`, gồm chi tiết, client, kiểm tra quyền và hộp thoại xác nhận. Kiểm thử thêm trong `RequisitionSubmissionTests.cs`, `RequisitionDraftApiTests.Submit.cs`, kiểm tra OpenAPI và `e2e/requisitions.spec.ts`.
- Đồng bộ README, DATA-SCHEMA, API-CONTRACTS, ARCHITECTURE, SECURITY, UI-DESIGN và CHANGELOG ở bản Anh và Việt.

## E. Bàn giao S3.6

S3.6 dùng trạng thái PendingApproval, `AssignedApproverId`, `SubmittedAt`, ETag aggregate và lịch sử bất biến hiện có. Khi duyệt, từ chối hoặc trả lại, kiểm lại chính người được gán, quan hệ quản lý, quyền Assigned và Department hiện tại cùng quy tắc cấm tự duyệt. Dùng lịch sử cho từng quyết định, nhóm commit với audit, outbox và replay. Hạn nộp của kỳ không tự chặn xét duyệt yêu cầu đã nộp. Quy tắc xử lý yêu cầu bị kẹt do quản lý mất điều kiện vẫn cần quyết định.

Seed `DepartmentManager` hiện chỉ cấp Assigned cho `requisitions.approve`. Cấu hình thêm Department cho quản lý được phép trước khi sử dụng thực tế, giữ đúng một quản lý hợp lệ sau khi loại requester. Việc dùng môi trường chung còn cần xử lý SEC-01 và phê duyệt migration. Công việc dừng ở S3.5.
