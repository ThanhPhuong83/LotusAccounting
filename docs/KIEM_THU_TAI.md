# Kiểm thử tải ERP (09/12/2026)

Mục đích: biết phần mềm chạy thế nào với dữ liệu cỡ một năm của doanh nghiệp vừa trước khi dùng số liệu thật; tìm và sửa chỗ chậm.

## Dữ liệu và cách chạy

- CSDL riêng `erp_load` (cụm dev cổng 55700), API thứ hai cổng 5192 trỏ vào đó — không đụng `erp_dev`.
- Sinh dữ liệu **qua API** (đúng đường lưu chứng từ thật): `tests/load/gen_load.py` — 300 mặt hàng (30% nhập trước xuất trước,
  70% bình quân; 2 kho), 1.000 khách, 150 nhà cung cấp; mỗi ngày làm việc ~590 chứng từ: hoá đơn mua (12%), hoá đơn bán (40%), thu tiền
  mặt / ngân hàng (22%), chi trả nhà cung cấp (14%), chi phí có thuế (8%), phiếu kế toán (4%), lương cuối tháng. 4 luồng song song.
- Kết quả năm 2025: **183.183 chứng từ, 755.670 dòng sổ cái, 384.649 dòng hàng / dòng kho**, CSDL 492 MB, 0 lỗi.
- Đo: `tests/load/bench.py` — 37 báo cáo / màn hình (1 lần làm nóng + trung vị 3 lần), `--write` thêm tính lại giá xuất.
  `tests/load/latency.py` — thời gian lưu chứng từ theo tháng (từ `out/latency.csv`).

```bash
createdb -h localhost -p 55700 -U postgres erp_load
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5192 \
  ConnectionStrings__Erp="Host=localhost;Port=55700;Database=erp_load;Username=postgres;Maximum Pool Size=50" \
  Seed__DemoData=false dotnet run --project src/ScarletSails.Erp.Api --no-launch-profile --no-build
python tests/load/gen_load.py setup && python tests/load/gen_load.py run --per-day 600   # ~30 phút
python tests/load/bench.py --label sau [--write]
python tests/load/latency.py
```

## Chỗ chậm tìm được và đã sửa

| # | Chỗ chậm | Nguyên nhân | Sửa | Kết quả |
|---|---|---|---|---|
| 1 | Lưu hoá đơn bán / xuất kho hàng nhập trước xuất trước chậm dần theo dữ liệu **mọi đơn vị** | `LateCosts` (chi phí mua về sau của lô) nối `stock_entries` theo `trade_line_id` — không có chỉ mục → quét cả bảng mỗi dòng xuất (1,19 tỷ dòng đọc sau 3 tháng dữ liệu) | Chỉ mục `ix_stock_trade_line` (migration 068) | 12 ms → 0,01 ms / lượt; cả năm dữ liệu: 30 ms → 0,01 ms |
| 2 | Giá xuất bình quân / hàng đợi nhập trước xuất trước cộng cả lịch sử mặt hàng mỗi dòng | Chỉ mục (đơn vị, mặt hàng, ngày) phải đọc bảng lấy số lượng / giá trị | Chỉ mục phủ `ix_stock_item_date_cover` (thêm cột) thay chỉ mục cũ | 2,5 ms → 0,5 ms / lượt (~1.000 dòng / mặt hàng) |
| 3 | Màn **lấy dòng từ hoá đơn mua** của phiếu trả lại hàng mua | Mỗi dòng gốc nhập trước xuất trước dựng lại cả hàng đợi của mặt hàng | Tính hàng đợi một lần cho mỗi (mặt hàng, kho), lấy chi phí về sau / số đã trả một lượt | **19,9 giây → 0,18 giây** |
| 4 | **Tính lại giá xuất** | Mỗi chứng từ tính lại đều kiểm tra tồn âm trên cả lịch sử (mặt hàng × kho) — thừa vì tính lại không đổi số lượng | Bỏ kiểm tra tồn âm khi tính lại | Tháng 12 (6.480 chứng từ): 47 giây; cả năm: 7 phút 50 giây (trước khi sửa: cả năm chưa xong sau 9 phút, đã huỷ) |
| 5 | Danh sách / báo cáo **bị cắt bớt không báo**: danh sách chứng từ 10.000 dòng, bảng kê chứng từ / sổ nhật ký chung 50.000 dòng (tháng 12 đã có ~63 nghìn dòng sổ) | Giới hạn cứng trong truy vấn | Máy chủ gắn header `X-Truncated` khi chạm giới hạn; giao diện hiện cảnh báo vàng "Kết quả quá nhiều — chỉ hiện N dòng…" | Người dùng biết phải thu hẹp khoảng ngày |

