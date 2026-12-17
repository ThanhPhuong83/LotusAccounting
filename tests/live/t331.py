import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (273 — nhân công, chi phí chung cố định trên mức bình thường): mức giờ công vượt, TK chi phí chung cố định, công suất bình thường, gợi ý, kế toán xác nhận, Nợ 632 / Có 622, 627.
# Chạy: python tests/live/t331.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-341-shot.js). Đơn vị T331. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state331.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, h=None):
    data, headers = None, dict(h or H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    print(f"{'OK ' if (code in expect if isinstance(expect, tuple) else code == expect) else 'BAD'} {method} {path} -> {code} {txt[:300] if not (code in expect if isinstance(expect, tuple) else code == expect) or code >= 400 else ''}")
    if not (code in expect if isinstance(expect, tuple) else code == expect):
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
    cid = call("POST", "/companies", {"code": "T331", "name": "Đơn vị thử chi phí vượt mức", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    wc = call("POST", "/work-centers", {"code": "HAN", "name": "Tổ hàn", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0,
                                        "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": 10, "name": "Hàn", "work_center_id": wc, "setup_hours": 0, "run_hours": 0.1, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    J = call("POST", "/jobs", {"code": "DH01", "name": "Đơn hàng 01", "is_active": True})["id"]
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(10), "job_id": J, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": 100, "note": None}]})["id"]
    op = call("GET", f"/production-orders/{mo}")["operations"][0]["id"]
    call("POST", f"/production-ops/{op}/reports", {"date": D(0), "good": 100, "scrap": 0, "machine_hours": 10, "labor_hours": 15, "worker": None, "note": None})
    PK = lambda acc, amt, job: call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "description": "Chi phí", "currency": "VND", "exchange_rate": 1, "attachments_count": 0, "post": True,
                                                          "lines": [{"debit_account": acc, "credit_account": "1111", "amount": amt, "description": None, "partner_id": None, "job_id": job}]})
    for acc, amt, job in (("622", 7000000, J), ("622", 500000, None), ("6274", 10000000, None), ("6278", 2000000, None)): PK(acc, amt, job)
    y, m = TODAY.year, TODAY.month
    INFO = lambda: call("GET", f"/costing?year={y}&month={m}")["abnormal"]
    R = lambda: {(r["kind"], r["account"], r["job_id"]): r for r in INFO()["rows"]}

    # ---- Chưa khai: có dòng nhân công, không gợi ý; 627 chưa khai cố định thì không có dòng
    r = R(); check(set(r) == {("labor", "622", J), ("labor", "622", None)} and all(N(x["suggest_amount"]) == 0 for x in r.values()), "chưa khai mức vượt: liệt kê 622, không gợi ý; chưa khai 627 cố định")
    ST = lambda v, e=200: call("PUT", "/system/settings", {"labor_excess_rate": v}, expect=e)
    ST(1.234, 400); ST(1001, 400); check(N(ST(20)["labor_excess_rate"]) == 20 and N(ST(None)["labor_excess_rate"]) == 20, "khai mức giờ công vượt 20%, để trống là giữ")
    r = R(); check((N(r[("labor", "622", J)]["suggest_amount"]), N(r[("labor", "622", None)]["suggest_amount"])) == (1400000, 100000), "giờ công 15, chuẩn 10, cho phép 12: vượt 3 giờ, gợi ý 7.000.000 × 3/15 = 1.400.000 và 500.000 × 3/15 = 100.000")
    check("vượt 3 giờ" in r[("labor", "622", J)]["basis"], "nêu căn cứ")

    # ---- Công suất bình thường
    CAP = lambda fixed, caps, e=200: call("PUT", "/costing/capacity", {"fixed_accounts": fixed, "capacities": [{"plant_id": p, "basis": b, "hours": h, "note": None} for p, b, h in caps]}, expect=e)
    CAP(["6311"], [], 400); CAP([], [(None, "machine", 20)], 400); CAP(["6274"], [(None, "machine", 20), (None, "labor", 10)], 400); CAP(["6274"], [(None, "xyz", 20)], 400); CAP(["6274"], [(None, "machine", 0)], 400); CAP(["6274"], [(999999, "machine", 20)], 400)
    CAP(["6274"], [(None, "machine", 20)]); g = call("GET", "/costing/capacity"); check(g["fixed_accounts"] == ["6274"] and N(g["capacities"][0]["hours"]) == 20, "khai 6274 cố định, công suất 20 giờ máy một tháng")
    r = R(); x = r[("overhead", "6274", None)]; check(N(x["suggest_amount"]) == 5000000 and ("overhead", "6278", None) not in r, "chạy 10 / 20 giờ máy: gợi ý 10.000.000 × 50% = 5.000.000; 6278 không cố định thì không gợi ý")
    check([(N(c["hours"]), N(c["actual"])) for c in INFO()["capacities"]] == [(20, 10)], "màn hiện công suất bình thường và thực tế")

    # ---- Tính giá thành
    A = lambda kind, acc, job, amt, reason="Theo gợi ý": {"kind": kind, "account": acc, "job_id": job, "amount": amt, "reason": reason}
    good = [A("labor", "622", J, 1400000, "Tăng ca chưa quen máy"), A("labor", "622", None, 100000), A("overhead", "6274", None, 5000000, "Thiếu đơn hàng tháng này")]
    body = lambda ab: {"year": y, "month": m, "mode": "job", "wip_method": "manual", "wip_closing": 0, "products": [], "shared_basis": "direct", "abnormal": ab,
                       "pools": [{"job_id": J, "wip_closing": 0, "wip_quantity": None, "products": [{"item_id": ghe, "warehouse_id": k1, "quantity": 100, "coefficient": 1}]}]}
    PV = lambda ab, e=200: call("POST", "/costing/preview", body(ab), expect=e)
    PV([A("labor", "622", J, 7000001)], 400); PV([A("labor", "622", J, 1, "")], 400); PV([A("overhead", "6278", None, 1)], 400); PV([A("labor", "6274", None, 1)], 400); PV([A("labor", "622", J, 1), A("labor", "622", J, 2)], 400)
    PV([A("labor", "622", J, 1.5)], 400); PV([A("xxx", "622", J, 1)], 400); call("POST", "/costing/preview", {**body(good), "excess_account": "642"}, expect=400)
    check(N(PV([])["total"]) == 19500000, "không ghi vượt mức: giá thành 19.500.000")
    p = PV(good); check((N(p["total"]), N(p["abnormal_total"])) == (13000000, 6500000), "ghi 6.500.000 vào 632: giá thành còn 13.000.000")
    rr = call("POST", "/costing/run", body(good)); v = rr["excess_voucher_id"]
    led = sql(f"select string_agg(account || ':' || trim_scale(debit) || ':' || trim_scale(credit), ' ' order by account, debit + credit) from ledger_entries where voucher_id = {v}")
    check(led == "622:0:100000 622:0:1400000 6274:0:5000000 632:100000:0 632:1400000:0 632:5000000:0", "chứng từ Nợ 632 / Có 622, 6274")
    bal = lambda a: N(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{a}%'"))
    check((bal("632"), bal("155"), bal("622"), bal("627")) == (6500000, 13000000, 0, 0), "632 nhận 6.500.000, thành phẩm 13.000.000, 622 và 627 hết số dư")
    check(sql(f"select string_agg(kind || ':' || account || ':' || trim_scale(amount), ',' order by amount) from costing_abnormal where company_id = {cid}") == "labor:622:100000,labor:622:1400000,overhead:6274:5000000", "lưu chi tiết phần vượt")
    d = call("GET", f"/costing?year={y}&month={m}")["run"]["detail"]; check(N(d["abnormal_total"]) == 6500000 and len(d["abnormal"]) == 3, "kết quả đã lưu có phần vượt")
    call("DELETE", f"/vouchers/{v}", expect=(400, 409))
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)
    call("DELETE", f"/costing?year={y}&month={m}"); check(sql(f"select count(*) from costing_abnormal where company_id = {cid}") == "0" and bal("632") == 0 and sql(f"select count(*) from vouchers where id = {v}") == "0", "huỷ tính giá thành: bỏ cả chứng từ và chi tiết phần vượt")
    ST(-1); check(all(N(x["suggest_amount"]) == 0 for x in INFO()["rows"] if x["kind"] == "labor"), "bỏ khai mức vượt: không còn gợi ý nhân công")
    CAP(["6274"], []); check(N(R()[("overhead", "6274", None)]["suggest_amount"]) == 0 and "chưa khai công suất" in R()[("overhead", "6274", None)]["basis"], "bỏ công suất bình thường: không gợi ý chi phí chung")
    rr = call("POST", "/costing/run", body([])); check(N(rr["total"]) == 19500000 and rr["excess_voucher_id"] is None, "không khai gì: giá thành tính như trước")
    call("DELETE", f"/costing?year={y}&month={m}")
    # ---- Nhiều nhà máy: công suất riêng của nhà máy, so với giờ của lệnh thuộc nhà máy
    call("PUT", "/plants/settings", {"enabled": True, "costing": True}); nm = call("GET", "/plants")["plants"][0]; PK("6274", 1000000, nm["job_id"])
    CAP(["6274"], [(nm["id"], "machine", 40)]); x = R()[("overhead", "6274", nm["job_id"])]; check(N(x["suggest_amount"]) == 750000 and "nhà máy NM1" in x["basis"], "nhà máy NM1 chạy 10 / 40 giờ máy: gợi ý 750.000")
    check(N(R()[("overhead", "6274", None)]["suggest_amount"]) == 0, "chi phí chung của cả đơn vị: chưa khai công suất cả đơn vị nên không gợi ý")
    CAP(["6274"], [(nm["id"], "machine", 40), (None, "labor", 30)]); check(N(R()[("overhead", "6274", None)]["suggest_amount"]) == 5000000, "khai thêm công suất cả đơn vị 30 giờ công, chạy 15: gợi ý 5.000.000")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"update production_orders set toll_order_id = null where company_id = {cid}; delete from toll_orders where company_id = {cid}; delete from ncrs where company_id = {cid}; delete from crm_cases where company_id = {cid}; delete from qc_dispositions where company_id = {cid}; delete from qc_checks where company_id = {cid}; " + "".join(f"delete from {t} where company_id = {cid}; " for t in ("mrp_runs", "period_jobs", "vouchers", "production_orders", "orders", "boms", "routing_operations", "qc_plans", "defect_reasons", "work_centers", "item_openings", "items", "partners", "warehouses", "plants", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T331'") == "0" and os.path.exists(SP):
        os.remove(SP)
