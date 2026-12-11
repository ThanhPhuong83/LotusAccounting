# Thử live: TSCĐ — khai báo TSCĐ / CCDC đầu kỳ từ Excel (xem trước, lỗi theo dòng, cập nhật, đối chiếu số dư 211 / 212 / 214 / 242),
# chuyển TSCĐ thuê tài chính thành sở hữu (chứng từ, giá mua lại, khấu hao trước / sau tháng chuyển ghi đúng TK hao mòn, huỷ). Chạy: python -I tests/live/t171.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state171.json")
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

COLS = ["Loại", "Mã tài sản", "Tên tài sản", "Nhóm", "Bộ phận sử dụng", "Nguyên giá", "Ngày bắt đầu tính", "Số tháng", "Hao mòn luỹ kế đầu kỳ",
        "TK nguyên giá", "TK hao mòn", "TK chi phí", "Số lượng", "Đơn vị tính"]
GOOD = [["TSCĐ", "TS01", "May phat dien", "May moc", "Xuong", 120_000_000, "01/01/2025", 60, 24_000_000, "", "", "", "", ""],
        ["TSCĐ", "TS02", "O to thue tai chinh", "Phuong tien", "Van phong", 240_000_000, "01/07/2025", 48, 30_000_000, "212", "2142", "", "", ""],
        ["CCDC", "CC01", "Ban ghe", "Noi that", "Van phong", 24_000_000, "01/07/2025", 24, 6_000_000, "", "", "", 10, "bo"]]
UPD = ["Loại", "Mã tài sản", "Tên tài sản", "Nguyên giá", "Ngày bắt đầu tính", "Số tháng"]   # ô trống: giữ giá trị cũ
BAD = [["nha", "X1", "Sai loai", "", "", 1_000_000, "01/01/2025", 12, 0, "", "", "", "", ""],
       ["TSCĐ", "TS09", "So luong sai", "", "", 1_000_000, "01/01/2025", 12, 0, "", "", "", 2, ""],
       ["CCDC", "CC09", "Thieu nguyen gia", "", "", "", "01/01/2025", 12, 0, "", "", "", "", ""]]


def kh(m):
    pv = call("GET", f"/period-end/preview?job=depreciation&year=2026&month={m}")
    return sorted((l["debit"], l["credit"], l["amount"]) for l in pv["lines"])


def ob(r242):
    return imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["2112", 120_000_000, ""], ["2141", "", 24_000_000], ["212", 240_000_000, ""],
                                                                          ["2142", "", 30_000_000], ["242", r242, ""], ["4111", "", 306_000_000 + r242]]), True)


