# TODO

- [x] Hoàn thiện trang đăng nhập với logo Cánh Buồm Đỏ, phối cảnh nhà máy chuyển động, cụm chọn phân khu dưới form trên desktop và mục Quên mật khẩu.
- [x] Xử lý [9 phát hiện về luồng dữ liệu LD01–LD09](docs/REVIEW_LUONG_DU_LIEU_20261216.md).
- [x] Chạy thông quy trình chính (docs/CHAY_THONG_QUY_TRINH_20261218.md, t360–t363): số liệu khớp; đã sửa M1, B1 (303), M2 (304), S1 (nhắc ở Việc cần làm).
- [x] Chạy thông tiền lương (t364): đã sửa L1 (trừ tạm ứng theo từng nhân viên).
- [x] Chạy thông tiền (t365): không có phát hiện.
- [x] Chạy thông kho (t366): không có phát hiện.
- [x] Chạy thông tài sản (t367): không có phát hiện.
- [x] Chạy thông ngoại tệ (t368): không có phát hiện.
- [x] Chạy thông cuối năm (t369): không có phát hiện. Đợt chạy thông quy trình cần thiết đã xong (t360–t369).
- [x] Chạy thông khởi tạo số dư đầu kỳ (t370): không có phát hiện.
- [x] Chạy thông công nợ (t371): không có phát hiện.
- [x] Chạy thông nhập khẩu đủ chi phí (t372): không có phát hiện.
- [x] Chạy thông vay ngân hàng (t373): không có phát hiện.
- [x] Chạy thông phân phối lợi nhuận (t377): sửa D1 — TK 332, B03 [36] (306).
- [ ] Chạy thông tiếp quy trình chung khác (đã: thuế GTGT nhiều kỳ t376, phân phối lợi nhuận t377).
- [ ] Hỏi người dùng (G1, docs/CHAY_THONG_QUY_TRINH_20261218.md): mốc tính tiền chậm nộp ước tính khi khai bổ sung giảm số GTGT được khấu trừ đã chuyển kỳ sau.
- [ ] Soát hoá đơn đã nhập từ XML trước bản 256 có đơn vị tính khác đơn vị kho (số lượng nhập kho có thể sai) — kiểm 16/12: dữ liệu máy thử không có hoá đơn nào nhập từ XML; chỉ cần soát ở máy chủ đã dùng thật.

## Sau UAT giao diện (20/12/2026 — [docs/UAT_UIUX_20261220.md](docs/UAT_UIUX_20261220.md), chờ người dùng chọn)

- [x] Đ1 Web chính trên điện thoại: menu tự ẩn dưới 760 px, hoặc ứng dụng di động "Duyệt" riêng (Việc cần làm, Phê duyệt, Tổng quan).
- [x] Đ2 Ô chọn tháng kiểu Việt dùng chung thay `input type=month` (6 màn); sửa kèm ui/erp-088, 136, 210, 304, 343, 361.
- [x] Đ3 Thanh công cụ 1366 px xuống 2 dòng: gộp nút ít dùng vào "⋯" hoặc tự thu gọn menu trái dưới 1440 px.
- [x] Đ4 Chữ 10–11 px ở thanh phân hệ, chú thích menu: nâng 12 px hoặc tuỳ chọn cỡ chữ lớn.
- [x] Đ5 Nhãn cho ô nhập trong bảng sửa trực tiếp; vùng cuộn nhận phím Tab (9 chỗ).
- [x] Đ6 Điều hành xưởng: 11 thẻ gộp thành 3 nhóm.

## App điện thoại ERP (20/12/2026 — mobile/, mobile/README.md)

- [ ] Người dùng cung cấp: dự án Firebase riêng của ERP (app Android + iOS `vn.canhbuomdo.erp`, khoá APNs), khoá tài khoản dịch vụ đặt trên máy chủ (`Push__FcmServiceAccountFile`).
- [ ] Khoá ký Android (`android/key.properties`, giữ ngoài repo) → dựng `appbundle` nộp CH Play; tài khoản Apple Developer + dịch vụ dựng Mac (codemagic.yaml) → TestFlight. Phát hành App Store: `aps-environment` = production.
- [x] Máy chủ đang chạy: khi phát hành bản có Web ESS, thêm khối `location /ess/` vào nginx một lần (deploy/README.md mục 4 › Web ESS) — đã làm khi phát hành 8f6b4344 (20/12/2026).
- [ ] Logo vuông 1024 px rồi chạy `tool/make_icons.py` (logo hiện 128 px).
- [ ] Thử trên máy thật Android / iPhone: chụp ảnh, vân tay / Face ID, nhận + bấm thông báo đẩy (chưa thử được — chưa có Firebase, máy Windows).
- [ ] Chức năng đợt sau của app: chỉ làm khi người dùng chọn (đợt 1 = duyệt, tổng quan / việc cần làm, đề nghị + chụp chứng từ, tra cứu).

## Hành trình đơn hàng (21/12/2026 — màn sales/order-journey, chỉ làm thêm khi người dùng chọn)

- [x] Hành trình cho đơn mua hàng (21/12, purchase/order-journey).
- [x] Hành trình đơn trên app điện thoại (21/12, thẻ ở chi tiết đơn + màn /journey/:id).

## Sau rà soát toàn hệ thống (20/12/2026 — [docs/RA_SOAT_20261220.md](docs/RA_SOAT_20261220.md))

- [x] Máy chủ đang chạy: thêm header bảo vệ vào nginx bằng tay một lần (deploy/README.md mục 4) sau khi cập nhật bản có R4. (Xong khi phát hành 3828e931 lên erp.canhbuomdo.com, 20/12/2026.)
- [x] (Xong 21/12/2026 — kèm 6 chỗ tìm thêm khi chạy thử một kết nối, xem TASK_LOG.md.) Bỏ nốt chỗ giữ hai kết nối CSDL: `FinancialEndpoints.BuildFinancial` gọi từ báo cáo hợp nhất / thuế TNDN, `MgmtReportEndpoints` từ mẫu, `ImportHistoryEndpoints` hoàn tác, `EInvoiceMonitorEndpoints` làm mới hoá đơn chờ, `PeriodEndService` từ khoá sổ / kiểm tra báo cáo, `AssistantEndpoints.ChatAsync` và `AiCliEndpoints` (giữ kết nối trong lúc chờ AI trả lời). Kiểm bằng `Maximum Pool Size=1`.
- [ ] Cảnh báo khi mua mặt hàng kho mà sửa tài khoản dòng thành 211 / 213 (thẻ kho có hàng, sổ cái không ở 15x). Tra cách làm chuẩn rồi đề xuất.
- [ ] Kịch bản t008, t014 (giá thành), t015 viết theo dữ liệu cũ của đơn vị 01: chuyển sang đơn vị thử riêng.

## Nhà máy thông minh: còn thiếu (20/12/2026 — người dùng: khi nào cần thì làm)

Không tự làm khi chưa được giao. Trước khi làm mục nào thì tra quy định, cách các hệ thống lớn đang làm rồi đề xuất.

- [ ] Nối thử một chuyền, một hoặc hai máy thật 2–4 tuần (mới thử máy giả); số máy đếm khớp số công nhân báo rồi mới làm các mục dựa trên số liệu máy.
- [ ] Chất lượng: danh mục thiết bị đo, lịch hiệu chuẩn, chặn / nhắc khi thiết bị quá hạn.
- [ ] MES: hướng dẫn công việc, bản vẽ đúng phiên bản hiện tại trạm (hiện mới đính kèm vào định mức).
- [ ] Bảo trì theo tình trạng máy: nhiệt, rung, dòng điện (hiện nhắc theo lịch, giờ chạy, số lần dùng).
- [ ] Năng lượng (phân hệ mới): điện, nước, hơi, khí nén theo máy, theo sản phẩm, đưa vào giá thành. Chưa tra được ngưỡng cơ sở trọng điểm (Luật 77/2025/QH15, Thông tư 64/2026/TT-BCT) và danh mục kiểm kê khí nhà kính.
- [ ] An toàn, môi trường (EHS): sự cố, giấy phép làm việc, chất thải — khi khách hàng hoặc chứng nhận đòi hỏi.
- [ ] Chỉ khi có nhu cầu rõ: PLM (tự thiết kế nhiều mẫu), quản lý vận tải (có đội xe), cổng nhà cung cấp, nối SCADA mua của hãng, dự đoán hỏng máy, bản sao số.

## Nhà máy lớn (người dùng 16/12: lõi ERP trước; MES, WMS, DMS để sau)
- [x] WMS đợt 1 (duyệt 18/12, migration 307): khu, thứ tự đi, ô cố định, nhãn, máy cầm tay /#/kho, nhận theo đơn mua, cất có gợi ý, việc kho ở văn phòng — [đề xuất](docs/DE_XUAT_WMS.md) mục Kết quả đợt 1.
- [x] WMS đợt 2 (migration 308): soạn hàng (đơn bán, lệnh điều chuyển, lệnh sản xuất, gọi vật tư), gom đợt, đóng gói, giao hàng → chứng từ xuất theo số thực soạn, cấp vật tư ra chuyền — [đề xuất](docs/DE_XUAT_WMS.md) mục Kết quả đợt 2.
- [x] WMS đợt 3 (migration 309): bổ sung ô soạn theo tối thiểu / tối đa và khi soạn báo thiếu, đếm trên máy cầm tay, năng suất, bảng điều hành kho — [đề xuất](docs/DE_XUAT_WMS.md) mục Kết quả đợt 3.
- [ ] WMS còn lại (chỉ làm khi đơn vị cần): pallet / thùng có mã riêng; dòng chưa xếp vị trí đếm trên máy. Còn ở đợt 1 (khác đề xuất): người có quyền đồng ý nhận vượt tại máy; lựa chọn lập phiếu nhập thay hoá đơn mua; chuyển hàng phải kiểm sang khu chờ kiểm; ghi riêng mã gõ tay. Còn ở đợt 2: tồn theo vị trí theo lô; cân nặng thùng; gom tuyến xe tự động; trạm xưởng xem vật tư đã đến.
- [x] DMS đợt 1 (duyệt 18/12, migration 310): khu vực, điểm bán, tuyến / lịch ghé, điện thoại /#/ban (vào / ra điểm theo vị trí, ảnh, hàng trên kệ, đặt hàng, thu tiền, đề xuất điểm mới / đổi vị trí), duyệt, lần ghé, tiền thu chờ nộp — [đề xuất](docs/DE_XUAT_DMS.md) mục Kết quả đợt 1.
- [x] DMS đợt 2 phần giám sát (migration 311): bản đồ trong ngày, ghé cùng chấm điểm, chỉ số theo nhân viên / tuyến / khu vực / ngày, chỉ tiêu tháng (điểm có mua, hàng trọng điểm, doanh số theo chỉ tiêu CRM), khảo sát, đề nghị trả hàng tại điểm — [đề xuất](docs/DE_XUAT_DMS.md) mục Kết quả đợt 2.
- [x] DMS đợt 2 phần sau (migration 312): chương trình trưng bày (thưởng trừ vào hoá đơn kế tiếp / tặng hàng), khuyến mại / bảng giá theo kênh, khu vực, loại điểm bán, ngân sách, số thông báo, mặt hàng không khuyến mại — [đề xuất](docs/DE_XUAT_DMS.md) mục Kết quả đợt 2 (312).
- [ ] DMS còn lại: chi thưởng trưng bày bằng tiền; trả hỗ trợ nhà phân phối bằng tiền / nhận hoá đơn dịch vụ của nhà phân phối (chờ kế toán xác nhận); tồn nhà phân phối theo lô.
- [x] DMS đợt 3 phần bán trên xe (migration 313): xe = kho riêng giao nhân viên, xuất lên xe (CK), bán tại điểm trên điện thoại (đơn + hoá đơn bán, hoá đơn điện tử theo ký hiệu của xe), quyết toán cuối ngày (trả về kho, chênh lệch → biên bản kiểm kê nháp) — [đề xuất](docs/DE_XUAT_DMS.md) mục Kết quả đợt 3.
- [x] DMS đợt 3 phần nhà phân phối (migration 314): nhà phân phối, đơn điểm bán chuyển nhà phân phối giao (cổng nhà phân phối, quyền dms.npp), nhận hàng, tồn nhà phân phối (số lượng), kiểm kê, gợi ý đặt hàng → đơn bán nháp, quyết toán hỗ trợ trừ hoá đơn kế tiếp — [đề xuất](docs/DE_XUAT_DMS.md) mục Kết quả đợt 3 (314).
- [x] Bật, tắt phân hệ theo đơn vị (262).
- [x] Đánh dấu chức năng thuộc Kế toán / DMS / WMS / MES, chọn phân hệ để lọc menu (319).
- [x] (20/12) Màn Biểu đồ kiểm soát (inventory/spc) chưa khai vào nhóm Kiểm tra chất lượng ở Domain/AppModules.cs: tắt nhóm này màn vẫn hiện.
- [x] Kỹ thuật sản phẩm đợt 1: quản lý định mức (263), theo [đề xuất](docs/DE_XUAT_KY_THUAT_SAN_PHAM.md).
- [x] Đợt 2: vật tư thay thế, hao hụt cố định mỗi lệnh (265).
- [x] Đợt 3: phụ phẩm, phế liệu thu hồi; vật tư vượt mức bình thường (kế toán xác nhận) (266).
- [x] Nhân công, chi phí sản xuất chung vượt mức bình thường (273).
- [x] Hoạch định vật tư tính phụ phẩm thu hồi là nguồn, lấy ngày theo lịch đã xếp (17/12).
- [x] Định mức thực tế nộp hải quan: tuỳ chọn bật theo đơn vị (264).
- [x] Quyết toán hải quan mẫu 25, 26 (nhập - xuất - tồn vật tư nhập khẩu, sản phẩm) theo loại hình sản xuất xuất khẩu / gia công; mã loại hình trên chứng từ (290).
- [ ] Quyết toán hải quan còn: doanh nghiệp chế xuất (báo cáo cả hàng mua trong nước, kho bảo thuế); gửi dữ liệu theo mẫu 30 thay báo cáo năm; tách hàng đi đường và hàng đã xuất chưa có tờ khai trong chỉ tiêu; số tờ khai trên chứng từ sổ hàng của khách (gia công); tỷ lệ phần nhập khẩu theo sản phẩm đã xuất khẩu.
- [x] Kế hoạch sản xuất tổng thể theo tuần, tháng: [đề xuất](docs/DE_XUAT_KE_HOACH_SAN_XUAT.md) đợt 1 (267).
- [x] Đợt 2: giữ ổn định kế hoạch, nhắc điều chỉnh đơn mua, lệnh, truy nhu cầu (268).
- [x] Đợt 3: xếp lịch theo giờ máy còn trống, bảng lịch kéo thả (269).
- [x] Xếp theo giờ, ca: chia lịch ngày vào ca của trung tâm, bảng giờ, ca, trạm theo giờ dự kiến (289).
- [x] Giờ, ca tự xếp lại khi trạm báo xong sớm / trễ, việc đang chạy giữ máy, chạy quá giờ (291).
- [x] Làm thêm giờ ngoài ca: khung theo trung tâm × ngày, cộng năng lực, cảnh báo giới hạn BLLĐ (292).
- [x] Kéo thả trên bảng giờ, ca: ghim công đoạn, chế độ chèn, sang trung tâm làm thay (293).
- [x] Làm thêm giờ: số máy làm thêm riêng (năng lực, lịch ngày, bảng giờ, ca chỉ xếp Máy 1…N), nhắc vượt giới hạn trong 31 ngày tới ở Việc cần làm (298).
- [x] Bảng giờ, ca: cách thả chèn / chỉ giờ trống / cho chồng (299).
- [x] Bảng giờ, ca: ghim cả chuỗi công đoạn (kéo cả công đoạn sau, bỏ ghim cả chuỗi — không đổi CSDL).
- [x] Nhiều nhà máy (270), theo [đề xuất](docs/DE_XUAT_NHIEU_NHA_MAY_NHAN_GIA_CONG.md) đợt 1, duyệt 17/12.
- [x] Đợt 2: nhận gia công cho khách (271, tuỳ chọn).
- [x] Vật tư khách giao (đơn có mã loại hình E21 / E23) vào bảng định mức nộp hải quan (18/12, không đổi CSDL).
- [ ] Nhận gia công, chưa làm: sản phẩm hỏng làm lại chờ đợt 3; quyết toán gia công (mẫu 25) chưa tính vật tư đơn vị tự cung ứng nhập khẩu cho đơn gia công.
- [x] Đợt 3: chất lượng trong sản xuất (272).
- [x] Kiểm theo lô lấy mẫu AQL (281).
- [x] Hạ cấp hàng không đạt sang mã khác; bồi thường hàng hỏng trong kho và sản phẩm hỏng trong sản xuất (282).
- [x] Biểu đồ kiểm soát Shewhart: I-MR, X̄-R, X̄-s, p; 8 phép kiểm; Cp / Cpk / Pp / Ppk; chốt giới hạn (283).
- [ ] Chất lượng, chưa làm: lấy mẫu hai lần, nhiều lần, AQL theo số khuyết tật trên 100 đơn vị (trên 10), ISO 2859-1:2026 lấy mẫu bỏ lô; hạ cấp mã theo dõi serial (đang chặn, lập lệnh lắp ráp tay).
- [x] Điểm bất thường SPC: cảnh báo khi lưu kết quả, ghi nguyên nhân 6M, hành động, gắn phiếu không phù hợp (284).
- [x] Đo kiểm tại trạm xưởng: sản phẩm đầu, định kỳ, khi kết thúc; chặn kết thúc lượt; vào biểu đồ, điểm bất thường (285).
- [x] Biểu đồ kiểm soát số khuyết tật c / u: ghi số khuyết tật theo loại trên phiếu kiểm (294).
- [x] Biểu đồ p tỷ lệ hỏng từ báo cáo công đoạn: trung tâm × ngày, chốt theo trung tâm / sản phẩm, điểm bất thường khi báo cáo (295).
- [ ] SPC, chưa làm (chung): xét lại phiếu đã lưu khi chốt bộ giới hạn mới; giá trị chuẩn cho trước (giới hạn nhập tay); đối chiếu nguyên văn TCVN 9945-2 (các phép kiểm, số nhóm con khuyến nghị).
- [x] Đợt 4: nhân công, chi phí chung cố định trên mức bình thường (273).
- [x] Công suất bình thường theo phân xưởng (vụ việc + trung tâm), từng tháng (gợi ý theo lịch trung tâm); TK 623 cố định vượt mức (286).
- [x] Phân xưởng tập hợp chi phí chung: trung tâm gắn vụ việc, chia chi phí phân xưởng theo giờ tại phân xưởng (287).
- [ ] Chi phí vượt mức, chưa làm: nhật trình máy thi công để gợi ý 623 vượt mức; phân bổ chi phí phân xưởng khi tính giá thành giản đơn (hiện chỉ cách theo vụ việc).
- [x] Nhiều nhà máy: nguồn hàng khác cho đơn bán thiếu ở kho xuất, lập lệnh điều chuyển; phiếu 03/XKNB của lệnh điều chuyển điền sẵn lệnh điều động, kho nhà máy nhận (288).
- [x] Đơn bán lấy hàng từ kho khác: đổi kho xuất / chia một dòng ra nhiều kho từ hộp Nguồn khác, gợi ý chia (18/12, không đổi CSDL).
- [ ] Còn có thể: chia dòng theo ngày giao (lịch giao nhiều đợt); tự chia khi lưu đơn bán (hiện người dùng bấm).

