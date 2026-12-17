# Đề xuất: Điều hành xưởng (MES)

Ngày 17/12/2026. Duyệt 17/12/2026 theo các đề nghị ở mục Cần quyết. **Đợt 1 đã làm (274), đợt 2 đã làm (275, 276), đợt 3 đã làm (277)** — còn thử với máy thật ở một chuyền.

**Hướng làm:** chung hệ thống với ERP (một máy chủ, một cơ sở dữ liệu, một bộ tài khoản), thêm một giao diện riêng cho xưởng tại địa chỉ `/xuong`, dùng trên máy tính bảng hoặc màn hình cảm ứng đặt cạnh máy. Không dựng hệ thống thứ hai có dữ liệu riêng, vì lệnh, lịch, báo cáo công đoạn, chất lượng, giá thành đã nằm trong ERP; tách ra phải đồng bộ hai chiều và dễ lệch số.

**Điều hành xưởng** là một phân hệ bật ở Phân hệ sử dụng, mặc định tắt. Không bật thì phần mềm chạy như hiện nay.

## Đang có và còn thiếu

| Việc | Hiện nay | Còn thiếu |
|---|---|---|
| Việc của từng máy | Lịch công đoạn theo giờ máy, bảng lịch kéo thả | Màn hình tại máy nêu việc phải làm theo thứ tự |
| Báo cáo công đoạn | Văn phòng nhập số đạt, hỏng, làm lại, giờ máy, giờ công, tên tổ | Công nhân tự báo tại máy, quét mã thay gõ, giờ tính từ lúc bấm bắt đầu, kết thúc |
| Người làm | Ô ghi tên tổ, người làm bằng chữ | Từng công nhân theo mã nhân viên, nhiều người cùng làm một công đoạn |
| Dừng máy | Lịch dừng do bảo trì | Dừng ngoài kế hoạch có lý do: hỏng máy, chờ vật tư, chờ kiểm, đổi khuôn, mất điện |
| Gọi hỗ trợ | Không có | Báo động tại chuyền (andon): gọi vật tư, chất lượng, bảo trì, tổ trưởng; đo thời gian phản hồi |
| Hiệu suất thiết bị | Tỷ lệ hỏng, tải năng lực | OEE theo máy, ca, ngày; tổn thất lớn nhất nằm ở đâu |
| Lương theo sản phẩm | HRM gửi chi phí lương sang ERP | ERP gửi sản lượng, giờ của từng công nhân sang HRM |
| Bảo trì | Kế hoạch theo ngày hoặc theo chỉ số máy nhập tay | Chỉ số giờ chạy, số sản phẩm tự lấy từ báo cáo; báo hỏng từ tại máy |
| Khuôn, dụng cụ | Theo dõi như công cụ dụng cụ | Đếm số lần dùng, nhắc bảo dưỡng, thay |
| Lấy số liệu từ máy | Không có | Bộ đếm, tín hiệu chạy dừng đọc thẳng từ máy |

## Cách làm chung cho cả ba đợt

1. **Trạm làm việc.** Mỗi máy tính bảng là một trạm, gắn với một trung tâm công việc hoặc một máy. Quản trị cấp mã cho trạm một lần; trạm chỉ thấy việc của nơi mình.
2. **Công nhân đăng nhập tại trạm** bằng mã nhân viên và mã PIN, sau này quét thẻ. Không cần mật khẩu như tài khoản văn phòng. Công nhân chỉ làm được việc ở trạm, không vào được phần kế toán.
3. **Màn hình cho xưởng:** chữ to, nút to, ít ô nhập; quét mã QR trên phiếu công đoạn thay cho gõ; dùng được bằng găng tay.
4. **Mất mạng vẫn báo được.** Trạm lưu tạm, có mạng thì gửi lại. Mỗi lần báo có mã riêng nên máy chủ không ghi trùng.
5. **Mọi kiểm tra như hiện nay** chạy ở máy chủ: công đoạn sau không vượt công đoạn trước, công đoạn phải kiểm thì chờ kiểm đạt, tháng đã khoá sổ hoặc đã tính giá thành thì không thêm báo cáo.
6. **Tổ trưởng sửa được số đã báo,** phải ghi lý do; nhật ký giữ số cũ.

