# LÀM TIẾP — bàn giao cho phiên làm việc mới

Tài liệu này gom mọi thứ cần để mở riêng thư mục `D:\Aplication\LotusAccounting` và làm tiếp Scarlet Sails ERP,
không cần tới repo HRM (`D:\Aplication\Lotus-System`). Đọc kèm: AGENTS.md, PROJECT_MEMORY.md (kiến trúc, nghiệp vụ),
TODO_AI.md (việc còn), TASK_LOG.md / CHANGELOG.md (lịch sử), docs/KE_HOACH_ERP.md (lộ trình).

## 1. Quy tắc người dùng đã chốt

- Trả lời người dùng bằng **tiếng Việt** (kể cả báo cáo cuối).
- Người dùng giao "làm tiếp" → tự làm trọn, không hỏi lại; chỉ hỏi khi thật sự cần người dùng quyết.
- Mỗi tính năng **một commit**; **không tự push** — chỉ push khi người dùng cho phép (10/12/2026 người dùng đã push nhánh `erp-dot1-4` lên `origin`,
  đến commit eadd8a5; các commit sau chưa push; `main` chưa có commit).
- Không ghi tên phần mềm / đơn vị dùng làm tham khảo vào repo, tài liệu, commit; khi nói chuyện gọi chung "phần mềm kế toán phổ biến".
  Ảnh tham khảo menu ở `D:\Aplication\ERP` (chỉ xem, không chép tên).
- Không viết cứng bí mật (chuỗi kết nối production, Jwt:Key, khoá API).
- Đổi CSDL chỉ bằng tệp mới `src/ScarletSails.Erp.Api/Sql/NNN_ten.sql` — **kế tiếp: 149**. Không sửa tệp đã commit.
- Sau mỗi việc cập nhật: TASK_LOG.md, CHANGELOG.md, TODO_AI.md, PROJECT_MEMORY.md, docs/KE_HOACH_ERP.md.
- TNDN tạm nộp quý: **80%** (10/12, người dùng giao tự quyết — tham số `cit_prepay_min_percent`, 087).
- Việc ERP chỉ làm và ghi log ở repo này; repo HRM chỉ chứa phần HRM gửi lương / chi phí sang ERP.

## 2. Môi trường dev (máy hiện tại)

| Thành phần | Cách chạy |
|---|---|
| Postgres 17 | Cụm riêng `C:/temp/erp-pg`, cổng **55700**, CSDL `erp_dev`, user `postgres` (trust). Bật: `"C:/Program Files/PostgreSQL/17/bin/pg_ctl" -D C:/temp/erp-pg -l C:/temp/erp-pg/server.log -o "-p 55700" start` (chạy nền — pipe output là treo lệnh). Chờ `pg_isready -h localhost -p 55700` rồi mới chạy API. |
| API .NET 10 | `ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5190 dotnet run --project src/ScarletSails.Erp.Api --no-launch-profile` — migration tự chạy khi khởi động. Kiểm sống: `GET http://localhost:5190/health` (không phải `/api/health`). |
| Cấu hình dev | `src/ScarletSails.Erp.Api/appsettings.Development.json` không nằm trong git — máy mới chép từ `appsettings.Development.example.json`. |
| Web React | `cd web && npm run dev` → http://localhost:5180 (proxy `/api` sang 5190). |
| Đăng nhập dev | `admin` / `Admin@123` |

Lưu ý:
- Nếu Postgres được bật bằng một tác vụ nền của công cụ AI, dừng tác vụ đó là **tắt luôn Postgres**.
- API khởi động lúc Postgres đang "starting up" sẽ thoát → chờ pg_isready.
- Build / test khi API đang chạy bị khoá dll → dừng API, test, rồi chạy lại API.
- Máy chặn `powershell -ExecutionPolicy Bypass` → chạy tay từng bước build. GNU tar trong Git Bash cần `--force-local` với đường dẫn `C:`.

## 3. Kiểm thử

1. Đơn vị: `dotnet test tests/ScarletSails.Erp.Tests` — hiện **812/812**. AdvanceTests.Settlement_pdf_shows_sections từng hỏng thất thường ở lần chạy đầu sau
   build (đo chữ PDF khi nạp font song song); đã thêm `PdfWarmUp` để giảm — nếu còn gặp, chạy lại là đạt.
