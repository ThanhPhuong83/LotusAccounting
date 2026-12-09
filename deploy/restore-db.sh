#!/usr/bin/env bash
# Khôi phục bản sao lưu vào MỘT CSDL MỚI (không ghi đè CSDL đang chạy):
#   ENV_FILE=/etc/scarletsails-erp/erp.env ./restore-db.sh /var/backups/scarletsails-erp/scarletsails_erp_20261208_013000.dump scarletsails_erp_khoiphuc
# Kiểm số liệu trên CSDL mới; muốn dùng thì sửa Database= trong ConnectionStrings__Erp rồi: systemctl restart scarletsails-erp.
set -euo pipefail

file="${1:?Cần đường dẫn tệp .dump}"
newdb="${2:?Cần tên CSDL mới để khôi phục vào}"
[ -f "$file" ] || { echo "Không thấy $file"; exit 1; }

if [ -z "${PGURI:-}" ]; then
  [ -n "${ENV_FILE:-}" ] && [ -f "$ENV_FILE" ] || { echo "Cần ENV_FILE (tệp erp.env) hoặc PGURI (không kèm tên CSDL)."; exit 1; }
  cs="$(grep -E '^ConnectionStrings__Erp=' "$ENV_FILE" | head -1 | cut -d= -f2-)"
  get() { echo "$cs" | tr ';' '\n' | grep -i "^$1=" | head -1 | cut -d= -f2-; }
  export PGHOST="$(get Host)" PGPORT="$(get Port)" PGUSER="$(get Username)" PGPASSWORD="$(get Password)"
  PGPORT="${PGPORT:-5432}"
fi

current="$(echo "${cs:-}" | tr ';' '\n' | grep -i '^Database=' | cut -d= -f2- || true)"
[ "$newdb" != "$current" ] || { echo "Không khôi phục đè CSDL đang chạy ($current) — chọn tên khác."; exit 1; }

# Locale builtin C.UTF-8 (PostgreSQL 17): lọc tài khoản like '131%' dùng được chỉ mục — xem deploy/README.md.
createdb ${PGURI:+--maintenance-db="$PGURI/postgres"} --template=template0 --encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8 "$newdb"
pg_restore --no-owner --no-privileges --exit-on-error --dbname="${PGURI:+$PGURI/}$newdb" "$file"
echo "Đã khôi phục vào CSDL $newdb."
