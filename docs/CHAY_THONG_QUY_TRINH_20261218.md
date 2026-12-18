# Chạy thông quy trình chính · 18/12/2026

Người dùng giao (18/12/2026): làm các quy trình cần thiết trước, chạy thông từng quy trình đầu – cuối trên một đơn vị thử; ghi chỗ đứt, số sai, bước thiếu rồi sửa. Phần theo ngành nghề (ma trận chuẩn bị...) để sau.

## Cách làm

- Mỗi quy trình có một bài thử live `tests/live/tNNN.py` (đơn vị thử riêng, `run` / `clean`), gọi API như người dùng thao tác trên màn hình, sau mỗi bước đối chiếu:
  - bút toán của chứng từ (Nợ / Có, số tiền);
  - số dư tài khoản liên quan, công nợ theo đối tượng;
  - tồn kho (số lượng, giá trị) theo kho, mặt hàng;
  - trạng thái chứng từ gốc (đơn mua / đơn bán / lệnh sản xuất: đã nhận, đã giao, đã lập hoá đơn);
  - báo cáo, bảng kê thuế liên quan.
- Phát hiện ghi ở bảng của từng quy trình: mức (P0 sai số liệu / chặn quy trình, P1 thiếu bước hoặc lệch giữa màn hình, P2 thuận tiện), tình huống tái hiện, kết quả sửa, bài thử, commit.

## Theo dõi

| Quy trình | Bài thử | Trạng thái |
|---|---|---|
| Mua hàng → nhập kho → công nợ → trả tiền | t360 | đã chạy, 1 điểm chờ quyết định (M1) |
| Bán hàng → xuất kho → hoá đơn → thu tiền | t361 | đã chạy, 1 điểm chờ quyết định (B1) |
| Kế hoạch → lệnh sản xuất → xuất vật tư → báo cáo công đoạn → nhập thành phẩm → giá thành | t362 | đã chạy, không sai số liệu; trạng thái lệnh đi cùng M1 (S1) |
| Cuối kỳ: khấu hao, phân bổ, kết chuyển, khoá sổ → báo cáo tài chính, thuế | t363 | đã chạy, không sai số liệu |
| Tiền lương: bảng lương → hạch toán → trừ tạm ứng → trả lương, nộp bảo hiểm, thuế TNCN → tờ khai, chứng từ khấu trừ | t364 | đã chạy, sửa L1 |
| Tiền: đề nghị chi → tạm ứng → thanh toán tạm ứng → ngân hàng, sao kê, đối chiếu → kiểm kê quỹ | t365 | đã chạy, không sai số liệu |
| Kho: mua nhập → chuyển kho → xuất dùng → kiểm kê thừa / thiếu → tính giá xuất → nhập xuất tồn | t366 | đã chạy, không sai số liệu |
| Tài sản: ghi tăng → khấu hao, phân bổ → điều chuyển, tách CCDC → thanh lý, ghi giảm một phần | t367 | đã chạy, không sai số liệu |
| Ngoại tệ: góp vốn USD → nhập khẩu → trả NCC → xuất khẩu → khách trả → đánh giá lại cuối tháng | t368 | đã chạy, không sai số liệu |
| Cuối năm: thuế TNDN tạm tính quý → nộp → quyết toán 03/TNDN → kết chuyển → khoá sổ năm → chuyển 4212 sang 4211 | t369 | đã chạy, không sai số liệu |
| Khởi tạo số dư đầu kỳ: số dư TK, hoá đơn công nợ, tồn kho, tài sản đang khấu hao → phát sinh tháng đầu | t370 | đã chạy, không sai số liệu |
| Công nợ: bù trừ 131 / 331, đối chiếu, dự phòng nợ khó đòi, xoá nợ, hoàn nhập | t371 | đã chạy, không sai số liệu |
| Nhập khẩu đủ chi phí: tờ khai, thuế NK, GTGT hàng nhập khẩu, chi phí vận chuyển, trả USD, bán | t372 | đã chạy, không sai số liệu |
| Vay ngân hàng: khế ước, giải ngân, lịch trả nợ, trích lãi cuối tháng, trả gốc + lãi | t373 | đã chạy, không sai số liệu |
| Chi phí trả trước, dự phòng giảm giá hàng tồn kho | t374 | đã chạy, sửa P1 (B01 tách chi phí trả trước dài hạn [261]) |
| Thuế GTGT nhiều kỳ: [43] chuyển kỳ sau, khấu trừ, nộp tờ khai, khai bổ sung, [37], nộp thuế, tiền chậm nộp | t376 | đã chạy, không sai số liệu; 1 điểm cần hỏi (G1) |
| Phân phối lợi nhuận: trích quỹ, chia lợi nhuận cho chủ sở hữu, khấu trừ TNCN, trả, nộp, chi quỹ | t377 | đã chạy, sửa D1 (TK 332, B03 [36]) |

## Mua hàng

