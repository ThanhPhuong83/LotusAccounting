import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-ATTACH-OWNERS (078): tệp đính kèm cho đơn hàng / báo giá, tài sản, khế ước vay, đối tượng — tải lên / liệt kê / tải về / xoá,
# số tệp ở danh sách, chặn trùng theo từng chủ, kỳ khoá không áp cho chủ không phải chứng từ, quyền theo màn chủ (danh mục / chứng từ),
# ràng buộc đúng một chủ, xoá chủ thì xoá tệp, đơn vị khác 404; giấy thanh toán tạm ứng: tệp gắn vào phiếu kế toán (hoặc chứng từ chênh lệch);
# màn dung lượng tệp (theo chủ, loại chứng từ, tháng, tệp lớn nhất lọc theo quyền, toàn hệ thống chỉ quản trị).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state099.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def psql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8")


def sql(q):
    return psql(q).stdout.strip()


def raw(method, path, data=None, headers=None, h=None):
    hh = dict(h or H)
    hh.update(headers or {})
    req = urllib.request.Request(B + path, method=method, headers=hh, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read(), dict(r.headers)
    except urllib.error.HTTPError as e:
        return e.code, e.read(), dict(e.headers)


def call(method, path, body=None, expect=200, files=None, h=None):
    data, headers = None, {}
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        disp = f"form-data; name=\"file\"; filename=\"{name}\"".encode("utf-8")
        data = (f"--{boundary}\r\n".encode() + b"Content-Disposition: " + disp + b"\r\n" +
                f"Content-Type: {ctype}\r\n\r\n".encode() + content + f"\r\n--{boundary}--\r\n".encode())
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    code, out, _ = raw(method, path, data, headers, h)
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if txt and txt[0] in "[{":
        return json.loads(txt)
    return out if code < 400 else None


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


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]


def pdf(tag):
    return b"%PDF-1.4\n% " + tag.encode() + b"\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n" + os.urandom(64)


PNG = bytes([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) + os.urandom(3000)


def att(route, oid, name, content, ctype="application/octet-stream", expect=200, h=None):
    return call("POST", f"/{route}/{oid}/attachments", files=(name, content, ctype), expect=expect, h=h)


def files(route, oid, expect=200, h=None):
    return call("GET", f"/{route}/{oid}/attachments", expect=expect, h=h)


def count_of(rows, oid):
    return [r.get("file_count") for r in rows if r["id"] == oid]


def user(code, perms, cid):
    rid = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})["id"]
    st.setdefault("roles", []).append(rid); save()
    uid = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": None, "password": "Thu@123456", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st.setdefault("users", []).append(uid); save()
    return {"X-Company-Id": str(cid), "Authorization": login(code.lower(), "Thu@123456")}


