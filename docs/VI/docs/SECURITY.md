# Thiết kế bảo mật
Bắt buộc; server là biên thực thi quyền duy nhất.

## Xác thực
Tài khoản nội bộ do admin cấp, không đăng ký công khai. ASP.NET Core Identity khóa Guid, hash tích hợp, email/tên đăng nhập normalized duy nhất; mật khẩu tối thiểu 12 ký tự, hỗ trợ passphrase dài (ít nhất 64), không ép đổi định kỳ trừ khi lộ. Khóa sau 5 lần sai trong 15 phút; phản hồi login/reset chung, rate limit theo tài khoản và IP (ban đầu 10 lần login/phút/IP, điều chỉnh sau proxy tin cậy). Reset token dùng một lần qua security stamp, hết hạn 1h; email xác minh trước reset. Seed admin từ secret, buộc đổi mật khẩu lần đầu; không mật khẩu mặc định. Bắt buộc MFA admin trước production; bảo vệ mã khôi phục. Không log mật khẩu/reset token.

Cookie HTTPS cùng origin `__Host-qlvpp-session`, Secure, HttpOnly, Path=/, không Domain, SameSite=Lax. Idle 30 phút, tối đa 8h (server thực thi), v1 không remember-me. Kiểm tra active/security stamp và permission version mỗi request; vô hiệu hóa/thu hồi/đổi role làm hết hiệu lực phiên hiện có. Dùng server-side ticket store nếu thu hồi từng phiên. API trả 401/403 thay redirect. Login/logout là POST, logout vô hiệu phiên.

GET /api/v1/auth/csrf cấp antiforgery cookie HttpOnly và cookie request token đọc được `XSRF-TOKEN` (Secure, SameSite=Lax, Path=/); Angular gửi `X-XSRF-TOKEN` với method không an toàn cùng origin. Server validate POST/PUT/PATCH/DELETE kể cả login/logout; làm mới token sau login/logout. GET không đổi trạng thái. Không lưu credential/token ở localStorage. HTTPS/HSTS production, không CORS wildcard, ưu tiên dev proxy. Chỉ tin forwarded headers từ proxy cấu hình.

## Vai trò, quyền và phạm vi resource
Role là nhóm permission tường minh; mặc định từ chối, admin không mặc nhiên có quyền nghiệp vụ. Nhiều role: hợp các cặp (permission, scope) được cấp, không ghép scope và quyền không liên quan. Department cần membership; Assigned là approver/kho được giao; All là toàn công ty với quyền tương ứng; Own là người tạo/nhận. Kiểm tra resource sau policy; lọc list/export trước materialize. Seed role và danh mục permission; admin gán role, không tự tạo khóa permission tùy ý hoặc xóa admin active cuối. Audit cấp/thu hồi.

| Permission | Role mặc định / scope |
|---|---|
| identity.manage, organization.manage, audit.view | SystemAdmin / All |
| catalog.view, suppliers.view | mọi role nghiệp vụ đã đăng nhập / All (giá vendor kiểm riêng) |
| catalog.manage, suppliers.manage, prices.view, prices.manage | PurchasingStaff / All; prices.view thêm Accountant, Management / All |
| cycles.manage, requisitions.consolidate | PurchasingStaff / All |
| cycles.view | mọi role nghiệp vụ / All |
| requisitions.create, requisitions.edit, requisitions.submit, requisitions.cancel | DepartmentStaff, DepartmentManager / Own trong Department |
| requisitions.view | DepartmentStaff / Own; DepartmentManager / Department; PurchasingStaff, Management / All; WarehouseStaff / Assigned cấp phát |
| requisitions.approve | DepartmentManager / Assigned và Department |
| quotations.manage, purchase-orders.manage | PurchasingStaff / All |
| purchase-orders.view | PurchasingStaff, Accountant, Management / All; WarehouseStaff / kho Assigned |
| inventory.view | WarehouseStaff, WarehouseManager / Assigned; DepartmentStaff, DepartmentManager / Department; PurchasingStaff, Management / All |
| inventory.receive, inventory.transfer, inventory.issue, inventory.stocktake | WarehouseStaff / Assigned |
| inventory.reverse, inventory.stocktake.approve | WarehouseManager / Assigned |
| finance.view, finance.manage | Accountant / All; finance.view thêm Management / All |
| reports.view, reports.export | DepartmentManager / Department; WarehouseStaff, WarehouseManager / Assigned; PurchasingStaff, Accountant, Management / All với loại báo cáo được phép |
| notifications.view, notifications.read, profile.manage | mọi user đã đăng nhập / Own |