Bài thử `tests/live/t360.py` (đơn vị T360): đơn mua 2 mặt hàng (vật tư bình quân VAT 10%, hàng hoá nhập trước xuất trước VAT 8%) → nhập mua 2 đợt theo dòng đơn (giá đợt 2 khác) → trả lại một phần theo dòng hoá đơn mua → chiết khấu / giảm giá được hưởng → công nợ, tuổi nợ, hạn theo điều khoản → trả tiền từ hoá đơn (tiền mặt một phần, ngân hàng phần còn lại) → bảng kê thuế đầu vào, tồn kho – sổ cái, cân đối phát sinh, tiến độ đơn.

Đạt: bút toán từng chứng từ, thuế đầu vào gộp theo tài khoản, giá bình quân sau 2 đợt, trả lại ghi giảm đúng giá đã nhập, công nợ 331 theo đối tượng = sổ cái, hạn nợ theo điều khoản, trả tiền đối trừ đúng hoá đơn và công nợ về 0, bảng kê thuế theo thuế suất = 1331, tổng hợp tồn = 152 / 1561, cân đối phát sinh cân.

| Mã | Mức | Phát hiện | Tình huống | Kết quả |
|---|---|---|---|---|
| M1 | P1 | Đơn mua đã nhận đủ và lập đủ hoá đơn vẫn ở "Đang thực hiện" — chỉ đổi tay mới thành "Hoàn thành" | t360 bước 2: nhận 120/120, hoá đơn 120/120 → `orders.status = open` | Người dùng chọn tự hoàn thành khi đủ, thiếu thì mở lại, đổi tay giữ nguyên → sửa (303), t360 đạt |
| M2 | P2 | Trả lại hàng mua theo dòng hoá đơn không mở lại số còn phải nhận của đơn mua (tiến độ đơn vẫn còn 0) | t360 bước 4: trả 10 VT → còn phải nhận 0 | Người dùng chọn hỏi khi lập phiếu → ô Nhà cung cấp giao bù (304); t360 bước 9: giao bù 5 → đơn mở lại còn 5 → nhận giao bù → tự hoàn thành; đơn đóng tay cũng mở lại |

## Bán hàng

Bài thử `tests/live/t361.py` (đơn vị T361): nhập kho (bình quân và nhập trước xuất trước 2 lô giá khác) → báo giá → đơn bán (báo giá tự "Hoàn thành") → phiếu giao trước (157) → hoá đơn từ phiếu giao → hoá đơn phần còn lại (xuất kho luôn) → hoá đơn điện tử (nhà cung cấp thử) → trả lại một phần theo dòng hoá đơn → giảm giá hàng bán → thu tiền (tiền mặt một phần, ngân hàng phần còn lại) → bảng kê thuế đầu ra, phân tích bán hàng – sổ cái, tồn – sổ cái, cân đối, tiến độ đơn.

Đạt: phiếu giao Nợ 157 / Có 1561, hoá đơn từ phiếu giao Nợ 632 / Có 157 (157 về 0), giá vốn nhập trước xuất trước lấy đúng lô, hoá đơn điện tử phát hành và ghi số về chứng từ, trả lại Nợ 5212 + 33311 / Có 131 và nhập lại kho đúng đơn giá vốn của dòng hoá đơn gốc (533.333 = 5 × 1.600.000 / 15), giảm giá Nợ 5213, công nợ 131 theo đối tượng = sổ cái, thu tiền về 0, bảng kê đầu ra = 33311, phân tích bán hàng (doanh thu thuần, giá vốn) = sổ cái, tồn = 1561, cân đối cân.

| Mã | Mức | Phát hiện | Tình huống | Kết quả |
|---|---|---|---|---|
| B1 | P1 | Đơn bán đã giao đủ, lập đủ hoá đơn (và đã thu đủ) vẫn ở "Đang thực hiện" | t361 bước 3–6: giao 50/50 (HB), 15/15 (HF), hoá đơn đủ → `orders.status = open` | Sửa cùng M1 (303): t361 thêm bỏ ghi → mở lại, ghi lại → tự hoàn thành, đóng tay giữ nguyên |

## Sản xuất

Bài thử `tests/live/t362.py` (đơn vị T362, tháng 11/2026): định mức (thép 2 kg hao hụt 5%, bu lông 4), trung tâm + quy trình 2 công đoạn, giá thành định mức 100.000, bật nhập kho ngay khi báo hoàn thành → đơn bán 100 kệ giao 25/11 → MRP (lệnh dự kiến 100 kệ lùi theo quy trình, đề nghị mua 60 kg thép, bu lông đủ) → chuyển lệnh sản xuất / đơn mua → nhận thép theo đơn mua → xuất NVL theo lệnh (như nút Xuất NVL) → báo cáo công đoạn (cắt 100; lắp 60, rồi 38 đạt + 2 hỏng → công đoạn cuối lập 2 lần hoàn thành, mỗi lần một phiếu nhập giá tạm tính) → bán 98 kệ theo đơn → nhập lại 4 bu lông thừa → lương 622, chi phí chung 6277 → tính giá thành như màn hình (gợi ý cách tính → lấy SL từ lệnh → xem trước → tính).

