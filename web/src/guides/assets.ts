/** Hướng dẫn chuẩn — phân hệ Tài sản (assets/...). Quy ước: docs/HUONG_DAN_MAN_HINH.md. */
const g: Record<string, string> = {};

g['assets/flow'] = `# Màn này dùng để làm gì
Sơ đồ công việc của phân hệ Tài sản theo thứ tự làm: ghi tăng tài sản cố định (TSCĐ), công cụ dụng cụ (CCDC); hằng tháng tính khấu hao, phân bổ; định kỳ kiểm kê; ghi giảm khi thanh lý, hỏng, mất. Bấm một ô để mở màn tương ứng.

# Các bước của quy trình
1. Lần đầu dùng phần mềm: khai tài sản đang có ở [[assets/opening]] (hoặc thêm từng cái ở danh mục), số dư 211, 214, 242 nhập ở [[gl/opening]].
2. Ghi tăng: thêm tài sản ở [[assets/fixed]] hoặc [[assets/tools]], rồi bấm Ghi tăng để liên kết hoá đơn mua đã hạch toán hoặc lập chứng từ ghi tăng.
3. Trong năm: Điều chuyển bộ phận, Đánh giá lại (TSCĐ), Điều chỉnh số kỳ (CCDC); bảo dưỡng, sửa chữa lớn, nâng cấp ở [[assets/maintenance]].
4. Cuối tháng: chạy khấu hao TSCĐ và phân bổ CCDC ở [[assets/period-end]].
5. Định kỳ: kiểm kê ở [[assets/counts]].
6. Thanh lý, hỏng, mất: bấm Ghi giảm ở danh mục tài sản.

# Lưu ý
- Ô mờ là màn bạn chưa được cấp quyền.
- Ghi tăng, ghi giảm, đánh giá lại, điều chuyển áp dụng theo tháng: tháng đó chưa được chạy khấu hao, phân bổ. Đã chạy thì huỷ tháng đó ở [[assets/period-end]] trước, làm nghiệp vụ rồi chạy lại.

# Liên quan
- Báo cáo: [[assets/schedule]], [[assets/movement]], [[assets/register]], [[assets/usage]], [[assets/by-department]], [[assets/construction-ledger]], [[assets/asset-analysis]].`;

