/** Hướng dẫn chuẩn — phân hệ Giá thành (costing/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['costing/flow'] = `
# Màn này dùng để làm gì
Sơ đồ công việc của phân hệ Giá thành theo đúng thứ tự làm: từ khai định mức, lập lệnh sản xuất, xuất nguyên vật liệu đến tính giá thành và nhập kho thành phẩm cuối tháng. Bấm một ô để mở màn tương ứng.

# Các bước của quy trình
1. Định mức: khai nguyên vật liệu cho 1 sản phẩm ở [[costing/boms]]; tính nhanh số cần xuất ở [[costing/material-plan]].
2. Hoạch định: nhập dự báo ở [[costing/mrp-forecasts]], lập kế hoạch tuần hoặc tháng ở [[costing/production-plan]] nếu cần chốt số sản xuất, chạy [[costing/mrp]] để biết cần mua gì, sản xuất gì, khi nào.
3. Lệnh sản xuất: lập và theo dõi ở [[costing/production-orders]]; nếu theo dõi từng công đoạn, máy móc thì dùng [[costing/operations]].
4. Xuất NVL: phiếu xuất kho ghi Nợ 621 ở [[costing/issues]].
5. Nhập thành phẩm: phiếu nhập kho ở [[costing/receipts]] (phần lớn do phần mềm tự lập khi tính giá thành).
6. Tính giá thành: chạy các bước cuối kỳ ở [[costing/period-end]] rồi tính ở [[costing/run]].

# Bộ việc tối thiểu
Đơn vị nhỏ không cần dùng hết các ô. Cách gọn nhất: xuất nguyên vật liệu (Nợ 621), ghi nhân công 622 và chi phí chung 627 trong tháng, cuối tháng mở [[costing/run]], nhập số lượng thành phẩm rồi tính.

# Lưu ý
- Ô mờ là màn bạn chưa được cấp quyền.
- Lần đầu dùng phần mềm, nếu còn chi phí dở dang thì khai ở [[costing/wip-openings]] trước khi tính tháng đầu tiên.

# Liên quan
- Báo cáo: [[costing/cost-card]], [[costing/cost-ledger]], [[costing/material-usage]], [[costing/history]].
`;

g['costing/run'] = `
# Màn này dùng để làm gì
Tính giá thành sản phẩm của một tháng: gom chi phí 621, 622, 623, 627 vào TK 154, trừ phần dở dang cuối kỳ, chia cho thành phẩm hoàn thành rồi tự nhập kho thành phẩm theo giá thành vừa tính.

# Trước khi bắt đầu
- Ghi sổ hết chứng từ chi phí của tháng: xuất nguyên vật liệu ([[costing/issues]]), lương, khấu hao, phân bổ ([[costing/period-end]]).
- Nguyên vật liệu tính giá bình quân: chạy [[inventory/recalc-cost]] trước để TK 621 có giá đúng.
- Tháng đầu dùng phần mềm còn dở dang: khai [[costing/wip-openings]].
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để tính và huỷ.

# Các bước thực hiện
1. Chọn tháng, năm (mặc định tháng trước).
2. Xem dòng gợi ý phương pháp. Bấm Vì sao? để đọc lý do, bấm Áp dụng gợi ý nếu đồng ý.
3. Chọn Đối tượng, Chia giá thành, Dở dang cuối kỳ và cách phân bổ chi phí chung (xem các mục dưới).
4. Bấm Lấy SL hoàn thành từ lệnh sản xuất để điền số đã báo hoàn thành trong tháng, hoặc bấm Thêm dòng để tự nhập Thành phẩm, Kho, Số lượng.
5. Nhập Dở dang cuối kỳ (hoặc SL dở dang đã quy đổi nếu tính theo NVL). Giá thành, Đơn giá hiện ngay khi nhập để kiểm tra.
6. Nếu có bảng Vật tư vượt mức bình thường: nhập số tiền không tính vào giá thành và lý do (xem mục dưới).
7. Bấm Tính giá thành và nhập kho.

# Chọn phương pháp
- Giản đơn (cả kỳ): toàn bộ chi phí của tháng là một giỏ, chia cho các thành phẩm.
- Theo vụ việc: mỗi vụ việc (đơn hàng, công trình, hợp đồng) một giỏ. Chi phí có ghi vụ việc tính thẳng; chi phí không ghi vụ việc là chi phí chung, được phân bổ.
- Chi phí ghi vụ việc chi phí chung của phân xưởng (gắn ở trung tâm công việc, [[costing/operations]]) chỉ chia cho các vụ việc có báo cáo công đoạn trong tháng tại các trung tâm của phân xưởng: TK 622 theo giờ công, TK khác theo giờ máy tại phân xưởng, không theo căn cứ chung đã chọn. Không vụ việc nào có giờ tại phân xưởng thì phần mềm báo lỗi.
- Phân bước (bán thành phẩm): mỗi bước là một vụ việc, cần ít nhất 2 bước; giá thành bước trước chuyển sang bước sau, chỉ bước cuối nhập kho.
- Chia giá thành theo hệ số: nhập Hệ số quy đổi từng sản phẩm. Theo định mức: chia theo Giá ĐM / SP; để trống thì lấy ở [[costing/standard-costs]].
- Dở dang cuối kỳ: Nhập số tiền (theo kiểm kê), hoặc Theo NVL trực tiếp (nhập số lượng dở dang, phần mềm tính).

# Vật tư vượt mức bình thường
1. Khai Vượt còn coi là bình thường (%) ở [[sys/settings]]. Chưa khai thì phần mềm không gợi ý, vẫn tự nhập được.
2. Bảng nêu vật tư xuất cho lệnh vượt định mức quá mức đó, kèm số lượng và số tiền gợi ý.
3. Bấm Lấy theo gợi ý hoặc tự nhập Số tiền ghi 632, ghi Lý do. Vật tư không có trong bảng: chọn ở ô Thêm vật tư khác.
4. Để trống số tiền thì toàn bộ vật tư vẫn vào giá thành.

Ví dụ: lệnh định mức 100 kg thép, mức chấp nhận 5%, thực xuất 130 kg. Phần vượt quá 105 kg là 25 kg được gợi ý ghi 632.

# Nhân công, chi phí chung trên mức bình thường
1. Nhân công: khai Giờ công vượt giờ chuẩn còn coi là bình thường (%) ở [[sys/settings]]. Giờ chuẩn tính từ quy trình công nghệ và số đã báo ở [[costing/operations]]; giờ làm lại không có giờ chuẩn.
2. Chi phí chung cố định: bấm Công suất bình thường trên thẻ, đánh dấu TK 627 cố định (khấu hao, thuê xưởng…) và TK 623 cố định nếu có máy thi công. Thêm dòng công suất, chọn Áp cho:
   - Cả đơn vị, hoặc Nhà máy (khi bật nhiều nhà máy): giờ thực tế là mọi báo cáo công đoạn của đơn vị / nhà máy.
   - Phân xưởng: chọn vụ việc tập hợp chi phí chung của phân xưởng (TK 627 của phân xưởng ghi vụ việc này). Không chọn trung tâm thì lấy các trung tâm đã gắn vụ việc này ở [[costing/operations]]; muốn khác thì chọn trung tâm. Giờ thực tế là báo cáo công đoạn tại các trung tâm đó. Mỗi trung tâm thuộc một phân xưởng.
   Ghi Giờ một tháng (giờ máy hoặc giờ công). Tháng có số ngày làm khác (Tết, nghỉ lễ, mùa vụ): bấm Khai từng tháng, ghi số riêng; bấm Gợi ý theo lịch trung tâm để lấy giờ năng lực theo ngày làm việc, ngày lễ, ngày ngoại lệ đã khai ở [[costing/operations]] (chưa trừ bảo trì — nên trừ thời gian bảo trì theo kế hoạch), rồi Lấy cả năm theo gợi ý và sửa. Tháng để trống dùng số chung.
3. Thẻ nêu từng khoản 622, 627 / 623 cố định của tháng, căn cứ (phạm vi, giờ thực tế, công suất của tháng) và số tiền gợi ý. Chi phí ghi vụ việc của phân xưởng so với phân xưởng; ghi vụ việc chung của nhà máy so với nhà máy; còn lại so với cả đơn vị. TK 623 chỉ có gợi ý khi so với phân xưởng (giờ máy thi công chưa theo dõi trong phần mềm), không thì kế toán tự ghi số tiền theo nhật trình máy. Bấm Lấy theo gợi ý, sửa số nếu cần, ghi Lý do.
4. Để trống số tiền thì cả khoản vào giá thành. Không khai gì thì giá thành tính như trước.

Ví dụ: khấu hao, thuê xưởng 100 triệu, công suất bình thường 1.000 giờ máy, tháng này chạy 800 giờ. Giá thành nhận 80 triệu, giá vốn nhận 20 triệu.
Ví dụ theo tháng: công suất chung 1.000 giờ, tháng 2 (Tết) khai riêng 600 giờ; tháng 2 chạy 600 giờ thì không có phần ghi giá vốn.
Ví dụ nhân công: giờ chuẩn 10, thực tế 15, mức cho phép 20% (12 giờ). Vượt 3 giờ, gợi ý 3/15 chi phí 622 của vụ việc đó.

# Thu hồi phụ phẩm, phế liệu
- Phiếu nhập kho đánh dấu Thu hồi phụ phẩm, phế liệu ([[costing/receipts]]), hoặc phế liệu bán ngay ghi Nợ 111, 112, 131 / Có 154: giá trị trừ vào chi phí nguyên vật liệu của đúng vụ việc.

# Đơn nhận gia công
Tháng có chi phí của đơn ở [[costing/toll-orders]] thì phải chọn Theo vụ việc và chọn đủ vụ việc của các đơn đó.
- Nhóm của đơn không có bảng thành phẩm: sản phẩm là hàng của khách, không nhập kho.
- Giá thành tính được ghi Nợ 632 / Có 154 cho số đã giao trong tháng. Có nhiều TK 632 thì chọn ở ô Ghi giá vốn vào.
- Hàng làm xong chưa giao: bấm Dùng số này để ghi phần chi phí tương ứng vào dở dang. Còn hàng đang làm trên chuyền thì cộng thêm.
- Tháng chưa giao cái nào thì ghi toàn bộ chi phí vào dở dang cuối kỳ.

# Công thức
- Giá thành = dở dang đầu kỳ + chi phí trong kỳ − thu hồi phụ phẩm, phế liệu − dở dang cuối kỳ. Vật tư vượt mức ghi 632 không nằm trong chi phí trong kỳ.
- Dở dang theo NVL = (dở dang đầu kỳ + NVL trong kỳ − thu hồi) × SL dở dang / (SL hoàn thành quy đổi + SL dở dang).
- Chi phí chung phân bổ theo: chi phí trực tiếp, 621, 622, giờ công hoặc giờ máy thực tế (lấy từ báo cáo công đoạn ở [[costing/operations]]), hay 622 theo giờ công và phần còn lại theo giờ máy.

# Hạch toán phần mềm tự sinh
- Chứng từ kết chuyển (GT), ngày cuối tháng: Nợ 154 / Có 621, 622, 623, 627. Phân bước có thêm bút toán 154 bước sau / 154 bước trước.
- Vật tư, nhân công, chi phí chung vượt mức: một chứng từ riêng Nợ 632 / Có 621, 622, 627, kèm lý do trên từng dòng. Huỷ kết quả giá thành thì chứng từ này bị xoá theo.
- Phiếu nhập kho (NK): Nợ TK kho thành phẩm / Có 154 theo giá thành.
- Đơn vị bật nhập kho khi báo hoàn thành ([[sys/settings]]): dòng ghi "Đã nhập kho …" không lập phiếu mới; phần mềm thay giá tạm tính trên chính phiếu đã lập bằng giá thành thực tế, rồi tính lại giá vốn hàng đã xuất trong tháng.

# Phần mềm tự kiểm tra
- Phải có thành phẩm và số lượng; dở dang cuối kỳ không lớn hơn chi phí; mỗi vụ việc chọn một lần.
- Thiếu căn cứ phân bổ, thiếu giá thành định mức (khi chia theo định mức) thì báo và dừng.
- Còn phiếu nhập thành phẩm chưa ghi sổ (đang chờ duyệt) trong tháng thì không tính được. Thay giá thực tế trên phiếu đã duyệt không phải duyệt lại.
- Không bật nhập kho khi báo hoàn thành: phiếu nhập thành phẩm do bước này lập ghi sổ ngay cả khi đơn vị có quy trình duyệt phiếu nhập kho, lịch sử duyệt ghi là tự duyệt. Muốn duyệt số lượng trước thì bật nhập kho khi báo hoàn thành ở [[sys/settings]].
- Mọi phiếu nhập theo giá tạm tính trong tháng phải có trong bảng; thiếu thì không tính được, bấm Lấy SL hoàn thành từ lệnh sản xuất. Tháng chưa có chi phí sản xuất thì chưa tính được.
- Dòng lấy từ lần báo hoàn thành phải đúng số lượng đã báo; thành phẩm theo dõi serial phải đủ serial.
- Vật tư vượt mức: phải có lý do, số tiền không lớn hơn giá trị đã xuất trong tháng của vật tư đó.
- Kỳ đã khoá sổ thì không tính, không huỷ. Huỷ mà làm tồn kho thành phẩm âm thì bị chặn.

# Lưu ý
! Dải vàng "Chi phí hoặc dở dang đã thay đổi sau lần tính": có chứng từ 621, 622, 623, 627 hoặc 154 được thêm, sửa, xoá. Phần mềm báo nhưng không tự tính lại: bấm Huỷ để tính lại, tính lại, rồi chạy [[inventory/recalc-cost]]. Cảnh báo này cũng hiện ở [[costing/period-end]] và kiểm tra trước khi khoá sổ.
! Tính lại một tháng cũ thì phải tính lại lần lượt các tháng sau, vì dở dang và giá vốn chuyển sang tháng sau. Màn liệt kê các tháng sau đã tính; tháng chữ đỏ là cần tính lại, bấm để mở.
! Vụ việc có dở dang mà không đưa vào lần tính thì chi phí vẫn nằm lại TK 154; phần mềm nhắc ở màn.
! Vật tư vượt của tháng trước đã nằm trong giá thành tháng đó thì màn chỉ nhắc, không ghi 632 ở tháng này được. Muốn ghi thì tính lại tháng trước.
! Thu hồi không ghi vụ việc, hoặc ghi vụ việc không có trong lần tính, thì chưa trừ vào giá thành nào; màn nêu số tiền.
! Huỷ kết quả: các phiếu nhập lập khi báo hoàn thành trở về giá tạm tính. Nếu không tính lại giá thành ngay, chạy [[inventory/recalc-cost]] để giá vốn khớp.
- Sửa hệ số hoặc giá định mức ở một dòng lấy từ lần báo hoàn thành thì áp cho mọi dòng cùng thành phẩm trong nhóm.
- Gợi ý vượt mức chỉ có với vật tư xuất theo lệnh sản xuất, và tính cộng dồn từ đầu lệnh. Lệnh còn dở dang: chưa làm hết kế hoạch thì chỉ nêu khi đã xuất quá định mức của cả lệnh.
- Khi tính theo vụ việc, số hoàn thành của lệnh sản xuất không gắn vụ việc bị bỏ qua lúc lấy số từ lệnh.
- Đổi phương pháp giữa năm cần có lý do và thuyết minh trên báo cáo tài chính.

# Liên quan
- [[costing/cost-card]], [[costing/cost-ledger]], [[costing/history]], [[costing/cost-variance]], [[costing/production-orders]].
`;

g['costing/production-orders'] = `
# Màn này dùng để làm gì
Lập lệnh sản xuất, xuất nguyên vật liệu theo lệnh, báo số lượng hoàn thành và theo dõi tiến độ. Cuối tháng [[costing/run]] lấy số đã báo hoàn thành ở đây để tính giá thành và nhập kho; hoặc nhập kho ngay khi báo hoàn thành nếu đơn vị bật tuỳ chọn này ở [[sys/settings]].

# Trước khi bắt đầu
- Thành phẩm có ở [[inventory/items]], loại thành phẩm hoặc hàng hoá.
- Nên khai [[costing/boms]] trước: lệnh chụp lại định mức có hiệu lực vào ngày lệnh, thiếu định mức thì không tính được nguyên vật liệu cần xuất.
- Tính giá thành theo đơn hàng, công trình: khai vụ việc ở [[gl/jobs]] và chọn trên lệnh.
- Quyền: xem chứng từ để mở màn; lập / sửa chứng từ để lập lệnh, báo hoàn thành.

# Lập lệnh
1. Bấm Thêm lệnh. Số lệnh để trống thì tự cấp.
2. Đơn vị có nhiều nhà máy thì chọn Nhà máy trước: kho, quy trình, định mức lấy theo nhà máy đó. Đã có phiếu kho thì không đổi nhà máy được.
3. Nhập Ngày lệnh, Hoàn thành dự kiến, Vụ việc (nếu có), Kho xuất NVL, Kho nhập thành phẩm. Mức ưu tiên (Gấp, Cao, Thường, Thấp) quyết định lệnh nào giữ máy trước khi bấm Xếp lịch ở [[costing/operations]]; đổi mức không tự đổi lịch.
4. Nhập Thành phẩm, Số lượng; mỗi thành phẩm một dòng. Sản phẩm có nhiều bộ định mức thì chọn ở ô Bộ định mức, để Mặc định nếu không cần bộ riêng. Bấm Lưu.

Cũng có thể lập lệnh từ đơn bán ([[sales/orders]], nút Lập lệnh sản xuất) hoặc từ [[costing/mrp]].

# Xuất nguyên vật liệu
1. Chọn lệnh, bấm Xuất NVL. Phiếu xuất kho mở ra với Nợ 621, vụ việc của lệnh và số còn phải xuất theo định mức.
2. Kho thiếu vật tư có khai vật tư thay ở [[costing/boms]]: hộp Xuất vật tư hiện ra. Bấm Theo gợi ý hoặc tự nhập số của từng vật tư, rồi bấm Lập phiếu xuất.
3. Sửa số thực xuất nếu cần, lưu và ghi sổ.
4. Vật tư thừa: lập phiếu nhập ở [[costing/receipts]] với TK Có 621 và chọn đúng lệnh; số đã xuất của lệnh tự giảm.

# Nhập phụ phẩm, phế liệu thu hồi
1. Chọn lệnh, bấm Nhập thu hồi. Phiếu nhập kho mở ra với TK Có 154, đã đánh dấu Thu hồi phụ phẩm, phế liệu, số dự kiến còn phải thu và giá ước tính khai ở [[costing/boms]].
2. Sửa số lượng theo số cân, đếm thật; kế toán sửa giá thu hồi nếu cần. Lưu và ghi sổ.
3. Thẻ Phụ phẩm, phế liệu so số dự kiến với số đã thu hồi.

# Báo hoàn thành
1. Chọn lệnh, bấm Báo hoàn thành, nhập ngày và số lượng lần này.
2. Thành phẩm theo dõi lô: ghi Số lô hoặc để trống cho tự sinh. Theo dõi hạn dùng: bắt buộc nhập Hạn dùng.
3. Thành phẩm có công đoạn thì nút này không dùng được: vào thẻ Công đoạn, báo cáo công đoạn cuối, phần mềm tự báo hoàn thành.
4. Đơn vị bật nhập kho khi báo hoàn thành: có thêm ô Giá tạm tính (để trống thì lấy giá gợi ý ghi dưới ô), Serial, Để vào vị trí. Bấm Lưu là ghi sổ phiếu nhập kho Nợ TK thành phẩm / Có 154, mỗi thành phẩm một phiếu.
5. Báo sai: thẻ Báo hoàn thành, chọn dòng, bấm Xoá lần báo đã chọn.

# Các thẻ chi tiết
- Nguyên vật liệu: Định mức theo kế hoạch, Đã xuất (chỉ phiếu đã ghi sổ, đã trừ nhập lại), Còn phải xuất; Chênh lệch màu đỏ là xuất vượt định mức của số đã hoàn thành. Đã thay (quy đổi) là phần vật tư này được vật tư khác thay, tính theo tỷ lệ đã khai. Định mức gồm cả hao cố định mỗi lệnh.
- Phụ phẩm, phế liệu: Dự kiến cả lệnh, Dự kiến theo SL hoàn thành, Đã thu hồi (phiếu đã ghi sổ), Giá trị đã thu hồi. Chênh lệch màu đỏ là thu về ít hơn dự kiến.
- Công đoạn, Báo cáo công đoạn: như ở [[costing/operations]], cho riêng lệnh này.
- Nút Sửa công đoạn (thẻ Công đoạn): sửa trung tâm, giờ, số máy, phải kiểm của riêng lệnh này; đơn vị đã khai nhóm chuẩn bị thì có cột Nhóm chuẩn bị (khuôn, màu, cỡ) để bảng giờ, ca tính giờ chuẩn bị theo việc chạy trước ([[costing/operations]], thẻ Chuẩn bị theo thứ tự).
- Phiếu kho: các phiếu xuất, nhập gắn lệnh; bấm đúp để mở.
- Nút In phiếu công đoạn (khi bật [[costing/shopfloor|điều hành xưởng]]): in mỗi công đoạn một phiếu có mã QR để công nhân quét ở trạm, báo số ngay tại máy.
- Nút Phục vụ ai trên thanh công cụ: lệnh này làm cho đơn bán nào, vật tư lấy từ tồn kho hay đơn mua nào, muộn mấy ngày. Cách gắn xem ở [[costing/mrp]].

# Trạng thái lệnh
- Đang thực hiện: nhận phiếu xuất và báo hoàn thành. Kết thúc lệnh: khoá lệnh, không nhận thêm. Huỷ lệnh: chỉ khi chưa báo hoàn thành, chưa có báo cáo công đoạn. Mở lại: đưa về Đang thực hiện.
- Lệnh không tự kết thúc khi làm xong (còn nhập lại NVL thừa, thu hồi phế liệu, làm lại). Lệnh đã xong mọi dòng — công đoạn cuối đã kết thúc hoặc đạt + hỏng đủ số kế hoạch, dòng không có công đoạn thì báo hoàn thành đủ — mà chưa kết thúc được nhắc ở Việc cần làm (mục "lệnh sản xuất đã làm xong chưa kết thúc").

# Phần mềm tự kiểm tra
- Ngày hoàn thành không trước ngày lệnh; tổng hoàn thành không vượt số kế hoạch. Làm thêm thì Sửa lệnh tăng số lượng trước.
- Lệnh đã báo hoàn thành hoặc có báo cáo công đoạn: chỉ sửa được số lượng, không đổi thành phẩm.
- Đơn vị có quy trình duyệt phiếu nhập kho ([[sys/approval-rules]]): báo hoàn thành vẫn được ghi nhận, phiếu nhập lưu nháp và gửi duyệt; duyệt, ghi sổ xong hàng mới vào kho. Xoá lần báo thì phiếu đang chờ duyệt cũng bị xoá.
- Nhập kho khi báo hoàn thành: phải có giá tạm tính lớn hơn 0 (nhập tay, giá thành định mức ở [[costing/standard-costs]] hoặc giá thành tháng trước); thành phẩm theo dõi serial phải đủ serial.
- Xoá lần báo đã nhập kho thì phiếu nhập bị xoá theo; hàng đã xuất làm tồn âm thì không xoá được. Phiếu nhập này không sửa, xoá ở màn chứng từ.
- Tháng đã tính giá thành hoặc đã khoá sổ: không thêm, xoá báo hoàn thành. Huỷ tính giá thành tháng đó trước.
- Lệnh đã có phiếu kho, báo hoàn thành hoặc báo cáo công đoạn thì không xoá được.

# Lưu ý
! Mặc định báo hoàn thành chưa làm tăng tồn kho, thành phẩm vào kho khi tính giá thành cuối tháng. Cần bán, giao ngay trong tháng thì bật nhập kho khi báo hoàn thành ở [[sys/settings]].
- Thẻ Báo hoàn thành có cột Giá tạm tính và Giá thành thực tế; giá thực tế có sau khi tính giá thành tháng.
- Vật tư thay xuất ngoài thời gian cho phép, hoặc không khai là vật tư thay, vẫn hiện ngoài định mức.
- Lệnh đã kết thúc mà còn phế liệu nhập sau: bấm Mở lại, nhập thu hồi rồi kết thúc lệnh.
! Đổi định mức sau khi lập lệnh không tự ảnh hưởng lệnh đã lập. Muốn lệnh lấy định mức mới: bấm Đưa vào lệnh ở [[costing/boms]], hoặc Sửa lệnh và chọn bộ khác. Chỉ làm được khi lệnh chưa xuất vật tư, chưa báo hoàn thành.
- Hàng đã hoàn thành phát hiện lỗi sau: bấm Lệnh làm lại, chọn số lượng, công đoạn phải làm lại, vật tư thêm. Vật tư của lệnh là chính hàng lỗi, xuất vào lệnh rồi làm như lệnh thường. Xem chi phí làm lại ở [[costing/defects]].
- Thẻ Báo cáo công đoạn có cột Cần làm lại, Lý do, Máy và loại dòng (làm lại, đã kiểm, kết luận kiểm). Dòng do kết luận kiểm lập chỉ bỏ bằng huỷ kết luận. Chọn dòng có hỏng rồi bấm Lập phiếu không phù hợp để ghi nguyên nhân ([[inventory/ncr]]).
- Lệnh của đơn nhận gia công lập ở [[costing/toll-orders]]: định mức chỉ gồm vật tư của đơn vị, báo hoàn thành không nhập kho, vụ việc là vụ việc của đơn.
- Lệnh lập từ [[costing/mrp]] chưa có kho: bấm Sửa để chọn Kho xuất NVL, Kho nhập thành phẩm.

# Liên quan
- [[costing/material-usage]], [[costing/issues]], [[inventory/lot-trace]].
`;

g['costing/operations'] = `
# Màn này dùng để làm gì
Quản lý sản xuất theo công đoạn: khai trung tâm công việc (máy, tổ), quy trình công nghệ của từng sản phẩm, báo cáo số làm được từng công đoạn và xem chỗ nào quá tải. Giờ máy, giờ công báo ở đây dùng được để phân bổ chi phí khi tính giá thành.

# Khai lần đầu
1. Thẻ Trung tâm công việc: bấm Thêm trung tâm. Nhập Mã, Tên, Số máy / người, Giờ mỗi ca, Số ca / ngày, Hiệu suất %, ngày làm việc trong tuần.
2. Muốn tính giá định mức: nhập Đơn giá giờ công, Đơn giá giờ máy, Sản xuất chung / giờ máy.
   Chi phí chung tập hợp theo phân xưởng: chọn Vụ việc chi phí chung (phân xưởng) — vụ việc riêng (không phải vụ việc của lệnh) mà kế toán ghi trên chi phí 627 của phân xưởng. Các trung tâm cùng vụ việc là một phân xưởng. Khi tính giá thành theo vụ việc, chi phí ghi vụ việc này chỉ chia cho đơn hàng có báo cáo công đoạn tại các trung tâm đó, theo giờ máy (giờ công với TK 622).
3. Gắn máy (tài sản) vào trung tâm để giờ dừng máy bảo trì tự trừ năng lực. Ngày đổi hẳn giờ năng lực hoặc nghỉ riêng ghi ở bảng Ngày ngoại lệ (0 giờ là nghỉ); làm thêm một khung giờ ngoài ca ghi ở thẻ Làm thêm giờ.
4. Thẻ Quy trình công nghệ: chọn Thành phẩm, bấm Khai quy trình, bấm Thêm công đoạn. Mỗi công đoạn có thứ tự, tên, trung tâm, Giờ chuẩn bị / lệnh, Giờ máy / sp, Số người, Số máy, Ngày chuyển.
5. Đơn vị có nhiều nhà máy: chọn nhà máy ở ô Quy trình chung trước khi bấm Khai quy trình để khai riêng. Nhà máy không khai riêng thì dùng quy trình chung, với điều kiện các trung tâm trong đó thuộc nhà máy ấy.
6. Công đoạn có máy khác làm được: bấm nút Thêm trung tâm làm thay ở cuối dòng, chọn trung tâm và ghi giờ máy riêng của nó. Lệnh lập sau đó mới có trung tâm làm thay.

# Báo cáo công đoạn hằng ngày
1. Thẻ Công việc theo trung tâm: chọn Trung tâm, lọc Chưa xong hoặc Quá hạn.
2. Chọn công đoạn, bấm Báo cáo công đoạn. Nhập Ngày, SL đạt, SL hỏng, SL cần làm lại, Tổ / người làm, Máy.
   Có hỏng hoặc cần làm lại thì bấm Thêm lý do để tách số theo lý do ([[costing/defects]]).
3. Giờ máy, Giờ công để trống thì lấy theo giờ chuẩn ghi ngay trên ô. Bấm Lưu.
   Trung tâm đã chốt giới hạn tỷ lệ hỏng ở [[inventory/spc]] (Tỷ lệ hỏng công đoạn) mà tỷ lệ hỏng + cần làm lại của ngày đó vượt giới hạn thì phần mềm cảnh báo ngay và ghi điểm bất thường để tổ trưởng, KCS ghi nguyên nhân.
4. Công đoạn cuối: số đạt tự thành báo hoàn thành thành phẩm của lệnh; nhập lô, hạn dùng nếu sản phẩm có theo dõi. Đơn vị bật nhập kho khi báo hoàn thành thì có thêm ô Giá tạm tính nhập kho, Serial, và phiếu nhập được ghi sổ luôn.
5. Xoá báo cáo sai ở [[costing/production-orders]], thẻ Báo cáo công đoạn.
6. Hàng cần làm lại làm xong: chọn công đoạn, bấm Báo cáo làm lại. Ghi số làm lại đạt, vẫn hỏng, giờ ở công đoạn này và các công đoạn trước phải làm lại.

# Điều hành xưởng
- Bật [[costing/shopfloor|điều hành xưởng]] thì quy trình có thêm cột Mã CĐ lương (trùng mã công đoạn tính lương sản phẩm ở phần mềm nhân sự), cột Khuôn (trạm phải lắp một trong các khuôn này mới bắt đầu được, báo cáo ở văn phòng phải chọn khuôn) và cột Dừng quá (giây) (ngưỡng tự ghi dừng máy riêng cho sản phẩm này; trống = ngưỡng của máy). Khai khuôn ở [[costing/shopfloor]], Danh mục › Khuôn, chỉ số máy.
- Bật thêm phân hệ chất lượng thì có cột Đo tại trạm: bấm nút trong ô, chọn Kế hoạch đo tại trạm (kế hoạch kiểm Dùng khi Tại công đoạn, ở [[inventory/quality]]), đánh dấu Đo sản phẩm đầu (phải đạt mới kết thúc lượt được; lắp khuôn trong lượt thì đo lại), ghi Đo định kỳ mỗi … phút (trạm nhắc khi đến hạn), ghi Đo mỗi … sản phẩm (theo số máy đếm từ lúc bắt đầu lượt — trạm phải gắn máy; trạm nhắc khi máy đếm tới số đến hạn), đánh dấu Đo sau thay dao (thay dao, khuôn ngoài trong lượt thì phải đo đạt sau lần thay mới kết thúc được), đánh dấu Đo khi kết thúc lượt (phải ghi mới kết thúc được). Chỉ chọn kế hoạch thì công nhân vẫn bấm được Đo thêm.

# Kiểm tại công đoạn
- Thẻ Quy trình công nghệ, cột Phải kiểm: chọn Có, chỉ đếm số hoặc Có kèm kế hoạch kiểm. Công đoạn cuối không đặt được.
- Báo cáo công đoạn phải kiểm tự lập phiếu chờ kiểm ở [[inventory/quality-checks]]. Công đoạn sau chỉ làm được số đã kiểm đạt, cột Sẵn sàng tính theo số đó.

# Lịch và năng lực
- Lịch công đoạn lập lùi từ ngày Hoàn thành dự kiến của lệnh; không kịp thì lập tiến và ghi lịch trễ.
- Dời ngày: tự đặt ngày bắt đầu, kết thúc, giờ rải đều trong khoảng; ngày dời tay được giữ khi lập lại lịch. Bấm Lịch tự động để trả về.
- Đổi ngày, thành phẩm hoặc số lượng của lệnh, hay sửa công đoạn của lệnh: lịch lệnh đó lập lại theo cách tự động, cần bấm Xếp lịch lại.
- Kết thúc công đoạn: ngừng tính tải dù chưa đủ số lượng.
- Thẻ Tải năng lực: mỗi ô là giờ tải / giờ năng lực, ô đỏ là quá tải. Bấm ô để xem công đoạn gây tải (cột Chuẩn bị: giờ chuẩn bị theo bảng giờ, ca khi có ma trận chuẩn bị — xem mục Chuẩn bị theo thứ tự). Tích Tính cả lệnh dự kiến MRP để xem trước cả kế hoạch.

# Xếp lịch theo giờ máy còn trống
Lịch lập tự động khi lưu lệnh không xét máy đã kín giờ chưa. Bấm Xếp lịch để phần mềm đặt từng công đoạn vào giờ còn trống, lệnh đứng trước giữ máy trước.
1. Thẻ Bảng lịch, bấm Xếp lịch. Bảng hiện từng lệnh: lịch cũ, lịch mới, trễ mấy ngày, vật tư nào chưa về. Chưa có gì được lưu.
2. Chọn Sát ngày phải xong (mặc định, không làm sớm quá cần) hoặc Sớm nhất có thể.
3. Bỏ chọn lệnh muốn giữ nguyên lịch. Giờ máy của lệnh đó vẫn được giữ chỗ.
4. Mục Trung tâm làm thay nêu công đoạn nào chuyển máy thì lệnh xong sớm hơn. Chọn dòng nào thì bảng xếp lại theo dòng đó.
5. Bấm số lệnh để xem từng công đoạn; bấm Phục vụ ai ở lệnh trễ để biết khách nào nhận hàng muộn.
6. Bấm Lưu lịch. Nếu có người vừa sửa lệnh hoặc báo cáo công đoạn, phần mềm tính lại và yêu cầu xem trước lần nữa.

- Công đoạn đang làm và công đoạn đã dời tay đứng yên. Riêng công đoạn đã quá ngày kết thúc mà chưa xong thì phần còn lại được xếp lại từ hôm nay.
- Thứ tự mặc định: mức ưu tiên, ngày phải xong, ngày lệnh. Đổi ở nút Tuỳ chọn. Mức ưu tiên đặt trên lệnh ở [[costing/production-orders]].
- Lịch xếp theo ngày, không chia theo giờ hay ca trong ngày.

# Bảng lịch
1. Mỗi hàng là một trung tâm, mỗi cột một ngày. Đầu ô ghi giờ đã xếp / giờ có; ô đỏ là quá tải.
2. Kéo công đoạn sang ngày khác: công đoạn bắt đầu từ ngày được thả, ngày xong tính theo giờ làm của trung tâm. Kéo sang hàng khác: chỉ được trung tâm đã khai làm thay.
3. Không kéo được chuột thì bấm vào công đoạn, chọn Bắt đầu ngày và Trung tâm rồi bấm Dời công đoạn.
4. Phần mềm vẫn cho dời khi quá tải, chồng công đoạn trước sau hoặc trễ hạn, và báo ngay các điều đó.

Biểu tượng hộp hàng có dấu x trên công đoạn đầu của lệnh: vật tư chưa về vào ngày bắt đầu. Bấm vào để xem thiếu gì, đơn nào, ngày nào về.

# Xếp giờ, ca
Khi đơn vị dùng [[costing/shopfloor|điều hành xưởng]] và đã gán ca cho trung tâm (thẻ Ca làm việc: giờ bắt đầu, kết thúc, giờ nghỉ), lịch theo ngày được chia tiếp thành giờ trong ca.
1. Bảng lịch, bấm Theo giờ, ca. Mỗi hàng là một trung tâm, nền xám là ca, gạch chéo là giờ nghỉ; mỗi thanh là một đoạn giờ của công đoạn (rê chuột xem lệnh, ca, giờ cả công đoạn). Vạch đỏ là bây giờ.
2. Phần mềm tự xếp lại giờ, ca mỗi khi lưu Xếp lịch hoặc dời công đoạn; bấm Xếp giờ, ca để xếp lại theo giờ hiện tại (ví dụ đầu ca).
   Khi xưởng báo tiến độ (trạm bắt đầu, tạm dừng, kết thúc việc; báo cáo công đoạn; kết thúc công đoạn; lệnh đổi tình trạng), phần mềm tự xếp lại trong khoảng 1 phút: việc xong sớm thì việc sau lên sớm, việc trễ thì việc sau lùi. Muốn tự quyết thì ở Tuỳ chọn chọn Chỉ nhắc: bảng giờ, ca ghi số thay đổi chưa xếp, bấm Xếp giờ, ca khi muốn.
3. Cách xếp: giờ máy từng ngày của lịch ngày được đặt vào ca của ngày đó; lệnh đứng trước (theo Thứ tự xếp lịch) lấy máy trước; trung tâm có mấy máy thì chạy song song mấy công đoạn, công đoạn dùng 2 máy chạy nhanh gấp đôi; thời gian chạy tính theo hiệu suất của trung tâm; công đoạn sau không bắt đầu trước khi công đoạn trước xong; không xếp trước giờ hiện tại. Ca chỉ khai số phút nghỉ thì số phút đó chia đều cả ca.
   Việc đang chạy ở trạm (thanh có viền xanh, chấm xanh) giữ máy trước các việc khác, kể cả lệnh gấp hơn; giờ bắt đầu là giờ trạm bấm bắt đầu; phần đã chạy (không tính lúc tạm dừng) trừ vào giờ còn lại. Chạy hết giờ dự kiến mà trạm chưa báo xong thì dòng cảnh báo Đang chạy quá giờ dự kiến nêu tên; việc sau được xếp từ bây giờ, nên hỏi xưởng còn bao lâu.
4. Công đoạn không vừa ca của ngày đã định (thiếu ca, chờ công đoạn trước) tô màu cam và được nêu ở dòng cảnh báo; phần dư dồn sang ngày làm việc sau. Nên xếp lịch lại, thêm ca hoặc thêm làm thêm giờ (mục Làm thêm giờ ngoài ca).
5. Trạm ở xưởng xếp danh sách việc theo giờ dự kiến và ghi Dự kiến ngày giờ trên từng việc.
- Trung tâm chưa gán ca thì công đoạn ở đó chỉ có lịch ngày (dòng nhắc trên bảng).

# Kéo thả trên bảng giờ, ca
Người lập lịch tự đặt giờ cho một công đoạn (cần quyền lập / sửa chứng từ).
1. Kéo thanh của công đoạn sang trái / phải để đổi giờ bắt đầu (bước 15 phút; nhãn cạnh con trỏ ghi trung tâm, giờ, ngày sẽ thả), kéo lên / xuống sang hàng trung tâm khác để chuyển sang trung tâm làm thay. Thả xong công đoạn được **ghim** (thanh có biểu tượng ghim, viền dưới đậm), giờ, ca xếp lại ngay.
2. Không kéo được: bấm (hoặc chọn thanh bằng phím Tab rồi Enter) để mở hộp, chọn ngày, giờ bắt đầu, trung tâm, cách đặt rồi bấm Ghim giờ. Hộp này cũng có nút Bỏ ghim.
   Cách đặt khi thả chọn ở ô **Khi thả** trên thanh công cụ (phần mềm nhớ lựa chọn trên máy này; nhãn cạnh con trỏ ghi cách đang dùng):
   - **Chèn** (mặc định): như mục 3 — đúng giờ thả, việc khác dời ra sau.
   - **Chỉ giờ trống**: phần mềm tìm khoảng trống đầu tiên từ giờ thả đủ cho cả công đoạn chạy liền theo ca mà không chồng việc đang xếp (số máy còn trống đủ số máy công đoạn dùng), rồi ghim vào đó; các việc khác giữ nguyên. Không còn khoảng trống trong 60 ngày thì báo lỗi.
   - **Cho chồng**: đúng giờ thả dù máy đã có việc — hai việc chạy chồng (thanh viền đứt đỏ, hàng máy thêm dòng), các việc khác không dời, ghim cho chồng không giữ chỗ cho ghim sau. Thông báo nêu việc bị chồng khi vượt số máy. Dùng khi biết máy thật còn chạy được (ví dụ việc nhỏ làm xen, máy dự phòng chưa khai).
   Đánh dấu **Kéo cả công đoạn sau** (thanh công cụ, hoặc ô Cả các công đoạn sau của lệnh trong hộp ghim) thì thả một công đoạn xong, các công đoạn sau của lệnh được ghim nối tiếp: mỗi công đoạn bắt đầu lúc công đoạn trước xong (theo ca của trung tâm của nó), cùng cách thả; thông báo ghi giờ từng công đoạn. Công đoạn đang chạy ở trạm thì bỏ qua (giờ theo thực tế); trung tâm chưa gán ca thì dừng ghim chuỗi từ công đoạn đó. Hộp ghim có nút Bỏ ghim cả chuỗi khi đánh dấu ô này.
3. Cách xếp khi có ghim (chế độ chèn): công đoạn ghim chạy liền từ giờ đã chọn theo ca (qua giờ nghỉ, sang ca / ngày sau nếu cần), toàn bộ giờ còn lại của công đoạn; lịch ngày của công đoạn đổi theo giờ đã xếp. Các việc khác của máy đó không chen giữa khung đã ghim: phần của ngày không vừa trước khung thì bắt đầu sau khung (việc sau dời ra sau).
   Giờ đã chọn đã có việc đang chạy ở trạm hoặc công đoạn ghim khác (hết máy), hoặc nằm ngoài ca, thì công đoạn bắt đầu ở giờ trống kế tiếp — thông báo sau khi thả ghi rõ.
4. Phần mềm không chặn mà chỉ báo khi công đoạn ghim bắt đầu trước khi công đoạn trước của chuỗi xong, hay lệnh xong sau ngày phải xong. Công đoạn sau của chuỗi vẫn chờ công đoạn ghim xong.
5. Ghim được giữ khi xếp giờ, ca lại (lưu Xếp lịch, xưởng báo tiến độ, làm thêm giờ). Ghim bị bỏ khi dời công đoạn sang ngày khác ở bảng lịch theo ngày, lập lại lịch của lệnh, sửa ngày hay sửa các công đoạn của lệnh; bỏ ghim thì giờ xếp tự động lại nhưng vẫn giữ ngày đã dời.
- Không kéo được việc đang chạy ở trạm (giờ theo thực tế) hay vào giờ đã qua; ghim vào giờ đã qua mà chưa chạy thì xếp từ bây giờ. Sang trung tâm khác phải là trung tâm làm thay đã khai và có ca; công đoạn đã báo cáo không đổi trung tâm.

# Làm thêm giờ ngoài ca
Lên kế hoạch tăng ca cho trung tâm khi máy kín giờ: khung làm thêm cộng vào năng lực của ngày (kể cả thứ bảy, chủ nhật, ngày lễ).
1. Thẻ Làm thêm giờ, bấm Thêm làm thêm giờ. Chọn các trung tâm, Từ ngày, Đến ngày (tối đa 62 ngày), các thứ trong tuần (ví dụ chỉ T7), Từ giờ, Đến giờ (nhỏ hơn giờ bắt đầu là sang hôm sau), số phút nghỉ, Số máy làm thêm (trống = mọi máy của trung tâm), ghi chú. Bấm Lưu: mỗi trung tâm mỗi ngày thành một dòng.
2. Năng lực ngày = (giờ trong ca × số máy của trung tâm + giờ làm thêm (đã trừ nghỉ) × số máy làm thêm) × hiệu suất. Cột Giờ máy = giờ làm thêm × số máy làm thêm. Bảng lịch ghi "+… làm thêm" trên ô ngày; lịch năng lực trong hộp trung tâm ghi dấu +.
3. Bảng giờ, ca xếp lại ngay: khung làm thêm hiện sọc cam ghi "Làm thêm" (kèm "(N máy)" khi chỉ một số máy làm thêm), phần dồn của công đoạn được đặt vào đó; chỉ làm thêm N máy thì sọc cam chỉ phủ N hàng máy đầu và chỉ các hàng đó nhận việc trong khung. Muốn lịch theo ngày dùng giờ làm thêm (ví dụ thêm thứ bảy) thì bấm Xếp lịch rồi Lưu lịch.
4. Sửa (nhấp đúp hoặc nút bút) chỉ đổi ngày, giờ, nghỉ, số máy, ghi chú của một dòng; nút thùng rác bỏ dòng đó. Mỗi lần thêm / sửa / bỏ đều xếp lại giờ, ca và ghi nhật ký.
- Không cho trùng ca của trung tâm (ca của ngày làm việc, cả ca đêm hôm trước) hay lần làm thêm khác.
- Cảnh báo theo luật lao động (Điều 107 Bộ luật Lao động 2019, Điều 60, 61 Nghị định 145/2020): ngày làm việc không quá 50% giờ làm việc bình thường (lấy ca dài nhất của trung tâm trừ nghỉ; chưa khai ca thì Giờ mỗi ca), ngày nghỉ không quá 12 giờ, tháng không quá 40 giờ, năm không quá 200 giờ (300 giờ nếu chọn ở Tuỳ chọn cho ngành, nghề được phép). Giới hạn tính theo người lao động; phần mềm cộng theo trung tâm (coi như cùng tổ làm) và chỉ cảnh báo, không chặn. Lần làm thêm từ hôm nay đến 31 ngày tới mà vượt giới hạn (cộng dồn cả phần đã làm từ đầu tháng, đầu năm) được nhắc ở Việc cần làm.
- Đồng ý của người lao động, phân người làm thêm và tiền lương làm thêm (ít nhất 150% ngày thường, 200% ngày nghỉ hằng tuần, 300% ngày lễ, tết) theo dõi ở phần mềm nhân sự. Công suất bình thường để tính chi phí chung cố định trên mức bình thường ([[costing/run]]) không cộng giờ làm thêm.

# Chuẩn bị theo thứ tự (đổi khuôn, màu, cỡ)
Dùng khi giờ chuẩn bị máy tuỳ việc chạy trước: in, sơn, nhựa đổi màu từ đậm sang nhạt lâu hơn nhạt sang đậm; cùng khuôn chạy liền thì không phải lắp lại.
1. Thẻ Chuẩn bị theo thứ tự, bấm Thêm nhóm: nhập Mã, Tên nhóm (một màu, một khuôn, một cỡ...).
2. Thẻ Quy trình công nghệ, cột Nhóm chuẩn bị (hiện khi đã có nhóm): chọn nhóm cho công đoạn. Lệnh lập sau đó chụp nhóm theo; lệnh đã lập đổi nhóm ở [[costing/production-orders]], nút Sửa công đoạn.
3. Ma trận giờ chuẩn bị, dạng Bảng chéo: chọn Trung tâm (hoặc Mọi trung tâm); hàng là nhóm máy vừa chạy (Từ), cột là nhóm sắp chạy (Sang), ô là giờ chuẩn bị. Hàng Bất kỳ dùng khi máy đang ở nhóm không có hàng riêng hoặc chưa biết. Dạng Danh sách nhập từng dòng (trung tâm, từ nhóm, sang nhóm, giờ, ghi chú). Bấm Lưu ma trận: giờ, ca xếp lại ngay.
4. Bảng giờ, ca: công đoạn có nhóm lấy giờ chuẩn bị theo việc kết thúc gần nhất trước nó trên cùng máy, thay cho giờ chuẩn bị của quy trình; thanh ghi mã nhóm, di chuột (hoặc bấm vào thanh) xem "Chuẩn bị … giờ (đổi A → B; quy trình … giờ)". Dùng nhiều máy cùng lúc thì lấy máy đổi lâu nhất.
- Thứ tự tìm dòng: trung tâm này, đúng cặp → trung tâm này, từ Bất kỳ → mọi trung tâm, đúng cặp → mọi trung tâm, từ Bất kỳ. Hàng Bất kỳ chỉ áp khi đổi sang nhóm khác hoặc chưa biết máy đang ở nhóm nào; cùng nhóm chạy liền là 0 giờ, trừ khi nhập ô cùng hàng cùng cột (vệ sinh nhẹ). Không có dòng nào: khác nhóm, hoặc chưa biết, dùng giờ chuẩn bị của quy trình.
- Công đoạn đã báo số hoặc đang chạy ở trạm đã chuẩn bị xong, không tính lại; công đoạn không gắn nhóm giữ giờ của quy trình. Công đoạn ghim thì lịch ngày theo giờ đã xếp.
- Lịch theo ngày, Tải năng lực, giờ còn lại của công đoạn lệnh dùng giờ chuẩn bị mà bảng giờ, ca đã tính ở lần xếp gần nhất (chú thích ghi "chuẩn bị … giờ theo bảng giờ, ca (quy trình … giờ)"; cột Giờ còn lại của lệnh có dấu *). Công đoạn chưa có giờ, ca (trung tâm chưa khai ca, lệnh mới chưa xếp) hoặc vừa đổi trung tâm, nhóm, giờ chuẩn bị thì dùng giờ của quy trình tới lần xếp sau. Lệnh dự kiến của MRP luôn theo quy trình. Vì vậy lần đầu bấm Xếp lịch có thể còn theo quy trình; Xếp lịch lần nữa thì giờ từng ngày theo giờ chuẩn bị mới.
5. Tự gom việc cùng nhóm trong ngày: tích trung tâm muốn gom (máy in, tổ sơn...; lắp ráp thì thường không), bấm Lưu — giờ, ca xếp lại ngay; bảng giờ, ca ghi "gom nhóm" dưới tên trung tâm.
- Trung tâm gom: trong mỗi ngày của lịch ngày, phần mềm không xếp theo thứ tự lệnh mà chọn lần lượt việc mất ít giờ máy nhất — giờ chờ (máy trống, công đoạn trước của lệnh xong) cộng giờ chuẩn bị theo ma trận. Vì vậy việc cùng nhóm chạy liền nhau; hết nhóm thì sang nhóm đổi ít giờ nhất (ví dụ trắng → vàng → đen); bằng nhau thì theo thứ tự xếp lệnh. Việc dở từ hôm trước làm tiếp trước.
- Gom chỉ đổi thứ tự trong ngày: việc không chạy sớm hay muộn hơn ngày của lịch ngày (vật tư, hạn giao không đổi). Ngày quá tải thì việc xếp cuối dồn sang ngày sau như khi không gom. Việc đang chạy ở trạm và việc ghim giữ nguyên; trung tâm không tích vẫn theo thứ tự lệnh — muốn gom tay thì kéo thả trên bảng giờ, ca, hoặc đặt ưu tiên lệnh.
- Nhóm đang dùng ở quy trình hay lệnh đang mở thì không xoá được: bỏ tích Đang dùng.

# Tính thử trong quy trình
- Thời gian sản xuất: nhập số lượng, ngày phải xong để biết phải bắt đầu ngày nào.
- Giá định mức từ quy trình: nhập Cỡ lô; bấm Lưu vào giá thành định mức để ghi sang [[costing/standard-costs]] (phần nguyên vật liệu giữ theo định mức hiện hành).

# Phần mềm tự kiểm tra
- Số đạt của công đoạn sau không vượt số đạt công đoạn trước; công đoạn trước phải kiểm thì không vượt số đã kiểm đạt; không làm lại quá số đang chờ làm lại; công đoạn cuối không vượt số kế hoạch của lệnh.
- Ngày báo cáo không trước ngày lệnh, không sau hôm nay; tháng chưa khoá sổ, chưa tính giá thành.
- Số máy dùng đồng thời không quá số máy của trung tâm; một tài sản chỉ gắn một trung tâm.
- Trung tâm đang dùng trong quy trình, lệnh thì không xoá được: bỏ tích Đang dùng.

# Lưu ý
! Sửa quy trình chỉ áp dụng cho lệnh lập sau đó. Lệnh đã lập sửa ở [[costing/production-orders]], thẻ Công đoạn, nút Sửa công đoạn.
- Quyền: lập / sửa chứng từ để báo cáo; sửa danh mục để khai trung tâm, quy trình; quản trị hệ thống để đặt số ngày xét quá tải, thứ tự xếp lệnh, cách xếp lại giờ, ca (tự động / chỉ nhắc) ở nút Tuỳ chọn.
- Xếp lịch không sửa ngày Hoàn thành dự kiến trên lệnh. [[costing/mrp]] và khả năng đáp ứng đơn bán lấy ngày theo lịch đã xếp.

# Liên quan
- [[costing/run]], [[costing/mrp]], [[assets/maintenance]].
`;

g['costing/plants'] = `
# Màn này dùng để làm gì
Khai các nhà máy của đơn vị, kho và trung tâm công việc nào thuộc nhà máy nào, mặt hàng làm ở đâu hoặc lấy từ nhà máy nào. Dùng khi các nhà máy chung một sổ kế toán. Công ty con, chi nhánh có sổ riêng thì lập đơn vị riêng.

# Trước khi bắt đầu
- Quản trị bật Nhiều nhà máy ở [[sys/modules]]. Khi bật, phần mềm lập sẵn nhà máy NM1 và đưa toàn bộ kho, trung tâm, lệnh sản xuất đang có vào đó.
- Khai kho ở [[inventory/warehouses]], trung tâm công việc ở [[costing/operations]].
- Quyền: sửa danh mục để khai; quản trị hệ thống để đổi cách tính giá thành.

# Thêm nhà máy
1. Thẻ Nhà máy, bấm Thêm nhà máy. Nhập Mã, Tên nhà máy.
2. Đánh dấu Kho thuộc nhà máy, Trung tâm công việc. Kho đang ở nhà máy khác thì có ghi chú bên cạnh, đánh dấu là chuyển sang.
3. Chọn Kho vật tư mặc định, Kho thành phẩm mặc định: lệnh sản xuất, đơn mua lập từ hoạch định tự điền theo đây.
4. Bấm Lưu. Vụ việc tập hợp chi phí để trống thì phần mềm tự lập theo mã nhà máy.

# Khai nơi làm của mặt hàng
1. Thẻ Nơi làm của mặt hàng, chọn Mặt hàng, bấm Khai nơi làm.
2. Mỗi nhà máy chọn cách lấy hàng: Tự động (có định mức thì sản xuất, không có thì mua), Sản xuất, Mua, hoặc Điều chuyển.
3. Điều chuyển: chọn nhà máy cấp hàng và số ngày vận chuyển. [[costing/mrp]] sẽ đề xuất điều chuyển, không đề xuất mua.
4. Sản phẩm có nhiều bộ định mức thì chọn được bộ riêng cho từng nhà máy.

# Giá thành từng nhà máy
- Riêng từng nhà máy (mặc định): mỗi nhà máy một vụ việc. Lệnh sản xuất không ghi vụ việc thì tự lấy vụ việc của nhà máy. Khi tính ở [[costing/run]], chọn cách tính Theo vụ việc.
- Chi phí chung của một nhà máy (điện, khấu hao xưởng): ghi sổ kèm vụ việc của nhà máy đó, phần mềm chỉ phân bổ cho các lệnh của nhà máy đó. Chi phí không ghi vụ việc là chi phí chung cả đơn vị.
- Tính chung: như khi chưa có nhiều nhà máy.

# Phần mềm tự kiểm tra
- Không chuyển kho, trung tâm sang nhà máy khác khi còn lệnh sản xuất hoặc lệnh điều chuyển đang dùng.
- Không để hai nhà máy lấy cùng một mặt hàng của nhau.
- Mỗi vụ việc chỉ gom chi phí của một nhà máy khi tính giá thành riêng.

# Lưu ý
! Chỉ tắt được Nhiều nhà máy khi còn một nhà máy đang dùng và không còn lệnh điều chuyển mở.
- Kho, trung tâm thêm mới vào nhà máy mặc định cho đến khi được chọn ở nhà máy khác.

# Liên quan
- [[inventory/plant-transfers]], [[costing/production-orders]], [[costing/operations]], [[costing/mrp]], [[costing/run]].
`;

g['costing/toll-orders'] = `
# Màn này dùng để làm gì
Theo dõi việc nhận gia công cho khách: khách giao vật tư, đơn vị làm và thu tiền công. Màn giữ sổ vật tư của khách, lập lệnh sản xuất, giao hàng, lập hoá đơn tiền công và quyết toán vật tư.
Thuê bên ngoài làm cho mình thì dùng [[inventory/subcontract]].

# Trước khi bắt đầu
- Quản trị bật Nhận gia công cho khách ở [[sys/modules]].
- Khách hàng đã có trong danh mục và được đánh dấu khách hàng.
- Khai một mặt hàng loại Dịch vụ (ví dụ Tiền công gia công) ở [[inventory/items]] để ghi trên hoá đơn.
- Khai sản phẩm và vật tư của khách như mặt hàng thường. Chúng không vào tồn kho của đơn vị khi nhận ở màn này.

# Lập đơn
1. Bấm Thêm đơn. Chọn Khách hàng, Ngày giao, Khách hẹn giao vật tư, Nơi để hàng của khách, Dịch vụ ghi trên hoá đơn.
2. Nhập sản phẩm, Số lượng, Đơn giá công, VAT.
3. Khai vật tư cho 1 sản phẩm và Hao hụt cho phép %. Cột Ai cung cấp: Khách giao hoặc Của đơn vị (chỉ, bao bì…). Sản phẩm có định mức ở [[costing/boms]] thì tự điền, hoặc bấm Lấy từ định mức sản xuất.
4. Bấm Lưu. Phần mềm lập một vụ việc riêng để tập hợp chi phí của đơn.

# Số dư khi bắt đầu dùng phần mềm
- Vật tư của khách đang giữ từ trước: lập đơn, rồi bấm Nhập số dư từ Excel với các cột Số đơn, Mã vật tư, Số lượng, Số lô, Quy cách. Mỗi đơn có một phiếu nhận ghi "Số dư đầu kỳ" vào ngày đơn. Có dòng lỗi (sai số đơn, mã, vật tư chưa có trong định mức của đơn) thì không ghi gì.

# Các bước thực hiện
1. Nhận vật tư: ghi số thực nhận, số lô, quy cách, phẩm chất, số phiếu của khách.
2. Lập lệnh sản xuất: lệnh nằm ở [[costing/production-orders]], xếp lịch và báo công đoạn như lệnh thường. Vật tư của đơn vị xuất bằng phiếu xuất kho theo lệnh.
3. Đưa vào sản xuất: ghi số vật tư của khách giao cho xưởng. Xưởng trả lại thì chọn Phiếu khác, Nhập lại từ xưởng.
4. Báo hoàn thành ở lệnh sản xuất, rồi bấm Giao thành phẩm. In phiếu ở thẻ Phiếu để khách ký.
5. Lập hoá đơn tiền công: số lượng lấy theo số đã giao. Hoá đơn chưa ghi sổ, kiểm tra rồi ghi sổ và phát hành ở [[sales/invoices]].
6. Quyết toán: khi đã làm xong, giao hết và không còn giữ vật tư của khách. In biên bản cho hai bên ký.

# Phiếu khác
- Trả vật tư cho khách: phần thừa.
- Vật tư hỏng, mất: phải có lý do, tính vào số đã dùng khi quyết toán.
- Chuyển sang đơn khác: chỉ giữa hai đơn của cùng khách.
- Phần được giữ: khách cho đơn vị phần thừa. Phần mềm nhập kho theo đơn giá bạn nhập, ghi Có tài khoản đã chọn.
- Trả phế liệu: chỉ để ghi nhận và in lên biên bản.

# Cách tính
- Được dùng = định mức × (1 + hao hụt cho phép) × số sản phẩm hoàn thành.
- Vượt mức = đã dùng + hỏng mất − được dùng.

Ví dụ: nhận 1.050 m vải, làm 500 áo, định mức 2 m, hao hụt 3%. Được dùng 1.030 m, thực dùng 1.040 m, trả khách 10 m. Vượt mức 10 m.

# Hạch toán phần mềm tự sinh
- Nhận, dùng, trả vật tư và giao thành phẩm của khách: không có bút toán.
- Hoá đơn tiền công: Nợ 131 / Có 511, 3331. Doanh thu chỉ gồm tiền công.
- Giá vốn: cuối tháng tính giá thành Theo vụ việc ở [[costing/run]], phần chi phí của đơn ghi Nợ 632 / Có 154.
- Bồi thường vật tư dùng quá mức: Nợ, Có theo tài khoản bạn chọn khi quyết toán.

# Phần mềm tự kiểm tra
- Vật tư của khách không âm ở bất kỳ ngày nào. Giao không quá số làm xong, hoá đơn không quá số đã giao.
- Lệnh sản xuất không quá số lượng của đơn.
- Tháng đã tính giá thành hoặc đã khoá sổ: không thêm, xoá phiếu giao thành phẩm, vì số giao là căn cứ ghi giá vốn. Huỷ tính giá thành tháng đó trước.
- Phần vượt mức phải ghi cách xử lý đã thống nhất: khách chấp nhận hoặc bồi thường.
- Đơn đã có phiếu, lệnh hoặc hoá đơn thì không xoá, không huỷ được. Lệnh sản xuất còn vật tư của khách trong xưởng thì phải nhập lại rồi mới huỷ.
- Khách chưa giao đủ vật tư cho lệnh: bảng lịch và Việc cần làm nhắc, [[costing/mrp]] không đề xuất mua.

# Lưu ý
! Vượt mức xem lúc đang làm chưa chính xác: vật tư đã vào xưởng nhưng sản phẩm chưa xong vẫn tính là đã dùng.
! Hoá đơn sửa số lượng ở màn khác thì đơn không tự đổi theo, thẻ Hoá đơn tiền công báo chữ đỏ. Xoá hoá đơn rồi lập lại từ đơn.
- Thẻ Hàng của khách đang giữ: số lượng theo khách, đơn, lô, quy cách tại một ngày. Dùng đối chiếu với khách và thuyết minh báo cáo tài chính.
- Đã quyết toán mà cần sửa: bấm Mở lại. Phiếu bồi thường bị xoá theo.
- Bảng định mức nộp hải quan ở [[costing/customs-norms]] tính các lệnh của đơn có Mã loại hình E21 / E23: vật tư khách giao lấy theo phiếu Đưa vào sản xuất trừ Nhập lại từ xưởng của từng lệnh. Đơn không có mã loại hình (gia công trong nước) không vào bảng.
- Hợp đồng gia công với thương nhân nước ngoài: chọn Mã loại hình E21 (hoặc E23) trên đơn. Sổ vật tư, thành phẩm của khách thuộc các đơn này là số liệu báo cáo quyết toán loại hình gia công ở [[costing/customs-settlement]]. Ô chỉ hiện khi bật phân hệ Hàng xuất khẩu, hải quan.

# Liên quan
- [[costing/production-orders]], [[costing/operations]], [[costing/run]], [[inventory/subcontract]].
`;

g['costing/shopfloor'] = `# Màn này dùng để làm gì
Điều hành xưởng bằng máy tính bảng đặt cạnh máy. Công nhân bấm bắt đầu, tạm dừng, kết thúc và báo số đạt, hỏng ngay tại máy; phần mềm tự ghi báo cáo công đoạn với giờ máy, giờ công thật. Văn phòng xem tình hình từng máy, nhận lời gọi hỗ trợ, sửa lý do dừng máy, khai trạm, công nhân, lý do dừng và ca làm việc.

# Trước khi bắt đầu
- Quản trị bật Điều hành xưởng ở [[sys/modules]].
- Lệnh sản xuất có công đoạn, mỗi công đoạn làm ở một trung tâm công việc ([[costing/operations]]). Muốn ghi được máy thì gắn máy vào trung tâm ở đó.
- Báo cho người lao động biết hệ thống ghi giờ bắt đầu, kết thúc và sản lượng của từng người trước khi dùng.

# Khai báo
Các thẻ khai báo nằm ở nhóm Danh mục (hàng nút trên cùng: Giám sát, Danh mục, Kết nối).
1. Danh mục › Công nhân: bấm Thêm công nhân, nhập Mã nhân viên (nên trùng mã ở phần mềm nhân sự), Họ tên, Tổ, PIN 4–6 số, Mã thẻ (nếu dùng thẻ). Đánh dấu Tổ trưởng cho người duyệt sản lượng của tổ (phải có Tổ và PIN). Ô Đăng nhập ở trạm: Mã nhân viên + PIN, hoặc Quét thẻ (chỉ đưa thẻ vào máy đọc hay quét mã trên thẻ bằng camera, không hỏi PIN; mỗi người giữ thẻ của mình).
2. Danh mục › Lý do dừng: khai các lý do dừng máy. Đánh dấu Dừng có kế hoạch cho họp đầu ca, bảo trì định kỳ, không có đơn. Đánh dấu Gọi bảo trì cho hỏng máy.
3. Danh mục › Ca làm việc: bấm Thêm ca, nhập giờ bắt đầu, kết thúc, giờ nghỉ cụ thể (ví dụ 10:00-10:15, 12:00-12:30) hoặc chỉ số phút nghỉ, chọn trung tâm áp dụng, bấm Lưu. Tăng ca ngoài các ca này (một số ngày) khai ở [[costing/operations]], thẻ Làm thêm giờ; trạm đang trong khung làm thêm thì ca ghi "Làm thêm". Mã ca không được đặt là "Làm thêm".
4. Danh mục › Trạm (quản trị): bấm Thêm trạm, chọn Loại Trạm tại máy, Trung tâm công việc, Máy. Lưu xong hộp Mã trạm hiện mã và đường dẫn gắn trạm, chỉ một lần. Mở đường dẫn đó trên máy tính bảng. Loại Màn hình tổng xưởng dùng cho TV, chỉ xem.

# Ở xưởng
1. Công nhân bấm Đăng nhập, nhập mã và PIN (hoặc quét thẻ nếu đơn vị chọn quét thẻ). Nhiều người cùng làm một máy thì cùng đăng nhập.
2. Danh sách việc xếp theo giờ dự kiến của Xếp giờ, ca ([[costing/operations]], Bảng lịch); mỗi việc ghi Dự kiến ngày giờ (màu cam nếu không vừa ca). Bấm bắt đầu, kết thúc ở trạm thì giờ dự kiến của các việc sau tự cập nhật sau ít phút (trừ khi đơn vị chọn chỉ nhắc). Chọn việc trong danh sách hoặc bấm Quét phiếu (phiếu in ở [[costing/production-orders]], nút In phiếu công đoạn), máy bắt đầu tính giờ.
3. Công đoạn cần khuôn: bấm Lắp khuôn, quét mã khuôn. Đang làm thì bấm Nạp vật tư, quét số lô trên nhãn để biết lô nào vào máy nào.
4. Bấm Tạm dừng, Tiếp tục khi cần. Xong bấm Kết thúc, báo số, nhập số Đạt, Hỏng, Cần làm lại và lý do hỏng.
   Tỷ lệ hỏng của trung tâm trong ngày vượt giới hạn đã chốt ở [[inventory/spc]] thì trạm hiện dòng cảnh báo "bất thường" khi số đã gửi lên máy chủ — báo tổ trưởng, kiểm tra máy.
5. Máy dừng thì bấm Dừng máy, chọn lý do (chưa rõ thì chọn sau); chạy lại phải có lý do. Bấm Gọi hỗ trợ để gọi Vật tư, Chất lượng, Bảo trì hoặc Tổ trưởng.
6. Công đoạn có kế hoạch đo tại trạm ([[costing/operations]], cột Đo tại trạm): màn đang làm hiện dải Đo kiểm — sản phẩm đầu chưa đo / chưa đạt / đạt, giờ đến hạn đo định kỳ (vàng khi quá hạn), đã đo khi kết thúc chưa, số máy đếm đến hạn đo (vàng khi máy đã đếm tới), đã đo sau lần thay dao chưa. Bấm Đo kiểm, chọn lúc đo, người đo (khi có nhiều người), nhập từng giá trị (ô đỏ là ngoài yêu cầu), chọn Đạt / Không đạt cho chỉ tiêu định tính, bấm Ghi phiếu đo. Trạm báo ngay đạt hay không và điểm bất thường nếu số đo vượt giới hạn kiểm soát đã chốt ([[inventory/spc]]). Bấm Kết thúc khi chưa đo đủ thì trạm báo và mở luôn hộp đo.
   Thước đo điện tử: thước (hoặc bộ chuyển) kiểu bàn phím USB thì chọn ô đo rồi bấm nút gửi trên thước — số vào ô, tự sang ô kế (gõ tay rồi Enter cũng sang ô kế). Thước nối cổng COM (RS-232, bộ chuyển USB ra cổng COM): trong hộp đo bấm Cài cổng, chọn Tốc độ, Bit dữ liệu, Chẵn lẻ, Bit dừng theo tài liệu thước, bấm Nối thước, chọn cổng — từ đó bấm nút gửi trên thước thì số vào ô đang chọn (ô đã có số thì vào ô trống kế tiếp) rồi sang ô sau; lần sau mở hộp đo trạm tự nối lại. Nối cổng COM cần trình duyệt Chrome hoặc Edge trên máy tính và trang trạm mở qua https; không có thì chỉ dùng được thước kiểu bàn phím. Thước gửi dòng không có số, hoặc đã đủ số đo, thì hộp đo báo, không ghi đè — xoá ô cần đo lại rồi gửi lại.
   Thay dao, mũi khoan, lưỡi cắt (không qua quét khuôn): bấm Thay dao, nhập hoặc chọn mã dao (trạm nhớ các mã đã dùng), chọn lý do Mòn / Gãy, mẻ / Định kỳ / Khác, người thay, bấm Ghi thay dao. Công đoạn có Đo sau thay dao thì trạm mở luôn hộp đo lúc Sau thay dao.
7. Máy đã kết nối: góc phải hiện máy đang chạy, đang dừng hay mất tín hiệu, và số máy đếm từ lúc bắt đầu. Máy dừng quá ngưỡng thì phần mềm tự ghi dừng máy và tạm dừng việc; máy chạy lại thì tự tiếp tục. Lần dừng máy tự ghi chưa có lý do hiện thành dòng vàng: bấm vào để chọn lý do. Khi Kết thúc, số đạt điền sẵn = số máy đếm trừ hỏng, làm lại.
8. Mất mạng vẫn bấm được: màn hiện số thao tác chờ gửi, có mạng lại tự gửi bù, không ghi trùng.
9. Tổ trưởng duyệt sản lượng ngay tại trạm (khi đơn vị đã đánh dấu tổ trưởng): bấm Tổ trưởng duyệt, nhập mã (hoặc quét thẻ) và PIN, bấm Mở sổ duyệt. Sổ hiện sản lượng từng người cùng tổ 7 ngày gần nhất (tháng chưa chốt), mặc định các dòng Chưa xác nhận; bấm Tất cả để xem cả dòng đã xác nhận. Bấm Xác nhận tất cả, hoặc đánh dấu dòng rồi bấm Xác nhận đã chọn / Bỏ xác nhận. Số sai: đánh dấu một dòng, bấm Sửa số, nhập Số làm, Số lỗi, Giờ, Lý do, bấm Ghi số sửa — dòng về Chưa xác nhận, kiểm lại rồi xác nhận. Để yên 2 phút thì sổ tự đóng.

# Các thẻ ở văn phòng
Hàng nút trên cùng chọn nhóm, hàng dưới chọn thẻ: Giám sát (Tình hình xưởng, Gọi hỗ trợ, Dừng máy, Truy xuất tại máy, Đo tại trạm), Danh mục (Trạm, Công nhân, Lý do dừng, Ca làm việc, Khuôn, chỉ số máy), Kết nối (Kết nối máy).
- Tình hình xưởng: mỗi trạm một ô màu (đang chạy, tạm dừng, máy dừng, chờ việc), lệnh đang làm, đạt hôm nay, người có mặt. Trung tâm có ca: dòng Ca … đạt / chỉ tiêu. Tự làm tươi 15 giây.
- Gọi hỗ trợ: chọn lời gọi, bấm Nhận rồi Đã xử lý xong. Lời gọi chờ quá 10 phút hiện ở việc cần làm.
- Dừng máy: bấm Sửa lý do để sửa, bắt buộc ghi lý do sửa. Cột Ghi bởi cho biết trạm bấm hay máy tự ghi. Chọn lần dừng của trạm có máy, bấm Lập lệnh bảo trì: phần mềm lập lệnh bảo trì thường xuyên cho máy, ghi sẵn thời gian dừng, gắn với lần dừng; ghi chi phí và hoàn thành ở [[assets/maintenance]].
- Công nhân: bấm Nhập Excel (cột Mã nhân viên, Họ tên, Tổ, PIN, Mã thẻ, Tổ trưởng — x là tổ trưởng) hoặc kéo từ phần mềm nhân sự ở [[costing/worker-output]], thẻ Kết nối HRM.
- Khuôn, chỉ số máy: bấm Khai khuôn, chọn tài sản hoặc công cụ, nhập Sản phẩm mỗi lần dập, Tuổi thọ. Bấm In nhãn để in mã QR (KH:mã khuôn) dán lên khuôn, quét khi lắp. Số lần dập = số làm / sản phẩm mỗi lần dập. Phần dưới khai chỉ số máy tự lấy từ xưởng: chọn máy hoặc khuôn, Đơn vị đo (trùng đơn vị ở kế hoạch bảo trì theo chỉ số), Lấy từ giờ chạy, số sản phẩm hoặc số lần dập, Ngày mốc, Chỉ số mốc.
- Kết nối máy (quản trị): bấm Thêm bộ thu, ghi lại mã bộ thu (chỉ hiện một lần) để bộ phận tin học cài chương trình thu số liệu ở xưởng. Bấm Gắn máy: chọn trạm, bộ thu, giao thức Modbus TCP, OPC UA hoặc MQTT, địa chỉ máy, địa chỉ bộ đếm và tín hiệu chạy (lấy từ tài liệu máy hoặc người lập trình PLC), Bộ đếm tụt xuống (Quay vòng qua giá trị lớn nhất, hoặc Chỉ cộng phần tăng khi máy reset bộ đếm), Sản phẩm mỗi lần đếm, Tự ghi dừng máy khi dừng quá bao nhiêu giây (mặc định 180), Báo mất tín hiệu sau bao nhiêu giây không có số liệu. Bảng dưới nêu trạng thái từng máy, số đếm hôm nay, lỗi bộ thu báo; chọn máy để xem số đếm theo giờ.
- OPC UA: ô Đăng nhập máy chủ chọn Ẩn danh, Tên, mật khẩu (mật khẩu đặt trong biến môi trường trên máy bộ thu) hoặc Chứng thư người dùng (X.509). Chứng thư lấy từ Bộ thu tự tạo (dấu vân tay hiện khi chọn bộ thu; tệp công khai pki/user/certs/user.der trên máy bộ thu đưa người quản trị máy chủ gán quyền) hoặc Tệp PFX trên máy bộ thu (chứng thư đơn vị cấp: đường dẫn đầy đủ, biến môi trường chứa mật khẩu tệp). ERP không lưu khoá riêng, mật khẩu.
- OPC UA mặc định SignAndEncrypt, Basic256Sha256. Chọn bộ thu để thấy dấu vân tay chứng thư của bộ thu (đưa người quản trị máy để máy tin cậy) và chứng thư máy chủ chờ tin cậy: đối chiếu dấu vân tay rồi bấm Tin cậy. Ô Giữ số liệu máy: số ngày giữ số đếm theo phút; để trống thì giữ hết.
- Đo tại trạm: các phiếu đo theo ngày (lọc Chỉ phiếu không đạt); nhấp đúp xem từng giá trị, người đo; phiếu không đạt bấm Lập phiếu không phù hợp (điền sẵn lệnh, công đoạn). Số đo vào [[inventory/spc]] với nguồn Đo tại trạm.
  Cột Số đếm là số máy đếm lúc đo (đo theo số sản phẩm), cột Sau thay dao là lần thay dao phiếu đo kiểm. Bấm Thay dao để xem các lần thay dao, khuôn ngoài ở trạm: dao, lý do, lệnh, công đoạn, người thay; cột Đo sau thay cho biết phiếu đo nào kiểm lần thay đó, Chưa đo là chưa có phiếu.
- Truy xuất tại máy: chọn Lô thành phẩm hoặc Lô vật tư, nhập số lô, bấm Truy xuất: ra trạm, máy, khuôn, người làm, lô vật tư đã nạp.

# Cách tính
- Giờ máy = thời gian từ Bắt đầu đến Kết thúc trừ lúc tạm dừng, máy dừng.
- Giờ công = cộng giờ của từng người có mặt trong lúc máy chạy; giờ của từng người ghi riêng.
- Ngày báo cáo là ngày kết thúc theo giờ Việt Nam.
- Số làm, số lỗi của từng người chia theo giờ có mặt; xem, sửa, xác nhận ở [[costing/worker-output]].
- Số máy đếm của lượt làm = số cộng dồn của bộ thu lúc kết thúc trừ số lúc bắt đầu, nhân Sản phẩm mỗi lần đếm; sai lệch tối đa một chu kỳ gửi của bộ thu ở mỗi đầu. Số lưu lại để đối chiếu với số công nhân báo. Số đếm theo phút dùng cho báo cáo theo giờ; bộ thu gửi lại phút cũ thì thay số, không cộng hai lần.
- Chỉ tiêu ca = thời gian có kế hoạch đã trôi trong ca (đã trừ giờ nghỉ — đúng giờ đã khai, hoặc chia đều nếu chỉ khai số phút — và lần dừng có kế hoạch) chia thời gian chuẩn một sản phẩm của công đoạn đang làm. Đạt = số đạt của các lượt kết thúc trong ca.
- Mất tín hiệu (không có số liệu quá thời gian khai) là trạng thái riêng, không ghi thành dừng máy; hiện ở việc cần làm.
- Dừng ngắn hơn ngưỡng là dừng vặt: không thành lần dừng máy, làm giảm hiệu suất ở [[costing/oee]]. Ngưỡng khai riêng cho sản phẩm ở cột Dừng quá (giây) của quy trình công nghệ; trống thì dùng ngưỡng của máy.
- Chỉ số máy tự động = chỉ số mốc + cộng dồn giờ máy, số làm hoặc số lần dập của báo cáo công đoạn sau ngày mốc; xoá báo cáo thì chỉ số tự tính lại.

# Phần mềm tự kiểm tra
- Sai PIN 5 lần thì khoá 5 phút; đặt lại PIN ở thẻ Công nhân để mở.
- Trạm chỉ làm một việc một lúc, chỉ làm công đoạn của trung tâm mình. Số đạt không vượt số sẵn sàng từ công đoạn trước, như báo cáo ở văn phòng.
- Giờ trên máy tính bảng nhanh hơn máy chủ quá 2 phút hoặc thao tác cũ hơn 3 ngày thì không ghi.
- Công đoạn có khuôn ở quy trình mà trạm chưa lắp khuôn đó thì chưa bắt đầu được. Khuôn quá tuổi thọ vẫn lắp được nhưng trạm báo đỏ.
- Mật khẩu MQTT không lưu ở ERP, chỉ ghi tên biến môi trường trên máy chạy bộ thu. Bộ thu còn máy gắn vào thì không xoá được.
- Công nhân đã bấm Dừng máy thì phần mềm không tự ghi thêm, cũng không tự kết thúc lần dừng đó.
- Nạp lô đang bị thu hồi thì bị chặn. Lô chưa xuất kho cho lệnh vẫn ghi, có đánh dấu để thủ kho xem lại.
- Tổ trưởng duyệt tại trạm luôn hỏi PIN (kể cả khi trạm đăng nhập bằng thẻ); sai PIN 5 lần khoá 5 phút. Chỉ thấy, duyệt được người cùng tổ; dòng của chính tổ trưởng chỉ xem (tổ trưởng khác hoặc văn phòng xác nhận). Duyệt cần mạng: mất mạng thì nút mờ.
- Đo tại trạm: phải ghi đủ mọi chỉ tiêu (đủ số sản phẩm theo cỡ nhóm con), người đo phải đang đăng nhập ở trạm, giờ đo không trước giờ bắt đầu lượt. Đo sản phẩm đầu: lần đo sản phẩm đầu gần nhất phải đạt và đo sau lần lắp khuôn gần nhất trong lượt mới kết thúc được. Đo sau thay dao: có lần thay dao trong lượt thì lần đo sau thay dao (hoặc đo sản phẩm đầu) sau lần thay gần nhất phải đạt mới kết thúc được; chỉ chọn lúc đo Sau thay dao khi lượt có thay dao. Đo theo số sản phẩm ghi kèm số máy đếm lúc đo; đến hạn tiếp = số đếm của lần đo có số đếm gần nhất + số sản phẩm đã khai. Đo khi kết thúc chỉ cần ghi (không đạt vẫn kết thúc, báo số hỏng / làm lại). Phiếu đo không chặn số lượng của công đoạn — việc chặn số là của Phải kiểm.

# Lưu ý
! Mã trạm như mật khẩu của máy tính bảng. Mất máy thì bấm Cấp lại mã hoặc bỏ Đang dùng của trạm.
- Công nhân, lý do, trạm đã có số liệu không xoá được, bỏ Đang dùng thay vì xoá.
- Còn việc đang làm hoặc máy đang dừng thì chưa tắt được tính năng.

# Liên quan
[[costing/worker-output]], [[costing/oee]], [[costing/operations]], [[costing/defects]], [[costing/production-orders]], [[assets/maintenance]]
`;

g['costing/worker-output'] = `# Màn này dùng để làm gì
Xem, sửa, xác nhận sản lượng của từng công nhân báo ở trạm; kế toán chốt tháng và gửi sang phần lương sản phẩm của phần mềm nhân sự (HRM). Tiền lương vẫn tính ở HRM.

# Trước khi bắt đầu
- Đã dùng [[costing/shopfloor]]: chỉ có số khi công nhân báo ở trạm.
- Khai Mã CĐ lương cho công đoạn ở quy trình công nghệ ([[costing/operations]]), trùng mã công đoạn ở HRM.
- Quản trị khai thẻ Kết nối HRM: Địa chỉ HRM (https), Khoá API do HRM cấp (phạm vi hr.read và production.write), Gửi HRM khi đã chốt tháng hoặc đã xác nhận. Ở HRM chọn nguồn sản lượng là MES.

# Các bước thực hiện
1. Chọn Tháng, Tổ, Trạng thái.
2. Tổ trưởng kiểm số từng người. Sai thì chọn dòng, bấm Sửa, nhập Số làm, Số lỗi, Giờ và Lý do. Sửa xong dòng về Chưa xác nhận.
3. Đánh dấu các dòng hoặc không đánh dấu (lấy mọi dòng đang hiện), bấm Xác nhận.
   Tổ trưởng cũng xác nhận, sửa được ngay tại trạm bằng mã và PIN (nút Tổ trưởng duyệt, xem [[costing/shopfloor]]); cột Người xác nhận ghi tên tổ trưởng và trạm.
4. Kế toán bấm Chốt tháng khi mọi dòng đã xác nhận và trạm không còn việc dở của tháng.
5. Bấm Gửi HRM: phần mềm cho HRM kiểm thử trước, báo số dòng thêm, cập nhật, lỗi; đồng ý thì gửi thật.
6. Thẻ Kết nối HRM, bấm Kéo công nhân từ HRM để lấy danh sách công nhân (thêm người mới, cập nhật họ tên, tổ, người đã nghỉ thì thôi làm).

# Các ô / cột chính
- Số làm, Số lỗi: phần của người này trong lần báo ở trạm, chia theo giờ có mặt. Số lỗi gồm hỏng và cần làm lại.
- Mã CĐ lương: lấy theo quy trình hiện hành, gửi rồi thì giữ. Trống thì dòng không gửi được.
- HRM: Chưa gửi, Đã gửi, Đổi sau khi gửi (sẽ gửi lại), hoặc lỗi HRM trả về.
- Người xác nhận: người dùng ở văn phòng, hoặc "tên (tổ trưởng, trạm …)" khi tổ trưởng xác nhận tại trạm, kèm lúc xác nhận. Lịch sử của dòng cũng ghi như vậy.

# Phần mềm tự kiểm tra
- Sửa phải có lý do; số lỗi không lớn hơn số làm. Mọi lần sửa, xác nhận ghi ở Lịch sử.
- Tháng đã chốt: không bỏ xác nhận, không xoá được báo cáo công đoạn của tháng; chỉ người có quyền ghi sổ bấm Điều chỉnh (có lý do), số mới gửi lại HRM.
- Gửi lại cùng một dòng thì HRM cập nhật, không thêm dòng. Báo cáo đã gửi mà bị xoá (khi tháng còn mở) thì gửi số 0 để HRM bỏ.
- HRM đã chốt tháng lương thì báo lỗi dòng: khi đó điều chỉnh ở HRM.

# Lưu ý
! Sản lượng, giờ làm của từng người là dữ liệu cá nhân: người lao động phải được biết rõ việc ghi nhận này. Người nghỉ việc chỉ thôi làm, không xoá, vì số đã báo còn dùng cho lương và kế toán.
- Chỉ quản trị bấm Mở lại tháng.
- HRM trả tối đa 1.000 người mỗi lần kéo; nhiều hơn thì nhập phần còn lại bằng Excel ở [[costing/shopfloor]], Danh mục › Công nhân.

# Liên quan
[[costing/shopfloor]], [[costing/operations]], [[payroll/batches]]
`;

g['costing/oee'] = `# Màn này dùng để làm gì
Xem hiệu suất thiết bị tổng thể (OEE) từ số liệu các trạm ở xưởng: máy chạy được bao nhiêu thời gian có kế hoạch, chạy nhanh hay chậm so với định mức, làm ra bao nhiêu hàng đạt. Kèm tổng dừng máy theo lý do và thời gian chờ hỗ trợ.

# Trước khi bắt đầu
- Đã bật và dùng [[costing/shopfloor]]: số liệu chỉ lấy từ trạm, không lấy báo cáo nhập ở văn phòng.
- Khai ca làm việc và gắn trung tâm ở [[costing/shopfloor]], Danh mục › Ca làm việc.
- Khai thời gian chạy cho 1 đơn vị ở công đoạn ([[costing/operations]]) để có thời gian chuẩn.

# Các bước thực hiện
1. Chọn Từ, đến ngày.
2. Chọn Gộp theo Trạm, Trung tâm, Ngày hoặc Ca.
3. Xem dòng chi tiết; bảng dưới nêu dừng máy ngoài kế hoạch theo lý do (nhiều nhất trước, có % cộng dồn) và thống kê gọi hỗ trợ.

# Cách tính
- Thời gian có kế hoạch = giờ ca trừ nghỉ giữa ca, trừ dừng có kế hoạch; chỉ ngày làm việc theo lịch của trung tâm.
- Ca mà trạm không có ai đăng nhập, không chạy, không dừng được coi là không lên kế hoạch sản xuất ở trạm, không tính vào thời gian có kế hoạch. Có người đăng nhập mà chờ việc thì vẫn tính, làm giảm khả dụng.
- Khả dụng = thời gian chạy / thời gian có kế hoạch.
- Hiệu suất = thời gian chuẩn theo số làm / thời gian chạy. Thời gian chuẩn = thời gian chạy 1 đơn vị × số làm (đạt + hỏng + làm lại).
- Chất lượng = số đạt / số làm.
- OEE = Khả dụng × Hiệu suất × Chất lượng. Dòng tổng cộng dồn các thời gian, số lượng rồi mới chia.
- Làm thêm giờ đã lên kế hoạch ở [[costing/operations]], thẻ Làm thêm giờ: khung làm thêm tính như một ca (gộp theo Ca ghi "Làm thêm giờ"), kể cả ngày nghỉ. Chỉ làm thêm một số máy thì trạm không ai đăng nhập, không chạy trong khung đó không tính thời gian có kế hoạch (như ca không lên kế hoạch).
- Chạy ngoài ca mà không có khung làm thêm: thời gian có kế hoạch bằng thời gian chạy.

# Lưu ý
! Trung tâm chưa gắn ca thì không có thời gian có kế hoạch: màn chỉ nêu hiệu suất, chất lượng và ghi tên trung tâm đó.
- Hiệu suất trên 100% thường do thời gian chuẩn khai thấp hơn thực tế. Lượt chạy dưới 1 phút không tính hiệu suất.
- Dòng gộp có cả trạm có ca và trạm chưa có ca: khả dụng, OEE chỉ tính phần có ca; hiệu suất, chất lượng tính mọi lượt làm.

# Liên quan
[[costing/shopfloor]], [[costing/defects]], [[costing/operations]]
`;

g['costing/defects'] = `# Màn này dùng để làm gì
Xem sản phẩm hỏng, phải làm lại bao nhiêu, ở công đoạn nào, máy nào, vì lý do gì; làm lại tốn bao nhiêu giờ, bao nhiêu tiền. Khai danh mục lý do hỏng dùng khi báo cáo công đoạn.

# Trước khi bắt đầu
- Thẻ Lý do hỏng: bấm Thêm lý do, ghi Mã, Tên, đánh dấu Sửa được nếu lỗi này làm lại được.
- Muốn mọi phần hỏng đều có lý do: quản trị đánh dấu Bắt buộc ghi đủ lý do.
- Gắn máy vào trung tâm ở [[costing/operations]], thẻ Trung tâm công việc, để báo cáo ghi được máy.

# Các bước thực hiện
1. Thẻ Tỷ lệ hỏng: chọn Từ, đến ngày, Gộp theo công đoạn, trung tâm, máy, lý do, sản phẩm, tổ, lệnh hoặc tháng.
2. Dòng tổng nêu đã làm, hỏng, phải làm lại và tỷ lệ. Thanh màu cho thấy nhanh chỗ hỏng nhiều.
3. Thẻ Chi phí làm lại: mỗi lệnh có làm lại một dòng, gồm làm lại ngay trong lệnh và lệnh làm lại riêng. Bấm số lệnh để mở.

# Cách tính
- Đã làm = đạt + hỏng + cần làm lại của lần làm đầu ở từng công đoạn. Một sản phẩm qua ba công đoạn tính ba lượt.
- Tỷ lệ hỏng = hỏng / đã làm. Hỏng gồm cả hàng làm lại vẫn hỏng.
- Tiền giờ làm lại = giờ công × đơn giá nhân công + giờ máy × (đơn giá máy + sản xuất chung) khai ở trung tâm. Vật tư thêm là phiếu xuất cho lệnh làm lại, trừ chính hàng lỗi.

# Lưu ý
! Chi phí làm lại ở đây chỉ để quản trị. Số liệu kế toán vẫn đi theo phiếu xuất, lương và giá thành tháng ([[costing/run]]).
- Lý do đã dùng không xoá được, bỏ Đang dùng thay vì xoá. Lý do đã dùng cho hàng làm lại không đổi thành không sửa được.
- Phần báo trước khi có danh mục lý do hiện ở dòng Chưa ghi lý do.

# Liên quan
- [[costing/operations]], [[inventory/quality-checks]], [[inventory/ncr]].
- Theo dõi tỷ lệ hỏng + cần làm lại từng ngày của một trung tâm trên biểu đồ kiểm soát, cảnh báo khi vượt giới hạn: [[inventory/spc]], Tỷ lệ hỏng công đoạn.
`;

g['costing/mrp'] = `
# Màn này dùng để làm gì
Tính xem từ nay đến cuối kỳ kế hoạch cần mua gì, sản xuất gì, bao nhiêu và phải đặt ngày nào để đủ hàng giao, rồi lập luôn đơn mua, đề nghị mua hoặc lệnh sản xuất từ kết quả.

# Trước khi bắt đầu
- Định mức ở [[costing/boms]] (có thể nhiều cấp: thành phẩm, bán thành phẩm, nguyên vật liệu).
- Ở [[inventory/items]] khai Cách cung ứng, Thời gian mua / sản xuất (ngày), Tồn tối thiểu, SL đặt tối thiểu, Bội số đặt. Cách cung ứng Tự động: có định mức thì sản xuất, không có thì mua.
- Đơn bán, đơn mua có ngày giao; dự báo ở [[costing/mrp-forecasts]].
- Quyền: xem chứng từ để xem; lập / sửa chứng từ để chạy và lập chứng từ.

# Chạy hoạch định
1. Chọn Ngày tính, Đến ngày (mặc định 90 ngày), cách gộp ngày / tuần / tháng, kho (Mọi kho hoặc một kho).
2. Chọn các tuỳ chọn: Tồn an toàn (giữ lại mức tồn tối thiểu), Dự báo, Trừ đơn bán khỏi dự báo, Tính đề nghị mua, Tính phụ phẩm thu hồi.
3. Bấm Chạy MRP. Dòng đỏ là lệnh đã trễ: đáng ra phải đặt trước ngày tính.
4. Bấm một dòng để xem thẻ Diễn biến tồn dự kiến: vì sao thiếu, thiếu từ ngày nào.

# Lập chứng từ từ kết quả
1. Tích các dòng cần lập; sửa Số lượng, Nhà cung cấp, Đơn giá ngay trên dòng. Đặt Ngày lập.
2. Lập lệnh sản xuất: chọn Kho xuất NVL và Kho nhập TP rồi bấm; mỗi dòng Sản xuất thành một lệnh. Bấm số lệnh trong kết quả để mở đúng lệnh.
3. Lập đơn mua: mỗi nhà cung cấp một đơn, ngày giao là ngày cần sớm nhất.
4. Lập đề nghị mua: chọn Người đề nghị trước; gom tất cả vào một đề nghị.

Dòng đã lập hiện số chứng từ ở cột Đã lập và không lập lại được.

# Phụ phẩm, phế liệu thu hồi
- Phụ phẩm khai ở [[costing/boms]] được tính là nguồn về kho vào ngày xong lệnh, nên phần mềm chỉ đề xuất mua phần còn thiếu. Gồm lệnh đang làm (trừ phần đã nhập thu hồi) và lệnh dự kiến.
- Chỉ tính phụ phẩm đang có nơi cần dùng hoặc bán. Số thu hồi là dự kiến theo định mức: muốn chắc chắn thì bỏ chọn Tính phụ phẩm thu hồi rồi chạy lại để so.

# Lệnh sản xuất đã xếp lịch
- Lệnh đã bấm Xếp lịch hoặc kéo trên Bảng lịch ở [[costing/operations]]: ngày có hàng là ngày xong theo lịch, ngày cần nguyên vật liệu là ngày bắt đầu theo lịch. Lệnh chưa xếp thì lấy ngày ghi trên lệnh.
- Lịch xong sau ngày cần: phần mềm không đề xuất làm thêm lệnh khác, mà cảnh báo lệnh nào trễ. Cách xử lý: xếp lại lịch, nâng mức ưu tiên hoặc dời ngày giao.
- Lịch đã qua ngày kết thúc mà công đoạn chưa xong thì không dùng nữa, lấy lại ngày ghi trên lệnh. Cần xếp lịch lại.

# Mặt hàng có kế hoạch sản xuất đã chốt
- Trong khoảng ngày của kế hoạch ở [[costing/production-plan]], phần mềm lấy đúng số đã chốt trừ phần đã ra lệnh, không tự đề xuất số khác. Dưới tên hàng ghi "theo kế hoạch sản xuất".
- Ngày cần là cuối kỳ kế hoạch; nguyên vật liệu phải có từ đầu kỳ.
- Nhu cầu vượt số đã chốt: có dòng cảnh báo nêu mặt hàng, số thiếu. Phần thiếu được đề xuất vào ngày ngay sau kế hoạch và đánh dấu trễ.
- Lập lệnh sản xuất từ dòng này được tính vào phần đã ra lệnh của kế hoạch; không lập quá phần còn lại.
- Kế hoạch lập cho mọi kho không dùng khi hoạch định riêng một kho.

# Nhiều nhà máy
Chỉ có khi đơn vị bật Nhiều nhà máy ở [[costing/plants]].
- Để Mọi nhà máy: tồn kho, nhu cầu, nguồn tính riêng từng nhà máy. Nhà máy này thừa không tự bù cho nhà máy kia.
- Mặt hàng khai lấy từ nhà máy khác: có dòng Điều chuyển, nhà máy cấp hàng thấy nhu cầu sớm hơn số ngày vận chuyển. Đánh dấu rồi bấm Lập lệnh điều chuyển.
- Chọn một nhà máy: chỉ tính nhà máy đó, số cần điều chuyển đến được nêu ra nhưng không tính tiếp ở nhà máy cấp.
- Lệnh sản xuất, đơn mua lập ra ghi kho khai mặc định của nhà máy cần hàng.
- Chứng từ, dự báo chưa ghi kho: tính vào nhà máy khai là nơi sản xuất mặt hàng, không khai thì nhà máy mặc định. Phần mềm cảnh báo số chứng từ như vậy.

# Nhắc điều chỉnh đơn mua, lệnh đang có
Bật ở nút Tuỳ chọn (quyền quản trị), mặc định tắt. Khi bật, thiếu hàng mà đã có đơn hoặc lệnh ghi ngày muộn hơn thì phần mềm nhắc kéo sớm, chưa đủ mới đề xuất đặt thêm.
1. Chạy MRP rồi mở thẻ Nhắc điều chỉnh. Mỗi dòng nêu nên làm gì, ngày đang ghi, ngày nên đổi, lý do.
2. Đơn mua, đề nghị mua, lệnh gia công: bấm số chứng từ để mở, thống nhất với nhà cung cấp rồi tự sửa. Phần mềm không tự sửa.
3. Lệnh sản xuất: tích các dòng đồng ý rồi bấm Áp dụng cho lệnh sản xuất.
4. Chạy lại MRP để tính tiếp cho nguyên vật liệu của các lệnh vừa đổi.
- Kéo sớm, Dời muộn: ngày nên đổi là ngày nhu cầu đầu tiên thiếu hàng. Quá hạn, đang cần ngay: đã qua ngày ghi mà chưa nhận hoặc chưa làm xong.
- Giảm số lượng: phần dư sau khi đủ mọi nhu cầu và tồn tối thiểu, làm tròn theo SL đặt tối thiểu và Bội số đặt. Không còn cần: cả dòng không ai dùng.
- Dời cả ngày lệnh: chỉ dời khi lệnh chưa xuất vật tư, chưa báo hoàn thành. Kéo sớm không đưa ngày lệnh về trước hôm nay.
- Bỏ qua khi lệch dưới (ngày): lệch ít hơn số này thì không nhắc. Kéo sớm tối đa (ngày): đơn ghi muộn hơn ngày cần quá số này thì phần mềm đề xuất đặt thêm.
! Phần mềm chỉ biết nhu cầu đã nhập. Hàng mua, làm sẵn cho mùa bán tới mà chưa có dự báo sẽ bị nhắc giảm hoặc không còn cần: nhập dự báo ở [[costing/mrp-forecasts]] trước.

# Số ngày giữ nguyên
- Khai ở nút Tuỳ chọn, tính từ ngày chạy. Trong khoảng này phần mềm không tự đề xuất mua, sản xuất; thiếu thì đề xuất vào ngày đầu tiên sau khoảng, đánh dấu trễ và có dòng cảnh báo. Để trống là không giữ.
- Áp dụng cho cả hàng mua và hàng sản xuất. Mặt hàng cần khác thì khai Số ngày giữ nguyên kế hoạch ở [[inventory/items]]; nhập 0 là không giữ.
- Cần gấp trong khoảng đó thì tự lập lệnh hoặc đơn mua; lần chạy sau tính là nguồn đã có.

# Hàng này phục vụ đơn bán nào
- Bấm Phục vụ ai ở dòng nhắc, hoặc nút nhỏ cạnh Ngày cần của lệnh dự kiến. Bảng nêu đơn bán, khách hàng, dự kiến muộn mấy ngày, qua mọi cấp định mức.
- Gắn theo thứ tự ngày, hàng có trước phục vụ nhu cầu đến trước; phần mềm không giữ chỗ hàng cho đơn nào.
- Số ngày muộn là ước tính: vật tư về muộn bao nhiêu ngày thì lệnh xong muộn bấy nhiêu. Nút này cũng có ở [[sales/orders]], [[purchase/orders]], [[purchase/requests]], [[costing/production-orders]].

# Phần mềm tính thế nào
- Nhu cầu: đơn bán còn phải giao, dự báo, nguyên vật liệu còn phải xuất của lệnh đang thực hiện và lệnh gia công.
- Nguồn: tồn kho, đơn mua còn phải nhận, đề nghị mua chưa đặt, thành phẩm còn phải làm, thành phẩm đã báo hoàn thành chờ tính giá thành, phụ phẩm còn phải thu.
- Không tính vào tồn: hàng kiểm tra không đạt, lô đang thu hồi có chặn; hàng chờ kiểm tuỳ theo Tuỳ chọn đơn vị.
- Ngày đặt = ngày cần − thời gian mua / sản xuất. Sản phẩm có quy trình công nghệ thì ngày bắt đầu tính theo năng lực ở [[costing/operations]].
- Vật tư có khai vật tư thay mà vật tư thay còn tồn: ghi chú dưới tên hàng để cân nhắc, không trừ vào số cần mua.
- Nhà cung cấp, giá gợi ý: nhà cung cấp thường mua của mặt hàng, không có thì lần mua gần nhất; giá mua gần nhất, không có thì giá trong danh mục.

# Hoạch định riêng một kho
- Chọn một kho ở ô kho (mặc định Mọi kho). Chỉ tính: tồn của kho, đơn mua và đề nghị mua nhận về kho, đơn bán xuất ở kho, thành phẩm của lệnh sản xuất / gia công nhập kho đó, nguyên vật liệu của lệnh lấy ở kho đó.
- Đơn, đề nghị, lệnh chưa ghi kho và dự báo không tính cho kho nào, chỉ tính khi chạy Mọi kho. Kết quả nêu số khoản bị bỏ ra; ghi kho trên đơn, lệnh rồi chạy lại nếu muốn tính.
- Đơn mua, đề nghị mua lập từ lần chạy này nhận về kho đó; Kho xuất NVL, Kho nhập TP của lệnh sản xuất điền sẵn kho đó, sửa được.
- Kho thiếu mà kho khác còn thừa: phần mềm vẫn đề xuất mua / sản xuất. Xem chuyển kho ở agent Tồn kho, đặt hàng ([[ai/agents]]) trước khi đặt.

# Phần mềm tự kiểm tra
- Đến ngày không trước ngày tính, tối đa 2 năm.
- Định mức vòng lặp (sản phẩm là nguyên liệu của chính nó) thì dừng và nêu mã hàng.
- Mặt hàng sản xuất chưa có định mức: cảnh báo, không tính được nguyên vật liệu của nó.
- Áp dụng nhắc điều chỉnh: lệnh đã đổi từ lúc chạy thì phải chạy lại; lệnh đã xuất vật tư hoặc báo hoàn thành không huỷ từ đây được; lệnh nhiều mặt hàng chỉ dời được khi các mặt hàng còn lại không cần ngày cũ.

# Lưu ý
! Kết quả là ảnh chụp lúc chạy. Có thêm đơn hàng, nhập xuất kho thì chạy lại; chứng từ đã lập được tính là nguồn ở lần chạy sau.
- Lệnh sản xuất lập từ đây chưa có vụ việc: bổ sung ở [[costing/production-orders]] nếu tính giá thành theo vụ việc.
- Xoá lần chạy không xoá chứng từ đã lập.

# Liên quan
- [[purchase/orders]], [[purchase/requests]], [[sales/orders]].
`;

g['costing/production-plan'] = `
# Màn này dùng để làm gì
Quyết định mỗi tuần hoặc mỗi tháng sản xuất mặt hàng nào, bao nhiêu, rồi kiểm ngay tồn kho cuối kỳ và giờ máy, giờ tổ có đủ không. Kế hoạch chốt xong là căn cứ để [[costing/mrp]] tính vật tư cần mua và để ra lệnh sản xuất. Không tạo bút toán.

# Trước khi bắt đầu
- Mặt hàng có định mức ở [[costing/boms]], hoặc Cách cung ứng là Sản xuất ở [[inventory/items]]. Tồn tối thiểu, SL đặt tối thiểu, Bội số đặt cũng khai ở đó.
- Đơn bán có ngày giao; dự báo ở [[costing/mrp-forecasts]].
- Muốn kiểm giờ máy: khai trung tâm và quy trình ở [[costing/operations]].
- Quyền: xem chứng từ để xem; lập / sửa chứng từ để lập, chốt, ra lệnh; Duyệt kế hoạch sản xuất để duyệt khi đơn vị bật ô Phải duyệt.

# Lập kế hoạch
1. Bấm Lập kế hoạch. Nhập tên, chọn chia theo Tuần hoặc Tháng, khoảng ngày, kho (Mọi kho hoặc một kho).
2. Tích mặt hàng. Mặt hàng đang có nhu cầu được tích sẵn. Nên chọn thành phẩm chính và bán thành phẩm dùng máy khan hiếm.
3. Bấm Lập kế hoạch. Phần mềm điền số đề xuất cho từng kỳ.
4. Sửa số ở dòng Kế hoạch sản xuất. Tồn cuối và tải máy tính lại ngay.
5. Bấm Lưu để làm tiếp sau, hoặc Chốt kế hoạch.

# Các dòng trong bảng
- Tồn đầu: kỳ đầu là tồn hôm nay, cộng trừ hàng về và nhu cầu từ nay đến đầu kế hoạch. Kỳ sau là tồn cuối kỳ trước.
- Nhu cầu: đơn bán còn phải giao, dự báo sau khi trừ đơn bán cùng tháng, và số cần cho thành phẩm khác dùng mặt hàng này.
- Đang làm, sắp về: lệnh sản xuất đang thực hiện, gia công ngoài, đơn mua, hàng đã báo hoàn thành chưa nhập kho.
- Kế hoạch sản xuất: số bạn quyết định. Vạch vàng bên trái ô là số đã khác bản trước; để chuột vào ô xem số cũ.
- Đã ra lệnh: số lệnh lập từ ô này; trong ngoặc là số đã hoàn thành.
- Tồn cuối = tồn đầu − nhu cầu + đang làm, sắp về + phần kế hoạch chưa ra lệnh. Nền đỏ là thiếu hàng, nền vàng là dưới tồn tối thiểu.

Bấm một ô rồi mở thẻ Nhu cầu, nguồn của ô để xem đơn bán, dự báo, lệnh tạo ra số đó.

# Kiểm tải máy, tổ
- Thẻ Tải máy, tổ so giờ cần với giờ có của từng trung tâm. Ô đỏ là quá tải; bấm ô để xem mặt hàng, lệnh nào dùng giờ.
- Giờ cần của số kế hoạch tính gọn trong kỳ của nó. Lệnh đang có tính theo lịch công đoạn.
- Quá tải thì kéo bớt số sang kỳ trước hoặc kỳ sau, hoặc thêm ca, thêm ngày làm ở [[costing/operations]].

# Chốt, sửa, ngừng dùng
- Chốt kế hoạch: dùng ngay. Đơn vị bật Phải duyệt thì nút thành Gửi duyệt, người khác duyệt mới dùng.
- Sửa kế hoạch: nhập lý do, phần mềm chép ra bản mới để sửa. Bản đang dùng vẫn có hiệu lực đến khi bản mới được chốt. Bản cũ giữ lại ở thẻ Các bản.
- Ngừng dùng: hoạch định vật tư không lấy số của kế hoạch nữa; lệnh đã lập giữ nguyên.

# Ra lệnh sản xuất
1. Xem bản đang dùng, tích các ô cần ra lệnh. Tích ở đầu cột để chọn cả kỳ.
2. Bấm Ra lệnh sản xuất, sửa số nếu chỉ ra một phần, chọn kho, bấm Lập.
- Mỗi ô một lệnh. Ngày phải xong là cuối kỳ; ngày lệnh là đầu kỳ, sớm hơn nếu thời gian làm dài hơn kỳ.
- Huỷ lệnh thì số đó được ra lệnh lại. Kết thúc lệnh khi làm chưa đủ thì phần thiếu được ra lệnh lại.

# Phần mềm tự kiểm tra
- Có khai số ngày giữ nguyên ở [[costing/mrp]]: kỳ nằm trọn trong khoảng đó không bị nút Đề xuất đổi số, phần thiếu dồn sang kỳ sau. Vẫn sửa tay được.
- Một mặt hàng không nằm trong hai kế hoạch đang dùng trùng thời gian, trùng kho.
- Không ra lệnh quá phần chưa ra lệnh của ô. Muốn làm thêm thì sửa kế hoạch.
- Kỳ đã qua không sửa được. Khoảng ngày, cách chia kỳ, kho không đổi được sau khi lập; cần đổi thì lập kế hoạch khác.
- Chỉ nhận thành phẩm, hàng hoá tự sản xuất. Tối đa 300 mặt hàng, 60 kỳ, 2 năm tới.

# Nhiều nhà máy
Đơn vị bật Nhiều nhà máy thì mỗi kế hoạch lập cho một nhà máy: tồn kho, nhu cầu, tải máy và lệnh lập ra đều của nhà máy đó.

# Lưu ý
! Kế hoạch chưa chốt không ảnh hưởng gì đến hoạch định vật tư.
- Tồn và nhu cầu luôn tính theo hôm nay: mở lại kế hoạch sau vài ngày, tồn cuối có thể đã khác lúc chốt.
- Nhu cầu trong kỳ coi như cùng lúc. Đơn giao đầu tuần mà hàng cuối tuần mới xong thì bảng vẫn đủ: đặt số đó vào tuần trước.
- Bản xem cho mọi kho gồm cả đơn chưa ghi kho; kế hoạch riêng một kho chỉ tính đơn, lệnh ghi kho đó và không tính dự báo.
- Thẻ Theo dõi thực hiện so kế hoạch với đã ra lệnh, đã hoàn thành; nút Excel xuất cả bảng và giờ máy.

# Liên quan
- [[costing/mrp]], [[costing/production-orders]], [[costing/operations]].
`;

g['costing/mrp-forecasts'] = `
# Màn này dùng để làm gì
Nhập số lượng hàng dự kiến cần có theo ngày để [[costing/mrp]] và [[costing/production-plan]] tính số cần sản xuất, nguyên vật liệu cần mua trước khi có đơn hàng thật.

! Đây là nhu cầu, không phải số sẽ sản xuất. Số sản xuất từng tuần, từng tháng nhập ở [[costing/production-plan]].

# Trước khi bắt đầu
- Mặt hàng có theo dõi kho ở [[inventory/items]] (không phải dịch vụ).
- Quyền: xem danh mục để xem; sửa danh mục để nhập.

# Các bước thực hiện
1. Bấm Thêm. Chọn Mặt hàng, Ngày cần, Số lượng, Ghi chú (ví dụ "Dự báo quý 1").
2. Bấm Lưu. Bán đều trong tháng thì chia nhiều dòng theo tuần để kế hoạch sát hơn.
3. Bấm Hoạch định nhu cầu vật tư để sang màn tính, tích ô Dự báo rồi chạy.

# Các ô / cột chính
- Ngày cần: ngày hàng phải có sẵn, không phải ngày bắt đầu làm.
- Số lượng: tổng dự kiến, tính cả phần đã có đơn bán nếu khi chạy dùng tuỳ chọn Trừ đơn bán khỏi dự báo.
- Ghi chú: hiện lại ở diễn biến tồn dự kiến để biết nhu cầu từ đâu.

# Phần mềm tự kiểm tra
- Số lượng lớn hơn 0, tối đa 3 số lẻ; mặt hàng thuộc đơn vị và không phải dịch vụ.

# Lưu ý
! Trừ đơn bán khỏi dự báo tính theo từng tháng: dự báo tháng 3 là 100, đơn bán tháng 3 là 60 thì chỉ tính thêm 40. Nếu dự báo của bạn chưa gồm đơn đã có, hãy bỏ tích tuỳ chọn này khi chạy.
- Chỉ dự báo có Ngày cần trong khoảng hoạch định mới được tính. Dòng đã qua không ảnh hưởng, có thể giữ lại để đối chiếu.
- Dự báo không tạo bút toán, không giữ hàng trong kho.

# Liên quan
- [[costing/mrp]], [[costing/production-orders]], [[sales/orders]].
`;

g['costing/issues'] = `
# Màn này dùng để làm gì
Lập phiếu xuất kho nguyên vật liệu cho sản xuất: Nợ 621 / Có TK kho. Đây là nguồn chi phí nguyên vật liệu khi tính giá thành. Màn này dùng chung danh sách với [[inventory/issues]], nên cũng hiện các phiếu xuất khác.

# Trước khi bắt đầu
- Nguyên vật liệu còn tồn ở đúng kho: xem [[inventory/by-warehouse]].
- Nên có lệnh ở [[costing/production-orders]] và định mức ở [[costing/boms]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Cách nhanh nhất: xuất theo lệnh
1. Mở [[costing/production-orders]], chọn lệnh, bấm Xuất NVL.
2. Phiếu mở ra đã có Nợ 621, lệnh, vụ việc, kho và số còn phải xuất theo định mức.
3. Sửa thành số thực xuất, bấm Lưu và ghi sổ.

Không dùng lệnh thì có thể tính số cần xuất ở [[costing/material-plan]] rồi bấm Lập phiếu xuất kho.

# Lập phiếu tay
1. Bấm Mới. TK Nợ (đối ứng) giữ 621. Xuất dùng chung cho phân xưởng thì chọn 627.
2. Chọn Lệnh sản xuất nếu có.
3. Nhập từng dòng: Mặt hàng, Kho, Số lượng, Vụ việc.
4. Hàng theo lô hoặc serial thì chọn lô, serial. Bấm Lưu và ghi sổ.

# Vật tư thừa cuối ca, cuối lệnh
Lập phiếu nhập ở [[costing/receipts]] với TK Có 621 và cùng lệnh sản xuất. Chi phí 621 và số đã xuất của lệnh cùng giảm.

# Phần mềm tự kiểm tra
- Tồn từng kho không âm ở bất kỳ ngày nào; hàng đang giữ kiểm tra chất lượng, lô đang thu hồi không xuất được.
- Lệnh đã hoàn thành hoặc huỷ thì không gắn thêm phiếu.
- Kỳ chưa khoá sổ.

# Lưu ý
! Tính giá thành theo vụ việc thì phải ghi Vụ việc trên từng dòng. Dòng không có vụ việc bị coi là chi phí chung và phân bổ cho mọi đối tượng.
! Giá bình quân chỉ chính xác sau khi chạy [[inventory/recalc-cost]] cuối tháng; làm bước này trước khi tính giá thành.
! Phiếu nháp chưa vào chi phí và chưa trừ số còn phải xuất của lệnh.

# Liên quan
- [[costing/material-usage]], [[costing/run]], [[costing/cost-ledger]].
`;

g['costing/receipts'] = `
# Màn này dùng để làm gì
Xem và lập phiếu nhập kho liên quan sản xuất: thành phẩm hoàn thành (Nợ 155 / Có 154) và nguyên vật liệu thừa trả lại (Nợ 152 / Có 621). Màn này dùng chung danh sách với [[inventory/receipts]].

# Khi nào dùng
- Thành phẩm hoàn thành: thường không cần lập tay. Khi bấm tính ở [[costing/run]], phần mềm tự lập phiếu nhập theo giá thành. Mở màn này để xem, in phiếu đó.
- Nguyên vật liệu dùng không hết: lập tay như dưới đây.

# Nhập lại nguyên vật liệu thừa
1. Bấm Mới. Đổi TK Có (đối ứng) từ 154 thành 621.
2. Chọn đúng Lệnh sản xuất đã xuất vật tư.
3. Nhập Mặt hàng, Kho, Số lượng, Đơn giá. Đơn giá nên lấy theo giá đã xuất, xem ở phiếu xuất hoặc [[inventory/item-ledger]].
4. Ghi Vụ việc giống phiếu xuất. Bấm Lưu và ghi sổ.

# Nhập thành phẩm bằng tay
Chỉ dùng khi đơn vị không tính giá thành bằng phần mềm: TK Có 154, nhập số lượng và đơn giá tự tính.

# Phần mềm tự kiểm tra
- Số lượng lớn hơn 0; đơn giá không âm; kỳ chưa khoá sổ.
- Mặt hàng theo dõi hạn dùng phải có hạn; theo dõi serial phải đủ serial.
- Phiếu do tính giá thành lập không sửa, xoá lẻ được: bấm Huỷ để tính lại ở [[costing/run]].

# Lưu ý
! Không vừa nhập tay vừa để phần mềm nhập khi tính giá thành: thành phẩm sẽ vào kho hai lần.
! Cần giao thành phẩm trước khi tính giá thành cuối tháng thì kho chưa có hàng để xuất. Hãy trao đổi với kế toán để chọn cách làm trước khi phát sinh.
- Thành phẩm bật kiểm tra chất lượng có thể bị giữ, chưa xuất được cho đến khi kết luận ở [[inventory/quality]].

# Liên quan
- [[costing/production-orders]], [[costing/issues]], [[inventory/stock-summary]].
`;

g['costing/material-plan'] = `
# Màn này dùng để làm gì
Nhập số lượng thành phẩm định làm, phần mềm nhân định mức để cho biết cần xuất bao nhiêu nguyên vật liệu, kho còn đủ không, rồi lập phiếu xuất kho điền sẵn. Dùng khi không cần lập lệnh sản xuất.

# Trước khi bắt đầu
- Định mức của thành phẩm ở [[costing/boms]].
- Quyền: xem chứng từ để tính; lập / sửa chứng từ để lập phiếu xuất.

# Các bước thực hiện
1. Chọn Kho xuất, Ngày xuất; chọn Vụ việc nếu tính giá thành theo vụ việc.
2. Ở bảng Thành phẩm cần sản xuất, nhập từng sản phẩm và Số lượng.
3. Bấm Tính NVL.
4. Xem Cần xuất, Tồn tại kho, Còn thiếu. Dòng còn thiếu thì mua thêm hoặc chuyển kho trước.
5. Bấm Lập phiếu xuất kho: phiếu mở ra với Nợ 621, kho và số lượng đã điền. Kiểm tra rồi Lưu và ghi sổ.

# Các ô / cột chính
- Cần xuất: số lượng × định mức × (1 + hao hụt %) + hao cố định (mỗi sản phẩm coi là một lệnh), cộng gộp mọi thành phẩm đã nhập.
- Tồn tại kho: tồn đến Ngày xuất ở kho đã chọn; chưa chọn kho thì là tồn của mọi kho.
- Còn thiếu: phần Cần xuất vượt quá tồn.

# Phần mềm tự kiểm tra
- Thành phẩm chưa khai định mức thì báo tên để khai trước.
- Phải chọn Kho xuất mới lập được phiếu.

# Lưu ý
- Chỉ bung một cấp: bán thành phẩm nằm trong định mức được tính như một nguyên liệu phải xuất. Cần tính nhiều cấp thì dùng [[costing/mrp]].
- Dùng định mức có hiệu lực vào Ngày xuất. Không gợi ý vật tư thay: cần thì lập [[costing/production-orders]].
- Kết quả không được lưu lại. Muốn theo dõi đã xuất, còn phải xuất thì lập [[costing/production-orders]].

# Liên quan
- [[costing/issues]], [[costing/material-usage]], [[inventory/transfers]].
`;

g['costing/material-usage'] = `
# Màn này dùng để làm gì
So sánh nguyên vật liệu thực xuất cho sản xuất với định mức của số thành phẩm đã nhập kho, để thấy vật tư nào dùng vượt và vượt bao nhiêu tiền.

# Cách xem
1. Chọn Từ ngày, Đến ngày (mặc định tháng này), bấm Xem.
2. Xem cột Chênh lệch SL và % vượt: số dương là dùng nhiều hơn định mức.
3. Vật tư ghi "ngoài ĐM" là có xuất nhưng không có trong định mức của thành phẩm nào hoàn thành trong kỳ.

# Số liệu lấy từ đâu
- Thực tế: phiếu xuất kho đã ghi sổ có TK Nợ 621 trong kỳ, trừ vật tư thừa nhập lại kho (phiếu nhập TK Có 621).
- Định mức: thành phẩm nhập kho từ TK 154 trong kỳ × định mức có hiệu lực tại ngày nhập kho ở [[costing/boms]] × (1 + hao hụt %), cộng hao cố định của lệnh có lần hoàn thành đầu tiên trong kỳ.
- Vật tư thay xuất theo lệnh sản xuất được quy về vật tư chính, ghi ở cột Trong đó vật tư thay. Tiền giữ nguyên theo giá đã xuất.
- Phụ phẩm, phế liệu thu hồi không tính là thành phẩm, không làm giảm số vật tư đã dùng.
- Giá trị định mức: theo giá xuất bình quân thực tế của vật tư trong kỳ; vật tư chưa xuất lần nào thì theo giá mua trong danh mục.

# Lưu ý
! Xem sau khi đã tính giá thành tháng ([[costing/run]]). Trước đó thành phẩm chưa nhập kho nên định mức bằng 0, mọi vật tư đều hiện vượt.
- Có sản phẩm dở dang cuối kỳ thì vật tư đã xuất cho phần dở dang cũng hiện là vượt.
- Thành phẩm chưa khai định mức được nêu tên bằng chữ đỏ và không tính vào định mức.

# Liên quan
- [[costing/issues]], [[costing/cost-variance]], [[inventory/item-ledger]].
`;

g['costing/history'] = `
# Màn này dùng để làm gì
Xem giá thành các tháng trong một năm cạnh nhau: chi phí từng khoản mục, dở dang và giá thành một đơn vị của từng sản phẩm, để phát hiện tháng nào giá tăng bất thường.

# Cách xem
1. Chọn Năm.
2. Bảng trên: mỗi tháng đã tính giá thành một dòng, gồm Dở dang đầu kỳ, NVL trực tiếp (621), Nhân công (622), Máy thi công (623), Sản xuất chung (627), Vật tư vượt mức ghi 632 (ngoài giá thành), Thu hồi phế liệu (đã trừ), Dở dang cuối kỳ, Tổng giá thành.
3. Bảng dưới: giá thành đơn vị của từng sản phẩm theo từng tháng, kèm số lượng, giá thành cả năm và giá bình quân.
4. Ô màu đỏ: đơn giá cao hơn tháng đã tính liền trước quá 5%.

# Khi thấy ô đỏ
- Bảng trên cho biết khoản mục nào tăng trong tháng đó.
- Mở [[costing/cost-card]] của tháng để xem chi tiết theo từng sản phẩm.
- Mở [[costing/cost-ledger]] để tìm chứng từ làm tăng chi phí.
- Hay gặp: sản lượng thấp nên chi phí chung chia cho ít sản phẩm; giá nguyên vật liệu tăng; dở dang cuối kỳ nhập sai.

# Số liệu lấy từ đâu
- Từ kết quả đã lưu của từng lần chạy [[costing/run]]. Tháng chưa tính thì không hiện.

# Lưu ý
- Huỷ và tính lại một tháng thì số của tháng đó thay bằng kết quả mới.
- Tháng có sản lượng rất nhỏ thường có đơn giá lệch nhiều, nên nhìn cùng cột số lượng.

- Cột Nhân công, chi phí chung vượt mức ghi 632: phần kế toán xác nhận ở [[costing/run]], không nằm trong giá thành.

# Liên quan
- [[costing/cost-variance]], [[costing/order-costing]].
`;

g['costing/order-costing'] = `
# Màn này dùng để làm gì
Cho biết từng đơn hàng bán đã tốn bao nhiêu chi phí sản xuất, còn dở dang bao nhiêu, doanh thu, giá vốn và lãi gộp, tính cộng dồn đến một ngày.

# Trước khi bắt đầu
1. Mở [[sales/orders]], chọn đơn, bấm Đối tượng THCP để tạo hoặc gắn vụ việc cho đơn.
2. Ghi vụ việc đó trên phiếu xuất nguyên vật liệu, bảng lương, chi phí của đơn. Lệnh sản xuất lập từ đơn tự mang vụ việc.
3. Cuối tháng tính giá thành theo vụ việc ở [[costing/run]].

# Cách xem
1. Chọn Đến ngày và trạng thái đơn (mặc định Đang thực hiện).
2. Dòng đỏ: chi phí đã tập hợp vượt giá trị đơn, đơn có nguy cơ lỗ.
3. Bấm đúp hoặc bấm Mở đơn hàng để xem đơn.

# Các ô / cột chính
- Giá trị đơn: tiền hàng sau chiết khấu, chưa thuế, quy ra VND.
- % đã giao: số lượng đã giao (chứng từ đã ghi sổ đến ngày xem) trên số lượng đặt.
- Chi phí đã tập hợp = Dở dang + Giá thành đã ra.
- Dở dang: số còn trên 154, 621, 622, 623, 627 của đơn, gồm cả dở dang khai ban đầu.
- Phụ phẩm, phế liệu thu hồi làm giảm Dở dang, không tính vào Giá thành đã ra.
- Giá thành đã ra: phần đã nhập kho thành phẩm hoặc kết chuyển giá vốn.
- Lãi gộp = Doanh thu − Giá vốn ghi đúng vụ việc của đơn. % lãi gộp tính trên doanh thu.
- Giá trị đơn − chi phí: phần còn lại nếu không phát sinh thêm chi phí.

# Lưu ý
! Chi phí chung (không ghi vụ việc) chỉ vào đơn sau khi tính giá thành tháng. Xem giữa tháng thì chi phí thấp hơn thực tế.
! Chứng từ quên ghi vụ việc thì không vào đơn nào. Kiểm tra ở [[costing/cost-ledger]].
- Chỉ đơn đã gắn đối tượng tập hợp chi phí mới hiện.

# Liên quan
- [[gl/jobs]], [[costing/production-orders]], [[costing/history]].
`;

g['costing/cost-card'] = `
# Màn này dùng để làm gì
Thẻ tính giá thành sản phẩm, dịch vụ theo mẫu S37-DN của một tháng: dở dang đầu kỳ, chi phí trong kỳ, giá thành và dở dang cuối kỳ, chia theo khoản mục nguyên vật liệu, nhân công, máy, sản xuất chung.

# Cách xem
1. Chọn Tháng, Năm, bấm Xem.
2. Mỗi đối tượng (cả kỳ, từng vụ việc hoặc từng bước) là một thẻ riêng.
3. Bấm Xuất Excel để in, lưu hồ sơ.

# Cách đọc thẻ
- Dở dang đầu kỳ + Chi phí trong kỳ − Thu hồi phụ phẩm, phế liệu − Dở dang cuối kỳ = Giá thành sản phẩm.
- Dòng Trừ: thu hồi phụ phẩm, phế liệu chỉ hiện khi tháng có thu hồi, trừ ở cột nguyên vật liệu. Vật tư vượt mức đã ghi 632 không có trên thẻ.
- Phân bước: có thêm dòng bán thành phẩm bước trước chuyển sang.
- Bảng sản phẩm bên dưới: tổng giá thành và giá thành một đơn vị, chia theo từng khoản mục.
- Cột máy thi công (623) chỉ hiện khi có số.

# Số liệu lấy từ đâu
- Từ kết quả đã lưu khi chạy [[costing/run]], không tính lại lúc xem.
- Dở dang đầu kỳ chia khoản mục theo dở dang cuối tháng trước; tháng đầu tiên lấy ở [[costing/wip-openings]]; không khai thì dồn vào nguyên vật liệu.

# Lưu ý
- Tháng chưa tính giá thành: màn báo và có nút Mở màn Tính giá thành.
- Tháng tính bằng phiên bản cũ chưa lưu khoản mục: chỉ có số tổng. Muốn có chi tiết thì huỷ và tính lại tháng đó, nếu kỳ chưa khoá sổ.
- Giá thành từng khoản mục của mỗi sản phẩm chia theo tỷ lệ giá thành của sản phẩm trong đối tượng, không phải đo riêng từng khoản mục.

# Liên quan
- [[costing/history]], [[costing/cost-ledger]], [[costing/cost-variance]].
`;

g['costing/cost-ledger'] = `
# Màn này dùng để làm gì
Sổ chi phí sản xuất, kinh doanh theo mẫu S36-DN cho một tài khoản chi phí: từng chứng từ phát sinh, chia cột theo loại chi phí, phần ghi Có và số dư cuối kỳ.

# Cách xem
1. Chọn kỳ (mặc định tháng này) và Tài khoản: 154, 621, 622, 623, 627, 631, 632, 635, 641, 642, 811.
2. Chọn Vụ việc nếu chỉ xem một đơn hàng, công trình.
3. Bấm Xem. Bấm đúp một dòng để mở chứng từ gốc.

# Cách đọc sổ
- Số dư đầu kỳ ở dòng đầu.
- Các dòng ghi Nợ: số tiền nằm ở cột Tổng và ở một cột chi tiết. TK 154 chia cột theo khoản mục đối ứng 621, 622, 623, 627 và TK khác; các tài khoản còn lại chia theo tài khoản chi tiết.
- Cộng số phát sinh trong kỳ, rồi các dòng ghi Có (kết chuyển, nhập kho, ghi giảm).
- Số dư cuối kỳ = đầu kỳ + phát sinh Nợ − ghi Có.

# Dùng để kiểm tra
- TK 621, 622, 623, 627 cuối tháng phải hết số dư sau khi tính giá thành. Còn dư nghĩa là có chứng từ ghi sau lần tính: huỷ và tính lại ở [[costing/run]].
- Số dư TK 154 phải bằng dở dang cuối kỳ của [[costing/cost-card]].
- Cột TK khác của 154 có số: có chứng từ ghi thẳng Nợ 154, nên kiểm tra lại.

# Lưu ý
- Chỉ gồm chứng từ đã ghi sổ, theo ngày hạch toán.
- Khi lọc Vụ việc, số dư ban đầu nhập ở đầu kỳ sử dụng không được tính vì không theo vụ việc.

# Liên quan
- [[gl/account-ledger]], [[costing/order-costing]].
`;

g['costing/wip-openings'] = `
# Màn này dùng để làm gì
Khai chi phí sản xuất dở dang còn lại tại ngày bắt đầu dùng phần mềm, chia theo đơn hàng / công trình và theo khoản mục, để tháng đầu tiên tính giá thành đúng.

# Trước khi bắt đầu
- Đã nhập số dư đầu kỳ TK 154 ở [[gl/opening]].
- Vụ việc cần theo dõi đã có ở [[gl/jobs]].
- Quyền: xem danh mục để xem; sửa danh mục để nhập.

# Các bước thực hiện
1. Bấm Thêm. Chọn Đối tượng tập hợp chi phí; tính giá thành giản đơn thì để trống.
2. Chọn TK dở dang (154 hoặc tài khoản chi tiết).
3. Nhập số tiền từng khoản mục: NVL trực tiếp (621), Nhân công trực tiếp (622), Máy thi công (623), Sản xuất chung (627).
4. Bấm Lưu. Lặp lại cho từng đơn hàng, công trình còn dở dang.
5. Xem dòng kiểm tra phía trên: phải báo Khớp số dư đầu kỳ TK 154. Chữ đỏ là đang lệch, kèm số khai và số dư.

# Khi nào không cần khai
- Không có sản phẩm dở dang tại ngày bắt đầu.
- Tính giá thành giản đơn và không cần chia khoản mục: phần mềm tự lấy số dư TK 154, coi toàn bộ là nguyên vật liệu.

# Phần mềm tự kiểm tra
- Số tiền là số nguyên, không âm; ít nhất một khoản mục có số.
- Mỗi đối tượng và tài khoản chỉ một dòng.
- Đã tính giá thành tháng nào đó thì khoá, không sửa được nữa.

# Lưu ý
! Số khai ở đây thay cho số dư TK 154 khi tính giá thành, nhưng không tạo bút toán. Khai lệch với số dư thì sổ cái và giá thành sẽ lệch nhau.
! Cần sửa sau khi đã tính: huỷ kết quả tính giá thành các tháng ở [[costing/run]] trước.

# Liên quan
- [[costing/cost-card]], [[costing/order-costing]].
`;

g['costing/standard-costs'] = `
# Màn này dùng để làm gì
Khai giá thành định mức (kế hoạch) cho một đơn vị sản phẩm. Dùng để chia giá thành khi một quy trình ra nhiều sản phẩm và để so sánh thực tế với kế hoạch.

# Trước khi bắt đầu
- Sản phẩm có ở [[inventory/items]], loại thành phẩm hoặc hàng hoá.
- Quyền: xem danh mục để xem; sửa danh mục để nhập.

# Các bước thực hiện
1. Bấm Thêm. Chọn Sản phẩm và Áp dụng từ ngày.
2. Nhập chi phí cho 1 sản phẩm: NVL trực tiếp, Nhân công trực tiếp, Máy thi công, Sản xuất chung.
3. Bấm Lưu. Cột Giá thành định mức / SP là tổng bốn khoản.
4. Khi định mức thay đổi: thêm dòng mới với ngày áp dụng mới, không sửa dòng cũ.

# Lấy số nhanh
Sản phẩm đã có quy trình công nghệ: mở [[costing/operations]], thẻ Quy trình công nghệ, bấm Giá định mức từ quy trình rồi Lưu vào giá thành định mức. Phần nhân công, máy, sản xuất chung được tính sẵn; phần nguyên vật liệu giữ theo dòng đang áp dụng, chưa có thì bằng 0 và phải tự nhập.

# Dùng ở đâu
- [[costing/run]], khi chọn chia giá thành Theo định mức: lấy dòng đang có hiệu lực vào ngày cuối tháng.
- [[costing/cost-variance]]: bấm So sánh thực tế với định mức để mở.

# Phần mềm tự kiểm tra
- Một sản phẩm, một ngày áp dụng chỉ có một dòng; số tiền tối đa 2 số lẻ.

# Lưu ý
! Sửa hoặc xoá dòng cũ làm thay đổi cả báo cáo so sánh của các tháng trước.
- Đây là giá trị bằng tiền. Định mức bằng số lượng nguyên vật liệu khai ở [[costing/boms]]; hai danh mục không tự tính qua lại.
- Áp dụng từ ngày 01 của tháng để cả tháng dùng một mức.

# Liên quan
- [[costing/history]], [[costing/material-usage]].
`;

g['costing/cost-variance'] = `
# Màn này dùng để làm gì
So sánh giá thành thực tế của từng sản phẩm, từng tháng với giá thành định mức đã khai, để biết sản phẩm nào vượt kế hoạch và vượt bao nhiêu tiền.

# Trước khi bắt đầu
- Tháng cần xem đã tính giá thành ở [[costing/run]].
- Đã khai giá định mức ở [[costing/standard-costs]].

# Cách xem
1. Chọn Năm và Tháng (hoặc Cả năm).
2. Dòng đỏ là sản phẩm vượt định mức. Sắp xếp theo cột Chênh lệch để thấy khoản lớn nhất trước.
3. Bấm Danh mục giá thành định mức để xem hoặc bổ sung định mức.

# Các ô / cột chính
- Đơn giá thực tế: giá thành thực tế chia cho số lượng hoàn thành.
- Đơn giá định mức: tổng bốn khoản của dòng định mức có hiệu lực vào ngày cuối tháng đó.
- Giá thành định mức = SL hoàn thành × đơn giá định mức.
- Chênh lệch (TT − ĐM): dương là vượt, âm là tiết kiệm. % chênh lệch tính trên giá thành định mức.
- Các cột ĐM NVL, nhân công, máy, SXC / SP: cơ cấu của định mức để tham khảo.

# Tìm nguyên nhân
- Xem khoản mục nào cao hơn định mức: mở [[costing/cost-card]] của tháng, so giá đơn vị từng khoản mục với các cột ĐM ở đây.
- Nguyên vật liệu vượt: xem [[costing/material-usage]] để biết do dùng nhiều hay do giá tăng.

# Lưu ý
- Ghi "Chưa có ĐM": sản phẩm chưa có định mức có hiệu lực trong tháng. Dòng này vẫn cộng vào tổng giá thành thực tế, nên tổng thực tế và tổng định mức không so được với nhau.
- Tháng tính giá thành theo định mức thì tỷ lệ chênh lệch của các sản phẩm trong cùng đối tượng gần như bằng nhau, vì thực tế được chia theo chính định mức.

# Liên quan
- [[costing/history]].
`;

g['costing/customs-norms'] = `
# Màn này dùng để làm gì
Tính định mức thực tế của sản phẩm xuất khẩu và lập bảng nộp hải quan, dùng cho đơn vị nhập vật tư để gia công hoặc sản xuất hàng xuất khẩu. Bảng theo mẫu số 27 Phụ lục II, bản giấy là mẫu 16/ĐMTT/GSQL của Thông tư 121/2025/TT-BTC, nộp cùng báo cáo quyết toán năm.

# Trước khi bắt đầu
- Bật phân hệ Hàng xuất khẩu, hải quan ở [[sys/modules]].
- Trong năm: lập lệnh ở [[costing/production-orders]], phiếu xuất vật tư và phiếu nhập lại phải chọn đúng lệnh, báo hoàn thành đủ số lượng. Hàng thuê gia công lấy từ [[inventory/subcontract]].
- Nhận gia công cho thương nhân nước ngoài: đơn ở [[costing/toll-orders]] chọn Mã loại hình E21 (hoặc E23). Phiếu Đưa vào sản xuất và Nhập lại từ xưởng phải chọn đúng lệnh.
- Quyền: xem chứng từ để xem; lập / sửa chứng từ để lập bảng; ghi sổ chứng từ để chốt; sửa danh mục để khai mã hải quan.

# Các bước thực hiện
1. Thẻ Mã khai hải quan: bấm đúp từng mặt hàng để khai mã, tên, đơn vị tính đúng như trên tờ khai. Chọn nguồn vật tư.
2. Bấm Lập bảng, nhập kỳ là năm tài chính của đơn vị.
3. Thẻ Sản phẩm, vật tư đã dùng: đánh dấu sản phẩm xuất khẩu. Phần mềm đánh dấu sẵn sản phẩm đã bán với thuế suất 0% trong kỳ và sản phẩm đã giao cho khách của đơn nhận gia công có mã loại hình.
4. Lệnh đang làm dở: sửa ô Đang dở dang theo kiểm kê cuối kỳ, bấm Lưu số dở dang.
5. Xem thẻ Bảng theo mẫu 27, bấm Xuất Excel theo mẫu. Số đúng thì bấm Chốt.

# Cách tính
- Lượng cho 1 sản phẩm = (đưa vào sản xuất − thu hồi nhập lại kho − đang dở dang trên dây chuyền) / số sản phẩm thu được, tính từ đầu lệnh tới hết kỳ.
- Số này gồm cả phần tiêu hao, phế liệu, phế phẩm, đúng hướng dẫn của mẫu.
- Bán thành phẩm tự làm được quy ra vật tư theo định mức thực tế của chính nó.
- Lệnh làm nhiều sản phẩm: vật tư chia theo định mức × số lượng kế hoạch.
- Dở dang ước tính = phần đã đưa vào vượt định mức của số đã thu được.
- Lệnh của đơn nhận gia công có mã loại hình: vật tư khách giao = phiếu Đưa vào sản xuất − Nhập lại từ xưởng của lệnh; vật tư đơn vị tự cung ứng tính theo phiếu xuất kho như lệnh thường. Vật tư hỏng, mất trong kho không tính.

# Cột Ghi chú trên bảng
- Để trống: vật tư nhập khẩu. X: mua trong nước. Một vật tư có cả hai nguồn thì tách hai dòng.
- KXDĐM: vật tư không xây dựng được định mức, ví dụ phấn, dầu máy. Bảng không ghi lượng.
- Nguồn tự nhận theo hoá đơn mua có đánh dấu nhập khẩu.
- Vật tư khách giao (dòng ghi "khách giao" ở thẻ Sản phẩm, vật tư đã dùng) luôn là nhập khẩu theo hợp đồng gia công, không theo nguồn đã chọn. Cùng một vật tư vừa khách giao vừa tự mua thì tách hai dòng.

# Phần mềm tự kiểm tra
- Không chốt được khi chưa chọn sản phẩm, sản phẩm chưa có phiếu xuất vật tư, hoặc số đã dùng bị âm.
- Nhắc phiếu xuất vật tư không gắn lệnh: các phiếu này chưa tính vào định mức.
- Nhắc lệnh của đơn nhận gia công đã báo hoàn thành mà chưa có phiếu đưa vật tư khách giao vào sản xuất.
- Nhắc ở [[overview/todo]] trước hạn nộp 30 ngày. Hạn nộp là ngày thứ 90 kể từ ngày kết thúc năm tài chính.

# Lưu ý
! Chốt rồi thì số liệu được giữ nguyên làm hồ sơ, chứng từ sửa về sau không làm đổi bảng. Mở lại thì phần mềm tính lại theo sổ hiện tại.
! Hai báo cáo nhập, xuất, tồn vật tư và sản phẩm (mẫu 25, 26) lập ở [[costing/customs-settlement]]. Phần mềm chưa gửi thẳng lên hệ thống hải quan: dùng tệp Excel để nhập vào phần mềm khai hải quan.
- Sản phẩm tái nhập để sửa chữa, tái chế (ghi chú TH, SPTN) chưa tính tự động: thêm tay vào tệp Excel.
- Lắp ráp ở [[inventory/assembly]] không tính vào bảng này.

# Liên quan
- [[costing/production-orders]], [[costing/boms]], [[costing/material-usage]].
`;

g['costing/customs-settlement'] = `
# Màn này dùng để làm gì
Lập báo cáo quyết toán nhập - xuất - tồn nộp hải quan theo năm tài chính: mẫu số 25 cho nguyên liệu, vật tư nhập khẩu và mẫu số 26 cho sản phẩm xuất khẩu, Phụ lục II Thông tư 38/2015/TT-BTC sửa bởi Thông tư 121/2025/TT-BTC. Mỗi loại hình (gia công, sản xuất xuất khẩu) một báo cáo. Nộp cùng bảng định mức thực tế ở [[costing/customs-norms]].

# Trước khi bắt đầu
- Bật phân hệ Hàng xuất khẩu, hải quan ở [[sys/modules]].
- Sản xuất xuất khẩu: ghi Mã loại hình trên chứng từ khi lập. Hoá đơn mua nhập khẩu nguyên liệu ghi E31 ([[purchase/invoices]]); hoá đơn bán xuất khẩu sản phẩm ghi E62 kèm số tờ khai ([[sales/invoices]]); hàng xuất khẩu bị trả lại ghi A31 ([[sales/returns]]); trả lại nguyên liệu cho người bán nước ngoài ghi B13 ([[purchase/returns]]).
- Gia công: chọn Mã loại hình E21 trên đơn ở [[costing/toll-orders]]. Báo cáo lấy sổ vật tư, thành phẩm của khách của các đơn này.
- Mã, tên, đơn vị tính khai hải quan khác danh mục thì khai ở thẻ Mã khai hải quan của [[costing/customs-norms]]. Vật tư vừa nhập khẩu vừa mua trong nước: chọn nguồn Cả hai và phần nhập khẩu ở thẻ đó.
- Quyền: xem chứng từ để xem; lập / sửa chứng từ để lập; ghi sổ chứng từ để chốt.

# Các bước thực hiện
1. Bấm Lập báo cáo, chọn Loại hình, nhập kỳ là năm tài chính, Mã hải quan nơi nộp (chi cục nơi đã thông báo cơ sở sản xuất).
2. Xem thẻ Mẫu 25 và Mẫu 26. Bấm đúp một dòng để xem các chứng từ tạo nên số.
3. Lần đầu báo cáo: mở thẻ Theo mặt hàng, tồn đầu kỳ, nhập tồn đầu kỳ đã chốt với hải quan, bấm Lưu tồn đầu kỳ.
4. Bấm Xuất Excel mẫu 25, 26 để nhập vào phần mềm khai hải quan. Số đúng thì bấm Chốt.

# Cách xếp số vào chỉ tiêu
- Sản xuất xuất khẩu, vật tư: 25.10 nhập theo tờ khai E31 và nhập lại vật tư thừa từ xưởng; 25.11.1 tái xuất (trả lại hàng mua của tờ khai E31, xuất theo B13 hoặc E54); 25.11.2 bán vật tư trong nước; 25.11.3 xuất cho lệnh sản xuất, gia công ngoài; 25.11.4 xuất khác.
- Sản xuất xuất khẩu, sản phẩm: 26.10 nhập kho từ sản xuất; 26.10a hàng xuất khẩu bị trả lại; 26.11.1 bán trong nước không mã loại hình; 26.11.2 xuất khẩu theo E62; 26.11.3 xuất khác.
- Gia công: khách giao, nhận từ đơn khác, nhập lại từ xưởng vào 25.10; trả khách, chuyển sang đơn khác vào 25.11.1; phần được giữ vào 25.11.2; đưa vào sản xuất, hỏng mất vào 25.11.3. Báo hoàn thành vào 26.10, giao thành phẩm vào 26.11.2.
- Mua trong nước, nhập theo loại hình khác (A11, A12…) không vào mẫu 25. Vật tư cả hai nguồn: số xuất nhân phần nhập khẩu.
- Số trên mẫu quy ra mã, đơn vị tính khai hải quan; nhiều mã nội bộ cùng một mã hải quan thì cộng chung một dòng.

# Phần mềm tự kiểm tra
- Tồn đầu kỳ lấy tồn cuối kỳ của báo cáo đã chốt liền trước cùng loại hình. Chưa có thì lấy số nhập tay, không có nữa thì cộng theo sổ.
- Không chốt được khi tồn cuối kỳ âm, không có số liệu, hoặc báo cáo kỳ trước cùng loại hình còn nháp. Không mở lại được khi báo cáo kỳ sau đã chốt.
- Không lập hai báo cáo cùng loại hình trùng kỳ.
- Nhắc: chứng từ nháp có mã loại hình, tồn cuối kỳ khác tồn theo sổ, vật tư cả hai nguồn, nhập sản phẩm không từ sản xuất.
- Nhắc ở [[overview/todo]] trước hạn nộp 30 ngày. Hạn nộp là ngày thứ 90 kể từ ngày kết thúc năm tài chính.

# Lưu ý
! Chốt rồi thì số liệu được giữ nguyên làm hồ sơ. Mở lại thì phần mềm tính lại theo sổ hiện tại.
! Trong 60 ngày từ khi nộp, trước khi hải quan quyết định kiểm tra, được sửa và nộp lại báo cáo. Mở lại, sửa rồi chốt và xuất lại tệp.
- Hàng đã làm thủ tục nhưng chưa nhập kho cuối kỳ, hàng đã xuất khẩu chưa có tờ khai: phần mềm chưa tách riêng, ghi thêm vào tệp Excel nếu có.
- Phần mềm chưa gửi thẳng lên hệ thống hải quan, chưa cung cấp số liệu theo từng nghiệp vụ (mẫu số 30).

# Liên quan
- [[costing/customs-norms]], [[costing/toll-orders]], [[purchase/invoices]], [[sales/invoices]].
`;

g['costing/boms'] = `
# Màn này dùng để làm gì
Khai định mức nguyên vật liệu: làm sản phẩm cần những vật tư gì, bao nhiêu, hao hụt bao nhiêu, áp dụng từ ngày nào. Lệnh sản xuất, hoạch định mua hàng, gia công ngoài, lắp ráp và báo cáo vượt định mức đều lấy số ở đây.

# Trước khi bắt đầu
- Thành phẩm và nguyên vật liệu đã có ở [[inventory/items]]. Danh sách bên trái hiện mặt hàng loại Thành phẩm và mặt hàng đã có định mức.
- Quyền: xem danh mục để xem; sửa danh mục để lưu; Duyệt định mức để duyệt.

# Khai định mức lần đầu
1. Chọn sản phẩm ở danh sách bên trái.
2. Nhập số sản phẩm mà lượng vật tư làm được. Ví dụ 100 cái, để khỏi chia ra số lẻ cho 1 cái.
3. Bấm Thêm nguyên vật liệu. Chọn vật tư, nhập Số lượng, Hao hụt %.
4. Kiểm tra cột Cần xuất / 1 SP, đã gồm hao hụt. Bấm Lưu định mức.

# Đổi định mức
1. Sửa ngay trên bảng, bấm Lưu định mức. Màn nêu dòng nào đổi và tiền vật tư tăng giảm bao nhiêu.
2. Chọn Áp dụng từ ngày nếu sản xuất đổi từ ngày đó. Chọn Sửa sai nếu số cũ nhập nhầm.
3. Nhập Lý do đổi, bấm Lưu.
4. Nếu có lệnh sản xuất đang mở, chọn lệnh nào lấy định mức mới. Lệnh không chọn giữ định mức lúc lập.

# Vật tư thay thế
1. Bấm chữ "thêm vật tư thay" dưới tên vật tư.
2. Chọn vật tư thay, nhập 1 đơn vị vật tư chính bằng bao nhiêu vật tư thay, thứ tự ưu tiên, thời gian cho phép (để trống là mọi lúc). Bấm Xong, rồi Lưu định mức.
3. Khi xuất vật tư ở [[costing/production-orders]] mà kho thiếu vật tư chính, phần mềm nêu vật tư thay còn bao nhiêu. Người lập phiếu quyết định, phần mềm không tự thay.

Ví dụ: 1 m vải A = 1,1 m vải B. Cần 250 m A, kho còn 200 m: gợi ý 200 m A + 55 m B.

# Hao cố định mỗi lệnh
- Lượng hao của mỗi lệnh dù làm nhiều hay ít: chỉnh máy, cắt thử, đầu cuộn. Cộng thêm vào hao hụt %.
- Áp dụng cho lệnh sản xuất, [[costing/material-plan]] và [[costing/mrp]]. Gia công ngoài, lắp ráp và thuế tiêu thụ đặc biệt được khấu trừ không tính phần này.

# Phụ phẩm, phế liệu thu hồi
1. Bấm Thêm phụ phẩm, phế liệu. Chọn mặt hàng (khai trước ở [[inventory/items]]), nhập số lượng dự kiến thu được khi làm số sản phẩm ở đầu bảng.
2. Nhập Giá thu hồi ước tính một đơn vị, để trống nếu chưa có. Bấm Lưu định mức.
3. Khi nhập kho ở [[costing/production-orders]], phiếu điền sẵn số và giá này, người lập sửa theo thực tế.

Ví dụ: làm 100 cái ghế thu được 8 kg sắt vụn, giá 9.000 đ/kg: nhập 8 và 9.000.

# Nhiều bộ định mức cho một sản phẩm
- Bấm Thêm bộ khi cùng sản phẩm có cách làm khác: dùng gỗ khác, gia công ngoài, làm thử. Bộ mới chép số đang có trên màn.
- Bộ mặc định: lệnh sản xuất và hoạch định tự lấy. Bấm Đặt mặc định để đổi, chọn ngày bắt đầu.
- Trên [[costing/production-orders]], sản phẩm có từ hai bộ thì có ô Bộ định mức để chọn bộ khác.
- Gia công ngoài: [[inventory/subcontract]] lấy bộ gia công ngoài, chưa khai thì lấy bộ sản xuất mặc định.
- Làm thử: không tự lấy, chỉ dùng khi chọn tay trên lệnh.

# Duyệt định mức
- Quản trị đánh dấu Định mức phải duyệt. Từ đó định mức lưu xong ở trạng thái Chờ duyệt, bản đang dùng chưa đổi.
- Người duyệt bấm Xem, duyệt: xem phần So với bản đang dùng, rồi Duyệt hoặc Trả lại kèm lý do. Người lập không tự duyệt được.

# Các nút khác
- Cây cấu trúc: bung sản phẩm qua mọi cấp bán thành phẩm, có tiền vật tư cho 1 sản phẩm.
- Vật tư dùng ở đâu: chọn một vật tư để xem mọi sản phẩm đang dùng nó, kể cả khi nó chỉ là vật tư thay.
- Bản vẽ, tài liệu: đính kèm bản vẽ, quy cách của bộ định mức.
- Ngừng dùng: bộ không chọn được cho lệnh mới; lệnh đã lập và số liệu các kỳ trước giữ nguyên.

# Phần mềm tự kiểm tra
- Số lượng lớn hơn 0; hao hụt từ 0 đến dưới 100%; mỗi vật tư, mỗi phụ phẩm một dòng; phụ phẩm không trùng thành phẩm; chỉ chọn hàng có theo dõi kho.
- Định mức lặp vòng (A cần B, B cần A) thì không lưu được.
- Ngày áp dụng phải sau ngày bắt đầu của bản đang dùng.
- Bộ đã dùng ở lệnh sản xuất hoặc từng là mặc định thì không xoá được, chỉ ngừng dùng.

# Lưu ý
! Chọn Sửa sai thì báo cáo [[costing/material-usage]] và thuế tiêu thụ đặc biệt được khấu trừ ([[tax/excise]]) của các kỳ trước cũng tính theo số mới. Sản xuất đổi thật thì dùng Áp dụng từ ngày.
! [[costing/material-usage]] so theo bộ mặc định. Lệnh dùng bộ khác thì xem chênh lệch ở thẻ Nguyên vật liệu của lệnh.
- Giá thu hồi ước tính chỉ để điền sẵn phiếu. Giá thành trừ theo giá trên phiếu nhập đã ghi sổ.
- Tiền vật tư chỉ để so sánh: lấy giá bình quân tồn kho hiện tại, hết tồn thì lấy giá mua ở danh mục.
- [[costing/mrp]] lấy định mức có hiệu lực vào ngày bắt đầu sản xuất của từng lệnh dự kiến.

# Liên quan
- [[costing/production-orders]], [[costing/material-plan]], [[costing/standard-costs]].
`;

g['costing/period-end'] = `
# Màn này dùng để làm gì
Chạy các bước cuối tháng theo thứ tự. Với giá thành, màn này giúp ghi đủ khấu hao, phân bổ vào chi phí sản xuất chung trước khi tính giá thành. Đây là cùng một màn với [[gl/period-end]], nơi có giải thích đầy đủ bút toán từng bước.

# Thứ tự nên làm khi có sản xuất
1. Ghi sổ hết chứng từ của tháng: xuất nguyên vật liệu, lương, hoá đơn chi phí.
2. Chạy Khấu hao TSCĐ và Phân bổ CCDC, chi phí trả trước: phần của phân xưởng vào TK 627.
3. Chạy Tính giá xuất kho lần 1: bấm Mở màn tính giá ([[inventory/recalc-cost]]) để nguyên vật liệu xuất sản xuất có giá đúng.
4. Bấm Tính giá thành ([[costing/run]]) để tính và nhập kho thành phẩm.
5. Tính giá xuất kho lần 2, để thành phẩm đã bán trong tháng có giá vốn theo giá thành mới.
6. Làm các bước còn lại: tỷ giá, thuế GTGT, kết chuyển lãi lỗ.

# Thao tác trên màn
- Chọn Tháng, Năm. Mỗi bước bấm Xem trước để xem bút toán, rồi Thực hiện.
- Bước đã làm có dấu tích và số chứng từ; bấm số để mở. Chạy lại thì chứng từ cũ được thay.
- Nút thùng rác: huỷ kết quả của bước.

# Phần mềm tự kiểm tra
- Tháng đã khoá sổ chỉ xem được; mở khoá ở [[gl/periods]].
- Bước Tính giá thành chuyển đỏ khi chi phí sản xuất hoặc dở dang đổi sau lần tính.
- Kết chuyển lãi lỗ báo nếu TK 621, 622, 627 còn số dư, nghĩa là chưa tính giá thành hoặc có chi phí ghi sau khi tính.

# Lưu ý
! Chạy khấu hao, phân bổ hoặc sửa phiếu xuất sau khi đã tính giá thành thì phải vào [[costing/run]] huỷ và tính lại.
! Trên màn, bước Tính giá xuất kho đứng trước Tính giá thành (lần 1). Lần 2 sau khi tính giá thành: bấm lại Mở màn tính giá ở bước Tính giá xuất kho.
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để thực hiện, huỷ.

# Liên quan
- [[costing/cost-ledger]], [[gl/close-checklist]], [[assets/fixed]], [[assets/tools]].
`;

export default g;
