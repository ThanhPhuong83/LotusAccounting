# Thử live (145): hoa hồng nhân viên bán hàng — chính sách (chung / nhóm hàng lãi gộp / theo NV / NV + mặt hàng có hiệu lực), bảng tính theo hoá đơn,
# ghi nhận khi xuất hoá đơn hoặc theo tiền đã thu, hạch toán phần chênh (Nợ 6411 / Có 3341 theo NV), trả lại hàng trừ hoa hồng, hoá đơn bỏ ghi sổ ghi giảm,
# huỷ lần hạch toán gần nhất. Chạy: python -I tests/live/t188.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state188.json")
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



def tv(t, date, lines, partner, sp=None, expect=200, post=True):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 188", "header_account": None, "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": sp,
         "lines": [dict({"warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None, "discount_amount": None,
                         "account": None, "job_id": None, "order_line_id": None}, **l) for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect)
    return r.get("id") if isinstance(r, dict) else None


def pt(date, amount, pid):
    return call("POST", "/vouchers", {"voucher_type": "PT", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": pid,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu tien",
                                      "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": "1111", "attachments_count": 0,
                                      "post": True, "lines": [{"debit_account": "1111", "credit_account": "131", "amount": amount, "description": "x",
                                                               "partner_id": pid, "job_id": None}]})["id"]


def rule(name, rate, **k):
    return call("POST", "/commission-rules", dict({"name": name, "salesperson_id": None, "item_group_id": None, "item_id": None, "basis": "revenue",
                                                   "rate": rate, "from_date": None, "to_date": None, "is_active": True, "note": None}, **k),
                )


def com(frm, to, mode="invoiced", as_of=None):
    q = f"/commissions?from={frm}&to={to}&mode={mode}" + (f"&asOf={as_of}" if as_of else "")
    r = call("GET", q)
    return r, {s["salesperson_code"]: s for s in r["summary"]}


def post(frm, to, date, mode="invoiced", as_of=None, expect=200):
    return call("POST", "/commissions/post", {"from": frm, "to": to, "as_of": as_of, "mode": mode, "date": date, "expense_account": None,
                                              "payable_account": None}, expect)


