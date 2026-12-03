# S3.6 — Phê duyệt yêu cầu

Ngày báo cáo 30/11/2026. **S3.6-T01 đến T12 hoàn tất trên môi trường kiểm thử.** Nghiệm thu quyết định một cấp cho yêu cầu PendingApproval.

## Phạm vi và triển khai

| Hạng mục | Kết quả triển khai |
|---|---|
| T01–T04 | Đối chiếu S3.5, thêm ba chuyển trạng thái, kiểm tra lý do và dùng tiếp bảng ApprovalActions. |
| T05–T09 | Kiểm tra quản lý được gán, giao dịch Serializable, RowVersion, replay, audit, history, outbox và ba API action. |
| T10–T11 | Hàng đợi Chờ tôi phê duyệt, hộp thoại xác nhận và lịch sử đặt cùng trang chi tiết. |
| T12 | Kiểm thử hồi quy và xác minh môi trường TEST. Kết quả từng kiểm tra được ghi bên dưới. |

- Chỉ chuyển từ PendingApproval sang Approved, Rejected hoặc Returned. Phê duyệt có thể bỏ lý do. Từ chối và trả về cần lý do sau khi bỏ khoảng trắng hai đầu, tối đa 1.000 ký tự. Giữ nguyên số yêu cầu, người tạo, phòng ban, kỳ, người duyệt, giờ nộp và các dòng.
- Quyết định yêu cầu cả Assigned và Department cho `requisitions.approve`, đúng người được gán, khác người tạo và còn là quản lý hợp lệ của phòng ban đang hoạt động. Các luồng đọc tiếp tục theo `requisitions.view`. Kỳ đã đóng hoặc hết hạn vẫn cho phép quyết định yêu cầu đã nộp.
- Ba POST `/api/v1/requisitions/{id}/approve|reject|return` yêu cầu CSRF, Idempotency-Key UUID và If-Match. Kết quả trả chi tiết và ETag mới. Hàng đợi dùng `assignedToMe=true`, áp dụng bộ lọc và quyền trước count và phân trang. Chi tiết thêm `approvalHistory`, sắp theo OccurredAt rồi ID và chỉ trả mã tài khoản, trạng thái, lý do, thời điểm.
- Một quyết định ghi một ApprovalAction mới, audit và một outbox `requisition.approved`, `requisition.rejected` hoặc `requisition.returned` cho người tạo. ID ApprovalAction là occurrenceId. Payload v1 dùng envelope S3.2 với số yêu cầu và trạng thái kết quả.

## Quyền, tính nhất quán và migration

Quyết định lấy khóa idempotency, kiểm quyền hiện tại, khóa cập nhật trên khóa chính của yêu cầu rồi kiểm tra tư cách quản lý trong giao dịch Serializable. Các lần đọc giữ dữ liệu tài khoản, nhân viên, phòng ban, phân công và quyền cần thiết đến commit. Replay kiểm lại quyền trước khi trả phản hồi đã lưu. RowVersion bảo vệ từ lúc đọc tới lúc UPDATE. SQL Server có thể hủy một giao dịch khi deadlock, khi đó hệ thống dùng cơ chế retry theo toàn bộ giao dịch hiện có. Hàng đợi đếm và lấy trang trong cùng giao dịch đọc.

Dùng nguyên bảng `procurement.ApprovalActions` và filtered unique index của S3.4. Rejected giải phóng cặp kỳ/phòng, Approved và Returned giữ cặp này. Chức năng quyết định chỉ ghi yêu cầu, lịch sử, audit, outbox và idempotency. EF model khớp migration hiện có nên không cần migration mới.

Kiểm tra chỉ đọc cuối cùng xác nhận `VPP_VIBE_TEST_DB` có 18 migration và không còn fixture S3.6. `VPP_VIBE_DB` vẫn có 5 migration đến `AddAdministrationIdempotency`.

## Kiểm chứng