Quản lý phòng ban được chỉ định lúc submit, không tự duyệt và vẫn quản lý phòng đó. Nếu thiếu quản lý hợp lệ, submit lỗi có hướng xử lý; admin chỉ định người khác. Quản lý kho không duyệt kiểm kê của mình. Chuyển kho cần quyền kho nguồn và được giao kho đích hoặc kho đích theo yêu cầu đã duyệt; không tùy tiện. Purchasing PO không có quyền ghi kho; kế toán không ghi kho. Báo cáo không lộ giá nếu thiếu prices.view, không lộ tài chính nếu thiếu finance.view. Kiểm cả ID trong body, attachment, export, count. ID ngoài scope trả 404; thiếu quyền chung trả 403.

Đọc thông tin kho chấp nhận `organization.manage` hoặc `inventory.view` theo phạm vi của từng quyền. `All` bao gồm kho trung tâm và kho phòng ban. `Department` chỉ bao gồm kho thuộc phòng ban đang hoạt động của người gọi và yêu cầu liên kết nhân viên đang hoạt động. Phạm vi áp dụng cho bản ghi và tổng số. Yêu cầu ghi chỉ dùng `organization.manage`. Server kiểm tra lại kho hoặc phòng ban trước khi trả kết quả idempotency đã lưu. SystemAdmin đọc thông tin kho bằng quyền tổ chức hiện có. Xem tồn kho và giao dịch kho cần các quyền nghiệp vụ tương ứng.

`WarehouseAccess` bật nhánh `Assigned` khi có quyền đọc thông tin kho phù hợp. Điều kiện SQL kiểm tra người dùng đã xác thực có liên kết trực tiếp với kho đang hoạt động trước khi phân trang hoặc tính tổng số. Các quyền độc lập có phạm vi `Department` và `All` vẫn giữ hiệu lực. Phạm vi `Own` không áp dụng cho kho. Quản lý phân công và tra cứu kho đang hoạt động yêu cầu `identity.manage` phạm vi `All` cùng quyền quản lý tài khoản đích. Tự phân công dùng cùng kiểm tra. Có thể phân công trước cho người chưa có quyền `Assigned`.

Thay đổi phân công làm tăng `PermissionVersion` và rowversion của tài khoản đích trong giao dịch quản trị hiện có. Kiểm tra phiên trên mỗi yêu cầu từ chối các phiên có phiên bản cũ, kể cả phiên của quản trị viên vừa tự phân công. Gửi lại cùng tập ID với phiên bản hiện tại giữ nguyên các phiên. Sự kiện audit `user.warehouses` lưu ID kho trước và sau. Các mô-đun tồn kho, mua hàng, yêu cầu và báo cáo phải kiểm tra quyền nghiệp vụ, phạm vi và bản ghi tương ứng. Luồng điều chuyển phải xác minh quyền tại kho nguồn và kho đích được giao hoặc được duyệt theo yêu cầu.

Trước khi bật ghi sổ, xác minh tài khoản SQL chạy ứng dụng chỉ có quyền hiệu lực SELECT và INSERT trên `inventory.StockMovements`. Tách tài khoản migration. Ledger dựa vào kiểm tra quyền SEC-01 để chặn tài khoản ứng dụng sửa trực tiếp bằng SQL.

Tạo và sửa bản nháp yêu cầu quyền Own tương ứng, nhân viên đang hoạt động thuộc phòng ban của yêu cầu và `cycles.view All`. Sửa bản nháp còn yêu cầu đúng người tạo. Khi chuyển phòng, người tạo vẫn đọc theo Own và mất quyền sửa yêu cầu ở phòng cũ. Quyền đọc hợp nhất phạm vi Own, Department và All có hiệu lực trước khi lọc và phân trang. Assigned cho kho chỉ cấp phạm vi khi có liên kết cấp phát.

Gửi duyệt yêu cầu đúng người tạo, vẫn thuộc phòng ban đang hoạt động của yêu cầu và có `requisitions.submit` phạm vi Own. Replay kiểm tra lại các điều kiện quyền này. Người duyệt phải có tài khoản, nhân viên và phòng ban đang hoạt động, đang được phân công quản lý đúng phòng và có cả Assigned lẫn Department cho `requisitions.approve`. Loại người nộp trước khi đếm ứng viên. Thiếu hoặc có nhiều ứng viên sẽ chặn thao tác. Seed DepartmentManager hiện cấp Assigned. Quản trị viên cần cấu hình thêm quyền Department cho người duyệt đủ điều kiện.

