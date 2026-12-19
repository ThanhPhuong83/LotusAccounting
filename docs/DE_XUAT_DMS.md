# Đề xuất: Quản lý bán hàng hiện trường và phân phối (DMS)

Ngày 18/12/2026. **Đã duyệt 18/12/2026 theo các đề nghị ở mục Cần quyết. Đợt 1 đã làm (migration 310); đợt 2 đã làm: giám sát, chỉ số, khảo sát, hàng trả lại (migration 311); trưng bày, khuyến mại / bảng giá theo kênh (migration 312); đợt 3 phần bán trên xe (migration 313) và nhà phân phối (migration 314)** — xem mục Kết quả đợt 1, 2, 3.

**DMS là gì ở đây:** nhân viên bán hàng đi tuyến tới điểm bán (cửa hàng tạp hoá, đại lý, siêu thị nhỏ), ghé thăm theo lịch, chụp ảnh, kiểm hàng trên kệ, đặt hàng và thu tiền ngay trên điện thoại; giám sát theo dõi tuyến, viếng thăm, chỉ tiêu; đơn vị theo dõi bán qua nhà phân phối (tồn và bán ra của nhà phân phối), trưng bày, khuyến mại tại điểm bán.

**Hướng làm:** như Điều hành xưởng và Quản lý kho theo việc — chung hệ thống với ERP (một máy chủ, một cơ sở dữ liệu), thêm giao diện điện thoại cho nhân viên bán hàng tại địa chỉ `/#/ban`. Không dựng hệ thống DMS thứ hai: khách hàng, bảng giá, khuyến mại, hạn mức nợ, đơn bán, tồn kho, hoá đơn điện tử, công nợ, hoa hồng, chỉ tiêu đã nằm trong ERP; tách ra phải đồng bộ hai chiều và dễ lệch số.

**Bán hàng hiện trường** là một phân hệ bật ở Phân hệ sử dụng, mặc định tắt. Đơn vị không bật chạy như hiện nay (đơn bán lập ở văn phòng).

## Đang có và còn thiếu

| Việc | Hiện nay | Còn thiếu |
|---|---|---|
| Điểm bán | Danh mục khách hàng, nhóm khách, người liên hệ, hồ sơ khách hàng 360°, phân hạng (CRM 224–231) | Loại điểm bán, kênh, khu vực, toạ độ, ảnh mặt tiền, giờ mở cửa; nhân viên đề xuất điểm bán mới, giám sát duyệt |
| Nhân viên bán hàng | Nhân viên là đối tượng (`is_employee`), nhân viên bán hàng trên đơn / hoá đơn (027), nhóm bán hàng CRM, chỉ tiêu doanh số (230), hoa hồng (145) | Vùng, khu vực, giám sát; tuyến của từng nhân viên |
| Tuyến, viếng thăm | Lịch chăm sóc, quy tắc chăm sóc tự động (CRM) | Tuyến và lịch ghé theo thứ trong tuần, tần suất; ghé thăm có vào / ra điểm (vị trí, giờ), ảnh, lý do không đặt hàng |
| Giá, khuyến mại | Bảng giá theo khách hoặc mọi khách (009), tính giá bán; khuyến mại theo nhóm khách, mặt hàng, nhóm hàng: chiết khấu %, giảm tiền, tặng hàng (091, 094); chiết khấu thương mại theo doanh số | Áp theo kênh, khu vực, loại điểm bán; ngân sách chương trình; số thông báo khuyến mại; mặt hàng không được khuyến mại |
| Đặt hàng | Báo giá, đơn đặt hàng, quy trình duyệt, khả năng đáp ứng, tự chia kho (258), hạn mức nợ (024, 038) | Đặt hàng trên điện thoại tại điểm bán, mất mạng vẫn đặt được |
| Giao hàng | Phiếu giao hàng (157), soạn và giao theo ngày giao (WMS 308), phiếu xuất kho kiêm vận chuyển nội bộ điện tử (176) | Bán ngay trên xe và quyết toán xe cuối ngày; xác nhận giao tại điểm bán |
| Thu tiền | Thu nợ khách hàng, tuổi nợ, đề nghị thu | Nhân viên thu tại điểm bán, nộp tiền cho thủ quỹ |
| Trưng bày, khảo sát | Không có | Chương trình trưng bày (đăng ký điểm bán, ảnh định kỳ, chấm đạt, thưởng); phiếu khảo sát; hàng đối thủ |
| Nhà phân phối | Nhà phân phối là khách hàng (bán sơ cấp có hoá đơn) | Đơn của điểm bán giao cho nhà phân phối; tồn và bán ra của nhà phân phối; gợi ý đơn nhập; quyết toán hỗ trợ khuyến mại |
| Báo cáo | Doanh số phân tích, chỉ tiêu và dự báo, hiệu quả bán hàng, lãi lỗ theo kênh / khu vực (mã thống kê 102) | Số điểm ghé / đơn thành công, độ phủ (điểm có mua / tổng điểm), mặt hàng mỗi đơn, đúng tuyến, thời gian tại điểm; bản đồ |
| Phạm vi dữ liệu | Theo kho, mã thống kê, vụ việc (164); CRM theo người phụ trách | Theo khu vực, tuyến, nhà phân phối |

## Hai cách phân phối

