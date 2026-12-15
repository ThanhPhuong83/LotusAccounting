/** Hướng dẫn chuẩn — phân hệ Báo cáo (report/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['report/center'] = `# Màn này dùng để làm gì
Mọi báo cáo bạn được xem ở một chỗ: tìm theo tên hoặc số hiệu mẫu, nhóm theo phân hệ, ghim yêu thích, xem các báo cáo dùng gần đây và các bộ lọc đã lưu. Bấm tên báo cáo để mở màn báo cáo, giữ đúng mẫu biểu theo quy định.

# Trước khi bắt đầu
- Chỉ hiện báo cáo bạn được xem. Báo cáo bị quản trị tắt hoặc chưa cấp cho vai trò của bạn sẽ không hiện (quản trị cấu hình ở [[report/settings]]).

# Các bước thực hiện
1. Gõ vào ô tìm: tên báo cáo, số hiệu mẫu (S38, B01…) hoặc từ khoá.
2. Hoặc chọn thẻ Tất cả, ★ Yêu thích, Dùng gần đây; lọc theo phân hệ ở ô chọn bên phải.
3. Bấm ☆ cạnh báo cáo để ghim vào Yêu thích; bấm lại để bỏ.
4. Lưu bộ lọc hay dùng: ở màn báo cáo, bấm "Mẫu" → "Lưu mẫu hiện tại". Bộ lọc hiện ở mục "Bộ lọc đã lưu" của Trang đầu; bấm để mở báo cáo với đúng điều kiện đó, bấm × để xoá.
5. Ở mục "Nhóm báo cáo", bấm một phân hệ để xem các báo cáo của phân hệ đó.

# Các ô / cột chính
- Trang đầu: Bộ lọc đã lưu, Yêu thích, Dùng gần đây (10 báo cáo mở gần nhất), Nhóm báo cáo.
- Nhãn trên từng báo cáo:
  - Bảo mật: báo cáo về lương.
  - Chỉ xem: không được xuất Excel / PDF / in.
  - Đã tắt: chỉ quản trị còn thấy.
- Góc phải ghi tổng số báo cáo bạn được xem.

# Lưu ý
- Yêu thích, dùng gần đây và bộ lọc đã lưu là của riêng từng người.

# Liên quan
- [[report/custom]], [[report/bi]].`;

g['report/custom'] = `# Màn này dùng để làm gì
Tự thiết kế báo cáo mới dựa trên các báo cáo phân tích có sẵn (doanh số, mua hàng, nhập xuất kho, chi phí, thu chi, công nợ…): chọn cách cộng nhóm, sắp xếp, so sánh kỳ, điều kiện lọc cố định, thêm cột tự tính và chọn cột hiện.

# Trước khi bắt đầu
- Xem báo cáo cần quyền xem báo cáo. Thiết kế, sửa, nhân bản, xoá cần quyền thiết kế báo cáo.
- Quyền xem / xuất số liệu theo báo cáo nguồn: không xem được báo cáo nguồn thì không xem được báo cáo tự thiết kế dựa trên nó.

# Các bước thực hiện
1. Bấm "Thiết kế mới".
2. Chọn Nguồn số liệu (một báo cáo phân tích), ghi Tên báo cáo, Mô tả.
3. Cách trình bày:
   - Cộng nhóm (cấp 1, cấp 2 nếu cần), Hiện dòng chi tiết, Dòng tổng cộng.
   - Gồm chứng từ chưa ghi sổ (nếu nguồn có tuỳ chọn này).
   - Sắp xếp theo một chỉ tiêu, Giảm dần, "Chỉ lấy N nhóm đầu".
   - So sánh với Kỳ trước hoặc Cùng kỳ năm trước theo một chỉ tiêu.
4. Điều kiện lọc cố định: chọn sẵn giá trị lọc. Người xem vẫn đổi được khi chạy.
5. Cột tự tính (tối đa 10): ghi tên cột, chọn kiểu (Tiền, Số lượng, Đơn giá, Tỷ lệ %), ghi công thức bằng mã chỉ tiêu, ví dụ profit / revenue * 100.
6. Cột hiện: chọn và sắp thứ tự cột; không chọn là hiện mọi cột.
7. Vai trò được xem: không chọn là mọi người xem được báo cáo nguồn đều xem được. Lưu.
8. Bấm tên báo cáo ở danh sách để chạy; "Sửa thiết kế" để quay lại sửa; biểu tượng nhân bản để lập bản sao.

# Các ô / cột chính
- Danh sách: Tên báo cáo (nhãn Tắt / giới hạn vai trò), Nguồn số liệu, Mô tả, Người lập, Cập nhật.
- Công thức: dùng các mã chỉ tiêu hiện trong ghi chú của khung, các phép + − * / và ngoặc. Chia cho 0 thì để trống; kiểu Tỷ lệ % tự nhân 100.

# Lưu ý
- Xoá báo cáo thì lựa chọn cột riêng của từng người cho báo cáo đó cũng bị xoá.
- Báo cáo tự thiết kế dùng làm nguồn cho các ô của [[report/bi]].

# Liên quan
- [[report/center]], [[gl/mgmt-reports]] (báo cáo quản trị dạng chỉ tiêu theo tài khoản).`;

g['report/bi'] = `# Màn này dùng để làm gì
Lập các dashboard (bảng điều khiển) gồm nhiều ô: chỉ số, biểu đồ cột, biểu đồ đường theo tháng, bảng. Số liệu lấy từ báo cáo phân tích hoặc báo cáo tự thiết kế, theo kỳ tương đối (tháng này, quý trước…), để lãnh đạo xem nhanh tình hình.

# Trước khi bắt đầu
- Xem cần quyền xem báo cáo; lập, sửa, xoá dashboard cần quyền thiết kế báo cáo.
- Báo cáo tự thiết kế muốn đưa lên dashboard lập ở [[report/custom]].

# Các bước thực hiện
1. Bấm "Dashboard mới"; ghi Tên dashboard, Mô tả.
2. Bấm "Thêm ô" (tối đa 12 ô). Với mỗi ô chọn:
   - Báo cáo và Dạng: Chỉ số, Biểu đồ cột, Biểu đồ đường (theo tháng), Bảng.
   - Chỉ tiêu, và Cộng nhóm (trừ dạng Chỉ số).
   - Kỳ: Hôm nay, Tháng này, Tháng trước, Quý này, Quý trước, Năm nay, Năm trước, 12 tháng gần nhất.
   - So sánh (với ô Chỉ số: Kỳ trước / Cùng kỳ năm trước) hoặc số nhóm hiện (với biểu đồ, bảng: tối đa 50).
   - Rộng (1/3, 2/3, 3/3 hàng) và Tiêu đề nếu muốn.
3. Sắp thứ tự ô bằng mũi tên; ô xếp theo lưới 3 cột.
4. Chọn Vai trò được xem (không chọn là mọi người có quyền xem báo cáo). Lưu.
5. Mở dashboard từ danh sách; chọn "Số liệu đến ngày" và bấm Làm mới. Ở mỗi ô bấm biểu tượng để đổi giữa biểu đồ và bảng.

# Các ô / cột chính
- Kỳ "này" (tháng này, quý này, năm nay) tính đến ngày xem; kỳ "trước" là kỳ đủ. 12 tháng gần nhất tính từ đầu tháng của 11 tháng trước đến ngày xem.
- Ô chỉ số hiện giá trị, giá trị kỳ so sánh, chênh lệch và %.

# Phần mềm tự kiểm tra
- Mỗi ô xét quyền theo báo cáo nguồn của ô: không có quyền thì ô báo không được xem, các ô khác vẫn hiện.
- Ô có quá nhiều dòng sẽ báo "chưa đủ, thu hẹp điều kiện".

# Liên quan
- [[report/center]], [[analysis/ratios]].`;

g['report/settings'] = `# Màn này dùng để làm gì
Quản trị phân quyền từng báo cáo trong đơn vị đang làm việc: bật / tắt, cho hoặc không cho xuất / in, đổi tên hiển thị, giới hạn vai trò hoặc người dùng được xem. Màn cũng có nhật ký ai đã xem / xuất báo cáo nào.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống. Vai trò và người dùng khai ở phân hệ Hệ thống.

# Các bước thực hiện
1. Thẻ "Phân quyền từng báo cáo": tìm báo cáo hoặc lọc theo phân hệ; bấm vào báo cáo cần sửa.
2. Trong hộp phân quyền:
   - Tên hiển thị ở đơn vị này (để trống là dùng tên gốc).
   - Bật báo cáo: bỏ tick thì báo cáo ẩn khỏi menu và máy chủ chặn số liệu với mọi người trừ quản trị.
   - Được xuất Excel / PDF / in: bỏ tick thì người dùng chỉ xem trên màn hình.
   - Chỉ các vai trò / người dùng được chọn: tick rồi chọn vai trò; có thể cấp riêng cho từng người dùng.
3. Lưu. Muốn bỏ cấu hình riêng: "Trả về mặc định".
4. Thẻ "Nhật ký xem / xuất": lọc theo Xem / Xuất / in, khoảng ngày, tìm theo báo cáo hoặc người. Đặt số tháng giữ nhật ký, bấm Lưu; "Dọn ngay" để xoá ngay nhật ký quá hạn.

# Các ô / cột chính
- Trạng thái: Bật / Tắt. Nhãn Bảo mật: báo cáo về lương.
- Vai trò / người được xem: để trống là mọi vai trò có quyền cơ sở của báo cáo (thường là "Xem báo cáo"). Riêng báo cáo bảo mật thì để trống là chỉ quản trị xem.
- Nhật ký: Lúc, Người, Thao tác, Báo cáo, Chi tiết; hiện 1.000 lần gần nhất theo điều kiện.

# Phần mềm tự kiểm tra
- Người dùng xem được báo cáo khi có đủ ba điều kiện: có quyền cơ sở của màn, báo cáo đang bật, và thuộc vai trò / người dùng được cấp (nếu có giới hạn).
- Máy chủ chặn cả việc lấy số liệu và xuất tệp theo cấu hình này, không chỉ ẩn nút trên màn.
- Sổ chi tiết / tổng hợp phát sinh của TK 334 chỉ người xem được "Sổ chi tiết phải trả người lao động" mới xem được, kể cả khi mở từ Sổ chi tiết tài khoản.
- Quản trị luôn xem và xuất được.

# Lưu ý
! Tick "Chỉ các vai trò / người dùng được chọn" mà không chọn ai thì chỉ quản trị xem được.
- Cấu hình áp dụng riêng cho đơn vị đang làm việc. Số tháng giữ nhật ký dùng chung mọi đơn vị (0 là giữ mãi; phần mềm tự dọn mỗi 6 giờ).

# Liên quan
- [[report/center]].`;

/** Hướng dẫn cho mục "Nhóm báo cáo" của một phân hệ: Trung tâm báo cáo lọc sẵn theo phân hệ đó. */
function group(title: string, examples: string, note: string): string {
  return '# Màn này dùng để làm gì\n'
    + 'Danh sách các báo cáo của phân hệ ' + title + ' mà bạn được xem — là Trung tâm báo cáo đã lọc sẵn theo phân hệ này. Bấm tên báo cáo để mở.\n'
    + (examples ? '\nBáo cáo chính của nhóm: ' + examples + '.\n' : '')
    + '\n# Các bước thực hiện\n'
    + '1. Gõ vào ô tìm để lọc theo tên, số hiệu mẫu hoặc từ khoá.\n'
    + '2. Bấm ☆ cạnh báo cáo để ghim vào Yêu thích.\n'
    + '3. Bấm tên báo cáo để mở; chọn kỳ, điều kiện rồi bấm xem.\n'
    + '4. Đổi phân hệ ở ô chọn bên phải để chuyển sang nhóm báo cáo khác.\n'
    + '\n# Các ô / cột chính\n'
    + '- Báo cáo xếp theo nhóm trong phân hệ (sổ sách, báo cáo, phân tích…).\n'
    + '- Nhãn Bảo mật (báo cáo lương), Chỉ xem (không được xuất / in), Đã tắt (chỉ quản trị thấy).\n'
    + '\n# Lưu ý\n'
    + '- Chỉ hiện báo cáo bạn được xem; nhóm không có báo cáo nào bạn được xem sẽ ẩn khỏi menu. Quản trị cấp quyền ở [[report/settings]].\n'
    + (note ? '- ' + note + '\n' : '')
    + '\n# Liên quan\n'
    + '- [[report/center]], [[report/custom]].';
}

