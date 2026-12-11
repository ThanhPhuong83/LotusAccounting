import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: đối trừ tự động nhiều đối tượng (xem trước, chọn, áp dụng; TK 331 / 131) và bỏ đối trừ hàng loạt theo ngày chứng từ thanh toán.
# Chạy: python -I tests/live/t159.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state159.json")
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



def pk(date, debit, credit, amount, partner):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": date, "description": f"PK {date}", "currency": "VND", "exchange_rate": 1, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "partner_id": partner, "description": "x"}]})["id"]


def batch(account, ids=None, apply=False, expect=200):
    return call("POST", "/debt-settlements/auto-batch", {"account": account, "partner_ids": ids, "apply": apply}, expect=expect)


def undo(account, f, t, ids=None, apply=False, expect=200):
    return call("POST", "/debt-settlements/undo-batch", {"account": account, "from": f, "to": t, "partner_ids": ids, "apply": apply}, expect=expect)


def settled(pid):
    return int(float(sql(f"select coalesce(sum(amount), 0) from debt_settlements where company_id = {st['cid']} and partner_id = {pid}")))


if step == "run":
    cid = call("POST", "/companies", {"code": "T159", "name": "Don vi thu doi tru hang loat", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"],
                         [["NCC01", "Nha cung cap 1", "x", ""], ["NCC02", "Nha cung cap 2", "x", ""], ["NCC03", "Nha cung cap 3", "x", ""], ["KH01", "Khach 1", "", "x"]]))
    P = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    n1, n2, n3, k1 = P["NCC01"], P["NCC02"], P["NCC03"], P["KH01"]
    # Hoá đơn (ghi tăng 331) và chứng từ trả (ghi giảm 331).
    pk("2026-03-01", "6422", "331", 1_000_000, n1); pk("2026-03-05", "6422", "331", 500_000, n1); pk("2026-03-20", "331", "1111", 1_200_000, n1)
    pk("2026-03-02", "6422", "331", 800_000, n2); pk("2026-04-10", "331", "1111", 800_000, n2)
    pk("2026-03-03", "6422", "331", 300_000, n3)                                     # chưa trả → không có gì để đối trừ
    pk("2026-03-04", "131", "5111", 2_000_000, k1); pk("2026-03-25", "1111", "131", 1_500_000, k1)

    batch("33", expect=400)                                                          # không phải TK chi tiết theo đối tượng
    r = batch("331")
    check([(x["partner_id"], x["count"], x["total"]) for x in r["partners"]] == [(n1, 2, 1_200_000), (n2, 1, 800_000)] and r["total"] == 2_000_000,
          f"xem trước 331: NCC1 2 dòng 1,2tr, NCC2 1 dòng 0,8tr, NCC3 không có ({r['partners']})")
    check(sql(f"select count(*) from debt_settlements where company_id = {cid}") == "0", "xem trước không ghi")
    r = batch("331", [n1], apply=True)
    check(r["applied"] and settled(n1) == 1_200_000 and settled(n2) == 0, "đối trừ riêng NCC1")
    r = batch("331")
    check([x["partner_id"] for x in r["partners"]] == [n2], "còn NCC2")
    r = batch("331", apply=True)
    check(settled(n2) == 800_000 and batch("331")["partners"] == [], "đối trừ mọi đối tượng còn lại → hết")
    r = batch("131", apply=True)
    check(settled(k1) == 1_500_000, "TK 131: khách hàng")
    aging = sql(f"select count(*) from debt_settlements where company_id = {cid} and account = '331'")
    check(aging == "3", "331: 3 dòng đối trừ")

    # Bỏ đối trừ hàng loạt theo ngày chứng từ thanh toán.
    undo("331", "2026-04-01", "2026-03-01", expect=400)
    u = undo("331", "2026-03-01", "2026-03-31")
    check([(x["partner_id"], x["count"], x["total"]) for x in u["partners"]] == [(n1, 2, 1_200_000)], f"bỏ đối trừ tháng 3: chỉ NCC1 (trả 20/03) ({u['partners']})")
    u = undo("331", "2026-03-01", "2026-04-30")
    check(len(u["partners"]) == 2 and u["total"] == 2_000_000, "tháng 3–4: NCC1 + NCC2")
    undo("331", "2026-03-01", "2026-04-30", [n2], apply=True)
    check(settled(n2) == 0 and settled(n1) == 1_200_000 and settled(k1) == 1_500_000, "bỏ riêng NCC2; NCC1, khách hàng giữ nguyên")
    undo("331", "2026-01-01", "2026-12-31", apply=True)
    check(settled(n1) == 0 and settled(k1) == 1_500_000, "bỏ mọi đối tượng TK 331; TK 131 giữ nguyên")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action in ('auto-batch', 'undo-batch')") == "5", "nhật ký: 3 lần đối trừ, 2 lần bỏ")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
