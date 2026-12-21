# TASK LOG

## 21/12/2026 — Hành trình đơn trên app điện thoại (người dùng: làm tiếp hành trình đơn trên app)
- App (mobile/): màn chi tiết đơn bán / đơn mua có thẻ **Hành trình đơn hàng** — đơn đang ở bước nào, số bước xong, lý do vướng; chạm mở màn
  `/journey/:id` (OrderJourneyPage): đầu đơn (đề nghị mua, báo giá, nút Mở đơn), dòng "Đơn đang ở bước …", các bước dạng dọc (trạng thái, thanh phần trăm,
  diễn giải, lý do vướng), số lượng từng dòng (chỉ ô có ý nghĩa theo loại đơn và có số), thu / trả tiền, dòng thời gian — chạm chứng từ / lần nhận hoá đơn /
  đơn nguồn / mốc duyệt để mở trong app (lệnh SX, phiếu soạn, phiếu kiểm, giao hàng hiện trường chỉ xem trên web). Dùng API `/orders/{id}/journey` như web,
  không thêm API.
- Sửa lỗi có sẵn: màn chi tiết đơn mua hiện số đề nghị mua gốc thay cho số đơn (đơn mua có `request_no`) — đơn lấy `order_no`.
- Tệp: mobile/lib/features/sales/order_journey_page.dart (mới), approvals/doc_page.dart, router.dart, me/help_page.dart, test/sales_test.dart;
  docs/HUONG_DAN_APP_DIEN_THOAI.md.
- Kiểm thử: flutter analyze sạch; flutter test 14/14 (thêm kiểm số từng dòng theo loại đơn, đường mở mốc, chữ trạng thái); Web ESS dựng bản release, phục vụ
  ở /ess/ + chuyển /api về API dev, Playwright (412 px) trên dữ liệu t391 ui / t392 ui: thẻ Hành trình ở chi tiết đơn bán và đơn mua, màn hành trình đủ
  bước / dòng / thu trả tiền / dòng thời gian, chạm phiếu giao / hoá đơn mua mở đúng chứng từ, số đơn mua hiện DM392 — xem ảnh, không lỗi API. Dữ liệu đã dọn.

## 21/12/2026 — Hành trình đơn mua hàng (người dùng: làm tiếp hành trình cho đơn mua hàng)
- Màn mới Mua hàng › Báo cáo › **Hành trình đơn mua hàng** (purchase/order-journey) — dùng chung màn OrderJourneyScreen (`kind="PO"`): 8 bước
  đề nghị mua → báo giá NCC → đơn → phê duyệt → nhận hàng → kiểm tra chất lượng → hoá đơn → trả tiền. Vướng: NCC giao trễ (quá ngày hàng về chưa nhận đủ),
  đơn huỷ, duyệt bị từ chối / phải duyệt lại, còn hàng không đạt chưa xử lý, quá hạn trả NCC. Hoá đơn mua "hàng về trước, hoá đơn sau" chưa nhận hoá đơn:
  tính đã nhận hàng, chưa tính đã nhận hoá đơn (cột Chờ hoá đơn). Phiếu nhận trên máy kho đang làm ghi kèm ở bước nhận hàng.
  Số từng dòng: đã nhận, nhập trên CT nháp, đã nhận HĐ, chờ hoá đơn, trên HĐ nháp, còn phải nhận. Dòng thời gian: đề nghị, báo giá NCC, lập đơn, gửi / duyệt,
  phiếu nhận máy kho, hoá đơn mua / phiếu nhập / trả lại, nhận hoá đơn (NH), phiếu kiểm, xử lý hàng không đạt (trả NCC…), chi tiền đối trừ đích danh.
  Nút **Hành trình** trên màn Đơn mua hàng (đơn bán / đơn mua theo loại).
- Máy chủ: `OrderJourneyRules.PurchaseStages` + `PurchaseJourneyHead` (Domain/OrderJourney.cs; tách chung `OrderStage / ApprovalStage / PaymentStage`);
  `GET /orders/{id}/journey` trả hành trình đơn mua khi đơn là PO (`kind` trong kết quả), `GET /orders/journey/search?kind=PO`. Trả tiền: `AgingAsync` TK 331
  trên hoá đơn mua đã ghi sổ của đơn + chứng từ NH của lần nhận hoá đơn (tiền thuế). Phiếu kiểm theo chứng từ nhập của đơn; xử lý hàng không đạt lấy qua phiếu kiểm
  (chứng từ trả NCC không gắn đơn → không trừ Đã nhận, như màn Đơn mua hàng). Không đổi CSDL.
- Web: OrderJourneyScreen (nhãn / cột / mở chứng từ theo loại đơn; mốc phiếu kiểm mở Kiểm tra chất lượng, nhận hoá đơn, phiếu máy kho), registry + SCOPED_SCREENS,
  suites (wms dùng chung), screenIcons, ProcessFlow, OrderScreen; hướng dẫn "?" purchase/order-journey, cập nhật mục lục mua hàng, purchase/orders, purchase/order-progress.
- Kiểm thử: OrderJourneyTests thêm 4 (tổng 2104/2104 đạt); t392 (đơn vị T392: đề nghị mua → báo giá NCC → đơn mua cần duyệt (t392gd), NCC trễ → hàng về trước
  hoá đơn sau, mặt hàng phải kiểm: chờ kiểm → không đạt 5 → trả NCC → nhận hoá đơn → hoá đơn mua B quá hạn → chi 500.000 đối trừ đích danh → hoá đơn nháp;
  tìm đơn mua, đề nghị mua / đơn vị khác trả 404) 35/35 đạt; ui/erp-392-shot.js 15/15; tsc -b sạch; guides-check 400/400.

## 21/12/2026 — Hành trình đơn hàng (người dùng: xem đơn đặt hàng đã tới bước nào)
- Màn mới Bán hàng › Báo cáo › **Hành trình đơn hàng** (sales/order-journey): tìm đơn (số đơn, mã / tên khách — 50 đơn mới nhất), xem 8 bước
  báo giá → đơn → phê duyệt → sản xuất → soạn kho → giao hàng → hoá đơn → thu tiền; mỗi bước Xong / Đang làm / Chưa làm / Có vướng / Không áp dụng,
  phần trăm theo giá trị dòng, lý do vướng; "Đơn đang ở bước …"; số lượng từng dòng (đưa vào SX, đã SX, cần soạn, đã soạn, soạn thiếu, đã giao, giao trên
  CT nháp, khách đã nhận, đã lập HĐ, trên HĐ nháp, còn phải giao — cột bước không dùng thì ẩn); thu tiền (HĐ đã ghi sổ, đã thu, còn, quá hạn); dòng thời
  gian (báo giá, lập đơn, gửi / duyệt, lệnh SX + báo hoàn thành, phiếu soạn, phiếu giao, giao cho người giao / khách xác nhận, hoá đơn, HĐĐT, phiếu thu
  đối trừ đích danh) — bấm để mở chứng từ. Nút **Hành trình** (và chuột phải) trên màn Đơn đặt hàng.
- Tham khảo: theo dõi đơn bán theo giai đoạn (xử lý đơn → cung ứng → giao → lập hoá đơn → kế toán, tô đỏ khi vướng) của ERP lớn; theo dõi đã giao /
  đã thu / còn phải thu theo đơn của phần mềm kế toán trong nước.
- Máy chủ: Domain/OrderJourney.cs (`OrderJourneyRules.Stages / Current / Progress / Allocate`), Features/OrderJourneyEndpoints.cs
  (`GET /orders/journey/search`, `GET /orders/{id}/journey`, quyền xem chứng từ, theo phạm vi dữ liệu). Sản xuất lấy theo vụ việc của đơn; thu tiền
  dùng `DebtEndpoints.AgingAsync` (như sổ theo dõi thanh toán hoá đơn). Không đổi CSDL.
- Web: screens/trade/OrderJourneyScreen.tsx, styles/journey.css, registry / suites (dms dùng chung) / screenIcons / ProcessFlow; hướng dẫn "?" sales/order-journey,
  cập nhật hướng dẫn sales (mục lục), sales/orders, sales/order-progress.
- Kiểm thử: OrderJourneyTests 9 (tổng 2100/2100 đạt); t391 (đơn vị T391: báo giá → đơn cần duyệt (người duyệt t391gd) → lệnh SX trễ → giao một phần
  trễ hạn → HĐ từ phiếu giao quá hạn → thu một phần đối trừ đích danh → HĐ nháp; tìm đơn, đơn vị khác / báo giá trả 404) 31/31 đạt;
  ui/erp-391-shot.js 14/14 (nút Hành trình, bước, cột ẩn / hiện, dòng thời gian, mở lệnh SX, tìm đơn, hướng dẫn, 400 px không tràn, không lỗi trang);
  tsc -b sạch; guides-check 399/399.

## 21/12/2026 — Mỗi yêu cầu chỉ giữ một kết nối CSDL (bỏ nốt mục rà soát 20/12)
- Thêm overload nhận kết nối đang giữ thay vì tự mở: `FinancialEndpoints.BuildFinancial(IDbConnection…)` (hợp nhất, thuế TNDN lỗ chuyển),
  `PayrollEmployeeEndpoints.Load(conn…)` (tờ khai TNCN), `DataScopeGuard.OrderInputAsync(ctx, conn…)`, `PeriodEndService.StaleMonthsAsync(conn…)`,
  `TradeService.DeleteManualInTxAsync` (hoàn tác nhập Excel xoá trong giao dịch đang mở), `JobControl.RefreshAsync(held…)`.
- Trả kết nối trước khi gọi hàm tự mở kết nối: báo cáo quản trị từ mẫu, làm mới hoá đơn chờ, kiểm tra báo cáo từ danh mục khoá sổ, xuất Excel báo cáo tự
  thiết kế, gửi duyệt sau khi lưu (nhập chi phí, DMS, lệnh SX, quy trình, trạm, nhập Excel mua bán / chứng từ, đề nghị chi), tích hợp lương / chi phí nhân sự,
  phát hành hoá đơn tự gửi thư, chạy ngay lịch AI / lịch gửi báo cáo, agent (hoá đơn đầu vào hai pha: duyệt trên một kết nối rồi lập chứng từ bằng kết nối
  ngắn), duyệt việc của trợ lý, nhắc CRM, xác nhận tiền thu DMS, điều khiển tác vụ nền.
- Không giữ kết nối trong lúc chờ AI / dịch vụ ngoài: trợ lý (chat, nhận định), hỏi hướng dẫn, phân tích lỗi, đọc hoá đơn bằng ảnh, thử AI CLI — ghi
  `ai_usage` bằng `AiGateway.LogAsync(Db…)` mở kết nối ngắn.
- Duyệt việc của agent: bỏ khoá advisory theo phiên (buộc giữ kết nối suốt lúc chạy) → bảng thuê `app_leases` (migration 321) qua `Lease.TryAcquireAsync`.
- Kiểm thử: dựng API với `Maximum Pool Size=1;Timeout=15` trên bản sao CSDL, chạy lại các kịch bản đụng chỗ sửa (t038–t390, ~50 kịch bản) — hết lỗi
  cạn kết nối (thêm 6 chỗ tìm ra khi chạy: phát hành hoá đơn tự gửi thư, chạy ngay lịch AI, duyệt việc agent, chạy ngay lịch gửi báo cáo, điều khiển tác
  vụ nền, xác nhận tiền thu DMS). t237 / t273 / t307 BAD do môi trường thử (không có tệp sao lưu, cấu hình quảng cáo / hộp thư của CSDL nhân bản),
  không do kết nối. dotnet test 2092/2092 đạt.

## 20/12/2026 — Phát hành 8f6b4344 (erp.canhbuomdo.com)
- Gói dựng từ bản xuất sạch của commit: API linux-x64, web, Web ESS (web/ess, Flutter --base-href /ess/); 2092/2092 test máy chủ đạt.
- Máy chủ: sao lưu, chạy thử 320_push_devices trên bản sao CSDL, sao lưu trước khi chuyển, chuyển bản, kiểm web / tài sản / api/ping;
  thêm khối nginx location /ess/ vào khối 443 (trước location /), kiểm /ess/ khớp bản phát hành, canvaskit.wasm application/wasm, no-cache,
  header bảo vệ — lỗi thì trả cấu hình nginx cũ. Kết quả DEPLOY_OK, NGINX_ESS_OK; schema 320_push_devices.
- Thông báo đẩy chỉ chạy khi máy chủ có cấu hình Firebase (chưa đặt — app vẫn dùng bình thường, không nhận thông báo).

## 20/12/2026 — App điện thoại đợt 2 (4/4): gộp trang hiện trường
- Chức năng › nhóm **Hiện trường** (features/field/): Bán hàng hiện trường (/#/ban — quyền dms.field hoặc dms.deliver), Kho — máy cầm tay (/#/kho),
  Trạm sản xuất (/#/xuong) — kho / xưởng gắn mã máy / mã trạm do quản trị cấp (thiết kế sẵn của web), hiện cho voucher.view như màn web mở chúng.
  Ẩn khi đơn vị tắt phân hệ: /data-scope/me + cùng quy tắc screenHidden của web (màn sales/dms-setup, inventory/wms-setup, costing/shopfloor).
- Đăng nhập một lần: ghi phiên của app theo dạng web (localStorage "erp.session": token của app + user / companies từ /auth/me, companyId) — cùng token
  nên cùng phiên, chính sách mặc định "một phiên mỗi tài khoản" (login_policy.single_session) không đá phiên app; không có token trên địa chỉ trang.
  App cài đặt: webview_flutter — trang tạm loadHtmlString ở `<máy chủ>/app-handoff` ghi phiên rồi location.replace sang /#/ban (trang tạm ở "/" thì
  chỉ đổi # → không nạp trang); chỉ cho điều hướng trong máy chủ ERP, liên kết khác mở bằng ứng dụng của máy; Android: xin quyền vị trí
  (setGeolocationPermissionsPromptCallbacks + permission_handler), máy ảnh cho getUserMedia (onPermissionRequest), ô chọn tệp → image_picker;
  iPhone: hệ thống tự hỏi (thêm NSLocationWhenInUseUsageDescription). Web ESS: mở thẻ mới ngay lúc bấm rồi ghi phiên, chuyển thẻ (bị chặn thì mở tại chỗ).
- AndroidManifest thêm ACCESS_FINE/COARSE_LOCATION, CAMERA (uses-feature không bắt buộc); permission_handler giữ bản 12 (bản 13 đòi SDK 37).
- Kiểm thử: flutter analyze sạch; flutter test 13/13 (thêm quy tắc ẩn theo phân hệ, quyền hiện nhóm Hiện trường); build web, build apk --debug được.
  Web ESS (máy chủ thử phục vụ web/dist ở / và ESS ở /ess/ như nginx): bấm Bán hàng hiện trường → thẻ mới vào thẳng trang bán hàng đã đăng nhập
  (localStorage có user admin, đơn vị đủ start_date), kho / xưởng hiện màn gắn mã; thẻ ESS vẫn đăng nhập; không lỗi console. Máy ảo Android
  (Medium_Phone, API dev qua 10.0.2.2, tạm cho http ở manifest debug — đã hoàn lại): đăng nhập app → Bán hàng hiện trường mở trong app đã đăng nhập,
  Kho hiện màn gắn mã, nút ✕ / Back về lưới Chức năng, app vẫn còn phiên. Chưa thử được vào điểm bán (GPS) và quét mã bằng máy ảnh vì tài khoản
  thử chưa được giao tuyến / chưa có mã máy; iPhone chưa thử (cần Mac).

## 20/12/2026 — App điện thoại đợt 2 (3/4): Mua hàng, tạm ứng
- Chức năng › nhóm **Mua hàng, tạm ứng**: Lập đề nghị mua (dùng lại order_form_page.dart kind PR — người đề nghị chọn trong danh sách nhân viên, máy chủ vốn
  bắt buộc is_employee), Đề nghị mua hàng / Đơn mua hàng (orders_page.dart; OrderTile có tiến độ theo loại như cột web: PR "Đã đặt mua" = purchased_qty,
  PO "Đã nhận hoá đơn" = invoiced_qty; PO không có nút lập — lập ở web từ đề nghị / báo giá NCC), Đề nghị tạm ứng, Tạm ứng của tôi.
- Đề nghị tạm ứng: request_form_page.dart chế độ `advance` (openAdvanceRequestForm) — đề nghị chi, chỉ chọn TK 141…, điền sẵn khi có đúng một TK chi tiết 141
  (như phiếu chi tạm ứng trên web), bắt buộc chọn nhân viên. Tiêu đề form: chỉ "Sửa đề nghị" khi có id. PartnerPickerSheet thêm `employees`.
- Tạm ứng của tôi (features/purchase/advances_page.dart, /apps/advances): ERP chưa gắn user ↔ nhân viên nên "của tôi" = nhân viên trong các đề nghị chi TK 141
  do chính user lập; mỗi người số còn phải hoàn ứng / quá hạn / từng khoản theo DebtEndpoints.AgingAsync("141") (cùng số màn Theo dõi tạm ứng web, hạn hoàn
  ứng theo phiếu hoặc Tuỳ chọn đơn vị); chạm khoản → phiếu chi để "Thêm ảnh" chứng từ chi; giấy thanh toán 04-TT vẫn do kế toán lập trên web.
- API: /mobile/partners thêm `employee=true` và trả `is_employee`; mới GET /mobile/my-advances (quyền voucher.view).
- Kiểm thử: flutter analyze sạch; flutter test 11/11 (thêm tiến độ PR / PO, màn Tạm ứng của tôi có / không dữ liệu); dotnet test lọc Mobile / Advance /
  CashRequest 35/35; API: partners?employee=true chỉ trả NV001; my-advances khớp /advances (NV001 còn 5.000.000, quá hạn 3.000.000, 36 ngày).
  Web ESS: lập đề nghị mua → PR26120001, lập đề nghị tạm ứng → DNC26120005 (TK 141 tự điền), màn Tạm ứng của tôi, mở phiếu chi; không lỗi console
  (trừ 404 sẵn có khi màn chi tiết thử /trade-vouchers trước /vouchers). Dữ liệu thử thêm vào erp_dev: PR26120001, DNC26120005 (đã gửi duyệt),
  phiếu chi tạm ứng PC26100001 (3.000.000, 15/10) và PC26120001 (2.000.000, 10/12) cho NV001.

## 20/12/2026 — App điện thoại đợt 2 (2/4): Bán hàng
- Chức năng › nhóm **Bán hàng**: Lập báo giá, Lập đơn bán (features/sales/order_form_page.dart — dùng chung cho đề nghị mua ở phần sau), Báo giá, Đơn bán hàng
  (orders_page.dart: 30 / 90 ngày / 1 năm, lọc trạng thái, tìm; đơn bán có tiến độ đã giao / đã lập hoá đơn), Hoá đơn điện tử (einvoices_page.dart: theo tháng,
  "Cần xử lý", xem PDF, gửi lại email — quyền einvoice.issue), Khách hàng (màn tra cứu đối tượng, chạm thẻ → customer_page.dart: gọi / nhắn tin / chỉ đường /
  email qua url_launcher; phải thu, quá hạn, doanh thu 12 tháng; báo giá, đơn bán, hoá đơn 12 tháng; lập báo giá / đơn cho khách).
- Form đơn: giá hỏi /prices/lookup (bảng giá bán theo khách, số lượng, ngày — như form web), không có thì giá danh mục; sửa tay giá thì không hỏi lại;
  chiết khấu %, thuế suất theo danh mục; lưu POST /orders (nháp / đang thực hiện) — máy chủ tính lại tiền, kiểm hạn mức nợ, ngân sách khuyến mại.
  Lưu xong mở /doc/order/id (gửi duyệt nếu có quy trình). Không đặt sẵn hạn hiệu lực báo giá (web cũng không).
- Màn chi tiết đơn: trạng thái tiếng Việt (Nháp / Đang thực hiện / Hoàn thành / Đã huỷ), ngày giao, hiệu lực, lập từ / đã lên đơn, đã giao / đã lập HĐ từng dòng.
- API: GET /orders và GET /einvoices thêm lọc `partnerId`; mới /mobile/pick-items (chọn hàng khi lập đơn: giá bán, giá mua, thuế suất, tồn — quyền lập chứng từ
  hoặc xem danh mục), /mobile/partners/{id} (hồ sơ; công nợ, quá hạn theo tuổi nợ, doanh thu thuần 12 tháng khi có quyền xem báo cáo).
- Kiểm thử: flutter analyze sạch; flutter test 8/8 (thêm tính tiền dòng hàng, trạng thái, liên kết gọi / bản đồ); dotnet test lọc Order / EInvoice / Mobile /
  Dashboard 219/219; Web ESS: lập báo giá cho KH001 trên giao diện (chọn khách, tìm TP-BO, lưu) → QT26120001 trong CSDL dev, danh sách báo giá, hồ sơ khách,
  hoá đơn điện tử + bảng chi tiết, không lỗi console. CSDL dev không có hoá đơn đã phát hành nên chưa thử thật xem PDF / gửi lại email.

## 20/12/2026 — App điện thoại đợt 2 (1/4): thẻ Báo cáo nhanh cho lãnh đạo
- Thẻ mới **Báo cáo** (chỉ hiện khi có quyền report.view; shell.dart ánh xạ thẻ hiện ra ↔ nhánh router): chọn kỳ Ngày / Tuần / Tháng / Quý / Năm, lùi / tới,
  chọn ngày (features/reports/period.dart, period_bar.dart; kỳ chứa hôm nay tính tới hôm nay). Dùng lại API báo cáo có sẵn, không thêm logic số liệu mới:
  sales-dashboard / purchase-dashboard (doanh thu thuần, giá vốn, top 10, tuổi nợ 131 / 331), financial B02, cash-balances, cash-daily, debt-aging.
- Màn: tổng quan (4 ô: doanh thu bán hàng, lãi gộp + biên, tiền hiện có, phải thu quá hạn; biểu đồ doanh thu – giá vốn ngày / tuần / 12 tháng chạm cột xem số;
  B02 tóm tắt so cùng kỳ; tồn quỹ; phải thu / phải trả thanh tuổi nợ; top khách / mặt hàng), chi tiết /reports/pl (đủ chỉ tiêu B02), /reports/cash
  (từng TK tiền + tồn từng ngày), /reports/debt/131|331 (đối tượng theo số quá hạn, lọc, tìm, chạm xem chứng từ còn nợ), /reports/top/customers|items.
  Chức năng có nhóm Báo cáo (5 lối vào). Biểu đồ tự vẽ (charts.dart), không thêm thư viện.
- API: /reports/sales-dashboard và /reports/purchase-dashboard trả thêm `days` (doanh thu thuần / giá vốn từng ngày trong kỳ, tối đa 366 ngày cuối kỳ) — cùng
  định nghĩa với `months`; web không đổi.
- Kiểm thử: flutter analyze sạch; flutter test 6/6 (thêm kỳ báo cáo, màn tuổi nợ với dữ liệu mẫu — CSDL dev không có công nợ mở —, màn B02);
  API: tổng `days` năm 2026 = tổng `months` (66,41 tỷ); Web ESS chụp tổng quan tháng / quý / năm, B02, tồn quỹ, công nợ, top, lưới Chức năng, màn rộng 1280 px,
  không lỗi console.

## 20/12/2026 — App điện thoại: giao diện mới "dải màu thương hiệu", thẻ Chức năng
- Người dùng: "ít chức năng quá, giao diện chưa đẹp và đầy đủ" → chọn đợt 2 đủ 4 nhóm (báo cáo nhanh, bán hàng, mua hàng + tạm ứng, gộp app hiện trường)
  và kiểu giao diện "dải màu thương hiệu". Phần này: giao diện + khung điều hướng (các nhóm chức năng làm ở commit sau).
- mobile/lib/core/ui.dart: Brand (màu), BrandHeader, Panel (thẻ trắng bo 16), IconDot, QuickAction, GroupTitle, SkeletonList (khung chờ), EmptyState, AmountText
  (thu xanh / chi đỏ), docVisual (biểu tượng + màu theo loại chứng từ), greeting, initials; format.dart compactMoney (63,96 tỷ · 150 tr). Chủ đề: nền xám ấm,
  thẻ trắng, ô nhập nền trắng bo 12, nút cao 48, thanh dưới trắng.
- Thanh dưới: Trang chủ · Duyệt · Chức năng · Tôi. features/hub: registry.dart (danh mục chức năng theo nhóm + quyền, dùng cho lưới và lối tắt trang chủ),
  hub_page.dart (lưới). Đề nghị / Công nợ / Tồn kho chuyển vào /apps/requests, /apps/partners, /apps/items.
- Màn làm lại: trang chủ (dải thương hiệu có lời chào, đơn vị bấm để đổi, chuông; 4 ô số dư nổi; lối tắt; cột doanh thu / chi phí 6 tháng; việc cần làm),
  đăng nhập, danh sách duyệt / đề nghị (biểu tượng theo loại, số tiền màu), chi tiết chứng từ (thẻ tóm tắt số tiền lớn, các cấp duyệt dạng bước, tệp đính kèm),
  form đề nghị (khối số tiền lớn, nút lưu cố định dưới, mở toàn màn che thanh dưới, bỏ số đếm đè lên ô ngày), tra cứu, Tôi, thông báo, chọn đơn vị.
- Hướng dẫn trong app + docs/HUONG_DAN_APP_DIEN_THOAI.md theo điều hướng mới.
- Kiểm thử: flutter analyze sạch; flutter test 3/3 (thêm số gọn, lời chào); Web ESS chụp 14 màn khổ 390 px + 1280 px, không lỗi console.

## 20/12/2026 — Web ESS mở qua http trong mạng nội bộ đăng nhập được
- Lỗi: Web ESS mở bằng `http://<IP máy>` (không phải localhost / HTTPS) không đăng nhập được — thư viện lưu phiên trên web cần mã hoá của trình duyệt,
  chỉ có ở kết nối an toàn, nên báo lỗi khi lưu phiên / đọc mã tin cậy máy.
- Sửa mobile/lib/core/session.dart: đọc / ghi / xoá bộ nhớ an toàn qua `_read` / `_write` / `_delete` bỏ qua lỗi — không lưu được thì phiên chỉ giữ trong bộ nhớ,
  tải lại trang đăng nhập lại. Ghi chú vào docs/HUONG_DAN_APP_DIEN_THOAI.md.
- Kiểm thử: flutter analyze sạch; Playwright mở `http://192.168.1.16:5295/ess/` (isSecureContext = false) khổ điện thoại: đăng nhập admin, thẻ Duyệt hiện 5 đề nghị chờ duyệt, không lỗi console.

## 20/12/2026 — App điện thoại ERP (3/3): đóng gói Web ESS vào bản phát hành
- deploy/build.ps1: dựng Web ESS (`mobile/`, `--base-href /ess/ --no-web-resources-cdn`) chép vào gói `web/ess`; tìm `flutter` trong PATH hoặc `C:/src/flutter`;
  không có Flutter thì cảnh báo và đóng gói không có /ess/, `-RequireEss` thì dừng. Tệp thêm BOM UTF-8 — Windows PowerShell 5.1 đọc tệp không BOM theo bảng mã
  ANSI nên trước nay `powershell -File deploy/build.ps1` lỗi cú pháp ở chuỗi tiếng Việt.
- deploy/nginx-erp.conf: khối `location /ess/` (header bảo vệ, no-cache, X-Robots-Tag, về `/ess/index.html`), `.wasm` trả `application/wasm`.
  deploy/README.md mục 4: bước thêm tay khối này cho máy chủ đã cài (certbot đã sửa cấu hình nên bản cập nhật không ghi đè).
- TODO_AI: đánh dấu xong việc thêm header bảo vệ nginx trên máy chủ (đã làm khi phát hành 3828e931); thêm việc thêm khối /ess/ khi phát hành bản có Web ESS.
- Kiểm thử: `powershell -ExecutionPolicy Bypass -File deploy/build.ps1 -SkipTests -RequireEss -Out C:/temp/erp-pkgtest` đạt, gói có `web/ess` (59 tệp) và
  nginx-erp.conf mới. Không có nginx trên máy dev để chạy `nginx -t` — kiểm trên máy chủ khi cập nhật.

## 20/12/2026 — App điện thoại ERP (2/3): app Flutter Android / iOS / Web ESS (mobile/)
- Không đổi CSDL. Thư mục `mobile/` (Flutter, gói `vn.canhbuomdo.erp`): Riverpod 3, go_router, Dio; đăng nhập tài khoản ERP đủ bước (mật khẩu, 2 lớp: ứng dụng
  xác thực / email / mã khôi phục, đăng ký 2 lớp bắt buộc, đổi mật khẩu bắt buộc, tin cậy máy), phiên giữ ở bộ nhớ an toàn, mã máy cố định (`X-Erp-Device`),
  401 → về đăng nhập; chọn / đổi đơn vị.
- 5 thẻ: Tổng quan (`/reports/dashboard`, `/todo`, chuông `/notifications`), Duyệt (chờ tôi / tôi đã gửi, duyệt / từ chối từng cái hoặc giữ lâu chọn nhiều,
  rút lại, xem chứng từ — đề nghị thu chi, đơn hàng, chứng từ mua bán có dòng hàng, chứng từ kế toán —, tệp đính kèm xem ảnh / mở tệp, uỷ quyền khi vắng),
  Đề nghị (của tôi / cả đơn vị, lập đề nghị chi / thu: số tiền, lý do, đối tượng, TK đối ứng, chụp / chọn ảnh đính kèm, lưu nháp hoặc gửi duyệt, sửa đề nghị
  nháp / bị từ chối), Tra cứu (công nợ, tồn kho + giá theo bảng giá), Tôi (đơn vị, uỷ quyền, khoá vân tay / khuôn mặt, thông báo đẩy, hướng dẫn, đăng xuất).
- Thông báo đẩy: firebase_messaging cấu hình bằng `--dart-define FIREBASE_*` (không có tệp cấu hình Firebase trong repo; thiếu thì app chạy đủ, chỉ không đẩy);
  đăng ký `/push/devices`, đăng xuất gỡ; bấm thông báo → tự đổi đơn vị rồi mở đúng chứng từ. Màn rộng ≥ 840 px dùng thanh điều hướng bên trái.
- Web ESS = cùng mã dựng web (`--base-href /ess/ --no-web-resources-cdn`), đường dẫn dạng `/ess/#/...`, không tải gì từ máy chủ ngoài (phông Roboto đi kèm).
- Hướng dẫn: trong app Tôi › Hướng dẫn sử dụng (`features/me/help_page.dart`) + docs/HUONG_DAN_APP_DIEN_THOAI.md; dựng / khoá ký / Firebase: mobile/README.md;
  iOS dựng trên Mac đám mây: codemagic.yaml (erp-ios-verify, erp-ios-testflight). Biểu tượng sinh bằng `tool/make_icons.py` (logo nguồn 128 px — cần ảnh 1024 px).
- Lỗi tìm ra khi thử và đã sửa: Back trình duyệt sau khi lưu đề nghị quay về form trống (form chuyển sang hộp thoại toàn màn, không ghi lịch sử);
  `/todo` trả `{date, items}`; đăng xuất lỗi null ở màn Tôi (mọi màn chặn phiên null); số tiền lặp ở việc cần làm; mở chứng từ bằng địa chỉ trực tiếp không có nút về.
  Android: Kotlin không đóng được bộ nhớ đệm tăng dần khi dự án và thư viện khác ổ đĩa → `kotlin.incremental=false`.
- Kiểm thử: flutter analyze sạch; flutter test 2/2; `flutter build apk --debug` và `--release` (58,7 MB) đạt; Web ESS phục vụ ở /ess/ + API bản sao CSDL:
  Playwright 16/16 bước (đăng nhập, danh sách duyệt, mở đề nghị, duyệt, lập đề nghị 2.750.000 + chọn NCC002 + chụp ảnh + gửi duyệt → "Chờ duyệt" có tệp,
  xem ảnh + Back về danh sách, tra cứu công nợ / mặt hàng TP-BAN, Tôi, Hướng dẫn, Tổng quan không lỗi, màn rộng 1280, đăng xuất), không lỗi console;
  chứng từ NK có dòng hàng và BN bút toán hiện đúng. iOS chưa dựng (máy Windows).

## 20/12/2026 — App điện thoại ERP (1/3): phía máy chủ — thông báo đẩy, tra cứu nhanh (320)
- Người dùng: "viết Flutter giúp mình — iOS, Android và Web ESS"; chọn app ERP riêng (thư mục mobile/), Web ESS cùng mã Flutter, đợt 1 = duyệt chứng từ,
  việc cần làm + tổng quan, lập đề nghị + chụp chứng từ, tra cứu nhanh; Firebase riêng cho ERP (người dùng tạo dự án, đưa khoá).
- CSDL 320_push_devices: bảng `push_devices` (user, token duy nhất, android / ios, phiên bản app, tên máy, last_seen).
- API: MobileEndpoints — `POST /push/devices` (đăng ký; cùng mã máy đăng nhập người khác thì chuyển chủ; giữ 10 máy / người), `POST /push/devices/remove`
  (đăng xuất); `GET /mobile/partners?q=` (công nợ 131 / 331 tới hôm nay như ô Tổng quan — số dư chỉ hiện khi có quyền xem báo cáo, chỉ xem danh mục thì chỉ thấy
  tên để chọn), `GET /mobile/items?q=` (tồn theo kho tới hôm nay + giá bán danh mục; mã vạch khớp đúng). `GET /cash-requests` thêm `id`, `mine`.
- Infrastructure/PushSender: hàng đợi nền (Channel 5000), FCM HTTP v1 (JWT RS256 ký bằng khoá tài khoản dịch vụ → access token, giữ tới gần hết hạn);
  chỉ gửi cho người còn hoạt động và còn được vào đơn vị; Firebase báo mã chết (UNREGISTERED / 404 / mã sai) → xoá máy. Cấu hình `Push:FcmServiceAccountFile`
  (không có → tắt, không lỗi), `Push:FcmEndpoint` chỉ để thử.
- ApprovalEndpoints.NotifyAsync / NotifyBatchAsync: ngoài thư, đẩy thông báo — chờ duyệt → người duyệt cấp hiện tại (kể cả người được uỷ quyền),
  xong / từ chối → người gửi (kèm ghi chú); gửi duyệt hàng loạt → mỗi người một thông báo gộp. Thông báo kèm company_id, request_id, doc_kind / doc_id để app mở thẳng.
  Đẩy không phụ thuộc đơn vị có bật gửi thư.
- Kiểm thử: dotnet test 2092/2092 (PushTests 13: đọc khoá, ký JWT kiểm bằng khoá công khai, thân tin, nhận biết mã chết, chuỗi tìm). Chạy thật trên bản sao
  erp_dev + máy chủ FCM giả: đăng ký 3 máy, chặn mã ngắn / nền tảng web / chưa đăng nhập; lập + gửi duyệt đề nghị chi → đủ 2 máy người duyệt, đúng khoá
  truy cập, đường dẫn, tiêu đề "DNC… chờ bạn duyệt"; duyệt → người gửi nhận "đã được duyệt — Đồng ý"; máy chết bị xoá; tra cứu khớp số dư màn Tổng quan.

## 20/12/2026 — Đ6: Điều hành xưởng gom thẻ theo nhóm
- Không đổi CSDL. Web: ShopfloorScreen — `GROUPS` (mon / cat / conn), hàng nhóm `sf-groups` (`sf-grp-<nhóm>`, role tablist / tab) + hàng thẻ của nhóm `sf-tabs` (giữ `sf-tab-<thẻ>`); bấm nhóm khác mở thẻ đầu của nhóm; app.css `.seg-group`. Hướng dẫn costing/shopfloor (Danh mục › Công nhân…, đoạn giới thiệu nhóm), các chỗ "[[costing/shopfloor]], thẻ …" ở costing.ts, assets.ts.
- Kịch bản: ui/erp-342, 343, 344, 348, 361, 362, 366 bấm `sf-grp-…` trước `sf-tab-…`.
- Kiểm thử: tsc; guides-check 398/398; trình duyệt 1366: nhóm + thẻ một dòng (mọi nút cao 27 px), chuyển Danh mục › Công nhân, Kết nối › Kết nối máy, Giám sát › Đo tại trạm, Danh mục › Khuôn đúng; không lỗi console.

## 20/12/2026 — Đ5: nhãn ô nhập trong bảng, vùng cuộn nhận Tab
- Không đổi CSDL. Web: inputs.tsx — `MoneyInput`, `Combo` thêm `ariaLabel`; nhãn ở CashCountScreen, PeriodEndScreens (CostingScreen), CostingExtraScreens (MaterialPlan), CrmPipelineScreens (theo tiêu đề cột: Thứ tự, Tên giai đoạn, Xác suất %, Màu, Cảnh báo đứng yên (ngày)), AiMyMachineScreen; `tabIndex={0} role="region" aria-label` cho `.page-pad fs-page` (PeriodEndScreens ×3, CombinedFinancialScreen), CitAnnualScreen, ErrorLogScreen, `.cf-table-wrap`, `.kanban`.
- Kiểm thử: tsc; axe-core 4 (WCAG 2.0 A/AA + 2.1 AA, trừ tương phản đã đo riêng) trên 388 màn 1366×768: trước 16 màn (10 scrollable-region-focusable, 5 label, 1 textarea), sau 0.

## 20/12/2026 — Đ4: chữ tối thiểu 12 px
- Không đổi CSDL. Web: app.css — 19 lớp 10–11,5 px lên 12 px (.rail-btn, .side-group-title, .app-footer, .top-menu-sec, .top-menu-who span, .badge, .tag, .suite-tag, .combo-sub, .acc-hint, .kpi-unit, .palette-count, .palette-foot, .progress b, .att-size, .rc-item .badge, .hc-drag small, .hc-src, .hc-tools), `.side-text small` 12 px, `small { font-size: max(12px, 0.83em) }`, .side-count và .cf-bar small 11 px; nút phân hệ lề 3 px ("Tổng quan" một dòng); plan.css .sb-load, .sb-op-sub 12 px, .sb-ot 11 px.
- Tự chốt: không thêm tuỳ chọn "Cỡ chữ lớn" — thanh Cỡ hiển thị (80–150%) đã làm việc này; giữ cỡ nhỏ cho số trong vòng tròn, phím tắt (kbd), chữ cái ảnh đại diện, núm thanh cuộn, nhãn trục biểu đồ, lịch xưởng dạng thanh.
- Kiểm thử: đo 388 màn 1366×768 — chữ dưới 12 px trung bình 8,8 chỗ / màn, chỉ còn số đếm, kbd, chữ cái ảnh đại diện, núm cuộn (trước: small 10,8 px ở 250 chỗ, nhãn menu 11 px); thanh công cụ một dòng vẫn 231 màn, không màn nào nhiều dòng hơn; thanh phân hệ chỉ "Khách hàng (CRM)", "Phân tích tài chính" hai dòng như cũ.

## 20/12/2026 — Đ3: thanh công cụ ít xuống dòng ở 1366 px
- Người dùng: "tiếp, xong hết push và deploy 1 lần" — làm tiếp Đ3–Đ6 rồi push, deploy một lần. Không đổi CSDL.
- Đo: script mở 388 màn 1366×768 (menu trái mở), đếm số dòng của `.screen .toolbar` theo nút / ô nhập. Trước: 158 màn ≥ 2 dòng, 1 dòng 181; nút rớt một mình phổ biến nhất là Mẫu (50 màn báo cáo) và nút làm tươi.
- Web: ReportFrame — Mẫu thành `btn btn-icon` (aria-label "Mẫu điều kiện lọc", aria-haspopup / expanded), "Số liệu tại lúc" còn HH:mm + title đủ + chữ `.sr-only`; ReportEngineScreen — Tệp xuất, Hẹn giờ gửi vào menu ⋯ (`report-more`, role menu / menuitem, `rsch-open` giữ trên mục menu); app.css `.btn-icon`, `.sr-only`, `@media (1101–1440 px)` menu trái 256 px (trước 284), `.toolbar .btn` lề 10 px. Hướng dẫn 7 tệp guides: chỗ nói nút Mẫu, Tệp xuất, Hẹn giờ gửi.
- Tự chốt: không tự thu gọn menu trái dưới 1440 px (đổi thói quen điều hướng); nút làm tươi vốn đã là biểu tượng, chỉ rớt vì thanh dư vài px nên xử lý bằng thu lề. Còn 108 màn ≥ 2 dòng — phần lớn báo cáo nhiều ô lọc, thanh 2 dòng là hợp lý.
- Kịch bản: ui/erp-243 (Tệp xuất qua ⋯), 244 (Hẹn giờ gửi qua ⋯), 245 (báo cáo tự thiết kế không có ⋯).
- Kiểm thử: tsc; guides-check 398/398; đo lại 388 màn: 1 dòng 231, ≥ 2 dòng 108, không màn nào nhiều dòng hơn trước; trình duyệt sales/sales-analysis: ⋯ mở, Hẹn giờ gửi mở hộp thoại, Mẫu mở menu mẫu, giờ số liệu 14:11 + title đủ; không lỗi console.

## 20/12/2026 — Đ1: web chính trên điện thoại (menu ngăn kéo ☰)
- Người dùng chọn làm Đ1 trước, theo hướng (a) đã đề xuất. Không đổi CSDL.
- Web: Shell.tsx — state `navOpen`, nút `.top-burger` (data-testid nav-burger, aria-expanded / aria-controls side-menu) đầu thanh trên, lớp `.app.nav-open`, nền mờ `.nav-backdrop`; menu trái hiện khi `!collapsed || navOpen`; bấm liên kết trong menu, đổi màn, Esc, nới rộng quá 900 px đều đóng; nút ‹ ở đầu menu đóng ngăn kéo thay vì thu gọn; nút chọn phân hệ lặp lại trong menu (`.nav-suites`); chip đơn vị / tài khoản / đề xuất AI có `.top-chip-text` và aria-label. app.css: khối `@media (max-width: 900px)`.
- Tự chốt: ngưỡng 900 px chứ không 760 px như đề xuất — ở 761–900 px (iPad dọc 768 / 820) thanh trên đã tràn sẵn (839 px); ngăn kéo rộng tối đa 284 px, chừa ≥ 48 px nền mờ để chạm đóng; dưới 900 px không dùng trạng thái thu gọn menu (nút "Mở menu" ở dòng tiêu đề ẩn); hộp thoại thêm `grid-template-columns: minmax(0, 1fr)` ở màn hẹp (trước tràn phải 2 px, nút cuối bị cắt).
- Kiểm thử: tsc; guides-check 398/398; trình duyệt 390×844 và 360×844 (cảm ứng): Tổng quan, Phiếu thu (danh sách + hộp thoại Thêm), Phê duyệt chứng từ, menu tài khoản, bảng thông báo — không tràn ngang, nội dung rộng hết màn (trước 82 px); ☰ mở, chọn Tiền › Phiếu thu tự đóng, chạm nền mờ đóng, nút ‹ đóng, chọn DMS trong menu lọc đúng; giao diện tối; 1366 / 1000 / 901 px không đổi (không ☰, thu gọn / mở menu như cũ); 900 / 768 px dùng ngăn kéo; không lỗi console. Kịch bản ui/ cũ chạy ở màn rộng (089 chụp cắt 520 px trên khung 1600, 292 bảng thông báo 390 px vẫn trong màn).

## 20/12/2026 — Đ2: ô chọn tháng kiểu Việt dùng chung
- Người dùng chọn làm Đ1, Đ2 trước (đề xuất sau UAT giao diện). Không đổi CSDL.
- Web: components/inputs.tsx thêm `MonthInput` (hai select Tháng 01–12 / Năm hiện tại −10…+2, `min` chặn tháng trước, nhãn đọc màn hình, `testId`), app.css `.month-input`. Thay 6 `input type=month` ở AdvanceScreen, WorkerOutputScreen, EInvoiceErrorListScreen, GeneralScreens (Đánh lại số: rn-from, rn-to), CloseChecklistScreen; nhãn bọc hai ô đổi từ <label> sang <span>/<div>.
- Kịch bản giao diện: ui/erp-088, 136, 210, 343, 361 chọn tháng bằng `selectOption` trên hai ô; erp-136 chọn loại chứng từ bằng `.toolbar label.tb-field select`. erp-304 không đổi (nhánh `input[type=month]` ở costing/run có điều kiện, màn đó không dùng ô tháng).
- Kiểm thử: tsc; guides-check 398/398; trình duyệt locale en-US: cả 5 màn hiện 03/2026, đổi tháng gọi lại API đúng tháng (/shopfloor/output?from=2026-03-01, /advances/payroll-deductions?year=2026&month=3), Đánh lại số Từ 05 → đến tự thành 05, tháng 01–04/2026 ở "đến" bị khoá; không còn input type=month, không lỗi console.

## 20/12/2026 — Thanh trượt cỡ hiển thị (phóng trang) trong menu người dùng
- Người dùng: thêm thanh trượt zoom trong menu người dùng (ảnh), mặc định 100%, để phóng trang. Không đổi CSDL.
- Web: lib/theme.ts (`zoomPref`, `applyZoom`, `setZoomPref`, `pageZoom`, `pageRect`, `viewW`, `viewH`), public/theme-init.js (áp trước khi tải), components/ZoomSlider.tsx (mới), Shell (mục Cỡ hiển thị), app.css; CSS `zoom` trên <html>, biến `--z`. 86 chỗ vw / vh đổi thành `calc(N / var(--z, 1))` (37 tệp) để hộp thoại, vùng cuộn không tràn khi phóng; toạ độ chuột / khung phần tử chia hệ số phóng ở ô xổ (inputs), menu chuột phải + kéo cột (DataGrid), hộp chat (useFloatingChat, useChatResize), bảng xếp ca (ShiftBoard), bản đồ (TileMap). Hướng dẫn overview: mục Lưu ý.
- Tự chốt: 80–150%, bước 10; áp khi thả thanh trượt (áp lúc đang kéo thì chính thanh trượt phóng theo, con trỏ lệch); lưu theo máy (localStorage) như giao diện sáng / tối; ứng dụng xưởng / kho / bán hàng không áp.
- Kiểm thử: tsc; guides-check 398/398; trình duyệt 80% và 130%: ô xổ sát ô nhập, hộp thoại trong khung, menu chuột phải trong khung, kéo hộp chat -300/-200 đúng -300/-200, kéo cột +100 đúng +100, tải lại giữ cỡ, /#/ban không áp.

## 20/12/2026 — UAT giao diện, trải nghiệm toàn hệ thống
- Người dùng: "bạn là Senior Manager, UAT UI/UX giúp mình toàn bộ". Báo cáo, đề xuất Đ1–Đ6: [docs/UAT_UIUX_20261220.md](docs/UAT_UIUX_20261220.md).
- Cách làm: mở 388 màn sáng + tối 1366×768 và 3 ứng dụng di động 390×844, đo lỗi trang / API, tràn, chữ cắt, mục bấm nhỏ, nút không tên, axe-core WCAG 2.1 AA; xem ảnh từng màn; thử mở phiếu thu, hoá đơn, B01, phê duyệt. CSDL bản sao, không đổi CSDL.
- Web: styles/theme.css + lib/theme.ts (`--primary-text`, nền nút chính tối), app.css (`.grid-table`, `.tb-range`, chân trang, nút trợ giúp, liên kết trong đoạn), AppFooter, DataGrid (vị trí chữ Tổng cộng), HelpChatBox / useFloatingChat, inputs (ô ngày gốc ẩn), ui (spinner), PeriodEndScreens (B01 ghi chú), FxLedgerScreen, LegalScreens, CashForecastScreen; 30 màn gộp cặp ngày; 9 tệp nút Tải lại; 15 tệp nhãn ô chọn.
- Kiểm thử: tsc; guides-check 398/398; tương phản 78 màn mẫu sáng / tối 0 lỗi (trước 297 / 134 chỗ); ui/erp-181 đạt. Chạy lại 388 màn × sáng / tối sau sửa: không lỗi trang / API, không tràn, 0 nút không tên, 0 ô chọn thiếu nhãn, tương phản 0 (màn Phân quyền báo cáo tối sửa nốt `.ih-warn`); còn ô nhập trong bảng sửa trực tiếp (5 màn) và 9 vùng cuộn — Đ5.

## 20/12/2026 — Rà soát toàn hệ thống: luồng, nghiệp vụ, mã nguồn, bảo mật, UAT
- Người dùng: đưa phần nhà máy thông minh còn thiếu vào TODO (khi nào cần thì làm); rà soát lại toàn bộ luồng, nghiệp vụ, code, bảo mật, UAT. Kết quả, cách làm: docs/RA_SOAT_20261220.md. Không đổi CSDL.
- Máy chủ: Infrastructure/Security.cs (`CompanyScope` trả kết nối trước khi chạy tiếp; `VerifyDecoy`; báo lỗi ngày sau kiểm quyền), OwnRecord.cs, SecurityHeaders.cs, JsonDates.cs (mới), Errors.cs, SimpleCrud.cs, Program.cs; FinancialCombinedEndpoints (lọc quan hệ hợp nhất), NotificationEndpoints, AssistantEndpoints, SystemEndpoints, PayrollEndpoints, ProductionOrderEndpoints, DataScopeGuard; 13 điểm cuối xoá / sửa kiểm bản ghi của đơn vị trước; Domain (AppModules, Crm, CycleCount, ImportRules).
- Web: CSP (vite.config.ts), public/theme-init.js, Overview, AdvanceScreen, catalogs (nhắc ở ô Quyền); hướng dẫn gl/consolidation-links, sys/roles.
- Triển khai: deploy/nginx-security-headers.conf (mới), nginx-erp.conf, install.sh, README.
- Kiểm thử đơn vị JsonDatesTests (mới). Kịch bản t390 (mới); t014, t070, t071, t094, t237, t378 sửa cho khớp hiện trạng, không phụ thuộc ngày chạy / email quản trị.
- Kiểm thử: dotnet test 2.079 đạt; tsc; guides-check 398/398; 356 kịch bản, 350 đạt; 6 hỏng do môi trường chạy song song (dùng chung thư mục thư thử, vai trò còn lại của kịch bản khác, dữ liệu cũ của đơn vị 01) — chạy lại riêng thì 5 đạt, riêng t014 cần dữ liệu cũ của đơn vị 01 (TODO_AI.md); 388 màn × 13 vai trò và ba ứng dụng di động không lỗi.

## 20/12/2026 — Đánh dấu chức năng thuộc phân hệ Kế toán / DMS / WMS / MES, chọn phân hệ để lọc menu (319)
- Người dùng: hệ thống vừa có DMS, WMS, MES, kế toán; muốn màn cấu hình chức năng đánh dấu chức năng thuộc phân hệ nào, chọn phân hệ nào thì hiện chức năng của phân hệ đó.
- CSDL 319: `companies.screen_suites` (jsonb, chỉ phần đơn vị sửa khác mặc định). Máy chủ: Domain/AppSuites.cs (mới), ModuleEndpoints (`PUT /system/modules/suites` gửi phần đổi, khoá rồi ghép; GET trả `screens`, `suites`), AccessControlEndpoints (`screen_suites` ở `/data-scope/me`).
- Web: screens/suites.ts (mới: đánh dấu mặc định), system/SuiteMarks.tsx (mới: bảng đánh dấu), ModulesScreen (hai thẻ, nhãn, lọc theo phân hệ), Shell (thanh chọn phân hệ, lọc menu), session.ts, app.css, registry; hướng dẫn sys/modules.
- Tự chốt: một chức năng thuộc nhiều phân hệ; chỉ lọc menu, không thay quyền / bật tắt; đổi phân hệ không rời màn đang mở; ô tìm, Hay dùng vẫn đủ; Tổng quan, Báo cáo, Trợ lý, Hệ thống luôn hiện; CRM, lương, tài sản, dự án để ở Kế toán; bảo trì thiết bị ở Kế toán + MES; chất lượng ở WMS + MES.
- Kịch bản t389, ui/erp-389 (mới); t319 (18 → 20 nhóm), ui/erp-329 (màn có hai danh sách) sửa cho khớp hiện trạng.
- Kiểm thử: dotnet test 2074 đạt; tsc; guides-check 398/398; t389, t319 0 không đạt; ảnh ui/erp-389, ui/erp-329 0 không đạt, không lỗi trang; đã dọn T389, T319.

## 19/12/2026 — Rà soát lại đợt bán hàng hiện trường (315–318, ngân sách khuyến mại)
- Người dùng: làm hết rồi rà soát lại. Đọc lại toàn bộ phần máy chủ, CSDL, web của đợt; không đổi CSDL.
- Sửa: DmsDeliveryEndpoints / DeliverView (người nhận 100 ký tự, khớp cột CSDL); BanApp `QtyInput`, StationApp `Counter` (giữ chữ đang gõ); BanApp khảo sát, quyết toán xe (chặn số sai); `useLoad` ở WmsScreens (chỉ nhận kết quả lần gọi mới nhất); DmsEndpoints (nhật ký ghi `delivery_photo`).
- Kịch bản: t387 (tên người nhận quá dài), ui/erp-386, ui/erp-342 (gõ 1,5); t240 chờ nhật ký gọi API (ghi sau khi trả lời) và tác vụ webhook theo lịch — lần trước t240 có 1 mục không đạt vì đọc nhật ký quá sớm, không phải lỗi phần mềm.
- Kiểm thử: dotnet test 2067 đạt; tsc; guides-check 398/398; t381–t388 và ảnh ui/erp-381…388 0 không đạt, không lỗi trang; trạm xưởng t332 + ui/erp-342, kho t380 + ui/erp-380, t240 (840 kiểm tra) 0 không đạt; đã dọn dữ liệu thử.

## 19/12/2026 — Chặn vượt ngân sách khuyến mại khi sửa tay
- Việc 6 (cuối) trong mục 3 (người dùng chọn: chặn, có quyền vượt). Không đổi CSDL.
- Máy chủ: Features/PromotionBudgetGate.cs (mới: khoá chương trình, so số đã dùng trước / sau khi ghi, cùng giao dịch), PromotionStore (số đã dùng tính phần hoá đơn từ đơn ưu đãi hơn đơn), Domain/Promotion.cs (`OverBudget`, `BudgetTolerance`), TradeEndpoints (lưu đơn, đổi trạng thái), TradeService (lưu hoá đơn — mọi đường lập), PromotionEndpoints (`order_line_ids`), quyền `promo.override`.
- Web: promotions.ts (`saveWithPromoOverride`), OrderScreen, TradeEditor, BudgetNotice, app.css (hộp xác nhận xuống dòng); hướng dẫn chương trình khuyến mại. Kịch bản t388, ui/erp-388 (mới).
- Tự chốt: chặn cả khi lưu nháp (nháp cũng tính vào số đã dùng); ghi sổ chứng từ đã lưu không kiểm lại; chênh làm tròn 1 đồng mỗi dòng không coi là vượt; nhập hàng loạt, trợ lý AI, đơn từ điện thoại không vượt được.
- Kiểm thử: dotnet test 2067 đạt; tsc; guides-check 398/398; t388, t383, t384, t385, t386, t126, t291 0 không đạt; ảnh ui/erp-388 0 không đạt, không lỗi trang.

## 19/12/2026 — Xác nhận giao hàng tại điểm bán (318)
- Việc 5 trong mục 3 (người dùng chọn: như SAP + phiếu trả). CSDL 318: `dms_settings.delivery_photo`, `dms_reasons.kind`, `dms_deliveries`, `dms_delivery_lines`, `attachments.dms_delivery_id`, `dms_returns.delivery_id` (visit_id cho trống), hàm `dms_delivery_accepted`, `trade_order_qty` trừ phần nhập lại.
- Tự chốt: phần khách không nhận của phiếu giao hàng nhập lại bằng phiếu nhập kho riêng (Nợ TK hàng tồn kho / Có 157 theo giá vốn phiếu giao), không sửa phiếu giao đã ghi sổ; phiếu đang chờ xác nhận thì chưa lập hoá đơn; chỉ chứng từ của điểm bán; không lấy vị trí khi giao; ảnh giao hàng không xoá theo thời hạn lưu ảnh lần ghé; quyền riêng `dms.deliver`; hàng mất / vỡ vẫn nhập lại rồi xuất ghi nhận thiệt hại.
- Máy chủ: DmsDeliveryEndpoints.cs (mới), TradeService (phiếu nhập lại, chặn lập hoá đơn khi chờ, khoá phiếu giao), DeliveryEndpoints, LotStore / LotEndpoints, SerialStore / Domain/Serials.cs (giao → nhập lại → giao lại cùng ngày), QcStore, AttachmentEndpoints, DmsStore, DmsEndpoints, DmsFieldEndpoints, DmsSurveyEndpoints, NotificationEndpoints, SystemEndpoints, Security.cs, Program.cs, Domain (Trade, Attachments, AppModules).
- Web: DmsDeliveries.tsx, ban/DeliverView.tsx, ban/banFormat.ts (mới), BanApp, banApi, Attachments, DmsScreens, deliveries.ts, OrderScreen, TradeScreen, DeliveryPickDialog, registry, ProcessFlow, screenIcons; hướng dẫn sales/dms-deliveries (mới), dms-setup, deliveries, dms-visits. Kịch bản t387, ui/erp-387 (mới).
- Kiểm thử: dotnet test 2059 đạt; tsc; guides-check 398/398; t387 0 không đạt; ảnh ui/erp-387 0 không đạt, không lỗi trang (có thử mất mạng); chạy lại t183, t187, t199, t206, t240, t284, t361 0 không đạt.

## 19/12/2026 — Đề nghị giá tại điểm bán, chờ duyệt + ngưỡng (317)
- Việc 4 trong mục 3 (người dùng chọn: chờ duyệt + ngưỡng %, mặc định 0). CSDL 317: `dms_settings.price_request / price_tolerance`, `dms_price_requests`, `dms_price_request_lines`, trigger chặn mở đơn / lập chứng từ khi còn giá chờ duyệt, huỷ đơn → huỷ đề nghị.
- Tự chốt: giá đề nghị = đơn giá cuối trước thuế (dòng không cộng chiết khấu / khuyến mại / hàng tặng); lệch tính hai chiều; mặt hàng chưa có giá luôn phải duyệt; từ chối = huỷ đơn; không tự duyệt; điểm bán của nhà phân phối và bán trên xe (khi phải chờ duyệt) không dùng.
- Máy chủ: DmsPriceEndpoints.cs (mới), DmsStore (PriceAsync, CreateOrderAsync, OpenHeldOrderAsync), DmsFieldEndpoints, DmsEndpoints, TradeEndpoints (chặn sửa đơn), NotificationEndpoints, Domain/Dms.cs (`PriceNeedsApproval`), Program.cs.
- Web: DmsPriceRequests.tsx (mới), DmsScreens, BanApp, ban.css; hướng dẫn sales/dms-setup, sales/dms-visits. Kịch bản t386, ui/erp-386 (mới).
- Kiểm thử: dotnet test 2053 đạt; tsc; guides-check 397/397; t386 0 không đạt; ảnh ui/erp-386 0 không đạt, không lỗi trang.

## 19/12/2026 — Tồn chuẩn, gợi ý số đặt từ hàng trên kệ (316)
- Việc 3 trong mục 3 (người dùng chọn: gợi ý = tồn chuẩn − tồn kệ). CSDL 316: `dms_par_levels`, `dms_visit_stock.par_qty`.
- Máy chủ: Features/DmsParEndpoints.cs (mới: `GET / PUT /dms/par-levels`), DmsFieldEndpoints (chi tiết điểm bán trả `par`; lưu hàng trên kệ ghi tồn chuẩn lúc đếm), DmsEndpoints (chi tiết lần ghé), Program.cs.
- Web: screens/trade/DmsParLevels.tsx (mới), DmsScreens (thẻ Tồn chuẩn, nút Tồn chuẩn riêng, chi tiết lần ghé), BanApp (hàng trên kệ, gợi ý, đưa vào đơn); hướng dẫn sales/dms-setup, sales/dms-outlets, sales/dms-visits.
- Kiểm thử: dotnet test 2046 đạt; tsc; guides-check 397/397; t381 0 không đạt (thêm kiểm tra tồn chuẩn); ảnh ui/erp-381 0 không đạt, không lỗi trang; đã dọn T381.

## 19/12/2026 — Ảnh mặt tiền điểm bán (315)
- Việc 2 trong mục 3 (6 việc còn thiếu của DMS). CSDL 315: `attachments.dms_outlet_id`, chuyển ảnh đề xuất điểm mới đã duyệt sang điểm bán.
- Máy chủ: chủ tệp `dms_outlet` (Domain/Attachments.cs, thêm `IdColumn`), AttachmentEndpoints, DmsStore (phạm vi khu vực, giới hạn 30 ảnh), DmsEndpoints (đếm ảnh, duyệt đề xuất chuyển ảnh), DmsFieldEndpoints (`POST /visits/{cid}/outlet-photo`, `GET /outlets/{id}/photos/{id}`, ảnh tới sau khi đề xuất đã duyệt vào thẳng điểm bán).
- Web: DmsScreens (cột Ảnh mặt tiền, hộp Sửa, hộp đề xuất đã duyệt), BanApp (chụp, xem ảnh), Attachments.tsx, ban.css; hướng dẫn sales/dms-outlets. Kịch bản t381–t385, ảnh erp-381…385, vite.config nhận địa chỉ qua `ERP_API` / `ERP_WEB`.
- Kiểm thử: dotnet test 2046 đạt; tsc; guides-check 397/397; t381 0 không đạt (thêm 16 kiểm tra ảnh mặt tiền); ảnh ui/erp-381 0 không đạt, không lỗi trang; đã dọn T381.

## 19/12/2026 — Báo cáo bán vào / bán ra nhà phân phối
- Người dùng: "làm 1 và 3 trước" — mục 3 gồm 6 việc (báo cáo bán ra NPP, ảnh mặt tiền, tồn chuẩn → gợi ý số đặt, đề nghị giá chờ duyệt + ngưỡng, xác nhận giao tại điểm như SAP + phiếu trả, chặn vượt ngân sách khuyến mại có quyền vượt — người dùng chọn các phương án khuyên dùng). Việc này là việc đầu, không đổi CSDL.
- Máy chủ: `GET /dms/npp-report` (DmsNppEndpoints; by = distributor / item / outlet; lọc khu vực phụ trách). Bán vào = HD − TL (net_vnd, số lượng không trừ TL chỉ giảm giá); bán ra = dòng đơn thứ cấp đã giao trong kỳ theo số giao (chia theo tỷ lệ như quyết toán); tồn từ `dms_npp_stock`.
- Web: DmsNppReportScreen (sales/dms-npp-report, nhóm Báo cáo; nhấp đúp nhà phân phối → theo mặt hàng), registry / screenIcons / ProcessFlow / AppModules; hướng dẫn sales/dms-npp-report.
- Kiểm thử: tsc; guides-check 397/397; t385 0 không đạt (thêm 5 kiểm tra báo cáo); ảnh ui/erp-385 0 không đạt, không lỗi trang; đã dọn T385.

## 19/12/2026 — Sửa: đơn thứ cấp ở màn Ghé thăm
- Người dùng: "làm 1 và 3 trước" (mục 1 = lỗi phát hiện khi đánh giá DMS). Danh sách lần ghé trả `order_id` lấy từ `dms_visit_orders` (cả đơn thứ cấp) kèm `order_source`, `distributor_id / name`; web đếm đơn, hiện dòng đơn ở Chi tiết, số đơn NPP mở cổng nhà phân phối.
- Tệp: Features/DmsEndpoints.cs, screens/trade/DmsScreens.tsx, guides/sales.ts (sales/dms-visits), tests/live/t385.py, tests/live/ui/erp-385-shot.js.
- Kiểm thử: tsc; guides-check 396/396; t385 0 không đạt (thêm kiểm tra màn Ghé thăm); ảnh ui/erp-385 0 không đạt; hồi quy t381 0 không đạt; đã dọn.

## 19/12/2026 — Bán hàng hiện trường (DMS) đợt 3 phần nhà phân phối (314)
- Người dùng: "Tiếp tối làm giữ chừng" — làm tiếp phần nhà phân phối đã dừng tối 18/12 (máy chủ + t385 xong, chưa commit).
- CSDL 314: `dms_distributors`, `dms_distributor_areas`, `dms_distributor_users`, `dms_npp_orders` / `dms_npp_order_lines`, `dms_visits.npp_order_id`, `dms_npp_receipts`, `dms_npp_counts` / `dms_npp_count_lines`, `dms_npp_stock`, `dms_display_rewards.distributor_id`, `dms_npp_settlements` / `dms_npp_settlement_lines`, view `dms_visit_orders`.
- Máy chủ: Features/DmsNppEndpoints.cs (mới: nhà phân phối, cổng /dms/npp, quyết toán hỗ trợ), DmsStore (`DistributorForAsync`, `CreateNppOrderAsync`), DmsFieldEndpoints (đơn → đơn thứ cấp, hàng hay mua / đơn gần đây gồm đơn thứ cấp), DmsVanEndpoints (chặn bán trên xe cho điểm bán của nhà phân phối), DmsMonitorEndpoints / DmsEndpoints (chỉ số, lần ghé qua `dms_visit_orders`), DmsDisplayEndpoints (thưởng qua nhà phân phối, `AllowanceAsync` dùng chung), PromotionStore (ngân sách gồm đơn thứ cấp), TradeService (chặn sửa / xoá), Domain/Dms.cs (`Prorate`, `NppSuggest`), quyền `dms.npp`, AppModules (2 màn mới).
- Web: screens/trade/DmsNppScreens.tsx (mới: sales/dms-distributors — Nhà phân phối, Quyết toán hỗ trợ; sales/dms-npp — Đơn của điểm bán, Nhận hàng, Tồn / kiểm kê, Gợi ý đặt hàng; người NPP không đọc danh mục hàng nên chọn mặt hàng từ tồn / gợi ý), registry / screenIcons / ProcessFlow, session.ts (`can('a|b')`), DmsDisplayScreens (cột Qua NPP), BanApp (báo tên nhà phân phối). Hướng dẫn: mới sales/dms-distributors, sales/dms-npp; cập nhật sales/dms-visits, sales/dms-display, sales/dms-vans.
- Kiểm thử: dotnet test 2046 đạt (thêm `Npp_prorate_by_delivered_quantity`, `Npp_suggest_order_quantity`); tsc; guides-check 396/396; t385 0 không đạt (sửa thứ tự xoá ở clean); ảnh ui/erp-385 0 không đạt, không lỗi trang (người chỉ có dms.npp: menu chỉ còn Cổng nhà phân phối + sơ đồ quy trình); hồi quy t381–t384 đều 0 không đạt. Đã dọn T381–T385.
- Còn (TODO_AI): trả hỗ trợ nhà phân phối bằng tiền / hoá đơn dịch vụ — chờ kế toán xác nhận.

## 18/12/2026 — Bán hàng hiện trường (DMS) đợt 3 phần bán trên xe (313)
- Người dùng: "làm tiếp đợt 3 DMS". Chia hai phần: bán trên xe (313, phần này); nhà phân phối (314, làm tiếp).
- CSDL 313: `dms_vans` (kho xe duy nhất, kho nguồn, nhân viên giữ xe — một xe đang dùng mỗi người, ký hiệu hoá đơn điện tử), `dms_visits.van_id / invoice_id / einvoice_error`, `dms_van_settlements` (một quyết toán / xe / ngày, submitted → done, phiếu trả về, biên bản kiểm kê), `dms_van_settlement_lines`.
- Máy chủ: Features/DmsVanEndpoints.cs (mới: xe, xuất lên xe = CK ghi sổ lô theo hạn gần trước bỏ lô hết hạn, tồn / chứng từ xe, quyết toán, xác nhận / huỷ; điện thoại /dms/field/van, /visits/{cid}/sale = `DmsStore.CreateOrderAsync` với kho xe rồi HD từ đơn, phát hành hoá đơn điện tử sau commit, /van/settle), Domain/Dms.cs (`VanReturnProblem`), DmsEndpoints (`EnsureUserAsync` internal), TradeService (chặn sửa / xoá phiếu CK trả về của quyết toán), AppModules, Program.
- Web: screens/trade/DmsVanScreens.tsx (mới, sales/dms-vans: Xe, Xuất lên xe, Chứng từ / tồn trên xe, Quyết toán cuối ngày), ban/BanApp.tsx (Bán trên xe, mục Xe: hàng trên xe, nộp quyết toán), ban.css (thanh điều hướng co theo số mục), registry, screenIcons, ProcessFlow; hướng dẫn sales/dms-vans (mới), cập nhật sales/dms-visits.
- Kiểm thử: dotnet test 2044 đạt (thêm `VanReturnProblem`); tsc; guides-check 394/394; t384 0 không đạt; ảnh ui/erp-384 0 không đạt, không lỗi trang (bắt lỗi cột tồn ở danh sách xe → sửa, thêm kiểm tra vào t384); hồi quy t381, t382, t383 0 không đạt. Đã dọn T384, T381, T382, T383.

## 18/12/2026 — Bán hàng hiện trường (DMS) đợt 2 phần trưng bày, khuyến mại / bảng giá theo kênh (312)
- Người dùng: "làm tiếp đợt 2 DMS" (phần sau sau commit 311).
- Tra quy định: NĐ 239/2026 sửa NĐ 81/2018 — bỏ giới hạn mức giảm giá tối đa / thời gian giảm giá, giữ danh mục hàng không được khuyến mại (rượu, thuốc lá, sữa thay thế sữa mẹ, thuốc kê đơn…). Hỗ trợ trưng bày trả riêng có thể bị coi là chi khác — theo duyệt: trừ trên hoá đơn kế tiếp hoặc tặng hàng, không chi tiền.
- CSDL 312: `items.no_promotion`; `promotions.channel_id / area_id / outlet_type_id / budget_amount / budget_gift_qty / notice_no / notice_date`; `price_lists.channel_id / area_id / outlet_type_id`; `dms_display_programs`, `dms_display_levels`, `dms_display_level_items`, `dms_display_regs`, `dms_display_checks`, `dms_display_rewards`. Khoá ngoại kênh / khu vực / loại điểm bán không set null (xoá bị chặn, tránh chương trình tự áp cho mọi khách).
- Máy chủ: Domain/Promotion.cs (ngân sách còn → `Stopped`, dòng `NoPromotion`), Domain/Dms.cs (`Spread`, `DisplayOutcome`, `Overlaps`), Domain/Trade.cs (`PriceCandidate.Spec`, thứ tự chọn giá), Features/PromotionStore.cs (mới: `TargetCte` / `TargetMatch` / `TargetSpec`, `CandidatesAsync`, số đã dùng), PromotionEndpoints (ô mới, kiểm tra, cột đã dùng, áp loại trừ chứng từ đang sửa), PriceListEndpoints (bảng giá theo đối tượng), DmsStore (giá + khuyến mại theo đối tượng, khoá ngân sách khi lập đơn), Features/DmsDisplayEndpoints.cs (mới), DmsFieldEndpoints (`stopped`), TradeEndpoints (ô Không được khuyến mại), TradeService (khoá chứng từ giảm giá của quyết toán, hoá đơn đang được trừ), DmsEndpoints (sửa xoá khu vực chưa dùng báo không tìm thấy), AppModules, Program.
- Web: screens/trade/DmsDisplayScreens.tsx (mới, sales/dms-display), PriceListScreen (kênh / khu vực / loại điểm bán), catalogs.tsx (khuyến mại: đối tượng, ngân sách, số thông báo; mặt hàng: Không được khuyến mại), promotions.ts + OrderScreen + TradeEditor (báo hết ngân sách, loại trừ chứng từ đang sửa), ban/BanApp.tsx (Trưng bày, báo hết ngân sách), registry, screenIcons, ProcessFlow; hướng dẫn sales/dms-display (mới), cập nhật sales/promotions, sales/price-lists, sales/items, sales/dms-visits, inventory/items.
- Kiểm thử: dotnet test 2043 đạt (thêm ngân sách / hàng không khuyến mại, `Spread`, kết quả tháng trưng bày, chọn giá theo đối tượng; sửa kỳ vọng số hàng tặng trong test mới); tsc; guides-check 393/393; t383 0 không đạt; ảnh ui/erp-383 0 không đạt, không lỗi trang; hồi quy t381, t382, t126, t163 0 không đạt; t009 dừng ở bước đơn USD vì mặt hàng id 1 của đơn vị 1 trên CSDL dev đang ngừng dùng (dữ liệu dev, không do thay đổi này). Đã dọn T381, T382, T383, T126, T163, T009.

## 18/12/2026 — Bán hàng hiện trường (DMS) đợt 2 phần giám sát (311)
- Người dùng: "làm tiếp đợt 2 DMS". Chia hai phần: giám sát / chỉ số / khảo sát / hàng trả lại (311, phần này); trưng bày và khuyến mại theo kênh (312, làm tiếp).
- CSDL 311: `dms_coach_criteria`, `dms_coachings`, `dms_coaching_scores`, `dms_focus_items`, `dms_targets`, `dms_surveys`, `dms_survey_questions`, `dms_survey_responses`, `dms_survey_answers`, `dms_returns`, `dms_return_lines`.
- Máy chủ: Domain/Dms.cs (`RouteUserOn`, `PlannedDays`, loại câu hỏi, `SurveyOptions`, `CheckAnswer`, `SurveyApplies`, `AvgTime`), Features/DmsMonitorEndpoints.cs (bản đồ trong ngày, ghé cùng, chỉ số, hàng trọng điểm, chỉ tiêu tháng), DmsSurveyEndpoints.cs (mẫu khảo sát, kết quả, đề nghị trả hàng: gắn phiếu TL / từ chối), DmsFieldEndpoints.cs (khảo sát và trả hàng trên điện thoại, lịch sử), DmsEndpoints.cs (lần ghé có khảo sát / trả hàng), AppModules, Program.
- Web: components/TileMap.tsx + styles/tilemap.css (bản đồ ô ảnh tự vẽ), screens/trade/DmsMonitorScreens.tsx (sales/dms-monitor, sales/dms-kpi, sales/dms-surveys), DmsScreens.tsx (Thiết lập: tiêu chí ghé cùng, hàng trọng điểm; Ghé thăm: tab Đề nghị trả hàng, chi tiết lần ghé có khảo sát / trả hàng), ban/BanApp.tsx (Khảo sát, Trả hàng, lịch sử), ban.css, registry, screenIcons, ProcessFlow; hướng dẫn ba màn mới + cập nhật dms-setup, dms-visits. app.css thêm kiểu cho lớp bảng `tbl` (trước đó chưa có kiểu, bảng dính cột ở DMS, WMS, xoá nợ).
- Sửa trong lúc làm: trùng tên biến lambda (CS0136); sắp xếp dòng chỉ số theo khoá trước khi dựng đối tượng ẩn danh.
- Kiểm thử: dotnet test 2038 đạt (DmsTests thêm 6); tsc; guides-check 392/392; t382 0 không đạt; ảnh ui/erp-382 0 không đạt, không lỗi trang; hồi quy t381 0 không đạt. Đã dọn T381, T382.

## 18/12/2026 — Bán hàng hiện trường (DMS) đợt 1 (310)
- Người dùng: "duyệt theo đề nghị, làm đợt 1 DMS" (duyệt mọi đề nghị ở mục Cần quyết của docs/DE_XUAT_DMS.md).
- CSDL 310: `dms_settings`, `dms_areas`, `dms_outlet_types`, `dms_reasons`, `dms_outlets`, `dms_routes`, `dms_route_history`, `dms_route_outlets`, `dms_visits`, `dms_visit_stock`, `dms_collections`, `dms_outlet_requests`, `dms_photos`; `attachments.dms_visit_id / dms_request_id`.
- Máy chủ: Domain/Dms.cs (lịch theo thứ / tần suất, khoảng cách, đánh giá vào điểm, giờ thao tác, giờ làm), Features/DmsStore.cs (tuỳ chọn, khu vực phụ trách, tuyến của nhân viên, tính đơn, lập đơn bán / phiếu thu nháp, ảnh, dọn quá hạn), DmsFieldEndpoints.cs (/dms/field — điện thoại), DmsEndpoints.cs (/dms — văn phòng); quyền dms.field / dms.view / dms.manage; chủ đính kèm dms_visit / dms_request (kiểm khu vực phụ trách); phân hệ "dms"; tác vụ nền dms-retention.
- Web: ban/BanApp.tsx + banApi.ts (`/#/ban`), styles/ban.css, screens/trade/DmsScreens.tsx (sales/dms-setup, sales/dms-outlets, sales/dms-visits), App.tsx, Attachments.tsx, registry, screenIcons, ProcessFlow; hướng dẫn ba màn mới.
- Sửa trong lúc làm: cột `time` đọc bằng `::interval`, ghi dạng chuỗi; tham số `@UserId` / `@userId` trùng tên (Dapper không phân biệt hoa thường) làm lịch sử giao tuyến ghi sai người sửa; cột json đơn vị tính trả mảng thật; đính kèm DMS giới hạn theo khu vực phụ trách.
- Kiểm thử: dotnet test 2032 đạt (DmsTests 7, AttachmentOwnerTests cập nhật); tsc; guides-check 389/389; t381 0 không đạt; ảnh ui/erp-381 đạt, không lỗi trang. Đã dọn T381.

## 18/12/2026 — Đề xuất DMS (chờ duyệt)
- Người dùng: "chuyển qua DMS, viết đề xuất trước". Rà phần bán hàng đang có (khách hàng, bảng giá, khuyến mại 091/094, chiết khấu theo doanh số, hạn mức nợ, đơn bán, CRM, chỉ tiêu, hoa hồng, mã thống kê kênh / khu vực, phạm vi dữ liệu, phiếu xuất kho kiêm vận chuyển nội bộ 176, WMS) và tra quy định: NĐ 81/2018 sửa bởi NĐ 128/2024, NĐ 239/2026 (bỏ hạn mức 50%); NĐ 123/2020 + 70/2025, NĐ 181/2025 (giá tính thuế hàng khuyến mại = 0); Luật BVDLCN 91/2025 Điều 25, 31 + NĐ 356/2025 (vị trí nhân viên).
- Viết docs/DE_XUAT_DMS.md: hai cách phân phối (bán thẳng, qua nhà phân phối), ba đợt (điểm bán / tuyến / ghé thăm / đặt hàng / thu tiền trên điện thoại `/#/ban`; giám sát, chỉ số, trưng bày, khảo sát, khuyến mại theo kênh; nhà phân phối, bán trên xe), mục Cần quyết (trả thưởng trưng bày, quyết toán với nhà phân phối cần kế toán xác nhận).
- Chưa đổi mã nguồn.

## 18/12/2026 — Kho theo việc (WMS) đợt 3: bổ sung ô soạn, đếm trên máy, năng suất (309)
- Người dùng: "làm tiếp đợt 3 WMS". Pallet chưa làm (đề xuất: chỉ khi đơn vị cần).
- CSDL 309: `wms_replenishments`, `wms_count_scans`, `wms_count_bins`.
- Máy chủ: Domain/Wms.cs (`WmsReplenish.Need / Sources`, `WmsPicking.Bins` nhận bộ lọc khu), Features/WmsReplStore.cs (tính bổ sung, xác nhận, báo thiếu, bỏ, huỷ đã chuyển), WmsCountStore.cs (biên bản đếm, vị trí, quét, xong ô, đếm lại), WmsOpsEndpoints.cs (/wms: bổ sung, tình trạng ô cố định, đếm, năng suất, bảng điều hành), WmsDeviceEndpoints.cs (bổ sung, đếm trên máy), WmsPickStore (giữ hàng cho bổ sung, gọi bổ sung sau lấy / báo thiếu), BinEndpoints (khoá phiếu điều chuyển của bổ sung), AppModules, Program.
- Web: kho/KhoApp.tsx (Bổ sung ô soạn, Kiểm kê), screens/inventory/WmsScreens.tsx (thẻ Bổ sung ô soạn, Đếm trên máy), WmsBoardScreen.tsx (inventory/wms-board), registry, screenIcons, ProcessFlow; hướng dẫn màn mới + cập nhật wms-setup, wms-work, wms-pick, stocktakes, cycle-count, bin-moves.
- Sửa trong lúc làm: bổ sung báo thiếu mất nhu cầu khi tồn sổ sách còn cao → chuyển đúng số còn thiếu; bổ sung một phần thì phần còn lại thành việc mới (như soạn).
- Kiểm thử: dotnet test 2025 đạt (WmsTests 14); tsc; guides-check 386/386; t380 0 không đạt; ảnh ui/erp-380 19/19 đạt, không lỗi trang; hồi quy t379, t378 0 không đạt. Đã dọn T378, T379, T380.

## 18/12/2026 — Kho theo việc (WMS) đợt 2: soạn hàng, đóng gói, giao hàng (308)
- Người dùng: "làm tiếp đợt 2 WMS"; ghi sổ xuất khi xác nhận giao theo số thực soạn (đã duyệt ở đề xuất).
- CSDL 308: `warehouses.wms_shipping_bin_id / wms_line_bin_id / wms_ship_doc`, `wms_waves`, `wms_picks` (một nguồn: đơn bán / lệnh điều chuyển / lệnh sản xuất, lời gọi vật tư, chứng từ, `ship_client_id`), `wms_pick_lines`, `wms_pick_tasks` (`from_short_id` để huỷ báo thiếu đúng phần tìm lại), `wms_packages`, `wms_package_lines`.
- Máy chủ: Domain/Wms.cs (`WmsPicking`: chọn ô, chọn lô theo hạn dùng / nhập trước, đường đi), Features/WmsPickStore.cs (nguồn soạn, giữ số, lập phiếu, chia việc, lấy, báo thiếu, huỷ việc, đóng thùng, giao → chứng từ), WmsPickEndpoints.cs (/wms), WmsDeviceEndpoints.cs (soạn / đóng thùng / giao trên máy), WmsEndpoints.cs (vị trí chờ giao, cấp ra chuyền, chứng từ giao), WmsLabelPrint.cs (phiếu đóng gói), ProductionOrderEndpoints.MaterialsAsync, BinEndpoints (khoá phiếu điều chuyển vị trí của việc soạn), AppModules.
- Web: screens/inventory/WmsPickScreen.tsx (inventory/wms-pick), WmsScreens.tsx (thiết lập kho thêm mục Soạn hàng, giao hàng), kho/KhoApp.tsx (Soạn hàng, đi lấy, đóng thùng, giao), kho.css, registry, screenIcons, ProcessFlow; hướng dẫn màn mới + cập nhật inventory/wms-setup, inventory/wms-work.
- Sửa trong lúc làm: ghi `plant_transfer_moves` sau khi ghi sổ phiếu chuyển (trước đó ghi sổ bị chặn "do lệnh điều chuyển lập").
- Kiểm thử: dotnet test 2023 đạt (WmsTests 12); tsc; guides-check 385/385; t379 0 không đạt; ảnh ui/erp-379 đạt, không lỗi trang; hồi quy t378, t328, t304, t290 0 không đạt. Đã dọn T378, T379.
- Khác đề xuất (ghi ở docs/DE_XUAT_WMS.md): tồn theo vị trí chưa theo lô, hoá đơn bán để nháp, chưa cân thùng, chưa gom tuyến tự động.

## 18/12/2026 — Kho theo việc (WMS) đợt 1 (307)
- Người dùng duyệt đề xuất theo các đề nghị, làm đợt 1.
- CSDL 307: bật theo kho (`warehouses.wms`, vị trí nhận, thứ tự quy tắc gợi ý), khu, thứ tự đi, ô cố định, máy cầm tay, đăng nhập máy, phiếu nhận + dòng quét, việc cất.
- Máy chủ: Domain/Wms.cs (gợi ý vị trí, chia số nhận theo dòng đơn, đọc GS1, GTIN, mã vạch Code 128 / GS1-128, ảnh PNG, mã nội bộ LOC: / ITEM: / LOT:), Domain/WmsLabelPrint.cs (nhãn PDF), Features/WmsStore.cs (đồng bộ việc cất, gợi ý, cất, lập hoá đơn mua), WmsDeviceEndpoints.cs (/wms-device), WmsEndpoints.cs (/wms); BinEndpoints tách SaveMoveInTxAsync + khoá phiếu do máy lập; ShopfloorEndpoints.SaveWorkerAsync dùng chung cho nhân viên kho; ApprovalEndpoints.BlockingRuleAsync; phân hệ "wms" (cần stock-plus).
- Web: kho/KhoApp.tsx + khoApi.ts (máy cầm tay /#/kho), screens/inventory/WmsScreens.tsx (inventory/wms-setup, inventory/wms-work), styles/kho.css, App.tsx, registry, screenIcons, ProcessFlow; hướng dẫn hai màn mới + cập nhật inventory/bin-moves.
- Kiểm thử: dotnet test 2021 đạt (thêm WmsTests 10); tsc; guides-check 384/384; t378 0 không đạt; ảnh erp-378 đạt, không lỗi trang; hồi quy t191, t192, t195, t332 0 không đạt.
- Khác đề xuất (ghi ở docs/DE_XUAT_WMS.md): nhận vượt bị chặn (chưa có người có quyền đồng ý tại máy), luôn lập hoá đơn mua, hàng phải kiểm chờ ở vị trí nhận, "ô cùng mặt hàng" chưa theo lô.

## 18/12/2026 — Đề xuất WMS (chờ duyệt)
- Người dùng hỏi chuyển sang DMS, WMS; chọn WMS trước. Rà phần kho đang có (vị trí, sức chứa, lô, hạn dùng, serial, kiểm kê theo vị trí, đếm luân phiên, kiểm tra khi nhập, trạm xưởng) và viết docs/DE_XUAT_WMS.md: ba đợt, mục Cần quyết.
- Chưa đổi mã nguồn.

## 18/12/2026 — Chạy thông phân phối lợi nhuận, TK 332 phải trả cổ tức, lợi nhuận (306)
- t377: trích quỹ (414, 3531, 3532), chia lợi nhuận cho chủ sở hữu → khấu trừ TNCN 5% → trả → nộp TNCN → chi quỹ → B01, B03, B03I.
- Phát hiện D1 (P1): B03 [36] chỉ lấy đối ứng 421 nên trả lợi nhuận qua phải trả rơi vào [07]. Theo TT99/2025 (TK 332 "Phải trả cổ tức, lợi nhuận"): migration 306 thêm TK 332 (mẫu + mọi đơn vị); [36] = CFO(421,332); B01 332 ở [319] / [136]; cảnh báo B03 / B03I khi cổ tức còn ghi Có 3388 và kỳ có chi tiền đối ứng 3388.
- Hướng dẫn gl/fs-b03, gl/fs-b03i cập nhật.
- Kiểm thử: dotnet test 2011 đạt (thêm Dividends_paid_through_332_go_to_line_36_and_payable_to_319); tsc; guides-check 382/382; t377, t363, t374 0 không đạt. Đã dọn T377.

## 18/12/2026 — Chạy thông thuế GTGT nhiều kỳ (không đổi mã nguồn)
- t376: [43] chuyển kỳ sau → khấu trừ cuối kỳ → nộp tờ khai → [22] kỳ sau → nộp thuế → sót hoá đơn bán kỳ trước → tờ khai bổ sung, XML → [37] kỳ hiện tại → theo dõi nộp thuế, tiền chậm nộp → nộp đủ. Số liệu khớp.
- Điểm cần hỏi G1: mốc tính tiền chậm nộp ước tính khi khai bổ sung giảm số được khấu trừ đã chuyển kỳ sau (đang từ hạn kỳ bổ sung).
- Kiểm thử: t376 0 không đạt. Đã dọn T376.

## 18/12/2026 — Màn Xoá nợ phải thu khó đòi, màn Dự phòng giảm giá hàng tồn kho (305)
- Người dùng chọn làm màn riêng cho hai nghiệp vụ đang làm bằng phiếu kế toán (phát hiện ở t371, t374).
- Xoá nợ (ar/write-offs): chọn hoá đơn còn nợ → PK Nợ 2293 (gợi ý = dự phòng theo tuổi nợ, không quá số dư) + Nợ 6426 / Có 131, đối trừ đích danh; quyết định, lý do; sổ theo dõi nợ đã xoá 10 năm; thu hồi PT / BC Nợ 111/112 / Có 711; huỷ thu hồi, huỷ xoá nợ.
- Dự phòng hàng tồn kho (inventory/provision): bảng từng mặt hàng tồn (giá gốc sổ kho, giá bán gần nhất, giá trị thuần nhập tay), mức = giá gốc − SL × giá trị thuần; so số dư 2294 → PK 632 / 2294 hoặc hoàn nhập; lưu bảng tổng hợp; chỉ huỷ lần sau cùng; cảnh báo chưa tính giá xuất kho.
- Phiếu của hai màn bị chặn sửa / xoá / bỏ ghi sổ ở màn chứng từ (VoucherService).
- Tệp: Sql/305_bad_debt_writeoff_inventory_provision.sql, Domain/BadDebt.cs, Features/BadDebtEndpoints.cs, Features/InventoryProvisionEndpoints.cs, Features/VoucherService.cs, Program.cs; web: screens/ar/WriteOffScreen.tsx, screens/inventory/InventoryProvisionScreen.tsx, registry.tsx, screenIcons.tsx, ProcessFlow.tsx, guides ar.ts / inventory.ts; tests BadDebtTests.cs, tests/live/t375.py, tests/live/ui/erp-375-shot.js; tài liệu.
- Kiểm thử: dotnet test 2010 đạt; tsc; guides-check 382/382; t375 0 không đạt; ảnh giao diện erp-375 đạt, không lỗi trang; chạy lại t371, t374 0 không đạt. Đã dọn T375.

## 18/12/2026 — Chạy thông chi phí trả trước, dự phòng giảm giá hàng tồn kho; sửa P1 (B01 [261])
- t374: trả trước thuê văn phòng 12 tháng + thuê kho 36 tháng → danh mục chi phí trả trước → phân bổ → dự phòng giảm giá hàng tồn kho bằng phiếu kế toán 632 / 2294 → B01 [149], B02 → năm sau bán, hoàn nhập.
- P1: B01 chưa có [261] "Chi phí trả trước dài hạn" (TT200) — toàn bộ TK 242 vào [151]. Sửa: tách dư Nợ TK 242 theo lịch phân bổ từng khoản (phần sau 12 tháng → [261]); TK 242 không thuộc khoản nào → [151] + cảnh báo. [151] đổi tên "Chi phí trả trước ngắn hạn", [262] thành mục 2, hợp nhất "Lợi thế thương mại" thành mục 3.
- Tệp: Domain/PrepaidTerms.cs (mới), Domain/FinancialReports.cs, Domain/Consolidation.cs, Features/FinancialEndpoints.cs, tests LongTermPrepaidTests.cs (mới), tests/live/t374.py (mới), web/src/guides/gl.ts (fs-b01), tài liệu.
- Kiểm thử: dotnet test 2006 đạt; tsc; guides-check 380/380; t374 0 không đạt; chạy lại t363, t367, t369, t370, t373 đều 0 không đạt. Đã dọn.

## 18/12/2026 — Chạy thông vay ngân hàng (không đổi mã nguồn)
- t373: khế ước vay trả gốc đều → giải ngân → lịch trả nợ → trích lãi cuối tháng theo dư nợ từng ngày → trả gốc + lãi đã trích → trích tháng sau, chạy lại không trùng → báo cáo tiền vay, B01 [320]. Số liệu khớp, không có phát hiện.
- Kiểm thử: t373 0 không đạt. Đã dọn T373.

## 18/12/2026 — Chạy thông nhập khẩu đủ chi phí (không đổi mã nguồn)
- t372: hoá đơn nhập khẩu USD theo tờ khai (thuế NK, GTGT khâu nhập khẩu) → nộp thuế hải quan → chi phí vận chuyển phân bổ vào lô → trả USD (tỷ giá giao dịch) → đánh giá tỷ giá cuối tháng → bán → bảng kê đầu vào, 01/GTGT. Số liệu khớp, không có phát hiện. Tỷ giá USD thêm khi chạy, xoá khi dọn.
- Kiểm thử: t372 0 không đạt. Đã dọn T372.

## 18/12/2026 — Chạy thông công nợ (không đổi mã nguồn)
- t371: bù trừ 131 / 331 → biên bản đối chiếu → dự phòng nợ khó đòi theo thời gian quá hạn (TT 48/2019) → xoá nợ (Nợ 2293 / Có 131) → thu khoản đã trích, đối trừ đích danh → hoàn nhập → tuổi nợ, B01 [137]. Số liệu khớp, không có phát hiện.
- Kiểm thử: t371 0 không đạt. Đã dọn T371.

## 18/12/2026 — Chạy thông khởi tạo số dư đầu kỳ (không đổi mã nguồn)
- Người dùng: "làm tiếp quy trình cần thiết khác" → đợt ba: số dư đầu kỳ (t370), công nợ (t371), nhập khẩu đủ chi phí (t372), vay (t373), chi phí trả trước / dự phòng (t374).
- t370: đơn vị bắt đầu 01/07/2026 — số dư TK, tồn kho, tài sản đang khấu hao, hoá đơn công nợ đầu kỳ, kiểm tra số dư; phát sinh tháng 7 trên nền số dư; khoá kỳ đầu. Số liệu khớp, không có phát hiện.
- Kiểm thử: t370 0 không đạt. Đã dọn T370.

## 18/12/2026 — Chạy thông cuối năm (không đổi mã nguồn)
- t369: thuế TNDN tạm tính quý 1 (gợi ý tiền phạt không được trừ) → kết chuyển → nộp → quý 4 luỹ kế → nộp trước hạn 30/01 → quyết toán 03/TNDN, bút toán chênh lệch → kết chuyển tháng 12, B02 năm → khoá sổ năm → 01/2027 chuyển 4212 sang 4211, số dư đầu năm, B01. Số liệu khớp, không có phát hiện.
- Hồi quy: chạy lại t360–t369 — cả mười bài 0 không đạt, đã dọn T360–T369 (tỷ giá USD tháng 11/2026 do t368 thêm đã xoá).

## 18/12/2026 — Chạy thông ngoại tệ (không đổi mã nguồn)
- t368 (tỷ giá ghi sổ): góp vốn USD → nhập khẩu chịu → trả NCC (515 ngay) → xuất khẩu → khách trả (515 ngay) → đánh giá lại 1122 / 131 / 331 cuối tháng, chạy lại không trùng → số dư tiền. Số liệu khớp, không có phát hiện. Tỷ giá USD tháng 11/2026 thêm khi chạy, xoá khi dọn.
- Kiểm thử: t368 0 không đạt. Đã dọn T368.

## 18/12/2026 — Chạy thông vòng đời tài sản (không đổi mã nguồn)
- t367: ghi tăng TSCĐ mua chịu có thuế → khấu hao, phân bổ → điều chuyển bộ phận, tách CCDC theo số lượng → thanh lý (811 / 711) → ghi giảm CCDC một phần → huỷ ghi giảm sau khi đã khấu hao (màn cuối kỳ báo cần chạy lại) → sổ TSCĐ, tăng giảm, khấu hao theo bộ phận. Số liệu khớp, không có phát hiện.
- Kiểm thử: t367 0 không đạt. Đã dọn T367.

## 18/12/2026 — Chạy thông quy trình kho (không đổi mã nguồn)
- t366: mua nhập (bình quân, nhập trước xuất trước hai lớp giá) → chuyển kho → xuất dùng → chặn xuất âm → mua thêm giá khác → kiểm kê thừa / thiếu, huỷ xử lý, xử lý lại (632 / 711) → tính giá xuất bình quân cả tháng → tồn theo kho, nhập xuất tồn = sổ cái. Số liệu khớp, không có phát hiện.
- Kiểm thử: t366 0 không đạt. Đã dọn T366.

## 18/12/2026 — Chạy thông quy trình tiền (không đổi mã nguồn)
- t365: đề nghị chi tạm ứng → duyệt → phiếu chi → giấy thanh toán tạm ứng (thu hồi / chi bù / trừ lương, có hoá đơn GTGT) → thu, chi ngân hàng → nhập sao kê, tự khớp, lập chứng từ phí / lãi, đối chiếu có uỷ nhiệm chi chưa qua ngân hàng → kiểm kê quỹ thiếu → số dư tiền, nhật ký chi tiền, 01/GTGT. Số liệu khớp, không có phát hiện.
- Sai ở kỳ vọng bài thử, đã sửa: "Cần chi trước ngày" của đề nghị là hạn chi tiền (không phải hạn hoàn ứng); dòng thuế ghi tay cần thuế suất, giá chưa thuế.
- Kiểm thử: t365 0 không đạt. Đã dọn T365.

## 18/12/2026 — Chạy thông tiền lương, trừ tạm ứng theo từng nhân viên (không đổi CSDL)
- Người dùng: "làm tiếp quy trình cần thiết khác" → chạy thông tiền lương (t364): tạm ứng → bảng lương chi tiết → hạch toán → trả lương, nộp BH, thuế TNCN → tờ khai TNCN, chứng từ khấu trừ, tổng hợp chi phí lương. Số liệu khớp; phát hiện L1.
- L1: khấu trừ khác vào TK theo dõi đối tượng (141) chỉ cho một đối tượng mỗi bộ phận. Sửa: `Payroll.Build` nhận tách khấu trừ theo đối tượng; `PayrollEndpoints.DeductSplitsAsync` — bộ phận không chọn đối tượng chung thì lấy khấu trừ khác của từng nhân viên, đối tượng trùng mã nhân viên (thiếu → báo tên; bảng lương theo bộ phận → báo phải chọn đối tượng). Bộ phận ↔ TK chi phí không còn bắt chọn đối tượng cho TK khấu trừ theo dõi đối tượng. Hướng dẫn `payroll` (bước 4, kiểm tra).
- Kiểm thử: .NET 2.002 (thêm `Payroll_other_deductions_split_by_employee_partner`); `tsc -b`, guides-check 380/380; t364 0 không đạt (kể cả 2 trường hợp báo lỗi). Đã dọn T364.

## 18/12/2026 — Nhắc lệnh sản xuất đã làm xong chưa kết thúc (không đổi CSDL)
- Từ chạy thông (S1): người dùng chọn giữ kết thúc lệnh bằng tay (còn nhập lại NVL thừa, thu hồi, làm lại — giống kết thúc kỹ thuật làm tay của các ERP lớn) và nhắc.
- `TodoEndpoints`: mục `production-order-finished` — lệnh Đang thực hiện mà mọi dòng thành phẩm đã xong (công đoạn cuối đã kết thúc hoặc đạt + hỏng đủ số kế hoạch; dòng không có công đoạn thì báo hoàn thành đủ), liệt kê 5 mã lệnh đầu, mở màn Lệnh sản xuất. Hướng dẫn `costing/production-orders` mục Trạng thái lệnh.
- Kiểm thử: .NET 2.001; `tsc -b`, guides-check 380/380; t362 (98 đạt + 2 hỏng / 100: có nhắc, kết thúc thì hết) 0 không đạt.

## 18/12/2026 — Trả lại hàng mua, nhà cung cấp giao bù (304)
- Từ chạy thông (M2): người dùng chọn hỏi khi lập phiếu. Phiếu trả lại hàng mua có ô **Nhà cung cấp giao bù**: tích thì số trả lại trừ vào Đã nhận / Đã lập HĐ của đơn mua, đơn mở lại phần còn phải nhận; không tích thì đơn giữ nguyên. Cách quen của các ERP lớn: trả lại theo đơn giảm số đã nhận để nhận hàng thay thế.
- CSDL 304: `vouchers.redeliver`; hàm `trade_order_qty(loại chứng từ, số lượng)` (TM âm). `TradeService`: TM giao bù gắn dòng trả lại vào dòng đơn mua của dòng hoá đơn gốc (đơn PO chưa huỷ, không có dòng nào thì báo lỗi); TM không giao bù xoá `order_line_id`; chỉ TM (không phải giảm giá) được đánh dấu. `OrderStatusSync`: tính âm; phiếu giao bù đã ghi sổ mở lại cả đơn đóng tay.
- Mọi chỗ cộng số lượng theo dòng đơn dùng `trade_order_qty`: danh sách / chi tiết đơn, tiến độ đơn (báo cáo + nguồn báo cáo tự tạo), khả năng đáp ứng, mức tồn, agent tồn kho, dự báo dòng tiền, đề nghị mua bổ sung, MRP, kiểm soát ngân sách. Đối chiếu hoá đơn với đơn mua và agent hoá đơn vẫn trừ `returned_qty` như cũ.
- Web: ô Nhà cung cấp giao bù ở chứng từ trả lại hàng mua; hướng dẫn `purchase/returns` (bước 6, kiểm tra).
- Kiểm thử: .NET 2.001; `tsc -b`, guides-check 380/380; t360 thêm bước 9 (trả lại không giao bù không gắn đơn, giao bù 5 → đơn mở lại 95 / 100, tiến độ còn 5, nhận giao bù → tự hoàn thành, bỏ ghi phiếu giao bù vẫn hoàn thành, đơn đóng tay mở lại, xoá phiếu → tự hoàn thành, giảm giá không đánh dấu được) — 0 không đạt; t361, t362 0 không đạt.

## 18/12/2026 — Đơn mua / đơn bán tự hoàn thành (303)
- Từ chạy thông (M1, B1): người dùng chọn tự "Hoàn thành" khi đủ — đơn mua: nhận đủ + hoá đơn đủ; đơn bán: giao đủ + hoá đơn đủ; chứng từ làm thiếu thì tự mở lại; vẫn đóng tay được. Cách quen của các ERP lớn (đánh dấu giao xong khi nhận / giao đủ).
- CSDL 303: `orders.auto_done`; đơn đang mở mà đã đủ được chuyển luôn (đánh dấu tự).
- `OrderStatusSync` (mới): tính đủ theo chứng từ đã ghi sổ (cùng cách tính Đã lập HĐ / Đã giao của danh sách đơn); gọi ở `TradeService` khi lưu / sửa (cả đơn của dòng cũ), ghi sổ / bỏ ghi (`RebuildAsync`, không gọi khi tính lại giá), xoá. Đổi trạng thái tay hoặc đổi trạng thái khi sửa đơn → `auto_done = false`.
- Web: danh sách đơn ghi "Hoàn thành (tự)" kèm chú thích; hướng dẫn đơn mua, đơn đặt hàng bán thêm mục Tự hoàn thành.
- Kiểm thử: .NET 2.001; `tsc -b`, guides-check 380/380; t360, t361 (thêm bỏ ghi → mở lại, ghi lại → tự hoàn thành, đóng tay giữ nguyên, mở tay rồi đủ → tự hoàn thành), t362 đều 0 không đạt.

## 18/12/2026 — Chạy thông quy trình chính (không đổi mã nguồn)
- Người dùng: "mình muốn cái quy trình cần thiết trước" → chọn chạy thông từng quy trình đầu – cuối trên đơn vị thử, ghi chỗ đứt / số sai rồi sửa. Theo dõi: docs/CHAY_THONG_QUY_TRINH_20261218.md.
- t360 mua hàng (đơn mua → nhập 2 đợt theo dòng đơn → trả lại → giảm giá được hưởng → trả tiền từ hoá đơn), t361 bán hàng (báo giá → đơn bán → phiếu giao 157 → hoá đơn → hoá đơn điện tử thử → trả lại / giảm giá → thu tiền),
  t362 sản xuất (MRP → lệnh / đơn mua → xuất NVL → báo cáo công đoạn, nhập kho tạm tính → bán → nhập lại NVL thừa → tính giá thành, giá vốn tính lại), t363 cuối kỳ (khấu hao, phân bổ CCDC, khấu trừ thuế, kết chuyển, khoá sổ, B01 / B02 / B03, 01/GTGT, mở khoá kết chuyển lại).
- Kết quả: số liệu khớp giữa chứng từ – sổ cái – kho – công nợ – báo cáo – tờ khai ở cả bốn quy trình. Phát hiện chờ người dùng chọn: đơn mua / đơn bán / lệnh sản xuất không tự "Hoàn thành" khi đã nhận / giao / lập hoá đơn đủ (M1, B1, S1); trả lại hàng mua không mở lại SL còn phải nhận của đơn (M2).
- Sai ở kỳ vọng bài thử (không phải lỗi phần mềm), đã sửa: tổng đơn mua, thuế đầu vào gộp một dòng, xuất NVL gộp một dòng, bán thành phẩm ghi 5112, khoá chỉ tiêu tờ khai không có tiền tố.
- Kiểm thử: t360, t361 còn 1 phép kiểm không đạt mỗi bài (trạng thái đơn — chờ quyết định); t362, t363 0 không đạt. Đã dọn T360–T363.

## 18/12/2026 — Lịch ngày, tải năng lực dùng giờ chuẩn bị theo ma trận
- Người dùng chọn lấy giờ chuẩn bị theo bảng giờ, ca lần xếp gần nhất (lịch ngày chỉ chia theo ngày, không biết việc liền trước trên máy). Cách quen của phần lập lịch chi tiết: giờ chuẩn bị phụ thuộc thứ tự xác định khi xếp trên nguồn lực, tải nguồn lực theo giờ đã xếp. Không đổi CSDL (migration kế tiếp vẫn 303).
- Giờ còn lại của công đoạn có nhóm chuẩn bị dùng `shift_setup_hours` (chưa có thì giờ quy trình): `ScheduleEndpoints.OpRow.SetupUsed` → bảng lịch, xem trước / lưu lịch (FiniteSchedule), dời công đoạn, xếp giờ, ca; `RoutingStore.LoadAsync` → tải năng lực, chi tiết ô; giờ còn lại ở công đoạn lệnh. MRP dự kiến vẫn theo quy trình.
- `ShiftOp.RoutingSetup` (mới): giờ quy trình khi ma trận không có dòng, tách khỏi `Setup` (giờ đã nằm trong giờ từng ngày) — test đầu tiên lộ ra: gộp hai giá trị thì xếp lại coi việc vừa có chuẩn bị 0 là "không mất giờ" khi chưa biết máy, đổi thứ tự.
- Đổi trung tâm làm thay (`SwitchAsync`), sửa trung tâm / nhóm / giờ chuẩn bị ở công đoạn lệnh: xoá `shift_setup_*` để không dùng giờ cũ.
- API trả thêm: bảng lịch `setup_hours`, `routing_setup_hours`; chi tiết tải `setup_hours`, `routing_setup_hours`; công đoạn lệnh `shift_setup_hours`. Web: chú thích thẻ công đoạn bảng lịch và hộp công đoạn ghi "chuẩn bị … giờ theo bảng giờ, ca (quy trình … giờ)"; chi tiết tải có cột Chuẩn bị; Giờ còn lại của công đoạn lệnh có dấu * kèm chú thích. Hướng dẫn costing/operations (Tải năng lực, Chuẩn bị theo thứ tự).
- Kiểm thử: .NET 2.001 (SetupMatrixTests thêm: xếp lại với giờ chuẩn bị đã nằm trong lịch ngày ra cùng kết quả); `tsc -b`, guides-check OK; t359 (lần đầu theo quy trình 2 / 2 / 2; sau giờ, ca: bảng lịch 2 / 1,5 / 1, ô tổ sơn 4,5 thay 6, tải năng lực 4,5, chi tiết ô, công đoạn lệnh; xem trước / lưu lịch lại lưu 2 / 1,5 / 1, giờ, ca không đổi; tắt gom: 2,5; đổi nhóm ở lệnh bỏ giờ cũ) — TẤT CẢ OK; UI erp-370 7/7 (ảnh đã xem); hồi quy t326, t329, t342, t348, t353, t354, t355, t357, t358 OK.

## 18/12/2026 — Tự gom việc cùng nhóm chuẩn bị (302)
- Người dùng chọn: gom trong ngày (không đổi ngày của lịch ngày), bật theo trung tâm, hết nhóm thì sang nhóm đổi ít giờ nhất. Cách quen của phần lập lịch chi tiết: tối ưu thứ tự trên một nguồn lực theo ma trận chuẩn bị, gom thành đợt cùng nhóm.
- CSDL 302: `work_centers.setup_sequence`.
- Miền: `SetupMatrix` nhận các trung tâm gom (`AnySequenced`, `Sequenced`). `ShiftPlan.DayLoop` lấy việc kế bằng `Next`: trung tâm gom thì trong các việc của trung tâm còn trong ngày (công đoạn trước của chuỗi đã xếp) chọn việc có giờ chờ (máy trống / công đoạn trước) + giờ chuẩn bị theo việc liền trước nhỏ nhất, bằng nhau theo thứ tự lệnh, việc dở từ hôm trước làm tiếp trước. Không có trung tâm gom: giữ nguyên thứ tự cũ.
- Sửa lỗi của 301: việc đầu tiên trên máy ở các ngày sau tìm việc liền trước theo giờ hiện tại nên không thấy việc cuối ngày trước (tính như chưa biết nhóm) — nay tìm theo giờ vào ca (`Begin`), cả công đoạn ghim.
- Máy chủ: `GET /production-ops/setup` trả thêm `centers` (cờ gom, có khai ca); `PUT /production-ops/setup/sequence` (trung tâm thuộc đơn vị, không bật trung tâm ngừng dùng; có đổi thì xếp lại giờ, ca, nhật ký "SON bật / tắt"); bảng giờ, ca trả `setup_sequence` của trung tâm.
- Web: thẻ Chuẩn bị theo thứ tự có mục "Tự gom việc cùng nhóm trong ngày" (tích trung tâm, báo chưa lưu, Lưu); bảng giờ, ca ghi "gom nhóm" dưới tên trung tâm. Hướng dẫn costing/operations (bước 5 và hai ghi chú, bỏ câu "không tự gom").
- Kiểm thử: .NET 2.000 (SetupMatrixTests thêm 4: gom cùng màu trong ngày / trung tâm không bật giữ thứ tự; nhóm kế đổi ít giờ nhất, ngày sau không kéo lên; chờ công đoạn trước tính là giờ mất; việc đầu ngày sau theo việc cuối ngày trước); `tsc -b`, guides-check 380 / 380; t358 (chưa gom trắng–đen–trắng; kiểm đầu vào 400; bật gom: trắng 8–10, trắng 10–11 (0), đen 11–13:30 (0,5); lệnh ngày kia không kéo lên, đổi đen → trắng 1,5; máy in không bật giữ thứ tự; lưu lại không đổi; danh sách, bảng giờ, ca ghi gom; tắt gom về như cũ; nhật ký) — TẤT CẢ OK; UI erp-369 9/9 (ảnh đã xem); hồi quy t351, t353, t354, t355, t357 OK.

## 18/12/2026 — Thời gian chuẩn bị phụ thuộc thứ tự (301)
- MES còn lại, việc 4c (theo ngành nghề). In, sơn, nhựa, dệt nhuộm, thực phẩm: giờ chuẩn bị máy tuỳ việc chạy trước (đổi màu đậm → nhạt lâu hơn, cùng khuôn chạy liền không lắp lại). Cách quen của phần lập lịch chi tiết: khoá / nhóm chuẩn bị trên công đoạn, ma trận đổi từ nhóm → nhóm theo nguồn lực (hoặc chung), dòng tổng quát "từ bất kỳ"; không có dòng thì dùng giờ chuẩn bị của công đoạn.
- CSDL 301: `setup_groups` (mã duy nhất theo đơn vị), `setup_matrix` (trung tâm trống = mọi trung tâm, từ nhóm trống = bất kỳ, sang nhóm, giờ 0–1.000, ghi chú; duy nhất theo bộ ba); `routing_operations.setup_group_id`, `production_order_operations.setup_group_id` (chụp từ quy trình, cả lệnh làm lại), `shift_setup_hours`, `shift_setup_from`.
- Miền: `SetupMatrix.Hours(center, from, to)` — trung tâm này đúng cặp → trung tâm này từ bất kỳ → mọi trung tâm đúng cặp → mọi trung tâm từ bất kỳ; cùng nhóm chỉ dòng riêng, không có thì 0; chưa biết nhóm trước chỉ dòng "bất kỳ"; không khớp → giờ quy trình. `ShiftPlan`: `ShiftOp.Group`, `Setup` (giờ chuẩn bị quy trình đã nằm trong giờ còn lại); lúc đặt phần đầu tiên tìm việc kết thúc gần nhất trước đó trên các làn được chọn (lịch sử làn), đổi giờ cần = giờ còn lại − giờ quy trình + giờ ma trận (nhiều máy: lấy máy đổi lâu nhất); bớt quá phần của ngày thì trừ dần ngày sau; công đoạn ghim mang nhóm thì xếp hai lần để biết việc liền trước. Kết quả `SetupHours`, `SetupFrom`.
- Máy chủ: `/production-ops/setup` (nhóm kèm số công đoạn quy trình / lệnh mở dùng, dòng ma trận), thêm / sửa nhóm (409 trùng mã), xoá nhóm (409 khi đang dùng; dòng ma trận xoá theo; xếp lại giờ, ca), `PUT /matrix` lưu cả ma trận (kiểm nhóm, trung tâm, giờ, trùng), xếp lại giờ, ca, nhật ký. Quy trình, sửa công đoạn lệnh nhận `setup_group_id` (quy trình: nhóm đang dùng). Bảng giờ, ca trả `setup_group`, `setup_from`, `setup_hours`, `routing_setup_hours`.
- Web: Công đoạn & năng lực, thẻ mới **Chuẩn bị theo thứ tự** (nhóm; ma trận dạng Bảng chéo theo trung tâm / Danh sách, Lưu ma trận); cột Nhóm chuẩn bị ở quy trình công nghệ và hộp Sửa công đoạn của lệnh (khi có nhóm); bảng giờ, ca ghi mã nhóm trên thanh, chú thích và hộp ghim ghi "Chuẩn bị … giờ (đổi A → B; quy trình … giờ)". Hướng dẫn costing/operations (mục mới), costing/production-orders.
- Kiểm thử: .NET 1.996 (SetupMatrixTests 5: thứ tự tìm dòng, cùng màu bỏ chuẩn bị, đổi lâu hơn quy trình, việc đang chạy làm mốc, hai máy lấy đổi lâu nhất, bớt trừ ngày sau, ghim); `tsc -b`, guides-check 380 / 380; t357 (nhóm sai đầu vào 400 / 409; lệnh chụp nhóm; chưa ma trận: 1 / 0 / 1 giờ; ma trận 2 dòng: 8–11:30, 11:30–14:30, 14:30–16; bảng giờ, ca trả đổi TRANG → DEN 0,5 / quy trình 1; ghim đen 8:00 đổi thứ tự → trắng 1,5 từ DEN; đổi nhóm ở lệnh; xoá nhóm đang dùng 409, nhóm chưa dùng xoá kèm dòng ma trận; ngừng dùng chặn quy trình; nhật ký) — TẤT CẢ OK; UI erp-368 13/13 (ảnh đã xem); hồi quy t353, t354, t355 OK.

## 18/12/2026 — Đọc thước đo điện tử ở trạm (không đổi CSDL)
- MES còn lại, việc 4b (theo ngành nghề). Thước cặp, panme, đồng hồ so điện tử nối máy tính theo hai kiểu phổ biến: bộ chuyển kiểu bàn phím USB (gõ số + Enter vào ô đang chọn) và cổng nối tiếp RS-232 / cổng COM ảo qua USB (gửi một dòng mỗi lần bấm nút trên thước, đầu dòng có thể có mã kênh như `01A+00012.345`).
- Thiết kế (chỉ web): `web/src/xuong/gauge.ts` — Web Serial (Chrome, Edge trên máy tính, trang https / localhost), một kết nối cho cả trạm, chống nối hai lần cùng lúc, nối lại cổng đã cho phép khi mở hộp đo, đọc theo dòng (CR / LF), lấy số cuối dòng (`parseReading`), lỗi khung / chẵn lẻ đọc tiếp, rút thước thì báo. Thông số cổng (tốc độ, bit dữ liệu, chẵn lẻ, bit dừng) nhớ trên máy (`xg.gauge`), không gửi về máy chủ.
- Hộp đo ở trạm: dải thước (Nối thước / Ngắt thước / Cài cổng; không hỗ trợ Web Serial thì chỉ hướng dẫn thước kiểu bàn phím), số thước vào ô đang chọn nếu trống, không thì ô trống kế tiếp, rồi sang ô trống sau; đã đủ số hoặc dòng không có số thì báo, không ghi đè; Enter trong ô đo sang ô kế (thước kiểu bàn phím); máy không cảm ứng thì con trỏ đặt sẵn ô đo đầu. Hướng dẫn costing/shopfloor.
- Kiểm thử: `tsc -b`, guides-check 380 / 380; UI erp-367 13/13 trên dữ liệu t338 (cổng nối tiếp giả lập: mở cổng 2400 7E1, "01A+00500.012" → 500,012, "+500.1 mm" → 500,1, không ghi đè, dòng lỗi, đủ số, đo lại ô đỏ, ngắt đóng cổng, Enter sang ô kế, tự nối lại, ghi phiếu đạt; ảnh đã xem); t338 OK.

## 18/12/2026 — Đo tại trạm theo số sản phẩm và sau thay dao (300)
- MES còn lại, việc 4a (theo ngành nghề). Gia công cơ khí đo theo số chi tiết (mỗi N cái, tính từ bộ đếm máy) và đo lại sau khi thay dao — dao, mũi khoan, lưỡi cắt không quản lý như khuôn (285 chỉ bắt đo lại khi lắp khuôn).
- CSDL 300: `routing_operations.sample_every_qty`, `sample_tool_change` (ràng buộc cấu hình đo dựng lại); bảng `shopfloor_tool_changes` (trạm, lượt, giờ, dao, lý do mòn / gãy, mẻ / định kỳ / khác, người thay, ghi chú; `client_id` duy nhất cho gửi bù); `qc_station_samples` thêm lúc đo `count`, `tool`, cột `counter_qty`, `tool_change_id`.
- Miền: `StationSampling.NextDueQty` (số đếm của lần đo gần nhất có số đếm + N, chưa đo thì N), `ToolOk` (lần đo Sau thay dao / sản phẩm đầu gần nhất sau lần thay phải đạt), `FinishBlock` chặn kết thúc khi đã thay dao chưa đo đạt; `ValidateConfig` thêm hai lúc đo.
- Máy chủ: `/station/me` trả `every_qty`, `run_count` (= `MachineEndpoints.QtySinceAsync` từ đầu lượt; trạm không nối máy thì trống), `next_qty`, `tool_change`, `last_tool_change`, `tool_ok`; phiếu đo ghi số đếm lúc đo, lúc đo Sau thay dao gắn lần thay gần nhất (lượt chưa thay thì báo lỗi). `POST /station/tools/change` (người thay phải đang đăng nhập, gắn lượt đang chạy, trả `measure`). Văn phòng: danh sách phiếu có `counter_qty`, `tool`; `GET /qc/station-tool-changes` (lọc ngày giờ Việt Nam, cột `checked_by` = phiếu đo kiểm lần thay).
- Web: quy trình công nghệ, hộp Đo tại trạm có Đo mỗi … sản phẩm, Đo sau thay dao (cột ghi "50 cái · thay dao"); trạm có nút Thay dao (nhớ mã dao trên máy, gửi bù khi mất mạng; công đoạn đo sau thay dao thì mở luôn hộp đo), dải đo kiểm báo đến hạn theo số đếm, trạng thái sau thay dao, hộp đo chọn sẵn lúc đo phù hợp; Điều hành xưởng, thẻ Đo tại trạm có cột Số đếm, Sau thay dao và chế độ xem Thay dao. Hướng dẫn costing/operations, costing/shopfloor.
- Kiểm thử: .NET 1.991 (StationSamplingTests +2); `tsc -b`, guides-check 380 / 380; t356 (cấu hình sai 400; máy đếm 62 → đến hạn ở 50, phiếu ghi số đếm 62, hạn tiếp 112; thay dao sai đầu vào 400, gửi lại không trùng; chưa đo / đo không đạt thì kết thúc 409, đo đạt thì kết thúc; thay dao ngoài lượt không gắn lượt; văn phòng: số đếm, cột sau thay dao, các lần thay và phiếu kiểm) — TẤT CẢ OK; UI erp-366 14/14 (ảnh đã xem); hồi quy t338, t351 OK.

## 18/12/2026 — Ghim cả chuỗi công đoạn trên bảng giờ, ca (không đổi CSDL)
- MES còn lại, việc 3c. Kéo thả một công đoạn thường kéo theo các công đoạn sau của lệnh (cách quen của bảng lập lịch: dời cùng các công đoạn sau).
- Thiết kế: `PUT /production-ops/{id}/pin` nhận `chain`; ghim công đoạn được kéo như cũ (tách thành `PinOneAsync`), rồi từng công đoạn sau của dòng lệnh (còn giờ) ghim lúc công đoạn trước xong (làm tròn lên phút, không trước bây giờ), cùng cách thả (chèn / chỉ giờ trống / cho chồng), mỗi lần xếp lại giờ, ca để công đoạn sau thấy giờ xong thật của công đoạn trước. Đang chạy ở trạm: bỏ qua; trung tâm chưa gán ca: dừng chuỗi, có lưu ý. Lưu ý của công đoạn sau có tiền tố "Công đoạn N:", lưu ý trễ hạn chỉ giữ lần cuối; trả `chain` (giờ từng công đoạn). Nhật ký từng công đoạn ghi "theo chuỗi từ công đoạn N".
- Ghim không kéo chuỗi mà công đoạn sau đã ghim / đang chạy trước khi công đoạn này xong: lưu ý gợi ý ghim kèm cả công đoạn sau. `DELETE …/pin?chain=true` bỏ ghim cả các công đoạn sau, trả `cleared`.
- Web: ô Kéo cả công đoạn sau (nhớ trên máy), nhãn kéo ghi, thông báo ghi giờ từng công đoạn của chuỗi; hộp ghim có ô Cả các công đoạn sau của lệnh, nút Bỏ ghim cả chuỗi. Hướng dẫn costing/operations.
- Kiểm thử: .NET 1.989; `tsc -b`, guides-check 380 / 380; t355 (chèn cả chuỗi từ 13:00 → May 15–16, dừng ở Đóng gói chưa gán ca; chèn 8:00 → May 10–11 đẩy bàn ra 11–15; bỏ ghim cả chuỗi cleared 2; chỉ giờ trống cả chuỗi → May vào 11–12, bàn giữ, lưu ý "Công đoạn 20:"; cho chồng cả chuỗi; không kéo chuỗi → lưu ý May ghim trước; bỏ ghim lẻ / cả chuỗi khi không còn ghim 400; nhật ký 4 lần theo chuỗi) TẤT CẢ OK; ui/erp-365 9 / 9 OK (đã xem ảnh); hồi quy t348, t354 TẤT CẢ OK.

## 18/12/2026 — Cách thả trên bảng giờ, ca: chèn / chỉ giờ trống / cho chồng (299)
- MES còn lại, việc 3b. Cách quen của bảng lập lịch theo giờ: thả kiểu chèn (đẩy việc sau), lấp khoảng trống (không đẩy ai), hoặc cho chồng (bỏ qua năng lực, người lập lịch tự chịu).
- Thiết kế: **Chèn** như 293. **Chỉ giờ trống** tính lúc thả — `ShiftPlan.FirstGap` đi theo ca từ giờ thả, `ShiftPlan.Conflict` đếm số máy việc khác đang chiếm (đoạn giờ, ca đang lưu của trung tâm, bỏ chính công đoạn đang dời) + số máy công đoạn > số máy trung tâm thì thử lại từ lúc việc sớm nhất xong; được giờ thì ghim chèn vào đó (không cần cột mới, xếp lại sau vẫn là ghim chèn). **Cho chồng**: cột mới, xếp đúng giờ ghim không tránh việc khác và không thêm khung bận (việc khác không dời, ghim chèn sau không bị chặn bởi nó); ghim cho chồng xếp sau ghim chèn.
- CSDL: `299_shift_pin_overlap.sql` — `production_order_operations.shift_pin_overlap`; mọi chỗ bỏ ghim (dời ngày, lập lại lịch, sửa công đoạn, bỏ ghim) đặt lại false.
- API: `PUT /production-ops/{id}/pin` nhận `mode` (insert | gap | overlap; sai → 400); lưu ý: chỉ giờ trống nêu giờ thả và khoảng trống tìm được, cho chồng nêu việc bị chồng khi vượt số máy; nhật ký ghi cách thả. Bảng giờ, ca trả `pin_overlap`. `ShiftPlanStore.Windows` dùng chung cho xếp lại và tìm khoảng trống.
- Web: thanh công cụ bảng giờ, ca có ô Khi thả (nhớ trên máy), nhãn kéo ghi cách thả, hộp ghim có Cách đặt; thanh ghim cho chồng viền đứt đỏ. Hướng dẫn costing/operations (Kéo thả trên bảng giờ, ca).
- Kiểm thử: ShiftPlanTests thêm 3 bài, .NET 1.989; `tsc -b`, guides-check 380 / 380; t354 (chèn tạo lỗ 8–9; cách thả sai 400; chỉ giờ trống 13:00 → 15:00 có lưu ý, việc khác giữ; vào lỗ 8–9; B 2 giờ → 13:00; chèn đẩy B; cho chồng B không dời, lưu ý chạy chồng, xếp lại giữ, bảng ghi pin_overlap; ghim chèn A trùng chỗ cho chồng không bị chặn; bỏ ghim / dời ngày xoá cờ; nhật ký) TẤT CẢ OK; ui/erp-364 11 / 11 OK (đã xem ảnh); hồi quy t347, t348, t353 TẤT CẢ OK.

## 18/12/2026 — Số máy làm thêm giờ, nhắc vượt giới hạn ở Việc cần làm (298)
- MES còn lại, việc 3a. Trước đây khung làm thêm coi như mọi máy của trung tâm cùng chạy; thực tế thường chỉ một số máy (một tổ) tăng ca.
- CSDL: `298_overtime_units.sql` — `work_center_overtime.units` (trống = mọi máy; 1…số máy của trung tâm).
- Năng lực: `WorkCalendar` nhận các lần làm thêm từng ngày (giờ, số máy) — `OvertimeCapacity` = Σ giờ × số máy làm thêm × hiệu suất; `Rate(d, m)` (lịch theo ngày, xếp lịch hữu hạn) = giờ trong ca × m / số máy + Σ giờ làm thêm × min(m, số máy làm thêm) — công đoạn 1 máy vẫn dùng trọn khung làm thêm 1 máy (trước chia đều theo tỷ lệ máy). Giờ làm thêm theo luật (`OvertimeHours`, cảnh báo) vẫn là giờ đồng hồ.
- Bảng giờ, ca: khung làm thêm mang `Lanes`; `ShiftPlan.Walk` bỏ khung khi công đoạn chiếm làn ≥ số máy làm thêm (việc ở Máy N+1… dồn sang ca sau). Bảng ghi "(N máy)", sọc làm thêm chỉ phủ N hàng đầu.
- API: thêm / sửa nhận `units` (kiểm 1…số máy), danh sách trả `units`, `center_units`, `machine_hours`; nhật ký ghi số máy. Việc cần làm: mục `overtime-limit` — cảnh báo giới hạn (ngày, ngày nghỉ, tháng, năm cộng dồn) của các lần làm thêm từ hôm nay tới 31 ngày tới.
- Web: thẻ Làm thêm giờ có cột Số máy (N / tổng, hoặc "mọi máy"), Giờ máy (có tổng), ô Số máy làm thêm trong hộp thêm / sửa. Hướng dẫn costing/operations (Làm thêm giờ, bảng giờ, ca), costing/oee.
- Kiểm thử: OvertimeTests thêm 2 bài, .NET 1.986; `tsc -b`, guides-check 380 / 380; t353 (chặn 0, 3 máy; 1 / 2 máy, 3 giờ máy; năng lực 17 = 2 × 7 + 1 × 3; lịch ngày áo 10 + quần 7 giờ cùng ngày; áo ở Máy 1 dùng khung làm thêm, quần chỉ ca C1; bảng ghi lanes 1; bỏ giới hạn → 20, sửa chặn 5, đặt lại 1 → 17; nhật ký; Việc cần làm nhắc khi vượt 50%, không nhắc khi ngoài 31 ngày) TẤT CẢ OK; ui/erp-363 13 / 13 OK (đã xem ảnh); hồi quy t347, t348 TẤT CẢ OK.

## 18/12/2026 — OPC UA đăng nhập máy chủ bằng chứng thư người dùng X.509 (297)
- MES còn lại, việc 2. Chuẩn OPC UA (Part 4, X509IdentityToken): máy khách gửi chứng thư người dùng và chữ ký bằng khoá riêng trên chứng thư máy chủ + nonce; máy chủ đối chiếu với danh sách người dùng được phép. Cách quen của các bộ đọc OPC UA công nghiệp: chọn chứng thư + khoá riêng trên máy khách, hoặc dùng chứng thư do tổ chức chứng thực của đơn vị cấp.
- Thiết kế: ô `user_auth` = anonymous | username | certificate (cấu hình cũ có tên đăng nhập vẫn là username). Chứng thư: `auto` — bộ thu tự tạo RSA 2048 SHA-256 hạn 5 năm (pki/user/private/user.pfx chỉ trên máy bộ thu, pki/user/certs/user.der đưa người quản trị máy chủ), báo dấu vân tay, chủ thể, hạn về ERP; `file` — tệp .pfx / .p12 đơn vị cấp đặt trên máy bộ thu (đường dẫn đầy đủ), mật khẩu trong biến môi trường. ERP không nhận khoá riêng, mật khẩu (từ chối user_cert_password, private_key, user_cert_pfx).
- Bộ thu: kiểm máy chủ có nhận cách đăng nhập đã chọn ở điểm cuối không (báo các cách máy chủ nhận); chứng thư hết hạn; tệp thiếu / sai mật khẩu (nêu tên biến, không lộ mật khẩu); máy chủ từ chối (BadIdentityTokenRejected / Invalid, BadUserAccessDenied, BadUserSignatureInvalid) → lỗi nêu dấu vân tay chứng thư cần gán quyền.
- Sửa lỗi cũ: bộ thu gửi chứng thư với tên trường `notAfter`, ERP đọc `not_after` nên hạn chứng thư của bộ thu chưa bao giờ về ERP — `CertInfo` đặt tên trường snake_case.
- CSDL: `297_opcua_user_cert.sql` — `machine_gateways.user_cert`. API: kiểm cấu hình OPC UA, `/gateway/data` nhận `user_cert`, danh sách bộ thu trả `user_cert`. Web: hộp Gắn máy có Đăng nhập máy chủ, Chứng thư lấy từ, đường dẫn tệp, biến môi trường; khung bộ thu hiện chứng thư người dùng (dấu vân tay, hạn). Hướng dẫn costing/shopfloor, README bộ thu.
- Kiểm thử: MachineTests thêm 1 bài, .NET 1.984; `tsc -b`, guides-check 380 / 380; t352 (máy chủ asyncua SignAndEncrypt chỉ nhận chứng thư, danh sách người dùng được phép; 9 lỗi cấu hình; chứng thư tự tạo bị từ chối → lỗi nêu dấu vân tay = dấu vân tay ERP thấy, hạn 5 năm; tệp PFX đọc được, đếm 30; sai mật khẩu; thiếu tệp; ẩn danh, tên / mật khẩu bị máy chủ từ chối, báo cách máy chủ nhận; gán quyền → chứng thư tự tạo đọc được) XONG; erp-362 7 / 7 OK (ảnh đã xem); hồi quy t334 XONG.

## 18/12/2026 — Tổ trưởng duyệt sản lượng tại trạm (296)
- Người dùng chọn làm hết phần MES còn lại (18/12); việc 1: tổ trưởng duyệt sản lượng ngay ở máy tính bảng trạm, không phải lên văn phòng.
- Thiết kế (mặc định, không tự bịa quy định): tổ trưởng là công nhân đánh dấu `is_leader`, phạm vi theo cột Tổ (trùng đúng tên tổ); luôn hỏi PIN (kể cả đơn vị đăng nhập trạm bằng thẻ) vì là xác nhận số tính lương; không giữ phiên — mỗi yêu cầu gửi kèm mã + PIN, sai 5 lần khoá 5 phút như đăng nhập; phạm vi 7 ngày gần nhất (giờ VN), tháng chưa chốt; không tự duyệt / tự sửa dòng của mình (tách người làm — người duyệt); cần mạng (không qua hàng đợi); hộp tự đóng sau 2 phút để yên.
- CSDL: `296_station_leader_confirm.sql` — `shopfloor_workers.is_leader`; `production_report_workers.confirmed_worker_id, confirmed_station_id`; `production_worker_output_history.worker_id, station_id`.
- API: `POST /station/leader/lines | confirm | edit` (tệp `StationLeader.cs`, `StationEndpoints` thành partial); `/station/me` trả `has_leaders`. Văn phòng: `LineSelect` trả `confirmed_name` (người dùng, hoặc "tên (tổ trưởng, trạm X)"), `confirmed_at`; lịch sử ghi tổ trưởng / trạm; văn phòng xác nhận, bỏ xác nhận, sửa (tháng mở) thì xoá dấu tổ trưởng. Công nhân: ô Tổ trưởng (phải có tổ), cột Excel "Tổ trưởng" (x / có / 1; trống giữ như cũ; khác = bỏ); không xoá được công nhân đã duyệt / có lịch sử duyệt. Kiểm số sửa dùng chung `ShopfloorOutputEndpoints.EditReason`.
- Web: trạm có nút Tổ trưởng duyệt (khi đơn vị có tổ trưởng, mờ khi mất mạng) → mã + PIN → sổ duyệt (Chưa xác nhận / Tất cả, Xác nhận tất cả, Xác nhận đã chọn, Bỏ xác nhận, Sửa số có lý do; dòng của mình chỉ xem). Sản lượng công nhân: cột Người xác nhận. Thẻ Công nhân: cột, ô Tổ trưởng. Hướng dẫn costing/shopfloor, costing/worker-output.
- Kiểm thử: .NET 1.983; `tsc -b`, guides-check 380 / 380; t351 (tổ trưởng không tổ, Excel cột Tổ trưởng, không phải tổ trưởng 403, sai PIN, màn tổng xưởng, phạm vi cùng tổ, xác nhận 3 dòng → 1 (bỏ dòng của mình, tổ khác), người xác nhận / lịch sử, bỏ xác nhận, tổ trưởng khác duyệt dòng tổ trưởng, sửa: thiếu lý do / tự sửa / tổ khác / lỗi > làm / không đổi / đổi về chưa xác nhận, văn phòng xác nhận xoá dấu tổ trưởng, ngoài 7 ngày, tháng đã chốt, không xoá tổ trưởng đã duyệt, bỏ tổ trưởng, khoá 5 phút) XONG; erp-361 13 / 13 OK (ảnh đã xem); hồi quy t333, t348, t350 đạt.

## 18/12/2026 — Biểu đồ p tỷ lệ hỏng từ báo cáo công đoạn (295)
- Người dùng chọn (18/12): phạm vi = trung tâm công việc (lọc sản phẩm, máy; giới hạn chốt cho trung tâm hoặc trung tâm × sản phẩm), nhóm con = mỗi ngày, tử số = hỏng + cần làm lại, ghi điểm bất thường ngay khi lưu như 284.
- Căn cứ: biểu đồ p (TCVN 9945-2:2013 / ISO 7870-2) cho tỷ lệ đơn vị không phù hợp; với kiểm 100% hàng sản xuất, nhóm con thường là ca / ngày / lô, cỡ mẫu = sản lượng của khoảng đó nên đổi theo điểm — giới hạn tính theo cỡ mẫu từng điểm (cách đã dùng cho biểu đồ p từ 283).
- CSDL: `295_spc_operation_scrap.sql` — `qc_spc_limits.work_center_id`, `qc_spc_signals.work_center_id` (plan_id, item_id của điểm bất thường cho phép trống), ràng buộc một nguồn (kế hoạch kiểm hoặc trung tâm), chỉ biểu đồ p; khoá duy nhất giới hạn (trung tâm, sản phẩm, ngày hiệu lực), điểm bất thường (trung tâm, sản phẩm, ngày).
- Nhóm con: báo cáo lần làm đầu (`rework_for_id` trống), không tính lệnh làm lại; cỡ mẫu = đạt + hỏng + cần làm lại, không phù hợp = hỏng + cần làm lại; dòng điều chỉnh do kết luận kiểm công đoạn vào ngày kết luận; ngày chỉ có giờ không vẽ. `Spc.PBar` nhận số lẻ (kg, m), `Spc.DayKey` (D + yyyyMMdd).
- API: `GET /qc/spc?byWorkCenter=true&workCenterId&itemId&assetId&from&to`, `GET /qc/spc/wc-options` (sản phẩm đã báo, máy), `POST /qc/spc/limits` nhận `work_center_id`. `SpcSignals.EvaluateDayAsync` xét bộ của trung tâm và bộ riêng của sản phẩm — gọi khi lưu báo cáo công đoạn (văn phòng, trạm; báo cáo làm lại thì không), xoá báo cáo, kết luận / huỷ kết luận kiểm công đoạn. Danh sách điểm bất thường lọc theo trung tâm, trả `report_id` (báo cáo nhiều hàng không phù hợp nhất của ngày) để lập phiếu không phù hợp; phiếu gắn được là phiếu lập từ công đoạn ở trung tâm có báo cáo ngày đó.
- Web: màn Biểu đồ kiểm soát có chế độ Tỷ lệ hỏng công đoạn (trung tâm, sản phẩm, máy, rê chuột: lệnh, hỏng + làm lại / đã làm, lý do; dạng bảng; hộp chốt; bảng điểm bất thường theo trung tâm; hộp điểm bất thường lập phiếu từ báo cáo của ngày). Báo cáo công đoạn cảnh báo khi lưu; trạm xưởng hiện dòng "bất thường" khi gửi được số (hàng đợi `flush` trả thêm thông báo). Hướng dẫn inventory/spc, costing/operations, costing/shopfloor, costing/defects.
- Kiểm thử: SpcTests thêm 1 bài, .NET 1.983 bài; `tsc -b`, guides-check 380 / 380; t350 (20 ngày: từng điểm cỡ mẫu, p, giới hạn theo n khớp tính tay; không tính làm lại / lệnh làm lại / ngày chỉ giờ; lọc sản phẩm, ngày; 6 lỗi chặn khi chốt; chốt loại D-9; báo cáo vượt → điểm bất thường; thêm báo cáo hết vi phạm → xoá; xoá báo cáo → ghi lại; bộ riêng của sản phẩm → hai điểm; phiếu không phù hợp gắn / chặn phiếu trung tâm khác; đóng điểm; kết luận kiểm sơn 12 / 30 → điểm, huỷ kết luận → hết; xoá bộ giới hạn) + ui/erp-360 (15 mục). Hồi quy t330, t332, t335, t337, t338, t345, t348, t349.

## 18/12/2026 — Biểu đồ kiểm soát số khuyết tật c / u (294)
- Căn cứ: TCVN 9945-2:2013 (ISO 7870-2) — biểu đồ c: số khuyết tật (sự không phù hợp) khi cỡ mẫu không đổi, c̄ ± 3√c̄; biểu đồ u: số khuyết tật trên một đơn vị khi cỡ mẫu thay đổi, ū = Σc / Σn, giới hạn ū ± 3√(ū / n) theo n từng lô; LCL âm lấy 0. Khác biểu đồ p (đơn vị không phù hợp): một đơn vị có thể có nhiều khuyết tật.
- CSDL: `294_qc_defect_counts.sql` — `qc_plans.count_defects`, `defect_unit`; `qc_inspections` / `qc_checks.nonconformities`, `inspected_units`; bảng `qc_defect_counts` (phiếu kiểm × loại = danh mục lý do hỏng); `qc_spc_limits.chart` nhận `c`, `u` (như p: chỉ lưu đường tâm, chỉ tiêu trống); `qc_spc_signals.chart` (p / c / u; trống = chỉ tiêu định lượng), khoá duy nhất theo (phiếu, chỉ tiêu, biểu đồ).
- `Domain/Spc.cs`: `CBar`, `UBar`, `CLimits`, `ULimits`, `IsAttribute`. `SpcEndpoints`: biểu đồ c / u theo kế hoạch (điểm theo phiếu kiểm nhập kho và trước khi giao, chi tiết theo loại), cảnh báo số đơn vị kiểm khác nhau ở biểu đồ c, chốt đường tâm c / u, `/qc/spc/options` trả các biểu đồ dùng được. `SpcSignals`: xét riêng p, c, u của cùng một phiếu. `QcEndpoints`, `QcCheckEndpoints`: kế hoạch lưu Ghi số khuyết tật / đơn vị kiểm; lưu kết quả nhận `defect_counts` (mỗi loại một dòng, số > 0, tổng = cộng các dòng) hoặc tổng nhập tay, `inspected_units` (trống = cỡ mẫu; có số khuyết tật thì phải có cỡ mẫu / số đơn vị kiểm).
- Web: kế hoạch kiểm có ô Ghi số khuyết tật + Đơn vị kiểm; phiếu kiểm nhập kho, phiếu kiểm trước khi giao / tại công đoạn có khối Số khuyết tật trong mẫu (dòng theo loại, tổng tự cộng, khuyết tật / đơn vị); màn Biểu đồ kiểm soát chọn biểu đồ c / u, tooltip theo loại, dạng bảng có cột theo loại, bảng điểm bất thường ghi tên biểu đồ. Nhãn "giới hạn chốt" trên biểu đồ đưa lên đỉnh, sang trái vạch khi gần mép phải (trước đây đè nhãn LCL). Hướng dẫn inventory/quality, inventory/quality-checks, inventory/spc.
- Kiểm thử: SpcTests thêm 2 bài, .NET 1.982 bài; `tsc -b`, guides-check 380 / 380; t349 (kế hoạch Ghi số khuyết tật; 21 lô theo loại, tổng nhập tay, số đơn vị kiểm; c̄, ū, giới hạn từng lô so với tính độc lập; cảnh báo số đơn vị khác nhau ở c; chốt c / u; lô 20 vi phạm cả p và c → hai điểm bất thường; xoá bộ u; phiếu kiểm giao hàng 3 khuyết tật / 5 đơn vị, kế hoạch không AQL không có biểu đồ p; lỗi chặn) + ui/erp-359 (19 mục). Hồi quy t330, t335, t336, t337, t338.

## 18/12/2026 — Kéo thả trên bảng giờ, ca (293)
- Căn cứ: bảng lập lịch chi tiết của ERP lớn cho kéo thả công đoạn sang giờ / tài nguyên khác; công đoạn đã bắt đầu không kéo được; công đoạn thả được cố định (ghim) để lần xếp tự động sau không dời, muốn xếp lại phải bỏ cố định; chế độ chèn: các việc khác trên máy dời ra sau để chừa chỗ, giờ thả không trống thì tìm giờ trống kế tiếp. Hệ thống lập lịch khác cũng không đẩy việc đang có khi thả thường.
- CSDL: `293_shift_pin.sql` — `production_order_operations.shift_pin_at` (giờ bắt đầu ghim), `shift_pin_set_at` (lúc ghim: ghim trước giữ chỗ).
- `ShiftPlan`: lượt thử việc đang chạy ở trạm để biết máy bận; công đoạn ghim (theo lúc ghim) đặt liền một mạch toàn bộ giờ còn lại từ giờ ghim hoặc giờ máy trống kế tiếp (tránh việc đang chạy, ghim trước), không chờ công đoạn trước; việc xếp tự động không chen giữa khung bận (phần của ngày không vừa trước khung thì bắt đầu sau khung). Không có ghim thì kết quả như cũ (bài cũ giữ nguyên). `ShiftPlanned.PinDays`: giờ máy từng ngày của công đoạn ghim → `ShiftPlanStore` ghi lại lịch ngày, ngày bắt đầu / kết thúc.
- API: `PUT /production-ops/{opId}/pin` (giờ, trung tâm làm thay — dùng chung kiểm làm thay với dời công đoạn; chặn giờ đã qua, đang chạy ở trạm, trung tâm chưa gán ca; đặt dời tay, xếp lại giờ, ca, trả giờ đã xếp và lưu ý: giờ chọn bận / ngoài ca, trước công đoạn trước, trễ hạn — cập nhật trễ của chuỗi), `DELETE /production-ops/{opId}/pin`. Bỏ ghim khi dời ngày, lưu xếp lịch phần không cố định, lập lại lịch lệnh, sửa ngày / công đoạn của lệnh. Bảng giờ, ca trả `pin_at`.
- Web: bảng giờ, ca kéo thanh (con trỏ, bước 15 phút, nhãn trung tâm / giờ / ngày cạnh con trỏ, tô hàng đích), thả thì ghim; bấm hoặc Tab + Enter mở hộp ghim giờ (ngày, giờ, trung tâm, Bỏ ghim); thanh ghim có biểu tượng ghim. Hướng dẫn costing/operations mục Kéo thả trên bảng giờ, ca.
- Kiểm thử: ShiftPlanTests thêm 7 bài, .NET 1.980 bài; t348 (ghim, A dời sau khung ghim; ghim vào giờ bận → 11:00; ghim chạy qua ngày, lịch ngày 2 + 1; công đoạn sau chờ; trước công đoạn trước có lưu ý; xếp lại giữ ghim; sang CAT2; chặn không làm thay, chưa gán ca, giờ đã qua, 404, đang chạy ở trạm; trễ hạn rồi hết trễ; lưu xếp lịch giữ ghim; bỏ ghim; dời ngày bỏ ghim; nhật ký) + ui/erp-358 (13 mục, kéo bằng chuột). Hồi quy t326, t329, t332, t338, t342, t345, t347 + ui/erp-352, 355, 357.

## 18/12/2026 — Làm thêm giờ ngoài ca (292)
- Căn cứ: Điều 107 BLLĐ 2019; Điều 60, 61 NĐ 145/2020 (còn hiệu lực 2026): làm thêm ngày thường không quá 50% giờ làm việc bình thường của ngày, ngày nghỉ không quá 12 giờ, tháng không quá 40 giờ, năm không quá 200 giờ (300 giờ với ngành, công việc theo khoản 3 Điều 107); tiền lương làm thêm 150 / 200 / 300% thuộc HRM. ERP lớn khai làm thêm là khung giờ bổ sung trên lịch năng lực của trung tâm công việc theo ngày, năng lực cộng thêm vào lịch, không đổi năng lực bình thường dùng để tính chi phí chung cố định.
- CSDL: `292_work_center_overtime.sql` — bảng `work_center_overtime` (trung tâm × ngày × giờ bắt đầu / kết thúc, kết thúc ≤ bắt đầu là qua đêm, phút nghỉ, ghi chú), `company_settings.overtime_year_limit` (200 / 300).
- `Domain/Overtime.cs`: khung giờ, số giờ, kiểm trùng (ca của trung tâm kể cả ca đêm hôm trước, lần làm thêm khác), cảnh báo giới hạn theo trung tâm (ngày thường 50% giờ bình thường = ca dài nhất trừ nghỉ, ngày nghỉ 12 giờ, tháng 40 giờ, năm theo tuỳ chọn) — chỉ cảnh báo, không chặn. `WorkCalendar`: `Capacity` = `NormalCapacity` + `OvertimeCapacity`; `PlannedCapacity` (công suất bình thường 286) không tính làm thêm.
- `Features/ShiftCalendar.cs`: nạp ca, giờ nghỉ, làm thêm một lần; khung làm thêm là một "ca" mã `Làm thêm` (mã dành riêng, khai ca bị chặn) cho xếp giờ, ca, bảng giờ, ca, OEE (thời gian có kế hoạch), ca hiện tại ở điều hành xưởng và trạm.
- API `/production-ops/overtime`: GET (khoảng ngày, trung tâm; dòng, tổng theo trung tâm, cảnh báo), POST (nhiều trung tâm × khoảng ngày ≤ 62 ngày, chọn thứ), PUT, DELETE — mỗi lần đổi xếp lại giờ, ca. Tuỳ chọn năng lực sản xuất thêm giới hạn làm thêm năm. Lịch trung tâm, bảng lịch ghi giờ làm thêm.
- Web: thẻ **Làm thêm giờ** ở Công đoạn & năng lực (danh sách, cảnh báo, tổng, hộp thêm / sửa), bảng lịch ghi "+… làm thêm", bảng giờ, ca có khung làm thêm sọc cam, Tuỳ chọn có ô giới hạn năm. Hướng dẫn costing/operations, costing/oee, costing/shopfloor.
- Kiểm thử: OvertimeTests 5 bài, .NET 1.973 bài; t347 (9 lỗi chặn; năng lực 10 / 5; dời công đoạn dùng giờ làm thêm, giờ, ca 16:00–19:00 Làm thêm; qua đêm trùng ca bị chặn; cảnh báo 50%, ngày nghỉ 13 giờ, tháng 48 giờ; lọc thứ; giới hạn 300; OEE, điều hành xưởng; xoá → phần còn lại sang khung làm thêm ngày nghỉ) + ui/erp-357 (12 mục). Hồi quy t319, t326, t330, t332, t333, t334, t338, t341, t342, t345 + ui/erp-348, 352, 355.

## 18/12/2026 — Đơn bán lấy hàng từ kho khác: đổi kho xuất, chia dòng theo kho (không đổi CSDL)
- Căn cứ: ERP lớn xác nhận đơn bán từ kho / nhà máy thay thế bằng cách tách dòng đơn thành các dòng con theo từng nơi xuất (giữ giá, chiết khấu của dòng gốc); hệ thống quản lý đơn hàng phổ biến cho tách dòng chưa giao thành nhiều dòng khác kho / ngày, phần đã giao giữ ở dòng gốc. Phần mềm kế toán phổ biến chỉ có kho theo dòng, người dùng tự sửa đơn.
- `Domain/OrderLineSplit.cs`: tiền của phần chuyển và phần còn lại — thành tiền = số lượng × đơn giá (đơn vị quy đổi: theo số lượng quy đổi, phải tròn 3 số lẻ), chiết khấu theo tỷ lệ / thuế tính lại; chiết khấu nhập bằng tiền chia theo số lượng, phần lẻ ở dòng gốc. `AtpSources.Spread`: gợi ý chia phần thiếu theo thứ tự gợi ý, chỉ kho về kịp hạn.
- `AvailabilityEndpoints`: `POST /atp/lines/{id}/split` (`parts: [{warehouse_id, quantity}]`) — đơn bán đang thực hiện, phạm vi dữ liệu (đơn, kho), kho đang dùng không phải kho đi đường / 157 / gia công, không trùng kho hiện tại; chỉ phần chưa lập phiếu giao / hoá đơn (cả chứng từ nháp). Chuyển cả dòng chưa giao sang một kho = đổi `warehouse_id`; còn lại thêm dòng ngay sau dòng gốc (dời số dòng), dòng gốc giữ id và liên kết; tổng đơn cộng lại theo dòng; nhật ký. `/sources` trả thêm `suggest`.
- Web: hộp Nguồn khác (Khả năng đáp ứng đơn bán) — dòng Gợi ý xuất thẳng + nút Chia theo gợi ý, nút Xuất từ kho này ở mọi kho (cạnh Lập lệnh điều chuyển với kho nhà máy khác), hộp xác nhận. Hướng dẫn sales/availability, sales/orders.
- Kiểm thử: OrderLineSplitTests 4 bài + AtpSourceTests thêm 1, .NET 1.968 bài; t346 (gợi ý K3 12 + K2 2; 9 lỗi chặn; chia 20 → K1 6 / K3 12 / K2 2, bàn dời xuống dòng 4, tổng đơn không đổi, kiểm đáp ứng đủ; đổi cả dòng K3 → K2 không thêm dòng; đã lập hoá đơn nháp 2 → chỉ chuyển 3, sửa đơn sau khi chia vẫn lưu; đơn nháp bị chặn); ui/erp-356. Hồi quy: t341 + ui/erp-351, t317 + ui/erp-323, t328, t221, t205, t332, t297.

## 18/12/2026 — Xếp lại giờ, ca theo tiến độ xưởng (291)
- Căn cứ: hệ thống lập lịch chi tiết phổ biến xếp lại phần còn lại khi xưởng xác nhận công đoạn; công đoạn đã bắt đầu được neo theo giờ bắt đầu thực tế, thời gian còn lại = dự kiến − phần đã làm; người lập lịch chọn tự xếp lại hay xếp tay. Giờ, ca (289) trước đây chỉ lập lại khi lưu lịch, dời công đoạn.
- CSDL: `291_shift_replan.sql` — `company_settings.shift_replan` (auto / manual, mặc định auto), `production_order_operations.shift_overrun`, hàng đợi `shift_replan_events` + trigger `erp_shift_replan_mark` trên `production_operation_reports` (thêm / sửa / xoá), `production_order_operations` (đổi `closed`), `production_orders` (đổi `status`), `shopfloor_runs` (bắt đầu, đổi tình trạng); chỉ ghi cho đơn vị có khai ca. Hàng đợi chỉ thêm dòng để các trạm không chờ khoá nhau.
- `ShiftPlan`: việc đang chạy ở trạm (`RunStart`, `ElapsedMinutes`) giữ máy trước các việc khác của trung tâm, không chờ công đoạn trước, giờ còn lại trừ phút máy đã chạy (bỏ lúc tạm dừng, × hiệu suất), giờ bắt đầu = giờ bắt đầu thực tế; chạy hết giờ dự kiến → `Overrun`, việc sau không bị treo. `ShiftPlanStore.RebuildAsync` đọc lượt còn mở, ghi `shift_overrun`, xoá các thay đổi đã thấy lúc bắt đầu. Tác vụ nền `shift-replan` (`ShiftReplan:IntervalSeconds` mặc định 60, `ShiftReplan:Enabled`) xếp lại các đơn vị đặt tự động, khoá xếp lịch đang bận thì để lần sau, một đơn vị lỗi không chặn đơn vị khác. `/production-ops/settings` thêm `shift_replan`; bảng giờ, ca trả `replan`, `pending`, `overrun`, `running`.
- Web: bảng giờ, ca có thanh việc đang chạy (viền, chấm xanh), dòng nhắc thay đổi chưa xếp, dòng việc chạy quá giờ; hộp Tuỳ chọn năng lực sản xuất có ô cách xếp lại giờ, ca. Hướng dẫn costing/operations, costing/shopfloor.
- Kiểm thử: ShiftPlanTests thêm 2 bài, .NET 1.963 bài; t345 (chưa khai ca không ghi; trạm bắt đầu 8 phút trước → giữ máy trước lệnh gấp, còn 4 phút; tạm dừng / chạy tiếp ghi thay đổi; chạy 18 phút > 12 phút → quá giờ, lệnh gấp bắt đầu bây giờ; kết thúc báo đủ → ra khỏi giờ, ca; chế độ chỉ nhắc: tác vụ nền không xếp, bảng nhắc, bấm xếp thì hết; kết thúc công đoạn ghi thay đổi; tác vụ có trong vận hành); ui/erp-355; hồi quy t342 (+ ui/erp-352), t338, t332, t333, t326, t330, t341.

## 18/12/2026 — Vật tư khách giao vào bảng định mức thực tế nộp hải quan (không đổi CSDL)
- Căn cứ: Điều 55 khoản 1 TT 38/2015/TT-BTC sửa bởi TT 121/2025/TT-BTC — định mức thực tế là lượng nguyên liệu, vật tư thực tế đã dùng để **gia công, sản xuất** một đơn vị sản phẩm xuất khẩu, theo mẫu 27; mẫu 27 không có chỉ tiêu loại hình (một bảng chung cho gia công và SXXK), dòng nguyên liệu gồm cả nhập khẩu và mua trong nước; mẫu 16/ĐMTT/GSQL cột Ghi chú: X mua trong nước, KXDĐM, TH, SPTN — không có dấu riêng cho vật tư bên đặt gia công cung cấp. Phần phụ lục chỉ đọc được bản OCR trên phapluat.gov.vn.
- `CustomsNormEndpoints`: lệnh của đơn nhận gia công có mã loại hình (E21 / E23 — 290) vào bảng; vật tư khách giao = phiếu đưa vào sản xuất − nhập lại từ xưởng của lệnh (sổ hàng của khách 271), định mức chia theo `toll_order_materials` (kể cả hao hụt cho phép); khoá âm `CustomsNorms.SuppliedKey` để tách khỏi cùng vật tư đơn vị tự mua; dòng khách giao ghi nhập khẩu (ghi chú trống) không theo nguồn khai; hỏng, mất ở kho và đơn không có mã loại hình không tính. Sản phẩm tự chọn thêm theo phiếu giao thành phẩm của đơn có mã loại hình. Nhắc lệnh gia công đã báo hoàn thành mà chưa có phiếu đưa vật tư khách giao.
- Web: dòng "khách giao" ở thẻ Sản phẩm, vật tư đã dùng (sửa được số dở dang). Hướng dẫn costing/customs-norms, costing/toll-orders.
- Kiểm thử: CustomsNormsTests thêm 1 bài, .NET 1.961 bài; t344 (vải khách giao 220 − 10 tách khỏi vải tự mua 105, chia cho 100 áo gia công + 50 áo tự làm; đơn trong nước, hỏng ở kho không tính; vải khai nguồn trong nước vẫn ghi nhập khẩu phần khách giao; mã, ĐVT hải quan; dở dang nhập tay; nhắc lệnh thiếu phiếu; Excel; quyết toán gia công 290 không đổi); ui/erp-354; hồi quy t321 (+ ui/erp-331, sửa bộ chọn `.mod-list` cũ), t343, t329, t290, t282.

## 18/12/2026 — Quyết toán hải quan mẫu 25, 26 (290)
- Căn cứ (đã đọc nguyên văn): Điều 60 TT 38/2015/TT-BTC sửa bởi khoản 32 Điều 1 TT 121/2025/TT-BTC (hiệu lực 01/02/2026) — báo cáo quyết toán nhập - xuất - tồn theo năm tài chính, chậm nhất ngày thứ 90 kể từ ngày kết thúc năm tài chính; theo dõi theo nguồn (nhập khẩu / mua trong nước) và loại hình; báo theo mã khai trên tờ khai, mã nội bộ khác thì có bảng chuyển mã; mẫu 25 (nguyên liệu, vật tư), mẫu 26 (sản phẩm) Phụ lục II, chỉ tiêu 25.1–25.13 và 26.1–26.13; sửa báo cáo trong 60 ngày. Mã loại hình theo QĐ 1357/QĐ-TCHQ (E21, E23, E31, E52, E54, E56, E62, A31, B13…).
- CSDL: `290_customs_settlement.sql` — `vouchers.customs_type`, `toll_orders.customs_type` (một chữ cái + hai chữ số), bảng `customs_settlements` (loại gc / sxxk, kỳ, mã hải quan, tồn đầu kỳ nhập tay, nháp / chốt + snapshot).
- `Domain/CustomsSettlement.cs`: phân cột của từng dòng sổ kho (SXXK) và từng loại chứng từ sổ hàng của khách (gia công) vào chỉ tiêu; tồn đầu kỳ ưu tiên tồn cuối báo cáo đã chốt liền trước → nhập tay → cộng theo sổ. Vật tư cả hai nguồn: số xuất nhân phần nhập khẩu (lấy cách tính của 264). Quy ra mã, đơn vị khai hải quan (bảng mã khai của 264).
- `CustomsSettlementEndpoints` (`/customs-settlements`): lập, xem (cảnh báo, lỗi), chi tiết chứng từ của từng dòng, lưu tồn đầu kỳ, chốt (kỳ trước phải chốt trước, có lỗi thì chặn), mở chốt (kỳ sau đã chốt thì chặn), xoá nháp, Excel mẫu 25, 26 theo chỉ tiêu. Việc cần làm nhắc báo cáo nháp quá 60 ngày sau kỳ. Hoá đơn mua nhập khẩu, hoá đơn bán, trả lại hàng bán, trả lại hàng mua, phiếu xuất ghi mã loại hình (bán, trả lại, xuất có thêm số, ngày tờ khai); đơn nhận gia công ghi E21 / E23.
- Web: màn `costing/customs-settlement` (Mẫu 25, Mẫu 26, Theo mặt hàng, tồn đầu kỳ; bấm đúp xem chứng từ), ô Mã loại hình ở hoá đơn và đơn nhận gia công. Hướng dẫn costing (màn mới, gia công, định mức hải quan), purchase, sales, inventory, sys.
- Kiểm thử: CustomsSettlementTests 5 bài, .NET 1.960 bài; t343 (SXXK: E31, mua trong nước, xuất sản xuất, tái xuất B13, bán nội địa, xuất khẩu E62, tái nhập A31, tỷ lệ phần nhập khẩu, quy đổi mã khai, tồn âm → lỗi, chốt / chặn chốt kỳ sau trước / mở chốt, tồn đầu kỳ lấy kỳ đã chốt; gia công: đơn E21, nhận, dùng, trả khách, giao sản phẩm; kiểm mã loại hình sai); ui/erp-353; hồi quy t321, t329, t341, t290, t291, t292, t282, t284, t205.
- Lỗi bắt được khi chạy t343: truy vấn lệnh sản xuất của gia công đọc nhầm cột `order_no` (500) — đã sửa thành `code`.

## 17/12/2026 — Xếp lịch theo giờ, ca (289)
- Căn cứ: hệ thống lập lịch chi tiết phổ biến — tài nguyên một hoạt động / nhiều hoạt động, xếp chính xác tới giờ trong thời gian làm việc của tài nguyên, thứ tự theo giờ bắt đầu; giờ làm việc khai theo trung tâm (ca là lịch giờ riêng), lệnh công việc vào khoảng trống sớm nhất, công đoạn sau sau khi công đoạn trước xong. Đề xuất kế hoạch sản xuất (267) để phần này sau khi có điều hành xưởng — nay đã có ca, giờ nghỉ (274, 280).
- CSDL: `289_shift_plan.sql` — `production_operation_slots`, `production_order_operations.planned_start_at / planned_end_at / shift_spill`, `company_settings.shift_plan_at`.
- `Domain/ShiftPlan.cs`: giờ máy từng ngày của lịch ngày đặt vào ca (`ShiftWindow.Parts`: giờ nghỉ cụ thể, hoặc số phút nghỉ chia đều như OEE); số làn = số máy, công đoạn dùng m máy chiếm m làn, thời gian = giờ máy / (m × hiệu suất); thứ tự chuỗi theo thứ tự xếp lệnh; công đoạn sau chờ công đoạn trước xong hết (kể cả khi dời tay làm lịch ngày chồng); không trước bây giờ; hết ca thì dồn sang ngày sau, quá ngày lịch đã định thì đánh dấu. `ShiftPlanStore.RebuildAsync` (sau lưu xếp lịch, dời công đoạn, `POST /production-ops/schedule/shifts`), `GET /production-ops/board/shifts`; `ScheduleEndpoints.DayPlanAsync`; `WorkCalendar.PlannedCapacity`. Trạm: `/station/jobs` xếp theo giờ dự kiến, trả giờ.
- Web: `ShiftBoard.tsx` (chế độ Theo giờ, ca của Bảng lịch), trạm ghi Dự kiến ngày giờ. Hướng dẫn costing/operations, costing/shopfloor.
- Lỗi bắt được khi xem ảnh màn hình: công đoạn sau vẫn được xếp giờ khi công đoạn trước đã bị dời sang ngày sau — đã sửa (chờ công đoạn trước xong hết), thêm bài thử đơn vị và bước trong t342.
- Kiểm thử: ShiftPlanTests 8 bài, .NET 1.955 bài; t342 (giờ từng đoạn khớp tính tay: lệnh gấp trước, tránh giờ nghỉ, hai máy song song, chờ công đoạn trước; trung tâm chưa gán ca; không vừa ca dồn ngày; dời công đoạn; bấm xếp lại; trạm theo giờ dự kiến); ui/erp-352; hồi quy t326, t332, t333, t209, t328.

## 17/12/2026 — Nhiều nhà máy: nguồn hàng khác cho đơn bán, phiếu 03/XKNB của lệnh điều chuyển (288, không đổi CSDL)
- Căn cứ: hệ thống ERP phổ biến xác nhận đơn bán theo phương án thay thế (nhà máy / kho khác) khi nơi giao không đủ, chiến lược ưu tiên đúng hạn; phiếu xuất kho kiêm vận chuyển nội bộ ghi lệnh điều động nội bộ (bắt buộc với 03/XKNB, NĐ 254/2026, QĐ 1233/QĐ-CT — đã có ở phần phiếu xuất kho điện tử).
- Khả năng đáp ứng: lệnh điều chuyển đã tính từ 270 (qua `ProductionFlowsAsync`) — sửa nhãn phần xuất điều chuyển trong diễn biến tồn (trước hiện là NVL sản xuất). `GET /atp/lines/{id}/sources`: mỗi kho khác (trong phạm vi, không phải kho đi đường / gửi đại lý) dư ra được bao nhiêu vào ngày phải gửi (ngày giao − số ngày vận chuyển ở mặt hàng theo nhà máy), ngày sớm nhất đủ; xếp `AtpSources.Rank` (đủ đúng hạn → về kịp nhiều hơn → cùng nhà máy → về sớm). `POST /atp/lines/{id}/transfer` lập lệnh điều chuyển (khác nhà máy).
- Phiếu xuất kho điện tử: phiếu chuyển kho của lần xuất / trả lại theo lệnh điều chuyển điền sẵn lệnh điều động nội bộ = số, ngày lệnh; kho nhận là kho của nhà máy nhận (trả lại: kho xuất), không phải kho đi đường (cả hộp lập phiếu lẫn nội dung phiếu). Chi tiết lệnh điều chuyển trả tình trạng phiếu của từng lần.
- Web: cột Nguồn khác + hộp gợi ý / lập lệnh ở Khả năng đáp ứng; cột Phiếu xuất kho 03/XKNB ở lệnh điều chuyển, mở thẳng hộp lập phiếu ở màn Phiếu xuất kho điện tử. Hướng dẫn sales/availability, inventory/plant-transfers, invoice/stock-transfers.
- Kiểm thử: AtpSourceTests 3 bài, .NET 1.947 bài; t341 (thiếu ở kho xuất, nguồn K2 nhà máy 2 đủ đúng hạn trước K1B cùng nhà máy dư 3, lập lệnh, đáp ứng đủ sau lệnh, diễn biến tồn hai kho, đơn mới ở kho cấp bị trừ phần đã hứa, phiếu 03/XKNB điền sẵn, phiếu nháp, lần nhận không cần phiếu); ui/erp-351; hồi quy t317 (+ ui/erp-323), t328 (+ ui/erp-338), t221, t205. Lần đầu tôi thêm luồng điều chuyển vào khả năng đáp ứng thì bị tính hai lần — t341 bắt được, đã bỏ.

## 17/12/2026 — Phân xưởng tập hợp chi phí chung (287)
- Căn cứ: TK 627 tập hợp theo phân xưởng rồi phân bổ cho đối tượng (TT 99/2025 giữ bản chất TK 627 như TT 200); hệ thống ERP phổ biến gắn mỗi trung tâm công việc với một trung tâm chi phí (một trung tâm chi phí phục vụ nhiều trung tâm công việc), chi phí vào lệnh theo số giờ hoạt động xác nhận tại công đoạn.
- CSDL: `287_work_center_cost_job.sql` — `work_centers.cost_job_id`.
- Trung tâm công việc: ô vụ việc chi phí chung (không được là vụ việc của lệnh sản xuất). `PeriodEndService.ShopHoursAsync`: giờ công / máy tháng tại trung tâm của từng phân xưởng theo vụ việc của lệnh; `PeriodEndRules.CostPools(shops:)`: chi phí ghi vụ việc phân xưởng (không chọn tính) chia theo giờ tại phân xưởng (622 giờ công, còn lại giờ máy), không theo căn cứ chung; không có giờ → lỗi. Công suất phân xưởng (286) không chọn trung tâm thì lấy trung tâm gắn vụ việc (`derived_center_ids`).
- Web: hộp trung tâm công việc có ô Vụ việc chi phí chung (phân xưởng), danh sách có cột; hộp công suất hiện trung tâm lấy theo vụ việc; sửa lưới hai cột khối máy gắn / ngày ngoại lệ bị bóp hẹp. Hướng dẫn costing/operations, costing/run.
- Kiểm thử: PlantTests thêm 2 bài, .NET 1.944 bài; t340 (gắn vụ việc, chặn vụ việc của lệnh, phân bổ 6 : 2 giờ máy và 2 : 6 giờ công, đơn không qua phân xưởng không nhận, bút toán Có 6274 vụ việc PXH / Nợ 154 vụ việc đơn hàng, không có giờ → lỗi, bỏ gắn → chi phí chung cả đơn vị, công suất lấy trung tâm đã gắn); ui/erp-350; hồi quy t328, t331, t339, t336, t205, t209, t326, t327.

## 17/12/2026 — Công suất bình thường theo phân xưởng, từng tháng; TK 623 (286)
- Căn cứ: VAS 02 đoạn 08 (chi phí sản xuất chung cố định phân bổ theo công suất bình thường của máy móc; thấp hơn thì phần không phân bổ ghi chi phí trong kỳ), TT 99/2025 (Nợ 632 / Có 627, 623 phần cố định vượt mức bình thường); TK 627 theo dõi chi tiết theo phân xưởng theo thông lệ. Hệ thống ERP phổ biến khai công suất theo trung tâm chi phí, loại hoạt động và từng kỳ, chỉ phần cố định tính theo công suất.
- CSDL: `286_capacity_centers_months.sql` — `normal_capacities.job_id` (phân xưởng), `normal_capacity_centers`, `normal_capacity_months`; TK 623 nhận là chi phí cố định.
- `AbnormalCostStore`: giờ thực tế theo trung tâm (công đoạn của lệnh); chi phí cố định ghi vụ việc của phân xưởng → so với phân xưởng, vụ việc chung của nhà máy → nhà máy, còn lại → cả đơn vị; công suất của tháng `AbnormalCost.HoursFor`; TK 623 chỉ gợi ý khi có phân xưởng (không có nhật trình máy thi công). `GET /costing/capacity/calendar` gợi ý giờ năng lực từng tháng theo lịch trung tâm (`WorkCalendar.PlannedCapacity`, không trừ dừng máy).
- Web: hộp Công suất bình thường (áp cho Cả đơn vị / Nhà máy / Phân xưởng — vụ việc + trung tâm; Khai từng tháng có Gợi ý theo lịch trung tâm, Lấy cả năm theo gợi ý; TK 623); thẻ hiện công suất của tháng theo phân xưởng. Hướng dẫn costing/run.
- Kiểm thử: AbnormalCostTests thêm 2 bài, .NET 1.942 bài; t339 (kiểm đầu vào, gợi ý theo phân xưởng / tháng riêng / cả đơn vị, 623, lịch trung tâm kể cả ngày ngoại lệ, tính giá thành Nợ 632 / Có 623, 6274, huỷ); ui/erp-349; hồi quy t331 (+ ui/erp-341, sửa kỳ vọng theo chữ mới), t336, t205, t330.

## 17/12/2026 — Đo kiểm tại trạm xưởng (285)
- Căn cứ: hệ thống điều hành sản xuất phổ biến — thu số liệu tại công đoạn khi bắt đầu, khi kết thúc hoặc bất kỳ lúc nào, công nhân nhập trên màn trạm theo cỡ nhóm con của biểu đồ X̄-R; nhắc đo theo đầu việc, chu kỳ thời gian, thay khuôn / dao; tần suất theo kế hoạch kiểm soát, biểu đồ SPC tại trạm. Thực hành kiểm tra trong quá trình: kiểm sản phẩm đầu là bước chặn, thay khuôn / gá thì kiểm lại; bản ghi tự kiểm có giờ, giá trị đo, đạt / không, người đo.
- CSDL: `285_station_samples.sql` — `routing_operations.sample_plan_id`, `sample_first`, `sample_minutes`, `sample_at_finish`; `qc_station_samples` (+ `_results`, `_values`; số phiếu DTyyMM-nnnn, client_id chống ghi trùng khi gửi bù); `qc_spc_signals.sample_id`.
- Quy tắc: `Domain/StationSampling.cs` (cấu hình, sản phẩm đầu đạt sau lần lắp khuôn gần nhất trong lượt, điều kiện kết thúc, hạn đo định kỳ). `StationSamples` (cấu hình qua `order_op_routing`, trạng thái cho `/station/me`, ghi phiếu đo `POST /station/runs/{key}/samples`, `GET /qc/station-samples`, `/qc/station-samples/{id}`); kết thúc lượt bị chặn 409 khi chưa đủ. Phiếu đo không đụng phiếu kiểm công đoạn (không chặn số lượng). Biểu đồ kiểm soát thêm nguồn `station`; điểm bất thường xét phiếu đo; phiếu không phù hợp điền sẵn `sampleId`, gắn được phiếu cùng lệnh.
- Web: quy trình công nghệ cột Đo tại trạm (hộp cấu hình); trạm: dải Đo kiểm, nút Đo kiểm, hộp nhập số đo (lúc đo, người đo, n giá trị, đạt / không), bấm Kết thúc khi chưa đủ thì mở hộp đo, mất mạng thì giữ phiếu gửi bù; Điều hành xưởng thẻ Đo tại trạm + hộp chi tiết; biểu đồ kiểm soát mở phiếu đo. Hướng dẫn costing/operations, costing/shopfloor, inventory/spc.
- Sửa lỗi do kiểm thử giao diện phát hiện: API biểu đồ đọc điểm bất thường của phiếu đo tại trạm bị khoá rỗng (500).
- Kiểm thử: StationSamplingTests 4 bài, .NET 1.940 bài; t338 (cấu hình, lỗi đầu vào, sản phẩm đầu không đạt → chặn, đo lại, gửi trùng, lắp khuôn → đo lại, định kỳ, khi kết thúc, báo cáo; danh sách, chi tiết; biểu đồ; chốt giới hạn → cảnh báo ở trạm, phiếu không phù hợp, đóng); ui/erp-348; hồi quy t332, t333, t334, t330, t337; guides-check.

## 17/12/2026 — Điểm bất thường trên biểu đồ kiểm soát (284)
- Căn cứ: hệ thống quản lý chất lượng phổ biến — mẫu vượt giới hạn hành động của biểu đồ kiểm soát khi ghi kết quả thì lập bản ghi khuyết tật / thông báo chất lượng; phần mềm SPC thời gian thực báo động khi phép kiểm vi phạm và yêu cầu ghi nguyên nhân đặc biệt, hành động khắc phục, phân tích Pareto theo nguyên nhân. Nhóm nguyên nhân theo 6M của biểu đồ nhân quả. Giữ cách xét đạt theo giới hạn yêu cầu (không loại mẫu vì vượt giới hạn kiểm soát).
- CSDL: `284_qc_spc_signals.sql` — `qc_spc_signals` (một dòng / phiếu kiểm / chỉ tiêu; phép kiểm vi phạm, bộ giới hạn, nhóm nguyên nhân, nguyên nhân, hành động, phiếu không phù hợp, đóng); mặc định `qc_spc_limits.tests` = 1, 2, 5, 6.
- `SpcSignals.EvaluateAsync` gọi khi lưu kết quả phiếu kiểm nhập kho và phiếu kiểm công đoạn / giao hàng: nhóm con có bộ giới hạn chốt tại ngày kiểm (bộ riêng của mặt hàng nếu có, không thì bộ chung) được xét theo phép kiểm của bộ đó (`SpcEndpoints.ChartAsync`); vi phạm thì lập / cập nhật (giữ tình trạng đã đóng), hết vi phạm thì xoá; trả `spc_signals` để web cảnh báo. Xoá bộ giới hạn xoá điểm đang mở của bộ; lập lại chỉ tiêu phiếu kiểm nhập xoá điểm của phiếu.
- API `GET /qc/spc/signals`, `GET /qc/spc/signals/{id}/ncrs`, `PUT /qc/spc/signals/{id}` (đóng phải đủ nhóm nguyên nhân, nguyên nhân, hành động; phiếu không phù hợp phải lập từ chính phiếu kiểm). Việc cần làm `spc-open` (cũng lên chuông thông báo).
- Web: màn Biểu đồ kiểm soát thêm bảng Điểm bất thường (mọi kế hoạch / kế hoạch đang chọn, lọc tình trạng, thống kê nhóm nguyên nhân), cột Xử lý, tooltip ghi nguyên nhân, hộp ghi nguyên nhân / lập phiếu không phù hợp / đóng / mở lại; phiếu kiểm cảnh báo khi lưu. Hướng dẫn inventory/spc, inventory/quality.
- Kiểm thử: t337 thêm 20 bước (báo khi lưu, không báo khi chưa chốt, tự xoá khi sửa số, việc cần làm, gắn phiếu không phù hợp, đóng, giữ tình trạng khi lưu lại, xoá bộ giới hạn); ui/erp-347 19/19; .NET 1.936 bài; hồi quy t205, t319, t330, t335, t336; guides-check 379/379.

## 17/12/2026 — Biểu đồ kiểm soát: phép kiểm bật sẵn 1, 2, 5, 6
- Người dùng chọn: chưa chốt giới hạn (và khi chốt không gửi bộ phép kiểm) thì áp phép 1, 2, 5, 6 (`Spc.DefaultTests`). Đã chốt thì dùng bộ của lần chốt gần nhất như trước. Mặc định `qc_spc_limits.tests` trong CSDL không dùng tới (API luôn ghi).
- Kiểm thử: SpcTests 12 bài; t337 thêm kiểm mặc định; guides-check.

## 17/12/2026 — Biểu đồ kiểm soát Shewhart (283)
- Căn cứ: TCVN 9945-2:2013 (tương đương ISO 7870-2:2013; ISO đã ra bản 2023) — chưa đọc được nguyên văn (trang tiêu chuẩn chặn truy cập tự động); công thức, hằng số A2, D3, D4, d2 (n 2–10), c4 tính đúng, giới hạn p theo sổ tay thống kê kỹ thuật của NIST và bảng hằng số biểu đồ kiểm soát; 8 phép kiểm nguyên nhân đặc biệt theo cách đánh số thông dụng của phần mềm thống kê; Cp / Cpk theo σ trong nhóm, Pp / Ppk theo σ tổng. Cách tổ chức theo hệ thống quản lý chất lượng phổ biến: biểu đồ theo đặc tính kiểm của kế hoạch, giới hạn tính từ mẫu rồi chốt.
- CSDL: `283_qc_spc.sql` — `qc_plan_criteria.subgroup_size` (1–25), chép sang `qc_inspection_results` / `qc_check_results`; giá trị từng đơn vị ở `qc_inspection_values` / `qc_check_values`; giới hạn đã chốt `qc_spc_limits` (ngày hiệu lực, khoảng dữ liệu, nhóm con loại ra, phép kiểm, căn cứ).
- Ghi kết quả: `QcRules.Measure` (n > 1: đủ n giá trị hoặc trống cả nhóm; giá trị đo = trung bình làm tròn 6 số lẻ; đạt khi mọi giá trị trong giới hạn), dùng chung `QcEndpoints.SaveResultAsync` cho phiếu kiểm nhập kho và phiếu kiểm công đoạn / giao hàng.
- Tính toán: `Domain/Spc.cs` (giới hạn I-MR, X̄-R, X̄-s, p; 8 phép kiểm theo vùng σ từng điểm; Cp, Cpk, Pp, Ppk). API `GET /qc/spc/options`, `GET /qc/spc` (lọc mặt hàng, ngày, nhà cung cấp, nguồn, trung tâm công việc; giới hạn thử cho nhóm con chưa có bộ chốt), `POST /qc/spc/limits`, `DELETE /qc/spc/limits/{id}` (quyền duyệt chất lượng).
- Web: màn `inventory/spc` (biểu đồ SVG có tooltip, dạng bảng, bảng điểm có dấu hiệu, bộ giới hạn, hộp chốt); kế hoạch kiểm có cột Cỡ nhóm con; phiếu kiểm có n ô giá trị; màn kiểm nhập kho và kiểm công đoạn mở thẳng phiếu khi bấm điểm. Hướng dẫn inventory/spc (mới), inventory/quality, inventory/quality-checks.
- Kiểm thử: SpcTests 11 bài (hằng số, giới hạn, loại nhóm con, p, 8 phép kiểm, năng lực, ghi n giá trị), .NET 1.935 bài; t337 (25 lô, so giới hạn X̄-R / I-MR / p, phép kiểm, Cp / Cpk / Pp với cách tính độc lập; chốt 2 bộ, loại lô lệch tâm, xoá; lọc; phiếu kiểm giao hàng n = 3); ui/erp-347 14/14; hồi quy t205, t319, t330, t335, t336; guides-check 379/379.

## 17/12/2026 — Xử lý hàng không đạt theo chế độ kế toán: hạ cấp, bồi thường (282)
- Căn cứ: TT 99/2025/TT-BTC (giữ nội dung TT 200 về TK 138, 154: sản phẩm hỏng không sửa chữa được có người bồi thường Nợ 1388 / 334 / Có 154; hàng tồn kho mất mát, hư hỏng có người bồi thường Nợ 1388 / 334); VAS 02 (hàng giữ giá gốc, giảm giá do dự phòng). Hạ cấp làm như chuyển mã hàng sang mã hàng giữ giá xuất của các hệ thống ERP phổ biến (yêu cầu cùng đơn vị tính).
- CSDL: `282_qc_compensation_downgrade.sql` — `qc_dispositions` thêm cách xử lý `downgrade`, `to_item_id`, `assembly_order_id`, `compensation_voucher_id`; `ncrs.compensation_voucher_id`.
- Hạ cấp: lệnh lắp ráp một linh kiện ra mã hạ cấp cùng số lượng, thực hiện ngay (`AssemblyEndpoints.CreateConversionAsync` / `ExecuteCoreAsync` / `DeleteOrderAsync` tách từ endpoint); huỷ xử lý huỷ thực hiện và xoá lệnh.
- Xuất huỷ có người bồi thường: phiếu kế toán Nợ 1388* / 334* (đối tượng bắt buộc) / Có TK đã ghi khi xuất huỷ, tổng ≤ giá trị xuất; huỷ xử lý xoá cả phiếu.
- Phiếu không phù hợp: `POST/DELETE /qc/ncrs/{id}/compensation` — phiếu gắn lệnh sản xuất, cách xử lý Loại bỏ; Nợ 1388 / 334 / Có 154 theo vụ việc của lệnh (bên Có ghi vụ việc riêng). `PeriodEndService.RecoverySql` coi Có 154 đối ứng 1388 / 334 là thu hồi → giá thành trừ khoản này.
- Web: hộp xử lý hàng không đạt có Hạ cấp sang mã khác (chỉ mã cùng đơn vị tính) và bảng Người bồi thường (thành phần chung `QcCompensation.tsx`); phiếu không phù hợp có Ghi bồi thường. Hướng dẫn inventory/quality, inventory/ncr.
- Kiểm thử: QcTests thêm hạ cấp, .NET 1.924 bài; t336 (hạ cấp giữ giá gốc, Nợ 154 = Có 154; bồi thường kho; huỷ xử lý; không huỷ được khi mã hạ cấp đã dùng; bồi thường SX Có 154 theo vụ việc; xem trước và chạy tính giá thành 113.000 = 120.000 − 7.000); ui/erp-346; hồi quy t205, t330, t323, t058, t072, t194, t290; guides-check 378/378.

## 17/12/2026 — Kiểm theo lô lấy mẫu AQL (281)
- Căn cứ: TCVN 7790-1:2007 (tương đương ISO 2859-1:1999), bảng 1, 2-A, 2-B, 2-C và mục 9 quy tắc chuyển đổi; đối chiếu bảng trên ảnh trang tiêu chuẩn (bản giống hệt ISO 2859-1:1999). Cách tổ chức theo hệ thống quản lý chất lượng phổ biến: kế hoạch có phương án lấy mẫu, mức độ kiểm theo từng mặt hàng / nhà cung cấp, quyết định của người có thẩm quyền. ISO 2859-1:2026 (thêm lấy mẫu bỏ lô) chưa áp dụng.
- CSDL: `281_qc_sampling.sql` — `qc_plans.aql`, `inspection_level`, `switching`; phương án đã áp và số không phù hợp ở `qc_inspections`, `qc_checks`; `qc_level_events`.
- `Domain/Aql.cs` (chữ mã, phương án theo đường chéo, mũi tên, kiểm 100%, điểm chuyển đổi, `Replay`); `QcSampling` (mức độ kiểm tính lại từ lô đã kết luận và quyết định; áp phương án khi lập / đổi số lượng phiếu; bắt buộc số không phù hợp; ngừng kiểm thì không chấp nhận hàng; `/qc/levels`, `/qc/levels/decision` quyền duyệt chất lượng).
- Web: kế hoạch kiểm có AQL, mức kiểm, chuyển đổi; phiếu kiểm khi nhập và kiểm công đoạn, giao hàng có khối phương án lấy mẫu, số không phù hợp, kết quả lô; thẻ Mức độ kiểm. Hướng dẫn inventory/quality, inventory/quality-checks.
- Kiểm thử: AqlTests (34, ô đối chiếu bảng tiêu chuẩn), .NET 1.924 bài; t335 (chuỗi lô đi đủ thường → ngặt → ngừng → kiểm lại → thường → điểm chuyển đổi → kiểm giảm → thường), ui/erp-345; hồi quy t205, t297, t330; guides-check.

## 17/12/2026 — Nhận gia công: số dư vật tư của khách từ Excel
- `POST /toll-orders/opening/import`: cột Số đơn, Mã vật tư, Số lượng, Số lô, Quy cách; kiểm hết các dòng trước, có lỗi thì không ghi; mỗi đơn một phiếu nhận "Số dư đầu kỳ" (dùng chung kiểm tra của phiếu nhận: vật tư phải có trong định mức của đơn). Nút Nhập số dư từ Excel ở màn Nhận gia công; hướng dẫn costing/toll-orders.
- Kiểm thử: t329 thêm phép thử số dư từ Excel; tsc; guides-check.

## 17/12/2026 — Tồn kho theo kho: lọc, gộp theo nhà máy
- `/reports/stock-by-warehouse` nhận `plantId`, trả nhà máy của kho; màn Tồn kho theo kho có ô nhà máy và Gộp theo nhà máy (mỗi nhà máy một cột), như xem tồn theo cấp nhà máy → kho. Hướng dẫn inventory/by-warehouse.
- Kiểm thử: t328 thêm kiểm lọc theo nhà máy; tsc; guides-check.

## 17/12/2026 — Điều hành xưởng: các việc còn lại theo cách các hệ thống đang dùng (280)
- Tra tài liệu các hệ thống ERP, điều hành xưởng đang bán (nguồn trong chat). Kết luận: sửa giờ của lượt làm đã đúng (giờ từng người sửa có lý do; giờ máy xoá báo cáo rồi báo lại); không làm tuỳ chọn chia giờ đều (không hệ thống nào có, đều tính theo giờ vào / ra từng người); duyệt sản lượng giữ ở văn phòng.
- CSDL: `280_shopfloor_practice.sql` — `shopfloor_shift_breaks` (giờ nghỉ có giờ cụ thể), `routing_operations.stop_seconds` (ngưỡng dừng theo sản phẩm), `shopfloor_workers.badge_no`, `company_settings.station_login` (mã + PIN hoặc quét thẻ).
- OEE và chỉ tiêu ca trừ đúng giờ nghỉ (`Oee.Windows`/`Compute`/`BreakMinutes`, dừng có kế hoạch trùng giờ nghỉ không trừ hai lần); tự ghi dừng máy dùng ngưỡng của sản phẩm đang làm; đăng nhập trạm bằng thẻ; nhãn QR khuôn (`VoucherPrint.MoldLabels`); báo cáo văn phòng phải chọn khuôn khi công đoạn có khuôn; trạm chọn mặt hàng khi trùng số lô (`/station/runs/{key}/lots`); bộ thu đổi sang API mới của thư viện OPC UA.
- Kiểm thử: OeeTests (7), .NET 1.890 bài; t332, t333, t334 thêm phép thử; ui/erp-342, 343, 344; hồi quy t326, t327, t328, t330, t207, t162; guides-check 378/378.

## 17/12/2026 — Kết nối máy theo cách các hệ thống đang dùng: OPC UA, số cộng dồn, cách ly, chỉ tiêu ca (278, 279)
- Đối chiếu tài liệu của các hệ thống điều hành xưởng, bộ thu công nghiệp đang bán (nguồn trong chat) rồi sửa các chỗ đợt 3 tự quyết.
- CSDL: `278_machine_opcua.sql` (giao thức opcua); `279_machine_data_practice.sql` — `machine_counter_samples`, `machine_links.offline_seconds`, ngưỡng dừng mặc định 180 giây, chứng thư bộ thu / chờ tin cậy / đã tin cậy, số dòng bị bỏ / cách ly ở `machine_gateways`, `company_settings.machine_retention_days`, `shopfloor_downtimes.maintenance_order_id`.
- Bộ thu: OPC UA client (thư viện OPC Foundation 1.5.378, subscription, SignAndEncrypt/Basic256Sha256 mặc định, không tự tin cậy chứng thư, báo chứng thư bị từ chối, nhận danh sách tin cậy từ ERP); chế độ bộ đếm quay vòng / chỉ cộng phần tăng; số cộng dồn lưu đĩa, gửi kèm mốc thời gian; hàng đợi có giới hạn, bỏ cũ / bỏ mới, cách ly lô bị từ chối; trạng thái chưa biết không coi là dừng; lấy cấu hình theo giây.
- ERP: số máy đếm của lượt = số cộng dồn lúc kết thúc − lúc bắt đầu; mất tín hiệu theo thời gian khai (việc cần làm, không ghi dừng máy); tin cậy chứng thư; xoá số liệu máy cũ theo số ngày khai; lập lệnh bảo trì từ lần dừng (gắn lần dừng); chỉ tiêu / thực tế theo ca ở Tình hình xưởng và TV.
- Kiểm thử: MachineTests (10), .NET 1.889 bài; t334 thêm máy chủ OPC UA thật (asyncua) không bảo mật và SignAndEncrypt với bước tin cậy chứng thư, lệnh bảo trì, chỉ tiêu ca, mất tín hiệu, xoá số liệu cũ; ui/erp-344; hồi quy t332, t333, t207, t330, ui/erp-342, erp-343; guides-check 378/378.

## 17/12/2026 — Điều hành xưởng đợt 3: kết nối máy (277)
- CSDL: `277_machine_data.sql` — `machine_gateways` (mã bộ thu băm), `machine_links` (giao thức, cấu hình jsonb, sản phẩm mỗi lần đếm, ngưỡng tự ghi dừng, trạng thái, lỗi), `machine_minutes`, `machine_states`; `shopfloor_downtimes.source`, `shopfloor_runs.machine_qty`.
- `Domain/MachineRules` (dừng vặt, mở / đóng / ghi bù lần dừng); `MachineEndpoints` (`/gateway/config`, `/gateway/data` xác thực header mã bộ thu; `/shopfloor/machines`: bộ thu, gắn máy, chuẩn hoá cấu hình Modbus / MQTT — mật khẩu MQTT chỉ ghi tên biến môi trường, số đếm theo giờ); trạm: trạng thái máy, số máy đếm của lượt, chọn lý do cho lần dừng máy tự ghi; kết thúc lưu số máy đếm; công nhân kết thúc lần dừng thì máy không mở lại; màn hình xưởng có trạng thái, số đếm từng máy.
- Bộ thu số liệu `tools/ScarletSails.MachineGateway` (.NET 10 Worker, dịch vụ Windows / systemd): Modbus TCP tự viết (01–04), MQTT 3.1.1 (MQTTnet 5.2), gộp phút chia thời gian chạy qua ranh giới phút, bộ đếm quay vòng / đặt lại, máy không có tín hiệu chạy thì suy từ bộ đếm, hàng đợi trên đĩa gửi bù; README cài đặt.
- Web: Điều hành xưởng thêm thẻ Kết nối máy; trạm: trạng thái máy, dòng vàng lần dừng chưa lý do, số đạt điền sẵn từ máy; ô máy ở Tình hình xưởng và TV. Hướng dẫn costing/shopfloor.
- Kiểm thử: MachineTests (7), .NET 1.886 bài; t334 (máy giả Modbus TCP, máy chủ MQTT giả, bộ thu thật), ui/erp-344; hồi quy t332, t333, t319, t326, t327, t330, t331, t162, t304, t207, ui/erp-342, erp-343; guides-check 378/378.

## 17/12/2026 — Điều hành xưởng đợt 2 (275, 276)
- CSDL: `275_shopfloor_mes2.sql` — `hrm_connections` (khoá API mã hoá); `production_report_workers` thêm id, ngày, ca, mã công đoạn lương, số làm, số lỗi, trạng thái, lần gửi HRM; `production_worker_output_history`, `production_worker_output_voids`, `shopfloor_output_closes` + trigger chặn tháng đã chốt; `routing_operations.pay_code`, `routing_operation_tools`; `fixed_assets.mold_*`, `shopfloor_tool_mounts`, `production_report_tools`; `asset_auto_meters`, `asset_meter_readings.source`, hàm `asset_auto_meter_rebuild` + trigger; `shopfloor_material_loads`; hàm `order_op_routing`. `276_shopfloor_output_guard.sql` sửa trigger (khi xoá báo cáo dây chuyền, lấy đơn vị qua công nhân).
- `HrmClient` (kéo nhân viên, gửi sản lượng theo API công khai của HRM, Idempotency-Key, lỗi từng dòng); `ShopfloorOutputEndpoints` (kết nối HRM, kéo, nhập Excel công nhân, sản lượng, sửa có lý do, xác nhận, chốt tháng đã hết, mở lại, gửi HRM); `ShopfloorToolEndpoints` (khuôn, chỉ số tự động, truy xuất tại máy); trạm: lắp, tháo khuôn, nạp lô (chặn lô thu hồi), chia số làm theo giờ (`Oee.Shares`), ca; công đoạn cần khuôn chặn bắt đầu; báo cáo công đoạn ghi số lần dập (`OpReportInput.ToolIds`); Bảo trì chặn ghi tay chỉ số tự động; việc cần làm: khuôn gần hết tuổi thọ, sản lượng chưa xác nhận, gửi HRM lỗi.
- Web: `WorkerOutputScreen` (costing/worker-output); Điều hành xưởng thêm thẻ Khuôn, chỉ số máy và Truy xuất tại máy, nút nhập Excel công nhân; quy trình công nghệ thêm cột Mã CĐ lương, Khuôn; trạm: lắp khuôn, nạp vật tư. Hướng dẫn một màn mới, ba màn đổi.
- Kiểm thử: OeeTests (6), .NET 1.879 bài; t333 (máy HRM giả), ui/erp-343; hồi quy t332, t319 (thêm màn ẩn), t326–t331, t162, t304, t118, t142, t207, ui/erp-342; guides-check 378/378.

## 17/12/2026 — Điều hành xưởng đợt 1 (274)
- CSDL: `274_shopfloor.sql` — `company_settings.shopfloor`; `shopfloor_workers` (PIN băm, khoá khi sai), `shopfloor_stations` (trạm tại máy, màn hình tổng xưởng; mã trạm băm), `shopfloor_logins`, `shopfloor_runs` + `shopfloor_run_events`, `downtime_reasons`, `shopfloor_downtimes`, `shopfloor_andon`, `shopfloor_shifts` + `shopfloor_shift_centers`, `production_report_workers`.
- `Domain/Oee.cs` (ISO 22400-2: ca qua nửa đêm, khoảng chạy bỏ tạm dừng, giờ công từng người theo thời gian có mặt); `ShopfloorStore`; `StationEndpoints` (`/station`, xác thực bằng header mã trạm, mọi thao tác có `client_id` để gửi bù không trùng); `ShopfloorEndpoints` (`/shopfloor`: bật tắt, công nhân, trạm, lý do, ca, tình hình, andon, dừng máy, OEE, phiếu công đoạn QR); `OpTicketPrint`.
- Báo cáo công đoạn: thân endpoint tách thành `RoutingEndpoints.CreateReportAsync` dùng chung cho văn phòng và trạm. Việc cần làm: andon chờ quá 10 phút, dừng máy chưa lý do. Tắt tính năng ẩn hai màn, chặn trạm.
- OEE: ca không có hoạt động ở trạm không tính thời gian có kế hoạch; dòng gộp có trạm chưa có ca thì khả dụng, OEE chỉ tính phần có ca; chạy dưới 1 phút không tính hiệu suất.
- Web: màn hình tại trạm `/#/xuong` (`xuong/StationApp.tsx`, hàng đợi khi mất mạng, màn hình tổng xưởng cho TV); `ShopfloorScreen`, `OeeScreen`; nút In phiếu công đoạn ở Lệnh sản xuất; ô bật ở Phân hệ sử dụng. Hướng dẫn hai màn mới, hai màn đổi.
- Kiểm thử: OeeTests (5), .NET 1.878 bài; t332, ui/erp-342; hồi quy t319 (sửa kỳ vọng màn ẩn mặc định), t326–t331, t162, t304; guides-check 377/377.

## 17/12/2026 — Đề xuất điều hành xưởng (MES)
- `docs/DE_XUAT_MES.md`: chung hệ thống, giao diện xưởng riêng; ba đợt (màn hình tại máy, dừng máy, andon, OEE; sản lượng sang HRM, bảo trì, khuôn; lấy số liệu từ máy). Chờ duyệt. Chưa sửa mã.

## 17/12/2026 — Nhân công, chi phí chung cố định trên mức bình thường (273)
- CSDL: `273_abnormal_costs.sql` — `company_settings.labor_excess_rate`, `overhead_fixed_accounts`, `normal_capacities` (cả đơn vị hoặc từng nhà máy, giờ máy hoặc giờ công), `costing_abnormal`.
- `Domain/AbnormalCost.cs` (giờ chuẩn, giờ vượt, phần chi phí, chi phí chung không phân bổ); `AbnormalCostStore` (gợi ý theo TK, vụ việc; kiểm số kế toán nhập; `/costing/capacity`).
- Tính giá thành: `CostingInput.Abnormal`; trừ khỏi chi phí trước khi chia; ghi cùng chứng từ vật tư vượt mức (voucher3), Nợ 632 / Có 622, 627; huỷ kết quả bỏ theo. `/costing` trả `abnormal`. Lịch sử giá thành thêm cột.
- Web: `period/AbnormalCost.tsx` (thẻ, hộp công suất bình thường), màn Tính giá thành, Tuỳ chọn đơn vị, Lịch sử giá thành; hướng dẫn costing/run, costing/history, sys/settings.
- Kiểm thử: AbnormalCostTests (3), .NET 1.873 bài; t331, ui/erp-341; hồi quy 49 kịch bản; guides-check 375/375.

## 17/12/2026 — Chất lượng trong sản xuất (272)
- CSDL: `272_production_quality.sql` — `defect_reasons`, `production_report_defects`; `production_operation_reports` thêm `rework_qty`, `rework_for_id`, `parent_id`, `asset_id`, `qc_check_id` (số đạt âm được khi là dòng điều chỉnh do kiểm); `qc_checks`, `qc_check_results`; `qc_plans.usage`; `qc_required`, `qc_plan_id` ở quy trình và công đoạn của lệnh; `items.qc_delivery`, `partners.qc_delivery`; `production_orders.is_rework`, `rework_of_id`; `qc_dispositions` thêm cách `rework`; `ncrs`, `ncr_actions`, `ncr_verifications`; tệp đính kèm phiếu không phù hợp.
- `Domain/ProductionQuality.cs` thay `Routing.ProgressProblem`: tiến độ tính cả số chờ làm lại và số đã kiểm đạt của công đoạn trước; bước của phiếu không phù hợp, điều kiện đóng.
- `QcCheckStore`, `QcCheckEndpoints` (`/qc/checks`), `NcrEndpoints` (`/qc/ncrs`), `DefectEndpoints` (`/production-ops/defects`), `ReworkStore` (lệnh làm lại, `/production-orders/rework`), `NcrPrint`.
- Báo cáo công đoạn: số cần làm lại, lý do, máy; báo cáo làm lại ghi giờ ở các công đoạn trước. Ghi sổ hoá đơn kiêm xuất kho, phiếu giao phải đủ số kiểm đạt; giao hàng nhận gia công cũng vậy. Xử lý hàng không đạt khi nhập có thêm Đưa vào lệnh làm lại.
- Web: `QcCheckScreen`, `NcrScreen`, `DefectScreen`, `QualityParts`; sửa Công đoạn & năng lực, Lệnh sản xuất, Kiểm tra chất lượng khi nhập, Phiếu khiếu nại, danh mục mặt hàng, khách hàng. Hướng dẫn ba màn mới, sáu màn đổi.
- Kiểm thử: ProductionQualityTests (6), .NET 1.870 bài; t330, ui/erp-340; hồi quy 50 kịch bản (t088–t330); guides-check 375/375.

## 17/12/2026 — Nhận gia công cho khách (271)
- CSDL: `271_toll_orders.sql` — `toll_orders`, `toll_order_lines`, `toll_order_materials`, `toll_docs` (+ `_lines`), `toll_invoices`, `toll_settlements`; `production_orders.toll_order_id`; `company_settings.toll_processing`.
- `TollRules` (quyết toán, dở dang của phần chưa giao), `TollStore` (số dư vật tư của khách theo ngày, chụp định mức của đơn vị vào lệnh, vật tư khách còn thiếu), `TollEndpoints` (`/toll-orders`), `TollPrint` (biên bản quyết toán, phiếu giao nhận).
- Lệnh sản xuất của đơn gia công: không nhập kho khi báo hoàn thành, không là nguồn hoạch định, không vào danh sách thành phẩm khi tính giá thành; xếp lịch và Việc cần làm nhắc vật tư khách chưa giao.
- Tính giá thành: vụ việc của đơn gia công ghi Nợ 632 / Có 154, bắt chọn Theo vụ việc và đủ vụ việc; gợi ý dở dang theo số làm xong chưa giao.
- Web: TollOrderScreen; nhóm gia công ở màn Tính giá thành; cột đơn gia công ở Lệnh sản xuất; ô bật ở Phân hệ sử dụng; bảng nhập trong hộp Điều chuyển giữa nhà máy không còn tràn ngang. Hướng dẫn một màn mới, ba màn đổi.
- Kiểm thử: TollTests (7), .NET 1.864 bài; t329, ui/erp-339; hồi quy 31 kịch bản t147–t329 (t319 sửa kỳ vọng: màn mới ẩn mặc định); guides-check 372/372.

## 17/12/2026 — Nhiều nhà máy (270)
- CSDL: `270_plants.sql` — `plants`, `item_plants`, `plant_transfers` (+ `_lines`, `_moves`); `plant_id` ở kho, trung tâm, lệnh, kế hoạch, quy trình, phạm vi dữ liệu; `warehouses.is_transit`; trigger `plant_fill` điền nhà máy mặc định khi đơn vị bật; `user_scope_ids` hiểu nhà máy.
- `PlantStore` (ngữ cảnh, quy trình theo nhà máy, điền lệnh sản xuất, phạm vi phân bổ chi phí, khoá mặt hàng × nhà máy), `PlantEndpoints`, `PlantTransferEndpoints`.
- Hoạch định: mỗi cặp (mặt hàng, nhà máy) là một khoá của `Mrp.Run`; điều chuyển là định mức 1 : 1 sang nhà máy cấp với thời gian vận chuyển. `InputsAsync` nhận nhà máy, trả `Keys` để đổi ngược. Hàng đi đường không tính vào tồn, là nguồn ngày phải đến.
- Giá thành: `CostPools` có `scope` để chi phí ghi vào vụ việc chung của nhà máy chỉ phân bổ trong nhà máy.
- Web: PlantScreen, PlantTransferScreen, `lib/plants.tsx`; ô nhà máy ở hoạch định, kế hoạch, lệnh sản xuất, bảng lịch, quy trình, phạm vi dữ liệu, phân hệ; hướng dẫn hai màn mới và sáu màn đổi.
- Kiểm thử: PlantTests (4), .NET 1.857 bài; t328, ui/erp-338; hồi quy 29 kịch bản t147–t327 đạt (t319 sửa kỳ vọng: hai màn mới ẩn mặc định); guides-check 371/371.

## 17/12/2026 — Đề xuất phần còn lại của lõi sản xuất
- `docs/DE_XUAT_NHIEU_NHA_MAY_NHAN_GIA_CONG.md`: bốn đợt, chờ duyệt. Chưa sửa mã.

## 17/12/2026 — Đóng gói cập nhật máy chủ
- `deploy/build.ps1` thêm `restore-drill.sh` vào gói (install.sh cần tệp này, thiếu thì dừng). Máy chủ có cả PostgreSQL 16 và 17: kịch bản cập nhật gọi thẳng công cụ bản 17.

## 17/12/2026 — Hoạch định theo lịch công đoạn, phụ phẩm là nguồn
- Không đổi CSDL. `MrpFlow.Due` (ngày ghi trên lệnh, `Date` là ngày xong theo lịch), `MrpOptions.Byproducts`, `MrpResult.Slips`; loại nguồn mới `BY`, `BYP`.
- `Mrp.Run`: lệnh hẹn đúng ngày mà lịch trễ vẫn phục vụ nhu cầu, không đề xuất thêm; lệnh dự kiến sinh phụ phẩm vào ngày xong; phụ phẩm tạo vòng lặp với định mức thì bỏ. Nhắc điều chỉnh so với ngày ghi trên lệnh.
- `MrpPegging`: phụ phẩm đi theo lệnh sinh ra nó, chặn đi vòng. `RoutingStore.PlacedDatesAsync`; `ProductionFlowsAsync` dùng chung cho hoạch định và khả năng đáp ứng.
- Web: ô Tính phụ phẩm thu hồi ở MrpScreen, tên loại nguồn ở bốn màn; hướng dẫn costing/mrp, costing/operations.
- Kiểm thử: MrpByproductTests (10 bài), toàn bộ .NET 1.853; t327, ui/erp-337; hồi quy t147, 150, 162, 176, 190, 203, 206, 209, 280, 290, 297, 304, 315–317, 319–326: đạt hết.

## 17/12/2026 — Xếp lịch theo giờ máy còn trống (269)
- CSDL: `269_finite_schedule.sql` — `production_orders.priority`, `company_settings.schedule_order`; bảng `routing_operation_alternatives`, `production_operation_alternatives`, `production_operation_days`.
- `Domain/FiniteSchedule.cs`: lùi từ ngày phải xong trong giờ còn trống, không đủ thì tiến từ hôm nay; công đoạn giữ nguyên chiếm giờ trước. `Routing.Allocate`: giờ từng ngày theo lịch đã xếp, không có thì rải như `Spread`.
- `Features/ScheduleEndpoints.cs`: `/production-ops/schedule/preview`, `/schedule/save` (dấu bản xem trước, lệch thì 409), `/board`, `/board/materials`, `/{opId}/move`. Vật tư chưa về dùng `Mrp.Run` với ngày lệnh theo lịch.
- `RoutingStore` chụp trung tâm làm thay, bỏ giờ đã xếp khi lập lại lịch, tải năng lực theo giờ đã xếp; `RoutingEndpoints` nhận `alternatives`, `schedule_order`; `ProductionOrderEndpoints` nhận `priority`, lệnh đã xếp chỉ lập lại lịch khi đổi ngày, thành phẩm, số lượng.
- Web: `ScheduleBoard.tsx` (bảng lịch, hộp dời công đoạn, hộp xếp lịch), `OperationsScreen.tsx`, `ProductionOrderScreen.tsx`, `plan.css`; hướng dẫn costing/operations, costing/production-orders.
- Kiểm thử: .NET 1.843 bài; t326, ui/erp-336; hồi quy t147, 150, 162, 176, 209, 280, 290, 317, 319–325: đạt hết. guides-check 369/369.

## 17/12/2026 — Giữ ổn định, nhắc điều chỉnh, truy nhu cầu (268)
- CSDL: `268_mrp_fence_advice.sql` — `company_settings.mrp_fence_days`, `mrp_advice`, `mrp_advice_tolerance`, `mrp_advice_horizon`; `items.fence_days`; `mrp_runs.pegs`; bảng `mrp_advices`.
- `Mrp.Run`: `MrpOptions.Advice` (dùng chứng từ ghi ngày muộn trước khi đề xuất thêm, tính dòng nhắc), trả `Advices`, `Held` (thiếu trong khoảng không đề xuất), `Pegs` (nguồn phục vụ nhu cầu). `MrpFlow` có `Doc`, `Line`, `Total`.
- `Domain/MrpPegging.cs` (truy hai chiều, cộng dồn số ngày muộn), `Features/MrpAdviceEndpoints.cs` (`/mrp/settings`, `/mrp/runs/{id}/advices/apply`, `/mrp/runs/{id}/pegging`, `/mrp/pegging`).
- Web: `MrpAdvice.tsx` (thẻ nhắc, tuỳ chọn, hộp truy nhu cầu) gắn ở MrpScreen, OrderScreen, ProductionOrderScreen; màn gia công mở được đúng lệnh; hướng dẫn costing, sales, purchase, inventory.
- Kiểm thử: MrpAdviceTests; t325, ui/erp-335; hồi quy t147, 150, 162, 176, 209, 280, 290, 317, 319–324: đạt hết.

## 17/12/2026 — Hoàn thiện trang đăng nhập và chuyển động phối cảnh
- Dùng lại logo Cánh Buồm Đỏ, thêm font Be Vietnam Pro cho tiêu đề và đổi màu nút đăng nhập. Chuyển lưới nền xuống dưới lớp ảnh để loại nền trắng quanh phối cảnh trong trình duyệt.
- `LoginFactory` dùng lại phối cảnh WebP, áp hiệu ứng nghiêng cho ảnh và sáu điểm chọn cùng lúc. Có kéo, phím mũi tên, tạm dừng và đặt lại góc nhìn.
- Chuyển cụm điều khiển và mô tả sang bên phải, ngay dưới form. Đã kiểm tra bố cục rộng, hẹp và nút Nhân sự, TypeScript đạt, .NET đạt 1.843 bài.
- `Login` dùng form nổi phía phải trên màn hình rộng, form đặt trước mô hình trên điện thoại. Thêm hiện, ẩn mật khẩu và giữ mục liên hệ hỗ trợ.
- Đã kiểm tra trên trình duyệt. Web build đạt và bộ kiểm thử .NET đạt 1.821 bài với thư mục build riêng để tránh xung đột với API đang chạy.

## 17/12/2026 — Kế hoạch sản xuất tổng thể (267)
- CSDL: `267_production_plans.sql` — `production_plans`, `production_plan_versions`, `production_plan_lines`, view `production_plan_orders`; `plan_id` + `plan_period` ở `production_order_lines`, `mrp_planned_orders`; `company_settings.plan_approval`.
- `Mrp.Run` nhận `MrpOptions`: số kế hoạch lấy đúng, khoảng ngày không tự đề xuất (thiếu thì dời ra sau khoảng, đánh dấu trễ), gộp kỳ riêng. Không truyền thì như cũ. `MrpEndpoints.InputsAsync` nạp số liệu dùng chung cho hoạch định và bảng kế hoạch.
- `Domain/ProductionPlans.cs`, `Features/ProductionPlanStore.cs`, `Features/ProductionPlanEndpoints.cs`; quyền `plan.approve`; Việc cần làm có ba mục kế hoạch.
- Web: `ProductionPlanScreen.tsx`, `styles/plan.css`; MrpScreen ghi dòng lấy theo kế hoạch; hướng dẫn costing.
- Kiểm thử: ProductionPlansTests; t324, ui/erp-334; hồi quy t147, 150, 162, 176, 209, 280, 290, 317, 319–323: đạt hết.

## 17/12/2026 — Trang đăng nhập nhà máy
- Thêm phối cảnh mặt cắt WebP, sáu điểm chọn phân khu và mô tả chức năng trong `LoginFactory`. Form đăng nhập hiện có nằm bên phải trên desktop và ở phía trên mô hình trên điện thoại.
- `ForgotPasswordDialog` lấy email và hotline từ `/api/support`, điền sẵn tên đăng nhập khi soạn thư yêu cầu đặt lại qua quản trị viên.
- `npx tsc -b`, `npm run build` và kiểm tra trên Chrome với bố cục rộng, hẹp đều đạt. Bộ .NET trên bản mã đã commit đạt 1.815 bài.

## 17/12/2026 — Phụ phẩm, phế liệu thu hồi, vật tư vượt mức bình thường (266)
- CSDL: `266_byproducts_excess.sql` — `bom_byproducts`, `production_order_byproducts`, `vouchers.recovery`, `company_settings.material_excess_rate`, `costing_elements.recovered`, `costing_excess`, `period_jobs.voucher3_id`.
- Thu hồi = phiếu nhập kho có dấu `recovery` (Có 154) hoặc bút toán Có 154 đối ứng 111, 112, 131 (bán ngay); một điều kiện dùng chung `PeriodEndService.RecoverySql`. Giá thành trừ vào NVL của vụ việc; loại khỏi thành phẩm ở báo cáo NVL so định mức và giá thành theo đơn hàng.
- Vật tư vượt mức: `Domain/MaterialExcess.cs` tính gợi ý theo lệnh, luỹ kế, trừ phần tháng trước đã ghi. Kế toán nhập số tiền và lý do, ghi chứng từ PK riêng Nợ 632 / Có 621 (không gộp vào GT vì báo cáo dự án bỏ qua GT); huỷ giá thành thì xoá theo, không sửa tay được.
- Web: BomScreen, ProductionOrderScreen, TradeEditor, CostingScreen (`ExcessCard`), CostBookScreens, CostingExtraScreens, SystemExtraScreens; hướng dẫn costing, inventory, sys.
- Chưa làm: nhân công, chi phí chung vượt mức; hoạch định chưa coi phụ phẩm là nguồn cung.
- Kiểm thử: MaterialExcessTests, CostElements; t323, ui/erp-333; hồi quy 19 bài định mức, lệnh, giá thành, kho: đạt hết. t009 đã chạy nhầm trên công ty 01 (mặt hàng mẫu ngừng dùng từ trước), đã dọn, số liệu không đổi.

## 16/12/2026 — Vật tư thay thế, hao cố định mỗi lệnh (265)
- CSDL: `265_bom_substitutes.sql` — `bom_lines.fixed_loss`, `bom_substitutes`, `production_order_materials.fixed_qty`, `production_order_substitutes`; view `bom_norms` thêm fixed_loss.
- `ProductionOrders.Replacements / Suggest / Materials`; `ProductionOrderEndpoints.LoadMaterialsAsync` dùng chung cho màn lệnh, hoạch định, báo cáo; API `GET /production-orders/{id}/issue-plan`.
- Hao cố định không áp dụng cho gia công ngoài, lắp ráp, khấu trừ TTĐB. Định mức hải quan (264) vẫn ghi đúng vật tư thực xuất, không quy đổi.
- Kiểm thử: BomsTests, t322, ui/erp-332; hồi quy 25 bài có lệnh sản xuất, định mức, hoạch định, kho, agent tồn kho: đạt hết.

## 16/12/2026 — Định mức thực tế nộp hải quan, bật khi cấu hình (264)
- CSDL: `264_customs_norms.sql` — `customs_items`, `customs_norm_reports` (bản chốt giữ ảnh chụp jsonb).
- Căn cứ: Điều 55, Điều 60 Thông tư 38/2015/TT-BTC sửa bởi Thông tư 121/2025/TT-BTC; chỉ tiêu 27.1–27.10 Phụ lục II và mẫu 16/ĐMTT/GSQL Phụ lục V, đọc ở Công báo số 60 ngày 27/01/2026.
- `Domain/CustomsNorms.cs` (công thức), `CustomsNormEndpoints` (API `/customs-norms`), phân hệ `customs` trong `AppModules`.
- Chưa làm: mẫu 25, 26 (nhập, xuất, tồn), gửi qua hệ thống hải quan, sản phẩm tái nhập (TH, SPTN), lệnh lắp ráp.
- Kiểm thử: CustomsNormsTests, t321, ui/erp-331; chạy lại t319, t320, t150, t209, t280, t290.

## 16/12/2026 — Quản lý định mức: nhiều bộ, có ngày áp dụng, lý do và duyệt (263)
- CSDL: `263_bom_versions.sql` — `boms`, `bom_versions`, `bom_lines`, `bom_defaults`, view `bom_norms`; chuyển hết `item_boms`, `item_bom_history` sang rồi bỏ hai bảng này; `production_order_lines.bom_version_id`; `company_settings.bom_approval`; `attachments.bom_id`.
- `BomEndpoints` (API `/boms`), `BomStore` (đọc định mức theo ngày), `Domain/Boms.cs` (ngày bắt đầu, lặp vòng, cây, nơi dùng). Bỏ `GET /boms/{id}/history`, thay bằng `/boms/{id}/sets`.
- Nơi dùng đã chuyển sang `bom_norms`: lệnh sản xuất, tính NVL cần xuất, hoạch định (theo ngày bắt đầu của lệnh dự kiến), gợi ý đặt hàng, gia công ngoài, lắp ráp, NVL so định mức, khấu trừ TTĐB.
- Màn Định mức mở cả khi chỉ bật Kho nâng cao (`AppModules.AlsoIn`). Quyền mới `bom.approve`. SL cho 1 sản phẩm giữ 10 số lẻ.
- Web: `screens/costing/BomScreen.tsx`; sửa ProductionOrderScreen, CostingExtraScreens, Attachments.
- Kiểm thử: BomsTests, AppModulesTests, t320, ui/erp-330; hồi quy 40 bài có dùng định mức, sản xuất, hoạch định, kho, tệp đính kèm: đạt hết.

## 16/12/2026 — Phân hệ sử dụng: bật, tắt theo từng đơn vị (262)
- CSDL: `262_company_modules.sql` (`companies.modules`, null = dùng tất cả).
- `Domain/AppModules.cs`: khai 17 phân hệ (màn, đường dẫn ghi, phụ thuộc, câu kiểm số liệu), ba gói. `ModuleEndpoints`: GET / PUT `/system/modules`, chỉ quản trị hệ thống, ghi nhật ký.
- Chặn ghi ở `CompanyScope` (403, code module_off); báo cáo ở `ReportGate` (cả quản trị). `SaveOrderInTx`, phiếu giao hàng, hai API HRM kiểm riêng vì không đi qua đường dẫn của phân hệ. Đọc danh sách không chặn.
- `/data-scope/me` trả modules_off, hidden_screens, shown_screens; web dùng `moduleOn`, `screenHidden` (`lib/session.ts`). `FieldDef.module`, cột danh mục có `module`.
- File chính: màn `screens/system/ModulesScreen.tsx`; sửa Shell, ProcessFlow, PeriodEndScreens, CatalogScreen, catalogs, TradeEditor, VoucherEditor, OrderScreen, CrmScreens, HelpChatBox.
- Kiểm thử: AppModulesTests, t319, ui/erp-329; hồi quy 260 bài có đơn vị thử riêng: đạt 259 (t022, t027, t083 cần máy nhận thư giả); t217 chưa chạy được vì cần máy chủ hoá đơn điện tử giả.

## 16/12/2026 — Agent: đo tỷ lệ chứng từ phải sửa (migration 261)
- Migration 261: `agent_vouchers` (không khoá ngoại tới vouchers để đếm được chứng từ đã xoá; `log_id` là mốc nhật ký thay đổi lúc lập xong).
- `AgentQuality`: chỉ tính lần người dùng lưu sửa (PUT chứng từ) đổi trường quyết định bút toán, thuế, kho, công nợ; không tính diễn giải, số phần mềm tự tính lại. `GET /agents/quality?days=`.
- Kiểm thử: AgentQualityTests, t308, t309, ui/erp-328; chạy lại t307, t310–t317.

## 16/12/2026 — Thuế GTGT của hàng về trước hoá đơn, doanh thu thuần ở biểu đồ (không đổi CSDL)
- `ReportEngineSources` (Purchase): thuế dòng Nợ 133 của NH chia vào dòng hàng của hoá đơn mua gốc theo tiền hàng, tính vào kỳ của hoá đơn gốc.
- `TradeDashboardEndpoints`, công cụ `sales_breakdown`: net_vnd − excise_tax − export_tax; đơn vị không bán hàng chịu hai thuế này thì số không đổi.
- Kiểm thử: t296, t076 (đối chiếu TK 511 trừ 521); chạy lại t162, t292.

## 16/12/2026 — Bấm Dừng thì dừng hẳn AI trên máy (không đổi CSDL)
- Chương trình trên máy cứ 2 giây hỏi `GET /ai-runner/jobs/{id}`; việc không còn thì dừng cả cây tiến trình. Lượt hỏi này cũng giữ trạng thái Đang chạy khi câu trả lời dài hơn 45 giây.
- t303 dùng tài khoản riêng t303a, không đụng máy người dùng thật đã ghép. Kiểm thử: t303, ui/erp-310.

## 16/12/2026 — Hỏi giá nhiều nhà cung cấp từ đề nghị mua (migration 260)
- Migration 260: bảng `quote_requests` (một dòng mỗi nhà cung cấp, gửi lại thì cập nhật); mẫu thư loại `quote-request`.
- `QuoteRequestEndpoints.cs`, `VoucherPrint.QuoteRequest`, `QuoteRequestDialog.tsx`. Đã báo giá tính theo báo giá NCC không phải nháp của đề nghị (`QuotedSql`), không lưu trạng thái riêng.
- Kiểm mọi nơi nhận trước khi gửi thư đầu tiên; một nơi gửi lỗi thì báo lỗi nơi đó, nơi khác vẫn gửi. Chỉ đề nghị Chờ đặt mua đã duyệt xong mới gửi được. Đề nghị đã hỏi giá không xoá được.
- Kiểm thử: t318 (thêm phần yêu cầu báo giá), ui/erp-327, MailTemplatesTests, t102. Chạy lại t048, t158, t177, t184, t190, t201, t202, t212, t292, t317.

## 16/12/2026 — In và gửi thư đơn hàng, báo giá (migration 259)
- Migration 259: `orders.emailed_at`, `emailed_to`; mẫu thư loại `order`.
- `OrderPrint.cs`, `OrderDocEndpoints.cs` (`/orders/{id}/pdf`, GET / POST `/orders/{id}/email`), `OrderMailDialog.tsx`. Ghi mail_log loại order và nhật ký kiểm toán.
- Kho xuất của đơn bán không in ra cho khách. Phần mềm không tự gửi: người dùng bấm gửi từng đơn.
- Kiểm thử: t318 (mới), ui/erp-326, MailTemplatesTests, t102 (thêm loại thư). Chạy lại t048, t158, t177, t184, t201, t202, t203, t208, t212, t292, t317.

## 16/12/2026 — Thanh toán không dùng tiền mặt: khoản trả qua tạm ứng (không đổi CSDL)
- `TaxExtraEndpoints.NoncashAsync`: chỉ lấy đối trừ của người bán trên hoá đơn; chi phí cùng người bán thì chia theo tỷ lệ; PaidAdvance cho dòng Có 141 (không tính là thuế rủi ro).
- Kiểm thử: t296, ui/erp-325; chạy lại t034, t039, t293.

## 16/12/2026 — Sổ chi tiết bán hàng, bảng kê mua vào khi có ngoại tệ (không đổi CSDL)
- `/trade-vouchers/lines`: unit_price, amount, discount_amount là VND; thêm unit_price_fc, net_fc. Tiền hàng = giá trị ghi sổ + chiết khấu quy đổi để khớp doanh số.
- Áp cho cả Lãi lỗ theo đơn đặt hàng (dùng chung nguồn).
- Kiểm thử: t296, ui/erp-325; chạy lại t029, t076, t154, t162, t291, t292.

## 16/12/2026 — Đổi quyền có hiệu lực ngay (không đổi CSDL)
- `SessionGuard.CheckAsync` trả kèm quyền hiện hành (giữ 15 giây như kiểm phiên, xoá ngay khi sửa vai trò / người dùng); `Program.cs` thay claim perm, adm của token bằng quyền này.
- Web lấy lại `/auth/me` khi mở trang.
- Kiểm thử: t296, ui/erp-325; chạy lại 62 bài có đăng nhập, vai trò, phê duyệt. t070, t071 lệch vì admin dữ liệu thử đang có email (t014 để lại); t273 cần biến môi trường khi chạy API.

## 16/12/2026 — Tính giá thành khi phiếu nhập kho phải duyệt (không đổi CSDL)
- `ApprovalEndpoints.AutoApproveSystemAsync`: ghi một lần duyệt loại auto cho phiếu nhập do `RunCostingAsync` lập; kết chuyển và nhập kho phải ghi cùng giao dịch nên không chờ duyệt được.
- Muốn duyệt số lượng trước khi vào kho: bật nhập kho khi báo hoàn thành (250).
- Kiểm thử: t304.

## 16/12/2026 — Kho nhận trên đề nghị mua hàng (không đổi CSDL)
- Dùng lại `order_lines.warehouse_id` (258) cho đề nghị mua (PR); báo giá NCC không ghi kho, đơn mua lấy kho theo dòng đề nghị (`request_line_id`). Đề nghị đã có báo giá vẫn đổi được kho. Người bị giới hạn kho không ghi được kho ngoài phạm vi.
- MRP: luồng PR mang kho; lần chạy đúng một kho thì đề nghị mua lập ra nhận về kho đó.
- Kiểm thử: t317 (thêm phần đề nghị mua), ui/erp-324. Chạy lại t184, t190, t201, t202, t209, t211, t212, t283, t290, t297, t308, t315, t316.

## 16/12/2026 — Hoạch định riêng một kho (không đổi CSDL)
- `MrpEndpoints.ComputeAsync`: chọn kho thì bỏ mọi luồng hàng có `MrpFlow.Warehouse` khác kho đó hoặc trống; trước đây luồng trống kho tính vào mọi lần chạy theo kho nên một đơn bị tính nhiều lần.
- Khoản trống kho trong kỳ được đếm vào cảnh báo của lần chạy. Dự báo chưa có ô kho.
- Màn MRP: đổi nhãn Tồn mọi kho thành Mọi kho, ghi kho của lần chạy, điền sẵn kho cho lệnh sản xuất.
- Kiểm thử: t317 (thêm phần hoạch định theo kho; `run mrp` dừng ở phần này), ui/erp-324. Chạy lại các bài có hoạch định, lệnh sản xuất, gia công.

## 16/12/2026 — Dải Đủ hàng giao theo từng kho (không đổi CSDL)
- `AtpFlow.Warehouse`, `AvailabilityEndpoints.Data.Of(mặt hàng, kho)`: cùng phép tính, lọc theo kho. Tính ở kho: tồn của kho (trừ hàng khoá kiểm tra, lô thu hồi), đơn mua nhận về kho, đơn bán xuất ở kho, lệnh sản xuất và gia công theo kho thành phẩm, kho NVL (`MrpFlow.Warehouse`), chứng từ kho ngày sau.
- Đơn mua, đơn bán, lệnh sản xuất chưa ghi kho chỉ tính ở mức cả đơn vị. Dòng không ghi kho xuất giữ kết quả như trước.
- `/atp/check` trả thêm `warehouses` (kho không đủ); kho ngoài phạm vi dữ liệu không xét. `/atp/items/{id}?warehouseId=`. Trạng thái `transfer`.
- Kiểm thử: t317 (thêm phần khả năng đáp ứng), ui/erp-323. Chạy lại t150, t190, t203, t205, t206, t208, t209, t280, t290, t296, t297, t304, t314, t315, t316.

## 16/12/2026 — Kho xuất trên đơn bán (không đổi CSDL)
- Dùng lại `order_lines.warehouse_id` (258) cho đơn bán; báo giá, đề nghị mua không ghi.
- `StockLevelEndpoints.Row` thêm Reserved, Short: thiếu khi dưới mức tối thiểu của kho hoặc không đủ giao đơn bán; kho nguồn không chuyển đi phần khách đặt.
- Tồn riêng của kho hiện dưới ô Kho xuất.
- Kiểm thử: StockWatchRulesTests; t317 (thêm đơn bán, giới hạn phạm vi kho), ui/erp-323. Chạy lại 33 bài có đơn bán. t009 không đạt vì dùng mặt hàng mẫu BAN01 của công ty 01 đã ngừng dùng từ trước.

## 16/12/2026 — Kho nhận trên đơn mua hàng (migration 258)
- `order_lines.warehouse_id`: chỉ đơn mua, chỉ dòng hàng có tồn kho; đơn đã lập hoá đơn vẫn đổi được kho nhận. Người bị giới hạn kho không ghi được kho ngoài phạm vi.
- `StockLevelEndpoints.Row`: Have (tồn, phiếu chuyển nháp, đơn mua sắp về kho), Free (chỉ hàng đang có thật) dùng chung cho agent, Việc cần làm.
- Nhập hoá đơn mua từ XML: dòng khớp đơn mua lấy kho của đơn, không có mới lấy kho mặc định.
- MRP theo kho bỏ đơn mua về kho khác; lần chạy cho đúng một kho thì đơn lập ra nhận về kho đó. Trợ lý AI sửa đơn mua nháp giữ nguyên kho nhận.
- Kiểm thử: t317 (mới), t308, ui/erp-323. Chạy lại t030, t114, t140, t141, t157, t176, t184, t187, t190, t201–t203, t212, t240, t259, t262, t287, t292, t305, t315, t316.

## 16/12/2026 — Tồn tối thiểu theo từng kho (migration 257)
- `item_warehouse_levels`; hàm SQL `item_min_stock(mặt hàng, kho[])`, `item_max_stock(mặt hàng)` thay mọi chỗ đọc `items.min_stock` để xét thiếu hàng.
- Đơn mua, đơn bán không ghi kho: mức của kho so với tồn thực tế cộng phiếu chuyển nháp; đang đặt mua, đã nhận đặt chỉ xét ở mức cả đơn vị.
- `StockWatchRules.Transfers`: lấy phần vượt tối đa của kho nguồn trước, phần giữa tối thiểu và tối đa chỉ để đưa kho khác lên tối thiểu; không lấy kho bên gia công, hàng đang khoá kiểm tra chất lượng.
- Mặt hàng theo lô, giá đích danh: chỉ báo, phiếu chuyển lập tay để chọn lô.
- Kiểm thử: StockWatchRulesTests; t316, ui/erp-322. Chạy lại t030, t031, t036, t054, t061, t154, t180, t190, t199, t238, t292, t315.

## 16/12/2026 — Agent Tồn kho, đặt hàng (không đổi CSDL)
- `StockWatchRules`, `StockWatchAgent`. Dùng chung SQL với màn hình: `PurchaseEndpoints.ReorderSql`, `StockEndpoints.SlowSql`, `TradeEndpoints.ExpiryLotsAsync`; lập đơn qua `PurchaseEndpoints.CreateOrdersAsync` trạng thái nháp.
- Đơn mua nháp, đề nghị mua chưa tính vào khả dụng nhưng trừ khi tính số lượng đặt. Lúc bấm lập đơn, xét lại mặt hàng còn thiếu không.
- Mặt hàng tự sản xuất (khai, hoặc có định mức): không đề xuất đặt mua.
- Chưa làm: tồn tối thiểu theo từng kho, so lô sắp hết hạn với tốc độ bán, tự gửi đơn cho nhà cung cấp.
- Kiểm thử: StockWatchRulesTests; t315, ui/erp-321. Chạy lại t030, t031, t061, t090, t176, t292, t311, t313.

## 16/12/2026 — Sửa LD01–LD09 (migration 256)
- Tái hiện từng điểm trên bản chưa sửa rồi mới sửa; kết quả từng mục ở [bàn giao](docs/REVIEW_LUONG_DU_LIEU_20261216.md).
- LD03 sửa ở hàm dùng chung `PurchaseXmlEndpoints.UnitAsync` nên áp cho cả hoá đơn bán từ XML, phiếu nhập từ ảnh; `item_units` nhận hệ số 1 (hai tên gọi của cùng một đơn vị).
- 256: `agent_mails.retry` (số lần còn tự thử lại thư lưu lỗi).
- Chứng từ đã lập trước bản này không tự sửa: cần soát các hoá đơn nhập từ XML có đơn vị khác đơn vị kho.
- Kiểm thử: t307–t310, t312, t314 (mới), ui/erp-320. Chạy lại 36 bài liên quan; t303 chưa chạy vì có người đang dùng AI trên máy ở CSDL này.

## 16/12/2026 — Bàn giao rà soát luồng dữ liệu
- [LD01–LD09](docs/REVIEW_LUONG_DU_LIEU_20261216.md) ghi cách tái hiện và tiêu chí kiểm thử từ mốc `ed905e3`. Chưa sửa nghiệp vụ hoặc dữ liệu. Khi bàn giao, 1.758 kiểm thử .NET và TypeScript đạt, chưa chạy live cho các tình huống này.

## 16/12/2026 — Agent Dòng tiền (không đổi CSDL)
- `CashWatchRules`, `CashWatchAgent`. Số liệu từ `CashForecastEndpoints.LoadAsync` (tách từ màn Dự báo dòng tiền), thói quen trả chậm từ `DebtCollectAgent.UsualLateAsync`, lời hẹn từ `debt_promises`.
- Thận trọng hơn màn dự báo: khoản thu quá hạn không coi là thu ngay. Khoản nhà cung cấp chỉ đề xuất trả khi sau đó không ngày nào trong khoảng xem trước xuống dưới mức tối thiểu.
- Chưa làm: lập sẵn lệnh trả tiền từ việc chờ, báo tiền nhàn rỗi, dự báo riêng từng tài khoản ngân hàng.
- Kiểm thử: CashWatchRulesTests; t313, ui/erp-319. Chạy lại t046, t050–t052, t093, t096, t111, t114, t167, t305, t310, t312.

## 16/12/2026 — Agent Thuế (migration 255)
- `TaxReviewRules` (khai bổ sung hay khai kỳ phát hiện, mức nhắc, các kỳ đã kết thúc), `TaxReviewAgent`. Chỉ dùng quy tắc, không gửi số liệu cho AI.
- Căn cứ: khoản 5 Điều 12 Luật 108/2025/QH15, Điều 12 Nghị định 252/2026/NĐ-CP, sai sót thuế đầu vào theo Nghị định 181/2025/NĐ-CP. Tăng số phải nộp: khai bổ sung kỳ phát sinh. Thuế đầu vào làm giảm số phải nộp hoặc chỉ đổi số chuyển kỳ sau: khai kỳ phát hiện.
- Kỳ trước khai bổ sung làm [22] kỳ sau đổi: không khai bổ sung kỳ sau, khai chênh lệch vào [37], [38] của kỳ đang khai.
- Tách hàm dùng chung: `TaxFilingEndpoints.CreateAsync / RefreshAsync`, `TaxExtraEndpoints.VatReconcileAsync`; `AgentItems.SyncAsync` và `AgentDoc` dùng chung với agent Soát sổ.
- 255: `tax_filings.values_at` (lúc lấy số liệu lên tờ khai), `agent_items.weight` (việc đã bỏ qua chỉ hiện lại khi nặng hơn).
- Kiểm thử: TaxReviewRulesTests; t312, ui/erp-318. Chạy lại t298, t299, t308–t311, t034, t044, t075, t146, t155, t158; chạy agent trên dữ liệu t158, t173 (TNCN, khai tháng và quý).

## 16/12/2026 — Agent Soát sổ, khoá kỳ (không đổi CSDL)
- `CloseReviewRules`, `CloseReviewAgent`: dùng lại `PeriodCloseCheckEndpoints.RunAsync` và `AnomalyEndpoints.FindAsync`, thêm chứng từ gây ra và cách sửa từng mục.
- Thêm so sánh phát sinh từng tài khoản 5xx–8xx với ba tháng trước (bỏ KC, GT), khoản tháng nào cũng có mà tháng này chưa có, nhà cung cấp dịch vụ chưa có hoá đơn tháng này.
- Khoá việc `{yyyy-MM}:{mục}`: đạt thì tự đóng, hỏng lại thì mở lại; đã bỏ qua thì chỉ hiện lại khi số lượng tăng; khoá sổ thì đóng hết.
- AI (tắt sẵn) giải thích biến động theo chứng từ lớn nhất; lời có con số không nằm trong dữ kiện thì bỏ (`DebtCollectRules.NumbersKnown`).
- Kiểm thử: CloseReviewRulesTests; t311, ui/erp-317. Chạy lại t307–t310 và các bài có kiểm tra khoá sổ.

## 16/12/2026 — Agent Thu hồi công nợ (migration 254)
- `DebtCollectRules`, `DebtCollectAgent`, bảng `debt_promises` (một lời hẹn đang chờ mỗi khách), `/debt-promises`. Chỉ TK 131. Agent không tự gửi thư.
- Thư gửi qua `DebtReminderService.SendOneAsync` (thêm tiêu đề, lời nhắn): vẫn mẫu thư, biên bản đối chiếu, nhật ký như nhắc tay. Lời nhắn là chữ thường, đặt sau câu chào.
- Không nhắc dồn: khách vừa xử lý hoặc vừa có thư nhắc (kể cả tự động) trong số ngày đã đặt thì bỏ qua, trừ khi vừa thất hẹn. Đang có phiếu khiếu nại thì khuyên giải quyết trước.
- Lời hẹn: tiền thu tính từ ngày ghi lời hẹn (Có 131 đối ứng 11x).
- AI viết lời nhắn (tắt sẵn): có con số không nằm trong dữ kiện thì bỏ.
- Kiểm thử: DebtCollectRulesTests; t310 (SMTP giả), ui/erp-316.

## 16/12/2026 — Agent Đối chiếu ngân hàng (không đổi CSDL)
- `BankAgentRules` (suy ra đối tượng, hoá đơn, thói quen, gần trùng), `BankMatchAgent`. Khớp lại bằng `BankReconEndpoints.AutoMatchAsync`; lập giấy báo qua `BankReconEndpoints.CreateAsync` (tách từ /create-vouchers); đối trừ
  hoá đơn bằng `DebtSettlementEndpoints.SaveItemsAsync`.
- Hai mức: chỉ gợi ý / tự ghi sổ. Không có lập nháp vì dòng sao kê chỉ khớp với chứng từ đã ghi sổ.
- So số tiền theo cả số còn nợ và số hoá đơn chưa đối trừ (khách có khoản ứng trước chưa đối trừ vẫn có thể trả đủ hoá đơn).
- Không lập: gần trùng chứng từ đã ghi, chuyển nội bộ, nộp ngân sách (phải ghi loại thuế, kỳ), tài khoản ngoại tệ / vàng. Không có căn cứ thì để trống tài khoản.
- Kiểm thử: BankAgentRulesTests; t309, ui/erp-315.

## 16/12/2026 — Agent Kiểm tra, hạch toán hoá đơn mua (migration 253)
- `InvoicePostRules` (kiểm, điều kiện tự ghi sổ), `InvoiceSignature` (chữ ký số XML-DSig: nội dung chưa sửa, chữ ký trùm lên DLHDon, chứng thư ghi nguyên mã số thuế người bán), `InvoicePostAgent`.
- Lập chứng từ qua `PurchaseXmlEndpoints.CreateAsync` (tách từ /purchase-xml/create) nên kiểm tra và quy trình duyệt giống lập tay; đính kèm tệp XML, PDF của hộp.
- Ba mức: chỉ gợi ý / lập nháp (mặc định) / tự ghi sổ khi đủ điều kiện. Nháp người dùng đã xoá thì không lập lại. Dịch vụ hằng tháng nhận theo tên bỏ tháng, năm.
- AI (`AgentAi`, tắt sẵn): gợi ý mã hàng, tài khoản chi phí; chỉ nhận mã có trong danh mục, người duyệt bấm Dùng mới có hiệu lực; cùng hoá đơn không hỏi lại. 253 thêm chức năng `agent` vào nhật ký AI.
- Chưa kiểm chuỗi chứng thư, thu hồi chứng thư (cần danh sách tổ chức chứng thực).
- Kiểm thử: InvoicePostRulesTests; t308 (ký thật bằng openssl, AI giả), ui/erp-314.

## 16/12/2026 — Khung agent tự động + agent Lấy hoá đơn (migration 252)
- Người dùng chọn 5 agent: lấy hoá đơn, kiểm tra / hạch toán hoá đơn mua, đối chiếu ngân hàng, thu hồi công nợ, soát sổ / khoá kỳ. Mặc định mức lập nháp.
- Khung: `AgentRules.All` (khai agent), `IAgent`, `AgentService` (tác vụ nền `agents`, mỗi phút), `AgentItems` (việc chờ người), bảng `agent_settings / agent_runs / agent_items`. Agent chạy bằng quyền hiện tại
  của người chịu quyền; chỉ quản trị hệ thống chọn được người khác mình. Mất quyền thì agent tự tắt.
- Lấy hoá đơn: IMAP (MailKit, MIT) với mật khẩu ứng dụng hoặc ứng dụng Microsoft 365 (client credentials, quyền IMAP.AccessAsApp). Chỉ dùng quy tắc, không gửi thư cho AI, không tự mở đường dẫn.
- Cổng hoá đơn của cơ quan thuế: chưa làm — đòi mật khẩu + captcha, không thấy API công khai. Đã đọc Điều 36, 37, 39 NĐ 254/2026 (bản quét): người mua được khai thác; không chuyển thông tin lấy từ cơ quan thuế cho
  bên thứ ba khi chưa được đồng ý.
- Nâng `System.Security.Cryptography.Pkcs` (bản kéo theo có lỗ hổng mức cao).
- Kiểm thử: AgentRulesTests; t307 (máy chủ thư giả `fake_imap.py`), ui/erp-313. Chưa thử với Gmail / Microsoft 365 thật.

## 16/12/2026 — Nhập hoá đơn mua, phiếu nhập kho từ Excel có mã hàng chưa khai (migration 251)
- Cùng cách với hoá đơn mua từ tệp XML (246): thiếu mã không phải lỗi, chứng từ lưu chờ, chưa vào sổ và kho; đủ mã mới lập. Chỉ MH, NK (hàng mới về); HD, XK, TL, TM, CK phải có hàng sẵn nên thiếu mã vẫn là lỗi.
- Các lỗi khác của chứng từ thiếu mã (đối tượng, kho, vụ việc, đơn giá, trùng số, trùng hoá đơn) báo ngay ở bước Kiểm tra, không đưa vào danh sách chờ.
- `TradeImportEndpoints.ProcessAsync` tách ra từ hàm nhập tệp, dùng chung cho tệp Excel và danh sách chờ nên mọi kiểm tra, quy trình duyệt, hạn mức giống nhau.
- Bảng `trade_import_parked`: giữ nguyên mã trong tệp + mã kế toán đã chọn; dò lại danh mục mỗi lần mở. Lập nhiều chứng từ: chứng từ lỗi ở lại kèm lý do, chứng từ khác vẫn lập.
- Việc cần làm, kiểm tra trước khoá sổ, lịch sử nhập có số chứng từ chờ.
- Kiểm thử: TradeImportTests; t306, ui/erp-312; chạy lại 21 kịch bản có nhập Excel (t047, t062, t074–t082, t108, t114, t124, t125, t137, t193, t198, t200, t284, t301).

## 16/12/2026 — Thứ tự thanh toán tiền thuế: tiền nộp từ 01/07/2026 chưa ghi kỳ không tự trừ
- Đã đọc nguyên văn khoản 4 Điều 14 Luật 108/2025/QH15 (Công báo) và Điều 42 Thông tư 89/2026/TT-BTC: nộp theo mã khoản phải nộp người nộp thuế chọn; không có mã thì không tự trừ, người nộp thuế chọn sau.
  Luật mới không còn điều về thứ tự thanh toán; trước đó theo Điều 57 Luật 38/2019/QH14 (khoản đến hạn sớm trước).
- `TaxDebtRules.NoAutoFrom`, `Payment.Hold`, `Result.Unassigned`: phần chưa ghi kỳ để riêng; nộp trước 01/07/2026 và khoản phải nộp ngay (thuế khâu nhập khẩu, phí, tiền chậm nộp) giữ cách cũ.
- `GET /tax/payment-suggestions`, `POST /tax/payment-vouchers/allocations` (một lần nhiều chứng từ, sai một chứng từ thì không ghi chứng từ nào). Chứng từ chưa ghi loại thuế khi còn thuế nhà thầu cùng TK thì không chọn sẵn.
- Sửa luôn: chứng từ nộp đã huỷ bằng bút toán huỷ trước đây thành "nộp X, phải nộp thêm X" — nay bỏ cả hai; hàng bán bị trả lại bằng tiền, huỷ phiếu thu bán lẻ là giảm số phải nộp, không phải tiền nộp thuế.
- Dự báo dòng tiền trừ tiền đã nộp chưa ghi kỳ vào số còn nợ, không tính trùng.
- Không đổi CSDL. Kiểm thử: TaxAllocationTests; t305, ui/erp-311; chạy lại t298 + erp-305, t044, t046, t052, t075–t078, t093, t096, t111, t114, t121, t167.

## 16/12/2026 — Phiếu nhập thành phẩm khi báo hoàn thành qua phê duyệt (migration 250)
- Cách làm phổ biến: nhập kho tự động khi xác nhận sản xuất ghi sổ ngay, không có bước duyệt riêng; báo hoàn thành và nhập kho là hai việc tách nhau. Nên theo đúng quy trình đơn vị tự khai: có quy trình cho phiếu nhập kho thì duyệt, không có thì ghi ngay.
- Trước đó đơn vị có quy trình thì không báo hoàn thành được, và phiếu nháp duyệt xong cũng không ghi sổ được (bị coi là phiếu phần mềm lập). Nay `LinkedPosting` nhận phiếu này.
- Trigger duyệt: riêng bước tính giá thành thay giá tạm tính trên phiếu nhập hoàn thành đã ghi sổ (biến phiên `erp.receipt_reprice`) thì không đòi duyệt lại — kể cả phiếu ghi sổ trước khi có quy trình; số lượng không đổi. Tính giá thành chặn khi còn phiếu chưa ghi sổ.
- Kiểm thử: tests/live/t304.py, t297.

## 16/12/2026 — Thuế GTGT đầu vào dùng chung khi kỳ không có doanh thu (migration 249)
- Đã đọc nguyên văn khoản 2 Điều 23 NĐ 181/2025 và điểm a, c sửa theo NĐ 144/2026 (bảng so sánh của Thư viện Pháp luật): chỉ có tỷ lệ theo doanh thu của kỳ; TSCĐ giai đoạn đầu tư XDCB tạm theo tỷ lệ của phương án SXKD, điều chỉnh trong 3 năm từ năm đầu có doanh thu.
  Không thấy công văn nào cho kỳ không doanh thu. Điểm c xác nhận tử số gồm doanh thu không phải kê khai (đúng như đã làm ở 244).
- Bảng `vat_shared_ratios` (tỷ lệ + căn cứ theo đúng kỳ khai). `VatAllocation.Pending` chặn lập tờ khai, xuất XML, lập bút toán; kỳ có doanh thu thì bỏ qua tỷ lệ ghi tay.
- Kiểm thử: VatAllocationTests, t299 (thêm đoạn 249).

## 16/12/2026 — AI qua CLI bằng tài khoản trên máy người dùng (migration 248)
- Người dùng yêu cầu dùng tài khoản AI trên máy qua CLI, tham khảo HRM. Lấy mô hình của HRM: mỗi người ghép máy của mình bằng mã kết nối, máy hỏi việc, chạy `claude -p` / `codex exec` tắt hết công cụ, trả kết quả.
- Gắn ở `AiGateway` (loại `cli`, nguồn `user`) nên mọi chức năng AI dùng chung; `ResolveAsync` nhận `userId`, câu hỏi theo lịch không truyền. `Domain/AiCli.cs` đổi hội thoại dạng khối ↔ chữ, công cụ tra số liệu vẫn chạy trên máy chủ.
- Khác HRM: chính sách theo đơn vị; máy giữ yêu cầu chờ việc 20 giây (ít gọi, nhận việc nhanh); có ảnh; việc bị xoá ngay khi đọc xong thay vì giữ 1 ngày; thêm `--safe-mode`; chưa có Copilot.
- Tài khoản cá nhân được coi là gửi ra ngoài: đọc ảnh phiếu phải bật mức "cho gửi ra ngoài".
- Kiểm thử: tests/live/t303.py (chương trình thật + lệnh claude giả), ui/erp-310-shot.js, AiCliTests; chạy thật với Claude 2.1.179 và Codex 0.178 đã đăng nhập trên máy phát triển: hỏi số dư TK và đọc phiếu phông chữ viết tay đều đúng.
  dotnet test 1656/1656, tsc, guides-check 365/365; các kịch bản AI cũ 0 BAD.

## 16/12/2026 — Nhập kho từ ảnh phiếu (migration 247)
- Người dùng yêu cầu đọc phiếu nhập cả in lẫn viết tay, cả tại máy chủ lẫn bằng AI.
- `Infrastructure/ScanImage.cs`: xoay theo thông tin máy ảnh, làm phẳng ánh sáng, nắn thẳng, xoá kẻ ô (kẻ ô làm mất cột số lượng). `OcrService.ReadWords` lấy chữ kèm vị trí. `Domain/ReceiptScan.cs` dựng lại bảng, đối chiếu số lượng × đơn giá = thành tiền.
- AI: `ReceiptScanReader.ReadAiAsync` qua `AiGateway` (thêm khối ảnh cho chuẩn OpenAI); tuỳ chọn đơn vị `scan_ai` off / local / any, kiểm ở máy chủ; hạn mức và nhật ký AI như trợ lý (`feature = scan`).
- `receipt_scans` giữ ảnh + số liệu chờ soát; tạo chứng từ luôn là nháp (NK, hoặc MH hàng về trước hoá đơn), ảnh chuyển thành tệp đính kèm.
- Kiểm thử: tests/live/t302.py (phiếu vẽ bằng máy: ảnh in, ảnh nghiêng mờ, PDF quét, phiếu giao hàng), ui/erp-309-shot.js, ReceiptScanTests; dotnet test 1645/1645, tsc, guides-check.
- Đo trên 180 phiếu vẽ ngẫu nhiên (nghiêng ±3°, mờ, bóng tối): khoảng 96% ô số lượng / đơn giá đúng; mọi ô sai đều được đánh dấu, phiếu đọc sót dòng có cảnh báo.
- CHƯA kiểm với phiếu giấy chụp thật, chữ viết tay và mô hình AI thật (chỉ thử bằng máy chủ AI giả). Mẫu 01-VT theo TT 99/2025 chưa đối chiếu được bản gốc phụ lục; bộ đọc nhận theo tên cột nên không phụ thuộc bố cục cố định.

## 16/12/2026 — Hoá đơn mua từ tệp XML chờ mã hàng (migration 246)
- Người dùng yêu cầu: hoá đơn đọc từ tệp có mã hàng chưa có vẫn nhập vào, cảnh báo mã cần thêm; thêm / sửa mã thì cập nhật lại, lúc đó mới ghi sổ.
- Bảng `purchase_xml_parked` giữ XML + lựa chọn từng dòng (không phải chứng từ, không có số); tệp ở `attachment_staging.parked_id` không bị dọn sau 1 ngày. Mã hàng dò lại từ danh mục mỗi lần đọc (`Domain/InvoiceItemMatch.cs`),
  nên thêm / sửa / ngừng dùng mặt hàng, nhập Excel, sửa bảng ghép mã đều có hiệu lực ngay, không cần móc vào từng chỗ ghi danh mục.
- `/purchase-xml/create` từ chối dòng không có mã và không chọn tạo mới (trước đây tự tạo mặt hàng); mọi lối lập, kể cả gửi duyệt, đều qua chặn này. Đổi hành vi API: bên gọi ngoài phải gửi `new_type` khi muốn tạo mặt hàng.
- Bảng ghép mã (`purchase_xml_maps`, thêm `line_name`) xem, sửa, xoá. Trùng tên nhiều mặt hàng thì không tự chọn. Hai dòng cùng mã + tên chọn tạo mới thì tạo một mặt hàng. XML trùng số thứ tự dòng thì đánh lại.
- Nhắc ở Việc cần làm, kiểm tra khoá sổ tháng, hộp hoá đơn đầu vào.
- Kiểm thử: tests/live/t301.py, tests/live/ui/erp-308-shot.js, InvoiceItemMatchTests; 13 kịch bản hoá đơn XML liên quan 0 BAD (t117, t119, t132 cần máy lưu tệp ngoài / nhận dạng chữ nên dừng ở bước đó);
  dotnet test 1626/1626, tsc, guides-check.

## 16/12/2026 — Số dư đầu kỳ chi tiết theo vụ việc, mã thống kê, khoản mục phí (migration 245)
- Người dùng yêu cầu: không suy diễn, làm theo đúng thực tế nghiệp vụ và cách các phần mềm kế toán / ERP phổ biến đang làm. Đã tra trước khi làm: chi tiết số dư theo công trình, mã thống kê, khoản mục là không bắt buộc.
- `opening_balances` thêm `job_id`, `stat_code_id`, `expense_item_id`; số dư TK = tổng các dòng. Nhập tay, sửa theo dòng, Excel (3 cột mới), xuất dữ liệu.
- Tổng hợp phát sinh theo vụ việc / mã thống kê, sổ S36 / S44 / S45 lọc vụ việc, báo cáo quản trị tự thiết kế, tính giá thành (154 theo vụ việc khi chưa khai chi phí dở dang đầu kỳ), theo dõi dự án đều có số đầu kỳ.
- Điều chuyển vị trí kho khi kỳ đã khoá sổ: giữ như hiện tại (không chặn) — chuyển ngăn trong cùng kho không đổi tồn kho, không có bút toán, nên không thuộc khoá kỳ kế toán.
- Kiểm thử: tests/live/t300.py; 49 kịch bản có dùng số dư đầu kỳ 0 BAD; dotnet test 1619/1619, tsc, guides-check.

## 16/12/2026 — Tờ khai 01/GTGT: phân bổ thuế đầu vào, điều chỉnh kỳ trước (migration 244)
- Đánh dấu mục đích sử dụng của hoá đơn ở bảng kê (`vat_uses`): mua vào dùng chung / dùng cho hàng không chịu thuế / không đủ điều kiện; bán ra không phải kê khai thuế ([32a]). Không đánh dấu thì số như cũ.
- [25] = [24] − phần không được khấu trừ; thuế dùng chung theo tỷ lệ doanh thu của kỳ khai, tử số gồm doanh thu không phải kê khai từ 20/06/2026 (NĐ 144/2026 sửa NĐ 181/2025). Bút toán Nợ TK người dùng chọn / Có 133
  (`vat_nondeductible_vouchers`), không lên bảng kê, không báo lệch đối chiếu; khấu trừ cuối kỳ nhắc khi chưa lập.
- Khai thêm (`vat_adjustments`): [37] giảm / [38] tăng số còn được khấu trừ, [25] ±, [39a], [40b], [42], và [32b], [34a] của mẫu TT 89/2026 (kỳ từ 7/2026). Gợi ý [37] / [38] từ tờ khai bổ sung đã nộp; phần đã khai điều chỉnh bỏ khỏi [22].
  Cảnh báo tờ khai bổ sung của kỳ cũ chưa vào kỳ nào.
- Căn cứ pháp lý đọc qua nguồn thứ cấp, chưa đối chiếu văn bản gốc. Chưa làm: phân bổ lại theo doanh thu cả năm (các nguồn mâu thuẫn về việc còn áp dụng từ 01/07/2025 hay không), lược đồ XML của mẫu mới.
- Kiểm thử: tests/live/t299.py, tests/live/ui/erp-306-shot.js, VatAllocationTests; 19 kịch bản thuế liên quan 0 BAD; dotnet test 1619/1619, tsc, guides-check.

## 16/12/2026 — Loại thuế, kỳ tính thuế trên chứng từ nộp; tách thuế nhà thầu (migration 243)
- Người dùng chốt: giữ TK 33311 / 3334, ghi thêm loại thuế + kỳ cho tiền nộp. Bảng `tax_payment_allocations` (một chứng từ nhiều loại / nhiều kỳ), ghi được cho chứng từ đã ghi sổ, kể cả kỳ khoá; không đổi sổ cái.
- Nộp thuế: hai loại mới Thuế GTGT / TNDN nhà thầu nước ngoài (số phải nộp = chứng từ NT); chọn kỳ khi nộp; mục Chứng từ nộp thuế để ghi bổ sung; tiền đã ghi kỳ trừ đúng kỳ, chưa ghi thì của đơn vị, kỳ có hạn sớm trước; cảnh báo khi
  nhà thầu còn nợ mà có tiền nộp chưa ghi loại.
- Hạn nộp thuế nhà thầu theo tuỳ chọn đơn vị: từng lần phát sinh (ngày thứ 10, mặc định) / đã đăng ký theo tháng (ngày 20 tháng sau) — Luật 108/2025/QH15, NĐ 252/2026/NĐ-CP (đọc qua bài tổng hợp, chưa đối chiếu toàn văn); có trong Soát tham số.
- Khấu trừ GTGT cuối kỳ: để riêng phần nhà thầu chưa nộp (trước đây bù trừ nhầm với thuế đầu vào của đơn vị).
- Quyết toán TNDN chỉ tiêu E: bỏ thuế nhà thầu, nộp quyết toán, quý của năm khác khi đã ghi kỳ; bỏ chứng từ nộp đã huỷ; phần chưa ghi kỳ vẫn theo ngày nộp, có cảnh báo.
- Kiểm thử: tests/live/t298.py, tests/live/ui/erp-305-shot.js, TaxAllocationTests; 17 kịch bản thuế liên quan đạt, t146 sửa kỳ vọng theo hành vi mới, t120 cần Tesseract (không liên quan); dotnet test 1616/1616, tsc, guides-check.

## 16/12/2026 — Nhập kho thành phẩm khi báo hoàn thành lệnh sản xuất, giá tạm tính (migration 242)
- Người dùng chốt: nhập kho theo từng lần báo hoàn thành giá tạm tính, điều chỉnh khi tính giá thành cuối tháng. Làm thành tuỳ chọn theo đơn vị (Tuỳ chọn đơn vị › Nhập kho thành phẩm sản xuất), mặc định tắt.
- Mỗi lần báo × thành phẩm một phiếu NK Nợ 155 / Có 154 ghi sổ ngay (CompletionReceipts.cs), kể cả báo cáo công đoạn cuối. Giá tạm tính: nhập tay, hoặc gợi ý từ giá thành định mức / giá thành
  thực tế gần nhất (thứ tự theo tuỳ chọn); không có giá thì chặn.
- Tính giá thành: loại Có 154 tạm tính khỏi dở dang, ghi đơn giá thực tế lên chính phiếu đã lập (không có phiếu điều chỉnh), tự tính lại giá xuất kho của tháng; huỷ thì trả về giá tạm tính.
  Thiếu phiếu tạm tính trong bảng thì không cho tính. Phần hoàn thành chưa nhập kho vẫn vào phiếu nhập cuối tháng.
- Kiểm tra khoá sổ: còn giá tạm tính là mức cao. MRP / khả năng đáp ứng không tính trùng. Phiếu nhập không sửa / xoá lẻ; xoá lần báo thì xoá phiếu (hàng đã xuất thì chặn).
- Kiểm thử: tests/live/t297.py, tests/live/ui/erp-304-shot.js, ProvisionalCostTests; 18 kịch bản live liên quan 0 BAD (t150, t149, t209, t206, t205, t200, t194, t190, t203, t039, t178, t176, t290, t208, t140, t032, t036, t175);
  dotnet test 1612/1612, tsc, guides-check.

## 16/12/2026 — Sửa lỗi TODO đợt 10 (các mục còn lại làm được không cần quyết định thiết kế)
- Gia công ngoài: chọn lô NVL bằng tay ở giao / nhận lại, NVL tiêu hao của lần nhận, từng cách xử lý khi quyết toán (LotPickDialog.tsx; máy chủ thêm `lots` ở dòng quyết toán,
  tự chọn lô chừa phần đã chọn tay ở cách xử lý khác). Không chọn thì vẫn nhập trước xuất trước. Sửa lần nhận giữ các lô đã xuất.
- Hoá đơn phải thanh toán không dùng tiền mặt: thêm chi phí mua chịu Nợ 133 / Có 331 (hoặc Có 111, 112) ở PK, CP, NH; số đã trả theo đối trừ, chia theo tỷ lệ khi chứng từ có nhiều
  hoá đơn / khoản phải trả cùng người bán; NH lấy đối trừ của hoá đơn mua gốc. Gợi ý loại chi phí TNDN dùng chung hàm nên cũng gồm các chứng từ này.
- Tình hình thực hiện đơn (bán, mua): người bị giới hạn phạm vi dữ liệu xem được đơn trong phạm vi (trước đây bị chặn cả màn).
- Mua hàng phân tích: cột Thuế GTGT gồm thuế trên hoá đơn chi phí mua (CP, MH), chia theo chi phí đã phân bổ; giảm giá hàng mua trừ đi.
- Kiểm thử: tests/live/t296.py, tests/live/ui/erp-303-shot.js; 16 kịch bản live liên quan 0 BAD (t208, t221, t034, t039, t293, t292, t155, t158, t211, t029, t030, t183, t240, t290, t106, t143); dotnet test 1604/1604, tsc, guides-check.

## 15/12/2026 — Sửa lỗi TODO đợt 9 (tổng hợp)
- Báo cáo số dư tài khoản, cân đối phát sinh tiểu khoản: TK theo dõi đối tượng tách dư Nợ / dư Có theo từng đối tượng rồi cộng (khớp bảng cân đối phát sinh).
- B01 mở màn mặc định Đến ngày = cuối tháng trước (B02, B03 vẫn từ đầu năm).
- Ghi chú cột Hợp nhất và chú thích Consolidation cập nhật (đã có lợi ích cổ đông không kiểm soát, lợi thế thương mại, thuế hoãn lại…).
- Sổ ngoại tệ (S32 / S33), S44 / sổ chi phí: khoảng ngày tối đa 10 năm như các báo cáo khác.
- Còn lại cần quyết định: số dư ban đầu theo vụ việc / mã thống kê (bảng opening_balances không có chiều này).
- Kiểm thử: tests/live/t295.py (15 OK), tests/live/ui/erp-302-shot.js; 25 kịch bản live liên quan 0 BAD (t008 vướng dữ liệu đơn vị 01); dotnet test 1604/1604, tsc, guides-check.

## 15/12/2026 — Sửa lỗi TODO đợt 8 (phải thu, phải trả)
- Tuổi nợ: chi tiết, in biên bản, thư nhắc theo tài khoản / ngày của lần Xem (không theo ô đang gõ); nút Đặt hạn chỉ hiện ở chứng từ máy chủ nhận (Nợ 331 / Có 131, không phải chứng từ mua bán kho);
  136 / 138: chữ "Đối tượng đã trả trước…", hạn mặc định theo số ngày khách trả trước (PrepayDaysFor 13x).
- Công nợ đầu kỳ theo hoá đơn đã đối trừ: chặn xoá, đổi TK / đối tượng, giảm dưới số đã đối trừ; nhập Excel thay toàn bộ / số còn nợ 0 bị chặn (DebtEndpoints.EnsureSettledKeptAsync).
- Nhóm đối tượng: hộp xoá báo số đối tượng sẽ mất nhóm (CatalogSpec.deleteWarning); 241: quy tắc chăm sóc khách giữ nhóm (FK không còn on delete set null) — nhóm đang dùng thì không xoá được.
- Sổ chi tiết công nợ: TK chỉ 131 / 136 / 138 (phải thu), 331 / 336 / 338 (phải trả); đối tượng mọi vai trò, vai trò đúng xếp trước.
- Biên bản đối chiếu hàng loạt: in quá 300 thì chia phần; gửi email tự chia lô 200.
- Kiểm thử: tests/live/t294.py (23 OK), tests/live/ui/erp-301-shot.js; 31 kịch bản live liên quan: 24 đạt, t022 / t027 / t070 / t071 / t083 cần máy chủ thư giả, t273 cần App:PublicBaseUrl, t094 lệch vì việc cần làm tính theo hôm nay (kịch bản cố định ngày 09/12); dotnet test 1604/1604, tsc, guides-check.

## 15/12/2026 — Sửa lỗi TODO đợt 7 (thuế)
- Lịch nộp thuế xếp theo năm của hạn nộp: hạn tháng 12 / quý 4 năm trước nằm ở lịch năm nay (TaxExtraEndpoints.Calendar).
- Tờ khai 01/GTGT: nút Bảng kê bán ra / mua vào mở đúng kỳ đang xem.
- Thuế tài nguyên: sửa tờ khai giữ vụ việc (cột Vụ việc), hạn nộp lùi theo thứ bảy, chủ nhật, ngày nghỉ (máy chủ trả due_date).
- Giao dịch liên kết: độ dài ô khớp CSDL (tên 250, lý do 250, ghi chú 500, ghi chú đầu kỳ 250 — máy chủ kiểm thêm ghi chú đầu kỳ).
- Quyết toán TNDN: thêm dòng E2, E3, G2, G3 cho khớp công thức E1+E2+E3, G1+G2+G3; E lấy tiền nộp từ sau hạn quý 4 năm trước đến hạn quý 4 năm nay đã lùi ngày nghỉ.
- Phụ lục giảm thuế GTGT: dòng thuế ghi tay trừ dòng ghi giảm có thuế suất (Nợ 33311) và bút toán huỷ — Theo mặt hàng bằng Theo chứng từ.
- Hoá đơn phải thanh toán không dùng tiền mặt: thêm dòng thuế Nợ 133 trên phiếu chi (tiền mặt) / báo nợ (chuyển khoản); kê cả hoá đơn dưới ngưỡng khi cộng cùng ngày, cùng người bán từ ngưỡng (cột riêng); gợi ý loại chi phí TNDN vẫn xét từng hoá đơn.
- Kiểm thử: tests/live/t293.py (40 OK), tests/live/ui/erp-300-shot.js; 30 kịch bản live liên quan 0 BAD (t034, t039, t041 cập nhật theo lịch / chỉ tiêu mới); dotnet test 1604/1604, tsc, guides-check.

## 15/12/2026 — Sửa lỗi TODO đợt 6 (mua hàng)
- Hộp hoá đơn đầu vào: chỉ chứng từ đã ghi sổ mới là "đã hạch toán" (khớp tab Chứng từ chưa có hoá đơn).
- Quyết toán chiết khấu mua: số hoá đơn tối đa 30 ký tự; mẫu thư xem được với quyền xem chứng từ (sửa mẫu vẫn cần quản trị).
- So sánh báo giá NCC → Lập đơn mua: hỏi lý do vượt ngân sách. Chi phí mua / giảm giá hàng mua: bỏ ô TK Nợ trên dòng (máy chủ luôn lấy TK dòng nhập gốc). Ghi chú khoá đề nghị / đơn mua đủ vụ việc, khoản mục phí.
- Bảng kê hàng mua vào: cột Thuế GTGT hàng NK riêng. Biểu đồ mua hàng: trừ giảm giá hàng mua, hàng về chưa có hoá đơn tính tới ngày cuối kỳ. Mua hàng phân tích: gồm chứng từ chi phí mua / giảm giá.
- Gợi ý đặt hàng: giá lần trước theo nhà cung cấp đang chọn, ngày hạch toán; đổi NCC đổi giá.
- Kiểm thử: tests/live/t292.py (38 OK), tests/live/ui/erp-299-shot.js, 23 kịch bản live liên quan 0 BAD (t008 vướng dữ liệu đơn vị 01, t238 cần thư mục kiểm thử đơn vị), dotnet test, tsc, guides-check.

## 15/12/2026 — Sửa lỗi TODO đợt 5 (bán hàng, hoá đơn điện tử)
- Phiếu giao hàng lập được theo đơn bán ngoại tệ (phiếu kho không đòi cùng loại tiền; chứng từ có giá vẫn đòi); ô TK Nợ phiếu giao có 157.
- Màn Hàng bán bị trả lại chỉ hiện trả lại; mở chứng từ giảm giá từ màn khác tự chuyển sang Giảm giá hàng bán. Giảm giá lấy từ hoá đơn theo một đơn tự gắn đơn (lãi lỗ theo đơn).
- Tính giá bán lọc nhóm theo mã nhóm (không theo tên); báo cáo khuyến mại giữ chương trình chỉ có hoá đơn ngoài kỳ; kỳ bảo trì của phiếu từ chối hiện "Đã đóng"; lời báo TK hoa hồng.
- HĐĐT: "Mở chứng từ" đúng loại, nhãn thao tác ở màn theo dõi, khai trước ký hiệu năm sau ở thiết lập. Biểu đồ bán hàng mở sổ chi tiết đúng kỳ.
- Kiểm thử: tests/live/t291.py (41 OK), tests/live/ui/erp-298-shot.js, 23 kịch bản live liên quan 0 BAD (t009 vướng dữ liệu đơn vị 01, t217/t218 cần máy giả lập nhà cung cấp), dotnet test, tsc, guides-check.

## 15/12/2026 — Sửa lỗi TODO đợt 4 (kho, giá thành)
- Phiếu nháp của lệnh lắp ráp, biên bản kiểm kê, lệnh gia công ngoài: ghi sổ một phiếu là ghi sổ cả bộ theo thứ tự (LinkedPosting.cs) — từ nút Ghi sổ ở màn, từ màn chứng từ hoặc tự ghi sổ sau duyệt; trình duyệt thì tính lại giá phiếu nháp để số duyệt = số ghi sổ.
- Kiểm kê, quyết toán gia công: thêm tuỳ chọn không ghi sổ ngay (lập phiếu nháp để trình duyệt); danh sách hiện "Chờ ghi sổ".
- Quyền: nhập Excel xếp vị trí cần lập / sửa chứng từ; truy xuất lô, thu hồi, hai thẻ Kiểm tra chất lượng dùng được với quyền xem chứng từ; ô chọn lô chỉ có mặt hàng theo lô / đích danh.
- Tra cứu serial lọc tình trạng trên toàn bộ rồi mới giới hạn 5.000; Tính giá báo khi 0 tháng; trợ giúp "Bắt buộc ghi vị trí"; sơ đồ quy trình kho đủ gia công, chất lượng, thu hồi, kiểm kê luân phiên, serial, lô.
- So sánh NVL thực tế – định mức: định mức theo thời kỳ tại ngày nhập kho, trừ NVL nhập lại (Có 621). MRP: chọn kho xuất NVL / kho nhập TP khi lập lệnh; bấm số lệnh mở đúng lệnh.
- Kiểm thử: tests/live/t290.py (87 OK), tests/live/ui/erp-297-shot.js, 40 kịch bản live liên quan 0 BAD, dotnet test 1604/1604, tsc, guides-check.

## 2026-12-15 — Claude — TODO_AI đợt 3: mở đúng chứng từ, TK con 131 / 331, ô nhập danh mục
- `GET /reports/voucher-register` nhận thêm `loanId`, `stat` ("g<id>" = gồm mã con); giá trị 0 = dòng không ghi tiêu thức. Màn Bảng kê chứng từ có ô Mã thống kê, nhận lọc khế ước khi mở từ báo cáo.
- Bấm đúp: tổng hợp theo vụ việc / mã thống kê, báo cáo tiền vay, số dư tiền theo ngày, sổ chữ T → bảng kê lọc đúng dòng; sổ nhật ký chung → chứng từ gốc.
- `components/DebtAccountPick.tsx`: chọn TK con 131 / 331 ở Bù trừ, Đề xuất thanh toán (chỉ hiện khi có từ 2 TK chi tiết).
- Danh mục: ô % và tiền vay có 2 số lẻ; gợi ý hiện ở mọi loại ô. Lệnh chi không chọn sẵn chứng từ nháp; tạm ứng để trống TK khi 141 có TK con; hộp phân bổ tay bỏ hoá đơn bị chặn; nhãn lịch thu nợ; nút B09 theo quyền xuất; Excel ngân sách theo tháng thêm khoản mục, bộ phận.
- Kiểm trên API tạm 5191: t289 (mới) 60 OK, ui/erp-296 11 OK (đã xem ảnh); t167, t047, t048 và các kịch bản dùng bảng kê không BAD; dotnet test 1604/1604; tsc, guides-check OK.

## 2026-12-15 — Claude — TODO_AI đợt 2: tiền, công nợ
- Bù trừ công nợ: hoá đơn mua bị chặn thanh toán không tính vào số bù trừ tối đa (`OffsetRow.ApBlocked`, `Max`), không đối trừ vào hoá đơn đó; trước đây cả phiếu báo lỗi.
- Thư nhắc nợ: `DebtReminderInput.Date` — gửi theo đúng ngày đã xem trước. `VoucherService.SaveAsync`: chặn sửa bút toán huỷ ngoại tệ; chứng từ trên tài khoản ngân hàng ngoại tệ phải đúng loại tiền.
- Web: Thu tiền / Trả tiền từ hoá đơn điền số còn nợ, ngoại tệ dùng 1112; đổi về tài khoản ngân hàng VND thì trả loại tiền VND; Lãi lỗ bộ phận bỏ hết nhóm thì gửi `common=none`.
- Kiểm lại: phiếu lập từ đề nghị đã duyệt ghi sổ không qua duyệt là chủ ý (trigger 116 miễn duyệt lại) — không sửa, ghi vào hướng dẫn.
- Kiểm trên API tạm 5191: t288 (mới) 63 OK; ui/erp-295 OK; chạy lại 119 kịch bản liên quan: 107 đạt ngay, t022, t027, t083 đạt khi bật máy nhận thư giả. Không đạt do môi trường: t008 (mặt hàng ngừng dùng ở đơn vị 01), t070, t071 (chưa bật máy nhận thư), t094 (mốc ngày cố định so với hôm nay), t117, t132 (kho tệp ngoài), t218 (cần dịch vụ phụ), t237 (thiếu thư mục deploy ở bản sao), t240 (đụng tác vụ nền API 5190). dotnet test 1604/1604; tsc, guides-check OK.

## 2026-12-15 — Claude — TODO_AI đợt 1: chốt chặn dữ liệu kho, đơn hàng, danh mục
- Mặt hàng: không đổi sang giá đích danh khi đã xuất / chuyển không chọn lô (trước đây tính giá xuất cả đơn vị dừng); không tắt theo dõi serial khi đã có phát sinh.
- Tồn đầu kỳ: `create_only` từ nút Thêm, trùng dòng thì 409. Điều chuyển vị trí: `BinEndpoints.EnsureUnbinnedAsync` kiểm cả ngày sau, dùng chung với nhập Excel; nhật ký ghi đúng create / update.
- Đối tượng: chặn hạn mức nợ, hạn thanh toán âm. Đơn huỷ: chặn phiếu giao, hoá đơn mới theo đơn. Xoá đơn bán lập từ báo giá: báo giá mở lại. `TradeEndpoints.NextItemCodeAsync`: mã DV / X tự sinh bỏ qua mã đã dùng.
- Kiểm trên API tạm 5191: t287 (mới) 65 OK; t019, t029, t056, t073, t114, t125, t140, t141, t162, t164, t165, t176, t182, t183, t187, t191–t194, t198, t206, t282, t286 không BAD; dotnet test 1604/1604; tsc, guides-check OK. Chưa mở trình duyệt (phần web chỉ đổi điều kiện bật nút chuột phải và thêm một trường gửi lên).

## 2026-12-15 — Claude — Sửa kịch bản thử t073 (lô lắp ráp / tháo dỡ)
- Kịch bản nhập lô đầu kỳ số "L-DK" nhưng chờ nhãn "Tồn đầu kỳ". Phần mềm đúng: có số lô thì hiện số lô, không có mới hiện "Tồn đầu kỳ". Sửa kỳ vọng ở 2 chỗ, không đổi mã phần mềm.
- Kiểm trên API tạm 5191: t073 chạy hết, 51 OK, 0 BAD. Đã dọn dữ liệu thử, dừng API tạm.

## 2026-12-15 — Claude — Nhập hoá đơn XML mua / bán: vị trí kho
- Lỗi cũ: `/sales-xml/create`, `/purchase-xml/create` không nhận vị trí và không gọi lưu với `enforceBins`, nên hàng vào / ra kho bắt buộc ghi vị trí mà không có vị trí.
- Dòng ghép nhận `bin_id`; `BinEndpoints.EnsureFileLineBinAsync` kiểm trước khi chia lô để báo đúng số dòng hoá đơn; lưu với `enforceBins: true` như màn hoá đơn. Dòng chia nhiều lô giữ vị trí; dịch vụ bỏ qua vị trí.
- Web: `useBinStockByDate` (tồn vị trí theo ngày từng hoá đơn), `components/FileBinPick.tsx`, dùng ở SalesXmlScreen, PurchaseXmlScreen. Hướng dẫn sales/xml-import, purchase/xml-import.
- Kiểm trên API tạm 5191: t286 (mới), t056, t089, t104, t161, t164, t191, t192, t206, t238, t282 không BAD; ui/erp-294-shot.js (mới) TẤT CẢ OK; dotnet test 1604/1604; tsc, guides-check OK. Đã dọn dữ liệu thử, dừng API tạm.

## 2026-12-15 — Claude — Nhập Excel phiếu thu / chi / kế toán, chi phí mua: quy trình duyệt
- Tách phần xét duyệt của `/trade-import` thành `ApprovalEndpoints.ImportGateAsync`, dùng chung cho `/voucher-import`, `/cost-import`; trả `pending`, gửi thư gộp. `/voucher-import`: `warnings` chỉ đếm chứng từ có thể trùng, ghi chú hiện cả hai lý do.
- Hướng dẫn cash/voucher-import, purchase/cost-import. Giao diện dùng chung `VoucherImportScreen` nên không đổi.
- Kiểm trên API tạm 5191: t285 (mới), t284, t057, t062, t100, t106, t125, t131, t135, t156, t238, t278 không BAD; dotnet test 1604/1604; tsc, guides-check OK. Chưa mở riêng hai màn này trên trình duyệt (đã thử thành phần chung ở màn nhập hoá đơn). Đã dọn dữ liệu thử, dừng API tạm.

## 2026-12-15 — Claude — Nhập hoá đơn / phiếu kho từ Excel: tự chọn lô, quy trình duyệt
- Lỗi cũ: tự chọn lô lấy theo hạn dùng sớm trước kể cả lô hết hạn / thu hồi / chờ kiểm; chứng từ cần duyệt chỉ bị trigger chặn lúc commit nên Kiểm tra (huỷ giao dịch) báo hợp lệ, nhập thì cả tệp lỗi.
- `LotStore.UsableAsync` (SellableAsync gọi lại), `TradeImport.LotSkips` theo loại chứng từ + TK đối ứng. Ghi rõ lô thì giữ lô để bước lưu báo đúng lý do.
- `/trade-import`: xét quy trình duyệt từng chứng từ sau khi đã kiểm đủ như ghi sổ. Không tự gửi duyệt → dòng lỗi; tự gửi → lưu lại nháp + gửi duyệt trong cùng giao dịch; người nhập là người duyệt mọi cấp → ghi sổ luôn; nhập nháp → chỉ lưu ý. Trả thêm `pending`; lịch sử nhập ghi số chờ duyệt. `ApprovalEndpoints.NotifyBatchAsync`: một thư cho mỗi người duyệt.
- Web `VoucherImportScreen`; hướng dẫn sales / purchase / inventory excel-import.
- Kiểm trên API tạm 5191: t284 (mới) 66 OK; t047, t062, t074–t082, t108, t114, t124, t125, t137, t193, t198, t200, t206, t208, t282 không BAD; t073 dừng ở bước 1 vì kịch bản cũ mong lô đầu kỳ tên "Tồn đầu kỳ" (màn lắp ráp, không dùng phần vừa sửa); ui/erp-293-shot.js (mới) TẤT CẢ OK; dotnet test 1604/1604; tsc, guides-check OK. Đã dọn dữ liệu thử, dừng API tạm.

## 2026-12-15 — Claude — Chuông thông báo (tính năng 242, migration 240)
- Người dùng: ERP chưa có phần thông báo như chuông thông báo. Làm chuông ở thanh trên cùng, gom từ dữ liệu nghiệp vụ, không lưu thông báo riêng; bảng `notification_reads` chỉ giữ phần đã đọc theo người dùng + đơn vị (kèm số lượng: tăng thì chưa đọc lại, việc hết thì dọn).
- Máy chủ: `NotificationEndpoints` GET /notifications (refresh), POST /notifications/read. Nguồn: phê duyệt (chờ mình, kết quả 14 ngày — bỏ khi đã gửi lại), góp ý, CRM, cảnh báo vận hành (quản trị), việc cần làm của đơn vị (giữ 5 phút, chỉ người xem được chứng từ và không bị giới hạn phạm vi).
- Lượt web tự hỏi định kỳ (chuông, đề xuất trợ lý, khoá sổ ở chân trang) gửi `X-Background`: `SessionGuard.CheckAsync(sid, background)` vẫn kiểm phiên nhưng không gia hạn — trước đây các lượt này làm phiên không bao giờ hết hạn vì không thao tác.
- Web: `NotificationBell.tsx`, Shell, AppFooter, api.ts, app.css. Hướng dẫn overview/todo, overview/approvals, sys/login-sessions.
- Kiểm trên API tạm 5191: t283 (mới) 101 OK, t225 83, t156 71, t138 90 — không BAD (t225 / t156 / t138 chạy trước khi thêm điều kiện bỏ kết quả đã gửi lại); ui/erp-292-shot.js (mới) TẤT CẢ OK; dotnet test 1604/1604; tsc, guides-check OK. Chưa thử riêng nguồn cảnh báo vận hành và phiếu yêu cầu CRM. Đã dọn dữ liệu thử, dừng API tạm.

## 2026-12-15 — Claude — Nhập hoá đơn XML (bán, mua): duyệt, lô, hạn dùng, serial như lưu trên màn hoá đơn
- Lỗi cũ: `/sales-xml/create`, `/purchase-xml/create` gọi SaveInTxAsync nên bỏ qua kiểm serial (ghi sổ được khi thiếu serial); hàng theo lô / hạn dùng không có chỗ ghi nên không lập được; quy trình bật tự gửi duyệt không chạy (CSDL vẫn chặn ghi sổ khi chưa duyệt).
- Nay dùng `TradeService.SaveCheckedInTxAsync` + `ApprovalEndpoints.SaveWithAutoSubmitAsync`; trả thêm `approval`, câu báo gửi duyệt đứng đầu `warnings`. Bán: dòng nhận source_line_id / source_opening_id / serials; không chọn lô → `LotStore.SellableAsync` (mới: bỏ lô hết hạn, đang thu hồi, trừ phần khoá kiểm tra chất lượng), chia nhiều dòng lô, chiết khấu chia theo số lượng, giữ chỗ lô đã chọn ở dòng khác. Mua: dòng nhận lot_no / expiry_date / serials.
- Web: `SalesXmlScreen` ô Lô xuất + nút Serial; `PurchaseXmlScreen` ô Số lô, hạn dùng + nút Serial. Hướng dẫn sales/xml-import, purchase/xml-import.
- Kiểm trên API tạm 5191: t282 (mới) 62 OK, t164 32, t056 35, t089 51, t104 90, t161 46, t206 132, t238 91 — không BAD; t119 dừng ở bước ảnh quét vì API tạm không thấy công cụ nhận dạng chữ (phần sau chưa chạy); ui/erp-291-shot.js (mới) TẤT CẢ OK; dotnet test, tsc, guides-check OK. Đã dọn dữ liệu thử, dừng API tạm.

## 2026-12-15 — Claude — Hạn mức nợ: kiểm khi đổi trạng thái đơn, nhập hoá đơn từ Excel / XML
- `PUT /orders/{id}/status`: đơn bán chuyển sang Đang thực hiện thì kiểm hạn mức (OrderStatusInput.credit_override); chỉ tính phần chưa lập hoá đơn của đơn (OpenOrdersAsync theo đơn) — mở lại đơn đã lập hoá đơn không cộng hai lần. `SalesXmlEndpoints` /create có ghi sổ: EnforceInvoiceAsync, nhận credit_override. `TradeImportEndpoints` có ghi sổ: không có quyền duyệt vượt → dòng lỗi; có quyền → nhập, ghi nhật ký, dòng ghi "Duyệt vượt: …". Nhập nháp không kiểm. `CreditEndpoints.EnforceAsync` / `EnforceInvoiceAsync` trả câu báo vượt khi đã duyệt vượt (null = không vượt).
- Web: `OrderScreen.changeStatus`, `SalesXmlScreen.create` hỏi Duyệt vượt (saveWithCreditOverride). Hướng dẫn ar/credit, sales/orders, sales/xml-import, sales/excel-import.
- Kiểm trên API tạm 5191: t047 82 OK, t164 32 OK, t062 27 OK, t024 48 OK, t183 62 OK, t156 71 OK, không BAD; ui/erp-290-shot.js (mới) TẤT CẢ OK; dotnet test 1604/1604; tsc, guides-check OK. Đã dọn dữ liệu thử, dừng API tạm.

## 2026-12-15 — Claude — Thực hiện cuối kỳ: Tính giá xuất kho đứng trước Tính giá thành
- Người dùng chốt thứ tự. `PeriodEndScreens.tsx`: bước 'recalc' đứng trước 'costing' (khớp gợi ý Danh mục khoá sổ); chú thích bước nhắc chạy lại sau tính giá thành khi có sản xuất. Hướng dẫn gl/period-end, costing/period-end (bỏ lưu ý thứ tự ngược).
- Kiểm: tsc, guides-check; ui/erp-288-shot.js tìm bước theo tên nên không ảnh hưởng. Chưa mở màn trên trình duyệt.

## 2026-12-15 — Claude — Hộp chat hướng dẫn trên mọi màn (tính năng 241, migration 239)
- Người dùng: làm hộp chat như bên HRM; chọn "Hỏi AI như HRM" (theo hướng dẫn + ô Tra dữ liệu thật, không công cụ đề xuất), không lưu hội thoại, có "Lỗi vừa gặp → Giải thích".
- Máy chủ: `POST /assistant/help` (ai.use) — `AssistantService` thành partial, `Features/HelpChat.cs`; quy tắc thuần `Domain/HelpChatRules.cs` (câu hỏi ≤ 2.000, lịch sử ≤ 6 lượt xen kẽ bắt đầu người dùng, ≤ 4 đoạn hướng dẫn × 2.400 ký tự, chỉ dẫn hệ thống). Không bật tra dữ liệu: chỉ còn knowledge_search; bật: công cụ đọc theo quyền (UsableTools); không bao giờ có công cụ đề xuất. Kiểm từ khoá chặn, hạn mức, che dữ liệu (cả đoạn hướng dẫn, lịch sử); ghi ai_usage feature 'help'. Sql/239 thêm 'help' vào ai_usage_feature_check; nhãn "Hộp chat hướng dẫn" (+ "Phân tích nhóm lỗi") ở AiRules.FeatureLabels.
- Web: `components/help/HelpChatBox.tsx` (lazy, gắn ở Shell), `useFloatingChat` / `useChatResize` (kéo di chuyển, đổi cỡ, phóng to, nhớ ở localStorage erp.helpChat.*), `lib/helpSearch.ts` (tìm trong guides ngay trên trình duyệt: tách đoạn theo "# ", bỏ dấu + so dấu theo thanh điệu "hoá" ≡ "hóa", "chấm" ≠ "chậm"; trọng số tên màn / tiêu đề mục / từ khoá màn, cụm hai từ, màn đang mở chỉ phân hơn kém; chỉ màn người dùng mở được; bản hướng dẫn riêng của quản trị thay bản chuẩn), `lib/helpChatBus.ts` (api.ts + failText ghi lỗi gần nhất 5 phút, bỏ 401 / mất kết nối / /assistant /screen-guides /notifications). `guides/index.ts` thêm allBuiltinGuides; TOOL_LABEL của AssistantScreen export.
- Hướng dẫn: ai/assistant thêm mục Hộp chat hướng dẫn; ai/admin ghi nhật ký "Hộp chat hướng dẫn".
- Kiểm: dotnet test 1604/1604 (HelpChatRulesTests 5); tsc OK; guides-check 363/363; t281 (mới, fake_ai cổng 9581) TẤT CẢ OK trên API tạm 5191; ui/erp-289-shot.js <cid T281> (sau t281 run, trước clean) TẤT CẢ OK qua Vite tạm 5181 — kho hướng dẫn, Mở màn hình, Hỏi AI kèm nguồn, Tra dữ liệu thật, chấm đỏ + Giải thích lỗi, kéo di chuyển, Esc. Đã dọn T281, dừng API / Vite tạm.

## 2026-12-15 — Claude — Hạn mức nợ: kiểm cả khi tự ghi sổ sau duyệt; hoá đơn nháp theo đơn tính ở đơn mở
- Người dùng: kiểm hạn mức nợ cả khi tự ghi sổ sau duyệt. `ApprovalEndpoints.AutoPostAsync` truyền EnforceInvoiceAsync vào TradeService.SetPostedAsync (quyền duyệt vượt của người duyệt chỉ để ghi thông báo; không tự duyệt vượt). Vượt ở chế độ chặn → duyệt vẫn xong, hoá đơn để nháp, post_error nêu lý do (màn phê duyệt / ApprovalPanel đã hiện post_error).
- `CreditEndpoints.OpenOrdersAsync`: đã lập hoá đơn = hoá đơn đã ghi sổ (hoá đơn nháp theo đơn trước đây rơi khỏi cả dư nợ lẫn đơn mở); tham số invoicingVoucherId (StateAsync truyền excludeVoucherId) coi chứng từ đang kiểm là đã lập → xem trước / ghi sổ chính hoá đơn nháp không cộng hai lần.
- Hướng dẫn ar/credit, sys/approval-rules, overview/approvals.
- Kiểm: t047 thêm 5 bước (HĐ nháp theo đơn: dư 0, đơn mở 44; xem trước chính nó: đơn mở 0; ghi sổ: dư 44; tự ghi sổ sau duyệt vượt → nháp + báo; không vượt → ghi sổ) — 62/62 OK; hồi quy t024 48/48, t138 90/90, t156 71/71 — tất cả trên API tạm 5191 (5190 của phiên khác); tsc OK; guides-check OK.

## 2026-12-15 — Claude — "Đã giao" theo đơn bán không tính chứng từ nháp
- Người dùng chốt: "Đã giao" cũng không tính hoá đơn nháp. `TradeEndpoints` danh sách / chi tiết đơn: delivered chỉ chứng từ đã ghi sổ, thêm draft_delivered_qty; `ReportEngineSources` sales/order-analysis: delivered chỉ đã ghi sổ (các nguồn khác — khả năng đáp ứng, MRP, giá thành theo đơn, gợi ý đặt hàng — vốn đã chỉ tính đã ghi sổ).
- Web `OrderScreen`: cột "Giao trên CT nháp"; Lập phiếu giao hàng / Lập hoá đơn bán trừ đã giao + phần nháp (không lập trùng, báo mở chứng từ nháp để ghi sổ). Hướng dẫn sales/orders, sales/order-analysis.
- Kiểm: t183 bước 4b thêm đã giao 40 / giao trên CT nháp 20 + đơn hàng phân tích — 62/62 OK trên API tạm 5191; t240 trên 5191: 397 OK, 2 BAD gửi thư do bản chép tạm không thấy smtp_sink.py (không liên quan); tsc OK; guides-check OK. Chưa xem lại giao diện trên trình duyệt.

## 2026-12-15 — Claude — Hoá đơn nháp không tính là "đã lập hoá đơn" theo đơn hàng
- Người dùng chốt: hoá đơn nháp không tính là đã lập hoá đơn.
- API: `TradeEndpoints` danh sách / chi tiết đơn — invoiced_qty chỉ chứng từ đã ghi sổ, thêm draft_invoiced_qty; `SalesEndpoints` /reports/order-progress — chỉ đã ghi sổ, thêm draft_qty, draft_vouchers; `ReportEngineSources` sales/order-analysis — invoiced / invoiced_value chỉ đã ghi sổ; `CashForecastEndpoints` phần đơn mở chưa lập hoá đơn (bán / mua, thuế nhập khẩu dự kiến) — chỉ trừ chứng từ đã ghi sổ (trước đây hoá đơn nháp rơi khỏi cả công nợ lẫn đơn mở).
- Chưa đổi: `CreditEndpoints.OpenOrdersAsync` (xem TODO_AI — tránh cộng hai lần khi kiểm hạn mức lúc ghi sổ hoá đơn nháp); "Đã giao" vẫn đếm mọi dòng.
- Web: `OrderScreen` cột "Trên HĐ nháp"; % đã xuất / nhận HĐ theo đã ghi sổ; Lập hoá đơn / lệnh sản xuất / khoá dòng dùng đã ghi sổ + nháp (không lập trùng; báo "phần còn lại đã nằm trên hoá đơn nháp"); `OrderProgressScreen` cột SL trên HĐ nháp, HĐ nháp (chưa tính). Hướng dẫn sales/orders, sales/order-progress, sales/order-analysis, purchase/orders, purchase/order-progress, cash (dự báo) cập nhật.
- Kiểm: t183 bước 4b mới (HĐ nháp 20: đã lập 40, trên nháp 20; danh sách đơn; tình hình thực hiện đơn; đơn hàng phân tích) — 61/61 OK trên API bản mới chạy tạm cổng 5191 (5190 của phiên khác); ảnh màn tình hình thực hiện đơn + dòng đơn qua Vite tạm 5181 → 5191 (không lỗi trang); tsc OK; guides-check OK.

## 2026-12-15 — Claude — Thống nhất nhãn trạng thái dự án "Kế hoạch"
- Người dùng chọn "Kế hoạch": `web/src/screens/project/ProjectScreens.tsx` PROJECT_STATUS planned → "Kế hoạch"; `ProjectExtraScreens.tsx` dùng chung PROJECT_STATUS (bỏ bảng nhãn trùng ghi "Chuẩn bị"); `web/src/guides/project.ts` bỏ ghi chú lệch nhãn. Máy chủ không có nhãn riêng.
- Kiểm: tsc OK; `node tests/guides-check.mjs` OK.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn phân hệ Hệ thống (25 màn) — đủ 363 / 363
- `web/src/guides/sys.ts` — đơn vị, văn bản pháp luật, soát tham số theo quy định, người dùng, phiên đăng nhập (12 thẻ: phiên, khoá, 2 lớp, mật khẩu, IP, LDAP / SSO / passkey, chống quét, chính sách phiên), vai trò, phạm vi dữ liệu + xung đột quyền, nhập Excel (thứ tự, kiểm tra, đối chiếu số dư đầu kỳ), quy trình phê duyệt (cấp, hạn mức, tự động, mẫu), nhắc duyệt quá hạn, thư điện tử, SMS / Zalo, khoá API, webhook (tiêu đề, chữ ký, lịch gửi lại), góp ý / báo lỗi, dữ liệu cá nhân, tuỳ chọn đơn vị, thông tin hỗ trợ, nhật ký hệ thống / thay đổi / lỗi, vận hành, lịch sử nhập (hoàn tác), dung lượng tệp, sao lưu. Không ghi tên nhà cung cấp.
- `tests/live/ui/erp-252-shot.js` — sys/sms nay có hướng dẫn chuẩn: kiểm nút sáng sẵn, bản chuẩn → soạn bản riêng → dọn bằng "Dùng lại hướng dẫn chuẩn"; chờ thông báo gửi phiếu tới 5 giây.
- Kiểm: `node tests/guides-check.mjs` OK 363 / 363; tsc OK; t240 run → ui/erp-252-shot.js ALL OK → t240 clean; mở thử hướng dẫn sys/approval-rules, sys/ops trên trình duyệt (hiển thị đúng, không lỗi trang).

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn Phân tích (4 màn) + Trợ lý AI (4 màn)
- `web/src/guides/analysis.ts` — 4 màn dùng chung màn với gl/ratios, sales/charts, gl/mgmt-reports, ai/insights: tóm tắt thao tác + liên kết hướng dẫn đầy đủ ở màn gốc.
- `web/src/guides/ai.ts` — hỏi đáp số liệu (hội thoại, đề xuất chờ duyệt, lịch hỏi định kỳ, giới hạn quyền công cụ), nhận xét tài chính, soát xét chứng từ bất thường (7 dấu hiệu theo mã, ngưỡng ở Tuỳ chọn đơn vị), quản trị AI (9 thẻ: nhà cung cấp, cấu hình, kho kiến thức, hạn mức, quyền, trợ lý lập chứng từ, bảo vệ dữ liệu, thống kê, nhật ký). Không ghi tên nhà cung cấp AI. Tổng 338 / 363.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn nhóm Báo cáo (22 màn)
- `web/src/guides/report.ts` — trung tâm báo cáo (tìm, yêu thích, dùng gần đây, bộ lọc đã lưu), báo cáo tự thiết kế (nguồn, cộng nhóm, so sánh kỳ, lọc cố định, cột tự tính tối đa 10, vai trò), dashboard BI (tối đa 12 ô, 4 dạng, kỳ tương đối, quyền theo từng ô), phân quyền báo cáo (bật / tắt, chỉ xem, giới hạn vai trò / người, báo cáo lương bảo mật, nhật ký xem / xuất); 18 mục "Nhóm báo cáo" sinh từ một hàm chung kèm báo cáo chính của từng phân hệ (theo danh mục báo cáo ở máy chủ). Tổng 330 / 363.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn Hoá đơn (3 màn còn lại) + Tổng quan (5 màn)
- `web/src/guides/invoice.ts` — phiếu xuất kho điện tử (03/XKNB, 04/HGĐL theo kho nhận, thông tin vận chuyển bắt buộc, thay thế), bảng tổng hợp 01/TH-HĐĐT (điều kiện, hạn gửi, lần bổ sung, bảng riêng theo bảng kê, kiểm tra trước khi gửi), sổ thông báo của cơ quan thuế (các mẫu, hạn 01/TB-RSĐT, 04/SS giải trình, chặn phát hành khi ngừng sử dụng).
- `web/src/guides/overview.ts` — trang tổng quan (cách tính số dư, doanh thu / chi phí theo tài khoản), việc cần làm, phê duyệt (thu hồi, sửa tăng tiền phải gửi lại, tự ghi sổ), uỷ quyền phê duyệt, sơ đồ tổng thể. Tổng 308 / 363.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn phân hệ CRM (15 màn)
- `web/src/guides/crm.ts` — tổng quan, khách tiềm năng (trùng, chuyển thành khách), cơ hội (giai đoạn tự đổi khi gắn báo giá / đơn), phiếu yêu cầu + SLA, hồ sơ 360°, chỉ tiêu + dự báo, chiến dịch email / SMS (đồng ý trước, nhãn, khung giờ, giới hạn 24 giờ, tự tạm dừng khi thiếu cấu hình), quy tắc chăm sóc tự động, lịch chăm sóc, phân hạng khách (thứ tự xét hạng theo mã), hiệu quả bán hàng, người liên hệ, quy trình bán hàng, nhóm bán hàng + chuyển giao, khách hàng. Tổng 300 / 363.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn phân hệ Dự án (9 màn)
- `web/src/guides/project.ts` — danh mục dự án, dự toán chi phí, ngân sách + kiểm soát khi phát sinh (cam kết còn mở), so sánh ngân sách, tiến độ + kết chuyển giá vốn, lãi lỗ, phân tích theo vụ việc, hợp đồng xây dựng (chuẩn mực 15: dự toán, khoản thay đổi, kỳ ghi nhận, cách tính). Tổng 285 / 363.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn phân hệ Tiền lương (11 màn)
- `web/src/guides/payroll.ts` — khai bộ phận → TK, hạch toán bảng lương (3 nguồn, bút toán LG, kiểm tra), trả lương / nộp BH, KPCĐ, thuế TNCN (chỉ tính phiếu lập ở màn này), chi phí nhân sự HRM (cách khớp nhà cung cấp), khấu trừ thuế TNCN, 4 báo cáo. Tổng 276 / 363.
- Khi soạn phát hiện lỗi tệp mẫu theo bộ phận lệch cột Đoàn phí — đã sửa ở commit riêng trước đó.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — Sửa: tệp mẫu bảng lương theo bộ phận lệch cột Đoàn phí / Thực lĩnh
- `/payroll/template`: dòng mẫu thiếu ô Đoàn phí nên số thực lĩnh rơi vào cột Đoàn phí (đọc lại: đoàn phí = thực lĩnh, thực lĩnh 0, máy chủ vẫn nhận vì khấu trừ = tổng thu nhập). Thêm ô 0.
- Màn Hạch toán tiền lương: thêm cột Đoàn phí NLĐ (nhập tay / xem), thực lĩnh trừ cả đoàn phí như máy chủ — trước đây hiện sai và báo lệch giả khi tệp có đoàn phí.
- Kiểm: live t172 (thêm kiểm tệp mẫu đọc lại, 36 OK), t035, t173 OK; UI **erp-172** TẤT CẢ OK (thêm kiểm cột); tsc OK. t014 cần thư mục SMTP giả lập, t017 / t021 cần HRM — không chạy được ở máy này.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn phân hệ Tài sản (14 màn)
- `web/src/guides/assets.ts` — danh mục TSCĐ / CCDC (ghi tăng liên kết hoá đơn hoặc lập mới, ghi giảm, đánh giá lại, điều chỉnh, điều chuyển, tách theo số lượng, chuyển sở hữu thuê tài chính), khai đầu kỳ, bảo trì thiết bị, kiểm kê, tính khấu hao / phân bổ (cách tính theo mã `PeriodEnd.cs`), 7 báo cáo. Tổng 265 / 363.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — Tính giá thành: báo cần tính lại khi chi phí đổi sau lần tính
- Lần tính lưu chữ ký chi phí 621–627 + dở dang 154 theo TK × vụ việc (`CostEntryRules`, `detail.cost_sig`; lần tính cũ chưa có chữ ký thì so tổng). `PeriodEndService`: `stale` cho bước giá thành, `/costing` trả `run.stale` và `later` (các tháng sau đã tính). Không đổi CSDL.
- Màn Tính giá thành: dải cảnh báo + danh sách tháng sau (bấm để mở); Thực hiện cuối kỳ: bước chuyển đỏ; kiểm tra trước khi khoá sổ: mục mức cao. Cập nhật hướng dẫn costing/run, costing/period-end.
- Kiểm: xUnit 1599 OK; live t176 (thêm bước, 76 OK), t011, t175, t178, t194, t206 OK; UI **erp-288** TẤT CẢ OK; tsc, guides-check OK.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn phân hệ Giá thành (19 màn)
- `web/src/guides/costing.ts` — theo mã web + API, ghi rõ việc người dùng phải tự làm (huỷ và tính lại khi sửa chứng từ, thứ tự tính giá xuất kho / giá thành). Tổng 251 / 363. Phát hiện khi soạn ghi ở TODO_AI.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — Sửa: % đã giao ở Chi phí, giá thành theo đơn hàng tính trùng
- `/reports/order-costing` cộng cả phiếu giao lẫn hoá đơn lập từ phiếu giao đó (giao đủ hiện 200%), không theo Đến ngày. Nay bỏ dòng hoá đơn có `delivery_line_id`, chỉ tính chứng từ ghi sổ đến ngày xem (`OrderCostingEndpoints.cs`).
- Kiểm: live t183 (thêm bước, 51 OK), t176 47 OK.

## 2026-12-15 — Claude — Gia công ngoài: ghi serial, hạn dùng, vị trí
- Trước đây màn không có chỗ chọn serial NVL / hạn dùng → mặt hàng loại này không giao, nhận, quyết toán (ghi sổ) được. `SubcontractScreen.tsx`: nút Serial (giao, nhận lại, NVL tiêu hao, từng cách xử lý khi quyết toán), hạn dùng + vị trí thành phẩm, vị trí lấy / để NVL.
- `SubcontractEndpoints.cs`: `ToBinId` ở dòng giao / nhận lại, `Serials` + `ToBinId` ở dòng quyết toán.
- Kiểm: live t208 (thêm phần serial / hạn dùng / vị trí, 171 OK), UI erp-208, **erp-287** TẤT CẢ OK; tsc, guides-check OK.

## 2026-12-15 — Claude — ERP-GUIDES: hướng dẫn chuẩn phân hệ Thuế (21 màn)
- `web/src/guides/tax.ts` — theo mã web + API, gồm giới hạn hiện có (chỉ tiêu chưa tính, khoản phải tự kiểm). Tổng 232 / 363. Phát hiện khi soạn ghi ở TODO_AI.
- Kiểm: `node tests/guides-check.mjs` OK; tsc OK.

## 2026-12-15 — Claude — Sửa: nộp thuế GTGT làm tờ khai, đối chiếu báo lệch TK 3331
- `FinancialEndpoints.VatPaidAsync`: dòng Nợ 33311 / Có 11x không thuế suất, giá trị, hoá đơn = nộp thuế (bút toán huỷ mang dấu âm) → tờ khai 01/GTGT và đối chiếu GTGT không tính là lệch; đối chiếu trả `vat_paid`, màn hiện tổng đã nộp.
- Đối chiếu theo tháng: bảng kê cũng xếp theo ngày hạch toán (trước theo ngày chứng từ).
- Khấu trừ thuế GTGT cuối kỳ: nhắc số thuế nộp thay nhà thầu nước ngoài trong tháng (chung TK 33311, không được bù trừ).
- Kiểm: live t044, t146 (thêm bước), t034, t075, t096 OK; tsc OK.

## 2026-12-15 — Claude — Kiểm kê kho: Huỷ xử lý; chặn xoá lẻ phiếu do kiểm kê lập
- Trước đây xoá được phiếu NK / XK / điều chuyển của biên bản ở màn phiếu → biên bản "Đã xử lý" mất phiếu, không lập lại được. Nay `EnsureNotPeriodEnd`, `BinEndpoints` chặn (409), bỏ bằng `POST /stocktakes/{id}/undo` (một giao dịch; kiểm khoá kỳ, tồn âm, lô, vị trí; nhật ký "undo").
- Xử lý chênh lệch: mặt hàng theo serial thừa / thiếu, theo hạn dùng thừa → báo lập phiếu tay (trước đây ghi sổ thiếu serial → tồn lệch danh sách serial).
- Kiểm: live t031, t192 (thêm bước), t032, t195, t216 OK; UI **erp-286** TẤT CẢ OK; tsc OK.

## 2026-12-15 — Claude — Sửa: đề xuất thanh toán không báo khoản ứng trước, cho trả quá số còn nợ
- `/ap/due-invoices`: advances lấy p.Advance (chỉ > 0 khi không còn hoá đơn nợ) nên cảnh báo không bao giờ hiện → nay là số đã tạm trừ chưa đối trừ đích danh (AutoPaid).
- `/ap/pay-batch`: chặn trả quá Còn nợ sau khi trừ ứng trước (trước đây chỉ so số chưa đối trừ đích danh → trả trùng được).
- Kiểm: live t028 (thêm 2 bước), t201 OK; UI erp-286.

## 2026-12-15 — Claude — Sửa: hoá đơn bán lùi ngày tự chặn vì "nợ quá hạn"
- Kiểm hạn mức (`CreditEndpoints.StateAsync`) lấy nợ quá hạn từ tuổi nợ gồm cả hoá đơn đang ghi sổ → hoá đơn có hạn đã qua tự chặn chính nó. `DebtEndpoints.AgingAsync` thêm `excludeVoucherId`.
- Kiểm: live t024 (thêm 2 bước), t047 OK.

## 2026-12-15 — Claude — Hướng dẫn chuẩn theo màn hình: Tồn kho, Phải thu, Phải trả (240 tiếp)
- `web/src/guides/inventory.ts` (31), `ar.ts` (17), `ap.ts` (13) — theo mã web + API; ghi đúng hành vi mới của biên bản đối chiếu, trích lập dự phòng, hạn mức nợ. Tổng 211 / 363.
- Các điểm lệch phát hiện khi soạn ghi TODO_AI (ERP-GUIDES). Kiểm: guides-check OK, tsc OK.

## 2026-12-15 — Claude — Sửa: sửa phiếu thu khách trả trước làm mất hạn giao hàng
- `VoucherEditor` chỉ gửi due_date khi phiếu có ô hạn; phiếu Có 131 không có ô → lưu lại gửi null, xoá hạn đã đặt ở Tuổi nợ phải thu (Đặt hạn). Nay giữ nguyên giá trị đã lưu.
- Kiểm: tsc OK; UI **erp-285** OK (giả lập lệnh lưu); live t122 OK.

## 2026-12-15 — Claude — Sửa: biên bản đối chiếu công nợ, trích lập dự phòng ghi / gửi khác số đang thấy
- `ConfirmationScreen` (ar / ap): in, gửi email dùng ô lọc vừa gõ chứ không phải lần Xem đang hiện; đối tượng đã tick giữ nguyên khi xem lại; "Chọn tất cả" lấy cả dòng bị ẩn do lọc cột → có thể gửi thư cho người không còn trên lưới. Nay theo lần Xem đang hiện, xem lại thì bỏ chọn người không còn, chọn tất cả theo lọc; hộp xác nhận ghi TK, kỳ.
- API: TK trống (thành tiền tố "%", cộng mọi tài khoản của đối tượng) hoặc kỳ ngược → 400 ở in hàng loạt, gửi, in lẻ (`EnsureConfirmRange`).
- `ProvisionScreen`: đổi Đến ngày chưa bấm Tính thì máy chủ tính theo ngày mới, khác số đã xác nhận → ghi theo ngày của lần Tính đang hiện.
- Kiểm: tsc OK; live t027 (thêm 2 bước) OK; UI **erp-284**, **erp-285** TẤT CẢ OK. Phát hiện khi soạn hướng dẫn Phải thu / Phải trả.

## 2026-12-15 — Claude — Sửa: kiểm trùng hoá đơn phân biệt hoa thường ở ký hiệu
- Nhập hoá đơn mua XML, nhập chi phí mua hàng Excel, nhập hoá đơn Excel, hoá đơn trên dòng thuế của phiếu (VoucherService.EnsureLineInvoicesUnique) so ký hiệu hoá đơn đúng từng chữ → gõ "c26tab" thay "C26TAB" hoặc thừa khoảng trắng là hạch toán trùng được. Nay so `upper(trim(...))` như Nhận hoá đơn / Hoá đơn đầu vào.
- Kiểm: live t056 (thêm bước), t062, t085, t100 (đổi ký hiệu dòng trùng sang chữ thường) OK — chạy trên bản API riêng cổng 5191.

## 2026-12-15 — Claude — Hướng dẫn chuẩn theo màn hình: phân hệ Mua hàng (240 tiếp)
- `web/src/guides/purchase.ts`: 27 màn (sơ đồ, đề nghị mua, báo giá NCC, hợp đồng, đơn mua, hoá đơn mua, chi phí mua, giảm giá, trả lại, hoá đơn đầu vào, nhập XML / Excel / chi phí, nhận hoá đơn, danh mục, bảng giá mua, chiết khấu theo doanh số, gợi ý đặt hàng, MRP, báo cáo…) — theo mã web + API. Độ phủ purchase 25/25, invoice 11/14; tổng 150 / 363.
- Đã sửa riêng khi soạn: gợi ý đặt hàng, nhập XML TK chi phí, nút Trả tiền ở giảm giá (hướng dẫn ghi theo hành vi mới). Các điểm còn lại ghi TODO_AI (ERP-GUIDES).
- Kiểm: guides-check OK, tsc OK, UI erp-283 (hướng dẫn hiện ở Giảm giá hàng mua).

## 2026-12-15 — Claude — Sửa: Giảm giá hàng mua hiện nút Trả tiền / Lập phiếu chi
- `TradeScreen` (CP chỉ giá — purchase/allowances) hiện Trả tiền, Lập phiếu chi tiền mặt, Lập giấy báo nợ → lập phiếu chi Nợ 331 bằng số giảm giá, ngược chiều nghiệp vụ (giảm giá làm giảm phải trả). Ẩn ở màn giảm giá; Chi phí mua hàng giữ nguyên.
- Kiểm: tsc OK; UI **erp-283** TẤT CẢ OK (kèm kiểm hướng dẫn Mua hàng hiện ở nút "?"). Phát hiện khi soạn hướng dẫn Mua hàng.

## 2026-12-15 — Claude — Sửa: nhập hoá đơn mua XML ghi 6427 cho dịch vụ đã có trong danh mục
- `PurchaseXmlScreen` gửi expense_account '6427' (giá trị mặc định của ô) cho mọi dòng, kể cả dòng đã ghép mặt hàng có sẵn (ô TK chi phí ẩn) → máy chủ hạch toán 6427 thay TK chi phí khai ở mặt hàng dịch vụ. Nay chỉ gửi TK khi tạo mặt hàng mới; mặt hàng có sẵn → null, máy chủ dùng TK chi phí của mặt hàng (Trade.cs: Pick(input.Account) ?? item.ExpenseAcc).
- Kiểm: tsc OK; đối chiếu mã máy chủ (API giữ nguyên — vẫn nhận TK chỉ định rõ). Chưa có kịch bản UI nhập XML tự động. Phát hiện khi soạn hướng dẫn Mua hàng.

## 2026-12-15 — Claude — Sửa: gợi ý đặt hàng theo tồn kho trừ cả chứng từ nháp và trừ hai lần phiếu giao
- `/purchase/reorder`: số còn phải giao (đơn bán) / còn phải nhận (đơn mua) cộng mọi dòng chứng từ gắn dòng đơn — gồm chứng từ nháp (chưa xuất / nhập kho) và cả dòng hoá đơn lập từ phiếu giao (trừ hai lần). Nay chỉ chứng từ đã ghi sổ, bỏ dòng có delivery_line_id — như MRP / khả năng đáp ứng.
- Kiểm: live t030 (thêm bước: hoá đơn bán nháp theo đơn không làm giảm đặt bán / gợi ý) OK. Phát hiện khi soạn hướng dẫn Mua hàng.

## 2026-12-15 — Claude — Hướng dẫn chuẩn theo màn hình: phân hệ Bán hàng (240 tiếp)
- `web/src/guides/sales.ts`: 41 màn mã `sales/` (báo giá, hợp đồng, đơn bán, phiếu giao, hoá đơn, trả lại / giảm giá, bảng giá, khuyến mại, hoa hồng, chiết khấu theo doanh số, bảo trì, serial, báo cáo, hoá đơn điện tử…) — viết theo mã web + API. Độ phủ: sales 32/32, invoice 9/14; tổng 123 / 363.
- Đã sửa riêng khi soạn: ghi sổ HĐ từ lưới kiểm hạn mức, tình hình thực hiện đơn, doanh số khuyến mại ngoại tệ, tính giá bán chỉ ghi bảng giá VND (hướng dẫn ghi đúng hành vi mới). Các điểm còn lại ghi TODO_AI (ERP-GUIDES).
- Kiểm: guides-check OK, tsc OK.

## 2026-12-15 — Claude — Sửa: ghi sổ hoá đơn bán từ lưới bỏ qua kiểm hạn mức nợ
- `POST /trade-vouchers/{id}/post` (nút Ghi sổ trên lưới) gọi `TradeService.SetPostedAsync` không kiểm hạn mức → lưu nháp rồi ghi sổ từ lưới là lọt chế độ chặn. Thêm tham số `creditCheck` cho `SetPostedAsync` (gọi sau RebuildAsync, trong cùng giao dịch); lưới gọi `CreditEndpoints.EnforceInvoiceAsync` không duyệt vượt (muốn duyệt vượt mở chứng từ). Đường lưu-tự-gửi-duyệt rồi tự duyệt + ghi sổ cũng truyền kiểm hạn mức.
- Ghi sổ tự động sau khi người duyệt duyệt (ApprovalEndpoints.AutoPostAsync) vẫn chưa kiểm — ghi TODO_AI.
- Kiểm: live t024 (thêm bước: nháp vượt hạn mức → ghi sổ từ lưới 409, vẫn nháp), t047, t053, t183 OK. Phát hiện khi soạn hướng dẫn Bán hàng.

## 2026-12-15 — Claude — Sửa: tình hình thực hiện đơn bán tính trùng phiếu giao; tính giá bán ghi giá VND vào bảng giá ngoại tệ
- `/reports/order-progress`: số đã lập hoá đơn cộng cả dòng phiếu giao hàng (hoá đơn lập từ phiếu giao cũng mang dòng đơn) → đã lập HĐ gấp đôi, còn lại bị trừ quá. Thêm `not v.is_delivery` (như TradeEndpoints "invoiced"). t183 thêm kiểm: đơn 40 giao qua phiếu giao rồi lập 2 hoá đơn → đã lập HĐ 40 / 800.000.
- Tính giá bán → bảng giá: chặn bảng giá không phải VND (giá tính ở màn là VND).
- Kiểm: live t183 (thêm bước), t029, t030, t163 OK. Phát hiện khi soạn hướng dẫn.

## 2026-12-15 — Claude — Sửa: doanh số theo chương trình khuyến mại cộng lẫn nguyên tệ với VND
- `/reports/promotion-sales` cộng `trade_lines.amount` / `discount_amount` (lưu theo nguyên tệ) → hoá đơn ngoại tệ áp khuyến mại làm sai cột Tiền hàng được KM / Chiết khấu đã giảm. Quy đổi `round(x * vouchers.exchange_rate)`.
- Kiểm: live t126 OK (hoá đơn VND, tỷ giá 1 — số không đổi). Chưa có kịch bản hoá đơn ngoại tệ áp khuyến mại. Phát hiện khi soạn hướng dẫn.

## 2026-12-15 — Claude — Hướng dẫn chuẩn theo màn hình: phân hệ Tổng hợp (240 tiếp)
- `web/src/guides/gl.ts`: **48 / 48 màn** (chứng từ, sổ, báo cáo, danh mục, cuối kỳ, BCTC B01–B09, hợp nhất, khoá sổ) — viết theo mã màn web + API (bút toán cuối kỳ LN / KH / PB / DT / LV / CT / TG / KT / KC, kiểm tra trước khoá sổ…). Tổng 82 / 363.
- Quy tắc người dùng (15/12): màn mới phải có hướng dẫn, màn thay đổi phải cập nhật hướng dẫn — ghi vào CLAUDE.md.
- Đã sửa riêng khi soạn: số dư đầu kỳ ngoại tệ (erp-282), báo cáo chi phí theo khoản mục phí không trừ KC. Các điểm lệch nhỏ khác ghi TODO_AI (ERP-GUIDES).
- Kiểm: guides-check OK.

## 2026-12-15 — Claude — Sửa: báo cáo chi phí theo khoản mục phí cộng cả bút toán kết chuyển cuối kỳ
- `/reports/expense-items` cộng Nợ − Có TK 6, 8 gồm cả chứng từ kết chuyển (KC) → sau khi kết chuyển, dòng "Chưa gắn khoản mục phí" âm, tổng về gần 0. Thêm `voucher_type <> 'KC'` như các báo cáo cùng loại (lãi lỗ bộ phận, theo vụ việc, so sánh ngân sách, chi phí phân tích).
- Kiểm: API trả đúng tổng = SQL không gồm KC trên đơn vị 1 (có KC tháng 12); live t131 OK. Phát hiện khi soạn hướng dẫn.

## 2026-12-15 — Claude — Sửa: số dư đầu kỳ ngoại tệ / vàng bị mất nguyên tệ khi sửa trên màn
- `OpeningBalanceScreen` luôn gửi currency VND, nguyên tệ 0 → máy chủ ghi đè (upsert) loại tiền + nguyên tệ: sửa một dòng số dư ngoại tệ nhập từ Excel làm mất nguyên tệ; không nhập được 1113 / 1123.
- Thêm ô Loại tiền + Nguyên tệ (vàng: Khối lượng), bắt buộc khi khác VND; mở sửa giữ giá trị đã lưu; lưới thêm cột Loại tiền, Nguyên tệ / khối lượng.
- Kiểm: tsc OK; UI **erp-282** TẤT CẢ OK (thiếu nguyên tệ báo lỗi; lưu 1122 USD; sửa số VND giữ nguyên tệ; tự xoá dòng thử). Phát hiện khi soạn hướng dẫn.

## 2026-12-15 — Claude — Hướng dẫn chuẩn theo màn hình (nút "?") — hạ tầng + phân hệ Tiền (240)
- Người dùng: mỗi màn có nút "?" nhưng "Hướng dẫn (chưa có)" — muốn nội dung mô tả chức năng chi tiết, hướng người dùng.
- `web/src/guides/`: hướng dẫn chuẩn đóng gói cùng phần mềm, mỗi tiền tố mã màn một tệp (`cash.ts`…), tải khi cần (`import.meta.glob`); `builtinGuide(key)`.
- `ScreenHelp`: nút sáng khi có bản chuẩn hoặc bản riêng; bản riêng (bảng screen_guides, quản trị soạn) thay bản chuẩn — "Soạn bản riêng" điền sẵn bản chuẩn, "Dùng lại hướng dẫn chuẩn" xoá bản riêng; ghi rõ "Hướng dẫn chuẩn của phần mềm" / "Hướng dẫn riêng của đơn vị". `GuideText` thêm "1. " bước đánh số, "! " ô lưu ý, "[[mã màn]]" liên kết mở màn (tên lấy từ registry qua Shell). CSS `.guide-text`.
- `docs/HUONG_DAN_MAN_HINH.md`: cú pháp, khung nội dung (làm gì / trước khi bắt đầu / các bước / ô chính / phần mềm tự kiểm tra / lưu ý / liên quan), nguyên tắc (chỉ mô tả điều có trong mã).
- `tests/guides-check.mjs`: mã màn có thật, liên kết trỏ màn có thật, đủ mục, không "${", độ phủ theo phân hệ.
- Nội dung: phân hệ **Tiền 34 / 34 màn** (viết theo mã màn web + API: kiểm tra, hạch toán, mẫu chứng từ). Tổng 34 / 363.
- Phát hiện khi soạn (chưa sửa, ghi TODO_AI): ô lãi suất khế ước hiện làm tròn (8,5 → 9); gợi ý ô số / ngày / tích ở danh mục không hiện; giấy báo có / nợ chọn lại TK VND không trả loại tiền về VND (máy chủ không kiểm loại tiền khớp TK ngoại tệ); Lệnh chi liệt kê + chọn sẵn giấy báo nợ nháp; Phiếu chi tạm ứng điền sẵn 141 (lỗi nếu 141 có TK con); bảng kê số dư tiền theo ngày nhấp đúp luôn mở sổ quỹ 111; màn lịch thu nợ cho vay còn chữ "trả nợ"; Báo cáo tiền vay mở sổ chi tiết không lọc khế ước. Đã sửa riêng: mã màn mẫu lọc sổ nhật ký thu / chi (commit trước, migration 238).
- Kiểm: guides-check OK; tsc OK; UI **erp-281** TẤT CẢ OK (nút sáng, hiện bước / lưu ý, bản riêng thay bản chuẩn rồi dùng lại bản chuẩn, liên kết mở màn); đã xem ảnh.

## 2026-12-15 — Claude — Sửa: mẫu lọc của Sổ nhật ký thu / chi tiền lưu sai mã màn
- `CashJournalScreen` truyền `ReportFrame screenKey` = cash/journal-receipt / cash/journal-payment (thiếu "s", khác mã màn) → mẫu lọc đã lưu mở từ Trung tâm báo cáo chuyển tới màn không tồn tại. Sửa thành mã màn đúng.
- Migration **238** đổi `saved_filters.screen_key` cũ sang mã đúng.
- Kiểm: tsc OK; API chạy migration 238 OK. (Phát hiện khi soạn hướng dẫn theo màn hình.)

## 2026-12-15 — Claude — Chống quét dữ liệu nâng cao: ngưỡng riêng theo vai trò, bản ghi mồi (239)
- Migration **237** (`scrape_role_limits` — một dòng mỗi vai trò, cột null = theo mức chung, 0 = không giới hạn, xoá theo vai trò; `scrape_honeytokens` — đơn vị, loại partner / item / lead, mã bản ghi, ghi chú, duy nhất (loại, mã); `scrape_guard_settings.honey_end_session` mặc định tắt; `scrape_events.kind` thêm `honeytoken`).
- `ScrapeRules.HoneyRefs` (đoạn số sau tiền tố đường dẫn /api/partners/, /api/crm/customers/, /api/pdp/subjects/partner/, /api/items/, /api/atp/items/, /api/routings/, /api/cycle-count/abc/, /api/crm/leads/; tham số partnerId / partner_id / partnerIds / itemId / item_id / itemIds / item / leadId / lead_id — không phân biệt hoa thường, nhiều mã cách dấu phẩy; danh sách thường không tính), `ValidateRoleLimit` (≥ 60 lượt, ≤ giới hạn IP và không được 0 khi đang có giới hạn IP; ≥ 100 dòng; ≥ 10 tệp).
- `ScrapeGuard.LimitsAsync` (vai trò của tài khoản giữ 60 giây, lưu cấu hình / ngưỡng thì đọc lại) dùng cho giới hạn tốc độ và hạn mức xuất; `HoneyHit`. Middleware: bản ghi mồi kiểm **trước dải IP miễn và giới hạn tốc độ**, mọi phương thức, mọi tài khoản đã đăng nhập (cả quản trị); một sự kiện mỗi tài khoản + bản ghi trong 10 phút (đơn vị = đơn vị của bản ghi, đường dẫn gồm tham số); bật `honey_end_session` → thu hồi phiên lý do scrape, 401 session_ended. Phản hồi không đổi (không lộ là mồi).
- API quản trị: GET / PUT `/admin/login-security/scrape-guard/role-limits[/{roleId}]` (để trống cả ba = bỏ ngưỡng riêng), GET / POST / DELETE `/scrape-guard/honeytokens` (tra mã trong đơn vị, trùng → 409; danh sách có nhãn mã — tên, "có phát sinh", số lượt bị mở, lần cuối); kiểm toán entity scrape_guard.
- Web (`ScrapeGuardScreens.tsx`): ô "Mở bản ghi mồi thì kết thúc phiên ngay", thẻ "Ngưỡng riêng theo vai trò" (gợi ý mức chung), thẻ "Bản ghi mồi" (đơn vị, loại, mã, ghi chú; nhãn có phát sinh / số lượt mở; bỏ có xác nhận).
- Kiểm: 1598 unit (thêm Honeytoken_refs_from_path_and_query, Role_limit_validation); live **t280** TẤT CẢ OK (đơn vị T280, vai trò T280R / T280S, giả IP); UI **erp-280** TẤT CẢ OK (đã xem ảnh); hồi quy t277 (sửa kỳ vọng danh sách loại sự kiện thêm honeytoken), t278, t225, t237, t240, t098, erp-278 đều OK; tsc OK.

## 2026-12-15 — Claude — CRM đợt 3 (6): trợ lý AI gắn người liên hệ theo tên, đề xuất chuyển khách tiềm năng thành khách hàng / cơ hội (238)
- Migration **236** (`ai_actions.kind` thêm `crm_lead_convert`, target = khách tiềm năng).
- `CrmRules.MatchContacts` (so không dấu, bỏ danh xưng anh / chị / ông / bà / Mr / Ms…, trùng nguyên họ tên trước, không thì đủ mọi chữ nguyên từ); `contact_name` cho `propose_crm_activity` (cần khách hoặc cơ hội có khách — lấy khách của cơ hội; không đi với khách tiềm năng) và `propose_crm_case` (cần partner_code). Chỉ người liên hệ đang dùng; không thấy → báo số người liên hệ, không gửi tên cho AI; trùng nhiều → liệt kê người khớp để hỏi lại. Thẻ đề xuất có dòng "Người liên hệ".
- `CrmLeadEndpoints.ConvertInTxAsync(conn, tx, CrmActor, …)` tách từ màn hình (trả `ConvertResult`); công cụ `propose_crm_lead_convert` (lead_code, partner_code tuỳ chọn, create_contact mặc định true, create_opportunity + tên / giá trị / ngày chốt chỉ khi tạo cơ hội) — chạy thử cùng đường chuyển rồi huỷ (MST đã có ở khách khác → bắt dùng khách đó, MST trong lỗi vẫn bị che), báo khách hàng / người liên hệ có thể trùng điện thoại / email / MST; duyệt so dấu updated_at của lead (sửa sau đề xuất → 409); kết quả = khách (mã khách / mã cơ hội).
- Web: thẻ / nút / hộp xác nhận "Duyệt — chuyển thành khách hàng", sau duyệt mở Hồ sơ khách hàng 360°; nhãn công cụ, chân màn trợ lý.
- fake_ai.py thêm `propose_crm_lead_convert`.
- Kiểm: 1596 unit (thêm Contact_name_matching, Parse_crm_contact_and_lead_convert); live **t279** TẤT CẢ OK; UI **erp-279** TẤT CẢ OK (đã xem ảnh thẻ, Hồ sơ 360°); hồi quy t265–t276 đều OK (t273 cần API chạy với App__PublicBaseUrl + CrmCampaign__Enabled=false như tài liệu).

## 2026-12-15 — Claude — Chống quét dữ liệu: hạn mức số tệp + dấu người xuất cho mọi điểm xuất Excel / PDF riêng (237)
- Migration **235** (`scrape_guard_settings.export_files_per_day` 0 = không giới hạn, `stamp_forms` mặc định tắt).
- `ScrapeGuard.ConsumeExportAsync` / `PrecheckExportAsync`: thêm hạn mức số tệp / ngày (upsert có điều kiện cả dòng lẫn tệp — nguyên tử), sự kiện `export_quota` + thông báo riêng (`ScrapeRules.ExportFilesMessage`); kiểm nhập tối thiểu 10 tệp.
- `Infrastructure/ExportStamp.cs`: `XlsxRows` (đếm `<row>` mọi trang tính), `XlsxStamp` (đọc / ghi luồng XML từng trang tính: gộp vào chân trang sẵn có — giữ phần giữa / phải, thêm vào phần trái, cả chân trang chẵn / trang đầu; chưa có thì chèn headerFooter trước rowBreaks / drawing / tableParts…; giữ tiền tố namespace), `SetLeft` (phân tích mã &L/&C/&R, && là ký tự &), `PdfStamp` (chữ xám nhỏ góc dưới trái mọi trang).
- `Features/ExportGuard.cs`: `ExportKind` Data / Form / Document, `.DataExport(kind)`, `ExportGuardMiddleware` sau UseAuthorization (chỉ endpoint gắn nhãn + đã đăng nhập; phản hồi 200 Excel / PDF → trừ hạn mức, vượt → 429 JSON bỏ Content-Disposition; ghi dấu lỗi → trả tệp gốc + cảnh báo log).
- Gắn nhãn: Data — bảng kê trừ lương hoàn ứng, sổ công trình, sao lưu Excel đơn vị, bảng kê chiết khấu thương mại; Form — BCTC Excel / PDF, thuyết minh BCTC Excel / PDF, bảng kê hoá đơn sai sót / thông báo sai sót / bảng tổng hợp HĐĐT (Excel), biên bản đối chiếu nội bộ, tờ khai giao dịch liên kết, quyết toán TNDN, tờ khai nhà thầu PDF, bảng kê mua vào không hoá đơn PDF; Document — in chứng từ hàng loạt, thư xác nhận công nợ hàng loạt. Không gắn: HĐĐT, XML, mẫu nhập liệu, đính kèm, in một chứng từ, xuất dữ liệu cá nhân.
- Web: Xuất dữ liệu thêm "Số tệp tối đa mỗi ngày" và "Ghi dấu cả lên biểu mẫu / báo cáo" (khoá khi tắt dấu người xuất), ghi chú CSV / chứng từ không ghi dấu.
- Kiểm: 1594 unit (thêm ExportStampTests 6: tách mã chân trang, đếm dòng, chèn trước tableParts + gộp chân trang có sẵn + mở lại bằng thư viện Excel, PDF nhiều trang, kiểm nhập / thông báo số tệp); live **t278** TẤT CẢ OK (chạy 2 lần liền + clean sạch); UI **erp-278** TẤT CẢ OK; hồi quy (đều OK): t025, t027 (cần smtp_sink cổng 2526, thư mục smtp22 phải có sẵn), t028, t039 (sao lưu Excel), t042, t086, t143, t146, t180 (thuyết minh PDF / Excel), t204, t213, t214, t215, t222, t239, t277.
- CSDL dev: các kịch bản hồi quy dùng admin nên điểm xuất riêng nay cộng vào `export_usage` của admin — đã xoá dòng hôm nay sau khi thử.

## 2026-12-15 — Claude — Chống quét dữ liệu: giới hạn tốc độ, đọc bất thường, chặn bot AI, hạn mức xuất (236)
- Migration **234** (`scrape_guard_settings` một dòng — mặc định bật, 1200 lượt / phút / tài khoản, 3000 / IP, cửa sổ 10 phút: đọc 3000, mở từng bản ghi 600, email bật, kết thúc phiên tắt, chặn bot + 25 mẫu User-Agent bot AI, dải IP miễn, xuất 0 = không giới hạn, dấu người xuất bật; `scrape_events`; `export_usage` (tài khoản, ngày VN); `login_sessions.revoked_reason` thêm 'scrape').
- `Domain/ScrapeGuard.cs`: `ScrapeSettings`, `ScrapeRules` (kiểm nhập — tối thiểu 60 / 120 lượt, IP ≥ tài khoản, ngưỡng tối thiểu; làm sạch / bỏ trùng mẫu bot; `BotMatch`; `IsDetailPath` = đoạn đường dẫn toàn số ≤ 12 ký tự; `/api/ping` không tính; dấu người xuất; thông báo vượt hạn mức), `SlidingCounter` (cửa sổ trượt theo ô thời gian, an toàn đa luồng).
- `Features/ScrapeGuardEndpoints.cs`: `ScrapeGuard` (cấu hình giữ 15 giây, bộ đếm trong bộ nhớ, không ghi sự kiện lặp, dọn bộ đếm nghỉ 1 giờ, ghi sự kiện, hạn mức xuất nguyên tử bằng upsert có điều kiện, email tổng hợp — người nhận như Nhật ký lỗi hệ thống; chưa cấu hình thư thì giữ sự kiện chờ báo), `ScrapeGuardMiddleware` (sau UseAuthentication: X-Robots-Tag; bot → 403; dải miễn; IP / tài khoản quá tốc độ → 429 + Retry-After; GET vượt ngưỡng → sự kiện, tuỳ chọn kết thúc phiên → 401 session_ended), API quản trị `/admin/login-security/scrape-guard` (GET / PUT / reset / events / exports, sys.admin, kiểm toán). Khẩn cấp `ScrapeGuard:Disabled`.
- Tác vụ nền **scrape-alerts** (1 phút) → t237 JOBS + erp-237 = 21.
- Xuất: `/export/xlsx|pdf`, báo cáo phân tích xuất ngay / nền (kể cả CSV, PDF nhiều tệp), báo cáo tự thiết kế — tính hạn mức (vượt → 429, không trả tệp; xuất nền kiểm trước khi vào hàng chờ và khi xong), dấu "Xuất bởi … lúc …" ở chân trang Excel (headerFooter) / PDF. `LoginRules` thêm lý do 'scrape'.
- Web: thẻ "Chống quét dữ liệu" ở Hệ thống › Phiên đăng nhập (`ScrapeGuardScreens.tsx`): cấu hình, thống kê 24 giờ, nhật ký sự kiện (lọc loại), đã xuất hôm nay; `public/robots.txt`, meta robots noindex. deploy: nginx (map bot AI → 403, limit_req 50 r/s burst 200, X-Robots-Tag), README, erp.env.example.
- t098: sửa bài cũ — bước kiểm phản hồi đăng nhập không nén đăng nhập lại admin nên phiên cũ bị kết thúc (chính sách một phiên từ 181) → dùng token mới.
- Kiểm: 1588 unit (thêm ScrapeGuardTests 6); live **t277** (đơn vị T277, giả IP bằng X-Forwarded-For, smtp_sink 2577, tạm dừng tác vụ scrape-alerts trong lúc thử) TẤT CẢ OK; UI **erp-277** TẤT CẢ OK; hồi quy t041, t098, t225, t226, t228, t232, t233, t234, t236, t237 + erp-237, t239, t240, t257, t258 OK (t120 cần API chạy kèm Ocr__Tesseract như ghi chú cũ — không liên quan); clean về mốc.
- CSDL dev: `scrape_guard_settings.exempt_ranges` = 127.0.0.1, ::1 (kịch bản kiểm thử gọi API liên tục từ máy này).
- Sự cố khi thử: lỡ chạy lại t098 song song với bộ hồi quy nền → đẩy phiên admin của t236, t237 thấy số dòng lệch khi so bản sao lưu; chạy lại tuần tự đều OK, dữ liệu T098 thừa đã dọn.

## 2026-12-15 — Claude — CRM đợt 3 (5): trợ lý AI đề xuất chuyển giai đoạn cơ hội, cập nhật phiếu yêu cầu, tạo khách tiềm năng (235)
- Migration **233** (`ai_actions.kind` thêm `crm_opp_stage`, `crm_case_update`, `crm_lead_create`).
- Tách hàm dùng chung nhận `CrmActor`: `CrmEndpoints.SetStageAsync` (chuyển giai đoạn — thua bắt buộc lý do, giai đoạn phải đang dùng trong quy trình của cơ hội), `CrmCaseEndpoints.StatusInTxAsync` / `CommentInTxAsync`, `CrmLeadEndpoints.SaveInTxAsync` (+ `DuplicatesAsync` nhận giao dịch). Màn hình gọi đúng các hàm này nên hành vi không đổi.
- `AiAgentRules`: `ParseCrmStage` (lost bắt buộc lost_reason, lost_reason chỉ đi với lost), `ParseCrmCaseUpdate` (message và / hoặc status theo `CaseRules.Statuses`; status_note chỉ đi với status; internal chỉ đi với message), `ParseCrmLead` (cần tên người hoặc công ty; tên đã che → yêu cầu nhập trên màn hình; giá trị dự kiến nguyên không âm).
- `AssistantAgent`: công cụ `propose_crm_opportunity_stage` (mã giai đoạn sai → trả danh sách mã hợp lệ của quy trình; trùng giai đoạn hiện tại → từ chối), `propose_crm_case_update` (mô tả công cụ nói rõ phần mềm chỉ ghi vào phiếu, không gửi cho khách), `propose_crm_lead` (thẻ báo "Có thể trùng" theo điện thoại / email / MST). Đề xuất sửa lưu target_id + target_stamp (cơ hội: updated_at; phiếu: trao đổi mới nhất) — có thay đổi trên màn hình trong lúc chờ → duyệt trả 409, không ghi đè.
- Web: thẻ / nút duyệt / thông báo cho 3 thao tác (Đã chuyển / Đã cập nhật / Đã tạo; mã cơ hội → Cơ hội bán hàng, mã phiếu mở thẳng phiếu, mã lead → Khách tiềm năng); chân màn trợ lý nêu đúng phạm vi đề xuất (trước đây đơn vị chỉ bật thao tác CRM hiện "lập chứng từ nháp ()" và việc chăm sóc bị tính là "thêm danh mục").
- Kiểm: 1582 unit (thêm Parse_crm_stage_case_update_lead); live **t276** (đơn vị T276, fake_ai cổng 9568; MST bị che mặc định → kịch bản tạm tắt `ai_privacy.mask_tax_code` để thử báo trùng MST rồi bật lại, cả trong finally) TẤT CẢ OK; UI **erp-276** TẤT CẢ OK; hồi quy t275, t259, t265, t266, t268, t269, t270, t271, t274 và UI erp-259, erp-260 OK; clean về mốc.

## 2026-12-15 — Claude — CRM đợt 3 (4): trợ lý AI đề xuất việc chăm sóc / phiếu yêu cầu chờ duyệt (234)
- Migration **232** (`ai_actions.kind` thêm `crm_activity_create`, `crm_case_create`).
- `AiAgentRules`: 2 loại thao tác mới (quyền crm.edit, không theo loại chứng từ / số tiền), `ParseCrmActivity` (activity_type, subject, due_date + due_time giờ VN — chỉ ngày thì 09:00 như màn lập lịch hàng loạt; partner / opportunity / lead code; assignee_username; lead không đi cùng khách / cơ hội), `ParseCrmCase` (priority / channel / category theo `CaseRules`, khách theo mã hoặc requester_name; tên khách đã che [ĐT:…] → yêu cầu partner_code; SĐT / email đã che → từ chối).
- `CrmActor` (đơn vị, người dùng, crm.all) + overload `CrmScope.Ensure*Async` không cần HttpContext; tách `CrmEndpoints.SaveActivityAsync(conn, tx, actor, …)` và `CrmCaseEndpoints.SaveInTxAsync` — màn hình và trợ lý dùng chung đường lưu.
- `AssistantAgent`: công cụ `propose_crm_activity`, `propose_crm_case` — đối chiếu mã, chạy thử trong giao dịch rồi huỷ (phạm vi CRM theo quyền người hỏi — `AgentCall.Can`), thẻ đề xuất dạng bảng trường (hạn SLA theo chính sách hiện tại); duyệt tạo bằng `CrmActor.Of(ctx)` (kiểm lại phạm vi / người được giao bằng quyền người duyệt), liên kết chứng từ của phiếu qua `DataScopeGuard`. Quản trị: cột `crm_edit` trong vai trò.
- Web: thẻ đề xuất CRM (Duyệt — tạo việc / tạo phiếu; xong thì mã phiếu mở thẳng phiếu ở màn Phiếu yêu cầu qua `drillTo('crm/cases', {case_id})`, việc → Lịch chăm sóc); Quản trị AI: vai trò "chỉ CRM", cảnh báo thiếu quyền chỉ khi không có quyền lập chứng từ / danh mục / CRM (trước đây vai trò chỉ có cat.edit bị cảnh báo sai); nhãn công cụ CRM trên màn trợ lý.
- Kiểm: 1581 unit (thêm Parse_crm_activity_and_case); live **t275** (đơn vị T275, fake_ai cổng 9567: mặc định tắt, chỉ gửi công cụ được bật, vai trò không crm.edit không có công cụ, chạy thử không để lại gì, hạn 14:30 / 09:00 giờ VN, phạm vi nhân viên / giám đốc, mất crm.all sau đề xuất → duyệt bị chặn, SLA theo chính sách sửa, khách lẻ + đơn hàng, tên / SĐT / email đã che bị từ chối, từ chối, tắt thao tác → chặn duyệt, tắt trợ lý → hết hạn, nhật ký) TẤT CẢ OK; UI **erp-275** TẤT CẢ OK; hồi quy t259, t260, t261, t262, t264, t265, t266, t268, t269, t270, t271, t274 OK; clean về mốc.
- Sự cố khi thử: lỡ chạy `t275.py run` hai lần liền (lần 2 dừng ở tạo đơn vị trùng mã nhưng đã ghi đè mốc audit / change_log trong state) — đã đặt lại mốc theo dòng nhật ký tạo đơn vị T275 trước khi clean; clean về mốc.

## 2026-12-14 — Claude — CRM đợt 3 (3): công cụ CRM cho trợ lý AI (233)
- Không migration. `ToolCaller` (người hỏi + hàm kiểm quyền) truyền vào `AssistantTools.RunAsync` (AsyncLocal `Caller`) từ chat / lịch hỏi / chạy thử quản trị; `CrmScope.VisibleAsync(conn, companyId, userId, all)` (không cần HttpContext).
- Tách hàm dùng chung: `CrmTargetEndpoints.ListAsync` / `ForecastAsync`, `Crm360Endpoints.BuildAsync` (màn hình và trợ lý ra cùng số liệu).
- `AssistantTools.Crm.cs`: crm_pipeline, crm_forecast, crm_targets, crm_customer_overview (mã chính xác / một phần tên — nhiều khách khớp trả danh sách để hỏi lại), crm_service_queue; quyền crm.view (`ToolPerms`); 23 công cụ. Tên công cụ theo quy ước `^[a-z_]+$`.
- `fake_ai.py`: nhánh "Đọc:" nhận thêm 5 công cụ CRM. Cập nhật số công cụ ở EInvoiceAssistantTests (23), t229 (23 quyền; trạng thái 14/22, 1/22), t230 (23; 21/22; 20/20; 21; gửi 21).
- Kiểm: 1580 unit; live **t274** (đơn vị T274, fake_ai cổng 9566: gửi công cụ theo quyền, chặn khi cố gọi, phạm vi nhân viên vs giám đốc ở 5 công cụ, 360 ẩn chứng từ, mơ hồ / không tìm thấy, tên khách đã che) TẤT CẢ OK; hồi quy t229, t230, t264 OK; clean về mốc.

## 2026-12-14 — Claude — CRM đợt 3 (2): chiến dịch email / SMS + đồng ý nhận quảng cáo (232)
- Đối chiếu quy định: NĐ 91/2020/NĐ-CP còn hiệu lực (bản VCCI; Bộ Công an đang lấy ý kiến dự thảo thay thế — chưa ban hành theo tra cứu 14/12/2026); Luật BVDLCN 91/2025/QH15 + NĐ 356/2025 hiệu lực 01/01/2026. Áp: Đ11.2 (4 cách đồng ý), Đ11.4 (kiểm được đồng ý → bắt buộc căn cứ), Đ11.7 (lưu ≥ 01 năm → bảng sự kiện), Đ13.4–13.6, 13.8, Đ15, Đ16, Đ18–20. Ngưỡng là tham số đơn vị.
- Migration **231** (`crm_marketing_settings`, `crm_consents` + `crm_consent_events`, `crm_campaigns`, `crm_campaign_recipients` có token từ chối; trigger nhật ký thay đổi). `Domain/Marketing.cs` `MarketingRules`. `CrmCampaignEndpoints` (/crm/marketing: settings — sửa sys.admin; consents + history — ghi crm.edit; campaigns CRUD / prepare / start / pause / cancel / run — crm.edit + crm.all) + trang công khai `/api/public/unsubscribe/{token}` (GET chỉ hiện nút, POST ghi + thư xác nhận). `CrmCampaignService` + tác vụ nền **crm-campaigns** (1 phút, `CrmCampaign:Enabled`) → t237 JOBS + erp-237 = 20. PDP xuất thêm crm_consents + lịch sử.
- Web `CrmMarketingScreens.tsx` (crm/campaigns).
- Kiểm: 1580 unit (MarketingTests 4); live **t273** (đơn vị T273, smtp_sink 2538 + fake_sms 2561; API chạy với `App__PublicBaseUrl=http://localhost:5190`, `CrmCampaign__Enabled=false`) TẤT CẢ OK; UI **erp-273** TẤT CẢ OK; hồi quy t265, t269, t240 (DONE, 0 BAD), t237 + erp-237 OK; clean về mốc.
- Chưa làm: chiến dịch Zalo (ZNS chỉ gửi theo mẫu được duyệt), nhận từ chối qua tin nhắn đến (nhân viên ghi tay), đối chiếu Danh sách không quảng cáo quốc gia (Đ7 — cơ quan quản lý vận hành).

## 2026-12-14 — Claude — CRM đợt 3 (1): chỉ tiêu và dự báo doanh số (231)
- Migration **230** (`crm_targets`: năm, kỳ month / quarter / year + số kỳ, scope company / salesperson / owner / team + subject_id, metric revenue / won_value, amount, ghi chú; unique theo kỳ + đối tượng + thước đo; trigger nhật ký thay đổi).
- `TargetRules` (kiểm nhập; revenue chỉ cho company / salesperson vì chứng từ gắn nhân viên bán hàng là đối tượng, không gắn người dùng; won_value cho company / owner / team; khoảng kỳ; tỷ lệ thời gian; dự báo theo tốc độ). `CrmTargetEndpoints`: GET `/crm/targets` (thực hiện, %, kế hoạch đến nay, run rate, pipeline có trọng số — null với nhân viên bán hàng, còn thiếu; phạm vi xem theo CrmScope + nhóm), `/crm/targets/subjects`, POST / PUT / DELETE (crm.edit + crm.all), GET `/crm/forecast?months=` (theo tháng, quá hạn, chưa có ngày, theo người phụ trách; CrmScope). Doanh thu = trade_lines.net_vnd HD − TL đã ghi sổ (như Phân hạng).
- Web `CrmTargetScreens.tsx` (crm/targets).
- Kiểm: 1576 unit (thêm Target_rules); live **t272** (đơn vị T272) TẤT CẢ OK; UI **erp-272** TẤT CẢ OK; clean về mốc.

## 2026-12-14 — Claude — CRM đợt 2 (3): quy tắc chăm sóc tự động (230)
- Migration **229** (`crm_care_rules`: sự kiện no_purchase / after_invoice / birthday / case_resolved / contract_end, số ngày, nhóm khách, loại việc, nội dung có biến, giao fixed / owner + người nhận mặc định, hạn ngày + giờ, ngày áp dụng, đang dùng; `crm_care_log` unique (rule_id, ref_key) chặn trùng; trigger nhật ký thay đổi). Số lần tạo lấy từ log (không cập nhật dòng quy tắc mỗi lần chạy).
- `Domain/Crm.cs` `CareRules` (sự kiện + giới hạn số ngày, kiểm nhập, Render biến). `CrmCareEndpoints` (GET danh sách + meta, POST / PUT / DELETE — crm.edit + crm.all, GET `/{id}/preview`, POST `/run?ruleId=`, GET `/log`), `CrmCareService` (ứng viên theo SQL từng sự kiện, ngày theo giờ VN, khoá advisory theo đơn vị, tối đa 500 việc / quy tắc / lần, kiểm toán 'run'); tác vụ nền **crm-care-rules** (60 phút, `CrmCare:Enabled`, `CrmCare:IntervalMinutes`) → t237 JOBS + erp-237 = 19.
- Web `CrmCareScreens.tsx` (crm/care-rules): bảng quy tắc, hộp thoại (xem trước, chạy quy tắc này, xoá), nhật ký việc đã tạo.
- Kiểm: 1575 unit (thêm Care_rule_validation_and_render); live **t271** (đơn vị T271: 5 sự kiện, ngày áp dụng, nhóm khách, giao người phụ trách / người xử lý phiếu, biến nội dung, hạn 14:00 + 2 ngày, xem trước không tạo, chạy lại không trùng, quy tắc tắt, quyền, xoá giữ việc, job, nhật ký) TẤT CẢ OK; UI **erp-271** TẤT CẢ OK; hồi quy t237 + erp-237 OK; clean về mốc.
- Sự cố khi thử: chạy `t237.py run` hai lần không clean xen giữa → lần 2 chụp đè mốc / cấu hình đã bị lần 1 sửa, clean khôi phục sai. Đã khôi phục tay `ops_settings` về giá trị gốc (theo change_log), xoá `mail_settings` đơn vị 01 và 7 dòng `ops_backup_runs` giả do lần 1 tạo; dòng nhật ký (audit_log 103458–103467, change_log 162817–162825 + 162840–162841 do khôi phục, job_runs 747–755, mail_log 564–567) để người dùng quyết định.

## 2026-12-14 — Claude — CRM đợt 2 (2): hồ sơ khách hàng 360° (229)
- Không migration. `Crm360Endpoints` GET `/crm/customers/{id}/360?months=` (crm.view; 1–60 tháng, mặc định 12): partner; kpi (doanh số / công nợ / phân hạng lấy từ `CrmExtraEndpoints.SegmentsAsync` — khớp màn Phân hạng; cơ hội, phiếu, chăm sóc, hài lòng theo `CrmScope`); contacts; timeline (vouchers, orders, contracts, warranty_claims khi voucher.view; debt_reminders 131 khi report.view; crm_opportunities tạo + thắng / thua, crm_activities, crm_cases tiếp nhận + giải quyết, crm_leads đã chuyển theo phạm vi), tối đa 400 dòng, `hidden` liệt kê nguồn không có quyền. `Customer360Rules` (tên loại chứng từ / đơn, kiểm số tháng).
- Web `Crm360Screen.tsx` (crm/customer360): chọn khách, KPI, lọc loại, mở chứng từ / đơn (`openApprovalDoc`), cơ hội (`OpportunityDialog`), phiếu (`CaseDialog`, thêm `partnerId` điền sẵn); Phân hạng khách hàng: tên khách → 360° (`drillTo`).
- Kiểm: 1574 unit (thêm Customer360_names_and_period); live **t270** (đơn vị T270: 2 HD + PT + SO, cơ hội thắng, chăm sóc, phiếu, lead chuyển; chỉ số khớp phân hạng, nguồn đủ / ẩn theo quyền, phạm vi nhân viên, lọc 6 tháng, 404 khách đơn vị khác) TẤT CẢ OK; UI **erp-270** TẤT CẢ OK; hồi quy t267 + erp-267, t269 + erp-269 OK; clean về mốc.

## 2026-12-14 — Claude — CRM đợt 2 (1): phiếu yêu cầu / khiếu nại có SLA (228)
- Migration **228**: `crm_sla_policies` (đơn vị, mức ưu tiên → giờ phản hồi / giờ giải quyết), `crm_cases` (mã YC, khách / người liên hệ / khách lẻ, tiêu đề, nội dung, phân loại, ưu tiên, kênh, trạng thái new / in_progress / waiting_customer / resolved / closed / cancelled, người xử lý, hạn phản hồi / giải quyết chốt lúc tiếp nhận, thời điểm phản hồi / giải quyết / đóng, cách giải quyết, hài lòng 1–5, liên kết đơn hàng / chứng từ), `crm_case_events` (reply / note / status / assign); trigger nhật ký thay đổi.
- `Domain/Crm.cs` `CaseRules` (kiểm nhập, bảng chuyển trạng thái, SLA mặc định khởi tạo — quản trị sửa, trạng thái SLA done / late / breached / due). `CrmCaseEndpoints` (meta + chính sách, danh sách lọc quá hạn, tổng hợp, chi tiết + lịch sử, tạo / sửa, trạng thái, trao đổi, hài lòng) qua `CrmScope.Case`. Trả lời khách đầu tiên = phản hồi lần đầu, phiếu mới → đang xử lý (ghi sự kiện trạng thái). Xuất dữ liệu cá nhân thêm crm_cases.
- Web `CrmCaseScreens.tsx` (crm/cases): KPI, lọc, hộp thoại phiếu + trao đổi, chính sách SLA (sys.admin).
- Kiểm: 1573 unit (thêm Case_validation_and_status, Sla_rules); live **t269** (đơn vị T269: SLA mặc định / quản trị sửa, kiểm nhập, hạn chốt, quá hạn, phản hồi đầu, trạng thái, hài lòng, khách lẻ, phạm vi xem, PDP, change_log) TẤT CẢ OK; UI **erp-269** TẤT CẢ OK; hồi quy t265–t268 OK; clean về mốc.

## 2026-12-14 — Claude — CRM đợt 1 (4): quyền xem theo người phụ trách / nhóm (227)
- Migration **227** (`crm_teams` — tên, trưởng nhóm, đang dùng; `crm_team_members`; cấp crm.all cho vai trò có crm.view; trigger nhật ký thay đổi; kế tiếp 228). Quyền mới `crm.all`.
  Domain: CrmRules.CanSee. `CrmScope` (VisibleAsync — null khi crm.all, ngược lại mình + thành viên nhóm mình quản lý đang dùng; điều kiện SQL Opp / Lead / Activity với @vis / @me; EnsureOpp / Lead / ActivityAsync → 404; EnsureAssignableAsync → 403). Áp vào CrmEndpoints (danh sách, hồ sơ, đổi giai đoạn, tạo khách, gắn đơn, xoá, hoạt động, tổng quan, người phụ trách chọn được), CrmLeadEndpoints (danh sách, hồ sơ, trạng thái, phân bổ chỉ lead trong phạm vi, chuyển, xoá, lưu), CrmExtraEndpoints.performance. `CrmTeamEndpoints` (GET /crm/teams — crm.view; POST / PUT / DELETE, POST /crm/transfer — crm.all).
  Web: `CrmTeamScreens.tsx` màn crm/teams (nhóm + chuyển giao; không có crm.all chỉ xem).
- Test: CrmTests.Visibility_rule — 1571 đạt. Live: `t268.py` (đơn vị T268) TẤT CẢ OK, clean về mốc; `ui/erp-268-shot.js <cid T268>` TẤT CẢ OK. Hồi quy t265, t267, t037 đạt; t266 (+ erp-266) cấp crm.all cho vai trò thử vì kịch bản phân bổ cho người khác — đạt.

## 2026-12-14 — Claude — CRM đợt 1 (3): quy trình + giai đoạn cấu hình được (226)
- Migration **226** (`crm_pipelines` — mã, tên, mặc định (unique / đơn vị), đang dùng; `crm_stages` — mã, tên, kind open / won / lost (won / lost cố định mã), xác suất, thứ tự, màu, stale_days, đang dùng; quy trình MD 6 giai đoạn cho đơn vị có sẵn; bỏ check cố định của crm_opportunities.stage, thêm pipeline_id, stage_changed_at; `crm_stage_history` + trigger BEFORE (đặt stage_changed_at) / AFTER (ghi lịch sử, người đổi = erp.user_id — AFTER vì khoá ngoại tới cơ hội); trigger nhật ký thay đổi; kế tiếp 227).
  Domain: PipelineInput, CrmStageInput, StageChange; CrmRules.ValidatePipeline / ValidateStage (won / lost: xác suất 100 / 0, luôn dùng) / StaleDays / StageDurations. `CrmPipelineEndpoints` (EnsureDefaultAsync tạo quy trình mặc định cho đơn vị mới, StageAsync, FirstOpenAsync; GET /crm/pipelines; POST / PUT / DELETE quy trình, POST / PUT / DELETE giai đoạn — sys.admin; GET /crm/stage-durations). CrmEndpoints: bỏ danh sách giai đoạn cố định; OpportunityInput.PipelineId; kiểm giai đoạn thuộc quy trình (đang dùng hoặc giữ nguyên); danh sách trả stage_name / color / kind / stale_days; hồ sơ trả history; summary theo quy trình; gắn báo giá → giai đoạn "proposal" của quy trình nếu đứng trước. Lead convert → giai đoạn mở đầu tiên.
  Web: CrmScreens dùng usePipelines (Kanban / danh sách / hồ sơ / tổng quan theo quy trình, màu --st theo giai đoạn, cảnh báo đứng yên, lịch sử giai đoạn, thời gian TB); `CrmPipelineScreens.tsx` màn crm/pipelines.
- Test: CrmTests thêm quy trình / giai đoạn / đứng yên / thời gian TB — 1570 đạt. Live: `t267.py` (đơn vị T267) TẤT CẢ OK, clean về mốc; `ui/erp-267-shot.js <cid T267>` TẤT CẢ OK. Hồi quy t037 (CRM đơn vị T037) đạt.

## 2026-12-14 — Claude — CRM đợt 1 (2): khách tiềm năng (225)
- Migration **225** (`crm_leads` — mã, người / công ty (ít nhất một), chức vụ, MST, điện thoại, email, địa chỉ, nguồn, nhu cầu, giá trị, trạng thái new / contacted / qualified / disqualified / converted, người phụ trách, lý do loại, kết quả chuyển (khách, người liên hệ, cơ hội, lúc); trigger nhật ký thay đổi; `crm_activities.lead_id` (cascade), `crm_opportunities.lead_id`; kế tiếp 226).
  Domain: LeadInput, LeadConvertInput, LeadStatusInput, CrmRules.ValidateLead / TaxCode / CheckLeadStatus / PhoneTail (9 chữ số cuối). `CrmLeadEndpoints` /crm/leads (GET lọc, next-code, duplicates — lead / khách / người liên hệ so 9 số cuối điện thoại, email lower, MST; GET chi tiết + hoạt động + trùng; POST / PUT trả duplicates; status; assign hàng loạt; convert một giao dịch; DELETE nếu chưa chuyển). CrmEndpoints: NextCode(prefix, table), NextPartnerCode, UserInCompany dùng chung; ActivityInput.LeadId (người thực hiện mặc định = phụ trách lead); danh sách hoạt động hiện khách của lead. ChangeLog nhãn crm_leads.
  Web: `CrmLeadScreens.tsx` (LeadsScreen có cột chọn + phân bổ, LeadDialog: cảnh báo trùng khi rời ô, trạng thái, hoạt động; ConvertDialog gợi ý khách có sẵn theo bản ghi trùng), màn crm/leads.
- Test: CrmTests thêm lead / trạng thái / PhoneTail — 1568 đạt. Live: `t266.py` (đơn vị T266) TẤT CẢ OK, clean về mốc; `ui/erp-266-shot.js <cid T266>` TẤT CẢ OK.

## 2026-12-14 — Claude — CRM đợt 1 (1): người liên hệ (224)
- Migration **224** (`crm_contacts` — đối tượng, họ tên, chức vụ, phòng ban, điện thoại, di động, email, ngày sinh, decision_role, is_primary (unique một người chính / đối tượng), is_active, ghi chú; trigger nhật ký thay đổi; chuyển partners.contact_person thành người chính; `crm_opportunities.contact_id`, `crm_activities.contact_id`; kế tiếp 225).
  Domain `Crm.cs` (`CrmRules`: ValidateContact, Phone (8–15 chữ số), Email, PhoneKey chuẩn hoá +84 / 84 → 0 để tìm trùng, DecisionRoles). `CrmContactEndpoints` /crm/contacts (GET lọc đối tượng / tìm cả số điện thoại bỏ ký tự, POST / PUT — chọn người chính thì bỏ người chính cũ, DELETE; crm.view / crm.edit; EnsureContactAsync — người liên hệ phải thuộc đúng khách). CrmEndpoints: OpportunityInput / ActivityInput.ContactId, hồ sơ cơ hội trả thông tin người liên hệ, convert-partner tạo người liên hệ chính. ChangeLog nhãn crm_contacts (quyền crm.view). PDP export thêm crm_contacts.
  Web: `CrmContactScreens.tsx` (ContactsScreen, ContactDialog, useContacts), màn crm/contacts, ô người liên hệ + thêm nhanh trong OpportunityDialog. Lưu ý: icon `Contact` của lucide trùng tên kiểu DOM `Contact` — thiếu import thì tsc không báo, chạy mới lỗi.
- Test: `CrmTests` (người liên hệ, PhoneKey) — 1555 đạt. Live: `t265.py` (đơn vị T265) TẤT CẢ OK, clean về mốc; `ui/erp-265-shot.js <cid T265>` TẤT CẢ OK. Migration chuyển 5 ô người liên hệ của đơn vị 01 thành người liên hệ chính.

## 2026-12-14 — Claude — Agent AI: phiếu kho, sửa đơn hàng nháp, nhắc ở khung ứng dụng (223)
- Migration **223** (`ai_actions.kind` thêm order_update; kế tiếp 224).
  Domain: TradeTypeCodes thêm NK, XK (PartnerTradeCodes = HD / MH / TL / TM bắt buộc đối tượng); TradeProposal.PartnerCode nullable + ContraAccount (chỉ NK / XK, VND); OrderUpdate (voucher.edit, cần loại SO / PO / QT).
  `AssistantAgent`: propose_trade_invoice / propose_trade_update nhận NK / XK (HeaderAccount = TK đối ứng, thẻ hiện "TK đối ứng"); propose_order_update (OrderTargetAsync: cùng loại, đang nháp, target_stamp = coalesce(updated_at, created_at); thẻ old_items); get_voucher đọc cả đơn hàng; duyệt order_update so status + stamp rồi SaveOrderInTx(id). GET /assistant/actions/pending-count.
  Sửa lỗi tìm được khi kiểm: sửa đơn qua SaveOrderInTx không truyền số đơn → cấp số mới (SO…01 → SO…02). Đề xuất sửa giờ truyền số hiện tại (đơn hàng, chứng từ, hoá đơn).
  Web: Shell `AiPendingChip` (can ai.use; hỏi pending-count mỗi 60 giây + sự kiện erp:ai-actions-changed; bấm → sessionStorage erp.ai.openPending → màn trợ lý mở PendingDialog); ActionCard / màn trợ lý phát sự kiện khi có đề xuất mới / duyệt / từ chối; thẻ sửa đơn.
- Test: AiAgentTests cập nhật (NK / XK, order_update) — 1548 đạt. Live: `t264.py` (đơn vị T264) TẤT CẢ OK (có kiểm giữ số đơn), clean về mốc; `ui/erp-264-shot.js <cid T264>` TẤT CẢ OK. Hồi quy t259 (kiểm trạng thái theo từng trường — thêm trường không vỡ; 14 loại chứng từ) + erp-259, t260 + erp-260, t262 + erp-262 TẤT CẢ OK.

## 2026-12-14 — Claude — Báo đề xuất chờ duyệt + thư kết quả lịch hỏi trợ lý (222)
- Migration **222** (`ai_schedules.notify` none / actions / always, mặc định actions; `last_mail`; kế tiếp 223).
  Domain `AiSchedule.cs`: NotifyLabels, ShouldNotify, Mail (tiêu đề + HTML — mã hoá bằng HtmlEncoder UnicodeRanges.All để giữ chữ Việt, cắt 20.000 ký tự, liên kết App:PublicBaseUrl/#/ai/assistant). `AiScheduleService.NotifyAsync` (email tài khoản, Mailer.LoadAsync / EnsureReady / SendAsync kind 'ai-schedule'; lỗi → ghi last_mail, không đổi trạng thái chạy). Endpoint lịch: notify trong POST / PUT (quản trị không đổi được của người khác), GET trả notify, notify_label, last_mail, notify_options. Trạng thái trợ lý trả `agent.pending` (đề xuất chờ chính người hỏi duyệt, còn hạn).
  Web: nút + hộp "đề xuất chờ bạn duyệt" (PendingDialog dùng ActionCard), form lịch thêm ô gửi email, danh sách lịch hiện cách gửi + kết quả gửi thư.
- Test: AiScheduleTests.Notify_and_mail — 1548 đạt. Live: `t263.py` (đơn vị T263, SMTP giả smtp_sink.py cổng 2563) TẤT CẢ OK, clean về mốc; `ui/erp-263-shot.js <cid T263>` TẤT CẢ OK. Hồi quy t261 + erp-261 TẤT CẢ OK.

## 2026-12-14 — Claude — Agent AI: trả lại hàng, sửa hoá đơn nháp, đơn hàng (221)
- Migration **221** (`ai_actions.kind` thêm trade_update, order_draft; kế tiếp 222).
  Domain: TradeTypeCodes thêm TL, TM; OrderTypeCodes SO / PO / QT (+ tên); TradeProposal.SourceVoucherNo (chỉ TL / TM); ParseOrder; dòng hàng dùng chung TradeLines; ValidateSettings / UsableKinds theo nhóm loại chứng từ.
  `TradeService.SaveCheckedInTxAsync` (tách từ SaveAsync — đủ kiểm tra sửa: chứng từ cuối kỳ, hoá đơn điện tử, bị tham chiếu, lô, serial — trong giao dịch bên gọi) để chạy thử sửa hoá đơn rồi rollback.
  `AssistantAgent`: propose_trade_invoice nhận TL / TM + source_voucher_no (dòng nguồn = dòng đầu cùng mặt hàng của hoá đơn gốc đã ghi sổ, cùng đối tượng; giá / thuế / kho theo gốc), propose_trade_update (target_stamp như voucher_update, thẻ old_items), propose_order (TradeEndpoints.SaveOrderInTx trạng thái draft, chạy thử rồi rollback), get_voucher đọc cả hoá đơn (dòng hàng). Duyệt: trade_update qua TradeService.SaveAsync(id), order_draft qua SaveOrderInTx + DataScopeGuard.OrderInputAsync.
  Web: ActionCard bảng dòng hàng dùng chung (ItemsTable), dòng cũ / mới khi sửa hoá đơn, đơn hàng hiện số đơn.
- Test: AiAgentTests thêm Parse_order + trả lại hàng (1547 đạt). Live: `t262.py` (đơn vị T262) TẤT CẢ OK, clean về mốc; `ui/erp-262-shot.js <cid T262>` TẤT CẢ OK. Hồi quy t259 (+ sửa kỳ vọng trường schedules của 220 và 12 loại chứng từ) + erp-259, t260 + erp-260 TẤT CẢ OK.

## 2026-12-14 — Claude — Lịch hỏi trợ lý AI (220)
- Migration **220** (`ai_agent_settings.schedules`; `ai_schedules` — tần suất / thứ / ngày / giờ như lịch báo cáo 202, next_run_at, last_* (trạng thái ok / error / paused / busy, hội thoại, số đề xuất); không gắn change_log (mỗi lần chạy cập nhật lịch) — tạo / sửa / xoá ghi audit `ai_schedule`; kế tiếp 221).
  Domain `AiSchedule.cs` (Validate, NextRun dùng ReportScheduleRules.NextRun, Describe, ScheduledNote). `AiScheduleService`: RunDueAsync (khoá dòng skip locked, dời lần sau trước khi chạy), RunNowAsync (chỉ người lập), OwnerAsync (dựng ClaimsPrincipal từ vai trò như lịch báo cáo: khoá / không vào đơn vị / phạm vi dữ liệu / thiếu ai.use / đơn vị tắt → tạm dừng), quyền công cụ qua ReportGate.CanAsync với DefaultHttpContext; ChatAsync thêm title + scheduled (lời dặn không hỏi lại), trả `ChatResult` (JSON không đổi); bận (429 "Trợ lý đang…") → chạy lại sau 2 phút. Endpoint /assistant/schedules (GET ?all cho quản trị, POST, PUT — quản trị chỉ đổi active, DELETE, POST /{id}/run). JobRegistry thêm `ai-schedules` (AiSchedule:Enabled). Trạng thái trợ lý trả agent.schedules.
  Web: `AiScheduleScreens.tsx` (hộp Lịch hỏi định kỳ), nút trên màn trợ lý, ô quản trị.
- Test: `AiScheduleTests` (3) — 1546 đạt. Live: `t261.py` (đơn vị T261, chờ tác vụ nền thật nhận lịch đến hạn) TẤT CẢ OK, clean về mốc; `ui/erp-261-shot.js <cid T261>` TẤT CẢ OK. t237 / erp-237 đếm 18 tác vụ — đạt.

## 2026-12-14 — Claude — Agent AI mở rộng (219)
- Migration **219** (`ai_actions.kind` thêm voucher_update / trade_draft / partner_create / item_create; `target_id`, `target_stamp` — chứng từ được sửa + updated_at lúc đề xuất; kế tiếp 220).
  Domain `AiAgent.cs`: Kinds + KindPerms (voucher.edit / cat.edit), CashTypeCodes / TradeTypeCodes, ParseVoucher thêm currency / exchange_rate (ngoại tệ 2 số lẻ, TotalVnd), ParseTrade, ParsePartner, ParseItem (giá trị chứa ***…*** bị từ chối; tên [ĐT:mã] = đối tượng đã có), CheckLimits theo kind, ValidateSettings theo thao tác.
  `SimpleCrud.InsertAsync` dùng chung (màn danh mục + trợ lý). `AssistantAgent`: AgentCall, 6 công cụ (propose_voucher, propose_voucher_update, get_voucher, propose_trade_invoice, propose_partner, propose_item) — gửi theo thao tác đơn vị bật + quyền nghiệp vụ; chạy thử UpdateInTxAsync / TradeService.SaveInTxAsync / InsertAsync rồi rollback; thẻ hiển thị chung (lines / items / fields / old_lines, loại tiền, quy đổi). Duyệt: kiểm quyền theo kind, hoá đơn qua TradeService.SaveAsync nháp, sửa qua VoucherService.UpdateAsync sau khi so status + updated_at; mã trùng lúc duyệt → failed. Trạng thái trợ lý trả `agent.actions`.
  Web: ActionCard theo loại (bảng trường danh mục, dòng hàng hoá đơn, dòng cũ / mới khi sửa, ngoại tệ, nút / hộp xác nhận theo loại), quản trị chọn thao tác, vai trò "chỉ chứng từ / chỉ danh mục".
- Test: AiAgentTests thêm 4 (1543 đạt). Live: fake_ai.py "GỌI <công cụ>: {json}"; `t260.py` (đơn vị T260) TẤT CẢ OK, clean về mốc; `ui/erp-260-shot.js <cid T260>` TẤT CẢ OK. Hồi quy t259 + erp-259, t229, t231 TẤT CẢ OK.

## 2026-12-14 — Claude — t229 không phụ thuộc dữ liệu mẫu đơn vị 01
- Nguyên nhân lỗi bước 4: dữ liệu mẫu đơn vị 01 thu đủ mọi hoá đơn trong ngày (BC cùng ngày HD) nên công nợ 131 của mọi khách luôn bằng 0 → công cụ trả 0 dòng.
- t229 tạo đơn vị thử T229 (KH001 cùng tên, số dư đầu kỳ 131 = 155.317.500 qua API), bước 4 / 6 hỏi trên T229; số công cụ gửi đi so với trạng thái của chính đơn vị (đơn vị 01 có phân quyền báo cáo riêng nên khác). Đơn vị 01 chỉ đọc. clean xoá đơn vị T229 + nhật ký thay đổi của kịch bản. t229 run TẤT CẢ OK, clean về mốc.

## 2026-12-14 — Claude — Định dạng ngày phía máy chủ không phụ thuộc culture
- 21 chỗ định dạng trong chuỗi nội suy `{x:dd/MM/yyyy}` / `{x:HH:mm …}` (8 tệp: LoginSecurity, AccessControl, FinancialCombined, ImportHistory, Intra, IntraPrint, SupplierEvaluation, Trade) đổi sang dấu cố định `dd'/'MM'/'yyyy`, `HH':'mm` — '/' và ':' trong chuỗi định dạng .NET là dấu tách theo culture. Không đổi culture toàn cục (sẽ đổi cách hiện số tiền N0).
  Thêm lỗi tìm được khi rà: `SamlRules.AuthnRequestXml` IssueInstant `{nowUtc:yyyy-MM-ddTHH:mm:ssZ}` → InvariantCulture (máy chủ culture dùng '.' cho giờ sẽ sinh XML sai chuẩn). Mẫu còn lại (yyyyMMdd, yyyy-MM-dd, MM, HHmmss) không chứa dấu tách culture.
- Test: `CultureFormatTests` (fi-FI / de-DE / en-US — trên code cũ hỏng 2/3) — 1539 đạt. Live t258 TẤT CẢ OK, clean về mốc.

## 2026-12-14 — Claude — Nhóm 4 (8): Agent AI — lập chứng từ nháp, duyệt từng thao tác
- Migration **218** (`ai_agent_settings` theo đơn vị — mặc định tắt, loại thao tác, loại chứng từ PT/PC/BC/BN/PK, tổng tiền tối đa, giờ hiệu lực; trigger nhật ký thay đổi; `ai_actions` đề xuất: payload (VoucherInput + bản hiển thị), trạng thái pending/running/done/rejected/failed/expired, chứng từ kết quả; kế tiếp 219). Quyền mới `ai.agent`.
  Domain `AiAgent.cs` (`AiAgentRules`: ParseVoucher (tham số mô hình, VND nguyên, ≤ 20 dòng, diễn giải ≤ 500), CheckLimits (bật / loại / tối đa — dùng cả lúc đề xuất và lúc duyệt), ValidateSettings, Summary). `AssistantAgent`: công cụ `propose_voucher` chỉ gửi mô hình khi đơn vị bật + người hỏi có ai.agent + voucher.edit; ProposeAsync đổi mã đối tượng / TK ngân hàng, CHẠY THỬ `SaveInTxAsync` rồi rollback (lỗi trả mô hình, không tốn số chứng từ), tối đa 20 đề xuất chờ / người, lưu đề xuất; diễn giải lấy từ tham số gốc để hiện tên thật khi bật che tên. `/assistant/actions` (GET theo hội thoại; POST approve — chỉ người hỏi, đúng đơn vị, RequirePerm ai.agent + voucher.edit, kiểm lại cấu hình + phạm vi dữ liệu, giữ chỗ pending→running, `VoucherService.CreateAsync` Post=false, lỗi → failed; POST reject). Quản trị `/admin/ai/agent` (GET đơn vị + đề xuất gần đây + vai trò, PUT {companyId} — tắt thì hết hạn đề xuất đang chờ). `AiRoleInput.AiAgent` (null = giữ nguyên). ChatAsync: chỉ dẫn hệ thống đổi theo agent, ToolTrace.ActionId, trạng thái trả `agent`.
  Web: `AiAgentScreens.tsx` (ActionCard trong hội thoại — Duyệt có hộp xác nhận / Từ chối / mở chứng từ; AgentPanel quản trị), Quản trị AI tab *Trợ lý lập chứng từ*, cột quyền *Lập chứng từ nháp* (cảnh báo thiếu quyền lập chứng từ).
- Test: `AiAgentTests` (5) — 1536 đạt. Live: `fake_ai.py` thêm "LẬP: {json}" → propose_voucher; `t259.py` (đơn vị thử T259) run TẤT CẢ OK, clean về mốc; `ui/erp-259-shot.js <cid T259>` (sau t259 run, trước clean) TẤT CẢ OK. Hồi quy t227, t230, t231, erp-227 TẤT CẢ OK; t229 lỗi bước 4 do dữ liệu đơn vị 01 (công nợ 131 của KH001 hiện bằng 0) — không liên quan thay đổi này.

## 2026-12-14 — Claude — Nhóm 4 (7): SAML 2.0
- Migration **217** (`sso_providers.kind` thêm 'saml', cột saml_idp_entity_id / saml_sso_url / saml_cert_pem / saml_email_attr / saml_sp_entity_id; `saml_requests` (ID yêu cầu, một lần, 10 phút); kế tiếp 218).
  Domain `Saml.cs` (`SamlRules`): AuthnRequest + HTTP-Redirect (deflate), đọc XML an toàn (cấm DTD, không resolver), `VerifySigned` (đúng một Signature con trực tiếp, Reference URI = #ID duy nhất trong tài liệu, chỉ exc-c14n + enveloped, SHA-256 trở lên, khớp chứng chỉ đã ghim), kiểm Response (Version, Destination, InResponseTo, Issuer, Status kể cả mã con, từ chối EncryptedAssertion, đúng một Assertion con trực tiếp, ký Assertion hoặc Response), SubjectConfirmation bearer (Recipient, InResponseTo, NotOnOrAfter), Conditions (lệch giờ 3 phút), mọi AudienceRestriction, AuthnStatement; lấy email theo thuộc tính khai → NameID email → thuộc tính thông dụng; đọc metadata IdP, sinh metadata SP. `Sso.cs`: Validate nhánh saml, `IdentityFrom(provider, assertion)` (NameID transient → subject email:…), CheckEmail dùng chung với OIDC.
  `SsoEndpoints`: start nhánh saml (cookie ràng buộc chỉ khi https), `POST /auth/sso/saml/acs` (form, không antiforgery — chống giả bằng InResponseTo + saml_requests một lần), `GET /auth/sso/saml/{id}/metadata`, `POST /admin/login-security/sso/saml/parse-metadata`; callback OIDC và ACS dùng chung `FinishAsync`; GET quản trị trả acs_url + khối saml; kiểm tra cấu hình nhánh saml.
  Web `SsoScreens.tsx`: loại SAML (ẩn Client ID / secret / scopes / end_session), ô cấu hình SAML, điền từ metadata, ACS URL, metadata SP, cảnh báo chứng chỉ hết hạn.
- Test: `SamlTests` (6), SsoTests đổi ví dụ loại sai sang 'cas' — 1531 đạt. Live: `tests/live/fake_saml.py` (IdP giả, ký bằng openssl, nhiều chế độ lỗi) + `t258.py` run / clean TẤT CẢ OK, dọn về mốc; `ui/erp-258-shot.js` TẤT CẢ OK. Hồi quy t234 (sửa kỳ vọng số loại 3 → 4) + erp-234 TẤT CẢ OK.

## 2026-12-14 — Claude — Nhóm 4 (6): Passkey / WebAuthn
- Migration **216** (`passkey_settings` một dòng + trigger nhật ký thay đổi; `passkey_user_handles` (mã ngẫu nhiên 32 byte đại diện tài khoản trên thiết bị); `user_passkeys` (credential_id unique, khoá COSE, alg, sign_count, transports, aaguid, cờ đồng bộ); `passkey_challenges` (một lần, 5 phút); lý do đăng nhập sai `passkey`; `mfa_challenges.first_factor` varchar(20); kế tiếp 217).
  Domain `Passkey.cs`: `Cbor` (đọc tối thiểu: số, chuỗi, mảng, map, bool/null; từ chối độ dài không xác định, tag, khoá trùng, lồng > 16), `PasskeyRules` (Validate cấu hình / origin, ReadClientData + CheckClientData (loại, thử thách so hằng thời gian, crossOrigin, origin đã khai), ParseAuthData (băm RP ID, cờ UP + UV bắt buộc, bộ đếm, attested credential), khoá COSE ES256 (P-256) / RS256 (≥ 2048 bit), VerifyRegistration / VerifyAssertion, SignCountOk). Không kiểm attestation ("none").
  `PasskeyEndpoints`: công khai /auth/passkey/config, /options (≤ 30 lần/phút/IP), /login (thử thách một lần → khoá đã lưu → user handle → chữ ký → bộ đếm → khoá / ngừng hoạt động / SSO bắt buộc / IP → lớp 2 nếu không tính là 2 lớp (bước 1 = passkey) → IssueSessionAsync 'passkey'); /auth/me/passkeys (GET, /options cần phiên mới, POST đăng ký, PUT đổi tên, DELETE); quản trị /admin/login-security/passkeys (GET, PUT /settings, DELETE). Tuỳ chọn WebAuthn trả bằng JsonSerializerOptions không đổi tên trường (API chung đổi sang snake_case). MfaService verify: bước 1 ldap / passkey → method `<bước 1>-mfa-*`. Nhãn cách đăng nhập / lý do sai thêm passkey; PurgeAsync dọn thử thách.
  Web: `lib/webauthn.ts` (base64url ↔ ArrayBuffer, create / get, lỗi trình duyệt → tiếng Việt); Login nút *Đăng nhập bằng passkey* (gom bước tiếp theo vào `next()`); `PasskeyScreens.tsx` (MyPasskeysDialog ở menu tài khoản, PasskeyAdminPanel tab Passkey); nhãn cách đăng nhập passkey trong lịch sử.
- Test: PasskeyTests (1525/1525); tsc sạch; t257 (thiết bị giả ECDSA P-256 + CBOR viết bằng Python thuần) TẤT CẢ OK, clean về mốc; ui/erp-257 (thiết bị xác thực ảo của Chromium qua CDP) TẤT CẢ OK; hồi quy t226, t234, ui/erp-226, ui/erp-234 TẤT CẢ OK.

## 2026-12-14 — Claude — Nhóm 4 (5): LDAP StartTLS + CA nội bộ + nhóm → vai trò
- Migration **215** (`ldap_settings.start_tls`, `ca_cert_pem`, `group_attr`, `sync_role` + ràng buộc không bật cả SSL và StartTLS; bảng `ldap_group_roles` (unique lower(group_dn), trigger nhật ký thay đổi); kế tiếp 216). ChangeLog nhãn ldap_group_roles.
  Domain `LdapRules`: kiểm SSL/StartTLS, ParseCa (≤ 20.000 ký tự), ValidateServerCert (kho hệ thống, hoặc CA nội bộ làm gốc tin cậy; sai tên / thiếu chứng chỉ luôn từ chối; không kiểm thu hồi với CA nội bộ), NormalizeDn, PickRole, ValidateGroupRole.
  LdapEndpoints: ConnectAsync gắn callback kiểm chứng chỉ + StartTlsAsync; tìm đọc thuộc tính nhóm; ApplyRoleAsync (audit user); đăng nhập áp vai trò trước khi cấp phiên; Kiểm tra báo nhóm / vai trò; Đồng bộ đếm to_role / roled + cột role_to; CRUD /ldap/group-roles (audit ldap_group_role, trùng → 409).
  Web LdapPanel: chọn mã hoá, ô CA + tên CA đã lưu, thuộc tính nhóm, bảng ánh xạ nhóm (thêm / sửa / xoá), cột vai trò theo nhóm khi đồng bộ.
- Test: LdapGroupTlsTests (1518/1518); tsc sạch; t233 thêm bước 11 (nhóm → vai trò) + 12 (StartTLS: CA lạ từ chối, có CA nội bộ được, mọi bind trong TLS, sai tên máy chủ từ chối, máy chủ không hỗ trợ báo lỗi) TẤT CẢ OK, clean về mốc; fake_ldap.py nhận StartTLS (cert/key), nghe cả IPv4 + IPv6 khi có TLS; t233 clean nay dọn cả change_log do kịch bản tạo; ui/erp-233 mở rộng TẤT CẢ OK.
- Để lại: change_log ldap_settings / login_policy / users / roles / user_companies / ldap_group_roles của các lần chạy t233 trước khi thêm bước dọn (không xoá tay).

## 2026-12-14 — Claude — Nhóm 4 (4): SSO bắt buộc + đăng xuất cả nhà cung cấp
- Migration **214** (`login_policy.sso_only`, `sso_only_admins`; `sso_providers.end_session`; `login_sessions.sso_provider_id`; lý do đăng nhập sai `sso_only`; kế tiếp 215). Domain `SsoOnlyRules` (Blocks, Message), FailureLabels thêm sso_only.
  `SystemEndpoints.SsoOnlyCheckAsync`: gọi sau mật khẩu đúng (trước 2 lớp), sau LDAP đúng, và chốt chặn trong `IssueSessionAsync` cho mọi phương thức không phải sso; chỉ chặn khi có sso_links tới nhà cung cấp đang bật. IssueSessionAsync nhận `ssoProviderId` (SSO complete truyền). PUT /admin/login-security/sso/options (400 khi không có nhà cung cấp bật; audit login_policy, trả số tài khoản ảnh hưởng); GET /sso thêm options, post_logout_uri, end_session; SsoProviderInput.EndSession.
  `SsoService.EndSessionUrlAsync` (end_session_endpoint + client_id + post_logout_redirect_uri); POST /auth/logout trả `logout_url`; web `logout()` chuyển tới địa chỉ đó. SsoPanel: thẻ Bắt buộc đăng nhập SSO, ô đăng xuất cả nhà cung cấp, Post logout redirect URI.
- Test: SsoOnlyTests (1514/1514); t234 thêm mục 10b + kiểm sau khi tắt nhà cung cấp (fake_oidc có end_session_endpoint + /logout) TẤT CẢ OK, clean về mốc; ui/erp-234 mở rộng TẤT CẢ OK; t240 DONE (bước 22 chờ lượt webhook theo lịch xong trước khi chạy tay — hết lỗi 409 chập chờn); erp-254 ALL OK.
- Để lại: audit_log `update login_policy` (bật / tắt bắt buộc SSO) của erp-234 và change_log login_policy tương ứng (không xoá).

## 2026-12-14 — Claude — Nhóm 4 (3): khôi phục giá trị cũ từ nhật ký thay đổi (C1)
- Không migration. Domain `ChangeRestoreRules` (Tables — 14 danh mục theo đơn vị có id + company_id; Combine nhiều dòng U cùng tx: cũ = đầu, mới = cuối; Plan: ok / changed / same / truncated / blocked / gone; Eq so số theo giá trị; CheckSelection).
  `ChangeLogEndpoints`: GET /change-log/restore?table&id&tx (phương án), POST /change-log/restore {table, id, tx_id, fields} — cần cat.edit, change_log.company_id = đơn vị đang làm, khoá dòng (for update) rồi kiểm lại, ghi bằng `jsonb_populate_record` (ép kiểu theo cột; tên bảng từ danh sách cho phép, tên cột từ dòng hiện tại), lỗi ràng buộc 23505 / 23503 / 23502 / 23514 → 409 tiếng Việt; audit `restore`. /change-log/record thêm `can_restore` cho nhóm sửa.
  Web ChangeHistory: nút Khôi phục giá trị cũ + RestoreDialog (chọn trường); CatalogScreen làm tươi sau khi khôi phục.
- Test: ChangeRestoreTests (1508/1508); t240 bước 28 DONE (lưu ý: audit_log.entity_id là varchar); ui/erp-256-shot.js ALL OK; erp-235 TẤT CẢ OK; clean về mốc. Một lần t240 lỗi ở bước 22 (danh sách webhook — thời điểm tác vụ nền), chạy lại qua.

## 2026-12-14 — Claude — Nhóm 4 (2): điều khiển tác vụ nền trên màn hình (C3)
- Migration **213** (`job_overrides` job / paused / interval_seconds 5–604800 / note — tạm dừng phải có lý do; trigger nhật ký thay đổi; kế tiếp 214). Domain `JobControlRules` (Validate, Effective, IsDefault, Remaining); `JobView` thêm Paused / PausedNote / DefaultInterval; Overdue bỏ qua tác vụ tạm dừng; Evaluate ghi mục Ổn "Tạm dừng…".
  `JobControl` (singleton): đọc job_overrides (làm mới mỗi phút — nhiều máy chủ chung CSDL), đánh thức vòng lặp khi đổi; `JobScheduler` chờ bằng `WaitTurnAsync` (tính lại chu kỳ sau mỗi lần đánh thức; tạm dừng trong lúc chờ rồi bỏ → chạy ngay). PUT /admin/ops/jobs/{key}/control (404 tác vụ không có; 400 tác vụ tắt trong cấu hình / tạm dừng ops-monitor); đặt về mặc định → xoá dòng. /admin/ops/status thêm default_interval_*, custom_interval_seconds, paused, control_note/at/by.
  Web OpsScreen: JobControlDialog (tạm dừng, chu kỳ riêng + đơn vị, lý do), nhãn Tạm dừng.
- Test: JobControlTests (1505/1505); t240 bước 27 (error-notify 5 giây → chạy dày, tạm dừng → 0 lần, chạy tay được, bỏ tạm dừng → chạy ngay, trả về mặc định) DONE; ui/erp-255-shot.js ALL OK (import-purge, luôn trả về mặc định); erp-237 TẤT CẢ OK; clean về mốc.
- Để lại có chủ ý: dòng audit_log `update job` "điều khiển tác vụ nền …" và change_log `job_overrides` của lần chạy thử (nhật ký điều khiển — không xoá); job_overrides trống sau test.

## 2026-12-14 — Claude — Nhóm 4 (1): báo email khi đăng nhập từ thiết bị mới
- Migration **212** (`login_policy.new_device_alert`, `device_alert_company_id`; bảng `login_devices` user_id + device_hash SHA-256; kế tiếp 213). Domain `DeviceRules` (Hash: X-Erp-Device 16–128 ký tự, không có → băm User-Agent; ShouldAlert; Describe; MethodLabel); `LoginPolicy` thêm 2 trường + kiểm phải chọn đơn vị gửi thư.
  `SystemEndpoints.IssueSessionAsync` (đường cấp phiên duy nhất: mật khẩu / 2 lớp / LDAP / SSO) ghi thiết bị trong giao dịch đăng nhập, sau commit gửi thư nền (Task.Run, Db mới; lỗi ghi log + mail_log kind `new-device`). PurgeAsync xoá thiết bị quá history_days.
  Web: `lib/api.ts` gửi `X-Erp-Device` (mã ngẫu nhiên 32 hex ở localStorage `erp.device`, dùng getRandomValues — chạy cả http LAN) cho /auth/*; LoginSessionsScreen › Chính sách phiên thêm ô bật + chọn đơn vị.
- Test: NewDeviceTests (1501/1501); t240 bước 26 (SMTP giả 2542, tài khoản t240f) DONE — chính sách đăng nhập dùng chung được trả lại như cũ; ui/erp-254-shot.js ALL OK (không lưu chính sách); clean về mốc.
- Để lại có chủ ý: mỗi lần chạy t240 thêm 3 dòng audit_log `update login_policy` và dòng change_log `login_policy` (nhật ký đổi chính sách bảo mật — không xoá); `login_devices` có thiết bị của admin (dữ liệu thật).
- Phát hiện (chưa sửa, có từ trước): 17 chỗ định dạng ngày `{x:dd/MM/yyyy}` trong chuỗi máy chủ phụ thuộc culture máy (máy dev ra `14-12-2026`) — thư thiết bị mới đã dùng InvariantCulture.

## 2026-12-14 — Claude — Nhóm 3 D7: bảo vệ dữ liệu cá nhân
- Migration **211** (`pdp_settings`, `pdp_requests` — partner_id set null khi xoá đối tượng, giữ tên; trigger nhật ký thay đổi; kế tiếp 212). Domain `PdpRules` (Kinds, Statuses, Fields ẩn danh được, DueOn, ValidateRequest, ValidateFields).
  `PersonalDataEndpoints` /pdp (meta, settings, requests CRUD, subjects/partner/{id}/map | export | anonymize) — quản trị. Bảng có partner_id dò từ information_schema.
  Không gắn cứng thời hạn pháp lý: số ngày trả lời do đơn vị đặt. Web PersonalDataScreen (sys/personal-data).
- Test: PersonalDataTests (1497/1497); t240 bước 25 DONE; ui/erp-253-shot.js ALL OK; clean về mốc.
  (Lần đầu clean lỗi: CHECK trên pdp_requests xung đột ON DELETE SET NULL khi xoá đối tượng — đã bỏ CHECK trong 211 trước commit, gỡ trên CSDL dev bằng alter table.)

## 2026-12-14 — Claude — Nhóm 3 D6: hướng dẫn theo màn hình + góp ý / báo lỗi
- Migration **210** (`screen_guides` dùng chung, `issues`, `issue_comments`; trigger nhật ký thay đổi screen_guides / issues; kế tiếp 211).
  Domain `IssueRules` (Kinds, Statuses, Priorities, ValidateNew, CanSetStatus). `IssueEndpoints`: /screen-guides (GET mọi người; PUT / DELETE {**key} quản trị hệ thống),
  /issues (meta, list mine / all, chi tiết + trao đổi, tạo, PUT trạng thái / ưu tiên / người xử lý, comments) — người không phải người gửi / quản trị → 404.
  Web: components/ScreenHelp (nút ? + góp ý ở crumb trong Shell, GuideText hiển thị chữ thuần), screens/system/IssueScreen (sys/issues, không cần quyền, có trong SCOPED_SCREENS).
  Sửa 209: route /grid-layouts/{**key} + lib/api keyPath (khoá bảng / mã màn có "/").
- Test: IssueTests (1487/1487); t240 bước 24 DONE (+ kiểm khoá bảng có "/" ở bước 23); ui/erp-252-shot.js (tự xoá hướng dẫn thử), erp-251 ALL OK; clean về mốc.
  clean của t240 thêm dọn change_log hướng dẫn thử; 4 dòng change_log screen_guides của lần chạy đầu (128008, 128009, 128015, 128018) chưa xoá — để người dùng quyết.

## 2026-12-14 — Claude — Nhóm 3 D5: cấu hình cột theo đơn vị
- Migration **209** (`grid_layouts` khoá company_id + grid_key = storageKey của lưới; hidden / col_order / titles / widths / frozen; trigger nhật ký thay đổi; kế tiếp 210).
  Domain `GridLayoutRules` (KeyOk, Normalize — bỏ cột lạ, không ẩn hết, độ rộng 40–1000, khoá ≤ 10). `GridLayoutEndpoints` /grid-layouts GET (mọi người đăng nhập), PUT / DELETE {key} (quản trị).
  Web: lib/gridLayouts (bộ đệm theo đơn vị, applyGridLayout), components/GridLayoutDialog; DataGrid áp cấu hình trước mọi xử lý (cột hiệu lực `columns`), frozen của người dùng null = theo đơn vị.
- Test: GridLayoutTests (1470/1470); t240 bước 23 DONE; ui/erp-251-shot.js (bảng approvals, tự trả mặc định), erp-250 ALL OK; clean về mốc.

## 2026-12-14 — Claude — Nhóm 3 D4: webhook + nhật ký tích hợp
- Migration **208** (`webhooks` + trigger nhật ký thay đổi, `webhook_deliveries` (duy nhất webhook + change_id), `webhook_state` con trỏ theo tx_id, chỉ mục change_log(tx_id), `api_call_log`; kế tiếp 209).
  Con trỏ đọc change_log theo mã giao dịch: chỉ xử lý tx_id < xmin của snapshot (giao dịch đã kết thúc) — giao dịch commit muộn không bị bỏ sót; giao dịch mở lâu làm chậm webhook.
  Domain `WebhookRules` (Events, EventOf, Sign, RetryAfter, Validate). `WebhookEndpoints` /integrations/events, webhooks (CRUD, ping), deliveries (+retry), api-log; `WebhookService` (Dispatch / SendDue / SendOne);
  `ApiCallLogMiddleware` (ngoài ErrorMiddleware). Đơn vị của sự kiện: company_id trong changes → bản ghi hiện tại → biến phiên. data: thêm = giá trị lúc thêm (từ changes), sửa = bản ghi hiện tại, xoá = null.
  JobRegistry thêm `webhooks` (t237 / erp-237 đếm 17 tác vụ). Web IntegrationScreen (sys/integrations).
- Test: WebhookTests (1458/1458); t240 bước 22 (fake_hook.py cổng 2570, khoá ký = biến COMPUTERNAME) DONE; ui/erp-250-shot.js, erp-249, erp-248, erp-237 ALL OK; clean về mốc.
  clean của t240 thêm xoá audit chạy tác vụ webhooks; các dòng audit 'chạy ngay tác vụ nền Gửi webhook' của các lần chạy trước (99347, 99427, 99428, 99507, 99508, 99587, 99588, 99716, 99717) chưa xoá — để người dùng quyết.

## 2026-12-14 — Claude — Nhóm 3 D3: nhắc duyệt quá hạn
- Migration **207** (`approval_reminder_settings` khoá company_id + trigger nhật ký thay đổi; `approval_reminder_log`; hàm `approval_level_since(request)`; kế tiếp 208).
  Domain `ApprovalReminderRules` (Validate, InWindow, ShouldRemind, ShouldEscalate, WaitLabel). `ApprovalReminderEndpoints` /approval-reminders/settings GET / PUT, /run, /log (quản trị);
  `ApprovalReminderService` (khoá advisory, người nhận theo `approval_actor_for` như thư báo chờ duyệt). JobRegistry thêm `approval-reminders` (t237 / erp-237 đếm 16 tác vụ).
  GET /approvals thêm waiting_hours, overdue. Web ApprovalReminderScreen (sys/approval-reminders), cột "Đã chờ" ở Phê duyệt chứng từ.
- Test: ApprovalReminderTests (1435/1435); t240 bước 21 (SMTP giả cổng 2541, người dùng t240d / t240e) DONE; ui/erp-249-shot.js, erp-248, erp-237 ALL OK; clean về mốc.
- Sửa kịch bản: clean của t240 thừa một dấu ngoặc (từ 202) nên không xoá audit vai trò / người dùng / tác vụ — đã sửa, `sql()` in lỗi SQL; erp-237 truyền SQL qua stdin (khôi phục ops_alerts có chữ có dấu bị lỗi).
  Các dòng audit_log sót từ các lần chạy t240 trước (T240XEM / t240a / chạy tác vụ, id 98571–99123) chưa xoá — để người dùng quyết.

## 2026-12-14 — Claude — Nhóm 3 D2: kênh tin nhắn SMS / Zalo ZNS
- Migration **206** (`sms_settings` khoá company_id + trigger nhật ký thay đổi; `sms_log`; kế tiếp 207). `Infrastructure/SmsSender` (NormalizePhone di động VN, Fill mẫu thân JSON, InWindow, Problems, SendAsync ghi sms_log — bỏ qua khi tắt / số sai / vượt giới hạn ngày / ngoài giờ).
  `SmsEndpoints`: /sms/settings GET / PUT, /sms/test, /sms/log (quản trị); `RunDebtAsync` gắn vào DebtReminderService sau nhắc tạm ứng. Web SmsSettingsScreen (sys/sms).
- Test: SmsTests (1411/1411); t240 bước 20 (fake_sms.py cổng 2560 — số đuôi 999 trả lỗi; ZNS dùng token_env COMPUTERNAME); ui/erp-248-shot.js <cid T240> sau t240 run, trước clean — ALL OK; clean về mốc.
- Ghi chú: sau t240 run còn 2 dòng audit_log 'chạy ngay tác vụ nền Nhắc nợ quá hạn (debt-reminders)' (99064, 99065) chưa được clean xoá — chưa xoá tay, để người dùng quyết.

## 2026-12-14 — Claude — Nhóm 3 D1: văn bản pháp luật + soát tham số
- Migration **205** (`legal_documents` dùng chung, số hiệu duy nhất, replaced_by; `legal_param_reviews` khoá param_code; trigger nhật ký thay đổi cả hai; kế tiếp 206).
  Domain `LegalParams` (danh mục tham số có sẵn đọc hằng số: VoucherRules.VatRates, VatReductionRules, TaxDebtRules.LateRatePerDay, EInvoiceRules, EInvoiceRegistrationRules,
  ErrorNoticeRules, RelatedParty.Decree, LoanRules, CashCount.Denominations; Issues; mã tự thêm user.*). `LegalEndpoints`: /legal/documents (GET mọi người đăng nhập; POST / PUT /
  DELETE quản trị — không xoá văn bản đang làm căn cứ), /legal/params (GET, PUT {code}, POST {code}/review, DELETE — quản trị). Không đưa vào Việc cần làm (danh sách đó theo đơn vị).
  Web: LegalScreens (sys/legal-documents, sys/legal-params, nhóm menu "Quy định").
- Test: unit LegalParamsTests — 1397 / 1397; tsc sạch; t247 (mới: văn bản sai 400 ×7, trùng số hiệu, tìm / lọc, tham số có sẵn, giảm thuế GTGT sau 31/12/2026 → cần cập nhật,
  gắn căn cứ / chu kỳ / soát / quá hạn, văn bản bị thay thế, không xoá văn bản đang dùng, mục tự thêm, quyền người thường) DONE + clean; ui/erp-247 (mới) ALL OK.

## 2026-12-14 — Claude — Nhóm 2b: dashboard BI
- Migration **204** (`bi_dashboards`: name duy nhất theo đơn vị, widgets jsonb, role_ids, active, created_by; trigger nhật ký thay đổi; kế tiếp 205). Domain `BiRules`
  (Periods / Range kỳ tương đối, Validate ô: dạng kpi / bar / line / table, chỉ tiêu, chiều — đường cần chiều thời gian, so sánh chỉ ở KPI, top 1–50, lọc, nháp; Args;
  FillMonths). `BiDashboardEndpoints`: /bi-dashboards (GET, GET reports — báo cáo phân tích + tự thiết kế xem được, GET {id}, GET {id}/data?as_of, POST, PUT, DELETE);
  ô KPI cộng nhóm theo tháng để CSDL gom rồi lấy TỔNG CỘNG, so sánh chạy lại kỳ EngineCompare.Period; ô lỗi quyền trả denied, không lộ số. ReportEngineEndpoints.ExecuteAsync → public.
  Web: BiDashboardScreen (danh sách, xem lưới 3 cột: thẻ chỉ số, cột ngang SVG, đường theo tháng có rê chuột + chuyển bảng, hộp thiết kế ô); registry `report/bi`.
- Test: unit BiDashboardTests (kỳ, chuẩn hoá ô, kiểm ô sai, đủ tháng) — 1389 / 1389; tsc sạch; t240 bước 19 (ô sai 400 ×8, t240a không lập được, KPI = tổng doanh thu năm +
  so sánh, cột top 1 + Khác, đường đủ 12 tháng khớp báo cáo theo tháng, ô bảng trên báo cáo tự thiết kế, as_of khác, báo cáo tắt với t240a → ô denied còn ô khác có số, giới hạn
  vai trò, xoá) DONE, clean về mốc; ui/erp-246 (mới, ảnh 246-design / 246-dashboard) / erp-245 / erp-240 / erp-239 ALL OK.

## 2026-12-14 — Claude — Nhóm 2a: báo cáo tự thiết kế (designer)
- Migration **203** (`custom_reports`: source_code, name duy nhất theo đơn vị, definition jsonb, role_ids, active, created_by; trigger nhật ký thay đổi; kế tiếp 204).
  Quyền mới `report.design`. Domain `ReportFormula` (bộ phân tích biểu thức an toàn: số, mã chỉ tiêu cộng của nguồn, + − * /, ngoặc, dấu âm; tối đa 300 ký tự / 50 cấp)
  và `CustomReportRules` (Validate: tên, ≤ 10 cột tự tính mã x1…, kiểu tiền / SL / đơn giá / %, lọc / cột phải có ở nguồn, không lưu so sánh kỳ tự chọn; Build: EngineReport
  `custom/<id>` = nguồn + chỉ tiêu Calc; Args: tham số mặc định). ReportEngineEndpoints tách RunAsync / CheckAsync / XlsxAsync dùng chung; prefs nhận mã custom/<id>
  (chưa chọn → cột của thiết kế). `CustomReportEndpoints`: /custom-reports (GET, GET sources, GET {id}, POST, PUT, DELETE) + /report-engine/custom/{id}/run|check|xlsx —
  quyền theo ReportGate.AccessAsync của nguồn + role_ids; xuất ghi report_usage mã nguồn; không xuất nền. Web: CustomReportsScreen (danh sách, hộp thiết kế, mở báo cáo qua
  ReportEngineScreen với `custom` — ẩn Tệp xuất / Hẹn giờ gửi, thêm nút Danh sách / Sửa thiết kế vào thanh công cụ); registry `report/custom`.
- Test: unit CustomReportTests (công thức đúng / sai / giới hạn, dựng báo cáo, kiểm thiết kế, cột mặc định) — 1378 / 1378; tsc sạch; t240 bước 18 (thiết kế sai 400 ×8,
  t240a không thiết kế được, cột tự tính đúng ở nhóm + tổng, sắp xếp theo x1, cột mặc định, Excel, xuất nền 400, nhật ký xuất mã nguồn, chỉ xem → 403 xuất, giới hạn vai trò,
  tắt → 403, xoá kèm lựa chọn cột) DONE, clean về mốc; ui/erp-245 (mới) ALL OK (ảnh 245-design / 245-report); erp-240 / 241 / 243 / 244 / 239 / 237 OK.

## 2026-12-14 — Claude — Nhóm 1e (d): báo cáo hẹn giờ gửi email
- Migration **202** (`report_schedules`, `report_schedule_runs` — giữ 100 lần gần nhất mỗi lịch; không trigger nhật ký thay đổi vì mỗi lần gửi đổi next / last_run_at — audit
  khi thêm / sửa / xoá; kế tiếp 203). Domain `ReportScheduleRules` (Range theo kỳ, NextRun giờ VN, Validate). `ReportScheduleService`: RunDueAsync (khoá dòng skip locked,
  dời next_run_at trước khi chạy), RunNowAsync; OwnerProblemAsync dựng ClaimsPrincipal từ users / roles → ReportGate.AccessAsync (xem + xuất), phạm vi dữ liệu, đơn vị;
  tệp qua ReportEngineEndpoints.ExportAsync / ExportPdfAsync, giới hạn `ReportSchedule:MaxAttachMB` (10); Mailer kind report-schedule. JobRegistry `report-schedules`
  (1 phút; `ReportSchedule:Enabled=false` tắt). Endpoints /report-schedules (GET ?code ?all, POST, PUT, DELETE, POST {id}/run, GET {id}/runs) — chỉ người lập / quản trị.
  Web: ReportScheduleDialog (request = query của lần Xem bỏ from / to + cột + subtitle_suffix). TodoDigest.Vn → internal.
- Test: unit +4 nhóm (ReportScheduleTests: kỳ, lần gửi kế tiếp, kiểm dữ liệu, thân xuất) — 1353 / 1353; tsc sạch; t240 bước 17 (SMTP giả cổng 2540: lịch sai 400 ×6,
  gửi ngay 2 thư + Excel đúng tháng trước, tác vụ nền gửi lịch đến hạn rồi dời, người khác 403, t240a mất quyền xuất → tạm dừng, thư chưa bật → lỗi) DONE, clean;
  ui/erp-244 (mới) / erp-243 / erp-241 / erp-240 ALL OK; t237 / erp-237 đếm 15 tác vụ OK.

## 2026-12-14 — Claude — Nhóm 1e (c): dọn report_usage theo thời hạn
- Migration **201** (`report_center_options` id = 1, usage_keep_months 0–120, trigger nhật ký thay đổi; kế tiếp 202). GET / PUT /admin/report-center/options,
  POST /options/purge (quản trị, audit). `ReportCenterEndpoints.PurgeUsageAsync` (lô 10.000) + JobRegistry `report-usage-purge` (6 giờ). Nhãn nhật ký thay đổi cho
  report_settings / report_center_options (quyền SysAdmin). Web: dải "Giữ nhật ký" ở tab Nhật ký. t237 / erp-237 đếm thêm report-export-purge (197, trước đó quên)
  và report-usage-purge → 14 tác vụ.
- Test: unit +5 (Usage_keep_months) — 1340 / 1340; tsc sạch; t239 bước 8 (mặc định giữ mãi, 121 → 400, người thường 403, 1 tháng → Dọn ngay xoá dòng 2 tháng
  trước của đơn vị thử, giữ dòng mới — chỉ khi CSDL không có dòng cũ hơn 1 tháng; trả 0, clean đưa cấu hình về như cũ) DONE, clean; t237 run / clean xong;
  ui/erp-239 / erp-237 ALL OK.

## 2026-12-14 — Claude — Nhóm 1e (b): quyền báo cáo theo người dùng
- Migration **200** (`report_settings.user_ids int[]`; kế tiếp 201). ReportSetting / ReportSettingInput thêm UserIds; Evaluate(…, userId): role_ids hoặc user_ids khác null → cần
  thuộc vai trò hoặc có trong user_ids; Validate kiểm người dùng thuộc đơn vị (không gồm quản trị), danh sách rỗng không kèm vai trò = không giới hạn. GET /admin/report-center
  trả user_ids + users (người dùng của đơn vị). Web: hộp sửa có danh sách người dùng (tìm, chọn), bảng hiện "Người dùng: …".
- Test: unit +1 (Per_user_grant) — 1335 / 1335; tsc sạch; t239 bước 2b (cấp riêng U2 + vai trò, chỉ người U2 → U1 bị chặn, admin không chọn được → 400) DONE, clean;
  ui/erp-239 (chọn người dùng, lưu, bảng hiện tên) ALL OK.

## 2026-12-14 — Claude — Nhóm 1e (a): ẩn nút xuất riêng theo "chỉ xem"
- Web: `components/ExportOnly.tsx` (useReports + exportBlocked(màn đang mở)) bọc nút gọi đường dẫn xuất riêng trong danh mục (financial pdf / xlsx, vat-return / excise xml,
  cit-annual / rpt declaration export, no-invoice-purchases pdf, debt-confirmation pdf-batch, pit-certificate, warranty-pdf). Máy chủ vẫn chặn 403 như cũ. Không migration.
- Test: tsc sạch; ui/erp-239 thêm gl/fs-b01 + tax/vat-return chỉ xem (ẩn Excel / In (PDF), ẩn Xuất XML, giữ Bảng kê bán ra) ALL OK.

## 2026-12-14 — Claude — Nhóm 1d: nháp cho Nhập – xuất kho phân tích
- Nguồn kho thêm nhánh `union all` từ trade_lines của chứng từ nháp khi @draft: kho xuất / nhập theo StockMove của loại chứng từ (Out + Transfer: warehouse_id xuất;
  In: warehouse_id nhập; Transfer: to_warehouse_id nhập), qty = quantity, giá trị = cost_amount; bỏ dịch vụ, price_only (giảm giá hàng bán), dòng HD lập từ phiếu giao;
  CP (chi phí mua) không đổi số lượng — không vào. DraftOption = true. Không migration.
- Test: unit 1334 / 1334 (DraftOption ↔ @draft); t240 bước 3 (gồm nháp: H1 nhập 113, giá trị + cost_amount MH nháp; H2 xuất + 5; lọc H2 không có nhập nháp)
  DONE, clean; ui/erp-241 / erp-240 ALL OK; erp-243 lần đầu trượt bước "việc lỗi → thông báo lỗi" (chờ 4,5 s theo nhịp hỏi), chạy lại ALL OK.

## 2026-12-14 — Claude — Nhóm 1c: đối chiếu TSCĐ ↔ 211/214, doanh số ↔ 511
- EngineCheck.AssetGl (1024) / RevenueGl (2048); `AssetExtraEndpoints.GlGapsAsync(conn, cid, to)` — TSCĐ (kind fixed) qua ValueAt (đánh giá lại, ghi giảm) theo asset_account /
  dep_account so với opening_balances + ledger_entries `^(211|212|213|214|217)` (214 lấy Có − Nợ); TSCĐ luôn có TK hao mòn (bắt buộc khi lưu) nên không cần quy ước TK trống.
  Doanh thu: trade_lines HD − TL đã ghi sổ theo ngày chứng từ so với ledger 511 (Có − Nợ) − 521 (Nợ − Có), bỏ KC; có điều kiện lọc thì bỏ. Mục asset-gl (warn,
  route assets/register), revenue-gl (info, gl/account-ledger). Không migration.
- Test: unit +1 (Check_asset_and_revenue_reconciliation) — 1334 / 1334; t240 11e (TS240 + TS240B chưa ghi tăng → 2112 lệch 240tr, 2141 khớp; PK Nợ 2112 / Có 4111 → khớp;
  PK Có 5113 500.000 → lưu ý chênh −500.000; lọc KH01 → không; xoá phiếu → như cũ) DONE, clean; ui/erp-241 / erp-243 / erp-240 ALL OK.

## 2026-12-14 — Claude — Nhóm 1b: kiểm tra trước khi xuất theo điều kiện lọc
- `ReportEngineRules.CheckFilters(r, fv)` → điều kiện chứng từ (partner: v.partner_id hoặc dòng hạch toán; item / warehouse / job / account: exists trade_lines /
  voucher_lines) + điều kiện dòng kho (item, warehouse) + tham số @c_<mã>; lọc dạng chọn bỏ qua. /check đọc f_<mã> như /run (kiểm hợp lệ qua Validate, 400 khi sai);
  CheckFactsAsync áp cho nháp / cost-recalc / tồn âm; EngineCheckFacts.Filtered → tiêu đề nháp ghi "(theo điều kiện lọc)". Web gửi f_* của lần Xem.
- Test: unit +1 (Check_filters_follow_report_filters) — 1333 / 1333; tsc sạch; t240 11e (lọc KH01 / KH02 / H1 / H2, giá trị lọc sai 400) DONE, clean;
  ui/erp-241 / erp-243 ALL OK.

## 2026-12-14 — Claude — Nhóm 1a: CSV kiểu Excel tiếng Việt
- Người dùng: "làm tiếp. 1 tới 4 cho xong rồi báo nhé" (nhóm 1 việc nhỏ báo cáo, 2 thiết kế mẫu / BI, 3 D1–D7, 4 mở rộng hệ thống) — làm lần lượt, mỗi việc một commit.
- `ReportEngineCsv.CsvStyle` (standard | excel-vn: dấu ;, dấu phẩy thập phân, dd/MM/yyyy); Field / Num / Text / WriteTable / StreamFlatAsync nhận kiểu; thân xuất `csv_style`
  (lạ → 400 lúc đưa vào hàng chờ). Web: nút CSV thành menu 2 kiểu, nhớ localStorage `erp.engine.csvStyle`. Không migration.
- Test: unit mở rộng Csv_fields_and_columns — 1332 / 1332; tsc sạch; t240 (CSV excel-vn: tiêu đề `Ngày;Doanh thu thuần`, ngày dd/MM, TỔNG CỘNG; kiểu lạ 400; cuối run xoá
  việc xuất của đơn vị) DONE, clean; ui/erp-243 (menu kiểu CSV, tệp Excel tiếng Việt, nhớ lựa chọn) / erp-241 / erp-240 ALL OK.

## 2026-12-14 — Claude — Báo cáo phân tích: PDF nhiều tệp cho bảng lớn (động cơ báo cáo, đợt 3 phần 18)
- Người dùng: "làm tiếp" → mục đã đề xuất. Migration **199** (ràng buộc `report_exports.file_ext` thêm pdf; kế tiếp 200).
- API: `format: "pdf"` (chỉ xuất nền). `ReportExportRules.Format / Parts / PartName / PartSubtitle`; `ExportPdfAsync` — chạy như Excel, chia phần PdfRowsPerFile (mặc định
  10.000 = Pdf.MaxRows), quá PdfMaxFiles (50) → lỗi; 1 phần → .pdf, nhiều → zip ghi dần từng tệp. Worker chọn theo request.format (Task.Run cho PDF); danh sách trả
  format theo request. Định dạng lạ → 400 "chỉ là xlsx, csv hoặc pdf".
- Web: PDF khi màn hình bị cắt hoặc quá 10.000 dòng → xuất nền nhiều tệp (máy chủ tắt xuất nền thì báo như cũ).
- Test: unit +1 (Report_export_pdf_parts_and_format) + cấu hình — 1332 / 1332; tsc sạch; t240 bước 16 (PDF một phần .pdf, %PDF, không nền / định dạng lạ 400; sửa bước 15
  dùng định dạng lạ "xls") — DONE, clean (mốc `1 1088996989643.00/818 2 5 0`, report_exports 0); `tests/load/engine_pdf.py` mới (erp_load, API 5192, pypdf): doanh số
  03/2025 từng dòng 22.026 dòng → zip 3 tệp (295 / 295 / 60 trang, "Phần i / 3", TỔNG CỘNG chỉ ở phần cuối), 9,1 s, 4,5 MB — ALL OK; API với
  ReportExport__PdfMaxFiles=2 → lỗi vượt số tệp — ALL OK; ui/erp-243-shot.js thêm bước PDF (tự tải .pdf) ALL OK; erp-241 ALL OK.

## 2026-12-14 — Claude — Báo cáo phân tích: xuất CSV không giới hạn dòng (động cơ báo cáo, đợt 3 phần 17)
- Người dùng: "làm tiếp" → mục đã đề xuất. Migration **198** `report_exports.file_ext` (xlsx | csv | zip; kế tiếp 199).
- API: POST /report-engine/<mã>/xlsx `format: "csv"` (chỉ xuất nền — không kèm background → 400; định dạng khác → 400). `ReportEngineCsv` (mới): Field / Text / Num
  (RFC 4180, chặn công thức), FlatColumns, Streamable, StreamFlatAsync (đọc luồng BuildSql detail tới CsvMaxRows, cộng dồn TỔNG CỘNG, quá → lỗi), WriteTable (bảng như Excel
  + "Loại dòng", nhãn bỏ thụt lề), Pack (zip khi > CsvZipAboveMB). `ExportCsvAsync` ghi tệp tạm rồi xoá; worker chọn theo file_ext, ghi lại đuôi (zip); danh sách trả
  file_name có đuôi + format; tải với content-type theo đuôi. Cấu hình ReportExport:CsvMaxRows (5.000.000), CsvZipAboveMB (20).
- Web: nút **CSV** (khi background_export) → kiểm tra trước khi xuất → queueExport format csv với cột đang hiện.
- Test: unit +2 (Csv_fields_and_columns, Csv_pack_zips_above_threshold) + cấu hình — 1331 / 1331; tsc sạch; t240 bước 15 (CSV từng dòng = /run, BOM, ngày, TỔNG CỘNG = cộng dòng;
  cộng nhóm + chi tiết có Loại dòng; mã cột lạ → lỗi việc; không nền / định dạng sai → 400) — DONE, clean (mốc `1 1088996989643.00/818 2 5 0`, report_exports 0);
  `tests/load/engine_csv.py` mới (erp_load, API 5192): doanh số 2025 từng dòng 261.333 dòng + TỔNG CỘNG = bản cộng theo mặt hàng, 3,2 s, 28,3 MB → zip 4,5 MB, API ~200 MB
  bộ nhớ — ALL OK; chạy lại API với ReportExport__CsvMaxRows=100000 → việc báo lỗi vượt giới hạn — ALL OK (erp_load được áp migration 196–198 khi API tải khởi động);
  ui/erp-243-shot.js thêm nút CSV (qua hộp kiểm tra, tự tải .csv có BOM, có trong Tệp xuất) ALL OK; erp-240 / erp-241 ALL OK.

## 2026-12-14 — Claude — Báo cáo phân tích: xuất nền bảng lớn + báo khi xong (động cơ báo cáo, đợt 3 phần 16)
- Người dùng: "làm tiếp" → mục đã đề xuất. Migration **197** `report_exports` (company / user on delete cascade, request jsonb, status queued|running|done|error|cancelled,
  content bytea; kế tiếp 198).
- API: POST /report-engine/<mã>/xlsx `background: true` → kiểm tham số ngay (ValidateArgs), giới hạn việc đang chờ / chạy của người dùng (429), ghi hàng chờ, trả id;
  /run trả `background_export`. Tách `ExportAsync(db, r, companyId, body)` dùng chung xuất ngay / nền (ExecuteAsync nhận companyId thay HttpContext).
  ReportExportQueue (cấu hình ReportExport:Workers / KeepHours / TimeoutMinutes / MaxActivePerUser) + ReportExportWorker (BackgroundService, SKIP LOCKED, quá hạn / huỷ,
  máy chủ dừng → trả về hàng chờ). GET /report-engine/exports, GET /exports/{id}/file (chủ việc + đơn vị, xét lại quyền xuất 403), DELETE /exports/{id} (huỷ / xoá).
  JobRegistry `report-export-purge` mỗi 30 phút: việc chạy quá TimeoutMinutes + 5 → lỗi, tệp quá KeepHours → xoá.
- Web: lib/exportJobs.ts (queueExport, useExportWatcher ở Shell — thẻ đưa việc vào tự tải tệp + thông báo, theo đơn vị đang chọn), ReportEngineScreen: Excel khi bị cắt
  → xuất nền (máy chủ tắt xuất nền thì xuất ngay như cũ), nút + hộp **Tệp xuất**. deploy/README ghi biến cấu hình.
- Test: unit +1 (Report_export_options_and_file_name) + đăng ký tác vụ — 1329 / 1329; tsc sạch; t240 bước 14 (tệp nền = xuất ngay, nhật ký xuất, lỗi cột ghi vào việc,
  409 khi chưa xong, 400 tham số sai, người khác 404, bỏ quyền xuất 403, giới hạn 3 việc 429, huỷ / xoá, dọn quá hạn / quá thời gian qua Chạy ngay) — DONE, clean
  (mốc `1 1088996989643.00/818 2 5 0`, report_exports 0 dòng); ui/erp-243-shot.js mới (tự tải + thông báo, việc lỗi, hộp Tệp xuất, Tải về, Xoá — ảnh 243-done-toast /
  243-files) ALL OK; ui/erp-240 / erp-241 ALL OK.

## 2026-12-14 — Claude — Báo cáo phân tích: mẫu điều kiện lọc lưu kèm lựa chọn cột (động cơ báo cáo, đợt 3 phần 15)
- Người dùng: "làm tiếp" → mục đã đề xuất. Không migration (payload mẫu là JSON tự do; kế tiếp vẫn 197), không đổi máy chủ.
- ReportFrame: `PRESET_EXTRA = '_cols'`, `splitPreset`, prop `presetExtra { get, apply, label }` — lưu mẫu thêm `_cols`; áp mẫu (menu / takePreset từ Trung tâm
  báo cáo) tách `_cols` khỏi params rồi gọi apply; mẫu có phần kèm ghi nhãn. ReportEngineScreen: apply = saveCols (lọc mã kiểu chuỗi, PUT theo tài khoản);
  cờ `colsFromPreset` để hiệu ứng nạp cột khi gắn màn (chạy sau khung con) không nạp đè cột của mẫu.
- Test: tsc sạch; ui/erp-240-shot.js thêm bước mẫu kèm cột (lưu mẫu, Mặc định, áp từ menu, mở qua Trung tâm báo cáo — áp điều kiện + cột, mã lạ bỏ qua; mở lại giữ
  cột; mẫu cũ không kèm cột giữ cột đang dùng; xoá mẫu thử — đơn vị 1 không còn mẫu / lựa chọn cột của admin; ảnh 240-preset-cols) ALL OK; ui/erp-239-shot.js ALL OK.
  dotnet test không chạy lại (không đổi C#; lần trước 1328 / 1328).

## 2026-12-14 — Claude — Báo cáo phân tích: lưu lựa chọn cột theo tài khoản (động cơ báo cáo, đợt 3 phần 14)
- Người dùng: "làm tiếp" → mục đã đề xuất. Migration **196** `report_column_prefs` (user_id → users on delete cascade, report_code, hidden / col_order text[]; kế tiếp 197).
- Domain: `ReportEngineRules.ColumnPrefs(r, hidden, order)` — giữ mã chỉ tiêu / cột chi tiết của báo cáo, bỏ mã lạ / trùng / null, tối đa 200; ẩn hết chỉ tiêu → 400.
- API: GET / PUT / DELETE `/report-engine/prefs?code=` (GET null khi chưa lưu; PUT rỗng = xoá; mã báo cáo lạ → 404). Không khai ReportCatalog — thiết lập cá nhân.
- Web: tải lựa chọn từ máy chủ khi mở báo cáo (bản đệm trên máy theo người dùng để hiện ngay; người dùng đổi cột trong lúc chờ thì giữ lựa chọn mới),
  lưu mỗi lần đổi, Mặc định = DELETE; khoá cũ trên máy đẩy lên một lần rồi bỏ; lỗi lưu báo toast.
- Test: unit +1 (Column_prefs_keep_known_codes) — 1328 / 1328; tsc sạch; t240 bước 13 (người dùng t240a: null → lưu, bỏ mã lạ, đọc lại, admin không thấy, ẩn hết 400,
  mã lạ 404, lỗi không đè, rỗng → xoá, DELETE) — DONE, clean (mốc `1 1088996989643.00/818 2 5 0`, report_column_prefs 0 dòng); ui/erp-240-shot.js (phiên trình duyệt
  thứ hai = máy khác giữ lựa chọn, Mặc định, chuyển khoá cũ trên máy) ALL OK; ui/erp-241-shot.js ALL OK.

## 2026-12-14 — Claude — Báo cáo phân tích: so sánh kỳ khi cộng nhóm theo tháng (động cơ báo cáo, đợt 3 phần 13)
- Người dùng: "làm tiếp" → mục đã đề xuất (khớp tháng giữa hai năm). Không migration (kế tiếp vẫn 196).
- Domain: `CompareMonthShift(q)` = 12 với cùng kỳ năm trước (kể cả 29/02), chênh tháng khi kỳ so sánh bắt đầu cùng ngày trong tháng (kỳ trước của tháng / quý trọn,
  kỳ tự chọn), không thì null; EngineCompare.MonthShift. Validate: chiều tháng (Time) chỉ chặn khi không có số tháng chênh. `ShiftMonths(leaves, cấp 1, cấp 2, n)`
  dời khoá "YYYY-MM" + nhãn "Tháng MM/YYYY" của dòng lá kỳ so sánh trước Merge (khoá sai dạng / trống giữ nguyên).
- ExecuteAsync dời tháng kỳ so sánh khi cộng nhóm theo tháng. Web: bỏ chặn so sánh khi cộng nhóm theo tháng.
- Test: unit +1 (Compare_by_month_shifts_keys), sửa Validate_compare — 1327 / 1327; tsc sạch; t240 bước 11c (tháng 01–03/2026 so 12/2025–02/2026: tháng 3 ↔ tháng 2,
  nhãn theo kỳ này; theo tháng cùng kỳ năm trước được; kỳ bắt đầu 15/01 → 400) — 240 OK, DONE, clean (mốc `1 1088996989643.00/818 2 5 0`); ui/erp-240-shot.js thêm bước
  theo tháng (đơn vị 1: 12 tháng 2026 đều có số 2025, ảnh 240-sales-compare-month) ALL OK.

## 2026-12-14 — Claude — Báo cáo phân tích: so sánh nhiều chỉ tiêu một lúc (động cơ báo cáo, đợt 3 phần 12)
- Người dùng: "làm tiếp" → mục đã đề xuất. Không migration (kế tiếp vẫn 196).
- Tham số cmp_measure nhận danh sách mã cách dấu phẩy (thứ tự chọn); kiểm lạ / trùng / rỗng. EngineCompare.Measures (mảng); mã cột: chỉ tiêu đầu giữ cmp / cmp_diff /
  cmp_pct (tương thích mẫu, cột, sắp đã lưu và kịch bản cũ), chỉ tiêu sau `cmp.<mã>`, `cmp_diff.<mã>`, `cmp_pct.<mã>` (EngineCompare.Code). CompareColumnGroups trả cột
  theo chỉ tiêu; tên chênh lệch / % ghi kèm chỉ tiêu khi > 1 chỉ tiêu (EngineCompare.InText: hạ chữ đầu, giữ viết tắt "SL"). Build tính từng chỉ tiêu.
- /run: compare thêm measures, columns có measure. Excel máy chủ: cột so sánh sau từng chỉ tiêu, mã cột hợp lệ gồm cột so sánh đang có.
- Web: MeasurePicker (nút tóm tắt "Doanh thu thuần (+1)" + danh sách ô tích, giữ thứ tự chọn, còn ít nhất một); tùy chọn Sắp theo dựng từ cột so sánh; cột so sánh đặt
  theo `columns[].measure`.
- Test: unit +1 (Compare_several_measures) — 1326 / 1326; tsc sạch; t240 bước 11c (2 chỉ tiêu: mã cột + số khớp so sánh từng chỉ tiêu, sắp theo cmp_diff.value_out, 3 tham
  số sai → 400) + 11d (Excel 2 chỉ tiêu) — 235 OK, DONE; ui/erp-240-shot.js chọn chỉ tiêu bằng ô tích + bước 2 chỉ tiêu (ảnh 240-sales-compare-multi) ALL OK;
  ui/erp-241-shot.js ALL OK; clean (mốc `1 1088996989643.00/818 2 5 0`).

## 2026-12-14 — Claude — Báo cáo phân tích: "Không hỏi lại" cảnh báo khi xuất trong phiên (động cơ báo cáo, đợt 3 phần 11)
- Người dùng: "làm tiếp" → mục cuối của "kiểm tra dữ liệu còn có thể" (TODO_AI.md). Chỉ web, không đổi API / CSDL.
- `ReportEngineScreen`: sessionStorage `erp.engine.ack` = { s: 16 ký tự cuối token + đơn vị, r: { mã báo cáo: [khoá mục cảnh báo đã chấp nhận] } } — khác phiên đăng nhập / đơn
  vị thì bỏ. doExport: mọi khoá warn / high đã chấp nhận → xuất thẳng + toast nhắc; có khoá mới → hỏi. CheckDialog: ô "Không hỏi lại…" (chỉ khi có cảnh báo, nhớ thêm vào
  khoá cũ), ở chế độ Kiểm tra hiện "Đã chọn không hỏi lại k loại…" + nút "Hỏi lại khi xuất" (xoá của báo cáo đó).
- Test: tsc sạch; ui/erp-241-shot.js <cid T240> thêm bước (đánh dấu + Vẫn xuất → tải lại trang → Excel xuất thẳng có nhắc; Kiểm tra ghi đã chọn; Hỏi lại khi xuất → hỏi lại;
  ảnh 241-dont-ask) ALL OK sau t240 run (DONE), rồi clean (mốc `1 1088996989643.00/818 2 5 0`). Không đổi máy chủ nên không chạy lại dotnet test (1325 / 1325).

## 2026-12-14 — Claude — Báo cáo phân tích: đối chiếu sổ cái khi kiểm tra trước khi xuất (động cơ báo cáo, đợt 3 phần 10)
- Người dùng: "làm tiếp" → mục "đối chiếu tổng báo cáo với sổ cái" (TODO_AI.md). Không migration (kế tiếp vẫn 196).
- Chọn phạm vi: chỉ dùng lại hai phép đối chiếu đã có của kiểm tra khoá sổ (không đặt quy tắc mới) — kho ↔ TK 15x tại đến ngày (như S11-DN), công nợ thiếu đối tượng
  trong kỳ. Không đối chiếu doanh số ↔ 511 (511 còn ghi từ phiếu thu / phiếu kế toán — lệch là bình thường), chưa làm TSCĐ ↔ 211 / 214 (TK hao mòn để trống) — ghi
  TODO_AI.md.
- `PeriodCloseCheckEndpoints`: tách `StockGapsAsync(conn, cid, đến)` và `PartnerMissingAsync(conn, cid, từ, đến)` (theo TK: số dòng, tổng Nợ + Có); kiểm tra khoá sổ
  dùng lại (partnerGapEntries = tổng số dòng) — truy vấn không đổi.
- Domain: EngineCheck StockGl (256), PartnerGl (512); EnginePartnerGap; facts StockGaps / PartnerGaps; mục "stock-gl" (warn, route inventory/stock-by-account) và
  "partner-gl" (warn, route gl/summary-partner). Khai: Nhập xuất tồn phân tích + StockGl, Phát sinh công nợ phân tích + PartnerGl.
- Test: unit +1 (Check_ledger_reconciliation) — 1325 / 1325; t240 bước 11e thêm (ban đầu khớp; PK Nợ 1561 / Có 331 ngày 10/05 rồi bỏ đối tượng dòng 331 bằng SQL — phần mềm
  bắt chọn đối tượng nên dòng thiếu chỉ có từ dữ liệu cũ → kho lệch -700.000 TK 1561, đến 30/04 khớp; 1 dòng công nợ thiếu đối tượng, tháng 6 không báo) — 226 OK, DONE,
  clean (mốc `1 1088996989643.00/818 2 5 0`); hồi quy kiểm tra khoá sổ t087 — 69 OK, DONE, clean.

## 2026-12-14 — Claude — Báo cáo phân tích: khấu hao / phân bổ đã trích nhưng chưa cập nhật (động cơ báo cáo, đợt 3 phần 9)
- Người dùng: "làm tiếp" → mục vừa ghi ở TODO_AI.md (lần trích đã cũ). Không migration (kế tiếp vẫn 196).
- `PeriodEndService.StaleMonthsAsync(cid, job, từ, đến)`: các tháng có period_jobs trong khoảng, tính lại PreviewCore (rollback) và so chữ ký bút toán `detail.sig`
  (không có sig thì so tổng tiền) — đúng logic "cần chạy lại" của màn Thực hiện cuối kỳ.
- Domain: EngineCheckFacts thêm DepStale / AllocStale; Check thêm mục "depreciation-stale" / "allocation-stale" (warn, route gl/period-end) sau mục chưa chạy.
- /check nhận PeriodEndService; CheckFactsAsync (tham số pe tuỳ chọn) dùng cùng phạm vi tháng: FromStart → từ ngày bắt đầu dùng, còn lại từ tháng của từ ngày.
- Test: unit mở rộng Check_depreciation_and_allocation_not_run — 1324 / 1324; t240 bước 11e thêm (chưa đổi → không báo; thêm TSCĐ TS240B từ 01/01 sau khi trích 1–3 →
  TSCĐ báo 3 tháng cũ, chi phí tháng 2 báo 1; trích lại tháng 3 → còn 01, 02) — 211 OK, DONE, clean (mốc `1 1088996989643.00/818 2 5 0`). Đo đơn vị 1 (23 tháng đã trích
  01/2025–11/2026): kiểm tra TSCĐ 0,03 giây, không báo cũ.

## 2026-12-14 — Claude — Báo cáo phân tích: cảnh báo tháng chưa trích khấu hao / chưa phân bổ CCDC (động cơ báo cáo, đợt 3 phần 8)
- Người dùng: "làm tiếp" → mục kế tiếp của "kiểm tra dữ liệu còn có thể" (TODO_AI.md). Không migration (kế tiếp vẫn 196).
- Domain: EngineCheck thêm Depreciation (32), Allocation (64), FromStart (128); EngineCheckFacts thêm DepMissing / AllocMissing (tuỳ chọn); Check thêm mục
  "depreciation" / "allocation" (warn, route gl/period-end, liệt kê tối đa 6 tháng — hàm Months dùng chung với kỳ chưa khoá).
- CheckFactsAsync: tháng (từ max(từ ngày, ngày bắt đầu dùng) hoặc ngày bắt đầu dùng nếu FromStart, đến tháng của đến ngày) đã kết thúc theo giờ VN, không có dòng
  period_jobs của job, và có tài sản cùng loại (fixed / tool) đang dùng trong tháng chưa trích hết đầu tháng (nguyên giá > hao mòn đầu kỳ + dòng khấu hao trước tháng).
- Khai: TSCĐ phân tích = Depreciation | FromStart | Periods; Chi phí phân tích, Lãi lỗ vụ việc phân tích thêm Depreciation | Allocation.
- Test: unit +1 (Check_depreciation_and_allocation_not_run) — 1324 / 1324; t240 bước 11e thêm (TSCĐ + CCDC từ 01/01/2026 → TSCĐ 11 tháng chưa trích (tính theo ngày
  hôm nay); trích tháng 1–3 → xem tháng 6 còn 04–06; chi phí quý 1 chỉ cảnh báo CCDC 3 tháng; tháng 4 mỗi loại 1 tháng; doanh số không khai; kỳ so sánh 2025 không
  cảnh báo) — 201 OK, DONE, clean (mốc `1 1088996989643.00/818 2 5 0`). Không đổi web (hộp Kiểm tra hiện mục chung).

## 2026-12-14 — Claude — Báo cáo phân tích: kiểm tra trước khi xuất xét cả kỳ so sánh (động cơ báo cáo, đợt 3 phần 7)
- Người dùng: "làm tiếp kiểm tra trước khi xuất cho cả kỳ so sánh". Không migration (kế tiếp vẫn 196).
- Domain: tách `ReportEngineRules.ComparePeriod(q)` (kiểm kiểu kỳ + ngày kỳ tự chọn, trả kỳ so sánh) — Validate / Compare dùng lại; `Check(r, f, cmp)` ghép mục của kỳ
  so sánh (khoá "cmp-…", tên thêm "(kỳ so sánh dd/MM/yyyy – dd/MM/yyyy)", chỉ mục có vấn đề) sau mục kỳ chính; hai kỳ đều sạch → một mục ok ghi "Đã xét cả kỳ so sánh …".
  Hai kỳ chồng nhau thì vấn đề phần chung hiện ở cả hai (mỗi mục ghi rõ kỳ).
- Endpoint /check nhận compare / cmp_from / cmp_to (không cần chỉ tiêu, cộng nhóm), đọc số liệu kiểm tra riêng cho kỳ so sánh cùng tuỳ chọn nháp.
- Web checkData gửi kèm tham số so sánh của lần Xem gần nhất.
- Test: unit +1 (Check_covers_compare_period) — 1323 / 1323; tsc sạch; t240 bước 11e thêm (tháng 4 so với cả năm 2026 → cmp-drafts cảnh báo; đơn hàng cùng kỳ năm trước
  → ok ghi đã xét kỳ so sánh; 2 tham số sai → 400) — 184 OK, DONE; ui/erp-241-shot.js <cid T240> thêm bước so sánh kỳ tự chọn (ảnh 241-check-compare) ALL OK; clean
  (mốc `1 1088996989643.00/818 2 5 0`).

## 2026-12-14 — Claude — Báo cáo phân tích: so sánh với kỳ tự chọn (động cơ báo cáo, đợt 3 phần 6)
- Người dùng: "làm tiếp" → mục tự quyết được tiếp theo của "động cơ còn có thể" (TODO_AI.md): kỳ so sánh tự chọn. Không migration (kế tiếp vẫn 196).
- Domain: EngineRequest thêm CompareFrom / CompareTo; Compare = "custom" cần đủ hai ngày, từ ≤ đến; ngày kỳ so sánh gửi kèm prev / year hoặc không chọn kỳ → 400.
  `EngineCompare.Label` ("Kỳ so sánh" cho custom) dùng chung cho nhãn cột. Kỳ so sánh được chồng / khác độ dài kỳ chính (người dùng chọn).
- Endpoint: ParseRequest đọc cmp_from / cmp_to (run và POST xlsx cùng đường).
- Web: tuỳ chọn "Kỳ tự chọn" + hai ô ngày "So sánh từ / đến" (lần đầu gợi ý cùng kỳ năm trước, 29/02 → 28/02); tiêu đề phụ "So sánh với kỳ dd/MM/yyyy – dd/MM/yyyy".
- Test: unit +1 (Compare_custom_period) — 1322 / 1322; tsc sạch; t240 bước 11c thêm kỳ tự chọn (tháng 3 so với quý 1 = chạy riêng quý 1, 4 tham số sai → 400) + 11d Excel máy
  chủ có cột "SL nhập kỳ so sánh" — 178 OK, DONE, clean (mốc `1 1088996989643.00/818 2 5 0`); ui/erp-240-shot.js thêm bước kỳ tự chọn (ảnh 240-sales-compare-custom) ALL OK.
- Chưa làm: kiểm tra trước khi xuất chỉ xét kỳ chính, chưa xét kỳ so sánh (ghi TODO_AI.md).

## 2026-12-14 — Claude — Nhóm báo cáo trong menu: xổ ra báo cáo con
- Người dùng: "có, cho mỗi nhóm xổ ra danh sách báo cáo con". Chỉ web (Shell.tsx, app.css), không đổi API / CSDL.
- `Shell`: nhóm menu "Nhóm báo cáo" vẽ riêng — mỗi nhóm một dòng `.side-rep-head` gồm nút xổ / thu gọn (aria-label "Xổ ra <tên>" / "Thu gọn <tên>") + liên kết trang nhóm có
  số báo cáo xem được; xổ ra liệt kê `screens` cùng phân hệ có reportMeta.can_view (cây cấp 2). Trạng thái xổ lưu localStorage `erp.side.repOpen`, mặc định thu gọn.
- Đồng bộ phân hệ menu: đang ở Báo cáo mà mở một báo cáo xem được thì giữ menu Báo cáo và tự xổ nhóm của báo cáo đó (chỉ khi đang ở Báo cáo — mở từ phân hệ khác không
  đổi). `SideLink` thêm `count`.
- Test: tsc sạch; ui/erp-242-shot.js thêm bước (mặc định thu gọn, có số báo cáo, xổ Bán hàng 9 báo cáo con, bấm Sổ chi tiết bán hàng → mở #/sales/register, menu vẫn Báo
  cáo + tô báo cáo, thu gọn lại; ảnh 242-expand) ALL OK; hồi quy ui/erp-239-shot.js, ui/erp-240-shot.js ALL OK (403 /api/todo ở 239 có sẵn). Không đổi máy chủ nên không chạy
  lại dotnet test (lần trước 1321 / 1321).

## 2026-12-14 — Claude — Nhóm báo cáo trong menu phân hệ Báo cáo
- Người dùng: "ở trung tâm báo cáo, mình muốn nhóm báo cáo nằm trong menu luôn". Chỉ web, không đổi API / CSDL.
- `registry.tsx`: ScreenDef thêm `icon` (tuỳ chọn); `REPORT_GROUP_PREFIX = 'report/group/'`; chèn ngay sau `report/center` một mục mỗi phân hệ (trừ Hay dùng, Báo cáo) — module
  report, nhóm menu "Nhóm báo cáo", tên + biểu tượng của phân hệ, render `<ReportCenterScreen module=…>`. Mục dựng bằng code nên không vào kiểm tra danh mục ↔ registry
  (ReportCenterTests đọc dòng khai báo chữ).
- `Shell.visibleScreens`: mục nhóm chỉ hiện khi phân hệ có ≥ 1 báo cáo xem được (reportMeta.can_view sau lọc quyền / tắt); người bị giới hạn phạm vi dữ liệu cũng có mục nhóm
  (vẫn chỉ hiện khi có báo cáo). `screenIcon` dùng `icon` riêng nếu có (cloneElement theo cỡ).
- `ReportCenterScreen`: nhận `module` (mở sẵn tab Tất cả lọc phân hệ); thẻ nhóm ở trang đầu → điều hướng tới mục menu; đang ở mục nhóm thì ô Phân hệ điều hướng (rỗng → Trung tâm).
- Test: tsc sạch; mới ui/erp-242-shot.js (đơn vị 1, chỉ đọc: 15 nhóm = thẻ trang đầu, thứ tự menu, bấm Bán hàng → chỉ báo cáo bán hàng + tô menu + thanh đường dẫn, ô Phân hệ → Mua
  hàng, thẻ Tồn kho → mục menu, Ctrl K thấy nhóm Thuế; ảnh 242-menu / 242-sales) ALL OK; hồi quy ui/erp-239-shot.js ALL OK (403 /api/todo có sẵn). Không đổi máy chủ nên
  không chạy lại dotnet test (lần trước 1321 / 1321).

## 2026-12-14 — Claude — Báo cáo phân tích: kiểm tra dữ liệu trước khi xuất (động cơ báo cáo, đợt 3 phần 5)
- Người dùng: "làm tiếp kiểm tra dữ liệu trước khi xuất". Không migration (kế tiếp vẫn 196).
- Domain: `EngineCheck` (cờ: Drafts, Cost, FxBook, Periods, NegativeStock) + `DraftTypes` khai trên EngineReport (mặc định Drafts | Periods); `EngineCheckFacts`;
  `ReportEngineRules.Check` → danh sách CloseCheckItem (warn: nháp không có trong báo cáo — gợi ý tuỳ chọn nháp khi báo cáo có; giá xuất cần tính lại khi ngày "cần tính lại" ≤ đến
  ngày và có dòng xuất kho từ ngày đó trong kỳ; tỷ giá ghi sổ như kiểm tra khoá sổ; tồn âm tại đến ngày; info: đã gồm nháp, tháng chưa khoá (liệt kê 6 tháng đầu); không có gì → ok).
- Nguồn: doanh số Drafts(HD, TL) | Cost | Periods; mua hàng Drafts(MH, TM, CP) | Periods; kho Drafts(loại chứng từ hàng có nhập / xuất kho) | Cost | NegativeStock | Periods; chi phí,
  vụ việc Drafts | Cost | FxBook | Periods; doanh thu sổ cái, thu – chi, công nợ Drafts | FxBook | Periods; TSCĐ Periods; đơn hàng None. `StockTypes` khai trước các báo cáo
  (trường tĩnh khởi tạo theo thứ tự).
- API: GET `/report-engine/<mã>/check?from&to&draft` (CheckFactsAsync chỉ đọc phần báo cáo khai) — thêm vào ReportCatalog (cổng 195: tắt báo cáo → 403; chỉ xem vẫn kiểm được).
  defs trả dims[].empty.
- Web: nút Kiểm tra + CheckDialog (biểu tượng theo mức, nút Xử lý mở màn theo route); Excel / PDF gọi kiểm tra theo tham số lần Xem gần nhất, có warn → hỏi Huỷ / Vẫn xuất;
  thêm mục phía web: số liệu chưa gắn chiều cấp 1 (dòng nhãn = dims.empty), kết quả bị cắt. Sửa tên tệp xuất (bỏ phần giờ của ngày).
- Test: unit +1 (Check — mọi mức / cờ / điều kiện ngày) — 1321 / 1321; tsc sạch; t240 thêm 11e (nháp theo loại ở doanh số / mua / kho / sổ cái, đã gồm nháp → info, tháng 4 không nháp,
  đơn hàng ok, khoá tháng 1 → còn 2 tháng, giá xuất cần tính lại 01/03 → 2 dòng, mua hàng không kiểm, kỳ trước ngày đó không báo, tham số sai → 400; vai trò: chỉ xem kiểm được,
  báo cáo tắt → 403) DONE, clean; mới ui/erp-241-shot.js <cid T240> (chạy sau t240 run, trước clean: Kiểm tra, Excel → hỏi lại, Huỷ, Vẫn xuất tải tệp, gồm nháp → lưu ý; ảnh
  241-check / 241-before-export) ALL OK; ui/erp-240-shot.js ALL OK.

## 2026-12-14 — Claude — Báo cáo phân tích: xuất Excel phía máy chủ khi quá 20.000 dòng (động cơ báo cáo, đợt 3 phần 4)
- Người dùng: "làm tiếp xuất máy chủ khi quá 20.000 dòng". Không migration (kế tiếp vẫn 196).
- `ReportEngineEndpoints`: tách `ParseRequest` (đọc tham số từ nguồn bất kỳ — query của /run, thân JSON của /xlsx; ngày / bool / số sai → 400 tiếng Việt) + `ExecuteAsync`
  (kiểm, chạy nguồn, ghép kỳ so sánh, dựng dòng) với giới hạn dòng tham số hoá (BuildSql / RunSql / RunLoaded nhận maxRows; thời gian chờ câu lệnh 300 s). /run giữ 20.000
  dòng, trả thêm export_max_rows. Mới: POST `/report-engine/<mã>/xlsx` thân { query, columns (mã cột theo thứ tự đang hiện, rỗng = như khai báo), title, subtitle,
  label_title, file_name } → chạy lại với giới hạn Excel.MaxRows (500.000), vượt → 400; ghi tệp bằng Excel.Write (XlsxTableWriter theo luồng).
- `Features/ReportEngineExport.cs`: dựng XlsxRequest như bảng web (cột "label" khi cộng nhóm, cột chi tiết khi hiện chi tiết, chỉ tiêu + cột so sánh; nhãn thụt lề;
  TỔNG CỘNG ở cột chi tiết đầu khi không cộng nhóm; mã cột lạ / trùng → 400; cột không có ở lần chạy bỏ qua). Ô đi qua một JsonDocument (huỷ sau khi ghi).
- ReportCatalog: mỗi báo cáo phân tích thêm đường dẫn `/report-engine/<mã>/xlsx` → cổng 195 coi là đường dẫn xuất (chỉ xem → 403, ghi report_usage export).
- Web: Excel khi `truncated` → POST /xlsx với tham số của lần Xem gần nhất (ref, không theo ô lọc đã sửa sau đó) + cột đang hiện; "Đang tạo tệp…"; PDF khi bị cắt → báo dùng
  Excel; dải cảnh báo cắt dòng ghi bấm Excel để xuất đủ.
- Test: unit +2 (ParseRequest, ReportEngineExport — cột mặc định / chọn / bỏ qua / lỗi, không cộng nhóm, so sánh kỳ) — 1320 / 1320; tsc sạch; t240 thêm 11d (Excel máy chủ = /run
  từng dòng + TỔNG CỘNG, cột theo lựa chọn, so sánh kỳ cột mặc định, 3 tham số sai → 400, nhật ký xuất; vai trò chỉ xem → 403) DONE, clean; mới `tests/load/engine_export.py`
  (API 5192 / erp_load, chỉ đọc): doanh số 2025 không cộng nhóm — màn hình cắt 20.001 dòng, Excel 261.333 dòng + TỔNG CỘNG = bản cộng theo mặt hàng, 16,8 MB / 5,9 s — ALL OK;
  ui/erp-240-shot.js ALL OK (hồi quy; nhánh bị cắt trên web không có dữ liệu > 20.000 dòng ở erp_dev — kiểm bằng API).

## 2026-12-14 — Claude — Báo cáo phân tích: chọn / ẩn / sắp cột (động cơ báo cáo, đợt 3 phần 3)
- Chỉ web, không đổi API / CSDL. `ReportEngineScreen.tsx`: ColPrefs { hidden, order } lưu localStorage `erp.engine.cols.<mã báo cáo>` (giống độ rộng cột của DataGrid —
  theo máy, không theo tài khoản; không đi vào bộ lọc đã lưu); `ordered()` (mã lạ bỏ qua, cột mới của khai báo đứng sau); ColumnsDialog (Dialog dùng chung: Chỉ tiêu / Cột
  của dòng chi tiết, ô chọn + ↑ ↓, chặn bỏ chỉ tiêu cuối cùng, Mặc định xoá khoá). Cột hiện = thứ tự đã chọn bỏ cột ẩn; cột so sánh chèn ở vị trí chỉ tiêu được so sánh kể cả
  khi chỉ tiêu đó ẩn. Bảng màn hình, Excel, PDF dùng chung danh sách cột.
- Test: tsc sạch; ui/erp-240-shot.js thêm bước chọn cột (ẩn Thuế GTGT, Giá vốn lên trước Doanh thu thuần, cột so sánh theo sau, giữ sau tải lại trang, Mặc định) + ảnh
  240-columns — ALL OK. Không đổi máy chủ nên không chạy lại dotnet test / t240 (lần trước 1318 / 1318, t240 DONE).

## 2026-12-14 — Claude — Báo cáo phân tích: so sánh kỳ (động cơ báo cáo, đợt 3 phần 2)
- Không migration (kế tiếp vẫn 196).
- `Domain/ReportEngine.cs`: EngineDim thêm Time (chiều tháng — khoá khác nhau giữa hai kỳ, chặn so sánh); EngineRequest thêm Compare (prev / year) + CompareMeasure;
  `EngineCompare.Period` (năm trước: lùi 12 tháng, cuối tháng 2 → cuối tháng 2; kỳ trước: trọn tháng thì lùi số tháng, không thì lùi số ngày); Validate (cần cộng nhóm, không
  chi tiết, không chiều thời gian, chỉ tiêu có thật; sắp theo cmp / cmp_diff / cmp_pct chỉ khi so sánh và cột đó có); `Merge` ghép lá kỳ so sánh theo (K1, K2) vào khoá
  "~mã" (nhóm chỉ có ở kỳ so sánh thêm vào với kỳ này = 0); Build tính cmp (chỉ tiêu Calc tính lại từ tổng kỳ so sánh), cmp_diff, cmp_pct (so với |kỳ so sánh|; kỳ so sánh 0
  hoặc chỉ tiêu tỷ lệ → trống) ở mọi dòng nhóm / gộp / TỔNG CỘNG.
- Endpoint chạy nguồn hai lần (SQL hoặc Loader C#), trả compare (mode, nhãn, từ / đến, chỉ tiêu, 3 cột); defs trả dims[].time.
- Web: So sánh (Kỳ trước / Cùng kỳ năm trước) + Chỉ tiêu; 3 cột chèn sau chỉ tiêu được so sánh (cả Excel / PDF); ẩn "Hiện dòng chi tiết" khi so sánh; Sắp theo thêm cột so sánh;
  tiêu đề phụ ghi kỳ so sánh.
- Test: unit +9 (7 kỳ so sánh, Validate, Merge + Build) — 1318 / 1318; tsc sạch; t240 thêm 11c (kho tháng 3 so tháng 2 = chạy riêng tháng 2 từng mặt hàng, H1 3 so 100 → −97 / −97 %,
  tổng, sắp theo chênh lệch, cùng kỳ năm trước trống với % lãi gộp, 4 tham số sai → 400, TSCĐ nguồn C# = chạy riêng 2025) DONE, clean; ui/erp-240-shot.js ảnh 240-sales-compare
  (đơn vị 1, 2026 so 2025 theo mặt hàng) ALL OK.

## 2026-12-14 — Claude — Báo cáo phân tích: sắp theo chỉ tiêu + N nhóm đầu (động cơ báo cáo, đợt 3 phần 1)
- Người dùng "chạy Web và làm tiếp": đợt sau module Báo cáo (thiết kế mẫu lưu CSDL, BI) chờ người dùng → làm các mục "động cơ còn có thể" tự quyết được, mỗi mục một commit.
- Không migration (kế tiếp vẫn 196).
- `Domain/ReportEngine.cs`: EngineRequest thêm Sort / Desc / Top; Validate (chỉ tiêu phải có trong khai báo, Top 1–1000 cần cộng nhóm cấp 1 + chỉ tiêu sắp); EngineOrder;
  Build sắp nhóm cấp 1 / cấp 2 / dòng (khi không cộng nhóm) theo ô chỉ tiêu đã tính (Calc tính lại theo nhóm), ô trống cuối, bằng nhau giữ thứ tự mã; dòng chi tiết trong nhóm
  giữ thứ tự ngày / số. Top N: dòng kind "other" "Các nhóm còn lại (k nhóm)" cộng các nhóm bị gộp (không dòng con); TỔNG CỘNG tính trên mọi dòng lá.
- Endpoint `/report-engine/<mã>/run` thêm sort / desc / top, trả sort (nhãn), desc, top. Sắp làm sau khi lấy dữ liệu (giới hạn 20.000 dòng như cũ — bị cắt thì cảnh báo sẵn có).
- Web ReportEngineScreen: Sắp theo (chỉ tiêu) + Giảm / Tăng dần + Hiện N nhóm đầu; tiêu đề phụ ghi cách sắp; dòng gộp in nghiêng (`.eng-other`).
- Test: unit ReportEngineTests +3 — 1309 / 1309; tsc sạch; t240 thêm bước 11b (sắp giảm / tăng, theo % lãi gộp, Top 1 + dòng gộp = TỔNG CỘNG, Top + chi tiết, 4 tham số sai
  → 400, nguồn C# TSCĐ) DONE, clean; ui/erp-240-shot.js thêm ảnh 240-sales-top (đơn vị 1, Top 3 theo doanh thu) ALL OK.

## 2026-12-13 — Claude — Động cơ báo cáo chung + 10 báo cáo phân tích — module Báo cáo, đợt 2
- Người dùng chọn: báo cáo khai báo trong code (thiết kế mẫu lưu CSDL để sau, dùng chung động cơ + nguồn); đợt đầu = bộ báo cáo phân tích mới (giữ nguyên màn theo mẫu
  quy định); tính năng = cộng nhóm 2 cấp + TỔNG CỘNG (chưa làm chọn cột, giới hạn xem trước / xuất phía máy chủ, kiểm tra trước khi xuất); duyệt cả 10 báo cáo; số liệu
  mặc định chỉ đã ghi sổ, báo cáo theo dòng hàng (bán, mua) có ô "Gồm chứng từ chưa ghi sổ", báo cáo theo sổ cái / sổ kho luôn chỉ đã ghi sổ.
- Không migration mới (kế tiếp vẫn 196).
- `Domain/ReportEngine.cs`: EngineReport (câu nguồn SQL hoặc nguồn C#, chiều, chỉ tiêu cộng / tính lại, cột chi tiết, lọc, ghi chú), ReportEngineRules (kiểm tham số — chiều
  phải có trong khai báo, cấp 2 cần cấp 1 và khác cấp 1, nháp chỉ ở báo cáo có tuỳ chọn, lọc id số / đầu số TK chỉ chữ số / ô chọn trong danh sách; dựng dòng nhóm 1–2 cấp
  trước dòng con, dòng chi tiết hoặc dòng tổng hợp mức cuối, TỔNG CỘNG; chỉ tiêu tỷ lệ / giá bình quân / chênh lệch tính lại từ tổng ở mọi dòng; gom nguồn C#).
- `Features/ReportEngineSources.cs` — 10 báo cáo, cách tính theo báo cáo có sẵn: Doanh số bán hàng (HD − TL, như Sổ chi tiết bán hàng), Mua hàng (MH − TM, chi phí mua phân
  bổ, thuế NK / TTĐB / BVMT, giá bình quân), Nhập – xuất kho (stock_entries như Thẻ kho), Chi phí (TK 6, 8, bỏ KC), Doanh thu sổ cái (511 / 515 / 711 − 521, bỏ KC),
  Thu – chi tiền (111 / 112 / 113), Phát sinh công nợ (131 / 331 / 141 / 136 / 138 / 336 / 338), Doanh thu – chi phí theo vụ việc (như Kết quả kinh doanh theo vụ việc),
  TSCĐ phân tích (nguồn C# dùng `AssetExtraEndpoints.ValueAt` — nay internal), Đơn hàng bán / mua (như danh sách đơn / tình hình thực hiện; đơn huỷ còn lại = 0).
- `Features/ReportEngineEndpoints.cs`: GET /report-engine/defs (báo cáo người dùng xem được + được xuất); mỗi báo cáo một đường dẫn GET /report-engine/<mã>/run (khai trong
  ReportCatalog → cổng 195 chặn đúng báo cáo). Cộng nhóm làm ở CSDL (GROUP BY biểu thức chiều), lọc bằng tham số, giới hạn 20.000 dòng + cờ truncated.
- Web: `screens/reports/ReportEngineScreen.tsx` dùng chung (ReportFrame, cộng nhóm cấp 1 / 2, hiện dòng chi tiết, dòng TỔNG CỘNG, nháp, lọc theo khai báo, Excel / PDF ẩn khi
  "chỉ xem"); 10 màn ở nhóm "Báo cáo phân tích" của từng phân hệ.
- Test: unit ReportEngineTests (9) — 1306 / 1306; tsc sạch; t240 (đơn vị T240: dữ liệu mua / bán / trả lại / nháp / đơn bán / thu tiền; đối chiếu sổ kho, sổ cái 131, giá vốn
  = chi phí 632, doanh thu sổ cái, pl-by-job, order-progress; TSCĐ đơn vị 1 chỉ đọc = asset-movement; tham số 400; tắt báo cáo / chỉ xem) DONE, clean; ui/erp-240-shot.js
  ALL OK (ảnh 240-sales-g1 / g2, assets, expense); hồi quy reg243 50 / 52 — t229 ("Lớn nhất: ?") và t015 (DV01 ngừng dùng) lỗi có từ trước.

## 2026-12-13 — Claude — Trung tâm báo cáo + phân quyền từng báo cáo (195) — module Báo cáo, đợt 1
- Người dùng chọn (thiết kế như HRM): trung tâm bao trùm — danh mục gồm mọi màn báo cáo có sẵn (bấm mở màn cũ, giữ mẫu biểu theo quy định); thêm tầng quyền từng báo cáo
  theo đơn vị (bật, được xuất hay chỉ xem, giới hạn vai trò), báo cáo lương mặc định chỉ vai trò được cấp; đợt đầu = trung tâm + quyền (động cơ báo cáo chung, thiết kế mẫu
  từ bộ nguồn dựng sẵn, BI để đợt sau).
- 195: `report_settings` (đơn vị, mã báo cáo, enabled, can_export, display_name, role_ids null = mọi vai trò có quyền cơ sở; trigger nhật ký thay đổi), `report_favorites`,
  `report_usage` (view / export, chi tiết đường dẫn). Không dòng = mặc định (bật, được xuất, không đổi tên); lưu cấu hình trùng mặc định thì xoá dòng.
- Danh mục `Domain/ReportCatalog(.Data).cs`: 119 báo cáo (mã = khoá màn hình web, phân hệ, nhóm, tên, quyền cơ sở, bảo mật, đường dẫn API riêng). Đường dẫn quét từ màn web,
  chỉ giữ đường dẫn đọc số liệu / xuất của báo cáo (bỏ danh mục dùng chung, thao tác ghi); 5 báo cáo lương bảo mật (payroll/summary, pit, payslips, employee-summary, ledger-334).
  Unit test đối chiếu danh mục với registry web (mã, phân hệ, quyền).
- Chặn phía máy chủ `ReportGate` (gọi trong CompanyScope): lúc chạy dò endpoint thật cho từng đường dẫn (khớp mẫu route, ưu tiên nhiều đoạn cố định; chỉ GET trừ đường dẫn xuất),
  khoá "PHƯƠNG THỨC mẫu"; 97 endpoint. Đường dẫn dùng chung: được dùng nếu xem được ≥ 1 báo cáo có nó; sổ / tổng hợp TK 334 chỉ xét báo cáo lương 334, tài khoản khác bỏ báo
  cáo lương 334 khỏi danh sách (không thành cửa xem sổ khác). Đường dẫn xuất (xlsx / pdf / xml / export / pdf-batch / pit-certificate…) cần "được xuất"; xuất chung
  /export/xlsx|pdf xét theo header `X-Screen` (màn đang mở — web gửi ở mọi yêu cầu; trình duyệt tự gửi nên là chặn thao tác thường, không phải ranh giới bảo mật). Lần xuất qua
  được ghi report_usage. Quản trị luôn xem / xuất được.
- Trợ lý AI: công cụ `payroll_summary` theo quyền báo cáo "Tổng hợp tiền lương" (`report:payroll/summary` qua `ReportGate.CanAsync` ở /assistant/status, chat, chat/stream).
- API: /report-center/my (quyền từng báo cáo, tên riêng, yêu thích, số lần dùng 180 ngày, bộ lọc đã lưu của báo cáo kèm điều kiện), /favorites, /use (không ghi lặp trong
  1 phút); /admin/report-center (danh mục + cấu hình + vai trò + đường dẫn không dò được), PUT /settings (kiểm vai trò, tên ≤ 150; audit), /usage (lọc báo cáo / người /
  thao tác / ngày).
- Web: phân hệ mới **Báo cáo** — Trung tâm báo cáo (tìm không dấu, Trang đầu: bộ lọc đã lưu / ★ yêu thích / dùng gần đây / nhóm báo cáo theo phân hệ; Tất cả / Yêu thích /
  Dùng gần đây; nhãn Bảo mật / Chỉ xem / Đã tắt) và Phân quyền báo cáo (bảng + hộp sửa từng báo cáo, nhật ký xem / xuất). Menu / ô tìm / thanh đường dẫn ẩn báo cáo tắt / chưa
  cấp và hiện tên riêng của đơn vị; mở báo cáo ghi lần dùng; lưới (DataGrid) ẩn xuất Excel / PDF / CSV khi báo cáo chỉ xem; ReportFrame áp bộ lọc mở từ trung tâm
  (lib/reportCenter.ts). Bộ lọc đã lưu chỉ có ở các màn dùng ReportFrame (như trước).
- Kiểm thử: unit 1297/1297 (ReportCenterTests 31); tsc sạch; t239 OK (đơn vị T239, 2 vai trò / 2 người dùng: mặc định, chặn báo cáo lương + TK 334, cấp vai trò, tắt báo cáo,
  đường dẫn dùng chung, chỉ xem chặn xuất riêng + xuất chung theo X-Screen, nhật ký xuất, đổi tên / kiểm dữ liệu / trả mặc định, yêu thích, dùng gần đây, bộ lọc đã lưu,
  nhật ký xem / xuất, nhật ký thay đổi + audit); ui/erp-239-shot.js ALL OK (đã xem ảnh; /api/todo 403 với vai trò không có voucher.view là có sẵn); reg242: t230 / t229 đổi kỳ
  vọng số công cụ AI (payroll_summary nay theo báo cáo lương bảo mật) — t230 qua, t229 còn hỏng như reg241 (KH001), t015 (DV01 ngừng dùng) như cũ; 49/51.

## 2026-12-13 — Mở rộng kho và tài sản cho đơn vị dev 01
- Theo phản hồi người dùng về kho và TSCĐ, mở rộng lên 5 kho (`KHO-NVL`, `KHO-MAY`, `KHO-PHL`, `KHO-BAO`, `KHO-TP`); nhập 12 nguyên vật liệu, mỗi mã 5.400 đơn vị, tổng giá trị tồn 10.000.800.000 đồng, phân bổ qua 4 kho nguyên vật liệu. Đã ghi sổ hóa đơn mua và phiếu thanh toán; TK 331 cuối kỳ bằng 0.
- Danh mục có 12 TSCĐ tổng nguyên giá 15 tỷ đồng. 10 tài sản mới (TS003–TS012) được ghi tăng từ 01–10/12/2026; chưa trích khấu hao trong kỳ tháng 12. Hai tài sản cũ được trích khấu hao đủ năm 2025 (60 triệu) và đến hết tháng 11/2026 (55 triệu).
- Đối chiếu sau cập nhật: 231 chứng từ đã ghi sổ, 806 dòng sổ cái, tổng Nợ = tổng Có; không có chứng từ nháp hoặc sau 13/12/2026. Số dư cuối kỳ: 1121 = 63.955.294.133 đồng, 152 = 10.000.800.000 đồng, 2112 = 15 tỷ, Có 2141 = 265 triệu; 331 và 6271 bằng 0. Chính sách đăng nhập đã trở về cấu hình ban đầu.
- API dev trả `/health` trạng thái `ok`; kiểm tra dữ liệu trên CSDL `erp_dev`. `dotnet test tests/ScarletSails.Erp.Tests` đạt 1238/1238; `cd web && npx.cmd tsc -b` đạt. .NET build còn cảnh báo NuGet có sẵn cho `System.Security.Cryptography.Pkcs` 8.0.1.

## 2026-12-13 — Dựng lại dữ liệu sản xuất đồ đan lát cho đơn vị dev 01
- Thay bộ dữ liệu hỗn hợp trước đây bằng mô hình chuyên sản xuất đồ đan lát theo yêu cầu; giữ tên đơn vị Scarlet Sails, vốn góp 50 tỷ và mốc đầu kỳ 01/01/2025. Chỉ cập nhật cơ sở dữ liệu dev và tài liệu, không sửa mã nguồn.
- Số dư đầu kỳ cân 50,15 tỷ mỗi bên: Nợ 1111 150 triệu, 1121 49,242 tỷ, 152 158 triệu, 2112 600 triệu; Có 2141 150 triệu, 4111 50 tỷ.
- Dựng 12 nguyên vật liệu, 5 thành phẩm, 34 dòng định mức, 24 lệnh sản xuất, 125 lần báo hoàn thành và 22 lượt tính giá thành. Có 196 chứng từ đã ghi sổ (BC 25, BN 24, GT 22, HD 25, MH 24, NK 25, PK 27, XK 24), 688 dòng sổ cái; không có chứng từ nháp hoặc chứng từ sau 13/12/2026.
- Doanh thu 2025 là 60 tỷ; cùng kỳ đến 13/12/2025 là 57,75 tỷ và đến 13/12/2026 là 66,4125 tỷ, tăng đúng 15%; kế hoạch cả năm 2026 là 69 tỷ. Sổ cái phát sinh cân; số dư 131, 331, 154, 621, 622, 6271 cuối kỳ bằng 0; tiền gửi 1121 cuối kỳ 89.356.174.133 đồng. Tồn kho không âm, số lượng 17 mặt hàng cuối kỳ bằng 0.
- Chính sách đăng nhập đã khôi phục về giá trị ban đầu. Đối chiếu dữ liệu trên CSDL `erp_dev`; kiểm tra `dotnet test tests/ScarletSails.Erp.Tests` đạt 1238/1238 và `cd web && npx.cmd tsc -b` đạt.

## 2026-12-13 — Claude — Lịch sử nhập dữ liệu (194) — đợt "Hệ thống / AI" (C4)
- Người dùng chọn: phạm vi = mọi lần gửi tệp nhập, cả kiểm tra thử và lần bị từ chối; tệp gốc = lưu theo nơi lưu tệp đính kèm, tự xoá sau N ngày (mặc định 90), giữ dòng
  lịch sử; hoàn tác = xoá chứng từ đã tạo qua luồng xoá thường, chứng từ đã sửa / đang dùng bỏ qua và báo; danh mục / số dư không hoàn tác; quyền xem = người nhập xem của mình
  (nút Lịch sử nhập ở từng màn nhập, theo đơn vị đang làm việc), quản trị xem tất cả (màn Hệ thống › Lịch sử nhập dữ liệu).
- 194: `import_runs` (nguồn, preview / apply, ok / partial / error / failed, HTTP, thông báo, mã lỗi, số dòng / tạo / sửa / lỗi / cảnh báo, lỗi theo dòng jsonb ≤ 500, tham số,
  thời gian, tệp: tên / số tệp / dung lượng / SHA-256 / nơi lưu / lý do không lưu / đã xoá lúc, IP, hoàn tác lúc / người / tóm tắt), `import_run_data` (nội dung khi lưu CSDL),
  `import_run_docs` (voucher / trade / statement / input_invoice + dấu trạng thái lúc ghi + kết quả hoàn tác), `import_settings` (giữ tệp 90 ngày, giữ lịch sử mãi, tối đa 50 MB,
  kiểm tra thử lưu tệp khi có lỗi; trigger nhật ký thay đổi).
- Ghi: bộ lọc endpoint `RecordImport(nguồn, dạng kết quả)` gắn vào 11 điểm nhập (/import/{kind}, /voucher-import, /trade-import, /cost-import, /bank-statements/import,
  /input-invoices/upload, /purchase-xml/parse, parse-batch, create, /sales-xml/parse, create) — không sửa luồng nhập, đọc kết quả trả về (snake_case) theo 7 dạng
  (`ImportHistoryRules.Summarize`); lỗi nghiệp vụ / từ chối ghi ngay, lỗi hệ thống ghi sau khi trả lời kèm mã lỗi (ErrorMiddleware đặt `ctx.Items["error_ref"]`).
  Ghi lịch sử hỏng chỉ LogWarning, không làm hỏng lần nhập (ghi sau khi lần nhập đã commit, giao dịch riêng). Trả `X-Import-Run` (CORS expose); lập chứng từ từ hoá đơn XML gửi
  lại mã này → gắn vào lần đọc tệp (cùng người / đơn vị / nguồn, trong 2 ngày; không khớp → lần riêng; lập lỗi ghi lỗi vào lần đọc). Nhiều tệp → nén ZIP; gói gửi từng phần lấy
  tệp đã ghép (`ImportCapture.SetFiles`). Tệp lưu CSDL / thư mục / S3 (dùng lại khoá theo SHA-256 của tệp đính kèm; `SweepAsync` tính cả import_runs còn tệp).
- Hoàn tác (`/import-history/{id}/undo`, voucher.edit, người nhập hoặc quản trị): khoá tư vấn theo lần nhập, đi ngược thứ tự tạo; dấu trạng thái khác (sửa / ghi sổ lại /
  đổi dòng; sao kê đối chiếu thêm; hoá đơn đầu vào bỏ qua / ghi chú) → bỏ qua; còn lại DataScopeGuard + VoucherService / TradeService.DeleteAsync (kỳ khoá, HĐĐT, chứng từ
  đang dùng → bỏ qua kèm lý do), sao kê / hoá đơn đầu vào xoá như nút Xoá; làm lại chỉ thử lại phần bị bỏ qua; ghi kiểm toán.
- API /import-history: danh sách (của mình; all=true chỉ quản trị; lọc nguồn nhiều mã / "import:*", người, chế độ, trạng thái / đã hoàn tác, ngày, tìm), sources, chi tiết +
  chứng từ, tải tệp (410 khi đã tự xoá; ghi kiểm toán), undo; /admin/import-history/settings GET / PUT. Tác vụ nền `import-purge` (6 giờ): tệp quá hạn → xoá nội dung /
  đánh dấu, lịch sử quá hạn (nếu cấu hình) → xoá.
- Web: nút Lịch sử nhập (hộp thoại + chi tiết: lỗi theo dòng, chứng từ tạo ra, Tải tệp gốc, Hoàn tác) ở Nhập dữ liệu từ Excel, Nhập chứng từ / hoá đơn – phiếu kho / chi phí
  mua từ Excel, Đối chiếu ngân hàng, Hoá đơn đầu vào, Nhập hoá đơn mua / bán từ XML; màn Hệ thống › Lịch sử nhập dữ liệu (lọc, phân trang, cấu hình lưu tệp). lib/api:
  `takeImportRun()`, `post(path, body, headers)`.
- Kiểm thử: unit 1266/1266 (ImportHistoryTests 28); tsc sạch; t238 OK (đơn vị T238 riêng, 2 người dùng thử: kiểm tra thử / ghi / bị từ chối, lưu tệp theo cấu hình, tải lại đúng
  nội dung, quyền xem, hoàn tác chứng từ có bỏ qua chứng từ đã bỏ ghi sổ, hoá đơn đầu vào, hoá đơn mua XML gắn theo X-Import-Run, cấu hình + nhật ký thay đổi, dọn tệp → 410);
  ui/erp-238-shot.js OK (đã xem ảnh); t237 / ui/erp-237-shot.js thêm tác vụ import-purge (12 tác vụ); reg241 48/50 (thêm t056 / t057 / t089 / t131 / t135 — nhập Excel / XML): t229 (KH001 số dư 131 = 0) và t015
  (DV01 ngừng sử dụng) hỏng như reg240 do dữ liệu dev người khác đổi, không sửa dữ liệu đó.

## 2026-12-13 — Claude — Vận hành hệ thống (193) — đợt "Hệ thống / AI" (C3)
- Người dùng chọn: sao lưu = script máy chủ ghi lịch sử + màn theo dõi (API không chạy pg_dump; IT cài lịch); tác vụ nền = lịch sử + cảnh báo + Chạy ngay (bật / tắt / chu kỳ
  vẫn ở cấu hình máy chủ); cảnh báo = màn hình + email, ngưỡng cấu hình (mặc định theo HRM: sao lưu > 26 giờ, khôi phục thử > 90 ngày, ≥ 20 lỗi / 24 giờ, đĩa < 10%).
- 193: `ops_backup_runs` (backup / restore_drill: kích thước, số bảng / dòng, tệp đính kèm, lệch, chép ra ngoài, % đĩa trống, thông báo, chi tiết jsonb), `job_status`
  (lần chạy cuối, lỗi liên tiếp, đang chạy), `job_runs` (lịch sử: lịch / tay, người chạy), `ops_settings` (ngưỡng + email, ghi nhật ký thay đổi), `ops_alerts` (cảnh báo đang mở:
  đã gửi lúc / mức, đã ổn), `ops_state`.
- Tác vụ nền: bỏ 9 lớp BackgroundService (CrmReminder, DebtReminder, TodoDigest, RecurringVoucher, Intra, ChangeLogPurge, EInvoiceSync, AttachmentSweep, ErrorLog) →
  `JobRegistry` (11 tác vụ, giữ nguyên khoá cấu hình / chu kỳ / độ trễ khởi động / tên logger cũ để nhật ký lỗi gom như trước; ErrorLog tách error-notify + error-purge;
  thêm ops-monitor 5 phút) + `JobRunner` (không chạy chồng; ghi job_status mỗi lần; job_runs: tác vụ thưa mọi lần, tác vụ dày chỉ lần có việc / lỗi / chạy tay; lỗi →
  LogError) + `JobScheduler`; khởi động máy chủ: tác vụ đang chạy dở → ghi lỗi "dừng giữa chừng". ErrorLogService.NotifyAsync trả số nhóm, gửi lỗi → ném lỗi (tác vụ ghi lỗi).
  HĐĐT: lỗi tra từng hoá đơn không tính tác vụ lỗi (lỗi nghiệp vụ), lỗi cả đơn vị thì tính.
- OpsService: đánh giá `OpsRules.Evaluate` (sao lưu: chưa có / bản cuối lỗi / quá tuổi; chép ra ngoài; ổ chứa bản sao lưu; khôi phục thử; từng tác vụ: lỗi (lỗi liên tiếp ≥ ngưỡng
  → nghiêm trọng), chạy quá lâu, quá hạn (> 2 chu kỳ + 10 phút, tính từ lúc máy chủ chạy); lỗi 24 giờ; ổ đĩa máy chủ ứng dụng — thư mục ứng dụng / tệp đính kèm / khoá mã hoá
  gộp theo ổ). `PlanNotify`: gửi khi mới / nâng mức / quá giờ nhắc lại (24 giờ), hết thì báo "đã ổn" một lần; người nhận / đơn vị gửi thư trống → như Nhật ký lỗi. Tác vụ theo dõi
  không tự đánh giá chính nó. Dọn job_runs quá số ngày giữ.
- API /admin/ops (sys.admin): status, backups/{id}, jobs/{key}/runs, jobs/{key}/run (202 chạy nền; tắt → 400, đang chạy → 409; ghi kiểm toán), check-now, settings GET / PUT,
  settings/test-mail. `OpsSettingsInput.ErrorSpike24h` đặt tên JSON `error_spike_24h` (snake_case không tách chữ số).
- Script: `deploy/backup-db.sh` viết lại — giao dịch REPEATABLE READ + `pg_export_snapshot()` dùng chung cho pg_dump và đếm dòng từng bảng → `<bản>.dump.manifest.json`;
  sha256 từng tệp đính kèm (`*_attachments_*.sha256`); cùng mốc giờ cho mọi tệp; `OFFSITE_CMD` (biến BACKUP_DIR / BACKUP_FILES, ghi ok / lỗi / chưa chép); % trống ổ sao lưu;
  trap ERR ghi bước lỗi + 8 dòng lỗi cuối; ghi ops_backup_runs (giá trị đưa vào SQL qua stdin — tham số psql trên Windows hỏng chữ có dấu); `--force-local` cho tar khi đường
  dẫn có ":"; `RECORD=0`, `COUNT_ROWS=0`. Mới `deploy/restore-drill.sh` — bản mới nhất / chỉ định → CSDL `<tên>_restoredrill` (từ chối CSDL đang chạy, tên phải chứa
  "restoredrill"), so số dòng với manifest, kiểm mã băm tệp đính kèm trong thư mục tạm, tuổi bản sao lưu, ghi kết quả, xoá CSDL / thư mục tạm; `DRILL_PGUSER` / `KEEP_DRILL_DB`.
  install.sh cài `scarletsails-erp-restore-drill`, lịch khôi phục thử hằng tháng (để sẵn dấu #, cần CREATEDB); không ghi đè /etc/cron.d đã có. README mục 5 / 6.
- Web: Hệ thống › Vận hành hệ thống (tổng quan, thẻ mục kiểm tra, tác vụ nền + Chạy ngay + Lịch sử, sao lưu, khôi phục thử, ổ đĩa + dung lượng CSDL, Ngưỡng & email,
  Hướng dẫn cài đặt, Kiểm tra ngay). Nhật ký thay đổi: nhãn "Cấu hình vận hành" + các trường.
- CSDL dev: ops_settings.notify_enabled = false (thư không lẫn SMTP giả của kịch bản khác); t237 bật / khôi phục.
- Kiểm thử: unit 1238/1238 (OpsTests 19); tsc sạch; t237 OK (95 kiểm tra, chạy 2 lần liên tiếp; Git Bash chạy 2 script thật trên erp_dev, pg_dump giả lập lỗi, chép ngoài lỗi,
  sửa manifest / mã băm để khôi phục thử phát hiện lệch, SMTP giả cổng 2537); ui/erp-237-shot.js OK (đã xem ảnh); reg240 40/44 — 4 hỏng đều do CSDL dev bị bên ngoài thay đổi song song lúc chạy (đăng nhập admin
  từ trình duyệt khác đá phiên kịch bản; sổ cái nạp lại 4 → 688 dòng; DV01 bị ngừng sử dụng): chạy lại riêng t212 OK, t231 OK; t229 hỏng vì dữ liệu mới làm KH001 có số dư 131
  bằng 0 (công cụ trả 0 dòng); t015 hỏng vì DV01 đã ngừng sử dụng — không sửa dữ liệu của người khác.
- Ghi nhận: 19:10 13/12 có người xoá thẳng bằng SQL 220 chứng từ giả lập (d172a2c) trên erp_dev (change_log không có nguồn yêu cầu), sau đó dữ liệu được nạp lại dần
  (19:40: 688 dòng sổ cái) — không phải phiên này; mốc sau clean đang thay đổi.

## 2026-12-13 — Claude — Nhật ký lỗi hệ thống (192) — đợt "Hệ thống / AI" (C2)
- Người dùng chọn: ghi lỗi API + tiến trình nền + trình duyệt; phân tích bằng quy tắc cục bộ + nút hỏi AI; gom lỗi trùng + email quản trị + thời gian lưu cấu hình được.
  Tham khảo nhật ký lỗi của HRM (chỉ đọc: mã đối chiếu, trạng thái, phân tích cục bộ / AI).
- 192: `error_groups` (dấu vân tay sha256 của loại + ngoại lệ + mã PostgreSQL + thông điệp đã chuẩn hoá + tệp đầu tiên của phần mềm trong stack + đường dẫn đã chuẩn hoá;
  số lần, lần đầu / cuối, trạng thái new / reviewed / fixed / ignored, ghi chú, mở lại, chờ báo, kết quả AI), `error_events` (mã lỗi, người, đơn vị, yêu cầu — query nhạy cảm
  đã che, nguồn / câu log, chi tiết ngoại lệ ≤ 20.000 ký tự, IP, trình duyệt), `error_log_settings` (giữ 180 ngày, email bật, người nhận, đơn vị gửi thư, giãn cách 15 phút;
  ghi nhật ký thay đổi), `error_log_state` (lần gửi cuối / lỗi gửi); ai_usage thêm tính năng 'errors'.
- Thu lỗi: ErrorMiddleware ghi lỗi chưa xử lý (500 trả `error_ref` + mã trong câu báo; ErpException 5xx giữ nguyên câu, thêm `error_ref`); người dùng huỷ yêu cầu không còn
  ghi là lỗi; ErrorLogLoggerProvider bắt mọi log Error có ngoại lệ (tiến trình nền → 'job', trong yêu cầu → 'api'; bỏ lỗi nghiệp vụ 4xx); POST /client-errors (không cần
  đăng nhập, 30 lần / phút / IP, 300 / phút toàn hệ thống, ≤ 64 KB). Hàng đợi 2.000 lỗi (đầy thì bỏ, không chặn API) → ErrorLogWriter ghi theo lô.
- ErrorLogWorker: mỗi phút gửi một thư tổng hợp các nhóm chờ báo (người nhận trống = email người dùng quản trị; đơn vị trống = đơn vị đầu tiên bật gửi thư), 6 giờ dọn quá hạn
  + giữ tối đa 500 lần / nhóm. Phân tích nhanh `ErrorRules.Diagnose` theo mã PostgreSQL / loại ngoại lệ / thông điệp. Phân tích AI: AiGateway + AiMasker + hạn mức, lưu vào nhóm.
- API quản trị (sys.admin) /admin/error-log: groups (lọc + thống kê), groups/{id}, events/{id}, groups/{id}/status, DELETE groups/{id}, groups/{id}/analyze (+ ai.admin),
  settings, settings/test-mail, purge, test?kind=api|job (tạo lỗi thử).
- Web: lib/errorReport.ts (window error + unhandledrejection, bỏ ApiError, ≤ 20 lần / trang), ErrorBoundary (toàn trang + từng màn hình), api.ts nối mã lỗi vào câu báo;
  màn Hệ thống › Nhật ký lỗi hệ thống (thống kê, lọc, chi tiết nhóm, phân tích nhanh / AI, xử lý, cấu hình, tạo lỗi thử).
- CSDL dev: tắt email báo lỗi (notify_enabled = false) để thư không lẫn vào SMTP giả của các kịch bản khác; t236 bật / khôi phục.
- Kiểm thử: unit 1220/1220 (ErrorLogTests 30); tsc sạch; t236 OK (104 kiểm tra; SMTP giả cổng 2536, AI giả cổng 9566, chờ tiến trình nền gửi thư ≤ 100 giây);
  ui/erp-236-shot.js OK (đã xem ảnh); reg239 43/43 (nhật ký bắt đúng các lỗi 5xx do kịch bản cố tình gây: LDAP không phản hồi, khoá AI sai, Viettel lỗi — đã xoá khỏi CSDL dev).

## 2026-12-13 — Claude — Nhật ký thay đổi theo trường (191) — đợt "Hệ thống / AI" (C1)
- Người dùng chọn: phạm vi danh mục + cấu hình + chứng từ; lưu trữ cấu hình được, mặc định không xoá; xem cả nút theo bản ghi lẫn màn hình tập trung.
- 191: bảng `change_log` (tx_id = txid_current, đơn vị, người dùng, nguồn "METHOD đường dẫn", bảng, khoá dòng, bảng / khoá cha, I/U/D, changes jsonb {cột:[cũ,mới]});
  `change_log_settings` (retention_years 0..100, 0 = giữ mãi); trigger `erp_change_log()` AFTER I/U/D gắn 74 bảng (danh mục, cấu hình, vouchers / voucher_lines /
  trade_lines, orders / order_lines…); bỏ cột hệ thống (created/updated/posted_*, đếm sai, khoá…) và cột `%_enc` / `%_hash` / `%secret%`; giá trị > 1000 ký tự bị cắt;
  UPDATE không đổi gì thì không ghi.
- `Db.OpenAsync` đặt `erp.user_id` / `erp.company_id` / `erp.source` cho mỗi kết nối (lấy từ HttpContext; không có yêu cầu → rỗng), trigger đọc lại.
- API: GET /change-log/record?table=&id= (quyền theo loại dữ liệu: chứng từ voucher.view, AI ai.admin, cấu hình sys.admin, danh mục cat.view; bản ghi đơn vị khác → 404);
  quản trị GET /admin/change-log (từ / đến mặc định 30 ngày, bảng gồm cả dòng con, người, thao tác, trường, tìm), GET / PUT /change-log/settings, POST /change-log/purge;
  tiến trình nền ChangeLogPurgeWorker 6 giờ một lần (`ChangeLog:PurgeEnabled=false` để tắt). Hiển thị: gom theo giao dịch + bản ghi cha, dòng con xoá-thêm lại
  được ghép theo line_no thành "sửa", khoá ngoại hiện "mã - tên", người / bản ghi đã xoá vẫn hiện.
- Web: ChangeHistory (nút + hộp thoại) ở 27 danh mục, hệ thống tài khoản, chứng từ; màn Hệ thống › Nhật ký thay đổi dữ liệu (lọc + thời gian lưu).
- Kiểm thử: unit 1190/1190 (ChangeLogTests mới); tsc sạch; t235 OK; ui/erp-235-shot.js OK (đã xem ảnh); reg238 41/42 — t229 gán cứng số dư KH001, đã sửa tính từ sổ cái, chạy lại OK.
- Ghi chú: sau khi dựng dữ liệu giả lập hai năm (d172a2c), mốc sau clean đổi thành 220 chứng từ / 1.414 dòng sổ cái.

## 2026-12-13 — Claude — Dựng dữ liệu kế toán giả lập hai năm cho đơn vị 01
- Người dùng cho phép thay bộ dữ liệu kế toán hiện có của đơn vị dev 01; giữ danh mục, người dùng, quyền, cấu hình hệ thống, TSCĐ và tồn đầu kỳ TU01 / KE01.
- Ngày bắt đầu 01/01/2025; vốn góp TK 4111 là 50 tỷ. Số dư đầu kỳ cân 50,15 tỷ mỗi bên: Nợ 1111 150 triệu, 1121 49,242 tỷ, 1561 158 triệu, 2112 600 triệu; Có 2141 150 triệu, 4111 50 tỷ.
- Tạo 220 chứng từ đã ghi sổ, 1.414 dòng sổ cái, dữ liệu đến 13/12/2026; tổng Nợ = tổng Có, không có chứng từ nháp. Tháng 12/2025 tách doanh thu và thu tiền thành phần đến 13/12 và phần 14–31/12 để báo cáo cùng kỳ chính xác.
- Doanh thu 2025: 60 tỷ; đến 13/12/2025: 57.096.773.500; đến 13/12/2026: 65.661.290.500, tăng 15,00% cùng kỳ; kế hoạch cả năm 2026 theo mức tăng trưởng là 69 tỷ. Cơ cấu 55% thành phẩm, 30% hàng thương mại, 15% dịch vụ.
- Đã kiểm tra vốn đầu kỳ, cân đối sổ cái, tất cả chứng từ đã ghi sổ, không trùng số hóa đơn; tồn kho không âm. Tồn còn lại: TU01 40 chiếc / 104 triệu, KE01 60 chiếc / 54 triệu. Chỉ thay dữ liệu dev, không sửa mã nguồn.
- Kiểm tra: `dotnet test tests/ScarletSails.Erp.Tests` đạt 1190/1190; `cd web && npx.cmd tsc -b` đạt.

## 2026-12-13 — Claude — Đăng nhập một lần SSO OpenID Connect (190) — đợt "Hệ thống / AI" (A4, phần 3/3 — xong A4)
- Người dùng: chỉ khớp tài khoản có sẵn; tin xác thực 2 lớp của nhà cung cấp (không hỏi lớp 2 ERP). Tham khảo luồng SSO của HRM (chỉ đọc).
- 190: `sso_providers` (microsoft / google / oidc, tenant / authority, client id, client secret mã hoá, scope, tên miền được phép, khớp theo email / tên đăng nhập /
  phần trước @, bật, thứ tự), `sso_links` (gắn sub nhà cung cấp ↔ tài khoản ERP ở lần đầu), `sso_tickets` (mã dùng một lần, lưu băm); lý do đăng nhập sai 'sso_unlinked' / 'sso_error'.
- Luồng: GET /auth/sso/{id}/start (state Data Protection 10 phút + cookie gắn trình duyệt HttpOnly path /api/auth/sso, PKCE S256, nonce) → nhà cung cấp →
  GET /auth/sso/callback (đổi mã bằng client secret + code_verifier, kiểm chữ ký id_token theo JWKS + issuer / audience / hạn / nonce; khoá xoay vòng làm mới một lần)
  → trang web `/#/sso?ticket=` → POST /auth/sso/complete (mã 2 phút, dùng một lần, cùng IP) → khoá / ngừng → IssueSessionAsync (giới hạn IP) phiên 'sso'.
  Lỗi cũng đi qua mã (không đưa câu báo lên địa chỉ trang). Google bắt buộc email_verified + phải khai tên miền; Microsoft không nhận tenant chung, tenant GUID phải khớp tid.
  Đã gắn sub → nhận theo sub (đổi email không ảnh hưởng); tài khoản đã gắn sub khác → từ chối tới khi quản trị gỡ gắn.
- API quản trị (sys.admin): GET /admin/login-security/sso (không trả secret; Redirect URI), POST / PUT / DELETE /sso, POST /sso/{id}/test (đọc cấu hình OpenID),
  GET /sso/links, DELETE /sso/links/{provider}/{user}; nhật ký `sso_provider`. Redirect URI = `App:PublicBaseUrl` hoặc theo Host của yêu cầu.
- Web: nút "Đăng nhập bằng …" ở trang đăng nhập, xử lý `#/sso?ticket=` (xoá khỏi địa chỉ); tab "SSO" ở Phiên đăng nhập. Bổ sung nhãn phương thức phiên LDAP / SSO.
  Vite proxy giữ Host của trình duyệt (`changeOrigin: false`) như nginx.
- Kiểm thử: unit 1178/1178 (SsoTests mới); tsc sạch; t234 OK (nhà cung cấp giả tests/live/fake_oidc.py — RSA tự sinh, ký RS256, kiểm PKCE; cổng 3901);
  ui/erp-234-shot.js OK (cổng 3902, đăng nhập thật qua trình duyệt, đã xem ảnh); reg237 41/41.
- File: Sql/190_sso.sql, Domain/Sso.cs, Features/SsoEndpoints.cs (mới), Domain/LoginSecurity.cs, Domain/Mfa.cs, Features/LoginSecurityEndpoints.cs,
  SystemEndpoints.cs, Program.cs, web Login.tsx, SsoScreens.tsx (mới), LoginSessionsScreen.tsx, registry.tsx, app.css, vite.config.ts,
  tests fake_oidc.py, t234.py, ui/erp-234-shot.js, SsoTests.cs.

## 2026-12-13 — Claude — Đăng nhập LDAP / Active Directory (189) — đợt "Hệ thống / AI" (A4, phần 2/3)
- Người dùng: chỉ khớp tài khoản ERP có sẵn (không tự tạo); LDAP vẫn theo 2 lớp ERP. Thư viện Novell.Directory.Ldap.NETStandard 4.0.0 (MIT).
- 189: bảng một dòng `ldap_settings` (máy chủ, cổng, SSL, bind DN + mật khẩu mã hoá Data Protection, base DN, bộ lọc / thuộc tính, khớp theo tên đăng nhập / email,
  dự phòng mật khẩu ERP khi máy chủ sập — mặc định tắt, lần đồng bộ cuối); `mfa_challenges.first_factor`; lý do đăng nhập sai 'ldap_unlinked' / 'ldap_disabled' / 'ldap_down'.
- Đăng nhập: bật LDAP thì tìm người trên thư mục trước (bind dịch vụ → tìm theo bộ lọc, giá trị thoát RFC 4515 → bind người dùng). Có trên thư mục → chỉ mật khẩu
  công ty (mật khẩu ERP không dùng được); không có → mật khẩu ERP. Khoá ERP kiểm TRƯỚC khi gửi mật khẩu lên AD; sai mật khẩu AD tăng đếm sai của tài khoản ERP khớp.
  Chưa có tài khoản ERP / vô hiệu trên AD (userAccountControl bit 2) → 403. Máy chủ sập → 503, trừ quản trị (vào bằng mật khẩu ERP) hoặc khi bật dự phòng.
  Sau đó như thường: tài khoản ngừng, giới hạn IP, 2 lớp (phiên 'ldap-mfa-…' / 'ldap-trusted-device'), phiên 'ldap'; không bắt đổi / không nhắc hết hạn mật khẩu ERP.
- API (sys.admin): GET / PUT `/admin/login-security/ldap` (không trả mật khẩu bind; để trống = giữ, có ô xoá; nhật ký `ldap_settings`), POST `ldap/test`
  (kết nối + tìm thử), POST `ldap/sync?apply=` (≤ 5000 người; apply khoá tài khoản ERP của người vô hiệu trên AD + kết thúc phiên, không khoá người đang làm).
- Web: tab "LDAP / AD" ở Phiên đăng nhập (cảnh báo không SSL, kiểm tra, đồng bộ xem danh sách / khoá).
- Kiểm thử: unit 1171/1171 (LdapTests mới); tsc sạch; t233 OK (máy chủ LDAP giả tests/live/fake_ldap.py, cổng 3899); ui/erp-233-shot.js OK (cổng 3900, đã xem ảnh); reg236 40/40.
- File: csproj, Sql/189_ldap.sql, Domain/Ldap.cs, Features/LdapEndpoints.cs (mới), Domain/LoginSecurity.cs, Features/LoginSecurityEndpoints.cs, MfaEndpoints.cs,
  PasswordPolicyEndpoints.cs, SystemEndpoints.cs, Program.cs, web LdapScreens.tsx (mới), LoginSessionsScreen.tsx, registry.tsx,
  tests fake_ldap.py, t233.py, ui/erp-233-shot.js, LdapTests.cs.

## 2026-12-13 — Claude — Giới hạn IP (188) — đợt "Hệ thống / AI" (A4, phần 1/3)
- Người dùng chọn A4 đủ 3 phần (SSO OIDC, LDAP / AD, giới hạn IP); IP: dải chung + theo vai trò (miễn / dải riêng), chặn khi đăng nhập. HRM không có giới hạn IP — làm mới.
- 188: `login_policy.ip_enabled / ip_ranges (jsonb [{range, note}]) / ip_admins_exempt`, `roles.ip_exempt / ip_ranges`; thêm lý do 'ip' cho phiên kết thúc và đăng nhập sai.
- `Domain/IpAccess.cs`: dải = một IP (v4 / v6), CIDR (phải là đầu dải), khoảng IPv4 đầu-cuối; không nhận IPv4 rút gọn (10.1); IPv4 ánh xạ IPv6 so như IPv4;
  ≤ 200 dải, ghi chú ≤ 100. Quy tắc: tắt → được; quản trị + miễn quản trị → được; vai trò miễn → được; không biết IP → chặn; còn lại dải chung ∪ dải vai trò.
- `IpAccessGuard`: kiểm ở /auth/login (sau mật khẩu đúng — sai mật khẩu vẫn báo sai mật khẩu, ngoài dải ghi login_failures 'ip' + 403), ở `IssueSessionAsync`
  (mọi đường cấp phiên) và mỗi yêu cầu (OnTokenValidated → kết thúc phiên lý do 'ip', 401 kèm IP). Khẩn cấp: `IpAccess__Disabled=true`.
- API (sys.admin): GET / PUT `/admin/login-security/ip-policy` (không cho lưu chính sách chặn chính người lưu; nhật ký `ip_policy`), POST `ip-policy/test` (bản nháp).
- Web: tab "Giới hạn IP" ở Phiên đăng nhập (dải chung + ghi chú, "Thêm IP đang dùng", vai trò miễn / dải riêng, thử địa chỉ).
- Kiểm thử: unit 1159/1159 (IpAccessTests 21 mới); tsc sạch; t232 OK (giả IP bằng X-Forwarded-For); ui/erp-232-shot.js OK (đã xem ảnh); reg235 39/39.
- File: Sql/188_ip_access.sql, Domain/IpAccess.cs, Features/IpAccessEndpoints.cs (mới), Domain/LoginSecurity.cs, Features/LoginSecurityEndpoints.cs,
  Features/SystemEndpoints.cs, Program.cs, web IpAccessScreens.tsx (mới), LoginSessionsScreen.tsx, registry.tsx, tests t232.py, ui/erp-232-shot.js, IpAccessTests.cs.

## 2026-12-13 — Claude — Trợ lý trả lời dạng luồng + nút Dừng (187) — đợt "Hệ thống / AI" (B5)
- `AiGateway.CallAsync` thêm `stream: AiStreamObserver`: Claude `Beta.Messages.CreateStreaming` → `AnthropicStreamAccumulator` (sự kiện thô: text / thinking + chữ ký /
  tool_use ghép input_json_delta, JSON hỏng → {}; khối lạ giữ nguyên; sau khối fallback bỏ khối không phải text trước nó; usage cộng iterations; sự kiện error → 503);
  chuẩn OpenAI `stream=true` + `stream_options.include_usage`, đọc "data:" (ResponseHeadersRead) → `OpenAiStreamAccumulator` (tool_calls theo index) → `FromOpenAi`.
- `ChatAsync(..., IChatSink? sink)` dùng chung cho gọi thường và luồng; `POST /assistant/chat/stream` (SSE, mở luồng ở sự kiện start; lỗi trước đó JSON thường,
  sau đó sự kiện error). Sự kiện: start, delta (đã đổi [ĐT:mã] qua `StreamUnmasker`), reset (chữ mở đầu trước khi tra cứu), tool, tool_done, done.
- Dừng (huỷ yêu cầu): lưu phần đã viết + "(Đã dừng.)" (bản che gửi lại mô hình, bản hiện tên thật), khép tool_use dở; nhật ký `cancelled` với token đã biết
  (Claude: token đọc từ message_start; OpenAI: 0 vì chuẩn này báo ở cuối). Lưu bằng CancellationToken.None. Đã kiểm: máy AI giả thấy kết nối bị ngắt sau ~0,6 s.
- 187: thêm 'cancelled' vào `ai_usage_status_check`; nhãn "Người dùng dừng" + lọc nhật ký.
- Web: `postStream` (lib/api.ts, fetch + đọc SSE, 401 như api()); Hỏi đáp hiện chữ dần + con trỏ, "Đang tra: …", nút Dừng thay nút Gửi.
- fake_ai.py: trả SSE đúng khuôn hai chuẩn khi stream=true; "chậm" (40 đoạn × 0,25 s, cắt đôi mã [ĐT:…]); "suy nghĩ" (khối thinking chữ ký sig-abc, kiểm gửi lại).
- Kiểm thử: unit 1138/1138 (AiStreamingTests 9 mới); tsc sạch; t231 OK; ui/erp-231-shot.js OK (đã xem ảnh đang chảy / đã dừng / tra cứu / nhật ký); reg234 38/38.
- File: Sql/187_ai_usage_cancelled.sql, Features/AiStreaming.cs (mới), Features/AiGateway.cs, Features/AssistantEndpoints.cs, Domain/AiAdmin.cs,
  web lib/api.ts, AssistantScreen.tsx, AiAdminScreen.tsx, styles/app.css, tests/live/fake_ai.py, t231.py, ui/erp-231-shot.js, AiStreamingTests.cs.

## 2026-12-13 — Claude — Cấu hình trợ lý + kho kiến thức (186) — đợt "Hệ thống / AI" (B3)
- Người dùng chọn: chung hệ thống + riêng từng đơn vị; tài liệu nhập chữ / .txt / .md / Word / PDF; tài liệu chung cho mọi đơn vị, riêng chỉ cho đơn vị đó.
- 186: `ai_assistant_settings` (company_id null = chung, unique nulls not distinct; tên ≤ 60, lời chào ≤ 500, ≤ 6 gợi ý × 150, hướng dẫn ≤ 8000, công cụ tắt,
  `pinned_max_chars` 0–50.000 mặc định 12.000 — chỉ dùng ở dòng chung); `ai_knowledge` (chung / riêng, tên ≤ 300, nội dung ≤ 200.000, nguồn text / txt / md / docx / pdf,
  tên tệp, ghim, đang dùng).
- Gộp (`AssistantConfig.Merge`): tên / lời chào / gợi ý — đơn vị đặt thì thay chung, chung thay mặc định; hướng dẫn — chung rồi đơn vị (thẻ `<huong_dan_chung>`,
  `<huong_dan_don_vi>`), đặt SAU quy tắc cố định và ghi rõ "quy tắc ở trên được ưu tiên"; công cụ tắt = hợp. Chỉ áp cho hỏi đáp (nhận xét tài chính giữ nguyên).
- Kho kiến thức (`KnowledgeBase`): chia đoạn ~900 ký tự theo đoạn / dòng; tìm theo từ đã bỏ dấu, bỏ từ phổ biến, điểm IDF × (1 + log tần suất) + từ trong tiêu đề
  + cụm hai từ, phải khớp ≥ nửa số từ, lấy 4 đoạn; tài liệu ghim vào chỉ dẫn hệ thống theo giới hạn ký tự (tài liệu cuối cắt, ghi "cắt bớt"). Công cụ mới
  `knowledge_search` (quyền ai.use, tra tài liệu đang dùng của đơn vị + chung, trích [Nguồn: tên]); kho trống thì không gửi công cụ. Ghim + hướng dẫn + kết quả
  tra đều qua `AiMasker`.
- Đọc tệp: .txt / .md UTF-8 (có / không BOM, sai mã → báo), .docx (word/document.xml, đoạn xuống dòng, ô bảng " | ", cấm DTD — chặn XXE, giới hạn 50 MB XML),
  .pdf có lớp chữ (`PdfText.Lines`, 500 trang); .doc cũ / định dạng khác / PDF ảnh quét → báo; tệp ≤ 10 MB; quá 200.000 ký tự lấy phần đầu + cảnh báo.
- API (/admin/ai, ai.admin): GET / PUT / DELETE `assistant-config/{scope}` (0 = chung; trả hiệu lực từng đơn vị), `knowledge` (danh sách, xem, thêm, sửa, xoá),
  `knowledge/extract` (đọc tệp để xem / sửa trước khi lưu), `knowledge/search` (thử tìm như trợ lý, đã che + tài liệu ghim nào được đưa vào). Nhật ký kiểm toán.
  `/assistant/status` thêm `assistant {name, greeting, suggestions}`, `knowledge {documents}`; `tools.total` = số công cụ người đủ quyền dùng được (đã trừ tắt / kho trống).
- Web: Quản trị AI thêm tab **Cấu hình trợ lý** (chung / từng đơn vị, ô trống hiện giá trị kế thừa, công cụ tắt ở chung khoá ở đơn vị) và **Kho kiến thức** (lọc
  phạm vi, nhập chữ, tải tệp → xem / sửa → lưu, ghim, thử tìm); Hỏi đáp lấy tên / lời chào / gợi ý từ máy chủ, hiện số tài liệu kho.
- Sửa kèm: đọc .docx bỏ sót thẻ ngắt dòng ngay sau chữ (ReadElementContentAsString đã nhảy nút).
- fake_ai.py: câu có "quy chế" / "định mức" → gọi knowledge_search. t229: 18 công cụ.
- Kiểm thử: unit 1129/1129 (AiKnowledgeTests); tsc sạch; t230 TẤT CẢ OK; t229, t227, t038, t039 đạt; ui/erp-230-shot.js TẤT CẢ OK (đã xem ảnh); reg233 36/36
  (t229 chạy lại sau khi sửa số công cụ).

## 2026-12-13 — Claude — Bảo vệ dữ liệu khi dùng AI (185) — đợt "Hệ thống / AI" (B4)
- Người dùng chọn: che mặc định cả 6 loại (email, điện thoại, CCCD / CMND, số tài khoản ngân hàng, MST, tên đối tượng → mã rồi hiện lại tên thật cho người hỏi);
  từ khoá chặn sửa được, mặc định theo HRM bỏ "số điện thoại", "email cá nhân"; câu bị chặn ghi nhật ký. "Phần Agent làm sau" (AI tạo / sửa chứng từ) — ghi TODO.
- 185: `ai_privacy` (một dòng: 6 cờ che, `blocked_keywords text[]` 15 từ mặc định); `ai_usage.status` thêm `blocked`, cột `masked` (số chỗ đã che, không ghi nội dung).
- `AiMasker` (Domain/AiPrivacy.cs): che trong chữ theo mẫu (email; STK / CMND chỉ khi có chữ dẫn; điện thoại VN di động / cố định; MST 10 / 13 số — có chữ dẫn
  "MST / mã số thuế" thì xét trước điện thoại vì MST đầu 03 trùng dạng di động; CCCD 12 số); tên đối tượng của đơn vị (từ 4 ký tự, dài trước) → `[ĐT:mã]`;
  JSON chỉ đụng giá trị chuỗi (số tiền giữ nguyên), trường email / phone / tax_code / id_number / bank_account… che nguyên giá trị; `Unmask` cho câu trả lời,
  `ToolInput` đổi `[ĐT:mã]` → mã khi mô hình gọi công cụ. Từ khoá: chuẩn hoá bỏ dấu, đ → d, khớp nguyên từ ("Tokenization" không dính "token").
- Hỏi đáp: kiểm từ khoá trước khi gọi (400, không gửi AI, nhật ký `blocked`); gửi câu đã che (người dùng thấy câu gốc; lịch sử gửi lại mô hình lưu bản che),
  kết quả công cụ che, câu trả lời hiện tên thật; lời dặn trong system prompt. Nhận xét tài chính che số liệu gửi đi; endpoint nhận xét thêm yêu cầu `report.view`.
- **Lỗ hổng quyền đã vá**: trước đây trợ lý dùng mọi công cụ bất kể quyền người hỏi. Nay `AssistantTools.ToolPerms` (find_accounts → cat.view, find_vouchers →
  voucher.view, customer_segments → crm.view, còn lại report.view; công cụ chưa khai báo → sys.admin): chỉ gửi công cụ có quyền, `RunAsync` chặn lần nữa phía máy chủ.
- `AssistantTools.Json` không thoát chữ Việt (\uXXXX) — đỡ token khi gửi kết quả công cụ.
- API: GET / PUT `/admin/ai/privacy` (kèm bảng quyền công cụ, kiểm từ khoá ≤ 200 × 100 ký tự, bỏ trùng; nhật ký kiểm toán), POST `/admin/ai/privacy/preview` (thử che,
  không gọi AI); `/assistant/status` thêm `tools {allowed, total}`, `privacy`; nhật ký `masked`; KPI bị chặn gồm `blocked`.
- Web: Quản trị AI thêm tab **Bảo vệ dữ liệu** (6 ô che, danh sách từ khoá, thử che theo đơn vị, bảng quyền công cụ); nhật ký thêm cột số chỗ che, lọc "Chặn theo
  từ khoá"; Hỏi đáp ghi chú có che và số công cụ dùng được theo quyền.
- fake_ai.py: kịch bản "công nợ" gọi partner_balances (cả khi không được gửi nếu có chữ "ép") để thử chặn phía máy chủ. t227: vai trò thử thêm cat.view, report.view.
- Kiểm thử: unit 1118/1118 (AiPrivacyTests); tsc sạch; t229 TẤT CẢ OK; t227, t038, t039 đạt; ui/erp-229-shot.js TẤT CẢ OK (đã xem ảnh); reg232 36/36 rc=0 bad=0.

## 2026-12-13 — Claude — Chính sách mật khẩu (184) — đợt "Hệ thống / AI" (A3)
- Người dùng chọn: mặc định giữ quy tắc cũ (8 ký tự, có chữ và số, không hết hạn, không cấm dùng lại); mật khẩu cũ không đạt / hết hạn **chỉ nhắc, vẫn cho vào**;
  mật khẩu do quản trị đặt **mặc định bắt đổi** ở lần đăng nhập đầu (bỏ chọn được từng lần); thêm chặn mật khẩu phổ biến + nhắc trước khi hết hạn.
- 184: `login_policy.pw_*` (độ dài 8–64, chữ cái / chữ hoa / chữ thường / chữ số / ký tự đặc biệt, hết hạn 0–365 ngày, nhắc trước 1–60 ngày (mặc định 7, chỉ có tác dụng
  khi bật hết hạn), không dùng lại 0–24 mật khẩu gần nhất, chặn mật khẩu phổ biến — mặc định tắt để nâng cấp không đổi gì, bắt đổi khi quản trị đặt — mặc định bật);
  `users.must_change_password / password_changed_at` (tài khoản cũ tính từ lúc nâng cấp) `/ password_policy_ok`; `password_history` (băm, giữ 24); `password_change_challenges`.
- Danh sách mật khẩu phổ biến: SecLists 10k-most-common (MIT, ghi nguồn + giấy phép trong tệp) nhúng vào dll (`Security/common-passwords.txt`); khớp không phân biệt
  hoa thường, cả phần chữ sau khi bỏ số / ký tự ở đầu cuối (từ 4 chữ: "Admin@123" → "admin").
- Đăng nhập: mật khẩu đúng → ghi `password_policy_ok`; cấp phiên (`IssueSessionAsync` — mọi đường: mật khẩu, lớp 2, thiết bị tin cậy) mà `must_change_password` → trả
  `{password_change: {challenge, rules, policy, recovery_codes}}`, chưa cấp phiên; `/auth/password-change/complete` (10 phút, 5 lần, phải khác mật khẩu hiện tại) → phiên.
  Tự đổi `/auth/change-password`: quy tắc + không dùng lại; bật hết hạn thì phải khác mật khẩu hiện tại. `/auth/me/password`: tình trạng (đạt / sắp hết hạn / đã hết
  hạn / không đạt / phải đổi) + quy tắc. Quản trị: `/admin/login-security/password-policy`, `password/users`, `password/users/{id}/require-change`; POST / PUT `/users`
  thêm `must_change_password` (bỏ trống = theo chính sách khi có đặt mật khẩu, giữ nguyên khi không đặt; quản trị tự đặt cho mình thì không bắt).
- Web: bước **Đặt mật khẩu mới** ở màn đăng nhập (danh sách điều kiện đạt / chưa), hộp Đổi mật khẩu theo chính sách, thanh nhắc trên cùng (để sau = ẩn tới lần đăng nhập
  sau), hộp người dùng có ô "Bắt đổi mật khẩu ở lần đăng nhập tới" + quy tắc dưới ô mật khẩu, cột phải đổi / đổi lần cuối; Phiên đăng nhập thêm tab **Mật khẩu** (tình
  trạng từng tài khoản, yêu cầu / bỏ yêu cầu đổi, chính sách mật khẩu). CatalogSpec thêm `loadDefaults`, `onFieldChange`, FieldDef `helpAsync`.
- 23 kịch bản live tạo người dùng rồi đăng nhập thêm `"must_change_password": False` (mặc định giờ bắt đổi).
- Kiểm thử: unit 1093/1093 (PasswordPolicyTests); tsc sạch; t228 TẤT CẢ OK; ui/erp-228-shot.js TẤT CẢ OK (sửa ngày trên thanh nhắc theo dd/MM/yyyy cố định);
  reg231 35/35 rc=0 bad=0; các kịch bản đã sửa ngoài bộ hồi quy t024, t088, t089, t099, t138, t141, t156, t213, t214, t215 đạt; t070 / t071 đạt khi admin không có
  email (CSDL dev đang có `admin@test.local` từ t014 — thư gửi thêm cho admin, không liên quan 184).

## 2026-12-13 — Claude — Quản trị AI (183) — đợt "Hệ thống / AI" (B1 + B2)
- 183: `ai_settings` (bật / tắt chung, hạn mức mặc định token / người / tháng, 0 = không giới hạn — mặc định 0, quản trị tự đặt), `ai_providers` (một dòng mặc định hệ thống
  company_id null + một dòng riêng mỗi đơn vị; loại anthropic / openai (giao thức chat completions — OpenAI, Azure OpenAI, Ollama, LM Studio, vLLM…), mô hình, địa chỉ,
  khoá mã hoá Data Protection purpose "ScarletSails.Erp.AiKey.v1", mức suy nghĩ chỉ Claude, số token trả lời tối đa 256–64000, đang dùng), `ai_user_quotas` (null =
  mặc định, 0 = không giới hạn, tạm ngừng), `ai_usage` (nhật ký: chức năng chat / insights / test, nguồn cấu hình, token đọc / viết, kết quả ok / error / quota /
  disabled, thời gian; **không ghi nội dung câu hỏi**). Quyền mới `ai.insights` (cấp cho vai trò đã có ai.use), `ai.admin` (cấp cho vai trò có sys.admin).
- `AiGateway`: chọn nhà cung cấp theo thứ tự cấu hình đơn vị (đang dùng) → mặc định hệ thống → cấu hình máy chủ `Assistant:*`; gọi Claude qua SDK (công cụ, mức suy
  nghĩ, dự phòng phía máy chủ như trước) hoặc chat completions (đổi khối tool_use / tool_result ↔ tool_calls / role tool, finish_reason → stop); kiểm hạn mức trước
  khi gọi (429 hết hạn mức / 403 tạm ngừng, ghi nhật ký). Kiểm tra địa chỉ: bắt buộc https, http chỉ cho máy chủ cục bộ; không cho thông tin đăng nhập trong URL.
- `/admin/ai/*`: settings, presets, providers (khoá che ••••4 ký tự cuối, để trống = giữ khoá, clear_key; nhật ký kiểm toán chỉ ghi giữ / đổi / xoá khoá), test kết
  nối, quotas, roles (ma trận 3 quyền AI), summary (KPI, theo ngày / chức năng / người dùng / đơn vị / mô hình), usage. `/assistant/status` trả nhà cung cấp + hạn mức.
- Web: màn **Trợ lý AI › Quản trị AI** (5 tab: thống kê sử dụng + biểu đồ ngày, nhà cung cấp AI + hộp cấu hình có mẫu điền sẵn, hạn mức người dùng, quyền AI theo
  vai trò, nhật ký); trợ lý hiện nhà cung cấp và token đã dùng trong tháng; Nhận xét tình hình tài chính / báo cáo phân tích cần quyền ai.insights.
- Lỗi bắt được khi thử: SDK Anthropic 13 gửi khoá qua `Authorization: Bearer` (không phải x-api-key) — máy chủ giả nhận cả hai.
- Kiểm thử: unit 1075/1075 (AiAdminTests: địa chỉ cục bộ, kiểm tra cấu hình, hạn mức, chuyển đổi tin nhắn / phản hồi chat completions); tsc sạch; t227 TẤT CẢ OK
  (máy chủ AI giả `tests/live/fake_ai.py` cổng 9555); t038 / t039 đạt; ui/erp-227-shot.js TẤT CẢ OK; reg230 34/34 rc=0 bad=0.

## 2026-12-13 — Claude — Xác thực 2 lớp (182) — đợt "Hệ thống / AI" (A2)
- 182: `login_policy.mfa_*` (chế độ tắt / người dùng tự bật / bắt buộc theo vai trò (+ tài khoản quản trị) / tất cả — mặc định **tắt**; cho dùng ứng dụng xác thực /
  mã email; ghi nhớ thiết bị 0–365 ngày, mặc định 30 như HRM; **đơn vị có cấu hình thư dùng gửi mã** — ERP cấu hình thư theo đơn vị nên quản trị chọn, không tự suy),
  `user_mfa` (bí mật TOTP mã hoá Data Protection, bước đã dùng, băm mã khôi phục), `mfa_challenges`, `mfa_trusted_devices`; login_failures thêm lý do `mfa`.
- Đăng nhập: mật khẩu đúng + phải qua lớp 2 → trả `{mfa: {challenge, methods, can_enroll, must_enroll, email_masked, trusted_days}}`, chưa cấp phiên; thiết bị tin cậy
  (device_token, máy chủ giữ băm) bỏ qua. `/auth/mfa/send-email` (5 phút, gửi lại sau 60 giây, tối đa 5 lần), `/auth/mfa/enroll` (bắt buộc mà chưa cài: QR ngay ở
  bước đăng nhập), `/auth/mfa/verify` (totp ±30 giây chống dùng lại / email / recovery / enroll; thử thách 10 phút, 5 lần). Mã sai cộng `users.failed_count` → khoá
  theo chính sách phiên (khác HRM: HRM chỉ giới hạn 5 lần mỗi thử thách). Cấp phiên dùng chung `SystemEndpoints.IssueSessionAsync` (method mfa-totp / mfa-email /
  mfa-recovery / mfa-enroll / trusted-device). Tự cài: `/auth/me/mfa` (+ setup, confirm, recovery-codes cần mã ứng dụng, disable cần mật khẩu — chặn khi bắt buộc
  mà không còn email, thiết bị). Quản trị: `/admin/login-security/mfa-policy` (chặn chính sách làm chính quản trị không đăng nhập được, trả danh sách tài khoản không
  có cách xác minh), `mfa/users`, `mfa/users/{id}/reset`, `mfa/devices`. Quản trị đặt lại mật khẩu → bỏ tin cậy thiết bị.
- Data Protection (`DataProtection:KeysPath`, SetApplicationName) + QRCoder 1.6.0 (MIT). deploy: erp.env.example, StateDirectory trong unit systemd, backup-db.sh
  sao lưu thư mục khoá.
- Web: màn đăng nhập bước 2 (chọn cách, gửi mã email, QR cài ứng dụng, tin cậy thiết bị, hiện 10 mã khôi phục sau khi cài); menu tài khoản **Xác thực 2 lớp**;
  Phiên đăng nhập thêm tab **Xác thực 2 lớp** (tài khoản / thiết bị tin cậy / chính sách 2 lớp), cột cách đăng nhập. Sửa: hộp thoại mở từ thanh trên cùng (đổi mật
  khẩu, phiên của tôi) bị chữ trắng trên nền trắng — `.dlg` đặt màu chữ riêng.
- Lỗi bắt được khi thử: Dapper không dựng record có tham số `int[]` / `string[]` (đăng nhập 500) → đọc dynamic / lớp có setter.
- Kiểm thử: unit 1070/1070 (MfaTests: vector RFC 6238, Base32, cửa sổ / dùng lại, bắt buộc theo chế độ, phương thức, mã khôi phục, chính sách); tsc sạch; t226 TẤT CẢ
  OK (máy chủ SMTP giả trong script); ui/erp-226-shot.js TẤT CẢ OK; reg229 33/33 rc=0 bad=0 (giống reg228 trừ mã vật tư).

## 2026-12-13 — Claude — Phiên đăng nhập (181) — đợt "Hệ thống / AI" tham khảo HRM
- Người dùng: tham khảo 2 module Hệ thống và AI của HRM (canhbuomdo.com; đọc mã nguồn D:\Aplication\Lotus-System, không sửa) rồi áp sang ERP; đã đề xuất
  danh sách A (bảo mật đăng nhập), B (AI), C (vận hành / nhật ký), D (quy trình / thông báo); người dùng chọn: **"làm phiên đăng nhập, 2 lớp, quản trị AI trước"**.
  Mục 6 ủy nhiệm phần còn lại: "cái này sau nha" (TODO).
- 181: `login_policy` (một dòng: một phiên mỗi tài khoản — mặc định bật như HRM, thời hạn phiên 10 giờ = Jwt:Hours cũ, không thao tác 0 = tắt, khoá sau 5 lần sai,
  khoá 10 phút như ERP cũ — 0 = chờ quản trị mở, giữ lịch sử 180 ngày như HRM), `login_sessions` (sid trong token), `login_failures`, `users.failed_count /
  locked_at / locked_until`. `SessionGuard` kiểm phiên ở OnTokenValidated (đệm 15 giây, cập nhật last_seen mỗi phút) → 401 `{message, code: session_ended}` kèm lý do.
  Đăng nhập: khoá theo tài khoản (kiểm trước mật khẩu — 423), tên không tồn tại vẫn chặn theo tên + IP trong bộ nhớ; ghi đăng nhập sai. Khoá tài khoản / quản trị
  đặt lại mật khẩu (kèm mở khoá) → kết thúc mọi phiên; tự đổi mật khẩu → kết thúc phiên khác. `/auth/logout`, `/auth/me/sessions` (+ kết thúc phiên khác),
  `/admin/login-security/*` (policy, sessions, history, failures, locked, revoke, unlock). ForwardedHeaders (nginx cùng máy) để ghi đúng IP.
- Web: **Hệ thống › Phiên đăng nhập** (đang hoạt động / lịch sử / đăng nhập sai / tài khoản bị khoá / chính sách); menu tài khoản "Phiên đăng nhập của tôi";
  màn đăng nhập báo lý do phiên kết thúc; đăng xuất gọi máy chủ; Người dùng thêm cột Đăng nhập (online / khoá).
- Không chép từ HRM: mật khẩu đặt lại lưu chữ thường. Kiểm thử: unit 1057/1057; tsc sạch; t225 TẤT CẢ OK; ui/erp-225-shot.js TẤT CẢ OK; reg228 32/32 (thêm
  t134 t184 t211 t212) rc=0 bad=0.

## 2026-12-13 — Claude — Mục 6 ủy nhiệm lập hoá đơn trên 01/ĐKTĐ-HĐĐT (180)
- Người dùng: "làm tiếp mục 6 ủy nhiệm lập hoá đơn trên 01/ĐKTĐ". Căn cứ: Điều 9 TT 91/2026/TT-BTC (khoản 1 nguyên tắc, khoản 2 nội dung hợp đồng ủy nhiệm,
  khoản 3: ủy nhiệm là thay đổi thông tin đăng ký, dùng 01/ĐKTĐ-HĐĐT kể cả chấm dứt trước hạn; bên ủy nhiệm điền thông tin bên nhận, bên nhận điền bên ủy nhiệm ở cột 5
  mục 6; mục 5 khai chứng thư số của cả hai bên); mẫu mục 6 Phụ lục III (cột 1–10); QĐ 1233/QĐ-CT Phần II mục I.2 (tờ khai riêng, LDKUNhiem 1 / 2, DSCTSSDung,
  DSDKUNhiem — mọi thẻ DKUNhiem bắt buộc trừ STT) + thông điệp loại 9; ký hiệu mẫu 1–9, chữ T/D/L/M/N/B/G/H/X/F (Phụ lục I TT 91).
- 180: `einvoice_registrations.delegation_role` (null / delegator / receiver, chỉ với kind = change), `delegations jsonb`. Domain `EInvoiceDelegation`,
  `ValidateDelegation`, `BuildDelegationXml`; thông tin chung dùng chung `CheckHeaderTt91`. API: tờ khai ủy nhiệm bỏ mục 1–4, 7, 8; "đăng ký hiện hành"
  (trạng thái, điền sẵn, cảnh báo ký hiệu, chứng thư sắp hết hạn, 01/TH-HĐĐT) không tính tờ khai ủy nhiệm; sổ thông báo ghi rõ "ủy nhiệm / nhận ủy nhiệm".
- Web: hộp tờ khai thêm "Nội dung tờ khai" (đăng ký / ủy nhiệm / nhận ủy nhiệm) — chọn ủy nhiệm thì ẩn mục 1–4, 7, 8, hiện bảng mục 6 (cột 5 đổi theo vai trò,
  chọn mẫu gợi ý tên loại hoá đơn, ký hiệu in hoa); chi tiết tờ khai hiện bảng mục 6.
- Kiểm thử: unit 1052/1052 (EInvoiceDelegationTests); tsc sạch; t224 TẤT CẢ OK; ui/erp-224-shot.js TẤT CẢ OK; reg227 27/27 rc=0 bad=0, mốc sau clean như reg226.
- Chưa làm (TODO): kết quả CQT theo từng đối tác (thông điệp 12 — DSTTUNhiem theo MST), áp ủy nhiệm khi lập hoá đơn (TDVNUNLHDon / MSTDVNUNLHDon trên XML hoá
  đơn, bên nhận ký thay), danh sách hộ / cá nhân kinh doanh ủy nhiệm (điểm c khoản 3), cảnh báo hết thời hạn ủy nhiệm.

## 2026-12-13 — Claude — Sổ thông báo của cơ quan thuế (179)
- Người dùng: "PXK thay thế không cần căn cứ ok, làm tiếp phần 4" (ghi TODO). Căn cứ: Phụ lục IV TT 91/2026/TT-BTC — 01/TB-TNĐT, 01/TB-ĐKĐT (Điều 15),
  01/TB-SSĐT, 01/TB-RSĐT (khoản 3, 4 Điều 10: CQT phát hiện hoá đơn lập sai → người bán rà soát, điều chỉnh / thay thế; mẫu ghi "trong thời gian 02 ngày kể từ
  ngày nhận được thông báo … thực hiện thông báo với cơ quan thuế"; 04/SS cột (8) "giải trình" khi CQT thông báo), 01/TB-KTDL, 01/TB-BSTT-NNT ("trước ngày …"),
  01/TB-NSD / 01/TB-SD / 01/TB-SDPS (Điều 8: dùng hoá đơn từ khi ngừng có hiệu lực là không hợp pháp), 01/TB-KTT.
- 179: `einvoice_tax_notices`, `einvoice_tax_notice_lines`. Domain `TaxNoticeRules`; API `/einvoice/tax-notices` (forms, danh sách năm + đang mở năm trước + kết quả từ
  01/ĐKTĐ / 04/SS / 01/TH-HĐĐT, ghi / sửa / xoá, đã xử lý / mở lại, lập 04/SS giải trình từ RSĐT); chặn phát hành theo 01/TB-NSD; việc cần làm.
- Web: **Hoá đơn › Xử lý sai sót › Sổ thông báo của cơ quan thuế** (`invoice/tax-notices`).
- Chưa làm (TODO): nhận thông báo tự động từ nhà cung cấp, đính kèm tệp, TThai 4 của 01/TH-HĐĐT.
- Người dùng 13/12 (sau commit): "2 ngày lịch ok, KTT chỉ nhắc việc là được" — giữ nguyên cách làm, ghi TODO_AI.
- Test: tsc sạch; unit 1046/1046 (EInvoiceTaxNoticeTests); t223 mới; hồi quy reg226 26/26 đạt, nền sạch; ui/erp-tax-notice-shot.js TẤT CẢ OK.

## 2026-12-13 — Claude — Căn cứ với người mua khi xử lý hoá đơn lập sai + bảng kê chiết khấu thương mại (178)
- Người dùng: "bỏ qua TH-DT và TTGD, làm tiếp phần 3" (ghi TODO). Căn cứ: điểm b khoản 1 Điều 10 TT 91/2026/TT-BTC (trước khi điều chỉnh / thay thế hoá đơn lập
  sai: văn bản thoả thuận ghi rõ sai sót với người mua là tổ chức, hộ / cá nhân kinh doanh; thông báo người mua cá nhân hoặc trên trang thông tin điện tử của người
  bán; không bắt buộc với dữ liệu chuyển theo bảng tổng hợp a.1 / bảng chi tiết a.2, sàn thương mại điện tử / nền tảng số); điểm b khoản 5 Điều 10 (chiết khấu theo
  số lượng / doanh số: hoá đơn điều chỉnh kèm bảng kê số hoá đơn, số tiền, tiền thuế điều chỉnh, lưu tại đơn vị — không có mẫu); QĐ 1233 TTHDLQuan (TCHDon 5).
- 178: `einvoices.buyer_ack_kind` (agreement / notice / website / platform); dữ liệu cũ có văn bản → agreement.
- `BuyerAckRules` + kiểm tra trong `IssueAsync` (lý do 13 / 14, kể cả hoá đơn theo bảng kê 01/BK-ĐCTT; miễn mẫu 6, ký hiệu chuyển theo bảng tổng hợp; ngày trong
  khoảng ngày hoá đơn bị xử lý – ngày lập); `IssueInput.BuyerAckKind`. Web: hộp phát hành chọn "Căn cứ với người mua", nhãn đổi theo loại, ghi chú căn cứ pháp lý.
- `RebateListExport`: `GET /rebates/settlements/{sid}/list.xlsx` — bảng kê kèm hoá đơn điều chỉnh (bên bán, cách "hoá đơn điều chỉnh kèm bảng kê"); nút
  "Bảng kê kèm hoá đơn điều chỉnh" ở hộp bảng kê chiết khấu. Bỏ cột doanh số căn cứ (tổng theo dòng khác căn cứ sau trừ hàng trả lại — dễ hiểu nhầm).
- Chưa làm (TODO, cần hỏi): hoá đơn điện tử TCHDon 5 cho chứng từ chiết khấu theo doanh số (QĐ 1233 không nói thẻ bắt buộc); xác nhận phiếu xuất kho thay thế
  không cần căn cứ người mua.
- Test: tsc sạch; unit 1029/1029 (EInvoiceBuyerAckTests mới); t015, t219 thêm bước thiếu / sai căn cứ; t204 thêm Excel bảng kê + 409 cho trừ trên hoá đơn / bên mua;
  t222 ghi chú miễn bảng tổng hợp; hồi quy reg225 25/25 đạt, kết quả dọn giống hệt reg224; ui/erp-223-shot.js TẤT CẢ OK.

## 2026-12-13 — Claude — Bảng tổng hợp dữ liệu hoá đơn điện tử 01/TH-HĐĐT (177)
- Người dùng: "giá vốn ok, không chặn mã 5, làm tiếp phần 2". Phần 2 tách: 01/TH-HĐĐT (lấy từ hoá đơn ERP phát hành) làm trước; 01/TH-DT (casino, điểm q khoản 4
  Điều 9 NĐ 254) và 01/TTGD (dịch vụ cho người tiêu dùng, điểm r) lấy số liệu từ hệ thống nghiệp vụ ngoài — làm sau.
- Căn cứ: điểm a.1 khoản 3 Điều 16 NĐ 254/2026/NĐ-CP (hoá đơn không mã của các ngành; lập theo tháng / quý, gửi chậm nhất hạn tờ khai GTGT), điểm b khoản 6 Điều 4 +
  điểm đ, e khoản 1 Điều 10 TT 91/2026/TT-BTC (sai → điều chỉnh / thay thế trên bảng kỳ sau, không gửi 04/SS; thiếu / sai → bảng bổ sung), mẫu 01/TH-HĐĐT 20 cột,
  QĐ 1233/QĐ-CT Phần II mục IV.1 (thẻ BTHDLieu), IV.5 (bảng kèm bảng kê chỉ một hoá đơn), Phụ lục VII (LKDLieu / KDLieu), IX (TThai); kết quả CQT: 01/TB-KTDL.
- 177: `einvoice_series.summary_transfer` (chỉ ký hiệu K, mẫu 1 / 2; không bỏ được khi hoá đơn đã lên bảng); `einvoice_summaries` (kỳ T / Q, lần đầu / bổ sung lần,
  số thứ tự trong kỳ, loại tiền, loại hàng hoá 2 / 9, ngày, địa danh, bảng kê 01/BK-ĐCTT, nháp → đã gửi → tiếp nhận / không tiếp nhận); `einvoice_summary_rows`
  (bản chụp từng dòng hàng từ XML hoá đơn: người mua, MST, mã khách hàng = mã đối tượng, mặt hàng, SL, chưa thuế, TSuat, thuế, thanh toán, tỷ giá, TThai, hoá đơn liên quan).
- Domain `SummaryRules` (EInvoiceSummary.cs): kỳ, hạn gửi (ngày 20 tháng sau / ngày cuối tháng đầu quý sau, lùi ngày nghỉ), dòng từ XML (thuế từng dòng như 01/BK-ĐCTT,
  chiết khấu thương mại dấu trừ), TThai gốc 0 / điều chỉnh 2 / thay thế 3, kiểm tra, XML. API `/einvoice/summaries`: danh sách, /defaults (kỳ theo kỳ khai GTGT
  của đơn vị, cảnh báo chưa khai phương thức CBTHop trên 01/ĐKTĐ), /pending, lập (bảng chung / bảng riêng theo bảng kê), sửa đầu bảng, lập lại, xoá (không xoá khi có
  bảng lập sau), gửi (theo thứ tự trong kỳ), tiếp nhận / không tiếp nhận (hoá đơn của bảng không tiếp nhận lên lại bảng mới), mở lại, XML, Excel 20 cột.
  04/SS loại 1 chặn hoá đơn đã gửi theo bảng tổng hợp.
- Web: màn **Hoá đơn › Bảng tổng hợp dữ liệu hoá đơn điện tử (01/TH-HĐĐT)** (`invoice/summaries`); danh mục ký hiệu thêm ô / cột "Chuyển dữ liệu theo Bảng tổng hợp".
- Chưa làm (ghi TODO): dòng TThai 4 (giải trình theo thông báo CQT — STBao / NTBao) và 5 (sửa sai do tổng hợp), kỳ điều chỉnh (cột 17 — chỉ cho hoá đơn không ký hiệu),
  phí / lệ phí, giảm trừ khác (hoá đơn ERP không có), tách bảng khi số lượng lớn (chưa thấy giới hạn trong QĐ 1233), gửi qua API nhà cung cấp.
- Test: tsc sạch; unit 1007/1007 (EInvoiceSummaryTests); t222 mới; hồi quy 25 kịch bản (t222 + 24 kịch bản của 176) đạt, nền sạch; ui/erp-222-shot.js OK.

## 2026-12-13 — Claude — Phiếu xuất kho điện tử 03/XKNB, 04/HGĐL (176)
- Người dùng: "tiếp tục làm các mục còn lại trong menu Hoá đơn" (chọn cả 4 phần, làm lần lượt: phiếu xuất kho → bảng tổng hợp → phần còn lại xử lý sai sót →
  sổ thông báo CQT). Căn cứ: khoản 7 Điều 8 NĐ 254/2026/NĐ-CP (chứng từ dùng / quản lý như hoá đơn), điểm g (nội dung phiếu xuất kho, không thuế / tổng thanh
  toán), Phụ lục I TT 91/2026/TT-BTC (mẫu số 6, chữ N = kiêm vận chuyển nội bộ, B = hàng gửi bán đại lý), QĐ 1233/QĐ-CT Phần II mục d / e (XML 2.1.1).
- 176: `einvoice_series.template_code` thêm '6'; `einvoices.transport jsonb` (lệnh điều động, hợp đồng kinh tế, người / phương tiện vận chuyển, kho xuất / nhận,
  người nhận + MST, ghi giá trên 03/XKNB).
- Domain `EInvoiceStock.cs`: `EInvoiceStockRules.Validate` (theo mẫu: 03/XKNB bắt buộc lệnh điều động; 04/HGĐL bắt buộc hợp đồng kinh tế số / ngày, người vận
  chuyển, đại lý + MST; chung: địa chỉ kho xuất / nhận, phương tiện, độ dài QĐ 1233) + `BuildXml` (thứ tự thẻ đúng từng mẫu, không TToan). `SeriesError`: mẫu 6
  chỉ chữ N / B, N / B chỉ cho mẫu 6; ký hiệu mẫu 6 không làm mặc định. PDF `RenderStock` theo mẫu 03/XKNB / 04/HGĐL.
- API `/einvoices/stock` (danh sách CK + phiếu hiệu lực / nháp), `/defaults` (điền từ danh mục kho: địa chỉ, thủ kho; kho TK 157 → đại lý = đối tượng của kho),
  `/prepare`. Dùng chung đường phát hành / cập nhật / thay thế / PDF / XML của einvoices; điều chỉnh bị chặn (lập phiếu thay thế); không ghi số hoá đơn vào
  phiếu CK, không gửi email; CK đã phát hành bị khoá (thông báo riêng cho phiếu xuất kho). Nhà cung cấp phải có `SupportsStockTransfer` (sandbox) — Viettel → 409.
- Giả định cần người dùng xác nhận: đơn giá / thành tiền trên phiếu = **giá vốn xuất kho** của phiếu chuyển kho (04/HGĐL bắt buộc có giá; CK chưa tính giá → báo).
- Web: màn **Hoá đơn › Phiếu xuất kho điện tử** (`invoice/stock-transfers`); danh mục ký hiệu thêm mẫu 6; hộp phát hành hoá đơn bán lọc bỏ ký hiệu mẫu 6.
- Test: tsc sạch; unit 996/996 (EInvoiceStockTests: ký hiệu, kiểm tra từng mẫu, thứ tự thẻ XML N / B, thay thế, ngoại tệ); t221 mới; hồi quy 24 kịch bản
  (t221 t220 t219 t218 t217 t015 t010 t177 t170 t182 t204 t161 t164 t122 t210 t216 t154 t126 t157 t025 t104 t061 t063 t013) đạt, nền sạch; ui/erp-221-shot.js OK.

## 2026-12-13 — Claude — Module Hoá đơn trên thanh bên
- Người dùng hỏi có nên gộp hoá đơn về một menu; đồng ý đề xuất 4 nhóm. Ghi lại mục 6 ủy nhiệm lập hoá đơn (01/ĐKTĐ) để làm sau (TODO_AI).
- `registry.tsx`: ModuleKey `invoice` ("Hoá đơn", icon FileText, sau Mua hàng); 11 màn chuyển module + nhóm, khối riêng theo thứ tự nhóm (thứ tự nhóm = thứ tự
  xuất hiện trong SCREENS); **giữ khoá màn cũ** (`sales/einvoice*`, `purchase/input-invoices`, `purchase/xml-import`) để không vỡ Hay dùng / liên kết / kiểm thử.
  Thông báo lỗi API trỏ "Hoá đơn › Kết nối nhà cung cấp…", "Hoá đơn › Mẫu số, ký hiệu…".
- Test: tsc sạch, build, unit 979/979, ui/erp-invoice-menu-shot.js (4 nhóm đúng thứ tự, đủ 11 màn, Bán hàng / Mua hàng không còn màn đã chuyển, địa chỉ cũ mở
  module Hoá đơn) OK.

## 2026-12-13 — Claude — Tờ khai 01/ĐKTĐ-HĐĐT mẫu TT 91 + XML 2.1.1 (175)
- Người dùng: "làm tiếp nâng 01/ĐKTĐ lên 2.1.1". Căn cứ: QĐ 1233/QĐ-CT Phần II mục I.1 (thứ tự thẻ TTChung / NDTKhai, độ dài, bắt buộc), mẫu 01/ĐKTĐ-HĐĐT Phụ lục III
  TT 91/2026/TT-BTC (mục 1–10), khoản 1 / 2 Điều 11 + khoản 3 Điều 16 NĐ 254/2026, khoản 6 Điều 4 TT 91.
- 175: `einvoice_registrations` thêm rep_phone / rep_id_no / rep_passport / rep_nationality_code (VN) / rep_nationality / rep_birth_date, cash_register_no_code,
  hard_area, public_asset_body, foreign_platform, data_modes text[] (chuyển từ data_mode rồi bỏ cột), providers / transmitters jsonb.
- Domain: `IsLegacy(regDate < 01/7/2026)` → `ValidateLegacy` + `BuildLegacyXml` (2.1.0, chỉ loại / phương thức có trên mẫu cũ); mới `ValidateTt91` + `BuildXml211`
  (TNDDPLuat = signer, DTDDPLuat, CCCDan (VN, 12 số) / SHChieu, MQTNDDPLuat (2 chữ cái) + QTDDPLuat, NSDDPLuat; NLHe / DTLHe không bắt buộc; HTHDon 4 thẻ,
  HTGDLHDDT 5, PThuc 4, LHDSDung 10; CTS TNgay / DNgay `YYYY-MM-DDThh:mm:ss`; TTTCGP / TTTCTN chỉ khi có dòng). Không khai: ủy nhiệm (XML riêng), 9 / 9a / 10.
- API: input nhận data_modes (vẫn nhận data_mode cũ), các trường mới; mẫu cũ từ chối mục chỉ có trên mẫu TT 91; chứng thư giữ giờ (mẫu mới); /defaults điền theo tờ
  khai đã chấp nhận. Web: hộp tờ khai theo mục 1–8 của mẫu, dải cho biết mẫu / XML theo ngày lập, ô ngày giờ chứng thư, bảng tổ chức cung cấp / truyền nhận; cột XML.
- Test: unit 979/979 (thứ tự thẻ, cờ, ngày giờ, kiểm tra, mẫu cũ); t220 mới; t218 bổ sung người đại diện (tờ khai 11/2026 giờ theo mẫu mới); hồi quy 22 kịch bản
  (t220 t219 t218 t217 t015 t010 t177 t170 t182 t204 t161 t164 t122 t210 t216 t154 t126 t157 t025 t104 t061 t063) đạt, nền sạch; ui/erp-220-shot.js, erp-177-shot.js OK.

## 2026-12-13 — Claude — Bảng kê hoá đơn đã lập sai 01/BK-ĐCTT (174)
- Người dùng: "làm tiếp bảng kê 01/BK-ĐCTT" (chọn: số liệu tự lấy từ chứng từ; nhà cung cấp chưa có tài liệu → chặn). Căn cứ: khoản 1b Điều 10 TT 91/2026/TT-BTC
  (nhiều hoá đơn cùng người mua, cùng tháng, cùng sai → một hoá đơn điều chỉnh / thay thế + bảng kê 01/BK-ĐCTT Phụ lục III), điểm a khoản 6 (lần sau theo hình
  thức lần đầu), điểm c khoản 1 (máy tính tiền chỉ thay thế); XML TTHDLQuan TCHDon 3 / 4 + SBKCLQuan (≤ 50) / NBKCLQuan, không có thông tin hoá đơn đơn lẻ (QĐ 1233/QĐ-CT).
- 174: `einvoice_error_lists` (hình thức, số duy nhất / đơn vị, ngày, người mua, mã lý do, lý do), `einvoice_error_list_items` (hoá đơn + chứng từ điều chỉnh, mỗi
  chứng từ một bảng kê), `einvoices.error_list_id` (một hoá đơn xử lý chưa huỷ / bảng kê).
- `ErrorListRules` (Domain/EInvoiceErrorList.cs): dòng trước = XML hoá đơn lập sai (thuế từng dòng tính theo thuế suất, phần lẻ dồn dòng cuối để khớp TThue theo
  thuế suất; chiết khấu TChat 3 âm); thay thế: sau = chứng từ hiện tại (đã sửa); điều chỉnh: chênh lệch = chứng từ HD / TL gắn từng hoá đơn, sau = trước + chênh lệch;
  ghép dòng theo mã, tên, rồi thứ tự cùng dấu; giữ thứ tự dòng hoá đơn gốc; ghi chú tự động như ví dụ mẫu.
- API `/einvoice/error-lists` (+ candidates, prepare, xlsx 28 cột đúng bố cục mẫu). Kiểm tra: hoá đơn còn hiệu lực, không phải hoá đơn điều chỉnh, cùng người mua /
  tháng / kết nối / loại tiền, ngày bảng kê ≥ hoá đơn muộn nhất, không ở bảng kê khác chưa xử lý, không đang có nháp đơn lẻ; điều chỉnh: không cho hoá đơn thay thế,
  chứng từ cùng loại (chỉ tăng / chỉ giảm), TL phải trả lại đúng hoá đơn; thay thế: không cho hoá đơn đã điều chỉnh (6a).
- Hoá đơn xử lý: thay thế gộp chứng từ của mọi hoá đơn trên bảng kê (chứng từ mở để sửa như thay thế đơn lẻ); điều chỉnh gộp chứng từ chênh lệch. Phát hành: ngày
  ≥ ngày bảng kê, kiểm lại hoá đơn còn hiệu lực + cùng kết nối, `SupportsListedInvoices` (chỉ sandbox; Viettel 409); thay thế xong → mọi hoá đơn trên bảng kê "bị thay thế".
  Chặn thay thế / điều chỉnh / lập hoá đơn đơn lẻ cho hoá đơn / chứng từ đang ở bảng kê; PDF ghi "theo bảng kê 01/BK-ĐCTT số …"; thông báo khoá chứng từ bỏ "huỷ hoá đơn".
- Web: màn "Bảng kê hoá đơn đã lập sai (01/BK-ĐCTT)" (nhóm Hoá đơn điện tử) — danh sách, dòng 28 cột rút gọn, hộp lập (người mua, tháng, hoá đơn, chứng từ điều chỉnh,
  mã lý do), lập hoá đơn xử lý, tải Excel; hướng dẫn thoả thuận / thông báo người mua (chưa kiểm tự động).
- Test: unit 975/975 (EInvoiceErrorListTests); t219 + ui/erp-219-shot.js; hồi quy 21 kịch bản (reg221: t219, t218, t217, t015, t010, t177, t170, t182, t204, t161, t164,
  t122, t210, t216, t154, t126, t157, t025, t104, t061, t063) đều đạt, mốc sạch giữ nguyên.

## 2026-12-13 — Claude — XML hoá đơn điện tử 2.1.1 theo QĐ 1233/QĐ-CT (173)
- Người dùng: "làm tiếp bảng kê 01/BK-ĐCTT". Khi tra định dạng hoá đơn điều chỉnh / thay thế nhiều hoá đơn, tìm được Quyết định 1233/QĐ-CT ngày 27/8/2026
  của Cục Thuế (định dạng dữ liệu hoá đơn, chứng từ điện tử 2.1.1 theo NĐ 254/2026 + TT 91/2026, thay QĐ 1306/QĐ-CT; cơ quan thuế nhận song song 2.1.0 đến
  hết 31/12/2026) — đọc nguyên văn bản PDF. Người dùng chọn: tách 2 commit (nâng 2.1.1 trước, bảng kê sau); số liệu bảng kê tự lấy từ chứng từ; Viettel
  chặn hoá đơn cho nhiều hoá đơn tới khi có tài liệu API.
- Hoá đơn: PBan 2.1.1; thẻ bắt buộc HDCTTChinh (mẫu 1) / HDDCKPTQuan (mẫu 2) = 0 (chưa có nghiệp vụ cho thuê tài chính / khu phi thuế quan);
  TTHDLQuan: LHDCLQuan theo ngày lập hoá đơn bị xử lý (Phụ lục VI: 1 = NĐ 123 / NĐ 70, 5 = NĐ 254 từ 01/7/2026), LDDCTThe = mã lý do (Phụ lục XVII, 14 mã).
  173: `einvoices.adjust_reason`. Chọn lý do khi lập thay thế (6 / 13 / 14) / điều chỉnh (1–5, 7–13); mặc định thay thế 13 (máy tính tiền 14), điều chỉnh
  từ TL 5, còn lại 13; hoá đơn máy tính tiền (ký hiệu chữ M) lập sai chỉ thay thế (điểm c khoản 1 Điều 10 TT 91). `GET /einvoices/adjust-reasons`.
- 04/SS: XML 2.1.1 (Phần II mục III khoản 1): Loai (1 thông báo / 2 giải trình — cột 8), MCQT, TCQT, So / NTBCCQT (loại 2), MST, TNNT, DDanh, NTBao; dòng MCCQT,
  KHMSHDon, KHHDon, SHDon, Ngay, LADHDDT (Phụ lục VI), LDo (≤ 255, giải trình kèm số / ngày TB CQT); bắt buộc địa danh + mã CQT. Mẫu Excel cột (7) theo
  Phụ lục VI (trước ghi tên loại theo ký hiệu mẫu). Mẫu trước 01/6/2025 giữ XML cũ (PBan 2.1.0).
- 01/ĐKTĐ giữ PBan 2.1.0 (hằng riêng) — chưa đối chiếu QĐ 1233 + mẫu TT 91, phải làm trước 31/12/2026.
- Test: unit 969/969; t015 (lý do sai → 400, XML 2.1.1 + LDDCTThe 13 / 5, LHDCLQuan 5), t177 (XML 04/SS 2.1.1), ui/erp-177-shot.js (hộp lý do thay thế);
  hồi quy 20 kịch bản.

## 2026-12-13 — Claude — Rà lại 04/SS-HĐĐT theo NĐ 70/2025 → NĐ 254/2026 + TT 91/2026 (172)
- Người dùng: "rà lại 04/SS theo Nghị định 70/2025 nhé". Tra nguyên văn: NĐ 254/2026/NĐ-CP (Điều 43: thay NĐ 123/2020, NĐ 70/2025 từ 01/7/2026) và
  TT 91/2026/TT-BTC (thay TT 32/2025, hiệu lực 01/7/2026) — đọc bản DOCX Công báo. TT 91 Điều 10: khoản 1a (sai tên, địa chỉ, số tiền bằng chữ…, không sai MST /
  số tiền / thuế suất / tiền thuế / hàng hoá → thông báo người mua + gửi 04/SS, không lập lại), 1b (sai còn lại → điều chỉnh / thay thế), 1đ (Bảng tổng hợp → điều
  chỉnh kỳ sau, không gửi 04/SS), khoản 3 (CQT gửi 01/TB-RSĐT → giải trình / điều chỉnh / thay thế); không còn huỷ hoá đơn đã lập; Điều 24: hoá đơn theo NĐ 123 / 70
  cũng điều chỉnh / thay thế. Mẫu 04/SS-HĐĐT Phụ lục III (cùng 9 cột như Phụ lục IA NĐ 70/2025): "THÔNG BÁO HÓA ĐƠN ĐIỆN TỬ ĐÃ LẬP SAI", cột (8) "Thông báo/ Giải
  trình", (9) "Lý do/Thông báo của CQT", ký người mua (nếu có) + người nộp thuế. Điều 3: định dạng dữ liệu do Cục Thuế công bố — chưa tìm được tài liệu XML mới.
- 172: `einvoice_error_notice_lines.nature` thêm `notify` (giữ cancel / adjust / replace cho thông báo cũ).
- `ErrorNoticeRules`: thời kỳ theo ngày thông báo (trước 01/6/2025 mẫu TT 78 + XML cũ; từ 01/6/2025 NĐ 70 Phụ lục IA; từ 01/7/2026 TT 91 Phụ lục III); loại 1 →
  "Thông báo", loại 2 → "Giải trình" (kèm số / ngày 01/TB-RSĐT ở cột 9); không thông báo cho hoá đơn đã bị thay thế / đã huỷ; XML mẫu mới → 409 (không tự dựng).
  `GET /einvoice/error-notices/{id}/xlsx`: mẫu Excel đúng bố cục văn bản (cột 7 = loại hoá đơn theo ký hiệu mẫu, Điều 4 khoản 1 TT 91).
- Huỷ hoá đơn đã phát hành: từ 01/7/2026 → 409 (Điều 10, 24 TT 91); bỏ nháp vẫn được. Web: bỏ hộp / nút / menu huỷ; màn 04/SS đổi tên "đã lập sai", hướng dẫn
  theo Điều 10, cột (8) tự theo loại, nút Tải mẫu (Excel), Tải XML chỉ cho mẫu cũ. Hoá đơn cần xử lý "đã huỷ chưa có 04/SS" chỉ cho hoá đơn lập trước 01/6/2025.
- Test: unit 967/967 (thêm thời kỳ / tính chất / mẫu Excel); t177 (04/SS mẫu mới + Excel + huỷ → 409 + dữ liệu huỷ cũ), t170 (huỷ gộp → 409), t217 (Viettel /
  giả lập huỷ → 409, không gọi huỷ sang Viettel); ui/erp-177-shot.js, ui/erp-217-shot.js UI OK; hồi quy 20 kịch bản.
- Chưa làm: XML 04/SS mẫu mới (chờ Cục Thuế công bố), bảng kê 01/BK-ĐCTT (nhiều hoá đơn sai của một người mua trong tháng), thoả thuận người mua tổ chức / thông
  báo người mua cá nhân trước khi điều chỉnh / thay thế chưa tự kiểm, 6a (đã thay thế thì sau đó chỉ thay thế) chưa chặn chiều thay thế → điều chỉnh, 01/ĐKTĐ
  theo mẫu TT 91 chưa đối chiếu lại.

## 2026-12-13 — Claude — Đồng bộ hoá đơn điện tử với nhà cung cấp (171)
- Người dùng: "tiếp tục làm các mục còn lại trong menu Hóa đơn". Rà lại menu: kết nối (170), khởi tạo mẫu (ký hiệu 130 + mẫu thể hiện của nhà cung cấp),
  01/ĐKTĐ (131), 04/SS (132), hoá đơn không hợp lệ, email (133), lịch sử truyền nhận đã có. Còn: bản thể hiện của nhà cung cấp, trạng thái thanh toán (170 luôn gửi
  "chưa thanh toán"), tự tra mã CQT, thiết lập chữ ký số. Gửi 01/ĐKTĐ / 04/SS qua API nhà cung cấp: không tìm được tài liệu API công khai (chỉ có hướng dẫn
  làm trên cổng Viettel) → chưa làm. Ký số: nhà cung cấp ký bằng HSM (người dùng chọn 170) → không có công cụ ký tại máy; "thiết lập chữ ký số" = cảnh báo
  chứng thư trên tờ khai 01/ĐKTĐ sắp hết hạn.
- Căn cứ API (mã nguồn mở bộ nối cùng nhà cung cấp): getInvoiceRepresentationFile fileType PDF; updatePaymentStatus (supplierTaxCode, invoiceNo, strIssueDate,
  templateCode) / cancelPaymentStatus (supplierTaxCode, invoiceNo, strIssueDate), tham số trên địa chỉ, kiểu form.
- 171: `einvoices.provider_pdf / provider_paid / provider_paid_at` (hoá đơn đã phát hành qua nhà cung cấp thật trước đó → đã gửi "chưa thanh toán");
  `einvoice_settings.auto_refresh / refresh_days / payment_sync / payment_sync_days / cert_warn_days`.
- `IEInvoiceProvider.GetPdfAsync / SupportsPaymentStatus / SetPaymentStatusAsync` (Viettel; giả lập nhận thanh toán không gửi đi đâu). `Features/EInvoiceSync.cs`:
  lấy tệp nhà cung cấp (XML + PDF, chỉ tệp thiếu; có mã CQT mới → lấy lại), "đã thanh toán" theo sổ (mọi chứng từ của hoá đơn đã ghi sổ; Nợ 111 / 112 hoặc phần
  còn nợ theo tuổi nợ = 0), gửi khi khác lần trước, đồng bộ cả đơn vị (tra mã CQT ký hiệu C trong N ngày, lấy tệp thiếu, thanh toán trong N ngày),
  tiến trình nền `EInvoiceSyncWorker` (`EInvoiceSync:Enabled`, `EInvoiceSync:IntervalSeconds` mặc định 600), chứng thư sắp hết hạn → việc cần làm `einvoice-cert`.
  Phát hành gửi kèm trạng thái thanh toán theo sổ. Tải PDF / email: hoá đơn còn hiệu lực dùng bản của nhà cung cấp, đã huỷ / bị thay thế dùng bản phần mềm dựng
  (chữ chìm). API: `/einvoice/sync-settings` (lưu riêng, không bị PUT /settings ghi đè), `/einvoices/{id}/payment`, `/einvoices/{id}/files`, `/einvoices/sync`.
  Chi tiết hoá đơn không trả nội dung PDF (`has_provider_pdf`).
- Màn: Cấu hình HĐĐT thêm thẻ "Đồng bộ với nhà cung cấp, chữ ký số"; Hoá đơn điện tử thêm cột Thanh toán (NCC), nút Đồng bộ nhà cung cấp, menu dòng cập nhật
  thanh toán / lấy lại tệp.
- Kiểm thử: `dotnet test` 965/965 (+1 Viettel PDF / thanh toán); máy chủ giả lập thêm PDF + thanh toán; t218 TẤT CẢ OK; ui/erp-218-shot.js UI OK; hồi quy
  reg218 (t218, t217, t015, t010, t177, t170, t182, t204, t161, t164, t122, t210, t216, t154, t126, t157, t025, t104, t061, t063).

## 2026-12-13 — Claude — Kết nối nhiều nhà cung cấp hoá đơn điện tử + Viettel SInvoice (170)
- Người dùng chọn: cấu hình nhiều nhà cung cấp song song, nhà cung cấp ký hộ (HSM / ký từ xa), chưa có tài khoản API → làm theo tài liệu công khai, thử bằng
  máy chủ giả. Căn cứ API: tài liệu webservice HĐĐT V2.0 (11/2024) của nhà cung cấp + mã nguồn mở bộ kết nối cùng nhà cung cấp (trường hoá đơn, điều chỉnh,
  huỷ, tải ZIP). Nhà cung cấp khác (VNPT, BKAV, EasyInvoice…) chưa có tài liệu công khai đủ → chưa làm.
- 170: `einvoice_connections` (tên, nhà cung cấp, môi trường, URL, tài khoản, **tên biến môi trường chứa mật khẩu** — không lưu bí mật trong CSDL, MST người bán,
  thời gian chờ, mặc định, ngừng dùng); chuyển thiết lập cũ thành kết nối "Mặc định"; `einvoice_series.connection_id / provider_template /
  provider_invoice_type`; `einvoices.connection_id / transaction_uuid / provider_invoice_no / provider_template / provider_issued_at / supplier_tax_code /
  agreement_desc / agreement_date / provider_xml`.
- `Domain/EInvoiceViettel.cs`: đăng nhập lấy token (cookie, lưu đệm, đăng nhập lại 1 lần khi 401 / 403), lập payload (gốc / thay thế / điều chỉnh tăng-giảm,
  ngoại tệ, không chịu thuế, chiết khấu), mã giao dịch `transactionUuid` chống phát hành trùng, lỗi mạng / hết giờ / 5xx → "chưa rõ kết quả" (giữ mã giao dịch,
  lần sau tra cứu trước khi gửi lại), tra cứu, huỷ (bắt buộc văn bản thoả thuận), tải XML đã ký, thử kết nối.
- `EInvoiceConnectionEndpoints` `/einvoice/connections` (thêm / sửa / xoá / thử, ràng buộc: production phải https, không đổi nhà cung cấp khi đã phát hành,
  không ngừng dùng khi còn ký hiệu dùng); ký hiệu chọn kết nối + mẫu số của nhà cung cấp (khoá khi đã phát hành thật); phát hành / huỷ / điều chỉnh qua kết nối
  của ký hiệu, một ký hiệu một kết nối, hoá đơn liên quan phải cùng kết nối; email kèm XML đã ký. `ErpException` bỏ `sealed` (`EInvoiceUncertainException` 502).
- Màn **Bán hàng › Kết nối nhà cung cấp hoá đơn điện tử**; màn ký hiệu thêm kết nối / mẫu số; hộp phát hành / huỷ thêm văn bản thoả thuận; thiết lập HĐĐT
  thành "Kết nối mặc định".
- Kiểm thử: `dotnet test` 964/964 (+11 EInvoiceViettelTests với bộ xử lý HTTP giả); t217 TẤT CẢ OK (máy chủ giả `tests/live/fake_sinvoice.py`); ui/erp-217-shot.js
  UI OK; hồi quy rộng 78 kịch bản (reg217: t217, t015, t028, t056, t089, t102, t161 + danh sách reg216) đều đạt. t015 / t015_body / t010 ghi
  thiết lập HĐĐT thẳng vào CSDL → thêm tạo / dọn kết nối sandbox của đơn vị 1 (t015 cần smtp_sink cổng 2525).

## 2026-12-13 — Claude — Kiểm kê kho luân phiên (169)
- ERP-GAPS-3 mục (6), người dùng giao làm hết, tự chọn phương án. Căn cứ: Luật Kế toán 2015 Điều 40 bắt buộc kiểm kê cuối kỳ kế toán năm (nguồn thứ cấp
  trích khoản 1) → kiểm kê luân phiên chỉ bổ sung, ghi rõ trên màn. Thông lệ quản trị kho (không phải quy định): ABC theo Pareto, A đếm tháng / B quý /
  C năm, dung sai 2–5%, độ chính xác tồn kho mục tiêu 98–99% → tất cả là tham số của đơn vị.
- 169: `cycle_count_policies` (tiêu chí giá trị / số lần xuất, số tháng, ngưỡng A / B, số lần đếm / năm, dung sai % từng nhóm + giá trị tối đa, ngày bắt đầu
  lịch, đếm mù), `abc_runs`, `item_abc` (nhóm hiện tại, nhóm tính được, gán tay có lý do — phân loại lại giữ nhóm gán tay), `stocktakes.cycle / blind`,
  `stocktake_lines.abc_class`.
- `Domain/CycleCount.cs` (phân loại theo tỷ trọng luỹ kế trước mặt hàng, chu kỳ = 365 / số lần làm tròn lên, hạn đếm — chưa đếm thì rải đều trong chu kỳ đầu,
  dung sai); `Features/CycleCountEndpoints.cs` `/cycle-count/*` (chính sách, phân loại / gán tay, lịch đếm theo kho dời ngày làm việc (lịch đơn vị của
  danh mục khoá sổ), lập biên bản luân phiên theo hạn hoặc chọn — chặn mặt hàng đang trong biên bản mở, độ chính xác + tuân thủ lịch theo nhóm);
  `StockEndpoints`: hàm lập đầu biên bản dùng chung, đếm mù ẩn sổ sách / đơn giá / chênh lệch đến khi nhập đủ, xử lý chênh lệch biên bản luân phiên
  chặn dòng vượt dung sai chưa ghi nguyên nhân. Việc cần làm `cycle-overdue`. Màn **Tồn kho › Nghiệp vụ › Kiểm kê luân phiên (ABC)**; màn Kiểm kê kho
  hiện nhóm ABC, đếm mù.
- Sửa kèm: định dạng ngày trong thông báo / Excel hợp đồng xây dựng dùng `dd'/'MM'/'yyyy` (trước ra 28-02-2026 theo văn hoá máy); ngày mặc định trên
  màn hợp đồng xây dựng theo giờ máy (`isoToday`) thay vì UTC.
- Kiểm thử: `dotnet test` 951/951 (+7 CycleCountTests); t216 TẤT CẢ OK; ui/erp-216-shot.js UI OK; t215 chạy lại OK; hồi quy 69 kịch bản (reg216).

## 2026-12-12 — Claude — Hợp đồng xây dựng theo Chuẩn mực kế toán số 15 (168)
- Người dùng giao làm hết ERP-GAPS-3, tự chọn phương án tốt nhất, không hỏi → mục (5). Đọc nguyên văn VAS 15 (ketoanthienung.net): đoạn 22a / 22b (hai
  cách thanh toán), 23–24 (điều kiện tin cậy), 30–31 (3 phương pháp, chi phí loại trừ), 32–35 (không tin cậy → doanh thu bằng chi phí có khả năng thu
  hồi, chi phí không thu hồi ghi ngay), 36 (luỹ kế, thay đổi ước tính không hồi tố), 37–41 (phải thu / phải trả theo tiến độ kế hoạch theo từng hợp đồng).
  VAS 15 **không** có quy định ghi nhận ngay khoản lỗ dự kiến → phần mềm chỉ cảnh báo. TK 337 theo TT 99/2025 lấy từ bài phân tích thứ cấp (amis, ketoanleanh,
  acman — chưa đọc nguyên văn thông tư); dòng B01 riêng cho 337 chưa xác minh → gộp vào [136] phải thu ngắn hạn khác (dư Nợ) / [319] phải trả ngắn hạn
  khác (dư Có) kèm ghi chú.
- 168: TK mẫu 337 (lưỡng tính, theo dõi đối tượng) cho mọi đơn vị; `construction_contracts` (hợp đồng bán + vụ việc 1–1, cách thanh toán plan / volume,
  phương pháp cost / survey / physical, TK doanh thu / 337 / 154 / 632 / chi phí trực tiếp sửa được, số liệu trước khi dùng phần mềm), `construction_estimates`
  (lần dự toán theo ngày hiệu lực + căn cứ), `construction_variations` (thay đổi / thưởng / bồi thường chờ – chấp thuận – không chấp thuận),
  `construction_periods` (snapshot từng kỳ + phiếu ghi nhận).
- `Domain/Construction.cs` (tính tỷ lệ, luỹ kế, kỳ này, cảnh báo; bút toán Nợ 337 / Có 511 + Nợ 632 / Có 154, số âm đảo vế; phải thu / phải trả theo tiến
  độ); `Features/ConstructionEndpoints.cs` `/construction/*` (thiết lập, dự toán, khoản thay đổi + chấp thuận — người lập không tự duyệt, xem trước, ghi
  nhận kỳ lập PK ghi sổ, xoá kỳ cuối, Excel). Sổ: chi phí đã phát sinh = Nợ 154 vụ việc (trừ phiếu ghi nhận) + 62x vụ việc chưa kết chuyển; hoá đơn theo
  tiến độ = Có − Nợ 337 của vụ việc / hợp đồng (trừ phiếu ghi nhận); doanh thu theo hoá đơn (volume) = Có − Nợ 511 vụ việc / hợp đồng (trừ KC). Chặn ghi
  nhận giá vốn khi 62x vụ việc chưa kết chuyển; kỳ sau kỳ cuối; dự toán / chấp thuận có hiệu lực sau kỳ cuối (đoạn 36).
- Việc cần làm `construction-period`, kiểm tra khoá sổ `construction` (+ danh mục khoá sổ), B01 [136] / [319] gồm 337. Màn **Dự án › Nghiệp vụ › Hợp đồng
  xây dựng** (`web/src/screens/project/ConstructionScreen.tsx`).
- Sửa khi thử: PK không gắn được hợp đồng → nhận diện hoá đơn theo tiến độ / phiếu ghi nhận qua vụ việc trên dòng (mỗi vụ việc một hợp đồng xây dựng).
- Kiểm thử: `dotnet test` 944/944 (+7 ConstructionTests); t215 TẤT CẢ OK; ui/erp-215-shot.js UI OK; hồi quy 66 kịch bản (reg215).

## 2026-12-12 — Claude — Giao dịch nội bộ giữa các đơn vị (167)
- Người dùng "Tiếp nhé" → ERP-GAPS-3 mục (4). Tra TT 99/2025/TT-BTC (bài phân tích thứ cấp — chưa đọc nguyên văn thông tư): TK 136 / 336 chỉ dùng giữa
  doanh nghiệp và đơn vị trực thuộc hạch toán phụ thuộc (và giữa các đơn vị trực thuộc), không dùng giữa công ty mẹ – con; TK con 1361 / 1362 / 1363 /
  1368, 3361 (chỉ ở đơn vị cấp dưới, hoặc 411 theo phân cấp) / 3362 / 3363 / 3368; cuối kỳ đối chiếu, bù trừ theo biên bản. Đã hỏi 4 quyết định:
  phạm vi **cả hai loại quan hệ**; đối ứng **tự lập bản nháp bên kia**; **bảng ánh xạ sửa được + mẫu mặc định**; đối chiếu **đầy đủ** (biên bản hai bên
  xác nhận, Excel / PDF, bù trừ, báo cáo hợp nhất dùng quan hệ, việc cần làm + kiểm tra trước khoá sổ).
- 167: TK mẫu 1362, 1363, 3361, 3362, 3363, 3368 (đơn vị đã có: thêm 1362 / 1363 khi 136 đã chia con; chia 336 chỉ khi 336 chưa phát sinh / số dư /
  dòng chứng từ); `intra_relations` (một quan hệ mỗi cặp, một đối tượng chỉ đại diện một quan hệ), `intra_account_map`, `intra_contra_map` (`source_dir`
  Nợ / Có / cả hai), `intra_queue` + trigger câu lệnh trên `ledger_entries`, `intra_links` (trạng thái ok / pending / error / changed / source_deleted /
  target_deleted / ignored, chữ ký phần nội bộ), `intra_recons`, `intra_offsets`; hàm `unit_key(company)`, `partner_unit_key(partner)`.
- `Domain/IntraGroup.cs` (ánh xạ mặc định, đầu TK dài nhất + vế, lập dòng đối ứng, chữ ký, bù trừ); `IntraService` (hàng đợi `for update skip locked`,
  đồng bộ từng chứng từ: lập / cập nhật / xoá phiếu nháp PK ở đơn vị bên kia qua `VoucherService` (savepoint, lỗi → trạng thái error có thông báo),
  đối chiếu số dư + chứng từ chưa đối ứng / chưa liên kết, vướng mắc cho việc cần làm / khoá sổ) + `IntraWorker` (15 giây); `IntraEndpoints` `/intra/*`
  (quan hệ + ánh xạ — quản trị hệ thống; chứng từ nội bộ, lập lại có ngày, bỏ qua / bỏ đánh dấu, ghép tay + bỏ ghép, xác nhận đã xử lý; biên bản lập /
  xác nhận / bỏ xác nhận / xoá / bù trừ / kết xuất); `IntraPrint` (Excel / PDF biên bản). `VoucherService.UpdateInTxAsync`.
- Báo cáo tổng hợp / hợp nhất (`FinancialCombinedEndpoints`): nhận đơn vị nội bộ bằng `unit_key` / `partner_unit_key` thay mã số thuế (quan hệ khai báo
  trước, không có thì MST; đơn vị không MST / trùng MST dùng '#' + id); cảnh báo "chưa nhận ra giao dịch nội bộ" xét theo đối tượng thật sự nhận ra.
- Việc cần làm `intra-drafts`, `intra-issues`; kiểm tra trước khoá sổ mục `intra` (chỉ khi đơn vị có quan hệ) + gắn được vào việc khoá sổ (`CheckLinks`).
- Web: `gl/intra` (nhóm Cuối kỳ) — Chứng từ nội bộ (lọc cần xử lý, chuột phải xử lý, hộp ghép tay), Đối chiếu, bù trừ (số dư hai bên, chứng từ chưa đối
  ứng, biên bản), Quan hệ, ánh xạ TK (quản trị: thêm / sửa quan hệ, chọn đối tượng / TK vốn của từng đơn vị, sửa bảng ánh xạ, nạp mặc định).
- Lỗi tự phát hiện khi làm: ánh xạ TK đối ứng không phân biệt vế (Có 156 chuyển hàng nội bộ phải thành Nợ 156, còn Nợ 156 mua của công ty cùng tập
  đoàn mới thành Có 5111) → thêm `source_dir`; bù trừ bên thứ hai bị chặn vì phiếu bù trừ bên thứ nhất làm đổi số dư → so biên bản bỏ phiếu bù trừ của
  chính biên bản đó.
- Kiểm thử: `dotnet test` 937/937 (+11 `IntraGroupTests`); `tests/live/t214.py` TẤT CẢ OK; `ui/erp-214-shot.js` UI OK; hồi quy 65 kịch bản
  (t214, hợp nhất t049 / t054 / t118 / t128 / t129 / t133 / t139, khoá sổ t090 / t107, việc cần làm t061 / t063 + 54 kịch bản đợt trước) đều rc=0 bad=0.
  t061 ghi cứng hạn hoá đơn mua 11/12/2026 → hôm nay 12/12 thành quá hạn (đỏ) — sửa kịch bản tính hạn = hôm nay + 2 ngày (phần mềm không sai).

## 2026-12-12 — Claude — Giao dịch liên kết theo Nghị định 255/2026/NĐ-CP (166)
- Người dùng "Tiếp nhé" → ERP-GAPS-3 mục (3). Tra văn bản: NĐ 132/2020 + NĐ 20/2025 đã được thay bằng **NĐ 255/2026/NĐ-CP** (30/06/2026, hiệu lực
  01/07/2026, áp dụng từ kỳ tính thuế 2026 — Điều 23); đọc Điều 5, 16, 20 và mẫu Phụ lục I (bản PDF chính thức). Đã hỏi 4 quyết định: bên liên kết =
  **danh mục riêng gắn đối tượng**; Mục III = **tự gom từ sổ + bảng ánh xạ TK**; lãi vay = **tự tính + chuyển kỳ + vào 03/TNDN** (B4 / B11, xem trước,
  bỏ chọn được); Mục II = **phần mềm xét gợi ý, kế toán xác nhận**, ngưỡng là tham số, kết xuất Phụ lục I kèm hồ sơ 03/TNDN.
- 166: `rpt_parties`, `rpt_party_partners`, `rpt_settings`, `rpt_account_map`, `rpt_line_overrides`, `rpt_declarations`, `rpt_dossier_values`,
  `rpt_interest_opening`, `rpt_interest_usage`; `loan_contracts.cap_exempt` (oda / national_program / social_project); `cit_adjustments.kind` thêm `rpt_adjust`.
- `Domain/RelatedParty.cs` (hình thức A–M, dòng Mục III, phương pháp, ánh xạ mặc định, khống chế lãi vay, chuyển kỳ 5 năm năm cũ trước, miễn trừ Điều 20,
  Mục IV); `RelatedPartyService` (gom GDLK từ sổ theo đối tượng + đối ứng thanh toán, lãi vay theo khế ước, kê khai năm, cảnh báo, snapshot);
  `RelatedPartyEndpoints` `/rpt/*` (bên liên kết, thiết lập, số đầu kỳ, kê khai, chỉnh tay dòng, chốt / bỏ chốt theo thứ tự năm, kết xuất);
  `RelatedPartyPrint` (Excel / PDF Phụ lục I, gắn vào bộ hồ sơ quyết toán TNDN). Điều chỉnh TNDN: nguồn `rpt:` là dòng hệ thống (không tạo / sửa / xoá tay),
  B6 = `rpt_adjust`, quyết toán cảnh báo năm ≥ 2026 có GDLK chưa chốt. Khế ước vay có ô điểm c.
- Web: `tax/related-party` (Kê khai năm — Mục II gợi ý + đánh dấu, Mục III nhập giá trị theo hồ sơ, khống chế lãi vay, Mục IV, chi tiết chứng từ +
  chỉnh phân loại, chốt / bỏ chốt, Excel / PDF; Bên liên kết; Thiết lập); khế ước vay thêm ô "Không áp dụng khống chế lãi vay 30%".
- Điểm cần lưu ý (đã ghi cảnh báo trên màn): (9) = (8) − (7) theo đúng mẫu, B6 = tổng (11) dương; (13) ≤ 0 nghị định không quy định → trần 0 + cảnh báo;
  điểm c (i) khoản 3 Điều 16 diễn đạt chưa rõ → tuỳ chọn cấp đơn vị "TCTD / DN bảo hiểm"; doanh thu xét miễn trừ = [01] + [08] + [16].
- Kiểm thử: `dotnet test` 926/926 (+11 `RelatedPartyTests`); `tests/live/t213.py` TẤT CẢ OK; `ui/erp-213-shot.js` UI OK; hồi quy 39 kịch bản của đợt
  trước + t212, t213, t025, t040, t041, t042, t044, t045, t052, t075–t078, t096, t121, t167 đều rc=0 bad=0 (t040 sửa kỳ vọng 7 → 8 loại điều chỉnh).
  Mốc sổ cái mới `1 630527500.00/54` — đơn vị 1 có thêm kết chuyển giá thành 11/2026 do quản trị chạy trên giao diện lúc 22:18 (không phải kịch bản thử).

## 2026-12-12 — Claude — Kiểm soát ngân sách khi phát sinh (165)
- Người dùng "Tiếp nhé" → ERP-GAPS-3 mục (2). Đã hỏi 4 quyết định: chiều = **TK + vụ việc + khoản mục phí + bộ phận (mã thống kê)**; kỳ kiểm = **tuỳ
  chọn đơn vị (tháng / luỹ kế từ đầu năm / cả năm), mặc định luỹ kế**; vượt = **tuỳ chọn tắt / cảnh báo / chặn + người có quyền vượt ghi lý do**; cam kết
  = **theo vòng đời chứng từ** (đề nghị mua → đơn mua → hoá đơn; đề nghị chi → phiếu chi).
- 165: `budget_lines.stat_code_id`; `order_lines.job_id / expense_item_id`; `trade_lines.expense_item_id`; `cash_requests.expense_item_id`;
  `budget_control_settings` (chế độ, kỳ, % cảnh báo), `budget_overrides`; hàm `order_in_user_scope` xét vụ việc trên dòng đơn.
- `Domain/BudgetControl.cs` (khớp dòng ngân sách theo tiền tố TK + vụ việc + khoản mục / bộ phận gồm mã con, cửa sổ kỳ, đánh giá, thông báo);
  `BudgetControlService` (thực tế từ sổ cái trừ KC / GT, cam kết còn mở tính trực tiếp: đề nghị mua đang mở chưa bị từ chối trừ phần đã lên đơn mua,
  đơn mua trừ phần đã nhận / hoá đơn ghi sổ, đề nghị chi đã gửi / duyệt chưa có phiếu ghi sổ); `BudgetGate` so trước / sau trong cùng giao dịch — chỉ
  chặn khi dòng vượt **và** chứng từ làm tăng mức dùng. Quyền `budget.override` + lý do ≥ 10 ký tự → `budget_overrides` + nhật ký `budget-override`;
  chế độ cảnh báo ghi `budget-warning`.
- Kiểm ở: lưu / đổi trạng thái đề nghị mua, đơn mua, chọn báo giá → đơn mua, gửi duyệt (đơn, đề nghị chi), gửi duyệt đề nghị chi một cấp. Dòng đơn
  mua / đề nghị mua có vụ việc, khoản mục phí (dòng đơn mua kế thừa từ dòng đề nghị); hoá đơn mua theo đơn kế thừa sang dòng chứng từ, khoản mục phí
  đi vào bút toán. Đề nghị chi có khoản mục phí, phiếu chi mang theo.
- API `/budget-control/settings` (GET / PUT), `/check` (xem trước khi nhập), `/commitments` (chi tiết cam kết theo dòng ngân sách), `/overrides`.
  So sánh ngân sách thêm bộ phận, cam kết còn mở, còn được chi.
- Web: dải thông báo ngân sách trên đơn mua / đề nghị mua / đề nghị chi; hộp hỏi lý do vượt khi lưu / gửi duyệt; cột vụ việc, khoản mục phí; màn ngân
  sách thêm "Kiểm soát khi phát sinh", "Nhật ký vượt ngân sách", cột bộ phận; so sánh nhấp đúp xem cam kết.
- Kiểm thử: `dotnet test` 915/915 (+9 `BudgetControlTests`, +1 `DataScopeTests`); `tests/live/t212.py` TẤT CẢ OK; `ui/erp-212-shot.js` UI OK; hồi quy
  t206, t205, t118, t142, t148, t168, t169, t171, t150, t149, t125, t058, t057, t074, t153–t156, t164, t170, t175–t178, t182, t184, t187, t190, t194,
  t197, t201, t203, t204, t207–t212 (39 kịch bản) đều rc=0 bad=0, dọn về mốc `1 616527500.00/50`.

## 2026-12-12 — Claude — Phạm vi dữ liệu theo người dùng + xung đột quyền (164)
- Người dùng "Tiếp nhé" → đề xuất ERP-GAPS-3 (6 mục), người dùng đồng ý làm theo thứ tự 1→6. Mục (1): đã hỏi 4 quyết định: chiều = **kho + bộ phận
  (mã thống kê, gồm mã con) + dự án (vụ việc)**, chi nhánh hạch toán độc lập vẫn là đơn vị riêng; áp dụng = **chặn ghi + lọc danh sách**, báo cáo tổng
  hợp toàn đơn vị chỉ người không giới hạn; thiếu chiều = **bắt buộc chọn** (mọi dòng gắn bộ phận / dự án trong phạm vi, chứng từ không mang chiều của
  người dùng thì không thấy / không sửa); xung đột quyền = **bộ quy tắc mặc định sửa được** + báo cáo vi phạm + cảnh báo khi gán vai trò + chấp nhận rủi ro
  ghi người chấp nhận.
- 164: `user_data_scopes` (đơn vị × người dùng × kho / mã thống kê / vụ việc); `cash_requests.stat_code_id / job_id`; `companies.sod_seeded`; `sod_rules`,
  `sod_acceptances`; hàm SQL `user_scope_ids`, `voucher_in_user_scope`, `order_in_user_scope`, `cash_request_in_user_scope`.
- `Domain/DataScope.cs` (`DataScope`, `DataScopeRules` kiểm dữ liệu nhập — trùng quy tắc hàm SQL; `SodRules` 13 quy tắc mặc định, đánh giá, kiểm).
  `CompanyScope` nạp phạm vi mỗi yêu cầu; người bị giới hạn **chặn mặc định** mọi endpoint không gắn `.ScopeAware()` (403). `.ScopeEmpty()`: danh sách
  chọn ngoài phạm vi (khế ước vay, hợp đồng, lệnh bảo trì / sản xuất) trả rỗng. `DataScopeGuard`: lọc danh sách, kiểm chứng từ / đơn / đề nghị có sẵn và
  dữ liệu nhập, lọc danh mục kho / mã thống kê / vụ việc / vị trí kho, kho của báo cáo kho.
- Hỗ trợ phạm vi: chứng từ (danh sách, xem, lập, sửa, xoá, ghi sổ / bỏ ghi sổ), chứng từ hàng hoá (+ dòng nguồn), đơn hàng (+ trạng thái), đề nghị thu
  chi (+ gửi duyệt, duyệt / từ chối, huỷ, lập phiếu — phiếu mang bộ phận / dự án của đề nghị), phê duyệt (hộp duyệt, trạng thái duyệt, gửi / duyệt / thu
  hồi), tệp đính kèm của chứng từ / đơn / đề nghị, tồn hiện có / tổng hợp NXT / thẻ kho (chỉ kho trong phạm vi), danh mục đọc, tuỳ chọn đơn vị, kỳ kế toán,
  mẫu lọc, tra giá, hạn mức nợ, ATP.
- `AccessControlEndpoints`: `/data-scope/me`, `/data-scope/users` (+ PUT, nhật ký `data-scope`), `/sod/rules` (CRUD, `/defaults`), `/sod/report`,
  `/sod/acceptances` (+ revoke), `/sod/preview`. Lưu người dùng / vai trò trả `sod_conflicts`, người dùng có vi phạm ghi nhật ký `sod-warning`.
- Web: màn Hệ thống › Phạm vi dữ liệu, xung đột quyền (3 thẻ); menu người bị giới hạn chỉ chức năng hỗ trợ phạm vi (nạp `/data-scope/me` khi vào / đổi
  đơn vị); hộp lưu người dùng / vai trò cảnh báo xung đột trước khi lưu; đề nghị thu chi thêm bộ phận / dự án.
- Kiểm thử: `dotnet test` 905/905 (+8 `DataScopeTests`); `tests/live/t211.py` TẤT CẢ OK; `ui/erp-211-shot.js` UI OK (người bị giới hạn mở / lập mới mọi
  chức năng được phép không có API bị chặn); hồi quy t206, t205, t118, t142, t148, t168, t169, t171, t150, t149, t125, t058, t057, t074, t153–t156, t164,
  t170, t175–t178, t182, t184, t187, t190, t194, t197, t201, t203, t204, t207–t211 đều rc=0 bad=0, dọn về mốc `1 616527500.00/50`.

## 2026-12-12 — Claude — Danh mục việc khoá sổ cuối kỳ (163)
- Người dùng "Tiếp nhé" → TODO_AI.md ERP-GAPS-2 mục (10). Đã hỏi 4 quyết định: **mẫu việc + sinh danh mục theo kỳ** (nhóm, người phụ trách, người duyệt,
  hạn theo ngày làm việc trước / sau cuối tháng hoặc ngày cố định tháng sau — trùng ngày nghỉ lùi sang ngày làm việc kế tiếp, tần suất tháng / quý / năm,
  phụ thuộc; sửa / thêm / bỏ riêng từng kỳ); **việc gắn nghiệp vụ cuối kỳ / mục kiểm tra trước khoá tự cập nhật** (đạt → hoàn thành, hỏng → mở lại);
  **duyệt 2 bước, chặn khoá sổ** (Chưa làm → Đang làm → Chờ duyệt → Hoàn thành / Không áp dụng có lý do; người duyệt khác người làm; quản trị khoá vượt
  phải ghi lý do); **nhắc qua Việc cần làm + thư tóm tắt**.
- 163: `company_settings.close_work_days` / `close_remind_days` / `close_require_checklist`; `close_task_templates` (+ deps), `close_checklists`,
  `close_tasks` (+ deps, events); `attachments.close_task_id`.
- `Domain/CloseChecklist.cs` (`CloseCalendar`; `CloseChecklist`: hạn, tần suất, thứ tự phụ thuộc / phát hiện vòng, mức mục gắn kèm, chuyển trạng thái theo
  vai trò, trạng thái tự động, việc phụ thuộc); `CloseChecklistEndpoints` (`/close`: tuỳ chọn, người dùng, mục gắn kèm, mẫu + nạp 19 việc gợi ý, tổng quan
  năm, danh mục kỳ (đồng bộ khi mở), sinh / xoá, thêm / sửa / xoá việc, thao tác, nhật ký); quyền `close.manage`.
- Khoá sổ (`PUT /periods`): còn việc bắt buộc chưa xong → 409; quản trị hệ thống khoá vượt với lý do ≥ 10 ký tự, nhật ký `lock-override`; tuỳ chọn bắt buộc
  có danh mục. Kỳ khoá: danh mục chỉ xem, tệp đính kèm khoá. Việc cần làm: chưa sinh danh mục (tháng trước / tháng này), việc quá hạn, sắp đến hạn, chờ
  duyệt, chưa phân công.
- Web: màn Tổng hợp › Danh mục khoá sổ (kỳ, lọc, thao tác, tiến độ theo nhóm / người, nhật ký, tệp, mẫu việc, tuỳ chọn); hộp khoá sổ hiện việc chặn + ô lý
  do khoá vượt cho quản trị.
- Lỗi tìm ra khi chạy t210: so trùng tên mẫu bằng `lower()` của CSDL không hạ chữ hoa có dấu — chuyển so sánh sang ứng dụng (OrdinalIgnoreCase).
- Kiểm thử: `dotnet test` 897/897 (+7 `CloseChecklistTests`; `AttachmentOwnerTests` cập nhật vì việc khoá sổ cũng khoá tệp theo kỳ); `tests/live/t210.py`
  TẤT CẢ OK; `ui/erp-210-shot.js` UI OK; hồi quy t206, t205, t118, t142, t148, t168, t169, t171, t150, t149, t125, t058, t057, t074, t153–t156, t164,
  t170, t175–t178, t182, t184, t187, t190, t194, t197, t201, t203, t204, t207–t210 đều rc=0 bad=0, dọn về mốc `1 616527500.00/50`.

## 2026-12-12 — Claude — Công đoạn sản xuất, trung tâm công việc, năng lực máy (162)
- Người dùng "Tiếp nhé" → TODO_AI.md ERP-GAPS-2 mục (9). Đã hỏi 4 quyết định: thực hiện = **báo cáo từng công đoạn** (lệnh chụp quy trình; SL đạt / hỏng, giờ
  máy, giờ công, người làm; công đoạn sau không vượt SL đạt công đoạn trước; báo cáo công đoạn cuối tự lập báo hoàn thành + lô / hạn dùng); lập lịch = **lùi từ
  ngày phải xong, năng lực vô hạn, báo quá tải** (không kịp → lập tiến từ ngày lệnh, đánh dấu trễ; dời ngày tay; MRP lấy thời gian sản xuất từ quy trình);
  năng lực = **số máy × giờ ca × số ca × hiệu suất**, trừ ngày nghỉ (ngày làm việc trong tuần, ngày lễ đơn vị, ngoại lệ) và giờ dừng máy của lệnh bảo trì TSCĐ
  gắn trung tâm; giá thành = **căn cứ giờ thực tế + đơn giá giờ** (tiêu thức phân bổ chi phí chung theo giờ công / giờ máy / 622 theo giờ công + còn lại theo
  giờ máy; đơn giá giờ gợi ý giá thành định mức 134).
- 162: `company_settings.capacity_horizon_days`; `work_centers` (+ `work_center_assets`, `work_center_exceptions`), `routing_operations`,
  `production_order_operations` (lịch, dời tay, trễ, kết thúc), `production_operation_reports` (gắn `completion_id`).
- `Domain/Routing.cs` (`WorkCalendar`; `Routing`: lập lịch lùi / tiến có ngày chờ trước trung tâm + ngày chuyển sau công đoạn, công đoạn liền nhau chia chung
  ngày, rải giờ còn lại theo năng lực ngày, giờ còn lại / giờ gợi ý / kiểm tiến độ, giá định mức theo lô); `RoutingStore` (lịch năng lực, chụp quy trình, lập
  lịch lệnh, MRP, tải); `RoutingEndpoints` (`/work-centers`, `/routings` + thời gian sản xuất / giá định mức, `/production-ops`: công việc, sửa công đoạn lệnh,
  lập lại lịch, dời ngày, kết thúc / mở lại, báo cáo / xoá báo cáo, tải theo ngày / tuần + chi tiết ô, tuỳ chọn số ngày cảnh báo).
- Lệnh sản xuất: lập / sửa chụp quy trình và lập lịch; dòng có công đoạn chỉ báo hoàn thành qua công đoạn cuối (báo tay 400; xoá hoàn thành của báo cáo 409);
  chặn đổi thành phẩm / huỷ khi đã có báo cáo; chi tiết lệnh có công đoạn + báo cáo. `Mrp.Run` nhận hàm ngày phát lệnh theo quy trình. Việc cần làm: công
  đoạn quá hạn, trung tâm quá tải trong N ngày tới.
- `PeriodEndRules.CostPools`: căn cứ `labor-hours` / `machine-hours` / `hours` lấy giờ từ báo cáo công đoạn trong tháng theo khoản mục của lệnh.
- Lỗi tìm ra khi chạy t209: chi tiết ô tải lấy ngày đầu của ô làm mốc rải giờ nên lệch bảng (thêm tham số `anchor` = ngày đầu bảng); tổng tải trung tâm cộng
  các ô đã làm tròn (lệch 0,01) — tính từ số chưa làm tròn; thời gian sản xuất của quy trình luôn lấy hôm nay làm ngày sớm nhất (thêm `start`).
- Kiểm thử: `dotnet test` 890/890 (+7 `RoutingTests`); `tests/live/t209.py` TẤT CẢ OK; `ui/erp-209-shot.js` UI OK; hồi quy t206, t205, t118, t142, t148,
  t168, t169, t171, t150, t149, t125, t058, t057, t074, t153–t156, t164, t170, t175–t178, t182, t184, t187, t190, t194, t197, t201, t203, t204, t207, t208,
  t209 đều rc=0 bad=0, dọn về mốc `1 616527500.00/50`.

## 2026-12-12 — Claude — Gia công ngoài (161)
- Người dùng "Tiếp nhé" → TODO_AI.md ERP-GAPS-2 mục (8). Đã hỏi 4 quyết định: NVL giao sang **kho tại bên gia công** (tồn thật, TK kho đơn vị chọn — giữ
  152 hoặc 154), tiêu hao = **định mức × SL nhận, sửa được**, phần còn lại xử lý khi **quyết toán** (nhận lại / bồi thường 1388 / tính vào giá thành), phí gia
  công **ghi khi nhận** (MH chưa nhận hoá đơn Nợ 154 / Có 331, thuế ghi ở Nhận hoá đơn), **chi phí khác là dòng trên lần nhận** (Nợ 154 / Có TK chọn).
- 161: `company_settings.subcontract_wip_account` (154) / `subcontract_claim_account` (1388); `warehouses.is_subcontract`; `subcontract_orders` (+ lines,
  materials), `subcontract_transfers`, `subcontract_receipts` (+ lines, materials, costs), `subcontract_settlements` (+ lines); `vouchers.subcontract_order_id`.
- `Domain/Subcontract.cs` (`SubcontractRules`: số GC yyMM-nnnn, tiêu hao theo định mức, còn phải giao, chia giá trị thành phẩm theo NVL + phí, kiểm quyết
  toán); `SubcontractEndpoints` (`/subcontract`: tuỳ chọn TK, định mức mặt hàng, lệnh — lập / sửa / xoá / huỷ (bắt lý do, chặn khi đã nhận hoặc còn NVL) /
  mở lại; giao / nhận lại NVL = CK tự chọn lô; lần nhận = XK tiêu hao (đầu phiếu Nợ TK tập hợp) + MH phí (chưa nhận hoá đơn, dòng TK tập hợp) + PK chi phí khác
  + NK thành phẩm (lô / hạn dùng / serial / vị trí, kiểm tra chất lượng 158); sửa lần nhận = huỷ + lập lại; quyết toán (quyền approve) = CK nhận lại + XK bồi
  thường + XK tính vào giá thành và CP phân bổ vào các NK của lệnh; NVL tại bên gia công + đối chiếu tồn sổ kho).
- Khoá: chứng từ có `subcontract_order_id` chỉ sửa / xoá qua màn lệnh (`EnsureVoucherFreeAsync` trong `TradeService.EnsureNotPeriodEnd`,
  `VoucherService.EnsureNotAssemblyCost`); xoá lần nhận chặn khi hoá đơn phí đã nhận, kiểm tra chất lượng đã kết luận, lệnh đã quyết toán.
- Tính lại giá xuất kho: `SubcontractEndpoints.SyncAsync` chạy cùng vòng với lắp ráp (tối đa 3 lượt) — cập nhật giá NK theo giá XK hiện tại + phí + chi phí, số
  tiền CP quyết toán. Tính giá thành tháng bỏ sổ cái chứng từ gia công (`PeriodEndService.CostEntries`) để 154 của gia công không lẫn vào giá thành sản xuất.
- MRP / ATP: thành phẩm lệnh còn phải nhận là nguồn "SC" ngày phải trả; NVL còn phải giao là nhu cầu. Truy xuất lô: nguồn gốc "subcontract", truy xuôi /
  ngược qua lần nhận (`Lots.MakeKinds` thêm subcontract). Việc cần làm: lệnh quá hạn trả, lệnh đã nhận đủ chưa quyết toán. Danh mục kho: cờ "Tại bên gia
  công" bắt buộc bên gia công là NCC, chặn bỏ cờ / đổi bên khi đã có lệnh. Quyền `subcontract.edit` / `subcontract.approve`.
- Web: màn Kho › Gia công ngoài (lệnh theo trạng thái, chi tiết lệnh — thành phẩm + định mức, NVL của lệnh, giao / nhận lại, lần nhận, quyết toán; NVL tại bên
  gia công + đối chiếu; tuỳ chọn TK); cột / ô Tại bên gia công ở danh mục kho; nhãn MRP / ATP / truy xuất lô / nhật ký hệ thống.
- Lỗi tìm ra khi chạy t208: dòng chi phí khác của lần nhận chưa lưu vào `subcontract_receipt_costs` nên tính lại giá bỏ mất 100.000 (154 lệch) — đã sửa, thêm
  kiểm chi tiết lần nhận; truy xuôi lô không tới thành phẩm vì `MakeKinds` thiếu subcontract — đã thêm.
- Kiểm thử: `dotnet test` 883/883 (+4 `SubcontractTests`); `tests/live/t208.py` TẤT CẢ OK (sổ cái từng bước, 154 cân sau mỗi bước và sau tính lại giá, quyết
  toán / huỷ quyết toán, NVL tại bên gia công, truy xuất lô, việc cần làm, kho TK 154, huỷ / mở lại / xoá); `ui/erp-208-shot.js` UI OK; hồi quy t206, t205, t118, t142,
  t148, t168, t169, t171, t150, t149, t125, t058, t057, t074, t153–t156, t164, t170, t175–t178, t182, t184, t187, t190, t194, t197, t201, t203, t204,
  t207, t208 đều rc=0 bad=0, dọn về mốc `1 616527500.00/50`.

## 2026-12-12 — Claude — Bảo trì thiết bị nội bộ (160)
- Người dùng "Tiếp nhé" → TODO_AI.md ERP-GAPS-2 mục (7). Đã hỏi 4 quyết định: hạch toán theo loại lệnh (thường xuyên vào thẳng TK chi phí; sửa chữa lớn tập
  hợp TK sửa chữa lớn → kết chuyển chi phí hoặc chi phí trả trước phân bổ nhiều kỳ; nâng cấp tập hợp → tăng nguyên giá theo cách đánh giá lại hiện có, chọn
  số tháng còn lại), kế hoạch theo thời gian + chỉ số sử dụng, đối tượng là TSCĐ + CCDC trên danh mục tài sản, chi phí lệnh từ chứng từ gắn lệnh + dòng chi phí khác.
- 160: `company_settings.maintenance_wip_account` (2413) / `maintenance_prepaid_account` (242); `asset_meter_readings`; `maintenance_plans`;
  `maintenance_orders` (+ `maintenance_order_costs`); `vouchers.maintenance_order_id`; `asset_revaluations.maintenance_order_id`, `fixed_assets.maintenance_order_id`.
- `Domain/Maintenance.cs` (`MaintenanceRules`: kiểm chu kỳ, ngày đến hạn kế tiếp, đến hạn theo điều kiện đến trước, giờ dừng máy, TK tập hợp, bút toán hoàn
  thành); `MaintenanceStore` (gắn chứng từ — XK / NK đầu phiếu, MH dòng hàng, PC / BN / PK dòng Nợ phải vào TK tập hợp; khoá chứng từ gắn lệnh đã hoàn thành và
  phiếu hoàn thành; chi phí tập hợp từ sổ cái); `MaintenanceEndpoints` (`/maintenance`: tuỳ chọn TK, kế hoạch, chỉ số, lệnh — số BT yyMM-nnnn, một lệnh mở
  mỗi kế hoạch, sửa / huỷ / mở lại / xoá, hoàn thành, huỷ hoàn thành, lệnh mở để gắn chứng từ, tổng hợp theo tài sản).
- Hoàn thành: chứng từ gắn lệnh phải ghi sổ và hạch toán không sau ngày hoàn thành; kế hoạch theo chỉ số bắt buộc chỉ số lúc hoàn thành (không trái số đọc);
  có giờ bắt đầu dừng máy thì phải có giờ kết thúc. Một phiếu kế toán: dòng chi phí khác + kết chuyển (sửa chữa lớn) / tăng nguyên giá (nâng cấp). Sửa chữa
  lớn trả trước lập dòng CCDC / chi phí trả trước (TK trả trước, TK chi phí của lệnh, từ tháng hoàn thành, ghi tăng bằng phiếu hoàn thành). Nâng cấp:
  `AssetService.UpgradeInTxAsync` lưu như một lần đánh giá lại (hao mòn giữ nguyên, nguyên giá + chi phí, số tháng còn lại) — cần trích đủ khấu hao các tháng
  trước. Huỷ hoàn thành bị chặn khi đã khấu hao / phân bổ từ tháng đó; huỷ đánh giá lại / huỷ ghi tăng / sửa / xoá dòng do lệnh lập ở danh mục bị chặn.
- Gắn lệnh: `TradeInput.MaintenanceOrderId` (XK không phải giao hàng, NK, MH), `VoucherInput.MaintenanceOrderId` (PC, BN, PK); không gắn đồng thời lệnh sản xuất.
- Việc cần làm: kế hoạch quá hạn / sắp đến hạn chưa lập lệnh, lệnh quá ngày dự kiến, lệnh sửa chữa lớn / nâng cấp có chi phí chứng từ đổi sau khi hoàn thành
  (vd tính lại giá xuất kho). Xoá tài sản đã có kế hoạch / lệnh / chỉ số bị chặn. Quyền `maintenance.edit` / `maintenance.approve`.
- Web: màn Tài sản › Bảo trì thiết bị (kế hoạch — xét đến ngày, lọc đến hạn, lập lệnh từ kế hoạch; lệnh — chi phí khác, chứng từ gắn lệnh, vật tư đã xuất,
  nút Xuất vật tư / Hoá đơn dịch vụ / Phiếu chi điền sẵn lệnh + TK tập hợp, hoàn thành (lưu lệnh trước), huỷ hoàn thành; chỉ số sử dụng; tổng hợp; tuỳ chọn TK);
  ô Lệnh bảo trì trên phiếu xuất / nhập kho, hoá đơn mua, phiếu chi, báo nợ, phiếu kế toán; nhãn nhật ký hệ thống.
- Kiểm thử: `dotnet test` 879/879 (+9 `MaintenanceTests`); `tests/live/t207.py` TẤT CẢ OK; `ui/erp-207-shot.js` UI OK (xét kế hoạch tại 25/04/2026 vì hôm nay
  làm kế hoạch theo ngày quá hạn); hồi quy t206, t205, t118, t142, t148, t168, t169, t171, t150, t149, t125, t058, t057, t074,
  t153–t156, t164, t170, t175–t178, t182, t184, t187, t190, t194, t197, t201, t203, t204 đều rc=0 bad=0, dọn về mốc. Lưu ý: sổ cái đơn vị 1 hiện 616.527.500 / 50 dòng (trước là 583.527.500 / 48) — nhật ký hệ thống
  ghi lúc 14:36 12/12 có ghi sổ phiếu thu PT26020001 (kèm kiểm quỹ KKQ2612001) của đơn vị 1 trên giao diện, không do kịch bản; mốc so sau clean dùng số mới.

## 2026-12-12 — Claude — Truy xuất lô, thu hồi sản phẩm (159)
- Người dùng "Tiếp nhé" → TODO_AI.md ERP-GAPS-2 mục (6). Đã hỏi người dùng 4 quyết định: lô tách khỏi giá (cờ "Theo dõi lô", xuất phải chọn lô, giá xuất
  giữ cách tính), lô thành phẩm theo lần báo hoàn thành (tính giá thành tách dòng theo lô), hồ sơ thu hồi + chặn lô, số lô ghi tay — trống thì tự sinh theo
  mẫu ở Tuỳ chọn đơn vị.
- 159: `items.track_lot`; `company_settings.lot_no_prefix / lot_no_date / lot_no_digits` (mặc định L + yyMM + 4) + bộ đếm `lot_no_counters`;
  `production_completions.lot_no / expiry_date`; `trade_lines.completion_id`; `assembly_orders` / `assembly_order_lines.lot_no / expiry_date`;
  `lot_recalls`, `lot_recall_lots` (phạm vi lô, bỏ / thêm), `lot_recall_customers` (trạng thái từng lần bán); view `lot_recall_blocked`.
- `ItemInfo.NeedsLot` (đích danh hoặc theo dõi lô) thay điều kiện chọn lô ở chứng từ hàng, kiểm kê, nhập Excel, lắp ráp, kiểm tra chất lượng; FIFO + theo
  dõi lô vẫn tính giá theo hàng đợi (cả TM). Số lô tự sinh ở dòng nhập MH/NK, lần hoàn thành, lắp ráp (hàng lắp ráp / linh kiện tháo dỡ), tồn đầu kỳ; TL lấy
  số lô / hạn dùng của lô đã bán. Đổi cờ theo dõi lô chỉ khi mặt hàng chưa phát sinh kho.
- Lô thành phẩm: báo hoàn thành ghi số lô / hạn dùng; `/production-orders/completions` trả từng lần hoàn thành cho thành phẩm theo dõi lô / hạn dùng; Tính
  giá thành nhận `completion_id` → mỗi lần hoàn thành một dòng NK (kiểm đúng mặt hàng / số lượng / tháng); xoá lần hoàn thành đã nhập kho bị chặn.
- `LotStore` + `DbLotGraph` + `Domain/LotTrace`: truy xuôi (cùng số lô → lần xuất → thành phẩm qua lệnh sản xuất / lắp ráp / chi phí sản xuất tháng →
  khách, hàng trả lại → lặp), truy ngược (lô NVL, linh kiện, lô đã bán → NCC), giới hạn 30 bậc / 5000 lô. `LotEndpoints` (`/lots`): tìm lô, truy xuất, hồ
  sơ thu hồi (lập — chụp lô + lần bán, số TH yyMM-nnnn; cập nhật theo truy xuất; bỏ / thêm lô; trạng thái khách — chưa liên hệ / đã thông báo / đã thu hồi /
  không thu hồi được kèm lý do; đóng — mọi khách xong + lô hết tồn hoặc chọn giải phóng; mở lại; xoá khi chưa ghi nhận tiến độ). Số khách đã trả lại lấy từ
  TL chỉ ra lần bán (kể cả qua phiếu giao hàng).
- Chặn lô (hồ sơ mở, chọn chặn, lô trong phạm vi) từ ngày lập hồ sơ: HD, XK giao hàng, XK cho lệnh sản xuất / Nợ 621 / 154, lắp ráp; TM, CK, XK khác vẫn
  được. Chứng từ nhập của lô, chứng từ bán đã chụp, dòng tồn đầu kỳ của lô bị khoá khi hồ sơ mở. ATP / MRP trừ tồn lô bị chặn. Việc cần làm: hồ sơ còn
  khách chưa thu hồi xong. Quyền mới `recall.edit`, `recall.approve`. Nhập Excel mặt hàng thêm cột "Theo dõi lô" (cuối danh sách cột).
- Web: màn "Truy xuất lô" (Tồn kho → Báo cáo) và "Thu hồi sản phẩm" (Tồn kho → Nghiệp vụ); mặt hàng thêm "Theo dõi lô"; chứng từ hàng: ô số lô (trống =
  tự sinh) cho hàng theo dõi lô, chọn lô khi xuất; lắp ráp: số lô / hạn dùng hàng lắp ráp, lô linh kiện tháo dỡ; báo hoàn thành: số lô / hạn dùng; Tính giá
  thành mang lô theo lần hoàn thành; Tuỳ chọn đơn vị: mẫu số lô có ví dụ; tồn đầu kỳ gợi ý tự sinh.
- Kiểm thử: `dotnet test` 870/870 (`LotTraceTests` mới); `npx tsc -b`; t206 (mới) — đạt; `ui/erp-206-shot.js` — đạt, đã xem ảnh; hồi quy t205, t150 (lệnh sản xuất), t149 (giá thành),
  t125 (hạn dùng theo lô), t058, t057, t074 (nhập Excel), t153, t154, t155, t156, t164, t170, t175, t176, t177, t178, t182, t184, t187 (serial), t190 (MRP),
  t194 (lắp ráp + giá thành), t197, t201, t203 (ATP), t204 — đạt, dọn về nền.

## 2026-12-12 — Claude — Kiểm tra chất lượng khi nhập (158)
- Người dùng "Tiếp nhé" → TODO_AI.md ERP-GAPS-2 mục (5). Đã hỏi người dùng 4 quyết định: cách giữ hàng (khoá tồn trong cùng kho — hàng vẫn ghi 156,
  phần chờ kiểm / không đạt bị khoá), phiếu nhập phải kiểm (cả hoá đơn mua, nhập kho từ NCC, thành phẩm sản xuất, hàng bán trả lại — mỗi loại bật / tắt ở
  Tuỳ chọn đơn vị), xử lý không đạt (cả trả lại NCC, nhận có điều kiện + giảm giá, xuất huỷ, chuyển kho hàng lỗi), nội dung kiểm (kế hoạch theo chỉ tiêu).
- 158: `items.qc_required`; `company_settings.qc_on_purchase / qc_on_receipt / qc_on_production / qc_on_return` (mặc định bật), `qc_pending_available`
  (mặc định tắt); `qc_plans` (mặt hàng hoặc nhóm, một kế hoạch hiệu lực mỗi mặt hàng / nhóm) + `qc_plan_criteria` (định tính / định lượng min–max, đơn vị,
  phương pháp); `qc_inspections` (khoá theo chứng từ + số dòng vì dòng hàng lập lại khi sửa) + `qc_inspection_results`, `qc_rejected_serials`;
  `qc_dispositions` + `qc_disposition_serials`; `attachments.qc_inspection_id`; view `qc_hold_moves` (số khoá theo ngày: chờ kiểm từ ngày nhập đến ngày kết
  luận, không đạt từ ngày kết luận đến khi xử lý); `supplier_evaluations.qc_score`, `w_qc`.
- `QcStore.SyncAsync` chạy khi ghi sổ / ghi sổ lại chứng từ (trước kiểm âm kho): lập phiếu chờ kiểm cho dòng nhập của mặt hàng phải kiểm, xoá phiếu chờ
  kiểm không còn hợp lệ, giữ phiếu đã kết luận (chứng từ nhập có phiếu đã kết luận bị khoá sửa — 409). Cũng chạy ở lệnh lắp ráp và Tính giá thành (gỡ /
  gắn lại phiếu kiểm khi lập lại phiếu nhập thành phẩm).
- Tồn dùng được = tồn − khoá: áp ở kiểm âm kho theo ngày (`EnsureNoNegativeStock`), lô đích danh (`EnsureLotBalances`), serial (`QcStore.EnsureSerialsAsync`),
  khả năng đáp ứng đơn bán và MRP (hàng chờ kiểm tính là có nếu bật `qc_pending_available`).
- `QcEndpoints` (`/qc`): kế hoạch kiểm, phiếu kiểm (ghi kết quả — định lượng tự xét đạt theo min–max; kết luận / huỷ kết luận — quyền `qc.approve`, kỳ
  chưa khoá), xử lý hàng không đạt: trả lại NCC (TM theo dòng hoá đơn mua / phiếu nhập, giá + thuế của dòng gốc), nhận có điều kiện (giảm giá → CP chỉ giảm
  giá cho dòng nhập, cả số giảm vào giá trị tồn), xuất huỷ (XK, TK Nợ chọn), chuyển kho hàng lỗi (CK, hàng ở kho mới vẫn khoá đến khi xử lý tiếp); huỷ xử
  lý (xoá chứng từ, chặn khi làm âm vị trí). Chứng từ do xử lý lập bị khoá sửa. Tồn chờ kiểm / không đạt; tỷ lệ không đạt theo NCC.
- Đánh giá NCC thêm tiêu chí "Kiểm tra nhập" (điểm = % giá trị đạt, trọng số mặc định 0). Việc cần làm: phiếu chờ kiểm, hàng không đạt chưa xử lý.
  Quyền mới `qc.edit`, `qc.approve`. Đính kèm biên bản vào phiếu kiểm.
- Web: màn "Kiểm tra chất lượng khi nhập" (Tồn kho → Nghiệp vụ); mặt hàng thêm "Kiểm tra chất lượng khi nhập"; Tuỳ chọn đơn vị mục kiểm tra chất lượng;
  đánh giá NCC thêm trọng số / cột / tab phiếu kiểm.
- Kiểm thử: `dotnet test` 864/864 (`QcTests` mới); `npx tsc -b`; t205 (mới) — đạt; `ui/erp-205-shot.js` — đạt, đã xem ảnh; hồi quy t058, t153, t154, t155, t156, t164, t170, t175, t176, t177, t178,
  t182, t184, t187 (serial), t190 (MRP), t194 (lắp ráp + giá thành), t197, t201, t203 (ATP), t204 — đạt.

## 2026-12-12 — Claude — Chiết khấu thương mại theo doanh số (157)
- Người dùng "Tiếp nhé. bạn không được suy diễn, bạn làm sau đáp ứng 1 doanh nghiệp lớn nhé" → TODO_AI.md ERP-GAPS-2 mục (4). Đã hỏi người dùng 4 quyết định
  nghiệp vụ: trích trước (có, TK do đơn vị chọn), quyết toán (cả hai cách của NĐ 70/2025), phạm vi (cả bán và mua), TK bên bán (đơn vị chọn ở tuỳ chọn).
  Căn cứ pháp lý đã đối chiếu: Điều 19 NĐ 123/2020 sửa đổi bởi NĐ 70/2025 (hiệu lực 01/06/2025) — chiết khấu theo số lượng / doanh số điều chỉnh trên hoá đơn
  lần mua cuối / kỳ sau (không vượt giá trị hàng hoá trên hoá đơn) hoặc hoá đơn điều chỉnh kèm bảng kê số hoá đơn, số tiền, tiền thuế điều chỉnh.
- 157: `company_settings.rebate_sale_account / rebate_accrual_debit / rebate_accrual_credit` (điền sẵn 5211 cho đơn vị đang có TK 5211; đơn vị mới để trống);
  `rebate_agreements` (+ `rebate_agreement_items` phạm vi mặt hàng / nhóm, `rebate_tiers`), `rebate_settlements` (+ `rebate_settlement_lines` = bảng kê),
  `rebate_accrual_lines`; `vouchers.rebate_settlement_id / allowance_account / rebate_invoice_id`.
- `Domain/Rebate`: kiểm điều khoản, tính bậc (toàn bộ / luỹ tiến; % / tiền một đơn vị / cố định), chia số chiết khấu cho dòng hoá đơn (dư lớn nhất), thuế
  điều chỉnh theo nhóm (bên bán mặt hàng × thuế suất × vụ việc; bên mua thuế suất), kỳ quyết toán theo lịch cắt theo thời hạn.
- `RebateEndpoints` (`/rebates`): thoả thuận (nháp → duyệt / bỏ duyệt / đóng / mở lại, nhân bản), xem trước kỳ, quyết toán (hoá đơn điều chỉnh kèm bảng kê;
  trừ trên hoá đơn bán của lần mua cuối / kỳ sau; chốt kỳ không đạt), huỷ quyết toán, bảng kê (+ căn cứ tính lại hiện nay), sổ quyết toán, tiến độ.
  Bên bán lập TL chỉ giảm giá ghi Nợ TK đơn vị chọn (`Trade.BuildPostings` allowanceAccount); bên mua lập CP chỉ giảm giá mỗi thuế suất một chứng từ, chia
  theo bảng kê (`TradeService` rebuild lấy căn cứ phân bổ từ `rebate_settlement_lines`). Hoàn nhập trích trước bằng chứng từ hệ thống HT.
- Cuối kỳ: bước `rebate-accrual` (chứng từ CT) — ước tính luỹ kế đến cuối tháng − đã trích; chặn chạy lại / huỷ khi có tháng sau hoặc kỳ đã quyết toán.
- Hoá đơn điện tử: dòng TChat 3 (chiết khấu thương mại) cho chứng từ chiết khấu gắn hoá đơn; tổng hợp theo thuế suất trừ chiết khấu; chặn vượt giá trị
  cùng thuế suất; chứng từ chiết khấu gắn hoá đơn không lập hoá đơn điều chỉnh riêng.
- Chặn sửa / xoá / bỏ ghi sổ: chứng từ do quyết toán lập (chỉ huỷ quyết toán), hoá đơn trong bảng kê hoặc có chiết khấu trừ trên nó.
- Quyền mới `rebate.edit`, `rebate.approve`. Việc cần làm "rebate-settle" (kỳ đã kết thúc chưa quyết toán).
- Web: màn "Chiết khấu thương mại theo doanh số" (Bán hàng → Nghiệp vụ) và "… được hưởng theo doanh số" (Mua hàng → Nghiệp vụ): thoả thuận, chi tiết kỳ,
  quyết toán, bảng kê (Excel), tiến độ, sổ quyết toán; Tuỳ chọn đơn vị mục TK chiết khấu; Thực hiện cuối kỳ thêm bước trích trước.
- Kiểm thử: `dotnet test` 855/855 (`RebateTests` mới); `npx tsc -b`; t204 (mới) — đạt; `ui/erp-204-shot.js` — đạt, đã xem ảnh; hồi quy t154, t155, t164,
  t170, t177 (hoá đơn điện tử), t190, t197 (cuối kỳ), t184, t201, t182 — đạt.

## 2026-12-12 — Claude — Khả năng đáp ứng đơn bán (156)
- Người dùng "Tiếp nhé" → TODO_AI.md ERP-GAPS-2 mục (3).
- 156: `company_settings.atp_check` (mặc định bật), `atp_warn_days` (mặc định 7). Kết quả không lưu — tính mỗi lần.
- `Domain/Atp`: tồn cuối ngày B(t) từ tồn hôm nay + luồng hàng (trước hôm nay coi như hôm nay; cùng ngày nhập trước xuất); số hứa giao được ngày d =
  min(B(t), t ≥ d) ≥ 0; `Check` (ngày sớm nhất đủ hàng), `Timeline`, `Allocate` (theo ngày: hàng về → trả phần còn nợ ngày trước theo thứ tự → nhu cầu
  trong ngày theo Priority; nhu cầu không phải đơn bán Priority 0 nên trước đơn bán).
- `MrpEndpoints.ProductionFlowsAsync` tách từ ComputeAsync (thành phẩm còn phải làm, đã hoàn thành chưa nhập, NVL còn phải xuất) — dùng chung.
- `AvailabilityEndpoints`: POST `/atp/check` (dòng đang lập, quy đổi đơn vị, cộng theo mặt hàng, bỏ dịch vụ; đơn mới = kiểm thêm không lấy hàng đã hứa;
  đơn đang sửa = phân bổ ở chỗ của chính đơn với phần còn phải giao), GET `/atp/items/{id}` (diễn biến), GET `/atp/sales-orders` (phân bổ từng dòng đơn
  bán đang mở, lọc hạn giao / khách / mặt hàng / chỉ dòng thiếu). Việc cần làm "sales-shortage" (dòng thiếu có hạn giao trong N ngày, cả quá hạn).
- Web: màn "Khả năng đáp ứng đơn bán" (Bán hàng → Báo cáo) + hộp diễn biến tồn mặt hàng; dải `AtpNotice` trên đơn bán hàng (đang thực hiện) — mặt hàng
  thiếu, ngày đủ hàng, nút "Dời ngày giao đến …"; Tuỳ chọn đơn vị mục "Khả năng đáp ứng đơn bán".
- Kiểm thử: `dotnet test` 847/847 (`AtpTests` mới); `npx tsc -b`; t203 (mới) — đạt; `ui/erp-203-shot.js` — đạt, đã xem ảnh; hồi quy t190 (MRP sau khi
  tách hàm), t150, t182, t183, t201, t122, t125, t184 — đạt.

## 2026-12-12 — Claude — Đánh giá nhà cung cấp (155)
- Người dùng "Tiếp nhé" → TODO_AI.md ERP-GAPS-2 mục (2).
- 155: bảng `supplier_evaluations` (kết quả đã lưu theo NCC × kỳ: điểm 4 tiêu chí, tổng, hạng A–D, trọng số, ngày trễ cho phép, ghi chú; duy nhất theo kỳ).
- `Domain/SupplierScore`: giá = 100 − 2 × % đắt hơn bình quân (rẻ hơn = 100); đúng hạn / đủ số lượng = tỷ lệ giá trị; chất lượng = 100 − 5 × % (trả lại +
  giảm giá) / giá trị mua; tổng theo trọng số, tiêu chí không có số liệu bỏ khỏi tổng (chia lại trọng số); hạng A ≥ 85, B ≥ 70, C ≥ 50, D.
- `SupplierEvaluationEndpoints`: GET `/ap/supplier-evaluation` (kỳ, trọng số, ngày trễ cho phép), `/detail` (dòng đơn mua đến hạn, giá so bình quân, trả lại /
  giảm giá, lịch sử), POST `/ap/supplier-evaluations` (lưu kỳ — lưu lại thay điểm, giữ ghi chú), PUT ghi chú, DELETE. Giá: dòng hoá đơn MH đã ghi sổ trong
  kỳ, mặt hàng mua từ ≥ 2 NCC, so giá bình quân các NCC; đúng hạn / đủ: dòng đơn mua (mở / xong) có ngày giao trong kỳ, nhận qua MH / NK đã ghi sổ đến hạn
  (+ ngày trễ) / đến max(cuối kỳ, hạn + ngày trễ); chất lượng: TM đã ghi sổ + CP chỉ giảm giá.
- So sánh báo giá NCC (`/purchase-requests/{id}/comparison`) trả hạng / điểm đã lưu gần nhất của từng NCC; hộp so sánh hiện nhãn hạng.
- Web: màn "Đánh giá nhà cung cấp" (Mua hàng → Báo cáo), trọng số / ngày trễ trên thanh tham số, "Lưu kết quả kỳ", bấm đúp xem chi tiết 4 tab.
- Kiểm thử: `dotnet test` 841/841 (`SupplierScoreTests` mới); `npx tsc -b`; t202 (mới) — đạt; `ui/erp-202-shot.js` — đạt, đã xem ảnh; hồi quy t184, t201,
  t155, t159, t190 — đạt.

## 2026-12-12 — Claude — Đối chiếu hoá đơn mua với đơn mua, chặn thanh toán (154)
- Người dùng: "chạy Web và làm tiếp, xem [ERP lớn] có gì để tích hợp". Web (5180) và API (5190) đang chạy. Đợt đối chiếu 11/12 đã làm hết danh sách; đợt 2 rà
  thêm các chức năng đặc trưng chưa có (TODO_AI.md ERP-GAPS-2, 10 mục) và làm mục (1): kiểm hoá đơn mua theo đơn mua với dung sai + chặn thanh toán.
- 154: `company_settings.invoice_match / match_price_percent / match_qty_percent`; `vouchers.match_issues`, `payment_released_by / _at / payment_release_note`.
- `Domain/InvoiceMatch`: gộp theo dòng đơn mua; đơn giá sau chiết khấu cao hơn đơn quá dung sai (khác loại tiền không so giá), số lượng luỹ kế (hoá đơn MH khác
  đã ghi sổ trừ hàng trả lại + hoá đơn này) vượt số đặt quá dung sai → câu lệch. Giá thấp hơn / lên hoá đơn thiếu không chặn.
- `InvoiceMatchStore`: RefreshAsync (cuối SaveCoreAsync + khi ghi sổ), BlockedAsync, POST `/trade-vouchers/{id}/payment-release` (lý do bắt buộc, nhật ký) và
  `/payment-block` (chặn lại) — quyền mới `payment.release`.
- Chặn: `SaveItemsAsync` từ chối hoá đơn bị chặn (đối trừ tay, phiếu thu / chi từ hoá đơn, trả tiền hàng loạt), đối trừ tự động bỏ qua; open-invoices,
  due-invoices, màn đối trừ đánh dấu; việc cần làm "payment-blocked".
- Web: Tuỳ chọn đơn vị mục "Đối chiếu hoá đơn mua với đơn mua"; Hoá đơn mua hàng cột "Thanh toán: Bị chặn", dải các dòng lệch dưới chi tiết, nút Trả tiền
  khoá, "Gỡ chặn thanh toán" (hộp lý do) / "Chặn lại"; Đề xuất thanh toán và Tạo phiếu chi từ hoá đơn: nhãn "Chặn thanh toán", không chọn được (chọn tất cả bỏ
  qua); Đối trừ: nhãn "Chặn TT".
- Kiểm thử: `dotnet test` 832/832 (`InvoiceMatchTests` mới); `npx tsc -b`; t201 (mới) — đạt; `ui/erp-201-shot.js` — đạt, đã xem ảnh; hồi quy t009, t024, t025,
  t030, t041, t053, t063, t068, t099, t104, t106, t118, t147, t155, t158, t159, t161, t184, t190, t198, t199, t200 — đạt (t117 cần API chế độ lưu tệp ra thư mục).

## 2026-12-12 — Claude — Serial trên lệnh lắp ráp / tháo dỡ và nhập kho thành phẩm Tính giá thành (153)
- Người dùng "Tiếp nhé" → mục "còn có thể" cuối của serial (144). Lỗ hổng cùng loại nhập Excel: phiếu xuất / nhập do thực hiện lệnh lắp ráp và phiếu NK
  thành phẩm do Tính giá thành lập (luôn ghi sổ, qua `SaveInTxAsync`) không có serial và không kiểm → hàng theo dõi serial lọt không serial.
- 153: `assembly_orders.serials`, `assembly_order_lines.serials` (varchar[]). Tính giá thành lưu serial trong `period_jobs.detail` (không đổi bảng).
- `AssemblyEndpoints`: serial hàng chính / từng dòng linh kiện (chuẩn hoá, hàng phải theo dõi serial, không nhiều hơn số lượng, không trùng); lệnh lưu thiếu
  serial được; thực hiện mang serial sang phiếu xuất / nhập rồi `SerialStore.EnsureAsync` cả hai (ghi sổ thiếu serial → 400, lệnh vẫn nháp); dòng đích danh tự
  chia lô thì serial chia theo thứ tự (`SerialRules.Distribute`). Huỷ thực hiện kiểm chuỗi serial (qua `DeleteInTxAsync`). Đọc mảng: `array_to_string` → tách
  (Dapper không khớp varchar[] với hàm dựng record — lỗi 500 ở GET lệnh và tính lại giá xuất kho khi chưa sửa).
- `PeriodEndService`: `CostingProduct.Serials` → dòng NK; tính lại xoá NK cũ không kiểm serial (`DeleteInTxAsync(checkSerials: false)`) rồi kiểm
  `EnsureAsync(NK mới, serial NK cũ)` — bỏ serial đã bán sau đó → chặn, giữ lại → được. `TradeService.DeleteInTxAsync` thêm `checkSerials`.
- Web: Lắp ráp, tháo dỡ — chi tiết lệnh hiện serial hàng chính + cột Serial linh kiện; hộp lập lệnh có "Serial hàng n/sl" và cột Serial dòng (hộp chọn serial:
  lắp ráp hàng chính nhập mới, linh kiện lấy từ kho; tháo dỡ ngược lại). Tính giá thành: cột Serial thành phẩm (nhập mới, ngày cuối tháng).
- Kiểm thử: `dotnet test` 825/825; `npx tsc -b`; t200 (mới) — đạt; `ui/erp-200-shot.js` — đạt, đã xem ảnh; hồi quy t194, t058, t072, t073, t149, t150, t187,
  t175, t176, t178, t191, t192, t193, t198, t199, t089, t090, t011 — đạt (0 BAD).

## 2026-12-12 — Claude — In giấy bảo hành
- Người dùng "Tiếp nhé" → mục "còn có thể" của serial (144): in phiếu bảo hành. Không có migration (kế tiếp vẫn 153).
- `Domain/WarrantyCardPrint.cs`: "GIẤY BẢO HÀNH" (khách hàng, chứng từ kèm theo, bảng mã hàng / serial / SL / thời hạn / ngày bán / bảo hành đến,
  điều kiện bảo hành in sẵn, ký khách hàng — người bán hàng). Tên "giấy" để khác "phiếu bảo hành" là phiếu dịch vụ loại bảo hành (146).
- GET `/trade-vouchers/{id}/warranty-pdf` (hoá đơn bán, phiếu giao hàng): serial của dòng (hoá đơn lập từ phiếu giao: serial của dòng phiếu giao, ngày bán =
  ngày giao) với thời hạn chụp lúc bán (`trade_line_serials.warranty_months`), hàng không theo dõi serial có thời hạn bảo hành — một dòng theo số lượng.
  GET `/serials/{id}/warranty-pdf`: serial đã bán (chưa trả lại) theo chứng từ bán gần nhất. `PrintEndpoints.WarrantyLinesAsync / WarrantyDocAsync` dùng chung.
- Web: hoá đơn bán hàng / phiếu giao hàng có nút biểu tượng "In giấy bảo hành" (+ menu chuột phải); tra cứu serial có nút "In giấy bảo hành" (chỉ serial đã bán).
- Kiểm thử: `dotnet test` 825/825; `npx tsc -b`; t199 (mới) — đạt, đã xem ảnh PDF; `ui/erp-199-shot.js` — đạt; hồi quy t187, t183, t189, t192.

## 2026-12-12 — Claude — Nhập serial từ Excel (tồn đầu kỳ, chứng từ hàng)
- Người dùng "Tiếp nhé" → mục "còn có thể" của serial (144): nhập serial từ Excel. Không có migration (kế tiếp vẫn 153).
- Phát hiện lỗ hổng: nhập Excel chứng từ hàng (qua `SaveInTxAsync`) không gọi `SerialStore.EnsureAsync` → chứng từ ghi sổ hàng theo dõi serial lọt mà
  không có serial. Nay `TradeImportEndpoints` gọi `EnsureAsync(vid)` sau khi lưu từng chứng từ (lỗi "Dòng n" đổi ra dòng Excel như lỗi khác).
- Nhập chứng từ hàng từ Excel: cột "Serial" (cách nhau `,` `;` xuống dòng); dòng Excel tách nhiều dòng hàng (lô đích danh / dòng hoá đơn gốc của hàng trả lại)
  thì serial chia theo thứ tự (`SerialRules.Distribute`); nhiều serial hơn số lượng → lỗi. Chưa ghi sổ thì thiếu serial vẫn lưu được.
- Nhập tồn kho đầu kỳ từ Excel: cột "Danh sách serial" — ghi thì thay serial của dòng tồn, trống thì giữ; số lượng nhỏ hơn số serial đã khai → lỗi; số lượng 0
  bỏ dòng thì kiểm serial đầu kỳ chưa xuất. Logic dùng chung với màn khai serial đầu kỳ: `SerialStore.SetOpeningAsync` (tách từ PUT `/item-openings/{id}/serials`).
- `SerialRules.Split` (tách ô), `SerialRules.Distribute`.
- Kiểm thử: `dotnet test` 824/824; t198 (mới) — đạt; hồi quy t187, t193, t125, t108, t062, t074, t124, t137, t016, t019.

## 2026-12-12 — Claude — Phí hợp đồng dịch vụ phân bổ qua doanh thu chưa thực hiện (152)
- Người dùng "Tiếp nhé" → mục "còn có thể" cuối của dịch vụ sau bán.
- 152: `service_contracts.revenue_account` (có = phân bổ phí vào TK này), `service_contracts.invoice_voucher_id` (chứng từ thu phí ghi Có 3387),
  `deferred_revenues.service_contract_id` (unique — mỗi hợp đồng một khoản).
- `ServiceContractEndpoints`: lưu hợp đồng có TK doanh thu → tự lập / cập nhật khoản `DV-<số HĐ>` (`DeferredRevenueEndpoints.SaveInTxAsync`, tách từ SaveAsync):
  phí, `ServiceContractRules.FeeMonths` (từ ngày bắt đầu đến hết ngày hết hạn, lẻ ngày làm tròn lên), tháng của ngày bắt đầu, khách hàng, chứng từ gốc,
  Đang hiệu lực theo hợp đồng. Đã phân bổ: không đổi TK / tháng bắt đầu, phí không nhỏ hơn số đã phân bổ; bỏ phân bổ / xoá hợp đồng khi đã phân bổ → 409.
  GET `/service-contracts/invoice-sources` (chứng từ ghi Có 3387 của khách chưa gắn khoản khác); danh sách trả TK, chứng từ thu phí, đã phân bổ / còn lại.
- `DeferredRevenueEndpoints`: khoản theo hợp đồng không sửa / xoá trực tiếp (409); danh sách thêm `service_contract_code`.
- Việc cần làm "service-contract-fees": hợp đồng phân bổ phí đã bắt đầu mà chưa gắn chứng từ thu phí.
- Web: form hợp đồng có ô "Phân bổ phí vào doanh thu…", TK doanh thu, chứng từ thu phí, dòng tóm tắt số tháng / số mỗi tháng; danh sách thêm cột
  Phân bổ vào TK / Chứng từ thu phí ("Chưa gắn") / Đã phân bổ / Còn lại; danh mục doanh thu chưa thực hiện có cột Hợp đồng dịch vụ, khoá Sửa / Xoá.
- Kiểm thử: `dotnet test` 822/822 (+ FeeMonths, DeferredCode); `npx tsc -b`; t197 (mới) — đạt; `ui/erp-197-shot.js` — đạt, đã xem ảnh; hồi quy t185, t189, t196.

## 2026-12-12 — Claude — Dịch vụ sau bán: việc cần làm, lọc phiếu đang mở / quá hạn, in phiếu dịch vụ
- Người dùng "Tiếp nhé" → mục "còn có thể" của dịch vụ sau bán (146). Không có migration (kế tiếp vẫn 152).
- `TodoEndpoints`: thêm 3 việc — "service-tickets" (phiếu chưa xong / trả / từ chối có hạn xử lý < hôm nay, phiếu khẩn đang mở; đỏ nếu có phiếu khẩn),
  "service-visits" (kỳ bảo trì quá hạn / sắp đến 7 ngày chưa lập phiếu — dùng `ServiceContractEndpoints.ScheduleAsync`, nay `internal`, khoảng 1 năm trước → +7 ngày),
  "service-contracts" (hợp đồng dịch vụ đang hiệu lực hết hạn trong 30 ngày, số tiền = tổng phí). Email việc cần làm hằng ngày dùng chung.
- `SerialEndpoints`: GET `/warranty-claims` nhận `status=open` (đang mở) / `overdue` (quá hạn xử lý) — bỏ qua khoảng ngày; GET `/warranty-claims/{id}/pdf` in phiếu
  dịch vụ (`Domain/ServiceTicketPrint.cs`: tiêu đề theo loại, khách hàng, thiết bị + diện chi trả, tiếp nhận, kết quả xử lý, vật tư thay thế từ phiếu xuất,
  hoá đơn thu phí, ký khách hàng / kỹ thuật viên / người lập).
- Web: màn phiếu dịch vụ có nút "In phiếu", lọc trạng thái thêm "Đang mở (mọi ngày)", "Quá hạn xử lý (mọi ngày)".
- Kiểm thử: `dotnet test` 814/814; `npx tsc -b`; t196 (mới) — đạt; `ui/erp-196-shot.js` — đạt, đã xem ảnh việc cần làm + ảnh PDF; hồi quy t189, t177, t174, t158, t134.

## 2026-12-12 — Claude — Vị trí kho phần 5: sức chứa vị trí (151)
- Người dùng "Tiếp nhé" → mục "còn có thể" cuối của vị trí kho.
- 151: `warehouse_bins.capacity` (tổng số lượng tối đa, mọi mặt hàng, đơn vị cơ bản; > 0), `warehouse_bins.capacity_block` (chặn khi vượt).
- `BinEndpoints`: danh mục thêm sức chứa / chặn (chặn cần có sức chứa, không thì tự bỏ), danh sách trả `free`, `fill_pct`. `EnsureBinBalancesAsync` gọi thêm
  `EnsureBinCapacityAsync`: vị trí bật chặn không vượt sức chứa ở ngày có hàng vào thêm, chỉ xét từ ngày sớm nhất mà giao dịch hiện tại ghi vào vị trí (dòng
  `stock_entries` / `bin_move_lines` có `xmin` = giao dịch hiện tại) → vượt sẵn từ trước không chặn chứng từ khác, lấy bớt khỏi vị trí quá đầy vẫn được.
  Kiểm kê (xử lý chênh lệch) bỏ qua kiểm sức chứa qua cờ giao dịch `erp.skip_bin_capacity` (`SkipCapacityCheckAsync`, `set_config(..., true)`).
- Nhập Excel danh mục vị trí: cột "Sức chứa", "Chặn khi vượt sức chứa".
- Web: danh mục vị trí có cột Sức chứa / Còn trống / % đầy / Chặn khi đầy, form có ô sức chứa + chặn; ô chọn vị trí ghi "trống X" / "đầy"; gợi ý vị trí khi
  nhập vào (phiếu nhập, kho nhận của chuyển kho, lắp ráp / tháo dỡ, tính giá thành) bỏ qua vị trí đã đầy; dòng nhập vượt chỗ trống hiện cảnh báo.
- Kiểm thử: `dotnet test` 814/814; `npx tsc -b`; t195 (mới) — đạt; `ui/erp-195-shot.js` — đạt, đã xem ảnh; hồi quy t031, t191, t192, t193, t194.

## 2026-12-12 — Claude — Vị trí kho phần 4: vị trí trên lệnh lắp ráp / tháo dỡ và nhập thành phẩm tính giá thành (150)
- Người dùng "Tiếp nhé" → làm phần "còn có thể" cuối của vị trí kho: phiếu kho do phần mềm lập từ lệnh / kết quả tính giờ cũng mang vị trí.
- 150: `assembly_orders.bin_id` (hàng chính: lắp ráp — nơi để, tháo dỡ — nơi lấy), `assembly_order_lines.bin_id` (linh kiện).
- `AssemblyEndpoints`: `AssemblyInput.BinId`, `AssemblyLineInput.BinId`; lưu kiểm vị trí thuộc kho (hàng chính — kho của lệnh, linh kiện — kho của dòng); thực hiện
  truyền vị trí xuống dòng XK / NK (kể cả dòng tự chia lô đích danh, đồng bộ giá sau tính giá xuất kho) và lưu qua `SaveInTxAsync(..., enforceBins: true)` — kho bắt
  buộc ghi vị trí chặn như lập phiếu tay; vị trí không đủ hàng bị chặn (kiểm tồn vị trí). Chi tiết / danh sách lệnh trả `bin_id`, `bin_code`.
- Tính giá thành: `CostingProduct.BinId` → dòng phiếu nhập thành phẩm; kết quả tính lưu `bin_id` (mở lại màn giữ vị trí). Không chặn kho bắt buộc (phiếu cuối kỳ tự lập).
- Web: `lib/binStock.ts` (`useBinStock`: danh mục vị trí, tồn từng vị trí tại ngày, danh sách chọn kèm tồn, gợi ý vị trí chứa nhiều hàng nhất, kho mặc định). Lập lệnh
  lắp ráp / tháo dỡ: ô "Vị trí để hàng / lấy hàng", cột "Vị trí lấy / để" linh kiện (tự gợi ý khi chọn hàng / kho / lấy theo định mức), danh sách + chi tiết lệnh có vị
  trí. Tính giá thành: cột Vị trí từng thành phẩm (gợi ý, cả khi lấy SL từ lệnh sản xuất).
- Kiểm thử: `dotnet test` 814/814; `npx tsc -b`; t194 (mới) — đạt; `ui/erp-194-shot.js` — đạt, đã xem ảnh; hồi quy t058 (lắp ráp), t072, t073, t149, t150, t175,
  t176, t178, t011 costing + steps, t191, t192, t193.

## 2026-12-12 — Claude — Vị trí kho phần 3: nhập liệu vị trí (Excel, chia dòng theo vị trí)
- Người dùng "Tiếp nhé" → làm tiếp phần "còn có thể" của vị trí kho: đưa dữ liệu vị trí vào nhanh khi chuyển sang dùng. Không đổi CSDL (kế tiếp vẫn 150).
- Nhập Excel danh mục (`ImportEndpoints`): kho thêm cột "Bắt buộc ghi vị trí"; loại mới `warehouse-bins` (Mã kho + Mã vị trí viết hoa, ghép theo kho + mã, trùng trong
  tệp / kho không có báo theo dòng); loại mới `bin-placements` "Xếp hàng vào vị trí" (Mã kho, Mã vị trí, Mã hàng, Số lượng, Ngày — trống = ngày bắt đầu dùng): mỗi
  (kho, ngày) một phiếu điều chuyển vị trí lấy từ "chưa xếp vị trí", kiểm hàng chưa xếp đủ tại ngày + tồn vị trí không âm, lỗi báo cho mọi dòng của phiếu.
- Nhập chứng từ hàng từ Excel (`TradeImportEndpoints`): cột "Vị trí" (aliases Mã vị trí, Ngăn kệ) và "Vị trí kho nhận" (chuyển kho); vị trí phải thuộc kho của dòng;
  lưu qua `SaveInTxAsync(..., enforceBins: true)` — kho bắt buộc ghi vị trí chặn như lưu trên màn. `TradeImport.Row` thêm `BinCode`, `ToBinCode`.
- Web: danh mục vị trí có nút "Nhập từ Excel" → màn `inventory/bin-import` (màn nhập dùng chung, chọn sẵn danh mục vị trí). Dòng xuất / chuyển kho lấy ở vị trí không
  đủ hàng hiện liên kết "Vị trí còn X — chia theo vị trí": tách dòng lấy từ vị trí đang chọn trước rồi vị trí còn nhiều hàng nhất (không áp dụng dòng đơn vị quy đổi,
  lô, serial, chiết khấu tiền cố định; không đủ cả kho thì báo).
- Kiểm thử: `dotnet test` 814/814; `npx tsc -b`; t193 (mới) — đạt; `ui/erp-193-shot.js` — đạt, đã xem ảnh; hồi quy t062, t082 (nhập chứng từ Excel), t016 (nhập
  danh mục), t191, t192.

## 2026-12-12 — Claude — Vị trí kho phần 2: kiểm kê theo vị trí, gợi ý vị trí, in vị trí (149)
- Người dùng "Tiếp nhé" sau khi hết danh sách đã chọn → làm tiếp các phần "còn có thể" của vị trí kho (tính năng vừa xong, dùng thực tế còn thiếu).
- 149: `stocktakes.by_bin`, `stocktakes.bin_move_id` (FK bin_moves, set null), `stocktake_lines.bin_id`; bỏ unique (stocktake_id, item_id) → chỉ mục duy nhất
  (stocktake_id, item_id, coalesce(bin_id, 0)).
- `Domain/Bins` thêm `BinCount.Reconcile`: một mặt hàng thừa ở vị trí này, thiếu ở vị trí kia → điều chuyển (ghép lần lượt), phần còn lại là thừa / thiếu thật.
- `StockEndpoints`: lập biên bản theo vị trí (kho phải có vị trí; `SystemLinesAsync` — tồn từng vị trí + phần chưa xếp, giá trị chia theo số lượng, dòng cuối nhận làm
  tròn); sửa / thêm dòng theo (mặt hàng, vị trí); xử lý chênh lệch: phiếu điều chuyển vị trí (số `VT`, `BinEndpoints.NextNoAsync` thành internal) + NK / XK có vị trí
  (`TradeLineInput.BinId`); biên bản thường giữ nguyên cách cũ. Danh sách / màn biên bản tính giá trị thừa / thiếu theo chênh lệch ròng từng mặt hàng; đơn giá vốn
  dòng = bình quân mặt hàng.
- In PDF chứng từ hàng: cột "Vị trí" khi có dòng ghi vị trí; chuyển kho in "KHO1 · A1 → KHO2 · B1" (`TradePrintLine.Bin/ToBin`).
- Web: Kiểm kê mới có ô "Kiểm kê theo vị trí" (chỉ bật với kho có vị trí); biên bản có cột vị trí, thêm dòng chọn vị trí, xác nhận nêu phiếu điều chuyển, link phiếu
  điều chuyển; danh sách ghi "(theo vị trí)". Chứng từ hàng tự gợi ý vị trí khi chọn hàng / đổi kho (vị trí còn nhiều hàng nhất của mặt hàng).
- Kiểm thử: `dotnet test` 814/814 (`BinCountTests` 2); `npx tsc -b`; t192 (mới; bước `ui`) — đạt; `ui/erp-192-shot.js` — đạt, đã xem ảnh; erp-191-shot.js thêm kiểm
  gợi ý vị trí — đạt; hồi quy t031 (kiểm kê), t191, t190, t187.

## 2026-12-12 — Claude — Vị trí trong kho (ngăn / kệ, 148)
- Phần thứ hai người dùng chọn (sau MRP). 148: `warehouse_bins` (mã duy nhất trong kho), `warehouses.require_bin`, `trade_lines.bin_id` / `to_bin_id`,
  `stock_entries.bin_id` (+ chỉ mục một phần), `bin_moves` / `bin_move_lines` (điều chuyển vị trí trong cùng kho — chỉ số lượng, không sổ cái).
- `Domain/Bins` (`BinRules`: ô kho × vị trí theo kiểu chuyển động kho, vị trí của bút toán kho — nhập của chuyển kho lấy vị trí kho đến, kiểm dòng phiếu điều chuyển).
- `TradeService`: `ResolveLineBinsAsync` khi lưu (vị trí phải thuộc kho của dòng; dòng dịch vụ / không chuyển động kho / HĐ từ phiếu giao / chi phí mua không ghi
  vị trí); `InsertStock` ghi `bin_id`; `EnsureNoNegativeStock` gọi thêm `BinEndpoints.EnsureBinBalancesAsync` (tồn từng vị trí không âm ở mọi ngày — kho chưa có vị trí bỏ
  qua). Kho bắt buộc ghi vị trí chỉ chặn khi lưu từ màn chứng từ (`SaveAsync(..., enforceBins: true)` ở `TradeEndpoints`); chứng từ tự lập không chặn.
- `BinEndpoints`: danh mục `/warehouse-bins` (mã viết hoa; vị trí đã có chứng từ không đổi kho), `/warehouse-bins/stock` (một mặt hàng), `/warehouse-bins/on-hand`
  (mọi vị trí — gợi ý trên chứng từ, quyền xem chứng từ), `/bin-moves` CRUD (số `VT` tự cấp; vị trí thuộc kho phiếu; lấy từ "chưa xếp vị trí" phải đủ tại ngày;
  sửa / xoá kiểm lại), báo cáo `/reports/bin-stock`, `/reports/bin-ledger` (luồng: bút toán kho + tồn đầu kỳ là "chưa xếp vị trí" + phiếu điều chuyển).
- Web: Tồn kho › Danh mục **Vị trí trong kho**; kho thêm "Bắt buộc ghi vị trí", cột số vị trí; dòng chứng từ hàng có ô vị trí (và vị trí kho nhận khi chuyển kho) kèm
  tồn từng vị trí; Nghiệp vụ **Điều chuyển vị trí trong kho**; Báo cáo **Tồn kho theo vị trí** (bấm đúp → sổ chi tiết vị trí, mở chứng từ); sơ đồ quy trình kho.
  `CatalogSpec.invalidates` nhận nhiều danh mục.
- Kiểm thử: `dotnet test` 812/812 (`BinTests` 3); `npx tsc -b`; t191 (mới; bước `ui`) — đạt; `ui/erp-191-shot.js` — đạt, đã xem ảnh; hồi quy t190, t187, t184,
  t176, t150.

## 2026-12-12 — Claude — Hoạch định nhu cầu vật tư (MRP, 147)
- Người dùng chọn làm "cả hai, MRP trước" (MRP rồi vị trí kho). 147: `items.lead_time_days`, `min_order_qty`, `order_multiple`, `supply_type` (auto / buy / make);
  `mrp_forecasts` (dự báo / kế hoạch theo ngày cần); `mrp_runs` (tham số + kết quả JSON) + `mrp_planned_orders` (lệnh dự kiến; `order_id` / `production_order_id`
  on delete set null — xoá chứng từ thì lệnh dự kiến trở lại chưa lập).
- `Domain/Mrp`: cấp định mức (Kahn; vòng lặp → báo đúng các mặt hàng trong vòng), gộp ngày / tuần (thứ Hai) / tháng, trừ dự báo bằng đơn bán cùng tháng, lô đặt
  (tối thiểu, bội số, làm tròn lên 3 số lẻ), tính thuần theo ngày (nguồn trước nhu cầu; ngày tính luôn xét tồn an toàn), lệnh SX dự kiến bung NVL vào ngày bắt đầu,
  ngày đặt = ngày cần − thời gian (trước ngày tính → trễ).
- `MrpEndpoints`: nhu cầu = SO còn phải giao (chứng từ đã ghi sổ, bỏ dòng HĐ từ phiếu giao), dự báo, NVL còn phải xuất của lệnh SX đang làm (`ProductionOrders.Materials`),
  xuất kho ghi sổ sau ngày tính; nguồn = tồn (lọc kho), PO còn phải nhận, PR chưa đặt mua (tuỳ chọn), thành phẩm còn phải làm (ngày hoàn thành dự kiến), đã báo hoàn
  thành chưa nhập kho (tháng sau tháng tính giá thành gần nhất), nhập kho sau ngày tính. Chuyển: MO (mỗi lệnh dự kiến một lệnh — `ProductionOrderEndpoints.CreateInTxAsync`
  tách từ POST), PO (mỗi NCC một đơn, gộp dòng cùng hàng, ngày giao = ngày cần sớm nhất), PR (một đề nghị, người đề nghị là nhân viên). `/mrp-forecasts` (SimpleCrud).
- Web: Giá thành › **Hoạch định nhu cầu vật tư (MRP)** (cũng ở Mua hàng › Nghiệp vụ) — tham số, lần chạy, lệnh dự kiến sửa SL / NCC / giá, lập lệnh SX / đơn mua /
  đề nghị mua, tổng hợp theo mặt hàng, diễn biến tồn dự kiến; **Dự báo nhu cầu, kế hoạch sản xuất** (danh mục); mặt hàng thêm cách cung ứng, thời gian, SL tối thiểu,
  bội số; sơ đồ quy trình Giá thành / Mua hàng thêm bước.
- Kiểm thử: `dotnet test` 809/809 (`MrpTests` 10); `npx tsc -b`; t190 (mới; bước `ui`) — đạt; `ui/erp-190-shot.js` — đạt, đã xem ảnh; hồi quy t150, t176, t184, t187.

## 2026-12-11 — Claude — Dịch vụ sau bán (146)
- Người dùng yêu cầu làm tiếp "dịch vụ sau bán". 146: `warranty_claims` mở rộng thành phiếu dịch vụ — `kind` (bảo hành / sửa chữa / bảo trì / lắp đặt), thiết bị theo
  serial hoặc `item_id` (hoặc chỉ hợp đồng), `technician_id` (nhân viên), `priority`, `due_date`, `contract_id`, `planned_date` (kỳ bảo trì, duy nhất theo hợp đồng),
  `labor_amount`, `coverage`; `service_contracts` (khách, thời hạn, phí, chu kỳ bảo trì tháng) + `service_contract_serials`; `vouchers.service_ticket_id`.
- Diện chi trả xét khi lưu theo ngày nhận: phiếu bảo trì theo hợp đồng còn hiệu lực → hợp đồng; còn bảo hành (lần bán gần nhất) → bảo hành; thiết bị thuộc hợp đồng còn
  hiệu lực (tự tìm theo serial) → hợp đồng; còn lại → tính phí. Khách mặc định: khách đã mua / khách của hợp đồng.
- `ServiceContractEndpoints`: danh sách (số thiết bị, số phiếu, đang hiệu lực), chi tiết (thiết bị, phiếu, các kỳ), `/schedule` (kỳ = bắt đầu + k × chu kỳ tới hết hạn —
  `Domain/ServiceContractRules.Visits`; đã làm / đang làm / quá hạn / sắp đến hạn 7 ngày / kế hoạch), thêm / sửa (serial theo số, trùng mã nhiều hàng ghi MÃHÀNG/SERIAL;
  đã có phiếu theo kỳ → không đổi ngày bắt đầu / chu kỳ) / xoá (có phiếu → 409).
- Chứng từ hàng: `TradeInput.ServiceTicketId` (chỉ XK linh kiện, HD tính phí); danh sách phiếu có giá vốn linh kiện, doanh thu, chứng từ, quá hạn xử lý; xoá phiếu đã có
  chứng từ → 409.
- Web: Bán hàng › Dịch vụ sau bán — **Phiếu dịch vụ, bảo hành** (loại, chi trả, KTV, ưu tiên, hạn xử lý, linh kiện / doanh thu; nút Xuất linh kiện — XK Nợ 6415 gắn
  phiếu, Lập hoá đơn — HD gắn phiếu), **Hợp đồng dịch vụ, bảo trì** (+ các kỳ bảo trì, lập phiếu theo kỳ), **Lịch bảo trì**; chứng từ hiện "theo phiếu dịch vụ …".
- Kiểm thử: `dotnet test` 799/799 (`ServiceContractTests`); `npx tsc --noEmit`; t189 (mới; bước `ui`) — đạt; `ui/erp-189-shot.js` — đạt, đã xem ảnh; hồi quy t187
  (+ ui/erp-187-shot.js), t188, t183, t009, t106, t147, t153.

## 2026-12-11 — Claude — Hoa hồng nhân viên bán hàng (145)
- Người dùng yêu cầu làm tiếp "hoa hồng". 145: `commission_rules` (NV / nhóm hàng / mặt hàng, căn cứ doanh thu thuần hoặc lãi gộp, tỷ lệ %, hiệu lực), `commission_postings`
  (lần hạch toán — phiếu kế toán, xoá phiếu xoá theo), `commission_posted_lines` (đã hạch toán theo hoá đơn × NV, invoice_id không khoá ngoại).
- `Domain/CommissionRules`: chính sách cụ thể nhất (NV 4 + mặt hàng 2 / nhóm 1; bằng nhau → hiệu lực muộn hơn, lập sau), hoa hồng dòng = căn cứ × tỷ lệ (làm tròn đồng,
  trả lại âm), phần được hưởng theo tỷ lệ đã thu.
- `CommissionEndpoints`: `/commission-rules` (SimpleCrud); `GET /commissions?from&to&mode=invoiced|collected&asOf` — hoá đơn bán / hàng bán trả lại đã ghi sổ trong kỳ
  có NV (trả lại lấy NV hoá đơn gốc), tỷ lệ đã thu từ tuổi nợ 131 (`DebtEndpoints.AgingAsync`, hoá đơn không qua 131 = đã thu), đã hạch toán, cần hạch toán; hoá đơn
  đã hạch toán nay bị xoá / bỏ ghi sổ / đổi NV → dòng ghi giảm. `POST /commissions/post` (phiếu kế toán PK: mỗi NV một dòng Nợ 6411 / Có 3341, âm ghi ngược), `GET/DELETE
  /commission-postings` (chỉ huỷ lần gần nhất).
- Web: Bán hàng › Danh mục › **Chính sách hoa hồng**; Bán hàng › Nghiệp vụ › **Tính, hạch toán hoa hồng** (theo NV + chi tiết hoá đơn, ghi nhận khi xuất hoá đơn / theo tiền
  đã thu, Hạch toán, Các lần hạch toán).
- Kiểm thử: `dotnet test` 798/798 (`CommissionTests`); `npx tsc --noEmit`; t188 (mới; bước `ui`) — đạt; `ui/erp-188-shot.js` — đạt, đã xem ảnh; hồi quy t009, t024, t037,
  t099, t126, t140, t147, t183, t187.

## 2026-12-11 — Claude — Serial và bảo hành (144)
- Người dùng yêu cầu làm tiếp "serial + bảo hành" (nhóm chỉ làm khi được yêu cầu). 144: `items.track_serial`, `items.warranty_months`; `serials` (số serial theo
  mặt hàng), `trade_line_serials` (serial trên dòng chứng từ hàng, xoá theo dòng; `warranty_months` chụp lúc bán / giao hàng), `opening_serials` (serial tồn đầu
  kỳ), `warranty_claims` (phiếu bảo hành).
- Tình trạng serial KHÔNG lưu: `Domain/SerialRules.Walk` dựng từ chuỗi nhập / xuất / chuyển của chứng từ đã ghi sổ + tồn đầu kỳ (cùng ngày: nhập → chuyển → xuất);
  lỗi khi xuất serial chưa nhập / đã ra khỏi kho / ở kho khác, nhập lại serial đang ở kho. `SerialStore`: ghi serial của dòng khi lưu (dòng nhập tạo serial mới,
  dòng xuất / chuyển / trả lại dùng serial đã có), kiểm sau lưu / ghi sổ / bỏ ghi sổ / xoá (serial cũ lẫn mới) — chứng từ đã ghi sổ phải đủ serial = số lượng
  (nguyên); nháp được thiếu. Hoá đơn lập từ phiếu giao không ghi serial (serial ở phiếu giao); giảm giá hàng bán, chi phí mua không có serial.
- Bảo hành: hạn = ngày bán (HD) / ngày giao (phiếu giao hàng) + số tháng của mặt hàng; khách trả lại → hết theo dõi lần bán đó. Mặt hàng đã có phát sinh kho không
  bật theo dõi serial được (hàng đang tồn không có serial). Tồn đầu kỳ: không giảm số lượng dưới số serial đã khai, xoá / nhập Excel thay toàn bộ kiểm serial.
- `SerialEndpoints`: `GET /serials` (tình trạng, kho, khách, ngày bán, hạn bảo hành), `GET /serials/{id}` (lịch sử + phiếu bảo hành), `GET /serials/available`
  (out: đang ở kho xuất tới ngày; return: đã bán cho khách), `GET/PUT /item-openings/{id}/serials`, `/warranty-claims` (số BHyyMM####, còn bảo hành xét theo ngày nhận).
- Web: danh mục mặt hàng (Theo dõi số serial, Bảo hành tháng); chứng từ hàng: nút "Serial n/m" dưới mặt hàng → hộp nhập (dán / tạo dãy) hoặc chọn serial trong kho
  / đã bán cho khách (quét Enter), kiểm đủ serial trước khi ghi sổ; tồn đầu kỳ: cột + nút Serial; Tồn kho › Tra cứu serial, Bán hàng › Bảo hành (Phiếu bảo hành,
  Tra cứu serial, bảo hành), lập phiếu bảo hành từ serial.
- Kiểm thử: `dotnet test` 795/795 (`SerialTests`); `npx tsc --noEmit`; t187 (mới; bước `ui`) — đạt; `ui/erp-187-shot.js` — đạt, đã xem ảnh; hồi quy t009, t024, t030,
  t099, t106, t125, t126, t137, t140, t141, t147, t150, t153, t154, t164, t170, t176, t182, t183, t184.

## 2026-12-11 — Claude — Lãi lỗ theo bộ phận / kênh / khu vực (báo cáo, không đổi CSDL)
- Việc (6) trong thứ tự đề xuất — dùng mã thống kê (đã mang xuống mọi bút toán doanh thu / giá vốn / chi phí từ 102, 103) làm bộ phận / kênh / khu vực
  (trung tâm lợi nhuận, trung tâm chi phí).
- `Domain/SegmentProfitRules`: khoản mục như B02 (511, 521, 632, 515, 635, 641, 642, 711, 811) theo từng mã + cột chưa gắn mã + tổng; lợi nhuận trực tiếp; chi phí
  chung = phần chưa gắn mã của nhóm TK chọn (mặc định 641, 642) phân bổ theo doanh thu thuần / lợi nhuận gộp / giá vốn / chia đều (làm tròn đồng, lệch vào mã
  trọng số lớn nhất); cột chưa gắn mã trừ đúng phần đã phân bổ → tổng không đổi. `GET /reports/segment-profit?from&to&level=leaf|top&basis&common`
  (top = gộp lên mã cấp 1 của cây; bỏ chứng từ kết chuyển KC).
- Web: Tổng hợp › Báo cáo tài chính › **Lãi lỗ theo bộ phận, kênh, khu vực** (cột theo mã, chọn tiêu thức, chọn TK chi phí chung, gộp cấp 1, xuất Excel).
- Kiểm thử: `dotnet test` 791/791 (`SegmentProfitTests`); `npx tsc --noEmit`; t186 (mới; bước `ui`) — đạt, tổng khớp lãi lỗ trên sổ, kết chuyển KC không đổi số;
  `ui/erp-186-shot.js` — đạt, đã xem ảnh; hồi quy t135, t137, t185.

## 2026-12-11 — Claude — Doanh thu chưa thực hiện 3387 phân bổ nhiều kỳ (143)
- Việc (4) trong thứ tự đề xuất. 143: `deferred_revenues` (mã, nội dung, khách hàng, chứng từ gốc ghi Có 3387, tháng bắt đầu, số tháng, số tiền, đã phân bổ trước khi
  dùng phần mềm, TK 3387 / TK doanh thu, vụ việc, đang theo dõi), `deferred_revenue_lines` (số phân bổ từng tháng, thuộc chứng từ — xoá chứng từ xoá theo).
- `Domain/DeferredRevenueRules`: luỹ kế theo lịch = tổng × k / số tháng (làm tròn đồng, tháng cuối = tổng); số tháng = luỹ kế − đã phân bổ (trước phần mềm + các
  tháng trước trên sổ) → tháng bỏ sót được bù, không vượt phần còn lại. Lịch dự kiến; kiểm TK (3387…, loại 5 / 711), số tiền nguyên, số tháng 1–600.
- Cuối kỳ: nghiệp vụ mới **deferred-revenue** (chứng từ hệ thống **DT** "Phân bổ doanh thu chưa thực hiện"), sau phân bổ CCDC: Nợ 3387 / Có TK doanh thu theo từng
  khoản (khách hàng, vụ việc); chạy theo thứ tự tháng (`EnsureNoLaterRun`), huỷ / chạy lại, báo "số liệu đã đổi" khi sửa khoản.
- `DeferredRevenueEndpoints`: danh sách (đã phân bổ, còn lại, phân bổ gần nhất), lịch từng khoản (theo lịch / trước phần mềm / trên sổ + chứng từ), chứng từ ghi Có
  3387 chưa lập khoản, thêm / sửa (đã phân bổ: không đổi TK, tháng bắt đầu, số trước; số tiền không nhỏ hơn đã phân bổ) / xoá (đã phân bổ → 409).
- Web: Tổng hợp › Cuối kỳ › **Doanh thu chưa thực hiện** (danh sách + lịch phân bổ, form, Lấy từ chứng từ ghi Có 3387); bước mới ở Thực hiện cuối kỳ.
- Kiểm thử: `dotnet test` 783/783 (`DeferredRevenueTests`); `npx tsc --noEmit`; t185 (mới; bước `ui`) — đạt; `ui/erp-185-shot.js` — đạt, đã xem ảnh; hồi quy cuối kỳ
  t007 asset + cleanup, t011 costing / steps / reports / clean, t008, t033, t044, t045, t064–t066, t079, t082, t084, t087, t093, t096, t101, t111, t118, t142, t148,
  t151, t167–t169, t171.

## 2026-12-11 — Claude — Đề nghị mua hàng → báo giá NCC → so sánh → đơn mua (142)
- Việc (3) trong thứ tự đề xuất. 142: `orders.kind` thêm **PR** (đề nghị mua hàng — đối tượng là người đề nghị, nhân viên; VND, giá dự kiến; ngày cần hàng)
  và **RQ** (báo giá nhà cung cấp — hiệu lực đến, ngày giao, loại tiền); `orders.request_id`, `order_lines.request_line_id`.
- Lưu đơn (`SaveOrderInTx`): báo giá NCC / đơn mua theo đề nghị — đề nghị chưa huỷ, dòng theo đề nghị phải là dòng của đề nghị, cùng mặt hàng; **đơn mua theo
  đề nghị thuộc quy trình duyệt (doc_types PR) chỉ lập khi đề nghị duyệt xong**. Đơn mua từ báo giá NCC (`source_order_id`): còn hiệu lực, cùng NCC, cùng đề
  nghị, mỗi báo giá một đơn; báo giá → Đã lập đơn mua (xoá đơn mua → mở lại). Đề nghị đã có báo giá / đơn mua: khoá dòng, không xoá; đặt mua đủ → Hoàn thành,
  huỷ / xoá đơn mua → mở lại (`RefreshRequestAsync`). Hoá đơn chỉ gắn được đơn SO / PO.
- `PurchaseRequestEndpoints`: `GET /purchase-requests/{id}/comparison?asOf` (theo dòng: các giá NCC, đơn giá VND sau CK theo đơn vị cơ bản, chọn được hay không,
  báo giá tốt nhất — `Domain/PurchaseQuotes`: rẻ nhất, bằng giá thì giao sớm, báo giá trước); `POST /purchase-requests/{id}/purchase-orders` (chọn dòng báo giá
  + số lượng → mỗi báo giá một đơn mua, giá / CK / thuế / đơn vị theo báo giá, CK bằng tiền chia theo số lượng).
- Web: Mua hàng › **Đề nghị mua hàng** (nút Lập báo giá NCC cho phần chưa đặt, **So sánh báo giá** — bảng dòng × NCC, ★ rẻ nhất, chọn + số lượng, Lập đơn
  mua), **Báo giá nhà cung cấp** (Lập đơn mua hàng); đơn mua có cột Theo đề nghị / Từ báo giá NCC; quy trình duyệt chọn được loại Đề nghị mua hàng.
- Kiểm thử: `dotnet test` 774/774 (`PurchaseQuotesTests`); `npx tsc --noEmit`; t184 (mới; bước `ui`) — đạt; `ui/erp-184-shot.js` — đạt, đã xem ảnh; hồi quy t009,
  t024, t028, t029, t030, t037, t099, t114, t126, t127, t134, t137, t138, t140, t141, t147, t156, t157, t176, t182, t183 (t014 cần máy nhận thư — không chạy).

## 2026-12-11 — Claude — Phiếu giao hàng tách hoá đơn (141)
- Việc (2) trong thứ tự đề xuất. 141: `vouchers.is_delivery`, `trade_lines.delivery_line_id` (→ dòng phiếu giao).
- Phiếu giao hàng = phiếu xuất kho (XK) đánh dấu giao hàng, bắt buộc khách hàng, TK đối ứng mặc định **157** (Nợ 157 / Có 156); không gắn lệnh sản xuất.
- Hoá đơn bán (HD) có dòng `delivery_line_id`: không xuất kho lại; giá vốn Nợ 632 / Có TK đối ứng của phiếu giao (157) = phần giá trị còn lại của dòng phiếu giao
  chia theo số lượng (`TradeRules.DeliveryCost`, lần lấy hết nhận toàn bộ phần còn lại → 157 về 0); tính lại giá vốn đi theo. Kiểm tra: phiếu giao đã ghi sổ,
  cùng khách, cùng mặt hàng, không vượt số còn lại; dòng có lô không lấy được. Phiếu giao đã lập hoá đơn không xoá / bỏ ghi sổ được (409).
- Đơn bán: `delivered_qty` (phiếu giao + hoá đơn xuất thẳng), `invoiced_qty` không tính phiếu giao. Dự báo dòng tiền, hạn mức nợ: phần đơn chưa lập hoá đơn
  không trừ phiếu giao. `GET /deliveries/pending` (dòng phiếu giao chờ lập hoá đơn, kèm giá / CK / thuế của dòng đơn). Danh sách chứng từ lọc `delivery`.
- Web: màn **Bán hàng › Phiếu giao hàng** (lập mới đã đánh dấu, nút Lập hoá đơn từ phiếu đang chọn); hoá đơn bán nút **Lấy từ phiếu giao** (chọn dòng chờ, dòng ghi
  "Từ phiếu giao …", khoá kho); đơn bán nút **Lập phiếu giao hàng** (phần chưa giao), cột Đã giao; Lập hoá đơn bán từ đơn gộp phần đã giao (từ phiếu giao)
  + phần chưa giao (xuất thẳng) — không xuất kho hai lần.
- Kiểm thử: `dotnet test` 770/770 (`DeliveryTests`); `npx tsc --noEmit`; t183 (mới; bước `ui`) — đạt; `ui/erp-183-shot.js` — đạt, đã xem ảnh; hồi quy t009, t024,
  t025, t029, t030, t046, t047, t050–t053, t069, t093, t096, t099, t104, t106, t111, t114, t125, t126, t137, t140, t147, t153, t154, t164, t167, t170, t176, t182.

## 2026-12-11 — Claude — Đơn vị tính quy đổi (140)
- Người dùng chọn làm theo thứ tự đề xuất sau khi đối chiếu SAP (Business One / S/4HANA): (1) đơn vị quy đổi, (2) phiếu giao hàng tách hoá đơn, (3) đề nghị mua
  → báo giá NCC → đơn mua, (4) doanh thu chưa thực hiện 3387, rồi (6) lãi lỗ theo bộ phận / kênh.
- 140: `item_units` (đơn vị, hệ số = số đơn vị cơ bản / 1 đơn vị, mặc định bán / mua — một mỗi loại, mã vạch); `trade_lines` / `order_lines` thêm `uom`, `uom_factor`,
  `uom_qty`, `uom_price`. quantity / unit_price vẫn theo đơn vị cơ bản (kho, giá vốn, trả lại, báo cáo kho không đổi).
- `TradeRules.ComputeLine`: dòng có đơn vị quy đổi → số lượng kho = SL × hệ số (≤ 3 số lẻ), **thành tiền = SL × đơn giá đã nhập** (không lệch do làm tròn đơn giá
  cơ bản), đơn giá cơ bản = đơn giá / hệ số (tham khảo). `TradeService.ResolveUnitsAsync`: hệ số lấy theo danh mục (không tin giao diện), đơn vị cơ bản → bỏ quy đổi,
  đơn vị lạ → lỗi; quy ước: dòng có `uom` gửi số lượng / đơn giá theo đơn vị đó. Tính lại giá vốn dựng lại dòng từ cột uom đã lưu (hệ số lúc lập).
- Đơn hàng (SO / PO / báo giá) cùng quy tắc; `SameLines` so cả thành tiền. Hoá đơn điện tử (cả gộp) và bản in PDF chứng từ hàng theo đơn vị đã nhập.
  `ItemUnitEndpoints`: `GET /item-units`, `GET / PUT /items/{id}/units` (thay cả bộ; chứng từ cũ giữ đơn vị / hệ số lúc lập). `Domain/ItemUnits.Validate`.
- Web: danh mục mặt hàng nút **Đơn vị quy đổi**; hoá đơn bán / mua, phiếu kho, đơn hàng: ô chọn đơn vị dưới số lượng (mặc định theo chiều bán / mua, đổi đơn vị
  quy lại đơn giá, bảng giá × hệ số, kiểm tồn theo đơn vị cơ bản, chú thích "kho ghi …"); dòng theo dòng nguồn (trả lại, lô, chi phí mua) giữ đơn vị cơ bản;
  lập hoá đơn từ đơn mang đơn vị và phần còn lại quy theo đơn vị đó; không hiện tổng số lượng khi có dòng khác đơn vị.
- Kiểm thử: `dotnet test` 768/768 (`ItemUnitsTests`); `npx tsc --noEmit`; t182 (mới; bước `ui`) — đạt; `ui/erp-182-shot.js` — đạt, đã xem ảnh; hồi quy t009, t024,
  t030, t099, t106, t125, t126, t137, t140, t147, t153, t154, t164, t170, t176.

## 2026-12-11 — Claude — Email hỗ trợ ở footer (139)
- 139: `support_settings.support_email`. `SupportInfo.Error` kiểm tra email (≤ 150 ký tự, đúng dạng); lưu chữ thường. `/api/support` trả `support_email`.
- Web: footer / trang đăng nhập có email (mailto:, giữa hotline và link hướng dẫn); màn Thông tin hỗ trợ thêm ô Email hỗ trợ; lời nhắc quản trị khi chưa thiết lập gì.
- Chưa đặt địa chỉ — người dùng chưa cung cấp (nhập ở Hệ thống › Thông tin hỗ trợ).
- Kiểm thử: `dotnet test` 764/764; `npx tsc --noEmit`; t181 (thêm email, khôi phục giá trị thật) — đạt; `ui/erp-181-shot.js` có email — đạt; ảnh footer 1440px,
  trang đăng nhập đã xem.

## 2026-12-11 — Claude — Giờ hỗ trợ hotline (138)
- 138: giờ hỗ trợ **8h–17h30, T2–T6** — chỉ điền khi hotline vẫn là 1900 6868 và chưa có giờ hỗ trợ. Máy dev đã chạy (giữ đúng dấu "–").
- Footer hiện giờ hỗ trợ cạnh hotline khi màn ≥ 1500px (hẹp hơn: trong chú thích khi rê chuột); trang đăng nhập luôn hiện.
- Kiểm thử: `npx tsc --noEmit`; t181 (khôi phục cả giờ hỗ trợ) — đạt; `ui/erp-181-shot.js` — đạt; đã xem ảnh footer 1920px.

## 2026-12-11 — Claude — Thông tin hỗ trợ mặc định (137)
- 137: hotline **1900 6868**, link hướng dẫn **https://huongdan.scarletsails.vn** ("Hướng dẫn sử dụng") — chỉ điền khi chưa có dòng hoặc dòng đang trống cả hotline lẫn
  link (không ghi đè thiết lập của quản trị); thử ba trường hợp trong giao dịch rollback. Máy dev nhập qua `PUT /api/support`.
- t181: không đòi bảng trống nữa — `run` lưu giá trị đang có rồi khôi phục; `ui` lưu vào state, `clean` khôi phục.
- Kiểm thử: t181 — đạt, giữ nguyên 1900 6868; `ui/erp-181-shot.js` với số thật — đạt, đã xem ảnh trang đăng nhập.

## 2026-12-11 — Claude — Footer: hotline và link hướng dẫn (136)
- 136: `support_settings` (một dòng dùng chung: hotline, ghi chú giờ hỗ trợ, link hướng dẫn, tên link). `Domain/SupportInfo.cs` (kiểm tra hotline: số và + ( ) . - khoảng
  trắng, ≥ 3 chữ số; link http(s) đầy đủ — chặn javascript:; `Dial` cho tel:). `SupportEndpoints`: `GET /api/support` không cần đăng nhập, `PUT /api/support` chỉ
  quản trị hệ thống (`is_admin`), ghi nhật ký không gắn đơn vị.
- Web: `lib/support.ts` (`useSupport`, `supportChanged`); footer và trang đăng nhập có hotline (tel:) + link hướng dẫn (thẻ mới); chưa thiết lập → quản trị thấy
  "Thiết lập hotline, hướng dẫn". Màn **Hệ thống › Thông tin hỗ trợ (hotline, hướng dẫn)**. Footer sắp lại: kết nối / hotline / hướng dẫn / phiên bản không co,
  ngày bắt đầu dùng ẩn dưới 1500px, phím tắt chỉ "Ctrl K".
- Không đặt sẵn số hotline / link — người dùng nhập ở màn thiết lập.
- Kiểm thử: `dotnet test` (`SupportInfoTests`); `npx tsc --noEmit`; t181 (mới — bảng dùng chung, run tự trả về trống, `ui` phải clean) — đạt; `ui/erp-181-shot.js`
  chưa thiết lập + đã thiết lập — đạt, đã xem ảnh 1440 / 1920px.

## 2026-12-11 — Claude — Web: thanh trạng thái (footer)
- `components/AppFooter.tsx`: footer 26px cuối khung ứng dụng — đơn vị (mã, tên, MST), ngày bắt đầu dùng, khoá sổ năm nay (từ `/periods`, bấm mở Khoá sổ kỳ kế
  toán, làm tươi 5 phút / khi đổi đơn vị), người đăng nhập; kết nối máy chủ (`/api/ping` mỗi phút + sự kiện online / offline, báo đỏ khi mất kết nối), Ctrl K,
  `AppCredit` (© năm · phiên bản). Màn < 1100px ẩn mục phụ; không in. Trang đăng nhập có dòng bản quyền / phiên bản.
- API: `GET /api/ping` (không cần đăng nhập — trạng thái, giờ máy chủ). `vite.config.ts` `define` `__APP_VERSION__` (npm_package_version) và `__BUILD_TIME__`;
  `src/globals.d.ts`.
- Kiểm thử: `npx tsc --noEmit`; `npm run build` (ra thư mục tạm, có số phiên bản); `ui/erp-181-shot.js` (đơn vị 1, chỉ đọc) — đạt: đăng nhập, footer, mất mạng /
  có mạng lại, màn hẹp; đã xem ảnh.

## 2026-12-11 — Claude — Thuyết minh B09: vay ngắn hạn / dài hạn
- `Domain/LoanTerms.cs`: `LoanTermRow` (khế ước đi vay còn dư nợ: dư nợ VND, phần dài hạn hoặc null, khế ước dài hạn = kỳ hạn gốc > 12 tháng), `ByAccount`,
  `Split` (ngắn hạn / nợ dài hạn đến hạn trả / dài hạn / cộng — khớp B01 vì dùng cùng `SplitLongTermLoans`).
- `FinancialEndpoints.LoanTermsAsync` tách khỏi `SplitLoansAsync` (B01 và B09 dùng chung); `NoteInput.LoansStart / LoansEnd`.
- `FinancialNotes.LoanSections`: **7.1 Vay và nợ thuê tài chính theo kỳ hạn** (cuối kỳ / đầu kỳ: a) ngắn hạn — vay ngắn hạn, nợ vay dài hạn đến hạn trả; b) dài hạn;
  cộng) và **7.2 Chi tiết khế ước vay cuối kỳ** (khế ước – bên cho vay, loại tiền, lãi suất, đáo hạn; dư nợ, ngắn hạn, dài hạn; dư nợ không gắn khế ước; * chưa
  xác định kỳ hạn). Chỉ lập khi TK 341 có số dư; bảng 7 theo tài khoản giữ nguyên. PDF / Excel thuyết minh dùng chung.
- Kiểm thử: `dotnet test` 747/747; t180 thêm bước 4 (B09, tải PDF / Excel) — đạt; ảnh B09 đã xem; hồi quy t045, t011 reports; B01 / B09 đơn vị 1 không đổi.

## 2026-12-11 — Claude — B01: tách vay và nợ thuê tài chính dài hạn [338]
- Mẫu B01: thêm chỉ tiêu **338 Vay và nợ thuê tài chính dài hạn** (`C(L341)`), [330] = [338] + [341] + [343] (đánh lại số thứ tự dòng con). TK 341 vẫn vào [320]
  phần ngắn hạn.
- `LoanRules.LongTermPortion`: phần gốc đến hạn sau 12 tháng kể từ ngày báo cáo — có lịch trả nợ thì cộng gốc các kỳ sau mốc (không vượt dư nợ), không lịch thì cả
  dư nợ nếu ngày đáo hạn sau mốc, thiếu cả hai → không xác định. `FinancialReports.SplitLongTermLoans`: chuyển phần dài hạn sang TK tạm `L` + TK (chặn ở số dư Có).
- `FinancialEndpoints.SplitLoansAsync` (chỉ B01, cả cột cuối kỳ và đầu năm): khế ước đi vay TK 341x còn dư nợ tại ngày, ngoại tệ quy theo tỷ giá danh mục; cảnh báo
  khế ước không xác định kỳ hạn / thiếu tỷ giá và dư nợ 341 không thuộc khế ước nào (≥ 0,5%) — các phần này giữ ở [320]. Hợp nhất, BCTC nhiều đơn vị, chỉ số
  phân tích (nợ dài hạn / tổng TS) dùng chung.
- Kiểm thử: `dotnet test` 746/746 (`LongTermLoansTests`); t180 (mới) — đạt; ảnh B01 đã xem; hồi quy t026, t179, t025, t045, t046, t118, t049, t054, t129, t133,
  t139, t011 reports.

## 2026-12-11 — Claude — Phân tích tài chính: chỉ số đủ theo mẫu, tiêu chuẩn, kỳ liền trước, phân hệ riêng (135)
- `FinancialRatios`: 22 chỉ số theo 4 nhóm — thêm nợ dài hạn / tổng TS ([330] / [270]), thanh toán lãi vay (([50] + [23]) / [23]), vòng quay phải trả
  ([11] / [311] bình quân) + kỳ trả nợ, vòng quay vốn lưu động ([10] / [100] bình quân) + kỳ luân chuyển; nợ / vốn chủ tính theo %. Mỗi chỉ số có tiêu chuẩn
  mặc định (mức thông dụng) và chiều tốt; `Assess` (vòng quay quy năm trước khi so), `Trend`, `PreviousPeriod` (kỳ trọn tháng lùi đúng số tháng), `StandardLabel`.
- `/reports/financial-ratios`: tham số `compare` = `period` (kỳ liền trước) / `year` (mặc định, cùng kỳ năm trước); bình quân dùng B01 cuối ngày trước ngày bắt
  đầu kỳ (trước đây dùng số đầu năm); mỗi dòng trả tiêu chuẩn, trạng thái kỳ này / kỳ trước, mũi tên, tốt / xấu. 135: `ratio_standards` — GET / PUT
  `/reports/financial-ratios/standards` (chỉ lưu dòng khác mặc định).
- Web: phân hệ **Phân tích tài chính** (Các chỉ số phân tích, Doanh thu = biểu đồ bán hàng, Báo cáo phân tích = nhận xét tình hình tài chính, báo cáo quản trị tự
  thiết kế). `analysis/RatioScreen.tsx` (chuyển khỏi GeneralScreens): kỳ trước / kỳ này / +/− / tiêu chuẩn, tô đỏ ngoài tiêu chuẩn, hộp sửa tiêu chuẩn.
- Lưu ý: mẫu B01 hiện xếp toàn bộ TK 341 vào vay ngắn hạn [320] — nợ dài hạn [330] chỉ có 347 / 356; tách vay dài hạn theo kỳ hạn là việc riêng của B01.
- Kiểm thử: `dotnet test` 744/744; `npx tsc --noEmit`; t179 (mới; bước `ui`) — đạt; `ui/erp-179-shot.js` — đạt, đã xem ảnh; t026 sửa kỳ vọng 22 chỉ số — đạt.

## 2026-12-11 — Claude — Giá thành: định mức / kế hoạch theo sản phẩm (134)
- 134: `standard_costs` (sản phẩm, áp dụng từ ngày, NVL / nhân công / máy thi công / sản xuất chung cho 1 SP, 2 số lẻ; duy nhất theo sản phẩm + ngày).
  `Domain/StandardCosts.cs`: `Effective` (bản có ngày áp dụng lớn nhất ≤ ngày), `Variance` (thực tế − SL × định mức, %).
- `StandardCostEndpoints`: CRUD `/standard-costs` (chỉ thành phẩm / hàng hoá; danh sách kèm `is_current`), `GET /reports/cost-variance?year&month` (từ kết quả
  các tháng đã tính giá thành, định mức còn hiệu lực cuối tháng).
- `PeriodEndService.PlanCosting`: sản phẩm để trống giá định mức → lấy theo danh mục còn hiệu lực cuối tháng (nhập tay vẫn ghi đè); chi tiết kết quả lưu giá đã dùng.
- Web: **Giá thành › Danh mục › Giá thành định mức / kế hoạch**, **Báo cáo › So sánh giá thành thực tế với định mức**; màn Tính giá thành (chia theo định mức)
  hiện giá lấy từ danh mục trong ô trống. Ô số danh mục nhận `decimals`.
- Kiểm thử: `dotnet test` 742/742 (`StandardCostsTests`); `npx tsc --noEmit`; t178 (mới; bước `ui`) — đạt; `ui/erp-178-shot.js` — đạt, đã xem ảnh; hồi quy t175,
  t176, t149, t150, t032, t011 costing + steps.

## 2026-12-11 — Claude — Hoá đơn điện tử: thiết lập email gửi hoá đơn (133)
- 133: ràng buộc `mail_templates.kind` thêm `einvoice` và **sửa thiếu `invoice-request`** (thư đề nghị NCC gửi hoá đơn 117 — lưu mẫu trước đây lỗi ràng buộc);
  `einvoice_settings.email_cc`, `auto_email`.
- `MailTemplates`: loại `einvoice` (trường khách hàng, mẫu số, ký hiệu, số, ngày, tổng, loại tiền, mã tra cứu, mã CQT, loại hoá đơn, hoá đơn liên quan, chứng từ,
  thông tin đơn vị, chữ ký), mẫu mặc định giống thư cũ; một mức duy nhất. `Domain/EInvoiceMail.cs` (CC: tách, kiểm tra, tối đa 5). `Mailer.SendAsync` nhận `cc`.
- `EInvoiceService.EmailAsync` dựng thư theo mẫu của đơn vị (`RenderMailAsync`), CC theo thiết lập; `IssueAsync` tự gửi khi bật `auto_email` — lỗi gửi không
  làm hỏng phát hành (trả `email_error`, ghi sự kiện email lỗi). Xem thử mẫu `einvoice` dùng hoá đơn gần nhất đã cấp số của khách.
- Web: Cấu hình hoá đơn điện tử thêm mục **Email gửi hoá đơn cho người mua** (CC, tự gửi, nút soạn mẫu); `MailTemplateDialog` có loại "Gửi hoá đơn điện tử"
  (không có mức); hộp Phát hành báo đã gửi / lỗi gửi email.
- Kiểm thử: `dotnet test` 740/740; `npx tsc --noEmit`; t177 thêm bước 7 (SMTP_SINK=1 + smtp_sink.py C:/temp/smtp177 2525) — đạt; `ui/erp-177-shot.js` bước 6 —
  đạt, đã xem ảnh; hồi quy t158 (SMTP), t170, t048, t102 (sửa kỳ vọng số loại thư — đã lệch từ 117).

## 2026-12-11 — Claude — Hoá đơn điện tử: hoá đơn cần xử lý (không hợp lệ) + lịch sử truyền nhận
- `Domain/EInvoiceProblems.cs` `Classify`: lỗi phát hành / CQT không cấp mã (high), đã gửi ≥ 24 giờ chưa có kết quả, hoá đơn ký hiệu C chưa có mã CQT (warn),
  hoá đơn ký hiệu C đã huỷ chưa có thông báo 04/SS (không tính thông báo bị từ chối), bản nháp ≥ 3 ngày (info).
- `EInvoiceMonitorEndpoints`: `GET /einvoices/problems`, `POST /einvoices/refresh-pending` (hỏi nhà cung cấp mọi hoá đơn đang chờ / chưa có mã),
  `GET /einvoices/events` (lịch sử truyền nhận cả đơn vị, lọc ngày / thao tác, tối đa 5000 dòng). Việc cần làm `einvoice` dùng cùng phân loại, dẫn sang màn mới.
- Sửa `RefreshAsync`: nhà cung cấp trả cùng trạng thái nhưng có số / mã CQT thì vẫn cập nhật (trước chỉ khi đổi trạng thái — mất mã CQT); ghi sự kiện cả lần
  hỏi không đổi.
- Web: **Hoá đơn điện tử cần xử lý (không hợp lệ)** và **Lịch sử truyền nhận hoá đơn điện tử** (`EInvoiceMonitorScreen`, hai thẻ).
- Kiểm thử: `dotnet test` 739/739; `npx tsc --noEmit`; t177 thêm bước 6 — đạt; `ui/erp-177-shot.js` thêm bước 5 — đạt, đã xem ảnh; hồi quy t170.

## 2026-12-11 — Claude — Hoá đơn điện tử: thông báo hoá đơn có sai sót 04/SS-HĐĐT (132)
- 132: `einvoice_error_notices` (loại 1 tự phát hiện / 2 theo thông báo CQT — số, ngày; ngày lập, địa danh; nháp → đã gửi → tiếp nhận / không tiếp nhận) +
  `einvoice_error_notice_lines` (hoá đơn đã cấp số, tính chất huỷ / điều chỉnh / thay thế / giải trình, lý do). `Domain/EInvoiceErrorNotice.cs`: `Validate`, `BuildXml`
  (TBao / DLTBao / DSHDon / HDon — đối chiếu tài liệu kỹ thuật trước khi nộp thật).
- `EInvoiceErrorNoticeEndpoints` `/einvoice/error-notices`: danh sách (lọc ngày), chi tiết kèm `errors`, `/candidates` (hoá đơn đã cấp số + thông báo đã có), CRUD
  (nháp), `/xml`, `/submit` (kiểm tra đầy đủ), `/accept`, `/reject`, `/reopen`. Danh sách hoá đơn điện tử thêm `error_notice` (trạng thái · tính chất gần nhất).
- Web: **Bán hàng › Hoá đơn điện tử › Thông báo hoá đơn có sai sót (04/SS-HĐĐT)** (danh sách, dòng hoá đơn, hộp lập: chọn hoá đơn theo ngày, tính chất, lý do);
  màn Hoá đơn điện tử: cột "Thông báo sai sót", menu dòng "Lập thông báo sai sót (04/SS)…". `StepDialog` dùng chung với màn tờ khai 01/ĐKTĐ.
- Kiểm thử: `dotnet test` 738/738; `npx tsc --noEmit`; t177 thêm bước 5 — đạt; `ui/erp-177-shot.js` thêm bước 4 — đạt, đã xem ảnh.

## 2026-12-11 — Claude — Hoá đơn điện tử: tờ khai đăng ký / thay đổi thông tin sử dụng 01/ĐKTĐ-HĐĐT (131)
- 131: `einvoice_registrations` (đăng ký mới / thay đổi; hình thức có mã / không mã / máy tính tiền; hoá đơn không mã: gửi trực tiếp / qua nhà cung cấp, đầy đủ /
  bảng tổng hợp; loại hoá đơn `text[]`; liên hệ, địa danh, người ký; chứng thư số jsonb; nháp → đã gửi (ngày, mã giao dịch) → chấp nhận (số thông báo) /
  không chấp nhận (lý do)). `Domain/EInvoiceRegistration.cs`: `Validate` (gom lỗi), `SeriesWarnings` (ký hiệu C/K, mẫu 1/2 chưa đăng ký), `BuildXml`
  (TKhai / DLTKhai / TTChung / NDTKhai — phải đối chiếu tài liệu kỹ thuật trước khi nộp thật).
- `EInvoiceRegistrationEndpoints` `/einvoice/registrations`: danh sách / chi tiết (kèm `errors` khi nháp), `/defaults` (điền sẵn từ đơn vị, ký hiệu đang dùng,
  tờ khai đã chấp nhận), `/status`, CRUD (sửa / xoá chỉ nháp), `/{id}/xml`, `/submit` (kiểm tra đầy đủ; đăng ký mới chỉ khi chưa có tờ khai được chấp nhận,
  thay đổi phải có), `/accept`, `/reject`, `/reopen`.
- Web: **Bán hàng › Hoá đơn điện tử › Đăng ký sử dụng hoá đơn điện tử (01/ĐKTĐ-HĐĐT)** — danh sách, dải tình trạng + cảnh báo, hộp lập / sửa (hình thức, loại
  hoá đơn, chứng thư số), ghi nhận gửi / kết quả, tải XML.
- Kiểm thử: `dotnet test` 736/736; `npx tsc --noEmit`; t177 thêm bước 4 — đạt; `ui/erp-177-shot.js` thêm bước 3 — đạt, đã xem ảnh.

## 2026-12-11 — Claude — Hoá đơn điện tử: danh mục mẫu số / ký hiệu (130)
- Đối chiếu menu Quản lý hoá đơn của phần mềm tham khảo: đã có phát hành / huỷ / thay thế / điều chỉnh / gửi email / gộp; thiếu nhiều ký hiệu, đăng ký sử dụng
  (01/ĐKTĐ-HĐĐT), thông báo sai sót (04/SS-HĐĐT), màn hoá đơn không hợp lệ + lịch sử truyền nhận, mẫu email; ký số / nối nhà cung cấp thật cần bên ngoài.
- 130: `einvoice_series` (mẫu số 1/2, ký hiệu, tên, mặc định — chỉ mục duy nhất, đang dùng); chép ký hiệu cấu hình (mặc định) và ký hiệu đã dùng trên hoá đơn.
  `EInvoiceSeriesEndpoints` `/einvoice/series` (CRUD; đã cấp số: không đổi ký hiệu, không xoá; mặc định phải đang dùng, không bỏ mặc định trực tiếp; danh sách kèm
  số đã cấp / số cuối / ngày cuối / bản nháp; `?active=true`). `EInvoiceRules.SeriesError`, `SeriesYear`.
- `EInvoiceService`: cấu hình lấy mẫu số / ký hiệu từ ký hiệu mặc định; `PrepareInput.SeriesId`, `IssueInput.SeriesId` — bản nháp giữ ký hiệu đã chọn, phát hành
  cấp số theo ký hiệu của bản nháp. Lưu cấu hình → ký hiệu thành mặc định; đổi mặc định ở danh mục → cấu hình theo.
- Web: **Bán hàng › Hoá đơn điện tử › Mẫu số, ký hiệu hoá đơn** (danh mục); hộp Phát hành có ô chọn ký hiệu (cảnh báo ký hiệu khác năm ngày lập); màn cấu hình
  dẫn sang danh mục.
- Kiểm thử: `dotnet test` 733/733 (`EInvoiceManagementTests`); `npx tsc --noEmit`; t177 (mới; bước `ui`) — đạt; `ui/erp-177-shot.js` — đạt, đã xem ảnh; hồi quy t170,
  t164 (t015 cần SMTP giả — không chạy).

## 2026-12-11 — Claude — Giá thành theo đơn hàng (129) + gợi ý phương pháp tính giá thành
- 129: `orders.job_id` (đơn đặt hàng bán là đối tượng tập hợp chi phí; mỗi vụ việc thuộc tối đa một đơn — chỉ mục duy nhất). `Domain/OrderCosting.cs`:
  `OrderCosting` (mã / tên vụ việc từ đơn, `Summarize` chi phí đã tập hợp = dở dang + giá thành đã ra khỏi 154 — chuyển 62x → 154 cùng đối tượng tự triệt tiêu,
  chi phí chung phân bổ được tính; doanh thu 511 / 521, giá vốn 632, lãi gộp) và `CostingAdvisor.Suggest` (giản đơn / theo đối tượng / phân bước, hệ số / định mức,
  dở dang theo NVL khi NVL ≥ 70%, căn cứ phân bổ chi phí chung; cảnh báo đổi phương pháp so với kỳ trước; tháng không có số liệu → giữ phương pháp kỳ trước).
- `OrderCostingEndpoints`: `POST /orders/{id}/job` (job_id trống = tạo vụ việc từ đơn: mã = số đơn, khách, giá trị trước thuế quy VND, ngày đặt / giao),
  `DELETE /orders/{id}/job`, `GET /reports/order-costing` (luỹ kế đến ngày, lọc trạng thái / đơn), `GET /costing/suggest?year&month` (số liệu tháng: chi phí
  621–627 theo vụ việc / chung, vụ việc gắn đơn / hợp đồng, thành phẩm hoàn thành từ lệnh sản xuất, bán thành phẩm, lần tính trước).
- `TradeService`: chứng từ lập theo đơn bán có vụ việc → dòng chưa ghi vụ việc nhận vụ việc của đơn (doanh thu, giá vốn theo đơn). Danh sách / chi tiết đơn trả
  `job_code`, `job_name`.
- Web: **Đơn đặt hàng** — nút / menu dòng "Đối tượng THCP" (`OrderJobDialog`: tạo vụ việc từ đơn, gắn / đổi / bỏ gắn, tóm tắt chi phí – lãi gộp), "Lập lệnh sản
  xuất" (điền sẵn vụ việc, thành phẩm còn phải giao — `ProductionOrderScreen` nhận drill `prefill`), cột Đối tượng THCP; **Giá thành › Báo cáo › Chi phí, giá
  thành theo đơn hàng** (`OrderCostingScreen`); **Tính giá thành**: dải gợi ý phương pháp (lý do, cảnh báo, "Áp dụng gợi ý"). Không thêm vào menu Bán hàng vì đã có
  "Lãi lỗ theo đơn đặt hàng" (doanh thu – giá vốn theo hoá đơn).
- Kiểm thử: `dotnet test` 726/726 (`OrderCostingTests`); `npx tsc --noEmit`; t176 (mới; bước `ui`) — đạt; `ui/erp-176-shot.js` — đạt, đã xem ảnh; hồi quy t175,
  t149, t150, t099, t032, t036, t016, t118, t100, t011 costing + steps.

## 2026-12-11 — Claude — Giá thành: chi phí dở dang đầu kỳ theo đối tượng và khoản mục (128)
- Đối chiếu menu Giá thành của phần mềm tham khảo: đã có giản đơn, hệ số / tỷ lệ (định mức), phân bước, theo vụ việc (công trình; hợp đồng gắn vụ việc),
  kết chuyển giá vốn công trình 154 → 632, khoản mục chi phí, NVL theo định mức, lệnh sản xuất. Thiếu bước "khai báo chi phí dở dang đầu kỳ" theo đối tượng:
  số dư đầu kỳ 154 không có vụ việc nên tính theo vụ việc / phân bước bỏ sót dở dang đầu kỳ của đối tượng, lần tính đầu dồn hết vào 621.
- 128: `wip_openings` (đối tượng — vụ việc hoặc trống, TK 154x, NVL / nhân công / máy thi công / sản xuất chung). `WipOpeningEndpoints` `/wip-openings` (CRUD; khoá
  khi đã có lần tính giá thành; `/check` đối chiếu tổng theo TK với số dư đầu kỳ 154x — cũng ở `/import/opening-check` `wip`).
- `PeriodEndService.CostEntries`: có khai báo thì dùng thay số dư đầu kỳ TK 154 (theo vụ việc); `PlanCosting.PrevOf`: chưa có lần tính trước cho đối tượng →
  chia đầu kỳ theo khoản mục đã khai. Dự án: tiến độ (`wip`) và kết chuyển giá vốn (`wip154`) cộng phần dở dang đầu kỳ của dự án.
- Web: **Giá thành › Danh mục › Chi phí dở dang đầu kỳ** (dải đối chiếu với số dư 154); màn Nhập dữ liệu từ Excel có bảng đối chiếu dở dang theo đối tượng.
- Kiểm thử: `dotnet test` 715/715; `npx tsc -b`; t175 (mới; bước `ui`) — đạt; `ui/erp-175-shot.js` — đạt, đã xem ảnh; hồi quy t149, t150, t032, t036, t011 costing +
  steps, t016.

## 2026-12-11 — Claude — Danh sách NCC có rủi ro về thuế (127)
- 127: `risky_taxpayers` (MST, tên, loại: rủi ro cao / bỏ địa chỉ KD / ngừng hoạt động / ngừng sử dụng hoá đơn / khác, ngày thông báo, nguồn, còn trong danh sách,
  ngày gỡ); hàm SQL `erp_tax_match` (MST 10 số khớp cả đơn vị phụ thuộc 10 số-3 số). `Domain/RiskyTaxpayers.cs` (chuẩn hoá MST, loại, so khớp, sau ngày thông báo).
- `RiskyTaxpayerEndpoints`: CRUD `/risky-taxpayers` (danh sách kèm đối tượng trùng MST, số HĐ mua từ ngày thông báo), `GET /risky-taxpayers/check?partnerId|taxCode`,
  `GET /reports/risky-purchases` (bảng kê thuế GTGT đầu vào lọc theo danh sách, trước / từ ngày thông báo, thuế GTGT có rủi ro). Nhập Excel loại `risky-taxpayers`
  (ghép MST, thay toàn bộ). Việc cần làm `risky-purchases` (HĐ mua 6 tháng gần đây). Hộp hoá đơn đầu vào: trường `risk`.
- Web: **Thuế › Danh sách NCC có rủi ro** (danh mục, nút nhập Excel / báo cáo), **Nhập danh sách NCC có rủi ro từ Excel**, **Hoá đơn mua vào của NCC có rủi ro**;
  dải cảnh báo `RiskNotice` trên hoá đơn mua hàng, chi phí mua, đơn mua hàng; cột "Rủi ro thuế" ở hộp hoá đơn đầu vào.
- Kiểm thử: `dotnet test` 715/715 (`RiskyTaxpayersTests`); `npx tsc -b`; t174 (mới; bước `ui`) — đạt; `ui/erp-174-shot.js` — đạt, đã xem ảnh; hồi quy t161, t020, t160,
  t009, t061, t063.

## 2026-12-11 — Claude — Khai thuế: lưu tờ khai, bổ sung lần n, thông tin cơ quan thuế (126)
- Đối chiếu menu Thuế của phần mềm tham khảo: đã có khấu trừ thuế GTGT, nộp thuế, ước tính TNDN tạm nộp, bảng kê / tờ khai; thiếu danh sách tờ khai đã lập theo kỳ
  (lần đầu / bổ sung, trạng thái nộp, mã giao dịch) và thiết lập cơ quan thuế / đại lý thuế. Giấy nộp tiền điện tử, đối chiếu với cơ quan thuế cần kết nối ngoài.
- 126: `tax_filings` (mẫu 01/GTGT, 05/KK-TNCN; kỳ tháng / quý; version 0 = lần đầu, n = bổ sung; values jsonb chụp số liệu; draft / filed, ngày nộp, mã giao dịch);
  `companies.tax_office_code/name, tax_agent_tax_code/name/contract, tax_signer`.
- `TaxFilingEndpoints` `/tax-filings`: danh sách năm, chi tiết (chênh lệch với lần trước `diff`, chênh lệch với sổ hiện tại `live_diff`), lập (lần đầu, hoặc bổ sung khi
  lần sau cùng đã nộp; một loại kỳ mỗi năm mỗi mẫu), cập nhật số liệu (nháp), đánh dấu đã nộp (ngày sau cuối kỳ, không sau hôm nay), huỷ đã nộp (lần sau cùng),
  xoá (nháp), XML (01/GTGT: loaiTKhai C/B, soLan, maCQTNoiNop, DLyThue, người ký), `GET/PUT /settings`. `Domain/TaxFilings.cs` (`TaxFilingRules`).
- Tờ khai 01/GTGT (cả màn tờ khai tức thời): [22] = [43] của tờ khai kỳ ngay trước đã nộp (lần sau cùng đã nộp); chưa có thì dư Nợ 133 như cũ — nguồn ghi ở
  `carry_source`. 05/KK-TNCN lấy từ lương chi tiết nhân viên (`PayrollEmployees.Declare`).
- Web: **Thuế › Khai thuế** (danh sách, lập, xem chỉ tiêu, bảng chênh lệch, báo sổ đổi, cập nhật, đánh dấu / huỷ nộp, lập bổ sung, tải XML, thông tin cơ quan
  thuế / đại lý thuế / người ký); màn tờ khai GTGT ghi nguồn [22] và liên kết sang Khai thuế.
- Kiểm thử: `dotnet test` 699/699 (`TaxFilingRulesTests`, `VatReturnXmlTests` thêm bổ sung); `npx tsc -b`; t173 (mới; bước `ui`) — đạt; `ui/erp-173-shot.js` — đạt,
  đã xem ảnh; hồi quy t043, t075, t146, t154, t155, t158, t007 vat.

## 2026-12-11 — Claude — Tiền lương: chi tiết theo nhân viên, khấu trừ thuế TNCN (125)
- Đối chiếu menu Tiền lương của phần mềm tham khảo: chấm công, tổng hợp chấm công, tính lương, biểu thuế / quy định lương làm ở HRM (giữ nguyên, ERP không làm
  lại); hạch toán chi phí, trả lương, nộp bảo hiểm đã có. Thiếu: báo cáo theo nhân viên và khấu trừ thuế TNCN — ERP chỉ nhận bảng theo bộ phận.
- 125: `payroll_employee_lines` (chi tiết nhân viên của bảng lương: MST, CCCD, loại HĐ / cư trú, ngày công, lương cơ bản, tổng thu nhập, thu nhập chịu thuế,
  BH NLĐ, đoàn phí, người phụ thuộc, giảm trừ gia cảnh, thu nhập tính thuế, thuế, khấu trừ khác, thực lĩnh, phần DN đóng).
- `PayrollBatchInput.Employees` (tuỳ chọn, cả API HRM `/integrations/payroll`): `PayrollEmployees.Normalize` (mã không trùng, số không âm / không lẻ, TNCT trống =
  tổng thu nhập, TNTT trống = TNCT − BH − giảm trừ, thực lĩnh khớp), `ByDepartment` cộng thành bảng bộ phận để hạch toán, `Compare` nếu gửi kèm bảng bộ phận.
  `/payroll/parse` nhận tệp theo nhân viên (có cột Mã nhân viên) → `{ lines, employees }`; `GET /payroll/template-employees`.
- `PayrollEmployeeEndpoints`: `GET /payroll/employees` (bảng thanh toán tiền lương tháng), `/payroll/employee-summary` (cả năm, từng tháng), `/payroll/pit`
  (kỳ tháng / quý / năm: `PayrollEmployees.Declare` — số người, người bị khấu trừ cư trú / không cư trú, TNCT theo loại, TNCT người bị khấu trừ, thuế; danh sách
  theo nhân viên), `/payroll/pit-certificate` (PDF chứng từ khấu trừ thuế TNCN, `VoucherPrint.PitCertificate`). Tháng chỉ có bảng bộ phận → `months_without_detail`.
- Web: Hạch toán tiền lương nhận tệp theo nhân viên (bảng bộ phận khoá, cột "Chi tiết NV", hai tệp mẫu); màn mới **Khấu trừ thuế TNCN**, **Bảng thanh toán tiền
  lương**, **Tổng hợp lương nhân viên**. README: trường `employees` của API.
- Kiểm thử: `dotnet test` 695/695 (`PayrollEmployeesTests` mới); `npx tsc -b`; t172 (mới; bước `ui`) — đạt; `ui/erp-172-shot.js` — đạt, đã xem ảnh và PDF; hồi quy
  t035, t051 (t017 cần HRM chạy cổng 5197 — không chạy).

## 2026-12-11 — Claude — TSCĐ: khai báo đầu kỳ từ Excel, chuyển TSCĐ thuê tài chính thành sở hữu (124)
- Đối chiếu menu Tài sản cố định của phần mềm tham khảo: đã có ghi tăng, tính khấu hao, đánh giá lại, điều chuyển, ghi giảm, kiểm kê, sổ tài sản (S21, thẻ S23); thiếu
  chuyển TS thuê tài chính thành sở hữu và khai báo TSCĐ đầu kỳ (chỉ nhập tay từng tài sản).
- Khai báo đầu kỳ (commit riêng): loại nhập Excel `assets` "TSCĐ, CCDC đầu kỳ" (`ImportEndpoints.Assets`): ghép loại + mã, mặc định TK theo loại (TSCĐ 2112 / 2141 / 6424,
  tính theo ngày; CCDC 242 / 6423), dùng `PeriodEndEndpoints.ValidateAsset`; tài sản đã phát sinh nghiệp vụ không cập nhật; TSCĐ số lượng 1. `ImportRules.AssetKind`.
  `/import/opening-check` thêm `assets`: tài sản bắt đầu trước ngày dùng phần mềm — TK nguyên giá = nguyên giá, TK hao mòn = −hao mòn đầu kỳ (CCDC 242 = giá trị −
  đã phân bổ) so với số dư đầu kỳ. Web: **Tài sản › Khai báo TSCĐ, CCDC đầu kỳ** (`ImportScreen initial="assets"`), khung đối chiếu thêm bảng tài sản.
- 124: `asset_conversions`; `asset_revaluations.conversion_id`. `AssetService.ConvertLeaseAsync` + `POST /assets/{id}/convert-lease {date, asset_account (211x),
  dep_account (2141x), extra_cost, credit_account, partner_id, remaining_months}`: TSCĐ TK 212x; chứng từ TS Nợ 211x / Có 212x nguyên giá, Nợ 2142x / Có 2141x hao mòn
  trên sổ đến hết tháng trước, giá mua lại Nợ 211x / Có TK đối ứng (thêm dòng đánh giá lại `conversion_id`: nguyên giá tăng, số tháng còn lại theo lịch hoặc nhập);
  yêu cầu khấu hao đủ tháng trước, chưa khấu hao từ tháng chuyển. `DepreciationAmounts`: tháng trước tháng chuyển vẫn ghi Có TK hao mòn cũ (`AssetService.Conversions`).
  `DELETE /assets/{id}/convert-lease`: xoá chứng từ, trả TK, nguyên giá. Chặn huỷ đánh giá lại của giá mua lại, đổi TK nguyên giá / hao mòn ở danh mục sau khi chuyển.
- Web màn TSCĐ: nút **Chuyển sở hữu** (TSCĐ 212x) / **Đã chuyển sở hữu** (xem chứng từ, huỷ).
- Kiểm thử: `dotnet test` 685/685 (`ImportRulesTests` thêm loại tài sản); `npx tsc -b`; t171 (mới; bước `ui`) — đạt; `ui/erp-171-shot.js` — đạt, đã xem ảnh; hồi quy
  t169, t168, t142, t148, t033, t016, t020, t007 asset + cleanup, t011 asset + clean.

## 2026-12-11 — Claude — Hoá đơn điện tử gộp nhiều chứng từ bán (123)
- 123: `einvoice_vouchers(einvoice_id, voucher_id)` — các chứng từ gộp thêm; `einvoices.voucher_id` vẫn là chứng từ chính (sớm nhất).
- `EInvoiceService.PrepareCombinedAsync` + `POST /einvoices/prepare-combined {voucher_ids}`: ≥ 2 HD đã ghi sổ, cùng khách hàng, loại tiền, tỷ giá, chưa có hoá đơn (nháp /
  đã phát hành / xuất ngoài). `LoadDoc(extra)`: dòng nối tiếp theo thứ tự chứng từ, đánh số lại, ghi chú "Theo chứng từ A, B". Phát hành / huỷ ghi / xoá số hoá đơn trên
  mọi chứng từ; thay thế chép chứng từ gộp sang bản thay thế; `Current`, khoá sửa / xoá (`EnsureVoucherEditable`), tìm hoá đơn gốc khi điều chỉnh từ TL đều tính chứng
  từ gộp; lập lại từ chứng từ gộp = lập lại cả hoá đơn; xoá chứng từ bỏ cả bản nháp gộp. Danh sách `/einvoices`: `combined_nos`, `invoice_total`.
- Web Hoá đơn điện tử: nút **Lập HĐ gộp** (chọn khách có ≥ 2 HD chưa xuất trong kỳ, tích chứng từ, tổng) → mở hộp Phát hành; cột "Hoá đơn gộp"; hộp phát hành ghi các
  chứng từ gộp và tổng cả hoá đơn.
- Kiểm thử: `dotnet test` 685/685; `npx tsc -b`; t170 (mới; bước `ui`) — đạt; `ui/erp-170-shot.js` — đạt, đã xem ảnh; hồi quy t164, t010 run + einv + clean.

## 2026-12-11 — Claude — CCDC theo số lượng (122)
- 122: `fixed_assets.quantity` (mặc định 1), `unit`, `split_from_id`, `split_date`; `asset_revaluations.split_asset_id` (bỏ unique (asset_id, month) — nhiều lần tách
  cùng tháng xếp theo id); `asset_count_lines.book_quantity`, `actual_quantity`.
- Điều chuyển / ghi giảm CCDC một phần số lượng = **tách** phần đó thành CCDC mới (`AssetService.SplitAsync`; mã mặc định `<mã gốc>-n`, cùng chứng từ ghi tăng, liên kết):
  tháng bắt đầu phân bổ (chưa phân bổ) chia thẳng giá trị / đã phân bổ trước, cùng ngày bắt đầu, số tháng; sau đó (phải phân bổ đủ các tháng trước, chưa phân bổ từ tháng
  tách) CCDC gốc và CCDC tách mỗi bên một dòng `asset_revaluations` (split_asset_id) từ tháng tách: giá trị, số đã phân bổ chia theo tỷ lệ số lượng, cùng số kỳ còn lại
  (mô phỏng lịch phân bổ hiện tại). Không chứng từ (cùng TK 242); ghi giảm một phần lập GG cho CCDC tách. `POST /assets/{id}/transfer` thêm `quantity`, `new_code`, trả
  `split_id`; `POST /assets/{id}/disposal[/preview]` thêm `quantity` (xem trước tách thử rồi rollback).
- `DELETE /assets/{id}/split` (id = CCDC tách): gộp lại, xoá chứng từ ghi giảm nếu có; chặn khi CCDC tách đã phân bổ / điều chuyển / điều chỉnh / tách tiếp / kiểm kê / có
  tệp, CCDC gốc đã ghi giảm, đã phân bổ từ tháng tách hoặc có thay đổi sau lần tách. Chặn thêm: huỷ "đánh giá lại" là lần tách, xoá CCDC gốc / tách ở danh mục, huỷ ghi
  tăng dùng chung, sửa số lượng / giá trị / đã phân bổ trước ở danh mục.
- Báo cáo: S22 theo số lượng (trước ngày tách phần tách tính ở CCDC gốc; tách sang bộ phận khác = điều chuyển); tăng giảm CCDC: CCDC tách sau tháng bắt đầu không tính
  tăng mới, chênh lệch ở cột "Tách theo SL" bù trừ về 0; kiểm kê có SL sổ (gồm phần tách sau ngày kiểm kê) / SL thực tế / chênh lệch, danh sách có cột Thiếu SL.
- Web: danh mục CCDC có Số lượng, ĐVT, Tách từ; hộp Điều chuyển / Ghi giảm có ô số lượng (một phần → ghi chú tách, mã CCDC tách, lịch sử tách); nút **Huỷ tách**.
- Kiểm thử: `dotnet test` 685/685; `npx tsc -b`; t169 (mới; bước `ui` cho ảnh) — đạt; `ui/erp-169-shot.js` — đạt, đã xem ảnh; hồi quy t168, t142, t148, t033, t007
  asset + cleanup, t011 asset + clean, t026, t099, t118.

## 2026-12-11 — Claude — Điều chỉnh CCDC
- Đối chiếu phân hệ Công cụ dụng cụ (chức năng thông dụng): đã có ghi tăng, ghi giảm, điều chuyển, phân bổ, kiểm kê, sổ theo dõi tại nơi sử dụng, bảng phân bổ; thiếu
  điều chỉnh CCDC.
- `AssetService.AdjustToolAsync` + `POST /assets/{id}/adjust {date, remaining_months, reason}`: CCDC / chi phí trả trước đổi số kỳ phân bổ còn lại từ đầu tháng — lưu như
  một lần đánh giá lại với nguyên giá / luỹ kế giữ nguyên (giá trị chưa phân bổ chia đều số kỳ mới), không chứng từ; chặn TSCĐ, tháng ≤ tháng bắt đầu, tháng đã phân
  bổ, đã phân bổ hết. Huỷ: dùng `DELETE /assets/{id}/revalue` (lần gần nhất).
- Web màn CCDC: nút **Điều chỉnh** (hộp: giá trị, đã / chưa phân bổ, số kỳ còn lại, ước tính mỗi kỳ, các lần điều chỉnh, huỷ lần gần nhất).
- Kiểm thử: `npx tsc -b`; t168 (mới) — đạt; `ui/erp-168-shot.js` — đạt; hồi quy t142, t148, t033, t007, t011.

## 2026-12-11 — Claude — Khế ước cho vay: dự báo dòng tiền, đánh giá tỷ giá theo khế ước
- Dự báo dòng tiền: loại khoản mới `lend` (thu) — kỳ thu nợ gốc + lãi khế ước cho vay (`LoanScheduleEndpoints.DuesAsync(lend: true)`); `CashRow.LendIn`; web dòng "Thu nợ cho
  vay", ô "nợ vay, cho vay".
- Đánh giá tỷ giá cuối kỳ: số dư TK 1283 ngoại tệ tách theo khế ước (sổ cái đã ghi khế ước); `PeriodEndRules.FxByLoan` chia số dư đầu kỳ theo khế ước cho TK dư Nợ
  128x / 228x (trước chỉ đúng TK vay dư Có).
- Kiểm thử: `dotnet test` 685/685 (`CashForecastTests`, `LoanFxTests`); t167 thêm dự báo + khế ước cho vay USD đánh giá tỷ giá (thêm / xoá tỷ giá USD 01/10, 31/10/2026) —
  đạt; hồi quy t046, t050, t096, t111, t114, t008, t090, t107, t112, t079, t049, t151.

## 2026-12-11 — Claude — Khế ước cho vay (121)
- Đối chiếu menu Tiền gửi: đã có thu / chi ngân hàng, hạch toán từ sao kê, đối chiếu ngân hàng, dự báo dòng tiền, khế ước đi vay; thiếu khế ước cho vay.
- 121: `loan_contracts.direction` ('borrow' / 'lend'). `LoanScheduleEndpoints.Loan` có `Lend`, `PAcc` (341% / 128% / 228%), `IAcc` (635% / 515%), `AAcc` (335% / 1388%), dấu `S`
  — dư nợ, lịch, lãi, lãi đã trả / thu, lãi tháng đã ghi dùng chung cho hai chiều. `POST /loans/{id}/repay` với khế ước cho vay = thu nợ (PT / BC: Nợ tiền / Có gốc,
  Có 1388 phần đã trích, Có 515 phần còn lại). Trích lãi cuối kỳ (LV): cho vay Nợ 1388 (bên vay) / Có 515, trừ 515 đã ghi trong tháng.
- CRUD `/lendings` (cùng bảng, `ValidateContract` chung: cho vay TK 128x / 228x); `/loans` và báo cáo tiền vay chỉ lấy khế ước vay; dự báo dòng tiền chưa đưa khế ước cho vay.
- Sổ cái gắn khế ước thêm TK 128 / 228 / 515 / 1388; `VoucherRules.IsLoanAccount` mở rộng; kiểm khế ước đúng chiều với TK dòng; tổng hợp theo khế ước (GL) đổi dấu
  số dư đầu kỳ khế ước cho vay. `GET /reports/lendings`: dư nợ đầu / cuối, cho vay thêm, thu hồi gốc, gốc quá hạn, lãi ghi nhận / đã thu / dự thu còn lại, đáo hạn.
- Web: **Tiền › Danh mục › Khế ước cho vay**, **Báo cáo › Tổng hợp tình hình khế ước cho vay**, **Lịch thu nợ cho vay** (`LoanScheduleScreen lend`, hộp Thu nợ cho vay);
  phiếu thu / chi / phiếu kế toán: dòng 128x / 228x / 515 / 1388 chọn được khế ước cho vay (khi đơn vị có khế ước cho vay).
- Kiểm thử: `dotnet test` 683/683; `npx tsc -b`; t167 (mới) — đạt; `ui/erp-167-shot.js` — đạt, đã xem ảnh; hồi quy t045, t046, t047, t048, t049, t050, t079, t093, t099,
  t111, t114, t096, t025.

## 2026-12-11 — Claude — Tiền: bảng kê số dư tiền theo ngày, tính tỷ giá xuất quỹ trên menu
- Đối chiếu menu Tiền mặt của phần mềm tham khảo: đã có đề nghị chi, thu / chi, thanh toán tạm ứng (04-TT), kiểm kê quỹ, dự báo dòng tiền, sổ quỹ, nhật ký thu / chi.
- `GET /reports/cash-daily?from&to` (tối đa 1 năm): số dư cuối từng ngày (VND) của 111x / 112x theo TK ngân hàng của chứng từ (như Số dư tại quỹ và ngân hàng) /
  113x, tổng, thu / chi trong ngày, số dư đầu kỳ. Web **Tiền › Báo cáo › Bảng kê số dư tiền theo ngày** (cột động, "chỉ ngày có phát sinh").
- Web **Tiền › Nghiệp vụ › Tính tỷ giá xuất quỹ** (`FxOutRateScreen`): cách ghi tỷ giá của đơn vị; tỷ giá ghi sổ → cần tính lại từ ngày nào theo loại tiền, lần tính gần
  nhất, mở hộp tính lại (`FxBookRecalcDialog`); tỷ giá giao dịch → hướng dẫn đánh giá cuối kỳ / đổi tuỳ chọn.
- Kiểm thử: `npx tsc -b`; t166 (mới) — đạt; `ui/erp-166-shot.js` — đạt, đã xem ảnh; hồi quy t048, t090, t112.

## 2026-12-11 — Claude — Kho: biểu đồ kho, lệnh sản xuất trên menu Kho
- Đối chiếu menu Kho của phần mềm tham khảo: đã có nhập / xuất / chuyển kho, lắp ráp, kiểm kê, tính giá xuất, hàng hoá. "Sắp xếp thứ tự chứng từ nhập xuất" không cần:
  kiểm tồn âm theo số dư cuối ngày, giá nhập trước xuất trước lấy cả hàng nhập cùng ngày (`FifoBaseLayers` posting_date ≤ ngày) — thứ tự nhập liệu trong ngày không
  làm sai. "Cập nhật giá nhập kho thành phẩm": bước tính giá thành tự nhập kho theo giá thành. Đồng bộ tồn kho lên sàn TMĐT: cần kết nối ngoài.
- `GET /reports/inventory-dashboard?from&to` (`TradeDashboardEndpoints.InventoryAsync`): giá trị tồn tại cuối kỳ (tồn đầu kỳ + sổ kho), nhập / xuất trong kỳ và 12 tháng (bỏ
  chuyển kho), tồn theo kho, top 10 mặt hàng tồn, hàng chậm luân chuyển ≥ 90 ngày (như báo cáo Hàng chậm luân chuyển), số mặt hàng dưới tồn tối thiểu.
- Web **Tồn kho › Báo cáo › Biểu đồ kho** (`InventoryDashboard`, dùng lại Kpi / HBars của TradeDashboard; cột nhóm nhập — xuất có chú giải, tooltip, dạng bảng);
  **Tồn kho › Nghiệp vụ › Lệnh sản xuất** (lối tắt); sơ đồ quy trình kho cập nhật.
- Kiểm thử: `npx tsc -b`; t165 (mới) — đạt; `ui/erp-165-shot.js` — đạt, đã xem ảnh sáng / tối; hồi quy t160, t162, t153, t007.

## 2026-12-11 — Claude — Nhập hoá đơn bán từ tệp XML (120)
- 120: `vouchers.invoice_external` — hoá đơn bán đã xuất ngoài phần mềm.
- `SalesXmlEndpoints`: `POST /sales-xml/parse` (nhiều tệp; chỉ hoá đơn MST người bán = MST đơn vị — chưa khai MST thì 400; khách theo MST người mua; ghép dòng: nhớ lần
  trước (`purchase_xml_maps`, khoá "S:"+MST đơn vị) → mã hàng → tên hàng; trùng ký hiệu + số với hoá đơn bán), `POST /sales-xml/create` (khách theo MST, chưa có thì tạo
  mã = MST; không MST → khách lẻ bắt buộc; hàng hoá phải là mặt hàng có sẵn, dịch vụ tạo mới được; kho / 131 hoặc 1111; lập HD theo số / ngày hoá đơn, đánh dấu
  `invoice_external`, nhớ ghép, cảnh báo lệch tổng).
- Hoá đơn điện tử: chứng từ `invoice_external` chưa có bản phần mềm lập → trạng thái **external** "Xuất ngoài phần mềm" (ký hiệu / số / ngày theo chứng từ); lập XML /
  phát hành bị chặn (409); thao tác huỷ / thay thế / email chỉ cho hoá đơn phần mềm phát hành.
- Web **Bán hàng › Nhập hoá đơn bán từ tệp XML** (kho xuất, thu tiền, khách lẻ, ghi sổ ngay, thẻ từng hoá đơn, ghép mặt hàng / tạo dịch vụ, Lập tất cả).
- Kiểm thử: `dotnet test` 683/683; `npx tsc -b`; t164 (mới) — đạt; `ui/erp-164-shot.js` — đạt, đã xem ảnh; hồi quy t010, t056, t161, t009, t024 (t015 cần máy nhận
  thư `tests/live/smtp` cổng 2525 + `ERP_TEST_SMTP_PW` — môi trường; đã dọn phần nó để lại ở đơn vị 1).

## 2026-12-11 — Claude — Tính giá bán
- `SalePricingEndpoints`: `POST /sale-pricing/preview` (giá gốc: bình quân tồn kho gồm tồn đầu kỳ / giá nhập lần mua gần nhất gồm chi phí mua / giá mua khai báo —
  dịch vụ chỉ theo khai báo; cách tính `SalePricing.Price`: % lãi trên giá vốn, % lãi trên giá bán, cộng tiền; làm tròn lên bội số; lọc nhóm hàng, tìm; giá hiện tại
  theo mặt hàng hoặc theo bảng giá), `POST /sale-pricing/apply` (ghi `items.sale_price` hoặc thêm / sửa dòng bảng giá bán min_qty 0, giữ chiết khấu dòng có sẵn).
- Web **Bán hàng › Danh mục › Tính giá bán**: tham số trên một thanh, bảng xem trước (giá gốc, giá hiện tại, giá mới sửa được, chênh %, tỷ suất lãi), chọn sẵn mặt
  hàng có giá đổi, Cập nhật giá (n).
- Kiểm thử: `dotnet test` 683/683 (`SalePricingTests`); `npx tsc -b`; t163 (mới) — đạt; `ui/erp-163-shot.js` — đạt, đã xem ảnh; hồi quy t009, t126.

## 2026-12-11 — Claude — Bán hàng: menu, biểu đồ bán hàng, lãi lỗ theo đơn đặt hàng
- Đối chiếu menu Bán hàng của phần mềm tham khảo (ảnh người dùng gửi): đã có gần hết; thêm **Giảm giá hàng bán** (`TradeScreen type="TL" allowance`), **Thu nợ khách
  hàng** (màn thu tiền theo hoá đơn) trên menu Bán hàng, sơ đồ quy trình bán hàng thêm bước trả lại / giảm giá.
- `TradeDashboardEndpoints` (thay `PurchaseDashboardEndpoints`): `/reports/purchase-dashboard` + `/reports/sales-dashboard` dùng chung; bán: doanh thu thuần (HD − TL,
  giảm giá trừ doanh thu không giá vốn / số lượng), giá vốn, lãi gộp, khách hàng / mặt hàng, phải thu 131 theo tuổi nợ. Trả về tên chung (`partners`, `balance`…).
  Web `TradeDashboard` (side sale / purchase): **Bán hàng › Báo cáo › Biểu đồ bán hàng** (KPI doanh thu, lãi gộp + tỷ suất, phải thu, quá hạn; tooltip / bảng có lãi gộp).
- `/trade-vouchers/lines` thêm đơn đặt hàng của dòng (dòng đơn → đơn của chứng từ; hàng trả lại theo dòng hoá đơn gốc); sổ chi tiết bán hàng thêm cách xem **Lãi lỗ
  theo đơn đặt hàng**, mục báo cáo riêng `sales/order-profit`.
- Sửa: dòng chứng từ chỉ giảm giá hàng bán lưu giá vốn bằng số giảm → sổ chi tiết bán hàng, báo cáo quản trị, trợ lý, lãi nội bộ hợp nhất tính lãi gộp sai; nay giá vốn 0.
- Kiểm thử: `dotnet test` 676/676; `npx tsc -b`; t162 (mới) — đạt; `ui/erp-162-shot.js` — đạt, đã xem ảnh; t160 sửa theo tên trường mới; hồi quy t154, t126, t140, t141,
  t009, t024, t147, t118, t061, t038, t039, t080.

## 2026-12-11 — Claude — Hộp hoá đơn đầu vào, nhận hoá đơn từ XML (119)
- 119: bảng `input_invoices` (MST người bán + ký hiệu + số duy nhất; tiền hàng / thuế / tổng VND, nhóm thuế suất, XML gốc, nguồn upload / xml-import, bỏ qua, ghi chú).
- `InputInvoiceEndpoints`: `POST /input-invoices/upload` (nhiều tệp .xml, trùng bỏ qua, lỗi từng tệp; ghi chú MST người mua khác đơn vị / không mã CQT), `GET`
  (đối chiếu với hoá đơn mua / chi phí mua — bỏ hoá đơn mua đã nhận hoá đơn —, lần nhận hoá đơn, dòng thuế ghi tay; trạng thái `InputInvoices.Status`: booked /
  diff (lệch > 10 đ) / dup / pending (người bán có hàng chờ hoá đơn) / missing / ignored), `GET /missing` (chứng từ mua có số hoá đơn mà hộp chưa có),
  `POST /{id}/ignore`, `DELETE`, `GET /{id}/xml`, `GET /{id}/receipt` (gợi ý nhận hoá đơn: hoá đơn mua chờ có tổng tiền hàng khớp — `PickPurchases`, một hoá đơn
  mua thì nhóm thuế theo XML). Nhập hoá đơn mua từ XML tự lưu hoá đơn vào hộp.
- Web **Mua hàng › Hoá đơn đầu vào**: tải / kéo thả tệp XML, lọc theo trạng thái, Lập hoá đơn mua (mở màn nhập XML đọc sẵn tệp — `takeDrill`), Nhận hoá đơn (mở màn
  Nhận hoá đơn với hộp thoại điền sẵn số / ngày / thuế, chọn sẵn hoá đơn mua khớp), Bỏ qua / Khôi phục, Xoá; tab Chứng từ chưa có hoá đơn.
- Kiểm thử: `dotnet test` 676/676 (`InputInvoiceTests`); `npx tsc -b`; t161 (mới) — đạt; `ui/erp-161-shot.js` (sau `t161.py ui`) — đạt, đã xem ảnh; hồi quy t056,
  t089, t105, t110, t113, t158, t155, t143, t025, t159 (t120 cần API chạy kèm OCR — môi trường).

## 2026-12-11 — Claude — Thuế lần nhận hoá đơn gộp vào công nợ hoá đơn mua gốc (118)
- 118: `voucher_lines.debt_voucher_id` — dòng cộng công nợ vào chứng từ khác. Lần nhận hoá đơn gán dòng thuế NH (Có 331) với hoá đơn mua của dòng; ghép dữ liệu
  cũ theo diễn giải; dòng đối trừ đang trỏ NH (lần nhận một hoá đơn mua) chuyển về hoá đơn mua.
- Tuổi nợ (`DebtEndpoints.AgingAsync` — kéo theo sổ theo dõi thanh toán, đề xuất thanh toán, thư nhắc, việc cần làm) và màn đối trừ (`WorkspaceAsync`) gom theo
  `coalesce(debt_voucher_id, voucher_id)`: hoá đơn mua gồm cả thuế nhận sau, không còn dòng NH riêng. Biên bản đối chiếu công nợ vẫn liệt kê NH theo ngày (đúng sổ).
- Kiểm thử: `dotnet test` 673/673; t158 thêm kiểm tuổi nợ / đối trừ — đạt; hồi quy t024, t159, t020, t122, t147, t104, t146, t025, t160, t022 (kèm máy nhận thư).

## 2026-12-11 — Claude — Nhắc hàng về chưa có hoá đơn
- Việc cần làm `invoice-pending`: hoá đơn mua chưa nhận hoá đơn quá 30 ngày (`InvoiceReceiptEndpoints.RemindDays`; mức cao khi quá 60 ngày), tiền hàng gồm chi phí
  của chính người bán (khớp thư và biểu đồ mua hàng).
- Mẫu thư loại mới **invoice-request** "Thư đề nghị gửi hoá đơn" (`MailTemplates.InvoiceFields`, mẫu mặc định, nhiều mức theo số ngày chờ lâu nhất; không gắn TK
  nhắc nợ). `GET/POST /invoice-receipts/request` (xem trước / gửi, nhật ký), xem thử ở hộp mẫu thư.
- Web màn Nhận hoá đơn: nút **Gửi thư đề nghị hoá đơn** (xem trước, sửa địa chỉ nhận), **Mẫu thư**; nhật ký thư có loại "Đề nghị gửi hoá đơn".
- Kiểm thử: `dotnet test` 673/673 (`MailTemplatesTests` cập nhật 4 loại thư); t158 thêm bước 6 — đạt (gửi thật qua `smtp_sink.py` cổng 2525 khi đặt `SMTP_SINK=1`);
  `ui/erp-158b-shot.js` — đạt, đã xem ảnh; hồi quy t061, t063, t160, t022 (cần `smtp_sink.py tests/live/smtp22 2526`).

## 2026-12-11 — Claude — Biểu đồ mua hàng
- `GET /reports/purchase-dashboard?from&to` (`PurchaseDashboardEndpoints`): giá trị mua = tiền hàng chưa thuế hoá đơn mua đã ghi sổ − trả lại hàng mua (không
  nháp, không chứng từ chỉ giảm giá), theo tháng (12 tháng đến tháng cuối kỳ), KPI (giá trị, số hoá đơn, số nhà cung cấp), top 10 nhà cung cấp / mặt hàng + phần
  khác, phải trả 331 theo tuổi nợ tại cuối kỳ (`DebtEndpoints.AgingAsync`), hàng về chưa có hoá đơn.
- Web **Mua hàng › Báo cáo › Biểu đồ mua hàng**: 4 ô KPI (bấm mở báo cáo liên quan), cột theo tháng (tooltip), thanh ngang nhà cung cấp / mặt hàng / tuổi nợ
  (số ở cuối thanh), mỗi biểu đồ xem được dạng bảng (có tỷ trọng); một chuỗi màu hệ thống (`--series-2`, có bản tối riêng — đã kiểm tương phản bằng bộ kiểm màu).
- Kiểm thử: `npx tsc -b`; t160 (mới) — đạt; `ui/erp-160c-shot.js` — đạt, đã xem ảnh sáng / tối; `ui/erp-132-shot.js` — đạt.

## 2026-12-11 — Claude — Menu Mua hàng: Giảm giá hàng mua, Hàng hoá dịch vụ
- `GET /trade-vouchers?priceOnly=` lọc chứng từ đánh dấu giảm giá; danh sách trả thêm `price_only`, `invoice_later`.
- Màn **Mua hàng › Giảm giá hàng mua** (`TradeScreen type="CP" allowance`): chỉ chứng từ chi phí mua đánh dấu giảm giá, Mới → form đã tích "Giảm giá hàng mua".
  **Mua hàng › Hàng hoá, dịch vụ** (danh mục mặt hàng). Sơ đồ quy trình mua hàng thêm bước giảm giá.
- Kiểm thử: `npx tsc -b`; `ui/erp-160-shot.js` (dữ liệu t155) — đạt; `ui/erp-132-shot.js` (liên kết sơ đồ quy trình) — đạt.

## 2026-12-11 — Claude — Đối trừ nhiều đối tượng, bỏ đối trừ hàng loạt
- `POST /debt-settlements/auto-batch {account, partner_ids?, apply}`: gợi ý đối trừ tự động (dùng chung `SuggestAsync` với đối trừ một đối tượng — theo hạn,
  cùng hợp đồng trước) cho nhiều / mọi đối tượng có phát sinh trên TK; xem trước từng đối tượng, áp dụng một giao dịch (khoá từng đối tượng), nhật ký.
- `POST /debt-settlements/undo-batch {account, from, to, partner_ids?, apply}`: bỏ các dòng đối trừ của chứng từ thanh toán có ngày trong khoảng.
- Web (màn Đối trừ thu / chi tiền với hoá đơn — 131 và 331): nút **Đối trừ nhiều đối tượng**, **Bỏ đối trừ hàng loạt** (hộp thoại xem trước, tích chọn đối tượng).
- Kiểm thử: `npx tsc -b`; t159 (mới) — đạt; `ui/erp-159-shot.js` — đạt, đã xem ảnh; hồi quy t024, t147, t122, t025, t020.

## 2026-12-11 — Claude — Nhận hoá đơn: hàng về trước, hoá đơn về sau (117)
- 117: `vouchers.invoice_later` (hoá đơn mua chưa nhận hoá đơn), bảng `invoice_receipts` (lần nhận: người bán, ngày nhận, ký hiệu / số / ngày hoá đơn, tiền hàng,
  thuế, chứng từ NH), `vouchers.invoice_receipt_id`. Loại chứng từ hệ thống **NH** "Nhận hoá đơn mua hàng".
- Hoá đơn mua `invoice_later`: chỉ MH, VND, không nhập khẩu; bỏ số hoá đơn, thuế suất dòng hàng (và thuế chi phí của chính người bán) → Nợ kho / Có 331 tiền hàng.
  Không lên bảng kê mua vào (`VatRows` bỏ `invoice_later`), không lên 01/TNDN.
- `InvoiceReceiptEndpoints`: `GET /invoice-receipts/pending` (hoá đơn mua đã ghi sổ chờ hoá đơn + nhóm thuế mặc định theo thuế suất mặt hàng, chi phí của người
  bán vào nhóm lớn nhất — `InvoiceReceipts.DefaultGroups`), `GET /invoice-receipts`, `POST` (kiểm: cùng người bán, ngày hoá đơn ≤ ngày nhận ≥ ngày hạch toán hoá đơn
  mua, tiền hàng khớp số đã ghi, thuế suất 0/5/8/10/KCT, thuế lệch ≤ 1% (tối thiểu 10 đ), trùng ký hiệu + số hoá đơn; tạo NH Nợ 1331 / Có 331 từng hoá đơn mua ×
  thuế suất kèm hoá đơn — lên bảng kê kỳ nhận; chép số hoá đơn về hoá đơn mua), `DELETE` (xoá NH, hoá đơn mua chờ lại). Hoá đơn mua đã nhận không sửa / bỏ ghi
  sổ / xoá được (`EnsureNotReferenced`).
- Web: ô **Hàng về chưa có hoá đơn** trên hoá đơn mua (cột thuế "khi nhận HĐ", nhãn đã nhận / chưa nhận); màn **Mua hàng › Nhận hoá đơn** (tab Chờ hoá đơn — số
  ngày chờ, cảnh báo quá 30 ngày; tab Đã nhận; hộp thoại nhận nhiều hoá đơn mua, nhiều thuế suất); sơ đồ quy trình mua hàng.
- Kiểm thử: `dotnet test` 673/673 (`InvoiceReceiptTests`); `npx tsc -b`; t158 (mới) — đạt; `ui/erp-158-shot.js` (sau run, trước clean) — đạt, đã xem ảnh;
  hồi quy t155, t154, t143, t106, t009, t024, t025, t104, t062, t074, t089, t153, t146, t147, t090, t125, t100, t008.

## 2026-12-11 — Claude — Tạo quy trình phê duyệt mẫu
- Màn Quy trình phê duyệt: nút **Tạo quy trình mẫu** (`SampleRulesDialog`, chỉ web, không đổi API / CSDL). 5 mẫu: Chi tiền PC / BN (KTT ≤ 20tr → GĐ, đủ tuỳ chọn
  tự động), Đề nghị chi, tạm ứng (KTT ≤ 10tr → GĐ, tự gửi), Đơn mua hàng (KTT ≤ 50tr → GĐ), Báo giá, đơn bán từ 100tr (GĐ), Phiếu kế toán (KTT, tự ghi sổ).
  Chọn vai trò / người cho Kế toán trưởng, Giám đốc (mặc định vai trò KTT có sẵn; chưa có vai trò Giám đốc → tạo vai trò GIAMDOC chỉ xem); mẫu trùng tên bị khoá;
  mặc định tạo ở trạng thái chưa dùng; cảnh báo vai trò chưa có người. Mô tả mẫu lưu vào Ghi chú của quy trình.
- Kiểm thử: `npx tsc -b`; t157 (run → ui/erp-157-shot.js → check → clean) — đạt, đã xem ảnh. Đã tạo bộ mẫu (chưa dùng) cho đơn vị 01 trên CSDL dev + vai trò Giám đốc.

## 2026-12-11 — Claude — Phê duyệt tự động (116)
- 116: `approval_steps.max_amount` / `approval_request_steps.max_amount` (hạn mức từng cấp); `approval_rules.auto_submit`, `skip_submitter`, `auto_recurring`;
  hành động `'auto'`; trigger `vouchers_approval_check` thêm HINT `approval_rule:<id>:voucher:<id>` để API biết quy trình chặn.
- **Hạn mức từng cấp**: `ApprovalRules.LevelsNeeded` — lần gửi chỉ cần tới cấp đầu tiên có hạn mức ≥ số tiền (`approval_requests.levels`); kiểm dữ liệu: không âm,
  số nguyên, cấp cuối không hạn mức, tăng dần.
- **Tự gửi duyệt khi lưu**: `ApprovalEndpoints.SaveWithAutoSubmitAsync` (POST / PUT `/vouchers`, `/trade-vouchers`) — lưu & ghi sổ bị ER001 mà quy trình bật →
  lưu nháp, gửi duyệt (hoặc dùng lần đang chờ), báo người duyệt; trả `{ id, approval: { request_id, status, posted, message } }`. Đề nghị thu / chi: lưu là gửi.
- **Tự qua cấp người lập** (`AutoPassSubmitterAsync`): các cấp liên tiếp mà người gửi là người duyệt trực tiếp (không tính uỷ quyền) tự qua, ghi `'auto'`;
  qua hết → duyệt xong, quy trình tự ghi sổ thì ghi sổ (cả khi gửi duyệt tay — `/approvals/submit` trả `approved / posted / post_error`).
- **Chứng từ định kỳ**: `AutoApproveRecurringAsync` — quy trình bật → lần duyệt đã duyệt, mỗi cấp một `'auto'`; cần duyệt mà mẫu tự ghi sổ → lập nháp (trước đây
  hỏng cả lượt lập lúc commit), quy trình tự gửi thì gửi duyệt (`SubmitRecurringAsync`).
- Web: form quy trình 3 ô tự động + cột **Hạn mức (≤)** (cấp cuối "cấp cuối"); danh sách cột Tự động, hạn mức trong cột cấp; thanh duyệt hiện "tự duyệt", cấp sau
  hạn mức mờ "không cần"; form chứng từ / mua bán báo kết quả gửi duyệt; đề nghị thu chi báo đã gửi / tự duyệt.
- Kiểm thử: `dotnet test` 666/666 (`ApprovalRulesTests`); `npx tsc -b`; t156 (mới) — đạt; `ui/erp-156-shot.js` (sau `t156.py ui`, trước clean) — đạt, đã xem ảnh;
  hồi quy t134, t138, t141, t104, t025, t099, t060, t061, t063, t009, t024, t147, t155.

## 2026-12-11 — Claude — Đối trừ công nợ tự động ưu tiên cùng hợp đồng
- `DebtAging.Suggest(..., paymentGroups, invoiceGroups)`: lượt 1 — chứng từ thanh toán gắn hợp đồng trả hoá đơn cùng hợp đồng (theo thứ tự hạn); lượt 2 — phần
  còn lại như cũ (thanh toán theo ngày trả hoá đơn hạn sớm nhất). `/debt-settlements/auto` lấy hợp đồng của chứng từ thanh toán / hoá đơn. Không hợp đồng: như cũ.
- Kiểm thử: `dotnet test` 659/659 (`ContractSettlementTests`); t147 thêm phiếu thu theo hợp đồng trả hoá đơn cùng hợp đồng dù hoá đơn ngoài hợp đồng hạn sớm hơn — đạt;
  `ui/erp-147-shot.js` cập nhật số hợp đồng — đạt; hồi quy t024, t122; t022 các bước đối trừ đạt (bước gửi thư cần máy nhận thư thử `smtp_sink.py`).

## 2026-12-11 — Claude — Thuế nhà thầu: khấu trừ GTGT khi đã nộp thuế (115)
- 115: `contractor_taxes.deduct_when` ('now' / 'paid'), `deduct_voucher_id`, `deduct_date`, `tax_receipt_no`.
- `ContractorTax.Lines / ForeignLines(deferVat)`: khấu trừ khi đã nộp thuế — chứng từ NT chưa ghi Nợ 1331 (chi phí theo giá chưa thuế vẫn như cũ).
  `POST /contractor-taxes/{id}/deduct {date, receipt_no}`: chứng từ NT Nợ 1331 / Có 331 ngày nộp (ngoại tệ: nguyên tệ thuế, VNĐ cố định), số chứng từ nộp thuế
  làm số hoá đơn trên bảng kê mua vào kỳ nộp; `DELETE …/deduct` bỏ khấu trừ; xoá khoản thuế xoá cả chứng từ khấu trừ. Danh sách trả `deduct_status`
  (none / now / pending / done), ngày, số chứng từ nộp thuế.
- Web: hộp thoại chọn **Thời điểm khấu trừ** (ngay khi lập / khi đã nộp thuế); cột Khấu trừ GTGT; nút **Ghi khấu trừ** (ngày nộp, số chứng từ nộp thuế), **Bỏ khấu trừ**.
- Kiểm thử: `dotnet test` 657/657; `npx tsc -b`; t146 thêm khấu trừ khi nộp thuế (VNĐ, USD, không được khấu trừ, bỏ / ghi lại, xoá) — đạt; `ui/erp-146-shot.js` thêm
  ô thời điểm khấu trừ, nút Ghi khấu trừ — đạt; hồi quy t025, t104, t151, t090, t143, t155.

## 2026-12-11 — Claude — Giảm giá hàng mua; dòng thuế điều chỉnh giảm
- Chứng từ **Chi phí mua hàng (CP) đánh dấu giảm giá** (`price_only`, cột có từ 114): `TradeTypes.Effective` → "Giảm giá hàng mua"; số giảm lưu dương, khi tính
  là chi phí mua âm (phân bổ theo dòng hoá đơn mua nguồn như CP) → phần hàng còn tồn: Nợ 331 / Có TK kho + giảm giá trị kho (stock `value_out`), phần đã
  bán trước chứng từ: Nợ 331 / Có 632, thuế: Nợ 331 / Có 1331 (kê âm). `BuildPostings` ghi bút toán số âm đảo chiều; thuế của chi phí số âm không bị bỏ.
- `VoucherRules.IsVatLine` (và `isVatLine` web) nhận thêm dòng **điều chỉnh giảm**: Có 133 / Nợ 33311 (trừ bút toán khấu trừ 33311 / 133) — phiếu kế toán ghi được
  hoá đơn điều chỉnh giảm; bảng kê (dòng ghi tay) kê âm các dòng này.
- Web: form Chi phí mua hàng có ô **Giảm giá hàng mua (nhà cung cấp giảm giá)**, đổi tên khối số tiền và hướng dẫn.
- Kiểm thử: `dotnet test` 656/656 (`VatLineRuleTests`, đảo chiều chi phí âm); `npx tsc -b`; live `tests/live/t155.py` mới — đạt (giảm 200.000 cho lô 10 đã bán 4:
  Có 1561 120.000 / Có 632 80.000 / Có 1331 20.000; bán 6 sau giá vốn 80.000 / cái; bảng kê, 01/GTGT, đối chiếu, S11, tính lại giá xuất; PK điều chỉnh giảm);
  `ui/erp-155-shot.js` — đạt; hồi quy t154, t009, t106, t108, t124, t062, t074, t079, t100, t025, t104, t143, t146, t090, t126, t075, t041, t044, t147, t153, t024,
  t030, t125, t114, t134, t138 — đạt.

## 2026-12-11 — Claude — Sửa giá vốn hàng bán bị trả lại khi kho đã hết
- Hàng bán bị trả lại không chỉ dòng hoá đơn gốc, nhập lại lúc tồn kho ≤ 0: trước đây lấy giá mua khai báo (thường 0) → nhập kho giá trị 0, giá vốn không
  giảm. Nay lấy **đơn giá vốn gần nhất** của mặt hàng (`TradeService.LastUnitCostAsync`: bút toán kho gần nhất có số lượng và giá trị đến ngày, trừ chính chứng
  từ; không có thì tồn đầu kỳ; cuối cùng mới giá mua khai báo) — cả lúc lưu (bình quân tức thời) và lúc tính lại giá xuất khi tháng không có giá bình quân.
- Kiểm thử: t154 thêm trả 1 cái khi hết kho → Nợ 1561 / Có 632 100.000, giữ nguyên sau tính lại giá xuất — đạt; hồi quy t009, t024, t125, t097, t087, t115,
  t112, t084, t030, t106, t062, t008, t100, t153, t147, t126 — đạt.

## 2026-12-11 — Claude — Giảm giá hàng bán (114)
- 114: `vouchers.price_only` — chứng từ hàng bán bị trả lại (TL) đánh dấu **chỉ giảm giá** (hoá đơn điều chỉnh giảm, chiết khấu sau bán).
- `TradeKind.SaleAllowance`, `TradeTypes.Effective(def, priceOnly)` (TL → "Giảm giá hàng bán", không theo kho); bút toán Nợ 5213 / Có 131, Nợ 33311 / Có 131;
  không nhập lại kho, không đảo giá vốn, không cần kho / dòng hoá đơn gốc (bỏ khi lưu); chỉ TL đánh dấu được. Lưu và tính lại chứng từ đọc cờ từ đầu chứng từ.
- Báo cáo theo số lượng không trừ số lượng của chứng từ giảm giá: sổ chi tiết bán hàng (`/trade-vouchers/lines` trả `quantity` 0, `price_only`), khấu trừ TTĐB
  nguyên liệu theo định mức, trợ lý (mặt hàng bán chạy), báo cáo quản trị. Doanh thu / thuế (bảng kê bán ra, 01/GTGT, sổ cái) tự giảm như hàng trả lại.
- Web: form Hàng bán bị trả lại có ô **Chỉ giảm giá (không trả hàng)** (cột kho thành "Không theo kho").
- Kiểm thử: `dotnet test` 648/648 (`SalesAllowanceTests` mới); `npx tsc -b`; live `tests/live/t154.py` mới — đạt; `ui/erp-154-shot.js` — đạt; hồi quy t009, t024,
  t125, t126, t092, t097, t114, t140, t147, t153, t025, t104, t090, t106, t143, t146, t032, t058, t072, t124, t030 — đạt.

## 2026-12-11 — Claude — Hàng gửi bán đại lý: kho có TK kho riêng (113)
- 113: `warehouses.inventory_account` (TK kho riêng, vd 157 hàng gửi đi bán, 151 hàng đi đường), `warehouses.partner_id` (đại lý nhận bán).
- `TradeLine.WarehouseAccount / ToWarehouseAccount`, `InvAcc / ToInvAcc` (= TK riêng của kho, không có thì TK kho của mặt hàng); `ComputeLine` nhận danh sách
  TK kho riêng; mọi bút toán kho (mua nhập kho, giá vốn bán, trả lại, nhập / xuất kho, chi phí mua phân bổ) dùng TK của dòng; **chuyển kho giữa hai kho khác
  TK** ghi Nợ TK kho nhận / Có TK kho xuất theo giá xuất (cùng TK: không hạch toán như cũ). Lưu, tính lại chứng từ và tính lại giá xuất (cache) đều nạp TK kho riêng.
- Danh mục kho: TK kho riêng (TK chi tiết đầu 15), bắt buộc đơn vị **tính giá xuất theo từng kho** (giá trị hàng ở kho TK riêng khớp TK đó), không đổi TK khi
  kho đã có phát sinh / tồn đầu kỳ; đại lý thuộc đơn vị. Danh sách có cột TK kho riêng, đại lý.
- Đối chiếu kho – sổ cái theo TK kho của kho: S11 (tổng hợp chi tiết theo TK), kiểm tra trước khoá sổ, đối chiếu tồn đầu kỳ (màn và nhập Excel) — lọc TK
  151 / 152 / 153 / 155 / 156 / 157 / 158 (bỏ 154, 1562).
- Kiểm thử: `dotnet test` 646/646 (`WarehouseAccountTests` mới); `npx tsc -b`; live `tests/live/t153.py` mới — đạt (chuyển 40 → Nợ 157 4tr, bán 30 → Có 157
  3tr, nhận lại 5 → 0,5tr, dư 157 = 500.000 khớp S11 và kiểm tra khoá sổ, tính lại giá xuất giữ nguyên); `ui/erp-153-shot.js` — đạt; hồi quy 26 kịch bản kho /
  mua bán / tính giá xuất (t009, t024, t030, t106, t125, t145, t147, t150, t140, t141, t100, t008, t074, t079, t062, t084, t087, t097, t112, t115, t032, t058,
  t072, t092, t108, t124) và t016, t019, t029, t031, t037, t038, t090, t107 — đạt.

## 2026-12-11 — Claude — Sổ nguồn vốn kinh doanh (S44-DN), sổ chi phí đầu tư xây dựng (S45-DN)
- `/reports/production-cost-ledger` tổng quát: `by` = contra (154 mặc định) / sub (TK chi tiết, mặc định) / item (khoản mục phí, mặc định cho 241); TK dư Có
  (`accounts.nature = 'C'`, vd 411) lấy bên Có là phát sinh tăng, số dư dư Có dương; lọc `partnerId` (người góp vốn) ngoài `jobId`. Số dư / bên giảm chỉ chia
  cột theo TK chi tiết (theo khoản mục đối ứng / khoản mục phí thì lấy tổng như mẫu — bút toán bàn giao 241 thường không ghi khoản mục). Không đổi CSDL.
- Web: màn sổ một TK dùng chung 3 cấu hình — S36-DN (Giá thành), **S44-DN** Tổng hợp › Sổ sách › Sổ theo dõi chi tiết nguồn vốn kinh doanh (411, cột 4111 /
  4112 / 4118, ô Người góp vốn), **S45-DN** Tài sản › Báo cáo › Sổ chi phí đầu tư xây dựng (241, cột theo khoản mục phí, ô Công trình); nhãn ghi Nợ / ghi Có
  theo tính chất TK.
- Kiểm thử: `dotnet test` 643/643; `npx tsc -b`; live `tests/live/t152.py` mới — đạt; `ui/erp-152-shot.js` — đạt; hồi quy t149 + `ui/erp-149-shot.js` (S36).

## 2026-12-11 — Claude — Lãi lỗ theo hợp đồng bán
- `ContractEndpoints.ProfitAsync`: hợp đồng bán đến ngày — doanh thu (511 trừ 521) và giá vốn (632) trên chứng từ gắn hợp đồng; chi phí khác = 632 / 635 / 641 /
  642 / 811 ghi vụ việc của hợp đồng trên chứng từ không gắn hợp đồng; lãi gộp, lãi (lỗ). Danh sách / chi tiết trả `revenue`, `cogs`, `gross_profit`,
  `other_costs`, `profit` (hợp đồng mua: null). Không đổi CSDL.
- Web: Hợp đồng bán thêm cột Doanh thu, Giá vốn, Lãi gộp, CP khác (vụ việc), Lãi (lỗ) (lỗ tô đỏ) và dòng tóm tắt lãi lỗ của hợp đồng đang chọn ở khung chứng từ.
- Giới hạn: vụ việc dùng chung nhiều hợp đồng thì mỗi hợp đồng đều thấy toàn bộ chi phí của vụ việc.
- Kiểm thử: `dotnet test` 643/643; `npx tsc -b`; t147 thêm lãi lỗ (11,4tr / 3,8tr / 0,5tr → 7,1tr) — đạt; `ui/erp-147-shot.js` thêm tóm tắt lãi lỗ — đạt (một lần
  chạy ngay sau khi dựng lại API bị lỗi ở bước lưu hợp đồng mới, chạy lại trên dữ liệu sạch đạt); hồi quy t140, t141, t009, t024.

## 2026-12-11 — Claude — Thuế nhà thầu nước ngoài theo ngoại tệ (112)
- 112: `contractor_taxes.currency`, `exchange_rate`, `amount_fc`, `net_payable_fc` (cột VNĐ giữ nguyên ý nghĩa; `amount` = VNĐ quy đổi).
- `ContractorTax.ForeignLines`: VNĐ từng dòng như cũ trên số quy đổi (thuế tính trên VNĐ); nguyên tệ dòng thuế = VNĐ / tỷ giá (2 số lẻ), dòng chi phí nhận
  phần còn lại — giá gồm thuế: Có 331 đúng số hợp đồng; giá thực nhận: còn phải trả đúng số thực nhận. Chứng từ NT lập theo loại tiền hợp đồng, VNĐ từng dòng
  cố định (`AmountVnd`), giá trị chưa thuế của dòng 1331 quy đúng VNĐ → 331 theo dõi nguyên tệ (sổ S32 / S33, đánh giá lại cuối kỳ); TK thuế không bị đánh
  giá lại (ngoài danh sách khoản mục tiền tệ).
- `/contractor-taxes/preview` và lập: `currency`, `exchange_rate` (thiếu tỷ giá → 400); xem trước trả `amount_vnd`, `net_payable_fc`.
- Web: hộp thoại có Loại tiền hợp đồng, Tỷ giá (tự lấy theo ngày, sửa được), số tiền theo nguyên tệ, dòng quy đổi; danh sách có cột trả nhà thầu nguyên tệ, tỷ giá.
- Kiểm thử: `dotnet test` 643/643 (2 test ngoại tệ); `npx tsc -b`; t146 thêm hợp đồng USD giá gồm thuế / thực nhận (bút toán, 331 USD, sổ ngoại tệ, bảng kê
  mua vào, đối chiếu GTGT, 01/GTGT) — đạt; `ui/erp-146-shot.js` thêm hợp đồng USD — đạt; hồi quy t151, t090, t025, t104, t126, t143.

## 2026-12-11 — Claude — Bảng kê 01/TNDN đủ nguồn: chi phí mua, chi thẳng cho cá nhân
- `TaxExtraEndpoints.NoInvoiceAsync` thêm: chi phí mua không có số hoá đơn — trên hoá đơn MH không số hoá đơn (dòng chi phí của cùng người bán; chi phí
  của người khác không kê) và chứng từ CP không số hoá đơn; phiếu chi / giấy báo nợ / phiếu kế toán ghi Nợ 15x, 21x, 24x, 6xx, 811 cho đối tượng có số CCCD
  (cá nhân), chứng từ không kê hoá đơn ở dòng nào (có dòng thuế GTGT kê hoá đơn là mua có hoá đơn). Mở chứng từ từ bảng kê theo đúng loại.
- Kiểm thử: `dotnet test` 641/641; `npx tsc -b`; t143 thêm quý 2 (MH + chi phí, CP có / không hoá đơn, PC cá nhân có / không CCCD, trả lương, có hoá đơn
  GTGT) — đạt; `ui/erp-143-shot.js` — đạt; hồi quy t009, t106, t146, t147, t025.

## 2026-12-11 — Claude — Sổ theo nguyên tệ (S32-DN, S33-DN)
- `GET /reports/fx-ledger?account&currency&from&to&partnerId`: bút toán TK (gồm TK con) ghi loại tiền đó — tỷ giá (VNĐ / nguyên tệ; trống ở dòng chỉ
  VNĐ: chênh lệch tỷ giá ghi sổ, đánh giá lại cuối kỳ — các dòng này mang loại tiền của số dư nên nằm trong sổ), Nợ / Có nguyên tệ và VNĐ, số dư luỹ kế;
  đầu kỳ từ số dư ban đầu + phát sinh trước kỳ; tổng hợp theo đối tượng. `GET /reports/fx-ledger/currencies?account`: loại tiền có trên TK. Không đổi CSDL.
- Web: Phải thu › Sổ chi tiết thanh toán với người mua bằng ngoại tệ (S32-DN, 131), Phải trả › … người bán (S32-DN, 331), Tổng hợp › Sổ sách › Sổ theo
  dõi thanh toán bằng ngoại tệ (S33-DN, TK bất kỳ — mặc định 1122): bảng đối tượng ở trên, chọn đối tượng lọc chi tiết; loại tiền tự chọn theo TK.
- t061: bỏ qua việc "hạn nộp thuế" (phụ thuộc ngày chạy) khi kiểm đơn vị trống.
- Kiểm thử: `dotnet test` 641/641; `npx tsc -b`; live `tests/live/t151.py` mới — đạt (cuối kỳ khớp sổ cái, đánh giá lại 85.000 / 25.000); `ui/erp-151-shot.js`
  — đạt; hồi quy t061, t090, t107, t106, t112, t025.

## 2026-12-11 — Claude — Lệnh sản xuất (111)
- 111: `production_orders` (số, ngày, hoàn thành dự kiến, vụ việc = đối tượng tính giá, kho NVL, kho thành phẩm, trạng thái), `production_order_lines`
  (thành phẩm, SL), `production_order_materials` (định mức chụp lúc lập lệnh: SL / 1 thành phẩm gồm hao hụt), `production_completions` (báo hoàn thành
  theo ngày), `vouchers.production_order_id`.
- `/production-orders`: danh sách (% hoàn thành, trễ hạn), options, chi tiết (thành phẩm kế hoạch / hoàn thành / còn lại; NVL định mức theo kế hoạch /
  đã xuất = XK − NK ghi Có 621 / còn phải xuất / định mức theo SL hoàn thành / chênh lệch), thêm / sửa (cùng thành phẩm: sửa SL tại chỗ, không nhỏ hơn
  SL đã hoàn thành; đổi thành phẩm: chỉ khi chưa báo hoàn thành), xoá (chặn khi đã có phiếu / hoàn thành), trạng thái (huỷ chặn khi đã hoàn thành),
  báo / xoá hoàn thành (không vượt SL kế hoạch; chặn tháng khoá sổ hoặc đã tính giá thành), `completions?year&month` cho màn tính giá thành.
- Phiếu xuất / nhập kho (XK / NK) gắn lệnh (`TradeInput.ProductionOrderId`, lệnh đang thực hiện; lệnh kết thúc / huỷ chỉ giữ liên kết cũ); loại khác bị chặn.
- Web: Giá thành › Nghiệp vụ › Lệnh sản xuất (tab thành phẩm / NVL / báo hoàn thành / phiếu kho; Xuất NVL → phiếu xuất kho điền sẵn NVL còn phải xuất,
  Nợ 621, vụ việc, lệnh; Báo hoàn thành; Kết thúc / Huỷ / Mở lại); ô Lệnh sản xuất trên phiếu xuất / nhập kho; màn Tính giá thành có nút **Lấy SL hoàn
  thành từ lệnh sản xuất** (giản đơn: một nhóm; theo vụ việc / phân bước: vào nhóm vụ việc của lệnh). Thành phẩm vẫn nhập kho ở bước tính giá thành.
- Kiểm thử: `dotnet test` 641/641 (`ProductionOrderTests` mới); `npx tsc -b`; live `tests/live/t150.py` mới — đạt; `ui/erp-150-shot.js` — đạt; hồi quy
  t149, t147, t145, t140, t141, t009, t024, t106, t030, t032, t125, t011 costing / steps.

## 2026-12-11 — Claude — Giá thành theo khoản mục (110): thẻ tính giá thành S37-DN, sổ chi phí SXKD S36-DN
- 110: `costing_elements` (theo lần tính giá thành × nhóm giá thành × khoản mục 621 / 622 / 623 / 627: dở dang đầu kỳ, phát sinh, bán thành phẩm bước
  trước, dở dang cuối kỳ, giá thành); xoá theo `period_jobs` (huỷ / tính lại tháng).
- `Domain/CostElements.cs`: đầu kỳ = tỷ lệ dở dang cuối kỳ lần tính trước áp vào số dư 154 (chưa có → NVL trực tiếp); dở dang cuối kỳ theo NVL — chia theo
  (đầu kỳ từng khoản mục + NVL trong kỳ), nhập tay — theo (đầu kỳ + phát sinh); giá thành = đầu kỳ + phát sinh − cuối kỳ. `CostPools` ghi chi phí trực
  tiếp + phân bổ theo khoản mục; xem trước / chạy tính giá thành trả `pools[].elements`; chạy lưu `costing_elements`. Phân bước: bán thành phẩm bước trước
  vào khoản mục 621 (kết chuyển tuần tự tổng hợp).
- `GET /reports/cost-card?year&month` (S37-DN): theo đối tượng — 4 chỉ tiêu × khoản mục, sản phẩm (tổng, đơn vị theo khoản mục, chia theo tỷ lệ giá thành
  sản phẩm, cộng khớp). `GET /reports/production-cost-ledger?account&from&to&jobId` (S36-DN): số dư đầu kỳ, phát sinh Nợ chia cột (154: theo khoản mục
  đối ứng; TK khác: theo TK chi tiết), cộng phát sinh, ghi Có, số dư cuối kỳ.
- Web: Giá thành › Báo cáo › Thẻ tính giá thành sản phẩm, dịch vụ (S37-DN) (ẩn cột 623 khi không có, xuất Excel, báo tháng chưa tính / tính trước khi có
  khoản mục) và Sổ chi phí sản xuất, kinh doanh (S36-DN) (chọn TK, vụ việc).
- Giới hạn: tháng đã tính trước 110 phải tính lại mới có khoản mục; số dư 154 đầu kỳ khi bắt đầu dùng phần mềm coi là NVL trực tiếp.
- Kiểm thử: `dotnet test` 637/637 (`CostElementsTests` mới); `npx tsc -b`; live `tests/live/t149.py` mới — đạt (số tính tay 2 tháng + vụ việc);
  `ui/erp-149-shot.js` — đạt; hồi quy t011 costing / steps, t032, t036, t142, t148, t007.

## 2026-12-11 — Claude — Sổ theo dõi TSCĐ và CCDC tại nơi sử dụng (S22-DN)
- `Domain/AssetUsage.cs`: bộ phận của tài sản tại một ngày theo lịch sử điều chuyển (trước lần đầu = bộ phận cũ của lần đó); các lần ghi tăng (đưa vào
  sử dụng, nhận điều chuyển) / ghi giảm (điều chuyển đi, ghi giảm) trong năm. Điều chuyển cùng bộ phận bỏ qua.
- `GET /reports/asset-usage?year&kind=fixed|tool`: theo bộ phận — đầu năm / tăng / giảm / cuối năm (số lượng, nguyên giá tại ngày phát sinh, có đánh giá
  lại); dòng chi tiết: số / ngày chứng từ ghi tăng (TS) / ghi giảm (GG, lý do = diễn giải), điều chuyển (nhận từ / chuyển sang + lý do). Không đổi CSDL.
- Web: Tài sản › Báo cáo › Sổ theo dõi TSCĐ, CCDC tại nơi sử dụng (S22-DN) — bảng bộ phận ở trên, chọn bộ phận xem chi tiết ở dưới; lọc TSCĐ / CCDC.
- Kiểm thử: `dotnet test` 628/628 (`AssetUsageTests` mới); `npx tsc -b`; live `tests/live/t148.py` mới — đạt; `ui/erp-148-shot.js` — đạt; hồi quy t142,
  t033, t118.

## 2026-12-11 — Claude — Phiếu thu / chi theo hợp đồng (tiền ứng trước, đặt cọc)
- `VoucherInput.ContractId`: phiếu thu / chi tiền mặt, giấy báo có / nợ (PT / PC / BC / BN) gắn hợp đồng bán hoặc mua của cùng đối tượng
  (`EnsureLinkAsync(anyKind)`); loại khác (PK…) bị chặn. Không đổi CSDL (cột `vouchers.contract_id` có từ 109).
- Hợp đồng: số của phiếu = ghi giảm 131 (bán) / 331 (mua) của đối tượng; phần chưa trừ vào hoá đơn = trả trước theo tuổi nợ (`Prepaid` của
  `AgingAsync`) → cột **Ứng trước / Trả trước chưa trừ**; đã thu (trả) = đã xuất HĐ − HĐ còn phải thu + ứng trước. Đặt cọc trước khi có hoá đơn tính
  ngay vào đã thu.
- Web: ô Hợp đồng trên phiếu thu / chi, báo có / nợ (hợp đồng bán và mua của đối tượng); màn hợp đồng thêm nút **Thu tiền / Trả tiền** (phiếu điền sẵn
  đối tượng, hợp đồng, TK 131 / 331, số còn phải thu), cột ứng trước, mở phiếu từ khung chứng từ. Sửa hộp thoại hợp đồng: các ô cập nhật theo trạng thái mới
  nhất (trước đây chọn khách hàng chậm có thể xoá giá trị / ngày hết hạn vừa gõ).
- Kiểm thử: `dotnet test` 625/625; `npx tsc -b`; t147 thêm bước chi trước / nhận cọc — đạt; `ui/erp-147-shot.js` thêm Trả tiền — đạt; hồi quy t025, t104,
  t099, t020, t055, t067, t090, t107, t122, t130, t134, t138, t140, t141, t009, t024 — đạt; t061 báo 1 lỗi do ngày chạy (đơn vị trống có hạn nộp thuế
  21/12 trong 10 ngày tới), không liên quan.

## 2026-12-11 — Claude — Hợp đồng mua / bán (109)
- 109: `contracts` (loại bán / mua, số, nội dung, đối tượng, ngày ký / hiệu lực / hết hạn, giá trị VND gồm GTGT, số đã xuất HĐ / đã thanh toán trước khi dùng
  phần mềm, trạng thái đang thực hiện / đã thanh lý / huỷ, dự án, điều khoản thanh toán); `vouchers.contract_id`, `orders.contract_id`.
- `Domain/Contracts.cs`: đã xuất (nhận) HĐ = số trước khi dùng + phát sinh trên TK đầu chứng từ (công nợ / tiền) của chứng từ đã ghi sổ (trả lại ghi âm);
  còn phải thu (trả) = phần còn nợ của hoá đơn theo tuổi nợ (đối trừ đích danh, còn lại theo hạn sớm nhất) + phần trước khi dùng chưa thu; đã thu = đã xuất −
  còn phải thu; cảnh báo quá hạn / sắp hết hạn (≤ 30 ngày) / vượt giá trị (chỉ hợp đồng đang thực hiện). Số tự cấp HDB / HDM + năm + "-NNN".
- `/contracts`: danh sách kèm tình hình thực hiện (đến ngày), options (ô chọn), chi tiết (đơn + chứng từ, đã thu / còn nợ từng hoá đơn), thêm / sửa / xoá
  (chặn xoá, đổi đối tượng / loại khi đã gắn chứng từ). Gắn hợp đồng: HD / TL → bán, MH / TM / CP → mua, SO → bán, PO → mua; cùng đơn vị, cùng đối tượng;
  hợp đồng đã thanh lý / huỷ chỉ giữ liên kết cũ. Hoá đơn lập từ đơn thuộc hợp đồng tự thuộc hợp đồng đó (chọn hợp đồng khác bị chặn); đơn đã lập HĐ không đổi
  hợp đồng.
- Web: Bán hàng › Hợp đồng bán, Mua hàng › Hợp đồng mua (lọc trạng thái, đến ngày, dải cảnh báo, chứng từ của hợp đồng ở khung dưới, Lập đơn / Lập hoá đơn
  điền sẵn hợp đồng); ô Hợp đồng trên form chứng từ mua bán và đơn hàng (lọc theo đối tượng); lập hoá đơn từ đơn chép hợp đồng; sơ đồ quy trình.
- Giới hạn: tiền ứng trước chưa đối trừ vào hoá đơn của hợp đồng không tính vào đã thu / trả (xem ở công nợ — trả trước); giá trị hợp đồng VND.
- Kiểm thử: `dotnet test` 624/624 (`ContractTests` mới); `npx tsc -b`; live `tests/live/t147.py` mới — đạt; `ui/erp-147-shot.js` — đạt; hồi quy t140, t141
  (+ ui erp-140, erp-141), t009, t024, t030, t099, t106, t025, t053, t114, t126, t145, t146.

## 2026-12-11 — Claude — Thuế nhà thầu nước ngoài (108)
- 108: `contractor_taxes` (khoản thanh toán cho nhà thầu: ngành nghề, cách tính gross / net, tỷ lệ %, doanh thu tính thuế, thuế GTGT / TNDN, TK, chứng từ).
- `Domain/ContractorTax.cs`: tỷ lệ % theo ngành nghề (sửa được); gross — DT GTGT = số tiền, DT TNDN = số tiền − GTGT; net — DT TNDN = thực nhận / (1 − TNDN%),
  DT GTGT = DT TNDN / (1 − GTGT%); bút toán: Nợ chi phí (giá chưa GTGT) + Nợ 1331 (GTGT nộp thay, nếu khấu trừ; không thì vào chi phí) / Có 331;
  Nợ 331 / Có 33311 GTGT, Có 3334 TNDN. Tờ khai 01/NTNN bản nháp (PDF).
- Loại chứng từ hệ thống `NT`. Thuế GTGT nộp thay không phải thuế đầu ra: bỏ NT khỏi phía bán ra của bảng kê / tờ khai 01/GTGT, kiểm tra sổ cái 3331 của tờ
  khai, đối chiếu GTGT sổ cái – bảng kê, phụ lục giảm thuế; phần Nợ 1331 vẫn lên bảng kê mua vào (chứng từ = số hợp đồng, không có thì theo đầu chứng từ).
- `/contractor-taxes`: types, preview, danh sách theo kỳ, lập (chứng từ NT ghi sổ), xoá (xoá chứng từ, kỳ chưa khoá), declaration-pdf.
- Web: Thuế › Thuế khác › Thuế nhà thầu nước ngoài — hộp thoại chọn nhà thầu, ngành nghề (tự điền tỷ lệ), gross / net, xem trước thuế và bút toán.
- Giới hạn: số tiền VND (ngoại tệ quy đổi trước khi nhập); thuế GTGT nộp thay ghi Nợ 1331 ngay khi lập (thực tế khấu trừ khi có chứng từ nộp thuế).
- Kiểm thử: `dotnet test` 612/612 (`ContractorTaxTests` mới); `npx tsc -b`; live `tests/live/t146.py` mới — đạt; `ui/erp-146-shot.js` — đạt (bắt được lỗi
  thiếu số hợp đồng → đã sửa); hồi quy t007, t011, t034, t043, t075, t025, t104, t126, t054.

## 2026-12-11 — Claude — Bảng tổng hợp chi tiết vật tư, hàng hoá theo TK (S11-DN), đối chiếu sổ cái; đơn giá trên thẻ kho
- `GET /inventory/stock-by-account?from&to&account`: theo TK kho của mặt hàng (TK khai trên mặt hàng, không có thì theo loại 152 / 153 / 155 / 1561 — như
  khi ghi sổ) — từng mặt hàng tồn đầu / nhập / xuất / tồn cuối (SL, giá trị); mỗi TK đối chiếu sổ cái (số dư đầu năm + phát sinh): đầu kỳ, Nợ, Có, cuối
  kỳ, lệch đầu / cuối kỳ. TK 152 / 153 / 155 / 156… có số trên sổ cái mà không có mặt hàng cũng hiện.
- Web: Tồn kho › Báo cáo › Tổng hợp chi tiết vật tư, hàng hoá theo TK (S11-DN) — dòng nhóm theo TK, dải đối chiếu sổ cái (lệch đỏ, khớp xanh), bấm đúp
  mặt hàng mở thẻ kho; Thẻ kho thêm cột Đơn giá (S10-DN).
- Kiểm thử: `npx tsc -b`; live `tests/live/t145.py` mới — đạt (bút toán tay vào 1561 → lệch −50.000); `ui/erp-145-shot.js` — đạt; hồi quy t009, t030, t106.

## 2026-12-11 — Claude — Sổ nhật ký mua hàng (S03a3-DN), sổ nhật ký bán hàng (S03a4-DN)
- `GET /reports/trade-journal?kind=purchase|sale&account&from&to` (`CashReportEndpoints`): từ sổ cái — mua chịu (Có 331…) / bán chịu (Nợ 131…), một dòng
  = chứng từ × TK đối ứng; cột mua: Hàng hoá 156 / Nguyên liệu, vật liệu 152 / TK khác (số hiệu, số tiền) / Phải trả người bán; cột bán: Phải thu người mua /
  doanh thu hàng hoá 5111 / thành phẩm 5112 / dịch vụ 5113 / TK khác. Bỏ đối ứng tiền 11x, chính TK công nợ, chênh lệch tỷ giá 413 / 515 / 635.
- Web: Mua hàng › Báo cáo › Sổ nhật ký mua hàng; Bán hàng › Báo cáo › Sổ nhật ký bán hàng (dải tổng theo TK đối ứng, bấm đúp mở chứng từ); sơ đồ quy trình.
- Kiểm thử: `npx tsc -b`; live `tests/live/t144.py` mới — đạt (tổng khớp sổ cái); `ui/erp-144-shot.js` — đạt; hồi quy t025.

## 2026-12-11 — Claude — Bảng kê thu mua hàng hoá, dịch vụ mua vào không có hoá đơn (01/TNDN) (107)
- 107: `partners.id_card_no` (số CCCD / CMND người bán là cá nhân) — danh mục đối tượng (form, nhập Excel cột "Số CCCD / CMND").
- `GET /tax/no-invoice-purchases?from&to`: dòng hàng của hoá đơn mua hàng (MH) đã ghi sổ, không có số hoá đơn, không phải hàng nhập khẩu — người bán theo
  tên / địa chỉ ghi trên chứng từ (không có thì danh mục), số CCCD (không có thì MST), mặt hàng (diễn giải dòng hoặc tên hàng), số lượng, đơn giá VND,
  tổng thanh toán. `GET /tax/no-invoice-purchases/pdf?…&place&buyer`: bản in mẫu 01/TNDN (A4 ngang, `Domain/NoInvoicePurchase.cs`).
- Chứng từ chi phí mua (CP) chưa đưa vào: tiền nằm ở phần phân bổ chi phí, không trên dòng hàng.
- Web: Thuế › Thuế TNDN › Bảng kê mua vào không có hoá đơn (01/TNDN) — nơi thu mua, người phụ trách, In bảng kê; dòng chưa có CCCD tô đỏ.
- Kiểm thử: `dotnet test` 606/606 (`NoInvoicePurchaseTests` mới); `npx tsc -b`; live `tests/live/t143.py` mới — đạt; `ui/erp-143-shot.js` — đạt;
  hồi quy t140, t106, t137, t009, t024.

## 2026-12-11 — Claude — Sổ tài sản cố định (S21-DN), thẻ TSCĐ (S23-DN)
- `GET /reports/asset-register?year=`: TSCĐ dùng trong năm (bắt đầu ≤ 31/12, chưa ghi giảm trước 01/01), theo nhóm — chứng từ / ngày ghi tăng
  (không có chứng từ → ngày bắt đầu theo dõi), tháng năm đưa vào sử dụng, nguyên giá cuối năm (hoặc tại ngày ghi giảm), tỷ lệ %/năm = 1200 / số tháng,
  khấu hao trong năm, hao mòn đến khi ghi giảm, chứng từ / ngày / lý do ghi giảm (diễn giải chứng từ ghi giảm).
- `GET /assets/{id}/card-pdf`: thẻ TSCĐ (mẫu S23-DN) — `Domain/AssetCard.cs` (dòng nguyên giá: ghi tăng + từng lần đánh giá lại; hao mòn theo năm cộng
  dồn từ hao mòn trước khi theo dõi, gồm điều chỉnh hao mòn khi đánh giá lại; mục ghi giảm).
- Sửa lỗi: đánh giá lại ghi đè `fixed_assets.original_cost` nên báo cáo Tình hình tăng giảm tài sản ở kỳ trước lần đánh giá lại đầu tiên lấy nhầm nguyên
  giá mới (cả cột Tăng). Nay nguyên giá trước lần đầu = `old_cost` của lần đánh giá lại đầu tiên (`AssetExtraEndpoints.ValueAt`, dùng chung).
- Web: màn Tài sản › Báo cáo › Sổ tài sản cố định (S21-DN) (dòng cộng nhóm); danh mục TSCĐ có nút In thẻ TSCĐ; sơ đồ quy trình Tài sản thêm báo cáo này.
- Kiểm thử: `dotnet test` 605/605 (`AssetCardTests` mới); `npx tsc -b`; live `tests/live/t142.py` mới — đạt; `ui/erp-142-shot.js` — đạt; hồi quy t033,
  t011 (asset, reports), t007 (asset + cleanup), t118.

## 2026-12-11 — Claude — Đơn hàng / báo giá theo quy trình phê duyệt (106)
- 106: `approval_rules.doc_kind` thêm `order` (loại SO / PO / QT); `approval_requests.order_id` (xoá đơn xoá luôn lần gửi duyệt; ràng buộc đúng một đối tượng);
  hàm `approval_order_ok(order)` (không thuộc quy trình hoặc đã duyệt với số tiền ≥ tổng tiền VND hiện tại); trigger trên `vouchers.order_id` (khi gắn đơn mới —
  sửa hoá đơn cũ không bị chặn) chặn lập hoá đơn từ đơn chưa duyệt (ER001 → 400).
- `ApprovalEndpoints`: `/approvals/doc?orderId=`, gửi duyệt `order_id`, danh sách có đơn (ngày, khách, diễn giải, số tiền hiện tại, trạng thái đơn); đơn
  gửi duyệt được khi nháp / đang thực hiện; duyệt kiểm sửa tăng tiền như chứng từ; quy trình đơn không có tự ghi sổ. Lập đơn từ báo giá chưa duyệt → 400.
- Web: quy trình chọn "Đơn hàng, báo giá" (Đơn đặt hàng / Báo giá / Đơn mua hàng); form đơn / báo giá có thanh phê duyệt; Lập hoá đơn / Lập đơn đặt hàng
  từ đơn chưa duyệt → báo ngay; màn Phê duyệt chứng từ mở đúng form đơn (drill `open`).
- Kiểm thử: `dotnet test` 602/602; `npx tsc -b`; live `tests/live/t141.py` mới — đạt; `ui/erp-141-shot.js` — đạt; hồi quy t134, t138, t025, t104,
  t140, t126, t009, t099, t024, t030.

## 2026-12-11 — Claude — Mã thống kê trên đơn đặt hàng / báo giá / đơn mua (105)
- 105: `order_lines.stat_code_id`. `OrderLineInput.StatCodeId`; lưu đơn kiểm mã thuộc đơn vị, ghi mã từng dòng; đơn đã lập hoá đơn (dòng khoá) vẫn đổi
  được mã; chi tiết đơn trả `stat_code_id` / `stat_code_code`.
- Web: form báo giá / đơn bán / đơn mua có cột Mã thống kê (khi đơn vị có mã; hộp thoại rộng hơn); lập đơn từ báo giá và lập hoá đơn từ đơn chép mã của dòng.
- Kiểm thử: `dotnet test` 602/602; `npx tsc -b`; live `tests/live/t140.py` mới — đạt; `ui/erp-140-shot.js` — đạt; hồi quy t009, t024, t029, t030,
  t037, t047, t053, t099, t114, t126, t137.

## 2026-12-11 — Claude — Lãi chưa thực hiện với công ty liên kết: thuế hoãn lại, TSCĐ (người dùng duyệt đề xuất)
- `Consolidation.AssociateProfit(Upstream, Profit, Rate)` + `AssociateShare`: chiều xuôi (nhóm bán cho công ty liên kết) loại phần sở hữu × lãi trước thuế,
  tài sản thuế hoãn lại = phần đó × thuế suất đơn vị bán; chiều ngược (công ty liên kết bán cho nhóm) loại phần sở hữu × lãi × (1 − thuế suất công ty liên
  kết), không thuế hoãn lại. `AssociateUnrealized`: 252 −, 262 +, 421a / 421b phần thuần; `AssociateUnrealizedPeriod`: 24 −, 52 −.
- `AssociatesAsync`: lãi chưa thực hiện gồm hàng còn tồn + TSCĐ / XDCB mua bán với công ty liên kết (lãi còn lại sau khấu hao theo thẻ TSCĐ liên kết
  hoá đơn mua, như trong nhóm); thuế suất từ Tham số từng đơn vị (mặc định 20 %).
- Kiểm thử: `dotnet test` 602/602 (thêm test hai chiều + thuế); live t128 sửa kỳ vọng phần hàng tồn kho (thêm thuế hoãn lại 1,2 tr) + bước mới chiều ngược
  (thuế suất 15 %) + TSCĐ — đạt; hồi quy t118, t129, t133, t139, t049, t054.

## 2026-12-11 — Claude — B03 hợp nhất kỳ có thoái vốn mất quyền kiểm soát
- `FinancialCombinedEndpoints`: `IntraCashAsync` (B03 trực tiếp, phần II / III của B03I) nhận `cutTax` / `cutDate` — bút toán của công ty con đã thoái vốn
  hoặc với nó sau ngày thoái vốn không còn loại trừ như dòng tiền nội bộ. Tiền của công ty con tại ngày thoái vốn (chỉ tiêu 70 của nó, cộng đến ngày đó)
  trừ vào chỉ tiêu 26 (loại `disposed-cash`, kèm ghi chú) → tiền cuối kỳ hợp nhất chỉ còn tiền các đơn vị vẫn trong nhóm. Bỏ cảnh báo "chưa tách".
- Web: nhãn các loại loại trừ còn thiếu (lãi chưa thực hiện với công ty liên kết, thay đổi tỷ lệ sở hữu, thoái vốn mất quyền kiểm soát, tiền của công ty con
  tại ngày thoái vốn).
- Kiểm thử: `dotnet test` 601/601; `npx tsc -b`; live `tests/live/t139.py` mới — đạt; hồi quy t133, t118, t129, t128, t054, t049.

## 2026-12-11 — Claude — Mở rộng phê duyệt: nhiều người một cấp, uỷ quyền, duyệt hàng loạt, tự ghi sổ
- 104: `approval_steps.user_ids` / `approval_request_steps.user_ids` (một cấp được nhiều người — ai trong số đó duyệt cũng được; có thể kèm vai trò),
  `approval_rules.auto_post` / `approval_requests.auto_post`, `approval_actions.on_behalf_of`, bảng `approval_delegations` (người uỷ quyền, người nhận,
  từ ngày – đến ngày). Hàm `approval_actor_for(request, level, user, ngày)` (null = không được duyệt, 0 = tự duyệt, > 0 = duyệt thay người đó; người được
  uỷ quyền không duyệt thay cho chính người gửi), `approval_approver_names`, `approval_step_matches`.
- `ApprovalEndpoints`: quyền duyệt / danh sách "chờ tôi" / thư báo dùng `approval_actor_for`; ghi `on_behalf_of` + nhật ký "thay cho"; quy trình chứng từ
  có "Tự ghi sổ khi duyệt xong" → duyệt cấp cuối thì ghi sổ ngay (lỗi ghi sổ không làm hỏng việc duyệt, trả `post_error`); `POST /approvals/batch`
  (duyệt / từ chối nhiều mục, lỗi từng mục); `GET/POST/DELETE /approval-delegations` (người dùng tự uỷ quyền, quản trị uỷ quyền thay; chặn trùng khoảng,
  quá 366 ngày, ngày đã qua). Đề nghị thu / chi dùng cùng hàm.
- Web: form quy trình chọn nhiều người mỗi cấp (thẻ) + vai trò, ô Tự ghi sổ; màn Phê duyệt chứng từ có chọn nhiều + Duyệt / Từ chối N mục, cột Tự ghi sổ,
  "bạn duyệt thay X"; màn mới Tổng quan › Uỷ quyền phê duyệt; thanh duyệt trên form hiện "(thay cho X)".
- Chưa: đơn đặt hàng / báo giá chưa theo quy trình duyệt.
- Kiểm thử: `dotnet test` 601/601; `npx tsc -b`; live `tests/live/t138.py` mới (run + ui) — đạt; `ui/erp-138-shot.js` — đạt; hồi quy t134 (sửa kỳ vọng:
  một cấp có cả người lẫn vai trò giờ hợp lệ), t025, t104.

## 2026-12-11 — Claude — Mã thống kê trên chứng từ mua / bán / kho + báo cáo dạng cây
- 103: `trade_lines.stat_code_id`. `TradeLineInput.StatCodeId`, `TradeLine.StatCodeId`, `Posting.StatCodeId` — `BuildPostings` gắn mã của dòng cho mọi bút toán
  sinh từ dòng (doanh thu, thuế, giá vốn, kho, công nợ, chi phí mua phân bổ), gộp bút toán theo cả mã; `TradeService` lưu / đọc lại mã (tính lại giá xuất giữ mã),
  ghi `voucher_lines.stat_code_id`, kiểm mã thuộc đơn vị; chi tiết chứng từ hàng trả `stat_code_id` / `stat_code_code`; nhập Excel chứng từ hàng cột "Mã thống kê".
- Báo cáo `/reports/account-summary?groupBy=stat&tree=true`: mã cha có mã con phát sinh → dòng nhóm (`is_group`, cộng cả mã con), số hạch toán thẳng vào mã cha
  thành dòng riêng ngay dưới, `level` theo độ sâu. Danh mục: cột "Số chứng từ" (đếm chứng từ, cả chứng từ hàng) thay "Số dòng chứng từ".
- Web: cột Mã thống kê ở bảng dòng hàng (bán, mua, trả lại, kho, chi phí mua) khi đơn vị có mã; báo cáo theo mã thống kê hiện dạng cây (mã cha đậm, mã con
  thụt vào, Tổng cộng chỉ cộng dòng không phải nhóm); sửa tiêu đề cột "Mã mã thống kê".
- Chưa: đơn đặt hàng / báo giá chưa có mã (chuyển sang hoá đơn thì chọn lại).
- Kiểm thử: `dotnet test` 601/601; `npx tsc -b`; live `tests/live/t137.py` mới — đạt; `ui/erp-137-shot.js` — đạt; hồi quy t135, t009, t106, t125, t126.

## 2026-12-11 — Claude — Đánh lại số nhiều tháng một lần
- `POST /voucher-renumber` thêm `to_year` / `to_month` (tối đa 12 tháng): mỗi tháng đánh riêng từ 1, mọi tháng trong khoảng phải chưa khoá; số "đã có" chỉ tính
  chứng từ ngoài khoảng (chứng từ tháng sau mang số tháng trước được đổi trong cùng lần → số đó dùng lại được ngay); bộ đếm từng tháng = số cuối.
- Web: màn Đánh lại số chứng từ có Từ tháng / đến.
- Kiểm thử: `npx tsc -b`; live t136 (thêm bước hai tháng, khoá tháng 2, khoảng sai; bước `ui` chuẩn bị ảnh) — đạt; ui/erp-136-shot.js — đạt.

## 2026-12-11 — Claude — Đánh lại số chứng từ
- `VoucherRenumberEndpoints`: `POST /voucher-renumber` {year, month, types[], include_manual, apply} (quyền ghi sổ), `GET /voucher-renumber/types`.
  Chứng từ của tháng (theo ngày chứng từ), từng loại: xếp ngày chứng từ → số cũ → id, cấp lại tiền tố + yyMM + số thứ tự từ 1; bỏ qua số đã có ở chứng từ
  ngoài phạm vi (tháng khác mang số tháng này). Mặc định giữ số gõ tay (không dạng tiền tố loại + chữ số). Kỳ của tháng hoặc tháng hạch toán của chứng từ
  đổi số đã khoá → chặn. Áp dụng: khoá bộ đếm số + chứng từ (for update), đổi hai bước (`~id` rồi số mới) tránh ràng buộc không trùng; sửa số ở sổ cái,
  sổ kho, yêu cầu phê duyệt; bộ đếm tháng = số cuối; nhật ký `renumber` (số cũ → số mới). Không cần migration.
- Web: Tổng hợp › Chứng từ › Đánh lại số chứng từ (tháng, loại / tất cả, cả số gõ tay, Xem trước → Đánh lại số có xác nhận); sơ đồ quy trình Tổng hợp.
- Chưa: số trong diễn giải / bản in / tệp đã gửi đi giữ số cũ; không đánh lại nhiều tháng một lần.
- Kiểm thử: `dotnet test` 601/601; `npx tsc -b`; live `tests/live/t136.py` mới — đạt; `tests/live/ui/erp-136-shot.js` — đạt; hồi quy t134, t135.

## 2026-12-11 — Claude — Mã thống kê
- 102: `stat_codes` (cây, mã cha để xếp nhóm), `voucher_lines.stat_code_id`, `ledger_entries.stat_code_id` (+ chỉ mục). `StatCodeEndpoints` (danh mục, chặn vòng,
  số dòng đang dùng); `VoucherLineInput` / `NormalizedLine.StatCodeId` → dòng chứng từ, sổ cái (cả hai bên), chi tiết chứng từ, bút toán huỷ, nhập Excel
  chứng từ (cột "Mã thống kê"), kiểm mã thuộc đơn vị. Báo cáo `/reports/account-summary?groupBy=stat` (dòng "(không mã thống kê)").
- Web: danh mục Tổng hợp › Mã thống kê, báo cáo Tổng hợp phát sinh theo mã thống kê, cột Mã thống kê ở bảng dòng phiếu thu / chi / báo có / báo nợ /
  phiếu kế toán (chỉ hiện khi đơn vị có mã), sơ đồ quy trình Tổng hợp.
- Chưa: chứng từ mua bán / kho chưa có mã thống kê; báo cáo không cộng mã cha từ mã con.
- Kiểm thử: `dotnet test` 601/601; `npx tsc -b`; live `tests/live/t135.py` mới — đạt; `tests/live/ui/erp-135-shot.js` — đạt; hồi quy t131, t134.

## 2026-12-11 — Claude — Phê duyệt nhiều cấp dùng chung
- 101: `approval_rules` (đối tượng chứng từ / đề nghị thu chi, loại, ngưỡng số tiền, đang dùng) + `approval_steps` (cấp: một người dùng HOẶC một vai trò);
  `approval_requests` (một lần gửi; `voucher_id` / `cash_request_id`, số tiền gửi, cấp hiện tại / số cấp, chờ / đã duyệt / từ chối / thu hồi) +
  `approval_request_steps` (chụp các cấp lúc gửi) + `approval_actions` (nhật ký). Hàm `approval_rule_for` (khớp loại + số tiền, ngưỡng cao nhất thắng).
  Trigger ràng buộc hoãn tới commit `vouchers_approval_check` (insert / update status, total_amount_vnd): chứng từ khớp quy trình ở trạng thái đã ghi sổ
  phải có lần duyệt xong với số tiền ≥ tổng tiền (hoặc là phiếu lập từ đề nghị thu chi đã duyệt); bỏ qua phiên tính lại giá xuất / tỷ giá ghi sổ;
  lỗi SQLSTATE ER001 → 400 (ErrorMiddleware).
- `ApprovalEndpoints`: `/approval-rules` (quản trị khai), `/approvals?scope=mine|sent|all`, `/approvals/doc`, gửi / duyệt / từ chối (bắt buộc lý do) /
  thu hồi; người gửi không tự duyệt; chỉ người / vai trò của cấp hiện tại duyệt; chứng từ sửa tăng tiền sau khi gửi → không duyệt được; thư báo người duyệt
  cấp kế / người gửi khi xong (khi bật gửi thư; lỗi gửi không chặn). Đề nghị thu / chi: gửi / duyệt / từ chối / huỷ đi theo quy trình khi khớp, không khớp
  → một cấp `cash.approve` như cũ; danh sách đề nghị có cấp đang chờ. Việc cần làm: "N chứng từ / đề nghị đang chờ duyệt".
- Web: `components/ApprovalPanel.tsx` (thanh duyệt trên form chứng từ thường + chứng từ mua bán), `screens/system/ApprovalScreens.tsx`
  (Tổng quan › Phê duyệt chứng từ; Hệ thống › Quy trình phê duyệt), màn chứng từ nhận `drillTo(..., { open: id })`, cột "Đang chờ duyệt" ở Đề nghị thu chi.
- Kiểm thử: `dotnet test` 601/601; `npx tsc -b` sạch; live `tests/live/t134.py` mới (run / ui / clean) — đạt; `tests/live/ui/erp-134-shot.js` (người duyệt cấp 2
  thấy chứng từ, thanh duyệt, quy trình, đề nghị) — đạt; hồi quy t025, t104.
- Lưu ý: vai trò người duyệt cần thêm quyền xem danh mục (`cat.view`) để mở form chứng từ đầy đủ (quyền sẵn có).

## 2026-12-11 — Claude — Sơ đồ quy trình nghiệp vụ ở đầu mỗi phân hệ
- Người dùng giao xem phần mềm tham khảo rồi bổ sung chức năng. Phiên này không mở được phần mềm đó (máy không cài, không có công cụ điều khiển
  màn hình / trình duyệt) → đối chiếu danh mục chức năng hiện có với hiểu biết chung về phần mềm kế toán phổ biến; làm trước phần không đổi CSDL.
- Web: `screens/ProcessFlow.tsx` — `FLOWS` (12 phân hệ + sơ đồ tổng thể): các bước (tiêu đề, gợi ý, các màn), báo cáo, danh mục; ô bấm mở màn,
  màn không có quyền thì mờ; mã màn không còn → bỏ qua + cảnh báo console. Registry: `overview/flow` (Sơ đồ quy trình tổng thể) + `<phân hệ>/flow`
  ("Quy trình <tên phân hệ>", nhóm "Quy trình" đứng đầu menu trái). Biểu tượng `Route`; CSS `.pf-*` (ngang, màn ≤ 900 px xếp dọc).
- Kiểm thử: `npx tsc -b` sạch; `dotnet test` 601/601 (không đổi máy chủ); kiểm 167 mã màn trong sơ đồ đều có trong registry;
  `tests/live/ui/erp-132-shot.js` (12 phân hệ có nhóm Quy trình đứng đầu, đủ bước / ô; bấm ô mở đúng màn; sơ đồ tổng thể dẫn sang sơ đồ phân hệ;
  màn hẹp xếp dọc; không lỗi trang / API) — TẤT CẢ OK.
- Chưa làm (chờ người dùng duyệt vì đổi CSDL / luồng ghi sổ): bộ phê duyệt nhiều cấp dùng chung, mã thống kê trên dòng chứng từ, đánh lại số chứng từ.

## 2026-12-10 — Claude — Hợp nhất: lãi chưa thực hiện trong giao dịch với công ty liên kết
- `Consolidation.AssociateUnrealized` (B01: phần sở hữu × lãi chưa thực hiện trừ 252, LNST 421a theo cuối năm trước / 421b phần còn lại),
  `AssociateUnrealizedPeriod` (B02: giảm chỉ tiêu 24 theo phần tăng trong kỳ). `AssociatesAsync`: lãi chưa thực hiện trong hàng còn tồn mua bán giữa
  công ty liên kết và các đơn vị đang hợp nhất (cả hai chiều, chỉ từ ngày là công ty liên kết) — dùng lại `UnrealizedAsync` (tồn × tỷ lệ lãi gộp người bán).
  Chưa: TSCĐ mua bán với công ty liên kết, thuế hoãn lại phần này.
- Kiểm thử: `dotnet test` 601/601 (+1); t128 thêm M bán L 50 hàng lãi 40%, L còn tồn (lãi 20 tr, phần M 6 tr: 252 330 → 324 tr, chỉ tiêu 24 = 24 tr,
  cân); hồi quy t118, t133.

## 2026-12-10 — Claude — Hợp nhất: thoái vốn mất quyền kiểm soát công ty con
- 100: `consolidation_link_changes.loses_control` (tỷ lệ còn giữ được = 0 khi bán hết; mỗi quan hệ một lần — chỉ mục duy nhất; API kiểm: lần cuối cùng,
  tỷ lệ thấp hơn trước, chỉ quan hệ hợp nhất toàn bộ, không ghi thay đổi từ ngày đó trở đi). `Consolidation.ControlLoss`, `ControlLossGain` (tiền thu −
  phần tài sản thuần bán − LTTM chưa phân bổ tương ứng), `RetainedCarrying` / `RetainedAt` (phần còn giữ: tài sản thuần + LTTM tương ứng; ≥ 20% cộng
  phần sở hữu thay đổi VCSH sau đó), `ControlLossBalance` (B01: khoản đầu tư sổ mẹ 251 / 252 / 253 → 252 liên kết / 253 đầu tư khác, chênh lệch 421a /
  421b), `ControlLossPeriod` (B02: lãi sổ riêng → lãi thoái vốn hợp nhất ở 21 / 22, phần lãi liên kết sau ngày thoái vốn ở 24).
  `/reports/financial-combined` (có loại trừ): B01 từ ngày thoái vốn / B02 kỳ sau — bỏ công ty con cũ khỏi danh sách cộng (cảnh báo); kỳ có ngày thoái vốn —
  cộng kết quả đến hết ngày đó, CĐKKS / phân bổ LTTM đến ngày đó, giao dịch mua bán với đơn vị đó sau ngày thoái vốn không loại trừ, lãi nội bộ cuối kỳ bỏ
  đơn vị đó. Web: ô "Mất quyền kiểm soát" ở hộp Thay đổi tỷ lệ sở hữu.
- Kiểm thử: `dotnet test` 600/600 (+2 `ConsolidationTests`); live `tests/live/t133.py` mới (80% → bán 50% còn 30% liên kết: B01 252 = 360 tr, LNST 260 tr,
  cân; B02 lãi tài chính 200 → 150 tr, phần lãi liên kết 30 tr, CĐKKS 20 tr; B02 6 tháng cuối; ràng buộc khi ghi); hồi quy t129, t118, t128, t054, t049;
  `npx tsc -b`.

## 2026-12-10 — Claude — Nhận dạng chữ trang PDF vector (không có ảnh quét)
- `OcrService.PageImages`: ảnh quét chỉ lấy thẳng khi phủ ≥ 50% trang; trang không có (PDF vector — chữ đổi thành hình, chỉ có logo nhỏ / chữ ký) →
  `RenderPage` dựng trang thành PNG xám 300 dpi bằng PDFium (gói NuGet PDFtoImage 6.0.0 — MIT; libpdfium + libSkiaSharp bản NoDependencies đi kèm
  publish linux-x64, đã kiểm), trang khổ lớn hạ dpi (≤ 12 triệu điểm ảnh), khoá đơn luồng, thiếu thư viện gốc / PDF hỏng → bỏ trang. Dùng chung cho gói
  hoá đơn mua và sao kê PDF ảnh quét.
- Kiểm thử: `dotnet test` 598/598 (+2 `OcrTests`: PDF dựng tại chỗ từ đường viền glyph SkiaSharp — không lớp chữ / không ảnh, có / không logo; trang khổ
  lớn; bài Tesseract đọc được "Ký hiệu: C26TAB Số: 0000777 / Mã số thuế" từ PDF vector); t119 thêm PDF vector (chữ Pillow thành hình chữ nhật) ghép đúng
  hoá đơn 779, số khác không ghép; hồi quy t120 (OCR), t105, t089, t113 (API bình thường).

## 2026-12-10 — Claude — Tệp đính kèm lưu trên kho đối tượng S3
- 099: `attachments.storage` thêm 's3'. `S3Client` (Infrastructure/S3Client.cs): PUT / GET / DELETE / ListObjectsV2, ký AWS SigV4 tự viết (không thêm SDK),
  path-style cho kho tương thích S3, virtual-host cho AWS. `AttachmentStore`: `Mode` db / disk / s3, `External`; khoá {đơn vị}/{sha[:2]}/{sha}; đọc kiểm SHA-256;
  dọn kho liệt kê cả bucket nhưng chỉ xoá khoá đúng dạng của ERP, cũ hơn 1 ngày, không còn dòng attachments; `MoveToStoreAsync` chuyển tệp trong CSDL
  (và trong thư mục khi còn `Attachments:Path`) lên S3. API thêm `/attachments/storage/move-to-store` (giữ `move-to-disk`). Web: màn Dung lượng hiện nơi lưu S3.
  Cấu hình `Attachments__S3__Bucket / Region / AccessKey / SecretKey / ServiceUrl / PathStyle` (deploy/erp.env.example, deploy/README.md).
- Kiểm thử: `dotnet test` 596/596 (+3 `S3SignerTests` theo ví dụ chữ ký của tài liệu AWS); live `tests/live/t132.py` mới với `tests/live/fake_s3.py`
  (máy S3 giả lập kiểm Authorization SigV4 + x-amz-content-sha256: tải lên / về, một bản, hoá đơn mua từ gói, dọn có thời gian chờ + không đụng khoá lạ,
  chuyển tệp từ CSDL và thư mục, đối tượng bị sửa / mất); hồi quy t117 (thư mục), t088, t089, t104, t110, t113, t127 (CSDL); `npx tsc -b`.

## 2026-12-10 — Claude — Hợp nhất: thay đổi tỷ lệ sở hữu (mua thêm / bán bớt, vẫn kiểm soát)
- 098: `consolidation_link_changes` (ngày, tỷ lệ sau, số tiền mua thêm / thu về). `Consolidation.PercentAt`, `CostAt` (giá phí sổ công ty mẹ + lãi / lỗ
  sổ riêng mỗi lần bán bớt), `EliminateSubsidiaryStepped` (B01: bỏ giá phí hiện tại + VCSH con, CĐKKS theo tỷ lệ tại ngày, LTTM giữ từ lần mua kiểm
  soát, LNST nhận phần để cân — gồm chênh lệch mua thêm / bán bớt; 421a / 421b theo cuối năm trước), `SubsidiaryPeriodStepped` (B02: CĐKKS theo từng đoạn
  giữa các lần thay đổi, loại lãi / lỗ sổ riêng công ty mẹ khi bán bớt khỏi 21 / 22). Giá phí: TK 221 tại ngày (hoặc khai báo + các lần thay đổi);
  `Attributions` theo tỷ lệ tại ngày báo cáo. API /consolidation-links/{id}/changes. Web: nút Thay đổi tỷ lệ sở hữu ở danh mục quan hệ hợp nhất.
- Kiểm thử: `dotnet test` 593/593 (+2); t129 thêm mua thêm 20% C (LNST mẹ 40 tr, CĐKKS 190 tr, cân, B02 62 không đổi); hồi quy t118, t128, t054;
  ui/erp-127-shot.js; `npx tsc -b`.

## 2026-12-10 — Claude — Hạn dùng theo lô cho mặt hàng không đích danh
- Bỏ ràng buộc "theo dõi hạn dùng cần đích danh". Mặt hàng nhập trước xuất trước / bình quân: nhập vẫn ghi số lô + hạn dùng; lô còn tồn suy theo nhập trước
  xuất trước trên toàn đơn vị (`Domain/LotExpiryRules.FifoRemaining` — tồn hiện có gán cho các lần nhập mới nhất trở về trước), cột kho "Mọi kho", lọc theo
  kho chỉ còn mặt hàng đích danh. Báo cáo tồn theo lô / hạn dùng + việc cần làm dùng chung (`ExpiryLotsAsync`). Chọn lô / chặn bán lô hết hạn: chỉ đích danh.
- Kiểm thử: `dotnet test` 591/591 (+1 LotExpiryTests); t125 sửa (bình quân nay được phép) + bước mặt hàng bình quân (còn 8 thuộc lô mới nhất).

## 2026-12-10 — Claude — Mẫu in chứng từ song ngữ / 2 liên
- `VoucherPrint.Voucher(d, bilingual, copies)`: song ngữ Việt – Anh (tiêu đề, nhãn, chức danh ký, thêm "In words" — `EnglishAmount` VND / USD / EUR…),
  2 liên (mỗi liên một trang, "Liên 1: Lưu" / "Liên 2: Giao người nộp / nhận"); phiếu ngoại tệ vốn đã in nguyên tệ + tỷ giá. /vouchers/{id}/pdf và
  /vouchers/pdf-batch nhận bilingual, copies. Web: danh sách chứng từ menu "In song ngữ", "In 2 liên"; In nhiều chứng từ có hai tuỳ chọn.
- Kiểm thử: `dotnet test` 590/590 (+5 VoucherPrintVariantTests — số trang, nhãn liên, chữ tiếng Anh); t130 thêm gọi in thật; `npx tsc -b`.

## 2026-12-10 — Claude — Kế hoạch / ngân sách theo khoản mục phí
- Ngân sách cấp đơn vị đã có (budgets / budget_lines theo TK × tháng, vụ việc tuỳ chọn). 097: `budget_lines.expense_item_id`; lưu / đọc / trùng theo
  (TK, vụ việc, khoản mục); so sánh thực hiện lọc khoản mục (gồm khoản mục con). Web: cột Khoản mục phí ở lập ngân sách / so sánh; Tổng hợp › nhóm
  "Kế hoạch" (Kế hoạch, ngân sách; So sánh kế hoạch – thực hiện) — cùng màn với phân hệ Dự án.
- Kiểm thử: t131 thêm bước kế hoạch theo khoản mục phí (clean xoá ngân sách, chỉ bỏ tệp trạng thái khi đã xoá đơn vị); `npx tsc -b`.

## 2026-12-10 — Claude — Quản trị phí: khoản mục phí
- 096: `expense_items` (cây, chặn vòng), `voucher_lines.expense_item_id`, `ledger_entries.expense_item_id` (WriteLedger chép từ dòng). `VoucherLineInput` /
  `NormalizedLine.ExpenseItemId`; kiểm thuộc đơn vị; bút toán huỷ giữ khoản mục; nhập Excel chứng từ cột "Mã khoản mục phí" (cột cuối).
  `ExpenseItemEndpoints`: danh mục (SimpleCrud) + /reports/expense-items (phát sinh Nợ − Có TK 6, 8 theo khoản mục × tháng, cha cộng con, chưa gắn).
- Web: Tổng hợp › Khoản mục phí, Chi phí theo khoản mục phí; dòng chứng từ thu / chi / phiếu kế toán có ô Khoản mục phí ở dòng TK chi phí (6xx / 8xx).
- Sửa kèm (commit riêng): tệp mẫu nhập hoá đơn / phiếu kho Excel lệch cột từ C5 (chèn cột giữa) → cột mới xuống cuối; t074 kiểm dòng ví dụ đúng cột.
  Nhập chứng từ thu / chi: cột Mã khoản mục phí đặt cuối từ đầu (t057 bắt được lần chèn giữa).
- Kiểm thử: t131 (mới); hồi quy t057, t082, t084, t085, t090, t101, t107, t112, t062, t074, t108, t124, t125; ui/erp-131-shot.js; `npx tsc -b`.

## 2026-12-10 — Claude — Sổ chữ T của một tài khoản
- Rà menu theo ảnh tham khảo (người dùng muốn đủ chức năng trước khi thử toàn bộ / đưa lên): thiếu sổ chữ T, quản trị phí (khoản mục phí), ngân sách cấp
  đơn vị, mẫu in song ngữ / 2 liên; lưu mẫu điều kiện lọc đã có; tờ khai TNCN 05/KK, 05/QTT thuộc HRM (thu nhập theo người lao động).
- `/reports/t-account` (TK gồm TK con): số dư đầu, bên Nợ / Có gộp theo TK đối ứng (chi tiết / cấp 3 / 4 số), số chứng từ, đánh dấu đối ứng nội bộ; số dư cuối.
  Web: Tổng hợp › Sổ chữ T của một tài khoản; bảng cân đối phát sinh có menu "Xem sổ chữ T".
- Kiểm thử: t130 (mới, chỉ đọc đơn vị 1 — khớp bảng cân đối phát sinh TK 111 / 131 / 511); ui/erp-130-shot.js; `npx tsc -b`.

## 2026-12-10 — Claude — Hợp nhất nhiều cấp (mẹ → con → cháu)
- `Consolidation.EliminateSubsidiary(..., attribution)` / `SubsidiaryPeriod(..., attribution)`: phần LNST công ty mẹ trực tiếp hưởng (sau ngày mua, phân bổ LTTM, lãi mua
  rẻ) chia: công ty mẹ cao nhất = × tích tỷ lệ sở hữu các cấp trên (421), phần còn lại vào CĐKKS (429); B02 62 theo tỷ lệ sở hữu hiệu quả.
  `FinancialCombinedEndpoints.Attributions` đi ngược chuỗi quan hệ hợp nhất toàn bộ (tối đa 10 cấp, chặn vòng).
- Kiểm thử: `dotnet test` 585/585 (+1); t129 (mới — A 80% B, B 60% C: LNST mẹ 48 tr, CĐKKS 272 tr, B02 62 = 52 tr, cân); hồi quy t118, t128, t054.

## 2026-12-10 — Claude — Chạy lại toàn bộ kịch bản live
- 122 kịch bản: 107 đạt ngay; 8 bỏ qua có chủ đích lúc đầu (thư, lưu ra thư mục, t009_old cổng cũ, t116 cách chạy khác) — chạy riêng sau: thư t014, t015,
  t022, t027, t070, t071, t083, t094 đạt (máy nhận thư cần thư mục có sẵn; t014 cần API chạy với ERP_TEST_SMTP_PW), t117 đạt (API lưu ra thư mục).
- Sửa kịch bản cũ: t071 ghi cứng ngày 09/12 → ngày chạy; bước "job nền tự gửi" chỉ thử trong khung 5–12 giờ (đúng thiết kế gửi buổi sáng), ngoài khung in SKIP.
  t014 thêm ghi chú cách chạy.
- Không chạy được trên máy này: t017, t021, t023 (gọi API HRM — repo khác, không chạy ở đây).

## 2026-12-10 — Claude — Khuyến mại cho chứng từ ngoại tệ
- /promotions/apply nhận currency + rate: đơn giá × tỷ giá để xét điều kiện tối thiểu / tính giảm tiền (VND), số giảm đổi lại nguyên tệ theo số lẻ loại tiền.
  Web: nút Áp khuyến mại cả hoá đơn bán / đơn hàng ngoại tệ (truyền loại tiền, tỷ giá).
- Kiểm thử: t126 thêm bước USD; `npx tsc -b`.

## 2026-12-10 — Claude — Hợp nhất: công ty liên kết theo phương pháp vốn chủ sở hữu
- 095: `consolidation_links.method` ('full' / 'equity'). `Consolidation.EquityPickup` (B01: 252 + phần sở hữu thay đổi VCSH công ty liên kết sau ngày mua,
  421a / 421b theo năm), `EquityPickupPeriod` (B02 chỉ tiêu 24 mới = phần sở hữu × LNST liên kết từ ngày mua); `ConsolidatedTemplate` thêm 24 vào 30.
  `FinancialCombinedEndpoints.AssociatesAsync`: chỉ cần chọn công ty mẹ (công ty liên kết đọc thẳng sổ, chọn cả liên kết → cảnh báo), giá phí: khai báo hoặc
  TK 222 theo đối tượng có MST công ty liên kết; `LinksAsync` (hợp nhất toàn bộ) chỉ lấy method = 'full'. Web: ô / cột Cách hợp nhất.
- Kiểm thử: `dotnet test` 584/584 (+1; AdvanceTests.Settlement_pdf_shows_sections chập chờn lần đầu — chạy lại đạt); t128 (mới); hồi quy t118, t054, t049;
  ui/erp-127-shot.js; `npx tsc -b`.

## 2026-12-10 — Claude — Khuyến mại trên đơn đặt hàng / báo giá
- 094: `order_lines.promotion_id`. `OrderLineInput.PromotionId` (đơn bán / báo giá; kiểm thuộc đơn vị), đọc lại có promotion_code. Web: hàm dùng chung
  `trade/promotions.ts` (hoá đơn bán + đơn hàng), nút Áp khuyến mại ở đơn đặt hàng / báo giá VND; báo giá → đơn và đơn → hoá đơn bán mang theo chương trình.
- Kiểm thử: t126 thêm bước đơn đặt hàng (và clean xoá đơn hàng); hồi quy 9 kịch bản đơn hàng (t009_old cổng 5191 cũ); ui/erp-126-shot.js thêm đơn hàng;
  `npx tsc -b`.

## 2026-12-10 — Claude — Nhập Excel hoá đơn mua: dòng chi phí theo loại tiền hoá đơn
- Cột mới "Chi phí theo loại tiền HĐ" (x): dòng chi phí mua của hoá đơn mua ngoại tệ ghi theo nguyên tệ (`TradeImport.Row.CostInCurrency` →
  `TradeCostInput.InCurrency`); hoá đơn VND đánh dấu → lỗi dòng; chi phí VND vẫn không có số lẻ.
- Kiểm thử: t124 thêm bước nhập Excel; hồi quy t108, t062, t074; `dotnet test` 583/583.

## 2026-12-10 — Claude — B03 gián tiếp hợp nhất có loại trừ
- `FinancialCombinedEndpoints.IndirectAsync`: phần II, III (cùng mã B03 trực tiếp) lấy loại trừ dòng tiền nội bộ của B03 trực tiếp; phần I: 01 bớt thay đổi lãi
  nội bộ chưa thực hiện (tồn kho + tài sản), phân bổ LTTM, cộng lãi mua rẻ; 02 bớt khấu hao trên lãi nội bộ, cộng phân bổ LTTM; 07 phần lãi nội bộ tài sản /
  lãi mua rẻ; 10 tồn kho; 09 / 11 thay đổi phần loại trừ phải thu / phải trả nội bộ; 16 nhận phần chênh → 20 khớp loại trừ dòng tiền kinh doanh nội bộ.
  `BalanceRowsAsync` / `BalanceElims` tách ra dùng chung với B01.
- Kiểm thử: t118 thêm B03I (20 / 30 / 40 khớp B03 trực tiếp, 01 = loại trừ lợi nhuận trước thuế B02, tiền cuối kỳ không đổi); t054 sửa kỳ vọng (trước: báo
  chưa loại trừ).

## 2026-12-10 — Claude — Dự báo dòng tiền: thuế ước tính theo mùa vụ / xu hướng
- `TaxForecast.Estimate`: kỳ đang mở / kỳ sau có số cùng kỳ năm trước và đủ 3 kỳ gần nhất cùng 3 kỳ tương ứng năm trước → cùng kỳ năm trước × xu hướng
  (tổng 3 kỳ gần nhất / tổng năm trước, giới hạn 50–200%); thiếu dữ liệu năm trước → bình quân 3 kỳ như cũ. `LastYear`, `Trend`.
- Không tách tính lại tỷ giá ghi sổ theo tháng (chỉ chứng từ ngoại tệ — nhanh; xem trước dùng savepoint, xoá dấu theo loại tiền — tách rủi ro, lợi ít).
- Kiểm thử: `dotnet test` 583/583 (+1 TaxForecastTests); hồi quy dự báo t046, t050, t051, t052, t096, t111, t114.

## 2026-12-10 — Claude — Tệp đính kèm dự án, vụ việc, hợp đồng
- 093: `attachments.job_id` (xoá dự án xoá tệp), ràng buộc một chủ thêm job. `AttachmentOwners.Job` (quyền danh mục) — đường dẫn /jobs/{id}/attachments,
  màn dung lượng tệp tự có loại mới; danh sách dự án trả file_count. Web: danh mục Dự án, vụ việc, hợp đồng có cột Tệp + khung tệp.
- Kiểm thử: t127 (mới); hồi quy t088, t104, t117 (API chạy lưu ra thư mục); `npx tsc -b`.

## 2026-12-10 — Claude — C7: hợp nhất đầy đủ công ty con
- Người dùng giao làm C7. 092: `consolidation_links` (công ty mẹ, công ty con duy nhất, tỷ lệ sở hữu, ngày mua, giá phí — trống = số dư 221, VCSH tại
  ngày mua — trống = B01 công ty con tại ngày mua, số năm phân bổ LTTM ≤ 10). API /consolidation-links (xem: report.view; sửa: sys.admin).
- `Consolidation.EliminateSubsidiary` (B01): bỏ 251 và toàn bộ VCSH công ty con; phần mẹ trong thay đổi VCSH sau ngày mua vào 421a (đến cuối năm trước) /
  421b (năm nay); lợi ích CĐKKS 429 = VCSH con − phần mẹ; LTTM 269 sau phân bổ (đường thẳng theo tháng từ tháng sau tháng mua; năm trước 421a, năm nay
  421b); mua giá rẻ: lãi vào LNST năm mua. Làm tròn theo phần mẹ để B01 luôn cân. `SubsidiaryPeriod` (B02): 62 = phần CĐKKS trong LNST con, 26 +
  phân bổ LTTM trong kỳ, 31 + lãi mua giá rẻ (mua trong kỳ). `ConsolidatedTemplate`: B01 thêm 269 (vào 260), 429 (vào 410); B02 thêm 61 = 60 − 62, 62.
  Cặp đã khai báo không loại giản lược đầu tư – vốn góp nữa.
- Lãi nội bộ chưa thực hiện cuối năm trước (tồn kho + tài sản − thuế hoãn lại) chuyển từ 421b sang 421a (trước đây cả vào 421b).
- Web: Tổng hợp › Công ty mẹ – công ty con (hợp nhất); nhãn loại trừ mới ở BCTC tổng hợp.
- Kiểm thử: `dotnet test` 582/582 (+4 ConsolidationTests); t118 thêm bước hợp nhất 80% (B01 cân, LTTM, CĐKKS, B02 61 / 62, phân bổ LTTM); hồi quy t049,
  t054; ui/erp-127-shot.js; `npx tsc -b`.

## 2026-12-10 — Claude — C6: chương trình khuyến mại
- Người dùng giao làm C6. 091: `promotions` (ngày, nhóm khách, mặt hàng / nhóm hàng mua, số lượng / tiền tối thiểu, loại: chiết khấu % / giảm tiền /
  tặng hàng mua mỗi N tặng M) + `trade_lines.promotion_id`.
- `Domain/PromotionRules.Apply`: chương trình giảm lợi nhất trước (bằng nhau: phạm vi hẹp trước), mỗi dòng một chương trình giảm, giảm tiền chia theo tiền
  hàng; tặng hàng cộng dồn; dòng giá 0 không xét. `PromotionEndpoints`: danh mục (SimpleCrud, kiểm khai báo), /promotions/apply, /reports/promotion-sales.
  Hoá đơn bán lưu promotion_id (kiểm thuộc đơn vị); hàng tặng là dòng giá 0 → không doanh thu / thuế, giá vốn vào 632 (khuyến mại có điều kiện mua).
- Web: Bán hàng › Chương trình khuyến mại, Doanh số theo chương trình khuyến mại; hoá đơn bán VND nút Áp khuyến mại (bỏ ưu đãi cũ, điền chiết khấu, thêm
  dòng tặng), dòng có ghi chú KM.
- Kiểm thử: `dotnet test` 578/578 (+8 PromotionTests); t126 (mới); hồi quy t009, t010, t024, t032, t058, t059, t092, t114, t125; ui/erp-126-shot.js
  (erp-125 sửa mô tả); `npx tsc -b`.

## 2026-12-10 — Claude — C5: hạn dùng theo lô
- Người dùng giao làm C5. 090: `items.track_expiry`, `trade_lines.lot_no / expiry_date`, `item_openings.expiry_date`, `company_settings.expiry_warn_days`.
- Mặt hàng theo dõi hạn dùng bắt buộc tính giá đích danh (lô = dòng nhập, xuất chọn lô). `TradeService.LotExpiryAsync`: MH / NK bắt buộc hạn dùng
  (số lô tuỳ chọn); TL không ghi thì lấy theo lô đã bán; HD không xuất lô hết hạn tại ngày ghi sổ (XK huỷ, TM, CK vẫn được). `LotsAsync` xếp theo hạn
  dùng sớm nhất (FEFO) → gợi ý lô trên chứng từ, tự chia lô khi nhập Excel / lệnh lắp ráp theo FEFO. Tồn đầu kỳ (tay + Excel) có Hạn dùng (bắt buộc với
  mặt hàng theo dõi). Nhập Excel chứng từ: MH / NK cột Lô = số lô nhập, cột Hạn dùng mới; danh mục mặt hàng cột Theo dõi hạn dùng.
- Báo cáo `/inventory/lot-expiry` (`ExpiryLotsAsync`: tồn theo lô × kho, giá trị theo giá nhập lô) + Việc cần làm `lot-expiry` (hết hạn: mức cao).
- Web: form mặt hàng ô Theo dõi hạn dùng; chứng từ nhập ô Số lô + Hạn dùng, chọn lô xuất hiện HSD / HẾT HẠN; Kho › Tồn kho theo lô, hạn dùng;
  tồn đầu kỳ cột / ô Hạn dùng; Tuỳ chọn: số ngày báo trước.
- Kiểm thử: `dotnet test` 570/570 (TradeImportTests sửa theo quy tắc mới: NK được ghi số lô); t125 (mới); hồi quy 26 kịch bản lô đích danh /
  tồn đầu kỳ / nhập Excel (t009_old cổng 5191 cũ — không dùng); ui/erp-125-shot.js; `npx tsc -b`.

## 2026-12-10 — Claude — Chi phí trên hoá đơn mua ngoại tệ nhập theo loại tiền hoá đơn
- Người dùng giao tự quyết: mỗi dòng chi phí của hoá đơn mua ngoại tệ chọn VND hoặc loại tiền hoá đơn (cước nước ngoài thường USD, bốc xếp trong
  nước VND). `TradeCostInput.InCurrency`; dòng theo nguyên tệ lưu `trade_costs.amount_fc`, VND = nguyên tệ × tỷ giá hoá đơn, bút toán Có TK chi phí mang
  nguyên tệ (công nợ 331 của nhà cung cấp dịch vụ theo USD) — dùng lại đường của chứng từ CP ngoại tệ (081). Không cần migration.
- Web: hoá đơn mua ngoại tệ có cột Loại tiền ở bảng chi phí, gợi ý VND quy đổi, tổng chi phí VND quy đổi.
- Kiểm thử: t124 (mới); hồi quy t106, t100, t008, t074, t079, t108, t062, t009; `npx tsc -b`.

## 2026-12-10 — Claude — Lệnh chi ngân hàng pain.001 + tự khớp sao kê theo EndToEndId
- Người dùng giao tự quyết: chuẩn ISO 20022 pain.001.001.03 (không theo mẫu riêng một ngân hàng).
- 089: `payment_orders` (MsgId, ngày chi, tổng, XML đã xuất) + `payment_order_items` (chứng từ, EndToEndId = số chứng từ);
  `bank_statement_lines.client_reference` (camt EndToEndId / MT940 tham chiếu khách hàng / cột Số tham chiếu Excel — trước đây mất khi có AcctSvcrRef).
- `Domain/Pain001`: XML đúng thứ tự phần tử theo lược đồ, tên / nội dung bỏ dấu + bộ ký tự SWIFT, số tài khoản chỉ chữ số, số lẻ theo loại tiền,
  `Problem` chặn (thiếu số TK / ngân hàng người nhận, số lẻ). `PaymentOrderEndpoints`: /payment-orders/candidates (chứng từ ghi tài khoản ngân hàng,
  Có TK tiền gửi, cùng loại tiền), /export (lưu + trả tệp), danh sách (số giao dịch đã khớp sao kê), /{id}/xml tải lại.
- `BankRecon.AutoMatch(..., refs)`: lượt đầu khớp EndToEndId + cùng số tiền (lệch ngày ≤ 60), rồi mới theo ngày; sổ lấy rộng 60 ngày trước sao kê.
- Web: Tiền › Lệnh chi ngân hàng (tệp pain.001) — chọn chứng từ, cột Kiểm tra, hỏi khi xuất lại, lịch sử + tải lại.
- Kiểm thử: `dotnet test` 570/570 (+7 Pain001Tests); t123 (mới); hồi quy t055, t067, t081, t095, t103, t109, t120; ui/erp-123-shot.js; `npx tsc -b`.

## 2026-12-10 — Claude — Nhắc khoản khách trả trước (dư Có 131)
- Người dùng giao tự quyết: nhắc NỘI BỘ (Việc cần làm + email tóm tắt buổi sáng — dùng chung danh sách việc), không gửi thư cho khách.
- 088: `company_settings.customer_prepay_days` (mặc định 30) — `CompanySettings.PrepayDaysFor(account)` (131 → hạn khách trả trước, còn lại → trả trước
  NCC) dùng ở `DebtEndpoints.AgingAsync` (chi tiết nhận trước theo chứng từ thu, gán lần thu mới nhất trước) và `prepay_days` của /reports/debt-aging.
  Việc cần làm `customer-prepay-overdue` (nhắc dịch vụ thu tiền trước phải lập hoá đơn khi thu). `/ap/prepayment-due` nhận cả chứng từ thu có Có 131.
- Web: Tuỳ chọn đơn vị thêm ô số ngày; chi tiết tuổi nợ phải thu hiện bảng "Khách đã trả trước chưa giao hàng / xuất hoá đơn" + Đặt hạn.
- Kiểm thử: t122 (mới); hồi quy t020, t061, t063, t068, t069, t090, t102, t107, t112; `npx tsc -b`.

## 2026-12-10 — Claude — TNDN tạm nộp tối thiểu 80% (tiền chậm nộp phần thiếu)
- Người dùng giao tự quyết: áp quy định hiện hành (NĐ 126/2020 sửa bởi NĐ 91/2022) — tổng tạm nộp 4 quý ≥ 80% số quyết toán năm; phần thiếu tính
  tiền chậm nộp từ ngày tiếp theo hạn tạm nộp quý 4 (30/01) đến ngày liền kề trước ngày nộp.
- 087: `company_settings.cit_prepay_min_percent` (mặc định 80, 0–100) — Hệ thống › Tuỳ chọn. `TaxDebtRules.CitPrepayShortfall` (số quý ghi nhận vs
  tỷ lệ × (quý + chênh lệch quyết toán), tối đa bằng chênh lệch), `CitQ4Due`. Theo dõi nộp thuế: khoản "Quyết toán năm" tách "— tạm nộp thiếu (dưới 80%)"
  hạn 30/01 (lùi ngày nghỉ) + phần còn lại hạn 31/03. 03/TNDN chỉ tiêu H / I theo (100 − tỷ lệ)%.
- Kiểm thử: `dotnet test` 563/563 (+7 TaxDebtRulesTests); t121 (mới) — 3 quý × 10 tr, quyết toán +70 tr: thiếu 50 tr hạn 01/02/2027, chậm 57 ngày
  855.000; đổi 75% → 45 tr, H = 25%; hồi quy t041, t042, t044, t052, t075–t078, t096; `npx tsc -b`.

## 2026-12-10 — Claude — Hợp nhất: khấu hao trên lãi nội bộ trong TSCĐ, thuế TNDN hoãn lại
- `Consolidation.AssetProfits`: lãi nội bộ trong tài sản theo từng thẻ TSCĐ liên kết chứng từ mua nội bộ (`fixed_assets.increase_voucher_id`): lãi của
  chứng từ chia theo nguyên giá / giá trị mua; phần đã khấu hao = lãi × hao mòn luỹ kế / nguyên giá (hao mòn đầu + `depreciation_lines` đến tháng);
  tài sản đã giảm → lãi đã thực hiện; phần chưa liên kết thẻ / XDCB không khấu hao (ghi chú). `EliminateAssetProfits` (B01: nguyên giá theo TK — 211 222,
  213 228, 217 231, 241 242; hao mòn 223 / 229 / 232 +; LNST − phần còn lại — trước luôn ghi 222, không trừ khấu hao), `AssetDepreciationInPeriod`
  (B02: khấu hao phần lãi trong kỳ giảm chi phí theo TK chi phí khấu hao 627 → 11, 641 → 25, 642 / khác → 26; tài sản giảm trong kỳ: phần lãi còn lại
  giảm 32), `UnrealizedByHolder` + `DeferredTax` (thuế suất TNDN của đơn vị đang giữ hàng / tài sản — Tham số): B01 262 +, 421b +; B02 52 − (tăng trong kỳ).
- Web: nhãn loại trừ mới (khấu hao trên lãi nội bộ, lãi thực hiện khi giảm tài sản, thuế hoãn lại).
- Kiểm thử: `dotnet test` 556/556 (+6 ConsolidationTests); t118 sửa số theo thuế hoãn lại + thêm bước thẻ TSCĐ liên kết hoá đơn mua, khấu hao tháng 4–12:
  B01 hao mòn +11,25 tr, thuế hoãn lại 10,15 tr, cân; B02 cả năm / quý 4, LNST B02 = B01; hồi quy t049, t054; `npx tsc -b`.

## 2026-12-10 — Claude — Tính lại giá xuất mỗi tháng một giao dịch (khoá ngắn lại)
- `RecalcLock.AcquireSessionAsync`: khoá advisory theo phiên kết nối (`pg_try_advisory_lock`; phiên tính khác đang giữ → 409; chỉ có giao dịch lưu chứng
  từ giữ khoá chia sẻ → chờ), Dispose mở khoá (cả khi lỗi). `TradeService.RecalcCostAsync`: giữ khoá phiên suốt các tháng, mỗi tháng một giao dịch
  (đọc `conc_seq`, `erp.cost_recalc`, tính tháng, cập nhật `cost_recalc_state` bằng `DirtyAfterRecalc(dirty, m, monthEnd)` + `WithConcurrent`, commit);
  `changed_from` trả về = ngày đổi sớm nhất qua các tháng; nhật ký ghi một lần cuối phiên. Khoá dòng chứng từ chỉ giữ trong tháng đang tính; lỗi giữa
  chừng (kỳ khoá sổ) giữ kết quả các tháng đã xong, dấu "cần tính lại" chỉ còn từ tháng lỗi.
- t115 sửa kỳ vọng + thêm bước: HĐ tháng đang tính → 409 sau 3 s; HĐ tháng đã tính xong → sửa được ngay, dấu lùi về ngày HĐ đó, kết quả báo `changed_from`;
  khoá sổ tháng 03 rồi tính 01–03 → lỗi, dấu còn từ 01/03; mở sổ tính tiếp được ngay (khoá phiên đã mở).
- Đối chiếu erp_load tháng 12/2025: mã băm sổ cái / kho / giá vốn giữ nguyên (46030bab…), 22,7 s.
- Kiểm thử: `dotnet test` 550/550; hồi quy t009, t010, t013, t058, t072, t084, t087, t091, t097, t115 đạt.

## 2026-12-10 — Claude — Tính lại giá xuất: bỏ qua chứng từ không đổi + đọc tham số một lần (B1 còn)
- `TradeService.RebuildAsync` (recalc): chụp giá trị dòng hàng (`LineSnapshot`), savepoint trước khi xoá phần sinh tự động; tính xong mọi giá trị ghi vào dòng
  (tiền hàng, chiết khấu, thuế, đơn giá / giá vốn, TK, VND, chi phí phân bổ, số đã xuất / trả lại / chi phí vào giá vốn) giống hệt → rollback savepoint, bỏ
  qua ghi lại; chứng từ ngoại tệ khi dùng tỷ giá ghi sổ luôn ghi lại. `RecalcCache` (cách tính theo kho, chế độ tỷ giá, số lẻ loại tiền, mọi mặt hàng) đọc một
  lần ở `RecalcCostAsync`; `LoadHeader(failFast: false)` khi tính lại (bỏ lượt kiểm khoá); không đọc cặp kho cũ khi tính lại.
- Đối chiếu erp_load tháng 12/2025 (script tạm: bản cũ / mới build riêng, mã băm sổ cái + kho + giá vốn từ 01/11): không đổi A = B; thêm hoá đơn mua lùi ngày
  01/12 (40 mặt hàng): bản mới = bản cũ; xoá hoá đơn thử → về A. Thời gian 42 → 22 s (không đổi), 44 → 33 s (có đổi). docs/KIEM_THU_TAI.md.
- Kiểm thử: `dotnet test` 550/550; hồi quy t009, t010, t013, t058, t072, t084, t087, t091, t097, t115 đạt (t009_old gọi cổng 5191 cũ — không dùng).

## 2026-12-10 — Claude — Danh sách chứng từ phân trang phía máy chủ
- `GridQuery`: `DictColumns` (dòng Dapper động: tiền / ngày / số / nhãn), `VoucherStatus`, `Apply(..., focus)` + `GridPage.Page`.
- `VoucherEndpoints` / `TradeEndpoints` GET "" : có page → đường nhanh SQL (không lọc / sắp xếp / focus: count + sum tiền + offset / limit) hoặc đọc cả tập
  (≤ 300.000) + `Apply`; `focus` = id chứng từ → trang chứa nó; kiểu cũ giữ 10.000 + X-Truncated.
- Web: DataGrid remote `reset` (đổi mới về trang đầu) + nhận `page` máy chủ trả; VoucherScreen, TradeScreen dùng remote — `load(selectId)` giữ trang, focus chứng
  từ vừa lưu / drill `select`; đổi loại / ngày / trạng thái về trang đầu.
- Kiểm thử: `dotnet test` 550/550; `npx tsc -b` sạch; live `tests/live/t116.py` thêm (ghép trang = kiểu cũ, tổng, lọc nhãn trạng thái, focus) đạt; giao diện
  `tests/live/ui/erp-122-shot.js` (HĐ bán: sang trang, chọn dòng hiện chi tiết, mở thẳng chứng từ ở trang sau; phiếu thu) đạt; hồi quy t088, t089, t009 đạt.
  Đo erp_load: docs/KIEM_THU_TAI.md.

## 2026-12-10 — Claude — Sửa 5 kịch bản live cũ hỏng
- t061: tháng nhắc khoá sổ tính theo ngày chạy (trước ngày 10: tháng trước nữa), phiếu chi thử đặt trong tháng đó, khoá sau khi lập kỳ định kỳ.
- t063, t068, t069: "hôm nay" ghi cứng 09/12 (mẫu ngày 9, mốc hôm qua 08/12, hạn +30 = 08/01/2027) → hằng D / TODAY / YDAY / DUE30 theo ngày chạy (chạy trong
  tháng 12/2026). t024: kỳ vọng `adding` 10 tr (chỉ phần tăng) là của cách tính trước khi hạn mức tính đơn đang mở — nay kiểm không tính trùng (adding 60 tr,
  open_orders 0, after = dư nợ + 60 tr). Không đổi mã phần mềm. Cả 5 kịch bản đạt.

## 2026-12-10 — Claude — Tối ưu tuổi nợ (AgingAsync)
- `DebtEndpoints.AgingAsync`: `ledger.ToLookup(PartnerId)` thay `ledger.Where(l => l.PartnerId == pid)` trong vòng lặp đối tượng (O(đối tượng × chứng từ)).
  Truy vấn gom nhóm giữ nguyên (thử gom theo (đối tượng, chứng từ) rồi nối vouchers: chậm hơn 300 / 210 ms).
- Đo (erp_load): tuổi nợ 131 817 → 427 ms, theo dõi thanh toán HĐ 1.140 → 514 ms; nhiều người dùng 22 → 42 thao tác / giây, tuổi nợ khi 50 người 8 → 1,9 s
  (docs/KIEM_THU_TAI.md).
- Hồi quy (các màn dùng AgingAsync): t020, t029, t046, t047, t050–t053, t085, t086, t090, t093, t096, t099, t102, t107, t111, t112, t114 đạt. t027, t071, t083,
  t094 cần máy nhận thư giả. t024, t061, t063, t068, t069 hỏng cả khi bỏ thay đổi này (đã thử) — phụ thuộc ngày chạy, cần rà riêng (ghi TODO_AI).

## 2026-12-10 — Claude — Đo nhiều người dùng đồng thời (B1 còn) + trang sổ chi tiết bằng SQL
- `tests/load/concurrent.py` mới: N luồng × kết nối riêng, 55 % xem nhẹ / 15 % báo cáo nặng / 30 % lưu chứng từ ("CONC", xoá sau mỗi mức), p50 / p95 / max theo loại,
  thao tác / giây, lỗi → out/concurrent-<label>.json.
- Lần đầu (10 / 25 / 50 người): 0 lỗi, ~14 thao tác / giây; trang sổ 131 năm 1,2 / 3,5 / 8,5 s (API đọc cả sổ mỗi trang); pool Npgsql 100 = max_connections →
  CSDL hết chỗ kết nối.
- `ReportEndpoints` account-ledger: có page, không lọc / sắp xếp → đếm + tổng bằng SQL, trang bằng `offset / limit` với số dư luỹ kế `sum() over (...)` (cùng thứ tự
  sắp xếp cũ), dòng đầu kỳ ở trang 0. Lần hai (pool 50): ~22 thao tác / giây, trang sổ 131: 0,43 / 1,5 / 2,4 s. deploy/erp.env.example `Maximum Pool Size=50`.
- Kiểm thử: `dotnet test` 550/550; live `tests/live/t116.py` (ghép trang = kiểu cũ, số dư luỹ kế) + `tests/live/ui/erp-116-shot.js` đạt. Kết quả đo: docs/KIEM_THU_TAI.md.
  Đã dọn chứng từ CONC trong erp_load.

## 2026-12-10 — Claude — Phân trang phía máy chủ: theo dõi thanh toán HĐ, chứng từ bất thường
- `DebtSettlementEndpoints` /reports/invoice-payments: dòng kiểu `PayRow` (JSON không đổi), `PayColumns` (tình trạng lọc theo nhãn tiếng Việt), có page → trang.
  `AnomalyEndpoints` /reports/voucher-anomalies: tham số `rule`, có page → trang + `all` + `summary` trên toàn bộ.
- Web: `useRemoteGrid().run(p?)`; InvoicePaymentScreen, AnomalyScreen dùng remote (chọn dấu hiệu = tải lại theo rule).
- Kiểm thử: `dotnet test` 550/550; `npx tsc -b` sạch; live `tests/live/t116.py` thêm (ghép trang = kiểu cũ, tổng còn nợ, lọc nhãn tình trạng, đếm dấu hiệu, chọn
  dấu hiệu) đạt; giao diện `tests/live/ui/erp-121-shot.js` (cỡ trang 2: trang 2, tổng giữ nguyên; chọn dấu hiệu) đạt; hồi quy t038 đạt. t022 cần máy nhận thư
  giả (không chạy); t039 hỏng ở "lịch theo quý" đếm 10 mục — lịch thuế nay nhiều mục hơn (các loại thuế thêm sau ngày viết kịch bản), không liên quan.

## 2026-12-10 — Claude — Nhập sao kê ngân hàng PDF (bộ đọc chung)
- `Domain/PdfStatement.cs`: dòng giao dịch = ngày đầu dòng (sau STT, kèm giờ); số cuối = số dư, số tiền = chênh lệch số dư (kiểm có in trên dòng, không thì cảnh báo);
  chưa có số dư trước → thứ tự cột Nợ / Có theo tiêu đề (mặc định Nợ trước), suy ra số dư đầu kỳ; số phải có dấu nhóm nghìn / thập phân (1.234.567 /
  1,234,567.89 / 1.234.567,89); diễn giải xuống dòng nối vào giao dịch trước (bỏ tiêu đề / trang / tổng); số tài khoản, loại tiền, số dư đầu / cuối kỳ;
  cảnh báo số dư cuối kỳ không khớp. Trả `Mt940.Statement` như các định dạng khác.
- `PdfText.Lines` (chữ cùng hàng theo toạ độ → dòng); `OcrService.ReadPdf(bytes, maxPages)`. `BankReconEndpoints` /import: .pdf / %PDF → Lines, không có lớp chữ →
  OCR 20 trang; không có giao dịch → 400; cảnh báo "đọc theo bố cục chung". Web: nhận .pdf, chữ hướng dẫn.
- Kiểm thử: `dotnet test` 550/550 (+3 `PdfStatementTests`: bố cục Việt Nam Nợ trước + xuống dòng + tiêu đề trang lặp, bố cục quốc tế Có trước không có số dư
  đầu, sai lệch / thiếu số / số dư cuối không khớp); live `tests/live/t120.py` mới (PDF bảng dựng bằng /export/pdf: 3 giao dịch, đầu / cuối kỳ, diễn giải xuống dòng;
  PDF ảnh quét qua OCR: 2 giao dịch; PDF không phải sao kê → 400) đạt; hồi quy t095, t103, t109, t055, t067, t081 đạt. CHƯA thử với sao kê PDF thật của ngân hàng.

## 2026-12-10 — Claude — OCR PDF ảnh quét trong gói hoá đơn mua (C3 còn)
- `Infrastructure/Ocr.cs`: `OcrService` (cấu hình Ocr:*; kiểm `--list-langs`, lọc ngôn ngữ có trên máy; tắt khi không có Tesseract), `PageImages` (PdfPig, ảnh lớn nhất
  2 trang đầu, JPEG / PNG, ≤ 25 MB), `ReadPdf`, `ReadImage` (tiến trình không shell, tệp tạm, 30 s / trang). Program: singleton.
- `PurchaseXmlEndpoints.parse-batch`: `TextOf` → OCR khi PDF không có lớp chữ (tối đa 20 tệp, 90 s); `by_ocr` ở tệp ghép. Web: nhãn "nhận dạng ảnh quét".
- deploy: README (apt tesseract-ocr tesseract-ocr-vie, biến Ocr__*), erp.env.example. Máy dev: cài Tesseract 5.4 (winget UB-Mannheim) + vie.traineddata
  (tessdata_fast) ở C:/temp/tessdata.
- Kiểm thử: `dotnet test` 547/547 (+3 `OcrTests`: PDF quét dựng tay không có lớp chữ nhưng lấy được ảnh; không có Tesseract → tắt; có Tesseract → đọc được
  C26TAB / 0000777 / MST); `npx tsc -b` sạch; live `tests/live/t119.py` mới (API chạy Ocr__Tesseract / Ocr__Tessdata: 4 bản quét tên máy quét, ghép đúng 777 /
  778 by_ocr, số khác / người bán khác không ghép, lập hoá đơn đính kèm đúng; 1,2 s) đạt; hồi quy (bật OCR) t105, t089, t110, t113, t104 đạt. Đã dọn.

## 2026-12-10 — Claude — XML tờ khai 01/TTĐB (+ 01-1/TTĐB) và 01/TAIN (A3 còn)
- `Domain/TaxDeclarationXml.cs`: `Excise` (bảng hàng hoá: tên, ĐVT, sản lượng, doanh số, giá tính thuế, thuế suất, được khấu trừ, phải nộp + tổng; phụ lục
  nguyên liệu), `Resource` (loại tài nguyên, ĐVT, sản lượng, giá tính thuế, thuế suất, thuế + tổng), đầu hồ sơ như 01/GTGT, chỉ một tháng; mã tờ khai / phiên bản
  ở hằng số (CHƯA đối chiếu XSD).
- `TaxOtherEndpoints`: `GET /tax/excise/xml`; bảng nguyên liệu thành kiểu `ExciseMaterial` (JSON không đổi). `ResourceTaxEndpoints`: `GET /resource-tax/{id}/xml`.
  Web: nút Xuất XML màn Thuế TTĐB, menu chuột phải màn Thuế tài nguyên.
- Kiểm thử: `dotnet test` 544/544 (+2 `TaxDeclarationXmlTests`); `npx tsc -b` sạch; live `tests/live/t092.py` (XML tháng 3: thiếu MST / không trọn tháng → 400,
  dòng / tổng / phụ lục khớp màn hình) và `tests/live/t077.py` (XML 01/TAIN khớp tờ khai) đạt. Đã dọn.

## 2026-12-10 — Claude — Hợp nhất: lãi nội bộ tồn kho / tài sản, đầu tư – vốn góp, dòng tiền nội bộ (ERP-MENU-GL còn)
- `Domain/Consolidation.cs`: `UnrealizedInventory` (tồn từ nội bộ = min(tồn, đã mua) × đơn giá mua bình quân × tỷ lệ lãi gộp người bán theo mã hàng, không có: cả
  cặp; chỉ lãi), `UnrealizedAssets`, `EliminateInvestments` (251 / 411 phần khớp, vốn góp theo đối tượng hoặc tối đa tổng 4111), `EliminateTrades(..., margin)`
  (phần ghi 211 / 213 / 217 / 241: bỏ doanh thu + giá vốn người bán), `Merge`, `IsSum`, `Fmt`.
- `FinancialCombinedEndpoints`: B01 = công nợ + lãi nội bộ tồn kho (141 / 421b, chỉ dòng mua ghi TK 15x) + tài sản (222 / 421b) + đầu tư (251 / 411);
  B02 = mua bán + giá vốn tăng (lãi chưa thực hiện cuối − đầu kỳ) + phần TSCĐ; B03 = `IntraCashAsync` (tính B03 trên bút toán có đối tượng là đơn vị
  trong nhóm, trừ chỉ tiêu chi tiết, báo hai bên không khớp); B03I vẫn cảnh báo. Web: nhãn loại loại trừ mới; tiêu đề phụ Excel ghi đúng có / chưa loại trừ.
- Kiểm thử: `dotnet test` 542/542 (+4 `ConsolidationTests`); `npx tsc -b` sạch; live `tests/live/t118.py` mới (ME bán CON 50 HANG + MAY ghi TSCĐ, góp vốn
  400 tr, CON trả 100 tr, CON bán 20 HANG ra ngoài: B01 141 −12 tr, 222 −50 tr, 421b −62 tr, 251 / 411 −400 tr, công nợ −175 tr, cân; B02 lãi gộp hợp nhất
  18 tr = 30 − 12; B03 tiền cuối kỳ không đổi) đạt; `tests/live/t054.py` sửa kỳ vọng B03 (nay có loại trừ) + B03I đạt; hồi quy t049 đạt. Đã dọn.

## 2026-12-10 — Claude — Tệp đính kèm lưu ra thư mục (C1 còn, 086)
- `Sql/086_attachment_storage.sql`: `attachments.storage` ('db' / 'disk'). `Infrastructure/AttachmentStore.cs`: cấu hình `Attachments:Store` / `Attachments:Path`;
  `SaveAsync` (db: attachment_data; disk: ghi {đơn vị}/{sha[:2]}/{sha} qua tệp tạm + đổi tên, cùng nội dung một bản), `ReadAsync` (kiểm SHA-256, mất / hỏng → lỗi
  rõ), `SweepAsync` (xoá tệp không còn dòng dùng + tệp tạm, cũ hơn 1 ngày), `MoveToDiskAsync`; `AttachmentSweepWorker` mỗi 6 giờ.
- `AttachmentEndpoints`: tải lên / tải về qua store; `POST /attachments/storage/move-to-disk`, `/attachments/storage/sweep` (quản trị); usage trả `store`,
  `disk_files`, `disk_bytes`, `db_files`. `PurchaseXmlEndpoints.AttachStagedAsync`: tệp giữ tạm → store. Web màn Dung lượng: nơi lưu, nút chuyển tệp cũ.
- deploy: erp.env.example, backup-db.sh (nén thư mục tệp kèm bản sao lưu), README.
- Kiểm thử: `dotnet test` 538/538 (+1 `AttachmentStoreTests`); `npx tsc -b` sạch; live `tests/live/t117.py` mới (API chạy Attachments__Store=disk
  Attachments__Path=C:/temp/erp-attach: tải lên / về, một bản cho cùng nội dung, hoá đơn mua từ gói, xoá + dọn có thời gian chờ, chuyển tệp cũ, tệp bị sửa)
  đạt; hồi quy (API chế độ mặc định) t088, t089, t104, t105, t110, t113 đạt. Đã dọn.

## 2026-12-10 — Claude — Phân trang phía máy chủ (B1 còn)
- `Infrastructure/GridQuery.cs`: `GridQuery.From` (page / size / sort / dir / f), `Apply` (lọc như lưới web — `Plain` không dấu, chữ hiển thị tiền / số kiểu vi-VN,
  ngày dd/MM/yyyy, toán tử số; sắp xếp tự nhiên ổn định; tổng cột), `GridColumn`, `GridPage`.
- `ReportEndpoints`: account-ledger (có page → thêm dòng số dư đầu kỳ, lọc / tổng trên cả sổ; `LedgerRow` ngày nullable + `Opening`, `Key`), voucher-register,
  general-journal (dòng có kiểu `RegisterRow` / `JournalRow`; phân trang giới hạn 300.000 dòng, kiểu cũ 50.000; `Paged` gắn X-Truncated).
- Web: `DataGrid` chế độ `remote` (tải trang theo trang / cỡ / sắp xếp / lọc — lọc chờ 350 ms; tổng từ máy chủ; kết xuất hỏi cả tập đã lọc), `gridParams`;
  `ReportFrame.useRemoteGrid`; LedgerScreen, RegisterScreen, JournalScreen dùng remote.
- Kiểm thử: `dotnet test` 537/537 (+2 `GridQueryTests`); `npx tsc -b` sạch; live `tests/live/t116.py` mới (chỉ đọc đơn vị 1: ghép trang = kiểu cũ, dòng đầu kỳ,
  tổng, lọc không dấu / toán tử số, sắp xếp, trang vượt quá, lọc hỏng → 400; bảng kê, nhật ký chung) đạt; hồi quy t026, t098 đạt; đo trên `erp_load` ghi ở
  docs/KIEM_THU_TAI.md. Giao diện: `tests/live/ui/erp-116-shot.js` (Playwright, đơn vị 1, cỡ trang 5: trang 1 có dòng đầu kỳ, trang 2, tổng giữ nguyên,
  lọc "thu" không dấu, sắp xếp PS Nợ, bảng kê) đạt, không lỗi trang.

## 2026-12-10 — Claude — Sửa / xoá chứng từ không treo khi phiên tính lại giữ khoá (B2 còn)
- `Infrastructure/RecalcLock.cs`: `RunningAsync` (khoá riêng 77001 / 77002 của đơn vị ở kết nối khác — bỏ chính phiên tính, vì phiên tính giá ghi lại chứng từ qua
  `TradeService.RebuildAsync` → `LoadHeader`), `FailFastWhileRecalcAsync` (`set local lock_timeout = '3s'`). Gọi ở `VoucherService.LoadHeaderForUpdate` và
  `TradeService.LoadHeader`. `Errors.cs`: 55P03 (lock_not_available) → 409 "Chứng từ đang được tính lại …".
- Kiểm thử: `dotnet test` 535/535; live `tests/live/t115.py` mới (psql giữ khoá HĐ tháng 3 để phiên tính giá dừng: sửa / xoá HĐ tháng 1 đã ghi lại → 409 sau
  3,1 s; sửa phiếu kế toán khác ngay; tính xong sửa được; không có phiên tính thì vẫn chờ khoá như thường) đạt; hồi quy t097, t087, t084, t090, t112, t009 đạt. Đã dọn.

## 2026-12-10 — Claude — Dự báo dòng tiền: TNDN quý đang mở theo lợi nhuận đến ngày, trừ GTGT hàng NK (C4 còn)
- `Domain/TaxForecast.cs`: `TaxPeriodIn` thêm `Credit`, `Projected`, `ProjectedBasis`; `Estimate` — kỳ đang mở / kỳ sau dùng `Projected` (có) thay bình quân, trừ
  `Credit` (không âm), `TaxEstimate.CreditUsed`; `CitProjected` (quý đang mở, ≥ `CitProjectMinDays` 30 ngày: lợi nhuận × số ngày quý / số ngày đã qua × thuế suất).
- `CashForecastEndpoints`: thuế khâu nhập khẩu tính trước, trả GTGT hàng NK theo ngày hàng về → `TaxItemsAsync(..., importVat)` gom theo kỳ GTGT làm `Credit`;
  TNDN quý đang mở `Projected` + diễn giải "lợi nhuận quý đến dd/MM (…, n/N ngày) quy ra cả quý". Web: giải thích.
- Kiểm thử: `dotnet test` 535/535 (+2 `TaxForecastTests`); `npx tsc -b` sạch; live `tests/live/t114.py` thêm bước GTGT tháng 05 trừ 11.150.000 đạt;
  `tests/live/t096.py` sửa số kỳ vọng (15/09 có TNDN quý 3 theo lợi nhuận đến ngày 23.896.104; 09/12 TNDN quý 4 68.342.857 thay 20 tr theo quý 3; thêm
  20/10 dưới 30 ngày vẫn theo quý 3) và `tests/live/t046.py` (TNDN quý 1 29.633.096 hạn 30/04) đạt; hồi quy t050–t052, t093 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Định mức nguyên vật liệu theo thời kỳ (A3 còn, 085)
- `Sql/085_bom_history.sql`: `item_boms.valid_from`, bảng `item_bom_history` (định mức cũ, valid_from / valid_to).
- `CostingExtraEndpoints`: `PUT /boms/{id}` nhận `valid_from` — `BomPeriodRules.Plan` (trống / trùng ngày bắt đầu = sửa định mức đang dùng, giữ ngày bắt đầu;
  ngày mới phải sau ngày bắt đầu đang dùng và sau định mức cũ cuối → định mức đang dùng chuyển vào lịch sử đến ngày trước); `GET /boms` trả `valid_from`;
  `GET /boms/{id}/history`. `TaxOtherEndpoints.DeductionAsync`: nguyên liệu / thành phẩm gồm cả định mức cũ, nguyên liệu dùng theo định mức có hiệu lực tại
  ngày bán. Kế hoạch NVL, so sánh NVL thực tế, lắp ráp: vẫn định mức đang dùng.
- Web màn Định mức: ô "Áp dụng từ", dòng "Định mức đang dùng áp dụng từ…", danh sách định mức cũ.
- Kiểm thử: `dotnet test` 533/533 (+1 `BomPeriodRules`); `npx tsc -b` sạch; live `tests/live/t092.py` thêm bước định mức từ 01/06 (chặn lùi ngày, tháng 3 / 5 không đổi
  và không cảnh báo, tháng 6 theo định mức mới, lịch sử, sửa không ngày giữ ngày bắt đầu) đạt; hồi quy t032, t058, t072 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Khấu trừ TTĐB nguyên liệu: TM không theo dòng gốc (A3 còn)
- `Domain/ExciseDeduction.cs`: `Return(MaterialId, Date, Quantity)`, `Compute(..., returns)` — trước mỗi lần lấy hàng (tháng trước kỳ / kỳ xem) áp các lần trả lại
  có ngày ≤ mốc: bớt đều các lần nhập còn lại có ngày ≤ ngày trả (tỷ lệ số trả / số còn), TTĐB bớt cùng tỷ lệ (bình quân). `TaxOtherEndpoints.DeductionAsync`:
  đọc dòng TM ghi sổ `source_line_id is null` của nguyên liệu.
- Kiểm thử: `dotnet test` 532/532 (+1 `ExciseDeductionTests`); live `tests/live/t092.py` thêm bước tháng 5 (TM 20 lít không dòng gốc: còn lại 60 → 40 lít,
  6 → 4 tr) đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Dự báo dòng tiền: thuế khâu nhập khẩu của đơn mua đang mở (C4 còn)
- `Domain/ImportTax.cs`: `ImportTaxRules.LastImport`, `Estimate(customsVnd, qty, last)` — dùng `Compute` với trị giá tính thuế = tiền hàng còn lại × tỷ giá đơn,
  thuế suất NK / TTĐB / GTGT + BVMT theo đơn vị của lần nhập khẩu gần nhất.
- `CashForecastEndpoints.ImportTaxItemsAsync`: đơn mua đang mở (PO) của NCC đã có hoá đơn nhập khẩu ghi sổ; phần chưa nhận (như cột đơn mua); dòng hoá đơn nhập
  khẩu gần nhất của mặt hàng (ghi sổ, không phải bút toán huỷ); một khoản `taxe` / đơn, ngày = ngày giao (không có: ngày đơn), diễn giải NK / TTĐB / BVMT /
  GTGT hàng NK; mặt hàng chưa nhập khẩu → cảnh báo. Chỉ khi bật đơn hàng + thuế + thuế ước tính. Web: nhãn cột, giải thích (kèm khế ước không lịch).
- Kiểm thử: `dotnet test` 531/531 (+1 `ImportTaxTests`); `npx tsc -b` sạch; live `tests/live/t114.py` mới (chưa từng nhập khẩu, đơn 200 chai + 1 máy → 60,15 tr ngày
  10/05, mặt hàng mới cảnh báo, đơn trong nước không ước tính, tắt tuỳ chọn, quá ngày giao, lần nhập khẩu mới hơn đổi thuế suất) đạt; hồi quy t075, t046, t096,
  t050–t052 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Gói hoá đơn mua > 25 MB gửi từng phần (C3 còn, 084)
- `Sql/084_upload_parts.sql`: bảng `upload_parts(upload_id, part, company_id, user_id, total, file_name, data)`.
- `Domain/InvoiceBundle.cs`: `PartBytes` 8 MB, `MaxLargeBytes` 100 MB (`MaxParts` 13), `MaxPendingPartBytes` 300 MB / đơn vị; `PartProblem` (chỉ tệp nén, số phần,
  phần ≤ 8 MB, phần giữa đủ cỡ), `AssembleProblem` (đủ phần 0..n−1, cùng tệp, cả gói ≤ 100 MB).
- `PurchaseXmlEndpoints`: `POST /purchase-xml/upload-part` (form: upload, part, total, name, file; xoá phần quá 1 ngày; mã lần tải chỉ của đúng người dùng /
  đơn vị / tệp; ghi đè phần gửi lại); `/parse-batch` đọc form tự (không gắn `IFormFileCollection`), nhận thêm trường `upload` — ghép đủ phần thành tệp đầu vào
  (thiếu / không tìm thấy → `skipped` kèm lý do), xoá các phần.
- Web: `postForm` (lib/api); `PurchaseXmlScreen` tệp nén 25–100 MB → `parseBig` gửi phần 8 MB + tiến độ %, mã lần tải `randomUUID` (trang http: dựng từ
  `getRandomValues`). deploy/README: ghi chú giới hạn.
- Kiểm thử: `dotnet test` 530/530 (+1 `InvoiceBundleTests`: kiểm phần / ghép); `npx tsc -b` sạch; live `tests/live/t113.py` mới (ZIP 27 MB: gửi thẳng bị bỏ qua, gửi 4
  phần → hoá đơn + 3 bản quét 9 MB, lập hoá đơn đính kèm đúng byte, đọc lại mã đã dùng, thiếu phần, phần sai → 400, mã lần tải khác tệp, phần bỏ dở quá 1 ngày)
  đạt; hồi quy t089, t104, t105, t110 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Dấu "cần tính lại tỷ giá ghi sổ" riêng từng loại tiền (A1 còn, 083)
- `Sql/083_fx_book_dirty_per_currency.sql`: bảng `fx_book_dirty(company_id, currency, dirty_from, conc_seq, conc_from)`; dấu cũ chuyển sang mọi loại tiền có
  chứng từ từ ngày đó; `fx_book_pending.currency`; `mark_fx_book_dirty` / `trg_fx_pending_apply` ghi theo loại tiền + giữ `fx_book_state.dirty_from` = min.
- `FxBookEndpoints`: `/fx-book/recalc` nhận `currency` (lọc chứng từ, kết quả trả `currency`); `ClearDirtyAsync` xoá / chuyển dấu từng loại tiền đã tính (thay đổi
  đồng thời so `conc_seq` theo loại tiền), dòng hết dấu bị xoá, `fx_book_state.dirty_from` tính lại = min; `/fx-book/state` trả `currencies`; `DirtyAsync` dùng chung.
- Kiểm tra trước khoá sổ: số chứng từ cần tính lại đếm theo ngày của từng loại tiền. Việc cần làm: tiêu đề nêu "USD từ …, EUR từ …".
- Web `FxBookRecalcDialog`: ô Loại tiền, dải nhắc từng loại tiền ("chỉ tính USD"), `openFxBookRecalc(from, onClose, currency)`; `promptFxBookRecalc(currency)` chỉ
  hỏi khi chính loại tiền đó cần tính lại. Thực hiện cuối kỳ: nêu từng loại tiền khi có nhiều loại.
- Kiểm thử: `dotnet test` 529/529; `npx tsc -b` sạch; live `tests/live/t112.py` mới (USD 05/03 + EUR 15/03, việc cần làm, khoá sổ đếm 4 thay vì 5, tính lại riêng EUR
  giữ dấu USD, xem trước không đổi gì không đụng loại khác, tính một khoảng mọi loại tiền chuyển dấu từng loại) đạt; hồi quy t090, t097 (thay đổi đồng thời),
  t107, t084 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Dự báo dòng tiền: tiền lãi khế ước không có lịch (A4 còn)
- `LoanScheduleEndpoints.DuesAsync`: khế ước không có lịch dùng `InterestDues` (thay đổi dư nợ tới ngày xem → kỳ tới tính trên dư nợ hiện tại), lãi còn phải trả
  `InterestLeft` (trừ dần khoản đã trả từ kỳ sớm nhất); gốc còn nợ vào kỳ cuối (ngày đáo hạn); Seq null. Không có ngày đáo hạn / lãi suất 0 → như cũ (chỉ gốc).
  Đã trả hết gốc vẫn còn tiền lãi đến hạn chưa trả.
- `CashForecastEndpoints.LoanDoc`: diễn giải chung — "kỳ k" (lịch), "đáo hạn" (kỳ cuối có gốc), "trả lãi dd/MM"; "(quá hạn)" cả cho khế ước không lịch.
- Kiểm thử: `dotnet test` 529/529; live `tests/live/t111.py` thêm bước dự báo từ 26/03 (L1 lãi 25/03 quá hạn + đáo hạn gốc 80 tr + lãi 16 ngày, L2 / L3 gốc + lãi
  90 ngày) đạt; `tests/live/t046.py` sửa số kỳ vọng (K2 không lịch nay có lãi 100 ngày 1.369.863 khi đáo hạn) đạt; hồi quy t025, t045, t047–t054, t079, t093,
  t096, t099, t101 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Lãi chậm trả cho khế ước không có lịch trả nợ (A4 còn)
- `Domain/Loans.cs`: `LoanRules.InterestDues(start, maturity, paymentDay, opening, changes, rate, decimals)` — kỳ trả lãi ngày `paymentDay` hằng tháng (kể cả
  ngay trong tháng vay nếu sau ngày vay), bỏ kỳ trùng / sau ngày đáo hạn, kỳ cuối = ngày đáo hạn; không có ngày trả lãi → một kỳ ngày đáo hạn; lãi kỳ =
  `Interest` trên dư nợ thực tế [kỳ trước, kỳ này − 1]. Không có ngày đáo hạn / lãi suất 0 → rỗng.
- `LoanScheduleEndpoints`: khế ước không có lịch dùng `InterestDues` thay lịch cho tiền lãi quá hạn (`OverdueInterestOn`), lãi chậm trả màn lịch + trích lãi
  cuối tháng (`InterestAsync`), `interest_due` (gợi ý khi trả nợ); cảnh báo nêu cách tính kỳ ("trả lãi ngày N hằng tháng, kỳ cuối ngày đáo hạn" / "trả cả lãi
  khi đáo hạn"). Không đổi CSDL. Dự báo dòng tiền chưa đưa tiền lãi các kỳ này vào.
- Kiểm thử: `dotnet test` 529/529 (+1 `LoanRulesTests`: kỳ ngày 25 + kỳ cuối, dư nợ thực tế khi trả bớt gốc, một kỳ khi đáo hạn + lãi chậm trả, không ngày
  đáo hạn / lãi 0); live `tests/live/t111.py` mới (L1 trả lãi ngày 25, L2 trả khi đáo hạn, L3 không khai lãi chậm trả: quá hạn, lãi chậm trả màn lịch + LV,
  trả đủ hết quá hạn, lãi kỳ trên dư nợ thực tế) đạt; hồi quy t093, t025, t045–t050, t053, t054, t079, t099 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Gói hoá đơn mua dạng RAR / 7z (C3 còn)
- API thêm gói `SharpCompress` 0.50.12 (MIT; chỉ đọc). `Domain/InvoiceBundle.cs`: `IsArchive` (zip / rar / 7z), `CapOf` rar / 7z = 25 MB, `ExpandOther`: mở bằng
  `ArchiveFactory.OpenArchive`, 7z / nén liền khối đọc tuần tự (`ExtractAllEntries`), RAR thường đọc từng mục (`ExtractAllEntries` chỉ cho liền khối / 7z);
  cùng giới hạn như ZIP (số tệp, dung lượng thực giải nén từng tệp + cả gói, độ sâu lồng, tên tệp làm sạch, bỏ tệp rác); chia nhiều phần / có mật khẩu / hỏng →
  bỏ qua kèm lý do. `Inner` + `ReadCapped(Stream)` dùng chung với ZIP.
- `/purchase-xml/parse-batch`: báo "chỉ nhận tệp ZIP, RAR, 7z, XML, PDF". Web: chọn tệp `.rar` / `.7z`, mỗi tệp nén một lần gửi, hướng dẫn.
- Kiểm thử: `dotnet test` 528/528 (+4 `InvoiceBundleTests`: 7z thật (bsdtar, LZMA2) có thư mục + ZIP lồng + rác, RAR 4 dựng tay + RAR / 7z trong ZIP, tệp hỏng,
  giới hạn cỡ / số tệp); `npx tsc -b` sạch; live `tests/live/t110.py` mới (7z tạo bằng tar.exe của Windows, RAR dựng tay; lập hoá đơn đính kèm PDF từ 7z đúng byte,
  RAR trong ZIP, tệp hỏng) đạt; hồi quy t089, t105 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Hạn mức dung lượng tệp tính tệp gói hoá đơn đang giữ tạm (C1 còn)
- `AttachmentEndpoints.QuotaAsync` → `(QuotaMb, Used, Staged)`: Used = tệp đính kèm + `attachment_staging` của đơn vị (chưa quá 1 ngày). Tải tệp trực tiếp
  bị chặn cả khi phần còn lại đang được giữ tạm (thông báo nêu phần giữ tạm). `AttachmentRules.Room`, `QuotaError(..., staged)`, `MbText` ghi KB khi < 0,1 MB.
- `/purchase-xml/parse-batch`: giữ tạm theo thứ tự (XML + PDF ghép, rồi PDF rời) trong phần còn lại của hạn mức; tệp không còn chỗ → không giữ, vào `skipped`
  ("vượt hạn mức … hoá đơn vẫn lập được"). Lập hoá đơn (`AttachStagedAsync`): trừ phần giữ tạm của chính các tệp đang chuyển (không tính hai lần).
- `/attachments/usage`: phần giữ tạm chỉ tính tệp chưa quá 1 ngày. Web màn Dung lượng tệp: ô hạn mức = đính kèm + giữ tạm.
- Kiểm thử: `dotnet test` 524/524 (+1: giữ tạm trong hạn mức, `Room`, KB); `npx tsc -b` sạch; live `tests/live/t104.py` bước 8 viết lại (PDF vượt hạn mức không giữ tạm
  ngay lúc tải gói; gói vừa đủ chỗ → tải tệp khác bị chặn nêu phần giữ tạm; lập hoá đơn chuyển đủ 2 tệp không tính hai lần) đạt; hồi quy t089, t105 đạt. Đã dọn.

## 2026-12-10 — Claude — Sao kê camt: giao dịch khác loại tiền tài khoản (C2 còn)
- `Domain/Camt053.cs`: Ntry ghi bằng loại tiền khác tài khoản → lấy số theo loại tiền tài khoản ở `AmtDtls` của Ntry (TxAmt, CntrValAmt, InstdAmt,
  AnncdPstngAmt, PrtryAmt — phần tử đầu cùng loại tiền), không có thì cộng các TxDtls (mỗi TxDtls có số quy đổi); TxDtls khác loại tiền (kể cả khi Ntry đúng loại
  tiền) cũng lấy số quy đổi → tách được giao dịch gộp; diễn giải ghi kèm số gốc "(1.000 EUR)". Không có số quy đổi → bỏ qua + cảnh báo như cũ.
- `Camt053Tests.Several_accounts_and_gaps`: chuẩn hoá xuống dòng trước khi thay chuỗi (trước đó hỏng khi tệp nguồn CRLF — hỏng cả trên HEAD).
- Kiểm thử: `dotnet test` 523/523 (+1: EUR có TxAmt USD, TxDtls EUR có CntrValAmt, JPY không quy đổi, cộng TxDtls khi Ntry ngoại tệ không có AmtDtls); live
  `tests/live/t109.py` mới (tài khoản USD: 3 dòng USD, số gốc trong diễn giải, JPY bỏ qua + cảnh báo) đạt; hồi quy t095, t103 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Nhập hoá đơn mua từ Excel có dòng chi phí mua (TK riêng)
- `Domain/TradeImport.cs`: `Row` thêm `CostAmount / CostAccount / CostPartnerCode / CostMethod` (`IsCost`); `Group.GoodsRows / CostRows / CostMethod / Head` (thông tin
  đầu chứng từ theo dòng hàng đầu tiên — dòng chi phí đứng trước vẫn đúng); `CostMethodOf` (giá trị / số lượng); `HeaderProblem`: chi phí chỉ trên MH, cần ít nhất một
  dòng hàng, cần TK Có, dòng chi phí không ghi đơn giá / thuế / kho / lô, TK / đối tượng chi phí không có số tiền, cùng cách phân bổ, ghi phân bổ mà không có chi phí.
- `/trade-import`: cột **Chi phí mua (VND)**, **TK Có chi phí**, **Đối tượng chi phí**, **Phân bổ chi phí**; dòng chi phí bỏ trống mã hàng / số lượng (số tiền VND
  nguyên, kể cả hoá đơn ngoại tệ); TK Có kiểm tra ngay theo dòng Excel (có, đang dùng, chi tiết); lỗi "Chi phí mua dòng n" của TradeService đổi ra dòng Excel; tệp
  mẫu thêm dòng ví dụ chi phí, hướng dẫn. Web: lời giới thiệu màn nhập.
- Kiểm thử: `dotnet test` 522/522 (+6 `TradeImportTests`); `npx tsc -b` sạch; live `tests/live/t108.py` mới (dòng chi phí trước / sau dòng hàng, hai chi phí 1111 /
  331 đơn vị vận chuyển, phân bổ giá trị / số lượng, hoá đơn USD chi phí VND, giá kho + sổ cái; lỗi: hoá đơn bán, thiếu TK, TK không có / tổng hợp đúng dòng Excel,
  đối tượng không có, có mã hàng, số lẻ; 331 trống đối tượng = nhà cung cấp hoá đơn) đạt; hồi quy t062, t074 (sửa kỳ vọng số dòng mẫu 11) đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Dấu "cần tính lại tỷ giá ghi sổ" theo loại tiền (A1 còn, 082)
- CSDL `082_fx_book_dirty_by_currency.sql`: `mark_fx_book_dirty(company, ngày, chứng từ, loại tiền)` — chỉ đánh dấu khi có chứng từ khác (không kể chứng từ tự lập)
  cùng loại tiền từ ngày đó; trigger sổ cái gom theo đơn vị + loại tiền; số dư đầu kỳ đánh dấu từ chứng từ đầu tiên cùng loại tiền (đổi loại tiền của dòng → xét cả
  loại cũ và loại mới). Giữ khoá phiên tính / dòng chờ như 077. Xoá hàm 3 tham số cũ. Không thu hẹp theo tài khoản (chuyển tiền giữa hai TK lan VND).
- Kiểm thử: `dotnet test` 516/516 (không đổi C#); live `tests/live/t107.py` mới (USD + EUR: EUR lùi ngày trước phiếu USD không đánh dấu, EUR trước phiếu EUR có,
  xem trước chỉ đổi đúng loại tiền, xoá chứng từ EUR cuối không đánh dấu, số dư đầu kỳ EUR / JPY / đổi sang USD) đạt; hồi quy t090, t097, t084 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Chứng từ chi phí mua hàng (CP) bằng ngoại tệ, nhập Excel có loại tiền (081)
- CSDL `081_purchase_cost_fx.sql`: `trade_costs.amount_fc`, `vat_amount_fc` (nguyên tệ của chi phí; `amount` / `vat_amount` vẫn VND để phân bổ / báo cáo).
- `Domain/Trade.cs`: CP được lập bằng ngoại tệ (`AllowsForeignCurrency`); `TradeCost.AmountFc / VatAmountFc`; `TradeRules.SplitFc` (chia nguyên tệ theo tỷ lệ VND,
  phần khác 0 cuối nhận số lẻ); `BuildPostings` gán nguyên tệ cho từng bút toán chi phí (kho / giá vốn hàng đã bán) và thuế → Có 331 theo nguyên tệ đúng bằng
  hoá đơn chi phí. Chi phí trên hoá đơn mua vẫn nhập VND như cũ.
- `TradeService`: chứng từ CP ngoại tệ — số tiền chi phí theo nguyên tệ (số lẻ theo loại tiền), thuế tính trên nguyên tệ, VND = nguyên tệ × tỷ giá;
  tiền hàng / thuế / tổng ở đầu chứng từ theo nguyên tệ, `total_amount_vnd` VND. `GET /trade-vouchers/{id}` trả `amount_fc`, `vat_amount_fc`.
- Nhập Excel chi phí mua: cột **Loại tiền**, **Tỷ giá** (trống = tỷ giá danh mục tại ngày chứng từ; chưa có → lỗi; cùng số phải cùng loại tiền / tỷ giá),
  kết quả có nguyên tệ + tỷ giá; tệp mẫu thêm dòng ví dụ USD, hướng dẫn.
- Web: form Chi phí mua hàng có Loại tiền / Tỷ giá; bảng chi phí "Số tiền (USD)", thuế theo nguyên tệ, tổng + quy đổi VND.
- Kiểm thử: `dotnet test` 516/516 (+6: chia nguyên tệ khớp tổng, `SplitFc`, nhóm Excel cùng loại tiền / tỷ giá; sửa test cũ "CP chỉ VND"); `npx tsc -b` sạch;
  live `tests/live/t106.py` mới (CP USD có / không thuế, công nợ 331 nguyên tệ = hoá đơn, kho + 632 = VND, số lẻ, sửa tỷ giá, nhập Excel tỷ giá danh mục / ghi tay /
  thiếu tỷ giá / khác loại tiền, nhập + ghi sổ) đạt; hồi quy t100 (sửa kỳ vọng cột mẫu), t008, t074, t079 đạt; ảnh `tests/live/ui/erp-107-shot.js` đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Gói hoá đơn mua: ghép PDF với XML theo chữ trong PDF (C3 còn)
- API thêm gói `PdfPig` 0.1.16 (Apache 2.0, chỉ đọc PDF; cùng phiên bản dự án test). `Infrastructure/PdfText.Read`: chữ 2 trang đầu, tối đa 20.000 ký tự,
  PDF hỏng / mật khẩu / ảnh quét → null.
- `Domain/InvoiceBundle.cs`: `ByContent(text, xmls)` — XML khớp khi chữ PDF có đủ MST người bán (cả MST chi nhánh, MST in từng ô), ký hiệu (cho phép số đầu
  "1C26TAA"), số hoá đơn (dạng đệm 0 / ≥ 4 chữ số đứng riêng, hoặc số ngắn ngay sau nhãn "Số" / "No" — không nhầm với số lượng); `Pair` thêm bước (6) đọc chữ
  PDF chỉ khi tên / thư mục không ghép được, trả `BundlePairing` (+ `ByContent`).
- `/purchase-xml/parse-batch`: đọc tối đa 200 PDF / 20 giây mỗi lần tải; tệp ghép theo nội dung có `by_content`. Web: nhãn "theo nội dung" trên tệp, thông báo
  số tệp ghép theo nội dung (nên soát lại), hướng dẫn.
- Kiểm thử: `dotnet test` 510/510 (+4 `InvoiceBundleTests`: đủ ba điều kiện, số ngắn sau nhãn + MST từng ô, chỉ đọc PDF khi tên không đủ, đọc chữ PDF thật dựng
  bằng MigraDoc + PDF hỏng); `npx tsc -b` sạch; live `tests/live/t105.py` mới (thư mục 3 hoá đơn + PDF tên máy quét: 2 ghép theo nội dung, người bán khác / ký
  hiệu khác / thiếu thông tin / không có chữ → chưa ghép, lập hoá đơn đính kèm đúng byte, tải rời) đạt; hồi quy t089, t056 đạt; ảnh
  `tests/live/ui/erp-106-shot.js` đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Tệp đính kèm cho đề nghị thu / chi, hạn mức dung lượng tệp theo đơn vị (C1 còn, 080)
- CSDL `080_cash_request_files_quota.sql`: `attachments.cash_request_id` (cascade) + ràng buộc `attachments_one_owner` thêm cột mới + chỉ mục;
  `company_settings.attachment_quota_mb` (MB, null = không giới hạn).
- `Domain/Attachments.cs`: chủ tệp `CashRequest` (route `cash-requests`, quyền xem / sửa chứng từ, tên "Đề nghị chi / thu + số");
  `AttachmentOwner.FrozenSql` / `FrozenMessage` / `FrozenOf` — bộ tệp khoá theo trạng thái chủ (đề nghị đã gửi duyệt / đã duyệt / đã lập phiếu / huỷ: chỉ xem;
  nháp / bị từ chối: thêm, xoá được); `AttachmentOwners.KindSql` (loại chủ cho thống kê, sinh từ danh sách chủ); `AttachmentRules.QuotaError`.
- `AttachmentEndpoints`: danh sách tệp trả `locked_reason`; thêm / xoá tệp chặn khi bộ tệp bị khoá; thêm tệp kiểm hạn mức (khoá dòng tuỳ chọn đơn vị để hai lần
  tải cùng lúc không cùng lọt); màn dung lượng: thống kê / tệp lớn nhất sinh truy vấn từ `AttachmentOwners.All` (không còn viết tay từng chủ), trả `quota_bytes`.
  Gói hoá đơn mua: tệp vượt hạn mức bỏ qua + cảnh báo, hoá đơn vẫn lập. Tuỳ chọn đơn vị: `attachment_quota_mb` (trống = giữ, 0 = không giới hạn), nhật ký ghi hạn mức.
  Danh sách đề nghị thu / chi trả `file_count`.
- Web: `Attachments.tsx` thêm chủ `cash_request`, hiện lý do khoá do máy chủ trả; Đề nghị thu chi có cột Tệp (mở hộp tệp — người duyệt xem trước khi duyệt) và
  khung tệp trong form (tệp chờ khi lập mới); Tuỳ chọn đơn vị → Tệp đính kèm → hạn mức; Dung lượng tệp đính kèm: ô "Dung lượng / hạn mức" (đỏ khi dùng ≥ 90%).
- Kiểm thử: `dotnet test` 506/506 (+7 `AttachmentOwnerTests`: chủ mới, khoá theo trạng thái, `KindSql`, hạn mức); `npx tsc -b` sạch; live `tests/live/t104.py` mới
  (tải / tải về / chặn trùng, người duyệt chỉ xem, gửi duyệt → khoá thêm / xoá, từ chối → mở lại, đơn vị khác 404, dung lượng theo chủ mới, xoá đề nghị xoá tệp,
  hạn mức sai / vượt / gói hoá đơn vượt → cảnh báo, 0 = bỏ hạn mức) đạt; hồi quy t099, t089, t096, t097 đạt; ảnh `tests/live/ui/erp-105-shot.js` đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Nhập sao kê camt nén ZIP (C2 còn)
- `Domain/Camt053.cs`: `Merge` (gộp sao kê một tài khoản từ nhiều tệp: giao dịch theo ngày, bỏ giao dịch lặp cùng ngày + số tiền + tham chiếu ngân hàng,
  số dư đầu tệp sớm nhất / cuối tệp muộn nhất, cảnh báo số dư không nối — thiếu ngày giữa); `PreferFinal` (bỏ camt.052 / .054 khi đã có camt.053 phủ mọi
  ngày của nó — tránh nhập trùng phí / lãi không có tham chiếu).
- `BankReconEndpoints` `/bank-statements/import`: tệp .zip (hoặc nội dung bắt đầu PK) tối đa 25 MB → `CamtZip`: giải nén an toàn bằng `InvoiceBundle.Expand`
  (ZIP lồng, chặn ZIP bom, bỏ tệp rác hệ điều hành), đọc mọi XML camt, lấy sao kê của tài khoản đang nhập (tệp một sao kê không ghi số tài khoản cũng nhận),
  cảnh báo tài khoản khác / tệp không phải camt / giao dịch chờ (kèm tên tệp); ZIP hỏng / không có camt / không có tài khoản → 400. `format` =
  "camt.053 (ZIP n sao kê)". Web: nhận .zip, hướng dẫn.
- Kiểm thử: `dotnet test` 499/499 (+3 `Camt053Tests`: gộp theo ngày, bỏ lặp + cảnh báo thiếu ngày, bỏ báo cáo trong ngày); `npx tsc -b` sạch; live
  `tests/live/t103.py` mới (ZIP 3 ngày lẫn camt.052, tài khoản khác, ZIP lồng, tệp rác → 5 giao dịch, phí không lặp, tự khớp 2; nhập lại 409; cùng ZIP cho
  tài khoản khác; không có tài khoản / không có camt / ZIP hỏng → 400; thiếu ngày giữa → cảnh báo) đạt; hồi quy t095 đạt. Đã dọn về mốc.

## 2026-12-10 — Claude — Mẫu thư riêng cho nhắc phải thu nội bộ / khác (136, 138) và trả trước nhà cung cấp (331), hạn giao hàng trên phiếu trả trước (A5 còn, 079)
- CSDL `079_reminder_templates.sql`: `mail_templates.kind` nhận thêm `other-reminder`, `prepay-reminder`.
- `Domain/MailTemplates.cs`: `OtherFields` (tên / mã đối tượng, loại khoản, số hiệu TK, bảng khoản, tài khoản nhận tiền…) + `DefaultOther`; `PrepayFields`
  (tên / mã NCC, tổng trả trước, bảng trả trước…) + `DefaultPrepay` (nội dung thư cố định cũ thành mẫu); `Kind` / `Kinds` / `KindOf` / `KindOfAccount`
  (331x → trả trước, 136x / 138x → phải thu khác, còn lại 131) / `OtherLabel`.
- `DebtReminderService`: `TemplatesAsync` theo loại; thư 136 / 138 dùng mẫu `other-reminder` (bảng không có cột số hoá đơn, "Còn phải thu"), 131 như cũ.
  `PrepaymentReminders.BuildAsync` dựng theo mẫu `prepay-reminder` (nhiều mức theo số ngày quá hạn, `template_min_days` có giá trị như thư nhắc nợ),
  nhận mẫu đang soạn để xem thử.
- `MailTemplateEndpoints`: `GET /mail-templates` (các loại + số mức đã soạn), `GET / PUT /mail-templates/{kind}`, `POST /mail-templates/{kind}/preview`
  (kèm `account` tuỳ chọn, phải cùng loại thư); URL cũ `debt-reminder` giữ nguyên; nhật ký ghi loại thư.
- Web: `MailTemplateDialog` theo loại (chọn loại ở đầu hộp khi mở từ màn Thư nhắc nợ đã gửi — chọn sẵn theo TK đang lọc; mở từ hộp thư nhắc của đối tượng thì cố
  định loại theo TK, xem thử với đúng TK; danh sách xem thử theo khách hàng / mọi đối tượng / nhà cung cấp); hộp thư nhắc 331 có nút Sửa mẫu thư.
  `VoucherEditor`: chứng từ có dòng Nợ 331 hiện ô **Hạn giao hàng / hoá đơn** (hạn của khoản trả trước); Nợ 1368 hiện Hạn thanh toán.
- Test đơn vị: `PdfWarmUp` (ModuleInitializer dựng một PDF trước khi chạy song song) — giảm thiểu lỗi thất thường của `AdvanceTests.Settlement_pdf_shows_sections`
  (chỉ gặp ở lần chạy đầu sau khi build: đo chữ khác nên cụm chữ bị tách dòng; chưa xác minh tận gốc).
- Kiểm thử: `dotnet test` 496/496 (+3 `MailTemplatesTests`: mẫu mặc định từng loại hợp lệ + trường riêng, loại theo TK, thư trả trước mặc định); `npx tsc -b`
  sạch; live `tests/live/t102.py` mới (hạn giao hàng trên giấy báo nợ trả trước + chặn hạn trước ngày trả; 3 loại mẫu; thư mặc định 1388 / 136 / 131 / 331;
  soạn 2 mức phải thu khác, chặn trường của loại khác, chọn mức theo số ngày; mẫu trả trước tuỳ chỉnh, xem thử từng loại, sai TK → 400; trở về mặc định) đạt;
  hồi quy t048, t094 (sửa kỳ vọng: thư 1388 theo mẫu phải thu khác, thư trả trước có mức mẫu 0) đạt. Đã dọn về mốc. Ảnh `tests/live/ui/erp-104-shot.js`.

## 2026-12-10 — Claude — Đánh giá lại tỷ giá TK 341 tách theo từng khế ước vay (ERP-LOAN-SCHEDULE còn)
- `Domain/PeriodEnd.cs`: `FxBalance` thêm `LoanId`; bản ghi `FxRow` (số dư trước khi tách: dòng đầu kỳ / dòng sổ có khế ước) + `LoanOpening` (dư nợ gốc đầu
  kỳ nguyên tệ khai trên khế ước); `PeriodEndRules.FxByLoan`: theo TK + đối tượng + loại tiền, dòng sổ ghi khế ước → phần khế ước đó; số dư đầu kỳ nhập tay
  chia cho các khế ước khai dư nợ đầu kỳ cùng TK / bên cho vay (khi TK theo dõi đối tượng) / loại tiền theo nguyên tệ (VND theo tỷ lệ, phần lẻ vào khế ước
  cuối) khi tổng khai không vượt số dư TK; phần chưa chia giữ riêng; phần chỉ còn VND (đánh giá các kỳ trước khi chưa tách) chia cho các khế ước còn dư theo
  nguyên tệ. `FxRevaluation` mang `LoanId` sang `GenLine` và thêm "— khế ước {mã}" vào diễn giải.
- `PeriodEndService`: `FxBalancesAsync` (dùng chung cho job "fx" và báo cáo; `loansOnly` = chỉ 341) + `LoanBookVndAsync` (giá trị ghi sổ VND phần 341 của từng
  khế ước ngoại tệ đến ngày); job "fx" dùng số dư đã tách, ghi chú danh sách khế ước đánh giá riêng. Bút toán TG ghi `loan_id` ở dòng 341 / 335 / 635.
- `VoucherService`: chứng từ hệ thống không xét "dòng 341 của khế ước ngoại tệ phải lập đúng loại tiền" (TG ghi VND).
- `LoanScheduleEndpoints`: `InterestExpense` bỏ TG; lịch trả nợ thêm `book_vnd` (dư nợ ghi sổ VND) + `unrealized_fx` (quy đổi tỷ giá ngày xem − ghi sổ).
- `/reports/loans`: khế ước ngoại tệ — đầu kỳ / cuối kỳ ghi sổ từ `LoanBookVndAsync` (trước đây đầu kỳ = dư nợ khai × tỷ giá bình quân số dư đầu TK), vay /
  trả / lãi bỏ TG, thêm `revalued` (đánh giá lại trong khoảng) + `book_closing`, `fx_diff` = chênh lệch chưa đánh giá. Dòng "(chưa ghi khế ước)" = số dư TK 341
  ghi sổ − phần các khế ước (sửa lỗi cũ trừ dư nợ nguyên tệ khỏi tổng VND).
- Web: Báo cáo tiền vay thêm cột **Đánh giá lại tỷ giá**, **Dư nợ cuối kỳ ghi sổ**, đổi **Chênh lệch chưa đánh giá**; Lịch trả nợ khế ước ngoại tệ thêm thẻ
  **Dư nợ ghi sổ** + chênh lệch chưa đánh giá.
- Kiểm thử: `dotnet test` 493/493 (+ `LoanFxTests` 8: chia số dư đầu kỳ theo khế ước, khai vượt không chia, phần chưa khai, phần lẻ, khác bên cho vay / TK /
  loại tiền, phần chỉ còn VND, TK không có khế ước, dòng đánh giá mang khế ước); `npx tsc -b` sạch; live `tests/live/t101.py` mới (đầu kỳ 150.000 USD chia
  KA 100.000 / KB 50.000; TG 01 một dòng mỗi khế ước + diễn giải + sổ cái USD có khế ước; lịch trả nợ lãi đã ghi chi phí không gồm TG, ghi sổ khớp; báo cáo 01;
  tháng 02 KC giải ngân, KA trả gốc → chênh lệch chưa đánh giá −19,5 / −10 / −3 tr; TG 02 đúng từng khế ước, báo cáo hết chênh lệch, tổng = số dư 341; chạy lại
  không nhân đôi) đạt; hồi quy t008, t025, t045–t050, t053, t054, t064–t066, t079, t082, t084, t093 đạt; t045 sửa kỳ vọng cũ (từ 075 lịch có thêm cảnh báo
  tiền lãi đến hạn chưa trả). Đã dọn về mốc. Ảnh `tests/live/ui/erp-103-shot.js` (báo cáo tiền vay, lịch trả nợ KA 20/02, tối).

## 2026-12-10 — Claude — Nhập chứng từ chi phí mua hàng (CP) từ Excel (ERP-TRADE-IMPORT còn)
- `Domain/CostImport.cs` (mới): dòng Excel = một khoản chi phí (số tiền VND chưa thuế, thuế suất) + chứng từ nhập được cộng chi phí (số chứng từ hoặc số hoá đơn
  của hoá đơn mua / phiếu nhập kho, nhiều số cách nhau , ; xuống dòng) + mã hàng (chỉ dòng mặt hàng đó) + cách phân bổ (giá trị / số lượng, đọc chữ Việt);
  gộp theo số chứng từ (trống = mỗi dòng một chứng từ); kiểm cùng ngày / NCC / TK công nợ / hoá đơn chi phí / cách phân bổ, cần NCC trừ khi trả ngay 111x / 112x,
  tối đa 50 khoản.
- `Features/CostImportEndpoints.cs` (mới) `/cost-import` (template, columns, POST apply / post): tìm dòng hàng tồn kho của chứng từ nhập đã ghi sổ (khớp số
  chứng từ thì bỏ dòng chỉ khớp số hoá đơn; số hoá đơn khớp nhiều chứng từ → lỗi; bỏ dòng dịch vụ), gộp các dòng nhập của mọi dòng Excel cùng số, lưu qua
  `TradeService.SaveInTxAsync` loại CP trong savepoint (phân bổ, phần đã xuất vào giá vốn, thuế, kỳ khoá như lập tay); chặn số chứng từ CP trùng, hoá đơn chi phí
  trùng (NCC + ký hiệu + số); lỗi của dịch vụ "Dòng n" (dòng nhập trong chứng từ) đổi thành dòng Excel; cùng khoá advisory với nhập hoá đơn. Kết quả cùng dạng
  `/trade-import` (diễn giải nêu số dòng nhập, chứng từ nhập, cách phân bổ). Nhật ký `purchase-costs`.
- Web: `PurchaseCostImportScreen` (dùng chung `ExcelDocImport`), menu **Mua hàng → Nghiệp vụ → Nhập chi phí mua hàng từ Excel**.
- Kiểm thử: `dotnet test` 485/485 (+ `CostImportTests` 12: cách phân bổ, tách số chứng từ, gộp, kiểm đầu chứng từ, NCC / trả ngay, 50 khoản); `npx tsc -b` sạch;
  live `tests/live/t100.py` mới (tệp mẫu + cột bắt buộc; kiểm tra không ghi; 4 dòng → 3 chứng từ: theo giá trị 750.000 / 2.250.000 bỏ dịch vụ, theo số lượng
  5:10:30 qua phiếu nhập + số hoá đơn, trả ngay Có 1111, chỉ HANG2; sổ cái Nợ 1561 / 1331 – Có 331, giá trị kho tăng 4.350.000; 14 dòng lỗi → 12 chứng từ lỗi đúng
  thông báo + dòng Excel, không ghi gì; thiếu cột; kỳ khoá) đạt; đã dọn về mốc. Ảnh `tests/live/ui/erp-102-shot.js` (tệp mẫu, kiểm tra tệp đúng / tệp lỗi, tối).

## 2026-12-10 — Claude — Tệp đính kèm cho đơn hàng / tài sản / khế ước vay / đối tượng (078), giấy thanh toán tạm ứng, màn dung lượng tệp (C1 còn)
- CSDL `078_attachment_owners.sql`: `attachments.voucher_id` bỏ not null, thêm `order_id` / `asset_id` / `loan_id` / `partner_id` (khoá ngoại cascade),
  ràng buộc `attachments_one_owner` (`num_nonnulls(...) = 1`), chỉ mục từng cột chủ + `(company_id, uploaded_at)`.
- `Domain/Attachments.cs`: `AttachmentOwner` (Kind, Route, Column, Table, Label, quyền xem / sửa, NameSql có bí danh {0}) + `AttachmentOwners`
  (chứng từ, đơn hàng — quyền chứng từ; tài sản, khế ước vay, đối tượng — quyền danh mục; chỉ chứng từ theo kỳ khoá sổ), `Of`, `ByKind`, `CanDelete`.
- `AttachmentEndpoints.cs` viết lại theo chủ: GET / POST `/{vouchers|orders|assets|loans|partners}/{id}/attachments` (khoá dòng chủ khi thêm, chặn trùng
  sha256 theo chủ, tối đa 30 tệp / chủ); `/attachments/{id}/content` + DELETE kiểm quyền theo màn chủ của tệp (403 "không có quyền xem tệp của …").
  Nhật ký: tệp chứng từ giữ entity "voucher", chủ khác theo tên bảng. `GET /attachments/usage` (mới): tổng tệp / dung lượng, theo chủ, theo loại chứng từ,
  theo tháng tải lên (24 tháng, giờ VN), 50 tệp lớn nhất (chỉ loại chủ người dùng được xem, kèm tên chủ), tệp giữ tạm; quản trị: từng đơn vị + cỡ CSDL.
- `file_count` ở danh sách / chi tiết đơn hàng, danh sách tài sản, khế ước vay, đối tượng; `/advances/settlements` thêm `attach_voucher_id`
  (phiếu kế toán chi phí, không có thì chứng từ chênh lệch) + `file_count`.
- Web: `components/Attachments.tsx` thêm `owner` (AttachOwner) cho khung tệp / hộp thoại / tệp chờ; đơn đặt hàng, đơn mua, báo giá: cột Tệp, menu
  "Tệp đính kèm…", khung tệp trong form (tệp chờ khi lập mới); danh mục có `attachments` (đối tượng, tài sản / CCDC, khế ước vay): cột Tệp + khung tệp
  trong form sửa; giấy thanh toán tạm ứng: khung tệp chờ (tự nâng "Kèm theo … chứng từ gốc"), lưu xong gắn vào phiếu kế toán / chứng từ chênh lệch,
  danh sách giấy có cột Tệp; màn mới **Hệ thống → Dữ liệu → Dung lượng tệp đính kèm** (`system/AttachmentUsageScreen.tsx`, quyền xem chứng từ).
- Kiểm thử: `dotnet test` 473/473 (+ `AttachmentOwnerTests` 8: Of / ByKind / route + cột không trùng / NameOf có bí danh / quyền xoá); `npx tsc -b` sạch;
  live `tests/live/t099.py` mới (đơn / báo giá / tài sản / khế ước / đối tượng tải lên – liệt kê – tải về – chặn trùng theo chủ, file_count ở
  danh sách, kỳ khoá không áp cho đơn hàng, ràng buộc một chủ ở CSDL, đơn vị khác 404, quyền: kế toán chứng từ không xem tệp danh mục, chỉ xem danh mục
  không thêm / không xem đơn, sửa danh mục chỉ xoá tệp mình; giấy thanh toán tạm ứng gắn phiếu kế toán / phiếu thu; màn dung lượng khớp CSDL + lọc theo
  quyền + quản trị thấy từng đơn vị; nhật ký theo bảng chủ; xoá đơn / đối tượng / khế ước / tài sản xoá luôn tệp) đạt; hồi quy t088, t089 đạt; đã dọn về mốc.
  Ảnh `tests/live/ui/erp-101-shot.js` (đơn: cột Tệp + hộp thoại + tệp chờ đơn mới; khách hàng: cột + form; tài sản / khế ước có cột; tạm ứng: danh sách
  giấy + tệp chờ; dung lượng tệp sáng / tối, bấm đúp mở tệp của nơi gắn).

## 2026-12-10 — Claude — Báo cáo / kết xuất bảng rất lớn: nén phản hồi, thân kết xuất nén gzip, Excel ghi theo luồng (B1 còn)
- Đo trên `erp_load` (một năm, 183 nghìn chứng từ): sổ chi tiết TK 131 cả năm = 189.896 dòng, JSON 66 MB không nén; xuất Excel bảng đó gửi 26,6 MB JSON
  về máy chủ → vượt `client_max_body_size 25m` của nginx (413 trên máy chủ thật), trên máy dev 11 giây, tiến trình API lên ~1,5 GB (gắn `XlsxRequest` tự
  động: mỗi ô một JsonDocument riêng; ClosedXML dựng mô hình 2 triệu ô).
- API (`Program.cs`): `AddResponseCompression` gzip (ưu tiên) + Brotli, mức Optimal, `EnableForHttps`; không nén `/api/auth` (phản hồi có khoá phiên).
  Đo qua API: gzip Optimal 66 → 4,1 MB (+~0,25 s), Brotli Optimal 4,45 MB, mức Fastest gzip 6,4 / Brotli 9,6 MB (JSON ghi ra từng đoạn có flush).
  `AddRequestDecompression` + `UseRequestDecompression`: giới hạn thân áp cả sau giải nén (mặc định 30 MB). `ErrorMiddleware`: thân quá lớn → 413
  "Dữ liệu gửi lên quá lớn…" (trước: 400 kèm thông điệp tiếng Anh).
- `Infrastructure/ExportBody.cs` (mới): đọc thân kết xuất bằng một `JsonDocument`, kiểm số dòng trước khi dựng danh sách, tên thuộc tính không phân biệt
  hoa / thường; `/export/xlsx` + `/export/pdf` dùng nó, `RequestSizeLimit` 128 MB (sau giải nén). `Infrastructure/XlsxTableWriter.cs` (mới): ghi .xlsx
  theo luồng (ZipArchive Create + XmlWriter, chuỗi inline, kiểu ô dựng sẵn theo cột) giữ bố cục cũ (tên đơn vị, tiêu đề gộp ô, phụ đề, đầu cột tô nền,
  #,##0 / dd/mm/yyyy, dòng tổng, viền ngoài mảnh + trong nét chấm, cố định dòng đầu cột) + lặp dòng đầu cột khi in; bỏ ký tự XML không hợp lệ, cắt
  32.767 ký tự; chuỗi mở đầu =+-@ vẫn quote prefix. `Excel.Write` gọi bộ ghi mới, `Excel.MaxRows` 200.000 → 500.000.
- Web: `download()` nén gzip thân JSON ≥ 64 KB (CompressionStream, `Content-Encoding: gzip`); thông điệp riêng cho 413 / 502 / 503 / 504 không kèm JSON
  (trang lỗi nginx); DataGrid: "Đang tạo tệp Excel / PDF…" + khoá nút khi đang xuất, kiểm số dòng trước (`EXPORT_MAX_ROWS` Excel 500.000 / PDF 10.000).
- `deploy/nginx-erp.conf`: gzip JS / CSS / SVG, `gzip off` ở `/api/` (ứng dụng tự nén, không nén đăng nhập). `tests/load/bench.py --gzip`.
- Kết quả (docs/KIEM_THU_TAI.md): sổ chi tiết 131 năm truyền 62,9 → 3,9 MB, theo dõi thanh toán HĐ 26,9 → 1,95 MB, bảng kê chứng từ tháng 17,7 MB → 606 KB;
  xuất Excel 190 nghìn dòng gửi 3,4 MB nén, 11 s → 1,7 s, tệp 10,5 MB, bộ nhớ đỉnh ~1,5 → ~0,5 GB.
- Kiểm thử: `dotnet test` 465/465 (+ `ExportTableTests` 6: bố cục / định dạng / viền / cố định / lặp đầu cột in, bảng rộng khổ ngang + tên cột AA…,
  ký tự lạ + 40.000 ký tự + chặn công thức, 60.000 dòng + vượt giới hạn, ExportBody kiểm số dòng trước / tên thuộc tính / thân hỏng); `npx tsc -b` sạch;
  live `tests/live/t098.py` mới (32 kiểm tra: JSON nén gzip + Vary, giải nén đúng, đăng nhập không nén; Excel gửi nén — tên trang tính, tiêu đề gộp, phụ đề,
  đầu cột, cố định A6, lặp $5:$5, khổ ngang, ngày / số tiền / quote prefix, dòng cuối, dòng tổng, viền; không nén cùng nội dung; PDF gửi nén, 10.800 dòng → 400;
  200.000 dòng thân 27,4 MB gửi nén 3,4 MB → Excel đọc được dòng cuối; 500.001 dòng → 400; bom nén 200 MB → 413, bom 40 MB vào /vouchers → 413, gzip hỏng
  → 400) đạt; hồi quy t041 (xuất Excel / PDF tờ khai) đạt; đã dọn về mốc. Ảnh `tests/live/ui/erp-100-shot.js` (phản hồi gzip, thân xuất gzip, đang tạo tệp,
  PDF 11.001 dòng báo ngay không gửi, giao diện tối). Không có migration.

## 2026-12-09 — Claude — Lưu chứng từ trong lúc đang tính lại giá xuất / tỷ giá ghi sổ không bị mất dấu "cần tính lại" (B2 còn, A1)
- Lỗi (tái hiện bằng t097 trên bản cũ): "Tính giá xuất kho" là giao dịch dài, đọc dấu `cost_recalc_state.dirty_from` ở cuối rồi chuyển dấu nằm trong khoảng
  vừa tính sang sau khoảng. Phiếu mua lùi ngày 15/01 lưu trong lúc phiên tính 01–03 đang chạy (đã qua tháng 1): trigger bỏ qua vì dấu cũ 06/01 đã sớm hơn
  → phiên tính xoá dấu (01/04) dù giá vốn HĐ 10/01 vẫn theo bình quân chưa gồm lô 15/01 (1.018.182 thay vì 1.325.000) — kiểm tra trước khoá sổ báo đạt sai.
  "Tính lại tỷ giá ghi sổ" (so-và-ghi `dirty_from`) cùng lỗi khi chứng từ đổi có ngày ≥ dấu cũ hoặc chưa commit lúc phiên tính ghi dấu; xem trước còn
  xoá dấu SAU khi đã nhả khoá.
- Migration `077_recalc_concurrent_changes.sql`: `conc_seq` / `conc_from` cho `cost_recalc_state` và `fx_book_state`; bảng `cost_recalc_pending` /
  `fx_book_pending` + constraint trigger hoãn (deferred) áp dòng chờ lúc giao dịch lưu commit (dirty_from = min, conc_seq + 1, conc_from = min);
  `mark_cost_dirty` / `mark_fx_book_dirty` lấy khoá advisory chia sẻ (77001 / 77002, id đơn vị): được → như cũ; không được (đang có phiên tính) → ghi dòng
  chờ. Không giữ khoá dòng trạng thái suốt giao dịch lưu → không deadlock với phiên tính.
- `Infrastructure/RecalcLock`: phiên tính giữ khoá riêng; đã có phiên tính khác → 409 "Đang có người tính…"; chỉ có giao dịch lưu đang giữ khoá chia sẻ →
  chờ chúng commit (phiên tính thấy đủ dữ liệu). `TradeService.RecalcCostAsync`: đọc conc_seq đầu phiên; cuối phiên "for update", conc_seq đổi → dấu
  = min(DirtyAfterRecalc, conc_from) (`CloseCheckRules.WithConcurrent`), trả `changed_from`, ghi nhật ký. `FxBookEndpoints`: khoá mới thay khoá
  hashtext cũ; xem trước tính trong savepoint rồi huỷ, ghi dấu khi vẫn giữ khoá (trước: rollback rồi mới xoá dấu); `Result.ChangedFrom`.
- Web: Tính giá xuất kho / hộp thoại Tính lại tỷ giá ghi sổ báo "có chứng từ thay đổi trong lúc đang tính từ ngày … — cần tính lại".
- Kiểm thử: `dotnet test` 459/459 (+ `PeriodCloseCheckTests.Changes_saved_while_recalculating_keep_the_dirty_mark`); `npx tsc -b` sạch; live
  `tests/live/t097.py` mới (17 kiểm tra — psql giữ khoá dòng chứng từ cuối khoảng để phiên tính dừng giữa chừng, lưu chứng từ lùi ngày trong lúc đó:
  dấu giữ 15/01 / 07/03, `changed_from`, lần tính thứ hai 409, lưu không phải chờ, tính lại hết dấu, không còn dòng chờ; `T097_SECOND=0` để tái hiện
  trên bản cũ) đạt; hồi quy t087, t090, t084, t091, t009 đạt; đã dọn về mốc (t087 dọn tay — không xoá nhật ký).

## 2026-12-09 — Claude — C4: dự báo dòng tiền thêm thuế các kỳ chưa phát sinh (ERP-FORECAST-TAX)
- `Domain/TaxForecast.cs` (mới, thuần): `NetVat` — kỳ GTGT chưa có bút toán khấu trừ (KT) trừ thuế đầu vào còn trên TK 133 tại cuối kỳ (kỳ đang mở: đến
  ngày xem), xét theo thứ tự kỳ, phần đầu vào đã dùng cho kỳ trước không dùng lại; kỳ đã KT giữ nguyên. `History` — tối đa 3 kỳ đã kết thúc gần nhất,
  bỏ các kỳ đầu chưa phát sinh loại thuế đó. `Estimate` — kỳ có hạn nộp trong khoảng dự báo: kỳ đã kết thúc = Expected − số ghi nhận (chỉ TNDN quý chưa
  ghi nhận: lợi nhuận quý × thuế suất), kỳ đang mở / kỳ sau = bình quân − số đã ghi nhận; số nộp trước / nộp thừa chưa gán kỳ (Advance) trừ vào kỳ ước
  tính sớm nhất. `Periods` — các kỳ khai từ kỳ phát sinh đầu tiên (mọi kỳ đã kết thúc + kỳ sau có hạn trong khoảng). `CitOf`.
- `CashForecast`: loại khoản mới `taxe` (thuế ước tính) + `CashRow.TaxEstOut`, tồn cuối trừ cả thuế ước tính.
- `/reports/cash-forecast`: tham số `includeTaxEstimates` (mặc định bật); phần thuế tách thành `TaxItemsAsync`: khoản thuế còn nợ GTGT kỳ chưa khấu trừ
  ghi "(đã trừ thuế đầu vào chưa khấu trừ X)"; ước tính GTGT (thuần), TNDN, TNCN, TTĐB, bảo vệ môi trường, tài nguyên (không ước tính loại phải nộp ngay);
  lợi nhuận quý = Σ Có − Nợ TK 511 / 515 / 521 / 632 / 635 / 641 / 642 / 711 / 811 trừ chứng từ KC. Kỳ tính từ ngày ghi sổ đầu tiên (không trước ngày bắt
  đầu). Cảnh báo: loại thuế đã có số ở kỳ đang mở mà chưa có kỳ kết thúc có phát sinh; khoản chi định kỳ tên có "thuế" / TK 333x (tính trùng). Trả thêm
  `tax_est_out` mỗi kỳ. Màn Theo dõi nộp thuế không đổi (vẫn theo sổ + cảnh báo chưa khấu trừ). Không ước tính TNDN theo mức tối thiểu 80% / 75%.
- Web Dự báo dòng tiền: ô "thuế kỳ tới (ước tính)", dòng "Nộp thuế ước tính (kỳ đang mở, kỳ sau)", loại "Chi — thuế ước tính", cột "Chứng từ / đơn / căn cứ"
  rộng hơn, ghi chú cách ước tính; sửa bảng bị co (che dòng tồn quỹ cuối kỳ khi nhiều cảnh báo) — bảng / biểu đồ không co, khung báo cáo cuộn dọc.
- Kiểm thử: `dotnet test` 458/458 (+ `TaxForecastTests` 8: trừ đầu vào một lần, đầu vào lớn hơn đầu ra / nộp một phần, kỳ đã kết thúc ngoài khoảng vẫn lấy
  bình quân, bình quân 3 kỳ − số ghi nhận, nộp trước trừ kỳ sớm nhất / chưa lịch sử, bỏ kỳ đầu chưa phát sinh, TNDN theo lợi nhuận, dòng riêng);
  `npx tsc -b` sạch; live `tests/live/t096.py` mới (17 kiểm tra: cảnh báo chưa lịch sử, theo dõi nộp thuế giữ số sổ, TNDN quý 3 theo lợi nhuận 100 tr × 20%,
  GTGT tháng 11 quên khấu trừ 33 − 9, tháng 12 15 − 4, ước tính GTGT 22.666.667 / TNCN 3 tr trừ 1 tr nộp thừa / TNDN quý 4, cộng theo kỳ, tắt ước tính,
  khoản định kỳ trùng, ghi nhận TNDN 18 tr) đạt; hồi quy t046 (sửa kỳ vọng: thêm GTGT ước tính 10 tr / kỳ), t050, t051, t052, t093 đạt; đã dọn về mốc
  (dọn tay t046 / t050 / t051 / t052 — không xoá nhật ký). Ảnh `tests/live/ui/erp-099-shot.js`. Không có migration.

## 2026-12-09 — Claude — C2: nhập sao kê ngân hàng XML ISO 20022 camt.053 (kèm camt.052 / camt.054)
- `Domain/Camt053.cs`: đọc BkToCstmrStmt / Stmt (camt.053), BkToCstmrAcctRpt / Rpt (camt.052), BkToCstmrDbtCdtNtfctn / Ntfctn (camt.054), mọi phiên bản
  (.001.02 … .001.13) — đọc theo tên phần tử, bỏ namespace. Tài khoản IBAN / Othr/Id, loại tiền Acct/Ccy (không có thì của số dư / giao dịch); số dư đầu
  OPBD (không có thì PRCD), cuối CLBD, DBIT = âm. Chỉ giao dịch đã ghi sổ (Sts BOOK; PDNG / INFO bỏ + cảnh báo); CRDT +, DBIT − (kể cả bút toán đảo);
  ngày = BookgDt (không có thì ValDt). Ntry gộp nhiều TxDtls (chuyển lương…) tách mỗi TxDtls một dòng khi số tiền cùng loại tiền cộng đúng số Ntry.
  Diễn giải RmtInf/Ustrd → Strd/CdtrRefInf/Ref → AddtlTxInf → AddtlNtryInf; đối tác: tiền vào Dbtr, tiền ra Cdtr (Nm / Pty/Nm); tham chiếu ngân hàng
  AcctSvcrRef, khác EndToEndId / TxId / NtryRef (bỏ NOTPROVIDED). Nhiều Stmt cùng tài khoản gộp theo ngày (cảnh báo đứt quãng số dư), mỗi tài khoản một
  sao kê. An toàn: cấm DTD / thực thể ngoài (XmlReader DtdProcessing.Prohibit, không XmlResolver).
- `/bank-statements/import`: tệp không phải Excel đọc thành byte; đầu tệp là XML camt → Camt053 (tệp nhiều tài khoản: lấy sao kê đúng số tài khoản đang
  nhập, không có thì báo lỗi), không thì MT940 như cũ. `format` trả `camt.053` / `camt.052` / `camt.054`; kiểm loại tiền, số tài khoản, số dư như MT940.
- Web: nút "Nhập sao kê (Excel, MT940, camt.053)" nhận .xml, thông báo "từ tệp XML camt.053", hướng dẫn định dạng; bảng sao kê thêm cột "Đối tác (sao kê)"
  (trước chưa hiện — MT940 cũng có).
- Kiểm thử: `dotnet test` 450/450 (+ `Camt053Tests` 5: hai ngày cùng tài khoản đảo thứ tự, tách chuyển lương, bản .02 PRCD / AmtDtls / không tách khi
  lệch, nhiều tài khoản, đứt quãng, camt.054 / .052, chặn DTD / XML khác / hỏng); `npx tsc -b` sạch; live `tests/live/t095.py` mới (27 kiểm tra: chặn sai
  loại tiền, DTD, pain.001, XML hỏng; nhập camt.053 hai ngày → 4 dòng, tự khớp 2, số dư 100 tr → 104.989.000, bỏ 1 giao dịch chờ; nhập lại 409; tệp
  hai tài khoản lấy đúng BIDV, không có tài khoản → 400; lệch số dư / khác tài khoản cảnh báo; camt.054) đạt; t081 (MT940) chạy lại đạt; đã dọn về mốc
  (dọn tay, không xoá nhật ký). Ảnh `tests/live/ui/erp-098-shot.js`. Không có migration.

## 2026-12-09 — Claude — ERP-GAPS A5: nhắc nợ TK 136 / 138 (1388) và nhắc nhà cung cấp giao hàng cho khoản trả trước (dư Nợ 331)
- Migration `076_other_debt_reminders.sql`: `company_settings.prepay_days` (1–365, mặc định 30 — hạn giao hàng / xuất hoá đơn của khoản trả trước),
  `mail_settings.remind_other` (tự nhắc 136 / 138, dùng số ngày nhắc lại của nhắc nợ khách hàng), `remind_prepay` + `remind_prepay_days` (1–90, mặc định 7).
- `DebtAging.Prepaid`: số dư ngược chiều (Advance của tuổi nợ) gán cho chứng từ ghi giảm mới nhất trước, mỗi chứng từ không quá phần còn dư sau đối trừ
  đích danh; thiếu thì phần còn lại là số dư đầu kỳ (ngày bắt đầu). Hạn = `vouchers.due_date` của chứng từ trả tiền, trống thì ngày trả + `prepay_days`.
  `AgingPartner.Prepaid` / `PrepaidOverdue`; báo cáo tuổi nợ trả thêm `prepaid` (khi xem một đối tượng / chi tiết) và `prepay_days`.
- `DebtReminderService` theo TK: `AccountOf` nhận 131x / 136x / 138x / 331x (khác → 400), `BuildForAsync` (331 → `PrepaymentReminders`: thư cố định
  "đề nghị giao hàng / xuất hoá đơn", bảng chứng từ trả tiền, nội dung, hạn, số trả trước, quá hạn; còn lại → mẫu thư nhắc nợ), `SendOneAsync(…, account)`
  kèm biên bản đối chiếu của đúng TK, mail_log kind `prepay-reminder`, debt_reminders ghi TK. Lượt tự động `RunAccountAsync` theo từng TK (131 khi bật
  nhắc nợ, 136 + 138 khi bật remind_other, 331 khi bật remind_prepay); "đã nhắc gần đây" so theo nhóm TK (`like 'TK%'`).
- `/debt-reminders/preview` + `/send` nhận `account`; `POST /ap/prepayment-due` (đặt / bỏ hạn giao hàng của chứng từ trả tiền có Nợ 331, không sửa bút toán,
  nhật ký `prepay-due`); việc cần làm `other-overdue` (136 / 138 quá hạn → Tuổi nợ phải thu khác) và `prepay-overdue` (trả trước quá hạn → Tuổi nợ phải trả).
- Web: menu mới **Tuổi nợ phải thu khác** (`ar/aging-other`, TK 138, đổi 136 được); chuột phải ở tuổi nợ phải thu khác gửi thư theo TK đang xem; tuổi nợ
  phải trả: "Nhắc giao hàng / hoá đơn cho khoản trả trước…", chi tiết NCC có bảng khoản trả trước + "Đặt hạn"; hộp thư nhắc ghi TK, xem biên bản đúng TK;
  Thư nhắc nợ đã gửi lọc theo TK (131 / 136 / 138 / 331 / 141); Cấu hình thư có 2 cờ mới; Tuỳ chọn đơn vị có số ngày trả trước.
- Kiểm thử: `dotnet test` 445/445 (+ `Prepaid_goes_to_latest_payments_first_then_opening`, `DebtReminderAccountTests` 13); `npx tsc -b` sạch; live
  `tests/live/t094.py` mới (94 kiểm tra: NCC1 trả trước 2 lần + nhận hàng 30tr → BN 15/09 còn 20tr quá hạn, PC 25/11 chưa đến hạn; đổi số ngày 15 → NCC2
  quá 4 ngày; đặt / bỏ hạn riêng; việc cần làm; xem trước / gửi tay 1388, 136, 331 (kèm PDF); TK sai bị chặn; lượt tự động gửi 131 / 136 / 138 / 331, chạy
  lại không gửi trùng) đạt; t022, t048, t083 chạy lại đạt; đã dọn về mốc (dọn tay, không xoá nhật ký). Ảnh `tests/live/ui/erp-097-shot.js`.

## 2026-12-09 — Claude — ERP-GAPS A4: lãi chậm trả trên tiền lãi khế ước vay (≤ 10%/năm)
- Migration `075_loan_late_interest.sql`: `loan_contracts.late_interest_rate` (%/năm, 0–10, trống = không tính). Danh mục khế ước có ô "Lãi chậm trả trên
  tiền lãi"; kiểm 0–10%, tối đa 4 số lẻ (`LoanRules.MaxLateInterestRate`).
- `LoanRules.OverdueInterestOn` (tiền lãi theo lịch của các kỳ có hạn trước ngày d, từ ngày dùng phần mềm, trừ tiền lãi đã trả luỹ kế đến hết ngày d) +
  `InterestLeft` (tiền lãi còn phải trả từng kỳ, trừ dần từ kỳ sớm nhất). Tiền lãi đã trả = Nợ 335 / 635 của khế ước có TK đối ứng khác 335 / 635 (bút toán
  trích lãi không tính), bỏ đánh giá tỷ giá (`InterestPaidAsync`). Lãi chậm trả = tổng tiền lãi quá hạn từng ngày × lãi suất / 365 (dùng lại `PenaltyInterest`).
- `InterestAsync` trả `LoanInterest(Normal, Penalty, Late)`; trích lãi vay cuối tháng (LV) cộng lãi chậm trả, diễn giải "(gồm …, lãi chậm trả trên tiền lãi X)",
  khế ước chỉ có lãi chậm trả cũng được xét.
- Lịch trả nợ: cột "Lãi còn phải trả" từng kỳ; tình trạng tính cả tiền lãi (kỳ đã trả gốc nhưng chưa trả lãi → Quá hạn; kỳ chưa đến hạn không còn hiện
  "Đã trả" chỉ vì gốc = 0 như vay trả gốc cuối kỳ); `overdue_interest` / từ ngày / số ngày, `month_late`, `interest_due` (gợi ý số lãi trả nợ), cảnh báo
  tiền lãi chưa trả (+ nhắc khai lãi chậm trả nếu khế ước chưa khai). Sửa thêm: gợi ý lãi khi trả nợ không cộng trùng lãi tháng đã trích (`month_booked`).
- Dự báo dòng tiền: kỳ quá hạn gồm cả tiền lãi theo lịch chưa trả (cả khi đã trả hết gốc); kỳ tới lấy tiền lãi chưa trả trước; nhãn "(quá hạn)" thay
  "(gốc quá hạn)". t046 cập nhật kỳ vọng (từ 01/05: + lãi kỳ 2, 3 chưa trả).
- Web: màn Lịch trả nợ vay có thẻ "Tiền lãi quá hạn" (từ ngày, số ngày, lãi chậm trả tháng này), dòng tiêu đề ghi lãi chậm trả, thẻ lãi đã trích tách phần
  đã ghi chi phí; danh mục khế ước có ô mới.
- Kiểm thử: `dotnet test` 431/431 (+ `Late_interest_on_unpaid_scheduled_interest`); `npx tsc -b` sạch; live `tests/live/t093.py` mới (lãi chậm trả 10,5% / âm /
  5 số lẻ bị chặn; lịch ngân hàng 3 kỳ: trả gốc đúng hạn, lãi chậm → 09/02 tiền lãi quá hạn 1,2 tr 8 ngày, lãi chậm trả 2.630; trả 700.000 → 28/02 còn 500.000,
  lãi chậm trả 5.233; L2 không khai → chỉ cảnh báo; dự báo dòng tiền có tiền lãi quá hạn; LV tháng 02 = 736.438 + 5.233; trả đủ → hết quá hạn, kỳ 1–2 đã trả,
  LV tháng 03 không còn lãi chậm trả) đạt; t079, t046, t025 chạy lại đạt; đã dọn về mốc (dọn tay, không xoá nhật ký). Ảnh `tests/live/ui/erp-096-shot.js`.

## 2026-12-09 — Claude — ERP-GAPS A3: thuế TTĐB được khấu trừ của nguyên liệu tự lên tờ khai 01/TTĐB
- TTĐB nguyên liệu mua trong nước (mua trực tiếp của cơ sở sản xuất): dòng hoá đơn mua không nhập khẩu nay lưu `trade_lines.excise_rate` / `excise_tax`
  (`SalesTaxRules.Material`: số nhập tay hoặc giá chưa GTGT × TS / (100 + TS), không vượt giá mua) — chỉ để khấu trừ, KHÔNG hạch toán (giá kho giữ nguyên).
  Nhập khẩu vẫn như 058 (TTĐB đã nộp, Có 3332).
- `Domain/ExciseDeduction.cs` (`ExciseDeductionRules.Compute`): nguyên liệu = mặt hàng trong định mức (item_boms) có dòng mua TTĐB > 0; các lần nhập = tồn
  đầu kỳ (TTĐB 0) + dòng mua (bớt phần trả lại người bán theo dòng gốc); nguyên liệu dùng = dòng HD / TL của thành phẩm × định mức × (1 + hao hụt), TL âm.
  Nhập trước xuất trước, tính lần lượt từng tháng trước kỳ (hàng nhập đến cuối tháng đó) rồi đến kỳ đang xem; chỉ phần dùng cho hàng bán chịu TTĐB được
  khấu trừ (xuất khẩu dùng nguyên liệu nhưng không được trừ); dùng âm chuyển kỳ sau; thiếu hàng nhập → cảnh báo, phần thiếu không được trừ. Chia cho
  thành phẩm theo số nguyên liệu dùng, rồi cho dòng tờ khai theo số lượng, không vượt thuế TTĐB của dòng (cảnh báo).
- Migration `074_excise_deductions.sql`: bút toán khấu trừ theo tháng (đơn vị + tháng duy nhất, số tiền, TK Có, phiếu). `GET /tax/excise` thêm cột
  Được khấu trừ / Phải nộp theo mặt hàng, bảng nguyên liệu, `total_deductible`, `total_payable`, bút toán đã lập + cảnh báo khi số đã lập khác số tính lại.
  `POST /tax/excise/deduction` (lập / lập lại: PK ngày cuối tháng Nợ 3332 / Có 632 hoặc TK chọn; số 0 → gỡ), `DELETE /tax/excise/deduction`.
  Phiếu khấu trừ bị khoá sửa / xoá / bỏ ghi sổ tay (`EnsureNotAssemblyCost`).
- Web: hoá đơn mua trong nước có bảng "TTĐB nguyên liệu (được khấu trừ)" (TS TTĐB %, TTĐB đã trả — trống = tự tính; giá tính TTĐB); màn Thuế TTĐB có KPI
  phải nộp sau khấu trừ, cột Được khấu trừ / Phải nộp, bảng nguyên liệu, thanh bút toán khấu trừ (mở phiếu, Lập / Lập lại, Xoá); vùng báo cáo cuộn được.
- Kiểm thử: `dotnet test` 430/430 (+5 `ExciseDeductionTests`: FIFO + tồn đầu + xuất khẩu, tháng trước chỉ dùng hàng nhập đến cuối tháng + thiếu hàng,
  trả lại chuyển kỳ, chia nhiều thành phẩm + làm tròn, `SalesTaxRules.Material`); `npx tsc -b` sạch; live `tests/live/t092.py` mới (lỗi nhập TTĐB nguyên liệu,
  mua trong nước 3.000.000 không ghi 3332, nhập khẩu 10.000.000; bán 120 / xuất khẩu 40 / trả 10 → khấu trừ 1.650.000, bảng nguyên liệu; tháng 4 theo FIFO
  3.250.000; PK Nợ 3332 / Có 632 ngày 31/03, sửa / xoá / bỏ ghi sổ tay bị chặn; bán thêm → cảnh báo lệch → lập lại 1.800.000 thay phiếu cũ, tháng 4 tính lại
  3.600.000; TK Có chọn 711, TK không có bị chặn; xoá; sổ cái 3332) đạt; t009, t010 chạy lại đạt; đã dọn về mốc (không xoá nhật ký). Sửa lỗi tràn decimal khi
  định mức có hao hụt (làm tròn 6 số lẻ trong SQL). Ảnh `tests/live/ui/erp-095-shot.js` (tháng 3 có bút toán, tháng 4 chưa lập, hoá đơn mua, giao diện tối).

## 2026-12-09 — Claude — ERP-GAPS A2: chi phí mua về sau cho dòng nhập FIFO đã trả lại nhà cung cấp một phần
- Trước: CP vào dòng nhập tính giá nhập trước xuất trước đã có phiếu trả lại theo dòng gốc → lỗi "hạch toán bằng phiếu kế toán"; tính giá xuất kho cũng
  lỗi nếu phiếu trả lại ghi lùi ngày trước CP.
- Migration `073_late_cost_returned.sql`: `trade_lines.returned_qty` (dòng CP: số đã trả lại nhà cung cấp theo dòng gốc trước CP — phần cuối lô; nằm trong
  `sold_qty`).
- `TradeService.SoldBefore` trả (không còn trong kho, đã trả lại): FIFO = phần hàng đợi đã xuất tới lô (đầu lô, tối đa phần lô còn sau khi trả) + phần cuối lô
  đã trả lại → phần chi phí của cả hai vào 632 ngay trên CP (như hàng đã bán), phần vào kho chỉ rải cho hàng còn trong kho.
  `TradeRules.LotLayers(qty, value, [(SoldAt, Value, Returned)])`: chi phí rải cho đoạn (SoldAt, qty − Returned] — trả lại tiếp sau CP lấy cuối lô có chi phí,
  phần đã trả trước CP không nhận. Bỏ chặn.
- `LateCosts` chỉ lấy CP hạch toán trước chứng từ đang tính (ngày, số thứ tự): phiếu trả lại / xuất ghi lùi ngày trước CP không nhận chi phí của CP sau đó
  (trước đây phiếu trả lại ghi lùi ngày lấy cả phần chi phí của CP). CP cũ trở thành lệch → trigger 069 đánh dấu, Tính giá xuất kho dựng lại CP (tách lại phần
  đã trả vào 632) → tồn kho khớp sổ.
- Web: chú thích "vào giá vốn" của dòng CP ghi rõ số đã xuất / đã trả lại nhà cung cấp; chi tiết chứng từ trả `returned_qty`.
- Kiểm thử: `dotnet test` 425/425 (+ `Late_cost_after_partial_return_spreads_only_over_units_still_in_stock`, các bài `LotLayers` cũ thêm phần trả = 0);
  `npx tsc -b` sạch; live `tests/live/t091.py` mới (bán 3, trả 2 theo dòng gốc, CP 700.000 → 350.000 vào 632 + 350.000 vào kho cho 5 cái, bán 4 × 170.000,
  trả thêm 1 = 170.000, tồn 0 / 0, trả quá bị chặn; CP trước rồi phiếu trả ghi lùi ngày → 200.000 không nhận chi phí, đánh dấu tính giá, tính giá xuất kho →
  CP 200.000 vào 632 + 800.000 vào kho, bán 8 × 200.000, tồn 0; tính lại lần nữa không đổi, sổ cái 156 = 0) đạt; t009, t010 (FIFO + CP + trả lại) chạy lại
  đạt; đã dọn về mốc (không xoá nhật ký). Không chụp ảnh (giao diện chỉ đổi chú thích).

## 2026-12-09 — Claude — ERP-GAPS A1: tỷ giá ghi sổ tính lại khi xoá / huỷ / bỏ ghi sổ chứng từ ngoại tệ
- Migration `072_fx_book_state.sql`: bảng `fx_book_state` (đơn vị → `dirty_from` "cần tính lại từ ngày", lần tính lại cuối + người tính); hàm
  `mark_fx_book_dirty` + trigger câu lệnh trên `ledger_entries` (thêm / xoá dòng `currency <> 'VND'`, bảng chuyển tiếp, gom theo đơn vị) và trigger dòng
  trên `opening_balances` ngoại tệ. Chỉ đánh dấu khi đơn vị dùng tỷ giá ghi sổ VÀ có chứng từ ngoại tệ (không phải chứng từ hệ thống) từ ngày đó trở đi
  ngoài chính chứng từ vừa đổi → nhập tuần tự không đánh dấu; chứng từ thứ hai cùng ngày có đánh dấu (số dư tính cả bút toán cùng ngày). Giữ ngày nhỏ nhất.
  Tính lại đặt `erp.fx_recalc = on` trong giao dịch để không tự đánh dấu. Chỉ mục `ix_vouchers_fc_posting`.
- `FxBookEndpoints`: `/recalc` thật xoá dấu nếu khoảng tính lại phủ ngày đánh dấu (`FxBookRules.DirtyAfterRecalc`: tính tới ngày T → dấu chuyển sang T + 1;
  dấu bị đặt lại trong lúc tính thì giữ — so `dirty_from` đã đọc); xem trước không có gì đổi cũng xoá dấu; kết quả có `dirty_from`. Mới `GET /fx-book/state`.
- Bút toán huỷ không còn bị bỏ qua: tính lại chứng từ gốc xong thì **sao lại** bút toán huỷ (VND dòng chính đảo Nợ / Có + dòng chênh lệch của gốc) → hai
  chứng từ luôn triệt tiêu; bút toán huỷ đã bị sửa tay (dòng không khớp) → bỏ qua + báo "kiểm tra tay"; kỳ khoá → lỗi. Đếm vào số chứng từ xét.
  `VoucherService.ApplyBookRatesAsync`: số dư của chứng từ không tính bút toán huỷ của chính nó (huỷ cùng ngày không làm đổi tỷ giá chứng từ gốc).
- Kiểm tra trước khi khoá sổ: mục mới "Chưa tính lại tỷ giá ghi sổ" (mức cao, chỉ đơn vị tỷ giá ghi sổ, khi ngày đánh dấu ≤ cuối tháng và tháng có
  chứng từ ngoại tệ từ ngày đó), mở Thực hiện cuối kỳ. Việc cần làm: "Tỷ giá ghi sổ cần tính lại từ ngày …".
- Web: sau xoá / ghi sổ / bỏ ghi sổ chứng từ ngoại tệ (danh sách tiền, tổng hợp, mua, bán), lập bút toán huỷ, chuyển chứng từ vào sổ cái → nếu bị đánh
  dấu thì hỏi "Xem trước / Để sau" → mở hộp tính lại từ ngày đánh dấu. Hộp tính lại có dải "cần tính lại từ ngày … · Dùng ngày này" / "đã khớp — tính lại
  lần cuối …". Thực hiện cuối kỳ có bước **Tính lại tỷ giá ghi sổ** (trước Đánh giá chênh lệch tỷ giá, chỉ đơn vị tỷ giá ghi sổ). `confirmDialog` nhận `cancelText`.
- Kiểm thử: `dotnet test` 424/424 (+ `Dirty_mark_after_recalc_depends_on_range`, `Fx_book_recalc_only_for_book_mode_and_vouchers_in_month`); `npx tsc -b`
  sạch; live `tests/live/t090.py` mới (tỷ giá giao dịch không đánh dấu, xoá → kiểm tra trước khoá + việc cần làm → xem trước không xoá dấu → tính lại xoá,
  tuần tự / cùng ngày, bỏ ghi sổ + tính lại một khoảng chuyển dấu, huỷ + sửa chứng từ đầu tháng → bút toán huỷ sao lại triệt tiêu VND + nguyên tệ,
  huỷ cùng ngày không đổi, bút toán huỷ sửa tay bị báo, số dư đầu kỳ ngoại tệ, nháp không đánh dấu) đạt; t084 (bước bút toán huỷ giờ tính lại cả cặp) và
  t082 chạy lại đạt; ảnh `tests/live/ui/erp-094-shot.js <tên> <cid>` (sau `t090.py run`) — hỏi tính lại, hộp tính lại, bước cuối kỳ chưa xong / đã khớp,
  giao diện tối; đã dọn về mốc (không xoá nhật ký).

## 2026-12-09 — Claude — ERP-PINV-ZIP (C3): nhập gói hoá đơn mua (ZIP / XML + PDF) → tệp đính kèm chứng từ
- Migration `071_attachment_staging.sql`: `attachment_staging` (token uuid, đơn vị, người tải, tên, loại, dung lượng, sha256, nội dung) — tệp giữ tạm
  chờ lập hoá đơn; tự xoá sau 1 ngày (dọn mỗi lần tải gói); tối đa 1 GB giữ tạm / đơn vị.
- `Domain/InvoiceBundle.cs` (thuần): giải nén ZIP (thư mục, ZIP lồng ≤ 3 lớp), chặn ZIP bom (≤ 1000 tệp, ≤ 200 MB thực giải nén — đếm byte đọc,
  không tin kích thước khai báo — XML ≤ 5 MB, PDF ≤ 10 MB, ZIP lồng ≤ 25 MB), bỏ tệp rác (`__MACOSX/`, `._*`, `.DS_Store`, `Thumbs.db`),
  tên an toàn (bỏ `..`), trùng đường dẫn thêm " (2)". Ghép PDF ↔ XML: cùng thư mục + cùng tên → cùng tên thư mục khác (xml/ + pdf/) →
  số hoá đơn trong tên PDF (cùng thư mục) → thư mục / ZIP chỉ một hoá đơn → số hoá đơn cả gói; nhiều hoá đơn cùng số cần ký hiệu / MST trong tên;
  không chắc → để người dùng chọn.
- `PurchaseXmlEndpoints`: tách phần đọc thử thành `ParseLookup` (danh mục hàng / MST đơn vị đọc một lần cho cả gói; `/parse` trả về như cũ).
  Mới `POST /purchase-xml/parse-batch` (nhiều tệp ZIP / XML / PDF): `invoices[{file, attachments (XML gốc đứng đầu + PDF đã ghép), data (như /parse)}]`,
  `unmatched` (PDF chưa ghép), `failed` (XML không đọc được), `skipped` (lý do); bỏ tệp trùng nội dung. `GET /purchase-xml/staged/{token}`
  (chỉ người tải lên, nosniff). `/create` nhận thêm `attachment_tokens` (tuỳ chọn) → chuyển thành `attachments` của hoá đơn mua trong cùng giao dịch
  (chỉ token của chính người dùng + đơn vị, bỏ trùng sha, tối đa 30 tệp, token hết hạn / đã dùng → cảnh báo, không chặn), trả `attachments_added`,
  nhật ký attach. Lập lỗi (trùng 409…) → rollback, tệp giữ tạm còn nguyên.
- Web `PurchaseXmlScreen`: chọn / kéo thả ZIP / XML / PDF (mỗi ZIP một lần gửi; tệp rời gom theo tên, ≤ 20 MB / lần), mỗi thẻ hoá đơn có
  dãy tệp sẽ đính kèm (xem trước, bỏ ra), khung "tệp chưa gắn với hoá đơn" chọn hoá đơn để gắn, danh sách tệp bỏ qua / lỗi, hoá đơn tải lại
  gộp vào thẻ cũ. `api.ts` thêm `uploadMany`; `AttachmentViewer` nhận `content_url` (xem tệp giữ tạm), `TypeIcon` dùng chung.
- Kiểm thử: `dotnet test` 422/422 (+11 `InvoiceBundleTests`); `npx tsc -b` sạch; live `tests/live/t089.py` (gói thư mục + ZIP lồng + xml/ pdf/ +
  số hoá đơn trong tên, tệp rác / lạ / XML không phải hoá đơn / PDF hỏng / trùng nội dung, xem tệp giữ tạm, lập kèm 3 tệp đúng từng byte + nhật ký +
  cột Tệp, token đã dùng / lạ, token người khác, trùng 409 rollback, ZIP hỏng, ZIP bom 2 KB → 270 MB, > 1000 tệp, /parse + /create cũ) đạt;
  t056 chạy lại đạt; ảnh `tests/live/ui/erp-093-setup.py setup` + `erp-093-shot.js <tên> <cid>` (`CHANNEL=msedge`) — trang trống, gói đã đọc,
  xem PDF chưa gắn, gắn + lập, hộp thoại tệp của chứng từ, giao diện tối; đã dọn về mốc (không xoá nhật ký).

## 2026-12-09 — Claude — ERP-ATTACH (C1): tệp đính kèm chứng từ
- Migration `070_attachments.sql`: `attachments` (đơn vị, chứng từ — xoá chứng từ xoá tệp, tên, loại, dung lượng, sha256, người / lúc tải)
  + `attachment_data` (nội dung bytea, storage external — không nén lại ảnh / PDF). Lưu trong CSDL → có trong bản sao lưu pg_dump.
- `Domain/Attachments.cs` (`AttachmentRules`): danh sách loại nhận (PDF, JPG/PNG/GIF/WEBP, HEIC/TIFF, XML, TXT/CSV, DOC/XLS/DOCX/XLSX, ZIP),
  kiểm chữ ký đầu tệp khớp đuôi (HTML đổi đuôi .pdf bị chặn; không nhận HTML / SVG / tệp chạy), tối đa 10 MB / tệp, 30 tệp / chứng từ,
  tên tệp an toàn (bỏ đường dẫn, ký tự cấm, chuẩn NFC, ≤ 200 ký tự), kiểu xem trước (pdf / image / text / null).
- `Features/AttachmentEndpoints.cs`: `GET/POST /vouchers/{id}/attachments`, `GET /attachments/{id}/content` (loại theo danh sách cho phép,
  `X-Content-Type-Options: nosniff`, tên UTF-8), `DELETE /attachments/{id}`. Quyền: xem = xem chứng từ; thêm = sửa chứng từ; xoá = người tải lên
  hoặc người có quyền ghi sổ. Kỳ đã khoá: chỉ xem. Chặn trùng nội dung trong cùng chứng từ (khoá dòng chứng từ khi thêm). Nhật ký attach / detach.
  Danh sách chứng từ (`/vouchers`, `/trade-vouchers`) thêm `file_count`.
- Web `components/Attachments.tsx`: khung tệp trong form chứng từ (VoucherEditor, TradeEditor) — kéo thả / chọn nhiều tệp; chứng từ mới giữ tệp
  "chờ lưu" rồi tải lên ngay sau khi lưu (`finishPending`, lỗi tệp báo riêng, chứng từ vẫn lưu); trình xem PDF / ảnh / XML (← → chuyển tệp, tải về);
  cột "Tệp" (kẹp giấy + số) ở danh sách phiếu thu chi / kế toán và chứng từ mua bán kho, bấm mở hộp thoại tệp. `api.ts` thêm `getBlob`.
- `deploy/README.md`: tệp nằm trong CSDL / bản sao lưu, cách xem dung lượng.
- Kiểm thử: `dotnet test` 411/411 (+12 `AttachmentRulesTests`); `npx tsc -b` sạch; live `tests/live/t088.py` (tải PDF tên tiếng Việt / ảnh / XML,
  trùng, HTML đổi đuôi, SVG, quá 10 MB, nội dung + loại + nosniff + tên UTF-8, số tệp ở danh sách cả hoá đơn mua, đơn vị khác 404, quyền xoá
  nhân viên / người ghi sổ, kỳ khoá, xoá chứng từ xoá tệp) đạt + dọn về mốc; ảnh `tests/live/ui/erp-092-shot.js` (chạy `CHANNEL=msedge` để thấy
  trình đọc PDF) — hộp thoại, xem PDF / ảnh / XML, form sửa, tệp chờ lưu, giao diện tối; thử lưu phiếu chi mới kèm 2 tệp chờ → tự tải lên (đã xoá phiếu thử).

## 2026-12-09 — Claude — ERP-CLOSE-CHECK (B2): kiểm tra trước khi khoá sổ
- `GET /periods/{y}/{m}/close-check` (`Features/PeriodCloseCheckEndpoints.cs`, quy tắc thuần `Domain/PeriodCloseCheck.cs` → `CloseCheckRules.Evaluate`):
  chứng từ nháp (mức cao), giá xuất kho chưa tính lại (cao nếu có xuất hàng bình quân, cảnh báo nếu chỉ FIFO / đích danh), tồn âm cuối tháng,
  hàng hết số lượng còn giá trị, tồn kho theo TK kho của mặt hàng so với số dư 152/153/155/156 (bỏ 1562), phần số dư TK theo dõi đối tượng
  không gắn đối tượng, nghiệp vụ cuối kỳ chưa làm (cảnh báo; tỷ giá giữa năm chỉ lưu ý) / đã cũ (cao), giá thành chưa tính khi có 621/622/627,
  chứng từ bất thường (bỏ quy tắc nháp, có mức cao → cảnh báo), tháng trước chưa khoá (lưu ý). Mỗi mục: mức, tiêu đề, chi tiết, số tiền, màn xử lý.
- "Cần tính lại giá xuất": migration `069_cost_recalc_state.sql` — bảng `cost_recalc_state(dirty_from, recalc_at, recalc_by, recalc_to)`,
  trigger câu lệnh trên `stock_entries` (thêm / xoá, kể cả xoá dây chuyền), trigger dòng `item_openings`, đổi `items.cost_method`,
  `companies.cost_by_warehouse` (đánh dấu từ ngày bắt đầu). Đọc trước không khoá → lưu chứng từ liên tục không chờ khoá dòng.
  `RecalcCostAsync` đặt `set_config('erp.cost_recalc','on', true)` (trigger bỏ qua) và cập nhật trạng thái bằng `CloseCheckRules.DirtyAfterRecalc`
  (tháng đã tính xong; tháng sau vẫn phải tính vì tồn đầu tháng đã đổi). Dữ liệu sẵn có: đánh dấu từ ngày kho sớm nhất ở tháng chưa khoá.
- `PeriodEndService.JobStatesAsync` (trạng thái nghiệp vụ cuối kỳ có kiểu, `StatusAsync` dùng lại). Khoá sổ (`PUT /periods`) chạy kiểm tra
  và ghi tóm tắt vào nhật ký (`Khoá khi còn: drafts(high), ...` / `Kiểm tra trước khoá sổ: đạt`).
- Web `PeriodsScreen`: "Khoá sổ" mở hộp thoại kiểm tra (mục chưa đạt bấm để mở màn xử lý, mục đạt thu gọn thành nhãn); còn mục mức cao phải
  tích xác nhận mới "Vẫn khoá sổ". Nút "Kiểm tra" xem bất cứ lúc nào.
- Kiểm thử: `dotnet test` 399/399 (+7 `PeriodCloseCheckTests`); `npx tsc -b` sạch; live `tests/live/t087.py` (đơn vị T087: trigger khi lưu / mua lùi ngày /
  xoá / tồn đầu kỳ, tính giá xoá cờ, nháp, PK thẳng 1561, 131 không đối tượng, khoá ghi nhật ký, kết chuyển cũ sau khi bán thêm, sạch → "đạt")
  đạt + dọn về mốc; ảnh `tests/live/ui/erp-091-shot.js` (sáng / tối, xác nhận mới bật nút, bấm mục mở màn) không lỗi trang.
  CSDL tải `erp_load` (756 nghìn dòng sổ): một lần kiểm tra 0,7–0,9 s.

## 2026-12-09 — Claude — ERP-LOAD-TEST (B1): kiểm thử tải một năm dữ liệu + tối ưu (068)
- `tests/load/gen_load.py` (mới): sinh dữ liệu qua API trên CSDL riêng `erp_load` (API thứ hai cổng 5192): 300 mặt hàng (30% FIFO), 1.000 khách,
  150 NCC, ~590 chứng từ / ngày làm việc, 4 luồng, chạy tiếp được (`out/state.json`), ghi thời gian lưu `out/latency.csv`.
  Năm 2025: 183.183 chứng từ, 755.670 dòng sổ, 384.649 dòng kho, 492 MB, 0 lỗi. `tests/load/bench.py` (37 báo cáo, `--write` tính lại giá xuất),
  `tests/load/latency.py`. Thư mục `tests/load/out/` không vào git.
- Tìm bằng `pg_stat_user_tables` (seq_tup_read) + `log_min_duration_statement` tạm thời: `TradeService.LateCosts` quét cả `stock_entries`
  mỗi dòng xuất FIFO (1,19 tỷ dòng đọc sau 3 tháng). Migration `068_load_test_indexes.sql`: `ix_stock_trade_line`; `ix_stock_item_date_cover`
  (include warehouse, loại, chứng từ, dòng, số lượng, giá trị → index only scan) thay `ix_stock_item_date`.
- `TradeService.ReturnableAsync`: hàng đợi FIFO + số đã tiêu hao một lần cho mỗi (mặt hàng, kho), chi phí về sau / số đã trả một lượt
  (`LotState` tách từ `FifoLotState`) — màn dòng gốc phiếu trả lại hàng mua 19,9 s → 0,18 s.
- `RebuildAsync(recalc: true)` từ `RecalcCostAsync`: bỏ `EnsureNoNegativeStock` (tính lại không đổi số lượng) — tháng 12: 47 s, cả năm: 470 s.
- `Infrastructure/RowLimit.cs`: danh sách / báo cáo có `limit` (chứng từ, chứng từ mua bán + dòng, bảng kê chứng từ, sổ nhật ký chung,
  tình hình đơn hàng, dòng gốc) gắn header `X-Truncated` khi chạm giới hạn (CORS expose). Web: `api.ts` phát sự kiện `erp:truncated`,
  `ToastHost` hiện cảnh báo vàng (kiểu toast `warn`, mỗi 8 giây tối đa một lần).
- Collation: dựng bản sao ICU `vi-VN` đo lại — `account like` không dùng chỉ mục, chậm hơn vừa phải ở một đơn vị. `deploy/README.md`,
  `restore-db.sh`: tạo CSDL locale `builtin C.UTF-8` (đã thử chỉ mục LIKE + lower / ILIKE tiếng Việt trên PG17).
- Báo cáo đầy đủ: `docs/KIEM_THU_TAI.md`.
- Kiểm thử: `dotnet test` 392/392; `npx tsc -b` sạch; t009 chạy lại đạt (60 kiểm tra, có số còn trả theo FIFO) + dọn về mốc; header X-Truncated
  kiểm bằng curl (có khi chạm giới hạn, không có khi chưa); ảnh `tests/live/ui/erp-090-shot.js` (giả lập header) — cảnh báo hiện, không lỗi trang.

## 2026-12-09 — Claude — ERP-UI-SIDEMENU (bổ sung): thanh phân hệ cũng dùng vạch cuộn + núm
- Người dùng: "Scroll menu chính chưa thành gạch và nút" — menu chính là thanh phân hệ màu tối (Hay dùng, Tổng quan, Tổng hợp…), lần trước chỉ làm menu con.
- `Shell.tsx`: thanh phân hệ bọc `ThinScroll` (núm 18px). `ThinScroll` thêm tham số `knob` (đường kính, tính vị trí theo đó).
  CSS: thanh phân hệ rộng 88px, vạch trắng mờ, phần đã cuộn + núm màu nhấn sáng trên nền tối.
- Kiểm thử: `npx tsc -b` sạch; `tests/live/ui/erp-089-shot.js` thêm bước kéo núm thanh phân hệ (cuộn 31px ở màn 900px) — không lỗi trang.

## 2026-12-09 — Claude — ERP-UI-SIDEMENU: menu trái — thanh cuộn mảnh có núm, gần đây thu / mở, nhóm nhiều cấp
- Người dùng yêu cầu (kèm ảnh mẫu): thanh cuộn menu chỉ là một vạch kẻ + một nút tròn kéo lên xuống; "Truy cập gần đây" có nút thu / mở và màu khác;
  menu con nhóm lại theo nhóm, cấp thấp hơn.
- `components/ThinScroll.tsx` (mới): vùng cuộn ẩn thanh cuộn hệ thống, vạch 1px màu nhấn (phần đã cuộn qua tô đậm), núm tròn chữ "S" kéo bằng chuột / cảm ứng
  (pointer capture), bấm lên vạch nhảy tới vị trí, phím ↑ ↓ PageUp PageDown Home End; role scrollbar + aria-valuenow; tự ẩn khi không tràn (ResizeObserver).
- `Shell.tsx`: nhóm cấp 1 là nút thu / mở có số chức năng; nhóm lớn tách nhóm con cấp 2 (`registry.SUBGROUP` — Tổng hợp, Tiền, Phải thu, Thuế, Hệ thống),
  chức năng thụt cấp có đường cây; trạng thái thu gọn lưu `erp.side.closed`, tự mở nhóm chứa chức năng đang xem; nút thu gọn / mở tất cả ở đầu menu.
  "Truy cập gần đây" thành thẻ màu vàng đồng (biến `--recent-*`, có bản tối), nút thu / mở (`erp.side.recent`), thu lại hiện số mục.
- CSS: menu rộng 284px (màn > 1100px), thanh phân hệ dùng thanh cuộn hệ thống mảnh.
- Kiểm thử: `npx tsc -b` sạch; ảnh `tests/live/ui/erp-089-shot.js` (kéo núm cuộn 236px, thu / mở gần đây, thu nhóm con, Tổng hợp, giao diện tối) — không lỗi trang.

## 2026-12-09 — Claude — ERP-ADVANCE-NEXT (b): trừ lương hoàn ứng → bảng lương HRM
- Đọc (không sửa) repo HRM: HRM đã có nhập Excel "gán khấu trừ" (Mã NV, Mã khấu trừ, Số tiền, Từ ngày, Đến ngày, Ghi chú; upsert theo NV + mã + từ ngày)
  → ERP xuất đúng mẫu đó, không cần đổi HRM.
- `Domain/AdvancePayroll.cs` (mới): PayrollDeductionDoc / Row, Month, Rows (gộp theo nhân viên, ghi chú số chứng từ), DeductionCode, HrmWorkbook (ClosedXML).
- `AdvanceEndpoints`: `GET /advances/payroll-deductions?year&month`, `GET /advances/payroll-deductions/xlsx?…&deductionCode&deductionName` (nhật ký
  "export-hrm"), `GET /integrations/payroll-deductions` (X-Api-Key phạm vi payroll); PayrollDocsAsync lấy Nợ 334x / Có 141x của chứng từ tự lập đã ghi sổ,
  chưa huỷ. `PayrollEndpoints.ApiKeyCompanyAsync` (dùng chung kiểm khoá).
- Web: màn Theo dõi tạm ứng thêm nút "Trừ lương → HRM" — hộp chọn tháng, mã / tên khấu trừ HRM (nhớ lần trước), danh sách nhân viên + chứng từ, tải tệp.
- Kiểm thử: `dotnet test` 392/392 (+2 AdvanceTests: gộp, tệp đúng mẫu HRM); `npx tsc -b` sạch. t086 (≈20 kiểm tra): giấy thanh toán trừ lương + phiếu kế toán tay,
  bỏ chứng từ đã huỷ / nháp, tách tháng, tệp Excel (đầu cột, mã, số tiền, ô ngày, không dòng tổng), lỗi thiếu mã / tháng trống / tháng sai, nhật ký, API
  không khoá / khoá sai / đúng. Chạy lại t083 đạt. Ảnh `w88-hrm.png` (tests/live/ui/erp-088-shot.js). Đã dọn.

## 2026-12-09 — Claude — ERP-ADVANCE-NEXT (a): hoá đơn riêng của dòng thuế GTGT (067)
- Migration `067_voucher_line_invoice.sql`: voucher_lines.invoice_series / invoice_no / invoice_date / invoice_partner_name / invoice_tax_code
  + chỉ mục (invoice_tax_code, invoice_no).
- Domain: VoucherLineInput thêm 5 trường hoá đơn; NormalizedLine.Invoice (LineInvoice); `VoucherRules.InvoiceOf` (chỉ dòng thuế, có tên / MST phải có số,
  độ dài, ký hiệu in hoa) + `IsTaxCode`. AdvanceExpense / AdvanceExpenseInput thêm hoá đơn — `AdvanceRules.Plan` ghi vào dòng Nợ 1331 / Có 141, báo lỗi
  khi ghi hoá đơn ở khoản không có thuế.
- VoucherService: ghi 5 cột; `EnsureLineInvoicesUnique` chặn kê trùng (dòng thuế cùng phía ở chứng từ khác chưa huỷ; đầu vào so cả MH của NCC cùng MST).
  GET /vouchers/{id} trả trường hoá đơn của dòng. In 04-TT: dòng thuế ghi "HĐ ký hiệu-số ngày …, người bán".
- `FinancialEndpoints.VatRows`: dòng thuế ghi tay lấy hoá đơn / tên / MST theo dòng khi có; **sửa lỗi có sẵn**: bút toán huỷ không trừ thuế của chứng từ gốc
  khỏi bảng kê / tờ khai → nay kê âm các dòng thuế của chứng từ gốc ở kỳ bút toán huỷ.
- Web: `screens/LineInvoiceInputs.tsx` (ký hiệu, số, ngày, tên người bán / mua có gợi ý từ danh mục + tự điền MST, MST); VoucherEditor: dòng thuế có dòng phụ
  trải hết bề ngang (thuế suất, giá trị chưa thuế, hoá đơn) — trước nằm trong ô diễn giải bị cắt; sao chép chứng từ bỏ hoá đơn dòng. Giấy thanh toán
  tạm ứng: khoản có thuế hiện dòng nhập hoá đơn người bán.
- Kiểm thử: `dotnet test` 390/390 (+12: AdvanceTests, VoucherRulesTests); `npx tsc -b` sạch. t085 (≈25 kiểm tra): 3 lỗi nhập giấy thanh toán, dòng thuế mang hoá đơn
  (vế 141 theo nhân viên), bảng kê vào kê theo người bán, lưu lại giữ hoá đơn, trùng hoá đơn / khác ký hiệu, trùng hoá đơn MH, hoá đơn ở dòng chi phí / MST sai,
  bảng kê bán ra theo người mua, dòng không hoá đơn theo đầu chứng từ, bút toán huỷ kê âm + kê lại được, 04-TT, tổng bảng kê = sổ 133 thuần.
  Chạy lại t007 vat, t009, t034, t043 (01/GTGT), t075, t083 đạt. Ảnh `w87-*.png` (tests/live/ui/erp-087-shot.js). Đã dọn.

## 2026-12-09 — Claude — ERP-T009: kịch bản t009 + số còn trả lại được của hàng mua FIFO / đích danh
- Nguyên nhân t009 lỗi: kịch bản viết trước quy tắc trả lại hàng mua theo giá nhập thực tế — TM hàng FIFO chỉ dòng gốc lấy phần cuối lô gốc, chỉ được khi
  lô chưa bị hàng đợi xuất tới; ở t009, HD1 (15) + HD2 (5) đã xuất hết MH1, MH2 nên TM 22/04 chỉ MH1 bị chặn đúng. Lỗi thật: màn chọn dòng gốc của TM
  báo "còn trả" 10 (chỉ trừ số đã trả lại), chọn xong lưu mới báo lỗi.
- `TradeService`: tách `FifoLotState` (lớp lô, đã trả, phần hàng đợi đã xuất tới, còn trả được) dùng cho `FifoReturnCost`; mới `ReturnableAsync`
  (FIFO: lô − đã trả − phần đã xuất theo hàng đợi, theo kho khi tính giá từng kho; đích danh: lô − số đã xuất / trả trước ngày). Thông báo lỗi khi lô đã
  xuất thêm hướng dẫn bỏ dòng gốc để xuất trả theo hàng đợi.
- `GET /trade-vouchers/source-lines` thêm `date` (ngày ghi sổ phiếu); với TM trả thêm `available` = min(còn chưa trả, còn trả được).
- Web: SourcePicker gửi ngày ghi sổ, cột "Còn trả" theo available, dòng đã xuất hết mờ + khoá (không chọn được, kể cả chọn tất cả), ghi chú cách xử lý;
  TradeEditor điền sẵn số lượng theo available.
- t009: kiểm "còn trả" MH1 / MH2 = 10 ngày 09/04, 0 ngày 22/04; TM chỉ MH1 → 400 có hướng dẫn; TM không dòng gốc 2 cái lấy lớp hàng bán trả lại
  220.000 (Nợ 331 200.000, Nợ 632 20.000 / Có 1561); tồn cuối 1; sửa kỳ vọng HD1 sau tính lại 1.650.000 (phần chi phí của hàng đã bán vào 632 ở CP).
- Kiểm thử: `dotnet test` 378/378; `npx tsc -b` sạch; t009 đạt (lần đầu từ khi có quy tắc), chạy lại t010, t013, t074, t075, t076, t084 đạt;
  ảnh `w86-tm-picker.png` (tests/live/ui/erp-086-shot.js). Đã dọn, dữ liệu mốc `1 583527500.00/48 7 1`.

## 2026-12-09 — Claude — ERP: tỷ giá ghi sổ cho chứng từ mua / bán + tính lại tỷ giá ghi sổ (066)
- Migration `066_fx_book_base.sql`: voucher_lines.fx_base_vnd (VND theo tỷ giá chứng từ trước khi quy đổi theo tỷ giá ghi sổ).
- `VoucherService.ApplyBookRatesAsync` → internal, lưu FxBaseVnd; NormalizedLine thêm FxBaseVnd; insert ghi fx_base_vnd.
- `TradeService.RebuildAsync`: chứng từ mua / bán ngoại tệ, đơn vị dùng tỷ giá ghi sổ → bút toán qua ApplyBookRatesAsync (mua trả ngay bằng 1122 /
  1112, trả lại hàng bán trả tiền hoặc trừ 131, trả lại hàng mua trừ 331 → dòng 515 / 635); insert thêm fx_adjust / fx_contra / fx_base_vnd.
  Giá kho, tổng VNĐ hoá đơn vẫn theo tỷ giá chứng từ.
- `FxBookEndpoints` (mới) POST /api/fx-book/recalc {from, to, apply}: chạy lần lượt chứng từ ngoại tệ (không chứng từ hệ thống) theo ngày hạch toán,
  tính lại vế theo tỷ giá ghi sổ + dòng chênh lệch từ VND gốc (FxBookRules.BaseVnd), chỉ ghi lại chứng từ thay đổi (sửa amount_vnd dòng chính, lập lại
  dòng fx_adjust, ghi lại sổ cái nếu đã ghi sổ, tổng VNĐ chứng từ tiền); bỏ qua bút toán huỷ / chứng từ đã huỷ; kỳ khoá → 400; nhắc chạy lại đánh giá
  tỷ giá các tháng có TG; xem trước = chạy trong giao dịch rồi huỷ. FxBookRules thêm Touches / BaseVnd / SameAdjusts / Net.
- Web: hộp "Tính lại tỷ giá ghi sổ" (system/FxBookRecalcDialog.tsx) — nút ở Tuỳ chọn đơn vị › Ngoại tệ; VoucherEditor + TradeEditor: ô "Sau khi lưu,
  tính lại…" (mặc định bật khi sửa chứng từ cũ) → mở hộp tự xem trước từ ngày hạch toán sớm hơn (cũ / mới); TradeEditor thêm dòng nhắc tỷ giá ghi sổ.
- Kiểm thử: `dotnet test` 378/378 (+2 FxBookTests); `npx tsc -b` sạch. t084 (≈45 kiểm tra): mua chịu / bán thu ngay / bán chịu không chênh lệch,
  mua trả ngay 1122 lãi 515 409.091 + 40.909 (tiền giảm đúng 27,6 tr bình quân, giá kho 25,5 tr), trả lại hàng bán Nợ 131 / Có 515, trả lại hàng mua lỗ 635
  (sổ 1561 khớp tồn kho), nhập lùi ngày → xem trước 3 / 5 chứng từ không đổi dữ liệu, tính lại đúng số (= lưu lại / ghi sổ lại), chạy lại không đổi, tính
  lại giá vốn giữ dòng chênh lệch, kỳ khoá báo lỗi, bỏ qua bút toán huỷ, nhắc đánh giá tỷ giá 03/2026. Chạy lại t008, t010, t074, t075, t076, t079, t082
  đạt. Ảnh `w85-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: theo dõi tạm ứng, nhắc hoàn ứng TK 141 (065)
- Migration `065_advances.sql`: company_settings.advance_days (mặc định 30, 1–365); mail_settings.remind_advance + remind_advance_days (7, 1–90);
  bảng advance_settlements (giấy thanh toán tạm ứng: chứng từ chi phí + chứng từ chênh lệch, on delete cascade theo chứng từ, bản chụp khoản tạm ứng jsonb).
- `Domain/Advances.cs` (mới): AdvanceRules.Plan — kiểm dòng chi (TK chi phí, không 11x / 141 / 133, số nguyên dương, thuế suất 0/5/8/10), dòng thuế
  Nợ 1331 / Có 141 mang thuế suất + giá chưa thuế, chênh lệch thu hồi / trừ lương / chi bù / để lại, phân bổ đối trừ theo thứ tự khoản chọn;
  VoucherPrint.AdvanceSettlement in mẫu 04-TT.
- `AdvanceEndpoints` (mới) `/api/advances`: báo cáo theo nhân viên + từng khoản (hạn, quá hạn, nhắc gần nhất), /due gia hạn, /settle lập + ghi sổ PK chi phí
  và PT/BC thu hồi, PK Nợ 334x trừ lương hoặc PC/BN chi bù rồi đối trừ đích danh (debt_settlements), /settlements (+ PDF, huỷ = xoá chứng từ),
  /reminders/preview + send; AdvanceReminders.RunAsync chạy trong lượt nhắc nợ tự động (debt_reminders ghi account 141).
- Hạn hoàn ứng: vouchers.due_date (VoucherInput.DueDate mới, ô "Hạn hoàn ứng" trên phiếu có Nợ 141) hoặc ngày chứng từ + advance_days — áp ở
  DebtEndpoints.AgingAsync và DebtSettlementEndpoints.WorkspaceAsync khi TK là 141*. VoucherService.DeleteInTxAsync tách ra dùng chung.
- /debt-reminders lọc theo account (mặc định 131); Việc cần làm thêm "advance-overdue"; Tuỳ chọn đơn vị mục Tạm ứng; Cấu hình thư thêm nhắc hoàn ứng.
- Web: màn mới Tiền › Theo dõi tạm ứng, hoàn ứng (cash/advances): danh sách nhân viên, khoản tạm ứng, giấy thanh toán năm, hộp lập giấy thanh toán
  (chọn khoản, dòng chi + thuế, xử lý chênh lệch), gia hạn, nhắc hoàn ứng, in 04-TT, chọn nhân viên không còn tạm ứng để chi bù.
- Kiểm thử: `dotnet test` 376/376 (+23 AdvanceTests); `npx tsc -b` sạch. t083 (≈80 kiểm tra): số ngày hoàn ứng, hạn trên phiếu chi, quá hạn 79 / 35 / 18 ngày,
  131 không bị ảnh hưởng, gia hạn / về mặc định, việc cần làm, thư nhắc (gửi tay, tự động, không gửi lại trong 7 ngày, nhật ký 141 tách 131),
  7 lỗi nhập không lập chứng từ, thu hồi PT + thuế 10%, chi bù BN, trừ lương 3341, để lại số dư, thu hồi không khoản chi, chi bù khi không còn tạm ứng,
  PDF 04-TT, huỷ giấy thanh toán, sửa phiếu chi lưu hạn. Chạy lại t020, t022, t027, t048 (công nợ, nhắc nợ) đạt. Ảnh `w84-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: tỷ giá ghi sổ riêng (064)
- Migration `064_fx_book_rate.sql`: company_settings.fx_rate_mode (transaction | book), voucher_lines.fx_adjust + fx_contra.
- `Domain/FxBook.cs` (mới): phân loại TK (tiền ngoại tệ, phải thu bên Có, phải trả bên Nợ), Rate, Split → dòng chính + dòng chênh lệch 515 / 635.
- `VoucherService`: chế độ book (chứng từ ngoại tệ, không phải chứng từ hệ thống) → ApplyBookRatesAsync tính tỷ giá ghi sổ từ số dư đầu kỳ + sổ cái (cùng loại tiền,
  đến ngày hạch toán, trừ chính chứng từ đang sửa; tiền theo cả TK, công nợ theo đối tượng), thêm dòng fx_adjust (nguyên tệ 0, chỉ VND, giữ loại tiền trên sổ cái);
  FromUser bỏ dòng fx_adjust / AmountVnd / FxContra client gửi; tổng VNĐ chứng từ không cộng dòng chênh lệch. VoucherRules nhận AmountVnd cố định + FxAdjust.
- Bút toán huỷ sao lại amount_vnd + fx_adjust + fx_contra; mẫu từ chứng từ bỏ dòng fx_adjust; chi tiết chứng từ trả fx_adjust.
- `FinancialEndpoints.Movements`: dòng fx_contra — vế tiền lấy đối ứng dòng gốc và ghi vào chiều chi (lỗ cộng, lãi trừ), vế 515 / 635 mang "#FX".
- Web: Tuỳ chọn đơn vị thêm mục Ngoại tệ; VoucherEditor bỏ dòng fx_adjust khi sửa / sao chép + dòng nhắc khi đơn vị dùng tỷ giá ghi sổ; từ khoá tìm kiếm.
- Kiểm thử: `dotnet test` 353/353 (+3 FxBookTests); `npx tsc -b` sạch. t082 (24 kiểm tra): trả NCC lỗ 635 200.000, thu KH lãi 515 300.000, chi phí từ 1122 lãi
  25.714 (bình quân), chuyển 1122 → 1112 không chênh lệch, sửa 800 USD tính lại 160.000 không nhân đôi, huỷ đảo đúng, đánh giá cuối kỳ trên số dư đã gồm dòng chênh lệch
  (1122 392.857, 131 600.000, 1112 31.429, 331 lỗ 80.000), chế độ giao dịch giữ cách cũ, B03 dòng 02 = −25.234.286 / 04 = 27 = 0, B03 gián tiếp 05 = 06 = 14 = 0.
  Chạy lại t038, t042, t049, t054 (BCTC), t064, t065, t077, t080, t081 đạt. Ảnh `w83-settings.png`, `w83-bn-ncc.png`, `w83-bn-edit.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: nhập sao kê MT940
- `Domain/Mt940.cs` (mới): Looks / Parse (khối {4: … -}, gộp trang, :25 / :60F|M / :61 / :86 / :62F|M, dấu C / D / RC / RD, ngày ghi sổ MMDD qua năm,
  NONREF, số tiền dấu phẩy + biến thể dấu chấm phân nhóm), Details (?20–29, ?60–63, ?32 / 33; /NAME/ /REMI/ /ORDP/…), cảnh báo lệch số dư / dòng hỏng.
- `BankReconEndpoints` /bank-statements/import: tệp không phải .xlsx đọc như chữ → MT940 (loại tiền khác tài khoản → 400, SameAccount so chữ số → cảnh báo),
  số dư đầu / cuối lấy từ sao kê; trả format, opening, closing, warnings. Không migration.
- Web BankReconScreen: nhận .sta / .mt940 / .940 / .txt, nút "Nhập sao kê (Excel, MT940)", hiện cảnh báo sau khi nhập, lời hướng dẫn.
- Kiểm thử: `dotnet test` 350/350 (+3 Mt940Tests); `npx tsc -b` sạch. t081 (13 kiểm tra): MT940 2 trang → 4 giao dịch, tự khớp 2, số dư 100 tr → 105.589.000;
  dòng sao kê đúng ngày, dấu, tham chiếu, đối tác, diễn giải; sai loại tiền / tệp không phải MT940 → 400; nhập lại → 409; số tài khoản khác, lệch số dư → cảnh
  báo. Chạy lại t055, t066, t067 (sao kê Excel VND / ngoại tệ / vàng) đạt. Ảnh `w82-bank-recon.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: báo cáo quản trị tự thiết kế
- Migration `063_mgmt_reports.sql`: mgmt_reports (mã duy nhất theo đơn vị) + mgmt_report_rows (code, name, formula, level, bold, format).
- `Domain/MgmtReport.cs`: MgmtFormula (bộ đọc biểu thức đệ quy: + − × ÷, ngoặc, số có dấu phẩy / chấm, [mã], hàm PS / PSN / PSC / DK / CK / DKN / DKC / CKN / CKC
  và DSB / GVB / SLB + bộ lọc vv / dt / nhom / hang / nhomhang, thông báo lỗi tiếng Việt); MgmtReportRules (Validate: tên, mã, trùng, kiểu, cú pháp, mã tham chiếu,
  vòng; Evaluate có ghi nhớ; Periods một kỳ / so sánh / tháng / quý + Previous; ChangePct; 4 mẫu có sẵn) + 18 test.
- `MgmtReportEndpoints`: CRUD /mgmt-reports, /samples, /from-sample (mã trùng thêm -2…), /check, /{id}/run (mode, jobs) — nguồn số liệu nạp theo kỳ / ngày
  (phát sinh bỏ KC, số dư gồm số dư đầu kỳ, hoá đơn bán HD − TL), lọc trong bộ nhớ, cảnh báo mã lọc không có.
- Web: `reports/MgmtReportScreen.tsx` (ReportFrame + chọn báo cáo, cách xem, chọn vụ việc, đơn vị tính; lưới cột động xuất Excel; hộp thoại Thiết kế, Mẫu có sẵn,
  chọn vụ việc), registry `gl/mgmt-reports` (nhóm Báo cáo quản trị) + icon.
- Kiểm thử: `dotnet test` 347/347 (+18); `npx tsc -b` sạch. t080 (24 kiểm tra): mẫu KQKD — DT 18 tr, GV 9 tr, lãi gộp 50%, CPQL 4 tr, LNST 5 tr; so sánh tháng
  02 / 01 (−2 tr, −20%); từng tháng; theo vụ việc (CT01 / CT02 / chưa gắn / cộng); mẫu tự khai lọc nhóm hàng / nhóm đối tượng / đối tượng, CKN theo nhóm,
  SLB; lỗi mã tham chiếu, vòng, mã trùng 409; sửa / xoá. Ảnh `w81-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: khế ước vay — lãi quá hạn, khế ước ngoại tệ
- Migration `062_loan_overdue_fx.sql`: loan_contracts.overdue_rate.
- `Domain/Loans.cs`: Interest / Schedule / ValidateRows nhận số lẻ loại tiền; OverdueRate (150%), Surcharge, OverdueOn, BalanceOn, PenaltyInterest, OverdueFunc
  (lịch / đáo hạn), OverdueSince + test.
- `LoanScheduleEndpoints`: Loan thêm OverdueRate, Decimals, Foreign, RepaidBefore; PositionAsync theo nguyên tệ (Có / Nợ nguyên tệ TK 341, 335 cùng loại tiền);
  ChangesAsync, InterestAsync (trong hạn + quá hạn), RateAsync; lịch trả nợ trả month_penalty, overdue_since / days, rate, outstanding_vnd; trả nợ ngoại tệ
  (1112 / 1122, tỷ giá); DuesAsync gồm khế ước ngoại tệ quy đổi.
- `PeriodEndService` loan-interest: dùng InterestAsync (cộng lãi quá hạn), khế ước ngoại tệ: lãi nguyên tệ × tỷ giá cuối tháng, GenLine.AmountFc → TagLedgerCurrency
  ghi loại tiền + nguyên tệ (gọi cho mọi bước có dòng mang loại tiền); bước fx thêm 335. `VoucherService`: dòng 341 của khế ước ngoại tệ phải cùng loại tiền.
- `CashRequestLoanEndpoints`: LoanSpec thêm overdue_rate, ValidateLoan (loại tiền, vàng, số lẻ, lãi quá hạn ≥ lãi trong hạn); báo cáo tiền vay theo nguyên tệ
  (opening / drawn / repaid / closing_fc, tỷ giá đầu kỳ từ số dư đầu, VND cuối kỳ quy đổi, fx_diff).
- Web: catalogs (loại tiền, lãi suất quá hạn, cột loại tiền), LoanScheduleScreen (số theo nguyên tệ, KPI gốc quá hạn / lãi quá hạn, trả nợ ngoại tệ có tỷ giá,
  lọc TK 1112 / 1122 + TK ngân hàng cùng loại tiền), báo cáo tiền vay (loại tiền, dư nợ nguyên tệ, chênh lệch tỷ giá).
- Kiểm thử: `dotnet test` 329/329 (+5); `npx tsc -b` sạch. t079 (26 kiểm tra): danh mục chặn vàng / số lẻ / lãi quá hạn thấp; khế ước VND quá hạn kỳ 1 → lãi
  quá hạn 213.699 (13 ngày), LV tháng 02 = 11.046.575 + 213.699; khế ước USD: giải ngân VND bị chặn, lãi tháng 460,27 USD × 25.500 vào 335 có nguyên tệ; trả nợ
  1122 USD 25.600 (gốc 10.000 + lãi trừ 335); đánh giá tỷ giá tháng 03: 335 thực hiện 46.027, 3411 lỗ 29 tr; báo cáo tiền vay USD 90.000 = 2.313 tr.
  Chạy lại t008, t025, t045–t054, t064–t066 đạt. Ảnh `w80-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: tách hạn chênh lệch quyết toán TNDN (thuế khác — phần 4)
- Migration `061_cit_settlement.sql`: cit_settlements (company, year unique, voucher_id → vouchers on delete cascade, amount).
- `TaxDebtRules.CitSettlementDue(year)` (31/03 năm sau) + test. `TaxCitAnnualEndpoints`: POST /tax/cit-annual/settle (D − recorded, PK 31/12, chặn khi đã
  lập / chênh lệch 0), GET trả settlement + settlement_due, cảnh báo lệch 8211 trỏ tới nút mới.
- `TaxPaymentEndpoints.StatusAsync`: cờ Settle (voucher trong cit_settlements) → obligation "Quyết toán năm Y", hạn NextWorkingDay(31/03/Y+1); ghi chú cập nhật.
- Web: CitAnnualScreen nút "Lập bút toán chênh lệch" + dải thông báo phiếu đã lập; TaxPaymentScreen cột Kỳ rộng hơn.
- Kiểm thử: `dotnet test` 325/325 (+1); `npx tsc -b` sạch. t078 (18 kiểm tra): tạm tính Q2 40 tr + nộp; doanh thu Q4 → quyết toán 50 tr, lập chênh lệch 10 tr
  ngày 31/12/2025; lập lại bị chặn; nộp thuế 15/03/2026: kỳ Quyết toán năm 2025 hạn 31/03 chưa quá hạn (không còn Quý 4/2025); 10/04: quá hạn 10 ngày;
  xoá phiếu bỏ đánh dấu, bút toán ghi tay vẫn vào quý 4. Chạy lại t034 (sửa kỳ vọng lịch 2026: 17 / 9 hạn vì bỏ môn bài), t043, t044, t052, t075–t077 đạt.
  Ảnh `w79-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: thuế tài nguyên + lịch nộp thuế (thuế khác — phần 3)
- Migration `060_resource_tax.sql`: TK 3336 vào account_templates + accounts mọi đơn vị; bảng resource_tax_returns (tháng, voucher_id) +
  resource_tax_lines.
- `Domain/ResourceTax.cs` (Compute: sản lượng × giá × thuế suất, ghi tay, TK mặc định 6278, chặn TK 333 / 11; Due) + test.
- `ResourceTaxEndpoints`: GET /resource-tax?year, GET /{id}, POST / PUT (lập lại phiếu PK cuối tháng qua VoucherService.SaveInTxAsync, kiểm kỳ khoá trước
  khi gỡ phiếu cũ), DELETE; 409 khi trùng tháng. `VoucherService.EnsureNotAssemblyCost` chặn sửa / xoá / bỏ ghi sổ phiếu của tờ khai.
- `TaxPaymentEndpoints.Kinds` thêm resource (3336, tháng). `TaxExtraEndpoints.Calendar`: môn bài chỉ y ≤ 2025; tham số monthlyReturns (TTĐB / tài nguyên,
  MonthlyReturnsAsync theo phát sinh 400 ngày) — dùng ở /tax/calendar, Việc cần làm, trợ lý AI.
- Web: TaxOtherScreens.ResourceTaxScreen (danh sách năm + hộp thoại tờ khai), registry `tax/resource` + icon, lịch nộp thuế nhãn "Thuế khác (tháng)".
- Kiểm thử: `dotnet test` 324/324 (+3); `npx tsc -b` sạch. t077 (24 kiểm tra): mọi đơn vị có 3336; tờ khai tháng 03 → PK 31/03 Nợ 6278 / 6277 Có 3336;
  trùng tháng 409; sửa / xoá phiếu trực tiếp bị chặn; sửa tờ khai lập lại phiếu; nộp thuế tài nguyên tháng 03 hạn 20/04; lịch 2026 không còn môn bài, có
  tờ khai tài nguyên; xoá tờ khai xoá phiếu. Ảnh `w78-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: TTĐB đầu ra + thuế xuất khẩu (thuế khác — phần 2)
- Migration `059_sales_excise.sql`: items.excise_rate; trade_lines.export_rate / export_tax (TTĐB đầu ra dùng lại excise_rate / excise_tax của 058).
- `Domain/ImportTax.cs` thêm SalesTaxRules.Compute (TTĐB trong giá, thuế suất trống = theo mặt hàng, GTGT 0% không TTĐB, 0 = không chịu, thuế xuất khẩu,
  kiểm âm / số lẻ / vượt doanh số) + test. `Trade.cs`: ItemInfo.ExciseRate, TradeLineInput.ExportRate / ExportTax, TradeLine.SalesTax; BuildPostings HD:
  Có 511 = doanh số − TTĐB − XK, Có 3332, Có 3333; TL ngược lại.
- `TradeService`: tính SalesTax lúc lưu (VND theo tỷ giá), lưu số cuối; RebuildAsync đọc lại; LoadItems lấy excise_rate. `TradeEndpoints`: ItemSpec thêm
  excise_rate (+ kiểm), chi tiết trả export_*, bảng kê dòng hàng lãi gộp trừ TTĐB / XK. `ImportEndpoints`: cột "Thuế suất TTĐB" khi nhập mặt hàng.
- `TaxOtherEndpoints` (mới): GET /tax/excise — tờ khai 01/TTĐB nháp theo mặt hàng × thuế suất, bảng kê hoá đơn (TL âm), thuế XK, TTĐB khâu NK, kiểm sổ cái.
- Web: catalogs (ô Thuế suất TTĐB), tradeTypes.calcSaleTax / saleTaxOverrides, TradeEditor bảng "Thuế TTĐB, thuế xuất khẩu", màn `tax/excise`
  (TaxOtherScreens.ExciseScreen, nhóm "Thuế khác") + icon.
- Kiểm thử: `dotnet test` 321/321 (+2); `npx tsc -b` sạch. t076 (33 kiểm tra): HĐ bia TTĐB 65% (doanh thu 10 tr, 3332 6,5 tr, GTGT trên giá gồm TTĐB);
  xuất khẩu USD thuế XK 2% + bia GTGT 0% không TTĐB, 131 đủ 450 USD; TTĐB ghi tay; TS 0 lưu 0 / sửa bỏ 0 tính lại; hàng trả lại giảm 3332; tờ khai TTĐB
  9 thùng 5.849.999, bảng kê 4 dòng khớp sổ; nộp thuế TTĐB tháng 03 hạn 20/04, XK nộp ngay. Chạy lại t009–t020: t010, t013, t019, t020 đạt; t014 / t015
  cần SMTP giả (không bật); t009 lỗi ở bước TM hàng FIFO đã bán hết — lỗi có sẵn (chạy t009 trên bản 2b5494c cũng lỗi y hệt), kịch bản cũ chưa theo quy tắc
  trả lại theo giá nhập thực tế. Ảnh `w77-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: hàng nhập khẩu (thuế khác — phần 1)
- Migration `058_import_taxes.sql`: vouchers.is_import / customs_no / customs_date / customs_rate; trade_lines.customs_value, import_rate, import_tax,
  excise_rate, excise_tax, env_tax, import_vat.
- `Domain/ImportTax.cs` (ImportTaxRules.Compute: trị giá → NK → TTĐB → GTGT, ghi tay thay số tự tính, kiểm số âm / số lẻ / thuế suất / KCT) + test.
- `Domain/Trade.cs`: TradeLineInput thêm 7 trường thuế; TradeLine.Import / TaxCost; TradeTypes.ImportVat / Excise / ImportExportDuty / EnvTax; BuildPostings
  MH nhập khẩu: Nợ TK hàng / Có 3333, 3332, 3338; Nợ 1331 / Có 33312.
- `TradeService`: TradeInput.IsImport / CustomsNo / CustomsDate / CustomsRate (chỉ MH); tính thuế lúc lưu, lưu số cuối vào trade_lines; RebuildAsync đọc lại,
  VatAmount = 0, VatVnd = GTGT NK; giá kho + TaxCost; tổng VND không cộng GTGT NK. Chi tiết chứng từ trả trường mới; danh sách / bảng kê dòng hàng không
  cộng GTGT NK vào tổng.
- Thuế GTGT đầu ra = TK 33311 (trước: 3331% gồm cả 33312): VatRows, tờ khai (kiểm sổ), đối chiếu GTGT, theo dõi nộp thuế, phụ lục giảm thuế,
  VoucherRules.IsVatLine. VatRows: hàng nhập khẩu kê theo tờ khai + cờ Imported → [23a] / [24a] (VatReturnXml.Indicators thêm ct23a / ct24a).
- `TaxPaymentEndpoints.Kinds`: vat (33311), vat_import (33312, ngay), customs (3333, ngay), excise (3332, tháng; MH ngay), env (3338, tháng; MH ngay);
  TaxKind.Monthly / ImmediateTypes; khoản "Ngày …" không ước tính chậm nộp; summary.used / immediate.
- Web: TradeEditor (ô Hàng nhập khẩu, tờ khai, bảng thuế khâu nhập khẩu tự tính / ghi tay — tradeTypes.calcImport / importOverrides), TaxPaymentScreen
  (loại thuế động), bảng kê mua vào ("Tờ khai HQ"), tờ khai 01/GTGT [23a] / [24a].
- Kiểm thử: `dotnet test` 319/319 (+5 ImportTaxTests); `npx tsc -b` sạch. t075 (40 kiểm tra): 3 lỗi nhập liệu bị chặn; HĐ nhập khẩu rượu + máy (USD, tỷ giá
  tính thuế riêng, trị giá hải quan ghi tay) → sổ cái 1561 / 1331 / 331 (2.000 USD) / 3333 / 3332 / 33312 đúng, giá kho cộng thuế; sửa số lượng tự tính lại;
  bảng kê + [23a] / [24a] + đối chiếu khớp, không cảnh báo; nộp thuế khâu NK hạn ngày nhập, không chậm nộp; MH trong nước không đổi. t034, t043, t044,
  t052 chạy lại đạt. Ảnh `w76-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: nhập Excel hoá đơn ngoại tệ, hàng trả lại, chuyển kho
- `Domain/TradeImport`: thêm TL / TM / CK (TypeOf nhận chữ), Row thêm Currency / Rate / ToWarehouseCode / SourceNo / LotNo; HeaderProblem kiểm cùng loại tiền
  + tỷ giá trong chứng từ, ngoại tệ chỉ HD/MH/TL/TM, tỷ giá chỉ khi ngoại tệ, cột chứng từ gốc chỉ TL/TM, lô chỉ HD/XK/TM/CK, CK cần kho nhận và không đối tượng /
  đơn giá, hàng trả lại có chứng từ gốc không cần đối tượng / đơn giá. Không migration.
- `TradeImportEndpoints`: 5 cột mới (Loại tiền, Tỷ giá, Chứng từ gốc, Mã kho nhận, Lô xuất); hàng trả lại tìm dòng gốc (số CT ưu tiên, rồi số HĐ; lọc đối tượng /
  kho) chia theo số còn trả được, mặc định đơn giá / CK / thuế / kho / đối tượng / TK công nợ / loại tiền / tỷ giá theo gốc; hàng đích danh chia lô FIFO
  (`TradeEndpoints.LotsAsync`, `Assembly.AllocateLots`) hoặc theo lô ghi; tỷ giá trống → `CashCountEndpoints.DayRate`; gọi `EnsureVoucherLotsAsync` sau khi lập
  (trước đây nhập Excel không kiểm tồn lô theo kho); lỗi "Dòng n" đổi về dòng Excel qua danh sách dòng hàng (một dòng Excel có thể thành nhiều dòng hàng);
  kết quả thêm currency / rate / amount_fc; chứng từ ngoại tệ lỗi ước tính 0 VND. Tệp mẫu 9 dòng ví dụ + hướng dẫn.
- `TradeService`: chặn loại tiền vàng ở chứng từ mua bán / kho.
- Web `VoucherImportScreen`: tên TL / TM / CK, cột Nguyên tệ + Tỷ giá khi có chứng từ ngoại tệ, cột "Số tiền (VND)", chỉnh độ rộng cột, lời giới thiệu mới;
  registry thêm `inventory/excel-import` (menu Kho) + icon.
- Kiểm thử: `dotnet test` 314/314 (+9 TradeImportTests); `npx tsc -b` sạch. t074 (41 kiểm tra): 14 dòng → 13 chứng từ (MH/HD USD tỷ giá danh mục và ghi tay,
  HĐ chip tự chia lô tồn đầu kỳ + MH-02, CK thường + CK theo lô, TL theo số CT và theo số HĐ ngoại tệ, TM theo số HĐ và TM hàng đích danh, XK lô đã chuyển kho),
  sổ 131 / tồn kho theo kho / giá vốn đúng; 11 lỗi báo đúng dòng (trả quá, không thấy gốc, thiếu tỷ giá EUR, NK ngoại tệ, CK thiếu kho nhận, vàng, lô sai,
  thiếu lô, khác loại tiền với gốc, gốc của đối tượng khác, số HĐ khớp 2 chứng từ); API trực tiếp bằng XAU → 400. t062 chạy lại đạt. Ảnh `w75-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: chọn lô đích danh ở lệnh lắp ráp / tháo dỡ
- Migration `057_assembly_lots.sql`: assembly_order_lines.source_line_id / source_opening_id (lô linh kiện), assembly_orders.source_line_id / source_opening_id
  (lô hàng tháo).
- `Domain/Assembly.AllocateLots` (chia số lượng vào các lô theo thứ tự, trả phần thiếu) + test.
- `TradeEndpoints.LotsAsync` + LotRow tách từ GET /inventory/lots (dùng chung); `TradeService.EnsureVoucherLotsAsync` (kiểm tồn lô theo kho cho chứng từ lập qua
  SaveInTxAsync).
- `AssemblyEndpoints`: input có lô; ValidLines kiểm lô (chỉ hàng đích danh, một trong hai, đúng mặt hàng; tháo dỡ không chọn lô linh kiện, lắp ráp không chọn lô
  hàng); thực hiện: AutoLotsAsync (linh kiện đích danh chưa chọn lô → FIFO theo kho, trừ phần dòng khác đã chọn, tách và lưu dòng) / AutoProductLotAsync (tháo
  dỡ: một lô đủ, nhiều lô → báo), phiếu xuất mang lô, EnsureVoucherLotsAsync; chi tiết trả lô từng dòng + lô hàng tháo.
- Web `inventory/AssemblyScreen`: cột Lô xuất (chỉ hàng đích danh, lấy /inventory/lots theo kho dòng), ô Lô hàng tháo, cột Lô ở chi tiết, gợi ý nhiều lô.
- Kiểm thử: `dotnet test` 305/305; `npx tsc -b` sạch. t073 (≈20 kiểm tra): 5 kiểu chọn lô sai bị chặn; lắp 6 máy tự chọn tồn đầu kỳ 2 + NK1 4 (tách dòng, phiếu
  xuất đúng lô, 29,6tr, 154 = 0); chọn tay lô NK2; thiếu lô → báo, lệnh nháp giữ nguyên; xuất lô từ kho khác → chặn; tháo dỡ tự lấy lô máy lệnh 1, cần 2 lô →
  báo, chọn tay lô lệnh 2; huỷ hết → lệnh giữ lô đã chọn, thực hiện lại đúng giá. t019 (lô đích danh), t058, t072 chạy lại đạt. Ảnh `w74-*.png`. Đã dọn.

## 2026-12-09 — Claude — ERP: chi phí lắp ráp / tháo dỡ thêm
- Migration `056_assembly_costs.sql`: bảng assembly_order_costs (diễn giải, TK, đối tượng, số tiền) + assembly_orders.cost_voucher_id.
- `Domain/Assembly.CostProblem` (TK bắt buộc, không 15x, số tiền nguyên đồng > 0, ≤ 20 dòng) + test.
- `AssemblyEndpoints`: AssemblyCostInput / Costs; ValidCosts (TK chi tiết có trong hệ thống, TK theo dõi đối tượng phải chọn đối tượng của đơn vị); lưu / sửa
  lệnh kèm chi phí; thực hiện lập PK Nợ 154 / Có TK (VoucherService.SaveInTxAsync, ghi sổ theo lựa chọn) rồi NK = XK + chi phí; SyncAsync (tính lại giá) cộng
  total_amount_vnd của phiếu chi phí; huỷ thực hiện / xoá lệnh xoá cả phiếu chi phí; danh sách / chi tiết trả extra_cost, cost_voucher.
- `VoucherService`: EnsureNotAssemblyCost chặn sửa / xoá / ghi – bỏ ghi sổ phiếu chi phí do lệnh lập.
- Web `inventory/AssemblyScreen`: bảng Chi phí thêm trong hộp thoại lệnh (TK Có, đối tượng, số tiền, cộng), cột Chi phí thêm + phiếu chi phí ở danh sách,
  bảng chi phí ở chi tiết, thông báo thực hiện "linh kiện + chi phí = tổng".
- Kiểm thử: `dotnet test` 304/304; `npx tsc -b` sạch. t072 (≈25 kiểm tra): 5 kiểu chi phí sai bị chặn (TK 15x, 331 thiếu đối tượng, số lẻ, TK tổng hợp, TK
  không có); lắp 2 máy 11tr + công 400.000 (3341) + gia công 600.000 (331 – NCC01) = NK 12tr (6tr / bộ), PK ghi sổ đúng, 154 = 0; xoá / bỏ ghi sổ / sửa PK
  riêng bị chặn; tính giá lại sau nhập CPU giá cao: NK = XK mới + 1tr, 154 = 0; tháo 1 máy + 200.000 → linh kiện = máy + 200.000; huỷ / xoá lệnh xoá 3 phiếu,
  154 / 3341 / 331 về 0. t058 (lắp ráp cũ) chạy lại đạt. Ảnh `w73-*.png`. Đã dọn (CSDL về mốc).

## 2026-12-09 — Claude — ERP: email tóm tắt việc cần làm mỗi sáng
- Migration `055_todo_digest.sql`: mail_settings.todo_digest (mặc định true) + todo_digest_hour (5–11, mặc định 7); users.todo_digest; bảng todo_digest_runs.
- `TodoEndpoints.BuildAsync(conn, companyId, today, log)` tách khỏi GET /todo (danh sách không phụ thuộc người xem, đã xếp theo mức độ).
- `Domain/TodoDigest`: VnNow (Asia/Ho_Chi_Minh), ShouldSend (thứ 2 – thứ 7, từ giờ đặt đến trước 12h, chưa gửi hôm nay), Build (tiêu đề "Việc cần làm dd/MM —
  đơn vị: n việc, k cần xử lý ngay", 3 nhóm, số tiền, cách tắt) + 2 test.
- `Features/TodoDigestService` + `TodoDigestWorker` (TodoDigest:Enabled / IntervalMinutes 15 / StartDelaySeconds 120): try-lock toàn cục, đơn vị bật thư + bật
  tóm tắt + tới giờ; lượt nền giữ chỗ ngày trước khi gửi (không gửi hai lần), không có việc thì không gửi; người nhận = còn hoạt động, có email hợp lệ, không tự
  tắt, vào được đơn vị, is_admin hoặc quyền voucher.edit / sys.admin. API: POST /mail/todo-digest/send-now (ghi ngày → sáng nay lượt nền không gửi lại),
  /mail/todo-digest/test; GET / PUT /auth/me/preferences (todo_digest). Mail settings đọc / lưu 2 cờ mới.
- Web: MailSettingsScreen (ô bật, giờ gửi, gửi gần nhất, nút thử / gửi ngay, tên loại "Việc cần làm mỗi sáng"; sửa bố cục khung cấu hình bị ép), Shell menu tài
  khoản có mục bật / tắt nhận email.
- Kiểm thử: `dotnet test` 303/303; `npx tsc -b` sạch. t071 (≈30 kiểm tra, smtp_sink cổng 2528, API chạy TodoDigest__StartDelaySeconds=5 IntervalMinutes=1):
  Việc cần làm có chứng từ nháp + kiểm kê quỹ; người dùng tự tắt; giờ 12 bị chặn; gửi thử 1 thư (tiêu đề, nhóm, lời nhắc tắt), không ghi ngày; gửi ngay chỉ tới
  kế toán + quản trị (không: chỉ xem, tự tắt, bị khoá, không email), ghi 09/12 = 2, mail_log; job nền hôm nay đã gửi → không gửi; xoá ngày → job nền gửi đúng 2
  thư, lượt sau không gửi lại; tắt gửi thư → gửi ngay báo lỗi. t070 chạy lại đạt. Ảnh `w72-*.png`. Đã dọn (CSDL về mốc).

## 2026-12-09 — Claude — ERP: email báo lỗi chứng từ định kỳ tự lập
- Migration `054_mail_notify_recurring.sql`: mail_settings.notify_recurring (mặc định true); Mailer / MailEndpoints đọc / lưu cờ.
- `Domain/RecurringMail`: Recipients (người lưu mẫu còn hoạt động + có email + vào được đơn vị, không thì quản trị đơn vị — trùng email gửi một lần),
  Build (tiêu đề 1 mẫu / n mẫu, bảng mẫu + loại + lý do, câu giải thích khi gửi thay quản trị; chỉ thoát ký tự đặc biệt HTML, giữ chữ có dấu) + 2 test.
- `VoucherTemplateEndpoints.AutoRunAsync(..., notify)`: gom lỗi mới (error khác auto_error cũ), sau commit NotifyAsync — tắt / chưa cấu hình thư thì bỏ
  qua, mỗi người nhận một thư (Mailer.SendAsync, kind recurring-error, ghi mail_log), gửi lỗi chỉ log. Job nền và POST /auto-run notify = true; lưu mẫu không.
- Web: Cấu hình thư có ô "Gửi email khi chứng từ định kỳ không tự lập được"; nhật ký gửi thư có tên loại recurring-error, debt-confirm, einvoice.
- Kiểm thử: `dotnet test` 301/301; `npx tsc -b` sạch. t070 (≈25 kiểm tra, máy nhận thư giả smtp_sink cổng 2527): lưu mẫu không gửi; lượt tự lập mẫu EUR thiếu
  tỷ giá → 1 thư cho người lưu (tiêu đề, lời chào, đơn vị, loại, lý do, hướng dẫn), mail_log sent; chạy lại cùng lỗi không gửi; mẫu thứ hai lỗi → thư riêng;
  khoá người lưu → thư gộp 2 mẫu gửi quản trị + câu giải thích; tắt công tắc / tắt gửi thư → không gửi, lượt chạy bình thường; máy chủ thư hỏng → mail_log
  failed, lượt chạy vẫn xong; có tỷ giá → lập được, không gửi. t063 chạy lại đạt. Ảnh `w71-*.png`. Đã dọn (CSDL về mốc).

## 2026-12-09 — Claude — ERP: hoá đơn bán / mua hàng định kỳ
- Migration `053_voucher_template_trade.sql`: voucher_templates nhận voucher_type HD / MH; bảng voucher_template_items (mặt hàng, kho, số lượng, đơn giá,
  chiết khấu, thuế suất, TK, vụ việc).
- `VoucherTemplateEndpoints`: VoucherTemplateItemInput + Items; Validate HD / MH (bắt buộc đối tượng, ≥ 1 dòng hàng, lưu thử nháp qua TradeService);
  TradeInputAsync (diễn giải điền kỳ, TK công nợ = header_account, hạn TT = ngày lập + payment_terms_days, HD ngày HĐ = ngày lập, MH để trống số / ngày HĐ);
  GenerateOneAsync lập qua TradeService.SaveInTxAsync + CreditEndpoints.EnforceInvoiceAsync khi HD ghi sổ (theo chế độ hạn mức của đơn vị); Totals gộp
  dòng hạch toán + dòng hàng (gồm thuế); chi tiết trả items; from-voucher chép trade_lines. TradeService truyền qua POST / PUT / generate / auto-run và
  RecurringVoucherService (job nền).
- Web `gl/RecurringVoucherScreen`: loại HD / MH, Khách hàng / Nhà cung cấp, TK công nợ, bảng dòng hàng (chọn mặt hàng lấy giá + thuế suất, tiền gồm thuế),
  MH mặc định để nháp, hộp thoại rộng hơn với mẫu hoá đơn, gợi ý nghiệp vụ.
- Kiểm thử: `dotnet test` 299/299; `npx tsc -b` sạch. t069 (≈25 kiểm tra): 4 mẫu sai bị chặn; HD dịch vụ cuối tháng lập 2 kỳ: 22.000.000, ngày HĐ = ngày lập,
  hạn TT +15, diễn giải điền kỳ, Nợ 131 / Có 5113, 33311; chế độ chặn hạn mức: HD 22tr khách hạn mức 5tr → "Vượt hạn mức nợ 17.000.000…" lên mẫu + Việc cần
  làm, không lập dở, đổi để nháp → lập được; MH internet tự lập nháp, hạn TT +30, bút toán dự kiến Nợ 6427, 1331 / Có 331; HD USD 1.000 × 25.400; hàng chưa
  tồn → "Kho K1 không đủ hàng HH01…", kỳ vẫn chờ; tạo mẫu từ HD có sẵn. t063 / t068 chạy lại đạt. Ảnh `w70-*.png`. Đã dọn (CSDL về mốc).

## 2026-12-09 — Claude — ERP: chứng từ định kỳ ngoại tệ
- Migration `052_voucher_template_currency.sql`: voucher_templates thêm currency, rate_mode (day / book / fixed), fixed_rate.
- `Domain/RecurringVoucher`: PeriodRate (fixed / book → danh mục khi hết số dư / day), RateProblem (book chỉ PC / BN, fixed cần tỷ giá ≤ 4 số lẻ) + 2 test.
- `VoucherTemplateEndpoints`: input / TplRow / DueItem có currency; RateAsync lấy tỷ giá kỳ (danh mục đến ngày lập, ghi sổ bình quân TK tiền đầu phiếu —
  PC: TK tiền mặt, BN: TK của tài khoản ngân hàng, cố định); lỗi thiếu tỷ giá là lỗi kỳ (tự lập ghi lên mẫu). Validate: loại tiền có, không cho vàng,
  BC / BN tài khoản ngoại tệ phải cùng loại tiền; lưu thử với tỷ giá giả (chỉ kiểm TK / số lẻ). Kết quả lập kèm "Tỷ giá USD 25.400". Chi tiết / danh sách / runs
  trả currency, rate_mode, fixed_rate, exchange_rate, total_amount_vnd; from-voucher giữ loại tiền. Todo chỉ cộng số tiền mẫu VND.
- Sửa định dạng ngày trong thông báo lỗi (dd/MM/yyyy theo vùng máy ra "09-12-2026") ở mẫu định kỳ và đối chiếu sao kê.
- Web `gl/RecurringVoucherScreen`: ô Loại tiền + Tỷ giá mỗi kỳ (+ ô tỷ giá cố định), tài khoản NH ngoại tệ tự đổi loại tiền, số tiền 2 số lẻ, số tiền danh sách /
  đến hạn / tổng chọn theo loại tiền, lịch sử kỳ "× 25.400 = 30.480.000 đ".
- Kiểm thử: `dotnet test` 299/299; `npx tsc -b` sạch. t068 (≈30 kiểm tra): 7 mẫu sai bị chặn; PK USD cuối tháng → 31/10 × 25.400, 30/11 × 25.300 (tỷ giá
  đến ngày lập); BN tài khoản USD ghi sổ bình quân tự lập 09/12: 1.200 × 25.400 = 30.480.000, Có 1122; PK EUR chưa có tỷ giá → lỗi lên mẫu + Việc cần làm,
  thêm tỷ giá → tự lập 250 × 27.500, hết lỗi; PC tỷ giá cố định 500 × 24.000; tạo mẫu từ BN USD giữ USD / ghi sổ bình quân; đổi về VND bỏ tỷ giá cố định.
  t063 (định kỳ VND) chạy lại đạt. Ảnh `w69-*.png`. Đã dọn (CSDL về mốc).

## 2026-12-09 — Claude — ERP: đối chiếu sao kê ngoại tệ, vàng
- `BankReconEndpoints`: Bank thêm Currency / Kind / Unit / Decimals + Fmt; BookAsync, BookBalanceAsync (mới, trả cả VNĐ), khớp tay dùng nguyên tệ
  (debit_fc − credit_fc, lọc e.currency = loại tiền tài khoản) khi tài khoản ngoại tệ / vàng; bộ lọc bút toán thuộc tài khoản: chứng từ ghi đúng tài khoản,
  hoặc (TK không dùng chung) không ghi / ghi tài khoản ngân hàng của TK khác (vb.gl_account <> e.account) — sửa lỗi bỏ sót chuyển tiền giữa hai tài khoản.
  Lập chứng từ từ sao kê: loại tiền tài khoản, BankCreateLine.Rate (trống → BankRecon.CreateRate: vào = danh mục ngày, ra = ghi sổ bình quân), chi tiết trả
  suggest_rate, summary.book_balance_vnd, danh sách có currency / unit; tiêu đề cột nhận "Khối lượng", "Số lượng".
- `Domain/BankRecon.CreateRate` + 2 test (khớp USD / vàng có số lẻ, tỷ giá mặc định).
- Web `BankReconScreen`: cột / KPI theo đơn vị tài khoản (USD, chỉ) và số lẻ, dòng mô tả loại tiền, hộp thoại lập chứng từ có cột tỷ giá / giá vàng.
- Kiểm thử: `dotnet test` 297/297; `npx tsc -b` sạch. t067 (≈25 kiểm tra): sao kê USD 5 dòng tự khớp 3 (kể cả 1.000 USD mua từ tài khoản VNĐ), sổ
  11.950,50 + 1,25 = sao kê 11.951,75; khớp tay sai báo "1.250,5 USD … -300 USD"; lãi 2,35 USD → BC × 25.400 = 59.690, phí 1,10 USD tỷ giá gõ tay 25.123;
  sao kê vàng cột "Số lượng" tự khớp 2/3, phí lưu ký 0,05 chỉ → BN × giá ghi sổ 15.200.000 = 760.000; sao kê VNĐ khớp 2/2. t055 (sao kê VNĐ cũ) chạy lại
  đạt. Ảnh `w68-*.png`. Đã dọn (CSDL về mốc).

## 2026-12-09 — Claude — ERP: vàng gửi ngân hàng TK 1123, xác nhận số dư tiền gửi
- `Domain/GoldRules`: IsGoldAccount (1113x / 1123x), VoucherProblem (TK vàng ↔ loại vàng), OpeningProblem, BankAccountProblem (1121 VND, 1122 ngoại tệ,
  1123 vàng). Áp ở VoucherService (trừ chứng từ hệ thống; tài khoản ngân hàng gửi vàng phải đúng loại vàng), số dư đầu kỳ (tay + Excel, vàng cần khối
  lượng), danh mục tài khoản ngân hàng (tay + Excel).
- Migration `051_bank_confirmations.sql`; `Domain/BankConfirm` (Settle: BN Nợ 1388 / BC Có 3388 theo số ngân hàng, AmountProblem) + `BankConfirmPrint`
  (bảng đối chiếu VNĐ / ngoại tệ / vàng, chữ ký Người lập / KTT / Giám đốc); `BankConfirmEndpoints` /bank-confirmations (list, book, chi tiết, pdf,
  lập / sửa / xoá, settle — chặn khi sổ đổi sau lúc lưu, không coi chứng từ xử lý của chính bảng là nháp). Dùng chung Book / BookForeign / DayRate của
  CashCountEndpoints (chuyển internal).
- `CashReportEndpoints` cash-balances: tách theo loại tiền (bank → loại tiền tài khoản; 1112 / 1113 / 1122 / 1123 không gắn bank → loại tiền bút toán),
  thêm unit; chỉ gán bank_account_id khi gl_account = TK bút toán.
- Web: `cash/BankConfirmScreen.tsx` (registry cash/bank-confirm, icon Landmark), VoucherEditor đổi loại tiền theo tài khoản ngân hàng ngoại tệ / vàng,
  catalogs (nhãn loại vàng ở tài khoản ngân hàng), CashBalanceScreen (Loại tiền "XAU (chỉ)", cột nguyên tệ / khối lượng, rowKey theo loại tiền).
- Kiểm thử: `dotnet test` 295/295 (+4 BankConfirmTests); `npx tsc -b` sạch. t066 (≈55 kiểm tra): 4 tài khoản ngân hàng sai TK ↔ loại tiền bị chặn; đầu kỳ 1123
  VND / XAU thiếu khối lượng / 1122 XAU bị chặn; PK VND vào 1123, XAU vào chi phí, BC VND vào tài khoản vàng bị chặn; BN mua 20 chỉ × 15.300.000 từ tài khoản
  VNĐ; sổ 1123 30 chỉ / 456.000.000 (giá ghi sổ 15.200.000); xác nhận 29,5 chỉ → sổ hơn 0,5 chỉ = 7.600.000, PDF, BN Nợ 1388 / Có 1123 0,5 chỉ gắn tài
  khoản vàng; TK VNĐ sổ kém 250.000 → ghi phí → báo cũ, chặn, Lưu lại → BC nháp 1.250.000 Có 3388; báo cáo số dư: 1123 29,5 chỉ (VCBV), 1121 một dòng VNĐ;
  đánh giá tháng 12: 1123 +1.475.000, 1388 +25.000. t063 / t064 / t065 chạy lại đạt. Ảnh `w67-*.png`. Đã dọn (CSDL về mốc).

## 2026-12-09 — Claude — ERP: kiểm kê quỹ vàng tiền tệ (TK 1113)
- Migration `050_gold_currency.sql`: currencies thêm kind (currency | gold), unit (bắt buộc với vàng); seed XAU — Vàng miếng 99,99, chỉ, 2 số lẻ.
  Vàng tiền tệ = một "loại tiền": nguyên tệ là khối lượng, tỷ giá là giá VNĐ / đơn vị → chứng từ, sổ cái (debit_fc / credit_fc), đánh giá cuối kỳ dùng chung.
- `CatalogEndpoints`: GET /currencies trả kind, unit; thêm POST /currencies và PUT /currencies/{code} (CatEdit; mã 3 ký tự, số lẻ 0–2, vàng cần đơn vị;
  đã có chứng từ / số dư thì không đổi số lẻ / loại; VND không sửa).
- `Domain/CashCount`: GoldPieces(unit) (chỉ: 10/5/2/1/0,5; lượng: 1/0,5/0,2/0,1), Standard / Normalize / Problem nhận goldUnit, Settle(gold) diễn giải
  "Vàng tiền tệ …" + test. `CashCountPrint`: 08b-TT cho vàng (Khối lượng / cái, Khối lượng (chỉ), Đơn giá (đ/chỉ), từng loại "… loại 10 chỉ").
- `CashCountEndpoints`: TK 1113x = quỹ vàng (chỉ nhận loại vàng; 1112 không nhận vàng), danh sách số dư lọc theo kind, tự chọn loại vàng (không có → báo
  khai danh mục), trả kind / unit / currency_name; danh sách bảng có unit.
- `VoucherPrint` / `PrintEndpoints`: chứng từ vàng in VNĐ + "vàng XAU: 20 chỉ × 15.000.000 đ/chỉ", bằng chữ VNĐ; phiếu kế toán có cột Khối lượng.
- `PeriodEndService` (fx): loại thêm 1111 / 1121 (tiền Việt) khỏi đánh giá — phiếu mua ngoại tệ / vàng trả VNĐ ghi bên Có 1111 / 1121 kèm nguyên tệ.
- Web: CurrencyScreen (cột Loại / Đơn vị, thêm / sửa loại tiền / vàng, nhãn giá vàng), VoucherEditor (Giá vàng (đ/chỉ), Khối lượng, bằng chữ VNĐ; **sửa
  lỗi** mở chứng từ ngoại tệ bị thay tỷ giá đã lưu bằng tỷ giá danh mục), Trade / Order / PriceList ẩn loại vàng, CashCountScreen hỗ trợ TK 1113
  (Loại vàng, số cái theo khối lượng / cái, giá quy đổi đ/chỉ), registry thêm từ khoá.
- Kiểm thử: `dotnet test` 291/291 (+4: vàng ở CashCount, PDF chứng từ vàng, PDF kiểm kê VND / USD / vàng); `npx tsc -b` sạch. t065 (≈60 kiểm tra):
  danh mục thêm / sửa / trùng / sai mã, không đổi số lẻ XAU khi đã có chứng từ; mua vàng 20 chỉ × 15.000.000 + 5 × 15.400.000 + nhẫn 3 × 14.800.000
  bằng phiếu chi TK 1111; phiếu in VNĐ + bằng chữ; TK 1113 tự chọn XAU 25 chỉ / 377.000.000 (giá ghi sổ 15.080.000); 1112 / 1113 không lẫn loại;
  đếm 2 × 10 + 4 × 1 = 24 chỉ → thiếu 1 chỉ = 15.080.000, PDF 08b vàng, phiếu chi 1 chỉ Nợ 1381 / Có 1113, quỹ còn đúng dòng II; nhẫn khớp;
  đánh giá tháng 12 chỉ còn lỗ 1.920.000 trên 1113 (1111, 1381 không bị đánh giá). t064 (ngoại tệ) chạy lại đạt. Ảnh `w66-*.png`. Đã dọn (CSDL về mốc).

## 2026-12-09 — Claude — ERP: kiểm kê quỹ ngoại tệ (mẫu 08b-TT)
- Migration `049_cash_count_foreign.sql`: cash_counts thêm currency, book_fc, counted_fc, rate (bảng ngoại tệ: book_balance / counted_amount là VNĐ).
- `Domain/CashCount`: ForeignNotes + Standard(currency) (mệnh giá giấy bạc 13 loại tiền), Normalize / Problem theo loại tiền và số lẻ,
  BookRate (VNĐ sổ / nguyên tệ sổ, 4 số lẻ), ForeignResult (chênh lệch nguyên tệ × tỷ giá làm tròn đồng như dòng chứng từ; VNĐ thực tế = VNĐ sổ − VNĐ
  chênh lệch), Settle(..., currency) + 3 test.
- `Domain/CashCountPrint`: in 08b-TT (STT, Diễn giải, ĐVT, Số lượng, Đơn giá, Nguyên tệ, Tỷ giá, Quy ra VNĐ; chữ ký Thủ quỹ / Kế toán trưởng / Người
  chịu trách nhiệm kiểm kê); tách phần chung với 08a-TT.
- `CashCountEndpoints`: TK 1112x = quỹ ngoại tệ (bắt buộc loại tiền), 1113x báo chưa hỗ trợ vàng tiền tệ; book-balance trả số dư từng loại tiền, tự chọn
  loại có số dư lớn nhất, tỷ giá ghi sổ + tỷ giá danh mục, mệnh giá chuẩn; tỷ giá mặc định = ghi sổ bình quân → tỷ giá danh mục → báo nhập khi có chênh lệch;
  settle lập PT / PC bằng nguyên tệ theo tỷ giá của bảng, chặn khi sổ quỹ đã đổi so với lúc lưu (cả VND); chi tiết không báo "cũ" và không đếm phiếu
  xử lý của chính bảng là nháp sau khi đã lập phiếu (lỗi cũ của bản VND).
- `PeriodEndService` (fx): loại 1381 / 3381 khỏi đánh giá tỷ giá (không phải khoản mục tiền tệ; tránh số dư ảo khi xử lý tiếp bằng VNĐ).
- Web `cash/CashCountScreen.tsx`: chọn TK 1112 → ô Loại tiền, mệnh giá theo loại tiền, kết quả nguyên tệ + VNĐ, ô tỷ giá quy đổi (nút lấy tỷ giá ghi sổ /
  danh mục), nút in đổi 08a/08b, danh sách hiện nguyên tệ; registry thêm từ khoá 08b / ngoại tệ.
- Kiểm thử: `dotnet test` 287/287; `npx tsc -b` sạch. t064 (≈75 kiểm tra) trên đơn vị riêng: quỹ USD 3 phiếu khác tỷ giá → sổ 1.250 USD / 31.687.500,
  ghi sổ bình quân 25.350; tự chọn USD, nhắc 1 phiếu USD nháp (không tính VND); 8 trường hợp nhập sai; thiếu 50 USD = 1.267.500; ghi sổ phiếu nháp → báo cũ,
  chặn lập phiếu, Lưu lại; PDF 08b (pypdf); phiếu chi 60 USD × 25.350 = 1.521.000, sổ cái Nợ 1381 / Có 1112 USD, quỹ còn đúng dòng II; EUR thừa 5 tỷ giá
  gõ tay → phiếu thu nháp Có 3381; JPY không tỷ giá → báo nhập; bảng VND + 08a không đổi; đánh giá tỷ giá tháng 12 chỉ còn 1112 (lãi 59.500), không 1381.
  Ảnh `w65-*.png` (màn + PDF 08a/08b). Đã dọn (CSDL về đúng mốc).

## 2026-12-09 — Claude — ERP: chứng từ định kỳ tự lập (job nền)
- Migration `048_voucher_template_auto.sql`: voucher_templates thêm auto_generate, auto_after (mốc đã tự lập tới), updated_by, auto_error, auto_error_at;
  voucher_template_runs thêm auto.
- `Domain/RecurringVoucher`: AutoAfterOnSave (vừa bật → hôm qua; đang bật lưu lại → giữ mốc; tắt → null), AutoPeriods (kỳ sau mốc, đến hôm nay, theo
  ngày) + 2 test.
- `VoucherTemplateEndpoints`: tách GenerateOneAsync (savepoint, ghi run.auto) dùng chung cho bấm tay và tự lập; `AutoRunAsync(conn, vouchers, companyId,
  today, log)` — khoá cùng khoá advisory với /generate, chứng từ đứng tên coalesce(updated_by, created_by) (phải còn hoạt động, có voucher.edit, vào được
  đơn vị; ghi sổ khi có voucher.post), lập từng kỳ theo ngày, dời mốc sau mỗi kỳ, kỳ lỗi → ghi auto_error và dừng các kỳ sau của mẫu; không lỗi thì mốc
  đuổi kịp run_date lớn nhất ≤ hôm nay (kỳ bấm tay trước lượt chạy bị xoá sau này cũng không tự lập lại). Lỗi trùng lần trước không ghi lại / không log lại.
  POST / PUT mẫu: lưu updated_by, tính auto_after, xoá lỗi cũ, sau commit tự lập luôn (lỗi bất ngờ chỉ log) và trả `auto`. Thêm `POST /auto-run`.
- `Features/RecurringVoucherWorker.cs`: RecurringVoucherService (try-lock toàn cục, mọi đơn vị đang hoạt động có mẫu tự lập) + RecurringVoucherWorker
  (RecurringVouchers:Enabled / IntervalMinutes mặc định 60 / StartDelaySeconds mặc định 90). Đăng ký ở Program.cs.
- `/todo` thêm việc `recurring-auto` (high): mẫu không tự lập được + lý do đầu tiên.
- Web `gl/RecurringVoucherScreen.tsx`: ô "Tự lập khi đến ngày" (mẫu mới bật sẵn), cột Cách lập (tự lập / lỗi tự lập / bấm tay), khung lỗi ở Các kỳ đã
  lập, đánh dấu "tự lập" trong lịch sử kỳ, báo kết quả tự lập khi lưu mẫu.
- Kiểm thử: `dotnet test` 284/284; `npx tsc -b` sạch. t063 (≈45 kiểm tra) trên đơn vị riêng: mẫu cuối tháng bật hôm nay → mốc 08/12, kỳ 9–11 vẫn lập tay;
  mẫu ngày 9 → lưu xong tự lập ngay 09/12 và ghi sổ; lùi mốc → lập 3 kỳ theo thứ tự, nhật ký auto-generate, chạy lại không trùng; xoá chứng từ tự lập
  → không lập lại; kỳ khoá sổ → lỗi lên mẫu + Việc cần làm đỏ, dừng kỳ sau, giữ mốc, bỏ qua kỳ → lập tiếp và hết lỗi; người lưu không có quyền ghi sổ → nháp
  đứng tên người đó; người lưu bị khoá → lỗi, admin lưu lại → lập ngay; lập tay trước lượt chạy rồi xoá → không lập lại; tắt / ngừng dùng → không chạy.
  Job nền thật (StartDelaySeconds=5): log "Đã tự lập 2 chứng từ định kỳ", đúng 2 kỳ. Ảnh `w64-*.png`. Đã dọn (CSDL về đúng mốc).

## 2026-12-08 — Claude — ERP: nhập hoá đơn bán / mua, phiếu nhập / xuất kho từ Excel (làm thêm sau 7 việc của đợt)
- `Domain/TradeImport` (+ 8 test): TypeOf (HD / MH / NK / XK hoặc tên), GroupRows, HeaderProblem (cùng ngày / đối tượng / TK công nợ / hoá đơn; bán, mua cần
  đối tượng trừ khi TK thanh toán 11x; bán, mua, nhập cần đơn giá), NeedsPrice.
- API `Features/TradeImportEndpoints.cs` `/trade-import` (tệp mẫu + hướng dẫn, columns, POST apply / post): mặt hàng / kho / đối tượng / vụ việc theo mã, kho
  trống = kho duy nhất, hàng dịch vụ không cần kho; số tay đã có → lỗi; hoá đơn trùng (ký hiệu + số, mua thêm theo NCC) → lỗi; lưu từng chứng từ bằng
  TradeService trong savepoint (giá vốn, tồn âm, hạn mức nợ — có quyền vượt hạn mức thì cho), "Dòng N" → dòng Excel.
- Web: `cash/VoucherImportScreen.tsx` tách thành `ExcelDocImport` dùng chung (endpoint, tên loại, lời dẫn) → VoucherImportScreen + TradeImportScreen;
  đăng ký `sales/excel-import`, `purchase/excel-import`.
- Kiểm thử: `dotnet test` 282/282; `npx tsc -b` sạch. t062 (24 kiểm tra): tải mẫu; 8 dòng → 6 chứng từ (HĐ 3 dòng 3,96 tr gồm CK 5% + dịch vụ); kiểm tra
  không ghi; nhập + ghi sổ 2 HD / 2 MH / NK / XK; HĐ ký hiệu-số-ngày, thuế 360.000; vật tư còn 160; 1111 = bán lẻ − mua tiền mặt; XK tự tính giá vốn;
  tệp 9 dòng: 8 lỗi đúng câu (HĐ mua trùng, thiếu khách, hàng lạ, thiếu giá, xuất quá tồn, số đã có, SL 0, kho lạ) → không ghi gì. Ảnh `w63-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: Việc cần làm trên Tổng quan (đợt hoàn thiện tự làm, việc 7)
- API `Features/TodoEndpoints.cs` `GET /todo` (quyền voucher.view): 13 việc, mỗi việc tính trong try / catch riêng (lỗi → log cảnh báo, bỏ việc đó):
  drafts, recurring (`VoucherTemplateEndpoints.DueAsync`), ar-overdue (`DebtEndpoints.AgingAsync` 131, nhóm quá hạn), ap-due (AgingAsync 331, hạn ≤ 7 ngày,
  đỏ nếu đã quá hạn), tax (`TaxExtraEndpoints.Calendar` năm nay + năm sau, kỳ GTGT theo tuỳ chọn đơn vị, ≤ 10 ngày), bank-recon, cash-requests (submitted /
  approved chưa lập phiếu), einvoice (error / draft / sent), orders (SO open quá ngày giao), reorder (tồn < min_stock), assembly (lệnh nháp), period-lock
  (tháng trước — trước ngày 10 thì tháng trước nữa — có chứng từ mà chưa khoá), cash-count (quỹ > 0 và > 31 ngày chưa kiểm kê). Sắp xếp high → warn → info.
- Web `screens/TodoPanel.tsx`: TodoPanel (thẻ việc có viền màu theo mức, số tiền, bấm mở màn) đặt đầu Tổng quan (gọn 6 việc + Xem tất cả), TodoScreen
  `overview/todo`; CSS `.todo-*` dùng biến màu theme.
- Kiểm thử: `dotnet test` 274/274; `npx tsc -b` sạch. t061 (16 kiểm tra): đơn vị trống không có việc; dựng dữ liệu → đủ 8 việc (nợ quá hạn đỏ đứng đầu 20 tr,
  hoá đơn mua hạn 11/12 vàng → đề xuất thanh toán, 1 nháp, 1 kỳ định kỳ, đề nghị 4 tr, 1 mặt hàng dưới tồn tối thiểu, tháng 10 chưa khoá, quỹ 50 tr chưa
  kiểm kê); ghi sổ nháp + khoá tháng 10 + lập kỳ định kỳ + kiểm kê quỹ → hết 4 việc đó. Nhật ký API không có việc nào lỗi ngầm. Ảnh `w62-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: chứng từ định kỳ (đợt hoàn thiện tự làm, việc 6)
- Migration `047_voucher_templates.sql`: voucher_templates (loại PT / PC / BC / BN / PK, đối tượng, diễn giải, TK tiền / TK ngân hàng, lặp monthly /
  quarterly / yearly, ngày 0 = cuối tháng, từ – đến, auto_post, is_active) + voucher_template_lines + voucher_template_runs (khoá template + kỳ;
  voucher_id on delete cascade → xoá chứng từ thì kỳ đến hạn lại; skipped = bỏ qua kỳ).
- `Domain/RecurringVoucher` (+ 5 test): DayIn, Occurrences, Next, PeriodKey (2026-03 / 2026-Q1 / 2026), PeriodLabel, Fill ({ky} {thang} {quy} {nam}).
- API `Features/VoucherTemplateEndpoints.cs` `/voucher-templates`: danh sách (số tiền, số kỳ đến hạn, kỳ gần nhất, lần tới), chi tiết + lịch sử kỳ, due
  (`DueAsync` dùng chung), thêm / sửa (kiểm bằng cách lưu thử chứng từ ở kỳ đầu — kỳ khoá / trước ngày dùng phần mềm thì thử ngày hôm nay — trong
  savepoint rồi huỷ), xoá (giữ chứng từ), from-voucher (chép đầu phiếu + dòng, hàng tháng từ tháng sau, ngày cuối tháng nếu chứng từ gốc ngày cuối tháng),
  generate (khoá theo đơn vị, mỗi kỳ một savepoint, ghi sổ khi mẫu tự ghi sổ VÀ người lập có quyền), skip.
- Web `gl/RecurringVoucherScreen.tsx` (Tổng hợp › Chứng từ): khung Đến hạn lập (chọn kỳ, tổng tiền, Lập chứng từ đã chọn, Bỏ qua kỳ), lưới mẫu (đến hạn,
  lần tới, kỳ gần nhất), các kỳ đã lập, hộp thoại mẫu (TK tiền / TK NH theo loại, lặp + ngày, từ – đến, dòng TK Nợ / Có / số tiền / đối tượng / vụ việc),
  Tạo từ chứng từ có sẵn.
- Kiểm thử: `dotnet test` 274/274; `npx tsc -b` sạch. t060 (24 kiểm tra): 4 lỗi 400 (TK tổng hợp, 331 thiếu đối tượng, lặp sai, thiếu tên); 7 kỳ đến hạn
  theo ngày; bỏ qua kỳ (lặp lại 400); lập 3 CT đúng ngày + diễn giải theo kỳ, PK ghi sổ / PC nháp; lập lại báo không còn chờ; xoá CT tháng 10 → đến
  hạn lại; kỳ 10 khoá → lỗi riêng, kỳ 11 vẫn lập; danh sách due / kỳ gần nhất / lần tới; tạo từ chứng từ (số gõ chữ thường); số lạ 400; ngừng dùng → hết
  đến hạn; xoá mẫu giữ CT. Ảnh `w61-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: kiểm kê quỹ tiền mặt mẫu 08a-TT (đợt hoàn thiện tự làm, việc 5)
- Migration `046_cash_counts.sql`: cash_counts (số KKQ + yyMM + 3 số, ngày, giờ, TK 111x, số dư sổ quỹ lúc lưu, số đếm, members / denominations jsonb, lý do,
  kết luận, voucher_id phiếu xử lý — on delete set null).
- `Domain/CashCount` (+ 3 test): 11 mệnh giá chuẩn, Total, Problem, Difference (III = I − II theo mẫu), Settle (PT Có 3381 / PC Nợ 1381), Normalize.
  `Domain/CashCountPrint` (VoucherPrint partial): bảng kiểm kê quỹ 08a-TT PDF (I, II theo mệnh giá có số tờ, III, lý do thừa / thiếu, kết luận, 3 chữ ký).
- API `Features/CashCountEndpoints.cs` `/cash-counts`: danh sách, book-balance (sổ quỹ cuối ngày = số dư đầu kỳ + sổ cái đến ngày; số chứng từ tiền mặt
  nháp đến ngày), chi tiết (kèm sổ quỹ hiện tại để báo thay đổi), pdf, thêm / sửa (tính lại sổ quỹ, chặn khi đã có phiếu), xoá, settle (VoucherService,
  người nhận / nộp = thủ quỹ của đơn vị, ghi sổ cần quyền). TK quỹ phải là TK chi tiết 111x.
- Web `cash/CashCountScreen.tsx` (Tiền › Nghiệp vụ): lưới bảng kiểm kê + biểu mẫu (mệnh giá × số tờ, kết quả I / II / III, ban kiểm kê, lý do, kết luận),
  In 08a-TT, Lập phiếu xử lý chênh lệch (khoá biểu mẫu sau khi lập), cảnh báo chứng từ chưa ghi sổ / sổ quỹ đổi sau khi lập bảng.
- Kiểm thử: `dotnet test` 269/269; `npx tsc -b` sạch. t059 (31 kiểm tra): sổ quỹ 47,655 tr + 1 nháp; TK 112 / 111 tổng hợp 400; số tờ âm / trùng mệnh giá 400;
  KKQ2603001; thiếu 2.000; PDF 08a-TT (xem ảnh w60-pdf.png); PC Nợ 1381 / Có 1111 người nhận thủ quỹ; lập lại / sửa / xoá khi có phiếu 400; sổ quỹ = số đếm;
  xoá phiếu → bỏ liên kết; bảng 2 thừa 598.000 → PT Nợ 1111 / Có 3381 nháp; bảng 3 khớp (mệnh giá 155.000 tự thêm) → settle 400. Ảnh `w60-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: lắp ráp, tháo dỡ hàng hoá (đợt hoàn thiện tự làm, việc 4)
- Migration `045_assembly_orders.sql`: assembly_orders (kind assemble / disassemble, số LR/TD + yyMM + 4 số, hàng, số lượng, kho, trạng thái, phiếu xuất / nhập)
  + assembly_order_lines (linh kiện, số lượng, kho, weight = tỷ trọng chia giá trị khi tháo dỡ, lưu lúc thực hiện).
- `Domain/Assembly` (+ 11 test): Scale (định mức × số lượng × (1 + hao hụt)), Allocate (chia theo tỷ trọng, lẻ dồn dòng lớn nhất, đều 0 → chia đều), PriceFor
  (đơn giá 2 số lẻ để SL × giá làm tròn đồng = đúng giá trị — dòng nhập kho tính tiền theo đơn giá), Problem.
- API `Features/AssemblyEndpoints.cs` `/assembly-orders`: danh sách (giá trị = giá vốn phiếu xuất), chi tiết (đơn giá / giá trị từng linh kiện), bom/{id},
  thêm (dòng trống → theo định mức), sửa / xoá (đã thực hiện → xoá 2 phiếu), execute (XK Nợ 154 → giá vốn → NK Có 154 cùng giá trị; tháo dỡ tỷ trọng
  = SL × giá mua, chưa có → giá bình quân hiện tại, chưa có → 1), undo (xoá NK rồi XK qua DeleteInTxAsync, kiểm tồn âm). `SyncAsync`: lệnh đã thực
  hiện trong tháng có giá trị nhập ≠ xuất → sửa đơn giá phiếu nhập + RebuildInTxAsync.
- `TradeService`: EnsureNotPeriodEnd chặn sửa / xoá / bỏ ghi sổ phiếu do lệnh lập; RebuildInTxAsync (internal); RecalcCostAsync mỗi tháng tính tối đa 3 lượt
  (bình quân → dựng lại chứng từ xuất → SyncAsync; dừng khi không còn phiếu nhập đổi giá).
- Web `inventory/AssemblyScreen.tsx` (Tồn kho › Nghiệp vụ): lưới lệnh + chi tiết linh kiện (đơn giá, giá trị), hộp thoại lập / sửa (Lấy theo định mức, thêm dòng,
  kho từng dòng), Thực hiện (ngày, ghi sổ luôn), Huỷ thực hiện, Xoá, bấm số phiếu mở phiếu kho.
- Kiểm thử: `dotnet test` 266/266; `npx tsc -b` sạch. t058 (31 kiểm tra): định mức × 2; 3 lỗi 400 (dịch vụ, không định mức, linh kiện = hàng); số LR26030001;
  kho K1 thiếu linh kiện → 400; lắp 2 máy 11 tr, 154 = 0, Nợ 154 / Có 1561; sửa lệnh đã thực hiện 400; xoá / bỏ ghi sổ phiếu do lệnh 400; tháo 1 máy 5,5 tr
  → 3 / 2 / 0,5 tr; huỷ lắp ráp khi máy đã tháo → tồn âm 400; nhập CPU giá cao + tính giá tháng: NK máy = XK linh kiện (12.016.473), tháo dỡ khớp
  (5.976.191), 154 = 0; huỷ thực hiện; xoá lệnh đã thực hiện xoá 2 phiếu. Ảnh `w59-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: nhập chứng từ thu / chi / báo có / báo nợ / phiếu kế toán từ Excel (đợt hoàn thiện tự làm, việc 3)
- `Domain/VoucherImport` (+ 13 test): TypeOf (mã PT… hoặc tên "Phiếu thu", "Ủy nhiệm chi"…), GroupRows (cùng loại + số = một chứng từ, kể cả dòng không liền
  nhau; số trống = chứng từ riêng), HeaderProblem (cùng ngày / TK ngân hàng / loại tiền / tỷ giá; một TK tiền mỗi phiếu; phiếu thu – chi phải 111x, báo
  có – nợ 112x, báo đúng chiều khi ghi ngược; thiếu TK đối ứng; phiếu kế toán cần đủ Nợ / Có), CashAccount.
- API `Features/VoucherImportEndpoints.cs` `/voucher-import`: tệp mẫu (7 dòng ví dụ + trang hướng dẫn), danh sách cột, POST (apply, post): đọc dòng (lỗi đọc →
  lỗi dòng), gộp, số tay đã có → lỗi, đối tượng / vụ việc theo mã, tài khoản NH theo mã / số tài khoản / TK 112x / duy nhất, lưu từng chứng từ bằng
  VoucherService trong savepoint (lỗi một chứng từ không hỏng cả lô), đổi "Dòng N" của VoucherService sang dòng Excel, cảnh báo có thể trùng (cùng loại,
  ngày, số tiền, đối tượng hoặc diễn giải); nhập khi không lỗi, ghi sổ cần quyền voucher.post.
- Web `cash/VoucherImportScreen.tsx` (Tiền › Nghiệp vụ): tải mẫu, chọn tệp, Ghi sổ luôn, Kiểm tra → Nhập; dòng tóm tắt theo loại, danh sách "Cần sửa" / "Lưu ý"
  theo dòng Excel, lưới chứng từ (bấm số chứng từ để mở sau khi nhập). CSS `.text-warn`.
- Kiểm thử: `dotnet test` 259/259; `npx tsc -b` sạch. t057 trên đơn vị riêng (42 kiểm tra): tệp mẫu để nguyên qua kiểm tra (7 dòng → 6 CT); kiểm tra không
  ghi; 8 dòng → 6 CT gộp PC-T3-9 và UNC001 (dòng 6 + 8); nhập + ghi sổ giữ số tay, 1111 +7,9 tr, BN gắn TK NH, dòng 1331 thuế suất 10% + giá trị chưa
  thuế, người nộp; tệp 9 dòng: 8 lỗi đúng câu (ghi ngược, thiếu tiền, đối tượng lạ, PK thiếu Có, loại sai, số đã có, 131 thiếu đối tượng, TK tổng hợp) →
  không ghi gì; 2 TK NH chung 1121 → báo ghi cột; theo mã BIDV / số tài khoản có khoảng trắng; nhập không ghi sổ; lưu ý trùng; thiếu cột 400.
  Ảnh `w58-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: nhập hoá đơn mua từ tệp XML hoá đơn điện tử (đợt hoàn thiện tự làm, việc 2)
- Migration `044_purchase_xml_maps.sql`: ghi nhớ ghép dòng hàng (MST người bán + tên dòng chuẩn hoá → item_id) theo đơn vị.
- `Domain/EInvoiceReader` (+ 4 test): đọc XML theo lược đồ hoá đơn điện tử (DLHDon / TTChung / NDHDon / NBan / NMua / DSHHDVu / TToan / MCCQT, tìm theo
  tên phần tử không phụ thuộc namespace); TChat 1 hàng hoá, 2 khuyến mại (bỏ + cảnh báo), 3 chiết khấu thương mại chia theo tỷ lệ vào các dòng cùng thuế
  suất, 4 ghi chú (bỏ); thuế suất 10% / 8% / 5% / 0% / KCT / KKKNT / KHAC:x%; cảnh báo lệch tổng tiền, thiếu MCCQT; LooksLikeService đoán dòng dịch vụ.
- API `Features/PurchaseXmlEndpoints.cs`: `POST /purchase-xml/parse` (tệp → hoá đơn + NCC theo MST + chứng từ trùng + gợi ý mặt hàng: ghi nhớ > mã > tên),
  `POST /purchase-xml/create` (đọc lại XML, khoá theo đơn vị, chặn trùng 409, tạo NCC mã = MST, tạo mặt hàng X0000n, hàng hoá cần kho, chỉnh đơn giá khi
  SL × giá − CK ≠ thành tiền, lưu ghi nhớ, lập MH qua TradeService — 331 hoặc 1111, ghi sổ cần quyền voucher.post, so tổng với hoá đơn).
- Web `purchase/PurchaseXmlScreen.tsx` "Nhập hoá đơn mua từ tệp XML": chọn nhiều tệp, kho nhập, thanh toán, ghi sổ ngay, mỗi hoá đơn một thẻ (cảnh báo,
  lưới dòng hàng + ô chọn mặt hàng / tạo mới hàng hoá – dịch vụ + TK chi phí), lập từng hoá đơn hoặc lập tất cả, mở chứng từ vừa lập.
- Kiểm thử: `dotnet test` 246/246; `npx tsc -b` sạch. t056 trên đơn vị riêng (33 kiểm tra): tệp hỏng 400; đọc HĐ 123 (bỏ khuyến mại, CK 600k chia 500k /
  100k, ghép Máy in theo mã, Phí vận chuyển gợi ý dịch vụ); thiếu kho 400, TK thanh toán sai 400; lập MH: tạo NCC 0109876543 + 3 mặt hàng, tiền hàng
  11,8 tr / thuế 1,164 tr khớp, Có 331 12,964 tr, Nợ 1561 / 6427 / 1331; đọc lại báo trùng, lập lại 409; HĐ 124 ghép cả 4 dòng theo lần trước, tiền mặt
  chưa ghi sổ; HĐ 125 cảnh báo MST người mua khác + thiếu MCCQT. Ảnh `w57-*.png` (2 tệp, lập tất cả). Đã dọn.

## 2026-12-08 — Claude — ERP: đối chiếu ngân hàng theo sao kê (đợt hoàn thiện tự làm)
- Yêu cầu: "làm đầy đủ hoàn thành… tập hợp những gì còn thiếu so với phần mềm kế toán chuyên nghiệp… dễ sử dụng… không hỏi" (commit c67a6d4 loại trừ
  hợp nhất). Danh sách đợt này: đối chiếu ngân hàng, nhập hoá đơn mua XML, nhập chứng từ Excel, lắp ráp / tháo dỡ, kiểm kê quỹ, chứng từ định kỳ, việc cần làm.
- Migration `043_bank_statements.sql`: bank_statements (tài khoản, kỳ, số dư đầu / cuối theo sao kê, tệp) + bank_statement_lines (ngày, diễn giải, tham chiếu,
  đối tác, số tiền ±, số dư, voucher_id, match_kind auto / manual / created). `Excel.ReadCells` thêm scanRows (sao kê có nhiều dòng tiêu đề).
- `Domain/BankRecon` (+ 6 test): AutoMatch (cùng số tiền, cùng chiều, lệch ngày 0 → 5 lần lượt, ưu tiên diễn giải chứa số CT / tên đối tượng / từ chung),
  SuggestAccount (phí 6427, lãi 515 / 635, thuế 3339, còn lại 131 / 331), Reconcile (sổ + chưa ghi sổ − chưa qua NH = sao kê), ParseNumber số tiền dạng chữ.
- API `Features/BankReconEndpoints.cs` `/bank-statements`: tệp mẫu, danh sách, import (nhận nhiều kiểu tiêu đề: Ghi nợ / Ghi có, Rút ra / Gửi vào, Số tiền ±,
  Số dư; bỏ dòng không có ngày; chặn nhập trùng 409; tự khớp), chi tiết (dòng + gợi ý TK / đối tượng, chứng từ trên sổ chưa có trên sao kê, bảng đối
  chiếu), auto-match, match tay (kiểm số tiền, chứng từ chưa khớp chỗ khác), bỏ khớp, create-vouchers (BC tiền vào / BN tiền ra ghi sổ, gắn tài khoản NH,
  cấm TK 112), xoá sao kê (giữ chứng từ). Chứng từ trên sổ = phát sinh TK 112x của tài khoản (TK dùng chung nhiều tài khoản → theo bank_account_id).
- Web `cash/BankReconScreen.tsx` "Đối chiếu ngân hàng (sao kê)" (Tiền › Nghiệp vụ): chọn tài khoản / sao kê, nhập Excel, tệp mẫu, 4 thẻ đối chiếu, lưới sao kê
  (dòng chưa khớp tô đỏ) + lưới chứng từ trên sổ chưa có trên sao kê, khớp 2 dòng đã chọn, bỏ khớp, hộp lập chứng từ (TK + đối tượng gợi ý).
- Kiểm thử: `dotnet test` 242/242; `npx tsc -b` sạch. t055 trên đơn vị riêng (30 kiểm tra): sao kê có 4 dòng tiêu đề + dòng Cộng → nhận 5 giao dịch, tự khớp 2
  (lệch 1 ngày, cùng ngày); gợi ý 6427 / 515 / 131 + Cong ty A; đối chiếu 103 + 2,014 − (−3) = 108,014 lệch 0; nhập lại 409; 2 lỗi 400; lập BN phí / BC lãi /
  BC khách → 5/5 khớp; bỏ khớp, khớp tay sai số tiền 400, đúng → manual; xoá sao kê giữ chứng từ; nhập lại tự khớp 5. Ảnh `w56-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: loại trừ giao dịch nội bộ trên BCTC tổng hợp (cột Hợp nhất)
- Yêu cầu: "commit rồi làm tiếp" (commit 59fc72b hạn mức nhóm). Làm TODO ERP-MENU-GL "bút toán loại trừ hợp nhất".
- `Domain/Consolidation` (+ 6 test): EliminateBalances (B01: dư Nợ của X với Y — 131→[131], 331→[132], 136/138/336/338→[136] — đối ứng dư Có của Y với X —
  331→[311], 131→[312], …→[319]; loại phần khớp, rải theo từng dòng; lệch → ghi chú đối chiếu); EliminateTrades (B02: bán X→Y đối ứng mua Y←X, phần khớp
  loại [01] và chi phí bên mua theo TK ghi Nợ: 15x/62x/154/632→[11], 641→[25], 642/242→[26], 635→[22], 811→[32]; mua ghi vào tài sản không loại, ghi
  chú; lợi nhuận không đổi); Apply (chỉ tiêu chi tiết + delta, chỉ tiêu tổng công thức [mã] ± [mã] tính lại).
- `/reports/financial-combined` thêm eliminate: dòng có elimination / consolidated, eliminations, elimination_notes; B03 cảnh báo chưa loại trừ dòng tiền.
  Mua nội bộ lấy voucher_lines MH / TM (bỏ 133).
- Web BCTC tổng hợp: ô "Loại trừ giao dịch nội bộ" (mặc định bật), cột Loại trừ / Hợp nhất, cảnh báo chênh lệch, bảng bút toán loại trừ, Excel có cột mới.
- Kiểm thử: `dotnet test` 236/236; `npx tsc -b` sạch. t054 với 2 đơn vị riêng (A bán B 100 tr B ghi mua vào 642; A bán thêm B 20 tr B chưa ghi; khách ngoài
  50 tr): B02 [01] 170 − 100 = 70, [26] 100 → 0, [10] tính lại 70, [50] giữ 70, chênh 20 tr; B01 131 và 311 cùng −110, tài sản = nguồn vốn hợp nhất,
  chênh 22 tr; B03 cảnh báo; không chọn loại trừ thì không có cột. Ảnh `w55-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: hạn mức nợ chung cả nhóm khách
- Yêu cầu: "commit rồi làm tiếp" (commit 22be1e6 tiền chậm nộp). Phần TNDN tạm nộp tối thiểu (80% / 75%) để lại vì quy định đã thay đổi, chưa chắc
  mức đang áp dụng. Làm TODO ERP-CREDIT "hạn mức chung cả nhóm (tổng nợ các thành viên)".
- Migration `042_credit_group_limit.sql`: partner_groups.group_limit.
- `Domain/CreditControl` (+ 1 test): CreditState thêm GroupName / GroupLimit / GroupExposure (GroupAfter = tổng nhóm + chứng từ này); vượt nhóm → OverLimit,
  GroupOver, chặn ở chế độ block; thông báo "Vượt hạn mức chung nhóm …" (thứ tự: hạn mức riêng → nhóm → nợ quá hạn).
- `CreditEndpoints.StateAsync`: tổng nhóm = dư 131 mọi thành viên (không tính chứng từ đang lưu) + đơn bán mở của thành viên (trừ đơn đang sửa / phần sắp
  lập HĐ, theo include_orders). `/credit/overview` thêm `groups` (hạn mức nhóm, số khách, tổng nợ, còn được nợ, %, tình trạng). Danh mục nhóm khách
  thêm group_limit (không âm).
- Web: Hạn mức nợ khách hàng có bảng "Nhóm có hạn mức chung"; form nhóm khách có "Hạn mức chung cả nhóm".
- Kiểm thử: `dotnet test` 230/230; `npx tsc -b` sạch. t053 trên đơn vị riêng (30 kiểm tra): nhóm ABC mỗi khách 100 / cả nhóm 150 tr; đơn KH01 66 + KH02 55
  = 121; đơn KH02 33 tr: riêng 88 ≤ 100 nhưng nhóm 154 > 150 → chặn; khách ngoài nhóm không ảnh hưởng; HĐ lập từ đơn không tính trùng (121, còn 29);
  HĐ 33 tr chặn → duyệt vượt ghi nhật ký → nhóm 154 "vượt"; tắt tính đơn mở → 99. Ảnh `w54-credit-group.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: ghi nhận và nộp tiền chậm nộp thuế (811 / 3339)
- Yêu cầu: "commit rồi làm tiếp" (commit 06d975b dự báo lương). Làm TODO ERP-TAX-PAYMENTS "bút toán ghi nhận tiền chậm nộp (811 / 3339)".
- `TaxPaymentEndpoints`: loại nghĩa vụ mới `other` "Phí, lệ phí, tiền chậm nộp" (TK 3339, Immediate: mỗi ngày ghi nhận một khoản, hạn = ngày đó, không
  tính chậm nộp chồng, không báo quá hạn); `POST /tax/late-interest` (kind vat / cit / pit, số tiền, ngày, diễn giải) lập PK Nợ 811 / Có 3339 ghi sổ
  (voucher.post); nộp bằng `POST /tax/payments` kind other (Nợ 3339). Dự báo dòng tiền tự có khoản này (qua StatusAsync); gợi ý TNDN sẵn có nhận
  là chi phí không được trừ.
- Web Nộp thuế & tiền chậm nộp: lọc "Chậm nộp, phí", nút + hộp "Ghi nhận tiền chậm nộp" (số gợi ý = tiền chậm nộp ước tính của loại thuế), dòng 3339
  hiện "Chưa nộp".
- Kiểm thử: `dotnet test` 229/229; `npx tsc -b` sạch. t052 trên đơn vị riêng: ước tính GTGT T01 33.000; 4 lỗi 400; PK 811/3339 33.000 ghi sổ, diễn giải
  mặc định; 3339 chưa nộp, không chậm nộp chồng (cả 30/04), khớp dư Có; dự báo có khoản; gợi ý TNDN chi phí không được trừ 33.000; nộp Nợ 3339 / Có 1111
  → đã nộp, dư 0. Ảnh `w53-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: dự báo dòng tiền tự tính lương, bảo hiểm theo bảng lương
- Yêu cầu: "commit rồi làm tiếp" (commit 47d1ee1 lịch ngân hàng). Làm TODO ERP-CASH-FORECAST "lương tự ước theo bảng lương gần nhất".
- Migration `041_payroll_pay_day.sql`: company_settings.payroll_pay_day (mặc định 10). CompanySettings / Input thêm PayrollPayDay (1–31), Tuỳ chọn đơn vị
  có mục Tiền lương.
- `Domain/CashForecast` (+ 2 test): loại khoản `pay` (CashRow.PayOut); `PayrollMonth`; `SalaryDue` (ngày trả lương tháng M + 1, tháng ngắn lấy cuối
  tháng), `InsuranceDue` (cuối tháng M + 1); `PayrollItems`: phần còn phải trả của bảng lương đã nhận (trừ payroll_payments đã ghi sổ; quá hạn theo
  includeOverdue) + ước tính các tháng sau bảng lương gần nhất tới hết khoảng dự báo (không ước tính nếu bảng lương gần nhất cũ quá 3 tháng). TNCN không
  tính ở đây (đã ở phần thuế 3335).
- `/reports/cash-forecast` thêm includePayroll, pay_out, warnings (chưa có bảng lương; khoản định kỳ chi có chữ "lương" → nhắc tính trùng).
- Web: Dự báo dòng tiền thêm dòng "Trả lương, nộp bảo hiểm", ô chọn "lương", dải cảnh báo.
- Kiểm thử: `dotnet test` 229/229; `npx tsc -b` sạch. t051 trên đơn vị riêng: ngày trả lương mặc định 10, 32 → 400, lưu 15; bảng lương T11 (thực lĩnh
  87,5 tr, BH 32 + KPCĐ 2) đã trả 50 tr → T12 71,5 tr (37,5 ngày 15/12 + 34 ngày 31/12), T01–T03 121,5 tr ước tính; khoản định kỳ "Lương nhân viên" →
  cảnh báo; tắt lương → 0. Ảnh `w52-forecast-payroll.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: lịch trả nợ vay theo ngân hàng (nhập tay / dán từ Excel)
- Yêu cầu: "commit rồi làm tiếp" (commit ea3f922 BCTC tổng hợp). Làm TODO ERP-LOAN-SCHEDULE "lịch trả nợ riêng theo ngân hàng".
- Migration `040_loan_custom_schedule.sql`: cách trả nợ thêm 'custom' (đổi check constraint), bảng loan_schedule_rows (loan × seq: ngày, gốc, lãi, ghi chú).
- `Domain/LoanRules` (+ 2 test): ScheduleRow, FromRows (dư nợ đầu / cuối theo số vay − gốc luỹ kế, xếp theo ngày), ValidateRows (1–600 kỳ, ngày tăng
  dần, không âm, có gốc hoặc lãi, VND không lẻ); Methods thêm custom.
- `LoanScheduleEndpoints`: PlanAsync dùng chung (custom → dòng ngân hàng, khác → công thức) cho lịch, DuesAsync (dự báo dòng tiền);
  `GET /loans/{id}/schedule-rows?formula` (dòng đã lưu + lịch công thức để điền sẵn); `PUT` (cat.edit, thay cả lịch, chuyển custom + term = số kỳ,
  trống = bỏ lịch về none, ghi nhật ký); lịch cảnh báo chưa nhập lịch / tổng gốc ≠ số vay.
- Web: nút "Lịch theo ngân hàng" ở Lịch trả nợ vay → hộp nhập: sửa từng kỳ, Dán từ Excel (Tab / ";", bỏ dòng không có ngày, nhận STT ở cột đầu),
  Điền theo công thức, Thêm kỳ, Bỏ lịch ngân hàng; cách trả "Theo lịch ngân hàng" trong danh mục khế ước.
- Kiểm thử: `dotnet test` 227/227; `npx tsc -b` sạch; hàm đọc dán thử bằng Node. t050 trên đơn vị riêng: gợi ý theo công thức (gốc đều / gốc cuối kỳ);
  3 lỗi lịch 400; lưu 3 kỳ → custom, 3 tháng; lịch đúng số ngân hàng, kỳ 1 quá hạn 30 tr, trả rồi → kỳ tới kỳ 2; dự báo dòng tiền T03 40,8 / T04 30,4 tr;
  tổng gốc 90 tr cảnh báo; bỏ lịch → none; nhật ký; chọn custom ở danh mục khi chưa nhập → nhắc. Ảnh `w51-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: BCTC tổng hợp nhiều đơn vị + giao dịch nội bộ
- Yêu cầu: "commit rồi làm tiếp" (commit 35968a0 mẫu thư). Làm TODO ERP-MENU-GL "BCTC tổng hợp nhiều đơn vị".
- `FinancialEndpoints.BuildFinancial(db, companyId, …)` (bản theo ctx gọi lại bản này). API `Features/FinancialCombinedEndpoints.cs`:
  `GET /reports/financial-combined?code=B01|B02|B03|B03I&from&to&companies=1,2` (tối đa 20; không qua CompanyScope — tự kiểm từng đơn vị như CompanyScope:
  đang dùng + admin hoặc user_companies, sai → 403): chỉ tiêu theo mẫu, cột từng đơn vị, tổng, kỳ trước tổng; cảnh báo từng đơn vị có tiền tố mã;
  giao dịch nội bộ = đối tượng có mã số thuế trùng một đơn vị chọn (khác MST chính mình): B01 số dư 131 / 331 / 136 / 336 / 1388 / 3388 đến ngày;
  B02 / B03 mua bán HD − TL, MH − TM trong kỳ; nhóm thiếu MST → cảnh báo. Không loại trừ tự động.
- Web `period/CombinedFinancialScreen.tsx` (Tổng hợp › Báo cáo tài chính): chọn mẫu, kỳ, đơn vị (nhớ ở localStorage, danh sách từ phiên đăng nhập),
  bảng cột từng đơn vị + tổng + kỳ trước, bảng giao dịch nội bộ, Excel.
- Kiểm thử: `dotnet test` 225/225; `npx tsc -b` sạch. t049 với 2 đơn vị riêng (A MST …01 bán cho B 100 tr + khách ngoài 50 tr; B mua của A 100 tr):
  mẫu / danh sách sai 400, đơn vị lạ 403; B02 [01] 150 + 0, [50] 150 − 100 = 50, tổng = cộng mọi chỉ tiêu; nội bộ A bán B 100 / B mua A 100;
  B01 nội bộ A 131 dư Nợ 110, B 331 dư Có 110, tổng tài sản = nguồn vốn; cảnh báo có tiền tố; B03 chạy; nhóm thiếu MST cảnh báo. Ảnh `w50-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: mẫu thư nhắc nợ tuỳ chỉnh (nhiều mức theo số ngày quá hạn)
- Yêu cầu: "commit rồi làm tiếp" (commit 5daf4f3 hạn mức nợ). Làm TODO ERP-AGING-NEXT "chưa có mẫu thư tuỳ chỉnh".
- Migration `039_mail_templates.sql`: mail_templates (đơn vị × loại debt-reminder × min_days, tiêu đề, nội dung ≤ 20.000 ký tự).
- `Domain/MailTemplates` (+ 5 test): 15 trường (khách, ngày, tổng quá hạn, số khoản, quá hạn lâu nhất, tổng công nợ, đơn vị…; khối: bảng hoá đơn,
  tài khoản nhận tiền, chữ ký); kiểm trường sai tên / trùng mức / khối trong tiêu đề / tối đa 5 mức; chọn mức = min_days lớn nhất ≤ số ngày quá hạn
  lâu nhất; dựng HTML: đoạn theo dòng trống, xuống dòng → br, chữ thoát HTML tối thiểu (giữ chữ có dấu), trường khối đứng riêng bọc div.
- `DebtReminderService.BuildAsync` dựng thư theo mẫu (không có mẫu → mẫu mặc định = nội dung cũ); trả TemplateMinDays. API
  `Features/MailTemplateEndpoints.cs`: GET / PUT (sys.admin, thay cả bộ, trống = về mặc định, ghi nhật ký) / POST preview (mẫu chưa lưu) cho một khách.
- Web `reports/MailTemplateDialog.tsx`: các mức (thêm / xoá), tiêu đề, nội dung, nút chèn trường tại con trỏ, xem thử với khách (iframe sandbox),
  Dùng mẫu mặc định; mở từ Thư nhắc nợ đã gửi và hộp Thư nhắc nợ (hiện mức mẫu đang dùng).
- Kiểm thử: `dotnet test` 225/225; `npx tsc -b` sạch. t048 trên đơn vị riêng (34 kiểm tra): mẫu mặc định giữ nội dung cũ; 5 lỗi mẫu 400; lưu 2 mức
  (0, 60 ngày): KH01 quá hạn 98 ngày → thư cảnh báo có tài khoản nhận tiền; KH02 10 ngày → mức 0, xuống dòng giữ; xem thử mẫu chưa lưu, thẻ HTML gõ tay
  hiện thành chữ; trống → về mặc định; nhật ký. Ảnh `w49-mail-template.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: hạn mức nợ tính đơn bán đang mở + hạn mức theo nhóm khách
- Yêu cầu: "commit rồi làm tiếp" (commit 197a04f dự báo dòng tiền). Làm TODO ERP-CREDIT "chưa cộng đơn bán đang mở khác; chưa có hạn mức theo nhóm".
- Migration `038_credit_groups.sql`: partner_groups.credit_limit (hạn mức mỗi khách trong nhóm chưa đặt riêng), credit_settings.include_orders (mặc định bật).
- `Domain/CreditControl` (+ 3 test): CreditState thêm OpenOrders, LimitGroup, Increase; After = dư nợ + đơn mở khác + chứng từ này; chỉ chặn khi phần
  tăng > 0 (sửa đơn giảm vẫn báo vượt nhưng không chặn); thông báo nêu đơn bán đang mở và "(theo nhóm …)".
- `CreditEndpoints`: `OpenOrdersAsync` (phần chưa lập HĐ của SO mở theo khách, gồm thuế, quy VND); `StateAsync` hạn mức = riêng hoặc theo nhóm,
  cộng đơn mở (trừ đơn đang sửa, trừ phần đơn sắp lập HĐ khi xem trước); `/credit/check` thêm sourceOrderId, trả limit_group / open_orders;
  `/credit/settings` include_orders; `/credit/overview` limit_group, open_orders (phần chưa lập HĐ), exposure, còn được nợ theo tổng. Lưu đơn bán:
  exposure = số mới của đơn, phần tăng = mới − cũ. Danh mục nhóm khách thêm hạn mức (không âm).
- Web: Hạn mức nợ khách hàng thêm cột Theo nhóm / Đơn bán chưa lập HĐ / Tổng nợ tính hạn mức + ô "Cộng phần chưa lập hoá đơn…"; dải hạn mức trên
  chứng từ hiện nhóm + đơn mở (hoá đơn lập từ đơn gửi sourceOrderId); form nhóm khách có Hạn mức nợ mỗi khách.
- Kiểm thử: `dotnet test` 220/220; `npx tsc -b` sạch. t047 trên đơn vị riêng: nhóm DL 100 tr; đơn 66 tr + đơn 44 tr = 110 tr → 409; sửa đơn 1 lên 71,5
  → 409 "đơn mở 33 + chứng từ này 71,5"; HĐ lập từ đơn không tính trùng; xem trước HĐ từ đơn 2; tắt tính đơn mở; KH02 hạn mức riêng 50 tr; duyệt vượt
  ghi nhật ký; tổng hợp KH01 104,5 tr vượt. Bước dọn phải xoá orders trước company. Ảnh `w48-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: dự báo dòng tiền gồm nợ vay, thuế, khoản thu chi định kỳ
- Yêu cầu: "commit rồi làm tiếp" (commit 03bf7f0 khế ước vay). Làm TODO ERP-CASH-FORECAST "chưa gồm khoản chi định kỳ" + nối 2 tính năng vừa làm.
- Migration `037_cash_recurring.sql`: danh mục khoản thu / chi định kỳ (tên, thu/chi, số tiền, tháng / quý / năm, ngày trong tháng, từ – đến ngày,
  TK dự kiến, đang dùng). API `Features/CashRecurringEndpoints.cs` (SimpleCrud `/cash-recurring` + kiểm tra).
- `Domain/CashForecast` (+ 2 test): loại khoản mới loan / tax / rin / rout (CashRow thêm LoanOut, TaxOut, RecIn, RecOut; loại lạ → lỗi), `Occurrences`
  (ngày phát sinh khoản định kỳ, tháng ngắn lấy cuối tháng, trong khoảng từ – đến).
- `LoanScheduleEndpoints.DuesAsync`: kỳ trả nợ còn lại từ ngày xem (gốc còn thiếu kỳ quá hạn; gốc + lãi kỳ tới; khế ước chưa khai lịch → dư nợ vào ngày
  đáo hạn). `GET /reports/cash-forecast` thêm includeLoans / includeTaxes / includeRecurring (mặc định bật): nợ vay, thuế còn nợ theo hạn
  (`TaxPaymentEndpoints.StatusAsync`), khoản định kỳ trong khoảng dự báo; kỳ trả thêm rec_in, loan_out, tax_out, rec_out.
- Web: Dự báo dòng tiền thêm 4 dòng khoản mục + ô chọn Gồm đơn hàng / nợ vay / thuế / thu chi định kỳ + nút Khoản định kỳ; danh mục `cash/recurring`
  "Khoản thu, chi định kỳ".
- Kiểm thử: `dotnet test` 217/217; `npx tsc -b` sạch. t046 trên đơn vị riêng (37 kiểm tra): khai sai 400; xem từ 01/03 theo tháng: tồn quỹ 658.776.986;
  T03 thu HĐ quá hạn 110 tr, K1 kỳ 2 11.012.603, thuế GTGT T02 10 tr, lương 30 tr → 717.764.383; T04 cho thuê quý 5 tr, K1 kỳ 3 + K2 đáo hạn 50 tr; T05,
  T06 khớp; khoản ngừng dùng không vào; tắt từng nguồn; bỏ quá hạn; xem từ 01/05 gốc quá hạn K1 20 tr + K2 50 tr vào kỳ đầu. Ảnh `w47-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: khế ước vay — lịch trả nợ, trích lãi vay cuối tháng, trả nợ vay
- Yêu cầu: "commit rồi làm tiếp" (commit 25464db nộp thuế). Làm TODO ERP-CASH-MENU "khế ước chưa có lịch trả nợ / tính lãi tự động".
- Migration `036_loan_schedule.sql`: loan_contracts thêm repayment_method (none / bullet / equal_principal / annuity), term_months, payment_day,
  accrue_interest (mặc định bật).
- `Domain/LoanRules` (+ 6 test): ngày trả theo ngày trả nợ / ngày vay (tháng ngắn lấy cuối tháng); lịch gốc một lần / gốc đều / trả góp đều (kỳ cuối
  nhận phần lẻ); lãi theo dư nợ gốc từng ngày / 365 (giải ngân tính lãi từ ngày giải ngân, trả gốc không tính lãi ngày trả); gốc quá hạn theo lịch.
- Cuối kỳ: nghiệp vụ mới `loan-interest` "Trích lãi vay" (chứng từ hệ thống LV, ghi sổ cuối tháng): Nợ 635 / Có 335 từng khế ước VND đang bật trích lãi,
  trừ lãi đã ghi 635 trong tháng cho khế ước đó; `GenLine.LoanId` (dòng + sổ cái gắn khế ước), chữ ký so lệch gồm khế ước. Màn Thực hiện cuối kỳ có bước 5.
- API `Features/LoanScheduleEndpoints.cs`: `GET /loans/{id}/schedule?asOf` (lịch + tình trạng từng kỳ so gốc đã trả luỹ kế — gồm phần trả trước ngày dùng
  phần mềm, dư nợ, gốc quá hạn, kỳ tới, lãi đã trích chưa trả 335, lãi tạm tính tháng, cảnh báo quá hạn / đáo hạn lệch lịch); `POST /loans/{id}/repay`
  (BN / PC: Nợ 341 gốc, Nợ 335 phần lãi đã trích, phần còn lại Nợ 635; chặn trả quá dư nợ, khế ước ngoại tệ). Danh mục khế ước thêm 4 trường + kiểm tra.
- Web: màn `cash/loan-schedule` "Lịch trả nợ vay" (`LoanScheduleScreen.tsx`: chọn khế ước, đến ngày, 4 thẻ số, lưới lịch, hộp Trả nợ vay); Báo cáo tiền vay
  có menu dòng "Lịch trả nợ, trả nợ vay"; form khế ước thêm cách trả / số tháng / ngày trả / trích lãi; loại chứng từ LV.
- Kiểm thử: `dotnet test` 215/215; `npx tsc -b` sạch. t045 trên đơn vị riêng: khai sai 400; lãi T1 K1 120 tr × 12% × 17 ngày = 670.685 (K2 tắt trích lãi
  không vào); LV 31/01 gắn khế ước cả 635 và 335, không xoá tay được; trả kỳ 1 gốc 10 tr + lãi 1.223.014 = 670.685 (335) + 552.329 (635); lãi T2
  1.058.630 − 552.329 = 506.301; huỷ / chạy lại cùng số; lịch 12 kỳ, kỳ 2 quá hạn, dư nợ 110 tr, lãi tạm tính 1–20/3 723.288; K2 gốc cuối kỳ; báo cáo tiền
  vay khớp. Ảnh `C:/temp/uicheck/erp/w46-*.png`. Đã dọn, số liệu gốc nguyên.

## 2026-12-08 — Claude — ERP: nộp thuế & tiền chậm nộp (GTGT, TNDN, TNCN)
- Yêu cầu: "commit rồi làm tiếp" (commit 19307d2 phụ lục giảm thuế GTGT). Làm khâu cuối của Thuế: theo dõi nộp + lập chứng từ nộp.
- `Domain/TaxDebtRules` (+ 5 test): đối trừ tiền nộp vào nghĩa vụ theo hạn nộp sớm trước; số ngày chậm = từ ngày tiếp theo hạn đến ngày liền kề trước ngày
  nộp; tiền chậm nộp 0,03%/ngày (ước tính) cho phần đã nộp chậm + phần còn nợ tạm tính đến hết ngày xem; kỳ âm = khoản được trừ cuối kỳ; tiền được hoàn
  trừ vào lần nộp trước; tiền thừa = nộp thừa.
- API `Features/TaxPaymentEndpoints.cs`: `GET /tax/payment-status?asOf` — nghĩa vụ = phát sinh Có 333x trừ phát sinh Nợ không đối ứng tiền (Có 3331 đối
  ứng tiền như bán lẻ vẫn là nghĩa vụ), tiền nộp = Nợ 333x / Có 11x; số dư đầu kỳ hạn theo kỳ liền trước ngày bắt đầu; GTGT / TNCN theo kỳ kê khai (Tuỳ chọn
  đơn vị), TNDN theo quý hạn ngày 30; hạn lùi qua thứ Bảy / Chủ nhật / ngày lễ (`TaxExtraEndpoints.NextWorkingDay` chuyển internal). Trả rows, summary
  (khớp số dư sổ cái), totals, cảnh báo quá hạn + kỳ GTGT có đầu ra, đầu vào mà chưa có bút toán KT. `POST /tax/payments` lập BN / PC Nợ 33311 / 3334 / 3335.
- Web `screens/tax/TaxPaymentScreen.tsx` "Nộp thuế & tiền chậm nộp" (Thuế › Báo cáo): ngày xem, lọc loại thuế / chỉ kỳ còn nợ, 4 thẻ số, bảng tổng theo
  loại thuế, lưới từng kỳ (quá hạn tô đỏ), hộp Nộp thuế (TK tiền, ngân hàng, ngày, diễn giải).
- Kiểm thử: `dotnet test` 209/209; `npx tsc -b` sạch. t044 trên đơn vị riêng (43 kiểm tra): số dư đầu 6 tr hạn 20/01 nộp 19/01 đúng hạn; tháng 01 10 tr nộp
  8 tr ngày 25/02 chậm 4 ngày (9.600), còn 2 tr quá hạn 39 ngày (23.400); tháng 02 5 − KT 4 = 1 tr; tháng 03 thuế bán lẻ thu tiền mặt là nghĩa vụ; TNCN
  thừa 0,5 tr; TNDN quý 1 hạn 30/04; tổng khớp dư Có 333x; cảnh báo 2 kỳ quá hạn + tháng 01 chưa KT; kê khai quý: hạn 30/04, số dư đầu hạn 31/01 (thứ Bảy)
  → 02/02; dữ liệu sai 400; diễn giải mặc định. Ảnh `C:/temp/uicheck/erp/w45-*.png`. Đã dọn, số liệu gốc nguyên.

## 2026-12-08 — Claude — ERP: phụ lục giảm thuế GTGT (10% áp dụng 8%)
- Yêu cầu: "commit rồi làm tiếp" (commit f6822d4 bộ hồ sơ TNDN). Chọn việc còn thiếu không cần bên ngoài: phụ lục giảm thuế GTGT gửi kèm 01/GTGT.
- `Domain/VatReductionRules` (+ 4 test): phụ lục gộp theo mặt hàng các dòng bán 8% (HD cộng, TL trừ; dòng thuế 3331 ghi tay theo nội dung), thuế được giảm
  = giá trị × 2% làm tròn; mặt hàng vừa 8% vừa 10% trong kỳ; thuế 8% đã ghi lệch giá trị × 8% (bỏ dòng chưa có giá trị chưa thuế); `PolicyEnd` 31/12/2026.
- API `Features/TaxVatReductionEndpoints.cs`: `GET /tax/vat-reduction?from&to` (tối đa 1 năm) — rows theo mặt hàng (STT, mã, tên, ĐVT, giá trị, 10% → 8%,
  thuế được giảm, thuế 8% đã ghi, số CT), invoices theo chứng từ (từ `VatRows`), mixed, tổng, cảnh báo (lẫn thuế suất, lệch 8%, sau ngày hết chính sách,
  dòng ghi tay thiếu giá trị).
- Web `screens/tax/VatReductionScreen.tsx` (nhóm Thuế GTGT): Theo mặt hàng / Theo chứng từ, cảnh báo, nút sang Tờ khai 01/GTGT; màn 01/GTGT có nút
  "Phụ lục giảm thuế" — hai màn chuyển nhau giữ nguyên kỳ (takeDrill).
- Kiểm thử: `dotnet test` 204/204; `npx tsc -b` sạch. t043 trên đơn vị riêng: A 100 + 40 − trả lại 10 = 130 → giảm 2,6 tr; C 20 (8%) + 30 (10%) → cảnh báo;
  B viễn thông 10% không vào; dòng ghi tay 5 tr thuế 500 k → lệch 8%; dòng thiếu giá trị → cảnh báo riêng (không báo trùng); tổng 155 tr / 3,1 tr; theo
  chứng từ 5 dòng; tháng 01/2027 → cảnh báo hết chính sách; tháng trống; khoảng sai / quá 1 năm 400; 01/GTGT [32] 235 tr khớp. Ảnh `C:/temp/uicheck/erp/w44-*.png`.
  Đã dọn, số liệu gốc nguyên.

## 2026-12-08 — Claude — ERP: phụ lục 03-1A + xuất bộ hồ sơ quyết toán TNDN
- Yêu cầu: "commit rồi làm tiếp" (commit 5448a2b 03/TNDN). Việc mở còn lại đều cần bên ngoài → làm nốt bộ hồ sơ quyết toán TNDN.
- `TaxCitAnnualEndpoints.Appendix1AAsync`: phụ lục 03-1A [01] → [19] từ B02 cả năm (bỏ KC); giảm trừ tách TK 5211 / 5213 / 5212 (521 không chi tiết
  vào [04]); Nợ 511 / Có 333 (TTĐB, XK, GTGT trực tiếp) cộng lại vào [01] và đưa vào [07]; [02] xuất khẩu = HĐ bán thuế suất 0% (VatRows);
  [14] = 635 đối ứng 335 / 341. Cảnh báo khi A1 ≠ [19]. `GET /tax/cit-annual` trả thêm `appendix_1a`.
- `GET /tax/cit-annual/export?year&format=xlsx|pdf` + `Features/CitAnnualPrint.cs`: Excel 3 trang tính (03-TNDN, 03-1A, 03-2A) và PDF (đầu trang đơn vị
  + MST + mẫu số, kỳ tính thuế, dòng "bản nháp", bảng chỉ tiêu, khối ký người nộp thuế; đánh số trang riêng từng mẫu; dấu chìm BẢN NHÁP).
- Web `CitAnnualScreen`: nút chọn Tờ khai 03/TNDN / PL 03-1A / PL 03-2A; Excel / PDF tải cả bộ hồ sơ từ máy chủ.
- Kiểm thử: `dotnet test` 200/200; `npx tsc -b` sạch. t042 trên đơn vị riêng: HĐ 10% 100 tr + HĐ 0% 50 tr, CK 5 / giảm giá 2 / trả lại 3, TTĐB 4,
  giá vốn 60, bán hàng 8, QLDN 12, 515 1, 635 7 (lãi vay 6), 711 3, 811 2 → [01] 150, [02] 50, [03] 14, [09] 80, [15] 50, [19] 51 = A1; lỗ 10 → thuế 8,2 tr;
  Excel 3 trang tính đủ số, PDF 4 trang (tờ khai 2 + 1 + 1) đúng chân trang; định dạng lạ 400. Chạy lại t041: 51/51. Ảnh / tệp `C:/temp/uicheck/erp/w43-*`.
  Đã dọn, số liệu gốc nguyên.

## 2026-12-08 — Claude — ERP: quyết toán thuế TNDN (tờ khai 03/TNDN) + chuyển lỗ chính xác
- Yêu cầu: "commit rồi làm tiếp tờ khai 03/TNDN" (commit ca895c6 điều chỉnh TNDN).
- `Domain/CitRules` (+ 3 test): `AllocateLosses` phân bổ số lỗ đã khai chuyển (cit_adjustments loại loss theo năm) vào từng năm lỗ — năm cũ trước, chỉ năm lỗ
  trong 5 năm liền trước năm sử dụng; `LossAvailable`, `LossSchedule` (phụ lục 03-2A: lỗ phát sinh, đã chuyển các kỳ trước, chuyển kỳ này, còn chuyển,
  hạn cuối). `TaxCitEndpoints`: lỗ còn được chuyển tính chính xác theo từng năm (thay ước tính), `GET /tax/cit-losses` trả thêm `available` + `schedule`.
- API `Features/TaxCitAnnualEndpoints.cs`: `GET /tax/cit-annual?year` — chỉ tiêu A1 → I theo bố cục 03/TNDN (A1 = LN kế toán năm, B2/B4/B7/B11 từ điều chỉnh,
  C2 miễn thuế, C3a lỗ chuyển, C4 → C10 theo thuế suất 20% / khác, E = Nợ 3334 / Có 11x từ 31/01 năm đó đến 30/01 năm sau, G = D − E, H = 20% D, I = G − H),
  phụ lục 03-2A, cảnh báo (năm lỗ, tạm nộp < 80%, 8211 đã ghi ≠ số quyết toán, khai chuyển lỗ nhiều hơn số trừ được); `POST /tax/cit-annual/record-loss`
  ghi lỗ năm quyết toán vào cit_losses (thay số cũ). Chỉ tiêu chưa theo dõi (BĐS, ưu đãi, miễn giảm, nước ngoài) = 0. KHÔNG xuất XML (chưa có lược đồ chính thức).
- Web `screens/tax/CitAnnualScreen.tsx` — màn "Quyết toán thuế TNDN (03/TNDN)" (nhóm Thuế TNDN): chọn năm, 4 thẻ D / E / G / I, cảnh báo, bảng chỉ tiêu
  (mã, chỉ tiêu thụt cấp, số tiền, cách tính), phụ lục 03-2A, xuất Excel / PDF tờ khai, Ghi nhận lỗ năm nay, mở màn điều chỉnh. Ghi chú màn TNDN tạm tính sửa theo.
- Kiểm thử: `dotnet test` 200/200; `npx tsc -b` sạch. t041 trên đơn vị riêng: 2025 lỗ (−30 + 5 = −25, tạm nộp 20/01/2026 tính vào 2025 → nộp thừa 3 tr),
  khai chuyển lỗ trong năm lỗ → C3a 0 + cảnh báo, ghi lỗ 2 lần không nhân đôi; lỗ còn chuyển 2026 = 95 tr (2020 hết hạn); 2026: 200 + 10 − 4 = 206, − 6 − 50
  = 150 × 20% = 30 tr, E = 22 tr (30/01/2027 tính, 31/01/2027 không), G 8, H 6, I 2; 03-2A 2022 hết / 2024 còn 20 / 2025 còn 25; lập 8211 quý 4 → hết cảnh
  báo lệch; lỗ còn chuyển 2027 = 45 tr; xuất Excel / PDF. Ảnh `C:/temp/uicheck/erp/w42-*.png`. Đã dọn, số liệu gốc nguyên.

## 2026-12-08 — Claude — ERP: điều chỉnh thu nhập chịu thuế TNDN
- Yêu cầu: "commit rồi làm tiếp điều chỉnh TNDN" (commit 83ff1f6 Hệ thống).
- Migration `035_cit_adjustments.sql`: `cit_adjustments` (năm, quý, loại nondeductible / add_revenue / add_other / nontaxable / less_other / exempt / loss,
  nội dung, số tiền, TK, nguồn gợi ý — unique theo đơn vị), `cit_losses` (lỗ năm trước theo quyết toán, unique năm).
- `Domain/CitRules.Compute` (+ 6 test): thu nhập chịu thuế = LN kế toán + tăng − giảm; miễn thuế và lỗ chỉ trừ vào phần còn dương; lỗ ≤ số khai và ≤ lỗ còn
  được chuyển; thuế làm tròn. `TaxExtraEndpoints.CitAsync` dùng điều chỉnh luỹ kế quý 1 → quý chọn; trả thêm adjust_add / less / taxable / exempt /
  loss_used / loss_available / taxable_income. Tách `TaxExtraEndpoints.NoncashAsync` dùng chung.
- API `Features/TaxCitEndpoints.cs`: `/tax/cit-adjustments` CRUD (lỗ chuyển vượt số còn được chuyển → 400; nhận lại gợi ý → 409), `GET /tax/cit-adjustments/suggest`
  (khoản phạt / chậm nộp ở 635 / 641 / 642 / 811, hoá đơn mua từ ngưỡng trả tiền mặt → chi phí tương ứng, cổ tức / lợi nhuận được chia ở 515 → miễn thuế;
  bỏ gợi ý đã nhận), `GET/PUT /tax/cit-losses` (lỗ còn được chuyển = lỗ 5 năm liền trước − số đã chuyển các năm sau đó, ước tính).
- Web: màn Thuế TNDN tạm tính có bảng tính theo bố cục quyết toán, danh sách điều chỉnh (thêm / sửa / xoá), hộp Gợi ý từ sổ sách (Nhận), hộp Lỗ được chuyển.
- Kiểm thử: `dotnet test` 197/197; `npx tsc -b` sạch. t040 trên đơn vị riêng (44 kiểm tra): 3 gợi ý (phạt 10 tr, HĐ mua trả tiền mặt 10 tr, cổ tức 5 tr miễn thuế),
  nhận rồi không hiện lại, nhận trùng 409, dữ liệu sai 400; lỗ 2024 30 tr còn chuyển (2019 quá 5 năm), chuyển 50 tr bị chặn; Q1: 75 + 10 − 2 = 83, − 5 − 30
  = 48 × 20% = 9,6 tr, bút toán 9,6 tr; xoá điều chỉnh giảm → 10 tr. Chạy lại t034: 38/38. Ảnh `C:/temp/uicheck/erp/w41-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Hệ thống
- Yêu cầu: "commit rồi làm tiếp Hệ thống" (commit dd46ae6 Trợ lý AI).
- Migration `034_company_settings.sql`: `company_settings` (một dòng / đơn vị: kỳ kê khai GTGT M/Q, thuế suất TNDN, ngưỡng HĐ mua không dùng tiền mặt,
  ngưỡng chi tiền mặt lớn, số ngày nháp tồn, ngày lễ date[]); chưa có dòng = mặc định.
- API `Features/SystemExtraEndpoints.cs`: `GET/PUT /system/settings` (PUT sys.admin, ghi nhật ký), `GET /system/audit` (thao tác của đơn vị + đăng nhập;
  lọc ngày / người / thao tác / đối tượng / từ khoá; 2.000 dòng mới nhất + tổng theo người dùng), `GET /system/backup` (Excel: thông tin + 10 trang
  danh mục, số dư, chứng từ, bút toán, dòng hàng; ghi nhật ký "export").
- Đăng nhập ghi `audit_log` (entity auth, company null): login / login_failed / login_blocked kèm tên + IP.
- Dùng tuỳ chọn: lịch nộp thuế (kỳ mặc định + lùi ngày lễ), TNDN (thuế suất khi không nhập), HĐ mua không dùng tiền mặt (ngưỡng), soát xét (ngưỡng chi
  tiền mặt, số ngày nháp; tên quy tắc bỏ số cố định), công cụ trợ lý tax_deadlines. Đóng TODO ERP-TAX-SETTINGS (phần kỳ kê khai + ngày lễ).
- Web `screens/system/SystemExtraScreens.tsx`: Tuỳ chọn đơn vị, Nhật ký hệ thống, Sao lưu dữ liệu đơn vị; màn Thuế lấy mặc định từ tuỳ chọn. Icon menu.
- Kiểm thử: `dotnet test` 191/191; `npx tsc -b` sạch. t039 trên đơn vị riêng (45 kiểm tra): mặc định, giá trị sai bị chặn, lưu quý + 3 ngày lễ (bỏ trùng);
  hạn GTGT quý 1 30/4 → 04/05, TNDN quý 4 → 02/02/2027; TNDN 15%, ngưỡng 10 tr theo tuỳ chọn, nhập tay vẫn được; chi tiền mặt 6 tr ≥ 5 tr, nháp 15 ngày
  > 10 ngày; đăng nhập sai / đúng vào nhật ký; sao lưu đủ 11 trang, số chứng từ khớp. Chạy lại t038: 52/52. Ảnh `C:/temp/uicheck/erp/w40-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Trợ lý AI
- Yêu cầu: "commit rồi làm tiếp Trợ lý AI" (commit 2c46bd9 CRM). Không cần migration. Đọc hướng dẫn claude-api (C#) trước khi sửa mã gọi Claude.
- `Features/AnomalyEndpoints.cs`: `GET /reports/voucher-anomalies?from&to` — quy tắc (không AI): trùng hoá đơn mua cùng NCC (không phân biệt hoa thường /
  khoảng trắng), trùng ký hiệu + số hoá đơn bán, quỹ 111x âm cuối ngày, bán dưới giá vốn, hoá đơn mua có thuế thiếu số HĐ / MST, nháp > 30 ngày,
  phiếu chi tiền mặt ≥ 20 tr; mức cao / trung bình / thấp.
- `AssistantTools` thành partial: `Core` (9 công cụ cũ) + `AssistantTools.Extra.cs` 8 công cụ mới — debt_aging, cash_position, payroll_summary,
  project_status, customer_segments, inventory_alerts, tax_deadlines, voucher_anomalies (đều chỉ đọc, chạy trong giao dịch read only như cũ).
  Tách hàm dùng chung `TaxExtraEndpoints.Calendar`, `CrmExtraEndpoints.SegmentsAsync` (+ record `CustomerSegment`).
- `AssistantService`: gom lời gọi + chuỗi bắt lỗi SDK vào `CallAsync` (chat dùng lại); `InsightsAsync` — một lượt gọi Claude Opus 5.5 (effort theo cấu hình,
  fallbacks "default") viết nhận xét tài chính từ số liệu gom sẵn; xử lý refusal / max_tokens. Endpoint `GET /assistant/insights/data` (B02 kỳ này + cùng
  kỳ, B01 chỉ tiêu chính, tiền, tuổi nợ 131 / 331, 5 khách lớn, bất thường, cảnh báo; kỳ ≤ 1 năm), `POST /assistant/insights`,
  `POST /assistant/tools/{name}` (chỉ sys.admin — chạy thử công cụ, không gọi AI).
- Web `screens/assistant/AiExtraScreens.tsx`: Soát xét chứng từ bất thường (lọc theo dấu hiệu, mở chứng từ), Nhận xét tình hình tài chính (xem số liệu
  gửi AI, chép nhận xét, báo khi máy chủ chưa có khoá). Icon menu.
- Kiểm thử: `dotnet test` 191/191 (+ test đủ 17 công cụ); `npx tsc -b` sạch. t038 trên đơn vị riêng (52 kiểm tra): đủ 7 loại dấu hiệu, quỹ âm 15 tr từ 15/11,
  bán dưới giá vốn bình quân lỗ 152.427, trùng HĐ mua đúng 2 chứng từ; 9 công cụ chạy trực tiếp (tham số sai báo lỗi); số liệu gửi AI đúng; máy dev
  chưa có khoá → POST insights 503 (không gọi Claude, không tốn phí). Ảnh `C:/temp/uicheck/erp/w39-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ CRM
- Yêu cầu: "commit rồi làm tiếp CRM" (commit 28d0167 Dự án). Không cần migration.
- API `Features/CrmExtraEndpoints.cs`:
  - `GET /crm/customer-segments?date&months`: mỗi khách (đang dùng) — lần mua đầu / gần nhất (HD đã ghi sổ), số lần mua và doanh số thuần (HD − TL)
    trong kỳ, kỳ trước, tăng giảm, bình quân / lần, đang nợ 131, chăm sóc gần nhất, cơ hội đang mở; hạng: chưa mua / đã rời bỏ (> 180 ngày) / có
    nguy cơ (91–180) / mới (lần đầu ≤ 90 ngày) / VIP (20% doanh số cao nhất) / thường xuyên (≥ 4 lần) / bình thường.
  - `POST /crm/activities/bulk`: tạo hoạt động cho nhiều khách (≤ 500, giao người đang làm).
  - `GET /crm/performance?from&to`: theo người phụ trách (cơ hội mới, thắng, thua, tỷ lệ, giá trị thắng, ngày chốt bình quân, đang theo, giá trị kỳ vọng,
    hoạt động đã làm / quá hạn), theo nguồn khách, lý do không thành công.
- `CrmEndpoints` link-order nhận báo giá (QT → cơ hội sang "Gửi báo giá" 50%, không lùi giai đoạn, cơ hội đã đóng không gắn được) hoặc đơn (SO → thắng);
  chi tiết cơ hội trả `order_kind`. `TradeEndpoints.SaveOrderInTx`: lập đơn từ báo giá thì cơ hội đang gắn báo giá chuyển sang đơn và thắng.
- Web: `screens/crm/CrmExtraScreens.tsx` (Phân hạng khách hàng — lọc theo hạng, chọn khách, tạo lịch chăm sóc hàng loạt; Hiệu quả bán hàng); màn cơ hội
  thêm nút Lập báo giá, hiện báo giá đã gắn. Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t037 trên đơn vị riêng (47 kiểm tra): 6 khách đủ 6 hạng, KH01 doanh số 40 tr / nợ 44 tr; kỳ 6 tháng
  KH02 thành bình thường; tạo lịch hàng loạt (rỗng / loại sai bị chặn); gắn báo giá → Gửi báo giá 50%, cơ hội đã thua không gắn được, báo giá chốt
  đơn → thắng; hiệu quả: 3 cơ hội, thắng 2 (18 tr), thua 1, nguồn Website / Hội chợ, lý do Giá cao. Ảnh `C:/temp/uicheck/erp/w38-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Dự án
- Yêu cầu: "commit rồi làm tiếp Dự án" (commit 3041948 Tiền lương).
- Migration `033_job_estimates.sql`: `job_estimates` (dự án, TK chi phí, số dự toán cả đời dự án, ghi chú; unique dự án × TK).
- API `Features/ProjectExtraEndpoints.cs`:
  - `GET/PUT /projects/{id}/estimates`: dự toán theo TK 154 / 62x / 63x / 64x / 811 (có trong hệ thống TK, không trùng, không vừa TK cha vừa TK con);
    thực hiện luỹ kế theo tiền tố, bỏ KC, GT và phần chuyển dở dang 154 → 632; danh sách chi phí phát sinh ở TK chưa có dự toán.
  - `GET /reports/project-progress?asOf&status`: luỹ kế đến ngày — giá trị HĐ, doanh thu, % xuất HĐ, dự toán, chi phí theo dự toán, % dự toán, dở dang,
    giá vốn / chi phí, lãi luỹ kế, lãi dự kiến (HĐ − dự toán), số ngày còn lại; cảnh báo vượt dự toán, doanh thu vượt HĐ, quá hạn, chi phí đi trước doanh thu ≥ 20 điểm.
  - `GET/POST /projects/{id}/cost-transfer`: kết chuyển 154 → 632 theo dự án — "revenue" = dự toán × doanh thu / giá trị HĐ − giá vốn đã kết chuyển,
    "all" = toàn bộ dở dang 154; không vượt số dư 154; PK Nợ 632 / Có 154 gắn vụ việc.
- Web `screens/project/ProjectExtraScreens.tsx`: Tình hình thực hiện dự án (nút Dự toán chi phí, Kết chuyển giá vốn), Dự toán chi phí dự án. `Job` catalog
  thêm contract_value / end_date / status. Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t036 trên đơn vị riêng: CT01 HĐ 100 tr, chi phí 621 30 / 622 20 / 6277 10 tr, nghiệm thu 40 tr,
  tính giá thành theo vụ việc giữ dở dang 60 tr; dự toán sai TK / chồng cấp / TK lạ / trùng bị chặn; thực hiện 85,7% / 80% / 100%; tiến độ 40% HĐ,
  85,7% dự toán, lãi dự kiến 30 tr, cảnh báo quá hạn 161 ngày + chi phí đi trước; kết chuyển theo doanh thu 28 tr, vượt dở dang bị chặn, phần còn lại
  32 tr, hết dở dang bị chặn; chi phí ngoài dự toán chỉ hiện 6427 (sửa lỗi lọc nhầm 632 kết chuyển). Ảnh `C:/temp/uicheck/erp/w37-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Tiền lương
- Yêu cầu: "commit rồi làm tiếp Tiền lương" (commit 9753856 Tài sản, 42a1c73 Thuế — tách hai lần commit).
- Migration `032_payroll_payments.sql`: `payroll_payments` (năm, tháng kỳ lương, khoản salary / si / hi / ui / union / pit, voucher_id on delete cascade,
  số tiền) — gắn theo kỳ nên nhận lại bảng lương không mất liên kết.
- API `Features/PayrollPaymentEndpoints.cs`:
  - `GET /payroll/payments/status?year`: từng kỳ lương đã hạch toán — phải trả (thực lĩnh; BHXH / BHYT / BHTN = NLĐ + DN; KPCĐ = DN; TNCN), đã trả
    (chỉ chứng từ đã ghi sổ), còn lại; số dư sổ cái cuối năm 3341, 3383, 3384, 3386, 3382, 3335 để đối chiếu.
  - `POST /payroll/payments`: một BN (112x, cần TK ngân hàng) / PC (111x) đã ghi sổ, mỗi khoản một dòng Nợ TK phải trả / Có TK tiền; không vượt số còn
    lại ("đã trả / nộp đủ"), không trùng khoản; khoá theo công ty.
  - `GET /payroll/payments?year`; `GET /reports/payroll-summary?year` (bộ phận × tháng: số người, tổng thu nhập, BH NLĐ, TNCN, BH DN, KPCĐ, tổng
    chi phí, thực lĩnh).
- Web `screens/payroll/PayrollPaymentScreens.tsx`: Trả lương, nộp bảo hiểm, thuế TNCN (bảng kỳ lương + hộp trả lương / nộp các khoản điền sẵn số còn
  lại + danh sách chứng từ + cảnh báo lệch sổ cái), Tổng hợp tiền lương theo bộ phận (chọn chỉ tiêu, mỗi tháng một cột). Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t035 trên đơn vị riêng: phải trả T11 lương 121,8 tr / BHXH 35,7 / BHYT 6,3 / BHTN 2,8 / KPCĐ 2,8 /
  TNCN 3,5; kỳ chưa hạch toán / khoản sai / trùng khoản / thiếu TK ngân hàng / trả vượt bị chặn; trả 100 tr BN + 21,8 tr PC; nộp 5 khoản một BN;
  T11 hết nợ, T12 còn 50 tr = số dư 3341; bỏ ghi sổ → coi như chưa trả, xoá phiếu → dòng theo dõi tự xoá; tổng hợp Xưởng T11 123,5 tr. Ảnh
  `C:/temp/uicheck/erp/w36-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Thuế
- Yêu cầu: "tiếp nhé" sau phân hệ Tài sản (Tài sản chưa commit — người dùng chưa yêu cầu).
- Không cần migration. `FinancialEndpoints.VatRows` / `VatRow` chuyển internal để dùng chung.
- API `Features/TaxExtraEndpoints.cs`:
  - `GET /tax/vat-reconcile`: thuế GTGT trên sổ cái (Có − Nợ 3331, Nợ − Có 133; bỏ KT, KC) so với bảng kê theo tháng và từng chứng từ lệch, kèm nguyên nhân.
  - `GET/POST /tax/cit?year&quarter&rate`: lợi nhuận trước thuế B02 (chỉ tiêu 50) từng quý, luỹ kế × thuế suất (mặc định 20%, lỗ = 0) − đã ghi nhận
    Nợ 8211 (không tính kết chuyển) → PK Nợ 8211 / Có 3334 (hoặc điều chỉnh giảm) ngày cuối quý.
  - `GET /tax/noncash-payments?from&to&threshold`: hoá đơn MH có thuế, tổng ≥ ngưỡng (mặc định 5 tr): đã trả chuyển khoản (BN / Có 112), tiền mặt
    (PC / Có 111), bù trừ, chưa trả theo đối trừ đích danh; thuế có thể không được khấu trừ = thuế × phần trả tiền mặt.
  - `GET /tax/calendar?year&period=M|Q`: hạn GTGT / TNCN (20 tháng sau hoặc cuối tháng đầu quý sau), tạm nộp TNDN (30 tháng đầu quý sau), quyết toán
    năm + BCTC (31/3), lệ phí môn bài (30/1); thứ Bảy / Chủ nhật lùi sang thứ Hai.
- Web `screens/tax/TaxExtraScreens.tsx`: Đối chiếu thuế GTGT sổ cái – bảng kê, Hoá đơn mua phải thanh toán không dùng tiền mặt, Thuế TNDN tạm tính quý
  (lập bút toán), Lịch nộp thuế (nhớ kỳ kê khai tháng / quý). Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t034 trên đơn vị riêng: HĐ 11 tr trả 6 tr CK + 5 tr TM → rủi ro 454.545, HĐ 6,6 tr Có 1111 → 600
  nghìn, HĐ 3,3 tr dưới ngưỡng; đối chiếu chỉ lệch PK Nợ 6422 / Có 1331, tháng 1 khớp 1,9 tr; TNDN Q1 lợi nhuận 8.114.286 → 1.622.857, lập PK
  8211 / 3334 31/03, lặp lại bị chặn, Q2 thuế suất 15% ra điều chỉnh giảm; lịch 18 / 10 hạn, Q4 TNDN 30/01/2027 (thứ Bảy) → 01/02. Ảnh
  `C:/temp/uicheck/erp/w35-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Tài sản
- Yêu cầu: "commit rồi làm tiếp Tài sản" (commit 37a5950).
- Migration `031_asset_counts.sql`: `asset_counts` (số KT…, ngày, loại fixed/tool, bộ phận, diễn giải, thành phần, draft/done) + `asset_count_lines`
  (tình trạng ok / damaged / unused / missing, vị trí, ghi chú).
- API `Features/AssetExtraEndpoints.cs`:
  - `GET /reports/asset-movement?kind&from&to`: từng tài sản nguyên giá / hao mòn đầu kỳ (cuối ngày trước kỳ), tăng (bắt đầu trong kỳ, kể cả luỹ kế
    ban đầu), đánh giá lại (phần chênh còn lại), giảm (ghi giảm trong kỳ, giá trị ngay trước ghi giảm), khấu hao trong kỳ, cuối kỳ, còn lại, cờ hết
    khấu hao vẫn dùng.
  - `GET /reports/depreciation-by-department`: từng dòng khấu hao / phân bổ đã trích, bộ phận / TK chi phí / vụ việc của tháng đó theo điều chuyển
    (tháng ≥ điều chuyển dùng nơi mới, trước đó dùng nơi cũ).
  - `/asset-counts` CRUD + `/finish`: lập biên bản = tài sản đang theo dõi tại ngày (đã bắt đầu, chưa ghi giảm), lọc bộ phận (không phân biệt hoa
    thường); ghi tình trạng; chốt khi kiểm đủ; đã chốt không sửa / xoá.
- Web `screens/assets/AssetExtraScreens.tsx`: Tình hình tăng giảm tài sản (TSCĐ / CCDC, gộp theo nhóm), Khấu hao theo bộ phận (theo bộ phận / TK chi phí
  / vụ việc / tài sản, mỗi tháng một cột), Kiểm kê tài sản (danh sách, lập mới, ghi tình trạng, "chưa kiểm = đang dùng tốt", lọc, chốt). Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t033 trên đơn vị riêng: TS1 12 tr / 12 tháng, TS2 6 tr / 6 tháng từ 01/03, điều chuyển TS1 sang Kho
  / 6422 từ 01/03, ghi giảm TS2 25/04 (tháng ghi giảm không trích) → tăng giảm T3–T4 đúng (TS1 đầu 12 tr / 2 tr, cuối còn 8 tr; TS2 tăng 6 tr, KH 1 tr,
  giảm 6 tr / 1 tr); khấu hao theo bộ phận tách Xưởng / Kho; kiểm kê lọc bộ phận, sau ghi giảm chỉ còn TS1, chưa kiểm / tình trạng sai / tài sản
  ngoài biên bản bị chặn, chốt khoá. Ảnh `C:/temp/uicheck/erp/w34-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Giá thành
- Yêu cầu: "commit rồi làm tiếp Giá thành" (commit cb7d6c1).
- Migration `030_item_boms.sql`: `item_boms` (thành phẩm, NVL, định mức / 1 SP, hao hụt %, ghi chú; unique thành phẩm × NVL; NVL ≠ thành phẩm).
- API `Features/CostingExtraEndpoints.cs`:
  - `GET /boms`, `PUT /boms/{productId}` (thay toàn bộ dòng; không dịch vụ, không trùng, định mức > 0, hao hụt 0–<100%).
  - `POST /boms/explode`: NVL cần = SL thành phẩm × định mức × (1 + hao hụt), so tồn tại kho đến ngày → còn thiếu; thành phẩm chưa có định mức báo lỗi.
  - `GET /reports/material-usage`: thực tế = XK Nợ 621 đã ghi sổ trong kỳ (SL, giá vốn); định mức = NK Có 154 trong kỳ × BOM; chênh lệch SL / %, giá trị
    (định mức tính theo giá bình quân thực tế, chưa xuất thì giá mua danh mục); NVL xuất ngoài định mức vẫn hiện.
  - `GET /reports/cost-history?year`: từ `period_jobs.detail` các tháng đã tính giá thành — dở dang đầu / cuối, chi phí 621 / 622 / 623 / 627 (dòng Có
    của chứng từ GT), tổng giá thành; giá thành từng sản phẩm từng tháng.
- Web `screens/costing/CostingExtraScreens.tsx`: Định mức NVL (danh sách thành phẩm + bảng NVL), Tính NVL cần xuất theo định mức (kế hoạch nhiều thành
  phẩm, kho, vụ việc → mở phiếu xuất kho Nợ 621 điền sẵn), So sánh NVL thực tế với định mức, Giá thành sản phẩm qua các kỳ (bảng tháng + giá đơn vị
  từng tháng, tăng > 5% tô đỏ). Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t032 trên đơn vị riêng: định mức trùng / tự tham chiếu / dịch vụ / hao hụt 100% / SL 0 bị chặn;
  NVL cần M1 27 (10 × 2,1 + 5 × 1,2), M2 10, kế hoạch lớn thiếu M1 110 / M2 50; tháng 11 xuất M1 30 / M2 9 + lương 5 tr, chạy giá thành →
  M1 vượt 3 (300 nghìn), M2 tiết kiệm 1 (20 nghìn); giá thành 621 3,18 tr + 622 5 tr = 8,18 tr chia P1 / P2. Ảnh `C:/temp/uicheck/erp/w33-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Kho
- Yêu cầu: "commit rồi làm tiếp Kho" (commit 1a3285b).
- Migration `029_stocktakes.sql`: `stocktakes` (số KK…, ngày, kho, diễn giải, thành phần, trạng thái draft/done, phiếu NK thừa / XK thiếu)
  + `stocktake_lines` (tồn sổ sách SL + giá trị lúc lập, số thực tế, ghi chú).
- API `Features/StockEndpoints.cs`:
  - `/stocktakes` CRUD: lập biên bản = chụp tồn sổ sách của kho đến hết ngày (mặt hàng không phải dịch vụ có tồn, lọc nhóm); PUT nhập số thực tế
    (thêm được mặt hàng sổ sách không có tồn); xoá / sửa chỉ khi nháp.
  - `POST /stocktakes/{id}/finish`: bắt buộc đếm đủ; thừa → NK Nợ TK kho / Có 3381 theo giá vốn bình quân trên sổ (không có thì giá mua danh mục);
    thiếu → XK Nợ 1381 / Có TK kho (giá vốn tự tính); hai phiếu ghi sổ ngay, cùng giao dịch; hàng đích danh bị thiếu thì chặn (phải tự chọn lô).
  - `GET /reports/stock-by-warehouse` (mặt hàng × kho tại ngày), `GET /reports/slow-moving` (còn tồn mà không xuất ≥ N ngày — chuyển kho không tính;
    chưa xuất thì tính từ lần nhập gần nhất / ngày bắt đầu; xuất 12 tháng, số tháng đủ bán).
- Web `screens/inventory/StockScreens.tsx`: Kiểm kê kho (danh sách + lập mới + nhập số thực tế: điền dòng chưa đếm = sổ sách, thêm mặt hàng, lọc chưa
  đếm / có chênh lệch, giá trị lệch, Xử lý chênh lệch; biên bản đã xử lý chỉ xem, mở phiếu NK / XK), Tồn kho theo kho (mỗi kho một cột, tô đỏ dưới tối
  thiểu), Hàng chậm luân chuyển. Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t031 trên đơn vị riêng: tồn theo kho; chậm luân chuyển A1 190 ngày, D1 từ ngày bắt đầu, B1 mới
  xuất không vào; KK 3 dòng (bỏ dịch vụ, kho khác), đơn giá vốn đúng; chưa đếm / dịch vụ / số âm bị chặn; thêm F1 chưa có tồn; NK 250 nghìn Có 3381,
  XK 40 nghìn Nợ 1381, tồn sau = thực tế; đã xử lý không sửa / xoá / xử lý lại; đích danh thiếu bị chặn. Ảnh `C:/temp/uicheck/erp/w32-*.png`. Đã dọn.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Mua hàng
- Yêu cầu: "commit rồi làm tiếp Mua hàng" (commit 16315f0).
- Migration `028_purchase_reorder.sql`: `items.max_stock` (tồn tối đa), `items.supplier_id` (NCC thường mua, FK partners on delete set null).
- API:
  - ItemSpec + nhập Excel mặt hàng: Tồn tối đa (≥ tồn tối thiểu khi > 0), NCC thường mua (phải là NCC của đơn vị); danh sách trả tên NCC.
  - `TradeEndpoints.SaveOrderInTx` (tách từ SaveOrder, không commit) để lập nhiều đơn trong một giao dịch.
  - `Features/PurchaseEndpoints.cs`: `GET /purchase/reorder` (mặt hàng không phải dịch vụ có tồn tối thiểu > 0 mà khả dụng = tồn + đơn mua còn lại
    − đơn bán còn lại < tối thiểu; gợi ý đặt bù lên tối đa, không có thì lên tối thiểu; NCC = NCC thường mua, không có thì NCC lần mua gần nhất;
    giá = giá mua gần nhất sau chiết khấu, không có thì giá mua danh mục); `POST /purchase/reorder/orders` (mỗi NCC một đơn PO, thuế suất theo mặt
    hàng, cả lô một giao dịch); `GET /reports/purchase-prices` (mặt hàng × NCC: số lần mua, lượng, giá trị, giá bình quân / thấp / cao / gần nhất,
    giá bình quân rẻ nhất của mặt hàng).
- Web: `screens/purchase/PurchaseScreens.tsx` — Gợi ý đặt hàng theo tồn kho (chọn, sửa NCC / SL / giá, lập đơn mua), Phân tích giá mua
  (Rẻ nhất / +x% so với NCC rẻ nhất, lọc hàng mua từ nhiều NCC); menu Tình hình thực hiện đơn mua hàng (OrderProgressScreen kind PO); form
  mặt hàng thêm Tồn tối đa, NCC thường mua. Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t030 trên đơn vị riêng: nhập Excel Tồn tối đa; tối đa < tối thiểu, NCC là khách bị chặn;
  gợi ý A1 (10 + 2 − 6 = 6 → 44, NCC thường mua) và B1 (15 → 5, NCC lần mua gần nhất), C1 đủ / dịch vụ bỏ qua; thiếu NCC, trùng mặt hàng, NCC sai
  bị chặn; lập 2 đơn theo NCC → hết gợi ý; tình hình đơn mua 3 dòng; giá mua B1 NCC02 rẻ nhất. Ảnh `C:/temp/uicheck/erp/w31-*.png`. Đã dọn, baseline nguyên.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Bán hàng
- Yêu cầu: "commit rồi làm tiếp Bán hàng" (commit 3c09f37).
- Migration `027_sales_extras.sql`: `orders.kind` thêm `QT` (báo giá), `orders.valid_until`, `orders.source_order_id` (unique — mỗi báo giá
  một đơn), `orders.salesperson_id` + `vouchers.salesperson_id` (FK partners, nhân viên = `is_employee`).
- API:
  - `/orders` nhận kind QT (khách hàng, hiệu lực ≥ ngày báo giá); `salesperson_id` trên báo giá / đơn bán (phải là nhân viên);
    `source_order_id` khi lập đơn SO mới từ báo giá (cùng khách, báo giá chưa huỷ, chưa chuyển — 409) → báo giá tự "done" trong cùng giao dịch.
    Danh sách / chi tiết trả `valid_until`, NV bán hàng, `source_order_no`, `converted_order_no`.
  - Chứng từ bán (HD, TL) lưu `salesperson_id` (kiểm nhân viên); hoá đơn không gắn được vào báo giá; `/trade-vouchers/lines` trả NV bán hàng.
  - Dự báo dòng tiền chỉ tính đơn SO / PO (không tính báo giá); hạn mức nợ vốn đã lọc SO.
  - `Features/SalesEndpoints.cs`: `GET /reports/order-progress?kind=SO|PO` từng dòng đơn: đặt — đã lập HĐ — còn lại (SL + giá trị VND trước thuế),
    số ngày trễ hạn giao, hoá đơn liên quan; lọc trạng thái, chỉ dòng còn lại.
- Web: Báo giá (`OrderScreen kind="QT"` — trạng thái Chờ khách / Đã chốt đơn / Không thành, hiệu lực + đánh dấu hết hạn, nút Lập đơn đặt hàng
  mở form đơn điền sẵn); ô NV bán hàng trên báo giá, đơn bán, hoá đơn bán / hàng trả lại (lập HĐ từ đơn mang theo NV); màn
  `OrderProgressScreen` (gộp theo đơn, tô dòng trễ); Sổ chi tiết bán hàng thêm tổng hợp theo nhóm hàng, NV bán hàng, tháng. Icon menu.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t029 trên đơn vị riêng: báo giá cho NCC / NV không phải nhân viên / hiệu lực trước ngày bị chặn;
  báo giá không lẫn đơn đặt hàng, không vào hạn mức; chuyển đơn khác khách 400, lặp 409, liên kết hai chiều; HĐ với NV sai 400, gắn báo giá 400;
  doanh số theo NV 1,2 tr / 0,8 tr; tiến độ A1 đặt 10 — HĐ 6 — còn 4 (800 nghìn), B1 chưa HĐ, trễ 2 ngày. Ảnh `C:/temp/uicheck/erp/w30-*.png`.
  Đã dọn, baseline nguyên (đơn hàng 1).

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Phải trả
- Yêu cầu: "commit rồi làm tiếp Phải trả" (commit 8a3e22b).
- Đã thêm (không cần migration):
  - `Features/PayableEndpoints.cs`: `GET /ap/due-invoices?dueBy&groupId&partnerId` (hoá đơn TK 331x còn nợ có hạn ≤ ngày chọn, theo tuổi nợ — đã trừ
    tiền trả / ứng trước; kèm số tài khoản ngân hàng NCC, nhóm, số ngày quá hạn; danh sách NCC còn ứng trước chưa trừ) và `POST /ap/pay-batch`
    (mỗi NCC một BN / PC đã ghi sổ + đối trừ đích danh, cả lô một giao dịch — lỗi một NCC thì không lập phiếu nào; tối đa 200 NCC).
  - Tách lõi `/cash/from-invoices` thành `CashReportEndpoints.CreateFromInvoicesAsync` (dùng chung cho trả hàng loạt).
  - `/vouchers/pdf-batch` nhận thêm `ids` để in đúng các phiếu vừa lập.
  - Web `screens/ap/PayableScreens.tsx`: Đề xuất thanh toán theo hạn (nhóm theo NCC, chọn cả NCC / từng hoá đơn, sửa số trả, TK tiền + ngân hàng,
    hộp kết quả = bảng kê chuyển khoản xuất Excel + in chứng từ). Menu Phải trả thêm Bù trừ công nợ, Biên bản đối chiếu công nợ (331),
    Nhóm khách hàng, nhà cung cấp (dùng lại màn Phải thu); biểu tượng menu. `openVoucher` / `useCashOptions` export từ CashScreens.
- Kiểm thử: `dotnet test` 190/190; `npx tsc -b` sạch. t028 trên đơn vị riêng: đến hạn 15/12 ra OA1, OA2, PK NCC03 còn 7 tr (đã trừ ứng trước 3 tr),
  OB1 hạn 2027 chưa vào; TK 131 / TK tiền sai / thiếu ngân hàng / không chọn bị chặn; một hoá đơn trả vượt → cả lô không lập phiếu; trả 2 NCC → 2 BN
  Nợ 331 / Có 1121 từng hoá đơn, 3 dòng đối trừ 22 tr, còn OA2 15 tr + OB1; in theo ids ra PDF, ids lạ 404; TK 1111 → PC với diễn giải chung.
  Ảnh `C:/temp/uicheck/erp/w29-*.png`. Đã dọn, baseline nguyên.

## 2026-12-08 — Claude — ERP: bổ sung phân hệ Phải thu
- Yêu cầu: "commit rồi làm tiếp Phải thu" (commit d64f92a).
- Đã thêm (không cần migration):
  - `Features/ReceivableEndpoints.cs`: `/ar/offset/candidates` + `POST /ar/offset` (PK Nợ 331 / Có 131 cùng đối tượng, tối đa min(phải thu, phải trả),
    tự đối trừ đích danh hạn sớm nhất cả hai bên); `/ar/provision` GET / POST (dự phòng cần có theo tuổi nợ quá hạn TK 131 — `Domain/Provision.cs`
    TT48/2019 30 / 50 / 70 / 100% — so số dư Có 2293 → trích thêm Nợ 6426 / Có 2293 hoặc hoàn nhập Nợ 2293 / Có 6426);
    `/reports/debt-confirmation/pdf-batch` (nhiều biên bản một PDF) + `POST /ar/confirmations/send` (email kèm biên bản từng đối tượng, không email thì bỏ qua).
  - Nhóm đối tượng: CRUD `/partner-groups` (bảng partner_groups có sẵn), `partners.group_id` trên form + cột Nhóm; lọc `groupId` + cột nhóm ở
    Tổng hợp công nợ và Tuổi nợ.
  - Web Phải thu: Bù trừ công nợ, Trích lập dự phòng nợ phải thu khó đòi, Biên bản đối chiếu công nợ (chọn nhiều, in / gửi email), Thư nhắc nợ đã gửi
    (+ chạy nhắc nợ ngay), Nhóm khách hàng, nhà cung cấp; biểu tượng menu.
- Kiểm thử: `dotnet test` 190/190 (+ ProvisionTests 10); `npx tsc -b` sạch. t027 trên đơn vị riêng + SMTP giả lập: nhóm trùng mã 409, lọc theo nhóm, xoá nhóm;
  bù trừ vượt tối đa / đối tượng không đủ hai bên bị chặn, bù trừ 15 tr đối trừ 15 tr vào hoá đơn; dự phòng 18 tr (OI-B 50%, OI-C 30%, KH02 chưa chi tiết 30%)
  → trích lập, lặp lại bị chặn, thu bớt 10 tr → hoàn nhập 3 tr; in 2 biên bản một tệp; gửi KH01, bỏ qua KH02 không email. Ảnh `C:/temp/uicheck/erp/w28-*.png`.

## 2026-12-08 — Claude — ERP: bổ sung menu Tổng hợp theo ảnh tham khảo
- Yêu cầu: "commit rồi làm tiếp Tổng hợp" (commit b68b5c4).
- Đã thêm:
  - Migration 026 `vouchers.reversal_of` (+ unique): bút toán huỷ — `POST /vouchers/{id}/reverse` lập PK ghi ngược Nợ / Có (giữ đối tượng, vụ việc, khế ước,
    ngoại tệ), chặn chứng từ hàng hoá / hệ thống / nháp / đã huỷ / chính bút toán huỷ; `/vouchers/reversals`, `/vouchers/reversible?q`.
  - `/vouchers/drafts` + màn Chuyển các giao dịch vào sổ cái (ghi sổ lần lượt qua /post của từng loại, lỗi giữ nháp kèm lý do).
  - `Features/GeneralExtraEndpoints.cs`: `/reports/account-summary?groupBy=partner|job|account|loan` (đối tượng, vụ việc, tiểu khoản, khế ước; bỏ trống TK =
    số dư mọi TK), `/reports/contra-summary`, `/reports/ctgs` (CTGS mỗi tháng × loại chứng từ, gộp cặp TK + sổ đăng ký), `/reports/pl-by-job` (B02 rút gọn theo
    vụ việc, trước KC), `/reports/financial-ratios` (`Domain/FinancialRatios.cs`, 16 chỉ số từ B01 / B02 — `FinancialEndpoints.BuildFinancial` nay internal).
  - Bảng kê chứng từ: lọc thêm đối tượng, vụ việc (`jobId`), nhận tham số khi bấm đúp từ báo cáo khác; chuyển sang nhóm "Lọc tìm số liệu".
  - Web Tổng hợp: Chuyển các giao dịch vào sổ cái, Bút toán huỷ, In phiếu kế toán tổng hợp, Chứng từ ghi sổ + sổ đăng ký, nhóm Lọc tìm số liệu (5 báo cáo),
    Kết quả kinh doanh theo vụ việc / bộ phận, Phân tích báo cáo tài chính; biểu tượng menu.
- Kiểm thử: `dotnet test` 180/180 (+ FinancialRatiosTests 2); `npx tsc -b` sạch. t026 trên đơn vị riêng (tạo rồi xoá): ghi sổ hàng loạt; 131 theo đối tượng
  80 / 40 / dư 40; 5111 theo vụ việc DA1 50 / DA2 30; tiểu khoản 1111 100 + 40 − 11 = 129; số dư mọi TK cân 200 tr; TK đối ứng 1111; bảng kê lọc vụ việc;
  CTGS PK-11/2026 6 chứng từ (sửa lỗi đếm theo cặp TK); lãi lỗ DA1 20 / DA2 30; biên LN gộp 75%; bút toán huỷ ghi ngược + chặn huỷ lặp / huỷ bút toán huỷ /
  huỷ nháp. Ảnh `C:/temp/uicheck/erp/w27-*.png`.

## 2026-12-08 — Claude — ERP: bổ sung menu Tiền theo ảnh tham khảo
- Yêu cầu: "hình mình gửi ở menu con của các chức năng rất nhiều… xem thiếu gì thì làm thêm, từ Tiền trước".
- So menu Tiền với ảnh tham khảo, đã thêm (không ghi tên phần mềm tham khảo vào repo):
  - Migration 025: `loan_contracts` (khế ước vay: bên cho vay, TK 341x, số tiền, lãi suất, ngày vay / đáo hạn, dư nợ gốc đầu kỳ);
    `voucher_lines.loan_id` / `ledger_entries.loan_id` (chỉ ghi bên TK 341 / 635 / 335 — VoucherRules.IsLoanAccount, WriteLedger);
    `cash_requests` (đề nghị thu / chi: nháp → chờ duyệt → duyệt / từ chối → lập phiếu). Quyền mới `cash.approve`.
  - `Features/CashReportEndpoints.cs`: `/reports/cash-balances` (TK 111 / 112 tách theo TK ngân hàng của chứng từ — số dư ban đầu gán cho TK ngân hàng
    duy nhất của 112x — / 113), `/reports/account-daily`, `/reports/cash-journal` (nhật ký thu / chi tiền + tổng theo TK đối ứng),
    `/cash/open-invoices` + `POST /cash/from-invoices` (lập PT / PC / BC / BN đã ghi sổ từ hoá đơn chọn, tự đối trừ đích danh).
  - `Features/CashRequestLoanEndpoints.cs`: CRUD `/loans`, `/reports/loans` (dư đầu, vay thêm, trả gốc, dư cuối, lãi 635, lãi ước tính tháng, đáo hạn;
    dòng "chưa ghi khế ước" cho phần 341 còn lại), `/cash-requests` (+ submit / approve / reject có lý do / cancel / voucher).
  - `PrintEndpoints`: tách `VoucherDocAsync`; `/vouchers/pdf-batch?type&from&to&status` (≤ 500 chứng từ, ghép bằng `Pdf.Merge`).
  - Web Tiền: Đề nghị thu chi, Tạo phiếu thu / chi từ hoá đơn, In nhiều chứng từ, Sổ nhật ký thu / chi tiền, Bảng cân đối phát sinh theo ngày của một TK,
    Số dư tại quỹ và ngân hàng, Báo cáo tiền vay, Khế ước vay (danh mục). Phiếu kế toán / thu / chi: ô Khế ước trên dòng có TK 341 / 635 / 335,
    cột Khế ước ở chi tiết hạch toán. Biểu tượng menu cho các mục mới.
- Kiểm thử: `dotnet test` 178/178; `npx tsc -b` sạch. t025 trên đơn vị riêng (tạo rồi xoá): khế ước sai TK / ngày bị chặn, khế ước ở dòng 6427 bị chặn,
  khế ước đã dùng không xoá được; tiền vay KU01 150 + 100 − 20 = 230 tr, lãi 750 k, ước 1,725 tr / tháng, 50 tr chưa ghi khế ước; số dư 1121 = 179,25 tr
  (gán NH01); phát sinh theo ngày 3 dòng; nhật ký thu 100 tr / chi 20,75 tr; lập PT 25 tr + đối trừ, vượt số còn lại bị chặn, trả qua ngân hàng → BN;
  đề nghị chi gửi → duyệt → PC, từ chối cần lý do, sửa / xoá đúng trạng thái; in nhiều PK ra PDF, khoảng trống → 404. Ảnh `C:/temp/uicheck/erp/w26-*.png`.

## 2026-12-08 — Claude — ERP: dự báo dòng tiền
- Yêu cầu: "tiếp nhé" (việc 2 trong đề xuất: dự báo dòng tiền).
- Đã làm: `Domain/CashForecast.cs` (chia kỳ tuần 7 ngày / tháng từ ngày bắt đầu, khoản quá ngày vào kỳ đầu, ngoài khoảng tách riêng, số dư chạy);
  `GET /reports/cash-forecast?unit&count&includeOverdue&includeOrders` (`Features/CashForecastEndpoints.cs`): tồn quỹ 111/112/113 + hoá đơn phải thu / phải trả
  còn nợ theo hạn (dùng tuổi nợ, đã trừ đối trừ) + phần chưa lập hoá đơn của đơn bán / mua đang mở (ngày giao + số ngày được nợ).
  Web Tiền › Báo cáo › Dự báo dòng tiền: biểu đồ cột tồn quỹ cuối kỳ (âm tô đỏ), bảng theo kỳ, danh sách khoản lọc theo kỳ.
- Kiểm thử: `dotnet test` 178/178 (+ CashForecastTests 3); `npx tsc -b` sạch. Thật trên đơn vị 01 (chỉ đọc): tồn quỹ 977.550.000 = truy vấn sổ; thu 188.317.500 /
  chi 171.470.000 = tổng tuổi nợ 131 / 331; đơn SO-DEMO-01 chưa lập HĐ 51.700.000 (30,8 + 20,9 tr); bỏ quá hạn + đơn hàng thì không còn khoản nào. Ảnh `w25-*.png`.

## 2026-12-08 — Claude — ERP: biểu tượng cho từng mục menu con
- Yêu cầu: "menu con chưa có Icon".
- `web/src/lib/screenIcons.tsx`: biểu tượng riêng cho cả 102 chức năng (theo nghĩa: phiếu thu, kho, tuổi nợ…), chưa khai thì lấy theo nhóm.
  Dùng ở menu trái (Shell.SideLink, cả "Truy cập gần đây" / Hay dùng) và ô tìm Ctrl+K. CSS `.side-ico` (xám, hover / đang chọn đổi màu chính).
- Kiểm: `npx tsc -b` sạch; mọi khoá trong registry đều có biểu tượng riêng; ảnh `C:/temp/uicheck/erp/side-moss.png`, `side-teal-dark.png`.

## 2026-12-08 — Claude — ERP: kiểm soát hạn mức nợ khách hàng khi bán hàng
- Yêu cầu: "commit rồi làm 1" (commit bf1cb10; việc 1 = hạn mức nợ).
- Đã làm:
  - Migration 024 `credit_settings` (mode off / warn / block, block_overdue, grace_days; chưa cấu hình = warn). Quyền mới `credit.override`.
  - `Domain/CreditControl.cs` (Evaluate: vượt hạn mức = dư nợ + số mới > hạn mức; nợ quá hạn > số ngày cho phép; chỉ chặn khi chứng từ làm tăng nợ).
  - `Features/CreditEndpoints.cs`: `/credit/settings` (sửa: sys.admin), `/credit/check` (xem trước trên màn lập), `/credit/overview`;
    `EnforceAsync` / `EnforceInvoiceAsync` chạy trong giao dịch lưu: hoá đơn bán HD khi ghi sổ (TradeService.SaveAsync nhận `beforeCommit`), đơn bán SO
    trạng thái mở (chỉ phần tăng so với lần lưu trước). Chặn = 409 kèm lý do; `credit_override = true` + quyền → lưu và ghi audit "credit-override".
  - Web: dải hạn mức trên hoá đơn bán / đơn bán (`CreditNotice`), lưu bị chặn thì hỏi "Duyệt vượt" nếu có quyền (`saveWithCreditOverride`);
    Phải thu › Hạn mức nợ khách hàng (dư nợ, còn được nợ, % dùng, đơn mở, nợ quá hạn, tình trạng) + hộp "Cách kiểm khi bán hàng".
- Kiểm thử: `dotnet test` 175/175 (+ CreditControlTests 5); `npx tsc -b` sạch. t024 trên đơn vị riêng + người dùng / vai trò thử (xoá sau):
  cảnh báo không chặn, chặn 409 đúng lý do, nháp không chặn, admin duyệt vượt có nhật ký, người không quyền bị chặn cả khi gửi override,
  khách không hạn mức không chặn, đơn bán nháp → mở bị chặn, sửa không tăng tiền không chặn lại, xem trước đơn chỉ tính phần tăng, tắt chặn nợ quá hạn,
  tổng hợp đúng. Ảnh `C:/temp/uicheck/erp/w24-*.png`. Baseline đơn vị 01 + 2 người dùng / 4 vai trò khớp.

## 2026-12-08 — Claude — ERP: biên bản đối chiếu công nợ PDF + kèm thư nhắc nợ; chi phí HRM theo bộ phận
- Yêu cầu: "làm tiếp rồi commit sau" (sau phần đối trừ / nhắc nợ).
- Đã làm:
  - `Domain/DebtConfirmationPrint.cs` (VoucherPrint thành partial): biên bản đối chiếu công nợ A4 — bên A / bên B, số dư đầu kỳ, phát sinh tăng /
    giảm từng chứng từ, số dư cuối kỳ, kết luận bằng chữ, ký hai bên. `GET /reports/debt-confirmation/pdf?account&partnerId&from&to`.
    Web: menu dòng "In biên bản đối chiếu" ở Tổng hợp công nợ (theo kỳ đang xem) và Tuổi nợ (từ đầu năm).
  - Thư nhắc nợ mặc định kèm biên bản (từ đầu năm hoặc ngày bắt đầu dùng phần mềm đến ngày nhắc); hộp gửi tay có ô bỏ đính kèm + nút xem.
  - Migration 023: `hr_cost_mappings.department` (khoá duy nhất loại × bộ phận, không phân biệt hoa thường / khoảng trắng; trống = mặc định),
    `hr_cost_batch_lines.department`. `POST /api/integrations/hr-costs` nhận `department` (mã trung tâm chi phí HRM) từng dòng: TK theo loại ×
    bộ phận, chưa khai thì dòng mặc định; thiếu cả hai thì từ chối nêu bộ phận. Diễn giải bút toán kèm bộ phận.
- Kiểm thử: `dotnet test` 170/170 (+ PDF biên bản 3 trường hợp, gộp dòng theo bộ phận); `npx tsc -b` sạch. Thật: t022 chạy lại — 2 thư đều kèm
  Doi_chieu_cong_no_*.pdf (máy SMTP giả lập), PDF biên bản soi bằng ảnh; t023 HRM → ERP chia bộ phận (xem TASK_LOG repo HRM): suất ăn XUONG → 6271
  khai riêng, VP / chưa gán → 6278 mặc định, xe XUONG → 6277; bỏ dòng mặc định thì báo rõ. Dọn dữ liệu thử hai bên; baseline đơn vị 01 khớp.

## 2026-12-08 — Claude — ERP: đối trừ thu / chi với hoá đơn, sổ theo dõi thanh toán hoá đơn, nhắc nợ quá hạn qua email
- Yêu cầu: "làm 1" (việc 1 trong đề xuất: đối trừ đích danh + nhắc nợ quá hạn qua email).
- Đã làm:
  - Migration 022: `debt_settlements` (chứng từ thanh toán → hoá đơn / hoá đơn đầu kỳ, số tiền; không ghi sổ), `debt_reminders` (nhật ký thư),
    `mail_settings.remind_debt / remind_debt_days`.
  - `Domain/DebtAging.cs`: `AllocateAll` (mọi khoản kể cả đã trả hết; tách `Settled` đích danh / `AutoPaid` tự trừ theo hạn), `Suggest`
    (gợi ý đối trừ: chứng từ thanh toán cũ trước trả hoá đơn hạn sớm nhất). `DebtEndpoints.AgingAsync` dùng đối trừ đích danh (giới hạn theo
    số giảm của chứng từ thanh toán và số của hoá đơn, chỉ chứng từ đã ghi sổ đến ngày), phần ghi giảm còn lại vẫn trừ theo hạn.
  - `Features/DebtSettlementEndpoints.cs`: `/debt-settlements/workspace|auto|{id}` + POST (TK chi tiết theo đối tượng; khoá advisory theo đối tượng;
    chặn vượt số còn lại của phiếu / hoá đơn, chứng từ không thuộc đối tượng); `/reports/invoice-payments` (sổ theo dõi thanh toán hoá đơn:
    trả đích danh + số phiếu, tự trừ theo hạn, còn nợ, tình trạng); `/debt-reminders/preview|send|run` + nhật ký; `DebtReminderService` +
    `DebtReminderWorker` (6 giờ/lần, tắt cùng Reminders:Enabled=false): khách TK 131 có email, có khoản quá hạn, chưa nhắc trong N ngày.
  - Web: Phải thu / Phải trả › Đối trừ thu (chi) tiền với hoá đơn (hai bảng + phân bổ từng phiếu + đối trừ tự động + bỏ đối trừ),
    Theo dõi thanh toán hoá đơn bán / mua; Tuổi nợ: cột trả đích danh / tự trừ, menu "Gửi thư nhắc nợ…" (xem trước thư, đổi địa chỉ, lịch sử);
    Cấu hình thư: bật nhắc nợ + số ngày nhắc lại.
- Kiểm thử: `dotnet test` 166/166 (+3 bài đối trừ / gợi ý); `npx tsc -b` sạch. t022 trên đơn vị riêng (tạo rồi xoá) + máy SMTP giả lập: 5 lỗi chặn
  đúng, đích danh làm OI-1 vẫn nợ đủ (khác tự trừ theo hạn), gợi ý tự động 60 tr vào OI-1 không ghi khi xem, sổ theo dõi ghi số phiếu, lọc quá hạn,
  thư nhắc đúng địa chỉ + nội dung, chạy tự động chỉ gửi khách chưa nhắc và có email, chạy lại không gửi trùng, chưa bật thư thì báo rõ.
  Ảnh `C:/temp/uicheck/erp/w22-*.png`. Baseline đơn vị 01 khớp.

## 2026-12-08 — Claude — ERP: tồn đầu kỳ theo lô, công nợ đầu kỳ theo hoá đơn + tuổi nợ, nhận chi phí nhân sự khác từ HRM, menu trái theo tông màu
- Yêu cầu: "làm 1 và 3" (1 = commit — đã làm 598cb8f; 3 = các việc tự làm được: tồn đầu kỳ theo lô, công nợ đầu kỳ theo hoá đơn,
  HRM gửi chi phí thuê ngoài / suất ăn / xe đưa đón, menu trái có màu theo giao diện).
- Đã làm:
  - Migration 019 `item_openings.lot_no/lot_date`: mỗi mặt hàng × kho nhiều dòng tồn đầu kỳ (mỗi dòng một lô; khoá duy nhất theo
    `coalesce(lot_no,'')`). Nhập trước xuất trước lấy từng lô tồn đầu kỳ theo ngày nhập lô (trước: cộng gộp 1 lớp); đích danh chọn đúng lô,
    nhãn "Tồn đầu kỳ — lô X" ở ô chọn lô + khi mở lại chứng từ. Form tồn đầu kỳ + nhập Excel thêm cột Số lô / Ngày nhập lô (khớp theo
    mặt hàng + kho + lô). Kiểm tra âm kho dùng tổng các lô.
  - Migration 020 `opening_invoices` + `Features/DebtEndpoints.cs` + `Domain/DebtAging.cs`: công nợ đầu kỳ theo hoá đơn (số HĐ, ngày, hạn,
    số còn nợ; hạn trống = ngày HĐ + số ngày được nợ của đối tượng). Chỉ chi tiết, không ghi sổ; đối chiếu với số dư đầu kỳ (lệch thì nhắc).
    Báo cáo tuổi nợ `/api/reports/debt-aging` (131 / 331, đến ngày): số ghi giảm trừ vào khoản hạn sớm nhất trước; cột trong hạn / 1–30 /
    31–60 / 61–90 / 91–180 / >180; phần số dư đầu kỳ chưa chi tiết tính từ ngày bắt đầu; thừa thành trả trước / nhận trước.
    Màn: Phải thu / Phải trả › Công nợ đầu kỳ theo hoá đơn, Tuổi nợ phải thu / phải trả (bấm đúp xem từng hoá đơn còn nợ). Nhập Excel loại
    "Công nợ đầu kỳ theo hoá đơn".
  - Migration 021 `hr_cost_mappings/batches/batch_lines` + `Features/HrCostEndpoints.cs`: `POST /api/integrations/hr-costs` (khoá API phạm vi
    payroll — cùng khoá gửi lương) nhận chi phí nhà ăn / thuê ngoài / xe đưa đón theo tháng × loại → chứng từ hệ thống mới NS ngày cuối tháng
    Nợ TK chi phí của loại / Có TK phải trả theo nhà cung cấp (khớp mã số thuế → tên → NCC mặc định của loại; 331 thiếu đối tượng thì từ chối
    nêu tên). Gửi lại = thay chứng từ cũ. Màn Tiền lương › Chi phí nhân sự từ HRM (xem / xoá) + danh mục Chi phí nhân sự từ HRM → TK.
    Chứng từ NS không sửa / xoá ở màn chứng từ.
  - Menu trái: đầu khung màu theo tông giao diện, tiêu đề nhóm nền nhạt + vạch màu chính (app.css).
  - Định dạng số / ngày trong câu báo theo kiểu Việt (vi-VN, dd/MM/yyyy) ở các phần mới.
- Kiểm thử: `dotnet test` 163/163 (+ DebtAgingTests 13, HrCostTests 10); `npx tsc -b` sạch. Thử thật trên đơn vị riêng (tạo rồi xoá):
  t019 tồn theo lô (FIFO 7,1 tr lấy lô cũ trước, đích danh lô D-B 3 tr, chặn giảm lô đã xuất, tính lại giá vốn giữ nguyên); t020 tuổi nợ
  (5 lỗi nhập báo đúng, còn nợ 260 tr chia cột đúng, trả thừa thành trả trước, sửa / xoá / thay toàn bộ); t021 HRM → ERP trọn luồng (xem
  TASK_LOG repo HRM). Ảnh `C:/temp/uicheck/erp/w19-*.png`, `w21-*.png`, `side-*.png`. Baseline đơn vị 01 khớp.
- Lưu ý: xoá công ty có phiếu kế toán (PK…) bị chặn bởi FK `voucher_lines.partner_id` — dọn đơn vị thử phải `delete from vouchers` trước.

## 2026-12-08 — Claude — ERP: chọn tông màu giao diện (4 tông như HRM)
- Yêu cầu: "làm thêm phần web có thể chuyển màu web".
- `web/src/lib/theme.ts`: SKINS = đúng 4 bộ màu của web HRM (template.ts: Xanh rêu mặc định, Scarlet Sails navy, Graphite, Teal);
  `applyTheme` đặt biến màu (--top-nav, --brand, --primary, --primary-hover/dark/light/soft, --row-hover/sel/total, --panel-soft) lên
  html theo tông + sáng/tối (tối: màu nhấn pha primaryOnDark). Lưu `erp-skin` trên máy; tông lạ → Xanh rêu.
- Menu người dùng: mục "Tông màu" (4 ô màu) trên "Giao diện". Nền trang đăng nhập theo tông (bỏ màu rêu viết cứng).
- Kiểm: `npx tsc -b` sạch; Playwright 4 tông sáng + Teal tối, không lỗi trang (`C:/temp/uicheck/erp/y*.png`).
- Tiếp theo yêu cầu "menu con phần Header nên có màu": menu thả xuống ở header (Đơn vị làm việc, menu người dùng) có đầu menu cùng màu
  thanh trên (avatar + họ tên + tên đăng nhập), tiêu đề nhóm nền nhạt chữ màu nhấn có vạch trái, mục rê chuột / đang chọn có vạch màu,
  đơn vị đang dùng có dấu ✓, Đăng xuất màu đỏ — đều theo tông + sáng/tối. Ảnh `C:/temp/uicheck/erp/z0*.png`.

## 2026-12-08 — Claude — ERP: nhập dữ liệu ban đầu từ Excel + nhận đoàn phí từ HRM + giữ số chứng từ khi sửa
- Yêu cầu: "làm cả 1 và 2" (1 = nhập dữ liệu đầu kỳ từ Excel cho ERP; 2 = HRM gửi bảng lương sang ERP).
- Đã làm (ERP):
  - Màn Hệ thống › Nhập dữ liệu từ Excel (`sys/import`, quyền cat.edit), API `/api/import/*` (`Features/ImportEndpoints.cs`):
    đối tượng, kho, nhóm hàng, mặt hàng, TK ngân hàng (ghép theo mã — dùng đúng khai báo + kiểm tra của màn nhập tay, nay là
    `CatalogEndpoints.PartnerSpec/BankAccountSpec`, `TradeEndpoints.WarehouseSpec/ItemGroupSpec/ItemSpec`), số dư đầu kỳ TK (TK + đối tượng),
    tồn kho đầu kỳ (mặt hàng × kho, giá trị hoặc SL × đơn giá). Tệp mẫu 2 trang (dữ liệu + hướng dẫn); Kiểm tra (chạy đủ rồi huỷ giao dịch)
    → Nhập (chỉ khi 0 lỗi, tất cả hoặc không gì); mỗi dòng savepoint. Ô trống / cột không có giữ nguyên giá trị cũ. Loại hàng, cách tính giá
    gõ tiếng Việt; mã nhóm chưa có tự tạo. Số dư / tồn kho có "thay toàn bộ". Đối chiếu: tổng dư Nợ = Có, tồn kho = số dư 152–156.
  - `Excel.ReadCells` giữ kiểu ô (số / ngày / chữ); `ImportRules` đọc số kiểu Việt chỉ với ô chữ ("1.234" chữ = 1234, ô số 1,234 giữ nguyên).
  - Sửa lỗi: sửa chứng từ (thường + hàng hoá) để trống số chứng từ thì cấp số mới → nay giữ số cũ.
  - Migration 018: `payroll_batch_lines.emp_union` — đoàn phí người lao động (Nợ 3341 / Có 3388) tách khỏi khấu trừ khác; API
    `/api/integrations/payroll` nhận thêm `emp_union` (không gửi = 0, tương thích cũ); Excel bảng lương nhận cột "Đoàn phí".
- Kiểm thử: `dotnet test` 141/141 (+ ImportRulesTests 11, bài đoàn phí); `npx tsc -b` sạch; t016 trên đơn vị thử riêng (tạo rồi xoá):
  có lỗi thì không ghi, cập nhật theo mã giữ ô trống, mặt hàng (loại / FIFO / giá "1.500.000" / tự tạo nhóm), số dư 7 dòng đúng + 3 lỗi
  (131 thiếu đối tượng, TK không có), tồn kho (dịch vụ bị chặn, giá trị = SL × đơn giá), đối chiếu cân 370 tr, thay toàn bộ;
  giữ số PK khi sửa; t017 HRM → ERP (xem TASK_LOG repo HRM). Ảnh `C:/temp/uicheck/erp/w01-import.png`. Baseline đơn vị 01 khớp.

## 2026-12-08 — Claude — ERP: làm tiếp các việc còn mở (kho theo kho, CRM/lương/dự án, HĐĐT thay thế-điều chỉnh, in PDF, triển khai, giao diện tối)
- Yêu cầu: "làm tiếp nhé" (sau khi liệt kê việc còn thiếu).
- Đã làm:
  - Kho (migration 015): tuỳ chọn đơn vị `companies.cost_by_warehouse` — bình quân tức thời / cả tháng và hàng đợi FIFO riêng từng kho;
    chuyển kho xuất theo giá kho đi; bình quân tháng giải bằng lặp khi chuyển kho qua lại (`TradeRules.MonthlyAverages`).
    TM hàng FIFO có dòng gốc lấy đúng phần cuối lô gốc (`TailCost`/`DropTail`), hàng đợi không bị trả lại "ăn"; trả quá phần còn lại → chặn.
    Sửa lỗi cũ: CK bình quân (tính chung) không còn làm giảm tồn tạm trong cùng chứng từ.
  - Thư điện tử (migration 016): cấu hình SMTP theo đơn vị (mật khẩu = tên biến môi trường), gửi thử, nhật ký `mail_log`;
    nhắc việc CRM quá hạn tự động (BackgroundService 15 phút, khoá advisory; nhắc 1 lần, đổi hạn nhắc lại) + nút gửi ngay.
  - CRM: chọn người phụ trách (`/crm/owners`, phải vào được đơn vị), lọc theo người phụ trách, hoạt động giao người thực hiện
    (mặc định người phụ trách cơ hội).
  - Lương: TK khấu trừ khác theo bộ phận (mặc định 3388; 141/1388/3348…), kèm đối tượng nếu TK theo dõi đối tượng.
  - Dự án: lãi lỗ = doanh thu − giá vốn/chi phí (632, 635, 641, 642, 811) — không cộng 62x; cột chi phí sản xuất 62x, dở dang (154+62x),
    % thực hiện ngân sách so trên đúng TK có ngân sách; bỏ chứng từ GT khỏi thực hiện ngân sách.
  - HĐĐT (migration 017): hoá đơn thay thế (mở khoá chứng từ để sửa, phát hành xong hoá đơn cũ "đã bị thay thế"), điều chỉnh giảm từ TL
    (tự tìm hoá đơn gốc) / tăng từ HD bổ sung, XML `TTHDLQuan` (TCHDon 1/2), chọn ngày lập khi phát hành (≤ hôm nay, ≥ hoá đơn gần nhất
    của ký hiệu), gửi email người mua kèm PDF + XML; PDF ghi "Thay thế / Điều chỉnh cho hoá đơn…", chữ chìm "ĐÃ BỊ THAY THẾ".
  - In: chứng từ (PT/PC A5 ngang, BC/BN/PK, chứng từ hàng hoá) và BCTC B01/B02/B03 (PDF + Excel theo mẫu) dựng ở máy chủ; web mở PDF thẻ mới.
  - Triển khai: thư mục `deploy/` — build.ps1 (đóng gói linux-x64 + web), install.sh (systemd, nginx, sao lưu trước cập nhật, kiểm
    /health, tự quay lại bản trước, giữ 5 bản), backup-db.sh (pg_dump + kiểm đọc lại, giữ 14 ngày, cron 01:30), restore-db.sh (vào CSDL mới).
  - Giao diện tối: biến màu `:root[data-theme='dark']`, chọn Sáng / Tối / Theo máy ở menu người dùng, màu biểu đồ theo biến.
- Kiểm thử: `dotnet test` 129/129; `npx tsc -b` sạch; API thật: t013 (giá theo kho + FIFO trả lại, cả sau tính lại tháng), t010 hồi quy
  (tính chung) đúng; t014 (thư thử, nhắc việc qua máy SMTP giả lập, TK khấu trừ 141, lãi lỗ dự án); t015 (thay thế, điều chỉnh giảm/tăng,
  ngày lập, email kèm PDF/XML); PDF in chứng từ/BCTC soát bằng ảnh; sao lưu → khôi phục CSDL dev khớp 48 dòng / 583.527.500; đóng gói thử
  (dotnet publish linux-x64 + vite build + tar). Playwright ảnh giao diện tối `C:/temp/uicheck/erp/v0*.png`. Dọn dữ liệu, baseline khớp.
  build.ps1 chưa chạy trọn bằng PowerShell (máy chặn -ExecutionPolicy Bypass) — đã chạy tay từng bước tương đương.

## 2026-12-08 — Claude — ERP: hoàn tất phần còn lại đợt 3 (phân bước, B09 năm trước, định dạng ngày)
- Yêu cầu: "làm tiếp đầy đủ".
- Đã làm:
  - Giá thành phân bước (mode "step"): các bước là vụ việc theo thứ tự; giá thành bán thành phẩm bước trước chuyển hết sang bước sau
    (Nợ 154 vụ việc sau / Có 154 vụ việc trước — `NormalizeLines` cho phép TK trùng khi tách vụ việc bên Có khác vụ việc bên Nợ),
    tính như NVL chính khi đánh giá dở dang theo NVL; bước trung gian nhập SL bán thành phẩm hoàn thành; chỉ bước cuối nhập kho.
  - B09 bảng vốn chủ sở hữu thêm phần cùng kỳ năm trước (chỉ khi cả kỳ so sánh sau ngày bắt đầu dùng phần mềm).
  - Định dạng ngày `{x:dd/MM/yyyy}` trong FinancialEndpoints/TradeService/AssistantEndpoints không còn phụ thuộc culture máy chủ.
- Kiểm thử: `dotnet test` 117/117 (thêm bài phân bước, bài năm trước vốn CSH); `npx tsc -b` sạch; API thật: phân bước 2 bước khớp
  tính tay (dở dang 1,32 tr, BTP 5,48 tr, giá thành 7,18 tr; 62x về 0 theo vụ việc; 154 còn đúng dở dang bước 1); B09 không lập năm
  trước khi trước ngày bắt đầu; ảnh `C:/temp/uicheck/erp/u09-costing-step.png`; dọn dữ liệu, baseline 583.527.500 / 48 dòng khớp.

## 2026-12-08 — Claude — ERP: phần còn lại đợt 3 (ERP-DOT3-NEXT)
- Yêu cầu: "tiếp phần còn lại của đợt 3".
- Đã làm:
  - A. Rà công thức BCTC: B01 tách dự phòng theo loại (122 ← 2291, 137 ← 2293, 149 ← 2294, 254 ← 2292; 141 gồm 158);
    B03 gián tiếp dòng 11 trừ phần mua tài sản dài hạn chưa trả (`PC(331@211,212,213,217,241)`) → dòng 16 không còn nhận khoản này.
    Migration `011_provision_accounts.sql` thêm TK 2291–2294 (chỉ khi 229 chưa có con và chưa có số liệu).
  - B. Tài sản (`012_asset_operations.sql`): ghi tăng bằng liên kết chứng từ mua đã hạch toán (huỷ chỉ gỡ liên kết); đánh giá lại
    (chứng từ hệ thống DL, chênh lệch qua 412, khấu hao từ tháng đánh giá = GTCL mới / số tháng còn lại; bảng `asset_revaluations`);
    điều chuyển bộ phận / TK chi phí / vụ việc từ một tháng (`asset_transfers`, tháng trước vẫn theo cũ). Chỉ huỷ được lần gần nhất;
    khoá sửa nguyên giá/số tháng khi đã đánh giá lại, khoá sửa bộ phận/TK chi phí khi đã điều chuyển.
  - C. Giá thành (`013_costing_jobs.sql`: `voucher_lines.credit_job_split/credit_job_id`): theo vụ việc — chi phí ghi đúng vụ việc là
    trực tiếp, chi phí không vụ việc là chung, phân bổ theo 621 / 622 / tổng trực tiếp (bên Có giữ vụ việc gốc → 62x về 0 theo từng
    vụ việc); dở dang theo NVL trực tiếp; chia giá thành theo hệ số hoặc giá thành định mức; NK mang vụ việc. `PeriodEndRules.CostPools`,
    API `/costing/preview`; màn Tính giá thành xem trước do máy chủ tính.
  - D. B09: phần thuyết minh bằng lời I–IV, VI (gợi ý sẵn, lưu theo năm — `014_fs_note_texts.sql`, PUT `/reports/financial-notes/texts`);
    mục 8 thành bảng đối chiếu biến động vốn chủ sở hữu nhiều cột; xuất Excel/PDF theo bố cục mẫu (`FinancialNotesExport`).
  - E. Tờ khai 01/GTGT: `/tax/vat-return/xml` (chỉ đúng tháng/quý, cần MST) — `Domain/VatReturnXml.cs`; CHƯA đối chiếu XSD chính thức.
- Kiểm thử: `dotnet test` 115/115 (thêm CostingJobTests 5, FinancialNotesB09Tests 3, VatReturnXmlTests 3, AssetOperationsTests 3,
  2 bài BCTC); `npx tsc -b` sạch; script API thật t011 (giá thành vụ việc: chung 7,4 tr phân bổ 5,55/1,85 tr, dở dang NVL 1,17 tr,
  62x về 0 theo vụ việc; tài sản: liên kết, đánh giá lại 1,2 tr/tháng, điều chuyển đúng tháng; B09 Excel/PDF; XML khớp [28]);
  Playwright 8 ảnh `C:/temp/uicheck/erp/u0*.png`; dọn dữ liệu, baseline 583.527.500 / 48 dòng khớp.

## 2026-12-08 — Claude — ERP: ERP-DOT2-REST (chuyển kho mang lô, chi phí mua về sau cho hàng đã bán, giá trị trả lại hàng mua, HĐĐT USD)
- Yêu cầu: "tiếp phần còn lại ERP-DOT2-REST".
- Đã làm:
  - Migration `010_lots_and_late_costs.sql`: `trade_lines.sold_qty / expensed_cost`; view `lot_moves` (biến động số lượng theo lô × kho).
  - Chi phí mua về sau (CP): phần ứng với số hàng của dòng nhập đã xuất trước chứng từ CP hạch toán thẳng Nợ 632 (không còn phải
    chạy Tính lại giá vốn). Số đã xuất: đích danh = đã xuất của lô; FIFO = phần lớp đã tiêu hao; bình quân = phần vượt tồn hiện có.
    Lô/lớp FIFO chỉ rải phần chi phí vào kho cho các đơn vị còn lại (`TradeRules.LotLayers`) → tính lại tháng không cộng trùng.
    Ngày hạch toán CP không được trước ngày nhập của dòng nguồn. Tính lại giá vốn tháng dựng lại CP trước, rồi tới TM/HD/TL/XK/CK.
  - Trả lại hàng mua (TM): xuất kho theo giá nhập thực tế — đích danh theo lô, FIFO theo thứ tự nhập, bình quân có dòng gốc theo
    giá nhập dòng gốc (gồm chi phí mua phân bổ); chênh lệch với tiền được giảm nợ vào 632.
  - Chuyển kho (CK): hàng đích danh phải chọn lô, lô đi theo kho; hàng FIFO lấy giá các đơn vị kế tiếp trong hàng đợi.
    Kiểm tồn lô theo kho sau mỗi lần lưu / xoá / ghi sổ / bỏ ghi sổ (`EnsureLotBalances`). `/inventory/lots` trả tồn lô theo kho;
    ô chọn lô trên chứng từ chỉ hiện lô đang ở kho của dòng.
  - HĐĐT ngoại tệ: phát hành thử qua nhà cung cấp giả lập (sandbox) một hoá đơn USD — XML giữ cent (ThTien 361.65, TgTThue 36.17,
    TgTTTBSo 397.82), PDF tạo được.
- Kiểm thử: `dotnet test` 100/100 (thêm 3 bài: chi phí về sau vào giá vốn, lớp lô, chênh lệch trả lại hàng mua); `npx tsc -b` sạch;
  script API thật t010 đúng mọi số (FIFO 600.000/480.000 không đổi sau tính lại, CP 632 120.000, TM 632 10.000, kiểm lô theo kho
  chặn đúng); Playwright 3 ảnh; dọn dữ liệu (kể cả HĐĐT, thiết lập HĐĐT, MST tạm của đơn vị), baseline 583.527.500 / 48 dòng khớp.

## 2026-12-08 — Claude — ERP: hoàn tất đợt 2 (bảng giá, trả lại theo hoá đơn gốc, FIFO/đích danh, chi phí mua về sau, đơn hàng ngoại tệ)
- Yêu cầu: "tiếp phần còn lại của đợt 2" (ERP-DOT2-NEXT).
- Đã làm:
  - Migration `009_trade_completion.sql`: `price_lists` + `price_list_items` (theo khách/NCC, loại tiền, hiệu lực, bậc số lượng,
    CK %), `items.cost_method` (average/fifo/specific), `trade_lines.source_line_id / source_opening_id`,
    `trade_costs.vat_rate / vat_amount`, `orders.currency / exchange_rate`.
  - Bảng giá bán/mua (`/price-lists`, `/prices/lookup`): ưu tiên bảng riêng của đối tượng → bậc số lượng lớn nhất ≤ SL → hiệu lực
    mới nhất. HD/MH/đơn hàng tự điền giá khi chọn hàng, đổi SL, đổi khách; sửa tay thì thôi tự điền.
  - Trả lại theo chứng từ gốc: TL lấy dòng HD (giá vốn = đơn giá vốn dòng HD), TM lấy dòng MH; kiểm cùng đối tượng, không
    trả quá số còn lại. Chứng từ có dòng bị tham chiếu thì không sửa/xoá/bỏ ghi sổ được.
  - Giá xuất theo từng mặt hàng: bình quân (như cũ) / FIFO (lớp tồn toàn công ty theo ngày, chi phí mua về sau cộng vào lớp) /
    đích danh (chọn lô nhập MH/NK/TL hoặc tồn đầu; `/inventory/lots`). Tính lại giá vốn tháng áp đúng phương pháp.
  - Chứng từ mới CP "Chi phí mua hàng" (Mua hàng › Chi phí mua hàng): lấy dòng MH/NK đã có, nhập chi phí kèm thuế GTGT, phân
    bổ theo giá trị/số lượng → dòng kho chỉ giá trị; bút toán Nợ TK kho/Có 331, Nợ 1331/Có 331; lên bảng kê mua vào.
  - Đơn đặt hàng bằng ngoại tệ; lập hoá đơn từ đơn phải cùng loại tiền.
  - Hoá đơn điện tử ngoại tệ: XML và bản thể hiện PDF giữ 2 số lẻ (trước làm tròn số nguyên).
- Kiểm thử: `dotnet test` 97/97 (thêm TradeCompletionTests + 1 test XML ngoại tệ); `npx tsc -b` sạch; script API thật
  (bảng giá, FIFO + CP + tính lại, TL/TM theo gốc, đích danh, bảng kê, đơn USD) đúng số; Playwright 11 ảnh; dọn dữ liệu, so
  baseline sổ cái 583.527.500 / 48 dòng khớp.

## 2026-12-08 — Claude — ERP: mua bán kho ngoại tệ (HD/TL/MH/TM bằng ngoại tệ, phân bổ chi phí mua, đánh giá chênh lệch tỷ giá)
- Yêu cầu: "tiếp đợt mua bán kho ngoại tệ" (phần ERP-DOT2-NEXT).
- Đã làm:
  - Migration `008_trade_fx.sql`: `trade_lines.net_vnd / vat_vnd / extra_cost` (điền lại cho dữ liệu cũ), `vouchers.cost_method`,
    bảng `trade_costs` (chi phí mua của chứng từ MH).
  - Hoá đơn bán, hàng bán trả lại, hoá đơn mua, trả lại hàng mua lập được bằng ngoại tệ: tiền dòng theo số lẻ của loại tiền,
    quy đổi VND từng dòng (thành tiền sau CK, thuế làm tròn riêng). Phiếu nhập/xuất/chuyển kho chỉ VND. Giá trị kho, giá vốn
    luôn VND; bút toán phía công nợ/doanh thu/thuế mang nguyên tệ, giá vốn và chi phí mua không có nguyên tệ.
  - Chi phí mua (vận chuyển, thuế nhập khẩu…) trên MH: tối đa 50 dòng, VND, TK Có + đối tượng riêng; phân bổ theo giá trị hoặc
    số lượng vào các dòng hàng tồn kho (dòng cuối nhận phần lẻ) → `extra_cost`, cộng vào giá nhập; bút toán Nợ TK kho / Có TK chi phí.
  - Ghi sổ: dòng không có nguyên tệ trong chứng từ ngoại tệ ghi `ledger_entries.currency = 'VND'` (lỗi tìm ra khi thử thật:
    cước VND của nhà cung cấp dịch vụ bị coi là chênh lệch đã thực hiện).
  - Việc cuối kỳ mới "Đánh giá chênh lệch tỷ giá" (chứng từ TG, trước Khấu trừ thuế): số dư ngoại tệ TK tiền, phải thu, phải trả,
    tạm ứng, vay… theo đối tượng × loại tiền, tỷ giá gần nhất đến cuối tháng; lãi 515, lỗ 635; nguyên tệ đã hết mà còn dư VND là
    chênh lệch đã thực hiện; nhắc loại tiền thiếu tỷ giá. Dòng sổ của TG gắn loại tiền nhóm để lần sau tính đúng; chạy lại không cộng dồn.
  - B03 dòng 61 = chênh lệch đánh giá lại tiền (đối ứng giả "#FX" cho chứng từ TG); B03 gián tiếp dòng 04 = −61, dòng 05 cộng
    lại phần 515 của TG.
  - Bảng kê hàng hoá, trợ lý AI, bảng kê thuế dùng `net_vnd / vat_vnd`; danh sách chứng từ: cột tiền luôn VND + cột Tiền, Nguyên tệ.
  - Web: TradeEditor chọn loại tiền + tỷ giá (tự lấy tỷ giá theo ngày), tiền dòng theo số lẻ nguyên tệ, quy đổi VND; khung
    "Chi phí mua phân bổ vào giá nhập" ở hoá đơn mua; danh sách + dòng chi tiết hiện nguyên tệ/VND/chi phí phân bổ; Thu/Trả tiền
    từ hoá đơn ngoại tệ điền đúng loại tiền và số nguyên tệ; bước "Đánh giá chênh lệch tỷ giá" ở Thực hiện cuối kỳ.
- Kiểm:
  - `dotnet test` 90/90 (thêm 8 bài TradeFxTests: làm tròn 2 số lẻ + quy đổi, bút toán nguyên tệ, phân bổ theo giá trị/số lượng,
    chặn khi không có dòng hàng, đánh giá lãi/lỗ/đã thực hiện/thiếu tỷ giá, B03 dòng 61 cả hai phương pháp); `npx tsc -b` sạch.
  - Thử thật trên API (CSDL erp_dev): MH 4.350 USD tỷ giá 25.000 + cước 1.000.001 (NCC002) + thuế NK 400.000 → phân bổ
    350.000 / 1.050.001; HD 331,1 USD tỷ giá 25.200 = 8.343.720; thu 331,1 USD tỷ giá 25.300; tỷ giá cuối tháng 25.500 →
    TG: Nợ 1122/Có 515 66.220, Nợ 131/Có 515 33.110 (đã thực hiện), Nợ 635/Có 331 2.175.000; chạy lại cùng số; B03 và B03I
    cân, dòng 61 = 66.220. Chặn: NK ngoại tệ, chi phí mua ngoài MH, thiếu tỷ giá. Dọn dữ liệu về đúng mốc (sổ 583.527.500, 48 dòng).
  - Ảnh Playwright `C:/temp/uicheck/erp/r01..r03*.png`, không lỗi console.
- Còn lại (TODO ERP-DOT2-NEXT): bảng giá theo khách/số lượng; giá vốn hàng trả lại theo hoá đơn gốc; FIFO/đích danh;
  hoá đơn điện tử ngoại tệ chưa thử lại với dữ liệu mới.

## 2026-12-08 — Claude — ERP: hoàn thiện kế toán (B03 gián tiếp, B09, 4212→4211, TSCĐ ghi tăng/giảm, khấu hao theo ngày, thuế suất dòng thuế ghi tay)
- Yêu cầu: "tiếp vụ ERP" → người dùng chọn "Hoàn thiện kế toán" (phần còn lại của ERP-DOT3-NEXT).
- Đã làm:
  - Migration `007_accounting_completion.sql`: `fixed_assets.prorate_by_day / increase_voucher_id / disposal_voucher_id`,
    `voucher_lines.vat_rate / vat_base`.
  - Khấu hao theo ngày (tuỳ tài sản; TSCĐ mới mặc định bật): `PeriodEndRules.DepreciationForMonth` — tháng bắt đầu tính từ
    ngày bắt đầu, tháng ghi giảm tính đến hết ngày trước ngày ghi giảm. Tài sản cũ giữ trọn tháng (không đổi số đã ghi sổ).
  - Chứng từ hệ thống mới TS (ghi tăng), GG (ghi giảm), LN (kết chuyển lợi nhuận năm trước). `AssetService`:
    ghi tăng Nợ TK nguyên giá (+ Nợ 1332/1331 thuế có thuế suất, lên bảng kê mua vào) / Có TK đối ứng; ghi giảm Nợ 214
    hao mòn luỹ kế + Nợ 811 (hoặc TK chọn) giá trị còn lại / Có TK nguyên giá; CCDC: Nợ TK chi phí phần chưa phân bổ / Có 242.
    Ghi giảm đòi đã trích đủ các tháng trước, chưa trích tháng ghi giảm trở đi; khấu hao những ngày của tháng ghi giảm được
    tính sẵn và chạy KH tháng đó ra đúng số. Khoá sửa nguyên giá / ngày ghi giảm… khi đã có chứng từ; xoá tài sản phải huỷ
    chứng từ trước.
  - Kết chuyển 4212 → 4211: việc cuối kỳ "retained" chỉ ở tháng 01, chứng từ LN ngày 01/01, số dư 4212 ngày 31/12 năm trước;
    nhắc nếu năm trước còn TK 5–9 chưa kết chuyển (bỏ 62x).
  - B03 gián tiếp (`FinancialReports.CashFlowIndirect`, mã B03I): hàm mới BD() (biến động số dư) và CASHOTHER(); đầu tư /
    tài chính / lãi vay / thuế TNDN đã trả theo phát sinh TK tiền; dòng 16 nhận phần chưa giải thích được nên tiền cuối kỳ
    luôn khớp sổ, kèm cảnh báo khi khác 0. Chi phí SX chưa tính giá thành (62x) vào dòng 10.
  - B09 thuyết minh (`Domain/FinancialNotes.cs`, `GET /reports/financial-notes`): 11 bảng — tiền, phải thu/phải trả theo đối
    tượng (10 lớn nhất + gộp), hàng tồn kho, tăng giảm TSCĐ, thuế, vay, vốn chủ sở hữu, doanh thu, giá vốn & chi phí,
    chi phí theo yếu tố.
  - Thuế suất + giá trị chưa thuế ở dòng thuế GTGT ghi tay (Nợ 133 / Có 3331): kiểm 0/5/8/10, quy đổi VND; bảng kê và tờ khai
    dùng số này; cảnh báo gọi tên chứng từ còn thiếu.
  - Web: màn B03 gián tiếp, B09 (có In); bước "Kết chuyển lợi nhuận năm trước" ở Thực hiện cuối kỳ tháng 01; nút Ghi tăng /
    Ghi giảm / Huỷ trên danh mục TSCĐ, CCDC (`screens/period/AssetActions.tsx`, `CatalogSpec.toolbar`); ô Thuế suất / Giá trị
    chưa thuế dưới dòng thuế trong chứng từ.
- Kiểm:
  - `dotnet test` 82/82 (thêm 11 bài AccountingCompletionTests: khấu hao trọn tháng/theo ngày, về đúng 0; 4212→4211;
    B03 gián tiếp khớp B02 và khớp phương pháp trực tiếp, nghiệp vụ phi tiền tệ vào dòng 16; B09 TSCĐ / công nợ / doanh thu /
    yếu tố; thuế suất dòng thuế).
  - API thật (55700): LN27010001 Nợ 4212/Có 4211 57,9tr sau KC 12/2026, B01 cân; TSCĐ thử 31tr/10 tháng từ 11/01: KH 2,1tr →
    3,1tr, ghi giảm 16/03: hao mòn 6,7tr / còn lại 24,3tr, KH tháng 3 đúng 1,5tr; các chặn (ghi tăng thiếu đối tượng, ghi tăng
    lại, sửa/xoá chứng từ TS qua /vouchers, đổi nguyên giá, ghi giảm khi đã trích tháng sau, huỷ ghi giảm khi đã trích tháng
    ghi giảm, xoá tài sản có chứng từ); B03, B03I khớp tiền; B09 đủ 11 bảng; PC thuế 8% lên bảng kê đúng.
  - Sửa trong lúc kiểm: ngày trong thông báo ra "02-2026" (định dạng theo văn hoá máy) → InvariantCulture; ghi chú 4212 coi
    621 là "chưa kết chuyển lãi lỗ" → bỏ 62x.
  - `npx tsc -b`, `vite build` sạch; Playwright 8 ảnh (B03I, B09, cuối kỳ tháng 01, tài sản + 2 hộp thoại, phiếu chi có dòng
    thuế) — chỉ 1 lỗi 400 là chặn ghi giảm TS002 đúng thiết kế. Dữ liệu thử đã dọn: sổ cái 583.527.500 / 48 dòng như trước.

## 2026-12-07 — Claude — ERP: kết xuất PDF phía máy chủ (khép đợt 4b)
- Yêu cầu: "Tiếp nhé" — phần còn lại của đợt 4b theo kế hoạch là kết xuất PDF phía máy chủ.
- Đã làm:
  - `Infrastructure/Pdf.cs`: PDF bảng dữ liệu dùng chung yêu cầu với Excel (`POST /api/export/pdf`): tên đơn vị, tiêu đề,
    dòng phụ, đầu cột lặp lại mỗi trang, dòng tổng, chân trang "In lúc … · n dòng · Trang x/y"; bảng rộng tự in khổ
    ngang và co cột cho vừa trang (cỡ chữ 6,5–8,5). Giới hạn 60 cột, 10.000 dòng (hơn thì dùng Excel).
  - Font Roboto (Apache 2.0) nhúng trong dll (`Fonts/`, kèm LICENSE) — PDF đúng tiếng Việt cả trên máy chủ Linux.
  - `Domain/EInvoicePdf.cs` + `GET /api/einvoices/{id}/pdf`: bản thể hiện hoá đơn dựng từ CHÍNH XML đã lưu (người bán,
    ký hiệu/số, người mua, hàng hoá, tổng theo thuế suất, bằng chữ, mã CQT, mã tra cứu); chữ chìm "BẢN NHÁP",
    "BẢN THỬ – KHÔNG CÓ GIÁ TRỊ PHÁP LÝ", "ĐÃ HUỶ".
  - Web: mọi lưới thêm nút và mục chuột phải "Xuất PDF"; màn Hoá đơn điện tử thêm nút PDF, mục "Tải bản thể hiện PDF",
    nút Tải PDF trong hộp chi tiết.
- Bản quyền: PDFsharp/MigraDoc **6.5.0 đã chuyển sang AGPL-3.0** (gói tự kiểm "license" và ném lỗi khi chạy). Đã ghim
  cứng `[6.2.4]` — bản MIT cuối cùng — kèm chú thích trong csproj. Không nâng nếu chưa mua giấy phép thương mại.
- Kiểm:
  - `dotnet test` 71/71 (thêm 7 bài PdfExportTests, đọc lại PDF bằng PdfPig: chữ tiếng Việt, định dạng tiền/ngày,
    dòng tổng, khổ ngang + nhiều trang lặp đầu cột, chặn quá cột/dòng, hoá đơn đủ nội dung, chữ chìm từng trạng thái).
  - API thật: PDF CĐPS (khổ ngang, tổng khớp sổ), quá 60 cột → 400, PDF hoá đơn nháp và đã phát hành, id lạ → 404.
    Xem ảnh dựng từ PDF (pypdfium2). Web: tải PDF từ lưới và từ menu hoá đơn, không lỗi console/HTTP.
  - Sửa trong lúc kiểm: ngày ở chân trang ra "07-12-2026" (dấu "/" trong định dạng bị thay theo văn hoá máy) → định
    dạng cố định + thêm khẳng định vào test; MigraDoc làm khổ ngang bằng /Rotate (MediaBox vẫn dọc) → đặt thẳng kích
    thước trang.
  - Đã dọn dữ liệu thử; CĐPS không đổi.

## 2026-12-07 — Claude — ERP đợt 4b (Hoá đơn điện tử dựng khung, trợ lý AI tra cứu số liệu)
- Yêu cầu: "Tiếp nhé" sau đợt 4a. Hoá đơn điện tử theo lựa chọn "dựng khung, chưa nối" (không gọi nhà cung cấp thật).
- Đã làm:
  - Migration `006_einvoice_ai.sql`: `einvoice_settings` (một dòng / đơn vị; mật khẩu chỉ lưu TÊN biến môi trường),
    `einvoices` (draft/sent/issued/accepted/error/cancelled; một bản còn hiệu lực / chứng từ; số duy nhất theo
    mẫu + ký hiệu), `einvoice_events`, `ai_conversations`, `ai_messages` (khối nội dung gốc dạng jsonb).
  - `Domain/EInvoice.cs`: kiểm tra hoá đơn (gom đủ lỗi: ký hiệu, năm, MST, địa chỉ, dòng hàng…), dựng XML theo cấu trúc
    HDon/DLHDon/TTChung/NDHDon/TToan, tổng theo thuế suất, số tiền bằng chữ (`VnWords`), SHA-256;
    lớp `IEInvoiceProvider` với `none` (chưa chọn) và `sandbox` (giả lập, chỉ môi trường thử).
  - `EInvoiceEndpoints`: cấu hình (quản trị), danh sách HD kèm trạng thái HĐĐT, lập XML, phát hành (khoá advisory,
    số kế tiếp, ghi ký hiệu/số/ngày vào chứng từ), cập nhật trạng thái, huỷ (bắt buộc lý do), tải XML, nhật ký.
    Chứng từ đã phát hành không sửa / bỏ ghi sổ / xoá được (`EnsureVoucherEditable` gọi trong TradeService).
  - Trợ lý AI (`AssistantTools.cs`, `AssistantEndpoints.cs`): Claude Opus 5.5 qua gói `Anthropic` 13.1.0,
    vòng gọi công cụ chạy trên máy chủ ERP (Messages API) với 9 công cụ CHỈ ĐỌC (tài khoản, phát sinh tháng,
    kết quả kinh doanh, công nợ, doanh số, tồn kho, chứng từ, lãi lỗ dự án) — giao dịch read-only, timeout 15s,
    kiểm tham số; bật server-side fallbacks; tối đa 10 vòng; lưu hội thoại; mỗi người một yêu cầu cùng lúc.
  - Quyền mới `einvoice.issue`, `ai.use`.
  - Web: `screens/einvoice` (Hoá đơn điện tử, Cấu hình hoá đơn điện tử ở module Bán hàng),
    `screens/assistant` (module mới Trợ lý AI › Hỏi đáp số liệu: danh sách hội thoại, markdown tối giản an toàn,
    vết tra cứu, báo khi chưa cấu hình khoá). Hộp xác nhận phát hành cảnh báo khi ngày chứng từ khác ngày lập hoá đơn.
- Kiểm:
  - `dotnet test` 64/64 (thêm 11 bài EInvoiceAssistantTests: XML + tổng theo thuế suất + bằng chữ, gom lỗi kiểm tra,
    đọc số tiếng Việt, giả lập cấp số / mã CQT, chặn tham số công cụ sai, lược đồ công cụ).
  - API thật: thiếu MST đơn vị → 400; HD nháp → 400; lập lại giữ id; phát hành → số 1; phát hành lại / lập lại → 409;
    bỏ ghi sổ / xoá HD đã phát hành → 409; huỷ thiếu lý do → 400; xoá HD có HĐĐT đã huỷ → 409; phát hành lại → số 2.
  - Trợ lý với máy giả lập Messages API (cổng 5199, không tốn tiền): thinking + 3 tool_use song song, khối gửi lại
    nguyên chữ ký, lỗi công cụ trả `is_error`, hỏi tiếp cùng hội thoại, từ chối (refusal), hội thoại người khác 404,
    xoá; header beta fallback, effort medium, đủ 9 công cụ. CHƯA gọi Claude thật (máy dev không có khoá).
  - `npx tsc -b`, `vite build` sạch; Playwright 10 ảnh không lỗi console/HTTP.
  - Sửa trong lúc kiểm: hộp Phát hành từng lập XML nháp trước khi hỏi (bấm Huỷ vẫn để lại nháp) → lập sau khi đồng ý;
    `useEffect` trả giá trị của `scrollIntoView`; trợ lý kiểm "đã cấu hình" trước khi kiểm câu hỏi rỗng.
  - SỰ CỐ: script thử đầu tiên chạy tiếp sau bước lỗi và xoá chứng từ mẫu HD26010001 → đã lập lại đúng số, ngày,
    dòng hàng, số hoá đơn; CĐPS khớp trước/sau (đầu kỳ 2.200.000.000, PS 583.527.500, cuối kỳ 2.255.612.500).
    Script thử sau đó dừng ngay khi mã trạng thái không như mong đợi.
  - Đã dọn dữ liệu thử (HĐĐT, cấu hình, hội thoại, MST tạm của đơn vị); CĐPS không đổi.
- Chưa làm: nối nhà cung cấp thật, hoá đơn điều chỉnh / thay thế, ký số, PDF hoá đơn, thử trợ lý bằng khoá thật.

## 2026-12-07 — Claude — ERP đợt 4a (Dự án + ngân sách, CRM, hạch toán lương từ HRM, xuất Excel máy chủ)
- Yêu cầu: "đợt 4". Người dùng chốt chia 4a/4b; hoá đơn điện tử chỉ dựng khung, chưa nối nhà cung cấp (để 4b
  cùng trợ lý AI tra cứu số liệu).
- Đã làm:
  - Migration `005_projects_crm_payroll.sql`: mở rộng `jobs` (khách hàng, phụ trách, giá trị HĐ, trạng thái);
    `budgets` + `budget_lines` (12 tháng); `crm_opportunities`, `crm_activities`; `payroll_mappings`,
    `payroll_batches`, `payroll_batch_lines`; `api_keys`.
  - Chứng từ hệ thống mới **LG** (hạch toán tiền lương). 3 mã quyền mới: `budget.edit`, `crm.view`, `crm.edit`.
  - `Domain/Payroll.cs`: chuẩn hoá bảng tổng hợp lương theo bộ phận và sinh bút toán (chi phí / 3341, trích
    BH-KPCĐ phần NLĐ và DN, thuế TNCN 3335, khấu trừ khác 3388); `BudgetRules` (dấu thực hiện theo loại TK).
  - `PayrollEndpoints`: bộ phận → TK chi phí, bảng lương theo tháng (nhập tay / đọc Excel / HRM gửi), tệp mẫu,
    khoá API (`X-Api-Key`, lưu SHA-256) cho `POST /api/integrations/payroll`.
  - `ProjectBudgetEndpoints`: lãi lỗ theo dự án (doanh thu 511/515/711, chi phí 62x/63x/64x/811 gắn vụ việc),
    chi tiết dự án, ngân sách (một bản đang dùng / năm, gợi ý từ thực hiện năm trước), so sánh ngân sách – thực hiện.
  - `CrmEndpoints`: cơ hội bán hàng theo giai đoạn, hoạt động chăm sóc, tạo khách hàng từ cơ hội, gắn đơn đặt hàng
    (→ thành công), tổng quan.
  - `Infrastructure/Excel.cs` (ClosedXML, MIT) + `POST /api/export/xlsx`: lưới nào cũng có nút Xuất Excel (.xlsx)
    gửi đúng dòng đang lọc; chặn chèn công thức (ô văn bản mở đầu = + - @ gắn quote prefix).
  - Web: module mới Tiền lương, Khách hàng (CRM); bỏ "sắp có" ở Dự án. 11 màn mới (`screens/project`,
    `screens/crm`, `screens/payroll`, `sys/api-keys`); danh mục dự án thêm khách hàng/phụ trách/giá trị/trạng thái;
    cơ hội → "Lập đơn đặt hàng" mở màn đơn hàng điền sẵn và tự gắn đơn vào cơ hội khi lưu.
- Kiểm:
  - `dotnet test` 53/53 (thêm 9 bài PayrollBudgetTests: cân bút toán lương, từ chối bộ phận chưa gắn TK / thực lĩnh
    lệch / trùng bộ phận, dấu thực hiện ngân sách, Excel đọc lại tệp mẫu, chặn chèn công thức).
  - API thật (55700): dự án DA-TEST doanh thu 50tr / chi phí 12tr; so sánh ngân sách Q1 đúng; CRM đủ luồng, tạo KH;
    lương: tệp mẫu → đọc → LG 20 dòng, nhận lại thay chứng từ cũ, bộ phận chưa gắn TK bị từ chối, `/vouchers`
    không xoá được LG; khoá API đúng 200 / sai 401; xlsx đúng header; CĐPS vẫn cân.
  - Sửa trong lúc kiểm: `decimal.Round(x, -3)` ném lỗi ở gợi ý ngân sách; quote prefix Excel phải dùng
    `IncludeQuotePrefix`.
  - `npx tsc -b` sạch; `vite build` OK; Playwright chụp 16 màn + 4 hộp thoại, không lỗi console/HTTP.
    Dữ liệu thử đã dọn (CĐPS cân, 0 bảng lương / cơ hội / ngân sách / khoá).

## 2026-12-07 — Claude — ERP đợt 3 (Báo cáo tài chính, cuối kỳ, thuế, tài sản, giá thành)
- Yêu cầu: "đợt 3" theo docs/KE_HOACH_ERP.md.
- Đã làm:
  - Migration `004_period_end.sql`: fixed_assets, period_jobs, depreciation_lines.
  - 5 loại chứng từ hệ thống: KH, PB, GT, KT, KC. `/vouchers` và `/trade-vouchers` không sửa/xoá được chứng từ cuối kỳ.
  - `PeriodEndService`: khấu hao, phân bổ, khấu trừ thuế, kết chuyển lãi lỗ, giá thành giản đơn
    (GT + phiếu NK thành phẩm). Có xem trước, chạy lại, huỷ; báo "cần chạy lại" khi bút toán dự kiến đổi.
  - Báo cáo tài chính B01/B02/B03 theo công thức chỉ tiêu (`Domain/FinancialReports.cs`), kèm cột so sánh và
    các kiểm tra 270 = 440, tiền cuối kỳ = sổ, TK chưa vào chỉ tiêu.
  - Bảng kê GTGT bán ra/mua vào, tờ khai 01/GTGT nháp đối chiếu sổ.
  - Danh mục TSCĐ/CCDC và bảng tính khấu hao năm.
  - Web: 16 màn mới, bỏ "sắp có" ở Giá thành / Tài sản / Thuế.
  - Seed 2 TSCĐ khớp số dư đầu kỳ 2112/2141.
- Kiểm:
  - `dotnet test` 44/44 (thêm 12 bài PeriodEndTests; bắt và sửa 3 lỗi: khấu hao sót lẻ tháng cuối,
    tờ khai sập khi có hàng không chịu thuế, B02 sập khi có phát sinh tiền).
  - API thật: KH/PB T1–T2, chặn chạy lại tháng trước khi đã có tháng sau; KT; KC đúng lãi; trạng thái cần chạy lại
    bật/tắt theo số liệu; B01 cân 270 = 440; B02 lãi khớp KC; B03 tiền cuối kỳ khớp sổ; tờ khai [28]/[25] khớp sổ
    3331/133; giá thành Z = 6tr chia theo hệ số, phiếu NK giá thành bị chặn xoá ở màn kho.
  - Sửa 2 lỗi nhóm số dư theo đối tượng ở TK không theo dõi đối tượng (cảnh báo sai, chỉ tiêu 153 lệch).
  - `npx tsc -b` sạch; `vite build` OK; Playwright chụp 12 màn, không lỗi console/HTTP. Dữ liệu thử đã dọn.

## 2026-12-07 — Claude — ERP đợt 2 (Bán hàng, Mua hàng, Tồn kho)
- Yêu cầu: "đợt 2" theo docs/KE_HOACH_ERP.md.
- Đã làm: migration `003_trade.sql` (mặt hàng, nhóm hàng, kho, tồn đầu kỳ, đơn hàng SO/PO, dòng hàng,
  biến động kho); 7 loại chứng từ HD/TL/MH/TM/NK/XK/CK tự sinh bút toán vào lõi kế toán; giá vốn bình
  quân tức thời khi ghi sổ + tính lại bình quân cuối tháng; chặn tồn âm theo kho; báo cáo nhập xuất tồn,
  thẻ kho, sổ chi tiết bán hàng (lãi gộp), bảng kê mua vào; web 21 màn mới; dữ liệu mẫu hàng hoá.
- Kiểm: `dotnet test` 32/32 (thêm 15 bài TradeRulesTests); `npx tsc -b` sạch (39 tệp); `vite build` OK;
  API thật trên Postgres 55700: số liệu mẫu khớp tính tay (bình quân BAN01 2.225.000, giá vốn HD 44.250.000),
  sổ cái cân, CĐPS cân, xuất vượt tồn / xoá MH làm âm kho / bỏ ghi sổ CK đều bị chặn, /vouchers không sửa được
  chứng từ hàng hoá, tính giá T1–T3 OK, tồn đầu kỳ khớp TK 1561; Playwright chụp 12 màn + luồng
  đơn hàng → hoá đơn → phiếu thu, không lỗi console/HTTP (dữ liệu thử đã xoá).

## 2026-12-07 — Claude — Dựng ERP đợt 1 (lõi kế toán)
- Yêu cầu: làm phần mềm ERP theo các tính năng trong bộ ảnh tham khảo người dùng cung cấp; công nghệ
  và font giống HRM; CSDL PostgreSQL. Người dùng chốt: repo riêng, làm lõi kế toán trước, CSDL riêng.
- Đã làm: API (migration, xác thực, đa đơn vị, danh mục, chứng từ, sổ sách, báo cáo), web (khung
  menu phân hệ + Ctrl+K, lưới dùng chung, 27 màn), 17 unit test.
- Kiểm: `dotnet test` 17/17; `npx tsc -b` sạch; `vite build` OK; chạy API thật trên Postgres 55700:
  cân đối phát sinh cân 3 cặp cột, ngoại tệ quy đổi, khoá sổ chặn xoá, phân quyền 403, chặn dò mật khẩu 429;
  Playwright chụp 15 màn + luồng lập phiếu thu → sổ quỹ, không lỗi console/HTTP.
