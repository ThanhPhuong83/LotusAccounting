#!/usr/bin/env bash
# Khôi phục thử (193): khôi phục bản sao lưu vào CSDL TẠM rồi kiểm — chứng minh bản sao lưu dùng được, không đụng CSDL đang chạy.
#   ENV_FILE=/etc/scarletsails-erp/erp.env ./restore-drill.sh                 # bản .dump mới nhất trong BACKUP_DIR
#   ENV_FILE=/etc/scarletsails-erp/erp.env ./restore-drill.sh /var/backups/scarletsails-erp/scarletsails_erp_20261208_013000.dump
#   PGURI='postgresql://erp:...@127.0.0.1:5432/scarletsails_erp' BACKUP_DIR=/tmp/bk ./restore-drill.sh
# Các bước: tạo CSDL <tên>_restoredrill (locale như restore-db.sh) → pg_restore → đếm số dòng từng bảng, so với <bản dump>.manifest.json
# (backup-db.sh ghi, cùng ảnh chụp với bản dump) → giải nén tệp đính kèm cùng lần sao lưu ra thư mục tạm, kiểm mã băm sha256 từng tệp
# → ghi kết quả vào ops_backup_runs của CSDL đang chạy (màn Hệ thống › Vận hành hệ thống) → xoá CSDL tạm + thư mục tạm.
# Quyền: người dùng CSDL cần CREATEDB (ALTER USER erp CREATEDB;) — hoặc đặt DRILL_PGUSER / DRILL_PGPASSWORD (người dùng có CREATEDB) cho bước tạo / xoá CSDL tạm.
# Tuỳ chọn: DRILL_DB (tên CSDL tạm, phải chứa "restoredrill"), KEEP_DRILL_DB=1 giữ CSDL tạm để xem, RECORD=0 không ghi lịch sử, TMPDIR.
# Chạy ngoài giờ (tốn CPU / đĩa bằng một lần khôi phục thật). Gợi ý cron hằng tháng trong deploy/README.md.
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/var/backups/scarletsails-erp}"
RECORD="${RECORD:-1}"
export PGCLIENTENCODING=UTF8

if [ -z "${PGURI:-}" ]; then
  [ -n "${ENV_FILE:-}" ] && [ -f "$ENV_FILE" ] || { echo "Cần ENV_FILE (tệp erp.env) hoặc PGURI."; exit 1; }
  cs="$(grep -E '^ConnectionStrings__Erp=' "$ENV_FILE" | head -1 | cut -d= -f2- | tr -d '\r')"
  [ -n "$cs" ] || { echo "Không thấy ConnectionStrings__Erp trong $ENV_FILE."; exit 1; }
  get() { echo "$cs" | tr ';' '\n' | grep -i "^$1=" | head -1 | cut -d= -f2-; }
  export PGHOST="$(get Host)" PGPORT="$(get Port)" PGDATABASE="$(get Database)" PGUSER="$(get Username)" PGPASSWORD="$(get Password)"
  PGPORT="${PGPORT:-5432}"
  live="$PGDATABASE"
  live_target=()
  server_uri=""
else
  live="$(echo "$PGURI" | sed -E 's|.*/([^/?]+).*|\1|')"
  live_target=("$PGURI")
  server_uri="${PGURI%/*}"
fi

file="${1:-}"
if [ -z "$file" ]; then
  file="$(ls -1t "$BACKUP_DIR"/"${live}"_*.dump 2>/dev/null | head -1 || true)"
  [ -n "$file" ] || { echo "Không thấy bản sao lưu ${live}_*.dump trong $BACKUP_DIR."; exit 1; }
fi
[ -f "$file" ] || { echo "Không thấy $file"; exit 1; }

drill="${DRILL_DB:-${live}_restoredrill}"
[ "$drill" != "$live" ] || { echo "CSDL tạm trùng CSDL đang chạy ($live) — dừng."; exit 1; }
case "$drill" in *restoredrill*) ;; *) echo "DRILL_DB phải chứa chữ 'restoredrill' (script tự xoá CSDL này)."; exit 1 ;; esac