Đạt: định mức lệnh 210 / 400, xuất NVL Nợ 621 / Có 152 đúng giá bình quân sau khi mua thêm, nhập lại NVL thừa Có 621 và lệnh trừ số đã xuất, phiếu nhập tạm tính Nợ 155 / Có 154, hoá đơn bán thành phẩm 5112 + giá vốn tạm tính, gợi ý "giản đơn", kết chuyển Nợ 154 / Có 621, 622, 6277 = 10.422.000, phiếu nhập lấy đơn giá thực tế 106.346,94, giá vốn đã bán tính lại = giá thành thực tế (632 = 10.422.000), 621 / 622 / 627 / 154 / 155 về 0, thẻ giá thành, tồn = 152 + 155, cân đối cân.

| Mã | Mức | Phát hiện | Tình huống | Kết quả |
|---|---|---|---|---|
| S1 | P2 | Lệnh sản xuất xong mọi công đoạn (98 đạt + 2 hỏng / 100) vẫn "Đang thực hiện" đến khi kết thúc tay — giống cách kết thúc kỹ thuật làm tay của các ERP lớn; ghi để quyết định chung với M1 | t362 bước 7 | Người dùng chọn giữ kết thúc tay + nhắc: Việc cần làm "lệnh sản xuất đã làm xong chưa kết thúc" (không đổi CSDL); t362 kiểm có nhắc, kết thúc thì hết |

## Cuối kỳ

Bài thử `tests/live/t363.py` (đơn vị T363, tháng 11/2026): góp vốn, mua máy 120tr (thuế 1332, ghi giá chưa thuế), CCDC 6tr (242, 6 tháng), mua 100 / bán 80 hàng, lương văn phòng → xem trước / chạy khấu hao, phân bổ CCDC, khấu trừ thuế GTGT, kết chuyển lãi lỗ → khoá sổ → B01 / B02 / B03 → tờ khai 01/GTGT → mở khoá, thêm chứng từ, kết chuyển lại.

Đạt: khấu hao 2tr (Nợ 6424 / Có 2141), phân bổ 1tr (Nợ 6423 / Có 242), khấu trừ 33311 2tr với 1331 trước rồi 1332, còn khấu trừ 11tr, kết chuyển 511 / 632 / 642 / 911 về 0, lãi 6tr vào 4212; khoá sổ chặn ghi chứng từ thường, chứng từ mua bán và chạy lại cuối kỳ; B01 cân (652tr), tổng tài sản = số dư TK loại 1 + 2, B02 doanh thu 20tr / giá vốn 8tr / QLDN 6tr / lãi 6tr, B03 tiền cuối kỳ = 111 + 112; 01/GTGT [23] 130tr, [25] 13tr, [28] 2tr, [43] 11tr = số dư 133; mở khoá thêm chi phí, kết chuyển lại ra lãi 5,5tr. Khi dòng thuế đầu vào ghi tay thiếu giá chưa thuế, tờ khai cảnh báo chỉ tiêu [23] thiếu (đúng).

Không có phát hiện.

## Tiền lương

Bài thử `tests/live/t364.py` (đơn vị T364, tháng 11/2026): tạm ứng NV02 2tr, NV04 1tr (PC, Nợ 141 theo đối tượng) → bộ phận ↔ TK chi phí (Sản xuất 622, Quản lý 6421 có khấu trừ khác vào 141) → bảng lương chi tiết 4 người (có thời vụ khấu trừ 10%) → hạch toán LG → trả lương qua ngân hàng + tiền mặt, nộp bảo hiểm, nộp thuế TNCN → tờ khai khấu trừ TNCN, chứng từ khấu trừ thuế (PDF), tổng hợp chi phí lương, bảng cân đối tài khoản.

Đạt: 622 / 6421 = lương + phần doanh nghiệp đóng theo bộ phận; 3341 = thực lĩnh; 3383 / 3384 / 3386 / 3382 = phần người lao động + doanh nghiệp; 3335 = thuế TNCN khấu trừ; 141 từng nhân viên về 0; trả đủ thì 334, 338x, 3335 về 0 và trả thêm bị chặn ("đã trả đủ"); tờ khai TNCN 4 người, thu nhập chịu thuế, số thuế khớp bảng lương; tổng hợp chi phí lương = 622 + 6421; bảng cân đối cân.

| Mã | Mức | Phát hiện | Tình huống | Kết quả |
|---|---|---|---|---|
| L1 | P1 | Khấu trừ khác (trừ tạm ứng) vào TK theo dõi đối tượng (141) bắt buộc chọn **một** đối tượng cho cả bộ phận — bộ phận có nhiều người tạm ứng không trừ đúng từng người được | t364: Quản lý → 141 không chọn đối tượng → 400 | Sửa (không đổi CSDL): bảng lương chi tiết theo nhân viên thì khấu trừ khác ghi Nợ 3341 / Có 141 theo từng người, đối tượng trùng mã nhân viên (cách quen: khấu trừ theo từng nhân viên); thiếu đối tượng cùng mã → báo tên nhân viên; bảng lương theo bộ phận vẫn phải chọn đối tượng chung. t364 0 không đạt |

## Tiền

