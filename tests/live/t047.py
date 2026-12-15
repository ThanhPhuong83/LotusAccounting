import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state047.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def imp(kind, content, apply, replace=False):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content))



def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def pk(date, debit, credit, amount, desc, partner=None):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]}


def adj(year, quarter, kind, amount, desc="x", expect=200):
    return call("POST", "/tax/cit-adjustments", {"year": year, "quarter": quarter, "kind": kind, "description": desc, "amount": amount, "account": None, "source": None}, expect=expect)


def raw_post(path, body):
    req = urllib.request.Request(B + path, method="POST", headers={**H, "Content-Type": "application/json"}, data=json.dumps(body).encode())
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def vals(a):
    return {l["code"]: l["value"] for l in a["lines"]}




def raw_get_full(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def ln(item, price, vat):
    return {"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": 1, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def tv(t, date, partner, lines):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Ban hang", "header_account": "131",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": None}


def pkvat(date, amount, base, desc, partner):
    v = pk(date, "131", "33311", amount, desc, partner)
    v["lines"][0]["vat_rate"] = 8
    v["lines"][0]["vat_base"] = base
    return v



def loan(code, amount, rate, start, term, method, accrue=True, end=None, expect=200, **kw):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": kw.get("lender"), "account": "3411", "currency": "VND", "amount": amount,
         "interest_rate": rate, "start_date": start, "end_date": end, "opening_balance": 0, "repayment_method": method, "term_months": term,
         "payment_day": kw.get("day"), "accrue_interest": accrue, "note": None, "is_active": True}
    return call("POST", "/loans", b, expect=expect)


def pkl(date, debit, credit, amount, desc, loan_id):
    v = pk(date, debit, credit, amount, desc)
    v["lines"][0]["loan_id"] = loan_id
    return v


def lines_of(vid):
    return sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint||' L'||coalesce(loan_id::text,'-'), ', ' order by line_no) from voucher_lines where voucher_id = {vid}")




def so(partner, price, oid=None, override=False, expect=200):
    b = {"kind": "SO", "order_no": None, "order_date": "2026-03-01", "delivery_date": None, "partner_id": partner, "description": None, "status": "open",
         "lines": [{"item_id": IT, "description": None, "quantity": 1, "unit_price": price, "discount_rate": None, "discount_amount": None, "vat_rate": 10}],
         "currency": "VND", "exchange_rate": 1, "valid_until": None, "salesperson_id": None, "source_order_id": None, "credit_override": override}
    return call("PUT" if oid else "POST", f"/orders/{oid}" if oid else "/orders", b, expect=expect)


def hd_(partner, price, order=None, order_line=None, override=False, expect=200):
    v = tv("HD", "2026-03-05", partner, [ln(IT, price, 10)])
    v["order_id"] = order
    v["lines"][0]["order_line_id"] = order_line
    v["credit_override"] = override
    return call("POST", "/trade-vouchers", v, expect=expect)


def settings(include_orders=True):
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0, "include_orders": include_orders})


def check_(partner, amount, **kw):
    q = "&".join([f"partnerId={partner}", f"amount={amount}"] + [f"{k}={v}" for k, v in kw.items()])
    return call("GET", "/credit/check?" + q)


