import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live A4 (còn lại): lãi chậm trả trên tiền lãi cho khế ước vay KHÔNG có lịch trả nợ (chỉ ngày đáo hạn).
#  L1 vay 10/01, đáo hạn 10/04, trả lãi ngày 25 hằng tháng: kỳ lãi 25/01, 25/02, 25/03, kỳ cuối 10/04 tính trên dư nợ thực tế;
#  chưa trả lãi kỳ 25/01 → tiền lãi quá hạn, lãi chậm trả trên màn lịch và trong bút trích lãi cuối tháng; trả đủ → hết quá hạn.
#  dự báo dòng tiền có tiền lãi các kỳ (quá hạn + kỳ tới). L2 không khai ngày trả lãi: cả lãi đến hạn khi đáo hạn. L3 không khai lãi chậm trả → chỉ cảnh báo.

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state111.json")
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
    return json.loads(txt) if txt and txt[0] in "[{" else (txt if code >= 400 else None)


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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
WH = [None]




def loan(code, amount, late=None, pay_day=None):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": None, "account": "3411", "currency": "VND", "amount": amount, "interest_rate": 12,
         "overdue_rate": 12, "late_interest_rate": late, "start_date": "2026-01-10", "end_date": "2026-04-10", "opening_balance": 0,
         "repayment_method": "none", "term_months": 3, "payment_day": pay_day, "accrue_interest": True, "note": None, "is_active": True}
    return call("POST", "/loans", b)


def pk(date, debit, credit, amount, loan_id):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": date, "description": "Giai ngan", "currency": "VND", "exchange_rate": 1, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "loan_id": loan_id}]})


def sched(lid, d):
    return call("GET", f"/loans/{lid}/schedule?asOf={d}")


def repay(lid, d, principal, interest):
    return call("POST", f"/loans/{lid}/repay", {"date": d, "principal": principal, "interest": interest, "cash_account": "1111"})


def lv(month):
    r = call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": month})
    return r, {x.split("|")[0]: x.split("|")[1:] for x in sql(
        f"select (select code from loan_contracts where id = l.loan_id)||'|'||l.amount_vnd::bigint||'|'||l.description from voucher_lines l "
        f"where l.voucher_id = {r['voucher_id']}").splitlines()} if r.get("voucher_id") else {}


def i(amount, days, rate=12):
    return round(amount * rate / 100 * days / 365)


