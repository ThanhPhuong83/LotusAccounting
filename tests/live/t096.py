import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-FORECAST-TAX (C4): dự báo dòng tiền có thuế các kỳ chưa phát sinh.
#  Đơn vị kê khai GTGT tháng, TNDN 20%. Tháng 09–10 có khấu trừ thuế (KT), tháng 11 quên khấu trừ, tháng 12 đang mở.
#  - GTGT còn nợ kỳ chưa khấu trừ: trừ thuế đầu vào TK 133 (tháng 11: 33 tr − 9 tr; tháng 12: 15 tr − phần đầu vào còn lại 4 tr).
#  - Ước tính GTGT tháng 12 / tháng 01 = bình quân tháng 09–11 (20 + 24 + 24) − số đã ghi nhận.
#  - TNCN: bình quân 2 / 3 / 4 tr; số nộp thừa 1 tr trừ vào kỳ ước tính đầu tiên.
#  - TNDN quý 3 chưa ghi nhận: lợi nhuận 100 tr × 20%; quý 4 = bình quân quý đã kết thúc. Ghi nhận TNDN quý 3 → dùng số ghi nhận.
#  - Tắt "thuế kỳ tới", chưa có kỳ nào kết thúc → cảnh báo, khoản định kỳ trùng nộp thuế → cảnh báo.

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state096.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def pk(date, lines, desc="Nghiep vu"):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": date, "posting_date": date, "description": desc, "currency": "VND",
                                      "exchange_rate": 1, "post": True,
                                      "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": desc} for d, c, a in lines]})


def paytax(kind, amount, date):
    return call("POST", "/tax/payments", {"kind": kind, "amount": amount, "date": date, "cash_account": "1111", "bank_account_id": None, "description": None})


def offset(month):
    r = call("POST", "/period-end/run", {"job": "vat-offset", "year": 2026, "month": month})
    return r.get("voucher_id")


def fc(date, count=3, **kw):
    q = "&".join([f"unit=month&count={count}&date={date}&includeOrders=false&includeLoans=false&includePayroll=false"]
                 + [f"{k}={str(v).lower()}" for k, v in kw.items()])
    return call("GET", f"/reports/cash-forecast?{q}")


def taxes(f, kind):
    return {i["doc"]: (i["amount"], i["date"][:10], i["overdue"]) for i in f["items"] if i["kind"] == kind}


