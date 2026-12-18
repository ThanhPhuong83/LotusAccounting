# Đề xuất: Quản lý kho theo việc (WMS)

Ngày 18/12/2026. **Đã duyệt 18/12/2026** theo các đề nghị ở mục Cần quyết. **Đợt 1 đã làm** (migration 307), **đợt 2 đã làm** (migration 308), **đợt 3 đã làm** (migration 309, trừ pallet) — xem mục Kết quả từng đợt.

**Hướng làm:** như Điều hành xưởng — chung hệ thống với ERP (một máy chủ, một cơ sở dữ liệu), thêm giao diện cho máy cầm tay của nhân viên kho tại địa chỉ `/#/kho`. Không dựng hệ thống kho thứ hai có tồn kho riêng: tồn theo kho, vị trí, lô, serial, giá vốn, sổ cái đã nằm trong ERP; tách ra phải đồng bộ hai chiều và dễ lệch số.

**Quản lý kho theo việc** là một phân hệ bật ở Phân hệ sử dụng, mặc định tắt, và **bật cho từng kho**. Kho không bật chạy như hiện nay (lập phiếu ở văn phòng, ghi vị trí trên dòng phiếu).

## Đang có và còn thiếu

| Việc | Hiện nay | Còn thiếu |
|---|---|---|
| Vị trí trong kho | Danh mục vị trí theo kho, sức chứa (chặn hoặc cảnh báo), tồn theo vị trí, phiếu điều chuyển vị trí (148, 151) | Khu trong kho (nhận hàng, cất trữ, soạn lẻ, chờ kiểm, giao hàng, hàng hỏng); thứ tự đi; ô cố định của mặt hàng |
| Mã vạch | Ô mã vạch ở mặt hàng và từng đơn vị tính (140) | In nhãn vị trí, mặt hàng, lô; quét thay gõ |
| Lô, hạn dùng, serial | Lô, hạn dùng, chọn lô hạn sớm trước (FEFO), serial, truy xuất lô (090, 144, 159) | Quét lô / serial tại chỗ khi nhận, cất, soạn |
| Nhận hàng | Hoá đơn mua / phiếu nhập lập ở văn phòng; hàng về trước hoá đơn về sau (117); kiểm tra chất lượng khi nhập (158) | Nhận theo đơn mua bằng máy cầm tay, số thực nhận, chênh lệch so với đơn |
| Cất hàng | Người lập phiếu tự ghi vị trí | Việc cất hàng có gợi ý vị trí, xác nhận bằng quét vị trí |
| Soạn, giao hàng | Hoá đơn bán / phiếu xuất ghi vị trí lấy; đơn bán chọn kho, chia nhiều kho (258) | Việc soạn hàng từ đơn bán, lệnh điều chuyển, lệnh sản xuất; gom theo đợt; đi theo thứ tự vị trí; đóng gói; chứng từ xuất theo số thực soạn |
| Cấp vật tư cho xưởng | Phiếu xuất theo lệnh; trạm xưởng gọi vật tư (andon, 274) | Lời gọi vật tư thành việc soạn hàng ra chuyền |
| Bổ sung ô soạn | Mức tồn theo kho (257) | Mức tối thiểu / tối đa theo ô soạn, tự lập việc chuyển từ khu cất trữ |
| Kiểm kê | Kiểm kê theo vị trí (149), đếm luân phiên ABC, đếm mù (169) | Đếm trên máy cầm tay tại vị trí |
| Năng suất kho | Không có | Số việc, số dòng, thời gian của từng nhân viên; việc chờ, việc trễ |

## Cách làm chung cho cả ba đợt

