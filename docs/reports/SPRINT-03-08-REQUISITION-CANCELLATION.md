# S3.8 — Hủy yêu cầu vật phẩm

Ngày báo cáo 30/11/2026. **S3.8-T01 đến T13 hoàn tất trên môi trường kiểm thử.** Phạm vi nghiệm thu là hủy yêu cầu đủ điều kiện trên SQL Server 2016 TEST.

## Hạng mục và quyết định đã duyệt

| Hạng mục | Kết quả triển khai |
|---|---|
| T01–T05 | Đối chiếu nền S3.4–S3.7, thêm chuyển trạng thái, lý do bắt buộc, quyền người tạo và cổng phụ thuộc BR-03. |
| T06–T10 | API hủy giao dịch, RowVersion, replay, lịch sử, audit, outbox và kiểm thử giải phóng cặp kỳ/phòng. |
| T11–T13 | Hộp thoại hủy, hiển thị chỉ đọc, kiểm thử và tài liệu bàn giao. |

- Draft, Returned và Approved có thể chuyển sang Cancelled sau khi kiểm quyền và phụ thuộc. Kỳ đóng hoặc hết hạn vẫn có thể hủy. Cancelled là trạng thái kết thúc.
- `POST /api/v1/requisitions/{id}/cancel` chỉ nhận lý do không rỗng, tối đa 1.000 ký tự sau trim. Yêu cầu đúng người tạo có `requisitions.cancel Own` và còn thuộc phòng ban hợp lệ, cùng CSRF, If-Match mạnh và Idempotency-Key UUID. Thành công trả 200 và ETag cập nhật.
- Giữ ID, số yêu cầu, kỳ, phòng ban, người tạo, thông tin nộp, vật phẩm, số lượng và lịch sử đã ghi. Ghi một dòng ApprovalAction và audit. Nếu yêu cầu có người duyệt đã gán, phát một `requisition.cancelled` cho người đó qua envelope S3.2, dùng ID ApprovalAction làm occurrenceId. Draft chưa có người duyệt chỉ ghi lịch sử và audit.
- Hủy, lịch sử, audit, outbox khi áp dụng và replay record commit cùng giao dịch. Replay kiểm lại quyền hiện tại và trả phản hồi gốc. Khi phiên bản cũ, giao diện tải lại chi tiết và yêu cầu xác nhận lại. Sau khi hủy, chi tiết chỉ đọc và lý do hiển thị từ lịch sử.

## Kiểm tra phụ thuộc và tính nhất quán

Source, EF migration và catalog TEST hiện có yêu cầu, dòng yêu cầu, kỳ, lịch sử và dữ liệu danh mục kho. Chưa có ghi nhận giữ hàng, phân bổ mua hoặc xuất kho của yêu cầu. Cổng BR-03 chỉ chấp nhận lịch sử migration có 18 bản ghi đến `AddRequisitionSubmissionHistory` và catalog đã biết của hai schema. Bất kỳ table, view, synonym hoặc external table ngoài danh sách hiện có trong procurement/inventory đều chặn hủy. Thiếu quyền đọc migration history hoặc VIEW DEFINITION trên hai schema cũng trả 409 `REQUISITION_DOWNSTREAM_BLOCKED`. Không thêm bảng hoặc cột nghiệp vụ.

Giao dịch Serializable lấy khóa idempotency, kiểm quyền, khóa kỳ rồi khóa PK của yêu cầu giống các luồng người tạo khác. Khóa kỳ phối hợp với thao tác tạo yêu cầu thay thế. Sau khi hủy commit, filtered unique index giải phóng cặp kỳ/phòng. Rollback giữ cặp này. Yêu cầu thay thế vẫn phải qua quy tắc kỳ đang mở, còn hạn và được cấp ID/số mới.

Kiểm tra chỉ đọc cuối cùng xác nhận `VPP_VIBE_TEST_DB` có 18 migration và không còn dữ liệu, view hay SQL user thử của S3.8. `VPP_VIBE_DB` vẫn có 5 migration đến `AddAdministrationIdempotency`.

## Kiểm chứng