g['assets/fixed'] = `# Màn này dùng để làm gì
Danh mục tài sản cố định: khai từng tài sản (nguyên giá, ngày bắt đầu khấu hao, số tháng, TK nguyên giá, hao mòn, chi phí) và làm mọi nghiệp vụ của tài sản bằng các nút trên thanh công cụ: Ghi tăng, Ghi giảm, Đánh giá lại, Điều chuyển, Chuyển sở hữu (thuê tài chính), In thẻ TSCĐ. Khấu hao hằng tháng chạy ở [[assets/period-end]] theo thông tin khai ở đây.

# Trước khi bắt đầu
- Hệ thống tài khoản có TK chi tiết 211x / 212x / 213x / 217x, 214x và TK chi phí ([[gl/accounts]]).
- Vụ việc, hợp đồng (nếu theo dõi khấu hao theo công trình) ở [[gl/jobs]].
- Quyền: xem danh mục để mở màn; sửa danh mục để thêm / sửa; ghi sổ chứng từ để dùng các nút nghiệp vụ.

# Các bước thực hiện
1. Bấm Thêm, nhập Mã TSCĐ, Tên, Nguyên giá, Ngày bắt đầu khấu hao, Thời gian khấu hao (tháng). Mặc định TK nguyên giá 2112, TK hao mòn 2141, TK chi phí 6424, 60 tháng.
2. Chọn TK chi phí theo bộ phận dùng: sản xuất 627x, bán hàng 641x, quản lý 642x (đầu tư XDCB 241).
3. Lưu, chọn dòng rồi bấm Ghi tăng:
   - Lấy chứng từ đã hạch toán: chọn hoá đơn mua, phiếu chi… đã ghi sổ có Nợ TK nguyên giá — không lập thêm bút toán; một hoá đơn liên kết được nhiều tài sản.
   - Lập chứng từ ghi tăng mới: chọn Ngày ghi tăng, TK đối ứng (Có) (331 mua chịu, 111/112 trả ngay, 241 XDCB hoàn thành, 411 nhận góp vốn), Nhà cung cấp, Thuế GTGT đầu vào và Thuế suất (thuế ghi Nợ 1332, lên bảng kê mua vào).
4. Khi thanh lý, nhượng bán, hỏng: bấm Ghi giảm, chọn Ngày ghi giảm, TK nhận giá trị còn lại (811; thiếu chờ xử lý 1381). Màn hiện hao mòn đến ngày ghi giảm, giá trị còn lại và bút toán trước khi bấm Ghi giảm.

# Các nghiệp vụ khác
- Đánh giá lại: nhập Ngày đánh giá, Nguyên giá mới, Hao mòn luỹ kế mới, số tháng khấu hao còn lại, Lý do. Chênh lệch ghi vào 412; từ tháng đó khấu hao = (nguyên giá mới − hao mòn mới) / số tháng còn lại. Nút Huỷ lần gần nhất để huỷ.
- Điều chuyển: đổi Bộ phận sử dụng, TK chi phí, Vụ việc từ tháng của Ngày điều chuyển; các tháng trước vẫn tính cho nơi cũ. Không lập chứng từ.
- Chuyển sở hữu (chỉ hiện với TSCĐ thuê tài chính TK 212x): chọn TK nguyên giá mới 211x, TK hao mòn mới 2141x, giá mua lại (nếu có) và TK đối ứng.
- In thẻ TSCĐ: thẻ mẫu S23-DN (PDF).
- Huỷ ghi tăng / Huỷ ghi giảm: nút đổi tên khi tài sản đã ghi tăng / ghi giảm.

# Các ô / cột chính
- Khấu hao tháng, Hao mòn luỹ kế, Giá trị còn lại, Đã tính đến (tháng gần nhất đã chạy khấu hao).
- Hao mòn luỹ kế trước khi dùng phần mềm: chỉ nhập cho tài sản có từ trước; khoá sau khi lưu.
- Theo ngày: tính theo số ngày sử dụng trong tháng bắt đầu / tháng ghi giảm; bỏ chọn là tính trọn tháng.
- CT ghi tăng, CT ghi giảm: số chứng từ đã lập hoặc liên kết.

# Phần mềm tự kiểm tra
- Nguyên giá, hao mòn không có số lẻ; hao mòn đầu kỳ từ 0 đến nguyên giá; số tháng từ 1 đến 600.
- Liên kết chứng từ: phải đã ghi sổ, có Nợ TK nguyên giá, phần chưa liên kết đủ nguyên giá; không liên kết chứng từ tài sản.
- Ghi giảm, đánh giá lại, chuyển sở hữu: phải khấu hao đủ các tháng trước; đã khấu hao tháng sau thì báo huỷ các tháng đó ở [[assets/period-end]].
- Không ngày nào trước ngày bắt đầu dùng phần mềm.

# Lưu ý
! Tiền thu thanh lý, nhượng bán (Nợ 111/112/131 / Có 711, 33311) và chi phí thanh lý lập bằng phiếu thu, hoá đơn bán như thường — chứng từ ghi giảm chỉ xoá nguyên giá và hao mòn.
! Ghi giảm trong tháng tính theo ngày: sau khi ghi giảm chạy khấu hao tháng đó để tính những ngày đã dùng.
- Tăng nguyên giá do nâng cấp làm ở [[assets/maintenance]]; huỷ cũng ở đó.

# Liên quan
- [[assets/tools]], [[assets/period-end]], [[assets/schedule]], [[assets/register]], [[assets/movement]].`;

