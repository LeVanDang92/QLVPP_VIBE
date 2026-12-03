# Hợp đồng API
Baseline bắt buộc v1.0. OpenAPI sinh từ implementation là hợp đồng thực thi; thay đổi ngữ nghĩa thiết kế cần review.

## Quy chuẩn
HTTPS cùng origin, `/api/v1`, resource số nhiều kebab-case, ID GUID. GET chỉ đọc, POST tạo hoặc action nghiệp vụ có tên, PUT thay trường nháp được sửa, PATCH chỉ cho action mô hình rõ (ưu tiên POST action), DELETE chỉ nháp chưa tham chiếu nếu đặc tả. Không endpoint sửa status chung. JSON camelCase, enum chuỗi tiếng Anh đúng PRD, timestamp ISO 8601 UTC, ngày yyyy-MM-dd, GUID dạng chuỗi; lượng/giá/tiền dạng chuỗi decimal (không tính tiền bằng floating-point JS). Null rõ cho trường tùy chọn, bỏ hẳn trường nhạy cảm. Server quyết định ID, timestamp, actor, tổng, status và phòng ban theo scope hợp lệ; không bind entity trực tiếp.

Query list: `page=1&pageSize=25&sort=-createdAt&search=paper`; tối đa 100, sort phụ Id ổn định, filter/sort allowlist, không biểu thức thô. Response `{ "items": [], "page": 1, "pageSize": 25, "totalCount": 0 }`. Filter tùy resource: status, cycleId, departmentId, warehouseId, productId, supplierId, from, to. Khoảng ngày [from,to) chuyển từ múi giờ nghiệp vụ. 200 đọc/action có kết quả; 201 tạo + Location; 204 không body; 400 sai input/validation/CSRF; 401 chưa đăng nhập; 403 thiếu quyền; 404 không có/ngoài scope; 409 xung đột nghiệp vụ/trạng thái/idempotency; 412 If-Match cũ; 428 thiếu If-Match; 429 giới hạn; 500 lỗi bất ngờ chung. Problem Details RFC 9457 gồm type, title, status, detail, instance, code, traceId, errors (field → string[] khi cần). Mã ổn định: VALIDATION_FAILED, INVALID_STATE, DEADLINE_EXCEEDED, INSUFFICIENT_STOCK, ALLOCATION_EXCEEDED, QUOTATION_REQUIRED, CONCURRENCY_CONFLICT, IDEMPOTENCY_CONFLICT, PAYMENT_EXCEEDED, CSRF_INVALID. Không lộ exception nội bộ.

Sửa chứng từ có version cần `If-Match: "<base64 rowVersion>"`; trả ETag khi đọc/sửa đơn lẻ và version trong list. POST tạo/có side effect (gồm action, payment, ghi/đảo sổ, tổng hợp) cần `Idempotency-Key` UUID trừ auth, đọc notification và profile. Scope user+operation+key; hash request canonical gồm ID/version; cùng hash trả lại kết quả thành công cũ sau kiểm quyền hiện tại, khác hash 409; lưu kết quả cùng transaction. Lỗi rollback giữ key, không cache 5xx. Unique chứng từ/movement bền vững độc lập cache. Mọi method không an toàn cần X-XSRF-TOKEN (SECURITY.md).

## Danh sách endpoint
Path tương đối /api/v1. `GET list/detail` là collection và /{id}. `POST /{id}/action` dùng action tên bên dưới; mọi mutation cần quyền và scope. CRUD là GET, POST tạo, PUT sửa, POST /{id}/deactivate nếu hỗ trợ, không xóa cứng. Mutation trả DTO cập nhật hoặc mới. DTO theo DATA-SCHEMA nhưng bỏ trường persistence nội bộ.

| Resource/path | Method/action và permission |
|---|---|
| /auth/csrf, /auth/login, /auth/logout, /auth/me, /auth/forgot-password, /auth/reset-password, /auth/change-password | GET csrf/me, POST còn lại; anonymous csrf/login/forgot/reset; còn lại đăng nhập; me trả userId, displayName, departmentId, tên role, cặp permission-scope |
| /auth/confirm-email | POST không yêu cầu đăng nhập, có bảo vệ CSRF. Xác nhận quyền sở hữu email bằng token Identity dùng một lần cho tài khoản do quản trị viên tạo. |
| /users, /roles | GET list/detail, POST tạo, PUT sửa, POST deactivate user; identity.manage; POST /users/{id}/roles thay role, POST /users/{id}/warehouses thay kho giao; PUT /roles/{id}/permissions thay grant hợp lệ |
| /users/{id}/warehouse-options | GET danh sách phân trang kho đang hoạt động để phân công. Yêu cầu identity.manage All và quyền quản lý tài khoản đích. |
| /permissions, /audit-logs | GET; identity.manage / audit.view tương ứng |
| /departments, /employees | CRUD; organization.manage; GET tùy chọn phòng ban giới hạn cho user nghiệp vụ đã đăng nhập (đúng scope) |
| /categories, /units, /products | GET catalog.view; mutation catalog.manage |
| /suppliers, /supplier-prices | GET suppliers.view / prices.view; mutation suppliers.manage / prices.manage; POST giá tạo kỳ mới và đóng kỳ trước, không sửa lịch sử |
| /warehouses | GET danh sách/chi tiết với `organization.manage` hoặc `inventory.view` theo phạm vi tương ứng. POST tạo, PUT sửa và POST /{id}/deactivate với `organization.manage` theo phạm vi. |
| /order-cycles | GET danh sách/chi tiết dùng `cycles.view All`. POST tạo, PUT bản nháp và POST open/close/reopen/extend-deadline dùng `cycles.manage All`. |
| /requisitions | GET requisitions.view; POST tạo, PUT sửa, POST submit/cancel quyền requisitions.* tương ứng; POST approve/reject/return requisitions.approve; POST /{id}/edit-returned requisitions.edit |
| /consolidations/shortages | GET requisitions.consolidate; trả requested/fulfilled/reserved/openPurchase/shortage mỗi dòng |
| /consolidations/reservations | POST requisitions.consolidate; body requisitionItemId, warehouseId, quantity; POST /{id}/release có lý do |
| /quotations | GET/POST/PUT nháp, POST submit/accept/reject/cancel quotations.manage |
| /purchase-orders | GET purchase-orders.view; POST tạo (supplierId, warehouseId, currency, items có allocations), PUT nháp, POST confirm/cancel/close purchase-orders.manage; GET /{id}/vendor-list export |
| /goods-receipts | GET inventory.view; POST tạo, PUT nháp, POST post/cancel inventory.receive; POST reverse inventory.reverse |
| /stock-transfers | GET inventory.view; POST tạo, PUT nháp, POST post/cancel inventory.transfer; POST reverse inventory.reverse |
| /stock-issues | GET inventory.view; POST tạo, PUT nháp, POST post/cancel inventory.issue; POST reverse inventory.reverse |
| /stocktakes | GET inventory.view; POST tạo, PUT nháp, POST submit inventory.stocktake; POST approve/reject/post inventory.stocktake.approve |
| /stock-balances, /stock-movements, /stock-balances/options | GET inventory.view |
| /supplier-invoices | GET finance.view; POST, PUT nháp, POST approve/cancel finance.manage |
| /supplier-invoices/{id}/payments | GET finance.view; POST finance.manage (amount, paidDate, externalReference); không delete |
| /notifications | GET notifications.view; POST /{id}/read notifications.read |
| /reports/inventory, /reports/consumption, /reports/purchasing, /reports/payments | GET reports.view kèm quyền dữ liệu theo loại; GET /export reports.export cùng filter/scope |
| /attachments | POST multipart resourceType, resourceId, file; quyền sửa parent; GET /{id} quyền đọc parent, chỉ khi scan đạt |