Bài thử `tests/live/t365.py` (đơn vị T365, tháng 11/2026): đề nghị chi tạm ứng 5tr → gửi → duyệt → phiếu chi; tạm ứng thêm 2 người → giấy thanh toán tạm ứng ba cách xử lý chênh lệch (chi không hết thu hồi PT, chi quá chi bù PC, chi không hết trừ lương) có hoá đơn GTGT → thu khách, trả NCC qua ngân hàng, uỷ nhiệm chi cuối tháng chưa qua ngân hàng → nhập sao kê Excel, tự khớp, lập giấy báo nợ phí / báo có lãi từ sao kê, đối chiếu → kiểm kê quỹ thiếu 100.000 → số dư tiền, nhật ký chi tiền, tờ khai GTGT.

Đạt: phiếu chi từ đề nghị Nợ 141 / Có 1111, đề nghị chuyển đã lập phiếu, không lập lần hai, chưa duyệt không lập được; danh sách tạm ứng theo người, hạn hoàn ứng mặc định 30 ngày, đặt hạn → quá hạn đúng số ngày; thanh toán tạm ứng: Nợ 6427 / 1331 Có 141, thu hồi Nợ 1111 / Có 141, chi bù Nợ 141 / Có 1111, trừ lương Nợ 3341 / Có 141, 141 từng người về 0; dòng 1331 mang số hoá đơn, MST, giá chưa thuế → 01/GTGT [23] / [25] khớp; sao kê tự khớp 4 / 6 dòng, gợi ý 6427 cho phí, 515 cho lãi, lập chứng từ khớp luôn, đối chiếu sổ 458.039.000 + uỷ nhiệm chi chưa qua ngân hàng 3tr = sao kê 461.039.000, chênh 0; kiểm kê quỹ sổ 43,2tr / thực tế 43,1tr → Nợ 1381 / Có 1111 100.000, không lập lần hai; số dư tiền theo TK, nhật ký chi tiền = sổ cái; bảng cân đối cân.

Không có phát hiện. Ô "Cần chi trước ngày" của đề nghị chi là hạn chi tiền, không phải hạn hoàn ứng (hạn hoàn ứng đặt / gia hạn ở Tạm ứng) — bài thử ban đầu hiểu nhầm, đã sửa kỳ vọng.

## Kho

Bài thử `tests/live/t366.py` (đơn vị T366, tháng 11/2026): mua VT1 (bình quân) 100 × 10.000, HH1 (nhập trước xuất trước) 50 × 20.000 + 50 × 22.000 → chuyển kho chính → kho phân xưởng VT1 40, HH1 60 → xuất dùng VT1 30 (6272), xuất quá tồn → mua thêm VT1 50 × 13.000 → kiểm kê kho chính (VT1 thiếu 2, HH1 thừa 1) → xử lý, huỷ xử lý, xử lý lại với 632 / 711 → kiểm kê kho phân xưởng khớp → tính giá xuất tháng 11 → tồn theo kho, nhập xuất tồn theo kho, sổ cái.

Đạt: chuyển kho cùng TK không hạch toán, nhập trước xuất trước chuyển đúng lớp giá (50 × 20k + 10 × 22k); kho nhận trùng kho xuất, xuất quá tồn bị chặn; biên bản lấy số sổ sách, chưa nhập số thực tế không xử lý được, thiếu Nợ 1381 / Có 152, thừa Nợ 1561 / Có 3381 theo giá tồn, không xử lý lần hai, huỷ xử lý xoá phiếu và trả lại tồn, xử lý lại theo TK chọn; kho khớp không lập phiếu; tính giá bình quân cả tháng 1.650.000 / 150 = 11.000 cập nhật phiếu xuất (330k), phiếu thiếu kiểm kê (22k), giá trị chuyển kho; tồn theo kho, nhập xuất tồn theo kho (nhập gồm hàng chuyển đến), tổng hợp = sổ cái 152 / 1561; bảng cân đối cân.

Không có phát hiện.

## Tài sản

Bài thử `tests/live/t367.py` (đơn vị T367, tháng 9–11/2026): máy 120tr / 60 tháng mua chịu thuế 10% → ghi tăng → khấu hao tháng 9 (phân xưởng 6274) → điều chuyển sang văn phòng (6424) từ tháng 10; CCDC 10 bộ 6tr / 6 tháng → điều chuyển 4 bộ sang kho (tách) → thanh lý máy 15/11, bán 100tr + thuế → ghi giảm 2 bộ CCDC hỏng → khấu hao, phân bổ tháng 11 → huỷ ghi giảm, ghi giảm lại → khấu hao theo bộ phận, sổ TSCĐ, tăng giảm TSCĐ.