2. Web: `cd web && npx tsc -b`.
3. Kịch bản chạy trên dữ liệu thật: `tests/live/tNNN.py run` rồi `tests/live/tNNN.py clean` (Python 3 + `openpyxl`; vài kịch bản cần `pypdf`).
   - Mỗi kịch bản tạo một đơn vị thử riêng (mã `TNNN`), dừng ngay ở kiểm tra sai (`BAD …`), ghi trạng thái vào `tests/live/stateNNN.json`
     để `clean` xoá đúng thứ đã tạo. Luôn `clean` trước khi chạy kịch bản khác (bảng dùng chung: currencies, exchange_rates, users, roles).
   - Dữ liệu mốc sau khi dọn: `1 583527500.00/48 7 1` (số đơn vị · tổng Nợ / số dòng sổ cái · số mặt hàng · số tỷ giá).
   - Kịch bản gửi thư cần máy nhận thư giả `python tests/live/smtp_sink.py <thư mục> <cổng>` — TẠO THƯ MỤC TRƯỚC (bước clean xoá đi): t014 / t015 `smtp` 2525
     (t014 thêm biến ERP_TEST_SMTP_PW=<bất kỳ> khi chạy API), t022 / t027 `smtp22` 2526, t070 `mail070` 2527, t071 `mail071` 2528 (bước job nền chỉ thử 5–12 giờ),
     t083 `mail083` 2527, t094 `mail094` 2594. t017, t021, t023 cần API HRM chạy.
   - t017 / t021 / t023 thử liên thông HRM → ERP (gửi lương, chi phí nhân sự): cần thêm CSDL HRM nháp `lotus_erplink_test` cổng 55452
     và API HRM bản có tính năng "Gửi sang ERP" — chỉ chạy khi làm phần liên thông.
   - Kịch bản gần nhất: t191 (vị trí kho 148; `t191.py ui` + ui/erp-191-shot.js trước clean — ảnh lập phiếu xuất / điều chuyển thật, chụp lại thì clean + ui); t190 (MRP 147; `t190.py ui` + ui/erp-190-shot.js trước clean — kịch bản ảnh lập đơn / lệnh thật, chụp lại thì clean + ui); t189 (dịch vụ sau bán 146; `t189.py ui` + ui/erp-189-shot.js trước clean); t188 (hoa hồng 145; `t188.py ui` + ui/erp-188-shot.js trước clean); t187 (serial, bảo hành 144; `t187.py ui` + ui/erp-187-shot.js trước clean); t186 (lãi lỗ theo mã thống kê — báo cáo; `t186.py ui` + ui/erp-186-shot.js trước clean); t185 (doanh thu chưa thực hiện 143 + bước cuối kỳ deferred-revenue; `t185.py ui` + ui/erp-185-shot.js trước clean); t184 (đề nghị mua → báo giá NCC → đơn mua 142; tạo người dùng / vai trò thử duyệt; `t184.py ui` + ui/erp-184-shot.js trước clean); t183 (phiếu giao hàng 141; `t183.py ui` + ui/erp-183-shot.js trước clean); t182 (đơn vị quy đổi 140; `t182.py ui` + ui/erp-182-shot.js trước clean); t181 (thông tin hỗ trợ 136 / 137 — bảng dùng chung, mặc định 1900 6868: run tự khôi phục; `t181.py ui` → ui/erp-181-shot.js → `t181.py clean`); ui/erp-181-shot.js (footer — đơn vị 1, chỉ đọc); t180 (vay dài hạn B01 / B09; run, clean); t179 (phân tích tài chính 135; `t179.py ui` + ui/erp-179-shot.js trước clean); t178 (giá thành định mức 134; `t178.py ui` + ui/erp-178-shot.js trước clean); t177 (quản lý hoá đơn điện tử: ký hiệu 130, tờ khai 01/ĐKTĐ 131, thông báo 04/SS 132, hoá đơn cần xử lý / lịch sử truyền nhận, email gửi hoá đơn 133 — bước 7 gửi thật cần SMTP_SINK=1 + `python -I tests/live/smtp_sink.py C:/temp/smtp177 2525`; `t177.py ui` + ui/erp-177-shot.js trước clean); t176 (giá thành theo đơn hàng 129 + gợi ý phương pháp; `t176.py ui` + ui/erp-176-shot.js trước clean); t175 (dở dang đầu kỳ theo đối tượng 128; `t175.py ui` + ui/erp-175-shot.js trước clean); t174 (NCC có rủi ro 127; `t174.py ui` + ui/erp-174-shot.js trước clean; dùng ngày hôm nay − 20 cho việc cần làm); t173 (khai thuế 126; `t173.py ui` + ui/erp-173-shot.js trước clean); t172 (lương chi tiết nhân viên, khấu trừ thuế TNCN 125; `t172.py ui` + ui/erp-172-shot.js trước clean, cần ghi C:/temp/uicheck/luong172.xlsx); t171 (khai báo TSCĐ đầu kỳ + chuyển thuê tài chính 124; `t171.py ui` + ui/erp-171-shot.js trước clean); t170 (hoá đơn điện tử gộp 123; `t170.py ui` + ui/erp-170-shot.js trước clean); t169 (CCDC theo số lượng 122; `t169.py ui` + ui/erp-169-shot.js trước clean); t168 (điều chỉnh CCDC; + ui/erp-168-shot.js trước clean); t167 (thêm dự báo, khế ước cho vay USD — thêm / xoá tỷ giá USD 01/10, 31/10/2026) (khế ước cho vay 121; + ui/erp-167-shot.js trước clean); t166 (số dư tiền theo ngày; + ui/erp-166-shot.js trước clean); t165 (biểu đồ kho; + ui/erp-165-shot.js trước clean); t164 (nhập hoá đơn bán từ XML 120; ui/erp-164-shot.js cần tệp C:/temp/uicheck/hd54.xml — dựng bằng hàm xml() của t161); t163 (tính giá bán; + ui/erp-163-shot.js trước clean); t162 (bán hàng: biểu đồ, lãi lỗ theo đơn; + ui/erp-162-shot.js trước clean); t161 (hộp hoá đơn đầu vào 119 — run, `t161.py ui`, ui/erp-161-shot.js trước clean); t158 bước 6 thư đề nghị hoá đơn (SMTP_SINK=1 + smtp_sink.py cổng 2525), ui/erp-158b-shot.js; t160 (biểu đồ mua hàng; + ui/erp-160c-shot.js trước clean); ui/erp-160-shot.js (menu mua hàng, dữ liệu t155); t159 (đối trừ / bỏ đối trừ hàng loạt; + ui/erp-159-shot.js trước clean); t158 (nhận hoá đơn 117 — run, `ui/erp-158-shot.js <cid>` trước clean); t157 (quy trình mẫu — run, `ui/erp-157-shot.js <cid>`, check, clean); t156 (phê duyệt tự động 116 — run, rồi `t156.py ui` + `ui/erp-156-shot.js <cid>` trước clean; tạo người dùng / vai trò thử; hồi quy t134, t138, t141, t104, t025, t099, t060, t061, t063); t155 (giảm giá hàng mua; + ui/erp-155-shot.js chạy với đơn vị 1); t154 (giảm giá hàng bán 114; + ui/erp-154-shot.js trước clean); t153 (hàng gửi bán 157 — kho TK riêng 113; + ui/erp-153-shot.js trước clean; hồi quy rộng kho / mua bán, xem TASK_LOG); t152 (sổ S44 / S45; + ui/erp-152-shot.js trước clean; hồi quy t149 + ui/erp-149-shot.js); t147 thêm lãi lỗ hợp đồng; t146 thêm hợp đồng USD (112; ui/erp-146-shot.js thêm USD); t151 (sổ ngoại tệ S32 / S33 — tháng 11/2026, thêm / xoá tỷ giá USD 01/11 và 30/11 dùng chung; + ui/erp-151-shot.js trước clean; hồi quy t061, t090, t107, t106, t112, t025); t150 (lệnh sản xuất 111; + ui/erp-150-shot.js trước clean; hồi quy t149, t147, t145, t140, t141, t009, t024, t106, t030, t032, t125, t011 costing / steps); t149 (giá thành theo khoản mục 110 — S37-DN / S36-DN; + ui/erp-149-shot.js trước clean; hồi quy t011 costing + steps + clean, t032, t036, t142, t148, t007); t148 (sổ S22-DN tại nơi sử dụng; + ui/erp-148-shot.js trước clean; hồi quy t142, t033, t118); t147 (hợp đồng mua / bán 109 + phiếu thu / chi theo hợp đồng; + ui/erp-147-shot.js trước clean; hồi quy t140, t141 + ui, t009, t024, t030, t099, t106, t025, t053, t114, t126, t145, t146); t146 (thuế nhà thầu 108; + ui/erp-146-shot.js trước clean; hồi quy t043, t075, t034, t025, t104); t145 (S11-DN đối chiếu sổ cái; + ui/erp-145-shot.js trước clean; hồi quy t009, t030, t106); t144 (sổ nhật ký mua / bán hàng; + ui/erp-144-shot.js trước clean; hồi quy t025); t143 (bảng kê 01/TNDN + số CCCD người bán; + ui/erp-143-shot.js trước clean; hồi quy t140, t106, t137, t009, t024); t142 (Sổ TSCĐ S21-DN / thẻ S23-DN; + ui/erp-142-shot.js trước clean; hồi quy t033, t011 asset/reports, t007 asset + cleanup <id>, t118); t141 (phê duyệt đơn hàng / báo giá; + ui/erp-141-shot.js trước clean; tạo người dùng / vai trò thử; hồi quy t134, t138, t025, t104, t140, t126, t009, t099); t140 (mã thống kê trên đơn hàng / báo giá; + ui/erp-140-shot.js trước clean; hồi quy t009, t024, t029, t030, t037, t047, t053, t099, t114, t126, t137); t128 thêm chiều công ty liên kết bán cho nhóm + TSCĐ + thuế hoãn lại (hồi quy t118, t129, t133, t139, t049, t054); t139 (B03 / B03I hợp nhất kỳ có thoái vốn mất quyền kiểm soát; hồi quy t133, t118, t129, t128, t054, t049); t138 (mở rộng phê duyệt — run, rồi `t138.py ui` + `ui/erp-138-shot.js <cid>` trước clean; hồi quy t134, t025, t104); t137 (mã thống kê trên chứng từ hàng + báo cáo cây; + ui/erp-137-shot.js trước clean; hồi quy t135, t009, t106, t125, t126); t136 (đánh lại số chứng từ; `t136.py ui` rồi ui/erp-136-shot.js trước clean — màn UI đổi số thật, chụp lại thì clean + run + ui; hồi quy t134, t135); t135 (mã thống kê; + ui/erp-135-shot.js trước clean; hồi quy t131, t134); t134 (phê duyệt nhiều cấp — run, rồi `t134.py ui` + `ui/erp-134-shot.js <cid>` để chụp ảnh; tạo người dùng / vai trò thử; hồi quy t025, t104); t128 thêm lãi chưa thực hiện với công ty liên kết; t133 (thoái vốn mất quyền kiểm soát — 80% còn 30% liên kết); t119 thêm PDF vector (dựng trang PDFium + nhận dạng chữ); t132 (tệp đính kèm trên S3 — chạy `python tests/live/fake_s3.py C:/temp/erp-s3 9333` rồi API thêm `Attachments__Store=s3 Attachments__Path=C:/temp/erp-attach Attachments__S3__Bucket=erp Attachments__S3__ServiceUrl=http://127.0.0.1:9333 Attachments__S3__AccessKey=test Attachments__S3__SecretKey=test`, xong chạy lại API bình thường; hồi quy t117, t088, t089, t104, t110, t113, t127); t129 thêm mua thêm cổ phần công ty cháu; t125 thêm hạn dùng mặt hàng bình quân; t130 thêm in phiếu thu song ngữ / 2 liên; t131 thêm kế hoạch theo khoản mục phí; t131 (quản trị phí — khoản mục phí; + ui/erp-131-shot.js); t130 (sổ chữ T — chỉ đọc đơn vị 1, chạy `python tests/live/t130.py`; + ui/erp-130-shot.js); t129 (hợp nhất nhiều cấp 80% × 60%); t126 thêm khuyến mại hoá đơn USD; t128 (công ty liên kết — phương pháp vốn chủ sở hữu); t126 thêm đơn đặt hàng có khuyến mại; t124 thêm nhập Excel chi phí USD; t118 thêm B03 gián tiếp hợp nhất; t054 sửa kỳ vọng B03I; hồi quy dự báo dòng tiền sau khi thêm mùa vụ (t046, t050–t052, t096, t111, t114); t127 (tệp đính kèm dự án / hợp đồng); t118 thêm hợp nhất đầy đủ công ty con 80% (LTTM, CĐKKS, B02 61 / 62; + ui/erp-127-shot.js); t126 (khuyến mại — chiết khấu theo nhóm khách / hàng, giảm tiền, mua 4 tặng 1, báo cáo; + ui/erp-126-shot.js); t125 (hạn dùng theo lô — FEFO, chặn bán lô hết hạn, tồn theo lô, việc cần làm, tồn đầu kỳ, Excel; hồi quy các kịch bản lô đích danh; + ui/erp-125-shot.js); t124 (chi phí trên hoá đơn mua USD theo nguyên tệ / VND; hồi quy t106, t100, t008, t074, t079, t108, t062, t009); t123 (lệnh chi pain.001 → sao kê camt tự khớp theo EndToEndId; hồi quy t055, t067, t081, t095, t103, t109, t120; + ui/erp-123-shot.js); t122 (khách trả trước quá hạn — việc cần làm, đặt hạn, số ngày riêng; hồi quy t020, t061, t063, t068, t069, t090, t102, t107, t112); t121 (TNDN tạm nộp dưới 80% — phần thiếu hạn 30/01, đổi tỷ lệ 75%; hồi quy t041, t042, t044, t052, t075–t078, t096); t118 thêm thẻ TSCĐ liên kết hoá đơn mua nội bộ + khấu hao (hợp nhất: hao mòn, thuế hoãn lại; hồi quy t049, t054); t115 thêm bước tính lại mỗi tháng một giao dịch (HĐ tháng đã tính sửa được ngay, kỳ khoá sổ giữa chừng); t116 thêm danh sách chứng từ (+ ui/erp-122-shot.js); t116 thêm theo dõi thanh toán HĐ / chứng từ bất thường (+ ui/erp-121-shot.js), t120 (sao kê PDF — có lớp chữ + ảnh quét, API chạy như t119), t119 (OCR PDF ảnh quét — chạy API thêm `Ocr__Tesseract="C:/Program Files/Tesseract-OCR/tesseract.exe" Ocr__Tessdata=C:/temp/tessdata`; cần Pillow), t092 / t077 thêm bước tải XML 01/TTĐB, 01/TAIN; t118 (hợp nhất: lãi nội bộ tồn kho / TSCĐ, đầu tư – vốn góp, dòng tiền nội bộ; hồi quy t049, t054), t117 (tệp đính kèm lưu ra thư mục — chạy API thêm `Attachments__Store=disk Attachments__Path=C:/temp/erp-attach`, xong chạy lại API bình thường; hồi quy t088, t089, t104, t105, t110, t113), t116 (phân trang phía máy chủ — chỉ đọc đơn vị 1, chạy `python tests/live/t116.py` không có run / clean), t115 (sửa / xoá chứng từ phiên tính lại đang giữ khoá → 409 sau 3 giây; hồi quy t097, t087, t084, t090, t112, t009), t114 thêm GTGT hàng NK được trừ, t096 / t046 đổi số theo TNDN quý đang mở (dự báo dòng tiền), t092 thêm bước TM không theo dòng gốc + định mức theo thời kỳ (khấu trừ TTĐB nguyên liệu; hồi quy t032, t058, t072), t114 (dự báo dòng tiền — thuế khâu nhập khẩu của đơn mua đang mở; hồi quy: t075, t046, t096, t050–t052), t113 (gói hoá đơn mua 27 MB gửi từng phần 8 MB; hồi quy: t089, t104, t105, t110), t112 (dấu cần tính lại tỷ giá ghi sổ riêng từng loại tiền — tính lại riêng EUR / USD; hồi quy: t090, t097, t107, t084), t111 (lãi chậm trả khế ước không có lịch — trả lãi ngày 25 / khi đáo hạn, dự báo dòng tiền có tiền lãi các kỳ; t046 đã sửa số theo; hồi quy: t093, t045–t050, t079, t099), t110 (gói hoá đơn RAR / 7z — 7z tạo bằng C:/Windows/System32/tar.exe, RAR dựng tay; hồi quy: t089, t105), t104 viết lại bước 8 (hạn mức tính tệp gói hoá đơn giữ tạm; hồi quy: t089, t105), t109 (sao kê camt tài khoản USD có giao dịch EUR / JPY — số quy đổi AmtDtls; hồi quy: t095, t103), t108 (nhập hoá đơn mua từ Excel có dòng chi phí mua — phân bổ, lỗi theo dòng Excel; hồi quy: t062, t074), t107 (dấu cần tính lại tỷ giá ghi sổ theo loại tiền — USD + EUR, số dư đầu kỳ; hồi quy: t090, t097, t084), t106 (chi phí mua hàng CP bằng ngoại tệ — lập tay, sửa tỷ giá, nhập Excel có loại tiền; hồi quy: t100, t008, t074, t079), t105 (gói hoá đơn mua: PDF tên máy quét ghép theo chữ trong PDF; hồi quy: t089, t056), t104 (tệp đề nghị thu / chi — khoá khi gửi duyệt, người duyệt chỉ xem; hạn mức dung lượng, gói hoá đơn vượt hạn mức; hồi quy: t099, t089,
     t096, t097), t103 (sao kê camt nén ZIP — nhiều ngày, camt.052 lẫn camt.053, tài khoản khác, ZIP lồng / hỏng; hồi quy: t095), t102 (mẫu thư riêng theo loại thư nhắc 131 / 136-138 / 331, hạn giao hàng trên giấy báo nợ trả trước; hồi quy: t048, t094 — t094 cần
     `smtp_sink.py tests/live/mail094 2594`), t101 (đánh giá tỷ giá TK 341 theo từng khế ước — chia số dư đầu kỳ, TG hai tháng, báo cáo tiền vay / lịch trả nợ ghi sổ + chênh lệch
     chưa đánh giá; hồi quy: t079, t064–t066, t082, t084, t008, t025, t045–t054, t093), t100 (nhập chi phí mua hàng CP từ Excel — phân bổ giá trị / số lượng, nhiều chứng từ nhập, lỗi theo dòng Excel, kỳ khoá;
     ghi tệp C:/temp/uicheck/erp/t100-*.xlsx cho ảnh erp-102), t099 (tệp đính kèm đơn hàng / tài sản / khế ước / đối tượng, giấy thanh toán tạm ứng, quyền theo màn chủ, dung lượng tệp;
     tạo người dùng + vai trò thử; hồi quy: t088, t089), t098 (báo cáo / kết xuất bảng lớn — JSON nén gzip, thân xuất Excel / PDF nén gzip, 200.000 dòng, giới hạn dòng, bom nén;
     hồi quy: t041), t097 (lưu chứng từ trong lúc đang tính giá xuất / tỷ giá ghi sổ — psql giữ khoá dòng để phiên tính dừng giữa chừng; hồi quy: t087, t090, t084, t091, t009), t096 (dự báo dòng tiền có thuế kỳ tới — GTGT trừ đầu vào chưa khấu trừ, ước tính bình quân 3 kỳ, TNCN nộp thừa, TNDN quý theo lợi nhuận; hồi quy dự báo: t046, t050, t051, t052, t093), t095 (sao kê XML camt.053 / camt.054 — hai ngày, tách chuyển lương, nhiều tài khoản, chặn DTD), t094 (nhắc nợ 136 / 1388 + nhắc NCC giao hàng cho khoản trả trước 331, đặt hạn, lượt tự động; cần `smtp_sink.py tests/live/mail094 2594`), t093 (lãi chậm trả trên tiền lãi khế ước vay — lịch ngân hàng, trích lãi, dự báo dòng tiền), t092 (khấu trừ TTĐB nguyên liệu — mua trong nước / nhập khẩu, định mức, bút toán khấu trừ), t091 (CP về sau cho FIFO đã trả lại), t090 (tỷ giá ghi sổ khi xoá / huỷ), t089 (gói hoá đơn mua ZIP — ghép PDF, giữ tạm, đính kèm khi lập, ZIP bom; tạo người dùng + vai trò thử), t088 (tệp đính kèm chứng từ — tải lên / chặn / tải về / quyền / kỳ khoá; tạo người dùng + vai trò thử), t087 (kiểm tra trước khi khoá sổ — trigger giá xuất, nháp, lệch kho / công nợ, nhật ký khoá), t086 (trừ lương hoàn ứng → tệp gán khấu trừ HRM + API khoá), t085 (hoá đơn riêng của dòng thuế GTGT — giấy thanh toán tạm ứng, bảng kê, trùng, bút toán huỷ), t009 (bảng giá, FIFO, chi phí mua về sau, trả lại theo dòng gốc, đích danh — chạy trên đơn vị 1), t084 (tỷ giá ghi sổ mua / bán + tính lại), t083 (tạm ứng 141; cần `smtp_sink.py tests/live/mail083 2527`), t082 (tỷ giá ghi sổ).
     Chứng từ mua / bán ngoại tệ: t008, t010, t074, t075, t076, t079. Kịch bản cũ dùng để chạy lại hồi quy:
     t038 / t042 / t049 / t054 (BCTC), t064 / t065 (quỹ ngoại tệ, vàng), t077 / t079 / t080 / t081; công nợ / nhắc nợ t020, t022, t027, t048
     (t022 / t027 cần `smtp_sink.py tests/live/smtp22 2526`).
