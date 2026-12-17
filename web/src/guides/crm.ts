/** Hướng dẫn chuẩn — phân hệ Quan hệ khách hàng (crm/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['crm/overview'] = `# Màn này dùng để làm gì
Bức tranh bán hàng trên một trang: cơ hội đang mở, doanh số quy đổi theo xác suất, tỷ lệ thành công, việc chăm sóc hôm nay và phễu theo giai đoạn — để biết nên đẩy ở khâu nào.

# Trước khi bắt đầu
- Đã khai quy trình và giai đoạn ở [[crm/pipelines]] (có sẵn một quy trình mặc định).
- Số liệu lấy từ [[crm/pipeline]] và [[crm/activities]]; người không có quyền xem mọi dữ liệu CRM chỉ thấy phần mình phụ trách (và của thành viên nhóm nếu là trưởng nhóm — xem [[crm/teams]]).

# Các bước thực hiện
1. Chọn Quy trình (khi đơn vị dùng nhiều quy trình).
2. Đọc các ô chỉ số ở đầu trang.
3. Xem phễu theo giai đoạn; bấm "Mở bảng cơ hội →" để xử lý từng cơ hội, "Xem lịch" để mở lịch chăm sóc.

# Các ô / cột chính
- Cơ hội đang mở: số cơ hội chưa kết thúc và tổng giá trị dự kiến.
- Doanh số quy đổi theo xác suất: tổng (giá trị dự kiến × xác suất) của cơ hội đang mở.
- Tỷ lệ thành công 12 tháng: thắng / (thắng + không thành) của cơ hội đóng trong 12 tháng.
- Việc hôm nay / quá hạn: hoạt động chăm sóc chưa xong đến hạn hôm nay và đã quá hạn.
- TB … ngày ở mỗi giai đoạn: số ngày bình quân cơ hội nằm ở giai đoạn đó (12 tháng). Giai đoạn có số ngày lớn nhất là chỗ cần thúc.

# Lưu ý
- Màn chỉ để xem; mọi thay đổi làm ở bảng cơ hội.

# Liên quan
- [[crm/performance]], [[crm/targets]].`;

g['crm/leads'] = `# Màn này dùng để làm gì
Tiếp nhận và sàng lọc khách tiềm năng (người hỏi hàng, danh sách hội chợ, khách từ website…) trước khi họ thành khách hàng trong danh mục — tránh làm bẩn danh mục bằng những liên hệ chưa chắc chắn.

# Trước khi bắt đầu
- Quyền: xem CRM để mở; sửa CRM để thêm, sửa, phân bổ, chuyển thành khách.
- Người không có quyền xem mọi dữ liệu CRM chỉ thấy khách tiềm năng mình phụ trách (trưởng nhóm thấy thêm của thành viên).

# Các bước thực hiện
1. Bấm "Khách tiềm năng mới"; ghi Tên công ty hoặc Người liên hệ, Điện thoại, Email, Nguồn, Nhu cầu, Giá trị dự kiến, Người phụ trách. Lưu.
2. Khi rời ô MST, điện thoại hoặc email, phần mềm tìm trùng trong khách tiềm năng, khách hàng và người liên hệ — xem danh sách trùng trước khi lưu.
3. Ghi lại từng lần liên hệ ở khung hoạt động (gọi điện, gặp mặt, email, việc cần làm, ghi chú; có Hẹn lúc).
4. Cập nhật trạng thái bằng các nút: Đã liên hệ → Đủ điều kiện; không phù hợp thì Loại (ghi lý do); Mở lại nếu cần.
5. Khi khách thật sự quan tâm: "Chuyển thành khách hàng".
   - Chọn "Tạo khách hàng mới" hoặc "Gắn vào khách hàng có sẵn" (phần mềm gợi ý từ các bản trùng).
   - Tuỳ chọn: thêm người này làm người liên hệ của khách; "Tạo cơ hội bán hàng" (Tên cơ hội, Giá trị dự kiến, Dự kiến chốt).
6. Phân bổ hàng loạt: tick các dòng, chọn "Phân bổ cho…" rồi bấm "Phân bổ N khách".

# Các ô / cột chính
- Trạng thái: Mới, Đã liên hệ, Đủ điều kiện, Loại, Đã chuyển thành khách.
- Lọc mặc định "Đang xử lý" (chưa loại, chưa chuyển); chọn Tất cả để xem hết.
- Hẹn tiếp: lần hẹn gần nhất chưa làm. Khách hàng: khách đã tạo / gắn khi chuyển.

# Phần mềm tự kiểm tra
- Cảnh báo trùng theo MST, điện thoại, email.
- Khách tiềm năng đã chuyển thành khách thì khoá, không sửa được; hoạt động của họ chuyển theo sang khách hàng / cơ hội.

# Lưu ý
- Khách tiềm năng chưa phải đối tượng kế toán: không lập được chứng từ cho họ cho đến khi chuyển thành khách hàng.

# Liên quan
- [[crm/pipeline]], [[crm/customers]], [[crm/campaigns]].`;

g['crm/pipeline'] = `# Màn này dùng để làm gì
Theo dõi từng cơ hội bán hàng qua các giai đoạn đến khi thành công hoặc không thành; lập báo giá, đơn đặt hàng ngay từ cơ hội và ghi lịch chăm sóc.

# Trước khi bắt đầu
- Quy trình, giai đoạn, xác suất theo giai đoạn khai ở [[crm/pipelines]].
- Muốn lập báo giá / đơn hàng từ cơ hội: cơ hội phải gắn khách hàng trong danh mục và bạn có quyền sửa chứng từ.

# Các bước thực hiện
1. Bấm "Cơ hội mới"; ghi Tên cơ hội (bắt buộc), chọn Khách hàng (đã có trong danh mục) hoặc ghi Tên công ty / Người liên hệ / Điện thoại / Email nếu là khách mới; Nguồn, Giai đoạn, Giá trị dự kiến, Dự kiến chốt, Người phụ trách. Lưu.
2. Khách mới chưa có trong danh mục: bấm "Tạo khách hàng" trong hộp cơ hội để tạo luôn.
3. Chuyển giai đoạn: ở chế độ Bảng kéo thẻ sang cột giai đoạn mới; hoặc mở cơ hội và chọn Giai đoạn.
4. Ghi hoạt động chăm sóc ở khung "Hoạt động chăm sóc": chọn loại, Nội dung, Hẹn lúc, Người thực hiện, bấm Thêm; tick khi đã làm.
5. Lập báo giá (QT) hoặc Lập đơn đặt hàng (SO) từ hộp cơ hội; sau đó cơ hội hiện liên kết "Báo giá X" / "Đơn X".
   - Gắn báo giá: cơ hội tự sang giai đoạn gửi báo giá (mã proposal) nếu quy trình có giai đoạn này và cơ hội đang ở giai đoạn trước đó.
   - Gắn đơn đặt hàng: cơ hội tự chuyển Thành công.
6. Kết thúc: bấm Thành công, hoặc Không thành (ghi lý do). Cần làm lại thì Mở lại.

# Các ô / cột chính
- Xác suất (%): để trống thì lấy theo giai đoạn. Giá trị quy đổi = Giá trị dự kiến × Xác suất.
- Đứng yên: chỉ hiện (màu đỏ) khi cơ hội nằm ở giai đoạn hiện tại quá số ngày "Cảnh báo đứng yên" của giai đoạn.
- Hẹn tiếp: lần hẹn gần nhất chưa làm, đỏ khi đã quá hạn.
- Đơn hàng: đơn đặt hàng lập từ cơ hội.
- Bộ lọc: tìm theo tên / mã / khách; "Gồm cơ hội đã đóng"; theo người phụ trách; theo quy trình; chuyển giữa Bảng và Danh sách.

# Phần mềm tự kiểm tra
- Không xoá được cơ hội đã có đơn hàng.
- Lập đơn đặt hàng từ báo giá đang gắn cơ hội: báo giá chuyển hoàn thành, cơ hội gắn sang đơn mới và tự chuyển Thành công.

# Lưu ý
- Lý do không thành được tổng hợp ở [[crm/performance]] — ghi rõ để phân tích.
- Người không có quyền xem mọi dữ liệu CRM chỉ thấy cơ hội mình phụ trách (trưởng nhóm thấy thêm của thành viên).

# Liên quan
- [[crm/overview]], [[crm/activities]], [[crm/customer360]], [[crm/targets]].`;

g['crm/cases'] = `# Màn này dùng để làm gì
Tiếp nhận và xử lý yêu cầu, khiếu nại, bảo hành, đổi trả của khách theo hạn phản hồi / hạn giải quyết (SLA); ghi lại toàn bộ trao đổi và mức hài lòng.

# Trước khi bắt đầu
- Hạn phản hồi / giải quyết theo mức ưu tiên khai ở "Chính sách SLA" (cần quyền quản trị). Mặc định (giờ phản hồi / giờ giải quyết): Khẩn cấp 1 / 8, Cao 4 / 24, Bình thường 8 / 72, Thấp 24 / 168.
- Quyền: xem CRM để mở; sửa CRM để lập và xử lý phiếu.

# Các bước thực hiện
1. Bấm "Phiếu mới"; ghi Tiêu đề (bắt buộc), chọn Khách hàng và Người liên hệ (hoặc ghi Người yêu cầu, Điện thoại, Email), Phân loại, Mức ưu tiên, Kênh tiếp nhận, Người xử lý, Nội dung. Lưu.
2. Người xử lý bấm Nhận xử lý.
3. Trao đổi ở khung "Trao đổi và lịch sử": gõ nội dung, bấm Ghi. Tick "Ghi chú nội bộ" với nội dung khách không được xem.
4. Cần khách bổ sung thì bấm Chờ khách; có phản hồi thì Tiếp tục xử lý.
5. Xong: bấm "Đã giải quyết" và ghi Cách giải quyết. Sau đó Đóng phiếu (hoặc Mở lại nếu khách chưa đồng ý).
6. Ghi mức hài lòng 1–5 sao khi phiếu đã giải quyết hoặc đã đóng.
7. Phiếu không cần xử lý: "Huỷ phiếu" (ghi lý do).

# Các ô / cột chính
- Phân loại: Khiếu nại, Yêu cầu hỗ trợ, Bảo hành / sửa chữa, Đổi trả hàng, Hỏi thông tin, Góp ý, Khác.
- Phản hồi: Đúng hạn / Trễ hạn / Quá hạn / Còn hạn — so lần trả lời đầu tiên với hạn phản hồi.
- Chỉ số đầu trang: Đang mở; Quá hạn phản hồi / giải quyết; Giải quyết đúng hạn (30 ngày); Hài lòng TB (90 ngày).

# Phần mềm tự kiểm tra
- Chuyển trạng thái theo đúng trình tự: Mới → Đang xử lý / Chờ khách / Đã giải quyết / Huỷ; Đã giải quyết → Đã đóng hoặc mở lại Đang xử lý; Đã đóng và Đã huỷ là trạng thái cuối.
- Đã giải quyết phải có cách giải quyết; huỷ phải có lý do.

# Lưu ý
! Lần phản hồi đầu tiên là trao đổi đầu tiên KHÔNG đánh dấu nội bộ — ghi chú nội bộ không tính là đã phản hồi khách.
- Hạn tính theo giờ lịch kể từ lúc tiếp nhận: không dừng khi chờ khách, không trừ ngoài giờ làm việc.
- Hạn của phiếu cố định khi tiếp nhận; sửa chính sách SLA chỉ áp dụng cho phiếu mới.

# Liên quan
- [[crm/customer360]], [[crm/care-rules]] (tạo việc chăm sóc sau khi giải quyết phiếu).
- Khiếu nại về lỗi sản phẩm: mở phiếu, bấm Lập phiếu không phù hợp để ghi nguyên nhân, việc khắc phục ở [[inventory/ncr]].`;

g['crm/customer360'] = `# Màn này dùng để làm gì
Xem toàn bộ quan hệ với một khách trên một trang: doanh số, công nợ, cơ hội, phiếu yêu cầu, chăm sóc và dòng thời gian mọi sự kiện — để chuẩn bị trước khi gặp hoặc gọi khách.

# Trước khi bắt đầu
- Khách có trong [[crm/customers]].
- Một số loại sự kiện cần thêm quyền: chứng từ, đơn hàng, hợp đồng, bảo hành cần quyền xem chứng từ; nhắc nợ cần quyền xem báo cáo. Thiếu quyền thì phần đó ẩn và có ghi chú.

# Các bước thực hiện
1. Chọn Khách hàng; chọn khoảng "Xem lại" 3 / 6 / 12 / 24 / 60 tháng.
2. Đọc phần đầu: tên, hạng khách, nhóm, MST, liên lạc, hạn thanh toán, hạn mức nợ.
3. Đọc các ô chỉ số; lọc dòng thời gian theo loại sự kiện bằng các nút phía trên.
4. Bấm vào một sự kiện để mở chứng từ / cơ hội / phiếu tương ứng.
5. Khách báo vấn đề: bấm "Phiếu yêu cầu" để lập phiếu ngay cho khách này.

# Các ô / cột chính
- Doanh số 12 tháng: doanh thu thuần, số lần mua, tăng / giảm so với 12 tháng trước.
- Đang nợ: số dư phải thu; đỏ khi vượt hạn mức nợ.
- Mua gần nhất; Cơ hội đang mở (kèm giá trị quy đổi theo xác suất); Phiếu yêu cầu đang mở (số quá hạn, mức hài lòng bình quân).
- Hạng khách: theo cách tính ở [[crm/segments]].

# Lưu ý
- Khi khách có quá nhiều sự kiện, màn chỉ hiện các sự kiện gần nhất — giảm số tháng để xem đủ.

# Liên quan
- [[crm/contacts]], [[crm/pipeline]], [[crm/cases]].`;

g['crm/targets'] = `# Màn này dùng để làm gì
Giao chỉ tiêu doanh số theo tháng / quý / năm cho cả đơn vị, nhân viên bán hàng, người phụ trách hoặc nhóm; theo dõi tiến độ, dự báo cuối kỳ và dự báo từ cơ hội đang mở.

# Trước khi bắt đầu
- Giao, sửa, xoá chỉ tiêu cần quyền sửa CRM và quyền xem / sửa mọi dữ liệu CRM.
- Chỉ tiêu theo nhóm cần có nhóm ở [[crm/teams]].

# Các bước thực hiện
1. Chọn Năm, lọc Kỳ nếu cần.
2. Bấm "Giao chỉ tiêu": chọn Năm, Kỳ (Tháng / Quý / Năm), Số kỳ, Thước đo, Giao cho và đối tượng, ghi Chỉ tiêu (đồng), Ghi chú. Lưu.
3. Theo dõi bảng; bấm đúp một dòng để sửa hoặc Xoá.
4. Xem khung "Dự báo từ cơ hội đang mở", chọn 3 / 6 / 12 tháng tới.

# Các ô / cột chính
- Thước đo:
  - Doanh thu thuần: hoá đơn bán hàng trừ hàng bán bị trả lại / giảm giá đã ghi sổ trong kỳ, theo ngày ghi sổ, chưa gồm thuế GTGT. Giao được cho cả đơn vị hoặc nhân viên bán hàng (theo ô Nhân viên bán hàng trên chứng từ).
  - Giá trị cơ hội thắng: tổng giá trị dự kiến của cơ hội chuyển sang Thành công trong kỳ. Giao được cho cả đơn vị, người phụ trách hoặc nhóm (gồm trưởng nhóm và thành viên).
- % đạt: thanh tiến độ; vạch dọc là tiến độ thời gian của kỳ. Dòng tô màu khi % đạt thấp hơn tiến độ thời gian.
- Kế hoạch đến nay: chỉ tiêu chia đều theo ngày đến hôm nay.
- Dự báo theo tốc độ: nếu giữ tốc độ hiện tại thì cuối kỳ đạt bao nhiêu.
- Thực hiện + pipeline: cộng thêm cơ hội đang mở có ngày dự kiến chốt trong kỳ × xác suất.
- Còn thiếu: chỉ tiêu trừ thực hiện.
- Dự báo: theo tháng — số cơ hội, giá trị mở, giá trị có trọng số, đã thắng; kèm số cơ hội đã quá hạn chốt và chưa có ngày chốt.

# Lưu ý
- Cơ hội chưa ghi Dự kiến chốt không vào dự báo theo tháng — nhắc người phụ trách ghi ngày.

# Liên quan
- [[crm/performance]], [[crm/pipeline]].`;

g['crm/campaigns'] = `# Màn này dùng để làm gì
Gửi thư điện tử / tin nhắn quảng cáo hàng loạt cho khách, đúng quy định về thư điện tử và tin nhắn quảng cáo: chỉ gửi cho người đã đồng ý trước, có nhãn quảng cáo, có cách từ chối, giới hạn giờ và số lượng gửi.

# Trước khi bắt đầu
- Thẻ "Cấu hình quảng cáo" (quản trị khai): Nhãn quảng cáo [QC] / [AD]; khung giờ gửi SMS (mặc định 7–22 giờ); số SMS / thư tối đa cho một người nhận trong 24 giờ (mặc định 3); Hướng dẫn từ chối cuối SMS; Tên, Điện thoại, Email, Địa chỉ người quảng cáo; Căn cứ pháp lý. Giá trị mặc định theo văn bản ghi ở ô Căn cứ — khi văn bản thay thế có hiệu lực, quản trị sửa các ngưỡng tại đây.
- Gửi SMS cần khai tên định danh (brandname) và bật kênh ở [[sys/sms]]. Gửi thư cần cấu hình thư đi và máy chủ đã đặt địa chỉ công khai (dùng cho liên kết từ chối).
- Thẻ "Đồng ý nhận quảng cáo": ghi nhận ai đã đồng ý / từ chối.

# Các bước thực hiện
1. Ghi đồng ý: thẻ "Đồng ý nhận quảng cáo" → "Ghi đồng ý / từ chối": chọn Kênh, ghi Email hoặc Số di động, Trạng thái, Cách thức, Căn cứ (bắt buộc khi đồng ý: số phiếu đăng ký, thời điểm / nội dung tin trả lời, mã cuộc gọi…), Khách hàng nếu có. Ghi.
2. Thẻ "Chiến dịch" → "Chiến dịch mới": ghi Tên chiến dịch, Kênh; với email ghi Chủ đề thư; ghi Nội dung (có thể dùng biến {ten} = tên người nhận, {khach} = khách hàng).
3. Chọn nguồn Người nhận: Người liên hệ của khách, Khách hàng (email / điện thoại trên danh mục), Khách tiềm năng (chỉ khi không lọc nhóm / hạng); lọc theo nhóm khách, hạng khách. Lưu.
4. Bấm "Lập danh sách người nhận"; xem danh sách và cột Đồng ý.
5. Bấm Gửi. Phần mềm gửi theo lượt mỗi phút; muốn chạy lượt ngay bấm "Gửi lượt ngay".
6. Theo dõi các cột Đã gửi, Chờ, Bỏ qua, Lỗi; cần dừng thì Tạm dừng (bấm Gửi để tiếp), hoặc Huỷ.

# Các ô / cột chính
- Trạng thái chiến dịch: Nháp, Đang gửi, Tạm dừng, Đã gửi xong, Đã huỷ.
- Trạng thái người nhận: Chờ gửi, Đã gửi, Lỗi, Bỏ qua (kèm lý do).
- Ghi chú: lý do chiến dịch bị tạm dừng (thiếu cấu hình).
- Đồng ý: cách thức — đồng ý sau tin nhắn đăng ký đầu tiên; khai trên mẫu đăng ký giấy / web / ứng dụng / mạng xã hội; gọi điện / nhắn tổng đài; phần mềm hỗ trợ đăng ký. Từ chối: qua liên kết trong thư, thư điện tử, tin nhắn, điện thoại, khách yêu cầu trực tiếp.

# Phần mềm tự kiểm tra
- Kiểm đồng ý ngay lúc gửi: người đã từ chối hoặc chưa có đồng ý bị Bỏ qua, có ghi lý do.
- Nhãn quảng cáo tự thêm đầu tin SMS / đầu chủ đề thư; phần từ chối tự thêm cuối tin / thư; thư có thêm thông tin người quảng cáo.
- SMS chỉ gửi trong khung giờ; mỗi người nhận không quá số tin / thư cho phép trong 24 giờ — phần còn lại chuyển sang lượt sau.
- SMS tối đa 320 ký tự (chưa gồm nhãn và hướng dẫn từ chối).
- Thiếu cấu hình bắt buộc (tên định danh, hướng dẫn từ chối, thông tin người quảng cáo, địa chỉ công khai, cấu hình thư) thì chiến dịch tự Tạm dừng và ghi rõ thiếu gì.

# Lưu ý
! Không ghi "đồng ý" khi chưa có căn cứ thật — căn cứ dùng để chứng minh khi bị kiểm tra.
- Lịch sử đồng ý / từ chối được lưu đầy đủ; bấm đúp một dòng ở thẻ Đồng ý để xem. Người nhận bấm liên kết từ chối thì phần mềm tự ghi từ chối.

# Liên quan
- [[crm/segments]], [[crm/contacts]].`;

g['crm/care-rules'] = `# Màn này dùng để làm gì
Khai quy tắc để phần mềm tự tạo việc chăm sóc khách khi có sự kiện: lâu không mua, sau hoá đơn, sắp sinh nhật người liên hệ, sau khi giải quyết phiếu yêu cầu, hợp đồng bán sắp hết hạn.

# Trước khi bắt đầu
- Thêm, sửa, chạy quy tắc cần quyền sửa CRM và quyền xem / sửa mọi dữ liệu CRM.
- Quy tắc sinh nhật cần ngày sinh của người liên hệ ở [[crm/contacts]].

# Các bước thực hiện
1. Bấm "Quy tắc mới"; ghi Tên quy tắc, tick Đang dùng.
2. Chọn Sự kiện kích hoạt và số ngày:
   - Khách không mua hàng: số ngày kể từ lần mua cuối (1–3650).
   - Sau hoá đơn bán hàng: số ngày sau ngày hoá đơn (0–3650).
   - Sinh nhật người liên hệ: số ngày trước sinh nhật (0–60).
   - Sau khi giải quyết phiếu yêu cầu: số ngày sau khi giải quyết (0–365).
   - Hợp đồng bán sắp hết hạn: số ngày trước ngày hết hạn (0–365).
3. Chọn Áp dụng cho nhóm khách (hoặc Tất cả), Áp dụng từ ngày, Loại việc.
4. Ghi Nội dung việc; dùng biến {khach}, {ma_khach}, {lien_he}, {chung_tu} (số hoá đơn / mã phiếu / hợp đồng), {ngay}, {so_ngay}.
5. Chọn Giao việc: Người nhận cố định, hoặc Người phụ trách khách (khi khách chưa có người phụ trách thì giao cho người chọn ở ô bên cạnh). Ghi Hạn làm (0–90 ngày sau khi tạo) và Giờ hẹn. Lưu.
6. Bấm "Xem trước hôm nay" để biết quy tắc sẽ tạo bao nhiêu việc; "Chạy quy tắc này" hoặc "Chạy ngay" (mọi quy tắc đang dùng) để tạo ngay.

# Các ô / cột chính
- Người phụ trách: với phiếu yêu cầu là người xử lý phiếu; sự kiện khác là người phụ trách cơ hội gần nhất của khách.
- Đã tạo, Lần tạo gần nhất: số việc quy tắc đã tạo.
- Bảng "Việc đã tạo tự động gần đây": việc, người làm, hạn, đã xong chưa.

# Phần mềm tự kiểm tra
- Phần mềm tự chạy các quy tắc đang dùng mỗi giờ; mỗi sự kiện chỉ tạo việc một lần.
- Mỗi lần chạy một quy tắc tạo tối đa 500 việc; phần còn lại tạo ở lần sau.

# Lưu ý
- Việc tạo ra nằm ở [[crm/activities]]; người làm được nhắc khi quá hạn.
- Áp dụng từ ngày: chỉ tạo việc cho sự kiện có ngày đến hạn nhắc (ngày sự kiện cộng / trừ số ngày) từ ngày này đến hôm nay — tránh tạo hàng loạt việc cho dữ liệu cũ khi mới bật quy tắc.

# Liên quan
- [[crm/segments]], [[crm/cases]].`;

g['crm/activities'] = `# Màn này dùng để làm gì
Lịch các việc chăm sóc khách (gọi điện, gặp mặt, email, việc cần làm, ghi chú): xem việc chưa xong, việc quá hạn, đánh dấu đã làm.

# Trước khi bắt đầu
- Hoạt động được thêm trong hồ sơ cơ hội ([[crm/pipeline]]), khách tiềm năng ([[crm/leads]]), tạo hàng loạt từ [[crm/segments]] hoặc tự tạo bởi [[crm/care-rules]].

# Các bước thực hiện
1. Chọn Chưa xong / Đã xong / Tất cả; tick "Chỉ việc của tôi" để chỉ xem việc mình làm.
2. Làm xong việc nào thì tick ô Xong.
3. Bấm vào Cơ hội để mở hồ sơ cơ hội và ghi tiếp.
4. "Gửi nhắc việc quá hạn": gửi thư nhắc ngay cho người thực hiện các việc đã quá hạn.

# Các ô / cột chính
- Hẹn lúc: đỏ khi đã quá hạn mà chưa xong.
- Loại, Nội dung, Khách hàng, Cơ hội, Người thực hiện.

# Lưu ý
- Máy chủ cũng tự gửi thư nhắc việc quá hạn định kỳ. Nút báo không gửi thư nào khi các việc đã được nhắc rồi hoặc người thực hiện chưa có email.

# Liên quan
- [[crm/overview]].`;

g['crm/segments'] = `# Màn này dùng để làm gì
Tự xếp hạng khách theo lần mua gần nhất, số lần mua và doanh số để biết ai cần giữ, ai sắp rời bỏ; chọn nhóm khách và tạo lịch chăm sóc hàng loạt.

# Trước khi bắt đầu
- Số liệu lấy từ hoá đơn bán hàng và hàng bán bị trả lại đã ghi sổ của khách đang theo dõi.

# Các bước thực hiện
1. Chọn Đến ngày và Kỳ phân tích (3 / 6 / 12 / 24 tháng), bấm Xem.
2. Bấm nút hạng để lọc (di chuột lên nút để xem cách xếp).
3. Tick khách cần chăm sóc, hoặc "Chọn N khách đang lọc".
4. Bấm "Tạo lịch chăm sóc": chọn Loại, Hạn, ghi Nội dung, Ghi chú → Tạo. Mỗi khách được một hoạt động, hạn 9 giờ ngày chọn.
5. Bấm tên khách để mở [[crm/customer360]].

# Các ô / cột chính
- Hạng (xét theo thứ tự, gặp điều kiện đầu tiên thì dừng):
  - Chưa mua: chưa có hoá đơn bán.
  - Đã rời bỏ: trên 180 ngày chưa mua.
  - Có nguy cơ rời bỏ: 91–180 ngày chưa mua.
  - Khách mới: lần mua đầu trong 90 ngày.
  - VIP: thuộc nhóm 20% khách có doanh số cao nhất trong kỳ, có mua trong 90 ngày.
  - Mua thường xuyên: từ 4 lần mua trong kỳ, có mua trong 90 ngày.
  - Bình thường: còn lại, có mua trong 90 ngày.
- Doanh số kỳ này / Kỳ trước: doanh thu thuần chưa gồm thuế GTGT (hoá đơn trừ hàng bán bị trả lại), kỳ trước dài bằng kỳ phân tích.
- Số lần mua: số hoá đơn bán trong kỳ. Bình quân / lần = doanh số / số lần mua.
- Đang nợ: số dư TK 131 đến ngày chọn. Chăm sóc gần nhất: hoạt động đã làm gần nhất. Cơ hội mở.

# Lưu ý
- Ngưỡng 90 / 180 ngày và 20% là cố định trong phần mềm.
- Hạng khách cũng dùng để lọc người nhận ở [[crm/campaigns]].

# Liên quan
- [[crm/activities]], [[crm/care-rules]].`;

g['crm/performance'] = `# Màn này dùng để làm gì
Báo cáo hiệu quả bán hàng trong kỳ theo người phụ trách và theo nguồn khách, kèm tổng hợp lý do không thành công.

# Trước khi bắt đầu
- Số liệu lấy từ cơ hội ở [[crm/pipeline]]; ghi đúng Nguồn và lý do không thành thì báo cáo mới có ý nghĩa.

# Các bước thực hiện
1. Chọn khoảng thời gian (mặc định quý này), bấm xem.
2. Đọc bảng theo người phụ trách, rồi hai bảng Theo nguồn khách và Lý do không thành công.
3. Xuất Excel từ từng bảng khi cần.

# Các ô / cột chính
- Cơ hội mới: tạo trong kỳ. Thắng, Không thành: đóng trong kỳ.
- Tỷ lệ thắng = thắng / (thắng + không thành).
- Giá trị thắng; Ngày chốt bình quân.
- Đang theo, Giá trị kỳ vọng: tính tại thời điểm hiện tại, không theo kỳ.
- Hoạt động đã làm, Hoạt động quá hạn (đỏ khi có).
- Lý do không thành công: số cơ hội và giá trị mất theo từng lý do.

# Liên quan
- [[crm/overview]], [[crm/targets]].`;

g['crm/contacts'] = `# Màn này dùng để làm gì
Danh bạ người liên hệ của khách hàng và nhà cung cấp: chức vụ, vai trò khi mua hàng, điện thoại, email, ngày sinh — dùng khi lập cơ hội, phiếu yêu cầu, chiến dịch và quy tắc sinh nhật.

# Trước khi bắt đầu
- Khách hàng / nhà cung cấp đã có trong danh mục.
- Quyền: xem CRM để mở; sửa CRM để thêm, sửa, xoá.

# Các bước thực hiện
1. Bấm "Người liên hệ mới"; chọn Khách hàng / nhà cung cấp, ghi Họ tên (bắt buộc), Chức vụ, Phòng ban, Vai trò khi mua hàng, Di động, Điện thoại bàn, Email, Ngày sinh, Ghi chú.
2. Tick "Người liên hệ chính" cho người thường liên lạc nhất (hiện dấu sao). Lưu.
3. Người đã nghỉ: bỏ tick "Đang liên hệ" thay vì xoá.
4. Tìm theo tên, khách, email, số điện thoại.

# Các ô / cột chính
- Vai trò khi mua: Người quyết định, Người ảnh hưởng, Người sử dụng, Người kiểm soát / trợ lý, Khác.
- Cơ hội: số cơ hội gắn người này. Hoạt động gần nhất.

# Lưu ý
- Xoá người liên hệ thì cơ hội / hoạt động đang gắn sẽ bỏ gắn.
- Người liên hệ cũng thêm được ngay trong hộp cơ hội (nút Thêm cạnh ô Người liên hệ).

# Liên quan
- [[crm/customer360]], [[crm/campaigns]], [[crm/care-rules]].`;

g['crm/pipelines'] = `# Màn này dùng để làm gì
Khai các quy trình bán hàng (ví dụ bán lẻ, dự án) và giai đoạn của từng quy trình: thứ tự, xác suất thành công, màu, ngưỡng cảnh báo đứng yên.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.

# Các bước thực hiện
1. Chọn quy trình cần sửa. Thêm quy trình mới: ghi Mã (ví dụ DU_AN) và Tên quy trình mới, bấm thêm.
2. Đặt làm mặc định, hoặc tắt / bật quy trình bằng các nút cạnh ô chọn.
3. Sửa giai đoạn trên bảng: Thứ tự, Tên, Xác suất %, Màu, Cảnh báo đứng yên (ngày), Dùng; bấm biểu tượng lưu ở dòng đó.
4. Thêm giai đoạn: ghi mã, tên, xác suất, số ngày ở dòng cuối, bấm thêm.

# Các ô / cột chính
- Loại: Đang mở, Kết thúc — thành công, Kết thúc — không thành.
- Xác suất %: xác suất mặc định của cơ hội ở giai đoạn này (dùng tính giá trị quy đổi).
- Cảnh báo đứng yên: cơ hội nằm ở giai đoạn quá số ngày này hiện cảnh báo trên bảng cơ hội; để trống là không cảnh báo.
- Cơ hội: số cơ hội đang ở giai đoạn.

# Phần mềm tự kiểm tra
- Mã giai đoạn không đổi sau khi tạo (cơ hội lưu theo mã).
- Hai giai đoạn kết thúc Thành công / Không thành có trong mọi quy trình: đổi tên được, không xoá.
- Giai đoạn đang có cơ hội không xoá được — bỏ tick Dùng để không chọn mới. Quy trình đã có cơ hội không xoá được.

# Liên quan
- [[crm/pipeline]], [[crm/overview]].`;

g['crm/teams'] = `# Màn này dùng để làm gì
Khai nhóm bán hàng (trưởng nhóm, thành viên) để phân phạm vi xem dữ liệu và giao chỉ tiêu theo nhóm; chuyển giao toàn bộ khách đang theo khi nhân viên nghỉ hoặc đổi việc.

# Trước khi bắt đầu
- Người dùng đã có trong hệ thống.
- Sửa nhóm và chuyển giao cần quyền xem / sửa mọi dữ liệu CRM.

# Các bước thực hiện
1. Ghi Tên nhóm, chọn Trưởng nhóm, tick Thành viên, tick Đang dùng; bấm "Lưu nhóm".
2. Sửa: bấm biểu tượng người ở dòng nhóm; Xoá: biểu tượng thùng rác.
3. Chuyển giao: chọn "Từ người" và "Sang người", bấm "Chuyển giao".

# Các ô / cột chính
- Phạm vi xem: người không có quyền "Xem / sửa mọi dữ liệu CRM" chỉ thấy cơ hội, khách tiềm năng, việc chăm sóc do mình phụ trách; trưởng nhóm thấy thêm của các thành viên nhóm.

# Lưu ý
! Chuyển giao chuyển cơ hội đang mở, khách tiềm năng chưa chuyển thành khách và việc chăm sóc chưa xong. Dữ liệu đã đóng giữ nguyên người cũ để báo cáo hiệu quả vẫn đúng.

# Liên quan
- [[crm/targets]], [[crm/performance]].`;

g['crm/customers'] = `# Màn này dùng để làm gì
Danh mục khách hàng — cùng một danh mục với phân hệ Bán hàng, mở từ CRM để tiện thêm khách và tra cứu khi chăm sóc. Hướng dẫn đầy đủ các ô xem ở [[ar/customers]].

# Trước khi bắt đầu
- Quyền: xem danh mục để mở; sửa danh mục để thêm, sửa.

# Các bước thực hiện
1. Thêm khách như ở danh mục khách hàng của phân hệ Bán hàng.
2. Khai người liên hệ của khách ở [[crm/contacts]].
3. Xem toàn bộ quan hệ với khách ở [[crm/customer360]].

# Lưu ý
- Khách từ [[crm/leads]] nên dùng "Chuyển thành khách hàng" thay vì thêm tay ở đây — để giữ lịch sử chăm sóc và tránh trùng.
- Nhóm khách dùng để lọc ở [[crm/care-rules]] và [[crm/campaigns]]; hạn mức nợ và hạn thanh toán hiện ở hồ sơ 360°.

# Liên quan
- [[crm/segments]].`;

export default g;