- **A. Bán thẳng tới điểm bán:** nhân viên của đơn vị đặt hàng, đơn vị giao từ kho của mình (hoặc chi nhánh), lập hoá đơn cho điểm bán. Mọi thứ đi vào sổ sách của đơn vị như đơn bán hiện nay.
- **B. Qua nhà phân phối độc lập:** đơn vị bán cho nhà phân phối (bán sơ cấp, hoá đơn của đơn vị). Nhân viên bán hàng (của đơn vị hoặc của nhà phân phối) đặt hàng tại điểm bán; nhà phân phối giao và lập hoá đơn của chính nhà phân phối (bán thứ cấp). Tồn và bán ra của nhà phân phối không thuộc sổ sách của đơn vị — phần mềm chỉ theo dõi số lượng để điều hành, không hạch toán.

Đợt 1–2 dùng chung cho cả hai cách; phần riêng của nhà phân phối ở đợt 3.

## Cách làm chung

1. **Chứng từ vẫn là chứng từ hiện có.** Đơn đặt trên điện thoại là đơn đặt hàng bán hiện có (quy trình duyệt, khả năng đáp ứng, chia kho, soạn hàng, hoá đơn điện tử như hiện nay). Tiền thu tại điểm bán là phiếu thu nháp chờ thủ quỹ xác nhận khi nhân viên nộp tiền. Mọi kiểm tra chạy ở máy chủ: kỳ khoá sổ, hạn mức nợ, giá, khuyến mại, tồn khả dụng.
2. **Nhân viên không sửa giá.** Giá theo bảng giá, khuyến mại tự áp theo chương trình; muốn giá khác thì đề nghị, văn phòng duyệt (như quy trình duyệt hiện có).
3. **Điện thoại của nhân viên, tài khoản của nhân viên.** Mỗi nhân viên một tài khoản người dùng ERP vai trò Nhân viên bán hàng, chỉ thấy điểm bán, đơn, công nợ trong tuyến của mình.
4. **Vị trí chỉ lấy lúc thao tác.** Lấy toạ độ khi vào điểm, ra điểm, đặt hàng, thu tiền, chụp ảnh — không theo dõi liên tục, không lấy ngoài giờ làm (xem mục Quy định).
5. **Mất mạng vẫn làm được.** Điện thoại giữ danh sách điểm bán, giá, khuyến mại, công nợ của tuyến hôm nay; thao tác lưu tạm, có mạng thì gửi; mỗi thao tác có mã riêng nên máy chủ không ghi trùng (như trạm xưởng, máy cầm tay kho). Đơn đặt lúc mất mạng được kiểm lại hạn mức nợ, tồn khi gửi lên; không đạt thì về chờ duyệt kèm lý do.
6. **Ảnh** nén trên điện thoại, lưu như tệp đính kèm hiện có, có thời hạn lưu do đơn vị đặt.

## Đợt 1. Điểm bán, tuyến, ghé thăm, đặt hàng, thu tiền trên điện thoại

1. **Khu vực bán hàng** dạng cây (miền → vùng → khu vực), mỗi cấp có người phụ trách (giám sát). Gắn với mã thống kê kênh / khu vực đang có để báo cáo lãi lỗ theo khu vực dùng tiếp.
2. **Điểm bán** = khách hàng có thêm: loại điểm bán (đơn vị tự khai: tạp hoá, đại lý cấp 2, siêu thị mini, quán ăn…), kênh, khu vực, toạ độ, ảnh mặt tiền, giờ mở cửa, nhà phân phối phụ trách (đợt 3), trạng thái. Nhân viên tạo điểm bán mới trên điện thoại (tên, chủ, điện thoại, địa chỉ, toạ độ, ảnh) → giám sát duyệt mới thành khách hàng; trùng số điện thoại / mã số thuế / toạ độ gần thì báo.
3. **Tuyến:** mỗi tuyến một nhân viên, danh sách điểm bán, thứ trong tuần, tần suất (mỗi tuần, tuần lẻ / tuần chẵn, mỗi tháng tuần thứ mấy), thứ tự ghé. Đổi nhân viên của tuyến giữ lịch sử.
4. **Điện thoại — Hôm nay:** danh sách điểm phải ghé theo thứ tự, điểm đã ghé / chưa ghé, doanh số hôm nay; ghé ngoài tuyến được, có đánh dấu. Nút Chỉ đường mở ứng dụng bản đồ trên điện thoại.
5. **Vào điểm:** lấy vị trí, so với toạ độ điểm bán; xa hơn khoảng cách cho phép thì cảnh báo và ghi lại (hoặc chặn — tuỳ chọn). Điểm chưa có toạ độ: lần vào đầu tiên ghi toạ độ; đổi toạ độ sau đó cần giám sát duyệt.
6. **Trong điểm:** xem công nợ, đơn gần đây, hàng hay mua; chụp ảnh; kiểm hàng trên kệ (số còn của từng mặt hàng — dùng gợi ý số đặt); đặt hàng (giá, khuyến mại tự áp, hàng tặng, tổng tiền, ngày giao); thu tiền nợ; không đặt hàng thì chọn lý do (danh mục do đơn vị khai); ghi chú.
7. **Ra điểm:** lấy vị trí, giờ; thời gian ở điểm tính từ vào đến ra.
8. **Văn phòng:** màn Thiết lập bán hàng hiện trường (khu vực, loại điểm bán, tuyến, lý do không đặt hàng, tuỳ chọn khoảng cách / ảnh bắt buộc / giờ làm); màn Điểm bán (danh sách, duyệt điểm mới, đổi toạ độ); màn Ghé thăm và đơn hiện trường (theo ngày, nhân viên, tuyến: ghé, ảnh, đơn, tiền thu chờ nộp).

