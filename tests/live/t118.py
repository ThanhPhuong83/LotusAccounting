import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: hợp nhất B01 / B02 / B03 có loại trừ — lãi nội bộ chưa thực hiện trong hàng tồn kho, lãi nội bộ trong TSCĐ, đầu tư – vốn góp,
# dòng tiền nội bộ, thuế TNDN hoãn lại (20 %), khấu hao trên lãi nội bộ khi CON lập thẻ TSCĐ liên kết hoá đơn mua máy. ME mua 100 HANG × 600.000 + 1 MAY 150 tr của NCC ngoài, bán CON 50 HANG × 1 tr (lãi 40 %) + MAY 200 tr (CON ghi 211, lãi 25 %);
# CON bán 20 HANG ra ngoài × 1,5 tr → còn 30 HANG của ME (lãi chưa thực hiện 12 tr). ME góp vốn CON 400 tr (221 / 4111 theo đối tượng); CON trả ME 100 tr.
# (Phần trợ giúp chép từ t054.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state118.json")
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


def pk(date, debit, credit, amount, desc, partner=None):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]}


def adj(year, quarter, kind, amount, desc="x", expect=200):
    return call("POST", "/tax/cit-adjustments", {"year": year, "quarter": quarter, "kind": kind, "description": desc, "amount": amount, "account": None, "source": None}, expect=expect)


def raw_post(path, body):
    req = urllib.request.Request(B + path, method="POST", headers={**H, "Content-Type": "application/json"}, data=json.dumps(body).encode())
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def vals(a):
    return {l["code"]: l["value"] for l in a["lines"]}




def raw_get_full(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def ln(item, price, vat):
    return {"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": 1, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def tv(t, date, partner, lines):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Ban hang", "header_account": "131",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": None}


def pkvat(date, amount, base, desc, partner):
    v = pk(date, "131", "33311", amount, desc, partner)
    v["lines"][0]["vat_rate"] = 8
    v["lines"][0]["vat_base"] = base
    return v



def loan(code, amount, rate, start, term, method, accrue=True, end=None, expect=200, **kw):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": kw.get("lender"), "account": "3411", "currency": "VND", "amount": amount,
         "interest_rate": rate, "start_date": start, "end_date": end, "opening_balance": 0, "repayment_method": method, "term_months": term,
         "payment_day": kw.get("day"), "accrue_interest": accrue, "note": None, "is_active": True}
    return call("POST", "/loans", b, expect=expect)


def pkl(date, debit, credit, amount, desc, loan_id):
    v = pk(date, debit, credit, amount, desc)
    v["lines"][0]["loan_id"] = loan_id
    return v


def lines_of(vid):
    return sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint||' L'||coalesce(loan_id::text,'-'), ', ' order by line_no) from voucher_lines where voucher_id = {vid}")






def company(code, name, tax):
    return call("POST", "/companies", {"code": code, "name": name, "tax_code": tax, "address": None, "phone": None, "email": None,
                                       "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]


def setup(cid, partners, cash):
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], partners), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV", "Dich vu", "Lần", "Dịch vụ", 10]]), True)
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", cash, ""], ["4111", "", "", cash]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    return pid, int(sql(f"select id from items where company_id = {cid}"))


def fs(code, ids, frm="2026-01-01", to="2026-12-31", expect=200):
    return call("GET", f"/reports/financial-combined?code={code}&from={frm}&to={to}&companies={ids}", expect=expect)


def lnq(item, qty, price, vat=10, account=None):
    l = ln(item, price, vat)
    l["quantity"] = qty
    l["account"] = account
    return l


def tvh(t, date, partner, lines, header):
    v = tv(t, date, partner, lines)
    v["header_account"] = header
    return v


