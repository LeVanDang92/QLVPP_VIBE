# AGENTS.md — QLVPP
Đọc file này trước mỗi task coding. Website VPP nội bộ, .NET 11 / Angular 22 / SQL Server, sáu project backend, monolith module theo layer. Identifier tiếng Anh; UI tiếng Việt.

## Điều hướng context
| Task | Đọc |
|---|---|
| Mọi thay đổi | docs/PROJECT-RULES.md; phần liên quan docs/PRD.md |
| Bootstrap, kiến trúc, refactor | docs/ARCHITECTURE.md, README.md |
| Backend/API | docs/ARCHITECTURE.md, docs/API-CONTRACTS.md, docs/SECURITY.md |
| Database, kho, mua, tài chính | docs/DATA-SCHEMA.md, docs/PRD.md, docs/SECURITY.md |
| Frontend | docs/ARCHITECTURE.md, docs/API-CONTRACTS.md, docs/UI-DESIGN.md, docs/SECURITY.md |
| Auth, quyền, báo cáo/export | docs/SECURITY.md, docs/API-CONTRACTS.md |

## Quy tắc
Không vi phạm project reference; không business logic controller, không sửa trực tiếp stock balance, không tin quyền client. Bảo toàn lịch sử, ghi sổ nguyên tử, scope, CSRF, concurrency, idempotency. Không secret/package trả phí mặc định. Không đổi ngữ nghĩa nghiệp vụ/thiết kế đã duyệt nếu chưa được duyệt; mặc định PRD là giả định triển khai cần xác nhận trước production. Đọc code/manifest thật trước sửa. File mâu thuẫn thì báo, không tự hòa giải âm thầm. Thay đổi nhỏ, giữ sửa đổi người dùng. Không lệnh phá hủy, mail thật, commit/push/deploy nếu chưa được phép.

Với thao tác danh sách triển khai mới hoặc thiết kế lại, mở Thêm, Sửa, Xóa và Chi tiết bằng hộp thoại Angular Material ngay trên danh sách. Giữ bộ lọc và trang hiện tại khi đóng hộp thoại. Xem quy ước hộp thoại trong docs/UI-DESIGN.md.

## Quy trình và kiểm tra
Inspect → plan → implement → test → review → cập nhật docs. Chạy các lệnh kiểm tra trên máy phát triển.
```powershell
dotnet --info
node --version
npm --version
git --version
dotnet restore OfficeSupplyManagement.slnx --locked-mode
dotnet build OfficeSupplyManagement.slnx --no-restore -warnaserror
dotnet test --solution OfficeSupplyManagement.slnx --no-build
cd src/frontend/office-supply-web
npm ci
npm run build
npm run lint
npm test -- --watch=false
npm run e2e
```
Tạo script nhất quán trong foundation. Báo file sửa, kết quả lệnh thật, giới hạn còn lại. Definition of Done trong PROJECT-RULES. Không tuyên bố test/implementation tồn tại nếu chưa kiểm. Dùng một bộ ngôn ngữ trong repo; duy trì bản dịch tương ứng khi phân phối docs.