g['assets/tools'] = `# Màn này dùng để làm gì
Danh mục công cụ dụng cụ và chi phí trả trước cần phân bổ nhiều kỳ (tiền thuê trả trước, bảo hiểm, sửa chữa lớn…): khai giá trị, số tháng phân bổ, TK chờ phân bổ, TK chi phí; ghi tăng, ghi giảm, điều chỉnh số kỳ, điều chuyển (cả một phần số lượng). Phân bổ hằng tháng chạy ở [[assets/period-end]].

# Trước khi bắt đầu
- TK chờ phân bổ 242 (hoặc 153 nếu đơn vị theo dõi ở đó) và TK chi phí đã có ở [[gl/accounts]].
- Quyền: xem danh mục để mở; sửa danh mục để thêm / sửa; ghi sổ chứng từ để dùng các nút nghiệp vụ.

# Các bước thực hiện
1. Bấm Thêm, nhập Mã CCDC, Tên, Số lượng, Đơn vị tính, Giá trị cần phân bổ, Ngày bắt đầu phân bổ, Số tháng phân bổ. Mặc định TK chờ phân bổ 242, TK chi phí 6423, 12 tháng.
2. Lưu, bấm Ghi tăng: liên kết chứng từ đã hạch toán Nợ 242 (hoá đơn mua, phiếu chi…), hoặc lập chứng từ mới với TK đối ứng (vd 153 khi xuất công cụ từ kho, 331, 111/112). Thuế GTGT ghi Nợ 1331.
3. Hỏng, mất, thôi dùng: bấm Ghi giảm, chọn Ngày, TK nhận giá trị còn lại (thường là TK chi phí của công cụ), Số lượng ghi giảm.

# Các nghiệp vụ khác
- Điều chỉnh: đổi số kỳ phân bổ còn lại; giá trị chưa phân bổ chia lại cho số kỳ mới. Không lập chứng từ.
- Điều chuyển: đổi bộ phận, TK chi phí, vụ việc từ tháng của ngày điều chuyển. Nhập Số lượng điều chuyển nhỏ hơn số đang có thì phần đó tách thành CCDC mới (ô Mã CCDC tách, gợi ý mã-1, -2…).
- Huỷ tách: chọn CCDC tách (cột Tách từ có mã gốc) rồi bấm để gộp trở lại.

# Các ô / cột chính
- Số lượng, ĐVT, Giá trị, Phân bổ tháng, Đã phân bổ, Giá trị còn lại, Đã tính đến.
- Đã phân bổ trước khi dùng phần mềm: cho CCDC có từ trước; khoá sau khi lưu.
- Tách từ: mã CCDC gốc của dòng được tách theo số lượng.

# Phần mềm tự kiểm tra
- Ghi giảm / điều chuyển một phần: số lượng phải lớn hơn 0 và nhỏ hơn số đang có; muốn cả thì để đủ số lượng.
- Giá trị và số đã phân bổ của phần tách chia theo tỷ lệ số lượng.
- CCDC đã phân bổ hết không điều chỉnh được số kỳ.
- Chi phí trả trước do lệnh sửa chữa lớn lập: huỷ bằng Huỷ hoàn thành ở [[assets/maintenance]].
- Huỷ tách bị chặn khi CCDC tách đã phân bổ, điều chuyển, điều chỉnh, có trong biên bản kiểm kê hoặc có tệp đính kèm.

# Lưu ý
! Ghi giảm một phần số lượng tạo CCDC mới rồi ghi giảm CCDC đó; CCDC gốc phân bổ tiếp phần còn lại.
- Đã phân bổ hết mà ghi giảm: chỉ ghi ngày ghi giảm, không lập chứng từ.

# Liên quan
- [[assets/fixed]], [[assets/period-end]], [[assets/schedule]], [[assets/usage]].`;