| Kiểm tra | Kết quả |
|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, build `-warnaserror`, `dotnet format ... --verify-no-changes` | Đã chạy restore, build và format. Build đạt 0 lỗi, 0 cảnh báo. |
| `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build` | Model khớp migration. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 191 đạt, 0 lỗi, 0 bỏ qua. Domain 69, Application 59, Architecture 6 và API Integration 57. Có hồi quy đến S3.5. |
| SQL Server 2016 TEST trong suite API | Cả ba quyết định thành công trên kỳ đã đóng và quá hạn. Kiểm tra phạm vi trước count, cấm tự duyệt, thiếu quyền, quản lý khác phòng, tài khoản ngừng và replay khi quản lý mất phân công. Quan sát kết nối chờ khóa khi phép duyệt hoặc phân công đang bị gỡ. Hai quyết định đối nghịch cho một 200 và một 412. Ép lỗi từng bảng history, audit và outbox đều hoàn tác. Kiểm tra trực tiếp filtered index cho cả ba trạng thái kết quả. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false` | Đạt, 25 ca Angular. |
| `npm run e2e -- --workers=2 --timeout=60000` | 31 đạt. Ca dùng HTTP mô phỏng kiểm tra hàng đợi, lý do bắt buộc, tải lại khi ETag cũ, giữ key khi retry và rời hàng đợi sau quyết định. |
| `dotnet publish src/backend/OfficeSupply.Api --no-restore -c Release` và Chromium qua HTTPS trên SQL TEST | Đạt. Người tạo nộp yêu cầu, quản lý đăng nhập riêng và phê duyệt từ hàng đợi. Kiểm tra ETag, số lượng, lịch sử và yêu cầu rời hàng đợi. SQL xác nhận một quyết định, một outbox cho người tạo và bộ đếm REQ giữ nguyên. Dữ liệu thử đã được dọn. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` và `npm audit --audit-level=high --fetch-retries=0` | Nguồn quét báo không có gói có lỗ hổng. |

Đầu quá trình kiểm thử, truy vấn LINQ dùng chung chưa dịch được sang SQL Server. Đã đổi sang truy vấn trên thực thể DepartmentManager và chạy lại hồi quy S3.5. Hai ca trung gian đã sửa cách kiểm tra HTTP 400 của model validation và tránh đọc stream HTTP hai lần. Workspace thiếu metadata Git nên chưa có Git diff.

Chromium qua API thật chạy luồng Phê duyệt. Từ chối và Trả về được kiểm tra bằng API tích hợp SQL thật, với ca Từ chối bổ sung ở Playwright mô phỏng HTTP. Chưa chạy IIS staging, kiểm thử tải hoặc giao thông báo thật.

## Tệp và bàn giao

- Backend gồm domain `Requisition` / `ApprovalAction`, Application `Features/Requisitions`, DTO Procurement, `RequisitionsController`, policy và ba phần của `RequisitionStore`. Tái sử dụng quyền đọc, rowversion, outbox, audit và idempotency của S3.2–S3.5.
- Angular trong `features/requests/requisitions/` dùng lại danh sách, chi tiết, picker và hộp thoại xác nhận. Thêm ca xUnit domain, API SQL, OpenAPI và Playwright. Đồng bộ API-CONTRACTS, SECURITY, ARCHITECTURE, DATA-SCHEMA, UI-DESIGN và CHANGELOG ở bản Anh và Việt. Không có ROADMAP.md trong workspace.
- S3.7 nhận Returned ở chế độ chỉ đọc, giữ vật phẩm, đơn vị và số lượng đã nộp cùng toàn bộ lịch sử. Khi triển khai sửa và nộp lại, kiểm tra quyền, kỳ mở và hạn loại trừ theo hợp đồng đã duyệt. Mỗi lần nộp và mỗi quyết định cần occurrenceId riêng để giữ dedup theo người nhận.
- Sprint 4 đọc các dòng Approved làm nguồn nhu cầu. S3.6 chưa phát sinh giữ hàng, đơn mua hay dịch chuyển tồn kho.

Seed DepartmentManager hiện chỉ có Assigned cho `requisitions.approve`. Cần cấu hình thêm Department cho quản lý được phép. Quy tắc xử lý yêu cầu bị kẹt do quản lý mất điều kiện vẫn thuộc quyết định sau. Triển khai môi trường chung còn phụ thuộc SEC-01, migration các sprint trước và kiểm tra IIS staging. Công việc dừng ở S3.6.