| Kiểm tra đã chạy | Kết quả |
|---|---|
| `dotnet restore OfficeSupplyManagement.slnx --locked-mode` | Đã khôi phục theo lockfile. |
| `dotnet build OfficeSupplyManagement.slnx --no-restore -warnaserror` và `dotnet format ... --verify-no-changes` | Build 0 cảnh báo, 0 lỗi sau khi sửa kiểu enum nullable trong nhánh hủy. Format đạt. |
| `dotnet tool run dotnet-ef migrations has-pending-model-changes --no-build` | EF model khớp migration đang có. |
| `dotnet test --solution OfficeSupplyManagement.slnx --no-build` | 204 đạt, 0 lỗi, 0 bỏ qua. Domain 79, Application 59, Architecture 6, API Integration 60. Hồi quy S3.1–S3.7 đạt. Ca trung gian đã tách HTTP 415 khi thiếu Content-Type và 400 khi JSON thiếu reason. |
| SQL Server 2016 TEST | Xác minh đúng quyền, Draft/Returned/Approved, kỳ đã đóng và hết hạn, phiên bản cũ, hủy cạnh tranh với hủy/sửa/gửi, unique slot giữ khi rollback và được giải phóng khi commit. Yêu cầu thay thế có ID và số khác. Ép lỗi ghi replay sau các ghi đầu tiên xác nhận hoàn tác trạng thái, lịch sử, audit và outbox đang chờ. |
| Cổng BR-03 trên SQL TEST | Schema hiện hành cho phép. Một migration marker thử, một view thử trong giao dịch rollback và một SQL user thử thiếu quyền metadata đều làm cổng từ chối. Không tạo bảng nghiệp vụ hậu cần. |
| `npm ci --prefer-offline --no-audit --fetch-retries=0`, build, lint, format và `npm test -- --watch=false` | Đạt. 25 ca Angular. Lượt cài đầu gặp khóa tệp Windows EBUSY, cài lại thành công. |
| `npm run e2e -- --workers=2 --timeout=60000` | 34 đạt, gồm ca lý do bắt buộc, xung đột 409/412, retry cùng key và chi tiết chỉ đọc qua HTTP mô phỏng. |
| `dotnet publish src/backend/OfficeSupply.Api --no-restore -c Release` và Chromium qua HTTPS trên SQL TEST | Đạt. Tạo, gửi, quản lý phê duyệt và người tạo hủy từ hộp thoại. Tải lại thấy trạng thái Đã hủy, lý do và lịch sử. SQL ghi đúng một sự kiện hủy cho quản lý đã gán, bộ đếm REQ giữ nguyên và số dòng cùng checksum của bảng kho khớp trước/sau. Dữ liệu trình duyệt đã được dọn. |
| `dotnet package list --project OfficeSupplyManagement.slnx --no-restore --vulnerable --include-transitive` và `npm audit --audit-level=high --fetch-retries=0` | Hai nguồn quét báo không có gói có lỗ hổng. |

## Tệp và bàn giao

- Backend trong `Domain/Procurement/Requisition.cs`, handler và owner operation, policy, controller, store giao dịch và `RequisitionCancellationBoundary.cs`. Tái sử dụng ApprovalActions, audit, outbox, idempotency, khóa kỳ và filtered unique index.
- Angular trong feature Requests, gồm kiểm quyền thao tác, client typed, hộp thoại xác nhận và chi tiết chỉ đọc. Kiểm thử mới gồm `RequisitionCancellationTests.cs`, `RequisitionDraftApiTests.Cancellation.cs`, OpenAPI và Playwright. Đồng bộ API-CONTRACTS, SECURITY, ARCHITECTURE, DATA-SCHEMA, UI-DESIGN và CHANGELOG hai ngôn ngữ. Workspace thiếu Git metadata và không có ROADMAP.md.
- **S3.9** kiểm tra hồi quy toàn bộ vòng đời và phạm vi quyền, gồm yêu cầu hủy được đọc lại, cặp kỳ/phòng được giải phóng, trạng thái kết thúc và replay.
- **Cổng nghiệm thu bắt buộc trước Sprint 4 hoặc bất kỳ luồng ghi giữ hàng, mua hàng hay xuất kho nào**. Thay cổng tương thích schema bằng kiểm tra phụ thuộc lịch sử của mọi dòng yêu cầu. Giữ nguyên các bản ghi đã giải phóng, đã hủy phân bổ hoặc đã đảo để kiểm BR-03. Ghi hậu cần và hủy phải phối hợp bằng cùng khóa nhu cầu và khóa dải cho trường hợp chưa có bản ghi. Hủy thắng trước thì luồng hậu cần phải từ chối yêu cầu Cancelled. Phụ thuộc cấm thắng trước thì hủy phải bị từ chối. Bắt buộc chạy hai hướng cạnh tranh trên SQL trước khi bật các luồng này. RowVersion của cha chưa bảo vệ được lệnh chèn không sửa cha.

Kiểm thử cạnh tranh với giữ hàng, phân bổ mua và xuất kho thật được hoãn đến khi các module tồn tại. Chưa kiểm tra IIS staging, tải hoặc gửi thông báo thật. Môi trường chung còn phụ thuộc SEC-01 và phê duyệt migration các sprint trước. Công việc dừng ở S3.8.