## Đợt 1. Màn hình tại xưởng, dừng máy, andon, OEE

1. **Danh sách việc của trạm** theo lịch đã xếp, lệnh ưu tiên trước. Thấy được vật tư đã xuất đủ chưa, công đoạn trước đã xong bao nhiêu.
2. **In phiếu công đoạn có mã QR** từ lệnh sản xuất, đi kèm hàng trên chuyền.
3. **Bắt đầu, tạm dừng, kết thúc.** Công nhân quét phiếu, bấm Bắt đầu; giờ máy, giờ công tính theo thời gian thật và số người đang đăng nhập ở trạm. Khi xong, nhập số đạt, hỏng, cần làm lại, chọn lý do hỏng có sẵn. Công đoạn cuối tự báo hoàn thành như hiện nay.
4. **Dừng máy có lý do.** Danh mục lý do dừng, chia có kế hoạch (nghỉ ca, đổi khuôn, bảo trì định kỳ) và ngoài kế hoạch. Dừng do hỏng máy thì lập luôn yêu cầu sửa chữa ở phân hệ Bảo trì.
5. **Andon.** Nút gọi hỗ trợ trên trạm; bộ phận được gọi thấy ngay trên màn hình của mình, bấm Nhận, bấm Xong. Báo cáo thời gian phản hồi và số lần gọi theo loại.
6. **Màn hình tổng xưởng** cho TV ở xưởng: trạng thái từng máy (đang chạy, dừng, chờ việc), sản lượng ca so với kế hoạch, lời gọi andon đang chờ.
7. **Ca làm việc.** Khai giờ bắt đầu, kết thúc từng ca của trung tâm, để chia số liệu theo ca và tính thời gian có kế hoạch.
8. **OEE** theo cách tính của ISO 22400-2, từ số đã báo:
   - Khả dụng = thời gian chạy thực tế / thời gian có kế hoạch (giờ ca trừ dừng có kế hoạch).
   - Hiệu suất = số đã làm × giờ chuẩn một sản phẩm / thời gian chạy thực tế.
   - Chất lượng = số đạt / số đã làm.
   - OEE = khả dụng × hiệu suất × chất lượng. Báo cáo theo máy, ca, ngày, kèm biểu đồ lý do dừng nhiều nhất.

Ví dụ (số minh hoạ): ca 8 giờ, nghỉ có kế hoạch 1 giờ, dừng chờ vật tư 1 giờ. Giờ chuẩn 0,05 giờ một sản phẩm, làm được 100, đạt 95. Khả dụng 6/7 = 85,7%; hiệu suất 100 × 0,05 / 6 = 83,3%; chất lượng 95%. OEE = 67,9%.

Làm thử ở một chuyền trước, chạy song song với cách báo hiện nay một đến hai tuần rồi mới bỏ cách cũ.

**Đã làm (274), khác đề xuất:** địa chỉ thực tế là `/#/xuong`. Dừng do hỏng máy tự gọi bảo trì và có nút mở màn Bảo trì thiết bị, chưa tự lập lệnh bảo trì (lệnh cần TK chi phí do người lập chọn). Màn hình tổng xưởng nêu sản lượng đạt trong ngày, chưa so với kế hoạch ca. Giờ chia theo thời gian có mặt, chưa có tuỳ chọn chia đều. Giờ của lượt làm sửa bằng cách xoá báo cáo công đoạn rồi báo lại ở văn phòng. Ca không ai đăng nhập, không chạy, không dừng ở trạm không tính vào thời gian có kế hoạch.