1. **Việc kho.** Mọi thao tác trong kho bật chế độ này là một *việc*: nhận, cất, soạn, chuyển ô, bổ sung, đếm. Việc có người làm, giờ bắt đầu, giờ xong, số yêu cầu, số đã làm. Việc gom thành *phiếu việc* giao cho một người trong một lượt đi.
2. **Tách ghi sổ và di chuyển trong kho.** Chỉ hai thời điểm làm đổi tồn kho kế toán: nhận hàng xong (nhập) và giao hàng xong (xuất). Cất hàng, chuyển ô, bổ sung chỉ đổi vị trí — chỉ số lượng, không giá trị, không ghi sổ cái, như phiếu điều chuyển vị trí hiện có.
3. **Chứng từ kế toán vẫn là chứng từ hiện có** (hoá đơn mua, phiếu nhập, hoá đơn bán, phiếu xuất, phiếu chuyển kho), do phần mềm điền sẵn từ số thực làm. Mọi kiểm tra hiện có chạy ở máy chủ: kỳ khoá sổ, sức chứa, lô hết hạn, serial, hàng chờ kiểm.
4. **Nhân viên kho đăng nhập máy cầm tay** bằng mã nhân viên và mã PIN (dùng chung danh mục công nhân của Điều hành xưởng), chỉ làm được việc kho của kho mình.
5. **Quét thay gõ.** Mỗi bước quét vị trí, mặt hàng, lô; quét sai thì máy báo ngay. Gõ tay được khi nhãn hỏng, có ghi lại.
6. **Mất mạng vẫn làm được.** Máy lưu tạm, có mạng thì gửi lại; mỗi lần xác nhận có mã riêng nên máy chủ không ghi trùng (như trạm xưởng).

## Đợt 1. Khu, nhãn, máy cầm tay, nhận hàng, cất hàng

1. **Khu trong kho.** Mỗi vị trí thuộc một khu; loại khu: nhận hàng, cất trữ, soạn lẻ, chờ kiểm, giao hàng, hàng hỏng. Vị trí có *thứ tự đi* để xếp đường đi khi soạn.
2. **Ô cố định của mặt hàng** (tuỳ chọn theo mặt hàng × kho), kèm mức tối thiểu / tối đa dùng ở đợt 3 (đã làm).
3. **In nhãn** (PDF cho máy in nhãn): nhãn vị trí, nhãn mặt hàng, nhãn lô (mã hàng, số lô, hạn dùng). Mặt hàng đã có mã GTIN thì nhãn lô theo dạng GS1-128 (mã hàng, số lô, hạn dùng); chưa có thì dùng mã QR nội bộ.
4. **Nhận hàng theo đơn mua.** Máy cầm tay thấy các đơn mua sắp về của kho. Quét mặt hàng, nhập số thực nhận, lô, hạn dùng, serial. Nhận thiếu, thừa so với đơn thì báo; vượt mức cho phép ở tuỳ chọn đối chiếu (154) thì cần người có quyền đồng ý. Xác nhận xong thì phần mềm lập chứng từ nhập theo cách đơn vị đang dùng — hoá đơn mua, hoặc hàng về trước hoá đơn về sau (117) — để kế toán ghi sổ. Hàng phải kiểm vào khu chờ kiểm như hiện nay (158).
5. **Việc cất hàng** tự lập khi nhận xong (và khi kiểm đạt). Phần mềm gợi ý vị trí theo thứ tự quy tắc đơn vị chọn cho kho:
   - ô cố định của mặt hàng;
   - ô đang chứa cùng mặt hàng (cùng lô) còn chỗ;
   - ô trống trong khu cất trữ, theo sức chứa và thứ tự đi.
   Nhân viên quét vị trí để xác nhận; cất vào ô khác gợi ý thì ghi lại. Cất xong hàng mới tính là tồn sẵn sàng ở vị trí đó.
6. **Danh sách việc của kho** ở văn phòng: việc chờ, đang làm, xong; giao việc cho người; huỷ việc khi chứng từ gốc bị huỷ.

### Kết quả đợt 1 (18/12/2026)