## Đợt 2. Giám sát, chỉ số, trưng bày, khảo sát, khuyến mại theo kênh

1. **Giám sát:** bản đồ các lần ghé trong ngày của từng nhân viên (điểm đã ghé, chưa ghé, ngoài tuyến, ngoài vị trí); đi kèm tuyến (giám sát ghé cùng, chấm điểm).
2. **Chỉ số theo nhân viên / tuyến / khu vực / ngày:** điểm phải ghé, đã ghé, đúng tuyến, đơn thành công, doanh số, mặt hàng mỗi đơn, độ phủ (điểm có mua trong kỳ / tổng điểm), điểm mua mới, giờ vào điểm đầu / ra điểm cuối, thời gian tại điểm. So với chỉ tiêu doanh số đang có (thêm chỉ tiêu số điểm có mua, độ phủ mặt hàng trọng điểm).
3. **Chương trình trưng bày:** mức trưng bày (số mặt kệ, vị trí, hàng bắt buộc), đăng ký điểm bán tham gia, ảnh định kỳ khi ghé, giám sát chấm đạt / không đạt, tính thưởng theo kỳ. Cách trả thưởng và chứng từ: xem mục Cần quyết.
4. **Khảo sát:** mẫu câu hỏi (chọn, số, chữ, ảnh) gán cho loại điểm bán / khu vực; giá và khuyến mại của hàng đối thủ.
5. **Khuyến mại, bảng giá theo kênh, khu vực, loại điểm bán;** ngân sách chương trình (số tiền / số hàng tặng còn lại — hết thì dừng áp); số và ngày thông báo khuyến mại; mặt hàng không được khuyến mại (chặn khi khai chương trình).
6. **Hàng trả lại tại điểm bán:** nhân viên ghi đề nghị trả (mặt hàng, số lượng, lô, lý do, ảnh) → văn phòng lập phiếu hàng bán bị trả lại như hiện nay.

## Đợt 3. Nhà phân phối, bán trên xe

1. **Nhà phân phối:** khách hàng đánh dấu nhà phân phối, khu vực phụ trách; người của nhà phân phối đăng nhập ERP với vai trò Nhà phân phối, chỉ thấy dữ liệu của nhà phân phối mình.
2. **Đơn của điểm bán thuộc nhà phân phối** chuyển cho nhà phân phối xác nhận, giao, ghi đã giao (số thực giao); hoá đơn do nhà phân phối lập bằng phần mềm của họ — phần mềm chỉ ghi số hoá đơn nếu nhà phân phối nhập.
3. **Tồn nhà phân phối** (theo dõi số lượng, không hạch toán) = nhận hàng (từ hoá đơn bán của đơn vị cho nhà phân phối, nhà phân phối xác nhận đã nhận) − bán ra cho điểm bán ± kiểm kê của nhà phân phối. Gợi ý đơn đặt hàng của nhà phân phối theo số bán bình quân ngày và số ngày tồn an toàn.
4. **Quyết toán hỗ trợ với nhà phân phối:** khuyến mại, trưng bày nhà phân phối đã trả cho điểm bán theo chương trình của đơn vị → bảng đối chiếu theo kỳ → đơn vị trả lại cho nhà phân phối. Chứng từ, thuế: xem mục Cần quyết.
5. **Bán trên xe:** xuất kho lên xe bằng phiếu xuất kho kiêm vận chuyển nội bộ (đã có, 176); xe là một kho; nhân viên bán ngay tại điểm bán từ hàng trên xe, lập hoá đơn bán (hoá đơn điện tử có mã / từ máy tính tiền như đơn vị đang dùng), thu tiền; cuối ngày quyết toán xe: hàng còn trên xe, hàng trả, tiền thu, chênh lệch → nhập lại kho.

## Quy định liên quan

- **Khuyến mại:** Luật Thương mại 2005; Nghị định 81/2018/NĐ-CP, sửa đổi bởi Nghị định 128/2024/NĐ-CP và Nghị định 239/2026/NĐ-CP (ngày 26/6/2026). Theo các bản tóm tắt đã đọc, Nghị định 239/2026 bỏ hạn mức giá trị dùng để khuyến mại và mức giảm giá tối đa 50%, bỏ giới hạn thời gian khuyến mại giảm giá, sửa danh mục hàng không được khuyến mại / dùng để khuyến mại (rượu, thuốc lá, sữa thay thế sữa mẹ, thuốc kê đơn…) và thủ tục thông báo. Phần mềm hiện không chặn theo hạn mức nên không phải sửa; thông báo với Sở Công Thương làm ngoài phần mềm, phần mềm chỉ ghi số và ngày thông báo. **Khi làm đợt 2 sẽ đối chiếu toàn văn Nghị định 239/2026** (danh mục hàng không được khuyến mại, Điều 17 thông báo).
- **Hoá đơn hàng khuyến mại:** Nghị định 123/2020/NĐ-CP sửa đổi bởi Nghị định 70/2025/NĐ-CP; giá tính thuế GTGT của hàng khuyến mại theo pháp luật thương mại bằng 0 (Nghị định 181/2025/NĐ-CP hướng dẫn Luật Thuế GTGT 2024). Phần mềm đang ghi hàng tặng là dòng giá 0 trên đơn / hoá đơn; khuyến mại không kèm điều kiện mua lập phiếu xuất Nợ 641 — dùng tiếp.
- **Bán lưu động:** hàng chở đi bán dùng phiếu xuất kho kiêm vận chuyển nội bộ điện tử (đã có, 176); hoá đơn lập tại thời điểm giao hàng cho người mua.
- **Dữ liệu cá nhân:** Luật Bảo vệ dữ liệu cá nhân số 91/2025/QH15 (hiệu lực 01/01/2026) — Điều 25 dữ liệu người lao động, Điều 31 dữ liệu vị trí; Nghị định 356/2025/NĐ-CP. Vì vậy: chỉ lấy vị trí khi nhân viên thao tác trong giờ làm, ghi rõ mục đích trong nội quy / hợp đồng lao động (việc của đơn vị), thời hạn lưu vị trí và ảnh do đơn vị đặt; tên, số điện thoại chủ điểm bán là dữ liệu cá nhân — chỉ người trong tuyến / khu vực được xem. **Khi làm đợt 1 sẽ đối chiếu toàn văn Điều 25, 31 và Nghị định 356/2025** để chốt nội dung thông báo trên điện thoại.