4. Ảnh giao diện: `tests/live/ui/erp-0NN-shot.js <company_id>` (Playwright đã cài ở `C:/temp/uicheck`):
   `cd C:/temp/uicheck && NODE_PATH=C:/temp/uicheck/node_modules node D:/Aplication/LotusAccounting/tests/live/ui/erp-085-shot.js <id>` → ảnh ở `C:/temp/uicheck/erp/`.
   Chạy khi web 5180 + API 5190 đang chạy và dữ liệu kịch bản chưa dọn.
5. Kiểm thử tải: CSDL `erp_load` (một năm ~183 nghìn chứng từ, giữ trên máy dev) + API thứ hai cổng 5192 (`ConnectionStrings__Erp=…Database=erp_load`,
   `Seed__DemoData=false`); `python tests/load/bench.py --label <tên> [--write]` đo 37 báo cáo. Cách sinh lại / kết quả: docs/KIEM_THU_TAI.md.
6. Kiểm bản cũ (xem lỗi có sẵn hay mới): `git worktree add C:/temp/erp-old <commit>`, chép `appsettings.Development.json`, chạy API cổng 5191; xong thì gỡ worktree.

## 4. Gotcha đã gặp

- Npgsql 10 trả cột `date` là `DateOnly` → đọc vào `DateTime` phải `::timestamp`. Record Dapper theo constructor: bí danh cột trùng tên tham số
  (`as "IsDetail"`); `smallint` ép `::int`. Tuple Dapper > 7 phần tử không dùng được.
