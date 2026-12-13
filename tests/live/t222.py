# Thử live (177): bảng tổng hợp dữ liệu hoá đơn điện tử 01/TH-HĐĐT (điểm a.1 khoản 3 Điều 16 NĐ 254/2026/NĐ-CP; mẫu TT 91/2026/TT-BTC; XML BTHDLieu QĐ 1233/QĐ-CT):
# ký hiệu không mã chuyển theo bảng tổng hợp, bảng lần đầu / lập lại / bổ sung, hạn gửi theo kỳ khai GTGT, hoá đơn thay thế kỳ sau, bảng riêng theo bảng kê 01/BK-ĐCTT,
# chặn 04/SS cho hoá đơn đã gửi theo bảng, không tiếp nhận → lập lại bảng.
# Chạy: python -I tests/live/t222.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state222.json")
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


import io
import openpyxl


def hd(date, partner, price, item):
    return call("POST", "/trade-vouchers", {
        "voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
        "partner_address": None, "contact_person": None, "description": f"Cuoc vien thong {date}", "header_account": "131", "invoice_series": None,
        "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
        "exchange_rate": 1, "cost_method": "value", "costs": None,
        "lines": [{"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": 1, "unit_price": price, "order_line_id": None}]})["id"]


def issue(v, date, sid):
    eid = call("POST", "/einvoices/prepare", {"voucher_id": v, "series_id": sid})["id"]
    call("POST", f"/einvoices/{eid}/issue", {"issue_date": date, "series_id": sid})
    return eid


def ser(s, summary, expect=200):
    r = call("POST", "/einvoice/series", {"template_code": "1", "serial": s, "name": None, "is_default": False, "is_active": True, "note": None,
                                          "connection_id": None, "provider_template": None, "provider_invoice_type": None, "summary_transfer": summary}, expect)
    return r.get("id")


def make(no, expect=200, eid=None, place="Ha Noi", date="2026-12-02", y=2026, typ="T"):
    r = call("POST", "/einvoice/summaries", {"period_type": typ, "period_year": y, "period_no": no, "currency": "VND", "goods_type": 9, "summary_date": date,
                                             "place": place, "note": None, "einvoice_id": eid}, expect)
    return r.get("id") if expect == 200 else r.get("error", "")


def view(sid):
    return call("GET", f"/einvoice/summaries/{sid}")


def xml(sid):
    return call("GET", f"/einvoice/summaries/{sid}/xml", raw=True).decode("utf-8")


