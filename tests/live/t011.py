import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"Content-Type": "application/json", "X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state011.json")
OUT = os.path.dirname(os.path.abspath(__file__))
PSQL = r"C:\Program Files\PostgreSQL\17\bin\psql.exe"


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


st = json.load(open(SP)) if os.path.exists(SP) else {"vouchers": [], "jobs": [], "asset": None, "costing": False, "dep": [], "rev": False, "tr": False, "linked": False, "texts": False, "company": False}


def save():
    json.dump(st, open(SP, "w"))


def call(method, path, body=None, expect=200, raw=False):
    req = urllib.request.Request(B + path, method=method, headers=H,
                                 data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req) as r:
            code, data = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, data = e.code, e.read()
    txt = data.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save()
        sys.exit(1)
    if raw:
        return data
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save()
        sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def line(dr, cr, amt, job=None, partner=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": "Thu 011", "partner_id": partner, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    r = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                   "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu 011",
                                   "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                   "attachments_count": 0, "post": True, "lines": lines})
    st["vouchers"].append(r["id"]); save()
    return r["id"]


def job_bal(acc_like, month_end):
    return sql(f"select coalesce(job_id,0)||':'||sum(debit-credit) from ledger_entries where company_id=1 and account like '{acc_like}' "
               f"and posting_date <= '{month_end}' group by job_id having sum(debit-credit)<>0 order by 1")


if step == "costing":
    ja = call("POST", "/jobs", {"code": "T011A", "name": "Vu viec thu A", "is_active": True})["id"]
    st["jobs"].append(ja); save()
    jb = call("POST", "/jobs", {"code": "T011B", "name": "Vu viec thu B", "is_active": True})["id"]
    st["jobs"].append(jb); save()
    pk("2026-03-15", [line("621", "3341", 600_000, ja), line("621", "3341", 200_000, jb), line("622", "3341", 300_000),
                      line("6271", "3341", 100_000)])
    info = call("GET", "/costing?year=2026&month=3")
    check(len(info["cost_entries"]) == 5, f"chi phí theo vụ việc: {[(c['account'], c['job_code'], c['amount']) for c in info['cost_entries']]}")
    prod = lambda q, coef=1, norm=None: {"item_id": 3, "warehouse_id": 1, "quantity": q, "coefficient": coef, "norm_cost": norm}
    body = {"year": 2026, "month": 3, "wip_closing": 0, "products": [], "mode": "job", "alloc_method": "coefficient", "wip_method": "material",
            "shared_basis": "621", "pools": [
                {"job_id": ja, "wip_closing": 0, "wip_quantity": 2, "products": [prod(8)]},
                {"job_id": jb, "wip_closing": 0, "wip_quantity": 0, "products": [prod(5)]}]}
    # chưa có căn cứ: phân bổ theo 622 mà vụ việc không có 622 → 400
    call("POST", "/costing/preview", {**body, "shared_basis": "622"}, 400)
    pv = call("POST", "/costing/preview", body)
    a, b = pv["pools"]
    print("A", {k: a[k] for k in ("direct_cost", "shared_cost", "wip_closing", "total")}, "B", {k: b[k] for k in ("direct_cost", "shared_cost", "total")})
    # chung = 7.000.000 (621 sẵn có, không vụ việc) + 300.000 + 100.000 = 7,4 tr, theo 621 (600:200) → A 5,55 tr, B 1,85 tr
    # A: dở dang theo NVL = (600.000 + 7 tr × 0,75) × 2 / (8 + 2) = 1.170.000
    check(a["shared_cost"] == 5_550_000 and b["shared_cost"] == 1_850_000, "phân bổ chi phí chung theo 621")
    check(a["wip_closing"] == 1_170_000, "dở dang theo NVL trực tiếp")
    check(a["total"] == 4_980_000 and b["total"] == 2_050_000, "giá thành từng vụ việc")
    r = call("POST", "/costing/run", body)
    st["costing"] = True; save()
    check(r["total"] == 7_030_000, "tổng giá thành")
    # sau kết chuyển: TK 62x về 0 cho mọi vụ việc; 154 chỉ còn dở dang vụ việc A
    check(job_bal("62%", "2026-03-31") == "", "62x về 0 theo từng vụ việc")
    check(job_bal("154%", "2026-03-31") == f"{ja}:1170000.00", f"154 theo vụ việc: {job_bal('154%', '2026-03-31')}")
    nk = sql(f"select count(*)||'/'||sum(quantity) from trade_lines where voucher_id = {r['nk_voucher_id']}")
    check(nk == "2/13.000", f"phiếu nhập kho thành phẩm {nk}")
    info = call("GET", "/costing?year=2026&month=3")
    check(info["run"]["detail"]["mode"] == "job" and len(info["run"]["detail"]["pools"]) == 2, "lưu chi tiết theo vụ việc")
    # xem trước khi đã chạy vẫn ra số trước khi chạy
    pv2 = call("POST", "/costing/preview", body)
    check(pv2["total"] == 7_030_000, "xem trước sau khi chạy")
    # định mức
    pv3 = call("POST", "/costing/preview", {**body, "alloc_method": "norm", "pools": [
        {"job_id": ja, "wip_closing": 0, "wip_quantity": 0, "products": [prod(10, norm=50), {**prod(20, norm=25), "warehouse_id": 2}]},
        {"job_id": jb, "wip_closing": 0, "wip_quantity": 0, "products": [prod(5, norm=10)]}]})
    pa = pv3["pools"][0]["products"]
    check(pa[0]["amount"] == pa[1]["amount"] == 3_075_000, f"phân bổ theo định mức {[p['amount'] for p in pa]}")
    # giản đơn như cũ
    pv4 = call("POST", "/costing/preview", {"year": 2026, "month": 3, "wip_closing": 100_000, "products": [prod(10)]})
    check(pv4["total"] == 8_100_000, f"giản đơn {pv4['total']}")

elif step == "steps":
    s1 = call("POST", "/jobs", {"code": "T012S1", "name": "Buoc 1 cat", "is_active": True})["id"]
    st["jobs"].append(s1); save()
    s2 = call("POST", "/jobs", {"code": "T012S2", "name": "Buoc 2 may", "is_active": True})["id"]
    st["jobs"].append(s2); save()
    pk("2026-03-15", [line("621", "3341", 1_000_000, s1), line("622", "3341", 200_000, s1), line("622", "3341", 300_000, s2)])
    prod = {"item_id": 3, "warehouse_id": 1, "quantity": 20, "coefficient": 1, "norm_cost": None}
    body = {"year": 2026, "month": 3, "wip_closing": 0, "products": [], "mode": "step", "alloc_method": "coefficient", "wip_method": "material",
            "shared_basis": "direct", "pools": [
                {"job_id": s1, "wip_closing": 0, "wip_quantity": 5, "output_quantity": 20, "products": []},
                {"job_id": s2, "wip_closing": 0, "wip_quantity": 0, "products": [prod]}]}
    call("POST", "/costing/preview", {**body, "pools": body["pools"][:1]}, 400)
    pv = call("POST", "/costing/preview", body)
    a, b = pv["pools"]
    print("B1", {k: a[k] for k in ("direct_cost", "shared_cost", "wip_closing", "total", "transfer_out")})
    print("B2", {k: b[k] for k in ("direct_cost", "shared_cost", "transfer_in", "total")})
    check(a["transfer_out"] == a["total"] == b["transfer_in"], "BTP bước 1 chuyển hết sang bước 2")
    check(pv["total"] == b["total"] and len(pv["products"]) == 1 and pv["products"][0]["amount"] == b["total"], "chỉ bước cuối nhập kho")
    r = call("POST", "/costing/run", body)
    st["costing"] = True; save()
    check(job_bal("62%", "2026-03-31") == "", "62x về 0 theo từng vụ việc")
    bal = job_bal("154%", "2026-03-31")
    check(bal == f"{s1}:{a['wip_closing']:.2f}", f"154 chỉ còn dở dang bước 1: {bal}")
    mv = sql(f"select count(*) from voucher_lines where voucher_id = {r['gt_voucher_id']} and debit_account = '154' and credit_account = '154' and job_id = {s2} and credit_job_id = {s1}")
    check(mv == "1", "bút toán chuyển BTP 154 → 154")
    check(r["total"] == b["total"], f"tổng giá thành {r['total']}")

elif step == "asset":
    sup = 4
    v = pk("2026-04-05", [line("2112", "331", 120_000_000, None, sup)])
    a = call("POST", "/assets", {"kind": "fixed", "code": "T011TS", "name": "May thu 011", "asset_account": "2112", "dep_account": "2141",
                                 "expense_account": "6424", "original_cost": 120_000_000, "start_date": "2026-04-05", "months": 120,
                                 "accumulated_opening": 0, "prorate_by_day": False})
    st["asset"] = a["id"]; save()
    aid = a["id"]
    src = call("GET", f"/assets/{aid}/increase-sources")
    check(any(s["voucher_id"] == v for s in src), "chứng từ mua có trong danh sách nguồn ghi tăng")
    call("POST", f"/assets/{aid}/increase-link", {"voucher_id": v})
    st["linked"] = True; save()
    call("POST", f"/assets/{aid}/increase-link", {"voucher_id": v}, (400, 409))
    for m in (4, 5):
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})
        st["dep"].append(m); save()
    dep = sql(f"select sum(l.amount) from depreciation_lines l where l.asset_id = {aid}")
    check(dep == "2000000.00", f"khấu hao 04–05 = 2 triệu ({dep})")
    # đánh giá lại từ 06/2026: nguyên giá 150 tr, hao mòn 30 tr, còn 100 tháng → 1,2 tr/tháng
    call("POST", f"/assets/{aid}/revalue", {"date": "2026-05-20", "new_cost": 150_000_000, "new_accumulated": 30_000_000,
                                            "remaining_months": 100, "reason": "thu"}, 400)  # tháng 05 đã trích → từ chối
    call("POST", f"/assets/{aid}/revalue", {"date": "2026-06-01", "new_cost": 150_000_000, "new_accumulated": 30_000_000,
                                            "remaining_months": 100, "reason": "thu"})
    st["rev"] = True; save()
    dl = sql(f"select string_agg(debit_account||'/'||credit_account||'='||amount, ' ' order by line_no) from voucher_lines where voucher_id = "
             f"(select voucher_id from asset_revaluations where asset_id = {aid})")
    print("DL:", dl)
    # điều chuyển từ 07/2026 sang 6422
    call("POST", f"/assets/{aid}/transfer", {"date": "2026-07-01", "department": "Kho", "expense_account": "6422", "job_id": None, "reason": "thu"})
    st["tr"] = True; save()
    for m in (6, 7):
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})
        st["dep"].append(m); save()
    rows = sql(f"select string_agg(to_char(l.year,'FM0000')||'-'||to_char(l.month,'FM00')||':'||l.amount, ' ' order by l.year, l.month) from depreciation_lines l where l.asset_id = {aid}")
    print("khấu hao:", rows)
    check(rows.endswith("2026-06:1200000.00 2026-07:1200000.00"), "khấu hao sau đánh giá lại 1,2 tr/tháng")
    acc = sql(f"select string_agg(distinct v.voucher_date::text||' '||le.account, ',') from ledger_entries le join vouchers v on v.id = le.voucher_id "
              f"where v.voucher_type = 'KH' and le.account like '642%' and v.voucher_date >= '2026-06-01' and v.voucher_date <= '2026-07-31'")
    print("TK chi phí KH:", acc)
    check("2026-06-30 6424" in acc and "2026-07-31 6422" in acc, "điều chuyển: tháng 06 theo TK cũ, tháng 07 theo TK mới")
    lst = next(x for x in call("GET", "/assets?kind=fixed&date=2026-07-31") if x["id"] == aid)
    print({k: lst.get(k) for k in ("accumulated", "residual", "monthly", "increase_linked", "revalued_month", "transferred_month")})
    hist = call("GET", f"/assets/{aid}/history")
    print("history keys", list(hist.keys()) if isinstance(hist, dict) else hist)
    # sửa nguyên giá sau đánh giá lại → chặn
    row = lst
    body = {k: row[k] for k in ["kind", "code", "name", "category", "asset_account", "dep_account", "expense_account", "department", "job_id",
                                "original_cost", "months", "accumulated_opening", "disposal_date", "note", "prorate_by_day"]}
    body["start_date"] = row["start_date"][:10]
    call("PUT", f"/assets/{aid}", {**body, "original_cost": 130_000_000}, 400)
    call("DELETE", f"/assets/{aid}", None, (400, 409))