- Minimal API bind query string theo camelCase (`partnerId`) dù JSON là snake_case.
- `on` là từ khoá SQL — đừng dùng làm bí danh bảng.
- TK tổng hợp (156, 334, 111, 112…) không hạch toán được → dùng TK chi tiết 1561, 3341, 1111, 1121.
- Chứng từ ngoại tệ: dòng `amount = 0` ghi sổ loại tiền `VND` (không thì bước đánh giá tỷ giá coi là chênh lệch đã thực hiện) — trừ dòng
  chênh lệch tỷ giá ghi sổ `fx_adjust` (giữ loại tiền chứng từ).
- GTGT đầu ra chỉ TK 33311 (33312 là GTGT hàng nhập khẩu, phía đầu vào).
- PDFsharp-MigraDoc **ghim 6.2.4** (MIT); từ 6.5 là AGPL và ném lỗi giấy phép khi chạy — không nâng.
- Chuỗi ngày trong C#: `dd'/'MM'/'yyyy` (máy có culture dùng dấu "-").
- Dọn đơn vị thử: xoá `vouchers` trước `companies` (FK `voucher_lines.partner_id` chặn cascade); `orders` trước company;
  nhớ `period_jobs` + `company_settings`.
- Kịch bản ghi dữ liệu phải dừng ngay khi mã trạng thái không như mong đợi (07/12 từng xoá nhầm chứng từ mẫu).
- Python ghi tệp: đừng `open(p, "w")` trước khi đọc xong (làm rỗng tệp). Trong heredoc Bash, `\r` trong mã Python thành ký tự thật — dùng Edit/Write.
- Tài liệu repo này xuống dòng LF (git autocrlf cảnh báo, bỏ qua được).
- Dev server Vite trên Windows có lúc bỏ lỡ thay đổi khi tệp bị ghi kiểu đổi tên (`sed -i`) → trang trắng "X is not defined" dù `tsc` sạch:
  ghi lại tệp (mở / lưu) hoặc khởi động lại `npm run dev`.