Thời gian lưu chứng từ (trung bình / p95, ms; 4 luồng song song nên gồm cả thời gian chờ khoá số chứng từ):

| Tháng | BC tb / p95 | BN tb / p95 | HD tb / p95 | MH tb / p95 | PC tb / p95 | PK tb / p95 | PT tb / p95 |
|---|---|---|---|---|---|---|---|
| 2025-01 | 7 / 17 | 7 / 16 | 48 / 132 | 39 / 106 | 7 / 18 | 7 / 16 | 6 / 15 |
| 2025-02 | 7 / 17 | 7 / 17 | 61 / 158 | 40 / 106 | 7 / 18 | 7 / 17 | 6 / 16 |
| 2025-03 | 7 / 17 | 7 / 17 | 75 / 186 | 42 / 115 | 7 / 19 | 7 / 17 | 6 / 15 |
| 2025-04 | 7 / 17 | 7 / 17 | 68 / 182 | 44 / 120 | 7 / 20 | 7 / 17 | 6 / 16 |
| 2025-05 | 7 / 17 | 7 / 16 | 52 / 140 | 46 / 125 | 7 / 20 | 7 / 15 | 6 / 15 |
| 2025-06 | 7 / 17 | 7 / 16 | 56 / 151 | 48 / 125 | 7 / 18 | 7 / 16 | 6 / 16 |
| 2025-07 | 7 / 16 | 7 / 17 | 57 / 158 | 50 / 132 | 7 / 18 | 7 / 16 | 6 / 15 |
| 2025-08 | 8 / 22 | 8 / 24 | 70 / 192 | 57 / 160 | 9 / 22 | 8 / 18 | 7 / 18 |
| 2025-09 | 8 / 21 | 8 / 21 | 67 / 191 | 58 / 162 | 9 / 23 | 8 / 19 | 7 / 18 |
| 2025-10 | 8 / 20 | 8 / 20 | 61 / 169 | 54 / 141 | 9 / 22 | 8 / 18 | 7 / 18 |
| 2025-11 | 8 / 18 | 8 / 19 | 56 / 148 | 49 / 121 | 8 / 19 | 8 / 17 | 7 / 16 |
| 2025-12 | 7 / 17 | 7 / 16 | 56 / 152 | 49 / 133 | 7 / 19 | 7 / 15 | 6 / 15 |

Sau khi thêm chỉ mục (giữa tháng 4 và đầu tháng 10) hoá đơn bán không còn chậm dần; chứng từ tiền giữ ~7 ms suốt năm.

## Báo cáo (ms, trung vị 3 lần, dữ liệu cả năm)

"Trước" = mã + chỉ mục cũ; "Sau" = sau các sửa trên; "vi-VN" = như "Sau" nhưng CSDL tạo với collation ICU `vi-VN` (như máy chủ
để locale mặc định). Cỡ = dung lượng JSON trả về.