## Bản nháp đơn mua hàng (S5.6)

- GET `/purchase-orders` và `/purchase-orders/{id}` dùng quyền `purchase-orders.view All` hoặc `Assigned` hiện hành. Assigned chỉ đọc đơn đã từng xác nhận ở kho đang hoạt động được phân công. Danh sách lọc `supplierId`, `warehouseId`, `productId`, `status`, `search` theo số đơn hoặc nhà cung cấp, `from` và `to` không bao gồm ngày cuối theo ExpectedDate. Sắp CreatedAt giảm dần rồi ID tăng dần. Assigned bỏ ghi chú và phân bổ. `prices.view All` kiểm soát trường giá và PriceId. QuotationItemId cần thêm `quotations.manage All`.
- POST và PUT nhận `supplierId`, `warehouseId`, `currency` tùy chọn (VND), `expectedDate`, `notes` và 1–200 `items`. Mỗi dòng gồm `productId`, `quantity` dương dạng chuỗi thập phân, `quotationItemId` và `priceId` tùy chọn, cùng `allocations` chứa `requisitionItemId` và `quantity`. Tối đa 1.000 phân bổ trong một đơn. Số lượng tối đa ba chữ số lẻ. Máy chủ tự chọn giá và yêu cầu phân bổ đủ cho nhu cầu hợp lệ.
- Ghi yêu cầu `purchase-orders.manage All`, `prices.view All` và CSRF. Chỉ định báo giá cần thêm `quotations.manage All`. POST dùng Idempotency-Key và trả 201 với Location cùng ETag. PUT dùng If-Match và trả 200 với ETag hiện tại. Giữ nhà cung cấp, kho và tiền tệ. ID dòng giữ theo ProductId và ID phân bổ theo RequisitionItemId. Nháp góp 0 vào độ bao phủ và kiểm phần nhu cầu còn lại sau lượng đã giữ và đang mua.
- Mua lần đầu cần dòng báo giá Accepted còn hạn vào ngày ghi tại Việt Nam. Lần sau có thể dùng kỳ giá hiệu lực vào ngày đó. PriceId tùy chọn xác nhận nguồn đã xem. Giá thay đổi trên nháp cũ cần lựa chọn nguồn rõ ràng. Mã lỗi gồm `QUOTATION_REQUIRED`, `PO_SOURCE_INELIGIBLE`, `PO_PRICE_PREVIEW_CHANGED`, `PO_DEMAND_INELIGIBLE`, `ALLOCATION_TOTAL_MISMATCH` và `ALLOCATION_EXCEEDED`. Lượng và tiền trả dạng chuỗi thập phân.

## Xác nhận đơn mua hàng (S5.7)

- `POST /purchase-orders/{id}/confirm` nhận body rỗng. Yêu cầu CSRF, If-Match mạnh, Idempotency-Key UUID, `purchase-orders.manage All`, `prices.view All` và `quotations.manage All` nếu dùng trực tiếp dòng báo giá. Thành công trả 200, chi tiết Confirmed và ETag mới. Máy chủ ghi OrderedAt UTC, giữ số đơn, ID dòng, ID phân bổ, giá và nguồn đã kiểm.
- Xác nhận kiểm lại danh mục, kho trung tâm, nhu cầu Approved, đơn vị đã lưu, tổng phân bổ và phần còn thiếu. Mua lần đầu theo nhà cung cấp và vật phẩm cần dòng báo giá Accepted còn hạn đến hết ngày Việt Nam. Nếu giá hoặc nguồn hiệu lực thay đổi, 409 `PO_PRICE_PREVIEW_CHANGED` yêu cầu chỉnh và lưu nháp rồi xác nhận với ý định mới.
- Thiếu If-Match trả 428. Phiên bản cũ ở ý định mới trả 412. Replay có cùng đơn và phiên bản gốc kiểm lại quyền rồi trả kết quả đã commit. Dùng lại khóa cho yêu cầu khác trả 409 `IDEMPOTENCY_CONFLICT`. Lượng đang mua có hiệu lực cùng giao dịch ghi trạng thái, audit và replay. Xác nhận không sinh biến động hoặc giữ hàng.

## Hủy đơn mua hàng (S5.8)

- `POST /purchase-orders/{id}/cancel` cần `purchase-orders.manage All`, CSRF, Idempotency-Key UUID và If-Match mạnh. Body chỉ có `reason`, bắt buộc và tối đa 1.000 ký tự sau trim. Thành công trả 200, chi tiết Cancelled và ETag mới.
- Hủy được đơn Draft hoặc Confirmed chưa có lịch sử nhận. Nháp giữ các dòng và bộ đếm 0. Đơn đã xác nhận giải phóng phần phân bổ còn mở và giữ OrderedAt, số lượng, giá và nguồn lịch sử. Có dấu vết nhận hoặc không xác minh được schema trả 409 `PO_DOWNSTREAM_BLOCKED`.
- Thiếu If-Match trả 428. Phiên bản cũ trên ý định mới trả 412. Replay theo đơn, phiên bản gốc và lý do đã chuẩn hóa kiểm lại quyền hiện hành. Thiếu `prices.view All` sẽ ẩn giá, tiền và PriceId. QuotationItemId cần thêm `quotations.manage All`.

## Xuất CSV cho nhà cung cấp (S5.10)

- GET `/purchase-orders/{id}/vendor-list` cần cùng lúc `purchase-orders.view All`, `purchase-orders.manage All` và `prices.view All`. Thiếu quyền hoặc chỉ xem theo Assigned trả 403, PO không tồn tại trả 404. Đơn Confirmed, PartiallyReceived, Received hoặc Closed có OrderedAt được xuất. Draft và Cancelled trả 409 `PO_EXPORT_INELIGIBLE`.
- Phản hồi tải tệp `text/csv; charset=utf-8` với UTF-8 BOM, dấu phẩy và CRLF. Mỗi vật phẩm có một dòng, gồm số PO, mã/tên NCC, ngày đặt theo Việt Nam, ngày dự kiến, mã/tên vật phẩm, đơn vị lịch sử, lượng, đơn giá, VND, thành tiền và tổng PO lặp lại trên từng dòng. Dữ liệu tiền lấy từ snapshot PO. Mã và tên danh mục dùng dữ liệu hiện hành. Không rõ đơn vị lịch sử trả 409 `PO_EXPORT_DATA_INCONSISTENT`.
- Giới hạn 10.000 dòng dữ liệu và 5 MiB. Vượt giới hạn trả 409 `PO_EXPORT_LIMIT_EXCEEDED`. Nếu hủy commit trước thì không xuất. Nếu lượt đọc lấy dữ liệu trước, tệp phản ánh trạng thái tại thời điểm đọc.

