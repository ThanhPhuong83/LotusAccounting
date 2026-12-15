# Quy ước soạn hướng dẫn theo màn hình (nút "?")

Hướng dẫn chuẩn nằm ở `web/src/guides/<tiền tố mã màn>.ts` (vd `cash.ts` cho mọi màn `cash/...`), xuất `default` là `Record<mã màn, chữ>`.
Tệp chỉ tải khi người dùng mở màn thuộc phân hệ đó. Quản trị có thể soạn bản riêng (bảng `screen_guides`) — bản riêng thay bản chuẩn.
Kiểm tra: `node tests/guides-check.mjs` (mã màn có thật, liên kết [[...]] trỏ màn có thật, đủ mục bắt buộc, không ghi tên phần mềm tham khảo).

## Cú pháp (chữ thuần, không HTML)
- `# Tiêu đề mục`
- `- gạch đầu dòng`
- `1. bước đánh số` (số bất kỳ, hiển thị tự đánh lại)
- `! lưu ý` — ô nền vàng (điều dễ sai, ràng buộc pháp lý, việc không đảo ngược được)
- `[[cash/receipts]]` hoặc `[[cash/receipts|chữ khác]]` — liên kết mở màn
- Dòng trống tách đoạn.

## Khung nội dung (theo thứ tự; bỏ mục không áp dụng)
1. `# Màn này dùng để làm gì` — 2–4 câu: nghiệp vụ gì, ai dùng, kết quả ghi vào đâu (sổ / tài khoản / báo cáo nào).
2. `# Trước khi bắt đầu` — danh mục / thiết lập / quyền cần có, kèm liên kết màn tương ứng.
3. `# Các bước thực hiện` — bước đánh số theo đúng nút / ô trên màn (gọi đúng tên hiển thị). Nhiều thao tác thì chia mục con: `# Thêm mới`, `# Sửa, xoá`, `# In, xuất`…
4. `# Các ô / cột chính` — chỉ những ô cần giải thích (ý nghĩa, bắt buộc hay không, giá trị mặc định, ảnh hưởng hạch toán).
5. `# Phần mềm tự kiểm tra` — các ràng buộc thật trong mã (khoá sổ, trùng số, thiếu đối tượng, vượt hạn mức, phê duyệt…) để người dùng hiểu thông báo lỗi.
6. `# Lưu ý` — dùng `! ` cho điều quan trọng; mẹo dùng nhanh (phím tắt, lọc, xuất Excel).
7. `# Liên quan` — các màn trước / sau trong quy trình, sổ / báo cáo xem kết quả.

## Nguyên tắc
- **Đúng với phần mềm**: chỉ mô tả điều có trong mã (màn web + API). Không đoán; không chắc thì bỏ.
- Căn cứ pháp lý (Thông tư, Nghị định, mẫu số) chỉ ghi khi màn / mã đã dùng (tên mẫu, ghi chú trong mã, `legal_documents`); ghi số hiệu chung, không trích dẫn điều khoản nếu không chắc.
- Viết cho kế toán viên: câu ngắn, động từ đầu câu ("Bấm…", "Chọn…"), gọi đúng tên nút / ô trên màn, số tài khoản theo hệ thống tài khoản đang dùng.
- Không ghi tên phần mềm tham khảo / nhà cung cấp khác. Không ghi chi tiết kỹ thuật (API, bảng CSDL).
- Độ dài: màn nghiệp vụ 250–600 chữ; màn sổ / báo cáo đơn giản 120–300 chữ.
