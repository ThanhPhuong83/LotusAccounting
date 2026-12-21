# Hướng dẫn app điện thoại ERP và Web ESS

App **Scarlet Sails ERP** trên điện thoại Android / iPhone và bản web **Web ESS** (mở `https://erp.canhbuomdo.com/ess/` trên trình duyệt) dùng cùng tài khoản,
quyền và dữ liệu với ERP trên máy tính. App dành cho việc cần làm nhanh khi không ngồi máy tính: duyệt chứng từ, lập đề nghị thu / chi kèm ảnh, xem số liệu, tra cứu.
Nhập liệu chứng từ đầy đủ, báo cáo, khai thuế vẫn làm trên web ERP.

Nội dung này cũng có trong app: **Tôi › Hướng dẫn sử dụng** (`mobile/lib/features/me/help_page.dart` — sửa một nơi thì sửa cả nơi kia).

## Cài đặt

- **Android:** cài từ CH Play (khi đã phát hành) hoặc tệp `.apk` quản trị gửi.
- **iPhone:** cài từ App Store, hoặc TestFlight khi đang thử nghiệm.
- **Không cài app:** mở `https://erp.canhbuomdo.com/ess/` trên trình duyệt; có thể "Thêm vào màn hình chính". Bản web không có thông báo đẩy và khoá vân tay. Mở Web ESS bằng địa chỉ `http://` trong mạng nội bộ (không phải HTTPS) thì trình duyệt không cho lưu đăng nhập: tải lại trang phải đăng nhập lại.

## Đăng nhập

- Dùng tài khoản ERP như trên web. Tài khoản bật xác thực 2 lớp thì nhập mã 6 số từ ứng dụng xác thực, mã qua email hoặc mã khôi phục.
- Đánh dấu "Tin cậy máy này" để lần sau trên máy này không hỏi mã lớp 2 (trong số ngày quản trị đặt).
- Được vào nhiều đơn vị: chọn đơn vị khi vào; đổi ở **Tôi › Đơn vị làm việc**.
- Phiên hết hạn hoặc bị quản trị thu hồi thì app đưa về màn đăng nhập.

## Trang chủ

- Thanh dưới có các thẻ **Trang chủ, Duyệt, Báo cáo** (khi có quyền xem báo cáo), **Chức năng, Tôi**. Thẻ Chức năng gom mọi chức năng theo nhóm (Bán hàng, Mua hàng – tạm ứng, Hiện trường, Báo cáo, Thu chi, Tra cứu…); trang chủ có lối tắt cho việc hay dùng.
- Số dư tiền mặt, tiền gửi, phải thu, phải trả tới hôm nay và doanh thu / chi phí 6 tháng (cần quyền xem báo cáo).
- Việc cần làm của đơn vị: chứng từ chờ duyệt, nợ quá hạn, hạn nộp thuế… Kéo xuống để tải lại.
- Chuông góc trên: thông báo của bạn (chờ bạn duyệt, kết quả duyệt…) và của đơn vị. Mở chuông là đánh dấu đã đọc.

## Duyệt chứng từ

- Thẻ **Chờ tôi duyệt**: chứng từ, đề nghị thu chi, đơn hàng đang chờ đúng cấp bạn giữ (kể cả khi được người khác uỷ quyền).
- Bấm một dòng để xem nội dung, các cấp duyệt, lịch sử và tệp đính kèm; bấm **Duyệt** hoặc **Từ chối** (từ chối phải ghi lý do).
- Duyệt nhiều chứng từ: giữ lâu một dòng để chọn, chọn thêm dòng khác rồi bấm Duyệt / Từ chối ở dưới.
- Thẻ **Tôi đã gửi**: theo dõi chứng từ bạn gửi duyệt; nút ⋮ ở màn chi tiết để rút lại khi còn chờ duyệt.
- Đi vắng: **Tôi › Uỷ quyền duyệt khi vắng** — chọn người duyệt thay và khoảng ngày.