if step == "run":
    a = company("T118A", "Cong ty me ME", "0101000021"); st["cids"] = [a]; save()
    b = company("T118B", "Cong ty con CON", "0101000022"); st["cids"] = [a, b]; save()
    items = [["HANG", "Hang hoa", "Cái", "Hàng hoá", 10], ["MAY", "May dong goi", "Cái", "Hàng hoá", 10]]
    # ME
    H["X-Company-Id"] = str(a)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"],
                         [["KHCON", "Cong ty con CON", "x", "", "0101000022"], ["NCC9", "NCC ngoai", "", "x", "0109999991"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], items), True)
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 1_000_000_000, ""], ["4111", "", "", 1_000_000_000]]), True)
    pa = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {a}").splitlines())}
    ia = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {a}").splitlines())}
    call("POST", "/trade-vouchers", tvh("MH", "2026-02-01", pa["NCC9"], [lnq(ia["HANG"], 100, 600_000), lnq(ia["MAY"], 1, 150_000_000)], "331"))
    call("POST", "/trade-vouchers", tvh("HD", "2026-03-10", pa["KHCON"], [lnq(ia["HANG"], 50, 1_000_000), lnq(ia["MAY"], 1, 200_000_000)], "131"))
    call("POST", "/vouchers", pk("2026-04-01", "221", "1111", 400_000_000, "Gop von vao CON", pa["KHCON"]))
    call("POST", "/vouchers", pk("2026-05-05", "1111", "131", 100_000_000, "CON tra tien", pa["KHCON"]))
    # CON
    H["X-Company-Id"] = str(b)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"],
                         [["NCCME", "Cong ty me ME", "", "x", "0101000021"], ["KH9", "Khach ngoai", "x", "", "0109999992"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], items), True)
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 500_000_000, ""], ["4111", "", "", 500_000_000]]), True)
    pb = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {b}").splitlines())}
    ib = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {b}").splitlines())}
    mh_con = call("POST", "/trade-vouchers", tvh("MH", "2026-03-12", pb["NCCME"], [lnq(ib["HANG"], 50, 1_000_000), lnq(ib["MAY"], 1, 200_000_000, account="2112")], "331"))["id"]
    call("POST", "/vouchers", pk("2026-04-01", "1111", "4111", 400_000_000, "ME gop von", pb["NCCME"]))
    call("POST", "/vouchers", pk("2026-05-05", "331", "1111", 100_000_000, "Tra tien ME", pb["NCCME"]))
    call("POST", "/trade-vouchers", tvh("HD", "2026-06-01", pb["KH9"], [lnq(ib["HANG"], 20, 1_500_000)], "131"))
    H.pop("X-Company-Id", None)
    ids = f"{a},{b}"

    def rep(code):
        r = call("GET", f"/reports/financial-combined?code={code}&from=2026-01-01&to=2026-12-31&companies={ids}&eliminate=true")
        return r, {l["code"]: l for l in r["lines"] if l["code"]}

    # B01: hàng tồn kho −12 tr (30 HANG × 1 tr × 40 %), nguyên giá −50 tr (MAY 200 tr × 25 %), LNST −62 tr, đầu tư 251 / vốn góp 411 −400 tr,
    # công nợ 131 / 311 −175 tr (275 − 100 đã trả); tổng tài sản = tổng nguồn vốn.
    r1, L1 = rep("B01")
    for n in r1["elimination_notes"]:
        print("   ghi chú:", n)
    got = {c: L1[c]["elimination"] for c in ("141", "222", "262", "421b", "251", "411", "131", "311")}
    print("   B01 loại trừ:", got)
    check(got == {"141": -12e6, "222": -50e6, "262": 12.4e6, "421b": -49.6e6, "251": -400e6, "411": -400e6, "131": -175e6, "311": -175e6},
          "B01: tồn kho −12 tr, nguyên giá −50 tr, thuế hoãn lại +12,4 tr (62 × 20 %), LNST −49,6 tr, đầu tư / vốn góp −400 tr, công nợ −175 tr")
    check(L1["270"]["consolidated"] == L1["440"]["consolidated"], f"B01 hợp nhất cân: {L1['270']['consolidated']:,.0f}")
    check(any("chưa liên kết thẻ tài sản" in n for n in r1["elimination_notes"]) and any("lãi nội bộ chưa thực hiện 12.000.000" in n for n in r1["elimination_notes"]),
          "ghi chú lãi nội bộ tồn kho / tài sản")

    # B02: doanh thu −250 tr; giá vốn −50 (hàng) −150 (MAY bỏ giá vốn ME) +12 (lãi chưa thực hiện tăng) = −188 tr; lợi nhuận −62 tr.
    # Kiểm tra: nhóm chỉ bán ra ngoài 20 HANG × 1,5 tr = 30 tr, giá vốn nhóm 20 × 600.000 = 12 tr → lãi gộp 18 tr.
    r2, L2 = rep("B02")
    print("   B02:", {c: (L2[c]["total"], L2[c]["elimination"], L2[c]["consolidated"]) for c in ("01", "11", "20")})
    check(L2["01"]["elimination"] == -250e6 and L2["11"]["elimination"] == -188e6 and L2["20"]["consolidated"] == 18e6,
          "B02: doanh thu −250 tr, giá vốn −188 tr, lãi gộp hợp nhất 18 tr (= bán ra ngoài 30 tr − giá vốn nhóm 12 tr)")
    check(L2["20"]["elimination"] == -62e6, "B02 lợi nhuận giảm đúng 62 tr = lãi nội bộ trong tồn kho + tài sản")
    L2_pbt = L2["50"]["elimination"]
    check(L2["52"]["elimination"] == -12.4e6 and L2["60"]["elimination"] == L1["421b"]["elimination"],
          f"B02 chi phí thuế hoãn lại −12,4 tr, LNST giảm {L2['60']['elimination']:,.0f} = B01")

    # B03: thu / chi giữa ME và CON (CON trả 100 tr, góp vốn 400 tr) loại trừ hai bên — tiền cuối kỳ không đổi.
    r3, L3 = rep("B03")
    el = {c: l["elimination"] for c, l in L3.items() if l["elimination"]}
    print("   B03 loại trừ:", el)
    check(r3["eliminated"] and len(el) >= 4 and L3["70"]["consolidated"] == L3["70"]["total"] and L3["50"]["elimination"] == 0,
          "B03: các dòng thu / chi nội bộ trừ ra, lưu chuyển thuần và tiền cuối kỳ không đổi")
    check(not any("không khớp" in n for n in r3["elimination_notes"]), "dòng tiền nội bộ hai bên khớp")
    r4, L4 = rep("B03I")
    print("   B03I loại trừ:", {c: l["elimination"] for c, l in L4.items() if l["elimination"]})
    check(r4["eliminated"] and L4["70"]["consolidated"] == L4["70"]["total"] and L4["20"]["consolidated"] == L3["20"]["consolidated"]
          and L4["30"]["consolidated"] == L3["30"]["consolidated"] and L4["40"]["consolidated"] == L3["40"]["consolidated"],
          "B03 gián tiếp hợp nhất: lưu chuyển kinh doanh / đầu tư / tài chính khớp B03 trực tiếp, tiền cuối kỳ không đổi")
    check(L4["01"]["elimination"] == L2_pbt, f"B03 gián tiếp: lợi nhuận trước thuế loại trừ = B02 ({L4['01']['elimination']:,.0f})")
    check(L4["10"]["elimination"] == 12e6, "B03 gián tiếp: tồn kho cộng lại lãi nội bộ chưa thực hiện tăng trong kỳ 12 tr")

    # ---------- CON lập thẻ TSCĐ cho máy (nguyên giá 200 tr, 40 tháng, chi phí 6424) liên kết hoá đơn mua của ME, trích khấu hao tháng 4–12 ----------
    H["X-Company-Id"] = str(b)
    aid = call("POST", "/assets", {"kind": "fixed", "code": "T118TS", "name": "May dong goi", "asset_account": "2112", "dep_account": "2141",
                                   "expense_account": "6424", "original_cost": 200_000_000, "start_date": "2026-04-01", "months": 40,
                                   "accumulated_opening": 0, "prorate_by_day": False})["id"]
    call("POST", f"/assets/{aid}/increase-link", {"voucher_id": mh_con})
    for m in range(4, 13):
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})
    H.pop("X-Company-Id", None)
    acc = float(sql(f"select sum(amount) from depreciation_lines where asset_id = {aid}"))
    acc9 = float(sql(f"select sum(amount) from depreciation_lines where asset_id = {aid} and month <= 9"))
    dep = round(50e6 * acc / 200e6); dep9 = round(50e6 * acc9 / 200e6)
    print(f"   hao mòn 31/12 {acc:,.0f}, 30/09 {acc9:,.0f} → phần lãi đã khấu hao {dep:,.0f} / {dep9:,.0f}")
    r1, L1 = rep("B01")
    dta = round((12e6 + 50e6 - dep) * 0.2)
    got = {c: L1[c]["elimination"] for c in ("222", "223", "262", "421b")}
    print("   B01 loại trừ:", got)
    check(got == {"222": -50e6, "223": dep, "262": dta, "421b": -(62e6 - dep) + dta},
          "B01: hao mòn luỹ kế giảm phần lãi đã khấu hao, thuế hoãn lại = (62 tr − phần đã khấu hao) × 20 %")
    check(L1["270"]["consolidated"] == L1["440"]["consolidated"], "B01 hợp nhất vẫn cân")
    check(not any("chưa liên kết thẻ tài sản" in n for n in r1["elimination_notes"]), "đã liên kết thẻ tài sản: hết ghi chú chưa điều chỉnh khấu hao")
    r2, L2 = rep("B02")
    check(L2["26"]["elimination"] == -dep and L2["52"]["elimination"] == -dta and L2["60"]["elimination"] == L1["421b"]["elimination"],
          f"B02 cả năm: chi phí QLDN −{dep:,.0f} (khấu hao trên lãi nội bộ), thuế hoãn lại −{dta:,.0f}, LNST = B01")
    r = call("GET", f"/reports/financial-combined?code=B02&from=2026-10-01&to=2026-12-31&companies={ids}&eliminate=true")
    Q = {l["code"]: l for l in r["lines"] if l["code"]}
    dta9 = round((12e6 + 50e6 - dep9) * 0.2)
    print("   B02 quý 4:", {c: Q[c]["elimination"] for c in ("26", "52")})
    check(Q["26"]["elimination"] == -(dep - dep9) and Q["52"]["elimination"] == -(dta - dta9),
          f"B02 quý 4: chi phí QLDN −{dep - dep9:,.0f} (3 tháng), chi phí thuế hoãn lại +{dta9 - dta:,.0f} (lãi chưa thực hiện giảm dần)")

    # ---------- C7: hợp nhất đầy đủ — ME sở hữu 80% CON (mua 01/04/2026, giá phí = TK 221 400 tr, VCSH tại ngày mua 450 tr → LTTM 40 tr / 10 năm) ----------
    call("POST", "/consolidation-links", {"parent_company_id": a, "subsidiary_company_id": b, "ownership_percent": 80, "acquisition_date": "2026-04-01",
                                          "investment_cost": None, "equity_at_acquisition": 450_000_000, "goodwill_years": 10})
    call("POST", "/consolidation-links", {"parent_company_id": b, "subsidiary_company_id": a, "ownership_percent": 60, "acquisition_date": "2026-04-01",
                                          "investment_cost": None, "equity_at_acquisition": None, "goodwill_years": 10}, expect=400)
    r1, L1 = rep("B01")
    con_eq = L1["400"]["values"][1]
    amort = round(40e6 * 8 / 120)       # tháng 5–12
    nci = con_eq - round(con_eq * 0.8)
    print("   B01 loại trừ:", {c: L1[c]["elimination"] for c in ("251", "269", "411", "421a", "421b", "429") if c in L1})
    check(L1["251"]["elimination"] == -400e6 and L1["269"]["consolidated"] == 40e6 - amort and L1["429"]["consolidated"] == nci,
          f"B01: bỏ đầu tư 400 tr, lợi thế thương mại {40e6 - amort:,.0f}, lợi ích CĐKKS {nci:,.0f} (20% VCSH CON {con_eq:,.0f})")
    check(L1["270"]["consolidated"] == L1["440"]["consolidated"], f"B01 hợp nhất đầy đủ vẫn cân: {L1['270']['consolidated']:,.0f}")
    check(L1["411"]["consolidated"] == L1["411"]["values"][0], "vốn góp hợp nhất = vốn góp của công ty mẹ")
    r2, L2 = rep("B02")
    con60 = L2["60"]["values"][1]
    check(L2["62"]["consolidated"] == con60 - round(con60 * 0.8) and L2["61"]["consolidated"] == L2["60"]["consolidated"] - L2["62"]["consolidated"],
          f"B02: LNST cổ đông không kiểm soát = 20% LNST CON ({con60:,.0f}), LNST công ty mẹ = 60 − 62")
    check(L2["26"]["elimination"] == -dep + amort, f"B02: chi phí QLDN gồm phân bổ lợi thế thương mại {amort:,.0f}")
    check(any("cổ đông không kiểm soát" in n for n in r1["elimination_notes"]), "ghi chú hợp nhất đầy đủ")
    print("XONG")

elif step == "clean":
    for cid in st.get("cids", []):
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"))
    if os.path.exists(SP):
        os.remove(SP)