| Báo cáo / màn hình | Trước | Sau | vi-VN | Cỡ |
|---|---:|---:|---:|---:|
| CĐPS năm | 306 | 316 | 347 | 8 KB |
| CĐPS tháng 12 | 414 | 397 | 377 | 8 KB |
| Sổ chi tiết TK 131 năm | 572 | 569 | 544 | 62,9 MB |
| Sổ chi tiết TK 131 một khách năm | 3 | 6 | 2 | 70 KB |
| Sổ chi tiết TK 1111 tháng 12 | 34 | 37 | 97 | 1,8 MB |
| Sổ quỹ theo ngày 1111 tháng 12 | 21 | 22 | 84 | 4 KB |
| Bảng kê chứng từ tháng 12 | 235 | 341 | 276 | 17,7 MB |
| Nhật ký chung tháng 12 | 102 | 123 | 100 | 8,8 MB |
| Công nợ khách hàng 131 năm | 194 | 197 | 257 | 261 KB |
| Công nợ NCC 331 năm | 71 | 74 | 89 | 40 KB |
| Tuổi nợ 131 | 1.045 | 817 | 847 | 228 KB |
| Theo dõi thanh toán HĐ 131 năm | 1.146 | 973 | 1.097 | 26,9 MB |
| Bàn làm việc (dashboard) | 562 | 528 | 547 | 2 KB |
| B01 năm | 215 | 214 | 263 | 12 KB |
| B02 năm | 344 | 357 | 360 | 3 KB |
| B03 năm | 534 | 543 | 616 | 6 KB |
| B03 gián tiếp năm | 748 | 790 | 882 | 8 KB |
| Thuyết minh B09 năm | 307 | 337 | 359 | 10 KB |
| Chỉ số tài chính năm | 563 | 541 | 632 | 4 KB |
| Bảng kê GTGT bán ra tháng 12 | 127 | 132 | 99 | 2,1 MB |
| Bảng kê GTGT mua vào tháng 12 | 71 | 68 | 82 | 1,0 MB |
| Tờ khai 01/GTGT quý 4 | 313 | 393 | 344 | 1 KB |
| Nhập xuất tồn năm | 57 | 58 | 57 | 87 KB |
| Tồn kho đến ngày | 87 | 83 | 86 | 22 KB |
| Sổ chi tiết vật tư FIFO năm | 24 | 25 | 24 | 380 KB |
| Sổ chi tiết vật tư bình quân năm | 26 | 24 | 22 | 386 KB |
| Tồn theo kho | 264 | 258 | 300 | 66 KB |
| Hàng chậm luân chuyển | 95 | 93 | 96 | 0 KB |
| Số dư quỹ & ngân hàng năm | 77 | 72 | 109 | 0 KB |
| Nhật ký thu tiền tháng 12 | 29 | 29 | 48 | 580 KB |
| CTGS tháng 12 | 96 | 92 | 157 | 2 KB |
| Tổng hợp TK đối ứng 511 năm | 208 | 206 | 161 | 0 KB |
| Chứng từ bất thường năm | 568 | 461 | 495 | 11,0 MB |
| Dự báo dòng tiền | 1.338 | 1.212 | 1.596 | 527 KB |
| Danh sách HD tháng 12 | 34 | 34 | 140 | 3,0 MB |
| Danh sách chứng từ năm | 88 | 83 | 99 | 4,6 MB |
| Dòng gốc trả lại (FIFO) | 19.862 | 179 | 184 | 474 KB |
Nhận xét:
- Báo cáo đọc sổ cái (CĐPS, B01–B03, B09, tờ khai) 0,2–0,8 giây cho cả năm — chưa cần bảng số dư dựng sẵn. Tuổi nợ, theo dõi thanh toán
  hoá đơn, dự báo dòng tiền ~1–1,6 giây (ghép đích danh / theo hạn toàn bộ hoá đơn của TK 131 / 331) — chấp nhận được.
- **Collation**: CSDL không phải `C` thì `account like '131%'` không dùng được chỉ mục (quét song song cả bảng). Một đơn vị: chậm hơn vừa
  phải (sổ quỹ theo ngày 22 → 84 ms, danh sách HD 34 → 140 ms, dự báo dòng tiền 1,2 → 1,6 giây); nhiều đơn vị / nhiều năm sẽ chậm hơn nữa.
  → `deploy/README.md` + `restore-db.sh` tạo CSDL với locale `builtin C.UTF-8` (PostgreSQL 17): so sánh theo mã, vẫn đổi hoa / thường
  tiếng Việt đúng (đã thử: `lower('ĐÀ NẴNG')`, `ILIKE`); sắp xếp tên theo mã ký tự chỉ ảnh hưởng 2 truy vấn phụ (bảng trên web tự sắp xếp).

## Báo cáo / kết xuất rất lớn (10/12/2026)

Chỗ nghẽn tìm thêm: (1) JSON không nén — sổ chi tiết TK 131 cả năm 63 MB đi nguyên qua mạng; (2) **xuất Excel bảng đó không được trên máy chủ thật**:
web gửi cột + dòng về máy chủ (26,6 MB JSON) > giới hạn tải lên 25 MB của nginx → lỗi 413; trên máy dev qua được nhưng mất 11 giây và tiến trình
API lên ~1,5 GB bộ nhớ (mỗi ô gắn thành một JsonDocument riêng + thư viện Excel dựng mô hình từng ô).