if step == "run":
    cid = call("POST", "/companies", {"code": "T111", "name": "Don vi thu lai cham tra khe uoc khong lich", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    l1 = loan("L1", 120_000_000, late=10, pay_day=25)["id"]
    l2 = loan("L2", 120_000_000, late=10)["id"]
    l3 = loan("L3", 60_000_000)["id"]
    st["loans"] = [l1, l2, l3]; save()
    for lid, amt in ((l1, 120_000_000), (l2, 120_000_000), (l3, 60_000_000)):
        pk("2026-01-10", "1111", "3411", amt, lid)
    k1 = i(120_000_000, 15)   # 10/01–24/01
    k2 = i(120_000_000, 31)   # 25/01–24/02

    # 25/01: kỳ trả lãi đầu đến hạn hôm nay, chưa quá hạn.
    s = sched(l1, "2026-01-25")
    check(s["overdue_interest"] == 0 and s["interest_due"] == k1, f"25/01: lãi kỳ 25/01 đến hạn {k1:,} ({s['interest_due']}), chưa quá hạn")
    # 31/01: chưa trả → quá hạn từ 26/01 (6 ngày), lãi chậm trả 10%/năm.
    s = sched(l1, "2026-01-31")
    late1 = round(k1 * 0.10 * 6 / 365)
    check(s["overdue_interest"] == k1 and s["overdue_interest_since"].startswith("2026-01-26") and s["overdue_interest_days"] == 6
          and s["month_late"] == late1 and any("trả lãi ngày 25 hằng tháng, kỳ cuối ngày đáo hạn" in w and "10%/năm" in w for w in s["warnings"]),
          f"31/01: tiền lãi quá hạn {k1:,} từ 26/01, lãi chậm trả {late1:,} ({s['month_late']}, {s['warnings']})")
    check(sched(l2, "2026-01-31")["overdue_interest"] == 0, "L2 (trả cả lãi khi đáo hạn): tháng 1 chưa có lãi đến hạn")

    # Trích lãi tháng 1: lãi trong hạn 22 ngày + lãi chậm trả trên tiền lãi (chỉ L1).
    r, L = lv(1)
    n22 = i(120_000_000, 22)
    check(L["L1"][0] == str(n22 + late1) and f"lãi chậm trả trên tiền lãi {late1:,}".replace(",", ".") in L["L1"][1]
          and L["L2"][0] == str(n22) and "chậm trả" not in L["L2"][1], f"LV tháng 01: L1 {n22:,} + {late1:,}, L2 {n22:,} ({L})")

    # 03/02 trả đủ lãi kỳ 1 → hết quá hạn; 28/02 kỳ 25/02 chưa trả → quá hạn 3 ngày.
    repay(l1, "2026-02-03", 0, k1)
    s = sched(l1, "2026-02-24")
    check(s["overdue_interest"] == 0 and not any("Tiền lãi đến hạn" in w for w in s["warnings"]), "24/02: đã trả lãi kỳ 1, hết quá hạn")
    s = sched(l1, "2026-02-28")
    late2 = round((k1 * 2 + k2 * 3) * 0.10 / 365)
    check(s["overdue_interest"] == k2 and s["overdue_interest_since"].startswith("2026-02-26") and abs(s["month_late"] - late2) <= 1,
          f"28/02: kỳ 25/02 quá hạn {k2:,}; lãi chậm trả tháng 2 (01–02/02 trên kỳ 1, 26–28/02 trên kỳ 2) ≈ {late2:,} ({s['month_late']})")

    # Trả bớt gốc 01/03 → kỳ 25/03 tính trên dư nợ thực tế (80 tr từ 01/03).
    repay(l1, "2026-03-01", 40_000_000, k2)
    s = sched(l1, "2026-03-25")
    k3 = i(120_000_000, 4) + i(80_000_000, 24)   # 25/02–28/02 trên 120 tr, 01/03–24/03 trên 80 tr
    check(abs(s["interest_due"] - k3) <= 1 and s["overdue_interest"] == 0, f"25/03: lãi kỳ 3 trên dư nợ thực tế ≈ {k3:,} ({s['interest_due']})")

    # Dự báo dòng tiền từ 26/03: L1 lãi kỳ 25/03 quá hạn + đáo hạn gốc 80 tr + lãi 16 ngày; L2 / L3 đáo hạn gốc + cả lãi 90 ngày.
    f = call("GET", "/reports/cash-forecast?unit=month&count=2&date=2026-03-26")
    docs = [x["doc"] for x in f["items"] if x["kind"] == "loan"]
    print("   dự báo:", docs)
    v = lambda x: f"{x:,}".replace(",", ".")
    want = [f"Khế ước L1 trả lãi 25/03 (quá hạn): lãi {v(round(s['interest_due']))}", f"Khế ước L1 đáo hạn: gốc 80.000.000 + lãi {v(i(80_000_000, 16))}",
            f"Khế ước L2 đáo hạn: gốc 120.000.000 + lãi {v(i(120_000_000, 90))}", f"Khế ước L3 đáo hạn: gốc 60.000.000 + lãi {v(i(60_000_000, 90))}"]
    check(sorted(docs) == sorted(want), f"dự báo dòng tiền có tiền lãi các kỳ của khế ước không có lịch ({want})")

    # L2: cả lãi 90 ngày đến hạn ngày đáo hạn 10/04; 20/04 chưa trả → quá hạn 10 ngày.
    k = i(120_000_000, 90)
    s = sched(l2, "2026-04-10")
    check(s["interest_due"] == k and s["overdue_interest"] == 0, f"L2 10/04: lãi đến hạn khi đáo hạn {k:,} ({s['interest_due']})")
    s = sched(l2, "2026-04-20")
    late = round(k * 0.10 * 10 / 365)
    check(s["overdue_interest"] == k and s["overdue_interest_days"] == 10 and s["month_late"] == late
          and any("trả cả lãi khi đáo hạn" in w for w in s["warnings"]), f"L2 20/04: quá hạn {k:,} 10 ngày, lãi chậm trả {late:,} ({s['month_late']}, {s['warnings']})")
    # L3 không khai lãi chậm trả: chỉ cảnh báo.
    s = sched(l3, "2026-04-20")
    check(s["overdue_interest"] == i(60_000_000, 90) and s["month_late"] == 0 and any("chưa khai lãi chậm trả" in w for w in s["warnings"]),
          f"L3 không khai lãi chậm trả: chỉ cảnh báo ({s['warnings']})")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from loan_contracts where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
