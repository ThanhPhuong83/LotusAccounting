import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (243): loại thuế, kỳ tính thuế của tiền nộp thuế — thuế nhà thầu tách khỏi thuế của đơn vị (TK 33311 / 3334), hạn nộp theo tuỳ chọn, nộp đúng kỳ, ghi bổ sung cho chứng từ
# đã lập (kể cả kỳ khoá), khấu trừ GTGT không bù trừ thuế nhà thầu, quyết toán TNDN chỉ tiêu E, chặn vượt số nộp.
# Chạy: python -I tests/live/t298.py run | clean (run để lại dữ liệu cho ui/erp-305-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state298.json")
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
    cid = call("POST", "/companies", {"code": "T298", "name": "Don vi thu loai thue ky thue", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    nt = call("POST", "/partners", {"code": "NT1", "name": "Nha thau nuoc ngoai", "tax_code": None, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    vch("PT", "2026-01-02", [{"debit_account": "1111", "credit_account": "4111", "amount": 900000000}])
    # Tháng 8: thuế đầu ra 30 tr, đầu vào 20 tr; thuế nhà thầu GTGT + TNDN ngày 05/08
    vch("PT", "2026-08-03", [{"debit_account": "1111", "credit_account": "5113", "amount": 300000000},
                             {"debit_account": "1111", "credit_account": "33311", "amount": 30000000, "vat_rate": 10, "vat_base": 300000000}])
    vch("PC", "2026-08-04", [{"debit_account": "1331", "credit_account": "1111", "amount": 20000000, "vat_rate": 10, "vat_base": 200000000}])
    btype = call("GET", "/contractor-taxes/types")[0]["code"]
    call("POST", "/contractor-taxes", {"date": "2026-08-05", "partner_id": nt, "contract_no": "HD1", "description": None, "business_type": btype, "method": "gross", "amount": 100000000,
                                       "vat_rate": 5, "cit_rate": 5, "expense_account": "6427", "deduct_vat": False})
    rows, summ, _ = status("2026-08-31")
    V, C = rows[("contractor_vat", "Phát sinh 05/08/2026")], rows[("contractor_cit", "Phát sinh 05/08/2026")]
    check((float(V["amount"]), V["due"][:10], float(C["amount"])) == (5000000, "2026-08-17", 4750000), f"thuế nhà thầu dòng riêng, hạn ngày thứ 10 = 15/08 thứ bảy → 17/08 ({V['amount']}, {V['due']}, {C['amount']})")
    check(float(rows[("vat", "Tháng 08/2026")]["amount"]) == 30000000 and ("cit", "Quý 3/2026") not in rows, "thuế GTGT, TNDN của đơn vị không gồm nhà thầu")
    check(float(summ["vat"]["ledger_balance"]) == 30000000 and float(summ["contractor_vat"]["ledger_balance"]) == 5000000, "số dư sổ cái tách hai phần")
    settings(contractor_tax_period="M")
    rows, _, _ = status("2026-08-31")
    check(rows[("contractor_vat", "Tháng 08/2026")]["due"][:10] == "2026-09-21", "khai theo tháng: hạn 20/09 chủ nhật → 21/09")
    call("PUT", "/system/settings", {**call("GET", "/system/settings"), "attachment_quota_mb": 0, "contractor_tax_period": "X"}, expect=400)
    settings(contractor_tax_period="D")

    # ---- Khấu trừ GTGT: không bù trừ phần nhà thầu chưa nộp
    p = offset(8)
    check(float(p["total"]) == 20000000 and any("5.000.000" in n and "nhà thầu" in n for n in p["notes"]) and any("10.000.000" in n for n in p["notes"]), f"khấu trừ 20 tr, đơn vị còn nộp 10 tr, để riêng 5 tr ({p['notes']})")
    # Đầu vào lớn hơn đầu ra: chỉ khấu trừ tối đa 30 tr (không phải 35 tr)
    big = vch("PC", "2026-08-06", [{"debit_account": "1331", "credit_account": "1111", "amount": 40000000, "vat_rate": 10, "vat_base": 400000000}])
    check(float(offset(8)["total"]) == 30000000, "đầu vào 60 tr: khấu trừ 30 tr, không đụng 5 tr của nhà thầu")
    call("DELETE", f"/vouchers/{big}")

    # ---- Nộp thuế nhà thầu bằng phiếu chi lập ở màn khác: chưa ghi loại → cảnh báo; ghi → tách đúng
    pc = vch("PC", "2026-08-20", [{"debit_account": "33311", "credit_account": "1111", "amount": 5000000}, {"debit_account": "3334", "credit_account": "1111", "amount": 4750000}])
    rows, summ, w = status("2026-08-31")
    check(float(rows[("contractor_vat", "Phát sinh 05/08/2026")]["unpaid"]) == 5000000 and sum("nhà thầu" in x and "chưa ghi loại thuế" in x for x in w) == 2, "chưa ghi loại thuế: nhà thầu còn nợ, có cảnh báo")
    v = [x for x in call("GET", "/tax/payment-vouchers?from=2026-08-01&to=2026-08-31") if x["id"] == pc][0]
    check(float(v["amount"]) == 9750000 and float(v["unallocated"]) == 9750000 and v["items"] == [], "danh sách chứng từ nộp thuế: chưa ghi")
    alloc(pc, [("contractor_vat", "D", "2026-08-05", 5000001)], expect=400)
    alloc(pc, [("contractor_vat", "Q", "2026-09-30", 5000000)], expect=400)
    alloc(pc, [("contractor_vat", "D", None, 5000000)], expect=400)
    alloc(pc, [("pit", "M", "2026-08-31", 100)], expect=400)
    alloc(pc, [("vat", "M", "2026-08-30", 100)], expect=400)
    call("POST", "/periods/2026/8/lock", {}, expect=(200, 400, 404, 405))
    alloc(pc, [("contractor_vat", "D", "2026-08-05", 5000000), ("contractor_cit", "D", "2026-08-05", 4750000)])
    rows, summ, w = status("2026-08-31")
    V = rows[("contractor_vat", "Phát sinh 05/08/2026")]
    check(float(V["unpaid"]) == 0 and V["late_days"] == 2 and float(V["interest"]) == 3000, f"đã ghi: nhà thầu nộp đủ, chậm 2 ngày, 3.000 ({V['late_days']}, {V['interest']})")
    check(float(rows[("vat", "Tháng 08/2026")]["unpaid"]) == 30000000 and float(summ["cit"]["advance"]) == 0 and not any("nhà thầu" in x for x in w), "thuế của đơn vị không bị trừ nhầm, hết cảnh báo")
    sql(f"delete from fiscal_periods where company_id = {cid}")
    p = offset(8)
    check(float(p["total"]) == 20000000 and not any("nhà thầu" in n for n in p["notes"]), "đã nộp nhà thầu: khấu trừ vẫn 20 tr, hết ghi chú")
    vch("PC", "2026-08-20", [{"debit_account": "33311", "credit_account": "1111", "amount": 4000000}, {"debit_account": "3334", "credit_account": "1111", "amount": 4750000}], vid=pc, expect=400)
    vch("PC", "2026-08-20", [{"debit_account": "33311", "credit_account": "1111", "amount": 5000000}, {"debit_account": "3334", "credit_account": "1111", "amount": 4750000}], vid=pc)
    check(sql(f"select count(*) from tax_payment_allocations where voucher_id = {pc}") == "2", "sửa chứng từ giữ loại thuế, kỳ")
    call("POST", "/period-end/run", {"job": "vat-offset", "year": 2026, "month": 8})

    # ---- Nộp đúng kỳ đã chọn
    vch("PT", "2026-09-03", [{"debit_account": "1111", "credit_account": "33311", "amount": 7000000, "vat_rate": 10, "vat_base": 70000000}])
    per = {x["key"]: x for x in call("GET", "/tax/payment-periods?kind=vat")}
    check(float(per["M:2026-08-31"]["unpaid"]) == 10000000 and "M:2026-12-31" in per and float(per["M:2026-09-30"]["unpaid"]) == 7000000, "danh sách kỳ kèm số còn nợ")
    pv = pay("vat", 7000000, "2026-10-05", "M", "2026-09-30")
    rows, _, _ = status("2026-10-10")
    check(float(rows[("vat", "Tháng 09/2026")]["unpaid"]) == 0 and float(rows[("vat", "Tháng 08/2026")]["unpaid"]) == 10000000, "nộp tháng 9 trước tháng 8: trừ đúng kỳ ghi")
    call("DELETE", f"/vouchers/{pv}")
    check(sql(f"select count(*) from tax_payment_allocations where voucher_id = {pv}") == "0", "xoá chứng từ: bỏ phần đã ghi")
    pay("vat", 1000000, "2026-10-05", "Y", "2026-12-31", expect=400)
    pay("vat", 12000000, "2026-10-06")
    rows, _, _ = status("2026-10-10")
    check(float(rows[("vat", "Tháng 08/2026")]["unpaid"]) == 10000000 and float(rows[("vat", "Tháng 09/2026")]["unpaid"]) == 7000000, "nộp từ 01/07/2026 không ghi kỳ: không tự trừ")
    # Huỷ chứng từ nộp bằng bút toán huỷ: phần đã ghi không còn tính
    x = pay("contractor_cit", 100000, "2026-10-07", "D", "2026-08-05")
    call("POST", f"/vouchers/{x}/reverse", {"date": "2026-10-08", "description": "Huy"})
    _, summ, _ = status("2026-10-10")
    check(float(summ["contractor_cit"]["paid"]) == 4750000 and float(summ["contractor_cit"]["advance"]) == 0, "chứng từ nộp đã huỷ: không tính")

    # ---- Quyết toán TNDN chỉ tiêu E
    E = lambda y: (lambda a: ({l["code"]: l["value"] for l in a["lines"]}["E1"], a["warnings"]))(call("GET", f"/tax/cit-annual?year={y}"))
    q1 = pay("cit", 11000000, "2026-04-20", "Q", "2026-03-31")
    q3 = vch("PC", "2026-10-25", [{"debit_account": "3334", "credit_account": "1111", "amount": 13000000}])
    old = pay("cit", 5000000, "2026-03-25", "Y", "2025-12-31")
    v, w = E(2026)
    check(float(v) == 24000000 and any("13.000.000" in x and "chưa ghi kỳ" in x for x in w), f"E 2026 = quý 1 11 tr + chưa ghi kỳ 13 tr; bỏ quyết toán 2025 5 tr, nhà thầu 4,75 tr ({v}, {w})")
    alloc(q3, [("cit", "Q", "2026-09-30", 13000000)])
    v, w = E(2026)
    check(float(v) == 24000000 and not any("chưa ghi kỳ" in x for x in w), "ghi kỳ: E không đổi, hết cảnh báo")
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_no": None, "voucher_date": "2027-01-02", "posting_date": "2027-01-02", "partner_id": None, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": "x", "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
         "lines": [{"debit_account": "1111", "credit_account": "4111", "amount": 1000, "description": None, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None}]})
    late = pay("cit", 9000000, "2027-02-15", "Q", "2026-12-31")
    v, w = E(2026)
    check(float(v) == 24000000 and any("9.000.000" in x and "sau hạn" in x for x in w), "quý 4/2026 nộp 15/02/2027: cảnh báo nộp sau hạn, không vào E 2026")
    check(float(E(2027)[0]) == 0, "E 2027 không lấy tiền quý 4/2026 nộp muộn")
    call("DELETE", f"/vouchers/{late}")
    f = call("GET", "/cash/forecast?asOf=2026-08-10&periods=3&unit=month", expect=(200, 400, 404))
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
