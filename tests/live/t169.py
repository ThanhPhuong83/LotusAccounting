# Thử live: CCDC theo số lượng — tách khi điều chuyển / ghi giảm một phần (tháng bắt đầu chia thẳng, sau đó chia theo tỷ lệ cùng số kỳ còn lại),
# phân bổ đúng tổng, sổ S22 theo số lượng, báo cáo tăng giảm bù trừ, kiểm kê theo số lượng, các chặn, huỷ tách.
# Chạy: python -I tests/live/t169.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state169.json")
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
            "prorate_by_day": False, "quantity": None, "unit": None}



def pb(m):
    pv = call("GET", f"/period-end/preview?job=allocation&year=2026&month={m}")
    return [(l["debit"], l["credit"], l["amount"]) for l in pv["lines"]]


if step == "run":
    cid = call("POST", "/companies", {"code": "T169", "name": "Don vi thu CCDC theo so luong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    check(sql(f"select count(*) from accounts where company_id = {cid} and code in ('6421', '1111')") == "2", "có TK 6421, 1111")
    body = asset("CC1", "Ban lam viec", 12_000_000, "2026-01-01", 12, "CCDC", "Van phong", kind="tool")
    body["quantity"] = 10; body["unit"] = "cai"
    a = call("POST", "/assets", body)["id"]
    ts = call("POST", "/assets", asset("TS1", "O to", 120_000_000, "2026-01-01", 120, "TSCD", "Van phong"))["id"]
    call("POST", f"/assets/{a}/increase", {"date": "2026-01-01", "credit_account": "1111", "partner_id": None, "vat_amount": None, "vat_rate": None, "description": None})
    call("POST", f"/assets/{ts}/transfer", {"date": "2026-01-10", "department": "Kho", "expense_account": None, "job_id": None, "reason": None, "quantity": 0.5}, expect=400)
    call("POST", f"/assets/{a}/transfer", {"date": "2026-01-10", "department": "Kho", "expense_account": "6421", "job_id": None, "reason": None, "quantity": 10.5}, expect=400)
    # 1) Tách trong tháng bắt đầu (chưa phân bổ): chia thẳng giá trị, cùng ngày bắt đầu / số tháng.
    b = call("POST", f"/assets/{a}/transfer", {"date": "2026-01-10", "department": "Kho", "expense_account": "6421", "job_id": None, "reason": None, "quantity": 2})["split_id"]
    rows = {r["id"]: r for r in call("GET", "/assets?kind=tool")}
    check(float(rows[a]["quantity"]) == 8 and float(rows[a]["original_cost"]) == 9_600_000, "CC1 còn 8 cái, 9,6tr")
    check(rows[b]["code"] == "CC1-1" and float(rows[b]["quantity"]) == 2 and float(rows[b]["original_cost"]) == 2_400_000
          and rows[b]["department"] == "Kho" and rows[b]["split_from_code"] == "CC1" and rows[b]["increase_voucher_no"] == rows[a]["increase_voucher_no"],
          "CC1-1: 2 cái, 2,4tr, Kho, cùng CT ghi tăng")
    check(sorted(pb(1)) == [("6421", "242", 200_000), ("6424", "242", 800_000)], f"T1: 800k + 200k ({pb(1)})")
    for m in (1, 2):
        call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": m})
    call("PUT", f"/assets/{a}", {**asset("CC1", "Ban lam viec", 9_600_000, "2026-01-01", 12, "CCDC", "Van phong", kind="tool"), "quantity": 9, "unit": "cai"}, expect=409)
    # 2) Tách sau khi đã phân bổ: 3 / 8 cái sang Xưởng từ T3 — luỹ kế 1,6tr, còn 8tr / 10 kỳ.
    call("POST", f"/assets/{a}/transfer", {"date": "2026-02-15", "department": "Xuong", "expense_account": "6421", "job_id": None, "reason": None, "quantity": 3}, expect=400)
    c = call("POST", f"/assets/{a}/transfer", {"date": "2026-03-15", "department": "Xuong", "expense_account": "6421", "job_id": None, "reason": None, "quantity": 3, "new_code": "CC1-X"})["split_id"]
    rows = {r["id"]: r for r in call("GET", "/assets?kind=tool")}
    check(float(rows[c]["original_cost"]) == 3_600_000 and float(rows[c]["accumulated"]) == 600_000 and float(rows[c]["residual"]) == 3_000_000,
          f"CC1-X: 3,6tr, đã phân bổ 600k ({rows[c]['accumulated']})")
    check(float(rows[a]["original_cost"]) == 6_000_000 and float(rows[a]["accumulated"]) == 1_000_000 and float(rows[a]["quantity"]) == 5,
          f"CC1: 5 cái, 6tr, đã phân bổ 1tr ({rows[a]['accumulated']})")
    check(sorted(pb(3)) == [("6421", "242", 500_000), ("6424", "242", 500_000)], f"T3: CC1 500k; CC1-1 200k + CC1-X 300k ({pb(3)})")
    # 3) Ghi giảm 1 / 5 cái cùng tháng: xem trước không tạo gì; giá trị còn lại 1tr vào chi phí.
    n0 = sql(f"select count(*) from fixed_assets where company_id = {cid}")
    pv = call("POST", f"/assets/{a}/disposal/preview", {"date": "2026-03-20", "loss_account": "6424", "description": None, "quantity": 1})
    check(float(pv["residual"]) == 1_000_000 and float(pv["accumulated"]) == 200_000, f"xem trước: còn lại 1tr ({pv['residual']})")
    check(sql(f"select count(*) from fixed_assets where company_id = {cid}") == n0, "xem trước không tạo CCDC tách")
    r = call("POST", f"/assets/{a}/disposal", {"date": "2026-03-20", "loss_account": "6424", "description": None, "quantity": 1})
    gg = sql(f"select string_agg(debit_account || '/' || credit_account || ' ' || amount::bigint, ', ') from voucher_lines where voucher_id = {r['voucher_id']}")
    check(gg == "6424/242 1000000", f"GG: Nợ 6424 / Có 242 1tr ({gg})")
    d = int(sql(f"select id from fixed_assets where company_id = {cid} and disposal_voucher_id = {r['voucher_id']}"))
    check(sql(f"select code || ' ' || quantity::int from fixed_assets where id = {d}") == "CC1-2 1", "CCDC ghi giảm là CC1-2 (1 cái)")
    check(sorted(pb(3)) == [("6421", "242", 500_000), ("6424", "242", 400_000)], f"T3 sau ghi giảm: CC1 400k ({pb(3)})")
    # Chặn: huỷ "đánh giá lại" lần tách, xoá CCDC tách, huỷ ghi tăng CCDC gốc / tách, TSCĐ tách.
    call("DELETE", f"/assets/{a}/revalue", expect=409)
    call("DELETE", f"/assets/{c}/revalue", expect=409)
    call("DELETE", f"/assets/{c}", expect=409)
    call("DELETE", f"/assets/{a}", expect=409)
    call("DELETE", f"/assets/{a}/increase", expect=409)
    call("DELETE", f"/assets/{b}/increase", expect=409)
    call("DELETE", f"/assets/{c}/split", expect=409)          # CC1 đã tách tiếp (CC1-2) sau CC1-X
    call("DELETE", f"/assets/{a}/split", expect=404)
    h = call("GET", f"/assets/{a}/history")
    check([s["code"] for s in h["splits"]] == ["CC1-1", "CC1-X", "CC1-2"], "lịch sử: 3 lần tách")
    # Kiểm kê ngày 01/02: CC1 sổ sách 8 (gồm phần tách sau đó), CC1-1 2.
    k = call("POST", "/asset-counts", {"date": "2026-02-01", "kind": "tool", "department": None, "description": None, "members": None})["id"]
    kl = {l["asset_id"]: l for l in call("GET", f"/asset-counts/{k}")["lines"]}
    check(sorted(kl) == sorted([a, b]) and float(kl[a]["book_quantity"]) == 8 and float(kl[b]["book_quantity"]) == 2, "kiểm kê: CC1 8, CC1-1 2")
    call("PUT", f"/asset-counts/{k}", {"description": None, "members": None, "lines": [
        {"asset_id": a, "status": "ok", "location": None, "note": None, "actual_quantity": 7},
        {"asset_id": b, "status": "ok", "location": None, "note": None, "actual_quantity": 2}]})
    kr = [x for x in call("GET", "/asset-counts?from=2026-01-01&to=2026-12-31") if x["id"] == k][0]
    check(int(kr["short"]) == 1, "biên bản: 1 dòng thiếu")
    call("DELETE", f"/assets/{b}/split", expect=409)          # CC1-1 đã phân bổ, đã kiểm kê
    call("DELETE", f"/asset-counts/{k}")
    for m in range(3, 13):
        call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": m})
    exp = int(float(sql(f"select coalesce(sum(debit), 0) from ledger_entries where company_id = {cid} and account in ('6421', '6424')")))
    bal = int(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account = '242'")))
    check(exp == 12_000_000 and bal == 0, f"cả năm: chi phí 12tr, 242 về 0 ({exp}, {bal})")
    # S22: Văn phòng tăng 10 cái 12tr, giảm 2 + 3 (điều chuyển) + 1 (ghi giảm), cuối năm 4 cái 4,8tr.
    u = call("GET", "/reports/asset-usage?year=2026&kind=tool")
    dp = {x["department"]: x for x in u["departments"]}
    vp = dp["Van phong"]
    check((float(vp["increase_count"]), float(vp["increase_cost"]), float(vp["decrease_count"]), float(vp["decrease_cost"]),
           float(vp["close_count"]), float(vp["close_cost"])) == (10, 12_000_000, 6, 7_200_000, 4, 4_800_000), f"S22 Văn phòng ({vp})")
    check((float(dp["Kho"]["increase_count"]), float(dp["Kho"]["close_cost"]), float(dp["Xuong"]["increase_count"]), float(dp["Xuong"]["close_cost"]))
          == (2, 2_400_000, 3, 3_600_000), "S22 Kho 2 cái 2,4tr; Xưởng 3 cái 3,6tr")
    kinds = sorted((x["department"], x["event_kind"], float(x["quantity"])) for x in u["rows"])
    check(("Van phong", "start", 10.0) in kinds and ("Kho", "transfer_in", 2.0) in kinds and ("Van phong", "disposal", 1.0) in kinds
          and not any(k2 == "start" and dep != "Van phong" for dep, k2, _ in kinds), f"S22 dòng: {kinds}")
    mv = call("GET", "/reports/asset-movement?kind=tool&from=2026-01-01&to=2026-12-31")
    tot = {k2: sum(float(x[k2]) for x in mv) for k2 in ("increase_cost", "reval_cost", "decrease_cost", "close_cost", "depreciation")}
    check(tot == {"increase_cost": 12_000_000, "reval_cost": 0, "decrease_cost": 1_200_000, "close_cost": 10_800_000, "depreciation": 11_000_000},
          f"tăng giảm CCDC: tăng 12tr, tách bù trừ 0, giảm 1,2tr ({tot})")
    # Huỷ: phải huỷ phân bổ từ tháng tách; huỷ theo thứ tự ngược.
    call("DELETE", f"/assets/{d}/split", expect=400)
    for m in range(12, 2, -1):
        call("POST", "/period-end/undo", {"job": "allocation", "year": 2026, "month": m})
    call("DELETE", f"/assets/{d}/split")
    check(sql(f"select count(*) from vouchers where id = {r['voucher_id']}") == "0", "huỷ tách CC1-2: xoá chứng từ ghi giảm")
    call("DELETE", f"/assets/{c}/split")
    rows = {r2["id"]: r2 for r2 in call("GET", "/assets?kind=tool")}
    check(float(rows[a]["quantity"]) == 8 and float(rows[a]["original_cost"]) == 9_600_000 and float(rows[a]["accumulated"]) == 1_600_000,
          "CC1 trở lại 8 cái, 9,6tr, đã phân bổ 1,6tr")
    call("DELETE", f"/assets/{b}/split", expect=409)          # CC1-1 đã phân bổ T1, T2
    for m in (2, 1):
        call("POST", "/period-end/undo", {"job": "allocation", "year": 2026, "month": m})
    call("DELETE", f"/assets/{b}/split")
    rows = {r2["id"]: r2 for r2 in call("GET", "/assets?kind=tool")}
    check(list(rows) == [a] and float(rows[a]["quantity"]) == 10 and float(rows[a]["original_cost"]) == 12_000_000, "CC1 trở lại 10 cái, 12tr")
    check(pb(1) == [("6424", "242", 1_000_000)], "T1 lại 1tr")
    call("DELETE", f"/assets/{a}/increase")
    print("XONG")
elif step == "ui":
    # Dữ liệu cho tests/live/ui/erp-169-shot.js: CC1 10 cái, phân bổ T1–T2, tách 3 cái sang Xưởng từ T3.
    cid = call("POST", "/companies", {"code": "T169", "name": "Don vi thu CCDC theo so luong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    body = asset("CC1", "Ban lam viec", 12_000_000, "2026-01-01", 12, "CCDC", "Van phong", kind="tool")
    body["quantity"] = 10; body["unit"] = "cai"
    a = call("POST", "/assets", body)["id"]
    for m in (1, 2):
        call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": m})
    call("POST", f"/assets/{a}/transfer", {"date": "2026-03-15", "department": "Xuong", "expense_account": "6421", "job_id": None, "reason": None, "quantity": 3})
    print("cid", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from depreciation_lines where company_id = {cid}; delete from asset_counts where company_id = {cid}; update fixed_assets set increase_voucher_id = null, disposal_voucher_id = null, split_from_id = null where company_id = {cid}; delete from asset_revaluations where asset_id in (select id from fixed_assets where company_id = {cid}); delete from vouchers where company_id = {cid}; delete from fixed_assets where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
