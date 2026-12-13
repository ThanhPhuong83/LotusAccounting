# Thử live (179): sổ thông báo của cơ quan thuế về hoá đơn điện tử (mẫu Phụ lục IV TT 91/2026/TT-BTC): 01/TB-RSĐT hạn 02 ngày → 04/SS giải trình,
# 01/TB-SSĐT kết quả, đã xử lý / mở lại, gộp kết quả 04/SS, 01/TB-BSTT-NNT hạn theo thông báo, 01/TB-NSD chặn phát hành, 01/TB-SD bỏ chặn.
# Chạy: python -I tests/live/t223.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state223.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, raw=False):
    headers = dict(H)
    data = None
    if body is not None:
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
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    if code >= 400:
        return {"error": txt}
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]



import datetime


def hd(date, partner, price, item):
    return call("POST", "/trade-vouchers", {
        "voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
        "partner_address": None, "contact_person": None, "description": f"Ban hang {date}", "header_account": "131", "invoice_series": None,
        "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
        "exchange_rate": 1, "cost_method": "value", "costs": None,
        "lines": [{"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": 1, "unit_price": price, "order_line_id": None}]})["id"]


def notice(form, no, expect=200, **kw):
    b = dict({"form": form, "notice_no": no, "notice_date": "2026-12-10", "received_date": "2026-12-11", "authority": "Thue co so 1 Ha Noi", "content": None,
              "result": None, "due_date": None, "effective_from": None, "effective_to": None, "scope": None, "note": None, "lines": []}, **kw)
    r = call("POST", "/einvoice/tax-notices", b, expect)
    return r.get("id") if expect == 200 else r.get("error", "")


def one(nid):
    return call("GET", f"/einvoice/tax-notices/{nid}")


TODAY = datetime.date.today().isoformat()
NOW = datetime.datetime.now()
ts = lambda d: d.strftime("%Y-%m-%dT%H:%M:%S")