Cách chia tuyến, lịch ghé theo tần suất, đặt hàng trước – giao sau, bán trên xe và quyết toán xe, khuyến mại thương mại và quyết toán với nhà phân phối là cách làm phổ biến của các ERP lớn và phần mềm phân phối trong nước; chi tiết ở đây chọn theo cái đã có trong phần mềm.

## Cần quyết

| Câu hỏi | Đề nghị |
|---|---|
| Cách phân phối | Làm cả hai; đợt 1–2 dùng chung (bán thẳng chạy được ngay), nhà phân phối ở đợt 3 |
| Nhân viên đăng nhập thế nào | Tài khoản người dùng ERP riêng (điện thoại cá nhân, mang ra ngoài), vai trò Nhân viên bán hàng; không dùng mã + PIN như máy dùng chung ở kho |
| Lấy vị trí | Chỉ lúc thao tác (vào / ra điểm, đặt hàng, thu tiền, ảnh), trong giờ làm; không theo dõi liên tục |
| Ghé xa điểm bán | Khoảng cách cho phép mặc định 200 m, đơn vị đổi được; quá thì cảnh báo và ghi lại, đơn vị chọn chặn nếu muốn |
| Đơn từ điện thoại | Theo quy trình duyệt đơn bán hiện có: đạt hạn mức nợ, đúng giá thì thành đơn đã duyệt; không đạt thì chờ duyệt kèm lý do |
| Sửa giá, bỏ khuyến mại trên điện thoại | Không cho; đề nghị giá khác thì văn phòng duyệt |
| Tiền thu tại điểm bán | Phiếu thu nháp theo nhân viên; thủ quỹ xác nhận khi nộp tiền mới ghi sổ; báo tiền nhân viên đang giữ |
| Điểm bán mới | Nhân viên đề xuất, giám sát duyệt mới thành khách hàng |
| Trả thưởng trưng bày cho điểm bán | Mặc định trừ vào hoá đơn bán kế tiếp (chiết khấu thương mại / giảm giá trên hoá đơn) hoặc tặng hàng — có hoá đơn của đơn vị, không cần chứng từ của điểm bán. Trả tiền mặt cho điểm bán (cần chứng từ của hộ kinh doanh, có thể phải khấu trừ thuế) **cần kế toán của đơn vị xác nhận** trước khi làm |
| Quyết toán hỗ trợ với nhà phân phối | Mặc định giảm trừ trên hoá đơn bán sơ cấp kế tiếp; cách khác (nhà phân phối lập hoá đơn dịch vụ, trả tiền) **cần kế toán xác nhận** ở đợt 3 |
| Tồn nhà phân phối | Theo dõi số lượng ngoài sổ sách, nhà phân phối tự nhập / xác nhận; không đồng bộ phần mềm kế toán của nhà phân phối ở đợt này |
| Bản đồ | Đợt 1: nút Chỉ đường mở ứng dụng bản đồ của điện thoại (không cần khoá). Đợt 2: bản đồ giám sát dùng nền bản đồ mở, địa chỉ máy chủ bản đồ đặt trong cấu hình |
| Làm thử | Một khu vực, 3–5 nhân viên, chạy song song cách cũ hai tuần |
| Thứ tự | 1, 2, 3 |

## Kết quả đợt 1 (migration 310)