Đạt: ghi tăng Nợ 2112 / 1332 Có 331 (có thuế mà thiếu thuế suất bị chặn, không ghi tăng lần hai); khấu hao, phân bổ theo bộ phận / TK chi phí của từng tháng sau điều chuyển; tách CCDC 6 bộ 3,6tr / 4 bộ 2,4tr, phân bổ 600k / 400k; thanh lý: hao mòn đến hết tháng trước 4tr, Nợ 2141 4tr, 811 116tr / Có 2112, không ghi giảm lần hai; CCDC 2 bộ còn 800k vào 6423; tháng 11 không khấu hao máy đã thanh lý; huỷ ghi giảm sau khi đã chạy khấu hao tháng 11 thì màn cuối kỳ báo khấu hao tháng 11 cần chạy lại (2tr), ghi giảm lại thì hết báo; 2112, 2141 về 0, 242 còn 2,4tr; sổ TSCĐ, tăng giảm TSCĐ, khấu hao theo bộ phận khớp; bảng cân đối cân.

Không có phát hiện.

## Ngoại tệ

Bài thử `tests/live/t368.py` (đơn vị T368, tháng 11/2026, đơn vị ghi tỷ giá ghi sổ; tỷ giá USD 01/11 25.000, 10/11 25.200, 20/11 25.400, 25/11 25.450, 30/11 25.500): góp vốn 10.000 USD → nhập khẩu 2.000 USD chịu → trả NCC 1.500 USD → xuất khẩu 1.000 USD (thuế 0%) → khách trả 600 USD → đánh giá lại cuối tháng, chạy lại → số dư tiền.

Đạt: nhập khẩu Nợ 1561 / Có 331 50,4tr; trả NCC Nợ 331 theo tỷ giá ghi sổ công nợ (37,8tr), Có 1122 theo ghi sổ bình quân (37,5tr), lãi 515 300k ngay; xuất khẩu 131 1.000 USD / 25,4tr, giá vốn theo giá nhập; khách trả Nợ 1122 theo tỷ giá giao dịch, Có 131 theo ghi sổ, lãi 515 30k; đánh giá lại 1122 +4.280.000, 131 +40.000, 331 lỗ 150.000 → số dư = nguyên tệ × 25.500; chạy lại không ghi trùng; số dư tiền 1122 9.100 USD / 232,05tr; bảng cân đối cân.

Không có phát hiện.

## Cuối năm

Bài thử `tests/live/t369.py` (đơn vị T369, năm 2026 → 01/2027): quý 1 doanh thu 100tr, chi phí 40tr, phạt chậm nộp thuế 5tr → gợi ý điều chỉnh → tạm tính quý 1 → kết chuyển tháng 3 → nộp thuế → quý 4 doanh thu 50tr, chi phí 30tr → tạm tính luỹ kế → nộp 20/01/2027 → thêm điều chỉnh khi soát quyết toán → 03/TNDN → bút toán chênh lệch → kết chuyển tháng 12 → B02 năm → khoá 12 tháng → 01/2027 chuyển lợi nhuận → bảng cân đối, B01 đầu năm mới.

Đạt: thuế suất mặc định 20%; gợi ý tiền phạt 811 là chi phí không được trừ; quý 1 (55 + 5) × 20% = 12tr Nợ 8211 / Có 3334 ngày 31/03, không lập lần hai; kết chuyển 4212 = lãi sau thuế; quý 4 luỹ kế 75tr, thuế 16tr, đã ghi 12tr → thêm 4tr; 03/TNDN A1 75tr, B1 15tr, D 18tr, E 16tr (tính cả tiền nộp quý 4 ngày 20/01/2027, trước hạn 30/01), G 2tr, tạm nộp đủ 80%; bút toán chênh lệch 2tr ngày 31/12, không lập lần hai; B02 [50] 75tr, [51] 18tr, [60] 57tr; khoá sổ chặn ghi chứng từ năm cũ; 01/2027 Nợ 4212 / Có 4211 57tr, số dư đầu năm 2027 = cuối 2026, B01 cân, [421] 57tr.

Không có phát hiện. 03/TNDN nhắc ghi kỳ tính thuế cho chứng từ nộp 3334 ở màn Nộp thuế (đúng: bài thử không ghi kỳ).

## Khởi tạo số dư đầu kỳ

Bài thử `tests/live/t370.py` (đơn vị T370 bắt đầu dùng phần mềm 01/07/2026): số dư TK (tiền, 131 / 331 / 141 theo đối tượng, kho, 211 / 214 / 242, 3334, vốn, lợi nhuận 6 tháng) → tồn kho đầu kỳ → TSCĐ đang khấu hao 12 / 60 tháng, CCDC đã phân bổ 6 / 12 tháng → hoá đơn công nợ đầu kỳ → tháng 7: thu nợ, trả nợ, nộp thuế, bán hàng tồn đầu kỳ, hoàn ứng khoản đầu kỳ, khấu hao tiếp → khoá kỳ đầu → bảng cân đối, B01.

Đạt: chặn nhập TK tổng hợp, TK theo dõi đối tượng thiếu đối tượng, dòng vừa Nợ vừa Có; kiểm tra số dư báo chưa cân và tồn kho lệch TK 1561, sửa thì khớp; tài sản khớp 2112 / 2141 / 242; hoá đơn đầu kỳ trùng số bị chặn, tổng hoá đơn lệch số dư đối tượng được báo; tuổi nợ theo hạn của hoá đơn đầu kỳ, thu tiền trừ hoá đơn cũ nhất; giá vốn lấy giá tồn đầu kỳ; tạm ứng đầu kỳ hiện ở Tạm ứng và hoàn ứng được; khấu hao tiếp (240 − 48) / 48 = 4tr, phân bổ CCDC 1tr; khoá kỳ đầu chặn sửa số dư, tồn kho đầu kỳ; số dư đầu của bảng cân đối = số đã nhập, B01 cân.