## Bán hàng

- Chức năng › Lập báo giá / Lập đơn bán: chọn khách hàng, thêm mặt hàng (tìm mã, tên, mã vạch), số lượng. Đơn giá lấy theo bảng giá bán đang hiệu lực của khách (theo số lượng, kênh / khu vực của khách), không có bảng giá thì lấy giá danh mục; chiết khấu, thuế suất GTGT theo danh mục, sửa được.
- Báo giá nhập được ngày hiệu lực, đơn bán nhập được ngày giao hàng (không bắt buộc). "Lưu nháp" để sửa tiếp trên web; "Lưu" chuyển sang Đang thực hiện. Máy chủ tính lại tiền và kiểm hạn mức nợ của khách như trên web — vượt hạn mức thì báo lỗi, người có quyền duyệt vượt xử lý trên web.
- Lưu xong app mở màn chi tiết: đơn thuộc quy trình duyệt thì bấm Gửi duyệt; đính kèm ảnh được.
- Chức năng › Báo giá / Đơn bán hàng: danh sách 30 / 90 ngày / 1 năm, lọc trạng thái, tìm theo số / khách; đơn bán có thanh tiến độ đã giao hàng và đã lập hoá đơn (theo chứng từ đã ghi sổ).
- Hành trình đơn bán: mở một đơn bán, thẻ "Hành trình đơn hàng" cho biết đơn đang ở bước nào và lý do vướng (trễ hạn giao, lệnh sản xuất trễ, soạn thiếu, quá hạn thanh toán…). Chạm thẻ để xem đủ các bước (báo giá → phê duyệt → sản xuất → soạn kho → giao hàng → hoá đơn → thu tiền), số lượng từng dòng (đã giao, đã lập hoá đơn, còn phải giao…), thu tiền và dòng thời gian chứng từ — chạm chứng từ để mở. Giống màn Hành trình đơn hàng trên web.
- Chức năng › Khách hàng: tìm khách (mã, tên, MST, điện thoại), chạm để mở hồ sơ — Gọi, Nhắn tin, Chỉ đường (bản đồ), Email; phải thu, quá hạn, doanh thu 12 tháng (cần quyền xem báo cáo); báo giá, đơn bán, hoá đơn 12 tháng; lập báo giá / đơn bán cho khách.
- Chức năng › Hoá đơn điện tử: hoá đơn bán theo tháng kèm trạng thái hoá đơn điện tử, lọc "Cần xử lý" (chưa lập / lỗi). Chạm hoá đơn: xem bản PDF; người có quyền phát hành hoá đơn điện tử bấm "Gửi lại cho khách" (để trống email thì gửi tới email người mua). Lập / phát hành / huỷ hoá đơn làm trên web.

## Mua hàng, tạm ứng

