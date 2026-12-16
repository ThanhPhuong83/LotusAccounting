# Thử live (250): phiếu nhập thành phẩm khi báo hoàn thành theo quy trình duyệt phiếu nhập kho — lưu nháp, gửi duyệt, chưa vào kho; duyệt xong ghi sổ; từ chối, xoá lần báo;
# tính giá thành chặn khi còn phiếu chờ, thay giá thực tế trên phiếu đã duyệt không phải duyệt lại; quy trình không tự gửi; không quy trình thì ghi sổ ngay.
# Chạy: python -I tests/live/t304.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state304.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False):
    data, headers = None, dict(H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n".encode()
                + content + f"\r\n--{boundary}--\r\n".encode())
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vch(t, date, lines):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": t + " " + date,
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"description": None, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None, **l} for l in lines]})["id"]


def tv(t, date, lines, partner=None, acc=None, order=None, expect=200):
    r = call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
             "partner_address": None, "contact_person": None, "description": t, "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None,
             "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": order,
             "lines": [{"warehouse_id": st["wh"], "vat_rate": 10, "account": None, "unit_price": None, **l} for l in lines]}, expect=expect)
    return r["id"] if expect == 200 else None


def po(lines, date, job=None):
    o = call("POST", "/production-orders", {"code": None, "order_date": date, "due_date": None, "job_id": job, "warehouse_id": st["wh"], "finished_warehouse_id": st["wh"],
                                            "description": "Lenh", "lines": [{"item_id": i, "quantity": q, "note": None} for i, q in lines]})["id"]
    return o, {l["item_id"]: l["id"] for l in call("GET", f"/production-orders/{o}")["lines"]}


def complete(o, date, lines, expect=200):
    return call("POST", f"/production-orders/{o}/completions", {"date": date, "lines": [{"line_id": l, "quantity": q, "note": None, **k} for l, q, k in lines]}, expect=expect)


def bal(acc, to="2099-12-31"):
    return float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%' and posting_date <= '{to}'"))


def price(no):
    return float(sql(f"select t.unit_price from trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = {st['cid']} and v.voucher_no = '{no}'"))


def near(ps, unit):
    """Đơn giá từng phiếu = thành tiền đã làm tròn đồng / SL — lệch nhau dưới 1 đồng."""
    return all(abs(x - unit) < 1 for x in ps)


def cogs(vid):
    return float(sql(f"select coalesce(sum(debit), 0) from ledger_entries where voucher_id = {vid} and account like '632%'"))


def prods(y, m):
    return [{"item_id": c["item_id"], "warehouse_id": c["warehouse_id"], "quantity": c["quantity"], "coefficient": 1, "norm_cost": None, "completion_id": c["completion_id"],
             "lot_no": c["lot_no"], "expiry_date": c["expiry_date"], "job_id": c["job_id"], "receipt_no": c["receipt_no"]} for c in call("GET", f"/production-orders/completions?year={y}&month={m}")]


def costing(y, m, products, expect=200, mode="simple", pools=None, preview=False):
    return call("POST", "/costing/" + ("preview" if preview else "run"), {"year": y, "month": m, "wip_closing": 0, "products": products, "mode": mode, "alloc_method": "coefficient",
                "wip_method": "manual", "shared_basis": "direct", "pools": pools}, expect=expect)


def settings(**k):
    s = call("GET", "/system/settings")
    return call("PUT", "/system/settings", {**s, "attachment_quota_mb": s["attachment_quota_mb"] or 0, **k})


def rule(auto, skip=False, active=True, max_=None):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']} and name = 'RNK'")
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": "RNK", "doc_kind": "voucher", "doc_types": ["NK"], "min_amount": 0, "is_active": active, "note": None, "auto_post": True,
                                     "auto_submit": auto, "skip_submitter": skip, "auto_recurring": False, "steps": [{"name": "Quan doc", "user_ids": [st["me"] if skip else st["u2"]]}]})


def vst(no):
    return sql(f"select status from vouchers where company_id = {st['cid']} and voucher_no = '{no}'")


def stock(i):
    return float(sql(f"select coalesce(sum(qty_in - qty_out), 0) from stock_entries where company_id = {st['cid']} and item_id = {i}"))


def decide(no, ok=True):
    """Người duyệt (tài khoản thứ hai) duyệt / từ chối phiếu."""
    rid = int(sql(f"select a.id from approval_requests a join vouchers v on v.id = a.voucher_id where v.company_id = {st['cid']} and v.voucher_no = '{no}' and a.status = 'pending'"))
    mine = H["Authorization"]; H["Authorization"] = st["tok2"]
    r = call("POST", f"/approvals/{rid}/{'approve' if ok else 'reject'}", {"note": None if ok else "Sai so luong"})
    H["Authorization"] = mine
    return r


