"""Đo thời gian các báo cáo / thao tác nặng trên dữ liệu tải (ERP-LOAD-TEST).

    python tests/load/bench.py [--label truoc] [--repeat 3] [--only tên1,tên2] [--write] [--gzip]

Đọc đơn vị + năm từ out/state.json do gen_load.py ghi. Mỗi mục chạy 1 lần làm nóng rồi --repeat lần, lấy trung vị (ms).
Kết quả in bảng và ghi out/bench-<label>.json. --write: chạy thêm các thao tác ghi (tính lại giá xuất, lưu chứng từ mới, ...).
--gzip: gửi Accept-Encoding: gzip như trình duyệt — cột KB là cỡ truyền (đã nén), thời gian gồm cả nén phía máy chủ.
"""
import argparse, http.client, json, os, statistics, sys, time, urllib.parse

sys.stdout.reconfigure(encoding="utf-8")
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "out")
st = json.load(open(os.path.join(OUT, "state.json"), encoding="utf-8"))

ap = argparse.ArgumentParser()
ap.add_argument("--host", default="localhost")
ap.add_argument("--port", type=int, default=5192)
ap.add_argument("--year", type=int, default=2025)
ap.add_argument("--label", default="run")
ap.add_argument("--repeat", type=int, default=3)
ap.add_argument("--only", default="")
ap.add_argument("--write", action="store_true")
ap.add_argument("--gzip", action="store_true")
args = ap.parse_args()
Y = args.year
c = http.client.HTTPConnection(args.host, args.port, timeout=1800)
H = {"Content-Type": "application/json", "X-Company-Id": str(st["cid"])}
if args.gzip:
    H["Accept-Encoding"] = "gzip"


def req(method, path, body=None):
    t0 = time.perf_counter()
    c.request(method, "/api" + path, body=json.dumps(body).encode() if body is not None else None, headers=H)
    r = c.getresponse()
    out = r.read()
    ms = (time.perf_counter() - t0) * 1000
    if r.status != 200:
        raise RuntimeError(f"{method} {path} -> {r.status} {out[:300].decode('utf-8', 'replace')}")
    return out, ms


