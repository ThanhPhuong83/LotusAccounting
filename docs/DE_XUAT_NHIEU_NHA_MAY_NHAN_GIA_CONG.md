# Đề xuất: Nhiều nhà máy, nhận gia công, chất lượng trong sản xuất, chi phí vượt mức

Ngày 17/12/2026. Đã duyệt cả bốn đợt, giá thành tính riêng từng nhà máy. **Đợt 1 (270), đợt 2 (271), đợt 3 (272) xong 17/12/2026.** Đây là các phần còn lại của lõi sản xuất trước khi sang điều hành xưởng (MES).

**Nhiều nhà máy** và **Nhận gia công** là hai tuỳ chọn bật theo từng đơn vị, mặc định tắt. Không bật thì phần mềm chạy như hiện nay, không thêm ô nhập nào.

## Đang có và còn thiếu

| Việc | Hiện nay | Còn thiếu |
|---|---|---|
| Nhiều nhà máy cùng một công ty | Nhiều kho; hoạch định được cho một nhóm kho | Nhà máy là gì, kho và máy nào thuộc nhà máy nào; quy trình riêng từng nhà máy; điều chuyển giữa các nhà máy; giá thành từng nhà máy |
| Công ty con, chi nhánh có sổ riêng | Có, ở phân hệ Nhiều đơn vị, hợp nhất | Không thuộc đề xuất này |
| Gia công | Thuê ngoài gia công | Nhận gia công cho khách: vật tư của khách, tiền công, quyết toán vật tư |
| Chất lượng | Kiểm hàng nhập kho, xử lý hàng không đạt, truy xuất lô, thu hồi | Kiểm tại công đoạn, kiểm trước khi giao, lý do hỏng, làm lại, khắc phục nguyên nhân |
| Chi phí vượt mức bình thường | Vật tư | Nhân công; chi phí chung cố định khi chạy dưới công suất |

## Đợt 1. Nhiều nhà máy (tuỳ chọn)

Dùng cho nhiều nhà máy cùng một pháp nhân, chung sổ kế toán.

1. **Danh mục nhà máy.** Khi bật, phần mềm tạo sẵn một nhà máy và gán toàn bộ kho, trung tâm công việc đang có vào đó. Sau đó đơn vị thêm nhà máy và gán lại.
2. **Lệnh sản xuất ghi nhà máy.** Chỉ chọn được kho và máy của nhà máy đó.
3. **Quy trình và định mức theo nhà máy.** Không khai riêng thì dùng bản chung.
4. **Kế hoạch, hoạch định, xếp lịch** chạy cho một nhà máy hoặc tất cả.
5. **Nhà máy này cấp cho nhà máy kia.** Mặt hàng khai nơi làm và số ngày vận chuyển. Nhà máy cần hàng thì hoạch định đề xuất điều chuyển, không đề xuất mua.
6. **Lệnh điều chuyển** có ba bước: xuất, đang đi đường, đã nhận. Hàng đang đi vẫn là tồn kho của công ty. Nhận thiếu thì phải ghi lý do.
7. **Giá thành theo nhà máy.** Chi phí chung của nhà máy nào chỉ phân bổ cho lệnh của nhà máy đó. Đơn vị muốn tính chung thì chọn tính chung.
8. **Phân quyền theo nhà máy,** dựa trên phân quyền theo kho đang có.

## Đợt 2. Nhận gia công cho khách (tuỳ chọn)

1. **Đơn nhận gia công:** khách, sản phẩm, số lượng, đơn giá công, định mức vật tư khách giao, tỷ lệ hao hụt cho phép, phế liệu trả lại hay được giữ.
2. **Sổ vật tư của khách,** tách hẳn tồn kho của công ty: nhận, đưa vào làm, trả lại, hỏng. Theo từng khách, đơn, mặt hàng, lô và nơi để. Chỉ ghi số lượng, không tạo bút toán, không ảnh hưởng giá xuất kho.
3. **Lệnh sản xuất cho đơn gia công** dùng chung công đoạn, xếp lịch, báo cáo. Vật tư của khách lấy ở sổ trên; vật tư phụ của công ty xuất kho như bình thường. Thiếu vật tư khách thì nhắc khách giao, không đề xuất mua.
4. **Thành phẩm gia công là hàng của khách,** không nhập TK 155. Giao theo phiếu giao hàng.
5. **Hoá đơn tiền công** theo số đã giao: doanh thu là tiền gia công, không gồm giá trị vật tư của khách. Giá vốn là chi phí công ty bỏ ra.
6. **Quyết toán vật tư:** đã nhận, dùng theo định mức, trả lại, phế liệu, chênh lệch. In biên bản đối chiếu với khách. Dùng quá mức cho phép thì người dùng chọn bồi thường khách hay tính vào chi phí.
7. **Số liệu cho thuyết minh báo cáo tài chính:** vật tư, hàng hoá nhận gia công cuối kỳ theo số lượng, chủng loại, quy cách, phẩm chất.

Ví dụ (số minh hoạ): khách giao 1.050 m vải để may 500 áo, định mức 2 m một áo, hao hụt cho phép 3%, tiền công 40.000 đồng một áo.

| | |
|---|---|
| Được dùng: 500 × 2 × 1,03 | 1.030 m |
| Thực dùng | 1.040 m |
| Trả lại khách | 10 m |
| Vượt mức, phải thống nhất với khách | **10 m** |
| Hoá đơn: 500 × 40.000 | 20.000.000 đồng, chưa thuế |

