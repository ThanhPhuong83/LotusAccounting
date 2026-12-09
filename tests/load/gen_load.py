"""Sinh dữ liệu kiểm thử tải qua API (ERP-LOAD-TEST).

Chạy trên một CSDL riêng (mặc định erp_load), KHÔNG chạy trên erp_dev:
    createdb -h localhost -p 55700 -U postgres erp_load
    ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5192 \
      ConnectionStrings__Erp="Host=localhost;Port=55700;Database=erp_load;Username=postgres;Maximum Pool Size=50" \
      Seed__DemoData=false dotnet run --project src/ScarletSails.Erp.Api --no-launch-profile --no-build
    python tests/load/gen_load.py setup            # đơn vị LOAD + kho + mặt hàng + đối tượng + vốn
    python tests/load/gen_load.py run [--days N]   # lập chứng từ từng ngày (chạy tiếp được, trạng thái ở out/state.json)

Mỗi ngày: phiếu mua (MH) trước, xong mới tới bán (HD), thu (PT/BC), chi (PC/BN), chi phí có thuế, phiếu kế toán, chạy song song
--threads luồng. Bộ sinh giữ tồn kho / công nợ ước tính để không bán quá tồn, không thu quá nợ.
Thời gian lưu từng chứng từ ghi vào out/latency.csv (ngày, loại, số dòng, mili giây) để xem lưu có chậm dần theo dữ liệu không.
"""
import argparse, csv, datetime as dt, http.client, json, os, random, subprocess, sys, threading, time
from concurrent.futures import ThreadPoolExecutor

sys.stdout.reconfigure(encoding="utf-8")
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "out")
os.makedirs(OUT, exist_ok=True)
SP = os.path.join(OUT, "state.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"

ap = argparse.ArgumentParser()
ap.add_argument("step", choices=["setup", "run", "info"])
ap.add_argument("--host", default="localhost")
ap.add_argument("--port", type=int, default=5192)
ap.add_argument("--db", default="erp_load")
ap.add_argument("--year", type=int, default=2025)
ap.add_argument("--per-day", type=int, default=200, help="số chứng từ mỗi ngày làm việc")
ap.add_argument("--threads", type=int, default=4)
ap.add_argument("--days", type=int, default=0, help="chỉ chạy thêm N ngày (0 = tới hết năm)")
ap.add_argument("--items", type=int, default=300)
ap.add_argument("--customers", type=int, default=1000)
ap.add_argument("--suppliers", type=int, default=150)
ap.add_argument("--seed", type=int, default=20251)
args = ap.parse_args()

st = json.load(open(SP, encoding="utf-8")) if os.path.exists(SP) else {}


def save():
    tmp = SP + ".tmp"
    json.dump(st, open(tmp, "w", encoding="utf-8"))
    os.replace(tmp, SP)


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", args.db, "-Atc", q],
                       capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        raise SystemExit("psql: " + r.stderr)
    return r.stdout.strip()


_local = threading.local()
TOKEN = {"v": None}


def conn():
    c = getattr(_local, "c", None)
    if c is None:
        c = _local.c = http.client.HTTPConnection(args.host, args.port, timeout=600)
    return c


def call(method, path, body=None, expect=200, retry=2):
    headers = {"Content-Type": "application/json"}
    if TOKEN["v"]:
        headers["Authorization"] = "Bearer " + TOKEN["v"]
    if st.get("cid"):
        headers["X-Company-Id"] = str(st["cid"])
    data = json.dumps(body).encode() if body is not None else None
    for attempt in range(retry + 1):
        try:
            c = conn()
            t0 = time.perf_counter()
            c.request(method, "/api" + path, body=data, headers=headers)
            r = c.getresponse()
            out = r.read()
            ms = (time.perf_counter() - t0) * 1000
            break
        except (http.client.HTTPException, ConnectionError, OSError):
            _local.c = None
            if attempt == retry:
                raise
    txt = out.decode("utf-8", "replace")
    if r.status != expect:
        raise RuntimeError(f"{method} {path} -> {r.status} {txt[:400]}")
    return (json.loads(txt) if txt and txt[0] in "[{" else None), ms


def login():
    TOKEN["v"] = call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})[0]["token"]


