# Đặc tả sản phẩm — QLVPP

Trạng thái: baseline triển khai v1.0 đã duyệt; các mặc định dưới đây là quyết định thiết kế, không phải khẳng định về quy định hiện hành của công ty.

## 1. Mục tiêu và phạm vi
Thay quản lý văn phòng phẩm thủ công, tránh đặt thiếu/chậm, giảm sai sót tồn kho, theo dõi nhập xuất và lịch sử giá. Một công ty, nhiều phòng ban, kho trung tâm và kho bộ phận. Website nội bộ; v1 không có sổ cái kế toán, thực hiện chuyển tiền ngân hàng, tích hợp ERP, đăng ký công khai hoặc multi-tenancy. Giao diện tiếng Việt trước, sẵn sàng dịch tiếng Anh.

## 2. Yêu cầu chức năng
| ID | Chức năng | Tiêu chí nghiệm thu |
|---|---|---|
| FR-01 | Người dùng, phòng ban, vai trò | Admin tạo và vô hiệu hóa tài khoản; cô lập dữ liệu theo SECURITY.md. |
| FR-02 | Danh mục, nhà cung cấp, kho | Nhân viên có quyền quản lý mã duy nhất, đơn vị, trạng thái hoạt động, liên hệ vendor; không xóa cứng dữ liệu đã tham chiếu. |
| FR-03 | Kỳ đặt hàng tháng | Purchasing mở kỳ có hạn; nhân viên tạo/sửa nháp, gửi trước hạn, xem trạng thái. |
| FR-04 | Phê duyệt | Quản lý được chỉ định duyệt, từ chối, trả sửa kèm lý do; lưu lịch sử quyết định. |
| FR-05 | Tổng hợp mua | Purchasing xem dòng đã duyệt chưa đáp ứng, giữ tồn khả dụng, gom phần thiếu theo vendor, lập PO và xuất danh sách gửi vendor. |
| FR-06 | Báo giá và đơn giá | Mua lần đầu cần báo giá được chấp nhận; thay đổi giá lưu lịch sử và thông báo phòng ban liên quan. |
| FR-07 | Nhập xuất | Kho ghi sổ nhập từng phần và xuất; tồn cập nhật nguyên tử, không âm, request lặp không ghi trùng. |
| FR-08 | Tồn bộ phận | Chuyển kho trung tâm sang bộ phận ghi hai vế; tiêu hao ghi xuất từ kho bộ phận; xem đầu kỳ, nhập, xuất, cuối kỳ theo ngày/tháng/năm. |
| FR-09 | Thanh toán vendor | Kế toán ghi hóa đơn, hạn và tham chiếu thanh toán ngoài hệ thống; nhắc đến/quá hạn; không thực hiện chuyển tiền. |
| FR-10 | Thông báo | In-app và email về hạn đặt, quyết định duyệt, đổi giá, hạn thanh toán; retry email lỗi. |
| FR-11 | Báo cáo | Lọc thời gian, kho, phòng ban, vật phẩm; xuất dữ liệu đúng quyền; đối soát tồn cuối với sổ kho. |
| FR-12 | Kiểm kê | Ghi số đếm, chênh lệch, lý do; quản lý kho duyệt điều chỉnh trước khi ghi sổ. |

## 3. Quy tắc nghiệp vụ
- BR-01: Một yêu cầu đang hiệu lực mỗi phòng ban/kỳ. Số lượng dương theo đơn vị cơ sở; gộp dòng trùng vật phẩm. Đóng băng số lượng khi gửi duyệt.
- BR-02: Hạn kỳ theo Asia/Ho_Chi_Minh, không bao gồm thời điểm hạn. Purchasing có thể gia hạn/mở lại kèm lý do và audit; yêu cầu đã gửi vẫn được duyệt sau hạn.
- BR-03: V1 duyệt một cấp bởi quản lý được chỉ định; cấm tự duyệt. Yêu cầu trả sửa được sửa và gửi lại trước hạn hoặc khi mở lại hợp lệ; từ chối là kết thúc. Không sửa số lượng đã duyệt; chỉ hủy trước giữ tồn/mua/xuất, sau đó dùng giao dịch hiệu chỉnh.
- BR-04: Tồn khả dụng = tồn thực trừ giữ tồn đang hiệu lực. Purchasing giữ tồn trung tâm trước, chỉ mua phần thiếu. Phân bổ theo từng dòng yêu cầu; tổng lượng giữ, đã cấp và lượng mua còn mở không vượt nhu cầu (không tính trùng phần đã nhận/chuyển đổi). Tuần tự hóa xác nhận PO và thay đổi giữ tồn theo khóa nhu cầu/tồn liên quan.
- BR-05: Giá, tiền tệ, lượng, vendor trên PO đã xác nhận là snapshot. Mua lần đầu cần dòng báo giá đã chấp nhận; khoảng hiệu lực giá không chồng lấn. Mặc định VND; v1 không đổi ngoại tệ. Làm tròn theo đơn vị tiền nhỏ nhất, midpoint away from zero.
- BR-06: Nhập từng phần tối đa lượng PO còn lại; cấm nhập vượt. Nhập về kho trung tâm; hàng nhận đã phân bổ chuyển thành giữ tồn cho nhu cầu liên kết. Chuyển kho bộ phận tiêu thụ giữ tồn; xuất tiêu hao bộ phận là giao dịch riêng. Không âm tồn hoặc giữ tồn.
- BR-07: Chứng từ đã ghi sổ bất biến; đảo bằng giao dịch bù có lý do, tham chiếu, quyền và đủ tồn. Không đảo nhập khi xuất/giữ tồn phụ thuộc ngăn cản. Đảo chuyển kho hai vế nguyên tử. V1 không ghi lùi trước giao dịch cuối của khóa tồn liên quan.
- BR-08: Hóa đơn tham chiếu PO và lượng đã nhận; tổng lượng hóa đơn không vượt lượng nhận. Thanh toán từng phần, dương, không vượt dư nợ; hạn rõ ràng, tham chiếu thanh toán ngoài hệ thống. Mặc định nhắc trước 7 và 1 ngày, sau hạn mỗi ngày; cấu hình được.
- BR-09: Thông báo phát sinh cùng transaction nghiệp vụ; khóa chống trùng theo sự kiện/người nhận. Nhắc kỳ mặc định trước 7 và 1 ngày. Đổi giá thông báo Purchasing và phòng ban từng yêu cầu vật phẩm trong 12 tháng gần nhất.
- BR-10: Kiểm kê so sánh số đếm với tồn ghi sổ; không có giao dịch xen giữa (nếu có phải đếm lại), duyệt độc lập và không giảm dưới mức giữ tồn. Mọi điều chỉnh qua sổ kho.

