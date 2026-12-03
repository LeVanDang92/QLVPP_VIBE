# S5.9 — Giao diện mua hàng và đơn mua

Ngày kiểm tra 02/12/2026. Giao diện Angular tích hợp trực tiếp API S5.6–S5.8. Phạm vi dừng tại S5.9.

## Màn hình và thao tác

| Đường dẫn | Chức năng |
| --- | --- |
| `/purchasing/consolidation` | Chọn dòng còn thiếu theo ID qua nhiều trang và phòng ban. Tải lại kiểm trạng thái lựa chọn, giữ bộ lọc và các thao tác giữ, nhả cùng lịch sử. Các cột yêu cầu, đã đáp ứng, đang giữ, đang mua và còn thiếu lấy từ API. |
| `/purchasing/purchase-orders` | Danh sách đơn có bộ lọc nhà cung cấp, kho, vật phẩm, trạng thái, tìm kiếm, khoảng ngày dự kiến và phân trang từ máy chủ. |
| `/purchasing/purchase-orders/new` | Chọn nhu cầu và nhà cung cấp, nhóm dòng tương thích theo nhà cung cấp VND tại kho trung tâm, chọn giá hoặc dòng báo giá, nhập ngày và ghi chú. Lưu từng nhóm thành nháp riêng. |
| `/purchasing/purchase-orders/{id}/edit` | Sửa nháp theo phiên bản, xem lượng đặt và các phân bổ, thêm hoặc bỏ dòng, xem lại nguồn giá. Khi có xung đột 412, giữ các thay đổi đã nhập để so sánh với bản mới. |
| `/purchasing/purchase-orders/{id}` | Xem trạng thái, phiên bản, giá đơn đã lưu, phân bổ và bộ đếm theo quyền. Hộp thoại xác nhận hoặc hủy gửi phiên bản hiện hành. Xác nhận kiểm lại nhu cầu và nguồn giá. Hủy yêu cầu lý do và giữ lịch sử. |

## Quyền và xử lý dữ liệu

- Menu và đọc đơn dùng `purchase-orders.view All|Assigned`. Ghi nháp và xác nhận dùng `purchase-orders.manage All` và `prices.view All`; dòng báo giá trực tiếp cần thêm `quotations.manage All`. Hủy dùng quyền quản lý PO. Khi chọn nhu cầu, giao diện cần quyền điều phối và khi lập mới cần quyền đọc kho trung tâm. Các bộ chọn nhà cung cấp, vật phẩm và kho dùng quyền danh mục hiện hành. API kiểm quyền và phạm vi kho có thẩm quyền.
- Tính tổng lượng của các phân bổ bằng đơn vị phần nghìn nguyên, giữ các giá trị tiền và danh mục lấy từ API. Trình biên tập chỉ gửi số lượng, thông tin phi tiền và ID nguồn. Máy chủ kiểm bằng chứng mua lần đầu, đơn vị, tồn tại của nguồn, giá hiệu lực và lượng còn thiếu.
- Tạo, xác nhận, hủy dùng khóa idempotency theo ý định. Khi mất phản hồi, giữ nguyên payload, phiên bản và khóa của lần gửi. Mỗi nhóm nhà cung cấp có trạng thái riêng. Một nhóm đã thành công không được tạo lại khi nhóm khác thất bại. PUT dùng If-Match theo hợp đồng hiện hành.
- Thành công chuyển sang đọc trạng thái hiện tại. Lỗi tải lại chi tiết chỉ hiện nút thử đọc. Khi trở về Tổng hợp nhu cầu, danh sách và các lựa chọn được kiểm lại trên API. Lượng đang mua thay đổi sau khi xác nhận hoặc hủy đã commit.

## Hợp đồng hiện có và giới hạn

- Đã đối chiếu tài liệu OpenAPI thật của ASP.NET Core và dùng lớp HTTP Angular có kiểu dữ liệu. Repository chưa có pipeline phát sinh client để cập nhật. Giao diện tái sử dụng tra cứu báo giá, kỳ giá, danh mục và nhu cầu.
- API danh sách chưa trả tổng tiền. Chi tiết lấy giá snapshot và tổng tiền theo quyền. Phân bổ đã lưu trả ID dòng nhu cầu và các bộ đếm, chưa có mã yêu cầu, phòng ban hoặc endpoint tra theo ID dòng. Khi lập từ Tổng hợp nhu cầu, tên và mã lấy từ dòng nhu cầu người dùng đã chọn. Trình sửa giữ mã định danh các phân bổ đã lưu; phép kiểm cuối với những phân bổ chưa ánh xạ được dùng API ghi.
- API chưa cung cấp cờ dự báo cần báo giá lần đầu hoặc lịch sử thao tác PO trong DTO. Giao diện trình bày giá hiệu lực và dòng Accepted có thể chọn, phản hồi rõ khi máy chủ yêu cầu báo giá. Ngày xác nhận lấy từ OrderedAt. Không hiển thị ngày hoặc người hủy suy ra từ trạng thái.

