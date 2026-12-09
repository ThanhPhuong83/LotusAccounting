import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"Content-Type": "application/json", "X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state013.json")
PSQL = r"C:\Program Files\PostgreSQL\17\bin\psql.exe"


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, raw=False):
    req = urllib.request.Request(B + path, method=method, headers=H,
                                 data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req) as r:
            code, data = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, data = e.code, e.read()
    txt = data.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
    if not ok:
        save()
        sys.exit(1)
    if raw:
        return data
    return json.loads(txt) if txt and txt[0] in "[{" else None


st = json.load(open(SP)) if os.path.exists(SP) else {"vouchers": [], "items": [], "perwh": False}


def save():
    json.dump(st, open(SP, "w"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def ln(item, qty, price=None, vat=None, wh=1, src=None, opening=None, to=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": to, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": src, "source_opening_id": opening}


def doc(t, date, partner, lines, header=None, costs=None, post=True, currency="VND", rate=1, inv=None):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": f"Thu 013 {t}", "header_account": header,
            "invoice_series": None, "invoice_no": inv, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": post, "lines": lines, "currency": currency, "exchange_rate": rate, "cost_method": "value", "costs": costs}


def new(t, *a, **k):
    r = call("POST", "/trade-vouchers", doc(t, *a, **k))
    st["vouchers"].append(r["id"]); save()
    d = call("GET", f"/trade-vouchers/{r['id']}")
    d["id"], d["voucher_no"] = r["id"], d["header"]["voucher_no"]
    return d


def bad(t, *a, **k):
    call("POST", "/trade-vouchers", doc(t, *a, **k), 400)


def get(v):
    return call("GET", f"/trade-vouchers/{v['id']}")  # chi tiết: header + lines


def item(code, method):
    body = {"code": code, "name": f"Hang thu {method}", "unit": "Cai", "item_type": "goods", "group_id": None, "inventory_account": None,
            "revenue_account": None, "cogs_account": None, "expense_account": None, "vat_rate": 10, "sale_price": 0, "purchase_price": 0,
            "min_stock": 0, "cost_method": method, "barcode": None, "note": None, "is_active": True}
    r = call("POST", "/items", body)
    st["items"].append(r["id"]); save()
    return r["id"]


def postings(v):
    return sorted((l["debit_account"], l["credit_account"], float(l["amount_vnd"])) for l in v.get("postings", v.get("voucher_lines", [])))


def check(label, got, want):
    flag = "OK " if abs(float(got) - float(want)) < 0.005 else "BAD"
    print(f"{flag} {label}: {got} (mong đợi {want})")
    if flag == "BAD":
        save(); sys.exit(1)



def cost(v, i=0):
    return get(v)["lines"][i]["cost_amount"]


if step == "run":
    sql("update companies set cost_by_warehouse = true where id = 1")
    st["perwh"] = True; save()
    A = item("T013A", "average")
    F = item("T013F", "fifo")
    # ---- Bình quân theo kho
    new("MH", "2026-05-02", 4, [ln(A, 10, 100, 10, wh=1)], header="331")
    new("MH", "2026-05-03", 4, [ln(A, 10, 200, 10, wh=2)], header="331")
    ck = new("CK", "2026-05-10", None, [ln(A, 5, None, None, wh=1, to=2)])
    check("CK bình quân theo kho đi (5 × 100)", cost(ck), 500)
    hd = new("HD", "2026-05-20", 1, [ln(A, 5, 300, 10, wh=2)], header="131")
    check("HD từ KHO2: 5 × (2.000 + 500) / 15", cost(hd), 833)
    # ---- FIFO: trả lại theo dòng nhập gốc lấy đúng lớp
    m1 = new("MH", "2026-05-02", 4, [ln(F, 10, 100, 10, wh=1)], header="331")
    m2 = new("MH", "2026-05-04", 4, [ln(F, 10, 150, 10, wh=1)], header="331")
    h1 = new("HD", "2026-05-05", 1, [ln(F, 4, 300, 10, wh=1)], header="131")
    check("HD1 FIFO 4 × 100", cost(h1), 400)
    tm = new("TM", "2026-05-06", 4, [ln(F, 3, 150, 10, wh=1, src=m2["lines"][0]["id"])], header="331")
    check("TM theo dòng gốc MH2: 3 × 150", cost(tm), 450)
    h2 = new("HD", "2026-05-07", 1, [ln(F, 8, 300, 10, wh=1)], header="131")
    check("HD2: 6 × 100 + 2 × 150 (hàng đợi không bị TM ăn)", cost(h2), 900)
    bad("TM", "2026-05-08", 4, [ln(F, 6, 150, 10, wh=1, src=m2["lines"][0]["id"])], header="331")
    # ---- FIFO theo kho: chuyển kho là xuất khỏi hàng đợi kho đi
    ck2 = new("CK", "2026-05-08", None, [ln(F, 2, None, None, wh=1, to=2)])
    check("CK FIFO 2 × 150", cost(ck2), 300)
    h3 = new("HD", "2026-05-09", 1, [ln(F, 2, 300, 10, wh=2)], header="131")
    check("HD3 từ KHO2 theo lớp chuyển đến", cost(h3), 300)
    h4 = new("HD", "2026-05-11", 1, [ln(F, 3, 300, 10, wh=1)], header="131")
    check("HD4 KHO1: 3 cái cuối của MH2 × 150", cost(h4), 450)
    # ---- Tính lại cả tháng (bình quân tháng theo kho)
    call("POST", "/inventory/recalc-cost", {"from": "2026-05-01", "to": "2026-05-31"})
    check("sau tính lại: CK bình quân", cost(ck), 500)
    check("sau tính lại: HD KHO2", cost(hd), 833)
    check("sau tính lại: TM", cost(tm), 450)
    check("sau tính lại: HD2", cost(h2), 900)
    check("sau tính lại: HD4", cost(h4), 450)
    # tồn kho = 0 cho F, giá trị kho F = 0
    left = sql(f"select coalesce(sum(qty_in-qty_out),0)||'/'||coalesce(sum(value_in-value_out),0) from stock_entries where item_id = {F}")
    print("tồn F:", left)
    check("tồn F về 0 cả số lượng và giá trị", 1 if left in ("0.000/0.00", "0/0") else 0, 1)
    leftA = sql(f"select warehouse_id||':'||sum(qty_in-qty_out)||'/'||sum(value_in-value_out) from stock_entries where item_id = {A} group by warehouse_id order by 1")
    print("tồn A theo kho:", leftA.replace(chr(10), " "))

elif step == "clean":
    for v in reversed(st["vouchers"]):
        call("POST", f"/trade-vouchers/{v}/unpost", {}, (200, 404))
        call("DELETE", f"/trade-vouchers/{v}", None, (200, 404))
    for i in st["items"]:
        call("DELETE", f"/items/{i}", None, (200, 404))
    if st.get("perwh"):
        sql("update companies set cost_by_warehouse = false where id = 1")
    print(sql("select sum(debit)||'/'||sum(credit)||' '||count(*) from ledger_entries where company_id=1"))
    print(sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"))
    print(sql("select cost_by_warehouse from companies where id=1"))
    os.remove(SP)
