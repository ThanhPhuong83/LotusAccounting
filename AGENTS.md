# SCARLET SAILS ERP — QUY TẮC CHO AI AGENT

- Đọc PROJECT_MEMORY.md, TASK_LOG.md, TODO_AI.md, CHANGELOG.md trước khi làm.
- Thay đổi nhỏ, an toàn; không xoá nghiệp vụ đang có mà không giải thích.
- Không viết cứng bí mật production (chuỗi kết nối, Jwt:Key) vào repo.
- Không ghi tên phần mềm/đơn vị bên ngoài dùng làm tham khảo vào repo; mô tả trung lập.
- Thay đổi CSDL: thêm tệp migration mới `Sql/NNN_ten.sql`, KHÔNG sửa tệp đã chạy.
- Sau khi sửa: `dotnet test tests/ScarletSails.Erp.Tests` và `cd web && npx tsc -b`.