if step == "run":
    cid = call("POST", "/companies", {"code": "T222", "name": "Cong ty vien thong thu bang tong hop", "tax_code": "0101112222", "address": "1 Duong Thu, Ha Noi",
                                      "phone": None, "email": None, "director": "Nguyen Van A", "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    sql(f"insert into partners(company_id, code, name, tax_code, address, is_supplier, is_customer) values "
        f"({cid}, 'TB0001', 'Thue bao Mot', '0300000001', '2 Duong Mua', false, true), ({cid}, 'TB0002', 'Thue bao Hai', null, '3 Duong Mua', false, true)")
    k1 = int(sql(f"select id from partners where company_id = {cid} and code = 'TB0001'"))
    k2 = int(sql(f"select id from partners where company_id = {cid} and code = 'TB0002'"))
    dv = call("POST", "/items", {"code": "CUOC", "name": "Cuoc vien thong", "unit": "Thang", "item_type": "service", "vat_rate": 10, "is_active": True,
                                 "cost_method": "average"})["id"]
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})

    # 1) Ký hiệu: chỉ ký hiệu không mã (K) mới chuyển theo bảng tổng hợp.
    ser("C26TVT", True, 400)
    sv = ser("K26TVT", True)
    so = ser("K26TAB", False)
    d = call("GET", "/einvoice/summaries/defaults")
    check(d["period_type"] == "T" and d["period_no"] == 11 and d["series"] == ["1K26TVT"] and not d["registered"],
          "mặc định: kỳ tháng 11/2026 (kỳ khai GTGT), ký hiệu chuyển theo bảng, chưa khai phương thức trên 01/ĐKTĐ")

    # 2) Hoá đơn tháng 11: hai hoá đơn ký hiệu chuyển theo bảng + một hoá đơn ký hiệu khác (không lên bảng).
    e1 = issue(hd("2026-11-03", k1, 200_000, dv), "2026-11-03", sv)
    e2 = issue(hd("2026-11-10", k2, 150_000, dv), "2026-11-10", sv)
    issue(hd("2026-11-12", k1, 99_000, dv), "2026-11-12", so)
    p = call("GET", "/einvoice/summaries/pending?periodType=T&periodYear=2026&periodNo=11")
    check(sorted(x["id"] for x in p) == sorted([e1, e2]), "hoá đơn chưa tổng hợp tháng 11: chỉ ký hiệu K26TVT")
    s1 = make(11)
    v = view(s1)
    check(v["first_time"] and v["seq_no"] == 1 and v["invoices"] == 2 and v["lines"] == 2 and float(v["total"]) == 385_000 and v["errors"] == []
          and v["due_date"].startswith("2026-12-21"), "bảng lần đầu số 1: 2 hoá đơn, 385.000, hạn 21/12/2026 (20/12 Chủ nhật)")
    r0 = v["rows"][0]
    check(r0["buyer_tax_code"] == "0300000001" and r0["customer_code"] == "TB0001" and r0["vat_rate"] == "10%" and float(r0["vat"]) == 20_000
          and r0["status_label"] == "Mới", "dòng: người mua, MST, mã khách hàng, thuế suất, thuế, trạng thái Mới")
    x = xml(s1)
    check("<MSo>01/TH-HĐĐT</MSo>" in x and "<KDLieu>11/2026</KDLieu>" in x and "<LDau>1</LDau>" in x and "<MKHang>TB0002</MKHang>" in x
          and x.count("<DLieu>") == 2 and "<TThai>0</TThai>" in x and "<LHHoa>9</LHHoa>" in x and "<PBan>2.1.1</PBan>" in x, "XML BTHDLieu QĐ 1233")
    wb = openpyxl.load_workbook(io.BytesIO(call("GET", f"/einvoice/summaries/{s1}/xlsx", raw=True)))
    ws = wb.active
    check(ws.cell(11, 9).value.startswith("Tổng giá trị") and ws.cell(12, 20).value == "(20)" and ws.cell(13, 2).value == "1K26TVT"
          and ws.cell(13, 3).value == "00000001" and ws.cell(13, 16).value == "Mới", "Excel mẫu 01/TH-HĐĐT 20 cột")
    make(11, 400)                                                                                            # không còn hoá đơn chưa tổng hợp

    # 3) Hoá đơn lập thêm trong kỳ: bảng nháp lập lại được; gửi rồi thì hoá đơn mới vào bảng bổ sung.
    e3 = issue(hd("2026-11-25", k1, 50_000, dv), "2026-11-25", sv)
    call("POST", f"/einvoice/summaries/{s1}/rebuild")
    check(view(s1)["invoices"] == 3, "lập lại bảng nháp: thêm hoá đơn mới trong kỳ")
    call("PUT", f"/einvoice/summaries/{s1}", {"goods_type": 9, "summary_date": "2026-12-03", "place": None, "note": None})
    m = call("POST", f"/einvoice/summaries/{s1}/submit", {"date": "2026-12-03", "reference": None, "reason": None}, 400)
    check("địa danh" in m["error"], "gửi bảng thiếu địa danh → chặn")
    call("PUT", f"/einvoice/summaries/{s1}", {"goods_type": 9, "summary_date": "2026-12-03", "place": "Ha Noi", "note": None})
    call("POST", f"/einvoice/summaries/{s1}/submit", {"date": "2026-12-04", "reference": "GD-0001", "reason": None})
    call("POST", f"/einvoice/summaries/{s1}/rebuild", None, 409)
    call("DELETE", f"/einvoice/summaries/{s1}", None, 409)
    e4 = issue(hd("2026-11-28", k2, 30_000, dv), "2026-11-28", sv)
    s2 = make(11, date="2026-12-05")
    v2 = view(s2)
    check(not v2["first_time"] and v2["supplement_no"] == 1 and v2["seq_no"] == 2 and v2["invoices"] == 1, "bảng bổ sung lần 1, số 2: hoá đơn còn thiếu")
    check("<LDau>0</LDau>" in xml(s2) and "<BSLThu>1</BSLThu>" in xml(s2), "XML bảng bổ sung: LDau 0, BSLThu 1")
    call("POST", f"/einvoice/summaries/{s1}/accept", {"date": "2026-12-05", "reference": "TB-KTDL-1", "reason": None})

    # 4) 04/SS: hoá đơn đã gửi theo bảng tổng hợp không gửi thông báo sai sót (điểm đ khoản 1 Điều 10 TT 91) — điều chỉnh / thay thế trên bảng kỳ sau.
    m = call("POST", "/einvoice/error-notices", {"kind": 1, "notice_date": "2026-12-06", "place": "Ha Noi", "tax_notice_no": None, "tax_notice_date": None,
                                                  "note": None, "lines": [{"einvoice_id": e1, "nature": "notify", "reason": "Sai dia chi"}]}, 400)
    check("Bảng tổng hợp" in m["error"], "04/SS cho hoá đơn đã gửi theo bảng tổng hợp → chặn")
    rp = call("POST", f"/einvoices/{e1}/replace", {"reason": 13})["id"]
    call("POST", f"/einvoices/{rp}/issue", {"issue_date": "2026-12-06", "series_id": sv})   # lập sai, chuyển theo bảng tổng hợp: không bắt buộc thoả thuận (178)
    s3 = make(12, date="2026-12-07")
    v3 = view(s3)
    check(v3["first_time"] and v3["seq_no"] == 1 and v3["rows"][0]["status_label"] == "Thay thế" and "số 00000001" in v3["rows"][0]["related"],
          "bảng tháng 12: hoá đơn thay thế, ghi hoá đơn bị thay thế")
    x3 = xml(s3)
    check("<TThai>3</TThai>" in x3 and "<KHHDCLQuan>K26TVT</KHHDCLQuan>" in x3 and "<SHDCLQuan>00000001</SHDCLQuan>" in x3 and "<LDDCTThe>13</LDDCTThe>" in x3,
          "XML: TThai 3 + thông tin hoá đơn liên quan")

    # 5) Cơ quan thuế không tiếp nhận bảng bổ sung → hoá đơn lên lại bảng mới; bảng cũ không mở lại được.
    call("POST", f"/einvoice/summaries/{s2}/submit", {"date": "2026-12-06", "reference": None, "reason": None})
    call("POST", f"/einvoice/summaries/{s2}/reject", {"date": "2026-12-07", "reference": None, "reason": "Sai dinh dang du lieu"})
    s4 = make(11, date="2026-12-08")
    v4 = view(s4)
    check(not v4["first_time"] and v4["supplement_no"] == 1 and v4["seq_no"] == 3 and v4["rows"][0]["invoice_no"] == 4,
          "bảng mới thay bảng không tiếp nhận: bổ sung lần 1, số 3")
    call("POST", f"/einvoice/summaries/{s2}/reopen", None, 409)
    call("DELETE", f"/einvoice/summaries/{s4}")

    # 6) Thay thế theo bảng kê 01/BK-ĐCTT → bảng riêng một hoá đơn, kèm số / ngày bảng kê.
    e6 = issue(hd("2026-12-08", k1, 70_000, dv), "2026-12-08", sv)
    e7 = issue(hd("2026-12-09", k1, 80_000, dv), "2026-12-09", sv)
    lid = call("POST", "/einvoice/error-lists", {"kind": "replace", "list_no": "BK-T222", "list_date": "2026-12-10", "partner_id": k1, "reason_code": 13,
                                                  "reason": "Sai don gia cuoc", "note": None,
                                                  "items": [{"einvoice_id": e6, "adjust_voucher_id": None}, {"einvoice_id": e7, "adjust_voucher_id": None}]})["id"]
    rl = call("POST", f"/einvoice/error-lists/{lid}/prepare", {"series_id": sv})["id"]
    call("POST", f"/einvoices/{rl}/issue", {"issue_date": "2026-12-10", "series_id": sv})
    pend = call("GET", "/einvoice/summaries/pending?periodType=T&periodYear=2026&periodNo=12")
    check(any(x["id"] == rl and x["list_no"] == "BK-T222" for x in pend), "hoá đơn theo bảng kê: chờ bảng riêng")
    call("POST", f"/einvoice/summaries/{s3}/rebuild")
    v3 = view(s3)
    check(v3["invoices"] == 3 and rl not in [r["einvoice_id"] for r in v3["rows"]], "bảng chung lập lại: thêm 2 hoá đơn gốc, không lấy hoá đơn theo bảng kê")
    make(12, 400, eid=e6, date="2026-12-11")                                                                 # hoá đơn không theo bảng kê
    s5 = make(12, eid=rl, date="2026-12-11")
    v5 = view(s5)
    check(v5["list_no"] == "BK-T222" and v5["invoices"] == 1 and v5["rows"][0]["status_label"] == "Thay thế" and "Bảng kê 01/BK-ĐCTT số BK-T222" in v5["rows"][0]["related"]
          and not v5["first_time"], "bảng riêng theo bảng kê: một hoá đơn, ghi bảng kê, là bảng bổ sung của kỳ")
    x5 = xml(s5)
    check("<SBKCLQuan>BK-T222</SBKCLQuan>" in x5 and "<NBKCLQuan>2026-12-10</NBKCLQuan>" in x5 and "<LHDCLQuan>" not in x5, "XML: SBKCLQuan / NBKCLQuan, không có hoá đơn liên quan đơn lẻ")
    call("POST", f"/einvoice/summaries/{s5}/submit", {"date": "2026-12-11", "reference": None, "reason": None}, 409)   # bảng trước (s3) chưa gửi
    call("DELETE", f"/einvoice/summaries/{s3}", None, 409)                                                  # đã có bảng lập sau

    # 7) Bỏ cờ ký hiệu khi hoá đơn đã lên bảng → chặn.
    call("PUT", f"/einvoice/series/{sv}", {"template_code": "1", "serial": "K26TVT", "name": None, "is_default": False, "is_active": True, "note": None,
                                          "connection_id": None, "provider_template": None, "provider_invoice_type": None, "summary_transfer": False}, 409)
    check(len(call("GET", "/einvoice/summaries?year=2026")) == 4, "danh sách năm 2026: 4 bảng (bảng thay bảng không tiếp nhận đã xoá)")
    print("cid", cid)
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoice_summaries where company_id = {cid}; update einvoices set error_list_id = null where company_id = {cid}; "
                  f"delete from einvoice_error_notices where company_id = {cid}; delete from einvoice_error_lists where company_id = {cid}; "
                  f"delete from einvoices where company_id = {cid}; delete from einvoice_series where company_id = {cid}; "
                  f"delete from einvoice_connections where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
