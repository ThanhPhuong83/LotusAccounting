/** Hướng dẫn chuẩn — phân hệ Hệ thống (sys/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['sys/companies'] = `# Màn này dùng để làm gì
Khai các đơn vị (công ty, chi nhánh hạch toán độc lập) dùng chung phần mềm. Mỗi đơn vị có sổ sách, danh mục, chứng từ riêng; người dùng chọn đơn vị làm việc ở thanh trên cùng. Thông tin ở đây được in lên chứng từ, báo cáo, tờ khai.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Chuẩn bị mã số thuế, địa chỉ, tên giám đốc, kế toán trưởng, thủ quỹ đúng như đăng ký kinh doanh.

# Các bước thực hiện
1. Bấm "Thêm", khai Mã đơn vị, Tên đơn vị, Ngày bắt đầu sử dụng (bắt buộc).
2. Khai Mã số thuế, Địa chỉ, Điện thoại, Email.
3. Khai Giám đốc, Kế toán trưởng, Thủ quỹ — tên in ở phần ký trên chứng từ và báo cáo.
4. Đơn vị mới: chọn gói ở ô Phân hệ sử dụng (Kế toán + Kho, Thương mại, Nhà máy hoặc Tất cả). Đổi về sau ở [[sys/modules]].
5. Chọn cách tính giá xuất kho nếu cần tính riêng từng kho.
6. Lưu, rồi cấp cho người dùng quyền làm việc với đơn vị ở [[sys/users]].

# Các ô / cột chính
- Ngày bắt đầu sử dụng: ngày bắt đầu ghi sổ trên phần mềm; số dư đầu kỳ nhập tại ngày này ([[gl/opening]]).
- Tính giá xuất kho theo từng kho: tích thì giá bình quân / nhập trước xuất trước tính riêng cho từng kho, chuyển kho xuất theo giá của kho đi. Bỏ tích thì tính chung mọi kho.
- Đang hoạt động: bỏ tích để ngừng dùng đơn vị mà vẫn giữ dữ liệu.

# Lưu ý
! Không xoá được đơn vị — đơn vị không dùng nữa thì bỏ tích "Đang hoạt động".
! Đổi cách tính giá theo từng kho xong phải chạy lại [[inventory/recalc-cost]] cho các tháng chưa khoá sổ.
- Các tuỳ chọn nghiệp vụ khác của đơn vị (thuế, ngoại tệ, hạn hoàn ứng…) khai ở [[sys/settings]].

# Liên quan
[[sys/users]], [[sys/settings]], [[sys/mail]]
`;

g['sys/modules'] = `# Màn này dùng để làm gì
Hai việc cho đơn vị đang làm việc: bật, tắt nhóm chức năng đơn vị dùng; và đánh dấu mỗi chức năng thuộc phân hệ nào trong bốn phân hệ Kế toán, DMS (bán hàng hiện trường, phân phối), WMS (kho), MES (sản xuất). Mỗi đơn vị thiết lập riêng.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống. Chọn đúng đơn vị ở thanh trên cùng.
- Phần kế toán tổng hợp, tiền, công nợ, hoá đơn mua và bán, kho, thuế, báo cáo tài chính luôn bật.

# Chọn phân hệ để xem menu
1. Ở thanh trên cùng bấm Kế toán, DMS, WMS hoặc MES: menu chỉ còn chức năng của phân hệ đó. Bấm Tất cả để hiện đủ.
2. Màn đang mở giữ nguyên khi đổi phân hệ, chứng từ đang nhập dở không mất.
- Ai cũng chọn được cho mình; lựa chọn lưu trên máy đang dùng.
- Ô tìm (Ctrl+K), Hay dùng và các liên kết vẫn mở được mọi chức năng người dùng có quyền.
- DMS hiện khi bật nhóm Bán hàng hiện trường; WMS khi bật Kho nâng cao hoặc Quản lý kho theo việc; MES khi bật Sản xuất, giá thành. Chỉ dùng Kế toán thì thanh chọn không hiện.

# Bật, tắt chức năng
1. Ở thẻ Bật, tắt chức năng, bấm một gói ở Chọn nhanh: Kế toán + Kho, Thương mại hoặc Nhà máy. Bấm Tất cả để dùng mọi nhóm.
2. Đánh dấu thêm hoặc bỏ bớt từng nhóm. Nhãn dưới tên nhóm cho biết nhóm có chức năng thuộc phân hệ nào; bấm Xem … chức năng để mở danh sách.
3. Bấm Lưu. Menu đổi ngay; người dùng khác thấy thay đổi khi mở lại trang.
- Bấm một phân hệ ở bên phải thanh công cụ để chỉ xem các nhóm của phân hệ đó.

# Đánh dấu chức năng thuộc phân hệ nào
1. Mở thẻ Chức năng thuộc phân hệ nào. Mỗi dòng là một chức năng, mỗi cột là một phân hệ.
2. Đánh dấu cột cần hiện. Một chức năng thuộc nhiều phân hệ được, ví dụ [[inventory/items]] dùng ở Kế toán, WMS và MES.
3. Ô ở dòng tên mục menu (Bán hàng, Tồn kho…) đánh dấu hoặc bỏ dấu mọi chức năng đang hiện của mục đó. Lọc trước rồi bấm để đổi đúng phần cần đổi.
4. Bấm Lưu.
- Phần mềm đánh dấu sẵn. Dòng có vạch màu bên trái là dòng đơn vị đã sửa; nút mũi tên ở cuối dòng trả về mặc định, Về mặc định tất cả trả cả bảng.
- Muốn thêm chức năng vào một phân hệ: để bộ lọc Phân hệ ở Tất cả, tìm chức năng rồi đánh dấu.
- Chức năng không có dấu nào chỉ thấy khi chọn Tất cả ở thanh trên cùng. Lọc Chưa thuộc phân hệ nào để soát lại.
- Tổng quan, Báo cáo, Trợ lý AI, Hệ thống luôn hiện nên không có trong bảng.
! Đánh dấu chỉ sắp xếp menu, không cấp hay bớt quyền. Muốn chặn người dùng thì đổi ở [[sys/roles]].

# Tính năng thêm, mặc định tắt
- Nhiều nhà máy: kho, máy, quy trình, hoạch định, giá thành theo từng nhà máy. Đánh dấu là bật ngay, rồi khai ở [[costing/plants]]. Muốn tắt thì gom về một nhà máy trước.
- Nhận gia công cho khách: sổ vật tư của khách, hoá đơn tiền công, quyết toán vật tư ở [[costing/toll-orders]]. Còn đơn chưa quyết toán thì chưa tắt được.
- Điều hành xưởng: máy tính bảng tại máy, gọi hỗ trợ, dừng máy, OEE ở [[costing/shopfloor]] và [[costing/oee]]. Còn việc đang làm hoặc máy đang dừng ở trạm thì chưa tắt được.
- Đang có thay đổi chưa lưu thì ba tính năng này tạm khoá: bấm Lưu hoặc Bỏ thay đổi trước.
! Điều hành xưởng ghi giờ làm và sản lượng của từng công nhân: báo cho người lao động biết mục đích, phạm vi trước khi dùng.

# Các ô / cột chính
- Cần bật cả …: bật nhóm này thì nhóm kia bật theo; tắt nhóm kia thì nhóm này tắt theo.
- Không tắt được: nhóm đã có số liệu (đơn hàng, thẻ tài sản, lệnh sản xuất…). Muốn tắt thì phải xoá hết số liệu đó.
- Bật, tắt theo: nhóm quyết định chức năng có dùng được không. Đang tắt nghĩa là chưa ai thấy chức năng này, dù đã đánh dấu phân hệ.

# Phần mềm làm gì khi một nhóm tắt
- Ẩn màn hình và báo cáo của nhóm khỏi menu, ô tìm, sơ đồ quy trình, việc cần làm, các bước cuối kỳ, việc khoá sổ gợi ý.
- Ẩn ô nhập và nút liên quan trên màn khác, ví dụ ô Hợp đồng trên hoá đơn, ô Theo dõi lô trên mặt hàng.
- Không nhận thao tác ghi vào nhóm, kể cả từ HRM hoặc kết nối khác.

# Lưu ý
! Tắt Trợ lý AI, agent thì mọi agent và lịch hỏi đang bật cũng dừng. Bật lại không tự bật lại agent: bật ở [[ai/agents]]. Màn [[ai/anomalies]] cũng ẩn theo.
- Màn [[costing/boms]] còn khi bật một trong hai nhóm Sản xuất, giá thành hoặc Kho nâng cao, vì lệnh lắp ráp cũng lấy định mức.
- Hàng xuất khẩu, hải quan: bật khi đơn vị nhập vật tư miễn thuế để gia công hoặc sản xuất hàng xuất khẩu. Có màn [[costing/customs-norms]], [[costing/customs-settlement]]; thêm ô Mã loại hình trên chứng từ hàng và đơn nhận gia công. Không gói nào bật sẵn, đánh dấu thêm nếu cần.
! Tắt Đơn hàng, báo giá thì không còn gợi ý đặt hàng và nhắc tồn dưới mức tối thiểu.
- Chọn Tất cả thì nhóm bổ sung ở bản sau cũng tự bật. Chọn danh sách riêng thì nhóm mới ở trạng thái tắt.
- Đơn vị mới: chọn gói ngay ở ô Phân hệ sử dụng khi thêm đơn vị ở [[sys/companies]].
- Mỗi lần đổi ghi ở [[sys/audit]].

# Liên quan
[[sys/companies]], [[sys/roles]], [[sys/settings]], [[report/settings]]
`;

g['sys/legal-documents'] = `# Màn này dùng để làm gì
Danh mục văn bản pháp luật mà phần mềm dựa vào (luật, nghị định, thông tư, chuẩn mực…): số hiệu, ngày hiệu lực, trạng thái còn hay hết hiệu lực, văn bản thay thế. Dùng làm căn cứ cho các tham số tại [[sys/legal-params]].

# Trước khi bắt đầu
- Xem được với quyền thường; thêm / sửa cần quyền quản trị.

# Các bước thực hiện
1. Bấm "Thêm", khai Số hiệu, Loại, Trích yếu, Cơ quan ban hành, Ngày ban hành.
2. Khai Hiệu lực từ, Hết hiệu lực (nếu có), Trạng thái.
3. Văn bản bị thay thế: chọn trạng thái "Bị thay thế" và văn bản thay thế ở ô "Bị thay thế bởi".
4. Khai Đường dẫn tới văn bản gốc, Tóm tắt, Lĩnh vực (thuế, kế toán, bảo hiểm…).

# Các ô / cột chính
- Loại: Luật / Nghị định / Thông tư / Quyết định / Nghị quyết / Công văn / Chuẩn mực / Khác.
- Trạng thái: Dự thảo / Còn hiệu lực / Đã sửa đổi một phần / Bị thay thế / Hết hiệu lực.

# Lưu ý
! Phần mềm không tự tải văn bản mới và không tự xác định hiệu lực — danh mục do quản trị cập nhật khi có văn bản mới.
- Khi một văn bản căn cứ bị thay thế hoặc hết hiệu lực, các tham số dựa trên nó được đánh dấu "Cần xem" ở [[sys/legal-params]].

# Liên quan
[[sys/legal-params]]
`;

g['sys/legal-params'] = `# Màn này dùng để làm gì
Danh sách các tham số theo quy định mà phần mềm đang dùng (mức thuế suất, tỷ lệ bảo hiểm, giảm trừ gia cảnh, ngưỡng…), kèm văn bản căn cứ và lịch soát định kỳ. Giúp quản trị biết tham số nào cần đối chiếu lại với quy định mới.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Khai văn bản căn cứ ở [[sys/legal-documents]].

# Các bước thực hiện
1. Lọc các dòng có "Cần xem".
2. Đối chiếu Giá trị trong phần mềm với văn bản căn cứ hiện hành.
3. Nếu vẫn đúng: bấm "Đã soát" — phần mềm ghi ngày soát và tính hạn soát kế tiếp.
4. Bấm sửa để đổi căn cứ, chu kỳ soát (mỗi N tháng) hoặc ghi chú.
5. Muốn theo dõi thêm một tham số riêng của đơn vị: thêm dòng với mã dạng user.ten_tham_so (chữ thường, số, dấu chấm, gạch dưới), ví dụ user.muc_luong_toi_thieu.

# Các ô / cột chính
- Giá trị trong phần mềm: giá trị phần mềm đang áp dụng khi tính toán.
- Soát gần nhất / Hạn soát: ngày soát lần cuối và hạn soát kế tiếp.
- Cần xem: lý do cần soát lại.

# Phần mềm tự kiểm tra
- Chưa soát lần nào; quá hạn soát; sắp đến hạn soát (trong 60 ngày).
- Văn bản căn cứ bị thay thế, hết hiệu lực hoặc sắp hết hiệu lực.
- Giá trị trong phần mềm chỉ áp dụng đến một ngày nhất định — cần cập nhật phiên bản phần mềm.

# Lưu ý
! Giá trị có sẵn được đọc từ phần mềm, không sửa ở đây được. Khi quy định thay đổi, cần cập nhật phiên bản phần mềm; màn này chỉ để theo dõi và ghi nhận việc soát.

# Liên quan
[[sys/legal-documents]]
`;

g['sys/users'] = `# Màn này dùng để làm gì
Khai tài khoản người dùng, mật khẩu, vai trò (quyền) và các đơn vị mỗi người được làm việc. Xem nhanh trạng thái đăng nhập: đang online, bị khoá, phải đổi mật khẩu.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Khai vai trò trước ở [[sys/roles]].

# Các bước thực hiện
1. Bấm "Thêm", khai Tên đăng nhập, Họ tên, Email.
2. Đặt Mật khẩu theo chính sách mật khẩu; nên tích "Bắt đổi mật khẩu ở lần đăng nhập tới".
3. Chọn Vai trò và các đơn vị ở "Được làm việc với đơn vị".
4. Lưu. Nếu vai trò gây xung đột quyền, phần mềm cảnh báo — vẫn lưu được nhưng phải xử lý ở [[sys/access-control]].

# Các ô / cột chính
- Quản trị hệ thống: có mọi quyền ở mọi đơn vị — chỉ cấp cho rất ít người.
- Đăng nhập: "Đang online", "Khoá đến…" (tự mở khoá), "Khoá — chờ mở khoá" (quản trị mở ở [[sys/login-sessions]]).
- Phải đổi mật khẩu / Đổi mật khẩu lần cuối: theo chính sách mật khẩu.
- Đang hoạt động: bỏ tích để khoá tài khoản người nghỉ việc.

# Lưu ý
! Không xoá được người dùng (để giữ dấu vết ai lập chứng từ) — người nghỉ việc thì bỏ tích "Đang hoạt động".
- Khoá tài khoản hoặc quản trị đặt lại mật khẩu thì mọi phiên đăng nhập của người đó bị kết thúc.
- Muốn giới hạn người dùng theo kho, bộ phận, dự án: [[sys/access-control]].

# Liên quan
[[sys/roles]], [[sys/login-sessions]], [[sys/access-control]]
`;

g['sys/login-sessions'] = `# Màn này dùng để làm gì
Quản lý đăng nhập và bảo mật tài khoản: phiên đang hoạt động, lịch sử đăng nhập, tài khoản bị khoá, xác thực 2 lớp, chính sách mật khẩu, giới hạn IP, đăng nhập qua LDAP / AD, SSO, passkey, chống quét dữ liệu và chính sách phiên.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Gửi mã xác minh, email cảnh báo dùng cấu hình thư của đơn vị ([[sys/mail]]).

# Các bước thực hiện
1. Thẻ "Đang hoạt động": xem ai đang dùng (online = có thao tác trong 3 phút). Bấm "Kết thúc phiên" hoặc "Kết thúc mọi phiên của tài khoản" khi cần đăng xuất từ xa.
2. Thẻ "Lịch sử đăng nhập", "Đăng nhập sai": tra lần đăng nhập, IP, thiết bị.
3. Thẻ "Tài khoản bị khoá": bấm "Mở khoá" cho tài khoản "Chờ quản trị mở khoá".
4. Thẻ "Xác thực 2 lớp": đặt chế độ, đối tượng bắt buộc (ví dụ tài khoản quản trị), cách xác minh, số ngày ghi nhớ thiết bị tin cậy (0–365). "Đặt lại 2 lớp" khi người dùng mất thiết bị.
5. Thẻ "Mật khẩu": đặt độ dài tối thiểu (8–64), hết hạn sau N ngày (0 = không hết hạn), nhắc trước, số mật khẩu cũ không được dùng lại, yêu cầu chữ hoa / số / ký tự đặc biệt. "Yêu cầu đổi mật khẩu" cho từng tài khoản.
6. Thẻ "Giới hạn IP": chỉ cho dùng từ dải IP được phép (văn phòng, VPN); khai dải chung (một địa chỉ, CIDR hoặc khoảng IPv4), dải riêng theo vai trò; bấm "Thêm IP đang dùng", "Thử một địa chỉ".
7. Thẻ "LDAP / AD", "SSO", "Passkey": khai khi đơn vị đăng nhập bằng tài khoản công ty hoặc khoá bảo mật.
8. Thẻ "Chống quét dữ liệu": giới hạn số lượt mỗi phút theo tài khoản / IP, số lượt đọc, số dòng / số tệp xuất mỗi ngày; chọn gửi email cảnh báo hoặc kết thúc phiên khi vượt.
9. Thẻ "Chính sách phiên": một tài khoản một phiên, thời hạn tối đa một phiên (1–720 giờ), tự kết thúc khi không thao tác, khoá sau N lần sai, thời gian khoá, số ngày giữ lịch sử, email khi đăng nhập từ thiết bị mới.

# Phần mềm tự kiểm tra
- Không lưu chính sách giới hạn IP nếu nó chặn chính người đang lưu. Giới hạn IP được kiểm tra khi đăng nhập và ở mọi thao tác.
- Cột "Đạt chính sách" của mật khẩu xét ở lần đăng nhập gần nhất.
- Thời gian khoá = 0: tài khoản bị khoá đến khi quản trị mở.

# Lưu ý
! Tự đổi mật khẩu thì các phiên khác của mình bị kết thúc; quản trị đặt lại mật khẩu hoặc khoá tài khoản thì mọi phiên bị kết thúc.
- Chính sách phiên áp dụng cho phiên đăng nhập sau; riêng thời gian tự kết thúc khi không thao tác áp dụng ngay.
- Để mở trang mà không làm gì vẫn tính là không thao tác: việc chuông thông báo tự cập nhật mỗi phút không kéo dài phiên.
- Xuất tệp có thể ghi dấu "Xuất bởi… lúc…" lên tệp để truy vết khi bị lộ.

# Liên quan
[[sys/users]], [[sys/audit]], [[sys/mail]]
`;

g['sys/roles'] = `# Màn này dùng để làm gì
Khai vai trò (nhóm quyền) như Kế toán viên, Kế toán trưởng, Thủ kho, Giám đốc… và các quyền của từng vai trò. Người dùng được gán vai trò ở [[sys/users]].

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.

# Các bước thực hiện
1. Bấm "Thêm", khai Mã vai trò, Tên vai trò.
2. Chọn các quyền ở ô Quyền (xem, lập, ghi sổ chứng từ; sửa danh mục; xem báo cáo…).
3. Lưu. Nếu tổ hợp quyền vi phạm quy tắc xung đột quyền (ví dụ vừa lập vừa duyệt chi), phần mềm cảnh báo.
4. Gán vai trò cho người dùng ở [[sys/users]].

# Các ô / cột chính
- Mã vai trò: không sửa được sau khi tạo.
- Số người dùng: số người đang được gán vai trò.
- Mặc định: vai trò có sẵn của phần mềm.

# Lưu ý
- Vai trò có "Xem sổ sách, báo cáo" nên có thêm "Xem danh mục": thiếu quyền này thì báo cáo vẫn mở được nhưng ô lọc Tài khoản, Đối tượng, Mặt hàng, Kho để trống, không chọn được.
- Quyền xem báo cáo cụ thể (kể cả báo cáo lương bảo mật) cấp thêm ở [[report/settings]].
- Quy tắc xung đột quyền và việc chấp nhận rủi ro: [[sys/access-control]].
- Người có "Quản trị hệ thống" ở [[sys/users]] có mọi quyền, không phụ thuộc vai trò.

# Liên quan
[[sys/users]], [[sys/access-control]], [[report/settings]]
`;

g['sys/access-control'] = `# Màn này dùng để làm gì
Hai việc kiểm soát nội bộ: giới hạn phạm vi dữ liệu của từng người (theo kho, bộ phận, dự án) và theo dõi người dùng có quyền xung đột (tách bạch nhiệm vụ), kèm việc chấp nhận rủi ro có kiểm soát bù đắp.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.

# Các bước thực hiện
1. Thẻ "Phạm vi dữ liệu": chọn người dùng, bấm "Sửa phạm vi", chọn Kho, Bộ phận (mã thống kê), Dự án (vụ việc) được làm. "Bỏ giới hạn" để trả về xem toàn bộ.
2. Thẻ "Người dùng vi phạm xung đột quyền": lọc Chưa xử lý / Hết hạn / Đã chấp nhận.
3. Với từng vi phạm: hoặc sửa vai trò ở [[sys/roles]] / [[sys/users]], hoặc bấm "Chấp nhận rủi ro", khai Lý do, Biện pháp kiểm soát bù đắp, Hiệu lực đến.
4. Thẻ "Quy tắc xung đột quyền": bật / tắt, thêm quy tắc (hai quyền không nên cùng một người, mức rủi ro); có nút nạp lại bộ quy tắc mặc định.

# Phần mềm tự kiểm tra
- Không tự chấp nhận rủi ro cho chính mình.
- Chấp nhận hết hiệu lực thì vi phạm trở lại trạng thái "Hết hạn".

# Lưu ý
- Đơn vị có nhiều nhà máy: giao theo Nhà máy thì người dùng làm được với mọi kho của nhà máy, kể cả kho thêm sau.
! Phạm vi dữ liệu áp dụng cho đơn vị đang làm việc; để trống một chiều nghĩa là không giới hạn chiều đó. Chọn mã thống kê cha là gồm cả các mã con.
! Người bị giới hạn phạm vi chỉ dùng được phiếu thu / chi, phiếu kế toán, chứng từ mua / bán / kho, đơn hàng, đề nghị thu chi, tổng hợp tồn kho và thẻ kho. Sổ sách, báo cáo tài chính, thuế, giá thành và báo cáo toàn đơn vị chỉ dành cho người không bị giới hạn.
- Người chỉ bị giới hạn theo kho thì không lập được phiếu thu / chi, phiếu kế toán, đề nghị thu chi.
- "Thu hồi chấp nhận" khi biện pháp bù đắp không còn.

# Liên quan
[[sys/roles]], [[sys/users]], [[sys/audit]]
`;

g['sys/import'] = `# Màn này dùng để làm gì
Nhập danh mục và số dư đầu kỳ từ Excel khi bắt đầu dùng phần mềm: khách hàng / nhà cung cấp / nhân viên, kho, vị trí trong kho, nhóm hàng, mặt hàng, tài khoản ngân hàng, số dư đầu kỳ tài khoản, tồn kho đầu kỳ, công nợ đầu kỳ theo hoá đơn, danh sách NCC có rủi ro về thuế, TSCĐ / CCDC đầu kỳ.

# Trước khi bắt đầu
- Cần quyền sửa danh mục.
- Nên nhập theo đúng thứ tự trong danh sách (danh mục trước, số dư sau) vì loại sau dùng mã của loại trước.

# Các bước thực hiện
1. Chọn loại dữ liệu cần nhập.
2. Bấm "Tải tệp mẫu", điền dữ liệu đúng cột của mẫu.
3. Bấm "Chọn tệp Excel" rồi "Kiểm tra": phần mềm xem trước từng dòng là Thêm mới / Cập nhật / Bỏ qua / Lỗi.
4. Sửa các dòng lỗi trong tệp, kiểm tra lại đến khi hết lỗi.
5. Bấm "Nhập vào phần mềm".
6. Xem khung "Đối chiếu số dư đầu kỳ" để chắc số liệu khớp.

# Phần mềm tự kiểm tra
- Còn một dòng lỗi thì không ghi dòng nào.
- Tồn tối thiểu theo kho: mỗi dòng là một mặt hàng ở một kho; ghi cả hai số bằng 0 là bỏ khai kho đó.
- Đối chiếu số dư đầu kỳ: tổng Nợ = tổng Có; tồn kho khớp số dư tài khoản hàng tồn kho; TSCĐ / CCDC khớp 211, 212, 213, 214, 242; dở dang đầu kỳ khớp 154.

# Lưu ý
! "Thay toàn bộ số đã có" (với một số loại) xoá số cũ của loại đó rồi ghi số trong tệp — chỉ dùng khi chắc tệp đầy đủ.
- Mọi lần nhập (kể cả lần kiểm tra thử) được ghi ở [[sys/import-history]] (nút "Lịch sử").
- Nhập danh mục / số dư không hoàn tác được — sửa hoặc xoá trực tiếp ở danh mục.

# Liên quan
[[sys/import-history]], [[gl/opening]], [[tax/risky-suppliers]]
`;

g['sys/approval-rules'] = `# Màn này dùng để làm gì
Khai quy trình phê duyệt: loại chứng từ / đề nghị / đơn hàng nào, từ số tiền bao nhiêu thì phải qua những cấp duyệt nào trước khi ghi sổ hoặc thực hiện. Người duyệt làm việc ở [[overview/approvals]].

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Người duyệt phải có tài khoản đang hoạt động; nếu duyệt theo vai trò thì vai trò phải có người.

# Các bước thực hiện
1. Cách nhanh: bấm "Tạo quy trình mẫu", chọn người / vai trò cho Kế toán trưởng và Giám đốc, chọn các mẫu (chi tiền, đề nghị chi, đơn mua, báo giá / đơn bán lớn, phiếu kế toán). Bỏ tích "Dùng ngay" để xem lại, sửa ngưỡng rồi mới bật.
2. Hoặc bấm "Thêm quy trình", khai Tên, Áp dụng cho (Chứng từ / Đề nghị thu, chi / Đơn hàng, báo giá), các loại cần duyệt, Số tiền từ.
3. Khai các cấp duyệt (1–9 cấp): tên cấp, người duyệt và / hoặc vai trò, hạn mức của cấp.
4. Chọn tuỳ chọn tự động nếu cần, tích "Đang dùng", Lưu.

# Các ô / cột chính
- Các cấp duyệt: duyệt lần lượt từ cấp 1; một cấp có nhiều người / vai trò thì một người duyệt là xong cấp. Khoản không quá hạn mức của cấp thì duyệt xong ở cấp đó, không lên cấp trên.
- Tự ghi sổ khi duyệt xong: duyệt xong cấp cuối thì chứng từ nháp ghi sổ luôn. Hoá đơn bán vẫn kiểm hạn mức nợ ([[ar/credit]]); vượt ở chế độ chặn thì duyệt xong nhưng hoá đơn để nháp, phần mềm báo lý do.
- Tự gửi duyệt khi lưu: bấm Lưu / Ghi sổ là tự lưu nháp và gửi duyệt.
- Cấp mà người lập là người duyệt thì tự qua: ví dụ kế toán trưởng tự lập phiếu chi.
- Tự duyệt chứng từ định kỳ: chứng từ lập từ [[gl/recurring-vouchers]] đúng số tiền của mẫu được duyệt tự động.
- Đang chờ: số lần gửi duyệt đang chờ theo quy trình này.

# Phần mềm tự kiểm tra
- Tên tối đa 150 ký tự, có ít nhất một loại, số tiền không âm, 1–9 cấp, người duyệt phải đang hoạt động.
- Mẫu cảnh báo vai trò chưa có người — bật quy trình khi đó thì chứng từ không ai duyệt được.

# Lưu ý
! Chứng từ khớp quy trình (đúng loại, số tiền từ ngưỡng) phải duyệt đủ cấp mới ghi sổ được. Nhiều quy trình cùng khớp thì lấy quy trình có ngưỡng cao nhất.
- Sửa / xoá quy trình không ảnh hưởng lần gửi duyệt đang chờ: chúng duyệt tiếp theo các cấp đã ghi lúc gửi.
- Chưa có quy trình nào thì chứng từ ghi sổ không cần duyệt.

# Liên quan
[[overview/approvals]], [[overview/approval-delegations]], [[sys/approval-reminders]]
`;

g['sys/approval-reminders'] = `# Màn này dùng để làm gì
Tự gửi email nhắc người duyệt khi chứng từ chờ duyệt quá lâu ở một cấp, nhắc lại nhiều lần và báo lên người quản lý nếu vẫn chưa duyệt.

# Trước khi bắt đầu
- Đơn vị đã bật gửi thư ở [[sys/mail]]; người duyệt có email ở [[sys/users]].
- Đã có quy trình phê duyệt ở [[sys/approval-rules]].

# Các bước thực hiện
1. Tích "Bật".
2. Khai "Quá hạn sau N giờ" chờ ở một cấp.
3. Khai "Nhắc lại sau N giờ" và số lần nhắc tối đa mỗi cấp.
4. Khai "Báo lên sau N lần nhắc" và chọn người nhận (người có email); mỗi cấp chỉ báo lên một lần.
5. Đặt khung giờ gửi, tích "không gửi thứ Bảy, Chủ nhật" nếu cần. Lưu.

# Lưu ý
- Tác vụ nền kiểm tra mỗi 15 phút. Nút "Chạy ngay" chạy luôn, bỏ qua khung giờ gửi.
- Nhật ký cuối màn ghi 500 lần nhắc gần nhất.
- Người duyệt vắng mặt thì dùng [[overview/approval-delegations]] để uỷ quyền.

# Liên quan
[[sys/approval-rules]], [[overview/approvals]], [[sys/mail]]
`;

g['sys/mail'] = `# Màn này dùng để làm gì
Cấu hình máy chủ thư (SMTP) để phần mềm gửi email của đơn vị: gửi chứng từ, mã xác minh 2 lớp, nhắc duyệt, nhắc nợ, nhắc hoàn ứng, tóm tắt việc cần làm…

# Trước khi bắt đầu
- Lấy thông tin SMTP từ người quản trị thư của đơn vị: máy chủ, cổng, tài khoản.
- Người quản trị máy chủ đặt mật khẩu thư vào một biến môi trường trên máy chủ.

# Các bước thực hiện
1. Tích "Bật gửi thư".
2. Khai Máy chủ SMTP, Cổng, tích STARTTLS nếu dùng cổng 587.
3. Khai Tài khoản đăng nhập và tên "Biến môi trường chứa mật khẩu".
4. Khai Địa chỉ gửi và Tên người gửi.
5. Lưu rồi bấm gửi thử tới email của mình.
6. Chọn các thư tự động cần dùng (bên dưới).

# Các ô / cột chính
Thư tự động:
- Nhắc việc CRM quá hạn; báo lỗi khi lập chứng từ định kỳ.
- Nhắc khách nợ quá hạn (TK 131), nhắc lại sau N ngày (1–90); nhắc phải thu khác (TK 136 / 138).
- Nhắc nhà cung cấp giao hàng cho khoản đã trả trước (dư Nợ 331).
- Nhắc nhân viên hoàn ứng (TK 141).
- Tóm tắt Việc cần làm mỗi sáng (thứ 2 – thứ 7, chọn giờ 5–11).

# Lưu ý
! Mật khẩu thư không lưu trong CSDL — chỉ lưu tên biến môi trường. Không gửi được thì kiểm tra biến môi trường trên máy chủ.
- Nhật ký gửi ở cuối màn cho biết thư nào đã gửi / lỗi.
- Hạn hoàn ứng, hạn giao hàng mặc định khai ở [[sys/settings]].

# Liên quan
[[sys/sms]], [[sys/approval-reminders]], [[sys/settings]]
`;

g['sys/sms'] = `# Màn này dùng để làm gì
Cấu hình gửi tin nhắn SMS hoặc Zalo ZNS cho khách hàng: nhắc nợ quá hạn tự động, chiến dịch chăm sóc ([[crm/campaigns]]).

# Trước khi bắt đầu
- Đã ký hợp đồng với nhà cung cấp dịch vụ tin nhắn, có địa chỉ API, token, tên thương hiệu (brandname) hoặc mẫu tin ZNS đã duyệt.
- Người quản trị máy chủ đặt token vào một biến môi trường trên máy chủ.

# Các bước thực hiện
1. Tích "Bật", chọn Nhà cung cấp: "Cổng SMS qua HTTP" hoặc "Zalo ZNS (mẫu tin đã duyệt)".
2. Khai Endpoint, tên "Biến môi trường chứa token", tiêu đề xác thực và kiểu.
3. Khai Tên người gửi (brandname, tối đa 30 ký tự), dạng số điện thoại nhà cung cấp yêu cầu.
4. Với cổng HTTP: khai Mẫu thân JSON, dùng các biến {{to}}, {{text}}, {{sender}}.
5. Đặt khung giờ gửi tự động và giới hạn số tin mỗi ngày.
6. Bật nhắc nợ quá hạn qua tin nhắn nếu cần: số ngày nhắc lại, mã mẫu ZNS hoặc nội dung (tối đa 480 ký tự).
7. Lưu rồi bấm "Gửi thử" tới số của mình.

# Lưu ý
! Token không lưu trong CSDL — chỉ lưu tên biến môi trường.
- Tin quảng cáo chỉ gửi cho khách đã đồng ý nhận; chiến dịch tự tạm dừng khi thiếu cấu hình.
- Nhật ký cuối màn ghi 500 tin gần nhất (thành công / lỗi).

# Liên quan
[[sys/mail]], [[crm/campaigns]]
`;

g['sys/api-keys'] = `# Màn này dùng để làm gì
Tạo khoá API cho phần mềm khác gọi vào ERP — chủ yếu để phần mềm nhân sự (HRM) gửi bảng lương, chi phí nhân sự sang phân hệ Tiền lương.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.

# Các bước thực hiện
1. Bấm "Tạo khoá", khai Tên khoá (ví dụ "HRM").
2. Chép khoá vừa tạo và dán vào cấu hình của phần mềm gọi sang.
3. Phần mềm gọi sang gửi khoá ở tiêu đề X-Api-Key; bảng lương gửi tới địa chỉ /api/integrations/payroll.
4. Khoá bị lộ hoặc không dùng nữa: mở menu của dòng khoá, chọn "Thu hồi khoá" — hệ thống đang dùng khoá đó sẽ không gửi được nữa.

# Các ô / cột chính
- Khoá (đầu): vài ký tự đầu để nhận ra khoá.
- Hiệu lực: khoá đã thu hồi thì không dùng được nữa.
- Dùng lần cuối: lần gần nhất khoá được dùng — khoá lâu không dùng nên thu hồi.

# Lưu ý
! Khoá chỉ hiện một lần lúc tạo; phần mềm chỉ lưu mã băm nên không xem lại được. Mất khoá thì tạo khoá mới và thu hồi khoá cũ.
- Bảng lương nhận về xem ở [[payroll/batches]]; nhật ký các lần gọi API ở [[sys/integrations]].

# Liên quan
[[payroll/batches]], [[sys/integrations]]
`;

g['sys/integrations'] = `# Màn này dùng để làm gì
Gửi thông báo tự động (webhook) sang hệ thống khác khi dữ liệu ERP thay đổi, theo dõi các lần gửi, và xem nhật ký các lần phần mềm khác gọi API vào ERP.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Hệ thống nhận cần một địa chỉ HTTPS nhận yêu cầu POST.

# Các bước thực hiện
1. Thẻ "Webhook": bấm thêm, khai Tên, Địa chỉ nhận, chọn Sự kiện cần gửi.
2. Nếu cần ký: người quản trị máy chủ đặt khoá ký vào biến môi trường; khai tên biến ở "Biến môi trường chứa khoá ký".
3. Tích "Bật", lưu, bấm "Gửi thử".
4. Thẻ "Lần gửi": xem kết quả; lần lỗi có thể bấm "Gửi lại".
5. Thẻ "Nhật ký gọi API": xem đường dẫn, mã kết quả, thời gian, IP của các lần gọi vào.

# Các ô / cột chính
- Mỗi lần gửi là HTTP POST nội dung JSON, kèm tiêu đề X-Erp-Event, X-Erp-Delivery, X-Erp-Timestamp.
- Có khoá ký: thêm X-Erp-Signature = sha256= HMAC-SHA256 của chuỗi "timestamp.nội dung" — bên nhận tính lại để xác thực.

# Phần mềm tự kiểm tra
- Bên nhận trả mã 2xx là thành công; lỗi thì gửi lại sau 1 phút, 5 phút, 30 phút, 2 giờ, 6 giờ.

# Lưu ý
! Khoá ký không lưu trong CSDL — chỉ lưu tên biến môi trường.
- Tắt webhook thì các lần gửi đang chờ bị bỏ.
- Nhật ký API không ghi nội dung yêu cầu.

# Liên quan
[[sys/api-keys]], [[sys/change-log]]
`;

g['sys/issues'] = `# Màn này dùng để làm gì
Danh sách phiếu góp ý / báo lỗi / hỏi cách dùng mà người dùng gửi từ các màn hình, để quản trị theo dõi, trả lời và xử lý.

# Trước khi bắt đầu
- Người dùng thường thấy các phiếu mình gửi. Người có quyền quản lý phiếu thấy thêm phiếu của cả đơn vị (nút "Cả đơn vị" / "Tôi gửi") và đổi được trạng thái, mức ưu tiên, người xử lý.

# Các bước thực hiện
1. Gửi phiếu mới: ở màn đang vướng, bấm nút Góp ý / báo lỗi cạnh nút "?". Phiếu tự kèm tên màn (và mã lỗi nếu gửi từ thông báo lỗi).
2. Ở màn này, bấm một phiếu để xem chi tiết (người quản lý chọn "Cả đơn vị" hoặc "Tôi gửi").
3. Trả lời trong phiếu.
4. Quản trị: đổi Trạng thái, Mức ưu tiên, Người xử lý.
5. Người gửi: "Đóng phiếu" khi đã xong, hoặc "Mở lại" nếu chưa ổn.

# Các ô / cột chính
- Loại: Báo lỗi / Hỏi cách dùng / Đề xuất.
- Trạng thái: Mới / Đang xử lý / Đã xử lý / Đã đóng.
- Mức ưu tiên: Thấp / Bình thường / Cao.

# Phần mềm tự kiểm tra
- Tiêu đề 1–200 ký tự, nội dung 1–10.000 ký tự.

# Lưu ý
- Lỗi kỹ thuật (mã lỗi) được ghi tự động ở [[sys/error-log]] — ghi mã lỗi vào phiếu giúp tra nhanh.
- Thông tin hotline, email hỗ trợ: [[sys/support]].

# Liên quan
[[sys/error-log]], [[sys/support]]
`;

g['sys/personal-data'] = `# Màn này dùng để làm gì
Hỗ trợ tuân thủ quy định bảo vệ dữ liệu cá nhân: ghi nhận và xử lý yêu cầu của chủ thể dữ liệu (khách hàng, nhân viên…), tra cứu dữ liệu đang lưu về một người, xuất hoặc ẩn danh dữ liệu đó.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Khai người phụ trách và số ngày trả lời ở thẻ "Người phụ trách & thời hạn".

# Các bước thực hiện
1. Thẻ "Yêu cầu của chủ thể": thêm yêu cầu khi nhận được, chọn Loại, ngày nhận, đối tượng, nội dung.
2. Thẻ "Tra cứu / ẩn danh đối tượng": chọn đối tượng để xem dữ liệu đang lưu ở từng bảng.
3. Yêu cầu xem / cung cấp: bấm "Xuất dữ liệu (JSON)" và gửi cho chủ thể.
4. Yêu cầu xoá: chọn các trường cần ẩn danh (Điện thoại, Email, Địa chỉ, Người liên hệ, Số CCCD / hộ chiếu) và thực hiện.
5. Cập nhật trạng thái yêu cầu, ghi kết quả xử lý.

# Các ô / cột chính
- Loại: Xem / cung cấp dữ liệu, Sửa, Xoá, Hạn chế xử lý, Phản đối xử lý, Rút lại đồng ý, Khác.
- Trạng thái: Mới nhận / Đang xử lý / Đã xử lý / Từ chối.
- Hạn: ngày nhận + số ngày trả lời khai ở thẻ cài đặt; chưa khai thì không có hạn.

# Lưu ý
! Ẩn danh không xoá tên, mã số thuế và các chứng từ đã lập — đó là dữ liệu kế toán phải lưu trữ theo luật.
- Số ngày trả lời và đầu mối do đơn vị tự xác định theo quy định hiện hành; phần mềm không tự đặt.
- Đồng ý nhận tin tiếp thị của khách quản lý ở phân hệ CRM ([[crm/campaigns]]).

# Liên quan
[[ar/customers]], [[crm/campaigns]], [[sys/change-log]]
`;

g['sys/settings'] = `# Màn này dùng để làm gì
Các tuỳ chọn nghiệp vụ của đơn vị đang làm việc: kỳ kê khai thuế, ngưỡng soát xét, cách hạch toán chênh lệch tỷ giá, hạn hoàn ứng, đối chiếu hoá đơn với đơn mua, kiểm tra chất lượng, số lô tự sinh, chiết khấu theo doanh số, hạn mức tệp đính kèm, ngày lễ.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Thông tin chung của đơn vị (tên, mã số thuế, người ký) khai ở [[sys/companies]].

# Các bước thực hiện
1. Đi lần lượt từng nhóm, sửa các ô cần thiết.
2. Lưu. Thay đổi áp dụng cho các nghiệp vụ lập sau đó.

# Các ô / cột chính
- Thuế: kỳ kê khai GTGT theo tháng / quý; thuế suất TNDN; tỷ lệ tối thiểu TNDN tạm nộp 4 quý; thuế nhà thầu nước ngoài khai từng lần phát sinh hay đã đăng ký theo tháng (quyết định hạn nộp ở [[tax/payments]]); ngưỡng phải thanh toán không dùng tiền mặt.
- Soát xét chứng từ: ngưỡng "chi tiền mặt lớn", số ngày "chứng từ nháp tồn lâu" dùng ở [[ai/anomalies]].
- Ngoại tệ: cách dùng tỷ giá giao dịch / tỷ giá ghi sổ, ghi chênh lệch vào 515 / 635; nút tính lại tỷ giá ghi sổ.
- Tiền lương: ngày trả lương.
- Tạm ứng, trả trước: hạn hoàn ứng mặc định; hạn giao hàng cho khoản trả trước nhà cung cấp; hạn cho khoản khách trả trước; số ngày báo trước lô sắp hết hạn.
- Đối chiếu hoá đơn mua với đơn mua: chặn thanh toán khi lệch, dung sai giá / số lượng (%).
- Khả năng đáp ứng đơn bán: bật kiểm tra, số ngày nhắc.
- Kiểm tra chất lượng khi nhập: loại chứng từ cần kiểm; hàng chờ kiểm có tính là đủ hàng không.
- Vật tư vượt định mức khi tính giá thành: nhập % vượt còn coi là bình thường. Vật tư của lệnh sản xuất vượt quá mức này thì [[costing/run]] nêu tên và gợi ý số tiền ghi thẳng giá vốn. Để trống là không gợi ý, nhập 0 là vượt thì nêu.
- Giờ công vượt giờ chuẩn còn coi là bình thường (%): giờ công báo cáo công đoạn vượt giờ chuẩn quá mức này thì [[costing/run]] gợi ý phần tiền 622 ghi thẳng giá vốn. Để trống: không gợi ý.
- Nhập kho thành phẩm sản xuất: tích Nhập kho ngay khi báo hoàn thành lệnh sản xuất để bán, giao được hàng ngay trong tháng theo giá tạm tính; Giá tạm tính gợi ý chọn lấy giá thành định mức ([[costing/standard-costs]]) hay giá thành tháng gần nhất trước. Không tích thì thành phẩm vào kho ngày cuối tháng ở [[costing/run]]. Nên đổi vào đầu tháng.
- Số lô tự sinh: tiền tố, phần ngày, số chữ số.
- Chiết khấu thương mại theo doanh số: tài khoản quyết toán, tài khoản trích trước Nợ / Có.
- Tệp đính kèm: hạn mức dung lượng (MB) của đơn vị.
- Ngày lễ, ngày nghỉ: hạn nộp thuế rơi vào ngày này được lùi sang ngày làm việc kế tiếp.

# Lưu ý
! Các giá trị theo quy định (thuế suất, ngưỡng…) phải đối chiếu với văn bản hiện hành — phần mềm không tự cập nhật. Theo dõi ở [[sys/legal-params]].
- Ngày lễ dùng cho [[tax/calendar]]; khai đủ ngày nghỉ bù theo thông báo hằng năm.

# Liên quan
[[sys/companies]], [[sys/legal-params]], [[tax/calendar]], [[sys/attachments]]
`;

g['sys/support'] = `# Màn này dùng để làm gì
Khai thông tin hỗ trợ dùng chung mọi đơn vị: hotline, giờ hỗ trợ, email hỗ trợ và đường dẫn hướng dẫn sử dụng. Thông tin hiện ở thanh trạng thái cuối màn hình và ở trang đăng nhập, để cả người chưa đăng nhập được vẫn biết gọi ai.

# Trước khi bắt đầu
- Chỉ tài khoản quản trị hệ thống sửa được.

# Các bước thực hiện
1. Khai Hotline (tối đa 30 ký tự) — bấm vào là gọi được trên điện thoại.
2. Khai Ghi chú giờ hỗ trợ, ví dụ "8h–17h30, thứ 2 – thứ 6".
3. Khai Email hỗ trợ.
4. Khai Link hướng dẫn sử dụng và Tên hiển thị của link.
5. Bấm "Lưu".

# Lưu ý
- Ô nào để trống thì không hiện.
- Câu hỏi trong phần mềm nên gửi qua nút Góp ý / báo lỗi để theo dõi ở [[sys/issues]].

# Liên quan
[[sys/issues]]
`;

g['sys/audit'] = `# Màn này dùng để làm gì
Nhật ký hệ thống: ai làm thao tác gì, lúc nào, trên đối tượng nào — đăng nhập, đăng nhập sai, thêm / sửa / xoá, ghi sổ / bỏ ghi sổ, chạy / huỷ chạy cuối kỳ, xuất dữ liệu, sao lưu… Dùng để kiểm tra, truy vết khi có sai sót.

# Trước khi bắt đầu
- Cần quyền quản trị.

# Các bước thực hiện
1. Chọn khoảng ngày Từ – đến.
2. Lọc theo Thao tác, Đối tượng; gõ ô Tìm (số chứng từ, tên, IP…), nhấn Enter.
3. Xem bảng chi tiết; bảng tổng hợp theo người dùng cho biết số thao tác, số lần đăng nhập, số lần sai mật khẩu.
4. Xuất Excel khi cần lưu hồ sơ.

# Các ô / cột chính
- Thao tác: tô đỏ các dòng Đăng nhập sai, Đăng nhập tài khoản khoá, Xoá.
- Đối tượng / Mã: loại và mã bản ghi bị tác động.
- Chi tiết: nội dung thao tác (số chứng từ, số tiền…).

# Lưu ý
- Kết quả nhiều thì chỉ hiện các dòng mới nhất — thu hẹp khoảng ngày.
- Muốn biết trường nào đổi từ giá trị nào sang giá trị nào: [[sys/change-log]].

# Liên quan
[[sys/change-log]], [[sys/login-sessions]]
`;

g['sys/change-log'] = `# Màn này dùng để làm gì
Nhật ký thay đổi dữ liệu theo từng trường: ai sửa, lúc nào, trường nào, giá trị cũ → giá trị mới — cho danh mục, cấu hình và chứng từ. Bổ sung cho [[sys/audit]] khi cần biết chính xác đã đổi gì.

# Trước khi bắt đầu
- Cần quyền quản trị.

# Các bước thực hiện
1. Chọn khoảng ngày, lọc Loại dữ liệu, Người dùng, Thao tác (Thêm / Sửa / Xoá).
2. Gõ giá trị hoặc mã bản ghi vào ô tìm.
3. Xem từng thay đổi: giá trị cũ và mới.
4. Cấu hình giữ: khai số năm giữ (0 = giữ mãi), Lưu; "Xoá quá hạn" để xoá ngay các dòng quá số năm.

# Lưu ý
! Xoá quá hạn không khôi phục được — đặt số năm giữ phù hợp thời hạn lưu trữ tài liệu kế toán của đơn vị.
- Kết quả nhiều thì chỉ hiện các thay đổi gần nhất — thu hẹp bộ lọc.
- Webhook ở [[sys/integrations]] lấy sự kiện từ nhật ký này.

# Liên quan
[[sys/audit]], [[sys/integrations]]
`;

g['sys/error-log'] = `# Màn này dùng để làm gì
Nhật ký lỗi kỹ thuật của hệ thống — lỗi API, lỗi tiến trình nền, lỗi trình duyệt — gom theo nhóm cùng nguyên nhân, kèm phân tích nhanh, gợi ý bằng AI và email báo quản trị.

# Trước khi bắt đầu
- Cần quyền quản trị. Phân tích bằng AI cần quyền quản trị AI.

# Các bước thực hiện
1. Mặc định lọc "Chưa xử lý xong"; lọc thêm theo loại lỗi, khoảng ngày, nội dung / vị trí / mã lỗi.
2. Bấm một nhóm lỗi để xem: loại lỗi, vị trí, số lần, lần đầu / lần cuối, "Phân tích nhanh" (nguyên nhân, cách xử lý).
3. Cần gợi ý thêm: bấm "Phân tích bằng AI".
4. Bấm một lần lỗi để xem chi tiết (người dùng, đơn vị, yêu cầu, IP).
5. Đổi trạng thái (Mới / Đã xem / Đã sửa / Bỏ qua), ghi chú xử lý, Lưu.
6. Nút "Cấu hình": số ngày giữ (0 = giữ mãi), gửi email khi có lỗi mới, email nhận, đơn vị dùng cấu hình thư, khoảng cách tối thiểu giữa hai thư; "Gửi thử", "Xoá quá hạn", "Tạo lỗi thử".

# Phần mềm tự kiểm tra
- Nhóm "Đã sửa" mà lỗi xuất hiện lại thì tự mở lại (Mới), gắn nhãn "lặp lại sau khi sửa" và báo email.
- Lỗi mới trong khoảng cách tối thiểu được gộp vào một thư.

# Lưu ý
- Khi gửi phân tích AI, thông tin lỗi được che dữ liệu nhạy cảm theo chính sách ở [[ai/admin]].
- Email nhận để trống thì gửi cho người dùng quản trị có email.
- Chỉ hiện 500 nhóm lỗi gần nhất — thu hẹp bộ lọc khi cần.

# Liên quan
[[sys/ops]], [[sys/issues]], [[ai/admin]]
`;

g['sys/ops'] = `# Màn này dùng để làm gì
Theo dõi vận hành hệ thống ở một chỗ: tác vụ nền, sao lưu CSDL, khôi phục thử, ổ đĩa, lỗi hệ thống; tự cảnh báo qua email khi có mục cần xử lý.

# Trước khi bắt đầu
- Cần quyền quản trị hệ thống.
- Sao lưu và khôi phục thử do script trên máy chủ chạy (deploy/backup-db.sh, deploy/restore-drill.sh) — xem nút "Hướng dẫn cài đặt".

# Các bước thực hiện
1. Xem dòng tổng: "Hệ thống vận hành ổn" hoặc số mục cần xử lý (bao nhiêu nghiêm trọng).
2. Bảng "Tác vụ nền": xem trạng thái, lần chạy cuối, kết quả. "Chạy ngay" để chạy một tác vụ; "Lịch sử" để xem các lần chạy; nút điều khiển để tạm dừng chạy theo lịch hoặc đặt chu kỳ riêng (có lý do).
3. Bảng "Sao lưu CSDL": kiểm tra bản sao lưu gần nhất, dung lượng, đã chép ra ngoài chưa.
4. Bảng "Khôi phục thử": kết quả khôi phục vào CSDL tạm, so số dòng và mã băm tệp.
5. Bảng ổ đĩa: % còn trống của các thư mục máy chủ.
6. Nút "Ngưỡng & email": đặt tuổi tối đa bản sao lưu, bắt buộc chép ra ngoài, chu kỳ khôi phục thử, ngưỡng lỗi 24 giờ, % ổ trống tối thiểu, số lần lỗi liên tiếp của tác vụ, email nhận và chu kỳ nhắc lại.
7. "Kiểm tra ngay" để cập nhật cảnh báo không chờ lần kiểm tra tự động.

# Các ô / cột chính
- Trạng thái tác vụ: Ổn / Đang chạy / Chạy quá lâu / Lỗi / Quá hạn / Tạm dừng / Tắt / Chờ chạy.
- Tắt: tác vụ tắt trong cấu hình máy chủ, không bật được ở đây.

# Lưu ý
! Không có bản sao lưu gần đây hoặc chưa từng khôi phục thử là rủi ro mất dữ liệu — xử lý ngay khi có cảnh báo.
- Tạm dừng tác vụ vẫn chạy tay được; bỏ tạm dừng thì tác vụ chạy ngay.
- Ổ của máy chủ CSDL (nếu khác máy) không đo được ở đây; script sao lưu ghi % trống của ổ chứa bản sao lưu.

# Liên quan
[[sys/error-log]], [[sys/backup]], [[sys/attachments]]
`;

g['sys/import-history'] = `# Màn này dùng để làm gì
Lịch sử mọi lần nhập dữ liệu của đơn vị — danh mục, số dư đầu kỳ, chứng từ, hoá đơn, sao kê: ai nhập, lúc nào, kết quả, tệp gốc. Tải lại tệp gốc và hoàn tác lần nhập chứng từ khi nhập nhầm.

# Trước khi bắt đầu
- Cần quyền quản trị.

# Các bước thực hiện
1. Lọc theo loại nhập, người nhập, kết quả, ghi thật / kiểm tra thử, khoảng ngày; tìm theo tên tệp, thông báo, mã lỗi.
2. Bấm một dòng để xem chi tiết: tham số, các lỗi / cảnh báo, danh sách chứng từ đã tạo.
3. Bấm "Tải tệp gốc" để lấy lại tệp đã nhập.
4. Nhập nhầm chứng từ / hoá đơn / sao kê: bấm "Hoàn tác" để xoá các bản ghi do lần nhập đó tạo ra.
5. Nút "Cấu hình lưu tệp": số ngày giữ tệp gốc, số ngày giữ dòng lịch sử (trống = mãi), không lưu tệp lớn hơn N MB, có lưu tệp của lần kiểm tra thử không.

# Các ô / cột chính
- Kết quả: Thành công / Một phần / Có lỗi / Bị từ chối / Đã hoàn tác.

# Phần mềm tự kiểm tra
- Hoàn tác xoá qua đúng các kiểm tra như xoá tay (kỳ khoá sổ, phạm vi dữ liệu, chứng từ đang được dùng…). Chứng từ đã sửa hoặc ghi sổ lại sau khi nhập được bỏ qua và báo lại.

# Lưu ý
- Nhập danh mục / số dư đầu kỳ không hoàn tác được — sửa hoặc xoá trực tiếp ở danh mục.
- Lần ghi và lần bị từ chối luôn lưu tệp; hoá đơn XML luôn lưu tệp vì là chứng từ gốc. Tệp hết hạn bị xoá, dòng lịch sử vẫn giữ.

# Liên quan
[[sys/import]], [[sys/attachments]]
`;

g['sys/attachments'] = `# Màn này dùng để làm gì
Xem dung lượng tệp đính kèm của đơn vị so với hạn mức: theo nơi gắn tệp, theo loại chứng từ, theo tháng tải lên, 50 tệp lớn nhất — để dọn tệp thừa và lên kế hoạch dung lượng.

# Trước khi bắt đầu
- Cần quyền xem chứng từ. Bảng từng đơn vị và việc chuyển nơi lưu chỉ quản trị hệ thống thấy.

# Các bước thực hiện
1. Xem các ô tổng: số tệp, dung lượng / hạn mức, tệp đang giữ tạm, cỡ CSDL.
2. Xem bảng theo nơi gắn, theo loại chứng từ, theo tháng để biết dung lượng tăng ở đâu.
3. Ở bảng 50 tệp lớn nhất: bấm đúp để mở danh sách tệp của nơi gắn (xem, tải, xoá) hoặc mở chứng từ.
4. Quản trị: nếu còn tệp cũ lưu trong CSDL, bấm nút chuyển tệp ra thư mục / kho lưu trữ của máy chủ.

# Các ô / cột chính
- Dung lượng / hạn mức: ô chuyển cảnh báo khi dùng từ 90% hạn mức. Hạn mức khai ở [[sys/settings]].
- Đang giữ tạm: tệp của gói hoá đơn đã nhập nhưng chưa lập chứng từ.

# Lưu ý
- Mỗi tệp có giới hạn dung lượng; tệp lớn nên nén PDF hoặc giảm độ phân giải ảnh trước khi đính kèm.
! Tệp lưu ở thư mục máy chủ thì phải sao lưu cả thư mục đó cùng CSDL.

# Liên quan
[[sys/settings]], [[sys/ops]], [[sys/backup]]
`;

g['sys/backup'] = `# Màn này dùng để làm gì
Tải về một tệp Excel chứa toàn bộ dữ liệu kế toán của đơn vị đang chọn — để lưu trữ, đối chiếu hoặc chuyển sang phần mềm khác.

# Trước khi bắt đầu
- Chỉ quản trị hệ thống tải được.

# Các bước thực hiện
1. Chọn đúng đơn vị cần sao lưu ở thanh trên cùng.
2. Bấm "Tải tệp sao lưu", chờ phần mềm tạo tệp.
3. Cất tệp ở nơi an toàn.

# Các ô / cột chính
Tệp gồm:
- Hệ thống tài khoản, đối tượng (khách hàng, nhà cung cấp, nhân viên), mặt hàng, kho, vụ việc.
- Số dư đầu kỳ, tồn kho đầu kỳ.
- Chứng từ, bút toán từng dòng, dòng hàng của chứng từ mua / bán / kho.

# Lưu ý
! Tệp chứa dữ liệu nhạy cảm của đơn vị; mỗi lần tải đều ghi vào [[sys/audit]].
! Đây là bản xuất để lưu trữ, không thay thế sao lưu CSDL định kỳ trên máy chủ — theo dõi sao lưu CSDL ở [[sys/ops]].

# Liên quan
[[sys/ops]], [[sys/audit]]
`;

export default g;