Quyết định cần đồng thời hai phạm vi duyệt, đúng người được gán, còn là nhân viên và quản lý của phòng ban đang hoạt động trên yêu cầu, và khác người tạo. Kiểm tra lại trong giao dịch và trước replay. Quản lý mất điều kiện không còn thấy yêu cầu trong hàng đợi quyết định. Quyền đọc hiện có vẫn kiểm soát chi tiết và lịch sử.

Mở bản nháp từ Returned yêu cầu đúng người tạo, quyền sửa Own và còn thuộc phòng ban đang hoạt động trên yêu cầu. Gửi lại kiểm tra độc lập quyền gửi và chọn người duyệt còn đủ điều kiện. Replay kiểm tra quyền hiện tại. Quyền đọc tiếp tục áp dụng khi kỳ đóng hoặc hết hạn.

Hủy yêu cầu và replay đều cần quyền hủy Own của người tạo, nhân viên và phòng ban hiện tại hợp lệ. Cổng tương thích S3.8 cần SELECT trên lịch sử migration và VIEW DEFINITION trên hai schema procurement và inventory. Thiếu quyền xem metadata sẽ chặn hủy.

S4.4 dùng quyền `inventory.view` hiện hành để đọc số dư, lịch sử và bộ chọn. `Assigned` yêu cầu kho đang hoạt động và có phân công trực tiếp. `Department` yêu cầu nhân viên và phòng ban đang hoạt động, đồng thời vẫn đọc được kho đã ngừng của phòng. `All` bao gồm kho đã ngừng. Vật phẩm đã ngừng vẫn xuất hiện trong lịch sử. SQL lọc theo quyền trước khi đếm và phân trang. Thông tin chứng từ nguồn giới hạn ở loại chứng từ cho tới khi có phân quyền từng chứng từ. Bút toán đảo chỉ trả ID gốc khi kho của bút toán gốc cũng thuộc phạm vi đọc.

S4.5 dùng `requisitions.consolidate All` để tạo giữ hàng. Giao dịch kiểm tra quyền hiện hành và xác minh cả hai ID tài nguyên trước khi trả kết quả lặp. Quyền xem tồn, phân công kho và riêng vai trò SystemAdmin không cấp quyền giữ hàng. Thao tác ghi yêu cầu CSRF. Hủy kiểm tra lịch sử giữ hàng của mọi dòng dưới cùng khóa yêu cầu. Bản ghi đã nhả hoặc tiêu thụ hết vẫn chặn hủy. Schema mua hàng hoặc tồn kho chưa nhận diện và thiếu quyền xem metadata làm thao tác bị chặn cho tới khi có kiểm tra phụ thuộc phù hợp.

S4.6 dùng cùng quyền và CSRF khi nhả. Giao dịch xác minh bản ghi trước replay và kiểm rowversion cho mỗi lệnh nhả mới. Danh mục đã ngừng vẫn cho phép nhả lượng đã giữ. Audit lưu lượng nhả và lý do.

S4.7 kiểm quyền hiện hành `requisitions.consolidate All` trước khi đọc nhu cầu, số lượng dòng hoặc bộ lọc. Quyền khác và scope điều phối hẹp không cấp truy cập. Tập có quyền được lọc trước khi kiểm độ bao phủ và phân trang. Phản hồi lỗi không kèm ID hoặc số lượng từng dòng.

S4.8 dùng cùng quyền điều phối hiện hành cho bộ lọc và lịch sử giữ theo dòng. Lịch sử hiển thị lượng giữ và kho của chính dòng được phép đọc. Khả dụng kho trung tâm tiếp tục dùng phạm vi riêng của `inventory.view`.

Đọc báo giá cần `quotations.manage All`. Đơn giá trong chi tiết yêu cầu thêm `prices.view All`. Tạo, sửa, chuyển trạng thái và replay kiểm tra lại cả hai quyền. Số đếm và bộ lọc danh sách không dùng đơn giá. Audit bỏ đơn giá và ghi chú nháp. Audit chuyển trạng thái ghi lý do thao tác cùng trạng thái trước và sau.

Tra cứu lịch sử, giá hiệu lực và số đếm yêu cầu `prices.view All`. Tạo giá và replay yêu cầu `prices.manage All`. Tạo giá có nguồn báo giá kiểm tra thêm `prices.view All` và `quotations.manage All` trước khi đối chiếu nguồn và đơn giá. Phản hồi lọc trường theo quyền hiện hành. Audit ghi định danh, kỳ, nguồn và lý do. Audit và outbox BR-09 đều loại trừ đơn giá. Mỗi người đủ điều kiện nhận một sự kiện cho mỗi lần đổi giá, với thời điểm sớm nhất đầu ngày hiệu lực tại Việt Nam nếu giá được lập lịch.

