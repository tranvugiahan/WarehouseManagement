# WarehouseManagement

Ứng dụng quản lý kho bằng ASP.NET Core MVC trên .NET 8, dùng Razor View và cookie đăng nhập.
Giao diện gửi form GET/POST đến MVC Controller; không dùng REST API, Swagger, JWT hay Fetch API.

## Chạy ứng dụng

Cần .NET SDK 8 và SQL Server đã có schema của dự án. Chạy tại thư mục chứa solution:

```powershell
dotnet restore WarehouseManagement.sln
dotnet build WarehouseManagement.sln --no-restore
dotnet run --project WarehouseManagement --launch-profile http
```

Mở http://localhost:8080/Auth/Login. Profile HTTPS dùng https://localhost:8443.
Ứng dụng không còn yêu cầu cấu hình Jwt:Key. Cookie cũ từ phiên bản JWT cần đăng nhập lại.

Cấu hình kết nối bằng User Secrets hoặc biến môi trường, không ghi mật khẩu vào appsettings.json:

```powershell
dotnet user-secrets set "ConnectionStrings:WarehouseDb" "Server=.;Database=warehouse_db;Integrated Security=True;Encrypt=True;TrustServerCertificate=True" --project WarehouseManagement
```

Nếu dùng SQL Authentication, cấu hình tài khoản trên máy cá nhân bằng User Secrets.
Không đưa mật khẩu, hash mật khẩu, khóa bí mật hoặc thông tin đăng nhập vào Git.
Không tự chạy migration, script thay đổi schema hoặc seed dữ liệu trên DB đang dùng.

## Cấu trúc ba lớp

| Lớp | Vị trí | Trách nhiệm |
| --- | --- | --- |
| Giao diện / HTTP | Controllers, Views, wwwroot | Nhận form, hiển thị HTML, trả View hoặc redirect |
| Nghiệp vụ | Services | Validation nghiệp vụ, xác thực, điều phối giao dịch |
| Dữ liệu | AppData/Repositories, Models/WarehouseDbContext.cs | Truy vấn và lưu SQL Server qua EF Core |

```text
Razor View → MVC Controller → Service → Repository → SQL Server
```

Models chứa entity, request và ViewModel. Mỗi trang danh sách dùng ViewModel riêng để chứa danh sách,
dữ liệu form và modal cần mở lại nếu validation thất bại. JavaScript chỉ mở/đóng modal, điền form và lọc bảng.
Dữ liệu từ DB được Razor mã hóa HTML trước khi hiển thị.

## Các luồng đã nối dữ liệu

| Chức năng | GET | POST |
| --- | --- | --- |
| Đăng nhập | /Auth/Login | /Auth/Login |
| Đăng xuất | — | /Auth/Logout |
| Danh sách tài khoản | /User/Index | — |
| Tạo / sửa tài khoản | — | /User/Create, /User/Update |
| Gán vai trò | — | /User/AssignRole |
| Vô hiệu hóa / kích hoạt | — | /User/Deactivate, /User/Activate |
| Đổi mật khẩu | /Account/Profile | /Account/ChangePassword |
| Sản phẩm | /Product/Index | /Product/Create, /Product/Update, /Product/Deactivate |

Tài khoản quản trị có role ADMIN mới được quản lý user.
Sản phẩm chỉ dành cho ADMIN/MANAGER. Server kiểm tra quyền trên mỗi request.
Mọi thao tác ghi dùng POST và ValidateAntiForgeryToken.
Lưu thành công dùng Post/Redirect/Get: chuyển về GET danh sách để đọc lại DB.
Nếu validation lỗi, trả lại View, giữ dữ liệu không nhạy cảm và mở lại đúng modal; không điền lại mật khẩu.

Form user có tên Create.Username, Edit.FullName, AssignRole.Role... và Controller nhận đúng prefix tương ứng.
Gán vai trò chỉ gửi ID và role; các thông tin họ tên/email được giữ nguyên trong DB.
Không được tự vô hiệu hóa tài khoản đang đăng nhập, tự thay vai trò hoặc tự reset mật khẩu qua màn quản trị.
Mật khẩu tạo/đổi/reset có 6–128 ký tự, không toàn khoảng trắng, lưu bằng PasswordHasher.
Đổi mật khẩu và reset qua form sửa tài khoản có kiểm tra xác nhận.

