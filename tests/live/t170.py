# Thử live: một hoá đơn điện tử cho nhiều chứng từ bán hàng — lập gộp (cùng khách, đã ghi sổ, chưa có hoá đơn), XML gộp dòng, phát hành ghi số
# lên mọi chứng từ, khoá sửa / xoá, thay thế giữ chứng từ gộp, huỷ, bỏ nháp. Chạy: python -I tests/live/t170.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: nhập hoá đơn bán từ tệp XML (hoá đơn đơn vị xuất ngoài phần mềm) — chỉ hoá đơn của đơn vị, khách theo MST / tạo mới / khách lẻ, ghép mặt hàng
# (mã, tên, nhớ lần trước), dịch vụ mới, chặn trùng, bút toán + giá vốn, màn hoá đơn điện tử không phát hành lại. Chạy: python -I tests/live/t164.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state170.json")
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


def hd(date, partner, qty, price, post=True):
    b = {"voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"Ban dich vu {date}", "header_account": "131", "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None,
         "lines": [{"item_id": st["dv"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": None, "quantity": qty, "unit_price": price, "order_line_id": None}]}
    return call("POST", "/trade-vouchers", b)["id"]


def rows():
    return {x["voucher_id"]: x for x in call("GET", "/einvoices?from=2026-01-01&to=2026-12-31")}


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T170", "name": "Don vi thu hoa don gop", "tax_code": "0101112223", "address": "1 Duong Thu, Ha Noi", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng", "Mã số thuế", "Địa chỉ"],
                         [["KH01", "Khach mot", "", "x", "0300000001", "2 Duong Mua"], ["KH02", "Khach hai", "", "x", "0300000002", "3 Duong Mua"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["dv"] = call("POST", "/items", {"code": "DV170", "name": "Dich vu bao tri", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average"})["id"]; save()
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    h1 = hd("2026-03-02", pid["KH01"], 1, 1_000_000)
    h2 = hd("2026-03-05", pid["KH01"], 2, 500_000)
    h3 = hd("2026-03-06", pid["KH02"], 1, 300_000)
    h4 = hd("2026-03-07", pid["KH01"], 1, 100_000, post=False)
    if step == "ui":
        # Dữ liệu cho tests/live/ui/erp-170-shot.js: KH01 có hai hoá đơn chưa xuất (HD1, HD2), KH02 một.
        print("cid", cid)
        sys.exit(0)
    call("POST", "/einvoices/prepare-combined", {"voucher_ids": [h1]}, expect=400)
    call("POST", "/einvoices/prepare-combined", {"voucher_ids": [h1, h3]}, expect=400)          # khác khách
    call("POST", "/einvoices/prepare-combined", {"voucher_ids": [h1, h4]}, expect=400)          # chưa ghi sổ
    eid = call("POST", "/einvoices/prepare-combined", {"voucher_ids": [h2, h1, h2]})["id"]
    r = rows()
    n1, n2 = r[h1]["voucher_no"], r[h2]["voucher_no"]
    check(r[h1]["id"] == eid and r[h2]["id"] == eid and r[h1]["status"] == "draft" and r[h3]["status"] == "none", "HD1, HD2 cùng bản nháp; HD3 chưa lập")
    check(r[h2]["combined_nos"] == f"{n1}, {n2}" and float(r[h2]["invoice_total"]) == 2_200_000, f"gộp {r[h2]['combined_nos']}, tổng 2,2tr")
    check(sql(f"select voucher_id from einvoices where id = {eid}") == str(h1), "chứng từ chính là chứng từ sớm nhất")
    x = call("GET", f"/einvoices/{eid}/xml", raw=True).decode("utf-8")
    check(x.count("<STT>") == 2 and "<TgTTTBSo>2200000</TgTTTBSo>" in x and f"Theo chứng từ {n1}, {n2}" in x, "XML: 2 dòng, 2,2tr, ghi chú hai chứng từ")
    call("POST", "/einvoices/prepare-combined", {"voucher_ids": [h2, h3]}, expect=409)          # HD2 đang có bản nháp gộp
    check(call("POST", "/einvoices/prepare", {"voucher_id": h2})["id"] == eid, "lập lại từ chứng từ gộp = lập lại hoá đơn gộp")
    iss = call("POST", f"/einvoices/{eid}/issue", {"issue_date": None})
    no = f"{iss['invoice_no']:08d}"
    check(sql(f"select string_agg(coalesce(invoice_no, '-'), ',' order by id) from vouchers where id in ({h1}, {h2}, {h3})") == f"{no},{no},-",
          "phát hành: số hoá đơn ghi lên HD1, HD2")
    r = rows()
    check(r[h2]["status"] in ("sent", "issued", "accepted") and r[h1]["status"] == r[h2]["status"] and r[h2]["invoice_no"] == iss["invoice_no"], "HD2 hiện hoá đơn đã phát hành")
    call("POST", f"/trade-vouchers/{h2}/unpost", {}, expect=409)
    call("DELETE", f"/trade-vouchers/{h2}", expect=409)
    # Thay thế: bản thay thế giữ chứng từ gộp, HD2 được mở sửa; bỏ bản thay thế.
    rid = call("POST", f"/einvoices/{eid}/replace")["id"]
    check(sql(f"select count(*) from einvoice_vouchers where einvoice_id = {rid} and voucher_id = {h2}") == "1", "bản thay thế giữ HD2")
    xr = call("GET", f"/einvoices/{rid}/xml", raw=True).decode("utf-8")
    check(xr.count("<STT>") == 2 and "Thay thế cho hoá đơn" in xr, "XML thay thế: 2 dòng")
    check(rows()[h2]["pending_replace_id"] == rid, "HD2: đang lập thay thế")
    call("POST", f"/einvoices/{rid}/cancel", {"reason": "Bo ban thay the"})
    check(sql(f"select count(*) from einvoice_vouchers where einvoice_id = {rid}") == "0", "bỏ bản thay thế: xoá liên kết")
    # Huỷ hoá đơn gộp: xoá số trên mọi chứng từ; lập gộp lại được; bỏ nháp.
    call("POST", f"/einvoices/{eid}/cancel", {"reason": "Huy thu nghiem"})
    check(sql(f"select count(*) from vouchers where id in ({h1}, {h2}) and invoice_no is not null") == "0", "huỷ: bỏ số hoá đơn trên HD1, HD2")
    call("DELETE", f"/trade-vouchers/{h2}", expect=409)                                          # có hoá đơn đã huỷ → giữ để đối chiếu
    e2 = call("POST", "/einvoices/prepare-combined", {"voucher_ids": [h1, h2]})["id"]
    call("POST", f"/einvoices/{e2}/cancel", {"reason": "Bo ban nhap"})
    check(rows()[h2]["status"] == "cancelled" and sql(f"select count(*) from einvoices where id = {e2}") == "0", "bỏ nháp gộp")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoices where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