g['assets/opening'] = `# Màn này dùng để làm gì
Khai hàng loạt TSCĐ, CCDC / chi phí trả trước đang theo dõi khi bắt đầu dùng phần mềm (hoặc thêm nhiều tài sản một lúc) bằng tệp Excel. Màn này là màn nhập dữ liệu chung, mở sẵn ở loại TSCĐ, CCDC đầu kỳ. Không ghi sổ: nguyên giá, hao mòn đầu kỳ vẫn nhập ở số dư đầu kỳ tài khoản.

# Trước khi bắt đầu
- Tài khoản 211x, 214x, 242, TK chi phí đã có ở [[gl/accounts]].
- Quyền: sửa danh mục.

# Các bước thực hiện
1. Bấm Tải tệp mẫu, điền mỗi tài sản một dòng, giữ nguyên tên cột.
2. Bấm Chọn tệp Excel…, rồi Kiểm tra. Lưới hiện từng dòng: Thêm mới, Cập nhật hoặc Lỗi.
3. Sửa tệp đến khi hết lỗi, bấm Nhập vào phần mềm.
4. Nhập số dư 211, 214, 242 ở [[gl/opening]]; khung Đối chiếu số dư đầu kỳ bên cạnh so số của tài sản với số dư tài khoản.

# Cột của tệp
- Bắt buộc: Loại (TSCĐ hoặc CCDC), Mã tài sản, Tên tài sản, Nguyên giá (CCDC: giá trị cần phân bổ), Ngày bắt đầu tính, Số tháng (tổng thời gian tính từ ngày bắt đầu).
- Hao mòn luỹ kế đầu kỳ: đã khấu hao / phân bổ trước ngày bắt đầu dùng phần mềm; trống = 0.
- TK nguyên giá (trống: TSCĐ 2112, CCDC 242), TK hao mòn (TSCĐ; trống 2141), TK chi phí (trống: TSCĐ 6424, CCDC 6423).
- Số lượng (CCDC; trống = 1), Đơn vị tính, Nhóm, Bộ phận sử dụng, Ghi chú.
- Tính theo ngày: x = tính theo số ngày sử dụng tháng đầu / tháng ghi giảm; trống: TSCĐ có, CCDC không.

# Phần mềm tự kiểm tra
- Ghép theo Loại + Mã: đã có thì cập nhật, chưa có thì thêm; trùng trong tệp là lỗi.
- Tài sản đã phát sinh nghiệp vụ (ghi tăng, khấu hao, đánh giá lại, điều chuyển, tách) không cập nhật được — sửa ở danh mục.
- TSCĐ số lượng phải là 1; số tiền không có số lẻ; số tháng 1–600; hao mòn đầu kỳ không vượt nguyên giá; TK phải là TK chi tiết.
- Có một dòng lỗi là không dòng nào được ghi.

# Lưu ý
! Ngày bắt đầu tính có thể trước ngày bắt đầu dùng phần mềm; khi đó nhập đúng hao mòn luỹ kế đến ngày đó, tháng đầu chạy khấu hao sẽ tính tiếp.

# Liên quan
- [[assets/fixed]], [[assets/tools]], [[gl/opening]], [[sys/import-history]].`;

