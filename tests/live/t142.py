import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state142.json")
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


def imp(kind, content, apply, replace=False):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content))



def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()



H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def asset(code, name, cost, start, months, cat, dept, kind="fixed", opening=0):
    return {"kind": kind, "code": code, "name": name, "category": cat, "asset_account": "2112" if kind == "fixed" else "242",
            "dep_account": "2141" if kind == "fixed" else "242", "expense_account": "6424", "department": dept, "job_id": None,
            "original_cost": cost, "start_date": start, "months": months, "accumulated_opening": opening, "disposal_date": None, "note": None,
            "prorate_by_day": False}


def dep(m):
    call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})


if step == "run":
    cid = call("POST", "/companies", {"code": "T142", "name": "Don vi thu So TSCD", "tax_code": None, "address": "Ha Noi", "phone": None, "email": None,
                                      "director": "GD Thu", "chief_accountant": "KTT Thu", "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    a1 = call("POST", "/assets", asset("TS1", "May cat", 12_000_000, "2026-01-01", 12, "May moc", "Xuong"))["id"]
    a2 = call("POST", "/assets", asset("TS2", "May tinh", 6_000_000, "2025-07-01", 12, "Thiet bi VP", "Van phong", opening=3_000_000))["id"]
    call("POST", "/assets", asset("CC1", "Ban ghe", 2_400_000, "2026-01-01", 12, "CCDC", "Van phong", kind="tool"))
    call("POST", "/assets", asset("TS3", "Xe tai", 600_000_000, "2027-01-01", 120, "Phuong tien", "Kho"))
    st["a1"], st["a2"] = a1, a2; save()
    inc = call("POST", f"/assets/{a1}/increase", {"date": "2026-01-01", "credit_account": "1111", "partner_id": None})
    for m in (1, 2):
        dep(m)
    dis = call("POST", f"/assets/{a2}/disposal", {"date": "2026-03-10"})
    dep(3)
    call("POST", f"/assets/{a1}/revalue", {"date": "2026-04-01", "new_cost": 15_000_000, "new_accumulated": 4_000_000, "remaining_months": 11,
                                           "reason": "Nang cap"})
    dep(4)
    inc_no = sql(f"select voucher_no from vouchers where id = {inc['voucher_id']}")
    dis_no, dis_desc = sql(f"select voucher_no||'|'||coalesce(description,'') from vouchers where id = {dis['voucher_id']}").split("|")

    reg = call("GET", "/reports/asset-register?year=2026")
    for r in reg:
        print("  ", {k: r[k] for k in ("category", "code", "increase_no", "original_cost", "rate", "depreciation", "accumulated_at_disposal", "disposal_no", "disposal_date", "disposal_reason")})
    check([r["code"] for r in reg] == ["TS1", "TS2"], "2026: chỉ TSCĐ dùng trong năm (bỏ CCDC, bỏ tài sản 2027), xếp theo nhóm")
    r1, r2 = reg
    check((r1["category"], r1["increase_no"], r1["increase_date"][:10], r1["start_date"][:10]) == ("May moc", inc_no, "2026-01-01", "2026-01-01"),
          f"TS1: chứng từ ghi tăng {inc_no}")
    check((r1["original_cost"], r1["rate"], r1["depreciation"], r1["accumulated"], r1["residual"]) == (15e6, 100, 4e6, 5e6, 10e6),
          "TS1: nguyên giá sau đánh giá lại 15tr, 100%/năm, khấu hao năm 4tr, hao mòn 5tr (3tr + 1tr đánh giá lại + 1tr tháng 4), còn 10tr")
    check(r1["accumulated_at_disposal"] is None and r1["disposal_no"] is None and r1["disposal_date"] is None, "TS1: chưa ghi giảm")
    check((r2["original_cost"], r2["depreciation"], r2["accumulated_at_disposal"], r2["disposal_no"], r2["disposal_date"][:10], r2["disposal_reason"])
          == (6e6, 1e6, 4e6, dis_no, "2026-03-10", dis_desc or None), f"TS2: khấu hao năm 1tr, hao mòn đến khi ghi giảm 4tr (3tr đầu kỳ + 1tr), CT {dis_no}")
    check(r2["increase_no"] is None and r2["increase_date"][:10] == "2025-07-01", "TS2: không có chứng từ ghi tăng → ngày bắt đầu theo dõi")
    reg25 = call("GET", "/reports/asset-register?year=2025")
    check([(r["code"], r["depreciation"], r["disposal_no"]) for r in reg25] == [("TS2", 0, None)], "2025: chỉ TS2, chưa ghi giảm trong năm đó")
    check(call("GET", "/reports/asset-register?year=2027")[-1]["code"] == "TS3" and len(call("GET", "/reports/asset-register?year=2027")) == 2,
          "2027: TS1 + TS3 (TS2 đã ghi giảm 2026)")
    call("GET", "/reports/asset-register?year=1800", expect=400)
    mq1 = {r["code"]: r for r in call("GET", "/reports/asset-movement?kind=fixed&from=2026-01-01&to=2026-03-31")}
    check((mq1["TS1"]["open_cost"], mq1["TS1"]["increase_cost"], mq1["TS1"]["close_cost"], mq1["TS1"]["close_acc"]) == (0, 12e6, 12e6, 3e6),
          "tăng giảm quý 1 (trước đánh giá lại): TS1 nguyên giá 12tr, không phải 15tr")
    mq2 = {r["code"]: r for r in call("GET", "/reports/asset-movement?kind=fixed&from=2026-04-01&to=2026-04-30")}
    check((mq2["TS1"]["open_cost"], mq2["TS1"]["reval_cost"], mq2["TS1"]["close_cost"]) == (12e6, 3e6, 15e6), "tháng 4: đầu kỳ 12tr, đánh giá lại +3tr, cuối kỳ 15tr")

    code, pdf = raw_get(f"/assets/{a1}/card-pdf")
    check(code == 200 and pdf[:4] == b"%PDF" and len(pdf) > 2000, f"thẻ TSCĐ TS1: PDF {len(pdf)} byte")
    try:
        from pypdf import PdfReader
        txt = " ".join(p.extract_text() for p in PdfReader(io.BytesIO(pdf)).pages)
        check("THẺ TÀI SẢN CỐ ĐỊNH" in txt and "S23" in txt and inc_no in txt, "thẻ có tiêu đề, mẫu S23-DN, số chứng từ ghi tăng")
        check("Ghi tăng May cat 12.000.000" in txt and "Nang cap 15.000.000" in txt and "2026 5.000.000 5.000.000" in txt,
              "thẻ: ghi tăng 12tr, đánh giá lại 15tr, hao mòn 2026 5tr cộng dồn 5tr")
    except ImportError:
        print("   (không có pypdf, bỏ qua đọc chữ)")
    code2, pdf2 = raw_get(f"/assets/{a2}/card-pdf")
    check(code2 == 200 and pdf2[:4] == b"%PDF", "thẻ TSCĐ TS2 (đã ghi giảm): PDF")
    cc = next(x for x in call("GET", "/assets?kind=tool") if x["code"] == "CC1")
    call("GET", f"/assets/{cc['id']}/card-pdf", expect=404)
    H["X-Company-Id"] = "1"
    call("GET", f"/assets/{a1}/card-pdf", expect=404)
    print("XONG t142")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from depreciation_lines where company_id = {cid}; update fixed_assets set increase_voucher_id = null, disposal_voucher_id = null where company_id = {cid}; delete from asset_revaluations where asset_id in (select id from fixed_assets where company_id = {cid}); delete from vouchers where company_id = {cid}; delete from fixed_assets where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from fixed_assets"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
