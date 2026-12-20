/** Hướng dẫn chuẩn — phân hệ Tổng hợp (gl/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['gl/flow'] = `# Màn này dùng để làm gì
Sơ đồ quy trình của phân hệ Tổng hợp: khai báo hệ thống tài khoản và số dư đầu kỳ, ghi phiếu kế toán, thực hiện bút toán cuối kỳ rồi khoá sổ và lập báo cáo tài chính. Bấm vào một ô để mở màn tương ứng; ô mờ là màn bạn chưa được cấp quyền.

# Các bước thực hiện
1. Khai báo ban đầu (làm một lần khi bắt đầu dùng): [[gl/accounts]], [[gl/opening]], [[gl/jobs]], [[gl/expense-items]].
2. Ghi nhận nghiệp vụ: [[gl/journal-vouchers]] (phiếu kế toán), [[gl/recurring-vouchers]] (chứng từ lập lặp lại), [[gl/post-batch]] (ghi sổ hàng loạt chứng từ nháp).
3. Cuối kỳ: [[gl/close-checklist]], [[gl/period-end]] (kết chuyển, phân bổ…), [[gl/renumber]] (đánh lại số chứng từ), [[gl/periods]] (khoá sổ).
4. Báo cáo tài chính: [[gl/trial-balance]], [[gl/fs-b01]], [[gl/fs-b02]], [[gl/fs-b03]], [[gl/fs-b09]].

# Báo cáo, sổ sách
- [[gl/general-journal]], [[gl/account-ledger]], [[gl/fx-ledger]], [[gl/capital-ledger]], [[gl/register]], [[gl/t-account]].
- [[gl/summary-stat]], [[gl/budget-compare]], [[gl/ratios]], [[gl/mgmt-reports]].

# Danh mục, khai báo
- [[gl/employees]], [[gl/stat-codes]], [[gl/budgets]].

# Lưu ý
- Huỷ một chứng từ đã ghi sổ mà vẫn giữ chứng từ gốc: [[gl/reversals]]. In đóng tập phiếu kế toán: [[gl/print-batch]].
- Sổ đăng ký chứng từ ghi sổ: [[gl/ctgs]].
- Quy trình tiền và công nợ: [[cash/flow]], [[ar/flow]], [[ap/flow]].`;

g['gl/journal-vouchers'] = `# Màn này dùng để làm gì
Lập, xem, in phiếu kế toán: các bút toán không qua tiền hay hàng — trích trước, phân bổ, bù trừ công nợ, điều chỉnh, xử lý tài sản thiếu / thừa, ghi nhận chi phí từ giấy tờ khác… Mỗi dòng ghi đủ TK Nợ, TK Có và số tiền. Phiếu đã ghi sổ đi vào sổ nhật ký chung, sổ cái, sổ chi tiết và báo cáo tài chính.

# Trước khi bắt đầu
- Hệ thống tài khoản có tài khoản chi tiết cần dùng: [[gl/accounts]].
- Đối tượng, vụ việc đã có: [[ar/customers]], [[ap/suppliers]], [[gl/employees]], [[gl/jobs]].
- Ngoại tệ: loại tiền và tỷ giá ở [[cash/currencies]].
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để thêm, sửa, xoá; ghi sổ chứng từ để ghi sổ (không có quyền ghi sổ thì chỉ lưu nháp).

# Thêm phiếu kế toán
1. Bấm Mới.
2. Chọn Đối tượng (gõ mã hoặc tên) nếu cả phiếu cùng một đối tượng — tên, địa chỉ tự điền, sửa tay được. Ghi Diễn giải.
3. Số chứng từ để trống thì phần mềm tự cấp khi lưu (ô hiện số dự kiến, dạng PK + năm tháng + số thứ tự). Ngày hạch toán mặc định bằng ngày chứng từ.
4. Phiếu ngoại tệ: chọn Loại tiền — tỷ giá tự lấy theo ngày chứng từ; gõ tay nếu cần. Cột Quy đổi VND hiện số tiền Việt từng dòng.
5. Nhập từng dòng: TK Nợ, TK Có, Số tiền, Diễn giải (trống thì theo diễn giải đầu phiếu), Đối tượng (trống thì theo đầu phiếu), Vụ việc. Bấm Thêm dòng để thêm; dòng mới lấy sẵn TK Nợ, TK Có của dòng trên.
6. Ghi Kèm theo (số chứng từ gốc); đính kèm tệp ở khung tệp đính kèm cuối phiếu.
7. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S), hoặc Ghi sổ và in.

# Các ô theo tình huống
- Hạn hoàn ứng / Hạn giao hàng, hoá đơn / Hạn thanh toán: hiện khi có dòng Nợ 141, Nợ 331, Nợ 131 / 1368 / 1388 hoặc Có 331 / 3388; trống thì phần mềm tự tính theo số ngày mặc định.
- Lệnh bảo trì: chi phí bảo trì thiết bị theo lệnh ở [[assets/maintenance]]; lệnh đã hoàn thành hoặc huỷ không gắn thêm được.
- Khoản mục phí: hiện ở dòng có TK 6xx / 8xx khi đơn vị có khai báo [[gl/expense-items]]. Cột Mã thống kê hiện khi có khai báo [[gl/stat-codes]].
- Khế ước: hiện ở dòng TK 341 / 635 / 335 (khế ước vay) hoặc 128x / 228x / 515 / 1388 (khế ước cho vay).
- Dòng thuế GTGT (Nợ 133 hoặc Có 33311): hiện thêm Thuế suất, Giá trị chưa thuế và thông tin hoá đơn — để lên bảng kê và tờ khai thuế.

# Sửa, xoá, ghi sổ, in
- Chọn phiếu trên lưới rồi bấm Sửa / Xoá / Sao chép / Ghi sổ / Bỏ ghi sổ / In; chuột phải để có thêm In song ngữ (Việt – Anh), In 2 liên. Nhấp đúp để mở sửa.
- Phần Chi tiết hạch toán bên dưới hiện các dòng Nợ / Có của phiếu đang chọn. Lọc theo khoảng ngày và trạng thái trên thanh công cụ; lưới xuất Excel được.

# Phần mềm tự kiểm tra
- Tháng đã khoá sổ thì không thêm / sửa / xoá / ghi sổ được — mở khoá ở [[gl/periods]]. Ngày hạch toán trước ngày bắt đầu sử dụng thì nhập ở [[gl/opening]].
- Mỗi dòng phải có TK Nợ, TK Có khác nhau, số tiền lớn hơn 0 (VND không có số lẻ, ngoại tệ tối đa 2 số lẻ); tài khoản phải là tài khoản chi tiết, đang dùng.
- Tài khoản đánh dấu theo dõi theo đối tượng bắt buộc chọn đối tượng ở dòng hoặc đầu phiếu.
- Thuế suất chỉ 0%, 5%, 8%, 10%; hoá đơn của dòng thuế đã kê ở chứng từ khác thì bị chặn.
- Đối tượng, vụ việc, khế ước, khoản mục phí, mã thống kê phải thuộc đơn vị đang làm việc.
- Có quy trình phê duyệt áp cho phiếu thì phiếu chờ duyệt trước khi ghi sổ — xem [[overview/approvals]], cấu hình ở [[sys/approval-rules]].

# Lưu ý
! Lưu nháp chưa vào sổ sách; chỉ phiếu Đã ghi sổ mới lên sổ cái và báo cáo. Ghi sổ nhiều phiếu nháp một lần: [[gl/post-batch]].
! Muốn huỷ phiếu đã ghi sổ mà vẫn giữ phiếu gốc để đối chiếu: lập bút toán huỷ ở [[gl/reversals]] (bút toán huỷ cũng hiện ở màn này).
- Chứng từ cuối kỳ do phần mềm tự lập (khấu hao, kết chuyển…) không hiện ở đây; chạy lại hoặc huỷ ở [[gl/period-end]].
- Bút toán lặp lại hằng tháng: [[gl/recurring-vouchers]]. Nhiều phiếu từ Excel: [[cash/voucher-import]].

# Liên quan
- Sổ: [[gl/general-journal]], [[gl/account-ledger]]. In hàng loạt: [[gl/print-batch]].`;

g['gl/recurring-vouchers'] = `# Màn này dùng để làm gì
Khai báo mẫu cho các chứng từ lặp lại theo tháng, quý hoặc năm (tiền thuê nhà, phân bổ, phí dịch vụ…) rồi lập chứng từ cho từng kỳ đến hạn — bấm tay hoặc để chương trình tự lập khi đến ngày. Mẫu dùng được cho phiếu thu, phiếu chi, giấy báo có, giấy báo nợ, phiếu kế toán, hoá đơn bán hàng, hoá đơn mua hàng. Chứng từ lập ra là chứng từ thật, xem và sửa ở màn của từng loại.

# Trước khi bắt đầu
- Tài khoản, đối tượng, vụ việc cần dùng đã có: [[gl/accounts]], [[ar/customers]], [[ap/suppliers]], [[gl/jobs]].
- Mẫu ngoại tệ: loại tiền và tỷ giá ở [[cash/currencies]]. Báo lỗi tự lập qua thư cần cấu hình [[sys/mail]].
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để thêm mẫu và lập chứng từ; ghi sổ chứng từ để chứng từ được ghi sổ khi lập.

# Thêm mẫu
1. Bấm Thêm mẫu (hoặc Tạo từ chứng từ có sẵn, gõ số chứng từ, bấm Tạo mẫu — phần mềm chép đầu phiếu và các dòng, lịch hàng tháng từ tháng sau, rồi mở mẫu để kiểm tra).
2. Ghi Tên mẫu, chọn Loại chứng từ, Đối tượng; phiếu thu / chi chọn TK tiền mặt, giấy báo có / nợ chọn Tài khoản NH, hoá đơn chọn TK công nợ.
3. Ghi Diễn giải — dùng được {ky}, {thang}, {nam} để tự điền kỳ khi lập.
4. Chọn Loại tiền; mẫu ngoại tệ chọn Tỷ giá mỗi kỳ: theo danh mục ngày lập, ghi sổ bình quân (chỉ phiếu chi / giấy báo nợ) hoặc cố định.
5. Chọn Lặp lại (hàng tháng / quý / năm) và ngày lập (ngày 1–31 hoặc ngày cuối tháng); ghi Từ ngày / đến ngày (trống đến ngày là không hạn).
6. Tick Tự lập khi đến ngày, Ghi sổ khi lập, Đang dùng theo nhu cầu.
7. Nhập dòng hạch toán (Diễn giải dòng, TK Nợ, TK Có, Số tiền, Đối tượng, Vụ việc) hoặc dòng hàng với hoá đơn. Phiếu thu / báo có chỉ nhập TK Có, phiếu chi / báo nợ chỉ nhập TK Nợ.
8. Bấm Lưu mẫu.

# Lập chứng từ theo kỳ
1. Khung Đến hạn lập liệt kê các kỳ có ngày lập đến hôm nay chưa lập; mặc định chọn hết.
2. Bỏ chọn kỳ chưa muốn lập, bấm Lập chứng từ đã chọn. Phần mềm báo số chứng từ đã lập và kỳ lỗi kèm lý do.
3. Kỳ không cần lập: bấm Bỏ qua kỳ.
- Chọn một mẫu: khung Các kỳ đã lập bên phải hiện kỳ, ngày, số chứng từ (nháp, bỏ qua, tự lập, tỷ giá của kỳ).

# Phần mềm tự kiểm tra
- Khi lưu, phần mềm lập thử một chứng từ từ mẫu nên báo ngay lỗi tài khoản, đối tượng, số lẻ như khi lập tay.
- Phải có tên mẫu, ít nhất một dòng (tối đa 200); ngày kết thúc không trước ngày bắt đầu; hoá đơn định kỳ phải chọn khách hàng / nhà cung cấp.
- Mẫu không dùng cho vàng tiền tệ. Giấy báo có / nợ của tài khoản ngoại tệ phải ghi đúng loại tiền của tài khoản.
- Kỳ chưa có tỷ giá thì báo lỗi — thêm tỷ giá ở [[cash/currencies]] hoặc đặt tỷ giá cố định.
- Ghi sổ khi lập mà người lập không có quyền ghi sổ, hoặc chứng từ cần phê duyệt ([[sys/approval-rules]]): chứng từ để nháp, có quy trình tự gửi duyệt thì gửi luôn.
- Mỗi kỳ chỉ lập một lần; kỳ lỗi không chặn các kỳ khác.

# Lưu ý
! Tự lập: chứng từ đứng tên người lưu mẫu và chỉ lập từ kỳ có ngày lập hôm nay trở đi; kỳ trước đó lập ở khung Đến hạn lập. Cột Cách lập báo lỗi tự lập — sửa nguyên nhân rồi lập tay hoặc lưu lại mẫu để thử lại; người lưu mẫu nhận thư báo lỗi.
! Xoá mẫu không xoá các chứng từ đã lập.
- Hoá đơn mua định kỳ nên để nháp: số, ngày hoá đơn của nhà cung cấp nhập khi nhận hoá đơn rồi mới ghi sổ.

# Liên quan
- Chứng từ lập ra: [[gl/journal-vouchers]], [[cash/receipts]], [[cash/payments]], [[cash/bank-credit]], [[cash/bank-debit]], [[sales/invoices]], [[purchase/invoices]].
- Ghi sổ các chứng từ để nháp: [[gl/post-batch]].`;

g['gl/post-batch'] = `# Màn này dùng để làm gì
Chuyển các chứng từ còn nháp vào sổ cái một lượt: phiếu thu, phiếu chi, giấy báo, phiếu kế toán và chứng từ mua, bán, kho có ngày hạch toán trong khoảng đã chọn. Chứng từ được ghi sổ lần lượt theo ngày hạch toán; chứng từ lỗi giữ nháp và ghi lý do, các chứng từ khác vẫn ghi tiếp.

# Trước khi bắt đầu
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để bấm ghi sổ.
- Tháng của các chứng từ chưa khoá sổ: [[gl/periods]].

# Các bước thực hiện
1. Chọn Từ … đến (mặc định tháng này, lọc theo ngày hạch toán), bấm Tìm chứng từ nháp. Màn tự tìm một lần khi mở.
2. Lưới liệt kê chứng từ nháp: ngày hạch toán, số, loại, đối tượng, diễn giải, số tiền, người lập. Mọi chứng từ được chọn sẵn; bỏ tick chứng từ chưa muốn ghi sổ.
3. Nhấp đúp một dòng để xem chứng từ (chứng từ mua, bán, kho mở ở màn của nó; chứng từ khác mở bản in).
4. Bấm Ghi sổ N chứng từ. Cột Kết quả hiện Đã ghi sổ hoặc lý do lỗi; dòng lỗi tô màu.
5. Cuối lượt phần mềm báo số chứng từ đã ghi sổ trên tổng số đã chọn.

# Phần mềm tự kiểm tra
- Mỗi chứng từ qua đủ kiểm tra như khi bấm Ghi sổ ở màn của nó: kỳ đã khoá sổ, chứng từ cần phê duyệt chưa duyệt xong, chứng từ do màn khác lập (lắp ráp, bảo trì, thuế…) phải thao tác ở màn đó.
- Chứng từ cuối kỳ do phần mềm tự lập không ghi sổ ở đây — chạy lại ở [[gl/period-end]].
- Khoảng ngày tối đa 10 năm; đến ngày phải sau từ ngày.

# Lưu ý
! Ghi sổ xong chứng từ mới lên sổ sách, báo cáo. Bỏ ghi sổ từng chứng từ ở màn của loại chứng từ đó.
- Đơn vị dùng tỷ giá ghi sổ: sau khi ghi sổ, phần mềm có thể hỏi tính lại tỷ giá ghi sổ các chứng từ ngoại tệ từ ngày bị ảnh hưởng.
- Sửa lỗi theo lý do ở cột Kết quả rồi bấm Tìm chứng từ nháp và ghi sổ lại. Lưới xuất Excel được.

# Liên quan
- [[gl/journal-vouchers]], [[cash/receipts]], [[cash/payments]], [[overview/approvals]], [[gl/general-journal]].`;

g['gl/reversals'] = `# Màn này dùng để làm gì
Huỷ một chứng từ đã ghi sổ bằng bút toán huỷ: phần mềm lập một phiếu kế toán ghi ngược Nợ / Có từng dòng của chứng từ gốc (cùng đối tượng, vụ việc, khế ước, khoản mục phí, mã thống kê, cùng số tiền Việt), ghi sổ ngay vào ngày huỷ. Chứng từ gốc giữ nguyên để đối chiếu. Màn liệt kê các bút toán huỷ đã lập.

# Trước khi bắt đầu
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để lập bút toán huỷ.
- Tháng của ngày huỷ chưa khoá sổ: [[gl/periods]].

# Xem danh sách
1. Chọn kỳ (mặc định năm nay), bấm Xem.
2. Lưới hiện Ngày, số Bút toán huỷ, Huỷ chứng từ (số gốc), Ngày chứng từ gốc, Diễn giải, Số tiền, Người lập. Nhấp đúp để xem bản in bút toán huỷ.

# Lập bút toán huỷ
1. Bấm Lập bút toán huỷ.
2. Gõ số chứng từ hoặc diễn giải, bấm Tìm (Enter). Danh sách hiện tối đa 30 chứng từ phù hợp.
3. Chọn chứng từ cần huỷ; chọn Ngày huỷ (mặc định hôm nay).
4. Ghi Diễn giải nếu cần (trống thì phần mềm ghi "Huỷ bút toán" kèm số và diễn giải gốc).
5. Bấm Lập và ghi sổ — phần mềm báo số phiếu kế toán vừa lập.

# Phần mềm tự kiểm tra
- Chỉ huỷ phiếu thu, phiếu chi, giấy báo có, giấy báo nợ, phiếu kế toán đã ghi sổ; chứng từ nháp thì xoá.
- Chứng từ mua, bán, kho: dùng hàng bán trả lại / trả lại hàng mua, hoặc bỏ ghi sổ chứng từ.
- Chứng từ do phần mềm tự lập: chạy lại hoặc huỷ ở màn đã lập ra nó.
- Bút toán huỷ của chứng từ ngoại tệ không sửa được (sửa thì lệch số tiền Việt với chứng từ gốc): xoá rồi lập lại.
- Mỗi chứng từ chỉ có một bút toán huỷ; không huỷ tiếp một bút toán huỷ.
- Bút toán huỷ qua đủ kiểm tra như phiếu kế toán lập tay (khoá sổ, tài khoản…).

# Lưu ý
! Bút toán huỷ lập nhầm thì xoá nó ở [[gl/journal-vouchers]], không lập huỷ tiếp.
- Chứng từ ngoại tệ: bút toán huỷ lấy đúng số tiền Việt từng dòng của chứng từ gốc. Đơn vị dùng tỷ giá ghi sổ có thể được hỏi tính lại tỷ giá sau khi lập.
- Lưới xuất Excel được; nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Liên quan
- [[gl/journal-vouchers]], [[gl/general-journal]], [[gl/account-ledger]].`;

g['gl/renumber'] = `# Màn này dùng để làm gì
Cấp lại số chứng từ liền mạch trong từng tháng: xếp chứng từ theo ngày chứng từ rồi số hiện tại, đánh lại số từ 1 theo dạng tiền tố loại + năm tháng + số thứ tự (vd PK26030001). Dùng trước khi khoá sổ khi số bị nhảy do xoá, lập lùi ngày. Số mới được thay ở chứng từ, sổ cái, sổ kho và yêu cầu phê duyệt.

# Trước khi bắt đầu
- Các tháng cần đánh lại số chưa khoá sổ: [[gl/periods]].
- Quyền: ghi sổ chứng từ (cả khi xem trước).

# Các bước thực hiện
1. Chọn Từ tháng, đến (tối đa 12 tháng; mỗi tháng đánh riêng từ 1).
2. Chọn Loại chứng từ hoặc để Tất cả loại (gồm cả chứng từ mua, bán, kho).
3. Tick Cả số gõ tay nếu muốn đánh lại cả số người dùng tự gõ; mặc định chỉ đánh lại số do phần mềm cấp.
4. Bấm Xem trước — lưới hiện Số hiện tại, Số mới, Kết quả (Đổi số / Giữ nguyên / Số gõ tay — giữ nguyên); dòng sẽ đổi được tô màu. Nhấp đúp để xem chứng từ.
5. Bấm Đánh lại số N chứng từ và xác nhận.

# Phần mềm tự kiểm tra
- Tháng đầu, tháng cuối hợp lệ; tháng cuối không trước tháng đầu; tối đa 12 tháng một lần.
- Mọi tháng trong khoảng phải chưa khoá sổ. Chứng từ đổi số có ngày hạch toán ở tháng đã khoá thì bị chặn — mở khoá kỳ đó hoặc bỏ loại chứng từ đó khỏi lần đánh lại.
- Số đang dùng ở chứng từ ngoài phạm vi thì được bỏ qua, không cấp trùng.
- Sau khi đánh lại, số tự cấp tiếp theo của tháng nối tiếp số cuối.

# Lưu ý
! Bản in, tệp đã gửi đi trước đây vẫn mang số cũ — cân nhắc trước khi đánh lại số chứng từ đã giao cho bên ngoài.
! Thao tác được ghi nhật ký (các cặp số cũ → số mới); không có nút hoàn tác.
- Tháng tính theo ngày chứng từ. Lưới xuất Excel được để lưu bảng đối chiếu số cũ – số mới.

# Liên quan
- [[gl/close-checklist]], [[gl/periods]], [[gl/journal-vouchers]], [[gl/general-journal]].`;

g['gl/print-batch'] = `# Màn này dùng để làm gì
In một lượt nhiều phiếu kế toán trong khoảng ngày thành một tệp PDF, mỗi phiếu một trang theo mẫu in phiếu kế toán. Dùng để in đóng tập chứng từ cuối tháng. Màn cũng in được phiếu thu, phiếu chi, giấy báo có, giấy báo nợ khi đổi Loại chứng từ.

# Các bước thực hiện
1. Kiểm tra Loại chứng từ — mặc định Phiếu kế toán.
2. Chọn Từ ngày, Đến ngày (mặc định tháng hiện tại; lọc theo ngày chứng từ).
3. Tick Chỉ chứng từ đã ghi sổ (mặc định bật) — bỏ tick để in cả phiếu nháp.
4. Tick Mẫu song ngữ (Việt – Anh) hoặc In 2 liên nếu cần.
5. Bấm In thành một tệp PDF. Phiếu xếp theo ngày, số chứng từ.

# Phần mềm tự kiểm tra
- Từ ngày phải nhỏ hơn hoặc bằng đến ngày.
- Không có chứng từ nào trong khoảng: báo lỗi.
- Tối đa 500 chứng từ một lần — thu hẹp khoảng ngày nếu vượt.
- Mỗi lần in được tính vào hạn mức xuất tệp trong ngày của người dùng (nếu quản trị có đặt).

# Lưu ý
- Loại Phiếu kế toán gồm mọi phiếu kế toán (cả bút toán huỷ, phiếu lập từ màn khác hoặc từ mẫu định kỳ); chứng từ cuối kỳ do phần mềm tự lập (khấu hao, kết chuyển…) không nằm trong loại này.

# Liên quan
- In từng phiếu: [[gl/journal-vouchers]]. In thu, chi, giấy báo: [[cash/print-batch]].`;

g['gl/ctgs'] = `# Màn này dùng để làm gì
Lập chứng từ ghi sổ (mẫu S02a-DN) và sổ đăng ký chứng từ ghi sổ (mẫu S02b-DN) từ chứng từ đã ghi sổ: mỗi tháng × loại chứng từ thành một chứng từ ghi sổ, các dòng gộp theo cặp TK Nợ – TK Có. Màn này chỉ xem, không lập hay sửa bút toán.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này), bấm Xem. Màn tự chạy một lần khi mở.
2. Lưới trái (sổ đăng ký): STT, Số CTGS, Ngày, Trích yếu, Số CT gốc, Số tiền.
3. Chọn một dòng: lưới phải hiện chi tiết chứng từ ghi sổ đó — TK Nợ, TK Có, Số tiền.

# Các ô / cột chính
- Số CTGS: mã loại chứng từ + tháng / năm (vd PK-03/2026). Ngày: ngày cuối tháng.
- Trích yếu: tên loại chứng từ và tháng.
- Số CT gốc: số chứng từ đã ghi sổ của loại đó trong tháng.
- Số tiền: tổng tiền Việt các dòng hạch toán; tháng tính theo ngày hạch toán.

# Lưu ý
! Chỉ lấy chứng từ đã ghi sổ; chứng từ nháp không lên — ghi sổ ở [[gl/post-batch]] trước khi lập.
- Gồm mọi loại chứng từ: thu, chi, giấy báo, phiếu kế toán, mua, bán, kho và chứng từ cuối kỳ.
- Hai lưới xuất Excel được; nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng. Khoảng ngày tối đa 10 năm.

# Liên quan
- [[gl/general-journal]], [[gl/account-ledger]], [[gl/trial-balance]], [[gl/register]].`;

g['gl/accounts'] = `# Màn này dùng để làm gì
Danh mục hệ thống tài khoản của đơn vị: số tài khoản, tên, tên tiếng Anh, cấp, tính chất, có theo dõi theo đối tượng hay không. Mọi chứng từ, số dư đầu kỳ, sổ sách và báo cáo đều dựa vào danh mục này. Tài khoản in đậm là tài khoản tổng hợp; chỉ hạch toán vào tài khoản chi tiết.

# Trước khi bắt đầu
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm tài khoản
1. Chọn tài khoản cấp trên trên lưới (nếu mở tài khoản con), bấm Thêm tài khoản — ô Tài khoản cấp trên và Số tài khoản điền sẵn.
2. Ghi Số tài khoản (bắt đầu bằng số tài khoản cấp trên), Tên tài khoản, Tên tiếng Anh.
3. Chọn Tính chất: Dư Nợ, Dư Có hoặc Lưỡng tính.
4. Tick Bắt buộc chọn đối tượng khi hạch toán (công nợ, tạm ứng…) nếu tài khoản theo dõi theo khách hàng, nhà cung cấp, nhân viên.
5. Bấm Lưu.

# Sửa, xoá
- Chọn tài khoản, bấm Sửa (hoặc nhấp đúp): đổi được tên, tên tiếng Anh, tính chất, theo dõi đối tượng, Đang sử dụng. Không đổi được số tài khoản và tài khoản cấp trên.
- Bấm Xoá để xoá tài khoản chưa dùng. Nút lịch sử thay đổi cho biết ai sửa gì, lúc nào.

# Các ô / cột chính
- Chi tiết: tự xác định — tài khoản không có tài khoản con là tài khoản chi tiết.
- Theo đối tượng: chứng từ, số dư đầu kỳ của tài khoản này bắt buộc có đối tượng.
- Tính chất: bên mặc định khi nhập số dư đầu kỳ.
- Đang dùng: bỏ tick thì tài khoản không còn trong danh sách chọn khi lập chứng từ (dòng hiện mờ).

# Phần mềm tự kiểm tra
- Số tài khoản 3–20 chữ / số, không dấu cách; không trùng số đã có.
- Tài khoản cấp trên phải tồn tại; đã có số liệu (chứng từ, số dư đầu kỳ) thì không mở thêm tài khoản con — chuyển số liệu sang tài khoản chi tiết trước.
- Không xoá tài khoản đang có tài khoản con, hoặc đã dùng trên chứng từ, số dư, tài khoản ngân hàng — chỉ ngừng sử dụng.

# Lưu ý
! Chứng từ chỉ nhận tài khoản chi tiết, đang dùng; mở tài khoản con trước khi phát sinh số liệu.
- Lưới xuất Excel được. Nhập danh mục từ Excel: [[sys/import]].

# Liên quan
- [[gl/opening]], [[gl/journal-vouchers]], [[gl/trial-balance]], [[gl/account-ledger]], [[cash/bank-accounts]].`;

g['gl/opening'] = `# Màn này dùng để làm gì
Nhập số dư các tài khoản tại ngày bắt đầu sử dụng phần mềm (hiện trên thanh công cụ). Số dư đầu kỳ là điểm xuất phát của sổ cái, sổ chi tiết, sổ quỹ, công nợ và báo cáo tài chính. Tài khoản theo dõi theo đối tượng (131, 331, 141…) nhập từng dòng theo đối tượng.

# Trước khi bắt đầu
- Hệ thống tài khoản đã có đủ tài khoản chi tiết: [[gl/accounts]].
- Đối tượng đã có: [[ar/customers]], [[ap/suppliers]], [[gl/employees]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Các bước thực hiện
1. Bấm Thêm số dư.
2. Chọn Tài khoản (chỉ chọn được tài khoản chi tiết).
3. Chọn Đối tượng — bắt buộc (có dấu *) với tài khoản theo dõi theo đối tượng.
4. Cần số đầu kỳ theo vụ việc, công trình, mã thống kê, khoản mục phí thì chọn ở các ô tương ứng (không bắt buộc), mỗi chi tiết một dòng.
5. Chọn Bên: Dư Nợ hoặc Dư Có (mặc định theo tính chất tài khoản), ghi Số tiền (VND).
6. Số dư ngoại tệ / vàng (vd 1122, 1112, 1113, công nợ ngoại tệ): chọn Loại tiền rồi ghi Nguyên tệ (vàng: Khối lượng) — bắt buộc khi khác VND.
7. Bấm Lưu.
- Sửa: chọn dòng, bấm Sửa (hoặc nhấp đúp) — đổi được chi tiết, bên, số tiền, loại tiền, nguyên tệ (không đổi tài khoản, đối tượng). Xoá: chọn dòng, bấm Xoá.

# Các ô / cột chính
- Nhãn Cân đối / Lệch trên thanh công cụ: tổng dư Nợ phải bằng tổng dư Có.
- Dư Nợ, Dư Có: mỗi dòng chỉ một bên (giá trị VND).
- Loại tiền, Nguyên tệ / khối lượng: số dư theo nguyên tệ, dùng cho sổ ngoại tệ, tỷ giá ghi sổ, đánh giá chênh lệch tỷ giá.

# Phần mềm tự kiểm tra
- Chỉ nhập số dư cho tài khoản chi tiết; số dư không âm; mỗi dòng chỉ dư Nợ hoặc dư Có.
- Tài khoản theo dõi đối tượng bắt buộc có đối tượng; đối tượng phải thuộc đơn vị.
- Tài khoản vàng tiền tệ (1113, 1123) phải chọn loại vàng và nhập cả khối lượng lẫn giá trị VND; loại vàng chỉ dùng cho 1113 / 1123.
- Tháng của ngày bắt đầu sử dụng đã khoá sổ thì không thêm / sửa / xoá được — mở khoá ở [[gl/periods]].

# Lưu ý
! Mỗi tài khoản + đối tượng + chi tiết chỉ một dòng: thêm lại đúng tổ hợp đó sẽ thay số dư cũ.
! Số dư của tài khoản là tổng các dòng. Đã có dòng tổng mà thêm dòng chi tiết thì số dư bị cộng hai lần: sửa giảm dòng tổng hoặc xoá đi.
- Chi phí dở dang đầu kỳ TK 154 theo đối tượng tính giá thành khai ở [[costing/wip-openings]]; đã khai ở đó thì tính giá thành không dùng số dư 154 ở màn này.
- Nhiều dòng cùng lúc (cả ngoại tệ, vàng): nhập bằng Excel ở [[sys/import]].
- Công nợ chi tiết theo hoá đơn: [[ar/opening-invoices]], [[ap/opening-invoices]]. Tồn kho: [[inventory/opening]]. Tài sản: [[assets/opening]].
- Đối chiếu số dư với tồn kho, tài sản: [[sys/import]].

# Liên quan
- [[gl/trial-balance]], [[gl/account-ledger]], [[gl/fs-b01]].`;

g['gl/jobs'] = `# Màn này dùng để làm gì
Danh mục dự án, vụ việc, hợp đồng, công trình… dùng để gắn vào từng dòng hạch toán (ô Vụ việc) rồi xem doanh thu, chi phí, lãi lỗ theo từng vụ việc. Mỗi vụ việc có mã, tên, khách hàng, người phụ trách, giá trị hợp đồng, trạng thái và thời gian thực hiện.

# Trước khi bắt đầu
- Khách hàng của dự án có trong [[ar/customers]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Các bước thực hiện
1. Bấm Thêm.
2. Ghi Mã, Tên dự án, vụ việc (bắt buộc).
3. Chọn Khách hàng, ghi Người phụ trách, Giá trị hợp đồng.
4. Chọn Trạng thái: Kế hoạch, Đang thực hiện, Hoàn thành, Huỷ (bắt buộc).
5. Ghi Ngày bắt đầu, Ngày kết thúc, Ghi chú; đính kèm hợp đồng, giấy tờ ở khung tệp đính kèm.
6. Bấm Lưu (Ctrl+Enter).
- Sửa: chọn dòng, bấm Sửa hoặc nhấp đúp. Xoá: bấm Xoá. Chuột phải dòng để mở Tệp đính kèm, Lịch sử thay đổi.

# Các ô / cột chính
- Đang sử dụng: bỏ tick thì vụ việc không còn trong danh sách chọn khi lập chứng từ (dòng hiện mờ).
- Tệp: số tệp đính kèm; bấm để xem.

# Phần mềm tự kiểm tra
- Mã không trùng mã đã có.
- Giá trị hợp đồng không âm; ngày kết thúc phải sau ngày bắt đầu.
- Khách hàng phải thuộc đơn vị đang làm việc.
- Vụ việc đã dùng trên chứng từ thì không xoá được — bỏ tick Đang sử dụng.

# Lưu ý
- Lưới xuất Excel được. Nhập danh mục từ Excel: [[sys/import]].
- Danh mục này dùng chung với [[project/list]].

# Liên quan
- [[gl/summary-job]], [[gl/pl-by-job]], [[project/summary]], [[gl/journal-vouchers]].`;

g['gl/employees'] = `# Màn này dùng để làm gì
Danh mục nhân viên dùng làm đối tượng kế toán: tạm ứng, hoàn ứng (TK 141), phải trả người lao động, chi hộ… Nhân viên là một đối tượng chung với khách hàng, nhà cung cấp — một đối tượng có thể vừa là nhân viên vừa là khách hàng. Màn chỉ hiện các đối tượng được tick Là nhân viên.

# Trước khi bắt đầu
- Nhóm đối tượng (nếu dùng): [[ar/partner-groups]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Các bước thực hiện
1. Bấm Thêm (Là nhân viên và Đang sử dụng được tick sẵn).
2. Ghi Mã (vd NV001), Tên (bắt buộc).
3. Ghi Số CCCD / CMND, Mã số thuế, Địa chỉ, Điện thoại, Email (dùng để gửi thư nhắc hoàn ứng).
4. Ghi Số tài khoản ngân hàng, Tại ngân hàng — cần khi chi trả qua tệp lệnh chi gửi ngân hàng.
5. Bấm Lưu (Ctrl+Enter). Đính kèm giấy tờ ở khung tệp đính kèm.
- Sửa: chọn dòng, bấm Sửa hoặc nhấp đúp. Xoá: bấm Xoá. Nút Lịch sử (hoặc chuột phải) xem ai sửa gì, lúc nào.

# Các ô / cột chính
- KH, NCC, NV: vai trò của đối tượng; bỏ tick Là nhân viên thì đối tượng không còn hiện ở màn này.
- Đang sử dụng: bỏ tick thì đối tượng không còn trong danh sách chọn khi lập chứng từ (dòng hiện mờ).

# Phần mềm tự kiểm tra
- Phải chọn ít nhất một vai trò: khách hàng, nhà cung cấp hoặc nhân viên.
- Mã không trùng mã đối tượng đã có (kể cả khách hàng, nhà cung cấp).
- Nhóm đối tượng phải thuộc đơn vị đang làm việc.
- Đối tượng đã dùng trên chứng từ, số dư thì không xoá được — bỏ tick Đang sử dụng.

# Lưu ý
- Lưới xuất Excel được. Nhập danh mục từ Excel: [[sys/import]].

# Liên quan
- [[cash/advances]], [[cash/payments]], [[cash/payment-orders]], [[gl/opening]], [[gl/account-ledger]].`;

g['gl/summary-partner'] = `# Màn này dùng để làm gì
Tổng hợp phát sinh theo đối tượng: với một tài khoản (gồm các tài khoản con), cho biết mỗi đối tượng (khách hàng, nhà cung cấp, nhân viên…) có dư đầu kỳ, phát sinh Nợ, phát sinh Có và dư cuối kỳ bao nhiêu. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ; chứng từ nháp không lên báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Gõ Tài khoản (mặc định 131): gõ 131 để lấy cả các tài khoản con, gõ tài khoản chi tiết để xem riêng. Bắt buộc có tài khoản.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Mã đối tượng, Tên đối tượng: đối tượng ghi trên dòng hạch toán. Dòng (không đối tượng) gom phần phát sinh, số dư không ghi đối tượng, nằm cuối bảng.
- Dư Nợ đầu kỳ, Dư Có đầu kỳ: số dư ban đầu cộng phát sinh trước Từ ngày, tách bên theo từng đối tượng.
- Phát sinh Nợ, Phát sinh Có: trong kỳ.
- Dư Nợ cuối kỳ, Dư Có cuối kỳ: theo từng đối tượng, nên một tài khoản lưỡng tính (131, 331) hiện đủ cả khách còn nợ và khách trả trước.
- Dòng tổng ở đầu lưới cộng mọi đối tượng. Chỉ hiện đối tượng có số liệu.

# Thao tác
- Nhấp đúp một đối tượng để mở [[gl/account-ledger]] của tài khoản đó, lọc đúng đối tượng và kỳ đang xem.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Phải nhập tài khoản; Đến ngày không trước Từ ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
! Dòng (không đối tượng) trên tài khoản công nợ cho thấy có chứng từ hoặc số dư đầu kỳ thiếu đối tượng — bổ sung để công nợ từng đối tượng đúng.
- Tổng Dư Nợ cuối kỳ, Dư Có cuối kỳ khớp với dòng tài khoản đó trên [[gl/trial-balance]] khi tài khoản được đánh dấu theo dõi theo đối tượng.

# Liên quan
- [[ar/balances]], [[ap/balances]], [[ar/ledger]], [[ap/ledger]].
- [[gl/summary-job]], [[gl/summary-sub]], [[gl/opening]].`;

g['gl/summary-job'] = `# Màn này dùng để làm gì
Tổng hợp phát sinh theo vụ việc: với một tài khoản (gồm các tài khoản con), cho biết mỗi dự án, vụ việc, hợp đồng có dư đầu kỳ, phát sinh Nợ, phát sinh Có và dư cuối kỳ bao nhiêu. Dùng để xem doanh thu, chi phí, công nợ theo từng vụ việc. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Trước khi bắt đầu
- Vụ việc đã khai ở [[gl/jobs]] và được chọn ở cột Vụ việc trên dòng hạch toán khi lập chứng từ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Gõ Tài khoản (mặc định 5111). Gõ đầu số (vd 511, 6, 154) để lấy mọi tài khoản bắt đầu bằng số đó. Bắt buộc có tài khoản.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Mã vụ việc, Tên vụ việc: vụ việc ghi trên dòng hạch toán. Dòng (không vụ việc) gom phần không ghi vụ việc, nằm cuối bảng.
- Dư Nợ / Dư Có đầu kỳ, Phát sinh Nợ, Phát sinh Có, Dư Nợ / Dư Có cuối kỳ: tiền Việt.
- Dòng tổng ở đầu lưới cộng mọi vụ việc. Chỉ hiện vụ việc có số liệu.

# Thao tác
- Nhấp đúp một dòng để mở [[gl/register]] gồm các dòng hạch toán của đúng vụ việc đó trong kỳ; dòng (không vụ việc) cũng mở được.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Phải nhập tài khoản; Đến ngày không trước Từ ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
! Số dư ban đầu nhập ở [[gl/opening]] có chọn vụ việc thì vào đúng vụ việc đó; chưa chọn thì nằm ở dòng (không vụ việc).
- Với tài khoản doanh thu, chi phí, đọc cột phát sinh đúng bên (doanh thu: Phát sinh Có; chi phí: Phát sinh Nợ); số dư cuối kỳ của các tài khoản này thường bằng 0 sau kết chuyển.
- Muốn xem lãi lỗ đủ các chỉ tiêu theo vụ việc: [[gl/pl-by-job]].

# Liên quan
- [[gl/summary-partner]], [[gl/summary-stat]], [[gl/register]] (lọc theo Vụ việc để xem từng chứng từ).`;

g['gl/summary-stat'] = `# Màn này dùng để làm gì
Tổng hợp phát sinh theo mã thống kê: với một tài khoản hoặc nhóm tài khoản, cho biết mỗi mã thống kê (kênh bán, khu vực hay tiêu chí riêng của đơn vị) có dư đầu kỳ, phát sinh Nợ, phát sinh Có và dư cuối kỳ bao nhiêu. Mã thống kê hiện theo dạng cây cha – con. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Trước khi bắt đầu
- Mã thống kê đã khai ở [[gl/stat-codes]] và được chọn trên dòng hạch toán khi lập chứng từ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Gõ Tài khoản (mặc định 6 — mọi tài khoản đầu 6). Gõ đầu số khác (vd 511, 641) tuỳ nhu cầu. Bắt buộc có tài khoản.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Mã thống kê, Tên mã thống kê: mã con thụt vào dưới mã cha.
- Dòng in đậm là dòng nhóm của mã cha có mã con: cộng cả các mã con. Số ghi thẳng vào mã cha hiện thành dòng riêng ngay dưới, tên kèm (hạch toán thẳng vào mã này).
- Dòng (không mã thống kê) gom phần không ghi mã, nằm cuối bảng.
- Dòng tổng ở đầu lưới chỉ cộng các dòng thường, không cộng dòng nhóm, nên không bị tính trùng.

# Thao tác
- Nhấp đúp một dòng để mở [[gl/register]] gồm các dòng hạch toán của đúng mã thống kê đó trong kỳ (dòng nhóm gồm cả mã con); dòng (không mã thống kê) cũng mở được.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Phải nhập tài khoản; Đến ngày không trước Từ ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
! Số dư ban đầu nhập ở [[gl/opening]] có chọn mã thống kê thì vào đúng mã đó; chưa chọn thì nằm ở dòng (không mã thống kê).
- Với tài khoản chi phí, doanh thu, đọc đúng bên phát sinh (chi phí: Phát sinh Nợ; doanh thu: Phát sinh Có).

# Liên quan
- [[gl/segment-profit]], [[gl/expense-report]], [[gl/summary-job]].`;

g['gl/summary-sub'] = `# Màn này dùng để làm gì
Bảng cân đối phát sinh các tiểu khoản của một tài khoản: với một tài khoản tổng hợp (vd 112, 131, 642), liệt kê từng tài khoản chi tiết bên dưới cùng dư đầu kỳ, phát sinh Nợ, phát sinh Có và dư cuối kỳ. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Gõ Tài khoản (mặc định 112): mọi tài khoản bắt đầu bằng số này được liệt kê.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Mã tài khoản, Tên tài khoản: tài khoản chi tiết có số liệu (tài khoản cấp trên không thành dòng riêng).
- Dư Nợ / Dư Có đầu kỳ, Phát sinh Nợ, Phát sinh Có, Dư Nợ / Dư Có cuối kỳ: tiền Việt.
- Dòng tổng ở đầu lưới cộng mọi tiểu khoản.

# Thao tác
- Nhấp đúp một tài khoản để mở [[gl/account-ledger]] của tài khoản đó trong kỳ.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Đến ngày không trước Từ ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
- Tiểu khoản theo dõi theo đối tượng (131, 331…) được tách dư Nợ, dư Có theo từng đối tượng rồi mới cộng, như [[gl/trial-balance]]: khách còn nợ và khách trả trước không bù trừ. Xem theo đối tượng ở [[gl/summary-partner]].
- Để trống ô Tài khoản thì màn liệt kê mọi tài khoản chi tiết.

# Liên quan
- [[gl/trial-balance]], [[gl/account-balances]], [[gl/contra-summary]].`;

g['gl/contra-summary'] = `# Màn này dùng để làm gì
Tổng hợp phát sinh theo tài khoản, tài khoản đối ứng: với mỗi tài khoản chi tiết, cộng phát sinh Nợ, phát sinh Có trong kỳ theo từng tài khoản đối ứng và đếm số chứng từ. Trả lời câu hỏi tiền vào, ra một tài khoản từ đâu, đi đâu. Chỉ lấy chứng từ đã ghi sổ; không có số dư.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này).
2. Tài khoản: để trống để xem mọi tài khoản, hoặc gõ đầu số (vd 111, 6421) để lấy tài khoản đó và các tài khoản con.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- TK, Tên tài khoản: tài khoản chi tiết được ghi sổ.
- TK đối ứng, Tên TK đối ứng: tài khoản ở bên kia của dòng hạch toán.
- Phát sinh Nợ, Phát sinh Có: số tiền Việt của TK ghi Nợ, ghi Có đối ứng với TK đối ứng đó.
- Số chứng từ: số chứng từ khác nhau tạo nên cặp tài khoản này.

# Thao tác
- Nhấp đúp một dòng để mở [[gl/register]] lọc sẵn tài khoản, tài khoản đối ứng và kỳ — xem từng chứng từ.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Đến ngày không trước Từ ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
- Để trống Tài khoản thì mỗi dòng hạch toán xuất hiện hai lần (ở TK Nợ và ở TK Có), nên tổng Phát sinh Nợ bằng tổng Phát sinh Có.
- Tổng phát sinh của một tài khoản khớp cột Phát sinh Nợ, Phát sinh Có của tài khoản đó trên [[gl/trial-balance]] cùng kỳ.

# Liên quan
- [[gl/t-account]] (xem dạng chữ T), [[gl/account-ledger]], [[cash/journal-receipts]], [[cash/journal-payments]].`;

g['gl/account-balances'] = `# Màn này dùng để làm gì
Báo cáo số dư tài khoản: cho biết số dư Nợ, dư Có của từng tài khoản chi tiết tại một ngày. Dùng để xem nhanh số dư mọi tài khoản hoặc một nhóm tài khoản mà không cần đọc bảng cân đối phát sinh. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ đến hết Đến ngày.

# Các bước thực hiện
1. Gõ Đến ngày — ngày cần xem số dư (Từ ngày vẫn phải có, mặc định đầu năm nay).
2. Tài khoản: để trống để xem mọi tài khoản, hoặc gõ đầu số (vd 13, 331) để lấy tài khoản đó và các tài khoản con.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Mã tài khoản, Tên tài khoản: tài khoản chi tiết có số liệu.
- Dư Nợ, Dư Có: số dư tại Đến ngày, tiền Việt. Dòng tổng ở đầu lưới cộng mọi dòng.
- Tiêu đề báo cáo ghi Tại ngày kèm Đến ngày.

# Thao tác
- Nhấp đúp một tài khoản để mở [[gl/account-ledger]] của tài khoản đó, từ Từ ngày đến Đến ngày.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Đến ngày không trước Từ ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
- Tài khoản theo dõi theo đối tượng (131, 331…) được tách dư Nợ, dư Có theo từng đối tượng rồi mới cộng, như [[gl/trial-balance]]; xem từng đối tượng ở [[gl/summary-partner]].
- Chỉ hiện tài khoản có số dư hoặc có phát sinh từ Từ ngày đến Đến ngày; tài khoản có phát sinh nhưng số dư bằng 0 vẫn hiện, ô số dư để trống.

# Liên quan
- [[gl/trial-balance]], [[gl/summary-sub]], [[cash/balances]].`;

g['gl/general-journal'] = `# Màn này dùng để làm gì
Sổ nhật ký chung: liệt kê mọi chứng từ đã ghi sổ trong kỳ theo thứ tự ngày ghi sổ, mỗi dòng là một dòng hạch toán với tài khoản ghi Nợ, tài khoản ghi Có và số tiền. Gồm chứng từ của mọi phân hệ (thu, chi, ngân hàng, phiếu kế toán, mua, bán, kho, bút toán cuối kỳ). Chứng từ nháp không lên sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này).
2. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Ngày ghi sổ, Số chứng từ, Ngày CT: của chứng từ; dòng sắp theo ngày ghi sổ, số chứng từ, thứ tự dòng.
- Diễn giải: diễn giải của dòng hạch toán; dòng không ghi thì lấy diễn giải chung của chứng từ.
- TK Nợ, TK Có, Số tiền: số tiền Việt của dòng. Dòng tổng cộng cả kỳ.
- Mã đối tượng: đối tượng của dòng, trống thì theo đối tượng đầu chứng từ.

# Thao tác
- Lưới phân trang ở máy chủ (mặc định 100 dòng mỗi trang); lọc, sắp xếp theo cột trên lưới.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
- Tổng Số tiền của sổ bằng tổng Phát sinh Nợ (và tổng Phát sinh Có) trên [[gl/trial-balance]] cùng kỳ.
- Nhấp đúp một dòng để mở chứng từ gốc. Cần lọc theo tài khoản, đối tượng: dùng [[gl/register]].
- Sổ nhật ký thu tiền, chi tiền riêng: [[cash/journal-receipts]], [[cash/journal-payments]].

# Liên quan
- [[gl/ctgs]], [[gl/register]], [[gl/account-ledger]], [[gl/trial-balance]].`;

g['gl/account-ledger'] = `# Màn này dùng để làm gì
Sổ chi tiết tài khoản: liệt kê từng phát sinh của một tài khoản (gồm các tài khoản con) trong kỳ theo thứ tự ngày ghi sổ, kèm tài khoản đối ứng và số dư luỹ kế sau mỗi dòng. Có thể lọc theo một đối tượng để xem như sổ chi tiết công nợ. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Chọn Tài khoản (mặc định 1111). Chọn tài khoản tổng hợp (vd 112) để gộp các tài khoản con.
3. Đối tượng: để Tất cả, hoặc chọn một đối tượng để chỉ lấy dòng và số dư của đối tượng đó.
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Đầu trang: Đầu kỳ, PS Nợ, PS Có, Cuối kỳ của cả kỳ (không chỉ trang đang xem); Cuối kỳ âm ghi kèm (dư Có).
- Dòng đầu Số dư đầu kỳ: số dư ban đầu cộng phát sinh trước Từ ngày.
- TK: tài khoản chi tiết của dòng. TK đối ứng: tài khoản bên kia.
- Phát sinh Nợ, Phát sinh Có: tiền Việt.
- Dư Nợ, Dư Có: số dư luỹ kế sau dòng đó, hiện ở bên tương ứng.
- Mã đối tượng, Tên đối tượng, Vụ việc: theo dòng hạch toán.

# Thao tác
- Nhấp đúp một dòng (hoặc chuột phải, In chứng từ …): chứng từ mua bán thì mở màn chứng từ đó, chứng từ khác thì mở bản in.
- Lưới phân trang ở máy chủ; Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.
- Nhiều báo cáo khác mở thẳng màn này khi nhấp đúp (bảng cân đối phát sinh, tổng hợp theo đối tượng…), với tài khoản, đối tượng, kỳ đã chọn sẵn.

# Phần mềm tự kiểm tra
- Phải chọn tài khoản; Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
- Số dư là số ròng của mọi dòng đang xem; tài khoản lưỡng tính (131, 331) nên chọn Đối tượng để đọc đúng công nợ từng người.
- Cuối kỳ khớp với dòng tài khoản đó trên [[gl/trial-balance]] (trường hợp không chọn đối tượng và tài khoản không theo dõi theo đối tượng).

# Liên quan
- [[gl/t-account]], [[gl/trial-balance]], [[gl/summary-partner]], [[cash/cash-book]], [[ar/ledger]], [[ap/ledger]].`;

g['gl/fx-ledger'] = `# Màn này dùng để làm gì
Sổ theo dõi thanh toán bằng ngoại tệ (mẫu S33-DN): theo dõi một tài khoản theo một loại ngoại tệ, cho biết từng phát sinh với tỷ giá, số nguyên tệ, số quy đổi tiền Việt và số dư luỹ kế cả hai; kèm bảng tổng hợp theo đối tượng. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ bằng loại tiền đó.

# Trước khi bắt đầu
- Số dư đầu kỳ ngoại tệ nhập đủ nguyên tệ và tiền Việt ở [[gl/opening]]; loại tiền, tỷ giá ở [[cash/currencies]].

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Chọn Tài khoản (mặc định 1122): chỉ có tài khoản đang dùng thuộc nhóm 11, 12, 13, 14, 22, 24, 33, 34, 35. Sổ lấy cả tài khoản con.
3. Loại tiền: phần mềm tự chọn loại ngoại tệ đầu tiên có trên tài khoản; loại chưa có phát sinh ghi kèm (chưa có phát sinh).
4. Bấm Xem. Sổ tự chạy lại khi đổi Loại tiền hoặc chọn đối tượng.

# Các ô / cột chính
- Bảng trên (theo đối tượng): Đầu kỳ, PS Nợ, PS Có, Cuối kỳ — mỗi chỉ tiêu có cột nguyên tệ và cột VNĐ. Dòng (Không có đối tượng) nằm cuối.
- Bảng dưới (chi tiết): Ngày ghi sổ, Số chứng từ, Diễn giải, Đối tượng, TK đối ứng, Tỷ giá, Nợ / Có (nguyên tệ và VNĐ), Số dư (nguyên tệ và VNĐ) luỹ kế.
- Tỷ giá = số VNĐ chia số nguyên tệ của dòng. Dòng không có tỷ giá là chênh lệch tỷ giá hoặc đánh giá lại, chỉ có tiền Việt.
- Đầu trang: Đầu kỳ, cuối kỳ cả nguyên tệ và VNĐ.

# Thao tác
- Bấm một đối tượng ở bảng trên để bảng dưới chỉ hiện dòng của đối tượng đó; bấm Tất cả đối tượng để bỏ lọc.
- Nhấp đúp một dòng ở bảng dưới để mở chứng từ.
- Mỗi bảng xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Khoảng ngày tối đa 10 năm.
- Phải chọn tài khoản có trong hệ thống tài khoản và loại ngoại tệ (không phải VND) có trong danh mục; Từ ngày không sau Đến ngày.

# Lưu ý
! Dải Tài khoản chưa có phát sinh ngoại tệ cho biết tài khoản chưa có số liệu ngoại tệ nào — chọn loại tiền để xem.
- Số dư VNĐ cuối kỳ gồm cả phần đánh giá lại tỷ giá đã ghi sổ.

# Liên quan
- [[ar/fx-ledger]], [[ap/fx-ledger]] (S32-DN), [[cash/fx-out-rate]], [[gl/period-end]], [[gl/account-ledger]].`;

g['gl/capital-ledger'] = `# Màn này dùng để làm gì
Sổ theo dõi chi tiết nguồn vốn kinh doanh (mẫu S44-DN): theo dõi tài khoản vốn chủ sở hữu (mặc định 411), gồm số dư đầu kỳ, từng khoản tăng, cộng phát sinh tăng, các khoản giảm và số dư cuối kỳ, chia cột theo tài khoản chi tiết; lọc được theo người góp vốn. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Chọn Tài khoản: các tài khoản đang dùng bắt đầu bằng 41, tối đa 4 số (411, 4111, 4112…).
3. Người góp vốn: để Tất cả, hoặc chọn một đối tượng để chỉ xem vốn của người đó.
4. Vụ việc: để Tất cả hoặc chọn một vụ việc.
5. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Tài khoản tính chất dư Có (411, 4111): tiêu đề ghi TK dư Có, phát sinh tăng là bên Có. Tài khoản khác (vd 4112 lưỡng tính) thì tăng là bên Nợ như sổ chi phí.
- Dòng Số dư đầu kỳ (dư Có): số dư ban đầu cộng phát sinh trước Từ ngày.
- Các dòng tăng: phát sinh bên Có (góp vốn, bổ sung vốn…), mỗi dòng sổ cái một dòng; dòng Cộng số phát sinh tăng (ghi Có).
- Dòng Ghi Nợ TK … (giảm) và các dòng giảm bên dưới (chữ mờ): phát sinh bên Nợ (trả vốn, giảm vốn…).
- Dòng Số dư cuối kỳ.
- Tổng số tiền và các cột tài khoản chi tiết (vd 4111, 4112): số tiền chia theo tài khoản chi tiết của dòng.

# Thao tác
- Nhấp đúp một dòng chứng từ để mở chứng từ.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Khoảng ngày tối đa 10 năm.
- Phải chọn tài khoản có trong hệ thống tài khoản; Từ ngày không sau Đến ngày.

# Lưu ý
! Muốn theo dõi vốn theo từng người góp vốn, chọn đối tượng trên dòng hạch toán vốn và nhập số dư ban đầu theo đối tượng ở [[gl/opening]].
- Chọn Vụ việc thì số dư đầu kỳ gồm số dư ban đầu đã ghi vụ việc đó ở [[gl/opening]] và phát sinh trước Từ ngày của vụ việc.
- Số dư cuối kỳ khớp dư Có của tài khoản trên [[gl/trial-balance]] khi không lọc người góp vốn, vụ việc.

# Liên quan
- [[gl/account-ledger]], [[gl/summary-partner]], [[gl/journal-vouchers]], [[gl/fs-b01]].`;

g['gl/register'] = `# Màn này dùng để làm gì
Bảng kê chứng từ: liệt kê mọi dòng sổ cái của chứng từ đã ghi sổ trong kỳ, lọc theo tài khoản, tài khoản đối ứng, đối tượng, vụ việc, loại chứng từ. Dùng để lọc tìm số liệu, rà soát chứng từ theo một tiêu chí và mở nhanh chứng từ gốc.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Lọc tuỳ chọn: TK (đầu số, vd 131 lấy cả tài khoản con), TK đ.ứng (đầu số), Đối tượng, Vụ việc, Mã thống kê (hiện khi đã khai ở [[gl/stat-codes]]; mã cha chọn được "gồm mã con" hoặc "chỉ mã này"), loại chứng từ (mặc định Mọi loại chứng từ). Ô đối tượng, vụ việc, mã thống kê có dòng "(không …)" để tìm dòng hạch toán chưa ghi tiêu thức đó.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Ngày CT, Mã CT (loại chứng từ), Số CT, Ngày ghi sổ.
- Mã khách, Tên khách: đối tượng của dòng hạch toán.
- Tài khoản, TK đối ứng, Phát sinh Nợ, Phát sinh Có: tiền Việt. Dòng tổng ở đầu lưới.
- Vụ việc: mã vụ việc của dòng.

# Thao tác
- Nhấp đúp một dòng (hoặc chuột phải, In chứng từ …): chứng từ mua bán thì mở màn chứng từ đó, chứng từ khác thì mở bản in.
- Lưới phân trang ở máy chủ; lọc, sắp xếp theo cột trên lưới. Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.
- Từ [[gl/contra-summary]], nhấp đúp một cặp tài khoản sẽ mở màn này lọc sẵn TK, TK đ.ứng và kỳ. Cũng mở lọc sẵn từ [[gl/summary-job]], [[gl/summary-stat]], [[gl/t-account]], [[cash/loans]] (lọc theo khế ước — bấm bỏ lọc để xem mọi khế ước), [[cash/daily-balances]].

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
- Mỗi dòng hạch toán có hai dòng sổ cái (bên Nợ, bên Có). Không lọc TK thì một chứng từ hiện ở cả hai tài khoản; lọc TK để mỗi khoản chỉ hiện một lần.
- Chỉ gồm chứng từ đã ghi sổ; chứng từ nháp xem ở [[gl/post-batch]].

# Liên quan
- [[gl/contra-summary]], [[gl/general-journal]], [[gl/account-ledger]].`;

g['gl/t-account'] = `# Màn này dùng để làm gì
Sổ chữ T của một tài khoản: trình bày một tài khoản (gồm các tài khoản con) theo dạng chữ T — số dư đầu kỳ, bên Nợ và bên Có cộng theo từng tài khoản đối ứng, cộng phát sinh mỗi bên và số dư cuối kỳ. Dùng để nắm nhanh tài khoản tăng, giảm từ đâu. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Chọn Tài khoản (mặc định 111).
3. TK đối ứng: Chi tiết (theo tài khoản chi tiết), Cấp 1 (3 số) hoặc Cấp 2 (4 số) để gộp tài khoản đối ứng.
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Số dư đầu kỳ, Số dư cuối kỳ: ghi Nợ hoặc Có kèm số tiền.
- Bên NỢ, bên CÓ: mỗi dòng là một TK đối ứng với Tên tài khoản và Số tiền; dòng Cộng phát sinh cuối mỗi bên.
- Đưa chuột lên một dòng để xem số chứng từ của dòng đó.
- Tên ghi (nội bộ), chữ mờ: đối ứng giữa các tài khoản con của chính tài khoản đang xem (vd 1121 với 1122 khi xem 112).

# Thao tác
- Bấm một TK đối ứng để mở [[gl/register]] lọc đúng cặp tài khoản đó trong cùng kỳ. Nút Sổ chi tiết mở [[gl/account-ledger]] của tài khoản đang xem.
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Phải chọn tài khoản có trong hệ thống tài khoản; Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
- Số dư đầu kỳ, cuối kỳ là số ròng của cả tài khoản; tài khoản lưỡng tính theo đối tượng (131, 331) xem tách hai bên ở [[gl/trial-balance]].
- Màn này không có lưới nên không xuất Excel; cần xuất thì dùng [[gl/contra-summary]] với cùng tài khoản.

# Liên quan
- [[gl/contra-summary]], [[gl/account-ledger]], [[gl/trial-balance]].`;

g['gl/trial-balance'] = `# Màn này dùng để làm gì
Bảng cân đối phát sinh các tài khoản: cho biết mọi tài khoản có dư Nợ, dư Có đầu kỳ, phát sinh Nợ, phát sinh Có trong kỳ và dư Nợ, dư Có cuối kỳ, có cộng lên tài khoản cấp trên. Dùng để kiểm tra sổ sách cân đối trước khi lập báo cáo tài chính. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Cấp TK: Tất cả, Cấp 1, Đến cấp 2 hoặc Đến cấp 3.
3. Đánh dấu Hiện TK không số liệu nếu muốn thấy cả tài khoản không có số dư, phát sinh.
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Tài khoản, Tên tài khoản: tài khoản cấp trên in đậm, tài khoản cấp 1 có nền riêng; tài khoản chi tiết thụt vào theo cấp.
- Dư Nợ / Dư Có đầu kỳ, Phát sinh Nợ, Phát sinh Có, Dư Nợ / Dư Có cuối kỳ: tiền Việt.
- Tài khoản đánh dấu theo dõi theo đối tượng (131, 331…) được tách dư Nợ, dư Có theo từng đối tượng rồi mới cộng, nên hiện đủ cả hai bên thay vì bù trừ.
- Dòng tổng ở đầu lưới cộng các tài khoản cấp 1.
- Nhãn Cân đối: tổng Nợ = tổng Có ở cả ba cặp cột; nhãn đỏ Chưa cân đối khi có cặp cột lệch.

# Thao tác
- Nhấp đúp một tài khoản để mở [[gl/account-ledger]] cùng kỳ. Chuột phải để chọn Xem sổ chi tiết TK hoặc Xem sổ chữ T của TK ([[gl/t-account]]).
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
! Chưa cân đối thường do số dư ban đầu nhập lệch Nợ / Có — kiểm tra ở [[gl/opening]].
- Dòng tên (không có trong danh mục): có số liệu ở tài khoản đã xoá khỏi hệ thống tài khoản; vẫn hiện để tổng không lệch.
- Số dư tính liên tục từ số dư ban đầu, không cần bút toán chuyển số dư sang năm sau.

# Liên quan
- [[gl/period-end]], [[gl/fs-b01]], [[gl/fs-b02]], [[gl/account-balances]], [[gl/summary-sub]], [[gl/contra-summary]].`;

g['gl/expense-items'] = `# Màn này dùng để làm gì
Khai danh mục khoản mục phí (tiếp khách, xăng xe, quảng cáo…) dạng cây để theo dõi chi phí theo mục đích quản trị, ngoài tài khoản. Khoản mục chọn trên dòng chứng từ được ghi xuống sổ cái cùng bút toán. Khoản mục cha dùng để gom số liệu của các khoản mục con trên báo cáo.

# Trước khi bắt đầu
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter).
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá; chuột phải vào dòng có Sửa, Xoá, Lịch sử thay đổi.
3. Bấm Lịch sử để xem ai sửa gì, lúc nào.
4. Lưới xuất Excel được; dòng ngừng dùng hiện mờ.

# Các ô / cột chính
- Mã khoản mục phí (bắt buộc, tối đa 30 ký tự), Tên khoản mục phí (bắt buộc).
- Khoản mục cha: trống là cấp cao nhất. Báo cáo cộng dồn số của khoản mục con lên khoản mục cha.
- Đang dùng: bỏ tích thì khoản mục không còn hiện trong ô chọn trên chứng từ nhưng số liệu cũ vẫn giữ.
- Số dòng chứng từ: số dòng chứng từ tiền / phiếu kế toán đã gắn khoản mục này.

# Chọn khoản mục ở đâu
- Chứng từ thu, chi tiền và [[gl/journal-vouchers|phiếu kế toán]]: ô Khoản mục phí hiện ở dòng có TK chi phí đầu 6 hoặc 8 (hoặc dòng đã gắn khoản mục), khi danh mục có ít nhất một khoản mục đang dùng.
- Chứng từ mua, bán: cột Khoản mục phí ở dòng hàng.
- Đề nghị chi, ngân sách theo khoản mục phí: [[cash/requests]], [[gl/budgets]].

# Phần mềm tự kiểm tra
- Mã đã có trong đơn vị thì báo "Mã hoặc số chứng từ đã tồn tại."
- Khoản mục cha phải thuộc đơn vị đang làm việc, không được là chính nó hoặc khoản mục con của nó.
- Khoản mục đã gắn trên chứng từ hoặc đang là khoản mục cha của khoản mục khác thì không xoá được ("Dữ liệu đang được sử dụng ở nơi khác…") — bỏ tích Đang dùng thay cho xoá.
- Đề nghị chi, chứng từ mua bán chỉ nhận khoản mục đang dùng.

# Liên quan
- [[gl/expense-report]], [[gl/expense-analysis]], [[gl/budgets]], [[gl/budget-compare]], [[cash/cash-analysis]].`;

g['gl/stat-codes'] = `# Màn này dùng để làm gì
Khai mã thống kê — tiêu chí theo dõi riêng của đơn vị như bộ phận, kênh bán, khu vực, hạng mục — ngoài đối tượng, vụ việc, khoản mục phí. Mã chọn trên dòng chứng từ được ghi xuống sổ cái cùng bút toán, dùng để tách doanh thu, chi phí, lãi lỗ theo từng mã. Mã cha dùng để xếp nhóm và gộp số liệu.

# Trước khi bắt đầu
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter).
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá; chuột phải vào dòng có Sửa, Xoá, Lịch sử thay đổi.
3. Bấm Lịch sử để xem ai sửa gì, lúc nào. Lưới xuất Excel được.

# Các ô / cột chính
- Mã thống kê (bắt buộc, tối đa 30 ký tự), Tên mã thống kê (bắt buộc).
- Mã cha: trống là cấp cao nhất.
- Đang dùng: bỏ tích thì mã không còn hiện trong ô chọn trên chứng từ, số liệu cũ vẫn giữ.
- Số chứng từ: số chứng từ (tiền, phiếu kế toán, mua bán) đã gắn mã này.

# Dùng mã thống kê ở đâu
- Cột Mã thống kê ở bảng dòng của chứng từ tiền, [[gl/journal-vouchers|phiếu kế toán]], chứng từ mua, bán — cột chỉ hiện khi đơn vị có ít nhất một mã đang dùng.
- Ngân sách theo bộ phận: cột Bộ phận ở [[gl/budgets]].
- Giới hạn người dùng theo bộ phận: [[sys/access-control]] — mã cha gồm cả các mã con.

# Phần mềm tự kiểm tra
- Mã đã có trong đơn vị thì báo "Mã hoặc số chứng từ đã tồn tại."
- Mã cha phải thuộc đơn vị đang làm việc, không được là chính nó hoặc mã con của nó.
- Mã đã gắn trên chứng từ hoặc đang là mã cha của mã khác thì không xoá được — bỏ tích Đang dùng thay cho xoá.

# Liên quan
- [[gl/summary-stat]], [[gl/segment-profit]], [[gl/expense-analysis]], [[gl/revenue-analysis]].`;

g['gl/segment-profit'] = `# Màn này dùng để làm gì
Báo cáo quản trị lãi lỗ theo bộ phận, kênh bán, khu vực: mỗi mã thống kê một cột, các dòng theo kết quả kinh doanh (doanh thu, giảm trừ, giá vốn, doanh thu và chi phí tài chính, chi phí bán hàng, quản lý, thu nhập và chi phí khác). Chi phí chung chưa gắn mã được phân bổ cho các mã theo tiêu thức chọn. Báo cáo không ghi sổ.

# Trước khi bắt đầu
- Đã khai mã thống kê ở [[gl/stat-codes]] và gắn mã trên dòng hoá đơn, phiếu chi, phiếu kế toán.

# Các bước thực hiện
1. Chọn Từ … đến (mặc định từ đầu tháng đến hôm nay).
2. Chọn Từng mã thống kê hoặc Gộp theo mã cấp 1 (cộng các mã con vào mã gốc của cây).
3. Chọn tiêu thức phân bổ: Theo doanh thu thuần, Theo lợi nhuận gộp, Theo giá vốn, Chia đều các mã, hoặc Không phân bổ.
4. Đánh dấu nhóm Chi phí chung: 641 bán hàng, 642 quản lý (mặc định), 635 tài chính, 811 khác. Bỏ hết dấu thì không nhóm nào được phân bổ.
5. Báo cáo tự tính lại mỗi khi đổi điều kiện; bấm Làm tươi để tính lại.

# Đọc kết quả
- Cột từng mã, cột Chưa gắn mã và Tổng cộng. Cột Tổng cộng bằng báo cáo kết quả kinh doanh của kỳ (không tính bút toán kết chuyển cuối kỳ).
- Dòng Lợi nhuận trực tiếp (trước phân bổ chi phí chung), Chi phí chung phân bổ, Lợi nhuận sau phân bổ (trước thuế). Số âm tô đỏ.
- Dòng ghi chú trên lưới cho biết tổng chi phí chung chưa gắn mã và tiêu thức đang dùng.

# Cách phân bổ
- Chi phí chung = phần chưa gắn mã của các nhóm TK đã đánh dấu. Mã nhận phần chia theo tỷ lệ tiêu thức (số âm tính là 0); Chia đều chỉ chia cho mã có số liệu. Làm tròn đồng, phần lệch dồn vào mã có tiêu thức lớn nhất.
- Cột Chưa gắn mã trừ đúng phần đã phân bổ, nên Tổng cộng không đổi.

# Lưu ý
! Không mã nào có số liệu theo tiêu thức đã chọn thì chi phí chung không được phân bổ — màn báo bằng chữ đỏ.
- Lưới xuất Excel được.

# Liên quan
- [[gl/summary-stat]], [[gl/pl-by-job]], [[gl/fs-b02]].`;

g['gl/expense-report'] = `# Màn này dùng để làm gì
Chi phí theo khoản mục phí, từng tháng: cộng phát sinh Nợ − Có của các tài khoản chi phí (mặc định đầu 6 và 8) theo khoản mục phí gắn trên dòng hạch toán. Khoản mục cha cộng dồn các khoản mục con; phần chưa gắn khoản mục hiện thành một dòng riêng.

# Trước khi bắt đầu
- Đã khai khoản mục phí ở [[gl/expense-items]] và chọn khoản mục trên dòng chứng từ chi phí.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay).
2. Ô TK chi phí: các đầu số tài khoản, cách nhau dấu phẩy (mặc định 6,8; vd 641,642 để chỉ xem chi phí bán hàng, quản lý).
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Mã, Khoản mục phí: thụt lề theo cấp; khoản mục có con in đậm.
- Cột T01/…: số từng tháng trong kỳ. Cộng: tổng cả kỳ.
- Dòng Chưa gắn khoản mục phí: phát sinh trên các TK đã chọn mà dòng chứng từ không gắn khoản mục.

# Lưu ý
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc để dùng lại. Lưới xuất Excel được.
- Xem chi tiết từng dòng, cộng nhóm theo nhiều tiêu chí: [[gl/expense-analysis]].

! Không tính bút toán kết chuyển cuối kỳ (KC) — số liệu vẫn đúng sau khi đã kết chuyển chi phí sang 911.

# Liên quan
- [[gl/budget-compare]], [[gl/segment-profit]].`;

g['gl/budgets'] = `# Màn này dùng để làm gì
Lập kế hoạch, ngân sách năm theo từng tháng cho các tài khoản doanh thu, thu nhập (loại 5, 7) và chi phí (loại 6, 8), chi tiết được theo vụ việc, khoản mục phí, bộ phận. Mỗi năm một bản "đang dùng" để so sánh với thực hiện và kiểm soát chi khi lập đề nghị mua hàng, đơn mua hàng, đề nghị chi.

# Trước khi bắt đầu
- Hệ thống tài khoản: [[gl/accounts]]. Vụ việc: [[gl/jobs]]. Khoản mục phí, bộ phận (mã thống kê): [[gl/expense-items]], [[gl/stat-codes]].
- Quyền: xem báo cáo để mở màn; quyền lập ngân sách để thêm, sửa, xoá và đổi tuỳ chọn kiểm soát.

# Lập ngân sách
1. Bấm Thêm (sửa: chọn dòng rồi bấm Sửa hoặc nhấp đúp).
2. Nhập Năm, Tên; để tích Đang dùng để so sánh nếu đây là bản chính của năm.
3. Lấy nhanh số năm trước: nhập Tăng trưởng % rồi bấm Lấy từ năm (năm trước) — mỗi TK doanh thu, chi phí có phát sinh một dòng, số tháng = thực hiện tháng đó × (1 + tăng trưởng), làm tròn nghìn đồng.
4. Hoặc nhập từng dòng: Tài khoản, Vụ việc, Khoản mục phí, Bộ phận (hai cột này hiện khi đơn vị có khai báo), Diễn giải, số tiền T1…T12. Bấm Thêm dòng để thêm.
5. Nút trên dòng: Chép T1 cho cả năm; ÷ chia đều tổng năm cho 12 tháng (tròn nghìn, tháng 12 nhận phần lẻ); Xoá dòng.
6. Bấm Lưu.

# Các ô / cột chính
- Tài khoản: chọn TK loại 5–8 (trừ 911). TK cấp trên (vd 642) gom mọi TK con khi so thực hiện.
- Vụ việc, Khoản mục phí, Bộ phận để trống là mọi giá trị; khoản mục phí, bộ phận gồm cả mã con.
- Dòng cuối: Tổng chi theo tháng (không gồm TK loại 5, 7). Lưới chính có Tổng thu, Tổng chi của từng bản.

# Kiểm soát khi phát sinh
- Bấm Kiểm soát khi phát sinh: chọn Khi vượt ngân sách (Tắt / Cảnh báo — vẫn lưu được / Chặn — chỉ người có quyền vượt ngân sách lưu được, phải ghi lý do), Kỳ kiểm tra (tháng phát sinh, luỹ kế từ đầu năm, cả năm), Cảnh báo sớm khi đã dùng (%).
- Còn lại = ngân sách kỳ − thực hiện trên sổ cái − cam kết còn mở (đề nghị mua, đơn mua, đề nghị chi chưa thực hiện hết). Chỉ kiểm tra dòng chi phí.
- Bấm Nhật ký vượt ngân sách để xem ai đã lưu chứng từ vượt, lý do, dòng ngân sách vượt.

# Phần mềm tự kiểm tra
- Năm từ 2000 đến 2100; Tên 1–150 ký tự, không trùng tên trong cùng năm. Phải có ít nhất một dòng (tối đa 2.000); dòng có số mà chưa chọn tài khoản thì báo lỗi.
- Số tiền VND không có số lẻ. TK phải có trong hệ thống tài khoản và đang dùng.
- Cùng TK, vụ việc, khoản mục phí, bộ phận nhập hai dòng thì báo trùng — gộp thành một dòng.
- Đánh dấu một bản đang dùng thì bản đang dùng khác cùng năm tự bỏ đánh dấu.
- Ngưỡng cảnh báo sớm phải trên 0 và dưới 100%.

# Liên quan
- [[gl/budget-compare]], [[purchase/requests]], [[purchase/orders]], [[cash/requests]].`;

g['gl/budget-compare'] = `# Màn này dùng để làm gì
So sánh kế hoạch, ngân sách với số thực hiện trên sổ cái theo từng dòng ngân sách cho khoảng tháng chọn; với dòng chi phí cho biết thêm cam kết còn mở và số còn được chi. Thực hiện lấy chứng từ đã ghi sổ của năm ngân sách, không tính bút toán kết chuyển lãi lỗ và kết chuyển giá thành.

# Trước khi bắt đầu
- Đã lập ngân sách ở [[gl/budgets]].

# Các bước thực hiện
1. Chọn Ngân sách (mặc định bản đang dùng của năm nay).
2. Chọn Từ tháng … đến (mặc định từ tháng 1 đến tháng hiện tại). Kết quả tự tính lại mỗi khi đổi.
3. Nhấp đúp dòng có Cam kết còn mở để xem danh sách đề nghị mua, đơn mua, đề nghị chi tạo nên cam kết; nhấp đúp tiếp để mở chứng từ.

# Các ô / cột chính
- Thực hiện: TK doanh thu, thu nhập (loại 5, 7) lấy phát sinh Có − Nợ; TK khác lấy Nợ − Có. Gồm mọi TK con của TK trên dòng; lọc theo vụ việc, khoản mục phí (gồm mã con), bộ phận (gồm mã con) nếu dòng có ghi.
- Cam kết còn mở, Còn được chi (= Ngân sách − Thực hiện − Cam kết): chỉ dòng chi phí; âm tô đỏ.
- Chênh lệch = Thực hiện − Ngân sách. Tỷ lệ thực hiện = Thực hiện / Ngân sách (%); trống khi ngân sách bằng 0.
- Đánh giá: Đạt khi doanh thu ≥ ngân sách hoặc chi phí ≤ ngân sách; ngược lại Chưa đạt (doanh thu) / Vượt chi (chi phí). Dòng thu có nhãn "thu".

# Lưu ý
- Excel theo tháng: xuất ngân sách (NS) và thực hiện (TH) từng tháng cả năm của mọi dòng, kèm vụ việc, khoản mục phí, bộ phận. Lưới cũng xuất Excel được.

# Liên quan
- [[gl/expense-report]], [[gl/expense-analysis]], [[gl/pl-by-job]].`;

g['gl/pl-by-job'] = `# Màn này dùng để làm gì
Kết quả kinh doanh theo vụ việc: mỗi vụ việc một cột, các chỉ tiêu từ doanh thu bán hàng đến tổng lợi nhuận trước thuế. Số liệu lấy theo vụ việc ghi trên dòng hạch toán đã ghi sổ, trước kết chuyển cuối kỳ.

# Trước khi bắt đầu
- Vụ việc đã khai ở [[gl/jobs]] và được chọn trên dòng chứng từ doanh thu, giá vốn, chi phí.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay).
2. Bấm Xem. Màn tự chạy một lần khi mở.

# Cách tính
- Doanh thu (511), thu nhập tài chính (515), thu nhập khác (711): phát sinh Có − Nợ. Giảm trừ (521), giá vốn (632), chi phí tài chính (635), bán hàng (641), quản lý (642), chi phí khác (811): Nợ − Có.
- Doanh thu thuần = 1 − 2; Lợi nhuận gộp = 3 − 4; Lợi nhuận thuần từ HĐKD = 5 + 6 − 7 − 8 − 9; Lợi nhuận khác = 11 − 12; Tổng lợi nhuận trước thuế = 10 + 13.
- Cột (không vụ việc) gồm các dòng hạch toán không gắn vụ việc; cột Tổng cộng cộng mọi cột.

# Lưu ý
- Di chuột lên tiêu đề cột để xem tên vụ việc. Số âm tô đỏ.
- Tách theo bộ phận, kênh bán (mã thống kê) và phân bổ chi phí chung: [[gl/segment-profit]]. Báo cáo tự thiết kế theo vụ việc: [[gl/mgmt-reports]].

# Liên quan
- [[gl/summary-job]], [[gl/fs-b02]].`;

g['gl/mgmt-reports'] = `# Màn này dùng để làm gì
Báo cáo quản trị do đơn vị tự thiết kế: mỗi dòng là một chỉ tiêu với công thức lấy số từ sổ cái (phát sinh, số dư theo tài khoản, lọc vụ việc, đối tượng) hoặc từ hoá đơn bán (doanh số, giá vốn, số lượng). Xem theo một kỳ, so sánh kỳ trước, từng tháng, từng quý hoặc theo vụ việc.

# Trước khi bắt đầu
- Quyền: xem báo cáo để chạy; sửa danh mục để tạo, thiết kế, sao chép, xoá báo cáo.

# Tạo báo cáo
1. Nhanh nhất: bấm Từ mẫu có sẵn và chọn Tạo ở một mẫu — Kết quả kinh doanh quản trị, Tiền và công nợ, Kết quả theo vụ việc / công trình, Doanh số, lãi gộp theo hàng hoá. Mã trùng thì phần mềm thêm hậu tố -2, -3…
2. Hoặc bấm Báo cáo mới / Sao chép (từ báo cáo đang chọn). Nhập Mã báo cáo, Tên báo cáo, Mô tả.
3. Nhập từng dòng: Mã (để tham chiếu, vd DT), Chỉ tiêu, Công thức (trống là dòng tiêu đề), Cấp thụt lề 0–4, Đậm, Kiểu (Tiền, %, Số). Dùng nút trên dòng để lên, xuống, chèn, xoá dòng.
4. Bấm Hướng dẫn công thức để xem cú pháp; bấm Kiểm tra công thức trước khi Lưu.

# Cú pháp công thức
- PS(642): phát sinh Nợ − Có (TK là đầu số, gồm TK con). PSN / PSC: phát sinh Nợ / Có; sau @ là TK đối ứng, vd PSN(111,112@131).
- DK / CK: số dư Nợ ròng đầu kỳ / cuối kỳ (dư Có ra số âm). CKN / CKC (DKN / DKC): dư Nợ / dư Có chi tiết theo đối tượng.
- DSB(), GVB(), SLB(): doanh số chưa thuế, giá vốn, số lượng từ hoá đơn bán (trừ hàng trả lại).
- Bộ lọc sau dấu chấm phẩy: vv= vụ việc, dt= đối tượng, nhom= nhóm đối tượng; hoá đơn bán thêm hang=, nhomhang=.
- [DT] − [GV]: tham chiếu dòng khác theo mã; dùng + − × ÷ và ngoặc; chia cho 0 ra 0.

# Xem báo cáo
1. Chọn báo cáo, kỳ (Kỳ nhanh, Từ ngày, Đến ngày) và Cách xem; chọn Đơn vị tính (Đồng, Nghìn đồng, Triệu đồng).
2. Theo vụ việc: bấm nút Mọi vụ việc để chọn vụ việc làm cột (không chọn = mọi vụ việc có phát sinh); có thêm cột Chưa gắn vụ việc và Cộng.
3. Bấm Xem (đổi báo cáo hoặc cách xem thì tự chạy lại).

# Phần mềm tự kiểm tra
- Mã báo cáo bắt buộc, chỉ chữ không dấu, số, _ . - (tối đa 30 ký tự), không trùng; tên tối đa 200 ký tự; mẫu 1–500 dòng.
- Mỗi dòng phải có tên; mã dòng không trùng; [mã] phải trỏ tới dòng có thật; không được tham chiếu vòng; hàm, tài khoản, bộ lọc phải đúng cú pháp.
- Từng tháng tối đa 24 tháng, từng quý tối đa 12 quý (có thêm cột Cả kỳ); theo vụ việc tối đa 40 cột.
- Bộ lọc ghi mã vụ việc / đối tượng / hàng không có thì báo cảnh báo vàng trên báo cáo.

# Lưu ý
! Số phát sinh đã loại bút toán kết chuyển cuối kỳ; số dư gồm số dư đầu kỳ. Theo vụ việc: số dư đầu kỳ không có vụ việc nằm ở cột Chưa gắn vụ việc.
- So sánh kỳ trước: thêm cột Chênh lệch và Tăng / giảm (%) = (kỳ này − kỳ trước) / |kỳ trước| × 100; kỳ trước bằng 0 thì để trống. Kỳ trọn tháng thì lùi đúng số tháng, còn lại lùi đúng số ngày.
- Lưới xuất Excel được; nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc.

# Liên quan
- [[gl/fs-b02]], [[gl/pl-by-job]], [[gl/ratios]].`;

g['gl/ratios'] = `# Màn này dùng để làm gì
Tính các chỉ số phân tích báo cáo tài chính từ Bảng cân đối kế toán (B01) và Báo cáo kết quả hoạt động kinh doanh (B02): cơ cấu tài chính, khả năng thanh toán, hiệu quả hoạt động, khả năng sinh lời. So kỳ này với kỳ liền trước hoặc cùng kỳ năm trước và với tiêu chuẩn của đơn vị.

# Trước khi bắt đầu
- Số liệu kỳ xem và kỳ so sánh đã ghi sổ đủ — chỉ số tính từ [[gl/fs-b01]] và [[gl/fs-b02]] của từng kỳ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định tháng này).
2. Chọn So với kỳ liền trước (mặc định) hoặc So với cùng kỳ năm trước.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Đọc kết quả
- Đầu trang: số ngày của kỳ, kỳ so sánh, Tổng tài sản, Doanh thu thuần, LNST; số chỉ số nằm ngoài tiêu chuẩn.
- Cột Kỳ trước, Kỳ này (ngoài tiêu chuẩn tô đỏ), +/− (mũi tên xanh là tốt lên, đỏ là xấu đi), Tiêu chuẩn (dấu * là tiêu chuẩn đơn vị đã sửa), Cách tính (theo mã chỉ tiêu B01, B02 trong ngoặc vuông).
- Di chuột lên dòng để xem giải thích chỉ số.

# Cách tính
- Bình quân = (đầu kỳ + cuối kỳ) / 2; đầu kỳ là B01 cuối ngày trước ngày bắt đầu kỳ. Mẫu số bằng 0 thì không tính (—).
- Kỳ liền trước: kỳ trọn tháng thì lùi đúng số tháng, còn lại lùi đúng số ngày.
- Chỉ số vòng quay tính trong kỳ, được quy năm (× 365 / số ngày) khi so với tiêu chuẩn. ROA, ROE trong kỳ báo cáo, chưa quy năm.

# Tiêu chuẩn
- Người quản trị bấm Tiêu chuẩn để sửa cận Từ (≥), Đến (≤) từng chỉ số; để trống cả hai là không đánh giá; Dùng mặc định trả về mức của phần mềm.
- Cận dưới không được lớn hơn cận trên.

# Lưu ý
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc để dùng lại.

# Liên quan
- [[gl/fs-b01]], [[gl/fs-b02]], [[gl/mgmt-reports]].`;

g['gl/deferred-revenues'] = `# Màn này dùng để làm gì
Theo dõi các khoản doanh thu nhận trước nhiều kỳ (cho thuê, dịch vụ trả trước, lãi nhận trước…) đang nằm ở TK 3387 và lịch phân bổ đều theo tháng. Hằng tháng, bước Phân bổ doanh thu chưa thực hiện ở Thực hiện cuối kỳ lập chứng từ Nợ 3387 / Có TK doanh thu theo từng khoản (kèm khách hàng, vụ việc của khoản).

# Trước khi bắt đầu
- Khoản tiền nhận trước đã hạch toán Có 3387 (phiếu thu, hoá đơn…): [[cash/receipts]], [[gl/journal-vouchers]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm khoản
1. Cách nhanh: bấm Lấy từ chứng từ ghi Có 3387 — danh sách các chứng từ đã ghi sổ có ghi Có 3387 chưa lập khoản; bấm Lập khoản ở dòng cần lập. Mã, nội dung, khách hàng, số tiền, TK 3387, tháng bắt đầu tự điền theo chứng từ.
2. Hoặc bấm Mới và nhập tay.
3. Kiểm tra Số tiền, Tháng bắt đầu, Số tháng phân bổ, TK doanh thu (mặc định 5113); chân hộp hiện số phân bổ mỗi tháng.
4. Bấm Lưu.

# Các ô / cột chính
- Mã, Nội dung, Số tiền, Tháng bắt đầu, Số tháng phân bổ, TK doanh thu: bắt buộc.
- TK doanh thu chưa thực hiện: mặc định 3387, chọn được TK con. TK doanh thu: TK loại 5 hoặc 711.
- Đã phân bổ trước: khoản bắt đầu trước khi dùng phần mềm — số đã phân bổ ở sổ cũ, tính vào các tháng đầu của lịch.
- Đang theo dõi: bỏ chọn để ngừng phân bổ.
- Lưới: Đã phân bổ, Còn lại (3387), Phân bổ gần nhất, Trạng thái (Đang phân bổ / Đã phân bổ hết / Ngừng theo dõi). Khoản lập từ hợp đồng dịch vụ có cột Hợp đồng dịch vụ.
- Lịch phân bổ (dưới): Theo lịch, Luỹ kế theo lịch, Đã phân bổ trước khi dùng phần mềm, Đã phân bổ trên sổ, Chứng từ.

# Cách tính
- Luỹ kế đến tháng thứ k = Số tiền × k / Số tháng (làm tròn đồng); tháng cuối nhận phần còn lại.
- Số phân bổ tháng = luỹ kế theo lịch − số đã phân bổ (trước khi dùng phần mềm và trên sổ); tháng bị bỏ sót được bù vào tháng sau, không vượt phần còn lại.

# Phần mềm tự kiểm tra
- Số tiền lớn hơn 0, không số lẻ; Số tháng từ 1 đến 600; Đã phân bổ trước không âm, không lớn hơn Số tiền. Mã không trùng.
- TK phải là TK chi tiết đang dùng; khách hàng, vụ việc, chứng từ gốc thuộc đơn vị đang làm việc.
- Khoản đã phân bổ ở cuối kỳ: không đổi TK, tháng bắt đầu, số đã phân bổ trước (chỉ đổi số tiền, số tháng, nội dung); Số tiền không nhỏ hơn số đã phân bổ; không xoá được — huỷ các tháng đã phân bổ trước hoặc bỏ chọn Đang theo dõi.
- Khoản lập tự động theo hợp đồng dịch vụ chỉ sửa, xoá trên [[sales/service-contracts]].

# Liên quan
- [[gl/period-end]] (chạy phân bổ hằng tháng), [[gl/account-ledger]].`;

g['gl/expense-analysis'] = `# Màn này dùng để làm gì
Chi phí phân tích: cộng phát sinh Nợ, Có và chi phí thuần (Nợ − Có) của các tài khoản chi phí loại 6, 8 theo tiêu chí tự chọn: tài khoản cấp 1, tài khoản, khoản mục phí, mã thống kê, vụ việc, đối tượng, TK đối ứng, tháng, loại chứng từ. Chỉ lấy chứng từ đã ghi sổ, không gồm bút toán kết chuyển lãi lỗ cuối kỳ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay).
2. Cộng nhóm: mặc định Tài khoản; chọn Cấp 2 nếu cần (vd Khoản mục phí). Chọn (Không — liệt kê từng dòng) để xem từng dòng hạch toán.
3. Tuỳ chọn: Hiện dòng chi tiết (ngày ghi sổ, số chứng từ, TK, TK đối ứng, đối tượng, diễn giải), Sắp theo chỉ tiêu, Hiện N nhóm đầu, Dòng TỔNG CỘNG.
4. Lọc: Tài khoản (đầu số, vd 642), Đối tượng, Vụ việc.
5. So sánh (khi có cộng nhóm): Kỳ trước, Cùng kỳ năm trước hoặc Kỳ tự chọn, chọn Chỉ tiêu so sánh — thêm cột kỳ so sánh, chênh lệch và % tăng / giảm.
6. Bấm Xem.

# Các ô / cột chính
- Phát sinh Nợ, Phát sinh Có; Chi phí thuần (Nợ − Có).

# Thao tác
- Kiểm tra: liệt kê chứng từ chưa ghi sổ, giá xuất kho / tỷ giá ghi sổ cần tính lại, tháng chưa trích khấu hao TSCĐ hoặc chưa phân bổ công cụ dụng cụ (hay đã trích nhưng tài sản đổi sau đó), tháng chưa khoá sổ trong kỳ; có nút Xử lý mở màn tương ứng.
- Cột: ẩn, sắp xếp cột hiển thị (áp dụng cả khi xuất).
- Excel, PDF; CSV, Tệp xuất khi máy chủ bật xuất nền; Hẹn giờ gửi báo cáo qua email (Tệp xuất, Hẹn giờ gửi nằm trong nút ⋯).
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc kèm lựa chọn cột.

# Lưu ý
! Bút toán kết chuyển chi phí sản xuất 621 / 622 / 627 sang 154 nằm ở cột Phát sinh Có — xem Chi phí thuần hoặc Phát sinh Nợ tuỳ mục đích.
- Dòng không gắn khoản mục / mã thống kê / vụ việc gom vào nhóm (Không khoản mục), (Không mã thống kê), (Không vụ việc).
- Kết quả quá giới hạn dòng thì chỉ hiện phần đầu: thu hẹp điều kiện, bỏ dòng chi tiết, hoặc xuất Excel để máy chủ xuất đủ.

# Liên quan
- [[gl/expense-report]], [[gl/expense-items]], [[gl/budget-compare]], [[gl/summary-stat]].`;

g['gl/revenue-analysis'] = `# Màn này dùng để làm gì
Doanh thu phân tích theo sổ cái: doanh thu bán hàng (511), doanh thu tài chính (515), thu nhập khác (711) và giảm trừ doanh thu (521) theo tiêu chí tự chọn: tài khoản cấp 1, tài khoản, đối tượng, nhóm đối tượng, vụ việc, mã thống kê, TK đối ứng, tháng, loại chứng từ. Chỉ lấy chứng từ đã ghi sổ, không gồm bút toán kết chuyển cuối kỳ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay).
2. Cộng nhóm: mặc định Tài khoản; chọn Cấp 2 nếu cần (vd Đối tượng). Chọn (Không — liệt kê từng dòng) để xem từng dòng hạch toán.
3. Tuỳ chọn: Hiện dòng chi tiết (ngày ghi sổ, số chứng từ, TK, TK đối ứng, đối tượng, diễn giải), Sắp theo chỉ tiêu, Hiện N nhóm đầu, Dòng TỔNG CỘNG.
4. Lọc: Tài khoản (đầu số, vd 5113), Đối tượng, Vụ việc.
5. So sánh (khi có cộng nhóm): Kỳ trước, Cùng kỳ năm trước hoặc Kỳ tự chọn, chọn Chỉ tiêu so sánh — thêm cột kỳ so sánh, chênh lệch và % tăng / giảm.
6. Bấm Xem.

# Các ô / cột chính
- Doanh thu (Có − Nợ): của 511, 515, 711.
- Giảm trừ doanh thu (521): phát sinh Nợ − Có của 521.
- Doanh thu thuần = Doanh thu − Giảm trừ.

# Thao tác
- Kiểm tra: liệt kê chứng từ chưa ghi sổ, tỷ giá ghi sổ cần tính lại, tháng chưa khoá sổ trong kỳ đang xem; có nút Xử lý mở màn tương ứng.
- Cột: ẩn, sắp xếp cột hiển thị (áp dụng cả khi xuất).
- Excel, PDF; CSV, Tệp xuất khi máy chủ bật xuất nền; Hẹn giờ gửi báo cáo qua email (Tệp xuất, Hẹn giờ gửi nằm trong nút ⋯).
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc kèm lựa chọn cột.

# Lưu ý
- Doanh thu thuần ở đây gồm cả 515, 711 — khác chỉ tiêu Doanh thu thuần trên [[gl/fs-b02]] (chỉ 511 − 521). Cộng nhóm theo Tài khoản cấp 1 để tách 511, 515, 521, 711.
- Kết quả quá giới hạn dòng thì chỉ hiện phần đầu: thu hẹp điều kiện, bỏ dòng chi tiết, hoặc xuất Excel để máy chủ xuất đủ.

# Liên quan
- [[gl/segment-profit]], [[gl/pl-by-job]], [[gl/summary-stat]].`;

g['gl/fs-b01'] = `# Màn này dùng để làm gì
Lập Báo cáo tình hình tài chính (mẫu B01-DN) của đơn vị đang làm việc tại một ngày: tài sản, nợ phải trả, vốn chủ sở hữu, lấy theo số dư các tài khoản trên sổ cái đến hết ngày báo cáo. Cột so sánh là số đầu năm (số dư cuối ngày 31/12 năm trước; năm bắt đầu dùng phần mềm là số dư đầu kỳ). Báo cáo dùng để kiểm tra số liệu sau khi làm xong cuối kỳ và in nộp cùng bộ báo cáo tài chính.

# Trước khi bắt đầu
- Làm xong các bước ở [[gl/period-end]] (khấu hao, phân bổ, giá thành, tỷ giá, khấu trừ thuế, kết chuyển lãi lỗ) của các tháng trong kỳ.
- Tên đơn vị, giám đốc, kế toán trưởng in ở khối chữ ký lấy từ [[sys/companies]].
- Quyền: xem báo cáo.

# Các bước thực hiện
1. Chọn Đến ngày (ngày lập báo cáo; mở màn mặc định là ngày cuối tháng trước). Ô Từ ngày không ảnh hưởng tới B01; Kỳ nhanh… chọn nhanh tháng / quý / năm.
2. Bấm Xem. Dòng đầu báo cáo ghi "Tại ngày …" và mẫu B01-DN.
3. Xem ô kiểm tra cạnh tiêu đề: "Tổng tài sản = Tổng nguồn vốn" (xanh) hoặc "Lệch: tài sản … ≠ nguồn vốn …" (đỏ).
4. Đọc các dòng cảnh báo đỏ phía trên bảng (xem mục Phần mềm tự kiểm tra) và xử lý trước khi in.
5. Tích Hiện công thức để xem từng chỉ tiêu lấy từ tài khoản nào.
6. Bấm Excel hoặc In (PDF) để lấy bản theo bố cục mẫu (thụt lề chỉ tiêu, số âm trong ngoặc, khối chữ ký).

# Các ô / cột chính
- Mã số, Thuyết minh: mã chỉ tiêu và số mục thuyết minh tương ứng ở [[gl/fs-b09]].
- Số cuối kỳ / Số đầu năm: số âm in trong ngoặc, số 0 để trống.
- Vay và nợ thuê tài chính: dư Có TK 341 chia ngắn hạn [320] / dài hạn [338] theo lịch trả nợ của từng khế ước vay ở [[cash/loan-contracts]].
- Chi phí trả trước: dư Nợ TK 242 chia ngắn hạn [151] / dài hạn [261]. Dài hạn là phần còn phân bổ sau 12 tháng kể từ ngày báo cáo, theo lịch phân bổ của từng khoản ở [[assets/tools]] (tháng đã chạy lấy số thực tế, tháng chưa chạy lấy theo kế hoạch); khoản ghi giảm trong 12 tháng tới tính ngắn hạn.
- LNST chưa phân phối kỳ này [421b]: dư Có 4212 cộng cả lãi / lỗ còn nằm trên TK loại 5–9 chưa kết chuyển.

# Phần mềm tự kiểm tra
- "TK có số dư chưa đưa vào chỉ tiêu nào: …" — các TK này làm lệch tổng tài sản / nguồn vốn. Kiểm tra lại TK đó (thường là TK mới mở hoặc hạch toán nhầm) trên [[gl/trial-balance]].
- "TK 621/622/627 còn số dư …: chưa tính giá thành" — tính giá thành ở [[costing/run]].
- "TK … còn số dư: chưa kết chuyển lãi lỗ cuối kỳ" — chạy Kết chuyển lãi lỗ ở [[gl/period-end]]; số này đang được cộng tạm vào lợi nhuận chưa phân phối.
- Khế ước vay chưa có lịch trả nợ / ngày đáo hạn, hoặc dư nợ 341 không thuộc khế ước nào: dư nợ xếp vào vay ngắn hạn [320].
- "… dư Nợ TK 242 không thuộc chi phí trả trước nào đang theo dõi phân bổ" — số này xếp vào ngắn hạn [151]; khai khoản đó ở [[assets/tools]] để tách phần dài hạn.
- Đến ngày phải sau Từ ngày; khoảng tối đa 10 năm.

# Lưu ý
! Báo cáo đọc thẳng sổ cái: chứng từ nháp chưa được tính. Ghi sổ hết chứng từ trước khi lấy số ([[gl/post-batch]]).
! Mẫu chỉ tiêu cần được kế toán trưởng rà soát công thức theo chế độ kế toán đang áp dụng (ghi chú cuối báo cáo nêu TT99/2025).
- Không thấy nút Excel / In (PDF): báo cáo đã được đặt chỉ xem cho vai trò của bạn.
- Lưu điều kiện hay dùng bằng nút Mẫu (biểu tượng dấu trang) cuối thanh công cụ.

# Liên quan
- Cùng bộ: [[gl/fs-b02]], [[gl/fs-b03]], [[gl/fs-b03i]], [[gl/fs-b09]].
- Nhiều đơn vị: [[gl/fs-combined]]. Khoá sổ sau khi chốt số: [[gl/periods]].`;

g['gl/fs-b02'] = `# Màn này dùng để làm gì
Lập Báo cáo kết quả hoạt động kinh doanh (mẫu B02-DN) cho một khoảng thời gian: doanh thu, giảm trừ, giá vốn, chi phí, lợi nhuận trước và sau thuế TNDN. Số liệu là phát sinh trên các TK doanh thu, chi phí (511, 521, 632, 515, 635, 641, 642, 711, 811, 821…) trong kỳ, không tính bút toán kết chuyển lãi lỗ cuối kỳ. Cột so sánh là cùng kỳ năm trước.

# Trước khi bắt đầu
- Đã ghi sổ hết chứng từ trong kỳ; đã làm khấu hao, phân bổ, giá thành, giá xuất kho, trích lãi vay, đánh giá tỷ giá ở [[gl/period-end]] — các bước này làm đổi chi phí, giá vốn.
- Quyền: xem báo cáo.

# Các bước thực hiện
1. Chọn Từ ngày, Đến ngày (hoặc Kỳ nhanh…: tháng này, quý này, năm nay…).
2. Bấm Xem.
3. Tích Hiện công thức để xem chỉ tiêu lấy phát sinh TK nào.
4. Bấm Excel hoặc In (PDF) để lấy bản theo mẫu có khối chữ ký.

# Các ô / cột chính
- Kỳ này: phát sinh từ Từ ngày đến Đến ngày.
- Cùng kỳ năm trước: cùng khoảng ngày lùi một năm; kỳ đó trước ngày bắt đầu dùng phần mềm thì tiêu đề cột ghi rõ — số liệu có thể trống.
- Chỉ tiêu 01 doanh thu lấy phát sinh Có 511; 02 giảm trừ lấy phát sinh Nợ 521; 51 / 52 thuế TNDN hiện hành / hoãn lại lấy 8211 / 8212; 60 lợi nhuận sau thuế = [50] − [51] − [52].
- Số âm (lỗ) in trong ngoặc.

# Phần mềm tự kiểm tra
- Đến ngày phải sau Từ ngày; khoảng tối đa 10 năm.
- Bút toán kết chuyển (loại chứng từ KC) bị loại khỏi số liệu, nên xem được kết quả cả trước lẫn sau khi kết chuyển lãi lỗ — hai lần xem cho cùng số.

# Lưu ý
! Chứng từ nháp không lên báo cáo. Chi phí 621 / 622 / 627 chưa tính giá thành thì chưa vào giá vốn — tính ở [[costing/run]].
- Mẫu chỉ tiêu cần kế toán trưởng rà soát công thức theo chế độ kế toán đang áp dụng.
- Không thấy nút Excel / In (PDF): báo cáo đặt chỉ xem cho vai trò của bạn.

# Liên quan
- Cùng bộ: [[gl/fs-b01]], [[gl/fs-b03]], [[gl/fs-b03i]], [[gl/fs-b09]].
- Phân tích thêm: [[gl/ratios]], [[gl/pl-by-job]].`;

g['gl/fs-b03'] = `# Màn này dùng để làm gì
Lập Báo cáo lưu chuyển tiền tệ theo phương pháp trực tiếp (mẫu B03-DN): phân loại từng khoản thu, chi trên TK tiền 111, 112, 113 trong kỳ vào hoạt động kinh doanh, đầu tư, tài chính theo TK đối ứng. Cột so sánh là cùng kỳ năm trước.

# Trước khi bắt đầu
- Chứng từ thu, chi tiền đã ghi sổ đủ và hạch toán đúng TK đối ứng ([[cash/receipts]], [[cash/payments]], [[cash/bank-credit]], [[cash/bank-debit]]).
- Có ngoại tệ: đã đánh giá lại tỷ giá cuối kỳ ở [[gl/period-end]].
- Quyền: xem báo cáo.

# Các bước thực hiện
1. Chọn Từ ngày, Đến ngày rồi bấm Xem.
2. Xem ô kiểm tra cạnh tiêu đề: "Tiền cuối kỳ khớp số dư TK 111, 112, 113" hoặc "Tiền cuối kỳ chưa khớp sổ".
3. Tích Hiện công thức để xem mỗi chỉ tiêu lấy thu / chi với TK đối ứng nào.
4. Bấm Excel hoặc In (PDF).

# Các ô / cột chính
- Thu (Nợ TK tiền) ghi dương, chi (Có TK tiền) ghi âm, in trong ngoặc.
- Dòng 06 / 07 (thu khác, chi khác từ hoạt động kinh doanh) nhận phần thu, chi không thuộc chỉ tiêu nào khác — dòng này lớn bất thường thì xem lại TK đối ứng của chứng từ tiền.
- Dòng 36 (cổ tức, lợi nhuận đã trả cho chủ sở hữu): tiền chi đối ứng TK 421 và TK 332 "Phải trả cổ tức, lợi nhuận" (Thông tư 99/2025: chia Nợ 421 / Có 332, trả Nợ 332 / Có 111, 112). Thuế TNCN khấu trừ từ lợi nhuận được chia khi nộp vào ngân sách nằm ở dòng 07.
- Dòng 60: tiền đầu kỳ (số dư 111, 112, 113 cuối ngày trước Từ ngày); dòng 61: ảnh hưởng đánh giá lại tỷ giá; dòng 70 = [50] + [60] + [61].

# Phần mềm tự kiểm tra
- So dòng 70 với số dư thực tế TK 111, 112, 113 tại Đến ngày; lệch thì hiện cảnh báo "Tiền cuối kỳ theo báo cáo … khác số dư TK tiền …".
- Cổ tức, lợi nhuận phải trả còn ghi Có TK 3388 (cách ghi cũ) và trong kỳ có chi tiền đối ứng 3388: cảnh báo số đã trả qua 3388 đang ở dòng chi khác, chưa vào dòng 36 — từ nay ghi qua TK 332.
- Đến ngày phải sau Từ ngày; khoảng tối đa 10 năm.

# Lưu ý
! Báo cáo dựa vào TK đối ứng trên từng chứng từ tiền: chứng từ hạch toán đối ứng sai (vd thu tiền vay ghi Có 131) làm sai phân loại hoạt động.
- Mẫu chỉ tiêu cần kế toán trưởng rà soát công thức theo chế độ kế toán đang áp dụng.
- Không thấy nút Excel / In (PDF): báo cáo đặt chỉ xem cho vai trò của bạn.

# Liên quan
- Phương pháp gián tiếp: [[gl/fs-b03i]].
- Cùng bộ: [[gl/fs-b01]], [[gl/fs-b02]], [[gl/fs-b09]]. Sổ tiền: [[cash/cash-book]], [[cash/bank-book]].`;

g['gl/fs-b03i'] = `# Màn này dùng để làm gì
Lập Báo cáo lưu chuyển tiền tệ theo phương pháp gián tiếp (mẫu B03-DN): phần hoạt động kinh doanh đi từ lợi nhuận trước thuế, điều chỉnh các khoản không bằng tiền (khấu hao, lãi vay…) và biến động hàng tồn kho, phải thu, phải trả giữa đầu kỳ và cuối kỳ. Hoạt động đầu tư, tài chính, tiền lãi vay và thuế TNDN đã trả lấy theo phát sinh TK tiền như phương pháp trực tiếp.

# Trước khi bắt đầu
- Đã làm xong cuối kỳ ở [[gl/period-end]] (khấu hao, giá thành, tỷ giá, kết chuyển) để lợi nhuận và số dư đúng.
- Quyền: xem báo cáo.

# Các bước thực hiện
1. Chọn Từ ngày, Đến ngày rồi bấm Xem.
2. Xem ô kiểm tra: "Tiền cuối kỳ khớp số dư TK 111, 112, 113" hoặc "Tiền cuối kỳ chưa khớp sổ".
3. Xem cảnh báo về dòng 16 (nếu có).
4. Tích Hiện công thức để xem nguồn từng chỉ tiêu; bấm Excel hoặc In (PDF).

# Các ô / cột chính
- Dòng 01: lợi nhuận trước thuế tính từ phát sinh doanh thu, chi phí (không gồm bút toán kết chuyển).
- Dòng 02: khấu hao (phát sinh Có 214 đối ứng TK chi phí); dòng 06: chi phí lãi vay (Nợ 635 đối ứng 335, 341, TK tiền).
- Dòng 10: tăng, giảm hàng tồn kho — gồm cả chi phí sản xuất 621 / 622 / 623 / 627 chưa tính giá thành.
- Mua tài sản dài hạn chưa trả tiền (Nợ 211…241 / Có 331) không tính vào biến động phải trả.
- Dòng 16: tiền thu, chi khác từ hoạt động kinh doanh — nhận phần chưa giải thích được bằng các dòng trên để tiền cuối kỳ luôn khớp sổ.
- Dòng 36: cổ tức, lợi nhuận đã trả — như phương pháp trực tiếp (chi tiền đối ứng 421, 332); biến động TK 332 không tính vào biến động phải trả (dòng 11).

# Phần mềm tự kiểm tra
- Dòng 16 khác 0: cảnh báo "phần dòng tiền kinh doanh chưa giải thích được bằng biến động số dư (mua TSCĐ / vay chưa qua tiền, thu chi TK chưa phân loại…)" — kế toán rà soát và điều chỉnh khi lập báo cáo chính thức.
- Dòng 70 khác số dư TK tiền thực tế: cảnh báo đỏ.
- Cổ tức, lợi nhuận phải trả còn ghi Có TK 3388 và trong kỳ có chi tiền đối ứng 3388: cảnh báo như [[gl/fs-b03]] — dùng TK 332.
- Đến ngày phải sau Từ ngày; khoảng tối đa 10 năm.

# Lưu ý
! Dòng 16 lớn là dấu hiệu có nghiệp vụ phi tiền tệ hoặc TK chưa được phân loại — đối chiếu với [[gl/fs-b03]] (trực tiếp) trước khi nộp.
- Mẫu chỉ tiêu cần kế toán trưởng rà soát công thức theo chế độ kế toán đang áp dụng.

# Liên quan
- Cùng bộ: [[gl/fs-b01]], [[gl/fs-b02]], [[gl/fs-b03]], [[gl/fs-b09]].`;

g['gl/fs-b09'] = `# Màn này dùng để làm gì
Lập Thuyết minh báo cáo tài chính (mẫu B09-DN) cho một kỳ: phần bảng số liệu chi tiết phần mềm tự lập từ sổ sách, và phần thuyết minh bằng lời (đặc điểm hoạt động, kỳ kế toán, chế độ kế toán, chính sách kế toán, thông tin khác) kế toán tự soạn — phần soạn được lưu theo năm của Đến ngày.

# Trước khi bắt đầu
- Đã làm xong cuối kỳ và đã xem [[gl/fs-b01]], [[gl/fs-b02]] cho cùng kỳ.
- Quyền: xem báo cáo để xem; ghi sổ chứng từ để bấm Soạn thuyết minh.

# Các bước thực hiện
1. Chọn Từ ngày, Đến ngày (thường cả năm) rồi bấm Xem.
2. Xem các phần I–IV (bằng lời), phần V (bảng số liệu) và phần VI (thông tin khác). Phần chưa soạn gắn nhãn "gợi ý — chưa soạn".
3. Bấm Soạn thuyết minh: mỗi phần một ô, mỗi dòng là một đoạn; thay các chỗ [...] bằng thông tin của doanh nghiệp rồi bấm Lưu.
4. Bấm Excel hoặc PDF để lấy bản in.

# Các bảng số liệu (phần V)
- 1. Tiền: số dư 111, 112, 113 cuối kỳ / đầu kỳ theo TK chi tiết.
- 2. Phải thu của khách hàng (dư Nợ 131) và 5. Phải trả người bán (dư Có 331): theo từng đối tượng, 10 đối tượng lớn nhất, còn lại gộp một dòng.
- 3. Hàng tồn kho (151–157): giá gốc, chưa trừ dự phòng.
- 4. Tăng, giảm TSCĐ hữu hình / thuê tài chính / vô hình: nguyên giá, hao mòn, giá trị còn lại.
- 6. Thuế và các khoản phải nộp (333); 7. Vay và nợ thuê tài chính (341), chia ngắn hạn / dài hạn và chi tiết khế ước.
- 8. Vốn chủ sở hữu — bảng đối chiếu biến động; 9. Doanh thu; 10. Giá vốn và chi phí; 11. Chi phí sản xuất, kinh doanh theo yếu tố.

# Phần mềm tự kiểm tra
- Mỗi phần thuyết minh tối đa 20.000 ký tự.
- Xoá trắng một phần rồi Lưu thì phần đó trở về nội dung gợi ý.
- Số liệu doanh thu, chi phí bỏ bút toán kết chuyển cuối kỳ.
- Phần năm trước của bảng vốn chủ sở hữu chỉ lập khi kỳ so sánh nằm sau ngày bắt đầu dùng phần mềm.

# Lưu ý
! Nội dung gợi ý chỉ là khung — phải soạn lại theo thực tế (hình thức sở hữu, ngành nghề, chính sách kế toán, văn bản chế độ kế toán áp dụng) trước khi nộp.
- Phần soạn gắn với năm: báo cáo năm sau phải soạn lại (hoặc chép từ bản năm trước).

# Liên quan
- [[gl/fs-b01]], [[gl/fs-b02]], [[gl/fs-b03]]. Chi tiết khế ước vay: [[cash/loan-contracts]].`;

g['gl/consolidation-links'] = `# Màn này dùng để làm gì
Khai báo quan hệ công ty mẹ – công ty con (hoặc công ty liên kết, liên doanh) giữa các đơn vị trong phần mềm, để [[gl/fs-combined]] lập cột hợp nhất: loại trừ khoản đầu tư – vốn chủ sở hữu công ty con, tính lợi thế thương mại, lợi ích cổ đông không kiểm soát, phần lãi / lỗ công ty liên kết. Đây là dữ liệu chung của nhóm, không thuộc riêng một đơn vị.

# Trước khi bắt đầu
- Các đơn vị đã có ở [[sys/companies]].
- Quyền: xem báo cáo và được phân vào cả công ty mẹ lẫn công ty con thì mới thấy quan hệ của hai đơn vị đó; quản trị hệ thống thấy mọi quan hệ và là người thêm, sửa, xoá, ghi thay đổi tỷ lệ sở hữu.

# Thêm quan hệ
1. Bấm Thêm. Chọn Công ty mẹ và Công ty con / công ty liên kết.
2. Chọn Cách hợp nhất: Hợp nhất toàn bộ — công ty con, hoặc Vốn chủ sở hữu — công ty liên kết, liên doanh.
3. Nhập Tỷ lệ sở hữu (%) của công ty mẹ — phần còn lại là cổ đông không kiểm soát.
4. Chọn Ngày mua (nắm quyền kiểm soát).
5. Giá phí khoản đầu tư: để trống thì lấy số dư TK 221 của công ty mẹ ghi theo đối tượng là công ty con.
6. Vốn chủ sở hữu công ty con tại ngày mua: theo giá trị hợp lý nếu có; để trống thì lấy theo sổ công ty con tại ngày mua.
7. Số năm phân bổ lợi thế thương mại (mặc định 10), rồi Lưu.

# Thay đổi tỷ lệ sở hữu
1. Chọn dòng công ty con (hợp nhất toàn bộ), bấm Thay đổi tỷ lệ sở hữu.
2. Nhập Ngày thay đổi, Tỷ lệ sở hữu sau thay đổi (%), Số tiền mua thêm / thu về; tích Mất quyền kiểm soát nếu là thoái vốn (ô tỷ lệ đổi thành Tỷ lệ còn giữ sau thoái vốn). Bấm Thêm.
3. Vẫn kiểm soát: chênh lệch so với phần tài sản thuần ghi vào LNST chưa phân phối. Mất quyền kiểm soát: từ ngày đó không cộng công ty con; phần còn giữ từ 20% là công ty liên kết, dưới 20% là đầu tư khác.

# Phần mềm tự kiểm tra
- Công ty mẹ và công ty con phải khác nhau; mỗi công ty con chỉ có một công ty mẹ; không khai ngược chiều (con là mẹ của mẹ).
- Tỷ lệ sở hữu trên 0 đến 100%; giá phí không âm; lợi thế thương mại phân bổ tối đa 10 năm, đều từ tháng sau tháng mua.
- Ngày thay đổi tỷ lệ phải sau ngày mua; mỗi ngày một lần thay đổi; lần mất quyền kiểm soát phải là lần cuối và tỷ lệ còn giữ thấp hơn tỷ lệ trước đó; đã mất quyền kiểm soát thì không ghi thay đổi sau ngày đó.
- Nút Thay đổi tỷ lệ sở hữu không dùng cho công ty liên kết.

# Lưu ý
! Công ty liên kết không cộng báo cáo, chỉ điều chỉnh khoản đầu tư (TK 222) theo phần lãi / lỗ — bỏ chọn đơn vị này ở [[gl/fs-combined]].
- Ghi nhầm lần thoái vốn: xoá dòng đó trong hộp Thay đổi tỷ lệ sở hữu rồi ghi lại.

# Liên quan
- Báo cáo tổng hợp / hợp nhất: [[gl/fs-combined]]. Giao dịch nội bộ: [[gl/intra]].`;

g['gl/fs-combined'] = `# Màn này dùng để làm gì
Lập báo cáo tài chính (B01, B02, B03 trực tiếp, B03 gián tiếp) cộng nhiều đơn vị: mỗi đơn vị một cột, cột Tổng cộng, và khi tích Loại trừ giao dịch nội bộ thì thêm cột Loại trừ và Hợp nhất. Màn liệt kê công nợ / mua bán giữa các đơn vị trong nhóm và các bút toán loại trừ đã áp.

# Trước khi bắt đầu
- Từng đơn vị đã làm xong cuối kỳ ([[gl/period-end]]) và xem được báo cáo riêng ([[gl/fs-b01]], [[gl/fs-b02]]).
- Để nhận ra giao dịch nội bộ: khai quan hệ ở [[gl/intra]] (thẻ Quan hệ, ánh xạ TK), hoặc khai mã số thuế cho đơn vị ở [[sys/companies]] và cho đối tượng tương ứng.
- Hợp nhất công ty mẹ – con: khai tỷ lệ sở hữu, ngày mua ở [[gl/consolidation-links]].
- Quyền: xem báo cáo, và được phân vào từng đơn vị muốn chọn.

# Các bước thực hiện
1. Chọn Mẫu (B01, B02, B03 trực tiếp / gián tiếp), Từ ngày, Đến ngày.
2. Bấm nút … đơn vị, tích các đơn vị cần cộng (Chọn tất cả nếu cần), bấm Xem. Lựa chọn được nhớ cho lần sau.
3. Tích Loại trừ giao dịch nội bộ để có cột Loại trừ và Hợp nhất.
4. Đọc cảnh báo (vàng: từ báo cáo từng đơn vị, có mã đơn vị đứng đầu; đỏ: ghi chú loại trừ).
5. Xem bảng giao dịch nội bộ (B01: công nợ giữa các đơn vị đến ngày báo cáo; B02: mua bán trong kỳ) và bảng Bút toán loại trừ.
6. Bấm Excel để tải.

# Các ô / cột chính
- Tổng cộng: cộng giản đơn các cột đơn vị.
- Loại trừ / Hợp nhất: công nợ đối ứng, doanh thu – chi phí mua bán nội bộ, lãi nội bộ chưa thực hiện trong hàng tồn kho / tài sản và khấu hao trên phần lãi đó, thuế TNDN hoãn lại, đầu tư – vốn góp, dòng tiền nội bộ, và theo [[gl/consolidation-links]]: lợi thế thương mại, lợi ích cổ đông không kiểm soát, phần lãi / lỗ công ty liên kết.
- Cột so sánh (số đầu năm / cùng kỳ năm trước) là cộng giản đơn.

# Phần mềm tự kiểm tra
- Chọn từ 1 đến 20 đơn vị; đơn vị phải đang dùng và bạn được phân quyền vào.
- Chưa nhận ra giao dịch nội bộ: cảnh báo khai quan hệ nội bộ hoặc mã số thuế.
- Chọn công ty liên kết (vốn chủ sở hữu): cảnh báo bỏ chọn đơn vị đó.
- Công ty con đã thoái vốn mất quyền kiểm soát trước kỳ: không cộng và có cảnh báo; thoái vốn trong kỳ: cộng kết quả đến ngày thoái vốn.
- Công ty mẹ chưa ghi đầu tư (TK 221 theo đối tượng công ty con) và quan hệ không ghi giá phí: cảnh báo, giá phí coi bằng 0.

# Lưu ý
! Cột Hợp nhất là số tham khảo — kế toán rà soát trước khi lập báo cáo hợp nhất chính thức. Không tích loại trừ thì số tổng hợp không thay báo cáo hợp nhất.
- Đơn vị trong nhóm nhận ra theo quan hệ nội bộ, không có thì theo mã số thuế trùng.

# Liên quan
- [[gl/consolidation-links]], [[gl/intra]], [[gl/fs-b01]].`;

g['gl/period-end'] = `# Màn này dùng để làm gì
Chạy các nghiệp vụ cuối tháng theo thứ tự: mỗi bước phần mềm tự tính và lập một chứng từ đã ghi sổ ngày cuối tháng (kết chuyển lợi nhuận năm trước ghi ngày 01/01), loại chứng từ ghi trong ngoặc cạnh tên bước. Chạy lại bao nhiêu lần cũng được: chứng từ cũ được thay bằng số liệu mới. Xong thì xem báo cáo và khoá sổ tháng.

# Trước khi bắt đầu
- Ghi sổ hết chứng từ trong tháng ([[gl/post-batch]]).
- Tài sản, CCDC ở [[assets/fixed]], [[assets/tools]]; doanh thu chưa thực hiện ở [[gl/deferred-revenues]]; khế ước vay / cho vay ở [[cash/loan-contracts]], [[cash/lending-contracts]]; tỷ giá cuối tháng ở [[cash/currencies]].
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để Thực hiện / Chạy lại / huỷ.

# Các bước thực hiện
1. Chọn Tháng, Năm (mặc định tháng trước).
2. Làm lần lượt từ trên xuống. Mỗi bước bấm Xem trước để xem bút toán (Diễn giải, TK Nợ, TK Có, Số tiền) và ghi chú, rồi bấm Thực hiện.
3. Bước Tính giá xuất kho (đứng trước Tính giá thành, để nguyên vật liệu xuất sản xuất có giá đúng) bấm Mở màn tính giá ([[inventory/recalc-cost]]); bước Tính giá thành sản phẩm bấm Tính giá thành ([[costing/run]]). Có sản xuất: tính giá thành xong thì chạy Tính giá xuất kho lần nữa để thành phẩm đã bán có giá vốn theo giá thành mới.
4. Bước đã làm hiện dấu tích, số chứng từ (bấm để mở), số tiền, người chạy. Dòng đỏ "Số liệu đã thay đổi sau lần chạy — cần chạy lại" thì bấm Chạy lại.
5. Muốn xoá kết quả: bấm nút thùng rác của bước, xác nhận Huỷ kết quả.
6. Cuối màn bấm Kết quả kinh doanh, Tình hình tài chính để kiểm tra, rồi khoá sổ.

# Bút toán từng bước
- Kết chuyển lợi nhuận năm trước (LN, chỉ hiện ở tháng 01): dư Có 4212 cuối năm trước (lãi) → Nợ 4212 / Có 4211; lỗ thì ngược lại.
- Khấu hao TSCĐ (KH): Nợ TK chi phí của tài sản / Có TK hao mòn 214x. Phân bổ CCDC (PB): Nợ TK chi phí / Có TK chi phí trả trước của CCDC (vd 242).
- Phân bổ doanh thu chưa thực hiện (DT): Nợ 3387 / Có TK doanh thu theo từng khoản.
- Trích lãi vay (LV): Nợ 635 / Có 335 (cho vay: Nợ 1388 / Có 515) — dư nợ gốc từng ngày × lãi suất năm / 365, trừ phần lãi đã ghi trong tháng; chỉ khế ước có tích trích lãi.
- Trích trước chiết khấu thương mại (CT): Nợ / Có hai TK chọn ở [[sys/settings]], theo thoả thuận ở [[sales/rebates]].
- Tính lại tỷ giá ghi sổ: chỉ hiện khi đơn vị dùng tỷ giá ghi sổ — bấm Tính lại… (như [[cash/fx-out-rate]]).
- Đánh giá chênh lệch tỷ giá (TG): số dư ngoại tệ TK 111, 112, 113, 128, 131, 136, 138, 141, 244, 331, 335, 336, 338, 341, 344 (trừ 1111, 1121, 1381, 3381) theo tỷ giá cuối tháng: lãi Nợ TK / Có 515, lỗ Nợ 635 / Có TK; vay ngoại tệ tính riêng từng khế ước.
- Khấu trừ thuế GTGT (KT): Nợ 33311 / Có 1331, rồi 1332, tối đa bằng thuế đầu ra.
- Kết chuyển lãi lỗ (KC): 521 → TK 511 có số dư lớn nhất; 511, 515, 711 → 911; 632, 635, 641, 642, 811, 821 → 911; 911 → 4212.

# Phần mềm tự kiểm tra
- Tháng đã khoá sổ: chỉ xem, không chạy / huỷ được — mở khoá ở [[gl/periods]].
- Khấu hao, phân bổ, doanh thu chưa thực hiện, trích trước chiết khấu: đã chạy tháng sau thì phải huỷ tháng sau trước.
- Thiếu tỷ giá cuối tháng của loại tiền nào thì loại đó bị bỏ qua và báo trong Xem trước.
- Kết chuyển lãi lỗ: TK 621 / 622 / 627 còn số dư thì báo chưa tính giá thành (không kết chuyển vào 911). Kết chuyển lợi nhuận năm trước: TK loại 5–9 còn số dư cuối năm thì báo phải kết chuyển tháng 12 trước.
- Năm bắt đầu dùng phần mềm sau 01/01: không kết chuyển 4212 → 4211 (lợi nhuận năm trước nhập ở số dư đầu kỳ).

# Lưu ý
! Sửa chứng từ sau khi đã chạy thì bước liên quan chuyển đỏ — chạy lại trước khi khoá sổ (màn khoá sổ coi đây là mục cần xử lý).
! Trích trước chiết khấu: chưa chọn TK ở Tuỳ chọn đơn vị thì không trích.
- Đánh giá tỷ giá giữa năm tuỳ chính sách đơn vị; tháng 12 nên làm.

# Liên quan
- [[gl/fs-b02]], [[gl/fs-b01]], [[gl/close-checklist]], [[gl/periods]], [[gl/flow]].`;

g['gl/intra'] = `# Màn này dùng để làm gì
Theo dõi giao dịch giữa các đơn vị cùng dùng phần mềm: khi một đơn vị ghi sổ chứng từ có đối tượng đại diện đơn vị kia trên TK nội bộ, phần mềm tự lập phiếu kế toán đối ứng (nháp) ở đơn vị kia. Màn còn lập biên bản đối chiếu hai bên xác nhận và phiếu bù trừ 136 / 336. Hai loại quan hệ: cấp trên – đơn vị trực thuộc hạch toán phụ thuộc (136 / 336) và công ty cùng tập đoàn (131 / 331, 1388 / 3388, 128 / 341).

# Trước khi bắt đầu
- Quản trị hệ thống khai quan hệ ở thẻ Quan hệ, ánh xạ TK; mỗi đơn vị có đối tượng đại diện đơn vị bên kia trong danh mục ([[ar/customers]], [[ap/suppliers]]).
- Quyền: sửa chứng từ để xử lý chứng từ nội bộ; ghi sổ chứng từ để lập, xác nhận biên bản và lập phiếu bù trừ.

# Chứng từ nội bộ
1. Lọc đơn vị nội bộ, Từ … đến …, trạng thái (mặc định Cần xử lý) rồi bấm Nạp. Đồng bộ ngay xử lý các chứng từ đang chờ.
2. Cột Trạng thái: Đã khớp, Chưa lập đối ứng, Chưa lập được, Chứng từ gốc đã đổi, Chứng từ gốc đã huỷ, Phiếu đối ứng đã bị xoá, Bỏ qua.
3. Đơn vị nhận mở phiếu đối ứng (nhấp đúp), kiểm tra TK rồi ghi sổ.
4. Chuột phải để: Lập lại phiếu đối ứng… (kỳ đã khoá thì nhập ngày trong kỳ còn mở), Ghép với chứng từ có sẵn…, Bỏ ghép tay, Bỏ qua (không lập đối ứng)…, Bỏ đánh dấu bỏ qua, Xác nhận đã xử lý….

# Đối chiếu, bù trừ
1. Chọn đơn vị nội bộ, Từ, Đối chiếu đến, bấm Nạp: hai bảng số dư TK nội bộ ở sổ hai bên, chênh lệch và chứng từ chưa đối ứng.
2. Bấm Lập biên bản. Mỗi bên chuột phải → Xác nhận số liệu của đơn vị (còn chênh lệch thì ghi ý kiến); tải biên bản Excel / PDF.
3. Quan hệ cấp trên – trực thuộc, hai bên đã xác nhận: chuột phải → Lập phiếu bù trừ 136 / 336 — phiếu kế toán đã ghi sổ ngày đối chiếu, Nợ 3368 / Có 1368 (tương tự 3362 / 1362, 3363 / 1363), mỗi đơn vị lập trong sổ của mình.

# Phần mềm tự kiểm tra
- Ghép tay, bỏ qua làm ở đơn vị nhận; lý do ít nhất 10 ký tự; phiếu đối ứng đã ghi sổ thì phải bỏ ghi sổ / xoá trước khi bỏ qua.
- Gốc sửa / huỷ khi phiếu đối ứng còn nháp thì phiếu tự cập nhật / xoá theo; đã ghi sổ thì báo Chứng từ gốc đã đổi.
- Số dư TK nội bộ đổi sau khi lập biên bản: phải lập lại biên bản rồi xác nhận. Biên bản đã có bên xác nhận thì không xoá, không lập lại được.
- Bù trừ cần cặp phải thu / phải trả cùng nội dung và mỗi bên chỉ một TK chi tiết có số dư; mỗi đơn vị lập một lần cho một biên bản.
- Quan hệ đã có chứng từ thì không đổi đối tượng đại diện, không xoá (chuyển ngừng dùng).

# Lưu ý
! Theo Thông tư 99/2025/TT-BTC (ghi trên màn): TK 136 / 336 chỉ dùng giữa cấp trên và đơn vị trực thuộc hạch toán phụ thuộc; công ty mẹ – con dùng 131 / 331, 1388 / 3388.
! Màn khoá sổ báo giao dịch nội bộ chưa khớp; khoá rồi không lập / sửa được phiếu đối ứng trong tháng.

# Liên quan
- [[gl/fs-combined]], [[gl/consolidation-links]], [[gl/periods]].`;

g['gl/close-checklist'] = `# Màn này dùng để làm gì
Quản lý danh sách việc phải làm trước khi khoá sổ mỗi kỳ: ai phụ trách, ai duyệt, hạn, thứ tự phụ thuộc, tệp đính kèm, nhật ký. Mỗi kỳ sinh danh mục từ các mẫu việc; việc gắn với nghiệp vụ cuối kỳ hoặc mục kiểm tra trước khoá sổ tự hoàn thành khi số liệu đạt. Việc bắt buộc chưa xong sẽ chặn khoá sổ ở [[gl/periods]].

# Trước khi bắt đầu
- Quyền: xem chứng từ để mở màn và làm việc được giao; quản lý danh mục khoá sổ để sinh danh mục, thêm / sửa / xoá việc, đánh dấu không áp dụng, khai mẫu và Tuỳ chọn.

# Mẫu việc (làm một lần)
1. Mở thẻ Mẫu việc. Bấm Nạp việc gợi ý (tiền, công nợ, kho, tài sản, giá thành, tỷ giá, thuế, kết chuyển…) hoặc Thêm mẫu việc.
2. Khai Nhóm, Việc, Người phụ trách, Người duyệt (khác người phụ trách), Tần suất (Hằng tháng / Cuối quý / Cuối năm), Cách tính hạn, Màn hình xử lý, Bắt buộc trước khi khoá sổ, mục gắn kèm, Làm sau các việc.
3. Bấm Tuỳ chọn để khai ngày làm việc trong tuần, số ngày báo trước, và Khoá sổ phải có danh mục của kỳ.

# Danh mục của kỳ
1. Thẻ Danh mục của kỳ, chọn Kỳ (mặc định tháng trước), bấm Sinh danh mục từ mẫu (đã có thì nút là Thêm việc mới của mẫu). Thêm việc chỉ cho kỳ này nếu cần.
2. Lọc Tất cả / Việc của tôi / Chưa xong / Quá hạn / Chờ tôi duyệt.
3. Chọn việc rồi bấm Bắt đầu, Hoàn thành (có người duyệt: Hoàn thành, gửi duyệt). Người duyệt bấm Duyệt hoặc Trả lại.
4. Bấm Cập nhật từ hệ thống để các việc gắn kèm tự hoàn thành / tự mở lại theo số liệu hiện tại.
5. Màn xử lý mở màn của việc; Tệp để đính kèm biên bản; Nhật ký xem lịch sử trạng thái.

# Các ô / cột chính
- Gắn kèm: nghiệp vụ cuối kỳ hoặc mục kiểm tra, kèm mức Đạt / Cần xem / Lưu ý / Chưa đạt.
- Dòng tổng: số việc xong, quá hạn, chờ duyệt, việc bắt buộc còn mở; "Sẵn sàng khoá sổ" khi không còn việc bắt buộc mở.

# Phần mềm tự kiểm tra
- Phải xong các việc phụ thuộc trước khi bắt đầu / hoàn thành; không cho phụ thuộc vòng.
- Mục gắn kèm Chưa đạt (mức cao) thì không hoàn thành tay được; mức thấp hơn phải ghi giải trình.
- Người hoàn thành không tự duyệt; Trả lại, Mở lại, Không áp dụng phải ghi lý do; mở lại thì các việc làm sau đã xong cũng mở lại.
- Tháng đã khoá sổ: danh mục chỉ xem.

# Lưu ý
! Còn việc bắt buộc chưa xong (hoặc đơn vị bắt buộc có danh mục mà chưa sinh) thì không khoá sổ được; chỉ quản trị hệ thống khoá vượt, phải ghi lý do và được ghi nhật ký.
- Sửa việc trong kỳ không đổi mẫu; xoá mẫu không xoá danh mục các kỳ đã sinh.

# Liên quan
- [[gl/period-end]], [[gl/periods]].`;

g['gl/periods'] = `# Màn này dùng để làm gì
Khoá sổ từng tháng sau khi đã chốt số liệu: tháng đã khoá thì không thêm, sửa, xoá, ghi sổ chứng từ và không chạy lại nghiệp vụ cuối kỳ được. Trước khi khoá, phần mềm chạy danh sách kiểm tra cuối kỳ để báo những gì còn thiếu.

# Trước khi bắt đầu
- Làm xong [[gl/period-end]] và các việc ở [[gl/close-checklist]].
- Quyền: xem chứng từ để xem; khoá sổ kỳ kế toán để khoá / mở khoá.

# Các bước thực hiện
1. Chọn Năm. Mỗi ô một tháng: Đang mở / Đã khoá, số chứng từ, người khoá và lúc khoá.
2. Bấm Kiểm tra (hoặc Khoá sổ) để mở hộp Kiểm tra trước khi khoá sổ.
3. Đọc dòng tổng (cần xử lý / cảnh báo / lưu ý / đạt). Bấm từng mục chưa đạt để mở màn xử lý; xử lý xong bấm Kiểm tra lại.
4. Bấm Khoá sổ. Còn mục cần xử lý mà vẫn muốn khoá: tích "Tôi đã xem các mục cần xử lý và vẫn khoá sổ" rồi bấm Vẫn khoá sổ.
5. Cần sửa số liệu tháng đã khoá: bấm Mở khoá và xác nhận.

# Các mục kiểm tra
- Chứng từ chưa ghi sổ trong tháng — xử lý ở [[gl/post-batch]].
- Giá xuất kho chưa tính lại sau khi nhập / xuất thay đổi — [[inventory/recalc-cost]].
- Hàng tồn âm cuối tháng; mặt hàng hết số lượng còn giá trị; giá trị tồn kho lệch sổ cái TK hàng tồn kho.
- Sổ chi tiết công nợ lệch sổ cái (số dư TK theo dõi đối tượng không gắn đối tượng) — [[gl/summary-partner]].
- Tỷ giá ghi sổ chưa tính lại (đơn vị dùng tỷ giá ghi sổ).
- Nghiệp vụ cuối kỳ chưa thực hiện, hoặc số liệu đã đổi sau lần thực hiện (mức cần xử lý); chưa tính giá thành khi có chi phí 621 / 622 / 627. Đánh giá tỷ giá chưa làm: tháng 12 là cảnh báo, tháng khác là lưu ý.
- Chứng từ bất thường ([[ai/anomalies]]), giao dịch nội bộ chưa có đối ứng khớp ([[gl/intra]]), hợp đồng xây dựng chưa ghi nhận doanh thu, chi phí ([[project/construction]]).
- Tháng trước chưa khoá sổ (lưu ý).

# Phần mềm tự kiểm tra
- Danh mục khoá sổ còn việc bắt buộc chưa xong: không khoá được; quản trị hệ thống bấm Khoá vượt danh mục và ghi lý do ít nhất 10 ký tự.
- Mục cần xử lý không chặn khoá, nhưng phải tích xác nhận; nhật ký ghi lại các mục chưa đạt lúc khoá.

# Lưu ý
! Khoá rồi thì chứng từ nháp trong tháng không ghi sổ được nữa — ghi sổ hoặc xoá trước khi khoá.
! Nên khoá theo thứ tự tháng: sửa tháng trước làm đổi tồn kho, giá xuất và số dư đầu tháng sau.
- Mở khoá không có kiểm tra; mọi lần khoá / mở khoá được ghi nhật ký.

# Liên quan
- [[gl/period-end]], [[gl/close-checklist]], [[gl/fs-b01]], [[gl/fs-b02]].`;

export default g;