g['report/group/overview'] = group('Tổng quan', '',
  'Phân hệ Tổng quan hiện không có báo cáo riêng — số liệu tổng hợp xem ở [[overview]] và các báo cáo tài chính ở nhóm Tổng hợp.');
g['report/group/gl'] = group('Tổng hợp',
  'Bảng cân đối phát sinh ([[gl/trial-balance]]), Sổ nhật ký chung ([[gl/general-journal]]), Sổ chi tiết tài khoản ([[gl/account-ledger]]), bộ báo cáo tài chính B01, B02, B03, B09 ([[gl/fs-b01]], [[gl/fs-b02]], [[gl/fs-b03]], [[gl/fs-b09]]), các báo cáo tổng hợp phát sinh, chi phí theo khoản mục, lãi lỗ theo bộ phận',
  'Báo cáo tài chính lấy số từ sổ cái — thực hiện cuối kỳ và kiểm tra số dư trước khi in.');
g['report/group/cash'] = group('Tiền',
  'Sổ quỹ tiền mặt ([[cash/cash-book]]), Sổ tiền gửi ngân hàng ([[cash/bank-book]]), Sổ nhật ký thu / chi tiền, Số dư tại quỹ và ngân hàng ([[cash/balances]]), báo cáo tiền vay, cho vay, Dự báo dòng tiền ([[cash/forecast]])',
  '');