## Đợt 2. Sản lượng sang HRM, bảo trì gắn máy, khuôn

1. **Danh mục công nhân** có mã nhân viên trùng với HRM. HRM gửi sang qua kết nối đang dùng; chưa có thì nhập Excel.
2. **Sản lượng, giờ của từng công nhân** theo công đoạn, sản phẩm, ngày, ca. Nhiều người cùng làm thì chia theo thời gian mỗi người có mặt ở trạm.
3. **Chốt kỳ và gửi HRM.** Tổ trưởng xác nhận số của tổ, kế toán chốt kỳ; HRM lấy số đã chốt qua kết nối. Sửa sau khi chốt phải lập điều chỉnh, không sửa thẳng số đã gửi. Tính tiền lương vẫn làm ở HRM.
4. **Chỉ số máy tự cập nhật.** Giờ chạy, số sản phẩm của máy lấy từ báo cáo để kế hoạch bảo trì theo chỉ số tự nhắc, không phải nhập tay.
5. **Khuôn, dụng cụ.** Gắn khuôn vào công đoạn, đếm số lần dùng theo sản lượng, nhắc bảo dưỡng, thay khi gần hết tuổi thọ khai.
6. **Truy xuất tại máy.** Quét mã lô vật tư khi đưa vào máy, để biết lô thành phẩm nào làm từ lô vật tư nào, làm ở máy nào, ai làm.

**Đã làm (275, 276), khác đề xuất:** HRM đã có sẵn đầu nhận sản lượng từ MES (khoá API, Idempotency-Key, mã nguồn từng dòng), nên ERP gửi sang thay vì HRM lấy. HRM tự duyệt, chốt tháng lương; HRM đã chốt thì báo lỗi dòng, điều chỉnh ở HRM. Tổ trưởng xác nhận ở màn văn phòng (cần tài khoản ERP). Chỉ chốt được tháng đã hết. Khuôn khai trên tài sản hoặc công cụ dụng cụ sẵn có; chỉ số tự động ghi vào chỉ số sử dụng nên kế hoạch bảo trì theo chỉ số dùng luôn (giống cách bộ đếm khuôn cập nhật từ xác nhận sản xuất rồi sinh việc bảo trì theo chỉ số). Truy xuất tại máy dựa vào lô công nhân quét ở trạm; truy xuất theo phiếu xuất kho vẫn ở Truy xuất lô. Người nghỉ việc chỉ thôi làm, không xoá (Luật 91/2025 Điều 25 khoản 2 điểm c cho giữ khi luật khác quy định; số dùng cho lương, kế toán).

## Đợt 3. Lấy số liệu thẳng từ máy

1. **Chương trình thu số liệu đặt tại xưởng** đọc bộ đếm và tín hiệu chạy, dừng từ máy theo các chuẩn phổ biến (OPC UA, Modbus TCP, MQTT). Làm cho từng loại máy cụ thể khi có máy thật.
2. **Gửi về ERP số đã gộp** (ví dụ mỗi phút một lần), không gửi từng tín hiệu. Mất mạng thì lưu ở xưởng, có mạng gửi bù.
3. **Tự điền số làm được** từ bộ đếm; công nhân chỉ xác nhận, ghi số hỏng và lý do. Máy dừng thì tự ghi dừng, công nhân chọn lý do.
4. **Làm thử ở một chuyền** có máy kết nối được. Cần biết trước loại máy, có PLC hay bộ đếm không, ai giữ quyền truy cập máy.

**Đã làm (277–279):** bộ thu đọc Modbus TCP, OPC UA (ký và mã hoá mặc định, tin cậy chứng thư do người quản trị duyệt) và MQTT. Số máy đếm của một lượt làm = số bộ đếm cộng dồn lúc kết thúc trừ lúc bắt đầu; bộ đếm tụt xuống xử lý theo cách khai (quay vòng hoặc chỉ cộng phần tăng). Dừng ngắn hơn ngưỡng (mặc định 180 giây) là dừng vặt, tính vào hiệu suất. Mất tín hiệu là trạng thái riêng, không tính là dừng máy. Lập lệnh bảo trì từ lần dừng do người dùng bấm. Bảng xưởng có chỉ tiêu ca theo thời gian có kế hoạch và thời gian chuẩn. Đã thử bằng máy giả và máy chủ OPC UA chạy thật, chưa thử máy, PLC thật.

