/** Hướng dẫn chuẩn — phân hệ Phân tích tài chính (analysis/...). Các màn ở đây dùng chung màn với phân hệ khác; hướng dẫn đầy đủ ở màn gốc. Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['analysis/ratios'] = `# Màn này dùng để làm gì
Tính các chỉ số phân tích tài chính từ Bảng cân đối kế toán (B01) và Báo cáo kết quả hoạt động kinh doanh (B02). Các nhóm chỉ số gồm cơ cấu tài chính, khả năng thanh toán, hiệu quả hoạt động, khả năng sinh lời. Màn so kỳ này với kỳ trước và với tiêu chuẩn của đơn vị. Đây là cùng màn với [[gl/ratios]] ở phân hệ Tổng hợp (xem hướng dẫn đầy đủ ở đó).

# Trước khi bắt đầu
- Số liệu kỳ xem và kỳ so sánh đã ghi sổ đủ, đã thực hiện cuối kỳ — chỉ số lấy từ [[gl/fs-b01]] và [[gl/fs-b02]].

# Các bước thực hiện
1. Chọn kỳ (Kỳ nhanh hoặc Từ ngày, Đến ngày).
2. Chọn So với kỳ liền trước hoặc So với cùng kỳ năm trước. Bấm Xem.
3. Đọc cột Kỳ trước, Kỳ này, +/−, Tiêu chuẩn, Cách tính; di chuột lên dòng để xem giải thích chỉ số.
4. Quản trị bấm Tiêu chuẩn để sửa ngưỡng đánh giá của đơn vị.

# Lưu ý
- Chỉ số ngoài tiêu chuẩn tô đỏ; mũi tên xanh là tốt lên, đỏ là xấu đi.
- Bình quân = (đầu kỳ + cuối kỳ) / 2; mẫu số bằng 0 thì không tính.

# Liên quan
- [[analysis/report]], [[analysis/mgmt-reports]].`;

g['analysis/revenue'] = `# Màn này dùng để làm gì
Tổng quan bán hàng trên một trang:
- doanh thu thuần, lãi gộp trong kỳ;
- công nợ phải thu, nợ quá hạn;
- doanh thu 12 tháng;
- khách hàng và mặt hàng bán nhiều nhất;
- công nợ theo tuổi nợ.

Đây là cùng màn với [[sales/charts]] ở phân hệ Bán hàng (xem hướng dẫn đầy đủ ở đó).

# Các bước thực hiện
1. Chọn kỳ (mặc định từ đầu năm đến hôm nay); số liệu tự tải khi đổi ngày, bấm Tải lại để lấy số mới nhất.
2. Bấm vào ô số liệu để mở sổ chi tiết: doanh thu, lãi gộp mở [[sales/register]]; phải thu mở [[ar/balances]]; quá hạn mở [[ar/aging]].
3. Mỗi biểu đồ có nút chuyển sang dạng bảng để xem số chính xác.

# Lưu ý
- Chỉ tính hoá đơn bán, hàng bán bị trả lại và giảm giá hàng bán đã ghi sổ, theo ngày hạch toán.
- Lãi gộp chỉ đúng khi đã tính giá xuất kho: [[inventory/recalc-cost]].

# Liên quan
- [[sales/sales-analysis]], [[report/bi]].`;

g['analysis/report'] = `# Màn này dùng để làm gì
Nhờ trợ lý AI đọc số liệu của kỳ rồi viết bản nhận xét tình hình tài chính bằng tiếng Việt cho giám đốc. Số liệu gồm kết quả kinh doanh, bảng cân đối, tiền, công nợ và chứng từ bất thường. Đây là cùng màn với [[ai/insights]].

# Trước khi bắt đầu
- Cần quyền "Nhận xét tình hình tài chính" của AI.
- Quản trị đã cấu hình nhà cung cấp AI và bật chức năng AI ở [[ai/admin]]. Nếu chưa, màn báo đỏ và chỉ xem được số liệu.
- Số liệu kỳ đã ghi sổ đủ, đã thực hiện cuối kỳ.

# Các bước thực hiện
1. Chọn kỳ (Kỳ nhanh hoặc Từ ngày, Đến ngày).
2. Bấm Xem: trợ lý đọc số liệu và viết nhận xét (mất vài chục giây).
3. Bấm "Xem số liệu gửi AI" để xem đúng phần số liệu tổng hợp đã gửi đi.
4. Bấm Chép để chép bản nhận xét, dán vào báo cáo.

# Các ô / cột chính
- Cuối bản nhận xét ghi mô hình AI đã viết và số token đọc / viết (tính vào hạn mức AI của bạn).

# Lưu ý
! Nhận xét do AI soạn từ sổ sách — kiểm tra lại số liệu và nhận định trước khi gửi.
- Số liệu gửi đi được che thông tin nhận diện theo cài đặt Bảo vệ dữ liệu ở [[ai/admin]].

# Liên quan
- [[analysis/ratios]], [[ai/anomalies]].`;

g['analysis/mgmt-reports'] = `# Màn này dùng để làm gì
Báo cáo quản trị do đơn vị tự thiết kế. Mỗi dòng là một chỉ tiêu, có công thức lấy số từ sổ cái (phát sinh, số dư theo tài khoản, lọc vụ việc, đối tượng) hoặc từ hoá đơn bán (doanh số, giá vốn, số lượng). Xem được theo một kỳ, so sánh kỳ trước, từng tháng, từng quý hoặc theo vụ việc. Đây là cùng màn với [[gl/mgmt-reports]] — cú pháp công thức và các giới hạn xem ở hướng dẫn đó.

# Trước khi bắt đầu
- Quyền: xem báo cáo để chạy; sửa danh mục để tạo, thiết kế, sao chép, xoá báo cáo.

# Các bước thực hiện
1. Nhanh nhất: bấm "Từ mẫu có sẵn" và chọn Tạo ở một mẫu (kết quả kinh doanh quản trị, tiền và công nợ, kết quả theo vụ việc, doanh số và lãi gộp theo hàng hoá).
2. Hoặc bấm Báo cáo mới / Sao chép, nhập từng dòng: Mã, Chỉ tiêu, Công thức, Cấp, Đậm, Kiểu. Bấm "Kiểm tra công thức" trước khi Lưu.
3. Xem: chọn báo cáo, kỳ, Cách xem, Đơn vị tính rồi bấm Xem.

# Lưu ý
- Số phát sinh đã loại bút toán kết chuyển cuối kỳ; số dư gồm số dư đầu kỳ.

# Liên quan
- [[report/custom]] (báo cáo tự thiết kế dựa trên báo cáo phân tích), [[analysis/ratios]].`;

export default g;
