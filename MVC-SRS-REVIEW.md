# Đối chiếu MVC và DB với SRS

Ngày kiểm tra: 01/12/2026. Nguồn: toàn bộ `SRS.docx`, mã hiện tại và metadata của
SQL Server đang cấu hình cho dự án. Sau khi người dùng đồng ý, đã sao lưu và áp dụng
migration dọn JWT; bản sao lưu đã được RESTORE VERIFYONLY kiểm tra.

## Ba lỗi MVC đã sửa

- Thông báo lỗi tạo/sửa tài khoản và sản phẩm nằm trong modal đang mở lại.
  CSS hiển thị `.validation-error.field-validation-error` do Razor tạo.
- Sửa tài khoản chỉ chấp nhận hai ô mật khẩu cùng trống hoặc cùng nhập và khớp.
  Dữ liệu tài khoản không được lưu khi cặp mật khẩu sai.
- Sidebar chuẩn hóa `/User`, `/User/Index`, chữ hoa/thường và dấu `/` cuối URL;
  áp dụng tương tự cho Product/Home, vẫn phân biệt xuất kho với xuất hư hỏng.

## Đối chiếu yêu cầu dữ liệu (SRS mục 6)

Trước nâng cấp có 17 bảng; sau nâng cấp còn 16 bảng: 15 bảng nghiệp vụ tương ứng SRS
và bảng quản lý phiên cookie refresh_sessions.
Không thiếu thuộc tính chính trong danh sách dữ liệu của SRS theo lần kiểm tra này.
Đây là đối chiếu cấu trúc, không phải kết luận toàn bộ chức năng đã hoàn thành.

| Bảng | Đối chiếu SRS và quyết định |
| --- | --- |
| `users` | Đủ ID, tên, username, email, password_hash, role, status, last_login_at, created_at, updated_at; giữ toàn bộ. |
| `categories`, `units` | Đủ ID, tên, trạng thái (FR3.1, FR3.6); giữ dù giao diện còn đang phát triển. |
| `products` | Đủ SKU/barcode, tên, FK nhóm/đơn vị, hai giá, tồn tối thiểu, has_expiry, trạng thái (FR3.2–3.7). `created_at` bổ sung có ích cho thời điểm tạo, không liên quan JWT. |
| `suppliers` | Đủ thông tin liên hệ và trạng thái (FR3.5); giữ. |
| `import_orders`, `import_order_details` | Đủ dữ liệu nhập kho, người tạo/duyệt, lý do từ chối và NSX/HSD trên dòng nhập (FR6, BR-14); giữ. |
| `export_orders`, `export_order_details` | Đủ loại phiếu, destination, người tạo/duyệt, lý do và đơn giá thực tế (FR7, BR-16); giữ. |
| `inventory` | Tổng tồn theo sản phẩm và thời gian cập nhật (FR9, BR-18); giữ. |
| `stock_movements` | Đủ lịch sử tăng/giảm và tồn trước/sau (BR-13). `reference_type` bổ sung phân biệt loại phiếu mà `reference_id` trỏ tới; cần cho truy vết, không phải cột JWT. |
| `stock_takes`, `stock_take_details` | Đủ phiếu kiểm kê, tồn hệ thống/thực tế/chênh lệch (FR10); giữ. |
| `audit_logs`, `status_history` | Đủ lịch sử thao tác và trạng thái (NFR-05, FR5.7, BR-17); giữ, không xóa lịch sử. |

Không có bảng Customer/Store, Batch/Lot hay bảng đa kho trong schema kiểm tra;
phù hợp phạm vi giai đoạn 1. Tám SQL view báo cáo/cảnh báo là dữ liệu tổng hợp,
không phải tám bảng nghiệp vụ thừa. Các procedure/trigger hiện có phục vụ nghiệp vụ
và ràng buộc dữ liệu; việc bỏ REST API không phải lý do để xóa chúng.

## Phần JWT cũ đã dọn theo sự đồng ý của người dùng

