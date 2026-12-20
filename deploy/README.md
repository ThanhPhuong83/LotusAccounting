# Triển khai Scarlet Sails ERP lên máy chủ Linux

Máy chủ Ubuntu 22.04/24.04 (hoặc Debian 12) với: ASP.NET Core Runtime 10, PostgreSQL 17, nginx. API chạy dịch vụ systemd
`scarletsails-erp` ở `127.0.0.1:5190`, nginx phục vụ web và chuyển `/api/` sang API.

## 1. Đóng gói (máy dev, Windows)

```powershell
git status                                   # gói lấy từ cây làm việc — đừng để phần sửa dở
powershell -File deploy/build.ps1            # chạy test rồi đóng gói; -SkipTests để bỏ test
```

Kết quả `out/scarletsails-erp-<ngày giờ>.tar.gz` gồm `api/` (linux-x64, cần runtime trên máy chủ), `web/`, `deploy/`.
Máy chặn chạy script PowerShell thì chạy từng bước như trong `build.ps1` (dotnet publish, `npm run build`, tar).

## 2. Chuẩn bị máy chủ (một lần)

```bash
sudo apt install -y nginx postgresql-17 aspnetcore-runtime-10.0     # tuỳ nguồn gói của bản phân phối
sudo apt install -y tesseract-ocr tesseract-ocr-vie                  # nhận dạng chữ PDF hoá đơn ảnh quét (tuỳ chọn)
sudo -u postgres psql -c "create user erp with password 'MẬT_KHẨU_MẠNH'"
sudo -u postgres psql -c "create database scarletsails_erp owner erp encoding 'UTF8' locale_provider 'builtin' builtin_locale 'C.UTF-8' template template0"
```

Locale `builtin C.UTF-8` (PostgreSQL 17): so sánh chuỗi theo mã như `C` nên các báo cáo lọc tài khoản `like '131%'` dùng được chỉ mục, vẫn đổi chữ hoa /
thường tiếng Việt đúng. CSDL theo locale mặc định của máy (en_US / vi_VN) vẫn chạy, chỉ chậm hơn ở báo cáo lọc theo tài khoản khi dữ liệu lớn
(kiểm thử tải: docs/KIEM_THU_TAI.md); muốn đổi thì sao lưu rồi `restore-db.sh` sang CSDL mới (tạo sẵn đúng locale này).

Tesseract: có `tesseract` trên PATH (kèm gói tiếng Việt) thì nhập gói hoá đơn mua tự nhận dạng chữ PDF ảnh quét (không có lớp chữ) để ghép với XML —
kiểm `tesseract --list-langs` có `vie`. Không cài thì bỏ qua (PDF ảnh quét để người dùng tự chọn hoá đơn). Cấu hình khác trong erp.env: `Ocr__Tesseract`
(đường dẫn), `Ocr__Tessdata` (thư mục *.traineddata), `Ocr__Languages` (mặc định `vie+eng`), `Ocr__Enabled=false` để tắt.
PDF không có ảnh quét lẫn lớp chữ (chữ đổi thành hình vẽ) được dựng trang thành ảnh bằng PDFium — thư viện đi kèm gói (libpdfium.so, libSkiaSharp.so trong
thư mục api), không cần cài thêm.

## 3. Cài lần đầu

```bash
mkdir erp && tar -xzf scarletsails-erp-*.tar.gz -C erp && cd erp/deploy
sudo ./install.sh --server-name erp.congty.vn     # lần 1: tạo /etc/scarletsails-erp/erp.env (có sẵn Jwt__Key ngẫu nhiên) rồi dừng
sudo nano /etc/scarletsails-erp/erp.env           # sửa ConnectionStrings__Erp (mật khẩu ở bước 2), Seed__AdminPassword, Seed__CompanyName
sudo ./install.sh --server-name erp.congty.vn     # lần 2: cài và chạy
sudo certbot --nginx -d erp.congty.vn             # bật HTTPS
```

Lần đầu API tự tạo bảng, tài khoản `admin` (mật khẩu `Seed__AdminPassword`, để trống thì sinh ngẫu nhiên — xem
`journalctl -u scarletsails-erp | grep admin`) và một đơn vị với hệ thống tài khoản mẫu. Đổi mật khẩu admin ngay khi vào.

## 4. Cập nhật bản mới

```bash
mkdir erp-new && tar -xzf scarletsails-erp-*.tar.gz -C erp-new && cd erp-new/deploy
sudo ./install.sh
```

