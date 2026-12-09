import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state081.json")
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



def imp(kind, content, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
      "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]


def ti(content, apply, post=True, expect=200):
    return call("POST", f"/trade-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("hd.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

MT = ("{1:F01VCBVVNVXAXXX0000000000}{2:I940XXXXXXXXXXXXN}{4:\r\n:20:STMT20260301\r\n:25:VCBVVNVX/0011000999888\r\n:28C:1/1\r\n:60F:C260228VND100000000,\r\n"
      ":61:2603010301C11000000,NTRFFT26060001//0301ABC\r\n:86:CONG TY A THANH TOAN\r\nHD 0000123\r\n:61:2603020302D11000,NCHGNONREF\r\n:86:PHI CHUYEN TIEN\r\n"
      ":62M:C260302VND110989000,\r\n-}{5:{CHK:123456}}\r\n{1:F01VCBVVNVXAXXX0000000000}{2:I940XXXXXXXXXXXXN}{4:\r\n:20:STMT20260303\r\n"
      ":25:VCBVVNVX/0011000999888\r\n:28C:1/2\r\n:60M:C260302VND110989000,\r\n:61:260303D5500000,NTRF20260303-01//FT2606003\r\nLUONG THANG 2\r\n"
      ":86:166?00CHUYEN KHOAN?20TRA LUONG T02?21NHAN VIEN?32NGUYEN VAN?33 A\r\n:61:2603040304RD100000,NMSCREV001\r\n:86:/NAME/CONG TY B/REMI/HOAN TRA PHI/\r\n"
      ":62F:C260304VND105589000,\r\n-}")


def up(bank, content, name, expect=200):
    return call("POST", f"/bank-statements/import?bankAccountId={bank}", files=(name, content.encode("utf-8")), expect=expect)


def bankv(t, date, amount, account, bank, partner=None):
    line = {"debit_account": account if t == "BN" else "1121", "credit_account": account if t == "BC" else "1121", "amount": amount, "description": "x", "partner_id": partner}
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_date": date, "description": "x", "currency": "VND", "exchange_rate": 1, "partner_id": partner,
                                      "bank_account_id": bank, "header_account": "1121", "post": True, "lines": [line]})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T081", "name": "Don vi thu sao ke MT940", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng"], [["KH01", "Cong ty A", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"],
                              [["VCB", "0011000999888", "Vietcombank", "1121", "VND"], ["VCB-USD", "0011000777", "Vietcombank", "1122", "USD"]]))
    BK = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from bank_accounts where company_id = {cid}").splitlines())}
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1121", 100_000_000, ""], ["4111", "", 100_000_000]]))
    bankv("BC", "2026-03-01", 11_000_000, "131", BK["VCB"], kh)
    bankv("BN", "2026-03-02", 11_000, "6427", BK["VCB"])

    up(BK["VCB-USD"], MT, "VCB_0301.sta", expect=400)                                  # sao kê VND vào tài khoản USD
    up(BK["VCB"], "Ngay;So tien\n01/03/2026;100\n", "saoke.txt", expect=400)             # tệp chữ không phải MT940
    r = up(BK["VCB"], MT, "VCB_0301.sta")
    check(r["format"] == "mt940" and r["lines"] == 4 and r["matched"] == 2 and r["opening"] == 100_000_000 and r["closing"] == 105_589_000
          and r["from"].startswith("2026-03-01") and r["to"].startswith("2026-03-04") and r["warnings"] == [],
          f"nhập MT940 2 trang: 4 giao dịch, tự khớp 2, số dư đầu 100 tr / cuối 105.589.000 ({r})")
    sid = r["id"]
    lines = sql(f"select string_agg(txn_date||'|'||amount::bigint||'|'||coalesce(reference,'-')||'|'||coalesce(counterparty,'-')||'|'||coalesce(description,'-')||'|'||(voucher_id is not null), ' # ' order by line_no) "
                f"from bank_statement_lines where statement_id = {sid}")
    check(lines == "2026-03-01|11000000|0301ABC|-|CONG TY A THANH TOAN HD 0000123|true # 2026-03-02|-11000|-|-|PHI CHUYEN TIEN|true # "
                   "2026-03-03|-5500000|FT2606003|NGUYEN VAN A|TRA LUONG T02 NHAN VIEN|false # 2026-03-04|100000|REV001|CONG TY B|HOAN TRA PHI|false",
          f"dòng sao kê: ngày ghi sổ, số tiền có dấu, tham chiếu, đối tác, diễn giải ({lines})")
    up(BK["VCB"], MT, "VCB_0301_lan2.sta", expect=409)                                   # nhập lại trùng
    d = call("GET", f"/bank-statements/{sid}")
    check(json.dumps(d, ensure_ascii=False).count("NGUYEN VAN A") >= 1, "chi tiết sao kê có đối tác")

    other = (":20:X\n:25:0099999999\n:60F:C260304VND105589000,\n:61:2603050305C2000000,NTRFFT9\n:86:THU KHAC\n:62F:C260305VND107589000,\n")
    r2 = up(BK["VCB"], other, "khac.txt")
    check(r2["lines"] == 1 and any("0099999999" in w for w in r2["warnings"]), f"số tài khoản khác → cảnh báo ({r2['warnings']})")
    bad = (":20:X\n:25:0011000999888\n:60F:C260310VND1000,\n:61:260311C500,NTRFA\n:62F:C260311VND2000,\n")
    r3 = up(BK["VCB"], bad, "lech.940")
    check(any("≠ số dư cuối" in w for w in r3["warnings"]), "tổng phát sinh lệch số dư → cảnh báo")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
