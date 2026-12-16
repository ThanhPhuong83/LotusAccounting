# Đề xuất: Kỹ thuật sản phẩm

Ngày 16/12/2026. Đã duyệt. **Đợt 1 làm xong 16/12/2026 (263)**; đợt 2, đợt 3 chưa làm. Duyệt định mức là tuỳ chọn, mặc định tắt. Vật tư vượt mức do kế toán xác nhận từng lần. Câu hỏi 3 (hải quan) chưa có trả lời.

Phần này giữ định mức của sản phẩm: làm bằng gì, bao nhiêu, đổi từ khi nào, ai cho đổi. Lệnh sản xuất, hoạch định vật tư, gia công ngoài, lắp ráp và giá thành đều lấy số từ đây.

## Đang có và còn thiếu (trước đợt 1)

| Việc | Hiện nay | Còn thiếu |
|---|---|---|
| Định mức của một sản phẩm | Một bộ, có ngày áp dụng, giữ bộ cũ | Nhiều bộ song song: bộ thường, bộ gia công ngoài, bộ làm thử |
| Đổi định mức | Ghi đè hoặc áp dụng từ một ngày | Lý do đổi, so bản cũ với bản mới, người duyệt, lệnh nào đang dùng bản cũ |
| Vật tư thay thế | Xuất vật tư khác được, nhưng phần mềm báo vật tư chính thiếu và vật tư kia vượt định mức | Khai trước vật tư nào thay được vật tư nào, tỷ lệ quy đổi |
| Phụ phẩm, phế liệu thu hồi | Lập tay phiếu nhập kho Có 154. Giá thành có giảm, nhưng số này lẫn vào dở dang đầu kỳ và hiện như một thành phẩm ở báo cáo vật tư so với định mức | Khai trên định mức, ghi theo lệnh, thẻ giá thành có dòng riêng |
| Hao hụt | Tỷ lệ % | Số lượng cố định mỗi lệnh (hao lúc chỉnh máy, cắt thử) |
| Vật tư dùng vượt mức bình thường | Báo cáo có số vượt; kế toán tự lập phiếu chuyển sang giá vốn | Gợi ý số vượt lúc tính giá thành để kế toán quyết |
| Sản phẩm nhiều cấp | Hoạch định vật tư tự bung nhiều cấp | Xem cả cây cấu trúc; tra một vật tư đang nằm trong những sản phẩm nào |
| Bản vẽ, tài liệu kỹ thuật | Không có | Đính kèm vào định mức |

**Lỗi cần sửa kèm:** nhập định mức áp dụng từ một ngày trong tương lai thì bộ mới dùng ngay hôm nay. Lệnh sản xuất, hoạch định, gia công ngoài và lắp ráp đang lấy bộ lưu sau cùng, không xét ngày. Chỉ báo cáo vật tư so với định mức và khấu trừ thuế tiêu thụ đặc biệt xét đúng ngày.

## Đề xuất làm, chia ba đợt

### Đợt 1. Quản lý định mức

1. **Nhiều bộ định mức cho một sản phẩm.** Mỗi bộ có mã, tên, loại (sản xuất, gia công ngoài, làm thử), thời gian hiệu lực, trạng thái (nháp, đang dùng, ngừng dùng). Một bộ mặc định cho sản xuất, một cho gia công ngoài. Lệnh tự lấy bộ mặc định còn hiệu lực vào ngày lệnh, người lập đổi sang bộ khác được.
2. **Định mức tính cho nhiều sản phẩm.** Nhập "cho 100 cái" thay vì phải chia ra 0,0125 kg một cái.
3. **Đổi định mức có lý do và ngày áp dụng.** Trước khi lưu, màn hiện dòng nào thêm, bớt, đổi số lượng và tiền vật tư một sản phẩm tăng giảm bao nhiêu theo giá hiện tại.
4. **Duyệt định mức: tuỳ chọn của đơn vị, mặc định tắt.** Bật thì bộ mới ở trạng thái nháp cho tới khi người có quyền "Duyệt định mức" duyệt. Người lập không tự duyệt.
5. **Lệnh đang làm.** Lệnh giữ định mức lúc lập như hiện nay. Khi đổi định mức, phần mềm liệt kê các lệnh đang mở; người dùng chọn lệnh nào lấy bộ mới. Lệnh đã xuất vật tư hoặc đã báo hoàn thành thì không cho chọn.
6. **Cây cấu trúc và nơi dùng.** Bung sản phẩm thành bán thành phẩm, vật tư qua các cấp, có số lượng và tiền. Chọn một vật tư để xem mọi sản phẩm dùng nó.
7. **Đính kèm** bản vẽ, quy cách vào định mức.

Định mức đang có chuyển thành bộ mặc định của từng sản phẩm, số liệu không đổi.

### Đợt 2. Vật tư thay thế, hao hụt

