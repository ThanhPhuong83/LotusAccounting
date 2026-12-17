# Đề xuất: Kế hoạch sản xuất tổng thể và xếp lịch theo năng lực

Ngày 17/12/2026. **Chờ duyệt, chưa làm.**

Phần này trả lời ba câu hỏi của nhà máy: tháng này, tuần này làm mặt hàng nào, bao nhiêu; máy và người có làm nổi không; đơn gấp chen vào thì đơn nào lùi.

## Đang có và còn thiếu

| Việc | Hiện nay | Còn thiếu |
|---|---|---|
| Kế hoạch tháng, tuần | Nhập từng dòng dự báo: mặt hàng, ngày, số lượng | Bảng kế hoạch mặt hàng theo tuần, tháng, có tồn đầu, nhu cầu, sản xuất, tồn cuối; chốt và giữ bản đã chốt |
| Tính vật tư cần mua, lệnh cần làm | Có, nhiều cấp, theo định mức và thời gian mua | Lấy số sản xuất từ kế hoạch đã chốt |
| Kế hoạch ổn định | Mỗi lần chạy tính lại từ đầu, có thể đổi cả những ngày sát hôm nay | Khoảng ngày giữ nguyên, phần mềm không tự đổi |
| Đơn mua, lệnh đang có bị lệch ngày | Chỉ đề xuất đặt thêm | Nhắc kéo sớm, dời muộn, giảm hoặc huỷ đơn, lệnh đang có |
| Năng lực máy, tổ | Có giờ năng lực từng trung tâm, bảng tải, ô đỏ khi quá tải | Xem tải ngay lúc lập kế hoạch tháng, tuần |
| Lịch công đoạn | Mỗi lệnh xếp riêng, coi như máy luôn rảnh; người dùng tự dời ngày | Xếp nhiều lệnh cùng lúc vào giờ máy còn trống, theo thứ tự ưu tiên; trung tâm làm thay |
| So kế hoạch với thực hiện | Không có | Kế hoạch, đã ra lệnh, đã hoàn thành, tỷ lệ đạt |

## Đề xuất làm, chia ba đợt

### Đợt 1. Bảng kế hoạch sản xuất tổng thể

1. **Lập kế hoạch** cho một khoảng thời gian, chia theo tuần hoặc tháng, cho mọi kho hoặc một kho. Chọn mặt hàng đưa vào; thường là thành phẩm chính và bán thành phẩm dùng máy khan hiếm.
2. **Phần mềm điền sẵn** từng kỳ: tồn đầu, nhu cầu (đơn bán còn phải giao và dự báo, trừ phần trùng như hoạch định vật tư đang làm), hàng đang sản xuất, số đề xuất sản xuất, tồn cuối. Số đề xuất giữ tồn tối thiểu, theo số lượng tối thiểu và bội số đã khai ở mặt hàng.
3. **Người lập sửa số sản xuất** từng ô. Tồn cuối âm hiện đỏ, dưới tồn tối thiểu hiện vàng.
4. **Kiểm tải ngay trên màn:** giờ cần so với giờ năng lực của từng trung tâm theo kỳ. Bấm ô quá tải để xem mặt hàng nào gây ra.
5. **Chốt kế hoạch.** Kế hoạch chốt mới được dùng để tính vật tư. Sửa sau khi chốt thì tạo bản mới, ghi lý do, giữ bản cũ. Bắt buộc người khác duyệt là tuỳ chọn của đơn vị, mặc định tắt.
6. **Tính vật tư theo kế hoạch:** mặt hàng có trong kế hoạch chốt thì hoạch định vật tư lấy đúng số đã chốt, không tự đề xuất số khác. Mặt hàng ngoài kế hoạch tính như hiện nay. Nhu cầu vượt kế hoạch chốt thì nêu cảnh báo.
7. **Lập lệnh sản xuất từ kế hoạch,** từng ô hoặc nhiều ô. Phần đã ra lệnh không ra lại được.
8. **Theo dõi:** kế hoạch, đã ra lệnh, đã hoàn thành, còn thiếu, theo mặt hàng và kỳ. Xuất Excel.

Ví dụ (số minh hoạ): bàn tồn 50 cái, tồn tối thiểu 20, mỗi cái cần 1 giờ lắp ráp, tổ lắp ráp có 50 giờ một tuần.

| | Tuần 1 | Tuần 2 | Tuần 3 | Tuần 4 |
|---|---|---|---|---|
| Nhu cầu | 50 | 70 | 50 | 30 |
| Phần mềm đề xuất sản xuất | 20 | 70 | 50 | 30 |
| Giờ lắp ráp cần / có | 20 / 50 | **70 / 50** | 50 / 50 | 30 / 50 |
| Người lập sửa thành | 40 | 50 | 50 | 30 |
| Tồn cuối sau khi sửa | 40 | 20 | 20 | 20 |

Tuần 2 quá tải 20 giờ, kéo 20 cái lên tuần 1 thì đủ hàng và không phải tăng ca.