## Bản nháp báo giá (S5.1)

- GET `/quotations` và `/quotations/{id}` yêu cầu `quotations.manage All`. Chi tiết bỏ trường `unitPrice` khi thiếu `prices.view All`. Danh sách và bộ lọc không dùng giá. Lọc `supplierId`, `productId`, `status`, `search` khớp số báo giá hoặc mã/tên nhà cung cấp, và `from`/`to` trên ValidUntil, loại trừ ngày `to`. Sắp CreatedAt mới nhất trước và Id tăng dần khi hòa.
- POST và PUT yêu cầu cả hai quyền All và CSRF. Body gồm `supplierId`, `validUntil`, `currency` và `notes` tùy chọn, mảng `items` bắt buộc với `productId`, `quantity`, `unitPrice`. S5.1 mặc định và chỉ dùng VND. Lượng và đơn giá là chuỗi thập phân dương, tối đa 3 và 4 số lẻ tương ứng. Nháp nhận ngày quá khứ và mảng rỗng. Vật phẩm trùng hoặc trường ngoài hợp đồng bị từ chối.
- POST yêu cầu Idempotency-Key, trả 201, Location và ETag. Replay kiểm lại cả hai quyền. PUT yêu cầu If-Match, trả 200 và ETag hiện hành. Nháp giữ số báo giá, ID dòng và đơn vị đã chốt theo vật phẩm. Dòng không còn đủ điều kiện hoặc lệch đơn vị được giữ nguyên hoặc bỏ khỏi nháp.

## Chuyển trạng thái báo giá (S5.2)

- POST `/quotations/{id}/submit`, `/accept`, `/reject` và `/cancel` yêu cầu `quotations.manage All`, `prices.view All`, CSRF, If-Match và Idempotency-Key. Thành công trả báo giá và ETag. Submit/Accept cho phép bỏ body hoặc gửi `reason` tùy chọn. Reject/Cancel yêu cầu `reason` khác rỗng, tối đa 1.000 ký tự sau khi trim.
- Submit chuyển Draft → Submitted. Accept/Reject chuyển Submitted → Accepted/Rejected. Cancel chuyển Draft → Cancelled. Submit/Accept yêu cầu ít nhất một dòng hợp lệ, NCC/vật phẩm/đơn vị đang hoạt động và đơn vị đã chốt trùng đơn vị cơ sở hiện tại. Hạn bao gồm hết ngày ValidUntil theo giờ Việt Nam. Reject/Cancel vẫn dùng được ở trạng thái nguồn tương ứng khi quá hạn hoặc danh mục ngừng. Accepted, Rejected, Cancelled là trạng thái kết thúc. Accept ghi trạng thái và audit độc lập với giá hiệu lực.
- Bốn hành động dùng chung phạm vi idempotency theo người dùng. Replay kiểm lại quyền trước khi trả phản hồi đã lưu, kể cả báo giá đã chuyển trạng thái tiếp. Đổi báo giá, hành động, phiên bản hoặc lý do sau trim trả xung đột. Intent mới thiếu If-Match trả 428 và phiên bản cũ trả 412. Mã lỗi nghiệp vụ gồm `INVALID_STATE`, `QUOTATION_INCOMPLETE`, `QUOTATION_EXPIRED`, `QUOTATION_MASTER_DATA_INELIGIBLE`.

## Lịch sử giá nhà cung cấp (S5.3)

- GET `/supplier-prices` yêu cầu `prices.view All`. Lọc theo `supplierId`, `productId`, `currency` hoặc ngày Việt Nam `asOf`. Bỏ `asOf` để xem lịch sử. Kỳ có hiệu lực khi `effectiveFrom <= asOf` và chưa có ngày kết thúc hoặc `asOf < effectiveTo`. Sắp ngày hiệu lực giảm dần rồi ID tăng dần. Kỳ chồng nhau trong tập khóa đã lọc trả 409 `PRICE_PERIOD_INCONSISTENT` trước khi phân trang.
- POST `/supplier-prices` yêu cầu `prices.manage All`, CSRF và Idempotency-Key dạng UUID. Body gồm `supplierId`, `productId`, `unitPrice` dạng chuỗi thập phân dương có tối đa bốn chữ số lẻ, `effectiveFrom` và `reason` khác rỗng sau khi bỏ khoảng trắng hai đầu, tối đa 1.000 ký tự. `currency` mặc định và chỉ chấp nhận VND. Nếu gửi `quotationItemId`, phải có thêm `prices.view All` và `quotations.manage All`. Báo giá nguồn phải Accepted, còn hạn vào ngày ghi tại Việt Nam và khớp nhà cung cấp, vật phẩm, tiền tệ, giá và đơn vị cơ sở hiện hành.
- Thành công trả 201 kèm ETag và Location dẫn đến danh sách lọc theo khóa và ngày giá mới. POST không yêu cầu If-Match. Phản hồi và replay bỏ `unitPrice` nếu thiếu `prices.view All`, đồng thời bỏ `quotationItemId` nếu thiếu một trong hai quyền đọc giá và báo giá. Replay kiểm tra lại `prices.manage All`. API không có thao tác sửa hoặc xóa lịch sử.
- Mốc mới phải từ hôm nay theo giờ Việt Nam và sau mốc cuối, kể cả khi đã lập lịch tương lai. Giao dịch chỉ đóng kỳ trước đang chồng lên mốc mới và giữ nguyên khoảng trống. Mã lỗi nghiệp vụ gồm `PRICE_PERIOD_CONFLICT`, `PRICE_BACKDATED`, `PRICE_MASTER_DATA_INELIGIBLE` và `PRICE_QUOTATION_INELIGIBLE`.

## Bản nháp yêu cầu vật phẩm (S3.4)