def bal(acc, pid=None):
    w = f" and partner_id = {pid}" if pid else ""
    return float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'{w}") or 0)


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T188", "name": "Don vi thu hoa hong", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    for code, name, kind in (("NV01", "Nhan vien mot", "e"), ("NV02", "Nhan vien hai", "e"), ("KH01", "Khach mot", "c"), ("KH02", "Khach hai", "c"),
                             ("NCC01", "Nha cung cap", "s")):
        call("POST", "/partners", {"code": code, "name": name, "is_customer": kind == "c", "is_supplier": kind == "s", "is_employee": kind == "e",
                                   "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    g1 = call("POST", "/item-groups", {"code": "G1", "name": "Nhom A", "is_active": True})["id"]
    g2 = call("POST", "/item-groups", {"code": "G2", "name": "Nhom B", "is_active": True})["id"]
    it = {}
    for code, grp in (("A", g1), ("B", g2)):
        it[code] = call("POST", "/items", {"code": code, "name": f"Hang {code}", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "group_id": grp,
                                           "is_active": True, "cost_method": "average"})["id"]
    st["it"] = it; save()
    # 1) Chính sách: chung 2% doanh thu; nhóm G1 10% lãi gộp; NV02 3%; NV02 + hàng B 5% từ 15/03.
    call("POST", "/commission-rules", {"name": "Sai", "salesperson_id": None, "item_group_id": None, "item_id": None, "basis": "abc", "rate": 2,
                                       "from_date": None, "to_date": None, "is_active": True, "note": None}, 400)
    call("POST", "/commission-rules", {"name": "Sai", "salesperson_id": pid["KH01"], "item_group_id": None, "item_id": None, "basis": "revenue",
                                       "rate": 2, "from_date": None, "to_date": None, "is_active": True, "note": None}, 400)
    rule("Chung", 2)
    rule("Nhom A lai gop", 10, item_group_id=g1, basis="gross")
    rule("NV02", 3, salesperson_id=pid["NV02"])
    rule("NV02 hang B", 5, salesperson_id=pid["NV02"], item_id=it["B"], from_date="2026-03-15")
    tv("MH", "2026-03-01", [{"item_id": it["A"], "quantity": 100, "unit_price": 100_000}, {"item_id": it["B"], "quantity": 100, "unit_price": 200_000}],
       pid["NCC01"])
    # 2) Hoá đơn: NV01 A 10 × 150k (lãi gộp 500k × 10% = 50.000) + B 5 × 300k (2% = 30.000) = 80.000.
    h1 = tv("HD", "2026-03-10", [{"item_id": it["A"], "quantity": 10, "unit_price": 150_000}, {"item_id": it["B"], "quantity": 5, "unit_price": 300_000}],
            pid["KH01"], sp=pid["NV01"])
    # NV02 ngày 12/03: B 2 × 300k và A 1 × 150k đều 3% (chính sách NV02 cụ thể hơn chung / nhóm) = 22.500; ngày 20/03: B 1 × 300k × 5% = 15.000.
    tv("HD", "2026-03-12", [{"item_id": it["B"], "quantity": 2, "unit_price": 300_000}, {"item_id": it["A"], "quantity": 1, "unit_price": 150_000}],
       pid["KH02"], sp=pid["NV02"])
    h3 = tv("HD", "2026-03-20", [{"item_id": it["B"], "quantity": 1, "unit_price": 300_000}], pid["KH02"], sp=pid["NV02"])
    tv("HD", "2026-03-21", [{"item_id": it["B"], "quantity": 1, "unit_price": 300_000}], pid["KH02"])
    st["h1"], st["h3"] = h1, h3; save()
    r, s = com("2026-03-01", "2026-03-31")
    check(s["NV01"]["commission"] == 80_000 and s["NV02"]["commission"] == 37_500 and r["no_salesperson"] == 1,
          f"hoa hồng khi xuất hoá đơn: NV01 80.000, NV02 37.500 ({s['NV01']['commission']}, {s['NV02']['commission']})")
    check(s["NV01"]["revenue"] == 3_000_000 and s["NV01"]["gross"] == 1_000_000, "doanh thu, lãi gộp NV01")
    # 3) Theo tiền đã thu: KH01 trả 50% hoá đơn 1 ngày 25/03.
    pt("2026-03-25", 1_650_000, pid["KH01"])
    _, s = com("2026-03-01", "2026-03-31", "collected", "2026-03-24")
    check(s["NV01"]["earned"] == 0 and s["NV02"]["earned"] == 0, "tới 24/03 chưa thu: chưa được hưởng")
    _, s = com("2026-03-01", "2026-03-31", "collected", "2026-03-31")
    check(s["NV01"]["earned"] == 40_000 and s["NV02"]["earned"] == 0, "tới 31/03 thu 50%: NV01 được 40.000")
    if step == "ui":
        print("cid", cid)
        sys.exit(0)
    p1 = post("2026-03-01", "2026-03-31", "2026-03-31", "collected", "2026-03-31")
    check(p1["total"] == 40_000 and bal("6411") == 40_000 and bal("3341", pid["NV01"]) == -40_000, "hạch toán 1: Nợ 6411 / Có 3341 NV01 40.000")
    post("2026-03-01", "2026-03-31", "2026-03-31", "collected", "2026-03-31", expect=400)          # không còn gì
    _, s = com("2026-03-01", "2026-03-31", "collected", "2026-03-31")
    check(s["NV01"]["posted"] == 40_000 and s["NV01"]["due"] == 0, "đã hạch toán 40.000, còn 0")
    # 4) Thu nốt ngày 05/04 → hạch toán thêm 40.000.
    pt("2026-04-05", 1_650_000, pid["KH01"])
    p2 = post("2026-03-01", "2026-03-31", "2026-04-10", "collected", "2026-04-10")
    check(p2["total"] == 40_000 and bal("3341", pid["NV01"]) == -80_000, "hạch toán 2: phần thu thêm 40.000")
    # 5) Khách trả lại 1 hàng B của hoá đơn 1 (tháng 4): trừ 2% × 300k = 6.000 → hạch toán ghi giảm.
    src = next(l for l in call("GET", f"/trade-vouchers/{h1}")["lines"] if l["item_id"] == it["B"])
    tv("TL", "2026-04-12", [{"item_id": it["B"], "quantity": 1, "unit_price": 300_000, "source_line_id": src["id"]}], pid["KH01"])
    r, s = com("2026-04-01", "2026-04-30", "collected", "2026-04-30")
    check(s["NV01"]["commission"] == -6_000 and s["NV01"]["due"] == -6_000, "trả lại hàng: −6.000 cho NV01 (NV hoá đơn gốc)")
    p3 = post("2026-04-01", "2026-04-30", "2026-04-30", "collected", "2026-04-30")
    check(p3["total"] == -6_000 and bal("3341", pid["NV01"]) == -74_000 and bal("6411") == 74_000, "hạch toán 3: ghi giảm Nợ 3341 / Có 6411")
    # 6) Ghi nhận khi xuất hoá đơn cho NV02 tháng 3 → 37.500; bỏ ghi sổ hoá đơn 3 → ghi giảm 15.000.
    p4 = post("2026-03-01", "2026-03-31", "2026-03-31")
    check(p4["total"] == 37_500 + 0, f"hạch toán 4 (khi xuất hoá đơn): NV02 37.500 ({p4['total']})")
    call("POST", f"/trade-vouchers/{h3}/unpost", {})
    r, s = com("2026-03-01", "2026-03-31")
    gone = [d for d in r["docs"] if d["voucher_id"] == h3]
    check(len(gone) == 1 and gone[0]["due"] == -15_000 and s["NV02"]["due"] == -15_000, "hoá đơn bỏ ghi sổ: ghi giảm 15.000")
    # 7) Lần hạch toán: chỉ huỷ lần gần nhất.
    ps = call("GET", "/commission-postings")
    check(len(ps) == 4 and ps[0]["voucher_no"], "danh sách 4 lần hạch toán")
    call("DELETE", f"/commission-postings/{p1['posting_id']}", expect=400)
    call("DELETE", f"/commission-postings/{p4['posting_id']}")
    _, s = com("2026-03-01", "2026-03-31")
    check(s["NV02"]["posted"] == 0 and bal("3341", pid["NV02"]) == 0, "huỷ lần 4: NV02 chưa hạch toán")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from commission_postings where company_id = {cid}; delete from commission_rules where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from item_groups where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
