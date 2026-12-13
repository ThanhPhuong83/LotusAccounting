import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"Content-Type": "application/json", "X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state015.json")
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


st = json.load(open(SP)) if os.path.exists(SP) else {"vouchers": [], "items": []}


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
            "partner_address": None, "contact_person": None, "description": f"Thu 015 {t}", "header_account": header,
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




OUT = os.path.dirname(os.path.abspath(__file__))

import datetime
TODAY = datetime.date.today().isoformat()
TOMORROW = (datetime.date.today() + datetime.timedelta(days=1)).isoformat()
YESTERDAY = (datetime.date.today() - datetime.timedelta(days=1)).isoformat()
SMTP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "smtp")


def svc(qty, price, src=None):
    return ln(6, qty, price, 10, wh=None, src=src)


def einv(voucher_id):
    return sql(f"select id||'|'||status||'|'||kind||'|'||coalesce(invoice_no::text,'-') from einvoices where voucher_id = {voucher_id} order by id")


if step == "run":
    st["settings"] = sql("select count(*) from einvoice_settings where company_id = 1"); save()
    sql("update companies set tax_code = '0100109106', address = '1 Duong Thu, Ha Noi' where id = 1")
    st["company"] = True; save()
    sql("insert into einvoice_settings(company_id, provider, environment, template_code, serial) values (1, 'sandbox', 'test', '1', 'C26TAA') "
        "on conflict (company_id) do update set provider = 'sandbox', environment = 'test', template_code = '1', serial = 'C26TAA'")
    st["conn"] = sql("select count(*) from einvoice_connections where company_id = 1") == "0"; save()
    if st["conn"]:
        sql("insert into einvoice_connections(company_id, name, provider, environment, is_default) values (1, 'Thử t015', 'sandbox', 'test', true)")
    sql("insert into mail_settings(company_id, enabled, host, port, use_tls, from_address, from_name) values (1, true, '127.0.0.1', 2525, false, 'erp@test.local', 'Thu') "
        "on conflict (company_id) do update set enabled = true, host = '127.0.0.1', port = 2525, use_tls = false, from_address = 'erp@test.local'")
    st["mail"] = True; save()

    h1 = new("HD", TODAY, 1, [svc(2, 1_000_000)], header="131")
    h2 = new("HD", TODAY, 1, [svc(3, 500_000)], header="131")
    e1 = call("POST", "/einvoices/prepare", {"voucher_id": h1["id"]})["id"]
    call("POST", f"/einvoices/{e1}/issue", {"issue_date": TOMORROW}, 400)
    r1 = call("POST", f"/einvoices/{e1}/issue", {"issue_date": TODAY})
    print("HD1:", r1)
    e2 = call("POST", "/einvoices/prepare", {"voucher_id": h2["id"]})["id"]
    call("POST", f"/einvoices/{e2}/issue", {"issue_date": YESTERDAY}, 400)   # trước hoá đơn đã cấp số gần nhất
    r2 = call("POST", f"/einvoices/{e2}/issue", None)
    check("HD2 cấp số kế tiếp", r2["invoice_no"], r1["invoice_no"] + 1)

    # ---- Thay thế HD1: sửa chứng từ rồi phát hành bản thay thế
    d1 = doc("HD", TODAY, 1, [svc(2, 1_200_000)], header="131")
    call("PUT", f"/trade-vouchers/{h1['id']}", d1, 409)                     # đã phát hành → khoá
    call("POST", f"/einvoices/{e1}/replace", {"reason": 5}, 400)              # lý do 5 (trả lại hàng) chỉ cho điều chỉnh — Phụ lục XVII QĐ 1233
    rp = call("POST", f"/einvoices/{e1}/replace")["id"]
    call("POST", f"/einvoices/{e1}/replace", None, 409)
    call("PUT", f"/trade-vouchers/{h1['id']}", d1)                          # đang lập thay thế → sửa được
    call("POST", f"/einvoices/{e1}/cancel", {"reason": "Huy thu nghiem"}, 409)
    # Lập sai (lý do 13): phải có thoả thuận / thông báo người mua trước khi thay thế (điểm b khoản 1 Điều 10 TT 91/2026) — 178.
    m = call("POST", f"/einvoices/{rp}/issue", {"issue_date": TODAY}, 400)
    check("thay thế lập sai thiếu căn cứ người mua → chặn, nêu điểm b khoản 1 Điều 10", 1 if "điểm b khoản 1 Điều 10" in str(m) else 0, 1)
    m = call("POST", f"/einvoices/{rp}/issue", {"issue_date": TODAY, "buyer_ack_kind": "agreement"}, 400)
    check("văn bản thoả thuận thiếu số / ngày → chặn", 1 if "văn bản thoả thuận" in str(m) else 0, 1)
    call("POST", f"/einvoices/{rp}/issue", {"issue_date": TODAY, "buyer_ack_kind": "agreement", "agreement_desc": "BB 01/BB", "agreement_date": TOMORROW}, 400)
    call("POST", f"/einvoices/{rp}/issue", {"issue_date": TODAY, "buyer_ack_kind": "khac", "agreement_desc": "BB 01/BB", "agreement_date": TODAY}, 400)
    rr = call("POST", f"/einvoices/{rp}/issue", {"issue_date": TODAY, "buyer_ack_kind": "notice", "agreement_desc": "Email thông báo người mua", "agreement_date": TODAY})
    check("lưu căn cứ người mua", 1 if sql(f"select buyer_ack_kind || '|' || agreement_desc || '|' || agreement_date from einvoices where id = {rp}")
          == f"notice|Email thông báo người mua|{TODAY}" else 0, 1)
    print("Thay thế:", rr, einv(h1["id"]))
    check("HD1 cũ đã bị thay thế", 1 if f"{e1}|replaced|original" in einv(h1["id"]) else 0, 1)
    x = sql(f"select xml from einvoices where id = {rp}")
    check("XML thay thế TCHDon 1, chỉ số HĐ cũ", 1 if "<TCHDon>1</TCHDon>" in x and f"<SHDCLQuan>{r1['invoice_no']:08d}</SHDCLQuan>" in x else 0, 1)
    check("XML 2.1.1: PBan, HDCTTChinh, lý do 13, loại HĐ theo NĐ 254", 1 if "<PBan>2.1.1</PBan>" in x and "<HDCTTChinh>0</HDCTTChinh>" in x
          and "<LDDCTThe>13</LDDCTThe>" in x and "<LHDCLQuan>5</LHDCLQuan>" in x else 0, 1)
    check("tổng thanh toán theo chứng từ đã sửa", float(sql(f"select total_payment from einvoices where id = {rp}")), 2_640_000)
    call("POST", f"/einvoices/{rp}/cancel", {"reason": "Huy thu nghiem"}, 409)
    call("PUT", f"/trade-vouchers/{h1['id']}", d1, 409)                     # bản thay thế đã phát hành → khoá lại

    # ---- Điều chỉnh giảm từ hàng bán trả lại (TL) — tự tìm hoá đơn gốc
    tl = new("TL", TODAY, 1, [svc(1, 500_000, src=h2["lines"][0]["id"])], header="131")
    ad = call("POST", "/einvoices/adjust", {"voucher_id": tl["id"], "related_id": None})["id"]
    ra = call("POST", f"/einvoices/{ad}/issue", None)                        # lý do 5 (trả lại hàng): không bắt buộc căn cứ
    xa = sql(f"select xml from einvoices where id = {ad}")
    check("điều chỉnh giảm: tổng âm", float(sql(f"select total_payment from einvoices where id = {ad}")), -550_000)
    check("XML điều chỉnh TCHDon 2 chỉ HĐ2", 1 if "<TCHDon>2</TCHDon>" in xa and f"<SHDCLQuan>{r2['invoice_no']:08d}</SHDCLQuan>" in xa else 0, 1)
    check("điều chỉnh từ hàng trả lại: lý do 5", 1 if "<LDDCTThe>5</LDDCTThe>" in xa else 0, 1)
    call("POST", f"/einvoices/{e2}/cancel", {"reason": "Huy thu nghiem"}, 409)   # đã có điều chỉnh
    call("POST", f"/einvoices/{e2}/replace", None, 409)
    # ---- Điều chỉnh tăng từ HD bổ sung
    h3 = new("HD", TODAY, 1, [svc(1, 300_000)], header="131")
    call("POST", "/einvoices/adjust", {"voucher_id": h3["id"], "related_id": None}, 400)
    ad2 = call("POST", "/einvoices/adjust", {"voucher_id": h3["id"], "related_id": e2})["id"]
    call("POST", f"/einvoices/{ad2}/issue", None, 400)                       # lý do 13 mặc định: phải có thoả thuận
    call("POST", f"/einvoices/{ad2}/issue", {"agreement_desc": "Biên bản điều chỉnh 02/BB", "agreement_date": TODAY})   # chỉ nhập văn bản → thoả thuận
    check("chỉ nhập văn bản → căn cứ văn bản thoả thuận", 1 if sql(f"select buyer_ack_kind from einvoices where id = {ad2}") == "agreement" else 0, 1)
    check("điều chỉnh tăng: tổng dương", float(sql(f"select total_payment from einvoices where id = {ad2}")), 330_000)
    live = call("GET", "/einvoices/live?partnerId=1")
    check("danh sách HĐ còn hiệu lực không gồm HĐ bị thay thế / điều chỉnh", 1 if {i["id"] for i in live} >= {rp, e2} and e1 not in {i["id"] for i in live} and ad not in {i["id"] for i in live} else 0, 1)

    # ---- Gửi email người mua kèm PDF + XML
    n0 = len(os.listdir(SMTP))
    call("POST", f"/einvoices/{e1}/email", {"to": "mua@test.local"}, 409)    # đã bị thay thế
    call("POST", f"/einvoices/{rp}/email", {"to": "mua@test.local"})
    files = sorted(os.listdir(SMTP))
    check("thư hoá đơn tới máy SMTP giả lập", len(files), n0 + 1)
    eml = open(os.path.join(SMTP, files[-1]), "rb").read().decode("utf-8", "replace")
    check("đính kèm PDF và XML", 1 if ".pdf" in eml and ".xml" in eml and "mua@test.local" in eml else 0, 1)
    pdf = call("GET", f"/einvoices/{e1}/pdf", raw=True)
    open(os.path.join(OUT, "hd_replaced.pdf"), "wb").write(pdf)
    pdf2 = call("GET", f"/einvoices/{ad}/pdf", raw=True)
    open(os.path.join(OUT, "hd_adjust.pdf"), "wb").write(pdf2)
    lst = call("GET", f"/einvoices?from={TODAY}&to={TODAY}")
    print([(r["voucher_no"], r["voucher_type"], r["status"], r["kind"], r["related_label"]) for r in lst])