`install.sh` sao lưu CSDL trước, chép bản mới vào `/opt/scarletsails-erp/releases/<ngày giờ>`, đổi `current`, khởi động lại và
kiểm `/health`; không chạy được thì tự quay lại bản trước. Giữ 5 bản gần nhất. Quay lại tay: `sudo ./install.sh --rollback`
(nếu bản mới đã chạy migration đổi CSDL, khôi phục bản sao lưu ngay trước cập nhật — mục 5).

### Header bảo vệ trình duyệt (từ bản 20/12/2026)

Cập nhật bản mới không sửa cấu hình nginx đang chạy (tệp này đã được certbot thêm phần HTTPS). Máy chủ cài từ trước làm tay một lần:

```bash
sudo install -D -m 644 deploy/nginx-security-headers.conf /etc/nginx/snippets/scarletsails-erp-security.conf
sudo cp /etc/nginx/sites-available/scarletsails-erp ~/scarletsails-erp.nginx.bak
sudo nano /etc/nginx/sites-available/scarletsails-erp
#   trong khối server:                                   server_tokens off;
#   dòng đầu của location = /robots.txt, /assets/ và /:  include /etc/nginx/snippets/scarletsails-erp-security.conf;
sudo nginx -t && sudo systemctl reload nginx
curl -sI https://erp.congty.vn/ | grep -iE "strict-transport|x-frame|content-security|nosniff"     # phải đủ 4 dòng
```

Không thêm dòng `include` vào `location /api/` — ứng dụng tự gửi header cho API.

### Web ESS — app điện thoại bản web (từ bản có thư mục `web/ess`)

Gói có `web/ess` (dựng từ `mobile/`) thì Web ESS mở ở `https://<tên miền>/ess/`. Khối `location /` cũ đã phục vụ được; máy chủ cài từ trước
thêm tay một lần khối `location /ess/` (chép nguyên từ `deploy/nginx-erp.conf`, đặt **trước** `location /`) để tệp `.wasm` đúng kiểu và không bị lưu đệm cũ:

```bash
sudo cp /etc/nginx/sites-available/scarletsails-erp ~/scarletsails-erp.nginx.bak
sudo nano /etc/nginx/sites-available/scarletsails-erp      # dán khối location /ess/ { ... } vào CẢ khối server 443 (certbot thêm) lẫn khối 80 nếu khối 80 còn phục vụ trang
sudo nginx -t && sudo systemctl reload nginx
curl -sI https://erp.congty.vn/ess/canvaskit/canvaskit.wasm | grep -i content-type    # application/wasm
```

App điện thoại Android / iOS không cần gì ở nginx (gọi `/api/` như web). Thông báo đẩy: xem `mobile/README.md` mục "Bật thông báo đẩy".

## 5. Sao lưu, khôi phục

- Tự động 01:30 hằng đêm (`/etc/cron.d/scarletsails-erp-backup`), giữ 14 ngày ở `/var/backups/scarletsails-erp`,
  nhật ký `/var/log/scarletsails-erp-backup.log`. Mỗi bản được đọc lại (`pg_restore --list`) trước khi giữ.
- Sao lưu tay: `sudo ENV_FILE=/etc/scarletsails-erp/erp.env scarletsails-erp-backup`.
- **Nên chép thư mục sao lưu ra máy khác** (rsync / ổ mạng / kho đối tượng) — sao lưu cùng máy không chống được hỏng ổ đĩa. Đặt `OFFSITE_CMD` trong dòng lịch,
  script chạy lệnh đó sau khi sao lưu xong (có sẵn `$BACKUP_DIR`, `$BACKUP_FILES` = các tệp vừa tạo) và ghi kết quả chép:
  ```
  30 1 * * * root OFFSITE_CMD='rclone copy "$BACKUP_DIR" remote:erp-backup --max-age 1d' ENV_FILE=/etc/scarletsails-erp/erp.env KEEP_DAYS=14 /usr/local/bin/scarletsails-erp-backup >> /var/log/scarletsails-erp-backup.log 2>&1
  ```
  Bản nén khoá mã hoá (`*_dpkeys_*.tar.gz`) chỉ chép tới nơi riêng quản trị đọc được.