tarlocal=(); case "$file" in *:*) tarlocal=(--force-local) ;; esac
clean() { if command -v iconv > /dev/null; then iconv -f UTF-8 -t UTF-8 -c; else cat; fi; }
q() { local v="${1//\'/\'\'}"; printf "'%s'" "$v"; }
# Kết nối CSDL đang chạy (đọc / ghi lịch sử) và CSDL tạm.
psql_live() { psql -X -q -At -v ON_ERROR_STOP=1 ${live_target[@]+"${live_target[@]}"} "$@"; }
psql_drill() { psql -X -q -At -v ON_ERROR_STOP=1 --dbname="${server_uri:+$server_uri/}$drill" "$@"; }
# Tạo / xoá CSDL tạm: người dùng riêng nếu có.
admin_env() { if [ -n "${DRILL_PGUSER:-}" ]; then PGUSER="$DRILL_PGUSER" PGPASSWORD="${DRILL_PGPASSWORD:-${PGPASSWORD:-}}" "$@"; else "$@"; fi; }

started="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
now_ms() { date +%s%3N; }
t0=$(now_ms)
errlog="$(mktemp)"
work="$(mktemp -d)"
stage="khởi động"
tables_count="" rows_total="" mismatch="" mismatch_json="" files_count="" files_bad="" backup_age="" backup_run_id="" note=""
created=0

drop_drill() {
  [ "$created" = "1" ] || return 0
  [ "${KEEP_DRILL_DB:-0}" = "1" ] && { echo "Giữ CSDL tạm $drill (KEEP_DRILL_DB=1) — nhớ xoá: dropdb $drill"; return 0; }
  admin_env dropdb ${server_uri:+--maintenance-db="$server_uri/postgres"} --if-exists "$drill" 2>>"$errlog" || echo "Cảnh báo: không xoá được CSDL tạm $drill." >&2
}

record() {
  [ "$RECORD" = "1" ] || return 0
  local status="$1" message="$2"
  psql_live <<SQL \
    || echo "Cảnh báo: không ghi được kết quả khôi phục thử vào ops_backup_runs." >&2
insert into ops_backup_runs (kind, started_at, status, host, db_name, file_path, size_bytes, tables_count, rows_total, files_count, files_bad,
                             tables_mismatch, duration_ms, backup_run_id, backup_age_hours, message, details)
values ('restore_drill', $(q "$started")::timestamptz, $(q "$status"), $(q "$(hostname)"), $(q "$drill"), $(q "$file"),
        $(wc -c < "$file" | tr -d ' '), nullif($(q "$tables_count"), '')::int, nullif($(q "$rows_total"), '')::bigint,
        nullif($(q "$files_count"), '')::int, nullif($(q "$files_bad"), '')::int, nullif($(q "$mismatch"), '')::int,
        $(( $(now_ms) - t0 )), nullif($(q "$backup_run_id"), '')::bigint, nullif($(q "$backup_age"), '')::numeric,
        nullif($(q "$message"), ''), nullif($(q "$mismatch_json"), '')::jsonb);
SQL
}

finish() {
  drop_drill
  rm -rf "$work" "$errlog"
}

on_error() {
  local rc=$?
  trap - ERR
  local detail; detail="$(tail -n 8 "$errlog" 2>/dev/null | tr -d '\r' | tr '\n' ' ' | cut -c1-1500 | clean | sed 's/ *$//' || true)"
  echo "$(date '+%F %T') khôi phục thử LỖI ở bước: $stage" >&2
  [ -n "$detail" ] && echo "$detail" >&2
  record error "Lỗi ở bước $stage (mã $rc)${detail:+: $detail}"
  finish
  exit "$rc"
}
trap on_error ERR

