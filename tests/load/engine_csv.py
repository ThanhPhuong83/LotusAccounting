"""Xuất CSV nền (198) trên dữ liệu tải: doanh số cả năm liệt kê từng dòng — máy chủ đọc luồng, đủ dòng, TỔNG CỘNG khớp bản cộng nhóm; đo thời gian / dung lượng.
Cần API thứ hai cổng 5192 trỏ CSDL erp_load (docs/KIEM_THU_TAI.md). Chỉ đọc số liệu (ghi / xoá việc xuất của admin).
Chạy: python -I tests/load/engine_csv.py [--year 2025] [--cid 2] [--expect-limit N]  (API chạy với ReportExport__CsvMaxRows=N → việc phải báo lỗi quá N dòng)
"""
import argparse, csv, io, json, sys, time, urllib.request, zipfile

sys.stdout.reconfigure(encoding="utf-8")
ap = argparse.ArgumentParser()
ap.add_argument("--base", default="http://localhost:5192/api")
ap.add_argument("--year", type=int, default=2025)
ap.add_argument("--cid", type=int, default=2)
ap.add_argument("--expect-limit", type=int, default=0)
a = ap.parse_args()
ok = True


def check(cond, msg):
    global ok
    print(("OK  " if cond else "BAD ") + msg)
    ok &= bool(cond)


def req(method, path, body=None, raw=False):
    h = {"X-Company-Id": str(a.cid), "Authorization": "Bearer " + T, "Content-Type": "application/json"}
    r = urllib.request.Request(a.base + path, method=method, headers=h, data=None if body is None else json.dumps(body).encode())
    with urllib.request.urlopen(r, timeout=600) as resp:
        out = resp.read()
    return out if raw else json.loads(out)


r = urllib.request.Request(a.base + "/auth/login", method="POST", headers={"Content-Type": "application/json"},
                           data=json.dumps({"username": "admin", "password": "Admin@123"}).encode())
T = json.loads(urllib.request.urlopen(r).read())["token"]
q = {"from": f"{a.year}-01-01", "to": f"{a.year}-12-31"}
qs = "&".join(f"{k}={v}" for k, v in q.items())
grouped = req("GET", f"/report-engine/sales/sales-analysis/run?{qs}&group1=item")
gt = [x for x in grouped["rows"] if x["kind"] == "total"][0]["cells"]

t0 = time.time()
job = req("POST", "/report-engine/sales/sales-analysis/xlsx", {"query": q, "columns": [], "format": "csv", "background": True, "file_name": "load csv"})
while True:
    it = next(i for i in req("GET", "/report-engine/exports")["items"] if i["id"] == job["id"])
    if it["status"] not in ("queued", "running"):
        break
    time.sleep(0.5)
took = time.time() - t0
print(f"    việc {job['id']}: {it['status']} sau {took:.1f} s — {it.get('rows')} dòng, {it.get('size') or 0:,} byte, tệp {it['file_name']}")
if a.expect_limit:
    check(it["status"] == "error" and "CsvMaxRows" in (it["error"] or "") and str(a.expect_limit) in (it["error"] or "").replace(",", "").replace(".", ""),
          f"vượt CsvMaxRows → lỗi: {it['error']}")
else:
    check(it["status"] == "done", "CSV xuất nền xong")
    data = req("GET", f"/report-engine/exports/{job['id']}/file", raw=True)
    if it["file_name"].endswith(".zip"):
        data = zipfile.ZipFile(io.BytesIO(data)).read("load csv.csv")
        print(f"    giải nén: {len(data):,} byte")
    rows = list(csv.reader(io.StringIO(data.decode("utf-8-sig"), newline="")))
    hdr, body = rows[0], rows[1:]
    rev = hdr.index("Doanh thu thuần")
    check(body[-1][0] == "TỔNG CỘNG" and abs(float(body[-1][rev]) - gt["revenue"]) < 1,
          f"{len(body) - 1:,} dòng + TỔNG CỘNG {body[-1][rev]} = bản cộng theo mặt hàng {gt['revenue']}")
    check(abs(sum(float(x[rev] or 0) for x in body[:-1]) - gt["revenue"]) < 1, "cộng từng dòng = TỔNG CỘNG")
req("DELETE", f"/report-engine/exports/{job['id']}")
print("ALL OK" if ok else "CÓ LỖI")
sys.exit(0 if ok else 1)
