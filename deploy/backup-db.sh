#!/usr/bin/env bash
# Sao lưu CSDL Scarlet Sails ERP bằng pg_dump (định dạng custom, nén) rồi kiểm tệp đọc lại được; xoá bản cũ quá KEEP_DAYS ngày.
#   ENV_FILE=/etc/scarletsails-erp/erp.env KEEP_DAYS=14 ./backup-db.sh
#   PGURI='postgresql://erp:...@127.0.0.1:5432/scarletsails_erp' BACKUP_DIR=/tmp/bk ./backup-db.sh
# Chuỗi kết nối lấy từ ConnectionStrings__Erp trong ENV_FILE (dạng Host=...;Port=...;Database=...;Username=...;Password=...).
# Tệp đính kèm lưu ra thư mục (Attachments__Store=disk, Attachments__Path trong ENV_FILE, hoặc ATTACH_DIR=...): nén thư mục đó cùng lúc (.tar.gz).
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/var/backups/scarletsails-erp}"
KEEP_DAYS="${KEEP_DAYS:-14}"

if [ -z "${PGURI:-}" ]; then
  [ -n "${ENV_FILE:-}" ] && [ -f "$ENV_FILE" ] || { echo "Cần ENV_FILE (tệp erp.env) hoặc PGURI."; exit 1; }
  cs="$(grep -E '^ConnectionStrings__Erp=' "$ENV_FILE" | head -1 | cut -d= -f2-)"
  [ -n "$cs" ] || { echo "Không thấy ConnectionStrings__Erp trong $ENV_FILE."; exit 1; }
  get() { echo "$cs" | tr ';' '\n' | grep -i "^$1=" | head -1 | cut -d= -f2-; }
  export PGHOST="$(get Host)" PGPORT="$(get Port)" PGDATABASE="$(get Database)" PGUSER="$(get Username)" PGPASSWORD="$(get Password)"
  PGPORT="${PGPORT:-5432}"
  target=()
else
  target=("$PGURI")
fi

mkdir -p "$BACKUP_DIR"
db="${PGDATABASE:-erp}"
[ -z "${PGURI:-}" ] || db="$(echo "$PGURI" | sed -E 's|.*/([^/?]+).*|\1|')"
file="$BACKUP_DIR/${db}_$(date +%Y%m%d_%H%M%S).dump"

pg_dump --format=custom --compress=6 --no-owner --no-privileges --file="$file.part" ${target[@]+"${target[@]}"}
# Kiểm bản sao lưu đọc được (mục lục đầy đủ) trước khi coi là thành công.
pg_restore --list "$file.part" > /dev/null
mv "$file.part" "$file"
echo "$(date '+%F %T') sao lưu $file ($(du -h "$file" | cut -f1))"

find "$BACKUP_DIR" -maxdepth 1 -name "${db}_*.dump" -mtime "+$KEEP_DAYS" -print -delete

# Thư mục tệp đính kèm (086) — khôi phục: giải nén về đúng Attachments__Path rồi khôi phục CSDL cùng thời điểm.
if [ -z "${ATTACH_DIR:-}" ] && [ -n "${ENV_FILE:-}" ] && [ -f "$ENV_FILE" ] && grep -qiE '^Attachments__Store=disk' "$ENV_FILE"; then
  ATTACH_DIR="$(grep -E '^Attachments__Path=' "$ENV_FILE" | head -1 | cut -d= -f2-)"
fi
if [ -n "${ATTACH_DIR:-}" ] && [ -d "$ATTACH_DIR" ]; then
  afile="$BACKUP_DIR/${db}_attachments_$(date +%Y%m%d_%H%M%S).tar.gz"
  tar -czf "$afile.part" -C "$ATTACH_DIR" .
  tar -tzf "$afile.part" > /dev/null
  mv "$afile.part" "$afile"
  echo "$(date '+%F %T') sao lưu tệp đính kèm $afile ($(du -h "$afile" | cut -f1))"
  find "$BACKUP_DIR" -maxdepth 1 -name "${db}_attachments_*.tar.gz" -mtime "+$KEEP_DAYS" -print -delete
fi

# Khoá mã hoá Data Protection (182 — bí mật xác thực 2 lớp mã hoá trong CSDL): mất khoá thì bản sao lưu CSDL khôi phục được nhưng người dùng phải cài lại 2 lớp.
# Khôi phục: giải nén về đúng DataProtection__KeysPath trước khi chạy dịch vụ.
if [ -z "${DP_KEYS_DIR:-}" ] && [ -n "${ENV_FILE:-}" ] && [ -f "$ENV_FILE" ]; then
  DP_KEYS_DIR="$(grep -E '^DataProtection__KeysPath=' "$ENV_FILE" | head -1 | cut -d= -f2-)"
fi
if [ -n "${DP_KEYS_DIR:-}" ] && [ -d "$DP_KEYS_DIR" ]; then
  kfile="$BACKUP_DIR/${db}_dpkeys_$(date +%Y%m%d_%H%M%S).tar.gz"
  tar -czf "$kfile.part" -C "$DP_KEYS_DIR" .
  mv "$kfile.part" "$kfile"
  chmod 600 "$kfile"
  find "$BACKUP_DIR" -maxdepth 1 -name "${db}_dpkeys_*.tar.gz" -mtime "+$KEEP_DAYS" -print -delete
fi