g['assets/maintenance'] = `# Màn này dùng để làm gì
Quản lý bảo trì thiết bị nội bộ: kế hoạch bảo dưỡng theo chu kỳ thời gian hoặc chỉ số sử dụng (giờ máy, km…), lệnh bảo trì tập hợp chi phí thực tế, ghi chỉ số, tổng hợp chi phí theo tài sản. Khi hoàn thành, phần mềm hạch toán chi phí theo loại lệnh: thường xuyên vào chi phí, sửa chữa lớn kết chuyển hoặc phân bổ nhiều kỳ, nâng cấp tăng nguyên giá TSCĐ.

# Trước khi bắt đầu
- Tài sản đã có ở [[assets/fixed]], [[assets/tools]].
- Quản trị bấm Tuỳ chọn TK để chọn TK tập hợp chi phí sửa chữa lớn / nâng cấp (mặc định 2413) và TK chi phí trả trước (mặc định 242).
- Quyền: xem chứng từ để mở; sửa bảo trì để lập kế hoạch, lệnh, chỉ số; duyệt bảo trì để Hoàn thành / Huỷ hoàn thành.

# Các bước thực hiện
1. Thẻ Kế hoạch bảo trì: Thêm kế hoạch — Mã, Tên, Tài sản, Loại bảo trì, chu kỳ theo ngày / tháng và / hoặc theo chỉ số (Đơn vị đo, Chỉ số mỗi lần), Báo trước, Mốc bắt đầu, Chi phí dự kiến mỗi lần.
2. Khi kế hoạch Sắp đến hạn / Quá hạn (lọc Đến hạn / quá hạn): chọn dòng, bấm Lập lệnh. Lệnh ngoài kế hoạch lập ở thẻ Lệnh bảo trì.
3. Trên lệnh: dùng Xuất vật tư, Hoá đơn dịch vụ, Phiếu chi để lập chứng từ đã gắn sẵn lệnh; nhân công nội bộ, trích trước ghi ở Chi phí khác (Thêm dòng: Diễn giải, TK Có, Đối tượng, Số tiền).
4. Ghi sổ các chứng từ gắn lệnh, rồi bấm Hoàn thành: nhập Ngày hoàn thành, chỉ số (nếu kế hoạch theo chỉ số), Kết thúc dừng máy; sửa chữa lớn chọn Kết chuyển hết vào chi phí hoặc Chi phí trả trước, phân bổ nhiều kỳ (Số kỳ, Mã chi phí trả trước); nâng cấp nhập Số tháng khấu hao còn lại.
5. Thẻ Chỉ số sử dụng: ghi chỉ số định kỳ để kế hoạch theo chỉ số biết khi nào đến hạn. Máy, khuôn dùng ở xưởng có thể tự lấy chỉ số (giờ chạy, số sản phẩm, số lần dập) từ báo cáo công đoạn: khai ở [[costing/shopfloor]], Danh mục › Khuôn, chỉ số máy; khi đó không ghi tay chỉ số đơn vị đo đó.

# Các ô / cột chính
- Lệnh: Chi phí thực tế = chứng từ gắn lệnh đã ghi sổ vào TK tập hợp + chi phí khác; Chênh lệch so với Dự kiến; Dừng máy (giờ); Phiếu hoàn thành.
- TK tập hợp: lệnh thường xuyên dùng TK chi phí của lệnh; sửa chữa lớn / nâng cấp dùng TK tập hợp trong Tuỳ chọn TK.
- Tổng hợp theo tài sản: số lệnh xong / đang làm, chi phí theo loại, dừng máy, trong khoảng ngày chọn.

# Phần mềm tự kiểm tra
- Sửa chữa lớn, nâng cấp chỉ cho TSCĐ; CCDC chỉ bảo dưỡng thường xuyên.
- Hoàn thành: chứng từ gắn lệnh phải đã ghi sổ và không sau ngày hoàn thành; có giờ bắt đầu dừng máy thì phải có giờ kết thúc.
- Chỉ số không nhỏ hơn số đọc trước, không lớn hơn số đọc sau; một ngày một số đọc mỗi đơn vị đo.
- Mỗi kế hoạch chỉ có một lệnh đang mở. Lệnh có chứng từ gắn không xoá / huỷ được — gỡ lệnh khỏi chứng từ trước.

# Lưu ý
! Sửa chứng từ gắn lệnh sau khi hoàn thành: lệnh báo đỏ chi phí đã thay đổi — bấm Huỷ hoàn thành rồi Hoàn thành lại.
! Nâng cấp tăng nguyên giá từ tháng hoàn thành: phải khấu hao đủ các tháng trước ([[assets/period-end]]).
- Kế hoạch đến hạn chưa lập lệnh hiện ở [[overview/todo]].

# Liên quan
- [[assets/fixed]], [[assets/tools]], [[inventory/issues]], [[purchase/invoices]], [[cash/payments]].`;

g['assets/counts'] = `# Màn này dùng để làm gì
Lập biên bản kiểm kê TSCĐ hoặc CCDC: phần mềm lấy sẵn mọi tài sản đang theo dõi tại ngày kiểm kê, người kiểm ghi tình trạng (Đang dùng tốt, Hỏng, Không dùng, Mất), vị trí, số lượng thực tế, rồi chốt biên bản. Kiểm kê không lập bút toán.

# Trước khi bắt đầu
- Tài sản ở [[assets/fixed]], [[assets/tools]] đã ghi tăng, đúng bộ phận.
- Quyền: xem danh mục để xem; sửa danh mục để lập, ghi, chốt, xoá.

# Các bước thực hiện
1. Bấm Kiểm kê mới: chọn Ngày kiểm kê, Loại (TSCĐ hoặc CCDC, chi phí trả trước), Bộ phận sử dụng (để trống = mọi bộ phận), Diễn giải, Thành phần kiểm kê. Bấm Lập biên bản.
2. Biên bản mở ra: từng dòng chọn Tình trạng, ghi Vị trí, Ghi chú; CCDC nhập SL thực tế, cột Chênh lệch tự tính (thiếu tô đỏ).
3. Nút Chưa kiểm = Đang dùng tốt điền nhanh các dòng còn trống. Ô lọc: Tất cả / Chưa kiểm / Hỏng / không dùng / mất.
4. Bấm Lưu giữa chừng; xong bấm Chốt biên bản.
5. Tài sản hỏng, mất cần xử lý: Ghi giảm ở danh mục tài sản.

# Các ô / cột chính
- Danh sách: Đã kiểm (số dòng đã ghi / tổng), Tốt, Hỏng, Không dùng, Mất, Thiếu SL, Trạng thái Đang kiểm / Đã chốt.
- Biên bản: Mã, Tên tài sản, Nhóm, Bộ phận, Nguyên giá, SL sổ, SL thực tế, Chênh lệch, Tình trạng, Vị trí, Ghi chú.

# Phần mềm tự kiểm tra
- Chốt chỉ khi mọi dòng đã ghi tình trạng.
- Biên bản đã chốt chỉ xem, không sửa, không xoá.

# Lưu ý
! Kiểm kê chỉ ghi nhận; hỏng, mất, thiếu phải xử lý bằng Ghi giảm (TK 1381 nếu chờ xử lý) ở [[assets/fixed]], [[assets/tools]].
- CCDC có trong biên bản kiểm kê thì không huỷ tách được — xoá biên bản nháp trước.

# Liên quan
- [[assets/usage]], [[assets/movement]].`;

