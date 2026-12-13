# Thử live (165): kiểm soát ngân sách khi phát sinh (cam kết chi).
#   Tuỳ chọn đơn vị (tắt / cảnh báo / chặn, kỳ tháng / luỹ kế / cả năm, ngưỡng cảnh báo sớm); dòng ngân sách theo TK × vụ việc × khoản mục phí × bộ phận
#   (mã con); cam kết: đề nghị mua → đơn mua (chuyển cam kết, không tính trùng) → hoá đơn mua ghi sổ (thành thực hiện); đề nghị chi gửi duyệt;
#   chặn khi vượt và làm tăng số đã dùng (người không có quyền / có quyền nhưng chưa ghi lý do / lý do quá ngắn / ghi lý do → nhật ký vượt);
#   nháp không tính, chuyển nháp → đang thực hiện bị kiểm; cảnh báo ghi nhật ký; từ chối duyệt giải phóng cam kết, gửi lại bị kiểm;
#   vụ việc / khoản mục phí theo dòng đề nghị mua / đơn mua, hoá đơn mua nhận theo dòng đơn, phiếu chi nhận theo đề nghị; phạm vi dữ liệu theo vụ việc dòng;
#   so sánh ngân sách – thực hiện có cam kết còn mở, còn được chi, chi tiết cam kết.
# Chạy: python -I tests/live/t212.py run | clean (run để lại dữ liệu cho ui/erp-212-shot.js).
import json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state212.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
VUOT = "Vượt ngân sách"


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


def user(code, perms, cid):
    r = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})
    st.setdefault("roles", []).append(r["id"]); save()
    u = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": None, "password": "Thu@123456", "role_id": r["id"],
                                "is_admin": False, "is_active": True, "company_ids": [cid]})
    st.setdefault("users", []).append(u["id"]); save()
    return u["id"]


def hdr(code):
    return {"X-Company-Id": str(st["cid"]), "Authorization": login(code.lower(), "Thu@123456")}


def settings(mode, period="month", warn=80):
    call("PUT", "/budget-control/settings", {"mode": mode, "period": period, "warn_percent": warn})


def line(item, qty, price, stat=None, job=None, exp=None, req_line=None):
    return {"item_id": item, "quantity": qty, "unit_price": price, "description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10,
            "stat_code_id": stat, "job_id": job, "expense_item_id": exp, "request_line_id": req_line}


def order(kind, lines, date="2026-03-12", status="open", h=None, expect=200, oid=None, reason=None, request_id=None):
    partner = st["nv"] if kind == "PR" else st["ncc"]
    b = {"kind": kind, "order_no": None, "order_date": date, "delivery_date": None, "partner_id": partner, "description": f"{kind} thu 212",
         "status": status, "currency": "VND", "exchange_rate": 1, "request_id": request_id, "lines": lines, "budget_override_reason": reason}
    r = call("PUT" if oid else "POST", f"/orders/{oid}" if oid else "/orders", b, expect=expect, h=h)
    return r["id"] if isinstance(r, dict) else r


def cr(amount, h=None, expect=200, stat=None, exp=None, reason=None):
    r = call("POST", "/cash-requests", {"id": None, "kind": "payment", "request_date": "2026-03-15", "due_date": None, "partner_id": None,
                                        "requester": "Thu 212", "account": "6428", "amount": amount, "reason": "Tiep khach bo phan ke toan",
                                        "stat_code_id": stat, "job_id": None, "expense_item_id": exp, "budget_override_reason": reason}, expect=expect, h=h)
    return r["id"] if isinstance(r, dict) else r


def check_doc(kind, oid):
    return call("POST", "/budget-control/check", {"kind": kind, "id": oid, "date": None})


def row_of(res, account):
    return next(r for r in res["rows"] if r["account"] == account)


def overrides():
    return int(sql(f"select count(*) from budget_overrides where company_id = {st['cid']}"))