- **Theo dõi trong phần mềm** (Hệ thống › Vận hành hệ thống): mỗi lần sao lưu (thành công / lỗi ở bước nào) ghi vào bảng `ops_backup_runs`, kèm
  số dòng từng bảng đếm cùng ảnh chụp dữ liệu với bản dump (`<bản>.dump.manifest.json`), mã băm sha256 từng tệp đính kèm (`*_attachments_*.sha256`),
  trạng thái chép ra ngoài, % trống của ổ chứa bản sao lưu. Màn hình cảnh báo (và gửi email) khi quá 26 giờ không có bản mới, bản cuối lỗi,
  chưa chép ra ngoài, ổ sắp đầy, chưa khôi phục thử trong 90 ngày — ngưỡng đổi được trên màn hình. `COUNT_ROWS=0` bỏ đếm dòng (CSDL rất lớn), `RECORD=0` không ghi.
- **Khôi phục thử** (chứng minh bản sao lưu dùng được): `restore-drill.sh` khôi phục bản mới nhất (hoặc bản chỉ định) vào CSDL tạm `<tên>_restoredrill`,
  so số dòng từng bảng với manifest, giải nén tệp đính kèm ra thư mục tạm và kiểm mã băm từng tệp, ghi kết quả, rồi xoá CSDL / thư mục tạm.
  Người dùng CSDL cần quyền tạo CSDL (`sudo -u postgres psql -c 'ALTER USER erp CREATEDB;'`, hoặc đặt `DRILL_PGUSER` / `DRILL_PGPASSWORD` riêng cho bước tạo / xoá).
  Chạy tay: `sudo ENV_FILE=/etc/scarletsails-erp/erp.env scarletsails-erp-restore-drill`; hằng tháng: bỏ dấu `#` ở dòng khôi phục thử trong
  `/etc/cron.d/scarletsails-erp-backup` (03:00 ngày 1). Cần chỗ trống bằng một bản CSDL; chạy ngoài giờ.
- **Chống quét dữ liệu** (Hệ thống › Phiên đăng nhập › Chống quét dữ liệu): mặc định bật — 1.200 lượt gọi / phút mỗi tài khoản, 3.000 lượt / phút mỗi IP,
  cảnh báo khi một tài khoản đọc quá 3.000 lượt hoặc mở quá 600 bản ghi theo mã trong 10 phút, chặn bot AI tự khai tên; hạn mức xuất mỗi ngày mặc định tắt.
  Bộ đếm nằm trong bộ nhớ của tiến trình API (chạy nhiều máy chủ API thì mỗi máy đếm riêng). Máy chủ tích hợp nội bộ gọi API nhiều → thêm IP của nó vào
  "Dải IP miễn". nginx-erp.conf có lớp ngoài: chặn bot AI theo User-Agent, 50 lượt / giây mỗi IP (cho dồn 200), `X-Robots-Tag`; web có robots.txt + noindex.
  Email cảnh báo gửi người nhận của Nhật ký lỗi hệ thống (trống: quản trị có email). Chặn nhầm không vào được màn cấu hình: `ScrapeGuard__Disabled=true` trong erp.env.
- Tệp đính kèm chứng từ (PDF / ảnh hoá đơn, hợp đồng, tối đa 10 MB / tệp) nằm trong CSDL (bảng `attachment_data`) nên có sẵn trong bản sao lưu —
  dung lượng CSDL và bản sao lưu tăng theo số tệp; xem nhanh: `select pg_size_pretty(sum(size_bytes)) from attachments;`.
  nginx `client_max_body_size 25m` đã đủ cho một tệp 10 MB và một gói hoá đơn ZIP ≤ 25 MB; gói 25–100 MB web tự gửi từng phần 8 MB (`upload_parts`, phần bỏ dở tự xoá sau 1 ngày). Xuất Excel bảng lớn:
  web nén gzip dữ liệu gửi lên (190 nghìn dòng ~3,4 MB) nên không cần nâng giới hạn này.
  Tệp gói hoá đơn chưa lập chứng từ giữ tạm ở `attachment_staging` (tự xoá sau 1 ngày, tối đa 1 GB / đơn vị).
- Dung lượng tệp lớn (CSDL nặng, sao lưu lâu): đặt `Attachments__Store=disk` + `Attachments__Path=/var/lib/scarletsails-erp/attachments` trong erp.env
  (tạo thư mục, chủ là người dùng chạy dịch vụ, quyền 700), khởi động lại dịch vụ → tệp MỚI lưu ra thư mục ({đơn vị}/{2 ký tự đầu SHA-256}/{SHA-256});
  tệp cũ chuyển ra bằng nút "Chuyển … tệp cũ ra thư mục" ở màn Dung lượng tệp đính kèm (quản trị). `backup-db.sh` tự nén thư mục đó kèm bản sao lưu CSDL
  — khôi phục cả hai cùng thời điểm. Tệp không còn dùng (đã xoá) được dọn sau 1 ngày. Đã lưu ra thư mục thì không quay lại CSDL được (đổi lại cấu hình
  sẽ không đọc được tệp trong thư mục).