Sửa: API nén phản hồi (gzip mức Optimal khi trình duyệt xin, trừ phản hồi đăng nhập); API nhận thân nén gzip / br (giới hạn áp cả sau giải nén —
bom nén bị chặn 413); web nén gzip thân kết xuất ≥ 64 KB; `/export/*` đọc thân bằng một JsonDocument, Excel ghi theo luồng (zip + XmlWriter);
nginx nén JS / CSS. Đo bằng `python tests/load/bench.py --gzip` (cỡ = cỡ truyền đã nén, thời gian gồm cả nén):

| Báo cáo | Cỡ trước | Cỡ nén | ms trước | ms nén |
|---|---:|---:|---:|---:|
| Sổ chi tiết TK 131 năm | 62,9 MB | 3,9 MB | 569 | 825 |
| Theo dõi thanh toán HĐ 131 năm | 26,9 MB | 1,95 MB | 973 | 1.140 |
| Bảng kê chứng từ tháng 12 | 17,7 MB | 606 KB | 341 | 318 |
| Chứng từ bất thường năm | 11,0 MB | 567 KB | 461 | 457 |
| Nhật ký chung tháng 12 | 8,8 MB | 450 KB | 123 | 142 |
| Danh sách chứng từ năm | 4,6 MB | 320 KB | 83 | 111 |
| Danh sách HD tháng 12 | 3,0 MB | 216 KB | 34 | 49 |
| Bảng kê GTGT bán ra tháng 12 | 2,1 MB | 128 KB | 132 | 155 |
| Sổ chi tiết TK 1111 tháng 12 | 1,8 MB | 125 KB | 37 | 42 |
| Dự báo dòng tiền | 527 KB | 52 KB | 1.212 | 1.388 |

Nén tốn ~0,25 giây CPU cho 66 MB (gzip Fastest: 6,4 MB; Brotli bị kém vì JSON ghi ra từng đoạn có flush: Fastest 9,6 MB, Optimal 4,45 MB → chọn gzip).
Qua mạng 20 Mbit/s: 63 MB ~25 giây → 3,9 MB ~1,6 giây.

Xuất Excel sổ chi tiết TK 131 cả năm (189.896 dòng × 11 cột): thân gửi 26,6 MB → **3,4 MB nén** (lọt 25 MB); máy chủ **11,0 giây → 1,6–1,8 giây**,
tệp 10,6 → 10,5 MB, bộ nhớ đỉnh tiến trình ~1,5 GB → ~0,5 GB (gồm cả lần xem sổ). Giới hạn: Excel 500.000 dòng, PDF 10.000 dòng (web báo ngay, không gửi),
thân sau giải nén 128 MB. Kịch bản `tests/live/t098.py` (32 kiểm tra) + ảnh `tests/live/ui/erp-100-shot.js`.

## Còn lại / khuyến nghị

- ~~Trình duyệt vẫn giữ cả bảng~~ (10/12: sổ chi tiết, bảng kê, nhật ký chung, theo dõi thanh toán HĐ, chứng từ bất thường, danh sách chứng từ phân
  trang phía máy chủ).
- Tính lại giá xuất cả năm ~4 phút (10/12: bỏ qua chứng từ không đổi). Mỗi tháng một giao dịch: khoá dòng chứng từ chỉ giữ trong tháng đang tính, tháng
  đã tính xong sửa được ngay; vẫn nên chạy ngoài giờ khi tính cả năm.
- Số chứng từ cấp liên tục (khoá dòng `voucher_sequences` tới khi lưu xong): nhiều người lưu cùng loại chứng từ cùng lúc sẽ xếp hàng
  (~50–90 ms mỗi hoá đơn bán) — đủ cho vài chục người dùng; chưa cần đổi.
- Máy chủ thật: `shared_buffers` ≥ 25% RAM (dev đang 128 MB < CSDL 492 MB), đặt `work_mem` 16–32 MB cho báo cáo lớn.
- Chưa đo: nhiều người dùng đồng thời trên giao diện, máy chủ Linux thật, dữ liệu nhiều năm (chạy `gen_load.py` thêm năm với `--year`).

