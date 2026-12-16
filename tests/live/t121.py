import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: TNDN tạm nộp 4 quý thấp hơn 80% số quyết toán năm → phần thiếu của khoản quyết toán hạn như tạm nộp quý 4 (30/01, gặp thứ Bảy lùi
# sang 01/02/2027) và tính tiền chậm nộp từ đó; phần còn lại hạn quyết toán 31/03. Đổi tỷ lệ tối thiểu 75% → phần thiếu đổi theo; 03/TNDN chỉ tiêu H theo tỷ lệ.
B = "http://localhost:5190/api"
H = {}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state121.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200):
    headers = dict(H)
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    out = json.loads(txt) if txt and txt[0] in "[{" else txt
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {str(out)[:300] if not ok else ''}")
    if not ok:
        save(); sys.exit(1)
    return out


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def pk(date, debit, credit, amount, desc, t="PK", bank=None):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": bank, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc,
                                                 "partner_id": None, "job_id": None}]})["id"]


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T121", "name": "Don vi thu TNDN tam nop", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    # Nộp từ 01/07/2026 phải ghi kỳ mới trừ.
    def ghi(vid, t, end, amount):
        call("PUT", f"/tax/payment-vouchers/{vid}/allocations", {"items": [{"kind": "cit", "period_type": t, "period_end": end, "amount": amount}]})

    # Tạm nộp 3 quý mỗi quý 10 tr (ghi nhận + nộp đúng hạn), quý 4 không ghi; quyết toán phải nộp thêm 70 tr (cả năm 100 tr).
    for q, (rec, pay) in enumerate([("2026-03-31", "2026-04-20"), ("2026-06-30", "2026-07-20"), ("2026-09-30", "2026-10-20")], 1):
        pk(rec, "8211", "3334", 10_000_000, f"Tam tinh TNDN quy {q}")
        ghi(pk(pay, "3334", "1111", 10_000_000, f"Nop TNDN quy {q}", t="PC"), "Q", rec, 10_000_000)
    pk("2026-01-02", "1111", "4111", 500_000_000, "Gop von")
    st_vid = pk("2026-12-31", "8211", "3334", 70_000_000, "Chenh lech quyet toan TNDN 2026")
    sql(f"insert into cit_settlements(company_id, year, voucher_id, amount) values ({cid}, 2026, {st_vid}, 70000000)")
    ghi(pk("2027-03-31", "3334", "1111", 70_000_000, "Nop quyet toan TNDN 2026", t="PC"), "Y", "2026-12-31", 70_000_000)

    def rows(asof="2027-04-05"):
        r = call("GET", f"/tax/payment-status?asOf={asof}")
        return [x for x in r["rows"] if x["kind"] == "cit"]

    cit = rows()
    for x in cit:
        print(f"   {x['period']}: {x['amount']:,.0f} hạn {x['due'][:10]} nộp {x['paid']:,.0f} chậm {x['late_days']} ngày, tiền chậm nộp {x['interest']:,.0f}")
    short = [x for x in cit if "tạm nộp thiếu" in x["period"]]
    rest = [x for x in cit if x["period"] == "Quyết toán năm 2026"]
    check(len(short) == 1 and short[0]["amount"] == 50_000_000 and short[0]["due"][:10] == "2027-02-01",
          "phần tạm nộp thiếu = 80 tr − 30 tr = 50 tr, hạn 30/01 (thứ Bảy → 01/02/2027)")
    days = 57  # 02/02 → 30/03/2027 (27 + 30 ngày)
    check(short[0]["late_days"] == days and short[0]["interest"] == round(50_000_000 * 0.0003 * days),
          f"tiền chậm nộp phần thiếu tính từ sau 01/02 đến 30/03: {days} ngày × 0,03% = {round(50_000_000 * 0.0003 * days):,}")
    check(len(rest) == 1 and rest[0]["amount"] == 20_000_000 and rest[0]["interest"] == 0, "phần còn lại 20 tr hạn 31/03 — nộp đúng hạn, không chậm nộp")
    check(all(x["interest"] == 0 for x in cit if x["period"].startswith("Quý")), "các quý nộp đúng hạn")

    s = call("GET", "/system/settings")
    check(s["cit_prepay_min_percent"] == 80, "tỷ lệ tối thiểu mặc định 80%")
    s["cit_prepay_min_percent"] = 75
    call("PUT", "/system/settings", s)
    short = [x for x in rows() if "tạm nộp thiếu" in x["period"]]
    check(len(short) == 1 and short[0]["amount"] == 45_000_000 and "75%" in short[0]["period"], "tỷ lệ 75%: phần thiếu 75 − 30 = 45 tr")
    a = call("GET", "/tax/cit-annual?year=2026")
    hl = next(l for l in a["lines"] if l["code"] == "H")
    check(hl["name"].startswith("25%"), f"03/TNDN chỉ tiêu H theo tỷ lệ: {hl['name']}")
    s["cit_prepay_min_percent"] = 101
    call("PUT", "/system/settings", s, expect=400)
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