- Màn **Thiết lập kho theo việc** (`inventory/wms-setup`): bật cho từng kho, vị trí nhận hàng, thứ tự quy tắc gợi ý; khu và thứ tự đi của vị trí; ô cố định (tối thiểu / tối đa); máy cầm tay (cấp mã máy một lần); nhân viên kho (danh mục công nhân dùng chung); in nhãn PDF (A4 hai cột hoặc cuộn 100×50 mm).
- Màn **Nhận hàng, việc kho** (`inventory/wms-work`): phiếu nhận, chứng từ sinh ra (đã ghi sổ / nháp kèm lý do), in nhãn lô; việc cất (giao người, bỏ việc có lý do); lịch sử cất (huỷ cất, mở lại).
- Máy cầm tay **`/#/kho`**: đăng nhập mã nhân viên + PIN (hoặc thẻ), nhận theo đơn mua (mã vạch, mã vạch đơn vị quy đổi, nhãn GS1 có GTIN / lô / hạn dùng / serial / số lượng, mã QR nội bộ), cất có gợi ý, tra mã; hàng đợi khi mất mạng, `client_id` chống ghi trùng; quét bằng camera điện thoại (BarcodeDetector).
- Nhận xong lập **hoá đơn mua hàng** theo đơn (giá, chiết khấu, thuế suất, vụ việc theo dòng đơn; nhiều lần quét cùng mặt hàng / lô / hạn dùng gộp một dòng; chia lần lượt theo dòng đơn), ghi vị trí nhận hàng, đánh dấu nhận hàng trước hoá đơn sau và ghi sổ ngay. Để nháp kèm lý do khi đơn ngoại tệ, chứng từ thuộc quy trình duyệt hoặc ghi sổ báo lỗi.
- Việc cất sinh từ chứng từ đã ghi sổ (chứng từ nháp ghi sổ sau ở văn phòng cũng sinh việc; bỏ ghi / sửa giảm thì việc chưa làm giảm theo). Hàng phải kiểm: việc "chờ kiểm", chỉ phần kiểm đạt thành việc cất. Xác nhận cất lập phiếu điều chuyển vị trí (chỉ số lượng, không hạch toán), phiếu này khoá sửa / xoá ở màn Điều chuyển vị trí.
- Kiểm thử: WmsTests (gợi ý, chia theo dòng đơn, GS1, GTIN, Code 128, PNG), t378 0 không đạt, ảnh giao diện erp-378.

Khác đề xuất, cần biết:
- Nhận vượt số còn phải nhận (cộng mức cho phép của tuỳ chọn đối chiếu đơn mua, phiếu nhập, hoá đơn) bị **chặn**, máy báo "báo văn phòng sửa đơn mua" — chưa có bước người có quyền đồng ý tại máy.
- Chứng từ nhập luôn là hoá đơn mua (đơn VND đánh dấu hoá đơn về sau); chưa có lựa chọn lập phiếu nhập kho.
- Hàng phải kiểm nằm ở vị trí nhận chờ kết luận, chưa tự chuyển sang khu chờ kiểm.
- Quy tắc "ô cùng mặt hàng" so theo mặt hàng, chưa theo lô (tồn theo vị trí hiện chỉ theo số lượng, không theo lô).
- Gõ tay thay quét được (ô quét nhận cả mã gõ) nhưng chưa ghi riêng là gõ tay. Hàng chưa cất vẫn tính là tồn ở vị trí nhận (chưa có khái niệm "tồn sẵn sàng").

## Đợt 2. Soạn hàng, đóng gói, giao hàng, cấp vật tư ra chuyền

1. **Việc soạn hàng** lập từ: đơn bán (theo ngày giao), lệnh điều chuyển kho / nhà máy, lệnh sản xuất (vật tư theo định mức), lời gọi vật tư ở trạm xưởng.
2. **Chọn vị trí lấy:** hàng có hạn dùng lấy hạn sớm trước; hàng theo lô lấy lô nhập trước; ô soạn lẻ trước khu cất trữ; giảm số ô phải đi. Khách hoặc đơn yêu cầu lô cụ thể thì theo yêu cầu.
3. **Gom theo đợt:** gom nhiều đơn cùng tuyến xe, cùng giờ giao vào một lượt soạn; xếp đường đi theo thứ tự vị trí.
4. **Quét xác nhận** vị trí, mặt hàng, lô từng dòng. Thiếu hàng tại vị trí thì báo thiếu; phần mềm tìm vị trí khác hoặc để giao thiếu.
5. **Đóng gói:** chia hàng đã soạn vào thùng, in nhãn thùng và phiếu đóng gói.
6. **Giao hàng:** xác nhận giao thì phần mềm lập chứng từ xuất theo số thực soạn (hoá đơn bán, phiếu xuất cho sản xuất, phiếu chuyển kho). Hoá đơn điện tử vẫn phát hành theo quy trình hiện có; giao thiếu so với đơn thì đơn bán còn lại phần chưa giao.
7. **Cấp vật tư ra chuyền:** vật tư soạn cho lệnh sản xuất chuyển đến khu cạnh chuyền; trạm xưởng thấy vật tư đã đến.

### Kết quả đợt 2 (18/12/2026)

