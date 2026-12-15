import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state027.json")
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
SMTP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "smtp22")

if step == "run":
    cid = call("POST", "/companies", {"code": "T027", "name": "Don vi thu Phai thu", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Email"],
                         [["KH01", "Khách kiêm NCC", "x", "x", "kh01@test.vn"], ["KH02", "Khách B", "x", "", ""], ["NCC01", "NCC C", "", "x", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"],
                                 [["131", "KH01", 60_000_000, ""], ["131", "KH02", 5_000_000, ""], ["331", "KH01", "", 15_000_000], ["4111", "", "", 50_000_000]]), True)
    imp("opening-invoices", xlsx(["Tài khoản", "Mã đối tượng", "Số hoá đơn", "Ngày hoá đơn", "Hạn thanh toán", "Số còn nợ"],
                                 [["131", "KH01", "OI-A", "01/06/2023", "30/06/2023", 10_000_000], ["131", "KH01", "OI-B", "01/03/2025", "31/03/2025", 20_000_000],
                                  ["131", "KH01", "OI-C", "01/12/2025", "30/04/2026", 30_000_000]]), True)
    check(sql(f"select count(*) from opening_invoices where company_id = {cid}") == "3", "3 hoá đơn đầu kỳ")

    # ---- Nhóm đối tượng
    g1 = call("POST", "/partner-groups", {"code": "G1", "name": "Khách lớn"})["id"]
    call("POST", "/partner-groups", {"code": "G1", "name": "Trùng"}, expect=(400, 409))
    p = [x for x in call("GET", "/partners") if x["code"] == "KH01"][0]
    p["group_id"] = g1
    call("PUT", f"/partners/{p['id']}", p)
    check([x for x in call("GET", "/partners") if x["code"] == "KH01"][0]["group_name"] == "Khách lớn", "gán nhóm cho KH01")
    pb = call("GET", f"/reports/partner-balances?account=131&from=2026-01-01&to=2026-12-31&groupId={g1}")
    check(len(pb) == 1 and pb[0]["partner_code"] == "KH01" and pb[0]["group_name"] == "Khách lớn", "tổng hợp công nợ lọc theo nhóm")
    ag = call("GET", f"/reports/debt-aging?account=131&groupId={g1}")
    check(len(ag["rows"]) == 1 and ag["rows"][0]["group_name"] == "Khách lớn", "tuổi nợ lọc theo nhóm")
    call("DELETE", f"/partner-groups/{g1}")
    check(sql(f"select group_id is null from partners where id = {pid['KH01']}") == "t", "xoá nhóm: đối tượng về không nhóm")

    # ---- Bù trừ công nợ
    cands = call("GET", "/ar/offset/candidates")
    check(len(cands) == 1 and cands[0]["code"] == "KH01" and (cands[0]["ar"], cands[0]["ap"]) == (60e6, 15e6), "ứng viên bù trừ: KH01 phải thu 60 / phải trả 15")
    call("POST", "/ar/offset", {"partner_id": pid["KH01"], "amount": 20_000_000, "date": "2026-12-01"}, expect=400)
    call("POST", "/ar/offset", {"partner_id": pid["KH02"], "amount": 1, "date": "2026-12-01"}, expect=400)
    r = call("POST", "/ar/offset", {"partner_id": pid["KH01"], "amount": 15_000_000, "date": "2026-12-01"})
    print("   bù trừ:", r)
    lines = sql(f"select debit_account||'/'||credit_account||' '||amount_vnd::bigint from voucher_lines where voucher_id = {r['id']}")
    check(lines == "331/131 15000000" and r["settled"] == 15e6, "PK Nợ 331 / Có 131, đối trừ 15tr vào hoá đơn phải thu")
    check(len(call("GET", "/ar/offset/candidates")) == 0, "hết phải trả → không còn ứng viên")

    # ---- Dự phòng
    pv = call("GET", "/ar/provision?date=2026-12-08")
    print("   dự phòng:", pv["required"], pv["existing"], pv["difference"], [(d["doc_no"], d["remaining"], d["days_overdue"], d["rate"], d["provision"]) for d in pv["docs"]])
    check(pv["required"] == 18_000_000 and pv["existing"] == 0 and len(pv["docs"]) == 3, "dự phòng: OI-B 15×50% + OI-C 30×30% + KH02 5×30% = 18tr")
    r = call("POST", "/ar/provision", {"date": "2026-12-08"})
    check(sql(f"select debit_account||'/'||credit_account||' '||amount_vnd::bigint from voucher_lines where voucher_id = {r['id']}") == "6426/2293 18000000", "PK trích lập Nợ 6426 / Có 2293")
    call("POST", "/ar/provision", {"date": "2026-12-08"}, expect=400)
    # Thu bớt OI-C 10tr → hoàn nhập 3tr
    call("POST", "/cash/from-invoices", {"kind": "receipt", "partner_id": pid["KH01"], "cash_account": "1111", "date": "2026-12-08",
                                         "items": [{"opening_invoice_id": int(sql(f"select id from opening_invoices where company_id={cid} and invoice_no='OI-C'")), "amount": 10_000_000}]})
    pv = call("GET", "/ar/provision?date=2026-12-08")
    check(pv["difference"] == -3_000_000, "thu bớt nợ → cần hoàn nhập 3tr")
    r = call("POST", "/ar/provision", {"date": "2026-12-08"})
    check(r["direction"] == "down" and sql(f"select debit_account||'/'||credit_account from voucher_lines where voucher_id = {r['id']}") == "2293/6426", "hoàn nhập Nợ 2293 / Có 6426")

    # ---- Biên bản đối chiếu hàng loạt
    code, body = raw_get(f"/reports/debt-confirmation/pdf-batch?account=131&from=2026-01-01&to=2026-12-31&partnerIds={pid['KH01']},{pid['KH02']}")
    check(code == 200 and body[:4] == b"%PDF", f"in biên bản hai khách thành một tệp ({len(body)} byte)")
    call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2526, "use_tls": False, "from_address": "ketoan@test.vn", "from_name": "KT",
                                   "remind_overdue": False, "remind_debt": False, "remind_debt_days": 7})
    # TK trống / kỳ ngược: chặn trước khi gửi (TK trống từng cộng mọi tài khoản của đối tượng).
    call("POST", "/ar/confirmations/send", {"account": " ", "from": "2026-01-01", "to": "2026-12-31", "partner_ids": [pid["KH01"]]}, expect=400)
    call("POST", "/ar/confirmations/send", {"account": "131", "from": "2026-12-31", "to": "2026-01-01", "partner_ids": [pid["KH01"]]}, expect=400)
    res = call("POST", "/ar/confirmations/send", {"account": "131", "from": "2026-01-01", "to": "2026-12-31", "partner_ids": [pid["KH01"], pid["KH02"]]})
    print("   gửi:", [(x["code"], x["status"], x["message"]) for x in res])
    check({x["code"]: x["status"] for x in res} == {"KH01": "sent", "KH02": "skipped"} and len(os.listdir(SMTP)) == 1, "gửi email KH01, bỏ qua KH02 không email")
    call("PUT", "/mail/settings", {"enabled": False, "host": None, "port": 587, "use_tls": True, "from_address": None, "remind_overdue": True, "remind_debt": False, "remind_debt_days": 7})

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from partner_groups"), sql("select count(*) from mail_settings"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
