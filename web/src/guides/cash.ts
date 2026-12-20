/** Hướng dẫn chuẩn — phân hệ Tiền (cash/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['cash/receipts'] = `# Màn này dùng để làm gì
Lập, xem, in phiếu thu tiền mặt (mẫu 01-TT): thu tiền khách hàng trả nợ, thu hoàn ứng, rút tiền gửi về quỹ, thu khác. Mỗi phiếu ghi Nợ tài khoản tiền mặt (mặc định 1111) và Có các tài khoản đối ứng ở từng dòng. Phiếu đã ghi sổ đi vào sổ quỹ, sổ nhật ký thu tiền, sổ cái và báo cáo.

# Trước khi bắt đầu
- Đối tượng (khách hàng, nhân viên…) đã có trong danh mục: [[ar/customers]], [[gl/employees]].
- Hệ thống tài khoản có tài khoản chi tiết cần dùng: [[gl/accounts]].
- Thu ngoại tệ: loại tiền và tỷ giá ở [[cash/currencies]].
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để thêm; ghi sổ chứng từ để ghi sổ (không có quyền ghi sổ thì chỉ lưu nháp).

# Thêm phiếu thu
1. Bấm Mới.
2. Chọn Đối tượng (gõ mã hoặc tên) — tên, địa chỉ, người liên hệ tự điền; sửa tay được. Ghi Người nộp tiền và Lý do thu.
3. Kiểm tra TK Nợ (tiền) — mặc định 1111; thu ngoại tệ chọn 1112.
4. Số chứng từ để trống thì phần mềm tự cấp khi lưu (ô hiện số dự kiến). Ngày hạch toán mặc định bằng ngày chứng từ.
5. Thu ngoại tệ: chọn Loại tiền — tỷ giá tự lấy theo ngày chứng từ; gõ tay nếu cần (tỷ giá đã gõ không bị thay lại).
6. Nhập từng dòng: TK Có, Số tiền, Diễn giải (trống thì theo Lý do thu), Đối tượng của dòng (trống thì theo đầu phiếu), Vụ việc. Bấm Thêm dòng để thêm; dòng mới lấy sẵn tài khoản của dòng trên.
7. Ghi Kèm theo (số chứng từ gốc); đính kèm tệp ảnh / PDF ở khung tệp đính kèm cuối phiếu.
8. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S), hoặc Ghi sổ và in.

# Các ô theo tình huống
- Hạn thanh toán / Hạn hoàn ứng: hiện khi dòng có tài khoản công nợ hoặc tạm ứng; trống thì phần mềm tính theo số ngày được nợ của đối tượng hoặc số ngày mặc định ở [[sys/settings]]. Dùng cho tuổi nợ và nhắc nợ.
- Hợp đồng: thu theo hợp đồng của đối tượng — phần chưa trừ vào hoá đơn được xem là tiền ứng trước của hợp đồng.
- Khế ước: hiện ở dòng có TK 341 / 635 / 335 (khế ước vay) hoặc 128x / 228x / 515 / 1388 (khế ước cho vay) để theo dõi gốc, lãi theo từng khế ước.
- Khoản mục phí, Mã thống kê: hiện khi đơn vị có khai báo ([[gl/expense-items]], [[gl/stat-codes]]).
- Dòng thuế GTGT (Có 33311): hiện thêm ô thuế suất, giá trị chưa thuế và số hoá đơn, người mua — để lên bảng kê và tờ khai thuế.

# Sửa, xoá, ghi sổ, in
- Chọn phiếu trên lưới rồi bấm Sửa / Xoá / Sao chép / Ghi sổ / Bỏ ghi sổ / In; bấm chuột phải vào dòng để có thêm In song ngữ (Việt – Anh) và In 2 liên. Nhấp đúp để mở sửa.
- Phần Chi tiết hạch toán bên dưới hiện các dòng Nợ / Có của phiếu đang chọn.
- Lọc theo khoảng ngày và trạng thái (Đã ghi sổ / Nháp) trên thanh công cụ; lưới xuất Excel được.
- Trong phiếu, nút lịch sử thay đổi cho biết ai sửa gì, lúc nào.

# Phần mềm tự kiểm tra
- Tháng đã khoá sổ thì không thêm / sửa / xoá được — mở khoá ở [[gl/periods]].
- Mỗi dòng phải có số tiền lớn hơn 0, TK Nợ khác TK Có; tài khoản phải là tài khoản chi tiết, đang dùng.
- Tài khoản đánh dấu theo dõi theo đối tượng (ở Hệ thống tài khoản, vd 131) bắt buộc chọn đối tượng.
- Hạn thanh toán / hoàn ứng không được trước ngày chứng từ.
- Đối tượng, vụ việc, khế ước phải thuộc đơn vị đang làm việc.
- Có quy trình phê duyệt áp cho phiếu thì phiếu chờ duyệt trước khi ghi sổ — xem [[overview/approvals]], cấu hình ở [[sys/approval-rules]].

# Lưu ý
! Lưu nháp chưa vào sổ sách; chỉ phiếu Đã ghi sổ mới lên sổ quỹ và báo cáo.
! Đơn vị dùng tỷ giá ghi sổ: khi lưu, phần mềm tự quy đổi và thêm dòng chênh lệch tỷ giá 515 / 635; sửa phiếu ngoại tệ có ngày cũ thì nên tính lại tỷ giá các chứng từ sau (phần mềm mời làm ngay sau khi lưu).
- Thu tiền theo hoá đơn bán còn nợ: dùng [[cash/receipt-from-invoices]] để phần mềm tự lập phiếu và trừ đúng hoá đơn.
- Nhiều phiếu từ Excel: [[cash/voucher-import]]. In hàng loạt: [[cash/print-batch]].

# Liên quan
- Sổ: [[cash/cash-book]], [[cash/journal-receipts]].
- Số dư: [[cash/balances]]. Công nợ khách hàng: [[ar/ledger]].`;

g['cash/payments'] = `# Màn này dùng để làm gì
Lập, xem, in phiếu chi tiền mặt (mẫu 02-TT): chi tạm ứng cho nhân viên, trả tiền nhà cung cấp, nộp tiền mặt vào ngân hàng, chi phí trả ngay, chi khác. Mỗi phiếu ghi Có tài khoản tiền mặt (mặc định 1111) và Nợ các tài khoản đối ứng ở từng dòng. Phiếu đã ghi sổ đi vào sổ quỹ, sổ nhật ký chi tiền, sổ cái và báo cáo.

# Trước khi bắt đầu
- Đối tượng (nhà cung cấp, nhân viên, khách hàng…) đã có trong danh mục: [[ap/suppliers]], [[gl/employees]], [[ar/customers]].
- Hệ thống tài khoản có tài khoản chi tiết cần dùng: [[gl/accounts]].
- Chi ngoại tệ: loại tiền và tỷ giá ở [[cash/currencies]].
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để thêm; ghi sổ chứng từ để ghi sổ (không có quyền ghi sổ thì chỉ lưu nháp).

# Thêm phiếu chi
1. Bấm Mới.
2. Chọn Đối tượng (gõ mã hoặc tên) — tên, địa chỉ tự điền; Người nhận tiền lấy người liên hệ của đối tượng nếu ô còn trống. Sửa tay được. Ghi Lý do chi.
3. Kiểm tra TK Có (tiền) — mặc định 1111; chi ngoại tệ chọn 1112. Ô này chỉ cho chọn TK 111 chi tiết.
4. Số chứng từ để trống thì phần mềm tự cấp khi lưu (ô hiện số dự kiến). Ngày hạch toán mặc định bằng ngày chứng từ.
5. Chi ngoại tệ: chọn Loại tiền — tỷ giá tự lấy theo ngày chứng từ; gõ tay nếu cần.
6. Nhập từng dòng: TK Nợ, Số tiền, Diễn giải (trống thì theo Lý do chi), Đối tượng của dòng (trống thì theo đầu phiếu), Vụ việc. Bấm Thêm dòng để thêm; dòng mới lấy sẵn tài khoản của dòng trên.
7. Ghi Kèm theo (số chứng từ gốc); đính kèm hoá đơn, giấy đề nghị ở khung tệp đính kèm cuối phiếu.
8. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S), hoặc Ghi sổ và in.

# Các ô theo tình huống
- Hạn hoàn ứng: hiện khi dòng ghi Nợ 141 (chi tạm ứng); trống thì theo số ngày hoàn ứng mặc định ở [[sys/settings]]. Dùng để theo dõi quá hạn ở [[cash/advances]].
- Hạn giao hàng / hoá đơn: hiện khi dòng ghi Nợ 331 (trả trước nhà cung cấp); quá hạn thì phần mềm nhắc nhà cung cấp giao hàng / xuất hoá đơn.
- Hạn thanh toán: hiện khi dòng ghi Nợ 131 / 1368 / 1388; trống thì theo số ngày được nợ của đối tượng.
- Hợp đồng: chi theo hợp đồng của đối tượng — phần chưa trừ vào hoá đơn là tiền ứng trước của hợp đồng.
- Lệnh bảo trì: chi phí bảo trì thiết bị (thuê ngoài, chi khác) theo lệnh ở [[assets/maintenance]]; dòng phải ghi Nợ TK tập hợp của lệnh. Lệnh đã hoàn thành hoặc huỷ không gắn thêm được.
- Khế ước: hiện ở dòng TK 341 / 635 / 335 (trả gốc, lãi vay) hoặc 128x / 228x (cho vay).
- Khoản mục phí (dòng TK 6xx / 8xx), Mã thống kê: hiện khi đơn vị có khai báo [[gl/expense-items]], [[gl/stat-codes]].
- Dòng thuế GTGT đầu vào (Nợ 133): hiện thêm ô Thuế suất, Giá trị chưa thuế và ký hiệu, số, ngày hoá đơn, tên, mã số thuế người bán — để lên bảng kê mua vào và tờ khai thuế.

# Sửa, xoá, ghi sổ, in
- Chọn phiếu trên lưới rồi bấm Sửa / Xoá / Sao chép / Ghi sổ / Bỏ ghi sổ / In; bấm chuột phải vào dòng để có thêm In song ngữ (Việt – Anh) và In 2 liên. Nhấp đúp để mở sửa.
- Phần Chi tiết hạch toán bên dưới hiện các dòng Nợ / Có của phiếu đang chọn. Lọc theo khoảng ngày và trạng thái trên thanh công cụ; lưới xuất Excel được.

# Phần mềm tự kiểm tra
- Tháng đã khoá sổ thì không thêm / sửa / xoá được — mở khoá ở [[gl/periods]]. Ngày hạch toán trước ngày bắt đầu sử dụng thì nhập ở số dư đầu kỳ.
- Mỗi dòng phải có số tiền lớn hơn 0; tài khoản phải là tài khoản chi tiết, đang dùng. Tài khoản theo dõi theo đối tượng (vd 331, 141) bắt buộc chọn đối tượng.
- Hạn thanh toán / hoàn ứng không được trước ngày chứng từ.
- Hoá đơn của dòng thuế (cùng mã số thuế, ký hiệu, số) đã kê ở chứng từ khác thì bị chặn.
- Khế ước vay / cho vay bằng ngoại tệ: dòng gốc phải lập đúng loại tiền của khế ước.
- Có quy trình phê duyệt áp cho phiếu thì phiếu chờ duyệt trước khi ghi sổ — xem [[overview/approvals]], cấu hình ở [[sys/approval-rules]].

# Lưu ý
! Lưu nháp chưa vào sổ sách; chỉ phiếu Đã ghi sổ mới lên sổ quỹ và báo cáo.
! Khi lưu, phần mềm không chặn phiếu chi làm quỹ tiền mặt bị âm — xem số tồn ở [[cash/balances]] trước khi chi; quỹ âm được báo ở [[ai/anomalies]].
! Đơn vị dùng tỷ giá ghi sổ: chi ngoại tệ được quy đổi theo tỷ giá ghi sổ (bình quân di động), chênh lệch tự thêm dòng 515 / 635.
- Chi tạm ứng: bấm Phiếu chi tạm ứng ở [[cash/advances]] để điền sẵn dòng Nợ 141.
- Trả tiền theo hoá đơn mua còn nợ: [[cash/payment-from-invoices]]. Chi theo đề nghị đã duyệt: [[cash/requests]].

# Liên quan
- Sổ: [[cash/cash-book]], [[cash/journal-payments]].
- Công nợ nhà cung cấp: [[ap/ledger]]. In hàng loạt: [[cash/print-batch]].`;

g['cash/bank-credit'] = `# Màn này dùng để làm gì
Lập, xem, in giấy báo có: tiền vào tài khoản ngân hàng — khách hàng chuyển khoản trả nợ, lãi tiền gửi, nhận tiền vay, chuyển tiền giữa các tài khoản, thu khác. Mỗi chứng từ ghi Nợ tài khoản tiền gửi của tài khoản ngân hàng đã chọn (vd 1121) và Có các tài khoản đối ứng ở từng dòng. Chứng từ đã ghi sổ đi vào sổ tiền gửi ngân hàng, sổ nhật ký thu tiền, sổ cái và báo cáo.

# Trước khi bắt đầu
- Tài khoản ngân hàng đã khai ở [[cash/bank-accounts]] (số tài khoản, ngân hàng, TK tiền gửi, loại tiền).
- Đối tượng có trong danh mục: [[ar/customers]], [[ap/suppliers]].
- Quyền: như phiếu thu (lập / sửa chứng từ, ghi sổ chứng từ).

# Thêm giấy báo có
1. Bấm Mới.
2. Chọn Đối tượng — tên, địa chỉ tự điền. Ghi Nội dung thu.
3. Chọn Tài khoản ngân hàng (bắt buộc). TK Nợ là TK tiền gửi gắn với tài khoản đó; không chọn TK tiền riêng.
4. Tài khoản ngoại tệ hoặc gửi vàng: chọn tài khoản là Loại tiền tự đổi theo loại tiền của tài khoản, tỷ giá (giá vàng) lấy theo ngày chứng từ.
5. Nhập từng dòng: TK Có, Số tiền, Diễn giải, Đối tượng, Vụ việc. Bấm Thêm dòng nếu cần.
6. Đính kèm sao kê / giấy báo của ngân hàng ở khung tệp đính kèm.
7. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S), hoặc Ghi sổ và in.

# Các ô theo tình huống
- Hạn thanh toán: hiện khi dòng ghi Có 331 / 3388; trống thì theo số ngày được nợ của đối tượng.
- Hợp đồng: thu theo hợp đồng của đối tượng — phần chưa trừ vào hoá đơn là tiền ứng trước.
- Khế ước: dòng Có 341 (nhận tiền vay) hoặc 128x / 515 / 1388 (thu nợ gốc, lãi cho vay) — chọn khế ước để theo dõi gốc, lãi.
- Khoản mục phí, Mã thống kê: hiện khi đơn vị có khai báo.
- Dòng thuế GTGT đầu ra (Có 33311): thuế suất, giá trị chưa thuế, số hoá đơn, người mua — lên bảng kê và tờ khai.

# Sửa, xoá, ghi sổ, in
- Chọn chứng từ rồi bấm Sửa / Xoá / Sao chép / Ghi sổ / Bỏ ghi sổ / In; chuột phải để In song ngữ, In 2 liên. Lưới có cột Ngân hàng thay cho cột TK tiền.
- Mẫu in GIẤY BÁO CÓ có dòng tài khoản ngân hàng.

# Phần mềm tự kiểm tra
- Tài khoản ngân hàng ngoại tệ chỉ nhận chứng từ đúng loại tiền của tài khoản. Đổi sang tài khoản VND thì Loại tiền tự trở lại VND.
- Chưa chọn tài khoản ngân hàng, hoặc tài khoản đã ngừng dùng: không lưu được.
- Tài khoản gửi vàng: chứng từ phải ghi đúng loại vàng của tài khoản.
- Khoá sổ, tài khoản chi tiết, bắt buộc đối tượng, hạn không trước ngày chứng từ, phê duyệt: như [[cash/receipts]].

# Lưu ý
! Lưu nháp chưa vào sổ; chỉ chứng từ Đã ghi sổ mới lên sổ tiền gửi và báo cáo.
- Khách chuyển khoản trả theo hoá đơn: dùng [[cash/receipt-from-invoices]], chọn TK tiền 112x để phần mềm lập giấy báo có và trừ đúng hoá đơn.
- Đối chiếu với sao kê: [[cash/bank-reconcile]]. Nhập nhiều chứng từ từ Excel: [[cash/voucher-import]].

# Liên quan
- Sổ: [[cash/bank-book]], [[cash/journal-receipts]]. Số dư: [[cash/balances]].`;

g['cash/bank-debit'] = `# Màn này dùng để làm gì
Lập, xem, in giấy báo nợ: tiền ra khỏi tài khoản ngân hàng — chuyển khoản trả nhà cung cấp, nộp thuế, trả lương, trả nợ vay, phí ngân hàng, rút tiền về quỹ. Mỗi chứng từ ghi Có tài khoản tiền gửi của tài khoản ngân hàng đã chọn (vd 1121) và Nợ các tài khoản đối ứng ở từng dòng. Chứng từ đã ghi sổ đi vào sổ tiền gửi ngân hàng, sổ nhật ký chi tiền, sổ cái và báo cáo.

# Trước khi bắt đầu
- Tài khoản ngân hàng đã khai ở [[cash/bank-accounts]].
- Đối tượng có trong danh mục: [[ap/suppliers]], [[gl/employees]]. Muốn xuất tệp lệnh chi gửi ngân hàng thì đối tượng phải có số tài khoản và tên ngân hàng.
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm giấy báo nợ
1. Bấm Mới.
2. Chọn Đối tượng — tên, địa chỉ tự điền. Ghi Nội dung chi.
3. Chọn Tài khoản ngân hàng (bắt buộc). TK Có là TK tiền gửi gắn với tài khoản đó.
4. Tài khoản ngoại tệ / gửi vàng: Loại tiền tự đổi theo tài khoản, tỷ giá lấy theo ngày chứng từ.
5. Nhập từng dòng: TK Nợ, Số tiền, Diễn giải, Đối tượng, Vụ việc.
6. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S), hoặc Ghi sổ và in.

# Các ô theo tình huống
- Hạn hoàn ứng (dòng Nợ 141), Hạn giao hàng / hoá đơn (dòng Nợ 331 — trả trước nhà cung cấp), Hạn thanh toán (dòng Nợ 131 / 1368 / 1388): trống thì phần mềm tự tính theo số ngày mặc định.
- Hợp đồng: chi theo hợp đồng của đối tượng.
- Lệnh bảo trì: chi phí bảo trì thiết bị theo lệnh ở [[assets/maintenance]].
- Khế ước: dòng Nợ 341 / 635 / 335 (trả gốc, lãi vay) hoặc 128x (giải ngân cho vay).
- Dòng thuế GTGT đầu vào (Nợ 133): thuế suất, giá trị chưa thuế, thông tin hoá đơn người bán — lên bảng kê mua vào.
- Khoản mục phí, Mã thống kê: hiện khi đơn vị có khai báo.

# Sửa, xoá, ghi sổ, in
- Thao tác trên lưới như phiếu chi: Sửa / Xoá / Sao chép / Ghi sổ / Bỏ ghi sổ / In; chuột phải để In song ngữ, In 2 liên.
- Mẫu in GIẤY BÁO NỢ có dòng tài khoản ngân hàng.

# Phần mềm tự kiểm tra
- Tài khoản ngân hàng ngoại tệ chỉ nhận chứng từ đúng loại tiền của tài khoản. Đổi sang tài khoản VND thì Loại tiền tự trở lại VND.
- Chưa chọn tài khoản ngân hàng hoặc tài khoản đã ngừng dùng: không lưu được.
- Tài khoản gửi vàng: chứng từ phải ghi đúng loại vàng của tài khoản.
- Hoá đơn của dòng thuế đã kê ở chứng từ khác thì bị chặn.
- Khoá sổ, tài khoản chi tiết, bắt buộc đối tượng, phê duyệt: như [[cash/payments]].

# Lưu ý
! Lưu nháp chưa vào sổ; chỉ chứng từ Đã ghi sổ mới lên sổ tiền gửi.
- Chuyển khoản theo lô: lập các giấy báo nợ rồi xuất tệp ở [[cash/payment-orders]] để nộp lên ngân hàng điện tử.
- Trả theo hoá đơn mua: [[cash/payment-from-invoices]] với TK tiền 112x.
- Đối chiếu với sao kê: [[cash/bank-reconcile]].

# Liên quan
- Sổ: [[cash/bank-book]], [[cash/journal-payments]]. Công nợ: [[ap/ledger]].`;

g['cash/requests'] = `# Màn này dùng để làm gì
Lập đề nghị chi (thanh toán, tạm ứng…) và đề nghị thu tiền, gửi người có thẩm quyền duyệt, rồi kế toán lập phiếu chi / giấy báo nợ (hoặc phiếu thu / giấy báo có) từ đề nghị đã duyệt chỉ bằng một bấm. Đề nghị chưa ghi sổ; chỉ phiếu lập ra mới vào sổ quỹ, sổ tiền gửi và sổ cái.

# Trước khi bắt đầu
- Đối tượng, tài khoản chi tiết: [[gl/accounts]], [[ap/suppliers]], [[gl/employees]].
- Bộ phận, dự án, khoản mục phí (nếu dùng): [[gl/stat-codes]], [[gl/jobs]], [[gl/expense-items]]. Ngân sách: [[gl/budgets]].
- Duyệt nhiều cấp: khai quy trình ở [[sys/approval-rules]]; không có quy trình thì người có quyền duyệt đề nghị thu chi duyệt một cấp.
- Quyền: lập / sửa chứng từ để lập đề nghị; ghi sổ chứng từ để lập phiếu.

# Lập và gửi duyệt
1. Bấm Đề nghị chi hoặc Đề nghị thu.
2. Ghi Ngày đề nghị, Cần chi (thu) trước ngày, Người đề nghị, Đối tượng.
3. Chọn TK đối ứng — mặc định 331 (chi) / 131 (thu); không chọn được TK tiền 11x.
4. Ghi Số tiền (VND), Lý do; chọn Bộ phận (mã thống kê), Dự án (vụ việc), Khoản mục phí nếu cần.
5. Đính kèm hoá đơn, báo giá, bảng kê để người duyệt xem.
6. Bấm Lưu nháp, rồi chọn đề nghị trên lưới và bấm Gửi duyệt. Quy trình có bật tự gửi duyệt thì đề nghị được gửi ngay khi lưu.

# Duyệt, từ chối, lập phiếu
1. Người duyệt chọn đề nghị Chờ duyệt, bấm Duyệt hoặc Từ chối (bắt buộc ghi lý do). Cột Đang chờ duyệt cho biết cấp hiện tại và người / vai trò duyệt.
2. Đề nghị Đã duyệt: bấm Lập phiếu, chọn TK tiền (111x hoặc 112x; 112x thì chọn Tài khoản ngân hàng), Ngày chứng từ, bấm Lập và ghi sổ.
3. Phần mềm lập phiếu chi / giấy báo nợ (Nợ TK đề nghị / Có TK tiền) hoặc phiếu thu / giấy báo có (Nợ TK tiền / Có TK đề nghị), đã ghi sổ, mang theo đối tượng, vụ việc, mã thống kê, khoản mục phí; đề nghị chuyển sang Đã lập phiếu.
- Nhấp đúp đề nghị đã lập phiếu để mở phiếu; đề nghị nháp / bị từ chối thì mở để sửa.

# Các ô / cột chính
- Trạng thái: Nháp → Chờ duyệt → Đã duyệt / Từ chối → Đã lập phiếu; Đã huỷ. Phiếu đã lập bị xoá thì hiện "(phiếu đã xoá)" và được Lập phiếu lại.
- Số đề nghị tự cấp theo tháng.
- Dải ngân sách trên đề nghị chi: ngân sách kỳ, đã dùng, đề nghị này, còn lại hoặc số vượt — tính khi gửi duyệt.

# Phần mềm tự kiểm tra
- Phiếu lập từ đề nghị đã duyệt không phải duyệt lại, kể cả khi có quy trình duyệt phiếu chi / phiếu thu. Sửa tăng số tiền của phiếu quá số đề nghị thì phải duyệt.
- Số tiền lớn hơn 0, không có số lẻ; phải ghi lý do; hạn không trước ngày đề nghị.
- TK đối ứng phải là tài khoản chi tiết, không phải TK tiền; TK theo dõi đối tượng thì bắt buộc chọn đối tượng.
- Bộ phận / dự án phải thuộc phạm vi dữ liệu của người lập; mã thống kê, khoản mục phí phải đang dùng.
- Chỉ sửa, gửi duyệt đề nghị Nháp hoặc Từ chối; chỉ xoá đề nghị Nháp hoặc Đã huỷ; chỉ lập phiếu cho đề nghị Đã duyệt.
- Đề nghị chi vượt ngân sách: tuỳ thiết lập, phần mềm cảnh báo hoặc chặn; người có quyền vượt ngân sách ghi lý do để vẫn gửi.
- Phiếu lập ra qua đủ các kiểm tra của chứng từ (khoá sổ, tài khoản…).

# Lưu ý
! Đã gửi duyệt thì không thêm / xoá tệp đính kèm được nữa.
! Huỷ đề nghị đang chờ duyệt nhiều cấp là thu hồi lần duyệt đó.
- Đề nghị theo quy trình duyệt nhiều cấp cũng hiện ở [[overview/approvals]] để người duyệt xử lý.

# Liên quan
- Phiếu lập ra: [[cash/payments]], [[cash/bank-debit]], [[cash/receipts]], [[cash/bank-credit]].
- Tạm ứng nhân viên: [[cash/advances]].`;

g['cash/advances'] = `# Màn này dùng để làm gì
Theo dõi tiền tạm ứng của từng nhân viên (TK 141) đến một ngày: còn phải hoàn ứng, trong hạn, quá hạn; lập giấy thanh toán tạm ứng (mẫu 04-TT), thu hồi hoặc trừ lương số chi không hết, chi bù số chi quá, gửi thư nhắc hoàn ứng và xuất khoản trừ lương sang bảng lương HRM. Mọi chứng từ lập ở đây đều ghi sổ ngay.

# Trước khi bắt đầu
- Nhân viên có trong [[gl/employees]] (có email nếu muốn gửi thư nhắc).
- Số ngày hoàn ứng mặc định ở [[sys/settings]]; gửi thư cần cấu hình [[sys/mail]].
- Quyền: xem báo cáo để mở màn; ghi sổ chứng từ để thanh toán, thu hồi, gửi thư; lập / sửa chứng từ để gia hạn, huỷ giấy thanh toán.

# Xem tình hình tạm ứng
1. Chọn Đến ngày, bấm Xem. Tick Chỉ người quá hạn để lọc.
2. Dòng trên đầu báo tổng còn phải hoàn ứng, quá hạn, số người quá hạn và số ngày hoàn ứng mặc định.
3. Chọn một nhân viên: thẻ Khoản tạm ứng hiện từng chứng từ tạm ứng, hạn hoàn ứng (in đậm nếu là hạn ghi riêng), số đã hoàn ứng, số ngày quá hạn. Thẻ Giấy thanh toán tạm ứng năm liệt kê các giấy đã lập.

# Thanh toán tạm ứng
1. Chọn nhân viên, bấm Thanh toán tạm ứng (chưa chọn ai thì phần mềm hỏi chọn nhân viên — dùng khi người đó không còn tạm ứng, số đã chi được chi bù toàn bộ).
2. Mục I: tick các khoản tạm ứng được thanh toán (mặc định chọn hết).
3. Mục II: mỗi khoản đã chi một dòng — TK chi phí, Diễn giải, Tiền chưa thuế, Thuế suất, Tiền thuế GTGT (tự tính, sửa tay được), Vụ việc. Khoản có thuế ghi thêm ký hiệu, số, ngày hoá đơn, tên và mã số thuế người bán.
4. Mục III: chọn cách xử lý chênh lệch — chi không hết: Thu hồi tiền, Trừ vào lương hoặc Để lại theo dõi tiếp; chi quá: Chi bù cho nhân viên hoặc Chưa chi bù. Thu hồi / chi bù thì chọn TK tiền (và tài khoản ngân hàng nếu 112x).
5. Đính kèm hoá đơn, vé; bấm Lập và ghi sổ, rồi In giấy thanh toán (04-TT).
- Nút Thu hồi / trừ lương: xử lý số tạm ứng chưa chi mà không nhập khoản chi (chỉ bật khi nhân viên còn phải hoàn ứng).

# Hạch toán
- Khoản đã chi: phiếu kế toán Nợ TK chi phí / Có 141; thuế: Nợ 1331 / Có 141.
- Thu hồi: phiếu thu / giấy báo có Nợ 111 / 112 – Có 141. Trừ lương: phiếu kế toán Nợ 3341 – Có 141. Chi bù: phiếu chi / giấy báo nợ Nợ 141 – Có 111 / 112.
- Đối trừ đích danh vào các khoản tạm ứng đã chọn, hạn sớm trước.

# Việc khác
- Phiếu chi tạm ứng: mở [[cash/payments]] với dòng Nợ 141 điền sẵn. Đơn vị chia 141 thành nhiều tài khoản con thì ô TK Nợ để trống cho người lập chọn.
- Chuột phải khoản tạm ứng → Gia hạn / đặt hạn hoàn ứng: chỉ đổi cách tính quá hạn, không sửa bút toán.
- Nhắc hoàn ứng: xem trước thư, sửa địa chỉ nhận, bấm Gửi thư; lịch sử gửi hiện bên dưới.
- Trừ lương → HRM: chọn Tháng lương, ghi Mã khấu trừ (bắt buộc, theo danh mục khấu trừ HRM), bấm Tải tệp gán khấu trừ. Xuất lại cả tháng không cộng trùng.
- Chuột phải giấy thanh toán: In, xem chứng từ, tệp đính kèm, Huỷ giấy thanh toán (xoá các chứng từ đã lập).

# Phần mềm tự kiểm tra
- Dòng chi: phải có TK, không phải TK tiền 11x, TK tạm ứng hay 133 (thuế nhập ở cột Tiền thuế); số tiền không âm, không số lẻ; thuế suất chỉ 0%, 5%, 8%, 10%; có tiền thuế thì phải chọn thuế suất; số hoá đơn chỉ ghi khi có thuế.
- Chi không hết thì không chọn chi bù; chi quá thì không thu hồi / trừ lương được.
- Khoản tạm ứng đã chọn không còn phải hoàn ứng tại ngày thanh toán: tải lại danh sách.
- Gửi thư: nhân viên phải có email hợp lệ và có khoản quá hạn.

# Lưu ý
! Huỷ giấy thanh toán sẽ xoá cả phiếu kế toán chi phí và chứng từ chênh lệch.
! Trừ lương mà bảng lương lập ở HRM: nhớ đưa khoản trừ vào bảng lương để số thực lĩnh khớp.

# Liên quan
- Sổ chi tiết TK 141 của nhân viên: [[gl/account-ledger]] (chuột phải dòng nhân viên).`;

g['cash/receipt-from-invoices'] = `# Màn này dùng để làm gì
Thu tiền của một khách hàng theo các hoá đơn bán còn nợ: chọn hoá đơn, ghi số thu lần này, phần mềm lập một phiếu thu (hoặc giấy báo có nếu thu vào ngân hàng) đã ghi sổ, Nợ TK tiền / Có 131 từng hoá đơn, đồng thời đối trừ đích danh tiền vào đúng các hoá đơn đã chọn. Tuổi nợ và sổ công nợ phải thu cập nhật theo.

# Trước khi bắt đầu
- Khách hàng có hoá đơn bán đã ghi sổ còn nợ trên TK 131 (hoặc hoá đơn số dư đầu kỳ chi tiết theo hoá đơn).
- Thu qua ngân hàng: tài khoản ngân hàng đã khai ở [[cash/bank-accounts]].
- Quyền: ghi sổ chứng từ.

# Các bước thực hiện
1. Chọn Khách hàng — lưới hiện các hoá đơn còn nợ: chứng từ, số hoá đơn, ngày, hạn, số tiền, đã thu, còn nợ, số ngày quá hạn (dòng quá hạn tô màu).
2. Chọn TK tiền: 111x thì lập phiếu thu; 112x thì hiện ô Ngân hàng để chọn tài khoản ngân hàng và lập giấy báo có.
3. Chọn Ngày; ghi Diễn giải (trống thì phần mềm ghi "Thu tiền N hoá đơn").
4. Tick hoá đơn cần thu — số Thu lần này tự điền bằng số còn nợ; sửa nhỏ hơn nếu khách trả một phần. Tick ô đầu cột để chọn tất cả.
5. Bấm Lập phiếu thu (hoặc Lập giấy báo có) — nút hiện tổng số tiền. Phần mềm báo số chứng từ vừa lập và tải lại danh sách.
- Bấm số chứng từ ở cột Chứng từ để xem hoá đơn gốc.

# Phần mềm tự kiểm tra
- Chưa chọn hoá đơn nào hoặc số thu bằng 0: không lập.
- Số tiền VND không có số lẻ; số thu mỗi hoá đơn không vượt số còn nợ.
- TK tiền phải là 111x hoặc 112x; TK 112x phải chọn tài khoản ngân hàng.
- Chứng từ lập ra qua đủ các kiểm tra như lập tay (khoá sổ, tài khoản…).

# Lưu ý
! Chứng từ lập ra là VND và ghi sổ ngay; muốn sửa thì mở ở [[cash/receipts]] hoặc [[cash/bank-credit]].
- Dòng ghi chú cuối bảng báo phần số dư đầu kỳ chưa chi tiết theo hoá đơn — thu phần này bằng phiếu thu thường.
- Đã thu tiền trước rồi, muốn trừ vào hoá đơn sau: dùng [[ar/settlements]].

# Liên quan
- [[ar/aging]], [[ar/ledger]], [[cash/cash-book]], [[cash/bank-book]].`;

g['cash/payment-from-invoices'] = `# Màn này dùng để làm gì
Trả tiền cho một nhà cung cấp theo các hoá đơn mua còn nợ: chọn hoá đơn, ghi số trả lần này, phần mềm lập một phiếu chi (hoặc giấy báo nợ nếu trả qua ngân hàng) đã ghi sổ, Nợ 331 / Có TK tiền từng hoá đơn, đồng thời đối trừ đích danh vào đúng các hoá đơn đã chọn. Tuổi nợ và sổ công nợ phải trả cập nhật theo.

# Trước khi bắt đầu
- Nhà cung cấp có hoá đơn mua đã ghi sổ còn nợ trên TK 331 (hoặc hoá đơn số dư đầu kỳ chi tiết theo hoá đơn).
- Trả qua ngân hàng: tài khoản ngân hàng ở [[cash/bank-accounts]].
- Quyền: ghi sổ chứng từ.

# Các bước thực hiện
1. Chọn Nhà cung cấp — lưới hiện các hoá đơn còn nợ: chứng từ, số hoá đơn, ngày, hạn, số tiền, đã trả, còn nợ, quá hạn.
2. Chọn TK tiền: 111x lập phiếu chi; 112x hiện ô Ngân hàng và lập giấy báo nợ.
3. Chọn Ngày, ghi Diễn giải (trống thì ghi "Trả tiền N hoá đơn").
4. Tick hoá đơn cần trả — Trả lần này tự điền bằng số còn nợ; sửa nếu trả một phần.
5. Bấm Lập phiếu chi (hoặc Lập giấy báo nợ).

# Phần mềm tự kiểm tra
- Hoá đơn có nhãn Chặn thanh toán (hoá đơn mua lệch đơn mua) không chọn được; người có quyền gỡ chặn ở [[purchase/invoices]] trước khi trả.
- Chưa chọn hoá đơn: không lập. Số tiền VND không có số lẻ; số trả không vượt số còn nợ của hoá đơn.
- TK tiền phải là 111x hoặc 112x; 112x phải chọn tài khoản ngân hàng.
- Chứng từ lập ra qua đủ các kiểm tra như lập tay (khoá sổ…).

# Lưu ý
! Chứng từ lập ra là VND và ghi sổ ngay; sửa ở [[cash/payments]] hoặc [[cash/bank-debit]].
- Phần số dư đầu kỳ chưa chi tiết theo hoá đơn (ghi chú cuối bảng): trả bằng phiếu chi thường.
- Trả qua ngân hàng theo lô: sau khi lập giấy báo nợ, xuất tệp lệnh chi ở [[cash/payment-orders]].
- Đã ứng trước, muốn trừ vào hoá đơn: [[ap/settlements]].

# Liên quan
- [[ap/aging]], [[ap/ledger]], [[cash/cash-book]], [[cash/bank-book]].`;

g['cash/print-batch'] = `# Màn này dùng để làm gì
In một lượt nhiều chứng từ cùng loại trong khoảng ngày thành một tệp PDF: phiếu thu, phiếu chi, giấy báo có, giấy báo nợ hoặc phiếu kế toán. Mỗi chứng từ một trang theo mẫu in của loại đó (phiếu thu / chi khổ A5). Dùng để in đóng tập chứng từ cuối tháng.

# Các bước thực hiện
1. Chọn Loại chứng từ.
2. Chọn Từ ngày, Đến ngày (mặc định tháng hiện tại; lọc theo ngày chứng từ).
3. Tick Chỉ chứng từ đã ghi sổ (mặc định bật) — bỏ tick để in cả chứng từ nháp.
4. Tick Mẫu song ngữ (Việt – Anh) hoặc In 2 liên nếu cần.
5. Bấm In thành một tệp PDF. Chứng từ xếp theo ngày, số chứng từ.

# Phần mềm tự kiểm tra
- Từ ngày phải nhỏ hơn hoặc bằng đến ngày.
- Không có chứng từ nào trong khoảng: báo lỗi.
- Tối đa 500 chứng từ một lần — thu hẹp khoảng ngày nếu vượt.
- Mỗi lần in được tính vào hạn mức xuất tệp trong ngày của người dùng (nếu quản trị có đặt).

# Liên quan
- In từng chứng từ: [[cash/receipts]], [[cash/payments]], [[cash/bank-credit]], [[cash/bank-debit]], [[gl/journal-vouchers]].`;

g['cash/payment-orders'] = `# Màn này dùng để làm gì
Gom các giấy báo nợ chi từ một tài khoản ngân hàng thành một tệp lệnh chi XML theo chuẩn ISO 20022 (pain.001.001.03) để nộp lên ngân hàng điện tử ở chức năng chuyển tiền theo lô / tải tệp. Số tham chiếu của mỗi giao dịch là số chứng từ, nên khi nhập sao kê camt.053 ở [[cash/bank-reconcile]] dòng sao kê tự khớp đúng chứng từ. Màn này không lập hay sửa bút toán.

# Trước khi bắt đầu
- Tài khoản ngân hàng (VNĐ hoặc ngoại tệ, không phải gửi vàng) có số tài khoản: [[cash/bank-accounts]].
- Người nhận có số tài khoản và tên ngân hàng trong danh mục đối tượng: [[ap/suppliers]], [[gl/employees]].
- Đã lập giấy báo nợ ghi tài khoản ngân hàng đó: [[cash/bank-debit]].
- Quyền: ghi sổ chứng từ để xuất.

# Các bước thực hiện
1. Chọn Tài khoản, khoảng Chứng từ từ … đến, bấm Xem.
2. Lưới liệt kê chứng từ chi từ tài khoản này (Có TK tiền gửi, cùng loại tiền): người nhận, số tài khoản, ngân hàng, số tiền, nội dung và cột Kiểm tra. Chứng từ nháp có ghi "(nháp)".
3. Chứng từ hợp lệ, đã ghi sổ, chưa xuất lần nào được chọn sẵn (chứng từ nháp phải tự chọn); bỏ chọn chứng từ chưa muốn chi.
4. Chọn Ngày ngân hàng chi.
5. Bấm Xuất lệnh chi — tải về tệp XML; nộp tệp ở ngân hàng điện tử.
6. Phần Các lần đã xuất: mã lệnh, ngày chi, số giao dịch, tổng tiền, số đã khớp sao kê; bấm Tải để lấy lại tệp.

# Phần mềm tự kiểm tra
- Cột Kiểm tra báo lỗi chặn xuất: số tiền không lớn hơn 0 hoặc quá số lẻ của loại tiền; thiếu tên người nhận; người nhận chưa có số tài khoản hoặc tên ngân hàng; số chứng từ dài quá 35 ký tự.
- Tài khoản ngân hàng chưa có số tài khoản: không xuất được.
- Chứng từ không chi từ tài khoản đã chọn: không xuất được. Tối đa 2.000 chứng từ một lệnh.

# Lưu ý
! Chứng từ đã xuất trước đó hiện "đã xuất" kèm mã lệnh; xuất lại có thể làm ngân hàng chi hai lần — phần mềm hỏi xác nhận.
! Nên ghi sổ giấy báo nợ trước khi xuất; màn vẫn liệt kê cả chứng từ nháp.
- Tên, nội dung trong tệp được bỏ dấu tiếng Việt.

# Liên quan
- [[cash/bank-reconcile]], [[cash/bank-book]], [[cash/payment-from-invoices]].`;

g['cash/voucher-import'] = `# Màn này dùng để làm gì
Nhập hàng loạt phiếu thu, phiếu chi, giấy báo có, giấy báo nợ, phiếu kế toán từ tệp Excel. Mỗi dòng Excel là một dòng hạch toán; phần mềm gộp thành chứng từ, chạy đủ các kiểm tra như khi lập tay, cho xem trước rồi mới ghi. Chứng từ nhập xong xem ở màn của từng loại.

# Trước khi bắt đầu
- Đối tượng, vụ việc, khoản mục phí, mã thống kê ghi theo mã đã có trong danh mục.
- Giấy báo có / nợ: tài khoản ngân hàng đã khai ở [[cash/bank-accounts]].
- Quyền: lập / sửa chứng từ; muốn ghi sổ luôn thì cần quyền ghi sổ chứng từ.

# Các bước thực hiện
1. Bấm Tải tệp mẫu. Trang Huong dan trong tệp giải thích từng cột; cột bắt buộc tô màu. Xoá các dòng ví dụ trước khi nhập.
2. Điền chứng từ: Loại chứng từ (PT, PC, BC, BN, PK hoặc ghi chữ), Ngày chứng từ, Số tiền là bắt buộc.
3. Bấm Chọn tệp Excel…, tick hoặc bỏ Ghi sổ luôn.
4. Bấm Kiểm tra — phần mềm chạy thử rồi huỷ, hiện kết quả từng chứng từ: Hợp lệ, Lưu ý hoặc Lỗi, kèm dòng Excel và ghi chú cần sửa.
5. Sửa tệp, chọn lại, Kiểm tra lại đến khi không còn lỗi.
6. Bấm Nhập vào phần mềm. Bấm số chứng từ ở kết quả để mở chứng từ vừa nhập.

# Các ô / cột chính
- Số chứng từ: các dòng cùng loại, cùng số gộp thành một chứng từ nhiều dòng; để trống thì mỗi dòng một chứng từ, số tự cấp.
- TK Nợ / TK Có: phiếu thu, báo có ghi TK tiền ở TK Nợ, TK đối ứng ở TK Có; phiếu chi, báo nợ ngược lại. TK tiền để trống: phiếu thu / chi lấy 1111, báo có / nợ lấy TK của tài khoản ngân hàng. Phiếu kế toán cần cả TK Nợ và TK Có.
- Tài khoản ngân hàng: mã hoặc số tài khoản; trống thì lấy theo TK 112x đã ghi, hoặc tài khoản duy nhất của đơn vị.
- Mã đối tượng: bắt buộc với TK theo dõi đối tượng (131, 331, 141…). Người nộp / nhận: ghi lên phiếu.
- Diễn giải: dòng đầu của chứng từ dùng làm lý do thu / chi.
- Loại tiền, Tỷ giá: trống là VND; ngoại tệ thì bắt buộc tỷ giá.
- Thuế suất GTGT, Giá trị chưa thuế: chỉ ở dòng thuế Nợ 133 / Có 3331.

# Phần mềm tự kiểm tra
- Tệp tối đa 10 MB, đủ cột bắt buộc, có dòng dữ liệu.
- Các dòng cùng một chứng từ phải cùng ngày chứng từ, ngày hạch toán, tài khoản ngân hàng, loại tiền, tỷ giá và chỉ một TK tiền.
- Phiếu thu / chi phải ghi TK tiền mặt 111x, báo có / nợ phải ghi TK tiền gửi 112x.
- Số chứng từ đã có trong phần mềm hoặc dài quá 30 ký tự: lỗi.
- Mã đối tượng, vụ việc, khoản mục phí, mã thống kê, tài khoản ngân hàng không có: lỗi.
- Cùng các kiểm tra như lập tay: khoá sổ, tài khoản chi tiết, bắt buộc đối tượng…
- Chứng từ thuộc quy trình duyệt ([[sys/approval-rules]]) được báo ngay ở bước Kiểm tra. Khi tick Ghi sổ luôn: quy trình bật tự gửi duyệt thì chứng từ lưu nháp và gửi duyệt, các chứng từ khác vẫn ghi sổ; không bật thì dòng báo lỗi — bỏ Ghi sổ luôn để nhập nháp rồi gửi duyệt.
- Lưu ý (vẫn cho nhập): đã có chứng từ cùng loại, cùng ngày, cùng số tiền và cùng đối tượng hoặc diễn giải — có thể trùng.

# Lưu ý
! Chỉ cần một chứng từ lỗi là không ghi chứng từ nào; sửa hết lỗi rồi nhập lại cả tệp.
- Lịch sử các lần nhập: nút lịch sử trên thanh công cụ hoặc [[sys/import-history]].

# Liên quan
- [[cash/receipts]], [[cash/payments]], [[cash/bank-credit]], [[cash/bank-debit]], [[gl/journal-vouchers]].`;

g['cash/flow'] = `# Màn này dùng để làm gì
Sơ đồ quy trình của phân hệ Tiền: nhân viên lập đề nghị thu / chi hoặc tạm ứng; kế toán lập phiếu thu, chi, giấy báo; định kỳ đối chiếu sao kê, kiểm kê quỹ và xem số dư. Bấm vào một ô để mở màn tương ứng; ô mờ là màn bạn chưa được cấp quyền.

# Các bước thực hiện
1. Đề nghị, phê duyệt: [[cash/requests]] (đề nghị thu chi, gửi duyệt nhiều cấp), [[cash/advances]] (tạm ứng, hoàn ứng), [[overview/approvals]].
2. Thu, chi tiền mặt và ngân hàng: [[cash/receipts]], [[cash/payments]], [[cash/bank-credit]], [[cash/bank-debit]]; chuyển khoản theo lô qua [[cash/payment-orders]].
3. Đối chiếu, kiểm kê: [[cash/bank-reconcile]] (sao kê ngân hàng), [[cash/cash-count]] (kiểm kê quỹ), [[cash/bank-confirm]] (xác nhận số dư), [[cash/fx-out-rate]] (tỷ giá xuất quỹ ngoại tệ).
4. Sổ, số dư: [[cash/cash-book]], [[cash/bank-book]], [[cash/balances]], [[cash/daily-balances]], [[cash/forecast]].

# Báo cáo, sổ sách
- [[cash/journal-receipts]], [[cash/journal-payments]], [[cash/account-daily]].
- Tiền vay, cho vay: [[cash/loans]], [[cash/loan-schedule]], [[cash/lendings]], [[cash/lending-schedule]].

# Danh mục, khai báo
- [[cash/bank-accounts]], [[cash/currencies]], [[cash/loan-contracts]], [[cash/lending-contracts]], [[cash/recurring]].

# Lưu ý
- Thu, trả theo hoá đơn: [[cash/receipt-from-invoices]], [[cash/payment-from-invoices]]. Nhập nhiều chứng từ từ Excel: [[cash/voucher-import]].
- Quy trình công nợ: [[ar/flow]], [[ap/flow]].`;

g['cash/bank-reconcile'] = `# Màn này dùng để làm gì
Nhập sao kê từng tài khoản ngân hàng, khớp giao dịch trên sao kê với chứng từ đã ghi sổ trên TK tiền gửi (112x) của tài khoản đó, lập giấy báo có / báo nợ cho giao dịch sổ chưa có (phí, lãi, khách chuyển khoản…) và đối chiếu số dư sổ với số dư cuối sao kê. Dùng được cho tài khoản VNĐ, ngoại tệ (so theo nguyên tệ) và vàng gửi ngân hàng (so theo khối lượng).

# Trước khi bắt đầu
- Tài khoản ngân hàng đã khai, đang sử dụng, gắn đúng TK 112x và loại tiền: [[cash/bank-accounts]].
- Tài khoản ngoại tệ / vàng: có tỷ giá hoặc giá vàng ở [[cash/currencies]] để lập chứng từ cho tiền vào.
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để nhập sao kê, khớp, bỏ khớp, xoá sao kê; ghi sổ chứng từ để lập chứng từ từ sao kê.

# Nhập sao kê
1. Chọn Tài khoản (ngân hàng) trên thanh công cụ.
2. Bấm Nhập sao kê (Excel, PDF, MT940, camt.053), chọn tệp tải từ ngân hàng điện tử: Excel .xlsx, PDF (bản quét chỉ đọc được nếu máy chủ có nhận dạng chữ), MT940 (.sta, .mt940, .940, .txt), XML camt.053 / .052 / .054, hoặc ZIP gồm nhiều tệp camt.
3. Tệp Excel: phần mềm tự nhận các cột Ngày, Diễn giải, Số tham chiếu, Đối tác, Ghi nợ / Ghi có (hoặc Số tiền), Số dư. Chưa có tệp thì bấm Tệp mẫu để lấy mẫu.
4. Phần mềm tự khớp ngay khi nhập. Ô Sao kê liệt kê các sao kê đã nhập (khoảng ngày, số dòng đã khớp / tổng).

# Khớp và lập chứng từ
1. Bảng trái Sao kê ngân hàng: cột Tình trạng là Tự khớp, Khớp tay, Đã lập chứng từ hoặc Chưa khớp (chữ đỏ). Bảng phải: chứng từ trên sổ chưa khớp dòng sao kê nào.
2. Khớp tay: chọn một dòng sao kê chưa khớp và một chứng từ bên phải, bấm Khớp 2 dòng đã chọn.
3. Bấm Tự khớp để chạy lại phần khớp tự động cho các dòng còn lại.
4. Bỏ khớp: bấm chuột phải vào dòng sao kê → Bỏ khớp.
5. Giao dịch chưa có chứng từ: bấm Lập chứng từ cho dòng chưa có (đang chọn một dòng chưa khớp thì chỉ lập cho dòng đó, không thì cho mọi dòng chưa khớp), hoặc chuột phải → Lập chứng từ cho dòng này. Trong hộp thoại, kiểm tra TK đối ứng, Đối tượng, Diễn giải (tài khoản ngoại tệ / vàng có thêm ô Tỷ giá / Giá vàng), bỏ tích dòng không lập, rồi bấm Lập và ghi sổ.

# Các ô / cột chính
- Bốn ô tổng: Số dư trên sổ + Trên sao kê, chưa ghi sổ − Trên sổ, chưa có trên sao kê, so với Số dư cuối sao kê; còn lệch thì hiện số lệch (sao kê không có số dư thì không so được).
- TK đối ứng gợi ý theo diễn giải sao kê: phí ngân hàng 6427, lãi tiền gửi 515, lãi vay 635; còn lại tiền vào 131, tiền ra 331 (cần chọn đối tượng). Sửa nếu khác.
- Chứng từ lập từ sao kê: tiền vào → giấy báo có (Nợ TK tiền gửi / Có TK đối ứng), tiền ra → giấy báo nợ (Nợ TK đối ứng / Có TK tiền gửi), ghi sổ ngay, ngày chứng từ là ngày giao dịch, dòng sao kê được khớp luôn.
- Ngoại tệ / vàng: chứng từ ghi bằng loại tiền của tài khoản; tiền vào mặc định theo tỷ giá (giá vàng) danh mục ngày giao dịch, tiền ra theo tỷ giá ghi sổ bình quân của tài khoản.

# Phần mềm tự kiểm tra
- Tự khớp: cùng số tiền, cùng chiều, ngày lệch tối đa 5 ngày (ưu tiên lệch ít ngày, rồi diễn giải có số chứng từ / tên đối tượng). Chứng từ đã xuất lệnh chi ở [[cash/payment-orders]] được khớp trước theo số tham chiếu.
- Mỗi chứng từ chỉ khớp một dòng sao kê; khớp tay phải cùng số tiền (khối lượng) với chứng từ trên TK tiền gửi; dòng đã khớp phải bỏ khớp trước khi khớp lại.
- Sao kê có từ một nửa số giao dịch trở lên trùng ngày, số tiền, số tham chiếu với sao kê đã nhập thì bị từ chối — xoá sao kê cũ nếu muốn nhập lại.
- Sao kê khác loại tiền với tài khoản ngân hàng thì bị từ chối; số tài khoản trên sao kê khác thì chỉ cảnh báo.
- TK đối ứng không được để trống và không được là TK 112x.
- Tháng đã khoá sổ thì không lập được chứng từ — mở khoá ở [[gl/periods]].

# Lưu ý
! Sao kê PDF đọc theo bố cục chung (số tiền tính theo chênh lệch số dư) — đối chiếu số dư đầu / cuối và vài giao dịch với bản PDF trước khi dùng.
! Xoá sao kê (nút thùng rác) không xoá các chứng từ đã lập từ sao kê.
- Nhấp đúp dòng đã khớp (hoặc chứng từ bên phải) để xem / in chứng từ. Hai bảng xuất Excel được.
- Chuyển tiền giữa hai tài khoản ngân hàng: lập giấy báo nợ / báo có riêng ở [[cash/bank-debit]], [[cash/bank-credit]].

# Liên quan
- Sổ tiền gửi: [[cash/bank-book]]. Xác nhận số dư cuối kỳ: [[cash/bank-confirm]].
- Số dư: [[cash/balances]].`;

g['cash/cash-count'] = `# Màn này dùng để làm gì
Lập bảng kiểm kê quỹ tiền mặt: đếm tiền theo mệnh giá, so với số dư sổ quỹ tại ngày kiểm kê, in bảng kiểm kê và lập phiếu xử lý chênh lệch. Quỹ VNĐ (TK 1111) in theo mẫu 08a-TT; quỹ ngoại tệ (TK 1112) và quỹ vàng tiền tệ (TK 1113) in theo mẫu 08b-TT, mỗi bảng một loại tiền / một loại vàng. Tiền thừa đưa vào Có 3381, tiền thiếu đưa vào Nợ 1381 chờ xử lý.

# Trước khi bắt đầu
- Các chứng từ thu, chi đến ngày kiểm kê đã ghi sổ: [[cash/receipts]], [[cash/payments]].
- Quỹ ngoại tệ / vàng: loại tiền, loại vàng và tỷ giá / giá vàng đã khai ở [[cash/currencies]].
- Quyền: lập / sửa chứng từ để lập, sửa, xoá bảng và lập phiếu xử lý; có quyền ghi sổ thì phiếu được ghi sổ luôn, không thì lưu nháp.

# Các bước thực hiện
1. Bấm Bảng kiểm kê mới.
2. Chọn Ngày kiểm kê, Giờ, TK quỹ (TK tiền mặt chi tiết 111x). TK 1112 / 1113 hiện thêm ô Loại tiền / Loại vàng (trong ngoặc là số đang còn trên quỹ).
3. Phần mềm tự lấy số dư sổ quỹ đến hết ngày kiểm kê (dòng I).
4. Nhập Số tờ cho từng mệnh giá (vàng: Số cái theo khối lượng một miếng / nhẫn). Thiếu mệnh giá thì gõ vào ô Mệnh giá khác (Khối lượng khác) và bấm Thêm.
5. Xem phần Kết quả: II. Số kiểm kê thực tế, III. Chênh lệch (I − II) — dương là thiếu, âm là thừa.
6. Ghi Ban kiểm kê (Họ tên, Chức vụ, Đại diện; bấm Thêm người nếu cần), Lý do thừa / thiếu, Kết luận sau khi kiểm kê.
7. Bấm Lưu — phần mềm cấp số bảng.
8. Bấm In bảng kiểm kê (08a-TT hoặc 08b-TT) để in PDF.
9. Có chênh lệch: bấm Lập phiếu xử lý chênh lệch và xác nhận.

# Các ô / cột chính
- Tỷ giá quy đổi chênh lệch (ngoại tệ) / Giá quy đổi chênh lệch (vàng): đổi phần chênh lệch ra VNĐ, cũng là tỷ giá của phiếu xử lý. Mặc định tỷ giá ghi sổ bình quân của quỹ; bấm vào số bên cạnh để chọn ghi sổ bình quân hoặc tỷ giá (giá vàng) danh mục.
- Phiếu xử lý: thừa lập phiếu thu Nợ TK quỹ / Có 3381; thiếu lập phiếu chi Nợ 1381 / Có TK quỹ. Ngoại tệ / vàng: phiếu ghi bằng nguyên tệ / khối lượng theo tỷ giá quy đổi của bảng.
- Lưới bên trái: Số, Ngày, Thực tế, Chênh lệch (thiếu / thừa / khớp), Phiếu xử lý. Bấm một dòng để mở bảng.

# Phần mềm tự kiểm tra
- Chỉ kiểm kê TK tiền mặt chi tiết 111x; TK 1111 chỉ VNĐ, ngoại tệ ở TK 1112, vàng tiền tệ ở TK 1113.
- Mệnh giá phải lớn hơn 0, không trùng nhau; VNĐ là số nguyên đồng; số tờ / số cái không âm. Ban kiểm kê tối đa 10 người.
- Tỷ giá quy đổi lớn hơn 0, tối đa 4 số lẻ; quỹ ngoại tệ / vàng có chênh lệch mà không có tỷ giá thì phải nhập.
- Còn chứng từ tiền mặt chưa ghi sổ đến ngày kiểm kê thì màn cảnh báo — số dư sổ chưa tính các chứng từ này.
- Sổ quỹ đổi sau khi lập bảng thì màn báo và không cho lập phiếu xử lý — bấm Lưu để cập nhật số dư trước.
- Không chênh lệch thì không lập phiếu; mỗi bảng chỉ một phiếu xử lý.
- Đã lập phiếu xử lý thì không sửa, không xoá bảng được — xoá phiếu đó trước.

# Lưu ý
! 3381 / 1381 chỉ là tài khoản chờ xử lý: khi có quyết định xử lý thì hạch toán tiếp bằng [[gl/journal-vouchers|phiếu kế toán]].
- Quỹ ngoại tệ: hai TK chờ xử lý này không đánh giá lại tỷ giá cuối kỳ.
- Bấm số phiếu ở đầu bảng để mở phiếu xử lý. Lưới xuất Excel được.

# Liên quan
- Sổ quỹ: [[cash/cash-book]]. Số dư: [[cash/balances]].`;

g['cash/fx-out-rate'] = `# Màn này dùng để làm gì
Tính lại tỷ giá xuất quỹ (tỷ giá ghi sổ bình quân) cho các chứng từ ngoại tệ khi đơn vị ghi theo tỷ giá ghi sổ. Màn cho biết cách ghi tỷ giá đang dùng, từ ngày nào cần tính lại theo từng loại tiền, lần tính gần nhất, và mở hộp tính lại: xem trước rồi ghi lại sổ cái, lập lại dòng chênh lệch tỷ giá 515 / 635.

# Trước khi bắt đầu
- Cách ghi tỷ giá chọn ở [[sys/settings]]. Đơn vị ghi theo tỷ giá giao dịch thì màn chỉ hiện thông báo — chênh lệch tỷ giá đánh giá lại cuối kỳ ở [[gl/period-end]].
- Quyền: ghi sổ chứng từ để bấm Tính tỷ giá xuất quỹ.

# Các bước thực hiện
1. Xem khung trạng thái: "Cần tính lại từ ngày …" (chữ đỏ) kèm từng loại tiền và ngày, hoặc "Tỷ giá ghi sổ đã tính đủ".
2. Bấm Tính tỷ giá xuất quỹ (tính mọi loại tiền từ ngày cần tính lại), hoặc bấm vào một loại tiền trong khung trạng thái để chỉ tính loại đó.
3. Hộp Tính lại tỷ giá ghi sổ tự xem trước. Sửa Từ ngày hạch toán, Đến ngày (trống = đến chứng từ cuối), Loại tiền nếu cần rồi bấm Xem trước.
4. Kiểm tra danh sách chứng từ sẽ đổi: VNĐ các dòng cũ / mới, Chênh lệch cũ / mới (lãi / lỗ). Bấm số chứng từ để mở xem.
5. Bấm Tính lại và xác nhận.

# Cách phần mềm tính
- Chạy lần lượt các chứng từ ngoại tệ (tiền, tổng hợp, mua, bán) từ ngày chọn theo thứ tự ngày hạch toán: quy đổi lại vế chi tiền ngoại tệ, thu hồi phải thu, trả nợ phải trả theo tỷ giá ghi sổ tại thời điểm đó, lập lại dòng chênh lệch 515 / 635 và ghi lại sổ cái.
- Dấu "cần tính lại" tự đặt khi sửa, xoá, huỷ hoặc ghi lùi ngày chứng từ ngoại tệ có chứng từ ngoại tệ sau nó. Các loại tiền độc lập, tính lại riêng được.
- Xem trước không thay đổi dữ liệu.

# Phần mềm tự kiểm tra
- Đơn vị đang dùng tỷ giá giao dịch thì không có gì để tính lại.
- Từ ngày phải nhỏ hơn hoặc bằng Đến ngày.
- Mỗi lúc chỉ một người tính lại cho một đơn vị.
- Chứng từ cần tính lại nằm trong tháng đã khoá sổ thì báo lỗi — mở khoá ở [[gl/periods]] hoặc tính lại từ ngày sau kỳ khoá sổ.
- Chứng từ không tính lại được (vd bút toán huỷ đã bị sửa) hiện ở dòng Không tính lại để kiểm tra tay.

# Lưu ý
! Đã có chứng từ đánh giá tỷ giá cuối kỳ lập trên số dư cũ thì phần mềm báo các tháng đó — chạy lại bước đánh giá tỷ giá ở [[gl/period-end]].
! Có người lưu / sửa chứng từ ngoại tệ trong lúc đang tính thì kết quả có thể chưa gồm chúng — phần mềm báo và giữ dấu cần tính lại.
- Sau khi lưu, ghi sổ, xoá chứng từ ngoại tệ có ngày cũ, phần mềm thường mời tính lại ngay; bấm Để sau thì làm ở màn này.

# Liên quan
- Chứng từ ngoại tệ: [[cash/payments]], [[cash/bank-debit]].
- Tiền tệ và tỷ giá: [[cash/currencies]].`;

g['cash/bank-confirm'] = `# Màn này dùng để làm gì
Lập bảng xác nhận số dư tiền gửi: đối chiếu số dư TK tiền gửi trên sổ với thư xác nhận / sao kê của ngân hàng (cuối tháng, cuối năm, khi kiểm toán), in bảng đối chiếu và lập chứng từ đưa chênh lệch chưa rõ nguyên nhân vào 1388 / 3388 theo số của ngân hàng. Dùng cho tài khoản VNĐ, ngoại tệ (so theo nguyên tệ) và vàng gửi ngân hàng TK 1123 (so theo khối lượng).

# Trước khi bắt đầu
- Tài khoản ngân hàng đã khai, đang sử dụng: [[cash/bank-accounts]].
- Chứng từ ngân hàng đến ngày xác nhận đã ghi sổ; nên đối chiếu sao kê trước ở [[cash/bank-reconcile]].
- Ngoại tệ / vàng: có tỷ giá / giá vàng ở [[cash/currencies]].
- Quyền: lập / sửa chứng từ để lập, sửa, xoá bảng và lập chứng từ xử lý; có quyền ghi sổ thì chứng từ được ghi sổ luôn, không thì lưu nháp.

# Các bước thực hiện
1. Bấm Bảng xác nhận mới.
2. Chọn Ngày xác nhận và Tài khoản NH; ghi Căn cứ (số thư xác nhận / sao kê của ngân hàng).
3. Phần mềm tự lấy dòng I. Số dư theo sổ kế toán đến hết ngày xác nhận.
4. Nhập dòng II. Số dư theo xác nhận của ngân hàng (ngoại tệ: nguyên tệ; vàng: khối lượng).
5. Xem dòng III. Chênh lệch (I − II): sổ hơn / sổ kém / khớp.
6. Ghi Lý do chênh lệch, Kết luận. Bấm Lưu — phần mềm cấp số bảng.
7. Bấm In bảng đối chiếu để in PDF.
8. Có chênh lệch: bấm Lập chứng từ xử lý chênh lệch và xác nhận.

# Các ô / cột chính
- Tỷ giá quy đổi chênh lệch / Giá quy đổi chênh lệch (đ/đơn vị): chỉ hiện với ngoại tệ, vàng. Mặc định tỷ giá ghi sổ bình quân; bấm số bên cạnh để chọn ghi sổ bình quân hoặc tỷ giá (giá vàng) danh mục.
- Chứng từ xử lý: sổ lớn hơn ngân hàng lập giấy báo nợ Nợ 1388 / Có TK tiền gửi; sổ nhỏ hơn lập giấy báo có Nợ TK tiền gửi / Có 3388. Ngoại tệ / vàng ghi bằng loại tiền của tài khoản theo tỷ giá quy đổi.
- Lưới bên trái: Số, Ngày, Tài khoản, Ngân hàng, Chênh lệch, Chứng từ. Bấm một dòng để mở bảng.

# Phần mềm tự kiểm tra
- Số dư ngân hàng xác nhận không âm; VNĐ không có số lẻ, ngoại tệ / vàng tối đa 2 số lẻ (theo danh mục tiền tệ).
- Tỷ giá quy đổi lớn hơn 0, tối đa 4 số lẻ; có chênh lệch mà chưa có tỷ giá thì phải nhập.
- Còn chứng từ trên TK tiền gửi chưa ghi sổ đến ngày xác nhận thì màn cảnh báo.
- TK tiền gửi dùng chung cho nhiều tài khoản ngân hàng thì màn cảnh báo: số dư sổ là tổng của TK.
- Sổ tiền gửi đổi sau khi lập bảng thì không lập được chứng từ xử lý — bấm Lưu để cập nhật số dư trước.
- Không chênh lệch thì không lập chứng từ; mỗi bảng chỉ một chứng từ xử lý; đã lập thì không sửa, không xoá bảng được — xoá chứng từ đó trước.

# Lưu ý
! 1388 / 3388 chỉ là nơi tạm ghi chênh lệch chưa rõ nguyên nhân; tìm ra nguyên nhân thì hạch toán tiếp từ 1388 / 3388.
! Nên mở TK 112x chi tiết riêng cho từng tài khoản ngân hàng để số dư sổ so được với từng thư xác nhận.
- Bấm số chứng từ ở đầu bảng để mở chứng từ xử lý. Lưới xuất Excel được.

# Liên quan
- Sổ tiền gửi: [[cash/bank-book]]. Số dư: [[cash/balances]].`;

g['cash/recurring'] = `# Màn này dùng để làm gì
Khai các khoản thu, chi lặp lại đều đặn (lương, thuê văn phòng, điện nước, thu cho thuê…) để đưa vào dự báo dòng tiền. Danh mục này không tự lập chứng từ và không ghi sổ; chỉ các khoản Đang dùng được tính vào [[cash/forecast]].

# Trước khi bắt đầu
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter).
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá; chuột phải vào dòng có Sửa, Xoá, Lịch sử thay đổi.
3. Bấm Lịch sử để xem ai sửa gì, lúc nào.
4. Lưới xuất Excel được.

# Các ô / cột chính
- Tên khoản (bắt buộc): vd Lương nhân viên, Thuê văn phòng.
- Thu / chi (bắt buộc): mặc định Chi.
- Số tiền mỗi lần (bắt buộc): số tiền dự kiến mỗi lần phát sinh.
- Lặp lại: Hằng tháng (mặc định), Hằng quý, Hằng năm — tính mỗi 1 / 3 / 12 tháng kể từ tháng của Từ ngày.
- Ngày trong tháng: mặc định 1; tháng ngắn hơn thì lấy ngày cuối tháng.
- Từ ngày (bắt buộc), Đến ngày: trống là không thời hạn. Không tính lần nào trước Từ ngày hay sau Đến ngày.
- TK đối ứng dự kiến: không bắt buộc; chọn trong các tài khoản chi tiết.
- Đang dùng: bỏ tích thì khoản không vào dự báo nữa mà vẫn giữ trong danh mục.

# Phần mềm tự kiểm tra
- Phải chọn Thu hoặc Chi; Số tiền mỗi lần lớn hơn 0.
- Ngày trong tháng từ 1 đến 31.
- Đến ngày không được trước Từ ngày.

# Lưu ý
! Dự báo dòng tiền đã tự tính lương theo bảng lương và thuế còn nợ / thuế ước tính. Khai thêm khoản chi định kỳ tên có chữ "lương", hoặc khoản giống nộp thuế (tên có chữ "thuế" hoặc TK 333x), thì dự báo cảnh báo tính trùng — tắt một trong hai.

# Liên quan
- [[cash/forecast]], [[cash/balances]].`;

g['cash/loan-contracts'] = `# Màn này dùng để làm gì
Khai từng khế ước (hợp đồng) vay: bên cho vay, TK vay 341x, số tiền, lãi suất, thời hạn, cách trả nợ gốc. Khế ước được chọn ở dòng chứng từ có TK 341 / 635 / 335 để theo dõi gốc, lãi theo từng khế ước; là căn cứ lập lịch trả nợ, trích lãi vay cuối tháng và báo cáo tiền vay.

# Trước khi bắt đầu
- Bên cho vay có trong danh mục đối tượng (vd [[ap/suppliers]]).
- TK vay chi tiết 341x có trong [[gl/accounts]]. Vay ngoại tệ: loại tiền ở [[cash/currencies]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter). Có thể đính kèm tệp hợp đồng ngay trong hộp thoại.
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá. Chuột phải có thêm Tệp đính kèm, Lịch sử thay đổi; cột Tệp cho biết số tệp đã đính kèm.
3. Lưới xuất Excel được.

# Các ô / cột chính
- Mã khế ước (bắt buộc), Số hợp đồng vay, Bên cho vay.
- TK vay (bắt buộc): mặc định 3411.
- Loại tiền: mặc định VND. Vay ngoại tệ thì số tiền, dư nợ, lãi theo nguyên tệ; giải ngân / trả gốc lập chứng từ cùng loại tiền.
- Số tiền vay theo hợp đồng, Lãi suất (%/năm).
- Lãi suất quá hạn (%/năm): áp cho gốc trả chậm so với lịch; để trống thì phần mềm lấy 150% lãi suất trong hạn.
- Lãi chậm trả trên tiền lãi (%/năm): tiền lãi đến hạn chưa trả chịu thêm lãi này; để trống là không tính.
- Dư nợ gốc tại ngày bắt đầu dùng phần mềm: chia số dư đầu kỳ TK 341 cho từng khế ước.
- Ngày vay, Ngày đáo hạn, Cách trả nợ gốc, Số tháng vay, Ngày trả nợ hằng tháng: dùng để lập [[cash/loan-schedule]]. Cách trả: chưa khai (không lập lịch); trả gốc một lần cuối kỳ, lãi hằng tháng; gốc chia đều hằng tháng; gốc + lãi bằng nhau hằng tháng; theo lịch ngân hàng (nhập tay / dán từ Excel).
- Trích lãi vay cuối tháng (Nợ 635 / Có 335): mặc định bật; khế ước có tích và có lãi suất được trích lãi ở [[gl/period-end]].
- Không áp dụng khống chế lãi vay 30%: chỉ chọn khi khoản vay thuộc trường hợp được loại trừ (vay ODA / vay ưu đãi Chính phủ cho vay lại, chương trình mục tiêu quốc gia, dự án an sinh xã hội); lãi vay của khế ước không tính vào chi phí lãi vay chịu khống chế ở [[tax/related-party]].

# Phần mềm tự kiểm tra
- TK vay phải là TK 341x chi tiết. Loại tiền phải có trong danh mục, không được là vàng.
- Số tiền, lãi suất, dư nợ không âm; số tiền VND không có số lẻ, ngoại tệ theo số lẻ của loại tiền.
- Lãi suất quá hạn từ 0 đến 1.000%/năm và không thấp hơn lãi suất trong hạn; lãi chậm trả trên tiền lãi từ 0 đến 10%/năm; tối đa 4 số lẻ.
- Số tháng vay từ 1 đến 600; ngày trả nợ hằng tháng từ 1 đến 31; ngày đáo hạn không trước ngày vay.
- Bên cho vay phải thuộc đơn vị đang làm việc.

# Liên quan
- [[cash/loan-schedule]], [[cash/loans]].`;

g['cash/lending-contracts'] = `# Màn này dùng để làm gì
Khai từng khế ước cho vay: bên vay, TK cho vay (1283 ngắn hạn, 2288 dài hạn), số tiền, lãi suất, thời hạn, cách thu nợ gốc. Khế ước được chọn ở dòng chứng từ có TK 128x / 228x / 515 / 1388 để theo dõi gốc, lãi theo từng khế ước; là căn cứ lập lịch thu nợ, trích lãi dự thu cuối tháng và báo cáo tình hình cho vay.

# Trước khi bắt đầu
- Bên vay có trong danh mục đối tượng (vd [[ar/customers]]).
- TK cho vay chi tiết 128x / 228x có trong [[gl/accounts]]. Cho vay ngoại tệ: loại tiền ở [[cash/currencies]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter). Có thể đính kèm tệp hợp đồng ngay trong hộp thoại.
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá. Chuột phải có thêm Tệp đính kèm, Lịch sử thay đổi; cột Tệp cho biết số tệp đã đính kèm.
3. Lưới xuất Excel được.

# Các ô / cột chính
- Mã khế ước (bắt buộc), Số hợp đồng cho vay, Bên vay.
- TK cho vay (bắt buộc): mặc định 1283.
- Loại tiền: mặc định VND. Cho vay ngoại tệ thì số tiền, dư nợ, lãi theo nguyên tệ; giải ngân / thu gốc lập chứng từ cùng loại tiền.
- Số tiền cho vay theo hợp đồng, Lãi suất (%/năm).
- Lãi suất quá hạn (%/năm): áp cho gốc trả chậm so với lịch; để trống thì phần mềm lấy 150% lãi suất trong hạn.
- Lãi chậm trả trên tiền lãi (%/năm): để trống là không tính.
- Dư nợ gốc tại ngày bắt đầu dùng phần mềm: chia số dư đầu kỳ TK cho vay cho từng khế ước.
- Ngày cho vay, Ngày đáo hạn, Cách trả nợ gốc, Số tháng cho vay, Ngày thu nợ hằng tháng: dùng để lập [[cash/lending-schedule]].
- Trích lãi dự thu cuối tháng (Nợ 1388 / Có 515): mặc định bật; khế ước có tích và có lãi suất được trích lãi ở [[gl/period-end]].

# Phần mềm tự kiểm tra
- TK cho vay phải là TK 128x hoặc 228x chi tiết. Loại tiền phải có trong danh mục, không được là vàng.
- Số tiền, lãi suất, dư nợ không âm; số tiền VND không có số lẻ, ngoại tệ theo số lẻ của loại tiền.
- Lãi suất quá hạn từ 0 đến 1.000%/năm và không thấp hơn lãi suất trong hạn; lãi chậm trả trên tiền lãi từ 0 đến 10%/năm; tối đa 4 số lẻ.
- Số tháng từ 1 đến 600; ngày thu nợ hằng tháng từ 1 đến 31; ngày đáo hạn không trước ngày cho vay.
- Bên vay phải thuộc đơn vị đang làm việc.

# Liên quan
- [[cash/lending-schedule]], [[cash/lendings]].`;

g['cash/bank-accounts'] = `# Màn này dùng để làm gì
Khai các tài khoản ngân hàng của đơn vị: số tài khoản, ngân hàng, chi nhánh, loại tiền và TK kế toán 112x tương ứng. Tài khoản ngân hàng được chọn trên giấy báo có / báo nợ, lệnh chi, đối chiếu sao kê và xác nhận số dư; TK kế toán là nơi các chứng từ đó ghi sổ.

# Trước khi bắt đầu
- TK tiền gửi chi tiết có trong [[gl/accounts]]: 1121 tiền Việt, 1122 ngoại tệ, 1123 vàng gửi ngân hàng (nên mở TK chi tiết riêng cho từng tài khoản).
- Ngoại tệ / loại vàng đã khai ở [[cash/currencies]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter).
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá; chuột phải có Sửa, Xoá, Lịch sử thay đổi.
3. Bấm Lịch sử để xem ai sửa gì, lúc nào. Lưới xuất Excel được.

# Các ô / cột chính
- Mã (bắt buộc): mã ngắn để chọn nhanh, vd VCB.
- Số tài khoản (bắt buộc), Ngân hàng (bắt buộc), Chi nhánh.
- Loại tiền / loại vàng (bắt buộc): mặc định VND; loại vàng ghi kèm "vàng tiền tệ, TK 1123".
- TK kế toán (112x) (bắt buộc): mặc định 1121; danh sách chỉ gồm TK 112 chi tiết.
- Đang sử dụng: bỏ tích thì tài khoản không hiện để chọn ở [[cash/bank-reconcile]] và [[cash/bank-confirm]]; dòng hiện mờ trên lưới.

# Phần mềm tự kiểm tra
- TK kế toán phải là TK 112x, có trong hệ thống tài khoản và là tài khoản chi tiết.
- TK 1121 chỉ đi với VND; TK 1122 phải chọn một ngoại tệ; TK 1123 phải chọn một loại vàng; loại vàng chỉ đi với TK 1123.
- Loại tiền phải có trong danh mục tiền tệ.
- Mã tối đa 30 ký tự, số tài khoản tối đa 40 ký tự.

# Lưu ý
! Một TK 112x dùng chung cho nhiều tài khoản ngân hàng thì số dư sổ là tổng của TK — màn xác nhận số dư sẽ cảnh báo, khó đối chiếu với từng ngân hàng.

# Liên quan
- Chứng từ: [[cash/bank-credit]], [[cash/bank-debit]], [[cash/payment-orders]].
- Sổ: [[cash/bank-book]]. Đối chiếu: [[cash/bank-reconcile]], [[cash/bank-confirm]].`;

g['cash/currencies'] = `# Màn này dùng để làm gì
Khai loại tiền (ngoại tệ) và loại vàng tiền tệ, cùng tỷ giá / giá vàng theo ngày. Chứng từ ngoại tệ tự lấy tỷ giá gần nhất tính đến ngày chứng từ; tỷ giá còn dùng khi kiểm kê quỹ, đối chiếu và xác nhận số dư ngân hàng, đánh giá lại cuối kỳ.

# Trước khi bắt đầu
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa loại tiền và thêm, xoá tỷ giá.

# Loại tiền, vàng tiền tệ (khung trái)
1. Bấm Thêm loại tiền / vàng.
2. Chọn Loại: Vàng tiền tệ (TK 1113) hoặc Tiền tệ (ngoại tệ).
3. Nhập Mã (3 ký tự), Tên; vàng nhập thêm Đơn vị tính (chỉ, lượng, gram…). Nhập Số lẻ rồi bấm Lưu.
4. Sửa: nhấp đúp dòng hoặc chuột phải → Sửa (không sửa được VND, không đổi được mã).

# Tỷ giá (khung phải)
1. Chọn một loại tiền ở khung trái để lọc tỷ giá của loại đó (không chọn thì hiện tất cả).
2. Bấm Thêm tỷ giá, chọn Loại tiền, Ngày áp dụng, nhập Tỷ giá (vàng: Giá vàng, đồng cho một đơn vị tính) rồi bấm Lưu.
3. Xoá: chuột phải vào dòng tỷ giá → Xoá.

# Các ô / cột chính
- Mã: 3 ký tự chữ / số, bắt đầu bằng chữ (USD, XAU…).
- Số lẻ: số chữ số lẻ của số nguyên tệ / khối lượng, từ 0 đến 2.
- Vàng tiền tệ: số tiền trên chứng từ là khối lượng theo đơn vị tính, tỷ giá là giá VNĐ cho một đơn vị. Đơn vị chỉ / lượng có sẵn các loại miếng, nhẫn khi kiểm kê quỹ vàng.
- Tỷ giá / giá gần nhất: tỷ giá của ngày áp dụng mới nhất.

# Phần mềm tự kiểm tra
- Mã không trùng; tên bắt buộc, tối đa 80 ký tự; vàng bắt buộc có đơn vị tính (tối đa 20 ký tự).
- Loại tiền đã có chứng từ / số dư thì không đổi số lẻ hoặc loại (tiền tệ / vàng) được nữa.
- Tỷ giá phải lớn hơn 0; không khai tỷ giá cho VND.
- Nhập lại tỷ giá cùng loại tiền, cùng ngày thì thay tỷ giá cũ.

# Lưu ý
! Danh mục tiền tệ và tỷ giá dùng chung cho mọi đơn vị trong hệ thống — thêm, sửa, xoá ở đây ảnh hưởng tất cả đơn vị.
- Lưới tỷ giá xuất Excel được.

# Liên quan
- [[cash/bank-accounts]], [[cash/cash-count]], [[cash/fx-out-rate]], [[gl/period-end]].`;

g['cash/cash-book'] = `# Màn này dùng để làm gì
Sổ quỹ tiền mặt: liệt kê từng khoản thu, chi qua tài khoản tiền mặt (111 và các tài khoản con) theo thứ tự ngày ghi sổ, kèm số tồn quỹ sau mỗi dòng. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ; chứng từ nháp không lên sổ. Thủ quỹ, kế toán tiền dùng để đối chiếu tồn quỹ thực tế.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Chọn Tài khoản: chỉ có các tài khoản bắt đầu bằng 111. Chọn 111 để xem gộp mọi quỹ; chọn 1111, 1112… để xem riêng từng quỹ.
3. Đối tượng: để Tất cả, hoặc chọn một đối tượng để chỉ xem các khoản thu, chi với đối tượng đó.
4. Bấm Xem. Màn tự chạy một lần khi mở với tài khoản 111.

# Các ô / cột chính
- Dòng đầu Số dư đầu kỳ: số dư ban đầu cộng phát sinh trước Từ ngày.
- Thu (Nợ), Chi (Có): phát sinh Nợ, Có của tài khoản tiền mặt; TK đối ứng cho biết thu, chi vào đâu.
- Tồn: số tồn quỹ luỹ kế sau dòng đó.
- Đầu trang hiện Đầu kỳ, Tổng thu, Tổng chi, Cuối kỳ của cả kỳ (không chỉ trang đang xem).
- Mã đối tượng, Tên đối tượng, Vụ việc: theo dòng hạch toán.

# Thao tác
- Nhấp đúp một dòng (hoặc chuột phải, In chứng từ …): chứng từ mua bán thì mở màn chứng từ đó, chứng từ khác thì mở bản in.
- Lưới phân trang ở máy chủ; dùng nút Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải).
- Nút Mẫu: lưu lại điều kiện lọc hay dùng để áp nhanh lần sau.

# Lưu ý
! Số tiền trên sổ là tiền Việt (đã quy đổi); tồn quỹ ngoại tệ, vàng theo nguyên tệ xem ở [[cash/balances]].
- Tồn âm: kiểm tra lại ngày ghi sổ và số tiền của các chứng từ quanh dòng đó.
- Khoảng ngày tối đa 10 năm mỗi lần xem.

# Liên quan
- Chứng từ: [[cash/receipts]], [[cash/payments]]. Kiểm kê: [[cash/cash-count]].
- Đối chiếu: [[cash/journal-receipts]], [[cash/journal-payments]], [[cash/balances]], [[gl/account-ledger]].`;

g['cash/bank-book'] = `# Màn này dùng để làm gì
Sổ tiền gửi ngân hàng: liệt kê từng khoản tiền vào, ra tài khoản tiền gửi (112 và các tài khoản con) theo thứ tự ngày ghi sổ, kèm số dư sau mỗi dòng. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ (giấy báo có, giấy báo nợ và mọi chứng từ khác có hạch toán vào 112).

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Chọn Tài khoản: chỉ có các tài khoản bắt đầu bằng 112. Chọn 112 để xem gộp; chọn 1121, 1122… để xem riêng.
3. Đối tượng: để Tất cả hoặc chọn một đối tượng.
4. Bấm Xem. Màn tự chạy một lần khi mở với tài khoản 112.

# Các ô / cột chính
- Dòng đầu Số dư đầu kỳ: số dư ban đầu cộng phát sinh trước Từ ngày.
- Thu (Nợ), Chi (Có): tiền vào, tiền ra tài khoản; TK đối ứng cho biết nguồn, mục đích.
- Tồn: số dư luỹ kế sau dòng đó.
- Đầu trang hiện Đầu kỳ, Tổng thu, Tổng chi, Cuối kỳ của cả kỳ.

# Thao tác
- Nhấp đúp một dòng (hoặc chuột phải, In chứng từ …): chứng từ mua bán thì mở màn chứng từ đó, chứng từ khác thì mở bản in.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Lưu ý
! Sổ gộp theo số tài khoản, không tách theo từng tài khoản ngân hàng. Số dư từng tài khoản ngân hàng xem ở [[cash/balances]] hoặc [[cash/daily-balances]].
- Số tiền là tiền Việt (đã quy đổi); số dư nguyên tệ xem ở [[cash/balances]].

# Liên quan
- Chứng từ: [[cash/bank-credit]], [[cash/bank-debit]].
- Đối chiếu sao kê: [[cash/bank-reconcile]], xác nhận số dư: [[cash/bank-confirm]].
- Số dư theo ngày: [[cash/daily-balances]]. Sổ chi tiết: [[gl/account-ledger]].`;

g['cash/journal-receipts'] = `# Màn này dùng để làm gì
Sổ nhật ký thu tiền (mẫu S03a1-DN): liệt kê mọi khoản ghi Nợ tài khoản tiền trong kỳ, mỗi dòng là một dòng hạch toán, kèm bảng cộng theo tài khoản ghi Có đối ứng. Chỉ lấy chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định tháng này).
2. Gõ TK tiền: 111 (mặc định) cho tiền mặt, 112 cho tiền gửi, hoặc tài khoản chi tiết như 1121. Sổ lấy cả các tài khoản con.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Ghi Nợ TK: tài khoản tiền nhận tiền. Ghi Có TK: tài khoản đối ứng (131, 511, 3331…).
- Số tiền thu: số tiền Việt của dòng. Tổng thu hiện ở đầu trang và dòng tổng của lưới.
- Dải Theo TK đối ứng: tổng thu theo từng tài khoản ghi Có, sắp từ lớn đến nhỏ.

# Thao tác
- Nhấp đúp một dòng để mở chứng từ (chứng từ mua bán mở màn chứng từ, chứng từ khác mở bản in).
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc.

# Phần mềm tự kiểm tra
- TK tiền phải bắt đầu bằng 11 (111, 112, 113), nếu không sẽ báo lỗi.

# Lưu ý
- Chuyển tiền giữa hai tài khoản tiền (vd rút tiền gửi về quỹ) hiện ở nhật ký thu của tài khoản nhận; xem TK 11 thì khoản này nằm ở cả nhật ký thu và nhật ký chi.
- Tổng thu khớp với Tổng thu của [[cash/cash-book]] (hoặc [[cash/bank-book]]) cùng tài khoản, cùng kỳ.

# Liên quan
- [[cash/journal-payments]], [[gl/general-journal]], [[gl/contra-summary]].`;

g['cash/journal-payments'] = `# Màn này dùng để làm gì
Sổ nhật ký chi tiền (mẫu S03a2-DN): liệt kê mọi khoản ghi Có tài khoản tiền trong kỳ, mỗi dòng là một dòng hạch toán, kèm bảng cộng theo tài khoản ghi Nợ đối ứng. Chỉ lấy chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định tháng này).
2. Gõ TK tiền: 111 (mặc định), 112, hoặc tài khoản chi tiết. Sổ lấy cả các tài khoản con.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Ghi Có TK: tài khoản tiền chi ra. Ghi Nợ TK: tài khoản đối ứng (331, 642, 1331…).
- Số tiền chi: số tiền Việt của dòng. Tổng chi hiện ở đầu trang và dòng tổng của lưới.
- Dải Theo TK đối ứng: tổng chi theo từng tài khoản ghi Nợ, sắp từ lớn đến nhỏ.

# Thao tác
- Nhấp đúp một dòng để mở chứng từ (chứng từ mua bán mở màn chứng từ, chứng từ khác mở bản in).
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc.

# Phần mềm tự kiểm tra
- TK tiền phải bắt đầu bằng 11 (111, 112, 113), nếu không sẽ báo lỗi.

# Lưu ý
- Tổng chi khớp với Tổng chi của [[cash/cash-book]] (hoặc [[cash/bank-book]]) cùng tài khoản, cùng kỳ.
- Muốn phân tích chi theo đối tượng, khoản mục phí, tháng: dùng [[cash/cash-analysis]].

# Liên quan
- [[cash/journal-receipts]], [[gl/general-journal]], [[gl/contra-summary]].`;

g['cash/account-daily'] = `# Màn này dùng để làm gì
Bảng cân đối phát sinh theo ngày của một tài khoản: với mỗi ngày có phát sinh, cho biết số dư đầu ngày, phát sinh Nợ, phát sinh Có, số dư cuối ngày và số chứng từ. Dùng để theo dõi biến động tiền (hoặc bất kỳ tài khoản nào) từng ngày. Số liệu lấy từ số dư ban đầu và chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định tháng này).
2. Gõ Tài khoản (mặc định 1111). Gõ tài khoản tổng hợp (vd 112) thì cộng cả các tài khoản con.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Đầu trang: Số dư đầu kỳ và cuối kỳ của cả khoảng ngày. Số dương là dư Nợ, số âm là dư Có.
- Số dư đầu ngày, Phát sinh Nợ, Phát sinh Có, Số dư cuối ngày: theo từng ngày; ngày không có phát sinh không hiện.
- Số chứng từ: số chứng từ khác nhau có phát sinh trong ngày.

# Thao tác
- Nhấp đúp một ngày để mở [[gl/account-ledger]] của tài khoản đó, đúng ngày đó.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới.

# Phần mềm tự kiểm tra
- Phải nhập tài khoản; Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.

# Liên quan
- [[cash/daily-balances]] (số dư mọi quỹ, ngân hàng cùng lúc), [[cash/cash-book]], [[gl/trial-balance]].`;

g['cash/balances'] = `# Màn này dùng để làm gì
Số dư tại quỹ và ngân hàng: cho biết trong kỳ mỗi quỹ tiền mặt (111), mỗi tài khoản ngân hàng (112) và tiền đang chuyển (113) có số dư đầu kỳ, thu, chi, số dư cuối kỳ bao nhiêu. Số liệu lấy từ số dư ban đầu và chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định tháng này).
2. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- TK, Tên tài khoản: tài khoản tiền chi tiết.
- Tài khoản ngân hàng: với 112, số liệu tách theo tài khoản ngân hàng ghi trên chứng từ. Tài khoản 112x chỉ khai một tài khoản ngân hàng thì phần chứng từ không ghi tài khoản ngân hàng (và số dư ban đầu) được gán cho tài khoản đó; còn lại hiện dòng (chưa ghi TK ngân hàng).
- Loại tiền: tài khoản ngân hàng theo loại tiền của tài khoản ngân hàng; quỹ, tài khoản ngoại tệ, vàng (1112, 1113, 1122, 1123) tách theo loại tiền của bút toán; tiền Việt gộp một dòng VND. Vàng hiện kèm đơn vị đo.
- Số dư đầu kỳ, Thu (phát sinh Nợ), Chi (phát sinh Có), Số dư cuối kỳ: tiền Việt.
- Cuối kỳ nguyên tệ / khối lượng: số dư theo nguyên tệ hoặc khối lượng vàng.

# Thao tác
- Nhấp đúp một dòng để mở [[gl/account-ledger]] của tài khoản đó trong kỳ.
- Dòng có số dư cuối kỳ âm được tô đỏ.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới.

# Lưu ý
! Dòng (chưa ghi TK ngân hàng) nghĩa là có chứng từ 112 thiếu tài khoản ngân hàng trong khi tài khoản đó có nhiều tài khoản ngân hàng — bổ sung trên chứng từ để số dư từng ngân hàng đúng.
- Cuối tháng đối chiếu Số dư cuối kỳ với biên bản kiểm kê quỹ và sổ phụ ngân hàng.

# Liên quan
- [[cash/cash-book]], [[cash/bank-book]], [[cash/daily-balances]].
- [[cash/cash-count]], [[cash/bank-reconcile]], [[cash/bank-confirm]], [[cash/bank-accounts]].`;

g['cash/daily-balances'] = `# Màn này dùng để làm gì
Bảng kê số dư tiền theo ngày: mỗi dòng là một ngày, mỗi cột là một quỹ tiền mặt, một tài khoản ngân hàng hoặc tiền đang chuyển, cho biết số dư cuối ngày (tiền Việt) và tổng số dư tiền. Dùng để theo dõi dòng tiền hằng ngày, phát hiện ngày âm quỹ. Số liệu lấy từ số dư ban đầu và chứng từ đã ghi sổ trên 111, 112, 113.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định tháng này).
2. Đánh dấu Chỉ ngày có phát sinh (mặc định bật) để ẩn các ngày không có thu, chi; bỏ đánh dấu để xem đủ mọi ngày.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Dòng Đầu kỳ: số dư từng cột trước Từ ngày.
- Thu trong ngày, Chi trong ngày: tổng phát sinh Nợ, Có của mọi tài khoản tiền trong ngày.
- Các cột số dư: tài khoản 111x, 113x theo từng tài khoản; 112x tách theo tài khoản ngân hàng ghi trên chứng từ (tên cột gồm mã, ngân hàng, số tài khoản).
- Tổng số dư tiền: cộng mọi cột. Dòng có tổng âm được tô đỏ.

# Thao tác
- Nhấp đúp một ngày để mở [[gl/register]] gồm mọi chứng từ tiền (TK 11x) của ngày đó. Chuột phải để mở sổ từng tài khoản: [[cash/cash-book]], [[cash/bank-book]].
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới.

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày; xem tối đa 1 năm mỗi lần.

# Lưu ý
- Chuyển tiền giữa quỹ và ngân hàng làm tăng cả Thu trong ngày và Chi trong ngày, tổng số dư không đổi.
- Số dư cuối ngày cuối cùng khớp với Số dư cuối kỳ (tiền Việt) ở [[cash/balances]].

# Liên quan
- [[cash/account-daily]], [[cash/balances]], [[cash/forecast]].`;

g['cash/loans'] = `# Màn này dùng để làm gì
Báo cáo tiền vay: mỗi dòng là một khế ước vay, cho biết dư nợ đầu kỳ, vay thêm, trả gốc, dư nợ cuối kỳ, lãi đã ghi chi phí, lãi ước tính hằng tháng và tình trạng đáo hạn. Số liệu lấy từ các dòng hạch toán đã ghi sổ trên TK 341 và 635 có ghi khế ước, cộng dư nợ đầu kỳ khai trên khế ước.

# Trước khi bắt đầu
- Khế ước vay đã khai ở [[cash/loan-contracts]].
- Khi lập chứng từ nhận tiền vay, trả nợ, trả lãi, chọn đúng Khế ước ở dòng hạch toán.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay).
2. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Vay thêm, Trả gốc: phát sinh Có, Nợ TK 341 trong kỳ (không gồm bút toán đánh giá tỷ giá).
- Đánh giá lại tỷ giá, Dư nợ cuối kỳ ghi sổ: với khế ước ngoại tệ, phần đánh giá lại đã ghi và giá trị ghi sổ cuối kỳ.
- Dư nợ cuối kỳ (VND): khế ước ngoại tệ quy đổi theo tỷ giá ngày Đến ngày; Chênh lệch chưa đánh giá là phần chưa ghi ở bước đánh giá tỷ giá cuối kỳ.
- Lãi đã ghi chi phí: phát sinh TK 635 của khế ước trong kỳ. Lãi ước tính / tháng = dư nợ cuối kỳ × lãi suất / 12.
- Tình trạng: Đang vay, Sắp đáo hạn (≤ 30 ngày), Quá hạn, Đã trả hết; dòng (chưa ghi khế ước) là phần số dư TK 341 không gắn khế ước nào.

# Thao tác
- Nhấp đúp một dòng để mở [[gl/register]] chỉ gồm chứng từ của khế ước đó (dòng chưa ghi khế ước: các dòng TK vay chưa chọn khế ước). Chuột phải để chọn Lịch trả nợ, trả nợ vay hoặc Sổ chi tiết TK vay (mọi khế ước cùng tài khoản).
- Dòng quá hạn và dòng chưa ghi khế ước được tô đỏ.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới.

# Lưu ý
! Dòng (chưa ghi khế ước) cho thấy có chứng từ 341 thiếu khế ước — bổ sung để dư nợ từng khế ước đúng.
- Tổng Dư nợ cuối kỳ ghi sổ khớp số dư Có TK 341 trên [[gl/trial-balance]].

# Liên quan
- [[cash/loan-schedule]], [[cash/forecast]], [[gl/period-end]].`;

g['cash/lendings'] = `# Màn này dùng để làm gì
Tổng hợp tình hình khế ước cho vay: mỗi dòng là một khế ước cho vay, cho biết dư nợ gốc đầu kỳ, cho vay thêm, thu hồi gốc, dư nợ cuối kỳ, gốc quá hạn, lãi ghi nhận, lãi đã thu và lãi dự thu còn phải thu. Số liệu lấy từ chứng từ đã ghi sổ có gắn khế ước cho vay.

# Trước khi bắt đầu
- Khế ước cho vay đã khai ở [[cash/lending-contracts]].
- Khi lập chứng từ giải ngân, thu nợ, thu lãi, chọn đúng Khế ước ở dòng hạch toán.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay).
2. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Tiền, Lãi %/năm: loại tiền và lãi suất của khế ước.
- Dư nợ đầu kỳ, Cho vay thêm, Thu hồi gốc, Dư nợ cuối kỳ: theo loại tiền của khế ước.
- Gốc quá hạn: gốc đến hạn theo lịch thu nợ mà chưa thu; khế ước không có lịch thì là toàn bộ dư nợ khi đã qua ngày đáo hạn.
- Lãi ghi nhận (515): tiền Việt, phát sinh trong kỳ.
- Lãi đã thu: tiền lãi thu được trong kỳ. Lãi dự thu còn phải thu: số lãi đã trích dự thu (1388) chưa thu đến cuối kỳ.
- Đáo hạn, Còn (ngày): số ngày từ Đến ngày tới ngày đáo hạn (âm là đã quá hạn).

# Thao tác
- Nhấp đúp một dòng để mở [[cash/lending-schedule]] của khế ước đó.
- Dòng có gốc quá hạn được tô đỏ.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới.

# Liên quan
- [[cash/lending-schedule]], [[cash/forecast]], [[gl/account-ledger]].`;

g['cash/forecast'] = `# Màn này dùng để làm gì
Dự báo dòng tiền: ước tính tồn quỹ (111, 112, 113) theo từng tuần hoặc tháng sắp tới, từ tồn quỹ hiện tại cộng các khoản dự kiến thu, trừ các khoản dự kiến chi. Cho biết kỳ nào thiếu tiền để chủ động vay, đòi nợ hoặc giãn chi.

# Trước khi bắt đầu
- Hoá đơn bán, mua đã ghi sổ và có hạn thanh toán; đã đối trừ tiền thu, trả với hoá đơn ([[ar/settlements]], [[ap/settlements]]).
- Khế ước vay, cho vay có lịch trả nợ: [[cash/loan-schedule]], [[cash/lending-schedule]].
- Khoản thu, chi lặp lại (thuê nhà, điện nước…): [[cash/recurring]]. Ngày trả lương: [[sys/settings]].

# Các bước thực hiện
1. Chọn Theo Tuần hoặc Tháng và Số kỳ (tuần tối đa 52, tháng tối đa 24).
2. Gồm khoản đã quá hạn (dồn vào kỳ đầu): bật thì các khoản đã quá hạn chưa thu, chưa trả tính vào kỳ đầu.
3. Ở nhóm Gồm, đánh dấu các loại khoản đưa vào dự báo: đơn hàng mở; nợ vay, cho vay; thuế; thuế kỳ tới (ước tính) — chỉ chọn được khi đã chọn thuế; lương; thu chi định kỳ.
4. Bấm Xem. Màn tự chạy một lần khi mở, tính từ hôm nay.

# Đọc kết quả
- Đầu trang: Tồn quỹ hiện tại (đã ghi sổ đến hôm nay), Thấp nhất, kỳ bắt đầu thiếu tiền (nếu có) và tổng thu, chi nằm sau khoảng dự báo.
- Biểu đồ cột: tồn cuối từng kỳ, cột âm tô đỏ. Bấm vào cột (hoặc tiêu đề kỳ trong bảng) để lọc danh sách khoản dự kiến của kỳ đó; bấm lại để bỏ lọc.
- Bảng khoản mục: tồn đầu kỳ, các dòng thu, chi theo nguồn, chênh lệch thu − chi, tồn cuối kỳ.
- Lưới dưới cùng: từng khoản với Ngày dự kiến, Loại, đối tượng, Chứng từ / đơn / căn cứ, Số tiền; khoản quá hạn tô đỏ.

# Căn cứ tính
- Hoá đơn còn nợ: theo hạn thanh toán, đã trừ phần đã thu, trả. Đơn hàng mở: phần chưa lập hoá đơn đã ghi sổ (hoá đơn nháp theo đơn vẫn tính ở đây vì chưa vào công nợ), ngày giao cộng số ngày được nợ.
- Nợ vay, cho vay: theo lịch khế ước; khế ước chưa có lịch thì lãi theo ngày trả lãi, gốc và lãi kỳ cuối vào ngày đáo hạn.
- Thuế: số còn nợ theo hạn nộp; thuế ước tính kỳ tới theo bình quân 3 kỳ đã kết thúc gần nhất (ghi chú dưới bảng nêu đủ cách tính).
- Lương: phần còn phải trả của bảng lương và ước tính các tháng sau theo bảng lương gần nhất.

# Lưu ý
! Dải cảnh báo vàng báo khoản định kỳ có vẻ trùng với thuế hoặc lương đã tính tự động — tắt một trong hai để không tính trùng.
- Khoản khách đã quá hạn được tính là thu ngay ở kỳ đầu, nên tồn quỹ có thể cao hơn thực tế. Agent Dòng tiền ở [[ai/agents]] tính thận trọng hơn và tự báo ngày thiếu tiền.
- Nút Khoản định kỳ mở danh mục [[cash/recurring]]. Lưới khoản dự kiến xuất Excel, PDF được.

# Liên quan
- [[cash/balances]], [[cash/daily-balances]], [[ar/aging]], [[ap/aging]], [[ap/payment-proposal]].`;

g['cash/loan-schedule'] = `# Màn này dùng để làm gì
Lịch trả nợ vay: xem lịch trả gốc, lãi từng kỳ của một khế ước vay, tình trạng từng kỳ, dư nợ, gốc và lãi quá hạn đến một ngày; lập nhanh chứng từ trả nợ gốc, lãi; nhập lịch trả nợ do ngân hàng gửi.

# Trước khi bắt đầu
- Khế ước vay đã khai ở [[cash/loan-contracts]] với số tiền vay, ngày vay, số tháng, lãi suất và cách trả nợ.
- Quyền: xem báo cáo để mở màn; sửa danh mục để nhập lịch theo ngân hàng; ghi sổ chứng từ để trả nợ vay.

# Xem lịch
1. Chọn Khế ước (chỉ khế ước đang dùng) và Đến ngày (mặc định hôm nay).
2. Bấm Xem.
3. Đầu trang: Dư nợ gốc, Gốc quá hạn, Tiền lãi quá hạn, Kỳ trả tới, Lãi đã trích chưa trả (335); khế ước ngoại tệ có thêm Dư nợ ghi sổ và phần chênh lệch tỷ giá chưa đánh giá.
4. Lưới: Kỳ, Ngày trả, Dư nợ đầu kỳ, Gốc phải trả, Lãi dự kiến, Tổng phải trả, Dư nợ cuối kỳ, Tình trạng (Đã trả, Quá hạn, Trả một phần, Chưa đến hạn), Gốc còn phải trả, Lãi còn phải trả. Gốc, lãi đã trả được trừ dần từ kỳ sớm nhất.

# Trả nợ vay
1. Bấm Trả nợ vay. Phần mềm gợi ý Trả gốc (gốc quá hạn cộng gốc kỳ tới) và Trả lãi (lãi đã trích cộng lãi tạm tính tháng này, không ít hơn lãi đến hạn chưa trả) — sửa theo giấy báo ngân hàng.
2. Chọn Ngày trả, TK tiền; nếu là 112x chọn Tài khoản ngân hàng. Khế ước ngoại tệ: chỉ trả bằng 1112 hoặc 1122, nhập Tỷ giá (trống thì lấy tỷ giá danh mục tại ngày trả).
3. Bấm Lập và ghi sổ: phần mềm lập phiếu chi (TK 111) hoặc giấy báo nợ (TK 112) đã ghi sổ — Nợ TK vay phần gốc, Nợ 335 phần lãi đã trích, Nợ 635 phần lãi còn lại.

# Lịch theo ngân hàng
1. Bấm Lịch theo ngân hàng. Dán từ Excel (mỗi dòng: ngày, gốc, lãi, ghi chú), Điền theo công thức, hoặc Thêm kỳ từng dòng.
2. Bấm Lưu lịch: cách trả nợ của khế ước chuyển sang Theo lịch ngân hàng. Bỏ lịch ngân hàng để quay về Chưa khai.

# Phần mềm tự kiểm tra
- Trả gốc không vượt dư nợ gốc đến ngày trả; số tiền không âm, tiền Việt không có số lẻ.
- Lịch ngân hàng: 1 đến 600 kỳ, ngày trả kỳ sau phải sau kỳ trước, mỗi kỳ có gốc hoặc lãi.
- Tháng đã khoá sổ thì không lập được chứng từ trả nợ.

# Lưu ý
! Dải cảnh báo vàng nêu khế ước chưa khai cách trả nợ, tổng gốc theo lịch khác số vay, gốc quá hạn, quá ngày đáo hạn còn dư nợ.
- Lãi trích cuối tháng lập ở [[gl/period-end]]; chênh lệch tỷ giá khế ước ngoại tệ ghi ở bước đánh giá tỷ giá cuối kỳ.

# Liên quan
- [[cash/loans]], [[cash/forecast]], [[cash/payments]], [[cash/bank-debit]].`;

g['cash/lending-schedule'] = `# Màn này dùng để làm gì
Lịch thu nợ cho vay: xem lịch thu gốc, lãi từng kỳ của một khế ước cho vay, tình trạng từng kỳ, dư nợ, gốc và lãi quá hạn đến một ngày; lập nhanh chứng từ thu nợ gốc, lãi; nhập lịch theo bảng đã thoả thuận.

# Trước khi bắt đầu
- Khế ước cho vay đã khai ở [[cash/lending-contracts]] với số tiền, ngày cho vay, số tháng, lãi suất và cách trả nợ.
- Quyền: xem báo cáo để mở màn; sửa danh mục để nhập lịch theo ngân hàng; ghi sổ chứng từ để thu nợ cho vay.

# Xem lịch
1. Chọn Khế ước (chỉ khế ước đang dùng) và Đến ngày (mặc định hôm nay).
2. Bấm Xem.
3. Đầu trang: Dư nợ gốc, Gốc quá hạn, Tiền lãi quá hạn, Kỳ thu tới, Lãi dự thu chưa thu (1388).
4. Lưới: Kỳ, Ngày thu, Dư nợ đầu kỳ, Gốc phải thu, Lãi dự kiến, Tổng phải thu, Dư nợ cuối kỳ, Tình trạng (Đã trả, Quá hạn, Trả một phần, Chưa đến hạn), Gốc còn phải thu, Lãi còn phải thu.

# Thu nợ cho vay
1. Bấm Thu nợ cho vay. Phần mềm gợi ý Thu gốc và Thu lãi — sửa theo số thực thu.
2. Chọn Ngày thu, TK tiền; nếu là 112x chọn Tài khoản ngân hàng. Khế ước ngoại tệ: chỉ thu vào 1112 hoặc 1122, nhập Tỷ giá (trống thì lấy tỷ giá danh mục).
3. Bấm Lập và ghi sổ: phần mềm lập phiếu thu (TK 111) hoặc giấy báo có (TK 112) đã ghi sổ — Có TK cho vay phần gốc, Có 1388 phần lãi đã trích dự thu, Có 515 phần lãi còn lại.

# Lịch theo ngân hàng
- Bấm Lịch theo ngân hàng để dán từ Excel, điền theo công thức hoặc thêm từng kỳ; Lưu lịch thì khế ước dùng đúng các kỳ này.

# Phần mềm tự kiểm tra
- Thu gốc không vượt dư nợ gốc đến ngày thu; số tiền không âm, tiền Việt không có số lẻ.
- Tháng đã khoá sổ thì không lập được chứng từ.

# Liên quan
- [[cash/lendings]], [[cash/forecast]], [[cash/receipts]], [[cash/bank-credit]].`;

g['cash/cash-analysis'] = `# Màn này dùng để làm gì
Thu – chi tiền phân tích: cộng số thu (Nợ), chi (Có) và chênh lệch thu − chi của tiền mặt, tiền gửi, tiền đang chuyển (111, 112, 113) theo tiêu chí tự chọn: tài khoản tiền, TK đối ứng, đối tượng, nhóm đối tượng, khoản mục phí, vụ việc, tháng, loại chứng từ. Chỉ lấy chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay).
2. Cộng nhóm: mặc định Tài khoản, Cấp 2 là TK đối ứng. Chọn (Không — liệt kê từng dòng) để xem từng dòng hạch toán.
3. Tuỳ chọn: Hiện dòng chi tiết (ngày ghi sổ, số chứng từ, TK, TK đối ứng, đối tượng, diễn giải), Sắp theo chỉ tiêu, Hiện N nhóm đầu, Dòng TỔNG CỘNG.
4. Lọc: Tài khoản (đầu số, vd 1121), Đối tượng, Vụ việc.
5. So sánh (khi có cộng nhóm): Kỳ trước, Cùng kỳ năm trước hoặc Kỳ tự chọn, chọn Chỉ tiêu so sánh — thêm cột kỳ so sánh, chênh lệch và % tăng / giảm.
6. Bấm Xem.

# Các ô / cột chính
- Thu (Nợ), Chi (Có): phát sinh Nợ, Có các tài khoản tiền. Chênh lệch thu − chi = Thu − Chi.

# Thao tác
- Kiểm tra: liệt kê chứng từ chưa ghi sổ, tỷ giá ghi sổ cần tính lại, tháng chưa khoá sổ trong kỳ đang xem; có nút Xử lý mở màn tương ứng.
- Cột: ẩn, sắp xếp cột hiển thị (áp dụng cả khi xuất).
- Excel, PDF; CSV, Tệp xuất khi máy chủ bật xuất nền; Hẹn giờ gửi báo cáo qua email (Tệp xuất, Hẹn giờ gửi nằm trong nút ⋯).
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc kèm lựa chọn cột.

# Lưu ý
! Chuyển tiền giữa quỹ và ngân hàng hiện ở cả hai tài khoản tiền — cộng nhóm theo TK đối ứng để tách. Số liệu gồm cả chênh lệch tỷ giá đánh giá lại.
- Kết quả quá giới hạn dòng thì chỉ hiện phần đầu: thu hẹp điều kiện, bỏ dòng chi tiết, hoặc xuất Excel để máy chủ xuất đủ.

# Liên quan
- [[cash/journal-receipts]], [[cash/journal-payments]], [[cash/balances]], [[gl/contra-summary]].`;

export default g;