- Thiết lập kho thêm **vị trí chờ giao** (khu giao hàng), **vị trí cấp ra chuyền** (để trống thì dùng vị trí chờ giao) và **chứng từ khi giao đơn bán**: hoá đơn bán (nháp) hoặc phiếu giao hàng (phiếu xuất Nợ 157, ghi sổ ngay). Đổi vị trí khi còn phiếu soạn mở bị chặn; tắt kho theo việc khi còn phiếu soạn mở bị chặn.
- Màn **Soạn hàng, giao hàng** (`inventory/wms-pick`): thẻ Cần soạn (đơn bán theo ngày giao — đơn cần duyệt chưa duyệt thì chưa soạn được; lệnh điều chuyển giữa nhà máy; lệnh sản xuất theo định mức; lời gọi vật tư của trạm xưởng), lập phiếu soạn (số soạn từng dòng, lô khách yêu cầu); thẻ Phiếu soạn (chi tiết, giao người, xác nhận giao, mở chứng từ, phiếu đóng gói, nhãn thùng, huỷ, mở lại khi chứng từ đã bị xoá, huỷ từng việc đã lấy / báo thiếu); thẻ Đợt soạn (gom nhiều phiếu, giao người).
- Gợi ý lấy: chia theo lô trước (hạn dùng sớm trước, rồi nhập trước; đơn bán bỏ lô hết hạn; lô đang thu hồi không bán, không cấp sản xuất), rồi theo ô (khu soạn lẻ trước khu cất trữ, ô một mình đủ số trước, theo thứ tự đi), trừ phần đã giữ cho việc khác. Không tìm được ô thì thành việc "chưa rõ vị trí".
- Máy cầm tay: Soạn hàng (đợt, phiếu), đi theo thứ tự vị trí: quét vị trí → quét hàng → số lượng / lô / serial → Lấy (lấy một phần thì phần còn lại thành việc mới); Báo thiếu → tìm ô khác, không có thì ghi giao thiếu; Để sau. Mỗi lần lấy lập phiếu điều chuyển vị trí về vị trí chờ giao (khoá ở màn Điều chuyển vị trí). Đóng thùng: thùng mới, quét hàng vào thùng (không quá số đã lấy), bỏ thùng; xác nhận giao.
- **Xác nhận giao** (máy hoặc văn phòng) lập chứng từ theo số thực lấy, xuất từ vị trí chờ giao, lô theo dòng đơn: đơn bán — hoá đơn bán nháp (giá, chiết khấu, thuế suất, vụ việc, ngoại tệ theo đơn) hoặc phiếu giao hàng ghi sổ; lệnh sản xuất — phiếu xuất kho Nợ 621 gắn lệnh, ghi sổ; điều chuyển — phiếu chuyển sang kho hàng đi đường, ghi sổ và ghi vào lệnh điều chuyển. Người không có quyền ghi sổ hoặc chứng từ thuộc quy trình duyệt thì để nháp kèm lý do. Giao thiếu: đơn / lệnh còn phần chưa giao để soạn tiếp. Lời gọi vật tư của trạm: nhận khi lập phiếu, xong khi giao. Đợt soạn xong khi mọi phiếu đã giao hoặc huỷ.
- In: phiếu đóng gói (PDF, theo thùng), nhãn thùng có mã QR (A4 hoặc cuộn nhãn).
- Kiểm thử: WmsTests (chọn ô, chọn lô theo hạn dùng), t379 0 không đạt, ảnh giao diện erp-379 (văn phòng + máy cầm tay).

Khác đề xuất, cần biết:
- Tồn theo vị trí chưa theo lô: lô gợi ý tính theo tồn lô của cả kho, ô gợi ý theo mặt hàng; nhân viên quét lô thực lấy, phần mềm kiểm lô còn đủ trong kho.
- Đơn bán chế độ hoá đơn: hoá đơn để **nháp** cho văn phòng kiểm và ghi sổ / phát hành hoá đơn điện tử như hiện nay; số lượng giữ cho đơn tính cả hoá đơn nháp này.
- Chứng từ giao từ máy cầm tay lập dưới tên người tạo máy (như nhận hàng đợt 1) và được ghi sổ nếu không vướng quy trình duyệt.
- Chưa ghi cân nặng thùng; chưa gom tuyến xe tự động (đợt soạn do văn phòng chọn phiếu); trạm xưởng thấy lời gọi đã xong, chưa thấy chi tiết vật tư đã đến.

## Đợt 3. Bổ sung ô soạn, đếm trên máy cầm tay, năng suất

