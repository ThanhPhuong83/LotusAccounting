/** Hướng dẫn chuẩn — phân hệ Phải thu (ar/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['ar/flow'] = `# Màn này dùng để làm gì
Sơ đồ quy trình của phân hệ Phải thu: hoá đơn bán ghi nhận công nợ → thu tiền, đối trừ theo hoá đơn → theo dõi hạn mức, tuổi nợ, nhắc nợ → cuối kỳ đối chiếu và trích lập dự phòng. Bấm vào một ô để mở màn tương ứng; ô mờ là màn bạn chưa được cấp quyền.

# Các bước thực hiện
1. Phát sinh công nợ: [[sales/invoices]] (Nợ 131 khi bán chịu), [[sales/returns]] (hàng bán trả lại làm giảm nợ).
2. Thu tiền, đối trừ: [[cash/receipt-from-invoices]] (thu tiền theo từng hoá đơn), [[ar/settlements]] (chỉ ra phiếu thu đã lập trả cho hoá đơn nào), [[ar/offset]] (bù trừ 131 với 331 của cùng một đối tượng).
3. Kiểm soát, nhắc nợ: [[ar/credit]] (hạn mức nợ, khách vượt mức), [[ar/aging]] (nợ trong hạn, quá hạn), [[ar/reminders]] (thư nhắc nợ đã gửi).
4. Cuối kỳ: [[ar/confirmations]] (in, gửi biên bản đối chiếu hàng loạt), [[ar/provision]] (trích lập, hoàn nhập dự phòng nợ phải thu khó đòi), [[ar/write-offs]] (xoá nợ không có khả năng thu hồi, thu hồi nợ đã xoá).

# Báo cáo, sổ sách
- [[ar/balances]], [[ar/ledger]], [[ar/fx-ledger]] (công nợ ngoại tệ), [[ar/invoice-payments]] (từng hoá đơn đã thu, còn nợ), [[ar/aging-other]] (phải thu khác, phải thu nội bộ).

# Danh mục, khai báo
- [[ar/customers]], [[ar/partner-groups]], [[ar/opening-invoices]] (hoá đơn còn nợ khi bắt đầu dùng phần mềm).

# Lưu ý
- Khai Hạn thanh toán (ngày) ở [[ar/customers]] và nhập hoá đơn đầu kỳ ở [[ar/opening-invoices]] trước khi dùng tuổi nợ, nhắc nợ: hai nơi này quyết định khoản nào bị coi là quá hạn.
- Quy trình bán hàng: [[sales/flow]]. Quy trình phải trả: [[ap/flow]]. Quy trình tiền: [[cash/flow]].`;

g['ar/customers'] = `# Màn này dùng để làm gì
Danh mục khách hàng dùng cho theo dõi công nợ phải thu: mã, tên, mã số thuế, liên hệ, nhóm, hạn thanh toán, hạn mức công nợ. Đây là cùng một danh mục với [[sales/customers]]; kế toán công nợ mở ở đây để khai các thông tin quyết định tuổi nợ, nhắc nợ và hạn mức. Danh mục đối tượng dùng chung: một đối tượng có thể vừa là khách hàng vừa là nhà cung cấp, nhân viên.

# Trước khi bắt đầu
- Nhóm khách hàng (nếu phân nhóm, đặt hạn mức theo nhóm): [[ar/partner-groups]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm khách hàng
1. Bấm Thêm.
2. Ghi Mã (bắt buộc, vd KH001) và Tên (bắt buộc).
3. Ghi Mã số thuế; khách là cá nhân thì ghi Số CCCD / CMND.
4. Chọn Nhóm; ghi Địa chỉ, Điện thoại, Email, Người liên hệ.
5. Ghi Số tài khoản ngân hàng, Tại ngân hàng.
6. Ghi Hạn thanh toán (ngày) và Hạn mức công nợ theo thoả thuận với khách.
7. Kiểm tra vai trò: Là khách hàng (tick sẵn), tick thêm Là nhà cung cấp / Là nhân viên nếu có; Đang sử dụng.
8. Đính kèm hợp đồng, giấy tờ ở khung tệp đính kèm. Bấm Lưu (Ctrl+Enter).

# Sửa, xoá
- Chọn dòng, bấm Sửa hoặc nhấp đúp; bấm Xoá để xoá; bấm Lịch sử để xem ai sửa gì, lúc nào.
- Chuột phải dòng: Sửa, Xoá, Tệp đính kèm…, Lịch sử thay đổi…. Cột Tệp cho biết số tệp; bấm để xem.

# Các ô ảnh hưởng công nợ
- Hạn thanh toán (ngày): chứng từ không ghi hạn riêng thì hạn = ngày chứng từ + số ngày này. Để trống thì đến hạn ngay trong ngày chứng từ. Dùng cho [[ar/aging]], nhắc nợ, dự phòng, kiểm nợ quá hạn.
- Hạn mức công nợ: dư nợ 131 tối đa. Để trống hoặc 0 thì lấy Hạn mức nợ mỗi khách của nhóm. Cảnh báo hay chặn tuỳ thiết lập ở [[ar/credit]].
- Email: địa chỉ nhận thư nhắc nợ và biên bản đối chiếu. Khách không có email thì bị bỏ qua khi gửi biên bản hàng loạt và không được nhắc tự động.
- Nhóm: lọc tổng hợp công nợ, tuổi nợ, đối chiếu theo nhóm; áp hạn mức của nhóm.
- Địa chỉ, Mã số thuế: in trên biên bản đối chiếu công nợ.

# Phần mềm tự kiểm tra
- Mã, Tên bắt buộc; Mã tối đa 30 ký tự, Tên tối đa 250; Mã số thuế, Số CCCD tối đa 20 ký tự.
- Mã không trùng mã đối tượng đã có (kể cả nhà cung cấp, nhân viên).
- Phải chọn ít nhất một vai trò: khách hàng, nhà cung cấp hoặc nhân viên. Nhóm phải thuộc đơn vị đang làm việc.
- Khách đã dùng trên chứng từ, số dư… thì không xoá được.

# Lưu ý
! Sửa Hạn thanh toán (ngày) làm đổi ngay hạn của mọi chứng từ cũ không ghi hạn riêng — tuổi nợ, nợ quá hạn tính lại theo số ngày mới.
- Ngừng giao dịch thì bỏ tick Đang sử dụng (dòng hiện mờ) thay cho xoá.
- Nhập nhiều khách hàng: [[sys/import]], loại Khách hàng, nhà cung cấp, nhân viên. Lưới lọc, xuất Excel được.

# Liên quan
- [[ar/balances]], [[ar/ledger]], [[ar/aging]], [[ar/credit]], [[ar/confirmations]], [[ar/opening-invoices]].`;

g['ar/partner-groups'] = `# Màn này dùng để làm gì
Danh mục nhóm đối tượng, dùng chung cho khách hàng và nhà cung cấp. Ở phân hệ Phải thu, nhóm dùng để lọc báo cáo công nợ (đại lý, siêu thị, khách lẻ…) và đặt hạn mức nợ chung thay vì khai cho từng khách.

# Trước khi bắt đầu
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm nhóm
1. Bấm Thêm.
2. Ghi Mã nhóm và Tên nhóm (bắt buộc).
3. Ghi Hạn mức nợ mỗi khách, Hạn mức chung cả nhóm nếu kiểm soát nợ theo nhóm; không đặt thì để trống.
4. Bấm Lưu (Ctrl+Enter).
5. Gán khách vào nhóm: mở [[ar/customers]], sửa khách, chọn ô Nhóm. Mỗi đối tượng thuộc một nhóm.

# Sửa, xoá
- Chọn dòng, bấm Sửa hoặc nhấp đúp; bấm Xoá để xoá; bấm Lịch sử để xem thay đổi.

# Các ô / cột chính
- Hạn mức nợ mỗi khách: áp cho từng khách trong nhóm chưa đặt hạn mức riêng (Hạn mức công nợ ở danh mục khách hàng trống hoặc 0).
- Hạn mức chung cả nhóm: tổng nợ 131 của mọi khách trong nhóm, cộng phần đơn bán chưa lập hoá đơn (nếu [[ar/credit]] đang tính đơn bán), không vượt mức này. Khách đã có hạn mức riêng vẫn bị tính vào hạn mức chung.
- Số đối tượng: số khách hàng, nhà cung cấp đang thuộc nhóm.

# Phần mềm tự kiểm tra
- Mã nhóm, Tên nhóm bắt buộc; Mã nhóm tối đa 30 ký tự, Tên nhóm tối đa 200; mã không trùng.
- Hạn mức nợ, Hạn mức chung cả nhóm không được âm.
- Nhóm đang dùng ở chính sách khuyến mại hoặc quy tắc chăm sóc khách thì không xoá được.
- Xoá nhóm đang có khách: hộp xác nhận báo số đối tượng sẽ mất nhóm.

# Lưu ý
! Xoá nhóm đang có khách: khách không bị xoá nhưng ô Nhóm bị bỏ trống, đồng thời mất hạn mức lấy theo nhóm. Xem cột Số đối tượng trước khi xoá.
- Cảnh báo hay chặn khi vượt hạn mức: thiết lập ở [[ar/credit]].
- Hạn mức ở đây chỉ kiểm công nợ phải thu 131, không áp cho phải trả nhà cung cấp.
- Chưa khai nhóm nào thì ô lọc Mọi nhóm không hiện trên các báo cáo công nợ.

# Liên quan
- Lọc theo nhóm: [[ar/balances]], [[ar/aging]], [[ar/confirmations]].
- Cùng danh mục này mở ở phân hệ Phải trả: [[ap/partner-groups]]. Khuyến mại theo nhóm: [[sales/promotions]].`;

g['ar/balances'] = `# Màn này dùng để làm gì
Tổng hợp công nợ phải thu theo từng khách hàng trong kỳ: dư đầu kỳ, phát sinh Nợ (bán chịu), phát sinh Có (đã thu, trả lại, giảm trừ), dư cuối kỳ. Dùng để biết ai còn nợ bao nhiêu, ai đang trả trước và để đối chiếu với sổ cái TK 131. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Trước khi bắt đầu
- Nhập số dư đầu kỳ TK 131 theo từng khách: [[gl/opening]].
- Quyền xem báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay) — theo ngày hạch toán.
2. Tài khoản: mặc định 131, gồm cả tài khoản con. Gõ được tài khoản khác, vd 1388, 136, 141.
3. Chọn nhóm nếu chỉ xem một nhóm khách (ô Mọi nhóm, chỉ hiện khi đã khai nhóm).
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Dư Nợ đầu kỳ / Dư Có đầu kỳ: số dư ban đầu cộng mọi phát sinh trước Từ ngày, tính ròng theo từng khách. Dư Nợ là khách còn nợ; Dư Có là khách trả trước hoặc trả thừa.
- Phát sinh Nợ, Phát sinh Có: tổng ghi Nợ, ghi Có của tài khoản trong kỳ, bằng tiền Việt.
- Dư Nợ cuối kỳ / Dư Có cuối kỳ = dư đầu kỳ + phát sinh Nợ − phát sinh Có. Mỗi khách chỉ hiện ở một bên.
- Dòng tổng ở đầu lưới cộng riêng bên Nợ và bên Có, không bù trừ khách này với khách khác.
- Dòng (không có đối tượng): bút toán vào tài khoản này thiếu đối tượng.

# Thao tác
- Nhấp đúp một khách (hoặc chuột phải, Xem sổ chi tiết công nợ) để mở [[ar/ledger]] đúng khách, tài khoản, kỳ đang xem.
- Chuột phải, In biên bản đối chiếu công nợ: tệp PDF của khách theo kỳ đang chọn.
- Lưới lọc, sắp xếp theo cột; Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Phải có tài khoản; Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.
- Khách không có số dư đầu kỳ ròng và không phát sinh trong kỳ thì không hiện.

# Lưu ý
! Chỉ gồm chứng từ đã ghi sổ; hoá đơn, phiếu thu nháp không lên báo cáo.
- Gộp nhiều tài khoản con (vd 131) thì số dư của khách là số ròng giữa các tài khoản con đó.
- Lọc theo nhóm thì dòng (không có đối tượng) và khách chưa phân nhóm không hiện, tổng không còn khớp sổ cái.
- Đối tượng không có vai trò khách hàng nhưng có số dư 131 vẫn hiện ở đây.

# Liên quan
- [[ar/ledger]], [[ar/aging]], [[ar/invoice-payments]], [[ar/confirmations]], [[ar/fx-ledger]].
- Đối chiếu sổ cái: [[gl/trial-balance]], [[gl/summary-partner]].`;

g['ar/ledger'] = `# Màn này dùng để làm gì
Sổ chi tiết công nợ phải thu: liệt kê từng hoá đơn, phiếu thu, hàng trả lại, bút toán của TK 131 theo thứ tự ngày ghi sổ, kèm tài khoản đối ứng và số dư luỹ kế sau mỗi dòng. Chọn một khách để có sổ chi tiết của riêng khách đó. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay) — theo ngày hạch toán.
2. Tài khoản: mặc định 131, chọn được 131, 136, 138 và tài khoản con. Chọn tài khoản tổng hợp thì gộp tài khoản con.
3. Đối tượng: chọn khách cần xem, hoặc để Tất cả. Đối tượng có vai trò khách hàng xếp trước, sau đó là các đối tượng khác.
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Đầu trang: Đầu kỳ, PS Nợ, PS Có, Cuối kỳ của cả kỳ (không chỉ trang đang xem). Cuối kỳ âm ghi kèm (dư Có): khách đang trả trước.
- Dòng đầu Số dư đầu kỳ: số dư ban đầu cộng phát sinh trước Từ ngày.
- Phát sinh Nợ: nợ tăng (hoá đơn bán…). Phát sinh Có: nợ giảm (thu tiền, trả lại, giảm giá, bù trừ…). Đều là tiền Việt.
- TK đối ứng: tài khoản bên kia của bút toán, vd 511, 33311, 1121.
- Dư Nợ, Dư Có: số dư luỹ kế sau dòng đó, hiện ở bên tương ứng.
- Mã đối tượng, Tên đối tượng, Vụ việc: theo dòng hạch toán.

# Thao tác
- Nhấp đúp một dòng (hoặc chuột phải, In chứng từ …): chứng từ mua bán thì mở màn chứng từ đó, chứng từ khác thì mở bản in.
- Mở từ [[ar/balances]] hoặc [[ar/confirmations]] bằng nhấp đúp thì khách, tài khoản, kỳ đã chọn sẵn.
- Lưới phân trang; Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Phải chọn tài khoản; Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
! Để Tất cả đối tượng thì số dư là số ròng của mọi khách: người nợ bị trừ bởi người trả trước. Muốn biết tổng phải thu và tổng nhận trước riêng, xem [[ar/balances]].
- Sổ này không cho biết hoá đơn nào đã thu hết: xem [[ar/invoice-payments]].
- Khách giao dịch ngoại tệ: cần cả số nguyên tệ thì xem [[ar/fx-ledger]].

# Liên quan
- [[ar/balances]], [[ar/aging]], [[ar/settlements]], [[gl/account-ledger]].`;

g['ar/fx-ledger'] = `# Màn này dùng để làm gì
Sổ chi tiết thanh toán với người mua bằng ngoại tệ (mẫu S32-DN): theo dõi TK 131 theo một loại ngoại tệ, cho biết mỗi khách còn nợ bao nhiêu nguyên tệ, quy ra tiền Việt bao nhiêu, từng phát sinh theo tỷ giá nào. Dùng cho khách xuất khẩu, khách thanh toán bằng ngoại tệ. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ bằng loại tiền đó.

# Trước khi bắt đầu
- Số dư đầu kỳ 131 ngoại tệ nhập đủ nguyên tệ và tiền Việt: [[gl/opening]].
- Loại tiền, tỷ giá: [[cash/currencies]]. Hoá đơn, phiếu thu phải lập đúng loại ngoại tệ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Tài khoản: mặc định 131, gồm tài khoản con.
3. Loại tiền: phần mềm tự chọn loại ngoại tệ đầu tiên có trên tài khoản; loại chưa có số liệu ghi kèm (chưa có phát sinh).
4. Bấm Xem sau khi đổi kỳ hoặc tài khoản. Sổ tự chạy lại khi đổi Loại tiền hoặc chọn khách.
5. Bấm một khách ở bảng trên để bảng dưới chỉ còn phát sinh của khách đó; bấm Tất cả đối tượng để bỏ lọc.

# Các ô / cột chính
- Bảng trên, mỗi khách một dòng: Đầu kỳ, PS Nợ, PS Có, Cuối kỳ — mỗi chỉ tiêu có cột nguyên tệ và cột VNĐ. Số dương là khách còn nợ, số âm là khách trả trước.
- Bảng dưới: từng phát sinh với Tỷ giá, Nợ / Có (nguyên tệ và VNĐ), Số dư (nguyên tệ và VNĐ) luỹ kế.
- Tỷ giá = số VNĐ chia số nguyên tệ của dòng, làm tròn 2 số lẻ.
- Dòng không có tỷ giá: chênh lệch tỷ giá khi thu tiền hoặc đánh giá lại cuối kỳ — chỉ đổi số VNĐ, không đổi nguyên tệ.

# Thao tác
- Nhấp đúp một dòng ở bảng dưới để mở chứng từ (chứng từ mua bán) hoặc bản in (chứng từ khác).
- Mỗi bảng xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Khoảng ngày tối đa 10 năm.
- Phải chọn tài khoản có trong hệ thống tài khoản và loại ngoại tệ (không phải VND) có trong danh mục; Từ ngày không sau Đến ngày.

# Lưu ý
! Khách đã trả hết nguyên tệ (Cuối kỳ nguyên tệ = 0) mà cột Cuối kỳ (VNĐ) vẫn còn số là chênh lệch tỷ giá chưa xử lý — kiểm tra lại phiếu thu và bước đánh giá tỷ giá ở [[gl/period-end]].
- Dải Tài khoản chưa có phát sinh ngoại tệ: 131 chưa có số liệu ngoại tệ nào — chọn loại tiền để xem.
- Sổ chỉ gồm một loại ngoại tệ, không gồm công nợ bằng VND: tổng VNĐ ở đây nhỏ hơn hoặc khác [[ar/balances]] là bình thường.

# Liên quan
- [[ap/fx-ledger]] (người bán), [[gl/fx-ledger]] (mẫu S33-DN), [[ar/ledger]], [[ar/balances]].`;

g['ar/aging'] = `# Màn này dùng để làm gì
Tuổi nợ phải thu tại một ngày: mỗi khách còn nợ bao nhiêu, phần nào trong hạn, phần nào quá hạn 1–30, 31–60, 61–90, 91–180, trên 180 ngày. Dùng để đôn đốc thu nợ, gửi thư nhắc nợ và làm căn cứ xét dự phòng. Tính từ số dư đầu kỳ và chứng từ đã ghi sổ của TK 131.

# Trước khi bắt đầu
- Khai Hạn thanh toán (ngày) cho khách ở [[ar/customers]]; hoá đơn có thoả thuận riêng thì ghi Hạn thanh toán ngay trên chứng từ.
- Nhập từng hoá đơn còn nợ đầu kỳ ở [[ar/opening-invoices]].
- Gửi thư: khách có email, đã bật gửi thư ở [[sys/mail]], có quyền ghi sổ chứng từ.

# Xem tuổi nợ
1. Chọn Đến ngày (mặc định hôm nay). Chỉ tính chứng từ có ngày hạch toán đến ngày này.
2. Tài khoản: mặc định 131, gồm tài khoản con.
3. Chọn nhóm khách nếu cần (chỉ hiện khi đã khai nhóm). Bấm Xem.
4. Nhấp đúp một khách để xem từng hoá đơn còn nợ; nhấp đúp hoá đơn để mở chứng từ.

# Gửi thư nhắc nợ
1. Chuột phải khách có nợ quá hạn, chọn Gửi thư nhắc nợ….
2. Kiểm tra Gửi tới, nội dung thư; tick Kèm biên bản đối chiếu (PDF) nếu cần. Bấm Sửa mẫu thư để đổi mẫu (quản trị).
3. Bấm Gửi thư. Thư tính nợ quá hạn theo đúng ngày đang chọn trên màn, như bản xem trước. Kết quả lưu ở [[ar/reminders]].

# Các ô / cột chính
- Hạn thanh toán: hạn ghi trên chứng từ; không ghi thì ngày chứng từ + Hạn thanh toán (ngày) của khách.
- Trả đích danh: tiền đã gắn với đúng hoá đơn ([[ar/settlements]], [[cash/receipt-from-invoices]]).
- Tự trừ theo hạn: tiền thu, hàng trả lại… chưa gắn hoá đơn nào, phần mềm trừ dần vào hoá đơn có hạn sớm nhất.
- Còn nợ (ở bảng tổng hợp) = tổng các cột tuổi nợ − Nhận trước; âm là khách đang trả trước.
- Nhận trước: tiền khách đã trả chưa trừ vào hoá đơn nào.
- Số dư đầu kỳ chưa chi tiết: phần số dư đầu kỳ lớn hơn tổng hoá đơn đầu kỳ đã nhập; hạn là ngày bắt đầu dùng phần mềm nên bị tính quá hạn ngay sau ngày đó.
- Quá hạn lâu nhất (ngày): của hoá đơn còn nợ lâu nhất. Dòng có nợ quá hạn được tô màu.

# Khách trả trước chưa giao hàng
- Trong hộp chi tiết, số nhận trước được gán cho lần thu tiền mới nhất trước. Hạn giao hàng / hoá đơn mặc định = ngày thu + số ngày ở [[sys/settings]].
- Bấm Đặt hạn để ghi hạn riêng cho phiếu thu (cần quyền sửa chứng từ); Về mặc định để bỏ. Không đổi bút toán. Quá hạn thì báo ở việc cần làm, không gửi thư cho khách.

# Phần mềm tự kiểm tra
- Thư nhắc: khách phải có khoản quá hạn và email hợp lệ; chưa bật gửi thư thì báo lỗi.
- Hạn giao hàng / xuất hoá đơn không được trước ngày trả tiền; chứng từ mua, bán, kho thì đổi hạn ở màn chứng từ đó.

# Lưu ý
! Thư nhắc tính nợ quá hạn đến Đến ngày của lần Xem đang hiện. Muốn nhắc theo số hôm nay thì để Đến ngày là hôm nay rồi bấm Xem.
- Chi tiết, in biên bản, thư nhắc theo tài khoản và Đến ngày của lần Xem đang hiện; sửa ô mà chưa bấm Xem thì chưa có tác dụng.
- Số liệu là tiền Việt. Bút toán 131 không có đối tượng không vào tuổi nợ.
- Chuột phải còn có In biên bản đối chiếu (từ đầu năm). Lưới lọc, xuất Excel được.

# Liên quan
- [[ar/invoice-payments]], [[ar/credit]], [[ar/provision]], [[ar/aging-other]], [[ar/confirmations]].`;

g['ar/aging-other'] = `# Màn này dùng để làm gì
Tuổi nợ của các khoản phải thu không phải khách mua hàng: phải thu khác (138) và phải thu nội bộ (136). Cho biết mỗi đối tượng còn phải thu bao nhiêu, trong hạn hay quá hạn bao nhiêu ngày, để đôn đốc và gửi thư nhắc. Tính từ số dư đầu kỳ và chứng từ đã ghi sổ có ghi đối tượng.

# Trước khi bắt đầu
- Bút toán ghi 138, 136 phải có đối tượng. Phiếu ghi Nợ 1388, 1368 có ô Hạn thanh toán: ghi hạn tại đó.
- Khoản còn phải thu từ đầu kỳ: nhập chi tiết ở [[ar/opening-invoices]].
- Gửi thư: đối tượng có email, đã bật gửi thư ở [[sys/mail]], có quyền ghi sổ chứng từ.

# Các bước thực hiện
1. Chọn Đến ngày (mặc định hôm nay).
2. Tài khoản: mặc định 138 (gồm 1381, 1388…). Gõ 1388 để chỉ xem phải thu khác, gõ 136 để xem phải thu nội bộ.
3. Chọn nhóm nếu cần (chỉ hiện khi đã khai nhóm). Bấm Xem.
4. Nhấp đúp một đối tượng để xem từng khoản còn phải thu; nhấp đúp khoản để mở chứng từ hoặc bản in.

# Gửi thư nhắc
1. Chuột phải đối tượng có khoản quá hạn, chọn Gửi thư nhắc nợ….
2. Kiểm tra Gửi tới, nội dung thư. Thư dùng mẫu riêng của phải thu khác / phải thu nội bộ.
3. Bấm Gửi thư. Xem lại thư đã gửi ở [[ar/reminders]], chọn tài khoản 136 hoặc 138.

# Các ô / cột chính
- Hạn thanh toán: hạn ghi trên chứng từ; không ghi thì ngày chứng từ + Hạn thanh toán (ngày) khai ở danh mục đối tượng.
- Trong hạn, Quá 1–30 ngày, 31–60, 61–90, 91–180, Trên 180 ngày: số còn phải thu theo số ngày quá hạn tính đến Đến ngày.
- Số đã thu chưa gắn khoản nào được tự trừ vào khoản có hạn sớm nhất trước.
- Nhận trước: phần đã thu vượt các khoản phải thu. Còn nợ đã trừ phần này.
- Số dư đầu kỳ chưa chi tiết: hạn tính là ngày bắt đầu dùng phần mềm.

# Phần mềm tự kiểm tra
- Phải nhập tài khoản. Thư nhắc chỉ gửi được cho khoản đã quá hạn và đối tượng có email hợp lệ.
- Thư nhắc ở màn này dùng cho tài khoản 136, 138 (và 131); tài khoản khác báo lỗi.

# Lưu ý
! Thư nhắc tính khoản quá hạn đến Đến ngày của lần Xem đang hiện.
- Chi tiết, in biên bản, thư nhắc theo tài khoản và Đến ngày của lần Xem đang hiện.
- Nhắc tự động các khoản 136, 138 quá hạn: bật ở [[sys/mail]].
- Bút toán không có đối tượng không vào tuổi nợ. Số liệu là tiền Việt.
- Tạm ứng nhân viên (141) theo dõi, nhắc hoàn ứng ở [[cash/advances]].
- Số đối tượng đã trả trước chưa trừ vào khoản phải thu 136, 138 có hạn mặc định = ngày thu + số ngày khách trả trước ở [[sys/settings]]; không có nút Đặt hạn riêng (chỉ có ở 131, 331).

# Liên quan
- [[ar/aging]] (khách hàng 131), [[ar/balances]], [[ar/ledger]] (chọn tài khoản 1388, 136), [[gl/intra]].`;

g['ar/confirmations'] = `# Màn này dùng để làm gì
Lập biên bản đối chiếu công nợ phải thu hàng loạt: chọn nhiều khách rồi in gộp một tệp PDF hoặc gửi email, mỗi khách nhận biên bản của riêng mình. Biên bản liệt kê số dư đầu kỳ, từng chứng từ phát sinh tăng / giảm, số dư cuối kỳ bằng số và bằng chữ, chỗ ký của hai bên. Thường làm cuối quý, cuối năm.

# Trước khi bắt đầu
- Ghi sổ hết hoá đơn, phiếu thu của kỳ; chứng từ nháp không lên biên bản.
- Khai Địa chỉ, Mã số thuế, Email của khách: [[ar/customers]]. Bên A lấy tên, địa chỉ, mã số thuế, điện thoại, giám đốc ở [[sys/companies]].
- Gửi email: đã bật gửi thư ở [[sys/mail]], có quyền ghi sổ chứng từ. Xem, in chỉ cần quyền xem báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay) — theo ngày hạch toán.
2. Tài khoản mặc định 131, gồm tài khoản con. Chọn nhóm khách nếu cần. Bấm Xem.
3. Tick ô đầu dòng các khách cần đối chiếu, hoặc bấm Chọn tất cả; bấm Bỏ chọn để làm lại.
4. Bấm In để tải một tệp PDF gồm biên bản của các khách đã chọn (số trên nút là số khách đang chọn).
5. Hoặc bấm Gửi email, xác nhận. Hộp Kết quả gửi biên bản đối chiếu báo từng khách: Đã gửi, Bỏ qua (chưa có email), Lỗi kèm lý do.

# Các ô / cột chính
- Phát sinh Nợ: nợ tăng trong kỳ. Phát sinh Có: đã thu, giảm nợ.
- Dư Nợ cuối kỳ: khách còn nợ đơn vị — biên bản ghi Bên B còn nợ Bên A. Dư Có cuối kỳ: khách trả trước — biên bản ghi Bên A còn nợ Bên B. Bằng 0 thì ghi hai bên không còn công nợ.
- Trên biên bản, mỗi chứng từ một dòng kèm số hoá đơn. Bên A là đơn vị mình, Bên B là khách.

# Phần mềm tự kiểm tra
- Phải chọn ít nhất một khách. Mỗi tệp in tối đa 300 khách: chọn nhiều hơn thì hiện hộp In theo từng phần, bấm in lần lượt. Gửi email tự chia lô 200 khách, kết quả gộp một bảng.
- Chưa nhập tài khoản, hoặc Từ ngày sau Đến ngày thì không lập được biên bản.
- Chưa bật gửi thư hoặc thiếu máy chủ thư thì không gửi được khách nào.

# Lưu ý
! Email gửi thẳng cho khách, không thu hồi được. In thử vài khách, kiểm tra số liệu trước khi bấm Gửi email.
- Chọn tất cả lấy mọi khách đang hiện trên lưới (theo ô lọc của cột). Bấm Xem lại thì đối tượng không còn trong kết quả tự bỏ chọn.
- Biên bản in, gửi theo điều kiện của lần Xem đang hiện (ghi ở dòng dưới tiêu đề và trong hộp xác nhận gửi). Sửa tài khoản, kỳ mà chưa bấm Xem thì chưa có tác dụng.
- Số liệu là tiền Việt. Khách ngoại tệ cần đối chiếu nguyên tệ thì kèm thêm [[ar/fx-ledger]].
- Nhấp đúp một khách để mở [[ar/ledger]]. In lẻ một khách: chuột phải ở [[ar/balances]].

# Liên quan
- [[ar/balances]], [[ar/ledger]], [[ar/aging]], [[ar/provision]], [[ap/confirmations]].`;

g['ar/credit'] = `# Màn này dùng để làm gì
Theo dõi hạn mức nợ từng khách hàng và từng nhóm khách: dư nợ TK 131, đơn bán chưa lập hoá đơn, số còn được nợ, nợ quá hạn. Màn cũng là nơi quản trị chọn cách phần mềm kiểm khi bán hàng: không kiểm, chỉ cảnh báo, hoặc chặn. Màn không ghi sổ.

# Trước khi bắt đầu
- Hạn mức riêng: ô Hạn mức công nợ ở [[ar/customers]]. Khách chưa đặt (trống hoặc 0) dùng Hạn mức nợ mỗi khách của nhóm ở [[ar/partner-groups]].
- Hạn mức chung cả nhóm (tổng nợ mọi thành viên): cũng đặt ở [[ar/partner-groups]].
- Số ngày được nợ: ô Hạn thanh toán (ngày) của khách — dùng để tính quá hạn khi chứng từ không ghi hạn.
- Quyền: xem sổ sách, báo cáo để mở màn; quản trị hệ thống để đổi cách kiểm; quyền duyệt bán vượt hạn mức nợ để duyệt vượt ([[sys/roles]]).

# Xem hạn mức
1. Mở màn — số liệu tính đến hôm nay. Bấm Tải lại khi vừa ghi thêm chứng từ.
2. Xem bảng Nhóm có hạn mức chung (nếu có nhóm đặt hạn mức), rồi bảng từng khách. Khách vượt hạn mức xếp đầu, tiếp đến nợ quá hạn, gần hết hạn mức.
3. Nhấp đúp để mở [[ar/aging]]. Chuột phải một khách: Sổ chi tiết công nợ, hoặc In biên bản đối chiếu (từ đầu năm).

# Đặt cách kiểm khi bán hàng
1. Bấm Cách kiểm khi bán hàng.
2. Chọn chế độ: Không kiểm; Chỉ cảnh báo (mặc định khi chưa thiết lập); Chặn (người có quyền duyệt vượt).
3. Ở chế độ chặn: tích Chặn cả khi khách còn nợ quá hạn và ghi Cho phép quá hạn (ngày) nếu cần.
4. Tích Cộng phần chưa lập hoá đơn của các đơn bán đang mở… nếu muốn tính cả đơn bán vào nợ. Bấm Lưu.

# Các ô / cột chính
- Dư nợ: số dư TK 131 của khách theo chứng từ đã ghi sổ; khách trả trước nhiều hơn nợ thì số âm.
- Đơn bán chưa lập HĐ: giá trị gồm thuế của phần số lượng chưa lập hoá đơn đã ghi sổ trên các đơn bán Đang thực hiện, quy VND. Hoá đơn nháp lập theo đơn chưa vào 131 nên phần đó vẫn nằm ở cột này; khi kiểm chính hoá đơn đó thì không cộng hai lần.
- Tổng nợ tính hạn mức = Dư nợ + Đơn bán chưa lập HĐ (nếu có tích tính đơn bán).
- Còn được nợ = Hạn mức nợ − Tổng nợ tính hạn mức. % đã dùng = Tổng nợ / Hạn mức.
- Theo nhóm: tên nhóm khi hạn mức lấy từ nhóm.
- Tình trạng: Vượt hạn mức; Nợ quá hạn (quá số ngày cho phép); Gần hết hạn mức (từ 90%); Bình thường.

# Phần mềm tự kiểm tra
- Kiểm khi lưu đơn bán Đang thực hiện làm tăng giá trị đơn, và khi ghi sổ hoá đơn bán có ghi Nợ 131. Bản nháp không kiểm.
- So sánh cả hạn mức của khách và hạn mức chung nhóm với tổng nợ sau chứng từ. Ở chế độ chặn, vượt một trong hai là không lưu được.
- Người có quyền duyệt vượt, khi lưu trên đơn hoặc hoá đơn, được hỏi Duyệt vượt; mỗi lần duyệt ghi nhật ký.
- Bấm Ghi sổ trên danh sách [[sales/invoices]] cũng kiểm hạn mức nhưng không có lựa chọn duyệt vượt: mở hoá đơn, lưu có ghi sổ và chọn Duyệt vượt.
- Hoá đơn tự ghi sổ sau khi duyệt xong ([[sys/approval-rules]] có Tự ghi sổ) cũng kiểm hạn mức, không tự duyệt vượt: vượt ở chế độ chặn thì việc duyệt vẫn xong nhưng hoá đơn để nháp và phần mềm báo lý do — người có quyền mở hoá đơn, ghi sổ với Duyệt vượt.
- Đổi trạng thái đơn bán sang Đang thực hiện ngay trên danh sách [[sales/orders]] cũng kiểm, theo phần đơn chưa lập hoá đơn; người có quyền được hỏi Duyệt vượt.
- Nhập hoá đơn bán từ tệp có ghi sổ luôn cũng kiểm. Từ XML ([[sales/xml-import]]): hoá đơn vượt bị chặn, người có quyền được hỏi Duyệt vượt. Từ Excel ([[sales/excel-import]]): không có quyền duyệt vượt thì dòng báo lỗi; có quyền thì nhập được, dòng ghi "Duyệt vượt: …" ngay từ bước Kiểm tra. Nhập ở dạng nháp thì không kiểm.
- Số ngày cho phép quá hạn từ 0 đến 365.

# Lưu ý
! Chế độ Chỉ cảnh báo không ngăn bán vượt — dải hạn mức trên đơn, hoá đơn chỉ nhắc người lập.
- Chặn vì nợ quá hạn áp cho cả khách chưa đặt hạn mức; chỉ xét nợ đã có, không tính chính hoá đơn đang ghi sổ.
- Tiền đã thu nhưng phiếu còn nháp chưa làm giảm dư nợ.

# Liên quan
- [[sales/orders]], [[sales/invoices]], [[ar/aging]], [[ar/ledger]], [[ar/reminders]].`;

g['ar/offset'] = `# Màn này dùng để làm gì
Bù trừ công nợ với đối tượng vừa là khách hàng đang nợ mình (dư Nợ 131) vừa là nhà cung cấp mình đang nợ (dư Có 331). Phần mềm lập một phiếu kế toán đã ghi sổ Nợ 331 / Có 131, giảm nợ phải thu và nợ phải trả cùng một số, rồi đối trừ vào hoá đơn của hai bên.

# Trước khi bắt đầu
- Hai bên đã thống nhất số bù trừ; nên đối chiếu công nợ trước ở [[ar/confirmations]] và [[ap/confirmations]].
- Khách hàng và nhà cung cấp phải là cùng một đối tượng trong danh mục. Nếu đang khai hai mã thì không hiện ở đây.
- Hoá đơn bán, hoá đơn mua, phiếu thu, phiếu chi liên quan đã ghi sổ.
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để bù trừ.

# Các bước thực hiện
- Đơn vị chia 131 hoặc 331 thành tài khoản con: chọn TK phải thu, TK phải trả trên thanh công cụ trước (ô chỉ hiện khi có từ hai tài khoản con). Mỗi lần bù trừ một cặp tài khoản.
1. Xem danh sách đối tượng có dư cả hai bên; bấm Tải lại để lấy số mới.
2. Chọn đối tượng, bấm Bù trừ (hoặc nhấp đúp).
3. Kiểm tra Số bù trừ — mặc định bằng số bù trừ được tối đa; giảm xuống nếu chỉ bù trừ một phần.
4. Chọn Ngày (mặc định hôm nay), ghi Diễn giải (trống thì phần mềm ghi "Bù trừ công nợ" kèm mã, tên đối tượng).
5. Xem dòng số còn phải thu, phải trả sau bù trừ, rồi bấm Lập và ghi sổ. Thông báo cho biết số phiếu và tổng số đã đối trừ vào hoá đơn hai bên.

# Các ô / cột chính
- Phải thu (131): dư Nợ 131 của đối tượng, gồm số dư đầu kỳ và mọi chứng từ đã ghi sổ.
- Phải trả (331): dư Có 331 của cùng đối tượng.
- Bù trừ được tối đa: số nhỏ hơn giữa phải thu và phải trả sau khi trừ phần đang bị chặn.
- Phải trả đang bị chặn: phần còn nợ của hoá đơn mua bị chặn thanh toán vì lệch đơn mua — không bù trừ được cho tới khi gỡ chặn.

# Hạch toán phần mềm tự sinh
- Phiếu kế toán (VND): Nợ 331 / Có 131, cùng đối tượng, số tiền bằng Số bù trừ.
- Đối trừ đích danh: phiếu trừ vào hoá đơn bán và hoá đơn mua còn chưa đối trừ, hạn sớm nhất trước. Xem lại ở [[ar/settlements]] và [[ap/settlements]].

# Phần mềm tự kiểm tra
- Số bù trừ lớn hơn 0, không có số lẻ, không vượt số tối đa.
- Đối tượng phải còn dư cả hai bên tại lúc lập.
- TK 131 và 331 phải là tài khoản chi tiết, theo dõi theo đối tượng.
- Ngày thuộc tháng đã khoá sổ thì không lập được — [[gl/periods]].
- Hoá đơn mua đang bị chặn thanh toán vì lệch đơn mua không được bù trừ; muốn bù trừ cả phần đó thì gỡ chặn ở [[purchase/invoices]] trước.

# Lưu ý
! Số dư trên màn tính theo mọi chứng từ đã ghi sổ, không cắt theo Ngày bù trừ. Chọn ngày lùi về trước thì tự kiểm tra số dư tại ngày đó.
! Làm sai thì xoá phiếu bù trừ ở [[gl/journal-vouchers]]; các dòng đối trừ của phiếu mất theo.
- Phần số dư đầu kỳ chưa chi tiết theo hoá đơn vẫn bù trừ được, nhưng không có hoá đơn để đối trừ đích danh.

# Liên quan
- [[ar/ledger]], [[ap/ledger]], [[ar/balances]], [[ap/offset]], [[gl/journal-vouchers]].`;

g['ar/provision'] = `# Màn này dùng để làm gì
Tính dự phòng nợ phải thu khó đòi theo thời gian quá hạn của từng hoá đơn TK 131, so với số dự phòng đã có trên TK 2293, rồi lập một phiếu kế toán trích thêm hoặc hoàn nhập phần chênh lệch. Mức trích theo Thông tư 48/2019/TT-BTC.

# Trước khi bắt đầu
- Hoá đơn bán và phiếu thu đến ngày trích đã ghi sổ. Đối trừ tiền thu vào đúng hoá đơn ở [[ar/settlements]], vì số quá hạn tính theo từng hoá đơn.
- Hạn thanh toán đúng: hạn ghi trên chứng từ; trống thì lấy ngày chứng từ cộng số ngày được nợ ở [[ar/customers]].
- Nợ từ trước khi dùng phần mềm: nhập từng hoá đơn ở [[ar/opening-invoices]], nếu không tuổi nợ chỉ tính từ ngày bắt đầu sử dụng.
- Số dự phòng đã trích trước khi dùng phần mềm có trong số dư đầu kỳ TK 2293: [[gl/opening]].
- Quyền: xem sổ sách, báo cáo để xem; ghi sổ chứng từ để lập bút toán.

# Các bước thực hiện
1. Chọn Đến ngày (vd ngày cuối năm), bấm Tính.
2. Đọc dải tổng hợp: Dự phòng cần có, Số dư TK 2293, Cần trích thêm hoặc Cần hoàn nhập.
3. Kiểm tra từng hoá đơn trong bảng; xuất Excel để lưu hồ sơ trích lập.
4. Bấm Lập bút toán trích lập (hoặc Hoàn nhập dự phòng khi số dư lớn hơn số cần có), xác nhận.

# Các ô / cột chính
- Còn nợ: số còn lại của hoá đơn sau khi trừ tiền đã đối trừ đích danh và phần chưa đối trừ tự trừ theo hạn sớm nhất.
- Tỷ lệ %: quá hạn từ 6 tháng đến dưới 1 năm 30%; 1 đến dưới 2 năm 50%; 2 đến dưới 3 năm 70%; từ 3 năm 100%. Phần mềm quy ước 6 tháng là 180 ngày, 1 năm là 365 ngày, 2 năm là 730 ngày, 3 năm là 1.095 ngày.
- Dự phòng cần có = Còn nợ × Tỷ lệ, làm tròn đồng. Hoá đơn quá hạn dưới 180 ngày không hiện.
- Số dư TK 2293: số dư Có đến ngày tính, gồm số dư đầu kỳ.

# Hạch toán phần mềm tự sinh
- Cần trích thêm: Nợ 6426 / Có 2293.
- Cần hoàn nhập: Nợ 2293 / Có 6426.
- Một phiếu kế toán, một dòng tổng số chênh lệch, ngày bằng ngày tính, không gắn khách hàng. Ghi sổ ngay.

# Phần mềm tự kiểm tra
- Số cần có bằng số dư 2293 thì không lập bút toán.
- Tháng của ngày tính đã khoá sổ thì không lập được — [[gl/periods]].

# Lưu ý
! Đổi Đến ngày thì bấm Tính lại trước khi lập: bút toán ghi theo ngày của lần Tính đang hiện (ngày có ghi trong hộp xác nhận).
! Phần mềm chỉ xét thời gian quá hạn. Hồ sơ và các điều kiện trích lập khác do kế toán tự xem xét; cần ghi khác thì lập phiếu ở [[gl/journal-vouchers]].
! Số dư 2293 lấy cả tài khoản. Nếu 2293 có dự phòng cho khoản khác ngoài 131 thì chênh lệch tính ra không đúng cho riêng khách hàng.
- Chạy lại cùng ngày chỉ lập phần chênh lệch mới. Muốn làm lại từ đầu thì xoá phiếu đã lập ở [[gl/journal-vouchers]].

# Liên quan
- [[ar/aging]], [[ar/invoice-payments]], [[ar/write-offs]], [[gl/account-ledger]], [[gl/close-checklist]].`;

g['ar/write-offs'] = `# Màn này dùng để làm gì
Xoá các khoản nợ phải thu không có khả năng thu hồi theo quyết định xử lý của đơn vị (Thông tư 48/2019/TT-BTC): chọn hoá đơn còn nợ của một đối tượng, phần mềm lập phiếu kế toán dùng dự phòng đã trích để bù, phần thiếu ghi vào chi phí quản lý. Khoản đã xoá được ghi vào sổ theo dõi ngoài bảng; thu hồi được về sau thì lập phiếu thu / giấy báo có ghi thu nhập khác.

# Trước khi bắt đầu
- Có quyết định xử lý nợ, biên bản và hồ sơ chứng minh (doanh nghiệp phá sản, giải thể; cá nhân chết, mất tích…) — phần mềm không kiểm hồ sơ, chỉ ghi số, ngày quyết định và lý do.
- Tiền thu đã đối trừ đúng hoá đơn ở [[ar/settlements]]. Nợ từ trước khi dùng phần mềm phải nhập từng hoá đơn ở [[ar/opening-invoices]] mới chọn được.
- Dự phòng đã trích ở [[ar/provision]] (số dư TK 2293).
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để xoá nợ, thu hồi, huỷ.

# Lập xoá nợ
1. Chọn Ngày xoá nợ, Tài khoản (131 hoặc 1388), bấm Tính.
2. Chọn Đối tượng: danh sách các hoá đơn còn nợ của đối tượng hiện ra.
3. Tích các hoá đơn cần xoá. Số xoá mặc định bằng số còn nợ; Bù bằng dự phòng mặc định bằng dự phòng tính theo tuổi nợ của hoá đơn, không quá số dư dự phòng còn lại. Sửa hai số này nếu cần.
4. Nhập Số quyết định, Ngày quyết định, Lý do (bắt buộc), bấm Xoá nợ, xác nhận.

# Sổ theo dõi nợ đã xoá
- Liệt kê mọi khoản đã xoá: số đã xoá, phần bù bằng dự phòng, phần vào chi phí, đã thu hồi, còn theo dõi, Theo dõi đến (ngày xoá + 10 năm). Dòng đã thu hồi hết hoặc quá hạn theo dõi hiện mờ.
- Thu hồi nợ: chọn dòng, bấm Thu hồi nợ, nhập số thu, ngày thu, TK tiền (tài khoản ngân hàng nếu 112), bấm Lập và ghi sổ.
- Huỷ xoá nợ: chọn dòng, bấm Huỷ xoá nợ — xoá cả phiếu (mọi hoá đơn cùng phiếu), nợ trở lại hoá đơn. Chọn dòng có thu hồi để xem và huỷ từng lần thu hồi ở bảng bên dưới.
- Xuất Excel để lưu sổ theo dõi.

# Hạch toán phần mềm tự sinh
- Xoá nợ: Nợ 2293 (phần bù bằng dự phòng), Nợ 6426 (phần còn lại) / Có 131 (hoặc 1388), gắn đối tượng; một phiếu kế toán cho mỗi lần xoá, ghi sổ ngay. Phiếu được đối trừ đích danh vào từng hoá đơn đã chọn nên hoá đơn không còn trong tuổi nợ, nhắc nợ.
- Thu hồi: Nợ 111 / 112 / Có 711 — phiếu thu hoặc giấy báo có, ghi sổ ngay.

# Phần mềm tự kiểm tra
- Bắt buộc Lý do; Ngày quyết định không sau Ngày xoá nợ.
- Số xoá không quá số còn nợ của hoá đơn tại ngày xoá; số bù bằng dự phòng không quá số xoá; tổng bù không quá số dư TK 2293 tại ngày xoá. Không có số lẻ.
- Số thu hồi không quá số còn theo dõi; ngày thu không trước ngày xoá.
- Khoản đã có thu hồi thì không huỷ xoá nợ được — huỷ các lần thu hồi trước.
- Phiếu xoá nợ, phiếu thu hồi không sửa / xoá / bỏ ghi sổ ở màn chứng từ; huỷ ở màn này. Tháng đã khoá sổ thì không lập, không huỷ được ([[gl/periods]]).

# Lưu ý
! Thông tư 48/2019 yêu cầu tiếp tục theo dõi khoản nợ đã xoá tối thiểu 10 năm, tối đa 15 năm kể từ ngày xử lý và tiếp tục đòi nợ. Số tiền thu hồi sau khi trừ chi phí đòi nợ ghi thu nhập khác; chi phí đòi nợ lập chứng từ riêng.
! Sau khi xoá, chạy lại [[ar/provision]] cuối kỳ: số dư 2293 đã giảm theo phần bù bằng dự phòng.
- Khoản "Số dư đầu kỳ chưa chi tiết" không chọn được: nhập hoá đơn đầu kỳ trước.

# Liên quan
- [[ar/aging]], [[ar/provision]], [[ar/settlements]], [[gl/account-ledger]].`;

g['ar/reminders'] = `# Màn này dùng để làm gì
Xem nhật ký các thư điện tử nhắc công nợ đã gửi: gửi lúc nào, cho ai, số khoản và số tiền quá hạn, thành công hay lỗi. Từ đây soạn mẫu thư nhắc và (với quản trị) chạy ngay lượt nhắc tự động. Màn không ghi sổ.

# Trước khi bắt đầu
- Bật gửi thư và cấu hình máy chủ thư: [[sys/mail]]. Nhắc tự động cũng bật ở đó, riêng cho từng loại: khách hàng, phải thu nội bộ / khác, nhà cung cấp trả trước, tạm ứng.
- Email của khách hàng ở [[ar/customers]].
- Hạn thanh toán trên hoá đơn đúng, tiền thu đã ghi sổ và đối trừ ở [[ar/settlements]], để không nhắc nhầm.
- Quyền: xem sổ sách, báo cáo để xem; ghi sổ chứng từ để gửi thư; quản trị hệ thống để chạy nhắc tự động và sửa mẫu.

# Xem thư đã gửi
1. Chọn Tài khoản: 131 khách hàng, 136 phải thu nội bộ, 138 phải thu khác, 331 trả trước nhà cung cấp, 141 tạm ứng.
2. Xem cột Kết quả: Đã gửi, hoặc Lỗi kèm lý do. Dòng lỗi được tô màu.
3. Bấm Tải lại để cập nhật. Lưới hiện 300 thư gần nhất của tài khoản đang chọn.

# Lời hẹn trả nợ
1. Bấm Lời hẹn trả nợ để xem khách đã hẹn trả bao nhiêu, ngày nào. Lời hẹn ghi ở [[ai/agents]], agent Thu hồi công nợ.
2. Qua ngày hẹn, agent so với tiền đã thu từ ngày ghi lời hẹn: Đã trả đủ hoặc Không trả đủ.
3. Chuột phải một lời hẹn đang chờ, chọn Huỷ lời hẹn nếu ghi nhầm.

# Gửi thư cho một khách
1. Mở [[ar/aging]] (hoặc [[ar/aging-other]] cho 136, 138).
2. Chuột phải khách có nợ quá hạn, chọn Gửi thư nhắc nợ….
3. Xem trước nội dung, sửa ô Gửi tới, giữ hoặc bỏ tích Kèm biên bản đối chiếu (PDF), bấm Gửi thư.
- Trả trước nhà cung cấp gửi từ [[ap/aging]]; tạm ứng gửi từ [[cash/advances]].

# Nhắc tự động
- Phần mềm chạy định kỳ: gửi cho đối tượng có khoản quá hạn, có email hợp lệ và chưa được nhắc trong số ngày nhắc lại đặt ở [[sys/mail]]. Cột Người gửi ghi "Tự động".
- Bấm Chạy nhắc nợ tự động ngay để chạy một lượt, vẫn theo đúng cấu hình và số ngày nhắc lại.
- Cùng lượt này gửi cả tin nhắn nhắc nợ nếu đã bật ở [[sys/sms]]; tin nhắn không hiện trong lưới của màn này.

# Soạn mẫu thư nhắc
1. Bấm Mẫu thư nhắc, chọn Loại thư.
2. Bấm Thêm mức để có lời lẽ khác nhau theo số ngày quá hạn (tối đa 5 mức). Phần mềm chọn mức theo khoản quá hạn lâu nhất.
3. Sửa Tiêu đề, Nội dung; bấm tên trường để chèn số liệu (tên khách, tổng quá hạn, bảng hoá đơn…).
4. Chọn khách, bấm Xem thử, rồi Lưu mẫu. Dùng mẫu mặc định để bỏ các mẫu đã soạn.

# Phần mềm tự kiểm tra
- Đối tượng không có email hợp lệ, hoặc không có khoản nào quá hạn: không gửi.
- Chưa bật hoặc chưa cấu hình gửi thư: báo lỗi.

# Lưu ý
! Thư đã gửi không thu hồi được. Kiểm tra tuổi nợ trước khi bấm chạy tự động cho toàn đơn vị.
- Gửi tay không xét số ngày nhắc lại, nên có thể gửi trùng với thư vừa gửi tự động.

# Liên quan
- [[ar/aging]], [[ar/confirmations]], [[ar/credit]], [[sys/mail]].`;

g['ar/settlements'] = `# Màn này dùng để làm gì
Chỉ rõ tiền đã thu của khách (phiếu thu, giấy báo có) hoặc khoản ghi giảm khác (bù trừ, hàng bán trả lại…) trả cho hoá đơn bán nào. Dùng khi khách trả trước, hoặc phiếu thu lập tay chưa gắn hoá đơn. Đối trừ không ghi sổ, không đổi số dư 131; nó quyết định hoá đơn nào được coi là đã thu trong tuổi nợ, sổ theo dõi thanh toán, thư nhắc nợ và dự phòng.

# Trước khi bắt đầu
- Hoá đơn bán ([[sales/invoices]]) và chứng từ thu đã ghi sổ, cùng khách hàng, cùng TK 131.
- Hoá đơn trước khi dùng phần mềm: nhập ở [[ar/opening-invoices]].
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để đối trừ, bỏ đối trừ.

# Đối trừ một khách hàng
1. Chọn Khách hàng. Bên trái là Hoá đơn (ghi tăng công nợ), bên phải là Chứng từ thanh toán (ghi giảm), bên dưới là Đã đối trừ.
2. Tự chọn hoá đơn: chọn chứng từ thanh toán, bấm Phân bổ chứng từ đã chọn (hoặc nhấp đúp). Phần mềm gợi ý trả hoá đơn hạn sớm nhất; sửa cột Trừ lần này rồi bấm Lưu đối trừ.
3. Để phần mềm chọn: bấm Đối trừ tự động, xem bảng gợi ý, bấm Đối trừ.

# Đối trừ, bỏ đối trừ hàng loạt
- Đối trừ nhiều đối tượng: phần mềm liệt kê mọi khách còn cả tiền thu và hoá đơn chưa đối trừ; bỏ tích khách không muốn làm, bấm Đối trừ.
- Bỏ đối trừ một dòng: chuột phải dòng ở bảng Đã đối trừ, chọn Bỏ đối trừ.
- Bỏ đối trừ hàng loạt: chọn khoảng ngày của chứng từ thanh toán, bấm Xem, tích khách, bấm Bỏ đối trừ.

# Các ô / cột chính
- Số tiền: phần chứng từ ghi tăng hoặc giảm thuần trên tài khoản đã chọn.
- Chưa đối trừ: số tiền trừ phần đã đối trừ đích danh.
- Hạn: hạn trên chứng từ; trống thì ngày chứng từ cộng số ngày được nợ của khách.
- Tài khoản: mặc định 131; gõ tài khoản chi tiết khác có theo dõi đối tượng nếu cần.

# Phần mềm tự kiểm tra
- Tài khoản phải là tài khoản chi tiết theo dõi theo đối tượng.
- Số đối trừ lớn hơn 0, tối đa 2 số lẻ, không vượt phần còn lại của chứng từ thanh toán và của hoá đơn.
- Một lần lưu tối đa 500 dòng; đối trừ hàng loạt tối đa 2.000 đối tượng.
- Đối trừ tự động lấy chứng từ thu cũ trước, trả hoá đơn hạn sớm nhất; chứng từ gắn hợp đồng trả hoá đơn cùng hợp đồng trước.

# Lưu ý
! Không đối trừ thì báo cáo tuổi nợ vẫn tự trừ tiền thu vào hoá đơn hạn sớm nhất. Đối trừ đích danh khi khách chỉ định trả hoá đơn khác.
- Thu tiền theo hoá đơn ở [[sales/collect]] hoặc [[cash/receipt-from-invoices]] đã tự đối trừ, không cần làm lại ở đây.
- Xoá chứng từ thu hoặc hoá đơn thì các dòng đối trừ của nó mất theo.
- Phần số dư đầu kỳ chưa chi tiết theo hoá đơn không hiện ở bảng hoá đơn.

# Liên quan
- [[ar/invoice-payments]], [[ar/aging]], [[ar/ledger]], [[ar/offset]].`;

g['ar/invoice-payments'] = `# Màn này dùng để làm gì
Sổ theo dõi thanh toán từng hoá đơn bán: hoá đơn nào đã thu hết, thu một phần, chưa đến hạn hay quá hạn, thu bằng chứng từ nào. Số liệu lấy từ các khoản ghi tăng TK 131 đã ghi sổ và các dòng đối trừ. Màn chỉ xem, không ghi sổ.

# Trước khi bắt đầu
- Hoá đơn bán, phiếu thu, giấy báo có đã ghi sổ.
- Muốn biết chính xác tiền nào trả hoá đơn nào thì đối trừ trước ở [[ar/settlements]].
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay). Kỳ lọc theo ngày chứng từ của hoá đơn, không theo ngày thu tiền.
2. Tài khoản mặc định 131; gõ đầu số khác nếu cần, vd 1388.
3. Chọn Tình trạng: Tất cả, Còn nợ, Quá hạn, Trả một phần, Chưa đến hạn, Đã trả hết.
4. Bấm Xem. Nhấp đúp một dòng để mở hoá đơn.
5. Lọc, sắp xếp ngay trên lưới (vd theo tên khách); xuất Excel bằng nút trên lưới.

# Các ô / cột chính
- Hạn: hạn trên hoá đơn; trống thì ngày chứng từ cộng số ngày được nợ của khách ở [[ar/customers]].
- Số tiền: phần hoá đơn làm tăng nợ phải thu.
- Trả đích danh: số đã đối trừ đúng hoá đơn này.
- Tự trừ theo hạn: tiền thu, hàng trả lại, bù trừ chưa đối trừ, phần mềm tạm trừ vào hoá đơn hạn sớm nhất của khách.
- Còn nợ = Số tiền − Trả đích danh − Tự trừ theo hạn.
- Quá hạn (ngày): từ hạn thanh toán đến Đến ngày, chỉ tính khi còn nợ.
- Tình trạng: Đã trả hết (không còn nợ); Quá hạn (còn nợ và đã qua hạn, kể cả đã thu một phần); Trả một phần (chưa quá hạn); Chưa đến hạn.
- Chứng từ thanh toán đích danh: số, ngày, số tiền của từng chứng từ đã đối trừ.

# Lưu ý
! Số đã thu tính đến Đến ngày của kỳ. Muốn biết tình hình đến hôm nay thì chọn Đến ngày là hôm nay.
- Hoá đơn thu tiền ngay, không ghi Nợ 131, không có trong sổ.
- Hoá đơn đầu kỳ nhập ở [[ar/opening-invoices]] hiện khi ngày hoá đơn nằm trong kỳ chọn. Phần số dư đầu kỳ chưa chi tiết gộp một dòng "Số dư đầu kỳ chưa chi tiết" của khách.
- Cột Tự trừ theo hạn chỉ là tạm phân bổ, có thể đổi khi có hoá đơn, phiếu thu mới. Đối trừ đích danh để cố định.

# Liên quan
- [[ar/settlements]], [[ar/aging]], [[ar/ledger]], [[sales/collect]], [[ar/reminders]].`;

g['ar/opening-invoices'] = `# Màn này dùng để làm gì
Nhập từng hoá đơn bán khách còn nợ tại ngày bắt đầu dùng phần mềm, kèm hạn thanh toán. Nhờ đó tuổi nợ, nợ quá hạn, đối trừ và thư nhắc nợ chỉ đúng hoá đơn cũ. Màn chỉ chi tiết hoá số dư đầu kỳ, không ghi sổ, không làm thay đổi số dư TK 131.

# Trước khi bắt đầu
- Số dư đầu kỳ TK 131 theo từng khách đã nhập ở [[gl/opening]].
- Danh mục khách hàng, số ngày được nợ: [[ar/customers]].
- Danh sách hoá đơn chưa thu hết tại ngày bắt đầu (số hoá đơn, ngày, hạn, số còn nợ), nên khớp biên bản đối chiếu với khách.
- Quyền: xem danh mục để mở màn; quyền thêm / sửa / xoá danh mục, số dư đầu kỳ để nhập.

# Thêm, sửa, xoá
1. Bấm Thêm.
2. Tài khoản mặc định 131; chọn tài khoản phải thu chi tiết khác nếu nợ theo dõi ở đó (vd 1388).
3. Chọn Đối tượng, nhập Số hoá đơn, Ngày hoá đơn, Hạn thanh toán, Số còn nợ (VND), Ghi chú. Bấm Lưu.
4. Sửa: chọn dòng, bấm Sửa hoặc nhấp đúp. Xoá: chọn dòng, bấm Xoá.
5. Xem dải cảnh báo Tổng hoá đơn khác số dư đầu kỳ: sửa hoá đơn hoặc số dư cho khớp.
- Nhiều hoá đơn: nhập từ Excel ở [[sys/import]], loại Công nợ đầu kỳ theo hoá đơn.

# Các ô / cột chính
- Số còn nợ: phần khách chưa trả tại ngày bắt đầu, không phải giá trị gốc của hoá đơn.
- Hạn thanh toán: để trống thì lấy ngày hoá đơn cộng số ngày được nợ của khách. Cột trên lưới hiện hạn đã tính.

# Phần mềm tự kiểm tra
- Tài khoản phải có trong hệ thống, là tài khoản chi tiết và theo dõi theo đối tượng.
- Phải có số hoá đơn (tối đa 40 ký tự); không trùng số hoá đơn của cùng khách, cùng tài khoản.
- Ngày hoá đơn không sau ngày bắt đầu dùng phần mềm; hạn thanh toán không trước ngày hoá đơn.
- Số còn nợ lớn hơn 0, không có số lẻ.

# Lưu ý
! Tổng hoá đơn lệch số dư đầu kỳ vẫn lưu được, nhưng tuổi nợ bị ảnh hưởng: thiếu hoá đơn thì phần còn lại tính là một khoản đến hạn ngay ngày bắt đầu; thừa hoá đơn thì phần thừa coi như đã thu, trừ vào hoá đơn hạn sớm nhất.
! Hoá đơn đã đối trừ với chứng từ thu tiền thì không xoá, không đổi tài khoản / đối tượng, không giảm số còn nợ dưới số đã đối trừ; bỏ đối trừ ở [[ar/settlements]] trước. Nhập Excel có tích Thay toàn bộ số đã có sẽ xoá hết hoá đơn đầu kỳ của mọi tài khoản, gồm cả phải trả — có hoá đơn đã đối trừ thì không cho nhập thay.
- Khách trả trước (dư Có 131) không nhập ở đây; chỉ cần số dư đầu kỳ.

# Liên quan
- [[ar/settlements]], [[ar/aging]], [[ar/invoice-payments]], [[cash/receipt-from-invoices]], [[ap/opening-invoices]].`;

g['ar/debt-analysis'] = `# Màn này dùng để làm gì
Phát sinh công nợ phân tích: cộng phát sinh Nợ, Có và chênh lệch của các tài khoản công nợ 131, 331, 141, 136, 138, 336, 338 theo tiêu chí tự chọn: tài khoản, đối tượng, nhóm đối tượng, TK đối ứng, vụ việc, tháng, loại chứng từ. Dùng để biết khách nào phát sinh nợ, trả tiền nhiều nhất trong kỳ, công nợ tăng giảm vì loại chứng từ nào. Chỉ lấy chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay).
2. Cộng nhóm: mặc định Tài khoản, Cấp 2 là Đối tượng. Chọn (Không — liệt kê từng dòng) để xem từng dòng hạch toán.
3. Tuỳ chọn: Hiện dòng chi tiết (ngày ghi sổ, số chứng từ, TK, TK đối ứng, đối tượng, diễn giải), Sắp theo chỉ tiêu, Hiện N nhóm đầu, Dòng TỔNG CỘNG.
4. Lọc: Tài khoản (đầu số, vd 131 để chỉ xem khách hàng), Đối tượng, Vụ việc.
5. So sánh (khi có cộng nhóm): Kỳ trước, Cùng kỳ năm trước hoặc Kỳ tự chọn, chọn Chỉ tiêu so sánh — thêm cột kỳ so sánh, chênh lệch và % tăng / giảm.
6. Bấm Xem.

# Các ô / cột chính
- Phát sinh Nợ, Phát sinh Có: tổng số ghi bên Nợ, bên Có của tài khoản công nợ trong kỳ. Với 131, Nợ là khách nợ thêm, Có là thu tiền, hàng trả lại, bù trừ; với 331 thì ngược lại.
- Chênh lệch Nợ − Có: với tài khoản phải thu, số dương là nợ phải thu tăng, số âm (hiện trong ngoặc) là giảm. Với tài khoản phải trả, số âm là nợ phải trả tăng.

# Gợi ý phân tích
- Phát sinh giảm nợ theo khách: lọc tài khoản 131, cộng nhóm Đối tượng, sắp theo Phát sinh Có giảm dần, hiện 20 nhóm đầu.
- Nguồn tăng giảm công nợ: cộng nhóm TK đối ứng hoặc Loại chứng từ.
- Diễn biến theo thời gian: cộng nhóm Tháng.

# Thao tác
- Kiểm tra: liệt kê chứng từ chưa ghi sổ, tỷ giá ghi sổ cần tính lại, dòng hạch toán công nợ thiếu đối tượng, tháng chưa khoá sổ trong kỳ; có nút Xử lý mở màn tương ứng.
- Cột: ẩn, sắp xếp cột hiển thị (áp dụng cả khi xuất).
- Excel, PDF; CSV, Tệp xuất khi máy chủ bật xuất nền; Hẹn giờ gửi báo cáo qua email (Tệp xuất, Hẹn giờ gửi nằm trong nút ⋯).
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc kèm lựa chọn cột.

# Lưu ý
! Báo cáo chỉ có phát sinh trong kỳ, không có số dư đầu, cuối kỳ. Xem số dư ở [[ar/balances]], [[ap/balances]].
! Dòng TỔNG CỘNG gộp cả phải thu và phải trả. Muốn xem riêng một loại công nợ thì lọc theo Tài khoản.
- Bù trừ công nợ hiện ở cả phát sinh Nợ (331) và Có (131).
- Kết quả quá giới hạn dòng thì chỉ hiện phần đầu: thu hẹp điều kiện, bỏ dòng chi tiết, hoặc xuất Excel để máy chủ xuất đủ.

# Liên quan
- [[ar/ledger]], [[ap/ledger]], [[ar/aging]], [[gl/summary-partner]], [[cash/advances]].`;

export default g;
