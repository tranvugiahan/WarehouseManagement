# WarehouseManagement

## Cấu trúc

- Đây là một project ASP.NET Core MVC trên .NET 8. Giữ cấu trúc ba lớp đã mô tả trong README.md.
- Razor View gửi form GET/POST đến MVC controller, controller trả View hoặc redirect. Không thêm REST API/Fetch API cho giao diện. Giữ controller mỏng, chuyển nghiệp vụ vào `Services`.
- `WarehouseManagement/AppData/Repositories` xử lý truy vấn và lưu trữ dữ liệu. `WarehouseManagement/Models` chứa entity, DTO và ViewModel; request DTO đặt trong `Models/Requests`.
- Đặt file mới gần chức năng liên quan. Chỉ thêm thư mục hoặc tầng trừu tượng khi có nhu cầu thực tế.

## Style và đặt tên

- Theo quy ước C#/.NET và style hiện có: `PascalCase` cho namespace, kiểu, phương thức, thuộc tính và tên file C#; `camelCase` cho biến cục bộ và tham số. Tên file trùng kiểu chính khi có một kiểu chính.
- Tên thể hiện vai trò rõ ràng, nhất quán với các controller, service, repository và request DTO đã có. Dùng formatter của .NET hoặc cấu hình formatter của repo nếu có.
- Sau khi sửa mã, chạy kiểm tra phù hợp với phạm vi thay đổi; tối thiểu thử `dotnet build WarehouseManagement.sln` khi môi trường cho phép. Báo rõ nếu chưa thể kiểm tra.

## Dữ liệu và Graphify

- Không ghi thông tin kết nối có mật khẩu vào `appsettings.json`; dùng User Secrets hoặc biến môi trường theo README.md.
- Có thể dùng database chính để kiểm thử trong phạm vi người dùng yêu cầu. Ưu tiên dữ liệu thử tách biệt và giao dịch có rollback; tránh làm thay đổi dữ liệu nghiệp vụ hiện có và nêu rõ tác động còn lại nếu có.
- Trước khi thêm, sửa hoặc xóa cấu trúc database hay các đối tượng quan trọng như bảng, cột, trigger, procedure, phải trình bày chính xác thay đổi, tác động và hỏi người dùng. Không tự ý chạy migration hoặc script thay đổi schema.
- Graph hiện ở `graphify-out/graph.json`. Sau mỗi đợt sửa mã, chạy `graphify update .` từ thư mục chứa solution; báo nếu cập nhật thất bại.
