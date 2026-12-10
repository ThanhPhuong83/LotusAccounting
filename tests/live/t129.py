import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: hợp nhất nhiều cấp — A sở hữu 80% B, B sở hữu 60% C (giá phí = phần sở hữu VCSH tại ngày mua, không LTTM); C lãi 100 tr năm 2026.
# B01: LNST hợp nhất +48 tr (80% × 60%), CĐKKS = 20% × VCSH B + 40% × VCSH C + 12 tr, cân; B02: LNST CĐKKS 52 tr, công ty mẹ 48 tr.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state129.json")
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
    ok = code == expect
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




def company(code, name, tax):
    return call("POST", "/companies", {"code": code, "name": name, "tax_code": tax, "address": None, "phone": None, "email": None, "director": None,
                                       "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]


def pk(date, debit, credit, amount, desc, partner=None):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]})["id"]


if step == "run":
    a = company("T129A", "Tap doan A", "0101000041"); st["cids"] = [a]; save()
    b = company("T129B", "Cong ty con B", "0101000042"); st["cids"] = [a, b]; save()
    c = company("T129C", "Cong ty chau C", "0101000043"); st["cids"] = [a, b, c]; save()
    def setup(cid, cash, partners):
        H["X-Company-Id"] = str(cid)
        if partners:
            imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Mã số thuế"], partners))
        imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", cash, ""], ["4111", "", cash]]))
    setup(a, 2_000_000_000, [["CTB", "Cong ty con B", "x", "0101000042"]])
    pk("2026-01-02", "221", "1111", 400_000_000, "Dau tu B", int(sql(f"select id from partners where company_id = {a} and code = 'CTB'")))
    setup(b, 500_000_000, [["CTC", "Cong ty chau C", "x", "0101000043"]])
    pk("2026-01-02", "221", "1111", 180_000_000, "Dau tu C", int(sql(f"select id from partners where company_id = {b} and code = 'CTC'")))
    setup(c, 300_000_000, [])
    pk("2026-06-01", "1111", "711", 100_000_000, "Thu nhap khac")
    H.pop("X-Company-Id", None)
    for p_, s_, pct, eq in ((a, b, 80, 500_000_000), (b, c, 60, 300_000_000)):
        call("POST", "/consolidation-links", {"parent_company_id": p_, "subsidiary_company_id": s_, "ownership_percent": pct, "acquisition_date": "2026-01-01",
                                              "investment_cost": None, "equity_at_acquisition": eq, "goodwill_years": 10, "method": "full"})
    ids = f"{a},{b},{c}"
    r = call("GET", f"/reports/financial-combined?code=B01&from=2026-01-01&to=2026-12-31&companies={ids}&eliminate=true")
    B1 = {x["code"]: x for x in r["lines"] if x["code"]}
    print("   B01:", {k: B1[k]["consolidated"] for k in ("251", "269", "411", "421b", "429", "270", "440")})
    check(B1["251"]["consolidated"] == 0 and B1["269"]["consolidated"] == 0 and B1["411"]["consolidated"] == 2_000_000_000,
          "B01: bỏ hết đầu tư vào B, C và vốn góp của B, C; không LTTM")
    check(B1["421b"]["consolidated"] == 48_000_000 and B1["429"]["consolidated"] == 100_000_000 + 160_000_000 + 12_000_000,
          "B01: LNST công ty mẹ 48 tr (80% × 60% × 100 tr); CĐKKS 100 + 160 + 12 tr")
    check(B1["270"]["consolidated"] == B1["440"]["consolidated"] == 2_320_000_000, f"B01 cân: {B1['270']['consolidated']:,.0f}")
    r = call("GET", f"/reports/financial-combined?code=B02&from=2026-01-01&to=2026-12-31&companies={ids}&eliminate=true")
    B2 = {x["code"]: x for x in r["lines"] if x["code"]}
    check(B2["60"]["consolidated"] == 100_000_000 and B2["62"]["consolidated"] == 52_000_000 and B2["61"]["consolidated"] == 48_000_000,
          "B02: LNST 100 tr — công ty mẹ 48 tr, CĐKKS 52 tr (khớp B01)")

    # Thay đổi tỷ lệ: 01/07 B mua thêm 20% C giá 90 tr (VCSH C lúc đó 400 tr → phần tài sản thuần 80 tr, chênh −10 tr vào LNST chưa phân phối).
    bc = next(x["id"] for x in call("GET", "/consolidation-links") if x["parent_company_id"] == b and x["subsidiary_company_id"] == c)
    H["X-Company-Id"] = str(b)
    pk("2026-07-01", "221", "1111", 90_000_000, "Mua them C", int(sql(f"select id from partners where company_id = {b} and code = 'CTC'")))
    H.pop("X-Company-Id", None)
    call("POST", f"/consolidation-links/{bc}/changes", {"change_date": "2026-07-01", "ownership_percent": 80, "consideration": 90_000_000})
    call("POST", f"/consolidation-links/{bc}/changes", {"change_date": "2025-12-01", "ownership_percent": 70, "consideration": 0}, expect=400)
    r = call("GET", f"/reports/financial-combined?code=B01&from=2026-01-01&to=2026-12-31&companies={ids}&eliminate=true")
    B1 = {x["code"]: x for x in r["lines"] if x["code"]}
    print("   B01 sau mua thêm:", {k: B1[k]["consolidated"] for k in ("251", "421b", "429", "270", "440")})
    check(B1["251"]["consolidated"] == 0 and B1["421b"]["consolidated"] == 40_000_000 and B1["429"]["consolidated"] == 100_000_000 + 80_000_000 + 10_000_000
          and B1["270"]["consolidated"] == B1["440"]["consolidated"] == 2_230_000_000,
          "B01 sau mua thêm: LNST mẹ 48 − 8 (80% chênh lệch 10 tr) = 40 tr; CĐKKS 100 + 80 (20% C) + 10 tr; cân")
    r = call("GET", f"/reports/financial-combined?code=B02&from=2026-01-01&to=2026-12-31&companies={ids}&eliminate=true")
    B2 = {x["code"]: x for x in r["lines"] if x["code"]}
    check(B2["62"]["consolidated"] == 52_000_000, "B02: lãi C phát sinh khi còn 60% → CĐKKS vẫn 52 tr (chênh lệch mua thêm không qua kết quả kinh doanh)")
    print("XONG")

elif step == "clean":
    for cid in st.get("cids", []):
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from consolidation_links"))
    if os.path.exists(SP):
        os.remove(SP)