- Hoặc lưu lên **kho đối tượng S3 / tương thích S3**: `Attachments__Store=s3` + `Attachments__S3__Bucket`, `__Region`, `__AccessKey`, `__SecretKey`
  (`__ServiceUrl` cho MinIO / Wasabi / R2..., mặc định đường dẫn kiểu path-style) trong erp.env — xem erp.env.example. Khoá {đơn vị}/{2 ký tự SHA}/{SHA-256};
  tệp cũ trong CSDL (và trong thư mục nếu còn `Attachments__Path`) chuyển lên bằng nút ở màn Dung lượng tệp đính kèm; tệp trong thư mục cũ không tự xoá.
  Sao lưu: bật versioning / sao chép của kho (backup-db.sh chỉ chép thư mục). Việc dọn chỉ xoá khoá đúng dạng trên của ERP, đã cũ hơn 1 ngày.
- Khôi phục vào CSDL mới (không ghi đè CSDL đang chạy):
  ```bash
  sudo ENV_FILE=/etc/scarletsails-erp/erp.env ./restore-db.sh /var/backups/scarletsails-erp/scarletsails_erp_<…>.dump scarletsails_erp_khoiphuc
  ```
  Kiểm số liệu, rồi sửa `Database=` trong `ConnectionStrings__Erp` và `sudo systemctl restart scarletsails-erp`.

## 6. Theo dõi

- Hệ thống › **Vận hành hệ thống** (quản trị): sao lưu / khôi phục thử, tác vụ nền (lần chạy cuối, lỗi, quá hạn, nút Chạy ngay, lịch sử),
  số lỗi hệ thống 24 giờ, ổ đĩa máy chủ ứng dụng, dung lượng CSDL; email cảnh báo (không gửi lặp, nhắc lại sau 24 giờ, báo khi đã ổn).
  Tác vụ nền bật / tắt / chu kỳ vẫn theo erp.env (vd `Intra__Enabled=false`, `EInvoiceSync__IntervalSeconds=600`, `Ops__CheckIntervalMinutes=5`,
  `Ops__MonitorEnabled=false`).
- Xuất nền báo cáo phân tích (bảng lớn): `ReportExport__Workers` (số việc chạy cùng lúc mỗi máy chủ, mặc định 1, 0 = tắt — web xuất ngay như cũ),
  `ReportExport__KeepHours` (giữ tệp, mặc định 24), `ReportExport__TimeoutMinutes` (mặc định 30), `ReportExport__MaxActivePerUser` (mặc định 3),
  `ReportExport__CsvMaxRows` (CSV liệt kê từng dòng, mặc định 5.000.000), `ReportExport__CsvZipAboveMB` (CSV lớn hơn thì nén zip, mặc định 20, 0 = không nén).
  CSV ghi tạm ra thư mục tạm của hệ điều hành trước khi lưu — cần chỗ trống tương ứng.
  PDF bảng lớn: `ReportExport__PdfRowsPerFile` (dòng mỗi tệp, mặc định và tối đa 10.000), `ReportExport__PdfMaxFiles` (số tệp tối đa một lần, mặc định 50);
  nhiều tệp được gói zip.
  Tệp nằm trong CSDL (bảng `report_exports`) đến khi tác vụ "Dọn tệp xuất nền" xoá; nhiều máy chủ dùng chung hàng chờ được.
- `systemctl status scarletsails-erp`, `journalctl -u scarletsails-erp -f`
- `curl http://127.0.0.1:5190/health`
- Thư điện tử (nhắc việc CRM, gửi hoá đơn): cấu hình trong phần mềm (Hệ thống › Cấu hình thư điện tử); mật khẩu SMTP đặt bằng
  biến trong `erp.env` theo tên ghi ở màn cấu hình, rồi `systemctl restart scarletsails-erp`.

## Bí mật

Không có mật khẩu / khoá nào trong repo hay trong gói: mọi bí mật nằm ở `/etc/scarletsails-erp/erp.env` (quyền 600) trên máy chủ.