- Trả lại hàng mua FIFO theo dòng gốc chỉ được khi lô gốc chưa bị hàng đợi xuất tới (lấy đúng phần cuối lô gốc); lô đã xuất hết thì phiếu TM bỏ dòng gốc
  để xuất trả theo hàng đợi (lớp đang tồn, chênh lệch so với tiền hàng vào 632). Số "còn trả" ở màn chọn và lúc lưu dùng chung `TradeService.ReturnableAsync`.
- Hai bản API cùng chạy từ một thư mục bin (5190 + 5192) đều khoá dll → dừng cả hai trước khi build. Dừng theo cổng:
  `Stop-Process -Id (Get-NetTCPConnection -LocalPort 5192 -State Listen).OwningProcess -Force`.
- Ảnh chụp có khung PDF: Chromium headless không có trình đọc PDF (khung trắng) → chạy kịch bản ảnh với `CHANNEL=msedge`.
- `stock_entries` có trigger (069) đánh dấu "giá xuất cần tính lại" — sửa thẳng bảng kho bằng SQL trong kịch bản cũng đánh dấu; tính giá xuất
  bằng mã khác `RecalcCostAsync` muốn khỏi đánh dấu thì đặt `set_config('erp.cost_recalc', 'on', true)` trong giao dịch.
