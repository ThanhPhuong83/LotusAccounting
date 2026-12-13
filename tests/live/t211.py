# Thử live (164): phạm vi dữ liệu theo người dùng + xung đột quyền.
#   Phạm vi: quản trị gán kho / mã thống kê (mã cha gồm mã con) / vụ việc cho người dùng (kiểm người quản trị, người ngoài đơn vị, mã khác đơn vị,
#   nhật ký); người bị giới hạn: chức năng chưa hỗ trợ phạm vi bị chặn (sổ sách, việc cần làm), danh mục kho / mã thống kê / vụ việc lọc theo phạm vi,
#   danh sách / xem / sửa / xoá / ghi sổ chứng từ (kế toán, hàng hoá), đơn hàng, đề nghị thu chi chỉ trong phạm vi; dòng thiếu chiều / ngoài phạm vi
#   bị chặn; chỉ giới hạn kho thì không lập phiếu chi / đề nghị; báo cáo kho chỉ kho trong phạm vi; người duyệt bị giới hạn chỉ duyệt đề nghị trong
#   phạm vi; phiếu lập từ đề nghị mang bộ phận / dự án; bỏ giới hạn → thấy hết.
#   Xung đột quyền: nạp 13 quy tắc mặc định, báo cáo vi phạm (quản trị vi phạm mọi quy tắc), chấp nhận rủi ro (lý do / biện pháp ≥ 10 ký tự, không tự
#   chấp nhận, hạn), hết hạn → cần xử lý lại, thu hồi, tắt / sửa / xoá quy tắc, trùng cặp quyền, nạp lại mặc định, cảnh báo khi lưu vai trò / người dùng.
# Chạy: python -I tests/live/t211.py run | clean (run để lại dữ liệu cho ui/erp-211-shot.js).
import json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state211.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
DENIED = "bị giới hạn phạm vi dữ liệu"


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
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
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
ADMIN_ID = int(sql("select id from users where username = 'admin'"))
step = sys.argv[1]


def user(code, perms, cid, companies=None):
    r = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})
    st.setdefault("roles", []).append(r["id"]); save()
    u = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": None, "password": "Thu@123456", "role_id": r["id"],
                                "is_admin": False, "is_active": True, "company_ids": [cid] if companies is None else companies})
    st.setdefault("users", []).append(u["id"]); save()
    return u["id"], r, u


def hdr(code):
    return {"X-Company-Id": str(st["cid"]), "Authorization": login(code.lower(), "Thu@123456")}


def pc(lines, h=None, expect=200, post=False):
    r = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": "2026-03-10", "posting_date": "2026-03-10", "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi thu 211",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": "1111", "attachments_count": 0,
                                      "post": post,
                                      "lines": [dict({"debit_account": "6428", "credit_account": "1111", "amount": 100_000, "description": "Chi",
                                                      "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None, "stat_code_id": None}, **l)
                                                for l in lines]}, expect=expect, h=h)
    return r["id"] if isinstance(r, dict) else r


def trade(t, lines, h=None, expect=200, post=True, header_account=None, partner=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": "2026-03-05", "posting_date": "2026-03-05", "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} thu 211",
         "header_account": header_account, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
         "lines": [dict({"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                         "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": 10,
                         "unit_price": 50_000, "order_line_id": None, "stat_code_id": None}, **l) for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect, h=h)
    return r["id"] if isinstance(r, dict) else r


def order(lines, h=None, expect=200):
    b = {"kind": "SO", "order_no": None, "order_date": "2026-03-12", "delivery_date": None, "partner_id": st["kh"], "description": "SO thu 211", "status": "open",
         "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": st["item"], "quantity": 1, "unit_price": 100_000, "description": None, "discount_rate": None, "discount_amount": None,
                    "vat_rate": 10, "stat_code_id": s} for s in lines]}
    r = call("POST", "/orders", b, expect=expect, h=h)
    return r["id"] if isinstance(r, dict) else r


def request(stat=None, job=None, h=None, expect=200):
    r = call("POST", "/cash-requests", {"id": None, "kind": "payment", "request_date": "2026-03-15", "due_date": None, "partner_id": None,
                                        "requester": "Thu 211", "account": "6428", "amount": 250_000, "reason": "Mua van phong pham bo phan",
                                        "stat_code_id": stat, "job_id": job}, expect=expect, h=h)
    return r["id"] if isinstance(r, dict) else r