## Đợt 3. Chất lượng trong sản xuất

1. **Danh mục lý do hỏng.** Báo cáo công đoạn tách số hỏng theo lý do.
2. **Kiểm tại công đoạn,** dùng chung kế hoạch kiểm đang có. Công đoạn đánh dấu bắt buộc thì phải kiểm đạt mới làm công đoạn sau.
3. **Kiểm trước khi giao hàng** cho mặt hàng hoặc khách hàng yêu cầu.
4. **Làm lại:** hàng lỗi quay về một công đoạn hoặc lập lệnh làm lại gắn với lệnh gốc. Giờ và vật tư làm lại được tách riêng để biết tốn bao nhiêu.
5. **Phiếu không phù hợp:** nguyên nhân, cách khắc phục, người làm, hạn, kiểm lại. Nối được với khiếu nại của khách.
6. **Báo cáo tỷ lệ hỏng** theo công đoạn, máy, lý do, sản phẩm.

## Đợt 4. Nhân công, chi phí chung vượt mức bình thường

Làm giống phần vật tư đã có: phần mềm gợi ý, kế toán xác nhận kèm lý do rồi mới ghi sổ.

1. **Nhân công:** so giờ công báo cáo với giờ chuẩn theo quy trình. Vượt quá tỷ lệ đơn vị khai thì gợi ý phần tính thẳng vào giá vốn (Nợ 632 / Có 622).
2. **Chi phí chung cố định:** đơn vị khai khoản nào của TK 627 là cố định và công suất bình thường của nhà máy hoặc trung tâm. Tháng chạy dưới công suất thì phần không phân bổ được ghi vào giá vốn (Nợ 632 / Có 627).
3. **Không khai công suất bình thường** thì giá thành tính như hiện nay.

Ví dụ (số minh hoạ): khấu hao, thuê xưởng tháng này 100 triệu, công suất bình thường 1.000 giờ máy, thực tế chạy 800 giờ. Giá thành nhận 80 triệu, giá vốn nhận 20 triệu.

## Cần quyết

| Câu hỏi | Đề nghị |
|---|---|
| Làm theo thứ tự nào | 1, 2, 3, 4. Nhiều nhà máy phải trước vì nó đổi cách gắn kho, máy, lệnh của mọi phần sau |
| Giá thành nhiều nhà máy | Tính riêng từng nhà máy, có lựa chọn tính chung |
| Vật tư của khách có ghi giá trị không | Số lượng là bắt buộc; giá trị tham khảo để tính bồi thường, không bắt buộc |
| Phế liệu gia công thuộc ai | Khai trên từng đơn nhận gia công |

## Chưa làm trong đề xuất này

- Công nhân bấm giờ tại máy, quét mã, lấy số liệu từ máy: thuộc MES.
- Quản lý khuôn theo số lần dùng, phụ tùng theo máy: làm cùng MES.
- Bộ hồ sơ quyết toán hải quan cho gia công xuất khẩu, ngoài bảng định mức thực tế đã có.

## Căn cứ

- Thông tư 99/2025/TT-BTC, nguyên tắc kế toán hàng tồn kho: hàng nhận gia công không thuộc quyền sở hữu và kiểm soát thì không phản ánh là hàng tồn kho, phải mở sổ chi tiết theo dõi và thuyết minh trên báo cáo tài chính.
- Thông tư 99/2025/TT-BTC, TK 511: đơn vị nhận gia công ghi doanh thu là số tiền gia công thực tế được hưởng, không gồm giá trị vật tư, hàng hoá nhận gia công.
- Thông tư 99/2025/TT-BTC, TK 154 và TK 627: nhân công trực tiếp trên mức bình thường ghi vào giá vốn; chi phí sản xuất chung cố định phân bổ theo công suất bình thường, phần không phân bổ được ghi vào giá vốn trong kỳ.
- Thông tư 99/2025/TT-BTC, mẫu thuyết minh báo cáo tài chính: vật tư, hàng hoá nhận giữ hộ, nhận gia công phải nêu chi tiết số lượng, chủng loại, quy cách, phẩm chất cuối kỳ.
- Nghị định 181/2025/NĐ-CP, Điều 7 khoản 2: giá tính thuế GTGT với gia công hàng hoá là giá gia công theo hợp đồng chưa có thuế, gồm tiền công, nhiên liệu, vật liệu phụ và chi phí khác phục vụ gia công.

Các đoạn trên đọc từ bản đăng lại của văn bản, chưa đối chiếu bản trên Công báo. Nghị định 181/2025/NĐ-CP đã được sửa đổi năm 2026; đã kiểm khoản này trong [văn bản hợp nhất 18/VBHN-BTC ngày 4/6/2026](https://thuvienphapluat.vn/van-ban/Thue-Phi-Le-Phi/Van-ban-hop-nhat-18-VBHN-BTC-2026-Nghi-dinh-huong-dan-thi-hanh-Luat-Thue-gia-tri-gia-tang-708369.aspx): không đổi. Nghị định 273/2026/NĐ-CP ban hành sau đó, theo danh mục văn bản của Chính phủ là về kinh doanh hàng miễn thuế; chưa đọc toàn văn.
