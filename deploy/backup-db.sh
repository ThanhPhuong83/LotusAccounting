#!/usr/bin/env bash
# Sao lưu CSDL Scarlet Sails ERP bằng pg_dump (định dạng custom, nén) rồi kiểm tệp đọc lại được; xoá bản cũ quá KEEP_DAYS ngày.
#   ENV_FILE=/etc/scarletsails-erp/erp.env KEEP_DAYS=14 ./backup-db.sh
#   PGURI='postgresql://erp:...@127.0.0.1:5432/scarletsails_erp' BACKUP_DIR=/tmp/bk ./backup-db.sh
# Chuỗi kết nối lấy từ ConnectionStrings__Erp trong ENV_FILE (dạng Host=...;Port=...;Database=...;Username=...;Password=...).
# Tệp đính kèm lưu ra thư mục (Attachments__Store=disk, Attachments__Path trong ENV_FILE, hoặc ATTACH_DIR=...): nén thư mục đó cùng lúc (.tar.gz)
# kèm tệp mã băm sha256 từng tệp (.sha256) để khôi phục thử kiểm được.
#
# 193 — theo dõi ở màn Hệ thống › Vận hành hệ thống:
#   * Số dòng từng bảng đếm CÙNG ảnh chụp dữ liệu với pg_dump (pg_export_snapshot), ghi vào <bản dump>.manifest.json — restore-drill.sh so lại.
#   * Mỗi lần chạy (thành công / lỗi) ghi một dòng vào bảng ops_backup_runs của chính CSDL (RECORD=0 để không ghi).
#   * OFFSITE_CMD: lệnh chép bản sao lưu ra ngoài máy chủ, chạy bằng bash sau khi sao lưu xong, có sẵn biến BACKUP_DIR và BACKUP_FILES
#     (các tệp vừa tạo, cách nhau dấu cách). Vd: OFFSITE_CMD='rclone copy "$BACKUP_DIR" remote:erp-backup --max-age 1d'
#     hoặc OFFSITE_CMD='for f in $BACKUP_FILES; do aws s3 cp "$f" s3://erp-backup/; done'. Không đặt → ghi "chưa chép ra ngoài" (màn hình cảnh báo).
#   * COUNT_ROWS=0 bỏ đếm số dòng (CSDL rất lớn; khôi phục thử khi đó chỉ kiểm khôi phục được).
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/var/backups/scarletsails-erp}"
KEEP_DAYS="${KEEP_DAYS:-14}"
RECORD="${RECORD:-1}"
COUNT_ROWS="${COUNT_ROWS:-1}"
export PGCLIENTENCODING=UTF8

if [ -z "${PGURI:-}" ]; then
  [ -n "${ENV_FILE:-}" ] && [ -f "$ENV_FILE" ] || { echo "Cần ENV_FILE (tệp erp.env) hoặc PGURI."; exit 1; }
  cs="$(grep -E '^ConnectionStrings__Erp=' "$ENV_FILE" | head -1 | cut -d= -f2- | tr -d '\r')"
  [ -n "$cs" ] || { echo "Không thấy ConnectionStrings__Erp trong $ENV_FILE."; exit 1; }
  get() { echo "$cs" | tr ';' '\n' | grep -i "^$1=" | head -1 | cut -d= -f2-; }
  export PGHOST="$(get Host)" PGPORT="$(get Port)" PGDATABASE="$(get Database)" PGUSER="$(get Username)" PGPASSWORD="$(get Password)"
  PGPORT="${PGPORT:-5432}"
  target=()
else
  target=("$PGURI")
fi
envval() { [ -n "${ENV_FILE:-}" ] && [ -f "$ENV_FILE" ] && grep -E "^$1=" "$ENV_FILE" | head -1 | cut -d= -f2- | tr -d '\r' || true; }

mkdir -p "$BACKUP_DIR"
# GNU tar coi "C:/..." là máy từ xa — Windows (Git Bash) cần --force-local.
tarlocal=(); case "$BACKUP_DIR" in *:*) tarlocal=(--force-local) ;; esac
db="${PGDATABASE:-erp}"
[ -z "${PGURI:-}" ] || db="$(echo "$PGURI" | sed -E 's|.*/([^/?]+).*|\1|')"
ts="$(date +%Y%m%d_%H%M%S)"
file="$BACKUP_DIR/${db}_${ts}.dump"
manifest="$file.manifest.json"
started="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
now_ms() { date +%s%3N; }
t0=$(now_ms)
errlog="$(mktemp)"
stage="khởi động"
files=()
tables_count="" rows_total="" counts="{}" files_count="" files_bytes="" offsite_status="skipped" offsite_note=""

# Cắt chuỗi theo byte có thể cắt giữa ký tự UTF-8 — bỏ phần hỏng trước khi gửi vào CSDL.
clean() { if command -v iconv > /dev/null; then iconv -f UTF-8 -t UTF-8 -c; else cat; fi; }
q() { local v="${1//\'/\'\'}"; printf "'%s'" "$v"; }
psqlq() { psql -X -q -At -v ON_ERROR_STOP=1 ${target[@]+"${target[@]}"} "$@"; }

