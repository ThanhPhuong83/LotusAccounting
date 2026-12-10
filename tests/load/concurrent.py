"""Đo nhiều người dùng đồng thời trên dữ liệu tải (ERP-LOAD-TEST, CSDL erp_load qua API cổng 5192).

    python tests/load/concurrent.py [--users 10,25,50] [--seconds 60] [--label run] [--clean-only]

Mỗi người dùng giả lập = một luồng + một kết nối HTTP riêng, lặp ngẫu nhiên (hạt giống cố định):
  55 % xem nhẹ (danh sách chứng từ một ngày, sổ quỹ 1111 tháng, một trang sổ chi tiết 131 cả năm),
  15 % báo cáo nặng (CĐPS năm, B02 năm, tuổi nợ 131),
  30 % lưu chứng từ (phiếu thu tiền khách, hoá đơn bán 1–3 mặt hàng, phiếu chi có thuế) — ngày 2026-01-xx, diễn giải "CONC".
Kết quả: thao tác / giây, p50 / p95 / lớn nhất theo loại, lỗi (HTTP ≥ 400) — in bảng, ghi out/concurrent-<label>.json.
Xong mỗi mức người dùng xoá chứng từ "CONC" bằng SQL (sổ cái / kho theo khoá ngoại) để lần đo sau như nhau; --clean-only chỉ dọn.
"""
import argparse, http.client, json, os, random, statistics, subprocess, sys, threading, time, urllib.parse

sys.stdout.reconfigure(encoding="utf-8")
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "out")
st = json.load(open(os.path.join(OUT, "state.json"), encoding="utf-8"))
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"

ap = argparse.ArgumentParser()
ap.add_argument("--host", default="localhost")
ap.add_argument("--port", type=int, default=5192)
ap.add_argument("--users", default="10,25,50")
ap.add_argument("--seconds", type=int, default=60)
ap.add_argument("--label", default="run")
ap.add_argument("--clean-only", action="store_true")
args = ap.parse_args()
CID = st["cid"]


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_load", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def clean():
    n = sql(f"select count(*) from vouchers where company_id = {CID} and description like 'CONC%'")
    sql(f"delete from vouchers where company_id = {CID} and description like 'CONC%'")
    return n


if args.clean_only:
    print("đã xoá", clean(), "chứng từ CONC")
    sys.exit(0)


class Client:
    def __init__(self):
        self.c = http.client.HTTPConnection(args.host, args.port, timeout=600)
        self.h = {"Content-Type": "application/json", "X-Company-Id": str(CID), "Accept-Encoding": "gzip"}

    def req(self, method, path, body=None):
        t0 = time.perf_counter()
        try:
            self.c.request(method, "/api" + path, body=json.dumps(body).encode() if body is not None else None, headers=self.h)
            r = self.c.getresponse()
            out = r.read()
            status = r.status
        except (http.client.HTTPException, OSError) as e:
            self.c.close()
            self.c = http.client.HTTPConnection(args.host, args.port, timeout=600)
            return 599, str(e).encode(), (time.perf_counter() - t0) * 1000
        return status, out, (time.perf_counter() - t0) * 1000


login = Client()
s, out, _ = login.req("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})
TOKEN = json.loads(out)["token"]


def q(path, **p):
    return path + "?" + urllib.parse.urlencode({k: v for k, v in p.items() if v is not None})


items = [i for i in st["items"]]
customers = st["customers"]
suppliers = st["suppliers"]


def voucher(t, day, lines, partner, header):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": day, "posting_date": day, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": f"CONC {t}", "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": header, "attachments_count": 0, "post": True, "due_date": None,
            "lines": [{"debit_account": a, "credit_account": b, "amount": m, "description": None, "partner_id": p, "job_id": None} for a, b, m, p in lines]}


def sale(day, cus, rnd):
    lines = [{"item_id": it["id"], "warehouse_id": it["wh"], "to_warehouse_id": None, "description": None, "quantity": rnd.randint(1, 3),
              "unit_price": it["price"] * 13 // 10, "discount_rate": None, "discount_amount": None, "vat_rate": 10, "account": None, "job_id": None,
              "order_line_id": None, "source_line_id": None, "source_opening_id": None} for it in rnd.sample(items, rnd.randint(1, 3))]
    return {"voucher_type": "HD", "voucher_no": None, "voucher_date": day, "posting_date": day, "partner_id": cus, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "CONC HD", "header_account": "131", "invoice_series": None, "invoice_no": None,
            "invoice_date": day, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
            "cost_method": "value", "costs": None, "lines": lines}


