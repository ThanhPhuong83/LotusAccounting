import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (108): thuế nhà thầu nước ngoài — giá gồm thuế / giá thực nhận (tính ngược), bút toán chứng từ NT (chi phí, 1331, 331, 33311, 3334),
# tờ khai 01/GTGT không lẫn thuế nhà thầu vào đầu ra (phần khấu trừ lên đầu vào), đối chiếu GTGT không báo lệch, tờ khai 01/NTNN, xoá, chặn sửa tay.
# Chạy: python -I tests/live/t146.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state146.json")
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


def ct(date, partner, amount, method="gross", btype="service", vat=5, cit=5, expense="6427", deduct=True, contract="HD-01", expect=200, cur=None, rate=None,
       when=None):
    return call("POST", "/contractor-taxes", {"date": date, "partner_id": partner, "contract_no": contract, "description": None, "business_type": btype,
                                              "method": method, "amount": amount, "vat_rate": vat, "cit_rate": cit, "expense_account": expense,
                                              "deduct_vat": deduct, "currency": cur, "exchange_rate": rate, "deduct_when": when}, expect=expect)


def led(vid):
    return {r.split("|")[0]: float(r.split("|")[1]) for r in sql(
        f"select account||'|'||sum(debit - credit) from ledger_entries where voucher_id = {vid} group by account").splitlines()}


