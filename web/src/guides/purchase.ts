/** Hướng dẫn chuẩn — phân hệ Mua hàng (purchase/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['purchase/flow'] = `# Màn này dùng để làm gì
Sơ đồ quy trình của phân hệ Mua hàng: lên nhu cầu → hợp đồng / đơn mua hàng → hoá đơn mua (nhập kho, nhập từ tệp XML / Excel) → chi phí mua phân bổ vào giá kho, giảm giá → trả tiền. Bấm vào một ô để mở màn tương ứng; ô mờ là màn bạn chưa được cấp quyền.

# Các bước thực hiện
1. Lên nhu cầu: [[purchase/reorder]] (gợi ý theo tồn tối thiểu / tối đa), [[purchase/mrp]] (hoạch định nhu cầu vật tư). Bộ phận cần mua lập [[purchase/requests]]; xin báo giá nhà cung cấp ở [[purchase/supplier-quotes]], so sánh và chọn ngay trên màn đề nghị.
2. Hợp đồng, đơn mua hàng: [[purchase/contracts]], [[purchase/orders]]. Từ đơn mua bấm Lập hoá đơn mua.
3. Hoá đơn mua: [[purchase/invoices]] (nhập kho, thuế GTGT đầu vào, công nợ 331). Hàng về trước, hoá đơn về sau: [[purchase/invoice-receipts]]. Hoá đơn điện tử đầu vào: [[purchase/input-invoices]], [[purchase/xml-import]]; nhiều chứng từ từ Excel: [[purchase/excel-import]]. Trả hàng cho nhà cung cấp: [[purchase/returns]].
4. Chi phí mua, giảm giá: [[purchase/costs]] (vận chuyển, bốc xếp có hoá đơn riêng, phân bổ vào giá kho), [[purchase/cost-import]], [[purchase/allowances]] (nhà cung cấp giảm giá).
5. Trả tiền: [[ap/payment-proposal]], [[cash/payment-from-invoices]].

# Báo cáo, sổ sách
- [[purchase/charts]], [[purchase/register]], [[purchase/journal]], [[purchase/order-progress]], [[purchase/order-journey]], [[purchase/prices]].
- Công nợ: [[ap/balances]], [[ap/invoice-payments]].

# Danh mục, khai báo
- [[purchase/suppliers]], [[purchase/price-lists]], [[purchase/items]].

# Lưu ý
- Đối chiếu hoá đơn mua với đơn mua và chặn thanh toán khi lệch: bật ở [[sys/settings]].
- Kiểm soát ngân sách khi lập đề nghị mua, đơn mua: [[gl/budgets]].
- Quy trình công nợ phải trả: [[ap/flow]]. Quy trình kho: [[inventory/flow]].`;

g['purchase/requests'] = `# Màn này dùng để làm gì
Bộ phận cần hàng lập đề nghị mua hàng: mặt hàng, số lượng, giá dự kiến, ngày cần hàng. Từ đề nghị, phòng mua lập báo giá của từng nhà cung cấp, so sánh giá theo từng dòng rồi lập đơn mua. Đề nghị không hạch toán, không ảnh hưởng kho hay công nợ; khi đơn vị bật kiểm soát ngân sách, đề nghị đang chờ đặt mua được tính là khoản đã cam kết.

# Trước khi bắt đầu
- Người đề nghị là đối tượng được đánh dấu nhân viên: [[gl/employees]].
- Mặt hàng, giá mua: [[purchase/items]]; bảng giá mua: [[purchase/price-lists]].
- Vụ việc, khoản mục phí (nếu theo dõi ngân sách theo đó): [[gl/jobs]], [[gl/expense-items]].
- Quy trình phê duyệt đề nghị (nếu dùng): [[sys/approval-rules]].
- Quyền: lập / sửa chứng từ.

# Thêm đề nghị
1. Bấm Mới.
2. Chọn Người đề nghị (bắt buộc), Trạng thái (mặc định Chờ đặt mua), ghi Diễn giải.
3. Số đề nghị để trống thì tự cấp khi lưu. Ghi Ngày đề nghị, Ngày cần hàng.
4. Nhập từng dòng: Mặt hàng (giá dự kiến lấy theo bảng giá mua, không có thì giá mua của mặt hàng), Số lượng và đơn vị, Giá dự kiến, CK %, Thuế, Mã thống kê (nếu có khai), Vụ việc, Khoản mục phí, Ghi chú.
5. Xem dải ngân sách phía trên (nếu đơn vị bật kiểm soát): ngân sách kỳ, đã dùng, chứng từ này, còn lại / vượt.
6. Đính kèm tệp ở khung cuối; có quy trình duyệt thì bấm Gửi duyệt. Bấm Lưu.

# Kho nhận hàng
- Đơn vị có nhiều kho: ô Kho nhận ghi cho mọi dòng, cột Kho nhận đổi từng dòng; để trống được. Dịch vụ không có kho.
- Đơn mua lập từ đề nghị (So sánh báo giá hoặc từ báo giá NCC) lấy sẵn kho này.
- Hoạch định riêng một kho ở [[purchase/mrp]] tính đề nghị mua có ghi kho đó là nguồn sẽ về.
- Nút Phục vụ ai: phần chưa đặt mua của đề nghị đang chờ cho đơn bán, khách hàng nào.

# Hỏi giá nhà cung cấp
1. Chọn đề nghị đang Chờ đặt mua (đã duyệt xong nếu có quy trình duyệt), bấm Hỏi giá NCC.
2. Thêm nhà cung cấp, kiểm email từng nơi. Hàng nút "Từng bán các mặt hàng này" gợi ý nhanh. Để trống email khi bạn tự đưa bản in hoặc gửi kênh khác: phần mềm chỉ ghi nhận đã hỏi giá.
3. Nhập Hạn trả lời (bắt buộc), Điều khoản thanh toán, lời nhắn. Bấm Xem thư, PDF để kiểm trước.
4. Bấm Gửi yêu cầu. Mỗi nơi nhận một thư riêng; nơi nào lỗi thì hiện lý do và giữ lại để gửi tiếp.
5. Nhận được giá: mở lại hộp này, bấm Nhập giá ở đúng nhà cung cấp; báo giá mở ra đã có mặt hàng, chỉ nhập giá. Nơi nào không báo giá thì bấm Từ chối.
- PDF ghi mặt hàng, số lượng chưa đặt mua, ngày cần, nơi giao và Ghi chú của từng dòng. Không có giá dự kiến, diễn giải của đề nghị, tên nhà cung cấp khác.
- Tình trạng: Chưa trả lời, Quá hạn trả lời, Đã báo giá (có báo giá NCC không phải nháp), Từ chối. Tới hạn mà còn nơi chưa trả lời thì [[overview/todo]] nhắc.

# Lập báo giá, chọn nhà cung cấp
1. Chọn đề nghị, bấm Lập báo giá NCC: form báo giá mới chép phần chưa đặt mua của đề nghị; chọn nhà cung cấp, ghi giá chào, lưu. Lặp lại cho từng nhà cung cấp.
2. Bấm So sánh báo giá: mỗi dòng đề nghị một hàng, mỗi báo giá một cột — đơn giá VND sau chiết khấu, chưa thuế, theo đơn vị cơ bản; dấu sao là giá rẻ nhất trong các báo giá còn chọn được. Cột tên nhà cung cấp kèm xếp hạng đánh giá gần nhất.
3. Chọn Ngày đặt mua, chọn báo giá và SL đặt ở từng dòng (mặc định báo giá rẻ nhất, số còn chưa đặt), bấm Lập đơn mua: mỗi báo giá được chọn thành một đơn mua Đang thực hiện.

# In đề nghị
- Nút In mở PDF đề nghị mua hàng để ký giấy. Đề nghị là chứng từ nội bộ nên không có nút gửi thư.

# Các ô / cột chính
- Trạng thái: Nháp, Chờ đặt mua, Đã đặt mua đủ, Huỷ. Phần mềm tự chuyển Chờ đặt mua ↔ Đã đặt mua đủ theo số lượng trên các đơn mua chưa huỷ.
- Cột Đã hỏi giá (số nhà cung cấp đã gửi yêu cầu), Báo giá NCC (số báo giá), Đã đặt mua (%), Đơn mua; chi tiết dưới lưới: SL đề nghị, Đã đặt mua, Còn lại, Số báo giá NCC.
- Báo giá chọn được: đang Chờ chọn và còn hiệu lực đến ngày đặt mua.

# Phần mềm tự kiểm tra
- Người đề nghị phải là nhân viên; đề nghị lập bằng VND; ngày cần hàng không trước ngày đề nghị.
- Đề nghị đã có báo giá NCC / đơn mua: không sửa dòng hàng (chỉ ngày cần, diễn giải, trạng thái, kho nhận, mã thống kê, vụ việc, khoản mục phí), không xoá được — chuyển Huỷ. Đề nghị đã gửi yêu cầu báo giá cũng không xoá được.
- Có quy trình duyệt áp cho đề nghị: phải duyệt xong mới lập đơn mua theo đề nghị ([[overview/approvals]]).
- Vượt ngân sách khi đơn vị chọn chặn: không lưu được; người có quyền vượt ngân sách được hỏi lý do (ghi nhật ký).
- Mỗi báo giá chỉ lập được một đơn mua; báo giá hết hiệu lực, Không chọn hoặc đã lập đơn thì không chọn được.

# Lưu ý
! Lập đơn từ So sánh báo giá: dòng chọn cùng một báo giá gom vào một đơn; báo giá đã dùng chuyển Đã lập đơn mua, phần còn lại phải chọn báo giá khác. Đơn vượt ngân sách: người có quyền vượt ngân sách được hỏi lý do rồi lập tiếp.
- Lọc theo khoảng ngày và trạng thái; chuột phải dòng có Tệp đính kèm, So sánh báo giá.

# Liên quan
- [[purchase/supplier-quotes]], [[purchase/orders]], [[purchase/supplier-evaluation]], [[gl/budgets]].`;

g['purchase/supplier-quotes'] = `# Màn này dùng để làm gì
Ghi nhận báo giá (chào giá) của nhà cung cấp: mặt hàng, số lượng, đơn giá, chiết khấu, thuế, loại tiền, hạn hiệu lực, ngày giao. Báo giá lập theo đề nghị mua hàng để so sánh giá giữa các nhà cung cấp; báo giá được chọn chuyển thành đơn mua bằng một bấm. Báo giá không hạch toán, không ảnh hưởng kho hay công nợ.

# Trước khi bắt đầu
- Nhà cung cấp: [[purchase/suppliers]]. Mặt hàng: [[purchase/items]]; bảng giá mua: [[purchase/price-lists]].
- Đề nghị mua hàng (nếu mua theo đề nghị): [[purchase/requests]].
- Ngoại tệ: [[cash/currencies]].
- Quyền: lập / sửa chứng từ.

# Thêm báo giá
1. Cách thường dùng: ở [[purchase/requests]] chọn đề nghị, bấm Hỏi giá NCC rồi Nhập giá ở nhà cung cấp đã trả lời, hoặc bấm Lập báo giá NCC — form chép sẵn phần chưa đặt mua, tiêu đề có "theo đề nghị …". Hoặc bấm Mới để ghi báo giá không theo đề nghị.
2. Chọn Nhà cung cấp (bắt buộc); dải cảnh báo hiện nếu nhà cung cấp nằm trong danh sách có rủi ro về thuế.
3. Số báo giá để trống thì tự cấp. Ghi Ngày báo giá, Hiệu lực đến, Ngày giao dự kiến.
4. Báo giá ngoại tệ: chọn Loại tiền — tỷ giá tự lấy theo ngày báo giá, sửa tay được.
5. Ghi Đơn giá nhà cung cấp chào, CK %, Thuế cho từng dòng; Vụ việc, Khoản mục phí để trống thì nhận theo dòng đề nghị.
6. Đính kèm bản báo giá ở khung cuối, bấm Lưu.

# Lập đơn mua
1. Chọn báo giá, bấm Lập đơn mua hàng — form đơn mua chép nhà cung cấp, loại tiền, tỷ giá, dòng hàng và liên kết đề nghị.
2. Lưu đơn: báo giá chuyển Đã lập đơn mua, cột Đơn mua hiện số đơn.
- Muốn chọn từng dòng giữa nhiều nhà cung cấp: dùng So sánh báo giá ở [[purchase/requests]].

# Các ô / cột chính
- Trạng thái: Nháp, Chờ chọn, Đã lập đơn mua, Không chọn. Đổi nhanh ở ô trạng thái trên thanh công cụ.
- Hiệu lực đến: báo giá Chờ chọn đã quá hạn hiện chữ đỏ "(hết hạn)".
- Theo đề nghị: số đề nghị mua của báo giá.

# Phần mềm tự kiểm tra
- Phải chọn nhà cung cấp, ngày báo giá và mặt hàng cho mọi dòng; hạn hiệu lực không trước ngày báo giá; ngày giao không trước ngày báo giá.
- Dòng theo đề nghị phải đúng dòng và đúng mặt hàng của đề nghị đó; đề nghị đã huỷ không lập thêm báo giá.
- Lập đơn mua: báo giá Không chọn, đã hết hiệu lực vào ngày đặt, hoặc đã lập đơn thì không lập được; đơn phải cùng nhà cung cấp và cùng đề nghị với báo giá. Đề nghị thuộc quy trình duyệt phải duyệt xong.
- Báo giá đã lập đơn mua không xoá được; xoá đơn mua đó thì báo giá trở lại Chờ chọn.

# Lưu ý
- Giá so sánh quy về VND theo tỷ giá của báo giá, sau chiết khấu, chưa thuế GTGT.
- Lọc theo khoảng ngày, trạng thái; lưới xuất Excel được.

# Liên quan
- [[purchase/requests]], [[purchase/orders]], [[purchase/prices]], [[tax/risky-suppliers]].`;

g['purchase/contracts'] = `# Màn này dùng để làm gì
Theo dõi hợp đồng mua theo từng nhà cung cấp: giá trị hợp đồng (gồm thuế GTGT), thời hạn, điều khoản thanh toán; tình hình thực hiện lấy từ đơn mua, hoá đơn mua, hàng trả lại, chi phí mua và phiếu chi gắn hợp đồng — đã đặt hàng, đã nhận hoá đơn, đã trả, còn phải trả, tiền trả trước chưa trừ, giá trị còn lại. Màn này không tự hạch toán.

# Trước khi bắt đầu
- Nhà cung cấp đã có trong [[purchase/suppliers]] (đối tượng được đánh dấu là nhà cung cấp).
- Dự án, vụ việc (nếu theo dõi): [[gl/jobs]].
- Quyền: lập / sửa chứng từ để thêm, sửa, xoá hợp đồng và lập chứng từ từ hợp đồng.

# Thêm hợp đồng
1. Bấm Thêm hợp đồng.
2. Số hợp đồng: để trống thì phần mềm tự cấp. Ghi Ngày ký, chọn Nhà cung cấp, Nội dung hợp đồng (bắt buộc).
3. Ghi Giá trị hợp đồng (VND, gồm thuế GTGT), Ngày hiệu lực, Ngày hết hạn, Điều khoản thanh toán; chọn Dự án, vụ việc nếu cần.
4. Hợp đồng đang làm dở khi bắt đầu dùng phần mềm: tick Hợp đồng đã thực hiện một phần trước khi dùng phần mềm, ghi Đã nhận hoá đơn và Đã trả (gồm thuế, tính đến ngày bắt đầu dùng).
5. Bấm Lưu.

# Lập chứng từ từ hợp đồng
- Chọn hợp đồng Đang thực hiện rồi bấm Lập đơn mua hàng, Lập chứng từ mua (hoá đơn mua) hoặc Trả tiền — màn chứng từ mở sẵn nhà cung cấp và hợp đồng.
- Trả tiền: lập phiếu chi TK Có 1111, dòng Nợ 331, số tiền gợi ý = HĐ còn phải trả trừ Trả trước chưa trừ.
- Cũng có thể chọn hợp đồng ở ô Hợp đồng trên đơn mua, hoá đơn mua, trả lại hàng mua, chi phí mua, phiếu chi. Hoá đơn lập theo đơn mua thuộc hợp đồng tự thuộc hợp đồng đó.

# Các ô / cột chính
- Lọc trạng thái: Đang thực hiện, Đã thanh lý, Huỷ, Tất cả; Đến ngày: số liệu thực hiện tính đến ngày này, chỉ chứng từ đã ghi sổ.
- Đã đặt hàng: giá trị các đơn mua (chưa huỷ) gắn hợp đồng, quy VND.
- Đã nhận HĐ: số đã thực hiện trước khi dùng phần mềm cộng chứng từ đã ghi sổ (hàng trả lại ghi âm). HĐ còn phải trả, Đã trả: theo đối trừ công nợ của từng hoá đơn; hoá đơn trả tiền ngay thì còn nợ 0.
- Trả trước chưa trừ: phần phiếu chi gắn hợp đồng chưa trừ vào hoá đơn nào.
- Cảnh báo: Quá hạn, Sắp hết hạn (còn 30 ngày trở xuống), Vượt giá trị (đã nhận hoá đơn vượt giá trị hợp đồng).
- Phần dưới liệt kê đơn mua, chứng từ của hợp đồng đang chọn; nhấp đúp để mở.

# Phần mềm tự kiểm tra
- Bắt buộc nhà cung cấp (đã đánh dấu là nhà cung cấp), nội dung (tối đa 300 ký tự), ngày ký; số hợp đồng không trùng, tối đa 50 ký tự.
- Giá trị và số đã thực hiện không âm; Đã trả không lớn hơn Đã nhận hoá đơn; ngày hết hạn phải sau ngày hiệu lực / ngày ký.
- Hợp đồng đã có chứng từ / đơn hàng gắn: không đổi nhà cung cấp, không xoá được — chuyển trạng thái Huỷ hoặc Đã thanh lý.
- Chứng từ gắn hợp đồng phải cùng nhà cung cấp, đúng loại hợp đồng mua; hợp đồng đã thanh lý / huỷ không gắn thêm chứng từ mới.

# Lưu ý
! Tick ô "thực hiện một phần" chỉ để hiện hai ô số; bỏ tick không xoá số đã ghi — muốn bỏ thì xoá số ở hai ô trước khi bỏ tick.

# Liên quan
- [[purchase/orders]], [[purchase/invoices]], [[cash/payments]], [[ap/invoice-payments]].`;

g['purchase/orders'] = `# Màn này dùng để làm gì
Lập, theo dõi đơn mua hàng gửi nhà cung cấp: mặt hàng, số lượng, giá, ngày giao. Từ đơn lập hoá đơn mua cho phần chưa nhận; lưới cho biết tiến độ đã nhận hoá đơn. Đơn không hạch toán; hoá đơn mua lập từ đơn mới ghi kho, thuế, công nợ. Khi đơn vị bật kiểm soát ngân sách, đơn Đang thực hiện được tính là khoản đã cam kết.

# Trước khi bắt đầu
- Nhà cung cấp [[purchase/suppliers]], mặt hàng [[purchase/items]], bảng giá mua [[purchase/price-lists]].
- Hợp đồng mua (nếu có): [[purchase/contracts]]. Ngoại tệ: [[cash/currencies]].
- Quyền: lập / sửa chứng từ.

# Thêm đơn
1. Bấm Mới, hoặc lập từ [[purchase/supplier-quotes]] (Lập đơn mua hàng), So sánh báo giá ở [[purchase/requests]], [[purchase/contracts]], [[purchase/reorder]], [[purchase/mrp]].
2. Chọn Nhà cung cấp (bắt buộc) — dải cảnh báo hiện nếu nhà cung cấp nằm trong danh sách có rủi ro về thuế. Chọn Trạng thái, Hợp đồng; ghi Diễn giải.
3. Số đơn để trống thì tự cấp. Ghi Ngày đặt, Ngày giao dự kiến; đơn ngoại tệ chọn Loại tiền, Tỷ giá.
4. Nhập dòng: Mặt hàng (đơn giá theo bảng giá mua, không có thì giá mua của mặt hàng), Số lượng (và đơn vị quy đổi), Đơn giá, CK %, Thuế, Mã thống kê (nếu có khai), Vụ việc, Khoản mục phí, Ghi chú.
5. Đơn vị có nhiều kho: chọn Kho nhận ở đầu đơn để ghi cho mọi dòng, hoặc chọn riêng từng dòng ở cột Kho nhận. Để trống thì chọn khi lập hoá đơn mua.
6. Xem dải ngân sách (nếu đơn vị bật kiểm soát và đơn Đang thực hiện).
7. Có quy trình duyệt thì bấm Gửi duyệt ở khung phê duyệt. Bấm Lưu.

# Lập hoá đơn mua từ đơn
- Chọn đơn, bấm Lập hoá đơn mua: mở hoá đơn mua với phần chưa lập hoá đơn của từng dòng (trừ cả phần đã nằm trên chứng từ nháp); kho, giá, chiết khấu, thuế, loại tiền, hợp đồng, vụ việc, khoản mục phí theo đơn. Sửa số lượng theo hàng thực nhận rồi lưu ở [[purchase/invoices]].

# In, gửi qua thư
- In: mở PDF của đơn mua hàng, in theo loại tiền và đơn vị tính ghi trên dòng. Có kho nhận thì ghi nơi giao hàng là tên, địa chỉ kho.
- Gửi thư: kiểm địa chỉ (lấy từ email của nhà cung cấp, sửa được), thêm lời nhắn nếu cần, xem thư rồi bấm Gửi. Thư kèm PDF; cột Đã gửi thư ghi lần gửi gần nhất.
- Chỉ gửi được khi không còn nháp, chưa huỷ và đã duyệt xong (nếu có quy trình duyệt). Sửa lại sau khi gửi thì phải tự gửi lại.
- Nội dung thư sửa ở nút Mẫu thư trong hộp gửi (cần quyền quản trị). Máy chủ thư khai ở [[sys/mail]].

# Các ô / cột chính
- Trạng thái: Nháp, Đang thực hiện, Hoàn thành, Huỷ. Đơn Hoàn thành / Huỷ không lập hoá đơn từ nút trên thanh công cụ.
- Tự hoàn thành: đơn Đang thực hiện mà mọi dòng đã nhận đủ và lập hoá đơn đủ (chứng từ đã ghi sổ) tự chuyển Hoàn thành, cột Trạng thái ghi "Hoàn thành (tự)". Bỏ ghi sổ, xoá hoặc sửa chứng từ làm thiếu thì đơn tự mở lại Đang thực hiện. Đơn đổi trạng thái tay (kể cả đóng khi nhà cung cấp không giao phần còn lại) giữ nguyên, không tự đổi.
- Từ báo giá NCC, Theo đề nghị: chứng từ gốc của đơn.
- Đã nhận HĐ (%), Hoá đơn: tiến độ theo chứng từ mua đã ghi sổ và các chứng từ đã lập. Chi tiết dưới lưới: SL đặt, Đã lập HĐ (chỉ chứng từ đã ghi sổ), Còn lại, Trên HĐ nháp.
- Chứng từ mua nháp lập theo đơn chưa tính là đã nhận hoá đơn (hiện riêng ở cột Trên HĐ nháp); nhưng Lập hoá đơn mua không lấy lại phần đã nằm trên chứng từ nháp — mở chứng từ nháp để ghi sổ.

# Phần mềm tự kiểm tra
- Đơn đã huỷ: không lập hoá đơn mua theo đơn; chuyển đơn về Đang thực hiện trước.
- Phải chọn nhà cung cấp và mặt hàng cho mọi dòng; ngày giao không trước ngày đặt; tỷ giá lớn hơn 0, tối đa 4 số lẻ.
- Vụ việc, khoản mục phí phải thuộc đơn vị (khoản mục phí đang dùng). Hợp đồng phải cùng nhà cung cấp, đang thực hiện.
- Đơn đã lập hoá đơn (kể cả chứng từ nháp): chỉ sửa ngày giao, diễn giải, trạng thái, kho nhận, mã thống kê, vụ việc, khoản mục phí; không đổi dòng hàng, loại tiền, hợp đồng, đề nghị; không xoá được — chuyển Huỷ.
- Có quy trình phê duyệt áp cho đơn: phải duyệt xong mới lập hoá đơn mua; sửa làm tổng tiền vượt số đã duyệt thì phải gửi duyệt lại ([[overview/approvals]]).
- Ngân sách: ở chế độ chặn mà vượt thì không lưu / không đổi trạng thái được; người có quyền vượt ngân sách được hỏi lý do (ít nhất 10 ký tự, ghi nhật ký).
- Huỷ / mở lại đơn theo đề nghị: đề nghị tự tính lại Chờ đặt mua hay Đã đặt mua đủ.

# Lưu ý
- Nút Phục vụ ai: đơn này về muộn thì ảnh hưởng đơn bán, khách hàng nào, kể cả qua lệnh sản xuất. Gắn theo thứ tự ngày, hàng có trước phục vụ nhu cầu đến trước; phần mềm không giữ chỗ hàng cho đơn nào.
- Kho nhận giúp biết hàng sắp về kho nào: tính vào tồn tối thiểu theo kho, hoạch định nhu cầu theo kho. Đơn không ghi kho chỉ tính chung cả đơn vị.
! Hoá đơn lập từ đơn phải cùng loại tiền với đơn.
- Đơn vị bật đối chiếu ở [[sys/settings]]: hoá đơn mua có đơn giá hoặc số lượng luỹ kế vượt đơn quá dung sai bị chặn thanh toán.
- Đơn đã tới bước nào (duyệt, nhận hàng, kiểm tra chất lượng, hoá đơn, trả tiền): nút Hành trình — [[purchase/order-journey]].
- Tiến độ chi tiết: [[purchase/order-progress]].

# Liên quan
- [[purchase/invoices]], [[purchase/supplier-quotes]], [[purchase/requests]], [[purchase/contracts]].`;

g['purchase/invoices'] = `# Màn này dùng để làm gì
Lập hoá đơn mua hàng hoá, vật tư, dịch vụ: nhập kho theo giá mua (cộng chi phí mua phân bổ), ghi thuế GTGT đầu vào được khấu trừ và công nợ phải trả (hoặc tiền trả ngay). Dùng cả cho hàng nhập khẩu theo tờ khai hải quan và hàng về trước, hoá đơn về sau. Hoá đơn đã ghi sổ lên sổ cái, sổ kho, công nợ phải trả, bảng kê hoá đơn mua vào.

# Trước khi bắt đầu
- Nhà cung cấp [[purchase/suppliers]]; mặt hàng (loại, TK kho, TK chi phí của dịch vụ, thuế suất, giá mua) [[purchase/items]]; kho [[inventory/warehouses]]; bảng giá mua [[purchase/price-lists]].
- Ngoại tệ: [[cash/currencies]]. Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm hoá đơn
1. Bấm Mới, hoặc Lập hoá đơn mua từ [[purchase/orders]] (tiêu đề có nhãn "Từ đơn …"), Lập chứng từ mua từ [[purchase/contracts]].
2. Chọn Nhà cung cấp — tên, địa chỉ tự điền; ghi Người giao hàng, Diễn giải.
3. TK Có (phải trả / tiền): mặc định 331; chọn 111x / 112x nếu trả tiền ngay, 141 nếu mua bằng tiền tạm ứng.
4. Ghi Ký hiệu hoá đơn, Số hoá đơn, Ngày hoá đơn, Hạn thanh toán; chọn Hợp đồng, Lệnh bảo trì nếu có.
5. Số chứng từ để trống thì tự cấp; Ngày hạch toán mặc định bằng ngày chứng từ. Ngoại tệ: chọn Loại tiền, Tỷ giá.
6. Nhập dòng: Mặt hàng, Kho, Số lượng và đơn vị, Đơn giá, CK % hoặc Tiền CK, Thuế (trống = không chịu thuế), TK Nợ (trống = Tự động), Diễn giải, Vụ việc, Mã thống kê, Khoản mục phí. Hàng theo dõi hạn dùng: nhập Số lô, hạn dùng; theo dõi lô: số lô trống thì tự sinh. Hàng serial: bấm Serial. Kho có vị trí: chọn vị trí để hàng.
7. Chi phí mua trên cùng hoá đơn (vận chuyển, bốc xếp…): bấm Thêm chi phí, ghi Nội dung, TK Có, Đối tượng, Số tiền; chọn Phân bổ theo giá trị hàng hoặc theo số lượng.
8. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S) hoặc Ghi sổ và in.

# Các tình huống đặc biệt
- Hàng nhập khẩu (tờ khai hải quan): tick ô này, ghi Số tờ khai, Ngày tờ khai, Tỷ giá tính thuế (trống = tỷ giá chứng từ); bảng thuế khâu nhập khẩu tự tính, ghi tay khi tờ khai khác. Hoá đơn người bán không có thuế GTGT.
- Mã loại hình (khi bật phân hệ Hàng xuất khẩu, hải quan): mã trên tờ khai, ví dụ E31 nhập nguyên liệu sản xuất xuất khẩu, A12 nhập kinh doanh sản xuất. Nguyên liệu nhập theo E31 vào báo cáo quyết toán ở [[costing/customs-settlement]].
- Hàng về chưa có hoá đơn: tick để ghi kho, công nợ tiền hàng, chưa thuế; khi hoá đơn về ghi số hoá đơn và thuế ở [[purchase/invoice-receipts]]. Chỉ lập bằng VND.
- + TTĐB nguyên liệu (được khấu trừ): chỉ ghi khi mua của cơ sở sản xuất hàng chịu TTĐB — không hạch toán, dùng khấu trừ trên tờ khai TTĐB.

# Hạch toán phần mềm tự sinh
- Tiền hàng sau chiết khấu: Nợ TK Nợ của dòng / Có TK đầu chứng từ. TK Nợ trống: hàng tồn kho theo TK riêng của kho, không có thì TK kho của mặt hàng (vật tư 152, công cụ 153, thành phẩm 155, còn lại 1561); dịch vụ theo TK chi phí của mặt hàng.
- Thuế GTGT: Nợ 1331 / Có TK đầu chứng từ.
- Nhập khẩu: Nợ TK dòng / Có 3333 (thuế nhập khẩu), Có 3332 (TTĐB), Có 3338 (bảo vệ môi trường); thuế GTGT hàng nhập khẩu Nợ 1331 / Có 33312.
- Chi phí mua: Nợ TK kho của từng dòng / Có TK của chi phí (đối tượng riêng nếu chọn), chia cho dòng hàng tồn kho.

# Phần mềm tự kiểm tra
- Khoá sổ ([[gl/periods]]); ngày hạch toán không trước ngày bắt đầu sử dụng; tối đa 500 dòng, 50 dòng chi phí.
- Số lượng lớn hơn 0 (tối đa 3 số lẻ); đơn giá không âm (tối đa 2 số lẻ); chiết khấu 0–100%; mặt hàng đang dùng; dịch vụ chưa khai TK chi phí thì phải nhập TK ở dòng.
- Chi phí trên hoá đơn mua không ghi thuế GTGT (thuế của chi phí lập ở [[purchase/costs]]); số tiền VND không có số lẻ.
- Lập theo đơn mua: hoá đơn phải cùng loại tiền với đơn; đơn thuộc hợp đồng thì hoá đơn cùng hợp đồng đó; đơn thuộc quy trình duyệt phải duyệt xong.
- Đã nhận hoá đơn, có hàng trả lại / chi phí mua về sau theo dòng của hoá đơn, hoặc thuộc quyết toán chiết khấu thương mại: không sửa, bỏ ghi sổ, xoá được. Xoá / sửa làm kho âm thì bị chặn.

# Lưu ý
! Hoá đơn lệch đơn mua quá dung sai (bật ở [[sys/settings]]) hiện Bị chặn ở cột Thanh toán: không trả tiền, đối trừ được cho tới khi sửa hoá đơn hoặc người có quyền bấm Gỡ chặn thanh toán (ghi lý do). Sửa làm đổi chênh lệch thì phải gỡ chặn lại.
- Trả tiền: nút Trả tiền (phiếu chi tiền mặt) hoặc chuột phải → Lập giấy báo nợ (uỷ nhiệm chi), điền sẵn số còn phải trả (đã trừ các lần trả, đối trừ trước) — sửa nếu trả một phần. Hoá đơn ngoại tệ dùng TK 1112; đã trả một phần thì tự ghi số tiền. Hoá đơn đã trả đủ thì phần mềm báo, không mở phiếu.
- Lưu nháp chưa vào sổ và kho: thẻ Bút toán chỉ là bút toán dự kiến.

# Liên quan
- [[purchase/register]], [[purchase/journal]], [[tax/vat-in]], [[ap/ledger]], [[ap/invoice-payments]], [[purchase/costs]], [[purchase/returns]].`;

g['purchase/costs'] = `# Màn này dùng để làm gì
Ghi chi phí mua hàng có hoá đơn riêng về sau (vận chuyển, bốc xếp, bảo hiểm…) và cộng vào giá trị hàng đã nhập kho. Phần mềm phân bổ chi phí cho các dòng nhập kho được chọn: phần hàng còn tồn tăng giá trị kho, phần đã xuất trước ngày chứng từ vào thẳng giá vốn; thuế GTGT của chi phí ghi vào thuế đầu vào.

# Trước khi bắt đầu
- Hoá đơn mua / phiếu nhập kho của lô hàng đã ghi sổ: [[purchase/invoices]], [[inventory/receipts]].
- Nhà cung cấp dịch vụ (vận chuyển, bốc xếp…) có trong [[purchase/suppliers]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ. Nhiều chi phí từ Excel: [[purchase/cost-import]].

# Thêm chứng từ chi phí
1. Bấm Mới.
2. Chọn Nhà cung cấp dịch vụ, ghi Diễn giải. TK Có (phải trả / tiền): mặc định 331; chọn 111x / 112x nếu trả ngay, 141 nếu trả bằng tạm ứng.
3. Ghi Ký hiệu, Số, Ngày hoá đơn của chi phí; Hạn thanh toán, Hợp đồng nếu có.
4. Bấm Lấy từ hoá đơn mua, phiếu nhập kho: lọc khoảng ngày, tick các dòng hàng được cộng chi phí (không cần chọn nhà cung cấp trước), bấm Lấy … dòng. Mặt hàng, kho, số lượng lấy nguyên theo dòng nhập.
5. Ở khung Chi phí trên hoá đơn: bấm Thêm chi phí, ghi Nội dung chi phí, Số tiền, Thuế suất (mặc định 10%). Chọn Phân bổ: Theo giá trị hàng hoặc Theo số lượng.
6. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S) hoặc Ghi sổ và in. Cột Chi phí phân bổ tính khi lưu; dòng nhỏ "vào giá vốn …" là phần của hàng đã xuất.

# Hạch toán phần mềm tự sinh
- Nợ TK kho của dòng nhập / Có TK đầu chứng từ: phần chi phí của hàng còn tồn. Dòng hàng không có ô TK Nợ — luôn theo TK của dòng nhập gốc.
- Nợ TK giá vốn của mặt hàng (mặc định 632) / Có TK đầu chứng từ: phần chi phí của hàng đã xuất trước ngày hạch toán.
- Nợ 1331 / Có TK đầu chứng từ: thuế GTGT của chi phí, lên bảng kê mua vào.
- Theo giá trị: chia theo giá trị nhập của dòng nguồn; theo số lượng: chia theo số lượng.

# Phần mềm tự kiểm tra
- Mỗi dòng phải lấy từ dòng hàng của hoá đơn mua / phiếu nhập kho đã ghi sổ; không chọn một dòng hai lần; dịch vụ không cộng chi phí được.
- Ngày hạch toán chi phí không trước ngày nhập hàng của chứng từ nguồn.
- Phải có ít nhất một chi phí; số tiền lớn hơn 0 (VND không số lẻ); thuế suất 0, 5, 8 hoặc 10%; tối đa 50 dòng chi phí.
- Khoá sổ ([[gl/periods]]); có chứng từ khác đang dùng dòng của chứng từ này thì không sửa / xoá / bỏ ghi sổ được.

# Lưu ý
! Lưới màn này hiện cả chứng từ giảm giá hàng mua (cùng loại chứng từ); lập giảm giá ở [[purchase/allowances]].
- Chi phí ghi ngay trên hoá đơn mua (cùng lúc nhập hàng, không thuế riêng) dùng khung Chi phí mua ở [[purchase/invoices]].
- Chứng từ ngoại tệ: số tiền chi phí, thuế theo nguyên tệ, quy đổi VND theo tỷ giá chứng từ.
- Nút Trả tiền / chuột phải → Lập phiếu chi, Lập giấy báo nợ: điền sẵn số còn phải trả; hoá đơn ngoại tệ dùng TK 1112.

# Liên quan
- [[purchase/invoices]], [[inventory/stock-summary]], [[tax/vat-in]], [[ap/ledger]], [[purchase/flow]].`;

g['purchase/allowances'] = `# Màn này dùng để làm gì
Ghi giảm giá hàng mua theo hoá đơn điều chỉnh giảm của nhà cung cấp cho hàng đã nhập: giảm công nợ phải trả (hoặc nhận lại tiền), giảm thuế GTGT đầu vào; phần hàng còn tồn giảm giá trị kho, phần đã xuất trước ngày chứng từ giảm giá vốn. Không nhập / xuất kho, không đổi số lượng.

# Trước khi bắt đầu
- Hoá đơn mua / phiếu nhập kho của hàng được giảm giá đã ghi sổ: [[purchase/invoices]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm chứng từ giảm giá
1. Bấm Mới — ô Giảm giá hàng mua (nhà cung cấp giảm giá) đã tick sẵn.
2. Chọn Nhà cung cấp, ghi Diễn giải. TK đầu chứng từ: mặc định 331.
3. Ghi Ký hiệu, Số, Ngày hoá đơn điều chỉnh.
4. Bấm Lấy từ hoá đơn mua, phiếu nhập kho, tick các dòng hàng được giảm giá, bấm Lấy … dòng.
5. Ở khung Số tiền giảm giá trên hoá đơn điều chỉnh: bấm Thêm chi phí, ghi nội dung, Số tiền giảm (số dương, chưa thuế), Thuế suất như hoá đơn gốc. Chọn Phân bổ theo giá trị hàng hoặc theo số lượng.
6. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S) hoặc Ghi sổ và in. Cột Giảm giá phân bổ tính khi lưu.

# Hạch toán phần mềm tự sinh
- Nợ TK đầu chứng từ (331) / Có TK kho của dòng: phần giảm giá của hàng còn tồn.
- Nợ TK đầu chứng từ / Có TK giá vốn (mặc định 632): phần giảm giá của hàng đã xuất trước ngày hạch toán.
- Nợ TK đầu chứng từ / Có 1331: thuế GTGT giảm, kê âm trên bảng kê mua vào.

# Phần mềm tự kiểm tra
- Mỗi dòng phải lấy từ dòng hàng của hoá đơn mua / phiếu nhập kho đã ghi sổ; ngày hạch toán không trước ngày nhập hàng; dịch vụ không chọn được.
- Phải có ít nhất một dòng số tiền giảm lớn hơn 0; thuế suất 0, 5, 8 hoặc 10%.
- Khoá sổ ([[gl/periods]]).
- Chứng từ do quyết toán chiết khấu thương mại theo doanh số lập không sửa / xoá ở màn này — huỷ quyết toán ở [[purchase/rebates]].

# Lưu ý
! Hàng trả lại thật cho nhà cung cấp (xuất kho) lập ở [[purchase/returns]], không dùng màn này.
- Chiết khấu thương mại được hưởng theo doanh số cả kỳ: [[purchase/rebates]].
- Chứng từ giảm giá cũng hiện trong lưới [[purchase/costs]].

# Liên quan
- [[purchase/register]], [[tax/vat-in]], [[ap/ledger]], [[inventory/stock-summary]].`;

g['purchase/returns'] = `# Màn này dùng để làm gì
Ghi nhận hàng mua trả lại nhà cung cấp: xuất kho trả hàng, giảm công nợ phải trả (hoặc nhận lại tiền) và giảm thuế GTGT đầu vào. Nên lập theo dòng hoá đơn mua gốc để xuất kho đúng giá nhập thực tế của lô hàng đó.

# Trước khi bắt đầu
- Hoá đơn mua gốc đã ghi sổ: [[purchase/invoices]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm chứng từ trả lại
1. Bấm Mới. Chọn Nhà cung cấp (phải chọn trước khi lấy hoá đơn gốc).
2. Bấm Lấy từ hoá đơn mua: lọc theo khoảng ngày, tick các dòng, bấm Lấy … dòng — số lượng điền sẵn bằng số Còn trả, đơn giá, chiết khấu, thuế suất theo hoá đơn gốc; hoá đơn ngoại tệ thì lấy luôn loại tiền, tỷ giá gốc. Dòng mờ: hàng của lô đó đã xuất hết, không trả theo dòng gốc được.
3. Sửa Số lượng thực trả; kiểm tra Kho xuất (ô dưới hiện Tồn, chữ đỏ nếu thiếu).
4. TK Nợ (phải trả / tiền): mặc định 331; chọn 111x / 112x nếu nhận lại tiền ngay. Ghi Ký hiệu, Số, Ngày hoá đơn của chứng từ trả hàng.
5. Hàng theo dõi serial: bấm Serial để ghi serial trả lại. Kho có vị trí: chọn vị trí lấy hàng.
6. Nhà cung cấp sẽ giao hàng thay thế: tích Nhà cung cấp giao bù — số trả lại trừ vào Đã nhận / Đã lập HĐ của đơn mua, đơn mở lại phần còn phải nhận (đơn đã Hoàn thành, kể cả đóng tay, chuyển lại Đang thực hiện) để lập hoá đơn mua cho hàng giao bù từ [[purchase/orders]]. Không tích: đơn mua giữ nguyên.
7. Bấm Lưu nháp, Lưu và ghi sổ (Ctrl+S) hoặc Ghi sổ và in.

# Hạch toán phần mềm tự sinh
- Nợ TK đầu chứng từ / Có TK kho: tiền hàng sau chiết khấu.
- Nợ TK đầu chứng từ / Có 1331: thuế GTGT.
- Giá trị kho xuất trả tính theo giá nhập thực tế (lô đích danh, phần cuối của lô gốc với hàng nhập trước xuất trước, giá trị dòng hoá đơn gốc gồm chi phí mua phân bổ). Chênh lệch với tiền được giảm nợ ghi vào giá vốn: Nợ 632 / Có TK kho hoặc ngược lại.

# Phần mềm tự kiểm tra
- Dòng gốc phải là dòng hoá đơn mua đã ghi sổ, cùng nhà cung cấp, cùng mặt hàng; dịch vụ không trả lại được.
- Tổng trả lại theo một dòng hoá đơn không vượt số lượng trên hoá đơn ("vượt số lượng còn lại của …").
- Nhà cung cấp giao bù: các dòng phải lấy từ hoá đơn mua lập theo đơn mua chưa huỷ; dòng của hoá đơn không theo đơn vẫn trả được nhưng không mở lại đơn nào.
- Hàng nhập trước xuất trước trả theo dòng gốc: lô gốc phải còn đủ chưa xuất; tính giá theo từng kho thì phải xuất từ kho đã nhập.
- Kho không đủ hàng thì chặn ("Kho … không đủ hàng …"); hàng đích danh / theo dõi lô phải chỉ ra lô; hàng serial phải đủ serial khi ghi sổ.
- Khoá sổ, số lượng, đơn giá, chiết khấu như [[purchase/invoices]].

# Lưu ý
- Trả lại nguyên liệu nhập khẩu cho người bán nước ngoài (khi bật phân hệ Hàng xuất khẩu, hải quan): ghi Mã loại hình B13, Số tờ khai tái xuất. Trả lại hàng của tờ khai E31 vào chỉ tiêu tái xuất của [[costing/customs-settlement]].
! Hoá đơn mua gốc có hàng trả lại thì không sửa, xoá, bỏ ghi sổ được nữa — xoá chứng từ trả lại trước.
- Chỉ giảm giá, không trả hàng: lập ở [[purchase/allowances]].
- Đơn vị dùng tỷ giá ghi sổ: phần giảm công nợ ngoại tệ quy đổi theo tỷ giá ghi sổ của nhà cung cấp, chênh lệch tự thêm dòng 515 / 635.

# Liên quan
- [[purchase/register]], [[ap/ledger]], [[tax/vat-in]], [[inventory/stock-summary]].`;

g['purchase/input-invoices'] = `# Màn này dùng để làm gì
Hộp hoá đơn đầu vào: lưu tệp XML hoá đơn điện tử người bán gửi và đối chiếu từng hoá đơn với sổ sách theo mã số thuế người bán + ký hiệu + số hoá đơn. Màn cho biết hoá đơn nào chưa hạch toán, hạch toán lệch tiền / thuế, hạch toán trùng, còn hàng về chờ hoá đơn; từ đây lập hoá đơn mua hoặc nhận hoá đơn. Bản thân hộp không ghi sổ — chứng từ lập ra mới vào sổ cái, công nợ 331 và bảng kê hoá đơn mua vào.

# Trước khi bắt đầu
- Mã số thuế của đơn vị khai ở [[sys/companies]] — để phát hiện hoá đơn ghi MST người mua khác đơn vị.
- Nhà cung cấp có mã số thuế trong [[purchase/suppliers]] (lập hoá đơn mua từ XML tự tạo nhà cung cấp nếu chưa có).
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để tải tệp, bỏ qua, xoá; ghi sổ chứng từ để nhận hoá đơn.

# Tải hoá đơn vào hộp
1. Bấm Tải tệp XML (chọn nhiều tệp) hoặc kéo thả tệp .xml vào lưới.
2. Xem thông báo: số hoá đơn đã thêm, số đã có trong hộp, tệp lỗi kèm lý do.
3. Chọn khoảng ngày Từ … đến … (theo ngày hoá đơn) để xem.

Muốn tự động: bật agent Lấy hoá đơn ở [[ai/agents]] để phần mềm đọc hộp thư nhận hoá đơn theo lịch. Hoá đơn lấy từ hộp thư có Nguồn là Hộp thư; chuột phải để mở bản PDF đi kèm.

# Xử lý từng hoá đơn
1. Bấm các nút lọc phía trên lưới để xem theo tình trạng đối chiếu.
2. Chưa hạch toán: chọn dòng, bấm Lập hoá đơn mua — mở [[purchase/xml-import]] với đúng tệp của hoá đơn đó.
3. Có hàng chờ hoá đơn: bấm Nhận hoá đơn — mở [[purchase/invoice-receipts]] điền sẵn người bán, ký hiệu, số, ngày, thuế và chọn sẵn các hoá đơn mua chờ hoá đơn có tổng tiền hàng bằng hoá đơn (không tìm được thì báo để chọn tay).
4. Lệch tiền / thuế, Hạch toán trùng: nhấp đúp hoặc chuột phải → Mở … để mở chứng từ và sửa.
5. Hoá đơn không hạch toán (không phải của đơn vị, đã huỷ…): bấm Bỏ qua, ghi lý do. Bấm Khôi phục để đưa lại.
6. Bấm Xoá để bỏ hoá đơn khỏi hộp — chứng từ đã lập không bị ảnh hưởng.

# Các ô / cột chính
- Đối chiếu: Chưa hạch toán; Chờ mã hàng (đã đọc nhưng còn mã chưa có trong danh mục — bấm Mở hoá đơn chờ); Có hàng chờ hoá đơn (chưa hạch toán nhưng người bán còn hoá đơn mua "hàng về chưa có hoá đơn" đã ghi sổ); Lệch tiền / thuế; Hạch toán trùng (nhiều chứng từ cùng ghi hoá đơn); Đã hạch toán; Bỏ qua. Chỉ chứng từ đã ghi sổ mới tính là đã hạch toán; chứng từ nháp ghi số hoá đơn vẫn để Chưa hạch toán.
- Chứng từ được đối chiếu: hoá đơn mua, chi phí mua hàng, lần nhận hoá đơn và dòng thuế GTGT ghi tay trên chứng từ khác (phiếu chi, phiếu kế toán…) có cùng MST + ký hiệu + số.
- Chênh (tiền / thuế): số trên chứng từ trừ số trên hoá đơn, chỉ hiện khi có đúng một chứng từ.
- Rủi ro thuế: người bán thuộc [[tax/risky-suppliers]] và hoá đơn từ ngày thông báo trở đi.
- Ghi chú: phần mềm tự ghi khi MST người mua trên hoá đơn khác MST đơn vị hoặc hoá đơn không có mã của cơ quan thuế; kèm lý do bỏ qua.
- Thẻ Chứng từ chưa có hoá đơn: hoá đơn mua / chi phí mua đã ghi sổ, có số hoá đơn, trong kỳ, mà hộp chưa có tệp hoá đơn — để đòi người bán gửi tệp.

# Phần mềm tự kiểm tra
- Chỉ nhận tệp .xml (gói ZIP / PDF dùng [[purchase/xml-import]]), tối đa 500 tệp một lần, mỗi tệp tối đa 5 MB.
- Hoá đơn thiếu MST người bán hoặc số hoá đơn: tệp lỗi. Hoá đơn đã có trong hộp (cùng MST + ký hiệu + số): không thêm lại.
- Tiền hàng, thuế lệch nhau không quá 10 đồng vẫn tính là khớp; số ngoại tệ quy đổi VND theo tỷ giá ghi trên hoá đơn.
- Nhận hoá đơn: người bán phải có trong danh mục theo MST ("Chưa có nhà cung cấp mã số thuế …").

! Hoá đơn lập từ [[purchase/xml-import]] tự được lưu vào hộp; tệp tải ở đây chưa thành chứng từ cho đến khi bấm Lập hoá đơn mua hoặc Nhận hoá đơn.
! Bỏ qua chỉ đánh dấu trong hộp, không gửi gì cho người bán hay cơ quan thuế.

# Lưu ý
- Nút lịch sử trên thanh công cụ xem các lần tải của bạn; toàn đơn vị: [[sys/import-history]].
- Lưới xuất Excel được.

# Liên quan
- [[purchase/invoices]], [[purchase/costs]], [[tax/vat-in]], [[ap/ledger]].`;

g['purchase/xml-import'] = `# Màn này dùng để làm gì
Lập hoá đơn mua hàng từ tệp XML hoá đơn điện tử nhà cung cấp gửi — từng tệp, nhiều tệp hoặc cả gói nén. Phần mềm đọc người bán, ký hiệu, số, ngày, từng dòng hàng, thuế suất; nhận nhà cung cấp theo mã số thuế, ghép mặt hàng. Hoá đơn có mã hàng chưa có trong danh mục vẫn lưu được ở thẻ Chờ mã hàng; thêm mã xong thì hoá đơn tự cập nhật và lúc đó mới lập, ghi sổ được. Hoá đơn đủ mã thì lập hoá đơn mua: nhập kho / ghi chi phí, thuế GTGT đầu vào 1331, công nợ 331 hoặc tiền mặt. Tệp XML gốc và PDF đi kèm được đính kèm vào chứng từ.

# Trước khi bắt đầu
- Mã số thuế đơn vị ở [[sys/companies]] (để cảnh báo hoá đơn không phải của đơn vị).
- Kho nhập: [[inventory/warehouses]]. Mặt hàng: [[purchase/items]] (chưa có thì thêm ngay trên màn).
- Quyền: lập / sửa chứng từ; Ghi sổ ngay cần quyền ghi sổ chứng từ; nút Thêm mã cần quyền sửa danh mục.

# Các bước thực hiện
1. Trên thanh công cụ chọn Kho nhập, Thanh toán (Ghi công nợ (331) hoặc Tiền mặt (1111)), tick / bỏ Ghi sổ ngay.
2. Bấm Chọn tệp hoá đơn hoặc kéo thả vào trang: tệp XML, PDF, gói ZIP / RAR / 7z (nén lồng nhau, chia thư mục đều được).
3. Mỗi hoá đơn hiện một khung: người bán, MST, ký hiệu - số, ngày, tiền hàng, thuế, tổng; "Nhà cung cấp có sẵn: …" hoặc "Sẽ tạo nhà cung cấp mới".
4. Cột Mặt hàng trong phần mềm: kiểm tra dòng đã ghép (theo bảng ghép mã, theo mã hàng, theo tên hàng). Dòng nền vàng là mã chưa có trong danh mục — xử lý như mục Hoá đơn có mã hàng chưa có. Dòng ghép với mặt hàng có sẵn hạch toán theo TK khai ở mặt hàng đó.
5. Đơn vị tính trên hoá đơn khác đơn vị kho (thùng, kiện…): phần mềm quy đổi theo hệ số đã khai. Chưa khai thì nhập hệ số ở dòng "1 Thùng = … Chai" dưới mặt hàng; hai tên gọi của cùng một đơn vị thì nhập 1. Phần mềm nhớ cho lần sau.
6. Mặt hàng có sẵn theo dõi lô / hạn dùng: ghi Số lô, hạn dùng dưới mặt hàng. Mặt hàng theo dõi serial: bấm Serial … để dán hoặc tạo dãy serial.
7. Kho nhập có khai báo vị trí ([[inventory/bins]]): chọn Vị trí để hàng dưới mặt hàng (kể cả hàng hoá tạo mới). Mặt hàng đang có ở kho thì phần mềm điền sẵn vị trí chứa nhiều nhất còn chỗ.
8. Xem khung Đính kèm vào chứng từ; bấm tên tệp để xem, bấm X để bỏ. Tệp ở mục "tệp chưa gắn với hoá đơn" thì chọn Gắn vào hoá đơn…, không chọn thì tệp không được lưu.
9. Bấm Lập hoá đơn mua ở từng khung (tick Ghi sổ ngay thì ghi sổ luôn), hoặc Lập tất cả: hoá đơn đủ mã được lập, hoá đơn còn thiếu mã được lưu vào Chờ mã hàng. Khung đã lập hiện "Đã lập …" — bấm để mở hoá đơn mua.
10. Bấm Xoá danh sách để làm lượt mới (không xoá hoá đơn ở thẻ Chờ mã hàng).

# Hoá đơn có mã hàng chưa có
1. Dải vàng trên khung liệt kê các mã còn thiếu. Bấm Lưu chờ mã hàng: hoá đơn cùng tệp đính kèm, kho, thanh toán được lưu ở thẻ Chờ mã hàng — chưa có chứng từ, chưa vào sổ, kho, công nợ. Có thể xử lý thiếu mã ngay mà không cần lưu chờ.
2. Với từng dòng thiếu, chọn một cách: bấm Thêm mã để thêm mặt hàng vào danh mục (mã, tên, đơn vị tính, thuế suất, giá điền sẵn theo hoá đơn, sửa được); hoặc chọn mã có sẵn ở cột Mặt hàng trong phần mềm; hoặc chọn Tạo hàng hoá / Tạo dịch vụ ở cột Nếu chưa có mã để phần mềm tạo mặt hàng theo hoá đơn lúc lập (dịch vụ ghi TK chi phí, mặc định 6427). Tạo mới tất cả theo hoá đơn: áp cho mọi dòng thiếu của khung.
3. Thêm hoặc sửa mã, tên mặt hàng ở [[purchase/items]], nhập Excel danh mục cũng được: quay lại màn này là hoá đơn chờ đã cập nhật.
4. Khung hiện "Đã đủ mã hàng — lập được" thì bấm Lập hoá đơn mua, hoặc Lập các hoá đơn đủ mã cho tất cả. Phần mềm không tự ghi sổ thay người dùng.
5. Hoá đơn không cần nhập: bấm nút thùng rác trên khung (hoá đơn vẫn còn ở [[purchase/input-invoices]]).

# Bảng ghép mã
- Thẻ Bảng ghép mã ghi: tên hàng trên hoá đơn của người bán nào ứng với mặt hàng nào. Phần mềm tự thêm khi bạn thêm mã, chọn mã cho hoá đơn chờ, hoặc lập hoá đơn mua từ tệp.
- Ghép nhầm: chọn dòng, đổi mặt hàng ở ô phía trên, hoặc bấm Bỏ ghép. Hoá đơn chờ và lần đọc tệp sau theo mã mới; chứng từ đã lập không đổi.

# Hạch toán phần mềm tự sinh
- Hoá đơn mua lập theo ngày hoá đơn (ngày chứng từ = ngày hạch toán), số và ký hiệu theo hoá đơn, loại tiền và tỷ giá theo hoá đơn.
- Hàng hoá: Nợ TK kho (TK riêng của kho nếu có, không thì TK kho của mặt hàng) / Có 331 hoặc 1111. Dịch vụ: Nợ TK chi phí / Có 331 hoặc 1111.
- Thuế GTGT: Nợ 1331 / Có 331 hoặc 1111, theo thuế suất từng dòng.
- Đơn giá lấy theo hoá đơn; nếu số lượng × đơn giá − chiết khấu lệch thành tiền quá 1 đồng (do làm tròn của người bán) thì đơn giá tính lại từ thành tiền.

# Các ô / cột chính
- Nhà cung cấp: tìm theo MST người bán; chưa có thì tạo mới với mã = MST (trùng mã thì thêm đuôi giờ), tên, địa chỉ theo hoá đơn.
- Thứ tự ghép mặt hàng: mã chọn riêng cho dòng, bảng ghép mã của người bán, mã hàng trên hoá đơn, tên hàng (không phân biệt dấu, hoa thường). Nhiều mặt hàng trùng tên thì không tự chọn. Chỉ ghép mặt hàng đang dùng.
- Mặt hàng tạo mới theo hoá đơn: mã theo mã hàng trên hoá đơn nếu chưa dùng, không thì mã tự sinh bắt đầu bằng X; đơn vị tính theo hoá đơn (trống = Cái); thuế suất, giá mua theo dòng.
- PDF được ghép với XML khi cùng tên, có số hoá đơn trong tên, cùng thư mục, hoặc trong PDF có MST người bán + ký hiệu + số. Nhãn "theo nội dung" / "nhận dạng ảnh quét": nên soát lại đúng hoá đơn.

# Phần mềm tự kiểm tra
- Chỉ nhận ZIP, RAR, 7z, XML, PDF. XML tối đa 5 MB, PDF tối đa 10 MB; tệp nén lớn hơn 25 MB được gửi từng phần, cả gói tối đa 100 MB. Tệp trùng nội dung bị bỏ qua.
- Hoá đơn đã nhập (cùng MST người bán + ký hiệu + số đã có hoá đơn mua): dải đỏ "Hoá đơn này đã nhập: chứng từ …", không lập lại; Lập tất cả bỏ qua hoá đơn này.
- Còn dòng chưa có mã hàng: không lập, không gửi duyệt, không ghi sổ được ("Hoá đơn còn … dòng chưa có mã hàng").
- Hoá đơn đang ở danh sách chờ: đọc lại tệp thì báo, chỉ lập từ thẻ Chờ mã hàng.
- Hoá đơn chờ được nhắc ở Việc cần làm và ở kiểm tra trước khi khoá sổ của tháng ghi trên hoá đơn. Mỗi đơn vị tối đa 1.000 hoá đơn chờ.
- MST người mua khác MST đơn vị: dải đỏ cảnh báo — kiểm tra trước khi lập.
- Dòng hàng hoá phải có kho nhập ("… là hàng hoá — chọn kho nhập").
- Đơn vị tính khác đơn vị kho mà chưa có hệ số: không ghi sổ được; lập nháp thì có cảnh báo, sửa số lượng trước khi ghi sổ.
- Sau khi lập: tiền hàng / thuế trên chứng từ lệch hoá đơn thì hiện cảnh báo vàng — mở [[purchase/invoices]] sửa đơn giá hoặc dòng thuế.
- Tệp giữ tạm quá 1 ngày tự xoá (tệp của hoá đơn chờ mã hàng thì giữ đến khi lập hoặc xoá hoá đơn chờ); đơn vị giữ tạm tối đa 1 GB tệp chưa lập chứng từ; vượt số tệp đính kèm tối đa của một chứng từ hoặc hạn mức dung lượng thì tệp không được đính kèm (hoá đơn vẫn lập).
- Mặt hàng theo dõi hạn dùng phải ghi hạn dùng (kể cả lưu nháp); theo dõi lô mà để trống số lô thì tự sinh số lô.
- Ghi sổ ngay mà serial không đủ bằng số lượng: không lập; lưu nháp được, ghi serial sau trên hoá đơn.
- Kho bắt buộc ghi vị trí mà dòng hàng chưa có vị trí: không lập (kể cả lưu nháp). Vị trí có sức chứa mà số lượng vượt chỗ trống: hiện chữ đỏ; vị trí đặt chặn khi vượt thì ghi sổ ngay không lập được. Đổi kho nhập thì vị trí đã chọn bị bỏ.
- Hoá đơn thuộc quy trình phê duyệt ([[sys/approval-rules]]): quy trình bật tự gửi duyệt thì hoá đơn được lưu nháp và gửi duyệt luôn, khung hiện người duyệt; không bật thì báo lỗi và không lập gì — bỏ tick Ghi sổ ngay để lưu nháp rồi gửi duyệt trên chứng từ.
- Chứng từ lập ra qua đủ kiểm tra khác của hoá đơn mua: khoá sổ, trùng serial…

# Lưu ý
! Ghi sổ ngay bỏ tick thì hoá đơn mua lưu nháp, chưa vào sổ và kho.
- Hoá đơn lập ở đây tự lưu vào [[purchase/input-invoices]] để đối chiếu.
- Nút lịch sử trên thanh công cụ xem các lần nhập; toàn đơn vị: [[sys/import-history]].

# Liên quan
- [[purchase/invoices]], [[purchase/input-invoices]], [[tax/vat-in]], [[ap/ledger]].`;

g['purchase/excel-import'] = `# Màn này dùng để làm gì
Nhập hàng loạt từ Excel hoá đơn mua hàng, trả lại hàng mua (và cả hoá đơn bán, hàng bán trả lại, phiếu nhập / xuất / chuyển kho). Mỗi dòng Excel là một dòng hàng; phần mềm gộp thành chứng từ, tính thuế GTGT đầu vào, giá nhập kho, chi phí mua phân bổ, lô, hạn dùng như khi lập tay, cho xem trước rồi mới ghi. Màn này dùng chung với [[sales/excel-import]] và [[inventory/excel-import]].

# Trước khi bắt đầu
- Mặt hàng [[purchase/items]], kho [[inventory/warehouses]], nhà cung cấp [[purchase/suppliers]], vụ việc, mã thống kê ghi theo mã đã có.
- Hoá đơn ngoại tệ: tỷ giá trong [[cash/currencies]] hoặc ghi ở cột Tỷ giá.
- Quyền: lập / sửa chứng từ; Ghi sổ luôn cần quyền ghi sổ chứng từ.

# Các bước thực hiện
1. Bấm Tải tệp mẫu. Trang hướng dẫn trong tệp giải thích từng cột; cột bắt buộc tô màu.
2. Điền chứng từ: Loại chứng từ (MH hoá đơn mua, TM trả lại hàng mua; cũng ghi được chữ như "Hoá đơn mua"), Ngày chứng từ, Mã hàng, Số lượng là bắt buộc.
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
- Mã đối tượng: mã nhà cung cấp; bắt buộc trừ khi TK công nợ / thanh toán ghi 111x / 112x hoặc trả lại hàng có chứng từ gốc.
- TK công nợ / thanh toán: MH, TM trống = 331; ghi 1111 / 1121 nếu trả tiền ngay.
- Ký hiệu, Số, Ngày hoá đơn: ngày hoá đơn trống = ngày chứng từ.
- Đơn giá: bắt buộc với hoá đơn mua; trả lại hàng trống = đơn giá gốc. Thuế suất GTGT: 0, 5, 8, 10; trống = không chịu thuế.
- TK hàng / doanh thu: trống = theo mặt hàng (TK kho, dịch vụ theo TK chi phí).
- Chứng từ gốc (TM): số chứng từ hoặc số hoá đơn mua gốc — lấy giá nhập, đơn giá, thuế suất, kho, nhà cung cấp, loại tiền của chứng từ gốc.
- Lô xuất (TM): hàng theo dõi lô hoặc tính giá đích danh; trống = tự lấy lô hạn dùng sớm trước, rồi nhập trước còn ở kho, không lấy phần chờ kiểm tra chất lượng. Hạn dùng: hoá đơn mua của mặt hàng theo dõi hạn dùng (bắt buộc).
- Chi phí mua (VND), TK Có chi phí, Đối tượng chi phí, Phân bổ chi phí: dòng chi phí mua không có hoá đơn riêng của hoá đơn mua cùng số — bỏ trống mã hàng, số lượng, đơn giá; phân bổ vào giá kho theo giá trị (trống) hoặc số lượng. Chi phí theo loại tiền HĐ ghi x nếu số tiền chi phí tính theo ngoại tệ của hoá đơn.
- Serial, Vị trí: cho mặt hàng theo dõi serial, kho có vị trí.

# Hạch toán phần mềm tự sinh
- Hoá đơn mua: Nợ TK kho (dịch vụ: TK chi phí) / Có TK công nợ; Nợ 1331 / Có TK công nợ.
- Dòng chi phí mua: Nợ TK kho của các dòng hàng / Có TK Có chi phí, chia theo cách phân bổ.
- Trả lại hàng mua: Nợ TK công nợ / Có TK kho; Nợ TK công nợ / Có 1331. Giá trị kho xuất trả khác tiền được giảm nợ thì phần chênh vào TK giá vốn.

# Phần mềm tự kiểm tra
- Tệp tối đa 10 MB, tối đa 5.000 dòng, đủ cột bắt buộc, có dòng dữ liệu.
- Các dòng cùng chứng từ phải cùng ngày, đối tượng, TK công nợ, ký hiệu / số / ngày hoá đơn, loại tiền, tỷ giá, cách phân bổ chi phí.
- Số chứng từ đã có hoặc dài quá 30 ký tự: lỗi. Hoá đơn mua trùng ký hiệu + số của cùng nhà cung cấp với hoá đơn đã có: lỗi "đã nhập ở chứng từ …".
- Chi phí mua chỉ ghi trên MH, cần ít nhất một dòng hàng, cần TK Có chi phí (tài khoản chi tiết đang dùng); chi phí VND không có số lẻ. Chi phí có hoá đơn riêng nhập ở [[purchase/cost-import]].
- Mã hàng, kho, đối tượng, vụ việc, mã thống kê, vị trí không có: lỗi. Riêng mã hàng của hoá đơn mua, phiếu nhập kho: chờ thêm mã, không phải lỗi. Đơn vị nhiều kho thì phải ghi Mã kho.
- Số lượng trả lại không vượt số còn trả được trên chứng từ gốc; cùng loại tiền với chứng từ gốc.
- Cùng các kiểm tra như lập tay: khoá sổ, tồn kho khi ghi sổ, lô, serial.
- Chứng từ thuộc quy trình duyệt ([[sys/approval-rules]]) được báo ngay ở bước Kiểm tra. Khi tick Ghi sổ luôn: quy trình bật tự gửi duyệt thì chứng từ lưu nháp và gửi duyệt; không bật thì dòng báo lỗi — bỏ Ghi sổ luôn để nhập nháp rồi gửi duyệt.

# Lưu ý
! Chỉ cần một chứng từ lỗi là không ghi chứng từ nào; sửa hết lỗi rồi nhập lại cả tệp.
- Chứng từ chờ mã hàng được nhắc ở Việc cần làm và khi kiểm tra trước khoá sổ. Xoá khỏi danh sách chờ thì muốn lập phải nhập lại từ tệp.
- Lịch sử các lần nhập: nút lịch sử trên thanh công cụ hoặc [[sys/import-history]].

# Liên quan
- [[purchase/invoices]], [[purchase/returns]], [[purchase/costs]], [[inventory/receipts]], [[tax/vat-in]].`;

g['purchase/cost-import'] = `# Màn này dùng để làm gì
Nhập hàng loạt từ Excel chứng từ chi phí mua hàng — vận chuyển, bốc xếp, bảo hiểm, kiểm định… có hoá đơn riêng, về sau hoá đơn mua. Mỗi khoản chi phí được cộng vào giá trị của hoá đơn mua / phiếu nhập kho đã ghi sổ: phần hàng còn tồn tăng giá trị kho, phần hàng đã xuất trước ngày chi phí vào thẳng giá vốn; thuế GTGT của chi phí ghi 1331. Kết quả giống lập tay ở [[purchase/costs]].

# Trước khi bắt đầu
- Hoá đơn mua / phiếu nhập kho được cộng chi phí phải đã ghi sổ: [[purchase/invoices]], [[inventory/receipts]].
- Nhà cung cấp dịch vụ (vận chuyển…): [[purchase/suppliers]]. Chi phí ngoại tệ: tỷ giá ở [[cash/currencies]].
- Quyền: lập / sửa chứng từ; Ghi sổ luôn cần quyền ghi sổ chứng từ.

# Các bước thực hiện
1. Bấm Tải tệp mẫu; trang hướng dẫn trong tệp giải thích từng cột. Xoá các dòng ví dụ trước khi nhập.
2. Điền mỗi khoản chi phí một dòng: Ngày chứng từ, Chứng từ nhập, Số tiền là bắt buộc.
3. Bấm Chọn tệp Excel…, tick hoặc bỏ Ghi sổ luôn.
4. Bấm Kiểm tra — phần mềm lưu thử đủ như lập tay rồi huỷ; cột Diễn giải ở kết quả cho biết chi phí được cộng vào bao nhiêu dòng nhập, của chứng từ nào, phân bổ theo gì.
5. Sửa tệp đến khi hết lỗi, bấm Nhập vào phần mềm.

# Các ô / cột chính
- Số chứng từ: các dòng cùng số gộp thành một chứng từ chi phí — các khoản cộng lại, phân bổ chung; trống = mỗi dòng một chứng từ, số tự cấp.
- Ngày chứng từ: ngày hạch toán chi phí, không trước ngày nhập hàng.
- Mã nhà cung cấp: người bán dịch vụ; trống được khi trả tiền ngay (TK 111x / 112x).
- Ký hiệu, Số, Ngày hoá đơn: hoá đơn chi phí; ngày hoá đơn trống = ngày chứng từ.
- TK công nợ / thanh toán: trống = 331; ghi 1111 / 1121 nếu trả ngay.
- Chứng từ nhập: số chứng từ hoặc số hoá đơn của hoá đơn mua / phiếu nhập kho đã ghi sổ; nhiều chứng từ cách nhau dấu phẩy.
- Mã hàng: chỉ cộng vào dòng của mặt hàng đó; trống = mọi dòng hàng tồn kho của chứng từ nhập.
- Số tiền: chưa thuế, theo loại tiền (VND không có số lẻ). Thuế suất GTGT: 0, 5, 8, 10; trống = không chịu thuế.
- Phân bổ theo: giá trị (mặc định) hoặc số lượng.
- Loại tiền, Tỷ giá: chi phí ngoại tệ; tỷ giá trống = tỷ giá trong danh mục tại ngày chứng từ. Công nợ theo nguyên tệ, giá trị phân bổ vào kho theo VND quy đổi.

# Hạch toán phần mềm tự sinh
- Phần hàng còn tồn: Nợ TK kho của dòng nhập / Có TK công nợ (331, 111x, 112x).
- Phần hàng đã xuất trước ngày chi phí: Nợ TK giá vốn của mặt hàng / Có TK công nợ.
- Thuế GTGT: Nợ 1331 / Có TK công nợ.

# Phần mềm tự kiểm tra
- Tệp tối đa 10 MB, 5.000 dòng, đủ cột bắt buộc ("Tệp thiếu cột …").
- Các dòng cùng số phải cùng ngày, nhà cung cấp, TK công nợ, hoá đơn chi phí, cách phân bổ, loại tiền, tỷ giá; tối đa 50 khoản một chứng từ.
- Thiếu mã nhà cung cấp mà không trả tiền ngay: lỗi.
- Số chứng từ đã có hoặc dài quá 30 ký tự; hoá đơn chi phí cùng nhà cung cấp + ký hiệu + số đã nhập: lỗi.
- Không thấy hoá đơn mua / phiếu nhập đã ghi sổ có hàng tồn kho theo số đã ghi; số hoá đơn khớp nhiều chứng từ (ghi số chứng từ thay cho số hoá đơn); chứng từ nhập không có mã hàng đã ghi: lỗi.
- Một chứng từ chi phí cộng vào tối đa 500 dòng nhập.
- Chưa có tỷ giá ngoại tệ đến ngày chứng từ: lỗi. Khoá sổ và các kiểm tra khác như lập tay.
- Chứng từ thuộc quy trình duyệt ([[sys/approval-rules]]) được báo ngay ở bước Kiểm tra. Khi tick Ghi sổ luôn: quy trình bật tự gửi duyệt thì chứng từ lưu nháp và gửi duyệt, các chứng từ khác vẫn ghi sổ; không bật thì dòng báo lỗi — bỏ Ghi sổ luôn để nhập nháp rồi gửi duyệt.

# Lưu ý
! Chỉ cần một chứng từ lỗi là không ghi chứng từ nào.
- Chi phí mua không có hoá đơn riêng (trả ngay cùng hoá đơn mua): ghi dòng chi phí trên tệp [[purchase/excel-import]].
- Lịch sử các lần nhập: nút lịch sử trên thanh công cụ hoặc [[sys/import-history]].

# Liên quan
- [[purchase/costs]], [[purchase/invoices]], [[inventory/stock-summary]], [[tax/vat-in]].`;

g['purchase/invoice-receipts'] = `# Màn này dùng để làm gì
Theo dõi hàng về trước, hoá đơn về sau. Hoá đơn mua đánh dấu "Hàng về chưa có hoá đơn" đã ghi sổ tiền hàng (nhập kho, Có 331) nhưng chưa ghi thuế. Khi người bán gửi hoá đơn, nhận hoá đơn ở đây: phần mềm lập chứng từ thuế Nợ 1331 / Có 331, gắn ký hiệu, số, ngày hoá đơn vào các hoá đơn mua và đưa lên bảng kê hoá đơn mua vào kỳ của ngày nhận.

# Trước khi bắt đầu
- Hoá đơn mua đã ghi sổ, tích "Hàng về chưa có hoá đơn": [[purchase/invoices]].
- Gửi thư đề nghị hoá đơn: cấu hình thư ở [[sys/mail]], email của nhà cung cấp ở [[purchase/suppliers]].
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để nhận hoá đơn, xoá lần nhận; lập / sửa chứng từ để gửi thư.

# Nhận hoá đơn
1. Thẻ Chờ hoá đơn: chọn một hoá đơn mua (nếu muốn chọn sẵn), bấm Nhận hoá đơn.
2. Chọn Nhà cung cấp (chỉ hiện người bán có hàng chờ hoá đơn).
3. Ghi Ngày nhận (hạch toán thuế), Ký hiệu hoá đơn, Số hoá đơn, Ngày hoá đơn, Diễn giải (trống = "Nhận hoá đơn số … - tên nhà cung cấp").
4. Tích các hoá đơn mua thuộc hoá đơn này. Mỗi hoá đơn mua có dòng thuế suất mặc định theo mặt hàng; hoá đơn nhiều thuế suất bấm + để thêm dòng, X để bỏ.
5. Kiểm tra Tiền hàng, Thuế GTGT từng dòng theo đúng hoá đơn; sửa thuế nếu người bán làm tròn khác.
6. Bấm Nhận hoá đơn. Lần nhận chuyển sang thẻ Đã nhận.
- Từ [[purchase/input-invoices]], bấm Nhận hoá đơn ở hoá đơn "Có hàng chờ hoá đơn": hộp mở sẵn với số, ngày, thuế và hoá đơn mua khớp tiền.

# Đòi hoá đơn, sửa, xoá
- Gửi thư đề nghị hoá đơn: chọn hoá đơn mua của người bán, bấm nút, xem trước thư (liệt kê mọi lần nhận hàng chưa có hoá đơn), sửa Gửi tới, bấm Gửi thư. Bấm Mẫu thư để xem mẫu (cần quyền xem chứng từ); sửa mẫu cần quyền quản trị hệ thống.
- Thẻ Đã nhận: lọc Từ … đến …; chọn lần nhận, bấm Xoá lần nhận — xoá chứng từ thuế, các hoá đơn mua trở lại chờ hoá đơn. Muốn sửa hoá đơn mua đã nhận thì xoá lần nhận trước.

# Các ô / cột chính
- Chờ (ngày): số ngày từ ngày hoá đơn mua; thanh công cụ nhắc số hoá đơn chờ quá 30 ngày.
- Thuế dự kiến: thuế theo thuế suất của mặt hàng trên hoá đơn mua.
- Tiền hàng đã ghi: tiền hàng (sau chiết khấu) cộng chi phí mua của chính người bán trên hoá đơn mua.

# Hạch toán phần mềm tự sinh
- Chứng từ thuế: Nợ 1331 / Có 331 (TK công nợ của hoá đơn mua), mỗi hoá đơn mua × thuế suất có thuế một dòng, kèm ký hiệu, số, ngày hoá đơn, MST người bán — lên [[tax/vat-in]] kỳ của ngày nhận. Phần thuế được tính vào công nợ của đúng hoá đơn mua gốc (tuổi nợ, đối trừ).
- Hoá đơn không có tiền thuế (không chịu thuế, 0%): chỉ ghi nhận lần nhận, không lập chứng từ thuế.

# Phần mềm tự kiểm tra
- Phải có Số hoá đơn, Ngày hoá đơn; ký hiệu tối đa 20, số tối đa 30 ký tự; ngày hoá đơn không sau ngày nhận.
- Hoá đơn mua phải đang chờ (đã ghi sổ, chưa nhận), cùng người bán; ngày nhận không trước ngày hạch toán của hoá đơn mua.
- Mỗi thuế suất một dòng; thuế suất 0, 5, 8, 10 hoặc không chịu thuế; tiền là số nguyên, không âm; thuế suất 0 / không chịu thuế không có tiền thuế; thuế lệch nhiều (quá 1%, tối thiểu 10 đồng) so với thuế suất × tiền hàng: lỗi.
- Tổng tiền hàng các dòng phải bằng tiền hàng đã ghi của hoá đơn mua — giá trên hoá đơn khác thì sửa hoá đơn mua trước, hoặc ghi [[purchase/allowances]] sau.
- Hoá đơn (ký hiệu + số) của người bán này đã ghi ở hoá đơn mua, chi phí mua hoặc lần nhận khác: lỗi.
- Tháng của ngày nhận đã khoá sổ thì không nhận, không xoá được — [[gl/periods]].
- Gửi thư: nhà cung cấp phải có email hợp lệ hoặc nhập địa chỉ nhận.

# Lưu ý
! Thuế GTGT đầu vào chỉ được kê khai ở kỳ của ngày nhận hoá đơn; hàng về chưa có hoá đơn chưa có thuế đầu vào.
- Hoá đơn chờ lâu được nhắc ở [[overview/todo]].

# Liên quan
- [[purchase/invoices]], [[purchase/input-invoices]], [[tax/vat-in]], [[ap/ledger]].`;

g['purchase/items'] = `# Màn này dùng để làm gì
Danh mục hàng hoá, nguyên vật liệu, thành phẩm, công cụ dụng cụ và dịch vụ dùng khi mua: đơn vị tính, giá mua, thuế suất, nhà cung cấp thường mua, tài khoản kho / chi phí, theo dõi lô, hạn dùng, serial, kiểm tra chất lượng khi nhập, thông số đặt hàng. Tài khoản khai ở đây quyết định bút toán của hoá đơn mua, chi phí mua, trả lại hàng mua. Danh mục dùng chung với [[sales/items]], [[inventory/items]].

# Trước khi bắt đầu
- Nhóm hàng: [[inventory/item-groups]]. Nhà cung cấp: [[purchase/suppliers]]. Tài khoản chi tiết: [[gl/accounts]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm mặt hàng
1. Bấm Thêm.
2. Ghi Mã hàng, Tên hàng (bắt buộc); chọn Loại (Hàng hoá, Nguyên vật liệu, Thành phẩm, Công cụ dụng cụ, Dịch vụ).
3. Ghi Đơn vị tính (bắt buộc, mặc định Cái) — đơn vị cơ bản.
4. Chọn Nhóm hàng; ghi Giá mua; chọn Thuế suất GTGT.
5. Ghi Tồn tối thiểu, Tồn tối đa; chọn Nhà cung cấp thường mua.
6. Chọn Tính giá xuất kho (mặc định Bình quân); tick theo dõi hạn dùng theo lô, lô, số serial, Kiểm tra chất lượng khi nhập nếu cần.
7. Thông số đặt hàng: Cách cung ứng, Thời gian mua / sản xuất (ngày), SL đặt tối thiểu, Bội số đặt.
8. Chọn TK kho; với dịch vụ mua vào chọn TK chi phí.
9. Bấm Lưu (Ctrl+Enter).
- Sửa: chọn dòng, bấm Sửa hoặc nhấp đúp. Xoá: bấm Xoá. Lịch sử thay đổi: nút Lịch sử.
- Nhiều kho: bấm Tồn tối thiểu theo kho để khai mức riêng từng kho; mức đặt mua là số lớn hơn giữa mức chung và tổng các kho.
- Đơn vị mua khác đơn vị cơ bản (thùng, kiện…): chọn mặt hàng, bấm Đơn vị quy đổi, thêm đơn vị, hệ số, tick Mặc định mua.

# Các ô ảnh hưởng khi mua
- TK kho: trống thì theo loại — Nguyên vật liệu 152, Công cụ dụng cụ 153, Thành phẩm 155, còn lại 1561. Hoá đơn mua ghi Nợ TK này (kho có TK riêng thì theo kho).
- TK chi phí (dịch vụ mua vào): hoá đơn mua dịch vụ ghi Nợ TK này. Dịch vụ chưa khai TK chi phí thì phải ghi TK ở dòng hoá đơn, không thì báo lỗi.
- Giá mua: điền sẵn đơn giá khi chọn hàng trên hoá đơn mua, đơn mua hàng, bảng giá mua VND nếu không có bảng giá phù hợp ở [[purchase/price-lists]]; còn dùng khi chưa có giá vốn.
- Thuế suất GTGT: 0%, 5%, 8%, 10%; trống = không chịu thuế. Là thuế suất mặc định của dòng hàng và khi nhận hoá đơn về sau.
- Tồn tối thiểu, Tồn tối đa, Nhà cung cấp thường mua: dùng cho [[purchase/reorder]] (trống nhà cung cấp = lấy nhà cung cấp của lần mua gần nhất).
- Cách cung ứng, Thời gian mua, SL đặt tối thiểu, Bội số đặt: dùng cho [[purchase/mrp]].
- Kiểm tra chất lượng khi nhập: ghi sổ chứng từ nhập (loại chứng từ chọn ở [[sys/settings]]) sinh phiếu kiểm tra chất lượng; hàng chờ kiểm và không đạt bị khoá, không xuất được. Không áp dụng cho dịch vụ.
- Theo dõi lô / hạn dùng / serial: nhập mua phải ghi số lô, hạn dùng, đủ serial mới ghi sổ được.

# Phần mềm tự kiểm tra
- Mã hàng tối đa 40 ký tự, không trùng; Tên hàng tối đa 300; Đơn vị tính tối đa 30.
- Giá, tồn tối thiểu, tồn tối đa không âm; tồn tối đa (khác 0) không nhỏ hơn tồn tối thiểu.
- Thời gian mua / sản xuất 0–365 ngày; SL đặt tối thiểu, bội số đặt không âm, tối đa 3 số lẻ.
- Tài khoản phải là tài khoản chi tiết đang dùng; nhà cung cấp thường mua phải có vai trò nhà cung cấp.
- Mặt hàng đã có phát sinh kho: không bật / tắt theo dõi lô, không bật serial, không chuyển thành Dịch vụ.
- Mặt hàng đã dùng trên chứng từ thì không xoá được — bỏ tick Đang sử dụng.

# Lưu ý
- Hoá đơn mua từ tệp có mã hàng chưa khai nằm ở thẻ Chờ mã hàng của [[purchase/xml-import]]; thêm hoặc sửa mã ở đây thì hoá đơn chờ tự cập nhật.
- Nhập nhiều mặt hàng: [[sys/import]]. Lưới xuất Excel được.

# Liên quan
- [[purchase/price-lists]], [[purchase/prices]], [[purchase/invoices]], [[inventory/stock-summary]].`;

g['purchase/suppliers'] = `# Màn này dùng để làm gì
Danh mục nhà cung cấp: mã, tên, mã số thuế, địa chỉ, liên hệ, email, tài khoản ngân hàng, nhóm, hạn thanh toán. Nhà cung cấp là đối tượng trên đơn mua hàng, hoá đơn mua, chi phí mua, phiếu chi và để theo dõi công nợ phải trả (331). Danh mục đối tượng dùng chung: một đối tượng có thể vừa là nhà cung cấp vừa là khách hàng, nhân viên.

# Trước khi bắt đầu
- Nhóm (nếu phân nhóm): [[ap/partner-groups]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm nhà cung cấp
1. Bấm Thêm.
2. Ghi Mã (bắt buộc, vd NCC001) và Tên (bắt buộc).
3. Ghi Mã số thuế; người bán là cá nhân thì ghi Số CCCD / CMND.
4. Chọn Nhóm; ghi Địa chỉ, Điện thoại, Email, Người liên hệ.
5. Ghi Số tài khoản ngân hàng, Tại ngân hàng.
6. Ghi Hạn thanh toán (ngày) theo thoả thuận.
7. Kiểm tra vai trò: Là nhà cung cấp (tick sẵn), tick thêm Là khách hàng / Là nhân viên nếu có; Đang sử dụng.
8. Đính kèm hợp đồng, giấy tờ ở khung tệp đính kèm. Bấm Lưu (Ctrl+Enter).

# Sửa, xoá
- Chọn dòng, bấm Sửa hoặc nhấp đúp; bấm Xoá để xoá; bấm Lịch sử để xem ai sửa gì, lúc nào.
- Chuột phải dòng: Sửa, Xoá, Tệp đính kèm…, Lịch sử thay đổi….

# Các ô / cột chính
- Mã số thuế: phần mềm nhận nhà cung cấp theo MST khi nhập hoá đơn XML, đối chiếu hộp hoá đơn đầu vào và kiểm danh sách người nộp thuế có rủi ro. Nhập hoá đơn XML của người bán chưa có trong danh mục thì phần mềm tự tạo nhà cung cấp (mã = MST).
- Email: địa chỉ mặc định gửi thư đề nghị hoá đơn ở [[purchase/invoice-receipts]].
- Hạn thanh toán (ngày): chứng từ công nợ không ghi hạn riêng thì hạn = ngày chứng từ + số ngày này — dùng cho tuổi nợ, đề xuất thanh toán theo hạn.
- Đang sử dụng: bỏ tick để ngưng dùng (dòng hiện mờ) thay cho xoá.
- Bỏ tick Là nhà cung cấp thì đối tượng không còn hiện ở danh mục này.

# Phần mềm tự kiểm tra
- Mã, Tên bắt buộc; Mã tối đa 30 ký tự, Tên tối đa 250; Mã số thuế, Số CCCD tối đa 20 ký tự.
- Mã không trùng mã đối tượng đã có (kể cả khách hàng, nhân viên).
- Phải chọn ít nhất một vai trò: khách hàng, nhà cung cấp hoặc nhân viên.
- Nhóm phải thuộc đơn vị đang làm việc.
- Nhà cung cấp đã dùng trên chứng từ, số dư… thì không xoá được — bỏ tick Đang sử dụng.

# Lưu ý
- Nhập nhiều nhà cung cấp: [[sys/import]], loại Khách hàng, nhà cung cấp, nhân viên.
- Danh mục này cũng mở ở [[ap/suppliers]]. Lưới lọc, xuất Excel được.

# Liên quan
- Công nợ: [[ap/balances]], [[ap/ledger]], [[ap/aging]], [[ap/payment-proposal]].
- [[purchase/price-lists]], [[purchase/supplier-evaluation]], [[tax/risky-suppliers]].`;

g['purchase/price-lists'] = `# Màn này dùng để làm gì
Khai báo bảng giá mua: giá riêng của một nhà cung cấp hoặc chung cho mọi nhà cung cấp, theo bậc số lượng, loại tiền, thời hạn hiệu lực, kèm % chiết khấu. Khi chọn hàng, đổi số lượng hoặc đổi nhà cung cấp trên đơn mua hàng, hoá đơn mua hàng, phần mềm tự điền đơn giá theo bảng giá phù hợp. Bảng giá không hạch toán.

# Trước khi bắt đầu
- Mặt hàng: [[purchase/items]]. Nhà cung cấp: [[purchase/suppliers]]. Loại tiền: [[cash/currencies]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm bảng giá
1. Bấm Mới.
2. Ghi Mã bảng giá, Tên bảng giá (bắt buộc).
3. Nhà cung cấp: chọn một nhà cung cấp để làm bảng giá riêng; để trống = Mọi nhà cung cấp.
4. Loại tiền: mặc định VND.
5. Hiệu lực từ ngày, Đến ngày: để trống = không giới hạn. Ghi chú nếu cần.
6. Nhập từng dòng: Mặt hàng, Từ số lượng, Đơn giá, CK %. Bảng giá VND: chọn mặt hàng thì Đơn giá tự lấy giá mua trên danh mục mặt hàng, sửa được.
7. Giá theo bậc số lượng: cùng mặt hàng nhập nhiều dòng với Từ số lượng khác nhau.
8. Bỏ tick Đang dùng nếu muốn tạm ngưng bảng giá. Bấm Lưu.

# Sửa, xoá
- Chọn bảng giá ở lưới trên; khung bên dưới hiện các dòng giá của bảng đó.
- Bấm Sửa (hoặc nhấp đúp) để sửa, Xoá để xoá. Bảng ngưng dùng hiện mờ.

# Phần mềm chọn giá thế nào
- Chỉ xét bảng giá mua Đang dùng, cùng loại tiền với chứng từ, còn hiệu lực tại ngày chứng từ, áp cho nhà cung cấp đó hoặc mọi nhà cung cấp.
- Bảng riêng của nhà cung cấp được ưu tiên trước bảng chung; trong đó lấy dòng có Từ số lượng cao nhất mà số lượng trên chứng từ đạt tới; còn trùng thì lấy bảng có ngày hiệu lực mới hơn.
- Chỉ áp cho dòng chưa sửa tay đơn giá; không có bảng phù hợp thì giữ giá đang có. Bảng giá theo đơn vị cơ bản — dòng dùng đơn vị quy đổi được nhân hệ số.

# Phần mềm tự kiểm tra
- Mã tối đa 30 ký tự, không trùng mã bảng giá đã có (kể cả bảng giá bán); Tên tối đa 200 ký tự.
- Bảng giá phải có ít nhất một mặt hàng, tối đa 5.000 dòng.
- Đơn giá không âm, tối đa 2 số lẻ; Từ số lượng không âm, tối đa 3 số lẻ; CK % từ 0 đến 100.
- Không được lặp cùng mặt hàng với cùng Từ số lượng. Đến ngày không trước Từ ngày.
- Đối tượng của bảng giá phải là nhà cung cấp; loại tiền phải có trong danh mục.

# Lưu ý
- Đơn giá trên chứng từ đã lập không tự đổi khi sửa bảng giá.
- So sánh giá thực tế các lần mua: [[purchase/prices]]. Lưới xuất Excel được.

# Liên quan
- [[purchase/orders]], [[purchase/invoices]], [[purchase/supplier-quotes]].
- Bảng giá bán: [[sales/price-lists]].`;

g['purchase/rebates'] = `# Màn này dùng để làm gì
Quản lý thoả thuận chiết khấu thương mại được hưởng từ nhà cung cấp theo doanh số / số lượng mua: bậc thang, kỳ quyết toán, phạm vi hàng. Cuối mỗi kỳ, phần mềm tính căn cứ từ hoá đơn mua đã ghi sổ, chia số chiết khấu cho từng dòng hoá đơn mua (bảng kê) và lập chứng từ giảm giá hàng mua: giảm công nợ phải trả, giảm giá trị kho phần hàng còn tồn, giảm giá vốn phần đã bán, giảm thuế GTGT đầu vào.

# Trước khi bắt đầu
- Nhà cung cấp đánh dấu Là nhà cung cấp ở [[purchase/suppliers]]; hợp đồng mua (nếu gắn) ở [[purchase/contracts]].
- Quyền: quyền lập thoả thuận chiết khấu để thêm, sửa, nhân bản; quyền duyệt / quyết toán chiết khấu để duyệt, đóng, quyết toán, huỷ quyết toán.

# Lập và duyệt thoả thuận
1. Thẻ Thoả thuận → Thêm thoả thuận. Nhập Số thoả thuận, Tên, Nhà cung cấp, Hợp đồng mua, Hiệu lực từ / Đến, Kỳ quyết toán (Tháng, Quý, Nửa năm, Năm, Cả thời hạn).
2. Chọn Căn cứ chọn bậc (Doanh số chưa thuế VND / Số lượng), Cách áp bậc, Mức chiết khấu; tích Trừ hàng trả lại, giảm giá trong kỳ nếu thoả thuận quy định.
3. Nhập Bậc chiết khấu (ngưỡng, mức); Phạm vi hàng theo mặt hàng / nhóm hàng (trống = mọi hàng tồn kho). Bấm Lưu — thoả thuận ở trạng thái Nháp.
4. Nhấp đúp thoả thuận → Duyệt. Nhân bản cho đối tượng khác tạo bản nháp số "số gốc-mã đối tượng".

# Quyết toán kỳ
1. Trong thoả thuận, bấm Xem / quyết toán ở kỳ đã đến hạn.
2. Xem căn cứ, bậc đạt, chiết khấu, thuế GTGT và bảng từng dòng hoá đơn mua; Excel bảng kê để đối chiếu với nhà cung cấp.
3. Chọn Cách quyết toán: Hoá đơn điều chỉnh giảm của nhà cung cấp kèm bảng kê, hoặc Nhà cung cấp trừ trên hoá đơn kỳ sau. Kỳ không đạt bậc: Chốt kỳ không có chiết khấu.
4. Nhập Ngày quyết toán và Ký hiệu, Số, Ngày hoá đơn NCC thể hiện khoản chiết khấu.
5. Bấm Quyết toán / Chốt kỳ. Xem lại ở thẻ Sổ quyết toán, nút Bảng kê.

# Hạch toán phần mềm tự sinh
- Mỗi thuế suất một chứng từ giảm giá hàng mua, chia đúng theo bảng kê từng dòng hoá đơn mua: Nợ 331 / Có TK kho của dòng hàng (phần còn tồn) và Có TK giá vốn (phần đã bán); Nợ 331 / Có 1331 phần thuế.
- Chứng từ mang ký hiệu, số, ngày hoá đơn NCC đã nhập.

# Các ô / cột chính
- Đạt bậc áp cho toàn bộ: căn cứ đạt ngưỡng nào thì áp mức bậc đó cho cả căn cứ. Luỹ tiến từng phần: mỗi khoảng áp mức của bậc đó.
- Mức: % doanh số; Tiền / đơn vị (chỉ với căn cứ số lượng); Tiền cố định (chỉ với cách áp cho toàn bộ).
- Căn cứ: dòng hoá đơn mua đã ghi sổ (chỉ hàng tồn kho) của nhà cung cấp trong kỳ, trong phạm vi hàng; trừ trả lại hàng mua, giảm giá hàng mua phát sinh trong kỳ nếu có tích.
- Thẻ Tiến độ kỳ đang chạy: căn cứ đến ngày xem, bậc đạt, còn thiếu đến bậc sau, chiết khấu ước tính.

# Phần mềm tự kiểm tra
- Thời hạn tối đa 10 năm; ngày hết hiệu lực sau ngày bắt đầu; mức tối đa 4 số lẻ.
- Đối tượng phải là nhà cung cấp; hợp đồng phải là hợp đồng mua của chính nhà cung cấp; phạm vi hàng không chứa dịch vụ, không trùng dòng, tối đa 500 dòng.
- Chỉ sửa / xoá thoả thuận Nháp; đã quyết toán thì không bỏ duyệt được.
- Thoả thuận chưa duyệt không quyết toán được; mỗi kỳ quyết toán một lần; kỳ đạt chiết khấu phải chọn cách quyết toán, kỳ chưa đạt chỉ chốt kỳ.
- Phải nhập Số hoá đơn NCC, Ngày hoá đơn NCC (ký hiệu tối đa 20, số hoá đơn tối đa 30 ký tự).
- Ngày quyết toán không trước ngày đầu kỳ, không trước hoá đơn cuối của bảng kê.
- Kỳ có hoá đơn mua ngoại tệ: không quyết toán tự động — lập chứng từ giảm giá tay ở [[purchase/allowances]].

# Lưu ý
! Huỷ quyết toán xoá các chứng từ giảm giá hàng mua đã lập (tháng phải chưa khoá sổ).
- Bên mua không có trích trước chiết khấu hằng tháng.

# Liên quan
- [[purchase/allowances]], [[purchase/invoices]], [[sales/rebates]], [[ap/ledger]].`;

g['purchase/reorder'] = `# Màn này dùng để làm gì
Liệt kê các mặt hàng có lượng khả dụng xuống dưới tồn tối thiểu, gợi ý số lượng cần đặt bù và lập đơn mua hàng hàng loạt — mỗi nhà cung cấp một đơn. Nhân viên mua hàng, thủ kho dùng để bổ sung tồn kho kịp thời. Kết quả là các đơn mua hàng trạng thái Đang thực hiện ở [[purchase/orders]]; màn này không ghi sổ kế toán.

# Trước khi bắt đầu
- Khai báo Tồn tối thiểu (bắt buộc để mặt hàng được xét), Tồn tối đa, Nhà cung cấp thường mua, Giá mua trên danh mục mặt hàng: [[purchase/items]].
- Chỉ xét mặt hàng đang dùng, không phải dịch vụ, có tồn tối thiểu lớn hơn 0 (khai chung hoặc theo kho).
- Có khai theo kho thì Tối thiểu, Tối đa là số lớn hơn giữa mức chung và tổng các kho.
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để lập đơn mua.

# Các bước thực hiện
1. Chọn nhóm hàng ở ô đầu thanh công cụ (mặc định Mọi nhóm hàng). Danh sách tự tải khi mở màn và khi đổi nhóm; bấm Tải lại để lấy số mới nhất.
2. Rà cột Khả dụng, Tối thiểu, Tối đa. Dòng có khả dụng âm được tô màu.
3. Tick các mặt hàng cần đặt (ô đầu bảng để chọn tất cả). Sửa SL đặt, Đơn giá, Nhà cung cấp nếu cần — đổi nhà cung cấp hoặc gõ số lượng lớn hơn 0 thì dòng tự được tick.
4. Nhập Ngày đặt (mặc định hôm nay), Ngày giao (không bắt buộc), Kho nhận (khi có nhiều kho), Diễn giải (trống thì ghi "Đặt hàng bổ sung tồn kho").
5. Bấm Lập … đơn mua (nút ghi số đơn sẽ lập và tổng giá trị), xác nhận. Phần mềm báo số các đơn vừa lập kèm mã nhà cung cấp và tải lại danh sách.
6. Bấm Xem đơn mua hàng để mở danh sách đơn, kiểm tra và gửi nhà cung cấp.

# Các ô / cột chính
- Tồn kho: tồn mọi kho đến hôm nay (số dư đầu kỳ cộng nhập, trừ xuất đã ghi sổ).
- Đang đặt mua: số lượng đặt của các đơn mua hàng Đang thực hiện trừ phần đã nhập theo chứng từ đã ghi sổ (chứng từ nháp chưa trừ).
- Đã nhận đặt bán: số lượng đặt của các đơn đặt hàng bán Đang thực hiện trừ phần đã xuất theo chứng từ đã ghi sổ (phiếu giao hoặc hoá đơn; hoá đơn lập từ phiếu giao không trừ lần nữa; chứng từ nháp chưa trừ).
- Khả dụng = Tồn kho + Đang đặt mua − Đã nhận đặt bán. Mặt hàng chỉ hiện khi khả dụng nhỏ hơn tồn tối thiểu.
- SL đặt gợi ý = Tồn tối đa − Khả dụng; nếu tồn tối đa không lớn hơn tồn tối thiểu thì đặt bù lên tồn tối thiểu. Làm tròn theo SL đặt tối thiểu, bội số đặt của mặt hàng.
- Chữ "chờ …" dưới cột Khả dụng: lượng đang nằm ở đơn mua nháp, đề nghị mua chưa đặt. Chưa tính vào khả dụng, xem trước khi đặt thêm.
- Nhà cung cấp mặc định: nhà cung cấp thường mua trên danh mục; để trống thì lấy nhà cung cấp của lần mua gần nhất.
- Đơn giá mặc định: giá lần mua gần nhất từ nhà cung cấp đang chọn (tiền Việt sau chiết khấu, chưa thuế, từ hoá đơn mua đã ghi sổ); chưa mua của NCC đó thì lấy giá mua trên danh mục, danh mục chưa có giá thì lấy lần mua gần nhất từ NCC bất kỳ. Đổi nhà cung cấp thì đơn giá đổi theo. Dòng chữ nhỏ "Lần trước" dưới ô giá: giá và ngày hạch toán lần mua gần nhất từ NCC đang chọn.
- Thành tiền = SL đặt × Đơn giá (chưa thuế). Dòng cuối bảng cộng số mặt hàng, số nhà cung cấp và tổng giá trị đã chọn.

# Phần mềm tự kiểm tra
- Mỗi dòng đã chọn phải có nhà cung cấp; thiếu thì báo danh sách mã hàng chưa chọn nhà cung cấp.
- Phải chọn ít nhất một mặt hàng có số lượng lớn hơn 0; mỗi mặt hàng chỉ một dòng.
- Ngày giao không được trước ngày đặt.
- Nhà cung cấp phải là đối tượng được đánh dấu nhà cung cấp của đơn vị đang làm việc.

# Lưu ý
- Agent Tồn kho, đặt hàng ở [[ai/agents]] dùng cùng cách tính, báo tự động và lập đơn mua nháp theo từng nhà cung cấp.
- Đơn lập ra có trạng thái Đang thực hiện, thuế suất GTGT theo mặt hàng, ngày giao chung cho mọi đơn.
- Đơn giá gợi ý là tiền Việt; đổi nhà cung cấp không tự đổi giá — sửa giá tay nếu nhà cung cấp mới báo giá khác.
- Tồn kho tính trên mọi kho: một kho thiếu mà cả đơn vị còn đủ thì không đề xuất mua, hãy chuyển kho ([[inventory/transfers]]). Cần hoạch định theo ngày cần, theo đơn bán, dự báo và định mức nguyên vật liệu: dùng [[purchase/mrp]].

# Liên quan
- [[purchase/orders]], [[purchase/items]], [[purchase/order-progress]], [[inventory/stock-summary]].`;

g['purchase/mrp'] = `# Màn này dùng để làm gì
Hoạch định nhu cầu vật tư (MRP): so nhu cầu (đơn bán còn phải giao, dự báo / kế hoạch, nguyên vật liệu còn phải xuất cho lệnh sản xuất) với nguồn đã có (tồn kho, đơn mua còn phải nhận, đề nghị mua chưa đặt, thành phẩm lệnh sản xuất còn phải làm) theo từng ngày, rồi đề xuất lệnh dự kiến: mua bao nhiêu, đặt ngày nào, sản xuất bao nhiêu. Lệnh dự kiến chuyển thành đơn mua hàng, đề nghị mua hàng hoặc lệnh sản xuất. Mỗi lần chạy được lưu lại để xem sau.

# Trước khi bắt đầu
- Trên danh mục mặt hàng [[purchase/items]]: Cách cung ứng (Tự động: có định mức thì sản xuất, không thì mua), Thời gian mua / sản xuất (ngày), SL đặt tối thiểu, Bội số đặt, Tồn tối thiểu (dùng làm tồn an toàn), Nhà cung cấp thường mua.
- Định mức nguyên vật liệu cho thành phẩm: [[costing/boms]]. Nhu cầu dự kiến chưa có đơn: [[costing/mrp-forecasts]] (nút Dự báo, kế hoạch).
- Quyền: xem chứng từ để xem kết quả; lập / sửa chứng từ để chạy MRP, xoá lần chạy và lập chứng từ.

# Chạy hoạch định
1. Nhập Ngày tính (tồn kho đến hết ngày này, mặc định hôm nay) và Đến ngày (hết kỳ hoạch định, mặc định 90 ngày sau).
2. Chọn cách gộp kỳ: Theo ngày, Gộp theo tuần (về thứ Hai) hoặc Gộp theo tháng (về ngày 01).
3. Chọn kho: Mọi kho hoặc một kho (xem Hoạch định riêng một kho).
4. Tick tuỳ chọn: Tồn an toàn; Dự báo; Trừ đơn bán khỏi dự báo (đơn bán cùng mặt hàng cùng tháng được trừ vào dự báo); Tính đề nghị mua (phần chưa đặt mua của đề nghị đang mở coi là nguồn sẽ về).
5. Bấm Chạy MRP. Kết quả hiện ngay và được lưu thành một lần chạy; ô Lần chạy liệt kê các lần trước (số lệnh dự kiến, số đã lập).

# Lập chứng từ từ lệnh dự kiến
1. Lọc bảng: Chưa lập (mặc định), Mua, Sản xuất, Tất cả.
2. Tick lệnh dự kiến, sửa Số lượng, Nhà cung cấp, Đơn giá nếu cần. Nhập Ngày lập.
3. Bấm Lập đơn mua: mỗi nhà cung cấp một đơn mua hàng Đang thực hiện; cùng mặt hàng nhiều ngày cần gộp một dòng; ngày giao = ngày cần sớm nhất (không trước ngày lập).
4. Hoặc chọn Người đề nghị rồi bấm Lập đề nghị mua: một đề nghị mua gồm mọi dòng đã chọn.
5. Lệnh sản xuất dự kiến: bấm Lập lệnh sản xuất — mỗi lệnh dự kiến thành một lệnh sản xuất, ngày lệnh = ngày bắt đầu sản xuất (không trước ngày lập).
6. Cột Đã lập hiện số chứng từ đã tạo; bấm để mở màn chứng từ.

# Các ô / cột chính
- Đặt / bắt đầu SX = Ngày cần − thời gian mua / sản xuất; trước ngày tính thì lấy ngày tính và ghi "(trễ)", dòng tô màu.
- Số lượng dự kiến: đủ bù tồn dự kiến lên tồn an toàn, không dưới SL đặt tối thiểu, làm tròn lên theo bội số đặt.
- Nhà cung cấp, đơn giá mặc định: như [[purchase/reorder]] (nhà cung cấp thường mua hoặc lần mua gần nhất; giá mua gần nhất hoặc giá danh mục).
- Tổng hợp theo mặt hàng: Cấp (cấp trong định mức), Cung ứng, Tồn kho, Tồn an toàn, Tổng nhu cầu, Nguồn đã có, Cần đặt / sản xuất thêm, Số lệnh dự kiến, Tồn dự kiến cuối kỳ.
- Diễn biến tồn dự kiến: bấm một dòng để xem từng nhu cầu, nguồn, lệnh dự kiến theo ngày và Tồn dự kiến sau mỗi dòng (âm thì tô đỏ).

# Hoạch định riêng một kho
- Chọn một kho ở ô kho (mặc định Mọi kho). Chỉ tính: tồn của kho, đơn mua và đề nghị mua nhận về kho, đơn bán xuất ở kho, thành phẩm của lệnh sản xuất / gia công nhập kho đó, nguyên vật liệu của lệnh lấy ở kho đó.
- Đơn, đề nghị, lệnh chưa ghi kho và dự báo không tính cho kho nào, chỉ tính khi chạy Mọi kho. Kết quả nêu số khoản bị bỏ ra; ghi kho trên đơn, lệnh rồi chạy lại nếu muốn tính.
- Đơn mua, đề nghị mua lập từ lần chạy này nhận về kho đó; Kho xuất NVL, Kho nhập TP của lệnh sản xuất điền sẵn kho đó, sửa được.
- Kho thiếu mà kho khác còn thừa: phần mềm vẫn đề xuất mua / sản xuất. Xem chuyển kho ở agent Tồn kho, đặt hàng ([[ai/agents]]) trước khi đặt.

# Phần mềm tự kiểm tra
- Đến ngày không trước Ngày tính; kỳ hoạch định tối đa 2 năm.
- Định mức vòng lặp (thành phẩm là nguyên vật liệu của chính nó qua nhiều cấp) thì không chạy được.
- Cảnh báo mặt hàng sản xuất chưa khai định mức, và số lệnh dự kiến đã trễ.
- Lập đơn mua cần nhà cung cấp cho mọi dòng; lập đề nghị mua cần người đề nghị; lệnh dự kiến đã lập chứng từ không lập lại được.

# Lưu ý
- Tồn kho đã trừ hàng không đạt kiểm tra chất lượng (và hàng chờ kiểm tuỳ thiết lập), lô đang thu hồi có chặn.
- Nhu cầu, nguồn có ngày trước ngày tính coi như cần / có ngay ngày tính; sau Đến ngày thì bỏ qua.
! Xoá lần chạy không xoá đơn mua, đề nghị mua, lệnh sản xuất đã lập. Các chứng từ đó được tính là nguồn đã có ở lần chạy sau.

# Liên quan
- [[purchase/requests]], [[purchase/orders]], [[costing/production-orders]], [[costing/mrp-forecasts]], [[costing/boms]], [[purchase/reorder]].`;

g['purchase/order-journey'] = `# Màn này dùng để làm gì
Xem một đơn mua hàng đã tới bước nào, từ đề nghị mua đến lúc trả tiền nhà cung cấp: đề nghị mua, báo giá nhà cung cấp, phê duyệt, nhận hàng, kiểm tra chất lượng, hoá đơn, trả tiền. Mỗi bước có trạng thái Xong / Đang làm / Chưa làm / Có vướng / Không áp dụng, phần trăm đã làm và lý do vướng; dưới là số lượng từng dòng hàng và dòng thời gian các chứng từ. Người mua hàng, thủ kho, kế toán dùng để biết đơn đang dừng ở đâu và nhắc nhà cung cấp. Màn chỉ xem, không ghi sổ.

# Trước khi bắt đầu
- Đơn mua lập ở [[purchase/orders]].
- Quyền: xem chứng từ. Người bị giới hạn phạm vi dữ liệu chỉ tìm và xem được đơn trong phạm vi của mình.

# Các bước thực hiện
1. Gõ số đơn, mã hoặc tên nhà cung cấp vào ô tìm bên trái. Danh sách hiện 50 đơn mới nhất khớp ô tìm.
2. Bấm một đơn để xem hành trình. Từ [[purchase/orders]] chọn đơn rồi bấm Hành trình (hoặc chuột phải › Hành trình đơn hàng) để mở thẳng đơn đó.
3. Đọc dòng "Đơn đang ở bước …": bước đầu tiên chưa xong, kèm lý do nếu có vướng.
4. Bấm tên chứng từ, phiếu trên Dòng thời gian để mở; bấm Mở đơn để mở đơn ở [[purchase/orders]]. Bấm Làm tươi sau khi lập thêm chứng từ.

# Các bước của đơn
- Đề nghị mua: đơn lập theo đề nghị nào ([[purchase/requests]]); đơn lập thẳng thì Không áp dụng.
- Báo giá NCC: đơn lập từ báo giá nhà cung cấp nào ([[purchase/supplier-quotes]]).
- Đơn hàng: Nháp là đơn chưa chuyển Đang thực hiện; Huỷ là có vướng.
- Phê duyệt: chỉ khi đơn thuộc quy trình duyệt. Chưa gửi duyệt, đang chờ, bị từ chối, hoặc đã duyệt nhưng sau đó sửa tăng tiền (phải duyệt lại).
- Nhận hàng: hoá đơn mua, phiếu nhập kho theo đơn đã ghi sổ, trừ hàng trả lại. Có vướng khi quá ngày hàng về mà chưa nhận đủ. Phiếu nhận đang làm trên máy cầm tay kho ([[inventory/wms-work]]) được ghi kèm.
- Kiểm tra chất lượng: chỉ khi có hàng phải kiểm khi nhập ([[inventory/quality]]). Đang làm khi còn phiếu chờ kết luận; có vướng khi còn hàng không đạt chưa xử lý.
- Hoá đơn: phần đã nhận hoá đơn của nhà cung cấp. Hoá đơn mua "hàng về trước, hoá đơn về sau" chưa nhận hoá đơn ([[purchase/invoice-receipts]]) chưa tính, hiện ở cột Chờ hoá đơn.
- Trả tiền: tiền đã trả cho các hoá đơn mua của đơn và tiền thuế của lần nhận hoá đơn; có vướng khi quá hạn trả.

# Các ô / cột chính
- Thanh màu dưới tên bước: phần đã làm tính theo giá trị dòng hàng.
- Số lượng từng dòng: SL đặt, Đã nhận, Nhập trên CT nháp, Đã nhận HĐ, Chờ hoá đơn, Trên HĐ nháp, Còn phải nhận.
- Trả tiền: Hoá đơn mua đã ghi sổ, Đã trả, Còn phải trả, Quá hạn (VND, gồm thuế).
- Dòng thời gian: đề nghị mua, báo giá, lập đơn, gửi / duyệt, phiếu nhận trên máy kho, hoá đơn mua, nhận hoá đơn, phiếu kiểm, trả lại hàng, chứng từ trả tiền đối trừ đích danh.

# Lưu ý
- Chứng từ nháp chưa tính là đã nhận / đã nhận hoá đơn (hiện ở cột nháp riêng).
- Đã trả tính như [[ap/invoice-payments]]: tiền đối trừ đích danh với hoá đơn trước; phần ghi giảm nợ nhà cung cấp chưa đối trừ (trả chung, trả lại hàng, giảm giá) tự trừ theo hạn sớm nhất (dòng thời gian ghi "Đã trả (tự trừ theo hạn)").
- Hàng không đạt trả nhà cung cấp từ phiếu kiểm hiện trên dòng thời gian nhưng không trừ vào cột Đã nhận (như [[purchase/orders]]); muốn nhà cung cấp giao bù thì theo dõi ở cột Còn phải nhận của đơn mới hoặc ghi trả lại hàng theo đơn ([[purchase/returns]]).
- Xem nhiều đơn một lúc (còn lại, trễ hạn): [[purchase/order-progress]].

# Liên quan
- [[purchase/orders]], [[purchase/invoices]], [[purchase/invoice-receipts]], [[inventory/quality]], [[purchase/requests]], [[purchase/supplier-evaluation]].`;

g['purchase/order-progress'] = `# Màn này dùng để làm gì
Theo dõi từng dòng đơn mua hàng: số lượng đặt, đã nhận hoá đơn, còn lại, giá trị tương ứng và các đơn đã quá ngày giao mà nhà cung cấp chưa giao đủ. Số liệu lấy từ đơn mua hàng và các dòng chứng từ mua lập theo dòng đơn. Nhân viên mua hàng, kế toán dùng để đôn đốc nhà cung cấp và biết đơn nào còn phải nhận.

# Trước khi bắt đầu
- Đơn mua hàng lập ở [[purchase/orders]]. Chỉ dòng hoá đơn mua lập theo dòng đơn (từ nút lập hoá đơn của đơn) mới được trừ vào phần còn lại.
- Quyền: xem báo cáo. Người bị giới hạn phạm vi dữ liệu chỉ thấy đơn trong phạm vi của mình, như ở danh sách đơn hàng.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày — lọc theo ngày đặt của đơn (mặc định cả năm nay).
2. Chọn trạng thái đơn: mặc định Đang thực hiện; chọn Mọi trạng thái, Nháp, Hoàn thành hoặc Huỷ nếu cần.
3. Tick Chỉ dòng còn lại để bỏ các dòng đã nhận hoá đơn đủ.
4. Bấm Xem. Màn tự chạy một lần khi mở.
5. Tick Gộp theo đơn để xem mỗi đơn một dòng (cột Số dòng thay cho mặt hàng, số lượng); bỏ tick để về từng dòng hàng. Đổi ô này không cần bấm Xem lại.

# Các ô / cột chính
- Ngày đặt, Số đơn, Mã NCC, Nhà cung cấp, Ngày giao (ngày hẹn giao ghi trên đơn).
- Kho nhận: kho ghi trên dòng đơn mua, trống nếu chưa chọn.
- SL đặt, SL đã nhận HĐ, SL còn lại: còn lại = đặt − đã lập chứng từ mua theo dòng đơn, không âm. Chỉ tính chứng từ đã ghi sổ.
- SL trên HĐ nháp, HĐ nháp (chưa tính): số lượng và số chứng từ mua nháp lập theo dòng đơn — chưa tính là đã nhận hoá đơn.
- Giá trị đặt: thành tiền dòng trừ chiết khấu, quy tiền Việt theo tỷ giá trên đơn, chưa thuế.
- Đã lập HĐ: tiền hàng (tiền Việt, chưa thuế) của các dòng chứng từ đã ghi sổ lập theo dòng đơn. Còn lại: giá trị đặt × SL còn lại ÷ SL đặt.
- Trễ giao: số ngày đã quá Ngày giao tính đến hôm nay, chỉ với đơn Đang thực hiện còn số lượng chưa nhận. Dòng trễ tô màu; đầu báo cáo đếm số dòng (hoặc số đơn khi gộp) trễ hạn giao.
- Hoá đơn: số các chứng từ đã ghi sổ lập theo dòng đơn.
- Trạng thái: Nháp, Đang thực hiện, Hoàn thành, Huỷ.

# Thao tác
- Lưới lọc, sắp xếp theo cột; Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải).
- Nút Mẫu: lưu điều kiện lọc hay dùng để áp nhanh lần sau.
- Muốn mở đơn để sửa hoặc lập hoá đơn mua: tìm số đơn ở [[purchase/orders]].

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày.
- Mỗi lần xem tối đa 20.000 dòng đơn; nhiều hơn thì thu hẹp kỳ hoặc lọc trạng thái.

# Lưu ý
- Giá trị là tiền Việt trước thuế; đơn ngoại tệ quy đổi theo tỷ giá ghi trên đơn.
- Cộng nhóm theo nhà cung cấp, mặt hàng, tháng: [[sales/order-analysis]] (chọn Loại đơn là Đơn mua hàng).
- Đánh giá nhà cung cấp giao đúng hạn, đủ số lượng: [[purchase/supplier-evaluation]].
- Một đơn đang dừng ở bước nào: [[purchase/order-journey]].

# Liên quan
- [[purchase/orders]], [[purchase/invoices]], [[purchase/requests]], [[purchase/supplier-evaluation]].`;

g['purchase/prices'] = `# Màn này dùng để làm gì
Phân tích giá mua theo từng mặt hàng và nhà cung cấp: số lần mua, số lượng, giá trị, giá bình quân, giá thấp nhất, cao nhất, gần nhất, và mức đắt hơn so với nhà cung cấp rẻ nhất cùng mặt hàng. Dùng để chọn nhà cung cấp, thương lượng giá, phát hiện giá mua bất thường. Số liệu lấy từ hoá đơn mua hàng đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay) — theo ngày chứng từ.
2. Chọn nhóm hàng (mặc định Mọi nhóm hàng).
3. Bấm Xem. Màn tự chạy một lần khi mở.
4. Tick Chỉ hàng mua từ nhiều NCC để chỉ giữ mặt hàng có từ hai nhà cung cấp trở lên trong kỳ (lọc ngay, không cần bấm Xem lại).

# Các ô / cột chính
- Mỗi dòng là một cặp mặt hàng × nhà cung cấp; sắp theo mã hàng, trong mỗi mặt hàng theo giá bình quân tăng dần.
- Số lần mua: số hoá đơn mua có mặt hàng đó. Số lượng, Giá trị mua: cộng các dòng hoá đơn (tiền Việt sau chiết khấu, chưa thuế).
- Giá bình quân = Giá trị mua ÷ Số lượng.
- So với NCC rẻ nhất: "Rẻ nhất" nếu giá bình quân thấp nhất trong các nhà cung cấp của mặt hàng; nếu không, ghi phần trăm đắt hơn; "1 NCC" nếu mặt hàng chỉ mua từ một nhà cung cấp.
- Thấp nhất, Cao nhất: đơn giá thấp, cao nhất của từng dòng hoá đơn. Giá gần nhất, Ngày mua gần nhất: theo hoá đơn có ngày muộn nhất.

# Thao tác
- Lưới lọc, sắp xếp theo cột; dòng tổng ở đầu lưới. Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải).
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày.

# Lưu ý
- Chỉ gồm hoá đơn mua đã ghi sổ, dòng có số lượng; không trừ trả lại hàng mua, giảm giá hàng mua; không gồm chi phí mua, thuế nhập khẩu phân bổ vào giá.
- Hoá đơn ngoại tệ đã quy tiền Việt theo tỷ giá trên hoá đơn — giá so sánh được giữa nhà cung cấp trong nước và nước ngoài.
- Giá nhập gồm cả chi phí mua và thuế khâu nhập khẩu: xem [[purchase/purchase-analysis]].

# Liên quan
- [[purchase/invoices]], [[purchase/price-lists]], [[purchase/supplier-quotes]], [[purchase/supplier-evaluation]], [[purchase/register]].`;

g['purchase/supplier-evaluation'] = `# Màn này dùng để làm gì
Chấm điểm và xếp hạng nhà cung cấp theo kỳ dựa trên chứng từ đã ghi sổ: giá so với các nhà cung cấp khác, giao đúng hạn, giao đủ số lượng, chất lượng (trả lại, giảm giá), kết quả kiểm tra chất lượng khi nhập. Trọng số mỗi tiêu chí do đơn vị tự đặt. Kết quả có thể lưu theo kỳ để xem lịch sử; hạng đã lưu gần nhất hiện khi so sánh báo giá nhà cung cấp.

# Trước khi bắt đầu
- Đơn mua hàng có Ngày giao: [[purchase/orders]]; hoá đơn mua lập theo dòng đơn: [[purchase/invoices]].
- Trả lại hàng mua, giảm giá hàng mua đã ghi sổ: [[purchase/returns]], [[purchase/allowances]].
- Kiểm tra chất lượng khi nhập (nếu dùng): [[inventory/quality]].
- Quyền: xem báo cáo; lập / sửa chứng từ để lưu kết quả, ghi chú, xoá kết quả đã lưu.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định cả năm nay).
2. Nhập trọng số: Giá % (mặc định 30), Đúng hạn % (30), Đủ SL % (20), Chất lượng % (20), Kiểm tra nhập % (0). Nhập Trễ cho phép (ngày), mặc định 0.
3. Bấm Xem. Màn tự chạy một lần khi mở; bảng sắp theo tổng điểm giảm dần.
4. Nhấp đúp một nhà cung cấp để xem chi tiết các tab: Đơn mua đến hạn, Giá so bình quân, Trả lại, giảm giá, Kiểm tra khi nhập, Kết quả đã lưu.
5. Bấm Lưu kết quả kỳ để lưu điểm mọi nhà cung cấp có tổng điểm. Lưu lại cùng kỳ thì thay điểm, giữ ghi chú.
6. Ở tab Kết quả đã lưu: bấm vào ô ghi chú để thêm / sửa ghi chú; bấm biểu tượng thùng rác để xoá kết quả kỳ đó.

# Cách tính điểm (0–100)
- Giá: chỉ xét mặt hàng mua từ hai nhà cung cấp trở lên trong kỳ. Chênh giá BQ = (giá trị mua của nhà cung cấp − số lượng × giá bình quân các nhà cung cấp) ÷ (số lượng × giá bình quân); đắt hơn 1% trừ 2 điểm, rẻ hơn không cộng.
- Đúng hạn: xét dòng đơn mua (Đang thực hiện, Hoàn thành) có Ngày giao trong kỳ; điểm = phần giá trị dòng đơn đã nhận đến Ngày giao + số ngày trễ cho phép ÷ tổng giá trị dòng đơn.
- Đủ SL: như trên nhưng tính số đã nhận đến cuối kỳ (hoặc đến hạn + ngày cho phép nếu muộn hơn).
- Số đã nhận: dòng hoá đơn mua, phiếu nhập kho đã ghi sổ lập theo dòng đơn. Giá trị dòng đơn: thành tiền trừ chiết khấu, quy tiền Việt theo tỷ giá trên đơn.
- Chất lượng: (trả lại hàng mua + giảm giá hàng mua) ÷ giá trị mua; 1% trừ 5 điểm.
- Kiểm tra nhập: phần trăm giá trị hàng đạt trên giá trị hàng đã kiểm, theo phiếu kiểm tra chất lượng hàng mua kết luận trong kỳ.
- Tổng điểm: bình quân theo trọng số của các tiêu chí có số liệu (tiêu chí hiện "—" bỏ khỏi tổng, trọng số chia lại). Hạng A từ 85, B từ 70, C từ 50, D dưới 50.

# Các cột khác
- Tỷ lệ không đạt: giá trị không đạt ÷ giá trị đã kiểm.
- Dòng đơn đến hạn; Trễ / thiếu: số dòng nhận đúng hạn chưa đủ số đặt.
- Giá trị mua: tiền hàng hoá đơn mua đã ghi sổ trong kỳ (tiền Việt, chưa thuế). Trả lại + giảm giá. HĐ lệch đơn: số hoá đơn mua đã ghi sổ bị ghi nhận lệch khi đối chiếu với đơn mua hàng.
- Đã lưu gần nhất: hạng và ngày cuối kỳ của lần lưu gần nhất.

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày; kỳ đánh giá tối đa 5 năm.
- Trọng số mỗi tiêu chí từ 0 đến 100, ít nhất một tiêu chí lớn hơn 0 (tổng không bắt buộc bằng 100). Trễ cho phép từ 0 đến 60 ngày.
- Ghi chú tối đa 500 ký tự.

# Lưu ý
- Số liệu tính lại mỗi lần xem; chỉ kết quả đã lưu mới cố định.
- Xuất Excel, PDF, CSV ở chân lưới; nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc và trọng số.

# Liên quan
- [[purchase/supplier-quotes]], [[purchase/order-progress]], [[purchase/prices]], [[purchase/suppliers]], [[inventory/quality]].`;

g['purchase/charts'] = `# Màn này dùng để làm gì
Tổng quan mua hàng trên một trang: giá trị mua trong kỳ, công nợ phải trả người bán, nợ quá hạn, hàng về chưa có hoá đơn, giá trị mua 12 tháng, nhà cung cấp và mặt hàng mua nhiều nhất, công nợ phải trả theo tuổi nợ. Chỉ tính hoá đơn mua và trả lại hàng mua đã ghi sổ. Dùng cho giám đốc, trưởng phòng mua hàng, kế toán xem nhanh tình hình.

# Các bước thực hiện
1. Chọn Kỳ … đến … (mặc định từ đầu năm đến hôm nay). Số liệu tự tải khi đổi ngày; nút Tải lại để lấy số mới nhất.
2. Bấm vào một ô số liệu để xem chi tiết: Giá trị mua trong kỳ mở [[purchase/register]]; Phải trả người bán (331) mở [[ap/balances]]; Phải trả quá hạn mở [[ap/aging]]; Hàng về chưa có hoá đơn mở [[purchase/invoice-receipts]].
3. Mỗi biểu đồ có nút chuyển sang dạng bảng (và ngược lại) để xem số chính xác và tỷ trọng.

# Các ô / biểu đồ
- Giá trị mua trong kỳ: tiền hàng chưa thuế (tiền Việt) của hoá đơn mua, trừ trả lại hàng mua và giảm giá hàng mua; kèm số hoá đơn và số nhà cung cấp.
- Phải trả người bán (331), Phải trả quá hạn: tính tại ngày cuối kỳ theo tuổi nợ.
- Hàng về chưa có hoá đơn: hoá đơn mua đã ghi sổ theo cách hàng về trước, hoá đơn về sau mà chưa nhận hoá đơn; giá trị gồm tiền hàng và chi phí mua của cùng nhà cung cấp. Tính tại ngày cuối kỳ: hoá đơn mua ghi sổ đến ngày cuối kỳ mà tới ngày đó chưa nhận hoá đơn.
- Giá trị mua 12 tháng: 12 tháng tính đến tháng của ngày cuối kỳ (không phụ thuộc ngày đầu kỳ).
- Nhà cung cấp mua nhiều nhất, Mặt hàng mua nhiều nhất: 10 nhà cung cấp / mặt hàng đứng đầu theo giá trị mua trong kỳ; phần còn lại gộp một dòng.
- Công nợ phải trả theo tuổi nợ: dư 331 tại ngày cuối kỳ chia theo nhóm Chưa đến hạn, 1–30, 31–60, 61–90, 91–180, trên 180 ngày.

# Lưu ý
- Số liệu theo ngày hạch toán; [[purchase/register]] và [[purchase/purchase-analysis]] lọc theo ngày chứng từ nên có thể chênh khi hai ngày này khác tháng.
- Chi phí mua hàng không tính vào giá trị mua ở đây; giảm giá hàng mua có trừ (giảm giá trị, không giảm số lượng).

# Liên quan
- [[purchase/register]], [[purchase/purchase-analysis]], [[ap/aging]], [[ap/balances]], [[purchase/invoice-receipts]].`;

g['purchase/journal'] = `# Màn này dùng để làm gì
Sổ nhật ký mua hàng (mẫu S03a3-DN): ghi các nghiệp vụ mua chịu — phát sinh Có tài khoản phải trả người bán (331) — theo thứ tự ngày ghi sổ, chia cột theo tài khoản ghi Nợ như mẫu sổ. Số liệu lấy từ sổ cái, chỉ gồm chứng từ đã ghi sổ. Mua trả tiền ngay không nằm ở sổ này mà ở sổ nhật ký chi tiền.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này) — theo ngày ghi sổ.
2. TK phải trả: mặc định 331 (gồm các tài khoản con); gõ tài khoản con để xem riêng.
3. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Ngày ghi sổ, Số chứng từ, Ngày chứng từ, Số hoá đơn, Diễn giải, Người bán.
- Hàng hoá (Nợ 156), Nguyên liệu, vật liệu (Nợ 152): số ghi Nợ các tài khoản này đối ứng Có 331.
- TK khác — số hiệu, TK khác — số tiền: các tài khoản ghi Nợ khác, vd thuế GTGT được khấu trừ 1331, công cụ dụng cụ 153, chi phí 642.
- Phải trả người bán (ghi Có): số ghi Có tài khoản phải trả của chứng từ với từng tài khoản đối ứng.
- Mỗi dòng là một chứng từ với một tài khoản đối ứng: hoá đơn có thuế thường thành hai dòng (hàng và thuế).
- Đầu báo cáo: Tổng; dải Ghi Nợ theo TK cộng theo từng tài khoản đối ứng.

# Sổ không gồm
- Nghiệp vụ đối ứng tài khoản tiền 11x (mua trả tiền ngay, trả nợ), bù trừ trong chính TK 331, chênh lệch tỷ giá (413, 515, 635).
- Các khoản ghi Nợ 331 (trả nợ, trả lại hàng mua, giảm giá hàng mua) — sổ chỉ lấy bên Có.

# Thao tác
- Nhấp đúp một dòng: chứng từ mua bán thì mở màn chứng từ đó, chứng từ khác thì mở bản in.
- Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc hay dùng.

# Phần mềm tự kiểm tra
- TK phải trả phải bắt đầu bằng 331.
- Từ ngày không sau Đến ngày.

# Lưu ý
- Số tiền là tiền Việt (chứng từ ngoại tệ đã quy đổi).
- Đối chiếu: tổng sổ này bằng phát sinh Có 331 trong kỳ trừ các khoản sổ không gồm ở trên — xem [[gl/account-ledger]].

# Liên quan
- [[purchase/invoices]], [[purchase/costs]], [[purchase/register]], [[ap/ledger]].
- Sổ nhật ký bán hàng: [[sales/journal]].`;

g['purchase/register'] = `# Màn này dùng để làm gì
Bảng kê hàng hoá mua vào: liệt kê từng dòng hàng của hoá đơn mua (và trả lại hàng mua) đã ghi sổ trong kỳ — số lượng, đơn giá, tiền hàng, chiết khấu, giá trị mua, thuế GTGT, tổng thanh toán; hoặc tổng hợp theo mặt hàng, nhà cung cấp, nhóm hàng, tháng. Dùng để rà soát hoá đơn mua vào, đối chiếu với nhà cung cấp và xem giá trị mua thuần.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này) — theo ngày chứng từ.
2. Chọn cách xem: Chi tiết từng dòng; Tổng hợp theo mặt hàng; Tổng hợp theo nhà cung cấp; Tổng hợp theo nhóm hàng; Tổng hợp theo tháng. Đổi cách xem không cần bấm Xem lại.
3. Trừ hàng trả lại: mặc định tick — gồm chứng từ trả lại hàng mua, ghi số âm để ra giá trị mua thuần. Bỏ tick thì chỉ lấy hoá đơn mua.
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Chi tiết từng dòng: Ngày, Số CT, Số HĐ, Mã NCC, Nhà cung cấp, Mã hàng, Tên hàng, ĐVT, Số lượng, Đơn giá.
- Đơn giá, Tiền hàng, Chiết khấu: tiền Việt, chứng từ ngoại tệ quy đổi theo tỷ giá trên chứng từ. Kỳ có chứng từ ngoại tệ thì cách xem chi tiết có thêm Loại tiền, Tỷ giá, Đơn giá ngoại tệ, Thành tiền ngoại tệ (sau chiết khấu, chưa thuế).
- Giá trị mua: tiền hàng sau chiết khấu, chưa thuế, quy tiền Việt. Thuế GTGT: tiền Việt.
- Tổng thanh toán = Giá trị mua + Thuế GTGT. Hoá đơn nhập khẩu: thuế GTGT nộp hải quan nằm ở cột Thuế GTGT hàng NK, không cộng vào Tổng thanh toán.
- Cách xem tổng hợp: sắp theo giá trị mua giảm dần (theo tháng thì theo thứ tự tháng). Theo nhà cung cấp có thêm cột Mã số thuế. Hàng chưa có nhóm hiện "(Chưa phân nhóm)".

# Thao tác
- Cách xem Chi tiết từng dòng: nhấp đúp một dòng để mở chứng từ.
- Lưới lọc, sắp xếp theo cột; dòng tổng ở đầu lưới. Xuất Excel (.xlsx), Xuất PDF, Kết xuất CSV ở chân lưới (hoặc chuột phải).
- Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc kèm cách xem đang chọn.

# Phần mềm tự kiểm tra
- Từ ngày không sau Đến ngày. Mỗi lần xem tối đa 50.000 dòng hàng.

# Lưu ý
! Chỉ gồm chứng từ đã ghi sổ; hoá đơn nháp không lên bảng kê.
- Hoá đơn ngoại tệ: cộng cột Tiền hàng, Chiết khấu là cộng nguyên tệ lẫn tiền Việt — dùng cột Giá trị mua (tiền Việt) để tổng hợp.
- Giảm giá hàng mua, chi phí mua hàng không nằm trong bảng kê này. Giá nhập gồm chi phí mua, thuế khâu nhập khẩu: [[purchase/purchase-analysis]].
- [[purchase/charts]] tính theo ngày hạch toán, bảng kê này theo ngày chứng từ.

# Liên quan
- Chứng từ: [[purchase/invoices]], [[purchase/returns]].
- [[purchase/journal]], [[purchase/prices]], [[purchase/charts]], [[purchase/purchase-analysis]].`;

g['purchase/purchase-analysis'] = `# Màn này dùng để làm gì
Báo cáo phân tích mua hàng: số lượng, giá trị hàng, chi phí mua phân bổ, thuế nhập khẩu / TTĐB / BVMT, tổng giá nhập, giá nhập bình quân, thuế GTGT; cộng nhóm hai cấp theo đối tượng, nhóm đối tượng, mặt hàng, nhóm hàng, kho, vụ việc, tháng, loại chứng từ, và so sánh với kỳ khác. Nguồn là dòng hoá đơn mua hàng trừ trả lại hàng mua.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định năm nay) — theo ngày chứng từ.
2. Cộng nhóm: chọn chiều cấp 1 (mặc định Đối tượng), hoặc (Không — liệt kê từng dòng). Chọn Cấp 2 nếu cần.
3. Tick Hiện dòng chi tiết để thêm từng dòng hàng dưới mỗi nhóm (Ngày, Số chứng từ, Số hoá đơn, Đối tượng, Mặt hàng, ĐVT, Đơn giá).
4. Sắp theo: chọn chỉ tiêu, Giảm dần / Tăng dần; ô Hiện … nhóm đầu chỉ giữ N nhóm cấp 1 đầu, các nhóm sau gộp một dòng (TỔNG CỘNG vẫn đủ).
5. So sánh (khi có cộng nhóm): Kỳ trước, Cùng kỳ năm trước hoặc Kỳ tự chọn; chọn Chỉ tiêu — thêm cột kỳ so sánh, chênh lệch, % tăng / giảm.
6. Lọc theo Nhà cung cấp, Mặt hàng, Kho, Vụ việc; tick Gồm chứng từ chưa ghi sổ nếu muốn tính cả nháp (mặc định chỉ chứng từ đã ghi sổ); Dòng TỔNG CỘNG.
7. Bấm Xem.

# Các chỉ tiêu
- Số lượng: trả lại hàng mua trừ đi.
- Giá trị hàng: tiền hàng sau chiết khấu, tiền Việt, chưa thuế.
- Chi phí mua: chi phí mua hàng (vận chuyển, bốc xếp…) đã phân bổ vào dòng hàng, kể cả chứng từ chi phí mua hàng lập sau; giảm giá hàng mua trừ vào cột này (không đổi số lượng).
- Thuế NK, TTĐB, BVMT: thuế nhập khẩu, tiêu thụ đặc biệt, bảo vệ môi trường của dòng hàng.
- Tổng giá nhập = Giá trị hàng + Chi phí mua + Thuế NK, TTĐB, BVMT. Giá nhập bình quân = Tổng giá nhập ÷ Số lượng.
- Thuế GTGT: thuế của dòng hàng (hàng nhập khẩu lấy thuế GTGT khâu nhập khẩu) cộng thuế GTGT trên hoá đơn chi phí mua, chia vào từng dòng hàng theo chi phí đã phân bổ; giảm giá hàng mua trừ đi.
- Dòng "(Không …)" / "(Chưa phân nhóm)": số liệu chưa gắn chiều đó — bổ sung trên chứng từ hoặc danh mục nếu cần phân tích đủ.

# Thao tác
- Kiểm tra: rà chứng từ mua chưa ghi sổ trong kỳ, tháng chưa khoá sổ; nút Xử lý mở màn khắc phục.
- Cột: chọn, ẩn, sắp xếp cột hiển thị (áp dụng cả khi xuất).
- Excel, PDF, CSV: xuất báo cáo; trước khi xuất phần mềm kiểm tra dữ liệu và hỏi nếu có cảnh báo (bấm Vẫn xuất để tiếp). Bảng lớn được xuất nền, xem ở Tệp xuất (trong nút ⋯).
- Hẹn giờ gửi (trong nút ⋯): tự gửi báo cáo qua email hằng ngày / tuần / tháng.
- Nút Mẫu: lưu điều kiện lọc kèm lựa chọn cột.

# Lưu ý
- Kết quả quá giới hạn màn hình chỉ hiện phần đầu và tổng chưa đủ: thu hẹp điều kiện, hoặc cộng nhóm và bỏ dòng chi tiết; bấm Excel để xuất đủ.
- Hàng về trước hoá đơn: thuế ghi khi nhận hoá đơn ([[purchase/invoice-receipts]]) chưa vào cột Thuế GTGT.
- Theo ngày chứng từ; [[purchase/charts]] theo ngày hạch toán.

# Liên quan
- [[purchase/register]], [[purchase/prices]], [[purchase/charts]], [[purchase/costs]], [[inventory/stock-analysis]].`;

export default g;
