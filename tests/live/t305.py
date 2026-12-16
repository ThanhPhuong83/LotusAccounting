import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (phần 3 TODO 16/12): tiền nộp thuế từ 01/07/2026 chưa ghi kỳ thì để riêng, không tự trừ; gợi ý ghi kỳ theo hạn sớm nhất rồi ghi một lần; trước 01/07/2026 vẫn tự trừ;
# huỷ chứng từ nộp, trả lại hàng bán bằng tiền không thành tiền nộp thuế; dự báo dòng tiền không tính trùng.
# Chạy: python -I tests/live/t305.py run | clean (run để lại dữ liệu cho ui/erp-311-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state305.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vch(t, date, lines, bank=None, vid=None, expect=200):
    r = call("PUT" if vid else "POST", f"/vouchers/{vid}" if vid else "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
             "partner_name": None, "partner_address": None, "contact_person": None, "description": t + " " + date, "currency": None, "exchange_rate": None, "bank_account_id": bank,
             "header_account": None, "attachments_count": 0, "post": True,
             "lines": [{"description": None, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None, **l} for l in lines]}, expect=expect)
    return (r or {}).get("id")


def status(asof="2026-12-31"):
    r = call("GET", f"/tax/payment-status?asOf={asof}")
    return {(x["kind"], x["period"]): x for x in r["rows"]}, {x["kind"]: x for x in r["summary"]}, r["warnings"]


def alloc(vid, items, expect=200):
    return call("PUT", f"/tax/payment-vouchers/{vid}/allocations", {"items": [{"kind": k, "period_type": t, "period_end": e, "amount": a} for k, t, e, a in items]}, expect=expect)


def pay(kind, amount, date, t=None, e=None, expect=200):
    return (call("POST", "/tax/payments", {"kind": kind, "amount": amount, "date": date, "cash_account": "1111", "bank_account_id": None, "description": None, "period_type": t, "period_end": e},
                 expect=expect) or {}).get("id")


def settings(**k):
    s = call("GET", "/system/settings")
    return call("PUT", "/system/settings", {**s, "attachment_quota_mb": s["attachment_quota_mb"] or 0, **k})