g['assets/period-end'] = `# Màn này dùng để làm gì
Chạy khấu hao TSCĐ (chứng từ KH) và phân bổ CCDC, chi phí trả trước (chứng từ PB) hằng tháng. Đây là màn Thực hiện cuối kỳ dùng chung với Tổng hợp; hướng dẫn đầy đủ các bước khác ở [[gl/period-end]].

# Trước khi bắt đầu
- Tài sản đã khai đủ ở [[assets/fixed]], [[assets/tools]]; ghi tăng, ghi giảm, điều chuyển, đánh giá lại trong tháng đã làm xong.
- Quyền: xem chứng từ để mở; ghi sổ chứng từ để Thực hiện / Chạy lại / huỷ.

# Các bước thực hiện
1. Chọn Tháng, Năm (mặc định tháng trước).
2. Ở bước Khấu hao tài sản cố định bấm Xem trước để xem bút toán: Nợ TK chi phí của từng tài sản / Có TK hao mòn 214x. Bấm Thực hiện.
3. Ở bước Phân bổ công cụ dụng cụ: Nợ TK chi phí / Có TK chờ phân bổ (vd 242). Bấm Thực hiện.
4. Bước đã làm hiện dấu tích, số chứng từ, số tiền. Dòng đỏ "Số liệu đã thay đổi sau lần chạy" thì bấm Chạy lại.
5. Xem kết quả ở [[assets/schedule]] (ô đã ghi sổ) và [[assets/by-department]].

# Cách tính
- Khấu hao đường thẳng: mỗi tháng = nguyên giá / số tháng (làm tròn đồng), không vượt giá trị còn lại; phần lẻ do làm tròn dồn vào tháng cuối để giá trị còn lại về đúng 0.
- Tài sản bật Theo ngày: tháng bắt đầu và tháng ghi giảm = khấu hao tháng × số ngày sử dụng / số ngày của tháng. Không bật: tính trọn tháng bắt đầu, thôi tính từ tháng ghi giảm.
- Từ tháng đánh giá lại / điều chỉnh: tính như tài sản mới có giá trị = giá trị còn lại mới, số tháng = số tháng còn lại. Điều chuyển: chi phí vào bộ phận, TK chi phí, vụ việc mới từ tháng điều chuyển.

# Phần mềm tự kiểm tra
- Tháng đã khoá sổ: chỉ xem ([[gl/periods]]).
- Đã chạy tháng sau thì phải huỷ tháng sau trước khi huỷ / chạy lại tháng này.

# Lưu ý
! Muốn ghi tăng, ghi giảm, đánh giá lại, điều chuyển vào tháng đã chạy: huỷ kết quả từ tháng đó trở đi (nút thùng rác của bước), làm nghiệp vụ rồi chạy lại.

# Liên quan
- [[gl/period-end]], [[assets/schedule]], [[assets/by-department]].`;

g['assets/schedule'] = `# Màn này dùng để làm gì
Bảng tính khấu hao TSCĐ hoặc phân bổ CCDC theo từng tháng của một năm cho từng tài sản: tháng đã chạy và tháng dự kiến. Dùng để kiểm tra trước khi chạy cuối kỳ và lập kế hoạch chi phí.

# Cách xem
1. Chọn Khấu hao TSCĐ hoặc Phân bổ CCDC, chi phí trả trước.
2. Nhập Năm. Bảng tự tải lại khi đổi.

# Các cột
- Nguyên giá, Luỹ kế đầu năm, T1 … T12, Cả năm, Còn lại cuối năm.
- Ô tô màu đã ghi sổ: tháng đã chạy ở [[assets/period-end]]; ô màu dự kiến: chưa chạy, tính theo thông tin hiện tại.

# Lưu ý
- Số dự kiến thay đổi khi bạn đánh giá lại, điều chỉnh, điều chuyển hoặc ghi giảm tài sản.
- Cộng cột của một tháng đã chạy phải bằng số tiền chứng từ KH / PB tháng đó.

# Liên quan
- [[assets/period-end]], [[assets/by-department]], [[assets/movement]].`;