- `GET /requisitions` hỗ trợ `search` theo số yêu cầu, `cycleId`, `departmentId`, `status`, `mine`, phân trang và `sort` theo `createdAt` hoặc `number`. Dấu trừ ở đầu là thứ tự giảm dần, mặc định `-createdAt`. `mine=true` thu hẹp tập được phép xem. `GET /requisitions/{id}` trả ETag mạnh. Quyền `requisitions.view` hỗ trợ Own, Department và All. Chi tiết ngoài phạm vi trả 404. Chỉ có Assigned thì danh sách rỗng và chi tiết trả 404.
- `POST /requisitions` trả 201, Location và ETag, yêu cầu UUID Idempotency-Key. `PUT /requisitions/{id}` thay ghi chú và toàn bộ danh sách dòng, trả 200 và ETag mới, yêu cầu If-Match (thiếu trả 428, cũ trả 412). Cả hai cần CSRF, quyền ghi Own tương ứng, nhân viên và phòng ban đang hoạt động, `cycles.view All` và kỳ Open còn hạn theo giờ server. Người tạo chuyển phòng vẫn đọc được theo Own. Sửa yêu cầu cần thuộc phòng ban ban đầu. Kỳ, phòng, người tạo và số yêu cầu cố định.
- Cần ít nhất một dòng. Số lượng dương là chuỗi thập phân có tối đa ba chữ số phần lẻ. Gộp chính xác số lượng cùng vật phẩm, sắp xếp và nối các lý do đã trim khác nhau bằng dấu xuống dòng, tối đa 1.000 ký tự. ID dòng được giữ nguyên nếu vật phẩm vẫn có trong yêu cầu. Mỗi dòng lưu ID đơn vị lúc thêm. Khi vật phẩm hoặc đơn vị ngừng hoạt động, hoặc vật phẩm đổi đơn vị cơ sở, dòng cũ chỉ được giữ nguyên hoặc xóa. Thêm lại sau khi xóa dùng đơn vị cơ sở hiện tại đang hoạt động.
- Danh sách và chi tiết trả mã kỳ, mã và tên phòng ban. Chi tiết có ghi chú và các dòng kèm mã và tên vật phẩm, ID, mã và tên đơn vị, cùng `canChangeLine`. Trùng yêu cầu đang chiếm chỗ trả 409 `ACTIVE_REQUISITION_EXISTS`. Các xung đột khác gồm `INVALID_STATE`, `DEADLINE_EXCEEDED`, `CONCURRENCY_CONFLICT` và `IDEMPOTENCY_CONFLICT`. Các thao tác bản nháp ghi audit.

## Gửi yêu cầu phê duyệt (S3.5)

- `POST /requisitions/{id}/submit` nhận body tùy chọn với `reason`. Giá trị bỏ trống hoặc bỏ qua được lưu null, nội dung sau khi bỏ khoảng trắng hai đầu tối đa 1.000 ký tự. Các trường khác bị từ chối. Người nộp cần quyền `requisitions.submit` phạm vi Own và còn là thành viên đang hoạt động của phòng ban trên yêu cầu.
- Cần CSRF, UUID Idempotency-Key và If-Match mạnh của bản nháp đã lưu. Thành công trả 200, chi tiết đã cập nhật và ETag mới. Phản hồi gồm `assignedApproverId` và `submittedAt` UTC. Thiếu If-Match trả 428, phiên bản cũ của lần nộp mới trả 412.
- Mã xung đột gồm `INVALID_STATE`, `DEADLINE_EXCEEDED`, `NO_ELIGIBLE_APPROVER`, `AMBIGUOUS_APPROVER`, `REQUISITION_ITEMS_NOT_SUBMITTABLE` và `IDEMPOTENCY_CONFLICT`. Cùng yêu cầu đã chuẩn hóa và cùng key sẽ phát lại phản hồi đã lưu sau khi kiểm tra quyền hiện tại. Replay giữ phiên bản, thời điểm và người duyệt của lần nộp ban đầu.

## Quyết định phê duyệt (S3.6)

- `POST /requisitions/{id}/approve`, `/reject` và `/return` cần CSRF, UUID Idempotency-Key, If-Match mạnh và đúng quản lý được gán còn đủ điều kiện. Phê duyệt cho phép bỏ lý do. Từ chối và trả về cần lý do không rỗng, tối đa 1.000 ký tự sau khi bỏ khoảng trắng hai đầu. Body chỉ nhận lý do. Thành công trả 200 cùng chi tiết và ETag mới. Thiếu If-Match trả 428, phiên bản cũ trả 412, trạng thái sai hoặc key khác ý định trả 409. Replay hợp lệ trả phản hồi gốc sau kiểm tra quyền.
- `GET /requisitions?assignedToMe=true` giao phạm vi đọc hiện có với điều kiện quản lý còn hợp lệ, quyền Assigned và Department, đúng người được gán, trạng thái PendingApproval và quy tắc cấm tự duyệt. Bộ lọc, sắp xếp và phân trang áp dụng trên tập đã kiểm tra quyền.
- Chi tiết trả `approvalHistory` gồm `actorId`, `fromStatus`, `toStatus`, `reason` và `occurredAt`. Lịch sử sắp theo thời điểm rồi ID nội bộ. Quyền xem theo phạm vi đọc của yêu cầu.

## Chỉnh sửa yêu cầu bị trả về và gửi lại (S3.7)

- `POST /requisitions/{id}/edit-returned` cần quyền `requisitions.edit Own`, còn là thành viên đang hoạt động của phòng ban trên yêu cầu, CSRF, UUID Idempotency-Key và If-Match mạnh. Cho phép bỏ body hoặc gửi `reason` tùy chọn, tối đa 1.000 ký tự sau khi bỏ khoảng trắng hai đầu. Từ chối các trường khác.
- Thành công trả 200 và ETag mới. Returned chuyển thành Draft, xóa người duyệt và thời điểm nộp hiện tại, giữ nguyên định danh, số yêu cầu, dòng vật phẩm và lịch sử. Kỳ phải Open và còn trước hạn. Kỳ đóng hoặc trạng thái sai trả 409 `INVALID_STATE`, kỳ Open đã hết hạn trả 409 `DEADLINE_EXCEEDED`. Quyền xem chi tiết và lịch sử vẫn áp dụng.
- Lưu chỉnh sửa bằng PUT hiện có rồi gửi lại qua POST `/submit` với key của ý định mới và phiên bản bản nháp đã lưu. Submit chọn người duyệt còn đủ điều kiện và khóa các dòng đã sửa. Replay kiểm tra quyền hiện tại rồi trả phản hồi đã lưu. Tải lại chi tiết để xem trạng thái hiện tại.

## Hủy yêu cầu vật phẩm (S3.8)

- `POST /requisitions/{id}/cancel` chỉ nhận `reason` không rỗng và tối đa 1.000 ký tự sau trim. Cần quyền `requisitions.cancel Own`, đúng người tạo và đang thuộc phòng ban đang hoạt động trên yêu cầu, CSRF, UUID Idempotency-Key và If-Match mạnh.
- Draft, Returned và Approved có thể hủy sau khi kỳ đóng hoặc hết hạn nếu qua kiểm tra phụ thuộc. Thành công trả 200, chi tiết cập nhật và ETag. Trạng thái sai trả 409 `INVALID_STATE`. Chưa xác minh được tình trạng phụ thuộc trả 409 `REQUISITION_DOWNSTREAM_BLOCKED`.
- Chi tiết trả lý do hủy trong lịch sử theo phạm vi đọc hiện có. Replay kiểm lại quyền hiện tại và trả kết quả đã lưu, không ghi thêm lần hủy.

