# Đề xuất: bật / tắt phân hệ theo đơn vị

Ngày 16/12/2026. Đã duyệt và làm xong 16/12/2026 (262). Bảng dưới là bản được duyệt; danh sách hiện hành nằm ở `src/ScarletSails.Erp.Api/Domain/AppModules.cs`.

Khác bản duyệt hai điểm: dự toán dự án tính là số liệu của Ngân sách vì màn lập dự toán nằm ở công tắc đó; tắt một công tắc trên màn thì công tắc cần nó tắt theo, không bắt tắt từng cái.

## Mục đích

- Đơn vị chỉ dùng kế toán và kho không phải thấy sản xuất, CRM, dự án.
- Phân hệ nhà máy viết thêm trong phần mềm này, đơn vị không dùng thì tắt. Không tách web, không nuôi nhiều bản.

## Phần lõi, luôn bật: 215 / 336 màn

Kế toán, tiền, công nợ, thuế, hoá đơn, sổ kho, hoá đơn mua và hoá đơn bán.

| Phân hệ | Số màn | Màn hình |
|---|---|---|
| Tổng quan | 5 | Tổng quan, Việc cần làm, Phê duyệt chứng từ, Uỷ quyền phê duyệt, Sơ đồ quy trình tổng thể |
| Tổng hợp | 42 | Phiếu kế toán, Chứng từ định kỳ, Chuyển các giao dịch vào sổ cái, Bút toán huỷ, Đánh lại số chứng từ, In phiếu kế toán tổng hợp, Chứng từ ghi sổ, sổ đăng ký CTGS, Tổng hợp phát sinh theo đối tượng, Tổng hợp phát sinh theo vụ việc, Tổng hợp phát sinh theo mã thống kê, Bảng cân đối phát sinh các tiểu khoản của một tài khoản, Tổng hợp phát sinh theo tài khoản, tài khoản đối ứng, Báo cáo số dư tài khoản, Sổ nhật ký chung, Sổ chi tiết tài khoản, Sổ theo dõi thanh toán bằng ngoại tệ (S33-DN), Sổ theo dõi chi tiết nguồn vốn kinh doanh (S44-DN), Bảng kê chứng từ, Khoản mục phí, Mã thống kê, Lãi lỗ theo bộ phận, kênh, khu vực, Chi phí theo khoản mục phí, Sổ chữ T của một tài khoản, Bảng cân đối phát sinh các tài khoản, Hệ thống tài khoản, Số dư đầu kỳ, Dự án, vụ việc, hợp đồng, Nhân viên (đối tượng), Báo cáo tình hình tài chính (B01), Kết quả hoạt động kinh doanh (B02), Lưu chuyển tiền tệ trực tiếp (B03), Lưu chuyển tiền tệ gián tiếp (B03), Kết quả kinh doanh theo vụ việc / bộ phận, Báo cáo quản trị tự thiết kế, Phân tích báo cáo tài chính, Thuyết minh báo cáo tài chính (B09), Doanh thu chưa thực hiện, Thực hiện cuối kỳ, Danh mục khoá sổ, Khoá sổ kỳ kế toán, Chi phí phân tích, Doanh thu phân tích theo sổ cái |
| Tiền | 33 | Phiếu thu tiền mặt, Phiếu chi tiền mặt, Giấy báo có, Giấy báo nợ, Đề nghị thu chi, Theo dõi tạm ứng, hoàn ứng, Tạo phiếu thu từ hoá đơn, Tạo phiếu chi từ hoá đơn, In nhiều chứng từ, Lệnh chi ngân hàng (tệp pain.001), Đối chiếu ngân hàng (sao kê), Nhập chứng từ thu, chi, phiếu kế toán từ Excel, Kiểm kê quỹ tiền mặt, Tính tỷ giá xuất quỹ, Xác nhận số dư tiền gửi ngân hàng, Sổ quỹ tiền mặt, Sổ tiền gửi ngân hàng, Sổ nhật ký thu tiền, Sổ nhật ký chi tiền, Bảng cân đối phát sinh theo ngày của một tài khoản, Số dư tại quỹ và ngân hàng, Bảng kê số dư tiền theo ngày, Báo cáo tiền vay, Tổng hợp tình hình khế ước cho vay, Dự báo dòng tiền, Lịch trả nợ vay, Lịch thu nợ cho vay, Khoản thu, chi định kỳ, Khế ước vay, Khế ước cho vay, Tài khoản ngân hàng, Tiền tệ và tỷ giá, Thu – chi tiền phân tích |
| Phải thu | 16 | Khách hàng, Tổng hợp công nợ phải thu, Sổ chi tiết công nợ phải thu, Sổ chi tiết thanh toán với người mua bằng ngoại tệ (S32-DN), Tuổi nợ phải thu, Tuổi nợ phải thu khác, Hạn mức nợ khách hàng, Bù trừ công nợ, Trích lập dự phòng nợ phải thu khó đòi, Biên bản đối chiếu công nợ, Thư nhắc nợ đã gửi, Nhóm khách hàng, nhà cung cấp, Đối trừ thu tiền với hoá đơn, Theo dõi thanh toán hoá đơn bán, Công nợ đầu kỳ theo hoá đơn, Phát sinh công nợ phân tích |
| Phải trả | 12 | Nhà cung cấp, Tổng hợp công nợ phải trả, Sổ chi tiết công nợ phải trả, Sổ chi tiết thanh toán với người bán bằng ngoại tệ (S32-DN), Tuổi nợ phải trả, Đối trừ chi tiền với hoá đơn, Theo dõi thanh toán hoá đơn mua, Công nợ đầu kỳ theo hoá đơn, Đề xuất thanh toán theo hạn, Bù trừ công nợ, Biên bản đối chiếu công nợ, Nhóm khách hàng, nhà cung cấp |
| Bán hàng | 12 | Hoá đơn bán hàng, Hàng bán bị trả lại, Giảm giá hàng bán, Thu nợ khách hàng, Nhập hoá đơn bán từ tệp XML, Nhập hoá đơn bán, mua, phiếu kho từ Excel, Sổ nhật ký bán hàng, Biểu đồ bán hàng, Sổ chi tiết bán hàng, Khách hàng, Mặt hàng, giá bán, Doanh số bán hàng phân tích |
| Hoá đơn | 14 | Hoá đơn điện tử, Phiếu xuất kho điện tử, Bảng tổng hợp dữ liệu hoá đơn điện tử (01/TH-HĐĐT), Hoá đơn điện tử cần xử lý (không hợp lệ), Lịch sử truyền nhận hoá đơn điện tử, Thông báo hoá đơn đã lập sai (04/SS-HĐĐT), Bảng kê hoá đơn đã lập sai (01/BK-ĐCTT), Sổ thông báo của cơ quan thuế, Hoá đơn đầu vào, Nhập hoá đơn mua từ tệp XML, Đăng ký sử dụng hoá đơn điện tử (01/ĐKTĐ-HĐĐT), Mẫu số, ký hiệu hoá đơn, Kết nối nhà cung cấp hoá đơn điện tử, Cấu hình hoá đơn điện tử |
| Mua hàng | 14 | Hoá đơn mua hàng, Nhập hoá đơn mua, bán, phiếu kho từ Excel, Nhập chi phí mua hàng từ Excel, Chi phí mua hàng, Giảm giá hàng mua, Hàng hoá, dịch vụ, Trả lại hàng mua, Nhận hoá đơn, Phân tích giá mua, Biểu đồ mua hàng, Sổ nhật ký mua hàng, Bảng kê hàng hoá mua vào, Nhà cung cấp, Mua hàng phân tích |
| Tồn kho | 18 | Phiếu nhập kho, Phiếu xuất kho, Phiếu chuyển kho, Nhập kho từ ảnh phiếu, Nhập phiếu kho, chuyển kho từ Excel, Kiểm kê kho, Biểu đồ kho, Tổng hợp nhập xuất tồn, Tổng hợp chi tiết vật tư, hàng hoá theo TK (S11-DN), Thẻ kho, Tồn kho theo kho, Hàng chậm luân chuyển, Tính giá xuất kho, Mặt hàng, vật tư, Nhóm hàng, Kho, Tồn kho đầu kỳ, Nhập – xuất kho phân tích |
| Thuế | 16 | Khai thuế, Danh sách NCC có rủi ro, Nhập danh sách NCC có rủi ro từ Excel, Hoá đơn mua vào của NCC có rủi ro, Bảng kê hoá đơn bán ra, Bảng kê hoá đơn mua vào, Tờ khai thuế GTGT (01/GTGT), Phụ lục giảm thuế GTGT, Đối chiếu thuế GTGT sổ cái – bảng kê, Hoá đơn mua phải thanh toán không dùng tiền mặt, Bảng kê mua vào không có hoá đơn (01/TNDN), Thuế TNDN tạm tính quý, Quyết toán thuế TNDN (03/TNDN), Nộp thuế & tiền chậm nộp, Lịch nộp thuế, Khấu trừ thuế GTGT cuối kỳ |
| Phân tích tài chính | 4 | Các chỉ số phân tích, Doanh thu, Báo cáo phân tích (nhận xét tình hình tài chính), Báo cáo quản trị tự thiết kế |
| Hệ thống | 25 | Đơn vị, Văn bản pháp luật, Soát tham số theo quy định, Người dùng, Phiên đăng nhập, Vai trò và quyền, Phạm vi dữ liệu, xung đột quyền, Nhập dữ liệu từ Excel, Quy trình phê duyệt, Nhắc duyệt quá hạn, Cấu hình thư điện tử, Tin nhắn SMS / Zalo, Khoá API tích hợp, Webhook & nhật ký API, Góp ý / báo lỗi, Bảo vệ dữ liệu cá nhân, Tuỳ chọn đơn vị, Thông tin hỗ trợ (hotline, email, hướng dẫn), Nhật ký hệ thống, Nhật ký thay đổi dữ liệu, Nhật ký lỗi hệ thống, Vận hành hệ thống, Lịch sử nhập dữ liệu, Dung lượng tệp đính kèm, Sao lưu dữ liệu đơn vị |
| Báo cáo | 4 | Trung tâm báo cáo, Báo cáo tự thiết kế, Dashboard BI, Phân quyền báo cáo |