- Phân hệ "Bán hàng hiện trường (DMS)" (cần Đơn hàng), có trong gói Thương mại và Nhà máy. Quyền: `dms.field` (điện thoại), `dms.view` (xem; duyệt ở khu vực mình phụ trách và khu vực con), `dms.manage` (thiết lập, mọi khu vực).
- Màn văn phòng: Thiết lập bán hàng hiện trường (tuỳ chọn, khu vực, tuyến và lịch ghé, loại điểm bán, lý do không đặt hàng), Điểm bán (danh sách, thêm từ khách hàng, duyệt đề xuất có cảnh báo trùng), Ghé thăm, đơn hiện trường (lần ghé, chi tiết có ảnh, tiền thu chờ nộp → thủ quỹ ghi sổ phiếu thu).
- Điện thoại `/#/ban`: đăng nhập tài khoản ERP; Hôm nay (lịch theo thứ / tần suất, đã ghé, doanh số), Điểm bán của các tuyến, chi tiết (công nợ, quá hạn, hay mua 90 ngày, đơn gần đây, lần ghé trước), Chỉ đường, vào điểm, ảnh, hàng trên kệ, đặt hàng (tính đơn ở máy chủ: bảng giá riêng → giá chung → giá bán mặt hàng, khuyến mại, hàng tặng giá 0), thu tiền, đề nghị đổi vị trí, ra điểm (lý do khi không đặt), đề xuất điểm mới, lịch sử và tiền đang giữ. Mất mạng: thao tác xếp hàng đợi trên điện thoại, gửi bù đúng thứ tự, máy chủ bỏ qua thao tác đã nhận (mã thao tác).
- Đơn đặt tại điểm: lưu như đơn bán ở văn phòng (đang mở) qua kiểm tra hạn mức nợ; bị chặn thì lưu nháp kèm lý do; thuộc quy trình duyệt thì tự gửi duyệt. Kho của tuyến (không có thì kho mặc định), nhân viên bán hàng của tuyến, mã thống kê kênh của điểm bán (không có thì của khu vực).
- Thêm so với đề xuất: thời hạn lưu vị trí, ảnh lần ghé (tác vụ nền "dms-retention", trống = giữ mãi); ảnh lần ghé / đề xuất xem qua đính kèm, giới hạn theo khu vực phụ trách.
- Khác đề xuất: vị trí chỉ lấy khi vào điểm, ra điểm, đề nghị đổi vị trí, đề xuất điểm mới (không lấy lại khi đặt hàng, thu tiền, chụp ảnh — đã có vị trí lúc vào điểm, lấy ít dữ liệu cá nhân hơn); ảnh mặt tiền là tệp đính kèm của điểm bán (315: ảnh đề xuất điểm mới chuyển sang khi duyệt; nhân viên chụp thêm khi đang ở điểm); gợi ý số đặt = tồn chuẩn (theo loại điểm bán, riêng từng điểm — 316) − số đếm trên kệ, nhân viên sửa được; giá khác giá quy định thì nhân viên đề nghị kèm lý do, lệch quá ngưỡng % của đơn vị thì đơn chờ người phụ trách khu vực duyệt (317); nút Chỉ đường mở đường dẫn bản đồ chung (điện thoại tự mở ứng dụng bản đồ); mỗi lần ghé một đơn.

## Kết quả đợt 2 — giám sát, chỉ số, khảo sát, hàng trả lại (migration 311)

- Màn **Giám sát bán hàng hiện trường** (`sales/dms-monitor`): bản đồ trong ngày theo nhân viên (điểm đã ghé, chưa ghé, ngoài tuyến, xa điểm bán; vị trí vào điểm khi xa và đường nối; đường đi theo giờ vào điểm của nhân viên đang chọn), bảng nhân viên (phải ghé, đã ghé, ngoài tuyến, xa điểm, đơn, doanh số, vào đầu / ra cuối, đang ở điểm). Bản đồ tự vẽ, không thêm thư viện: nền lấy từ máy chủ ô bản đồ khai ở cấu hình `Dms:MapTiles` (mẫu `https://…/{z}/{x}/{y}.png`) và `Dms:MapAttribution`; chưa khai thì nền ô lưới (vẫn đúng vị trí tương đối). Tab **Ghé cùng, chấm điểm**: giám sát lập phiếu ghé cùng nhân viên (ngày, tuyến, số điểm, điểm từng tiêu chí ≤ tối đa, nhận xét); tiêu chí khai ở Thiết lập › Tiêu chí ghé cùng. Không tự chấm mình, không chấm ngày sau hôm nay, chỉ chấm nhân viên có tuyến thuộc khu vực mình phụ trách; chỉ người chấm (hoặc người có `dms.manage`) sửa / xoá.
- Màn **Chỉ số bán hàng hiện trường** (`sales/dms-kpi`, nhóm Báo cáo): theo nhân viên / tuyến / khu vực / ngày, kỳ tối đa 3 tháng — điểm phải ghé (theo lịch sử giao tuyến từng ngày: ai giữ tuyến ngày đó thì người đó phải ghé), đã ghé đúng lịch, tỷ lệ ghé, lần ghé, ngoài tuyến, đơn thành công và tỷ lệ, doanh số đơn, mặt hàng / đơn, độ phủ (điểm có mua / điểm của nhóm), điểm mua mới (đơn bán đầu tiên của điểm rơi vào kỳ), ngày làm, giờ vào đầu / ra cuối trung bình, thời gian tại điểm. Tab **Chỉ tiêu tháng**: chỉ tiêu số điểm có mua và số điểm mua hàng trọng điểm cho từng nhân viên (`dms.manage` giao); doanh số so với chỉ tiêu đang có ở màn Chỉ tiêu doanh số (chỉ tiêu tháng của nhân viên bán hàng ghi trên tuyến; thực hiện = doanh thu thuần hoá đơn đã ghi sổ) — không thêm bảng chỉ tiêu doanh số thứ hai. Tab **Độ phủ hàng trọng điểm**: mặt hàng trọng điểm khai ở Thiết lập; mỗi mặt hàng: số điểm có mua / tổng điểm, số lượng, giá trị.
- Màn **Khảo sát điểm bán** (`sales/dms-surveys`): mẫu khảo sát (mã, tên, hiệu lực tối đa 2 năm, loại điểm bán, khu vực và khu vực con, mỗi điểm trả lời một lần hoặc mỗi lần ghé), câu hỏi loại chọn một / chọn nhiều / số / giá (đồng) / chữ / ảnh, bắt buộc; câu đã có trả lời không xoá, không đổi loại (sửa nội dung được); mẫu đã có trả lời không xoá (bỏ dùng). Tab **Kết quả**: mỗi lần trả lời một dòng, mỗi câu một cột (xuất Excel), tổng hợp đếm lựa chọn, trung bình / thấp / cao của câu số và giá. Điện thoại: nút Khảo sát khi đang ở điểm (số mẫu áp cho điểm), câu ảnh chụp ngay và lưu như ảnh của lần ghé.
- **Hàng trả lại tại điểm bán:** điện thoại nút Trả hàng (mặt hàng là hàng hoá / thành phẩm, số lượng, lô, lý do, ghi chú; chụp ảnh như ảnh lần ghé) → màn Ghé thăm, đơn hiện trường tab **Đề nghị trả hàng**: xem, lập phiếu hàng bán bị trả lại ở màn hiện có (điền sẵn khách hàng, mặt hàng, số lượng, giá bán gần nhất, lô / lý do ở diễn giải; người lập chọn hoá đơn gốc, kho nhập), gắn phiếu vào đề nghị, hoặc từ chối kèm lý do. Phiếu đã gắn bị xoá thì đề nghị hiện "Phiếu đã bị xoá" và gắn lại được. Nhân viên thấy kết quả ở Lịch sử trên điện thoại.
- Khác đề xuất: chương trình trưng bày và khuyến mại / bảng giá theo kênh làm ở phần sau (migration 312, mục dưới); ảnh khảo sát và ảnh hàng trả dùng chung ảnh của lần ghé (không thêm loại đính kèm mới); đề nghị trả hàng không tự lập phiếu (văn phòng chọn hoá đơn gốc, kho nhập, giá như hiện nay).