## Phân trang phía máy chủ (10/12/2026)

Trình duyệt trước đây nhận cả bảng rồi tự lọc / sắp xếp / chia trang (sổ chi tiết TK 131 cả năm ~190 nghìn dòng, 4,5 MB nén / 63 MB JSON giữ trong bộ
nhớ trang). Nay sổ chi tiết tài khoản, bảng kê chứng từ, sổ nhật ký chung lấy từng trang: máy chủ lọc (cùng cách lọc của lưới), sắp xếp, cộng tổng trên
cả tập và chỉ gửi một trang (`Infrastructure/GridQuery.cs`, lưới web `remote`). Đo trên `erp_load` (nén gzip, trung vị 3 lần):

| Báo cáo | ms | Cỡ |
|---|---:|---:|
| Sổ chi tiết TK 131 năm — cả sổ (kiểu cũ) | 795 | 4,5 MB |
| Sổ chi tiết TK 131 năm — một trang 100 dòng | 430 | 3 KB |
| Sổ chi tiết TK 131 năm — trang + lọc diễn giải | 499 | 0,2 KB |
| Sổ chi tiết TK 131 năm — trang, sắp xếp PS Nợ | 589 | 4 KB |
| Bảng kê chứng từ tháng 12 — cả bảng (kiểu cũ) | 293 | 626 KB |
| Bảng kê chứng từ tháng 12 — một trang | 279 | 2 KB |
| Bảng kê chứng từ cả năm — một trang (giới hạn 300.000 dòng) | 1.174 | 2 KB |
| Nhật ký chung tháng 12 — một trang | 86 | 3 KB |

Mỗi lần đổi trang / lọc máy chủ đọc lại cả tập (không giữ đệm) — đổi lấy trình duyệt nhẹ và không có trạng thái phiên. Kết xuất Excel / PDF / CSV hỏi
máy chủ cả tập đã lọc (Excel tối đa 500.000 dòng). Danh sách khác (danh sách chứng từ, theo dõi thanh toán HĐ, chứng từ bất thường…) vẫn lấy cả bảng.

## Nhiều người dùng đồng thời (10/12/2026)

`python tests/load/concurrent.py --users 10,25,50 --seconds 60` (API cổng 5192 trỏ `erp_load`, máy dev Ryzen 7 7700 8 nhân / 16 luồng, 32 GB, Postgres
và API cùng máy). Mỗi người dùng giả lập một luồng bấm liên tục không nghỉ: 55 % xem nhẹ (danh sách chứng từ 1 ngày, sổ quỹ tháng, một trang sổ 131 năm),
15 % báo cáo nặng (CĐPS năm, B02 năm, tuổi nợ 131), 30 % lưu chứng từ (phiếu thu, hoá đơn bán, phiếu chi có thuế; xoá sau khi đo). p50 / p95 ms:

| Thao tác | 10 người | 25 người | 50 người |
|---|---:|---:|---:|
| Danh sách chứng từ 1 ngày | 7 / 22 | 10 / 38 | 1.230 / 2.637 |
| Sổ quỹ 1111 tháng | 70 / 110 | 83 / 192 | 1.314 / 2.686 |
| Sổ 131 năm — một trang | 427 / 713 | 1.532 / 3.888 | 2.448 / 4.242 |
| CĐPS năm | 1.115 / 1.269 | 3.123 / 4.206 | 3.441 / 5.576 |
| B02 năm | 843 / 1.807 | 3.025 / 4.381 | 3.233 / 5.547 |
| Tuổi nợ 131 | 5.442 / 7.036 | 6.633 / 8.861 | 8.035 / 10.213 |
| Lưu phiếu thu | 11 / 23 | 19 / 50 | 1.365 / 2.722 |
| Lưu hoá đơn bán | 39 / 106 | 84 / 206 | 1.292 / 2.886 |
| Thao tác / giây | 21,2 | 23,9 | 22,1 |

- Không lỗi, không khoá chết ở mọi mức. Máy bão hoà ở ~22 thao tác / giây (CPU — báo cáo nặng); dùng thật (mỗi người một thao tác / 10–30 giây) thì 50 người
  chỉ ~2–5 thao tác / giây — dư sức.