## Tra cứu nhu cầu thiếu hàng (S4.7)

`GET /api/v1/consolidations/shortages` cần `requisitions.consolidate All`. Lọc theo `cycleId`, `departmentId`, `productId` và `requisitionId`. ID hợp lệ nhưng không có dòng phù hợp trả trang rỗng. `shortageStatus=shortage|covered|all` mặc định `shortage` (còn thiếu). `covered` trả dòng thiếu bằng 0. Sắp theo `requisitionNumber` (mặc định) hoặc `-requisitionNumber`, sau đó theo ID dòng tăng dần. Trang mặc định 25, tối đa 100 dòng.

Mỗi dòng trả `requisitionItemId`, `requisitionId`, `requisitionNumber`, `cycleId`, `cycleCode`, cùng `department`, `product` và `unitOfMeasure` dạng `{id, code, name}`. Năm lượng `requested`, `fulfilled`, `reserved`, `openPurchase` và `shortage` là chuỗi có ba chữ số thập phân. `reserved` cộng lượng còn giữ của dòng trên mọi kho. Từ migration 25, `openPurchase` cộng lượng chưa nhận và chưa hủy từ đơn Confirmed hoặc PartiallyReceived có OrderedAt. Draft và Cancelled góp 0. `fulfilled` bằng 0 đến khi có nguồn hoàn thành. Tồn chưa giữ không làm giảm thiếu.

Dòng Approved và đơn vị đã chốt vẫn hiển thị khi kỳ đóng hoặc danh mục thay đổi. `reservationEligibilityIssues` chỉ ra các vướng mắc ở dòng qua mã `DEPARTMENT_INACTIVE`, `PRODUCT_INACTIVE`, `UNIT_INACTIVE`, `BASE_UNIT_CHANGED`. Khi giữ mới cần kiểm lại tình trạng kho và tồn khả dụng. Sai độ bao phủ trong tập có quyền và đã lọc theo tài nguyên trả 409 `DEMAND_COVERAGE_INCONSISTENT` trước lọc trạng thái thiếu và phân trang. Schema chưa xác minh nguồn dữ liệu trả 409 `DEMAND_COVERAGE_SCHEMA_UNSUPPORTED`.

## API đọc màn điều phối (S4.8)

`GET /api/v1/consolidations/shortages/options?kind=cycle|department|product` yêu cầu `requisitions.consolidate All`. Hỗ trợ `search` tối đa 100 ký tự, `page` và `pageSize`. Trả tham chiếu `{id, code, name}` duy nhất có dòng Approved, sắp theo mã rồi ID. Kỳ dùng mã kỳ cho cả hai trường hiển thị.

`GET /api/v1/consolidations/requisition-items/{id}/reservations` dùng cùng quyền và phân trang. Dòng không tồn tại trả 404. Sắp ngày tạo giảm dần rồi ID giảm dần. Mỗi dòng gồm `id`, `requisitionItemId`, `warehouse` dạng `{id, code, name}`, `quantity`, `consumedQuantity`, `releasedQuantity`, `activeHeld`, `createdAt` theo UTC và `version` base64 hiện hành. Số lượng là chuỗi ba chữ số thập phân. Bản ghi còn giữ bằng 0 vẫn xuất hiện. Dùng `version` cho If-Match khi nhả.

Hộp thoại giữ dùng danh sách kho và bộ chọn kho đọc tồn hiện có để xác minh quyền với kho trung tâm đang hoạt động, sau đó đọc cặp kho–vật phẩm. Cặp được phép đọc chưa có số dư hiển thị khả dụng bằng 0. Thiếu quyền đọc tồn tại kho trung tâm sẽ chặn mở hộp thoại giữ.

## Tạo giữ hàng (S4.5)

`POST /api/v1/consolidations/reservations` yêu cầu `requisitions.consolidate` với phạm vi `All`, CSRF hợp lệ và `Idempotency-Key` UUID. Body gồm `{requisitionItemId, warehouseId, quantity}`. Số lượng là chuỗi thập phân dương tối đa 15 chữ số phần nguyên và ba chữ số phần lẻ. Kho phải là kho trung tâm đang hoạt động. Dòng thuộc yêu cầu Approved, phòng ban, vật phẩm và đơn vị cơ sở đang hoạt động. Đơn vị cơ sở phải khớp đơn vị đã chốt trên dòng. Hạn kỳ đặt hàng không ảnh hưởng nhu cầu đã duyệt.

Thành công trả 201, ETag mạnh và `{id, requisitionItemId, warehouseId, quantity, activeHeld, version}`. Số lượng trả chuỗi có ba chữ số thập phân. Version là rowversion base64. Phản hồi không có Location và lệnh tạo không cần If-Match. Cùng khóa và cùng nội dung chuẩn hóa trả lại kết quả cũ trong bảy ngày nếu còn quyền. Khác nội dung cùng khóa trả 409 `IDEMPOTENCY_CONFLICT`. Khóa mới có thể tạo lần giữ mới nếu đủ tồn và nhu cầu.

ID không tìm thấy trả 404. Các mã 409 gồm `INVALID_STATE`, `RESERVATION_INELIGIBLE`, `INSUFFICIENT_STOCK`, `ALLOCATION_EXCEEDED`, `STOCK_RESERVATION_INCONSISTENT` và `RESERVATION_SCHEMA_UNSUPPORTED`.

## Nhả giữ hàng (S4.6)

`POST /api/v1/consolidations/reservations/{id}/release` cần `requisitions.consolidate All`, CSRF, `Idempotency-Key` UUID và một ETag mạnh của reservation qua `If-Match`. Body chỉ nhận `reason` bắt buộc, tối đa 1.000 ký tự sau khi trim. Server nhả toàn bộ lượng đang giữ chưa tiêu thụ. Cho phép nhả lượng giữ có sẵn khi kho, phòng ban, vật phẩm hoặc đơn vị ngừng hoạt động hay đơn vị cơ sở đã đổi.

Thành công trả 200, ETag mạnh mới và `{id, requisitionItemId, warehouseId, quantity, consumedQuantity, releasedQuantity, activeHeld, version}`. Số lượng là chuỗi với ba chữ số thập phân. Cùng khóa, cùng ID, phiên bản và lý do sau khi trim trả lại kết quả đã lưu trong bảy ngày nếu người gọi còn quyền, kể cả khi phiên bản reservation đã tăng. Đổi nội dung cùng khóa trả 409 `IDEMPOTENCY_CONFLICT`.

Thiếu If-Match trả 428. Header hoặc body sai trả 400, ID không có trả 404, phiên bản cũ cho lệnh mới trả 412 `CONCURRENCY_CONFLICT`. Các mã 409 khác gồm `RESERVATION_EXHAUSTED`, `STOCK_RESERVATION_INCONSISTENT`, `RESERVATION_SCHEMA_UNSUPPORTED` và `INVALID_STATE`.