## Kết quả đợt 2 — trưng bày, khuyến mại và bảng giá theo kênh (migration 312)

- Màn **Chương trình trưng bày** (`sales/dms-display`): chương trình (mã, tên, thời gian tối đa 3 năm, loại điểm bán / khu vực và khu vực con được tham gia, số lần chấm đạt tối thiểu mỗi tháng, cách thưởng: trừ vào hoá đơn bán kế tiếp với TK ghi Nợ do kế toán chọn, hoặc tặng hàng), 1–10 mức (số mặt kệ, vị trí, thưởng / tháng hoặc hàng tặng, tối đa 50 hàng bắt buộc trên kệ). Tab **Điểm bán đăng ký** (người phụ trách khu vực đăng ký điểm bán của khu vực mình; không trùng thời gian trong một chương trình; đổi mức = kết thúc rồi đăng ký mới). Tab **Chấm trưng bày**: xem ảnh của lần ghé, mặt kệ so yêu cầu, hàng thiếu → Đạt / Không đạt (bắt buộc nhận xét), không chấm lần chụp của mình. Tab **Thưởng theo tháng**: chỉ sau khi tháng kết thúc; điểm bán đạt → trừ trên hoá đơn: chứng từ giảm giá hàng bán ghi sổ ngày hoá đơn, chia theo giá trị từng dòng (theo thuế suất) của hoá đơn đã chọn (đã ghi sổ, từ đầu tháng thưởng, chưa có hoá đơn điện tử), gắn vào hoá đơn để lên cùng hoá đơn điện tử — cách của chiết khấu theo doanh số trừ trên hoá đơn; tặng hàng: đơn bán nháp có dòng hàng tặng giá 0. Huỷ quyết toán xoá chứng từ giảm giá (đơn tặng phải xoá / huỷ trước). Chứng từ do quyết toán lập không sửa / xoá ở màn chứng từ; hoá đơn đang được trừ không xoá được.
- Điện thoại: nút **Trưng bày** khi vào điểm đã đăng ký — chọn chương trình, nhập số mặt kệ, bỏ tích hàng bắt buộc không có, ghi (cần ảnh của lần ghé; mỗi lần ghé một lần cho mỗi chương trình); thấy số lần đã ghi trong tháng và kết quả lần trước.
- **Khuyến mại theo kênh / khu vực (gồm khu vực con) / loại điểm bán** (danh mục chương trình khuyến mại; khách chưa là điểm bán không được áp chương trình có các ô này), **ngân sách** tiền giảm hoặc số hàng tặng (đã dùng = đơn bán chưa huỷ + hoá đơn bán không lập từ đơn; vượt phần còn lại thì không áp, báo "Hết ngân sách"; áp lại trên chính chứng từ thì phần của nó không tính; lập đơn trên điện thoại khoá chương trình có ngân sách để hai đơn cùng lúc không vượt), **số / ngày thông báo** khuyến mại, cột Ngân sách còn. Mặt hàng **Không được khuyến mại** (danh mục mặt hàng): không khai chương trình cho mặt hàng / hàng tặng đó, không tính vào điều kiện, không giảm; không đánh dấu được khi đang có chương trình chưa hết hạn dùng mặt hàng.
- **Bảng giá bán theo kênh / khu vực / loại điểm bán** (màn Bảng giá bán, khi bật bán hàng hiện trường): thứ tự chọn giá bảng riêng của khách → bảng theo đối tượng (khớp nhiều ô hơn trước) → bảng chung; dùng cho đơn / hoá đơn ở văn phòng và đơn trên điện thoại.
- Quy định: NĐ 239/2026 (sửa NĐ 81/2018) bỏ giới hạn mức giảm giá tối đa và thời gian giảm giá, giữ danh mục hàng không được khuyến mại — nên không thêm kiểm tra mức giảm tối đa; danh mục hàng cấm do đơn vị đánh dấu.
- Khác đề xuất: chưa chi thưởng trưng bày bằng tiền (tiền mặt / chuyển khoản) và chưa đối trừ với nhà phân phối — cần kế toán đơn vị xác nhận cách hạch toán, chứng từ; ngân sách kiểm cả khi lưu đơn bán, hoá đơn bán (sửa tay vượt thì không lưu được, người có quyền promo.override duyệt vượt, ghi nhật ký — bổ sung 19/12); kênh / khu vực / loại điểm bán đang dùng ở chương trình, bảng giá không xoá được (để trống sẽ làm chương trình áp cho mọi khách). Sửa kèm: xoá khu vực chưa dùng trước đây luôn báo "Không tìm thấy".

