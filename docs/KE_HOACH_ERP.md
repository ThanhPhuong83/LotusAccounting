# Kế hoạch phát triển Scarlet Sails ERP

Nguyên tắc: mọi phân hệ nghiệp vụ đều **sinh chứng từ hạch toán vào lõi kế toán** (bảng `vouchers`,
`voucher_lines`, `ledger_entries`), nên sổ sách và báo cáo tài chính dùng chung một nguồn số liệu.

| Đợt | Phạm vi | Trạng thái |
|---|---|---|
| 1 | Lõi kế toán: hệ thống, danh mục, Tiền, Phải thu, Phải trả (công nợ từ chứng từ), Tổng hợp, sổ sách, bảng cân đối phát sinh | **Đã xong (07/12/2026)** |
| 2 | Bán hàng (đơn hàng, hoá đơn bán, giá bán, chiết khấu, trả lại), Mua hàng (đơn mua, hoá đơn mua, chi phí mua), Tồn kho (vật tư, kho, nhập/xuất/chuyển, giá vốn bình quân) | **Đã xong (07/12/2026)**; ngoại tệ + phân bổ chi phí mua + đánh giá tỷ giá + bảng giá + FIFO/đích danh + trả lại theo gốc + chi phí mua về sau + chuyển kho mang lô xong 08/12/2026 |
| 3 | Báo cáo tài chính theo mẫu (B01, B02, B03 trực tiếp/gián tiếp, thuyết minh), bút toán kết chuyển cuối kỳ tự động, Thuế (bảng kê GTGT, tờ khai), Tài sản (TSCĐ, CCDC, khấu hao/phân bổ), Giá thành | **Đã xong (07–08/12/2026)** — còn: kế toán trưởng rà công thức theo TT99, thử nhập XML tờ khai vào phần mềm kê khai |
| 4a | Dự án + ngân sách (so sánh thực hiện), CRM (cơ hội, hoạt động, lập đơn hàng), kết nối HRM (lương → chứng từ LG qua Excel hoặc API có khoá), kết xuất Excel phía máy chủ | **Đã xong (07/12/2026)** |
| 4b | Hoá đơn điện tử (dựng khung: XML, trạng thái, lớp kết nối nhà cung cấp — chưa nối), trợ lý AI tra cứu số liệu, kết xuất PDF phía máy chủ | **Đã xong (07/12/2026)**: HĐĐT khung, trợ lý AI, PDF — còn: nối nhà cung cấp thật, HĐ điều chỉnh/thay thế, ký số |
| Hoàn thiện kế toán | B03 gián tiếp, B09 (bảng số liệu), kết chuyển 4212→4211, khấu hao theo ngày, chứng từ ghi tăng/giảm tài sản, thuế suất dòng thuế ghi tay | **Đã xong (08/12/2026)** |
| Phần còn lại đợt 3 | Dự phòng B01 theo loại, B03 gián tiếp bỏ mua TSDH chưa trả; TSCĐ liên kết chứng từ mua, đánh giá lại, điều chuyển; giá thành theo vụ việc / phân bước / hệ số / định mức / dở dang NVL; B09 phần lời + vốn CSH nhiều cột (có năm trước) + Excel/PDF; XML tờ khai 01/GTGT | **Đã xong (08/12/2026)** — XML cần thử nhập vào phần mềm kê khai |
| Hoàn thiện sau đợt 4 | Giá xuất theo từng kho, FIFO trả lại theo lô gốc; email + nhắc việc CRM; người phụ trách CRM; TK khấu trừ lương; lãi lỗ dự án không trùng 62x; HĐĐT thay thế / điều chỉnh / chọn ngày lập / gửi email; in PDF chứng từ + BCTC theo mẫu; bộ triển khai Linux + sao lưu; giao diện tối | **Đã xong (08/12/2026)** — còn: nối nhà cung cấp HĐĐT thật + ký số, HRM gửi lương, cài thử máy chủ thật |
| Đưa vào dùng | Nhập dữ liệu ban đầu từ Excel (danh mục, số dư đầu kỳ, tồn kho) + đối chiếu; HRM gửi bảng lương sang ERP (đoàn phí riêng) | **Đã xong (08/12/2026)** — còn: deploy HRM lên .com |
| Dữ liệu đầu kỳ chi tiết + HRM chi phí khác | Tồn kho đầu kỳ theo lô (019); công nợ đầu kỳ theo hoá đơn + báo cáo tuổi nợ (020); HRM gửi chi phí suất ăn / thuê ngoài / xe đưa đón → chứng từ NS (021); menu trái theo tông màu | **Đã xong (08/12/2026)** — còn: đối trừ đích danh thu / chi với hoá đơn, chia chi phí HRM theo bộ phận |
| Công nợ theo hoá đơn | Đối trừ đích danh thu / chi với hoá đơn (022), sổ theo dõi thanh toán hoá đơn, thư nhắc nợ quá hạn tay + tự động | **Đã xong (08/12/2026)** |
| Đối chiếu + chi phí HRM theo bộ phận | Biên bản đối chiếu công nợ PDF (in, kèm thư nhắc nợ); chi phí suất ăn / thuê ngoài / xe chia theo trung tâm chi phí HRM, TK theo loại × bộ phận (023) | **Đã xong (08/12/2026)** |
| Hạn mức nợ | Cảnh báo / chặn khi ghi sổ hoá đơn bán, lưu đơn bán vượt hạn mức hoặc khách nợ quá hạn; duyệt vượt theo quyền; màn tổng hợp hạn mức (024) | **Đã xong (08/12/2026)** |
| Dự báo dòng tiền | Tồn quỹ + thu / chi theo hạn công nợ và đơn hàng đang mở, theo tuần / tháng, báo kỳ thiếu tiền | **Đã xong (08/12/2026)** |
| Menu Tiền theo ảnh tham khảo | Đề nghị thu chi, phiếu từ hoá đơn, in nhiều chứng từ, nhật ký thu / chi, CĐPS theo ngày, số dư quỹ & ngân hàng, khế ước vay + báo cáo tiền vay (025) | **Đã xong (08/12/2026)** — tiếp: các phân hệ khác |
| Menu Tổng hợp theo ảnh tham khảo | Ghi sổ hàng loạt, bút toán huỷ (026), in PK tổng hợp, CTGS + sổ đăng ký, lọc tìm số liệu, KQKD theo vụ việc, phân tích BCTC | **Đã xong (08/12/2026)** |
| Menu Phải thu | Bù trừ công nợ, dự phòng phải thu khó đòi, biên bản đối chiếu hàng loạt (in / email), nhóm đối tượng, nhật ký nhắc nợ | **Đã xong (08/12/2026)** |
| Menu Phải trả | Đề xuất thanh toán theo hạn + trả tiền hàng loạt (bảng kê chuyển khoản, in chứng từ), bù trừ công nợ, biên bản đối chiếu NCC, nhóm đối tượng | **Đã xong (08/12/2026)** |
| Menu Bán hàng | Báo giá → đơn đặt hàng (027), NV bán hàng + doanh số theo NV / nhóm hàng / tháng, tình hình thực hiện đơn đặt hàng | **Đã xong (08/12/2026)** |
| Menu Mua hàng | Gợi ý đặt hàng theo tồn tối thiểu / tối đa → lập đơn mua theo NCC (028), phân tích giá mua theo NCC, tình hình thực hiện đơn mua | **Đã xong (08/12/2026)** |
| Menu Kho | Kiểm kê kho → phiếu nhập thừa / xuất thiếu (029), tồn kho theo kho, hàng chậm luân chuyển | **Đã xong (08/12/2026)** |
| Menu Giá thành | Định mức NVL (030), tính NVL cần xuất theo kế hoạch, so sánh NVL thực tế – định mức, giá thành qua các kỳ | **Đã xong (08/12/2026)** |
| Menu Tài sản | Tình hình tăng giảm tài sản, khấu hao theo bộ phận (theo điều chuyển), kiểm kê tài sản (031) | **Đã xong (08/12/2026)** |
| Menu Thuế | Đối chiếu GTGT sổ cái – bảng kê, hoá đơn mua phải thanh toán không dùng tiền mặt, TNDN tạm tính quý, lịch nộp thuế | **Đã xong (08/12/2026)** |
| Menu Tiền lương | Trả lương, nộp BHXH / BHYT / BHTN / KPCĐ / TNCN theo kỳ (032), tổng hợp tiền lương theo bộ phận | **Đã xong (08/12/2026)** |
| Menu Dự án | Dự toán chi phí dự án (033), tình hình thực hiện dự án, kết chuyển giá vốn dự án 154 → 632 | **Đã xong (08/12/2026)** |
| Menu CRM | Phân hạng khách hàng + lịch chăm sóc hàng loạt, hiệu quả bán hàng (người phụ trách, nguồn, lý do thua), báo giá từ cơ hội | **Đã xong (08/12/2026)** |
| Menu Trợ lý AI | 8 công cụ tra cứu mới, nhận xét tình hình tài chính bằng AI, soát xét chứng từ bất thường (quy tắc) | **Đã xong (08/12/2026)** |
| Menu Hệ thống | Tuỳ chọn đơn vị (034) dùng ở Thuế / Soát xét, nhật ký hệ thống + đăng nhập, sao lưu dữ liệu đơn vị ra Excel | **Đã xong (08/12/2026)** |
| TNDN điều chỉnh thu nhập chịu thuế | Điều chỉnh tăng / giảm, miễn thuế, chuyển lỗ (035), gợi ý từ sổ sách, bảng tính theo bố cục quyết toán | **Đã xong (08/12/2026)** |
| Tiền chậm nộp thuế | Ghi nhận Nợ 811 / Có 3339 theo ước tính / thông báo, theo dõi + nộp "Phí, lệ phí, tiền chậm nộp", vào dự báo, gợi ý TNDN | **Đã xong (08/12/2026)** |
| Dự báo lương, bảo hiểm | Lương còn phải trả, BH / KPCĐ còn phải nộp theo bảng lương + ước tính các tháng tới, ngày trả lương (041), cảnh báo tính trùng | **Đã xong (08/12/2026)** |
| Lịch trả nợ theo ngân hàng | Nhập / dán từ Excel lịch trả nợ ngân hàng (040), điền theo công thức, dùng cho lịch, cảnh báo quá hạn, dự báo dòng tiền | **Đã xong (08/12/2026)** |
| Đối chiếu ngân hàng | Nhập sao kê Excel (043), tự khớp / khớp tay với chứng từ, lập giấy báo có / nợ cho dòng chưa có, bảng đối chiếu số dư | **Đã xong (08/12/2026)** |
| Nhập hoá đơn mua từ XML | Đọc tệp XML hoá đơn điện tử (nhiều tệp), NCC theo MST, ghép mặt hàng theo lần trước / mã / tên (044), chặn trùng, lập MH | **Đã xong (08/12/2026)** |
| Nhập chứng từ từ Excel | Phiếu thu, chi, báo có, báo nợ, phiếu kế toán hàng loạt: gộp theo số, kiểm tra như lập tay, danh sách cần sửa theo dòng Excel | **Đã xong (08/12/2026)** |
| Lắp ráp, tháo dỡ | Lệnh theo định mức / nhập tay, thực hiện lập phiếu xuất + nhập qua 154 (045), giá nhập = giá xuất, tự khớp sau tính giá xuất kho | **Đã xong (08/12/2026)** |
| Kiểm kê quỹ tiền mặt | Đếm theo mệnh giá, so sổ quỹ (046), in bảng kiểm kê 08a-TT, lập phiếu thu / chi xử lý chênh lệch qua 3381 / 1381 | **Đã xong (08/12/2026)** |
| Kiểm kê quỹ ngoại tệ | TK 1112 theo từng loại tiền (049), mệnh giá giấy bạc sẵn, tỷ giá quy đổi chênh lệch, in 08b-TT, phiếu xử lý bằng nguyên tệ | **Đã xong (09/12/2026)** |
| Đối chiếu sao kê ngoại tệ, vàng | Sao kê tài khoản 1122 / 1123 khớp và đối chiếu theo nguyên tệ / khối lượng, chứng từ lập từ sao kê theo loại tiền + tỷ giá mặc định, sửa bỏ sót chuyển tiền giữa hai tài khoản | **Đã xong (09/12/2026)** |
| Vàng gửi ngân hàng, xác nhận số dư tiền gửi | TK 1123 theo loại vàng, ràng buộc TK ↔ loại tiền (tài khoản ngân hàng, chứng từ, đầu kỳ), màn xác nhận số dư mọi tài khoản ngân hàng (051) + bảng đối chiếu, chênh lệch qua 1388 / 3388, báo cáo số dư tách loại tiền | **Đã xong (09/12/2026)** |
| Vàng tiền tệ, kiểm kê quỹ vàng | Loại vàng trong danh mục tiền tệ (050, đơn vị chỉ / lượng, giá vàng theo ngày), chứng từ ghi khối lượng, kiểm kê TK 1113 theo miếng / nhẫn, in 08b-TT, đánh giá lại theo giá vàng | **Đã xong (09/12/2026)** |
| Chứng từ định kỳ | Mẫu PK / PT / PC / BC / BN lặp tháng / quý / năm (047), diễn giải theo kỳ, đến hạn → lập hàng loạt, bỏ qua kỳ, tạo từ chứng từ có sẵn | **Đã xong (08/12/2026)** |
| Việc cần làm | Khung trên Tổng quan + màn riêng: 13 loại việc tồn đọng / đến hạn từ mọi phân hệ, xếp theo mức độ, bấm mở màn xử lý | **Đã xong (08/12/2026)** |
| Nhập hoá đơn, phiếu kho từ Excel | Hoá đơn bán / mua, phiếu nhập / xuất kho hàng loạt, gộp theo số, kiểm tra đủ thuế, giá vốn, tồn kho, chặn hoá đơn trùng | **Đã xong (08/12/2026)** |
| Đánh giá tỷ giá khoản vay theo khế ước | TG tách số dư 341 / 335 ngoại tệ theo từng khế ước (số dư đầu kỳ chia theo dư nợ khai), báo cáo tiền vay: đánh giá lại trong kỳ, dư nợ ghi sổ, chênh lệch chưa đánh giá; lịch trả nợ: dư nợ ghi sổ | **Đã xong (10/12/2026)** |
| Nhập chi phí mua hàng từ Excel | Chứng từ CP hàng loạt: khoản chi phí + hoá đơn mua / phiếu nhập được cộng (số CT hoặc số HĐ, nhiều số, theo mặt hàng), gộp theo số, phân bổ giá trị / số lượng, chặn hoá đơn chi phí trùng, lỗi theo dòng Excel | **Đã xong (10/12/2026)** |
| Theo dõi tạm ứng, nhắc hoàn ứng | TK 141 theo nhân viên (065): hạn hoàn ứng mặc định / ghi trên phiếu / gia hạn, quá hạn vào Việc cần làm + thư nhắc tự động; giấy thanh toán tạm ứng 04-TT lập chứng từ chi phí + thuế, thu hồi / trừ lương / chi bù, đối trừ đích danh | **Đã xong (09/12/2026)** |
| Tỷ giá ghi sổ riêng | Tuỳ chọn đơn vị: tiền bình quân di động, công nợ đích danh; chênh lệch tự ghi 515 / 635 trên chứng từ; huỷ / sửa / B03 đúng | **Đã xong (09/12/2026)** |
| Trừ lương hoàn ứng → HRM | Khoản Nợ 334 / Có 141 theo nhân viên × tháng (giấy thanh toán + phiếu kế toán, bỏ chứng từ huỷ / nháp / hệ thống), tệp Excel mẫu "gán khấu trừ" của HRM, API khoá tích hợp cho HRM tự lấy | **Đã xong (09/12/2026)** — phía HRM tự gọi API: chưa |
| Hoá đơn riêng của dòng thuế GTGT | Dòng thuế ghi tay mang ký hiệu, số, ngày, tên + MST người bán / người mua (067): giấy thanh toán tạm ứng nhiều người bán, phiếu thu / chi / kế toán; bảng kê + tờ khai kê theo dòng, chặn kê trùng (cả với hoá đơn mua hàng), bút toán huỷ kê âm | **Đã xong (09/12/2026)** |
| Trả lại hàng mua: số còn trả được | Màn chọn dòng hoá đơn mua tính "còn trả" theo giá nhập thực tế tại ngày ghi sổ (FIFO: phần lô chưa bị hàng đợi xuất tới; đích danh: lô chưa xuất), khoá dòng đã xuất hết; sửa kịch bản t009 | **Đã xong (09/12/2026)** |
| Tỷ giá ghi sổ: mua / bán, tính lại | Hoá đơn mua trả ngay bằng ngoại tệ, hàng trả lại trừ công nợ theo tỷ giá ghi sổ (066 lưu VND gốc); tính lại từ ngày có xem trước, bỏ qua kỳ khoá, nhắc đánh giá lại | **Đã xong (09/12/2026)** |
| Tính lại an toàn khi đang nhập liệu | Lưu / sửa / xoá chứng từ kho hoặc ngoại tệ trong lúc đang tính giá xuất / tỷ giá ghi sổ không làm mất dấu "cần tính lại" (077: khoá advisory + dòng chờ áp lúc commit); hai phiên tính cùng đơn vị → 409 | **Đã xong (09/12/2026)** |
| Báo cáo / xuất Excel rất lớn | Nén phản hồi JSON (gzip; sổ chi tiết TK 131 cả năm 63 → 3,9 MB), thân kết xuất nén gzip (lọt giới hạn 25 MB của nginx), Excel ghi theo luồng (190 nghìn dòng 11 s → 1,7 s, ít bộ nhớ, tối đa 500.000 dòng, lặp đầu cột khi in), báo đang tạo tệp / quá số dòng ngay ở lưới; nginx nén JS / CSS | **Đã xong (10/12/2026)** — còn: phân trang phía máy chủ |
| Dự báo dòng tiền: thuế kỳ tới | Thuế GTGT / TNDN / TNCN / TTĐB / BVMT / tài nguyên kỳ đang mở và kỳ sau ước tính bình quân 3 kỳ đã kết thúc − số đã ghi nhận; TNDN quý chưa hạch toán = lợi nhuận × thuế suất; GTGT kỳ chưa khấu trừ trừ thuế đầu vào; nộp thừa trừ kỳ sớm nhất | **Đã xong (09/12/2026)** |
| Sao kê XML camt.053 | Nhập sao kê ISO 20022 camt.053 / camt.052 / camt.054 (.xml) ở Đối chiếu ngân hàng: số dư đầu / cuối, giao dịch đã ghi sổ, tách giao dịch gộp, đối tác; gộp nhiều ngày, chọn đúng tài khoản; chặn DTD | **Đã xong (09/12/2026)** |
| Sao kê MT940 | Nhập sao kê SWIFT MT940 (.sta / .mt940 / .txt): số dư đầu / cuối, giao dịch, diễn giải, đối tác; gộp trang; kiểm loại tiền / tài khoản / số dư | **Đã xong (09/12/2026)** |
| Báo cáo quản trị tự thiết kế | Mẫu chỉ tiêu + công thức (063): hàm sổ cái / hoá đơn bán, lọc vụ việc / đối tượng / nhóm / hàng; xem một kỳ, so sánh, tháng, quý, theo vụ việc; 4 mẫu có sẵn | **Đã xong (09/12/2026)** |
| Khế ước vay: lãi quá hạn, ngoại tệ | Lãi suất quá hạn (062), trích lãi cộng lãi quá hạn; khế ước ngoại tệ: dư nợ / lãi nguyên tệ, trả nợ 1122, 335 ngoại tệ đánh giá tỷ giá, báo cáo quy đổi | **Đã xong (09/12/2026)** |
| Tách hạn quyết toán TNDN (thuế khác 4) | Bút toán chênh lệch quyết toán từ màn 03/TNDN (061), nộp thuế tách kỳ "Quyết toán năm" hạn 31/03 năm sau | **Đã xong (09/12/2026)** |
| Thuế tài nguyên (thuế khác 3) | TK 3336 (060), tờ khai tháng → phiếu Nợ chi phí / Có 3336, nộp thuế hạn 20 tháng sau; lịch nộp thuế bỏ môn bài từ 2026, thêm hạn TTĐB / tài nguyên | **Đã xong (09/12/2026)** |
| TTĐB đầu ra, thuế xuất khẩu (thuế khác 2) | Thuế suất TTĐB ở mặt hàng (059), tách TTĐB / thuế XK khỏi doanh thu (3332 / 3333), tờ khai 01/TTĐB nháp + bảng kê | **Đã xong (09/12/2026)** |
| Hàng nhập khẩu (thuế khác 1) | Tờ khai hải quan trên hoá đơn mua (058), thuế NK / TTĐB / BVMT vào giá kho, GTGT hàng NK 1331 / 33312, bảng kê theo tờ khai, [23a] / [24a], nộp thuế khâu nhập khẩu | **Đã xong (09/12/2026)** |
| Nhập Excel hoá đơn ngoại tệ, hàng trả lại, chuyển kho | Loại tiền + tỷ giá (trống = danh mục), TL / TM theo chứng từ gốc (giá, thuế, đối tượng gốc), CK kho nhận, lô đích danh tự chọn | **Đã xong (09/12/2026)** |
| Chọn lô đích danh ở lệnh lắp ráp / tháo dỡ | Lô xuất từng dòng linh kiện / lô hàng tháo (057), để trống tự chọn nhập trước xuất trước, tách dòng khi cần nhiều lô | **Đã xong (09/12/2026)** |
| Chi phí lắp ráp / tháo dỡ thêm | Nhân công, thuê gia công, dịch vụ trên lệnh (056) → PK Nợ 154, cộng vào giá trị nhập kho, giữ đúng khi tính giá lại | **Đã xong (09/12/2026)** |
| Email tóm tắt việc cần làm mỗi sáng | Thứ 2 – thứ 7 theo giờ đặt (055), gửi kế toán / quản trị, mỗi người tự tắt, gửi thử / gửi ngay, không có việc thì không gửi | **Đã xong (09/12/2026)** |
| Nhắc nợ phải thu khác, trả trước nhà cung cấp | Thư nhắc nợ quá hạn TK 136 / 138 (mẫu thư nhắc nợ, tay + tự động); khoản trả trước dư Nợ 331 gán cho lần trả mới nhất, hạn giao hàng = hạn đặt riêng hoặc ngày trả + số ngày (076); thư nhắc nhà cung cấp giao hàng / xuất hoá đơn, việc cần làm, Tuổi nợ phải thu khác | **Đã xong (09/12/2026)** |
| Lãi chậm trả trên tiền lãi vay | Khế ước khai lãi chậm trả (≤ 10%/năm, 075); tiền lãi theo lịch đến hạn chưa trả tính lãi từng ngày, cộng vào trích lãi cuối tháng; lịch trả nợ có tiền lãi quá hạn, lãi còn phải trả từng kỳ; dự báo dòng tiền có tiền lãi quá hạn | **Đã xong (09/12/2026)** |
| Khấu trừ TTĐB nguyên liệu (01/TTĐB) | TTĐB đã trả khi mua nguyên liệu trong nước ghi ở dòng mua (không hạch toán) + TTĐB nhập khẩu; số được khấu trừ = hàng bán chịu TTĐB × định mức, nhập trước xuất trước theo tháng (074 lưu bút toán Nợ 3332 / Có 632 theo tháng, khoá sửa tay); tờ khai có cột được khấu trừ / phải nộp, bảng nguyên liệu | **Đã xong (09/12/2026)** |
| Chi phí mua về sau cho lô FIFO đã trả lại | CP vào dòng nhập nhập trước xuất trước đã trả lại nhà cung cấp một phần (073): phần đã xuất + đã trả vào 632, phần vào kho rải cho hàng còn lại; phiếu trả ghi lùi ngày trước CP không nhận chi phí, tính giá xuất kho khớp lại | **Đã xong (09/12/2026)** |
| Tỷ giá ghi sổ: tính lại khi xoá / huỷ | Đánh dấu "cần tính lại từ ngày" bằng trigger sổ cái (072) khi xoá, bỏ ghi sổ, ghi lùi ngày, huỷ chứng từ ngoại tệ; hỏi tính lại ngay, Việc cần làm, kiểm tra trước khoá sổ, bước riêng ở Thực hiện cuối kỳ; bút toán huỷ tính lại theo chứng từ gốc | **Đã xong (09/12/2026)** |
| Nhập gói hoá đơn mua (ZIP) | ZIP / XML / PDF (thư mục, ZIP lồng, chặn ZIP bom), ghép PDF với XML theo tên / số hoá đơn / thư mục, PDF chưa rõ tự chọn, XML gốc + PDF thành tệp đính kèm hoá đơn mua (giữ tạm 071) | **Đã xong (09/12/2026)** |
| Tệp đính kèm chứng từ | PDF / ảnh / XML / Office / ZIP ≤ 10 MB trong CSDL (070, có trong sao lưu), kiểm chữ ký tệp, xem trong phần mềm, kéo thả, tệp chờ khi lập mới, cột Tệp ở danh sách, quyền xoá, kỳ khoá chỉ xem | **Đã xong (09/12/2026)** |
| Tệp đính kèm đơn hàng, tài sản, khế ước, đối tượng | Chủ tệp mở rộng (078: đơn hàng / báo giá, TSCĐ / CCDC, khế ước vay, đối tượng — quyền theo màn chủ, xoá chủ xoá tệp), giấy thanh toán tạm ứng có khung tệp (gắn phiếu kế toán), màn Dung lượng tệp đính kèm (theo nơi gắn / loại chứng từ / tháng, tệp lớn nhất, quản trị xem từng đơn vị + cỡ CSDL) | **Đã xong (10/12/2026)** |
| Kiểm tra trước khi khoá sổ | Danh sách kiểm tra tháng (nháp, giá xuất chưa tính lại — trigger 069, tồn âm, kho / công nợ lệch sổ cái, cuối kỳ chưa làm / đã cũ, giá thành, bất thường, tháng trước); hộp thoại trước khi khoá, mức cao phải xác nhận, nhật ký ghi mục chưa đạt | **Đã xong (09/12/2026)** |
| Kiểm thử tải + tối ưu | Một năm ~183 nghìn chứng từ / 756 nghìn dòng sổ qua API, 37 báo cáo; chỉ mục kho (068), màn dòng gốc trả lại 19,9 s → 0,18 s, tính lại giá xuất nhanh, cảnh báo danh sách bị cắt, CSDL máy chủ locale C.UTF-8 (docs/KIEM_THU_TAI.md) | **Đã xong (09/12/2026)** — 10/12 nén phản hồi + xuất Excel bảng lớn; còn: phân trang phía máy chủ, thử nhiều người dùng / máy chủ thật |
| Email báo lỗi tự lập định kỳ | Lỗi mới → thư cho người lưu mẫu (không nhận được thì quản trị), gộp theo người nhận, mỗi lỗi báo một lần, công tắc ở cấu hình thư (054) | **Đã xong (09/12/2026)** |
| Hoá đơn bán / mua định kỳ | Mẫu HD / MH (053) với dòng hàng, lập qua nghiệp vụ hoá đơn (kho, giá vốn, thuế, hạn TT, hạn mức nợ), tự lập, tạo từ hoá đơn có sẵn | **Đã xong (09/12/2026)** |
| Chứng từ định kỳ ngoại tệ | Mẫu có loại tiền (052), tỷ giá mỗi kỳ: danh mục ngày lập / ghi sổ bình quân quỹ, tài khoản / cố định; thiếu tỷ giá báo lỗi kỳ | **Đã xong (09/12/2026)** |
| Chứng từ định kỳ tự lập | Job nền lập đúng ngày (048), mốc đã lập chỉ tiến (xoá không bị lập lại), đứng tên người lưu mẫu, lỗi báo ở mẫu + Việc cần làm | **Đã xong (09/12/2026)** |
| Loại trừ hợp nhất (giản lược) | B01 công nợ nội bộ, B02 doanh thu – chi phí mua bán nội bộ, cột Loại trừ / Hợp nhất, báo chênh lệch đối chiếu | **Đã xong (08/12/2026)** — còn: lãi nội bộ tồn kho, đầu tư – vốn, B03 |
| BCTC tổng hợp nhiều đơn vị | B01 / B02 / B03 cộng nhiều đơn vị (cột từng đơn vị + tổng), giao dịch nội bộ theo mã số thuế, Excel | **Đã xong (08/12/2026)** — còn: bút toán loại trừ hợp nhất |
| Mẫu thư nhắc nợ | Đơn vị tự soạn thư nhắc nợ (039): trường chèn, bảng hoá đơn, tài khoản nhận tiền, nhiều mức theo số ngày quá hạn, xem thử | **Đã xong (08/12/2026)** |
| Mẫu thư nhắc theo loại | Mẫu riêng cho nhắc phải thu nội bộ / khác (136, 138) và nhắc nhà cung cấp giao hàng cho khoản trả trước (331) (079), hạn giao hàng ghi trên phiếu chi / giấy báo nợ trả trước | **Đã xong (10/12/2026)** |
| Hạn mức chung cả nhóm | Tổng nợ mọi khách trong nhóm ≤ hạn mức nhóm (042), chặn / duyệt vượt, bảng tổng theo nhóm | **Đã xong (08/12/2026)** |
| Hạn mức nợ chặt hơn | Cộng đơn bán đang mở chưa lập HĐ (tuỳ chọn), hạn mức theo nhóm khách (038), tổng hợp tổng nợ tính hạn mức | **Đã xong (08/12/2026)** |
| Dự báo dòng tiền đầy đủ | Thêm trả nợ vay theo lịch, thuế còn nợ theo hạn, khoản thu chi định kỳ nhập tay (037), bật / tắt từng nguồn | **Đã xong (08/12/2026)** |
| Khế ước vay nâng cao | Cách trả nợ gốc (036), lịch trả nợ gốc + lãi, trích lãi vay cuối tháng theo dư nợ từng ngày (LV), trả nợ vay một bấm | **Đã xong (08/12/2026)** — còn: lịch riêng theo ngân hàng, lãi phạt, ngoại tệ, dự báo dòng tiền |
| Nộp thuế & tiền chậm nộp | GTGT / TNDN / TNCN theo kỳ: phải nộp, hạn, đã nộp (đối trừ hạn sớm trước), quá hạn, tiền chậm nộp ước tính, nộp thừa, khớp sổ cái; lập BN / PC nộp thuế | **Đã xong (08/12/2026)** — còn: hạn riêng phần quyết toán TNDN, thuế khác |
| Phụ lục giảm thuế GTGT | Hàng hoá, dịch vụ 10% áp dụng 8%: phụ lục theo mặt hàng / chứng từ, thuế được giảm, soát lẫn thuế suất / lệch 8% / hết chính sách, liên kết 01/GTGT | **Đã xong (08/12/2026)** — còn: phụ lục trong XML 01/GTGT (chờ XSD) |
| Quyết toán TNDN | Bản nháp tờ khai 03/TNDN (A → I) + phụ lục 03-1A (kết quả kinh doanh) + 03-2A (chuyển lỗ), chuyển lỗ chính xác theo năm, ghi lỗ năm quyết toán, tải cả bộ hồ sơ Excel / PDF | **Đã xong (08/12/2026)** — còn: XML (chờ lược đồ) |

## Việc cần chốt trước khi dùng số liệu thật

- Kế toán trưởng rà soát hệ thống tài khoản mẫu (`Sql/002_account_template.sql`) theo chế độ kế
  toán đang áp dụng (TT99/2025 thay TT200 từ 01/01/2026); thêm TK chi tiết như 131111, 331111 nếu cần.
- Mẫu in phiếu thu/chi đang theo bố cục phổ biến (01-TT, 02-TT) — cần đối chiếu mẫu đơn vị dùng.
- Công thức chỉ tiêu B01/B02/B03 đang theo bố cục TT200 phổ biến — kế toán trưởng rà theo TT99 (bật "Hiện công thức"
  trên màn báo cáo để xem). Tờ khai GTGT và tờ khai quyết toán TNDN (03/TNDN) là bản nháp đối chiếu, nộp qua phần mềm kê khai của cơ quan thuế.
