/** Hướng dẫn chuẩn — phân hệ Hoá đơn, các màn mã invoice/... (các màn hoá đơn điện tử mã sales/... ở sales.ts). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['invoice/stock-transfers'] = `# Màn này dùng để làm gì
Lập và phát hành phiếu xuất kho điện tử từ phiếu chuyển kho đã ghi sổ. Phiếu này đi kèm hàng khi vận chuyển và được quản lý như hoá đơn. Phần mềm tự chọn loại phiếu theo kho nhận:
- Kho nhận là kho hàng gửi bán đại lý (TK 157): phiếu xuất kho hàng gửi bán đại lý (04/HGĐL, ký hiệu có chữ B).
- Còn lại: phiếu xuất kho kiêm vận chuyển nội bộ (03/XKNB, ký hiệu có chữ N).

# Trước khi bắt đầu
- Đã khai ký hiệu mẫu số 6 ở [[sales/einvoice-series]] (ví dụ K26NAA cho vận chuyển nội bộ, K26BAA cho gửi bán đại lý; hai số sau chữ K là năm lập).
- Đã kết nối nhà cung cấp hoá đơn điện tử ở [[sales/einvoice-connections]].
- Phiếu chuyển kho ([[inventory/transfers]]) đã ghi sổ, chỉ một kho xuất và một kho nhận. Nên khai sẵn địa chỉ kho ở danh mục kho để phần mềm điền tự động.
- Phiếu gửi bán đại lý ghi giá vốn: chạy tính giá xuất kho trước khi lập phiếu.
- Quyền: phát hành hoá đơn điện tử để lập, phát hành, thay thế.

# Các bước thực hiện
1. Chọn khoảng ngày (và trạng thái nếu cần), bấm Xem. Danh sách gồm mọi phiếu chuyển kho trong kỳ.
2. Chọn phiếu chuyển kho, bấm Lập phiếu (hoặc Sửa phiếu nếu đã có bản nháp).
3. Trong hộp lập phiếu, chọn Mẫu số, ký hiệu và ghi thông tin vận chuyển:
   - Phiếu vận chuyển nội bộ: Lệnh điều động nội bộ, Địa chỉ kho xuất hàng, Phương tiện vận chuyển, Địa chỉ kho nhận hàng (bắt buộc); có thể tick "Ghi đơn giá, thành tiền (giá vốn xuất kho) trên phiếu".
   - Phiếu chuyển kho của lần xuất / trả lại theo lệnh điều chuyển giữa nhà máy ([[inventory/plant-transfers]]): Lệnh điều động nội bộ điền sẵn số và ngày lệnh; kho nhận là kho của nhà máy nhận (trả lại: kho xuất ban đầu) dù phiếu chuyển vào kho Hàng đi đường.
   - Phiếu gửi bán đại lý: thêm Hợp đồng kinh tế số, Ngày hợp đồng, Tên người vận chuyển, Đại lý nhận hàng, Mã số thuế người nhận (bắt buộc).
4. Bấm Lập phiếu — phần mềm tạo bản nháp.
5. Bấm Phát hành, chọn Ngày lập phiếu, bấm Phát hành.
6. Bấm Cập nhật trạng thái để lấy kết quả mới nhất; xem Chi tiết, tải PDF, XML.

# Các ô / cột chính
- Loại phiếu: 03/XKNB hoặc 04/HGĐL, theo kho nhận.
- Trạng thái: chưa lập, nháp, đã gửi, đã phát hành, có mã, lỗi, đã bị thay thế; "Đang thay thế" khi đang có phiếu thay thế nháp.
- Giá vốn xuất kho: tổng giá vốn của phiếu chuyển kho.
- Thay thế cho: phiếu cũ mà phiếu này thay thế. Lỗi: lý do phát hành không được.

# Phần mềm tự kiểm tra
- Chỉ lập từ phiếu chuyển kho đã ghi sổ; một phiếu chuyển kho có nhiều kho xuất / kho nhận thì phải tách.
- Ký hiệu phải là mẫu số 6, đúng chữ B / N theo loại phiếu, đúng năm lập.
- Đơn vị phải có tên, mã số thuế đúng dạng; đủ địa chỉ kho xuất, kho nhận, phương tiện; mỗi dòng hàng có tên và số lượng lớn hơn 0.
- Ngày hợp đồng đại lý không sau ngày lập phiếu.
- Ngày lập phiếu không sau hôm nay và không trước phiếu đã cấp số gần nhất của cùng ký hiệu.

# Lưu ý
! Phiếu đã phát hành mà sai: bấm Thay thế. Phiếu chuyển kho được mở để sửa cho đến khi phát hành phiếu thay thế; phát hành xong thì phiếu cũ hết hiệu lực. Phần mềm chưa hỗ trợ điều chỉnh phiếu xuất kho.
- Muốn sửa hàng hoá, số lượng: sửa ở phiếu chuyển kho rồi lập lại phiếu. Không cần bản nháp nữa thì bấm Bỏ nháp.
- Phiếu vận chuyển nội bộ không ghi thuế và tổng tiền thanh toán.

# Liên quan
- [[sales/einvoices]], [[sales/einvoice-problems]].`;

g['invoice/summaries'] = `# Màn này dùng để làm gì
Lập Bảng tổng hợp dữ liệu hoá đơn điện tử (mẫu 01/TH-HĐĐT) để gửi cơ quan thuế. Bảng này dùng cho hoá đơn không có mã của các ký hiệu được đăng ký chuyển dữ liệu theo bảng tổng hợp (ví dụ dịch vụ bưu chính, viễn thông, bảo hiểm, tài chính ngân hàng, vận tải hàng không, điện, nước). Bảng lập theo tháng hoặc quý, cùng kỳ khai thuế GTGT.

# Trước khi bắt đầu
- Tờ khai đăng ký sử dụng hoá đơn (01/ĐKTĐ-HĐĐT) đã được chấp nhận và có chọn cách chuyển dữ liệu theo bảng tổng hợp — ghi nhận ở [[sales/einvoice-registration]].
- Ký hiệu (không mã, chữ K) đã đánh dấu "Chuyển dữ liệu theo Bảng tổng hợp" ở [[sales/einvoice-series]]. Thiếu một trong hai điều trên thì màn hiện cảnh báo ở đầu.
- Đơn vị đã có mã số thuế.

# Các bước thực hiện
1. Bấm "Lập bảng tổng hợp": chọn Loại kỳ (Tháng / Quý), kỳ, Năm, Đồng tiền, Loại hàng hoá, dịch vụ (9 — Khác hoặc 2 — Vận tải hàng không), Ngày lập, Địa danh (bắt buộc), Ghi chú.
2. Xem danh sách "Hoá đơn chưa tổng hợp" ngay trong hộp. Hoá đơn thay thế / điều chỉnh theo bảng kê 01/BK-ĐCTT phải lập bảng riêng cho từng hoá đơn: chọn hoá đơn đó ở đầu danh sách. Bấm "Lập bảng".
3. Chọn bảng để xem các dòng ở nửa dưới. Nếu có khung "Cần bổ sung trước khi gửi" thì sửa theo khung đó.
4. Có hoá đơn mới trong kỳ trong khi bảng còn nháp: bấm "Lập lại".
5. Tải Excel để đối chiếu; tải XML để ký và gửi qua tổ chức cung cấp dịch vụ hoá đơn.
6. Gửi xong bấm "Ghi nhận đã gửi" (Ngày gửi, Mã giao dịch điện tử). Có kết quả thì bấm "CQT tiếp nhận" (Ngày chấp nhận, số thông báo kết quả kiểm tra dữ liệu 01/TB-KTDL) hoặc "Không tiếp nhận" (ghi lý do).

# Các ô / cột chính
- Lần: Lần đầu hoặc Bổ sung lần N. Kỳ đã có bảng thì bảng lập sau là bảng bổ sung.
- Theo bảng kê: số bảng kê 01/BK-ĐCTT với bảng riêng của hoá đơn thay thế / điều chỉnh.
- Trạng thái: Nháp, Đã gửi CQT, CQT đã tiếp nhận, Không tiếp nhận.
- Hạn gửi: cùng hạn nộp tờ khai thuế GTGT của kỳ (tháng: ngày 20 tháng sau; quý: ngày cuối tháng đầu quý sau; gặp ngày nghỉ thì lùi sang ngày làm việc kế tiếp). Hiện màu đỏ khi đã quá hạn.
- Dòng: mỗi dòng hàng của hoá đơn là một dòng (mặt hàng, số lượng, thuế suất như trên hoá đơn). Với hoá đơn thay thế / điều chỉnh, cột "Hoá đơn liên quan" ghi hoá đơn bị thay thế / điều chỉnh.

# Phần mềm tự kiểm tra
- Chỉ lấy hoá đơn đã cấp số của ký hiệu chuyển theo bảng tổng hợp, lập trong kỳ, đúng loại tiền, chưa có trên bảng nào.
- Trước khi ghi nhận đã gửi phải có địa danh (tối đa 50 ký tự), mã số thuế đơn vị và ít nhất một hoá đơn. Ngoài ra:
  - hoá đơn nằm trong kỳ;
  - hoá đơn ngoại tệ có tỷ giá;
  - hoá đơn thay thế / điều chỉnh có thông tin hoá đơn bị thay thế / điều chỉnh;
  - bảng kèm bảng kê chỉ gồm một hoá đơn.
- Ngày lập bảng từ đầu kỳ dữ liệu đến hôm nay; ngày gửi từ ngày lập bảng đến hôm nay.
- Các bảng của cùng kỳ phải gửi theo thứ tự lập. Xoá bảng thì xoá bảng lập sau trước.
- Chỉ sửa, lập lại, xoá được bảng nháp.

# Lưu ý
! Hoá đơn đã gửi theo bảng tổng hợp mà lập sai: lập hoá đơn điều chỉnh / thay thế rồi đưa vào bảng tổng hợp kỳ sau, không gửi thông báo 04/SS. Thiếu hoặc sai dữ liệu trên bảng thì lập bảng bổ sung.
- Ghi nhận nhầm: bấm "Mở lại" để đưa bảng về trạng thái trước.
- Kết quả tiếp nhận / không tiếp nhận cũng hiện ở [[invoice/tax-notices]].

# Liên quan
- [[sales/einvoices]], [[tax/vat-return]].`;

g['invoice/tax-notices'] = `# Màn này dùng để làm gì
Sổ ghi mọi thông báo của cơ quan thuế về hoá đơn điện tử: tiếp nhận / chấp nhận đăng ký, kết quả xử lý hoá đơn lập sai, hoá đơn cần rà soát, kết quả kiểm tra dữ liệu, yêu cầu giải trình, ngừng / tiếp tục sử dụng hoá đơn… Sổ giúp theo dõi hạn xử lý và lưu cách đã xử lý.

# Trước khi bắt đầu
- Quyền: xem chứng từ để mở; phát hành hoá đơn điện tử để ghi, sửa, xử lý.
- Kết quả của tờ khai đăng ký, thông báo 04/SS và bảng tổng hợp được ghi ở màn của chúng ([[sales/einvoice-registration]], [[sales/einvoice-error-notices]], [[invoice/summaries]]). Sổ này tự hiện các kết quả đó; cột Xử lý ghi "Ghi ở …".

# Các bước thực hiện
1. Bấm "Ghi thông báo", chọn Mẫu thông báo, ghi Số thông báo (bắt buộc), Ngày thông báo, Ngày nhận, Cơ quan thuế, Nội dung / lý do, Ghi chú. Tuỳ từng mẫu, ghi thêm:
   - Mẫu có kết quả: chọn Kết quả (ví dụ Tiếp nhận / Không tiếp nhận; Hợp lệ / Không hợp lệ).
   - Mẫu có hạn: Hạn xử lý.
   - Mẫu có hiệu lực: Hiệu lực từ, Đến (tạm ngừng), Phạm vi ngừng.
   - Mẫu nêu danh sách hoá đơn: thêm từng hoá đơn (Mẫu số, Ký hiệu, Số hoá đơn, Ngày lập, Loại áp dụng, Lý do).
2. Lưu. Chọn thông báo để xem các hoá đơn nêu trên đó ở nửa dưới, đối chiếu với hoá đơn trong phần mềm.
3. Hoá đơn cần rà soát (01/TB-RSĐT): rà soát, lập hoá đơn điều chỉnh / thay thế nếu sai. Sau đó bấm "Lập 04/SS giải trình" — phần mềm tạo bản nháp 04/SS; nhập nội dung giải trình và gửi ở màn [[sales/einvoice-error-notices]].
4. Thông báo khác cần xử lý: làm xong bấm "Đã xử lý", ghi Ngày xử lý và "Đã xử lý thế nào".
5. "Mở chứng từ" để mở màn gốc của dòng (tờ khai, 04/SS, bảng tổng hợp). Tick "Chỉ chưa xử lý" để lọc.

# Các ô / cột chính
- Mẫu: 01/TB-TNĐT, 01/TB-ĐKĐT, 01/TB-SSĐT, 01/TB-RSĐT, 01/TB-KTDL, 01/TB-BSTT-NNT, 01/TB-NSD, 01/TB-SD, 01/TB-SDPS, 01/TB-KTT, Thông báo khác.
- Hạn xử lý: 01/TB-RSĐT mặc định 02 ngày kể từ ngày nhận; 01/TB-BSTT-NNT nhập theo ngày ghi trên thông báo (bắt buộc). Hiện màu đỏ khi quá hạn.
- Trạng thái: Chưa xử lý, Đã gửi 04/SS, Đã xử lý / ghi nhận.
- Trong phần mềm: hoá đơn tương ứng (chứng từ, khách, trạng thái) hoặc "Không tìm thấy hoá đơn".

# Phần mềm tự kiểm tra
- Ngừng / tạm ngừng sử dụng hoá đơn (01/TB-NSD): từ lúc có hiệu lực, phần mềm chặn phát hành hoá đơn trong phạm vi ngừng. Chặn được bỏ khi ghi thông báo tiếp tục sử dụng (01/TB-SD) có hiệu lực sau đó.
- Thông báo có kết quả không tiếp nhận / không chấp nhận / không hợp lệ giữ trạng thái chưa xử lý cho đến khi bấm "Đã xử lý".
- Cảnh báo số hoá đơn trên thông báo không tìm thấy trong phần mềm (theo ký hiệu mẫu, ký hiệu, số).

# Lưu ý
! Hoá đơn lập trong thời gian bị ngừng sử dụng là hoá đơn không hợp pháp — ghi ngay thông báo ngừng khi nhận được.
- 01/TB-KTT (chuyển sang hoá đơn có mã của cơ quan thuế): thay đổi thông tin trên tờ khai 01/ĐKTĐ-HĐĐT và khai ký hiệu có chữ C.
- Thông báo chưa xử lý cũng hiện ở [[overview/todo]].

# Liên quan
- [[sales/einvoice-problems]], [[sales/einvoices]].`;

export default g;