g['assets/movement'] = `# Màn này dùng để làm gì
Báo cáo tình hình tăng giảm TSCĐ hoặc CCDC trong kỳ: nguyên giá và hao mòn (đã phân bổ) đầu kỳ, tăng, đánh giá lại, giảm, khấu hao trong kỳ, cuối kỳ và giá trị còn lại của từng tài sản hoặc gộp theo nhóm.

# Cách xem
1. Chọn kỳ (mặc định cả năm), Loại tài sản (TSCĐ hoặc CCDC, chi phí trả trước).
2. Tick Gộp theo nhóm nếu chỉ cần cộng theo nhóm.
3. Bấm Xem.

# Các cột
- Nguyên giá đầu kỳ, Tăng, Đánh giá lại (CCDC: Tách theo SL), Giảm, Nguyên giá cuối kỳ.
- Hao mòn (Đã phân bổ) đầu kỳ, Khấu hao (Phân bổ) trong kỳ, … giảm, … cuối kỳ; Giá trị còn lại.
- Ghi chú: ngày ghi giảm, hoặc "Hết khấu hao, còn dùng" (giá trị còn lại 0 mà chưa ghi giảm, tô đỏ).

# Dùng để kiểm tra
- Nguyên giá cuối kỳ khớp số dư TK 211x (CCDC: 242), hao mòn cuối kỳ khớp TK 214x.

# Liên quan
- [[assets/register]], [[assets/usage]], [[assets/asset-analysis]].`;

g['assets/register'] = `# Màn này dùng để làm gì
Sổ tài sản cố định theo năm (mẫu S21-DN): từng TSCĐ dùng trong năm với chứng từ ghi tăng, nguyên giá, tỷ lệ khấu hao, khấu hao năm, chứng từ và lý do ghi giảm; nhóm theo loại, có dòng cộng nhóm.

# Cách xem
1. Nhập Năm, bấm Xem.

# Các cột
- Số CT ghi tăng, Ngày ghi tăng, Mã, Tên, đặc điểm, ký hiệu TSCĐ, Bộ phận sử dụng, Tháng năm đưa vào SD.
- Nguyên giá (cuối năm, hoặc tại ngày ghi giảm), Tỷ lệ KH (%/năm), Khấu hao năm.
- KH đã tính đến khi ghi giảm, Số CT ghi giảm, Ngày ghi giảm, Lý do giảm.
- Dòng Nhóm: cộng nguyên giá, khấu hao năm của nhóm; dòng tiêu đề hiện cộng toàn sổ.

# Lưu ý
- Nhóm lấy theo ô Nhóm của tài sản ở [[assets/fixed]].
- Thẻ từng tài sản (S23-DN): nút In thẻ TSCĐ ở [[assets/fixed]].

# Liên quan
- [[assets/movement]], [[assets/usage]].`;

g['assets/usage'] = `# Màn này dùng để làm gì
Sổ theo dõi TSCĐ và công cụ dụng cụ tại nơi sử dụng (mẫu S22-DN) theo năm: theo từng bộ phận, các lần ghi tăng (đưa vào sử dụng, nhận điều chuyển) và ghi giảm (điều chuyển đi, thanh lý) với số lượng, đơn giá, thành tiền.

# Cách xem
1. Nhập Năm, chọn Loại (TSCĐ và CCDC, hoặc một loại), bấm Xem.
2. Bảng trên: tổng hợp từng bộ phận (đầu năm, tăng, giảm, cuối năm — số lượng và tiền). Bấm một bộ phận để bảng dưới chỉ hiện bộ phận đó; nút Tất cả bộ phận để bỏ lọc.

# Các cột bảng dưới
- Tăng: số CT, ngày, Nội dung tăng, SL, Đơn giá, thành tiền.
- Giảm: số CT, ngày, Lý do giảm, SL, thành tiền.

# Lưu ý
- Bộ phận lấy theo lịch sử điều chuyển; số tiền là nguyên giá (giá trị công cụ) tại ngày phát sinh.
- CCDC điều chuyển một phần số lượng hiện như giảm ở bộ phận cũ, tăng ở bộ phận mới.

# Liên quan
- [[assets/counts]], [[assets/by-department]], [[assets/movement]].`;