if step == "run":
    cid = call("POST", "/companies", {"code": "T223", "name": "Cong ty thu so thong bao CQT", "tax_code": "0101112223", "address": "1 Duong Thu, Ha Noi",
                                      "phone": None, "email": None, "director": "Nguyen Van A", "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    sql(f"insert into partners(company_id, code, name, tax_code, address, is_supplier, is_customer) values ({cid}, 'KH01', 'Khach Mot', '0300000001', '2 Duong Mua', false, true)")
    k1 = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    dv = call("POST", "/items", {"code": "DV", "name": "Dich vu tu van", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True,
                                 "cost_method": "average"})["id"]
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    call("PUT", "/tax-filings/settings", {"tax_office_code": "10113", "tax_office_name": "Thue co so 1 Ha Noi", "tax_agent_tax_code": None,
                                          "tax_agent_name": None, "tax_agent_contract": None, "tax_signer": None})
    e1 = call("POST", "/einvoices/prepare", {"voucher_id": hd("2026-12-01", k1, 1_000_000, dv)})["id"]
    no1 = call("POST", f"/einvoices/{e1}/issue", {"issue_date": "2026-12-01"})["invoice_no"]

    # 1) Mẫu thông báo Phụ lục IV.
    forms = call("GET", "/einvoice/tax-notices/forms")
    check(len(forms) == 11 and next(f for f in forms if f["code"] == "rsdt")["default_due_days"] == 2, "11 mẫu thông báo, 01/TB-RSĐT hạn 02 ngày")

    # 2) 01/TB-RSĐT: hoá đơn cần rà soát — hạn = ngày nhận + 2; dòng khớp hoá đơn trong phần mềm.
    m = notice("rsdt", "15/TB-RS", 400)
    check("hoá đơn cần rà soát" in m, "RSĐT thiếu danh sách hoá đơn → chặn")
    rs = notice("rsdt", "15/TB-RS", lines=[
        {"template_code": "1", "serial": "C26TAA", "invoice_no": no1, "invoice_date": "2026-12-01", "apply_type": "Có mã", "reason": "Sai thuế suất mặt hàng"},
        {"template_code": "1", "serial": "C26TAA", "invoice_no": 999, "invoice_date": "2026-12-01", "apply_type": "Có mã", "reason": "Không có trong phần mềm"}])
    n = one(rs)
    check(n["due_date"][:10] == "2026-12-13" and n["status"] == "open" and n["unmatched"] == 1 and n["lines"][0]["einvoice_id"] == e1,
          f"RSĐT: hạn 13/12, chưa xử lý, 1 dòng không có trong phần mềm ({n['due_date']}, {n['status']}, {n['unmatched']})")
    notice("rsdt", "15/TB-RS", 409, lines=[{"template_code": "1", "serial": "C26TAA", "invoice_no": no1, "invoice_date": None, "apply_type": None, "reason": None}])
    todo = {t["key"]: t for t in call("GET", "/todo")["items"]}
    check("einvoice-tax-notice" in todo, f"việc cần làm: thông báo CQT chưa xử lý ({todo.get('einvoice-tax-notice')})")

    # 3) Lập 04/SS giải trình từ RSĐT → gửi → coi là đã trả lời.
    r = call("POST", f"/einvoice/tax-notices/{rs}/reply-notice", {"notice_date": TODAY, "place": "Ha Noi"})
    nid = r["id"]
    check(not r["existing"] and r["skipped"] == 1, "lập 04/SS giải trình: bỏ 1 hoá đơn không có trong phần mềm")
    ss = call("GET", f"/einvoice/error-notices/{nid}")
    check(ss["kind"] == 2 and ss["tax_notice_no"] == "15/TB-RS" and ss["tax_notice_date"][:10] == "2026-12-10" and len(ss["lines"]) == 1
          and ss["lines"][0]["nature"] == "explain", "04/SS loại 2: số / ngày thông báo CQT, cột (8) giải trình")
    check(call("POST", f"/einvoice/tax-notices/{rs}/reply-notice", {})["existing"], "lập lại → trả 04/SS đã có")
    check(one(rs)["status"] == "open", "04/SS còn nháp → thông báo vẫn chưa xử lý")
    call("PUT", f"/einvoice/error-notices/{nid}", {"kind": 2, "notice_date": TODAY, "place": "Ha Noi", "tax_notice_no": "15/TB-RS", "tax_notice_date": "2026-12-10",
         "note": None, "lines": [{"einvoice_id": e1, "nature": "explain", "reason": "Đã rà soát: thuế suất 10% đúng theo hàng hoá"}]})
    call("POST", f"/einvoice/error-notices/{nid}/submit", {"date": TODAY, "reference": "GD223", "reason": None})
    check(one(rs)["status"] == "replied", "gửi 04/SS → thông báo đã trả lời")
    call("DELETE", f"/einvoice/tax-notices/{rs}", expect=409)
    check(all(x["id"] != rs for x in call("GET", "/einvoice/tax-notices?year=2026&openOnly=true")), "lọc chưa xử lý: không còn RSĐT")

    # 4) 01/TB-SSĐT không tiếp nhận → chưa xử lý; ghi nhận đã xử lý.
    notice("ssdt", "16/TB-SS", 400)
    s1 = notice("ssdt", "16/TB-SS", result="rejected", content="Thông tin chưa chính xác")
    check(one(s1)["status"] == "open" and one(s1)["result_label"] == "Không tiếp nhận", "SSĐT không tiếp nhận → chưa xử lý")
    call("POST", f"/einvoice/tax-notices/{s1}/done", {"reply_date": TODAY, "reply_note": "x"}, 400)
    call("POST", f"/einvoice/tax-notices/{s1}/done", {"reply_date": "2026-12-01", "reply_note": "Đã kiểm tra, gửi lại"}, 400)   # trước ngày nhận
    call("POST", f"/einvoice/tax-notices/{s1}/done", {"reply_date": TODAY, "reply_note": "Đã kiểm tra, gửi lại 04/SS"})
    check(one(s1)["status"] == "done", "ghi nhận đã xử lý")
    call("POST", f"/einvoice/tax-notices/{s1}/reopen")
    check(one(s1)["status"] == "open", "mở lại")
    s2 = notice("ssdt", "17/TB-SS", result="accepted")
    check(one(s2)["status"] == "done", "SSĐT tiếp nhận → chỉ ghi nhận")
    call("POST", f"/einvoice/tax-notices/{rs}/reply-notice", {}, 200)

    # 5) Kết quả ghi ở chứng từ gửi đi hiện trong sổ.
    call("POST", f"/einvoice/error-notices/{nid}/accept", {"date": TODAY, "reference": "18/TB-SS", "reason": None})
    lst = call("GET", "/einvoice/tax-notices?year=2026")
    check(any(x["source"] == "error_notice" and x["notice_no"] == "18/TB-SS" and x["form"] == "ssdt" for x in lst), "sổ gộp kết quả 04/SS (01/TB-SSĐT)")

    # 6) 01/TB-BSTT-NNT bắt buộc hạn ghi trên thông báo.
    check("hạn gửi" in notice("bstt", "19/TB-BS", 400), "BSTT thiếu hạn → chặn")
    bs = notice("bstt", "19/TB-BS", due_date="2026-12-20", content="Giải trình doanh thu tháng 11")
    check(one(bs)["due_date"][:10] == "2026-12-20", "BSTT: hạn theo thông báo")

    # 7) 01/TB-NSD đang hiệu lực → không phát hành; 01/TB-SD → phát hành lại được; NSD máy tính tiền không chặn ký hiệu thường.
    e2 = call("POST", "/einvoices/prepare", {"voucher_id": hd(TODAY, k1, 500_000, dv)})["id"]
    notice("nsd", "20/TB-NSD", 400, effective_from=ts(NOW - datetime.timedelta(hours=1)))                      # thiếu phạm vi
    notice("nsd", "21/TB-NSD", effective_from=ts(NOW - datetime.timedelta(hours=2)), scope="cash_register", notice_date=TODAY, received_date=TODAY)
    ns = notice("nsd", "20/TB-NSD", effective_from=ts(NOW - datetime.timedelta(hours=1)), scope="all", notice_date=TODAY, received_date=TODAY)
    m = call("POST", f"/einvoices/{e2}/issue", {"issue_date": TODAY}, 409)
    check("01/TB-NSD số 20/TB-NSD" in m["error"], "ngừng sử dụng hoá đơn đang hiệu lực → chặn phát hành")
    notice("sd", "22/TB-SD", effective_from=ts(NOW - datetime.timedelta(minutes=5)), notice_date=TODAY, received_date=TODAY)
    call("POST", f"/einvoices/{e2}/issue", {"issue_date": TODAY})
    check(sql(f"select status from einvoices where id = {e2}") in ("issued", "sent", "accepted"), "có thông báo tiếp tục sử dụng → phát hành được")
    print("cid", cid)
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoice_tax_notices where company_id = {cid}; delete from einvoice_error_notices where company_id = {cid}; "
                  f"delete from einvoices where company_id = {cid}; delete from einvoice_series where company_id = {cid}; "
                  f"delete from einvoice_connections where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