- Danh sách / báo cáo có giới hạn dòng: dùng `RowLimit.Ok` (web tự cảnh báo khi bị cắt).
- `ledger_entries` / `opening_balances` có trigger (072) đánh dấu "tỷ giá ghi sổ cần tính lại" (`fx_book_state`, chỉ đơn vị tỷ giá ghi sổ) — kịch bản
  sửa thẳng sổ cái ngoại tệ bằng SQL cũng đánh dấu; xoá dấu bằng `/fx-book/recalc`.
- API nén phản hồi khi có `Accept-Encoding` (trình duyệt): xem thử bằng curl phải thêm `--compressed`; kịch bản Python urllib / http.client không xin nén nên
  nhận JSON thường. Kết xuất `/export/*` đọc thân bằng `ExportBody` (không gắn kiểu tự động) — thêm trường mới vào yêu cầu kết xuất thì sửa `ExportBody.Parse`.
- Trợ lý AI chưa thử với khoá Claude thật (máy dev không có khoá); trước đây thử bằng máy giả lập Messages API cổng 5199 (script giả lập không còn).

## 5. Trạng thái (12/12/2026)

- Nhánh `erp-dot1-4`, commit cuối: vị trí kho 148 (xem `git log -1`), chưa push. `dotnet test` 812/812. Kịch bản live mới nhất t191.
  Migration đã có tới **148** (kế tiếp 149).