- Đã sửa sau lần đo đầu: một trang sổ chi tiết không lọc / không sắp xếp nay do CSDL tính số dư luỹ kế và cắt trang (trước: đọc cả 190 nghìn dòng lên API) —
  10 người: 1.157 → 427 ms, 50 người: 8.481 → 2.448 ms; cả hệ thống 14 → 22 thao tác / giây.
- **Vùng kết nối**: Npgsql mặc định tối đa 100 kết nối — bằng `max_connections` mặc định của Postgres → lần đo đầu (pool 100) làm CSDL hết chỗ, psql / sao
  lưu không vào được. Cấu hình mẫu nay `Maximum Pool Size=50` (chừa chỗ cho sao lưu, quản trị). Với 50 người bấm liên tục, thao tác nhẹ phải chờ kết nối
  (~1,3 s) trong khi báo cáo nặng giữ kết nối — chấp nhận được; cần hơn thì tăng `max_connections` và pool cùng lúc.
- Tuổi nợ (DebtEndpoints.AgingAsync — dùng chung cho tuổi nợ, theo dõi thanh toán HĐ, dự báo dòng tiền, việc cần làm, hạn mức nợ, tạm ứng…): vòng lặp từng
  đối tượng lọc lại cả danh sách chứng từ công nợ (1.000 khách × ~115 nghìn chứng từ) → nhóm sẵn theo đối tượng. Một người: tuổi nợ 131 817 → 427 ms, theo dõi
  thanh toán HĐ 1.140 → 514 ms (nén). Đo lại nhiều người dùng (p50 / p95 ms):

| Thao tác | 10 người | 25 người | 50 người |
|---|---:|---:|---:|
| Tuổi nợ 131 | 653 / 1.078 | 1.493 / 1.807 | 1.914 / 2.505 |
| CĐPS năm | 906 / 990 | 1.953 / 2.370 | 2.312 / 2.825 |
| Sổ 131 năm — một trang | 410 / 685 | 1.274 / 1.763 | 1.594 / 2.196 |
| Lưu hoá đơn bán | 37 / 82 | 84 / 215 | 826 / 1.257 |
| Thao tác / giây | 38,9 | 44,0 | 42,1 |

  Cả hệ thống 22 → ~42 thao tác / giây (vòng lặp cũ ăn CPU của mọi yêu cầu khác).

## Danh sách chứng từ lấy từng trang (10/12/2026)

Danh sách một loại chứng từ (vd hoá đơn bán cả năm 74.862 chứng từ) trước bị cắt 10.000 dòng. Nay lấy từng trang; lật trang không lọc / sắp xếp đếm,
cộng tổng và cắt trang bằng SQL (erp_load, nén): HĐ cả năm trang đầu 106 ms (5,5 KB), trang 500: 348 ms; có lọc (đọc cả tập, lọc như lưới) 625 ms;
phiếu thu cả năm trang đầu 30 ms. Kiểu cũ (10.000 dòng): 223 ms / 509 KB.

## Tính lại giá xuất nhanh hơn (10/12/2026)

Tháng 12/2025 của erp_load (6.480 chứng từ xuất / nhập lại). Mỗi chứng từ trước ghi lại toàn bộ (xoá + ghi kho, bút toán, sổ cái) dù giá vốn không đổi, và
hỏi CSDL ~15 lượt (cách tính theo kho, tuỳ chọn, số lẻ loại tiền, mặt hàng, kiểm khoá phiên tính… mỗi chứng từ một lần). Nay: tham số đọc một lần cho cả
phiên; tính trong điểm lưu (savepoint), mọi giá trị ghi vào dòng hàng không đổi thì quay về điểm lưu, bỏ qua ghi lại (chứng từ ngoại tệ khi dùng tỷ giá ghi
sổ luôn ghi lại).

| Tháng 12 | Trước | Sau |
|---|---:|---:|
| Tính lại khi không có gì đổi | 42 s | 22 s |
| Sau một hoá đơn mua lùi ngày 01/12 (40 mặt hàng) | 44 s | 33 s |

Đối chiếu kết quả: mã băm sổ cái + kho + giá vốn từ 01/11 giống hệt giữa bản cũ và bản mới ở cả hai trường hợp (không đổi; sau hoá đơn lùi ngày — bản cũ
tính lại cùng dữ liệu). Cả năm ước ~4–6 phút (trước ~8 phút).
