# Thử live (152): phí hợp đồng dịch vụ phân bổ vào doanh thu qua TK 3387 — hợp đồng tự lập khoản doanh thu chưa thực hiện (12 tháng, chứng từ thu phí
# ghi Có 3387 của khách), cuối kỳ Nợ 3387 / Có 5113, gia hạn tính lại, khoá TK / tháng bắt đầu khi đã phân bổ, ngừng / bỏ phân bổ, việc thiếu chứng từ thu phí.
# Chạy: python -I tests/live/t197.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state197.json")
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




def tv(t, date, lines, partner, expect=200, ticket=None, header=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 196", "header_account": header, "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None, "service_ticket_id": ticket,
         "lines": [dict({"warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10 if t in ("HD", "MH") else None,
                         "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None}, **l) for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect)
    return r.get("id") if isinstance(r, dict) else None


import datetime


def todo():
    return {i["key"]: i for i in call("GET", "/todo")["items"]}


def bal(acc, partner=None):
    w = f" and partner_id = {partner}" if partner else ""
    return float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'{w}") or 0)


def pe(action, m, expect=200):
    return call("POST", f"/period-end/{action}", {"job": "deferred-revenue", "year": 2026, "month": m}, expect)


def preview(m):
    return call("GET", f"/period-end/preview?job=deferred-revenue&year=2026&month={m}")


def deferred():
    return {x["code"]: x for x in call("GET", "/deferred-revenues")}


def contracts():
    return {x["code"]: x for x in call("GET", "/service-contracts")}


if step == "run":
    today = datetime.date.today()
    cid = call("POST", "/companies", {"code": "T197", "name": "Don vi thu phi hop dong dich vu", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    for code in ("KH01", "KH02"):
        call("POST", "/partners", {"code": code, "name": "Khach " + code, "is_customer": True, "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["pid"] = pid
    dv = call("POST", "/items", {"code": "DVBT", "name": "Phi bao tri nam", "unit": "Gói", "item_type": "service", "vat_rate": 10, "is_active": True,
                                 "revenue_account": "3387"})["id"]
    hh = call("POST", "/items", {"code": "HH", "name": "Hang hoa", "unit": "Cái", "item_type": "service", "vat_rate": 10, "is_active": True, "revenue_account": "5111"})["id"]
    inv = tv("HD", "2026-01-05", [{"item_id": dv, "quantity": 1, "unit_price": 12_000_000}], pid["KH01"])
    other = tv("HD", "2026-01-06", [{"item_id": hh, "quantity": 1, "unit_price": 1_000_000}], pid["KH01"])
    check(bal("3387", pid["KH01"]) == -12_000_000, "hoá đơn phí bảo trì ghi Có 3387 theo khách")

    # 1) Chứng từ thu phí của khách: chỉ chứng từ ghi Có 3387 của đúng khách.
    src = call("GET", f"/service-contracts/invoice-sources?partnerId={pid['KH01']}")
    check([x["voucher_id"] for x in src] == [inv] and float(src[0]["amount"]) == 12_000_000, "chứng từ ghi Có 3387 của KH01")
    check(call("GET", f"/service-contracts/invoice-sources?partnerId={pid['KH02']}") == [], "KH02 chưa có chứng từ")

    base = {"code": "HD01", "name": "Bao tri may chu", "partner_id": pid["KH01"], "start_date": "2026-01-01", "end_date": "2026-12-31",
            "interval_months": 3, "fee": 12_000_000, "note": None, "is_active": True, "serials": [], "revenue_account": "5113", "invoice_voucher_id": inv}
    def ct(body, expect=200, oid=None):
        r = call("PUT" if oid else "POST", f"/service-contracts/{oid}" if oid else "/service-contracts", dict(base, **body), expect)
        return r.get("id") if isinstance(r, dict) else None
    ct({"fee": 0}, expect=400)                                   # phân bổ cần có phí
    ct({"invoice_voucher_id": other}, expect=400)                # chứng từ không ghi Có 3387
    ct({"revenue_account": "3311"}, expect=400)                  # TK doanh thu sai loại
    c1 = ct({})
    d = deferred()["DV-HD01"]
    check(d["service_contract_id"] == c1 and d["service_contract_code"] == "HD01" and d["months"] == 12 and float(d["amount"]) == 12_000_000
          and d["revenue_account"] == "5113" and d["source_voucher_id"] == inv and d["partner_id"] == pid["KH01"] and d["start_month"][:10] == "2026-01-01",
          "hợp đồng tự lập khoản DV-HD01: 12 tháng, chứng từ gốc là hoá đơn phí")
    check(call("GET", "/deferred-revenues/sources") == [], "hoá đơn đã gắn khoản → hết trong danh sách lập từ chứng từ")
    check([x["voucher_id"] for x in call("GET", f"/service-contracts/invoice-sources?partnerId={pid['KH01']}&contractId={c1}")] == [inv],
          "chứng từ của chính hợp đồng vẫn chọn lại được")
    check(call("GET", f"/service-contracts/invoice-sources?partnerId={pid['KH01']}") == [], "hợp đồng khác không chọn được chứng từ đã gắn")
    call("PUT", f"/deferred-revenues/{d['id']}", {"code": "X", "name": "X", "partner_id": None, "source_voucher_id": None, "start_month": "2026-01-01",
                                                  "months": 1, "amount": 1, "allocated_before": 0, "deferred_account": "3387", "revenue_account": "5113",
                                                  "job_id": None, "description": None, "is_active": True}, expect=409)
    call("DELETE", f"/deferred-revenues/{d['id']}", expect=409)

    # 2) Cuối kỳ tháng 01: Nợ 3387 / Có 5113 1 tr theo khách.
    p = preview(1)
    check(any("DV-HD01" in (l.get("description") or "") and float(l["amount"]) == 1_000_000 for l in p["lines"]), "xem trước tháng 01: 1.000.000")
    pe("run", 1)
    check(bal("5113") == -1_000_000 and bal("3387", pid["KH01"]) == -11_000_000, "tháng 01: Có 5113 1 tr, 3387 KH01 còn 11 tr")
    c = contracts()["HD01"]
    check(float(c["fee_allocated"]) == 1_000_000 and float(c["fee_remaining"]) == 11_000_000 and c["invoice_no"] and c["revenue_account"] == "5113"
          and c["fee_months"] == 12, "danh sách hợp đồng: đã phân bổ / còn lại / chứng từ thu phí")

    # 3) Gia hạn tới 30/06/2027 (18 tháng) → tháng 02 = 12 tr × 2 / 18 − 1 tr. Không đổi TK, tháng bắt đầu, không bỏ phân bổ, không xoá.
    ct({"end_date": "2027-06-30"}, oid=c1)
    check(deferred()["DV-HD01"]["months"] == 18, "gia hạn → 18 tháng")
    ct({"revenue_account": "5111"}, expect=400, oid=c1)
    ct({"start_date": "2026-02-01"}, expect=400, oid=c1)
    ct({"start_date": "2026-01-10", "end_date": "2027-07-09"}, oid=c1)          # cùng tháng bắt đầu → được (18 tháng)
    check(deferred()["DV-HD01"]["months"] == 18, "đổi ngày trong tháng bắt đầu được")
    ct({"fee": 500_000}, expect=400, oid=c1)                                   # nhỏ hơn số đã phân bổ
    ct({"revenue_account": None}, expect=409, oid=c1)
    call("DELETE", f"/service-contracts/{c1}", expect=409)
    pe("run", 2)
    check(bal("5113") == -1_333_333, f"tháng 02: luỹ kế 12 tr × 2 / 18 ({bal('5113')})")

    # 4) Ngừng hợp đồng → ngừng phân bổ.
    ct({"start_date": "2026-01-10", "end_date": "2027-07-09", "is_active": False}, oid=c1)
    check(not any("DV-HD01" in (l.get("description") or "") for l in preview(3)["lines"]), "hợp đồng ngừng → tháng 03 không phân bổ")
    ct({"start_date": "2026-01-10", "end_date": "2027-07-09"}, oid=c1)
    check(any("DV-HD01" in (l.get("description") or "") for l in preview(3)["lines"]), "hiệu lực lại → phân bổ tiếp")

    # 5) Huỷ các tháng đã phân bổ → bỏ phân bổ được (xoá khoản), bật lại lập khoản mới.
    pe("undo", 2); pe("undo", 1)
    ct({"start_date": "2026-01-10", "end_date": "2027-07-09", "revenue_account": None}, oid=c1)
    check("DV-HD01" not in deferred() and contracts()["HD01"]["invoice_voucher_id"] is None, "bỏ phân bổ: xoá khoản, bỏ chứng từ thu phí")
    ct({}, oid=c1)
    check(deferred()["DV-HD01"]["months"] == 12, "bật lại: lập khoản mới")

    # 6) Việc cần làm: hợp đồng phân bổ phí chưa gắn chứng từ thu phí (đã bắt đầu).
    check("service-contract-fees" not in todo(), "chưa có việc thiếu chứng từ thu phí")
    c2 = ct({"code": "HD02", "partner_id": pid["KH02"], "fee": 6_000_000, "invoice_voucher_id": None})
    c3 = ct({"code": "HD03", "partner_id": pid["KH02"], "fee": 2_000_000, "invoice_voucher_id": None,
             "start_date": (today + datetime.timedelta(days=40)).isoformat(), "end_date": (today + datetime.timedelta(days=400)).isoformat()})
    t = todo().get("service-contract-fees")
    check(t is not None and t["count"] == 1 and float(t["amount"]) == 6_000_000 and t["route"] == "sales/service-contracts", f"việc: {t and t['title']}")
    call("DELETE", f"/service-contracts/{c3}")
    check("DV-HD03" not in deferred(), "xoá hợp đồng chưa phân bổ → xoá khoản theo")
    st["c1"] = c1; st["c2"] = c2; save()
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from deferred_revenue_lines where company_id = {cid}; delete from period_jobs where company_id = {cid}; "
                  f"delete from deferred_revenues where company_id = {cid}; delete from service_contracts where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