elif step == "reports":
    fs = call("GET", "/reports/financial?code=B01&from=2026-01-01&to=2026-12-31")
    lines = {l["code"]: l["current"] for l in fs["lines"] if l["code"]}
    print({k: lines.get(k) for k in ("122", "137", "149", "254", "270", "440")})
    check(lines.get("270") == lines.get("440"), "B01 cân")
    n = call("GET", "/reports/financial-notes?from=2026-01-01&to=2026-12-31")
    eq = next(s for s in n["sections"] if s["no"] == "8")
    print("vốn CSH:", eq["columns"])
    check(len(n["texts"]) == 5 and all(t["is_default"] for t in n["texts"]), "phần lời gợi ý")
    call("PUT", "/reports/financial-notes/texts", {"year": 2026, "items": [{"key": "operation", "content": "1. Hình thức sở hữu vốn: công ty TNHH\n2. Lĩnh vực: thương mại"}]})
    st["texts"] = True; save()
    call("PUT", "/reports/financial-notes/texts", {"year": 2026, "items": [{"key": "xx", "content": "a"}]}, 400)
    n = call("GET", "/reports/financial-notes?from=2026-01-01&to=2026-12-31")
    check(not n["texts"][0]["is_default"] and "TNHH" in n["texts"][0]["content"], "lưu phần lời")
    x = call("GET", "/reports/financial-notes/xlsx?from=2026-01-01&to=2026-12-31", raw=True)
    open(os.path.join(OUT, "b09.xlsx"), "wb").write(x)
    p = call("GET", "/reports/financial-notes/pdf?from=2026-01-01&to=2026-12-31", raw=True)
    open(os.path.join(OUT, "b09.pdf"), "wb").write(p)
    check(x[:2] == b"PK" and p[:4] == b"%PDF", f"B09 Excel {len(x)} B, PDF {len(p)} B")
    call("PUT", "/reports/financial-notes/texts", {"year": 2026, "items": [{"key": "operation", "content": ""}]})
    st["texts"] = False; save()
    # XML tờ khai
    call("GET", "/tax/vat-return/xml?from=2026-01-01&to=2026-01-31", None, 400)  # chưa có MST
    sql("update companies set tax_code = '0109999999', address = 'Ha Noi' where id = 1")
    st["company"] = True; save()
    call("GET", "/tax/vat-return/xml?from=2026-01-01&to=2026-02-15", None, 400)
    xml = call("GET", "/tax/vat-return/xml?from=2026-01-01&to=2026-01-31", raw=True)
    open(os.path.join(OUT, "01gtgt.xml"), "wb").write(xml)
    vr = call("GET", "/tax/vat-return?from=2026-01-01&to=2026-01-31")
    s = xml.decode("utf-8")
    check("<mst>0109999999</mst>" in s and f"<ct28>{int(vr['values']['28'])}</ct28>" in s, "XML khớp tờ khai [28]")
    call("GET", "/tax/vat-return/xml?from=2026-01-01&to=2026-03-31", raw=True)
    sql("update companies set tax_code = null, address = null where id = 1")
    st["company"] = False; save()