def offset(m):
    return call("GET", f"/period-end/preview?job=vat-offset&year=2026&month={m}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T305", "name": "Don vi thu nop thue chua ghi ky", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    f = float
    out = lambda d, a: vch("PT", d, [{"debit_account": "1111", "credit_account": "33311", "amount": a, "vat_rate": 10, "vat_base": a * 10}])
    tien = lambda d, tk, a: vch("PC", d, [{"debit_account": tk, "credit_account": "1111", "amount": a}])
    vch("PT", "2026-01-02", [{"debit_account": "1111", "credit_account": "4111", "amount": 900000000}])

    # ---- Trước 01/07/2026: tự trừ kỳ hạn sớm nhất như cũ
    out("2026-04-10", 10000000); out("2026-05-10", 8000000)
    tien("2026-06-18", "33311", 13000000)
    rows, summ, w = status("2026-06-30")
    check((f(rows[("vat", "Tháng 04/2026")]["unpaid"]), f(rows[("vat", "Tháng 05/2026")]["unpaid"]), f(summ["vat"]["unassigned"])) == (0, 5000000, 0), "nộp 18/06 không ghi kỳ: tự trừ tháng 4 rồi tháng 5")

    # ---- Từ 01/07/2026: để riêng
    p1 = tien("2026-07-01", "33311", 5000000)
    rows, summ, w = status("2026-07-10")
    check((f(rows[("vat", "Tháng 05/2026")]["unpaid"]), f(summ["vat"]["unassigned"]), f(summ["vat"]["advance"])) == (5000000, 5000000, 0), "nộp 01/07 chưa ghi kỳ: tháng 5 còn nợ 5 tr, chưa ghi kỳ 5 tr")
    check(f(summ["vat"]["ledger_balance"]) == 0, "số dư sổ cái vẫn 0")
    check(any("5.000.000" in x and "chưa ghi kỳ" in x and "cao hơn thực tế" in x for x in w), f"có cảnh báo {w}")
    out("2026-07-15", 20000000); out("2026-08-15", 6000000)
    p2 = pay("vat", 22000000, "2026-08-20")                      # ghi loại thuế, chưa ghi kỳ
    p3 = pay("vat", 1000000, "2026-09-15", "M", "2026-08-31")    # ghi kỳ tháng 8
    rows, summ, _ = status("2026-09-30")
    check((f(rows[("vat", "Tháng 07/2026")]["unpaid"]), f(rows[("vat", "Tháng 08/2026")]["unpaid"]), f(summ["vat"]["unassigned"])) == (20000000, 5000000, 27000000), "ghi kỳ thì trừ đúng kỳ; chưa ghi kỳ 27 tr")

    # ---- Phí, tiền chậm nộp: vẫn trừ theo ngày phát sinh
    call("POST", "/tax/late-interest", {"kind": "vat", "amount": 300000, "date": "2026-09-16", "description": None})
    tien("2026-09-17", "3339", 300000)
    _, summ, _ = status("2026-09-30")
    check((f(summ["other"]["unpaid"]), f(summ["other"]["unassigned"])) == (0, 0), "tiền chậm nộp: nộp không ghi kỳ vẫn trừ")

    # ---- Huỷ chứng từ nộp: không thành nghĩa vụ mới, không còn chờ ghi kỳ
    x = tien("2026-09-18", "33311", 4000000)
    call("POST", f"/vouchers/{x}/reverse", {"date": "2026-09-19", "description": "Huy"})
    rows, summ, _ = status("2026-09-30")
    check(("vat", "Tháng 09/2026") not in rows and f(summ["vat"]["unassigned"]) == 27000000 and f(summ["vat"]["ledger_balance"]) == 3000000, f"chứng từ nộp đã huỷ: không tính cả hai ({summ['vat']})")
    _, summ, _ = status("2026-09-18")
    check(f(summ["vat"]["unassigned"]) == 31000000, "xem trước ngày huỷ: vẫn tính là đã nộp")

    # ---- Huỷ phiếu thu bán lẻ (Nợ tiền / Có 33311): bút toán huỷ giảm số phải nộp, không phải tiền nộp thuế
    y = out("2026-09-20", 700000)
    call("POST", f"/vouchers/{y}/reverse", {"date": "2026-09-21", "description": "Huy"})
    rows, summ, _ = status("2026-09-30")
    check(("vat", "Tháng 09/2026") not in rows and f(summ["vat"]["unassigned"]) == 27000000, "huỷ phiếu thu: số phải nộp tháng 9 về 0, không thành tiền nộp")

    # ---- Dự báo dòng tiền: tiền đã nộp chưa ghi kỳ trừ vào số còn nợ
    fc = lambda: call("GET", "/reports/cash-forecast?unit=month&count=2&date=2026-09-30&includeOrders=false&includeLoans=false&includeRecurring=false&includePayroll=false&includeTaxEstimates=false")
    d = fc()
    tax = [i for i in d["items"] if i["kind"] == "tax"]
    check(sum(f(i["amount"]) for i in tax) == 3000000 and any("chưa ghi kỳ" in x for x in d["warnings"]), f"còn nợ 30 tr, đã nộp chưa ghi kỳ 27 tr: dự báo chi 3 tr ({[(i['doc'], i['amount']) for i in tax] if tax and 'doc' in tax[0] else tax})")

    # ---- Gợi ý ghi kỳ
    s = call("GET", "/tax/payment-suggestions?asOf=2026-09-30")
    got = [(a["id"], l["period"], f(l["amount"])) for a in s for l in a["lines"]]
    check(got == [(p1, "Tháng 05/2026", 5000000), (p2, "Tháng 07/2026", 20000000), (p2, "Tháng 08/2026", 2000000)], f"gợi ý hạn sớm nhất trước ({got})")
    check(all(not a["contractor"] for a in s) and [len(a["items"]) for a in s] == [1, 2], "không còn thuế nhà thầu: không cần soát riêng")
    btype = call("GET", "/contractor-taxes/types")[0]["code"]
    nt = call("POST", "/partners", {"code": "NT1", "name": "Nha thau", "tax_code": None, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    c = call("POST", "/contractor-taxes", {"date": "2026-08-05", "partner_id": nt, "contract_no": "HD1", "description": None, "business_type": btype, "method": "gross", "amount": 100000000,
                                           "vat_rate": 5, "cit_rate": 5, "expense_account": "6427", "deduct_vat": False})
    s2 = {a["id"]: a["contractor"] for a in call("GET", "/tax/payment-suggestions?asOf=2026-09-30")}
    check(s2 == {p1: True, p2: False}, f"còn thuế nhà thầu: chứng từ chưa ghi loại thuế phải soát, đã ghi loại thì không ({s2})")
    call("POST", "/tax/payment-vouchers/allocations", {"vouchers": []}, expect=400)
    call("POST", "/tax/payment-vouchers/allocations", {"vouchers": [{"id": p1, "items": [{"kind": "vat", "period_type": "M", "period_end": "2026-05-31", "amount": 5000000}]},
                                                                    {"id": p2, "items": [{"kind": "vat", "period_type": "M", "period_end": "2026-07-31", "amount": 99000000}]}]}, expect=400)
    check(sql(f"select count(*) from tax_payment_allocations where voucher_id = {p1}") == "0", "một chứng từ sai: không ghi chứng từ nào")
    if len(sys.argv) < 3:
        call("POST", "/tax/payment-vouchers/allocations", {"vouchers": [{"id": a["id"], "items": a["items"]} for a in s]})
        rows, summ, w = status("2026-09-30")
        check((f(rows[("vat", "Tháng 05/2026")]["unpaid"]), f(rows[("vat", "Tháng 07/2026")]["unpaid"]), f(rows[("vat", "Tháng 08/2026")]["unpaid"]), f(summ["vat"]["unassigned"])) == (0, 0, 3000000, 0), "ghi kỳ theo gợi ý: hết chờ, tháng 8 còn 3 tr")
        check(not any("chưa ghi kỳ" in x for x in w) and sum(f(i["amount"]) for i in fc()["items"] if i["kind"] == "tax" and i["doc"].startswith("Thuế GTGT tháng")) == 3000000, "hết cảnh báo, dự báo vẫn chi 3 tr")
        check(call("GET", "/tax/payment-suggestions?asOf=2026-09-30") == [], "không còn gì để gợi ý")
        check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'tax-period'") == "2", "có nhật ký từng chứng từ")
    per = {z["key"]: z for z in call("GET", "/tax/payment-periods?kind=vat")}
    check(per["M:2026-08-31"]["due"][:10] == "2026-09-21", "danh sách kỳ có hạn nộp")
    lp = call("GET", "/legal/params")
    lp = [z for z in (lp if isinstance(lp, list) else lp["items"] if "items" in lp else lp["params"]) if z["code"] == "tax.no_auto_allocation_from"]
    check(len(lp) == 1, "có ở Tham số theo văn bản pháp luật")
    print("TẤT CẢ OK — cid", cid)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        for q in (f"delete from period_jobs where company_id = {cid}; delete from contractor_taxes where company_id = {cid}; update vouchers set reversal_of = null where company_id = {cid}; delete from vouchers where company_id = {cid}",
                  f"delete from fiscal_periods where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