if step == "run":
    cid = call("POST", "/companies", {"code": "T304", "name": "Don vi thu duyet nhap thanh pham", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); st["me"] = int(sql("select id from users where username = 'admin'"))
    st["u2"] = call("POST", "/users", {"must_change_password": False, "username": "t304u", "full_name": "Quan doc T304", "email": None, "password": "T304@pass1x", "role_id": None, "is_admin": True, "is_active": True, "company_ids": [cid]})["id"]; save()
    st["tok2"] = "Bearer " + call("POST", "/auth/login", {"username": "t304u", "password": "T304@pass1x"})["token"]
    sup = call("POST", "/partners", {"code": "N1", "name": "NCC", "tax_code": None, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    item = lambda c, t, **k: call("POST", "/items", {"code": c, "name": "Hang " + c, "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", **k})["id"]
    nvl, tp, ts = item("NVL", "material"), item("TP", "finished"), item("TPS", "finished", track_serial=True)
    tv("MH", "2026-01-05", [{"item_id": nvl, "quantity": 10000, "unit_price": 1000}], sup, "331")
    settings(completion_receipt=True)
    o, l = po([(tp, 1000), (ts, 10)], "2026-02-01")
    tv("XK", "2026-02-02", [{"item_id": nvl, "quantity": 2000}], None, "621", o)

    # ---- Không có quy trình: ghi sổ ngay
    r = complete(o, "2026-02-05", [(l[tp], 50, {"unit_cost": 9000})])
    check(vst(r["receipts"][0]) == "posted" and r["notes"] == [] and stock(tp) == 50, "không có quy trình duyệt: nhập kho, ghi sổ ngay")

    # ---- Có quy trình tự gửi duyệt
    rule(True)
    r = complete(o, "2026-02-06", [(l[tp], 100, {"unit_cost": 9000}), (l[ts], 1, {"unit_cost": 5000, "serials": ["S1"]})])
    a, b = r["receipts"]
    check(vst(a) == "draft" and vst(b) == "draft" and stock(tp) == 50 and len(r["notes"]) == 2 and "gửi duyệt" in r["notes"][0], f"có quy trình: lưu nháp, gửi duyệt, chưa vào kho ({r['notes'][0]})")
    check(sql(f"select sum(quantity)::float from production_completions where order_id = {o}") == "151", "báo hoàn thành vẫn được ghi nhận")
    e = costing(2026, 2, prods(2026, 2), expect=409)
    check("chưa ghi sổ" in e["message"] and "đang chờ duyệt" in e["message"] and a in e["message"], f"tính giá thành: chặn, nêu phiếu chờ ({e['message'][:120]})")
    costing(2026, 2, prods(2026, 2), expect=409, preview=True)
    va = int(sql(f"select id from vouchers where company_id = {cid} and voucher_no = '{a}'"))
    call("POST", f"/trade-vouchers/{va}/post", {}, expect=(400, 409))
    d = decide(a)
    check(d["posted"] and vst(a) == "posted" and stock(tp) == 150, f"duyệt xong: tự ghi sổ, vào kho ({d})")
    decide(b, ok=False)
    check(vst(b) == "draft" and stock(ts) == 0, "từ chối: vẫn nháp")
    c = int(sql(f"select id from production_completions where receipt_voucher_id = (select id from vouchers where company_id = {cid} and voucher_no = '{b}')"))
    call("DELETE", f"/production-orders/completions/{c}")
    check(vst(b) == "", "xoá lần báo hoàn thành: xoá luôn phiếu nháp bị từ chối")

    # ---- Đang chờ duyệt thì xoá được lần báo
    r = complete(o, "2026-02-07", [(l[tp], 10, {"unit_cost": 9000})])
    c = int(sql(f"select max(id) from production_completions where order_id = {o}"))
    call("DELETE", f"/production-orders/completions/{c}")
    check(vst(r["receipts"][0]) == "" and sql(f"select count(*) from approval_requests where company_id = {cid} and status = 'pending'") == "0", "xoá lần báo đang chờ duyệt: hết lần gửi duyệt treo")

    # ---- Giá thực tế cao hơn giá đã duyệt: không phải duyệt lại
    run = costing(2026, 2, prods(2026, 2))
    check(run["repriced"] == 2 and price(a) > 9000 and vst(a) == "posted", f"tính giá thành: thay giá {price(a):,.0f} trên phiếu đã duyệt, không đòi duyệt lại")

    # ---- Quy trình không tự gửi; người lập là người duyệt
    rule(False)
    r = complete(o, "2026-03-02", [(l[tp], 5, {"unit_cost": 9000})])
    n = r["receipts"][0]
    check(vst(n) == "draft" and "bấm Gửi duyệt" in r["notes"][0] and sql(f"select count(*) from approval_requests where company_id = {cid} and status = 'pending'") == "0", "quy trình không tự gửi: lưu nháp, nhắc gửi duyệt")
    rule(True, skip=True)
    r = complete(o, "2026-03-03", [(l[ts], 1, {"unit_cost": 5000, "serials": ["S9"]})])
    check(vst(r["receipts"][0]) == "posted" and r["notes"] == [] and stock(ts) == 1, "người lập là người duyệt: duyệt tự động, ghi sổ luôn")

    # ---- Tắt nhập kho khi báo hoàn thành: phiếu do tính giá thành lập không kẹt quy trình duyệt, có dấu vết tự duyệt
    settings(completion_receipt=False); rule(False)
    complete(o, "2026-04-05", [(l[tp], 20, {})]); tv("XK", "2026-04-02", [{"item_id": nvl, "quantity": 100}], None, "621", o); s0 = stock(tp)
    run = costing(2026, 4, prods(2026, 4)); nk = run["nk_voucher_id"]
    au = lambda v: sql(f"select a.status || ':' || string_agg(x.action || ' ' || x.note, ',') from approval_requests a join approval_actions x on x.request_id = a.id where a.voucher_id = {v} group by a.id")
    check(sql(f"select status from vouchers where id = {nk}") == "posted" and stock(tp) == s0 + 20 and au(nk).startswith("approved:auto"), f"tính giá thành: ghi sổ, lịch sử duyệt ghi tự duyệt ({au(nk)})")
    run = costing(2026, 4, prods(2026, 4)); check(run["nk_voucher_id"] != nk and au(run["nk_voucher_id"]) != "" and au(nk) == "", "tính lại: phiếu mới tự duyệt lại, hết lần duyệt của phiếu cũ")
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from period_jobs where company_id = {cid}; "
                  f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from production_orders where company_id = {cid}; delete from serials where company_id = {cid}; delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
        if st.get("u2"): print(sql(f"delete from audit_log where user_id = {st['u2']}"), sql(f"delete from users where id = {st['u2']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
