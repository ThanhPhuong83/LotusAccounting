/** Hướng dẫn chuẩn — phân hệ Tiền lương (payroll/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['payroll/flow'] = `# Màn này dùng để làm gì
Sơ đồ công việc của phân hệ Tiền lương: lương được tính ở phần mềm nhân sự (HRM) hoặc bảng tính riêng, ở đây chỉ nhận bảng lương đã tính để hạch toán, rồi trả lương, nộp bảo hiểm, thuế TNCN. Bấm một ô để mở màn tương ứng.

# Các bước của quy trình
1. Khai báo một lần: mỗi bộ phận trong bảng lương dùng TK chi phí nào ở [[payroll/mappings]]; chi phí nhà ăn, thuê ngoài, xe đưa đón ở [[payroll/hr-cost-mappings]].
2. Hằng tháng hạch toán lương ở [[payroll/batches]]: HRM gửi sang, nhập tệp Excel hoặc nhập tay — phần mềm tự lập chứng từ LG ngày cuối tháng.
3. Chi phí nhân sự khác HRM gửi sang tự lập chứng từ NS, xem ở [[payroll/hr-costs]].
4. Trả lương, nộp BHXH, BHYT, BHTN, KPCĐ, thuế TNCN ở [[payroll/payments]].
5. Lập tờ khai, chứng từ khấu trừ thuế TNCN ở [[payroll/pit]].

# Lưu ý
- Ô mờ là màn bạn chưa được cấp quyền.
- Kết nối HRM cần khoá API do quản trị tạo ở [[sys/api-keys]].
- Các báo cáo theo nhân viên ([[payroll/payslips]], [[payroll/employee-summary]], [[payroll/pit]]) chỉ có số khi bảng lương kèm chi tiết nhân viên.

# Liên quan
- Báo cáo: [[payroll/summary]], [[payroll/ledger-334]].`;

g['payroll/mappings'] = `# Màn này dùng để làm gì
Khai mỗi bộ phận trong bảng lương ghi chi phí lương vào tài khoản nào (622 nhân công trực tiếp, 627 quản lý phân xưởng, 641 bán hàng, 642 quản lý…), dự án / vụ việc nếu có, và khoản khấu trừ khác của bộ phận ghi vào đâu. Hạch toán lương dựa hoàn toàn vào bảng này.

# Trước khi bắt đầu
- Tài khoản chi tiết đã có ở [[gl/accounts]]; dự án, vụ việc ở [[gl/jobs]].
- Quyền: xem danh mục để mở; sửa danh mục để thêm, sửa, xoá.

# Các bước thực hiện
1. Bấm Thêm. Ô Bộ phận ghi đúng tên bộ phận như trong bảng lương HRM / tệp Excel (không phân biệt hoa thường, khoảng trắng thừa được bỏ).
2. Chọn TK chi phí (TK chi tiết đầu 154, 241, 622, 627, 641, 642, 811). Mặc định 6421.
3. Chọn Dự án, vụ việc nếu chi phí lương của bộ phận cần theo dõi theo vụ việc.
4. Khấu trừ khác (tạm ứng, bồi thường…): chọn TK khấu trừ khác (141, 1388, 3388, 3348; để trống = 3388). TK theo dõi theo đối tượng (vd 141 — người tạm ứng): để trống Đối tượng thì khoản khấu trừ của mỗi nhân viên ghi vào đối tượng có mã trùng mã nhân viên (cần bảng lương chi tiết theo nhân viên); chọn Đối tượng thì cả bộ phận ghi vào đối tượng đó.
5. Lưu. Lặp lại cho mọi bộ phận.

# Các ô / cột chính
- Bộ phận (đúng tên trong bảng lương HRM), TK chi phí, Tên tài khoản, Dự án, vụ việc, TK khấu trừ khác, Đối tượng khấu trừ.

# Phần mềm tự kiểm tra
- TK phải là tài khoản chi tiết đang dùng; TK khấu trừ khác phải là TK phải thu (1xx) hoặc phải trả (3xx).
- TK khấu trừ theo dõi đối tượng mà để trống Đối tượng: khi hạch toán, bảng lương chỉ theo bộ phận bị chặn; bảng chi tiết có nhân viên khấu trừ mà chưa có đối tượng cùng mã thì báo tên nhân viên thiếu.
- Mỗi bộ phận chỉ khai một lần.

# Lưu ý
! Bảng lương có bộ phận chưa khai thì không hạch toán được — phần mềm báo tên bộ phận còn thiếu.
- Đổi tài khoản ở đây không sửa chứng từ đã lập; muốn áp dụng cho tháng đã hạch toán thì mở tháng đó và bấm Hạch toán lại.

# Liên quan
- [[payroll/batches]], [[payroll/summary]].`;

g['payroll/batches'] = `# Màn này dùng để làm gì
Hạch toán bảng lương hằng tháng. Lương tính ở HRM hoặc bảng tính riêng; màn này nhận bảng tổng hợp theo bộ phận (có thể kèm chi tiết từng nhân viên) và tự lập chứng từ LG ngày cuối tháng: chi phí lương, các khoản trích theo lương, khấu trừ vào lương, thuế TNCN, phải trả người lao động. Mỗi tháng một chứng từ; nhận lại bảng của tháng đã có thì chứng từ cũ được thay.

# Trước khi bắt đầu
- Mọi bộ phận trong bảng lương đã khai ở [[payroll/mappings]].
- Tháng cần hạch toán chưa khoá sổ ([[gl/periods]]).
- Quyền: xem chứng từ để mở; ghi sổ chứng từ để nhập, hạch toán, xoá.

# Các bước thực hiện
1. Chọn Năm. Danh sách hiện các tháng đã hạch toán.
2. Lấy bảng lương theo một trong ba cách:
   - HRM gửi sang tự động (cột Nguồn: HRM gửi sang) — không phải làm gì thêm.
   - Bấm Mẫu theo bộ phận hoặc Mẫu theo nhân viên để tải tệp mẫu, điền số, rồi bấm Nhập từ Excel. Tệp theo nhân viên (có cột Mã nhân viên) được tự cộng theo bộ phận và giữ chi tiết từng người.
   - Bấm Nhập tay, Thêm bộ phận, gõ số cho từng dòng.
3. Cửa sổ xem lại: chọn Tháng, kiểm số từng bộ phận và dòng Tổng cộng, rồi bấm Hạch toán.
4. Xem lại tháng đã hạch toán: nhấp đúp dòng (hoặc chuột phải, Xem bảng lương); bấm Hạch toán lại nếu đã đổi khai báo TK.
5. Xoá: chọn dòng, bấm Xoá — xoá cả bảng lương và chứng từ LG.

# Các ô / cột chính
- Số NV, Tổng thu nhập; phần người lao động: BHXH NLĐ, BHYT NLĐ, BHTN NLĐ, Thuế TNCN, Khấu trừ khác, Đoàn phí NLĐ; phần doanh nghiệp đóng: BHXH DN, BHYT DN, BHTN DN, KPCĐ DN.
- Thực lĩnh = Tổng thu nhập − BH NLĐ − Thuế TNCN − Khấu trừ khác − Đoàn phí NLĐ (tự tính; số âm tô đỏ).
- Danh sách: Chứng từ (bấm để mở), Bộ phận, Chi tiết NV (số nhân viên kèm theo), Nguồn, Người lập.

# Bút toán chứng từ LG
- Nợ TK chi phí của bộ phận / Có 3341: tổng thu nhập.
- Nợ 3341 / Có 3383, 3384, 3386: BH người lao động; Có 3335: thuế TNCN; Có TK khấu trừ khác của bộ phận (mặc định 3388): khấu trừ khác; Có 3388: đoàn phí NLĐ.
- Nợ TK chi phí của bộ phận / Có 3383, 3384, 3386, 3382: phần doanh nghiệp đóng.

# Phần mềm tự kiểm tra
- Số tiền không âm, không có số lẻ; tổng khấu trừ không vượt tổng thu nhập; tên bộ phận không trùng.
- Tệp có cột Thực lĩnh: phải bằng tổng thu nhập − khấu trừ, lệch thì báo đỏ và máy chủ từ chối.
- Bảng theo bộ phận gửi kèm chi tiết nhân viên: hai bên phải khớp từng cột.
- Tệp tối đa 5 MB, phải có cột Bộ phận và Tổng thu nhập (tệp theo bộ phận).

# Lưu ý
! Có chi tiết nhân viên thì bảng bộ phận khoá, không sửa tay — sửa ở tệp nguồn rồi nhập lại.
! Hạch toán lại tháng chỉ có bảng theo bộ phận sẽ bỏ chi tiết nhân viên cũ của tháng đó; báo cáo theo nhân viên không còn số tháng đó.
- Số đã trả lương, nộp bảo hiểm của tháng giữ nguyên khi hạch toán lại (theo kỳ lương, không theo chứng từ LG).

# Liên quan
- [[payroll/payments]], [[payroll/payslips]], [[payroll/summary]], [[payroll/ledger-334]].`;

g['payroll/payments'] = `# Màn này dùng để làm gì
Theo dõi theo từng kỳ lương số còn phải trả lương và còn phải nộp BHXH, BHYT, BHTN, KPCĐ, thuế TNCN; lập phiếu chi / giấy báo nợ trả lương, nộp các khoản này. Phiếu lập ở đây ghi sổ ngay và gắn với kỳ lương.

# Trước khi bắt đầu
- Kỳ lương đã hạch toán ở [[payroll/batches]].
- Tài khoản ngân hàng đã khai ở [[cash/bank-accounts]] nếu trả qua ngân hàng.
- Quyền: xem chứng từ để mở; ghi sổ chứng từ để lập phiếu.

# Các bước thực hiện
1. Chọn Năm; bảng trên hiện từng kỳ lương. Chọn dòng kỳ cần trả.
2. Bấm Trả lương: chọn TK tiền (111x tiền mặt → phiếu chi; 112x → giấy báo nợ, chọn Tài khoản ngân hàng), Ngày, Diễn giải; ô Trả lần này mặc định bằng số còn lại, sửa được nếu trả nhiều đợt.
3. Bấm Nộp bảo hiểm, KPCĐ, thuế TNCN: nhập số nộp cho từng khoản (để trống khoản chưa nộp).
4. Bấm Lập và ghi sổ. Bảng dưới liệt kê chứng từ đã lập; nhấp đúp để in.

# Các ô / cột chính
- Thực lĩnh, Đã trả lương, Lương còn phải trả (TK 3341).
- BHXH, BHYT, BHTN = phần NLĐ + phần DN; Bảo hiểm còn phải nộp (3383, 3384, 3386); KPCĐ còn phải nộp (3382); TNCN còn phải nộp (3335).
- Số còn lại lớn hơn 0 tô đỏ.

# Phần mềm tự kiểm tra
- Không trả vượt số còn lại của khoản; khoản đã trả đủ không trả thêm.
- Chỉ tính phiếu đã ghi sổ lập từ màn này; xoá phiếu thì số đã trả tự giảm.
- Thanh công cụ so số còn phải trả theo kỳ với số dư sổ cái 3341, 3383, 3384, 3386, 3382, 3335 cuối năm; lệch thì báo đỏ (có phát sinh ngoài màn này).

# Lưu ý
! Trả lương, nộp bảo hiểm bằng phiếu chi lập ở phân hệ Tiền không được tính ở đây — số còn lại không giảm và dòng đối chiếu sổ cái báo lệch.
- Đoàn phí người lao động (3388) và khoản khấu trừ khác không có ở màn này — nộp / thanh toán bằng chứng từ thường.

# Liên quan
- [[payroll/batches]], [[payroll/ledger-334]], [[payroll/pit]].`;

g['payroll/hr-costs'] = `# Màn này dùng để làm gì
Xem các bảng chi phí nhân sự khác do HRM gửi sang theo tháng: suất ăn ca (nhà ăn), lao động thuê ngoài, xe đưa đón. Mỗi tháng × loại phần mềm tự lập một chứng từ NS ngày cuối tháng: Nợ TK chi phí / Có TK phải trả từng nhà cung cấp. Gửi lại cùng tháng, cùng loại thì chứng từ cũ được thay.

# Trước khi bắt đầu
- Khai TK cho từng loại (và bộ phận nếu cần) ở [[payroll/hr-cost-mappings]].
- Nhà cung cấp có trong danh mục đối tượng, trùng mã số thuế hoặc tên với HRM gửi.
- HRM có khoá API ở [[sys/api-keys]].
- Quyền: xem chứng từ để mở; ghi sổ chứng từ để xoá.

# Các bước thực hiện
1. Chọn Năm. Danh sách hiện mỗi tháng × loại chi phí đã nhận.
2. Nhấp đúp (hoặc chuột phải, Xem chi tiết) để xem từng dòng: Nhà cung cấp (HRM), Mã số thuế, Bộ phận, Đối tượng ERP đã khớp, Số lượng, Số tiền.
3. Bấm số chứng từ để mở chứng từ NS.
4. Muốn huỷ: chọn dòng, bấm Xoá — xoá bảng và chứng từ.

# Cách phần mềm khớp nhà cung cấp
- Trùng mã số thuế (bỏ khoảng trắng, dấu chấm) với một đối tượng duy nhất; không có thì trùng tên; không có nữa thì dùng nhà cung cấp mặc định khai ở danh mục.
- TK phải trả theo dõi đối tượng mà vẫn không khớp được thì HRM nhận báo lỗi, không lập chứng từ.

# Phần mềm tự kiểm tra
- Loại chi phí, bộ phận chưa khai TK (và không có dòng mặc định) thì từ chối, báo tên bộ phận.
- Số tiền lớn hơn 0, không có số lẻ; tối đa 500 dòng một lần gửi.

# Lưu ý
! Số HRM gửi là tiền chưa gồm thuế GTGT. Cần khấu trừ thuế đầu vào thì nhập hoá đơn ở chứng từ mua dịch vụ, tránh ghi chi phí hai lần.

# Liên quan
- [[payroll/hr-cost-mappings]], [[ap/ledger]].`;

g['payroll/hr-cost-mappings'] = `# Màn này dùng để làm gì
Khai chi phí nhân sự HRM gửi sang (suất ăn ca, lao động thuê ngoài, xe đưa đón) ghi vào TK chi phí nào, TK phải trả nào, theo bộ phận; nhà cung cấp mặc định khi không khớp được; dự án, vụ việc nếu cần.

# Trước khi bắt đầu
- Tài khoản ở [[gl/accounts]], nhà cung cấp ở danh mục đối tượng, vụ việc ở [[gl/jobs]].
- Quyền: xem danh mục để mở; sửa danh mục để thêm, sửa.

# Các bước thực hiện
1. Bấm Thêm, chọn Loại chi phí.
2. Bộ phận: ghi mã trung tâm chi phí bên HRM (như ở [[payroll/mappings]]). Để trống = dòng mặc định của loại, dùng cho mọi bộ phận chưa khai riêng.
3. Chọn TK chi phí (TK chi tiết đầu 154, 241, 622, 627, 641, 642, 811; mặc định 6278) và TK phải trả (mặc định 331).
4. Chọn Nhà cung cấp mặc định nếu tên / mã số thuế HRM gửi có thể không khớp danh mục; Dự án, vụ việc nếu cần. Lưu.

# Phần mềm tự kiểm tra
- TK phải là tài khoản chi tiết; TK phải trả phải là TK nợ phải trả (đầu 3).
- Nhà cung cấp, vụ việc phải thuộc đơn vị đang làm việc; mỗi loại + bộ phận chỉ khai một lần.

# Lưu ý
- Nên khai ít nhất một dòng mặc định (bộ phận trống) cho mỗi loại để HRM gửi bộ phận mới không bị từ chối.
- Đổi khai báo không sửa chứng từ đã lập; HRM gửi lại tháng đó thì chứng từ được lập theo khai báo mới.

# Liên quan
- [[payroll/hr-costs]].`;

g['payroll/pit'] = `# Màn này dùng để làm gì
Tổng hợp thuế TNCN đã khấu trừ từ tiền lương, tiền công theo tháng, quý hoặc cả năm: các chỉ tiêu để lập tờ khai khấu trừ thuế TNCN và quyết toán, danh sách theo từng nhân viên, in chứng từ khấu trừ cho người lao động.

# Trước khi bắt đầu
- Bảng lương các tháng trong kỳ đã hạch toán kèm chi tiết nhân viên ở [[payroll/batches]] (tệp theo nhân viên hoặc HRM gửi chi tiết).
- Quyền: xem báo cáo.

# Các bước thực hiện
1. Chọn Năm và Kỳ (Tháng 1–12, Quý 1–4, Cả năm (quyết toán)), bấm Xem.
2. Bảng trên: số người lao động, số cá nhân đã khấu trừ, thu nhập chịu thuế, thu nhập chịu thuế thuộc diện khấu trừ, thuế đã khấu trừ — tách cư trú / không cư trú, có HĐLĐ / không HĐLĐ.
3. Bảng dưới: từng nhân viên với MST, Số CCCD, Loại, Số tháng, TN chịu thuế, BH bắt buộc, Giảm trừ gia cảnh, TN tính thuế, Thuế đã khấu trừ.
4. Chọn một nhân viên, bấm In chứng từ khấu trừ để có bản PDF cho kỳ đang xem.

# Các ô / cột chính
- Loại: cư trú có HĐLĐ từ 3 tháng; cư trú không HĐLĐ / dưới 3 tháng; không cư trú — lấy từ cột Loại hợp đồng của bảng lương nhân viên.
- Số liệu thuế lấy đúng số trong bảng lương (phần mềm không tự tính lại thuế).

# Lưu ý
! Tháng chỉ có bảng lương theo bộ phận hiện cảnh báo vàng và không có trong báo cáo — nhập lại bằng tệp mẫu theo nhân viên.
! Đối chiếu mẫu tờ khai hiện hành trước khi nộp; màn này cung cấp số liệu, không nộp tờ khai.

# Liên quan
- [[payroll/payslips]], [[payroll/employee-summary]], [[payroll/payments]].`;

g['payroll/payslips'] = `# Màn này dùng để làm gì
Bảng thanh toán tiền lương một tháng theo từng nhân viên: lương cơ bản, ngày công, tổng thu nhập, các khoản bảo hiểm, đoàn phí, thu nhập chịu thuế, giảm trừ gia cảnh, thuế TNCN, khấu trừ khác, thực lĩnh và cột ký nhận — dùng để in cho người lao động ký.

# Cách xem
1. Chọn Năm, Tháng, bấm Xem.
2. Xuất Excel / PDF ở chân lưới để in.

# Các cột
- Bộ phận, Mã NV, Họ và tên, Loại HĐ, Ngày công, Lương cơ bản, Tổng thu nhập.
- BHXH, BHYT, BHTN, Đoàn phí (phần người lao động); TN chịu thuế, Giảm trừ gia cảnh, TN tính thuế, Thuế TNCN; Khấu trừ khác; Thực lĩnh; Ký nhận (để trống).

# Lưu ý
- Chỉ có số khi bảng lương tháng đó kèm chi tiết nhân viên; tháng chỉ có bảng theo bộ phận hiện cảnh báo.
- Số lấy nguyên từ bảng lương đã hạch toán ở [[payroll/batches]].

# Liên quan
- [[payroll/employee-summary]], [[payroll/pit]].`;

g['payroll/employee-summary'] = `# Màn này dùng để làm gì
Tổng hợp lương cả năm theo từng nhân viên: tổng thu nhập từng tháng, cả năm, bảo hiểm người lao động, thuế TNCN, khấu trừ khác, thực lĩnh và phần doanh nghiệp đóng. Dùng cho quyết toán thuế, xác nhận thu nhập.

# Cách xem
1. Chọn Năm, bấm Xem.

# Các cột
- Mã NV, Họ và tên, Bộ phận, Số tháng (có lương), T1 … T12 (tổng thu nhập từng tháng).
- Tổng thu nhập, BH NLĐ, Thuế TNCN, Khấu trừ khác, Thực lĩnh, DN đóng (BH, KPCĐ).

# Lưu ý
- Cảnh báo vàng liệt kê các tháng chỉ có bảng lương theo bộ phận (không có trong báo cáo).
- Nhân viên nhận diện theo Mã nhân viên; đổi mã giữa các tháng sẽ thành hai dòng.

# Liên quan
- [[payroll/payslips]], [[payroll/pit]], [[payroll/summary]].`;

g['payroll/summary'] = `# Màn này dùng để làm gì
Tổng hợp tiền lương theo bộ phận và tháng từ các bảng lương đã hạch toán: chọn một chỉ tiêu để xem bộ phận nào tốn bao nhiêu mỗi tháng và cả năm.

# Cách xem
1. Chọn Năm.
2. Chọn Chỉ tiêu: Tổng chi phí (lương + DN đóng), Tổng thu nhập, Bảo hiểm DN đóng, Thực lĩnh, Thuế TNCN, Số người, Thu nhập bình quân / người.

# Các cột
- Bộ phận, T1 … T12 (các tháng đã hạch toán), Cả năm.
- Chỉ tiêu Số người và Thu nhập bình quân: cột cuối là Bình quân các tháng có số, không cộng dồn.

# Lưu ý
- Bộ phận lấy theo tên trong bảng lương; nguồn gồm nhập tay, Excel và HRM gửi.
- Tổng chi phí khớp phát sinh Nợ các TK chi phí lương của chứng từ LG.

# Liên quan
- [[payroll/batches]], [[payroll/employee-summary]].`;

g['payroll/ledger-334'] = `# Màn này dùng để làm gì
Sổ chi tiết phải trả người lao động: liệt kê từng phát sinh của TK 334 (mặc định 3341) theo ngày ghi sổ — hạch toán lương, khấu trừ, trả lương — kèm TK đối ứng và số dư luỹ kế. Số liệu từ số dư đầu kỳ và chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày.
2. Tài khoản: mặc định 3341, chọn được các tài khoản đầu 334 (vd 3348).
3. Chọn Đối tượng nếu theo dõi theo người, hoặc để Tất cả. Bấm Xem.

# Cách đọc sổ
- Phát sinh Có: lương phải trả (chứng từ LG). Phát sinh Nợ: khấu trừ bảo hiểm, thuế, khấu trừ khác và trả lương.
- Cuối kỳ dư Có là lương còn nợ người lao động; khớp tổng cột Lương còn phải trả ở [[payroll/payments]] nếu mọi lần trả đều lập ở màn đó.

# Thao tác
- Nhấp đúp một dòng để mở / in chứng từ. Xuất Excel, PDF ở chân lưới.

# Liên quan
- [[payroll/payments]], [[payroll/batches]], [[gl/account-ledger]].`;

export default g;
