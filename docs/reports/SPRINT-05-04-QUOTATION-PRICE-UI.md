# S5.4 — Giao diện báo giá và lịch sử giá

## Phạm vi

| Hạng mục | Kết quả |
|---|---|
| T01–T02 · Tích hợp và điều hướng | Angular dùng DTO và API hiện có qua URL tương đối, interceptor XSRF và quyền `All` lấy từ phiên. Báo giá nằm trong menu Mua hàng và lịch sử giá nằm trong Danh mục. Cả hai tải theo tuyến khi cần. |
| T03–T04 · Danh sách và bản nháp | Lọc theo nhà cung cấp, vật phẩm, trạng thái, hạn và từ khóa. Phân trang phía server, hủy truy vấn cũ khi bộ lọc đổi. Bản nháp hỗ trợ giữ dòng theo vật phẩm, chọn danh mục, nhập số chính xác và bảo vệ thay đổi chưa lưu. |
| T05–T06 · Chi tiết và quyết định | Hiển thị nội dung đã lưu, trạng thái, mã phiên bản và mốc tạo/cập nhật. Gửi duyệt, chấp nhận, từ chối và hủy xuất hiện theo trạng thái và quyền. Chấp nhận hoạt động độc lập với tạo giá. |
| T07–T09 · Lịch sử giá | Xem lịch sử hoặc tra theo ngày. Cột hiện trạng so với ngày Việt Nam hôm nay và dùng kỳ nửa mở. Hộp thoại xem giá tại ngày đề xuất nếu được phép, có bộ chọn dòng báo giá Accepted và lý do. |
| T10 · Gửi lại và làm mới | PUT và lifecycle dùng phiên bản gốc qua If-Match. Phản hồi 412 hoặc 428 cần tải để so sánh. Hộp thoại giữ cùng nội dung và Idempotency-Key khi kết quả POST chưa rõ. Sau khi ghi thành công, tải lại bằng GET. |
| T11–T12 · Kiểm thử và bàn giao | Xem kết quả chạy ở cuối báo cáo. S5.5 có thể dùng luồng tra cứu theo khóa và ngày làm cơ sở UI xem trước giá. |

## Tuyến và quyền

- `/purchasing/quotations` và `/purchasing/quotations/:id` yêu cầu `quotations.manage All`. Thêm `prices.view All` để hiện đơn giá, tạo tại `/purchasing/quotations/new`, sửa tại `/purchasing/quotations/:id/edit` hoặc quyết định trạng thái.
- `/catalog/supplier-prices` vào được với quyền đọc hoặc quyền ghi giá `All`. `prices.view All` điều khiển bảng giá và giá xem trước. `prices.manage All` điều khiển thao tác tạo. Cả hai quyền và `quotations.manage All` cho phép chọn nguồn báo giá trong lệnh ghi. Kiểm tra quyền trên API quyết định truy cập thực tế.
- Bộ chọn dùng `SupplierApi` và `ProductApi` sẵn có, phân trang và tìm kiếm phía server. Việc chọn danh mục cần quyền tra cứu tương ứng. Khi không đọc được thông tin danh mục, bảng dùng định danh mà API giá đã cấp.
- Ngày gửi API ở dạng `yyyy-MM-dd`. Mốc hôm nay tính theo `Asia/Ho_Chi_Minh`, kể cả khi trình duyệt ở múi giờ khác. Đơn giá và lượng giữ dưới dạng chuỗi thập phân với scale lần lượt 4 và 3. UI Việt hóa dấu phân cách mà không chuyển qua JavaScript Number.

## Hợp đồng và bàn giao

- API danh sách báo giá cung cấp thứ tự cố định và không có số tiền. Chi tiết có đơn giá theo quyền và mốc tạo/cập nhật, nhưng chưa có timeline chuyển trạng thái công khai. Các màn hình dùng đúng các trường hiện có. Không cần thay đổi API, schema hoặc công cụ sinh client.
- Tham chiếu nguồn ở lịch sử giá là mã dòng báo giá vì API không trả mã báo giá cha. Quyền và việc chốt nguồn, số lượng, quy tắc mua lần đầu theo BR-05 và snapshot giá thuộc luồng PO. S5.5 có thể tái sử dụng kiểm tra quyền, bộ chọn có phân trang và chuỗi thập phân, đồng thời dùng ngày nghiệp vụ PO đã được duyệt để tra giá xem trước.
- Tệp nguồn tập trung tại [feature Angular](../../src/frontend/office-supply-web/src/app/features/purchasing/quotations), [routes gốc](../../src/frontend/office-supply-web/src/app/app.routes.ts), [menu](../../src/frontend/office-supply-web/src/app/workspace-navigation.ts), [Playwright thật](../../src/frontend/office-supply-web/live-e2e/quotation-prices.spec.ts) và [runner LocalDB](../../src/frontend/office-supply-web/live-e2e/Invoke-QuotationPricesLive.ps1).

## Kiểm tra

- Locked restore, build `-warnaserror`, kiểm tra format và EF pending-model đều đạt. Backend có 343 ca đạt, 0 lỗi và 0 bỏ qua.
- `npm ci` và Angular production build đạt. npm ci báo allowScripts cho bốn gói đã có.
- Angular lint và Prettier đạt. Vitest 35 ca đạt. Bộ Playwright dùng API giả lập đạt 38 ca khi chạy lại. Lượt đầu có một ca hồi quy yêu cầu vật phẩm bỏ lỡ trạng thái lỗi mô phỏng. Không sửa luồng yêu cầu vật phẩm.
- Playwright với API thật đạt 1 kịch bản đầu cuối trên trình duyệt múi giờ `America/Los_Angeles`, ASP.NET Core HTTPS localhost và SQL Server 2016 LocalDB compatibility 130. Fixture xác minh OpenAPI các tuyến và header mutation, rồi đối chiếu SQL sau luồng. Kiểm tra điều hướng từ menu, tạo/sửa bản nháp, phiên bản cũ, giữ ID dòng, các chuyển trạng thái, lọc và phân trang, tra giá theo ngày, chọn báo giá nguồn, xung đột kỳ, thu hồi quyền và phản hồi không lộ giá.
- Tình huống mất phản hồi sau ghi gửi cùng key đến API thật. Lỗi tải lại được thử lại bằng GET. SQL xác nhận hai kỳ giá, giữ nguyên giá kỳ cũ, hai audit và hai intent giá, một outbox đổi giá, cộng dữ liệu báo giá đã lưu. Các bảng biến động và số dư không có bản ghi phát sinh, schema chưa có PO và phân bổ.
- Kiểm tra NuGet và npm audit không báo lỗ hổng từ các nguồn đã cấu hình.

Database và IIS dùng chung nằm ngoài lần triển khai mã nguồn S5.4 này.
