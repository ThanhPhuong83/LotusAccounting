import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (244): tờ khai 01/GTGT — phân bổ thuế đầu vào dùng chung, hàng không chịu thuế, không phải kê khai [32a]; bút toán phần không khấu trừ; điều chỉnh [37] / [38] từ tờ khai
# bổ sung không tính trùng [22]; [39a] [40b] [42] [32b] [34a]; đối chiếu, khấu trừ cuối kỳ, bút toán huỷ.
# Chạy: python -I tests/live/t299.py run | clean (run để lại dữ liệu cho ui/erp-306-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state299.json")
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


def tv(t, date, net, rate, inv):
    sale = t == "HD"
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": st["kh" if sale else "ncc"], "partner_name": None,
             "partner_address": None, "contact_person": None, "description": t, "header_account": "131" if sale else "331", "invoice_series": "C26TAA", "invoice_no": inv, "invoice_date": date,
             "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
             "lines": [{"item_id": st["dv"], "quantity": 1, "unit_price": net, "vat_rate": rate, "account": None if sale else "6427"}]})["id"]


def ret(f, t):
    return call("GET", f"/tax/vat-return?from={f}&to={t}")


def use(side, u, *rows, expect=200):
    return call("PUT", "/tax/vat-uses", {"side": side, "use": u, "rows": [{"voucher_id": v, "invoice_no": n} for v, n in rows]}, expect=expect)


def adj(f, t, code, amount, reason="Thu", src=None, expect=200):
    return (call("POST", "/tax/vat-adjustments", {"from": f, "to": t, "code": code, "amount": amount, "reason": reason, "document_no": None, "source_filing_id": src}, expect=expect) or {}).get("id")


def book(f, t, lines, expect=200):
    return call("POST", "/tax/vat-nondeductible", {"from": f, "to": t, "lines": [{"debit_account": d, "credit_account": c, "amount": a} for d, c, a in lines]}, expect=expect)


def filing(m, file_at=None):
    i = call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "M", "year": 2026, "period": m})["id"]
    if file_at:
        call("POST", f"/tax-filings/{i}/file", {"filed_at": file_at, "transaction_no": None, "note": None})
    return i