### Theo ngành nghề — làm sau, khi có nhà máy cụ thể (người dùng 18/12: ưu tiên nghiệp vụ chung)
- [x] Thời gian chuẩn bị phụ thuộc thứ tự: nhóm chuẩn bị, ma trận đổi khuôn / màu / cỡ, bảng giờ, ca dùng theo việc chạy trước (301, 18/12).
- [x] Tự gom việc cùng nhóm chuẩn bị trong ngày, bật theo trung tâm (302, 18/12).
- [x] Lịch ngày, tải năng lực dùng giờ chuẩn bị theo bảng giờ, ca (18/12, không đổi CSDL).
- [ ] Còn có thể: gom kéo việc từ ngày sau (cần kiểm vật tư, hạn giao); chi phí đổi chuẩn bị; giới hạn độ dài một đợt cùng nhóm; gợi ý giờ máy lần báo đầu theo giờ chuẩn bị của ma trận.
- [x] Đo tại trạm theo số sản phẩm (mỗi N cái, theo bộ đếm máy) và sau thay dao ngoài khuôn (300, 18/12).
- [x] Đọc thước đo điện tử ở trạm: kiểu bàn phím USB, cổng COM qua Web Serial (18/12, không đổi CSDL).
- [ ] Còn có thể: thước điện tử ở màn kiểm tra chất lượng văn phòng (phiếu kiểm nhập hàng, kiểm công đoạn) — cùng `web/src/xuong/gauge.ts`; thước Bluetooth.
- [x] MES đợt 1: màn hình tại trạm, dừng máy, andon, ca, OEE (274), theo [đề xuất](docs/DE_XUAT_MES.md) duyệt 17/12.
- [x] MES đợt 1, việc còn lại: đã xong hoặc đã đối chiếu không làm (280) — sửa giờ: đúng cách các hệ thống làm; chia giờ đều: không hệ thống nào có; TV so ca: có chỉ tiêu ca; lệnh bảo trì từ lần dừng: người dùng bấm; quét thẻ bằng camera: có.
- [x] MES đợt 2: sản lượng công nhân sang HRM, khuôn, chỉ số máy tự động, truy xuất tại máy (275, 276).
- [ ] MES đợt 2, còn: kéo hơn 1.000 công nhân từ HRM (cần HRM phân trang API danh sách nhân viên). Tổ trưởng duyệt tại trạm: xong (296, 18/12).
- [x] MES đợt 3: kết nối máy qua bộ thu số liệu, Modbus TCP, MQTT (277).
- [x] Kết nối máy theo thực tế: OPC UA (278), số cộng dồn, chế độ bộ đếm, mất tín hiệu, cách ly, giữ số liệu, lệnh bảo trì từ lần dừng, chỉ tiêu ca (279).
- [ ] Kết nối máy, còn: thử với máy, PLC thật ở một chuyền (mới thử máy giả Modbus, máy chủ MQTT giả, máy chủ OPC UA asyncua). OPC UA đăng nhập bằng chứng thư người dùng: xong (297); còn có thể: tự gia hạn chứng thư người dùng bộ thu tự tạo (nay xoá tệp để tạo mới), nhắc khi chứng thư sắp hết hạn.

## Agent tự động (người dùng 16/12: làm 5 agent)
- [x] Khung agent + agent 1 Lấy hoá đơn từ hộp thư (252). Còn: thử với Gmail, Microsoft 365 thật (cần tài khoản của người dùng); công cụ lấy hoá đơn từ cổng cơ quan thuế do người dùng bấm chạy.
- [x] Agent 2 Kiểm tra, hạch toán hoá đơn mua (253). Còn có thể: kiểm chứng thư số còn hiệu lực / thu hồi (cần danh sách tổ chức chứng thực), tự nhận hoá đơn cho hàng về trước.
- [x] Agent 3 Đối chiếu ngân hàng. Còn có thể: nhận sao kê từ hộp thư, từ kết nối ngân hàng.
- [x] Agent 4 Thu hồi công nợ (254). Còn có thể: nhắc qua tin nhắn, gợi ý chính sách chiết khấu thanh toán.
- [x] Agent 5 Soát sổ, khoá kỳ. Còn có thể: đề xuất bút toán trích trước chi phí, gửi tóm tắt cho kế toán trưởng qua email.
- [x] Agent 6 Thuế (255). Còn có thể: soát quyết toán TNCN, TNDN năm, tờ khai thuế nhà thầu, TTĐB, tài nguyên (hiện chỉ nhắc hạn); tải kết quả nộp tờ khai, nộp tiền từ cổng cơ quan thuế.
- [x] Agent 7 Dòng tiền. Còn có thể: lập sẵn lệnh trả tiền từ việc chờ, báo tiền nhàn rỗi, dự báo riêng từng tài khoản ngân hàng.
- [x] Agent 8 Tồn kho, đặt hàng. Tồn tối thiểu theo từng kho: xong (257). Kho nhận trên đơn mua: xong (258). Kho xuất trên đơn bán, khả năng đáp ứng theo từng kho: xong. Còn có thể: ô kho trên dự báo (hiện chỉ tính khi hoạch định mọi kho); hoạch định riêng một kho đề xuất chuyển từ kho khác (phải là tuỳ chọn khai theo mặt hàng, không mặc định), so lô sắp hết hạn với tốc độ bán. ~~Gửi đơn mua cho nhà cung cấp qua thư~~ (xong 16/12 — 259, cả đơn đặt hàng, báo giá; còn có thể: tự gửi khi duyệt xong). ~~Gửi yêu cầu báo giá cho nhiều NCC từ đề nghị mua~~ (xong 16/12 — 260; còn có thể: nhập giá từ Excel nhà cung cấp gửi lại, trang để nhà cung cấp tự nhập giá, tự gửi thư nhắc, thư báo không được chọn).
- [ ] Sau 1–2 tháng chạy mức lập nháp: xem tỷ lệ giữ nguyên ở thẻ agent (đã có số đo, 261) rồi mới khuyên bật mức tự ghi sổ.


## Còn lại sau ngày 16/12/2026 (migration 242–251)
Bốn việc chờ quyết định (xong 16/12) và phần còn lại của chúng:
- [x] Thuế GTGT đầu vào dùng chung khi kỳ không có doanh thu (249): kế toán ghi tỷ lệ + căn cứ, chưa ghi thì không lập được tờ khai. Còn: nhắc điều chỉnh trong 3 năm với TSCĐ giai đoạn đầu tư; hỏi cơ quan thuế cho kỳ không doanh thu ngoài giai đoạn đầu tư (không tìm thấy công văn).
- [x] Phiếu nhập thành phẩm lập khi báo hoàn thành (250): theo quy trình duyệt phiếu nhập kho của đơn vị; không có quy trình thì ghi sổ ngay.
- [x] Thứ tự thanh toán tiền thuế: nộp từ 01/07/2026 chưa ghi kỳ thì để riêng, không tự trừ (Luật 108/2025, TT 89/2026). Còn có thể: ghi mã khoản phải nộp (ID) trên chứng từ nộp thuế.
- [x] Nhập hoá đơn mua, phiếu nhập kho từ Excel có mã hàng chưa khai (251): danh sách Chờ mã hàng.
- [x] Đơn vị có quy trình duyệt phiếu nhập kho mà tắt "nhập kho khi báo hoàn thành": phiếu do bước tính giá thành lập được tự duyệt, có dấu vết (xong 16/12).

Chờ tài liệu / mẫu thật:
- [ ] Đọc ảnh phiếu (247): thử với phiếu giấy chụp thật, chữ viết tay thật (mới thử phiếu vẽ bằng máy); chỉnh bộ đọc theo mẫu người dùng gửi.
- [ ] Mẫu 01-VT theo TT 99/2025: đối chiếu bản gốc phụ lục. lược đồ XML tờ khai 01/GTGT mẫu TT 89/2026; toàn văn NĐ 252/2026 (hạn nộp thuế nhà thầu).
- [ ] Phân bổ lại thuế GTGT đầu vào theo doanh thu cả năm: các nguồn mâu thuẫn, chưa làm.

Khi cài máy chủ thật:
- [ ] Cài Tesseract + gói tiếng Việt (`tesseract-ocr`, `tesseract-ocr-vie`), không thì cách đọc "Tại máy chủ" không dùng được.

Còn có thể (248, AI qua CLI):
- [ ] Chương trình trên máy tự chạy khi mở Windows, biểu tượng ở khay; bản cho macOS / Linux; GitHub Copilot CLI (chưa có máy để thử).
- [ ] Chữ chạy dần khi trả lời (hiện đợi xong mới hiện). ~~Dừng hẳn lệnh trên máy khi người dùng bấm Dừng~~ (xong 16/12, chương trình bản 1.1).
- [ ] Đọc ảnh phiếu: gợi ý ghép phiếu nhập với đơn mua; nhiều phiếu trong một tệp.

## Đợt Hệ thống / AI (tham khảo HRM, người dùng 13/12)
- Người dùng chọn làm trước: **A1 phiên đăng nhập (xong 181)**, **A2 xác thực 2 lớp (xong 182)**, **B1 + B2 quản trị AI (xong 183 — nhà cung cấp theo đơn vị, hạn mức, nhật ký)**, **A3 chính sách mật khẩu (xong 184)**, **B4 bảo vệ dữ liệu AI (xong 185 — che 6 loại, từ khoá chặn, quyền từng công cụ)**, **B3 cấu hình trợ lý + kho kiến thức (xong 186)**, **B5 trả lời dạng luồng + nút Dừng (xong 187)**.
- **A4** (người dùng 13/12: làm cả SSO OIDC + LDAP/AD + giới hạn IP; SSO / LDAP chỉ khớp tài khoản có sẵn; SSO tin 2 lớp của nhà cung cấp, LDAP theo 2 lớp ERP;
  IP chung + theo vai trò): **giới hạn IP xong (188)**, **LDAP / AD xong (189)**, **SSO OpenID Connect xong (190)** — A4 xong.
  SSO còn có thể: ~~tuỳ chọn chỉ cho đăng nhập SSO~~ (xong 14/12 — 214), ~~đăng xuất cả phía nhà cung cấp (end_session)~~ (xong 14/12 — 214; còn có thể: front-channel / back-channel logout từ nhà cung cấp), ~~SAML 2.0~~ (xong 14/12 — 217; còn có thể: assertion mã hoá, Single Logout SAML, ký AuthnRequest).
  ~~Passkey / WebAuthn~~ (xong 14/12 — 216; còn có thể: passkey làm lớp 2 sau mật khẩu, tự động gợi ý passkey trong ô tên đăng nhập (conditional mediation), danh sách AAGUID → tên hãng thiết bị, bắt buộc passkey theo vai trò).
  LDAP còn có thể: ~~StartTLS~~ + CA nội bộ (xong 14/12 — 215), nhiều máy chủ dự phòng, ~~khớp nhóm AD → vai trò~~ (xong 14/12 — 215; còn có thể: nhóm lồng nhau qua LDAP_MATCHING_RULE_IN_CHAIN, gán đơn vị theo nhóm), đồng bộ theo lịch.
  Giới hạn IP còn có thể: dải riêng theo từng người dùng, giới hạn theo đơn vị, chỉ cảnh báo thay vì chặn, nhận IP qua nhiều tầng proxy (Cloudflare / cân bằng tải — cần KnownNetworks).
- B5 còn có thể: luồng cho nhận xét tài chính; ước số token viết dở khi dừng (Claude chỉ báo ở cuối lượt — hiện ghi 0, chuẩn OpenAI cả token đọc cũng ghi 0);
  dừng giữa lúc chạy công cụ hiện chờ công cụ đọc CSDL xong mới dừng (công cụ chưa nhận CancellationToken).