# Bản sao lưu tương ứng trong lịch sử + manifest.
stage="đọc manifest"
manifest="$file.manifest.json"
backup_run_id="$(psql_live -c "select id from ops_backup_runs where kind = 'backup' and status = 'ok' and file_path = $(q "$file") order by id desc limit 1" 2>/dev/null | tr -d '\r' || true)"
mstarted=""
if [ -f "$manifest" ]; then
  mstarted="$(grep -oE '"started_at":"[^"]+"' "$manifest" | head -1 | cut -d'"' -f4 || true)"
fi

stage="tạo CSDL tạm"
admin_env dropdb ${server_uri:+--maintenance-db="$server_uri/postgres"} --if-exists "$drill" 2>>"$errlog"
admin_env createdb ${server_uri:+--maintenance-db="$server_uri/postgres"} --template=template0 --encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8 \
  ${DRILL_PGUSER:+${PGUSER:+--owner=$PGUSER}} "$drill" 2>>"$errlog"
created=1

stage="pg_restore"
pg_restore --no-owner --no-privileges --exit-on-error --dbname="${server_uri:+$server_uri/}$drill" "$file" 2>>"$errlog"

stage="đếm số dòng sau khôi phục"
restored="$(psql_drill -c "select coalesce(json_object_agg(t, n order by t), '{}') from (select c.relname as t, (xpath('/row/n/text()', query_to_xml(format('select count(*) as n from %I.%I', ns.nspname, c.relname), false, true, '')))[1]::text::bigint as n from pg_class c join pg_namespace ns on ns.oid = c.relnamespace where c.relkind = 'r' and ns.nspname = 'public') x" 2>>"$errlog" | tr -d '\r')"

if [ -f "$manifest" ] && grep -q '"tables":{' "$manifest" && ! grep -q '"tables":{}' "$manifest"; then
  stage="so số dòng với lúc sao lưu"
  # Một dòng: số bảng|tổng dòng|số bảng lệch|{bảng: [lúc sao lưu, sau khôi phục]} (chỉ bảng lệch).
  line="$(psql_drill 2>>"$errlog" <<SQL | tr -d '\r'
with m as (select ($(q "$(cat "$manifest")")::json -> 'tables') as j),
     a as (select key as t, value::bigint as n from m, json_each_text(m.j)),
     b as (select key as t, value::bigint as n from json_each_text($(q "$restored")::json)),
     d as (select coalesce(a.t, b.t) as t, a.n as before, b.n as after from a full join b on a.t = b.t)
select (select count(*) from b) || '|' || (select coalesce(sum(n), 0) from b) || '|' || count(*) filter (where before is distinct from after) || '|'
       || coalesce(json_object_agg(t, json_build_array(before, after)) filter (where before is distinct from after), '{}')
from d;
SQL
)"
  tables_count="${line%%|*}"; line="${line#*|}"
  rows_total="${line%%|*}"; line="${line#*|}"
  mismatch="${line%%|*}"; mismatch_json="${line#*|}"
  [ "$mismatch_json" = "{}" ] && mismatch_json=""
else
  note="Không có manifest số dòng (bản sao lưu cũ hoặc COUNT_ROWS=0) — chỉ kiểm khôi phục được."
  line="$(psql_drill -c "select count(*) || '|' || coalesce(sum(value::bigint), 0) from json_each_text($(q "$restored")::json)" 2>>"$errlog" | tr -d '\r')"
  tables_count="${line%%|*}"; rows_total="${line#*|}"
fi

# Tệp đính kèm cùng lần sao lưu: giải nén ra thư mục tạm, kiểm mã băm từng tệp.
base="$(basename "$file" .dump)"
ts="${base#"${live}"_}"
dir="$(dirname "$file")"
afile="$dir/${live}_attachments_${ts}.tar.gz"
hfile="$dir/${live}_attachments_${ts}.sha256"
if [ -f "$afile" ] && [ -f "$hfile" ]; then
  stage="kiểm tệp đính kèm"
  mkdir -p "$work/att"
  tar ${tarlocal[@]+"${tarlocal[@]}"} -xzf "$afile" -C "$work/att" 2>>"$errlog"
  files_count="$(wc -l < "$hfile" | tr -d ' ')"
  files_bad="$( (cd "$work/att" && sha256sum -c "$hfile" 2>/dev/null || true) | grep -vc ': OK$' || true)"
elif [ -f "$afile" ]; then
  note="${note:+$note }Có bản nén tệp đính kèm nhưng không có tệp mã băm — chưa kiểm từng tệp."
fi

if [ -n "$mstarted" ]; then
  backup_age="$(psql_live -c "select round(extract(epoch from now() - $(q "$mstarted")::timestamptz) / 3600, 1)" 2>/dev/null | tr -d '\r' || true)"
fi

trap - ERR
status="ok"
msg="$note"
if [ -n "$mismatch" ] && [ "$mismatch" != "0" ]; then status="error"; msg="$mismatch bảng lệch số dòng so với lúc sao lưu. $msg"; fi
if [ -n "$files_bad" ] && [ "$files_bad" != "0" ]; then status="error"; msg="$files_bad tệp đính kèm sai mã băm / thiếu. $msg"; fi
msg="$(echo "$msg" | sed 's/ *$//')"
record "$status" "$msg"
echo "$(date '+%F %T') khôi phục thử $([ "$status" = ok ] && echo "THÀNH CÔNG" || echo "CÓ LỖI"): $file → $drill; $tables_count bảng, $rows_total dòng${mismatch:+, lệch $mismatch bảng}${files_count:+, tệp đính kèm $files_count (sai $files_bad)}; $(( ($(now_ms) - t0) / 1000 )) giây.${msg:+ $msg}"
finish
[ "$status" = "ok" ]