if step == "run":
    cid = call("POST", "/companies", {"code": "T099", "name": "Don vi thu tep dinh kem mo rong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhân viên", "Khách hàng", "Nhà cung cấp"],
                         [["KH01", "Khach hang 099", "", "x", ""], ["NCC01", "Ngan hang cho vay", "", "", "x"], ["NV01", "Nguyen Van Tam", "x", "", ""],
                          ["KH02", "Khach xoa", "", "x", ""]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["HANG", "Hang", "Cái", "Hàng hoá", 10]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    it = int(sql(f"select id from items where company_id = {cid}"))

    # 1) Đơn đặt hàng + báo giá: tải lên, liệt kê, tải về, số tệp ở danh sách và chi tiết đơn.
    def order(kind, desc):
        return call("POST", "/orders", {"kind": kind, "order_no": None, "order_date": "2026-03-05", "delivery_date": None, "partner_id": pid["KH01"],
                                        "description": desc, "status": "open", "currency": "VND", "exchange_rate": 1, "credit_override": True,
                                        "valid_until": None, "salesperson_id": None,
                                        "lines": [{"item_id": it, "description": None, "quantity": 2, "unit_price": 1_000_000, "discount_rate": None,
                                                   "discount_amount": None, "vat_rate": 10}]})["id"]
    so, qt = order("SO", "Don co hop dong"), order("QT", "Bao gia co file")
    so_pdf = pdf("so")
    a_so = att("orders", so, "Hợp đồng mua bán.pdf", so_pdf, "application/pdf")
    check(a_so["preview"] == "pdf" and a_so["can_delete"] and a_so["file_name"] == "Hợp đồng mua bán.pdf", f"đơn đặt hàng: tải PDF ({a_so})")
    att("orders", so, "ban-ve.png", PNG, "image/png")
    att("orders", qt, "bao-gia-ky.pdf", pdf("qt"), "application/pdf")
    lst = files("orders", so)
    check(len(lst["files"]) == 2 and lst["can_add"] and not lst["locked"] and lst["max_files"] == 30, "đơn: 2 tệp, thêm được")
    code, body, hd = raw("GET", f"/attachments/{a_so['id']}/content")
    check(code == 200 and body == so_pdf and {k.lower(): v for k, v in hd.items()}["content-type"] == "application/pdf", "đơn: tải về đúng nội dung")
    e = att("orders", so, "ban-sao.pdf", so_pdf, "application/pdf", expect=400)
    check("đã đính kèm" in e["message"], f"đơn: chặn trùng nội dung ({e['message']})")
    rows = call("GET", "/orders?kind=SO&from=2026-01-01&to=2026-12-31")
    check(count_of(rows, so) == [2], f"danh sách đơn: 2 tệp ({count_of(rows, so)})")
    rows = call("GET", "/orders?kind=QT&from=2026-01-01&to=2026-12-31")
    check(count_of(rows, qt) == [1], "danh sách báo giá: 1 tệp")
    check(call("GET", f"/orders/{so}")["header"]["file_count"] == 2, "chi tiết đơn: file_count")

    # 2) Tài sản, khế ước vay, đối tượng.
    asset = call("POST", "/assets", {"kind": "fixed", "code": "TS01", "name": "May phat dien", "category": "May moc", "asset_account": "2112",
                                     "dep_account": "2141", "expense_account": "6424", "department": "Xuong", "job_id": None, "original_cost": 60_000_000,
                                     "start_date": "2026-01-01", "months": 60, "accumulated_opening": 0, "disposal_date": None, "note": None,
                                     "prorate_by_day": False})["id"]
    loan = call("POST", "/loans", {"code": "VAY01", "contract_no": "HD-VAY01", "lender_id": pid["NCC01"], "account": "3411", "currency": "VND",
                                   "amount": 500_000_000, "interest_rate": 9, "start_date": "2026-01-10", "end_date": None, "opening_balance": 0,
                                   "repayment_method": "bullet", "term_months": 12, "payment_day": None, "accrue_interest": False, "note": None,
                                   "is_active": True})["id"]
    a_ts = att("assets", asset, "Biên bản bàn giao.pdf", pdf("ts"), "application/pdf")
    att("assets", asset, "anh-may.png", PNG, "image/png")              # cùng nội dung ảnh với đơn: chủ khác nên được
    a_ln = att("loans", loan, "Khế ước nhận nợ.pdf", pdf("ln"), "application/pdf")
    a_kh = att("partners", pid["KH01"], "Giấy phép kinh doanh.pdf", pdf("kh"), "application/pdf")
    att("partners", pid["KH02"], "gpkd-kh02.pdf", pdf("kh02"), "application/pdf")
    check(count_of(call("GET", "/assets"), asset) == [2], "danh sách tài sản: 2 tệp")
    check(count_of(call("GET", "/loans"), loan) == [1], "danh sách khế ước: 1 tệp")
    prow = call("GET", "/partners")
    check(count_of(prow, pid["KH01"]) == [1] and count_of(prow, pid["NV01"]) == [0], "danh sách đối tượng: KH01 1 tệp, NV01 0")
    files("assets", 999999999, expect=404)
    files("loans", 999999999, expect=404)

    # 3) Kỳ khoá chỉ áp cho chứng từ: khoá tháng 3 vẫn thêm / xoá tệp đơn hàng tháng 3.
    call("PUT", "/periods/2026/3", {"locked": True})
    lst = files("orders", so)
    check(not lst["locked"] and lst["can_add"], "kỳ khoá: đơn hàng vẫn thêm được")
    tmp = att("orders", so, "phu-luc.pdf", pdf("pl"), "application/pdf")
    call("DELETE", f"/attachments/{tmp['id']}")
    call("PUT", "/periods/2026/3", {"locked": False})

    # 4) Ràng buộc đúng một chủ ở CSDL.
    r = psql(f"update attachments set voucher_id = null, order_id = null where id = {a_so['id']}")
    check("attachments_one_owner" in r.stderr, "CSDL: không cho tệp không có chủ")
    r = psql(f"update attachments set partner_id = {pid['KH01']} where id = {a_so['id']}")
    check("attachments_one_owner" in r.stderr, "CSDL: không cho tệp hai chủ")

    # 5) Đơn vị khác: 404.
    other = dict(H); other["X-Company-Id"] = "1"
    files("orders", so, expect=404, h=other)
    files("partners", pid["KH01"], expect=404, h=other)
    call("GET", f"/attachments/{a_ts['id']}/content", expect=404, h=other)
    att("loans", loan, "x.pdf", pdf("x"), "application/pdf", expect=404, h=other)

    # 6) Quyền theo màn chủ.
    #   Kế toán chứng từ (xem + sửa chứng từ, không có danh mục): thêm tệp đơn hàng; không xem tệp đối tượng / tài sản / khế ước.
    vc = user("T099VC", ["voucher.view", "voucher.edit"], cid)
    lst = files("orders", so, h=vc)
    check(lst["can_add"] and not any(f["can_delete"] for f in lst["files"]), "kế toán CT: thêm được tệp đơn, không xoá tệp người khác")
    mine = att("orders", so, "bien-ban-giao-hang.pdf", pdf("vc"), "application/pdf", h=vc)
    check(mine["can_delete"], "kế toán CT: xoá được tệp mình tải")
    call("DELETE", f"/attachments/{a_so['id']}", expect=403, h=vc)
    call("DELETE", f"/attachments/{mine['id']}", h=vc)
    e = files("partners", pid["KH01"], expect=403, h=vc)
    files("assets", asset, expect=403, h=vc)
    e = call("GET", f"/attachments/{a_kh['id']}/content", expect=403, h=vc)
    check("đối tượng" in e["message"], f"kế toán CT: không tải tệp đối tượng ({e['message']})")
    call("DELETE", f"/attachments/{a_ln['id']}", expect=403, h=vc)
    #   Chỉ xem danh mục: xem / tải được tệp đối tượng, không thêm, không xem đơn hàng.
    cv = user("T099CV", ["cat.view"], cid)
    lst = files("partners", pid["KH01"], h=cv)
    check(not lst["can_add"] and len(lst["files"]) == 1 and not lst["files"][0]["can_delete"], "chỉ xem danh mục: xem tệp đối tượng, không thêm / xoá")
    call("GET", f"/attachments/{a_kh['id']}/content", h=cv)
    att("partners", pid["KH01"], "y.pdf", pdf("y"), "application/pdf", expect=403, h=cv)
    files("orders", so, expect=403, h=cv)
    call("GET", f"/attachments/{a_so['id']}/content", expect=403, h=cv)
    call("GET", "/attachments/usage", expect=403, h=cv)
    #   Sửa danh mục (không ghi sổ): thêm tệp tài sản, xoá tệp mình tải, không xoá tệp người khác.
    ce = user("T099CE", ["cat.view", "cat.edit"], cid)
    mine = att("assets", asset, "hoa-don-mua-ts.pdf", pdf("ce"), "application/pdf", h=ce)
    check(mine["can_delete"], "sửa danh mục: tệp mình tải xoá được")
    call("DELETE", f"/attachments/{a_ts['id']}", expect=403, h=ce)
    call("DELETE", f"/attachments/{mine['id']}", h=ce)

    # 7) Giấy thanh toán tạm ứng: tệp gắn vào phiếu kế toán chi phí; giấy chỉ thu hồi thì gắn vào phiếu thu.
    def vou(t, date, debit, credit, amount, partner, header):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                          "partner_name": None, "partner_address": None, "contact_person": None, "description": "Tam ung cong tac",
                                          "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": header, "attachments_count": 0,
                                          "post": True, "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": "x",
                                                                   "partner_id": partner, "job_id": None}]})["id"]
    adv1 = vou("PC", "2026-04-01", "141", "1111", 5_000_000, pid["NV01"], "1111")
    adv2 = vou("PC", "2026-04-02", "141", "1111", 2_000_000, pid["NV01"], "1111")

    def settle(lines, diff, adv, cash=None):
        return call("POST", "/advances/settle", {"partner_id": pid["NV01"], "account": None, "date": "2026-04-20", "description": None, "advances": [f"v{adv}"],
                                                 "lines": [{"account": a, "amount": m, "vat_rate": None, "vat": 0, "description": "Cong tac phi", "job_id": None}
                                                           for a, m in lines],
                                                 "diff_action": diff, "cash_account": cash, "bank_account_id": None, "payroll_account": None, "attachments": 1})
    s1 = settle([("6428", 4_000_000)], "refund", adv1, "1111")
    check(s1["voucher_id"] and s1["diff_voucher_id"], "thanh toán: có phiếu kế toán + phiếu thu chênh lệch")
    att("vouchers", s1["voucher_id"], "ve-may-bay.pdf", pdf("ve"), "application/pdf")
    att("vouchers", s1["voucher_id"], "hoa-don-khach-san.png", PNG, "image/png")
    s2 = settle([], "refund", adv2, "1111")
    check(s2["voucher_id"] is None and s2["diff_voucher_id"], "thu hồi toàn bộ: chỉ có phiếu thu")
    att("vouchers", s2["diff_voucher_id"], "bien-nhan-hoan-ung.pdf", pdf("hu"), "application/pdf")
    sts = {s["id"]: s for s in call("GET", "/advances/settlements?from=2026-01-01&to=2026-12-31")}
    check(sts[s1["id"]]["attach_voucher_id"] == s1["voucher_id"] and sts[s1["id"]]["file_count"] == 2, "giấy 1: tệp gắn phiếu kế toán, 2 tệp")
    check(sts[s2["id"]]["attach_voucher_id"] == s2["diff_voucher_id"] and sts[s2["id"]]["file_count"] == 1, "giấy 2: tệp gắn phiếu thu, 1 tệp")

    # 8) Dung lượng tệp.
    u = call("GET", "/attachments/usage")
    by = {o["kind"]: o for o in u["by_owner"]}
    real = sql(f"select count(*)||'/'||sum(size_bytes) from attachments where company_id = {cid}")
    check(f"{u['files']}/{u['bytes']}" == real, f"tổng số tệp / byte khớp CSDL ({u['files']}/{u['bytes']} = {real})")
    check(by["order"]["files"] == 3 and by["asset"]["files"] == 2 and by["loan"]["files"] == 1 and by["partner"]["files"] == 2 and by["voucher"]["files"] == 3,
          f"theo chủ: {[(k, v['files']) for k, v in by.items()]}")
    check(by["order"]["label"] == "đơn hàng" and u["max_bytes"] == 10 * 1024 * 1024, "nhãn chủ, giới hạn 10 MB")
    vt = {x["voucher_type"]: x["files"] for x in u["by_voucher_type"]}
    check(vt == {"PK": 2, "PT": 1}, f"theo loại chứng từ: {vt}")
    check(len(u["by_month"]) >= 1 and sum(x["files"] for x in u["by_month"]) == u["files"], "theo tháng tải lên: cộng đủ")
    big = u["largest"]
    check(len(big) == u["files"] and big[0]["size_bytes"] >= big[-1]["size_bytes"], "tệp lớn nhất: xếp giảm dần")
    names = lambda k: {b["owner_name"] for b in big if b["owner_kind"] == k}
    check(names("asset") == {"TSCĐ TS01 — May phat dien"} and names("loan") == {"Khế ước VAY01 — HD-VAY01"}
          and names("partner") == {"KH01 — Khach hang 099", "KH02 — Khach xoa"}, f"tên nơi gắn: {names('asset')} {names('loan')} {names('partner')}")
    on = names("order")
    check(any(n.startswith("Đơn đặt hàng ") for n in on) and any(n.startswith("Báo giá ") for n in on), f"tên đơn / báo giá: {on}")
    check(any(b["owner_kind"] == "voucher" and b["voucher_type"] == "PK" and b["owner_name"].startswith("PK ") for b in big), "tên chứng từ: loại + số")
    check(u["all"] is not None and any(c["code"] == "T099" and c["files"] == u["files"] for c in u["all"]["companies"])
          and u["all"]["database_bytes"] > u["all"]["attachment_data_bytes"] > 0, "quản trị: từng đơn vị + cỡ CSDL")
    u2 = call("GET", "/attachments/usage", h=vc)
    check(u2["all"] is None and {b["owner_kind"] for b in u2["largest"]} == {"order", "voucher"} and u2["files"] == u["files"],
          "kế toán CT: tệp lớn nhất chỉ chứng từ / đơn hàng, không thấy toàn hệ thống")

    # 9) Nhật ký: tệp đơn hàng ghi theo bảng chủ.
    log = sql(f"select string_agg(distinct entity, ',' order by entity) from audit_log where company_id = {cid} and action = 'attach'")
    check(log == "fixed_assets,loan_contracts,orders,partners,voucher", f"nhật ký đính kèm theo chủ ({log})")

    # 10) Xoá chủ → xoá tệp (cả nội dung).
    def left(col, oid):
        return sql(f"select count(*) || '/' || (select count(*) from attachment_data d join attachments a on a.id = d.attachment_id where a.{col} = {oid}) "
                   f"from attachments where {col} = {oid}")
    call("DELETE", f"/orders/{qt}")
    check(left("order_id", qt) == "0/0", "xoá báo giá → xoá tệp")
    call("DELETE", f"/partners/{pid['KH02']}")
    check(left("partner_id", pid["KH02"]) == "0/0", "xoá đối tượng → xoá tệp")
    call("DELETE", f"/loans/{loan}")
    check(left("loan_id", loan) == "0/0", "xoá khế ước → xoá tệp")
    call("DELETE", f"/assets/{asset}")
    check(left("asset_id", asset) == "0/0", "xoá tài sản → xoá tệp")
    call("GET", f"/attachments/{a_ts['id']}/content", expect=404)
    rest = sql(f"select count(*) from attachments where company_id = {cid}")
    check(rest == "6", f"còn 6 tệp (đơn 2, KH01 1, chứng từ 3) ({rest})")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from advance_settlements where company_id = {cid}; "
                  f"delete from debt_settlements where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from roles where id = {rid}"))
    ids = st.get("users", []) + st.get("roles", [])
    if ids:
        print(sql("delete from audit_log where entity in ('user', 'role') and entity_id in (" + ",".join(f"'{i}'" for i in ids) + ")"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from users"), sql("select count(*) from roles"), sql("select count(*) from attachments"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