- Đã xong toàn bộ menu Tiền → Hệ thống và danh sách đề xuất 1–6 ngày 09/12: nhập Excel HĐ ngoại tệ / trả lại / chuyển kho; thuế khác
  (nhập khẩu, TTĐB / xuất khẩu, tài nguyên, tách hạn quyết toán TNDN); khế ước lãi quá hạn + ngoại tệ; báo cáo quản trị tự thiết kế;
  sao kê MT940 / camt.053; tỷ giá ghi sổ riêng (cả chứng từ mua / bán, nút tính lại); theo dõi tạm ứng / nhắc hoàn ứng TK 141. Chi tiết từng commit: TASK_LOG.md.

## 6. Việc tiếp theo

000. **Làm tiếp từ 12/12/2026** (người dùng: "lưu lại mai làm tiếp"). Ngày 11/12 đã xong theo đề xuất đối chiếu SAP (TODO_AI.md ERP-SAP-GAPS):
   đơn vị quy đổi 140, phiếu giao hàng 141, đề nghị mua → báo giá NCC → đơn mua 142, doanh thu chưa thực hiện 143, lãi lỗ theo mã thống kê (báo cáo),
   rồi theo yêu cầu từng mục: serial + bảo hành 144, hoa hồng 145, dịch vụ sau bán 146.
   - 12/12 người dùng chọn làm cả hai, MRP trước: **MRP xong (147)**, **vị trí kho xong (148)** — hết danh sách đã chọn; chờ người dùng giao việc mới.
   - Các phần "còn có thể" của từng mục trên ghi trong TODO_AI.md (ERP-SAP-GAPS).
   - Email / hotline hỗ trợ: footer đang hiện 0985 72.36.72, support@canhbuomdo.com — có vẻ người dùng đã tự đặt ở Hệ thống › Thông tin hỗ trợ (khác mặc định
     1900 6868). Không ghi đè; t181 lưu rồi khôi phục giá trị đang có.
   - API (5190) và web dev (5180) có thể đang chạy từ phiên trước; nếu không: xem mục 2 để khởi động.
