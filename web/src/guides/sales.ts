/** Hướng dẫn chuẩn — phân hệ Bán hàng (sales/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['sales/flow'] = `# Màn này dùng để làm gì
Sơ đồ quy trình của phân hệ Bán hàng: báo giá → hợp đồng / đơn đặt hàng → hoá đơn bán (xuất kho, phát hành hoá đơn điện tử) → thu tiền; hàng bị trả lại, giảm giá lập theo hoá đơn gốc. Bấm vào một ô để mở màn tương ứng; ô mờ là màn bạn chưa được cấp quyền.

# Các bước thực hiện
1. Báo giá: [[sales/quotes]] — báo giá được khách đồng ý thì bấm Lập đơn đặt hàng.
2. Hợp đồng, đơn đặt hàng: [[sales/contracts]], [[sales/orders]]. Đơn đang thực hiện được kiểm hạn mức nợ và khả năng đáp ứng tồn kho; từ đơn lập phiếu giao hàng hoặc hoá đơn.
3. Hoá đơn bán: [[sales/invoices]] (xuất kho, giá vốn, thuế GTGT đầu ra). Giao hàng trước, xuất hoá đơn sau: [[sales/deliveries]]. Phát hành hoá đơn điện tử: [[sales/einvoices]]. Hoá đơn đã xuất ngoài phần mềm: [[sales/xml-import]]; nhiều hoá đơn từ Excel: [[sales/excel-import]].
4. Trả lại, giảm giá: [[sales/returns]], [[sales/allowances]].
5. Thu tiền: [[sales/collect]] (thu theo hoá đơn), [[ar/settlements]] (trừ tiền đã thu trước vào hoá đơn).

# Báo cáo, sổ sách
- [[sales/charts]], [[sales/register]], [[sales/order-profit]], [[sales/journal]], [[sales/order-progress]], [[sales/order-journey]], [[sales/promotion-sales]].
- Công nợ: [[ar/balances]], [[ar/invoice-payments]].

# Danh mục, khai báo
- [[sales/customers]], [[sales/items]], [[sales/price-lists]], [[sales/pricing]], [[sales/promotions]], [[sales/einvoice-settings]].

# Lưu ý
- Hạn mức nợ khách hàng và cách chặn khi vượt: [[ar/credit]].
- Quy trình công nợ phải thu: [[ar/flow]]. Quy trình kho: [[inventory/flow]].`;

g['sales/contracts'] = `# Màn này dùng để làm gì
Theo dõi hợp đồng bán theo từng khách hàng: giá trị hợp đồng (gồm thuế GTGT), thời hạn, điều khoản thanh toán; tình hình thực hiện lấy từ đơn đặt hàng, hoá đơn bán, hàng trả lại và phiếu thu gắn hợp đồng — đã đặt hàng, đã xuất hoá đơn, đã thu, còn phải thu, tiền ứng trước chưa trừ, giá trị còn lại; lãi lỗ theo hợp đồng. Màn này không tự hạch toán.

# Trước khi bắt đầu
- Khách hàng đã có trong [[sales/customers]] (đối tượng được đánh dấu là khách hàng).
- Dự án, vụ việc (nếu theo dõi chi phí theo hợp đồng): [[gl/jobs]].
- Quyền: lập / sửa chứng từ để thêm, sửa, xoá hợp đồng và lập chứng từ từ hợp đồng.

# Thêm hợp đồng
1. Bấm Thêm hợp đồng.
2. Số hợp đồng: để trống thì phần mềm tự cấp. Ghi Ngày ký, chọn Khách hàng, Nội dung hợp đồng (bắt buộc).
3. Ghi Giá trị hợp đồng (VND, gồm thuế GTGT), Ngày hiệu lực, Ngày hết hạn, Điều khoản thanh toán; chọn Dự án, vụ việc nếu cần.
4. Hợp đồng đang làm dở khi bắt đầu dùng phần mềm: tick Hợp đồng đã thực hiện một phần trước khi dùng phần mềm, ghi Đã xuất hoá đơn và Đã thu (gồm thuế, tính đến ngày bắt đầu dùng).
5. Bấm Lưu.

# Lập chứng từ từ hợp đồng
- Chọn hợp đồng Đang thực hiện rồi bấm Lập đơn đặt hàng, Lập hoá đơn bán hoặc Thu tiền — màn chứng từ mở sẵn khách hàng và hợp đồng.
- Thu tiền: lập phiếu thu TK Nợ 1111, dòng Có 131, số tiền gợi ý = HĐ còn phải thu trừ Ứng trước chưa trừ.
- Cũng có thể chọn hợp đồng ở ô Hợp đồng trên đơn đặt hàng, hoá đơn bán, hàng bán bị trả lại, phiếu thu. Hoá đơn lập theo đơn hàng thuộc hợp đồng tự thuộc hợp đồng đó.

# Các ô / cột chính
- Lọc trạng thái: Đang thực hiện, Đã thanh lý, Huỷ, Tất cả; Đến ngày: số liệu thực hiện tính đến ngày này, chỉ chứng từ đã ghi sổ.
- Đã thu, HĐ còn phải thu: theo đối trừ công nợ của từng hoá đơn; hoá đơn thu tiền ngay thì còn nợ 0.
- Doanh thu (511 trừ 521), Giá vốn (632), Lãi gộp của chứng từ gắn hợp đồng; CP khác (vụ việc): 632 / 635 / 641 / 642 / 811 ghi vụ việc của hợp đồng trên chứng từ không gắn hợp đồng.
- Cảnh báo: Quá hạn, Sắp hết hạn (còn 30 ngày trở xuống), Vượt giá trị (đã xuất hoá đơn vượt giá trị hợp đồng).
- Phần dưới liệt kê đơn hàng, chứng từ của hợp đồng đang chọn; nhấp đúp để mở.

# Phần mềm tự kiểm tra
- Bắt buộc khách hàng (đã đánh dấu là khách hàng), nội dung (tối đa 300 ký tự), ngày ký; số hợp đồng không trùng, tối đa 50 ký tự.
- Giá trị và số đã thực hiện không âm; Đã thu không lớn hơn Đã xuất hoá đơn; ngày hết hạn phải sau ngày hiệu lực / ngày ký.
- Hợp đồng đã có chứng từ / đơn hàng gắn: không đổi khách hàng, không xoá được — chuyển trạng thái Huỷ hoặc Đã thanh lý.
- Chứng từ gắn hợp đồng phải cùng khách hàng, đúng loại hợp đồng bán; hợp đồng đã thanh lý / huỷ không gắn thêm chứng từ mới.

# Lưu ý
! Tick ô "thực hiện một phần" chỉ để hiện hai ô số; bỏ tick không xoá số đã ghi — muốn bỏ thì xoá số ở hai ô trước khi bỏ tick.

# Liên quan
- [[sales/orders]], [[sales/invoices]], [[cash/receipts]], [[ar/invoice-payments]].`;

g['sales/quotes'] = `# Màn này dùng để làm gì
Lập, theo dõi báo giá gửi khách hàng: mặt hàng, số lượng, đơn giá, chiết khấu, thuế GTGT, hạn hiệu lực. Khách đồng ý thì chốt thành đơn đặt hàng bằng một bấm. Báo giá không hạch toán, không ảnh hưởng kho hay công nợ.

# Trước khi bắt đầu
- Khách hàng: [[sales/customers]]. Mặt hàng, giá bán: [[sales/items]]; bảng giá theo khách / số lượng: [[sales/price-lists]].
- Chương trình khuyến mại (nếu dùng): [[sales/promotions]].
- Quyền: lập / sửa chứng từ.

# Thêm báo giá
1. Bấm Mới.
2. Chọn Khách hàng (bắt buộc), NV bán hàng; ghi Diễn giải.
3. Số báo giá để trống thì tự cấp khi lưu. Ghi Ngày báo giá, Hiệu lực đến.
4. Báo giá ngoại tệ: chọn Loại tiền — tỷ giá tự lấy theo ngày báo giá, sửa tay được.
5. Nhập từng dòng: Mặt hàng (đơn giá tự lấy theo bảng giá, không có thì giá bán của mặt hàng), Số lượng (chọn đơn vị quy đổi bên cạnh nếu mặt hàng có khai), Đơn giá, CK %, Thuế (để trống là không chịu thuế), Ghi chú.
6. Bấm Áp khuyến mại để tính chiết khấu / thêm hàng tặng theo chương trình đang áp dụng.
7. Đính kèm tệp ở khung cuối, bấm Lưu.

# Chốt đơn
1. Chọn báo giá, bấm Lập đơn đặt hàng — form đơn mới chép khách hàng, NV bán hàng, loại tiền, dòng hàng.
2. Lưu đơn: báo giá chuyển Đã chốt đơn, cột Đơn đặt hàng hiện số đơn. Cơ hội bán hàng đang gắn báo giá chuyển sang đơn và ghi thắng.

# In, gửi qua thư
- In: mở PDF của báo giá, in theo loại tiền và đơn vị tính ghi trên dòng. Có ngày hiệu lực thì in kèm.
- Gửi thư: kiểm địa chỉ (lấy từ email của khách hàng, sửa được), thêm lời nhắn nếu cần, xem thư rồi bấm Gửi. Thư kèm PDF; cột Đã gửi thư ghi lần gửi gần nhất.
- Chỉ gửi được khi không còn nháp, chưa huỷ và đã duyệt xong (nếu có quy trình duyệt). Sửa lại sau khi gửi thì phải tự gửi lại.
- Nội dung thư sửa ở nút Mẫu thư trong hộp gửi (cần quyền quản trị). Máy chủ thư khai ở [[sys/mail]].

# Các ô / cột chính
- Trạng thái: Nháp, Chờ khách, Đã chốt đơn, Không thành. Đổi nhanh ở ô trạng thái trên thanh công cụ.
- Hiệu lực đến: báo giá Chờ khách đã quá hạn hiện chữ đỏ "(hết hạn)".
- Đơn giá lấy từ bảng giá hiện dòng nhỏ "Bảng giá …"; sửa tay đơn giá thì thôi theo bảng giá.

# Phần mềm tự kiểm tra
- Phải chọn khách hàng, ngày báo giá và mặt hàng cho mọi dòng.
- Hạn hiệu lực không được trước ngày báo giá.
- Lập đơn: báo giá Không thành hoặc đã lập đơn thì không lập được; đơn phải cùng khách hàng với báo giá.
- Có quy trình phê duyệt áp cho báo giá thì phải duyệt xong mới lập đơn — mở báo giá, bấm Gửi duyệt; xem [[overview/approvals]], cấu hình ở [[sys/approval-rules]].

# Lưu ý
- Lọc theo khoảng ngày và trạng thái trên thanh công cụ; lưới xuất Excel được. Chuột phải dòng để có Tệp đính kèm.

# Liên quan
- [[sales/orders]], [[sales/flow]].`;

g['sales/orders'] = `# Màn này dùng để làm gì
Lập, theo dõi đơn đặt hàng của khách: mặt hàng, số lượng, giá, ngày giao. Từ đơn lập phiếu giao hàng, hoá đơn bán, lệnh sản xuất; lưới cho biết tiến độ đã giao, đã xuất hoá đơn. Đơn không hạch toán; hoá đơn lập từ đơn mới ghi doanh thu, công nợ, kho.

# Trước khi bắt đầu
- Khách hàng [[sales/customers]], mặt hàng [[sales/items]], bảng giá [[sales/price-lists]], khuyến mại [[sales/promotions]].
- Hạn mức nợ và chế độ chặn: [[ar/credit]].
- Quyền: lập / sửa chứng từ.

# Thêm đơn
1. Bấm Mới (hoặc lập từ [[sales/quotes]] / [[sales/contracts]]).
2. Chọn Khách hàng (bắt buộc), Trạng thái, NV bán hàng, Hợp đồng; ghi Diễn giải.
3. Số đơn để trống thì tự cấp. Ghi Ngày đặt, Ngày giao dự kiến; đơn ngoại tệ chọn Loại tiền, Tỷ giá.
4. Nhập dòng: Mặt hàng, Số lượng (và đơn vị quy đổi), Đơn giá, CK %, Thuế, Mã thống kê (nếu có khai), Ghi chú. Bấm Áp khuyến mại nếu cần.
5. Đơn vị có nhiều kho: chọn Kho xuất ở đầu đơn để ghi cho mọi dòng, hoặc chọn riêng từng dòng; dưới ô kho là tồn hiện tại của kho, màu đỏ khi không đủ. Để trống thì chọn khi lập phiếu giao, hoá đơn.
6. Xem hai dải kiểm tra phía trên (khi đơn Đang thực hiện): hạn mức nợ của khách và khả năng đáp ứng — mặt hàng không đủ giao vào ngày giao, ngày sớm nhất đủ hàng; bấm Dời ngày giao đến … để đổi ngày giao.
7. Bấm Lưu.

# Thực hiện đơn
- Lập phiếu giao hàng: xuất kho phần chưa giao (Nợ 157), lập hoá đơn sau — xem [[sales/deliveries]].
- Lập hoá đơn bán: phần đã giao bằng phiếu giao chưa lập hoá đơn được lấy từ phiếu giao (không xuất kho lại); phần chưa giao xuất kho thẳng trên hoá đơn. Kho, giá, chiết khấu, thuế theo đơn.
- Đối tượng THCP: tạo / gắn vụ việc cho đơn để tập hợp chi phí, tính giá thành, lãi gộp theo đơn; dòng hoá đơn chưa ghi vụ việc nhận vụ việc của đơn.
- Lập lệnh sản xuất: cho thành phẩm còn phải giao — [[costing/production-orders]].
- Hàng từ đâu: hàng giao cho đơn lấy từ tồn kho, đơn mua hay lệnh sản xuất nào, dự kiến muộn mấy ngày. Gắn theo thứ tự ngày, hàng có trước phục vụ nhu cầu đến trước; phần mềm không giữ chỗ hàng cho đơn nào.

# In, gửi qua thư
- In: mở PDF của đơn đặt hàng, in theo loại tiền và đơn vị tính ghi trên dòng. Kho xuất là thông tin nội bộ nên không in.
- Gửi thư: kiểm địa chỉ (lấy từ email của khách hàng, sửa được), thêm lời nhắn nếu cần, xem thư rồi bấm Gửi. Thư kèm PDF; cột Đã gửi thư ghi lần gửi gần nhất.
- Chỉ gửi được khi không còn nháp, chưa huỷ và đã duyệt xong (nếu có quy trình duyệt). Sửa lại sau khi gửi thì phải tự gửi lại.
- Nội dung thư sửa ở nút Mẫu thư trong hộp gửi (cần quyền quản trị). Máy chủ thư khai ở [[sys/mail]].

# Các ô / cột chính
- Trạng thái: Nháp, Đang thực hiện, Hoàn thành, Huỷ. Đơn Hoàn thành / Huỷ không lập phiếu giao, hoá đơn từ nút trên thanh công cụ.
- Tự hoàn thành: đơn Đang thực hiện mà mọi dòng đã giao đủ và lập hoá đơn đủ (chứng từ đã ghi sổ; hoá đơn lập từ phiếu giao không tính giao hai lần) tự chuyển Hoàn thành, cột Trạng thái ghi "Hoàn thành (tự)". Bỏ ghi sổ, xoá hoặc sửa chứng từ làm thiếu thì đơn tự mở lại Đang thực hiện. Đơn đổi trạng thái tay (kể cả đóng khi khách không lấy phần còn lại) giữ nguyên, không tự đổi.
- Đã xuất HĐ (%), Hoá đơn: tiến độ theo hoá đơn đã ghi sổ và các chứng từ đã lập. Chi tiết dưới lưới: SL đặt, Đã giao, Giao trên CT nháp, Đã lập HĐ (chỉ hoá đơn đã ghi sổ), Còn lại, Trên HĐ nháp.
- Đã giao: phiếu giao hàng và hoá đơn xuất thẳng theo đơn đã ghi sổ. Phiếu giao / hoá đơn còn nháp chưa tính là đã giao (hiện ở cột Giao trên CT nháp); Lập phiếu giao hàng, Lập hoá đơn bán không lấy lại phần này — mở chứng từ nháp để ghi sổ.
- Hoá đơn nháp lập theo đơn chưa tính là đã lập hoá đơn (hiện riêng ở cột Trên HĐ nháp); nhưng Lập hoá đơn đơn bán không lấy lại phần đã nằm trên hoá đơn nháp — mở hoá đơn nháp để ghi sổ.

# Phần mềm tự kiểm tra
- Đơn đã huỷ: không lập phiếu giao hàng, hoá đơn theo đơn; chuyển đơn về Đang thực hiện trước. Xoá đơn lập từ báo giá thì báo giá trở lại Chờ khách, lập đơn khác được.
- Phải chọn khách hàng; ngày giao không được trước ngày đặt; NV bán hàng phải là đối tượng đánh dấu nhân viên.
- Hạn mức nợ: khi lưu đơn Đang thực hiện làm tăng số đơn, ở chế độ chặn mà vượt hạn mức hoặc khách nợ quá hạn thì không lưu; người có quyền duyệt vượt được hỏi Duyệt vượt (ghi nhật ký). Đổi trạng thái sang Đang thực hiện trên danh sách cũng kiểm như vậy.
- Đơn đã lập hoá đơn (kể cả hoá đơn nháp): chỉ sửa ngày giao, diễn giải, trạng thái, kho xuất, mã thống kê; không đổi dòng hàng, loại tiền, hợp đồng; không xoá được — chuyển trạng thái Huỷ.
- Có quy trình phê duyệt áp cho đơn thì phải duyệt xong mới lập phiếu giao, hoá đơn, lệnh sản xuất.

# Lưu ý
! Hoá đơn lập từ đơn phải cùng loại tiền với đơn.
- Đơn Đang thực hiện có ghi Kho xuất: phần chưa giao được giữ cho khách ở kho đó. Agent Tồn kho ở [[ai/agents]] không lấy phần này chuyển đi, và báo khi kho không đủ giao.
- Dải khả năng đáp ứng xét cả đơn vị; dòng có ghi Kho xuất thì xét thêm riêng kho đó. Cả đơn vị đủ mà kho xuất thiếu: lập [[inventory/transfers]] hoặc đổi kho xuất. Bấm vào mặt hàng để xem diễn biến tồn. Đơn đang thực hiện (cả khi đã giao một phần) đổi kho xuất / chia một dòng ra nhiều kho được ở [[sales/availability]], cột Nguồn khác.
- Đơn đã tới bước nào (duyệt, sản xuất, soạn kho, giao, hoá đơn, thu tiền): nút Hành trình — [[sales/order-journey]].
- Tiến độ chi tiết: [[sales/order-progress]]; khả năng đáp ứng nhiều đơn: [[sales/availability]]; lãi lỗ theo đơn: [[sales/order-profit]].

# Liên quan
- [[sales/invoices]], [[sales/deliveries]], [[sales/quotes]].`;

g['sales/deliveries'] = `# Màn này dùng để làm gì
Phiếu giao hàng: xuất kho giao cho khách khi chưa xuất hoá đơn (giao trước, hoá đơn sau). Phiếu ghi sổ là xuất kho và hạch toán Nợ 157 (hàng gửi đi bán) / Có TK kho theo giá vốn; doanh thu, thuế, công nợ chỉ ghi khi lập hoá đơn bán từ phiếu giao — lúc đó giá vốn ghi Nợ 632 / Có 157.

# Trước khi bắt đầu
- Khách hàng [[sales/customers]], mặt hàng [[sales/items]], kho [[inventory/warehouses]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ và lập hoá đơn.

# Thêm phiếu giao
1. Bấm Mới (hoặc Lập phiếu giao hàng ở [[sales/orders]] — điền sẵn phần chưa giao của đơn; đơn ngoại tệ vẫn lập được, phiếu giao ghi giá vốn VND, hoá đơn lập sau theo loại tiền của đơn).
2. Chọn Khách hàng (bắt buộc), ghi Người giao / nhận, Diễn giải. TK Nợ (đối ứng) mặc định 157.
3. Số chứng từ để trống thì tự cấp; Ngày hạch toán mặc định bằng ngày chứng từ.
4. Nhập dòng: Mặt hàng, Kho (ô dưới hiện Tồn, chữ đỏ nếu thiếu), Số lượng. Hàng theo dõi lô / tính giá đích danh: chọn lô xuất. Hàng theo dõi serial: bấm Serial để ghi đủ serial. Kho có vị trí: chọn vị trí lấy hàng.
5. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S) hoặc Ghi sổ và in.

# Lập hoá đơn từ phiếu giao
- Chọn phiếu đã ghi sổ, bấm Lập hoá đơn: mở hoá đơn bán với phần hàng của phiếu chưa xuất hoá đơn, giá theo đơn hàng (không có đơn thì giá bán của mặt hàng).
- Hoặc trên hoá đơn bán bấm Lấy từ phiếu giao để gom nhiều phiếu của cùng khách.

# Các ô / cột chính
- Không có đơn giá: giá vốn tính theo phương pháp tính giá của mặt hàng khi ghi sổ (cột Giá vốn trên lưới).
- Nút khiên trên thanh công cụ: In giấy bảo hành (serial, thời hạn bảo hành của hàng trên phiếu).

# Phần mềm tự kiểm tra
- Phiếu giao hàng phải chọn khách hàng; không gắn lệnh sản xuất.
- Khi ghi sổ: kho không được âm tại bất kỳ ngày nào ("Kho … không đủ hàng …"); hàng đang khoá kiểm tra chất lượng không xuất được; lô đang thu hồi không giao được.
- Hàng lô / đích danh phải chọn lô; ghi sổ cần đủ số serial.
- Tháng đã khoá sổ thì không thêm / sửa / xoá — [[gl/periods]].
- Phiếu đã lập hoá đơn: không sửa, bỏ ghi sổ, xoá được — xoá hoá đơn (hoặc bỏ dòng lập từ phiếu giao) trước.
- Hoá đơn lập từ phiếu giao: phiếu phải đã ghi sổ, cùng khách, cùng mặt hàng, không vượt số đã giao chưa lập hoá đơn.
- Phiếu của điểm bán đã phân người giao ([[sales/dms-deliveries]]): chưa xác nhận giao thì chưa lập hoá đơn được; xác nhận rồi thì hoá đơn chỉ lập theo số khách nhận, phiếu giao không sửa, bỏ ghi sổ, xoá được cho đến khi huỷ xác nhận.

# Lưu ý
! Phiếu nháp chưa xuất kho và không lập hoá đơn được; nút Lập hoá đơn chỉ bật khi phiếu Đã ghi sổ.
- Phiếu giao hàng cũng hiện trong danh sách [[inventory/issues]].

# Liên quan
- [[sales/invoices]], [[sales/orders]], [[sales/dms-deliveries]], [[inventory/stock-summary]].`;

g['sales/invoices'] = `# Màn này dùng để làm gì
Lập hoá đơn bán hàng hoá, thành phẩm, dịch vụ: ghi doanh thu, thuế GTGT đầu ra, công nợ (hoặc tiền thu ngay), đồng thời xuất kho và tính giá vốn. Hoá đơn đã ghi sổ lên sổ cái, sổ chi tiết bán hàng, công nợ phải thu, bảng kê hoá đơn bán ra; phát hành hoá đơn điện tử ở [[sales/einvoices]].

# Trước khi bắt đầu
- Khách hàng [[sales/customers]]; mặt hàng (loại, TK doanh thu, TK giá vốn, thuế suất, giá bán) [[sales/items]]; kho [[inventory/warehouses]]; bảng giá [[sales/price-lists]].
- Hạn mức nợ: [[ar/credit]]. Ngoại tệ: [[cash/currencies]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm hoá đơn
1. Bấm Mới, hoặc Lập hoá đơn bán từ [[sales/orders]], Lập hoá đơn từ [[sales/deliveries]] (tiêu đề có nhãn "Từ đơn …").
2. Chọn Khách hàng — tên, địa chỉ tự điền; ghi Người mua hàng, Diễn giải.
3. TK Nợ (phải thu / tiền): mặc định 131; chọn 111x / 112x nếu thu tiền ngay.
4. Ghi Ký hiệu, Số, Ngày hoá đơn (hoá đơn điện tử phát hành từ phần mềm tự ghi khi phát hành). Chọn NV bán hàng, Hợp đồng, Hạn thanh toán.
5. Số chứng từ để trống thì tự cấp; Ngày hạch toán mặc định bằng ngày chứng từ. Ngoại tệ: chọn Loại tiền, Tỷ giá.
6. Nhập dòng: Mặt hàng (đơn giá theo bảng giá hoặc giá bán), Kho (hiện Tồn), Số lượng và đơn vị, Đơn giá, CK % hoặc Tiền CK, Thuế (10 / 8 / 5 / 0%, trống = không chịu thuế), TK doanh thu (trống = Tự động), Diễn giải, Vụ việc.
7. Áp khuyến mại: tính chiết khấu, thêm hàng tặng giá 0. Lấy từ phiếu giao: hàng đã giao chưa xuất hoá đơn của khách.
8. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S) hoặc Ghi sổ và in.

# Hạch toán phần mềm tự sinh
- Doanh thu: Nợ TK đầu chứng từ (131 / 111x / 112x) / Có TK doanh thu của dòng — trống thì theo mặt hàng, mặt hàng không khai thì thành phẩm 5112, dịch vụ 5113, còn lại 5111. Số tiền = thành tiền trừ chiết khấu (chiết khấu trên hoá đơn trừ thẳng vào doanh thu).
- Thuế GTGT: Nợ TK đầu chứng từ / Có 33311.
- Thuế TTĐB, thuế xuất khẩu (bấm + Thuế TTĐB, xuất khẩu): tách khỏi doanh thu, Có 3332 / 3333; giá bán đã gồm TTĐB, thuế suất trống = theo mặt hàng.
- Giá vốn (hàng tồn kho, không phải dịch vụ): Nợ TK giá vốn của mặt hàng (mặc định 632) / Có TK kho (TK riêng của kho nếu có, không thì TK kho của mặt hàng), tính khi ghi sổ theo phương pháp tính giá của mặt hàng. Dòng lấy từ phiếu giao: không xuất kho lại, Nợ 632 / Có 157 theo giá trị đã giao.
- Ngoại tệ: công nợ, doanh thu, thuế ghi kèm nguyên tệ; VND quy đổi theo tỷ giá chứng từ từng dòng.
- Mã thống kê, khoản mục phí của dòng mang xuống mọi bút toán của dòng. Xem ở thẻ Bút toán dưới lưới.

# Phần mềm tự kiểm tra
- Khoá sổ ([[gl/periods]]); ngày hạch toán không trước ngày bắt đầu sử dụng.
- Số lượng lớn hơn 0 (tối đa 3 số lẻ); đơn giá không âm (tối đa 2 số lẻ); chiết khấu 0–100%, không vượt thành tiền; mặt hàng đang dùng; hàng tồn kho phải có kho; tối đa 500 dòng.
- Ghi sổ: kho không đủ hàng thì chặn ("Kho … không đủ hàng …: ngày … tồn sẽ là …"); hàng đang khoá kiểm tra chất lượng, lô đang thu hồi, lô đã hết hạn dùng không bán được; hàng lô / đích danh phải chọn lô; hàng serial phải đủ serial.
- Hạn mức nợ (khi lưu có ghi sổ và khi bấm Ghi sổ trên danh sách): chế độ chặn mà vượt hạn mức hoặc khách nợ quá hạn thì không lưu; người có quyền duyệt vượt được hỏi Duyệt vượt (ghi nhật ký). Dải hạn mức hiện ngay trên form.
- Đơn hàng: chỉ gắn đơn đặt hàng, cùng loại tiền; theo đơn thuộc hợp đồng thì cùng hợp đồng đó. Hợp đồng phải cùng khách, đang thực hiện.
- Đã phát hành hoá đơn điện tử, có hàng trả lại theo hoá đơn này, hoặc thuộc quyết toán chiết khấu thương mại: không sửa, bỏ ghi sổ, xoá được.
- Có quy trình phê duyệt: chứng từ chờ duyệt trước khi ghi sổ — [[overview/approvals]].

# Lưu ý
- Hàng xuất khẩu (khi bật phân hệ Hàng xuất khẩu, hải quan): ghi Mã loại hình, Số tờ khai, Ngày tờ khai, ví dụ E62 xuất sản phẩm sản xuất xuất khẩu, B11 xuất kinh doanh. Sản phẩm xuất theo E62 vào báo cáo quyết toán ở [[costing/customs-settlement]].
! Lưu nháp chưa vào sổ và kho: thẻ Bút toán chỉ là bút toán dự kiến; giá vốn chính thức tính khi ghi sổ.
! Sai số liệu sau khi phát hành hoá đơn điện tử: lập hoá đơn thay thế / điều chỉnh ở [[sales/einvoices]], không sửa thẳng chứng từ.
- Thu tiền: nút Thu tiền (phiếu thu tiền mặt) hoặc chuột phải → Lập giấy báo có, điền sẵn số còn phải thu của hoá đơn (đã trừ các lần thu, đối trừ trước) — sửa nếu thu một phần. Hoá đơn ngoại tệ dùng TK 1112; đã thu một phần thì tự ghi số tiền. Hoá đơn đã thu đủ thì phần mềm báo, không mở phiếu. Thu trừ đích danh theo hoá đơn: [[sales/collect]].
- Chuột phải có thêm In giấy bảo hành; Sao chép để lập hoá đơn tương tự.

# Liên quan
- [[sales/register]], [[sales/journal]], [[tax/vat-out]], [[ar/ledger]], [[ar/invoice-payments]], [[inventory/recalc-cost]].`;

g['sales/returns'] = `# Màn này dùng để làm gì
Ghi nhận hàng khách trả lại: nhập lại kho, giảm doanh thu (TK 5212), giảm thuế GTGT đầu ra và giảm công nợ (hoặc trả lại tiền). Nên lập theo dòng hoá đơn bán gốc để nhập lại kho đúng giá vốn đã xuất.

# Trước khi bắt đầu
- Hoá đơn bán gốc đã ghi sổ: [[sales/invoices]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm chứng từ trả lại
1. Bấm Mới. Chọn Khách hàng (phải chọn trước khi lấy hoá đơn gốc).
2. Bấm Lấy từ hoá đơn bán: lọc theo khoảng ngày, tick các dòng, bấm Lấy … dòng — số lượng điền sẵn bằng số còn được trả, đơn giá, chiết khấu, thuế suất theo hoá đơn gốc; hoá đơn ngoại tệ thì lấy luôn loại tiền, tỷ giá gốc.
3. Sửa Số lượng thực trả; kiểm tra Kho nhập lại.
4. TK Có (phải thu / tiền): mặc định 131; chọn 111x / 112x nếu trả lại tiền ngay. Ghi Ký hiệu, Số, Ngày hoá đơn (hoá đơn điều chỉnh / hoá đơn trả hàng).
5. Hàng theo dõi serial: bấm Serial để ghi serial khách trả.
6. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S) hoặc Ghi sổ và in.

# Hạch toán phần mềm tự sinh
- Nợ 5212 / Có TK đầu chứng từ: tiền hàng sau chiết khấu (trừ phần TTĐB, thuế xuất khẩu nếu có — ghi Nợ 3332 / 3333).
- Nợ 33311 / Có TK đầu chứng từ: thuế GTGT.
- Nợ TK kho / Có TK giá vốn (632): theo đơn giá vốn của dòng hoá đơn gốc; không chỉ dòng gốc thì theo giá bình quân tại kho (kho hết hàng: giá vốn gần nhất).

# Các ô / cột chính
- Ô Chỉ giảm giá (không trả hàng): tick thì chứng từ thành giảm giá hàng bán (Nợ 5213, không nhập kho) — nên lập ở [[sales/allowances]].
- Lưới màn này chỉ hiện hàng trả lại; chứng từ giảm giá hàng bán xem ở [[sales/allowances]]. Mở chứng từ giảm giá từ báo cáo, sổ sách thì phần mềm tự chuyển sang màn đó.

# Phần mềm tự kiểm tra
- Dòng gốc phải là dòng hoá đơn bán đã ghi sổ, cùng khách hàng, cùng mặt hàng.
- Tổng trả lại theo một dòng hoá đơn không vượt số lượng trên hoá đơn ("vượt số lượng còn lại của …").
- Khoá sổ, số lượng, đơn giá, chiết khấu, kho như [[sales/invoices]].
- Có chứng từ khác đang dùng dòng của chứng từ này thì không sửa / xoá / bỏ ghi sổ được.

# Lưu ý
- Hàng đã xuất khẩu bị trả lại (khi bật phân hệ Hàng xuất khẩu, hải quan): ghi Mã loại hình A31, Số tờ khai tái nhập. Số này vào chỉ tiêu tái nhập của báo cáo quyết toán ở [[costing/customs-settlement]].
! Hoá đơn gốc có hàng trả lại thì không sửa, xoá, bỏ ghi sổ được nữa — xoá chứng từ trả lại trước.
- Hoá đơn điện tử điều chỉnh giảm cho hàng trả lại lập ở [[sales/einvoices]].
- Đơn vị dùng tỷ giá ghi sổ: phần giảm công nợ ngoại tệ quy đổi theo tỷ giá ghi sổ của khách, chênh lệch tự thêm dòng 515 / 635.

# Liên quan
- [[sales/register]], [[ar/ledger]], [[tax/vat-out]], [[inventory/stock-summary]].`;

g['sales/allowances'] = `# Màn này dùng để làm gì
Giảm giá hàng bán, chiết khấu sau bán theo hoá đơn điều chỉnh giảm: giảm doanh thu (Nợ 5213), giảm thuế GTGT đầu ra và giảm công nợ phải thu (hoặc trả tiền). Không nhập lại kho, không đảo giá vốn.

# Trước khi bắt đầu
- Khách hàng và hoá đơn bán đã lập: [[sales/invoices]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm chứng từ giảm giá
1. Bấm Mới — ô Chỉ giảm giá (không trả hàng) đã tick sẵn.
2. Chọn Khách hàng, ghi Diễn giải. TK Có (phải thu / tiền): mặc định 131; chọn 111x / 112x nếu trả tiền ngay.
3. Ghi Ký hiệu, Số, Ngày hoá đơn điều chỉnh.
4. Nhập dòng: Mặt hàng được giảm giá, Số lượng, Đơn giá (số tiền giảm trên một đơn vị), Thuế suất như hoá đơn gốc, TK doanh thu nếu cần. Cột Kho hiện "Không theo kho".
5. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S) hoặc Ghi sổ và in.

# Hạch toán phần mềm tự sinh
- Nợ 5213 / Có TK đầu chứng từ: số tiền giảm (thành tiền trừ chiết khấu).
- Nợ 33311 / Có TK đầu chứng từ: thuế GTGT giảm.
- Không có bút toán kho, giá vốn.

# Phần mềm tự kiểm tra
- Số lượng lớn hơn 0; đơn giá không âm; khoá sổ — như [[sales/invoices]].
- Chứng từ giảm giá không giữ liên kết kho, lô, dòng hoá đơn gốc (phần mềm bỏ khi lưu). Lấy dòng từ hoá đơn lập theo đơn đặt hàng (cùng một đơn, cùng loại tiền) thì chứng từ giảm giá tự gắn đơn đó, để lãi lỗ theo đơn trừ đúng đơn.
- Chứng từ thuộc quyết toán chiết khấu thương mại theo doanh số ([[sales/rebates]]) không sửa, bỏ ghi sổ, xoá được ở màn này.

# Lưu ý
! Hàng khách trả lại thật (nhập lại kho) lập ở [[sales/returns]], không dùng màn này.
- Chiết khấu thương mại theo doanh số cả kỳ: [[sales/rebates]].
- Hoá đơn điện tử điều chỉnh giảm: [[sales/einvoices]].

# Liên quan
- [[sales/register]], [[tax/vat-out]], [[ar/ledger]].`;

g['sales/collect'] = `# Màn này dùng để làm gì
Thu nợ khách hàng theo các hoá đơn bán còn nợ: chọn hoá đơn, ghi số thu lần này, phần mềm lập một phiếu thu (hoặc giấy báo có nếu thu vào ngân hàng) đã ghi sổ, Nợ TK tiền / Có 131 từng hoá đơn, đồng thời đối trừ đích danh vào đúng các hoá đơn đã chọn. Tuổi nợ, sổ công nợ và tình hình thanh toán hoá đơn cập nhật theo.

# Trước khi bắt đầu
- Khách hàng có hoá đơn bán đã ghi sổ còn nợ trên TK 131 ([[sales/invoices]]), hoặc công nợ đầu kỳ chi tiết theo hoá đơn ([[ar/opening-invoices]]).
- Thu qua ngân hàng: tài khoản ngân hàng đã khai ở [[cash/bank-accounts]].
- Quyền: ghi sổ chứng từ.

# Các bước thực hiện
1. Chọn Khách hàng — lưới hiện các hoá đơn còn nợ: chứng từ, số hoá đơn, ngày, hạn, số tiền, đã thu, còn nợ, số ngày quá hạn (dòng quá hạn tô màu).
2. Chọn TK tiền: 111x thì lập phiếu thu; 112x thì hiện ô Ngân hàng để chọn tài khoản ngân hàng và lập giấy báo có.
3. Chọn Ngày; ghi Diễn giải (trống thì phần mềm ghi "Thu tiền N hoá đơn").
4. Tick hoá đơn cần thu — số Thu lần này tự điền bằng số còn nợ; sửa nhỏ hơn nếu khách trả một phần. Tick ô đầu cột để chọn tất cả.
5. Bấm Lập phiếu thu (hoặc Lập giấy báo có) — nút hiện tổng số tiền. Phần mềm báo số chứng từ vừa lập và tải lại danh sách.
- Bấm số chứng từ ở cột Chứng từ để mở hoá đơn gốc.

# Phần mềm tự kiểm tra
- Chưa chọn hoá đơn nào hoặc số thu bằng 0: không lập.
- Số tiền VND không có số lẻ; số thu mỗi hoá đơn không vượt số còn nợ.
- TK tiền phải là 111x hoặc 112x; TK 112x phải chọn tài khoản ngân hàng.
- Chứng từ lập ra qua đủ các kiểm tra như lập tay (khoá sổ, tài khoản…).

# Lưu ý
! Chứng từ lập ra là VND và ghi sổ ngay; muốn sửa thì mở ở [[cash/receipts]] hoặc [[cash/bank-credit]].
- Dòng ghi chú cuối bảng báo phần số dư đầu kỳ chưa chi tiết theo hoá đơn — thu phần này bằng phiếu thu thường.
- Khách đã trả trước (phiếu thu chưa gắn hoá đơn), muốn trừ vào hoá đơn sau: [[ar/settlements]].
- Màn này giống [[cash/receipt-from-invoices]] ở phân hệ Tiền.

# Liên quan
- [[ar/aging]], [[ar/ledger]], [[ar/invoice-payments]], [[cash/cash-book]], [[cash/bank-book]].`;

g['sales/xml-import'] = `# Màn này dùng để làm gì
Nhập hoá đơn bán từ tệp XML hoá đơn điện tử đơn vị đã xuất ngoài phần mềm (trực tiếp trên cổng của nhà cung cấp hoá đơn điện tử). Mỗi hoá đơn thành một hoá đơn bán theo đúng ký hiệu, số, ngày hoá đơn: ghi doanh thu, thuế GTGT đầu ra, công nợ hoặc tiền mặt, xuất kho và tính giá vốn như lập tay.

# Trước khi bắt đầu
- Mã số thuế của đơn vị đã khai ở [[sys/companies]] — chỉ nhận hoá đơn có MST người bán trùng MST đơn vị.
- Hàng hoá trên hoá đơn phải có sẵn trong [[sales/items]] để xuất kho; dòng dịch vụ có thể tạo mới.
- Kho xuất: [[inventory/warehouses]].
- Quyền: lập / sửa chứng từ; Ghi sổ ngay cần quyền ghi sổ chứng từ.

# Các bước thực hiện
1. Chọn trên thanh công cụ: Kho xuất, Thu tiền (Ghi công nợ 131 hoặc Tiền mặt 1111), Khách lẻ (dùng cho hoá đơn không có MST người mua), tick / bỏ Ghi sổ ngay.
2. Bấm Chọn tệp XML (chọn nhiều tệp) hoặc kéo thả tệp vào màn.
3. Mỗi hoá đơn hiện một khung: ký hiệu, số, ngày, người mua, tiền hàng, thuế, tổng; khách hàng có sẵn theo MST hoặc "Sẽ tạo khách hàng mới theo MST".
4. Cột Mặt hàng trong phần mềm: kiểm tra dòng đã ghép sẵn (theo lần trước, theo mã hàng, theo tên hàng); dòng chưa ghép thì chọn mặt hàng, hoặc chọn + Tạo dịch vụ mới theo tên dòng.
5. Mặt hàng theo lô (theo dõi lô, tính giá đích danh): ô Lô xuất để trống thì phần mềm tự chọn, hoặc chọn một lô. Mặt hàng theo dõi serial: bấm Serial … dưới mặt hàng để chọn đủ serial.
6. Kho xuất có khai báo vị trí ([[inventory/bins]]): ô Vị trí dưới mặt hàng điền sẵn vị trí đang chứa mặt hàng nhiều nhất tại ngày hoá đơn; kiểm tra hoặc chọn vị trí khác.
7. Bấm Lập hoá đơn bán ở từng khung, hoặc Lập tất cả. Khung đã lập hiện số chứng từ — bấm để mở hoá đơn.

# Các ô / cột chính
- Khách hàng: hoá đơn có MST người mua thì theo MST (chưa có thì tự tạo khách hàng, mã = MST); không MST thì ghi cho Khách lẻ đã chọn.
- Dịch vụ tạo mới: loại dịch vụ, tên theo dòng hoá đơn, thuế suất và đơn giá theo dòng.
- Lô xuất để trống: lấy lô hạn dùng sớm trước, rồi nhập trước; bỏ qua lô hết hạn tại ngày hoá đơn, lô đang thu hồi, phần chờ kiểm tra chất lượng. Một dòng hoá đơn có thể thành nhiều dòng lô trên chứng từ, chiết khấu chia theo số lượng.
- Serial 0/2: đã chọn / số lượng của dòng; chữ đỏ là chưa đủ. Đổi kho xuất hoặc mặt hàng thì lô, serial, vị trí đã chọn bị bỏ.
- Vị trí: danh sách kèm tồn mặt hàng tại ngày hoá đơn. Chữ đỏ "Vị trí còn … / cần …": vị trí không đủ hàng. Kho không bắt buộc ghi vị trí thì chỉ điền sẵn khi vị trí đủ hàng, và để trống được. Dòng chia nhiều lô thì mọi dòng lô dùng chung vị trí này.
- Phần mềm nhớ cách ghép dòng cho lần nhập sau.

# Phần mềm tự kiểm tra
- Chỉ nhận tệp .xml, tối đa 200 tệp một lần, mỗi tệp tối đa 5 MB; hoá đơn phải có số (không nhận bản nháp).
- MST người bán khác MST đơn vị: từ chối — hoá đơn mua nhập ở [[purchase/xml-import]].
- Hoá đơn trùng ký hiệu + số với hoá đơn bán đã có: hiện "Đã nhập: …" và không lập lại.
- Dòng hàng hoá phải chọn mặt hàng và có kho xuất; hoá đơn không MST người mua phải chọn khách lẻ.
- Chứng từ lập ra qua đủ kiểm tra của hoá đơn bán: khoá sổ, tồn kho khi ghi sổ, tồn lô, serial.
- Các lô còn bán được ở kho xuất không đủ: báo số thiếu, không lập (kể cả lưu nháp). Ghi sổ ngay mà thiếu serial: không lập; lưu nháp được, chọn serial sau trên hoá đơn.
- Kho bắt buộc ghi vị trí mà dòng hàng chưa có vị trí: không lập (kể cả lưu nháp). Ghi sổ ngay mà vị trí không đủ hàng: không lập. Một dòng cần lấy ở nhiều vị trí: bỏ tick Ghi sổ ngay, lập nháp với một vị trí, mở hoá đơn bấm chia theo vị trí rồi ghi sổ.
- Hoá đơn thuộc quy trình phê duyệt ([[sys/approval-rules]]): quy trình bật tự gửi duyệt thì hoá đơn được lưu nháp và gửi duyệt luôn, khung hiện người duyệt; không bật thì báo lỗi và không lập gì — bỏ tick Ghi sổ ngay để lưu nháp rồi gửi duyệt trên chứng từ.
- Ghi sổ ngay thì kiểm hạn mức nợ của khách ([[ar/credit]]): ở chế độ chặn mà vượt thì không lập; người có quyền được hỏi Duyệt vượt.
- Tiền hàng / thuế trên chứng từ lệch tổng trên hoá đơn thì hiện cảnh báo vàng — sửa dòng thuế ở [[sales/invoices]] nếu cần.

# Lưu ý
! Hoá đơn nhập từ XML được đánh dấu đã xuất ngoài phần mềm — màn hoá đơn điện tử không phát hành lại.
- Nút lịch sử trên thanh công cụ xem các lần nhập; toàn đơn vị: [[sys/import-history]].

# Liên quan
- [[sales/invoices]], [[sales/einvoices]], [[tax/vat-out]].`;

g['sales/excel-import'] = `# Màn này dùng để làm gì
Nhập hàng loạt từ Excel: hoá đơn bán, hoá đơn mua, hàng bán bị trả lại, trả lại hàng mua, phiếu nhập / xuất / chuyển kho. Mỗi dòng Excel là một dòng hàng; phần mềm gộp thành chứng từ, tính thuế, giá vốn, tồn kho, lô như khi lập tay, cho xem trước rồi mới ghi. Màn này dùng chung với [[purchase/excel-import]] và [[inventory/excel-import]].

# Trước khi bắt đầu
- Mặt hàng, kho, đối tượng, vụ việc, mã thống kê ghi theo mã đã có trong danh mục.
- Hoá đơn ngoại tệ: tỷ giá trong [[cash/currencies]] hoặc ghi ở cột Tỷ giá.
- Quyền: lập / sửa chứng từ; Ghi sổ luôn cần quyền ghi sổ chứng từ.

# Các bước thực hiện
1. Bấm Tải tệp mẫu. Trang hướng dẫn trong tệp giải thích từng cột; cột bắt buộc tô màu.
2. Điền chứng từ: Loại chứng từ (HD, MH, TL, TM, NK, XK, CK hoặc ghi chữ như "Hoá đơn bán"), Ngày chứng từ, Mã hàng, Số lượng là bắt buộc.
3. Bấm Chọn tệp Excel…, tick hoặc bỏ Ghi sổ luôn.
4. Bấm Kiểm tra — phần mềm chạy thử rồi huỷ, hiện từng chứng từ hợp lệ hoặc lỗi kèm dòng Excel.
5. Sửa tệp, chọn lại, Kiểm tra đến khi hết lỗi; bấm Nhập vào phần mềm. Bấm số chứng từ ở kết quả để mở.

# Hoá đơn mua, phiếu nhập kho có mã hàng chưa khai
1. Ở bước Kiểm tra, chứng từ hiện Chờ mã kèm các mã còn thiếu. Bấm Nhập vào phần mềm: chứng từ đủ mã được lập, chứng từ thiếu mã lưu ở thẻ Chờ mã hàng, chưa vào sổ và kho.
2. Mở thẻ Chờ mã hàng. Mỗi mã còn thiếu là một dòng: bấm Thêm mặt hàng (điền sẵn mã, tên, giá theo tệp), hoặc chọn mặt hàng có sẵn khi tệp ghi sai mã. Mặt hàng đã chọn áp cho mọi chứng từ chờ có mã đó; bấm Bỏ ghép để chọn lại.
3. Thêm hoặc sửa mặt hàng ở danh mục cũng được; bấm Tải lại, phần mềm dò lại mã.
4. Tick hoặc bỏ Ghi sổ luôn, bấm Lập ở từng dòng hoặc Lập các chứng từ đủ mã. Chứng từ lỗi ở lại danh sách kèm lý do, chứng từ khác vẫn lập.

# Các ô / cột chính
- Số chứng từ: các dòng cùng loại, cùng số gộp thành một chứng từ; để trống thì mỗi dòng một chứng từ, số tự cấp.
- Mã đối tượng: bắt buộc với hoá đơn, trừ khi TK công nợ / thanh toán ghi 111x / 112x hoặc hàng trả lại có chứng từ gốc.
- TK công nợ / thanh toán: bán, hàng bán trả lại trống = 131; mua, trả lại hàng mua trống = 331; ghi 1111 / 1121 nếu thu / trả tiền ngay. Nhập kho trống = 154, xuất kho trống = 621.
- Đơn giá: bắt buộc với bán, mua, nhập kho; hàng trả lại trống = đơn giá gốc; xuất, chuyển kho bỏ trống.
- Thuế suất GTGT: 0, 5, 8, 10; trống = không chịu thuế.
- Chứng từ gốc (TL, TM): số chứng từ hoặc số hoá đơn gốc — lấy giá vốn, đơn giá, thuế, đối tượng, loại tiền của chứng từ gốc.
- Lô xuất: hàng theo dõi lô hoặc tính giá đích danh; trống = tự lấy lô hạn dùng sớm trước, rồi nhập trước còn ở kho (một dòng có thể tách nhiều lô). Hạn dùng: hoá đơn mua, phiếu nhập của mặt hàng theo dõi hạn dùng.
- Chi phí mua (VND), TK Có chi phí: dòng chi phí mua của hoá đơn mua cùng số, bỏ trống mã hàng.
- Serial, Vị trí: cho mặt hàng theo dõi serial, kho có vị trí.

# Phần mềm tự kiểm tra
- Tệp tối đa 10 MB, đủ cột bắt buộc, có dòng dữ liệu.
- Các dòng cùng chứng từ phải cùng ngày, đối tượng, TK công nợ, ký hiệu / số / ngày hoá đơn, loại tiền, tỷ giá.
- Số chứng từ đã có hoặc dài quá 30 ký tự: lỗi. Hoá đơn bán trùng ký hiệu + số với hoá đơn đã nhập: lỗi.
- Ngoại tệ chỉ cho HD, MH, TL, TM; phiếu chuyển kho cần mã kho nhận, không ghi đối tượng, đơn giá.
- Mã hàng, kho, đối tượng, vụ việc, mã thống kê, vị trí không có trong danh mục: lỗi. Riêng mã hàng của hoá đơn mua, phiếu nhập kho: chờ thêm mã, không phải lỗi. Đơn vị nhiều kho thì phải ghi Mã kho.
- Cùng các kiểm tra như lập tay: khoá sổ, tồn kho khi ghi sổ, lô, serial, số lượng trả lại không vượt chứng từ gốc.
- Ghi sổ luôn hoá đơn bán thì kiểm hạn mức nợ ([[ar/credit]]), cộng dồn các hoá đơn trước trong cùng tệp. Ở chế độ chặn mà vượt: không có quyền duyệt vượt thì dòng báo lỗi; có quyền thì nhập được, dòng hiện "Duyệt vượt: …" ở bước Kiểm tra và khi nhập được ghi nhật ký.
- Tự chọn lô: bán hàng bỏ qua lô hết hạn, lô đang thu hồi; xuất kho vào sản xuất (TK 621, 154) bỏ qua lô đang thu hồi; mọi loại đều không lấy phần chờ kiểm tra chất lượng. Ghi rõ lô hết hạn hoặc đang thu hồi thì dòng báo lỗi.
- Chứng từ thuộc quy trình duyệt ([[sys/approval-rules]]) được báo ngay ở bước Kiểm tra. Khi tick Ghi sổ luôn: quy trình bật tự gửi duyệt thì chứng từ lưu nháp và gửi duyệt, các chứng từ khác vẫn ghi sổ; quy trình không bật thì dòng báo lỗi — bỏ Ghi sổ luôn để nhập nháp rồi gửi duyệt. Người nhập chính là người duyệt và quy trình cho tự qua thì ghi sổ luôn.

# Lưu ý
! Chỉ cần một chứng từ lỗi là không ghi chứng từ nào; sửa hết lỗi rồi nhập lại cả tệp.
- Chứng từ chờ mã hàng được nhắc ở Việc cần làm và khi kiểm tra trước khoá sổ. Xoá khỏi danh sách chờ thì muốn lập phải nhập lại từ tệp.
- Lịch sử các lần nhập: nút lịch sử trên thanh công cụ hoặc [[sys/import-history]].

# Liên quan
- [[sales/invoices]], [[sales/returns]], [[purchase/invoices]], [[inventory/receipts]], [[inventory/issues]], [[inventory/transfers]].`;

g['sales/warranty'] = `# Màn này dùng để làm gì
Tiếp nhận và theo dõi phiếu dịch vụ sau bán: bảo hành, sửa chữa, bảo trì, lắp đặt thiết bị của khách — theo serial, theo mặt hàng (thiết bị không có serial) hoặc theo hợp đồng dịch vụ. Phiếu ghi người xử lý, hạn xử lý, kết quả, ngày trả khách. Bản thân phiếu không ghi sổ; linh kiện xuất và hoá đơn thu phí lập từ phiếu mới đi vào sổ sách, và được cộng lại trên dòng phiếu (giá vốn linh kiện, doanh thu).

# Trước khi bắt đầu
- Mặt hàng cần tra bảo hành phải bật Theo dõi số serial và có số tháng Bảo hành (tháng) ở [[inventory/items]]; serial được ghi khi nhập / xuất / bán.
- Kỹ thuật viên là đối tượng được đánh dấu nhân viên ([[gl/employees]]); khách hàng có ở [[ar/customers]].
- Thiết bị theo hợp đồng bảo trì: khai hợp đồng ở [[sales/service-contracts]].
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để thêm, sửa, xoá, xuất linh kiện, lập hoá đơn.

# Tiếp nhận phiếu
1. Bấm Mới (hoặc từ [[sales/serials]] bấm Lập phiếu bảo hành; từ [[sales/maintenance-schedule]] chọn Lập phiếu bảo trì — phiếu được điền sẵn).
2. Chọn Loại: Bảo hành, Sửa chữa, Bảo trì, Lắp đặt.
3. Gõ / quét Serial rồi Enter: phần mềm hiện mặt hàng, tình trạng, khách mua, ngày bán và hạn bảo hành còn hay hết tại ngày nhận; khách hàng tự điền theo khách đã mua. Nhiều serial khớp thì bấm chọn đúng serial. Không có serial thì chọn Thiết bị (không có serial).
4. Nhập Ngày nhận, Yêu cầu / lỗi khách báo (bắt buộc), Người liên hệ.
5. Hợp đồng dịch vụ: để trống thì phần mềm tự tìm hợp đồng còn hiệu lực có serial này. Phiếu loại Bảo trì có thêm ô Kỳ bảo trì.
6. Chọn Kỹ thuật viên, Ưu tiên (Thấp / Bình thường / Cao / Khẩn), Hạn xử lý.
7. Bấm Lưu. Số phiếu để trống thì tự cấp.

# Xử lý, trả khách
- Mở lại phiếu (nhấp đúp hoặc Sửa) để đổi Xử lý: Đã nhận → Đang sửa → Đã sửa xong → Đã trả khách, hoặc Từ chối bảo hành; ghi Kết quả xử lý, Ngày trả khách.
- Xuất linh kiện: mở phiếu xuất kho gắn phiếu dịch vụ, TK ghi Nợ mặc định 6415 (chi phí bảo hành) khi diện chi trả là Bảo hành / Theo hợp đồng, 632 khi Tính phí. Nhập dòng linh kiện rồi ghi sổ.
- Lập hoá đơn: mở hoá đơn bán gắn phiếu, điền sẵn khách hàng; nhập dòng linh kiện, tiền công cần thu. Nút chỉ bấm được khi phiếu có khách hàng.
- In phiếu: phiếu A4 để khách ký khi giao và khi nhận lại thiết bị, có danh sách linh kiện và hoá đơn đã lập.

# Các ô / cột chính
- Chi trả: phần mềm tự xét khi lưu theo ngày nhận — phiếu bảo trì theo hợp đồng còn hiệu lực → Theo hợp đồng; còn hạn bảo hành của lần bán gần nhất → Bảo hành; thuộc hợp đồng còn hiệu lực → Theo hợp đồng; còn lại → Tính phí.
- Hạn bảo hành = ngày bán + số tháng bảo hành của lần bán, trừ 1 ngày.
- Tiền công: số dự kiến thu khách, không tự đưa vào hoá đơn. Chi phí khác (đi lại, thuê ngoài…): chỉ theo dõi, không ghi sổ.
- Linh kiện (giá vốn), Doanh thu: cộng từ phiếu xuất kho và hoá đơn bán đã ghi sổ gắn phiếu. Chứng từ: số các chứng từ đã gắn.
- Hạn xử lý quá ngày mà phiếu chưa xong / chưa trả / chưa từ chối thì dòng tô đỏ, ghi quá hạn.

# Phần mềm tự kiểm tra
- Phải chọn serial, mặt hàng hoặc hợp đồng; phiếu loại Bảo hành bắt buộc có serial.
- Ngày trả khách, Hạn xử lý không được trước ngày nhận; tiền công, chi phí không âm.
- Kỳ bảo trì chỉ ghi ở phiếu bảo trì có hợp đồng; mỗi kỳ của một hợp đồng chỉ một phiếu.
- Hợp đồng có danh sách thiết bị thì serial phải thuộc hợp đồng đó.
- Kỹ thuật viên phải là đối tượng đánh dấu nhân viên. Số phiếu không trùng.
- Phiếu đã có chứng từ gắn thì không xoá được — xoá chứng từ (hoặc bỏ gắn phiếu) trước.

# Lưu ý
! Diện chi trả chỉ tính lại khi lưu phiếu: đổi ngày nhận, serial hay hợp đồng thì bấm Lưu để phần mềm xét lại.
- Lọc Đang mở (mọi ngày) / Quá hạn xử lý (mọi ngày) bỏ qua khoảng ngày, để thấy cả phiếu tồn từ kỳ trước.
- Lưới xuất Excel được.

# Liên quan
- [[sales/serials]], [[sales/service-contracts]], [[sales/maintenance-schedule]].
- Chứng từ lập từ phiếu: [[inventory/issues]], [[sales/invoices]].`;

g['sales/service-contracts'] = `# Màn này dùng để làm gì
Khai hợp đồng dịch vụ, bảo trì với khách hàng: thời hạn, phí, chu kỳ bảo trì định kỳ và danh sách thiết bị (serial) được phục vụ. Trong thời hạn, phiếu dịch vụ của thiết bị thuộc hợp đồng được xét diện Theo hợp đồng. Nếu chọn phân bổ phí, phần mềm tự lập khoản doanh thu chưa thực hiện để chuyển dần từ 3387 vào doanh thu ở bước cuối kỳ.

# Trước khi bắt đầu
- Khách hàng có ở [[ar/customers]] (đối tượng phải được đánh dấu khách hàng).
- Serial thiết bị đã có trong hệ thống (đã ghi khi nhập / xuất / bán) — xem [[sales/serials]].
- Phân bổ phí: chứng từ thu phí của khách (vd hoá đơn bán dịch vụ có TK doanh thu 3387) đã ghi sổ, ghi Có 3387.
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để thêm, sửa, xoá.

# Thêm hợp đồng
1. Bấm Mới.
2. Nhập Số hợp đồng, Nội dung, chọn Khách hàng (đều bắt buộc).
3. Nhập Phí hợp đồng, Từ ngày, Đến ngày (mặc định một năm từ hôm nay).
4. Chu kỳ bảo trì (tháng): mặc định 3; 0 = không bảo trì định kỳ (chỉ sửa chữa khi có yêu cầu).
5. Thiết bị theo hợp đồng: mỗi dòng một serial; để trống = không giới hạn thiết bị. Serial trùng số ở nhiều mặt hàng thì ghi MÃHÀNG/SERIAL.
6. Muốn ghi doanh thu dần: tích Phân bổ phí vào doanh thu theo thời hạn hợp đồng, chọn TK doanh thu (mặc định 5113) và Chứng từ thu phí (ghi Có 3387). Phần mềm hiện số tháng và số phân bổ mỗi tháng.
7. Bấm Lưu.

# Xem, sửa, xoá
- Chọn hợp đồng: khung dưới liệt kê thiết bị và các kỳ bảo trì (Kế hoạch, Sắp đến hạn, Quá hạn, Đang làm, Đã làm, Đã đóng). Chuột phải vào kỳ chưa có phiếu → Lập phiếu bảo trì.
- Sửa: nhấp đúp hoặc bấm Sửa. Bỏ tích Đang hiệu lực để ngừng hợp đồng (dòng hiện mờ).
- Bấm Lịch bảo trì để xem kỳ của mọi hợp đồng.

# Các ô / cột chính
- Kỳ bảo trì: Từ ngày cộng 1, 2, 3… lần chu kỳ, đến hết Đến ngày.
- Hiệu lực: Đang hiệu lực khi đang dùng và hôm nay trong thời hạn; Ngoài thời hạn; Ngừng.
- Phân bổ vào TK, Chứng từ thu phí ("Chưa gắn" khi có phân bổ mà chưa chọn chứng từ), Đã phân bổ, Còn lại (3387).
- Số tháng phân bổ: từ Từ ngày đến hết Đến ngày, lẻ ngày làm tròn lên một tháng; phân bổ từ tháng của Từ ngày. Bút toán Nợ 3387 / Có TK doanh thu ghi ở [[gl/period-end]].

# Phần mềm tự kiểm tra
- Bắt buộc số hợp đồng (không trùng), nội dung, khách hàng; Đến ngày không trước Từ ngày; chu kỳ 0–60 tháng; phí không âm.
- Phân bổ phí cần phí lớn hơn 0; chứng từ thu phí phải đã ghi sổ của đơn vị và có ghi Có 3387.
- Serial phải có trong hệ thống; trùng ở nhiều mặt hàng thì báo cần ghi mã hàng.
- Đã lập phiếu bảo trì theo kỳ thì không đổi Từ ngày, chu kỳ được.
- Phí đã phân bổ ở cuối kỳ: không bỏ phân bổ / xoá hợp đồng, không đổi TK doanh thu hay tháng bắt đầu; phí không được nhỏ hơn số đã phân bổ.
- Hợp đồng đã có phiếu dịch vụ thì không xoá được — bỏ tích Đang hiệu lực.

# Lưu ý
! Khoản phân bổ lập tự động theo hợp đồng không sửa ở [[gl/deferred-revenues]] — sửa phí, thời hạn, TK doanh thu ngay trên hợp đồng.
- Chỉ chứng từ thu phí chưa gắn khoản doanh thu chưa thực hiện nào khác mới hiện trong danh sách chọn.

# Liên quan
- [[sales/maintenance-schedule]], [[sales/warranty]], [[gl/deferred-revenues]], [[gl/period-end]].`;

g['sales/maintenance-schedule'] = `# Màn này dùng để làm gì
Liệt kê các kỳ bảo trì định kỳ của mọi hợp đồng dịch vụ đang hiệu lực trong khoảng ngày, cho biết kỳ nào quá hạn, sắp đến hạn, đã lập phiếu, đã làm xong — để điều phối kỹ thuật viên và lập phiếu bảo trì. Màn chỉ xem và lập phiếu, không ghi sổ.

# Trước khi bắt đầu
- Hợp đồng có Chu kỳ bảo trì (tháng) lớn hơn 0 và đang hiệu lực ở [[sales/service-contracts]].
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để lập phiếu bảo trì.

# Các bước thực hiện
1. Chọn khoảng Từ … đến (mặc định cả năm hiện tại), bấm Làm tươi nếu cần.
2. Xem dòng báo số kỳ quá hạn / sắp đến hạn chưa lập phiếu trên thanh công cụ.
3. Nhấp đúp vào kỳ chưa có phiếu, hoặc chuột phải → Lập phiếu bảo trì: màn [[sales/warranty]] mở phiếu loại Bảo trì điền sẵn hợp đồng, khách hàng, Kỳ bảo trì, ngày nhận bằng ngày của kỳ và nội dung "Bảo trì định kỳ theo hợp đồng…".
4. Ghi kỹ thuật viên, hạn xử lý rồi lưu phiếu. Quay lại màn này, kỳ chuyển sang Đang làm; khi phiếu Đã sửa xong hoặc Đã trả khách thì kỳ là Đã làm.

# Các ô / cột chính
- Kỳ bảo trì: ngày bắt đầu hợp đồng cộng 1, 2, 3… lần chu kỳ, không quá ngày hết hạn.
- Tình trạng: Quá hạn (qua ngày, chưa có phiếu — dòng tô đỏ), Sắp đến hạn (trong 7 ngày tới), Kế hoạch, Đang làm (đã có phiếu chưa xong), Đã làm, Đã đóng (phiếu bị từ chối bảo hành).
- Phiếu bảo trì, Xử lý: số phiếu đã lập cho kỳ và trạng thái của phiếu.

# Phần mềm tự kiểm tra
- Mỗi kỳ của một hợp đồng chỉ một phiếu: kỳ đã có phiếu thì không lập thêm được.
- Hợp đồng đã có phiếu theo kỳ thì không đổi được ngày bắt đầu, chu kỳ (để kỳ không bị lệch).

# Lưu ý
- Hợp đồng bỏ tích Đang hiệu lực không còn hiện kỳ ở màn này.
- Lưới xuất Excel được.

# Liên quan
- [[sales/service-contracts]], [[sales/warranty]].`;

g['sales/serials'] = `# Màn này dùng để làm gì
Tra cứu từng số serial: đang ở kho nào hay đã bán cho khách nào, ngày bán, hạn bảo hành, chứng từ gần nhất và toàn bộ lịch sử nhập – xuất – chuyển kho, các lần bảo hành. Dùng khi khách mang thiết bị tới bảo hành, khi cần in giấy bảo hành hoặc kiểm tra đường đi của một thiết bị. Màn chỉ xem, không ghi sổ.

# Trước khi bắt đầu
- Mặt hàng bật Theo dõi số serial ở [[inventory/items]]; serial được ghi trên chứng từ nhập / xuất / bán hoặc ở tồn đầu kỳ.
- Số tháng bảo hành: ô Bảo hành (tháng) của mặt hàng (0 = không bảo hành).
- Quyền: xem chứng từ; lập / sửa chứng từ để lập phiếu bảo hành.

# Các bước thực hiện
1. Gõ serial hoặc mã hàng vào ô tìm, Enter; hoặc chọn mặt hàng, chọn Tình trạng (Trong kho / Đã bán / Đã xuất / Đã trả NCC).
2. Chọn một serial: khung Lịch sử bên dưới hiện các chứng từ (cả chứng từ nháp, cột Ghi sổ), kho, kho nhận, số tháng bảo hành; tiêu đề khung liệt kê các phiếu bảo hành đã có. Bấm số chứng từ để mở.
3. Lập phiếu bảo hành: mở [[sales/warranty]] với serial đang chọn (serial đã bán → loại Bảo hành, còn lại → Sửa chữa).
4. In giấy bảo hành: chỉ cho serial Đã bán; in theo chứng từ bán gần nhất (hoá đơn bán hoặc phiếu giao hàng).

# Các ô / cột chính
- Tình trạng: Trong kho; Đã bán (lần xuất gần nhất là bán cho khách); Đã xuất (xuất khác); Đã trả NCC.
- Khách hàng, Ngày bán: theo lần bán gần nhất.
- Bảo hành đến = ngày bán + số tháng bảo hành của lần bán, trừ 1 ngày; chữ đỏ "(hết hạn)" khi đã qua hôm nay.

# Phần mềm tự kiểm tra
- Serial chưa bán, hoặc khách đã trả lại: không in giấy bảo hành.
- Serial bán không kèm thời hạn bảo hành: không in được giấy bảo hành.

# Lưu ý
- Chỉ hiện serial đã có trên chứng từ hoặc tồn đầu kỳ; tối đa 5.000 serial mỗi lần tìm — lọc theo mặt hàng nếu nhiều.
- Lưới xuất Excel được.

# Liên quan
- [[sales/warranty]], [[sales/service-contracts]], [[inventory/serials]], [[sales/invoices]].`;

g['sales/rebates'] = `# Màn này dùng để làm gì
Quản lý thoả thuận chiết khấu thương mại theo doanh số / số lượng với khách hàng: bậc thang, kỳ quyết toán, phạm vi hàng. Cuối mỗi kỳ, phần mềm tính căn cứ từ hoá đơn bán đã ghi sổ, chia số chiết khấu cho từng dòng hoá đơn (bảng kê) và lập chứng từ giảm giá hàng bán: ghi Nợ TK chiết khấu thương mại đã chọn và Nợ thuế GTGT đầu ra, Có công nợ của khách hàng.

# Trước khi bắt đầu
- Chọn TK chiết khấu thương mại cho khách hàng (ghi Nợ khi quyết toán) ở [[sys/settings]], mục Chiết khấu thương mại theo doanh số. Muốn trích trước hằng tháng: chọn thêm TK Nợ / TK Có trích trước.
- Khách hàng đánh dấu khách hàng ở [[ar/customers]]; hợp đồng bán (nếu gắn) ở [[sales/contracts]].
- Quyền: quyền lập thoả thuận chiết khấu để thêm, sửa, nhân bản; quyền duyệt / quyết toán chiết khấu để duyệt, đóng, quyết toán, huỷ quyết toán.

# Lập và duyệt thoả thuận
1. Thẻ Thoả thuận → Thêm thoả thuận. Nhập Số thoả thuận, Tên, Khách hàng, Hiệu lực từ / Đến, Kỳ quyết toán (Tháng, Quý, Nửa năm, Năm, Cả thời hạn).
2. Chọn Căn cứ chọn bậc (Doanh số chưa thuế VND / Số lượng), Cách áp bậc, Mức chiết khấu; tích Trừ hàng trả lại, giảm giá trong kỳ nếu thoả thuận quy định.
3. Nhập Bậc chiết khấu (Ngưỡng, mức); Phạm vi hàng theo mặt hàng / nhóm hàng (trống = mọi hàng). Bấm Lưu — thoả thuận ở trạng thái Nháp.
4. Nhấp đúp thoả thuận → Duyệt. Nhân bản cho đối tượng khác tạo bản nháp số "số gốc-mã đối tượng".

# Quyết toán kỳ
1. Trong thoả thuận, bấm Xem / quyết toán ở kỳ đã đến hạn.
2. Xem căn cứ, bậc đạt, chiết khấu, thuế GTGT và bảng từng dòng hoá đơn; Excel bảng kê để gửi khách.
3. Chọn Cách quyết toán: Hoá đơn điều chỉnh kèm bảng kê (nhập Ngày quyết toán) hoặc Trừ trên hoá đơn bán của lần mua cuối cùng / kỳ sau (chọn Hoá đơn bán được trừ). Kỳ không đạt bậc: Chốt kỳ không có chiết khấu.
4. Bấm Quyết toán / Chốt kỳ. Chứng từ giảm giá lập mỗi mặt hàng × thuế suất một dòng; phần đã trích trước của kỳ được hoàn nhập vào ngày quyết toán.
5. Bảng kê: xem lại, xuất Bảng kê kèm hoá đơn điều chỉnh. Lập hoá đơn điện tử điều chỉnh giảm từ chứng từ giảm giá.

# Các ô / cột chính
- Đạt bậc áp cho toàn bộ: căn cứ đạt ngưỡng nào thì áp mức bậc đó cho cả căn cứ. Luỹ tiến từng phần: mỗi khoảng áp mức của bậc đó; phần dưới ngưỡng bậc đầu không có chiết khấu.
- Mức: % doanh số; Tiền / đơn vị (chỉ với căn cứ số lượng); Tiền cố định (chỉ với cách áp cho toàn bộ).
- Căn cứ: dòng hoá đơn bán đã ghi sổ của khách trong kỳ (theo ngày chứng từ), trong phạm vi hàng; trừ hàng bán trả lại, giảm giá phát sinh trong kỳ nếu có tích.
- Thẻ Tiến độ kỳ đang chạy: căn cứ đến ngày xem, bậc đạt, còn thiếu đến bậc sau, chiết khấu ước tính, đã trích trước. Thẻ Sổ quyết toán: các lần quyết toán.

# Phần mềm tự kiểm tra
- Thời hạn tối đa 10 năm; 1–50 bậc, ngưỡng không trùng, không âm; tỷ lệ tối đa 100%.
- Chỉ sửa / xoá thoả thuận Nháp; đã quyết toán hoặc trích trước thì không bỏ duyệt được.
- Thoả thuận chưa duyệt không quyết toán được; mỗi kỳ quyết toán một lần.
- Ngày quyết toán không trước ngày đầu kỳ, hoá đơn cuối của bảng kê, tháng trích trước cuối cùng.
- Kỳ có hoá đơn ngoại tệ: không quyết toán tự động — lập chứng từ giảm giá tay.
- Trừ trên hoá đơn: phải là hoá đơn bán VND đã ghi sổ của chính khách, không trước hoá đơn cuối của bảng kê, chưa có hoá đơn điện tử; chiết khấu không vượt giá trị hàng cùng thuế suất còn lại trên hoá đơn đó.
- Chiết khấu chia cho một dòng vượt giá trị dòng thì báo lỗi.

# Lưu ý
! Huỷ quyết toán xoá chứng từ giảm giá và chứng từ hoàn nhập trích trước (tháng phải chưa khoá sổ). Hoá đơn được trừ đã có hoá đơn điện tử thì phải huỷ hoá đơn điện tử trước.
- Bảng kê báo lệch khi chứng từ trong kỳ thay đổi sau quyết toán — huỷ và quyết toán lại nếu cần.
- Trích trước hằng tháng chạy ở [[gl/period-end]]. [[overview/todo]] nhắc kỳ chưa quyết toán.

# Liên quan
- [[sales/allowances]], [[sales/einvoices]], [[purchase/rebates]], [[ar/ledger]].`;

g['sales/availability'] = `# Màn này dùng để làm gì
Cho biết các dòng đơn đặt hàng bán đang mở có giao đúng hạn được không: tồn kho hiện có cộng hàng sắp về được chia cho các dòng đơn theo hạn giao (đến hạn trước giao trước). Dòng thiếu hàng hiện số thiếu và ngày sớm nhất đủ hàng, để kế toán kho / bán hàng đặt mua, giục sản xuất, lấy hàng từ kho khác hoặc hẹn lại khách. Màn không ghi sổ; chỉ đổi kho xuất / chia dòng đơn bán và lập lệnh điều chuyển khi bấm.

# Trước khi bắt đầu
- Đơn đặt hàng bán ở trạng thái đang mở, có ngày giao: [[sales/orders]]. Hàng sắp về lấy từ [[purchase/orders]] và lệnh sản xuất đang thực hiện.
- Chỉ xét mặt hàng tồn kho (không tính dịch vụ).

# Các bước thực hiện
1. Lọc theo Hạn giao đến, Khách hàng, Mặt hàng. Mặc định tích Chỉ dòng không đủ hàng; bỏ tích để xem mọi dòng đang mở.
2. Đọc cột Đáp ứng: Đủ hàng; Trễ N ngày (đủ nhưng hàng về sau ngày giao); Chưa có nguồn (tồn và hàng sắp về không đủ — dòng tô đỏ, cần đặt mua / sản xuất thêm); Cần chuyển kho (cả đơn vị đủ nhưng kho xuất ghi trên đơn không đủ).
3. Nhấp đúp một dòng để xem diễn biến tồn của mặt hàng: từng ngày nhập / xuất dự kiến, tồn dự kiến, số hứa giao được, dòng đơn bán thiếu bao nhiêu và ngày đủ.
4. Dòng có kho xuất mà chưa đủ: bấm Xem ở cột Nguồn khác. Bảng liệt kê các kho khác dư hàng: kho cùng nhà máy và kho của nhà máy khác — số ngày vận chuyển lấy theo mặt hàng ở [[costing/plants]] (nhà máy nhận, nhà máy cấp), ngày phải gửi, ngày về kho xuất, số dư ra được vào ngày phải gửi mà không lấy hàng đã hứa cho đơn khác. Kho đủ đúng hạn xếp trước, rồi kho về kịp nhiều hơn.
5. Lấy hàng từ kho khác — chọn một trong hai cách:
   - Xuất thẳng từ kho đó: ghi số lượng, bấm Xuất từ kho này. Ghi cả số còn phải giao (dòng chưa giao gì) = đổi kho xuất của dòng đơn sang kho đó. Ghi ít hơn = chia dòng: số đó thành một dòng mới ngay sau dòng gốc, xuất ở kho đó, cùng đơn giá, tỷ lệ chiết khấu, thuế suất, khuyến mại, mã thống kê, đơn vị tính; dòng gốc giữ phần còn lại ở kho cũ. Bấm Chia theo gợi ý để chia phần thiếu sang các kho theo thứ tự gợi ý (mỗi kho lấy tối đa số dư ra được, chỉ kho về kịp hạn).
   - Đưa hàng về kho xuất (kho của nhà máy khác): ghi số lượng, bấm Lập lệnh điều chuyển: phần mềm lập lệnh từ kho đó về kho xuất, ngày xuất là ngày phải gửi, phải đến ngày theo số ngày vận chuyển. Theo dõi, xuất hàng ở [[inventory/plant-transfers]]. Kho cùng nhà máy: lập phiếu chuyển kho.
6. Phiếu giao hàng / hoá đơn lập từ đơn sau đó lấy kho xuất theo từng dòng.

# Các ô / cột chính
- Hạn giao: ngày giao của đơn; đơn không ghi ngày giao lấy ngày đặt. Chữ đỏ khi hạn đã qua.
- Còn phải giao: số lượng dòng đơn trừ phần đã xuất / lập hoá đơn đã ghi sổ.
- Giao đúng hạn được, Thiếu, Ngày đủ hàng: xét cả đơn vị.
- Kho xuất, Thiếu ở kho xuất: xét riêng kho ghi trên dòng đơn, gồm tồn của kho, đơn mua nhận về kho, đơn bán xuất ở kho, lệnh sản xuất theo kho thành phẩm và kho vật tư. Đơn, lệnh chưa ghi kho không tính cho kho nào.
- Nguồn hàng: tồn đến hết hôm nay, đơn mua đang mở phần còn lại (theo ngày giao của đơn mua), lệnh sản xuất đang thực hiện, chứng từ kho ghi sổ ngày sau, lệnh điều chuyển giữa nhà máy đang mở (phần chưa xuất và đang đi đường về kho nhận vào ngày phải đến; phần chưa xuất là nhu cầu ở kho xuất vào ngày xuất). Cùng ngày giao thì đơn đặt trước giao trước; nguyên vật liệu cho lệnh sản xuất được ưu tiên.
- Hàng đang khoá kiểm tra chất lượng, lô đang thu hồi có chặn không tính vào tồn dùng được (hàng chờ kiểm có thể được tính nếu đơn vị chọn ở [[sys/settings]]).
- Hứa giao được (trong cửa sổ diễn biến): số còn nhận thêm đơn giao vào ngày đó mà không lấy hàng đã hứa cho các đơn khác.

# Lưu ý
- Không tính dự báo bán hàng, đề nghị mua.
- Đổi kho / chia dòng: chỉ đơn đang thực hiện, cần quyền sửa chứng từ, kho trong phạm vi dữ liệu của người dùng; kho đích là kho đang dùng, không phải kho đi đường, kho hàng gửi bán (157), kho tại bên gia công. Chỉ chuyển phần chưa lập phiếu giao / hoá đơn (kể cả chứng từ chưa ghi sổ) — phần đã lập ở lại dòng gốc để giữ liên kết. Mỗi dòng tính lại tiền như khi lập đơn (chiết khấu nhập bằng tiền chia theo số lượng, phần lẻ ở dòng gốc); tổng tiền đơn cộng lại theo các dòng. Dòng nhập theo đơn vị quy đổi: số chia phải ra tối đa 3 số lẻ theo đơn vị đó. Nhật ký thay đổi của đơn ghi lại.
- [[sys/settings]], mục Khả năng đáp ứng đơn bán: Kiểm tra đủ hàng khi lập đơn bán hàng (chỉ cảnh báo, không chặn lưu) và số ngày nhắc trước; [[overview/todo]] nhắc dòng không đủ hàng có hạn giao trong số ngày đó.
- Lưới xuất Excel được.

# Liên quan
- [[sales/orders]], [[sales/order-progress]], [[purchase/orders]], [[purchase/mrp]], [[inventory/stock-summary]].`;

g['sales/commission-rules'] = `# Màn này dùng để làm gì
Khai chính sách hoa hồng cho nhân viên bán hàng: tỷ lệ % trên doanh thu thuần hoặc lãi gộp, áp cho một nhân viên hay mọi nhân viên, một mặt hàng, một nhóm hàng hay mọi hàng, trong khoảng hiệu lực. Chính sách được dùng ở [[sales/commissions]] để tính và hạch toán hoa hồng theo hoá đơn bán.

# Trước khi bắt đầu
- Nhân viên bán hàng là đối tượng được đánh dấu nhân viên ([[gl/employees]]).
- Mặt hàng, nhóm hàng: [[inventory/items]], [[inventory/item-groups]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter).
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá; chuột phải vào dòng có Sửa, Xoá, Lịch sử thay đổi.
3. Bấm Lịch sử để xem ai sửa gì, lúc nào. Lưới xuất Excel được; chính sách ngừng áp dụng hiện mờ.

# Các ô / cột chính
- Tên chính sách (bắt buộc), Đang áp dụng: bỏ tích thì không còn dùng khi tính hoa hồng.
- Nhân viên bán hàng: trống = mọi nhân viên.
- Mặt hàng / Nhóm hàng: chọn một trong hai; trống cả hai = mọi hàng.
- Căn cứ tính (bắt buộc): Doanh thu thuần = tiền hàng sau chiết khấu, chưa thuế; Lãi gộp = doanh thu thuần − giá vốn.
- Tỷ lệ hoa hồng (%) (bắt buộc), Hiệu lực từ ngày / Đến ngày: trống = không giới hạn.

# Chính sách nào được áp
- Mỗi dòng hoá đơn lấy một chính sách khớp cụ thể nhất: nhân viên + mặt hàng > nhân viên + nhóm hàng > nhân viên > mặt hàng > nhóm hàng > chung.
- Cùng mức cụ thể thì lấy chính sách có Hiệu lực từ ngày muộn hơn, rồi chính sách lập sau.
- Ngày xét hiệu lực là ngày hạch toán của hoá đơn.

# Phần mềm tự kiểm tra
- Căn cứ chỉ là doanh thu thuần hoặc lãi gộp; tỷ lệ từ 0 đến 100%, tối đa 3 số lẻ.
- Đến ngày không trước Từ ngày.
- Không chọn cả mặt hàng và nhóm hàng; nhân viên phải là đối tượng đánh dấu nhân viên; mặt hàng, nhóm hàng phải thuộc đơn vị đang làm việc.

# Lưu ý
! Căn cứ Lãi gộp dùng giá vốn trên dòng hoá đơn: chạy [[inventory/recalc-cost]] trước khi tính hoa hồng.
- Sửa chính sách sau khi đã hạch toán: lần hạch toán sau chỉ ghi phần chênh lệch.

# Liên quan
- [[sales/commissions]], [[sales/invoices]].`;

g['sales/commissions'] = `# Màn này dùng để làm gì
Tính hoa hồng của từng nhân viên bán hàng theo hoá đơn bán và hàng bán bị trả lại đã ghi sổ trong kỳ, theo [[sales/commission-rules|chính sách hoa hồng]]; ghi nhận khi xuất hoá đơn hoặc theo tiền đã thu. Phần chưa hạch toán được ghi bằng một phiếu kế toán: Nợ TK chi phí (mặc định 6411) / Có TK phải trả (mặc định 3341), mỗi nhân viên một dòng.

# Trước khi bắt đầu
- Hoá đơn bán ghi ô NV bán hàng ([[sales/invoices]]); hàng trả lại lấy nhân viên của hoá đơn gốc.
- Đã khai chính sách ở [[sales/commission-rules]]. Căn cứ lãi gộp: chạy [[inventory/recalc-cost]] trước.
- Quyền: xem báo cáo để mở màn; ghi sổ chứng từ để hạch toán, huỷ hạch toán.

# Các bước thực hiện
1. Chọn Hoá đơn từ … đến (mặc định tháng hiện tại).
2. Chọn cách ghi nhận: Ghi nhận khi xuất hoá đơn, hoặc Theo tiền đã thu và ngày thu tới.
3. Xem bảng theo nhân viên; bấm một nhân viên để lọc chi tiết theo hoá đơn bên dưới (bấm lại để xem tất cả). Bấm số chứng từ để mở.
4. Bấm Hạch toán (kèm số cần hạch toán), chọn Ngày hạch toán, TK chi phí (Nợ), TK phải trả (Có), bấm Hạch toán.
5. Các lần hạch toán: xem phiếu đã lập; huỷ được lần gần nhất (phiếu kế toán bị xoá).

# Các ô / cột chính
- Hoa hồng = căn cứ × tỷ lệ của chính sách, làm tròn đồng, tính từng dòng hàng; trả lại mang số âm. Cột Chính sách cho biết chính sách đã dùng.
- Được hưởng: ghi nhận khi xuất hoá đơn = toàn bộ hoa hồng; theo tiền đã thu = hoa hồng × tỷ lệ đã thu của hoá đơn tới ngày thu tới (cột Đã thu). Hoá đơn không ghi nợ 131 coi như đã thu đủ.
- Đã hạch toán: cộng mọi lần đã hạch toán của hoá đơn. Cần hạch toán = Được hưởng − Đã hạch toán; số âm (chữ đỏ) được ghi ngược Nợ phải trả / Có chi phí.
- Hoá đơn đã hạch toán nay bị xoá / bỏ ghi sổ / đổi nhân viên hiện dòng "Hoá đơn đã xoá / bỏ ghi sổ / đổi NV" để ghi giảm.

# Phần mềm tự kiểm tra
- Đến ngày không trước từ ngày.
- TK chi phí phải là TK loại 6; TK phải trả phải là 334, 338 hoặc 331.
- Không có số cần hạch toán thì báo "Không có hoa hồng nào cần hạch toán trong kỳ."
- Chỉ huỷ được lần hạch toán gần nhất; tháng đã khoá sổ thì không hạch toán / huỷ được.

# Lưu ý
! Hoá đơn chưa ghi NV bán hàng không được tính hoa hồng — màn báo số hoá đơn như vậy trong kỳ.
- Hạch toán nhiều lần trong kỳ an toàn: mỗi lần chỉ ghi phần chênh lệch so với các lần trước.
- Lưới xuất Excel được.

# Liên quan
- [[sales/commission-rules]], [[sales/invoices]], [[sales/returns]], [[ar/aging]], [[gl/journal-vouchers]].`;

g['sales/promotions'] = `# Màn này dùng để làm gì
Khai chương trình khuyến mại bán hàng: chiết khấu %, giảm tiền hoặc tặng hàng khi khách mua đủ điều kiện trong thời gian chương trình. Chương trình không tự ghi sổ; khi lập hoá đơn bán, đơn đặt hàng, báo giá, bấm Áp khuyến mại để phần mềm điền chiết khấu từng dòng và thêm dòng hàng tặng giá 0. Kết quả xem ở [[sales/promotion-sales]].

# Trước khi bắt đầu
- Nhóm khách hàng ([[ar/partner-groups]]) nếu chương trình chỉ cho một nhóm khách; mặt hàng, nhóm hàng ở [[inventory/items]], [[inventory/item-groups]].
- Áp theo kênh / khu vực / loại điểm bán: khai ở [[sales/dms-setup]], điểm bán ở [[sales/dms-outlets]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter).
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá; chuột phải vào dòng có Sửa, Xoá, Lịch sử thay đổi.
3. Bấm Lịch sử để xem ai sửa gì, lúc nào. Lưới xuất Excel được; chương trình bỏ tích Đang áp dụng hiện mờ.

# Các ô / cột chính
- Mã chương trình (bắt buộc, không trùng), Tên chương trình, Từ ngày, Đến ngày (bắt buộc), Đang áp dụng.
- Nhóm khách: trống = mọi khách.
- Mặt hàng mua hoặc Nhóm hàng mua: trống = mọi hàng.
- Số lượng mua tối thiểu, Tiền hàng tối thiểu (đ): cộng trên các dòng hàng trong phạm vi của chứng từ.
- Loại ưu đãi: Chiết khấu % (ô Chiết khấu (%)); Giảm tiền trên hoá đơn (ô Số tiền giảm, chia cho các dòng theo tiền hàng); Tặng hàng (Hàng tặng, Số lượng tặng, Mua mỗi — vd mua 10 tặng 1: Mua mỗi 10, Số lượng tặng 1; trống = tặng một lần).
- Kênh (mã thống kê), Khu vực bán hàng (gồm khu vực con), Loại điểm bán: trống = mọi khách. Kênh lấy theo kênh của điểm bán, điểm bán không có kênh thì theo mã thống kê của khu vực. Đã chọn một trong ba ô thì khách chưa là điểm bán không được áp.
- Ngân sách tiền giảm (chiết khấu %, giảm tiền) hoặc Ngân sách hàng tặng (số lượng): trống = không giới hạn. Đã dùng = cộng trên đơn bán chưa huỷ (kể cả nháp), hoá đơn bán không lập từ đơn, phần ưu đãi hoá đơn lập từ đơn cho nhiều hơn đơn, và đơn gửi nhà phân phối; cột Ngân sách còn trong lưới.
- Số thông báo / đăng ký khuyến mại, Ngày thông báo: số văn bản thông báo / đăng ký với Sở Công Thương nếu chương trình phải thông báo / đăng ký.
- Ghi chú.

# Cách áp vào chứng từ
- Chỉ xét chương trình đang áp dụng, ngày chứng từ trong thời gian chương trình, đúng nhóm khách; không tính dòng giá 0.
- Chiết khấu % và giảm tiền không cộng dồn trên cùng dòng: chương trình lợi hơn cho khách được áp trước (bằng nhau thì phạm vi hẹp hơn trước).
- Tặng hàng cộng dồn được với chiết khấu.
- Mặt hàng đánh dấu Không được khuyến mại ở danh mục mặt hàng không được tính vào điều kiện, không được giảm, không được tặng.
- Chương trình đủ điều kiện nhưng số giảm / số lượng tặng vượt ngân sách còn lại thì không áp; phần mềm báo "Hết ngân sách, không áp". Áp lại trên chính đơn / hoá đơn đã lưu thì phần đã dùng của chứng từ đó không tính.
- Bấm Áp khuyến mại lần nữa thì bỏ ưu đãi đã áp và tính lại; dòng vẫn sửa tay được.
- Sửa tay ưu đãi trên đơn bán, hoá đơn bán (tăng chiết khấu, tăng số hàng tặng) hoặc mở lại đơn đã huỷ làm số đã dùng vượt ngân sách thì không lưu được — kể cả lưu nháp; phần mềm báo chương trình, ngân sách, số đã dùng và số vượt. Người có quyền "Lưu đơn bán, hoá đơn bán vượt ngân sách chương trình khuyến mại" (Hệ thống › Vai trò) được hỏi Duyệt vượt và vẫn lưu được, lần duyệt ghi nhật ký của chương trình. Chứng từ cũ đã vượt vẫn sửa được nếu không dùng thêm ngân sách.

# Phần mềm tự kiểm tra
- Đến ngày không trước Từ ngày; điều kiện tối thiểu không âm.
- Chiết khấu % lớn hơn 0 và không quá 100; số tiền giảm lớn hơn 0, không số lẻ.
- Tặng hàng phải chọn hàng tặng (hàng có tồn kho, không phải dịch vụ) và số lượng tặng lớn hơn 0.
- Không chọn cả mặt hàng và nhóm hàng.
- Mặt hàng mua, hàng tặng không được là mặt hàng Không được khuyến mại.
- Ngân sách lớn hơn 0 (tiền không lẻ); ngày thông báo không sau ngày bắt đầu chương trình.
- Mã đã có thì báo "Mã hoặc số chứng từ đã tồn tại."

# Lưu ý
- Hàng, dịch vụ cấm khuyến mại theo quy định (vd rượu, thuốc lá, sữa thay thế sữa mẹ, thuốc kê đơn…) đánh dấu Không được khuyến mại ở danh mục mặt hàng. Từ 2026 quy định mới về khuyến mại bỏ giới hạn mức giảm giá tối đa và thời gian giảm giá; các điều kiện khác (thông báo / đăng ký) theo hướng dẫn của Sở Công Thương.
! Xoá chương trình đã dùng trên chứng từ thì các dòng đó mất liên kết với chương trình (số tiền trên chứng từ giữ nguyên) và không còn lên [[sales/promotion-sales]] — hết hạn thì bỏ tích Đang áp dụng thay cho xoá.

# Liên quan
- [[sales/invoices]], [[sales/orders]], [[sales/quotes]], [[sales/promotion-sales]].
- [[sales/dms-display]] — chương trình trưng bày (thưởng điểm bán).`;

g['sales/promotion-sales'] = `# Màn này dùng để làm gì
Tổng hợp kết quả từng chương trình khuyến mại trong khoảng ngày: số hoá đơn bán đã ghi sổ có dòng khuyến mại, tiền hàng được khuyến mại, chiết khấu đã giảm, số lượng và giá vốn hàng tặng. Dùng để đánh giá chương trình và đối chiếu chi phí khuyến mại.

# Trước khi bắt đầu
- Chương trình khai ở [[sales/promotions]]; dòng hoá đơn được gắn chương trình khi bấm Áp khuyến mại trên [[sales/invoices]].
- Quyền: xem báo cáo.

# Các bước thực hiện
1. Chọn Từ … đến (mặc định từ đầu tháng đến hôm nay), bấm Xem.
2. Đọc từng chương trình; dòng Cộng ở cuối lưới. Xuất Excel từ lưới.

# Các ô / cột chính
- Hiện chương trình có hoá đơn trong kỳ hoặc có thời gian chương trình giao với khoảng ngày xem.
- Số hoá đơn: hoá đơn bán đã ghi sổ, ngày hạch toán trong kỳ, có ít nhất một dòng gắn chương trình.
- Tiền hàng được KM, Chiết khấu đã giảm: cộng trên các dòng có giá khác 0 gắn chương trình.
- SL hàng tặng, Giá vốn hàng tặng: cộng trên các dòng giá 0 gắn chương trình; giá vốn lấy theo giá xuất kho đã tính.

# Lưu ý
- Hàng bán bị trả lại không được trừ khỏi số liệu của báo cáo.
- Giá vốn hàng tặng chỉ đúng sau khi chạy [[inventory/recalc-cost]].

# Liên quan
- [[sales/promotions]], [[sales/invoices]], [[sales/register]].`;

g['sales/order-journey'] = `# Màn này dùng để làm gì
Xem một đơn đặt hàng của khách đã tới bước nào, từ lúc đặt đến lúc thu tiền: báo giá, phê duyệt, sản xuất, soạn kho, giao hàng, hoá đơn, thu tiền. Mỗi bước có trạng thái Xong / Đang làm / Chưa làm / Có vướng / Không áp dụng, phần trăm đã làm và lý do vướng; dưới là số lượng từng dòng hàng ở mỗi bước và dòng thời gian các chứng từ. Nhân viên bán hàng, kế toán, quản lý dùng để trả lời khách và biết đơn đang dừng ở đâu. Màn chỉ xem, không ghi sổ.

# Trước khi bắt đầu
- Đơn đặt hàng lập ở [[sales/orders]].
- Quyền: xem chứng từ. Người bị giới hạn phạm vi dữ liệu chỉ tìm và xem được đơn trong phạm vi của mình.

# Các bước thực hiện
1. Gõ số đơn, mã hoặc tên khách vào ô tìm bên trái. Danh sách hiện 50 đơn mới nhất khớp ô tìm.
2. Bấm một đơn để xem hành trình. Từ [[sales/orders]] chọn đơn rồi bấm Hành trình (hoặc chuột phải › Hành trình đơn hàng) để mở thẳng đơn đó.
3. Đọc dòng "Đơn đang ở bước …": bước đầu tiên chưa xong, kèm lý do nếu có vướng.
4. Bấm tên chứng từ, lệnh trên Dòng thời gian để mở chứng từ đó; bấm Mở đơn để mở đơn ở [[sales/orders]]. Bấm Làm tươi sau khi lập thêm chứng từ.

# Các bước của đơn
- Báo giá: đơn lập từ báo giá nào; đơn lập thẳng thì Không áp dụng.
- Đơn hàng: Nháp là đơn chưa chuyển Đang thực hiện; Huỷ là có vướng.
- Phê duyệt: chỉ khi đơn thuộc quy trình duyệt. Chưa gửi duyệt, đang chờ, bị từ chối, hoặc đã duyệt nhưng sau đó sửa tăng tiền (phải duyệt lại).
- Sản xuất: lệnh sản xuất theo vụ việc của đơn (lập từ nút Lập lệnh sản xuất trên đơn). Đã sản xuất = số báo hoàn thành trên các lệnh; có vướng khi lệnh quá ngày hoàn thành dự kiến mà chưa xong.
- Soạn kho: phiếu soạn ở kho quản lý theo việc ([[inventory/wms-pick]]); có vướng khi soạn thiếu.
- Giao hàng: phiếu giao hàng và hoá đơn xuất thẳng đã ghi sổ. Có vướng khi quá ngày hẹn giao mà chưa giao đủ, hoặc khách nhận thiếu khi giao tại điểm bán ([[sales/dms-deliveries]]).
- Hoá đơn: hoá đơn bán đã ghi sổ theo đơn; có số hoá đơn điện tử đã phát hành; có vướng khi hoá đơn điện tử bị lỗi.
- Thu tiền: tiền khách đã trả cho các hoá đơn của đơn; có vướng khi quá hạn thanh toán.

# Các ô / cột chính
- Thanh màu dưới tên bước: phần đã làm tính theo giá trị dòng hàng (dòng tặng tính như nhau).
- Số lượng từng dòng: SL đặt, Đưa vào SX, Đã sản xuất, Cần soạn, Đã soạn, Soạn thiếu, Đã giao, Giao trên CT nháp, Khách đã nhận, Đã lập HĐ, Trên HĐ nháp, Còn phải giao. Cột của bước không dùng thì ẩn. Dòng tô đỏ: soạn thiếu hoặc khách nhận thiếu.
- Thu tiền: Hoá đơn đã ghi sổ, Đã thu, Còn phải thu, Quá hạn (VND, gồm thuế).
- Dòng thời gian: các mốc theo ngày — báo giá, lập đơn, gửi / duyệt, lệnh sản xuất và lần báo hoàn thành, phiếu soạn, phiếu giao, giao cho người giao và khách xác nhận, hoá đơn, hoá đơn điện tử, phiếu thu đối trừ đích danh.

# Lưu ý
- Chứng từ nháp chưa tính là đã giao / đã lập hoá đơn (hiện ở cột nháp riêng), như ở [[sales/orders]].
- Sản xuất tính theo vụ việc của đơn: nhiều đơn dùng chung một vụ việc thì số sản xuất là của cả vụ việc.
- Đã thu tính như [[ar/invoice-payments]]: tiền đối trừ đích danh với hoá đơn trước, phần khách trả chung tự trừ theo hạn sớm nhất (dòng thời gian ghi "Đã thu (tự trừ theo hạn)", không chỉ ra phiếu thu cụ thể).
- Xem nhiều đơn một lúc (còn lại, trễ hạn): [[sales/order-progress]], [[sales/order-analysis]].

# Liên quan
- [[sales/orders]], [[sales/deliveries]], [[sales/invoices]], [[sales/einvoices]], [[costing/production-orders]], [[ar/invoice-payments]].`;

g['sales/order-progress'] = `# Màn này dùng để làm gì
Theo dõi từng dòng đơn đặt hàng của khách: số lượng đặt, đã lập hoá đơn, còn lại, giá trị tương ứng và các đơn đã quá ngày giao mà chưa xong. Số liệu lấy từ đơn đặt hàng và các dòng chứng từ bán hàng lập theo dòng đơn. Nhân viên bán hàng, kế toán dùng để biết đơn nào còn phải giao, phải xuất hoá đơn.

# Trước khi bắt đầu
- Đơn đặt hàng lập ở [[sales/orders]]. Chỉ dòng hoá đơn lập theo dòng đơn mới được trừ vào phần còn lại của đơn.
- Quyền: xem báo cáo. Người bị giới hạn phạm vi dữ liệu chỉ thấy đơn trong phạm vi của mình, như ở danh sách đơn hàng.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày — lọc theo ngày đặt của đơn (mặc định cả năm nay).
2. Chọn trạng thái đơn: mặc định Đang thực hiện; chọn Mọi trạng thái, Nháp, Hoàn thành hoặc Huỷ nếu cần.
3. Tick Chỉ dòng còn lại để bỏ các dòng đã lập hoá đơn đủ.
4. Bấm Xem. Màn tự chạy một lần khi mở.
5. Tick Gộp theo đơn để xem mỗi đơn một dòng (cột Số dòng thay cho mặt hàng, số lượng); bỏ tick để về từng dòng hàng. Đổi ô này không cần bấm Xem lại.

# Các ô / cột chính
- Ngày đặt, Số đơn, Mã khách, Khách hàng, NV bán hàng, Ngày giao (ngày hẹn giao ghi trên đơn).
- Kho xuất: kho ghi trên dòng đơn, trống nếu chưa chọn.
- SL đặt, SL đã xuất HĐ, SL còn lại: còn lại = đặt − đã lập hoá đơn, không âm. Chỉ tính hoá đơn đã ghi sổ.
- SL trên HĐ nháp, HĐ nháp (chưa tính): số lượng và số chứng từ của hoá đơn nháp lập theo dòng đơn — chưa tính là đã lập hoá đơn; ghi sổ hoá đơn nháp thì chuyển sang SL đã xuất HĐ.
- Giá trị đặt: thành tiền dòng trừ chiết khấu, quy VND theo tỷ giá trên đơn, chưa thuế.
- Đã lập HĐ: tiền hàng (VND, chưa thuế) của các dòng hoá đơn đã ghi sổ lập theo dòng đơn. Còn lại: giá trị đặt × SL còn lại ÷ SL đặt.
- Trễ giao: số ngày đã quá Ngày giao tính đến hôm nay, chỉ với đơn Đang thực hiện còn số lượng chưa lập hoá đơn. Dòng trễ tô màu; đầu báo cáo đếm số dòng (hoặc số đơn khi gộp) trễ hạn giao.
- Hoá đơn: số các hoá đơn đã ghi sổ lập theo dòng đơn.
- Trạng thái: Nháp, Đang thực hiện, Hoàn thành, Huỷ.

# Thao tác
- Lưới lọc, sắp xếp theo cột; Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải).
- Nút Mẫu: lưu điều kiện lọc hay dùng để áp nhanh lần sau.
- Muốn mở đơn để sửa hoặc lập hoá đơn: tìm số đơn ở [[sales/orders]].

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày.
- Mỗi lần xem tối đa 20.000 dòng đơn; nhiều hơn thì thu hẹp kỳ hoặc lọc trạng thái.

# Lưu ý
- Giá trị là tiền Việt trước thuế; đơn ngoại tệ quy đổi theo tỷ giá ghi trên đơn.
- Đủ hàng để giao hay chưa: xem [[sales/availability]].
- Một đơn đang dừng ở bước nào (sản xuất, soạn kho, giao, hoá đơn, thu tiền): [[sales/order-journey]].
- Cần tách riêng số đã giao và số đã xuất hoá đơn, cộng nhóm theo khách, mặt hàng: [[sales/order-analysis]].

# Liên quan
- [[sales/orders]], [[sales/deliveries]], [[sales/invoices]].
- [[sales/order-analysis]], [[sales/order-profit]].`;

g['sales/journal'] = `# Màn này dùng để làm gì
Sổ nhật ký bán hàng (mẫu S03a4-DN): ghi các nghiệp vụ bán chịu — phát sinh Nợ tài khoản phải thu người mua (131) — theo thứ tự ngày ghi sổ, chia cột theo tài khoản ghi Có như mẫu sổ. Số liệu lấy từ sổ cái, chỉ gồm chứng từ đã ghi sổ. Bán thu tiền ngay không nằm ở sổ này mà ở sổ nhật ký thu tiền.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này) — theo ngày ghi sổ.
2. TK phải thu: mặc định 131 (gồm các tài khoản con); gõ tài khoản con (vd 1311) để xem riêng.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Ngày ghi sổ, Số chứng từ, Ngày chứng từ, Số hoá đơn, Diễn giải, Người mua.
- Phải thu người mua (ghi Nợ): số ghi Nợ tài khoản phải thu của chứng từ với từng tài khoản đối ứng.
- Doanh thu hàng hoá (Có 5111), Doanh thu thành phẩm (Có 5112), Doanh thu dịch vụ (Có 5113).
- TK khác — số hiệu, TK khác — số tiền: các tài khoản ghi Có khác, vd thuế GTGT đầu ra 33311, thu nhập khác 711.
- Mỗi dòng là một chứng từ với một tài khoản đối ứng: hoá đơn có thuế thường thành hai dòng (doanh thu và thuế).
- Đầu báo cáo: Tổng phát sinh; dải Ghi Có theo TK cộng theo từng tài khoản đối ứng.

# Sổ không gồm
- Nghiệp vụ đối ứng tài khoản tiền 11x (bán thu tiền ngay), bù trừ trong chính TK 131, chênh lệch tỷ giá (413, 515, 635).
- Các khoản ghi Có 131 (thu nợ, hàng bán bị trả lại, giảm giá hàng bán) — sổ chỉ lấy bên Nợ.

# Thao tác
- Nhấp đúp một dòng: chứng từ mua bán thì mở màn chứng từ đó, chứng từ khác thì mở bản in.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- TK phải thu phải bắt đầu bằng 131.
- Từ ngày không sau Đến ngày.

# Lưu ý
- Số tiền là tiền Việt (chứng từ ngoại tệ đã quy đổi).
- Đối chiếu: tổng sổ này bằng phát sinh Nợ 131 trong kỳ trừ các khoản sổ không gồm ở trên — xem [[gl/account-ledger]].

# Liên quan
- [[cash/journal-receipts]] (bán thu tiền ngay), [[sales/register]], [[ar/ledger]].
- Sổ nhật ký mua hàng: [[purchase/journal]].`;

g['sales/charts'] = `# Màn này dùng để làm gì
Tổng quan bán hàng trên một trang: doanh thu thuần, lãi gộp trong kỳ, công nợ phải thu, nợ quá hạn, doanh thu 12 tháng, khách hàng và mặt hàng bán nhiều nhất, công nợ theo tuổi nợ. Chỉ tính hoá đơn bán, hàng bán bị trả lại và giảm giá hàng bán đã ghi sổ. Dùng cho giám đốc, trưởng phòng kinh doanh, kế toán xem nhanh tình hình.

# Các bước thực hiện
1. Chọn Kỳ … đến … (mặc định từ đầu năm đến hôm nay). Số liệu tự tải khi đổi ngày; nút Tải lại để lấy số mới nhất.
2. Bấm vào một ô số liệu để xem chi tiết: Doanh thu thuần trong kỳ, Lãi gộp mở [[sales/register]]; Phải thu khách hàng (131) mở [[ar/balances]]; Phải thu quá hạn mở [[ar/aging]].
3. Mỗi biểu đồ có nút chuyển sang dạng bảng (và ngược lại) để xem số chính xác và tỷ trọng.

# Các ô / biểu đồ
- Doanh thu thuần trong kỳ: tiền hàng chưa thuế của hoá đơn bán, trừ hàng bán bị trả lại, giảm giá hàng bán, thuế tiêu thụ đặc biệt và thuế xuất khẩu (bằng TK 511 trừ TK 521 trên sổ); kèm số hoá đơn và số khách hàng.
- Lãi gộp = doanh thu thuần − giá vốn; kèm tỷ suất lãi và giá vốn. Giảm giá hàng bán chỉ giảm doanh thu, không có giá vốn.
- Phải thu khách hàng (131), Phải thu quá hạn: tính tại ngày cuối kỳ theo tuổi nợ.
- Doanh thu 12 tháng: 12 tháng tính đến tháng của ngày cuối kỳ (không phụ thuộc ngày đầu kỳ); di chuột lên cột để xem lãi gộp của tháng.
- Khách hàng mua nhiều nhất, Mặt hàng bán nhiều nhất: 10 khách / mặt hàng đứng đầu theo doanh thu thuần trong kỳ, kèm tỷ suất lãi; phần còn lại gộp một dòng.
- Công nợ phải thu theo tuổi nợ: dư nợ 131 tại ngày cuối kỳ chia theo nhóm tuổi nợ.

# Lưu ý
- Số liệu theo ngày hạch toán; [[sales/register]] và [[sales/sales-analysis]] lọc theo ngày chứng từ nên có thể chênh khi hai ngày này khác tháng.
- Giá vốn, lãi gộp chỉ đúng khi giá xuất kho đã tính: [[inventory/recalc-cost]].

# Liên quan
- [[sales/register]], [[sales/sales-analysis]], [[ar/aging]], [[ar/balances]], [[analysis/revenue]].`;

g['sales/register'] = `# Màn này dùng để làm gì
Sổ chi tiết bán hàng: liệt kê từng dòng hàng của hoá đơn bán (và hàng bán bị trả lại, giảm giá hàng bán) đã ghi sổ trong kỳ — số lượng, tiền hàng, chiết khấu, doanh số, thuế GTGT, giá vốn, lãi gộp; hoặc tổng hợp theo mặt hàng, khách hàng, nhóm hàng, nhân viên bán hàng, đơn đặt hàng, tháng. Dùng để xem doanh số, lãi gộp và rà soát hoá đơn bán ra.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này) — theo ngày chứng từ.
2. Chọn cách xem: Chi tiết từng dòng; Tổng hợp theo mặt hàng; Tổng hợp theo khách hàng; Tổng hợp theo nhóm hàng; Doanh số theo nhân viên bán hàng; Lãi lỗ theo đơn đặt hàng; Tổng hợp theo tháng. Đổi cách xem không cần bấm Xem lại.
3. Trừ hàng trả lại: mặc định tick — gồm chứng từ hàng bán bị trả lại / giảm giá hàng bán, ghi số âm để ra doanh số thuần. Bỏ tick thì chỉ lấy hoá đơn bán.
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Chi tiết từng dòng: Ngày, Số CT, Số HĐ, NV bán hàng, Mã khách, Khách hàng, Mã hàng, Tên hàng, ĐVT, Số lượng, Đơn giá.
- Tiền hàng, Chiết khấu, Doanh số (tiền hàng sau chiết khấu, chưa thuế), Thuế GTGT, Tổng thanh toán (doanh số + thuế).
- Giá vốn: giá trị xuất kho của dòng hàng. Chứng từ chỉ giảm giá: không có số lượng, không có giá vốn.
- Lãi gộp = Doanh số − thuế TTĐB − thuế xuất khẩu − Giá vốn; % lãi = Lãi gộp ÷ Doanh số.
- Mọi cột tiền là tiền Việt, chứng từ ngoại tệ quy đổi theo tỷ giá trên chứng từ. Kỳ có chứng từ ngoại tệ thì cách xem chi tiết có thêm Loại tiền, Tỷ giá, Đơn giá ngoại tệ, Thành tiền ngoại tệ (sau chiết khấu, chưa thuế).
- Cách xem tổng hợp: sắp theo doanh số giảm dần (theo tháng thì theo thứ tự tháng). Theo khách hàng có thêm cột Mã số thuế. Hàng chưa có nhóm hiện "(Chưa phân nhóm)", hoá đơn chưa gán nhân viên hiện "(Chưa gán nhân viên)".

# Thao tác
- Cách xem Chi tiết từng dòng: nhấp đúp một dòng để mở chứng từ.
- Lưới lọc, sắp xếp theo cột; dòng tổng ở đầu lưới. Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải).
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc kèm cách xem đang chọn.

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày. Mỗi lần xem tối đa 50.000 dòng hàng.

# Lưu ý
! Chỉ gồm chứng từ đã ghi sổ; hoá đơn nháp không lên sổ.
- Giá vốn theo giá xuất kho đang ghi trên chứng từ: nếu giá xuất kho cần tính lại thì chạy [[inventory/recalc-cost]] trước khi xem lãi gộp.
- [[sales/charts]] tính theo ngày hạch toán, sổ này theo ngày chứng từ.
- Phân tích nhiều chiều, cộng nhóm hai cấp, so sánh kỳ: [[sales/sales-analysis]].

# Liên quan
- Chứng từ: [[sales/invoices]], [[sales/returns]], [[sales/allowances]].
- [[sales/order-profit]], [[sales/journal]], [[sales/charts]].`;

g['sales/order-profit'] = `# Màn này dùng để làm gì
Lãi lỗ theo đơn đặt hàng: cộng doanh số, giá vốn, lãi gộp của các hoá đơn bán (trừ hàng bán bị trả lại, giảm giá) theo từng đơn đặt hàng, để biết đơn nào lãi, đơn nào lỗ. Đây là Sổ chi tiết bán hàng mở sẵn cách xem Lãi lỗ theo đơn đặt hàng, kỳ mặc định cả năm nay; chỉ gồm chứng từ đã ghi sổ.

# Hoá đơn được tính vào đơn nào
- Dòng hoá đơn lập theo dòng đơn: tính vào đơn đó; nếu không, theo đơn ghi trên hoá đơn.
- Hàng bán bị trả lại lập theo dòng hoá đơn gốc: tính vào đơn của hoá đơn gốc (trừ vào lãi của đơn). Giảm giá: theo đơn ghi trên chứng từ giảm giá (tự gắn khi lấy dòng từ hoá đơn của một đơn).
- Không gắn được với đơn nào: gộp vào dòng "(Bán không theo đơn)".

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày — lọc theo ngày chứng từ của hoá đơn, không theo ngày đặt đơn.
2. Giữ tick Trừ hàng trả lại để ra lãi thuần của đơn.
3. Bấm Xem. Màn tự chạy một lần khi mở.
4. Đổi Cách xem nếu muốn xem cùng số liệu theo khách hàng, mặt hàng, tháng…; chọn Chi tiết từng dòng để thấy từng hoá đơn.

# Các ô / cột chính
- Đơn đặt hàng, Ngày đơn, Khách hàng.
- Tiền hàng, Chiết khấu, Doanh số, Thuế GTGT, Tổng thanh toán, Giá vốn, Lãi gộp, % lãi — cách tính như [[sales/register]] (lãi gộp đã trừ thuế TTĐB, thuế xuất khẩu).
- Các đơn sắp theo doanh số giảm dần; dòng tổng ở đầu lưới.

# Thao tác
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc.
- Ở cách xem theo đơn, nhấp đúp không mở chứng từ; chuyển sang Chi tiết từng dòng rồi nhấp đúp để mở hoá đơn.

# Lưu ý
! Chỉ hoá đơn có ngày trong kỳ mới được cộng: đơn giao, xuất hoá đơn rải qua nhiều kỳ thì chọn kỳ đủ rộng.
- Lãi gộp chỉ gồm doanh số và giá vốn hàng bán; chưa gồm chi phí bán hàng, chi phí khác của đơn.
- Giá vốn đúng khi giá xuất kho đã tính: [[inventory/recalc-cost]].
- Đơn chưa xuất hoá đơn không có ở đây — xem [[sales/order-progress]].

# Liên quan
- [[sales/orders]], [[sales/order-progress]], [[sales/order-analysis]], [[sales/register]].`;

g['sales/price-lists'] = `# Màn này dùng để làm gì
Khai báo bảng giá bán: giá riêng cho một khách hàng hoặc chung cho mọi khách, theo bậc số lượng, loại tiền, thời hạn hiệu lực, kèm % chiết khấu. Khi chọn hàng, đổi số lượng hoặc đổi khách hàng trên đơn đặt hàng, hoá đơn bán, phần mềm tự điền giá theo bảng giá phù hợp.

# Trước khi bắt đầu
- Mặt hàng: [[sales/items]]. Khách hàng: [[sales/customers]]. Loại tiền: [[cash/currencies]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm bảng giá
1. Bấm Mới.
2. Ghi Mã bảng giá, Tên bảng giá (bắt buộc).
3. Khách hàng: chọn một khách để làm bảng giá riêng; để trống = Mọi khách hàng.
   Đơn vị dùng bán hàng hiện trường: bảng giá không chọn khách có thể chọn Kênh (mã thống kê), Khu vực (gồm khu vực con), Loại điểm bán — chỉ áp cho điểm bán khớp mọi ô đã chọn (kênh = kênh của điểm bán, không có thì mã thống kê của khu vực).
4. Loại tiền: mặc định VND.
5. Hiệu lực từ ngày, Đến ngày: để trống = không giới hạn.
6. Nhập từng dòng: Mặt hàng, Từ số lượng, Đơn giá, CK %. Bảng giá VND: chọn mặt hàng thì Đơn giá tự lấy giá bán trên danh mục mặt hàng, sửa được. Bấm Thêm dòng để thêm.
7. Giá theo bậc số lượng: cùng mặt hàng nhập nhiều dòng với Từ số lượng khác nhau (vd từ 0, từ 10, từ 100).
8. Bỏ tick Đang dùng nếu muốn tạm ngưng bảng giá.
9. Bấm Lưu.

# Sửa, xoá
- Chọn bảng giá ở lưới trên; khung Giá theo mặt hàng bên dưới hiện các dòng giá của bảng đó.
- Bấm Sửa (hoặc nhấp đúp) để sửa, Xoá để xoá. Bảng ngưng dùng hiện mờ.

# Phần mềm chọn giá thế nào
- Chỉ xét bảng giá Đang dùng, cùng loại tiền với chứng từ, còn hiệu lực tại ngày của chứng từ, áp cho khách đó hoặc mọi khách.
- Bảng riêng của khách được ưu tiên trước; rồi bảng theo kênh / khu vực / loại điểm bán (khớp nhiều ô hơn được trước); rồi bảng chung; trong đó lấy dòng có Từ số lượng cao nhất mà số lượng trên chứng từ đạt tới; còn trùng thì lấy bảng có ngày hiệu lực mới hơn.
- Không có bảng phù hợp: giữ giá đang có (giá bán của mặt hàng hoặc giá đang nhập).

# Phần mềm tự kiểm tra
- Mã tối đa 30 ký tự, không trùng mã bảng giá đã có (kể cả bảng giá mua); Tên tối đa 200 ký tự.
- Bảng giá phải có ít nhất một mặt hàng, tối đa 5.000 dòng; mỗi dòng cần mặt hàng và đơn giá.
- Đơn giá không âm, tối đa 2 số lẻ; Từ số lượng không âm, tối đa 3 số lẻ; CK % từ 0 đến 100.
- Không được lặp cùng mặt hàng với cùng Từ số lượng.
- Đến ngày không trước Từ ngày.
- Khách hàng của bảng giá phải là đối tượng có vai trò khách hàng.
- Kênh, khu vực, loại điểm bán chỉ dùng cho bảng giá bán và không chọn cùng khách hàng. Kênh / khu vực / loại điểm bán đang dùng ở bảng giá không xoá được.

# Lưu ý
- Đơn giá trên chứng từ đã lập không tự đổi khi sửa bảng giá.
- Tính hàng loạt giá mới từ giá vốn rồi ghi vào bảng giá: [[sales/pricing]].
- Lưới xuất Excel được.

# Liên quan
- [[sales/orders]], [[sales/invoices]], [[sales/quotes]].
- Bảng giá mua: [[purchase/price-lists]].`;

g['sales/pricing'] = `# Màn này dùng để làm gì
Tính giá bán hàng loạt: lấy giá gốc (giá vốn, giá mua) cộng tỷ lệ lãi, làm tròn, xem trước giá hiện tại, giá mới, mức chênh, tỷ suất lãi; sửa tay từng giá rồi ghi vào giá bán của mặt hàng hoặc vào một bảng giá bán. Không tạo chứng từ, không ảnh hưởng sổ sách.

# Trước khi bắt đầu
- Mặt hàng, nhóm hàng: [[sales/items]], [[inventory/item-groups]].
- Ghi vào bảng giá: bảng giá bán Đang dùng ở [[sales/price-lists]].
- Quyền: xem danh mục để tính thử; sửa danh mục để cập nhật giá.

# Các bước thực hiện
1. Chọn Giá gốc: Giá vốn bình quân tồn kho; Giá nhập lần mua gần nhất; hoặc Giá mua khai trên mặt hàng.
2. Chọn Cách tính: % lãi trên giá vốn; % lãi trên giá bán; hoặc Cộng thêm số tiền.
3. Ghi Tỷ lệ (%) hoặc Số tiền.
4. Chọn Làm tròn lên: Không, 100, 1.000, 10.000.
5. Giới hạn mặt hàng bằng Nhóm hàng, Tìm (mã, tên hàng).
6. Chọn Ghi vào: Giá bán của mặt hàng, hoặc một bảng giá bán.
7. Bấm Tính thử (hoặc Enter trong ô Tìm).
8. Xem bảng kết quả, sửa Giá bán mới từng dòng nếu cần; tick chọn mặt hàng cần cập nhật (phần mềm chọn sẵn các mặt hàng có giá mới khác giá hiện tại; ô đầu cột để chọn / bỏ tất cả).
9. Bấm Cập nhật giá (số mặt hàng đã chọn), xác nhận.

# Cách tính
- Giá vốn bình quân tồn kho: giá trị tồn ÷ số lượng tồn hiện tại (tồn đầu kỳ cộng mọi phát sinh nhập, xuất).
- Giá nhập lần mua gần nhất: từ hoá đơn mua hàng đã ghi sổ gần nhất của mặt hàng, gồm chi phí mua đã phân bổ.
- % lãi trên giá vốn: giá bán = giá gốc × (1 + tỷ lệ). % lãi trên giá bán: giá bán = giá gốc ÷ (1 − tỷ lệ), vd 20% thì chia 0,8. Cộng thêm số tiền: giá gốc + số tiền.
- Làm tròn lên: giá mới không thấp hơn giá tính ra; chọn Không thì làm tròn đến đồng.

# Các ô / cột chính
- Giá gốc: hiện "chưa có" khi mặt hàng không còn tồn, chưa mua lần nào hoặc giá mua khai bằng 0 — dòng đó không có giá mới; gõ tay Giá bán mới thì mới chọn được.
- Giá bán hiện tại: giá bán trên mặt hàng, hoặc giá ở dòng Từ số lượng = 0 của bảng giá đã chọn.
- Chênh: % giá mới so với giá hiện tại. Tỷ suất lãi: (giá mới − giá gốc) ÷ giá mới. Số âm hiện màu đỏ.
- Chỉ lấy mặt hàng đang dùng. Dịch vụ chỉ có khi Giá gốc là Giá mua khai trên mặt hàng.

# Phần mềm tự kiểm tra
- Tỷ lệ không âm; % lãi trên giá bán phải dưới 100%.
- Giá bán tối đa 2 số lẻ; phải chọn ít nhất một mặt hàng.

# Lưu ý
! Cập nhật giá ghi đè ngay, không có nút hoàn tác; mỗi lần cập nhật được ghi nhật ký.
! Giá tính ra là tiền Việt: chỉ ghi vào bảng giá có loại tiền VND — chọn bảng giá ngoại tệ phần mềm báo lỗi, không ghi.
- Ghi vào bảng giá: phần mềm ghi vào dòng Từ số lượng = 0 của mặt hàng (thêm dòng mới với CK % = 0 nếu chưa có); các dòng bậc số lượng khác và CK % đã có giữ nguyên.
- Đổi ô Ghi vào thì kết quả cũ bị xoá — bấm Tính thử lại.
- Giá vốn bình quân phụ thuộc giá xuất kho: chạy [[inventory/recalc-cost]] trước nếu cần.

# Liên quan
- [[sales/price-lists]], [[sales/items]], [[sales/register]] (lãi gộp thực tế).`;

g['sales/customers'] = `# Màn này dùng để làm gì
Danh mục khách hàng: mã, tên, mã số thuế, địa chỉ, liên hệ, tài khoản ngân hàng, nhóm, hạn thanh toán, hạn mức nợ. Khách hàng là đối tượng trên báo giá, đơn hàng, hoá đơn, phiếu thu và để theo dõi công nợ phải thu (131). Danh mục đối tượng dùng chung: một đối tượng có thể vừa là khách hàng vừa là nhà cung cấp, nhân viên.

# Trước khi bắt đầu
- Nhóm khách hàng (nếu phân nhóm, đặt hạn mức theo nhóm): [[ar/partner-groups]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm khách hàng
1. Bấm Thêm.
2. Ghi Mã (bắt buộc, vd KH001) và Tên (bắt buộc).
3. Ghi Mã số thuế; khách là cá nhân thì ghi Số CCCD / CMND.
4. Chọn Nhóm.
5. Ghi Địa chỉ, Điện thoại, Email, Người liên hệ.
6. Ghi Số tài khoản ngân hàng, Tại ngân hàng.
7. Ghi Hạn thanh toán (ngày), Hạn mức công nợ nếu có thoả thuận.
8. Ghi Ghi chú. Kiểm tra vai trò: Là khách hàng (tick sẵn), tick thêm Là nhà cung cấp / Là nhân viên nếu đối tượng có vai trò đó; Đang sử dụng.
9. Khách đòi kiểm hàng trước khi nhận: tick Yêu cầu kiểm trước khi giao. Mọi phiếu giao cho khách này phải kiểm đạt ở [[inventory/quality-checks]] mới ghi sổ được.
10. Đính kèm hợp đồng, giấy phép kinh doanh ở khung tệp đính kèm.
11. Bấm Lưu (Ctrl+Enter).

# Sửa, xoá
- Chọn dòng, bấm Sửa hoặc nhấp đúp; bấm Xoá để xoá.
- Bấm Lịch sử để xem ai sửa gì, lúc nào.
- Chuột phải dòng: Sửa, Xoá, Tệp đính kèm…, Lịch sử thay đổi…. Cột Tệp cho biết số tệp đính kèm; bấm để xem.

# Các ô / cột chính
- Hạn thanh toán (ngày): số ngày khách được nợ. Chứng từ công nợ không ghi hạn riêng thì hạn thanh toán tính bằng ngày chứng từ cộng số ngày này — dùng cho tuổi nợ, nợ quá hạn, nhắc nợ.
- Hạn mức công nợ: dư nợ 131 tối đa cho phép. Để trống hoặc 0 thì dùng hạn mức của nhóm (nếu nhóm có đặt). Phần mềm kiểm khi ghi sổ hoá đơn bán và khi lưu đơn bán hàng; chỉ cảnh báo hay chặn tuỳ thiết lập ở [[ar/credit]].
- Nhóm: dùng để lọc, tổng hợp công nợ theo nhóm và áp hạn mức chung của nhóm.
- Đang sử dụng: bỏ tick để ngưng theo dõi khách (dòng hiện mờ) thay cho xoá.
- Bỏ tick Là khách hàng thì đối tượng không còn hiện ở danh mục này (vẫn còn ở danh mục nhà cung cấp / nhân viên nếu có vai trò đó).

# Nhập từ Excel
- Nhập nhiều khách hàng: [[sys/import]], chọn loại Khách hàng, nhà cung cấp, nhân viên. Phần mềm ghép theo mã đối tượng (mã đã có thì cập nhật); vai trò ghi x ở cột Khách hàng / Nhà cung cấp / Nhân viên.

# Phần mềm tự kiểm tra
- Mã, Tên bắt buộc; Mã tối đa 30 ký tự, Tên tối đa 250; Mã số thuế, Số CCCD tối đa 20 ký tự.
- Mã không trùng mã đối tượng đã có (kể cả nhà cung cấp, nhân viên) — báo "Mã hoặc số chứng từ đã tồn tại".
- Phải chọn ít nhất một vai trò: khách hàng, nhà cung cấp hoặc nhân viên.
- Nhóm phải thuộc đơn vị đang làm việc.
- Khách đã dùng trên chứng từ, số dư… thì không xoá được ("Dữ liệu đang được sử dụng ở nơi khác…") — bỏ tick Đang sử dụng.

# Lưu ý
- Lưới lọc, sắp xếp, xuất Excel được.
- Danh mục này cũng mở được ở [[ar/customers]].

# Liên quan
- Công nợ: [[ar/balances]], [[ar/ledger]], [[ar/aging]], [[ar/credit]].
- Bảng giá riêng của khách: [[sales/price-lists]]. Chứng từ: [[sales/orders]], [[sales/invoices]].`;

g['sales/items'] = `# Màn này dùng để làm gì
Danh mục hàng hoá, nguyên vật liệu, thành phẩm, công cụ dụng cụ và dịch vụ: đơn vị tính, giá bán, giá mua, thuế suất, tài khoản kho / doanh thu / giá vốn, cách tính giá xuất kho, tồn tối thiểu / tối đa, theo dõi lô, hạn dùng, serial, bảo hành. Mặt hàng dùng trên mọi chứng từ mua, bán, kho; tài khoản khai ở đây quyết định bút toán phần mềm tự sinh.

# Trước khi bắt đầu
- Nhóm hàng: [[inventory/item-groups]]. Nhà cung cấp: [[purchase/suppliers]]. Tài khoản chi tiết: [[gl/accounts]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm mặt hàng
1. Bấm Thêm.
2. Ghi Mã hàng, Tên hàng (bắt buộc).
3. Chọn Loại (bắt buộc): Hàng hoá, Nguyên vật liệu, Thành phẩm, Công cụ dụng cụ, Dịch vụ.
4. Ghi Đơn vị tính (bắt buộc, mặc định Cái) — đây là đơn vị cơ bản.
5. Chọn Nhóm hàng; ghi Giá bán, Giá mua (dùng khi chưa có giá vốn); chọn Thuế suất GTGT; ghi Thuế suất TTĐB (%) nếu có.
6. Ghi Tồn tối thiểu, Tồn tối đa, chọn Nhà cung cấp thường mua.
7. Chọn Tính giá xuất kho (bắt buộc, mặc định Bình quân).
8. Tick theo dõi nếu cần: hạn dùng theo lô, lô, số serial, kiểm tra chất lượng khi nhập; ghi Bảo hành (tháng).
9. Thông số hoạch định: Cách cung ứng, Thời gian mua / sản xuất (ngày), SL đặt tối thiểu, Bội số đặt.
10. Ghi Mã vạch; chọn TK kho, TK doanh thu, TK giá vốn, TK chi phí nếu không dùng tài khoản mặc định.
11. Bấm Lưu (Ctrl+Enter).
- Sửa: chọn dòng, bấm Sửa hoặc nhấp đúp. Xoá: bấm Xoá. Nút Lịch sử, chuột phải Lịch sử thay đổi… để xem ai sửa gì, lúc nào.

# Tồn tối thiểu theo kho
- Chọn mặt hàng, bấm Tồn tối thiểu theo kho để khai mức riêng từng kho. Cách dùng xem ở [[inventory/items]].

# Đơn vị quy đổi
1. Chọn mặt hàng (không phải dịch vụ), bấm Đơn vị quy đổi.
2. Bấm Thêm đơn vị; ghi tên đơn vị (vd Thùng), số đơn vị cơ bản tương ứng (vd 24), tick Mặc định bán / Mặc định mua, Mã vạch riêng nếu có.
3. Bấm Lưu.
- Tồn kho, giá vốn, báo cáo kho luôn tính theo đơn vị cơ bản. Chứng từ đã lập giữ đơn vị và hệ số lúc lập; đổi hệ số chỉ áp dụng chứng từ mới.

# Các ô ảnh hưởng hạch toán
- TK kho: để trống thì theo loại — Nguyên vật liệu 152, Công cụ dụng cụ 153, Thành phẩm 155, còn lại 1561. Chỉ chọn được tài khoản chi tiết đầu 15.
- TK doanh thu: để trống thì Thành phẩm 5112, Dịch vụ 5113, còn lại 5111. Chọn được tài khoản chi tiết 511 / 711.
- TK giá vốn: để trống là 632. TK chi phí: tài khoản ghi Nợ khi mua dịch vụ.
- Thuế suất GTGT: 0%, 5%, 8%, 10%; để trống = không chịu thuế (KCT).
- Thuế suất TTĐB: hàng chịu thuế tiêu thụ đặc biệt — khi bán phần mềm tách thuế TTĐB khỏi doanh thu; để trống = không chịu.
- Giá bán: giá điền sẵn khi bán nếu không có bảng giá phù hợp ở [[sales/price-lists]].
- Không được khuyến mại: hàng cấm khuyến mại theo quy định (rượu, thuốc lá…) — không tính vào điều kiện, không được giảm, không được tặng ở [[sales/promotions]]. Không đánh dấu được khi mặt hàng đang có trong chương trình khuyến mại chưa hết hạn.
- Tính giá xuất kho: Bình quân, Nhập trước xuất trước, Đích danh (khi xuất phải chọn lô nhập). Đổi cách tính thì chạy lại [[inventory/recalc-cost]] các tháng chưa khoá. Dịch vụ luôn là Bình quân.
- Tồn tối thiểu, Tồn tối đa: dùng cho gợi ý đặt hàng [[purchase/reorder]]; tồn tối đa 0 = đặt bù lên tồn tối thiểu.
- Theo dõi số serial: nhập, xuất, chuyển kho, trả lại phải ghi đủ số serial (số serial = số lượng) mới ghi sổ được.
- Theo dõi lô: mọi lần nhập là một lô; xuất, chuyển kho, kiểm kê thiếu phải chọn lô.

# Phần mềm tự kiểm tra
- Mã hàng tối đa 40 ký tự, không trùng mã đã có; Tên hàng tối đa 300; Đơn vị tính tối đa 30.
- Thuế suất GTGT từ 0 đến 100%; thuế suất TTĐB từ 0 đến 999%, tối đa 2 số lẻ.
- Giá, tồn tối thiểu, tồn tối đa không âm; tồn tối đa (khác 0) không nhỏ hơn tồn tối thiểu.
- Bảo hành 0–240 tháng; thời gian mua / sản xuất 0–365 ngày; SL đặt tối thiểu, bội số đặt không âm, tối đa 3 số lẻ.
- Tài khoản phải là tài khoản chi tiết đang dùng; nhóm hàng, nhà cung cấp phải thuộc đơn vị (nhà cung cấp phải có vai trò nhà cung cấp).
- Mặt hàng đã có phát sinh kho: không bật / tắt theo dõi lô, không bật theo dõi serial, không chuyển thành Dịch vụ — lập mã hàng mới.
- Dịch vụ: phần mềm tự bỏ theo dõi lô, hạn dùng, serial, kiểm tra chất lượng.
- Đơn vị quy đổi: tối đa 10 đơn vị; hệ số lớn hơn 0, tối đa 6 số lẻ; không trùng tên, không khai lại đơn vị cơ bản; chỉ một đơn vị mặc định bán và một mặc định mua.
- Mặt hàng đã dùng trên chứng từ thì không xoá được — bỏ tick Đang sử dụng.

# Lưu ý
- Nhập nhiều mặt hàng: [[sys/import]], loại Mặt hàng, vật tư, dịch vụ — ghép theo mã hàng, mã nhóm chưa có tự tạo nhóm.
- Tồn kho đầu kỳ: [[inventory/opening]]. Lưới xuất Excel được.
- Danh mục này dùng chung với [[inventory/items]], [[purchase/items]].

# Liên quan
- [[sales/price-lists]], [[sales/pricing]], [[inventory/item-ledger]], [[inventory/stock-summary]].`;

g['sales/sales-analysis'] = `# Màn này dùng để làm gì
Báo cáo phân tích doanh số: số lượng, doanh thu thuần, thuế GTGT, giá vốn, lãi gộp, % lãi gộp, cộng nhóm hai cấp theo đối tượng, nhóm đối tượng, mặt hàng, nhóm hàng, nhân viên bán hàng, kho, vụ việc, tháng, loại chứng từ, và so sánh với kỳ khác. Nguồn là dòng hoá đơn bán trừ hàng bán bị trả lại, cách tính như [[sales/register]].

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định năm nay) — theo ngày chứng từ.
2. Cộng nhóm: chọn chiều cấp 1 (mặc định Đối tượng), hoặc (Không — liệt kê từng dòng). Chọn Cấp 2 nếu cần.
3. Tick Hiện dòng chi tiết để thêm từng dòng hàng dưới mỗi nhóm (Ngày, Số chứng từ, Số hoá đơn, Đối tượng, Mặt hàng, ĐVT, Đơn giá).
4. Sắp theo: chọn chỉ tiêu, Giảm dần / Tăng dần; ô Hiện … nhóm đầu chỉ giữ N nhóm cấp 1 đầu, các nhóm sau gộp một dòng (TỔNG CỘNG vẫn đủ).
5. So sánh (khi có cộng nhóm): Kỳ trước, Cùng kỳ năm trước hoặc Kỳ tự chọn; chọn Chỉ tiêu — thêm cột kỳ so sánh, chênh lệch, % tăng / giảm.
6. Lọc theo Khách hàng, Mặt hàng, Kho, Vụ việc; tick Gồm chứng từ chưa ghi sổ nếu muốn tính cả nháp (mặc định chỉ chứng từ đã ghi sổ); Dòng TỔNG CỘNG.
7. Bấm Xem.

# Các chỉ tiêu
- Số lượng: hàng trả lại trừ đi; chứng từ chỉ giảm giá không có số lượng.
- Doanh thu thuần: tiền hàng sau chiết khấu, tiền Việt, chưa thuế, trừ hàng bán bị trả lại và giảm giá hàng bán.
- Thuế GTGT; Giá vốn (chứng từ chỉ giảm giá không có giá vốn).
- Lãi gộp = doanh thu thuần − thuế TTĐB − thuế xuất khẩu − giá vốn; % lãi gộp = lãi gộp ÷ doanh thu thuần.
- Dòng "(Không …)" / "(Chưa phân nhóm)": số liệu chưa gắn chiều đó — bổ sung trên chứng từ hoặc danh mục nếu cần phân tích đủ.

# Thao tác
- Kiểm tra: rà chứng từ chưa ghi sổ trong kỳ, giá xuất kho cần tính lại, doanh thu báo cáo lệch sổ cái 511 − 521, tháng chưa khoá sổ; nút Xử lý mở màn khắc phục.
- Cột: chọn, ẩn, sắp xếp cột hiển thị (áp dụng cả khi xuất).
- Excel, PDF, CSV: xuất báo cáo; trước khi xuất phần mềm kiểm tra dữ liệu và hỏi nếu có cảnh báo (bấm Vẫn xuất để tiếp). Bảng lớn được xuất nền, xem ở Tệp xuất (trong nút ⋯).
- Hẹn giờ gửi (trong nút ⋯): tự gửi báo cáo qua email hằng ngày / tuần / tháng.
- Nút Mẫu: lưu điều kiện lọc kèm lựa chọn cột.

# Lưu ý
- Kết quả quá giới hạn màn hình chỉ hiện phần đầu và tổng chưa đủ: thu hẹp điều kiện, hoặc cộng nhóm và bỏ dòng chi tiết; bấm Excel để xuất đủ.
- Giá vốn, lãi gộp đúng khi giá xuất kho đã tính: [[inventory/recalc-cost]].
- Theo ngày chứng từ; [[sales/charts]] theo ngày hạch toán.

# Liên quan
- [[sales/register]], [[sales/charts]], [[sales/order-analysis]], [[gl/revenue-analysis]].`;

g['sales/order-analysis'] = `# Màn này dùng để làm gì
Báo cáo phân tích dòng đơn đặt hàng bán hoặc đơn mua hàng: số lượng đặt, đã giao, đã xuất hoá đơn, còn lại và giá trị tương ứng; cộng nhóm hai cấp theo đối tượng, nhóm đối tượng, mặt hàng, nhóm hàng, nhân viên, trạng thái, đơn hàng, vụ việc, tháng. Dùng để theo dõi tiến độ thực hiện đơn theo khách, theo hàng, theo nhân viên.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định năm nay) — theo ngày đặt của đơn.
2. Chọn Loại đơn (bắt buộc): Đơn đặt hàng bán (mặc định) hoặc Đơn mua hàng.
3. Lọc Trạng thái (Nháp, Đang thực hiện, Hoàn thành, Đã huỷ), Đối tượng, Mặt hàng nếu cần.
4. Cộng nhóm (mặc định Đối tượng), Cấp 2, Hiện dòng chi tiết (Ngày đơn, Số đơn, Đối tượng, Mặt hàng, Ngày giao, Trạng thái), Sắp theo, So sánh kỳ — cách dùng như [[sales/sales-analysis]].
5. Bấm Xem.

# Các chỉ tiêu
- SL đặt: số lượng trên dòng đơn.
- SL đã giao: hàng đã giao (đơn mua: đã nhận) theo dòng đơn — phiếu giao hàng và hoá đơn lập thẳng theo đơn đã ghi sổ (chứng từ nháp chưa tính); hoá đơn lập từ phiếu giao không bị đếm lại.
- SL đã xuất hoá đơn: dòng hoá đơn bán / mua đã ghi sổ lập theo dòng đơn, không tính phiếu giao hàng; hoá đơn nháp chưa tính.
- SL còn lại = SL đặt − SL đã xuất hoá đơn, không âm; đơn Đã huỷ tính bằng 0.
- Giá trị đặt: (thành tiền − chiết khấu) × tỷ giá trên đơn, tiền Việt chưa thuế. Giá trị đã xuất hoá đơn: tiền hàng (VND, chưa thuế) của dòng hoá đơn. Giá trị còn lại: giá trị đặt theo tỷ lệ SL còn lại.

# Thao tác
- Cột: chọn, ẩn, sắp xếp cột hiển thị.
- Excel, PDF, CSV; bảng lớn được xuất nền (Tệp xuất, trong nút ⋯). Hẹn giờ gửi (trong nút ⋯): tự gửi báo cáo qua email theo lịch.
- Nút Mẫu: lưu điều kiện lọc kèm lựa chọn cột.

# Lưu ý
- Kết quả quá giới hạn màn hình chỉ hiện phần đầu: thu hẹp điều kiện hoặc cộng nhóm, bỏ dòng chi tiết; bấm Excel để xuất đủ.
- Xem trễ hạn giao và số hoá đơn của từng dòng đơn: [[sales/order-progress]] (đơn mua: [[purchase/order-progress]]).

# Liên quan
- [[sales/orders]], [[purchase/orders]], [[sales/order-progress]], [[sales/order-profit]].`;

g['sales/einvoices'] = `# Màn này dùng để làm gì
Lập, phát hành và theo dõi hoá đơn điện tử cho các chứng từ bán hàng (HD) và hàng bán trả lại, giảm giá (TL) đã ghi sổ: lập XML từ chứng từ, gửi nhà cung cấp hoá đơn điện tử để ký số, cấp số và truyền cơ quan thuế, nhận mã của cơ quan thuế, gửi hoá đơn cho người mua. Hoá đơn lập sai được xử lý bằng hoá đơn thay thế hoặc điều chỉnh ngay tại màn này. Phát hành xong, ký hiệu, số, ngày hoá đơn được ghi lên chứng từ để sổ sách và bảng kê thuế dùng đúng số.

# Trước khi bắt đầu
- Tờ khai đăng ký sử dụng hoá đơn điện tử đã được cơ quan thuế chấp nhận: [[sales/einvoice-registration]].
- Kết nối nhà cung cấp và ký hiệu hoá đơn: [[sales/einvoice-connections]], [[sales/einvoice-series]], [[sales/einvoice-settings]]. Chưa chọn nhà cung cấp thì dải trên cùng báo vàng: vẫn lập, kiểm tra XML được nhưng chưa phát hành được.
- Thông tin người bán (tên, mã số thuế, địa chỉ) lấy từ [[sys/companies]].
- Chứng từ đã ghi sổ ở [[sales/invoices]], [[sales/returns]].
- Quyền: xem chứng từ để mở màn; quyền phát hành hoá đơn điện tử để lập, phát hành, thay thế, điều chỉnh, gửi email.

# Lập và phát hành
1. Chọn khoảng Từ … đến và trạng thái, bấm Xem. Lưới liệt kê mọi chứng từ HD, TL trong kỳ kèm Trạng thái HĐĐT.
2. Chọn chứng từ Chưa lập, bấm Lập XML để xem trước (không bắt buộc) — dữ liệu sai thì phần mềm báo đủ các lỗi một lần.
3. Bấm Phát hành. Trong hộp thoại chọn Ngày lập hoá đơn (mặc định hôm nay) và Mẫu số, ký hiệu (mặc định là ký hiệu mặc định; hiện số cuối đã cấp), bấm Phát hành.
4. Phần mềm lập lại XML từ chứng từ hiện tại, gửi nhà cung cấp và nhận số hoá đơn, mã tra cứu. Ký hiệu có mã (chữ C) sẽ có Mã của CQT khi cơ quan thuế cấp — bấm Cập nhật trạng thái hoặc Đồng bộ nhà cung cấp để lấy.
5. Bấm Gửi email để gửi bản PDF và XML cho người mua (để trống địa chỉ thì lấy email người mua trên hoá đơn). Cấu hình có bật tự gửi thì gửi ngay sau khi phát hành.
- Lập HĐ gộp: một hoá đơn cho nhiều chứng từ HD đã ghi sổ, chưa có hoá đơn, cùng khách hàng, cùng loại tiền, tỷ giá trong kỳ đang xem. Chọn khách hàng, tích từ hai chứng từ, bấm Lập XML gộp rồi phát hành; số hoá đơn ghi lên mọi chứng từ được gộp.
- Đồng bộ nhà cung cấp: tra mã cơ quan thuế, lấy tệp XML, PDF còn thiếu, báo trạng thái thanh toán theo sổ lên nhà cung cấp (khi nhà cung cấp có theo dõi).

# Xử lý hoá đơn lập sai
- Thay thế: chọn hoá đơn đã phát hành, bấm Thay thế, chọn Lý do thay thế (mã trên XML; mặc định 13, hoá đơn máy tính tiền 14), bấm Lập bản thay thế. Chứng từ được mở để sửa — sửa ở [[sales/invoices]], quay lại bấm Phát hành HĐ thay thế. Phát hành xong, hoá đơn cũ chuyển Đã bị thay thế. Bỏ bản thay thế (chuột phải) để khoá lại chứng từ.
- Điều chỉnh: lập chứng từ chênh lệch riêng — HD bổ sung (điều chỉnh tăng) hoặc TL trả lại, giảm giá (điều chỉnh giảm, số âm) — rồi chọn chứng từ đó, bấm Điều chỉnh, chọn lý do và hoá đơn cần điều chỉnh (TL để trống thì phần mềm tự tìm hoá đơn gốc theo dòng trả lại), bấm Lập hoá đơn điều chỉnh rồi phát hành.
- Khi phát hành thay thế / điều chỉnh: chọn Căn cứ với người mua (văn bản thoả thuận, thông báo cho người mua cá nhân, thông báo trên trang thông tin điện tử, sàn thương mại điện tử) và nhập nội dung, ngày.
- Chỉ sai tên, địa chỉ, số tiền bằng chữ…: chuột phải → Thông báo hoá đơn đã lập sai (04/SS) để lập ở [[sales/einvoice-error-notices]].
- Nhiều hoá đơn cùng người mua, cùng tháng, cùng sai: [[sales/einvoice-error-lists]].

# Các ô / cột chính
- Trạng thái HĐĐT: Chưa lập, Đã lập XML, Đã gửi, Đã phát hành, Đã có mã CQT, Lỗi, Đã huỷ, Đã bị thay thế, Xuất ngoài phần mềm (hoá đơn nhập từ XML ở [[sales/xml-import]]).
- Loại HĐ: Gốc, Thay thế, Điều chỉnh, kèm hoá đơn liên quan; "đang lập thay thế" khi có bản thay thế chưa phát hành.
- Thanh toán (NCC), Thông báo sai sót, Đã gửi email; Ghi chú hiện nội dung lỗi.

# Phần mềm tự kiểm tra
- Chỉ lập cho chứng từ đã ghi sổ; chứng từ đã có hoá đơn hiệu lực hoặc xuất ngoài phần mềm không lập lại.
- Hoá đơn: ký hiệu đúng dạng và khớp năm lập; đủ tên, mã số thuế, địa chỉ người bán; có tên người mua, mã số thuế người mua đúng dạng (có mã số thuế thì phải có địa chỉ); mẫu 2 không có thuế GTGT; không có dòng âm (dùng điều chỉnh); tổng thanh toán lớn hơn 0.
- Ngày lập không sau hôm nay, không trước ngày hoá đơn đã cấp số gần nhất của ký hiệu; hoá đơn thay thế / điều chỉnh không trước ngày hoá đơn bị xử lý.
- Lý do 13 / 14 (lập sai) bắt buộc có căn cứ với người mua, ngày căn cứ không sau ngày lập; trừ ký hiệu chuyển theo bảng tổng hợp và mua bán trên sàn.
- Hoá đơn máy tính tiền (ký hiệu chữ M) lập sai chỉ được thay thế; không thay thế hoá đơn điều chỉnh; mỗi hoá đơn chỉ một bản thay thế / điều chỉnh đang xử lý; hoá đơn đang ở bảng kê 01/BK-ĐCTT xử lý theo bảng kê.
- Mỗi ký hiệu chỉ phát hành qua một kết nối; cơ quan thuế có thông báo ngừng sử dụng hoá đơn đang hiệu lực thì không phát hành.
- Hoá đơn đã phát hành không sửa, không bỏ ghi sổ, không xoá chứng từ được.

# Lưu ý
! Hoá đơn đã phát hành không huỷ được (Điều 10, Điều 24 Thông tư 91/2026/TT-BTC): sai số liệu thì thay thế / điều chỉnh, chỉ sai tên, địa chỉ… thì gửi thông báo 04/SS-HĐĐT. Bỏ nháp chỉ dùng cho bản nháp hoặc bản lỗi.
! Lần gửi trước chưa rõ kết quả (lỗi đường truyền): bấm Phát hành lại — phần mềm tra theo mã giao dịch trước, không lập trùng; lúc này không đổi ký hiệu, ngày lập được.
! Ngày lập khác ngày chứng từ thì hộp thoại cảnh báo: thời điểm lập hoá đơn là thời điểm chuyển giao quyền sở hữu hàng hoá / hoàn thành dịch vụ.
- Nhà cung cấp Giả lập chỉ để thử: số hoá đơn giả, không gửi cơ quan thuế.
- Nhấp đúp hoặc bấm Chi tiết để xem thông tin, nhật ký và XML; PDF tải bản thể hiện.

# Liên quan
- [[sales/einvoice-problems]], [[sales/einvoice-events]], [[tax/vat-out]], [[sales/flow]].`;

g['sales/einvoice-problems'] = `# Màn này dùng để làm gì
Liệt kê các hoá đơn điện tử của đơn vị đang cần xử lý: lỗi khi phát hành hoặc cơ quan thuế không cấp mã, đã gửi lâu chưa có kết quả, hoá đơn có mã chưa nhận mã của cơ quan thuế, bản nháp để lâu chưa phát hành. Dùng để rà soát hằng ngày, tránh bỏ sót hoá đơn chưa hợp lệ. Màn này có hai thẻ: Hoá đơn cần xử lý và Lịch sử truyền nhận.

# Trước khi bắt đầu
- Hoá đơn đã lập / phát hành ở [[sales/einvoices]].
- Quyền: xem chứng từ để mở màn; quyền phát hành hoá đơn điện tử để cập nhật trạng thái, lập thông báo 04/SS.

# Các bước thực hiện
1. Mở màn — danh sách tự tải, xếp mức nặng trước (Lỗi, Cần kiểm tra, Nhắc), rồi theo ngày chứng từ.
2. Đọc cột Vấn đề và Nội dung lỗi để biết việc cần làm.
3. Bấm Cập nhật trạng thái tất cả để hỏi nhà cung cấp trạng thái mọi hoá đơn đang chờ kết quả / chưa có mã; phần mềm báo số hoá đơn đã kiểm tra, số đổi trạng thái, số lỗi.
4. Chọn một dòng loại chờ kết quả / chưa có mã, bấm Cập nhật hoá đơn này để tra riêng.
5. Hoá đơn Lỗi: bấm Mở màn hoá đơn điện tử, sửa chứng từ theo nội dung lỗi rồi phát hành lại. Bản nháp để lâu: phát hành hoặc bỏ nháp ở đó.
6. Bấm Lập thông báo 04/SS (khi dòng đã có số hoá đơn) để mở [[sales/einvoice-error-notices]] với hoá đơn chọn sẵn.

# Các ô / cột chính
- Mức: Lỗi (tô đỏ dòng) — lỗi phát hành / cơ quan thuế không cấp mã; Cần kiểm tra — đã gửi quá 24 giờ chưa có kết quả, hoặc hoá đơn ký hiệu có mã (chữ C) đã phát hành mà chưa có mã của cơ quan thuế; Nhắc — bản nháp quá 3 ngày chưa phát hành, hoặc hoá đơn có mã đã huỷ chưa có thông báo 04/SS (chỉ dữ liệu cũ, hoá đơn lập trước 01/6/2025).
- Ký hiệu / số, Trạng thái HĐĐT, Tổng thanh toán, Cập nhật lúc.
- Nhấp đúp: dòng cần thông báo mở màn thông báo 04/SS; dòng khác mở màn Hoá đơn điện tử.

# Lưu ý
! Danh sách không tự sửa hoá đơn — mỗi vấn đề phải xử lý ở màn tương ứng.
- Cập nhật trạng thái tất cả lấy cả hoá đơn mới gửi chưa quá 24 giờ.
- Lưới xuất Excel được; bấm biểu tượng làm tươi để tải lại.

# Liên quan
- [[sales/einvoices]], [[sales/einvoice-events]], [[invoice/tax-notices]].`;

g['sales/einvoice-events'] = `# Màn này dùng để làm gì
Lịch sử truyền nhận hoá đơn điện tử của cả đơn vị: mỗi lần lập XML, phát hành, cập nhật trạng thái, bị thay thế, huỷ, gửi email, lấy tệp từ nhà cung cấp… là một dòng, kèm kết quả, nội dung trả về và người thực hiện. Dùng để tra lại khi hoá đơn bị lỗi, khi người mua hỏi đã gửi chưa, hoặc khi đối chiếu với nhà cung cấp. Màn này có hai thẻ: Hoá đơn cần xử lý và Lịch sử truyền nhận.

# Các bước thực hiện
1. Chọn khoảng Từ … đến (mặc định 30 ngày gần nhất).
2. Chọn Thao tác cần xem (Lập XML, Phát hành, Cập nhật trạng thái, Huỷ, Gửi email, Bị thay thế) hoặc để Mọi thao tác.
3. Danh sách tự tải khi đổi điều kiện; bấm biểu tượng làm tươi để tải lại.

# Các ô / cột chính
- Thời điểm, Thao tác, Kết quả (trạng thái sau thao tác; lỗi tô đỏ cả dòng), Nội dung (thông báo của nhà cung cấp, địa chỉ email đã gửi, lý do…).
- Chứng từ, Ký hiệu / số, Khách hàng.
- Nhà cung cấp, Môi trường (Chính thức / Thử), Người thực hiện — trống khi do tiến trình đồng bộ tự chạy.

# Lưu ý
- Tiến trình đồng bộ nền chỉ ghi lịch sử khi trạng thái đổi; người dùng bấm cập nhật thì ghi cả lần hỏi không đổi trạng thái.
- Mỗi lần xem tối đa 5.000 dòng mới nhất — thu hẹp khoảng ngày nếu cần.
- Nhật ký của riêng một hoá đơn: bấm Chi tiết ở [[sales/einvoices]].
- Lưới xuất Excel được.

# Liên quan
- [[sales/einvoices]], [[sales/einvoice-problems]].`;

g['sales/einvoice-error-notices'] = `# Màn này dùng để làm gì
Lập thông báo hoá đơn điện tử đã lập sai (mẫu 04/SS-HĐĐT) gửi cơ quan thuế, tải XML và mẫu Excel để ký, nộp, rồi ghi nhận đã gửi và kết quả tiếp nhận. Dùng khi hoá đơn chỉ sai tên, địa chỉ, số tiền bằng chữ hoặc nội dung khác mà không sai mã số thuế, số tiền, thuế suất, tiền thuế, hàng hoá (loại 1), hoặc khi giải trình theo thông báo rà soát của cơ quan thuế (loại 2). Thông báo không làm thay đổi hoá đơn hay sổ sách.

# Trước khi bắt đầu
- Hoá đơn đã cấp số ở [[sales/einvoices]].
- Mã số thuế đơn vị ở [[sys/companies]]; tên và mã cơ quan thuế quản lý ở phần thông tin cơ quan thuế của [[tax/filings]].
- Quyền: xem chứng từ để mở màn; quyền phát hành hoá đơn điện tử để lập, sửa, ghi nhận.

# Lập thông báo
1. Bấm Lập thông báo (hoặc từ [[sales/einvoices]] chuột phải → Thông báo hoá đơn đã lập sai (04/SS) để có sẵn hoá đơn).
2. Chọn Loại thông báo: 1 — Người bán tự phát hiện sai sót; 2 — Theo thông báo rà soát của cơ quan thuế (nhập thêm Số và Ngày thông báo của CQT).
3. Chọn Ngày lập, ghi Địa danh.
4. Ở bảng Hoá đơn đã cấp số, chọn khoảng ngày rồi tích hoá đơn. Cột Đã có thông báo cho biết hoá đơn đã nằm ở thông báo nào.
5. Mỗi hoá đơn ghi Lý do. Cột Thông báo/ Giải trình tự theo loại: loại 1 là Thông báo, loại 2 là Giải trình.
6. Bấm Lưu (lưu nháp được khi chưa đủ thông tin; dải vàng bên dưới liệt kê mục cần bổ sung).

# Gửi và ghi nhận kết quả
1. Chọn thông báo, bấm Tải XML (định dạng 2.1.1) hoặc Tải mẫu (Excel) để ký số và nộp.
2. Bấm Ghi nhận đã gửi: nhập Ngày gửi, Mã giao dịch điện tử.
3. Có kết quả: bấm CQT tiếp nhận (nhập số thông báo tiếp nhận 01/TB-SSĐT) hoặc Không tiếp nhận (nhập lý do).
4. Ghi nhận nhầm: bấm Mở lại — Đã gửi về Nháp, có kết quả về Đã gửi.

# Phần mềm tự kiểm tra
- Ngày lập không sau hôm nay; tối đa 500 hoá đơn, không trùng hoá đơn; chỉ hoá đơn đã cấp số của đơn vị.
- Khi ghi nhận đã gửi: đủ mã số thuế, tên và mã cơ quan thuế, địa danh; có ít nhất một hoá đơn; lý do mỗi dòng tối thiểu 5 ký tự (kèm số, ngày thông báo của CQT tối đa 255 ký tự); ngày hoá đơn không sau ngày thông báo.
- Loại 2: bắt buộc số, ngày thông báo của CQT, ngày đó không sau ngày lập.
- Loại 1 không dùng cho hoá đơn đã bị thay thế / đã huỷ, và không dùng cho hoá đơn đã gửi cơ quan thuế theo Bảng tổng hợp — điều chỉnh trên [[invoice/summaries]] kỳ sau.
- Ngày gửi từ ngày lập đến hôm nay; ngày tiếp nhận từ ngày gửi đến hôm nay; lý do không tiếp nhận tối thiểu 5 ký tự.
- Chỉ sửa, xoá thông báo Nháp.

# Lưu ý
! Sai mã số thuế, số tiền, thuế suất, tiền thuế, hàng hoá: không dùng thông báo này — lập hoá đơn thay thế / điều chỉnh ở [[sales/einvoices]]; không còn huỷ hoá đơn.
! Ngày lập trước 01/6/2025 dùng mẫu cũ (tính chất huỷ / điều chỉnh / thay thế / giải trình) — chỉ để ghi nhận thông báo đã gửi trước đây.
- Dòng ghi căn cứ dưới lưới cho biết mẫu áp dụng theo ngày lập.

# Liên quan
- [[invoice/tax-notices]], [[sales/einvoice-problems]], [[sales/einvoice-error-lists]].`;

g['sales/einvoice-error-lists'] = `# Màn này dùng để làm gì
Lập bảng kê các hoá đơn điện tử đã lập sai (mẫu 01/BK-ĐCTT) khi nhiều hoá đơn của cùng một người mua, lập trong cùng tháng, cùng sai một nội dung: thay vì xử lý từng hoá đơn, lập một hoá đơn thay thế hoặc một hoá đơn điều chỉnh cho cả bảng kê. Màn dựng số liệu trước / sau / chênh lệch từ chứng từ, lập bản nháp hoá đơn xử lý để phát hành ở [[sales/einvoices]], và tải mẫu Excel để hai bên ký.

# Trước khi bắt đầu
- Các hoá đơn lập sai đã phát hành, còn hiệu lực ở [[sales/einvoices]].
- Điều chỉnh: lập trước chứng từ chênh lệch cho từng hoá đơn — HD bổ sung (tăng) ở [[sales/invoices]] hoặc TL trả lại, giảm giá (giảm) ở [[sales/returns]], đã ghi sổ.
- Quyền: xem chứng từ để mở màn; quyền phát hành hoá đơn điện tử để lập, sửa, xoá.

# Lập bảng kê
1. Bấm Lập bảng kê.
2. Chọn Hình thức: Thay thế hoặc Điều chỉnh. Ghi Số bảng kê, Ngày bảng kê.
3. Chọn Người mua và Tháng lập hoá đơn — bảng dưới hiện các hoá đơn còn hiệu lực của người mua trong tháng.
4. Chọn Lý do (mã trên XML, mặc định 13) và ghi Lý do điều chỉnh/thay thế (nội dung cùng sai).
5. Tích từ hai hoá đơn trở lên. Hình thức Điều chỉnh: mỗi hoá đơn chọn một Chứng từ điều chỉnh.
6. Bấm Lưu.

# Lập hoá đơn xử lý
1. Thay thế: bấm Lập hoá đơn xử lý — các chứng từ bán hàng của hoá đơn lập sai được mở để sửa; sửa xong bấm Lập lại hoá đơn xử lý để cập nhật "Thông tin sau".
2. Điều chỉnh: bấm Lập hoá đơn xử lý — phần mềm gộp các chứng từ chênh lệch thành một hoá đơn điều chỉnh.
3. Phát hành bản nháp ở [[sales/einvoices]]. Cột Hoá đơn xử lý cho biết trạng thái, ký hiệu, số.
4. Bấm Tải mẫu 01/BK-ĐCTT (Excel) để in, ký.
- Phần dưới hiện từng dòng hàng trước / sau và chênh lệch trước thuế, thuế, thanh toán; dải vàng báo dòng chưa dựng được số liệu.

# Phần mềm tự kiểm tra
- Số bảng kê bắt buộc, tối đa 50 ký tự, không trùng; ngày bảng kê không sau hôm nay và không trước ngày hoá đơn lập sai muộn nhất; lý do tối thiểu 5 ký tự.
- Từ hai hoá đơn trở lên, cùng người mua, cùng tháng, còn hiệu lực, không phải hoá đơn điều chỉnh, không đang có bản nháp xử lý, không ở bảng kê khác chưa xử lý xong; cùng kết nối phát hành.
- Đã thay thế thì lần sau thay thế; đã điều chỉnh thì lần sau điều chỉnh.
- Thay thế: các hoá đơn cùng loại tiền, tỷ giá; không dùng chứng từ điều chỉnh.
- Điều chỉnh: mỗi hoá đơn một chứng từ HD / TL riêng, đã ghi sổ, cùng người mua, chưa có hoá đơn, không phải chiết khấu thương mại trừ trên hoá đơn khác, không phải chứng từ của chính hoá đơn đó; tất cả cùng tăng hoặc cùng giảm, cùng loại tiền.
- Đã có bản nháp hoá đơn xử lý thì không sửa, xoá bảng kê (bỏ bản nháp trước); đã phát hành thì giữ bảng kê.
- Ngày lập hoá đơn xử lý không trước ngày bảng kê.

# Lưu ý
! Trước khi xử lý phải có văn bản thoả thuận với người mua là tổ chức, hộ / cá nhân kinh doanh, hoặc thông báo cho người mua là cá nhân — nhập căn cứ khi phát hành.
! Nhà cung cấp đã kết nối chưa hỗ trợ lập một hoá đơn cho nhiều hoá đơn theo bảng kê thì phần mềm báo — lập trên hệ thống của nhà cung cấp hoặc xử lý từng hoá đơn.
- Một hoá đơn sai: thay thế / điều chỉnh trực tiếp ở [[sales/einvoices]].

# Liên quan
- [[sales/einvoices]], [[sales/einvoice-error-notices]].`;

g['sales/einvoice-registration'] = `# Màn này dùng để làm gì
Lập tờ khai đăng ký / thay đổi thông tin sử dụng hoá đơn điện tử (mẫu 01/ĐKTĐ-HĐĐT): phần mềm điền sẵn thông tin, kiểm tra đủ mục, xuất XML để ký số và nộp qua cổng của cơ quan thuế hoặc nhà cung cấp; sau đó ghi nhận đã gửi và kết quả chấp nhận. Màn cũng cảnh báo khi ký hiệu hoá đơn đang dùng không khớp hình thức, loại hoá đơn đã đăng ký.

# Trước khi bắt đầu
- Thông tin đơn vị (mã số thuế, địa chỉ, điện thoại, email, người đại diện) ở [[sys/companies]]; tên, mã cơ quan thuế quản lý ở phần thông tin cơ quan thuế của [[tax/filings]].
- Ký hiệu hoá đơn đang dùng ở [[sales/einvoice-series]] (dùng để gợi ý hình thức, loại hoá đơn).
- Quyền: quản trị hệ thống để lập, sửa, ghi nhận; người có quyền xem chứng từ chỉ xem, tải XML.

# Lập tờ khai
1. Bấm Lập tờ khai — phần mềm điền sẵn theo tờ khai đã chấp nhận gần nhất (nếu có) hoặc theo thông tin đơn vị và ký hiệu đang dùng.
2. Chọn Nội dung tờ khai: đăng ký / thay đổi thông tin, hoặc ủy nhiệm / nhận ủy nhiệm lập hoá đơn. Chọn Loại tờ khai (Đăng ký mới / Thay đổi thông tin), Ngày lập.
3. Ghi Địa danh, địa chỉ, thư điện tử liên hệ; người đại diện theo pháp luật (họ tên, điện thoại, ngày sinh, quốc tịch, số định danh hoặc hộ chiếu).
4. Đánh dấu mục 1 Hình thức hoá đơn, mục 2 Hình thức gửi dữ liệu, mục 3 Phương thức chuyển dữ liệu (hoá đơn không mã), mục 4 Loại hoá đơn sử dụng.
5. Mục 5: Thêm chứng thư số — tổ chức cung cấp, số sê-ri, thời hạn, hình thức (Thêm mới, Gia hạn, Ngừng sử dụng).
6. Mục 7, 8: tổ chức cung cấp dịch vụ hoá đơn điện tử, đơn vị truyền nhận dữ liệu (nếu có). Tờ khai ủy nhiệm: khai mục 6 thay cho các mục 1–4.
7. Bấm Lưu (lưu nháp được khi chưa đủ; dải vàng dưới lưới liệt kê mục cần bổ sung).

# Gửi và ghi nhận kết quả
1. Bấm Tải XML, ký số và nộp.
2. Bấm Ghi nhận đã gửi: Ngày gửi, Mã giao dịch điện tử.
3. Bấm CQT chấp nhận (nhập số thông báo chấp nhận 01/TB-ĐKĐT) hoặc Không chấp nhận (lý do). Mở lại để sửa ghi nhận nhầm.

# Phần mềm tự kiểm tra
- Ngày lập không sau hôm nay; ngày gửi từ ngày lập đến hôm nay; ngày chấp nhận từ ngày gửi đến hôm nay.
- Đã có tờ khai được chấp nhận thì chỉ gửi tờ khai thay đổi thông tin; chưa có thì phải đăng ký mới. Tờ khai ủy nhiệm là thay đổi thông tin, ngày lập từ 01/7/2026.
- Ít nhất một hình thức hoá đơn và một loại hoá đơn; hoá đơn không mã phải chọn hình thức gửi và phương thức chuyển dữ liệu.
- Đủ mã số thuế, cơ quan thuế, địa danh, địa chỉ, email đúng dạng, thông tin người đại diện (công dân Việt Nam: số định danh 12 chữ số; người nước ngoài: hộ chiếu).
- Ít nhất một chứng thư số, không trùng sê-ri; chứng thư đã hết hạn thì gia hạn hoặc khai ngừng sử dụng.
- Chỉ sửa, xoá tờ khai Nháp.

# Lưu ý
! Chỉ dùng hoá đơn điện tử sau khi tờ khai được cơ quan thuế chấp nhận — dải trên cùng báo tình trạng và các ký hiệu lệch với tờ khai.
! Ngày lập trước 01/7/2026 dùng mẫu cũ (XML 2.1.0, chỉ các mục có trên mẫu cũ); từ ngày đó dùng mẫu Phụ lục III Thông tư 91/2026/TT-BTC, XML 2.1.1.
- Mục 9, 9a, 10 chưa khai trên phần mềm — khai trực tiếp trên cổng của cơ quan thuế.
- Chứng thư số sắp hết hạn được nhắc ở [[overview/todo]] (số ngày báo trước đặt ở [[sales/einvoice-settings]]).

# Liên quan
- [[sales/einvoice-series]], [[sales/einvoice-connections]], [[invoice/tax-notices]].`;

g['sales/einvoice-series'] = `# Màn này dùng để làm gì
Danh mục mẫu số, ký hiệu hoá đơn điện tử của đơn vị: nhiều ký hiệu theo năm, theo cửa hàng, có mã / không mã, phiếu xuất kho điện tử. Mỗi ký hiệu chọn kết nối nhà cung cấp dùng để phát hành; một ký hiệu là mặc định khi lập hoá đơn. Lưới cho biết số hoá đơn đã cấp, số cuối, ngày hoá đơn cuối, số bản nháp của từng ký hiệu.

# Trước khi bắt đầu
- Kết nối nhà cung cấp đã khai: [[sales/einvoice-connections]] (bấm nút Kết nối nhà cung cấp trên thanh công cụ).
- Ký hiệu đã khai trên tờ khai đăng ký: [[sales/einvoice-registration]].
- Quyền: xem chứng từ để mở màn; quản trị hệ thống để thêm, sửa, xoá.

# Thêm, sửa, xoá
1. Bấm Thêm, nhập các ô rồi bấm Lưu (Ctrl+Enter).
2. Chọn dòng rồi bấm Sửa (hoặc nhấp đúp) / Xoá; chuột phải có Sửa, Xoá, Lịch sử thay đổi.
3. Lưới xuất Excel được.

# Các ô / cột chính
- Mẫu số (bắt buộc): 1 — Hoá đơn giá trị gia tăng; 2 — Hoá đơn bán hàng; 6 — Phiếu xuất kho điện tử.
- Ký hiệu (bắt buộc), 6 ký tự: C / K (có / không mã của cơ quan thuế), 2 số cuối năm, 1 chữ loại (T = đã đăng ký với cơ quan thuế; mẫu 6: N = kiêm vận chuyển nội bộ, B = gửi bán đại lý), 2 chữ tự đặt. VD C26TAA.
- Tên gọi: để phân biệt khi chọn ký hiệu lúc phát hành.
- Mặc định khi lập hoá đơn: chỉ một ký hiệu; đổi ký hiệu mặc định thì cấu hình hoá đơn điện tử dùng theo.
- Chuyển dữ liệu theo Bảng tổng hợp (01/TH-HĐĐT): chỉ cho hoá đơn không mã của các ngành được phép (ghi chú dưới ô); hoá đơn của ký hiệu này gửi qua [[invoice/summaries]].
- Kết nối nhà cung cấp: trống là kết nối mặc định.
- Mã mẫu trên hệ thống nhà cung cấp, Loại hoá đơn (nhà cung cấp): nhập khi nhà cung cấp yêu cầu.

# Phần mềm tự kiểm tra
- Mẫu số chỉ 1, 2, 6; ký hiệu đúng dạng; chữ N / B chỉ dùng cho mẫu 6 và mẫu 6 phải có chữ N hoặc B.
- Không trùng mẫu số + ký hiệu. Ký hiệu mặc định phải đang dùng và không được là mẫu 6; không bỏ mặc định khi chưa chọn ký hiệu khác; không xoá ký hiệu mặc định.
- Chuyển theo bảng tổng hợp chỉ với ký hiệu chữ K, mẫu 1 hoặc 2; đã có hoá đơn lên bảng tổng hợp thì không bỏ được.
- Kết nối phải thuộc đơn vị và đang dùng.
- Ký hiệu đã có hoá đơn: không đổi mẫu số / ký hiệu, không xoá (bỏ Đang dùng để ngừng); đã cấp số qua nhà cung cấp thì không đổi kết nối, mã mẫu.
- Khi phát hành: ký hiệu phải đúng năm của ngày lập hoá đơn; nhà cung cấp yêu cầu mã mẫu mà ký hiệu chưa khai thì không phát hành được.

# Lưu ý
! Mỗi ký hiệu chỉ phát hành qua một kết nối. Đổi nhà cung cấp hoặc sang năm mới thì thêm ký hiệu mới, không sửa ký hiệu cũ.
- Ký hiệu có mã / không mã, loại hoá đơn phải khớp tờ khai đã được chấp nhận — màn [[sales/einvoice-registration]] cảnh báo nếu lệch.

# Liên quan
- [[sales/einvoices]], [[invoice/stock-transfers]], [[sales/einvoice-settings]].`;

g['sales/einvoice-connections'] = `# Màn này dùng để làm gì
Khai các kết nối tới nhà cung cấp hoá đơn điện tử: mỗi đơn vị có thể có nhiều kết nối (nhiều nhà cung cấp, tài khoản trụ sở / chi nhánh, môi trường thử / chính thức), một kết nối mặc định. Nhà cung cấp ký số hoá đơn bằng chứng thư số của đơn vị lưu tại nhà cung cấp và truyền cơ quan thuế. Mỗi ký hiệu hoá đơn phát hành qua một kết nối, chọn ở danh mục ký hiệu.

# Trước khi bắt đầu
- Hợp đồng, tài khoản kết nối do nhà cung cấp cấp; mẫu hoá đơn, ký hiệu, chứng thư số đã khai trên hệ thống của nhà cung cấp.
- Quản trị máy chủ đặt mật khẩu vào một biến môi trường trên máy chủ rồi khởi động lại dịch vụ.
- Quyền: xem chứng từ để mở màn; quản trị hệ thống để thêm, sửa, thử, xoá.

# Thêm, sửa kết nối
1. Bấm Thêm kết nối (hoặc chọn dòng, bấm Sửa / nhấp đúp).
2. Nhập Tên kết nối, chọn Nhà cung cấp, Môi trường (Thử nghiệm / Chính thức).
3. MST đơn vị / chi nhánh phát hành: trống là mã số thuế của đơn vị.
4. Nhà cung cấp thật: nhập Địa chỉ API, Tài khoản, Tên biến môi trường chứa mật khẩu (bắt buộc).
5. Thời gian chờ (giây), Kết nối mặc định, Đang dùng, Ghi chú. Bấm Lưu.
6. Bấm Thử kết nối để kiểm tra đăng nhập nhà cung cấp.
- Đặt mặc định: chọn kết nối đang dùng, bấm Đặt mặc định. Nút Mẫu số, ký hiệu mở [[sales/einvoice-series]].

# Các ô / cột chính
- MST phát hành: hiện "(MST đơn vị)" khi để trống.
- Biến mật khẩu: chữ đỏ "(chưa đặt)" khi máy chủ chưa có biến đó.
- Ký hiệu dùng, HĐ đã cấp số: số ký hiệu gắn kết nối và số hoá đơn đã phát hành qua kết nối.
- Nhà cung cấp Giả lập: cấp số, mã tra cứu giả, không gửi cơ quan thuế — chỉ để thử quy trình.

# Phần mềm tự kiểm tra
- Tên kết nối bắt buộc, tối đa 100 ký tự, không trùng.
- Giả lập chỉ dùng môi trường thử. Địa chỉ API phải là URL đầy đủ, môi trường chính thức bắt buộc https.
- Tên biến môi trường chỉ gồm chữ, số, gạch dưới. Mã số thuế phát hành 10 số hoặc 10 số-3 số. Thời gian chờ 10–600 giây.
- Kết nối mặc định phải đang dùng; muốn bỏ mặc định thì đặt kết nối khác làm mặc định trước; không xoá kết nối mặc định.
- Đã có hoá đơn phát hành thì không đổi nhà cung cấp (thêm kết nối mới); còn ký hiệu đang dùng gắn kết nối thì không ngừng dùng được.
- Kết nối đã có hoá đơn hoặc ký hiệu dùng thì không xoá — bỏ Đang dùng để ngừng.

# Lưu ý
! Mật khẩu không lưu trong phần mềm — chỉ ghi tên biến môi trường.
! Một số nhà cung cấp yêu cầu văn bản thoả thuận (tên, ngày) cho mọi hoá đơn thay thế / điều chỉnh, yêu cầu mã mẫu ở danh mục ký hiệu, hoặc phải bật cho phép ngày lập khác ngày hiện tại trên hệ thống của họ mới phát hành lùi ngày được — xem hướng dẫn hiện trong hộp thoại khi chọn nhà cung cấp.
- Kết nối mặc định cũng sửa được ở [[sales/einvoice-settings]].

# Liên quan
- [[sales/einvoice-series]], [[sales/einvoices]], [[sales/einvoice-events]].`;

g['sales/einvoice-settings'] = `# Màn này dùng để làm gì
Cấu hình hoá đơn điện tử của đơn vị: kết nối mặc định tới nhà cung cấp, mẫu số, ký hiệu mặc định, hình thức thanh toán ghi trên hoá đơn, email gửi hoá đơn cho người mua, và đồng bộ tự động với nhà cung cấp (tra mã cơ quan thuế, lấy tệp, báo trạng thái thanh toán, nhắc chứng thư số sắp hết hạn).

# Trước khi bắt đầu
- Tài khoản kết nối của nhà cung cấp; mật khẩu đặt trong biến môi trường trên máy chủ.
- Máy chủ gửi thư ở [[sys/mail]] (để gửi hoá đơn qua email).
- Quyền: quản trị hệ thống.

# Kết nối mặc định
1. Chọn Nhà cung cấp và Môi trường (Thử nghiệm / Chính thức). Chưa kết nối thì vẫn lập, kiểm tra XML được nhưng chưa phát hành được.
2. Chọn Mẫu số (1 — GTGT, 2 — Bán hàng), nhập Ký hiệu hoá đơn (VD C26TAA), chọn Hình thức thanh toán (TM/CK, TM, CK, Bù trừ công nợ).
3. Nhập Địa chỉ API, Tài khoản, Tên biến môi trường chứa mật khẩu.
4. Email gửi hoá đơn: Gửi kèm bản sao (CC) tới; tích Phát hành xong tự gửi email hoá đơn (PDF + XML) cho người mua có email; bấm Soạn mẫu thư gửi hoá đơn… để sửa tiêu đề, nội dung thư.
5. Bấm Lưu cấu hình.
- Lưu cấu hình đồng thời cập nhật kết nối mặc định và đặt ký hiệu vừa nhập làm ký hiệu mặc định trong [[sales/einvoice-series]] (chưa có thì thêm).

# Đồng bộ với nhà cung cấp, chữ ký số
1. Tích Tự tra mã cơ quan thuế và lấy tệp (XML, PDF) từ nhà cung cấp, nhập số ngày gần đây cần theo dõi (1–365).
2. Tích Tự báo trạng thái thanh toán theo sổ lên nhà cung cấp, nhập số ngày (1–1095).
3. Nhập Báo trước khi chứng thư số hết hạn (0–365 ngày).
4. Bấm Lưu thiết lập đồng bộ.
- Tiến trình nền chạy định kỳ (mặc định 10 phút) cho đơn vị bật tự đồng bộ; nút Đồng bộ nhà cung cấp ở [[sales/einvoices]] chạy ngay.
- Hoá đơn được coi là đã thanh toán khi mọi chứng từ của hoá đơn đã ghi sổ và thu tiền ngay (Nợ 111 / 112), hoặc phần còn nợ trên TK công nợ bằng 0. Chỉ theo dõi hoá đơn gốc / thay thế còn hiệu lực, qua nhà cung cấp có ghi nhận thanh toán.
- Chứng thư số lấy từ tờ khai 01/ĐKTĐ-HĐĐT đã được chấp nhận ([[sales/einvoice-registration]]); sắp hết hạn thì nhắc ở [[overview/todo]].

# Phần mềm tự kiểm tra
- Ký hiệu đúng dạng và khớp năm hiện tại, hoặc năm sau (khai trước ký hiệu cho năm mới từ cuối năm).
- Tối đa 5 địa chỉ CC, cách nhau dấu chấm phẩy.
- Kết nối: như ở [[sales/einvoice-connections]] (Giả lập chỉ môi trường thử, URL đầy đủ, chính thức phải https, nhà cung cấp thật bắt buộc địa chỉ API, tài khoản, tên biến mật khẩu).
- Thiết lập đồng bộ chỉ lưu được sau khi đã lưu cấu hình hoá đơn điện tử; số ngày nằm trong khoảng cho phép.

# Lưu ý
! Mật khẩu không lưu trong phần mềm — chỉ ghi tên biến môi trường trên máy chủ.
- Thông tin người bán (tên, mã số thuế, địa chỉ) lấy từ [[sys/companies]].
- Nhiều kết nối, chi nhánh, mã số thuế phát hành riêng: [[sales/einvoice-connections]]. Nhiều ký hiệu: [[sales/einvoice-series]], chọn khi phát hành.

# Liên quan
- [[sales/einvoices]], [[sales/einvoice-registration]].`;

g['sales/dms-setup'] = `# Màn này dùng để làm gì
Thiết lập bán hàng hiện trường: nhân viên thị trường đi tuyến, ghé điểm bán (cửa hàng, tạp hoá) theo lịch, đặt hàng và thu tiền trên điện thoại. Màn này khai tuỳ chọn chung, khu vực và người phụ trách, tuyến và lịch ghé, loại điểm bán, lý do (không đặt hàng, giao thiếu), tiêu chí ghé cùng, hàng trọng điểm, tồn chuẩn trên kệ. Nhân viên dùng ứng dụng điện thoại ở địa chỉ /#/ban (nút Mở ứng dụng điện thoại).

# Trước khi bắt đầu
- Quản trị bật phân hệ Bán hàng hiện trường ở [[sys/modules]] (cần phân hệ Đơn hàng).
- Mỗi nhân viên một tài khoản người dùng riêng (không dùng chung), vai trò có quyền "Bán hàng hiện trường trên điện thoại"; người phụ trách khu vực cần quyền "xem bán hàng hiện trường"; người thiết lập cần quyền "thiết lập bán hàng hiện trường". Khai ở [[sys/users]], [[sys/roles]].
- Khách hàng muốn đưa vào tuyến phải là điểm bán: thêm ở [[sales/dms-outlets]].
- Nhân viên bán hàng ghi trên đơn là đối tượng đánh dấu nhân viên ở [[sales/customers]] hoặc danh mục đối tượng.

# Các bước thiết lập
1. Thẻ Tuỳ chọn: khoảng cách cho phép khi vào điểm (mặc định 200 m), chặn hay chỉ ghi lại khi xa hơn, giờ làm, bắt buộc ảnh, số ngày giữ vị trí / ảnh; kho xuất mặc định, ngày giao sau ngày đặt, TK tiền mặt của phiếu thu; có cho nhân viên đề nghị giá khác giá quy định không và mức lệch (%) không phải duyệt (0 = mọi mức lệch đều phải duyệt); có bắt buộc ảnh khi xác nhận giao hàng không. Bấm Lưu tuỳ chọn.
2. Thẻ Khu vực: thêm khu vực theo cây (Thuộc khu vực), chọn Người phụ trách và Mã thống kê (ghi lên dòng đơn khi điểm bán không gắn kênh).
3. Thẻ Loại điểm bán: khai danh mục cho nhân viên chọn trên điện thoại. Thẻ Lý do: mỗi lý do chọn Dùng cho — Không đặt hàng khi ghé, hoặc Giao thiếu, khách không nhận (người giao chọn khi xác nhận giao hàng ở [[sales/dms-deliveries]]).
4. Thẻ Tuyến, lịch ghé: Thêm tuyến, chọn Khu vực, Nhân viên (tài khoản đăng nhập điện thoại), NV bán hàng ghi trên đơn, Kho xuất. Phần Lịch ghé: Thêm điểm, chọn điểm bán, thứ, tần suất (hằng tuần, tuần lẻ / chẵn, tuần 1–4 của tháng) và thứ tự đi. Bấm Lưu.
5. Thẻ Tiêu chí ghé cùng: các tiêu chí giám sát chấm khi đi cùng tuyến (vd chào hỏi, kiểm kệ, giới thiệu hàng mới), mỗi tiêu chí có điểm tối đa 1–100. Dùng ở [[sales/dms-monitor]].
6. Thẻ Hàng trọng điểm: chọn mặt hàng ở ô tìm, bấm Lưu. Dùng cho chỉ tiêu "điểm mua hàng trọng điểm" và độ phủ từng mặt hàng ở [[sales/dms-kpi]].
7. Thẻ Tồn chuẩn: chọn Loại điểm bán, thêm mặt hàng ở ô tìm, nhập mức hàng cần có trên kệ (đơn vị tính chính), bấm Lưu. Khi ghé, nhân viên đếm hàng trên kệ, điện thoại gợi ý số đặt = tồn chuẩn − số đếm. Điểm bán cần mức khác thì khai ở [[sales/dms-outlets]].

# Phần mềm tự kiểm tra
- Khoảng cách cho phép 10–5.000 m; giờ làm đến phải sau giờ làm từ; TK tiền mặt phải là tài khoản 111x đang dùng.
- Khu vực cha không được là chính nó hoặc khu vực con của nó (không tạo vòng); mã khu vực, mã tuyến không trùng.
- Người phụ trách, nhân viên của tuyến phải là người dùng đang hoạt động được vào đơn vị.
- Lịch ghé chỉ gồm khách hàng đã là điểm bán; một điểm không lặp lại cùng thứ trong một tuyến.
- Khu vực, tuyến đã có điểm bán / lần ghé / đề xuất thì không xoá được — bỏ chọn Đang dùng.
- Ngưỡng lệch giá từ 0 đến 100%, tính theo cả hai chiều (thấp hơn và cao hơn giá quy định); mặt hàng chưa có giá quy định thì luôn phải duyệt.
- Lý do đã dùng thì không đổi được Dùng cho; thêm lý do mới và bỏ chọn Đang dùng ở lý do cũ.
- Tồn chuẩn chỉ khai cho hàng hoá, thành phẩm; mức của loại điểm bán lớn hơn 0, tối đa 300 mặt hàng.

# Lưu ý
! Vị trí chỉ lấy khi nhân viên bấm vào điểm, ra điểm hoặc đề nghị cập nhật vị trí, và chỉ trong giờ làm — không theo dõi liên tục. Vị trí là dữ liệu cá nhân theo pháp luật bảo vệ dữ liệu cá nhân: thông báo cho nhân viên mục đích lấy vị trí khi giao tài khoản và đặt số ngày giữ phù hợp.
- Đổi nhân viên của tuyến: lần ghé, đơn cũ giữ nguyên người làm; lịch sử giao tuyến xem trong hộp sửa tuyến.
- Tuần lẻ / chẵn theo số tuần trong năm (tuần bắt đầu thứ Hai); "tuần n của tháng" là lần thứ n của thứ đó trong tháng, lần thứ 5 không ghé theo lịch tháng.

# Liên quan
- [[sales/dms-outlets]] — điểm bán, duyệt đề xuất của nhân viên.
- [[sales/dms-visits]] — lần ghé, đơn hiện trường, giá đề nghị, tiền thu chờ nộp, đề nghị trả hàng.
- [[sales/dms-deliveries]] — phân người giao, xác nhận giao hàng.
- [[sales/dms-monitor]], [[sales/dms-kpi]], [[sales/dms-surveys]] — giám sát, chỉ số, khảo sát.
- [[sales/price-lists]], [[sales/promotions]] — giá và khuyến mại áp cho đơn đặt tại điểm bán.`;

g['sales/dms-deliveries'] = `# Màn này dùng để làm gì
Giao hàng cho điểm bán: phân phiếu giao hàng hoặc hoá đơn bán cho người giao; người giao xác nhận trên điện thoại số khách nhận, lý do giao thiếu, người nhận, ảnh; văn phòng xử lý phần khách không nhận.

# Trước khi bắt đầu
- Người giao có tài khoản với quyền "Giao hàng trên điện thoại" (khai ở [[sys/roles]], [[sys/users]]); mở /#/ban trên điện thoại. Tài khoản chỉ có quyền này thì chỉ thấy phần giao hàng.
- Lý do giao thiếu đã khai ở [[sales/dms-setup]] › thẻ Lý do, Dùng cho Giao thiếu. Muốn bắt buộc chụp ảnh thì chọn ở thẻ Tuỳ chọn.
- Quyền: xem bán hàng hiện trường để phân người giao (khu vực mình phụ trách); lập và ghi sổ chứng từ để nhập lại kho; thiết lập bán hàng hiện trường để huỷ xác nhận.

# Phân người giao
1. Thẻ Chờ phân người giao: phiếu giao hàng ([[sales/deliveries]]) chưa lập hoá đơn và hoá đơn bán kiêm xuất kho ([[sales/invoices]]) của điểm bán, đã ghi sổ. Chứng từ khách tự lấy thì để nguyên, không phải phân.
2. Đánh dấu các chứng từ (hoặc Chọn hết), bấm Giao cho…, chọn Người giao, Ngày giao, ghi chú, bấm Giao.
3. Đổi người giao: thẻ Đang giao, chọn dòng, bấm Bỏ giao, rồi phân lại.

# Người giao xác nhận trên điện thoại
1. Mục Giao hàng: danh sách phải giao, địa chỉ, nút Chỉ đường, Gọi.
2. Mở điểm giao: số Khách nhận điền sẵn bằng số giao, theo đơn vị tính trên chứng từ. Khách nhận thiếu thì sửa số (không nhận thì ghi 0) và chọn lý do.
3. Nhập tên người nhận, bấm Chụp ảnh (biên nhận có chữ ký, hàng hỏng), bấm Xác nhận đã giao. Mất mạng vẫn xác nhận được, điện thoại gửi khi có mạng.

# Xử lý phần khách không nhận
1. Thẻ Giao thiếu: các lần giao khách nhận thiếu chưa xử lý (chuông cũng báo). Chọn dòng, bấm Xem, xử lý.
2. Phiếu giao hàng: chọn Ngày nhập lại, với hàng theo serial thì đánh dấu serial mang về, bấm Nhập lại kho phần thiếu. Phần mềm lập và ghi sổ phiếu nhập kho (Nợ TK hàng tồn kho / Có 157) theo giá vốn của phiếu giao, về đúng kho, vị trí, lô. Sau đó lập hoá đơn theo số khách nhận như thường.
3. Hoá đơn bán: phần thiếu thành đề nghị trả hàng ở [[sales/dms-visits]] › Đề nghị trả hàng; lập phiếu hàng bán bị trả lại rồi gắn vào đề nghị.

# Phần mềm tự kiểm tra
- Phiếu giao đang chờ xác nhận thì chưa lập hoá đơn được. Đã xác nhận thì hoá đơn không vượt số khách nhận.
- Số khách nhận không quá số giao; thiếu thì phải có lý do; gửi lại khi mất mạng không ghi trùng.
- Phần nhập lại kho không tính là đã giao: đơn bán còn phải giao phần này. Tính lại giá xuất kho thì phiếu nhập lại theo giá vốn mới của phiếu giao.
- Chứng từ đã xác nhận giao: không sửa, bỏ ghi sổ, xoá được. Phiếu nhập lại chỉ bỏ bằng nút Huỷ nhập lại.
- Huỷ xác nhận: phải huỷ nhập lại trước; phiếu giao đã lập hoá đơn, đề nghị trả hàng đã gắn phiếu thì không huỷ được.
- Người phụ trách khu vực chỉ thấy điểm bán khu vực mình; người giao chỉ thấy việc giao cho mình.

# Lưu ý
! Hàng mất, vỡ trên đường không về kho: vẫn bấm Nhập lại kho phần thiếu để ra khỏi 157, rồi lập phiếu xuất kho ([[inventory/issues]]) ghi nhận thiệt hại hoặc bắt bồi thường theo quyết định của đơn vị.
- Ảnh giao hàng là chứng cứ giao nhận, không bị xoá theo số ngày giữ dữ liệu lần ghé. Người giao gửi thêm ảnh được trong một ngày sau khi xác nhận.
- Điện thoại không lấy vị trí khi giao hàng.

# Liên quan
- [[sales/deliveries]], [[sales/invoices]], [[sales/returns]], [[sales/dms-visits]], [[sales/dms-setup]].`;

g['sales/dms-outlets'] = `# Màn này dùng để làm gì
Danh sách điểm bán (khách hàng có thêm loại, kênh, khu vực, toạ độ, giờ mở cửa, ảnh mặt tiền) và duyệt đề xuất của nhân viên: điểm bán mới, đổi vị trí điểm bán.

# Trước khi bắt đầu
- Phân hệ Bán hàng hiện trường đã bật; khu vực, loại điểm bán đã khai ở [[sales/dms-setup]].
- Kênh lấy theo mã thống kê ([[gl/stat-codes]]).

# Thêm, sửa điểm bán
1. Thẻ Điểm bán: lọc theo khu vực, tuyến, tình trạng.
2. Bấm Thêm từ khách hàng: tìm khách hàng chưa là điểm bán, chọn loại, kênh, khu vực, toạ độ (để trống thì lần ghé đầu tiên lấy vị trí của nhân viên), giờ mở cửa. Bấm Lưu.
3. Chọn dòng, bấm Sửa để đổi các thông tin trên; Ngừng thì điểm không còn trong lịch ghé, không vào điểm được.
4. Cột Vị trí: bấm biểu tượng để xem trên bản đồ.
5. Cột Ảnh mặt tiền: bấm để xem ảnh; người có quyền thiết lập thêm, xoá ảnh (cũng có ở hộp Sửa).

# Tồn chuẩn riêng của điểm bán
1. Chọn dòng điểm bán, bấm Tồn chuẩn riêng. Cột Theo loại điểm bán là mức khai ở [[sales/dms-setup]].
2. Nhập cột Riêng điểm này: để trống thì dùng mức theo loại; nhập 0 thì điểm này không cần mặt hàng đó (không gợi ý). Thêm mặt hàng khác ở ô tìm. Bấm Lưu.

# Duyệt đề xuất
1. Thẻ Đề xuất chờ duyệt: chọn dòng, bấm Xem, duyệt.
2. Điểm bán mới: nhập Mã khách hàng (bắt buộc), sửa tên, địa chỉ, điện thoại… nếu cần, chọn khu vực, tuyến, thứ ghé, tần suất. Bấm Duyệt — phần mềm tạo khách hàng, điểm bán và thêm vào cuối lịch ghé của thứ đó; ảnh gửi kèm đề xuất thành ảnh mặt tiền của điểm bán.
3. Đổi vị trí: so vị trí đang có với vị trí đề nghị (bấm để mở bản đồ), bấm Duyệt để cập nhật toạ độ.
4. Không đồng ý: nhập lý do, bấm Từ chối. Nhân viên thấy kết quả ở mục Lịch sử trên điện thoại.

# Phần mềm tự kiểm tra
- Người phụ trách chỉ thấy, duyệt đề xuất của khu vực mình và các khu vực con; người có quyền thiết lập duyệt mọi khu vực.
- Cột Có thể trùng: khách hàng cùng số điện thoại / mã số thuế, hoặc điểm bán trong vòng 30 m — kiểm tra trước khi duyệt.
- Mã khách hàng không trùng; đề xuất đã xử lý không duyệt lại, không thêm ảnh.
- Vĩ độ, kinh độ nhập cả hai hoặc để trống cả hai.
- Mỗi điểm bán tối đa 30 ảnh mặt tiền; nhân viên đang ở điểm chụp bằng nút Chụp ảnh mặt tiền điểm bán trên điện thoại, và xem 6 ảnh gần nhất khi mở điểm bán. Ảnh này không tính là ảnh của lần ghé và không bị xoá theo số ngày giữ dữ liệu lần ghé.

# Liên quan
- [[sales/dms-setup]], [[sales/dms-visits]], [[sales/customers]].`;

g['sales/dms-visits'] = `# Màn này dùng để làm gì
Các lần ghé điểm bán của nhân viên (giờ vào / ra, vị trí, ảnh, hàng trên kệ, chụp trưng bày, đơn đặt hoặc hoá đơn bán trên xe, tiền thu, khảo sát, lý do không đặt), giá nhân viên đề nghị chờ duyệt, tiền nhân viên đã thu tại điểm bán chờ nộp thủ quỹ, và đề nghị trả hàng nhân viên ghi tại điểm bán hoặc sinh ra khi giao hoá đơn mà khách nhận thiếu.

# Trước khi bắt đầu
- Tuyến, lịch ghé đã khai ở [[sales/dms-setup]]; nhân viên dùng ứng dụng điện thoại /#/ban.
- Ghi sổ phiếu thu cần quyền ghi sổ chứng từ.

# Xem lần ghé
1. Thẻ Lần ghé: chọn khoảng ngày (tối đa 3 tháng), lọc nhân viên, tuyến. Dòng tóm tắt cho số lần ghé, số đơn (gồm đơn gửi nhà phân phối), doanh số.
2. Cột Ghi chú vị trí: ngoài lịch (ghé điểm không có trong lịch hôm đó), xa … m (vào điểm ngoài khoảng cách cho phép), ghi vị trí lần đầu, ngoài giờ làm, không có vị trí (điện thoại từ chối).
3. Chọn dòng, bấm Chi tiết: dòng đơn (giá, khuyến mại, hàng tặng), hàng trên kệ (số đếm, tồn chuẩn lúc đếm, số thiếu), câu trả lời khảo sát, đề nghị trả hàng, tiền thu, ảnh chụp tại điểm; bấm số đơn để mở [[sales/orders]]; đơn gửi nhà phân phối (số bắt đầu bằng NPP) mở [[sales/dms-npp]] của nhà phân phối đó.

# Giá đề nghị
1. Thẻ Giá đề nghị: các đơn nhân viên đặt với giá khác giá quy định, kèm lý do. Lệch quá ngưỡng ở [[sales/dms-setup]] thì đơn để nháp, tình trạng Chờ duyệt; trong ngưỡng thì đơn mở luôn, ghi lại ở tình trạng Trong ngưỡng.
2. Chọn dòng, bấm Xem, duyệt: xem giá quy định (đã trừ chiết khấu, khuyến mại), giá đề nghị, mức lệch, lý do và cả đơn.
3. Bấm Duyệt giá: đơn mở theo giá đề nghị, rồi qua hạn mức nợ và quy trình phê duyệt như đơn thường (còn bị chặn thì phần mềm báo lý do). Bấm Từ chối, huỷ đơn: phải nhập lý do, đơn bị huỷ. Nhân viên thấy kết quả khi mở điện thoại.

# Tiền thu chờ nộp
1. Thẻ Tiền thu chờ nộp: các khoản nhân viên thu, mỗi khoản một phiếu thu nháp (Nợ TK tiền mặt / Có 131 khách hàng). Dòng trên cùng cho số đang giữ của từng nhân viên.
2. Khi nhận tiền: chọn dòng, bấm Đã nhận tiền — ghi sổ phiếu thu. Muốn sửa phiếu (ngày, diễn giải) bấm Mở phiếu thu.
3. Đánh dấu Cả khoản đã ghi sổ để xem lại 30 ngày.

# Đề nghị trả hàng
1. Thẻ Đề nghị trả hàng: lọc Chờ xử lý / Đã lập phiếu / Từ chối. Cột Hàng trả ghi mặt hàng, số lượng, lô. Cột Nguồn: Lần ghé (nhân viên ghi tại điểm bán) hoặc Giao thiếu HĐ … (khách không nhận đủ khi giao hoá đơn, xem [[sales/dms-deliveries]]); ảnh là ảnh của lần ghé hoặc lần giao đó.
2. Chọn dòng, bấm Xem, xử lý: xem dòng hàng (lý do, giá bán gần nhất cho khách) và ảnh.
3. Nhận hàng trả: bấm Lập phiếu hàng bán bị trả lại… — màn [[sales/returns]] mở với khách hàng và dòng hàng điền sẵn; chọn hoá đơn gốc, kho nhập, kiểm giá rồi lưu. Quay lại hộp đề nghị, chọn phiếu ở ô Phiếu trả lại đã lập, bấm Gắn phiếu đã lập.
4. Không nhận: nhập lý do, bấm Từ chối. Nhân viên thấy kết quả ở mục Lịch sử trên điện thoại.

# Phần mềm tự kiểm tra
- Người phụ trách khu vực chỉ thấy lần ghé, tiền thu, ảnh của điểm bán / tuyến thuộc khu vực mình.
- Giá, khuyến mại của đơn đặt tại điểm bán tính như đơn ở văn phòng: theo kênh / khu vực / loại điểm bán, bỏ qua hàng không được khuyến mại, chương trình hết ngân sách thì không áp (điện thoại báo "Hết ngân sách").
- Chụp trưng bày (điểm bán đăng ký chương trình trưng bày) chấm ở [[sales/dms-display]].
- Nhân viên giữ xe bán hàng ([[sales/dms-vans]]) có thêm nút Bán trên xe: lập đơn và hoá đơn bán ngay từ hàng trên xe (cần có mạng); lần ghé hiện số đơn như đặt hàng, hoá đơn ở [[sales/invoices]].
- Đơn đặt tại điểm bán đi qua kiểm tra hạn mức nợ và quy trình duyệt như đơn lập ở văn phòng: bị chặn thì đơn lưu nháp, cột Đơn chờ xử lý ghi lý do; thuộc quy trình duyệt thì tự gửi duyệt.
- Điểm bán thuộc khu vực của nhà phân phối ([[sales/dms-distributors]]): đơn đặt tại điểm bán chuyển cho nhà phân phối giao (giá, khuyến mại tính như trên; không qua hạn mức nợ, quy trình duyệt, tồn kho của đơn vị), không lập đơn bán của đơn vị; điện thoại báo tên nhà phân phối. Điểm bán này không bán trên xe của đơn vị.
- Ghi sổ phiếu thu theo kỳ khoá sổ và quy trình duyệt phiếu thu như ở màn chứng từ.
- Đơn có giá chờ duyệt: không mở, không sửa, không lập phiếu giao hàng, hoá đơn được cho đến khi duyệt; huỷ đơn thì đề nghị giá huỷ theo.
- Gắn phiếu: phải là phiếu hàng bán bị trả lại của chính điểm bán, chưa gắn đề nghị khác. Phiếu đã gắn bị xoá thì đề nghị hiện "Phiếu đã bị xoá" và gắn lại được.

# Lưu ý
- Giá trên đơn do máy chủ tính theo bảng giá của khách và khuyến mại đang chạy; nhân viên không bỏ được khuyến mại trên điện thoại, muốn giá khác thì đề nghị kèm lý do (thẻ Giá đề nghị). Muốn sửa đơn thì sửa ở [[sales/orders]].
- Giá đề nghị là đơn giá cuối trước thuế: dòng đó không cộng thêm chiết khấu, khuyến mại, hàng tặng. Người đề nghị không tự duyệt giá của mình. Từ chối thì đơn bị huỷ, nhân viên đặt lại ở lần ghé khác.
- Ảnh và toạ độ lần ghé quá số ngày giữ (Thiết lập › Tuỳ chọn) được tác vụ nền xoá.

# Liên quan
- [[sales/dms-setup]], [[sales/dms-outlets]], [[sales/dms-deliveries]], [[sales/dms-monitor]], [[sales/dms-vans]], [[sales/dms-npp]], [[sales/orders]], [[sales/returns]], [[cash/receipts]].`;

g['sales/dms-monitor'] = `# Màn này dùng để làm gì
Giám sát bán hàng hiện trường trong ngày: bản đồ các điểm phải ghé của từng nhân viên (đã ghé, chưa ghé, ngoài tuyến, vào điểm xa điểm bán) và phiếu ghé cùng — giám sát đi cùng tuyến, chấm điểm nhân viên theo tiêu chí.

# Trước khi bắt đầu
- Tuyến, lịch ghé, tiêu chí ghé cùng đã khai ở [[sales/dms-setup]]; điểm bán có toạ độ ở [[sales/dms-outlets]] (điểm chưa có toạ độ không hiện trên bản đồ, được liệt kê riêng).
- Nền bản đồ: quản trị đặt địa chỉ máy chủ bản đồ (mẫu https://…/{z}/{x}/{y}.png) ở cấu hình máy chủ, khoá Dms:MapTiles, và dòng ghi nguồn bản đồ ở Dms:MapAttribution. Chưa đặt thì bản đồ có nền ô lưới, các điểm vẫn đúng vị trí tương đối.
- Cần quyền xem bán hàng hiện trường; người phụ trách khu vực chỉ thấy tuyến, nhân viên thuộc khu vực mình.

# Bản đồ trong ngày
1. Chọn Ngày (mặc định hôm nay), bấm Cập nhật để lấy số mới.
2. Bảng nhân viên: số điểm phải ghé, đã ghé, ngoài tuyến, vào điểm xa, số đơn, doanh số, giờ vào điểm đầu / ra điểm cuối, điểm đang ở.
3. Chọn một nhân viên (dòng hoặc ô Nhân viên) để chỉ xem điểm của người đó và đường đi theo giờ vào điểm.
4. Bấm vào điểm trên bản đồ để xem chi tiết lần ghé. Kéo để di chuyển, nút +/− để phóng to / thu nhỏ, nút vuông để vừa các điểm.

# Các ô / cột chính
- Màu điểm: xanh lá đã ghé, xám chưa ghé, xanh dương ngoài tuyến (ghé điểm không có trong lịch hôm đó), đỏ vào điểm xa hơn khoảng cách cho phép; chấm tím nhỏ là vị trí lúc vào điểm khi xa, nối với điểm bán bằng nét đứt.
- Số trên điểm là thứ tự đi theo lịch; dấu + là điểm ngoài tuyến.

# Ghé cùng, chấm điểm
1. Thẻ Ghé cùng, chấm điểm: chọn khoảng ngày.
2. Bấm Phiếu ghé cùng: chọn Nhân viên, Tuyến, Số điểm ghé cùng; nhập điểm từng tiêu chí (bỏ trống = không chấm tiêu chí đó) và Nhận xét, việc cần cải thiện. Bấm Lưu.
3. Chọn phiếu, bấm Sửa / Xoá (chỉ người chấm hoặc người thiết lập).

# Phần mềm tự kiểm tra
- Người phụ trách khu vực chỉ chấm nhân viên có tuyến thuộc khu vực mình; không tự chấm cho chính mình; ngày ghé cùng không sau hôm nay.
- Điểm từng tiêu chí từ 0 đến điểm tối đa của tiêu chí; phải chấm ít nhất một tiêu chí.

# Lưu ý
! Vị trí vào điểm chỉ lấy khi nhân viên bấm vào điểm trong giờ làm — bản đồ không theo dõi liên tục, không thay chấm công.
- Điểm phải ghé lấy theo lịch hiện tại của tuyến; tuyến đổi nhân viên thì theo lịch sử giao tuyến.
- Máy chủ bản đồ công cộng thường giới hạn số lượt dùng — đơn vị nên dùng máy chủ bản đồ riêng hoặc dịch vụ có hợp đồng, và ghi nguồn bản đồ đúng điều kiện của dịch vụ.

# Liên quan
- [[sales/dms-visits]] — chi tiết từng lần ghé, ảnh.
- [[sales/dms-kpi]] — chỉ số theo nhân viên / tuyến / khu vực / ngày.
- [[sales/dms-setup]] — tuyến, tiêu chí ghé cùng.`;

g['sales/dms-kpi'] = `# Màn này dùng để làm gì
Chỉ số bán hàng hiện trường theo nhân viên, tuyến, khu vực hoặc ngày; chỉ tiêu tháng của nhân viên (số điểm có mua, số điểm mua hàng trọng điểm, doanh số theo chỉ tiêu đang có); độ phủ từng mặt hàng trọng điểm.

# Trước khi bắt đầu
- Tuyến, lịch ghé đã khai ở [[sales/dms-setup]]; mặt hàng trọng điểm ở thẻ Hàng trọng điểm của màn đó.
- Chỉ tiêu doanh số giao ở [[crm/targets]] cho nhân viên bán hàng (kỳ tháng) — chính là NV bán hàng ghi trên tuyến.
- Giao chỉ tiêu số điểm cần quyền thiết lập bán hàng hiện trường.

# Chỉ số
1. Chọn Từ, Đến (tối đa 3 tháng) và cách xem: Theo nhân viên / tuyến / khu vực / ngày.
2. Dòng Cả kỳ tóm tắt toàn phạm vi; bảng cho từng nhóm. Xuất Excel bằng nút của bảng.

# Các ô / cột chính
- Phải ghé: số lượt điểm theo lịch (thứ, tần suất) trong kỳ; Đã ghé đúng lịch: chính nhân viên giữ tuyến hôm đó ghé điểm đó trong ngày.
- Lần ghé, Ngoài tuyến: mọi lần vào điểm, trong đó ghé điểm không có trong lịch hôm đó.
- Đơn thành công: lần ghé có đơn chưa huỷ; % có đơn = đơn thành công / lần ghé; Doanh số đơn: giá trị đơn quy đồng; Mặt hàng / đơn: số mặt hàng có giá trên đơn.
- Điểm bán, Điểm có mua, Độ phủ: điểm đang bán của nhóm (nhân viên: điểm các tuyến đang giữ; tuyến: điểm của tuyến; khu vực: điểm của khu vực; ngày: mọi điểm trong phạm vi), điểm có đơn bán (kể cả đơn lập ở văn phòng) trong kỳ, tỷ lệ.
- Điểm mua mới: điểm có đơn bán đầu tiên nằm trong kỳ.
- Vào điểm đầu / Ra điểm cuối (TB): trung bình theo ngày làm; Phút / điểm: thời gian trung bình tại điểm của lần ghé đã ra điểm.

# Chỉ tiêu tháng
1. Chọn Tháng, Năm. Mỗi dòng một nhân viên đang giữ tuyến.
2. Nhập CT điểm có mua, CT điểm mua hàng trọng điểm (để trống = không giao), bấm Lưu chỉ tiêu.
3. Cột CT doanh số, Doanh thu lấy từ chỉ tiêu tháng của NV bán hàng ghi trên tuyến ở [[crm/targets]] (doanh thu thuần hoá đơn đã ghi sổ). Bấm Chỉ tiêu doanh số… để mở màn đó.

# Độ phủ hàng trọng điểm
1. Chọn khoảng ngày, khu vực (tuỳ chọn).
2. Mỗi mặt hàng trọng điểm: số điểm có đơn mua mặt hàng, độ phủ trên tổng điểm đang bán, số lượng.

# Phần mềm tự kiểm tra
- Khoảng xem chỉ số tối đa 3 tháng, độ phủ tối đa một năm.
- Chỉ tiêu số điểm phải lớn hơn 0; người phụ trách khu vực chỉ thấy nhân viên, tuyến, điểm bán thuộc khu vực mình.

# Lưu ý
- Điểm phải ghé trong quá khứ tính theo lịch ghé hiện tại của tuyến (đổi lịch thì số cũ thay theo); người giữ tuyến từng ngày theo lịch sử giao tuyến.
- Giờ vào điểm đầu / ra điểm cuối chỉ để điều hành, không thay chấm công ở phần mềm nhân sự.

# Liên quan
- [[sales/dms-monitor]] — bản đồ trong ngày, ghé cùng.
- [[sales/dms-visits]] — chi tiết lần ghé.
- [[crm/targets]] — chỉ tiêu doanh số.`;

g['sales/dms-surveys'] = `# Màn này dùng để làm gì
Khảo sát tại điểm bán: khai mẫu câu hỏi (chọn một, chọn nhiều, số, giá, chữ, ảnh) gán cho loại điểm bán / khu vực; nhân viên trả lời trên điện thoại khi ghé điểm; xem kết quả và tổng hợp. Dùng để hỏi về điểm bán, trưng bày, giá và khuyến mại của hàng đối thủ.

# Trước khi bắt đầu
- Loại điểm bán, khu vực đã khai ở [[sales/dms-setup]].
- Thêm / sửa mẫu khảo sát cần quyền thiết lập bán hàng hiện trường; xem kết quả cần quyền xem.

# Thêm mẫu khảo sát
1. Thẻ Mẫu khảo sát, bấm Thêm khảo sát: nhập Mã, Tên, Từ ngày, Đến ngày.
2. Chọn Loại điểm bán và / hoặc Khu vực (khu vực con cũng áp) — để trống là mọi điểm bán.
3. Mỗi điểm bán trả lời một lần: bỏ chọn nếu muốn hỏi ở mọi lần ghé (vd theo dõi giá đối thủ hằng tuần).
4. Bấm Thêm câu hỏi: nhập câu hỏi, chọn Loại; câu Chọn một / Chọn nhiều nhập các lựa chọn, mỗi dòng một lựa chọn; đánh dấu Bắt buộc nếu cần. Dùng mũi tên để đổi thứ tự. Bấm Lưu.

# Kết quả
1. Thẻ Kết quả: chọn Khảo sát, khoảng ngày.
2. Phần trên tổng hợp từng câu: số lần chọn mỗi lựa chọn; trung bình / thấp / cao của câu số, giá.
3. Bảng dưới: mỗi lần trả lời một dòng, mỗi câu một cột; xuất Excel bằng nút của bảng. Ảnh xem ở chi tiết lần ghé ([[sales/dms-visits]]).

# Phần mềm tự kiểm tra
- Mã khảo sát không trùng; đến ngày không trước từ ngày, tối đa 2 năm; 1–50 câu hỏi; câu chọn cần 2–30 lựa chọn.
- Câu đã có trả lời không xoá, không đổi loại được; khảo sát đã có trả lời không xoá được — bỏ chọn Đang dùng.
- Trên điện thoại: câu bắt buộc phải trả lời; lựa chọn phải nằm trong danh sách; giá nhập theo đồng không lẻ; khảo sát một lần thì điểm đã trả lời không hiện lại.

# Lưu ý
- Câu loại Ảnh dùng ảnh nhân viên chụp ngay khi trả lời, lưu cùng ảnh lần ghé (theo số ngày giữ ảnh ở Thiết lập › Tuỳ chọn).
- Người phụ trách khu vực chỉ thấy kết quả của điểm bán thuộc khu vực mình.

# Liên quan
- [[sales/dms-visits]] — câu trả lời trong chi tiết lần ghé.
- [[sales/dms-setup]] — loại điểm bán, khu vực.`;

g['sales/dms-display'] = `# Màn này dùng để làm gì
Chương trình trưng bày tại điểm bán: khai các mức trưng bày (số mặt kệ, vị trí, hàng bắt buộc trên kệ, thưởng mỗi tháng), đăng ký điểm bán tham gia, nhân viên chụp trưng bày trên điện thoại khi ghé điểm, giám sát chấm đạt / không đạt, cuối tháng quyết toán thưởng — trừ vào hoá đơn bán kế tiếp của điểm bán hoặc tặng hàng.

# Trước khi bắt đầu
- Loại điểm bán, khu vực, tuyến đã khai ở [[sales/dms-setup]]; điểm bán ở [[sales/dms-outlets]].
- Khai chương trình, quyết toán thưởng cần quyền thiết lập bán hàng hiện trường; quyết toán trừ trên hoá đơn cần thêm quyền ghi sổ chứng từ, tặng hàng cần quyền sửa chứng từ.
- Đăng ký điểm bán, chấm trưng bày: người phụ trách khu vực (quyền xem bán hàng hiện trường) làm cho điểm bán thuộc khu vực mình.
- Cách thưởng (trừ trên hoá đơn hay tặng hàng) và TK ghi Nợ khoản thưởng do kế toán đơn vị chọn.

# Khai chương trình
1. Thẻ Chương trình, bấm Thêm chương trình: Mã, Tên, Từ ngày, Đến ngày (tối đa 3 năm).
2. Chọn Loại điểm bán và / hoặc Khu vực (gồm khu vực con) được tham gia — để trống là mọi điểm bán.
3. Số lần chấm đạt tối thiểu / tháng: tháng có ít nhất số lần đạt này thì điểm bán được thưởng.
4. Cách thưởng: Trừ vào hoá đơn bán kế tiếp (chọn TK ghi Nợ, vd TK chiết khấu thương mại) hoặc Tặng hàng.
5. Thêm mức (1–10 mức): tên mức, số mặt kệ, vị trí, thưởng / tháng (đồng, không lẻ) hoặc hàng tặng và số lượng; chọn hàng bắt buộc trên kệ (tối đa 50). Bấm Lưu.

# Đăng ký điểm bán
1. Thẻ Điểm bán đăng ký, bấm Đăng ký điểm bán: chọn Chương trình, Điểm bán, Mức, Từ ngày; Đến ngày trống = đến hết chương trình. Ghi chú số biên bản / thoả thuận với điểm bán.
2. Đổi mức: chọn dòng, bấm Kết thúc (ngày kết thúc), rồi đăng ký mức mới từ ngày hôm sau.
3. Xoá chỉ được khi đăng ký chưa có lần chụp.

# Chụp và chấm trưng bày
1. Trên điện thoại ([[sales/dms-visits]] — trang /ban), khi vào điểm đã đăng ký có nút Trưng bày: chụp ảnh, nhập số mặt kệ đang trưng bày, bỏ tích hàng bắt buộc không có trên kệ, bấm Ghi trưng bày. Mỗi lần ghé ghi một lần cho mỗi chương trình.
2. Thẻ Chấm trưng bày: lọc Chờ chấm, khoảng ngày; chọn dòng, bấm Xem ảnh, chấm (hoặc nhấp đúp) để xem ảnh của lần ghé, số mặt kệ so với yêu cầu, hàng thiếu.
3. Bấm Đạt hoặc Không đạt (bắt buộc ghi nhận xét). Nhân viên thấy kết quả lần trước trên điện thoại.

# Thưởng theo tháng
1. Thẻ Thưởng theo tháng: chọn Chương trình, Tháng, Năm (mặc định tháng trước). Mỗi điểm bán một dòng: số lần đạt, không đạt, chờ chấm, kết quả tháng.
2. Tích các điểm bán Đạt. Trừ trên hoá đơn: chọn hoá đơn bán của điểm bán (từ đầu tháng thưởng trở đi, đã ghi sổ, chưa lập hoá đơn điện tử) — cột cho biết giá trị còn trừ được.
3. Bấm Quyết toán thưởng đã chọn.
- Trừ trên hoá đơn: phần mềm lập chứng từ giảm giá hàng bán, ghi sổ, ngày bằng ngày hoá đơn, Nợ TK của chương trình, chia tiền thưởng theo giá trị từng dòng (theo thuế suất) của hoá đơn và gắn vào hoá đơn đó — khi lập hoá đơn điện tử của hoá đơn, dòng giảm trừ lên cùng hoá đơn.
- Tặng hàng: phần mềm lập đơn bán nháp có dòng hàng tặng giá 0; văn phòng giao hàng, lập hoá đơn theo hướng dẫn của kế toán.
- Điểm bán thuộc nhà phân phối: cột Hoá đơn được trừ ghi "Qua NPP …", không chọn hoá đơn. Quyết toán chỉ ghi nhận thưởng — nhà phân phối trả cho điểm bán, đơn vị trừ lại cho nhà phân phối ở [[sales/dms-distributors]] › Quyết toán hỗ trợ.
4. Huỷ quyết toán: bấm Huỷ quyết toán trên dòng — xoá chứng từ giảm giá; thưởng tặng hàng phải xoá / huỷ đơn bán trước; thưởng qua nhà phân phối đã vào bảng đối chiếu thì xoá / huỷ bảng đối chiếu trước.

# Phần mềm tự kiểm tra
- Mã chương trình không trùng; đến ngày không trước từ ngày; mức có thưởng lớn hơn 0 (tiền không lẻ) hoặc hàng tặng không phải dịch vụ.
- Mức đã có điểm bán đăng ký không bỏ được; đã quyết toán thì không đổi cách thưởng; đăng ký phải nằm trong thời gian chương trình.
- Điểm bán phải đang hoạt động, đúng loại điểm bán / khu vực của chương trình; không đăng ký trùng thời gian trong cùng chương trình.
- Điện thoại: phải chụp ảnh lần ghé trước khi ghi trưng bày; hàng thiếu phải là hàng bắt buộc của mức.
- Không chấm lần chụp của chính mình; tháng đã quyết toán thì không chấm lại được.
- Chỉ quyết toán sau khi tháng kết thúc, điểm bán đạt và chưa quyết toán; tiền thưởng không vượt giá trị còn trừ được theo từng thuế suất của hoá đơn.
- Chứng từ giảm giá do quyết toán lập không sửa / xoá ở màn chứng từ; hoá đơn đang được trừ thưởng không xoá, bỏ ghi sổ được — huỷ quyết toán trước.

# Lưu ý
! Chi thưởng trưng bày bằng tiền mặt / chuyển khoản riêng chưa làm — cần kế toán đơn vị xác nhận cách hạch toán và chứng từ.
- Kết thúc đăng ký không được trước ngày chụp cuối cùng và trước cuối tháng đã quyết toán.

# Liên quan
- [[sales/dms-visits]] — lần ghé, ảnh.
- [[sales/dms-setup]] — loại điểm bán, khu vực.
- [[sales/invoices]] — hoá đơn bán được trừ thưởng; [[sales/orders]] — đơn tặng hàng.`;

g['sales/dms-vans'] = `# Màn này dùng để làm gì
Bán hàng trên xe: mỗi xe là một kho riêng giao cho một nhân viên. Đầu ngày văn phòng xuất hàng lên xe, nhân viên ghé điểm bán và bán ngay từ hàng trên xe trên điện thoại (lập hoá đơn bán, phát hành hoá đơn điện tử nếu xe có ký hiệu), cuối ngày nhân viên đếm hàng còn trên xe và khai tiền mặt, văn phòng xác nhận quyết toán — hàng mang về nhập lại kho nguồn, lệch số thì lập biên bản kiểm kê.

# Trước khi bắt đầu
- Khai kho cho từng xe ở [[inventory/warehouses]] (kho xe không quản lý vị trí, không dùng quản lý kho theo việc). Kho nguồn cũng không quản lý vị trí.
- Nhân viên giữ xe có quyền bán hàng hiện trường trên điện thoại, được giao tuyến ở [[sales/dms-setup]].
- Muốn phát hành hoá đơn điện tử ngay khi bán: khai kết nối và ký hiệu hoá đơn ở [[sales/einvoice-series]], chọn ký hiệu cho xe.
- Thêm / sửa xe cần quyền thiết lập bán hàng hiện trường; xuất lên xe, xác nhận quyết toán cần quyền ghi sổ chứng từ.

# Khai xe
1. Thẻ Xe, bấm Thêm xe: Mã xe, Tên xe, Biển số.
2. Kho xe: kho riêng của xe. Kho nguồn: kho xuất hàng lên xe và nhận hàng trả về.
3. Nhân viên giữ xe (mỗi nhân viên giữ một xe đang dùng), Ký hiệu hoá đơn điện tử (để trống: văn phòng phát hành). Bấm Lưu.
4. Xe đã bán / quyết toán thì không đổi kho xe, không xoá được — bỏ Đang dùng.

# Xuất hàng lên xe
1. Thẻ Xuất lên xe: chọn Xe, Ngày. Bên phải là tồn trên xe.
2. Thêm dòng mặt hàng, số lượng; bấm Xuất lên xe (ghi sổ). Phần mềm lập phiếu chuyển kho từ kho nguồn sang kho xe và ghi sổ.
- Hàng theo lô xuất theo hạn dùng gần nhất trước, bỏ qua lô đã hết hạn; không đủ hàng thì báo thiếu.

# Bán trên điện thoại
1. Nhân viên vào điểm như thường ([[sales/dms-visits]]), bấm Bán trên xe, chọn hàng, Tính tiền để xem giá theo khách và khuyến mại, bấm Bán, lập hoá đơn.
2. Phần mềm lập đơn bán và hoá đơn bán từ đơn (ghi sổ, xuất kho xe, hàng theo lô xuất theo hạn dùng gần nhất trước), phát hành hoá đơn điện tử theo ký hiệu của xe. Điện thoại hiện số hoá đơn, số hoá đơn điện tử hoặc lỗi phát hành.
3. Khách trả tiền ngay: Thu tiền (số tiền điền sẵn bằng tổng hoá đơn) — phiếu thu nháp chờ nộp thủ quỹ.
- Bán trên xe cần có mạng. Mất mạng thì Đặt hàng (gửi khi có mạng, văn phòng giao).

# Quyết toán cuối ngày
1. Trên điện thoại, mục Xe: đếm từng mặt hàng còn trên xe (hết thì ghi 0), nhập tiền mặt đang giữ, bấm Nộp quyết toán cuối ngày. Nộp lại được tới khi văn phòng xác nhận.
2. Thẻ Quyết toán cuối ngày: lọc Chờ xác nhận; chọn dòng, bấm Mở quyết toán. Hộp thoại cho số sổ lúc nộp, số đếm, lệch, tồn hiện tại; hoá đơn bán và tiền thu trong ngày.
3. Cột Trả về kho mặc định bằng số đếm — giảm nếu để hàng lại trên xe cho ngày sau. Bấm Xác nhận quyết toán.
- Phần mềm lập phiếu chuyển kho từ kho xe về kho nguồn (ghi sổ). Số đếm khác sổ: lập biên bản kiểm kê nháp của kho xe ở [[inventory/stocktakes]] (số thực tế = đếm − trả về) để kế toán xử lý thừa / thiếu.
- Tiền mặt: thủ quỹ ghi sổ các phiếu thu nháp ở [[sales/dms-visits]] › Tiền thu chờ nộp; so tiền nhân viên khai với tiền đã thu trong hộp thoại.
4. Sai sót: mở quyết toán đã xác nhận, bấm Huỷ xác nhận — xoá phiếu chuyển trả về và biên bản kiểm kê nháp; quyết toán trở lại Chờ xác nhận.

# Phần mềm tự kiểm tra
- Kho xe, kho nguồn thuộc đơn vị, đang dùng, khác nhau, không quản lý vị trí, không phải kho gia công / đang đi đường; kho xe không dùng cho xe khác.
- Hàng theo serial không xuất lên xe, không bán trên xe.
- Điểm bán thuộc nhà phân phối ([[sales/dms-distributors]]) không bán trên xe — nhân viên đặt hàng để nhà phân phối giao.
- Bán trên xe đi qua giá, khuyến mại, ngân sách khuyến mại, hạn mức nợ như đơn đặt tại điểm bán: đơn bị giữ (vượt hạn mức, cần duyệt) hoặc hoá đơn thuộc quy trình phê duyệt thì không bán — nhân viên đặt hàng thay.
- Không bán quá tồn trên xe; mỗi lần ghé một đơn / hoá đơn; bấm gửi lại không lập trùng.
- Xe đã xác nhận quyết toán ngày hôm nay thì không bán tiếp; đang ở điểm bán thì không nộp quyết toán; phải đếm đủ mặt hàng đang có trên xe.
- Số trả về không âm, không vượt số đếm và tồn sổ hiện tại.
- Phiếu chuyển trả về do quyết toán lập không sửa / xoá ở màn chứng từ; biên bản kiểm kê đã xử lý thì không huỷ xác nhận được.

# Lưu ý
- Hoá đơn bán trên xe sửa / huỷ như hoá đơn bán ở văn phòng ([[sales/invoices]]); hoá đơn điện tử đã phát hành thì xử lý theo quy định hoá đơn điện tử.
- Thẻ Chứng từ, tồn trên xe: các phiếu xuất lên xe, trả về kho, hoá đơn bán trên xe trong khoảng ngày và trạng thái hoá đơn điện tử; nhấp đúp để mở chứng từ.

# Liên quan
- [[sales/dms-visits]] — lần ghé, tiền thu chờ nộp.
- [[inventory/transfers]] — phiếu chuyển kho; [[inventory/stocktakes]] — kiểm kê kho xe.
- [[sales/invoices]], [[sales/einvoices]].`;

g['sales/dms-distributors'] = `# Màn này dùng để làm gì
Khai các nhà phân phối độc lập: khách hàng mua hàng của đơn vị (hoá đơn bán của đơn vị) rồi giao cho điểm bán trong các khu vực mình phụ trách. Đơn nhân viên đặt tại điểm bán của nhà phân phối chuyển cho nhà phân phối giao. Thẻ Quyết toán hỗ trợ đối chiếu khuyến mại và thưởng trưng bày nhà phân phối đã trả cho điểm bán, trừ lại trên hoá đơn bán kế tiếp của đơn vị cho nhà phân phối.

# Trước khi bắt đầu
- Nhà phân phối là khách hàng ở danh mục đối tượng, không đồng thời là điểm bán ([[sales/dms-outlets]]).
- Khu vực bán hàng đã khai ở [[sales/dms-setup]].
- Người của nhà phân phối: tài khoản người dùng có quyền dms.npp, chỉ thấy dữ liệu nhà phân phối mình ở [[sales/dms-npp]].
- Thêm / sửa nhà phân phối, lập bảng đối chiếu cần quyền thiết lập bán hàng hiện trường; quyết toán, huỷ quyết toán cần thêm quyền ghi sổ chứng từ.

# Khai nhà phân phối
1. Thẻ Nhà phân phối, bấm Thêm nhà phân phối, chọn khách hàng.
2. Số ngày tồn an toàn (0–90) và Số ngày tính bán bình quân (7–180) — dùng cho gợi ý đặt hàng.
3. Khu vực phụ trách: chọn khu vực, bấm Thêm. Điểm bán thuộc nhà phân phối của khu vực gần nhất (chính khu vực của điểm bán, rồi khu vực cha…).
4. Người của nhà phân phối: chọn tài khoản, bấm Thêm. Bấm Lưu.
5. Nhà phân phối đã có đơn / nhận hàng / kiểm kê / quyết toán thì không xoá, không đổi khách hàng — bỏ Đang dùng. Bỏ Đang dùng thì đơn mới của điểm bán không gửi nhà phân phối này nữa.
6. Bấm Mở cổng nhà phân phối để xem đơn, tồn của nhà phân phối đang chọn.

# Quyết toán hỗ trợ
1. Thẻ Quyết toán hỗ trợ, bấm Lập bảng đối chiếu: chọn Nhà phân phối, Từ ngày, Đến ngày (phải trước hôm nay). Phần mềm gom các khoản chưa đối chiếu:
- Giảm giá khuyến mại trên đơn đã giao trong kỳ, tính theo số thực giao.
- Hàng tặng khuyến mại đã giao, tính theo giá bán của đơn vị cho nhà phân phối.
- Thưởng trưng bày của điểm bán đã quyết toán qua nhà phân phối ([[sales/dms-display]]), tháng thưởng kết thúc trong kỳ.
2. Nhấp đúp dòng để xem chi tiết từng khoản.
3. Chọn Hoá đơn bán cho nhà phân phối được trừ (từ ngày đầu kỳ, đã ghi sổ, chưa lập hoá đơn điện tử) và TK ghi Nợ, bấm Quyết toán (trừ trên hoá đơn).
- Phần mềm lập chứng từ giảm giá hàng bán, ghi sổ, ngày bằng ngày hoá đơn, chia theo thuế suất của hoá đơn, gắn vào hoá đơn đó — dòng giảm trừ lên cùng hoá đơn điện tử.
4. Sai sót: mở bảng đối chiếu, bấm Huỷ quyết toán (xoá chứng từ giảm giá), rồi Xoá nếu cần lập lại.

# Phần mềm tự kiểm tra
- Mỗi khách hàng là một nhà phân phối; mỗi khu vực một nhà phân phối; mỗi tài khoản thuộc một nhà phân phối, không gán quản trị hệ thống.
- Kỳ đối chiếu tối đa 1 năm; mỗi khoản chỉ vào một bảng đối chiếu; tổng bằng 0 thì không lập.
- Số trừ không vượt giá trị còn trừ được theo từng thuế suất của hoá đơn.
- Chứng từ giảm giá do quyết toán lập không sửa / xoá ở màn chứng từ; hoá đơn đang được trừ không xoá, bỏ ghi sổ được. Huỷ quyết toán bị chặn khi hoá đơn đã lập hoá đơn điện tử.
- Đơn có khuyến mại đã vào bảng đối chiếu thì nhà phân phối không huỷ giao được.

# Lưu ý
! Trả hỗ trợ cho nhà phân phối bằng tiền, hoặc nhà phân phối xuất hoá đơn dịch vụ thay cho trừ trên hoá đơn, chưa làm trên màn này — hỏi kế toán đơn vị, lập chứng từ ở màn tiền / mua hàng.
- Tồn và doanh số bán ra của nhà phân phối chỉ là số lượng để điều hành, không vào sổ sách của đơn vị.

# Liên quan
- [[sales/dms-npp]] — cổng nhà phân phối.
- [[sales/dms-display]] — thưởng trưng bày; [[sales/promotions]] — khuyến mại.
- [[sales/invoices]] — hoá đơn bán cho nhà phân phối.`;

g['sales/dms-npp'] = `# Màn này dùng để làm gì
Cổng làm việc của nhà phân phối: nhận đơn nhân viên đặt tại điểm bán, xác nhận, giao và ghi số hoá đơn của nhà phân phối; xác nhận nhận hàng theo hoá đơn của đơn vị; theo dõi tồn, kiểm kê; xem gợi ý và đặt hàng đơn vị. Người của nhà phân phối chỉ thấy nhà phân phối mình; văn phòng chọn nhà phân phối để xem.

# Trước khi bắt đầu
- Nhà phân phối, khu vực và người của nhà phân phối đã khai ở [[sales/dms-distributors]].
- Người của nhà phân phối cần quyền dms.npp. Người văn phòng xem được nhà phân phối trong khu vực mình phụ trách; thao tác thay nhà phân phối cần quyền thiết lập bán hàng hiện trường.

# Đơn của điểm bán
1. Thẻ Đơn của điểm bán: lọc Trạng thái (mặc định Chờ xác nhận), khoảng ngày. Nhấp đúp hoặc chọn dòng, bấm Mở đơn.
2. Bấm Xác nhận khi nhận đơn (không bắt buộc).
3. Sau khi giao: sửa SL giao nếu giao thiếu, nhập Ngày giao, Số hoá đơn của nhà phân phối (nếu có), bấm Đã giao — tồn nhà phân phối giảm theo số giao.
4. Không giao được: bấm Huỷ / từ chối, nhập lý do. Giao nhầm: mở đơn đã giao, bấm Huỷ giao — tồn được cộng lại.

# Nhận hàng
1. Thẻ Nhận hàng: hoá đơn bán, phiếu hàng bán bị trả lại của đơn vị cho nhà phân phối đã ghi sổ.
2. Khi hàng về kho: chọn dòng, nhập Ngày nhận, bấm Xác nhận nhận hàng — tồn tăng (phiếu trả lại: tồn giảm). Nhầm thì bấm Bỏ xác nhận.

# Tồn, kiểm kê
1. Thẻ Tồn, kiểm kê: tồn từng mặt hàng đến ngày chọn (đã nhận, đã giao điểm bán, lệch kiểm kê).
2. Bấm Kiểm kê, nhập Số đếm các mặt hàng đã đếm (để trống = không kiểm), bấm Ghi kiểm kê — chênh lệch với tồn sổ tới ngày kiểm được ghi vào tồn.
3. Chỉ xoá được lần kiểm kê sau cùng.

# Gợi ý đặt hàng
1. Thẻ Gợi ý đặt hàng: Gợi ý = bán bình quân ngày × số ngày tồn an toàn − tồn − hàng đang về (hoá đơn chưa xác nhận nhận, đơn bán của đơn vị chưa xuất hoá đơn). Cột Đủ bán (ngày) tô đỏ khi ít hơn số ngày tồn an toàn.
2. Sửa cột Đặt, chọn Ngày giao mong muốn, bấm Đặt hàng đơn vị — lập đơn đặt hàng bán nháp của đơn vị (giá theo bảng giá của nhà phân phối). Đơn vị kiểm tra ở [[sales/orders]] rồi giao, lập hoá đơn.

# Phần mềm tự kiểm tra
- Người của nhà phân phối không xem / thao tác được nhà phân phối khác.
- Số giao không âm, không vượt số đặt; giao 0 cả đơn thì huỷ đơn thay vì giao. Ngày giao không trước ngày đặt, không sau hôm nay.
- Mỗi chứng từ chỉ xác nhận nhận một lần; ngày nhận không trước ngày chứng từ. Chứng từ nhà phân phối đã xác nhận thì đơn vị không sửa / xoá / bỏ ghi sổ được — bỏ xác nhận trước.
- Đơn có khuyến mại đã vào bảng đối chiếu hỗ trợ thì không huỷ giao được.
- Nhà phân phối ngừng hoạt động thì không thao tác được.

# Lưu ý
- Hoá đơn cho điểm bán do nhà phân phối tự xuất trên hệ thống của mình; ghi số hoá đơn để đối chiếu. Tồn ở đây không vào sổ sách của đơn vị.

# Liên quan
- [[sales/dms-distributors]], [[sales/dms-visits]], [[sales/orders]], [[sales/invoices]].`;

g['sales/dms-npp-report'] = `# Màn này dùng để làm gì
So sánh hàng đơn vị bán vào nhà phân phối với hàng nhà phân phối bán ra cho điểm bán trong kỳ, kèm tồn của nhà phân phối và số ngày đủ bán — để phát hiện nhà phân phối ôm hàng, thiếu hàng, hoặc chưa xác nhận nhận hàng.

# Trước khi bắt đầu
- Nhà phân phối đã khai ở [[sales/dms-distributors]]; nhà phân phối xác nhận nhận hàng, giao đơn, kiểm kê ở [[sales/dms-npp]].
- Cần quyền xem bán hàng hiện trường. Người phụ trách khu vực chỉ thấy nhà phân phối của khu vực mình.

# Các bước thực hiện
1. Chọn Từ, Đến (tối đa 1 năm), Xem theo, và Nhà phân phối nếu chỉ xem một nhà phân phối.
2. Xem theo Nhà phân phối: bán vào, bán ra, tỷ lệ bán ra / bán vào, số đơn đã giao, số điểm mua, đơn chờ giao, đơn huỷ, hoá đơn chưa xác nhận nhận. Nhấp đúp một dòng để xem nhà phân phối đó theo mặt hàng.
3. Xem theo Mặt hàng: số lượng và giá trị bán vào; tồn đầu, nhận, trả đơn vị, bán ra, tặng, lệch kiểm kê, tồn cuối; bán ra bình quân ngày và số ngày đủ bán.
4. Xem theo Điểm bán: số đơn, giá trị bán ra, số mặt hàng, ngày giao gần nhất của từng điểm bán thuộc nhà phân phối.
5. Xuất Excel bằng nút trên lưới.

# Các ô / cột chính
- Bán vào: hoá đơn bán của đơn vị cho nhà phân phối trừ phiếu hàng bán bị trả lại và chứng từ giảm giá, đã ghi sổ, ngày chứng từ trong kỳ, giá trị chưa thuế. Số lượng bán vào không trừ chứng từ chỉ giảm giá.
- Bán ra: đơn của điểm bán nhà phân phối đã giao trong kỳ, theo số thực giao, sau giảm giá khuyến mại, chưa thuế. Hàng tặng chỉ tính số lượng.
- Nhận / trả đơn vị / tồn: theo các lần nhà phân phối xác nhận nhận hàng, giao đơn và kiểm kê — hoá đơn chưa xác nhận nhận thì chưa vào tồn.
- Đủ bán (ngày) = tồn cuối / (bán ra + tặng) bình quân ngày trong kỳ.

# Lưu ý
- Tồn và bán ra của nhà phân phối là số lượng để điều hành, không phải sổ sách của đơn vị; doanh thu của đơn vị xem ở báo cáo bán hàng.
- Đơn chờ giao là số hiện tại, không theo kỳ.

# Liên quan
- [[sales/dms-distributors]], [[sales/dms-npp]], [[sales/dms-kpi]].`;

export default g;