if step == "run":
    cid = call("POST", "/companies", {"code": "T146", "name": "Don vi thu thue nha thau", "tax_code": "0109999146", "address": "Ha Noi", "phone": None,
                                      "email": None, "director": "GD 146", "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["FC01", "ABC Pte Ltd", "x"], ["FC02", "XYZ Software Inc", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    types = call("GET", "/contractor-taxes/types")
    check(next(t for t in types if t["code"] == "service")[["vat_rate", "cit_rate"][0]] == 5 and len(types) >= 10, f"{len(types)} ngành nghề, dịch vụ 5% / 5%")
    pv = call("POST", "/contractor-taxes/preview", {"method": "net", "amount": 90_250_000, "vat_rate": 5, "cit_rate": 5})
    check((pv["vat_revenue"], pv["vat"], pv["cit_revenue"], pv["cit"], pv["net_payable"]) == (100_000_000, 5_000_000, 95_000_000, 4_750_000, 90_250_000),
          "tính thử giá thực nhận 90,25tr → doanh thu 100tr, GTGT 5tr, TNDN 4,75tr")

    a = ct("2026-03-10", pid["FC01"], 100_000_000)
    la = led(a["voucher_id"])
    print("   NT gross:", la)
    check(la == {"6427": 95_000_000, "1331": 5_000_000, "331": -90_250_000, "33311": -5_000_000, "3334": -4_750_000},
          "giá gồm thuế 100tr: Nợ 6427 95tr, Nợ 1331 5tr; còn phải trả 90,25tr; Có 33311 5tr, Có 3334 4,75tr")
    check(sql(f"select voucher_type||'|'||status from vouchers where id = {a['voucher_id']}") == "NT|posted", "chứng từ NT đã ghi sổ")
    b = ct("2026-03-15", pid["FC02"], 9_000_000, method="net", btype="royalty", vat=0, cit=10, contract="LIC-7")
    check(led(b["voucher_id"]) == {"6427": 10_000_000, "331": -9_000_000, "3334": -1_000_000}, "bản quyền giá thực nhận 9tr: chi phí 10tr, TNDN 1tr, không GTGT")
    c = ct("2026-03-20", pid["FC01"], 90_250_000, method="net", deduct=False, contract="HD-02")
    check(led(c["voucher_id"]) == {"6427": 100_000_000, "331": -90_250_000, "33311": -5_000_000, "3334": -4_750_000},
          "không khấu trừ: thuế GTGT vào chi phí (Nợ 6427 100tr)")
    d = ct("2026-03-22", pid["FC02"], 10_000_000, contract=None)
    check(led(d["voucher_id"])["1331"] == 500_000, "không ghi số hợp đồng: vẫn lập được, dòng thuế khấu trừ theo đầu chứng từ")
    call("DELETE", f"/contractor-taxes/{d['id']}")
    ct("2026-03-21", pid["FC01"], 1_000, expense=None, expect=400)
    ct("2026-03-21", pid["FC01"], 1_000, btype="khong-co", expect=400)
    ct("2026-03-21", 999999, 1_000, expect=400)
    call("DELETE", f"/vouchers/{a['voucher_id']}", expect=400)

    vr = call("GET", "/tax/vat-return?from=2026-03-01&to=2026-03-31")
    v = vr["values"]
    print("   01/GTGT:", {k: v.get(k) for k in ("23", "24", "25", "28")}, vr["warnings"])
    check(v["28"] == 0 and v["25"] == 5_000_000 and v["23"] == 95_000_000, "01/GTGT: đầu ra 0 (thuế nhà thầu không phải đầu ra), đầu vào khấu trừ 5tr / giá trị 95tr")
    check(not any("3331" in w or "133" in w for w in vr["warnings"]), "tờ khai không báo lệch sổ cái 3331 / 133")
    vin = call("GET", "/tax/vat-list?side=in&from=2026-03-01&to=2026-03-31")
    rin = [r for r in vin["rows"] if r["voucher_no"].startswith("NT")]
    check(len(rin) == 1 and rin[0]["partner_name"] == "ABC Pte Ltd" and rin[0]["invoice_no"] == "HD-01", "bảng kê mua vào: dòng thuế nộp thay ABC, chứng từ HD-01")
    rec = call("GET", "/tax/vat-reconcile?from=2026-03-01&to=2026-03-31")
    check(not [i for i in rec["issues"] if str(i.get("voucher_no", "")).startswith("NT")], "đối chiếu GTGT sổ cái – bảng kê: không lệch ở chứng từ NT")

    rows = call("GET", "/contractor-taxes?from=2026-03-01&to=2026-03-31")
    check([r["vat"] for r in rows] == [5_000_000, 0, 5_000_000] and sum(r["cit"] for r in rows) == 10_500_000, "danh sách: GTGT 10tr, TNDN 10,5tr")
    pdf = call("GET", "/contractor-taxes/declaration-pdf?from=2026-03-01&to=2026-03-31", raw=True)
    check(pdf[:4] == b"%PDF", f"tờ khai 01/NTNN: PDF {len(pdf)} byte")
    open("C:/temp/uicheck/erp/to_khai_01ntnn.pdf", "wb").write(pdf)
    try:
        from pypdf import PdfReader
        txt = " ".join(p.extract_text() for p in PdfReader(io.BytesIO(pdf)).pages)
        check("01/NTNN" in txt and "ABC Pte Ltd" in txt and "XYZ Software Inc" in txt and "20.500.000" in txt, "tờ khai: nhà thầu, tổng thuế 20.500.000")
    except ImportError:
        print("   (không có pypdf)")

    call("DELETE", f"/contractor-taxes/{c['id']}")
    check(sql(f"select count(*) from vouchers where id = {c['voucher_id']}") == "0" and len(call("GET", "/contractor-taxes?from=2026-03-01&to=2026-03-31")) == 2,
          "xoá khoản thuế → xoá chứng từ NT")
    call("DELETE", f"/contractor-taxes/{c['id']}", expect=404)

    # Hợp đồng USD (112): thuế tính trên VNĐ quy đổi; phải trả nhà thầu theo dõi bằng USD (giá gồm thuế và giá thực nhận cùng ra 9.025 USD).
    pv = call("POST", "/contractor-taxes/preview", {"method": "gross", "amount": 10_000, "vat_rate": 5, "cit_rate": 5, "currency": "USD", "exchange_rate": 25_000})
    check((pv["amount_vnd"], pv["vat"], pv["cit"], pv["net_payable"], pv["net_payable_fc"]) == (250_000_000, 12_500_000, 11_875_000, 225_625_000, 9_025),
          f"xem trước USD: 10.000 × 25.000 = 250tr, GTGT 12,5tr, TNDN 11,875tr, trả 9.025 USD ({pv['net_payable_fc']})")
    ct("2026-04-10", pid["FC02"], 10_000, cur="USD", expect=400)          # thiếu tỷ giá
    u1 = ct("2026-04-10", pid["FC02"], 10_000, cur="USD", rate=25_000, contract="USD-01")
    u2 = ct("2026-04-12", pid["FC02"], 9_025, method="net", cur="USD", rate=25_000, contract="USD-02")
    lines = sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::numeric(18,2)||':'||amount_vnd::bigint, ' ' order by line_no) from voucher_lines where voucher_id = {u1['voucher_id']}")
    check(lines == "6427/331:9500.00:237500000 1331/331:500.00:12500000 331/33311:500.00:12500000 331/3334:475.00:11875000", f"bút toán USD: {lines}")
    bal = sql(f"select sum(credit_fc - debit_fc)::numeric(18,2)||'|'||sum(credit - debit)::bigint from ledger_entries where company_id = {cid} and account = '331' "
              f"and partner_id = {pid['FC02']} and trim(currency) = 'USD'")
    check(bal == "18050.00|451250000", f"331 FC02 theo USD: 2 × 9.025 USD = 451.250.000 ({bal})")
    fx = call("GET", f"/reports/fx-ledger?account=331&currency=USD&from=2026-04-01&to=2026-04-30&partnerId={pid['FC02']}")
    check(fx["closing"] == {"fc": -18050, "vnd": -451_250_000}, "sổ ngoại tệ 331: dư Có 18.050 USD")
    vin = [r for r in call("GET", "/tax/vat-list?side=in&from=2026-04-01&to=2026-04-30")["rows"] if r["voucher_no"].startswith("NT")]
    check(sorted((r["net"], r["vat"]) for r in vin) == [(237_500_000, 12_500_000)] * 2, "bảng kê mua vào: giá trị 237,5tr / thuế 12,5tr đúng VNĐ")
    rec = call("GET", "/tax/vat-reconcile?from=2026-04-01&to=2026-04-30")
    check(not [i for i in rec["issues"] if str(i.get("voucher_no", "")).startswith("NT")], "đối chiếu GTGT tháng 4: chứng từ NT USD không lệch")
    vr4 = call("GET", "/tax/vat-return?from=2026-04-01&to=2026-04-30")
    check(vr4["values"]["28"] == 0 and vr4["values"]["25"] == 25_000_000 and not any("3331" in w or "133" in w for w in vr4["warnings"]),
          "01/GTGT tháng 4: đầu ra 0, đầu vào 25tr, không báo lệch sổ cái")
    us = [r for r in call("GET", "/contractor-taxes?from=2026-04-01&to=2026-04-30")]
    check([(r["currency"], r["exchange_rate"], r["amount_fc"], r["net_payable_fc"], r["amount"]) for r in us]
          == [("USD", 25_000, 10_000, 9_025, 250_000_000), ("USD", 25_000, 9_025, 9_025, 225_625_000)], "danh sách: nguyên tệ, tỷ giá, trả nhà thầu USD")
    pvw = call("GET", "/period-end/preview?job=vat-offset&year=2026&month=4")
    # 243: để riêng toàn bộ thuế GTGT nhà thầu chưa nộp (5tr tháng 3 + 25tr tháng 4); đơn vị không có thuế đầu ra → không khấu trừ.
    check(pvw["total"] == 0 and any("nhà thầu nước ngoài" in n and "30.000.000" in n for n in pvw["notes"]), f"khấu trừ thuế GTGT tháng 4: để riêng 30tr của nhà thầu, khấu trừ 0 ({pvw['total']}, {pvw['notes']})")

    # Khấu trừ thuế GTGT khi đã nộp thuế (115): chứng từ thuế nhà thầu chưa ghi Nợ 1331; ghi khấu trừ theo chứng từ nộp thuế ở kỳ nộp.
    vl = lambda vid: sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::numeric(18,2), ' ' order by line_no) from voucher_lines where voucher_id = {vid}")
    d1 = ct("2026-05-10", pid["FC01"], 100_000_000, when="paid", contract="HD-05")
    check(vl(d1["voucher_id"]) == "6427/331:95000000.00 331/33311:5000000.00 331/3334:4750000.00", f"chờ nộp thuế: chưa Nợ 1331 ({vl(d1['voucher_id'])})")
    row = lambda i: next(r for r in call("GET", "/contractor-taxes?from=2026-05-01&to=2026-05-31") if r["id"] == i)
    check(row(d1["id"])["deduct_status"] == "pending", "trạng thái: chờ nộp thuế")
    check(not [r for r in call("GET", "/tax/vat-list?side=in&from=2026-05-01&to=2026-05-31")["rows"] if r["voucher_no"].startswith("NT")], "tháng 5: chưa lên bảng kê mua vào")
    call("POST", f"/contractor-taxes/{d1['id']}/deduct", {"date": "2026-05-01", "receipt_no": "GNT-001"}, expect=400)
    call("POST", f"/contractor-taxes/{d1['id']}/deduct", {"date": "2026-06-05", "receipt_no": ""}, expect=400)
    k1 = call("POST", f"/contractor-taxes/{d1['id']}/deduct", {"date": "2026-06-05", "receipt_no": "GNT-001"})
    check(vl(k1["voucher_id"]) == "1331/331:5000000.00", "ghi khấu trừ: Nợ 1331 / Có 331 5tr")
    call("POST", f"/contractor-taxes/{d1['id']}/deduct", {"date": "2026-06-06", "receipt_no": "GNT-002"}, expect=400)
    vin6 = [r for r in call("GET", "/tax/vat-list?side=in&from=2026-06-01&to=2026-06-30")["rows"] if r["voucher_no"].startswith("NT")]
    check([(r["invoice_no"], r["net"], r["vat"]) for r in vin6] == [("GNT-001", 95_000_000, 5_000_000)], "tháng 6: bảng kê mua vào theo chứng từ nộp thuế")
    check(not [x for x in call("GET", "/tax/vat-reconcile?from=2026-06-01&to=2026-06-30")["issues"] if str(x.get("voucher_no", "")).startswith("NT")], "đối chiếu GTGT tháng 6 không lệch")
    p331 = sql(f"select sum(credit - debit)::bigint from ledger_entries where company_id = {cid} and account = '331' and voucher_id in ({d1['voucher_id']}, {k1['voucher_id']})")
    check(p331 == "90250000", f"phải trả nhà thầu sau khấu trừ: 90.250.000 ({p331})")
    call("DELETE", f"/contractor-taxes/{d1['id']}/deduct")
    check(sql(f"select count(*) from vouchers where id = {k1['voucher_id']}") == "0" and row(d1["id"])["deduct_status"] == "pending", "bỏ khấu trừ: xoá chứng từ khấu trừ")
    k2 = call("POST", f"/contractor-taxes/{d1['id']}/deduct", {"date": "2026-06-05", "receipt_no": "GNT-001"})
    call("DELETE", f"/contractor-taxes/{d1['id']}")
    check(sql(f"select count(*) from vouchers where id in ({d1['voucher_id']}, {k2['voucher_id']})") == "0", "xoá khoản thuế: xoá cả chứng từ khấu trừ")
    # USD chờ nộp thuế: chi phí 9.500 USD, khấu trừ sau 500 USD = 12,5tr.
    u3 = ct("2026-05-12", pid["FC02"], 10_000, cur="USD", rate=25_000, contract="USD-05", when="paid")
    lines = sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::numeric(18,2)||':'||amount_vnd::bigint, ' ' order by line_no) from voucher_lines where voucher_id = {u3['voucher_id']}")
    check(lines == "6427/331:9500.00:237500000 331/33311:500.00:12500000 331/3334:475.00:11875000", f"USD chờ nộp thuế: {lines}")
    k3 = call("POST", f"/contractor-taxes/{u3['id']}/deduct", {"date": "2026-06-10", "receipt_no": "GNT-003"})
    lines = sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::numeric(18,2)||':'||amount_vnd::bigint, ' ') from voucher_lines where voucher_id = {k3['voucher_id']}")
    check(lines == "1331/331:500.00:12500000", f"khấu trừ USD: {lines}")
    n4 = ct("2026-05-15", pid["FC02"], 10_000_000, deduct=False, when="paid", contract="ND-05")
    check(row(n4["id"])["deduct_status"] == "none", "không được khấu trừ: không chờ")
    call("POST", f"/contractor-taxes/{n4['id']}/deduct", {"date": "2026-06-10", "receipt_no": "GNT-004"}, expect=400)

    H["X-Company-Id"] = "1"
    call("DELETE", f"/contractor-taxes/{a['id']}", expect=404)
    print("XONG t146")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from contractor_taxes where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
