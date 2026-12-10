import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: quản trị phí (096) — khoản mục phí cây (cha / con), chặn vòng; gắn vào dòng phiếu chi / phiếu kế toán, sổ cái mang khoản mục, bút toán huỷ
# giữ khoản mục; báo cáo chi phí theo khoản mục × tháng (cha cộng con, dòng chưa gắn); khoản mục đơn vị khác → chặn; nhập Excel có cột Mã khoản mục phí.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state131.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


COLS = ["Số chứng từ", "Ngày chứng từ", "Mã nhà cung cấp", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán", "Chứng từ nhập",
        "Mã hàng", "Nội dung chi phí", "Số tiền", "Thuế suất GTGT", "Phân bổ theo", "Loại tiền", "Tỷ giá"]




def v(t, date, debit, credit, amount, item=None, expect=200):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "x", "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": None, "header_account": "1111" if t == "PC" else None, "attachments_count": 0,
                                      "post": True, "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": "x",
                                                               "partner_id": None, "job_id": None, "expense_item_id": item}]}, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T131", "name": "Don vi thu quan tri phi", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    item = lambda code, name, parent=None, expect=200: call("POST", "/expense-items", {"code": code, "name": name, "parent_id": parent, "is_active": True}, expect=expect)
    vp = item("VP", "Chi phi van phong")["id"]
    dien = item("VP-DIEN", "Tien dien", vp)["id"]
    nuoc = item("VP-NUOC", "Tien nuoc", vp)["id"]
    qc = item("QC", "Quang cao")["id"]
    call("PUT", f"/expense-items/{vp}", {"code": "VP", "name": "Chi phi van phong", "parent_id": dien, "is_active": True}, expect=400)
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 100_000_000, ""], ["4111", "", 100_000_000]]))
    vd = v("PC", "2026-01-15", "6427", None, 3_000_000, dien)["id"]
    v("PC", "2026-02-10", "6427", None, 2_000_000, nuoc)
    v("PK", "2026-02-20", "6418", "1111", 5_000_000, qc)
    v("PC", "2026-02-25", "6427", None, 1_000_000)
    check(sql(f"select count(*) from ledger_entries where voucher_id = {vd} and expense_item_id = {dien}") == "2", "sổ cái mang khoản mục phí (cả hai bên)")
    r = call("GET", "/reports/expense-items?from=2026-01-01&to=2026-02-28")
    rows = {x["code"]: x for x in r["rows"]}
    print("   ", {k: (x["total"], x["by_month"]) for k, x in rows.items()}, r["unassigned"])
    check(rows["VP"]["total"] == 5_000_000 and rows["VP-DIEN"]["by_month"] == {"2026-01": 3_000_000} and rows["QC"]["total"] == 5_000_000
          and r["unassigned"] == 1_000_000 and r["total"] == 11_000_000 and r["months"] == ["2026-01", "2026-02"],
          "báo cáo: VP = điện 3 tr + nước 2 tr, quảng cáo 5 tr, chưa gắn 1 tr, tổng 11 tr, 2 tháng")
    # Kế hoạch / ngân sách theo khoản mục phí: VP (gồm điện, nước) 3 tr / tháng, quảng cáo 4 tr tháng 2 → so sánh T1–T2.
    m = lambda **kw: [kw.get(f"m{i}", 0) for i in range(1, 13)]
    bid = call("POST", "/budgets", {"year": 2026, "name": "Ke hoach 2026", "is_active": True, "note": None, "lines": [
        {"account": "642", "job_id": None, "label": "Van phong", "expense_item_id": vp, "months": m(m1=3_000_000, m2=3_000_000)},
        {"account": "641", "job_id": None, "label": "Quang cao", "expense_item_id": qc, "months": m(m2=4_000_000)}]})["id"]
    c = {x["expense_item_code"]: x for x in call("GET", f"/budgets/{bid}/compare?fromMonth=1&toMonth=2")["rows"]}
    check(c["VP"]["budget"] == 6_000_000 and c["VP"]["actual"] == 5_000_000 and c["QC"]["actual"] == 5_000_000 and c["QC"]["diff"] == 1_000_000,
          "kế hoạch theo khoản mục phí: VP kế hoạch 6 tr / thực hiện 5 tr (gồm khoản mục con), quảng cáo vượt 1 tr")
    call("POST", "/budgets", {"year": 2026, "name": "Trung", "is_active": False, "note": None, "lines": [
        {"account": "642", "job_id": None, "label": None, "expense_item_id": vp, "months": m()},
        {"account": "642", "job_id": None, "label": None, "expense_item_id": vp, "months": m()}]}, expect=400)

    # Bút toán huỷ phiếu tiền điện giữ khoản mục → tháng 3 khoản điện −3 tr.
    call("POST", f"/vouchers/{vd}/reverse", {"date": "2026-03-01", "description": None})
    r = call("GET", "/reports/expense-items?from=2026-01-01&to=2026-03-31")
    check({x["code"]: x for x in r["rows"]}["VP-DIEN"]["total"] == 0, "bút toán huỷ giữ khoản mục phí: tiền điện về 0")
    # Khoản mục của đơn vị khác → chặn.
    H["X-Company-Id"] = "1"
    other = call("POST", "/expense-items", {"code": "T131X", "name": "x", "parent_id": None, "is_active": True})["id"]
    st["other"] = other; save()
    H["X-Company-Id"] = str(cid)
    v("PC", "2026-02-25", "6427", None, 1_000, other, expect=400)
    # Nhập Excel có cột Mã khoản mục phí.
    r = call("POST", "/voucher-import?apply=true", files=("pc.xlsx", xlsx(["Loại chứng từ", "Ngày chứng từ", "Diễn giải", "TK Nợ", "Số tiền", "Mã khoản mục phí"],
                                                                         [["PC", "28/02/2026", "Mua van phong pham", "6427", 400_000, "VP-NUOC"]]), "application/octet-stream"))
    check(sql(f"select count(*) from voucher_lines l join vouchers vv on vv.id = l.voucher_id where vv.company_id = {cid} and l.expense_item_id = {nuoc}") == "2",
          "nhập Excel: dòng mang khoản mục phí")
    call("DELETE", f"/expense-items/{nuoc}", expect=(400, 409))
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from budgets where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from expense_items where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    if st.get("other"):
        print(sql(f"delete from expense_items where id = {st['other']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from expense_items"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