H["Authorization"] = "Bearer " + json.loads(req("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})[0])["token"]  # đăng nhập không nén


def q(path, **p):
    return path + "?" + urllib.parse.urlencode({k: v for k, v in p.items() if v is not None})


yf, yt = f"{Y}-01-01", f"{Y}-12-31"
mf, mt = f"{Y}-12-01", f"{Y}-12-31"
qf = f"{Y}-10-01"
fifo_item = next(i["id"] for i in st["items"] if i["method"] == "fifo")
avg_item = next(i["id"] for i in st["items"] if i["method"] == "average")
cus = st["customers"][0]

READS = [
    ("CĐPS năm", q("/reports/trial-balance", **{"from": yf, "to": yt})),
    ("CĐPS tháng 12", q("/reports/trial-balance", **{"from": mf, "to": mt})),
    ("Sổ chi tiết TK 131 năm", q("/reports/account-ledger", account="131", **{"from": yf, "to": yt})),
    ("Sổ chi tiết TK 131 một khách năm", q("/reports/account-ledger", account="131", partnerId=cus, **{"from": yf, "to": yt})),
    ("Sổ chi tiết TK 1111 tháng 12", q("/reports/account-ledger", account="1111", **{"from": mf, "to": mt})),
    ("Sổ quỹ theo ngày 1111 tháng 12", q("/reports/account-daily", account="1111", **{"from": mf, "to": mt})),
    ("Bảng kê chứng từ tháng 12", q("/reports/voucher-register", **{"from": mf, "to": mt})),
    ("Nhật ký chung tháng 12", q("/reports/general-journal", **{"from": mf, "to": mt})),
    ("Công nợ khách hàng 131 năm", q("/reports/partner-balances", account="131", **{"from": yf, "to": yt})),
    ("Công nợ NCC 331 năm", q("/reports/partner-balances", account="331", **{"from": yf, "to": yt})),
    ("Tuổi nợ 131", q("/reports/debt-aging", account="131", date=yt)),
    ("Theo dõi thanh toán HĐ 131 năm", q("/reports/invoice-payments", account="131", **{"from": yf, "to": yt})),
    ("Bàn làm việc (dashboard)", q("/reports/dashboard", date=yt)),
    ("B01 năm", q("/reports/financial", code="B01", **{"from": yf, "to": yt})),
    ("B02 năm", q("/reports/financial", code="B02", **{"from": yf, "to": yt})),
    ("B03 năm", q("/reports/financial", code="B03", **{"from": yf, "to": yt})),
    ("B03 gián tiếp năm", q("/reports/financial", code="B03I", **{"from": yf, "to": yt})),
    ("Thuyết minh B09 năm", q("/reports/financial-notes", **{"from": yf, "to": yt})),
    ("Chỉ số tài chính năm", q("/reports/financial-ratios", **{"from": yf, "to": yt})),
    ("Bảng kê GTGT bán ra tháng 12", q("/tax/vat-list", side="out", **{"from": mf, "to": mt})),
    ("Bảng kê GTGT mua vào tháng 12", q("/tax/vat-list", side="in", **{"from": mf, "to": mt})),
    ("Tờ khai 01/GTGT quý 4", q("/tax/vat-return", **{"from": qf, "to": yt})),
    ("Nhập xuất tồn năm", q("/inventory/stock-summary", **{"from": yf, "to": yt})),
    ("Tồn kho đến ngày", q("/inventory/on-hand", date=yt)),
    ("Sổ chi tiết vật tư FIFO năm", q("/inventory/item-ledger", itemId=fifo_item, **{"from": yf, "to": yt})),
    ("Sổ chi tiết vật tư bình quân năm", q("/inventory/item-ledger", itemId=avg_item, **{"from": yf, "to": yt})),
    ("Tồn theo kho", q("/reports/stock-by-warehouse", date=yt)),
    ("Hàng chậm luân chuyển", q("/reports/slow-moving", date=yt)),
    ("Số dư quỹ & ngân hàng năm", q("/reports/cash-balances", **{"from": yf, "to": yt})),
    ("Nhật ký thu tiền tháng 12", q("/reports/cash-journal", kind="receipt", **{"from": mf, "to": mt})),
    ("CTGS tháng 12", q("/reports/ctgs", **{"from": mf, "to": mt})),
    ("Tổng hợp TK đối ứng 511 năm", q("/reports/contra-summary", account="511", **{"from": yf, "to": yt})),
    ("Chứng từ bất thường năm", q("/reports/voucher-anomalies", **{"from": yf, "to": yt})),
    ("Dự báo dòng tiền", q("/reports/cash-forecast", date=yt)),
    ("Danh sách HD tháng 12", q("/vouchers", type="HD", **{"from": mf, "to": mt})),
    ("Danh sách chứng từ năm", q("/vouchers", **{"from": yf, "to": yt})),
    ("Dòng gốc trả lại (FIFO)", q("/trade-vouchers/source-lines", type="TM", partnerId=st["suppliers"][0], date=yt, **{"from": yf, "to": yt})),
]


def bench(name, method, path, body=None, repeat=None):
    try:
        n = args.repeat if repeat is None else repeat
        out, ms0 = req(method, path, body)
        times = [ms0] if n == 0 else []
        for _ in range(n):
            out, ms = req(method, path, body)
            times.append(ms)
        med = statistics.median(times)
        return {"name": name, "ms": round(med, 1), "kb": round(len(out) / 1024, 1), "first_ms": round(ms0, 1)}
    except Exception as e:  # noqa: BLE001
        return {"name": name, "error": str(e)[:200]}


only = [s.strip() for s in args.only.split(",") if s.strip()]
results = []
for name, path in READS:
    if only and not any(o in name for o in only):
        continue
    r = bench(name, "GET", path)
    results.append(r)
    print(f"{r.get('ms', 'LỖI'):>10} ms {r.get('kb', ''):>9} KB  {name}  {r.get('error', '')}", flush=True)

if args.write:
    for name, path, body in [
        ("Tính lại giá xuất tháng 12", "/inventory/recalc-cost", {"from": mf, "to": mt}),
        ("Tính lại giá xuất cả năm", "/inventory/recalc-cost", {"from": yf, "to": yt}),
    ]:
        if only and not any(o in name for o in only):
            continue
        r = bench(name, "POST", path, body, repeat=0)
        results.append(r)
        print(f"{r.get('ms', 'LỖI'):>10} ms {r.get('kb', ''):>9} KB  {name}  {r.get('error', '')}", flush=True)

json.dump({"label": args.label, "year": Y, "results": results}, open(os.path.join(OUT, f"bench-{args.label}.json"), "w", encoding="utf-8"),
          ensure_ascii=False, indent=1)
