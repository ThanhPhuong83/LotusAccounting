/** Hướng dẫn chuẩn — Tổng quan (overview, overview/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['overview'] = `# Màn này dùng để làm gì
Trang đầu khi đăng nhập: các việc cần làm, số dư tiền và công nợ, doanh thu – chi phí 6 tháng gần nhất và các chứng từ mới lập.

# Trước khi bắt đầu
- Cần quyền xem báo cáo. Khung Việc cần làm cần quyền xem chứng từ.
- Số liệu tính theo đơn vị đang chọn, đến hôm nay, chỉ gồm chứng từ đã ghi sổ.

# Các bước thực hiện
1. Có dòng "Có N chứng từ nháp chưa ghi sổ" thì vào chứng từ để ghi sổ — chứng từ nháp chưa vào sổ sách, báo cáo.
2. Xem khung Việc cần làm (6 việc đầu); bấm một việc để mở màn xử lý, "Xem tất cả" để mở [[overview/todo]].
3. Bấm ô số dư để mở sổ chi tiết.
4. Ở biểu đồ, bấm biểu tượng bảng để xem số liệu dạng bảng.
5. Bấm một chứng từ trong "Chứng từ mới lập" để mở chứng từ.

# Các ô / cột chính
- Tiền mặt (111), Tiền gửi ngân hàng (112): số dư đến hôm nay.
- Phải thu khách hàng (131): tổng số dư Nợ của các khách đang còn nợ. Phải trả người bán (331): tổng số dư Có của các nhà cung cấp mình còn nợ. Khoản trả trước không bù trừ vào hai ô này.
- Doanh thu: phát sinh Có TK 511, 515, 711. Chi phí: phát sinh Nợ TK 632, 635, 641, 642, 811, 821. Cả hai không tính bút toán kết chuyển sang 911.
- Chứng từ mới lập: 8 chứng từ lập gần nhất, gồm cả nháp.

# Lưu ý
- Chữ nhỏ quá hoặc to quá: bấm tên mình ở góc phải trên › Cỡ hiển thị, kéo thanh trượt (80–150%, mặc định 100%) hoặc bấm −/+; bấm ô số phần trăm để về 100%. Cỡ lưu trên máy đang dùng, áp cho mọi màn.
- Mở trên điện thoại, máy tính bảng dọc (màn rộng tới 900 px): menu chức năng ẩn đi cho rộng chỗ; bấm nút ☰ ở góc trái trên để mở, chọn chức năng thì menu tự đóng, chạm ra ngoài hoặc bấm ‹ để đóng. Nút chọn phân hệ (Tất cả, Kế toán, DMS…) nằm ở đầu menu.

# Liên quan
- [[overview/flow]], [[overview/approvals]].`;

g['overview/todo'] = `# Màn này dùng để làm gì
Danh sách việc tồn đọng, phần mềm tự lập theo số liệu hiện có. Ví dụ: chứng từ chưa ghi sổ, chứng từ chờ duyệt, nợ quá hạn, hoá đơn mua đến hạn trả, hạn nộp thuế, hoá đơn điện tử lỗi, sao kê chưa khớp, chứng từ định kỳ đến hạn, việc khoá sổ, bảo trì, kiểm kê…

# Trước khi bắt đầu
- Cần quyền xem chứng từ. Việc của phân hệ chưa dùng hoặc không có số liệu sẽ không hiện.

# Các bước thực hiện
1. Đọc từ trên xuống, ưu tiên việc màu đỏ.
2. Bấm vào một việc để mở đúng màn xử lý.
3. Xử lý xong bấm biểu tượng tải lại — việc đã hết sẽ tự biến mất.

# Các ô / cột chính
- Màu đỏ: cần làm ngay (ví dụ nợ quá hạn, hạn nộp thuế trong 3 ngày, hoá đơn điện tử lỗi, chờ duyệt quá 3 ngày). Màu vàng: nên làm trong tuần. Màu xanh: nhắc việc.
- Mỗi việc ghi số lượng, chi tiết (ví dụ chứng từ cũ nhất, khách nợ nhiều nhất) và số tiền nếu có.
- Không còn việc nào thì hiện "Không có việc tồn đọng".

# Lưu ý
- Danh sách không lưu riêng mà tính lại mỗi lần mở; không cần đánh dấu xong.
- Chuông thông báo ở góc phải trên cũng hiện các việc này (nhóm "Việc của đơn vị"), cùng những việc của riêng bạn (nhóm "Của bạn"): chứng từ chờ bạn duyệt, kết quả chứng từ bạn đã gửi, góp ý có trả lời, việc chăm sóc khách hàng đến hạn.
- Số trên chuông là số thông báo chưa đọc; chấm nhỏ nghĩa là đã đọc hết nhưng còn việc chưa xử lý. Bấm một mục để mở chỗ xử lý, bấm hai dấu tích để đánh dấu tất cả đã đọc.
- Đã đọc không có nghĩa là xong: việc chỉ biến mất khi đã xử lý. Số lượng tăng thêm thì việc đó thành chưa đọc lại.
- Chuông tự cập nhật mỗi phút; nhóm "Việc của đơn vị" có thể chậm tối đa 5 phút — bấm Tải lại để tính ngay.
- Người bị giới hạn phạm vi dữ liệu không thấy nhóm "Việc của đơn vị". Việc mà bạn không có quyền mở màn xử lý cũng không hiện trên chuông.

# Liên quan
- [[overview]], [[overview/approvals]].`;

g['overview/approvals'] = `# Màn này dùng để làm gì
Duyệt hoặc từ chối chứng từ, đề nghị thu / chi, đơn hàng, báo giá, đề nghị mua đã được gửi duyệt; theo dõi những gì mình đã gửi và thu hồi khi cần.

# Trước khi bắt đầu
- Quy trình phê duyệt (loại chứng từ, mức tiền, các cấp, người duyệt) khai ở [[sys/approval-rules]].
- Người lập gửi duyệt ngay trên chứng từ / đề nghị / đơn hàng.
- Vắng mặt thì uỷ quyền ở [[overview/approval-delegations]].

# Các bước thực hiện
1. Chọn "Chờ tôi duyệt", "Tôi đã gửi" hoặc "Tất cả".
2. Chọn một dòng, bấm "Mở chứng từ" (hoặc bấm đúp) để xem chứng từ.
3. Bấm Duyệt (có thể ghi ý kiến) hoặc Từ chối (bắt buộc ghi lý do).
4. Duyệt nhiều: ở "Chờ tôi duyệt" tick các dòng (hoặc tick Tất cả), bấm "Duyệt N mục" / "Từ chối N mục".
5. Người gửi muốn sửa lại chứng từ đang chờ duyệt: chọn dòng, bấm Thu hồi.

# Các ô / cột chính
- Số tiền gửi duyệt: số tiền lúc gửi. Số tiền hiện tại tô vàng khi chứng từ đã bị sửa tăng tiền sau khi gửi.
- Cấp đang chờ: cấp hiện tại / tổng số cấp, tên cấp, người duyệt; ghi "bạn duyệt thay …" khi bạn được uỷ quyền.
- Đã chờ: thời gian cấp hiện tại đã chờ, tô vàng khi quá hạn theo cấu hình nhắc duyệt quá hạn.
- Trạng thái: Chờ duyệt, Đã duyệt, Từ chối, Đã thu hồi.
- Tự ghi sổ: quy trình có tự ghi sổ chứng từ khi duyệt xong cấp cuối.

# Phần mềm tự kiểm tra
- Người gửi duyệt không tự duyệt / từ chối chứng từ của mình.
- Chỉ người duyệt của cấp đang chờ (hoặc người được họ uỷ quyền) mới duyệt được.
- Chứng từ đã sửa tăng số tiền sau khi gửi thì không duyệt được — người lập phải thu hồi rồi gửi lại.
- Duyệt xong một cấp thì chuyển sang cấp sau; duyệt xong cấp cuối mà quy trình có tự ghi sổ thì phần mềm ghi sổ luôn. Ghi sổ không được (ví dụ hoá đơn bán vượt hạn mức nợ ở chế độ chặn — [[ar/credit]]) thì báo lỗi, chứng từ vẫn ở trạng thái đã duyệt, chưa ghi sổ.
- Mỗi lần duyệt nhiều tối đa 500 mục.

# Lưu ý
- Chỉ người gửi (hoặc quản trị) có quyền sửa chứng từ mới thu hồi được.
- Chuông thông báo ở góc phải trên báo cho người duyệt khi có chứng từ chờ mình, và báo cho người gửi khi chứng từ được duyệt hoặc bị từ chối (kèm lý do) trong 14 ngày gần nhất. Gửi duyệt lại thì thông báo kết quả lần trước tự hết.

# Liên quan
- [[overview/todo]] (nhắc chứng từ chờ duyệt).`;

g['overview/approval-delegations'] = `# Màn này dùng để làm gì
Uỷ quyền cho người khác duyệt thay trong thời gian mình vắng (nghỉ phép, công tác).

# Trước khi bắt đầu
- Người duyệt thay phải là người dùng đang hoạt động và được vào đơn vị này.
- Bạn tự uỷ quyền cho mình; quản trị lập được uỷ quyền thay cho người khác.

# Các bước thực hiện
1. Bấm "Uỷ quyền duyệt".
2. Người uỷ quyền (vắng) mặc định là bạn. Chọn Người duyệt thay, ghi Từ ngày, Đến ngày, Ghi chú (ví dụ nghỉ phép). Lưu.
3. Về sớm hoặc đổi người: chọn dòng, bấm "Huỷ uỷ quyền".

# Các ô / cột chính
- Trạng thái: Đang hiệu lực, Sắp tới, Đã hết hạn (dòng mờ).
- Người lập: người đã tạo uỷ quyền.

# Phần mềm tự kiểm tra
- Không tự uỷ quyền cho chính mình. Ngày kết thúc không trước ngày bắt đầu và không ở quá khứ. Mỗi lần uỷ quyền tối đa một năm.
- Cùng một người uỷ quyền và cùng một người duyệt thay thì các khoảng ngày không được trùng nhau.
- Chỉ người uỷ quyền hoặc quản trị huỷ được.

# Lưu ý
- Trong khoảng ngày uỷ quyền, người duyệt thay duyệt / từ chối được mọi cấp mà người uỷ quyền được duyệt, kể cả cấp giao qua vai trò. Nhật ký duyệt ghi "thay cho".
- Người uỷ quyền vẫn tự duyệt được trong thời gian đó.
- Người duyệt thay không duyệt thay được chứng từ do chính người uỷ quyền gửi duyệt.

# Liên quan
- [[overview/approvals]], [[sys/approval-rules]].`;

g['overview/flow'] = `# Màn này dùng để làm gì
Sơ đồ dòng chảy chứng từ chính của cả đơn vị: mua hàng nhập kho, bán hàng xuất kho, thu chi tiền và công nợ, cuối kỳ khấu hao, giá thành, thuế, khoá sổ và lập báo cáo tài chính. Mỗi ô là một màn; bấm để mở.

# Các bước của quy trình
1. Mua hàng: đề nghị, báo giá nhà cung cấp, đặt hàng, nhận hoá đơn, nhập kho — chi tiết ở [[purchase/flow]].
2. Kho: nhập, xuất, kiểm kê, tính giá — [[inventory/flow]].
3. Bán hàng: báo giá, đơn hàng, giao hàng, hoá đơn — [[sales/flow]].
4. Tiền và công nợ: thu khách hàng, trả nhà cung cấp — [[cash/flow]], [[ar/flow]], [[ap/flow]].
5. Cuối kỳ: khấu hao, giá thành, thuế, khoá sổ — [[assets/flow]], [[costing/flow]], [[tax/flow]], [[gl/flow]].
6. Báo cáo tài chính: [[gl/fs-b01]], [[gl/fs-b02]], [[gl/fs-b03]], [[gl/trial-balance]].

# Lưu ý
- Ô mờ là màn bạn chưa được cấp quyền.
- Mỗi phân hệ có sơ đồ chi tiết riêng ở đầu nhóm màn của phân hệ đó.

# Liên quan
- [[overview/todo]], [[overview/approvals]], [[sys/approval-rules]].`;

export default g;