def scope(uid, w=(), s=(), j=(), expect=200):
    return call("PUT", f"/data-scope/users/{uid}", {"warehouse_ids": list(w), "stat_code_ids": list(s), "job_ids": list(j)}, expect=expect)


def ids(rows):
    return sorted(r["id"] for r in rows)


def report():
    return call("GET", "/sod/report")


if step == "run":
    cid = call("POST", "/companies", {"code": "T211", "name": "Don vi thu pham vi du lieu", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    W = {c: call("POST", "/warehouses", {"code": c, "name": f"Kho {c}", "address": None, "keeper": None, "inventory_account": None, "partner_id": None,
                                          "is_active": True})["id"] for c in ("K1", "K2")}
    S = {}
    S["BP"] = call("POST", "/stat-codes", {"code": "BP", "name": "Khoi kinh doanh", "parent_id": None, "is_active": True})["id"]
    S["BP1"] = call("POST", "/stat-codes", {"code": "BP1", "name": "Phong kinh doanh 1", "parent_id": S["BP"], "is_active": True})["id"]
    S["BP2"] = call("POST", "/stat-codes", {"code": "BP2", "name": "Phong ke toan", "parent_id": None, "is_active": True})["id"]
    J = {c: call("POST", "/jobs", {"code": c, "name": f"Du an {c}", "is_active": True})["id"] for c in ("DA1", "DA2")}
    st["ncc"] = call("POST", "/partners", {"code": "NCC211", "name": "Nha cung cap 211", "is_supplier": True, "is_active": True})["id"]
    st["kh"] = call("POST", "/partners", {"code": "KH211", "name": "Khach hang 211", "is_customer": True, "is_active": True})["id"]
    st["item"] = call("POST", "/items", {"code": "H211", "name": "Hang thu 211", "unit": "Cai", "item_type": "goods", "group_id": None, "inventory_account": None,
                                         "revenue_account": None, "cogs_account": None, "expense_account": None, "vat_rate": 10, "sale_price": 0,
                                         "purchase_price": 0, "min_stock": 0, "cost_method": "average", "barcode": None, "note": None, "is_active": True})["id"]
    st.update(W=W, S=S, J=J); save()

    # Chứng từ của quản trị (không giới hạn): mua vào K1 / K2, phiếu chi theo bộ phận / dự án / không chiều.
    mh1 = trade("MH", [{"warehouse_id": W["K1"], "stat_code_id": S["BP1"]}], header_account="331", partner=st["ncc"])
    mh2 = trade("MH", [{"warehouse_id": W["K2"], "stat_code_id": S["BP2"]}], header_account="331", partner=st["ncc"])
    pc_bp1 = pc([{"stat_code_id": S["BP1"]}])
    pc_bp2 = pc([{"stat_code_id": S["BP2"]}])
    pc_da1 = pc([{"job_id": J["DA1"]}])
    pc_none = pc([{}])
    pc_mix = pc([{"stat_code_id": S["BP1"]}, {"stat_code_id": S["BP2"]}])
    st.update(mh1=mh1, mh2=mh2, pc_bp1=pc_bp1, pc_bp2=pc_bp2); save()

    KHO, _, _ = user("KHO211", ["voucher.view", "voucher.edit", "report.view", "cat.view"], cid)
    BP, rbp, ubp = user("BP211", ["voucher.view", "voucher.edit", "voucher.post", "cat.view"], cid)
    DUYET, _, _ = user("DUYET211", ["voucher.view", "cash.approve", "cat.view"], cid)
    DA, _, _ = user("DA211", ["voucher.view", "voucher.edit", "cat.view"], cid)
    NGOAI, _, _ = user("NGOAI211", ["voucher.view"], cid, companies=[])
    st.update(KHO=KHO, BP=BP, DUYET=DUYET, DA=DA); save()
    # Cảnh báo xung đột quyền ngay khi lưu vai trò / người dùng (BP211: lập + ghi sổ).
    check(any(c["code"] == "SOD-01" for c in rbp["sod_conflicts"]), "lưu vai trò lập + ghi sổ → cảnh báo SOD-01")
    check([c["code"] for c in ubp["sod_conflicts"]] == ["SOD-01"] and ubp["sod_conflicts"][0]["company_id"] == cid, "lưu người dùng → cảnh báo SOD-01 ở đơn vị T211")
    check(sql(f"select count(*) from audit_log where action = 'sod-warning' and entity_id = '{BP}'") == "1", "nhật ký cảnh báo xung đột khi lưu người dùng")
    pv = call("POST", "/sod/preview", {"user_id": None, "role_id": None, "is_admin": False, "permissions": ["cat.edit", "payment.release", "voucher.edit"],
                                       "company_ids": [cid]})
    check(sorted(x["code"] for x in pv) == ["SOD-03", "SOD-04"], f"xem trước bộ quyền: {[x['code'] for x in pv]}")

    # ---------------- Gán phạm vi ----------------
    m = scope(ADMIN_ID, w=[W["K1"]], expect=400)
    check("Quản trị hệ thống" in m, f"không giới hạn quản trị: {m}")
    m = scope(NGOAI, s=[S["BP1"]], expect=400)
    check("chưa được phép" in m, f"người ngoài đơn vị: {m}")
    other_wh = int(sql("select id from warehouses where company_id <> %d order by id limit 1" % cid) or 0)
    if other_wh:
        m = scope(KHO, w=[other_wh], expect=400)
        check("không thuộc đơn vị" in m, f"kho đơn vị khác: {m}")
    scope(KHO, w=[W["K1"]])
    scope(BP, s=[S["BP"]])
    scope(DUYET, s=[S["BP2"]])
    scope(DA, j=[J["DA1"]])
    rows = {r["username"]: r for r in call("GET", "/data-scope/users")}
    check(rows["kho211"]["restricted"] and [x["code"] for x in rows["kho211"]["warehouses"]] == ["K1"], "danh sách: KHO211 giới hạn kho K1")
    check(rows["admin"]["is_admin"] and not rows["admin"]["restricted"], "quản trị không giới hạn")
    au = sql(f"select detail from audit_log where action = 'data-scope' and entity_id = '{KHO}'")
    check("kho K1" in au and "không giới hạn" in au, f"nhật ký đổi phạm vi: {au}")

    # ---------------- KHO211: chỉ kho K1 ----------------
    hk = hdr("KHO211")
    me = call("GET", "/data-scope/me", h=hk)
    check(me["restricted"] and [x["code"] for x in me["warehouses"]] == ["K1"] and me["stat_codes"] is None, "phạm vi của tôi: kho K1")
    check(DENIED in call("GET", "/todo", h=hk, expect=403), "việc cần làm (toàn đơn vị) bị chặn")
    check(DENIED in call("GET", "/reports/trial-balance?from=2026-01-01&to=2026-03-31", h=hk, expect=403), "bảng cân đối phát sinh bị chặn")
    check(ids(call("GET", "/warehouses", h=hk)) == [W["K1"]], "danh mục kho chỉ K1")
    check(len(call("GET", "/stat-codes", h=hk)) == 3, "mã thống kê không giới hạn (chiều không gán)")
    mh_list = call("GET", "/trade-vouchers", h=hk)
    check(ids(mh_list) == [mh1], f"danh sách chứng từ hàng hoá chỉ phiếu kho K1: {ids(mh_list)}")
    call("GET", f"/trade-vouchers/{mh1}", h=hk)
    check("ngoài phạm vi" in call("GET", f"/trade-vouchers/{mh2}", h=hk, expect=403), "xem phiếu kho K2 bị chặn")
    pcs = call("GET", "/vouchers?type=PC", h=hk)
    check(pcs == [], "chỉ giới hạn kho → không thấy phiếu chi")
    m = trade("NK", [{"warehouse_id": W["K2"]}], h=hk, expect=403, post=False, header_account="3388")
    check("kho ngoài phạm vi" in m, f"nhập kho K2 bị chặn: {m}")
    m = trade("CK", [{"warehouse_id": W["K1"], "to_warehouse_id": W["K2"], "vat_rate": None, "unit_price": None, "quantity": 1}], h=hk, expect=403, post=False)
    check("kho ngoài phạm vi" in m, f"chuyển K1 → K2 bị chặn: {m}")
    nk = trade("NK", [{"warehouse_id": W["K1"]}], h=hk, post=False, header_account="3388")
    check(nk in ids(call("GET", "/trade-vouchers", h=hk)), "phiếu nhập kho K1 của mình thấy trong danh sách")
    m = pc([{"stat_code_id": S["BP1"]}], h=hk, expect=403)
    check("không mang chiều nào" in m, f"chỉ giới hạn kho → không lập phiếu chi: {m}")
    check("chỉ có kho" in request(stat=S["BP1"], h=hk, expect=403), "chỉ giới hạn kho → không lập đề nghị")
    ss = call("GET", "/inventory/stock-summary?from=2026-03-01&to=2026-03-31", h=hk)
    row = next(r for r in ss if r["item_id"] == st["item"])
    check(float(row["in_qty"]) == 10, f"tổng hợp nhập xuất tồn chỉ kho K1 (nhập 10, NK nháp chưa tính): {row['in_qty']}")
    check("ngoài phạm vi" in call("GET", f"/inventory/stock-summary?warehouseId={W['K2']}", h=hk, expect=403), "chọn kho K2 trên báo cáo kho bị chặn")
    led = call("GET", f"/inventory/item-ledger?itemId={st['item']}&from=2026-03-01&to=2026-03-31", h=hk)
    check(len(led["rows"]) == 1 and led["rows"][0]["warehouse_code"] == "K1", f"thẻ kho chỉ kho K1: {[r["warehouse_code"] for r in led['rows']]}")
    check(DENIED in call("PUT", f"/warehouses/{W['K2']}", {"code": "K2", "name": "Sua", "is_active": True}, h=hk, expect=403), "sửa danh mục bị chặn")

    # ---------------- BP211: mã thống kê BP (gồm BP1) ----------------
    hb = hdr("BP211")
    check(sorted(x["code"] for x in call("GET", "/stat-codes", h=hb)) == ["BP", "BP1"], "mã thống kê chỉ BP và mã con BP1")
    check(ids(call("GET", "/vouchers?type=PC", h=hb)) == [pc_bp1], "danh sách phiếu chi: chỉ phiếu BP1 (không thấy BP2, dự án, không chiều, phiếu lẫn BP2)")
    check("ngoài phạm vi" in call("GET", f"/vouchers/{pc_mix}", h=hb, expect=403), "phiếu có dòng BP2 không xem được")
    m = pc([{"stat_code_id": S["BP1"]}, {}], h=hb, expect=403)
    check("Dòng 2: chọn mã thống kê" in m, f"dòng thiếu bộ phận bị chặn: {m}")
    m = pc([{"stat_code_id": S["BP2"]}], h=hb, expect=403)
    check("ngoài phạm vi" in m, f"dòng bộ phận BP2 bị chặn: {m}")
    own = pc([{"stat_code_id": S["BP1"]}], h=hb)
    call("POST", f"/vouchers/{own}/post", h=hb)
    check("ngoài phạm vi" in call("DELETE", f"/vouchers/{pc_bp2}", h=hb, expect=403), "xoá phiếu BP2 bị chặn")
    check("ngoài phạm vi" in call("POST", f"/vouchers/{pc_bp2}/unpost", h=hb, expect=403), "bỏ ghi sổ phiếu BP2 bị chặn")
    so = order([S["BP1"]], h=hb)
    m = order([S["BP1"], None], h=hb, expect=403)
    check("Dòng 2: chọn mã thống kê" in m, f"đơn hàng dòng thiếu bộ phận: {m}")
    so_admin = order([S["BP2"]])
    check(ids(call("GET", "/orders?kind=SO", h=hb)) == [so], "danh sách đơn hàng chỉ đơn bộ phận BP")
    check("ngoài phạm vi" in call("GET", f"/orders/{so_admin}", h=hb, expect=403), "xem đơn BP2 bị chặn")
    check("ngoài phạm vi" in call("PUT", f"/orders/{so_admin}/status", {"status": "cancelled"}, h=hb, expect=403), "đổi trạng thái đơn BP2 bị chặn")
    check("Chọn mã thống kê" in request(h=hb, expect=403), "đề nghị thiếu bộ phận bị chặn")
    rq = request(stat=S["BP1"], h=hb)
    rq_admin = request(stat=S["BP2"])
    check(ids(call("GET", "/cash-requests", h=hb)) == [rq], "danh sách đề nghị chỉ đề nghị BP1")
    call("POST", f"/cash-requests/{rq}/submit", h=hb)
    check("ngoài phạm vi" in call("POST", f"/cash-requests/{rq_admin}/submit", h=hb, expect=403), "gửi duyệt đề nghị BP2 bị chặn")

    # ---------------- DUYET211: duyệt trong phạm vi ----------------
    hd = hdr("DUYET211")
    check("ngoài phạm vi" in call("POST", f"/cash-requests/{rq}/approve", {"note": None}, h=hd, expect=403), "người duyệt bộ phận BP2 không duyệt đề nghị BP1")
    scope(DUYET, s=[S["BP"]])
    call("POST", f"/cash-requests/{rq}/approve", {"note": "Dong y"}, h=hd)
    mk = call("POST", f"/cash-requests/{rq}/voucher", {"cash_account": "1111", "bank_account_id": None, "date": "2026-03-16"}, h=hb)
    check(sql(f"select string_agg(coalesce(stat_code_id::text, '-'), ',') from voucher_lines where voucher_id = {mk['voucher_id']}") == str(S["BP1"]),
          "phiếu chi lập từ đề nghị mang bộ phận BP1")
    check(mk["voucher_id"] in ids(call("GET", "/vouchers?type=PC", h=hb)), "người lập thấy phiếu chi vừa lập")

    # ---------------- DA211: dự án DA1 ----------------
    ha = hdr("DA211")
    check(ids(call("GET", "/jobs", h=ha)) == [J["DA1"]], "danh mục vụ việc chỉ DA1")
    check(ids(call("GET", "/vouchers?type=PC", h=ha)) == [pc_da1], "phiếu chi chỉ dự án DA1")
    m = pc([{"job_id": J["DA2"]}], h=ha, expect=403)
    check("ngoài phạm vi" in m, f"dự án DA2 bị chặn: {m}")
    pc([{"job_id": J["DA1"]}], h=ha)
    m = order([None], h=ha, expect=403)
    check("không lập được đơn hàng" in m, f"chỉ giới hạn dự án → không lập đơn hàng: {m}")

    # ---------------- Bỏ giới hạn ----------------
    scope(KHO)
    hk = hdr("KHO211")
    check(not call("GET", "/data-scope/me", h=hk)["restricted"], "bỏ giới hạn → không giới hạn")
    check(len(call("GET", "/vouchers?type=PC", h=hk)) >= 6, "bỏ giới hạn → thấy mọi phiếu chi")
    call("GET", "/todo", h=hk)
    scope(KHO, w=[W["K1"]])

    # ---------------- Xung đột quyền ----------------
    rules = call("GET", "/sod/rules")
    check(len(rules) == 13 and all(r["is_default"] for r in rules), f"nạp {len(rules)} quy tắc mặc định")
    rep = report()
    mine = [r for r in rep if r["username"] == "bp211"]
    check([r["rule_code"] for r in mine] == ["SOD-01"] and mine[0]["status"] == "open", "BP211 vi phạm SOD-01, chưa xử lý")
    check(len([r for r in rep if r["username"] == "admin"]) == 13, "quản trị vi phạm mọi quy tắc đang bật")
    check(not [r for r in rep if r["username"] in ("kho211", "duyet211", "da211", "ngoai211")], "người khác không vi phạm / ngoài đơn vị không tính")
    r01 = mine[0]["rule_id"]
    m = call("POST", "/sod/acceptances", {"rule_id": r01, "user_id": BP, "reason": "Ngan", "mitigation": "Ke toan truong soat xet hang tuan",
                                          "expires_on": None}, expect=400)
    check("tối thiểu 10" in m, f"lý do quá ngắn: {m}")
    m = call("POST", "/sod/acceptances", {"rule_id": r01, "user_id": ADMIN_ID, "reason": "Don vi nho chi co mot quan tri",
                                          "mitigation": "Giam doc soat xet nhat ky hang thang", "expires_on": None}, expect=400)
    check("chính mình" in m, f"không tự chấp nhận: {m}")
    m = call("POST", "/sod/acceptances", {"rule_id": r01, "user_id": DUYET, "reason": "Khong vi pham ma van chap nhan",
                                          "mitigation": "Khong can bien phap gi them", "expires_on": None}, expect=400)
    check("không vi phạm" in m, f"người không vi phạm: {m}")
    acc = call("POST", "/sod/acceptances", {"rule_id": r01, "user_id": BP, "reason": "Phong kinh doanh it nguoi, tam thoi kiem nhiem",
                                            "mitigation": "Ke toan truong soat xet chung tu ghi so hang tuan", "expires_on": "2026-12-31"})["id"]
    a = next(r for r in report() if r["username"] == "bp211")
    check(a["status"] == "accepted" and a["accepted_by_name"] and a["expires_on"].startswith("2026-12-31"), "đã chấp nhận rủi ro, ghi người chấp nhận + hạn")
    check(sql(f"select count(*) from audit_log where action = 'sod-accept' and entity_id = '{BP}'") == "1", "nhật ký chấp nhận rủi ro")
    sql(f"update sod_acceptances set expires_on = current_date - 1 where id = {acc}")
    check(next(r for r in report() if r["username"] == "bp211")["status"] == "expired", "quá hạn chấp nhận → cần xử lý lại")
    sql(f"update sod_acceptances set expires_on = date '2026-12-31' where id = {acc}")
    call("POST", f"/sod/acceptances/{acc}/revoke", {"note": "Da bo sung nhan su"})
    check(next(r for r in report() if r["username"] == "bp211")["status"] == "open", "thu hồi → chưa xử lý")
    call("POST", "/sod/acceptances", {"rule_id": r01, "user_id": BP, "reason": "Phong kinh doanh it nguoi, tam thoi kiem nhiem",
                                      "mitigation": "Ke toan truong soat xet chung tu ghi so hang tuan", "expires_on": None})
    # Quy tắc: thêm / trùng cặp / tắt / xoá / nạp lại.
    m = call("POST", "/sod/rules", {"code": "SOD-99", "name": "Trung cap", "perm_a": "voucher.post", "perm_b": "voucher.edit", "risk": None, "is_active": True}, expect=400)
    check("cặp quyền" in m, f"trùng cặp quyền (đảo thứ tự): {m}")
    m = call("POST", "/sod/rules", {"code": "SOD-99", "name": "Mot quyen", "perm_a": "voucher.post", "perm_b": "voucher.post", "risk": None, "is_active": True}, expect=400)
    check("khác nhau" in m, f"hai quyền trùng nhau: {m}")
    nr = call("POST", "/sod/rules", {"code": "sod-20", "name": "Duyet de nghi + xem bao cao", "perm_a": "cash.approve", "perm_b": "voucher.view",
                                     "risk": "Thu nghiem", "is_active": True})["id"]
    check([r["rule_code"] for r in report() if r["username"] == "duyet211"] == ["SOD-20"], "quy tắc tự thêm: DUYET211 vi phạm SOD-20")
    rr = next(r for r in call("GET", "/sod/rules") if r["code"] == "SOD-01")
    call("PUT", f"/sod/rules/{rr['id']}", {"code": "SOD-01", "name": rr["name"], "perm_a": rr["perm_a"], "perm_b": rr["perm_b"], "risk": rr["risk"], "is_active": False})
    check(not [r for r in report() if r["username"] == "bp211"], "tắt SOD-01 → BP211 không còn vi phạm")
    call("PUT", f"/sod/rules/{rr['id']}", {"code": "SOD-01", "name": rr["name"], "perm_a": rr["perm_a"], "perm_b": rr["perm_b"], "risk": rr["risk"], "is_active": True})
    call("DELETE", f"/sod/rules/{nr}")
    s05 = next(r for r in call("GET", "/sod/rules") if r["code"] == "SOD-05")
    call("DELETE", f"/sod/rules/{s05['id']}")
    check(call("POST", "/sod/rules/defaults", {})["added"] == 1, "nạp lại quy tắc mặc định: thêm lại SOD-05")
    check(len(call("GET", "/sod/rules")) == 13, "đủ 13 quy tắc")
    check(DENIED in call("GET", "/sod/report", h=hk, expect=403), "người bị giới hạn không mở báo cáo xung đột quyền")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from cash_requests where company_id = {cid}; delete from orders where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from company_settings where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid} or (entity = 'user' and entity_id = '{uid}'); delete from user_companies where user_id = {uid}; "
                  f"delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