1. **Khai vật tư thay thế trên dòng định mức:** vật tư nào, 1 đơn vị vật tư chính bằng bao nhiêu vật tư thay, thứ tự ưu tiên, thời gian cho phép.
2. **Dùng khi xuất vật tư theo lệnh:** vật tư chính không đủ tồn thì phần mềm nêu vật tư thay còn bao nhiêu. Người lập chọn, phần mềm không tự thay.
3. **So định mức đúng:** vật tư thay được quy đổi về vật tư chính, không còn báo một bên thiếu một bên vượt.
4. **Hoạch định vật tư** vẫn tính theo vật tư chính, chỉ ghi chú "có vật tư thay còn tồn" để người mua cân nhắc.
5. **Hao hụt cố định mỗi lệnh,** cộng thêm vào hao hụt %.

Ví dụ (số minh hoạ): lệnh 100 bàn cần 250 m vải A, kho còn 200 m. Vải B thay được, 1 m A = 1,1 m B. Phiếu xuất gợi ý 200 m A + 55 m B, lệnh báo đủ định mức.

### Đợt 3. Phụ phẩm, phế liệu, vật tư vượt mức

1. **Khai phụ phẩm, phế liệu trên định mức:** mặt hàng, số lượng dự kiến cho một sản phẩm, giá thu hồi ước tính.
2. **Ghi số thu hồi theo lệnh:** nhập số thật, phần mềm lập phiếu nhập kho Nợ 152 (hoặc 155) / Có 154 theo giá thu hồi. Kế toán sửa giá được.
3. **Giá thành:** số thu hồi trừ vào chi phí nguyên vật liệu của đúng lệnh, vụ việc; thẻ giá thành có dòng riêng; báo cáo vật tư không còn tính phế liệu là thành phẩm.
4. **Vật tư vượt mức bình thường:** đơn vị khai mức vượt chấp nhận (%), bỏ trống thì không gợi ý. Lúc tính giá thành, phần mềm nêu vật tư vượt quá mức đó và số tiền. Kế toán nhập số cuối cùng và lý do, phần mềm ghi Nợ 632 / Có 621; phần còn lại mới vào giá thành. Phần mềm không tự ghi.

## Căn cứ

| Nội dung | Nguồn | Đã đọc |
|---|---|---|
| Phụ phẩm tính theo giá trị thuần có thể thực hiện được, trừ khỏi chi phí chế biến chung của sản phẩm chính | Chuẩn mực kế toán số 02, đoạn 09 | Bản đăng lại, chưa đối chiếu công báo |
| Chi phí nguyên vật liệu trên mức bình thường không tính vào giá gốc hàng tồn kho | Chuẩn mực kế toán số 02, đoạn 11 | Bản đăng lại |
| Phần vật tư trên mức bình thường ghi Nợ 632; phế liệu thu hồi nhập kho Nợ 152 / Có 154 theo giá có thể thu hồi | Thông tư 99/2025/TT-BTC, TK 154 | Hai trang kế toán dẫn lại, chưa đối chiếu phụ lục gốc |
| Hàng gia công, sản xuất xuất khẩu: lưu hồ sơ định mức thực tế, thông báo theo năm tài chính khi quyết toán với hải quan | Điều 55 Thông tư 38/2015/TT-BTC, sửa bởi Thông tư 121/2025/TT-BTC | Bản đăng lại |

Luật không ấn định "mức bình thường" là bao nhiêu nên đơn vị phải tự khai. Chưa đọc được văn bản gốc về định mức vật tư trong quy định thuế TNDN hiện hành (Nghị định 320/2025/NĐ-CP), nên đề xuất này không gắn cảnh báo thuế nào.

## Chưa đưa vào

- **Công đoạn riêng cho từng bộ định mức.** Công đoạn vẫn khai theo sản phẩm. Chỉ cần khi hai cách làm cùng một sản phẩm đi qua máy khác nhau.
- **Tự chọn bộ định mức theo cỡ lô,** tự chia tỷ lệ dùng vật tư thay thế.
- **Sản phẩm chọn cấu hình** (khách chọn màu, cỡ thì sinh định mức).
- **Bảng định mức thực tế nộp hải quan.** Chỉ làm nếu đơn vị nhập vật tư miễn thuế để làm hàng xuất khẩu.

## Ảnh hưởng

- Nằm trong công tắc "Sản xuất, giá thành", không thêm công tắc mới. Riêng màn Định mức mở cả khi chỉ bật "Kho nâng cao", vì lệnh lắp ráp cũng lấy định mức; hiện gói Thương mại có lắp ráp mà không khai được định mức.
- Thêm một quyền: Duyệt định mức.
- Những chỗ phải sửa để lấy đúng bộ và đúng ngày: lệnh sản xuất, tính vật tư cần xuất, hoạch định vật tư, gợi ý đặt hàng, gia công ngoài, lắp ráp, vật tư so với định mức, khấu trừ thuế tiêu thụ đặc biệt.
- Lệnh sản xuất và kết quả tính giá thành đã có không bị tính lại.

## Cần bạn quyết

1. Duyệt định mức: tuỳ chọn, mặc định tắt (đề xuất), hay bắt buộc mọi đơn vị?
2. Vật tư vượt mức: kế toán xác nhận từng lần (đề xuất), hay chỉ cần báo cáo như hiện nay?
3. Nhà máy có nhập vật tư miễn thuế để gia công hoặc sản xuất xuất khẩu không? Có thì thêm đợt 4 làm bảng định mức thực tế cho hải quan.
