#!/usr/bin/env bash
# Cài đặt / cập nhật Scarlet Sails ERP trên máy chủ Linux (Ubuntu/Debian, chạy bằng root, trong thư mục gói đã giải nén).
#   sudo ./install.sh --server-name erp.congty.vn        # lần đầu
#   sudo ./install.sh                                     # cập nhật bản mới (giữ cấu hình, giữ 5 bản cũ để quay lại)
#   sudo ./install.sh --rollback                          # quay lại bản trước
# Gói gồm: api/ (dotnet publish), web/ (vite build), các tệp trong deploy/.
# Bản mới không chạy được (kiểm /health sau khi khởi động) → tự quay lại bản đang chạy trước đó.
set -euo pipefail

APP=/opt/scarletsails-erp
ETC=/etc/scarletsails-erp
SERVICE=scarletsails-erp
SERVER_NAME=""
ROLLBACK=0
HERE="$(cd "$(dirname "$0")" && pwd)"

while [ $# -gt 0 ]; do
  case "$1" in
    --server-name) SERVER_NAME="$2"; shift 2 ;;
    --rollback) ROLLBACK=1; shift ;;
    *) echo "Tham số không hợp lệ: $1"; exit 2 ;;
  esac
done

[ "$(id -u)" -eq 0 ] || { echo "Chạy bằng root (sudo)."; exit 1; }

health() {
  for _ in $(seq 1 30); do
    if curl -fsS http://127.0.0.1:5190/health >/dev/null 2>&1; then return 0; fi
    sleep 2
  done
  return 1
}

switch_to() {   # đổi liên kết current sang bản $1 rồi khởi động lại
  ln -sfn "$1" "$APP/current.new" && mv -Tf "$APP/current.new" "$APP/current"
  systemctl restart "$SERVICE"
}

if [ "$ROLLBACK" -eq 1 ]; then
  cur="$(readlink -f "$APP/current")"
  prev="$(ls -1dt "$APP"/releases/* | grep -vx "$cur" | head -1 || true)"
  [ -n "$prev" ] || { echo "Không có bản trước để quay lại."; exit 1; }
  echo "Quay lại $prev"
  switch_to "$prev"
  health && echo "Đã quay lại bản trước." || { echo "Bản trước cũng không chạy — xem: journalctl -u $SERVICE -n 100"; exit 1; }
  exit 0
fi

[ -f "$HERE/../api/ScarletSails.Erp.Api.dll" ] || { echo "Không thấy api/ScarletSails.Erp.Api.dll cạnh thư mục deploy — chạy trong gói đã giải nén."; exit 1; }
command -v dotnet >/dev/null || { echo "Chưa cài ASP.NET Core Runtime 10 (gói aspnetcore-runtime-10.0)."; exit 1; }
command -v nginx >/dev/null || { echo "Chưa cài nginx."; exit 1; }

# 1. Người dùng hệ thống, thư mục
id scarletsails >/dev/null 2>&1 || useradd --system --home "$APP" --shell /usr/sbin/nologin scarletsails
mkdir -p "$APP/releases" "$ETC" /var/backups/scarletsails-erp
chown scarletsails:scarletsails /var/backups/scarletsails-erp

# 2. Cấu hình (chỉ tạo lần đầu; không bao giờ ghi đè)
if [ ! -f "$ETC/erp.env" ]; then
  install -m 600 -o root -g root "$HERE/erp.env.example" "$ETC/erp.env"
  key="$(openssl rand -base64 48 | tr -d '\n')"
  sed -i "s|^Jwt__Key=.*|Jwt__Key=$key|" "$ETC/erp.env"
  echo ">> Đã tạo $ETC/erp.env — sửa ConnectionStrings__Erp (mật khẩu Postgres) rồi chạy lại install.sh."
  exit 0
fi
grep -q '^ConnectionStrings__Erp=.*DOI_MAT_KHAU' "$ETC/erp.env" && { echo "Chưa sửa ConnectionStrings__Erp trong $ETC/erp.env."; exit 1; }