## 17 công tắc

| Công tắc | Số màn | Cần bật trước | Màn hình |
|---|---|---|---|
| Đơn hàng, báo giá | 13 |  | Báo giá, Đơn đặt hàng, Phiếu giao hàng, Khả năng đáp ứng đơn bán, Tình hình thực hiện đơn đặt hàng, Lãi lỗ theo đơn đặt hàng, Đơn hàng bán / mua phân tích, Đề nghị mua hàng, Báo giá nhà cung cấp, Đơn mua hàng, Gợi ý đặt hàng theo tồn kho, Tình hình thực hiện đơn mua hàng, Đánh giá nhà cung cấp |
| Bảng giá, khuyến mại, chiết khấu, hoa hồng | 9 |  | Chiết khấu thương mại theo doanh số, Chính sách hoa hồng, Tính, hạch toán hoa hồng, Chương trình khuyến mại, Doanh số theo chương trình khuyến mại, Bảng giá bán, Tính giá bán, Chiết khấu thương mại được hưởng theo doanh số, Bảng giá mua |
| Hợp đồng mua bán | 2 |  | Hợp đồng bán, Hợp đồng mua |
| Dịch vụ sau bán | 3 |  | Phiếu dịch vụ, bảo hành, Hợp đồng dịch vụ, bảo trì, Lịch bảo trì |
| Kho nâng cao (vị trí, lô, serial, kiểm kê luân phiên, thu hồi, lắp ráp) | 11 |  | Tra cứu serial, bảo hành, Tra cứu serial, Kiểm kê luân phiên (ABC), Điều chuyển vị trí trong kho, Lắp ráp, tháo dỡ, Thu hồi sản phẩm, Truy xuất lô, Tồn kho theo lô, hạn dùng, Tồn kho theo vị trí, Vị trí trong kho, Nhập vị trí, xếp hàng vào vị trí từ Excel |
| Tài sản, công cụ dụng cụ | 12 |  | Tài sản cố định, Công cụ dụng cụ, chi phí trả trước, Bảng tính khấu hao, phân bổ, Khai báo TSCĐ, CCDC đầu kỳ, Kiểm kê tài sản, Tình hình tăng giảm tài sản, Sổ tài sản cố định (S21-DN), Sổ theo dõi TSCĐ, CCDC tại nơi sử dụng (S22-DN), Sổ chi phí đầu tư xây dựng (S45-DN), Khấu hao theo bộ phận, Tính khấu hao, phân bổ, TSCĐ phân tích |
| Bảo trì thiết bị | 1 | Tài sản, công cụ dụng cụ | Bảo trì thiết bị |
| Sản xuất, giá thành | 17 |  | Gia công ngoài, Lệnh sản xuất, Tính giá thành, Lệnh sản xuất, Xuất nguyên vật liệu sản xuất, Nhập kho thành phẩm, Tính NVL cần xuất theo định mức, So sánh NVL thực tế với định mức, Giá thành sản phẩm qua các kỳ, Chi phí, giá thành theo đơn hàng, Thẻ tính giá thành sản phẩm, dịch vụ (S37-DN), Sổ chi phí sản xuất, kinh doanh (S36-DN), Chi phí dở dang đầu kỳ, Giá thành định mức / kế hoạch, So sánh giá thành thực tế với định mức, Định mức nguyên vật liệu, Thực hiện cuối kỳ |
| Hoạch định vật tư, công đoạn | 4 | Sản xuất, giá thành | Hoạch định nhu cầu vật tư (MRP), Công đoạn & năng lực, Hoạch định nhu cầu vật tư (MRP), Dự báo nhu cầu, kế hoạch sản xuất |
| Kiểm tra chất lượng | 1 |  | Kiểm tra chất lượng khi nhập |
| Tiền lương | 10 |  | Hạch toán tiền lương, Bộ phận → TK chi phí lương, Trả lương, nộp bảo hiểm, thuế TNCN, Tổng hợp tiền lương theo bộ phận, Chi phí nhân sự từ HRM, Chi phí nhân sự từ HRM → TK, Khấu trừ thuế TNCN, Bảng thanh toán tiền lương, Tổng hợp lương nhân viên, Sổ chi tiết phải trả người lao động |
| Dự án, xây dựng | 5 |  | Tình hình thực hiện dự án, Tổng hợp lãi lỗ dự án, Hợp đồng xây dựng (doanh thu theo phần hoàn thành), Dự án, vụ việc, Doanh thu – chi phí theo vụ việc |
| Kế hoạch, ngân sách | 5 |  | Kế hoạch, ngân sách, So sánh kế hoạch – thực hiện, So sánh ngân sách – thực hiện, Dự toán chi phí dự án, Lập ngân sách |
| Nhiều đơn vị, hợp nhất, giao dịch liên kết | 4 |  | Công ty mẹ – công ty con (hợp nhất), BCTC tổng hợp nhiều đơn vị, Giao dịch nội bộ giữa các đơn vị, Giao dịch liên kết (Phụ lục I NĐ 255/2026) |
| Thuế đặc thù (TTĐB, xuất khẩu, tài nguyên, nhà thầu) | 3 |  | Thuế tiêu thụ đặc biệt, thuế xuất khẩu, Thuế tài nguyên, Thuế nhà thầu nước ngoài |
| Chăm sóc khách hàng (CRM) | 15 |  | Tổng quan bán hàng, Khách tiềm năng, Cơ hội bán hàng, Phiếu yêu cầu / khiếu nại, Hồ sơ khách hàng 360°, Chỉ tiêu & dự báo doanh số, Chiến dịch email / SMS, Quy tắc chăm sóc tự động, Lịch chăm sóc khách hàng, Phân hạng khách hàng, Hiệu quả bán hàng, Người liên hệ, Quy trình bán hàng, Nhóm bán hàng, Khách hàng |
| Trợ lý AI, agent | 6 |  | Hỏi đáp số liệu, Nhận xét tình hình tài chính, AI trên máy của tôi, Agent tự động, Quản trị AI, Soát xét chứng từ bất thường |