- Chức năng › Lập đề nghị mua: người đề nghị là nhân viên (đối tượng được đánh dấu nhân viên), ngày cần hàng, mặt hàng, số lượng; đơn giá dự kiến lấy giá mua của danh mục, sửa được. Lưu xong app mở màn chi tiết — đề nghị thuộc quy trình duyệt thì bấm Gửi duyệt. Báo giá nhà cung cấp, đơn mua lập từ đề nghị trên web.
- Chức năng › Đề nghị mua hàng: danh sách 30 / 90 ngày / 1 năm, lọc trạng thái; thanh tiến độ "Đã đặt mua" (số lượng trên các đơn mua chưa huỷ lập theo đề nghị) và số các đơn mua đó.
- Chức năng › Đơn mua hàng: theo dõi đơn mua — nhà cung cấp, ngày giao, đề nghị gốc, tiến độ "Đã nhận hoá đơn" (theo chứng từ mua đã ghi sổ). Đơn mua lập trên web.
- Hành trình đơn mua: mở một đơn mua, thẻ "Hành trình đơn hàng" cho biết đơn đang ở bước nào (đề nghị mua → báo giá nhà cung cấp → phê duyệt → nhận hàng → kiểm tra chất lượng → hoá đơn → trả tiền) và lý do vướng (nhà cung cấp giao trễ, hàng không đạt chưa xử lý, quá hạn trả). Chạm thẻ để xem số từng dòng (đã nhận, chờ hoá đơn, còn phải nhận…), trả tiền và dòng thời gian chứng từ. Giống màn Hành trình đơn mua hàng trên web.
- Chức năng › Đề nghị tạm ứng: đề nghị chi ghi TK tạm ứng (141; TK 141 có tài khoản con thì chọn TK chi tiết), người nhận là nhân viên; nhập số tiền, lý do, chụp chứng từ rồi "Lưu và gửi duyệt". Duyệt xong kế toán lập phiếu chi tạm ứng từ đề nghị.
- Chức năng › Tạm ứng của tôi: số còn phải hoàn ứng, số quá hạn (hạn hoàn ứng ghi trên phiếu chi, không ghi thì theo số ngày mặc định ở Tuỳ chọn đơn vị) và từng khoản tạm ứng của các nhân viên có trong đề nghị tạm ứng bạn đã lập — ERP chưa gắn tài khoản đăng nhập với hồ sơ nhân viên; kèm các đề nghị tạm ứng của bạn và trạng thái.
- Thanh toán tạm ứng: chạm khoản tạm ứng để mở phiếu chi, bấm "Thêm ảnh" chụp hoá đơn, chứng từ đã chi. Kế toán đối chiếu và lập giấy thanh toán tạm ứng (04-TT) ở màn Theo dõi tạm ứng trên web; lập xong số còn phải hoàn ứng giảm tương ứng.

## Hiện trường

- Chức năng › Hiện trường: mở các trang điện thoại có sẵn của ERP ngay trong app. Bán hàng hiện trường (cần quyền Bán hàng hiện trường hoặc Giao hàng trên điện thoại): tuyến, ghé điểm bán, đặt hàng, thu tiền, giao hàng — dùng luôn phiên đăng nhập của app, không đăng nhập lại.
- Kho — máy cầm tay (nhận, cất, soạn, kiểm kê bằng quét mã) và Trạm sản xuất: gắn với máy / trạm bằng mã do quản trị cấp ở Thiết lập kho theo việc / Điều hành xưởng trên web; nhập mã một lần trên mỗi điện thoại. Hiện cho người xem được chứng từ; đơn vị tắt phân hệ thì không hiện.
- Lần đầu dùng, app hỏi quyền vị trí (vào điểm bán) và máy ảnh (chụp ảnh, quét mã) — cho phép thì trang mới dùng được. Liên kết ra ngoài (bản đồ chỉ đường, gọi điện) mở bằng ứng dụng của máy. Nút ✕ để quay về app; đăng xuất ở trang hiện trường thì app cũng phải đăng nhập lại (cùng một phiên).
- Trên Web ESS, trang hiện trường mở ở thẻ mới của trình duyệt, cũng dùng chung phiên.

## Báo cáo nhanh

