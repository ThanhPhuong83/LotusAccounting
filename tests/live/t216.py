# Thử live (169): kiểm kê kho luân phiên — chính sách (kiểm tra ngưỡng / số lần đếm), phân loại ABC theo giá trị xuất 12 tháng (A 80% / B 95%) và theo số lần
#   xuất, gán nhóm tay có lý do (lần phân loại sau giữ nguyên), lịch đếm (chưa đếm → rải đều từ ngày bắt đầu, dời ngày làm việc; đã đếm → + khoảng cách nhóm),
#   lập biên bản luân phiên chọn mặt hàng / theo hạn, đếm mù (ẩn sổ sách đến khi nhập đủ), chặn trùng biên bản đang mở, dung sai từng nhóm chặn xử lý khi
#   chưa ghi nguyên nhân, độ chính xác + tuân thủ lịch theo nhóm, việc cần làm, quyền.
# Chạy: python -I tests/live/t216.py run | clean (run để lại dữ liệu cho ui/erp-216-shot.js).
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state216.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, h=None):
    data, headers = None, dict(h or H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:400] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if code >= 400:
        return json.loads(txt).get("message", txt) if txt.startswith("{") else txt
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]


def trade(t, date, lines, partner=None):
    return call("POST", "/trade-vouchers", {
        "voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
        "contact_person": None, "description": f"{t} {date}", "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None,
        "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
        "lines": [{"item_id": it, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": q, "unit_price": p, "order_line_id": None, "bin_id": None,
                   "to_bin_id": None} for it, wh, q, p in lines]})["id"]


POLICY = {"basis": "value", "months": 12, "a_pct": 80, "b_pct": 95, "counts_a": 12, "counts_b": 4, "counts_c": 1, "tol_a": 0, "tol_b": 2, "tol_c": 5,
          "tol_value": 0, "start_date": "2026-11-01", "blind": True}