g['assets/construction-ledger'] = `# Màn này dùng để làm gì
Sổ chi phí đầu tư xây dựng (mẫu S45-DN) cho TK 241: số dư đầu kỳ, từng chứng từ phát sinh, chia cột theo khoản mục phí, phần ghi Có (kết chuyển hoàn thành) và số dư cuối kỳ; lọc được theo công trình.

# Cách xem
1. Chọn kỳ (mặc định cả năm) và Tài khoản 241 hoặc TK chi tiết (2411, 2412, 2413).
2. Chọn Công trình (vụ việc) nếu chỉ xem một công trình.
3. Bấm Xem. Nhấp đúp một dòng để mở chứng từ.

# Cách đọc sổ
- Dòng Số dư đầu kỳ, các dòng ghi Nợ, Cộng số phát sinh trong kỳ, Ghi Có TK 241 và các dòng ghi Có, Số dư cuối kỳ.
- Cột theo khoản mục phí ghi trên dòng chứng từ ([[gl/expense-items]]); cột Chưa phân khoản mục là phần chưa gắn khoản mục.

# Lưu ý
- Chỉ gồm chứng từ đã ghi sổ. Ghi khoản mục phí và công trình ngay trên chứng từ để sổ chia cột đúng.
- Công trình hoàn thành: ghi tăng TSCĐ ở [[assets/fixed]] với TK đối ứng 241.

# Liên quan
- [[costing/cost-ledger]], [[gl/jobs]].`;

g['assets/by-department'] = `# Màn này dùng để làm gì
Tổng hợp số khấu hao TSCĐ hoặc phân bổ CCDC đã trích theo từng tháng, cộng theo bộ phận sử dụng, TK chi phí, vụ việc hoặc từng tài sản. Dùng để đối chiếu chi phí khấu hao vào từng bộ phận, công trình.

# Cách xem
1. Chọn kỳ (mặc định cả năm), Loại tài sản.
2. Chọn Tổng hợp theo: bộ phận sử dụng, TK chi phí, vụ việc hoặc tài sản.
3. Bấm Xem.

# Các cột
- Mỗi tháng đã trích một cột (T1/năm …), cột Cộng.
- Dòng "(Không có)": tài sản chưa gắn bộ phận / vụ việc.

# Lưu ý
- Chỉ gồm tháng đã chạy ở [[assets/period-end]].
- Tài sản điều chuyển tính theo nơi sử dụng của từng tháng.

# Liên quan
- [[assets/schedule]], [[assets/usage]].`;

g['assets/asset-analysis'] = `# Màn này dùng để làm gì
Báo cáo phân tích TSCĐ tại ngày cuối kỳ: số tài sản, nguyên giá, hao mòn luỹ kế, giá trị còn lại và khấu hao trong kỳ, cộng nhóm theo loại tài sản, tài khoản, bộ phận sử dụng, tình trạng, vụ việc, năm bắt đầu dùng hoặc từng tài sản.

# Các bước thực hiện
1. Chọn kỳ ở ô Kỳ nhanh hoặc gõ Từ ngày, Đến ngày.
2. Chọn chiều cộng nhóm cấp 1, cấp 2; chọn sắp xếp và số nhóm đầu muốn hiện nếu cần.
3. Bấm Xem.

# Các chỉ tiêu
- Số TS đang theo dõi, Nguyên giá, Hao mòn luỹ kế (tại ngày cuối kỳ).
- Giá trị còn lại = Nguyên giá − Hao mòn luỹ kế.
- Khấu hao trong kỳ: số đã trích trong khoảng ngày chọn.
- Dòng "(Chưa phân loại)", "(Chưa gán bộ phận)", "(Không vụ việc)": tài sản chưa khai chiều đó.

# Liên quan
- [[assets/movement]], [[assets/register]], [[assets/by-department]].`;

export default g;
