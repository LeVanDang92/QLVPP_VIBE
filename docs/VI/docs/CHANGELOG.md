# Lịch sử thay đổi
Tùy chọn; dùng nhóm Keep a Changelog và Semantic Versioning cho release ứng dụng. Ghi thay đổi có ý nghĩa với người dùng/vận hành, không từng commit. Chưa phát hành ứng dụng.

## [Unreleased]
### Security
- S5.11 xác nhận tài khoản SQL hiện dùng trên IIS có quyền đọc và thêm bút toán sổ kho, không có quyền UPDATE, DELETE hoặc ALTER. [Báo cáo nghiệm thu Sprint 5](../../reports/SPRINT-05-ACCEPTANCE.md)
- S4.9 ghi nhận tài khoản SQL runtime tại thời điểm đó có quyền UPDATE và DELETE trên sổ kho. Kết quả này chặn nghiệm thu Sprint 4 tại thời điểm kiểm tra. [Báo cáo nghiệm thu Sprint 4](../../reports/SPRINT-04-ACCEPTANCE.md)

### Added
- S5.10 thêm xuất CSV theo nhà cung cấp từ dữ liệu đơn mua đã chốt và kiểm ba quyền All. [Báo cáo S5.10](../../reports/SPRINT-05-10-VENDOR-EXPORT.md)
- S5.9 thêm giao diện mua hàng, danh sách, lập/sửa nháp và chi tiết đơn, kèm nhóm nhà cung cấp, nguồn giá, xác nhận và hủy theo phiên bản. [Báo cáo S5.9](../../reports/SPRINT-05-09-PURCHASE-ORDER-UI.md)
- S5.8 thêm hủy đơn mua và giải phóng phần phân bổ còn mở trong một giao dịch, giữ lịch sử và chặn khi có phụ thuộc nhận hàng. [Báo cáo S5.8](../../reports/SPRINT-05-08-PURCHASE-CANCELLATION.md)
- S5.7 thêm xác nhận đơn mua trong một giao dịch và dùng phân bổ đã xác nhận để kiểm thiếu, sửa nháp, giữ hàng và hủy yêu cầu. [Báo cáo S5.7](../../reports/SPRINT-05-07-PURCHASE-CONFIRMATION.md)
- S5.6 thêm API nháp đơn mua, cấp số trong giao dịch, chọn giá trên máy chủ và phân bổ nhu cầu tạm thời. [Báo cáo S5.6](../../reports/SPRINT-05-06-PURCHASE-DRAFTS.md)
- S5.5 thêm aggregate đơn mua hàng, quy tắc tiền VND, nguồn giá tùy chọn và schema SQL bổ sung. [Báo cáo S5.5](../../reports/SPRINT-05-05-PURCHASE-ORDER-FOUNDATION.md)
- S5.4 thêm màn Angular quản lý báo giá, tra giá theo ngày và tạo kỳ giá theo quyền. [Báo cáo S5.4](../../reports/SPRINT-05-04-QUOTATION-PRICE-UI.md)
- S5.3 bổ sung lịch sử và tra cứu giá hiệu lực theo quyền, đóng và mở kỳ giá trong cùng giao dịch, lập lịch outbox BR-09. [Báo cáo S5.3](../../reports/SPRINT-05-03-SUPPLIER-PRICE-HISTORY.md)
- S5.2 bổ sung gửi duyệt, chấp nhận, từ chối báo giá và hủy nháp với kiểm tra phiên bản, replay và audit giao dịch. Chấp nhận báo giá giữ nguyên giá hiệu lực. [Báo cáo S5.2](../../reports/SPRINT-05-02-QUOTATION-LIFECYCLE.md)
- S5.1 bổ sung API nháp báo giá, cấp số QTN, chốt đơn vị theo dòng, sửa theo phiên bản và ẩn đơn giá theo quyền. Chuyển trạng thái và giá hiệu lực thuộc các mini-sprint sau. [Báo cáo S5.1](../../reports/SPRINT-05-01-QUOTATION-DRAFT.md)
- S4.8 bổ sung màn Tổng hợp nhu cầu, bộ lọc theo quyền, lịch sử giữ thực tế và hộp thoại giữ/nhả. [Báo cáo S4.8](../../reports/SPRINT-04-08-CONSOLIDATION.md)
- S4.7 bổ sung API chỉ đọc phần thiếu theo dòng yêu cầu, lọc và phân trang trên SQL với quyền điều phối hiện hành. [Báo cáo S4.7](../../reports/SPRINT-04-07-DEMAND-SHORTAGE.md)
- S4.6 bổ sung nhả toàn bộ phần đang giữ, kiểm phiên bản và ghi audit trong giao dịch trên schema hiện có. Nhả hết vẫn giữ lịch sử chặn hủy. [Báo cáo S4.6](../../reports/SPRINT-04-06-RESERVATION-RELEASE.md)
- S4.5 bổ sung giữ hàng kho trung tâm cho nhu cầu đã duyệt và kiểm tra lịch sử giữ trước khi hủy dưới cùng khóa yêu cầu. [Báo cáo S4.5](../../reports/SPRINT-04-05-STOCK-RESERVATION.md)
- S4.4 bổ sung API chỉ đọc và hai màn Angular tiếng Việt cho tồn kho, lịch sử biến động và bộ lọc theo quyền kho. [Báo cáo S4.4](../../reports/SPRINT-04-04-INVENTORY-QUERIES.md)
- S4.3 đưa biến động vật lý và cập nhật số dư chính xác vào cùng giao dịch sở hữu, có thứ tự khóa theo cặp tồn, kiểm tra trùng nguồn và chặn thời điểm trước biến động cuối. [Báo cáo S4.3](../../reports/SPRINT-04-03-INVENTORY-TRANSACTION.md)
- S4.2 bổ sung sổ biến động bất biến, số lượng có dấu, khóa nguồn bền vững, tham chiếu đảo và chỉ mục lịch sử. Luồng ghi sổ sẽ đưa ledger vào giao dịch sở hữu. [Báo cáo S4.2](../../reports/SPRINT-04-02-STOCK-MOVEMENT.md)
- S4.1 bổ sung mô hình và migration StockBalance với khóa kho–vật phẩm, số lượng thập phân chính xác và SQL rowversion. Tra cứu nội bộ phân biệt tham chiếu thiếu với cặp chưa có số dư. [Báo cáo S4.1](../../reports/SPRINT-04-01-STOCK-BALANCE.md)
- S3.8 cho người tạo hủy yêu cầu đủ điều kiện, giữ lịch sử, ghi sự kiện theo người nhận và giải phóng cặp kỳ/phòng đang hoạt động. [Báo cáo S3.8](../../reports/SPRINT-03-08-REQUISITION-CANCELLATION.md)
- S3.7 mở lại yêu cầu bị trả về để chỉnh sửa và gửi lại qua luồng gửi hiện có, chọn lại người duyệt và giữ lịch sử bất biến. [Báo cáo S3.7](../../reports/SPRINT-03-07-RETURNED-RESUBMISSION.md)
- S3.6 thêm phê duyệt một cấp, từ chối và trả về, kèm hàng đợi theo phạm vi, lịch sử bất biến và sự kiện thông báo ghi trong cùng giao dịch. [Báo cáo S3.6](../../reports/SPRINT-03-06-APPROVAL-WORKFLOW.md)
- S3.5 gửi bản nháp đã lưu đến một quản lý hợp lệ và ghi lịch sử chuyển trạng thái, audit và sự kiện outbox trong cùng giao dịch. [Báo cáo S3.5](../../reports/SPRINT-03-05-REQUISITION-SUBMISSION.md)
- S3.4 thêm luồng tạo và sửa bản nháp theo phạm vi quyền, cấp số trong giao dịch, gộp số lượng chính xác, lưu đơn vị lịch sử và kiểm tra phiên bản của yêu cầu. [Báo cáo S3.4](../../reports/SPRINT-03-04-REQUISITION-DRAFT.md)
- S3.3 thêm quản lý kỳ đặt hàng tháng, hạn theo giờ Việt Nam, các thao tác vòng đời, audit cùng giao dịch và outbox theo người nhận. [Báo cáo S3.3](../../reports/SPRINT-03-03-ORDER-CYCLES.md)
- S3.2 thêm lưu outbox theo người nhận cùng giao dịch và ràng buộc EventKey duy nhất. Đã kiểm tra commit nguyên tử, rollback, từ chối trùng và tương thích idempotency replay trên SQL Server 2016 TEST. [Báo cáo và bàn giao S3.2](../../reports/SPRINT-03-02-TRANSACTIONAL-OUTBOX.md)
- S3.1 thêm cấp số chứng từ trong giao dịch. `REQ` lấy kỳ từ kỳ đặt hàng, dãy từ 1 đến giới hạn bigint. Đã kiểm tra khởi tạo, cấp đồng thời và rollback trên SQL Server 2016 TEST. [Báo cáo và bàn giao S3.1](../../reports/SPRINT-03-01-DOCUMENT-NUMBERING.md)
- Baseline tài liệu v1.0 đã duyệt: PRD, kiến trúc, quy tắc, schema, API, bảo mật, UI; bộ song ngữ tương ứng.
- Kế hoạch Phase 0 và hướng dẫn setup VS Code.
- Thêm mô hình phòng ban, nhân viên và phân công trưởng phòng với kiểm thử đơn vị.
- Thêm migration Identity, tổ chức và danh mục quyền mặc định. Đã kiểm tra trên database SQL Server 2016 dành riêng cho kiểm thử.
- Thêm khởi tạo quản trị viên đầu tiên và các API phiên Identity cho đăng nhập, hồ sơ, đổi mật khẩu và đăng xuất.
- Thêm màn hình Angular cho đăng nhập, đổi mật khẩu lần đầu, thông tin tài khoản và đăng xuất.
- Thêm xác nhận email và khôi phục mật khẩu qua Identity, hỗ trợ SMTP và kiểm thử bằng hộp thư giả lập.
- Thêm danh sách quản trị có kiểm tra quyền và phân công trưởng phòng với ETag và ghi audit trong giao dịch.
- Thêm biểu mẫu quản trị, sửa người dùng và vai trò kèm thu hồi phiên, sửa dữ liệu tổ chức, tra cứu nhật ký theo quyền và lưu khóa chống trùng cho POST quản trị trên SQL Server.
- Thêm quản lý danh mục vật phẩm với tìm kiếm, lọc trạng thái, kiểm tra phiên bản, ghi audit khi ngừng hoạt động và lưu khóa chống trùng trên SQL Server. Migration bổ sung bảng danh mục đã được kiểm tra trên database SQL Server kiểm thử.
- Thêm quản lý đơn vị tính theo quyền catalog, bộ lọc trạng thái, kiểm tra phiên bản và nhật ký thay đổi. Đã kiểm tra schema và sáu đơn vị khởi tạo đã duyệt trên database SQL Server kiểm thử, gồm trường hợp chạy lại seed sau khi tùy chỉnh dữ liệu.
- Thêm quản lý vật phẩm với bộ chọn danh mục và đơn vị tính, ngưỡng tồn kho thập phân chính xác, kiểm tra phiên bản và nhật ký thay đổi. Đã kiểm tra migration và việc bảo toàn tham chiếu đã ngừng hoạt động trên database SQL Server kiểm thử.
- Thêm quản lý nhà cung cấp với thông tin liên hệ tùy chọn, phân quyền nhà cung cấp, lọc trạng thái, kiểm tra phiên bản và nhật ký thay đổi. Đã kiểm tra migration bổ sung bảng trên database SQL Server kiểm thử.
- Thêm quản lý kho với phạm vi đọc, bộ chọn phòng ban, kiểm tra phiên bản, audit và idempotency trên SQL. Đã kiểm tra schema, ràng buộc duy nhất khi tạo đồng thời và seed kho trung tâm trên database SQL Server kiểm thử.
- Thêm thay thế phân công kho trong Quản lý người dùng, có audit. Phân công giới hạn phạm vi đọc thông tin kho khi đi kèm quyền tương ứng. Thay đổi phân công làm hết hiệu lực các phiên hiện có của tài khoản đích.
### Đã sửa
- Trang nghiệp vụ và bảng tận dụng chiều rộng vùng nội dung. Ô tìm kiếm, ô chọn và ô ngày trong các bộ lọc được căn đều. Danh sách yêu cầu vật phẩm và kỳ đặt hàng có trạng thái riêng khi trống. [Hướng dẫn bố cục](UI-DESIGN.md#layout-và-điều-hướng)
- S3.9 tải lại kỳ đặt hàng hiện tại sau khi thử lại thành công và đưa focus về nút thao tác khi người dùng đóng hộp thoại yêu cầu. [Báo cáo nghiệm thu Sprint 3](../../reports/SPRINT-03-ACCEPTANCE.md)
- Phân công và ngừng kho dùng cùng khóa bản ghi. Giao dịch idempotent được thử lại khi SQL Server chọn làm nạn nhân deadlock.
- OpenAPI ghi đúng mã thành công và các header bắt buộc. Bộ Playwright mô phỏng chạy trên máy chủ frontend riêng với cấu hình proxy rỗng.
### Changed
- Các thao tác từ danh sách dùng hộp thoại tại danh mục, nhà cung cấp, kho, yêu cầu, mua hàng và quản trị. Khi đóng, danh sách tải lại theo bộ lọc và trang đang dùng.
- Thêm `npm run api:generate` để tái sinh Angular service và model từ OpenAPI Development hoặc file đã lưu. [Hướng dẫn sinh client](../README.md#sinh-angular-api-client)
- S5.11 đã kiểm chứng luồng mua hàng đầu cuối và nâng cấp từ Sprint 4 lên Sprint 5 trên SQL Server 2016 cách ly. Báo cáo nghiệm thu theo dõi các kiểm tra hợp đồng API còn lại. [Báo cáo nghiệm thu Sprint 5](../../reports/SPRINT-05-ACCEPTANCE.md)
- Runtime từ .NET 9 ban đầu sang .NET 11 STS còn hỗ trợ; khóa bản vá package lúc bootstrap.
### Security
- Đặc tả cookie cùng origin, phạm vi quyền và audit.
- Thêm endpoint cấp cookie antiforgery và xác thực yêu cầu ghi qua API controller. Kiểm thử xác nhận thuộc tính cookie bảo mật và phản hồi `CSRF_INVALID`.

Mỗi release tương lai thêm version và ngày ISO; dùng Added, Changed, Deprecated, Removed, Fixed, Security khi có nội dung. Ghi breaking API/schema và hướng dẫn migration/rollback. Không coi hoàn thành tài liệu là đã phát hành ứng dụng.