if step == "run":
    cid = call("POST", "/companies", {"code": "T047", "name": "Don vi thu han muc no", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế", "Hạn mức nợ"],
                         [["KH01", "Dai ly A", "x", "", "", ""], ["KH02", "Dai ly B", "x", "", "", 50_000_000], ["KH03", "Khach le", "x", "", "", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV", "Dich vu", "Lần", "Dịch vụ", 10]]), True)
    IT = int(sql(f"select id from items where company_id = {cid}"))

    call("POST", "/partner-groups", {"code": "G0", "name": "Sai", "credit_limit": -1}, expect=400)
    g = call("POST", "/partner-groups", {"code": "DL", "name": "Dai ly", "credit_limit": 100_000_000})["id"]
    check(call("GET", "/partner-groups")[0]["credit_limit"] == 100e6, "nhóm khách lưu hạn mức nợ mỗi khách")
    for code in ("KH01", "KH02"):
        row = next(p for p in call("GET", "/partners") if p["code"] == code)
        row["group_id"] = g
        call("PUT", f"/partners/{row['id']}", row)
    settings()
    check(call("GET", "/credit/settings")["include_orders"] is True, "tuỳ chọn tính đơn bán đang mở: bật")

    so1 = so(pid["KH01"], 60_000_000)["id"]
    c = check_(pid["KH01"], 44_000_000)
    check((c["limit"], c["limit_group"], c["open_orders"], c["after"], c["over_limit"], c["blocked"]) == (100e6, "Dai ly", 66e6, 110e6, True, True),
          "xem trước đơn mới 44 tr: hạn mức nhóm 100 tr, đơn mở 66 tr → 110 tr vượt, chặn")
    so(pid["KH01"], 40_000_000, expect=409)
    so2 = so(pid["KH01"], 30_000_000)["id"]
    so(pid["KH01"], 65_000_000, oid=so1, expect=409)
    check("đơn bán đang mở 33.000.000" in str(call("GET", f"/credit/check?partnerId={pid['KH01']}&amount=71500000&orderId={so1}")["messages"]),
          "sửa đơn 1 lên 71,5 tr: dư 0 + đơn khác 33 + 71,5 > 100 → chặn (đơn đang sửa không tính trùng)")
    so(pid["KH01"], 50_000_000, oid=so1)
    ol = int(sql(f"select id from order_lines where order_id = {so1}"))
    hd_(pid["KH01"], 50_000_000, order=so1, order_line=ol)
    c = check_(pid["KH01"], 1)
    check((c["balance"], c["open_orders"]) == (55e6, 33e6), "lập HĐ từ đơn 1 (55 tr): dư nợ 55, đơn mở chỉ còn đơn 2 33 tr — không tính trùng")
    c = check_(pid["KH01"], 33_000_000, sourceOrderId=so2)
    check((c["open_orders"], c["after"], c["over_limit"]) == (0, 88e6, False), "xem trước HĐ lập từ đơn 2: phần đơn đó không cộng lần nữa")
    hd_(pid["KH01"], 15_000_000, expect=409)
    settings(include_orders=False)
    c = check_(pid["KH01"], 16_500_000)
    check((c["open_orders"], c["after"], c["blocked"]) == (0, 71.5e6, False), "tắt tính đơn mở: chỉ dư nợ 55 + 16,5")
    hd_(pid["KH01"], 15_000_000)
    settings()
    hd_(pid["KH02"], 50_000_000, expect=409)
    c = check_(pid["KH02"], 55_000_000)
    check((c["limit"], c["limit_group"]) == (50e6, None), "KH02 có hạn mức riêng 50 tr → không lấy theo nhóm")
    hd_(pid["KH03"], 500_000_000)
    hd_(pid["KH02"], 50_000_000, override=True)
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'credit-override'") == "1", "duyệt vượt ghi nhật ký")

    ov = {r["partner_code"]: r for r in call("GET", "/credit/overview")["rows"]}
    k1 = ov["KH01"]
    check((k1["credit_limit"], k1["limit_group"], k1["balance"], k1["open_orders"], k1["exposure"], k1["available"], k1["status"])
          == (100e6, "Dai ly", 71.5e6, 33e6, 104.5e6, -4.5e6, "over"), "tổng hợp KH01: dư 71,5 + đơn mở 33 = 104,5 > 100 → vượt")
    check((ov["KH02"]["limit_group"], ov["KH02"]["status"]) == (None, "over") and ov["KH03"]["credit_limit"] is None, "KH02 hạn mức riêng; KH03 không hạn mức")

    # Hoá đơn nháp lập theo đơn (người dùng 15/12): chưa vào 131 nên phần đó vẫn là đơn chưa lập hoá đơn; xem trước / ghi sổ chính nó không cộng hai lần.
    k4 = call("POST", "/partners", dict(next(p for p in call("GET", "/partners") if p["code"] == "KH03"), id=None, code="KH04", name="Dai ly C",
                                        group_id=None, credit_limit=100_000_000))["id"]
    so3 = so(k4, 40_000_000)["id"]
    ol3 = int(sql(f"select id from order_lines where order_id = {so3}"))
    v = tv("HD", "2026-03-05", k4, [ln(IT, 40_000_000, 10)])
    v.update({"order_id": so3, "post": False}); v["lines"][0]["order_line_id"] = ol3
    d1 = call("POST", "/trade-vouchers", v)["id"]
    ov = {r["partner_code"]: r for r in call("GET", "/credit/overview")["rows"]}
    check((ov["KH04"]["balance"], ov["KH04"]["open_orders"]) == (0, 44e6), f"HĐ nháp theo đơn: dư nợ 0, đơn chưa lập HĐ vẫn 44 tr ({ov['KH04']['open_orders']})")
    c = check_(k4, 44_000_000, voucherId=d1)
    check((c["open_orders"], c["after"]) == (0, 44e6), f"xem trước chính HĐ nháp đó: không cộng phần đơn lần nữa ({c['open_orders']}, {c['after']})")
    call("POST", f"/trade-vouchers/{d1}/post", {})
    ov = {r["partner_code"]: r for r in call("GET", "/credit/overview")["rows"]}
    check((ov["KH04"]["balance"], ov["KH04"]["open_orders"]) == (44e6, 0), "ghi sổ HĐ nháp: dư nợ 44, hết đơn mở")

    # Tự ghi sổ sau duyệt cũng kiểm hạn mức nợ (người dùng 15/12): vượt → duyệt xong nhưng để nháp, báo lý do.
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": None, "name": "Ban hang", "doc_kind": "voucher", "doc_types": ["HD"], "min_amount": 0, "is_active": True,
                                     "note": None, "auto_post": True, "auto_submit": False, "skip_submitter": True, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})
    def draft_hd(price):
        x = tv("HD", "2026-03-06", k4, [ln(IT, price, 10)]); x["post"] = False
        return call("POST", "/trade-vouchers", x)["id"]
    d2 = draft_hd(60_000_000)
    r = call("POST", "/approvals/submit", {"voucher_id": d2, "note": None})
    check(r["approved"] and not r["posted"] and "hạn mức" in (r["post_error"] or "") and sql(f"select status from vouchers where id = {d2}") == "draft",
          f"tự ghi sổ sau duyệt: 44 + 66 > 100 → duyệt xong, để nháp, báo vượt hạn mức ({r})")
    d3 = draft_hd(40_000_000)
    r = call("POST", "/approvals/submit", {"voucher_id": d3, "note": None})
    check(r["approved"] and r["posted"] and sql(f"select status from vouchers where id = {d3}") == "posted", f"tự ghi sổ sau duyệt: 44 + 44 ≤ 100 → ghi sổ ({r})")

    # Đổi trạng thái đơn bán từ danh sách (nháp → đang thực hiện) cũng kiểm hạn mức: dư 88 + đơn 22 > 100.
    b = {"kind": "SO", "order_no": None, "order_date": "2026-03-07", "delivery_date": None, "partner_id": k4, "description": None, "status": "draft",
         "lines": [{"item_id": IT, "description": None, "quantity": 1, "unit_price": 20_000_000, "discount_rate": None, "discount_amount": None, "vat_rate": 10}],
         "currency": "VND", "exchange_rate": 1, "valid_until": None, "salesperson_id": None, "source_order_id": None}
    so4 = call("POST", "/orders", b)["id"]
    n0 = int(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'credit-override'"))
    call("PUT", f"/orders/{so4}/status", {"status": "open"}, expect=409)
    check(sql(f"select status from orders where id = {so4}") == "draft", "đổi trạng thái đơn vượt hạn mức → chặn, đơn vẫn nháp")
    call("PUT", f"/orders/{so4}/status", {"status": "open", "credit_override": True})
    check(sql(f"select status from orders where id = {so4}") == "open"
          and int(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'credit-override'")) == n0 + 1, "duyệt vượt khi đổi trạng thái: mở đơn, ghi nhật ký")
    call("PUT", f"/orders/{so4}/status", {"status": "cancelled"})
    # Mở lại đơn đã lập hoá đơn đủ: phần đã lập nằm trong dư nợ, không cộng lần nữa (88 + 0 ≤ 100).
    call("PUT", f"/orders/{so3}/status", {"status": "done"})
    call("PUT", f"/orders/{so3}/status", {"status": "open"})
    check(sql(f"select status from orders where id = {so3}") == "open", "mở lại đơn đã lập hoá đơn đủ: không tính trùng, không chặn")
    sql(f"update approval_rules set is_active = false where company_id = {cid}")   # quy trình duyệt HD của bước trên: nhập ghi sổ ngay bị chặn vì chưa duyệt

    # Nhập Excel hoá đơn bán và ghi sổ: kiểm hạn mức (người có quyền duyệt vượt → nhập được, ghi nhật ký duyệt vượt).
    HDX = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
           "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]
    f = xlsx(HDX, [["HD", "", "08/03/2026", "KH04", "", "", "", "", "DV", "", 1, 20_000_000, "", 10, "Ban vuot han muc"]])
    r = call("POST", "/trade-import?apply=true&post=true", files=("hd.xlsx", f))
    check(r["applied"] and r["vouchers"] == 1
          and int(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'credit-override'")) == n0 + 2
          and "hoá đơn" in sql(f"select detail from audit_log where company_id = {cid} and action = 'credit-override' order by id desc limit 1"),
          "nhập Excel HĐ ghi sổ vượt hạn mức: có quyền duyệt vượt → nhập được, ghi nhật ký")
    check((r["items"][0]["message"] or "").startswith("Duyệt vượt: Vượt hạn mức nợ"), f"dòng nhập ghi chú đã duyệt vượt ({r['items'][0]['message']})")
    r = call("POST", "/trade-import?apply=false&post=false", files=("hd.xlsx", f))
    check(r["errors"] == 0 and not r["items"][0]["message"], "nhập lưu nháp không kiểm hạn mức (chưa vào công nợ)")
    # Người không có quyền duyệt vượt: dòng báo lỗi, không ghi gì.
    st["role"] = call("POST", "/roles", {"code": "T047R", "name": "Ban hang 047", "permissions": ["voucher.view", "voucher.edit", "voucher.post", "cat.view"]})["id"]; save()
    st["user"] = call("POST", "/users", {"must_change_password": False, "username": "t047a", "full_name": "T047A", "email": None, "password": "T047@pass1",
                                         "role_id": st["role"], "is_admin": False, "is_active": True, "company_ids": [1, cid]})["id"]; save()
    A = H["Authorization"]
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t047a", "password": "T047@pass1"})["token"]
    n1 = sql(f"select count(*) from vouchers where company_id = {cid}")
    r = call("POST", "/trade-import?apply=true&post=true", files=("hd.xlsx", f))
    check(not r["applied"] and r["errors"] == 1 and "hạn mức" in r["items"][0]["message"] and sql(f"select count(*) from vouchers where company_id = {cid}") == n1,
          f"không có quyền duyệt vượt: dòng lỗi, không ghi ({r['items'][0]['message']})")
    call("PUT", f"/orders/{so4}/status", {"status": "open", "credit_override": True}, expect=409)
    H["Authorization"] = A

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from user_companies where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("user"):
        u = st["user"]
        print(sql(f"delete from login_sessions where user_id = {u}; delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); "
                  f"delete from user_companies where user_id = {u}; delete from users where id = {u}"))
    if st.get("role"):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from orders"), sql("select count(*) from credit_settings"), sql("select count(*) from partner_groups"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
