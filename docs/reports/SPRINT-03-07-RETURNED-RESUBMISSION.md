# S3.7 — Chỉnh sửa yêu cầu bị trả về và gửi lại

Ngày báo cáo 30/11/2026. **S3.7-T01 đến T12 hoàn tất trên môi trường kiểm thử.** Phạm vi nghiệm thu là Returned → Draft → PendingApproval trên SQL Server 2016.

## Hạng mục

| Hạng mục | Kết quả triển khai |
|---|---|
| T01–T05 | Xác minh nền S3.3–S3.6, thêm chuyển trạng thái, kiểm quyền người tạo và hạn, đưa vào API, dùng lại form và PUT bản nháp. |
| T06–T09 | Dùng lại Submit, chọn lại người duyệt, kiểm phiên bản và ý định, giữ lịch sử và phát outbox theo từng lần nộp. |
| T10–T12 | Hiển thị lý do trả về và hạn hiện tại, xác nhận mở bản nháp, gửi lại qua form hiện có, kiểm thử hồi quy và bàn giao. |

## Quy tắc đã duyệt

- `POST /api/v1/requisitions/{id}/edit-returned` nhận body bỏ qua được hoặc `{reason}` tùy chọn, tối đa 1.000 ký tự sau trim. Cần `requisitions.edit Own`, đúng người tạo, nhân viên và phòng ban đang hoạt động, CSRF, UUID Idempotency-Key và If-Match. Kết quả trả 200 và ETag mới.
- Returned → Draft giữ yêu cầu, số chứng từ, kỳ, phòng và toàn bộ dòng. `AssignedApproverId` và `SubmittedAt` được xóa ở trạng thái Draft. Một ApprovalAction và audit ghi cùng giao dịch với trạng thái và replay record. Bước mở bản nháp không tạo outbox.
- Sau đó dùng PUT bản nháp và POST `/submit` với phiên bản hiện tại và key của ý định mới. Submit giữ yêu cầu ít nhất một dòng, kiểm vật phẩm và đơn vị cơ sở, chọn đúng một quản lý hiện hành khác người tạo với cả Assigned và Department. Mỗi Submit thành công tạo một ApprovalAction và `requisition.submitted` mới cho quản lý vừa gán, định danh bằng ID lịch sử theo S3.2.
- Timeline giữ các chuyển trạng thái theo thời điểm và ID. Đọc lịch sử theo quyền đọc yêu cầu, kể cả Draft đã xóa `SubmittedAt`, kỳ Closed hoặc hết hạn. Lịch sử chuyển trạng thái và dòng vật phẩm hiện tại được hiển thị riêng.

## Giao dịch và dữ liệu

Mở lại bản nháp và Submit dùng cùng giao dịch Serializable và thứ tự khóa idempotency → kiểm quyền → khóa kỳ → khóa yêu cầu. Cả hai kiểm tra kỳ Open và giờ UTC server trước hạn. Quyền PUT bản nháp và kiểm hạn hiện có tiếp tục áp dụng. Hạn của kỳ được đọc sau khi nhận khóa. Cơ chế retry deadlock chạy lại giao dịch theo phiên bản được gửi.

Mỗi replay kiểm quyền hiện tại và trả phản hồi đã lưu, kể cả phản hồi đó có phiên bản cũ. Giao diện tải lại chi tiết trước khi mở form để lấy trạng thái hiện hành. Replay không thay đổi dữ liệu hay tạo thêm sự kiện. Ghi mới dùng RowVersion của yêu cầu, kể cả khi chỉ sửa dòng vật phẩm.

Không cần migration mới. Sử dụng `procurement.ApprovalActions`, chỉ mục lịch sử và filtered unique index đang có. Returned, Draft và PendingApproval giữ cặp kỳ/phòng. S3.7 không cấp số mới, không tạo dữ liệu tồn kho.

Kiểm tra chỉ đọc cuối cùng xác nhận `VPP_VIBE_TEST_DB` có 18 migration và không còn dữ liệu thử S3.7. `VPP_VIBE_DB` vẫn có 5 migration đến `AddAdministrationIdempotency`.

