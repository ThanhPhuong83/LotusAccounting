# CLAUDE INSTRUCTIONS

Trước khi sửa code đọc: **docs/LAM_TIEP.md** (bàn giao: quy tắc người dùng, môi trường dev, cách kiểm thử, gotcha, việc tiếp theo),
AGENTS.md, PROJECT_MEMORY.md, TASK_LOG.md, TODO_AI.md, CHANGELOG.md.

Khi xử lý lỗi luồng dữ liệu, xem [bàn giao LD01–LD09](docs/REVIEW_LUONG_DU_LIEU_20261216.md) để lấy tình huống tái hiện, tiêu chí kiểm thử và cập nhật kết quả từng mục.

- Trả lời người dùng bằng tiếng Việt.
- Repo này độc lập với HRM (`D:\Aplication\Lotus-System`) — không sửa repo HRM khi làm ERP.
- Màn hình mới phải có hướng dẫn chuẩn (nút "?") ở `web/src/guides/`; màn có thay đổi thì cập nhật hướng dẫn của màn đó — cùng commit (quy ước docs/HUONG_DAN_MAN_HINH.md, kiểm `node tests/guides-check.mjs`).
- Mỗi tính năng một commit, không push. Không ghi tên phần mềm tham khảo vào repo. Đổi CSDL bằng tệp `Sql/NNN_*.sql` mới.

Sau mỗi thay đổi: tóm tắt, liệt kê file đổi, test đã chạy; cập nhật TASK_LOG.md, CHANGELOG.md
(và TODO_AI.md nếu còn việc, PROJECT_MEMORY.md nếu có quy ước mới, docs/LAM_TIEP.md nếu đổi môi trường / migration kế tiếp).
