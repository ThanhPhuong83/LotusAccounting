import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (287 — phân xưởng tập hợp chi phí chung): trung tâm công việc gắn vụ việc chi phí chung; tính giá thành theo vụ việc chia chi phí phân xưởng chỉ cho
# đơn hàng có báo cáo công đoạn tại trung tâm của phân xưởng, theo giờ máy (TK 622: giờ công); không có giờ thì báo lỗi; công suất phân xưởng lấy trung tâm đã gắn.
# Chạy: python tests/live/t340.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-350-shot.js). Đơn vị T340. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state340.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200):
    data, headers = None, dict(H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: float(x or 0)
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()

if step == "run":
    cid = call("POST", "/companies", {"code": "T340", "name": "Đơn vị thử phân xưởng chi phí chung", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    IT = lambda code: call("POST", "/items", {"code": code, "name": "SP " + code, "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    ghe, ban, tu = IT("GHE"), IT("BAN"), IT("TU")
    JOB = lambda code: call("POST", "/jobs", {"code": code, "name": "Vụ việc " + code, "is_active": True})["id"]
    pxh, pxs, dh1, dh2, dh3 = JOB("PXH"), JOB("PXS"), JOB("DH1"), JOB("DH2"), JOB("DH3")
    WCB = lambda code, job=None: {"code": code, "name": "Tổ " + code, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111100", "queue_days": 0, "labor_rate": 0,
                                  "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": [], "cost_job_id": job}
    call("POST", "/work-centers", WCB("X1", 999999), expect=400)
    han, son, dg, kho = (call("POST", "/work-centers", WCB(c, j))["id"] for c, j in (("HAN", pxh), ("SON", pxh), ("DG", None), ("KHO", pxs)))
    wcs = {w["code"]: w for w in call("GET", "/work-centers")}
    check((wcs["HAN"]["cost_job_code"], wcs["SON"]["cost_job_code"], wcs["DG"]["cost_job_id"], wcs["KHO"]["cost_job_code"]) == ("PXH", "PXH", None, "PXS"), "trung tâm HAN, SON thuộc phân xưởng PXH; DG không; KHO thuộc PXS")
    RT = lambda item, steps: call("PUT", f"/routings/{item}", {"operations": [{"seq": s, "name": "CĐ " + str(s), "work_center_id": w, "setup_hours": 0, "run_hours": 0.1, "crew": 1, "machines": 1, "move_days": 0,
                                                                              "note": None, "alternatives": []} for s, w in steps]})
    RT(ghe, [(10, han), (20, dg)]); RT(ban, [(10, son), (20, dg)]); RT(tu, [(10, dg)])
    MO = lambda item, job: call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(10), "job_id": job, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                                               "lines": [{"item_id": item, "quantity": 10, "note": None}]})["id"]
    mos = {dh1: MO(ghe, dh1), dh2: MO(ban, dh2), dh3: MO(tu, dh3)}
    call("PUT", f"/work-centers/{dg}", WCB("DG", dh1), expect=400)                           # vụ việc của lệnh không làm vụ việc phân xưởng
    REP = lambda job, seq, mh, lh: call("POST", f"/production-ops/{[o for o in call('GET', f'/production-orders/{mos[job]}')['operations'] if o['seq'] == seq][0]['id']}/reports",
                                        {"date": D(0), "good": 10, "scrap": 0, "machine_hours": mh, "labor_hours": lh, "worker": None, "note": None})
    REP(dh1, 10, 6, 2); REP(dh1, 20, 1, 1); REP(dh2, 10, 2, 6); REP(dh2, 20, 1, 1); REP(dh3, 10, 2, 2)
    PK = lambda acc, amt, job: call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "description": "Chi phí", "currency": "VND", "exchange_rate": 1, "attachments_count": 0, "post": True,
                                                          "lines": [{"debit_account": acc, "credit_account": "1111", "amount": amt, "description": None, "partner_id": None, "job_id": job}]})
    for acc, amt, job in (("621", 1_000_000, dh1), ("621", 3_000_000, dh2), ("621", 1_000_000, dh3), ("6274", 8_000_000, pxh), ("622", 4_000_000, pxh), ("6278", 5_000_000, None)): PK(acc, amt, job)
    y, m = TODAY.year, TODAY.month
    P = lambda job, item: {"job_id": job, "wip_closing": 0, "wip_quantity": None, "products": [{"item_id": item, "warehouse_id": k1, "quantity": 10, "coefficient": 1}]}
    body = lambda: {"year": y, "month": m, "mode": "job", "wip_method": "manual", "wip_closing": 0, "products": [], "shared_basis": "621", "pools": [P(dh1, ghe), P(dh2, ban), P(dh3, tu)]}

    # ---- Phân bổ: PXH theo giờ tại HAN + SON; 6278 không vụ việc theo 621
    pv = call("POST", "/costing/preview", body())
    sh = {p["job_code"]: N(p["shared_cost"]) for p in pv["detail"]["pools"]} if "detail" in pv else {p["job_code"]: N(p["shared_cost"]) for p in pv["pools"]}
    check(sh == {"DH1": 6_000_000 + 1_000_000 + 1_000_000, "DH2": 2_000_000 + 3_000_000 + 3_000_000, "DH3": 1_000_000},
          f"627 PXH 8 triệu theo giờ máy tại phân xưởng (6 : 2), 622 PXH 4 triệu theo giờ công (2 : 6), DH3 không qua phân xưởng chỉ nhận chi phí chung cả đơn vị ({sh})")
    check(N(pv["total"]) == 22_000_000, "tổng giá thành không đổi: 22.000.000")
    rr = call("POST", "/costing/run", body())
    v = sql(f"select voucher_id from period_jobs where company_id = {cid} and job = 'costing' and year = {y} and month = {m}")
    lines = sql(f"select string_agg(account || ':' || trim_scale(debit + credit) || ':' || coalesce((select code from jobs where id = job_id), '-'), ' ' order by account, debit + credit) "
                f"from ledger_entries where company_id = {cid} and account like '6274%' and credit > 0")
    check(lines == "6274:2000000:PXH 6274:6000000:PXH", f"kết chuyển Có 6274 theo vụ việc PXH: 6.000.000 sang DH1, 2.000.000 sang DH2 ({lines})")
    j154 = lambda job: N(sql(f"select coalesce(sum(debit), 0) from ledger_entries where company_id = {cid} and account like '154%' and job_id = {job} and contra_account like '6274%'"))
    check((j154(dh1), j154(dh2), j154(dh3)) == (6_000_000, 2_000_000, 0), "Nợ 154 theo vụ việc đơn hàng")
    call("DELETE", f"/costing?year={y}&month={m}")

    # ---- Phân xưởng không có giờ trong tháng: báo lỗi, không chia bừa
    PK("6274", 500_000, pxs)
    e = call("POST", "/costing/preview", body(), expect=400)
    check(e and "phân xưởng" in json.dumps(e, ensure_ascii=False) and "giờ máy" in json.dumps(e, ensure_ascii=False), "chi phí phân xưởng PXS mà không đơn nào làm tại KHO: báo lỗi")
    call("PUT", f"/work-centers/{kho}", WCB("KHO", None))
    sh = {p["job_code"]: N(p["shared_cost"]) for p in call("POST", "/costing/preview", body())["pools"]}
    check(round(sum(sh.values())) == 17_500_000 and sh["DH3"] > 1_000_000, "bỏ gắn KHO: chi phí của PXS thành chi phí chung cả đơn vị (chia theo 621 cho cả DH3)")

    # ---- Công suất phân xưởng: không chọn trung tâm thì lấy trung tâm gắn vụ việc
    CAP = lambda caps, e=200: call("PUT", "/costing/capacity", {"fixed_accounts": ["6274"], "capacities": caps}, expect=e)
    CAP([{"plant_id": None, "job_id": pxs, "center_ids": [], "basis": "machine", "hours": 10, "note": None, "months": []}], e=400)   # PXS không còn trung tâm nào
    CAP([{"plant_id": None, "job_id": pxh, "center_ids": [], "basis": "machine", "hours": 16, "note": None, "months": []}])
    c = call("GET", "/costing/capacity")["capacities"][0]
    check(c["center_ids"] == [] and sorted(c["derived_center_ids"]) == sorted([han, son]), "công suất PXH không chọn trung tâm: lấy HAN, SON đã gắn vụ việc")
    x = [r for r in call("GET", f"/costing?year={y}&month={m}")["abnormal"]["rows"] if r["job_id"] == pxh and r["account"] == "6274"][0]
    check(N(x["suggest_amount"]) == 4_000_000 and "giờ máy thực tế 8" in x["basis"], "giờ máy tại HAN + SON 8 / 16: gợi ý 8.000.000 × 50% = 4.000.000")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from normal_capacities where company_id = {cid}; delete from overhead_fixed_accounts where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "jobs", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T340'") == "0" and os.path.exists(SP):
        os.remove(SP)
