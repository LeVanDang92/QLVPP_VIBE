# Thiết kế UI
File độc lập tùy chọn; tuân baseline trước frontend. Giao diện quản trị nội bộ desktop-first, responsive tablet/điện thoại; mặc định tiếng Việt, sẵn sàng tiếng Anh. Angular Material 22 và CSS custom properties; không framework UI tự chế.

## Design token
Primary #1D4ED8, background #F8FAFC, surface #FFFFFF, text #0F172A, text phụ #475569, border #CBD5E1; success #166534, warning #92400E, danger #B91C1C. Status có text + icon/màu, không chỉ màu. Font system sans-serif hỗ trợ tiếng Việt (Segoe UI Windows); cơ sở 14px, tiêu đề trang 24px, mục 18px; spacing 4/8/12/16/24/32px, radius 6/8px, bóng nhẹ. Target tối thiểu 24x24 CSS px, ưu tiên 44px cho touch; WCAG 2.2 AA tương phản/focus, bàn phím. Kiểm tổ hợp màu thực tế.

## Layout và điều hướng
Desktop sidebar 248px, header 64px với menu user, badge thông báo, breadcrumb/title; main rộng linh hoạt, padding 24px. Dưới 1024px sidebar thu gọn, dưới 640px drawer, form xếp dọc, table scroll ngang có label rõ. Login riêng, hết phiên về login với return URL an toàn. Dashboard card: chờ duyệt, hạn kỳ mở, tồn thấp, PO mở, hạn thanh toán (chỉ khi có quyền). Nhóm menu: Dashboard, Requests, Purchasing, Inventory, Finance, Reports, Administration; notification trên header. Menu theo cặp permission, không chỉ tên role.

Giao diện hiện tại có sidebar 248px, thanh đầu trang 64px hiển thị vị trí và tài khoản, cùng menu mở theo yêu cầu dưới 1024px. Đăng nhập và khôi phục mật khẩu dùng bố cục riêng. Trang Tổng quan dẫn vào các phân hệ đã có theo quyền của tài khoản. Chỉ số vận hành, thông báo và liên kết đến phân hệ tương lai thuộc phạm vi đã lên kế hoạch.

Các trang nghiệp vụ và bảng tận dụng hết chiều rộng cột nội dung trên màn hình rộng. Ô tìm kiếm, ô chọn và ô ngày trong hàng bộ lọc có cùng kích thước và đường viền. Bộ lọc tự xuống hàng khi thiếu chỗ, rồi xếp dọc trên điện thoại. Bảng yêu cầu vật phẩm và kỳ đặt hàng cuộn ngang trong vùng riêng khi màn hình hẹp. Hai danh sách hiển thị một thông báo khi trống và chỉ hiện điều hướng phân trang khi có trang khác để chuyển.

## Danh sách màn hình
| Module | Màn hình |
|---|---|
| Authentication | Login, quên/reset/đổi mật khẩu, profile |
| Administration | User, role/permission, phòng ban/nhân viên, kho, audit |
| Catalog | Vật phẩm, nhóm, đơn vị, vendor, lịch sử giá |
| Requests | Kỳ, yêu cầu của tôi, tạo/sửa/chi tiết, hàng chờ duyệt, timeline |
| Purchasing | Tổng hợp thiếu, báo giá, list/editor/detail PO, xuất vendor |
| Inventory | Tồn, lịch sử movement, list/nháp/chi tiết nhập/chuyển/xuất/kiểm kê, dialog đảo |
| Finance | List/editor/detail hóa đơn, ghi thanh toán, đến/quá hạn |
| Reports | Tồn/tiêu hao/mua/thanh toán với filter kỳ/scope |
| Notifications | Inbox, chưa đọc, link resource |

## Mẫu tái sử dụng
Với thao tác danh sách triển khai mới hoặc thiết kế lại, mở biểu mẫu Thêm/Sửa, Chi tiết chỉ đọc và xác nhận Xóa bằng hộp thoại Angular Material ngay trên danh sách. Giữ bộ lọc và trang hiện tại khi đóng. Sau khi thay đổi thành công, tải lại danh sách theo bộ lọc đang dùng và giữ trang hiện tại nếu trang đó còn dữ liệu. Trả focus về nút mở hộp thoại hoặc một nút gần đó nếu dòng gốc đã biến mất. Chỉ hiện thao tác Xóa khi nghiệp vụ đã duyệt cho phép.

Danh sách danh mục, nhà cung cấp, kho, yêu cầu, mua hàng và quản trị dùng hộp thoại gắn với route. Link trực tiếp và lịch sử trình duyệt mở cùng hộp thoại trên nền danh sách. Nút đóng và phím Escape đi qua kiểm tra thay đổi chưa lưu nếu biểu mẫu có kiểm tra này. Khi lập đơn mua từ Tổng hợp nhu cầu, danh sách nhu cầu vẫn nằm bên dưới hộp thoại.