## Tra cứu tồn kho (S4.4)

- `GET /api/v1/stock-balances` trả các cặp kho–vật phẩm đã lưu, kể cả số dư 0. Hỗ trợ `warehouseId`, `departmentId`, `productId` và `search` theo mã hoặc tên vật phẩm. Sắp theo `code` (mặc định) hoặc `-code`, xử lý trùng mã bằng ID kho rồi ID vật phẩm. Mỗi dòng trả `item`, `onHand`, `reserved`, `available` dưới dạng chuỗi đúng ba chữ số thập phân. Khả dụng bằng tồn thực tế trừ đã giữ.
- `GET /api/v1/stock-movements` hỗ trợ `warehouseId`, `productId`, `movementType` và ngày Việt Nam `from`, `to` dạng `YYYY-MM-DD`. Bao gồm ngày bắt đầu và loại trừ ngày kết thúc. API chuyển từng mốc sang UTC. Sắp theo `-occurredAt` (mặc định) hoặc `occurredAt`, dùng ID bút toán cùng chiều khi trùng thời điểm. Mỗi dòng trả `id`, `item`, `movementType`, `quantityDelta` có dấu với ba chữ số thập phân, `occurredAt` theo UTC, `sourceType` và `reversesMovementId` khi bút toán gốc thuộc phạm vi.
- `item` chứa thông tin kho, phòng ban nếu có, vật phẩm và đơn vị tính hiện tại của vật phẩm. Có cờ hoạt động của kho và vật phẩm. Đơn vị hiển thị trong lịch sử lấy từ danh mục vật phẩm hiện tại.
- `GET /api/v1/stock-balances/options` nhận `kind=warehouse|product` bắt buộc, `view=balance|movement` (mặc định `balance`), `search` theo mã hoặc tên và `warehouseId` tùy chọn. Kho tra cứu theo phạm vi tồn kho hiện hành. Vật phẩm lấy từ số dư hoặc biến động trong phạm vi theo `view`. Mỗi tùy chọn trả `id`, `code`, `name`, sắp theo mã rồi ID.
- Ba endpoint trả `{items, page, pageSize, totalCount}` và nhận `page` (mặc định 1) cùng `pageSize` (mặc định 25, tối đa 100). Tìm kiếm tối đa 100 ký tự. API áp dụng `inventory.view` trước khi lọc, đếm hoặc phân trang. Thiếu quyền trả 403, bộ lọc ngoài phạm vi trả trang rỗng. Ngày, giá trị bộ lọc định sẵn hoặc tham số phân trang không hợp lệ trả 400.

## Ví dụ contract
Tạo yêu cầu: POST /requisitions, idempotency key và CSRF header. Request:
```json
{"cycleId":"00000000-0000-0000-0000-000000000001","departmentId":"00000000-0000-0000-0000-000000000002","notes":"VPP hàng tháng","items":[{"productId":"00000000-0000-0000-0000-000000000003","quantity":"10.000","reason":"Sử dụng văn phòng"}]}
```
201 + Location, ETag; response gồm id, number, cycleId, departmentId, status Draft, requestedBy, items có ID dòng, version. Action submit/approve body `{ "reason": "..." }` (bắt buộc reject/return/cancel/reverse, tùy chọn approve/submit). Client không gửi status. Tạo nhập body purchaseOrderId, items[{purchaseOrderItemId, quantity, allocations:[{purchaseAllocationId, quantity}]}]; post kiểm phân bổ và ghi nguyên tử. Tạo chuyển kho body sourceWarehouseId, destinationWarehouseId, items[{productId, quantity, stockReservationId?}]. Xuất body warehouseId, items[{productId,quantity}]. Server tính tiền hóa đơn/tổng báo cáo; từ chối decimal vượt scale.

Ví dụ xung đột:
```json
{"type":"about:blank","title":"Business rule violation","status":409,"detail":"Available stock is insufficient.","code":"INSUFFICIENT_STOCK","traceId":"example"}
```

## Hợp đồng kỳ đặt hàng

- Danh sách hỗ trợ `search` theo mã, `status` Draft/Open/Closed và `sort` dạng `code`, `-code`, `deadlineAt` hoặc `-deadlineAt`. Trang mặc định 25, tối đa 100, sắp xếp mặc định `-code` và khóa phụ ID. Chi tiết và thao tác ghi trả ETag mạnh. Payload trả `id`, `code`, `deadlineAt`, `status`, `reopenedReason`, `createdAt`, `updatedAt` và `version`. Tạo thành công trả 201 và Location.
- POST tạo và PUT `/{id}` nhận `{code, deadlineAt}`. Mã tháng `YYYY-MM` hợp lệ có thể đổi ở Draft. Hạn bản nháp có thể đã qua. Chuỗi deadline UTC ISO 8601 phải có giây và hỗ trợ tối đa bảy chữ số phần giây.
- POST `/{id}/open` mở Draft có hạn ở tương lai. POST `/{id}/close` đóng Open kể cả trước hạn, nhận lý do tùy chọn tối đa 1.000 ký tự. Các kỳ khác tháng có thể đồng thời Open. Open quá hạn giữ nguyên trạng thái và mất điều kiện gửi yêu cầu.
- POST `/{id}/reopen` nhận `{deadlineAt, reason}` với kỳ Closed và hạn mới ở tương lai. POST `/{id}/extend-deadline` nhận cùng payload cho kỳ Open, kể cả đã quá hạn. Gia hạn phải lớn hơn cả hạn cũ và giờ server. Hai thao tác yêu cầu lý do đã trim không trống tối đa 1.000 ký tự. Reopen cập nhật `reopenedReason`. Gia hạn ghi lý do vào audit.
- Mọi thao tác ghi cần CSRF. PUT và POST hành động cần If-Match. Mọi POST cần Idempotency-Key. Replay thành công kiểm quyền hiện tại rồi trả kết quả lưu. Mã lỗi gồm `DUPLICATE_VALUE`, `INVALID_STATE`, `DEADLINE_EXCEEDED`, `DEADLINE_NOT_EXTENDED`, `CONCURRENCY_CONFLICT` và `IDEMPOTENCY_CONFLICT`.

## Chi tiết hợp đồng Sprint 1