if step == "run":
    cid = call("POST", "/companies", {"code": "T171", "name": "Don vi thu TSCD dau ky", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    # 1) Khai báo đầu kỳ: xem trước báo lỗi từng dòng, có lỗi thì không ghi.
    r = imp("assets", xlsx(COLS, GOOD + BAD), False)
    errs = {x["row"]: x["message"] for x in r["rows"] if x["action"] == "error"}
    check(r["created"] == 3 and r["errors"] == 3 and "TSCĐ hoặc CCDC" in errs[5] and "số lượng 1" in errs[6] and "Nguyên giá" in errs[7], f"xem trước: 3 mới, 3 lỗi ({errs})")
    r = imp("assets", xlsx(COLS, GOOD + BAD), True)
    check(not r["applied"] and sql(f"select count(*) from fixed_assets where company_id = {cid}") == "0", "có lỗi: không ghi gì")
    r = imp("assets", xlsx(COLS, GOOD), True)
    check(r["applied"] and r["created"] == 3, "nhập 3 tài sản")
    a = {x["code"]: x for x in call("GET", "/assets")}
    check(a["TS01"]["asset_account"] == "2112" and a["TS01"]["dep_account"] == "2141" and a["TS01"]["expense_account"] == "6424" and a["TS01"]["prorate_by_day"]
          and a["CC01"]["asset_account"] == "242" and a["CC01"]["dep_account"] is None and float(a["CC01"]["quantity"]) == 10 and a["CC01"]["unit"] == "bo"
          and not a["CC01"]["prorate_by_day"] and float(a["TS02"]["accumulated"]) == 30_000_000, "mặc định TK, số lượng, theo ngày")
    r = imp("assets", xlsx(UPD, [["TSCĐ", "TS01", "May phat dien 200kVA", "", "", ""]]), True)
    a = {x["code"]: x for x in call("GET", "/assets")}
    check(r["updated"] == 1 and a["TS01"]["name"] == "May phat dien 200kVA" and float(a["TS01"]["original_cost"]) == 120_000_000, "cập nhật tên, giữ các cột khác")
    # 2) Đối chiếu với số dư đầu kỳ: 242 lệch rồi khớp.
    ob(17_000_000)
    chk = {x["account"]: x for x in call("GET", "/import/opening-check")["assets"]}
    check(chk["2112"]["matched"] and chk["2141"]["matched"] and chk["212"]["matched"] and chk["2142"]["matched"] and not chk["242"]["matched"]
          and float(chk["242"]["asset_value"]) == 18_000_000 and float(chk["242"]["gl_value"]) == 17_000_000 and chk["2112"]["assets"] == 1,
          f"đối chiếu: 242 lệch 18tr / 17tr ({chk['242']})")
    ob(18_000_000)
    check(all(x["matched"] for x in call("GET", "/import/opening-check")["assets"]), "đối chiếu: khớp hết")
    for m in (1, 2):
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})
    r = imp("assets", xlsx(UPD, [["TSCĐ", "TS01", "Doi ten", "", "", ""]]), False)
    check(r["errors"] == 1 and "đã phát sinh" in r["rows"][0]["message"], "đã khấu hao: không cập nhật qua Excel")
    # 3) Chuyển TSCĐ thuê tài chính thành sở hữu từ T3, giá mua lại 10tr.
    ts1, ts2 = a["TS01"]["id"], a["TS02"]["id"]
    body = {"date": "2026-03-10", "asset_account": "2113", "dep_account": "2141", "extra_cost": 10_000_000, "credit_account": "1111",
            "partner_id": None, "remaining_months": None, "description": None}
    call("POST", f"/assets/{ts1}/convert-lease", body, expect=400)                                   # không phải 212
    call("POST", f"/assets/{ts2}/convert-lease", {**body, "date": "2026-02-10"}, expect=400)          # T2 đã khấu hao
    call("POST", f"/assets/{ts2}/convert-lease", {**body, "asset_account": "2141"}, expect=400)      # TK nguyên giá sai
    vid = call("POST", f"/assets/{ts2}/convert-lease", body)["voucher_id"]
    gl = sql(f"select string_agg(debit_account || '/' || credit_account || ' ' || amount::bigint, ', ' order by amount desc) from voucher_lines where voucher_id = {vid}")
    check(gl == "2113/212 240000000, 2142/2141 40000000, 2113/1111 10000000", f"chứng từ chuyển: {gl}")
    a = {x["code"]: x for x in call("GET", "/assets")}
    check(a["TS02"]["asset_account"] == "2113" and a["TS02"]["dep_account"] == "2141" and float(a["TS02"]["original_cost"]) == 250_000_000
          and a["TS02"]["lease_account"] == "212" and a["TS02"]["converted_voucher_no"], "TS02: 2113 / 2141, nguyên giá 250tr")
    check(kh(3) == [("6424", "2141", 7_250_000)], f"KH T3: 2tr + (250 − 40) / 40 = 5,25tr, Có 2141 ({kh(3)})")
    # Khấu hao tháng trước tháng chuyển chạy lại vẫn ghi Có 2142.
    call("POST", "/period-end/undo", {"job": "depreciation", "year": 2026, "month": 2})
    check(kh(2) == [("6424", "2141", 2_000_000), ("6424", "2142", 5_000_000)], f"KH T2 chạy lại: TS02 vẫn Có 2142 ({kh(2)})")
    call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": 2})
    call("DELETE", f"/assets/{ts2}/revalue", expect=409)
    call("POST", f"/assets/{ts2}/convert-lease", body, expect=400)                                   # không còn là 212
    call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": 3})
    b2142 = int(float(sql(f"select coalesce(sum(credit - debit), 0) from ledger_entries where company_id = {cid} and account = '2142'"))) \
        + int(float(sql(f"select coalesce(sum(credit - debit), 0) from opening_balances where company_id = {cid} and account = '2142'")))
    check(b2142 == 0, f"2142 (đầu kỳ + phát sinh) về 0 sau khi chuyển ({b2142})")
    call("DELETE", f"/assets/{ts2}/convert-lease", expect=400)                                       # đã khấu hao T3
    call("POST", "/period-end/undo", {"job": "depreciation", "year": 2026, "month": 3})
    call("DELETE", f"/assets/{ts2}/convert-lease")
    a = {x["code"]: x for x in call("GET", "/assets")}
    check(a["TS02"]["asset_account"] == "212" and a["TS02"]["dep_account"] == "2142" and float(a["TS02"]["original_cost"]) == 240_000_000
          and a["TS02"]["converted_month"] is None and sql(f"select count(*) from vouchers where id = {vid}") == "0", "huỷ chuyển: trở lại 212 / 2142, 240tr, xoá chứng từ")
    check(kh(3) == [("6424", "2141", 2_000_000), ("6424", "2142", 5_000_000)], "huỷ: KH T3 lại Có 2142")
    print("XONG")
elif step == "ui":
    # Dữ liệu cho tests/live/ui/erp-171-shot.js: 3 tài sản đầu kỳ + số dư khớp, khấu hao T1–T2.
    cid = call("POST", "/companies", {"code": "T171", "name": "Don vi thu TSCD dau ky", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("assets", xlsx(COLS, GOOD), True)
    ob(18_000_000)
    for m in (1, 2):
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})
    print("cid", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from depreciation_lines where company_id = {cid}; delete from opening_balances where company_id = {cid}; update fixed_assets set increase_voucher_id = null, disposal_voucher_id = null where company_id = {cid}; delete from asset_conversions where asset_id in (select id from fixed_assets where company_id = {cid}); delete from asset_revaluations where asset_id in (select id from fixed_assets where company_id = {cid}); delete from vouchers where company_id = {cid}; delete from fixed_assets where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