## Ba gói chọn nhanh

Chọn gói là bật sẵn một bộ công tắc, sau đó sửa từng cái được.

| Công tắc | Kế toán + Kho | Thương mại | Nhà máy |
|---|---|---|---|
| Đơn hàng, báo giá |  | Bật | Bật |
| Bảng giá, khuyến mại, chiết khấu, hoa hồng |  | Bật | Bật |
| Hợp đồng mua bán |  | Bật | Bật |
| Dịch vụ sau bán |  | Bật |  |
| Kho nâng cao (vị trí, lô, serial, kiểm kê luân phiên, thu hồi, lắp ráp) |  | Bật | Bật |
| Tài sản, công cụ dụng cụ | Bật | Bật | Bật |
| Bảo trì thiết bị |  |  | Bật |
| Sản xuất, giá thành |  |  | Bật |
| Hoạch định vật tư, công đoạn |  |  | Bật |
| Kiểm tra chất lượng |  |  | Bật |
| Tiền lương |  |  |  |
| Dự án, xây dựng |  |  |  |
| Kế hoạch, ngân sách |  |  |  |
| Nhiều đơn vị, hợp nhất, giao dịch liên kết |  |  |  |
| Thuế đặc thù (TTĐB, xuất khẩu, tài nguyên, nhà thầu) |  |  |  |
| Chăm sóc khách hàng (CRM) |  | Bật |  |
| Trợ lý AI, agent |  |  |  |
| **Tổng số màn** | **227** | **280** | **285** |