## Kết quả đợt 3 — bán trên xe (migration 313)

- Màn **Xe bán hàng** (`sales/dms-vans`): khai xe (mã, tên, biển số, **kho xe** riêng, **kho nguồn**, nhân viên giữ xe — mỗi nhân viên một xe đang dùng, ký hiệu hoá đơn điện tử). Kho xe / kho nguồn không quản lý vị trí, không phải kho quản lý theo việc / gia công / đang đi đường; kho xe không dùng cho xe khác; xe đã bán / quyết toán không đổi kho xe, không xoá.
- **Xuất lên xe**: phiếu chuyển kho (CK) kho nguồn → kho xe, ghi sổ ngay; hàng theo lô xuất theo hạn dùng gần nhất trước, bỏ lô hết hạn; hàng theo serial không chở. Phiếu xuất kho kiêm vận chuyển nội bộ điện tử lập từ phiếu CK này như chuyển kho thường (176).
- **Bán trên điện thoại** (nút Bán trên xe khi ở điểm bán, nhân viên giữ xe): máy chủ lập **đơn bán** (giá, khuyến mại, ngân sách, hạn mức nợ như đặt hàng tại điểm, kho = kho xe, ngày giao = hôm nay) rồi **hoá đơn bán từ đơn** (ghi sổ, xuất kho xe, lô theo hạn dùng gần nhất trước, hàng tặng giữ giá 0) — đơn tự hoàn thành, chỉ số / doanh số / ngân sách khuyến mại tính như đơn thường. Đơn bị giữ (vượt hạn mức, cần duyệt) hoặc hoá đơn thuộc quy trình phê duyệt → không bán, nhân viên đặt hàng thay. Xe có ký hiệu → phát hành hoá đơn điện tử ngay; lỗi phát hành ghi lại, văn phòng phát hành ở màn hoá đơn điện tử. Cần có mạng (không xếp hàng chờ như đặt hàng). Thu tiền điền sẵn bằng tổng hoá đơn.
- **Quyết toán cuối ngày**: nhân viên (mục Xe trên điện thoại) đếm mọi mặt hàng còn trên xe, khai tiền mặt đang giữ, nộp (nộp lại được tới khi xác nhận; đang ở điểm bán thì không nộp). Văn phòng mở quyết toán: số sổ lúc nộp / đếm / lệch / tồn hiện tại, hoá đơn bán và tiền thu trong ngày; nhập **số trả về kho** (mặc định = số đếm, không vượt đếm và tồn sổ; để hàng lại trên xe thì giảm) → phiếu CK kho xe → kho nguồn (ghi sổ); số đếm khác sổ → **biên bản kiểm kê nháp** kho xe (thực tế = đếm − trả về) để kế toán xử lý thừa / thiếu. Đã xác nhận thì xe không bán tiếp trong ngày. **Huỷ xác nhận** xoá phiếu trả về và biên bản (biên bản đã xử lý thì không huỷ được). Phiếu CK trả về không sửa / xoá ở màn chứng từ. Tiền mặt vẫn nộp qua phiếu thu nháp → thủ quỹ ghi sổ (đợt 1).
- Khác đề xuất: hoá đơn từ máy tính tiền chưa làm (dùng hoá đơn điện tử có mã theo ký hiệu của xe hoặc văn phòng phát hành); hàng theo serial không bán trên xe; kho có quản lý vị trí không dùng làm kho xe / kho nguồn.

## Kết quả đợt 3 — nhà phân phối (migration 314)