00. **11/12/2026**: đã làm sơ đồ quy trình đầu mỗi phân hệ (ảnh: `tests/live/ui/erp-132-shot.js`, chỉ đọc đơn vị 1). Phiên này KHÔNG mở được phần mềm
   tham khảo (không cài trên máy, không có công cụ điều khiển màn hình / trình duyệt) — muốn xem thật cần chạy trong Claude Desktop có Computer use /
   Claude in Chrome, hoặc chụp ảnh bỏ vào `D:\Aplication\ERP`. Chờ người dùng duyệt: phê duyệt nhiều cấp, mã thống kê, đánh lại số chứng từ (TODO_AI.md ERP-GAPS-3).
0. **Làm tiếp ngày 11/12/2026** — tham khảo quy trình từng phân hệ + workflow phê duyệt ở phần mềm tham khảo (KHÔNG ghi tên phần mềm vào repo):
   - Người dùng sẽ cho xem phần mềm tham khảo (Claude in Chrome nếu bản web / Claude Desktop + Computer use nếu bản cài máy, hoặc chụp ảnh bỏ vào
     `D:\Aplication\ERP`); ghi chép kỳ vọng ở `D:\Aplication\ERP\ghi-chep-tham-khao.md`. Chỉ XEM, không lưu / xoá / ghi sổ / duyệt dữ liệu bên đó.
   - Hiện ERP chỉ có duyệt 1 cấp ở Đề nghị thu / chi (`CashRequestLoanEndpoints` submit / approve / reject). Hướng dự kiến: bộ phê duyệt dùng chung
     (nhiều cấp, điều kiện số tiền / loại chứng từ, chặn ghi sổ khi chưa duyệt, màn "chờ tôi duyệt", email) + sơ đồ quy trình ở trang đầu mỗi phân hệ.
     Đề xuất cho người dùng duyệt trước khi code.
   - Sau đó (kế hoạch người dùng): kiểm thử toàn bộ các kịch bản live rồi đưa lên máy chủ.
1. Việc cần người / bên ngoài (xem TODO_AI.md): kế toán trưởng rà TT99, XML tờ khai theo XSD chính thức, nhà cung cấp HĐĐT + ký số,
   khoá Claude cho trợ lý, cài máy chủ thật, push repo; phía HRM (repo khác): gọi
   `GET /api/integrations/payroll-deductions` để tự gán khấu trừ hoàn ứng (hiện nhập tay bằng tệp Excel ERP xuất).
2. Danh sách đề xuất lần 2 (TODO_AI.md, người dùng đồng ý làm theo thứ tự): B1 kiểm thử tải, B2 kiểm tra trước khi khoá kỳ, C1 đính kèm tệp, C3 gói hoá đơn mua ZIP **xong**;
   A1 (tỷ giá ghi sổ khi xoá / huỷ), A2 (CP về sau cho FIFO đã trả lại), A3 (khấu trừ TTĐB nguyên liệu), A4 (lãi chậm trả trên tiền lãi), A5 (nhắc nợ 136 / 138 / trả trước 331), C2 (sao kê camt.053), C4 (dự báo dòng tiền có thuế kỳ tới) **xong** — danh sách lần 2 đã hết;
   C5–C7 (hạn dùng theo lô, khuyến mại, loại trừ hợp nhất) chỉ làm khi người dùng xác nhận; còn lại là các mục "Còn:" trong TODO_AI.md.
3. 10/12 (người dùng giao "làm tiếp"): đã làm B1 còn — nén phản hồi + xuất Excel bảng rất lớn; C1 còn — tệp đính kèm đơn hàng / tài sản / khế ước /
   đối tượng, giấy thanh toán tạm ứng, màn dung lượng tệp (078); nhập chứng từ CP chi phí mua từ Excel; đánh giá tỷ giá TK 341 theo từng khế ước;
   mẫu thư riêng cho nhắc 136 / 138 / trả trước + hạn giao hàng trên phiếu trả trước (079); sao kê camt nén ZIP; tệp đính kèm đề nghị thu / chi + hạn mức
   dung lượng tệp theo đơn vị (080); ghép PDF theo chữ trong PDF ở gói hoá đơn mua (PdfPig); chi phí mua hàng CP bằng ngoại tệ (081); dấu cần tính lại tỷ giá ghi sổ theo loại tiền (082); nhập hoá đơn mua từ Excel có dòng chi phí mua; sao kê camt giao dịch khác loại tiền (số quy đổi AmtDtls); hạn mức tệp tính phần giữ tạm của gói hoá đơn; gói hoá đơn RAR / 7z (SharpCompress); lãi chậm trả khế ước không có lịch (kỳ trả lãi theo ngày trả lãi / đáo hạn) + tiền lãi các kỳ đó trong dự báo dòng tiền; dấu tính lại tỷ giá ghi sổ riêng từng loại tiền (083); gói hoá đơn mua đến 100 MB gửi từng phần (084); dự báo dòng tiền có thuế khâu nhập khẩu của đơn mua đang mở. Các mục "Còn:" còn lại trong TODO_AI.md phần lớn cần người
   dùng quyết (vd nhắc khoản khách trả trước 131) hoặc bên ngoài.