- ~~**Phần Agent**~~ (xong 14/12 — 218: đề xuất lập chứng từ nháp PT/PC/BC/BN/PK, duyệt từng đề xuất, quyền ai.agent theo vai trò, cấu hình theo đơn vị). 219 thêm: sửa chứng từ nháp, hoá đơn bán / mua HD / MH, thêm đối tượng / mặt hàng, chứng từ ngoại tệ. 220: lịch hỏi trợ lý (tự chạy theo lịch, chỉ đề xuất). 221: TL / TM theo hoá đơn gốc, sửa hoá đơn nháp, đơn hàng / báo giá nháp. 222: nút đề xuất chờ duyệt + thư kết quả lịch hỏi. 223: phiếu nhập / xuất kho, sửa đơn hàng nháp, nhắc đề xuất chờ ở thanh trên cùng. Không còn việc Agent nào đang chờ trong TODO.
- ~~Chống quét dữ liệu (bot AI, kéo hàng loạt)~~ (xong 15/12 — 236, migration 234). Còn có thể: ~~ngưỡng riêng theo vai trò~~ (xong 15/12 — 239, migration 237); bộ đếm dùng chung khi chạy nhiều máy chủ API (Redis); thử thách CAPTCHA sau nhiều lần bị chặn; ~~bản ghi mồi (honeytoken) phát hiện dò~~ (xong 15/12 — 239); dấu người xuất cho CSV (không làm được mà không hỏng tệp khi nhập lại — chỉ tính hạn mức). Hạn mức số tệp + dấu người xuất cho các điểm xuất Excel / PDF riêng đã xong 15/12 — 237, migration 235.
- CRM đợt 1 (xong 14/12 — 224 người liên hệ, 225 khách tiềm năng, 226 quy trình / giai đoạn, 227 quyền theo người phụ trách / nhóm). Đợt 2 (xong 14/12): ~~phiếu yêu cầu / khiếu nại (SLA)~~ (228), ~~dòng thời gian 360° của khách~~ (229 hồ sơ 360°), ~~nhắc chăm sóc tự động theo quy tắc~~ (230, migration 229); đợt 3: ~~chiến dịch email / SMS + đồng ý nhận tin~~ (xong 14/12 — 232, migration 231; còn: Zalo, nhận từ chối qua tin nhắn đến, Danh sách không quảng cáo quốc gia; theo dõi nghị định thay thế NĐ 91/2020 → sửa tham số), ~~chỉ tiêu / dự báo doanh số~~ (xong 14/12 — 231, migration 230), ~~trợ lý AI cho CRM~~ (xong 14/12 — 233: 5 công cụ tra cứu theo phạm vi; ~~đề xuất tạo việc chăm sóc / phiếu yêu cầu chờ duyệt~~ xong 15/12 — 234, migration 232; ~~đề xuất chuyển giai đoạn cơ hội, cập nhật / trả lời phiếu, tạo khách tiềm năng~~ xong 15/12 — 235, migration 233; ~~gắn người liên hệ theo tên, chuyển khách tiềm năng thành khách hàng / cơ hội~~ xong 15/12 — 238, migration 236; còn có thể: tạo người liên hệ mới từ trợ lý, gộp khách trùng; điện thoại / email / MST bị che hiện phải nhập trên màn hình).
- B3 còn có thể: áp hướng dẫn / tài liệu cho nhận xét tài chính; đọc PDF ảnh quét bằng OCR sẵn có; .doc / .xlsx; tìm theo nghĩa (vector) khi kho lớn;
  phiên bản tài liệu / ngày hiệu lực; phân quyền tài liệu theo vai trò.
- B4 còn có thể: che tên nhân viên trong số liệu lương (hiện theo danh mục đối tượng), cấu hình từ khoá theo đơn vị, nhận diện thêm mẫu (số hộ chiếu, biển số).
- C1 nhật ký thay đổi (191) còn có thể: ~~khôi phục giá trị cũ từ nhật ký~~ (xong 14/12 — danh mục theo đơn vị; còn có thể: khôi phục bản ghi đã xoá, dòng con bảng giá / đơn vị tính); xuất Excel; ghi cả bảng nghiệp vụ khác (lệnh sản xuất, hợp đồng…) bằng migration gắn
  `trg_change_log`; phân vùng / lưu trữ lạnh khi bảng lớn; lịch sử thay đổi trên màn cấu hình hệ thống từng mục.
- C2 nhật ký lỗi (192) còn có thể: nút "Gửi ngay" thư báo lỗi; báo qua kênh chat (D2 / D4 webhook); bản đồ nguồn (source map) để stack web bản build trỏ đúng tệp .tsx;
  ghi thời gian xử lý chậm (cảnh báo hiệu năng); tự đóng nhóm Bỏ qua lâu không lặp; quyền riêng "xem nhật ký lỗi" tách khỏi sys.admin.
- C3 vận hành (193) còn có thể: ~~bật / tắt / đổi chu kỳ tác vụ nền trên màn hình~~ (xong 14/12 — 213: tạm dừng / chu kỳ riêng; bật tác vụ tắt trong cấu hình vẫn ở erp.env); đo ổ đĩa của máy chủ CSDL khác máy (agent / pg_stat); báo qua chat (D4);
  chỉ số hiệu năng (thời gian phản hồi, kết nối CSDL, hàng đợi); thời hạn giữ bản sao lưu theo tầng (ngày / tuần / tháng); khôi phục thử cả tệp trên kho S3.
- C4 lịch sử nhập (194) còn có thể: ghi cả nhập lương / nhân viên từ Excel (hiện chỉ đọc, chưa ghi lịch sử), nhập kho kiến thức AI; hoàn tác nhập danh mục (cần dấu trạng thái
  từng bản ghi + kiểm tra đã dùng); mở chứng từ từ danh sách chứng từ tạo ra; thống kê lỗi nhập hay gặp theo cột; giữ tệp theo loại nhập.