# Ghi lịch sử vào ops_backup_runs — lỗi ghi không làm hỏng bản sao lưu.
record() {
  [ "$RECORD" = "1" ] || return 0
  local status="$1" message="$2" size="" disk=""
  [ -f "$file" ] && size="$(wc -c < "$file" | tr -d ' ')"
  disk="$(df -P "$BACKUP_DIR" 2>/dev/null | awk 'NR==2 { gsub("%", "", $5); print 100 - $5 }')"
  # Giá trị đưa thẳng vào câu lệnh (chuỗi SQL, nhân đôi dấu nháy) qua stdin: tham số dòng lệnh của psql trên Windows làm hỏng chữ có dấu.
  psqlq <<SQL \
    || echo "Cảnh báo: không ghi được lịch sử sao lưu vào ops_backup_runs (CSDL chưa nâng cấp 193 hoặc không kết nối được)." >&2
insert into ops_backup_runs (kind, started_at, status, host, db_name, file_path, size_bytes, tables_count, rows_total, files_count, files_bytes,
                             duration_ms, offsite_status, offsite_note, disk_free_pct, message, details)
values ('backup', $(q "$started")::timestamptz, $(q "$status"), $(q "$(hostname)"), current_database(), nullif($(q "$( [ -f "$file" ] && echo "$file" )"), ''),
        nullif($(q "$size"), '')::bigint, nullif($(q "$tables_count"), '')::int, nullif($(q "$rows_total"), '')::bigint, nullif($(q "$files_count"), '')::int,
        nullif($(q "$files_bytes"), '')::bigint, $(( $(now_ms) - t0 )), $(q "$offsite_status"), nullif($(q "$offsite_note"), ''),
        nullif($(q "$disk"), '')::numeric, nullif($(q "$message"), ''), nullif($(q "$counts"), '{}')::jsonb);
SQL
}

on_error() {
  local rc=$?
  trap - ERR
  local detail; detail="$(tail -n 8 "$errlog" 2>/dev/null | tr -d '\r' | tr '\n' ' ' | cut -c1-1500 | clean | sed 's/ *$//' || true)"
  echo "$(date '+%F %T') sao lưu LỖI ở bước: $stage" >&2
  rm -f "$file.part"
  record error "Lỗi ở bước $stage (mã $rc)${detail:+: $detail}"
  rm -f "$errlog"
  exit "$rc"
}
trap on_error ERR

# 1) Mở giao dịch REPEATABLE READ, xuất ảnh chụp; pg_dump và phép đếm dùng chung ảnh chụp đó → số dòng khớp đúng bản dump.
stage="mở ảnh chụp dữ liệu"
coproc SNAP { psql -X -q -At -v ON_ERROR_STOP=1 ${target[@]+"${target[@]}"} 2>>"$errlog"; }
echo "begin isolation level repeatable read; select pg_export_snapshot();" >&"${SNAP[1]}"
IFS= read -r snapshot <&"${SNAP[0]}"
snapshot="${snapshot%$'\r'}"
[ -n "$snapshot" ] || { echo "Không lấy được ảnh chụp dữ liệu." >>"$errlog"; false; }

stage="pg_dump"
pg_dump --format=custom --compress=6 --no-owner --no-privileges --snapshot="$snapshot" --file="$file.part" ${target[@]+"${target[@]}"} 2>>"$errlog"

if [ "$COUNT_ROWS" = "1" ]; then
  stage="đếm số dòng từng bảng"
  # Một dòng: số bảng|tổng số dòng|{bảng: số dòng}.
  echo "select count(*) || '|' || coalesce(sum(n), 0) || '|' || coalesce(json_object_agg(t, n order by t), '{}') from (select c.relname as t, (xpath('/row/n/text()', query_to_xml(format('select count(*) as n from %I.%I', ns.nspname, c.relname), false, true, '')))[1]::text::bigint as n from pg_class c join pg_namespace ns on ns.oid = c.relnamespace where c.relkind = 'r' and ns.nspname = 'public') x;" >&"${SNAP[1]}"
  IFS= read -r line <&"${SNAP[0]}"
  line="${line%$'\r'}"
  tables_count="${line%%|*}"; line="${line#*|}"
  rows_total="${line%%|*}"; counts="${line#*|}"
fi
echo "commit;" >&"${SNAP[1]}"
eval "exec ${SNAP[1]}>&-"
wait "${SNAP_PID:-}" 2>/dev/null || true

# 2) Kiểm bản sao lưu đọc được (mục lục đầy đủ) trước khi coi là thành công.
stage="kiểm bản dump (pg_restore --list)"
pg_restore --list "$file.part" > /dev/null 2>>"$errlog"
mv "$file.part" "$file"
files+=("$file")
echo "$(date '+%F %T') sao lưu $file ($(du -h "$file" | cut -f1))"