List: title + nút tạo chính, filter/search, table cột ổn định, phân trang server, status chip, action dòng, export đúng quyền. Search debounce ~300ms, hủy request cũ. Form: nhóm trường, lỗi inline sau touched/submit, dấu bắt buộc, guard sửa chưa lưu, dòng vật phẩm lookup và decimal lượng. Detail: summary chỉ đọc, dòng, timeline, action theo trạng thái/quyền. Dialog approve/reject/return/post/reverse hiển thị số chứng từ/hệ quả; lý do theo PRD. Chặn bấm lặp; tái dùng idempotency key cho retry cùng payload, key mới khi ý định đổi. 412 cho reload/so sánh, không ghi đè âm thầm; 409 hiện lỗi nghiệp vụ; 401 về login; 403/404 thông báo an toàn. Skeleton/loading, empty rõ, lỗi có retry, toast thành công và lỗi inline; thông báo screen reader. Ngày dd/MM/yyyy, VND vi-VN, nhập decimal bản địa nhưng serialize theo API; không tính tổng có thẩm quyền ở client. Ẩn giá nếu thiếu quyền. Hiển thị UI không phải thực thi bảo mật.

## Kỳ đặt hàng

Hiển thị hạn theo giờ Việt Nam và chỉ báo tham khảo còn hạn ở các kỳ Open. Người có quyền quản lý có thể sửa mã và hạn hoặc mở kỳ Draft. Kỳ Open có thao tác đóng và gia hạn. Kỳ Closed có thao tác mở lại. Form nhận ngày giờ Việt Nam và giữ tối đa bảy chữ số phần giây khi sửa. Đóng kỳ cần xác nhận, lý do tùy chọn. Mở lại và gia hạn cần hạn mới cùng lý do. Khi nhận lỗi phiên bản cũ, giữ nội dung đã nhập để người dùng đối chiếu với phiên bản hiện tại. Sau khi thao tác thành công, tải lại chi tiết để retry hiển thị trạng thái mới nhất.

## Bản nháp yêu cầu vật phẩm

Người tạo yêu cầu mặc định xem Yêu cầu của tôi. Người có quyền xem cấp phòng ban hoặc toàn tổ chức có thể xem danh sách theo phạm vi đó. Có thể lọc theo số yêu cầu, kỳ và trạng thái. Biểu mẫu chọn kỳ và vật phẩm theo trang, hiển thị phòng ban cố định và nhập số thập phân theo định dạng Việt Nam. Dòng có vật phẩm hoặc đơn vị ngừng hoạt động, hoặc có đơn vị cơ sở đã đổi, chỉ có thể giữ nguyên hoặc xóa. Khi lưu trả 412, biểu mẫu giữ dữ liệu đang nhập và hiển thị phiên bản mới nhất để đối chiếu.

## Gửi duyệt

Mở hộp thoại xác nhận từ chi tiết bản nháp đã lưu. Hiển thị số yêu cầu, phòng ban, kỳ, số dòng đã lưu và hạn theo giờ Việt Nam khi có dữ liệu kỳ. Ghi chú gửi duyệt là tùy chọn, tối đa 1.000 ký tự. Nếu ETag cũ, tải lại chi tiết và yêu cầu xác nhận lại. Khi chưa rõ kết quả của lần gửi, thử lại cùng ý định sẽ giữ key. Chi tiết Chờ phê duyệt chỉ đọc, hiển thị giờ gửi tại Việt Nam và mã tài khoản được gán.

## Hàng đợi và quyết định phê duyệt

Mở Chờ tôi phê duyệt từ Yêu cầu vật phẩm để tìm kiếm, lọc kỳ và phân trang công việc được gán. Chi tiết giữ số lượng đã nộp và hiển thị lịch sử phê duyệt thực tế. Hộp thoại nêu hệ quả và yêu cầu lý do khi từ chối hoặc trả về. Phiên bản cũ làm tải lại chi tiết để người dùng xác nhận lại. Yêu cầu đã có quyết định rời hàng đợi sau khi tải lại.

## Chỉnh sửa yêu cầu bị trả về

Hiển thị lý do trả về gần nhất và hạn theo giờ Việt Nam khi có dữ liệu kỳ. Người tạo đủ điều kiện xác nhận mở lại rồi dùng biểu mẫu bản nháp hiện có. Bản nháp đã chỉnh sửa hiển thị Gửi duyệt lại. Sau replay, tải chi tiết hiện tại trước khi điều hướng đến biểu mẫu. Lịch sử giữ các lần gửi, trả về và mở lại.

## Hủy yêu cầu

Người tạo đủ quyền có thể chọn Hủy yêu cầu ở chi tiết. Hộp thoại hiển thị số yêu cầu, yêu cầu lý do và giải thích yêu cầu đã hủy không thể khôi phục. Khi nhấn Escape để đóng hộp thoại, focus trở về nút thao tác. Phiên bản cũ làm tải lại chi tiết và yêu cầu xác nhận lại. Thử lại khi chưa rõ kết quả giữ key của ý định. Chi tiết Đã hủy chỉ đọc và lấy lý do từ lịch sử đã lưu.

## Tồn kho và lịch sử biến động (S4.4)