if step == "run":
    cid = call("POST", "/companies", {"code": "T212", "name": "Don vi thu kiem soat ngan sach", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    S = {}
    S["BP"] = call("POST", "/stat-codes", {"code": "BP", "name": "Khoi van phong", "parent_id": None, "is_active": True})["id"]
    S["BP1"] = call("POST", "/stat-codes", {"code": "BP1", "name": "Phong hanh chinh", "parent_id": S["BP"], "is_active": True})["id"]
    S["BP2"] = call("POST", "/stat-codes", {"code": "BP2", "name": "Phong ke toan", "parent_id": None, "is_active": True})["id"]
    J = {"DA1": call("POST", "/jobs", {"code": "DA1", "name": "Du an nha xuong", "is_active": True})["id"],
         "DA2": call("POST", "/jobs", {"code": "DA2", "name": "Du an kho", "is_active": True})["id"]}
    E = {}
    E["CP"] = call("POST", "/expense-items", {"code": "CP", "name": "Chi phi quan ly", "parent_id": None, "is_active": True})["id"]
    E["CP1"] = call("POST", "/expense-items", {"code": "CP1", "name": "Van phong pham", "parent_id": E["CP"], "is_active": True})["id"]
    st["ncc"] = call("POST", "/partners", {"code": "NCC212", "name": "Nha cung cap 212", "is_supplier": True, "is_active": True})["id"]
    st["nv"] = call("POST", "/partners", {"code": "NV212", "name": "Nhan vien de nghi 212", "is_employee": True, "is_active": True})["id"]
    base = {"group_id": None, "inventory_account": None, "revenue_account": None, "cogs_account": None, "vat_rate": 10, "sale_price": 0, "purchase_price": 0,
            "min_stock": 0, "cost_method": "average", "barcode": None, "note": None, "is_active": True}
    DV = call("POST", "/items", {**base, "code": "DV212", "name": "Dich vu van phong 212", "unit": "Lan", "item_type": "service", "expense_account": "6427"})["id"]
    VT = call("POST", "/items", {**base, "code": "VT212", "name": "Vat tu du an 212", "unit": "Kg", "item_type": "material", "expense_account": None})["id"]
    st.update(S=S, J=J, E=E, DV=DV, VT=VT); save()

    # ---------------- Ngân sách 2026 + tuỳ chọn ----------------
    m = lambda v: [v] * 12
    bl = [{"account": "6427", "job_id": None, "label": "Dich vu mua ngoai khoi VP", "months": m(10_000_000), "expense_item_id": None, "stat_code_id": S["BP"]},
          {"account": "152", "job_id": J["DA1"], "label": "Vat tu du an DA1", "months": m(5_000_000), "expense_item_id": None, "stat_code_id": None},
          {"account": "642", "job_id": None, "label": "Chi phi quan ly CP", "months": m(20_000_000), "expense_item_id": E["CP"], "stat_code_id": None},
          {"account": "6428", "job_id": None, "label": "Tiep khach phong KT", "months": m(3_000_000), "expense_item_id": None, "stat_code_id": S["BP2"]}]
    msg = call("POST", "/budgets", {"year": 2026, "name": "KH 2026", "is_active": True, "note": None, "lines": bl + [dict(bl[0], label="trung")]}, expect=400)
    check("trùng" in msg and "bộ phận" in msg, f"dòng trùng TK + chiều (gồm bộ phận): {msg}")
    st["budget"] = call("POST", "/budgets", {"year": 2026, "name": "KH 2026", "is_active": True, "note": None, "lines": bl})["id"]
    det = call("GET", f"/budgets/{st['budget']}")
    check(det["lines"][0]["stat_code_id"] == S["BP"], "dòng ngân sách lưu bộ phận")
    s0 = call("GET", "/budget-control/settings")
    check(s0["mode"] == "off" and s0["period"] == "ytd" and s0["can_override"], f"mặc định tắt, luỹ kế: {s0}")
    off = call("POST", "/budget-control/check", {"kind": "PO", "id": None, "date": "2026-03-12", "lines": [{"item_id": DV, "quantity": 1, "net": 99_000_000}]})
    check(off["mode"] == "off" and off["rows"] == [], "tắt → không kiểm tra")
    for bad in ({"mode": "stop", "period": "month", "warn_percent": None}, {"mode": "block", "period": "week", "warn_percent": None},
                {"mode": "block", "period": "month", "warn_percent": 100}):
        call("PUT", "/budget-control/settings", bad, expect=400)
    MUA = user("MUA212", ["voucher.view", "voucher.edit", "cat.view"], cid)
    DUYET = user("DUYET212", ["voucher.view", "cat.view"], cid)
    DA = user("DA212", ["voucher.view", "voucher.edit", "cat.view"], cid)
    hm, hd = hdr("MUA212"), hdr("DUYET212")
    call("PUT", "/budget-control/settings", {"mode": "block", "period": "month", "warn_percent": 80}, expect=403, h=hm)
    settings("block", "month", 80)
    check("block/month/80" in sql(f"select detail from audit_log where company_id = {cid} and action = 'settings' and entity = 'budget_control'"),
          "nhật ký đổi tuỳ chọn")

    # ---------------- Thực hiện: phiếu chi 6.000.000 (6427, BP1, CP1) ----------------
    pcid = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": "2026-03-05", "posting_date": "2026-03-05", "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi dich vu VP",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": "1111", "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": "6427", "credit_account": "1111", "amount": 6_000_000, "description": "Chi", "partner_id": None,
                                                 "job_id": None, "vat_rate": None, "vat_base": None, "stat_code_id": S["BP1"], "expense_item_id": E["CP1"]}]})["id"]

    # ---------------- Đề nghị mua: 3.000.000 → đã dùng 9.000.000 / 10.000.000 (cảnh báo sớm 80%) ----------------
    pr1 = order("PR", [line(DV, 1, 3_000_000, S["BP1"], exp=E["CP1"])], date="2026-03-10", h=hm)
    c = check_doc("PR", pr1)
    r1 = row_of(c, "6427")
    check(r1["budget"] == 10_000_000 and r1["actual"] == 6_000_000 and r1["this_doc"] == 3_000_000 and r1["status"] == "near" and r1["available"] == 1_000_000,
          f"đề nghị mua: dòng 6427/BP gần hết ngân sách: {r1}")
    check(row_of(c, "642")["status"] == "ok" and "Sắp hết ngân sách" in " ".join(c["messages"]), "dòng 642/CP (khoản mục con) cũng khớp, có thông báo sắp hết")
    pr1_line = int(sql(f"select id from order_lines where order_id = {pr1}"))

    # ---------------- Đơn mua vượt: chặn / có quyền mà chưa ghi lý do / lý do ngắn / ghi lý do ----------------
    l_a = [line(DV, 1, 2_000_000, S["BP1"], exp=E["CP1"])]
    msg = order("PO", l_a, h=hm, expect=409)
    check(VUOT in msg and "vượt 1.000.000" in msg and "Cần người có quyền" in msg, f"không có quyền vượt → chặn: {msg}")
    check(sql(f"select count(*) from orders where company_id = {cid} and kind = 'PO'") == "0", "bị chặn thì không lưu (rollback)")
    msg = order("PO", l_a, expect=409)
    check("Ghi lý do vượt ngân sách" in msg, f"có quyền, chưa ghi lý do → hỏi lý do: {msg}")
    msg = order("PO", l_a, expect=400, reason="gap")
    check("tối thiểu 10" in msg, f"lý do quá ngắn: {msg}")
    po_a = order("PO", l_a, reason="Thay may photo hong, giam doc dong y bang email")
    check(overrides() == 1, "nhật ký vượt ngân sách: 1 dòng")
    ov = call("GET", "/budget-control/overrides")[0]
    check(ov["doc_kind"] == "PO" and "Thay may photo" in ov["reason"] and "6427" in ov["details"] and ov["username"] == "admin", f"nhật ký vượt: {ov}")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'budget-override'") == "1", "nhật ký hệ thống budget-override")

    # ---------------- Đơn mua theo đề nghị: cam kết chuyển từ đề nghị sang đơn → không tăng → lưu được ----------------
    po_b = order("PO", [line(DV, 1, 3_000_000, S["BP1"], req_line=pr1_line)], h=hm, request_id=pr1)
    check(sql(f"select coalesce(expense_item_id, 0) from order_lines where order_id = {po_b}") == str(E["CP1"]), "dòng đơn mua nhận khoản mục phí của dòng đề nghị")
    r1 = row_of(check_doc("PO", po_b), "6427")
    check(r1["this_doc"] == 3_000_000 and r1["committed"] == 2_000_000 and r1["after"] == 11_000_000 and r1["status"] == "over" and not r1["blocks"],
          f"đề nghị đã đặt mua hết → không tính trùng: {r1}")
    msg = order("PO", [line(DV, 1, 3_500_000, S["BP1"], req_line=pr1_line)], h=hm, oid=po_b, request_id=pr1, expect=409)
    check(VUOT in msg, f"sửa tăng giá đơn mua đang vượt → chặn: {msg}")
    order("PO", [line(DV, 1, 2_900_000, S["BP1"], req_line=pr1_line)], h=hm, oid=po_b, request_id=pr1)   # sửa giảm: vẫn vượt nhưng không tăng
    order("PO", [line(DV, 1, 3_000_000, S["BP1"], req_line=pr1_line)], oid=po_b, request_id=pr1, reason="Gia moi theo bao gia cap nhat thang 3")
    check(overrides() == 2, "sửa tăng có lý do → nhật ký vượt thứ 2")

    # ---------------- Nháp không tính; chuyển nháp → đang thực hiện bị kiểm ----------------
    po_c = order("PO", [line(DV, 1, 500_000, S["BP1"])], status="draft", h=hm)
    msg = call("PUT", f"/orders/{po_c}/status", {"status": "open"}, expect=409, h=hm)
    check(VUOT in msg, f"nháp → đang thực hiện vượt → chặn: {msg}")
    check(sql(f"select status from orders where id = {po_c}") == "draft", "trạng thái giữ nháp")
    call("PUT", f"/orders/{po_c}/status", {"status": "open", "budget_override_reason": "Khan cap, bo sung ngan sach quy 2"})
    check(overrides() == 3, "chuyển trạng thái có lý do → nhật ký vượt thứ 3")

    # ---------------- Hoá đơn mua theo đơn A ghi sổ: cam kết thành thực hiện; khoản mục phí theo dòng đơn ----------------
    ola = int(sql(f"select id from order_lines where order_id = {po_a}"))
    mh = call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_no": None, "voucher_date": "2026-03-20", "posting_date": "2026-03-20",
                                          "partner_id": st["ncc"], "partner_name": None, "partner_address": None, "contact_person": None,
                                          "description": "Mua dich vu theo don", "header_account": "331", "invoice_series": None, "invoice_no": None,
                                          "invoice_date": None, "due_date": None, "order_id": po_a, "attachments_count": 0, "post": True, "currency": "VND",
                                          "exchange_rate": 1,
                                          "lines": [{"item_id": DV, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                                                     "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": 1,
                                                     "unit_price": 2_000_000, "order_line_id": ola, "stat_code_id": S["BP1"]}]})["id"]
    check(sql(f"select coalesce(expense_item_id, 0) from trade_lines where voucher_id = {mh}") == str(E["CP1"]), "dòng hoá đơn nhận khoản mục phí của dòng đơn mua")
    check(sql(f"select coalesce(expense_item_id, 0) || '/' || coalesce(stat_code_id, 0) from ledger_entries where voucher_id = {mh} and account = '6427'")
          == f"{E['CP1']}/{S['BP1']}", "sổ cái 6427 mang khoản mục phí + bộ phận")
    r1 = row_of(check_doc("PO", po_b), "6427")
    check(r1["actual"] == 8_000_000 and r1["committed"] == 500_000 and r1["after"] == 11_500_000, f"đơn A đã lập hoá đơn → thành thực hiện: {r1}")

    # ---------------- So sánh ngân sách – thực hiện + chi tiết cam kết ----------------
    cmp_ = call("GET", f"/budgets/{st['budget']}/compare?fromMonth=3&toMonth=3")["rows"]
    c1 = next(r for r in cmp_ if r["account"] == "6427")
    check(c1["stat_code"] == "BP" and c1["actual"] == 8_000_000 and c1["committed"] == 3_500_000 and c1["available"] == -1_500_000,
          f"so sánh: 6427/BP thực hiện 8tr, cam kết 3,5tr, còn -1,5tr: {c1}")
    c3 = next(r for r in cmp_ if r["account"] == "642")
    check(c3["actual"] == 8_000_000 and c3["committed"] == 3_000_000 and c3["available"] == 9_000_000, f"so sánh: 642/CP: {c3}")
    lst = call("GET", f"/budget-control/commitments?budgetLineId={c1['id']}&fromMonth=3&toMonth=3")
    check(sorted((x["doc_kind"], x["amount"]) for x in lst) == [("PO", 500_000), ("PO", 3_000_000)], f"chi tiết cam kết 6427/BP: {lst}")
    check(call("GET", f"/budget-control/commitments?budgetLineId={c1['id']}&fromMonth=4&toMonth=4") == [], "tháng 4 không có cam kết")

    # ---------------- Cảnh báo: vẫn lưu, ghi nhật ký ----------------
    settings("warn", "month", 80)
    po_d = order("PO", [line(DV, 1, 100_000, S["BP1"])], h=hm)
    check(VUOT in sql(f"select detail from audit_log where action = 'budget-warning' and entity_id = '{po_d}'"), "chế độ cảnh báo: lưu được, nhật ký budget-warning")
    check(overrides() == 3, "cảnh báo không ghi nhật ký vượt")

    # ---------------- Kỳ kiểm tra: luỹ kế / cả năm ----------------
    probe = {"kind": "PO", "id": None, "date": "2026-03-25", "lines": [{"item_id": DV, "quantity": 1, "net": 1_000_000, "stat_code_id": S["BP1"]}]}
    settings("block", "ytd", 80)
    r1 = row_of(call("POST", "/budget-control/check", probe), "6427")
    check(r1["from_month"] == 1 and r1["to_month"] == 3 and r1["budget"] == 30_000_000 and r1["after"] == 12_600_000 and r1["status"] == "ok",
          f"luỹ kế T1–T3: {r1}")
    settings("block", "year", None)
    r1 = row_of(call("POST", "/budget-control/check", probe), "6427")
    check(r1["budget"] == 120_000_000 and r1["status"] == "ok", f"cả năm: {r1}")
    settings("block", "month", 80)
    res = call("POST", "/budget-control/check", {**probe, "lines": [{**probe["lines"][0], "stat_code_id": S["BP2"]}]})
    check(not any(r["account"] == "6427" for r in res["rows"]), "bộ phận BP2 không thuộc dòng 6427/BP")

    # ---------------- Đề nghị chi (6428, BP2, 3.000.000 / tháng) — gửi duyệt theo quy trình ----------------
    call("POST", "/approval-rules", {"name": "De nghi chi 212", "doc_kind": "cash_request", "doc_types": ["payment"], "min_amount": 0, "is_active": True,
                                     "note": None, "steps": [{"name": "Truong phong", "user_id": DUYET}]})
    cr1 = cr(2_500_000, h=hm, stat=S["BP2"], exp=E["CP1"])
    check(sql(f"select status from cash_requests where id = {cr1}") == "draft", "đề nghị nháp")
    call("POST", f"/cash-requests/{cr1}/submit", {}, h=hm)
    rc = row_of(check_doc("CR", cr1), "6428")
    check(rc["this_doc"] == 2_500_000 and rc["status"] == "near", f"đề nghị chi gửi duyệt → cam kết: {rc}")
    cr2 = cr(1_000_000, h=hm, stat=S["BP2"])
    msg = call("POST", f"/cash-requests/{cr2}/submit", {}, h=hm, expect=409)
    check(VUOT in msg and "Đề nghị chi" in msg, f"gửi duyệt đề nghị chi vượt → chặn: {msg}")
    check(sql(f"select status from cash_requests where id = {cr2}") == "draft" and
          sql(f"select count(*) from approval_requests where cash_request_id = {cr2}") == "0", "bị chặn → vẫn nháp, không có lần duyệt")
    call("POST", f"/cash-requests/{cr2}/submit", {"budget_override_reason": "Tiep doan kiem toan nha nuoc"})
    check(overrides() == 4 and sql(f"select status from cash_requests where id = {cr2}") == "submitted", "có lý do → gửi duyệt, nhật ký vượt thứ 4")
    call("POST", f"/cash-requests/{cr2}/reject", {"note": "Khong du ngan sach"}, h=hd)
    rc = row_of(check_doc("CR", cr1), "6428")
    check(rc["committed"] == 0 and rc["after"] == 2_500_000, f"từ chối → giải phóng cam kết: {rc}")
    msg = call("POST", f"/cash-requests/{cr2}/submit", {}, h=hm, expect=409)
    check(VUOT in msg, f"gửi lại đề nghị bị từ chối → kiểm lại: {msg}")
    req = call("GET", f"/approvals/doc?cashRequestId={cr1}")["request"]
    call("POST", f"/approvals/{req['id']}/approve", {"note": None}, h=hd)
    v = call("POST", f"/cash-requests/{cr1}/voucher", {"cash_account": "1111", "bank_account_id": None, "date": "2026-03-16"})
    check(sql(f"select coalesce(expense_item_id, 0) || '/' || coalesce(stat_code_id, 0) from voucher_lines where voucher_id = {v['voucher_id']}")
          == f"{E['CP1']}/{S['BP2']}", "phiếu chi lập từ đề nghị mang khoản mục phí + bộ phận")
    rc = row_of(call("POST", "/budget-control/check", {"kind": "CR", "id": None, "date": "2026-03-28", "account": "6428", "amount": 100_000,
                                                        "stat_code_id": S["BP2"]}), "6428")
    check(rc["actual"] == 2_500_000 and rc["committed"] == 0, f"phiếu chi ghi sổ → thành thực hiện: {rc}")

    # ---------------- Đề nghị mua theo dự án (152 / DA1, 5.000.000): từ chối duyệt giải phóng, gửi lại bị kiểm ----------------
    call("POST", "/approval-rules", {"name": "De nghi mua 212", "doc_kind": "order", "doc_types": ["PR"], "min_amount": 0, "is_active": True,
                                               "note": None, "steps": [{"name": "Truong phong", "user_id": DUYET}]})
    pr3 = order("PR", [line(VT, 10, 400_000, job=J["DA1"])], h=hm)
    r2 = row_of(check_doc("PR", pr3), "152")
    check(r2["this_doc"] == 4_000_000 and r2["status"] == "near", f"vật tư dự án: TK kho 152 theo loại mặt hàng: {r2}")
    call("POST", "/approvals/submit", {"voucher_id": None, "cash_request_id": None, "order_id": pr3, "note": None}, h=hm)
    req = call("GET", f"/approvals/doc?orderId={pr3}")["request"]
    call("POST", f"/approvals/{req['id']}/reject", {"note": "Chua can"}, h=hd)
    pr4 = order("PR", [line(VT, 10, 300_000, job=J["DA1"])], h=hm)
    r2 = row_of(check_doc("PR", pr4), "152")
    check(r2["committed"] == 0 and r2["this_doc"] == 3_000_000, f"đề nghị bị từ chối không còn cam kết: {r2}")
    msg = call("POST", "/approvals/submit", {"voucher_id": None, "cash_request_id": None, "order_id": pr3, "note": None}, h=hm, expect=409)
    check(VUOT in msg and "Đề nghị mua hàng" in msg, f"gửi duyệt lại đề nghị bị từ chối → cam kết quay lại, vượt → chặn: {msg}")
    check(call("GET", f"/approvals/doc?orderId={pr3}")["request"]["status"] == "rejected", "bị chặn → không tạo lần duyệt mới")

    # ---------------- Phạm vi dữ liệu theo vụ việc của dòng (đơn mua) ----------------
    call("PUT", f"/data-scope/users/{DA}", {"warehouse_ids": [], "stat_code_ids": [], "job_ids": [J["DA1"]]})
    hda = hdr("DA212")
    po_da = order("PO", [line(VT, 1, 100_000, job=J["DA1"])], h=hda)
    msg = order("PO", [line(VT, 1, 100_000, job=J["DA1"]), line(VT, 1, 100_000)], h=hda, expect=403)
    check("Dòng 2: chọn vụ việc" in msg, f"dòng thiếu vụ việc → chặn: {msg}")
    msg = order("PO", [line(VT, 1, 100_000, job=J["DA2"])], h=hda, expect=403)
    check("ngoài phạm vi" in msg, f"vụ việc dòng ngoài phạm vi: {msg}")
    check([o["id"] for o in call("GET", "/orders?kind=PO", h=hda)] == [po_da], "người giới hạn dự án chỉ thấy đơn mua của dự án mình")
    msg = order("PO", [line(VT, 1, 100_000, job=J["DA1"], exp=999999)], expect=400)
    check("khoản mục phí" in msg, f"khoản mục phí không thuộc đơn vị: {msg}")

    st.update(pr1=pr1, po_a=po_a, po_b=po_b, po_c=po_c, cr1=cr1, cr2=cr2, MUA=MUA); save()
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from budget_overrides where company_id = {cid}; delete from budgets where company_id = {cid}; "
                  f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; "
                  f"delete from cash_requests where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from company_settings where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid} or (entity = 'user' and entity_id = '{uid}'); delete from user_companies where user_id = {uid}; "
                  f"delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
