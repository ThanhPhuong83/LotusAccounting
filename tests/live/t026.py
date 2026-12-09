import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state026.json")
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



def pk(date, lines, desc="Thu 026", partner=None, post=True):
    r = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                   "partner_name": None, "partner_address": None, "contact_person": None, "description": desc,
                                   "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                   "attachments_count": 0, "post": post, "lines": lines})
    return r["id"]


def L(dr, cr, amt, partner=None, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": None, "partner_id": partner, "job_id": job}


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
Q = "from=2026-11-01&to=2026-11-30"

if step == "run":
    cid = call("POST", "/companies", {"code": "T026", "name": "Don vi thu Tong hop", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Khách A", "x", ""], ["NCC01", "NCC B", "", "x"]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    j1 = call("POST", "/jobs", {"code": "DA1", "name": "Dự án 1", "is_active": True, "status": "active"})["id"]
    j2 = call("POST", "/jobs", {"code": "DA2", "name": "Dự án 2", "is_active": True, "status": "active"})["id"]
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 100_000_000, ""], ["4111", "", "", 100_000_000]]), True)
    pk("2026-11-03", [L("131", "5111", 50_000_000, pid["KH01"], j1)], "Doanh thu DA1", pid["KH01"])
    pk("2026-11-04", [L("131", "5111", 30_000_000, pid["KH01"], j2)], "Doanh thu DA2", pid["KH01"])
    pk("2026-11-05", [L("6427", "1111", 10_000_000, job=j1)], "Chi phí DA1")
    pk("2026-11-06", [L("632", "331", 20_000_000, pid["NCC01"], j1)], "Giá vốn DA1", pid["NCC01"])
    thu = pk("2026-11-10", [L("1111", "131", 40_000_000, pid["KH01"])], "Thu tiền KH01", pid["KH01"])
    draft = pk("2026-11-12", [L("6428", "1111", 1_000_000)], "Chi khác (nháp)", post=False)

    # ---- Ghi sổ hàng loạt
    d = call("GET", f"/vouchers/drafts?{Q}")
    check(len(d) == 1 and d[0]["id"] == draft and not d[0]["is_trade"], "danh sách nháp: 1 phiếu")
    call("POST", f"/vouchers/{draft}/post", {})
    check(len(call("GET", f"/vouchers/drafts?{Q}")) == 0, "đã chuyển vào sổ cái")

    # ---- Lọc tìm số liệu
    sp = call("GET", f"/reports/account-summary?account=131&groupBy=partner&{Q}")
    print("   131 theo đối tượng:", [(r["code"], r["debit"], r["credit"], r["closing_debit"]) for r in sp])
    check(len(sp) == 1 and (sp[0]["debit"], sp[0]["credit"], sp[0]["closing_debit"]) == (80e6, 40e6, 40e6), "phát sinh 131 theo đối tượng")
    sj = {r["code"]: r for r in call("GET", f"/reports/account-summary?account=5111&groupBy=job&{Q}")}
    check(sj["DA1"]["credit"] == 50e6 and sj["DA2"]["credit"] == 30e6 and sj["DA1"]["closing_credit"] == 50e6, "5111 theo vụ việc")
    ss = {r["code"]: r for r in call("GET", f"/reports/account-summary?account=11&groupBy=account&{Q}")}
    check((ss["1111"]["opening_debit"], ss["1111"]["debit"], ss["1111"]["credit"], ss["1111"]["closing_debit"]) == (100e6, 40e6, 11e6, 129e6), "CĐPS tiểu khoản TK 11")
    call("GET", f"/reports/account-summary?groupBy=job&{Q}", expect=400)
    ab = call("GET", f"/reports/account-summary?groupBy=account&{Q}")
    td = sum(r["closing_debit"] for r in ab); tc = sum(r["closing_credit"] for r in ab)
    print("   số dư TK:", [(r["code"], r["closing_debit"], r["closing_credit"]) for r in ab])
    check(td == tc == 200e6, "số dư mọi TK: tổng dư Nợ = tổng dư Có")
    cs = {(r["account"], r["contra_account"]): r for r in call("GET", f"/reports/contra-summary?account=1111&{Q}")}
    check(cs[("1111", "131")]["debit"] == 40e6 and cs[("1111", "6427")]["credit"] == 10e6 and cs[("1111", "6428")]["credit"] == 1e6, "phát sinh theo TK đối ứng")
    rg = call("GET", f"/reports/voucher-register?{Q}&jobId={j1}")
    check(len(rg) > 0 and all(x["job_code"] == "DA1" for x in rg), "bảng kê chứng từ lọc theo vụ việc")

    ct = call("GET", f"/reports/ctgs?{Q}")
    print("   CTGS:", [(c["no"], c["total"], c["vouchers"], len(c["lines"])) for c in ct])
    check(len(ct) == 1 and ct[0]["no"] == "PK-11/2026" and ct[0]["total"] == 151e6 and ct[0]["vouchers"] == 6, "chứng từ ghi sổ PK tháng 11")

    pl = {r["job_code"] or "-": r for r in call("GET", f"/reports/pl-by-job?{Q}")}
    print("   lãi lỗ:", {k: (v["net_revenue"], v["cogs"], v["admin"], v["profit_before_tax"]) for k, v in pl.items()})
    check(pl["DA1"]["profit_before_tax"] == 20e6 and pl["DA2"]["profit_before_tax"] == 30e6 and pl["-"]["profit_before_tax"] == -1e6, "kết quả kinh doanh theo vụ việc")

    fr = call("GET", f"/reports/financial-ratios?{Q}")
    rr = {r["code"]: r for r in fr["rows"]}
    print("   chỉ số:", {k: rr[k]["current"] for k in ("current", "debt_assets", "gross_margin", "net_margin", "roe")})
    check(len(fr["rows"]) == 16 and rr["gross_margin"]["current"] == 75 and fr["days"] == 30, "phân tích BCTC: biên LN gộp 75%")

    # ---- Bút toán huỷ
    rv = call("POST", f"/vouchers/{thu}/reverse", {"date": "2026-11-15", "description": None})
    lines = sql(f"select debit_account||'/'||credit_account||' '||amount_vnd::bigint from voucher_lines where voucher_id = {rv['id']}")
    check(lines == "131/1111 40000000", f"bút toán huỷ {rv['voucher_no']} ghi ngược Nợ/Có")
    call("POST", f"/vouchers/{thu}/reverse", {"date": "2026-11-15"}, expect=400)
    call("POST", f"/vouchers/{rv['id']}/reverse", {"date": "2026-11-15"}, expect=400)
    call("POST", f"/vouchers/{draft}/unpost", {})
    call("POST", f"/vouchers/{draft}/reverse", {"date": "2026-11-15"}, expect=400)
    check(any(x["original_no"] for x in call("GET", f"/vouchers/reversals?{Q}")), "danh sách bút toán huỷ")
    check(len(call("GET", "/vouchers/reversible?q=PK")) == 4, "tìm chứng từ huỷ được (trừ phiếu đã huỷ, bút toán huỷ, nháp)")
    sp = call("GET", f"/reports/account-summary?account=131&groupBy=partner&{Q}")
    check(sp[0]["closing_debit"] == 80e6, "sau huỷ: KH01 còn nợ 80tr")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from jobs"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
