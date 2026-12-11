import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: mã thống kê (102) — danh mục cây (chặn vòng), gắn vào dòng phiếu chi / phiếu kế toán, sổ cái mang mã cả hai bên, báo cáo Tổng hợp phát sinh
# theo mã thống kê (TK chi phí, TK tiền, dòng không mã), bút toán huỷ giữ mã, sao chép chứng từ giữ mã (chi tiết trả mã), mã đơn vị khác → chặn,
# nhập Excel có cột Mã thống kê, xoá mã đang dùng → chặn.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state135.json")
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




def v(t, date, debit, credit, amount, stat=None, expect=200, lines=None):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "x", "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": None, "header_account": "1111" if t == "PC" else None, "attachments_count": 0,
                                      "post": True, "lines": lines or [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": "x",
                                                                         "partner_id": None, "job_id": None, "stat_code_id": stat}]}, expect=expect)


def summary(account, to="2026-03-31"):
    return {x["code"]: x for x in call("GET", f"/reports/account-summary?account={account}&groupBy=stat&from=2026-01-01&to={to}")}


if step == "run":
    cid = call("POST", "/companies", {"code": "T135", "name": "Don vi thu ma thong ke", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    code = lambda c, name, parent=None, expect=200: call("POST", "/stat-codes", {"code": c, "name": name, "parent_id": parent, "is_active": True}, expect=expect)
    kenh = code("KENH", "Kenh ban")["id"]
    online = code("KENH-ON", "Ban online", kenh)["id"]
    store = code("KENH-CH", "Cua hang", kenh)["id"]
    call("PUT", f"/stat-codes/{kenh}", {"code": "KENH", "name": "Kenh ban", "parent_id": online, "is_active": True}, expect=400)
    code("KENH-ON", "Trung ma", expect=409)
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 100_000_000, ""], ["4111", "", 100_000_000]]))

    # Phiếu chi 2 dòng 2 mã, phiếu kế toán mã online, phiếu chi không mã.
    pc = v("PC", "2026-01-15", None, None, 0, lines=[
        {"debit_account": "6421", "amount": 1_000_000, "description": "Quang cao online", "stat_code_id": online},
        {"debit_account": "6421", "amount": 2_000_000, "description": "Thue cua hang", "stat_code_id": store}])["id"]
    pk = v("PK", "2026-02-10", "6427", "3388", 3_000_000, online)["id"]
    v("PC", "2026-02-20", "6427", None, 500_000)
    check(sql(f"select count(*) from ledger_entries where voucher_id = {pc} and stat_code_id is not null") == "4", "sổ cái mang mã thống kê cả hai bên (2 dòng × 2)")
    d = call("GET", f"/vouchers/{pc}")
    check(sorted(l["stat_code_code"] for l in d["lines"]) == ["KENH-CH", "KENH-ON"], "chi tiết chứng từ trả mã thống kê từng dòng")
    s6 = summary("6")
    print("   ", {k: (x["debit"], x["credit"]) for k, x in s6.items()})
    check(s6["KENH-ON"]["debit"] == 4_000_000 and s6["KENH-CH"]["debit"] == 2_000_000 and s6[""]["debit"] == 500_000 and s6[""]["name"] == "(không mã thống kê)",
          "TK 6: online 4 tr, cửa hàng 2 tr, không mã 0,5 tr")
    s1 = summary("1111")
    check(s1["KENH-ON"]["credit"] == 1_000_000 and s1["KENH-CH"]["credit"] == 2_000_000 and s1[""]["opening_debit"] == 100_000_000,
          "TK 1111: chi online 1 tr, cửa hàng 2 tr; số dư đầu kỳ ở dòng không mã")
    call("GET", "/reports/account-summary?account=&groupBy=stat&from=2026-01-01&to=2026-03-31", expect=400)

    # Bút toán huỷ phiếu kế toán giữ mã → online TK 6 còn 1 tr phát sinh ròng.
    call("POST", f"/vouchers/{pk}/reverse", {"date": "2026-03-01", "description": None})
    s6 = summary("6")
    check(s6["KENH-ON"]["debit"] == 4_000_000 and s6["KENH-ON"]["credit"] == 3_000_000 and s6["KENH-ON"]["closing_debit"] == 1_000_000,
          "bút toán huỷ giữ mã: online Nợ 4 tr, Có 3 tr, cuối kỳ 1 tr")
    # Sửa chứng từ bỏ mã một dòng → cửa hàng hết phát sinh.
    call("PUT", f"/vouchers/{pc}", {"voucher_type": "PC", "voucher_no": d["header"]["voucher_no"], "voucher_date": "2026-01-15", "posting_date": "2026-01-15",
                                    "description": "x", "currency": "VND", "exchange_rate": 1, "header_account": "1111", "post": True,
                                    "lines": [{"debit_account": "6421", "amount": 1_000_000, "stat_code_id": online},
                                              {"debit_account": "6421", "amount": 2_000_000, "stat_code_id": None}]})
    s6 = summary("6")
    check("KENH-CH" not in s6 and s6[""]["debit"] == 2_500_000, "sửa bỏ mã: cửa hàng không còn phát sinh, không mã 2,5 tr")
    # Mã của đơn vị khác → chặn.
    H["X-Company-Id"] = "1"
    other = call("POST", "/stat-codes", {"code": "T135X", "name": "x", "parent_id": None, "is_active": True})["id"]
    st["other"] = other; save()
    H["X-Company-Id"] = str(cid)
    v("PC", "2026-02-25", "6427", None, 1_000, other, expect=400)
    # Nhập Excel có cột Mã thống kê.
    call("POST", "/voucher-import?apply=true", files=("pc.xlsx", xlsx(["Loại chứng từ", "Ngày chứng từ", "Diễn giải", "TK Nợ", "Số tiền", "Mã thống kê"],
                                                                     [["PC", "28/02/2026", "Ship hang", "6421", 400_000, "KENH-CH"]]), "application/octet-stream"))
    check(sql(f"select count(*) from voucher_lines l join vouchers vv on vv.id = l.voucher_id where vv.company_id = {cid} and l.stat_code_id = {store}") == "1",
          "nhập Excel (lưu nháp): dòng mang mã thống kê")
    r = call("POST", "/voucher-import?apply=true", files=("pc.xlsx", xlsx(["Loại chứng từ", "Ngày chứng từ", "Diễn giải", "TK Nợ", "Số tiền", "Mã thống kê"],
                                                                         [["PC", "28/02/2026", "Sai ma", "6421", 1_000, "KHONG-CO"]]), "application/octet-stream"))
    check("không có mã thống kê" in json.dumps(r, ensure_ascii=False), "nhập Excel mã không có → báo lỗi dòng")
    call("DELETE", f"/stat-codes/{store}", expect=409)
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from stat_codes where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    if st.get("other"):
        print(sql(f"delete from stat_codes where id = {st['other']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from stat_codes"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
