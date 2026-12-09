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

## Còn lại / khuyến nghị

- JSON rất lớn: sổ chi tiết TK 131 cả năm 63 MB, theo dõi thanh toán hoá đơn bán cả năm 27 MB, bảng kê chứng từ một tháng 18 MB — chạy được
  nhưng tốn bộ nhớ trình duyệt; nên xem theo khách / tháng, hoặc sau này phân trang phía máy chủ / xuất Excel thẳng.
- Tính lại giá xuất cả năm nằm trong một giao dịch ~8 phút (giữ khoá chứng từ mua bán): chạy theo tháng hoặc ngoài giờ.
- Số chứng từ cấp liên tục (khoá dòng `voucher_sequences` tới khi lưu xong): nhiều người lưu cùng loại chứng từ cùng lúc sẽ xếp hàng
  (~50–90 ms mỗi hoá đơn bán) — đủ cho vài chục người dùng; chưa cần đổi.
- Máy chủ thật: `shared_buffers` ≥ 25% RAM (dev đang 128 MB < CSDL 492 MB), đặt `work_mem` 16–32 MB cho báo cáo lớn.
- Chưa đo: nhiều người dùng đồng thời trên giao diện, máy chủ Linux thật, dữ liệu nhiều năm (chạy `gen_load.py` thêm năm với `--year`).