## 4. Chuyển trạng thái
| Chứng từ | Chuyển trạng thái hợp lệ |
|---|---|
| Cycle | Draft → Open → Closed; Closed → Open (audit) |
| Requisition | Draft → PendingApproval → Approved / Rejected / Returned; Returned → Draft; Draft/Returned/Approved → Cancelled theo BR-03; Approved → PartiallyFulfilled → Fulfilled (hoặc trực tiếp Fulfilled) |
| Quotation | Draft → Submitted → Accepted / Rejected; Draft → Cancelled |
| PurchaseOrder | Draft → Confirmed → PartiallyReceived → Received → Closed; Draft → Cancelled; Confirmed → Cancelled chỉ khi chưa nhập và giải phóng phân bổ |
| Receipt / Transfer / Issue | Draft → Posted → Reversed; Draft → Cancelled |
| Invoice | Draft → Approved → PartiallyPaid → Paid; Draft → Cancelled |
| Stocktake | Draft → PendingApproval → Approved → Posted; PendingApproval → Rejected |

```mermaid
flowchart TD
 A[Mở kỳ] --> B[Phòng ban lập yêu cầu]
 B --> C{Quản lý duyệt}
 C -->|Trả sửa| B
 C -->|Từ chối| X[Kết thúc]
 C -->|Duyệt| D[Giữ tồn và tổng hợp thiếu]
 D --> E[Báo giá / PO]
 E --> F[Nhập hàng]
 D --> G[Chuyển tồn có sẵn]
 F --> G
 G --> H[Tiêu hao bộ phận]
 F --> I[Hóa đơn và theo dõi thanh toán]
```

## 5. Chất lượng và lộ trình
Mục tiêu nghiệm thu dự kiến: 50 người đồng thời, p95 API danh sách dưới 1 giây trên dữ liệu staging đại diện có 100k giao dịch kho; trang mặc định 25, tối đa 100. Không mất/trùng giao dịch kho đã ghi. Backup hằng ngày, mục tiêu RPO 24h, RTO 4h, kiểm thử restore. Luồng chính thao tác bằng bàn phím; mọi endpoint bảo vệ đều kiểm tra quyền server.

Phase 0 nền tảng; 1 identity/security; 2 danh mục; 3 kỳ/yêu cầu/duyệt; 4 báo giá/mua/phân bổ; 5 kho/kiểm kê; 6 hóa đơn/thanh toán/thông báo/báo cáo; 7 sẵn sàng triển khai. Mỗi phase có test và cập nhật tài liệu.

## 6. Thuật ngữ và giả định
Requisition = nhu cầu bộ phận, không phải PO gửi vendor; allocation = phân bổ nhu cầu vào tồn hoặc mua; reservation = giữ tồn thực; receipt = nhập từ vendor; transfer = chuyển giữa kho; issue = xuất tiêu hao; stocktake = kiểm kê; invoice = hóa đơn vendor; payment = ghi nhận thanh toán bên ngoài. Các mặc định trên (cấp duyệt, lịch nhắc, VND, kho bộ phận, kiểm kê, mục tiêu hiệu năng) là lựa chọn triển khai theo thiết kế đã duyệt, cấu hình được ở nơi quy định; xác nhận với người dùng thực tế trước production. Không khẳng định đó là quy định hiện hành của công ty.