g['report/group/ar'] = group('Phải thu',
  'Tổng hợp công nợ phải thu ([[ar/balances]]), Sổ chi tiết công nợ phải thu ([[ar/ledger]]), Tuổi nợ phải thu ([[ar/aging]]), Hạn mức nợ khách hàng, Biên bản đối chiếu công nợ ([[ar/confirmations]]), Thư nhắc nợ đã gửi',
  '');
g['report/group/ap'] = group('Phải trả',
  'Tổng hợp công nợ phải trả ([[ap/balances]]), Sổ chi tiết công nợ phải trả ([[ap/ledger]]), Tuổi nợ phải trả ([[ap/aging]]), Theo dõi thanh toán hoá đơn mua, Biên bản đối chiếu công nợ',
  '');
g['report/group/sales'] = group('Bán hàng',
  'Sổ nhật ký bán hàng ([[sales/journal]]), Sổ chi tiết bán hàng ([[sales/register]]), Tình hình thực hiện đơn đặt hàng ([[sales/order-progress]]), Lãi lỗ theo đơn đặt hàng, Doanh số bán hàng phân tích ([[sales/sales-analysis]]), Biểu đồ bán hàng',
  '');
g['report/group/purchase'] = group('Mua hàng',
  'Sổ nhật ký mua hàng ([[purchase/journal]]), Bảng kê hàng hoá mua vào, Tình hình thực hiện đơn mua hàng ([[purchase/order-progress]]), Phân tích giá mua, Đánh giá nhà cung cấp, Mua hàng phân tích ([[purchase/purchase-analysis]])',
  '');
