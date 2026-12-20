/** Hướng dẫn chuẩn — phân hệ Tồn kho (inventory/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['inventory/flow'] = `# Màn này dùng để làm gì
Sơ đồ quy trình của phân hệ Tồn kho: nhập kho → xuất, chuyển kho → kiểm kê, sắp xếp vị trí → cuối kỳ tính giá xuất kho → xem tổng hợp nhập xuất tồn. Bấm vào một ô để mở màn tương ứng; ô mờ là màn bạn chưa được cấp quyền.

# Các bước thực hiện
1. Đầu kỳ: khai [[inventory/warehouses]], [[inventory/item-groups]], [[inventory/items]], rồi nhập số tồn ở [[inventory/opening]].
2. Nhập kho: [[inventory/receipts]] cho hàng nhập không qua hoá đơn mua. Hàng mua có hoá đơn nhập ở [[purchase/invoices]] — hoá đơn mua đã ghi nhập kho, không lập thêm phiếu nhập.
3. Xuất, chuyển kho: [[inventory/issues]], [[inventory/transfers]]. Xuất nguyên vật liệu theo lệnh: [[inventory/production-orders]]. Ghép linh kiện thành hàng hoặc tháo hàng ra linh kiện: [[inventory/assembly]].
4. Kiểm kê, vị trí: [[inventory/stocktakes]] (xử lý thừa, thiếu), [[inventory/bin-moves]] (chuyển hàng giữa các ngăn, kệ trong cùng kho).
5. Tính giá xuất: cuối tháng chạy [[inventory/recalc-cost]] để giá vốn các phiếu xuất lấy theo phương pháp của đơn vị, sau khi đã nhập đủ chứng từ trong tháng.

# Báo cáo, sổ sách
- Tồn kho: [[inventory/stock-summary]], [[inventory/by-warehouse]], [[inventory/stock-by-account]], [[inventory/bin-stock]].
- Chi tiết một mặt hàng: [[inventory/item-ledger]].
- Theo dõi hàng: [[inventory/lot-expiry]], [[inventory/slow-moving]], [[inventory/charts]].

# Danh mục, khai báo
- [[inventory/items]], [[inventory/item-groups]], [[inventory/warehouses]], [[inventory/bins]].
- Nhập nhiều phiếu kho một lần từ Excel: [[inventory/excel-import]].

# Lưu ý
! Chạy tính giá xuất kho khi còn thiếu phiếu nhập thì giá vốn chưa đúng; nhập bổ sung xong phải chạy lại trước khi khoá sổ ở [[gl/periods]].
- Các nghiệp vụ không có trên sơ đồ, mở từ menu: [[inventory/subcontract]] (giao nguyên vật liệu cho bên ngoài gia công), [[inventory/cycle-count]] (đếm luân phiên theo nhóm ABC), [[inventory/quality]] (kiểm tra chất lượng khi nhập), [[inventory/recalls]] (thu hồi lô), [[inventory/serials]] và [[inventory/lot-trace]] (tra cứu serial, truy vết lô).
- Quy trình mua hàng: [[purchase/flow]].`;

g['inventory/receipts'] = `# Màn này dùng để làm gì
Lập, sửa, ghi sổ và in phiếu nhập kho (NK) cho hàng nhập không qua hoá đơn mua: thành phẩm, nguyên vật liệu thừa nhập lại, hàng nhận góp vốn, hàng thừa… Khi ghi sổ, phiếu làm tăng tồn kho và ghi Nợ TK kho / Có TK đối ứng. Màn cũng hiện các phiếu nhập phần mềm tự lập từ kiểm kê, lắp ráp, gia công ngoài, tính giá thành.

# Trước khi bắt đầu
- Mặt hàng có theo dõi kho: [[inventory/items]]; kho: [[inventory/warehouses]]; ngăn, kệ nếu dùng: [[inventory/bins]].
- Hàng mua có hoá đơn nhập ở [[purchase/invoices]], không nhập ở đây.
- Có phiếu giấy: chụp ảnh rồi nhập ở [[inventory/receipt-scans]].
- Số tồn có trước ngày bắt đầu sử dụng phần mềm nhập ở [[inventory/opening]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm phiếu nhập
1. Bấm Mới. Chọn Đối tượng nếu có (không bắt buộc), ghi Người giao / nhận, Diễn giải.
2. Chọn TK Có (đối ứng), mặc định 154. Nếu nhập lại vật tư thừa của lệnh sản xuất: chọn 621 và chọn Lệnh sản xuất.
Nhập phụ phẩm, phế liệu từ sản xuất: chọn 154, chọn Lệnh sản xuất và đánh dấu Thu hồi phụ phẩm, phế liệu. Nhanh nhất là bấm Nhập thu hồi ở [[costing/production-orders]].
3. Kiểm tra Ngày chứng từ, Ngày hạch toán, Kho mặc định cho dòng mới. Số chứng từ để trống thì tự cấp.
4. Nhập từng dòng: Mặt hàng, Kho, Vị trí (nếu kho có khai ngăn kệ), Số lượng và đơn vị, Đơn giá.
5. Mặt hàng theo dõi lô, hạn dùng: ghi Số lô, Hạn dùng. Mặt hàng theo dõi serial: bấm nút serial trên dòng, ghi đủ số serial.
6. Đính kèm tệp nếu cần. Bấm Lưu và ghi sổ (Ctrl+S), Ghi sổ và in hoặc Lưu nháp.

# Sửa, xoá, sao chép, in
- Chọn phiếu rồi dùng các nút Sửa, Xoá, Sao chép, Ghi sổ / Bỏ ghi sổ, In; bấm chuột phải cũng có các lệnh này.
- Bản sao lấy ngày hôm nay, số mới và không chép serial.
- Thẻ Bút toán ở dưới hiện bút toán của phiếu; phiếu nháp hiện bút toán dự kiến, chưa vào sổ và kho.

# Các ô / cột chính
- Đơn giá: gợi ý theo giá mua của mặt hàng, sửa được. Thành tiền là giá trị ghi vào kho.
- Số lô: mặt hàng theo dõi lô để trống thì tự sinh theo mẫu ở Tuỳ chọn đơn vị. Hạn dùng bắt buộc với mặt hàng theo dõi hạn dùng.
- Lệnh sản xuất, Lệnh bảo trì: gắn phiếu với lệnh; mỗi phiếu chỉ gắn một trong hai.
- Thu hồi phụ phẩm, phế liệu: chỉ hiện khi TK Có là 154. Đánh dấu thì giá trị phiếu trừ vào chi phí nguyên vật liệu khi tính giá thành, hàng không bị tính là thành phẩm hoàn thành.
- Vụ việc, Mã thống kê, Khoản mục phí: để phân tích bút toán; mã thống kê và khoản mục phí chỉ hiện khi đã khai danh mục.

# Hạch toán phần mềm tự sinh
- Nợ TK kho / Có TK đối ứng theo thành tiền từng dòng.
- TK kho lấy TK riêng của kho; kho không khai TK riêng thì lấy TK kho của mặt hàng (vật tư 152, công cụ 153, thành phẩm 155, hàng hoá 1561).

# Phần mềm tự kiểm tra
- Kỳ chưa khoá sổ; ngày hạch toán không trước ngày bắt đầu sử dụng.
- Ít nhất một dòng, tối đa 500 dòng; số lượng lớn hơn 0, tối đa 3 số lẻ; đơn giá không âm, tối đa 2 số lẻ; không dùng mặt hàng dịch vụ.
- Kho bắt buộc ghi vị trí thì dòng phải có vị trí; ngăn kệ bật chặn sức chứa thì không nhập vượt.
- TK đối ứng là tài khoản chi tiết đang dùng; TK theo dõi đối tượng thì phải chọn đối tượng.
- Bỏ ghi sổ hoặc xoá phiếu mà làm tồn kho âm thì bị chặn.

# Lưu ý
! Tính giá thành theo vụ việc: ghi Vụ việc trên dòng phiếu thu hồi, thiếu thì giá trị thu hồi không trừ vào vụ việc nào. Ghi thêm phiếu sau khi đã tính giá thành thì phải tính lại tháng đó.
! Phiếu do tính giá thành, lắp ráp, gia công ngoài, xử lý kiểm tra chất lượng lập thì chỉ sửa, xoá từ màn đã lập ra nó. Dòng nhập đã được chứng từ khác dùng (chi phí mua, xuất đích danh) cũng không sửa, xoá được.
- Mặt hàng đánh dấu kiểm tra chất lượng khi nhập: hàng nhập từ nhà cung cấp hoặc theo lệnh sản xuất có thể bị giữ, chưa xuất được cho đến khi kết luận ở [[inventory/quality]].
- Phiếu thuộc quy trình phê duyệt ở [[sys/approval-rules]] phải được duyệt mới ghi sổ.

# Liên quan
- [[inventory/issues]], [[inventory/excel-import]], [[inventory/stock-summary]], [[inventory/item-ledger]], [[costing/run]].`;

g['inventory/receipt-scans'] = `# Màn này dùng để làm gì
Nhập kho từ ảnh chụp hoặc bản quét của phiếu nhập kho, phiếu giao hàng bằng giấy. Phần mềm đọc số phiếu, ngày, người giao, nhà cung cấp, từng dòng hàng rồi điền sẵn; bạn soát lại cạnh ảnh gốc và tạo chứng từ nháp kèm ảnh. Màn này không ghi sổ: chứng từ tạo ra được kiểm tra, phê duyệt (nếu có quy trình) và ghi sổ ở màn chứng từ.

# Trước khi bắt đầu
- Mặt hàng [[inventory/items]], kho [[inventory/warehouses]], nhà cung cấp [[purchase/suppliers]].
- Cách đọc Tại máy chủ: máy chủ cần cài bộ nhận dạng chữ có gói tiếng Việt (quản trị cài). Dùng cho phiếu in.
- Cách đọc Bằng AI: dùng được cho cả phiếu viết tay. Quản trị bật ở [[sys/settings]], mục Nhập kho từ ảnh phiếu, và khai nhà cung cấp AI có khả năng đọc ảnh ở [[ai/admin]], hoặc từng người dùng tài khoản của mình ở [[ai/my-machine]]. Mặc định tắt.
- Hàng mua đã có hoá đơn điện tử: nên nhập ở [[purchase/xml-import]], không phải đọc ảnh nên không sai số.
- Quyền: lập / sửa chứng từ; đọc bằng AI cần thêm quyền dùng trợ lý AI; nút Thêm mã cần quyền sửa danh mục.

# Các bước thực hiện
1. Chọn Cách đọc. Bấm Chọn ảnh phiếu hoặc kéo thả vào trang: JPG, PNG, WEBP, PDF, mỗi tệp một phiếu (PDF đọc tối đa 5 trang). Nên chụp thẳng, đủ sáng, lấy trọn tờ phiếu.
2. Chọn phiếu ở danh sách bên trái. Ảnh gốc hiện ở giữa (phóng to, thu nhỏ được), số liệu đọc được ở bên phải.
3. Đối chiếu từng ô với ảnh. Ô nền vàng là ô phần mềm đọc chưa chắc; sửa ô nào thì ô đó hết vàng. Phần sửa tự lưu.
4. Chọn Tạo chứng từ: Hàng mua, hoá đơn về sau (hoá đơn mua, nhận hoá đơn sau ở [[purchase/invoice-receipts]]) hoặc Phiếu nhập kho (không mua). Kiểm tra Ngày nhập, Nhà cung cấp, Kho nhập, TK Có.
5. Dòng chưa có mã hàng: bấm Thêm mã (điền sẵn theo phiếu), chọn mã có sẵn, hoặc bấm một mã ở phần Gần giống.
6. Mặt hàng theo dõi lô, hạn dùng: ghi ngay dưới mặt hàng. Kho có khai vị trí: chọn vị trí. Serial ghi trên chứng từ.
7. Bấm Tạo chứng từ nháp. Mở chứng từ ở dải xanh phía trên để kiểm tra và ghi sổ.

# Đọc sai hoặc không đọc được
- Bấm Đọc lại (tại máy chủ) hoặc Đọc bằng AI: số liệu đang soát của phiếu được thay bằng kết quả mới.
- Vẫn không được: bấm Thêm dòng và nhập tay theo ảnh; ảnh vẫn được đính kèm chứng từ.

# Các ô / cột chính
- Thực nhập: số lượng nhập kho. Phiếu có cả cột theo chứng từ và thực nhập thì lấy cột thực nhập; hai số khác nhau thì có cảnh báo.
- Thành tiền: thực nhập × đơn giá. Khác số ghi trên phiếu thì hiện số trên phiếu bằng chữ đỏ.
- Dòng cộng trên phiếu: để so với tổng các dòng, phát hiện đọc thiếu dòng.
- Trên phiếu: tên, mã, đơn vị tính đọc từ ảnh; chỉ dùng để tìm mặt hàng. Phần mềm nhớ mã bạn đã chọn cho tên hàng đó theo từng nhà cung cấp.
- Loại chứng từ điền sẵn: TK Có trên phiếu là 331, 111, 112 hoặc nhận ra nhà cung cấp thì là hàng mua; còn lại là phiếu nhập kho.

# Phần mềm tự kiểm tra
- Còn dòng chưa có mã hàng, chưa có số lượng, chưa chọn kho hoặc ngày: không tạo chứng từ. Hàng mua phải có nhà cung cấp và đơn giá.
- Số lượng × đơn giá = thành tiền: khớp thì coi là đọc đúng số; không khớp, hoặc có hai cách đọc số, thì tô vàng.
- Ảnh đang chờ soát hoặc đã đính kèm một chứng từ nhập: không nhận lại. Phiếu cùng số, cùng đối tượng đã có chứng từ: cảnh báo có thể đã nhập.
- Ảnh chờ soát tính vào hạn mức dung lượng tệp của đơn vị; tối đa 500 phiếu chờ.

# Lưu ý
! Đọc từ ảnh luôn có thể sai, nhất là chữ viết tay: phải đối chiếu với ảnh gốc trước khi tạo chứng từ.
! Đọc bằng AI ở dịch vụ bên ngoài: ảnh được gửi nguyên nội dung, gồm tên, số tiền, chữ ký. Phần mềm hỏi lại trước khi gửi. Đơn vị không muốn ảnh ra ngoài thì chọn chỉ dùng AI chạy trên máy chủ.

# Liên quan
- [[inventory/receipts]], [[purchase/invoices]], [[purchase/invoice-receipts]], [[inventory/excel-import]].`;

g['inventory/issues'] = `# Màn này dùng để làm gì
Lập, sửa, ghi sổ và in phiếu xuất kho (XK): xuất nguyên vật liệu cho sản xuất, xuất dùng cho bộ phận, xuất huỷ, xuất khác không phải bán hàng. Giá vốn do phần mềm tính khi ghi sổ, không nhập tay. Phiếu ghi Nợ TK đối ứng / Có TK kho và làm giảm tồn kho.

# Trước khi bắt đầu
- Mặt hàng còn tồn ở đúng kho: xem [[inventory/by-warehouse]].
- Xuất theo lệnh sản xuất: lệnh phải đang thực hiện ở [[inventory/production-orders]]. Xuất phụ tùng cho máy móc: lệnh bảo trì ở [[assets/maintenance]].
- Bán hàng xuất kho ngay trên [[sales/invoices]]; giao hàng trước, lập hoá đơn sau dùng [[sales/deliveries]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm phiếu xuất
1. Bấm Mới. Chọn Đối tượng nếu có, ghi Người giao / nhận, Diễn giải.
2. Chọn TK Nợ (đối ứng), mặc định 621: 621 nguyên vật liệu trực tiếp, 627 chi phí sản xuất chung, 641 bán hàng, 642 quản lý, 1381 tài sản thiếu chờ xử lý, 811 chi phí khác…
3. Chọn Lệnh sản xuất hoặc Lệnh bảo trì nếu xuất cho lệnh.
4. Kiểm tra Ngày chứng từ, Ngày hạch toán, kho mặc định.
5. Nhập từng dòng: Mặt hàng, Kho (hiện số tồn, màu đỏ khi không đủ), Vị trí lấy hàng, Số lượng. Một ngăn không đủ hàng thì bấm Chia theo vị trí để tách dòng.
6. Mặt hàng tính giá đích danh hoặc theo dõi lô: bấm Chọn lô xuất… và chọn lô còn hàng; lô quá hạn có dấu HẾT HẠN. Mặt hàng theo dõi serial: chọn đủ serial.
7. Bấm Lưu và ghi sổ (Ctrl+S), Ghi sổ và in hoặc Lưu nháp.

# Xuất nguyên vật liệu theo lệnh sản xuất
- Mở [[inventory/production-orders]], chọn lệnh, bấm Xuất NVL: phiếu xuất mở ra đã điền TK Nợ 621, lệnh, vụ việc và số lượng còn phải xuất theo định mức.
- Vật tư dùng không hết: lập [[inventory/receipts]] với TK Có 621 và cùng lệnh sản xuất.

# Các ô / cột chính
- Giá vốn: theo phương pháp tính giá của mặt hàng. Bình quân lấy giá bình quân đến ngày hạch toán khi ghi sổ và được tính lại cuối tháng ở [[inventory/recalc-cost]]; nhập trước xuất trước lấy theo thứ tự nhập; đích danh theo lô đã chọn.
- Vụ việc, Khoản mục phí, Mã thống kê: đi theo bút toán chi phí của dòng.

# Hạch toán phần mềm tự sinh
- Nợ TK đối ứng / Có TK kho theo giá vốn. TK kho lấy TK riêng của kho, không có thì TK kho của mặt hàng.

# Phần mềm tự kiểm tra
- Tồn của mặt hàng trong từng kho không âm ở bất kỳ ngày nào; báo "Kho … không đủ hàng …" kèm ngày bị âm. Tồn từng vị trí cũng không được âm.
- Hàng đang giữ để kiểm tra chất lượng thì chưa xuất được.
- Lô phải đang ở đúng kho và đủ số lượng. Lô đang thu hồi không xuất cho sản xuất.
- Khi ghi sổ, số serial bằng đúng số lượng và serial đang ở kho xuất.
- Phiếu theo lệnh bảo trì phải ghi Nợ TK tập hợp chi phí của lệnh; lệnh đã hoàn thành thì khoá phiếu.
- Kỳ chưa khoá sổ; TK đối ứng là tài khoản chi tiết đang dùng.

# Lưu ý
- Xuất tái xuất nguyên liệu nhập khẩu (khi bật phân hệ Hàng xuất khẩu, hải quan): ghi Mã loại hình B13 hoặc E54 và số tờ khai để báo cáo quyết toán ở [[costing/customs-settlement]] xếp vào chỉ tiêu tái xuất.
! Phần mềm kiểm tra tồn theo từng ngày, không chỉ số tồn hiện tại: hàng nhập ngày 10 thì không xuất được ngày 8.
! Phiếu xuất do lắp ráp, gia công ngoài, kiểm kê lập cũng nằm trong danh sách này. Các phiếu đó chỉ bỏ được ở màn của lệnh, biên bản đã lập ra chúng.
- Giá vốn trên phiếu in trước khi tính giá cuối tháng có thể thay đổi.
- Phiếu thuộc quy trình phê duyệt ở [[sys/approval-rules]] phải được duyệt mới ghi sổ.

# Liên quan
- [[inventory/receipts]], [[inventory/transfers]], [[inventory/excel-import]], [[inventory/item-ledger]], [[costing/material-usage]].`;

g['inventory/plant-transfers'] = `# Màn này dùng để làm gì
Theo dõi hàng chuyển từ nhà máy này sang nhà máy khác: đã xuất chưa, đang đi đường bao nhiêu, đã nhận đủ chưa, hao hụt bao nhiêu. Mỗi lần xuất, nhận tự lập một phiếu chuyển kho; không phát sinh doanh thu.

# Trước khi bắt đầu
- Đơn vị bật Nhiều nhà máy và có ít nhất hai nhà máy ở [[costing/plants]].
- Hai kho cùng một nhà máy thì dùng [[inventory/transfers]].
- Quyền: lập / sửa chứng từ; thêm quyền ghi sổ để xuất, nhận hàng.

# Lập lệnh và xuất hàng
1. Bấm Thêm lệnh. Chọn Kho xuất, Kho nhận, Ngày xuất, Phải đến ngày; nhập mặt hàng, số lượng. Lệnh cũng lập được từ [[costing/mrp]].
2. Khi hàng rời kho: chọn lệnh, bấm Xuất đi, sửa số thực xuất nếu cần, bấm Ghi. Hàng sang kho Hàng đi đường.
3. Xuất nhiều chuyến thì bấm Xuất đi nhiều lần.
4. Mỗi lần xuất (và trả lại) cần phiếu xuất kho kiêm vận chuyển nội bộ đi kèm hàng: ở bảng các lần, cột Phiếu xuất kho 03/XKNB, bấm Lập phiếu. Phần mềm mở [[invoice/stock-transfers]] với đúng phiếu chuyển kho; Lệnh điều động nội bộ điền sẵn số và ngày của lệnh này, kho nhận là kho của nhà máy nhận (trả lại: kho xuất ban đầu), không phải kho Hàng đi đường. Đã lập thì cột hiện ký hiệu, số phiếu và tình trạng.
5. Lệnh còn lập được từ [[sales/availability]] (cột Nguồn khác) khi kho xuất của đơn bán thiếu hàng.

# Nhận hàng
1. Bấm Nhận hàng, nhập số thực nhận.
2. Nhận thiếu: phần còn lại vẫn là đang đi đường. Hàng về sau thì nhận tiếp.
3. Hàng mất, hỏng: bấm Ghi hao hụt, nhập lý do và chọn tài khoản ghi nhận.
4. Hàng trả về nơi xuất: bấm Trả lại, nhập lý do. Số này tính là còn phải xuất.
5. Hết hàng đi đường thì bấm Kết thúc. Phần chưa xuất bị bỏ.

# Hạch toán phần mềm tự sinh
- Xuất, nhận, trả lại: hai kho cùng tài khoản hàng thì không có bút toán. Hàng đi đường vẫn nằm trong tồn kho của đơn vị.
- Hao hụt: Nợ tài khoản đã chọn (giá vốn 632, phải thu 1388, tài sản thiếu chờ xử lý 1381…) / Có tài khoản hàng, theo giá xuất kho.

# Phần mềm tự kiểm tra
- Không xuất quá số còn phải xuất, không nhận quá số đang đi đường, ngày nhận không trước ngày xuất.
- Phiếu kho do lệnh lập chỉ xoá được ở đây, bằng nút xoá ở dòng xuất, nhận.
- Kho Hàng đi đường do phần mềm tự lập, không chọn được ở phiếu khác.

# Lưu ý
- Mặt hàng theo dõi serial: khi xuất ghi serial; nhận hết số đang đi đường thì để trống.
- Đã xuất hàng thì không đổi kho, không huỷ lệnh: nhận, trả lại hoặc ghi hao hụt hết rồi kết thúc.
- Người bị giới hạn theo kho hoặc nhà máy chỉ xuất ở kho của mình và nhận ở kho của mình.

# Liên quan
- [[costing/plants]], [[costing/mrp]], [[inventory/stock-summary]].
`;

g['inventory/transfers'] = `# Màn này dùng để làm gì
Lập, sửa, ghi sổ và in phiếu chuyển kho (CK) khi đưa hàng từ kho này sang kho khác trong cùng đơn vị, kể cả chuyển sang kho gửi bán đại lý. Phiếu giảm tồn kho xuất, tăng tồn kho nhận theo giá xuất, không làm thay đổi tổng giá trị hàng của đơn vị. Danh sách cũng có phiếu chuyển do [[inventory/subcontract]] lập khi giao, nhận lại nguyên vật liệu.

# Trước khi bắt đầu
- Khai cả hai kho ở [[inventory/warehouses]]. Kho gửi bán đại lý khai TK kho riêng 157.
- Chuyển giữa các ngăn, kệ trong cùng một kho: dùng [[inventory/bin-moves]], không lập phiếu chuyển kho.
- Chuyển sang nhà máy khác, cần theo dõi hàng đi đường: dùng [[inventory/plant-transfers]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ.

# Thêm phiếu chuyển kho
1. Bấm Mới. Ghi Người giao / nhận, Diễn giải; chọn Đối tượng nếu cần.
2. Kiểm tra Ngày chứng từ, Ngày hạch toán; chọn Kho xuất mặc định để các dòng mới lấy theo.
3. Nhập từng dòng: Mặt hàng, kho xuất (hiện số tồn), Kho nhận, Số lượng. Kho có khai ngăn kệ thì chọn vị trí lấy hàng và vị trí để hàng; một ngăn không đủ thì bấm Chia theo vị trí.
4. Mặt hàng tính giá đích danh hoặc theo dõi lô: bấm Chọn lô chuyển…. Mặt hàng theo dõi serial: chọn đủ serial đang ở kho xuất.
5. Bấm Lưu và ghi sổ (Ctrl+S). Bấm Ghi sổ và in để in phiếu xuất kho kiêm vận chuyển nội bộ.

# Sửa, xoá, sao chép
- Sửa, Xoá, Sao chép, Ghi sổ / Bỏ ghi sổ, In nằm trên thanh công cụ và khi bấm chuột phải vào phiếu.
- Lọc theo Từ / đến và trạng thái (Mọi trạng thái, Đã ghi sổ, Nháp).
- Thẻ Dòng hàng xem chi tiết; thẻ Bút toán xem hạch toán nếu có.

# Các ô / cột chính
- Giá vốn: tính khi ghi sổ, không nhập tay. Phương pháp bình quân được tính lại cuối tháng ở [[inventory/recalc-cost]].
- Vị trí: phần mềm gợi ý ngăn; sửa được.
- Số lượng nhập theo đơn vị quy đổi được đổi về đơn vị cơ bản của mặt hàng.

# Hạch toán phần mềm tự sinh
- Hai kho cùng TK hàng: không phát sinh bút toán, chỉ đổi tồn kho theo kho.
- Hai kho khác TK (vd chuyển sang kho gửi bán 157): Nợ TK kho nhận / Có TK kho xuất theo giá xuất.

# Phần mềm tự kiểm tra
- Dòng phải có kho nhận; kho xuất và kho nhận phải khác nhau.
- Kho xuất đủ hàng ở mọi ngày kể từ ngày chuyển; vị trí lấy hàng không âm; vị trí nhận bật chặn sức chứa thì không vượt.
- Hàng đang giữ để kiểm tra chất lượng thì chưa chuyển được.
- Lô đủ số lượng và đang ở kho xuất; serial đủ bằng số lượng khi ghi sổ.
- Kỳ chưa khoá sổ; số lượng lớn hơn 0, tối đa 3 số lẻ; tối đa 500 dòng.

# Lưu ý
! Bỏ ghi sổ hoặc xoá phiếu chuyển khi hàng ở kho nhận đã xuất tiếp thì bị chặn nếu kho nhận bị âm. Xử lý phiếu xuất sau trước.
! Phiếu chuyển do lệnh gia công lập chỉ xoá được ở [[inventory/subcontract]].
- Lô đang thu hồi vẫn chuyển được sang kho cách ly.
- Phiếu thuộc quy trình phê duyệt ở [[sys/approval-rules]] phải được duyệt mới ghi sổ.

# Liên quan
- [[inventory/by-warehouse]], [[inventory/bin-stock]], [[inventory/issues]], [[inventory/excel-import]].`;

g['inventory/excel-import'] = `# Màn này dùng để làm gì
Nhập hàng loạt từ Excel phiếu nhập kho, phiếu xuất kho, phiếu chuyển kho (và cả hoá đơn bán, hoá đơn mua, hàng trả lại). Mỗi dòng Excel là một dòng hàng; phần mềm gộp thành phiếu, tính giá vốn, chia lô, kiểm tra tồn kho như khi lập tay, cho xem trước rồi mới ghi. Màn này dùng chung với [[sales/excel-import]] và [[purchase/excel-import]].

# Trước khi bắt đầu
- Mặt hàng [[inventory/items]], kho [[inventory/warehouses]], vị trí [[inventory/bins]], vụ việc [[gl/jobs]], mã thống kê [[gl/stat-codes]] ghi theo mã đã có.
- Số tồn đầu kỳ nhập ở [[inventory/opening]], không nhập bằng phiếu nhập kho.
- Quyền: lập / sửa chứng từ; Ghi sổ luôn cần quyền ghi sổ chứng từ.

# Các bước thực hiện
1. Bấm Tải tệp mẫu.
2. Điền chứng từ. Cột bắt buộc: Loại chứng từ, Ngày chứng từ, Mã hàng, Số lượng.
3. Bấm Chọn tệp Excel…, tick hoặc bỏ Ghi sổ luôn.
4. Bấm Kiểm tra: phần mềm chạy thử rồi huỷ, hiện từng phiếu hợp lệ hoặc lỗi kèm số dòng Excel.
5. Sửa tệp, chọn lại và Kiểm tra đến khi hết lỗi, rồi bấm Nhập vào phần mềm. Bấm số chứng từ ở bảng kết quả để mở phiếu.

# Hoá đơn mua, phiếu nhập kho có mã hàng chưa khai
1. Ở bước Kiểm tra, chứng từ hiện Chờ mã kèm các mã còn thiếu. Bấm Nhập vào phần mềm: chứng từ đủ mã được lập, chứng từ thiếu mã lưu ở thẻ Chờ mã hàng, chưa vào sổ và kho.
2. Mở thẻ Chờ mã hàng. Mỗi mã còn thiếu là một dòng: bấm Thêm mặt hàng (điền sẵn mã, tên, giá theo tệp), hoặc chọn mặt hàng có sẵn khi tệp ghi sai mã. Mặt hàng đã chọn áp cho mọi chứng từ chờ có mã đó; bấm Bỏ ghép để chọn lại.
3. Thêm hoặc sửa mặt hàng ở danh mục cũng được; bấm Tải lại, phần mềm dò lại mã.
4. Tick hoặc bỏ Ghi sổ luôn, bấm Lập ở từng dòng hoặc Lập các chứng từ đủ mã. Chứng từ lỗi ở lại danh sách kèm lý do, chứng từ khác vẫn lập.

# Các ô / cột chính
- Loại chứng từ: NK phiếu nhập kho, XK phiếu xuất kho, CK phiếu chuyển kho; ghi chữ "Nhập kho", "Xuất kho", "Chuyển kho" cũng được.
- Số chứng từ: các dòng cùng loại, cùng số gộp thành một phiếu; để trống thì mỗi dòng một phiếu, số tự cấp.
- TK công nợ / thanh toán: với phiếu kho là TK đối ứng. Nhập kho trống = 154, xuất kho trống = 621, chuyển kho bỏ trống.
- Mã kho: kho của dòng, với phiếu chuyển là kho xuất; đơn vị chỉ có một kho đang dùng thì bỏ trống được. Mã kho nhận: chỉ phiếu chuyển kho, bắt buộc.
- Đơn giá: bắt buộc với phiếu nhập; phiếu xuất và chuyển kho bỏ trống vì giá vốn tự tính.
- Lô xuất: với XK, CK là lô lấy ra (số chứng từ nhập hoặc số lô); trống thì tự lấy lô hạn dùng sớm trước, rồi nhập trước còn ở kho, thiếu thì lấy tiếp lô sau; xuất vào sản xuất (TK 621, 154) bỏ qua lô đang thu hồi, mọi loại không lấy phần chờ kiểm tra chất lượng. Với NK là số lô nhập.
- Hạn dùng: phiếu nhập của mặt hàng theo dõi hạn dùng, bắt buộc.
- Vị trí, Vị trí kho nhận, Serial: cho kho có ngăn kệ, mặt hàng theo dõi serial; nhiều serial cách nhau bằng dấu phẩy.
- Chứng từ gốc, Loại tiền, Tỷ giá, Chi phí mua: chỉ dùng cho hoá đơn và hàng trả lại.

# Hạch toán phần mềm tự sinh
- Giống phiếu lập tay: xem [[inventory/receipts]], [[inventory/issues]], [[inventory/transfers]].

# Phần mềm tự kiểm tra
- Tệp .xlsx tối đa 10 MB, tối đa 5.000 dòng, đủ cột bắt buộc, có dòng dữ liệu.
- Các dòng cùng một phiếu phải cùng ngày, đối tượng, TK đối ứng.
- Số chứng từ đã có trong phần mềm hoặc dài quá 30 ký tự: lỗi.
- Mã hàng, kho, vị trí, đối tượng, vụ việc, mã thống kê không có trong danh mục: lỗi. Riêng mã hàng của hoá đơn mua, phiếu nhập kho: chờ thêm mã, không phải lỗi. Đơn vị có nhiều kho mà bỏ trống Mã kho: lỗi.
- Phiếu kho chỉ lập bằng VND. Phiếu chuyển kho không ghi đối tượng, đơn giá.
- Các lô còn ở kho không đủ số lượng: lỗi kèm số còn thiếu.
- Cùng các kiểm tra như lập tay: khoá sổ, tồn kho khi ghi sổ, vị trí bắt buộc, sức chứa, serial.
- Chứng từ thuộc quy trình duyệt ([[sys/approval-rules]]) được báo ngay ở bước Kiểm tra. Khi tick Ghi sổ luôn: quy trình bật tự gửi duyệt thì chứng từ lưu nháp và gửi duyệt; không bật thì dòng báo lỗi — bỏ Ghi sổ luôn để nhập nháp rồi gửi duyệt.

# Lưu ý
! Chỉ cần một chứng từ lỗi là không ghi chứng từ nào; sửa hết lỗi rồi nhập lại cả tệp.
- Chứng từ chờ mã hàng được nhắc ở Việc cần làm và khi kiểm tra trước khoá sổ. Xoá khỏi danh sách chờ thì muốn lập phải nhập lại từ tệp.
! Bỏ tick Ghi sổ luôn thì phiếu lưu nháp, chưa vào sổ và kho.
- Để trống Số chứng từ mà nhập lại cùng tệp thì sinh phiếu trùng, vì không có số để đối chiếu.
- Xem các lần nhập bằng nút lịch sử trên thanh công cụ; toàn đơn vị ở [[sys/import-history]].

# Liên quan
- [[inventory/receipts]], [[inventory/issues]], [[inventory/transfers]], [[inventory/bin-import]], [[inventory/stock-summary]].`;

g['inventory/stocktakes'] = `# Màn này dùng để làm gì
Lập biên bản kiểm kê một kho: phần mềm chụp số tồn sổ sách tại ngày kiểm kê, thủ kho nhập số thực tế, phần mềm tính thừa, thiếu rồi lập phiếu xử lý chênh lệch. Dùng khi kiểm kê cuối kỳ hoặc đột xuất; đếm luân phiên từng nhóm hàng dùng [[inventory/cycle-count]], biên bản của màn đó cũng hiện ở đây.

# Trước khi bắt đầu
- Nhập và ghi sổ đủ phiếu nhập, xuất, chuyển kho đến hết ngày kiểm kê.
- Kiểm kê đến từng ngăn, kệ: khai vị trí ở [[inventory/bins]].
- Quyền: lập / sửa chứng từ để lập biên bản, nhập số đếm; thêm quyền ghi sổ chứng từ để xử lý chênh lệch.

# Lập biên bản
1. Bấm Kiểm kê mới.
2. Chọn Ngày kiểm kê, Kho, Nhóm hàng (Mọi nhóm hoặc một nhóm); ghi Diễn giải, Thành phần kiểm kê.
3. Tick Kiểm kê theo vị trí nếu đếm riêng từng ngăn, kệ (chỉ hiện khi kho có khai vị trí).
4. Bấm Lập biên bản. Các mặt hàng còn số lượng hoặc giá trị đến hết ngày kiểm kê được đưa vào, số biên bản tự cấp.

# Nhập số thực tế, xử lý chênh lệch
1. Chọn biên bản, bấm Nhập số thực tế.
2. Ghi cột Thực tế cho từng dòng. Bấm Dòng chưa đếm = sổ sách để điền nhanh các dòng còn lại khi đã chắc là khớp.
3. Hàng có thật nhưng không có trong danh sách: thêm mặt hàng vào biên bản; kiểm kê theo vị trí thì chọn cả vị trí.
4. Lọc Chưa đếm, Có chênh lệch để rà lại; ghi nguyên nhân ở Ghi chú. Bấm Lưu bất cứ lúc nào để làm tiếp sau.
5. Đủ số thực tế, đã thống nhất kết quả thì bấm Xử lý chênh lệch.

# Các ô / cột chính
- Sổ sách: số tồn chụp lúc lập biên bản. Chênh lệch = Thực tế − Sổ sách.
- Đơn giá vốn, Giá trị lệch: theo giá bình quân sổ sách của mặt hàng trong kho.
- Danh sách biên bản: Đã đếm, Dòng lệch, Giá trị thừa, Giá trị thiếu, Phiếu xử lý (bấm để mở), Trạng thái Đang kiểm / Đã xử lý.

# Hạch toán phần mềm tự sinh
- Hàng thừa: phiếu nhập kho Nợ TK kho / Có 3381 theo giá bình quân sổ sách; không có thì lấy giá mua của mặt hàng.
- Hàng thiếu: phiếu xuất kho Nợ 1381 / Có TK kho theo giá xuất.
- Kiểm kê theo vị trí: thừa ở ngăn này, thiếu ở ngăn kia thì lập phiếu điều chuyển vị trí, không hạch toán; chỉ phần thừa, thiếu thật của cả kho mới lập phiếu nhập, xuất.
- Các phiếu mang ngày kiểm kê. Giữ tick Ghi sổ phiếu ngay để ghi sổ luôn; bỏ tick khi phiếu phải qua duyệt: biên bản hiện Chờ ghi sổ, trình duyệt phiếu, duyệt xong hoặc bấm Ghi sổ thì phần mềm ghi sổ cả phiếu thừa và phiếu thiếu. Khi có quyết định xử lý, kết chuyển 3381, 1381 bằng [[gl/journal-vouchers]].

# Phần mềm tự kiểm tra
- Mọi dòng phải có số thực tế, không âm; còn sót thì báo số mặt hàng chưa nhập.
- Kỳ của ngày kiểm kê chưa khoá sổ; phiếu xuất hàng thiếu không được làm tồn âm ở ngày sau.
- Thiếu mặt hàng tính giá đích danh hoặc theo dõi lô: phải lập [[inventory/issues]] bằng tay để chọn lô, rồi kiểm kê lại.
- Thừa, thiếu mặt hàng theo dõi serial, hoặc thừa mặt hàng theo dõi hạn dùng: lập phiếu nhập, xuất kho bằng tay để ghi serial, hạn dùng, rồi kiểm kê lại.
- Biên bản đã xử lý không sửa, không xoá được; các phiếu do biên bản lập cũng không sửa, bỏ ghi sổ, xoá lẻ được.

# Huỷ xử lý
1. Mở biên bản Đã xử lý, bấm Huỷ xử lý (cần quyền ghi sổ chứng từ), xác nhận.
2. Phần mềm xoá phiếu nhập hàng thừa, phiếu xuất hàng thiếu, phiếu điều chuyển vị trí của biên bản; biên bản về Đang kiểm, giữ nguyên số đã đếm.
3. Sửa số thực tế rồi xử lý lại, hoặc xoá biên bản.
- Không huỷ được khi kỳ đã khoá sổ, hoặc hàng thừa đã xuất tiếp làm tồn âm.

# Lưu ý
! Sổ sách chỉ chụp một lần khi lập biên bản. Phiếu ghi thêm sau đó có ngày đến hết ngày kiểm kê không cập nhật vào biên bản: xoá biên bản đang kiểm và lập lại.
- Kho quản lý theo việc: biên bản kiểm kê theo vị trí đang kiểm hiện trên máy cầm tay — nhân viên quét vị trí, quét hàng, nhập số đếm (không thấy số sổ sách); số thực tế của dòng là tổng các lần quét, ô đếm xong thì mặt hàng sổ sách có ở ô mà không quét thấy ghi 0. Theo dõi tiến độ, lần quét, cho đếm lại ô ở [[inventory/wms-work]] (thẻ Đếm trên máy). Sửa tay số thực tế ở đây vẫn được; lần quét sau của cùng mặt hàng, vị trí ghi lại bằng tổng các lần quét.

# Liên quan
- [[inventory/cycle-count]], [[inventory/by-warehouse]], [[inventory/bin-stock]], [[inventory/bin-moves]], [[inventory/wms-work]].`;

g['inventory/cycle-count'] = `# Màn này dùng để làm gì
Tổ chức đếm kho luân phiên quanh năm: hàng quan trọng đếm nhiều lần, hàng ít quan trọng đếm ít lần. Phần mềm xếp mặt hàng vào nhóm A, B, C, lập lịch đến hạn đếm, lập biên bản và đo độ chính xác tồn kho. Đếm luân phiên không thay thế kiểm kê cuối kỳ kế toán năm (Luật Kế toán 2015, Điều 40), vẫn làm ở [[inventory/stocktakes]].

# Trước khi bắt đầu
- Đã ghi sổ các phiếu xuất, hoá đơn bán của thời gian trước để có số liệu phân loại.
- Quyền: lập / sửa chứng từ để lập biên bản, nhập số đếm; ghi sổ chứng từ để lưu chính sách và xử lý chênh lệch.

# Khai chính sách (làm một lần)
1. Mở thẻ Chính sách, chọn Tiêu chí: Giá trị xuất kho trong kỳ (giá vốn) hoặc Số lần xuất kho trong kỳ (số chứng từ); ghi Số tháng xét.
2. Ghi ngưỡng luỹ kế của nhóm A, B (mặc định 80, 95) và số lần đếm mỗi năm (mặc định A 12, B 4, C 1).
3. Ghi dung sai từng nhóm theo % và giá trị chênh lệch tối đa (0 = không xét).
4. Chọn đếm mù mặc định, ngày bắt đầu lịch. Bấm Lưu chính sách.

# Phân loại ABC
1. Mở thẻ Phân loại ABC, chọn Phân loại đến ngày, bấm Phân loại lại. Mặt hàng không xuất trong kỳ vào nhóm C.
2. Muốn xếp khác kết quả tính: bấm chuột phải vào mặt hàng, chọn gán nhóm A / B / C và ghi lý do từ 10 ký tự. Nhóm gán tay giữ nguyên qua các lần phân loại sau, cho đến khi bấm Bỏ gán tay.

# Đếm theo lịch
1. Mở thẻ Lịch đếm, chọn kho, Đến ngày, số ngày xem trước, bấm Nạp. Mỗi mặt hàng có trạng thái Quá hạn, Đến hạn hoặc Sắp tới.
2. Tick các mặt hàng rồi bấm Lập biên bản, hoặc bấm Lập biên bản hàng đến hạn.
3. Chọn Ngày đếm, Đếm mù (Theo chính sách / Có / Không), Đếm theo vị trí, ghi Diễn giải, Thành phần.
4. Nhập số thực tế. Biên bản đếm mù ẩn số sổ sách: nhập đủ mọi dòng và bấm Lưu thì mới hiện chênh lệch.
5. Đếm lại dòng vượt dung sai, ghi nguyên nhân hoặc kết quả đếm lại ở Ghi chú (từ 10 ký tự). Bấm Xử lý chênh lệch.

# Các ô / cột chính
- Chu kỳ đếm = 365 chia số lần đếm mỗi năm, làm tròn lên. Hạn đếm = lần đếm gần nhất + chu kỳ, rơi vào ngày nghỉ thì dời sang ngày làm việc kế tiếp; kiểm kê toàn kho cũng tính là một lần đếm.
- Mặt hàng chưa đếm lần nào được rải đều từ ngày bắt đầu lịch, giá trị lớn đếm trước.
- Thẻ Độ chính xác: Lượt đếm, Đúng, Độ chính xác theo lượt và theo giá trị, Tuân thủ lịch theo từng nhóm; gồm cả biên bản kiểm kê thường.

# Hạch toán phần mềm tự sinh
- Như kiểm kê kho: thừa Nợ TK kho / Có 3381; thiếu Nợ 1381 / Có TK kho.

# Phần mềm tự kiểm tra
- Số lần đếm mỗi năm từ 1 đến 365, nhóm A không ít hơn B, B không ít hơn C; số tháng xét từ 1 đến 36.
- Phải lưu chính sách trước khi phân loại và lập biên bản.
- Mặt hàng đang nằm trong biên bản chưa xử lý thì không đưa vào biên bản mới.
- Dòng vượt dung sai chưa ghi đủ ghi chú thì không xử lý được.

# Lưu ý
! Trước khi lập biên bản, ghi sổ đủ chứng từ đến ngày đếm: số sổ sách chụp lúc lập, không tự cập nhật.
- Mặt hàng chưa phân loại được xếp lịch như nhóm C. Nên phân loại lại định kỳ.
- Thiếu hàng theo dõi lô hoặc tính giá đích danh phải xử lý bằng phiếu xuất tay, xem [[inventory/stocktakes]].
- Kho quản lý theo việc: biên bản đếm theo vị trí hiện trên máy cầm tay; máy chỉ cho quét mặt hàng của biên bản, chỉ hiện các vị trí có mặt hàng đó (xem [[inventory/wms-work]], thẻ Đếm trên máy).

# Liên quan
- [[inventory/stocktakes]], [[inventory/slow-moving]], [[inventory/stock-analysis]], [[inventory/bins]], [[inventory/wms-work]].`;

g['inventory/bin-moves'] = `# Màn này dùng để làm gì
Ghi việc chuyển hàng giữa các vị trí (ngăn, kệ) trong cùng một kho, hoặc xếp hàng chưa có vị trí vào ngăn. Phiếu chỉ đổi số lượng theo vị trí; không đổi tồn kho, không hạch toán. Kết quả xem ở [[inventory/bin-stock]].

# Trước khi bắt đầu
- Khai vị trí của kho ở [[inventory/bins]], gồm mã, sức chứa và có chặn khi vượt sức chứa hay không.
- Tồn đầu kỳ và các phiếu không ghi vị trí nằm ở "chưa xếp vị trí". Mới bắt đầu dùng ngăn kệ thì lập phiếu để xếp số hàng này vào ngăn; nhiều dòng thì dùng [[inventory/bin-import]].
- Chuyển hàng sang kho khác: dùng [[inventory/transfers]].
- Quyền: lập / sửa chứng từ.

# Lập phiếu
1. Bấm Lập phiếu. Số phiếu để trống thì tự cấp.
2. Chọn Ngày, Kho (chỉ hiện kho đã khai vị trí), ghi Diễn giải.
3. Nhập từng dòng: Mặt hàng, Từ vị trí, Đến vị trí, Số lượng, Ghi chú. Ô vị trí hiện số tồn của mặt hàng ở từng ngăn theo ngày của phiếu.
4. Lưu phiếu. Phiếu có hiệu lực ngay, không có bước ghi sổ.

# Sửa, xoá
- Chọn Từ, Đến ngày, bấm Xem để lọc danh sách. Bấm đúp hoặc bấm Sửa để sửa, bấm Xoá để xoá phiếu.
- Đổi kho trên phiếu thì các vị trí đã chọn bị xoá, phải chọn lại.

# Các ô / cột chính
- Từ vị trí để trống: lấy từ phần hàng chưa xếp vị trí.
- Đến vị trí để trống: trả hàng về chưa xếp vị trí.
- Số lượng: theo đơn vị cơ bản của mặt hàng.

# Phần mềm tự kiểm tra
- Ít nhất một dòng, tối đa 500 dòng; số lượng lớn hơn 0, tối đa 3 số lẻ.
- Mỗi dòng phải có Từ vị trí hoặc Đến vị trí, hai vị trí phải khác nhau và cùng thuộc kho của phiếu.
- Mặt hàng phải có theo dõi kho; ngày không trước ngày bắt đầu sử dụng.
- Tồn từng vị trí không âm ở bất kỳ ngày nào; lấy từ phần chưa xếp vị trí thì phần này phải còn đủ tại ngày phiếu. Phiếu lùi ngày không được làm thiếu hàng chưa xếp ở các ngày sau.
- Vị trí bật chặn sức chứa thì không chuyển vượt.
- Xoá phiếu mà làm một vị trí bị âm vì hàng đã lấy đi tiếp thì bị chặn.

# Lưu ý
! Ghi đúng ngày chuyển thực tế. Nếu hàng chuyển đến ngăn ngày 10 thì phiếu xuất ngày 8 không lấy được ở ngăn đó.
- Kiểm kê theo vị trí ở [[inventory/stocktakes]] tự lập phiếu điều chuyển khi hàng để nhầm ngăn; các phiếu này cũng hiện trong danh sách nhưng chỉ bỏ được bằng Huỷ xử lý ở biên bản kiểm kê.
- Kho quản lý theo việc: mỗi lần nhân viên xác nhận cất hàng trên máy cầm tay lập một phiếu điều chuyển vị trí. Phiếu này không sửa, xoá ở đây; cất nhầm thì Huỷ cất ở [[inventory/wms-work]] (thẻ Đã cất / đã bỏ). Tương tự với phiếu do soạn hàng lập (huỷ việc đã lấy ở [[inventory/wms-pick]]) và do bổ sung ô soạn lập (Huỷ đã chuyển ở [[inventory/wms-work]], thẻ Bổ sung ô soạn).
- Muốn mọi phiếu nhập, xuất, chuyển kho phải ghi vị trí: bật Bắt buộc ghi vị trí của kho ở [[inventory/warehouses]].

# Liên quan
- [[inventory/bins]], [[inventory/bin-stock]], [[inventory/bin-import]], [[inventory/receipts]], [[inventory/issues]].`;

g['inventory/assembly'] = `# Màn này dùng để làm gì
Ghép nhiều linh kiện thành một mặt hàng (lắp ráp) hoặc tháo một mặt hàng thành các linh kiện (tháo dỡ). Lập lệnh trước, khi làm xong bấm Thực hiện: phần mềm lập phiếu xuất kho và phiếu nhập kho qua TK 154, giá trị nhập bằng giá trị xuất cộng chi phí thêm. Sản xuất có tính giá thành thì dùng [[inventory/production-orders]].

# Trước khi bắt đầu
- Hàng lắp ráp và linh kiện đều là mặt hàng có theo dõi kho ở [[inventory/items]], không phải dịch vụ.
- Định mức linh kiện (nếu muốn tự lấy): [[costing/boms]].
- Quyền: lập / sửa chứng từ; ghi sổ chứng từ để ghi sổ luôn khi thực hiện.

# Lập lệnh
1. Bấm Lệnh lắp ráp hoặc Lệnh tháo dỡ.
2. Chọn Ngày, Kho nhập hàng (tháo dỡ: Kho xuất hàng), Hàng lắp ráp / Hàng tháo dỡ, Số lượng, vị trí nếu kho có ngăn kệ.
3. Ở phần Linh kiện bấm Lấy theo định mức hoặc Thêm dòng; sửa số lượng, kho, vị trí từng dòng. Không nhập dòng nào thì khi lưu tự lấy theo định mức.
4. Có nhân công, thuê gia công, chi tiền…: bấm Thêm chi phí, ghi TK Có, Đối tượng, Số tiền.
5. Bấm Lưu lệnh. Lệnh ở trạng thái Chưa thực hiện, chưa ảnh hưởng kho.

# Thực hiện, huỷ thực hiện
1. Chọn lệnh, bấm Thực hiện, chọn Ngày hạch toán, giữ tick Ghi sổ luôn, bấm Thực hiện. Lệnh phải qua duyệt thì bỏ tick: các phiếu là phiếu nháp, lệnh hiện Chờ ghi sổ; trình duyệt phiếu xuất, duyệt xong phần mềm ghi sổ cả bộ.
2. Số phiếu xuất, phiếu chi phí, phiếu nhập hiện trên lưới; bấm vào số để mở.
3. Lệnh Chờ ghi sổ: bấm Ghi sổ để ghi sổ cả bộ phiếu theo thứ tự xuất → chi phí → nhập; giá trị phiếu nhập tính lại theo giá xuất lúc ghi sổ.
4. Làm sai thì bấm Huỷ thực hiện: các phiếu đã lập bị xoá, lệnh trở về chưa thực hiện để sửa.

# Các ô / cột chính
- Lô xuất: linh kiện tính giá đích danh hoặc theo dõi lô; trống thì tự chọn lô nhập trước, thiếu thì lấy thêm lô sau. Lệnh tháo dỡ chọn ở Lô hàng tháo; mỗi lệnh chỉ tháo được hàng của một lô.
- Số lô hàng lắp ráp, Lô nhập: số lô của hàng nhập vào, trống thì tự sinh với mặt hàng theo dõi lô. Hạn dùng bắt buộc với mặt hàng theo dõi hạn dùng.
- Serial: bấm số đếm để ghi; phải đủ bằng số lượng khi ghi sổ.

# Hạch toán phần mềm tự sinh
- Phiếu xuất: Nợ 154 / Có TK kho theo giá xuất.
- Chi phí thêm: phiếu kế toán Nợ 154 / Có TK đối ứng (3341, 331, 1111…).
- Phiếu nhập: Nợ TK kho / Có 154 bằng giá trị xuất + chi phí thêm. Tháo dỡ chia giá trị cho linh kiện theo số lượng × giá mua; chưa có giá mua thì theo giá vốn bình quân.

# Phần mềm tự kiểm tra
- Phải có linh kiện; linh kiện không trùng hàng lắp ráp; số lượng lớn hơn 0, tối đa 3 số lẻ.
- Chi phí thêm tối đa 20 dòng, số tiền nguyên đồng lớn hơn 0, TK chi tiết và không phải TK 15x; TK theo dõi đối tượng phải chọn đối tượng.
- Khi thực hiện: đủ tồn kho, đủ lô, kỳ chưa khoá sổ, kho bắt buộc vị trí thì phải có vị trí; lô đang thu hồi không dùng được.
- Huỷ thực hiện bị chặn khi kỳ đã khoá hoặc hàng nhập vào đã xuất tiếp làm tồn âm.

# Lưu ý
! Các phiếu do lệnh lập không sửa, xoá riêng được ở màn phiếu nhập, phiếu xuất. Ghi sổ một phiếu của bộ (ở màn chứng từ hoặc sau khi duyệt) sẽ ghi sổ cả bộ.
! Xoá lệnh đã thực hiện sẽ xoá luôn các phiếu của lệnh.
- Sau khi chạy [[inventory/recalc-cost]], giá trị phiếu nhập tự cập nhật theo giá xuất mới.
- Làm tròn đơn giá có thể lệch vài đồng; phần mềm báo để kiểm tra số dư TK 154.

# Liên quan
- [[inventory/receipts]], [[inventory/issues]], [[inventory/subcontract]], [[inventory/item-ledger]].`;

g['inventory/subcontract'] = `# Màn này dùng để làm gì
Theo dõi việc thuê bên ngoài gia công: giao nguyên vật liệu (NVL), nhận thành phẩm, tính phí gia công và quyết toán NVL còn lại. NVL đã giao vẫn là hàng của đơn vị, nằm ở kho tại bên gia công. Mỗi lần giao, nhận, phần mềm tự lập phiếu kho, hoá đơn phí gia công và tính giá trị thành phẩm.

# Trước khi bắt đầu
- Bên gia công là nhà cung cấp: [[purchase/suppliers]].
- Mỗi bên gia công một kho ở [[inventory/warehouses]]: đánh dấu Kho tại bên gia công và chọn đối tượng là bên đó.
- Phí gia công: khai một mặt hàng loại dịch vụ ở [[inventory/items]]. Định mức NVL: [[costing/boms]].
- Nút Tuỳ chọn TK (người quản trị hệ thống): TK tập hợp chi phí gia công, TK phải thu bồi thường.
- Quyền: lập / sửa lệnh gia công ngoài; quyết toán lệnh gia công; ghi sổ chứng từ để ghi sổ.

# Lập lệnh
1. Bấm Lập lệnh. Chọn Bên gia công, Kho tại bên gia công, Kho nhận thành phẩm, Ngày lệnh, Ngày phải trả hàng.
2. Chọn Dịch vụ phí gia công, Vụ việc nếu có.
3. Bấm Thêm thành phẩm: chọn Thành phẩm, SL đặt, Đơn giá phí. Định mức lấy theo mặt hàng; bấm vào ô định mức để sửa. Bấm Lập lệnh.

# Giao NVL, nhận thành phẩm
1. Mở lệnh, bấm Giao NVL: kiểm tra Kho xuất NVL, số lượng (gợi ý số còn phải giao), bấm Lập phiếu. NVL theo lô: cột Lô để Lô: tự chọn thì phần mềm lấy lô nhập trước; bấm vào để nhập số lấy ở từng lô. NVL theo dõi serial thì bấm nút Serial để chọn đủ số; kho có khai vị trí thì chọn Lấy ở vị trí. NVL thừa trả về: bấm Nhận lại NVL, chọn serial và Để vào vị trí tương tự.
2. Hàng về: bấm Nhận thành phẩm. Ghi SL nhận, Phí gia công, Số lô, hạn dùng, vị trí để hàng, serial thành phẩm (tuỳ mặt hàng); sửa NVL tiêu hao theo báo cáo của bên gia công, bấm nút Lô cạnh NVL theo lô để chọn lô đã dùng, nút Serial cạnh NVL theo dõi serial để chọn số đã dùng.
3. Có chi phí vận chuyển, bốc xếp thì bấm Thêm chi phí. Bấm Ghi nhận.
4. Sửa lần nhận: bấm số lần trong thẻ Lần nhận thành phẩm, sửa rồi bấm Lưu (lập lại chứng từ). NVL theo lô giữ các lô đã xuất; đổi số lượng thì chọn lại lô, hoặc bấm Để tự chọn.
5. Khi có hoá đơn phí gia công: ghi số hoá đơn và thuế ở [[purchase/invoice-receipts]].

# Quyết toán
1. Bấm Quyết toán, chọn Ngày quyết toán, Kho nhận lại NVL.
2. Chia hết số còn ở bên gia công vào Nhận lại kho, Bắt bồi thường, Tính vào giá thành; NVL theo lô bấm nút Lô ở từng ô nếu muốn chỉ định lô; NVL theo dõi serial thì chọn serial cho từng ô. Giữ tick Ghi sổ để ghi sổ luôn; bỏ tick khi chứng từ quyết toán phải qua duyệt. Bấm Quyết toán: lệnh đóng.
3. Cần sửa thì bấm Huỷ quyết toán: chứng từ quyết toán bị xoá, lệnh mở lại.

# Hạch toán phần mềm tự sinh
- Giao, nhận lại NVL: phiếu chuyển kho; chỉ có bút toán khi hai kho khác TK.
- Nhận thành phẩm: Nợ TK tập hợp / Có TK kho (NVL tiêu hao); Nợ TK tập hợp / Có 331 (phí, chưa thuế); Nợ TK tập hợp / Có TK đối ứng (chi phí khác); Nợ TK kho / Có TK tập hợp bằng tổng ba khoản.
- Quyết toán: bồi thường Nợ TK phải thu bồi thường / Có TK kho; tính vào giá thành Nợ TK tập hợp / Có TK kho rồi cộng vào giá trị thành phẩm đã nhập, phần đã bán vào giá vốn.

# Phần mềm tự kiểm tra
- Số nhận không vượt SL đặt; NVL tiêu hao, nhận lại không vượt số còn ở bên gia công của lệnh.
- Đã giao hoặc nhận thì không đổi bên gia công, kho tại bên gia công, TK tập hợp.
- Không sửa, xoá lần nhận khi hoá đơn phí đã nhận hoá đơn, thành phẩm đã kết luận kiểm tra chất lượng hoặc kỳ đã khoá.
- Huỷ lệnh: chưa nhận thành phẩm và không còn NVL ở bên gia công. Xoá lệnh: chưa giao, chưa nhận.
- Ghi sổ giao, nhận, quyết toán phải chọn đủ serial bằng số lượng, đúng serial đang ở kho xuất. Nút Serial màu đỏ là chưa đủ.
- Đã chọn lô thì tổng số lượng theo lô phải bằng số lượng dòng (nút Lô màu đỏ là lệch); không lấy quá số còn của lô ở kho xuất.
- Ngày quyết toán không trước lần giao, nhận cuối; mọi NVL còn lại phải xử lý đúng bằng số còn.

# Lưu ý
! Chứng từ do lệnh lập không sửa, xoá được ở màn chứng từ. Chứng từ còn nháp hiện liên kết Ghi sổ trên thẻ của lệnh: bấm để ghi sổ cả bộ (lần nhận: xuất NVL, phí, chi phí rồi nhập thành phẩm). Trình duyệt một chứng từ của bộ, duyệt xong cũng ghi sổ cả bộ.
- Phần Tính vào giá thành khi quyết toán chỉ ghi sổ được sau khi phiếu nhập thành phẩm của các lần nhận đã ghi sổ.
- Thẻ NVL tại bên gia công đối chiếu số theo lệnh với tồn sổ kho; chênh lệch là hàng ở kho đó không qua lệnh hoặc chưa xử lý.
- Sau khi chạy [[inventory/recalc-cost]], giá trị thành phẩm tự cập nhật theo giá NVL mới.

# Liên quan
- [[inventory/transfers]], [[inventory/receipts]], [[inventory/quality]], [[inventory/by-warehouse]].`;

g['inventory/production-orders'] = `# Màn này dùng để làm gì
Lập lệnh sản xuất và theo dõi từ lúc xuất nguyên vật liệu (NVL) đến khi hoàn thành: thành phẩm cần làm, NVL theo định mức, số đã xuất, số đã hoàn thành. Bản thân lệnh không hạch toán; NVL vào sổ bằng phiếu xuất kho, thành phẩm nhập kho khi tính giá thành cuối tháng. Màn này cùng số liệu với [[costing/production-orders]].

# Trước khi bắt đầu
- Thành phẩm, NVL: [[inventory/items]]. Định mức NVL: [[costing/boms]]. Quy trình công nghệ nếu theo dõi công đoạn: [[costing/operations]].
- Vụ việc dùng làm đối tượng tính giá thành: [[gl/jobs]].
- Quyền: lập / sửa chứng từ.

# Lập lệnh
1. Bấm Thêm lệnh. Số lệnh để trống thì tự cấp.
2. Chọn Ngày lệnh, Hoàn thành dự kiến, Vụ việc, Kho xuất NVL, Kho nhập thành phẩm, ghi Diễn giải.
3. Thêm dòng Thành phẩm, Số lượng, Ghi chú rồi lưu. Định mức và quy trình công nghệ được chép vào lệnh lúc lưu.

# Xuất nguyên vật liệu
1. Chọn lệnh, bấm Xuất NVL: [[inventory/issues]] mở ra với TK Nợ 621, vụ việc, kho và số lượng còn phải xuất.
2. Kiểm tra số lượng, lô, vị trí rồi ghi sổ phiếu.
3. NVL thừa nhập lại bằng [[inventory/receipts]]: TK Có 621 và chọn cùng lệnh.

# Nhập phụ phẩm, phế liệu thu hồi
1. Chọn lệnh, bấm Nhập thu hồi: [[inventory/receipts]] mở ra với TK Có 154, số dự kiến và giá ước tính theo định mức.
2. Sửa theo số thật rồi ghi sổ. Thẻ Phụ phẩm, phế liệu so dự kiến với đã thu hồi.

# Báo hoàn thành, kết thúc
1. Bấm Báo hoàn thành: chọn Ngày hoàn thành, ghi số lượng từng thành phẩm (gợi ý số còn lại), Số lô, Hạn dùng nếu mặt hàng có theo dõi.
Đơn vị bật nhập kho khi báo hoàn thành ([[sys/settings]]): ghi thêm Giá tạm tính (trống thì lấy giá gợi ý), Serial, vị trí; bấm Lưu là ghi sổ phiếu nhập kho.
2. Thành phẩm có công đoạn: mở thẻ Công đoạn, bấm Báo cáo ở từng công đoạn; công đoạn cuối tự ghi số hoàn thành.
3. Xong lệnh thì bấm Kết thúc lệnh. Không làm nữa thì bấm Huỷ lệnh; cần làm tiếp thì bấm Mở lại.

# Các ô / cột chính
- Đã xuất: phiếu xuất đã ghi sổ của lệnh trừ phần nhập lại Có 621.
- Còn phải xuất: định mức theo kế hoạch trừ đã xuất.
- Định mức theo SL hoàn thành, Chênh lệch: so NVL đã dùng với định mức của lượng đã hoàn thành; dòng vượt được đánh dấu.
- Thẻ Phiếu kho: phiếu xuất, nhập gắn với lệnh, bấm đúp để mở.

# Phần mềm tự kiểm tra
- Ít nhất một thành phẩm, mỗi mặt hàng một dòng, số lượng lớn hơn 0; ngày dự kiến không trước ngày lệnh; số lệnh không trùng, tối đa 30 ký tự.
- Số hoàn thành không vượt kế hoạch; ngày hoàn thành không trước ngày lệnh; kỳ chưa khoá và tháng đó chưa tính giá thành.
- Đã báo hoàn thành thì không đổi thành phẩm, không giảm số lượng dưới số đã hoàn thành.
- Không xoá lệnh đã có phiếu kho, lần báo hoàn thành hoặc báo cáo công đoạn; không huỷ lệnh đã báo hoàn thành.
- Lần báo do báo cáo công đoạn sinh ra thì xoá ở báo cáo công đoạn. Xoá lần báo đã nhập kho theo giá tạm tính thì phiếu nhập bị xoá theo, trừ khi hàng đã xuất.

# Lưu ý
! Mặc định báo hoàn thành không nhập kho; hàng vào kho khi chạy [[costing/run]]. Bật nhập kho khi báo hoàn thành thì hàng vào kho ngay theo giá tạm tính, [[costing/run]] thay bằng giá thực tế.
! Sửa định mức ở danh mục không đổi lệnh đã lập, vì lệnh giữ định mức lúc lưu.
- Lệnh cũng có thể lập từ [[sales/orders]] hoặc [[costing/mrp]].

# Liên quan
- [[inventory/assembly]], [[inventory/subcontract]], [[costing/material-usage]], [[costing/material-plan]].`;

g['inventory/items'] = `# Màn này dùng để làm gì
Danh mục hàng hoá, nguyên vật liệu, thành phẩm, công cụ dụng cụ và dịch vụ. Đối với kho, màn này quyết định tài khoản kho, cách tính giá xuất, việc theo dõi lô, hạn dùng, serial, kiểm tra chất lượng khi nhập và mức tồn tối thiểu / tối đa. Danh mục dùng chung với [[sales/items]], [[purchase/items]] — sửa ở màn nào cũng là một dữ liệu.

# Trước khi bắt đầu
- Nhóm hàng: [[inventory/item-groups]]. Nhà cung cấp: [[purchase/suppliers]]. Tài khoản chi tiết: [[gl/accounts]].
- Quyết định trước cách tính giá xuất và việc theo dõi lô, serial: khi mặt hàng đã có phát sinh kho thì nhiều ô không đổi được nữa.
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm mặt hàng
1. Bấm Thêm.
2. Ghi Mã hàng, Tên hàng (bắt buộc); chọn Loại: Hàng hoá, Nguyên vật liệu, Thành phẩm, Công cụ dụng cụ, Dịch vụ.
3. Ghi Đơn vị tính (bắt buộc, mặc định Cái) — đơn vị cơ bản, tồn kho và giá vốn tính theo đơn vị này.
4. Chọn Nhóm hàng; ghi Giá bán, Giá mua, Thuế suất GTGT, Tồn tối thiểu, Tồn tối đa.
5. Chọn Tính giá xuất kho (mặc định Bình quân).
6. Tick phần cần theo dõi: hạn dùng theo lô, lô, số serial, Kiểm tra chất lượng khi nhập.
7. Ghi thông số hoạch định (Số ngày giữ nguyên kế hoạch để trống là theo đơn vị, cách dùng ở [[costing/mrp]]), Mã vạch, các tài khoản nếu không dùng tài khoản mặc định.
8. Bấm Lưu (Ctrl+Enter).
- Sửa: chọn dòng, bấm Sửa hoặc nhấp đúp. Xoá: bấm Xoá. Nút Lịch sử: xem ai sửa gì, lúc nào.

# Đơn vị quy đổi
1. Chọn mặt hàng (không phải dịch vụ), bấm Đơn vị quy đổi, rồi Thêm đơn vị.
2. Ghi tên đơn vị (vd Thùng), số đơn vị cơ bản tương ứng (vd 24); tick Mặc định bán, Mặc định mua; ghi Mã vạch riêng nếu có.
3. Bấm Lưu. Chứng từ đã lập giữ đơn vị và hệ số lúc lập.

# Tồn tối thiểu theo kho
1. Chọn mặt hàng, bấm Tồn tối thiểu theo kho. Ghi Tồn tối thiểu, Tồn tối đa cho kho cần theo dõi riêng; để trống là không theo dõi kho đó. Bấm Lưu.
2. Khai nhiều mặt hàng: nhập Excel ở [[sys/import]], loại Tồn tối thiểu theo kho.
- Mức cả đơn vị dùng để đặt mua là số lớn hơn giữa Tồn tối thiểu trên mặt hàng và tổng mức các kho.
- Đơn mua ghi Kho nhận ([[purchase/orders]]) được tính là sắp về kho đó; đơn bán ghi Kho xuất ([[sales/orders]]) được trừ ở kho đó.
- Kho thiếu xem ở [[inventory/by-warehouse]] (ô tô đỏ). Agent Tồn kho ở [[ai/agents]] đề xuất chuyển hàng từ kho còn thừa.

# Các ô ảnh hưởng đến kho
- TK kho: trống thì theo loại — Nguyên vật liệu 152, Công cụ dụng cụ 153, Thành phẩm 155, còn lại 1561. Kho có TK kho riêng ở [[inventory/warehouses]] thì lấy TK của kho.
- Tính giá xuất kho: Bình quân; Nhập trước xuất trước; Đích danh (khi xuất, chuyển kho phải chọn lô nhập). Chi tiết ở [[inventory/recalc-cost]].
- Giá mua: dùng làm giá xuất khi mặt hàng chưa có tồn để tính giá vốn.
- Theo dõi hạn dùng theo lô: nhập phải ghi hạn dùng; hoá đơn bán đã chọn lô thì không bán được lô hết hạn. Xem [[inventory/lot-expiry]].
- Theo dõi lô: mỗi lần nhập là một lô có số lô (trống thì tự sinh theo mẫu ở [[sys/settings]]); mọi lần xuất, chuyển kho phải chọn lô. Giá xuất vẫn theo cách tính đã chọn. Cần cho [[inventory/lot-trace]], [[inventory/recalls]].
- Theo dõi số serial: nhập, xuất, chuyển, trả lại phải ghi đủ serial mới ghi sổ được. Tra ở [[inventory/serials]].
- Kiểm tra chất lượng khi nhập: ghi sổ phiếu nhập sinh phiếu kiểm ở [[inventory/quality]]; hàng bị khoá đến khi kết luận.
- Kiểm trước khi giao: hoá đơn kiêm xuất kho, phiếu giao có mặt hàng này phải kiểm đạt ở [[inventory/quality-checks]] mới ghi sổ được.
- Tồn tối thiểu, Tồn tối đa: mức chung cả đơn vị, dùng cho [[purchase/reorder]].
- Không được khuyến mại: hàng cấm khuyến mại theo quy định (rượu, thuốc lá…) — chương trình ở [[sales/promotions]] không giảm, không tặng mặt hàng này.

# Phần mềm tự kiểm tra
- Mã hàng tối đa 40 ký tự, không trùng; Tên hàng tối đa 300; Đơn vị tính tối đa 30.
- Giá, tồn tối thiểu, tồn tối đa không âm; tồn tối đa (khác 0) không nhỏ hơn tồn tối thiểu.
- Bảo hành 0–240 tháng; thời gian mua / sản xuất 0–365 ngày.
- Tài khoản phải là tài khoản chi tiết đang dùng.
- Đã có phát sinh nhập xuất: không bật / tắt theo dõi serial; đã xuất hoặc chuyển kho không chọn lô thì không đổi sang giá đích danh. Đã có phát sinh hoặc tồn đầu kỳ: không bật / tắt theo dõi lô, không chuyển thành Dịch vụ — lập mã hàng mới.
- Đơn vị quy đổi: tối đa 10 đơn vị; hệ số lớn hơn 0, tối đa 6 số lẻ (hệ số 1 dùng cho hai tên gọi của cùng một đơn vị, ví dụ Chiếc và Cái); chỉ một mặc định bán, một mặc định mua.
- Mặt hàng đã dùng trên chứng từ không xoá được — bỏ tick Đang sử dụng.

# Lưu ý
! Đổi cách tính giá xuất kho ảnh hưởng mọi tháng chưa khoá: phải chạy lại [[inventory/recalc-cost]]. Nên chọn Đích danh ngay từ đầu — các phiếu xuất lập trước khi đổi không chỉ ra lô.
- Nhập nhiều mặt hàng từ Excel: [[sys/import]], loại Mặt hàng, vật tư, dịch vụ.

# Liên quan
- [[inventory/opening]], [[inventory/stock-summary]], [[inventory/item-ledger]], [[sales/price-lists]], [[purchase/price-lists]].`;

g['inventory/item-groups'] = `# Màn này dùng để làm gì
Danh mục nhóm hàng để phân loại hàng hoá, nguyên vật liệu, thành phẩm, dịch vụ. Nhóm hàng dùng để lọc và xem số liệu kho theo nhóm, và là phạm vi áp dụng cho kế hoạch kiểm chất lượng, chương trình khuyến mại, chính sách hoa hồng, chiết khấu theo doanh số. Nhóm không chứa tài khoản: tài khoản kho, doanh thu, giá vốn khai ở từng mặt hàng.

# Trước khi bắt đầu
- Thống nhất cách phân nhóm (theo ngành hàng, theo công dụng…) vì mỗi mặt hàng chỉ thuộc một nhóm.
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Các bước thực hiện
1. Bấm Thêm.
2. Ghi Mã nhóm, Tên nhóm (bắt buộc).
3. Giữ tick Đang sử dụng. Bấm Lưu (Ctrl+Enter).
4. Gắn nhóm cho mặt hàng ở ô Nhóm hàng trên [[inventory/items]].

# Sửa, xoá
- Chọn dòng, bấm Sửa hoặc nhấp đúp. Chuột phải vào dòng có Sửa, Xoá, Lịch sử thay đổi….
- Không dùng nhóm nữa: bỏ tick Đang sử dụng. Nhóm không còn hiện khi chọn cho mặt hàng, dòng hiện mờ trên lưới.

# Các ô / cột chính
- Số mặt hàng: số mặt hàng đang gắn với nhóm, gồm cả mặt hàng đã ngưng dùng.

# Phần mềm tự kiểm tra
- Mã nhóm tối đa 30 ký tự, không trùng; Tên nhóm tối đa 200 ký tự.
- Nhóm đang gắn với mặt hàng, chương trình khuyến mại, chính sách hoa hồng hoặc chiết khấu theo doanh số thì không xoá được.

# Lưu ý
! Xoá nhóm thì kế hoạch kiểm chất lượng áp cho nhóm đó cũng bị xoá theo. Kiểm tra thẻ Kế hoạch kiểm ở [[inventory/quality]] trước khi xoá.
- Nhập nhiều nhóm từ Excel: [[sys/import]], loại Nhóm hàng (ghép theo mã nhóm). Khi nhập danh mục mặt hàng, mã nhóm chưa có được tự tạo.
- Lưới lọc, xuất Excel được.

# Liên quan
- [[inventory/items]], [[inventory/stock-summary]], [[inventory/bin-stock]], [[sales/promotions]], [[sales/commission-rules]], [[sales/rebates]].`;

g['inventory/warehouses'] = `# Màn này dùng để làm gì
Danh mục kho: kho của đơn vị, kho hàng gửi bán ở đại lý, kho tại bên nhận gia công. Kho là thông tin bắt buộc trên dòng hàng tồn kho của chứng từ mua, bán, nhập, xuất, chuyển kho. Nếu kho có tài khoản kho riêng thì mọi bút toán nhập xuất của kho ghi vào tài khoản đó thay cho tài khoản của mặt hàng.

# Trước khi bắt đầu
- Kho gửi đại lý, kho gia công: khai đối tượng trước ở [[sales/customers]] hoặc [[purchase/suppliers]].
- Kho có TK riêng: bật Tính giá xuất kho theo từng kho ở [[sys/companies]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm kho
1. Bấm Thêm.
2. Ghi Mã kho, Tên kho (bắt buộc); Địa chỉ, Thủ kho.
3. Chọn TK kho riêng nếu cần; để trống = theo mặt hàng.
4. Chọn Đối tượng với kho đại lý hoặc kho tại bên gia công.
5. Tick Bắt buộc ghi vị trí nếu kho quản lý theo ngăn / kệ.
6. Tick Kho tại bên gia công nếu kho chứa nguyên vật liệu giao gia công ngoài.
7. Bấm Lưu (Ctrl+Enter).
- Sửa: bấm Sửa hoặc nhấp đúp. Xoá: bấm Xoá. Nút Vị trí trong kho mở [[inventory/bins]].

# Các ô / cột chính
- TK kho riêng: tài khoản chi tiết đầu 15. Kho hàng gửi bán đại lý chọn 157: chuyển kho sang đây ghi Nợ 157 / Có TK kho đi, bán từ kho này giá vốn ghi Có 157.
- Kho tại bên gia công: dùng cho [[inventory/subcontract]]. TK kho riêng để trống (giữ TK của nguyên vật liệu) hoặc chọn TK 154 theo quy định của đơn vị.
- Bắt buộc ghi vị trí: phiếu nhập, xuất, chuyển lập tay phải ghi vị trí từng dòng. Chứng từ phần mềm tự lập (tính giá thành, lắp ráp, kiểm kê) không bị chặn; hàng nhập không ghi vị trí nằm ở "chưa xếp vị trí".
- Số vị trí: số ngăn / kệ đã khai của kho.

# Phần mềm tự kiểm tra
- Mã kho tối đa 30 ký tự, không trùng; Tên kho tối đa 200 ký tự.
- TK kho riêng phải đầu 15, có trong hệ thống tài khoản, là tài khoản chi tiết và đơn vị phải bật tính giá theo từng kho.
- Kho đã có phát sinh hoặc tồn đầu kỳ: không đổi TK kho riêng được — lập kho mới.
- Kho tại bên gia công phải chọn đối tượng là nhà cung cấp. Kho đang dùng cho lệnh gia công: không bỏ đánh dấu, không đổi bên gia công.
- Kho đã dùng trên chứng từ, tồn đầu kỳ… không xoá được — bỏ tick Đang sử dụng.

# Lưu ý
! Quyết định TK kho riêng trước khi nhập tồn đầu kỳ hoặc lập chứng từ đầu tiên của kho.
! Xoá kho chưa có phát sinh thì các vị trí đã khai của kho cũng bị xoá theo.
- Nhập nhiều kho từ Excel: [[sys/import]], loại Kho. Tệp này không có cột TK kho riêng, đối tượng, kho gia công — sửa tiếp ở đây.

# Liên quan
- [[inventory/opening]], [[inventory/by-warehouse]], [[inventory/transfers]], [[inventory/recalc-cost]].`;

g['inventory/bins'] = `# Màn này dùng để làm gì
Khai báo vị trí (ngăn, kệ, ô) trong từng kho và xem mỗi vị trí đang chứa bao nhiêu mặt hàng, tổng số lượng, còn trống bao nhiêu. Vị trí chỉ quản lý số lượng: không ảnh hưởng giá vốn, không sinh bút toán. Thủ kho dùng vị trí để biết hàng nằm ở đâu khi nhập, xuất, chuyển và kiểm kê.

# Trước khi bắt đầu
- Khai kho ở [[inventory/warehouses]]. Muốn buộc người lập phiếu ghi vị trí: tick Bắt buộc ghi vị trí ở kho đó.
- Thống nhất cách đặt mã, vd K1-T2-O3 = kệ 1, tầng 2, ô 3.
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm vị trí
1. Bấm Thêm.
2. Chọn Kho, ghi Mã vị trí (bắt buộc); ghi Tên / mô tả.
3. Ghi Sức chứa nếu muốn theo dõi chỗ trống; tick Chặn khi vượt sức chứa nếu không cho xếp quá.
4. Bấm Lưu (Ctrl+Enter).
- Nhiều vị trí một lúc: bấm Nhập từ Excel để mở [[inventory/bin-import]].
- Sửa, xoá: chọn dòng rồi bấm Sửa, Xoá. Nút Lịch sử xem các lần thay đổi.

# Đưa hàng lên vị trí
- Tồn đầu kỳ và hàng nhập không ghi vị trí nằm ở "chưa xếp vị trí". Xếp lên kệ bằng nút Điều chuyển vị trí ([[inventory/bin-moves]]) hoặc tệp Excel.
- Hàng nhập mới: ghi vị trí ngay trên dòng phiếu nhập.

# Các ô / cột chính
- Số mặt hàng, Tổng số lượng: theo chứng từ đã ghi sổ và phiếu điều chuyển vị trí, cộng mọi mặt hàng theo đơn vị cơ bản.
- Sức chứa: tổng số lượng tối đa của mọi mặt hàng; trống = không giới hạn.
- Còn trống, % đầy: tính từ Sức chứa, chỉ có khi đã khai sức chứa.
- Chặn khi đầy: có tick thì chứng từ, phiếu điều chuyển làm vị trí vượt sức chứa bị từ chối; không tick thì chỉ hiện còn trống / đầy. Kiểm kê không bị chặn vì ghi theo thực tế.

# Phần mềm tự kiểm tra
- Mã vị trí tối đa 30 ký tự, tự đổi thành chữ hoa, không trùng trong cùng kho (kho khác được trùng).
- Sức chứa lớn hơn 0, tối đa 3 số lẻ. Không khai sức chứa thì phần mềm tự bỏ tick chặn.
- Vị trí đã có chứng từ không đổi sang kho khác được — lập vị trí mới ở kho kia.
- Vị trí đã dùng trên chứng từ không xoá được — bỏ tick Đang sử dụng.
- Khi lập chứng từ: vị trí phải thuộc đúng kho của dòng; tồn của từng vị trí không được âm ở bất kỳ ngày nào.

# Lưu ý
- Hạ sức chứa dưới số đang có không làm sai chứng từ cũ; chỉ những lần xếp thêm hàng sau đó mới bị chặn.
- Lưới lọc theo kho, xuất Excel được.

# Liên quan
- [[inventory/bin-stock]], [[inventory/bin-moves]], [[inventory/stocktakes]], [[inventory/receipts]].`;

g['inventory/bin-import'] = `# Màn này dùng để làm gì
Khai hàng loạt vị trí trong kho và xếp hàng đang "chưa xếp vị trí" lên kệ bằng tệp Excel. Thường dùng khi bắt đầu quản lý theo vị trí, hoặc sau khi nhập tồn đầu kỳ. Màn này là màn nhập dữ liệu chung, mở sẵn ở loại Vị trí trong kho (ngăn / kệ). Chỉ thay đổi số lượng theo vị trí, không thay đổi tồn của kho, không sinh bút toán.

# Trước khi bắt đầu
- Kho đã có ở [[inventory/warehouses]]; xếp hàng thì mặt hàng đã có ở [[inventory/items]].
- Tồn đầu kỳ đã nhập ở [[inventory/opening]], các phiếu nhập đã ghi sổ.
- Quyền: sửa danh mục.

# Các bước thực hiện
1. Ở danh sách bên trái chọn loại: Vị trí trong kho (ngăn / kệ) trước, Xếp hàng vào vị trí sau.
2. Bấm Tải tệp mẫu, điền dữ liệu, giữ nguyên tên cột.
3. Bấm Chọn tệp Excel…, rồi bấm Kiểm tra. Lưới hiện kết quả từng dòng: Thêm mới, Cập nhật hoặc Lỗi.
4. Còn dòng lỗi thì sửa tệp, chọn lại và kiểm tra lại.
5. Hết lỗi, bấm Nhập vào phần mềm.
6. Kiểm kết quả ở [[inventory/bins]], [[inventory/bin-stock]].

# Cột của tệp Vị trí trong kho
- Mã kho, Mã vị trí: bắt buộc. Ghép theo hai cột này: đã có thì cập nhật, chưa có thì thêm. Mã vị trí tự đổi thành chữ hoa.
- Tên / mô tả, Ghi chú: ô trống giữ nguyên giá trị cũ.
- Sức chứa: lớn hơn 0, tối đa 3 số lẻ. Vị trí đã có mà để trống thì giữ sức chứa cũ; muốn bỏ sức chứa thì sửa ở danh mục.
- Chặn khi vượt sức chứa: ghi x để chặn; phải có Sức chứa.
- Đang dùng: ghi 0 hoặc không để ngưng dùng. Vị trí mới để trống = đang dùng; vị trí đã có để trống = giữ nguyên.

# Cột của tệp Xếp hàng vào vị trí
- Mã kho, Mã vị trí, Mã hàng, Số lượng: bắt buộc. Số lượng theo đơn vị cơ bản, lớn hơn 0, tối đa 3 số lẻ.
- Ngày: trống = ngày bắt đầu dùng phần mềm (xếp tồn đầu kỳ).
- Ghi chú: không bắt buộc.
- Các dòng cùng kho, cùng ngày được gom thành một phiếu điều chuyển vị trí; số phiếu hiện ở cột Ghi chú của kết quả.

# Phần mềm tự kiểm tra
- Nhập tệp Xếp hàng vào vị trí cần thêm quyền lập / sửa chứng từ vì phần mềm lập phiếu điều chuyển vị trí.
- Tệp .xlsx tối đa 10 MB, 5.000 dòng; thiếu cột bắt buộc thì từ chối cả tệp.
- Chỉ ghi khi không còn dòng lỗi nào: có một dòng lỗi là không dòng nào được ghi.
- Kho, vị trí, mặt hàng phải có sẵn; dịch vụ không xếp vị trí được; trùng kho + mã vị trí trong tệp vị trí là lỗi.
- Ngày không trước ngày bắt đầu dùng phần mềm.
- Hàng chưa xếp vị trí của kho tại ngày đó và các ngày sau phải đủ; thiếu thì cả nhóm cùng kho, cùng ngày báo lỗi và ghi rõ số thiếu.
- Vị trí bật chặn mà vượt sức chứa thì báo lỗi.

# Lưu ý
! Mỗi lần nhập tệp Xếp hàng vào vị trí lập phiếu mới, không ghép với lần trước. Nhập lại cùng một tệp sẽ xếp thêm lần nữa nếu hàng chưa xếp còn đủ.
! Lần nhập ở màn này không hoàn tác được. Xếp nhầm thì xoá phiếu ở [[inventory/bin-moves]]; khai nhầm vị trí thì sửa ở [[inventory/bins]].
- Khung Đối chiếu số dư đầu kỳ bên phải dùng cho việc nhập số dư ban đầu, không liên quan vị trí.
- Nút Lịch sử nhập: xem các lần nhập trước của bạn.

# Liên quan
- [[inventory/bins]], [[inventory/bin-moves]], [[inventory/bin-stock]], [[sys/import]].`;

g['inventory/opening'] = `# Màn này dùng để làm gì
Nhập số lượng và giá trị hàng tồn kho tại ngày bắt đầu dùng phần mềm, theo từng mặt hàng, kho và lô (nếu có). Đây là số đầu để tính giá xuất kho, thẻ kho, nhập xuất tồn. Màn này không ghi sổ cái: số dư Nợ của TK 152, 153, 155, 156 nhập riêng ở [[gl/opening]]; dải đối chiếu phía trên cho biết hai bên đã khớp chưa.

# Trước khi bắt đầu
- Mặt hàng: [[inventory/items]] — chọn đúng cách tính giá, theo dõi lô, hạn dùng, serial trước khi nhập tồn.
- Kho: [[inventory/warehouses]]. Ngày bắt đầu sử dụng hiện trên thanh công cụ, khai ở [[sys/companies]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm, sửa, xoá.

# Thêm dòng tồn
1. Bấm Thêm.
2. Chọn Mặt hàng (không có dịch vụ), Kho.
3. Hàng theo lô: ghi Số lô, Ngày nhập lô; ghi Hạn dùng nếu mặt hàng theo dõi hạn dùng.
4. Ghi Số lượng (đơn vị cơ bản) và Giá trị (VND). Đơn giá bình quân tự tính để kiểm tra.
5. Bấm Lưu.
6. Mặt hàng theo dõi serial: chọn dòng, bấm Serial, dán mỗi dòng một số serial hoặc dùng Tạo dãy, bấm Chọn. Cột Serial hiện số đã khai / số lượng, chữ đỏ khi chưa đủ.
- Nhập nhiều dòng: [[sys/import]], loại Tồn kho đầu kỳ.

# Sửa, xoá
- Chọn dòng, bấm Sửa hoặc nhấp đúp. Mặt hàng, Kho, Số lô không sửa được — nhập sai thì xoá dòng và thêm lại.

# Các ô / cột chính
- Số lô: trống = không theo lô. Mặt hàng theo dõi lô để trống thì phần mềm tự sinh số lô theo mẫu ở [[sys/settings]] và lấy ngày nhập lô là ngày bắt đầu sử dụng.
- Ngày nhập lô: hàng nhập trước xuất trước xuất lô có ngày cũ trước. Chỉ ghi được khi có số lô.
- TK kho: TK kho riêng của kho, không có thì TK của mặt hàng, không có nữa thì theo loại hàng.

# Đối chiếu với sổ cái
- Dải xanh: giá trị tồn bằng số dư đầu kỳ của từng TK. Dải vàng: chưa khớp, kèm số lệch.
- Dải này chỉ xét các TK đầu 152, 153, 155, 156. Kho có TK riêng khác (vd 157) phải tự so với [[gl/opening]].

# Phần mềm tự kiểm tra
- Số lượng, giá trị không âm; số lượng tối đa 3 số lẻ; giá trị là số nguyên.
- Số lô tối đa 60 ký tự. Mặt hàng theo dõi hạn dùng phải có hạn dùng.
- Không nhập, sửa, xoá khi tháng của ngày bắt đầu sử dụng đã khoá sổ — [[gl/periods]].
- Số lượng không nhỏ hơn số đã xuất theo lô này hoặc số serial đã khai; số serial không nhiều hơn số lượng.
- Lô đã được chọn trên chứng từ xuất thì không xoá; lô thuộc hồ sơ thu hồi đang mở thì không sửa, không xoá.
- Sau khi đổi, tồn kho không được âm ở bất kỳ ngày nào; serial đã xuất thì không bỏ được.

# Lưu ý
! Mặt hàng + kho + số lô đã có thì nút Thêm báo lỗi: chọn dòng đó rồi bấm Sửa. Nhập từ Excel thì số trong tệp thay số cũ, không cộng thêm.
! Sửa tồn đầu kỳ khi đã có chứng từ xuất thì phải chạy lại [[inventory/recalc-cost]] từ tháng đầu.
- Hàng tồn đầu kỳ nằm ở "chưa xếp vị trí"; xếp lên kệ ở [[inventory/bin-import]].

# Liên quan
- [[gl/opening]], [[inventory/stock-summary]], [[inventory/item-ledger]], [[inventory/lot-expiry]].`;

g['inventory/quality'] = `# Màn này dùng để làm gì
Kiểm tra chất lượng hàng nhập kho: ghi kết quả từng chỉ tiêu, kết luận số đạt / không đạt, xử lý hàng không đạt (trả nhà cung cấp, nhận có điều kiện, xuất huỷ, chuyển kho hàng lỗi, hạ cấp sang mã khác). Trong lúc chờ kiểm, hàng đã vào sổ kho nhưng bị khoá: không bán, xuất, chuyển kho được. Phần không đạt khoá tiếp đến khi xử lý xong.

# Trước khi bắt đầu
- Mặt hàng tick Kiểm tra chất lượng khi nhập ở [[inventory/items]].
- Loại phiếu nhập phải kiểm chọn ở [[sys/settings]]: hoá đơn mua, nhập kho từ nhà cung cấp, thành phẩm sản xuất / lắp ráp, hàng bán bị trả lại.
- Quyền: xem chứng từ để mở màn; ghi kết quả kiểm để lập kế hoạch, ghi kết quả; kết luận kiểm tra để kết luận, xử lý. Hai thẻ báo cáo cần quyền xem chứng từ hoặc xem báo cáo.

# Lập kế hoạch kiểm
1. Thẻ Kế hoạch kiểm, bấm Thêm kế hoạch kiểm.
2. Ghi Mã, Tên; chọn Áp cho một mặt hàng hoặc một nhóm hàng; ghi Cách lấy mẫu.
3. Kiểm theo lô lấy mẫu (TCVN 7790-1, tương đương ISO 2859-1): chọn AQL (% đơn vị không phù hợp chấp nhận được) và Mức kiểm (II thường dùng; I ít mẫu hơn, III nhiều hơn; S-1 đến S-4 khi phép thử tốn kém). Đánh dấu Chuyển đổi thường, ngặt, giảm để mức độ kiểm tự đổi theo kết quả các lô.
4. Đếm khuyết tật (vết xước, lỗ khí, lỗi hàn…): đánh dấu Ghi số khuyết tật (biểu đồ c / u) và ghi Đơn vị kiểm (tấm, m², cuộn…; trống là đơn vị). Phiếu kiểm theo kế hoạch này có khối Số khuyết tật trong mẫu, vẽ biểu đồ c / u ở [[inventory/spc]].
5. Thêm chỉ tiêu: Định tính (người kiểm chọn đạt / không đạt) hoặc Định lượng (ghi giới hạn dưới / trên, phần mềm tự xét đạt). Chỉ tiêu định lượng có ô Cỡ nhóm con: số đơn vị đo mỗi lần kiểm (1–25, mặc định 1), dùng cho [[inventory/spc]].
6. Bấm Lưu. Kế hoạch của mặt hàng được ưu tiên hơn kế hoạch của nhóm. Sửa kế hoạch không đổi phiếu kiểm đã lập.

# Kiểm và kết luận
1. Ghi sổ phiếu nhập: phần mềm tự lập mỗi dòng hàng phải kiểm một phiếu kiểm, hiện ở thẻ Phiếu kiểm tra, mục Chờ kiểm.
2. Nhấp đúp phiếu. Ghi Cỡ mẫu, Người kiểm, Ngày kiểm, kết quả từng chỉ tiêu; bấm Lưu kết quả. Bấm Biên bản, tệp để đính kèm biên bản.
   Đã chốt giới hạn kiểm soát ở [[inventory/spc]] mà kết quả vi phạm thì phần mềm cảnh báo ngay khi lưu.
   Chỉ tiêu có cỡ nhóm con lớn hơn 1: ghi đủ từng giá trị đo (ô ngoài giới hạn hiện đỏ). Giá trị đo của chỉ tiêu là trung bình; chỉ tiêu đạt khi mọi giá trị đều trong giới hạn. Để trống cả nhóm để xoá kết quả.
   Kế hoạch có AQL: phiếu ghi sẵn chữ mã, mức độ kiểm, cỡ mẫu, số chấp nhận Ac và số loại bỏ Re theo cỡ lô. Lấy đúng số mẫu, ghi Số đơn vị không phù hợp trong mẫu: không quá Ac là lô đạt, từ Re là lô không đạt (xử lý cả lô). Cỡ mẫu không nhỏ hơn cỡ lô thì kiểm 100%.
   Kế hoạch có Ghi số khuyết tật: ở khối Số khuyết tật trong mẫu bấm Thêm loại khuyết tật, chọn loại (danh mục lý do hỏng ở [[costing/defects]]) và ghi số khuyết tật — Tổng tự cộng; không ghi theo loại thì ghi thẳng Tổng số khuyết tật. Số đơn vị kiểm để trống là bằng cỡ mẫu. Khác số đơn vị không phù hợp: một đơn vị có thể có nhiều khuyết tật, nên tổng có thể lớn hơn cỡ mẫu.
3. Ghi Số đạt, Số không đạt, Ngày kết luận; có hàng không đạt thì ghi Lý do không đạt (hàng theo serial: chọn đúng serial không đạt).
4. Bấm Kết luận. Phần đạt được giải phóng.

# Xử lý hàng không đạt
1. Mở phiếu (mục Còn hàng không đạt), bấm Xử lý hàng không đạt.
2. Chọn Cách xử lý, Hàng đang ở, Ngày xử lý, Số lượng; ghi thêm các ô theo cách xử lý. Có thể chia nhiều lần.
3. Bấm Xử lý. Phần mềm lập và ghi sổ chứng từ tương ứng.
- Trả lại NCC: phiếu trả lại hàng mua. Hàng từ hoá đơn mua trả theo đơn giá, chiết khấu, thuế suất của hoá đơn — Nợ 331 / Có TK kho, giảm thuế đầu vào. Hàng từ phiếu nhập kho trả theo đơn giá phiếu nhập, không thuế, TK đối ứng như phiếu nhập.
- Nhận có điều kiện: giải phóng hàng để dùng. Ghi số tiền Giảm giá hàng mua thì lập thêm chứng từ giảm giá, giảm giá trị kho và thuế đầu vào.
- Xuất huỷ: phiếu xuất kho Nợ TK bạn chọn / Có TK kho theo giá xuất. Có người phải bồi thường: bấm Thêm người bồi thường, chọn TK Nợ 1388 (phải thu khác) hoặc 334 (trừ vào lương), người bồi thường, số tiền. Phần mềm lập thêm phiếu kế toán Nợ 1388 / 334, Có TK đã chọn ở trên; phần không bồi thường vẫn ở TK đó.
- Chuyển kho hàng lỗi: phiếu chuyển kho; hàng vẫn khoá ở kho đến, xử lý tiếp từ đó.
- Hạ cấp sang mã khác: chọn Mặt hàng hạ cấp (cùng đơn vị tính, ví dụ loại 1 xuống loại 2). Phần mềm lập lệnh lắp ráp đã thực hiện ở [[inventory/assembly]]: xuất mã không đạt Nợ 154, nhập mã hạ cấp cùng số lượng Có 154 đúng bằng giá trị đã xuất. Hàng giữ giá gốc; giá bán được thấp hơn giá gốc thì lập dự phòng giảm giá hàng tồn kho.

! Tổng tiền bồi thường không được lớn hơn giá trị hàng xuất huỷ. Người bồi thường chọn trong danh mục đối tượng (nhân viên là đối tượng đánh dấu nhân viên).

# Huỷ kết luận, huỷ xử lý
- Huỷ xử lý: bấm nút ở cuối dòng xử lý — chứng từ đã lập bị xoá (kể cả phiếu bồi thường, lệnh lắp ráp của lần hạ cấp), hàng khoá trở lại. Mã hạ cấp đã xuất dùng, không đủ tồn thì không huỷ được lần hạ cấp.
- Huỷ kết luận: chỉ khi không còn lần xử lý nào và phần đạt chưa xuất, chưa bán.

# Mức độ kiểm
Thẻ Mức độ kiểm nêu từng dòng kiểm (kế hoạch, mặt hàng, nhà cung cấp) đang kiểm thường, ngặt, giảm hay ngừng, theo quy tắc chuyển đổi của TCVN 7790-1 mục 9 (chỉ tính lô kiểm lần đầu):
- Kiểm thường: 2 trong 5 lô liên tiếp không đạt → kiểm ngặt.
- Kiểm ngặt: 5 lô liên tiếp đạt → kiểm thường; cộng dồn 5 lô không đạt → ngừng kiểm.
- Kiểm thường đủ 30 điểm chuyển đổi (lô có Ac 0 hoặc 1 đạt được 2 điểm; lô có Ac từ 2 vẫn đạt khi tính với AQL chặt hơn một bậc được 3 điểm; lô khác đưa điểm về 0): người có quyền duyệt chất lượng bấm Cho kiểm giảm, ghi căn cứ.
- Kiểm giảm: một lô không đạt → kiểm thường. Người có quyền cũng có thể bấm Về kiểm thường.
- Ngừng kiểm: bấm Cho kiểm lại khi nhà cung cấp đã khắc phục; bắt đầu lại bằng kiểm ngặt.

# Thẻ báo cáo
- Tồn chờ kiểm / không đạt: hàng đang khoá đến ngày chọn theo kho, giá trị theo đơn giá nhập. Tồn trên sổ kho vẫn gồm số này.
- Tỷ lệ không đạt theo NCC: giá trị không đạt / giá trị kiểm của các phiếu kết luận trong kỳ; dùng cho [[purchase/supplier-evaluation]].

# Phần mềm tự kiểm tra
- Số đạt + số không đạt phải bằng số lượng nhập; phải ghi đủ kết quả mọi chỉ tiêu mới kết luận được.
- Kiểm theo lô lấy mẫu: phải ghi số đơn vị không phù hợp (không quá cỡ mẫu) trước khi kết luận. Dòng kiểm đang ngừng kiểm thì không chấp nhận hàng cho đến khi người có quyền duyệt chất lượng cho kiểm lại.
- Cỡ mẫu không lớn hơn số lượng nhập. Ngày kiểm, ngày kết luận không trước ngày nhập; ngày xử lý không trước ngày kết luận; tháng phải chưa khoá sổ.
- Trả lại NCC và giảm giá hàng mua chỉ áp cho hàng nhập từ nhà cung cấp. Số lượng xử lý không vượt phần còn khoá ở chỗ chọn.
- Mỗi mặt hàng hoặc nhóm chỉ một kế hoạch đang dùng, có ít nhất một chỉ tiêu.
- Chỉ tiêu có cỡ nhóm con n: phải ghi đủ n giá trị hoặc để trống cả nhóm; giá trị đo tối đa 6 số lẻ.
- Số khuyết tật: mỗi loại một dòng, số lớn hơn 0; có số khuyết tật thì phải có cỡ mẫu hoặc số đơn vị kiểm (lớn hơn 0, tối đa 3 số lẻ).

# Lưu ý
! Phiếu nhập có dòng đã kết luận thì không sửa, xoá, bỏ ghi sổ được — huỷ xử lý và huỷ kết luận trước.
- Phiếu nhập còn chờ kiểm được sửa thì phiếu kiểm tự cập nhật theo; bỏ ghi sổ thì phiếu chờ kiểm bị bỏ.
- Mặt hàng không có kế hoạch kiểm vẫn có phiếu kiểm, chỉ kết luận số lượng.
- Kế hoạch kiểm có ô Dùng khi: nhập kho (màn này), tại công đoạn hoặc trước khi giao ([[inventory/quality-checks]]). Kế hoạch dùng tại công đoạn được để trống mặt hàng, áp cho mọi sản phẩm.
- Thành phẩm không đạt sửa được: chọn cách xử lý Đưa vào lệnh làm lại, chọn công đoạn phải làm lại và TK chi phí (thường là 621). Phần mềm lập lệnh làm lại và phiếu xuất hàng lỗi vào lệnh. Huỷ xử lý thì lệnh làm lại chưa làm gì bị xoá theo.
- Có hàng không đạt: bấm Lập phiếu không phù hợp để ghi nguyên nhân, việc khắc phục ở [[inventory/ncr]].
- Kết quả đo theo thời gian, độ ổn định của quá trình xem ở [[inventory/spc]].

# Liên quan
- [[purchase/invoices]], [[inventory/receipts]], [[purchase/returns]], [[purchase/allowances]], [[inventory/transfers]], [[inventory/spc]].`;

g['inventory/quality-checks'] = `# Màn này dùng để làm gì
Kiểm hàng ở giữa quá trình sản xuất và trước khi giao cho khách. Phần mềm tự lập phiếu chờ kiểm; chưa kiểm đạt thì công đoạn sau chưa làm được, phiếu giao chưa ghi sổ được. Kiểm ở đây không khoá tồn kho. Kiểm hàng nhập kho vẫn làm ở [[inventory/quality]].

# Trước khi bắt đầu
- Kiểm tại công đoạn: ở [[costing/operations]], thẻ Quy trình công nghệ, chọn Phải kiểm cho công đoạn cần kiểm. Lệnh đã lập thì sửa ở nút Sửa công đoạn của [[costing/production-orders]].
- Kiểm trước khi giao: đánh dấu Kiểm trước khi giao trên mặt hàng ở [[inventory/items]], hoặc Yêu cầu kiểm trước khi giao trên khách hàng ở [[sales/customers]].
- Nên lập kế hoạch kiểm ở [[inventory/quality]], thẻ Kế hoạch kiểm, chọn Dùng khi Tại công đoạn hoặc Trước khi giao. Không có kế hoạch thì chỉ kết luận số lượng.
- Quyền: ghi kết quả kiểm để ghi kết quả; kết luận kiểm tra để kết luận, huỷ kết luận.

# Kiểm tại công đoạn
1. Báo cáo công đoạn phải kiểm có số đạt: phiếu chờ kiểm hiện ở mục Chờ kiểm.
2. Nhấp đúp phiếu. Ghi Cỡ mẫu, Người kiểm, kết quả từng chỉ tiêu, bấm Lưu kết quả. Chỉ tiêu có cỡ nhóm con lớn hơn 1 thì ghi đủ từng giá trị đo, phần mềm lấy trung bình. Kế hoạch kiểm có AQL thì phiếu ghi sẵn cỡ mẫu, Ac, Re; ghi Số đơn vị không phù hợp trong mẫu (xem [[inventory/quality]], mục Mức độ kiểm). Kế hoạch có Ghi số khuyết tật thì ghi số khuyết tật theo loại ở khối Số khuyết tật trong mẫu (như [[inventory/quality]]).
3. Ghi Hỏng, loại bỏ và Cần làm lại; số Đạt tự tính. Có phần không đạt thì ghi lý do hoặc chọn lý do hỏng.
4. Bấm Kết luận. Công đoạn sau làm được đúng số đạt. Phần cần làm lại quay về công đoạn này, báo bằng nút Báo cáo làm lại ở [[costing/operations]].

# Kiểm trước khi giao
1. Lập hoá đơn kiêm xuất kho hoặc phiếu giao hàng, bấm Lưu nháp. Phần mềm lập phiếu chờ kiểm cho mặt hàng phải kiểm.
2. Kiểm, kết luận số đạt, số không đạt kèm lý do.
3. Đủ số đạt thì ghi sổ phiếu giao. Hàng không đạt đã sửa hoặc thay hàng khác: bấm Kiểm lại phần không đạt, kiểm phiếu mới. Hoặc sửa phiếu giao bớt số lượng.
4. Đơn nhận gia công ở [[costing/toll-orders]]: sản phẩm làm xong tự vào phiếu chờ kiểm, chỉ giao được số đã kiểm đạt.

# Phần mềm tự kiểm tra
- Kiểm công đoạn: đạt + hỏng + làm lại phải bằng số đưa kiểm. Kiểm giao hàng: đạt + không đạt bằng số đưa kiểm.
- Phải ghi đủ kết quả mọi chỉ tiêu mới kết luận được. Ngày kết luận không trước ngày đưa kiểm, không sau hôm nay.
- Phiếu giao đã ghi sổ thì không huỷ kết luận được. Phiếu đã có phiếu kiểm lại thì huỷ phiếu kiểm lại trước.
- Công đoạn cuối không đặt Phải kiểm được: thành phẩm kiểm khi nhập kho hoặc trước khi giao.

# Lưu ý
! Kết luận phần không đạt ở công đoạn tạo một dòng điều chỉnh trong báo cáo công đoạn của lệnh. Muốn bỏ thì huỷ kết luận, không xoá dòng đó.
- Bấm Lập phiếu không phù hợp trên phiếu có hàng không đạt để ghi nguyên nhân, việc khắc phục ở [[inventory/ncr]].
- Sửa số lượng phiếu giao còn nháp thì phiếu chờ kiểm đổi theo; xoá phiếu giao thì phiếu chờ kiểm mất theo.
- Kết quả đo, số đơn vị không phù hợp và số khuyết tật của các phiếu kiểm được vẽ thành biểu đồ kiểm soát ở [[inventory/spc]] (lọc theo nguồn kiểm: công đoạn, trước khi giao).

# Liên quan
- [[costing/defects]], [[sales/invoices]], [[sales/deliveries]], [[inventory/spc]].`;

g['inventory/spc'] = `# Màn này dùng để làm gì
Theo dõi độ ổn định của quá trình bằng biểu đồ kiểm soát Shewhart (TCVN 9945-2, tương đương ISO 7870-2), vẽ từ kết quả đo trên các phiếu kiểm nhập kho, kiểm công đoạn và kiểm trước khi giao. Biểu đồ chỉ ra lúc quá trình có nguyên nhân đặc biệt (điểm ngoài giới hạn, chuỗi điểm bất thường) để tìm và khắc phục trước khi làm ra hàng không đạt. Màn chỉ đọc số liệu kiểm, không sinh chứng từ hay bút toán.

# Trước khi bắt đầu
- Lập kế hoạch kiểm có chỉ tiêu định lượng ở [[inventory/quality]], thẻ Kế hoạch kiểm; ghi Cỡ nhóm con (số đơn vị đo mỗi lần kiểm, thường 4–5).
- Số đo tại xưởng: chọn kế hoạch đó ở cột Đo tại trạm của quy trình công nghệ ([[costing/operations]]); công nhân đo ở trạm, phiếu đo vào biểu đồ với nguồn Đo tại trạm, bấm vào điểm để xem phiếu đo.
- Biểu đồ p cần kế hoạch kiểm theo AQL và phiếu kiểm có ghi số đơn vị không phù hợp.
- Biểu đồ c / u cần kế hoạch kiểm đánh dấu Ghi số khuyết tật và phiếu kiểm có ghi số khuyết tật.
- Tỷ lệ hỏng công đoạn không cần kế hoạch kiểm: chỉ cần báo cáo công đoạn có ghi số hỏng, số cần làm lại ở [[costing/operations]] hoặc ở trạm xưởng ([[costing/shopfloor]]).
- Quyền: xem chứng từ để xem; kết luận kiểm tra để chốt, xoá giới hạn.

# Xem biểu đồ
1. Chọn Kế hoạch kiểm, Chỉ tiêu. Kế hoạch áp cho nhóm hàng thì chọn thêm mặt hàng. Lọc ngày, nguồn kiểm nếu cần.
2. Phần mềm chọn loại biểu đồ theo cỡ nhóm con n: n = 1 vẽ giá trị đơn lẻ và độ rộng di động (I-MR); n từ 2 đến 10 vẽ trung bình và độ rộng (X̄-R); n từ 11 trở lên vẽ trung bình và độ lệch chuẩn (X̄-s). Chọn Tỷ lệ đơn vị không phù hợp của lô thì vẽ biểu đồ p; giới hạn đổi theo cỡ mẫu từng lô.
   Đếm khuyết tật (một đơn vị có thể có nhiều): chọn Số khuyết tật của lô thì vẽ biểu đồ c (c̄ ± 3√c̄, LCL thấp nhất là 0) — dùng khi số đơn vị kiểm mỗi lô như nhau; chọn Số khuyết tật trên một đơn vị thì vẽ biểu đồ u (ū = tổng khuyết tật / tổng đơn vị kiểm, giới hạn ū ± 3√(ū / n) đổi theo số đơn vị kiểm n từng lô). Số đơn vị kiểm khác nhau giữa các lô thì biểu đồ c báo nên dùng biểu đồ u. Rê chuột lên điểm thấy số khuyết tật theo loại.
3. Mỗi điểm là một lần kiểm, xếp theo ngày kiểm. Rê chuột xem phiếu, giá trị, giới hạn; bấm vào điểm để mở phiếu kiểm. Bấm biểu tượng bảng để xem dạng bảng.
4. Đánh dấu các Phép kiểm nguyên nhân đặc biệt cần áp dụng (rê chuột lên số để xem nội dung): 1 điểm quá 3σ; 9 điểm liên tiếp cùng phía; 6 điểm liên tiếp cùng tăng hoặc giảm; 14 điểm lên xuống xen kẽ; 2 trong 3 điểm quá 2σ cùng phía; 4 trong 5 điểm quá 1σ cùng phía; 15 điểm liên tiếp trong ±1σ; 8 điểm liên tiếp quá 1σ. Chưa chốt giới hạn thì bật sẵn các phép 1, 2, 5, 6; đã chốt thì dùng các phép đã chọn lúc chốt gần nhất. Điểm vi phạm tô đỏ, ghi số phép kiểm và liệt kê ở bảng Điểm có dấu hiệu.

# Tỷ lệ hỏng công đoạn
Biểu đồ p của tỷ lệ hỏng từng ngày ở một trung tâm công việc, lấy thẳng từ báo cáo công đoạn (kiểm 100% hàng làm ra).
1. Bấm Tỷ lệ hỏng công đoạn ở đầu màn, chọn Trung tâm. Chọn Sản phẩm để xem riêng một sản phẩm, Máy nếu trung tâm có nhiều máy; lọc ngày nếu cần.
2. Mỗi điểm là một ngày: Đã làm = đạt + hỏng + cần làm lại của lần làm đầu ở mọi công đoạn của trung tâm trong ngày; p = (hỏng + cần làm lại) / đã làm. Giới hạn p̄ ± 3√(p̄(1 − p̄) / n) đổi theo số đã làm n của ngày; ngày làm ít thì giới hạn rộng.
3. Không tính: báo cáo làm lại (đã tính khi phát hiện cần làm lại), lệnh làm lại, ngày chỉ ghi giờ. Kết luận kiểm công đoạn có phần không đạt thì phần đó chuyển từ đạt sang hỏng / làm lại vào ngày kết luận.
4. Rê chuột lên điểm xem lệnh sản xuất, số hỏng, làm lại và lý do hỏng; bấm biểu tượng bảng để xem dạng bảng.
5. Chốt giới hạn như mục dưới: đang chọn sản phẩm thì bộ giới hạn chỉ áp cho sản phẩm đó ở trung tâm, không chọn thì áp cho cả trung tâm. Có cả hai thì báo cáo của sản phẩm đó được xét theo cả hai bộ.

# Chốt giới hạn kiểm soát
Khi chưa chốt, giới hạn là giới hạn thử tính từ chính dữ liệu đang xem. Khi quá trình đã ổn định:
1. Bấm Chốt giới hạn. Chọn khoảng dữ liệu (thường 20–25 nhóm con), ngày áp dụng, ghi Căn cứ.
2. Tích các nhóm con cần loại (đã tìm ra và khắc phục nguyên nhân đặc biệt). Bấm Chốt.
3. Các lần kiểm từ ngày áp dụng được so với giới hạn đã chốt. Quá trình thay đổi (đổi máy, đổi nguyên liệu) thì chốt bộ mới từ ngày đổi. Chốt nhầm: bấm Xoá ở dòng bộ giới hạn.

# Điểm bất thường
Khi đã chốt giới hạn, mỗi lần bấm Lưu kết quả ở phiếu kiểm, phần mềm xét nhóm con đó theo các phép kiểm của bộ giới hạn. Vi phạm thì người kiểm thấy cảnh báo ngay và phần mềm ghi một điểm bất thường; sửa số đo hết vi phạm thì điểm tự mất.
Tỷ lệ hỏng công đoạn: phần mềm xét lại ngày đó mỗi khi lưu, xoá báo cáo công đoạn (ở văn phòng hoặc trạm xưởng), kết luận hay huỷ kết luận kiểm công đoạn. Người báo thấy cảnh báo ngay; ở trạm, cảnh báo hiện khi số đã gửi được lên máy chủ. Mỗi trung tâm một điểm bất thường mỗi ngày (thêm một điểm nếu sản phẩm có bộ giới hạn riêng).
1. Bảng Điểm bất thường (cuối màn) liệt kê điểm chưa xử lý của mọi kế hoạch (hoặc kế hoạch đang chọn); ở Tỷ lệ hỏng công đoạn là của mọi trung tâm (hoặc trung tâm đang chọn). Điểm chưa xử lý cũng hiện ở chuông thông báo và [[overview/todo]].
2. Bấm Chưa xử lý ở dòng (hoặc ở cột Xử lý của bảng Điểm có dấu hiệu). Chọn Nhóm nguyên nhân: con người, máy móc thiết bị, nguyên vật liệu, phương pháp, đo lường, môi trường; ghi Nguyên nhân, Hành động khắc phục.
3. Lỗi cần xử lý hàng, giao việc: bấm Lập phiếu không phù hợp, lập xong quay lại chọn phiếu ở ô Phiếu không phù hợp. Điểm tỷ lệ hỏng công đoạn: phiếu điền sẵn theo báo cáo nhiều hàng hỏng nhất của ngày.
4. Bấm Đóng điểm. Bấm Lưu nếu chưa xong; điểm đã đóng bấm Mở lại để sửa. Dòng trên bảng thống kê số điểm đã xử lý theo nhóm nguyên nhân.

# Các ô / cột chính
- CL, UCL, LCL: đường tâm, giới hạn kiểm soát trên, dưới (±3σ). Đây không phải giới hạn yêu cầu của chỉ tiêu.
- Cp, Cpk: năng lực quá trình theo σ trong nhóm (từ R̄, s̄ hoặc MR̄). Pp, Ppk: theo độ lệch chuẩn của mọi giá trị. Chỉ tiêu chỉ có một giới hạn thì không có Cp, Pp; Cpk, Ppk tính theo phía có giới hạn.

# Phần mềm tự kiểm tra
- Biểu đồ p, c, u chỉ chốt đường tâm (p̄, c̄, ū); giới hạn mỗi lô tính từ đường tâm, với p, u theo cỡ mẫu / số đơn vị kiểm của lô. Biểu đồ p và c / u của cùng phiếu kiểm có điểm bất thường riêng.
- Chốt giới hạn phải có căn cứ, ít nhất 2 nhóm con được tính; nhóm con loại ra phải nằm trong khoảng dữ liệu. Mỗi ngày áp dụng một bộ giới hạn.
- Điểm bất thường chỉ ghi nhận khi lưu kết quả lúc đã có giới hạn chốt; chốt bộ mới không xét lại các phiếu đã lưu trước đó. Đóng điểm phải đủ nhóm nguyên nhân, nguyên nhân, hành động khắc phục; phiếu không phù hợp gắn được phải lập từ chính phiếu kiểm đó (tỷ lệ hỏng công đoạn: lập từ một công đoạn ở trung tâm có báo cáo ngày đó). Xoá bộ giới hạn thì điểm chưa xử lý của bộ đó mất theo, điểm đã đóng giữ lại.
- Chỉ vẽ các lần kiểm có đủ n giá trị theo cỡ nhóm con hiện tại; số nhóm con khác cỡ được báo ở ô Số nhóm con.
- Tỷ lệ hỏng công đoạn: mỗi trung tâm (hoặc trung tâm × sản phẩm) mỗi ngày áp dụng một bộ giới hạn; số lượng lẻ (kg, m) được tính như số đơn vị.

# Lưu ý
! Chỉ số năng lực chỉ có ý nghĩa khi quá trình ổn định — còn điểm có dấu hiệu thì tìm nguyên nhân trước.
- Biểu đồ độ phân tán (R, s, MR) chỉ xét điểm ngoài giới hạn; độ phân tán chưa ổn định thì giới hạn của biểu đồ trung bình chưa tin cậy.
- Đổi tên chỉ tiêu trong kế hoạch thì biểu đồ coi là chỉ tiêu mới.
- Có điểm vi phạm: mở phiếu kiểm, bấm Lập phiếu không phù hợp để ghi nguyên nhân, việc khắc phục ở [[inventory/ncr]].

# Liên quan
- [[inventory/quality]], [[inventory/quality-checks]], [[inventory/ncr]].`;

g['inventory/ncr'] = `# Màn này dùng để làm gì
Ghi một lỗi sản phẩm từ lúc phát hiện đến khi khắc phục xong: hàng lỗi xử lý thế nào, nguyên nhân là gì, ai làm việc gì, hạn bao giờ, đã kiểm lại thấy hết lỗi chưa. Dùng cho lỗi ở công đoạn, khi nhập kho, trước khi giao và khi khách khiếu nại. Cách làm theo yêu cầu của ISO 9001 về sản phẩm không phù hợp và hành động khắc phục.

# Trước khi bắt đầu
- Nên khai lý do hỏng ở [[costing/defects]], thẻ Lý do hỏng.
- Quyền: ghi kết quả kiểm để lập, sửa phiếu và việc; kết luận kiểm tra để kiểm lại, đóng, huỷ, mở lại.

# Lập phiếu
1. Bấm Thêm phiếu, hoặc bấm Lập phiếu không phù hợp ở phiếu kiểm ([[inventory/quality]], [[inventory/quality-checks]]), báo cáo công đoạn của lệnh ([[costing/production-orders]]), phiếu khiếu nại ([[crm/cases]]). Phần mềm điền sẵn hàng, số lượng, lệnh, khách.
2. Ghi Nội dung lỗi, Mức độ, Loại lỗi, Người phụ trách. Bấm Ảnh, tệp để đính kèm ảnh hàng lỗi.
3. Chọn Xử lý hàng lỗi: làm lại, loại bỏ, chấp nhận có điều kiện, trả nhà cung cấp. Làm lại thì bấm Lập lệnh làm lại.
4. Ghi Nguyên nhân sau khi tìm ra.

# Bồi thường sản phẩm hỏng
Sản phẩm hỏng không sửa chữa được trong sản xuất mà có người phải bồi thường (người làm hỏng, nhà cung cấp…):
1. Phiếu phải gắn lệnh sản xuất và Xử lý hàng lỗi là Loại bỏ.
2. Bấm Ghi bồi thường, chọn Ngày ghi sổ; mỗi người một dòng: TK Nợ 1388 hoặc 334, người bồi thường, số tiền.
3. Bấm Ghi bồi thường. Phần mềm lập phiếu kế toán đã ghi sổ Nợ 1388 / 334, Có 154 theo vụ việc của lệnh. Khi tính giá thành ở [[costing/run]], khoản này được trừ khỏi chi phí của lệnh như thu hồi.
4. Ghi sai: bấm Xoá ở dòng Bồi thường rồi ghi lại.

# Khắc phục và đóng
1. Bấm Thêm việc: Xử lý ngay, Khắc phục nguyên nhân hoặc Phòng ngừa; ghi người làm, hạn.
2. Làm xong: mở việc, ghi Ngày xong và Kết quả.
3. Mọi việc xong thì bấm Kiểm lại hiệu lực: ghi đã kiểm thế nào, chọn Có hiệu lực hoặc Chưa hiệu lực. Chưa hiệu lực thì thêm việc mới.
4. Bấm Đóng phiếu. Lỗi đơn lẻ không cần giao việc: bấm Sửa, ghi Không cần khắc phục vì, rồi đóng.
5. Bấm In để có phiếu giấy cho các bên ký.

# Phần mềm tự kiểm tra
- Đóng phiếu phải có cách xử lý hàng lỗi, nguyên nhân, và việc khắc phục đã kiểm lại có hiệu lực (hoặc lý do không cần khắc phục).
- Việc đã xong phải có kết quả. Việc đã xong không xoá được. Phiếu đã có việc thì không xoá, chỉ huỷ.
- Mỗi phiếu ghi bồi thường một lần; phiếu đã ghi bồi thường thì xoá bút toán bồi thường trước khi xoá phiếu.
- Kiểm lại chỉ khi mọi việc đã xong; ngày kiểm lại không trước ngày xong việc cuối cùng.

# Lưu ý
- Việc quá hạn hiện chữ đỏ và nhắc ở Việc cần làm.
- Phiếu đã đóng chỉ xem; sửa thì bấm Mở lại.
- Phiếu lập từ khiếu nại tra lại được theo khiếu nại đó.

# Liên quan
- [[inventory/quality-checks]], [[costing/defects]], [[crm/cases]].`;

g['inventory/recalls'] = `# Màn này dùng để làm gì
Lập và theo dõi hồ sơ thu hồi sản phẩm theo lô. Hồ sơ chụp kết quả truy xuôi của lô lỗi: các lô liên quan (lô gốc, thành phẩm làm từ lô, hàng khách trả lại) và từng lần bán, giao hàng. Trong lúc hồ sơ mở, phần mềm có thể chặn các lô này và giúp theo dõi đã liên hệ, đã thu hồi của khách nào. Hồ sơ không tự sinh bút toán; hàng trả lại, xuất huỷ lập bằng chứng từ riêng.

# Trước khi bắt đầu
- Mặt hàng phải tick Theo dõi lô hoặc tính giá Đích danh ở [[inventory/items]], để phiếu xuất chỉ ra lô. Không thì hồ sơ không tìm được khách đã mua và không chặn được lô.
- Nên xem trước ở [[inventory/lot-trace]]; nút Lập hồ sơ thu hồi ở đó mở sẵn mặt hàng và lô.
- Quyền: xem chứng từ để mở màn; lập / cập nhật hồ sơ thu hồi để lập, sửa; đóng / mở lại / xoá hồ sơ là quyền riêng.

# Lập hồ sơ
1. Bấm Lập hồ sơ; chọn mặt hàng, số lô.
2. Ghi Ngày lập hồ sơ, Lý do thu hồi (bắt buộc), Mô tả.
3. Giữ tick Chặn lô nếu phải dừng bán ngay.
4. Bấm Lập hồ sơ. Số hồ sơ tự cấp dạng TH + năm tháng + số thứ tự.

# Theo dõi thu hồi
1. Nhấp đúp hồ sơ. Thẻ Lô trong hồ sơ: bỏ tick lô không cần thu hồi (lô gốc luôn thuộc phạm vi).
2. Thẻ Khách hàng: nhấp đúp từng lần bán, chọn Tình trạng (Chưa liên hệ, Đã thông báo, Đã thu hồi, Không thu hồi được), ghi Ngày thông báo, Người liên hệ, Ghi chú; bấm Lưu.
3. Khách trả hàng: lập [[sales/returns]] từ đúng chứng từ bán — cột Đã trả lại tự cập nhật. Tình trạng của khách vẫn do bạn chọn.
4. Có chứng từ mới sau khi lập hồ sơ: bấm Cập nhật theo truy xuất để thêm lô, lần bán mới. Lô đã bỏ khỏi phạm vi được giữ nguyên.
5. Xử lý hàng còn trong kho: trả nhà cung cấp, chuyển kho cách ly hoặc xuất huỷ.

# Đóng, mở lại, xoá
- Đóng hồ sơ: ghi Ngày đóng, Kết quả thu hồi. Lô còn tồn thì phải xử lý trước, hoặc tick Giải phóng lô khi đánh giá lại là dùng được. Đóng xong lô hết bị chặn.
- Mở lại: hồ sơ đã đóng, nếu lô chưa có hồ sơ khác đang mở.
- Xoá: chỉ khi mọi khách còn ở Chưa liên hệ.

# Chặn lô nghĩa là gì
- Từ ngày lập hồ sơ: không lập được hoá đơn bán, phiếu giao hàng, phiếu xuất cho sản xuất, lắp ráp, chi phí sản xuất (621, 154) với lô trong phạm vi.
- Vẫn được: trả lại nhà cung cấp, chuyển kho, xuất khác (xuất huỷ).
- Bỏ tick Chặn lô rồi bấm Lưu thông tin để bỏ chặn mà chưa đóng hồ sơ.

# Phần mềm tự kiểm tra
- Ô chọn mặt hàng khi tìm lô chỉ có mặt hàng theo dõi lô hoặc tính giá đích danh.
- Mỗi mặt hàng + lô chỉ một hồ sơ đang mở.
- Đã thông báo, Đã thu hồi phải có ngày thông báo, không trước ngày lập hồ sơ; Không thu hồi được phải ghi lý do.
- Đóng hồ sơ khi không còn khách ở Chưa liên hệ hoặc Đã thông báo; ngày đóng không trước ngày lập.

# Lưu ý
! Khi hồ sơ mở, chứng từ nhập của các lô và chứng từ bán trong hồ sơ không sửa, xoá, bỏ ghi sổ được; dòng tồn đầu kỳ của lô cũng vậy.
- Chỉ xét chứng từ đã ghi sổ: ghi sổ hết phiếu nháp trước khi lập hồ sơ.
- Tiến độ % = số lần bán Đã thu hồi hoặc Không thu hồi được / tổng số lần bán.

# Liên quan
- [[inventory/lot-trace]], [[sales/returns]], [[purchase/returns]], [[inventory/issues]], [[inventory/transfers]].`;

g['inventory/serials'] = `# Màn này dùng để làm gì
Tra cứu từng số serial: đang ở kho nào, đã bán cho khách nào, đã xuất dùng hay đã trả nhà cung cấp, kèm toàn bộ lịch sử nhập – xuất – chuyển kho và các lần bảo hành. Thủ kho dùng để xác định đường đi của một thiết bị; bộ phận bảo hành dùng để kiểm tra hạn bảo hành. Màn chỉ xem, không ghi sổ.

# Trước khi bắt đầu
- Mặt hàng tick Theo dõi số serial ở [[inventory/items]].
- Serial được ghi trên dòng chứng từ nhập, xuất, chuyển kho, bán, trả lại; hàng có sẵn khai ở nút Serial của [[inventory/opening]].
- Quyền: xem chứng từ; lập / sửa chứng từ để lập phiếu bảo hành.

# Các bước thực hiện
1. Gõ serial hoặc mã hàng vào ô tìm, nhấn Enter. Có thể gõ một phần của số serial.
2. Lọc thêm theo mặt hàng (chỉ hiện mặt hàng theo dõi serial) và tình trạng.
3. Chọn một dòng: khung Lịch sử bên dưới liệt kê các chứng từ theo ngày. Bấm số chứng từ để mở.
4. Cần tiếp nhận sửa chữa: bấm Lập phiếu bảo hành — mở [[sales/warranty]] với serial đang chọn.
5. Serial đã bán: bấm In giấy bảo hành để in theo chứng từ bán gần nhất.

# Các ô / cột chính
- Tình trạng: Trong kho; Đã bán (lần ra kho gần nhất là hoá đơn bán hoặc phiếu giao hàng); Đã xuất (phiếu xuất kho khác); Đã trả NCC. Serial chỉ mới có trên phiếu nháp hiện Chưa nhập.
- Kho: kho đang giữ serial, trống khi serial đã ra khỏi kho.
- Khách hàng, Ngày bán: theo lần bán gần nhất; khách trả lại hàng thì hai ô này trống trở lại.
- Bảo hành đến: ngày bán + số tháng bảo hành lúc bán, trừ 1 ngày; chữ đỏ khi đã hết hạn.
- Ghi sổ (khung Lịch sử): Nháp = chứng từ chưa ghi sổ, chưa được tính vào tình trạng.
- Kho nhận: kho đến của phiếu chuyển kho.

# Phần mềm tự kiểm tra khi ghi chứng từ
- Số serial phải bằng số lượng của dòng mới ghi sổ được; serial tối đa 60 ký tự, không ghi trùng trong một dòng.
- Serial đang ở kho thì không nhập lại; chưa nhập hoặc đã ra khỏi kho thì không xuất; phải xuất đúng kho đang giữ.
- Serial đang chờ kiểm hoặc không đạt kiểm tra chất lượng thì không xuất được — xem [[inventory/quality]].
- Giấy bảo hành chỉ in khi serial đang ở tình trạng Đã bán và lần bán có thời hạn bảo hành.

# Lưu ý
- Lọc theo tình trạng trên toàn bộ serial; mỗi lần tìm hiện tối đa 5.000 kết quả, nhiều hơn thì chọn mặt hàng hoặc gõ thêm số serial.
- Hoá đơn bán lập từ phiếu giao hàng không ghi serial; serial nằm ở phiếu giao.
- Muốn sửa serial ghi sai: sửa trên chứng từ gốc, hoặc ở tồn đầu kỳ nếu là hàng có sẵn.
- Cả hai lưới xuất Excel được.

# Liên quan
- [[sales/serials]], [[sales/warranty]], [[inventory/receipts]], [[inventory/issues]], [[inventory/transfers]].`;

g['inventory/lot-trace'] = `# Màn này dùng để làm gì
Truy xuất đường đi của một lô hàng theo hai chiều. Truy xuôi: lô đã xuất đi đâu, làm ra thành phẩm nào, khách hàng nào đã nhận và đã trả lại bao nhiêu. Truy ngược: lô này làm từ những lô nguyên vật liệu nào, của nhà cung cấp nào. Dùng khi hàng có lỗi, khi khách khiếu nại hoặc khi cần chứng minh nguồn gốc. Màn chỉ xem, không ghi sổ.

# Trước khi bắt đầu
- Mặt hàng tick Theo dõi lô, hoặc tính giá Đích danh, ở [[inventory/items]]. Phiếu xuất phải chọn lô thì mới nối được lô với nơi nhận.
- Chứng từ nhập, xuất, bán đã ghi sổ. Chứng từ nháp không được xét.
- Quyền: xem báo cáo; lập hồ sơ thu hồi cần thêm quyền lập / cập nhật hồ sơ thu hồi.

# Các bước thực hiện
1. Chọn Mặt hàng, rồi chọn Số lô. Danh sách lô ghi sẵn ngày nhập, hạn dùng, số tồn, lô đang thu hồi.
2. Chọn Truy xuôi (đi đâu) hoặc Truy ngược (từ đâu).
3. Bấm Truy xuất. Dòng tóm tắt cho biết số lô liên quan, số khách đã nhận, số đã trả lại, tồn hiện tại.
4. Xem từng thẻ; nhấp đúp dòng chứng từ để mở chứng từ, nhấp đúp một lô ở thẻ Lô liên quan để truy tiếp từ lô đó.
5. Truy xuôi thấy cần thu hồi: bấm Lập hồ sơ thu hồi — xem [[inventory/recalls]].

# Các thẻ kết quả
- Lô liên quan: lô truy xuất, thành phẩm dùng lô, hàng khách trả lại, lô nguồn. Bậc = số lần chuyển tiếp tính từ lô truy xuất.
- Khách hàng: từng lần bán, giao hàng; Còn ở khách = SL đã nhận − Đã trả lại.
- Các lần xuất: mọi phiếu xuất của lô kèm loại xuất (bán, giao hàng, sản xuất, lắp ráp, gia công ngoài, trả nhà cung cấp, chuyển kho, khác).
- Nhà cung cấp (truy ngược): chứng từ nhập của các lô nguồn. Bên dưới liệt kê nguyên vật liệu không theo dõi lô đã dùng — không truy tiếp được.
- Mối nối: lô vào, lô ra và lệnh sản xuất / chứng từ nối hai lô.

# Phần mềm nối lô như thế nào
- Một lô = mặt hàng + số lô: các lần nhập cùng số lô được gộp. Lô không có số lô thì nhận theo số chứng từ nhập.
- Lệnh sản xuất: nguyên vật liệu xuất cho lệnh nối với thành phẩm của các lần báo hoàn thành lệnh đó.
- Lắp ráp, tháo dỡ, gia công ngoài: nối theo lệnh.
- Thành phẩm tính giá thành theo tháng, không theo lần báo hoàn thành: nối với mọi nguyên vật liệu xuất vào chi phí sản xuất cùng tháng (cùng vụ việc nếu có ghi).
- Hàng khách trả lại: nối với lần bán khi phiếu trả lại chỉ ra dòng bán gốc.

# Lưu ý
! Thành phẩm nối theo tháng có thể rộng hơn thực tế. Muốn truy chính xác, dùng [[inventory/production-orders]], báo hoàn thành theo lệnh và ghi số lô.
! Mặt hàng có số lô nhưng không theo dõi lô, không đích danh: phiếu xuất không ghi lô nên truy xuôi không thấy nơi nhận.
- Thấy dòng chữ đỏ "kết quả chưa đầy đủ": đã vượt 30 bậc hoặc 5.000 lô — truy từ một lô ở giữa chuỗi.
- Tồn hiện tại của lô đã trừ cả phiếu xuất nháp đang giữ hàng.
- Các lưới xuất Excel được để gửi khách hàng, nhà cung cấp.

# Liên quan
- [[inventory/recalls]], [[inventory/lot-expiry]], [[inventory/production-orders]], [[inventory/assembly]], [[inventory/subcontract]].`;

g['inventory/recalc-cost'] = `# Màn này dùng để làm gì
Tính lại giá xuất kho theo tháng. Khi ghi sổ phiếu xuất, hàng bình quân được tạm tính theo bình quân đến ngày chứng từ; cuối tháng chạy màn này để lấy đúng bình quân gia quyền cả tháng. Phần mềm cập nhật giá vốn trên chứng từ đã ghi sổ và dựng lại bút toán, thẻ kho, sổ cái theo giá mới.

# Trước khi bắt đầu
- Ghi sổ hết chứng từ mua, nhập, xuất, bán, chuyển kho, chi phí mua trong tháng: chứng từ nháp không được tính.
- Tồn đầu kỳ đã đúng ở [[inventory/opening]]. Cách tính giá của từng mặt hàng: [[inventory/items]].
- Tính chung toàn đơn vị hay theo từng kho: ô Tính giá xuất kho theo từng kho ở [[sys/companies]].
- Quyền: xem chứng từ để mở màn; ghi sổ chứng từ để tính giá.

# Các bước thực hiện
1. Chọn Từ tháng, đến tháng. Chọn ngày nào cũng lấy trọn tháng đó.
2. Bấm Tính giá, xác nhận.
3. Xem kết quả: số tháng, số chứng từ, số mặt hàng. Bấm Xem nhập xuất tồn để kiểm tra.
4. Có dải vàng (chứng từ kho bị sửa trong lúc tính): tính lại từ tháng đó khi không còn ai nhập liệu.

# Cách tính theo từng mặt hàng
- Bình quân: đơn giá = (giá trị tồn đầu tháng + nhập mua, nhập khác, chi phí mua − trả lại hàng mua) ÷ số lượng tương ứng, lấy 4 số lẻ. Mọi lần xuất trong tháng dùng chung đơn giá này. Số lượng không dương thì dùng Giá mua khai ở mặt hàng.
- Nhập trước xuất trước: lấy giá lần lượt từ lô cũ nhất, bắt đầu từ tồn đầu kỳ, theo ngày chứng từ.
- Đích danh: lấy giá của đúng lô đã chọn trên chứng từ xuất.
- Hàng bán bị trả lại có chỉ ra dòng bán gốc: nhập lại theo giá vốn đã xuất của dòng đó.
- Hoá đơn lập từ phiếu giao hàng: lấy giá vốn của phiếu giao.
- Tính theo từng kho: mỗi kho có đơn giá riêng; hàng chuyển đến tính theo đơn giá của kho đi. Không bật thì cả đơn vị chung một đơn giá mỗi mặt hàng.

# Những gì được cập nhật
- Hoá đơn bán, hàng bán trả lại, phiếu xuất kho, chuyển kho, trả lại hàng mua đã ghi sổ: đơn giá, giá vốn, bút toán (vd Nợ 632 / Có 1561).
- Chi phí mua hàng: tính lại phần vào giá trị kho và phần vào giá vốn của hàng đã xuất.
- Lắp ráp, tháo dỡ, gia công ngoài: giá trị phiếu nhập được lấy lại theo giá xuất mới.
- Số lượng, giá bán, doanh thu, thuế không đổi.

# Phần mềm tự kiểm tra
- Khoảng tháng chọn nằm trước ngày bắt đầu dùng phần mềm thì không có tháng nào được tính: phần mềm báo để chọn lại.
- Mỗi lần tính tối đa 24 tháng; các tháng tính lần lượt vì tồn cuối tháng trước là đầu tháng sau.
- Gặp tháng đã khoá sổ thì dừng và báo lỗi — [[gl/periods]]. Các tháng tính xong trước đó vẫn được giữ.
- Mỗi đơn vị chỉ một người tính tại một thời điểm. Trong lúc tính, người khác sửa chứng từ đang được tính có thể bị báo thử lại sau.
- Kiểm tra trước khi khoá sổ và [[gl/close-checklist]] nhắc khi kho thay đổi sau lần tính gần nhất.

# Lưu ý
! Sửa, thêm, xoá chứng từ kho của tháng đã tính thì phải tính lại từ tháng đó đến tháng hiện tại, không chỉ riêng tháng đó.
! Theo thứ tự gợi ý ở [[gl/close-checklist]]: tính giá xuất kho trước khi tính giá thành, kết chuyển lãi lỗ. Nguyên vật liệu đổi giá sau khi tính giá thành thì phải tính lại giá thành — [[costing/run]].
- Đổi cách tính giá của mặt hàng, bật / tắt tính theo từng kho hoặc sửa tồn đầu kỳ: tính lại từ tháng đầu chưa khoá.

# Liên quan
- [[inventory/stock-summary]], [[inventory/item-ledger]], [[costing/run]], [[gl/period-end]], [[gl/periods]].`;

g['inventory/lot-expiry'] = `# Màn này dùng để làm gì
Liệt kê các lô hàng còn tồn của mặt hàng theo dõi hạn dùng hoặc theo dõi lô, xếp theo hạn dùng sớm nhất trước, kèm tình trạng Đã hết hạn / Sắp hết hạn / Còn hạn / Chưa ghi hạn. Thủ kho, kế toán kho dùng để xử lý hàng hết hạn kịp thời và ưu tiên xuất lô hết hạn sớm. Màn chỉ để xem, không ghi sổ.

# Trước khi bắt đầu
- Mặt hàng phải bật Theo dõi hạn dùng theo lô hoặc Theo dõi lô (truy xuất, thu hồi) trên [[inventory/items]]; khi nhập hàng ghi số lô và hạn dùng.
- Số ngày báo trước mặc định lấy ở ô Báo trước lô hàng sắp hết hạn dùng (ngày) của [[sys/settings]].

# Các bước thực hiện
1. Mở màn: danh sách tự tải với mọi kho và số ngày báo trước của đơn vị.
2. Chọn Kho để chỉ xem lô đang nằm ở kho đó (để trống là Tất cả kho).
3. Sửa ô Báo trước … ngày nếu muốn đổi ngưỡng "sắp hết hạn" cho lần xem này (tối thiểu 1 ngày). Danh sách tự tải lại khi đổi Kho hoặc số ngày.
4. Tick Chỉ lô hết hạn / sắp hết hạn để ẩn các lô còn hạn và lô chưa ghi hạn.
5. Đọc dòng tóm tắt phía trên lưới: số lô đã hết hạn kèm giá trị, số lô sắp hết hạn trong số ngày báo trước.

# Các ô / cột chính
- Kho: kho đang giữ lô. Mặt hàng không tính giá đích danh và không theo dõi lô: cột Kho ghi "Mọi kho".
- Số lô: số lô ghi trên dòng nhập; dòng nhập không ghi số lô thì lấy số chứng từ nhập; tồn đầu kỳ không ghi lô thì hiện "Tồn đầu kỳ".
- Ngày nhập: ngày chứng từ nhập lô (tồn đầu kỳ lấy ngày lô khai ở tồn đầu kỳ, không có thì ngày bắt đầu dùng phần mềm).
- Còn (ngày) = Hạn dùng − hôm nay; số âm là đã quá hạn.
- Tình trạng: Đã hết hạn khi còn dưới 0 ngày; Sắp hết hạn khi còn từ 0 đến số ngày báo trước; Còn hạn; Chưa ghi hạn khi lô không có hạn dùng.
- Số lượng: phần còn lại của lô, theo đơn vị tính chính của mặt hàng.
- Giá trị: giá trị nhập của lô chia theo tỷ lệ số lượng còn lại.
- Dòng tô đỏ: đã hết hạn; dòng tô vàng: sắp hết hạn.

# Cách tính số còn lại của lô
- Mặt hàng tính giá đích danh hoặc theo dõi lô: lô sinh từ hoá đơn mua hàng, phiếu nhập kho, hàng bán bị trả lại đã ghi sổ và tồn đầu kỳ; trừ các lần xuất, trả lại hàng mua, chuyển kho có chọn lô; chuyển kho đã ghi sổ cộng lô sang kho đến.
- Phần trừ đi gồm cả chứng từ xuất chưa ghi sổ (đang giữ chỗ lô).
- Mặt hàng theo dõi hạn dùng nhưng tính giá cách khác: phần mềm lấy tổng tồn mọi kho rồi suy lô còn tồn theo nguyên tắc nhập trước xuất trước. Các dòng này chỉ hiện khi Kho để trống.

# Lưu ý
! Lô đã hết hạn: lập phiếu xuất kho để xuất huỷ, hoặc trả lại nhà cung cấp. Hoá đơn bán hàng không xuất được lô đã hết hạn.
- Lưới lọc, sắp xếp theo cột; dòng tổng cộng Số lượng, Giá trị. Xuất Excel, PDF, CSV ở chân lưới (hoặc chuột phải).
- Lô hết hạn và sắp hết hạn cũng được nhắc ở Việc cần làm.
- Người dùng bị giới hạn phạm vi dữ liệu theo kho không mở được báo cáo này.

# Liên quan
- [[inventory/items]], [[inventory/issues]], [[purchase/returns]], [[inventory/lot-trace]], [[inventory/recalls]], [[inventory/by-warehouse]].`;

g['inventory/charts'] = `# Màn này dùng để làm gì
Tổng quan kho trên một trang: giá trị tồn kho tại ngày cuối kỳ, nhập và xuất kho trong kỳ, hàng chậm luân chuyển, số mặt hàng dưới tồn tối thiểu, biểu đồ nhập — xuất 12 tháng, tồn theo kho, mặt hàng tồn giá trị lớn nhất. Giám đốc, thủ kho, kế toán kho dùng để xem nhanh tình hình. Số liệu lấy từ sổ kho (chứng từ đã ghi sổ) cộng tồn đầu kỳ.

# Các bước thực hiện
1. Chọn Kỳ … đến … (mặc định từ đầu năm đến hôm nay). Số liệu tự tải khi đổi ngày; nút Tải lại để lấy số mới nhất.
2. Bấm vào một ô số liệu để xem chi tiết: Giá trị tồn kho, Nhập kho trong kỳ, Xuất kho trong kỳ mở [[inventory/stock-summary]]; Hàng chậm luân chuyển mở [[inventory/slow-moving]]; Dưới tồn tối thiểu mở [[purchase/reorder]] để lập đơn mua.
3. Mỗi biểu đồ có nút chuyển sang dạng bảng (và ngược lại) để xem số chính xác.

# Các ô / biểu đồ
- Giá trị tồn kho: tồn đầu kỳ cộng nhập, trừ xuất đến hết ngày cuối kỳ, mọi kho, theo giá xuất kho đã tính; kèm số mặt hàng còn tồn (số lượng lớn hơn 0).
- Nhập kho trong kỳ, Xuất kho trong kỳ: giá trị nhập / xuất từ ngày đầu đến ngày cuối kỳ, không tính phiếu chuyển kho giữa các kho. Chi phí mua hàng phân bổ sau (và giảm giá hàng mua) làm thay đổi giá trị nhập.
- Hàng chậm luân chuyển: mặt hàng còn tồn mà từ 90 ngày trở lên không xuất (tính đến ngày cuối kỳ); chưa xuất lần nào thì tính từ lần nhập gần nhất hoặc ngày bắt đầu dùng phần mềm. Chuyển kho không tính là xuất hay nhập.
- Dưới tồn tối thiểu: số mặt hàng đang dùng, không phải dịch vụ, có khai tồn tối thiểu, mà tồn mọi kho tại ngày cuối kỳ nhỏ hơn mức đó.
- Nhập — xuất kho 12 tháng: 12 tháng tính đến tháng của ngày cuối kỳ (không phụ thuộc ngày đầu kỳ), không tính chuyển kho.
- Giá trị tồn theo kho: giá trị tồn từng kho tại ngày cuối kỳ.
- Mặt hàng tồn giá trị lớn nhất, Hàng chậm luân chuyển: 10 mặt hàng đứng đầu theo giá trị tồn; phần còn lại gộp một dòng.

# Lưu ý
- Số liệu theo ngày hạch toán; chứng từ nháp không được tính.
- Giá trị xuất là giá vốn đã ghi trên chứng từ — nếu chưa chạy [[inventory/recalc-cost]] sau khi sửa chứng từ nhập, giá trị tồn và xuất có thể chưa đúng.
- Ô Dưới tồn tối thiểu xét tồn thực tế tại ngày cuối kỳ; màn Gợi ý đặt hàng xét lượng khả dụng (cộng đang đặt mua, trừ đã nhận đặt bán) đến hôm nay nên số mặt hàng có thể khác.
- Người dùng bị giới hạn phạm vi dữ liệu theo kho không mở được màn này.

# Liên quan
- [[inventory/stock-summary]], [[inventory/by-warehouse]], [[inventory/slow-moving]], [[purchase/reorder]], [[inventory/recalc-cost]].`;

g['inventory/stock-summary'] = `# Màn này dùng để làm gì
Báo cáo tổng hợp nhập – xuất – tồn: mỗi mặt hàng (vật tư, hàng hoá, thành phẩm — không gồm dịch vụ) một dòng với tồn đầu kỳ, nhập, xuất, tồn cuối kỳ theo số lượng và giá trị. Thủ kho, kế toán kho dùng để kiểm tra tồn kho cuối kỳ, đối chiếu với kiểm kê và rà mặt hàng dưới mức tồn tối thiểu. Số liệu lấy từ sổ kho, chỉ gồm chứng từ đã ghi sổ.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định năm nay) — theo ngày hạch toán.
2. Chọn Kho (để trống là Tất cả kho) và Nhóm hàng nếu cần.
3. Ẩn hàng không phát sinh: mặc định tick — ẩn mặt hàng không có tồn đầu, nhập, xuất, tồn cuối. Đổi ô này không cần bấm Xem lại.
4. Bấm Xem. Màn tự chạy một lần khi mở.
5. Nhấp đúp một dòng để mở [[inventory/item-ledger]] của mặt hàng đó, cùng kỳ và cùng kho.

# Các ô / cột chính
- Số lượng theo đơn vị tính chính (ĐVT) của mặt hàng; chứng từ nhập / xuất bằng đơn vị tính khác đã được quy đổi.
- Tồn đầu: tồn đầu kỳ khai ở [[inventory/opening]] cộng nhập, trừ xuất của các ngày trước Từ ngày.
- Nhập, Xuất: phát sinh từ Từ ngày đến Đến ngày — hoá đơn mua hàng, phiếu nhập kho, hàng bán bị trả lại, hoá đơn bán hàng hoặc phiếu giao hàng, trả lại hàng mua, phiếu xuất kho, phiếu chuyển kho.
- Chi phí mua hàng phân bổ sau chỉ làm tăng Nhập giá trị (không có số lượng); giảm giá hàng mua làm tăng Xuất giá trị.
- Tồn cuối = Tồn đầu + Nhập − Xuất (cả số lượng và giá trị).
- Tồn cuối SL tô đỏ khi nhỏ hơn tồn tối thiểu khai trên danh mục mặt hàng.

# Lưu ý
! Chứng từ nháp không có trong báo cáo — ghi sổ trước khi chốt số liệu.
- Xem Tất cả kho thì phiếu chuyển kho vừa ghi nhập (kho đến) vừa ghi xuất (kho đi) nên cột Nhập, Xuất gồm cả hàng luân chuyển nội bộ; tồn cuối không đổi.
- Giá trị xuất theo giá vốn đã tính trên chứng từ. Sửa / thêm chứng từ nhập có ngày trước đó thì chạy [[inventory/recalc-cost]] rồi xem lại.
- Lọc một kho: so với tồn tối thiểu của kho đó; mặt hàng chưa khai mức theo kho thì so với mức chung.
- Lưới lọc, sắp xếp theo cột; dòng tổng ở đầu lưới. Xuất Excel, PDF, CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc.
- Đối chiếu tổng giá trị với sổ cái từng TK kho: [[inventory/stock-by-account]].

# Liên quan
- [[inventory/item-ledger]], [[inventory/by-warehouse]], [[inventory/stock-by-account]], [[inventory/stock-analysis]], [[inventory/opening]], [[inventory/recalc-cost]], [[inventory/charts]].`;

g['inventory/stock-by-account'] = `# Màn này dùng để làm gì
Bảng tổng hợp chi tiết vật liệu, dụng cụ, sản phẩm, hàng hoá (mẫu S11-DN): nhóm theo tài khoản kho, mỗi tài khoản liệt kê từng mặt hàng với tồn đầu, nhập, xuất, tồn cuối (số lượng và giá trị), rồi đối chiếu tổng giá trị của tài khoản với sổ cái. Kế toán dùng khi khoá sổ để chắc chắn sổ kho khớp số dư TK 152, 153, 155, 156…

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định tháng này).
2. Gõ TK kho nếu chỉ muốn xem một tài khoản — lọc theo đầu số (gõ 156 lấy cả 1561, 1562…). Để trống là tất cả.
3. Bấm Xem. Màn tự chạy một lần khi mở.
4. Đọc dải đối chiếu phía trên lưới: mỗi TK ghi "chi tiết … / sổ cái …"; xanh là khớp, đỏ là lệch kèm số lệch đầu kỳ, cuối kỳ. Rê chuột vào từng TK để xem số dư đầu kỳ, phát sinh Nợ, Có, số dư cuối kỳ trên sổ cái.
5. Nhấp đúp một dòng mặt hàng để mở [[inventory/item-ledger]] (mọi kho, cùng kỳ).

# Mặt hàng được xếp vào tài khoản nào
- Kho có khai tài khoản kho riêng (ví dụ kho hàng gửi bán 157): lấy tài khoản của kho.
- Không có thì lấy tài khoản kho khai trên mặt hàng.
- Vẫn trống thì theo loại mặt hàng: nguyên vật liệu 152, công cụ dụng cụ 153, thành phẩm 155, còn lại 1561 — đúng tài khoản phần mềm ghi sổ.

# Các ô / cột chính
- Dòng in đậm là dòng tài khoản (cộng các mặt hàng bên dưới); dòng tổng đầu lưới cộng mọi tài khoản.
- Tồn đầu kỳ: tồn đầu kỳ khai ở [[inventory/opening]] cộng phát sinh trước Từ ngày. Nhập, Xuất trong kỳ, Tồn cuối kỳ tính như [[inventory/stock-summary]].
- Số sổ cái: số dư đầu kỳ khai ở [[gl/opening]] cộng phát sinh Nợ trừ Có đến Đến ngày của đúng tài khoản đó.
- Chỉ hiện mặt hàng có tồn hoặc phát sinh. Tài khoản 151, 152, 153, 155, 156, 157, 158 có số trên sổ cái mà không có mặt hàng nào cũng hiện để thấy chênh lệch.

# Lưu ý
! Lệch sổ cái thường do hạch toán thẳng vào tài khoản hàng tồn kho bằng phiếu kế toán, đổi tài khoản kho của mặt hàng / kho sau khi đã phát sinh, hoặc tồn đầu kỳ kho khác số dư đầu kỳ tài khoản. Tìm bút toán ở [[gl/account-ledger]].
- Chỉ chứng từ đã ghi sổ. Giá trị xuất theo giá vốn đã tính — chạy [[inventory/recalc-cost]] trước khi đối chiếu.
- Báo cáo tính trên mọi kho; người dùng bị giới hạn phạm vi dữ liệu theo kho không mở được.
- Xuất Excel, PDF, CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc.

# Liên quan
- [[inventory/stock-summary]], [[inventory/item-ledger]], [[gl/trial-balance]], [[gl/account-ledger]], [[inventory/recalc-cost]], [[gl/close-checklist]].`;

g['inventory/item-ledger'] = `# Màn này dùng để làm gì
Thẻ kho (sổ chi tiết vật tư, hàng hoá) của một mặt hàng: tồn đầu kỳ, rồi từng lần nhập, xuất theo thứ tự ngày, kèm số lượng, giá trị và tồn luỹ kế sau mỗi dòng. Thủ kho, kế toán kho dùng để tra lịch sử nhập xuất, kiểm tra đơn giá xuất và tìm nguyên nhân chênh lệch tồn.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định năm nay) — theo ngày hạch toán.
2. Chọn Mặt hàng (bắt buộc; danh sách không có dịch vụ).
3. Chọn Kho nếu chỉ xem một kho; để trống là Tất cả kho.
4. Bấm Xem. Khi mở từ [[inventory/stock-summary]] hoặc [[inventory/stock-by-account]] (nhấp đúp mặt hàng), màn tự điền mặt hàng, kỳ, kho và chạy luôn.
5. Nhấp đúp một dòng chứng từ để mở chứng từ gốc.

# Các ô / cột chính
- Dòng Tồn đầu kỳ: tồn đầu kỳ khai ở [[inventory/opening]] cộng nhập, trừ xuất của các ngày trước Từ ngày (theo kho đang lọc).
- Ngày: ngày hạch toán. Trong cùng ngày, dòng nhập xếp trước dòng xuất.
- Kho: kho của dòng. Phiếu chuyển kho xem Tất cả kho hiện hai dòng: xuất ở kho đi, nhập ở kho đến.
- Đối tượng: đối tượng ghi trên chứng từ. Diễn giải: diễn giải dòng hàng, trống thì lấy diễn giải chứng từ.
- Đơn giá = giá trị ÷ số lượng của dòng (làm tròn đồng); dòng chỉ có giá trị không có số lượng thì để trống.
- Nhập SL, Nhập giá trị, Xuất SL, Xuất giá trị: số lượng theo đơn vị tính chính của mặt hàng.
- Tồn SL, Tồn giá trị: tồn luỹ kế sau dòng đó. Tiêu đề báo cáo ghi tồn cuối số lượng và giá trị.

# Lưu ý
- Chỉ chứng từ đã ghi sổ. Chứng từ nháp chưa lên thẻ kho.
- Chi phí mua hàng phân bổ sau hiện dòng chỉ có Nhập giá trị; giảm giá hàng mua hiện dòng chỉ có Xuất giá trị.
- Giá trị xuất là giá vốn đã tính; nếu đơn giá xuất bất thường, chạy [[inventory/recalc-cost]] rồi xem lại.
- Dòng tổng đầu lưới cộng nhập, xuất trong kỳ (không gồm tồn đầu). Xuất Excel, PDF, CSV ở chân lưới (hoặc chuột phải). Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc.

# Liên quan
- [[inventory/stock-summary]], [[inventory/by-warehouse]], [[inventory/bin-stock]], [[inventory/stock-analysis]], [[inventory/recalc-cost]].`;

g['inventory/bin-stock'] = `# Màn này dùng để làm gì
Tồn kho theo vị trí (ngăn, kệ, ô) trong kho tại một ngày: mỗi dòng là một kho × vị trí × mặt hàng với số lượng đang nằm ở đó. Thủ kho dùng để biết hàng đang ở đâu, kiểm tra trước khi đếm kiểm kê hoặc sắp xếp lại kho; xem sổ chi tiết từng vị trí. Báo cáo chỉ theo số lượng, không có giá trị.

# Trước khi bắt đầu
- Khai báo vị trí ở [[inventory/bins]] (hoặc nhập từ Excel ở [[inventory/bin-import]]).
- Chứng từ nhập, xuất, chuyển kho ghi vị trí trên dòng hàng; đổi chỗ hàng trong cùng kho bằng [[inventory/bin-moves]].

# Các bước thực hiện
1. Chọn Đến ngày (mặc định hôm nay).
2. Chọn kho (Mọi kho), vị trí (Mọi vị trí — chỉ liệt kê vị trí của kho đã chọn), mặt hàng (Mọi mặt hàng) nếu cần lọc.
3. Bấm Xem. Màn tự chạy một lần khi mở.
4. Chọn một dòng rồi bấm Sổ chi tiết vị trí, hoặc nhấp đúp dòng, để mở sổ chi tiết.

# Các ô / cột chính
- Vị trí "Chưa xếp vị trí": tồn đầu kỳ khai ở [[inventory/opening]], hàng nhập / xuất không ghi vị trí.
- Số lượng: tổng nhập trừ xuất của chứng từ kho đã ghi sổ, cộng phiếu điều chuyển vị trí (vị trí đến cộng, vị trí đi trừ), đến hết Đến ngày; theo đơn vị tính chính. Số âm tô đỏ — thường do xuất ghi vị trí mà hàng chưa được xếp vào vị trí đó.
- Chỉ hiện dòng có số lượng khác 0.

# Sổ chi tiết vị trí
- Mở cho đúng mặt hàng × kho × vị trí của dòng đã chọn. Ô Từ mặc định đầu năm, Đến lấy theo Đến ngày của báo cáo; đổi ngày sổ tự tải lại.
- Cột: Ngày, Chứng từ, Diễn giải, Nhập, Xuất, Tồn (luỹ kế); dòng Tồn đầu kỳ đầu bảng, Tồn cuối kỳ cuối bảng.
- Bấm số chứng từ để mở chứng từ; bấm phiếu điều chuyển vị trí để mở màn điều chuyển vị trí.

# Lưu ý
- Tổng các vị trí của một mặt hàng trong kho bằng tồn kho số lượng của kho đó ở [[inventory/by-warehouse]].
- Lưới lọc, sắp xếp theo cột; dòng tổng ở đầu lưới. Xuất Excel, PDF, CSV ở chân lưới (hoặc chuột phải).
- Người dùng bị giới hạn phạm vi dữ liệu theo kho không mở được báo cáo này.

# Liên quan
- [[inventory/bins]], [[inventory/bin-moves]], [[inventory/bin-import]], [[inventory/stocktakes]], [[inventory/by-warehouse]].`;

g['inventory/by-warehouse'] = `# Màn này dùng để làm gì
Tồn kho từng mặt hàng tại một ngày, mỗi kho một cột số lượng, kèm Tổng tồn và Giá trị. Thủ kho, kế toán, nhân viên bán hàng dùng để biết hàng đang nằm ở kho nào khi điều chuyển hoặc giao hàng, và phát hiện tồn âm ở từng kho. Số liệu gồm tồn đầu kỳ và chứng từ kho đã ghi sổ.

# Các bước thực hiện
1. Chọn Đến ngày (mặc định hôm nay) — tồn tính đến hết ngày này theo ngày hạch toán.
2. Chọn nhóm hàng ở ô Mọi nhóm hàng nếu chỉ xem một nhóm.
3. Đơn vị dùng nhiều nhà máy ([[costing/plants]]): chọn nhà máy để chỉ xem kho của nhà máy đó; đánh dấu Gộp theo nhà máy để mỗi nhà máy một cột (cộng các kho của nhà máy).
4. Bấm Xem. Màn tự chạy một lần khi mở.

# Các ô / cột chính
- Mỗi kho một cột (mã kho), chỉ hiện kho có tồn, giá trị khác 0 hoặc có khai tồn tối thiểu; ô trống là kho đó không có hàng. Ô tô đỏ là dưới tồn tối thiểu của kho (khai ở [[inventory/items]]).
- Số lượng theo đơn vị tính chính của mặt hàng = tồn đầu kỳ + nhập − xuất (phiếu chuyển kho trừ kho đi, cộng kho đến).
- Tổng tồn: cộng các kho; tô đỏ khi nhỏ hơn tồn tối thiểu cả đơn vị (số lớn hơn giữa mức trên mặt hàng và tổng mức các kho).
- Giá trị: giá trị tồn cộng mọi kho, theo giá xuất kho đã tính.
- Mặt hàng chỉ hiện khi còn số lượng hoặc giá trị ở ít nhất một kho, hoặc có khai tồn tối thiểu theo kho.

# Lưu ý
- Số âm ở một kho là tồn âm: thiếu chứng từ nhập hoặc xuất nhầm kho. Kiểm tra bằng [[inventory/item-ledger]] lọc theo kho đó.
- Kiểm tra trước khi xuất báo cáo phân tích và Danh mục khoá sổ mở màn này khi phát hiện tồn âm cuối kỳ.
- Chứng từ nháp không được tính.
- Lưới lọc, sắp xếp theo cột; dòng tổng ở đầu lưới. Xuất Excel, PDF, CSV ở chân lưới (hoặc chuột phải).
- Người dùng bị giới hạn phạm vi dữ liệu theo kho không mở được báo cáo này.

# Liên quan
- [[inventory/stock-summary]], [[inventory/item-ledger]], [[inventory/bin-stock]], [[inventory/transfers]], [[inventory/stocktakes]].`;

g['inventory/slow-moving'] = `# Màn này dùng để làm gì
Liệt kê mặt hàng còn tồn mà lâu không xuất — hàng tồn đọng, chiếm vốn. Mỗi dòng có số tồn, giá trị tồn, ngày nhập / xuất gần nhất, số ngày không xuất, lượng xuất 12 tháng và số tháng đủ bán. Giám đốc, thủ kho, nhân viên mua hàng dùng để quyết định giảm giá, thanh lý hoặc ngừng mua.

# Các bước thực hiện
1. Chọn Đến ngày (mặc định hôm nay) — tồn và số ngày tính đến ngày này.
2. Gõ Không xuất từ … ngày (mặc định 90): chỉ lấy mặt hàng có số ngày không xuất từ mức này trở lên.
3. Chọn nhóm hàng ở ô Mọi nhóm hàng nếu cần.
4. Bấm Xem. Màn tự chạy một lần khi mở. Dòng tóm tắt trên thanh công cụ ghi số mặt hàng và tổng giá trị.

# Các ô / cột chính
- Tồn, Giá trị tồn: tồn mọi kho tại Đến ngày (tồn đầu kỳ + nhập − xuất đã ghi sổ). Chỉ lấy mặt hàng có số lượng tồn lớn hơn 0.
- Nhập gần nhất, Xuất gần nhất: ngày hạch toán của lần nhập / xuất có số lượng gần nhất; phiếu chuyển kho không tính.
- Không xuất (ngày) = Đến ngày − ngày xuất gần nhất; chưa xuất lần nào thì tính từ lần nhập gần nhất, chưa nhập lần nào (chỉ có tồn đầu kỳ) thì từ ngày bắt đầu dùng phần mềm. Từ 365 ngày trở lên tô đỏ.
- Xuất 12 tháng: tổng số lượng xuất trong 365 ngày tính đến Đến ngày (bán, xuất kho, trả lại hàng mua…; không gồm chuyển kho).
- Đủ bán (tháng) = Tồn ÷ (Xuất 12 tháng ÷ 12); trống khi 12 tháng không xuất.
- Danh sách sắp theo giá trị tồn giảm dần.

# Lưu ý
- Số lượng theo đơn vị tính chính của mặt hàng; chứng từ nháp không được tính.
- Báo cáo tính trên mọi kho: hàng chỉ chuyển qua lại giữa các kho vẫn được xem là không xuất.
- Ô Hàng chậm luân chuyển ở [[inventory/charts]] dùng cùng cách tính với mức 90 ngày.
- Lưới lọc, sắp xếp theo cột; dòng tổng ở đầu lưới. Xuất Excel, PDF, CSV ở chân lưới (hoặc chuột phải).
- Người dùng bị giới hạn phạm vi dữ liệu theo kho không mở được báo cáo này.

# Liên quan
- [[inventory/charts]], [[inventory/stock-summary]], [[inventory/item-ledger]], [[inventory/lot-expiry]], [[purchase/reorder]].`;

g['inventory/stock-analysis'] = `# Màn này dùng để làm gì
Báo cáo phân tích nhập – xuất kho: số lượng, giá trị nhập, xuất và chênh lệch, cộng nhóm hai cấp theo kho, mặt hàng, nhóm hàng, loại chứng từ, tài khoản đối ứng, vụ việc, khoản mục phí, đối tượng, tháng, và so sánh với kỳ khác. Nguồn là sổ kho (như thẻ kho): mọi lần nhập, xuất của chứng từ đã ghi sổ — mua, bán, trả lại, nhập kho, xuất kho, chuyển kho, chi phí mua hàng phân bổ sau.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày (mặc định năm nay) — theo ngày hạch toán.
2. Cộng nhóm: mặc định cấp 1 Kho, cấp 2 Mặt hàng; chọn chiều khác hoặc (Không — liệt kê từng dòng).
3. Tick Hiện dòng chi tiết để thêm từng dòng dưới mỗi nhóm (Ngày, Số chứng từ, Mặt hàng, ĐVT, Kho, Diễn giải).
4. Sắp theo: chọn chỉ tiêu, Giảm dần / Tăng dần; ô Hiện … nhóm đầu chỉ giữ N nhóm cấp 1 đầu, các nhóm sau gộp một dòng (TỔNG CỘNG vẫn đủ).
5. So sánh (khi có cộng nhóm): Kỳ trước, Cùng kỳ năm trước hoặc Kỳ tự chọn; chọn Chỉ tiêu — thêm cột kỳ so sánh, chênh lệch, % tăng / giảm.
6. Lọc theo Kho, Mặt hàng, Vụ việc, TK đối ứng (đầu số); tick Gồm chứng từ chưa ghi sổ nếu muốn tính cả nháp; Dòng TỔNG CỘNG.
7. Bấm Xem.

# Các chỉ tiêu
- SL nhập, Giá trị nhập, SL xuất, Giá trị xuất: số lượng theo đơn vị tính chính của mặt hàng; giá trị theo giá vốn đã tính.
- SL chênh lệch = SL nhập − SL xuất; Giá trị chênh lệch = Giá trị nhập − Giá trị xuất.
- Phiếu chuyển kho hiện cả dòng xuất ở kho đi và dòng nhập ở kho đến — cộng nhóm theo Kho để thấy luân chuyển giữa các kho; xem tổng toàn công ty thì hai dòng bù trừ nhau ở cột chênh lệch.
- Chi phí mua hàng phân bổ sau chỉ có giá trị nhập (giảm giá hàng mua: giá trị xuất), không có số lượng.
- TK đối ứng: tài khoản ghi trên dòng hàng của chứng từ.
- Dòng "(Không …)" / "(Chưa phân nhóm)": số liệu chưa gắn chiều đó.

# Gồm chứng từ chưa ghi sổ
- Lấy dòng hàng của phiếu nháp theo ngày hạch toán; giá trị xuất là giá tạm lúc lưu, chưa qua tính giá.
- Hoá đơn lập từ phiếu giao hàng, giảm giá hàng bán, chi phí mua hàng không thay đổi số lượng nên không có ở phần nháp.

# Thao tác
- Kiểm tra: rà chứng từ chưa ghi sổ, giá xuất kho chưa tính lại, mặt hàng tồn âm, giá trị tồn kho lệch sổ cái, tháng chưa khoá sổ; nút Xử lý mở màn khắc phục.
- Cột: chọn, ẩn, sắp xếp cột hiển thị (áp dụng cả khi xuất).
- Excel, PDF, CSV: xuất báo cáo; trước khi xuất phần mềm kiểm tra dữ liệu và hỏi nếu có cảnh báo. Bảng lớn được xuất nền, xem ở Tệp xuất (trong nút ⋯).
- Hẹn giờ gửi (trong nút ⋯): tự gửi báo cáo qua email theo lịch. Nút Mẫu (biểu tượng dấu trang cuối thanh công cụ) lưu điều kiện lọc kèm lựa chọn cột.

# Lưu ý
! Giá trị xuất theo giá vốn đã tính; chưa chạy [[inventory/recalc-cost]] sau khi thay đổi nhập / xuất thì giá trị xuất có thể chưa đúng.
- Tồn đầu kỳ không nằm trong báo cáo này; cần tồn đầu, tồn cuối dùng [[inventory/stock-summary]].

# Liên quan
- [[inventory/stock-summary]], [[inventory/item-ledger]], [[inventory/stock-by-account]], [[inventory/recalc-cost]], [[gl/post-batch]].`;

g['inventory/provision'] = `# Màn này dùng để làm gì
Lập dự phòng giảm giá hàng tồn kho (Thông tư 48/2019/TT-BTC) khi giá trị thuần có thể thực hiện được của mặt hàng thấp hơn giá gốc: bảng tổng hợp từng mặt hàng tồn tại ngày lập, so mức dự phòng cần có với số dư TK 2294, rồi lập một phiếu kế toán trích thêm hoặc hoàn nhập phần chênh lệch. Số dư 2294 lên báo cáo tình hình tài chính ở chỉ tiêu [149].

# Trước khi bắt đầu
- Phiếu nhập, xuất kho đến ngày lập đã ghi sổ và đã chạy [[inventory/recalc-cost]] — giá gốc lấy theo sổ kho.
- Có căn cứ ước tính giá bán và chi phí để bán của từng mặt hàng (báo giá, hợp đồng, giá bán sau ngày lập…).
- Dự phòng đã trích trước khi dùng phần mềm có trong số dư đầu kỳ TK 2294: [[gl/opening]].
- Quyền: xem sổ sách, báo cáo để xem; ghi sổ chứng từ để lập, huỷ.

# Các bước thực hiện
1. Chọn Ngày lập (thường ngày cuối năm tài chính), bấm Tính.
2. Với từng mặt hàng giảm giá, nhập Giá trị thuần / đơn vị = giá bán ước tính − chi phí ước tính để hoàn thành và để bán, ghi Căn cứ ước tính. Để trống = không trích mặt hàng đó.
3. Đọc dải tổng hợp: Dự phòng cần có, Số dư TK 2294, Cần trích thêm hoặc Cần hoàn nhập. Tích Chỉ mặt hàng có dự phòng để xem gọn; xuất Excel làm hồ sơ.
4. Bấm Lập bút toán trích lập (Hoàn nhập dự phòng, hoặc Lưu bảng tổng hợp khi không chênh lệch), xác nhận.
5. Tab Các lần đã lập: xem bảng tổng hợp của từng lần, mở phiếu; Huỷ lần lập sau cùng nếu lập sai.

# Các ô / cột chính
- Số lượng tồn, Giá gốc tồn: tồn đầu kỳ + nhập − xuất đến hết ngày lập, cộng mọi kho. Đơn giá gốc = Giá gốc tồn / Số lượng tồn.
- Giá bán gần nhất: đơn giá hoá đơn bán đã ghi sổ gần nhất đến ngày lập (đã trừ chiết khấu, quy VND, theo đơn vị tính cơ bản) — chỉ để tham khảo.
- Giá trị thuần / đơn vị: mở màn mặc định lấy số của lần lập gần nhất trước ngày lập.
- Mức dự phòng = Giá gốc tồn − Số lượng tồn × Giá trị thuần, làm tròn đồng; giá trị thuần cao hơn giá gốc thì bằng 0.

# Hạch toán phần mềm tự sinh
- Cần trích thêm: Nợ 632 / Có 2294. Cần hoàn nhập: Nợ 2294 / Có 632.
- Một phiếu kế toán, một dòng tổng số chênh lệch, ngày bằng ngày lập, ghi sổ ngay.

# Phần mềm tự kiểm tra
- Giá xuất kho chưa tính lại từ một ngày trước ngày lập: dải cảnh báo nhắc chạy Tính giá xuất kho trước.
- Mặt hàng không còn tồn tại ngày lập thì không lập được; giá trị thuần không âm.
- Đã có lần lập sau ngày đang chọn thì không lập được; chỉ huỷ được lần lập sau cùng.
- Phiếu trích / hoàn nhập không sửa / xoá / bỏ ghi sổ ở màn chứng từ; huỷ ở màn này. Tháng đã khoá sổ thì không lập, không huỷ được ([[gl/periods]]).

# Lưu ý
! Số dư 2294 lấy cả tài khoản: mức cần có so với toàn bộ số dư, chênh lệch trích thêm hoặc hoàn nhập một lần.
! Nguyên liệu, vật liệu dùng để sản xuất không lập dự phòng nếu thành phẩm làm ra vẫn bán được bằng hoặc cao hơn giá thành — để trống giá trị thuần các mặt hàng này.
- Hàng hư hỏng, hết hạn đem huỷ: lập phiếu xuất kho như thường; phần dự phòng đã trích của mặt hàng đó được hoàn nhập ở lần lập sau (hết tồn thì mức cần có bằng 0). Muốn ghi giảm dự phòng ngay khi huỷ thì lập phiếu kế toán Nợ 2294 / Có 632 ở [[gl/journal-vouchers]].

# Liên quan
- [[inventory/stock-summary]], [[inventory/slow-moving]], [[inventory/recalc-cost]], [[gl/fs-b01]], [[gl/account-ledger]].`;

g['inventory/wms-setup'] = `# Màn này dùng để làm gì
Thiết lập quản lý kho theo việc cho từng kho: vị trí nhận hàng, thứ tự quy tắc gợi ý vị trí cất, vị trí chờ giao / cấp ra chuyền và chứng từ lập khi giao đơn bán, khu trong kho và thứ tự đi, ô cố định của mặt hàng, máy cầm tay (điện thoại / máy quét Android), nhân viên kho, in nhãn mã vị trí và mặt hàng.

# Trước khi bắt đầu
- Quản trị bật phân hệ Quản lý kho theo việc ở [[sys/modules]].
- Khai vị trí (ngăn, kệ) của kho ở [[inventory/bins]], nên khai sức chứa để gợi ý cất không dồn quá chỗ.
- Quyền: thiết lập kho, khu, ô cố định, nhân viên cần quyền sửa danh mục; khai máy và cấp mã máy chỉ quản trị.

# Các bước thiết lập một kho
1. Thẻ Khu & vị trí: chọn kho, thêm khu (Nhận hàng, Cất trữ, Soạn lẻ, Chờ kiểm, Giao hàng, Hàng hỏng). Gắn từng vị trí vào khu và ghi Thứ tự đi (số nhỏ đi trước), bấm Lưu khu, thứ tự đi.
2. Thẻ Kho: chọn kho, bấm Thiết lập kho. Đánh dấu Quản lý kho theo việc, chọn Vị trí nhận hàng (ở khu Nhận hàng hoặc chưa gắn khu), sắp thứ tự quy tắc gợi ý bằng nút mũi tên.
3. Cùng hộp đó, phần Soạn hàng, giao hàng: chọn Vị trí chờ giao (hàng soạn xong để ở đây), Vị trí cấp ra chuyền (vật tư soạn cho lệnh sản xuất; trống thì dùng vị trí chờ giao) — ở khu Giao hàng hoặc chưa gắn khu. Chọn Giao đơn bán thì lập: Hoá đơn bán (nháp, văn phòng ghi sổ và phát hành hoá đơn điện tử) hoặc Phiếu giao hàng (ghi sổ ngay, hoá đơn lập sau).
4. Thẻ Ô cố định (tuỳ chọn): mặt hàng nào có chỗ quen thì khai vị trí cố định. Khai cả Tối thiểu và Tối đa thì phần mềm tự lập việc bổ sung ô từ khu cất trữ (xem [[inventory/wms-work]], thẻ Bổ sung ô soạn); bỏ trống thì không bổ sung tự động.
5. Thẻ Nhân viên kho: thêm người, đặt PIN 4–6 số. Danh sách dùng chung với công nhân ở [[costing/shopfloor]].
6. Thẻ Máy cầm tay: thêm máy, chọn kho. Lưu xong hiện mã máy và đường dẫn gắn máy một lần — mở đường dẫn trên điện thoại / máy quét.
7. In nhãn: nhãn vị trí ở thẻ Khu & vị trí (vị trí đang chọn hoặc tất cả); nhãn mặt hàng ở thẻ In nhãn, khổ A4 hai cột hoặc cuộn 100×50 mm. Dán nhãn vị trí lên kệ để nhân viên quét khi cất.

# Quy tắc gợi ý vị trí cất
- Ô cố định của mặt hàng: khai ở thẻ Ô cố định.
- Ô đang có cùng mặt hàng, còn chỗ: ưu tiên ô còn nhiều chỗ trống, rồi theo thứ tự đi.
- Ô trống: ô chưa chứa gì, theo thứ tự đi.
- Chỉ gợi ý vị trí đang dùng ở khu Cất trữ, Soạn lẻ hoặc chưa gắn khu, khác vị trí nhận hàng, còn đủ sức chứa cho cả số cần cất (vị trí không khai sức chứa coi như không giới hạn). Không vị trí nào đạt thì để trống, nhân viên tự chọn chỗ và quét mã.

# Mã trên nhãn
- Vị trí: mã QR LOC:mã vị trí.
- Mặt hàng: mã QR chứa mã vạch đã khai của mặt hàng, chưa khai thì ITEM:mã hàng.
- Lô (in ở [[inventory/wms-work]]): mặt hàng có mã vạch GTIN (8, 12, 13 hoặc 14 số, đúng số kiểm tra) thì in mã vạch GS1-128 gồm (01) mã sản phẩm, (17) hạn dùng, (10) số lô; không có thì QR LOT:mã hàng|lô|hạn dùng.

# Phần mềm tự kiểm tra
- Bật kho phải có vị trí nhận hàng thuộc kho, đang dùng, ở khu Nhận hàng hoặc chưa gắn khu.
- Tắt kho bị chặn khi còn phiếu nhận đang mở, việc cất chưa xong hoặc phiếu soạn chưa giao. Đổi vị trí chờ giao / cấp ra chuyền bị chặn khi còn phiếu soạn chưa giao.
- Vị trí chờ giao, cấp ra chuyền phải thuộc kho, đang dùng, ở khu Giao hàng (hoặc chưa gắn khu), khác vị trí nhận hàng.
- Mã khu không trùng trong kho; khu chứa vị trí nhận hàng phải giữ loại Nhận hàng; khu có ô cố định chỉ đổi sang Cất trữ hoặc Soạn lẻ.
- Ô cố định phải ở khu Cất trữ, Soạn lẻ hoặc chưa gắn khu; mỗi mặt hàng một ô trong một kho; tối thiểu không quá tối đa.
- Máy đã có số liệu không xoá được, bỏ chọn Đang dùng. Cấp lại mã thì máy đang gắn mã cũ phải gắn lại, nhân viên đang đăng nhập ở máy bị đăng xuất.

# Lưu ý
! Mã máy chỉ hiện một lần. Không gửi mã qua kênh công khai; mất máy thì bỏ chọn Đang dùng hoặc cấp lại mã ngay.
- Nhân viên kho đăng nhập máy bằng mã nhân viên và PIN; nếu đơn vị chọn đăng nhập bằng thẻ ở [[costing/shopfloor]] thì máy cầm tay cũng quét thẻ. Sai PIN 5 lần thì khoá 5 phút.
- Máy có đầu quét gõ mã như bàn phím; điện thoại bấm biểu tượng máy ảnh để quét bằng camera (trình duyệt Chrome trên Android).

# Liên quan
- [[inventory/wms-work]], [[inventory/wms-pick]], [[inventory/wms-board]], [[inventory/bins]], [[inventory/bin-stock]], [[inventory/bin-moves]], [[costing/shopfloor]].`;

g['inventory/wms-work'] = `# Màn này dùng để làm gì
Theo dõi việc ở kho quản lý theo việc: phiếu nhận hàng lập trên máy cầm tay theo đơn mua, chứng từ nhập kho sinh ra, việc cất hàng (giao người, bỏ việc), lịch sử cất (huỷ cất khi cất nhầm), in nhãn lô cho hàng vừa nhận; bổ sung ô cố định (ô soạn) từ khu cất trữ; đếm kiểm kê tại vị trí trên máy cầm tay.

# Trước khi bắt đầu
- Kho đã thiết lập ở [[inventory/wms-setup]]: bật quản lý theo việc, có vị trí nhận hàng, có máy cầm tay và nhân viên kho.
- Đơn mua ở [[purchase/orders]] đang thực hiện; đơn thuộc quy trình duyệt phải được duyệt trước khi nhận.
- Quyền: xem cần quyền xem chứng từ; huỷ phiếu, giao người, bỏ việc, huỷ cất cần quyền lập / sửa chứng từ.

# Trên máy cầm tay (nhân viên kho)
1. Đăng nhập bằng mã nhân viên và PIN.
2. Nhận hàng: chọn đơn mua (hoặc phiếu đang nhận dở), quét mã hàng hoặc nhãn GS1 của nhà cung cấp. Hàng không theo dõi lô, hạn dùng, serial thì mỗi lần quét cộng 1; mã có số lượng (GS1 AI 37) hoặc mã vạch thùng thì nhập số lượng. Hàng theo dõi lô / hạn dùng nhập số lô, hạn dùng (nhãn GS1 tự điền); hàng theo dõi serial quét từng serial.
3. Bấm Xong, nhập kho: hệ thống lập hoá đơn mua hàng theo số đã quét (giá, chiết khấu, thuế lấy từ đơn mua), ghi vào vị trí nhận hàng và ghi sổ ngay.
4. Cất hàng: chọn việc, đến vị trí gợi ý, quét mã vị trí (cất chỗ khác thì quét vị trí đó), có thể sửa số lượng để cất một phần — phần còn lại thành việc mới.
5. Bổ sung ô soạn: máy hiện việc theo thứ tự đi (việc gấp do soạn hàng báo thiếu ghi rõ). Quét ô lấy ở khu cất trữ, quét mã hàng, nhập số chuyển (hàng theo dõi lô ghi lô), quét ô đích để chuyển. Chuyển một phần thì phần còn lại thành việc mới; ô không đủ hàng thì Báo thiếu — phần mềm tìm ô khác.
6. Kiểm kê: chọn biên bản, quét vị trí (hoặc chạm vào ô trong danh sách), quét từng mặt hàng trong ô và nhập số đếm (hàng theo dõi lô ghi lô, theo dõi serial quét từng serial). Quét nhầm thì bấm ✕ ở dòng đó. Đếm hết ô thì bấm Xong ô; ô không có hàng bấm Ô trống — xong ô. Máy không hiện số sổ sách.
7. Mất mạng vẫn quét được khi nhận, cất, bổ sung: thao tác chờ gửi hiện trên đầu màn hình, có mạng tự gửi bù. Bấm Xong, nhập kho và đếm kiểm kê cần có mạng.

# Thẻ Phiếu nhận hàng
- Chọn Từ, Đến ngày rồi Xem; phiếu đang mở luôn hiện. Dòng tô màu: chứng từ còn nháp, cột Lý do chưa ghi sổ ghi rõ vì sao.
- Chi tiết: các dòng đã quét (ai quét, lúc nào) và việc cất của phiếu. Mở chứng từ: mở hoá đơn mua hàng sinh ra. In nhãn lô: nhãn cho các dòng có số lô.
- Huỷ phiếu đang mở: bỏ các dòng đã quét, không sinh chứng từ.

# Thẻ Việc cất hàng
- Chọn kho. Việc chờ cất kèm vị trí gợi ý (tính lần lượt từng việc theo thứ tự quy tắc của kho). Việc chờ kiểm: hàng thuộc phiếu kiểm tra chất lượng chưa kết luận.
- Giao người: chỉ người đó thấy việc trên máy; để trống thì máy nào trong kho cũng thấy.
- Bỏ việc: hàng để lại vị trí nhận, phải ghi lý do.

# Thẻ Đã cất / đã bỏ
- Mỗi lần cất lập một phiếu điều chuyển vị trí; ô Đã cất vào tô đỏ khi cất khác gợi ý.
- Huỷ cất: xoá phiếu điều chuyển vị trí, việc mở lại để cất lại. Với việc đã bỏ: Mở lại.

# Thẻ Bổ sung ô soạn
- Việc bổ sung: chọn kho, trạng thái (Chờ chuyển, Đã chuyển, Báo thiếu, Đã bỏ). Xem danh sách đang chờ thì phần mềm kiểm tra ô cố định trước và lập việc còn thiếu. Dòng vàng: việc gấp do soạn hàng báo thiếu ở ô cố định.
- Tính bổ sung: kiểm tra mọi ô cố định của kho ngay, báo mặt hàng mà khu cất trữ đã hết.
- Giao người, Bỏ việc (ghi lý do; lần kiểm tra sau còn dưới mức thì lập lại), Huỷ đã chuyển (xoá phiếu điều chuyển vị trí, hàng về ô lấy, việc mở lại).
- Tình trạng ô cố định: tồn ở ô, chờ soạn, đang bổ sung, tồn dự kiến (dòng vàng: dưới tối thiểu), số còn ở khu cất trữ.

# Khi nào phần mềm lập việc bổ sung
- Ô cố định có khai Tối thiểu và Tối đa ở [[inventory/wms-setup]]. Tồn dự kiến = tồn ở ô − phần đang chờ soạn ở ô + việc bổ sung đang mở tới ô. Dưới tối thiểu thì bổ sung tới tối đa. Kiểm tra sau mỗi lần lấy hàng ở ô, khi máy hoặc văn phòng xem danh sách việc bổ sung, khi xem bảng điều hành.
- Soạn hàng báo thiếu ở ô cố định: lập việc bổ sung ngay (coi số báo thiếu là không còn ở ô), kể cả khi tồn sổ sách còn trên tối thiểu.
- Lấy ở ô thuộc khu Cất trữ hoặc chưa gắn khu, còn hàng sau phần đã giữ cho việc soạn, bổ sung đang mở; ô một mình đủ số trước, rồi theo thứ tự đi. Mỗi ô lấy một việc.
- Báo thiếu khi bổ sung: ô đó không gợi ý lại cho mặt hàng này tới khi có hàng chuyển vào / ra ô hoặc ô được đếm lại trên máy.

# Thẻ Đếm trên máy
- Biên bản kiểm kê theo vị trí và đếm luân phiên theo vị trí đang kiểm của kho (đánh dấu Cả biên bản đã xử lý để xem lại 90 ngày): số ô có hàng sổ sách, ô đã đếm xong, dòng đã có số đếm, dòng hàng chưa xếp vị trí còn chưa đếm (nhập ở [[inventory/stocktakes]]), lần quét gần nhất.
- Chi tiết: từng vị trí (đã đếm xong lúc nào, ai đếm), các lần quét (mặt hàng, số lượng, lô, serial, người đếm, máy). Bấm vào vị trí để lọc lần quét. Đếm lại: bỏ các lần quét và trạng thái đếm xong của ô, dòng của ô để trống số thực tế để đếm lại trên máy.
- Xử lý chênh lệch ở [[inventory/stocktakes]] như hiện nay.

# Phần mềm tự kiểm tra
- Mặt hàng quét phải có trên đơn mua ở kho này; tổng nhận không vượt số còn phải nhận của đơn (cộng mức cho phép theo tỷ lệ chênh lệch số lượng khi bật đối chiếu đơn mua, phiếu nhập, hoá đơn ở [[sys/settings]]).
- Hàng theo dõi hạn dùng phải có hạn dùng; theo dõi serial phải quét đủ số serial, không trùng với phiếu nhận đang mở khác.
- Đơn chưa duyệt theo quy trình duyệt thì không bắt đầu nhận được.
- Chứng từ để nháp (không ghi sổ ngay) khi: đơn mua bằng ngoại tệ, chứng từ thuộc quy trình duyệt, hoặc ghi sổ báo lỗi (kỳ đã khoá, vượt sức chứa vị trí...). Mở chứng từ, sửa rồi ghi sổ; ghi sổ xong việc cất tự sinh.
- Cất: vị trí quét phải thuộc kho, đang dùng, khác vị trí lấy hàng, ở khu Cất trữ, Soạn lẻ hoặc chưa gắn khu; số lượng không quá số của việc; vị trí bật chặn sức chứa thì không vượt.
- Huỷ cất bị chặn khi hàng ở vị trí đó đã lấy đi tiếp (vị trí sẽ âm) hoặc kỳ đã khoá.
- Bổ sung: ô lấy ở khu Cất trữ hoặc chưa gắn khu (lấy chỗ khác gợi ý vẫn được), khác ô đích; đúng mặt hàng; số không quá số của việc; quét đúng ô cố định đích; hàng theo dõi lô phải ghi lô.
- Đếm: biên bản theo vị trí, đang kiểm, thuộc kho của máy; ô đã đếm xong không quét thêm (văn phòng cho đếm lại); đếm luân phiên chỉ quét mặt hàng của biên bản; hàng theo dõi lô phải có lô; theo dõi serial mỗi lần một serial, không trùng trong biên bản.

# Lưu ý
! Hoá đơn mua hàng lập khi nhận ghi nhận hàng về trước, hoá đơn của nhà cung cấp về sau: khi có hoá đơn, mở chứng từ để nhập số hoá đơn, ngày hoá đơn (kê khai thuế GTGT đầu vào theo kỳ có hoá đơn).
- Đơn mua chia nhiều dòng cùng mặt hàng: số quét chia lần lượt theo dòng đơn, phần vượt (trong mức cho phép) cộng vào dòng cuối.
- Việc cất, bổ sung chỉ đổi vị trí trong kho, không hạch toán.
! Vị trí trong kho theo dõi theo mặt hàng, không theo lô: lô ghi khi bổ sung, khi đếm để tra cứu; biên bản kiểm kê vẫn theo mặt hàng × vị trí.
- Báo thiếu nhiều lần ở một ô: tồn sổ sách của ô sai — lập biên bản kiểm kê theo vị trí, đếm ô trên máy rồi xử lý chênh lệch để sổ sách khớp.

# Liên quan
- [[inventory/wms-setup]], [[inventory/wms-pick]] (soạn hàng, giao hàng), [[inventory/wms-board]] (điều hành, năng suất), [[inventory/stocktakes]], [[inventory/cycle-count]], [[purchase/orders]], [[purchase/invoices]], [[inventory/quality]], [[inventory/bin-moves]], [[inventory/bin-stock]].`;

g['inventory/wms-pick'] = `# Màn này dùng để làm gì
Soạn hàng ở kho quản lý theo việc: lập phiếu soạn từ đơn bán (theo ngày giao), lệnh điều chuyển giữa nhà máy, lệnh sản xuất (vật tư theo định mức) hoặc lời gọi vật tư của trạm xưởng; gom nhiều phiếu thành đợt soạn; theo dõi việc lấy hàng trên máy cầm tay, đóng thùng, xác nhận giao. Giao thì hệ thống lập chứng từ xuất theo số thực lấy.

# Trước khi bắt đầu
- Kho đã thiết lập ở [[inventory/wms-setup]]: bật quản lý theo việc, có vị trí chờ giao (và vị trí cấp ra chuyền nếu cấp vật tư cho xưởng), khu và thứ tự đi của vị trí, máy cầm tay, nhân viên kho.
- Hàng phải nằm ở vị trí thuộc khu Cất trữ, Soạn lẻ hoặc chưa gắn khu (nhập kho có vị trí, cất hàng ở [[inventory/wms-work]]).
- Quyền: xem cần quyền xem chứng từ; lập, huỷ, giao người, xác nhận giao cần quyền lập / sửa chứng từ. Người xác nhận giao ở văn phòng không có quyền ghi sổ thì chứng từ để nháp.

# Thẻ Cần soạn
1. Chọn kho, chọn nguồn: Đơn bán, Điều chuyển, Lệnh sản xuất, Trạm gọi vật tư. Cột Còn phải soạn đã trừ phần đã giao và phần đang nằm trên phiếu soạn chưa giao.
2. Chọn dòng, bấm Lập phiếu soạn (hoặc nháy đúp). Hộp lập phiếu hiện từng mặt hàng: sửa Soạn lần này (để 0 thì bỏ dòng), ghi Lô khách yêu cầu nếu có (chỉ đơn bán), Ngày cần giao, Ghi chú.
3. Trạm gọi vật tư: chọn lời gọi có Lệnh đang chạy, bấm Lập phiếu cấp vật tư — lời gọi được nhận ngay, giao xong thì lời gọi xong.

# Trên máy cầm tay (nhân viên kho)
1. Bấm Soạn hàng, chọn đợt hoặc phiếu. Máy hiện từng việc theo thứ tự đi: vị trí lấy, mặt hàng, số lượng, lô gợi ý, khách / nơi nhận.
2. Quét mã vị trí (lấy chỗ khác thì quét vị trí đó), quét mã hàng, nhập số lấy; hàng theo dõi lô nhập số lô đang lấy (nhãn lô tự điền), hàng theo dõi serial quét từng serial. Bấm Lấy: hàng chuyển về vị trí chờ giao. Lấy một phần thì phần còn lại thành việc mới.
3. Ô không đủ hàng: lấy phần có rồi bấm Báo thiếu — hệ thống tìm ô khác còn hàng; không còn ô nào thì ghi giao thiếu. Báo thiếu ở ô cố định của mặt hàng thì phần mềm lập ngay việc bổ sung ô (gấp) cho nhân viên kho.
4. Mở phiếu: Thùng mới, quét hàng cho vào thùng (không quá số đã lấy). Hết việc thì Xác nhận giao.

# Thẻ Phiếu soạn
- Lọc trạng thái, ngày; phiếu chưa giao luôn hiện. Chi tiết: dòng cần soạn, việc soạn (gợi ý và thực lấy, người lấy, phiếu điều chuyển vị trí), thùng. Nút Huỷ ở việc đã lấy: xoá phiếu điều chuyển vị trí, hàng về chỗ cũ; ở việc báo thiếu: bỏ lần báo thiếu.
- Giao người: chỉ người đó thấy phiếu trên máy. Xác nhận giao: như trên máy. Mở chứng từ, Phiếu đóng gói, Nhãn thùng (mã QR BOX:số phiếu-số thùng).
- Huỷ phiếu: chỉ khi chưa lấy được gì. Mở lại: phiếu đã giao mà chứng từ xuất đã bị xoá.

# Thẻ Đợt soạn
- Gom đợt soạn: đánh dấu các phiếu đang soạn, chọn người soạn, ghi chú. Máy hiện việc của cả đợt theo thứ tự đi. Bỏ đợt: phiếu trở lại riêng lẻ.

# Chứng từ khi xác nhận giao
- Đơn bán, kho chọn Hoá đơn bán: hoá đơn bán nháp theo số thực lấy, giá / chiết khấu / thuế / vụ việc theo dòng đơn, lấy từ vị trí chờ giao — mở ở [[sales/invoices]] kiểm tra, ghi sổ, phát hành hoá đơn điện tử.
- Đơn bán, kho chọn Phiếu giao hàng: phiếu xuất giao hàng (Nợ 157) ghi sổ ngay; lập hoá đơn sau ở [[sales/deliveries]].
- Lệnh sản xuất: phiếu xuất kho Nợ 621 theo lệnh, vụ việc của lệnh, ghi sổ ngay; trạm xưởng thấy đã cấp vật tư.
- Lệnh điều chuyển: phiếu chuyển kho sang kho hàng đi đường, ghi một lần xuất của lệnh ở [[inventory/plant-transfers]].
- Giao thiếu: phần chưa lấy còn trên đơn / lệnh, lập phiếu soạn tiếp. Chứng từ vướng quy trình duyệt hoặc ghi sổ báo lỗi thì để nháp, cột Ghi chú chứng từ ghi lý do.

# Phần mềm tự kiểm tra
- Soạn không vượt số còn phải soạn; đơn bán chưa duyệt theo quy trình duyệt thì chưa soạn được; lệnh điều chuyển phải xuất từ kho này, lệnh sản xuất phải lấy vật tư ở kho này.
- Lấy hàng: đúng mặt hàng của việc; vị trí ở khu Cất trữ, Soạn lẻ hoặc chưa gắn khu; lô còn đủ ở kho (đơn bán không lấy lô hết hạn; lô đang thu hồi không bán, không cấp sản xuất; phần chờ kiểm không lấy); đúng lô khách yêu cầu; đủ serial, serial có trong danh mục, không trùng phiếu chưa giao khác.
- Xác nhận giao khi hết việc chờ lấy; kiểm lại số còn phải giao của đơn / lệnh (giao tay trong lúc soạn thì báo).

# Lưu ý
! Vị trí trong kho theo dõi theo mặt hàng, không theo lô: lô gợi ý tính theo hạn dùng của cả kho, nhân viên nhập đúng lô thực lấy.
- Phiếu điều chuyển vị trí do soạn hàng lập không sửa, xoá ở [[inventory/bin-moves]] — huỷ việc đã lấy ở thẻ Phiếu soạn.
- Hàng đã giữ cho việc bổ sung ô đang mở không gợi ý lấy cho phiếu soạn mới.

# Liên quan
- [[inventory/wms-setup]], [[inventory/wms-work]], [[inventory/wms-board]], [[sales/orders]], [[sales/invoices]], [[sales/deliveries]], [[inventory/plant-transfers]], [[costing/production-orders]], [[costing/shopfloor]].`;

g['inventory/wms-board'] = `# Màn này dùng để làm gì
Điều hành kho quản lý theo việc: việc đang chờ (nhận, cất, soạn, giao, bổ sung ô, kiểm kê), việc chờ theo khu, việc trễ, nhân viên đang trên máy cầm tay; năng suất từng nhân viên theo ngày. Mở toàn màn hình để chiếu lên TV ở kho.

# Trước khi bắt đầu
- Kho đã bật quản lý theo việc ở [[inventory/wms-setup]], vị trí đã gắn khu (việc chưa có vị trí hoặc vị trí chưa gắn khu gộp một dòng).
- Quyền: thẻ Điều hành cần quyền xem chứng từ; thẻ Năng suất nhân viên cần quyền xem báo cáo.

# Thẻ Điều hành
1. Chọn kho. Ô số liệu: phiếu nhận đang mở, việc cất chờ làm (kèm số chờ kiểm), phiếu đang soạn (kèm số việc soạn), soạn xong chờ giao, phiếu quá ngày giao (tô đỏ khi có), bổ sung ô chờ làm, biên bản đang đếm, nhân viên đang đăng nhập máy.
2. Tính trễ khi chờ quá: số giờ (1–168, mặc định 4). Việc chờ theo khu: số việc cất / soạn / bổ sung đang chờ ở từng khu (theo vị trí lấy hàng), số việc chờ quá giờ.
3. Việc trễ: việc chờ quá số giờ trên, việc soạn của phiếu quá ngày giao, phiếu soạn xong mà quá ngày giao chưa giao (tối đa 200 dòng, ngày giao sớm trước).
4. Nhân viên đang trên máy: máy, giờ đăng nhập, thao tác gần nhất, số thao tác hôm nay.
5. Tự làm mới 30 giây (bỏ chọn để dừng); Toàn màn hình (TV) để chiếu, bấm Esc để thoát.

# Thẻ Năng suất nhân viên
- Chọn khoảng ngày (tối đa một năm). Mỗi dòng một nhân viên một ngày: dòng nhận hàng đã quét, việc cất, việc soạn và số lượng soạn, báo thiếu (soạn và bổ sung), dòng cho vào thùng, việc bổ sung ô, lần quét đếm, tổng thao tác, giờ thao tác đầu / cuối, phút làm, thao tác mỗi giờ.

# Phần mềm tự kiểm tra
- Xem bảng điều hành thì phần mềm đồng bộ việc cất theo chứng từ nhận và kiểm tra bổ sung ô cố định trước khi đếm, như khi mở danh sách việc.
- Kho chưa bật quản lý theo việc thì không xem được.

# Lưu ý
! Phút làm tính từ thao tác đầu đến thao tác cuối trong ngày, gồm cả lúc nghỉ và việc không ghi trên máy; dùng để so sánh giữa các ngày, các người, không thay chấm công.
- Số lượng soạn cộng mọi mặt hàng theo đơn vị cơ bản — chỉ so được khi cùng loại hàng.
- Ngày tính theo giờ Việt Nam.

# Liên quan
- [[inventory/wms-work]], [[inventory/wms-pick]], [[inventory/wms-setup]].`;

export default g;