Category/Unit, Supplier và các nghiệp vụ chưa hoàn thành vẫn giữ giao diện mẫu;
chưa triển khai thêm thao tác lưu cho các màn hình này. Các service/repository liên quan được giữ để phát triển tiếp.
Các route /api/* và /swagger đã được loại bỏ.

## Luồng đăng nhập và phiên

1. Login.cshtml POST username/email và password đến AuthController.Login.
2. AuthService.LoginAsync gọi UserStore.FindAsync đọc bảng users.
3. Service kiểm tra ACTIVE, role hợp lệ và VerifyHashedPassword.
4. LoginSessionService tạo phiên; UserStore.RecordLoginAsync cập nhật last_login_at và audit_logs.
   Các thao tác ghi nằm trong cùng transaction.
5. AuthController tạo Claims (ID, họ tên, role, sid, renew_after), gọi SignInAsync để tạo MvcCookie,
   rồi chuyển về Home.
6. MvcCookieEvents kiểm tra phiên, trạng thái tài khoản và role trong DB ở mỗi request.
   Phiên có hạn 7 ngày; khi đến mốc gia hạn 15 phút, server gia hạn phiên và cookie.
7. LogoutService gọi LoginSessionStore.RevokeAsync để thu hồi phiên, ghi audit log và xóa cookie.

Gia hạn dùng session ID ổn định thay vì xoay refresh token, nên các request đồng thời không tranh token.
Mốc gia hạn được đọc bằng DateTimeOffset và so sánh UTC; không có cache refresh trong tiến trình.
Khi triển khai nhiều máy chủ, cần dùng chung khóa ASP.NET Core Data Protection cho cookie.

Phiên cookie dùng bảng refresh_sessions với 5 cột: id, user_id, expires_at, created_at, revoked_at.
Đã bỏ cột token_hash, UNIQUE tương ứng và bảng revoked_tokens; code không còn ghi hash giả.
Ứng dụng không phát hoặc nhận access/refresh token.

## Đồng bộ database cho thành viên nhóm

Xem hướng dẫn đầy đủ trong [DATABASE.md](DATABASE.md). Cấu hình sao lưu định kỳ và quy trình kiểm tra khôi phục phi sản xuất nằm trong [docs/DATABASE_BACKUP.md](docs/DATABASE_BACKUP.md).

Mọi thành viên chỉ chạy **warehouse_db_sqlserver.sql**. Script tự nhận diện:

- Chưa có DB hoặc DB trống: tạo schema đầy đủ, sau đó tạo Admin đầu tiên bằng DbSetup.
- Đã có DB cũ: nâng cấp phần phiên đăng nhập MVC và giữ dữ liệu nghiệp vụ.
- DB đã cập nhật: chạy lại an toàn.

Trước khi chạy trên DB đang dùng, dừng app, sao lưu DB và lấy code mới.
Script chứa cấu trúc bảng, khóa, type, view, procedure, trigger và phần nâng cấp;
không chứa dữ liệu tài khoản, mật khẩu hoặc SQL login.
Trong SSMS, bật Query → SQLCMD Mode khi chạy script.

Sau khi cấu hình kết nối bằng User Secrets hoặc biến môi trường:

```powershell
dotnet run --project tools/WarehouseManagement.DbSetup -- verify
# Chỉ chạy lệnh dưới trên DB mới chưa có người dùng; nhập mật khẩu khi được hỏi.
dotnet run --project tools/WarehouseManagement.DbSetup -- init-admin
```

verify chỉ đọc và kiểm tra mapping EF. init-admin chỉ tạo Admin đầu tiên nếu bảng users còn rỗng;
không đặt lại mật khẩu hoặc ghi đè tài khoản đã có.

Các hash tài khoản mẫu phải tương thích PasswordHasher<User>; placeholder trong schema không phải mật khẩu sử dụng được.
Không dùng tài khoản SQL Server làm tài khoản đăng nhập web.

## Kiểm tra

```powershell
dotnet build WarehouseManagement.sln
dotnet run --project tests/WarehouseManagement.Checks/WarehouseManagement.Checks.csproj
node --test tests/sidebar.test.cjs
node --check WarehouseManagement/wwwroot/js/user-management.js
node --check WarehouseManagement/wwwroot/js/product-management.js
```

Bộ kiểm tra .NET chạy controller, Razor, form binding, cookie và antiforgery thật trên localhost,
với repository giả và giao dịch giả trong bộ nhớ; không đọc/ghi SQL Server.
Bao phủ login, quyền Admin, tạo/sửa/gán vai trò/kích hoạt/vô hiệu hóa user, xác nhận mật khẩu,
render form sản phẩm và gia hạn phiên đồng thời.

Kết quả đối chiếu SRS/schema và đợt dọn phần JWT cũ nằm trong MVC-SRS-REVIEW.md.
File SQL duy nhất được kiểm tra cả tạo mới, nâng cấp từ DB cũ và chạy lại.
Kiểm tra tích hợp SQL/MVC trên DB thử nằm trong tests/db-mvc.check.ps1; chỉ dùng DB thử riêng
có tên warehouse_mvc_fresh/verify theo ràng buộc trong script, không chạy vào DB nghiệp vụ.

Kiểm tra HTTP không dùng DB thật: chạy ứng dụng tại localhost:5187 với kết nối SQL giả,
sau đó chạy node --test tests/mvc-http.test.cjs.
Bộ kiểm tra này chỉ gọi trang login, validation đầu vào, redirect khi chưa đăng nhập và route đã xóa.
Muốn thử đăng nhập hợp lệ hoặc lưu dữ liệu với SQL Server thật, phải dùng DB thử được chủ DB cho phép.

Sau mỗi đợt sửa mã, chạy graphify update . từ thư mục solution.
Không đưa khóa bí mật hoặc thông tin kết nối có mật khẩu vào Graphify.