- `GET /auth/csrf` trả 204 cùng cookie antiforgery có Secure và HttpOnly và cookie `XSRF-TOKEN` có Secure mà Angular có thể đọc. Phản hồi dùng chính sách cấm cache. Yêu cầu ghi thiếu header `X-XSRF-TOKEN` hợp lệ hoặc cookie antiforgery tương ứng trả Problem Details 400 với mã `CSRF_INVALID`.
- `POST /auth/confirm-email` nhận `userId` và `token`. Trả 204 khi xác nhận thành công và 400 với thông báo chung khi token không hợp lệ, đã hết hạn, đã dùng hoặc tài khoản không tồn tại. Token được gửi đến địa chỉ email của tài khoản do quản trị viên tạo. Đặt lại mật khẩu yêu cầu email đã được xác nhận.
- `POST /auth/forgot-password` nhận `email`. Khi bật gửi thư, endpoint trả cùng mã 204 cho mọi địa chỉ hợp lệ về định dạng. Khi tắt gửi thư, endpoint trả 503. Tài khoản đang hoạt động nhận link xác nhận nếu email chưa được xác nhận, hoặc link đặt lại mật khẩu nếu email đã được xác nhận. `POST /auth/reset-password` nhận `userId`, `token` và `newPassword`. Trả 204 khi thành công hoặc 400 với thông báo chung khi thất bại. Cả hai loại link mang token dạng an toàn cho URL trong phần fragment.
- `GET /departments/{id}/managers` trả `departmentId`, `managerUserIds`, `version` và ETag. PUT nhận toàn bộ danh sách `managerUserIds` và bắt buộc có `If-Match`. Hai thao tác yêu cầu `organization.manage` và quyền truy cập phòng ban. Kiểm tra từng ID theo phòng ban hiện tại và điều kiện của tài khoản. Danh sách rỗng sẽ bỏ toàn bộ phân công. Cập nhật version phòng ban và ghi audit trong một giao dịch, sau đó trả danh sách và ETag mới. Trả 404 khi phòng ban không tồn tại hoặc nằm ngoài phạm vi truy cập.
- API chi tiết và thao tác quản trị trả `id`, `name`, `version` và các trường phù hợp (`code`, `email`, `isActive`, `departmentId`, `employeeId`, `roleIds`, `grants`) kèm ETag. POST yêu cầu `Idempotency-Key`. Sửa dữ liệu có version yêu cầu `If-Match`. Khi tạo người dùng, `initialPassword` chỉ xuất hiện trong yêu cầu. Thay vai trò nhận `roleIds`, thay quyền nhận `grants` gồm `permission` và `scope`.
- `GET /departments?options=true` trả phòng ban đang hoạt động của người dùng đã đăng nhập cho biểu mẫu nghiệp vụ. `GET /departments/{id}/managers` trả thêm `candidates`, danh sách phân trang các tài khoản đủ điều kiện trong phòng ban. Tìm kiếm chỉ lọc ứng viên và giữ đầy đủ danh sách đã phân công.
- `GET /audit-logs` yêu cầu quyền `audit.view` với phạm vi `All`. Kết quả phân trang, mới nhất trước, hỗ trợ tìm theo hành động, loại đối tượng và mã theo dõi. Nhật ký trả dữ liệu trước và sau đã giới hạn trường và chỉ có API đọc.
- Danh sách người dùng, role, quyền, phòng ban và nhân viên nhận `page`, `pageSize`, `search` và `sort=name|-name`. Mỗi dòng có `id`, `name` và các trường có thể null gồm `code`, `details`, `isActive`. Danh sách Identity yêu cầu quyền `identity.manage` với phạm vi `All`. Quyền tổ chức với phạm vi `Department` giới hạn kết quả trong phòng ban đang hoạt động của người gọi.

## Hợp đồng danh mục vật phẩm

- `GET /categories` và `GET /categories/{id}` yêu cầu `catalog.view` với phạm vi `All`. Danh sách hỗ trợ `page`, `pageSize`, `search` theo mã hoặc tên và `sort=code|-code|name|-name`, mặc định là `code`. Bộ lọc `isActive=true|false` chọn trạng thái. Bỏ tham số để xem cả hai trạng thái.
- `POST /categories`, `PUT /categories/{id}` và `POST /categories/{id}/deactivate` yêu cầu `catalog.manage` với phạm vi `All`. Tạo và sửa nhận `code` và `name`. Mã được cắt khoảng trắng và viết hoa. Tên được cắt khoảng trắng. Mã duy nhất trên mọi trạng thái.
- Phản hồi gồm `id`, `code`, `name`, `isActive`, `createdAt`, `updatedAt` và `version`. Áp dụng quy tắc ETag, If-Match và Idempotency-Key cho POST. Mã trùng trả 409 với `DUPLICATE_VALUE`.
- Danh mục mới ở trạng thái hoạt động. Ngừng hoạt động giữ bản ghi. Lặp lại với khóa mới và phiên bản hiện tại trả bản ghi đã ngừng với phiên bản và lịch sử audit hiện có. Gửi lại với khóa và điều kiện ban đầu trả phản hồi thành công đã lưu.

## Hợp đồng đơn vị tính

- `GET /units` và `GET /units/{id}` yêu cầu `catalog.view` với phạm vi `All`. Danh sách dùng cùng quy tắc phân trang, tìm theo mã hoặc tên, sắp xếp và lọc `isActive` như danh mục vật phẩm. Dùng `isActive=true` để tra cứu đơn vị đang hoạt động.
- `POST /units`, `PUT /units/{id}` và `POST /units/{id}/deactivate` yêu cầu `catalog.manage` với phạm vi `All`. Tạo và sửa nhận `code` và `name`. Phản hồi, ETag, If-Match, Idempotency-Key và xử lý mã trùng theo cùng hợp đồng với danh mục vật phẩm.
- Đơn vị tính mới ở trạng thái hoạt động. Ngừng hoạt động giữ bản ghi. Lặp lại với khóa mới và phiên bản hiện tại giữ nguyên phiên bản và lịch sử audit. Mã đơn vị tính duy nhất trên mọi trạng thái.

## Hợp đồng vật phẩm

- `GET /products` và `GET /products/{id}` yêu cầu `catalog.view` với phạm vi `All`. Danh sách dùng cùng quy tắc phân trang, tìm theo mã hoặc tên, sắp xếp và lọc `isActive` như danh mục, đồng thời hỗ trợ lọc theo GUID `categoryId` và `unitOfMeasureId`.
- `POST /products`, `PUT /products/{id}` và `POST /products/{id}/deactivate` yêu cầu `catalog.manage` với phạm vi `All`. Tạo và sửa nhận `code`, `name`, `categoryId`, `unitOfMeasureId`, `description` có thể null và tối đa 1.000 ký tự, cùng `minimumStockLevel`. Áp dụng quy tắc chung về ETag, If-Match, Idempotency-Key cho POST và xử lý mã trùng.
- `minimumStockLevel` là chuỗi thập phân JSON không âm, dùng dấu chấm, tối đa 15 chữ số phần nguyên và 3 chữ số phần thập phân. Phản hồi luôn trả 3 chữ số phần thập phân. Giá trị này là ngưỡng tồn kho được cấu hình.
- Phản hồi gồm các trường chỉnh sửa được, `id`, `categoryName`, `unitOfMeasureName`, `categoryIsActive`, `unitOfMeasureIsActive`, `isActive`, `createdAt`, `updatedAt` và `version`. Khi sửa có thể giữ tham chiếu cũ đã ngừng hoạt động. Khi tạo hoặc đổi tham chiếu phải chọn danh mục hoặc đơn vị đang hoạt động. Ngừng vật phẩm giữ nguyên bản ghi và các tham chiếu. Lặp lại với khóa mới và phiên bản hiện tại giữ nguyên phiên bản và lịch sử audit.