# 3. Chép bản mới
rel="$APP/releases/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$rel"
cp -a "$HERE/../api" "$rel/api"
cp -a "$HERE/../web" "$rel/web"
chown -R scarletsails:scarletsails "$rel"
prev="$(readlink -f "$APP/current" 2>/dev/null || true)"

# 4. systemd + nginx + sao lưu hằng đêm
install -m 644 "$HERE/scarletsails-erp.service" /etc/systemd/system/$SERVICE.service
install -m 755 "$HERE/backup-db.sh" /usr/local/bin/scarletsails-erp-backup
install -m 755 "$HERE/restore-drill.sh" /usr/local/bin/scarletsails-erp-restore-drill
# Giữ lịch đã sửa tay (vd thêm OFFSITE_CMD, bật khôi phục thử) khi cập nhật bản mới.
if [ ! -f /etc/cron.d/scarletsails-erp-backup ]; then
cat > /etc/cron.d/scarletsails-erp-backup <<CRON
# Sao lưu CSDL ERP 01:30 hằng đêm, giữ 14 ngày (đổi KEEP_DAYS trong lệnh). Kết quả hiện ở Hệ thống > Vận hành hệ thống.
# Chép ra ngoài máy chủ: thêm OFFSITE_CMD='...' trước ENV_FILE (xem deploy/README.md mục 5).
30 1 * * * root ENV_FILE=$ETC/erp.env KEEP_DAYS=14 /usr/local/bin/scarletsails-erp-backup >> /var/log/scarletsails-erp-backup.log 2>&1
# Khôi phục thử 03:00 ngày 1 hằng tháng — cần: sudo -u postgres psql -c 'ALTER USER erp CREATEDB;' rồi bỏ dấu # ở dòng dưới.
#0 3 1 * * root ENV_FILE=$ETC/erp.env /usr/local/bin/scarletsails-erp-restore-drill >> /var/log/scarletsails-erp-backup.log 2>&1
CRON
fi
install -D -m 644 "$HERE/nginx-security-headers.conf" /etc/nginx/snippets/scarletsails-erp-security.conf
if [ -n "$SERVER_NAME" ] || [ ! -f /etc/nginx/sites-available/$SERVICE ]; then
  [ -n "$SERVER_NAME" ] || { echo "Lần đầu cần --server-name <tên miền>."; exit 1; }
  sed "s/__SERVER_NAME__/$SERVER_NAME/" "$HERE/nginx-erp.conf" > /etc/nginx/sites-available/$SERVICE
  ln -sfn /etc/nginx/sites-available/$SERVICE /etc/nginx/sites-enabled/$SERVICE
fi
nginx -t
systemctl daemon-reload
systemctl enable "$SERVICE" >/dev/null

# 5. Sao lưu trước khi cập nhật (migration chạy khi API khởi động)
if [ -n "$prev" ]; then
  ENV_FILE="$ETC/erp.env" KEEP_DAYS=14 /usr/local/bin/scarletsails-erp-backup || { echo "Sao lưu trước cập nhật lỗi — dừng."; exit 1; }
fi

# 6. Chuyển sang bản mới, kiểm sức khoẻ; lỗi thì quay lại
switch_to "$rel"
if health; then
  systemctl reload nginx
  echo "Đã chạy bản $(basename "$rel")."
  ls -1dt "$APP"/releases/* | tail -n +6 | xargs -r rm -rf   # giữ 5 bản gần nhất
else
  echo "Bản mới không chạy được (xem journalctl -u $SERVICE -n 100)."
  if [ -n "$prev" ]; then
    echo "Quay lại $prev"; switch_to "$prev"; health && echo "Đã quay lại bản trước." || true
    echo "Nếu migration đã đổi CSDL: khôi phục bản sao lưu mới nhất bằng restore-db.sh."
  fi
  exit 1
fi