- Màn **Nhà phân phối** (`sales/dms-distributors`): nhà phân phối = khách hàng của đơn vị (không đồng thời là điểm bán), **khu vực phụ trách** (mỗi khu vực một nhà phân phối; điểm bán thuộc nhà phân phối của khu vực gần nhất — chính khu vực rồi khu vực cha), **người của nhà phân phối** (tài khoản quyền mới `dms.npp`, mỗi tài khoản một nhà phân phối, không gán quản trị), số ngày tồn an toàn / số ngày tính bán bình quân. Đã có dữ liệu thì không xoá, không đổi khách hàng.
- **Đơn tại điểm bán của nhà phân phối = đơn thứ cấp** (số NPP + năm tháng + số thứ tự): giá, khuyến mại, ngân sách khuyến mại tính như đặt hàng (ngân sách gồm đơn thứ cấp chưa huỷ); không qua hạn mức nợ, quy trình duyệt, tồn kho của đơn vị; không lập đơn bán của đơn vị. Điện thoại báo tên nhà phân phối; gửi lại không lập trùng; điểm bán của nhà phân phối không bán trên xe. Chỉ số (đơn thành công, doanh số, mặt hàng / đơn, độ phủ, hàng trọng điểm, điểm mua) tính cả đơn thứ cấp; lần ghé, hàng hay mua, đơn gần đây trên điện thoại gồm đơn thứ cấp.
- Màn **Cổng nhà phân phối** (`sales/dms-npp`, quyền `dms.npp` hoặc `dms.view`): người của nhà phân phối chỉ thấy nhà phân phối mình (menu chỉ còn màn này); văn phòng chọn nhà phân phối trong khu vực phụ trách, thao tác thay cần `dms.manage`. **Đơn của điểm bán**: xác nhận, giao (số thực giao từng dòng không vượt số đặt, ngày giao, số hoá đơn của nhà phân phối) → tiền giao theo số giao, trừ tồn; huỷ / từ chối có lý do; huỷ giao. **Nhận hàng**: xác nhận hoá đơn bán / phiếu hàng bán bị trả lại của đơn vị đã ghi sổ → cộng / trừ tồn (chứng từ đã xác nhận thì đơn vị không sửa / xoá / bỏ ghi sổ được — bỏ xác nhận trước). **Tồn, kiểm kê**: tồn số lượng (nhận − giao ± kiểm kê, không vào sổ sách đơn vị), thẻ tồn, kiểm kê chỉ các mặt hàng đã đếm (chênh lệch so tồn tới ngày kiểm), chỉ xoá lần sau cùng. **Gợi ý đặt hàng** = bán bình quân × ngày tồn an toàn − tồn − hàng đang về (hoá đơn chưa xác nhận nhận, đơn bán của đơn vị chưa xuất) → **Đặt hàng đơn vị** lập đơn đặt hàng bán nháp của đơn vị (giá theo bảng giá của nhà phân phối) để văn phòng kiểm tra.
- **Thưởng trưng bày** của điểm bán thuộc nhà phân phối: quyết toán chỉ ghi nhận (cột "Qua NPP …", không chứng từ) — nhà phân phối trả cho điểm bán.
- **Quyết toán hỗ trợ** (thẻ ở màn Nhà phân phối): bảng đối chiếu theo kỳ (kết thúc trước hôm nay, tối đa 1 năm) gom khoản chưa đối chiếu: giảm giá khuyến mại trên đơn đã giao (theo số giao), hàng tặng đã giao (theo giá bán của đơn vị cho nhà phân phối), thưởng trưng bày qua nhà phân phối (tháng kết thúc trong kỳ). Quyết toán = chứng từ giảm giá hàng bán trừ trên hoá đơn bán kế tiếp của đơn vị cho nhà phân phối (như thưởng trưng bày 312: ghi sổ ngày hoá đơn, chia theo thuế suất, lên cùng hoá đơn điện tử; Nợ TK chọn). Huỷ quyết toán / xoá bảng; đơn đã vào bảng không huỷ giao được, thưởng đã vào bảng không huỷ quyết toán được; chứng từ do quyết toán lập không sửa / xoá ở màn chứng từ.
- Báo cáo **Bán vào, bán ra nhà phân phối** (`sales/dms-npp-report`, bổ sung 19/12): theo nhà phân phối / mặt hàng / điểm bán — bán vào (hoá đơn − trả lại / giảm giá, chưa thuế), bán ra (đơn đã giao theo số giao), tồn đầu / nhận / trả / bán / tặng / lệch kiểm kê / tồn cuối, số ngày đủ bán.
- Khác đề xuất: trả hỗ trợ bằng tiền hoặc nhận hoá đơn dịch vụ của nhà phân phối chưa làm (chờ kế toán đơn vị xác nhận); nhà phân phối dùng màn web của phần mềm (không có ứng dụng riêng), không đồng bộ phần mềm kế toán của nhà phân phối; tồn nhà phân phối không theo lô.

## Xác nhận giao hàng tại điểm bán (migration 318)

- Màn **Giao hàng điểm bán** (`sales/dms-deliveries`): thẻ Chờ phân người giao (phiếu giao hàng, hoá đơn bán đã ghi sổ của điểm bán trong khu vực phụ trách) → chọn người giao (quyền `dms.deliver`), ngày giao, dặn dò; thẻ Đang giao, Giao thiếu, Đã xác nhận. Phiếu giao đang chờ xác nhận thì chưa lập hoá đơn; văn phòng bỏ giao, huỷ xác nhận được.
- Điện thoại: danh sách phải giao (chỉ đường, gọi), số khách nhận từng dòng (mặc định nhận đủ), lý do phần thiếu, người nhận, ảnh biên nhận (tuỳ chọn bắt buộc); mất mạng thì gửi bù. Người chỉ giao hàng không cần tuyến bán hàng. Không lấy vị trí khi giao.
- Giao thiếu trên **phiếu giao hàng** (chưa có hoá đơn): lập phiếu nhập kho phần không nhận, Nợ TK hàng tồn kho / Có 157 theo giá vốn phiếu giao, đúng kho, lô, serial; hoá đơn lấy theo số khách nhận; đơn bán còn lại phần chưa giao để giao tiếp. Hàng mất, vỡ trên đường vẫn nhập lại rồi lập phiếu xuất ghi nhận thiệt hại.
- Giao thiếu trên **hoá đơn đã lập**: tạo đề nghị trả hàng (màn Ghé thăm, đơn hiện trường › Đề nghị trả hàng) để lập phiếu hàng bán bị trả lại.

## Chưa làm trong đề xuất này

- Tự xếp tuyến tối ưu theo khoảng cách; nhận diện ảnh kệ hàng tự động.
- Ứng dụng cho điểm bán tự đặt hàng; tích điểm người tiêu dùng.
- Đồng bộ với phần mềm kế toán của nhà phân phối.
- Chấm công: giờ vào điểm đầu / ra điểm cuối chỉ để điều hành, không thay chấm công ở phần mềm nhân sự.