1. **Bổ sung ô soạn:** tồn ở ô soạn dưới mức tối thiểu thì tự lập việc chuyển từ khu cất trữ lên tới mức tối đa; soạn thiếu cũng lập việc bổ sung ngay.
2. **Đếm trên máy cầm tay:** biên bản kiểm kê theo vị trí và đếm luân phiên hiện có đưa xuống máy; nhân viên quét vị trí, đếm mù, quét lô. Xử lý chênh lệch vẫn ở văn phòng như hiện nay.
3. **Năng suất và điều hành kho:** số việc, số dòng, số lượng, thời gian của từng nhân viên theo ngày; việc chờ, việc trễ theo khu; màn hình tổng kho cho TV.
4. **Pallet, thùng có mã riêng** (đơn vị chứa hàng): nhận, cất, chuyển cả pallet bằng một lần quét — chỉ làm khi đơn vị cần.

### Kết quả đợt 3 (18/12/2026)

- Migration 309: `wms_replenishments` (việc bổ sung: ô lấy, ô đích, số, lý do dưới tối thiểu / soạn báo thiếu, trạng thái, người, lô, phiếu điều chuyển vị trí), `wms_count_scans` (lần quét đếm: vị trí, mặt hàng, lô, serial, số, người, máy), `wms_count_bins` (vị trí đã đếm xong của biên bản).
- **Bổ sung ô soạn:** ô cố định khai cả tối thiểu và tối đa. Tồn dự kiến = tồn ở ô − phần đang chờ soạn ở ô + việc bổ sung đang mở tới ô; dưới tối thiểu thì lập việc tới tối đa, lấy ở ô khu Cất trữ hoặc chưa gắn khu còn hàng (trừ phần đã giữ cho việc soạn, việc bổ sung khác) — ô một mình đủ số trước, rồi theo thứ tự đi; mỗi ô một việc. Kiểm tra sau mỗi lần lấy ở ô cố định, khi máy / văn phòng xem danh sách, khi xem bảng điều hành, nút Tính bổ sung. Soạn báo thiếu ở ô cố định: lập việc gấp ngay, coi số báo thiếu là không còn ở ô. Việc soạn mới không lấy phần hàng đã giữ cho việc bổ sung.
- Máy cầm tay: Bổ sung ô soạn — quét ô lấy (lấy ô khác ở khu cất trữ được), quét hàng, số (lô với hàng theo dõi lô), quét ô đích → phiếu điều chuyển vị trí (khoá ở màn Điều chuyển vị trí); chuyển một phần thì phần còn lại thành việc mới; Báo thiếu → tìm ô khác cho đúng số còn thiếu, ô vừa báo thiếu không gợi ý lại cho mặt hàng tới khi có hàng chuyển vào / ra ô hoặc ô được đếm lại.
- Văn phòng (Nhận hàng, việc kho › Bổ sung ô soạn): việc theo trạng thái, giao người, bỏ việc, huỷ đã chuyển; tình trạng ô cố định (tồn, chờ soạn, đang bổ sung, dự kiến, còn ở khu cất trữ).
- **Đếm trên máy:** biên bản kiểm kê theo vị trí và đếm luân phiên theo vị trí đang kiểm của kho hiện trên máy. Vị trí theo thứ tự đi (kiểm kê toàn kho thêm mọi vị trí của kho, đếm luân phiên chỉ vị trí có mặt hàng của biên bản). Đếm mù (máy không hiện số sổ sách); hàng lô phải ghi lô, hàng serial quét từng serial, không trùng trong biên bản; đếm luân phiên chỉ nhận mặt hàng của biên bản. Số thực tế của dòng (mặt hàng × vị trí) = tổng các lần quét; mặt hàng chưa có dòng thì thêm dòng với số sổ sách lúc quét. Xong ô: dòng sổ sách của ô chưa có số thì ghi 0; ô đã xong không quét thêm. Văn phòng (thẻ Đếm trên máy): tiến độ, chi tiết lần quét, Đếm lại ô. Xử lý chênh lệch, kết thúc biên bản vẫn ở màn Kiểm kê kho.
- **Năng suất, điều hành:** màn Điều hành kho, năng suất (`inventory/wms-board`): ô số liệu việc đang chờ, việc chờ theo khu, việc trễ (chờ quá số giờ, quá ngày giao), nhân viên đang trên máy, tự làm mới 30 giây, toàn màn hình cho TV; năng suất theo ngày × nhân viên (dòng nhận, việc cất, việc soạn / số lượng, báo thiếu, dòng đóng thùng, bổ sung, lần quét đếm, giờ đầu / cuối, phút làm, thao tác mỗi giờ).