def d(x):
    return x.isoformat()


# ---------------------------------------------------------------- setup
def setup():
    if st.get("day"):
        raise SystemExit("Đã setup (out/state.json). Xoá CSDL + tệp trạng thái để làm lại.")
    rnd = random.Random(args.seed)
    y = args.year
    if st.get("items"):  # setup lần trước dừng giữa chừng sau bước danh mục
        return setup_rest(y)
    cid = call("POST", "/companies", {"code": "LOAD", "name": "Don vi kiem thu tai", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": "Giam Doc", "chief_accountant": "Ke Toan Truong", "cashier": None,
                                      "start_date": f"{y}-01-01", "is_active": True})[0]["id"]
    st["cid"] = cid
    save()
    wh1 = int(sql(f"select id from warehouses where company_id = {cid} order by id limit 1"))
    wh2 = call("POST", "/warehouses", {"code": "KHO2", "name": "Kho 2", "address": None, "keeper": None, "is_active": True})[0]["id"]
    st["wh"] = [wh1, wh2]

    items = []
    for i in range(args.items):
        method = "fifo" if i % 10 < 3 else "average"
        price = rnd.choice([12_000, 35_000, 80_000, 150_000, 420_000, 900_000, 2_500_000, 6_000_000]) * rnd.randint(8, 12) // 10
        r, _ = call("POST", "/items", {"code": f"VT{i + 1:04d}", "name": f"Mat hang {i + 1}", "unit": "Cai", "item_type": "goods",
                                       "group_id": None, "inventory_account": None, "revenue_account": None, "cogs_account": None,
                                       "expense_account": None, "vat_rate": 10, "sale_price": 0, "purchase_price": price,
                                       "min_stock": 0, "cost_method": method, "barcode": None, "note": None, "is_active": True})
        items.append({"id": r["id"], "price": price, "method": method, "wh": wh2 if i % 5 == 4 else wh1})
    st["items"] = items
    save()

    def partner(code, name, cust, supp, emp):
        return call("POST", "/partners", {"code": code, "name": name, "tax_code": None, "address": None, "phone": None, "email": None,
                                          "contact_person": None, "is_customer": cust, "is_supplier": supp, "is_employee": emp})[0]["id"]
    st["customers"] = [partner(f"KH{i + 1:05d}", f"Khach hang {i + 1}", True, False, False) for i in range(args.customers)]
    save()
    st["suppliers"] = [partner(f"NCC{i + 1:04d}", f"Nha cung cap {i + 1}", False, True, False) for i in range(args.suppliers)]
    st["employees"] = [partner(f"NV{i + 1:03d}", f"Nhan vien {i + 1}", False, False, True) for i in range(30)]
    save()
    setup_rest(y)


def setup_rest(y):
    if not st.get("bank"):
        st["bank"] = call("POST", "/bank-accounts", {"code": "NH1", "account_no": "0011001234567", "bank_name": "Ngan hang thu", "branch": None,
                                                    "gl_account": "1121", "currency": "VND", "is_active": True})[0]["id"]
        save()
    # Vốn góp: tiền mặt + tiền gửi đủ để chi cả năm.
    for t, acc in (("PT", "1111"), ("BC", "1121")):
        voucher(t, dt.date(y, 1, 2), [(acc, "4111", 300_000_000_000, None)], None, acc)
    st["day"] = d(dt.date(y, 1, 2))
    st["stock"] = {}
    st["ar"] = {}
    st["ap"] = {}
    save()
    print(f"setup xong: đơn vị {st['cid']}, {len(st['items'])} mặt hàng, {len(st['customers'])} khách, {len(st['suppliers'])} NCC")


