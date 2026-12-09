import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-GAPS A4: lãi chậm trả trên tiền lãi khế ước vay (≤ 10%/năm).
#  L1 lịch ngân hàng 3 kỳ, lãi chậm trả 10%: trả gốc đúng hạn, trả lãi kỳ 1 chậm / thiếu → tiền lãi quá hạn, lãi chậm trả trên màn lịch, trích lãi cuối tháng
#  cộng lãi chậm trả, dự báo dòng tiền có tiền lãi quá hạn; trả đủ → hết quá hạn. L2 không khai lãi chậm trả → chỉ cảnh báo.

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state093.json")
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




def loan(code, amount, late=None, expect=200):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": None, "account": "3411", "currency": "VND", "amount": amount, "interest_rate": 12,
         "overdue_rate": 12, "late_interest_rate": late, "start_date": "2026-01-01", "end_date": "2026-04-01", "opening_balance": 0,
         "repayment_method": "none", "term_months": 3, "payment_day": 1, "accrue_interest": True, "note": None, "is_active": True}
    return call("POST", "/loans", b, expect=expect)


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


if step == "run":
    cid = call("POST", "/companies", {"code": "T093", "name": "Don vi thu lai cham tra tren tien lai", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)

    # Danh mục: lãi chậm trả trên tiền lãi tối đa 10%/năm.
    loan("X1", 1_000_000, late=10.5, expect=400)
    loan("X2", 1_000_000, late=-1, expect=400)
    loan("X3", 1_000_000, late=9.12345, expect=400)
    l1 = loan("L1", 120_000_000, late=10)["id"]
    l2 = loan("L2", 60_000_000)["id"]
    st["loans"] = [l1, l2]; save()
    check(float(next(x for x in call("GET", "/loans") if x["id"] == l1)["late_interest_rate"]) == 10, "khế ước L1 lãi chậm trả 10%/năm")
    call("PUT", f"/loans/{l1}/schedule-rows", {"rows": [
        {"due_date": "2026-02-01", "principal": 40_000_000, "interest": 1_200_000, "note": None},
        {"due_date": "2026-03-01", "principal": 40_000_000, "interest": 800_000, "note": None},
        {"due_date": "2026-04-01", "principal": 40_000_000, "interest": 400_000, "note": None}]})
    call("PUT", f"/loans/{l2}/schedule-rows", {"rows": [{"due_date": "2026-02-01", "principal": 60_000_000, "interest": 600_000, "note": None}]})
    pk("2026-01-01", "1111", "3411", 120_000_000, l1)
    pk("2026-01-01", "1111", "3411", 60_000_000, l2)

    # Tháng 1: trích lãi bình thường (chưa đến hạn).
    r, L = lv(1)
    check(L["L1"][0] == "1223014" and L["L2"][0] == "611507" and "chậm trả" not in L["L1"][1], f"LV tháng 01: L1 1.223.014, L2 611.507 ({L})")
    s = sched(l1, "2026-01-31")
    check(s["overdue_interest"] == 0 and s["month_late"] == 0 and [x["status"] for x in s["rows"]] == ["upcoming"] * 3
          and [x["interest_left"] for x in s["rows"]] == [1_200_000, 800_000, 400_000], f"31/01: chưa quá hạn, kỳ nào cũng chưa đến hạn ({[x['status'] for x in s['rows']]})")

    # 01/02: trả gốc kỳ 1 đúng hạn nhưng chưa trả lãi; 10/02 trả 700.000 lãi.
    repay(l1, "2026-02-01", 40_000_000, 0)
    repay(l2, "2026-02-01", 60_000_000, 0)
    s = sched(l1, "2026-02-01")
    check(s["overdue_interest"] == 0 and s["interest_due"] == 1_200_000 and s["rows"][0]["status"] == "partial",
          f"01/02 (ngày đến hạn): chưa quá hạn, lãi đến hạn phải trả 1.200.000 ({s['interest_due']}, {s['rows'][0]['status']})")
    s = sched(l1, "2026-02-09")
    check(s["overdue_interest"] == 1_200_000 and s["overdue_interest_since"].startswith("2026-02-02") and s["overdue_interest_days"] == 8
          and s["month_late"] == 2_630 and s["rows"][0]["status"] == "overdue" and s["rows"][0]["principal_left"] == 0
          and any("Tiền lãi đến hạn theo lịch chưa trả" in w and "10%/năm" in w for w in s["warnings"]),
          f"09/02: tiền lãi quá hạn 1.200.000 từ 02/02 (8 ngày), lãi chậm trả 1,2 tr × 8 × 10% / 365 = 2.630 ({s['month_late']}, {s['warnings']})")
    repay(l1, "2026-02-10", 0, 700_000)
    s = sched(l1, "2026-02-28")
    check(s["overdue_interest"] == 500_000 and s["overdue_interest_days"] == 27 and s["month_late"] == 5_233 and s["month_interest"] == 736_438
          and s["rows"][0]["interest_left"] == 500_000 and s["rows"][0]["status"] == "overdue",
          f"28/02: còn 500.000 quá hạn; lãi chậm trả (8 × 1,2 tr + 19 × 0,5 tr) × 10% / 365 = 5.233; lãi trong hạn 80 tr × 28 ngày = 736.438 ({s['month_late']})")
    s2 = sched(l2, "2026-02-28")
    check(s2["overdue_interest"] == 600_000 and s2["month_late"] == 0 and s2["loan"]["late_interest_rate"] is None
          and any("chưa khai lãi chậm trả" in w for w in s2["warnings"]), f"L2 không khai lãi chậm trả: chỉ cảnh báo ({s2['warnings']})")

    # Dự báo dòng tiền từ 20/02: kỳ 1 quá hạn còn tiền lãi 500.000 (gốc đã trả), L2 còn lãi 600.000.
    f = call("GET", "/reports/cash-forecast?unit=month&count=2&date=2026-02-20")
    docs = [i["doc"] for i in f["items"] if i["kind"] == "loan"]
    print("   dự báo:", docs)
    check("Khế ước L1 kỳ 1 (quá hạn): lãi 500.000" in docs and "Khế ước L2 kỳ 1 (quá hạn): lãi 600.000" in docs
          and "Khế ước L1 kỳ 2: gốc 40.000.000 + lãi 800.000" in docs, "dự báo dòng tiền có tiền lãi quá hạn chưa trả")

    # Trích lãi tháng 2: L1 = lãi trong hạn 736.438 + lãi chậm trả 5.233; L2 hết dư nợ, không khai lãi chậm trả → không trích.
    r, L = lv(2)
    check(L.get("L1", [""])[0] == "741671" and "lãi chậm trả trên tiền lãi 5.233" in L["L1"][1] and "L2" not in L
          and any("lãi chậm trả" in n for n in r["notes"]), f"LV tháng 02: L1 741.671 gồm lãi chậm trả 5.233 ({L}, {r['notes'][:1]})")

    # 01/03: trả gốc kỳ 2 + 1.300.000 lãi (500.000 kỳ 1 + 800.000 kỳ 2) → hết quá hạn.
    rp = repay(l1, "2026-03-01", 40_000_000, 1_300_000)
    g = sql(f"select string_agg(account||':'||(debit - credit)::bigint, ' ' order by account) from ledger_entries where voucher_id = {rp['id']} and debit > 0")
    check(g == "335:1264685 3411:40000000 635:35315", f"phiếu chi: Nợ 335 phần đã trích 1.264.685, Nợ 635 35.315 ({g})")
    s = sched(l1, "2026-03-31")
    check(s["overdue_interest"] == 0 and s["month_late"] == 0 and [x["status"] for x in s["rows"]] == ["paid", "paid", "upcoming"]
          and not any("Tiền lãi đến hạn" in w for w in s["warnings"]), f"31/03: hết quá hạn, kỳ 1–2 đã trả ({[x['status'] for x in s['rows']]})")
    check(sched(l1, "2026-04-01")["interest_due"] == 400_000, "01/04: lãi kỳ 3 đến hạn hôm nay 400.000 (gợi ý khi trả nợ)")
    r, L = lv(3)
    check(L["L1"][0] == "372356" and "chậm trả" not in L["L1"][1], f"LV tháng 03: 407.671 − 35.315 đã ghi 635 = 372.356, không còn lãi chậm trả ({L})")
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