| Đối tượng | Bằng chứng | Tác động dự kiến |
| --- | --- | --- |
| `dbo.revoked_tokens` | Rỗng ở thời điểm nâng cấp; mã ứng dụng không dùng và không có dependency từ đối tượng DB khác. | Đã xóa bảng cùng PK/index và FK nội bộ. Script từ chối xóa nếu bảng có dữ liệu. |
| `dbo.refresh_sessions.token_hash` và `uq_refresh_sessions_token_hash` | Hash cũ không còn dùng để xác thực. | Đã xóa cột/UNIQUE; đã bỏ thuộc tính, mapping và phần sinh hash giả trong code. Giữ bản ghi phiên, ID và FK người dùng. |

`refresh_sessions` hiện có 14 dòng theo metadata lúc kiểm tra. **Giữ bảng này**:
`id`, `user_id`, `expires_at`, `created_at`, `revoked_at` hỗ trợ phiên cookie,
hết hạn, đăng xuất, khóa tài khoản và reset mật khẩu (FR1.1, FR1.2, FR1.5, FR2.3).
Tên bảng cũ không có nghĩa ứng dụng vẫn phát refresh token.

Phần nâng cấp đã được gộp vào file duy nhất `warehouse_db_sqlserver.sql`, có thể chạy lại.
Đã thử hai lần trên DB khôi phục từ backup trước khi áp dụng cho warehouse_db.
Fingerprint dữ liệu của 15 bảng nghiệp vụ và các cột phiên được giữ lại khớp trước/sau;
14 phiên được giữ nguyên. Hướng dẫn đồng đội và khôi phục nằm trong DATABASE.md.
Bản sao lưu cục bộ trước nâng cấp: warehouse_db_before_mvc_20261201_f6137927cb.bak,
nằm trong thư mục Backup mặc định của SQL Server instance trên máy tác giả.

File này tự tạo schema nếu DB chưa có hoặc còn trống: 16 bảng, 8 view, 16 procedure,
15 trigger, 1 scalar function và 1 table type phục vụ nghiệp vụ. Không có dữ liệu/SQL login.
Đã chạy trên DB trống và so sánh cấu trúc cột với DB đã nâng cấp.
Công cụ DbSetup kiểm tra đủ 24 bảng/view mà EF ánh xạ; luồng tạo Admin, login,
trang MVC được bảo vệ và logout đã được thử trên DB mới.
Schema mới khớp 21 FK, 40 CHECK, 25 DEFAULT, 54 index và 1 table type với DB nâng cấp.
DB đã có dữ liệu chỉ chạy nhánh nâng cấp; nhánh tạo schema được bỏ qua.

## Các mục để đợt tiếp theo

Theo lựa chọn của người dùng, đợt này không triển khai thêm công nghệ.

- Cookie đăng nhập + kiểm tra role + chống CSRF hiện có; không cần đưa JWT/API trở lại.
- Kiến trúc ba lớp hiện tại chưa đủ để tuyên bố đã áp dụng Clean Architecture.
- SRS FR8.4, FR11.6 và UC-10 yêu cầu Excel/PDF: chọn Excel hoặc PDF cho phần export;
  CSV đơn thuần chưa đáp ứng tài liệu hiện tại.
- Bộ kiểm tra .NET hiện chạy HTTP/MVC với repository giả, chủ yếu là integration test;
  chưa thay thế bộ Unit Test nghiệp vụ độc lập.
- FR1.5 yêu cầu thời gian không hoạt động có cấu hình: hiện Lifetime 7 ngày và
  RenewInterval 15 phút được cố định trong LoginSessionService; cần cấu hình hóa sau.
- NFR-05 yêu cầu audit nghiệp vụ; phần đăng nhập/tài khoản đã ghi audit, các nghiệp vụ
  chưa hoàn thành vẫn phải bổ sung khi triển khai. NFR-06 về backup cần kiểm tra ở môi trường vận hành.

Không thể kết luận một bảng/cột nghiệp vụ thừa chỉ vì màn hình của nó chưa hoàn thành.
