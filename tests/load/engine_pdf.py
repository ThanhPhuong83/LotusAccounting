"""PDF nhiều tệp xuất nền (199) trên dữ liệu tải: doanh số một tháng liệt kê từng dòng (> 10.000 dòng) → zip gồm ceil(n / 10.000) tệp PDF, tên đánh số phần,
mỗi tệp ghi "Phần i / n", TỔNG CỘNG ở phần cuối; đo thời gian. Cần API thứ hai cổng 5192 trỏ CSDL erp_load (docs/KIEM_THU_TAI.md). Chỉ đọc số liệu.
Chạy: python -I tests/load/engine_pdf.py [--month 2025-03] [--cid 2] [--expect-max-files N]  (API chạy với ReportExport__PdfMaxFiles=N → việc phải báo lỗi)
"""
import argparse, calendar, io, json, math, sys, time, urllib.request, zipfile
import pypdf

sys.stdout.reconfigure(encoding="utf-8")
ap = argparse.ArgumentParser()
ap.add_argument("--base", default="http://localhost:5192/api")
ap.add_argument("--month", default="2025-03")
ap.add_argument("--cid", type=int, default=2)
ap.add_argument("--expect-max-files", type=int, default=0)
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
y, m = map(int, a.month.split("-"))
q = {"from": f"{a.month}-01", "to": f"{a.month}-{calendar.monthrange(y, m)[1]:02d}"}
flat = req("GET", f"/report-engine/sales/sales-analysis/run?from={q['from']}&to={q['to']}")
n_rows = len(flat["rows"])
print(f"    màn hình: {n_rows:,} dòng (cắt: {flat['truncated']})")

t0 = time.time()
job = req("POST", "/report-engine/sales/sales-analysis/xlsx",
          {"query": q, "columns": ["doc_date", "voucher_no", "partner", "item", "qty", "revenue"], "format": "pdf", "background": True,
           "title": "DOANH SỐ BÁN HÀNG", "subtitle": f"Tháng {m:02d}/{y}", "file_name": "load pdf"})
while True:
    it = next(i for i in req("GET", "/report-engine/exports")["items"] if i["id"] == job["id"])
    if it["status"] not in ("queued", "running"):
        break
    time.sleep(1)
took = time.time() - t0
print(f"    việc {job['id']}: {it['status']} sau {took:.1f} s — {it.get('rows')} dòng, {it.get('size') or 0:,} byte, tệp {it['file_name']}")
if a.expect_max_files:
    check(it["status"] == "error" and "PdfMaxFiles" in (it["error"] or ""), f"vượt PdfMaxFiles → lỗi: {it['error']}")
else:
    check(it["status"] == "done" and it["file_name"] == "load pdf.zip" and it["format"] == "pdf", "PDF nhiều tệp xong, gói zip")
    rows = it["rows"]
    parts = math.ceil(rows / 10_000)
    z = zipfile.ZipFile(io.BytesIO(req("GET", f"/report-engine/exports/{job['id']}/file", raw=True)))
    names = z.namelist()
    w = len(str(parts))
    check(names == [f"load pdf - phần {str(i + 1).zfill(w)} của {parts}.pdf" for i in range(parts)], f"{parts} tệp: {names}")
    for i, nm in enumerate(names):
        pdf = pypdf.PdfReader(io.BytesIO(z.read(nm)))
        first = pdf.pages[0].extract_text()
        last = pdf.pages[-1].extract_text()
        check(f"Phần {i + 1} / {parts}" in first and ("TỔNG CỘNG" in last) == (i == parts - 1),
              f"{nm}: {len(pdf.pages)} trang, ghi phần, TỔNG CỘNG {'có' if i == parts - 1 else 'không'}")
req("DELETE", f"/report-engine/exports/{job['id']}")
print("ALL OK" if ok else "CÓ LỖI")
sys.exit(0 if ok else 1)
