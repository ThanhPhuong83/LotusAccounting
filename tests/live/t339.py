import calendar, datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (286 — công suất bình thường theo phân xưởng và từng tháng; TK 623): phân xưởng = vụ việc chi phí chung + trung tâm công việc, giờ thực tế theo báo cáo
# công đoạn tại các trung tâm đó; công suất riêng của tháng; gợi ý theo lịch trung tâm; chi phí 623 cố định; tính giá thành ghi Nợ 632 / Có 627, 623.
# Chạy: python tests/live/t339.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-349-shot.js). Đơn vị T339. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state339.json")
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
    cid = call("POST", "/companies", {"code": "T339", "name": "Đơn vị thử công suất phân xưởng", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    WC = lambda code, units, days: call("POST", "/work-centers", {"code": code, "name": "Tổ " + code, "units": units, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": days, "queue_days": 0,
        "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    han, son, dg = WC("HAN", 1, "1111100"), WC("SON", 2, "1111110"), WC("DG", 1, "1111111")
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": s, "name": n, "work_center_id": w, "setup_hours": 0, "run_hours": 0.1, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}
                                                    for s, n, w in ((10, "Hàn", han), (20, "Sơn", son), (30, "Đóng gói", dg))]})
    JOB = lambda code, name: call("POST", "/jobs", {"code": code, "name": name, "is_active": True})["id"]
    J, px1, px2 = JOB("DH01", "Đơn hàng 01"), JOB("PX1", "Chi phí chung phân xưởng hàn"), JOB("PX2", "Chi phí chung phân xưởng sơn")
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(10), "job_id": J, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": 100, "note": None}]})["id"]
    ops = {o["seq"]: o["id"] for o in call("GET", f"/production-orders/{mo}")["operations"]}
    for seq, mh, lh in ((10, 10, 15), (20, 6, 9), (30, 2, 3)):
        call("POST", f"/production-ops/{ops[seq]}/reports", {"date": D(0), "good": 100, "scrap": 0, "machine_hours": mh, "labor_hours": lh, "worker": None, "note": None})
    PK = lambda acc, amt, job: call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "description": "Chi phí", "currency": "VND", "exchange_rate": 1, "attachments_count": 0, "post": True,
                                                          "lines": [{"debit_account": acc, "credit_account": "1111", "amount": amt, "description": None, "partner_id": None, "job_id": job}]})
    for acc, amt, job in (("6274", 10_000_000, px1), ("6274", 6_000_000, px2), ("6274", 2_000_000, None), ("623", 3_000_000, px1), ("623", 1_000_000, J), ("622", 5_000_000, J)): PK(acc, amt, job)
    y, m = TODAY.year, TODAY.month
    INFO = lambda: call("GET", f"/costing?year={y}&month={m}")["abnormal"]
    R = lambda: {(r["kind"], r["account"], r["job_id"]): r for r in INFO()["rows"]}

    # ---- Khai: kiểm đầu vào
    C = lambda basis, hours, plant=None, job=None, centers=None, months=None: {"plant_id": plant, "job_id": job, "center_ids": centers or [], "basis": basis, "hours": hours, "note": None, "months": months or []}
    CAP = lambda caps, fixed=("6274", "623"), e=200: call("PUT", "/costing/capacity", {"fixed_accounts": list(fixed), "capacities": caps}, expect=e)
    CAP([C("machine", 20, job=px1)], e=400)                                                     # phân xưởng chưa chọn trung tâm
    CAP([C("machine", 20, job=px1, centers=[han]), C("machine", 12, job=px2, centers=[han])], e=400)   # một trung tâm hai phân xưởng
    CAP([C("machine", 20, centers=[han])], e=400)                                               # chọn trung tâm cho cả đơn vị
    CAP([C("machine", 20, job=px1, centers=[han], months=[{"year": y, "month": m, "hours": 40}, {"year": y, "month": m, "hours": 30}])], e=400)
    CAP([C("machine", 20, job=px1, centers=[han], months=[{"year": y, "month": 13, "hours": 40}])], e=400)
    CAP([C("machine", 20, job=px1, centers=[han], months=[{"year": y, "month": m, "hours": 0}])], e=400)
    CAP([C("machine", 20, job=px1, centers=[999999])], e=400)
    CAP([], fixed=("6274", "641"), e=400)
    check(sql(f"select count(*) from normal_capacities where company_id = {cid}") == "0", "lỗi đầu vào: không lưu gì")

    # ---- Phân xưởng hàn (công suất 20, tháng này riêng 40), phân xưởng sơn (12), cả đơn vị theo giờ công (30)
    CAP([C("machine", 20, job=px1, centers=[han], months=[{"year": y, "month": m, "hours": 40}]), C("machine", 12, job=px2, centers=[son]), C("labor", 30)])
    g = call("GET", "/costing/capacity")
    c1 = [c for c in g["capacities"] if c["job_id"] == px1][0]
    check(sorted(g["fixed_accounts"]) == ["623", "6274"] and c1["center_ids"] == [han] and c1["job_code"] == "PX1" and [(x["year"], x["month"], N(x["hours"])) for x in c1["months"]] == [(y, m, 40)],
          "khai 6274, 623 cố định; phân xưởng PX1 (trung tâm HAN), tháng này riêng 40 giờ")
    r = R()
    x = r[("overhead", "6274", px1)]
    check(N(x["suggest_amount"]) == 7_500_000 and "phân xưởng PX1" in x["basis"] and f"bình thường tháng {m}/{y} 40" in x["basis"], f"PX1 chạy 10 / 40 giờ máy (tháng riêng): gợi ý 10.000.000 × 30/40 = 7.500.000 ({x['basis']})")
    check(N(r[("overhead", "6274", px2)]["suggest_amount"]) == 3_000_000, "PX2 chạy 6 / 12 giờ máy tại SON: gợi ý 3.000.000")
    check(N(r[("overhead", "6274", None)]["suggest_amount"]) == 200_000, "chi phí chung không vụ việc: cả đơn vị giờ công 27 / 30 → 2.000.000 × 3/30 = 200.000")
    check(N(r[("overhead", "623", px1)]["suggest_amount"]) == 2_250_000, "623 ghi vụ việc PX1: so với phân xưởng → 3.000.000 × 30/40 = 2.250.000")
    x = r[("overhead", "623", J)]
    check(N(x["suggest_amount"]) == 0 and "nhật trình máy" in x["basis"], "623 ghi vụ việc đơn hàng: không gợi ý, kế toán tự tính theo nhật trình máy")
    caps = {(c["job_code"] or "*"): (N(c["hours"]), N(c["actual"])) for c in INFO()["capacities"]}
    check(caps == {"PX1": (40, 10), "PX2": (12, 6), "*": (30, 27)}, f"thẻ hiện công suất của tháng và giờ thực tế ({caps})")
    # Bỏ tháng riêng: dùng số chung 20.
    CAP([C("machine", 20, job=px1, centers=[han]), C("machine", 12, job=px2, centers=[son]), C("labor", 30)])
    check(N(R()[("overhead", "6274", px1)]["suggest_amount"]) == 5_000_000, "bỏ tháng riêng: 10 / 20 giờ → 5.000.000")
    CAP([C("machine", 20, job=px1, centers=[han], months=[{"year": y, "month": m, "hours": 40}]), C("machine", 12, job=px2, centers=[son]), C("labor", 30)])

    # ---- Gợi ý theo lịch trung tâm
    hol = sql(f"select coalesce(array_to_string(holidays, ','), '') from company_settings where company_id = {cid}")
    hol = {datetime.date.fromisoformat(d) for d in hol.split(",") if d}
    def expect_month(mo, units, days):
        dim = calendar.monthrange(y, mo)[1]
        wd = [datetime.date(y, mo, d) for d in range(1, dim + 1) if days[datetime.date(y, mo, d).weekday()] == "1" and datetime.date(y, mo, d) not in hol]
        return units * 8 * len(wd), len(wd)
    cal = call("GET", f"/costing/capacity/calendar?year={y}&centerIds={han},{son}")
    exp = [(expect_month(mo, 1, "1111100")[0] + expect_month(mo, 2, "1111110")[0]) for mo in range(1, 13)]
    check([N(x["hours"]) for x in cal["months"]] == exp and cal["centers"] == ["HAN", "SON"], f"gợi ý theo lịch HAN + SON: tháng 1 {exp[0]} giờ … (ngày làm việc, ngày lễ, hệ số máy)")
    call("PUT", f"/work-centers/{han}", {"code": "HAN", "name": "Tổ HAN", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111100", "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0,
                                         "note": None, "is_active": True, "asset_ids": [], "exceptions": [{"day": f"{y}-01-05", "hours": 2, "note": "Kiểm kê"}]})
    jan = call("GET", f"/costing/capacity/calendar?year={y}&centerIds={han}")["months"][0]
    e1 = expect_month(1, 1, "1111100")[0] - (8 if datetime.date(y, 1, 5).weekday() < 5 and datetime.date(y, 1, 5) not in hol else 0) + 2
    check(N(jan["hours"]) == e1, f"ngày ngoại lệ 05/01 còn 2 giờ: tháng 1 của HAN {e1} giờ")
    check(len(call("GET", f"/costing/capacity/calendar?year={y}")["centers"]) == 3, "không chọn trung tâm: lấy mọi trung tâm đang dùng")

    # ---- Tính giá thành: ghi phần vượt Nợ 632 / Có 6274, 623
    A = lambda acc, job, amt, reason="Theo gợi ý": {"kind": "overhead", "account": acc, "job_id": job, "amount": amt, "reason": reason}
    body = lambda ab: {"year": y, "month": m, "mode": "job", "wip_method": "manual", "wip_closing": 0, "products": [], "shared_basis": "direct", "abnormal": ab,
                       "pools": [{"job_id": J, "wip_closing": 0, "wip_quantity": None, "products": [{"item_id": ghe, "warehouse_id": k1, "quantity": 100, "coefficient": 1}]}]}
    total = 10_000_000 + 6_000_000 + 2_000_000 + 3_000_000 + 1_000_000 + 5_000_000
    check(N(call("POST", "/costing/preview", body([]))["total"]) == total, f"không ghi vượt mức: giá thành {total:,}")
    ab = [A("6274", px1, 7_500_000), A("6274", px2, 3_000_000), A("623", px1, 2_250_000), A("623", J, 400_000, "Nhật trình máy: chạy 6 / 10 ngày")]
    call("POST", "/costing/preview", body([A("623", J, 1_000_001)]), expect=400)
    call("POST", "/costing/preview", body([A("6278", None, 1)]), expect=400)
    p = call("POST", "/costing/preview", body(ab))
    check((N(p["total"]), N(p["abnormal_total"])) == (total - 13_150_000, 13_150_000), "ghi 13.150.000 vào 632: giá thành giảm đúng số đó")
    rr = call("POST", "/costing/run", body(ab)); v = rr["excess_voucher_id"]
    led = sql(f"select string_agg(account || ':' || trim_scale(debit) || ':' || trim_scale(credit), ' ' order by account, debit + credit) from ledger_entries where voucher_id = {v}")
    check(led == "623:0:400000 623:0:2250000 6274:0:3000000 6274:0:7500000 632:400000:0 632:2250000:0 632:3000000:0 632:7500000:0", "chứng từ Nợ 632 / Có 623, 6274")
    check(sql(f"select string_agg(description, ' | ' order by id) from ledger_entries where voucher_id = {v} and account = '632' and debit = 400000").startswith("Chi phí máy thi công cố định trên mức bình thường"), "diễn giải: chi phí máy thi công cố định")
    bal = lambda a: N(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{a}%'"))
    check((bal("632"), bal("627"), bal("623"), bal("155")) == (13_150_000, 0, 0, total - 13_150_000), "632 nhận phần vượt, 627 và 623 hết số dư, thành phẩm nhận phần còn lại")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        call("DELETE", f"/costing?year={y}&month={m}")
        save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)
    call("DELETE", f"/costing?year={y}&month={m}")
    check(bal("632") == 0, "huỷ tính giá thành: bỏ chứng từ vượt mức")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from normal_capacities where company_id = {cid}; delete from overhead_fixed_accounts where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "jobs", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T339'") == "0" and os.path.exists(SP):
        os.remove(SP)
