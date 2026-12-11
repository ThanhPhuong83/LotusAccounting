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


def ct(date, partner, amount, method="gross", btype="service", vat=5, cit=5, expense="6427", deduct=True, contract="HD-01", expect=200):
    return call("POST", "/contractor-taxes", {"date": date, "partner_id": partner, "contract_no": contract, "description": None, "business_type": btype,
                                              "method": method, "amount": amount, "vat_rate": vat, "cit_rate": cit, "expense_account": expense,
                                              "deduct_vat": deduct}, expect=expect)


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