### Đợt 2. Giữ kế hoạch ổn định, nhắc điều chỉnh

1. **Số ngày giữ nguyên,** khai cho đơn vị, từng mặt hàng khai riêng được. Trong khoảng này phần mềm không tự đổi, không tự thêm đề xuất; thiếu hàng thì đặt đề xuất vào ngày đầu tiên sau khoảng giữ nguyên và báo trễ. Người dùng vẫn sửa tay được. Để trống là như hiện nay.
2. **Nhắc điều chỉnh** đơn mua, lệnh sản xuất đang có: kéo sớm, dời muộn, giảm số lượng, không còn cần. Mỗi dòng ghi lý do và ngày cũ, ngày nên đổi. Đơn vị khai lệch dưới mấy ngày thì bỏ qua.
3. **Phần mềm không tự sửa** đơn mua đã gửi nhà cung cấp. Với lệnh sản xuất, người dùng chọn dòng rồi bấm áp dụng.
4. **Nhu cầu này của ai:** từ một lệnh hoặc đơn mua, xem đang phục vụ đơn bán nào và ngược lại, để biết trễ thì ảnh hưởng khách nào.

### Đợt 3. Xếp lịch theo năng lực thật

1. **Mức ưu tiên trên lệnh sản xuất.** Thứ tự xếp mặc định: mức ưu tiên, ngày phải xong, ngày lệnh. Đơn vị đổi được thứ tự này.
2. **Nút Xếp lịch:** xếp các công đoạn chưa xong vào giờ máy còn trống, lệnh ưu tiên trước. Công đoạn đang làm và ngày đã dời tay giữ nguyên.
3. **Xem trước rồi mới lưu:** lệnh nào đổi ngày, lệnh nào trễ bao nhiêu ngày, trung tâm nào nghẽn.
4. **Trung tâm làm thay** khai trên quy trình, có giờ máy riêng. Trung tâm chính hết chỗ thì phần mềm gợi ý, người dùng chọn.
5. **Bảng lịch theo trung tâm và ngày:** kéo thả công đoạn sang ngày hoặc trung tâm khác, ô quá tải hiện ngay.
6. **Đánh dấu thiếu vật tư:** công đoạn xếp vào ngày vật tư chưa về thì báo, kèm ngày về dự kiến.

Xếp theo ngày, chưa theo giờ và ca. Xếp chi tiết từng giờ cần số liệu máy chạy tại xưởng, thuộc phần điều hành xưởng (MES) đã để sau.

## Chưa làm trong đề xuất này

- Tự tìm lịch tối ưu bằng thuật toán; thời gian đổi khuôn phụ thuộc thứ tự mặt hàng.
- Lập kế hoạch chung cho nhiều nhà máy: làm cùng phần nhiều nhà máy.
- Tự dự báo nhu cầu từ số bán quá khứ.

## Phần mềm đang dùng thay đổi thế nào

- Đơn vị không lập kế hoạch thì hoạch định vật tư và lịch công đoạn chạy y như cũ.
- Ba đợt nằm trong phân hệ Hoạch định vật tư, công đoạn; tắt phân hệ thì ẩn hết.
- Không tạo bút toán, không đụng số liệu kế toán.

## Căn cứ

| Nội dung | Nguồn | Mức xác minh |
|---|---|---|
| Kế hoạch theo quý, tháng, tuần, lấy từ đơn hàng hoặc dự báo; kiểm tồn cuối kỳ, cảnh báo vượt công suất; lập lệnh từ kế hoạch | Tài liệu hướng dẫn của một phần mềm sản xuất trong nước | Đã đọc trang hướng dẫn |
| Mặt hàng chính lập kế hoạch riêng, tách khỏi hoạch định vật tư thường, để kế hoạch ổn định | Tài liệu của một ERP quốc tế | Đã đọc, bản tài liệu cũ |
| Khoảng giữ nguyên: không tự đổi đề xuất, đề xuất mới đặt vào cuối khoảng | Cùng ERP trên, cả bản mới | Đã đọc |
| Nhiều mốc thời gian: giữ nguyên, tự chuyển thành đơn, xét năng lực, nhắc điều chỉnh | Tài liệu của một ERP quốc tế khác | Đã đọc |
| Xử lý quá tải: tăng năng lực, dùng máy thay, tìm chỗ trống trên bảng lịch | Tài liệu đào tạo của ERP thứ nhất | Đã đọc |
| Thứ tự ưu tiên khi xếp lịch, so kế hoạch với thực hiện | Đề xuất của bản này | Chưa tìm thấy tài liệu mô tả rõ |

Không có văn bản pháp luật nào quy định phần này.

## Cần bạn chọn

1. Làm cả ba đợt theo thứ tự trên, hay chỉ đợt 1 trước rồi dùng thử? Đề nghị: làm đợt 1 trước, vì đợt 2 và đợt 3 dựa vào kế hoạch chốt.
2. Nhà máy đang lập kế hoạch theo tuần hay tháng? Phần mềm cho cả hai; câu trả lời chỉ để đặt mặc định.