- Module Báo cáo (195) đợt 1 xong (trung tâm + quyền); đợt 2 xong (động cơ báo cáo chung + 10 báo cáo phân tích, khai trong code). Đợt sau: ~~thiết kế mẫu báo cáo lưu CSDL~~ (xong 14/12 — 203 báo cáo tự thiết kế; còn có thể: xuất nền / hẹn giờ cho báo cáo tự thiết kế), ~~BI~~ (xong 14/12 — 204 dashboard BI; còn có thể: kéo thả bố cục, lọc chung cả dashboard, ô nhiều chỉ tiêu) — thiết kế mẫu
  lưu CSDL từ bộ nguồn dựng sẵn (dùng ReportEngineSources, không SQL tự do), BI. Động cơ còn có thể: ~~chọn / ẩn / sắp cột~~ (xong 14/12; ~~lưu theo tài khoản~~ xong 14/12 — 196; ~~kèm mẫu điều kiện lọc~~ xong 14/12), ~~xuất phía máy chủ khi quá 20.000 dòng~~ (xong 14/12 — Excel đến 500.000 dòng;
  còn có thể: ~~xuất nền + thông báo khi xong cho bảng rất lớn~~ (xong 14/12 — 197), ~~CSV không giới hạn~~ (xong 14/12 — 198; liệt kê từng dòng đọc luồng tới CsvMaxRows, có cộng nhóm vẫn 500.000), ~~PDF nhiều tệp~~ (xong 14/12 — 199), ~~CSV kiểu Excel tiếng Việt (dấu ;)~~ (xong 14/12)), ~~kiểm tra dữ liệu trước khi xuất~~ (xong 14/12; ~~kiểm theo điều kiện lọc~~ xong 14/12 — nháp / giá xuất / tồn âm), ~~khấu hao / phân bổ tháng chưa chạy cho báo cáo TSCĐ~~ (xong 14/12, cả chi phí / vụ việc; lần trích đã cũ khi tài sản đổi sau khi trích — xong 14/12), ~~đối chiếu tổng báo cáo với sổ cái~~ (xong 14/12: kho ↔ TK 15x, công nợ thiếu đối tượng, TSCĐ ↔ 211 / 212 / 213 / 217 / 214x, doanh số ↔ 511 − 521 dạng lưu ý), ~~nhớ "không hỏi lại" theo phiên~~ (xong 14/12)), ~~sắp nhóm theo chỉ tiêu (top N)~~ (xong 14/12), ~~so sánh kỳ~~ (xong 14/12 — còn có thể:
  ~~so sánh nhiều chỉ tiêu một lúc~~ (xong 14/12), ~~so sánh theo tháng cùng kỳ (khớp tháng giữa hai năm)~~ (xong 14/12), ~~kỳ so sánh tự chọn~~ (xong 14/12; kiểm tra trước khi xuất phủ cả kỳ so sánh — xong 14/12), ~~nháp cho báo cáo kho~~ (xong 14/12 — nhánh dòng hàng phiếu nháp).
  Còn có thể (195): bộ lọc đã lưu cho màn không dùng ReportFrame (cần mỗi màn đưa trạng
  thái lọc ra); ~~nút xuất riêng trong màn (BCTC, tờ khai…) ẩn theo "chỉ xem"~~ (xong 14/12 — ExportOnly); tổng hợp phát sinh không chọn tài khoản vẫn gồm TK 334 theo đối
  tượng (chỉ chặn khi lọc tài khoản 334); ~~dọn report_usage theo thời hạn~~ (xong 14/12 — 201); ~~báo cáo hẹn giờ gửi email~~ (xong 14/12 — 202, báo cáo phân tích; còn có thể: hẹn giờ cho BCTC / báo cáo khác ngoài động cơ báo cáo); ~~quyền theo người dùng~~ (xong 14/12 — 200).
- Còn trong danh sách đề xuất (chờ người dùng chọn): ~~D1 văn bản pháp luật + soát tham số~~ (xong 14/12 — 205; còn có thể: đưa tham số đang cố định trong mã ra cấu hình theo ngày hiệu lực, nhắc qua email), ~~D2 kênh SMS / Zalo~~ (xong 14/12 — 206; còn có thể: mã 2 lớp qua SMS, báo thanh toán / hoá đơn qua ZNS), ~~D3 nhắc duyệt quá hạn~~ (xong 14/12 — 207; còn có thể: nhắc qua SMS / Zalo, tính theo giờ làm việc / ngày nghỉ), ~~D4 webhook / nhật ký
  tích hợp~~ (xong 14/12 — 208; còn có thể: thêm sự kiện phê duyệt / hoá đơn điện tử, báo lỗi hệ thống / vận hành qua webhook kênh chat), ~~D5 cấu hình cột theo đơn vị~~ (xong 14/12 — 209; còn có thể: cấu hình theo vai trò, cột của báo cáo phân tích theo đơn vị), ~~D6 hướng dẫn / issue~~ (xong 14/12 — 210; còn có thể: đính kèm ảnh chụp màn hình vào phiếu, tìm trong hướng dẫn, hướng dẫn theo đơn vị), ~~D7 bảo vệ dữ liệu cá nhân~~ (xong 14/12 — 211; còn có thể: sổ đồng ý của chủ thể, nhật ký xem dữ liệu cá nhân, ẩn danh người dùng / nhân viên lương, nhắc hạn trả lời qua email / Việc cần làm).
- Xác thực 2 lớp còn có thể: đăng nhập SSO + 2 lớp (khi làm A4), mã qua SMS / Zalo (D2), khoá bảo mật phần cứng / passkey (WebAuthn), ~~cảnh báo email khi đăng nhập
  từ thiết bị mới~~ (xong 14/12 — 212; còn có thể: người dùng tự xem / xoá thiết bị của mình, báo qua SMS / Zalo), áp dụng 2 lớp cho khoá API tích hợp (hiện khoá API không qua đăng nhập).
- ~~Định dạng ngày trong chuỗi máy chủ phụ thuộc culture~~ (xong 14/12 — 21 chỗ + IssueInstant SAML; quy ước ở PROJECT_MEMORY).
- ~~Phiên đăng nhập: đổi vai trò / quyền chỉ có hiệu lực khi đăng nhập lại~~ (xong 16/12 — có hiệu lực ngay).

## Việc tiếp theo (11/12/2026 — xem docs/LAM_TIEP.md)
- [x] ERP-GUIDES (15/12, người dùng: nút "?" mỗi màn phải có mô tả chức năng chi tiết, hướng người dùng): hạ tầng + Tiền 34/34 + Tổng hợp 48/48 + Bán hàng 41 màn (gồm các màn hoá đơn điện tử mã sales/) + Mua hàng 27 màn + Tồn kho 31 + Phải thu 17 + Phải trả 13 + Thuế 21 + Giá thành 19 + Tài sản 14 + Tiền lương 11 + Dự án 9 + CRM 15 + Hoá đơn 3 + Tổng quan 5 + Báo cáo 22 + Phân tích 4 + AI 4 + Hệ thống 25 xong (240, 363 / 363 — mọi màn có hướng dẫn chuẩn; màn mới / màn đổi phải thêm / sửa hướng dẫn cùng commit, kiểm `node tests/guides-check.mjs`); trạng thái dự án đã thống nhất "Kế hoạch" (15/12).
  Còn các phân hệ khác (`node tests/guides-check.mjs` in độ phủ) — theo docs/HUONG_DAN_MAN_HINH.md, viết theo mã thật. Khi viết hướng dẫn cho sys/sms phải sửa ui/erp-252-shot.js (đang dùng màn đó làm màn "chưa có hướng dẫn").
  Lỗi nhỏ phát hiện khi soạn Tiền (chưa sửa): ~~ô lãi suất khế ước vay / cho vay hiện làm tròn (8,5 → 9)~~ (đã sửa 15/12); ~~gợi ý ô số / ngày / tích ở CatalogScreen không hiện~~ (đã sửa 15/12);
  ~~giấy báo có / nợ đổi lại TK VND không trả loại tiền + máy chủ không kiểm loại tiền khớp TK ngoại tệ~~ (đã sửa 15/12); ~~Lệnh chi chọn sẵn giấy báo nợ nháp~~ (đã sửa 15/12); ~~Phiếu chi tạm ứng điền sẵn TK 141
  (lỗi khi 141 có TK con)~~ (đã sửa 15/12); ~~bảng kê số dư tiền theo ngày nhấp đúp luôn mở sổ quỹ 111~~ (đã sửa 15/12); ~~lịch thu nợ cho vay còn chữ "trả nợ"~~ (đã sửa 15/12); ~~Báo cáo tiền vay mở sổ chi tiết không lọc khế ước~~ (đã sửa 15/12);
  ~~hộp tính lại tỷ giá ghi sổ ghi "kỳ đã khoá không tính lại" nhưng máy chủ dừng hẳn~~ (đã sửa 15/12); tạo phiếu thu / chi từ hoá đơn khi phiếu phải duyệt thì báo lỗi (đối trừ cần phiếu đã ghi sổ — giữ nguyên); ~~lập phiếu từ đề nghị chưa tự gửi duyệt~~ (kiểm lại 15/12: không phải lỗi — phiếu theo đề nghị đã duyệt được miễn duyệt lại).
  Phát hiện khi soạn Bán hàng — đã sửa: ghi sổ HĐ từ lưới bỏ qua hạn mức; tình hình thực hiện đơn tính trùng phiếu giao; doanh số khuyến mại ngoại tệ; tính giá bán ghi vào bảng giá ngoại tệ. Chưa sửa:
  ~~hạn mức nợ chưa kiểm khi đổi trạng thái đơn, khi nhập Excel / XML hoá đơn~~ (đã sửa 15/12); ~~nhập XML còn cần kiểm lại phần duyệt, serial / lô~~ (đã sửa 15/12); **còn lại**: ~~nhập XML chưa có ô vị trí kho, chưa chặn kho bắt buộc ghi vị trí~~ (đã sửa 15/12; một dòng lấy ở nhiều vị trí thì lập nháp rồi chia trên hoá đơn); ~~nhập Excel hoá đơn bán tự chọn lô còn lấy cả lô hết hạn / thu hồi, bước Kiểm tra chưa báo trước chứng từ cần duyệt~~ (đã sửa 15/12 cho `/trade-import`); ~~nhập Excel phiếu thu / chi / kế toán và chi phí mua chưa xét quy trình duyệt ở bước Kiểm tra~~ (đã sửa 15/12); ~~t073 còn mong lô đầu kỳ tên "Tồn đầu kỳ"~~ (đã sửa kịch bản 15/12);
  ~~không lập được phiếu giao từ đơn bán ngoại tệ; headerPrefixes thiếu XK 157~~ (đã sửa 15/12); ~~Thu tiền từ hoá đơn điền đủ tổng tiền và dùng 1111 cho HĐ ngoại tệ~~ (đã sửa 15/12); ~~màn Hàng bán trả lại liệt kê cả giảm giá~~ (đã sửa 15/12);
  ~~giảm giá bỏ liên kết dòng nguồn~~ (15/12: giữ chủ ý không liên kết dòng — liên kết sẽ bị tính là hàng trả lại; giảm giá lấy từ hoá đơn tự gắn đơn đặt hàng); ~~xoá đơn bán không trả trạng thái báo giá; nhập XML trùng mã "DV"~~ (đã sửa 15/12); ô thực hiện từng phần của hợp đồng; OrderScreen số đã lập HĐ vs đã giao lệch (kiểm lại 15/12: hai số tính nhất quán theo dòng đơn, chưa tái hiện được — cần ví dụ cụ thể);
  ~~sổ chi tiết bán hàng lẫn cột nguyên tệ / VND~~ (đã sửa 16/12); ~~biểu đồ bán hàng chưa trừ thuế TTĐB / XK~~ (đã sửa 16/12), ~~bấm xem chi tiết bỏ kỳ~~ (đã sửa 15/12);
  ~~danh mục khách cho nhập hạn mức / hạn nợ âm~~ (đã sửa 15/12); ~~báo cáo lãi lỗ theo đơn dồn giảm giá vào "(Bán không theo đơn)"; tính giá bán lọc nhóm theo tên~~ (đã sửa 15/12); ~~tình hình thực hiện đơn chưa theo phạm vi dữ liệu~~ (đã sửa 16/12, đợt 10) (HĐ nháp: đã sửa 15/12 — không tính là đã lập);
  ~~HĐĐT: "Mở chứng từ" luôn mở sales/invoices, tab Sự kiện thiếu nhãn hành động, ký hiệu ở thiết lập kiểm theo năm hiện tại~~ (đã sửa 15/12); ~~nút Lập XML / Phát hành vẫn bật với hoá đơn ngoài~~ (kiểm lại 15/12: đã tắt + máy chủ chặn);
  hợp đồng dịch vụ phân bổ phí vs 3387; ~~báo cáo khuyến mại bỏ chương trình chỉ có dòng ngoài kỳ; kỳ bảo trì kẹt "Đang làm"; thông báo lỗi hoa hồng ghi "loại 6"~~ (đã sửa 15/12); ~~hoa hồng trên hàng trả lại trừ 100%~~ (kiểm lại 15/12: không phải lỗi — trả lại cũng giảm 131 nên phần đã thu của hoá đơn tăng tương ứng); ~~xoá serial không lọc theo đơn vị~~ (kiểm lại 15/12: không phải lỗi — hợp đồng đã kiểm thuộc đơn vị trước khi xoá).
  Phát hiện khi soạn Mua hàng — đã sửa: gợi ý đặt hàng trừ chứng từ nháp / trừ trùng phiếu giao; nhập XML ghi 6427 cho dịch vụ có sẵn; nút Trả tiền ở Giảm giá hàng mua. Chưa sửa:
  ~~Hoá đơn đầu vào: ghép "đã hạch toán" tính cả chứng từ nháp, tab "Chứng từ chưa có hoá đơn" chỉ đã ghi sổ; quyết toán chiết khấu mua: số hoá đơn tối đa 20 ký tự (nhận hoá đơn 30); nút Mẫu thư ở Nhận hoá đơn không theo quyền~~ (đã sửa 15/12);
  ~~So sánh báo giá NCC → Lập đơn mua không hỏi lý do vượt ngân sách (API có nhận); dòng Chi phí mua hàng / Giảm giá hàng mua hiện ô TK Nợ nhưng máy chủ luôn lấy TK của dòng phiếu nhập gốc~~ (đã sửa 15/12);
  ~~chuột phải Lập hoá đơn trên đơn Huỷ / Hoàn thành vẫn bật và máy chủ không chặn hoá đơn theo đơn đã huỷ; chuột phải Lập đơn mua từ báo giá NCC "Không chọn"~~ (đã sửa 15/12); ~~ghi chú khoá đề nghị mua thiếu mã thống kê / vụ việc / khoản mục~~ (đã sửa 15/12);
  (Đã nhận HĐ % đơn mua tính cả HĐ nháp — đã sửa 15/12: chỉ chứng từ đã ghi sổ, khớp cam kết ngân sách); ~~bảng kê hàng mua vào: hàng nhập khẩu cột Thuế GTGT + Giá trị mua ≠ Tổng thanh toán~~ (đã sửa 15/12) — tách cột Thuế GTGT hàng NK;
  ~~biểu đồ mua hàng: "Hàng về chưa có hoá đơn" không giới hạn theo ngày cuối kỳ; biểu đồ / Mua hàng phân tích chưa trừ giảm giá hàng mua~~ (đã sửa 15/12); ~~đánh giá NCC cộng cả MH và NK cùng dòng đơn~~ (kiểm lại 15/12: không phải lỗi — MH và NK đều nhập kho, cùng dòng đơn thì đều là hàng đã nhận);
  ~~Mua hàng phân tích kiểm chứng từ nháp gồm cả CP (nguồn chỉ MH, TM); gợi ý đặt hàng: giá lần trước theo mọi NCC, hiện ngày chứng từ nhưng sắp theo ngày hạch toán, đổi NCC không đổi giá~~ (đã sửa 15/12) — Mua hàng phân tích gồm CP; ~~thuế GTGT của chứng từ CP chưa vào cột Thuế GTGT~~ (đã sửa 16/12, đợt 10); ~~thuế của hàng về trước hoá đơn (chứng từ NH)~~ đã sửa 16/12; Bảng kê hàng hoá mua vào vẫn hiện 0 vì kê theo từng chứng từ.
  Phát hiện khi soạn Tồn kho (đọc mã, chưa chạy thử; chưa sửa): (đã sửa 15/12: phiếu kiểm kê — Huỷ xử lý, chặn xoá lẻ, báo rõ hàng serial / hạn dùng);
  (đã sửa 15/12: gia công ngoài ghi serial / hạn dùng / vị trí; ~~chọn lô NVL bằng tay~~ đã sửa 16/12, đợt 10); ~~đổi mặt hàng sang giá Đích danh khi đã xuất không lô → tính giá cả đơn vị dừng~~ (đã sửa 15/12);
  ~~phiếu nháp của lệnh lắp ráp / gia công không ghi sổ được từ danh sách; kiểm kê / quyết toán gia công luôn ghi sổ → vướng quy trình duyệt~~ (đã sửa 15/12) — ghi sổ cả bộ; ~~"Thêm" tồn đầu kỳ ghi đè im lặng dòng có sẵn~~ (đã sửa 15/12);
  ~~xếp hàng vào vị trí lùi ngày không kiểm tồn các ngày sau~~ (đã sửa 15/12), ~~nhập Excel xếp vị trí chỉ cần quyền danh mục; truy xuất lô / thu hồi hiện cả mặt hàng không theo dõi lô; màn Thu hồi, hai thẻ ở Kiểm tra chất lượng gọi API cần report.view~~ (đã sửa 15/12);
  ~~đối chiếu tồn đầu kỳ thiếu 154 / 157~~ (kiểm lại 15/12: 157 đã có trong đối chiếu tồn kho, 154 đối chiếu ở phần dở dang đầu kỳ); ~~tắt theo dõi serial không bị chặn~~ (đã sửa 15/12); ~~tra cứu serial giới hạn 5.000 dòng trước khi lọc trạng thái; Tính giá báo "Đã tính" khi 0 tháng; trợ giúp "Bắt buộc ghi vị trí" lệch mã~~ (đã sửa 15/12);
  ~~điều chuyển vị trí không theo khoá kỳ~~ (chốt 16/12: giữ nguyên — chuyển ngăn trong kho không đổi tồn kho, không có bút toán); ~~nhật ký ghi "update" khi thêm mới~~ (đã sửa 15/12); ~~sơ đồ quy trình kho thiếu gia công, kiểm kê luân phiên, chất lượng, thu hồi, serial, lô~~ (đã sửa 15/12).
  Phát hiện khi soạn Thuế (đọc mã, chưa chạy thử) — đã sửa 15/12: nộp thuế GTGT làm tờ khai / đối chiếu báo lệch; đối chiếu theo tháng lệch vì ngày chứng từ; đợt 7 (15/12): các mục gạch ngang bên dưới. Chưa sửa:
  ~~**thuế GTGT, TNDN nhà thầu chung TK 33311 / 3334** với thuế của đơn vị~~ (xong 16/12 — 243: loại thuế + kỳ trên chứng từ nộp; còn có thể: số dư đầu kỳ của thuế nhà thầu — hiện coi là thuế của đơn vị, hạn thuế nhà thầu ở Lịch thuế);
  ~~**quyết toán TNDN chỉ tiêu E** lấy mọi lần nộp 3334 trong khoảng hạn quý 4~~ (xong 16/12 — 243: theo kỳ đã ghi; chưa ghi thì theo ngày nộp + cảnh báo); ~~thiếu kỳ quý 4 nộp sau 30/01 do lùi ngày nghỉ~~ (đã sửa 15/12: khoảng ngày theo hạn đã lùi);
  ~~tờ khai 01/GTGT: [25] = toàn bộ [24], [37][38][39a][40b][42] luôn 0~~ (xong 16/12 — 244; còn: đối chiếu văn bản gốc NĐ 181/2025 + 144/2026 về phân bổ lại cả năm, lược đồ XML mẫu 01/GTGT theo TT 89/2026, tờ khai 02/GTGT dự án đầu tư); ~~[22] lấy dư 133~~ (kiểm lại 15/12: [22] lấy [43] tờ khai kỳ trước đã nộp, chỉ khi chưa có mới dùng dư 133 và ghi rõ nguồn); ~~PL giảm thuế Theo mặt hàng chưa trừ bút toán huỷ / ghi giảm~~ (đã sửa 15/12);
  ~~thanh toán không dùng tiền mặt chỉ xét hoá đơn MH, không cộng cùng ngày cùng người bán~~ (đã sửa 15/12: thêm dòng thuế trên PC / BN, cột cộng cùng ngày; ~~còn thiếu chi phí Nợ 133 / Có 331 trên phiếu kế toán trả sau~~ đã sửa 16/12, đợt 10, gồm PK, CP, NH; ~~còn dòng thuế Có 141 của quyết toán tạm ứng~~ đã sửa 16/12; thuế trên chi phí mua khai ngay trong hoá đơn mua: phần mềm không cho ghi, phải lập chứng từ chi phí mua); ~~ngày cuối chính sách giảm thuế cố định trong mã~~ (kiểm lại 15/12: cố ý, là tham số quy định ở Soát tham số, quá ngày thì cảnh báo cập nhật phiên bản);
  ~~lịch thuế xếp hạn tháng 1 vào năm trước; nút bảng kê ở tờ khai không chuyển kỳ; thuế tài nguyên sửa tờ khai mất vụ việc, hạn nộp chưa lùi ngày nghỉ; giao dịch liên kết: độ dài ô khác máy chủ; nhãn công thức ở quyết toán TNDN~~ (đã sửa 15/12).
  Phát hiện khi soạn Giá thành (đọc mã, chưa chạy thử) — đã sửa 15/12: % đã giao ở Chi phí, giá thành theo đơn hàng tính trùng phiếu giao + hoá đơn. Chưa sửa:
  (đã sửa 15/12: tính giá thành báo chi phí đổi sau lần tính, liệt kê tháng sau đã tính);
  ~~**thành phẩm chỉ vào kho ngày cuối tháng**~~ (xong 16/12 — 242: tuỳ chọn nhập kho khi báo hoàn thành theo giá tạm tính, tính giá thành thay giá thực tế; còn có thể: chọn vị trí ở báo cáo công đoạn cuối, phiếu nhập qua quy trình duyệt — hiện ghi sổ thẳng như phiếu tính giá thành);
  ~~so sánh NVL thực tế với định mức: dùng định mức hiện hành thay vì định mức theo thời kỳ, không trừ NVL nhập lại (NK Có 621); lệnh sản xuất lập từ MRP không có kho (phiếu Xuất NVL trống kho); bấm số chứng từ ở MRP chỉ mở danh sách~~ (đã sửa 15/12);
  Phát hiện khi soạn Phải thu / Phải trả — đã sửa: biên bản đối chiếu in / gửi khác lưới, TK trống; trích lập dự phòng khác ngày; mất hạn giao hàng khi sửa phiếu thu. Chưa sửa: (đã sửa 15/12: cảnh báo ứng trước + chặn trả quá Còn nợ ở đề xuất thanh toán; hoá đơn lùi ngày tự chặn);
  (đã sửa 15/12: hạn mức nợ kiểm cả khi tự ghi sổ sau duyệt; hoá đơn nháp theo đơn tính ở đơn mở, trừ chính chứng từ đang kiểm); ~~thư nhắc nợ gửi theo hôm nay, xem trước theo ngày chọn~~ (đã sửa 15/12); ~~chi tiết tuổi nợ / in biên bản ở DebtAgingScreen theo ô đang gõ~~ (đã sửa 15/12);
  ~~bù trừ công nợ dừng khi gặp hoá đơn bị chặn~~ (đã sửa 15/12), ~~phân bổ tay điền cả hoá đơn bị chặn~~ (đã sửa 15/12); ~~màn đề xuất thanh toán / bù trừ không chọn được TK con của 131 / 331~~ (đã sửa 15/12); ~~sửa, xoá, nhập thay công nợ đầu kỳ đã đối trừ không cảnh báo~~ (đã sửa 15/12: chặn, bỏ đối trừ trước);
  ~~Đặt hạn hiện ở chứng từ API từ chối, chữ và số ngày trả trước sai cho 136 / 138; ô chọn TK sổ công nợ hiện cả 133 / 333 / 334, danh sách đối tượng theo vai trò; xoá nhóm đối tượng làm mất hạn mức nhóm không cảnh báo; in tối đa 300, gửi tối đa 200~~ (đã sửa 15/12, đợt 8; xoá nhóm còn chặn khi quy tắc chăm sóc khách đang dùng — 241).
  Lỗi nhỏ phát hiện khi soạn Tổng hợp (chưa sửa): ~~thứ tự Tính giá thành / Tính giá xuất kho~~ (15/12 người dùng chốt: Tính giá xuất kho trước Tính giá thành — đã đổi ở Thực hiện cuối kỳ);
  Phiếu kế toán: ~~sửa bút toán huỷ ngoại tệ làm mất số VND cố định~~ (đã sửa 15/12); ~~Đánh lại số: nút Xem trước không khoá theo quyền ghi sổ~~ (đã sửa 15/12);
  ~~AccountSummaryScreen ghi "bấm đúp xem sổ chi tiết" nhưng nhóm vụ việc / mã thống kê không mở~~ (đã sửa 15/12); ~~Báo cáo số dư TK / tiểu khoản bù trừ số dư lưỡng tính (khác bảng CĐPS)~~ (đã sửa 15/12);
  ~~**số dư ban đầu dồn vào "(không vụ việc)" / "(không mã thống kê)"; S44 lọc vụ việc bỏ số dư ban đầu**~~ (xong 16/12 — 245; còn có thể: chi tiết theo hợp đồng, đơn hàng — sổ cái chưa có hai chiều này); ~~Sổ nhật ký chung không mở chứng từ gốc~~ (đã sửa 15/12); ~~Sổ chữ T bấm TK đối ứng không lọc~~ (đã sửa 15/12);
  ~~Lãi lỗ bộ phận bỏ hết ô chi phí chung vẫn phân bổ 641+642~~ (đã sửa 15/12); ~~Excel theo tháng của so sánh kế hoạch thiếu cột khoản mục / bộ phận~~ (đã sửa 15/12); ~~RatioScreen lưu mẫu lọc dưới analysis/ratios~~ (kiểm lại 15/12: đúng mã màn, không phải lỗi);
  ~~B09 nút Excel / PDF không bọc ExportOnly~~ (đã sửa 15/12); ~~B01 mặc định đến 31/12 năm nay~~ (đã sửa 15/12: cuối tháng trước); ~~PeriodsScreen ghi "Kế toán trưởng mới khoá" (thực tế theo quyền period.lock)~~ (đã sửa 15/12); ~~ghi chú cột Hợp nhất đã cũ~~ (đã sửa 15/12); ~~sổ ngoại tệ / S44 chưa giới hạn 10 năm~~ (đã sửa 15/12).
- [x] ERP-GAPS-3 (12/12, đợt 3 — người dùng đồng ý làm theo thứ tự 1→6, mỗi lần "tiếp" một mục): ~~(1) phạm vi dữ liệu theo người dùng (chi nhánh /
      bộ phận, kho, dự án) + báo cáo quyền xung đột~~ (xong 12/12, 164 — còn có thể: phạm vi cho sổ chi tiết / báo cáo theo bộ phận, dự án, hợp đồng,
      lệnh sản xuất, kiểm kê, tài sản; đề nghị mua theo bộ phận; quy tắc xung đột nhiều hơn hai quyền); ~~(2) kiểm soát ngân sách khi phát sinh (cam kết chi ở đề nghị mua / đơn mua / đề nghị chi, cảnh báo /
      chặn vượt)~~ (xong 12/12, 165 — còn có thể: kiểm cả chứng từ chi phí ghi sổ trực tiếp (phiếu chi / phiếu kế toán không qua đề nghị), kiểm soát chi
      ngoài ngân sách (không có dòng ngân sách nào khớp), vượt ngân sách cho đơn mua sinh từ MRP / đặt hàng lại, nhập Excel khoản mục phí trên đơn,
      khung ngân sách trong hộp duyệt, số tiền đề nghị chi gồm / không gồm thuế GTGT tuỳ chọn, mở đề nghị chi từ chi tiết cam kết); ~~(3) giao dịch liên kết theo NĐ 132/2020 (bên liên kết, phụ lục kê khai, giới hạn chi phí lãi vay theo EBITDA, chuyển kỳ sau, vào quyết
      toán TNDN — tra văn bản hiện hành khi làm)~~ (xong 12/12, 166 — theo **NĐ 255/2026/NĐ-CP** thay NĐ 132/2020 + NĐ 20/2025, áp dụng từ kỳ tính thuế 2026;
      còn có thể: Mục IV phần 2 / 3 cho tổ chức tín dụng / công ty chứng khoán, Phụ lục II / III / IV (hồ sơ quốc gia, hồ sơ toàn cầu, báo cáo lợi nhuận liên quốc gia,
      thông báo 01/TB-BCLN), gắn GDLK theo từng chứng từ ngoài đối tượng, gợi ý bên liên kết từ danh mục hợp nhất, tỷ suất điểm c khi đơn vị nhiều lĩnh vực); ~~(4) giao dịch nội bộ giữa các đơn vị trong tập đoàn (chứng từ đối ứng tự sinh 136 / 336, đối chiếu, loại
      trừ hợp nhất)~~ (xong 12/12, 167 — cả cấp trên – trực thuộc 136 / 336 và công ty cùng tập đoàn 131 / 331, phiếu nháp đối ứng tự lập; còn có thể:
      phiếu đối ứng là chứng từ hàng (nhập kho theo số lượng, hoá đơn mua) thay vì phiếu kế toán, bù trừ 131 / 331 giữa công ty cùng tập đoàn, đối chiếu
      nhiều quan hệ một lần / gửi biên bản qua email, ánh xạ vụ việc / mã thống kê sang bên kia, ngoại tệ đánh giá lại không lập đối ứng); ~~(5) hợp đồng xây dựng ghi nhận theo tiến độ (VAS 15, 337)~~ (xong 12/12, 168 — còn có thể: nhập kỳ ghi nhận hàng loạt nhiều hợp đồng, tự ghi nhận ngay khoản lỗ dự kiến nếu đơn vị chọn chính sách thận trọng, mẫu thuyết minh B09 riêng cho hợp đồng xây dựng, dòng B01 riêng cho 337 khi xác minh được mẫu TT 99, hoá đơn theo tiến độ lập từ màn hợp đồng); ~~(6) kiểm kê kho luân phiên (phân loại ABC, lịch đếm)~~ (xong 13/12, 169 — còn có thể: phân loại riêng theo từng kho, tiêu chí kết hợp giá trị + tần suất / hàng dễ mất, đếm lại bắt buộc bằng lượt đếm thứ hai thay cho ghi chú, giao việc đếm cho người theo ngày, in phiếu đếm mù, cảnh báo khi kiểm kê luân phiên chưa phủ hết mặt hàng trước kiểm kê năm). ERP-GAPS-3 đã xong cả 6 mục.
- [x] ERP-GAPS-2 (12/12, đối chiếu đợt 2 với ERP doanh nghiệp lớn — người dùng: "xem có gì để tích hợp", làm lần lượt theo thứ tự, mỗi lần "tiếp" một mục — đã xong (1)–(10)):
      ~~(1) đối chiếu hoá đơn mua với đơn mua theo dung sai, lệch thì chặn thanh toán~~ (154 — còn có thể: đối chiếu 3 chiều khi hàng về trước bằng phiếu
      nhập kho theo đơn rồi hoá đơn sau, dung sai theo số tiền tuyệt đối / riêng từng nhà cung cấp hoặc nhóm hàng, tính lại hàng loạt hoá đơn cũ khi vừa bật);
      ~~(2) đánh giá nhà cung cấp (điểm giá, giao đúng hạn, đúng số lượng, chất lượng từ trả lại / giảm giá hàng mua)~~ (155 — còn có thể: ngày giao theo
      từng dòng đơn mua, điểm giá so bảng giá / hợp đồng, tiêu chí tự thêm chấm tay, cảnh báo khi đặt mua của nhà cung cấp hạng D);
      ~~(3) kiểm tra khả năng đáp ứng đơn bán (tồn − đã cam kết cho đơn bán + sắp về theo đơn mua / lệnh sản xuất theo ngày, ngày giao sớm nhất)~~ (156 —
      còn có thể: theo kho / chi nhánh, giữ hàng cho đơn (đặt chỗ cứng), ngày giao theo từng dòng / giao từng phần, chặn lưu khi thiếu, tính cả thời gian
      mua / sản xuất cho mặt hàng chưa có nguồn — gợi ý ngày giao theo lead time);
      ~~(4) chiết khấu thương mại theo doanh số kỳ (thoả thuận bậc thang theo quý / năm với khách hoặc nhà cung cấp, trích trước hằng tháng, quyết toán cuối kỳ
      thành giảm giá hàng bán / hàng mua)~~ (157 — còn có thể: hoá đơn ngoại tệ (đang chặn, quyết toán tay), trích trước bên mua, sửa điều khoản thoả thuận đã
      quyết toán bằng phụ lục / phiên bản, duyệt hai người (người lập khác người duyệt), nhóm khách hàng / nhiều khách chung một thoả thuận, gộp doanh số
      nhiều đơn vị, mẫu bảng kê theo hướng dẫn của cơ quan thuế khi có; kế toán trưởng xác nhận TK chi tiết 5211… theo TT99/2025 — chưa kiểm chứng được
      văn bản, đang để đơn vị tự chọn ở Tuỳ chọn đơn vị); ~~(5) kiểm tra chất lượng khi nhập (hàng chờ kiểm chưa xuất được, đạt / không đạt → trả nhà cung cấp)~~
      (158 — còn có thể: khoá riêng từng vị trí trong kho (đang khoá theo kho), kiểm giảm tần suất theo lịch sử đạt của NCC / bảng lấy mẫu tự tính cỡ mẫu,
      kiểm lại định kỳ hàng tồn lâu / sắp hết hạn, giảm giá nhận có điều kiện khi hàng đã chuyển sang kho khác (đang trừ giá trị tồn theo dòng nhập gốc),
      phiếu kiểm cho phiếu nhập ngoại tệ trả lại theo tỷ giá khác, chưa có test live cho tính lại giá thành gắn lại phiếu kiểm SX);
      ~~(6) truy xuất lô (lô nguyên vật liệu → lệnh sản xuất / lắp ráp → lô thành phẩm → khách đã mua, phục vụ thu hồi)~~ (159 — còn có thể: lô cho
      NVL xuất theo lệnh mà mặt hàng không theo dõi lô (đang liệt kê "không truy tiếp được"), chia lô thành phẩm khi một lần hoàn thành dùng nhiều lô NVL
      theo tỷ lệ thực tế, sơ đồ cây lô trực quan, in thông báo thu hồi gửi khách / báo cáo cơ quan quản lý, thu hồi theo nhiều lô một hồ sơ, chặn lô
      theo từng kho, lịch sử thay đổi phạm vi lô, nhập Excel số lô cho chứng từ kho, xuất cho đại lý / giao hàng nhiều cấp);
      ~~(7) bảo trì thiết bị nội bộ (kế hoạch bảo trì TSCĐ, lệnh bảo trì, vật tư / chi phí vào TSCĐ hoặc chi phí)~~ (160 — còn có thể: trích trước chi phí
      sửa chữa lớn theo kế hoạch (335), danh mục thiết bị không phải TSCĐ / CCDC (bộ phận máy, phụ tùng), yêu cầu sửa chữa phát sinh từ bộ phận sử dụng → duyệt → lệnh,
      nhân công nội bộ lấy từ chấm công / đơn giá giờ, chỉ số sử dụng nhập Excel / từ thiết bị đo, chỉ số MTBF / MTTR, lịch bảo trì dạng lịch, in phiếu
      công việc / biên bản nghiệm thu sửa chữa lớn, tách phần nâng cấp áp dụng từ tháng sau); ~~(8) gia công ngoài (xuất nguyên vật liệu
      cho bên gia công, theo dõi tồn ở bên gia công, nhận thành phẩm + phí gia công)~~ (161 — còn có thể: gia công nhiều công đoạn nối tiếp (thành phẩm
      lệnh trước là NVL lệnh sau, chuyển thẳng giữa hai bên gia công), NCC giao NVL thẳng cho bên gia công (hoá đơn mua nhập kho tại bên gia công từ
      màn lệnh), phí gia công theo bậc / theo hợp đồng, tạm ứng phí, in phiếu giao NVL / biên bản quyết toán NVL gửi bên gia công, nhận thành phẩm
      bán thẳng cho khách từ kho bên gia công, nhập Excel định mức lệnh); ~~(9) công đoạn sản xuất, trung tâm công việc, năng lực máy~~
      (162 — còn có thể: lập lịch năng lực hữu hạn (xếp lại theo ưu tiên khi quá tải), công đoạn thuê ngoài gắn lệnh gia công, công đoạn chạy song song /
      chồng lấn, báo cáo công đoạn từ thiết bị / quét mã, giờ công lấy từ chấm công, hiệu suất OEE, sơ đồ Gantt kéo thả, in phiếu công đoạn, nhập Excel quy trình);
      ~~(10) danh mục việc khoá sổ cuối kỳ (người phụ trách, hạn, trạng thái, phụ thuộc)~~ (163 — còn có thể: thư nhắc riêng từng người phụ trách /
      người duyệt, người thay thế khi vắng (uỷ quyền), danh mục khoá sổ năm (quyết toán), nhiều cấp duyệt, sao chép phân công từ kỳ trước, mẫu theo vai trò
      thay vì người, gắn thêm mục kiểm tra khác (đối chiếu ngân hàng, kiểm kê quỹ đã lập), lịch dạng Gantt, xuất danh mục ra Excel / PDF ký duyệt).
- [x] ERP-SAP-GAPS (11/12, người dùng chọn làm theo thứ tự — xong 1–4, 6): ~~(1) đơn vị tính quy đổi~~ (140); ~~(2) phiếu giao hàng tách hoá đơn~~ (141);
      ~~(3) đề nghị mua → báo giá NCC → so sánh → đơn mua (có duyệt)~~ (142); ~~(4) doanh thu chưa thực hiện 3387 phân bổ nhiều kỳ~~ (143); ~~(6) lãi lỗ theo bộ phận / kênh / khu vực
      (trung tâm chi phí, phân bổ chi phí chung)~~ (báo cáo theo mã thống kê). Có thể thêm: tỷ lệ phân bổ cố định từng mã, phân bổ theo từng TK chi phí khác
      tiêu thức, so sánh kỳ trước / kế hoạch theo mã. Chỉ làm khi được yêu cầu: ~~serial + bảo hành~~ (144 — còn có thể: ~~serial cho phiếu nhập thành phẩm do Tính giá thành / lắp ráp lập~~ 153, ~~in phiếu bảo hành~~ 12/12, ~~nhập
      serial từ Excel~~ 12/12, hạch toán chi phí bảo hành từ phiếu), ~~hoa hồng~~ (145 — còn có thể: bậc thang theo doanh số tháng, thưởng
      vượt chỉ tiêu, hoa hồng cho người giới thiệu ngoài công ty), ~~MRP~~ (12/12, 147 — còn có thể: định mức theo thời kỳ khi hoạch định, năng lực sản xuất
      / lịch máy, nhiều NCC theo tỷ lệ, việc cần làm "lệnh dự kiến đến ngày đặt", tồn kho theo kho / chi nhánh riêng, MRP chạy nền định kỳ), ~~dịch vụ sau bán~~ (146 — còn có thể: ~~việc cần làm cho kỳ bảo trì sắp
      đến hạn / phiếu quá hạn, in phiếu dịch vụ~~ 12/12, ~~ghi doanh thu phí hợp đồng qua doanh thu chưa thực hiện tự động~~ 152 — dịch vụ sau bán đã hết danh sách; có thể thêm:
      lập hoá đơn phí hợp đồng ngay trên hợp đồng, phí theo từng kỳ thanh toán), ~~vị trí kho~~ (12/12, 148; ~~kiểm kê theo vị trí,
      gợi ý vị trí, in vị trí~~ 149; ~~tách dòng xuất ra nhiều vị trí, nhập Excel vị trí / xếp hàng vào vị trí / cột vị trí khi nhập Excel chứng từ~~ 12/12 — còn có thể:
      ~~sức chứa vị trí~~ 151; ~~vị trí cho phiếu tự lập bởi tính giá thành / lắp ráp~~ 150 — vị trí kho đã hết danh sách; có thể thêm: sức chứa theo
      thể tích / trọng lượng, chiến lược xếp hàng (cùng mặt hàng gần nhau), phiếu soạn hàng theo tuyến đi).
      Phiếu giao còn có thể làm thêm: báo cáo "hàng đã giao chưa xuất hoá đơn" theo tuổi, phiếu giao có lô. Đề nghị mua còn có thể: gửi email yêu cầu báo giá
      cho NCC, lập đề nghị từ gợi ý đặt hàng theo tồn kho, bộ phận đề nghị (chưa có danh mục bộ phận — dùng người đề nghị).
- [x] ERP-LENDING (121): ~~dự báo dòng tiền thu nợ cho vay~~ (11/12); ~~đánh giá tỷ giá riêng từng khế ước cho vay ngoại tệ~~ (11/12). Còn: ngân hàng điện tử
      (kết nối trực tiếp ngân hàng) — cần kết nối bên ngoài.
- [x] ERP-COSTING-GAPS (11/12, đối chiếu menu Giá thành — đã làm: dở dang đầu kỳ theo đối tượng 128; đơn đặt hàng là đối tượng tập hợp chi phí, báo cáo
      chi phí – giá thành theo đơn, lập lệnh sản xuất từ đơn 129; gợi ý phương pháp tính giá thành).
- [ ] ERP-TAX-GAPS (11/12, đối chiếu menu Thuế — đã làm: khai thuế 126, danh sách NCC có rủi ro 127 — còn: tự cập nhật danh sách / tra cứu trạng thái MST
      từ cổng cơ quan thuế, cần kết nối). **Để làm sau:** (b) nộp tờ khai / giấy nộp tiền điện tử, đối chiếu dữ liệu
      tờ khai với cơ quan thuế — cần kết nối cổng thuế; (c) thêm mẫu tờ khai vào Khai thuế (01/TNDN tạm tính không còn bắt buộc, 03/TNDN, 01/TTĐB, 01/TAIN…).
- [ ] ERP-PAYROLL-EMPLOYEES (11/12): ERP đã nhận chi tiết lương theo nhân viên (125, trường `employees` của `/integrations/payroll`). **Còn:** HRM gửi kèm
      `employees` khi đẩy bảng lương (việc của repo HRM — không sửa ở đây); kế toán trưởng đối chiếu số liệu màn Khấu trừ thuế TNCN với mẫu tờ khai khấu trừ /
      quyết toán đang dùng; chứng từ khấu trừ điện tử (ký số, gửi cơ quan thuế) cần dịch vụ chứng từ điện tử.
- [x] ERP-B01-LONG-LOANS (11/12): B01 tách vay dài hạn [338] theo khế ước vay (lịch trả nợ / ngày đáo hạn). Thuyết minh B09 mục 7.1 / 7.2 tách theo kỳ hạn (xong).
- [ ] ERP-EINVOICE-MGMT (11/12, đối chiếu menu Quản lý hoá đơn — đã làm: nhiều ký hiệu 130, 01/ĐKTĐ-HĐĐT 131, 04/SS-HĐĐT 132, hoá đơn cần xử lý + lịch sử
      truyền nhận, email gửi hoá đơn 133; kèm giá thành định mức / kế hoạch 134). **Còn (cần bên ngoài):** (phát hành / huỷ qua nhà cung cấp đã có — 170) nối nhà cung cấp thật (gửi 01/ĐKTĐ, 04/SS, nhận kết quả
      tự động thay ghi nhận tay), chữ ký số (token / ký từ xa); kế toán trưởng đối chiếu XML 01/ĐKTĐ, 04/SS với tài liệu kỹ thuật hiện hành trước khi nộp thật.
      **Đã rà 04/SS (172, 13/12)** theo NĐ 254/2026 + TT 91/2026 (thay NĐ 123 / NĐ 70 từ 01/7/2026). **XML 2.1.1 (173, QĐ 1233/QĐ-CT) đã nâng cho hoá đơn + 04/SS.
      **01/ĐKTĐ-HĐĐT đã nâng mẫu TT 91 + XML 2.1.1 (175)** — **mục 6 ủy nhiệm lập hoá đơn đã làm (180)**: tờ khai riêng
      delegator / receiver + XML mục I.2; còn của ủy nhiệm: kết quả CQT theo từng đối tác (thông điệp 12, DSTTUNhiem theo MST — hiện ghi kết quả cả tờ khai),
      áp ủy nhiệm khi lập hoá đơn (TDVNUNLHDon / DCDVNUNLHDon / MSTDVNUNLHDon trên XML hoá đơn, bên nhận ký — điểm m NĐ 254), danh sách hộ / cá nhân kinh doanh
      ủy nhiệm (điểm c khoản 3 Điều 9 TT 91), nhắc hết thời hạn ủy nhiệm — **người dùng 13/12: "cái này sau nha", làm khi test xong** (hỏi đơn vị là bên ủy nhiệm hay nhận ủy nhiệm trước khi làm); còn: 9 / 9a / 10 (đơn vị hạch toán
      phụ thuộc, ủy quyền tra cứu, tạm ngừng — cụm không bắt buộc), danh mục quốc tịch Phụ lục XIX (đang nhập mã, mặc định VN — bản PDF không trích được đủ).
      Còn:** gửi lý do (Phụ lục XVII) sang Viettel khi có tài
      liệu API; **bảng kê 01/BK-ĐCTT đã làm (174)** — còn: gửi hoá đơn theo bảng kê qua Viettel (chờ tài liệu, đang chặn), hỏi người dùng có chặn mã lý do 5
      (trả lại hàng — khoản 5c, không phải "lập sai") trên bảng kê không (13/12: không chặn), ~~bảng kê lưu tại đơn vị cho chiết khấu thương mại~~ (178), ~~kiểm thoả thuận người mua tổ chức /
      thông báo người mua cá nhân trước khi điều chỉnh / thay thế~~ (178); khoản 6a chiều "đã thay thế → chỉ thay thế tiếp" (điều chỉnh còn dùng cho trả lại hàng);
      Gửi 01/ĐKTĐ / 04/SS qua API nhà cung cấp: chưa có tài liệu API công khai.
      **Menu Hoá đơn (13/12, người dùng chọn 4 phần):** (1) phiếu xuất kho điện tử 03/XKNB / 04/HGĐL — **xong (176)**; người dùng 13/12 đồng ý đơn giá = giá vốn
      xuất kho; còn gửi mẫu 6 qua Viettel (chờ tài liệu, đang chặn). (2) **01/TH-HĐĐT xong (177)** — còn: dòng TThai 4 giải trình (STBao / NTBao, nối sổ thông báo
      CQT phần 4) / 5 sai sót do tổng hợp, tách bảng khi nhiều hoá đơn (chưa thấy giới hạn), gửi qua API nhà cung cấp; kế toán trưởng xác nhận cách ghi một dòng / dòng hàng
      và dòng chiết khấu thương mại mang dấu trừ; **01/TH-DT (casino) và 01/TTGD (chi tiết giao dịch)** — số liệu từ hệ thống nghiệp vụ ngoài: làm sau (nhập Excel →
      mẫu + XML) — **người dùng 13/12: "bỏ qua TH-DT và TTGD"** (không làm trong đợt này). (3) **xong (178)**: căn cứ với người mua trước khi điều chỉnh / thay
      thế hoá đơn lập sai (lý do 13 / 14) + bảng kê kèm hoá đơn điều chỉnh do chiết khấu thương mại (Excel từ lần quyết toán bên bán cách "điều chỉnh kèm bảng kê").
      Còn hỏi người dùng / kế toán trưởng: (a) **hoá đơn điện tử điều chỉnh cho chiết khấu thương mại theo doanh số** — QĐ 1233 có TCHDon 5 "Chiết khấu thương mại"
      nhưng không nói thẻ nào bắt buộc (một hoá đơn liên quan hay SBKCLQuan / NBKCLQuan như bảng kê nhiều hoá đơn) và lý do LDDCTThe 4; hiện chứng từ TL do quyết
      toán lập chỉ phát hành được "điều chỉnh cho một hoá đơn" (TCHDon 2) — chờ tài liệu / hướng dẫn nhà cung cấp rồi làm; (b) phiếu xuất kho điện tử thay thế không
      đòi căn cứ người mua (mẫu 6 không có người mua) — **người dùng 13/12 đồng ý**; (c) chưa miễn căn cứ cho điểm a.2 (bảng chi tiết giao dịch — đã bỏ qua 01/TTGD). **mã lý do 5 trên 01/BK-ĐCTT:
      người dùng 13/12 quyết định không chặn**; (4) **sổ thông báo của cơ quan thuế xong (179)** — còn: nhận thông báo tự động từ nhà cung cấp
      (chưa có tài liệu API), đính kèm tệp thông báo (PDF / XML) vào sổ, dòng TThai 4 của 01/TH-HĐĐT theo thông báo (STBao / NTBao), **người dùng 13/12 quyết định:** 01/TB-KTT chỉ nhắc việc (không
      chặn ký hiệu không mã); hạn 01/TB-RSĐT tính 02 ngày lịch (không lùi ngày nghỉ).
- [ ] ERP-SALES-GAPS (11/12, đối chiếu menu Bán hàng của phần mềm tham khảo — đã làm: giảm giá hàng bán / thu nợ trên menu, biểu đồ bán hàng, lãi lỗ theo đơn
      đặt hàng, tính giá bán, nhập hoá đơn bán từ XML 120; sửa giá vốn dòng giảm giá trong báo cáo). **Để làm sau:**
      ~~(a) lập **một hoá đơn điện tử cho nhiều chứng từ bán** (bán chưa xuất hoá đơn → xuất gộp)~~ (xong 11/12, 123);
      (b) lấy hoá đơn đã xuất từ nhà cung cấp hoá đơn tự động (thay tải tệp XML) — cần tài khoản / kết nối;
      (c) sàn thương mại điện tử (đơn, doanh thu / chi phí sàn) — cần kết nối bên ngoài.
- [x] ERP-PURCHASE-GAPS (11/12, đối chiếu menu Mua hàng của phần mềm tham khảo — đã làm: nhận hoá đơn 117, đối trừ / bỏ đối trừ hàng loạt, giảm giá hàng mua +
      hàng hoá dịch vụ trên menu, biểu đồ mua hàng). **Để làm sau (liên quan chức năng khác):**
      ~~(a) **Xử lý hoá đơn đầu vào**: hộp lưu hoá đơn điện tử đầu vào (XML / PDF, trước khi lập chứng từ) + đối chiếu với chứng từ mua (chưa hạch toán, hạch toán
      trùng, lệch tiền / thuế); tự lấy hoá đơn từ cổng cơ quan thuế + kiểm trạng thái cần tài khoản / kết nối bên ngoài~~ (xong 11/12, 119 — còn: tự lấy từ cổng thuế, cần tài khoản);
      ~~(b) nhận hoá đơn từ tệp XML: ghép hoá đơn XML với hoá đơn mua đang chờ (cùng người bán, tiền hàng) thay vì gõ tay~~ (xong 11/12);
      ~~(c) việc cần làm / thư nhắc: hàng về chưa có hoá đơn quá 30 ngày (màn Nhận hoá đơn đã cảnh báo)~~ (xong 11/12);
      ~~(d) chứng từ NH ghi Có 331 là một khoản phải trả riêng trong tuổi nợ / đối trừ — cân nhắc gộp vào hoá đơn mua gốc~~ (xong 11/12, 118).
- [x] ERP-FLOW (11/12/2026): sơ đồ quy trình nghiệp vụ đầu mỗi phân hệ + sơ đồ tổng thể (chỉ web).
- [x] ERP-GAPS-3 (11/12, người dùng giao làm): ~~(1) bộ phê duyệt nhiều cấp dùng chung~~ (xong 11/12, 101; ~~"một trong nhiều người"
      cùng cấp, uỷ quyền khi vắng, duyệt hàng loạt, tự ghi sổ khi duyệt xong~~ 11/12, 104; ~~đơn hàng / báo giá theo quy trình~~ 11/12, 106); ~~(2) mã thống kê trên dòng
      chứng từ + báo cáo theo mã thống kê~~ (xong 11/12, 102; ~~chứng từ mua bán / kho, báo cáo cộng mã cha~~ 11/12, 103; ~~đơn hàng / báo giá~~ 11/12, 105); ~~(3) đánh lại số chứng từ theo ngày trong kỳ chưa khoá~~ (xong 11/12 —
      ~~nhiều tháng một lần~~ (11/12); số trong diễn giải giữ số cũ — cố ý, không sửa chữ người dùng gõ).
- [x] ERP-APPROVAL (giao 10/12, làm 11/12 — xong phần phê duyệt nhiều cấp, xem ERP-GAPS-3): tham khảo quy trình từng phân hệ + workflow phê duyệt của phần mềm tham khảo (ghi chép ở
      D:\Aplication\ERP\ghi-chep-tham-khao.md hoặc ảnh trong D:\Aplication\ERP) → đề xuất bộ phê duyệt dùng chung nhiều cấp + sơ đồ quy trình phân hệ;
      chờ người dùng duyệt đề xuất rồi mới code. Sau đó: kiểm thử toàn bộ + đưa lên máy chủ.
- [x] Kịch bản live cũ hỏng (10/12/2026): t061, t063, t068, t069 ghi cứng "hôm nay = 09/12" → tính theo ngày chạy (vẫn giả định tháng 12/2026);
      t024 kỳ vọng cách tính hạn mức cũ (chỉ phần tăng) → nay đơn đang sửa bỏ khỏi đơn đang mở, tính đủ số mới. Phần mềm không sai.
Danh sách đề xuất lần 2 (09/12/2026, người dùng đồng ý làm theo thứ tự):
- [x] ERP-LOAD-TEST (B1, 09/12/2026): kiểm thử tải — 183 nghìn chứng từ / 756 nghìn dòng sổ qua API (`tests/load/gen_load.py`, CSDL `erp_load`),
      37 báo cáo (`tests/load/bench.py`); sửa: chỉ mục kho (068), màn dòng gốc trả lại 19,9 s → 0,18 s, tính lại giá xuất bỏ kiểm tồn âm,
      báo danh sách bị cắt (X-Truncated), CSDL máy chủ locale builtin C.UTF-8. Kết quả: docs/KIEM_THU_TAI.md.
  - ~~Còn: JSON rất lớn (sổ chi tiết 131 cả năm 63 MB, theo dõi thanh toán HĐ 27 MB)~~ → 10/12/2026 nén phản hồi gzip (63 → 3,9 MB), thân kết xuất nén
    gzip (lọt 25 MB nginx), Excel ghi theo luồng (190 nghìn dòng 11 s → 1,7 s, bộ nhớ ~1,5 → ~0,5 GB), giới hạn Excel 500.000 dòng.
    Còn: ~~trình duyệt vẫn giữ cả bảng (phân trang phía máy chủ chưa làm)~~ (10/12: sổ chi tiết TK, bảng kê chứng từ, nhật ký chung phân trang phía máy chủ —
    10/12 thêm theo dõi thanh toán HĐ, chứng từ bất thường, danh sách chứng từ tiền / tổng hợp / mua bán — hết giới hạn 10.000 dòng); tính lại giá xuất cả năm một giao dịch
    ~8 phút (10/12: ~2 lần nhanh hơn — bỏ qua chứng từ không đổi, tham số đọc một lần; 10/12 mỗi tháng một giao dịch — khoá dòng chỉ giữ trong tháng đang tính); ~~chưa đo nhiều người dùng đồng thời~~ (10/12 — 10 / 25 / 50 người, docs/KIEM_THU_TAI.md; tuổi nợ 131 chậm nhất), máy chủ Linux thật, nhiều năm dữ liệu.
- [x] ERP-CLOSE-CHECK (B2, 09/12/2026): kiểm tra trước khi khoá kỳ — chứng từ nháp, giá xuất chưa tính lại (trigger 069), tồn âm / còn giá trị,
      tồn kho lệch 152/153/155/156, công nợ không gắn đối tượng, nghiệp vụ cuối kỳ chưa làm / đã cũ, giá thành, bất thường, tháng trước chưa khoá;
      hộp thoại trước khi khoá (mức cao phải xác nhận), nhật ký ghi mục chưa đạt.
  - ~~Còn: lưu chứng từ kho trong lúc đang tính giá xuất có thể bị xoá cờ "cần tính lại"~~ → xong 09/12/2026 (077, cả tỷ giá ghi sổ). ~~Còn: phiên tính dài
    vẫn giữ khoá dòng các chứng từ đã ghi lại → sửa đúng chứng từ đó phải chờ phiên tính xong~~ (10/12: không chờ quá 3 giây — báo 409 "đang được tính lại").
- [x] ERP-ATTACH (C1, 09/12/2026): đính kèm tệp chứng từ (070) — PDF / ảnh / XML / Office / ZIP ≤ 10 MB, kiểm chữ ký tệp, xem PDF / ảnh / XML,
      kéo thả, tệp chờ khi lập mới, cột Tệp ở danh sách, quyền xoá (người tải / người ghi sổ), kỳ khoá chỉ xem, nằm trong CSDL → có trong sao lưu.
  - ~~Còn: tệp cho đơn hàng / hợp đồng / tài sản; giấy thanh toán tạm ứng; báo cáo dung lượng tệp~~ → xong 10/12/2026 (078: đơn hàng / báo giá, tài sản,
    khế ước vay, đối tượng; giấy thanh toán tạm ứng gắn vào phiếu kế toán; màn Dung lượng tệp đính kèm). ~~Còn: hạn mức dung lượng theo đơn vị; đề nghị thu / chi
    chưa đính kèm~~ → xong 10/12/2026 (080). Còn: ~~tệp chưa lưu ngoài CSDL (đĩa / kho đối tượng) khi dung lượng lớn~~ (10/12, 086 — lưu ra thư mục; ~~kho đối tượng S3 chưa~~ — 10/12, 099: lưu S3 / tương thích S3, ký SigV4 không thêm SDK; đã thử với máy S3 giả lập, chưa thử kho thật); ~~hợp đồng chưa đính kèm~~ (10/12, 093 — tệp ở danh mục Dự án, vụ việc, hợp đồng); ~~hạn mức chưa tính tệp giữ tạm của gói hoá đơn~~ (xong 10/12 — giữ tạm giữ chỗ trong hạn mức).
- [x] ERP-PINV-ZIP (C3, 09/12/2026): nhập gói hoá đơn mua ZIP / XML + PDF (071 giữ tạm) — giải nén an toàn (ZIP lồng, chặn ZIP bom), ghép PDF ↔ XML,
      PDF chưa ghép tự chọn hoá đơn, XML gốc + PDF thành tệp đính kèm hoá đơn mua khi lập.
  - Còn: ~~gói > 25 MB phải chia nhỏ (giới hạn nginx)~~ (xong 10/12, 084 — web gửi từng phần 8 MB, tối đa 100 MB); ~~chưa đọc PDF để tìm số hoá đơn bên trong~~ (xong 10/12/2026 — đọc chữ PDF, cần MST + ký hiệu + số; ~~PDF ảnh quét chưa nhận dạng chữ~~ (10/12 — Tesseract trên máy chủ, ảnh lấy thẳng trong PDF; ~~PDF ảnh vector / trang dựng không có ảnh chưa đọc~~ — 10/12: dựng trang bằng PDFium rồi nhận dạng; chưa thử trên máy Linux thật)); ~~chưa nhận tệp RAR / 7z~~ (xong 10/12 — SharpCompress; RAR / 7z có mật khẩu, chia nhiều phần: bỏ qua + lý do).
- [ ] ERP-GAPS (A1–A5): ~~A1 tỷ giá ghi sổ tính lại khi xoá / huỷ~~ (xong 09/12/2026, 072); ~~A2 CP về sau cho dòng FIFO đã trả lại một phần~~ (xong, 073);
      ~~A3 khấu trừ TTĐB nguyên liệu tự lên 01/TTĐB~~ (xong, 074); ~~A4 lãi chậm trả trên tiền lãi~~ (xong, 075); ~~A5 nhắc nợ 1388 / 136 / trả trước 331~~ (xong, 076).
      A5 còn: ~~mẫu thư riêng cho phải thu khác / nội bộ, mẫu thư trả trước tuỳ chỉnh được, đặt hạn giao hàng ngay trên phiếu chi / giấy báo nợ~~
      (xong 10/12, 079); ~~trả trước của khách (nhận trước 131) chưa làm~~ (10/12, 088 — việc cần làm / email tóm tắt nội bộ, hạn riêng cho khách, đặt hạn từng khoản).
  - A4 còn: tiền lãi đến hạn lấy theo LỊCH (lãi dự kiến của kỳ), không theo lãi thực tế từng ngày; khoản trả lãi (kể cả trả lãi quá hạn / lãi chậm trả) trừ
    dần vào lãi theo lịch từ kỳ sớm nhất; ~~khế ước không có lịch (chỉ ngày đáo hạn) chưa tính~~ (xong 10/12: kỳ trả lãi theo ngày trả lãi hằng tháng, kỳ cuối
    ngày đáo hạn; không khai ngày trả lãi thì cả lãi đến hạn khi đáo hạn — lãi kỳ tính trên dư nợ thực tế; dự báo dòng tiền có tiền lãi các kỳ này — kỳ tới tính trên dư nợ hiện tại); kỳ có hạn trước ngày dùng phần mềm coi như đã trả lãi; trả lãi
    không gắn khế ước thì không được tính là đã trả.
  - A3 còn: ~~dùng định mức HIỆN TẠI (đổi định mức thì số các tháng trước tính lại khác — bút toán đã lập báo lệch)~~ (xong 10/12, 085 — định mức theo
    thời kỳ "Áp dụng từ"; kế hoạch NVL, so sánh NVL thực tế, lắp ráp vẫn dùng định mức đang dùng); nguyên liệu dùng tính theo hàng BÁN
    (không theo phiếu xuất sản xuất); nhập khẩu theo dòng mua (không theo tờ khai riêng); xem nhiều tháng thì tỷ lệ hàng chịu thuế tính chung cả khoảng;
    ~~phiếu trả lại người bán không theo dòng gốc không bớt TTĐB~~ (xong 10/12 — bớt theo bình quân các lần nhập còn lại); ~~chưa có XML 01/TTĐB + phụ lục 01-1/TTĐB~~
    (10/12 — tệp XML theo cấu trúc hồ sơ khai thuế điện tử, CHƯA đối chiếu XSD: mã tờ khai / tên thẻ dòng bảng cần sửa theo lược đồ chính thức).
  - A1 còn: ~~đánh dấu "cần tính lại" cả khi chứng từ khác loại tiền~~ (xong 10/12, 082 — chỉ khi có chứng từ cùng loại tiền về sau); ~~vẫn một ngày cho cả đơn vị~~
    (xong 10/12, 083 — dấu riêng từng loại tiền, tính lại riêng một loại tiền); không theo tài khoản (cùng loại tiền khác TK vẫn đánh dấu — xem trước không đổi gì thì tự xoá dấu); bút toán huỷ đã sửa tay phải kiểm tra tay.
- [x] ERP-CAMT053 (C2, 09/12/2026): sao kê XML ISO 20022 camt.053 (+ camt.052 / camt.054) ở Đối chiếu ngân hàng. ~~Còn: tệp camt nén ZIP~~ (xong 10/12). ~~Còn: giao dịch
      ngoại tệ khác loại tiền tài khoản~~ (xong 10/12 — lấy số quy đổi ở AmtDtls, không có thì bỏ qua + cảnh báo). ~~Còn: tự khớp theo số tham chiếu EndToEndId với lệnh chi đã lập~~ (10/12, 089 — xuất lệnh chi pain.001.001.03, tự khớp theo EndToEndId; mẫu riêng từng ngân hàng chưa làm, chưa thử nộp thật lên ngân hàng).
- [x] ERP-FORECAST-TAX (C4, 09/12/2026): dự báo dòng tiền có thuế ước tính kỳ đang mở / kỳ sau (bình quân 3 kỳ, TNDN quý theo lợi nhuận × thuế suất),
      GTGT kỳ chưa khấu trừ trừ thuế đầu vào. ~~Còn: không tính mùa vụ / xu hướng (chỉ bình quân)~~ (10/12 — cùng kỳ năm trước × xu hướng khi có dữ liệu năm trước); ~~TNDN chưa áp mức tạm nộp tối thiểu 80% / 75% và quyết toán
      năm~~ (dự báo tính mỗi quý đủ 100% lợi nhuận × thuế suất nên không thiếu 80%; theo dõi nộp thuế có phần thiếu — 087); ~~kỳ đang mở ước tính TNDN theo bình quân (không theo lợi nhuận đến ngày xem)~~ (xong 10/12 — quý đang mở đã qua ≥ 30 ngày: lợi nhuận đến ngày xem quy ra cả quý); đơn vị khai GTGT quý mà lập khấu trừ theo tháng: cả quý coi như đã
      khấu trừ; ~~thuế nhập khẩu / phí (phải nộp ngay) chưa ước tính theo đơn mua đang mở~~ (xong 10/12 — đơn mua của NCC đã có hoá đơn nhập khẩu, thuế suất
      lần nhập khẩu gần nhất của mặt hàng; trị giá chưa gồm cước / bảo hiểm ngoài đơn; ~~GTGT hàng NK được khấu trừ về sau chưa trừ vào GTGT ước tính~~ — xong 10/12: trừ vào GTGT ước tính kỳ hàng về).
- [ ] C5–C7 (người dùng giao làm 10/12): ~~hạn dùng theo lô (C5)~~ (10/12, 090 — đích danh chọn lô; ~~mặt hàng bình quân / FIFO chưa theo lô~~ 10/12: lô còn tồn suy theo nhập trước xuất trước), ~~chương trình khuyến mại (C6)~~ (10/12, 091 — áp ở hoá đơn bán, ~~đơn bán / báo giá~~ (10/12, 094) VND, ~~ngoại tệ~~ (10/12); khuyến mại không kèm điều kiện mua: lập phiếu xuất kho Nợ 641), ~~loại trừ hợp nhất đầy đủ (C7)~~ (10/12, 092 — CĐKKS, LTTM, LNST mẹ / CĐKKS; chưa: ~~hợp nhất nhiều cấp~~ (10/12), ~~công ty liên kết theo vốn chủ sở hữu~~ (10/12, 095), ~~thay đổi tỷ lệ sở hữu~~ (10/12, 098 — vẫn kiểm soát; ~~mất kiểm soát / chuyển thành liên kết~~ 10/12, 100; ~~B03 tách tiền của công ty con tại ngày thoái vốn~~ 11/12), ~~B03 phần CĐKKS~~ (không cần riêng: cổ tức con trả mẹ loại như dòng tiền nội bộ, trả cổ đông ngoài giữ ở chỉ tiêu 36), ~~lãi nội bộ với công ty liên kết~~ (10/12 — hàng tồn kho hai chiều; ~~TSCĐ mua bán với công ty liên kết, thuế hoãn lại~~ 11/12 — người dùng duyệt: chiều công ty liên kết bán loại lãi sau thuế, chiều nhóm bán ghi tài sản thuế hoãn lại theo thuế suất đơn vị bán, B02 chỉ tiêu 52)).

- [x] ERP-ADVANCE-141 (09/12/2026): theo dõi tạm ứng theo nhân viên, hạn hoàn ứng, cảnh báo quá hạn (Việc cần làm / email),
      giấy thanh toán tạm ứng (hoàn ứng / thu hồi / trừ lương / chi bù), in 04-TT.
- [x] ERP-ADVANCE-NEXT (a) (09/12/2026): dòng thuế GTGT mang hoá đơn riêng (ký hiệu, số, ngày, tên + MST người bán / người mua — 067):
      giấy thanh toán tạm ứng nhiều người bán, phiếu thu / chi / kế toán ghi tay; bảng kê, tờ khai kê theo dòng; chặn kê trùng; bút toán huỷ kê âm.
- [x] ERP-ADVANCE-NEXT (b) (09/12/2026): khoản trừ lương hoàn ứng (Nợ 334 / Có 141) → HRM: tổng hợp theo nhân viên × tháng, tệp Excel đúng mẫu nhập
      "gán khấu trừ" của HRM (nhập tay ở HRM), API `GET /api/integrations/payroll-deductions` (X-Api-Key) để HRM tự lấy.
  - Còn (phía HRM, repo khác): HRM gọi API trên để tự tạo gán khấu trừ — chưa làm (không sửa repo HRM khi làm ERP).
- [x] ERP-FX-BOOK-NEXT (09/12/2026): tỷ giá ghi sổ cho chứng từ mua / bán (trả ngay, hàng trả lại trừ công nợ); tính lại tỷ giá ghi sổ từ ngày.
      ~~Còn: xoá chứng từ ngoại tệ cũ không tự nhắc tính lại; bút toán huỷ không tính lại~~ → xong ở ERP-GAPS A1.
- [x] ERP-T009 (09/12/2026): t009 viết trước quy tắc "trả lại hàng mua FIFO theo dòng gốc chỉ khi lô chưa bị hàng đợi xuất tới" → sửa kịch bản;
      màn chọn dòng gốc của TM báo sai "còn trả" (chỉ trừ số đã trả) → máy chủ tính số còn trả được theo FIFO / đích danh, khoá dòng đã xuất hết.
- [x] ERP-CIT-PREPAY (10/12/2026, người dùng giao tự quyết): 80% (tham số, 087) — phần thiếu hạn 30/01, tính chậm nộp; 03/TNDN H / I theo tỷ lệ.
- [x] ERP-PUSH (10/12/2026): người dùng tự push nhánh erp-dot1-4 lên origin (đến commit eadd8a5); chưa tạo pull request, main chưa có commit.

- [ ] ERP-TT99: kế toán trưởng rà soát hệ thống TK mẫu theo TT99/2025.
- [x] ERP-DOT2: Bán hàng, Mua hàng, Tồn kho (07/12/2026).
- [x] ERP-DOT2-FX (08/12/2026): HD/TL/MH/TM bằng ngoại tệ, phân bổ chi phí mua vào giá kho, đánh giá chênh lệch tỷ giá cuối tháng
      (chứng từ TG) + B03 dòng 61.
- [x] ERP-DOT2-NEXT (08/12/2026): bảng giá theo khách/số lượng, trả lại theo hoá đơn gốc, FIFO/đích danh, chi phí mua về sau
      (chứng từ CP cho MH/NK), đơn hàng ngoại tệ, XML/PDF hoá đơn điện tử ngoại tệ giữ số lẻ.
- [x] ERP-DOT2-REST (08/12/2026): chuyển kho mang lô đích danh / giá FIFO, chi phí mua về sau cho hàng đã bán vào 632 ngay,
      trả lại hàng mua theo giá nhập thực tế, HĐĐT USD phát hành thử qua sandbox.
  - Đã làm 08/12: giá xuất theo từng kho (tuỳ chọn đơn vị, migration 015); TM hàng FIFO có dòng gốc lấy đúng phần cuối lô gốc.
  - ~~Còn: chi phí mua về sau phân bổ cho dòng nhập FIFO đã trả lại một phần → đang chặn~~ → xong ở ERP-GAPS A2 (073).
- [x] ERP-DOT3: BCTC B01/B02/B03, cuối kỳ tự động, thuế GTGT, TSCĐ/CCDC, giá thành giản đơn (07/12/2026).
- [x] ERP-ACC-COMPLETE (08/12/2026): B03 gián tiếp, B09 (bảng số liệu), 4212→4211, khấu hao theo ngày, chứng từ ghi tăng/giảm
      tài sản, thuế suất dòng thuế ghi tay.
- [x] ERP-DOT3-NEXT (08/12/2026): dự phòng B01 theo loại + B03I dòng 11 bỏ mua TSDH chưa trả; TSCĐ liên kết chứng từ mua,
      đánh giá lại, điều chuyển; giá thành theo vụ việc / hệ số / định mức / dở dang NVL; B09 phần lời + vốn CSH nhiều cột + Excel/PDF;
      XML tờ khai 01/GTGT.
  - Đã làm thêm 08/12: giá thành phân bước, B09 vốn CSH có năm trước, định dạng ngày không phụ thuộc culture.
  - Còn lại (cần người ngoài): kế toán trưởng rà toàn bộ công thức theo TT99 (TK 2291–2294 mới thêm, tên/thứ tự chỉ tiêu B09);
    thử nhập tệp XML 01/GTGT vào phần mềm kê khai và sửa theo XSD chính thức (mã/phiên bản ở `VatReturnXml`; phụ lục giảm thuế
    GTGT nếu đơn vị áp dụng thuế suất giảm — 08/12 đã có bản nháp màn Phụ lục giảm thuế GTGT, còn đưa vào XML).
- [x] ERP-DOT4A: Dự án + ngân sách, CRM, hạch toán lương từ HRM, xuất Excel máy chủ (07/12/2026).
- [x] ERP-DOT4B: hoá đơn điện tử dựng khung + trợ lý AI tra cứu số liệu (07/12/2026).
- [ ] ERP-DOT4B-NEXT (08/12: đã làm HĐ thay thế / điều chỉnh tăng-giảm, chọn ngày lập, gửi email người mua kèm PDF/XML — migration 017):
  - ~~Nối nhà cung cấp HĐĐT thật + ký số~~ (13/12, 170 — Viettel SInvoice, nhà cung cấp ký hộ; **còn:** thử bằng tài khoản thật (IP được phép, bật "cho phép
    ngày lập khác ngày hiện tại" để lập lùi ngày), trạng thái đã thanh toán (đang luôn false), nhà cung cấp khác (VNPT, BKAV, EasyInvoice… cần tài liệu API),
    ký số bằng token / chữ ký số của đơn vị); ~~bản thể hiện PDF của nhà cung cấp, trạng thái thanh toán, tự tra mã CQT, cảnh báo chứng thư số~~ (171);
    đối chiếu XML `TTHDLQuan` với tài liệu nhà cung cấp.
  - Thử trợ lý bằng khoá Claude thật; đánh giá câu trả lời trên bộ câu hỏi mẫu; chi phí token.
- [ ] ERP-DOT4A-NEXT (08/12: đã làm người phụ trách CRM, nhắc việc quá hạn qua email, TK khấu trừ lương, lãi lỗ dự án không trùng 62x):
  - 08/12: phía HRM đã gửi được (repo HRM: Hạch toán lương › Gửi sang ERP, theo trung tâm chi phí, thử trọn luồng trên CSDL nháp).
    Còn: deploy bản HRM lên .com; ở ERP khai "Bộ phận → TK chi phí lương" cho từng mã trung tâm chi phí của HRM.
- [x] ERP-EXPORT-PDF: kết xuất PDF phía máy chủ — lưới/báo cáo + bản thể hiện HĐĐT (07/12/2026).
- [x] ERP-PDF-NEXT (08/12/2026): chứng từ + BCTC in PDF máy chủ theo mẫu, B01/B02/B03 Excel. PDFsharp vẫn ghim 6.2.4 (6.5+ AGPL).
- [x] ERP-IMPORT (08/12/2026): nhập dữ liệu ban đầu từ Excel (danh mục, số dư, tồn kho) + đối chiếu; cùng ngày thêm tồn kho đầu kỳ
      theo lô (019) và công nợ đầu kỳ theo hoá đơn + báo cáo tuổi nợ (020).
- [x] ERP-HR-COSTS (08/12/2026): nhận chi phí nhà ăn / thuê ngoài / xe đưa đón từ HRM (021, chứng từ NS). Còn: thuế GTGT đầu vào của các
      hoá đơn này vẫn nhập bằng chứng từ mua dịch vụ (HRM không gửi thuế). 08/12: đã chia theo bộ phận / trung tâm chi phí (023).
- [x] ERP-CASH-MENU (08/12/2026): bổ sung menu Tiền theo ảnh tham khảo (025). Tỷ giá ghi sổ riêng: 09/12 (064); ~~áp cho chứng từ mua / bán thanh toán ngay
      (trade voucher), nút "tính lại tỷ giá ghi sổ" khi sửa chứng từ cũ làm đổi số dư các chứng từ sau~~ (đã làm 09/12, 066 — rà lại 11/12). Mẫu báo cáo tự tạo: 09/12 (063, báo cáo quản trị tự thiết kế).
- [x] ERP-MENU-GL (08/12/2026): menu Tổng hợp theo ảnh tham khảo (026); BCTC tổng hợp nhiều đơn vị + giao dịch nội bộ + loại trừ giản lược (B01, B02).
      Còn: ~~lãi nội bộ trong tồn kho / tài sản, đầu tư – vốn góp, dòng tiền nội bộ (B03)~~ (10/12 — giản lược: ~~chưa thuế TNDN hoãn lại, khấu hao trên
      lãi nội bộ~~ (10/12 — khấu hao theo thẻ TSCĐ liên kết hoá đơn mua, thuế hoãn lại theo thuế suất đơn vị giữ tài sản; ~~lãi các kỳ trước vẫn ở 421b~~ — 10/12 sang 421a),
      ~~lợi ích cổ đông không kiểm soát, lợi thế thương mại~~ (C7), ~~B03 gián tiếp~~ (10/12)); quản trị phí. 09/12 đã có báo cáo quản trị tự thiết kế (063).
- [x] ERP-MENU-AR (08/12/2026): Phải thu — bù trừ công nợ, dự phòng phải thu khó đòi, biên bản đối chiếu hàng loạt, nhóm đối tượng, nhật ký nhắc nợ.
- [x] ERP-MENU-AP (08/12/2026): Phải trả — đề xuất thanh toán theo hạn + trả hàng loạt, bù trừ, biên bản đối chiếu NCC, nhóm đối tượng.
- [x] ERP-MENU-SALES (08/12/2026): Bán hàng — báo giá (027), NV bán hàng, doanh số theo NV, tình hình thực hiện đơn.
- [x] ERP-MENU-PURCHASE (08/12/2026): Mua hàng — gợi ý đặt hàng theo tồn kho (028), phân tích giá mua, tình hình thực hiện đơn mua.
- [x] ERP-MENU-STOCK (08/12/2026): Kho — kiểm kê (029), tồn theo kho, hàng chậm luân chuyển. Hết lượt menu theo ảnh (Tiền → Kho).
- [x] ERP-MENU-COSTING (08/12/2026): Giá thành — định mức NVL (030), NVL cần xuất, so sánh thực tế – định mức, giá thành qua các kỳ.
- [x] ERP-MENU-ASSET (08/12/2026): Tài sản — tăng giảm tài sản, khấu hao theo bộ phận, kiểm kê tài sản (031).
- [x] ERP-MENU-TAX (08/12/2026): Thuế — đối chiếu GTGT, hoá đơn mua ≥ 5 tr không dùng tiền mặt, TNDN tạm tính quý, lịch nộp thuế.
- [x] ERP-MENU-PAYROLL (08/12/2026): Tiền lương — trả lương, nộp bảo hiểm / KPCĐ / TNCN theo kỳ (032), tổng hợp lương theo bộ phận.
- [x] ERP-MENU-PROJECT (08/12/2026): Dự án — dự toán chi phí (033), tình hình thực hiện, kết chuyển giá vốn 154 → 632.
- [x] ERP-MENU-CRM (08/12/2026): CRM — phân hạng khách hàng, lịch chăm sóc hàng loạt, hiệu quả bán hàng, báo giá từ cơ hội.
- [x] ERP-MENU-AI (08/12/2026): Trợ lý AI — 8 công cụ mới, nhận xét tài chính, soát xét chứng từ bất thường.
- [x] ERP-MENU-SYSTEM (08/12/2026): Hệ thống — tuỳ chọn đơn vị (034), nhật ký hệ thống + đăng nhập, sao lưu Excel. Hết lượt toàn bộ menu ERP.
- [ ] ERP-AI-LIVE: thử nhận xét tài chính + công cụ mới với khoá Claude API thật (máy dev chưa cấu hình).
- [x] ERP-TAX-SETTINGS (08/12/2026): kỳ kê khai GTGT + ngày lễ ở Tuỳ chọn đơn vị (034); điều chỉnh thu nhập chịu thuế TNDN (035).
- [x] ERP-CIT-ANNUAL (08/12/2026): bản nháp tờ khai 03/TNDN + phụ lục 03-2A + chuyển lỗ chính xác theo từng năm (Excel / PDF).
- [x] ERP-CIT-DOSSIER (08/12/2026): phụ lục 03-1A + tải cả bộ hồ sơ quyết toán TNDN (Excel 3 trang tính / PDF).
- [x] ERP-VAT-REDUCTION (08/12/2026): phụ lục giảm thuế GTGT (10% áp dụng 8%) theo mặt hàng / chứng từ + soát lẫn thuế suất.
- [x] ERP-TAX-PAYMENTS (08/12/2026): nộp thuế & tiền chậm nộp GTGT / TNDN / TNCN + lập chứng từ nộp. 09/12 đã tách hạn phần chênh lệch quyết toán TNDN
  (061, hạn 31/3). ~~Còn: tiền chậm nộp do tạm nộp < 80%~~ (10/12 — 087). 08/12 đã có ghi nhận + nộp tiền chậm nộp (811 / 3339). 09/12 thêm hàng nhập khẩu (058: thuế NK, TTĐB, BVMT,
  GTGT hàng NK; loại nộp thuế mới). 09/12 thêm TTĐB đầu ra + thuế xuất khẩu khi bán (059, màn Thuế TTĐB). 09/12 thêm thuế tài nguyên (060, tờ khai tháng → PK
  Nợ chi phí / Có 3336), lịch nộp thuế bỏ môn bài từ 2026. 09/12 khấu trừ TTĐB nguyên liệu tự tính (074, A3). ~~Còn: XML 01/TTĐB, 01/TAIN~~ (10/12 — chưa đối chiếu XSD chính thức, như 01/GTGT).
- [x] ERP-LOAN-SCHEDULE (08/12/2026): lịch trả nợ khế ước, trích lãi vay cuối tháng (LV), trả nợ vay (036); kỳ trả nợ đã vào Dự báo dòng tiền.
  08/12 thêm lịch theo ngân hàng nhập tay / dán Excel (040). 09/12 thêm lãi quá hạn (062) và khế ước ngoại tệ. 09/12 thêm lãi chậm trả trên tiền lãi (075, A4). ~~Còn: đánh giá tỷ giá TK 341 tách theo từng khế ước~~ — xong 10/12: TG tách 341 / 335 theo khế ước (số dư đầu kỳ chia theo dư nợ khai trên khế ước), báo cáo tiền vay / lịch trả nợ có giá trị ghi sổ + chênh lệch chưa đánh giá.
- [x] ERP-BANK-RECON (08/12/2026): đối chiếu ngân hàng theo sao kê Excel (043) — tự khớp, khớp tay, lập BC / BN, bảng đối chiếu số dư.
      09/12 thêm nhập sao kê MT940, camt.053 / .052 / .054. Còn: ~~sao kê PDF~~ (10/12 — bộ đọc chung theo cột số dư, cả ảnh quét qua OCR; CHƯA thử với sao kê PDF thật của ngân hàng — cần tệp mẫu), kết nối ngân hàng
      điện tử (API ngân hàng).
- [x] ERP-PURCHASE-XML (08/12/2026): nhập hoá đơn mua từ tệp XML hoá đơn điện tử (044) — NCC theo MST, ghép mặt hàng ghi nhớ / mã / tên, chặn trùng.
      Còn: tải hoá đơn đầu vào tự động từ cổng hoá đơn điện tử của cơ quan thuế (cần tài khoản), đọc tệp PDF / ZIP, hoá đơn ngoại tệ chưa thử thật.
- [x] ERP-VOUCHER-IMPORT (08/12/2026): nhập phiếu thu / chi / báo có / báo nợ / phiếu kế toán từ Excel (gộp theo số, kiểm tra trước, ghi sổ luôn).
      Hoá đơn bán / mua, phiếu kho từ Excel: đã làm (ERP-TRADE-IMPORT).
- [x] ERP-TRADE-IMPORT (08/12/2026): nhập hoá đơn bán / mua, phiếu nhập / xuất kho từ Excel. 09/12 thêm ngoại tệ, chuyển kho, hàng bán trả lại / trả lại
      hàng mua theo chứng từ gốc, lô đích danh tự chọn. ~~Còn: chứng từ CP chưa nhập từ Excel~~ → xong 10/12/2026 (`/cost-import`, màn
      Nhập chi phí mua hàng từ Excel). ~~Còn: chi phí mua bằng ngoại tệ~~ → xong 10/12/2026 (081: CP ngoại tệ lập tay + Excel). ~~Còn: chưa nhập chi phí mua ngay trên hoá đơn mua (TK riêng) từ Excel~~ → xong 10/12/2026 (dòng Chi phí mua ở Nhập hoá đơn từ Excel). ~~Còn:
      chi phí trên hoá đơn mua ngoại tệ vẫn nhập VND~~ (10/12 — từng dòng chọn VND / loại tiền hoá đơn; ~~nhập Excel dòng chi phí hoá đơn mua vẫn VND~~ — 10/12 cột Chi phí theo loại tiền HĐ).
- [x] ERP-ASSEMBLY (08/12/2026): lắp ráp / tháo dỡ (045) qua TK 154, giá nhập = giá xuất, tự khớp sau tính giá xuất kho.
      09/12 thêm chi phí lắp ráp / tháo dỡ thêm (056), chọn lô đích danh ở lệnh (057).
- [x] ERP-CASH-COUNT (08/12/2026): kiểm kê quỹ tiền mặt (046), in 08a-TT, phiếu xử lý chênh lệch 3381 / 1381.
      09/12 thêm kiểm kê quỹ ngoại tệ TK 1112 (049) và vàng tiền tệ TK 1113 (050, loại vàng = loại tiền có đơn vị chỉ / lượng), in 08b-TT,
      phiếu xử lý bằng nguyên tệ / khối lượng. 09/12 thêm vàng gửi ngân hàng 1123 + màn Xác nhận số dư tiền gửi (051, 1388 / 3388).
      09/12 đối chiếu sao kê ngoại tệ / vàng theo nguyên tệ / khối lượng (không migration).
- [x] ERP-RECURRING-VOUCHER (08/12/2026): chứng từ định kỳ (047) — mẫu, đến hạn, lập hàng loạt, bỏ qua kỳ, tạo từ chứng từ có sẵn.
      09/12 thêm tự lập đúng ngày bằng job nền (048), báo lỗi ở mẫu + Việc cần làm. 09/12 thêm mẫu ngoại tệ (052), hoá đơn bán / mua định kỳ (053), email báo
      lỗi tự lập (054).
- [x] ERP-TODO (08/12/2026): Việc cần làm trên Tổng quan (13 loại việc, mức độ, mở màn xử lý). 09/12 thêm email tóm tắt việc cần làm mỗi sáng (055).
- [ ] ERP-CIT-XML: xuất XML 03/TNDN (+ 03-1A, 03-2A) cho phần mềm kê khai — chờ lược đồ chính thức; chỉ tiêu BĐS / ưu đãi / miễn giảm / nước ngoài
  đang để 0; bố cục theo mẫu TT80 — rà lại khi có mẫu mới theo Luật thuế TNDN 2025.
- [ ] ERP-MENU-NEXT (10/12 rà theo ảnh tham khảo): ~~sổ chữ T~~ (10/12); ~~quản trị phí (khoản mục phí)~~ (10/12, 096); ~~ngân sách / kế hoạch cấp đơn vị~~ (đã có; 10/12 thêm khoản mục phí, 097); ~~mẫu in song ngữ / 2 liên~~ (10/12). Rà menu theo ảnh tham khảo: hết mục thiếu thuộc ERP (nhân sự / chấm công / tuyển dụng / bảo hiểm thuộc HRM).
- [x] ERP-CASH-FORECAST (08/12/2026): dự báo dòng tiền theo tuần / tháng; cùng ngày thêm nợ vay, thuế còn nợ, khoản thu chi định kỳ (037).
      08/12 thêm lương, bảo hiểm theo bảng lương + ước tính (041); 09/12 thêm thuế các kỳ chưa phát sinh (C4).
- [x] ERP-CREDIT (08/12/2026): hạn mức nợ khách hàng — cảnh báo / chặn khi ghi sổ hoá đơn bán, lưu đơn bán; duyệt vượt có quyền + nhật ký (024).
      08/12 thêm (038): cộng đơn bán đang mở chưa lập HĐ, hạn mức theo nhóm khách; (042) hạn mức chung cả nhóm.
- [x] ERP-AGING-NEXT (08/12/2026): đối trừ đích danh thu / chi với hoá đơn (022), sổ theo dõi thanh toán hoá đơn, thư nhắc nợ quá hạn
      (tay + tự động), biên bản đối chiếu công nợ PDF (in + kèm thư); 08/12 mẫu thư tuỳ chỉnh nhiều mức (039). 09/12 nhắc thêm 136 / 138 và trả trước 331 (076, A5).
- [x] ERP-DEPLOY (08/12/2026): `deploy/` (build.ps1, install.sh, backup-db.sh, restore-db.sh). Chưa cài thử trên máy chủ Linux thật;
      build.ps1 chưa chạy trọn bằng PowerShell trên máy dev (chặn ExecutionPolicy) — các bước tương đương đã chạy tay.
- [x] ERP-DARK (08/12/2026): giao diện tối (Sáng / Tối / Theo máy), màu biểu đồ theo biến CSS.