A = ("2026-07-01", "2026-07-31")
if step == "run":
    cid = call("POST", "/companies", {"code": "T299", "name": "Don vi thu phan bo thue GTGT", "tax_code": "0101112299", "address": "1 Duong Thu", "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["kh"] = call("POST", "/partners", {"code": "K1", "name": "Khach", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    st["ncc"] = call("POST", "/partners", {"code": "N1", "name": "NCC", "tax_code": "0101000001", "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    st["dv"] = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True})["id"]; save()
    # Tháng 7: chịu thuế 500 tr, không chịu thuế 200 tr, không phải kê khai 300 tr; đầu vào 20 + 4 + 2 + 10 tr
    tv("HD", "2026-07-05", 500000000, 10, "B1"); tv("HD", "2026-07-06", 200000000, None, "B2"); s3 = tv("HD", "2026-07-07", 300000000, None, "B3")
    p1 = tv("MH", "2026-07-08", 200000000, 10, "M1"); p2 = tv("MH", "2026-07-09", 40000000, 10, "M2"); p3 = tv("MH", "2026-07-10", 20000000, 10, "M3"); tv("MH", "2026-07-11", 100000000, 10, "M4")
    r = ret(*A); v = r["values"]
    check((v["24"], v["25"], v["26"], v["32a"], v["40"]) == (36000000, 36000000, 500000000, 0, 14000000) and r["warnings"] == [] and r["allocation"]["not_deductible"] == 0, f"chưa đánh dấu: như cũ ({v['25']}, {r['warnings']})")
    use("in", "undeclared", (p1, "M1"), expect=400); use("out", "shared", (s3, "B3"), expect=400); use("in", "shared", expect=400); use("in", "shared", (999999999, "x"), expect=404)
    use("in", "shared", (p1, "M1")); use("in", "nontaxable", (p2, "M2")); use("in", "ineligible", (p3, "M3"))
    r = ret(*A); al = r["allocation"]
    check(abs(al["ratio"] - 500 / 1000) < 1e-9 and al["not_deductible"] == 10000000 + 4000000 + 2000000 and r["values"]["25"] == 20000000, f"tỷ lệ 50%: không khấu trừ 16 tr ({al})")
    use("out", "undeclared", (s3, "B3"))
    r = ret(*A); al, v = r["allocation"], r["values"]
    check(abs(al["ratio"] - 0.8) < 1e-9 and al["not_deductible"] == 10000000 and (v["24"], v["25"], v["26"], v["32a"], v["27"], v["34"]) == (36000000, 26000000, 200000000, 300000000, 800000000, 1000000000),
          f"doanh thu không phải kê khai vào tử số, [32a] ({al['ratio']}, {v})")
    check(any("đã chuyển khỏi TK 133 0" in w for w in r["warnings"]), "cảnh báo chưa lập bút toán")
    note = call("GET", "/period-end/preview?job=vat-offset&year=2026&month=7")["notes"]
    check(any("10.000.000" in n and "không được khấu trừ" in n for n in note), "khấu trừ cuối kỳ: nhắc phần không được khấu trừ")
    ls = {x["invoice_no"]: x["use"] for x in call("GET", f"/tax/vat-list?side=in&from={A[0]}&to={A[1]}")["rows"]}
    check(ls == {"M1": "shared", "M2": "nontaxable", "M3": "ineligible", "M4": None}, "bảng kê trả mục đích sử dụng")
    # ---- Bút toán
    book(*A, [("6427", "1331", 9999999)], expect=400); book(*A, [("1331", "1331", 10000000)], expect=400); book(*A, [("6427", "3331", 10000000)], expect=400); book("2026-07-02", "2026-07-31", [("6427", "1331", 10000000)], expect=400)
    b = book(*A, [("6427", "1331", 6000000), ("6428", "1331", 4000000)])
    r = ret(*A)
    check(r["allocation"]["to_book"] == 0 and r["warnings"] == [] and r["values"]["25"] == 26000000, f"đã lập {b['voucher_no']}: hết cảnh báo, [25] giữ 26 tr ({r['warnings']})")
    book(*A, [("6427", "1331", 1)], expect=400)
    rec = call("GET", f"/tax/vat-reconcile?from={A[0]}&to={A[1]}")
    check(rec["issues"] == [], "đối chiếu bảng kê – sổ cái không báo lệch vì phiếu này")
    p = call("GET", "/period-end/preview?job=vat-offset&year=2026&month=7")
    check(float(p["total"]) == 26000000 and not any("không được khấu trừ chưa" in n for n in p["notes"]), "khấu trừ cuối kỳ đúng 26 tr")
    use("in", None, (p3, "M3"))
    check(any("số phân bổ đã đổi" in w for w in ret(*A)["warnings"]), "đổi đánh dấu sau khi lập bút toán: cảnh báo")
    use("in", "ineligible", (p3, "M3"))
    # ---- Bút toán huỷ theo đánh dấu của chứng từ gốc (phiếu chi tháng 8, huỷ tháng 9)
    pc = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-08-02", "posting_date": "2026-08-02", "partner_id": st["ncc"], "partner_name": None, "partner_address": None,
         "contact_person": None, "description": "x", "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
         "lines": [{"debit_account": "1331", "credit_account": "331", "amount": 3000000, "description": None, "partner_id": st["ncc"], "job_id": None, "vat_rate": 10, "vat_base": 30000000}]})["id"]
    use("in", "ineligible", (pc, None))
    check(ret("2026-08-01", "2026-08-31")["allocation"]["ineligible"] == 3000000, "đánh dấu phiếu kế toán")
    call("POST", f"/vouchers/{pc}/reverse", {"date": "2026-09-02", "description": "Huy"})
    check(ret("2026-09-01", "2026-09-30")["allocation"]["ineligible"] == -3000000, "bút toán huỷ: trừ lại cùng mục đích ở kỳ huỷ")
    use("in", None, (pc, None))
    # ---- Dùng chung khi kỳ chưa có doanh thu
    x = tv("MH", "2026-08-05", 10000000, 10, "M5"); use("in", "shared", (x, "M5"))
    r = ret("2026-08-01", "2026-08-31")
    check(r["allocation"]["ratio"] is None and r["allocation"]["not_deductible"] == 0 and r["allocation"]["pending"] and any("không có doanh thu" in w for w in r["warnings"]), "kỳ không có doanh thu: chưa chốt, cảnh báo")
    # (249) Không tự chọn tỷ lệ: chưa ghi thì không lập tờ khai, không xuất XML; ghi tỷ lệ kèm căn cứ
    ratio = lambda pct, basis, f="2026-08-01", t="2026-08-31", expect=200: call("PUT", "/tax/vat-shared-ratio", {"from": f, "to": t, "percent": pct, "basis": basis}, expect=expect)
    check("Ghi tỷ lệ" in call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "M", "year": 2026, "period": 8}, expect=409)["message"], "chưa ghi tỷ lệ → không lập được tờ khai")
    call("GET", "/tax/vat-return/xml?from=2026-08-01&to=2026-08-31", expect=409)
    book("2026-08-01", "2026-08-31", [("6427", "1331", 1)], expect=409)
    ratio(60, " ", expect=400); ratio(101, "x", expect=400); ratio(60, "x", f="2026-08-02", expect=400); ratio(60, "x", *A, expect=400)
    ratio(60, "Phương án kinh doanh 05/2026")
    r = ret("2026-08-01", "2026-08-31")["allocation"]
    check(not r["pending"] and r["shared_deductible"] == 600000 and r["not_deductible"] == 400000 and r["manual_basis"].startswith("Phương án"), "ghi 60% theo phương án: khấu trừ 0,6 tr, không khấu trừ 0,4 tr")
    ratio(None, None)
    check(ret("2026-08-01", "2026-08-31")["allocation"]["pending"], "bỏ tỷ lệ → lại chưa chốt")
    use("in", None, (x, "M5"))

    # ---- Tờ khai bổ sung → [37] / [38]
    call("DELETE", f"/vouchers/{b['id']}")
    tv("MH", "2026-07-12", 600000000, 10, "M6")           # tháng 7 còn được khấu trừ 60 + 26 − 50 = 36 tr
    f7 = filing(7, "2026-08-18"); f8 = filing(8, "2026-09-18")
    c7 = call("GET", f"/tax-filings/{f7}")["values"]["43"]; c8 = call("GET", f"/tax-filings/{f8}")["values"]["43"]
    check(c7 == 36000000 and c8 == 40000000, f"[43] tháng 7 = 36 tr, tháng 8 = 40 tr ({c7}, {c8})")
    tv("HD", "2026-07-20", 50000000, 10, "B4")            # bổ sung doanh thu tháng 7: tỷ lệ 850/1050
    b7 = filing(7, "2026-10-05")
    d = call("GET", f"/tax-filings/{b7}")["values"]["43"] - c7
    check(d < 0, f"tháng 7 bổ sung: [43] đổi {d:,.0f}")
    r9 = ret("2026-09-01", "2026-09-30"); sg = r9["suggestions"]
    check(r9["values"]["22"] == c8 and len(sg) == 1 and sg[0]["delta"] == d and not sg[0]["adjacent"] and any("chưa khai vào kỳ nào" in w for w in r9["warnings"]), f"tháng 9: cảnh báo bổ sung tháng 7 chưa khai ({sg})")
    adj("2026-09-01", "2026-09-30", "", 0, None, src=b7)
    r = ret("2026-09-01", "2026-09-30")
    check(r["values"]["37"] == -d and r["values"]["38"] == 0 and r["suggestions"] == [] and r["values"]["22"] == c8, "khai vào [37] = số giảm, hết gợi ý")
    check(r["values"]["43"] == r9["values"]["43"] + d, "số chuyển kỳ sau giảm đúng phần điều chỉnh")
    adj("2026-09-01", "2026-09-30", "", 0, None, src=b7, expect=400)
    call("POST", f"/tax-filings/{b7}/unfile", expect=409)
    # Kỳ liền trước: bổ sung tháng 8 nằm trong [22]; khai điều chỉnh thì [22] trở về lần đầu — kết quả như nhau
    tv("MH", "2026-08-20", 20000000, 10, "M7")
    b8 = filing(8, "2026-10-06")
    r1 = ret("2026-09-01", "2026-09-30"); s8 = [s for s in r1["suggestions"] if s["filing_id"] == b8]
    check(len(s8) == 1 and s8[0]["adjacent"] and r1["values"]["22"] == c8 + s8[0]["delta"], f"tháng 8 bổ sung: đang nằm trong [22] ({s8}, {r1['values']['22']})")
    a8 = adj("2026-09-01", "2026-09-30", "", 0, None, src=b8)
    r2 = ret("2026-09-01", "2026-09-30")
    net = s8[0]["delta"]
    check(r2["values"]["22"] == c8 and r2["values"]["38" if net > 0 else "37"] == abs(net) + (0 if net > 0 else -d) and r2["values"]["43"] == r1["values"]["43"] and "không gồm" in r2["carry_source"],
          f"khai [38]: [22] về số lần đầu, [43] không đổi ({r2['values']['22']}, {r2['values']['38']})")
    call("DELETE", f"/tax/vat-adjustments/{a8}")
    check(ret("2026-09-01", "2026-09-30")["values"]["22"] == r1["values"]["22"], "xoá điều chỉnh: [22] lấy lại số bổ sung")
    # ---- Chỉ tiêu khác
    S = ("2026-09-01", "2026-09-30")
    adj(*S, "37", -5, expect=400); adj(*S, "99", 5, expect=400); adj(*S, "37", 5, "", expect=400); adj("2026-05-01", "2026-05-31", "32b", 5, expect=400); adj("2026-09-01", "2026-09-15", "37", 5, expect=400)
    base = ret(*S)["values"]
    for c, a in (("39a", 1000000), ("25", -2000000), ("34a", 7000000), ("42", 3000000), ("40b", 1000)):
        adj(*S, c, a)
    r = ret(*S); v = r["values"]
    check(v["25"] == base["25"] - 2000000 and v["41"] == base["41"] + 1000000 - 2000000 and v["43"] == v["41"] - 3000000 and v["34"] == base["34"] + 7000000, f"[39a] [25] [42] [34a] đúng công thức ({v['41']}, {v['43']})")
    check(v["40b"] == 0 and any("[40b]" in w for w in r["warnings"]), "[40b] vượt [40a]: chỉ tính tối đa, cảnh báo")
    xml = call("GET", f"/tax/vat-return/xml?from={S[0]}&to={S[1]}", raw=True).decode("utf-8")
    check("<ct37>" in xml and f"<ct42>3000000</ct42>" in xml and "<ct34a>7000000</ct34a>" in xml and "<ct32b>" not in xml, "XML có chỉ tiêu điều chỉnh")
    f9 = filing(9)
    check(call("GET", f"/tax-filings/{f9}")["values"]["42"] == 3000000 and call("GET", f"/tax-filings/{f9}")["live_diff"] == [], "lưu tờ khai lấy đủ điều chỉnh")
    print("TẤT CẢ OK — cid", cid)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        for q in (f"delete from vat_adjustments where company_id = {cid}; delete from tax_filings where company_id = {cid}; update vouchers set reversal_of = null where company_id = {cid}; delete from vouchers where company_id = {cid}",
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