## Kiểm chứng

| Kiểm tra đã chạy | Kết quả |
|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode`, build `-warnaserror`, `dotnet format ... --verify-no-changes` | Đạt. Build 0 lỗi và 0 cảnh báo. |
| `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build` | Model khớp migration đang có. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 197 đạt, 0 lỗi, 0 bỏ qua. Domain 74, Application 59, Architecture 6 và API Integration 58. Bao gồm hồi quy S3.1–S3.6. |
| SQL Server 2016 TEST | Xác minh hai lần trả về, hai lần mở lại và ba lần gửi. Lịch sử bảy dòng giữ nguyên lý do và người trả về. Quản lý thay đổi A → B → A. Outbox có ba lần gửi và hai lần trả về với key khác nhau. Replay cũ trả phiên bản lịch sử và dữ liệu hiện tại giữ nguyên. Đã thử mất quyền trước replay, hai lần mở lại cạnh tranh, ETag cũ do chỉ sửa dòng và lỗi ghi replay làm hoàn tác toàn giao dịch. |
| Cạnh tranh kỳ trên SQL TEST | Khi hết hạn trong lúc chờ khóa hoặc giao dịch đóng kỳ thắng trước, Edit Returned bị từ chối. API mở lại và gia hạn khôi phục điều kiện. Hai lần gửi cùng cạnh tranh với giao dịch gia hạn đang giữ khóa, lần thắng đọc hạn mới và trả 200, lần còn lại trả 412. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0`, `npm run build`, `npm run lint`, `npm run format:check`, `npm test -- --watch=false` | Đạt, 25 ca Angular. Lượt build trung gian báo marker i18n lồng ở nút gửi lại. Đã sửa và build lại. |
| `npm run e2e -- --workers=2 --timeout=60000` | 33 đạt. Ca HTTP mô phỏng kiểm tra lý do trả về gần nhất, hạn, retry cùng key, mở lại bản nháp, sửa lượng và gửi lại với key mới. |
| `dotnet publish src/backend/OfficeSupply.Api --no-restore -c Release` và Chromium qua HTTPS trên SQL TEST | Đạt. Quản lý trả về, người tạo mở bản nháp, sửa số lượng và gửi lại qua API thật. SQL xác nhận hai lần nộp có history/outbox riêng, một sự kiện trả về và bộ đếm REQ giữ nguyên. Dữ liệu thử đã được dọn. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` và `npm audit --audit-level=high --fetch-retries=0` | Nguồn quét báo không có gói có lỗ hổng. |

## Tệp và bàn giao S3.8

- Backend trong `Domain/Procurement/Requisition.cs`, `Application/Features/Requisitions`, hợp đồng Procurement, `RequisitionsController` và `RequisitionStore`. Dùng lại lock kỳ, resolver người duyệt, cập nhật Draft, audit, idempotency và outbox. Không thay đổi EF schema.
- Angular trong `features/requests/requisitions/` mở rộng chi tiết, quyền thao tác, client và hộp thoại. Kiểm thử bổ sung trong `ReturnedRequisitionTests.cs`, `RequisitionDraftApiTests.Resubmission.cs`, OpenAPI và `e2e/requisitions.spec.ts`. Tài liệu bị ảnh hưởng đã đồng bộ ở bản Anh và Việt. Workspace chưa có ROADMAP.md và không có metadata Git để chạy Git diff.
- S3.8 giữ trạng thái và ý nghĩa unique slot hiện có. Chỉ Rejected và Cancelled giải phóng cặp kỳ/phòng. Rejected là trạng thái kết thúc. Khi triển khai hủy, dùng RowVersion, lịch sử bất biến, giao dịch audit/outbox/idempotency và xem xét các ràng buộc reservation, purchase và issue trước khi quyết định.

Điều kiện môi trường chung vẫn gồm cấp đủ Assigned và Department cho quyền duyệt, xử lý SEC-01 và xác minh IIS staging. Chưa gửi thông báo thật. Công việc dừng ở S3.7.