if step == "run":
    cid = call("POST", "/companies", {"code": "T216", "name": "Don vi thu kiem ke luan phien", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    ncc = call("POST", "/partners", {"code": "NCC", "name": "NCC kho", "is_supplier": True, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH", "name": "Khach le", "is_customer": True, "is_active": True})["id"]

    def item(code):
        return call("POST", "/items", {"code": code, "name": f"Hang {code}", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average", "purchase_price": 0})["id"]
    P = {c: item(c) for c in ("P1", "P2", "P3", "P4", "P5")}
    st["items"] = P; save()
    k1 = {w["code"]: w for w in call("GET", "/warehouses")}["KHO1"]["id"]
    st["k1"] = k1; save()
    trade("MH", "2026-06-01", [(P["P1"], k1, 10, 1_000_000), (P["P2"], k1, 20, 200_000), (P["P3"], k1, 50, 20_000), (P["P4"], k1, 100, 5_000),
                               (P["P5"], k1, 10, 10_000)], ncc)
    trade("HD", "2026-09-01", [(P["P1"], k1, 6, 1_500_000), (P["P2"], k1, 10, 300_000), (P["P3"], k1, 25, 30_000), (P["P4"], k1, 20, 8_000)], kh)

    # ---------------- Chính sách ----------------
    s = call("GET", "/cycle-count/schedule?asOf=2026-12-13")
    check(s["configured"] is False, "chưa khai chính sách: lịch dùng tham số mặc định, báo chưa khai")
    msg = call("POST", "/cycle-count/abc/run", {"as_of": "2026-12-01"}, expect=400)
    check("chính sách" in msg, "phân loại phải có chính sách")
    msg = call("PUT", "/cycle-count/policy", dict(POLICY, b_pct=70), expect=400)
    check("nhóm B" in msg, f"ngưỡng B > A: {msg}")
    msg = call("PUT", "/cycle-count/policy", dict(POLICY, counts_b=24), expect=400)
    check("giảm dần" in msg, f"số lần đếm A ≥ B ≥ C: {msg}")
    call("PUT", "/cycle-count/policy", POLICY)
    check(call("GET", "/cycle-count/policy")["policy"]["counts_a"] == 12, "lưu chính sách")

    # ---------------- Phân loại ABC ----------------
    r = call("POST", "/cycle-count/abc/run", {"as_of": "2026-12-01"})
    check((r["a"], r["b"], r["c"]) == (2, 1, 2), f"giá trị xuất 6 tr / 2 tr / 0,5 tr / 0,1 tr / 0 → A A B C C ({r})")
    abc = {x["item_code"]: x for x in call("GET", "/cycle-count/abc")["items"]}
    check(abc["P1"]["abc_class"] == "A" and round(abc["P1"]["share"], 2) == 69.77 and abc["P4"]["abc_class"] == "C", f"P1 chiếm 69,77% ({abc['P1']['share']})")
    msg = call("PUT", f"/cycle-count/abc/{P['P4']}", {"abc_class": "A", "reason": "ngắn"}, expect=400)
    check("lý do" in msg, "gán nhóm tay phải ghi lý do")
    call("PUT", f"/cycle-count/abc/{P['P4']}", {"abc_class": "A", "reason": "Hang de mat cap, kiem hang thang"})
    call("PUT", "/cycle-count/policy", dict(POLICY, basis="hits"))
    r = call("POST", "/cycle-count/abc/run", {"as_of": "2026-12-01"})
    check(r["a"] == 4 and r["manual_kept"] == 0, f"theo số lần xuất (mỗi mặt hàng 1 lần): 4 A, P5 C ({r})")
    call("PUT", "/cycle-count/policy", POLICY)
    r = call("POST", "/cycle-count/abc/run", {"as_of": "2026-12-01"})
    abc = {x["item_code"]: x for x in call("GET", "/cycle-count/abc")["items"]}
    check(r["manual_kept"] == 1 and abc["P4"]["abc_class"] == "A" and abc["P4"]["computed_class"] == "C" and abc["P4"]["manual"],
          "phân loại lại giữ nhóm gán tay P4 = A (tính được C)")

    # ---------------- Lịch đếm ----------------
    s = call("GET", f"/cycle-count/schedule?warehouseId={k1}&asOf=2026-12-13&days=60")
    rows = {x["item_code"]: x for x in s["rows"]}
    print("   ", {k: (v["abc_class"], v["next_due"][:10], v["state"]) for k, v in rows.items()})
    check(s["configured"] and len(rows) == 5 and all(x["state"] == "overdue" for x in rows.values()), "5 mặt hàng tồn kho, chưa đếm lần nào → quá hạn")
    check(rows["P1"]["next_due"][:10] == "2026-11-02" and rows["P2"]["next_due"][:10] == "2026-11-11" and rows["P4"]["next_due"][:10] == "2026-11-23",
          "nhóm A (31 ngày, 3 mặt hàng) rải từ 01/11: ngày 0 / 10 / 20, chủ nhật / thứ bảy dời sang thứ hai")
    cls = {x["abc_class"]: x for x in s["by_class"]}
    check(cls["A"]["items"] == 3 and cls["A"]["interval_days"] == 31 and cls["B"]["interval_days"] == 92, "tổng hợp theo nhóm: khoảng cách 31 / 92 ngày")
    todo = {i["key"]: i for i in call("GET", "/todo")["items"]}
    check(todo.get("cycle-overdue", {}).get("count") == 5 and todo["cycle-overdue"]["severity"] == "warn", "việc cần làm: 5 mặt hàng quá hạn đếm (có nhóm A)")

    # ---------------- Biên bản luân phiên 1: chọn mặt hàng, đếm mù, dung sai ----------------
    c1 = call("POST", "/cycle-count/counts", {"warehouse_id": k1, "date": "2026-12-11", "item_ids": [P["P1"], P["P2"], P["P3"]], "by_bin": False, "blind": None,
                                               "description": None, "members": "Thu kho, ke toan kho"})
    st["c1"] = c1["id"]; save()
    check(c1["items"] == 3 and c1["blind"] is True, "biên bản 3 mặt hàng, đếm mù theo chính sách")
    d = call("GET", f"/stocktakes/{c1['id']}")
    check(d["blind_hidden"] and all(l["system_qty"] is None for l in d["lines"]) and d["header"]["cycle"], "đếm mù: ẩn số sổ sách")
    check(sorted(l["abc_class"] for l in d["lines"]) == ["A", "A", "B"], "dòng giữ nhóm lúc lập")
    msg = call("POST", "/cycle-count/counts", {"warehouse_id": k1, "date": "2026-12-11", "item_ids": [P["P1"]], "by_bin": False, "blind": None,
                                                "description": None, "members": None}, expect=409)
    check("chưa xử lý" in msg, "mặt hàng đang trong biên bản mở không lập trùng")
    call("PUT", f"/stocktakes/{c1['id']}", {"description": None, "members": None, "lines": [
        {"item_id": P["P1"], "actual_qty": 4, "note": None}, {"item_id": P["P2"], "actual_qty": 9, "note": None}]})
    check(call("GET", f"/stocktakes/{c1['id']}")["blind_hidden"], "còn dòng chưa đếm → vẫn ẩn")
    call("PUT", f"/stocktakes/{c1['id']}", {"description": None, "members": None, "lines": [{"item_id": P["P3"], "actual_qty": 25, "note": None}]})
    d = call("GET", f"/stocktakes/{c1['id']}")
    check(not d["blind_hidden"] and {l["item_code"]: l["diff_qty"] for l in d["lines"]}["P2"] == -1, "đếm đủ → hiện sổ sách, P2 thiếu 1")
    msg = call("POST", f"/stocktakes/{c1['id']}/finish", {}, expect=409)
    check("vượt dung sai" in msg and "P2" in msg and "P1" not in msg, f"P2 thiếu 10% > dung sai A 0% → phải ghi nguyên nhân: {msg}")
    call("PUT", f"/stocktakes/{c1['id']}", {"description": None, "members": None, "lines": [{"item_id": P["P2"], "actual_qty": 9, "note": "Dem lai lan 2 van thieu 1, hu hong"}]})
    r = call("POST", f"/stocktakes/{c1['id']}/finish", {})
    check(r["shortage_lines"] == 1 and r["shortage_voucher_no"], f"xử lý chênh lệch: phiếu xuất thiếu {r['shortage_voucher_no']}")

    # ---------------- Biên bản 2: theo hạn ----------------
    s = call("GET", f"/cycle-count/schedule?warehouseId={k1}&asOf=2026-12-11&days=120")
    rows = {x["item_code"]: x for x in s["rows"]}
    check(rows["P1"]["next_due"][:10] == "2027-01-11" and rows["P3"]["next_due"][:10] == "2027-03-15" and rows["P1"]["state"] == "upcoming",
          "đã đếm 11/12: A hạn 11/01/2027, B + 92 ngày = 13/03 (thứ bảy) → 15/03/2027")
    c2 = call("POST", "/cycle-count/counts", {"warehouse_id": k1, "date": "2026-12-11", "item_ids": None, "by_bin": False, "blind": False,
                                               "description": None, "members": None})
    st["c2"] = c2["id"]; save()
    d = call("GET", f"/stocktakes/{c2['id']}")
    check(c2["items"] == 2 and sorted(l["item_code"] for l in d["lines"]) == ["P4", "P5"] and not d["blind_hidden"], "theo hạn: P4, P5; không đếm mù")
    call("PUT", f"/stocktakes/{c2['id']}", {"description": None, "members": None, "lines": [
        {"item_id": P["P4"], "actual_qty": 80, "note": None}, {"item_id": P["P5"], "actual_qty": 10, "note": None}]})
    r = call("POST", f"/stocktakes/{c2['id']}/finish", {})
    check(r["shortage_lines"] == 0 and r["surplus_lines"] == 0, "khớp sổ sách: không lập phiếu")
    msg = call("POST", "/cycle-count/counts", {"warehouse_id": k1, "date": "2026-12-11", "item_ids": None, "by_bin": False, "blind": None,
                                                "description": None, "members": None}, expect=400)
    check("Không có mặt hàng đến hạn" in msg, "hết mặt hàng đến hạn")

    # ---------------- Độ chính xác, việc cần làm ----------------
    a = call("GET", "/cycle-count/accuracy?from=2026-12-01&to=2026-12-31")
    bc = {x["abc_class"]: x for x in a["by_class"]}
    print("   ", {k: (v["counts"], v["within"], v["accuracy"], v["compliance"], v["abs_diff_value"]) for k, v in bc.items()})
    check((bc["A"]["counts"], bc["A"]["within"], bc["A"]["accuracy"]) == (3, 2, 66.67) and bc["B"]["accuracy"] == 100 and bc["C"]["counts"] == 1,
          "độ chính xác A 2/3 = 66,67%, B 100%, C 1 lần")
    check(bc["A"]["abs_diff_value"] == 200000 and bc["A"]["compliance"] == 96.77, "chênh lệch A 200 nghìn; tuân thủ lịch A = 3 lần / (3 mặt hàng × 12 × 31 / 365 = 3,1) = 96,77%")
    todo = {i["key"] for i in call("GET", "/todo")["items"]}
    check("cycle-overdue" not in todo, "đã đếm hết → không còn việc quá hạn")
    call("DELETE", f"/cycle-count/abc/{P['P4']}")
    check({x["item_code"]: x for x in call("GET", "/cycle-count/abc")["items"]}["P4"]["abc_class"] == "C", "bỏ gán tay → về nhóm tính được C")
    call("PUT", f"/cycle-count/abc/{P['P4']}", {"abc_class": "A", "reason": "Hang de mat cap, kiem hang thang"})

    # ---------------- Quyền ----------------
    rr = call("POST", "/roles", {"code": "KHO216", "name": "Thu kho 216", "permissions": ["voucher.view", "voucher.edit", "cat.view", "report.view"]})
    st["roles"] = [rr["id"]]; save()
    u = call("POST", "/users", {"must_change_password": False, "username": "kho216", "full_name": "Thu kho 216", "email": None, "password": "Thu@123456", "role_id": rr["id"], "is_admin": False,
                                "is_active": True, "company_ids": [cid]})
    st["users"] = [u["id"]]; save()
    hu = {"X-Company-Id": str(cid), "Authorization": login("kho216", "Thu@123456")}
    check(len(call("GET", f"/cycle-count/schedule?warehouseId={k1}&asOf=2026-12-13", h=hu)["rows"]) >= 0, "thủ kho xem lịch đếm")
    call("PUT", "/cycle-count/policy", POLICY, expect=403, h=hu)
    call("POST", "/cycle-count/abc/run", {"as_of": "2026-12-01"}, expect=403, h=hu)
    call("PUT", f"/cycle-count/abc/{P['P5']}", {"abc_class": "A", "reason": "Thu kho tu gan nhom"}, expect=403, h=hu)
    n = int(sql(f"select count(*) from audit_log where company_id = {cid} and entity in ('abc', 'cycle-policy')"))
    check(n >= 8, f"nhật ký chính sách / phân loại ({n})")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stocktakes where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from item_abc where company_id = {cid}; "
                  f"delete from abc_runs where company_id = {cid}; delete from cycle_count_policies where company_id = {cid}; "
                  f"delete from item_openings where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from company_settings where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid} or (entity = 'user' and entity_id = '{uid}'); delete from user_companies where user_id = {uid}; "
                  f"delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