- Thẻ Báo cáo (cần quyền xem báo cáo): chọn kỳ Ngày / Tuần / Tháng / Quý / Năm, bấm ‹ › để lùi / tới kỳ, chạm nhãn kỳ để chọn ngày. Kỳ đang diễn ra tính tới hôm nay.
- Ô số liệu: doanh thu bán hàng (hoá đơn bán trừ trả lại / giảm giá, chưa thuế), lãi gộp và biên lãi gộp, tiền hiện có, phải thu quá hạn — chạm ô để xem chi tiết.
- Biểu đồ doanh thu – giá vốn theo ngày, tuần (thứ Hai – Chủ nhật) hoặc 12 tháng; chạm một cột để xem số của cột đó.
- Kết quả kinh doanh: chỉ tiêu chính của báo cáo kết quả hoạt động kinh doanh (B02) theo sổ kế toán, so với cùng kỳ năm trước; "Đầy đủ" xem mọi chỉ tiêu. Số trên báo cáo này lấy từ sổ cái nên có thể khác doanh thu theo hoá đơn ở ô số liệu.
- Tồn quỹ: số dư từng tài khoản tiền mặt / ngân hàng, thu – chi trong kỳ (gồm cả chuyển tiền nội bộ) và tồn quỹ từng ngày.
- Phải thu / Phải trả: tuổi nợ tại ngày cuối kỳ theo 6 nhóm (chưa đến hạn … trên 180 ngày), danh sách đối tượng xếp theo số quá hạn; lọc "Quá hạn", tìm theo mã / tên; chạm đối tượng xem chứng từ còn nợ.
- Khách hàng mua nhiều nhất, mặt hàng bán chạy: 10 dòng đầu, tỉ trọng doanh thu và biên lãi gộp. Các báo cáo cũng mở được từ Chức năng › Báo cáo.

## Đề nghị thu / chi

- **Chức năng › Lập đề nghị** (hoặc lối tắt ở trang chủ): chọn đề nghị chi / thu, nhập số tiền, lý do, đối tượng (bắt buộc khi tài khoản theo dõi đối tượng), TK đối ứng.
- Chụp / chọn ảnh hoá đơn, chứng từ giấy để đính kèm (ảnh tự thu nhỏ, tối đa 10 MB mỗi tệp).
- **Lưu và gửi duyệt** gửi ngay theo quy trình duyệt; **Lưu nháp** để sửa sau. Đề nghị bị từ chối sửa được rồi gửi lại.
- **Chức năng › Đề nghị thu chi**: danh sách **Của tôi** hiện trạng thái và đang chờ ai duyệt; **Cả đơn vị** xem đề nghị trong phạm vi dữ liệu của bạn.
- Đề nghị được duyệt thì kế toán lập phiếu thu / chi trên web ERP (trạng thái chuyển "Đã lập phiếu").

## Tra cứu

- **Chức năng › Khách hàng:** gõ mã, tên, mã số thuế hoặc số điện thoại (từ 2 ký tự) — xem phải thu (TK 131), phải trả (TK 331) tới hôm nay và hạn mức nợ; chạm để mở hồ sơ khách hàng.
- **Chức năng › Tồn kho, giá:** gõ mã, tên hoặc mã vạch — xem tồn theo từng kho, giá bán danh mục; bấm "Xem giá theo bảng giá" để xem giá bảng giá bán đang hiệu lực cho số lượng 1 (chưa theo khách cụ thể).
- Số dư công nợ và tồn kho cần quyền xem báo cáo.

## Thông báo, bảo mật

- App báo ngay khi có chứng từ chờ bạn duyệt và khi chứng từ bạn gửi được duyệt / bị từ chối, cả khi app đóng. Bấm thông báo để mở đúng chứng từ (app tự đổi đơn vị nếu cần).
- **Tôi › Khoá bằng vân tay / khuôn mặt:** hỏi khi mở app và khi quay lại sau 2 phút.
- Đăng xuất thì máy này thôi nhận thông báo của tài khoản. Mất máy: quản trị thu hồi phiên đăng nhập của tài khoản trên web ERP và đổi mật khẩu.

## Quản trị

- Bật thông báo đẩy, dựng app, khoá ký: xem [mobile/README.md](../mobile/README.md).
- Quyền trong app theo vai trò ERP: xem / duyệt cần quyền xem chứng từ và đúng người duyệt trong quy trình; lập đề nghị cần quyền sửa chứng từ; tra cứu đối tượng cần quyền xem danh mục hoặc xem báo cáo (số dư công nợ chỉ hiện với quyền xem báo cáo); tra cứu tồn kho cần quyền xem báo cáo.