Ghi nháp đơn mua yêu cầu quyền quản lý PO và đọc giá phạm vi All hiện hành. Chọn nguồn báo giá cần thêm quản lý báo giá All, kể cả replay. Phạm vi đọc áp dụng trước đếm và phân trang. Assigned cần kho đang hoạt động được phân công và đơn đã từng xác nhận, đồng thời bỏ ghi chú và phân bổ. Trường giá cần đọc giá All, nguồn báo giá cần thêm quản lý báo giá All. Audit bỏ số tiền, ghi chú và nguồn giá.

Xác nhận PO kiểm các quyền ghi nháp tương ứng trước khi thực hiện hoặc replay. Nhật ký xác nhận nội bộ lưu giá và nguồn chốt. API nhật ký quản trị bỏ phần sau thay đổi của hành động xác nhận, đồng thời vẫn hiện actor, tài nguyên và mã tương quan. Xác nhận chưa sinh outbox.

Hủy PO yêu cầu `purchase-orders.manage All` cho lần ghi và replay. Quyền giá và báo giá hiện hành tiếp tục kiểm soát các trường trả về. Audit ghi người thao tác, lý do, chuyển trạng thái và bộ đếm phân bổ, không kèm tiền và nguồn giá.

Xuất CSV nhà cung cấp kiểm cùng lúc quyền đọc PO, quản lý PO và xem giá phạm vi All trong giao dịch đọc trước khi lấy dữ liệu. Tệp có tên ASCII do máy chủ tạo, no-store và bảo vệ ô văn bản khỏi công thức bảng tính. Dữ liệu tệp chỉ gồm các trường đã duyệt cho nhà cung cấp.

## Bảo vệ dữ liệu và vận hành
EF/SQL tham số hóa; DTO allowlist chống overposting. Angular escaping, tránh bypassSecurityTrustHtml; CSP hạn chế script, frame-ancestors none, nosniff, referrer policy nghiêm. Rate limit API nhạy cảm, giới hạn request. File PDF/JPEG/PNG tối đa 10 MiB/file, kiểm signature, cách ly/scan trước truy cập, khóa lưu ngẫu nhiên ngoài web root, stream có quyền và Content-Disposition an toàn. CSV vô hiệu tiền tố công thức (=,+,-,@, tab). Secret trong user-secrets/env ignored hoặc secret store production; SQL quyền tối thiểu, tài khoản migration riêng, kết nối và backup mã hóa. Audit sự kiện bảo mật, duyệt, giá, ghi/đảo kho, thanh toán, cấu hình; actor, action, object ID, UTC, correlation ID, trước/sau an toàn và lý do. Audit append-only tại app, giới hạn đọc; đề xuất giữ 365 ngày, xác nhận chính sách trước production. Không lộ stack trace/secret.

API gửi Content Security Policy hạn chế và chặn nhúng trong frame, cùng `X-Content-Type-Options: nosniff` và `Referrer-Policy: no-referrer`. Trang Angular trong gói publish cho phép script cùng nguồn và style nội tuyến do Angular Material cần. Trang đặt `no-referrer` cho các liên kết có thể chứa tham số xác nhận hoặc khôi phục tài khoản.

Nhật ký tài khoản ghi đăng nhập thành công hoặc thất bại, đăng xuất, đổi hoặc đặt lại mật khẩu và xác nhận email. Đăng nhập thất bại được ghi mà bỏ tên đã nhập. Thay đổi quản trị và bản ghi audit được lưu trong cùng giao dịch. Người quản trị được ủy quyền qua vai trò tùy chỉnh chỉ quản lý các cặp quyền và phạm vi đang có. Vai trò dành riêng SystemAdmin có thể cấp các cặp đã duyệt và chỉ có quyền nghiệp vụ khi được cấp tường minh.

Use case phía server phải kiểm tra quyền trước khi tạo sự kiện outbox. Chỉ lưu dữ liệu kiểu tường minh cần cho sự kiện và UserId nội bộ của người nhận. Loại trừ thông tin xác thực, token, cookie, dữ liệu mật ngoài mục đích sự kiện và bản sao entity. Giữ payload ngoài log ứng dụng và response công khai. Trước khi gửi ở sprint sau, kiểm tra lại người nhận đã ghi và kiểm tra quyền tài nguyên ở mọi liên kết.

## Kiểm thử bảo mật
Integration test: anonymous 401, thiếu quyền 403, ngoài scope 404, sửa ID body, cấm tự duyệt, thu hồi phiên, CSRF thiếu/sai, chống dò tài khoản, upload bypass, export scope/CSV injection, rate limit, audit. Kiểm TLS proxy, cookie, header, MFA ở staging. Không release production khi còn lỗ hổng critical/high khai thác được.