Không có phát hiện.

## Công nợ

Bài thử `tests/live/t371.py` (đơn vị T371, năm 2026): đối tượng AB vừa mua vừa bán → bù trừ → biên bản đối chiếu (PDF) → KH2 nợ 3 hoá đơn đầu kỳ quá hạn 3 năm / 1 năm / 6 tháng, KH3 nợ chưa đủ 6 tháng → trích dự phòng 30/11 → xoá nợ hoá đơn quá hạn 3 năm (Nợ 2293 / Có 131) → thu hoá đơn 30% → đối trừ đích danh → hoàn nhập 31/12 → tuổi nợ, B01.

Đạt: bù trừ chặn quá số tối đa, Nợ 331 / Có 131 30tr và tự đối trừ hoá đơn hai bên, hết đối tượng bù trừ; mức trích theo TT 48/2019 (100% / 50% / 30%, cả khoản 131 của AB quá hạn hơn 6 tháng), Nợ 6426 / Có 2293 35tr, không trích lần hai; 31/12 cần 26tr, đang có 29tr → hoàn nhập Nợ 2293 / Có 6426 3tr; tuổi nợ, B01 [137] (26tr), bảng cân đối cân. Khoản thu / xoá nợ chưa đối trừ đích danh thì tuổi nợ và dự phòng trừ vào hoá đơn cũ nhất; màn Đối trừ hiện còn mở cho đến khi đối trừ.

Không có phát hiện. Xoá nợ không thu hồi được ghi bằng phiếu kế toán Nợ 2293 (phần đã trích) / 6426 (phần chưa trích) — Có 131; phần mềm chưa có màn riêng cho nghiệp vụ này (chưa đề xuất, chờ người dùng).

## Nhập khẩu đủ chi phí

Bài thử `tests/live/t372.py` (đơn vị T372, tháng 11/2026, tỷ giá giao dịch; tỷ giá USD 05/11 25.300, 25/11 25.450): hoá đơn nhập khẩu 1.000 cái × 10 USD theo tờ khai, thuế NK 5% → nộp thuế hải quan → chứng từ chi phí mua (cước 5tr + GTGT 8%) gắn dòng nhập khẩu → trả người bán USD, trả nhà vận tải → đánh giá tỷ giá cuối tháng → bán 400 cái → bảng kê đầu vào, 01/GTGT.

Đạt: trị giá tính thuế 253tr, thuế NK 12,65tr vào giá kho, GTGT khâu nhập khẩu 10% × 265,65tr = 26.565.000 Nợ 1331 / Có 33312, 331 người bán 10.000 USD; nộp 3333, 33312 về 0; chi phí mua Nợ 1561 / 1331 Có 331 nhà vận tải, giá trị lô 270,65tr; trả USD theo tỷ giá giao dịch để lại 331 +1,5tr / 1122 −1,5tr (nguyên tệ 0), đánh giá cuối tháng đưa về 0 (515 / 635); giá vốn 400 × 270.650; bảng kê đầu vào có dòng tờ khai (giá tính thuế 265,65tr) và hoá đơn cước, tổng = 1331; 01/GTGT [23] 270,65tr, [25] 26.965.000.

Không có phát hiện.

## Vay ngân hàng

Bài thử `tests/live/t373.py` (đơn vị T373, tháng 9–11/2026): khế ước KU01 600tr, 9%/năm, 12 tháng, trả gốc đều ngày 01 → giải ngân 01/09 → lịch trả nợ → trích lãi tháng 9 → trả kỳ 1 (gốc + lãi đã trích) → trích lãi tháng 10 trên dư nợ mới → trả kỳ 2 → chạy lại trích lãi → báo cáo tiền vay, B01.

Đạt: cách trả nợ gốc sai bị chặn; lịch 12 kỳ × 50tr, kỳ đầu 01/10, lãi từng kỳ theo dư nợ × ngày / 365 (báo kỳ cuối 01/09/2027 khác ngày đáo hạn 31/08/2027); trích lãi tháng 9 Nợ 635 / Có 335 4.438.356 gắn khế ước; trả kỳ Nợ 3411, Nợ 335 / Có 1121, không ghi chi phí lãi trùng; tháng 10 550tr × 9% × 31 / 365; chạy lại không trùng; báo cáo tiền vay vay 600tr / trả 100tr / còn 500tr; B01 [320] vay ngắn hạn 500tr, cân.

Không có phát hiện. Phiếu chi làm quỹ tiền mặt âm không bị chặn khi lưu (đúng như hướng dẫn màn phiếu chi; quỹ âm được báo ở màn Bất thường).

## Chi phí trả trước, dự phòng giảm giá hàng tồn kho

