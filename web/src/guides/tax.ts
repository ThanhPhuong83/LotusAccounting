/** Hướng dẫn chuẩn — phân hệ Thuế (tax/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['tax/flow'] = `# Màn này dùng để làm gì
Sơ đồ quy trình của phân hệ Thuế: lập bảng kê hoá đơn bán ra, mua vào → đối chiếu với sổ cái → khấu trừ thuế GTGT cuối kỳ → lập tờ khai → nộp thuế. Bấm vào một ô để mở màn tương ứng; ô mờ là màn bạn chưa được cấp quyền. Màn này không ghi sổ.

# Trước khi bắt đầu
- Đặt Kỳ kê khai thuế GTGT (tháng / quý), Thuế suất TNDN, ngưỡng thanh toán không dùng tiền mặt và ngày nghỉ lễ ở [[sys/settings]].
- Khai mã số thuế, địa chỉ đơn vị ở [[sys/companies]]; cơ quan thuế, đại lý thuế, người ký ở [[tax/filings]].
- Ghi sổ hết chứng từ của kỳ: [[gl/post-batch]]. Các bảng kê, tờ khai chỉ lấy chứng từ đã ghi sổ.

# Các bước thực hiện
1. Bảng kê: xem [[tax/vat-out]] và [[tax/vat-in]], soát số hoá đơn, mã số thuế, thuế suất.
2. Đối chiếu: [[tax/vat-reconcile]] (bảng kê với TK 3331, 133), [[tax/noncash]] (hoá đơn mua lớn đã trả tiền mặt hoặc chưa trả).
3. Khấu trừ cuối kỳ: [[tax/period-end]], chạy bước Khấu trừ thuế GTGT từng tháng.
4. Tờ khai: [[tax/vat-return]] kèm [[tax/vat-reduction]]; thuế TNDN tạm tính quý ở [[tax/cit]]; quyết toán năm ở [[tax/cit-annual]].
5. Nộp thuế: [[tax/payments]], lập giấy báo nợ hoặc phiếu chi, theo dõi còn nợ và quá hạn.

# Báo cáo, việc khác
- [[tax/calendar]]: hạn nộp tờ khai, tiền thuế trong năm.
- [[tax/no-invoice]]: bảng kê mua vào không có hoá đơn (01/TNDN).
- [[tax/contractor]]: thuế nhà thầu nước ngoài. [[tax/excise]]: thuế tiêu thụ đặc biệt, thuế xuất khẩu. [[tax/resource]]: thuế tài nguyên.
- Ngoài sơ đồ: [[tax/filings]] (lưu tờ khai, đánh dấu đã nộp, lập bổ sung), [[tax/risky-suppliers]] (nhà cung cấp có rủi ro), [[tax/related-party]] (giao dịch liên kết).

# Lưu ý
! Làm đúng thứ tự: đối chiếu xong mới khấu trừ và lập tờ khai. Sửa chứng từ sau khi đã khấu trừ thì phải chạy lại bước Khấu trừ thuế GTGT.
- Các tờ khai trên phần mềm là bản nháp để đối chiếu. Tệp XML cần thử nhập vào phần mềm hỗ trợ kê khai trước khi nộp.
- Xong kỳ thì khoá sổ ở [[gl/periods]] để số liệu đã kê khai không bị sửa nhầm.

# Liên quan
- [[gl/flow]], [[gl/close-checklist]], [[payroll/pit]].`;

g['tax/filings'] = `# Màn này dùng để làm gì
Lưu các tờ khai thuế đã lập theo kỳ: 01/GTGT (khấu trừ) và 05/KK-TNCN (tiền lương, tiền công). Mỗi kỳ có tờ khai lần đầu và các lần bổ sung. Số liệu được chụp lại lúc lập, khoá khi đánh dấu đã nộp, rồi so với sổ sách hiện tại để biết có phải khai bổ sung. Màn không ghi sổ và không gửi tờ khai đi.

# Trước khi bắt đầu
- 01/GTGT: ghi sổ hết hoá đơn của kỳ, soát trước ở [[tax/vat-return]] và [[tax/vat-reconcile]].
- 05/KK-TNCN: đã nhập bảng lương chi tiết theo nhân viên ở [[payroll/batches]].
- Bấm Thông tin cơ quan thuế, đại lý thuế để khai mã và tên cơ quan thuế, đại lý thuế (nếu có), người ký. Cần quyền quản trị hệ thống; để trống người ký thì lấy giám đốc của đơn vị.
- Quyền: xem sổ sách, báo cáo để mở màn; ghi sổ chứng từ để lập, cập nhật, đánh dấu nộp, xoá.

# Lập tờ khai
1. Bấm Lập tờ khai, chọn Mẫu tờ khai, Khai theo (Quý / Tháng), kỳ và Năm. Bấm Lập tờ khai.
2. Kiểm tra từng chỉ tiêu và các cảnh báo ở đầu hộp. Sửa chứng từ xong thì bấm Cập nhật số liệu.
3. Với 01/GTGT, bấm Tải XML để lấy tệp nhập vào phần mềm hỗ trợ kê khai.
4. Nộp xong, bấm Đánh dấu đã nộp, nhập Ngày nộp, Mã giao dịch điện tử, Ghi chú, rồi Xác nhận đã nộp.

# Lập tờ khai bổ sung
1. Mở tờ khai lần sau cùng đã nộp. Dòng "Số liệu sổ sách hiện khác tờ khai này" báo có thay đổi sau khi nộp. Bật agent Thuế ở [[ai/agents]] để được báo tự động, kèm chứng từ đã đổi.
2. Bấm Lập tờ khai bổ sung. Bảng Chênh lệch so với lần khai trước cho biết Số đã kê khai, Số điều chỉnh, Chênh lệch từng chỉ tiêu.
3. Kiểm tra, tải XML, nộp rồi đánh dấu đã nộp như lần đầu.

# Các ô / cột chính
- Thuế phải nộp / đã khấu trừ: chỉ tiêu [40] của 01/GTGT, hoặc tổng thuế TNCN đã khấu trừ của 05/KK-TNCN.
- GTGT chuyển kỳ sau [43]: tờ khai kỳ sau lấy số này làm [22], chỉ khi tờ khai này đã đánh dấu nộp.
- Loại tờ khai: Lần đầu, Bổ sung lần n. Trạng thái: Chưa nộp, Đã nộp.
- 05/KK-TNCN: tách cá nhân cư trú có hợp đồng lao động, cư trú không hợp đồng hoặc dưới 3 tháng, và không cư trú, theo phân loại trên bảng lương nhân viên.

# Phần mềm tự kiểm tra
- Trong một năm, mỗi mẫu chỉ khai theo tháng hoặc theo quý, không lẫn.
- Kỳ đang có tờ khai chưa nộp thì không lập thêm; hãy cập nhật tờ khai đó.
- Ngày nộp phải sau ngày cuối kỳ và không sau hôm nay.
- Tờ khai bổ sung đã khai điều chỉnh [37], [38] ở kỳ sau thì không huỷ trạng thái đã nộp được; xoá dòng điều chỉnh ở [[tax/vat-return]] trước.
- Tờ khai đã nộp không cập nhật, không xoá được. Huỷ trạng thái đã nộp chỉ áp dụng cho lần khai sau cùng.
- 05/KK-TNCN: kỳ chưa có bảng lương chi tiết nhân viên thì không lập được; tháng chỉ có bảng lương theo bộ phận thì cảnh báo thiếu trong tờ khai.
- Mã cơ quan thuế 3–5 chữ số; mã số thuế đại lý 10 số hoặc 10 số-3 số. Đơn vị chưa có mã số thuế thì không xuất được XML.

# Lưu ý
! Đánh dấu đã nộp chỉ ghi nhận trên phần mềm. Việc nộp thật thực hiện trên hệ thống của cơ quan thuế.
! Huỷ trạng thái đã nộp sẽ xoá ngày nộp và mã giao dịch. Chỉ dùng khi đánh dấu nhầm.
- Tệp XML chỉ có cho 01/GTGT; thử nhập trước khi dùng thật.
- Đánh dấu nộp đầy đủ các kỳ để [22] nối đúng [43] kỳ trước.

# Liên quan
- [[tax/vat-return]], [[tax/vat-reduction]], [[payroll/pit]], [[tax/payments]], [[tax/calendar]].`;

g['tax/risky-suppliers'] = `# Màn này dùng để làm gì
Danh sách doanh nghiệp có rủi ro về thuế theo thông báo của cơ quan thuế: rủi ro cao, bỏ địa chỉ kinh doanh, ngừng hoạt động, ngừng sử dụng hoá đơn… Phần mềm so mã số thuế để cảnh báo khi lập chứng từ mua, gắn cờ ở hộp hoá đơn đầu vào và lập báo cáo hoá đơn mua của các bên này. Danh sách không ghi sổ và không chặn việc ghi chứng từ.

# Trước khi bắt đầu
- Chuẩn bị mã số thuế, ngày và số văn bản thông báo của cơ quan thuế.
- Nhà cung cấp phải có mã số thuế ở [[ap/suppliers]] thì mới so khớp được.
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm mới
1. Bấm Thêm, nhập Mã số thuế (bắt buộc) và Tên doanh nghiệp.
2. Chọn Loại rủi ro, nhập Ngày thông báo, Nguồn / số văn bản.
3. Để dấu Còn trong danh sách, bấm Lưu.
4. Nhiều dòng thì bấm Nhập từ Excel để sang [[tax/risky-import]].

# Gỡ khỏi danh sách
1. Mở dòng, bỏ chọn Còn trong danh sách, nhập Ngày gỡ khỏi danh sách.
2. Bấm Lưu. Dòng vẫn còn để tra cứu nhưng không cảnh báo nữa.

# Các ô / cột chính
- Mã số thuế: 10 số, 10 số-3 số hoặc 12 số. Mã 10 số khớp cả các đơn vị phụ thuộc (10 số-3 số); mã có đuôi chỉ khớp đúng mã đó.
- Ngày thông báo: hoá đơn từ ngày này trở đi bị coi là lập sau thông báo. Để trống thì mọi hoá đơn đều tính.
- Đối tượng trùng MST: mã nhà cung cấp, khách hàng trong danh mục có cùng mã số thuế.
- HĐ mua từ ngày TB: số hoá đơn mua hàng đã ghi sổ từ ngày thông báo. Cột này không đếm phiếu chi, giấy báo nợ; xem đủ ở [[tax/risky-purchases]].

# Phần mềm tự kiểm tra
- Mã số thuế sai dạng hoặc đã có trong danh sách thì không lưu.
- Ngày gỡ không được trước ngày thông báo.
- Chọn lại Còn trong danh sách thì ngày gỡ tự xoá.

# Lưu ý
! Cảnh báo chỉ nhắc người lập chứng từ. Việc có kê khai khấu trừ hay không do kế toán quyết định theo hồ sơ thực tế.
- Phần mềm không tự lấy danh sách từ cơ quan thuế; cần cập nhật khi có thông báo mới.
- Nên bỏ chọn Còn trong danh sách thay vì xoá dòng, để còn lịch sử khi giải trình. Nhưng báo cáo hoá đơn mua chỉ xét các dòng còn trong danh sách.

# Liên quan
- [[tax/risky-import]], [[tax/risky-purchases]], [[purchase/input-invoices]], [[purchase/invoices]], [[ap/suppliers]].`;

g['tax/risky-import'] = `# Màn này dùng để làm gì
Nhập danh sách nhà cung cấp có rủi ro về thuế từ tệp Excel, dùng khi cơ quan thuế thông báo nhiều doanh nghiệp một lúc. Đây là màn nhập dữ liệu chung, mở sẵn loại Danh sách NCC có rủi ro về thuế. Kết quả ghi vào [[tax/risky-suppliers]].

# Trước khi bắt đầu
- Tệp định dạng .xlsx. Nên dùng tệp mẫu của phần mềm để đúng tên cột.
- Quyền: sửa danh mục.

# Các bước thực hiện
1. Kiểm tra bên trái đang chọn Danh sách NCC có rủi ro về thuế.
2. Bấm Tải tệp mẫu, điền dữ liệu rồi lưu.
3. Bấm Chọn tệp Excel… và chọn tệp.
4. Cần bỏ danh sách cũ thì tích Thay toàn bộ số đã có.
5. Bấm Kiểm tra. Xem từng dòng: thêm mới, cập nhật hoặc lỗi kèm lý do. Bước này chưa ghi gì.
6. Hết dòng lỗi thì bấm Nhập vào phần mềm.

# Các cột trong tệp
- Mã số thuế (bắt buộc): 10 số, 10 số-3 số hoặc 12 số. Cột có thể đặt tên MST.
- Tên doanh nghiệp.
- Loại rủi ro: ghi chữ, ví dụ rủi ro cao, bỏ địa chỉ kinh doanh, ngừng hoạt động, ngừng sử dụng hoá đơn, khác. Để trống là rủi ro cao.
- Ngày thông báo: hoá đơn từ ngày này trở đi được đánh dấu; để trống là mọi hoá đơn.
- Nguồn / số văn bản, Ghi chú.

# Phần mềm tự kiểm tra
- Mã số thuế thiếu, sai dạng hoặc trùng với dòng khác trong tệp là dòng lỗi.
- Loại rủi ro không nhận ra được là dòng lỗi.
- Còn một dòng lỗi thì không ghi dòng nào. Phải Kiểm tra sạch lỗi mới bấm nhập được.

# Lưu ý
! Thay toàn bộ số đã có sẽ xoá hết danh sách cũ, gồm cả các dòng đã gỡ và ghi chú, trước khi nhập.
- Mã số thuế đã có thì được cập nhật: ô trống trong tệp giữ số liệu cũ, riêng Loại rủi ro trống được đặt thành rủi ro cao.
- Nhà cung cấp đã gỡ mà có trong tệp sẽ trở lại trạng thái còn trong danh sách.
- Ô mã số thuế kiểu số trong Excel được bù số 0 ở đầu cho đủ 10 số. Mã 12 số có số 0 ở đầu nên để dạng chữ.
- Khung Đối chiếu số dư đầu kỳ bên phải là của các loại dữ liệu khác, không liên quan danh sách này.

# Liên quan
- [[tax/risky-suppliers]], [[tax/risky-purchases]], [[sys/import]].`;

g['tax/risky-purchases'] = `# Màn này dùng để làm gì
Liệt kê hoá đơn mua vào của các nhà cung cấp đang có trong danh sách rủi ro về thuế, để soát hồ sơ trước khi kê khai khấu trừ thuế GTGT đầu vào. Số liệu lấy từ chính bảng kê hoá đơn mua vào; màn không ghi sổ.

# Trước khi bắt đầu
- Cập nhật [[tax/risky-suppliers]]; chỉ các dòng còn trong danh sách mới được xét.
- Nhà cung cấp có mã số thuế, chứng từ mua đã ghi sổ.
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay), bấm Xem.
2. Đọc dòng cảnh báo đỏ: tổng giá trị và thuế GTGT của hoá đơn lập từ ngày thông báo.
3. Xem trước các dòng có cột Sau ngày TB là Có. Nhấp đúp để mở chứng từ.
4. Kiểm tra hợp đồng, chứng từ thanh toán qua ngân hàng, biên bản giao nhận.
5. Bấm Danh sách NCC có rủi ro để bổ sung hoặc gỡ doanh nghiệp.

# Các ô / cột chính
- Giá trị chưa thuế, Thuế GTGT: theo [[tax/vat-in]]; trả lại hàng mua ghi âm.
- Ngày thông báo: ngày khai trong danh sách rủi ro.
- Sau ngày TB: Có khi hoá đơn lập từ ngày thông báo trở đi, hoặc khi danh sách không ghi ngày thông báo. Trước khi hoá đơn lập trước ngày đó.
- Ngày HĐ: ngày hoá đơn; chứng từ không có ngày hoá đơn thì lấy ngày chứng từ.
- Loại rủi ro, Nguồn thông báo: theo [[tax/risky-suppliers]].

# Lưu ý
! Phần mềm không tự loại các hoá đơn này khỏi [[tax/vat-in]] và [[tax/vat-return]]. Nếu quyết định không khấu trừ thì kế toán phải tự điều chỉnh chứng từ.
- Kỳ lọc theo ngày hạch toán; cột Sau ngày TB xét theo ngày hoá đơn.
- Hoá đơn của nhà cung cấp chưa khai mã số thuế không hiện ở đây.
- Mã số thuế 10 số trong danh sách khớp cả đơn vị phụ thuộc.

# Liên quan
- [[tax/risky-suppliers]], [[tax/vat-in]], [[tax/noncash]], [[purchase/input-invoices]].`;

g['tax/vat-out'] = `# Màn này dùng để làm gì
Bảng kê hoá đơn, chứng từ hàng hoá, dịch vụ bán ra trong kỳ: người mua, doanh số chưa thuế, thuế suất, thuế GTGT. Là căn cứ lập các chỉ tiêu bán ra của tờ khai 01/GTGT. Màn chỉ xem, không ghi sổ.

# Trước khi bắt đầu
- Ghi sổ hết hoá đơn bán, hàng bán bị trả lại của kỳ; chứng từ nháp không lên bảng kê.
- Mã số thuế người mua lấy ở [[sales/customers]].
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này), bấm Xem. Kỳ tính theo ngày hạch toán.
2. Xem các nhãn tổng theo thuế suất ở đầu bảng: doanh số và thuế từng nhóm.
3. Soát dòng thiếu số hoá đơn, mã số thuế, hoặc thuế suất ghi là Ghi tay.
4. Nhấp đúp để mở chứng từ và sửa.

# Nguồn số liệu
- Hoá đơn bán hàng và hàng bán bị trả lại (ghi âm), gộp theo từng chứng từ và thuế suất.
- Dòng ghi Có 33311 trên chứng từ khác, ví dụ phiếu thu, phiếu kế toán. Dòng có hoá đơn riêng thì kê theo hoá đơn, tên, mã số thuế của dòng.
- Dòng ghi Nợ 33311 có nhập thuế suất được kê âm.
- Bút toán huỷ kê âm các dòng thuế của chứng từ gốc, vào kỳ của bút toán huỷ.
- Không lấy bút toán khấu trừ (KT), kết chuyển (KC) và thuế GTGT nộp thay nhà thầu nước ngoài (NT).

# Các ô / cột chính
- Thuế suất: KCT là không chịu thuế; "% · tay" là dòng thuế ghi tay có nhập thuế suất; Ghi tay là dòng ghi tay chưa nhập thuế suất.
- Ngày hoá đơn: chứng từ không ghi ngày hoá đơn thì lấy ngày chứng từ.
- Doanh số chưa thuế của dòng ghi tay: lấy giá trị chưa thuế nhập ở dòng thuế; chưa nhập thì bằng 0.

# Lưu ý
! Dòng ghi tay chưa nhập thuế suất được tờ khai tạm cộng vào nhóm 8%, 10%, doanh số bằng 0. Mở chứng từ nhập đủ thuế suất và giá trị chưa thuế trước khi lập tờ khai.
- Bán hàng không phải kê khai, tính nộp thuế (khác hàng không chịu thuế): nhấp chuột phải vào dòng KCT, chọn Không phải kê khai, tính nộp thuế; doanh thu chuyển từ [26] sang [32a].
- Nhãn Không chịu thuế / ghi tay gộp chung hai loại; phân biệt ở cột Thuế suất.
- Hàng thuế suất 8% xem chi tiết ở [[tax/vat-reduction]].
- Tổng bảng kê phải khớp TK 33311; kiểm ở [[tax/vat-reconcile]].

# Liên quan
- [[sales/invoices]], [[sales/returns]], [[tax/vat-in]], [[tax/vat-return]].`;

g['tax/vat-in'] = `# Màn này dùng để làm gì
Bảng kê hoá đơn, chứng từ hàng hoá, dịch vụ mua vào trong kỳ: người bán, giá trị chưa thuế, thuế suất, thuế GTGT đầu vào. Là căn cứ lập các chỉ tiêu mua vào của tờ khai 01/GTGT. Màn chỉ xem, không ghi sổ.

# Trước khi bắt đầu
- Ghi sổ hết hoá đơn mua, chi phí có thuế, phiếu chi, giấy báo nợ có dòng thuế của kỳ.
- Mã số thuế người bán lấy ở [[ap/suppliers]], hoặc ở dòng thuế nếu dòng có hoá đơn riêng.
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này), bấm Xem. Kỳ tính theo ngày hạch toán.
2. Xem nhãn tổng theo thuế suất ở đầu bảng.
3. Soát dòng thiếu số hoá đơn, mã số thuế, giá trị chưa thuế. Nhấp đúp để mở chứng từ.

# Đánh dấu mục đích sử dụng
1. Đơn vị có bán hàng không chịu thuế: nhấp chuột phải vào hoá đơn, chọn Dùng chung, phân bổ; Dùng cho hàng không chịu thuế; hoặc Không đủ điều kiện khấu trừ.
2. Nhiều hoá đơn: lọc bảng, chọn mục đích ở thanh trên, bấm Đánh dấu dòng đang lọc.
3. Xem kết quả và lập bút toán phần không được khấu trừ ở [[tax/vat-return]], nút Phân bổ, điều chỉnh. Hàng mua trả lại phải đánh dấu riêng, cùng mục đích với hoá đơn gốc. Cần quyền ghi sổ chứng từ.

# Nguồn số liệu
- Hoá đơn mua hàng và trả lại hàng mua (ghi âm), gộp theo chứng từ và thuế suất.
- Hàng nhập khẩu: cột Ký hiệu HĐ ghi Tờ khai HQ; số và ngày lấy theo tờ khai hải quan; giá trị = trị giá tính thuế + thuế nhập khẩu + thuế tiêu thụ đặc biệt + thuế bảo vệ môi trường.
- Hàng về trước, hoá đơn về sau: lên bảng kê theo chứng từ [[purchase/invoice-receipts]], không theo hoá đơn mua hàng ban đầu.
- Dòng ghi Nợ 133 trên chứng từ khác: phiếu chi, giấy báo nợ, phiếu kế toán, chi phí mua, thuế nhà thầu được khấu trừ. Giấy thanh toán nhiều người bán thì kê theo hoá đơn riêng từng dòng.
- Dòng ghi Có 133 có nhập thuế suất, ví dụ giảm giá hàng mua, được kê âm. Bút toán huỷ kê âm ở kỳ huỷ.
- Không lấy bút toán khấu trừ (KT) và kết chuyển (KC).

# Các ô / cột chính
- Thuế suất: KCT là không chịu thuế; "% · tay" và Ghi tay là dòng thuế hạch toán tay.
- Doanh số chưa thuế của dòng ghi tay: lấy giá trị chưa thuế nhập ở dòng thuế; chưa nhập thì bằng 0.

# Lưu ý
! Hoá đơn không đánh dấu mục đích sử dụng thì toàn bộ thuế vào chỉ tiêu [25] được khấu trừ.
! Soát thêm [[tax/noncash]] và [[tax/risky-purchases]] trước khi kê khai.
- Dòng ghi tay thiếu giá trị chưa thuế làm chỉ tiêu [23] thiếu; tờ khai có cảnh báo số chứng từ.

# Liên quan
- [[purchase/invoices]], [[purchase/returns]], [[tax/vat-out]], [[tax/vat-reconcile]], [[tax/vat-return]].`;

g['tax/vat-return'] = `# Màn này dùng để làm gì
Tính các chỉ tiêu chính của tờ khai thuế GTGT theo phương pháp khấu trừ (mẫu 01/GTGT, bản nháp) từ bảng kê bán ra, mua vào, rồi đối chiếu với sổ TK 3331, 133. Màn chỉ tính và xuất XML; lưu tờ khai, đánh dấu nộp, khai bổ sung làm ở [[tax/filings]].

# Trước khi bắt đầu
- Ghi sổ hết chứng từ của kỳ, soát [[tax/vat-out]], [[tax/vat-in]], [[tax/vat-reconcile]].
- Đánh dấu đã nộp tờ khai kỳ trước để [22] lấy đúng [43] kỳ trước.
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ (mặc định tháng này), bấm Xem. Tờ khai quý thì chọn đủ ba tháng.
2. Xử lý các dòng cảnh báo đỏ: thuế ghi tay thiếu thuế suất, thiếu giá trị chưa thuế, sổ khác tờ khai.
3. Bấm Bảng kê bán ra, Bảng kê mua vào để đối chiếu chi tiết; bảng kê mở đúng kỳ đang xem.
4. Bấm Phụ lục giảm thuế khi có hàng thuế suất 8%.
5. Bấm Xuất XML để lấy tệp, hoặc sang [[tax/filings]] để lưu tờ khai.

# Phân bổ, điều chỉnh
1. Đánh dấu hoá đơn dùng chung, dùng cho hàng không chịu thuế, không đủ điều kiện ở [[tax/vat-in]]; doanh thu không phải kê khai thuế ở [[tax/vat-out]].
2. Bấm Phân bổ, điều chỉnh (kỳ phải đúng một tháng hoặc một quý). Phần mềm tính tỷ lệ theo doanh thu của kỳ và số không được khấu trừ. Kỳ không có doanh thu: ghi tỷ lệ được khấu trừ và căn cứ rồi bấm Lưu tỷ lệ.
3. Còn số phải chuyển khỏi TK 133: chọn TK Nợ (chi phí, hàng tồn kho hoặc nguyên giá tài sản), TK Có 1331 hoặc 1332, bấm Lập bút toán. Làm trước khi chạy [[tax/period-end]]. Hoá đơn từ ngưỡng phải thanh toán không dùng tiền mặt mà không có chứng từ chuyển khoản: thuế không được khấu trừ cũng không được tính vào chi phí được trừ, khai thêm ở [[tax/cit]].
4. Tờ khai bổ sung đã nộp của kỳ trước: bấm Khai vào [37] hoặc [38] kỳ này. Số đó được bỏ khỏi [22] nên không tính hai lần.
5. Điều chỉnh khác (kết luận của cơ quan thuế, dự án đầu tư, đề nghị hoàn): chọn chỉ tiêu, nhập số tiền, lý do, bấm Thêm.

# Các chỉ tiêu
- [22]: lấy từ [43] của tờ khai kỳ liền trước đã nộp (lần khai sau cùng). Chưa có thì lấy dư Nợ TK 133 trước kỳ. Nguồn ghi ở dòng dưới tiêu đề.
- [23], [24]: giá trị và thuế trên bảng kê mua vào. [23a], [24a]: phần hàng nhập khẩu.
- [25] = [24] trừ phần không được khấu trừ, cộng điều chỉnh [25] nếu có. Thuế dùng chung được khấu trừ = thuế × (doanh thu chịu thuế + doanh thu không phải kê khai thuế) ÷ tổng ba loại doanh thu (chịu thuế, không phải kê khai, không chịu thuế). Kỳ kết thúc trước 20/06/2026 thì tử số chỉ gồm doanh thu chịu thuế.
- Kỳ không có doanh thu: quy định chỉ có tỷ lệ theo doanh thu của kỳ nên phần mềm không tự chọn. Giai đoạn đầu tư vừa cho hàng chịu thuế vừa cho hàng không chịu thuế: thuế của tài sản cố định tạm khấu trừ theo tỷ lệ doanh thu của phương án sản xuất, kinh doanh, điều chỉnh lại theo doanh thu thực tế trong 3 năm kể từ năm đầu có doanh thu (khoản 2 Điều 23 Nghị định 181/2025/NĐ-CP). Trường hợp khác nên hỏi cơ quan thuế và ghi số văn bản vào căn cứ. Kỳ phát sinh doanh thu thì tỷ lệ ghi tay tự hết tác dụng.
- [26]: bán ra không chịu thuế. [29]: thuế suất 0%. [30], [31]: 5%. [32], [33]: 8% và 10%.
- [32a]: không phải kê khai, tính nộp thuế. [32b], [34a]: chỉ tiêu của mẫu áp dụng từ kỳ tháng 7/2026, nhập ở Phân bổ, điều chỉnh.
- [27] = [29] + [30] + [32] + [32a] − [32b]; [28] = [31] + [33]; [34] = [26] + [27] + [34a]; [35] = [28].
- [36] = [35] − [25]. Lấy [36] − [22] + [37] − [38] − [39a]: dương thì vào [40a]; âm thì vào [41]. [40] = [40a] − [40b]; [43] = [41] − [42].

# Phần mềm tự kiểm tra
- Thuế không được khấu trừ chưa chuyển khỏi TK 133, hoặc số phân bổ đổi sau khi đã lập bút toán; kỳ không có doanh thu mà chưa ghi tỷ lệ phân bổ thì không lập tờ khai, không xuất XML được.
- Tờ khai bổ sung của kỳ cũ chưa được đưa vào kỳ nào; [40b], [42] lớn hơn mức tối đa.
- Thuế đầu ra ghi tay chưa nhập thuế suất: báo số chứng từ, tạm cộng vào [33].
- Thuế đầu vào ghi tay chưa nhập giá trị chưa thuế: báo [23] thiếu.
- So [28] với phát sinh TK 33311 và [25] với phát sinh TK 133, không tính bút toán khấu trừ (KT), kết chuyển (KC); riêng 33311 không tính thuế nhà thầu (NT). Chứng từ nộp thuế GTGT (Nợ 33311 / Có tiền) cũng không tính.
- Xuất XML chỉ cho đúng một tháng hoặc một quý; đơn vị phải có mã số thuế.

# Lưu ý
! Khi [22] lấy theo dư TK 133: phải chạy [[tax/period-end]] cho các tháng trước, nếu không [22] bị cao hơn thực tế.
! [37] làm giảm, [38] làm tăng số thuế còn được khấu trừ. Đừng nhập tay số đã có ở dòng gợi ý từ tờ khai bổ sung.
! Phần mềm phân bổ theo từng kỳ khai, không tự tính lại theo doanh thu cả năm. Nếu đơn vị phải điều chỉnh cuối năm thì nhập ở chỉ tiêu phù hợp, ghi rõ căn cứ.
! [42] chỉ giảm số chuyển kỳ sau trên tờ khai; hạch toán tiền hoàn thuế lập chứng từ riêng.
- Tệp XML chưa đối chiếu với lược đồ của mẫu mới áp dụng từ kỳ tháng 7/2026.
- XML tải ở màn này luôn là tờ khai lần đầu và không có thông tin cơ quan thuế. Tờ khai bổ sung tải ở [[tax/filings]].
- Tệp XML cần thử nhập vào phần mềm hỗ trợ kê khai trước khi nộp.

# Liên quan
- [[tax/filings]], [[tax/vat-reduction]], [[tax/vat-reconcile]], [[tax/payments]].`;

g['tax/vat-reduction'] = `# Màn này dùng để làm gì
Lập bản nháp phụ lục giảm thuế GTGT gửi kèm tờ khai 01/GTGT: các mặt hàng, dịch vụ thuế suất 10% đã bán với thuế suất 8% trong kỳ, giá trị chưa thuế và số thuế được giảm. Màn cũng soát mặt hàng áp dụng thuế suất không thống nhất. Không ghi sổ.

# Trước khi bắt đầu
- Hoá đơn bán, hàng trả lại đã ghi sổ, đúng thuế suất trên từng dòng.
- Dòng thuế 8% ghi tay phải nhập giá trị chưa thuế.
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ trùng với kỳ tờ khai (mặc định tháng này), bấm Xem.
2. Đọc cảnh báo, sửa chứng từ nếu cần rồi bấm Xem lại.
3. Xem Theo mặt hàng để lập phụ lục; Theo chứng từ để dò từng hoá đơn. Nhấp đúp một chứng từ để mở.
4. Bấm Tờ khai 01/GTGT để chuyển sang [[tax/vat-return]] cùng kỳ.

# Các ô / cột chính
- Thuế suất quy định 10%, Thuế suất sau giảm 8%.
- Thuế GTGT được giảm = Giá trị chưa thuế × 2%, làm tròn đồng.
- Thuế 8% đã ghi: thuế thực tế trên chứng từ.
- Số CT: số chứng từ có mặt hàng đó.
- Nguồn (Theo chứng từ): Hoá đơn bán, Hàng trả lại (ghi âm), Dòng thuế ghi tay.
- Dòng thuế ghi tay: Có 33311 cộng; dòng ghi giảm có thuế suất (Nợ 33311) trừ; bút toán huỷ trừ lại dòng của chứng từ gốc ở kỳ huỷ.

# Phần mềm tự kiểm tra
- Một mặt hàng trong kỳ bán cả 8% và 10%: nhắc kiểm tra có thuộc diện được giảm không.
- Thuế đã ghi khác giá trị × 8% quá sai số làm tròn: nhắc tên mặt hàng.
- Chứng từ 8% sau ngày cuối chính sách ghi trong phần mềm (hiện là 31/12/2026): nhắc kiểm tra văn bản gia hạn.
- Dòng thuế 8% ghi tay chưa nhập giá trị chưa thuế: chưa tính được số thuế được giảm.
- Kỳ lập phụ lục tối đa một năm; Từ ngày không sau Đến ngày.

# Lưu ý
! Phần mềm không tự biết mặt hàng có được giảm thuế hay không, chỉ theo thuế suất ghi trên hoá đơn. Kế toán tự đối chiếu danh mục không được giảm.
! Ngày cuối chính sách và mức 10% → 8% nằm trong phần mềm, không sửa được trên màn. Xem giá trị đang dùng ở [[sys/legal-params]]; có văn bản gia hạn thì báo người quản trị cập nhật phần mềm.
- Bảng Theo mặt hàng và Theo chứng từ đều đã trừ bút toán huỷ và dòng ghi giảm thuế 8%, nên tổng hai cách xem bằng nhau.
- Phụ lục là bản nháp; xuất bảng ra Excel bằng nút xuất của lưới.

# Liên quan
- [[tax/vat-out]], [[tax/vat-return]], [[tax/filings]], [[sales/invoices]].`;

g['tax/vat-reconcile'] = `# Màn này dùng để làm gì
So tiền thuế GTGT trên sổ cái với bảng kê, theo từng tháng và từng chứng từ: thuế đầu ra TK 33311 với bảng kê bán ra, thuế đầu vào TK 133 với bảng kê mua vào. Làm trước khi lập tờ khai để tìm chứng từ hạch toán thuế sai hoặc thiếu. Màn không ghi sổ.

# Trước khi bắt đầu
- Ghi sổ hết chứng từ của kỳ ([[gl/post-batch]]); chứng từ nháp không được xét.
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ (mặc định quý này), bấm Xem.
2. Xem dòng dưới tiêu đề: ghi khớp, hoặc số chứng từ lệch.
3. Bảng trên: tháng nào có số sổ cái tô đỏ là lệch bảng kê.
4. Bảng Chứng từ lệch: đọc cột Nguyên nhân, nhấp đúp để mở chứng từ và sửa.
5. Bấm Xem lại đến khi hết chứng từ lệch, rồi mới khấu trừ và lập tờ khai.

# Các ô / cột chính
- Bảng kê: thuế theo [[tax/vat-out]] hoặc [[tax/vat-in]].
- Sổ cái: đầu ra là Có trừ Nợ TK 33311; đầu vào là Nợ trừ Có TK 133. Không tính bút toán khấu trừ (KT), kết chuyển (KC); đầu ra không tính thuế nhà thầu nước ngoài (NT).
- Chênh lệch = Sổ cái − Bảng kê.

# Nguyên nhân thường gặp
- Có hạch toán thuế nhưng không lên bảng kê: ví dụ dòng ghi giảm thuế (Nợ 33311 hoặc Có 133) chưa nhập thuế suất. Mở chứng từ nhập thuế suất, giá trị chưa thuế cho dòng thuế.
- Có trên bảng kê nhưng sổ cái không có thuế: thuế trên hoá đơn không được ghi vào TK 33311, 133.
- Tiền thuế sổ cái khác bảng kê: số thuế hạch toán khác số thuế trên dòng hàng.

# Lưu ý
! Dòng Nợ 33311 / Có tiền không có thuế suất và số hoá đơn được hiểu là nộp thuế: không tính là lệch, tổng hiện ở dòng dưới tiêu đề. Trả lại tiền thuế cho khách bằng tiền mặt, ngân hàng thì phải nhập thuế suất và giá trị chưa thuế ở dòng thuế.
- Kỳ và tháng đều tính theo ngày hạch toán.
- Khớp ở đây chỉ nghĩa là sổ cái bằng bảng kê; vẫn phải soát số hoá đơn, mã số thuế, điều kiện khấu trừ.

# Liên quan
- [[tax/vat-return]], [[tax/noncash]], [[tax/period-end]], [[gl/account-ledger]].`;

g['tax/noncash'] = `# Màn này dùng để làm gì
Tìm hoá đơn mua có thuế GTGT (hoá đơn mua hàng, dòng thuế Nợ 133 trên phiếu chi, giấy báo nợ, chi phí mua chịu Nợ 133 / Có 331), tổng thanh toán từ ngưỡng trở lên, đã trả bằng tiền mặt hoặc chưa trả hết. Phần mềm ước tính phần thuế GTGT có thể không được khấu trừ để kế toán xử lý trước khi kê khai. Màn không ghi sổ.

# Trước khi bắt đầu
- Ngưỡng mặc định: ô Hoá đơn mua phải thanh toán không dùng tiền mặt từ (đ) ở [[sys/settings]], đã gồm thuế.
- Đối trừ tiền trả với từng hoá đơn ở [[ap/settlements]]; chưa đối trừ thì hoá đơn hiện là chưa thanh toán.
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ (mặc định quý này, theo ngày hạch toán của hoá đơn).
2. Sửa ô Từ … đồng nếu muốn thử ngưỡng khác; để trống thì theo Tuỳ chọn đơn vị. Bấm Xem.
3. Bỏ tích Chỉ hoá đơn cần lưu ý để xem cả hoá đơn đã chuyển khoản đủ.
4. Nhấp đúp để mở chứng từ của hoá đơn; xem cột Chứng từ thanh toán để biết phiếu đã trả.

# Các ô / cột chính
- Chuyển khoản: giấy báo nợ đã đối trừ, hoặc hoá đơn ghi thẳng Có TK 112.
- Tiền mặt: phiếu chi đã đối trừ, hoặc hoá đơn ghi thẳng Có TK 111.
- Bù trừ / khác: đối trừ bằng chứng từ khác, ví dụ phiếu kế toán bù trừ công nợ, trả lại hàng.
- Qua tạm ứng: dòng thuế ghi Có TK 141 (nhân viên trả người bán bằng tiền tạm ứng). Phần mềm không biết nhân viên trả bằng cách nào nên chỉ nhắc xem chứng từ.
- Chưa trả = tổng thanh toán trừ các phần trên.
- Thuế có thể không được khấu trừ = Thuế GTGT × tỷ lệ phần trả tiền mặt trên tổng thanh toán.
- Tình trạng: Có trả tiền mặt (tô màu), Chưa thanh toán hết, Trả qua tạm ứng — kiểm chứng từ, Đã chuyển khoản / bù trừ.
- Cùng ngày, cùng người bán: chỉ có số khi hoá đơn dưới ngưỡng nhưng tổng các hoá đơn cùng ngày hoá đơn, cùng người bán (theo MST, không có MST thì theo tên) từ ngưỡng trở lên.
- Dòng thuế trên phiếu chi tính là trả tiền mặt, trên giấy báo nợ là chuyển khoản; có hoá đơn riêng trên dòng thì kê theo hoá đơn đó.
- Chi phí mua chịu: dòng thuế Nợ 133 / Có 331 trên phiếu kế toán, chứng từ chi phí mua hàng, chứng từ nhận hoá đơn về sau. Số đã trả lấy theo đối trừ (hoá đơn về sau: đối trừ với hoá đơn mua gốc). Một chứng từ có nhiều hoá đơn hoặc khoản phải trả khác của cùng người bán thì số đã trả chia theo tỷ lệ tổng thanh toán. Dòng ghi Có 111 tính là tiền mặt, Có 112 là chuyển khoản.
- Tổng thanh toán của dòng thuế = giá chưa thuế ghi trên dòng + tiền thuế; chưa ghi giá chưa thuế thì tổng thiếu phần đó.

# Lưu ý
! Phần mềm không tự giảm thuế đầu vào trên [[tax/vat-return]]. Phần không đủ điều kiện phải do kế toán điều chỉnh.
! Trả qua nhân viên vẫn được khấu trừ khi có quy chế / uỷ quyền, nhân viên trả người bán không dùng tiền mặt và đơn vị hoàn lại cho nhân viên không dùng tiền mặt. Lưu sao kê của nhân viên kèm hoá đơn.
- Chi phí mua khai ngay trong hoá đơn mua hàng: tiền trả bên vận chuyển, bốc xếp không tính là tiền trả người bán hàng; cùng người bán thì chia theo tỷ lệ. Chi phí có thuế GTGT phải lập ở [[purchase/costs]].
- Dòng thuế ghi Có tài khoản khác 331, 111, 112, 141 không hiện ở đây; soát riêng ở [[tax/vat-in]].
- Hoá đơn cộng cùng ngày chỉ để nhắc xem xét thuế GTGT; gợi ý loại chi phí khi tính thuế TNDN vẫn xét từng hoá đơn từ ngưỡng.
- Hoá đơn chưa trả chưa tính là rủi ro; khi đến hạn phải trả không dùng tiền mặt.
- Phần chi phí trả tiền mặt tương ứng được gợi ý loại khi tính thuế TNDN ở [[tax/cit]], nút Gợi ý từ sổ sách.

# Liên quan
- [[ap/invoice-payments]], [[ap/settlements]], [[cash/payments]], [[cash/bank-debit]], [[tax/vat-in]].`;

g['tax/no-invoice'] = `# Màn này dùng để làm gì
Lập bảng kê hàng hoá, dịch vụ mua vào không có hoá đơn (mẫu 01/TNDN), ví dụ mua của cá nhân trực tiếp bán ra. Phần mềm gom từ chứng từ đã ghi sổ theo kỳ và in ra PDF để ký, lưu hồ sơ chi phí. Màn không ghi sổ.

# Trước khi bắt đầu
- Khai người bán ở [[ap/suppliers]]: tên, địa chỉ, số CCCD / CMND.
- Ghi sổ chứng từ mua, phiếu chi, giấy báo nợ, phiếu kế toán của kỳ.
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn kỳ (mặc định quý này, theo ngày chứng từ), bấm Xem.
2. Soát các dòng Số CCCD / CMND ghi Chưa có; bổ sung ở danh mục nhà cung cấp rồi bấm Xem lại.
3. Nhấp đúp để mở chứng từ. Nếu thực ra có hoá đơn thì nhập số hoá đơn, dòng sẽ tự rời bảng kê.
4. Nhập Nơi thu mua (để trống lấy địa chỉ đơn vị), Người phụ trách.
5. Bấm In bảng kê để lấy tệp PDF khổ A4 ngang.

# Chứng từ nào lên bảng kê
- Hoá đơn mua hàng không có số hoá đơn, trừ hàng nhập khẩu và chứng từ chọn nhận hàng trước, hoá đơn về sau. Gồm cả chi phí mua của cùng người bán.
- Chứng từ chi phí mua hàng không có số hoá đơn.
- Phiếu chi, giấy báo nợ, phiếu kế toán ghi Nợ hàng tồn kho, tài sản hoặc chi phí (TK 15x, 21x, 24x, 6xx, 811) cho đối tượng có số CCCD, không dòng nào có hoá đơn.

# Các ô / cột chính
- Tổng giá thanh toán: gồm cả thuế nếu chứng từ có thuế.
- Đơn giá: theo dòng hàng; dòng chi phí không có số lượng, đơn giá.
- Số CCCD / CMND: chứng từ mua hàng chưa có CCCD thì lấy mã số thuế của người bán.

# Lưu ý
! Phiếu chi, giấy báo nợ, phiếu kế toán mà đối tượng chưa khai số CCCD sẽ không lên bảng kê. Khai CCCD trước rồi bấm Xem lại.
- Kỳ ở màn này theo ngày chứng từ, khác các bảng kê thuế GTGT (theo ngày hạch toán).
- Bảng kê chỉ gom số liệu; chi phí có được trừ hay không do kế toán xét theo hồ sơ. Phần không được trừ khai ở [[tax/cit]].

# Liên quan
- [[purchase/invoices]], [[purchase/costs]], [[cash/payments]], [[cash/bank-debit]], [[gl/journal-vouchers]].`;

g['tax/cit'] = `# Màn này dùng để làm gì
Tính thuế TNDN tạm nộp theo quý trên số luỹ kế từ đầu năm và lập bút toán ghi nhận. Phần mềm lấy lợi nhuận kế toán trước thuế, cộng trừ các khoản điều chỉnh bạn khai, nhân thuế suất, rồi trừ số đã ghi TK 8211. Các khoản điều chỉnh ở đây cũng dùng cho quyết toán năm.

# Trước khi bắt đầu
- Ghi sổ hết doanh thu, chi phí, khấu hao, phân bổ, giá vốn của quý ([[gl/period-end]]).
- Đặt Thuế suất TNDN (%) ở [[sys/settings]].
- Quyền: xem báo cáo để tính; sửa chứng từ để khai điều chỉnh, lỗ; ghi sổ chứng từ để lập bút toán.

# Các bước thực hiện
1. Chọn Năm, Đến hết quý; sửa Thuế suất nếu cần, bấm Tính.
2. Bấm Gợi ý từ sổ sách, nhận các khoản đúng là phải điều chỉnh.
3. Bấm Thêm điều chỉnh để khai khoản khác: Quý, Loại, Nội dung, Số tiền, TK liên quan.
4. Bấm Lỗ được chuyển để khai lỗ các năm trước; sau đó thêm điều chỉnh loại Chuyển lỗ các năm trước.
5. Xem dòng Cần ghi nhận thêm, bấm Lập bút toán. Phiếu kế toán ngày cuối quý được ghi sổ ngay: Nợ 8211 / Có 3334; nếu phải giảm thì ghi ngược lại.

# Cách tính
- Thu nhập chịu thuế = lợi nhuận kế toán trước thuế luỹ kế (chỉ tiêu 50 của [[gl/fs-b02]]) + điều chỉnh tăng − điều chỉnh giảm.
- Thu nhập tính thuế = thu nhập chịu thuế − thu nhập miễn thuế − lỗ được chuyển.
- Cần ghi nhận = thuế luỹ kế − số đã ghi TK 8211 từ đầu năm, không tính bút toán kết chuyển.

# Gợi ý từ sổ sách
- Khoản phạt: Nợ 635, 641, 642, 811 có diễn giải phạt, chậm nộp, vi phạm → chi phí không được trừ.
- Hoá đơn mua từ ngưỡng trở lên trả bằng tiền mặt ([[tax/noncash]]) → chi phí không được trừ.
- Cổ tức, lợi nhuận được chia (Có 515) → thu nhập miễn thuế.

# Phần mềm tự kiểm tra
- Thuế suất phải lớn hơn 0 và không quá 50%.
- Nội dung điều chỉnh bắt buộc; số tiền lớn hơn 0, không lẻ đồng.
- Lỗ chuyển theo năm phát sinh, năm cũ trước, tối đa 5 năm; phần vượt số lỗ còn được chuyển không được trừ.
- Không còn chênh lệch thì không cho lập bút toán.
- Dòng do [[tax/related-party]] chuyển sang không sửa, xoá tại đây.

# Lưu ý
! Lập bút toán trước khi chạy Kết chuyển lãi lỗ tháng cuối quý; đã kết chuyển rồi thì chạy lại ở [[gl/period-end]].
! Gợi ý chỉ dò theo tài khoản và từ khoá. Kế toán phải tự xét từng khoản và bổ sung khoản phần mềm không tìm ra.
- Khai lỗ trong hộp Lỗ được chuyển chưa làm giảm thuế; phải có thêm dòng điều chỉnh Chuyển lỗ các năm trước.
- Khai chuyển nhiều hơn thu nhập của năm thì chỉ phần trừ được là đã chuyển; phần còn lại tự sang năm sau, trong 5 năm. Sửa số liệu năm cũ thì các năm sau tính lại. Năm chưa dùng phần mềm trọn năm: lấy số đã khai.
- Số tính luỹ kế nên quý sau tự bù trừ sai lệch của quý trước. Đổi thuế suất trên màn chỉ dùng cho lần tính đó.

# Liên quan
- [[tax/cit-annual]], [[tax/related-party]], [[tax/payments]], [[sys/legal-params]].`;

g['tax/cit-annual'] = `# Màn này dùng để làm gì
Lập bản nháp hồ sơ quyết toán thuế TNDN năm: Tờ khai 03/TNDN, phụ lục 03-1A (kết quả kinh doanh), 03-2A (chuyển lỗ). Màn còn so số đã tạm nộp với tỷ lệ tối thiểu, lập bút toán chênh lệch quyết toán và ghi nhận lỗ để chuyển năm sau.

# Trước khi bắt đầu
- Chạy xong các bước cuối kỳ của cả năm, soát [[gl/fs-b02]].
- Khai điều chỉnh tăng, giảm, chuyển lỗ ở [[tax/cit]] (nút Điều chỉnh mở màn này).
- Có giao dịch liên kết thì chốt [[tax/related-party]] trước.
- Đặt Thuế suất TNDN và TNDN tạm nộp 4 quý tối thiểu (% số quyết toán) ở [[sys/settings]].
- Quyền: xem báo cáo; ghi nhận lỗ cần sửa chứng từ; lập bút toán cần ghi sổ chứng từ.

# Các bước thực hiện
1. Chọn Năm quyết toán, thuế suất, bấm Tính lại. Từ tháng 1 đến tháng 4 màn mở sẵn năm trước.
2. Đọc các cảnh báo, xem ba thẻ Tờ khai 03/TNDN, PL 03-1A, PL 03-2A.
3. Sai số thì sửa chứng từ hoặc bấm Điều chỉnh, rồi Tính lại.
4. Năm lỗ thì bấm Ghi nhận lỗ năm nay để năm sau được chuyển.
5. Bấm Lập bút toán chênh lệch: phiếu kế toán ngày 31/12, Nợ 8211 / Có 3334, hoặc ngược lại khi quyết toán thấp hơn số đã ghi.
6. Chạy lại Kết chuyển lãi lỗ tháng 12 ở [[gl/period-end]], rồi bấm Excel hoặc PDF để lấy hồ sơ.

# Các chỉ tiêu chính
- A1: lợi nhuận kế toán trước thuế. B2, B4, B6, B7: các khoản tăng; B11: các khoản giảm, lấy từ điều chỉnh đã khai.
- C2: thu nhập miễn thuế. C3a: lỗ được chuyển. D: thuế TNDN phải nộp theo quyết toán.
- E: số đã tạm nộp, lấy chứng từ Nợ 3334 / Có 111, 112 từ sau hạn quý 4 năm trước đến hạn quý 4 năm quyết toán (30/01 năm sau). Hạn trùng thứ bảy, chủ nhật hoặc ngày nghỉ khai ở tuỳ chọn thì lùi sang ngày làm việc kế tiếp.
- E2, E3, G2, G3: dòng chuyển nhượng bất động sản và thuế khác, hiện để 0; G = G1 + G2 + G3.
- G = D − E: còn phải nộp hoặc nộp thừa.
- I: phần tạm nộp thiếu so với tỷ lệ tối thiểu; lớn hơn 0 là thiếu.

# Phần mềm tự kiểm tra
- Có tiền nộp TK 3334 chưa ghi kỳ; có tạm nộp quý nộp sau hạn quý 4 (không tính vào E).
- A1 khác lợi nhuận trên PL 03-1A; số chuyển lỗ khai lớn hơn số trừ được (phụ lục 03-2A luôn lấy số thực trừ, bằng C3a).
- Tạm nộp bốn quý thấp hơn tỷ lệ tối thiểu.
- TK 8211 đã ghi khác số quyết toán.
- Có giao dịch liên kết nhưng chưa chốt kê khai.
- Mỗi năm chỉ lập một bút toán chênh lệch; muốn lập lại phải xoá phiếu cũ.

# Lưu ý
! Chứng từ đã ghi kỳ ở [[tax/payments]]: E chỉ lấy tiền tạm nộp các quý của năm quyết toán, không lấy tiền nộp quyết toán năm trước và thuế nhà thầu. Chứng từ chưa ghi kỳ vẫn tính theo ngày nộp và có cảnh báo: ghi đủ kỳ trước khi khai chính thức.
- Các chỉ tiêu phần mềm chưa theo dõi hiện bằng 0, ví dụ B3, B5, B9, B10, C9, C11, C15. Có phát sinh thì nhập tay khi khai chính thức.
- Ghi nhận lỗ năm nay ghi đè số lỗ đã khai của cùng năm.

# Liên quan
- [[tax/cit]], [[tax/related-party]], [[tax/payments]], [[gl/close-checklist]].`;

g['tax/related-party'] = `# Màn này dùng để làm gì
Theo dõi các bên có quan hệ liên kết, gom giao dịch với họ từ sổ sách và lập kê khai năm (Phụ lục I, phần mềm làm theo Nghị định 255/2026/NĐ-CP, từ năm 2026). Phần mềm tính phần tăng thu nhập do xác định lại giá và chi phí lãi vay vượt mức khống chế, rồi chuyển sang quyết toán thuế TNDN khi bạn chốt. Màn không lập bút toán.

# Trước khi bắt đầu
- Khai nhà cung cấp, khách hàng của các bên liên kết ở [[ap/suppliers]], [[ar/customers]].
- Khoản vay không thuộc diện khống chế thì đánh dấu ở [[cash/loan-contracts]].
- Ghi sổ xong cả năm, gồm chi phí lãi vay, khấu hao.
- Quyền: xem báo cáo để xem; sửa chứng từ để khai, lưu, chốt.

# Khai bên liên kết
1. Mở thẻ Bên liên kết, thêm mới: Mã, Tên, Quốc gia, Mã số thuế hoặc lý do không có.
2. Tích ít nhất một Hình thức quan hệ (A–M), nhập Hiệu lực từ / đến, thuế suất TNDN của bên đó.
3. Gắn các đối tượng công nợ của bên này. Mỗi đối tượng chỉ thuộc một bên liên kết.

# Thiết lập
1. Mở thẻ Thiết lập, soát tỷ lệ khống chế chi phí lãi vay, số năm được chuyển, các ngưỡng miễn trừ.
2. Soát tài khoản chi phí lãi vay, lãi tiền gửi, tài khoản đối ứng bán ra, mua vào và cách xếp tài khoản vào dòng Mục III. Bấm Lưu thiết lập.
3. Nhập chi phí lãi vay chưa được trừ của các năm trước, bấm Lưu số đầu kỳ.

# Kê khai năm
1. Mở thẻ Kê khai năm, chọn Năm, bấm Tính lại.
2. Mục II: xem phần mềm gợi ý điều kiện miễn trừ, tự tích trường hợp áp dụng.
3. Mục III: nhấp đúp một dòng để nhập Giá trị theo hồ sơ và phương pháp xác định giá.
4. Bấm Giao dịch theo sổ để dò chứng từ. Xếp sai dòng thì bấm Chỉnh phân loại, chọn dòng đúng hoặc Không tính vào kê khai, kèm lý do từ 10 ký tự. Nút Giao dịch không tính liệt kê các giao dịch đang bị loại.
5. Nhập các chỉ tiêu Mục IV, bấm Lưu, rồi Chốt → 03/TNDN. Lấy hồ sơ bằng nút Excel, PDF.

# Cách tính chi phí lãi vay
- Mức trần = tỷ lệ khống chế (mặc định 30%) × (lợi nhuận thuần + lãi vay − lãi tiền gửi + khấu hao).
- Lãi vay thuần = chi phí lãi vay, trừ phần của khoản vay không áp dụng, trừ lãi tiền gửi, cho vay.
- Phần vượt trần vào B4 và được chuyển sang các năm sau (mặc định 5 năm). Năm còn dư trần thì trừ dần số cũ vào B11, năm cũ trước.

# Phần mềm tự kiểm tra
- Chốt chỉ khi đã lưu và điều kiện miễn trừ đã tích khớp số liệu. Riêng thoả thuận trước về giá do kế toán tự xác nhận.
- Chốt theo thứ tự năm; năm sau đã chốt thì không bỏ chốt năm trước.
- Đã lập bút toán quyết toán năm thì không chốt, bỏ chốt được.
- Số liệu thay đổi sau khi chốt thì có cảnh báo.

# Lưu ý
! Chốt tạo các dòng điều chỉnh quý 4 ở [[tax/cit]] cho B4, B6, B11. Chốt trước khi lập bút toán chênh lệch ở [[tax/cit-annual]].
! Tỷ lệ, số năm và ngưỡng ở thẻ Thiết lập là giá trị phần mềm đang dùng, cần soát lại khi quy định đổi.
- Giao dịch chỉ lấy được khi đối tượng trên chứng từ đã gắn với bên liên kết và còn hiệu lực.
- Bỏ chốt phải nhập lý do. Năm trước 2026 không lập được ở màn này.

# Liên quan
- [[tax/cit-annual]], [[tax/cit]], [[cash/loan-contracts]], [[sys/legal-params]].`;

g['tax/excise'] = `# Màn này dùng để làm gì
Tính thuế tiêu thụ đặc biệt (TTĐB) của hàng bán ra, phần thuế TTĐB của nguyên liệu được khấu trừ và tổng hợp thuế xuất khẩu theo kỳ. Dùng để lập bản nháp tờ khai 01/TTĐB, lập bút toán khấu trừ và đối chiếu với TK 3332, 3333.

# Trước khi bắt đầu
- Nhập thuế suất TTĐB ở mặt hàng ([[inventory/items]]) và kiểm tra trên dòng hoá đơn bán.
- Muốn khấu trừ thuế nguyên liệu: khai định mức ở [[costing/boms]] và nhập thuế TTĐB trên hoá đơn mua nguyên liệu.
- Ghi sổ hết chứng từ của kỳ.
- Quyền: xem báo cáo; lập và xoá bút toán khấu trừ cần ghi sổ chứng từ.

# Các bước thực hiện
1. Chọn kỳ (mặc định tháng này), bấm Xem.
2. Đọc các cảnh báo, soát bảng theo mặt hàng và Bảng kê hoá đơn.
3. Chọn đúng một tháng, bấm Lập bút toán khấu trừ. Phiếu kế toán ngày cuối tháng được ghi sổ ngay: Nợ 3332 / Có 632.
4. Số liệu thay đổi sau đó thì bấm Lập lại; muốn bỏ thì bấm nút thùng rác.
5. Bấm Xuất XML để lấy tệp nháp 01/TTĐB (đúng một tháng, có hàng chịu thuế).
6. Nộp thuế ở [[tax/payments]].

# Các ô / cột chính
- Doanh số chưa GTGT: giá bán đã gồm thuế TTĐB, chưa gồm thuế GTGT.
- Giá tính thuế = Doanh số chưa GTGT − thuế TTĐB.
- Thuế TTĐB: theo thuế suất trên dòng hoá đơn.
- Được khấu trừ: thuế TTĐB của nguyên liệu tương ứng số hàng đã bán.
- Phải nộp = Thuế TTĐB − Được khấu trừ.
- TTĐB khâu nhập khẩu: chỉ để tham khảo, không cộng vào số phải nộp của bảng này.

# Cách tính phần được khấu trừ
- Lấy lượng hàng bán × định mức (gồm hao hụt) có hiệu lực tại ngày bán.
- Nguyên liệu tính theo lô mua trước dùng trước. Tồn đầu kỳ và lô mua không có thuế TTĐB không được khấu trừ.
- Số khấu trừ không vượt thuế TTĐB của dòng hàng.

# Phần mềm tự kiểm tra
- TK 3332, 3333 trên sổ khác bảng kê.
- Lượng nguyên liệu mua vào không đủ so với định mức.
- Số khấu trừ tính lại khác bút toán đã lập.
- Kỳ đã khoá sổ thì không lập, không xoá bút toán.

# Lưu ý
! Phiếu kế toán khấu trừ chỉ lập lại hoặc xoá tại màn này, không sửa ở [[gl/journal-vouchers]].
! Bút toán ghi giảm TK 632. Lập trước khi chạy Kết chuyển lãi lỗ; đã kết chuyển thì chạy lại.
- Thuế suất lấy từ hoá đơn, phần mềm không tự đổi theo quy định mới. Sửa ở mặt hàng không làm đổi hoá đơn đã lập.
- Tệp XML là bản nháp, cần thử nhập trước khi nộp.

# Liên quan
- [[sales/invoices]], [[purchase/invoices]], [[costing/boms]], [[gl/period-end]], [[tax/calendar]].`;

g['tax/resource'] = `# Màn này dùng để làm gì
Lập tờ khai thuế tài nguyên từng tháng: loại tài nguyên khai thác, sản lượng, giá tính thuế, thuế suất. Khi lưu, phần mềm ghi sổ luôn phiếu kế toán chi phí thuế tài nguyên và theo dõi số phải nộp.

# Trước khi bắt đầu
- Có sản lượng khai thác trong tháng và giá tính thuế theo bảng giá của Uỷ ban nhân dân tỉnh.
- Tháng cần lập chưa khoá sổ.
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để lập, sửa, xoá.

# Các bước thực hiện
1. Bấm Lập tờ khai tháng, chọn tháng, năm.
2. Thêm từng loại tài nguyên: ĐVT, Sản lượng, Giá tính thuế, Thuế suất %, Vụ việc nếu cần theo dõi.
3. Kiểm tra cột Thuế phải nộp. Để trống thì phần mềm tự tính; có thể gõ số khác.
4. Nhập TK chi phí nếu khác 6278, rồi lưu. Phiếu kế toán ngày cuối tháng được ghi sổ: Nợ TK chi phí / Có 3336.
5. Bấm chuột phải vào tờ khai để Sửa, Xoá hoặc Xuất XML 01/TAIN.
6. Nộp tiền ở [[tax/payments]], chọn loại Thuế tài nguyên.

# Các ô / cột chính
- Thuế phải nộp = Sản lượng × Giá tính thuế × Thuế suất.
- TK chi phí: để trống là 6278.
- Hạn nộp: ngày 20 tháng sau; trùng thứ bảy, chủ nhật hoặc ngày nghỉ khai ở [[sys/settings]] thì lùi sang ngày làm việc kế tiếp.
- Vụ việc: ghi vào dòng chi phí của phiếu kế toán, giữ nguyên khi sửa tờ khai.
- Phiếu kế toán: số chứng từ đã ghi sổ của tờ khai.

# Phần mềm tự kiểm tra
- Loại tài nguyên, đơn vị tính bắt buộc; sản lượng lớn hơn 0, tối đa 3 số lẻ.
- TK chi phí không được là TK 333 hoặc TK tiền (11x).
- Mỗi tháng một tờ khai, tối đa 200 dòng.
- Kỳ đã khoá sổ thì không lập, sửa, xoá.

# Lưu ý
! Sửa tờ khai là thay luôn phiếu kế toán cũ. Phiếu này không sửa, xoá ở [[gl/journal-vouchers]].
! Thuế suất và giá tính thuế do kế toán nhập; phần mềm không có sẵn biểu thuế. Soát lại khi bảng giá hoặc thuế suất đổi.
- Tháng không khai thác thì màn này không tạo tờ khai.
- Tệp XML là bản nháp, cần thử nhập trước khi nộp.

# Liên quan
- [[tax/payments]], [[tax/calendar]], [[costing/run]], [[gl/period-end]].`;

g['tax/contractor'] = `# Màn này dùng để làm gì
Ghi nhận thuế nhà thầu nước ngoài (thuế GTGT và TNDN nộp thay) cho từng lần thanh toán hoặc phải trả, hạch toán tự động và tổng hợp bản nháp tờ khai 01/NTNN. Thuế GTGT nộp thay có thể được khấu trừ ngay hoặc khi đã nộp thuế.

# Trước khi bắt đầu
- Khai nhà thầu là nhà cung cấp ở [[ap/suppliers]].
- Khai ngoại tệ, tỷ giá ở [[cash/currencies]].
- Xác định hợp đồng theo giá đã gồm thuế hay giá thực nhận.
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để thêm, xoá, ghi khấu trừ.

# Thêm khoản thuế nhà thầu
1. Bấm Thêm, nhập Ngày, Nhà thầu, Số hợp đồng, Diễn giải.
2. Chọn Ngành nghề. Phần mềm điền sẵn tỷ lệ % GTGT và TNDN, sửa được cho từng khoản.
3. Chọn giá đã gồm thuế hoặc giá thực nhận, nhập Loại tiền, Tỷ giá, số tiền.
4. Nhập TK chi phí (mặc định 6427). Nếu thuế GTGT nộp thay được khấu trừ thì tích ô tương ứng và chọn Thời điểm khấu trừ.
5. Xem số thuế tính thử rồi lưu. Chứng từ thuế nhà thầu được ghi sổ ngay.

# Ghi khấu trừ khi đã nộp thuế
1. Chọn dòng có trạng thái Chờ nộp thuế, bấm Ghi khấu trừ.
2. Nhập Ngày nộp, Số chứng từ nộp thuế. Phần mềm ghi Nợ 1331 / Có 331 tại ngày nộp và đưa vào [[tax/vat-in]].
3. Ghi nhầm thì bấm Bỏ khấu trừ.

# Cách tính
- Giá đã gồm thuế: thuế GTGT = số tiền × tỷ lệ GTGT; thuế TNDN = (số tiền − thuế GTGT) × tỷ lệ TNDN.
- Giá thực nhận: quy ngược về doanh thu tính thuế TNDN = số tiền ÷ (1 − tỷ lệ TNDN), rồi doanh thu tính thuế GTGT = số đó ÷ (1 − tỷ lệ GTGT).

# Bút toán
- Nợ TK chi phí / Có 331: giá trị hợp đồng. Thuế GTGT được khấu trừ ngay thì tách Nợ 1331 / Có 331.
- Nợ 331 / Có 33311: thuế GTGT nộp thay. Nợ 331 / Có 3334: thuế TNDN nộp thay.
- TK 331 còn lại đúng số phải trả cho nhà thầu.

# Lưu ý
! Tỷ lệ theo ngành nghề là giá trị gợi ý sẵn trong phần mềm. Kiểm tra với hợp đồng và quy định đang áp dụng trước khi lưu.
! Thuế GTGT nộp thay không nằm trong thuế đầu ra của [[tax/vat-return]], nhưng cùng ghi TK 33311. Bước khấu trừ ở [[tax/period-end]] để riêng phần chưa nộp, không bù trừ với thuế đầu vào.
- Bút toán đã ghi chi phí và phải trả nhà thầu; không lập thêm hoá đơn mua cho cùng giá trị.
- Theo dõi hạn và nộp ở [[tax/payments]], loại Thuế GTGT / TNDN nhà thầu nước ngoài. Khi nộp phải chọn đúng loại này, nếu không tiền nộp bị tính cho thuế của đơn vị.
- Xoá khoản sẽ xoá luôn chứng từ. Kỳ đã khoá sổ thì không xoá được.
- Nút Tờ khai 01/NTNN in bản nháp PDF, gộp theo nhà thầu, hợp đồng, ngành nghề, tỷ lệ.

# Liên quan
- [[ap/suppliers]], [[ap/ledger]], [[tax/vat-in]], [[tax/payments]], [[cash/bank-debit]].`;

g['tax/payments'] = `# Màn này dùng để làm gì
Theo dõi từng loại thuế phải nộp theo kỳ: phát sinh, đã nộp, còn nợ, hạn nộp, quá hạn và tiền chậm nộp ước tính. Lập chứng từ nộp thuế và ghi nhận tiền chậm nộp ngay tại màn. Số liệu tính từ các tài khoản 333 trên sổ.

# Trước khi bắt đầu
- Chạy Khấu trừ thuế GTGT của kỳ ở [[tax/period-end]]; nếu chưa, số thuế GTGT phải nộp chưa trừ thuế đầu vào.
- Lập bút toán thuế TNDN ở [[tax/cit]], [[tax/cit-annual]].
- Đặt Kỳ kê khai thuế GTGT và ngày nghỉ lễ ở [[sys/settings]]; khai [[cash/bank-accounts]].
- Quyền: xem báo cáo; nộp thuế, ghi tiền chậm nộp cần ghi sổ chứng từ.

# Xem thuế phải nộp
1. Chọn Tính đến ngày, bấm Xem.
2. Chọn Theo kỳ, bấm các nút lọc theo loại thuế. Thuế GTGT, TNDN nộp thay nhà thầu có dòng riêng. Bỏ tích Chỉ kỳ còn nợ / có tiền chậm nộp để xem cả kỳ đã nộp đủ.

# Nộp thuế
1. Nhấp đúp một dòng, hoặc bấm Nộp thuế.
2. Kiểm tra Loại thuế, Kỳ tính thuế, Số tiền, Ngày nộp, TK tiền (mặc định 1121), Tài khoản ngân hàng, Diễn giải. Kỳ chọn sẵn là kỳ còn nợ có hạn sớm nhất; sửa lại cho đúng khoản đã chọn trên giấy nộp tiền. Nộp nhiều kỳ thì lập mỗi kỳ một lần.
3. Lưu. Phần mềm lập và ghi sổ ngay giấy báo nợ Nợ 333 / Có 112, hoặc phiếu chi Nợ 333 / Có 111.

# Ghi loại thuế, kỳ cho chứng từ đã lập
1. Bấm Chứng từ nộp thuế, chọn khoảng ngày, bấm Xem chứng từ. Danh sách gồm cả phiếu chi, giấy báo nợ lập ở màn khác có Nợ TK 333.
2. Nhấp đúp chứng từ, chọn Loại thuế, Kỳ tính thuế, Số tiền. Một lần nộp cho nhiều loại hoặc nhiều kỳ thì bấm Thêm dòng.
3. Bấm Lưu. Sổ cái không đổi nên làm được cả với kỳ đã khoá sổ; số trên [[tax/cit-annual]] và bước khấu trừ GTGT sẽ tính lại theo.
4. Nhiều chứng từ chưa ghi kỳ: bấm Gợi ý ghi kỳ. Phần mềm xếp tiền nộp vào kỳ còn nợ có hạn sớm nhất; đối chiếu với giấy nộp tiền, tích chứng từ đúng, bấm Ghi kỳ.

# Ghi nhận tiền chậm nộp
1. Bấm Ghi nhận tiền chậm nộp, nhập số tiền theo thông báo, ngày.
2. Lưu. Phần mềm lập phiếu kế toán Nợ 811 / Có 3339.

# Các ô / cột chính
- Phải nộp: Có TK 333 trừ phần giảm không phải trả tiền (ví dụ khấu trừ).
- Đã nộp: Nợ TK 333 đối ứng tài khoản tiền. Có ghi kỳ thì trừ đúng kỳ, phần thừa chuyển sang kỳ còn nợ có hạn sớm nhất. Không ghi kỳ: nộp trước 01/07/2026 thì trừ vào kỳ có hạn sớm trước; nộp từ ngày đó thì chưa trừ vào kỳ nào.
- Chưa ghi kỳ: tiền đã nộp từ 01/07/2026 chưa ghi kỳ. Khi còn số này, Còn nợ, Quá hạn và Tiền chậm nộp có thể cao hơn thực tế.
- Hạn nộp: tháng là ngày 20 tháng sau; quý của thuế GTGT, TNCN là cuối tháng đầu quý sau; TNDN tạm nộp là ngày 30 tháng đầu quý sau; quyết toán năm là 31/03; thuế nhà thầu là ngày thứ 10 sau ngày phát sinh, hoặc ngày 20 tháng sau nếu đã đăng ký khai theo tháng (chọn ở [[sys/settings]]). Trùng ngày nghỉ thì lùi sang ngày làm việc kế tiếp.
- Tiền chậm nộp: ước tính theo mức 0,03%/ngày ghi trong phần mềm, xem ở [[sys/legal-params]].
- Tình trạng: Đã nộp đủ, Đã nộp, có chậm, Kỳ chưa kết thúc, Chưa đến hạn, Quá hạn.

# Phần mềm tự kiểm tra
- Kỳ chưa chạy khấu trừ thuế GTGT: cảnh báo số phải nộp có thể cao hơn thực tế.
- Chọn TK 112 thì phải chọn tài khoản ngân hàng.
- Số ghi theo loại thuế, kỳ không vượt số nộp trên chứng từ; sửa chứng từ giảm số tiền dưới số đã ghi thì bị chặn.
- Thuế nhà thầu còn nợ mà có tiền nộp cùng tài khoản chưa ghi loại thuế: hiện cảnh báo, và chứng từ đó không được tích sẵn ở Gợi ý ghi kỳ.
- Tiền nộp từ 01/07/2026 chưa ghi kỳ: cảnh báo theo từng loại thuế. Thuế khâu nhập khẩu, phí, tiền chậm nộp vẫn trừ theo ngày phát sinh.
- Chứng từ nộp đã huỷ bằng bút toán huỷ: không tính cả hai. Tiền trả lại khách khi hàng bán bị trả lại: giảm số phải nộp, không phải tiền nộp thuế.

# Lưu ý
! Từ 01/07/2026 tiền nộp thuế trừ theo khoản người nộp thuế chọn, không tự trừ vào khoản đến hạn sớm nhất (Điều 14 Luật 108/2025/QH15, Điều 42 Thông tư 89/2026/TT-BTC). Kỳ ghi ở đây phải khớp với khoản đã chọn khi nộp.
! Màn này chỉ ghi sổ. Việc chuyển tiền vào ngân sách thực hiện với ngân hàng hoặc hệ thống của cơ quan thuế.
! Tiền chậm nộp là số ước tính. Ghi sổ theo số của cơ quan thuế; khoản này được gợi ý là chi phí không được trừ ở [[tax/cit]].
! Thuế nhà thầu dùng chung TK 33311, 3334 với thuế của đơn vị. Tiền nộp chưa ghi loại thuế luôn tính là thuế của đơn vị.
- Nộp thuế GTGT của kỳ trước trước khi chạy khấu trừ tháng sau, vì bước khấu trừ dùng dư luỹ kế TK 33311.

# Liên quan
- [[tax/calendar]], [[cash/bank-debit]], [[cash/payments]], [[gl/account-ledger]].`;

g['tax/calendar'] = `# Màn này dùng để làm gì
Lịch hạn nộp tờ khai và tiền thuế trong năm: thuế GTGT, TNCN, tạm nộp TNDN, quyết toán năm, báo cáo tài chính và các loại thuế phát sinh theo tháng. Màn chỉ để nhắc việc, không cho biết đã nộp hay chưa và không ghi sổ.

# Trước khi bắt đầu
- Đặt Kỳ kê khai thuế GTGT (tháng / quý) và danh sách ngày nghỉ lễ ở [[sys/settings]]. Hạn trùng thứ bảy, chủ nhật, ngày lễ đã khai thì lùi sang ngày làm việc kế tiếp.
- Quyền: xem sổ sách, báo cáo.

# Các bước thực hiện
1. Chọn Năm.
2. Chọn kê khai theo tháng hoặc quý nếu muốn xem khác với Tuỳ chọn đơn vị.
3. Xem cột Còn: hạn trong vòng 7 ngày tô đỏ, hạn đã qua tô xám.
4. Làm tờ khai ở [[tax/filings]], nộp tiền ở [[tax/payments]].

# Các hạn phần mềm đang tính
- Thuế GTGT, TNCN theo tháng: ngày 20 tháng sau. Theo quý: ngày cuối tháng đầu của quý sau.
- Tạm nộp thuế TNDN quý: ngày 30 tháng đầu quý sau.
- Quyết toán thuế TNDN, TNCN và báo cáo tài chính năm: 31/03 năm sau.
- Thuế TTĐB, thuế tài nguyên: theo tháng, chỉ hiện khi đơn vị có phát sinh gần đây.
- Lệ phí môn bài: chỉ hiện đến năm 2025.

# Các ô / cột chính
- Hạn: ngày cuối cùng, đã lùi theo ngày nghỉ.
- Loại, Nội dung: loại thuế và kỳ phải làm.
- Còn: số ngày còn lại so với hôm nay.

# Lưu ý
! Lịch xếp theo năm của hạn nộp: hạn của kỳ tháng 12, quý 4 năm trước (rơi vào tháng 1) nằm ở lịch năm nay; hạn tháng 1 năm sau không hiện ở lịch năm nay.
! Chưa khai ngày nghỉ lễ thì hạn chỉ lùi theo thứ bảy, chủ nhật.
- Lịch không có hạn của thuế nhà thầu nước ngoài (xem ở [[tax/payments]]), thuế nhập khẩu và lệ phí khác; tự theo dõi.
- Hạn theo cách tính của phần mềm. Khi có thông báo gia hạn của cơ quan thuế, làm theo thông báo.

# Liên quan
- [[tax/vat-return]], [[tax/cit]], [[tax/cit-annual]], [[payroll/pit]], [[tax/resource]], [[tax/excise]].`;

g['tax/period-end'] = `# Màn này dùng để làm gì
Chạy bút toán khấu trừ thuế GTGT cuối tháng: lấy thuế đầu vào TK 133 bù trừ thuế đầu ra TK 33311 để ra số còn phải nộp hoặc còn được khấu trừ chuyển kỳ sau. Đây là màn [[gl/period-end]] mở từ phân hệ Thuế, nên có đủ các bước cuối kỳ khác.

# Trước khi bắt đầu
- Ghi sổ hết hoá đơn bán, mua, chi phí có thuế của tháng: [[gl/post-batch]].
- Đối chiếu [[tax/vat-reconcile]], xử lý [[tax/noncash]] và [[tax/risky-purchases]].
- Ghi sổ chứng từ nộp thuế GTGT của kỳ trước, vì bút toán dùng số dư luỹ kế.
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để chạy, huỷ.

# Các bước thực hiện
1. Chọn Tháng, Năm (mặc định tháng trước).
2. Ở bước Khấu trừ thuế GTGT, bấm Xem trước để xem số tiền và bút toán dự kiến.
3. Bấm Thực hiện. Phần mềm lập và ghi sổ chứng từ KT vào ngày cuối tháng.
4. Đọc ghi chú kết quả: Thuế GTGT còn phải nộp, hoặc còn được khấu trừ chuyển kỳ sau.
5. Sửa chứng từ sau đó thì bấm Chạy lại. Muốn bỏ kết quả thì bấm nút thùng rác.

# Cách tính và bút toán
- Số khấu trừ là số nhỏ hơn giữa dư Có TK 33311 (trừ thuế GTGT nhà thầu chưa nộp) và dư Nợ TK 133 tại ngày cuối tháng, gồm cả số dư đầu kỳ.
- Bút toán: Nợ 33311 / Có 1331; hết 1331 thì lấy tiếp 1332.
- Thuế GTGT hàng nhập khẩu phải nộp (TK 33312) không được bù trừ ở bước này.

# Phần mềm tự kiểm tra
- Số liệu đã thay đổi sau lần chạy: hiện chữ đỏ, cần Chạy lại.
- Tháng đã khoá sổ thì chỉ xem, không chạy, không huỷ.

# Lưu ý
! Thuế GTGT nộp thay nhà thầu ([[tax/contractor]]) chưa nộp còn trên TK 33311 được để riêng, không bù trừ với thuế đầu vào; Xem trước ghi rõ số tiền. Đã nộp mà vẫn hiện thì ghi loại thuế cho chứng từ nộp ở [[tax/payments]], mục Chứng từ nộp thuế.
! Chạy lần lượt từng tháng, kể cả khi kê khai theo quý. Sửa tháng trước thì chạy lại các tháng sau.
- Chạy trước khi khoá sổ. Bút toán này không ảnh hưởng lãi lỗ.
- So số còn phải nộp với chỉ tiêu [40], số chuyển kỳ sau với [43] của [[tax/vat-return]]; lệch thì tìm nguyên nhân trước khi nộp.

# Liên quan
- [[gl/period-end]], [[tax/vat-return]], [[tax/payments]], [[gl/periods]].`;

export default g;
