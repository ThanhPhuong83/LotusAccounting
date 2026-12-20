/** Hướng dẫn chuẩn — phân hệ Phải trả (ap/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['ap/flow'] = `# Màn này dùng để làm gì
Sơ đồ quy trình của phân hệ Phải trả: hoá đơn mua ghi nhận công nợ → đề xuất thanh toán theo hạn → trả tiền, đối trừ theo hoá đơn → đối chiếu với nhà cung cấp. Bấm vào một ô để mở màn tương ứng; ô mờ là màn bạn chưa được cấp quyền.

# Các bước thực hiện
1. Phát sinh công nợ: [[purchase/invoices]] (Có 331 khi mua chịu), [[purchase/costs]] (chi phí vận chuyển, bốc xếp có hoá đơn riêng), [[purchase/returns]] (trả lại hàng mua làm giảm nợ).
2. Đề xuất thanh toán: [[ap/payment-proposal]] — chọn hoá đơn đến hạn, trả tiền nhiều nhà cung cấp một lượt.
3. Trả tiền, đối trừ: [[cash/payment-from-invoices]] (chi tiền theo từng hoá đơn), [[cash/payment-orders]] (uỷ nhiệm chi theo lô), [[ap/settlements]] (chỉ ra phiếu chi đã lập trả cho hoá đơn nào), [[ap/offset]] (bù trừ 331 với 131 của cùng một đối tượng).
4. Đối chiếu: [[ap/confirmations]] — in, gửi biên bản đối chiếu hàng loạt.

# Báo cáo, sổ sách
- [[ap/balances]], [[ap/ledger]], [[ap/fx-ledger]] (công nợ ngoại tệ), [[ap/aging]] (nợ đến hạn, quá hạn, trả trước), [[ap/invoice-payments]] (từng hoá đơn đã trả, còn nợ).

# Danh mục, khai báo
- [[ap/suppliers]], [[ap/partner-groups]], [[ap/opening-invoices]] (hoá đơn còn nợ khi bắt đầu dùng phần mềm).

# Lưu ý
- Hoá đơn mua đang bị chặn do lệch đơn mua thì chưa trả tiền, đối trừ được; người có quyền gỡ chặn ở [[purchase/invoices]].
- Khai Hạn thanh toán (ngày) ở [[ap/suppliers]] để đề xuất thanh toán và tuổi nợ tính đúng ngày phải trả.
- Quy trình mua hàng: [[purchase/flow]]. Quy trình phải thu: [[ar/flow]]. Quy trình tiền: [[cash/flow]].`;

g['ap/suppliers'] = `# Màn này dùng để làm gì
Danh mục nhà cung cấp dùng cho theo dõi công nợ phải trả: mã, tên, mã số thuế, liên hệ, tài khoản ngân hàng, nhóm, hạn thanh toán. Đây là cùng một danh mục với [[purchase/suppliers]]; kế toán công nợ mở ở đây để khai các thông tin dùng khi trả tiền, tính hạn nợ và đối chiếu. Danh mục đối tượng dùng chung: một đối tượng có thể vừa là nhà cung cấp vừa là khách hàng, nhân viên.

# Trước khi bắt đầu
- Nhóm (nếu phân nhóm): [[ap/partner-groups]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm nhà cung cấp
1. Bấm Thêm.
2. Ghi Mã (bắt buộc, vd NCC001) và Tên (bắt buộc).
3. Ghi Mã số thuế; người bán là cá nhân thì ghi Số CCCD / CMND.
4. Chọn Nhóm; ghi Địa chỉ, Điện thoại, Email, Người liên hệ.
5. Ghi Số tài khoản ngân hàng, Tại ngân hàng.
6. Ghi Hạn thanh toán (ngày) theo thoả thuận mua chịu.
7. Kiểm tra vai trò: Là nhà cung cấp (tick sẵn), tick thêm Là khách hàng / Là nhân viên nếu có; Đang sử dụng.
8. Đính kèm hợp đồng, giấy tờ ở khung tệp đính kèm. Bấm Lưu (Ctrl+Enter).

# Sửa, xoá
- Chọn dòng, bấm Sửa hoặc nhấp đúp; bấm Xoá để xoá; bấm Lịch sử để xem ai sửa gì, lúc nào.
- Chuột phải dòng: Sửa, Xoá, Tệp đính kèm…, Lịch sử thay đổi…. Cột Tệp cho biết số tệp; bấm để xem.

# Các ô ảnh hưởng công nợ
- Hạn thanh toán (ngày): hoá đơn không ghi hạn riêng thì hạn = ngày chứng từ + số ngày này. Để trống thì đến hạn ngay trong ngày chứng từ. Dùng cho [[ap/aging]], [[ap/payment-proposal]].
- Số tài khoản ngân hàng, Tại ngân hàng: hiện ở đề xuất thanh toán để chuyển khoản.
- Email: địa chỉ nhận biên bản đối chiếu và thư nhắc giao hàng / xuất hoá đơn cho khoản đã trả trước.
- Địa chỉ, Mã số thuế: in trên biên bản đối chiếu công nợ.
- Hạn mức công nợ: chỉ kiểm công nợ phải thu 131 khi đối tượng mua hàng của mình, không giới hạn số mình nợ nhà cung cấp.

# Phần mềm tự kiểm tra
- Mã, Tên bắt buộc; Mã tối đa 30 ký tự, Tên tối đa 250; Mã số thuế, Số CCCD tối đa 20 ký tự; Số tài khoản tối đa 40 ký tự.
- Mã không trùng mã đối tượng đã có (kể cả khách hàng, nhân viên).
- Phải chọn ít nhất một vai trò: khách hàng, nhà cung cấp hoặc nhân viên. Nhóm phải thuộc đơn vị đang làm việc.
- Nhà cung cấp đã dùng trên chứng từ, số dư… thì không xoá được.

# Lưu ý
! Đổi Số tài khoản ngân hàng: xác minh lại với nhà cung cấp trước khi lưu; bấm Lịch sử để xem ai đã đổi.
! Sửa Hạn thanh toán (ngày) làm đổi ngay hạn của mọi hoá đơn cũ không ghi hạn riêng.
- Ngừng giao dịch thì bỏ tick Đang sử dụng (dòng hiện mờ) thay cho xoá.
- Nhập nhiều nhà cung cấp: [[sys/import]], loại Khách hàng, nhà cung cấp, nhân viên. Lưới lọc, xuất Excel được.

# Liên quan
- [[ap/balances]], [[ap/ledger]], [[ap/aging]], [[ap/payment-proposal]], [[ap/confirmations]], [[ap/opening-invoices]].
- [[tax/risky-suppliers]], [[purchase/supplier-evaluation]].`;

g['ap/partner-groups'] = `# Màn này dùng để làm gì
Danh mục nhóm đối tượng, dùng chung cho nhà cung cấp và khách hàng. Ở phân hệ Phải trả, nhóm dùng để lọc tổng hợp công nợ, tuổi nợ, đề xuất thanh toán và đối chiếu theo từng loại nhà cung cấp (nguyên liệu, vận chuyển, dịch vụ…).

# Trước khi bắt đầu
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm nhóm
1. Bấm Thêm.
2. Ghi Mã nhóm và Tên nhóm (bắt buộc).
3. Nhóm chỉ gồm nhà cung cấp thì để trống Hạn mức nợ mỗi khách và Hạn mức chung cả nhóm — hai ô này chỉ dùng cho công nợ phải thu.
4. Bấm Lưu (Ctrl+Enter).
5. Gán nhà cung cấp vào nhóm: mở [[ap/suppliers]], sửa nhà cung cấp, chọn ô Nhóm. Mỗi đối tượng thuộc một nhóm.

# Sửa, xoá
- Chọn dòng, bấm Sửa hoặc nhấp đúp; bấm Xoá để xoá; bấm Lịch sử để xem thay đổi.

# Các ô / cột chính
- Số đối tượng: số nhà cung cấp và khách hàng đang thuộc nhóm.
- Hạn mức nợ mỗi khách, Hạn mức chung cả nhóm: kiểm dư nợ 131 khi bán hàng; xem [[ar/partner-groups]].

# Phần mềm tự kiểm tra
- Mã nhóm, Tên nhóm bắt buộc; Mã nhóm tối đa 30 ký tự, Tên nhóm tối đa 200; mã không trùng (kể cả nhóm khách hàng).
- Hạn mức không được âm.
- Nhóm đang dùng ở chính sách khuyến mại hoặc quy tắc chăm sóc khách thì không xoá được.
- Xoá nhóm đang có đối tượng: hộp xác nhận báo số đối tượng sẽ mất nhóm.

# Lưu ý
! Xoá nhóm đang có đối tượng: đối tượng không bị xoá nhưng ô Nhóm bị bỏ trống, báo cáo lọc theo nhóm không còn gồm họ. Xem cột Số đối tượng trước khi xoá.
- Danh mục dùng chung nên đặt mã dễ phân biệt, vd NCC-NL, NCC-VC cho nhà cung cấp, KH-DL cho khách hàng.
- Chưa khai nhóm nào thì ô lọc Mọi nhóm không hiện trên các báo cáo công nợ.

# Liên quan
- Lọc theo nhóm: [[ap/balances]], [[ap/aging]], [[ap/payment-proposal]], [[ap/confirmations]].`;

g['ap/balances'] = `# Màn này dùng để làm gì
Tổng hợp công nợ phải trả theo từng nhà cung cấp trong kỳ: dư đầu kỳ, phát sinh Nợ (đã trả, trả lại hàng, giảm giá), phát sinh Có (mua chịu), dư cuối kỳ. Dùng để biết còn nợ ai bao nhiêu, đã trả trước cho ai và để đối chiếu với sổ cái TK 331. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Trước khi bắt đầu
- Nhập số dư đầu kỳ TK 331 theo từng nhà cung cấp: [[gl/opening]].
- Quyền xem báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay) — theo ngày hạch toán.
2. Tài khoản: mặc định 331, gồm cả tài khoản con. Gõ được tài khoản khác, vd 3388, 336.
3. Chọn nhóm nếu chỉ xem một nhóm nhà cung cấp (ô Mọi nhóm, chỉ hiện khi đã khai nhóm).
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Dư Có đầu kỳ / Dư Nợ đầu kỳ: số dư ban đầu cộng mọi phát sinh trước Từ ngày, tính ròng theo từng nhà cung cấp. Dư Có là mình còn nợ; Dư Nợ là mình đã trả trước hoặc trả thừa.
- Phát sinh Có: nợ tăng trong kỳ (hoá đơn mua, chi phí mua…). Phát sinh Nợ: nợ giảm (trả tiền, trả lại hàng, giảm giá, bù trừ). Đều là tiền Việt.
- Dư Có cuối kỳ = dư Có đầu kỳ + phát sinh Có − phát sinh Nợ; kết quả âm thì hiện ở Dư Nợ cuối kỳ. Mỗi nhà cung cấp chỉ hiện ở một bên.
- Dòng tổng ở đầu lưới cộng riêng bên Nợ và bên Có, không bù trừ giữa các nhà cung cấp.
- Dòng (không có đối tượng): bút toán vào tài khoản này thiếu đối tượng.

# Thao tác
- Nhấp đúp một nhà cung cấp (hoặc chuột phải, Xem sổ chi tiết công nợ) để mở [[ap/ledger]] đúng đối tượng, tài khoản, kỳ đang xem.
- Chuột phải, In biên bản đối chiếu công nợ: tệp PDF theo kỳ đang chọn.
- Lưới lọc, sắp xếp theo cột; Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Phải có tài khoản; Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.
- Nhà cung cấp không có số dư đầu kỳ ròng và không phát sinh trong kỳ thì không hiện.

# Lưu ý
! Chỉ gồm chứng từ đã ghi sổ; hoá đơn mua, phiếu chi nháp không lên báo cáo.
- Trên báo cáo tài chính, trả trước cho người bán (dư Nợ 331) và phải trả người bán (dư Có 331) trình bày riêng — dùng hai cột tổng cuối kỳ để đối chiếu.
- Gộp nhiều tài khoản con thì số dư của nhà cung cấp là số ròng giữa các tài khoản con đó.
- Lọc theo nhóm thì dòng (không có đối tượng) và đối tượng chưa phân nhóm không hiện, tổng không còn khớp sổ cái.

# Liên quan
- [[ap/ledger]], [[ap/aging]], [[ap/invoice-payments]], [[ap/confirmations]], [[ap/fx-ledger]].
- Đối chiếu sổ cái: [[gl/trial-balance]], [[gl/summary-partner]].`;

g['ap/ledger'] = `# Màn này dùng để làm gì
Sổ chi tiết công nợ phải trả: liệt kê từng hoá đơn mua, phiếu chi, trả lại hàng, bút toán của TK 331 theo thứ tự ngày ghi sổ, kèm tài khoản đối ứng và số dư luỹ kế sau mỗi dòng. Chọn một nhà cung cấp để có sổ chi tiết của riêng họ khi đối chiếu. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay) — theo ngày hạch toán.
2. Tài khoản: mặc định 331, chọn được 331, 336, 338 và tài khoản con. Chọn tài khoản tổng hợp thì gộp tài khoản con.
3. Đối tượng: chọn nhà cung cấp cần xem, hoặc để Tất cả. Đối tượng có vai trò nhà cung cấp xếp trước, sau đó là các đối tượng khác.
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Đầu trang: Đầu kỳ, PS Nợ, PS Có, Cuối kỳ của cả kỳ (không chỉ trang đang xem). Số được tính theo Nợ trừ Có, nên còn nợ nhà cung cấp thì Đầu kỳ, Cuối kỳ mang dấu âm; Cuối kỳ ghi kèm (dư Có).
- Dòng đầu Số dư đầu kỳ: số dư ban đầu cộng phát sinh trước Từ ngày.
- Phát sinh Có: nợ tăng (hoá đơn mua, chi phí mua). Phát sinh Nợ: nợ giảm (trả tiền, trả lại hàng, giảm giá, bù trừ). Đều là tiền Việt.
- TK đối ứng: tài khoản bên kia của bút toán, vd 1561, 1331, 1121.
- Dư Có: mình còn nợ sau dòng đó. Dư Nợ: mình đang trả trước.
- Mã đối tượng, Tên đối tượng, Vụ việc: theo dòng hạch toán.

# Thao tác
- Nhấp đúp một dòng (hoặc chuột phải, In chứng từ …): chứng từ mua bán thì mở màn chứng từ đó, chứng từ khác thì mở bản in.
- Mở từ [[ap/balances]] hoặc [[ap/confirmations]] bằng nhấp đúp thì nhà cung cấp, tài khoản, kỳ đã chọn sẵn.
- Lưới phân trang; Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Phải chọn tài khoản; Từ ngày không sau Đến ngày; khoảng ngày tối đa 10 năm.

# Lưu ý
! Để Tất cả đối tượng thì số dư là số ròng của mọi nhà cung cấp: khoản trả trước làm giảm khoản còn nợ. Muốn biết riêng tổng phải trả và tổng trả trước, xem [[ap/balances]].
- Sổ này không cho biết hoá đơn nào đã trả hết: xem [[ap/invoice-payments]].
- Nhà cung cấp giao dịch ngoại tệ: cần cả số nguyên tệ thì xem [[ap/fx-ledger]].

# Liên quan
- [[ap/balances]], [[ap/aging]], [[ap/settlements]], [[gl/account-ledger]].`;

g['ap/fx-ledger'] = `# Màn này dùng để làm gì
Sổ chi tiết thanh toán với người bán bằng ngoại tệ (mẫu S32-DN): theo dõi TK 331 theo một loại ngoại tệ, cho biết còn nợ mỗi nhà cung cấp bao nhiêu nguyên tệ, quy ra tiền Việt bao nhiêu, từng phát sinh theo tỷ giá nào. Dùng cho mua hàng nhập khẩu, dịch vụ nước ngoài. Số liệu lấy từ số dư đầu kỳ và các chứng từ đã ghi sổ bằng loại tiền đó.

# Trước khi bắt đầu
- Số dư đầu kỳ 331 ngoại tệ nhập đủ nguyên tệ và tiền Việt: [[gl/opening]].
- Loại tiền, tỷ giá: [[cash/currencies]]. Hoá đơn mua, phiếu chi, giấy báo nợ phải lập đúng loại ngoại tệ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Tài khoản: mặc định 331, gồm tài khoản con.
3. Loại tiền: phần mềm tự chọn loại ngoại tệ đầu tiên có trên tài khoản; loại chưa có số liệu ghi kèm (chưa có phát sinh).
4. Bấm Xem sau khi đổi kỳ hoặc tài khoản. Sổ tự chạy lại khi đổi Loại tiền hoặc chọn nhà cung cấp.
5. Bấm một nhà cung cấp ở bảng trên để bảng dưới chỉ còn phát sinh của họ; bấm Tất cả đối tượng để bỏ lọc.

# Các ô / cột chính
- Bảng trên, mỗi nhà cung cấp một dòng: Đầu kỳ, PS Nợ, PS Có, Cuối kỳ — mỗi chỉ tiêu có cột nguyên tệ và cột VNĐ.
- Đầu kỳ, Cuối kỳ tính theo Nợ trừ Có: số âm là mình còn nợ người bán, số dương là đã trả trước.
- Bảng dưới: từng phát sinh với Tỷ giá, Nợ / Có (nguyên tệ và VNĐ), Số dư (nguyên tệ và VNĐ) luỹ kế.
- Tỷ giá = số VNĐ chia số nguyên tệ của dòng, làm tròn 2 số lẻ.
- Dòng không có tỷ giá: chênh lệch tỷ giá khi trả tiền hoặc đánh giá lại cuối kỳ — chỉ đổi số VNĐ, không đổi nguyên tệ.

# Thao tác
- Nhấp đúp một dòng ở bảng dưới để mở chứng từ (chứng từ mua bán) hoặc bản in (chứng từ khác).
- Mỗi bảng xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Khoảng ngày tối đa 10 năm.
- Phải chọn tài khoản có trong hệ thống tài khoản và loại ngoại tệ (không phải VND) có trong danh mục; Từ ngày không sau Đến ngày.

# Lưu ý
! Đã trả hết nguyên tệ (Cuối kỳ nguyên tệ = 0) mà cột Cuối kỳ (VNĐ) vẫn còn số là chênh lệch tỷ giá chưa xử lý — kiểm tra lại chứng từ trả tiền và bước đánh giá tỷ giá ở [[gl/period-end]].
- Dải Tài khoản chưa có phát sinh ngoại tệ: 331 chưa có số liệu ngoại tệ nào — chọn loại tiền để xem.
- Sổ chỉ gồm một loại ngoại tệ, không gồm công nợ bằng VND: tổng VNĐ khác [[ap/balances]] là bình thường.
- Cách lấy tỷ giá khi trả nợ (tỷ giá giao dịch hay tỷ giá ghi sổ) chọn ở [[sys/settings]].

# Liên quan
- [[ar/fx-ledger]] (người mua), [[gl/fx-ledger]] (mẫu S33-DN), [[ap/ledger]], [[purchase/invoices]].`;

g['ap/aging'] = `# Màn này dùng để làm gì
Tuổi nợ phải trả tại một ngày: còn nợ mỗi nhà cung cấp bao nhiêu, phần nào trong hạn, phần nào đã quá hạn 1–30, 31–60, 61–90, 91–180, trên 180 ngày; đồng thời theo dõi số đã trả trước mà chưa nhận hàng, hoá đơn. Dùng để lên kế hoạch trả nợ và đòi hàng, hoá đơn còn thiếu. Tính từ số dư đầu kỳ và chứng từ đã ghi sổ của TK 331.

# Trước khi bắt đầu
- Khai Hạn thanh toán (ngày) cho nhà cung cấp ở [[ap/suppliers]]; hoá đơn có thoả thuận riêng thì ghi Hạn thanh toán ngay trên chứng từ.
- Nhập từng hoá đơn còn nợ đầu kỳ ở [[ap/opening-invoices]].
- Gửi thư: nhà cung cấp có email, đã bật gửi thư ở [[sys/mail]], có quyền ghi sổ chứng từ.

# Xem tuổi nợ
1. Chọn Đến ngày (mặc định hôm nay). Chỉ tính chứng từ có ngày hạch toán đến ngày này.
2. Tài khoản: mặc định 331, gồm tài khoản con.
3. Chọn nhóm nếu cần (chỉ hiện khi đã khai nhóm). Bấm Xem.
4. Nhấp đúp một nhà cung cấp để xem từng hoá đơn còn nợ; nhấp đúp hoá đơn để mở chứng từ.

# Theo dõi khoản trả trước
1. Nhấp đúp nhà cung cấp có số ở cột Trả trước; xem bảng Đã trả trước chưa nhận hoá đơn bên dưới.
2. Bấm Đặt hạn để ghi ngày nhà cung cấp hẹn giao hàng / xuất hoá đơn (cần quyền sửa chứng từ); Về mặc định để bỏ hạn riêng. Không đổi bút toán.
3. Quá hạn mà chưa có hàng: chuột phải nhà cung cấp, chọn Nhắc giao hàng / hoá đơn cho khoản trả trước…, kiểm tra nội dung, bấm Gửi thư. Kết quả lưu ở [[ar/reminders]], chọn tài khoản 331.

# Các ô / cột chính
- Hạn thanh toán: hạn ghi trên chứng từ; không ghi thì ngày chứng từ + Hạn thanh toán (ngày) của nhà cung cấp.
- Trả đích danh: tiền đã gắn với đúng hoá đơn ([[ap/settlements]], [[ap/payment-proposal]], [[cash/payment-from-invoices]]).
- Tự trừ theo hạn: tiền trả, hàng trả lại… chưa gắn hoá đơn nào, phần mềm trừ dần vào hoá đơn có hạn sớm nhất.
- Còn nợ (ở bảng tổng hợp) = tổng các cột tuổi nợ − Trả trước; âm là mình đang trả trước.
- Trả trước: số đã trả chưa trừ vào hoá đơn nào, gán cho lần trả tiền mới nhất trước. Hạn giao hàng mặc định = ngày trả + số ngày ở [[sys/settings]].
- Số dư đầu kỳ chưa chi tiết: phần số dư đầu kỳ lớn hơn tổng hoá đơn đầu kỳ đã nhập; hạn là ngày bắt đầu dùng phần mềm.

# Phần mềm tự kiểm tra
- Thư nhắc: phải có khoản trả trước đã quá hạn giao hàng và email hợp lệ.
- Hạn giao hàng / xuất hoá đơn không được trước ngày trả tiền; chứng từ mua, bán, kho thì đổi hạn ở màn chứng từ đó.

# Lưu ý
! Nợ quá hạn ở màn này là mình trả chậm nhà cung cấp; thư nhắc chỉ dành cho khoản trả trước, không phải nhắc nợ.
! Thư gửi đi luôn tính khoản quá hạn đến hôm nay, dù đang xem ở ngày khác.
- Đổi Đến ngày, Tài khoản xong bấm Xem trước khi mở chi tiết, in biên bản.
- Nhắc tự động nhà cung cấp giao hàng: bật ở [[sys/mail]].
- Số liệu là tiền Việt. Bút toán 331 không có đối tượng không vào tuổi nợ. Chuột phải còn có In biên bản đối chiếu (từ đầu năm).

# Liên quan
- [[ap/payment-proposal]], [[ap/invoice-payments]], [[ap/balances]], [[purchase/invoice-receipts]].`;

g['ap/confirmations'] = `# Màn này dùng để làm gì
Lập biên bản đối chiếu công nợ phải trả hàng loạt: chọn nhiều nhà cung cấp rồi in gộp một tệp PDF hoặc gửi email, mỗi nhà cung cấp nhận biên bản của riêng mình. Biên bản liệt kê số dư đầu kỳ, từng chứng từ phát sinh tăng / giảm, số dư cuối kỳ bằng số và bằng chữ, chỗ ký của hai bên. Thường làm cuối quý, cuối năm để phát hiện hoá đơn chưa về, khoản trả chưa được ghi nhận.

# Trước khi bắt đầu
- Ghi sổ hết hoá đơn mua, phiếu chi, giấy báo nợ của kỳ; chứng từ nháp không lên biên bản.
- Khai Địa chỉ, Mã số thuế, Email của nhà cung cấp: [[ap/suppliers]]. Bên A lấy tên, địa chỉ, mã số thuế, điện thoại, giám đốc ở [[sys/companies]].
- Gửi email: đã bật gửi thư ở [[sys/mail]], có quyền ghi sổ chứng từ. Xem, in chỉ cần quyền xem báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay) — theo ngày hạch toán.
2. Tài khoản mặc định 331, gồm tài khoản con. Chọn nhóm nếu cần. Bấm Xem.
3. Tick ô đầu dòng các nhà cung cấp cần đối chiếu, hoặc bấm Chọn tất cả; bấm Bỏ chọn để làm lại.
4. Bấm In để tải một tệp PDF gồm biên bản của các đối tượng đã chọn (số trên nút là số đang chọn).
5. Hoặc bấm Gửi email, xác nhận. Hộp Kết quả gửi biên bản đối chiếu báo từng nhà cung cấp: Đã gửi, Bỏ qua (chưa có email), Lỗi kèm lý do.

# Các ô / cột chính
- Phát sinh Có: nợ tăng trong kỳ (mua hàng). Phát sinh Nợ: đã trả, giảm nợ. Trên biên bản ghi là Phát sinh tăng (Có), Phát sinh giảm (Nợ).
- Dư Có cuối kỳ: mình còn nợ — biên bản ghi Bên A còn nợ Bên B. Dư Nợ cuối kỳ: mình đã trả trước — biên bản ghi Bên B còn nợ Bên A. Bằng 0 thì ghi hai bên không còn công nợ.
- Trên biên bản, mỗi chứng từ một dòng kèm số hoá đơn. Bên A là đơn vị mình, Bên B là nhà cung cấp.

# Phần mềm tự kiểm tra
- Phải chọn ít nhất một đối tượng. Mỗi tệp in tối đa 300 đối tượng: chọn nhiều hơn thì hiện hộp In theo từng phần, bấm in lần lượt. Gửi email tự chia lô 200 đối tượng, kết quả gộp một bảng.
- Chưa nhập tài khoản, hoặc Từ ngày sau Đến ngày thì không lập được biên bản.
- Chưa bật gửi thư hoặc thiếu máy chủ thư thì không gửi được biên bản nào.

# Lưu ý
! Email gửi thẳng cho nhà cung cấp, không thu hồi được. In thử, kiểm tra số liệu trước khi bấm Gửi email.
- Chọn tất cả lấy mọi nhà cung cấp đang hiện trên lưới (theo ô lọc của cột). Bấm Xem lại thì đối tượng không còn trong kết quả tự bỏ chọn.
- Biên bản in, gửi theo điều kiện của lần Xem đang hiện (ghi ở dòng dưới tiêu đề và trong hộp xác nhận gửi). Sửa tài khoản, kỳ mà chưa bấm Xem thì chưa có tác dụng.
- Số liệu là tiền Việt. Nhà cung cấp nước ngoài cần đối chiếu nguyên tệ thì kèm thêm [[ap/fx-ledger]].
- Lệch với nhà cung cấp: nhấp đúp để mở [[ap/ledger]], xem hàng đã về chưa có hoá đơn ở [[purchase/invoice-receipts]]. In lẻ một đối tượng: chuột phải ở [[ap/balances]].

# Liên quan
- [[ap/balances]], [[ap/ledger]], [[ap/aging]], [[ap/invoice-payments]], [[ar/confirmations]].`;

g['ap/offset'] = `# Màn này dùng để làm gì
Trừ số mình đang nợ nhà cung cấp (dư Có 331) vào số chính đối tượng đó đang nợ mình (dư Nợ 131), thay cho việc trả tiền rồi lại thu tiền. Phần mềm lập một phiếu kế toán đã ghi sổ Nợ 331 / Có 131 và đối trừ vào hoá đơn mua, hoá đơn bán còn nợ. Danh sách và kết quả giống màn [[ar/offset]]; làm ở một trong hai màn là đủ.

# Trước khi bắt đầu
- Đã thống nhất số bù trừ với nhà cung cấp; nên đối chiếu công nợ ở [[ap/confirmations]] và [[ar/confirmations]].
- Nhà cung cấp và khách hàng phải là cùng một đối tượng trong danh mục ([[ap/suppliers]]). Khai hai mã thì không hiện ở đây.
- Hoá đơn mua, phiếu chi, hoá đơn bán liên quan đã ghi sổ.
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để bù trừ.

# Các bước thực hiện
- Đơn vị chia 131 hoặc 331 thành tài khoản con: chọn TK phải thu, TK phải trả trên thanh công cụ trước (ô chỉ hiện khi có từ hai tài khoản con). Mỗi lần bù trừ một cặp tài khoản.
1. Tìm nhà cung cấp trong danh sách đối tượng có dư cả hai bên; bấm Tải lại để lấy số mới.
2. Chọn dòng, bấm Bù trừ (hoặc nhấp đúp).
3. Kiểm tra Số bù trừ — mặc định là số bù trừ được tối đa; giảm xuống nếu chỉ bù trừ một phần.
4. Chọn Ngày (mặc định hôm nay), ghi Diễn giải, vd số biên bản bù trừ.
5. Xem số còn phải trả sau bù trừ, bấm Lập và ghi sổ. Phần còn phải trả chi tiếp ở [[ap/payment-proposal]] hoặc [[cash/payment-from-invoices]].

# Các ô / cột chính
- Phải trả (331): dư Có 331 của đối tượng, gồm số dư đầu kỳ và mọi chứng từ đã ghi sổ.
- Phải thu (131): dư Nợ 131 của cùng đối tượng.
- Bù trừ được tối đa: số nhỏ hơn giữa phải thu và phải trả sau khi trừ phần đang bị chặn.
- Phải trả đang bị chặn: phần còn nợ của hoá đơn mua bị chặn thanh toán vì lệch đơn mua — không bù trừ được cho tới khi gỡ chặn.

# Hạch toán phần mềm tự sinh
- Phiếu kế toán (VND): Nợ 331 / Có 131, cùng đối tượng.
- Đối trừ đích danh: phiếu trừ vào hoá đơn mua và hoá đơn bán còn chưa đối trừ, hạn sớm nhất trước. Xem ở [[ap/settlements]], [[ar/settlements]].

# Phần mềm tự kiểm tra
- Số bù trừ lớn hơn 0, không có số lẻ, không vượt số tối đa.
- TK 331 và 131 phải là tài khoản chi tiết, theo dõi theo đối tượng.
- Hoá đơn mua đang bị chặn thanh toán vì lệch đơn mua không được bù trừ. Người có quyền gỡ chặn ở [[purchase/invoices]] trước.
- Ngày thuộc tháng đã khoá sổ thì không lập được — [[gl/periods]].

# Lưu ý
! Số dư trên màn tính theo mọi chứng từ đã ghi sổ, không cắt theo Ngày bù trừ.
! Làm sai thì xoá phiếu bù trừ ở [[gl/journal-vouchers]]; các dòng đối trừ của phiếu mất theo.
- Ở [[tax/noncash]], phần hoá đơn mua trả bằng phiếu bù trừ tính riêng, không phải chuyển khoản hay tiền mặt.

# Liên quan
- [[ap/ledger]], [[ap/balances]], [[ar/ledger]], [[gl/journal-vouchers]].`;

g['ap/settlements'] = `# Màn này dùng để làm gì
Chỉ rõ tiền đã trả nhà cung cấp (phiếu chi, giấy báo nợ) hoặc khoản ghi giảm khác (trả lại hàng mua, giảm giá, bù trừ…) trả cho hoá đơn mua nào. Dùng khi đã ứng trước tiền hàng, sau đó mới nhận hoá đơn, hoặc phiếu chi lập tay chưa gắn hoá đơn. Đối trừ không ghi sổ, không đổi số dư 331; nó quyết định hoá đơn nào được coi là đã trả trong tuổi nợ phải trả, đề xuất thanh toán và báo cáo thanh toán không dùng tiền mặt.

# Trước khi bắt đầu
- Hoá đơn mua ([[purchase/invoices]]) và chứng từ chi đã ghi sổ, cùng nhà cung cấp, cùng TK 331.
- Hoá đơn trước khi dùng phần mềm: nhập ở [[ap/opening-invoices]].
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để đối trừ, bỏ đối trừ.

# Đối trừ một nhà cung cấp
1. Chọn Nhà cung cấp. Bên trái là Hoá đơn (ghi tăng công nợ), bên phải là Chứng từ thanh toán (ghi giảm), bên dưới là Đã đối trừ.
2. Tự chọn hoá đơn: chọn chứng từ chi, bấm Phân bổ chứng từ đã chọn (hoặc nhấp đúp), sửa cột Trừ lần này, bấm Lưu đối trừ.
3. Để phần mềm chọn: bấm Đối trừ tự động, xem bảng gợi ý, bấm Đối trừ.

# Đối trừ, bỏ đối trừ hàng loạt
- Đối trừ nhiều đối tượng: liệt kê mọi nhà cung cấp còn cả tiền đã trả và hoá đơn chưa đối trừ; bỏ tích nơi không muốn làm, bấm Đối trừ.
- Bỏ một dòng: chuột phải dòng ở bảng Đã đối trừ, chọn Bỏ đối trừ.
- Bỏ đối trừ hàng loạt: chọn khoảng ngày của chứng từ thanh toán, bấm Xem, tích nhà cung cấp, bấm Bỏ đối trừ.

# Các ô / cột chính
- Chưa đối trừ: số tiền của chứng từ trừ phần đã đối trừ đích danh. Ở bảng bên phải, đây là tiền đã trả mà chưa gắn hoá đơn.
- Số tiền hoá đơn mua gồm cả thuế GTGT của lần nhận hoá đơn về sau ([[purchase/invoice-receipts]]).
- Hạn: hạn trên hoá đơn mua; trống thì ngày chứng từ cộng số ngày được nợ khai ở nhà cung cấp.
- Nhãn Chặn TT: hoá đơn mua lệch đơn mua, chưa gỡ chặn.

# Phần mềm tự kiểm tra
- Hoá đơn có nhãn Chặn TT không đối trừ được; đối trừ tự động bỏ qua hoá đơn này. Hộp phân bổ tay cũng không liệt kê và báo số hoá đơn đang bị chặn; muốn đối trừ thì gỡ chặn ở [[purchase/invoices]] trước.
- Số đối trừ lớn hơn 0, tối đa 2 số lẻ, không vượt phần còn lại của chứng từ chi và của hoá đơn.
- Tài khoản phải là tài khoản chi tiết theo dõi theo đối tượng.
- Đối trừ tự động lấy chứng từ chi cũ trước, trả hoá đơn hạn sớm nhất; chứng từ gắn hợp đồng trả hoá đơn cùng hợp đồng trước.

# Lưu ý
! Với hoá đơn mua ghi Có 331, [[tax/noncash]] chỉ nhận biết đã trả bằng chuyển khoản hay tiền mặt qua đối trừ đích danh. Chưa đối trừ thì hoá đơn vẫn hiện là còn nợ.
- Trả tiền từ [[ap/payment-proposal]] hoặc [[cash/payment-from-invoices]] đã tự đối trừ.
- Xoá chứng từ chi hoặc hoá đơn thì các dòng đối trừ của nó mất theo.
- Phần số dư đầu kỳ chưa chi tiết theo hoá đơn không hiện ở bảng hoá đơn.

# Liên quan
- [[ap/invoice-payments]], [[ap/aging]], [[ap/ledger]], [[ap/offset]].`;

g['ap/invoice-payments'] = `# Màn này dùng để làm gì
Sổ theo dõi thanh toán từng hoá đơn mua: hoá đơn nào mình đã trả hết, trả một phần, chưa đến hạn hay quá hạn, trả bằng phiếu chi, giấy báo nợ nào. Số liệu lấy từ các khoản ghi tăng TK 331 đã ghi sổ và các dòng đối trừ. Màn chỉ xem; muốn trả tiền thì dùng [[ap/payment-proposal]].

# Trước khi bắt đầu
- Hoá đơn mua, phiếu chi, giấy báo nợ đã ghi sổ.
- Muốn cột Chứng từ thanh toán đích danh có số liệu thì đối trừ trước ở [[ap/settlements]].
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc Từ ngày, Đến ngày (mặc định cả năm nay). Kỳ lọc theo ngày chứng từ của hoá đơn mua, không theo ngày trả tiền.
2. Tài khoản mặc định 331; gõ đầu số khác nếu cần, vd 338.
3. Chọn Tình trạng, vd Còn nợ để xem mọi hoá đơn chưa trả hết, hoặc Quá hạn.
4. Bấm Xem. Nhấp đúp một dòng để mở hoá đơn mua.
5. Lọc, sắp xếp ngay trên lưới (vd theo tên nhà cung cấp); xuất Excel để đối chiếu với nhà cung cấp.

# Các ô / cột chính
- Hạn: hạn thanh toán trên hoá đơn mua; trống thì ngày chứng từ cộng số ngày được nợ khai ở [[ap/suppliers]].
- Số tiền: phần chứng từ làm tăng nợ phải trả, gồm thuế GTGT của lần nhận hoá đơn về sau.
- Trả đích danh: số đã đối trừ đúng hoá đơn này.
- Tự trừ theo hạn: tiền đã trả, hàng trả lại, bù trừ chưa đối trừ, phần mềm tạm trừ vào hoá đơn hạn sớm nhất của nhà cung cấp.
- Còn nợ = Số tiền − Trả đích danh − Tự trừ theo hạn.
- Quá hạn (ngày): từ hạn thanh toán đến Đến ngày, chỉ tính khi còn nợ.
- Tình trạng: Đã trả hết; Quá hạn (còn nợ và đã qua hạn, kể cả đã trả một phần); Trả một phần (chưa quá hạn); Chưa đến hạn.

# Lưu ý
! Số đã trả tính đến Đến ngày của kỳ. Tiền trả sau ngày đó chưa được trừ.
- Hoá đơn mua trả tiền ngay, không ghi Có 331, không có trong sổ.
- Khoản ứng trước chưa có hoá đơn không hiện thành dòng riêng; xem cột Trả trước ở [[ap/aging]].
- Phần số dư đầu kỳ chưa chi tiết theo hoá đơn gộp một dòng "Số dư đầu kỳ chưa chi tiết"; nhập chi tiết ở [[ap/opening-invoices]].
- Cột Tự trừ theo hạn chỉ là tạm phân bổ và có thể đổi khi có chứng từ mới. Đối trừ đích danh để cố định.

# Liên quan
- [[ap/settlements]], [[ap/aging]], [[ap/ledger]], [[purchase/invoices]], [[tax/noncash]].`;

g['ap/opening-invoices'] = `# Màn này dùng để làm gì
Nhập từng hoá đơn mua mình còn nợ nhà cung cấp tại ngày bắt đầu dùng phần mềm, kèm hạn thanh toán. Nhờ đó hoá đơn cũ hiện ở tuổi nợ phải trả, ở đề xuất thanh toán và trả được đích danh từng hoá đơn. Màn chỉ chi tiết hoá số dư đầu kỳ, không ghi sổ, không làm thay đổi số dư TK 331.

# Trước khi bắt đầu
- Số dư đầu kỳ TK 331 theo từng nhà cung cấp đã nhập ở [[gl/opening]].
- Danh mục nhà cung cấp, số ngày được nợ: [[ap/suppliers]].
- Danh sách hoá đơn mua chưa trả hết tại ngày bắt đầu, nên khớp biên bản đối chiếu với nhà cung cấp.
- Quyền: xem danh mục để mở màn; quyền thêm / sửa / xoá danh mục, số dư đầu kỳ để nhập.

# Thêm, sửa, xoá
1. Bấm Thêm.
2. Tài khoản mặc định 331; chọn tài khoản phải trả chi tiết khác có theo dõi đối tượng nếu nợ nằm ở đó.
3. Chọn Đối tượng, nhập Số hoá đơn của người bán, Ngày hoá đơn, Hạn thanh toán, Số còn nợ (VND), Ghi chú. Bấm Lưu.
4. Sửa: chọn dòng, bấm Sửa hoặc nhấp đúp. Xoá: chọn dòng, bấm Xoá.
5. Xem dải cảnh báo Tổng hoá đơn khác số dư đầu kỳ: sửa hoá đơn hoặc số dư cho khớp.
- Nhiều hoá đơn: nhập từ Excel ở [[sys/import]], loại Công nợ đầu kỳ theo hoá đơn.

# Các ô / cột chính
- Số còn nợ: phần mình chưa trả tại ngày bắt đầu, không phải giá trị gốc của hoá đơn đã trả một phần.
- Hạn thanh toán: để trống thì lấy ngày hoá đơn cộng số ngày được nợ của nhà cung cấp. Ghi hạn thật để [[ap/payment-proposal]] liệt kê đúng ngày.

# Phần mềm tự kiểm tra
- Tài khoản phải có trong hệ thống, là tài khoản chi tiết và theo dõi theo đối tượng.
- Phải có số hoá đơn (tối đa 40 ký tự); không trùng số hoá đơn của cùng nhà cung cấp, cùng tài khoản.
- Ngày hoá đơn không sau ngày bắt đầu dùng phần mềm; hạn thanh toán không trước ngày hoá đơn.
- Số còn nợ lớn hơn 0, không có số lẻ.

# Lưu ý
! Phần số dư đầu kỳ chưa chi tiết theo hoá đơn không hiện ở [[ap/payment-proposal]] và không trả theo hoá đơn được. Nhập đủ hoá đơn trước khi dùng các màn đó.
! Tổng hoá đơn lệch số dư vẫn lưu được: thiếu thì phần còn lại tính là một khoản đến hạn ngay ngày bắt đầu; thừa thì phần thừa coi như đã trả.
! Hoá đơn đã trả / đã đối trừ thì không xoá, không đổi tài khoản / đối tượng, không giảm số còn nợ dưới số đã đối trừ; bỏ đối trừ ở [[ap/settlements]] trước. Nhập Excel có tích Thay toàn bộ số đã có sẽ xoá hết hoá đơn đầu kỳ của mọi tài khoản, gồm cả phải thu — có hoá đơn đã đối trừ thì không cho nhập thay.
- Khoản đã ứng trước cho nhà cung cấp (dư Nợ 331) không nhập ở đây; chỉ cần số dư đầu kỳ.

# Liên quan
- [[ap/settlements]], [[ap/aging]], [[cash/payment-from-invoices]], [[ar/opening-invoices]].`;

g['ap/payment-proposal'] = `# Màn này dùng để làm gì
Liệt kê hoá đơn mua còn nợ đến hạn đến ngày chọn, của mọi nhà cung cấp, để chọn khoản cần trả rồi trả tiền hàng loạt. Mỗi nhà cung cấp được lập một phiếu chi hoặc giấy báo nợ đã ghi sổ, đối trừ đích danh vào đúng hoá đơn đã chọn.

# Trước khi bắt đầu
- Hoá đơn mua đã ghi sổ, có hạn thanh toán; trống hạn thì tính theo số ngày được nợ ở [[ap/suppliers]].
- Số tài khoản, ngân hàng của nhà cung cấp cũng ở [[ap/suppliers]].
- Trả qua ngân hàng: tài khoản của đơn vị ở [[cash/bank-accounts]].
- Đã ứng trước cho nhà cung cấp: đối trừ vào hoá đơn ở [[ap/settlements]] trước khi trả thêm.
- Quyền: xem chứng từ để xem đề xuất; ghi sổ chứng từ để trả tiền.

# Các bước thực hiện
- Đơn vị chia 331 thành tài khoản con: chọn TK phải trả trên thanh công cụ trước; hoá đơn và phiếu chi theo đúng tài khoản đó.
1. Chọn Đến hạn đến ngày (mặc định 7 ngày tới), chọn nhóm nhà cung cấp nếu cần, bấm Xem.
2. Chọn TK tiền: 111x lập phiếu chi; 112x hiện ô Ngân hàng và lập giấy báo nợ (mặc định 1121). Chọn Ngày chi.
3. Ghi Diễn giải, hoặc để trống để phần mềm ghi "Trả tiền N hoá đơn" kèm tên nhà cung cấp.
4. Tích từng hoá đơn, cả nhà cung cấp, hoặc tất cả. Trả lần này tự điền bằng số còn nợ; sửa nếu trả một phần.
5. Bấm Trả … NCC, kiểm tra số chứng từ và tổng tiền, bấm Lập và ghi sổ.
6. Ở hộp kết quả: bấm In chứng từ, hoặc xuất Excel trên lưới làm bảng kê chuyển khoản. Tệp lệnh chi cho ngân hàng lập ở [[cash/payment-orders]].

# Các ô / cột chính
- Đã trả: số đã đối trừ đích danh cộng tiền đã trả chưa đối trừ, phần mềm tạm trừ vào hoá đơn hạn sớm nhất.
- Còn nợ: số còn phải trả tính đến hôm nay.
- Quá hạn: số ngày đã quá hạn, "hôm nay", hoặc còn bao nhiêu ngày.
- Nhãn Chặn thanh toán: hoá đơn mua lệch đơn mua; trỏ chuột vào nhãn để xem lý do.

# Hạch toán phần mềm tự sinh
- Mỗi nhà cung cấp một chứng từ VND, mỗi hoá đơn một dòng: Nợ 331 / Có 111x hoặc 112x.

# Phần mềm tự kiểm tra
- Hoá đơn bị chặn thanh toán không chọn được; người có quyền gỡ chặn ở [[purchase/invoices]].
- TK tiền phải là 111x hoặc 112x; 112x phải chọn tài khoản ngân hàng.
- Số tiền không có số lẻ, không vượt số chưa đối trừ của hoá đơn. Tối đa 200 nhà cung cấp một lần.
- Tháng đã khoá sổ, hoặc chứng từ chi thuộc quy trình phải phê duyệt trước: không ghi sổ được ([[gl/periods]], [[sys/approval-rules]]).
- Một nhà cung cấp lỗi thì không chứng từ nào được lập.

# Lưu ý
! Bấm trả là ghi sổ ngay, nhưng phần mềm không tự chuyển tiền ở ngân hàng.
- Trả lần này không được lớn hơn Còn nợ: khoản đã trả, ứng trước chưa đối trừ đã tạm trừ vào hoá đơn hạn sớm nhất (dòng chữ đỏ phía trên danh sách nêu nhà cung cấp và số tiền). Trả quá thì phần mềm báo lỗi, không lập phiếu nào.
- Nhà cung cấp chưa có số tài khoản: phần mềm nhắc khi trả qua ngân hàng nhưng vẫn cho lập.
- Phần số dư đầu kỳ chưa chi tiết theo hoá đơn không hiện; nhập ở [[ap/opening-invoices]] hoặc trả bằng [[cash/payments]].
- Lập sai: xoá chứng từ ở [[cash/bank-debit]] hoặc [[cash/payments]], hoá đơn trở lại còn nợ.

# Liên quan
- [[cash/payment-from-invoices]], [[ap/aging]], [[ap/invoice-payments]], [[cash/forecast]].`;

export default g;