# ---------------------------------------------------------------- chứng từ
def voucher(t, date, lines, partner, header):
    body = {"voucher_type": t, "voucher_no": None, "voucher_date": d(date), "posting_date": d(date), "partner_id": partner,
            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Tai {t}", "currency": "VND",
            "exchange_rate": 1, "bank_account_id": st.get("bank") if t in ("BC", "BN") else None, "header_account": header, "attachments_count": 0, "post": True, "due_date": None,
            "lines": [{"debit_account": a, "credit_account": b, "amount": m, "description": None, "partner_id": p if p is not None else partner,
                       "job_id": None} for a, b, m, p in lines]}
    return call("POST", "/vouchers", body)


def trade(t, date, partner, lines, header):
    body = {"voucher_type": t, "voucher_no": None, "voucher_date": d(date), "posting_date": d(date), "partner_id": partner,
            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Tai {t}", "header_account": header,
            "invoice_series": None, "invoice_no": None, "invoice_date": d(date), "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None,
            "lines": [{"item_id": i, "warehouse_id": w, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": p,
                       "discount_rate": None, "discount_amount": None, "vat_rate": 10, "account": None, "job_id": None, "order_line_id": None,
                       "source_line_id": None, "source_opening_id": None} for i, w, q, p in lines]}
    return call("POST", "/trade-vouchers", body)