Bài thử `tests/live/t374.py` (đơn vị T374, tháng 10/2026 – 01/2027): trả trước tiền thuê văn phòng 12 tháng 120tr (có GTGT) và tiền thuê kho 36 tháng 360tr → khai ở danh mục chi phí trả trước (TK 242 → 6427) → phân bổ tháng 11, 12 → mua 100 hàng × 1tr, cuối năm giá trị thuần 850.000 → phiếu kế toán Nợ 632 / Có 2294 15tr → B01, B02 → 2027 bán hàng, hoàn nhập dự phòng, phân bổ tháng 01 → B01 tháng 01/2027.

Đạt: phân bổ mỗi khoản 10tr / tháng vào 6427; B01 hàng tồn kho [141] 100tr, dự phòng [149] (15tr), [140] 85tr, cân; B02 giá vốn [11] gồm dự phòng; năm sau giá vốn 100tr − hoàn nhập 15tr, doanh thu 88tr; bảng cân đối tài khoản cân.

**P1 — đã sửa:** B01 đưa toàn bộ dư Nợ TK 242 vào [151] "Chi phí trả trước", không có chỉ tiêu [261] "Chi phí trả trước dài hạn" của mẫu B01-DN (Thông tư 200, Điều 112: [261] là phần TK 242 còn thời hạn trên 12 tháng kể từ ngày báo cáo). Sửa: lập B01 tách dư Nợ TK 242 theo lịch phân bổ của từng khoản ở danh mục chi phí trả trước — phần còn phân bổ sau 12 tháng vào [261] (dưới [260]), còn lại ở [151] "Chi phí trả trước ngắn hạn"; tháng đã chạy lấy số thực tế, tháng chưa chạy lấy theo kế hoạch; khoản ghi giảm trong 12 tháng tính ngắn hạn; dư Nợ TK 242 không thuộc khoản nào xếp ngắn hạn kèm cảnh báo (cùng cách tách vay dài hạn [338]). Kiểm lại: 31/12/2026 [151] 220tr (100tr + 120tr), [261] 220tr; 31/01/2027 [151] 210tr, [261] 210tr, cột đầu năm 220tr / 220tr; khoản 5tr chưa khai có cảnh báo.

Lúc chạy chưa có màn riêng (người dùng đã chọn làm — xong ở 305, xem cuối tài liệu): trích lập / hoàn nhập dự phòng giảm giá hàng tồn kho (TK 2294) đang làm bằng phiếu kế toán; B01 [149] lấy đúng số dư 2294.

## Thuế GTGT nhiều kỳ

Bài thử `tests/live/t376.py` (đơn vị T376, khai theo tháng 9–11/2026): tháng 9 mua 200tr, bán 100tr → [43] 10tr → khấu trừ cuối kỳ → nộp tờ khai → tháng 10 [22] lấy [43] tháng 9, phải nộp 15tr → khấu trừ → nộp thuế → nhập sót hoá đơn bán 25/09 (GTGT 2tr) → tờ khai tháng 9 đã nộp báo lệch sổ → tờ khai bổ sung lần 1 ([28] +2tr, [43] 10tr → 8tr), XML → tháng 11 gợi ý [37] 2tr, khai → phải nộp 12tr → theo dõi nộp thuế, tiền chậm nộp → nộp đủ.

Đạt: các chỉ tiêu [22], [25], [28], [36], [40], [41], [43] từng tháng; [22] ghi nguồn từ tờ khai kỳ trước đã nộp; khấu trừ Nợ 33311 / Có 1331 đúng số; tờ khai đã nộp không cập nhật được (409), lập bổ sung có bảng chênh lệch; gợi ý [37] mất sau khi khai; 33311 sau khấu trừ tháng 11 = 2tr + 10tr; theo dõi nộp thuế: phần bổ sung tháng 9 quá hạn từ 21/10, tiền chậm nộp ước tính 0,03%/ngày (chưa nộp: đến hết ngày xem; nộp 15/12: 55 ngày = 33.000), ghi Nợ 811 / Có 3339; nộp đủ mọi kỳ về 0; bảng cân đối cân.

| Mã | Mức | Phát hiện | Tình huống | Kết quả |
|---|---|---|---|---|
| G1 | cần hỏi | Tiền chậm nộp ước tính của phần thuế tăng do khai bổ sung **giảm số được khấu trừ chuyển kỳ sau** (kỳ 9 vẫn còn được khấu trừ, số khấu trừ thừa đã dùng ở kỳ 10) tính từ hạn của kỳ bổ sung (21/10), vì số thuế tăng ghi vào sổ của kỳ 9. Chưa tìm được văn bản nói rõ mốc tính cho trường hợp này (có thể là hạn của kỳ đã dùng số khấu trừ, 21/11). | t376 | Chưa sửa — số chỉ là ước tính, số chính thức theo thông báo của cơ quan thuế (màn ghi tiền chậm nộp theo thông báo). Cần người dùng / kế toán trưởng xác nhận mốc tính. |

## Phân phối lợi nhuận