elif step == "clean":
    if st.get("company"):
        sql("update companies set tax_code = null, address = null where id = 1"); st["company"] = False
    if st.get("texts"):
        sql("delete from fs_note_texts where company_id = 1"); st["texts"] = False
    for m in sorted(set(st["dep"]), reverse=True):
        call("POST", "/period-end/undo", {"job": "depreciation", "year": 2026, "month": m}, (200, 404))
    st["dep"] = []; save()
    aid = st.get("asset")
    if aid:
        if st.get("tr"):
            call("DELETE", f"/assets/{aid}/transfer", None, (200, 404)); st["tr"] = False
        if st.get("rev"):
            call("DELETE", f"/assets/{aid}/revalue", None, (200, 404)); st["rev"] = False
        if st.get("linked"):
            call("DELETE", f"/assets/{aid}/increase", None, (200, 404)); st["linked"] = False
        call("DELETE", f"/assets/{aid}", None, (200, 404)); st["asset"] = None
        save()
    if st.get("costing"):
        call("DELETE", "/costing?year=2026&month=3", None, (200, 404)); st["costing"] = False; save()
    for v in reversed(st["vouchers"]):
        call("POST", f"/vouchers/{v}/unpost", None, (200, 400, 404))
        call("DELETE", f"/vouchers/{v}", None, (200, 404))
    st["vouchers"] = []; save()
    for j in st["jobs"]:
        call("DELETE", f"/jobs/{j}", None, (200, 204, 404))
    st["jobs"] = []; save()
    print(sql("select sum(debit)||'/'||sum(credit)||' '||count(*) from ledger_entries where company_id=1"))
    print(sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"))
    print(sql("select (select count(*) from fixed_assets)||' '||(select count(*) from depreciation_lines)||' '||(select count(*) from period_jobs)||' '||(select count(*) from asset_revaluations)||' '||(select count(*) from asset_transfers)||' '||(select count(*) from fs_note_texts)||' '||(select count(*) from jobs)"))
    print(sql("select coalesce(tax_code,'null')||' '||coalesce(address,'null') from companies where id=1"))
    os.remove(SP)