g['report/group/invoice'] = group('Hoá đơn', '',
  'Phân hệ Hoá đơn hiện không có báo cáo riêng — bảng kê hoá đơn bán ra, mua vào nằm ở nhóm Thuế ([[tax/vat-out]], [[tax/vat-in]]).');
g['report/group/inventory'] = group('Tồn kho',
  'Tổng hợp nhập xuất tồn ([[inventory/stock-summary]]), Thẻ kho ([[inventory/item-ledger]]), Tổng hợp chi tiết vật tư, hàng hoá theo TK (S11-DN), Tồn kho theo kho, theo vị trí, theo lô / hạn dùng, Hàng chậm luân chuyển, Truy xuất lô, Tra cứu serial',
  'Giá trị xuất kho trên báo cáo chỉ đúng sau khi đã tính giá xuất kho của kỳ.');
g['report/group/costing'] = group('Giá thành',
  'Thẻ tính giá thành sản phẩm, dịch vụ (S37-DN, [[costing/cost-card]]), Sổ chi phí sản xuất, kinh doanh (S36-DN, [[costing/cost-ledger]]), Chi phí, giá thành theo đơn hàng, Giá thành qua các kỳ, So sánh với định mức',
  '');
g['report/group/assets'] = group('Tài sản',
  'Bảng tính khấu hao, phân bổ ([[assets/schedule]]), Tình hình tăng giảm tài sản, Sổ tài sản cố định (S21-DN, [[assets/register]]), Sổ theo dõi tại nơi sử dụng (S22-DN), Sổ chi phí đầu tư xây dựng (S45-DN), Khấu hao theo bộ phận',
  '');