Bài thử `tests/live/t377.py` (đơn vị T377): LNST chưa phân phối năm trước 500tr → nghị quyết 15/04: quỹ đầu tư phát triển 50tr (414), quỹ khen thưởng 15tr (3531), phúc lợi 10tr (3532), chia lợi nhuận tổ chức CD1 180tr, cá nhân CD2 120tr → khấu trừ TNCN 5% của CD2 (6tr, Có 3335) → trả 180tr + 114tr → nộp TNCN → chi quỹ 15tr → B01, B03, B03I; tháng 7 ghi kiểu cũ (Nợ 421 / Có 3388) để kiểm cảnh báo.

Đạt: số dư 4211, 414, 353, phải trả theo từng chủ sở hữu; B01 30/04 [418] 50tr, [322] 25tr, [319] 300tr, [421a] 125tr, cân; sau trả, nộp, chi quỹ: phải trả 0, 353 còn 10tr, tiền 1.685tr; B03 [36] 294tr, [07] 21tr (nộp TNCN 6tr + chi quỹ 15tr), tiền cuối kỳ khớp; B03I [36] 294tr; bảng cân đối tài khoản cân.

| Mã | Mức | Phát hiện | Tình huống | Kết quả |
|---|---|---|---|---|
| D1 | P1 | B03 [36] "Cổ tức, lợi nhuận đã trả cho chủ sở hữu" chỉ lấy tiền chi đối ứng TK 421 — trả lợi nhuận qua khoản phải trả (Nợ 3388 / Có 112) rơi vào [07] chi khác cho hoạt động kinh doanh, [36] = 0. Hệ thống TK mẫu chưa có TK 332 "Phải trả cổ tức, lợi nhuận" của Thông tư 99/2025/TT-BTC (thay TT200 từ 01/01/2026). | t377 | Sửa (306): thêm TK 332 (lưỡng tính, theo dõi theo đối tượng) vào mẫu và mọi đơn vị chưa có; B03 / B03I [36] = chi tiền đối ứng 421, 332; B01 dư Có 332 ở [319], dư Nợ ở [136]; cổ tức còn ghi qua 3388 mà trong kỳ có chi tiền đối ứng 3388 thì B03 cảnh báo, hướng dẫn dùng 332 (không tự tách 3388 — 3388 gồm nhiều khoản phải trả khác). t377 0 không đạt. |

## Kết luận đợt chạy 18/12/2026

Bốn quy trình chính chạy thông, số liệu khớp giữa chứng từ – sổ cái – kho – công nợ – báo cáo – tờ khai. Nhóm quy tắc trạng thái người dùng đã chọn và đã sửa: đơn mua / đơn bán tự hoàn thành (M1, B1 — 303), trả lại hàng mua có ô giao bù (M2 — 304), lệnh sản xuất kết thúc tay có nhắc (S1).

Đợt hai ("làm tiếp quy trình cần thiết khác"): tiền lương (t364, sửa L1 — trừ tạm ứng theo từng nhân viên), tiền (t365), kho (t366), tài sản (t367), ngoại tệ (t368), cuối năm (t369) chạy thông; chạy lại cả mười bài t360–t369 cùng lúc: 0 phép kiểm không đạt.

Đợt ba: số dư đầu kỳ (t370), công nợ (t371), nhập khẩu đủ chi phí (t372), vay ngân hàng (t373), chi phí trả trước / dự phòng giảm giá hàng tồn kho (t374, sửa P1) chạy thông. Việc cần người dùng quyết: có làm màn riêng cho xoá nợ phải thu khó đòi (đang dùng phiếu kế toán Nợ 2293 / Có 131) và trích lập dự phòng giảm giá hàng tồn kho (phiếu kế toán Nợ 632 / Có 2294) hay không.

Người dùng chọn làm màn riêng cho cả hai (305, bài thử `tests/live/t375.py`, ảnh `tests/live/ui/erp-375-shot.js`):
- Xoá nợ phải thu khó đòi (TT 48/2019 Điều 8): chọn hoá đơn còn nợ của một đối tượng → phiếu kế toán Nợ 2293 (bù bằng dự phòng, gợi ý theo tuổi nợ, không quá số dư) + Nợ 6426 (phần thiếu) / Có 131, đối trừ đích danh vào hoá đơn; số, ngày quyết định, lý do; sổ theo dõi nợ đã xoá (theo dõi 10 năm); thu hồi Nợ 111/112 / Có 711; huỷ thu hồi, huỷ xoá nợ.
- Dự phòng giảm giá hàng tồn kho (TT 48/2019 Điều 4): bảng tính từng mặt hàng tồn tại ngày (giá gốc sổ kho, giá bán gần nhất tham khảo, giá trị thuần nhập tay — gợi ý theo lần trước) → mức cần có so số dư 2294 → phiếu Nợ 632 / Có 2294 hoặc hoàn nhập; lưu bảng tổng hợp mỗi lần; huỷ lần lập sau cùng.
- Phiếu do hai màn lập không sửa / xoá / bỏ ghi sổ ở màn chứng từ. t375 0 không đạt; chạy lại t371, t374 0 không đạt.
