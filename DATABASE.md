# Database dùng chung cho nhóm

Schema ngày 01/12/2026 dành cho code ASP.NET Core MVC hiện tại, .NET 8 và SQL Server 2022.
Dùng cookie đăng nhập; bảng refresh_sessions chỉ có id, user_id, expires_at, created_at, revoked_at.

## Một file SQL dùng cho tất cả thành viên

Chỉ giữ **warehouse_db_sqlserver.sql** tại thư mục chứa WarehouseManagement.sln.

- Chưa có warehouse_db: tạo DB và schema đầy đủ.
- Có DB trống: tạo schema đầy đủ.
- Có DB cũ đã có schema gốc: nâng cấp phiên cookie, giữ dữ liệu nghiệp vụ.
- DB đã cập nhật: chạy lại an toàn, không tạo lại bảng và không ghi đè dữ liệu.

## Cách chạy

1. Dừng ứng dụng đang kết nối DB. Sao lưu bằng SSMS: Tasks → Back Up.
2. Lấy code và script của cùng đợt cập nhật này.
3. Kết nối đúng SQL Server. Trong SSMS bật **Query → SQLCMD Mode**, rồi chạy
   warehouse_db_sqlserver.sql, hoặc dùng:

```powershell
sqlcmd -S . -E -b -i warehouse_db_sqlserver.sql
```

Script xóa revoked_tokens khi bảng còn rỗng và bỏ token_hash/UNIQUE trong refresh_sessions.
Nếu chưa có bảng phiên nhưng đã có schema gốc, script tạo bảng phiên theo MVC.
Tạo schema và nâng cấp nằm trong transaction; lỗi sẽ rollback các thay đổi schema.
DB mới được tạo trước transaction; nếu khởi tạo lỗi thì DB trống có thể được chạy lại.
Nếu revoked_tokens có dữ liệu hoặc xuất hiện dependency mới, script dừng để kiểm tra;
không tự xóa thêm dữ liệu hay đối tượng ngoài phạm vi trên.

SQLCMD Mode giúp dừng toàn bộ script ngay khi có lỗi. Script không DROP DATABASE
hoặc xóa dữ liệu nghiệp vụ để tạo lại. DB khởi tạo dở có đối tượng nhưng chưa có bảng users
sẽ bị từ chối để tránh trộn nhầm schema.
Thay `.` bằng tên instance thực tế, chẳng hạn `.\SQLEXPRESS`.
Ví dụ dùng Windows Authentication; nếu dùng SQL Authentication, kết nối qua SSMS hoặc
cấu hình thông tin xác thực riêng trên máy, không thêm mật khẩu vào file script/Git.

Nhánh tạo mới gồm 16 bảng, 8 view, 16 procedure, 15 trigger, 1 scalar function và 1 table type,
kèm PK, FK, UNIQUE, CHECK, DEFAULT, index và computed column hiện có.
Không kèm bản ghi, session ID, mật khẩu/hash tài khoản, SQL login hoặc đường dẫn dữ liệu của máy tác giả.
Các danh mục và nghiệp vụ sẽ được nhập bằng chức năng tương ứng khi nhóm triển khai.

## Cấu hình và tài khoản đầu tiên

Tại thư mục solution, đặt ConnectionStrings:WarehouseDb bằng User Secrets theo README.md.
Mỗi thành viên sử dụng thông tin kết nối riêng; không ghi mật khẩu vào appsettings.json.

```powershell
dotnet run --project tools/WarehouseManagement.DbSetup -- verify
dotnet run --project tools/WarehouseManagement.DbSetup -- init-admin
```

verify chỉ đọc để kiểm tra toàn bộ cột của 24 bảng/view mà EF đang ánh xạ.
init-admin hỏi username, email, họ tên, mật khẩu và xác nhận mật khẩu. Mật khẩu được ẩn
khi nhập tại terminal và hash bằng PasswordHasher giống ứng dụng. Công cụ chỉ hoạt động
khi chưa có người dùng; không ghi đè tài khoản và không reset mật khẩu trên DB đã dùng.
Sau đó chạy ứng dụng và đăng nhập tại /Auth/Login để tạo các tài khoản còn lại bằng trang quản trị.

## Kiểm tra và sao lưu

Đợt cập nhật đã được kiểm tra bằng cách khôi phục backup vào DB riêng, chạy nâng cấp hai lần,
so sánh dữ liệu trước/sau, tạo DB trống và kiểm tra login/logout MVC với SQL Server thật.
Dữ liệu 15 bảng nghiệp vụ cùng 14 phiên trên máy tác giả được giữ nguyên khi nâng cấp.
Các DB kiểm tra được tách khỏi warehouse_db.

Xóa cột hash JWT là thay đổi không thể phục hồi giá trị cũ bằng cách thêm lại cột.
Nếu cần quay lại code JWT trước đây, dùng bản sao lưu trước nâng cấp và code tương ứng.
File backup cục bộ chứa dữ liệu nên không đưa vào Git/Graphify hoặc bộ script chia sẻ này.

## Xuất lại snapshot khi schema thay đổi

Chỉ người duy trì DB cần SSMS 21/SMO. Chạy công cụ bằng Windows PowerShell 5.1:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File scripts/Export-DatabaseSchema.ps1
```

Công cụ đọc kết nối từ cấu hình cục bộ, xuất schema vào warehouse_db_sqlserver.sql và
giữ lại đoạn nâng cấp giữa hai marker WMS_UPGRADE_BEGIN/WMS_UPGRADE_END trong chính file đó;
không xuất dữ liệu hoặc SQL login. Có thể truyền -SmoDirectory nếu SMO nằm ở vị trí khác.
Sau mỗi lần đổi schema, bổ sung bước nâng cấp vào đoạn marker này để các thành viên đã có DB
nâng cấp được. Nhánh tạo mới chỉ chạy với DB mới hoặc trống.