find "$BACKUP_DIR" -maxdepth 1 -name "${db}_*.dump" -mtime "+$KEEP_DAYS" -print -delete
find "$BACKUP_DIR" -maxdepth 1 -name "${db}_*.dump.manifest.json" -mtime "+$KEEP_DAYS" -print -delete

# 3) Thư mục tệp đính kèm (086) — khôi phục: giải nén về đúng Attachments__Path rồi khôi phục CSDL cùng thời điểm.
afile="" hfile=""
if [ -z "${ATTACH_DIR:-}" ] && [ "$(envval Attachments__Store | tr 'A-Z' 'a-z')" = "disk" ]; then
  ATTACH_DIR="$(envval Attachments__Path)"
fi
if [ -n "${ATTACH_DIR:-}" ] && [ -d "$ATTACH_DIR" ]; then
  stage="nén tệp đính kèm"
  afile="$BACKUP_DIR/${db}_attachments_${ts}.tar.gz"
  hfile="$BACKUP_DIR/${db}_attachments_${ts}.sha256"
  (cd "$ATTACH_DIR" && find . -type f -print0 | sort -z | xargs -0 -r sha256sum) > "$hfile" 2>>"$errlog"
  files_count="$(wc -l < "$hfile" | tr -d ' ')"
  files_bytes="$(find "$ATTACH_DIR" -type f -printf '%s\n' | awk '{ s += $1 } END { printf "%d", s }')"
  tar ${tarlocal[@]+"${tarlocal[@]}"} -czf "$afile.part" -C "$ATTACH_DIR" . 2>>"$errlog"
  tar ${tarlocal[@]+"${tarlocal[@]}"} -tzf "$afile.part" > /dev/null 2>>"$errlog"
  mv "$afile.part" "$afile"
  files+=("$afile" "$hfile")
  echo "$(date '+%F %T') sao lưu tệp đính kèm $afile ($(du -h "$afile" | cut -f1), $files_count tệp)"
  find "$BACKUP_DIR" -maxdepth 1 \( -name "${db}_attachments_*.tar.gz" -o -name "${db}_attachments_*.sha256" \) -mtime "+$KEEP_DAYS" -print -delete
fi

# 4) Khoá mã hoá Data Protection (182 — bí mật xác thực 2 lớp mã hoá trong CSDL): mất khoá thì bản sao lưu CSDL khôi phục được nhưng người dùng phải cài lại 2 lớp.
# Khôi phục: giải nén về đúng DataProtection__KeysPath trước khi chạy dịch vụ.
[ -n "${DP_KEYS_DIR:-}" ] || DP_KEYS_DIR="$(envval DataProtection__KeysPath)"
if [ -n "${DP_KEYS_DIR:-}" ] && [ -d "$DP_KEYS_DIR" ]; then
  stage="nén khoá mã hoá"
  kfile="$BACKUP_DIR/${db}_dpkeys_${ts}.tar.gz"
  tar ${tarlocal[@]+"${tarlocal[@]}"} -czf "$kfile.part" -C "$DP_KEYS_DIR" . 2>>"$errlog"
  mv "$kfile.part" "$kfile"
  chmod 600 "$kfile"
  files+=("$kfile")
  find "$BACKUP_DIR" -maxdepth 1 -name "${db}_dpkeys_*.tar.gz" -mtime "+$KEEP_DAYS" -print -delete
fi

# 5) Manifest: khôi phục thử so số dòng + mã băm tệp đính kèm với bản này.
stage="ghi manifest"
{
  printf '{"db":"%s","started_at":"%s","dump":"%s","attachments":"%s","attachments_sha256":"%s","files_count":%s,"tables":%s}\n' \
    "$db" "$started" "$(basename "$file")" "$(basename "${afile:-}")" "$(basename "${hfile:-}")" "${files_count:-null}" "$counts"
} > "$manifest"
files+=("$manifest")

# 6) Chép ra ngoài máy chủ (tuỳ chọn). Lỗi chép không xoá bản sao lưu tại chỗ, chỉ ghi trạng thái lỗi (màn hình cảnh báo).
if [ -n "${OFFSITE_CMD:-}" ]; then
  stage="chép ra ngoài máy chủ"
  # Trong danh sách && / || lệnh lỗi không kích hoạt trap ERR.
  out="$(BACKUP_DIR="$BACKUP_DIR" BACKUP_FILES="${files[*]}" bash -c "$OFFSITE_CMD" 2>&1)" && orc=0 || orc=$?
  offsite_note="$(echo "$out" | tail -n 5 | tr -d '\r' | tr '\n' ' ' | cut -c1-500 | clean | sed 's/ *$//')"
  if [ $orc -eq 0 ]; then offsite_status="ok"; echo "$(date '+%F %T') đã chép ra ngoài máy chủ."
  else offsite_status="error"; offsite_note="mã $orc: $offsite_note"; echo "$(date '+%F %T') chép ra ngoài máy chủ LỖI ($orc)." >&2; fi
fi

trap - ERR
record ok ""
rm -f "$errlog"