if step == "run":
    cid = call("POST", "/companies", {"code": "T096", "name": "Don vi thu du bao thue ky toi", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("PUT", "/system/settings", {"vat_period": "M", "cit_rate": 20})
    pk("2026-01-01", [("1111", "4111", 2_000_000_000)], "Von gop")
    # Tháng 09: bán 300 tr + GTGT 30 tr, giá vốn 200 tr, mua GTGT đầu vào 10 tr, TNCN 2 tr; khấu trừ cuối tháng.
    pk("2026-09-10", [("1111", "5111", 300_000_000), ("1111", "33311", 30_000_000)], "Ban hang T9")
    pk("2026-09-12", [("632", "1111", 200_000_000), ("1331", "1111", 10_000_000)], "Mua hang T9")
    pk("2026-09-25", [("3341", "3335", 2_000_000)], "TNCN T9")

    # 15/09: tháng 01–08 chỉ có góp vốn (chưa phát sinh thuế) → chưa có lịch sử; GTGT tháng 09 đã có số → cảnh báo.
    # TNDN quý 3 đang mở đã qua 77 / 92 ngày → ước tính theo lợi nhuận đến ngày xem 100 tr quy ra cả quý × 20% = 23,896,104.
    f = fc("2026-09-15", 2)
    check(taxes(f, "taxe") == {"Thuế TNDN quý 3/2026 — ước tính theo lợi nhuận quý đến 15/09 (100.000.000, 77/92 ngày) quy ra cả quý × thuế suất 20%":
                                (23896104, "2026-10-30", False)} and any(w.startswith("Thuế GTGT: chưa có kỳ khai nào đã kết thúc có phát sinh") for w in f["warnings"])
          and not any(w.startswith("Thuế TNDN") or w.startswith("Thuế TNCN") for w in f["warnings"]), f"15/09: chưa có lịch sử → cảnh báo GTGT ({f['warnings']})")

    check(offset(9) is not None, "khấu trừ thuế GTGT tháng 09 (KT)")
    # Tháng 10.
    pk("2026-10-10", [("1111", "5111", 360_000_000), ("1111", "33311", 36_000_000)], "Ban hang T10")
    pk("2026-10-12", [("632", "1111", 250_000_000), ("1331", "1111", 12_000_000)], "Mua hang T10")
    paytax("vat", 20_000_000, "2026-10-20")
    paytax("pit", 2_000_000, "2026-10-20")
    pk("2026-10-25", [("3341", "3335", 3_000_000)], "TNCN T10")
    check(offset(10) is not None, "khấu trừ thuế GTGT tháng 10 (KT)")
    # Tháng 11: quên khấu trừ.
    pk("2026-11-10", [("1111", "5111", 330_000_000), ("1111", "33311", 33_000_000)], "Ban hang T11")
    pk("2026-11-12", [("632", "1111", 230_000_000), ("1331", "1111", 9_000_000)], "Mua hang T11")
    paytax("vat", 24_000_000, "2026-11-20")
    paytax("pit", 3_000_000, "2026-11-20")
    pk("2026-11-25", [("3341", "3335", 4_000_000)], "TNCN T11")
    # Tháng 12 (đến 09/12): bán 150 tr + 15 tr, mua đầu vào 4 tr; nộp TNCN tháng 11 thừa 1 tr.
    pk("2026-12-05", [("1111", "5111", 150_000_000), ("1111", "33311", 15_000_000)], "Ban hang T12")
    pk("2026-12-06", [("632", "1111", 100_000_000), ("1331", "1111", 4_000_000)], "Mua hang T12")
    paytax("pit", 5_000_000, "2026-12-05")

    # Màn theo dõi nộp thuế giữ số trên sổ (GTGT tháng 11 = 33 tr đầu ra, có cảnh báo chưa khấu trừ).
    s = call("GET", "/tax/payment-status?asOf=2026-12-09")
    rows = {(r["kind"], r["period"]): r for r in s["rows"]}
    check(rows[("vat", "Tháng 11/2026")]["unpaid"] == 33_000_000 and any("tháng 11/2026: chưa lập bút toán khấu trừ" in w for w in s["warnings"]),
          "theo dõi nộp thuế: GTGT tháng 11 còn 33.000.000 theo sổ + cảnh báo chưa khấu trừ")

    # 10/10: TNDN quý 3 đã kết thúc, chưa ghi nhận, hạn 30/10 → ước tính lợi nhuận 100 tr × 20%.
    f = fc("2026-10-10", 1)
    te = taxes(f, "taxe")
    print("   10/10 ước tính:", te)
    check(te == {"Thuế TNDN quý 3/2026 — ước tính theo lợi nhuận quý × thuế suất 20%": (20_000_000, "2026-10-30", False)},
          "10/10: TNDN quý 3 = 100.000.000 × 20% = 20.000.000, hạn 30/10; GTGT, TNCN kỳ đã kết thúc đủ số → không ước tính thêm")
    check(f["periods"][0]["tax_est_out"] == 20_000_000 and f["periods"][0]["tax_out"] == 20_000_000 + 2_000_000,
          f"10/10: dòng thuế ước tính 20.000.000, thuế đã ghi nhận còn nợ GTGT T9 20 tr + TNCN T9 2 tr ({f['periods'][0]['tax_out']})")

    # 09/12, 3 tháng (đến 28/02/2027).
    f = fc("2026-12-09")
    t, te = taxes(f, "tax"), taxes(f, "taxe")
    print("   09/12 còn nợ:", t)
    print("   09/12 ước tính:", te)
    check(t == {"Thuế GTGT tháng 11/2026 (đã trừ thuế đầu vào chưa khấu trừ 9.000.000)": (24_000_000, "2026-12-21", False),
                "Thuế GTGT tháng 12/2026 (đã trừ thuế đầu vào chưa khấu trừ 4.000.000)": (11_000_000, "2027-01-20", False)},
          "GTGT tháng 11 (quên khấu trừ) 33 − 9 = 24 tr, hạn 21/12; tháng 12 đang mở 15 − (13 − 9 đã dùng) = 11 tr; TNCN tháng 11 đã nộp đủ")
    check(te == {
        "Thuế GTGT tháng 12/2026 — ước tính theo bình quân tháng 09/2026 – tháng 11/2026, đã ghi nhận 11.000.000": (11_666_667, "2027-01-20", False),
        "Thuế GTGT tháng 01/2027 — ước tính theo bình quân tháng 09/2026 – tháng 11/2026": (22_666_667, "2027-02-22", False),
        "Thuế TNCN tháng 12/2026 — ước tính theo bình quân tháng 09/2026 – tháng 11/2026, trừ số đã nộp trước 1.000.000": (2_000_000, "2027-01-20", False),
        "Thuế TNCN tháng 01/2027 — ước tính theo bình quân tháng 09/2026 – tháng 11/2026": (3_000_000, "2027-02-22", False),
        "Thuế TNDN quý 4/2026 — ước tính theo lợi nhuận quý đến 09/12 (260.000.000, 70/92 ngày) quy ra cả quý × thuế suất 20%": (68342857, "2027-02-01", False)},
        "ước tính: GTGT bình quân (20 + 24 + 24) / 3 = 22.666.667 (tháng 12 trừ 11 tr đã ghi nhận), TNCN bình quân 3 tr (tháng 12 trừ 1 tr nộp thừa), "
        "TNDN quý 4 theo lợi nhuận quý 4 đến 09/12 quy ra cả quý, hạn 01/02/2027 (30/01 thứ Bảy); tháng 02 hạn 20/03 ngoài khoảng")
    p = f["periods"]
    check([x["tax_out"] for x in p] == [24_000_000, 11_000_000, 0] and [x["tax_est_out"] for x in p] == [0, 13_666_667, 25_666_667 + 68342857],
          f"theo kỳ: còn nợ 24 tr / 11 tr / 0; ước tính 0 / 13.666.667 / 25.666.667 + TNDN quý 4 ({[x['tax_est_out'] for x in p]})")
    check(all(x["net"] == x["ar_in"] + x["so_in"] + x["rec_in"] - x["ap_out"] - x["po_out"] - x["loan_out"] - x["tax_out"] - x["tax_est_out"]
                         - x["rec_out"] - x["pay_out"] for x in p) and p[1]["opening"] == p[0]["closing"], "tồn cuối kỳ trừ cả thuế ước tính")
    check(not any("chưa có kỳ khai nào" in w for w in f["warnings"]), "đủ lịch sử (bỏ tháng 01–08, quý 1–2 chưa phát sinh) → không cảnh báo")

    # Tắt ước tính: chỉ còn số đã ghi nhận; tắt thuế: không có thuế.
    f2 = fc("2026-12-09", includeTaxEstimates=False)
    check(not taxes(f2, "taxe") and sum(x["tax_est_out"] for x in f2["periods"]) == 0 and len(taxes(f2, "tax")) == 2
          and f2["periods"][2]["closing"] - f["periods"][2]["closing"] == 39_333_334 + 68342857, "tắt thuế kỳ tới: tồn cuối cao hơn đúng số ước tính")
    f3 = fc("2026-12-09", includeTaxes=False)
    check(not taxes(f3, "tax") and not taxes(f3, "taxe"), "tắt thuế: không có khoản thuế")

    # Khoản chi định kỳ giống nộp thuế → cảnh báo tính trùng.
    call("POST", "/cash-recurring", {"name": "Nộp thuế GTGT hằng tháng", "direction": "out", "amount": 20_000_000, "frequency": "monthly", "day_of_month": 20,
                                     "start_date": "2026-01-01", "end_date": None, "account": None, "note": None, "is_active": True})
    f = fc("2026-12-09")
    check(any("Nộp thuế GTGT hằng tháng" in w and "không tính trùng" in w for w in f["warnings"]), "khoản định kỳ nộp thuế → cảnh báo tính trùng")
    check(not any("hằng tháng" in w for w in fc("2026-12-09", includeTaxEstimates=False)["warnings"]), "tắt thuế kỳ tới → không cảnh báo")

    # Ghi nhận TNDN tạm tính quý 3 18 tr → dùng số ghi nhận thay cho ước tính theo lợi nhuận.
    pk("2026-09-30", [("8211", "3334", 18_000_000)], "TNDN tam tinh quy 3")
    f = fc("2026-10-10", 1)
    check(not taxes(f, "taxe") and taxes(f, "tax").get("Thuế TNDN quý 3/2026") == (18_000_000, "2026-10-30", False),
          "10/10: TNDN quý 3 đã ghi nhận 18 tr → khoản còn nợ, không ước tính")
    f = fc("2026-12-09")
    t, te = taxes(f, "tax"), taxes(f, "taxe")
    q4doc = "Thuế TNDN quý 4/2026 — ước tính theo lợi nhuận quý đến 09/12 (260.000.000, 70/92 ngày) quy ra cả quý × thuế suất 20%"
    check(t.get("Thuế TNDN quý 3/2026") == (18_000_000, "2026-10-30", True) and te.get(q4doc) == (68342857, "2027-02-01", False),
          "09/12: TNDN quý 3 quá hạn 18 tr; quý 4 vẫn theo lợi nhuận quý 4 đến ngày xem")
    # Xem 20/10 (quý 4 mới qua 20 ngày < 30): quý 4 vẫn lấy theo số quý 3 đã ghi nhận.
    te = taxes(fc("2026-10-20", 5), "taxe")
    check(te.get("Thuế TNDN quý 4/2026 — ước tính theo số quý 3/2026") == (18_000_000, "2027-02-01", False), f"20/10: quý 4 mới 20 ngày → theo số quý 3 ({te})")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from cash_recurring where company_id = {cid}; delete from company_settings where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
