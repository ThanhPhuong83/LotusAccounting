/** Hướng dẫn chuẩn — phân hệ Dự án (project/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['project/flow'] = `# Màn này dùng để làm gì
Sơ đồ công việc của phân hệ Dự án: khai dự án / vụ việc, lập dự toán chi phí và ngân sách, ghi chứng từ theo vụ việc, rồi theo dõi tiến độ, lãi lỗ và so sánh với ngân sách. Bấm một ô để mở màn tương ứng.

# Các bước của quy trình
1. Khai dự án ở [[project/list]]: mã, khách hàng, giá trị hợp đồng, thời gian.
2. Lập dự toán chi phí cho cả đời dự án ở [[project/estimates]]; ngân sách năm theo tháng ở [[project/budgets]].
3. Khi lập chứng từ (hoá đơn bán, mua, phiếu xuất, phiếu chi…) chọn Vụ việc trên từng dòng — mọi báo cáo dự án lấy số từ đây.
4. Theo dõi ở [[project/progress]] (tiến độ, cảnh báo, kết chuyển giá vốn), [[project/summary]] (lãi lỗ), [[project/budget-compare]] (ngân sách – thực hiện).
5. Hợp đồng xây dựng ghi nhận doanh thu theo phần công việc hoàn thành: [[project/construction]].

# Lưu ý
- Ô mờ là màn bạn chưa được cấp quyền.
- Chứng từ không chọn vụ việc sẽ không vào số liệu của dự án nào.

# Liên quan
- [[project/job-analysis]].`;

g['project/list'] = `# Màn này dùng để làm gì
Danh mục dự án, vụ việc, hợp đồng, công trình — dùng để gắn vào từng dòng hạch toán (ô Vụ việc) rồi xem doanh thu, chi phí, lãi lỗ, tiến độ theo từng dự án. Đây là cùng danh mục với [[gl/jobs]].

# Trước khi bắt đầu
- Khách hàng (chủ đầu tư) có trong [[ar/customers]].
- Quyền: xem danh mục để mở; sửa danh mục để thêm, sửa, xoá.

# Các bước thực hiện
1. Bấm Thêm, ghi Mã, Tên dự án, vụ việc (bắt buộc).
2. Chọn Khách hàng, ghi Người phụ trách, Giá trị hợp đồng.
3. Chọn Trạng thái: Kế hoạch, Đang thực hiện, Hoàn thành, Huỷ.
4. Ghi Ngày bắt đầu, Ngày kết thúc (dùng để cảnh báo quá hạn), Ghi chú; đính kèm hợp đồng ở khung tệp đính kèm. Lưu.

# Các ô / cột chính
- Giá trị hợp đồng: dùng tính % xuất hoá đơn, lãi dự kiến, kết chuyển giá vốn theo tỷ lệ doanh thu.
- Đang sử dụng: bỏ tick thì không còn trong danh sách chọn khi lập chứng từ.

# Phần mềm tự kiểm tra
- Mã không trùng; giá trị hợp đồng không âm; ngày kết thúc sau ngày bắt đầu.
- Vụ việc đã dùng trên chứng từ thì không xoá được — bỏ tick Đang sử dụng.

# Lưu ý
- Ở các báo cáo dự án, trạng thái Kế hoạch hiện là Chuẩn bị.

# Liên quan
- [[project/estimates]], [[project/progress]], [[project/summary]].`;

g['project/estimates'] = `# Màn này dùng để làm gì
Lập dự toán chi phí cho cả đời một dự án theo từng tài khoản chi phí và so ngay với chi phí thực hiện luỹ kế: còn lại bao nhiêu, đã dùng bao nhiêu %. Dự toán là căn cứ cho cảnh báo vượt dự toán, lãi dự kiến và kết chuyển giá vốn theo tỷ lệ doanh thu ở [[project/progress]].

# Trước khi bắt đầu
- Dự án đã có ở [[project/list]], nên có Giá trị hợp đồng.
- Quyền: xem báo cáo để xem; lập ngân sách để sửa và lưu.

# Các bước thực hiện
1. Chọn Dự án (hoặc mở từ nút Dự toán chi phí ở [[project/progress]]).
2. Mỗi dòng chọn Tài khoản chi phí (154, 62x, 63x, 64x, 811), nhập Dự toán, Ghi chú. Bấm Thêm dòng để thêm.
3. Bấm Lưu dự toán. Thanh trên hiện giá trị HĐ, tổng dự toán, lãi dự kiến và % lãi.

# Các ô / cột chính
- Thực hiện luỹ kế: phát sinh của TK đó gắn dự án, không gồm bút toán kết chuyển (KC, giá thành) và phần chuyển dở dang 154 sang giá vốn.
- Còn lại = Dự toán − Thực hiện; % thực hiện > 100 thì dòng tô đỏ.
- Dòng đỏ cuối bảng: chi phí phát sinh ở TK chưa có dự toán.

# Phần mềm tự kiểm tra
- Mỗi TK một dòng; số không âm, không có số lẻ.
- TK tổng hợp (vd 627) gồm mọi TK con: không dự toán cùng lúc TK cha và TK con.

# Lưu ý
- Dự toán ở đây khác ngân sách năm ([[project/budgets]]) và khác dự toán của hợp đồng xây dựng ([[project/construction]]).

# Liên quan
- [[project/progress]], [[project/summary]].`;

g['project/budgets'] = `# Màn này dùng để làm gì
Lập ngân sách năm theo từng tháng cho doanh thu và chi phí (theo tài khoản, có thể chi tiết theo vụ việc, khoản mục phí, bộ phận); đặt mức kiểm soát khi chứng từ làm vượt ngân sách; xem nhật ký những lần vượt.

# Trước khi bắt đầu
- Tài khoản, vụ việc ([[project/list]]), khoản mục phí ([[gl/expense-items]]), mã thống kê bộ phận ([[gl/stat-codes]]) đã khai.
- Quyền: xem báo cáo để mở; lập ngân sách để thêm, sửa, xoá, đổi mức kiểm soát.

# Các bước thực hiện
1. Bấm Thêm. Nhập Năm, Tên; tick Đang dùng để so sánh (mỗi năm một bản đang dùng để so sánh và kiểm soát).
2. Cách nhanh: nhập Tăng trưởng %, bấm Lấy từ năm trước — lấy số thực hiện năm trước × (1 + tăng trưởng).
3. Hoặc từng dòng: chọn Tài khoản (loại 5–8, trừ 911), Vụ việc, Khoản mục phí, Bộ phận nếu cần, Diễn giải, nhập T1 … T12. Nút cuối dòng: chép T1 cho cả năm, chia đều tổng năm cho 12 tháng, xoá dòng.
4. Bấm Lưu.
5. Bấm Kiểm soát khi phát sinh để chọn mức xử lý khi vượt; Nhật ký vượt ngân sách để xem ai đã vượt, lý do.

# Kiểm soát khi phát sinh
- Khi vượt ngân sách: Tắt; Cảnh báo — vẫn lưu được (ghi nhật ký); Chặn — chỉ người có quyền vượt ngân sách lưu được, phải ghi lý do.
- Kỳ kiểm tra: tháng phát sinh, luỹ kế từ đầu năm, hoặc cả năm. Cảnh báo sớm khi đã dùng đến % đặt trước.
- Kiểm tra trên đề nghị mua hàng, đơn mua hàng, đề nghị chi; chỉ các dòng chi phí (không gồm TK loại 5, 7).
- Còn lại = ngân sách kỳ − thực hiện (sổ cái) − cam kết còn mở (đề nghị mua, đơn mua, đề nghị chi chưa thành chứng từ ghi sổ). Số tiền chưa thuế GTGT.

# Phần mềm tự kiểm tra
- Mỗi dòng đủ 12 tháng, không có số lẻ; không trùng TK + vụ việc + khoản mục + bộ phận; tối đa 2.000 dòng.
- Một năm không có hai bản cùng tên.

# Lưu ý
! TK cấp trên (vd 642) gom mọi TK con; chiều để trống ở dòng ngân sách nghĩa là mọi giá trị.
- Dòng Tổng chi không cộng TK loại 5, 7.

# Liên quan
- [[project/budget-compare]], [[purchase/requests]], [[purchase/orders]], [[cash/requests]].`;

g['project/budget-compare'] = `# Màn này dùng để làm gì
So sánh ngân sách với thực hiện cho một khoảng tháng: từng dòng ngân sách có số thực hiện, cam kết còn mở, số còn được chi, chênh lệch, tỷ lệ và đánh giá Đạt / Vượt chi / Chưa đạt.

# Cách xem
1. Chọn Ngân sách (mặc định bản đang dùng của năm nay), Từ tháng, đến.
2. Bảng tự tải. Nhấp đúp dòng có Cam kết còn mở để xem các đề nghị mua, đơn mua, đề nghị chi tạo nên số đó (nhấp đúp tiếp để mở chứng từ).
3. Bấm Excel theo tháng để xuất ngân sách và thực hiện từng tháng.

# Các cột
- TK, Chỉ tiêu (nhãn thu là doanh thu, thu nhập), Vụ việc, Khoản mục phí, Bộ phận.
- Ngân sách, Thực hiện (sổ cái), Cam kết còn mở, Còn được chi (âm tô đỏ).
- Chênh lệch: xanh khi có lợi (doanh thu vượt hoặc chi phí thấp hơn ngân sách), đỏ khi bất lợi.
- Đánh giá: Đạt; Vượt chi (chi phí); Chưa đạt (doanh thu).

# Lưu ý
- Doanh thu, thu nhập tính theo phát sinh Có ròng; chi phí theo phát sinh Nợ ròng.

# Liên quan
- [[project/budgets]], [[project/summary]].`;

g['project/progress'] = `# Màn này dùng để làm gì
Tình hình thực hiện các dự án đến một ngày: thời hạn, doanh thu và % đã xuất hoá đơn so với giá trị hợp đồng, chi phí so với dự toán, dở dang, lãi luỹ kế, lãi dự kiến và cảnh báo. Từ đây mở dự toán và kết chuyển chi phí dở dang sang giá vốn.

# Trước khi bắt đầu
- Dự án có Giá trị hợp đồng, Ngày kết thúc ([[project/list]]) và dự toán ([[project/estimates]]).
- Quyền: xem báo cáo; ghi sổ chứng từ để kết chuyển giá vốn.

# Các bước thực hiện
1. Chọn Đến ngày và trạng thái (mặc định Đang thực hiện). Bảng tự tải.
2. Chọn một dự án; bấm Dự toán chi phí để mở dự toán của dự án đó.
3. Bấm Kết chuyển giá vốn: chọn Ngày, Cách tính:
   - Theo tỷ lệ doanh thu: giá vốn luỹ kế cần có = dự toán × doanh thu luỹ kế / giá trị HĐ; trừ phần đã kết chuyển.
   - Toàn bộ chi phí dở dang (TK 154 của dự án).
4. Xem đề xuất, sửa số Kết chuyển lần này nếu cần, bấm Lập và ghi sổ: phiếu kế toán Nợ 632 / Có 154 gắn dự án.

# Các ô / cột chính
- Còn (ngày) đến ngày kết thúc (âm tô đỏ); % xuất HĐ = doanh thu luỹ kế / giá trị HĐ.
- Chi phí theo dự toán, % dự toán (> 100 tô đỏ); Dở dang (154, 62x); Giá vốn, chi phí; Lãi luỹ kế; Lãi dự kiến = giá trị HĐ − dự toán.
- Cảnh báo: vượt dự toán; doanh thu vượt giá trị hợp đồng; quá hạn (dự án chưa hoàn thành); chi phí đi trước doanh thu từ 20 điểm %.

# Phần mềm tự kiểm tra
- Kết chuyển theo tỷ lệ doanh thu cần giá trị hợp đồng và dự toán.
- Không kết chuyển quá số dư 154 của dự án; số tiền không có số lẻ.

# Lưu ý
! Chi phí 621, 622, 627 của dự án phải được kết chuyển vào 154 (tính giá thành theo vụ việc) trước khi kết chuyển sang 632.

# Liên quan
- [[project/estimates]], [[project/summary]], [[costing/run]].`;

g['project/summary'] = `# Màn này dùng để làm gì
Tổng hợp lãi lỗ theo dự án trong kỳ: doanh thu, giá vốn và chi phí gắn dự án, lãi (lỗ), biên lãi; kèm % đã ghi nhận doanh thu so với giá trị HĐ, so sánh với ngân sách và chi phí dở dang. Nhấp đúp một dự án để xem chi tiết theo tài khoản và từng bút toán.

# Cách xem
1. Chọn kỳ (mặc định cả năm) và trạng thái, bấm Xem.
2. Nhấp đúp dòng: bảng tài khoản (Ngân sách, Thực hiện, Chênh lệch, Tỷ lệ) và danh sách bút toán; bấm số chứng từ để mở.

# Các cột
- Giá trị HĐ, Doanh thu (511, 515, 711), % đã ghi nhận, Giá vốn, chi phí (632, 635, 641, 642, 811), Lãi (lỗ), Biên lãi.
- Chi phí sản xuất (62x): chỉ để xem, không cộng vào lãi lỗ vì sẽ thành giá vốn qua tính giá thành.
- Ngân sách chi phí, Thực hiện (TK có NS), % thực hiện / NS: so trên đúng các TK có lập ngân sách.
- Chi phí dở dang: số dư 154 + 62x chưa kết chuyển.

# Lưu ý
- Chỉ chứng từ đã ghi sổ có chọn vụ việc.

# Liên quan
- [[project/progress]], [[project/job-analysis]], [[project/budget-compare]].`;

g['project/job-analysis'] = `# Màn này dùng để làm gì
Báo cáo phân tích doanh thu – chi phí theo vụ việc: doanh thu thuần, giá vốn, lãi gộp, doanh thu tài chính và thu nhập khác, chi phí, lãi (lỗ), cộng nhóm theo vụ việc, tài khoản, đối tượng, tháng, loại chứng từ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày.
2. Chọn chiều cộng nhóm cấp 1, cấp 2 (mặc định theo vụ việc); sắp xếp, số nhóm đầu nếu cần.
3. Bấm Xem.

# Các chỉ tiêu
- Doanh thu thuần = 511 − 521; Giá vốn = 632; Lãi gộp = doanh thu thuần − giá vốn.
- Doanh thu TC, thu nhập khác = 515, 711; Chi phí TC, bán hàng, QLDN, khác = 635, 641, 642, 811.
- Lãi (lỗ) = lãi gộp + thu nhập khác − chi phí.

# Lưu ý
- Chỉ bút toán có vụ việc; không gồm bút toán kết chuyển cuối kỳ.

# Liên quan
- [[project/summary]], [[project/progress]].`;

g['project/construction'] = `# Màn này dùng để làm gì
Hợp đồng xây dựng ghi nhận doanh thu, giá vốn theo phần công việc hoàn thành (chuẩn mực kế toán số 15): thiết lập trên hợp đồng bán và vụ việc công trình, quản lý các lần dự toán, khoản thay đổi / thưởng / bồi thường chờ chấp thuận, rồi từng kỳ tính tỷ lệ hoàn thành và lập phiếu kế toán phần chênh lệch luỹ kế. Theo dõi phải thu / phải trả theo tiến độ kế hoạch (dư Nợ / Có TK 337).

# Trước khi bắt đầu
- Hợp đồng bán đã có ở [[sales/contracts]]; vụ việc công trình ở [[project/list]].
- Chi phí 621, 622, 623, 627 ghi vụ việc và đã kết chuyển vào 154 trước khi ghi nhận kỳ.
- Thanh toán theo tiến độ kế hoạch: hoá đơn ghi Nợ 131 / Có 337 (+ 3331) có vụ việc của hợp đồng.
- Quyền: sửa chứng từ để thiết lập, dự toán, khoản thay đổi; ghi sổ chứng từ để ghi nhận kỳ, chấp thuận, xoá kỳ.

# Các bước thực hiện
1. Bấm Thiết lập hợp đồng: chọn Hợp đồng bán, Vụ việc (công trình), Cách thanh toán (theo tiến độ kế hoạch, hoặc theo khối lượng thực hiện khách hàng xác nhận), Phương pháp xác định phần hoàn thành (tỷ lệ chi phí, đánh giá phần công việc, tỷ lệ khối lượng). Kiểm TK doanh thu (5112), TK thanh toán theo tiến độ (337), TK dở dang (154), TK giá vốn (632). Nhập số liệu luỹ kế trước khi dùng phần mềm nếu có.
2. Chọn hợp đồng, thẻ Dự toán: bấm Lần dự toán — Hiệu lực từ ngày, Doanh thu hợp đồng ban đầu, Tổng chi phí dự toán, Căn cứ (ít nhất 10 ký tự).
3. Thẻ Khoản thay đổi: thêm thay đổi theo yêu cầu khách hàng, tiền thưởng, khoản bồi thường. Người khác (không phải người lập) chuột phải chọn Chấp thuận / không chấp thuận, ghi Ngày và Căn cứ.
4. Thẻ Kỳ ghi nhận: bấm Ghi nhận kỳ, chọn Đến ngày (cuối kỳ), Kết quả hợp đồng ước tính được đáng tin cậy hay không, số theo phương pháp (chi phí loại trừ / % đánh giá / khối lượng đã hoàn thành), Căn cứ. Bấm Xem trước để xem tính toán, phiếu sẽ lập, cảnh báo; rồi Ghi nhận, lập phiếu.

# Cách tính
- Doanh thu, giá vốn kỳ này = luỹ kế đến cuối kỳ − luỹ kế kỳ trước; phiếu kế toán: Nợ 337 / Có 511 (chỉ thanh toán theo tiến độ kế hoạch), Nợ 632 / Có 154; số âm thì đảo vế.
- Thanh toán theo khối lượng thực hiện: doanh thu theo hoá đơn, chỉ ghi nhận giá vốn.
- Không ước tính được đáng tin cậy: giá vốn = toàn bộ chi phí đã phát sinh; doanh thu = chi phí có khả năng thu hồi (để trống = bằng chi phí đã phát sinh), thanh toán theo khối lượng thì vẫn theo hoá đơn.
- Khoản thay đổi chỉ cộng vào doanh thu hợp đồng khi đã chấp thuận.

# Phần mềm tự kiểm tra
- Phải có dự toán hiệu lực đến ngày cuối kỳ; tỷ lệ chi phí vượt 100% thì phải điều chỉnh dự toán trước.
- Dự toán mới chỉ có hiệu lực sau kỳ ghi nhận cuối (không sửa kỳ trước).
- Chỉ xoá được kỳ ghi nhận cuối cùng; sau khi có kỳ ghi nhận chỉ sửa được trạng thái, TK chi phí trực tiếp, đơn vị khối lượng, ghi chú.
- Một hợp đồng / vụ việc chỉ gắn một thiết lập.

# Lưu ý
! Cột Lưu ý báo: chi phí kỳ đã ghi nhận đã đổi, phiếu ghi nhận bị xoá, khoản chờ chấp thuận, lỗ dự kiến — xử lý trước khi khoá sổ.
! Lỗ dự kiến: chuẩn mực 15 không quy định trích trước; nếu chính sách đơn vị ghi nhận ngay thì lập bút toán riêng.
- Nút Excel xuất danh sách hợp đồng đến ngày đang xem.

# Liên quan
- [[project/progress]], [[gl/fs-b01]].`;

export default g;