Tiền lương, Dự án, Ngân sách, Nhiều đơn vị, Thuế đặc thù, Trợ lý AI không nằm sẵn trong gói nào: bật thêm khi cần.

## Quy tắc

1. Cài theo từng đơn vị, chỉ quản trị hệ thống được đổi, có ghi nhật ký.
2. Đơn vị đang có: bật hết, không đổi gì. Đơn vị mới: chọn gói lúc tạo.
3. Đã có số liệu thì không cho tắt, và nêu rõ số liệu nào (bảng dưới).
4. Tắt công tắc mà công tắc khác đang cần thì phải tắt công tắc kia trước.
5. Tắt thì ẩn ở: menu, ô tìm kiếm, trung tâm báo cáo, sơ đồ quy trình, Việc cần làm, các bước cuối kỳ, nút liên kết trên màn khác. Máy chủ cũng chặn, không chỉ ẩn trên web.
6. Phân hệ làm thêm sau này phải khai công tắc ngay từ đầu.

| Công tắc | Không cho tắt khi đã có |
|---|---|
| Đơn hàng, báo giá | đơn đặt hàng, đơn mua, báo giá, đề nghị mua, phiếu giao hàng |
| Bảng giá, khuyến mại, chiết khấu, hoa hồng | bảng giá, chương trình khuyến mại, chính sách hoa hồng, thoả thuận chiết khấu |
| Hợp đồng mua bán | hợp đồng mua, bán |
| Dịch vụ sau bán | phiếu dịch vụ, hợp đồng dịch vụ |
| Kho nâng cao (vị trí, lô, serial, kiểm kê luân phiên, thu hồi, lắp ráp) | vị trí kho, mặt hàng theo dõi lô hoặc serial, lệnh lắp ráp, hồ sơ thu hồi, kiểm kê luân phiên |
| Tài sản, công cụ dụng cụ | thẻ tài sản, công cụ dụng cụ |
| Bảo trì thiết bị | kế hoạch, lệnh bảo trì |
| Sản xuất, giá thành | lệnh sản xuất, lệnh gia công, định mức, kỳ tính giá thành |
| Hoạch định vật tư, công đoạn | lần chạy hoạch định, dự báo, trung tâm công việc, quy trình công nghệ |
| Kiểm tra chất lượng | kế hoạch kiểm, phiếu kiểm |
| Tiền lương | bảng lương, chi phí nhân sự từ HRM |
| Dự án, xây dựng | dự toán, hợp đồng xây dựng |
| Kế hoạch, ngân sách | ngân sách |
| Nhiều đơn vị, hợp nhất, giao dịch liên kết | quan hệ mẹ con, liên kết nội bộ, hồ sơ giao dịch liên kết |
| Thuế đặc thù (TTĐB, xuất khẩu, tài nguyên, nhà thầu) | dòng hàng có thuế TTĐB, xuất khẩu; tờ khai tài nguyên, nhà thầu |
| Chăm sóc khách hàng (CRM) | khách tiềm năng, cơ hội, hoạt động, phiếu yêu cầu |
| Trợ lý AI, agent | không chặn: tắt lúc nào cũng được, agent đang bật sẽ dừng |

## Chỗ các phân hệ dính nhau

- Định mức, lệnh sản xuất, giá thành dùng chung số liệu nên gộp một công tắc.
- Hoạch định vật tư lấy cả đơn hàng và lệnh sản xuất. Tắt Đơn hàng thì chỉ còn tính theo dự báo, tồn tối thiểu và lệnh sản xuất.
- Chi phí, giá thành theo đơn hàng chỉ có số liệu khi bật Đơn hàng.
- Giá bán trên hoá đơn vẫn nhập tay được khi tắt Bảng giá.
- Vụ việc, mã thống kê, khoản mục phí thuộc lõi kế toán nên vẫn dùng được khi tắt Dự án.
- Cơ hội CRM lập được báo giá: tắt Đơn hàng thì ẩn nút này.
- Lô, hạn dùng, serial khai trên mặt hàng: tắt Kho nâng cao thì ẩn các ô khai này.
