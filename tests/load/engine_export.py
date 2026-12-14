"""Báo cáo phân tích quá 20.000 dòng (động cơ báo cáo) trên dữ liệu tải: màn hình bị cắt, xuất Excel phía máy chủ đủ dòng, TỔNG CỘNG khớp bản cộng nhóm.
Cần API thứ hai cổng 5192 trỏ CSDL erp_load (docs/KIEM_THU_TAI.md). Chỉ đọc. Chạy: python -I tests/load/engine_export.py [--year 2025] [--cid 2]
"""
import argparse, io, json, sys, time, urllib.request, urllib.error
import openpyxl

sys.stdout.reconfigure(encoding="utf-8")
ap = argparse.ArgumentParser()
ap.add_argument("--base", default="http://localhost:5192/api")
ap.add_argument("--year", type=int, default=2025)
ap.add_argument("--cid", type=int, default=2)
a = ap.parse_args()
ok = True


def check(cond, msg):
    global ok
    print(("OK  " if cond else "BAD ") + msg)
    ok &= bool(cond)


def req(method, path, body=None, raw=False):
    h = {"X-Company-Id": str(a.cid), "Authorization": "Bearer " + T, "Content-Type": "application/json"}
    r = urllib.request.Request(a.base + path, method=method, headers=h, data=None if body is None else json.dumps(body).encode())
    t0 = time.time()
    with urllib.request.urlopen(r, timeout=600) as resp:
        out = resp.read()
    print(f"    {method} {path[:90]} {len(out):,} byte, {time.time() - t0:.1f} s")
    return out if raw else json.loads(out)


r = urllib.request.Request(a.base + "/auth/login", method="POST", headers={"Content-Type": "application/json"},
                           data=json.dumps({"username": "admin", "password": "Admin@123"}).encode())
T = json.loads(urllib.request.urlopen(r).read())["token"]
q = {"from": f"{a.year}-01-01", "to": f"{a.year}-12-31"}
qs = "&".join(f"{k}={v}" for k, v in q.items())

grouped = req("GET", f"/report-engine/sales/sales-analysis/run?{qs}&group1=item")
gt = [x for x in grouped["rows"] if x["kind"] == "total"][0]["cells"]
flat = req("GET", f"/report-engine/sales/sales-analysis/run?{qs}")
check(flat["truncated"] and len(flat["rows"]) == flat["max_rows"] + 1, f"màn hình bị cắt: {len(flat['rows']):,} dòng (giới hạn {flat['max_rows']:,})")

ws = list(openpyxl.load_workbook(io.BytesIO(req("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": q, "columns": [], "title": "TAI"}, raw=True)),
                                 read_only=True).active.iter_rows(values_only=True))
hdr = next(i for i, x in enumerate(ws) if x and x[0] == "Ngày")
body = [x for x in ws[hdr + 1:] if any(v is not None for v in x)]
cols = list(ws[hdr])
total = body[-1]
rev = cols.index("Doanh thu thuần")
check(len(body) - 1 > flat["max_rows"], f"Excel máy chủ đủ dòng: {len(body) - 1:,} dòng chi tiết + TỔNG CỘNG")
check(total[0] == "TỔNG CỘNG" and abs(float(total[rev]) - float(gt["revenue"])) < 1,
      f"TỔNG CỘNG Excel {float(total[rev]):,.0f} = bản cộng theo mặt hàng {float(gt['revenue']):,.0f}")
check(abs(sum(float(x[rev] or 0) for x in body[:-1]) - float(gt["revenue"])) < 1, "cộng các dòng chi tiết = TỔNG CỘNG")
print("ALL OK" if ok else "CÓ LỖI")
sys.exit(0 if ok else 1)