## Tệp chính và bàn giao S5.10

- Feature `features/purchasing/orders`, route Angular, menu Mua hàng và phần mở rộng của `consolidation-workspace`. Bộ chọn, quyền và định dạng dùng lại từ `features/purchasing/quotations`.
- Kiểm thử HTTP/độ chính xác và bộ Chromium thật trong `live-e2e/purchase-orders.spec.ts`, với catalog SQL Server 2016 LocalDB và cấu hình HTTPS riêng.
- S5.10 nhận phần xuất danh sách NCC. Chốt quyền và trường xuất, dữ liệu snapshot được phép đưa ra ngoài, xử lý CSV và tiêu chí xuất theo trạng thái trước khi bổ sung API hoặc nút xuất.

## Kết quả kiểm thử

| Kiểm tra | Kết quả |
| --- | --- |
| Restore locked, build backend, chuẩn hóa và EF | Đạt. Build báo 0 lỗi và 0 cảnh báo. Model khớp migration 25. |
| Hồi quy backend | 424/424 đạt, 0 lỗi, 0 bỏ qua. |
| Angular | npm ci, build, lint, Prettier, Vitest 39/39 đều đạt. |
| Playwright với API giả lập | 38/38 đạt. |
| Chromium qua HTTPS và API thật | Luồng tích hợp trên ASP.NET Core và SQL Server 2016 LocalDB đạt. Đối soát SQL xác nhận tồn 25, giữ 0, ledger không phát sinh dòng ngoài fixture và phân bổ đã hủy của PO từng xác nhận được đóng đủ. |
| Quét phụ thuộc | NuGet và npm audit không báo lỗ hổng từ nguồn đã kiểm. |

Luồng Chromium kiểm đăng nhập và CSRF, giữ và nhả kho, chọn hai phòng ban, tạo một dòng mua có hai phân bổ, ngày dự kiến giữ nguyên ở múi giờ trình duyệt khác, replay khi mất phản hồi, sửa nháp giữ ID và xung đột giữa hai phiên. Luồng kiểm xác nhận và hủy, thử tải lại chỉ bằng GET khi đọc sau ghi lỗi, hủy đúng lượng, phản hồi khi giá hoặc nhu cầu thay đổi, kế toán chỉ đọc danh sách và chi tiết, quyền Assigned và thu hồi quyền kho, gửi nhiều nhóm với kết quả từng nhóm, thiếu báo giá lần đầu, cùng từ chối dữ liệu vượt giới hạn và nguồn sai.

## Triển khai IIS ngày 02/12/2026

- Đã triển khai Angular S5.9 cùng backend có xác nhận và hủy PO vào `E:\Codex AI\IIS_VPP`. Toàn bộ 142 tệp đã đối chiếu SHA-256 với gói đã qua kiểm thử. `web.config`, `appsettings.json` và `appsettings.Production.json` giữ nguyên. Bản sao lưu ngay trước chuyển bản nằm ở `.local/s59-iis-rollback-20261202-151922-27db8e`.
- HTTPS trả 200 cho health, login, danh sách và trang lập đơn. Đã đối chiếu cả bundle Angular chính và bundle gọi API PO qua HTTPS. Chromium mới tải ứng dụng và chuyển trang PO về đăng nhập khi chưa có phiên. API đọc PO, xác nhận và hủy trả 401 khi chưa đăng nhập.
- Truy vấn chỉ đọc đối chiếu đủ 25 ID migration trên `VPP_VIBE_DB`, kết thúc tại `20261202014004_AddPurchaseAllocations`. Tài khoản SQL hiện hành có quyền đọc và cập nhật PO theo phạm vi, giữ giới hạn SELECT/INSERT trên ledger. Đợt này không có migration hay dữ liệu nghiệp vụ cần ghi. Luồng có đăng nhập và ghi PO đã được kiểm thử trên SQL Server cô lập.