g['report/group/tax'] = group('Thuế',
  'Tờ khai thuế GTGT ([[tax/vat-return]]), Bảng kê hoá đơn bán ra / mua vào ([[tax/vat-out]], [[tax/vat-in]]), Đối chiếu thuế GTGT sổ cái – bảng kê, Thuế TNDN tạm tính quý và quyết toán ([[tax/cit]], [[tax/cit-annual]]), Lịch nộp thuế ([[tax/calendar]])',
  '');
g['report/group/payroll'] = group('Tiền lương',
  'Bảng thanh toán tiền lương ([[payroll/payslips]]), Tổng hợp tiền lương theo bộ phận ([[payroll/summary]]), Tổng hợp lương nhân viên, Sổ chi tiết phải trả người lao động ([[payroll/ledger-334]]), Khấu trừ thuế TNCN',
  'Các báo cáo lương là báo cáo bảo mật: mặc định chỉ quản trị xem, quản trị cấp thêm vai trò ở [[report/settings]].');
g['report/group/project'] = group('Dự án',
  'Tình hình thực hiện dự án ([[project/progress]]), Tổng hợp lãi lỗ dự án ([[project/summary]]), So sánh ngân sách – thực hiện ([[project/budget-compare]]), Doanh thu – chi phí theo vụ việc',
  '');
g['report/group/crm'] = group('Khách hàng (CRM)',
  'Tổng quan bán hàng ([[crm/overview]]), Phân hạng khách hàng ([[crm/segments]]), Hiệu quả bán hàng ([[crm/performance]])',
  '');
g['report/group/analysis'] = group('Phân tích tài chính',
  'Các chỉ số phân tích ([[analysis/ratios]]), Doanh thu ([[analysis/revenue]]), Báo cáo phân tích nhận xét tình hình tài chính ([[analysis/report]]), Báo cáo quản trị tự thiết kế',
  '');
g['report/group/ai'] = group('Trợ lý AI',
  'Soát xét chứng từ bất thường ([[ai/anomalies]])',
  '');
g['report/group/sys'] = group('Hệ thống', '',
  'Phân hệ Hệ thống hiện không có báo cáo trong Trung tâm báo cáo — nhật ký xem / xuất báo cáo nằm ở [[report/settings]].');

export default g;