def plan_day(rnd, day, n):
    """Danh sách việc trong ngày: (pha, loại, hàm, số dòng). Pha 0 (mua) chạy xong mới tới pha 1."""
    items = st["items"]
    stock = st["stock"]
    ar, apb = st["ar"], st["ap"]
    jobs = []
    for _ in range(max(1, n * 12 // 100)):
        sup = rnd.choice(st["suppliers"])
        picked = rnd.sample(items, rnd.randint(3, 8))
        lines, total = [], 0
        for it in picked:
            q = rnd.randint(20, 120)
            p = it["price"]
            lines.append((it["id"], it["wh"], q, p))
            stock[str(it["id"])] = stock.get(str(it["id"]), 0) + q
            total += q * p * 11 // 10
        apb[str(sup)] = apb.get(str(sup), 0) + total
        jobs.append((0, "MH", lambda s=sup, l=lines: trade("MH", day, s, l, "331"), len(lines)))
    for _ in range(n * 40 // 100):
        cus = rnd.choice(st["customers"])
        lines, total = [], 0
        for it in rnd.sample(items, rnd.randint(1, 6)):
            have = stock.get(str(it["id"]), 0)
            q = rnd.randint(1, 10)
            if have < q:
                continue
            stock[str(it["id"])] = have - q
            p = it["price"] * rnd.choice([12, 13, 14, 15]) // 10
            lines.append((it["id"], it["wh"], q, p))
            total += q * p * 11 // 10
        if not lines:
            continue
        ar[str(cus)] = ar.get(str(cus), 0) + total
        jobs.append((1, "HD", lambda c=cus, l=lines: trade("HD", day, c, l, "131"), len(lines)))
    owing = [k for k, v in ar.items() if v > 0]
    for t, acc in (("PT", "1111"), ("BC", "1121")):
        for _ in range(n * (12 if t == "PT" else 10) // 100):
            if not owing:
                break
            cus = rnd.choice(owing)
            amt = min(ar[cus], max(100_000, ar[cus] * rnd.choice([3, 5, 10]) // 10))
            if amt <= 0:
                continue
            ar[cus] -= amt
            jobs.append((1, t, lambda c=int(cus), a=amt, t=t, acc=acc: voucher(t, day, [(acc, "131", a, c)], c, acc), 1))
    due = [k for k, v in apb.items() if v > 0]
    for t, acc in (("PC", "1111"), ("BN", "1121")):
        for _ in range(n * (6 if t == "PC" else 8) // 100):
            if not due:
                break
            sup = rnd.choice(due)
            amt = min(apb[sup], max(100_000, apb[sup] * rnd.choice([3, 5, 10]) // 10))
            if amt <= 0:
                continue
            apb[sup] -= amt
            jobs.append((1, t, lambda s=int(sup), a=amt, t=t, acc=acc: voucher(t, day, [("331", acc, a, s)], s, acc), 1))
    for _ in range(n * 8 // 100):
        sup = rnd.choice(st["suppliers"])
        base = rnd.randint(5, 500) * 10_000
        acc = rnd.choice(["6417", "6422", "6427"])
        jobs.append((1, "PC", lambda s=sup, b=base, a=acc: voucher("PC", day, [(a, "1111", b, None), ("1331", "1111", b // 10, None)], s, "1111"), 2))
    for _ in range(n * 4 // 100):
        a = rnd.randint(1, 50) * 100_000
        jobs.append((1, "PK", lambda a=a: voucher("PK", day, [("6428", "3388", a, None), ("1388", "711", a // 2, None)], None, None), 2))
    return jobs


def run():
    if not st.get("cid"):
        raise SystemExit("Chưa setup.")
    y = args.year
    day = dt.date.fromisoformat(st["day"])
    end = dt.date(y, 12, 31)
    rnd = random.Random(args.seed * 1000 + day.toordinal())
    lat_path = os.path.join(OUT, "latency.csv")
    new_file = not os.path.exists(lat_path)
    f = open(lat_path, "a", newline="", encoding="utf-8")
    w = csv.writer(f)
    if new_file:
        w.writerow(["date", "type", "lines", "ms"])
    lock = threading.Lock()
    errors = []
    done_days = 0
    pool = ThreadPoolExecutor(args.threads)

    def exec_job(job):
        _, t, fn, nl = job
        try:
            _, ms = fn()
            with lock:
                w.writerow([d(day), t, nl, round(ms, 1)])
        except Exception as e:  # noqa: BLE001
            with lock:
                errors.append(f"{d(day)} {t}: {e}")

    while day <= end and (args.days == 0 or done_days < args.days):
        if day.weekday() < 6:
            t0 = time.perf_counter()
            jobs = plan_day(rnd, day, args.per_day)
            if day.day == 28:  # lương tháng
                jobs.append((1, "PK", lambda: voucher("PK", day, [("6421", "3341", 450_000_000, None)], None, None), 1))
                jobs.append((1, "BN", lambda: voucher("BN", day, [("3341", "1121", 450_000_000, None)], None, "1121"), 1))
            for phase in (0, 1):
                list(pool.map(exec_job, [j for j in jobs if j[0] == phase]))
            f.flush()
            print(f"{d(day)}: {len(jobs)} chứng từ, {time.perf_counter() - t0:.1f}s, lỗi tích luỹ {len(errors)}", flush=True)
            if len(errors) > 50:
                print("\n".join(errors[-10:]))
                raise SystemExit("Quá nhiều lỗi — dừng.")
            done_days += 1
        day += dt.timedelta(days=1)
        st["day"] = d(day)
        save()
    f.close()
    if errors:
        open(os.path.join(OUT, "errors.txt"), "a", encoding="utf-8").write("\n".join(errors) + "\n")
        print(f"{len(errors)} lỗi — xem out/errors.txt")


def info():
    cid = st.get("cid")
    print(sql(f"""select 'vouchers '||count(*) from vouchers where company_id = {cid};
                 select 'ledger '||count(*) from ledger_entries where company_id = {cid};
                 select 'trade_lines '||count(*) from trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = {cid};
                 select 'stock '||count(*) from stock_entries where company_id = {cid};
                 select 'db '||pg_size_pretty(pg_database_size(current_database()))"""))


login()
{"setup": setup, "run": run, "info": info}[args.step]()