## Cần quyết

| Câu hỏi | Đề nghị |
|---|---|
| Làm thử ở chuyền nào | Chuyền có nhiều công đoạn, hay dừng máy, đội trưởng sẵn sàng thử |
| Công nhân đăng nhập thế nào | Mã nhân viên + PIN 4 đến 6 số; quét thẻ khi đơn vị đã có thẻ |
| Thiết bị tại xưởng | Máy tính bảng hoặc màn hình cảm ứng có trình duyệt, nên loại chịu bụi, va đập; một TV cho màn hình tổng xưởng |
| Giờ máy, giờ công lấy từ đâu | Từ lúc bấm bắt đầu, kết thúc; tổ trưởng sửa được kèm lý do |
| Đơn giá lương sản phẩm để ở đâu | Ở HRM; ERP chỉ gửi số lượng và giờ. Nếu HRM chưa có bảng đơn giá theo công đoạn thì cần quyết lại |
| Chia số khi nhiều người cùng làm | Theo thời gian mỗi người có mặt ở trạm; đơn vị chọn chia đều thì khai ở tuỳ chọn |
| Thứ tự | 1, 2, 3. Đợt 3 chỉ làm khi đợt 1 đã chạy ổn và có máy kết nối được |

## Chưa làm trong đề xuất này

- Kho có vị trí, xe nâng, quét mã khi cất hàng (WMS) và phân phối, giao hàng (DMS): để sau như kế hoạch.
- Kiểm theo bảng lấy mẫu (AQL), biểu đồ kiểm soát quá trình (SPC).
- Xếp lịch theo phút và điều độ tự động khi máy dừng; đợt 1 chỉ báo để người điều độ xếp lại bằng bảng lịch hiện có.
- Hồ sơ lô điện tử theo chuẩn GMP cho dược phẩm.

## Căn cứ

- Bộ luật Lao động 2019, Điều 96: người sử dụng lao động và người lao động thoả thuận hình thức trả lương theo thời gian, theo sản phẩm hoặc khoán; Nghị định 145/2020/NĐ-CP hướng dẫn. Vì vậy ERP chỉ cung cấp sản lượng, giờ; cách tính lương theo hợp đồng nằm ở HRM.
- Luật Bảo vệ dữ liệu cá nhân số 91/2025/QH15, hiệu lực 01/01/2026, Điều 25 về dữ liệu người lao động: dữ liệu thu qua biện pháp công nghệ trong quản lý nhân sự phải cho người lao động biết rõ; phải lưu, xoá theo thời hạn quy định hoặc thoả thuận. Sản lượng, giờ làm, thời gian có mặt ở trạm là dữ liệu cá nhân: đơn vị cần thông báo cho công nhân mục đích thu và thời hạn lưu trước khi dùng. Nghị định 356/2025/NĐ-CP hướng dẫn chi tiết.
- ISO 22400-2:2014: định nghĩa OEE gồm ba thành phần khả dụng, hiệu suất, chất lượng tính từ thời gian chạy có kế hoạch, thời gian chạy thực tế, giờ chuẩn một sản phẩm, số đã làm và số đạt.

Các đoạn trên đọc từ bài tóm tắt của trang pháp luật và tài liệu giới thiệu, chưa đối chiếu toàn văn Công báo và bản chuẩn ISO có bản quyền. Cần đọc toàn văn Điều 25 Luật 91/2025/QH15 và Nghị định 356/2025/NĐ-CP trước khi làm đợt 2.