Hiển thị mục Tồn kho và cho phép mở hai màn khi phiên có phạm vi `inventory.view` phù hợp. Bộ chọn kho và vật phẩm tìm kiếm và phân trang trong phạm vi tồn kho. Bảng tồn hiển thị tồn thực tế, đã giữ và khả dụng. Lịch sử hiển thị loại biến động, số lượng có dấu, thời gian Việt Nam, loại chứng từ nguồn và ID bút toán gốc khi có quyền đọc. Ghi rõ ngày kết thúc bị loại trừ. Hiển thị đơn vị hiện tại của vật phẩm và đánh dấu kho hoặc vật phẩm đã ngừng. Cả hai màn chỉ đọc, có trạng thái đang tải, rỗng, từ chối truy cập, lỗi và thử lại.

## Tổng hợp nhu cầu (S4.8)

Màn Mua hàng hiển thị nhu cầu đã duyệt, bộ chọn tìm kiếm theo quyền và lịch sử giữ có phân trang. Bảng tách lượng còn thiếu, đang giữ và đã đáp ứng. Hộp thoại giữ hiển thị khả dụng kho trung tâm và kiểm số thập phân. Hộp thoại nhả xác nhận toàn bộ lượng chưa tiêu thụ cùng lý do. Dùng lại chính yêu cầu khi kết quả chưa rõ. Nếu phiên bản đã cũ, tải lịch sử hiện hành để người dùng xác nhận lệnh mới. Sau thao tác thành công, làm mới bảng, dòng đã chọn, lịch sử và tồn khả dụng. Hiển thị lỗi làm mới riêng với kết quả thao tác đã xác nhận.

## Báo giá và lịch sử giá nhà cung cấp (S5.4)

- Menu Mua hàng mở `/purchasing/quotations`. Danh sách dùng thứ tự mặc định của API và lọc theo nhà cung cấp, vật phẩm, trạng thái, từ khóa và hạn. Bản nháp có màn tạo và sửa riêng. Chi tiết hiển thị dòng đã lưu, trạng thái và thời điểm tạo/cập nhật. API chưa cung cấp lịch sử từng lần chuyển trạng thái.
- Hộp thoại chuyển trạng thái hiển thị số báo giá và hệ quả. Chấp nhận cho phép dùng báo giá làm nguồn trong thao tác tạo giá riêng. Khi phiên bản cũ, người dùng tải và so sánh trước khi thao tác lại.
- `/catalog/supplier-prices` xem toàn bộ lịch sử hoặc giá theo ngày qua API. Cột hiện trạng so sánh với ngày hôm nay tại Việt Nam. Mã dòng nguồn và bộ chọn báo giá yêu cầu quyền đọc giá và báo giá. Bộ chọn nhà cung cấp và vật phẩm dùng quyền danh mục hiện có.
- Hộp thoại tạo giá tra giá tại ngày đề xuất khi có quyền. Thử lại thao tác POST giữ nguyên yêu cầu ban đầu. Nếu ghi thành công nhưng lỗi tải lại, nút thử lại chỉ đọc dữ liệu.

## Không gian mua hàng và đơn mua (S5.9)

- Màn Tổng hợp nhu cầu chọn từng dòng còn thiếu theo mã dòng qua nhiều trang. Tải lại kiểm tra các dòng đã chọn, báo dòng hết điều kiện và giữ các thao tác giữ, nhả hàng. Đã đủ nguồn và đã đáp ứng được hiển thị riêng.
- Trình lập nháp nhóm nhu cầu theo nhà cung cấp được chọn, VND và kho trung tâm đang hoạt động trong phạm vi đọc. Giữ số lượng dưới dạng chuỗi thập phân chính xác. Mỗi nhóm dùng một yêu cầu và khóa idempotency. Nhóm đã lưu hiện liên kết riêng và được bỏ qua khi thử lại.
- Danh sách `/purchasing/purchase-orders` dùng bộ lọc và thứ tự của máy chủ. Chi tiết hiện giá đã lưu và bộ đếm phân bổ theo quyền. Khi phiên bản cũ, trình sửa giữ dữ liệu đã nhập để so sánh. Xác nhận và hủy có hộp thoại riêng, sau đó tải chi tiết hiện tại. Lỗi tải lại chỉ thử lại thao tác đọc.

Chi tiết PO có nút tải CSV cho trạng thái phù hợp và đủ ba quyền All về đọc PO, quản lý PO và xem giá. Giao diện báo tiến trình, cho dừng yêu cầu đang tải và chỉ lưu tệp do API trả. Xung đột hiển thị rõ trên trang chi tiết.

## Wireframe (khái niệm)
```text
┌──────────┬──────────────────────────────────────┐
│ Sidebar  │ Header: breadcrumb / alerts / user   │
│ Yêu cầu  ├──────────────────────────────────────┤
│ Mua hàng │ Danh sách yêu cầu          [+ Tạo]  │
│ Kho      │ [Kỳ] [Trạng thái] [Tìm] [Xuất]       │
│ Báo cáo  │ Số | Bộ phận | Ngày | Trạng thái | ⋮ │
│ Quản trị │ ...                                  │
│          │                 Trang 1 / 10         │
└──────────┴──────────────────────────────────────┘
```
