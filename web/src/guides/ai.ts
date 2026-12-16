/** Hướng dẫn chuẩn — phân hệ Trợ lý AI (ai/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['ai/assistant'] = `# Màn này dùng để làm gì
Hỏi trợ lý AI về số liệu kế toán bằng tiếng Việt thường ngày, ví dụ "doanh thu tháng này so với tháng trước", "khách nào nợ quá hạn nhiều nhất". Trợ lý tự tra số liệu trong phần mềm theo quyền của bạn rồi trả lời. Nếu quản trị bật, trợ lý còn đề xuất được chứng từ nháp, danh mục, việc CRM để bạn duyệt.

# Trước khi bắt đầu
- Cần quyền dùng trợ lý AI. Quản trị đã cấu hình nhà cung cấp và bật chức năng AI ở [[ai/admin]]. Nếu chưa, ô nhập ghi "Trợ lý chưa sẵn sàng".
- Mỗi người có hạn mức token mỗi tháng; dòng ghi chú cuối màn cho biết đã dùng bao nhiêu.

# Các bước thực hiện
1. Bấm "Hội thoại mới" (hoặc bấm một câu hỏi gợi ý).
2. Gõ câu hỏi, Enter để gửi (Shift+Enter để xuống dòng). Trợ lý hiện "Đang tra số liệu…" rồi trả lời. Bấm nút dừng để ngừng trả lời; phần đã viết được giữ lại.
3. Bấm vào khung tra cứu dưới câu trả lời để xem trợ lý đã dùng công cụ nào, với điều kiện gì.
4. Hỏi tiếp trong cùng hội thoại để đào sâu. Mở lại hội thoại cũ ở cột trái; xoá bằng biểu tượng thùng rác.
5. Đề xuất của trợ lý (lập chứng từ nháp, thêm danh mục, tạo việc chăm sóc, phiếu yêu cầu…): xem thẻ đề xuất rồi bấm Duyệt hoặc Từ chối. Nút "N đề xuất chờ bạn duyệt" gom mọi đề xuất chưa xử lý.
6. "Lịch hỏi định kỳ" (khi quản trị cho phép):
   - Đặt Tên lịch, Tần suất (hằng ngày / tuần / tháng), Giờ, Câu hỏi.
   - Chọn có gửi email kết quả cho bạn không.
   - Mỗi lần chạy tạo một hội thoại "[Lịch] …".

# Các ô / cột chính
- Dòng ghi chú cuối màn ghi:
  - nhà cung cấp và mô hình đang dùng; có che thông tin nhận diện hay không;
  - số token đã dùng trong tháng / hạn mức;
  - số tài liệu trong kho kiến thức;
  - số công cụ tra cứu bạn dùng được theo quyền.

# Phần mềm tự kiểm tra
- Trợ lý chỉ dùng công cụ tra cứu mà bạn có quyền tương ứng.
- Trợ lý không tự lập, không ghi sổ: đề xuất chỉ thực hiện khi bạn bấm Duyệt. Lúc duyệt, phần mềm kiểm lại quyền của bạn và các giới hạn quản trị đặt. Đề xuất quá hạn thì hết hiệu lực.
- Chứng từ lập từ đề xuất là bản nháp; ghi sổ vẫn làm trên màn chứng từ.
- Lịch hỏi chạy bằng quyền hiện tại của bạn và không tự duyệt đề xuất. Bạn mất quyền dùng trợ lý hoặc bị khoá thì lịch tự tạm dừng.
- Câu hỏi chứa từ khoá bị quản trị chặn sẽ bị từ chối, không gửi tới AI.

# Hộp chat hướng dẫn (nút tròn góc phải dưới, có trên mọi màn)
Hỏi nhanh cách dùng phần mềm mà không phải rời màn đang làm.
1. Bấm nút tròn có dấu hỏi ở góc phải dưới. Kéo nút hoặc thanh tiêu đề để dời chỗ (Alt + phím mũi tên); kéo góc trên trái để đổi cỡ, bấm đúp góc đó để về cỡ mặc định; Esc để đóng.
2. Gõ câu hỏi tự nhiên, ví dụ "lập phiếu chi thế nào", hoặc bấm một gợi ý.
3. Chọn cách trả lời:
   - Kho hướng dẫn: phần mềm tìm đoạn hướng dẫn màn hình (nút "?") khớp nhất và hiện nguyên văn, kèm nút "Mở màn hình". Không gửi gì ra ngoài, không cần quyền AI.
   - Hỏi AI: AI đọc các đoạn hướng dẫn tìm được rồi trả lời bằng lời của mình; bấm [1], [2]… dưới câu trả lời để xem đoạn nguồn. Cần quyền dùng trợ lý AI như màn này.
4. Tra dữ liệu thật (chỉ khi Hỏi AI): bật thì AI được tra số liệu của đơn vị bằng các công cụ chỉ đọc, đúng quyền của bạn — dòng "Đã tra" cho biết đã tra gì. Tắt nếu chỉ hỏi cách dùng.
5. Khi một thao tác vừa báo lỗi (trong 5 phút), nút tròn có chấm đỏ; mở ra có thẻ "Lỗi vừa gặp" — bấm Giải thích để hỏi lỗi đó nghĩa là gì, xử lý thế nào.
- Hộp chat không lưu hội thoại: tải lại trang là hết. Hộp chat không đề xuất lập chứng từ; việc đó làm ở màn này.
- Mỗi lượt Hỏi AI vẫn trừ hạn mức token tháng và ghi nhật ký AI (chức năng "Hộp chat hướng dẫn").
- Chỉ tìm trong hướng dẫn của các màn bạn được mở; quản trị soạn bản hướng dẫn riêng thì hộp chat dùng bản riêng.

# Lưu ý
! Câu hỏi và số liệu trợ lý tra được sẽ gửi tới nhà cung cấp AI để soạn trả lời. Kiểm tra lại số liệu quan trọng trên sổ sách trước khi dùng.

# Liên quan
- [[ai/insights]], [[ai/anomalies]].`;

g['ai/insights'] = `# Màn này dùng để làm gì
Nhờ trợ lý AI đọc số liệu của kỳ rồi viết bản nhận xét tình hình tài chính bằng tiếng Việt cho giám đốc. Số liệu gồm kết quả kinh doanh, bảng cân đối, tiền, công nợ và chứng từ bất thường. Màn này cũng mở được từ phân hệ Phân tích: [[analysis/report]].

# Trước khi bắt đầu
- Cần quyền "Nhận xét tình hình tài chính" của AI.
- Nhà cung cấp AI đã cấu hình và chức năng AI đang bật ([[ai/admin]]); còn hạn mức token. Nếu chưa, màn báo đỏ và chỉ xem được số liệu.
- Số liệu kỳ đã ghi sổ đủ, đã thực hiện cuối kỳ — nhận xét chỉ tốt khi số liệu đúng.

# Các bước thực hiện
1. Chọn kỳ (Kỳ nhanh hoặc Từ ngày, Đến ngày).
2. Bấm Xem. Trợ lý đọc số liệu và viết nhận xét; trong lúc chờ màn ghi "Trợ lý đang đọc số liệu và viết nhận xét…".
3. "Xem số liệu gửi AI": xem đúng phần số liệu tổng hợp (dạng JSON) đã gửi đi.
4. Bấm Chép để chép bản nhận xét.

# Các ô / cột chính
- Cuối bản nhận xét ghi mô hình AI đã viết, số token đọc và viết. Số token này trừ vào hạn mức tháng của bạn.

# Lưu ý
! Nhận xét do AI soạn từ sổ sách — cần kiểm tra trước khi gửi.
- Chỉ số liệu tổng hợp được gửi đi; thông tin nhận diện được che theo cài đặt Bảo vệ dữ liệu.

# Liên quan
- [[analysis/ratios]], [[ai/anomalies]], [[ai/assistant]].`;

g['ai/anomalies'] = `# Màn này dùng để làm gì
Soát xét sổ sách tìm chứng từ có dấu hiệu bất thường theo quy tắc cố định (không dùng AI), để kế toán trưởng kiểm tra trước khi khoá sổ. Trợ lý AI cũng dùng kết quả này khi trả lời và khi viết nhận xét tài chính.

# Trước khi bắt đầu
- Cần quyền xem báo cáo.
- Số ngày "nháp tồn lâu" và ngưỡng "chi tiền mặt lớn" khai ở [[sys/settings]].

# Các bước thực hiện
1. Chọn kỳ (mặc định tháng này), bấm Xem.
2. Bấm nút của từng dấu hiệu để lọc (nút ghi mức và số lượng); "Tất cả" để xem hết.
3. Bấm đúp một dòng để mở chứng từ, sửa hoặc giải trình.

# Các ô / cột chính
- Các dấu hiệu, theo mức:
  - Cao: trùng số hoá đơn mua của cùng nhà cung cấp; trùng ký hiệu + số hoá đơn bán; quỹ tiền mặt bị âm (theo từng TK 111x: số ngày âm trong kỳ, ngày âm đầu tiên, số âm lớn nhất).
  - Trung bình: bán dưới giá vốn (doanh thu thuần của hoá đơn nhỏ hơn giá vốn); hoá đơn mua có thuế GTGT nhưng thiếu số hoá đơn hoặc người bán chưa có mã số thuế.
  - Thấp: chứng từ nháp tồn quá số ngày quy định chưa ghi sổ; phiếu chi tiền mặt từ ngưỡng chi tiền mặt lớn trở lên.
- Chứng từ / TK: số chứng từ; với quỹ âm là tài khoản tiền mặt.
- Chi tiết: lý do cụ thể (số lần trùng, doanh thu so với giá vốn, số ngày nháp…).

# Lưu ý
- Trùng hoá đơn xét trên mọi chứng từ đã ghi sổ, chỉ cần ít nhất một chứng từ nằm trong kỳ. Nháp tồn lâu tính đến hôm nay.
- Dấu hiệu chỉ để kiểm tra, không phải lúc nào cũng là sai — ví dụ bán dưới giá vốn có thể do khuyến mại. Bán dưới giá vốn chỉ đúng khi đã tính giá xuất kho.
- Hoá đơn mua thiếu thông tin sẽ khó khấu trừ thuế GTGT đầu vào.

# Liên quan
- [[tax/risky-purchases]], [[cash/cash-book]], [[ai/insights]].`;

g['ai/agents'] = `# Màn này dùng để làm gì
Bật, cấu hình và theo dõi các agent: chương trình tự làm một việc theo lịch, bằng quyền của một người cụ thể. Việc agent không tự làm được hoặc phải có người duyệt nằm ở thẻ Việc chờ. Agent không tự duyệt, không tự chuyển tiền, không tự nộp tờ khai, không tự khoá sổ.

# Trước khi bắt đầu
- Quyền: quản trị trợ lý AI để cấu hình, chạy, dừng; dùng trợ lý lập chứng từ và quyền nghiệp vụ tương ứng (ví dụ lập / sửa chứng từ) để xem và xử lý việc chờ.
- Agent Lấy hoá đơn cần một hộp thư nhận hoá đơn. Nên lập hộp thư riêng, không dùng thư cá nhân.
- Mã số thuế đơn vị khai ở [[sys/companies]]: agent chỉ nhận hoá đơn ghi đúng mã số thuế này.

# Bật một agent
1. Ở thẻ Agent, bấm Cấu hình.
2. Chọn Người chịu quyền: agent chỉ làm được việc người này được làm. Chỉ quản trị hệ thống chọn được người khác mình.
3. Chọn Chu kỳ chạy, rồi bấm Lưu. Bấm Chạy ngay để thử.
4. Xem kết quả ở ô của agent và thẻ Nhật ký chạy.

# Agent Lấy hoá đơn: khai hộp thư
1. Trong Cấu hình, bấm Thêm hộp thư, chọn Loại hộp thư.
2. Máy chủ thư riêng: nhập máy chủ IMAP, cổng (thường là 993), địa chỉ, mật khẩu. Gmail: tạo mật khẩu ứng dụng rồi nhập vào. Microsoft 365: nhập mã thư mục, mã ứng dụng, khoá bí mật do quản trị Microsoft 365 cấp.
3. Chọn Đọc thư từ ngày và cách xử lý thư sau khi lấy được hoá đơn.
4. Bấm Lưu và thử kết nối.

# Agent Kiểm tra, hạch toán hoá đơn mua
1. Trong Cấu hình, chọn Mức tự động. Chỉ gợi ý: không lập chứng từ. Lập nháp: lập hoá đơn mua nháp khi đủ thông tin. Tự ghi sổ khi đủ điều kiện: ghi sổ các hoá đơn đạt mọi điều kiện, còn lại lập nháp.
2. Chọn Xét hoá đơn từ ngày (trống là từ đầu tháng), Kho nhập mặc định, cách xử lý nhà cung cấp chưa có.
3. Tick Dùng AI nếu muốn AI gợi ý mã hàng, tài khoản chi phí cho dòng chưa có mã. Gợi ý chỉ có hiệu lực khi người duyệt bấm Dùng.
4. Nên chạy mức Lập nháp một thời gian, xem tỷ lệ giữ nguyên ở thẻ agent (mục Xem agent làm đúng đến đâu), rồi mới chọn Tự ghi sổ.

# Agent Đối chiếu ngân hàng
1. Nhập sao kê ở [[cash/bank-reconcile]] như bình thường. Agent khớp lại với sổ rồi xét các dòng còn lại.
2. Chỉ gợi ý: mỗi sao kê một việc chờ. Tự ghi sổ khi đủ điều kiện: lập và ghi sổ dòng đủ căn cứ, không vượt mức tiền đã đặt.
3. Không có mức lập nháp, vì giấy báo lập từ sao kê là tiền đã đi qua ngân hàng.

# Agent Thu hồi công nợ
1. Bật gửi thư và soạn mẫu thư nhắc nợ trước: [[sys/mail]], [[ar/reminders]].
2. Trong Cấu hình, đặt Nhắc khi quá hạn từ, Số quá hạn tối thiểu, Nhắc lại sau. Tick Dùng AI nếu muốn AI viết lời nhắn.
3. Agent xếp khách theo mức cần nhắc và nêu lý do: số ngày quá hạn, vượt hạn mức nợ, thất hẹn, số thư đã gửi, thói quen trả, khiếu nại đang mở. Agent không tự gửi thư.

# Agent Soát sổ, khoá kỳ
1. Trong Cấu hình, đặt Soát tháng này từ ngày và mức Biến động đáng xem. Tháng trước luôn được soát đến khi khoá sổ ở [[gl/periods]].
2. Mỗi mục kiểm tra trước khoá sổ chưa đạt là một việc chờ, kèm chứng từ gây ra và cách sửa. Bấm số chứng từ để mở.
3. Xem thêm tài khoản doanh thu, chi phí biến động nhiều so với ba tháng trước, và nhà cung cấp dịch vụ tháng nào cũng có hoá đơn mà tháng này chưa thấy.
4. Sửa xong, lượt chạy sau việc tự đóng. Agent không sửa số liệu và không khoá sổ.

# Agent Thuế
1. Trong Cấu hình, đặt Nhắc trước hạn và So lại tờ khai đã nộp. Kỳ khai tháng hoặc quý lấy theo [[sys/settings]].
2. Kỳ vừa kết thúc chưa có tờ khai: agent nhắc theo hạn nộp và soát trước thuế GTGT. Nội dung soát: sổ cái lệch bảng kê, hoá đơn chưa hạch toán, hoá đơn còn nháp, hoá đơn trả tiền mặt, nhà cung cấp rủi ro, hoá đơn trùng.
3. Sửa xong các chứng từ rồi bấm Lập tờ khai nháp. Số liệu đổi sau khi lập thì bấm Cập nhật số liệu tờ khai. Nộp xong, đánh dấu đã nộp ở [[tax/filings]].
4. Tờ khai đã nộp mà sổ sách nay khác: đọc cách xử lý ghi ở việc. Tăng số phải nộp: bấm Lập tờ khai bổ sung. Thuế đầu vào làm giảm số phải nộp hoặc chỉ đổi số chuyển kỳ sau: khai vào kỳ đang khai, không khai bổ sung kỳ cũ.
5. Tiền thuế: nhắc khoản sắp đến hạn, quá hạn, tiền đã nộp chưa ghi kỳ ở [[tax/payments]], thuế TNDN tạm tính chưa ghi nhận ở [[tax/cit]].

# Agent Dòng tiền
1. Trong Cấu hình, đặt Tồn quỹ tối thiểu muốn giữ, Xem trước, Kế hoạch trả nợ. Số liệu lấy từ [[cash/forecast]] nên hạn thanh toán, lịch vay, khoản định kỳ phải khai đủ.
2. Dự kiến thiếu tiền hoặc xuống dưới mức muốn giữ: việc chờ nêu ngày bắt đầu, số thiếu, khoản chi phải đúng hạn, khoản nhà cung cấp có thể xin giãn, nợ quá hạn cần đòi.
3. Trả nhà cung cấp: agent dành tiền cho lương, thuế, nợ vay, khoản định kỳ trước, rồi xếp khoản đến hạn theo hạn sớm trước. Bấm Mở màn để lập lệnh trả ở [[ap/payment-proposal]].
4. Nợ vay sắp đến hạn, quá hạn: bấm Mở màn để trả ở [[cash/loan-schedule]].
5. Khách hẹn trả ngày nào thì ghi lời hẹn ở việc của agent Thu hồi công nợ, dự báo sẽ tính khoản đó.

# Agent Tồn kho, đặt hàng
1. Khai tồn tối thiểu, tối đa, nhà cung cấp thường mua, thời gian mua trên mặt hàng ở [[purchase/items]]. Trong Cấu hình, đặt số ngày không xuất và số ngày đủ dùng cần báo.
2. Hàng dưới tồn tối thiểu: mỗi nhà cung cấp một việc. Sửa số lượng, đơn giá, ngày giao, chọn kho nhận, bỏ tick mặt hàng không đặt, rồi bấm Lập đơn mua nháp. Đặt với nhà cung cấp xong, chuyển đơn sang Đang thực hiện ở [[purchase/orders]].
3. Kho dưới mức tối thiểu của kho (khai ở [[inventory/items]], nút Tồn tối thiểu theo kho), hoặc không đủ giao đơn bán có Kho xuất là kho đó: agent đề xuất lấy từ kho còn thừa. Kiểm tra số lượng rồi bấm Lập phiếu chuyển kho nháp, ghi sổ ở [[inventory/transfers]] khi đã chuyển hàng. Không kho nào thừa thì đặt mua.
4. Hàng tự sản xuất: lập lệnh ở [[inventory/production-orders]]. Hàng chưa khai tồn tối thiểu mà sắp hết: khai theo mức gợi ý.
5. Đơn mua trễ giao: hỏi nhà cung cấp, sửa ngày giao hoặc kết thúc đơn, vì lượng này vẫn được tính là sắp về.
6. Lô hết hạn, sắp hết hạn; hàng tồn lâu; tồn âm; vượt tồn tối đa: xem danh sách kèm theo, bấm Mở màn để xử lý.

# Xem agent làm đúng đến đâu
- Thẻ của agent Kiểm tra, hạch toán hoá đơn mua và Đối chiếu ngân hàng hiện số chứng từ agent lập trong 90 ngày qua và tỷ lệ giữ nguyên. Bấm vào để xem chứng từ phải sửa, xoá và trường nào hay bị sửa.
- Phải sửa: người dùng lưu lại chứng từ với mặt hàng, số lượng, đơn giá, tài khoản, thuế suất, kho, đối tượng, ngày… khác agent lập; hoặc chọn khác gợi ý ngay lúc duyệt. Sửa diễn giải không tính.
- Tỷ lệ = số đã ghi sổ không sửa / số đã ghi sổ, đã sửa, đã xoá hoặc huỷ. Nháp chưa xử lý không tính.
- Chỉ đếm chứng từ lập từ khi có tính năng này.

# Xử lý việc chờ
1. Mở thẻ Việc chờ. Việc quan trọng nằm trên.
2. Thư chỉ có đường dẫn: kiểm tra người gửi, mở đường dẫn, tải tệp XML, rồi tải lên [[purchase/input-invoices]].
3. Thư chỉ có bản PDF: xin người bán gửi tệp XML.
4. Hoá đơn đã lập nháp: bấm số chứng từ để xem, rồi bấm Ghi sổ. Nháp bị xoá thì agent không lập lại.
5. Hoá đơn cần bổ sung: chọn mã hàng có sẵn hoặc tạo mới cho từng dòng, nhập hệ số khi đơn vị trên hoá đơn khác đơn vị kho, chọn kho, bấm Lập nháp hoặc Lập và ghi sổ.
6. Hoá đơn chưa được hạch toán: đọc lý do, bấm Mở màn để xử lý ở [[purchase/input-invoices]].
7. Sao kê còn dòng chưa có chứng từ: dòng đủ căn cứ được chọn sẵn. Soát tài khoản, đối tượng các dòng khác rồi chọn, bấm Lập và ghi sổ. Dòng đúng hoá đơn được đối trừ công nợ luôn. Giấy báo đã ghi sổ mà chưa đối trừ được thành một việc riêng: xử lý nguyên nhân rồi bấm Đối trừ lại.
8. Khách nợ quá hạn: bấm Gửi thư nhắc (sửa lời nhắn, xem mẫu thư rồi bấm Gửi thư), Tạo việc gọi điện, hoặc Ghi lời hẹn trả. Có lời hẹn thì agent chờ đến ngày hẹn.
9. Không cần làm: bấm Bỏ qua. Việc đã bỏ qua không hiện lại ở lượt sau; việc soát sổ, thuế, dòng tiền, tồn kho hiện lại nếu nặng hơn.

# Các ô / cột chính
- Đã xem, Tự làm, Chờ người, Lỗi: số việc của một lượt chạy.
- Thẻ Thư đã đọc: người gửi, tiêu đề, kết quả từng thư. Phần mềm không lưu nội dung thư.

# Phần mềm tự kiểm tra
- Lấy tệp XML, PDF và tệp nén (ZIP, RAR, 7z) đính kèm, kể cả trong thư chuyển tiếp. Hoá đơn đã có trong hộp thì không thêm lần nữa.
- Hoá đơn của mã số thuế khác, hoá đơn do chính đơn vị xuất: không nhận, báo ở Việc chờ.
- Thư trên 40 MB: không đọc, báo ở Việc chờ. Mỗi lượt đọc tối đa 100 thư một hộp.
- Hoá đơn mua đã ghi sổ trong 90 ngày mà chưa có tệp hoá đơn: gom thành một việc, tự đóng khi đủ tệp.
- Hạch toán hoá đơn mua: không lập khi hoá đơn không phải của đơn vị, bị sửa sau khi ký, người bán thuộc [[tax/risky-suppliers]], hoá đơn thay thế hoặc điều chỉnh, kỳ đã khoá sổ, đã có chứng từ.
- Ghép mã hàng theo lần ghép trước, mã hàng, tên hàng; dịch vụ hằng tháng nhận theo tên đã bỏ tháng, năm. Ghép đơn mua khi đúng một dòng đơn còn đủ số lượng; đơn có ghi kho nhận thì nhập về kho đó.
- Thuế tính theo từng dòng khác tiền thuế trên hoá đơn: cảnh báo, không tự ghi sổ. Mức tiền xét theo số lớn hơn giữa hoá đơn và chứng từ sẽ lập.
- Thư có hoá đơn mà lưu bị lỗi: giữ nguyên thư, báo ở Việc chờ, tự thử lại tối đa 5 lượt.
- Lời hẹn trả nợ: chỉ tính tiền về đến ngày hẹn, bỏ phiếu thu đã huỷ.
- Tự ghi sổ chỉ khi: chữ ký số đúng người bán, không có cảnh báo, người bán đã có đủ số hoá đơn, không vượt mức tiền, hàng hoá khớp đơn mua. Quy trình duyệt chứng từ vẫn áp dụng.
- Đối chiếu ngân hàng: nhận ra đối tượng theo số tài khoản, mã số thuế, tên; hoá đơn theo số và số tiền; nội dung giống các lần trước thì theo cách đã hạch toán. Căn cứ trên chính dòng sao kê luôn xét trước lịch sử; lịch sử gắn với một đối tượng mà dòng không nêu đối tượng đó thì không chọn sẵn.
- Dòng gần trùng chứng từ đã ghi (lệch ít tiền), chuyển tiền giữa hai tài khoản của đơn vị, nộp ngân sách: không lập từ đây, hiện cách xử lý.
- Thu hồi công nợ: chỉ xét tài khoản 131. Khách vừa được nhắc, kể cả thư nhắc tự động, thì không đề xuất lại trong số ngày đã đặt, trừ khi vừa thất hẹn.
- Lời nhắn do AI viết mà có con số không nằm trong số liệu thì bị bỏ, dùng lời nhắn soạn sẵn.
- Soát sổ: dùng cùng các mục kiểm tra với màn khoá sổ. Biến động chỉ so khi đã có đủ ba tháng trước. Việc đã bỏ qua hiện lại nếu số lượng tăng lên.
- Thuế: so tờ khai đã nộp lần sau cùng với số liệu sổ sách hiện tại, kèm chứng từ thêm hoặc sửa sau khi lập tờ khai. Kỳ cũ chưa có tờ khai chỉ báo khi đơn vị đã lưu tờ khai của kỳ trước đó trên phần mềm.
- Thuế: quá 5 năm từ hạn nộp tờ khai thì không đề xuất khai bổ sung. Tiền chậm nộp là số tạm tính.
- Dòng tiền: nợ khách đã quá hạn không tính là thu được, trừ phần khách đã hẹn trả; khoản chưa đến hạn lùi theo số ngày khách thường trả chậm. Vì vậy kết quả thấp hơn màn Dự báo dòng tiền.
- Tồn kho: khả dụng = tồn + đang đặt mua − đã nhận đặt bán. Lượng ở đơn mua nháp và đề nghị mua được trừ để không đặt trùng. Số lượng đặt theo số lượng đặt tối thiểu, bội số đặt của mặt hàng.
- Tồn kho: mức từng kho so với tồn thực tế của kho, cộng phiếu chuyển nháp và đơn mua nhận về kho đó, trừ phần khách đặt xuất ở kho đó. Đơn chưa ghi kho chỉ tính ở mức cả đơn vị. Kho nguồn luôn được giữ lại mức tối thiểu của nó, phần khách đặt và hàng đang khoá kiểm tra chất lượng.
- Tồn kho: số ngày đủ dùng = tồn ÷ lượng xuất bình quân ngày của 90 ngày gần đây, không kể chuyển kho; mặt hàng có số liệu dưới 30 ngày thì chưa tính.
- Người chịu quyền bị khoá, mất quyền hoặc không còn vào đơn vị: agent tự tắt và ghi lý do.

# Lưu ý
! Agent Thuế chỉ lập tờ khai nháp khi bạn bấm. Nộp tờ khai, nộp tiền vẫn làm trên trang của cơ quan thuế.
! Phần mềm không tự mở đường dẫn trong thư. Thư giả mạo hoá đơn khá phổ biến, hãy kiểm tra người gửi trước khi mở.
! Bấm Dừng tất cả để huỷ lượt đang chạy và tắt lịch của mọi agent trong đơn vị.
! Chữ ký số được kiểm là nội dung chưa bị sửa và chứng thư ghi đúng mã số thuế người bán. Phần mềm chưa kiểm chứng thư còn hiệu lực hay đã thu hồi.
- Agent Lấy hoá đơn chỉ dùng quy tắc, không gửi nội dung thư cho AI. Hoá đơn lấy về chưa vào sổ.
- Chọn Giữ nguyên thư thì hộp thư không bị thay đổi gì.

# Liên quan
- [[purchase/input-invoices]], [[purchase/xml-import]], [[cash/bank-reconcile]], [[ar/aging]], [[ar/reminders]], [[gl/periods]], [[gl/close-checklist]], [[tax/filings]], [[tax/vat-return]], [[tax/payments]], [[cash/forecast]], [[purchase/reorder]], [[inventory/slow-moving]], [[inventory/lot-expiry]], [[ai/anomalies]], [[ai/admin]].`;

g['ai/my-machine'] = `# Màn này dùng để làm gì
Chạy trợ lý AI bằng tài khoản Claude hoặc ChatGPT của chính bạn, qua chương trình đặt trên máy của bạn, thay cho nhà cung cấp AI của đơn vị. Dùng cho hỏi đáp số liệu, nhận xét tài chính, hộp hướng dẫn và đọc ảnh phiếu nhập kho (cả viết tay).

# Trước khi bắt đầu
- Đơn vị đã cho phép: quản trị bật ở [[ai/admin]], thẻ Nhà cung cấp AI, mục Tài khoản AI cá nhân trên máy người dùng.
- Máy Windows đã cài Claude Code hoặc Codex và đăng nhập bằng tài khoản của bạn.
- Quyền hỏi đáp trợ lý AI.

# Các bước thực hiện
1. Tick Chạy trợ lý AI bằng tài khoản AI của tôi. Chọn Tài khoản và Mô hình.
2. Bấm Tải chương trình, lưu vào thư mục Tải về.
3. Bấm Ghép máy này: lệnh có mã kết nối hiện ra, chỉ hiện một lần. Bấm Chép, mở PowerShell, dán và Enter.
4. Khi dải xanh báo Đang chạy, bấm Thử kết nối.
5. Để cửa sổ PowerShell mở trong lúc dùng. Lần sau chỉ cần chạy lại lệnh ở cuối màn, không cần mã.
6. Không dùng máy đó nữa: bấm thùng rác để thu hồi, chương trình trên máy tự dừng.

# Các ô / cột chính
- Mô hình: Sonnet là mặc định. Với ChatGPT để trống là theo mặc định của gói.
- Tình trạng Đang chạy: máy vừa hỏi việc trong 45 giây qua.
- AI có trên máy: chương trình tự dò các lệnh đã cài; cài thêm thì chạy lại chương trình.
- Bản cũ: tải lại chương trình rồi chạy lại.

# Phần mềm tự kiểm tra
- Máy chỉ nhận câu hỏi của chính người đã ghép máy. Mỗi người ghép tối đa 5 máy.
- Máy không chạy: trợ lý dùng nhà cung cấp AI của đơn vị; đơn vị chưa có thì báo mở lại chương trình.
- AI trên máy không đọc tệp, không chạy lệnh. Việc tra số liệu do máy chủ làm, theo đúng quyền của bạn; các thông tin đã chọn che ở [[ai/admin]] vẫn được che trước khi gửi.
- Bấm Dừng khi đang trả lời: chương trình trên máy dừng luôn lệnh AI trong vài giây, không chạy ngầm tốn hạn mức (chương trình bản 1.1 trở lên).
- Câu hỏi và ảnh bị xoá khỏi hàng đợi ngay khi có trả lời. Hạn mức, nhật ký AI vẫn tính.
- Câu hỏi chạy theo lịch không dùng tài khoản này vì chạy cả khi bạn vắng mặt.

# Lưu ý
! Số liệu bạn hỏi và ảnh phiếu được gửi tới nhà cung cấp của tài khoản đó và theo điều khoản của gói cá nhân. Hỏi lại đơn vị nếu chưa chắc được phép.
! Chỉ dùng cho việc của chính bạn, không cho người khác dùng chung. Mã kết nối giống như mật khẩu: không gửi cho ai; lỡ lộ thì thu hồi máy rồi ghép lại.
- Báo chưa đăng nhập: mở cửa sổ lệnh, đăng nhập lại Claude hoặc Codex rồi hỏi lại.
- Đọc ảnh phiếu còn cần đơn vị bật Đọc ảnh phiếu bằng AI ở [[sys/settings]], chọn mức cho gửi ra ngoài.

# Liên quan
- [[ai/assistant]], [[ai/insights]], [[inventory/receipt-scans]].`;

g['ai/admin'] = `# Màn này dùng để làm gì
Quản trị toàn bộ chức năng AI. Gồm: nhà cung cấp và mô hình AI, cấu hình trợ lý, kho kiến thức, hạn mức token, quyền AI theo vai trò, trợ lý lập chứng từ, bảo vệ dữ liệu gửi đi, thống kê và nhật ký sử dụng.

# Trước khi bắt đầu
- Cần quyền quản trị AI. Có khoá API của nhà cung cấp AI (hoặc dịch vụ AI chạy trên chính máy chủ).

# Các bước thực hiện
1. Thẻ Nhà cung cấp AI:
   - Cấu hình "Mặc định hệ thống"; đơn vị nào cần khác thì bấm "Cấu hình riêng".
   - Chọn Mẫu có sẵn, Loại, Mô hình, Địa chỉ, Khoá API, Mức suy nghĩ, Số token trả lời tối đa mỗi lượt (256–64000), Đang dùng.
   - Bấm "Kiểm tra kết nối".
2. Thẻ Hạn mức người dùng:
   - Tick "Bật chức năng AI", đặt Hạn mức mặc định (token / người / tháng, 0 là không giới hạn), Lưu.
   - Chọn người, bấm "Sửa hạn mức" để đặt hạn mức riêng hoặc tạm ngừng.
3. Thẻ Quyền AI theo vai trò: cấp quyền Hỏi đáp số liệu, Nhận xét tài chính, Quản trị AI, Lập chứng từ nháp qua trợ lý cho từng vai trò.
4. Thẻ Cấu hình trợ lý (chung hoặc riêng từng đơn vị):
   - Tên trợ lý, Lời chào, Câu hỏi gợi ý.
   - Hướng dẫn thêm cho trợ lý (không ghi đè được các quy tắc cố định của phần mềm).
   - Giới hạn ký tự tài liệu ghim; tắt bớt công cụ tra cứu.
5. Thẻ Kho kiến thức:
   - Tải tệp .txt, .md, .docx, .pdf (PDF phải có lớp chữ). Chọn phạm vi chung hoặc riêng đơn vị, xem lại chữ đọc được rồi lưu.
   - Ghim tài liệu ngắn, quan trọng để gửi kèm mọi câu hỏi.
6. Thẻ Trợ lý lập chứng từ (theo đơn vị):
   - Bật, chọn loại đề xuất và loại chứng từ được đề xuất.
   - Cho phép lịch hỏi định kỳ; đặt tổng tiền tối đa mỗi đề xuất, số giờ đề xuất còn hiệu lực.
7. Thẻ Bảo vệ dữ liệu: chọn thông tin cần che trước khi gửi (email, số điện thoại, CCCD / CMND, số tài khoản ngân hàng, mã số thuế, tên khách hàng / nhà cung cấp); nhập từ khoá chặn câu hỏi.
8. Thẻ Thống kê sử dụng và Nhật ký: chọn khoảng ngày để xem token theo người / chức năng, kết quả, lỗi.

# Các ô / cột chính
- Thứ tự dùng nhà cung cấp: tài khoản AI trên máy của người hỏi (khi đơn vị cho phép, người đó đã bật và máy đang chạy) → cấu hình riêng của đơn vị (đang bật) → mặc định hệ thống → cấu hình máy chủ.
- Tài khoản AI cá nhân trên máy người dùng (thẻ Nhà cung cấp AI): cho phép theo từng đơn vị, mặc định không. Từng người tự bật ở [[ai/my-machine]].
- Khoá API lưu mã hoá, chỉ hiện 4 ký tự cuối; để trống khi sửa là giữ khoá đang lưu.
- Hạn mức: lọc Người có quyền AI / Gần hết hạn mức (≥ 80%) / Hết hạn mức / Tất cả.
- Nhật ký: Thời điểm, Người dùng, Đơn vị, Chức năng, Kết quả, Mô hình, Token đọc / viết, Số chỗ đã che, Thời gian, Lỗi / lý do.

# Phần mềm tự kiểm tra
- Địa chỉ nhà cung cấp bắt buộc https; chỉ được dùng http cho dịch vụ chạy trên chính máy chủ ERP.
- Trợ lý không tự lập chứng từ: chỉ đề xuất, người hỏi duyệt. Lúc duyệt, phần mềm kiểm cấu hình thẻ Trợ lý lập chứng từ và quyền của người duyệt (quyền lập chứng từ qua trợ lý, quyền lập chứng từ, phạm vi dữ liệu).
- Câu hỏi chứa từ khoá chặn bị từ chối, không gửi đi, nhật ký ghi "Chặn theo từ khoá". So khớp nguyên từ, không phân biệt hoa thường và dấu.

# Lưu ý
! Số liệu hỏi đáp được gửi tới nhà cung cấp đã chọn. Dùng dịch vụ chạy trên chính máy chủ (localhost) nếu không muốn dữ liệu ra ngoài.
- Số tiền, số lượng không bị che; người hỏi vẫn thấy tên thật trong câu trả lời.
- Đổi quyền AI theo vai trò xong, người dùng phải đăng nhập lại mới có hiệu lực.
- Nhật ký không ghi nội dung câu hỏi (nội dung nằm trong hội thoại của từng người). Hộp chat hướng dẫn (góc phải dưới mọi màn) không lưu hội thoại; nhật ký ghi chức năng "Hộp chat hướng dẫn" kèm token để tính hạn mức.
- Hộp chat hướng dẫn dùng chung nhà cung cấp, hạn mức, quyền AI theo vai trò, từ khoá chặn và cách che dữ liệu ở đây; không bao giờ có công cụ đề xuất chứng từ.

# Liên quan
- [[ai/assistant]], [[ai/insights]].`;

export default g;