## Hợp đồng nhà cung cấp

- `GET /suppliers` và `GET /suppliers/{id}` yêu cầu `suppliers.view` với phạm vi `All`. Danh sách dùng cùng quy tắc phân trang, tìm theo mã hoặc tên, sắp xếp và lọc `isActive` như danh mục. Dùng `isActive=true` để chọn nhà cung cấp đang hoạt động.
- `POST /suppliers`, `PUT /suppliers/{id}` và `POST /suppliers/{id}/deactivate` yêu cầu `suppliers.manage` với phạm vi `All`. Tạo và sửa nhận `code` và `name` bắt buộc, cùng `email` tối đa 256, `phone` tối đa 32 và `address` tối đa 1.000 ký tự. Trường liên hệ bị bỏ qua, null hoặc để trống được lưu null. Số điện thoại lưu dạng chuỗi, giữ số 0 đầu và tiền tố quốc tế.
- Phản hồi gồm các trường chỉnh sửa được, `id`, `isActive`, `createdAt`, `updatedAt` và `version`. Áp dụng quy tắc chung về ETag, If-Match, Idempotency-Key cho POST và xử lý mã trùng.
- Nhà cung cấp mới ở trạng thái hoạt động. Ngừng hoạt động giữ bản ghi và người có quyền vẫn xem được. Lặp lại với khóa mới và phiên bản hiện tại giữ nguyên phiên bản và lịch sử audit. Mã nhà cung cấp duy nhất trên mọi trạng thái.
- Phần mua hàng và tài chính sẽ chốt cách xử lý báo giá, đơn mua hàng và hóa đơn đã tham chiếu nhà cung cấp khi nhà cung cấp ngừng hoạt động.

## Hợp đồng phân công kho cho người dùng

- `GET /users/{id}` trả đầy đủ `warehouseAssignments` cho người có quyền quản lý phân công của tài khoản đích, gồm cả kho đã ngừng. Mỗi mục có `warehouseId`, `warehouseCode`, `warehouseName`, `departmentId`, `departmentName` và `isActive`.
- `POST /users/{id}/warehouses` thay toàn bộ tập phân công qua `{ "warehouseIds": [...] }`. Mảng rỗng gỡ toàn bộ. Thiếu mảng, null, ID sai hoặc trùng đều bị từ chối. Yêu cầu CSRF, `If-Match` của người dùng và `Idempotency-Key`. Băm yêu cầu theo ID đã sắp xếp, tài khoản đích và phiên bản. Gửi lại trả phản hồi đã lưu sau khi kiểm tra quyền hiện tại. Gửi cùng tập ID với phiên bản hiện tại giữ nguyên phiên bản, audit và phiên đăng nhập.
- POST trả DTO người dùng có `warehouseAssignments`, `version` và ETag. Tài khoản đích không tồn tại hoặc ngoài phạm vi trả 404. `INVALID_WAREHOUSE_ASSIGNMENTS` và `INVALID_ASSIGNMENT_WAREHOUSE` trả 400. `INACTIVE_ASSIGNMENT_USER` trả 409 khi yêu cầu thêm kho cho tài khoản đã ngừng.
- `GET /users/{id}/warehouse-options` áp dụng cùng kiểm tra tài khoản đích. Tham số gồm `page`, `pageSize`, `sort=name|-name` và `search` theo mã hoặc tên kho. Kết quả chỉ gồm trường nhận diện kho đang hoạt động. Với tài khoản đã ngừng, danh sách lựa chọn rỗng.

## Hợp đồng thông tin kho

- `GET /warehouses` và `GET /warehouses/{id}` chấp nhận `organization.manage` hoặc `inventory.view` theo phạm vi của từng quyền. `All` xem tất cả kho. `Department` chỉ xem kho thuộc phòng ban đang hoạt động của người gọi. `Assigned` chỉ xem kho đang hoạt động được phân công trực tiếp và trả danh sách rỗng khi không có kho phù hợp. Phạm vi áp dụng cho bản ghi và `totalCount`. Truy cập chi tiết ngoài phạm vi trả 404. Thiếu quyền phù hợp trả 403.
- Danh sách hỗ trợ `page`, `pageSize` (mặc định 25, tối đa 100), `search` theo mã hoặc tên, `sort=code|-code|name|-name`, `isActive=true|false`, `departmentId` (GUID) và `warehouseKind=central|departmental`. Bỏ lọc trạng thái hoặc loại kho để lấy mọi giá trị trong phạm vi.
- `POST /warehouses` nhận `code` (50 ký tự), `name` (200 ký tự) và `departmentId`, có thể null cho kho trung tâm. Kho phòng ban mới cần phòng ban đang hoạt động. `PUT /warehouses/{id}` chỉ nhận `code` và `name`. `POST /warehouses/{id}/deactivate` giữ bản ghi. Yêu cầu ghi cần `organization.manage` với phạm vi `All` hoặc `Department` khớp với phòng ban đang hoạt động. Chỉ `All` được tạo hoặc thay đổi kho trung tâm.
- Phản hồi gồm `id`, `code`, `name`, `departmentId`, `departmentName`, `isActive`, `createdAt`, `updatedAt` và `version`. Tạo thành công trả 201 kèm `Location`. Chi tiết và thao tác ghi trả ETag. Sửa và ngừng hoạt động yêu cầu `If-Match`. Hai POST yêu cầu `Idempotency-Key` và kiểm tra quyền hiện tại trước khi trả kết quả đã lưu. Lặp lại thao tác ngừng với khóa mới và phiên bản hiện tại giữ nguyên phiên bản và nhật ký audit.
- Mã trùng trả 409 `DUPLICATE_VALUE`. Xung đột kho đang hoạt động trả 409 `CENTRAL_WAREHOUSE_ALREADY_ACTIVE` hoặc `DEPARTMENT_WAREHOUSE_ALREADY_ACTIVE`. Phòng ban không hợp lệ hoặc đã ngừng trả 400 `INVALID_WAREHOUSE_DEPARTMENT` khi yêu cầu tạo nằm trong phạm vi được cấp.

## Vòng đời contract
Dùng ASP.NET OpenAPI, bảo vệ UI/docs production, sinh Angular client có kiểu và commit hoặc tái sinh bằng công cụ cục bộ với kết quả nhất quán. Test schema, status, header, scope, tương thích ngược. Không lộ hash mật khẩu, token, audit secret hoặc giá vendor cho user thiếu prices.view. Báo cáo v1 export đồng bộ giới hạn 10.000 dòng, vượt thì yêu cầu thu hẹp lọc; chống công thức CSV. Upload theo SECURITY. Đặc tả DTO đầy đủ trong OpenAPI sinh khi triển khai feature; danh sách trên là baseline thiết kế, không khẳng định endpoint đã tồn tại.