Y = 2025
OPS = [
    # (loại, nhóm, trọng số, hàm tạo (method, path, body))
    ("Danh sách chứng từ 1 ngày", "xem", 20, lambda r: ("GET", q("/vouchers", **{"from": (d := f"{Y}-12-{r.randint(1, 28):02d}"), "to": d}), None)),
    ("Sổ quỹ 1111 tháng", "xem", 15, lambda r: ("GET", q("/reports/account-ledger", account="1111", **{"from": f"{Y}-{(m := r.randint(1, 12)):02d}-01", "to": f"{Y}-{m:02d}-28"}), None)),
    ("Sổ 131 năm — 1 trang", "xem", 20, lambda r: ("GET", q("/reports/account-ledger", account="131", page=r.randint(0, 50), size=100, **{"from": f"{Y}-01-01", "to": f"{Y}-12-31"}), None)),
    ("CĐPS năm", "nặng", 6, lambda r: ("GET", q("/reports/trial-balance", **{"from": f"{Y}-01-01", "to": f"{Y}-12-31"}), None)),
    ("B02 năm", "nặng", 5, lambda r: ("GET", q("/reports/financial", code="B02", **{"from": f"{Y}-01-01", "to": f"{Y}-12-31"}), None)),
    ("Tuổi nợ 131", "nặng", 4, lambda r: ("GET", q("/reports/debt-aging", account="131", date=f"{Y}-12-31"), None)),
    ("Lưu phiếu thu", "ghi", 12, lambda r: ("POST", "/vouchers", voucher("PT", f"2026-01-{r.randint(1, 28):02d}", [("1111", "131", r.randint(1, 50) * 100_000, c := r.choice(customers))], c, "1111"))),
    ("Lưu hoá đơn bán", "ghi", 12, lambda r: ("POST", "/trade-vouchers", sale(f"2026-01-{r.randint(1, 28):02d}", r.choice(customers), r))),
    ("Lưu phiếu chi có thuế", "ghi", 6, lambda r: ("POST", "/vouchers", voucher("PC", f"2026-01-{r.randint(1, 28):02d}",
                                                                              [("6427", "1111", b := r.randint(5, 200) * 10_000, None), ("1331", "1111", b // 10, None)], r.choice(suppliers), "1111"))),
]
WEIGHTS = [o[2] for o in OPS]


def run_level(n):
    stop = time.time() + args.seconds
    res = {o[0]: [] for o in OPS}
    errors = []
    lock = threading.Lock()

    def worker(k):
        rnd = random.Random(1000 + k)
        c = Client()
        c.h["Authorization"] = "Bearer " + TOKEN
        while time.time() < stop:
            op = rnd.choices(OPS, WEIGHTS)[0]
            method, path, body = op[3](rnd)
            status, out, ms = c.req(method, path, body)
            with lock:
                res[op[0]].append(ms)
                if status >= 400:
                    errors.append((op[0], status, out[:160].decode("utf-8", "replace")))

    t0 = time.time()
    ths = [threading.Thread(target=worker, args=(k,)) for k in range(n)]
    for t in ths:
        t.start()
    for t in ths:
        t.join()
    secs = time.time() - t0
    total = sum(len(v) for v in res.values())
    rows = []
    for name, grp, _, _ in OPS:
        v = sorted(res[name])
        if not v:
            continue
        rows.append({"op": name, "group": grp, "count": len(v), "p50": round(statistics.median(v)), "p95": round(v[int(len(v) * 0.95) - 1 if len(v) > 1 else 0]),
                     "max": round(v[-1])})
    return {"users": n, "seconds": round(secs, 1), "ops": total, "ops_per_sec": round(total / secs, 1), "errors": len(errors),
            "error_samples": errors[:5], "rows": rows, "cleaned": clean()}


print(f"đơn vị {CID}, {args.seconds}s / mức, dọn trước: {clean()} chứng từ CONC")
results = []
for n in [int(x) for x in args.users.split(",")]:
    r = run_level(n)
    results.append(r)
    print(f"\n== {n} người dùng: {r['ops']} thao tác / {r['seconds']}s = {r['ops_per_sec']}/s, lỗi {r['errors']}, đã ghi rồi xoá {r['cleaned']} chứng từ")
    for row in r["rows"]:
        print(f"   {row['op']:28s} {row['group']:5s} {row['count']:6d}  p50 {row['p50']:6d} ms  p95 {row['p95']:6d} ms  max {row['max']:6d} ms")
    for e in r["error_samples"]:
        print("   lỗi:", e)
os.makedirs(OUT, exist_ok=True)
json.dump(results, open(os.path.join(OUT, f"concurrent-{args.label}.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
