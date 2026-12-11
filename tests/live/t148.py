# Thử live (S22-DN): sổ theo dõi TSCĐ và công cụ dụng cụ tại nơi sử dụng — đầu năm / tăng / giảm / cuối năm theo bộ phận, điều chuyển (giảm bộ phận cũ,
# tăng bộ phận mới), ghi tăng có chứng từ, ghi giảm, tài sản chưa ghi bộ phận, lọc CCDC, năm trước. Không đổi CSDL.
# Chạy: python -I tests/live/t148.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state148.json")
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


def asset(code, name, cost, start, months, cat, dept, kind="fixed", opening=0, disposal=None):
    return {"kind": kind, "code": code, "name": name, "category": cat, "asset_account": "2112" if kind == "fixed" else "242",
            "dep_account": "2141" if kind == "fixed" else "242", "expense_account": "6424", "department": dept, "job_id": None,
            "original_cost": cost, "start_date": start, "months": months, "accumulated_opening": opening, "disposal_date": disposal, "note": None,
            "prorate_by_day": False}


if step == "run":
    cid = call("POST", "/companies", {"code": "T148", "name": "Don vi thu S22", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    ts1 = call("POST", "/assets", asset("TS1", "May cat", 12_000_000, "2025-06-01", 60, "May moc", "Xuong", opening=1_400_000))["id"]
    ts2 = call("POST", "/assets", asset("TS2", "May tinh", 6_000_000, "2026-02-01", 36, "Thiet bi VP", "Van phong"))["id"]
    call("POST", "/assets", asset("CC1", "Ban ghe", 2_400_000, "2026-01-01", 12, "CCDC", "Van phong", kind="tool"))
    call("POST", "/assets", asset("TS3", "Xe day", 3_000_000, "2026-03-01", 36, "Phuong tien", None))
    call("POST", "/assets", asset("TS4", "May cu", 5_000_000, "2025-01-01", 12, "May moc", "Xuong", disposal="2025-12-01"))
    call("POST", f"/assets/{ts2}/increase", {"date": "2026-02-01", "credit_account": "1111", "partner_id": None})
    call("POST", f"/assets/{ts1}/transfer", {"date": "2026-05-01", "department": "Kho", "expense_account": "6424", "job_id": None, "reason": "Chuyen ve kho"})
    for m in range(1, 9):
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})
    call("POST", f"/assets/{ts2}/disposal", {"date": "2026-09-10"})

    r = call("GET", "/reports/asset-usage?year=2026")
    d = {x["department"]: x for x in r["departments"]}
    got = {k: tuple(v[f] for f in ("open_count", "open_cost", "increase_count", "increase_cost", "decrease_count", "decrease_cost", "close_count", "close_cost"))
           for k, v in d.items()}
    exp = {"Kho": (0, 0, 1, 12_000_000, 0, 0, 1, 12_000_000), "Van phong": (0, 0, 2, 8_400_000, 1, 6_000_000, 1, 2_400_000),
           "Xuong": (1, 12_000_000, 0, 0, 1, 12_000_000, 0, 0), "(Chưa ghi bộ phận)": (0, 0, 1, 3_000_000, 0, 0, 1, 3_000_000)}
    check(got == exp, f"theo bộ phận: {got}")
    check([x["department"] for x in r["departments"]][-1] == "(Chưa ghi bộ phận)", "bộ phận trống xếp cuối")
    rows = r["rows"]
    tout = next(x for x in rows if x["event_kind"] == "transfer_out")
    tin = next(x for x in rows if x["event_kind"] == "transfer_in")
    check(tout["department"] == "Xuong" and tout["reason"] == "Điều chuyển sang Kho — Chuyen ve kho" and tout["doc_date"][:10] == "2026-05-01",
          f"điều chuyển đi: {tout['reason']}")
    check(tin["department"] == "Kho" and tin["reason"].startswith("Nhận điều chuyển từ Xuong") and tin["amount"] == 12_000_000, "nhận điều chuyển 12tr")
    start2 = next(x for x in rows if x["code"] == "TS2" and x["event_kind"] == "start")
    dis2 = next(x for x in rows if x["code"] == "TS2" and x["event_kind"] == "disposal")
    check(start2["doc_no"] == sql(f"select voucher_no from vouchers where company_id = {cid} and voucher_type = 'TS'") and start2["amount"] == 6_000_000,
          f"ghi tăng TS2 có số chứng từ {start2['doc_no']}")
    check(dis2["doc_no"] is not None and dis2["doc_date"][:10] == "2026-09-10" and not dis2["increase"], f"ghi giảm TS2 {dis2['doc_no']}: {dis2['reason']}")
    check(not any(x["code"] == "TS4" for x in rows), "TS4 ghi giảm năm trước: không có trong năm 2026")

    t = call("GET", "/reports/asset-usage?year=2026&kind=tool")
    check([(x["department"], x["increase_count"], x["close_cost"]) for x in t["departments"]] == [("Van phong", 1, 2_400_000)], "lọc CCDC: chỉ bàn ghế")
    y25 = call("GET", "/reports/asset-usage?year=2025")
    x = {v["department"]: (v["open_count"], v["increase_count"], v["decrease_count"], v["close_count"]) for v in y25["departments"]}
    check(x == {"Xuong": (0, 2, 1, 1)}, f"năm 2025: Xưởng tăng TS1 + TS4, giảm TS4, cuối năm 1 ({x})")
    call("GET", "/reports/asset-usage?year=1800", expect=400)
    print("XONG t148")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from depreciation_lines where company_id = {cid}; update fixed_assets set increase_voucher_id = null, disposal_voucher_id = null where company_id = {cid}; delete from asset_transfers where asset_id in (select id from fixed_assets where company_id = {cid}); delete from vouchers where company_id = {cid}; delete from fixed_assets where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