Khác đề xuất, chưa làm:
- **Pallet / thùng có mã riêng: chưa làm** (chỉ làm khi đơn vị cần).
- Vị trí vẫn theo mặt hàng, không theo lô: lô ghi trên việc bổ sung và lần quét đếm để tra cứu; dòng biên bản vẫn mặt hàng × vị trí.
- Dòng hàng chưa xếp vị trí của biên bản nhập ở văn phòng. Lần quét ghi đè số thực tế bằng tổng lần quét (văn phòng sửa tay vẫn được). Phiếu ghi sau ngày kiểm kê không cập nhật biên bản (như hiện nay).
- Phút làm tính từ thao tác đầu đến cuối trong ngày, gồm cả lúc nghỉ; không thay chấm công.

## Cần quyết

| Câu hỏi | Đề nghị |
|---|---|
| Bật theo đơn vị hay theo kho | Theo kho; kho không bật chạy như hiện nay |
| Thiết bị | Máy kiểm kho cầm tay Android có đầu quét (quét như gõ bàn phím); điện thoại dùng camera quét được nhưng chậm hơn, dùng cho kho nhỏ |
| Nhân viên kho đăng nhập thế nào | Mã nhân viên + PIN, dùng chung danh mục công nhân của Điều hành xưởng |
| Khi nào ghi sổ nhập | Khi nhận hàng xong (hàng đã về kho của đơn vị); cất hàng chỉ đổi vị trí |
| Khi nào ghi sổ xuất | Khi xác nhận giao; chứng từ điền theo số thực soạn, người có quyền ghi sổ / phát hành hoá đơn như hiện nay |
| Gợi ý vị trí cất | Thứ tự: ô cố định → ô cùng mặt hàng còn chỗ → ô trống trong khu; đơn vị đổi thứ tự theo kho |
| In nhãn | PDF qua trình duyệt trước; lệnh in trực tiếp cho máy in nhãn để sau |
| Làm thử ở kho nào | Một kho có nhiều vị trí, xuất nhập hằng ngày; chạy song song cách cũ một đến hai tuần |
| Thứ tự | 1, 2, 3. Pallet / thùng có mã riêng chỉ làm khi đơn vị cần |

## Chưa làm trong đề xuất này

- Phân phối, nhà phân phối, nhân viên bán hàng đi tuyến (DMS): làm sau WMS.
- Kho lạnh theo dõi nhiệt độ, cảm biến; băng tải, kho tự động, robot; thẻ RFID.
- Hàng nhập giao thẳng không qua cất trữ (cross-dock); lịch hẹn xe tại cửa nhận / giao.
- Tính phí lưu kho cho khách gửi hàng (kho cho thuê).

## Căn cứ

- Luật Kế toán 2015, Điều 40: kiểm kê tài sản cuối kỳ kế toán năm; đếm trên máy cầm tay chỉ là cách đếm, biên bản và xử lý chênh lệch giữ như hiện nay.
- Nghị định 123/2020/NĐ-CP (sửa đổi bởi Nghị định 70/2025/NĐ-CP), Điều 9: thời điểm lập hoá đơn bán hàng hoá là thời điểm chuyển giao quyền sở hữu hoặc quyền sử dụng hàng hoá — vì vậy hoá đơn bán lập khi xác nhận giao, theo số thực giao.
- Chứng từ nhập, xuất kho: doanh nghiệp tự thiết kế theo nội dung bắt buộc của Luật Kế toán (Điều 16); phiếu do phần mềm lập giữ các mẫu in hiện có.
- Luật Bảo vệ dữ liệu cá nhân số 91/2025/QH15, Điều 25: số việc, thời gian làm của từng nhân viên kho là dữ liệu người lao động — đơn vị thông báo mục đích và thời hạn lưu trước khi dùng báo cáo năng suất (như Điều hành xưởng).
- Mã GTIN, GS1-128: chỉ in mã GTIN mà doanh nghiệp đã được cấp; mã vị trí, mã lô, mã thùng nội bộ không phải đăng ký. Cần đối chiếu văn bản hiện hành về mã số, mã vạch trước khi làm phần nhãn.

Cách chia việc (nhận, cất, soạn, bổ sung, đếm), gợi ý vị trí theo quy tắc, gom đợt, tách ghi sổ khỏi di chuyển trong kho là cách làm phổ biến của các hệ thống quản lý kho trong ERP lớn; chi tiết ở đây chọn theo cái đã có trong phần mềm.
