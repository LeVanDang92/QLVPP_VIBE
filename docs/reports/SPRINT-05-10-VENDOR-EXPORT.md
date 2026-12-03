# S5.10 — Xuất danh sách đơn mua cho nhà cung cấp

Ngày kiểm tra 02/12/2026. Phạm vi gồm API xuất CSV và nút tải tại chi tiết PO.

## Hợp đồng đã duyệt

- GET `/api/v1/purchase-orders/{id}/vendor-list` cần đồng thời `purchase-orders.view All`, `purchase-orders.manage All` và `prices.view All`. Thiếu bất kỳ quyền nào trả 403. Phạm vi Assigned và vai trò SystemAdmin riêng lẻ không cấp quyền xuất.
- Chỉ xuất Confirmed, PartiallyReceived, Received và Closed có OrderedAt. Draft và Cancelled trả 409. Đọc và hủy cạnh tranh trên cùng khóa gốc PO. Nếu hủy commit trước thì từ chối. Nếu xuất đọc trước thì tệp phản ánh phiên bản đã commit tại thời điểm đọc.
- Một PO, một nhà cung cấp, một dòng cho mỗi vật phẩm. Tệp gồm số PO, mã/tên NCC, ngày đặt theo Việt Nam, ngày dự kiến, mã/tên vật phẩm, mã đơn vị, lượng, đơn giá, VND, thành tiền và tổng đơn. Số lượng/đơn giá lấy từ PO đã chốt, làm tròn từng dòng đến đồng trước khi cộng tổng. Tổng PO lặp lại ở từng dòng. Mã/tên NCC và vật phẩm dùng giá trị danh mục hiện hành. Mã đơn vị lấy từ danh mục theo ID đơn vị lịch sử của dòng nhu cầu. Thiếu hoặc mâu thuẫn đơn vị lịch sử trả 409.
- CSV UTF-8 có BOM, dấu phẩy, xuống dòng CRLF. Trường văn bản chứa dấu ngoặc kép, dấu phẩy hoặc xuống dòng được escape theo CSV. Công thức, ký tự điều khiển và ký tự định dạng dẫn đầu được vô hiệu hóa. Giá trị số trong CSV lưu chính xác dưới dạng văn bản thập phân; nếu cần giữ đủ chữ số khi mở trong Excel, nhập cột đó theo kiểu Text.
- Giới hạn 10.000 dòng dữ liệu và 5 MiB tính cả BOM và tiêu đề. Tệp quá giới hạn trả 409 và không gửi tệp dở. Header attachment dùng tên ASCII từ số PO đã kiểm tra. Response no-store. Không có ID nhu cầu, phân bổ, phòng ban, nguồn giá hoặc nội dung audit trong dữ liệu xuất.

## Triển khai và bàn giao

- T01–T06 thực hiện trong cổng PO hiện có, với phép chiếu SQL chỉ lấy trường xuất và bộ ghi CSV tách khỏi controller. Giao dịch chỉ đọc dữ liệu nghiệp vụ. Không ghi PO, phân bổ, giá, kho, số chứng từ hoặc audit.
- T07 gia cố xác thực phản hồi Blob trên Angular, hiển thị lỗi Problem Details, ngăn tải trùng đang chạy, cho dừng và thu hồi object URL sau khi tải.
- Các tệp chính gồm `PurchaseOrderDraftStore.VendorExport.cs`, `VendorOrderExport.cs`, `VendorOrderCsv.cs`, `PurchaseOrdersController.cs`, `vendor-order-download.ts` và phần chi tiết PO. Test API và trình duyệt nằm trong `QuotationSqlTests.VendorExport.cs` và `live-e2e/purchase-orders.spec.ts`.
- S5.11 có thể dùng lại fixtures đã cách ly để kiểm luồng mua hàng và phân quyền. Xác minh hạ tầng tải tệp qua IIS nếu triển khai bản mới. S5.10 không thay đổi schema, chưa ghi vào `VPP_VIBE_DB` và chưa deploy IIS.

## T08 · Kiểm thử và đối soát

- Restore locked, build với cảnh báo thành lỗi, kiểm định dạng và kiểm model EF đều đạt. Hồi quy backend 442/442, 0 lỗi, 0 bỏ qua. Model khớp migration 25.
- 6/6 ca API/SQL riêng trên SQL Server 2016 LocalDB ở compatibility 130. Xác minh snapshot giá sau khi mở kỳ giá mới, đơn vị lịch sử sau đổi danh mục, từ chối phạm vi Assigned và quyền giá bị thu hồi, tên tệp, no-store, CSV an toàn, giới hạn dòng, trạng thái và cả hai thứ tự xuất/hủy. Các ca serializer độc lập kiểm thêm giới hạn byte, Unicode và số thập phân đủ chữ số.
- Chromium qua HTTPS và API thật đạt 1/1 luồng mua, tải và hủy. Trình duyệt đối chiếu tên, BOM, mã NCC, lượng, giá và tiền với PO. Một phiên cũ bị từ chối xuất sau khi phiên khác hủy. Phiên Assigned và phiên chỉ đọc không có nút xuất. Đối soát SQL sau luồng xác nhận giữ đủ phân bổ lịch sử và số dư kho.
- Angular build, lint, Prettier, Vitest 42/42 và Playwright API giả lập 38/38 đều đạt. npm và NuGet audit không báo lỗ hổng từ nguồn đã kiểm.
- Lần đầu truy vấn LINQ cho đơn vị lịch sử không được EF dịch. Đã thay bằng phép tổng hợp SQL tương thích SQL Server 2016 và kiểm lại. OpenAPI hiện mô tả nội dung `text/csv` dạng binary.