elif step == "clean":
    ids = ",".join(map(str, st["vouchers"])) or "0"
    print(sql(f"update einvoices set related_id = null where voucher_id in ({ids}); "
              f"delete from einvoice_events where einvoice_id in (select id from einvoices where voucher_id in ({ids})); "
              f"delete from einvoices where voucher_id in ({ids})"))
    for v in reversed(st["vouchers"]):
        call("POST", f"/trade-vouchers/{v}/unpost", {}, (200, 404))
        call("DELETE", f"/trade-vouchers/{v}", None, (200, 404))
    if st.get("conn"):
        sql("delete from einvoice_connections where company_id = 1 and name = 'Thử t015' "
            "and not exists (select 1 from einvoices e where e.connection_id = einvoice_connections.id)")
    if st.get("settings") == "0":
        sql("delete from einvoice_settings where company_id = 1")
    if st.get("company"):
        sql("update companies set tax_code = null, address = null where id = 1")
    if st.get("mail"):
        sql("delete from mail_log where company_id = 1; delete from mail_settings where company_id = 1")
    print(sql("select sum(debit)||'/'||sum(credit)||' '||count(*) from ledger_entries where company_id=1"))
    print(sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"))
    print(sql("select (select count(*) from einvoices)||' '||(select count(*) from einvoice_settings)||' '||(select count(*) from mail_settings)||' '||coalesce((select tax_code from companies where id=1),'null')"))
    os.remove(SP)
