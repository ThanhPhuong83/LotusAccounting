# Thử live (174): bảng kê các hoá đơn điện tử đã lập sai 01/BK-ĐCTT (khoản 1 Điều 10 TT 91/2026/TT-BTC) — một hoá đơn thay thế / điều chỉnh cho nhiều
# hoá đơn của cùng người mua trong cùng tháng; XML TCHDon 3 / 4 + SBKCLQuan / NBKCLQuan (QĐ 1233/QĐ-CT); mẫu Excel 28 cột; nhà cung cấp chưa hỗ trợ → chặn.
# Chạy: python -I tests/live/t219.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state219.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, raw=False, files=None):
    data, headers = None, dict(H)
    if files is not None:
        boundary = "b219b219"
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: application/octet-stream\r\n\r\n".encode()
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
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def voucher(t, date, partner, qty, price, src=None, post=True):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"Thu 219 {t} {date}", "header_account": "131", "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None,
         "lines": [{"item_id": st["dv"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": None, "quantity": qty, "unit_price": price, "order_line_id": None,
                    "source_line_id": src}]}
    return b


def new(t, date, partner, qty, price, src=None):
    return call("POST", "/trade-vouchers", voucher(t, date, partner, qty, price, src))["id"]


def line_id(v):
    return call("GET", f"/trade-vouchers/{v}")["lines"][0]["id"]


def issue(v, date, series_id=None):
    eid = call("POST", "/einvoices/prepare", {"voucher_id": v, "series_id": series_id})["id"]
    r = call("POST", f"/einvoices/{eid}/issue", {"issue_date": date, "series_id": series_id})
    return eid, r


def lst(kind, no, date, partner, items, reason_code=13, reason="Sai don gia dich vu", expect=200, lid=None):
    body = {"kind": kind, "list_no": no, "list_date": date, "partner_id": partner, "reason_code": reason_code, "reason": reason, "note": None,
            "items": [{"einvoice_id": e, "adjust_voucher_id": a} for e, a in items]}
    r = call("PUT" if lid else "POST", f"/einvoice/error-lists/{lid}" if lid else "/einvoice/error-lists", body, expect)
    return r.get("id") if r else None


def status(eid):
    return sql(f"select status from einvoices where id = {eid}")


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T219", "name": "Don vi thu bang ke 01/BK-DCTT", "tax_code": "0101112219", "address": "1 Duong Thu, Ha Noi",
                                      "phone": None, "email": None, "director": "Nguyen Van A", "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/import/partners?apply=true&replace=false",
         files=("partners.xlsx", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng", "Mã số thuế", "Địa chỉ"],
                                      [["KH01", "Cong ty Mua Mot", "", "x", "0300000001", "2 Duong Mua"],
                                       ["KH02", "Cong ty Mua Hai", "", "x", "0300000002", "3 Duong Mua"]])))
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    kh2 = int(sql(f"select id from partners where company_id = {cid} and code = 'KH02'"))
    st["dv"] = call("POST", "/items", {"code": "DV219", "name": "Dich vu bao tri", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average"})["id"]; save()
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    # Hoá đơn gốc (cấp số theo ngày tăng dần).
    h4 = new("HD", "2026-11-28", kh, 1, 100_000)
    h1 = new("HD", "2026-12-01", kh, 1, 1_000_000)
    h2 = new("HD", "2026-12-02", kh, 2, 500_000)
    h3 = new("HD", "2026-12-03", kh2, 1, 700_000)
    h5 = new("HD", "2026-12-06", kh, 1, 300_000)
    h6 = new("HD", "2026-12-07", kh, 2, 200_000)
    h7 = new("HD", "2026-12-08", kh, 1, 400_000)
    h8 = new("HD", "2026-12-08", kh, 1, 450_000)
    e = {}
    for name, v, d in (("e4", h4, "2026-11-28"), ("e1", h1, "2026-12-01"), ("e2", h2, "2026-12-02"), ("e3", h3, "2026-12-03"),
                       ("e5", h5, "2026-12-06"), ("e6", h6, "2026-12-07"), ("e7", h7, "2026-12-08"), ("e8", h8, "2026-12-08")):
        e[name], _ = issue(v, d)
    if step == "ui":
        l1 = lst("replace", "BK-R01", "2026-12-05", kh, [(e["e1"], None), (e["e2"], None)])
        call("POST", f"/einvoice/error-lists/{l1}/prepare", {"series_id": None})
        t5 = new("TL", "2026-12-08", kh, 1, 300_000, src=line_id(h5))
        t6 = new("TL", "2026-12-08", kh, 1, 200_000, src=line_id(h6))
        lst("adjust", "BK-D01", "2026-12-09", kh, [(e["e5"], t5), (e["e6"], t6)], 13, "Cung sai so luong dich vu")
        print("cid", cid)
        sys.exit(0)

    # 1) Kiểm tra khi lập bảng kê.
    lst("replace", "X", "2026-12-05", kh, [(e["e1"], None)], expect=400)                                     # một hoá đơn
    lst("replace", "X", "2026-12-05", kh, [(e["e1"], None), (e["e3"], None)], expect=400)                    # khác người mua
    lst("replace", "X", "2026-12-05", kh, [(e["e1"], None), (e["e4"], None)], expect=400)                    # khác tháng
    lst("replace", "X", "2026-12-01", kh, [(e["e1"], None), (e["e2"], None)], expect=400)                    # trước hoá đơn muộn nhất
    lst("replace", "X", "2026-12-05", kh, [(e["e1"], None), (e["e2"], None)], reason_code=5, expect=400)     # lý do 5 chỉ điều chỉnh
    lst("replace", "X", "2026-12-05", kh, [(e["e1"], h7), (e["e2"], None)], expect=400)                      # thay thế không dùng chứng từ điều chỉnh
    l1 = lst("replace", "BK-R01", "2026-12-10", kh, [(e["e1"], None), (e["e2"], None)])
    lst("replace", "BK-R01", "2026-12-09", kh, [(e["e7"], None), (e["e8"], None)], expect=409)               # trùng số
    lst("replace", "BK-R02", "2026-12-09", kh, [(e["e1"], None), (e["e7"], None)], expect=409)               # e1 đang ở bảng kê khác
    call("POST", f"/einvoices/{e['e1']}/replace", None, 409)                                                  # không xử lý đơn lẻ song song
    cand = call("GET", f"/einvoice/error-lists/candidates?partnerId={kh}&month=2026-12-01")
    ci = {x["id"]: x for x in cand["invoices"]}
    check(e["e4"] not in ci and e["e3"] not in ci and ci[e["e1"]]["other_list"] == "BK-R01" and ci[e["e7"]]["other_list"] is None,
          "ứng viên: hoá đơn còn hiệu lực của người mua trong tháng, đánh dấu đang ở bảng kê khác")
    # 2) Thay thế nhiều hoá đơn: lập bản nháp → mở chứng từ để sửa → phát hành → hoá đơn cũ bị thay thế.
    body1 = voucher("HD", "2026-12-01", kh, 1, 1_200_000)
    call("PUT", f"/trade-vouchers/{h1}", body1, 409)
    r = call("POST", f"/einvoice/error-lists/{l1}/prepare", {"series_id": None})["id"]
    check(call("POST", f"/einvoice/error-lists/{l1}/prepare", {"series_id": None})["id"] == r, "lập lại bản nháp giữ hoá đơn xử lý")
    lst("replace", "BK-R01", "2026-12-05", kh, [(e["e1"], None), (e["e2"], None)], expect=409, lid=l1)   # có bản nháp → không sửa
    call("DELETE", f"/einvoice/error-lists/{l1}", None, 409)
    call("PUT", f"/trade-vouchers/{h1}", body1)                                                             # đang thay thế theo bảng kê → sửa được
    rows = call("GET", "/einvoices?from=2026-12-01&to=2026-12-31")
    rv = {x["voucher_id"]: x for x in rows}
    check(rv[h1]["pending_replace_id"] == r and rv[h2]["pending_replace_id"] == r and rv[h1]["in_error_list"] == "BK-R01",
          "màn hoá đơn: hoá đơn gốc thấy bản thay thế theo bảng kê")
    r = call("POST", f"/einvoice/error-lists/{l1}/prepare", {"series_id": None})["id"]
    x = sql(f"select xml from einvoices where id = {r}")
    check("<TCHDon>3</TCHDon>" in x and "<SBKCLQuan>BK-R01</SBKCLQuan>" in x and "<NBKCLQuan>2026-12-10</NBKCLQuan>" in x and "<LDDCTThe>13</LDDCTThe>" in x
          and "SHDCLQuan" not in x, "XML thay thế nhiều hoá đơn: TCHDon 3, số / ngày bảng kê, không có số hoá đơn đơn lẻ")
    check(float(sql(f"select total_payment from einvoices where id = {r}")) == 2_420_000, "tổng tiền = chứng từ đã sửa của các hoá đơn (1,2tr + 1tr, thuế 10%)")
    d = call("GET", f"/einvoice/error-lists/{l1}")
    check(len(d["rows"]) == 2 and d["rows"][0]["note"] == "Tăng đơn giá từ 1.000.000 lên 1.200.000" and d["rows"][0]["diff_net"] == 200_000
          and d["rows"][1]["diff_net"] == 0 and d["total_diff"] == 220_000 and d["problems"] == [], "dòng bảng kê: trước / sau / chênh lệch, ghi chú")
    wb = openpyxl.load_workbook(io.BytesIO(call("GET", f"/einvoice/error-lists/{l1}/xlsx", raw=True)))
    ws = wb.active
    vals = [[c for c in row] for row in ws.iter_rows(values_only=True)]
    flat = [str(c) for row in vals for c in row if c is not None]
    check("BẢNG KÊ CÁC HÓA ĐƠN ĐIỆN TỬ ĐÃ LẬP SAI" in flat and "(28)" in flat and "Chênh lệch (**)" in flat and "Thay thế ☒" in " ".join(flat)
          and any("NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT BÊN MUA" in f for f in flat), "mẫu Excel 01/BK-ĐCTT: tiêu đề, 28 cột, chữ ký hai bên")
    data = [row for row in vals if row[0] == 1]
    no1 = int(sql(f"select invoice_no from einvoices where id = {e['e1']}"))
    check(len(data) == 1 and data[0][3] == f"{no1:08d}" and data[0][24] == 200_000,
          "Excel: số hoá đơn trước, chênh lệch thành tiền")
    m = call("POST", f"/einvoices/{r}/issue", {"issue_date": "2026-12-09"}, 400)                             # trước ngày bảng kê
    m = call("POST", f"/einvoices/{r}/issue", {"issue_date": "2026-12-12"}, 400)                             # lập sai: thiếu thoả thuận người mua
    check("điểm b khoản 1 Điều 10" in str(m), "bảng kê lập sai: thiếu căn cứ người mua → chặn")
    ir = call("POST", f"/einvoices/{r}/issue", {"issue_date": "2026-12-12", "agreement_desc": "Biên bản xác nhận sai sót BK-R01", "agreement_date": "2026-12-10"})
    check(status(e["e1"]) == "replaced" and status(e["e2"]) == "replaced", "phát hành → các hoá đơn trên bảng kê bị thay thế")
    check(sql(f"select count(*) from einvoice_events where einvoice_id in ({e['e1']}, {e['e2']}) and action = 'replaced' and message like '%BK-R01%'") == "2",
          "lịch sử hoá đơn cũ ghi bị thay thế theo bảng kê")
    call("PUT", f"/trade-vouchers/{h1}", body1, 409)                                                        # đã phát hành bản thay thế → khoá lại
    call("DELETE", f"/einvoice/error-lists/{l1}", None, 409)
    check(len(call("GET", f"/einvoices/{r}/pdf", raw=True)) > 1000, "bản thể hiện PDF hoá đơn theo bảng kê")
    rv = {x["voucher_id"]: x for x in call("GET", "/einvoices?from=2026-12-01&to=2026-12-31")}
    check("BK-R01" in (rv[h1]["related_label"] or ""), "màn hoá đơn: hoá đơn liên quan = bảng kê")

    # 3) Điều chỉnh nhiều hoá đơn (giảm) từ chứng từ trả lại từng hoá đơn.
    t5 = new("TL", "2026-12-08", kh, 1, 300_000, src=line_id(h5))
    t6 = new("TL", "2026-12-08", kh, 1, 200_000, src=line_id(h6))
    hx = new("HD", "2026-12-09", kh, 1, 50_000)
    lst("adjust", "X", "2026-12-09", kh, [(e["e5"], t5), (e["e6"], None)], 5, expect=400)                    # thiếu chứng từ điều chỉnh
    lst("adjust", "X", "2026-12-09", kh, [(e["e5"], t5), (e["e6"], hx)], 5, expect=400)                      # khác loại (giảm + tăng)
    lst("adjust", "X", "2026-12-09", kh, [(e["e5"], t6), (e["e6"], t5)], 5, expect=400)                      # trả lại chỉ tới hoá đơn khác
    lst("adjust", "X", "2026-12-09", kh, [(e["e5"], h5), (e["e6"], t6)], 5, expect=400)                      # chứng từ của chính hoá đơn
    lst("adjust", "X", "2026-12-12", kh, [(r, hx), (e["e5"], t5)], 13, expect=400)                           # hoá đơn thay thế → lần sau thay thế (6a)
    l2 = lst("adjust", "BK-D01", "2026-12-09", kh, [(e["e5"], t5), (e["e6"], t6)], 13, "Cung sai so luong dich vu")
    call("POST", "/einvoices/adjust", {"voucher_id": t5, "related_id": e["e5"]}, 409)                         # chứng từ đã gắn bảng kê
    call("POST", "/einvoices/prepare", {"voucher_id": t6}, 409)
    a = call("POST", f"/einvoice/error-lists/{l2}/prepare", {"series_id": None})["id"]
    x = sql(f"select xml from einvoices where id = {a}")
    check("<TCHDon>4</TCHDon>" in x and "<LDDCTThe>13</LDDCTThe>" in x and "<SBKCLQuan>BK-D01</SBKCLQuan>" in x, "XML điều chỉnh nhiều hoá đơn: TCHDon 4, lý do 13")
    check(float(sql(f"select total_payment from einvoices where id = {a}")) == -550_000, "tổng điều chỉnh giảm = cộng chênh lệch các hoá đơn")
    d = call("GET", f"/einvoice/error-lists/{l2}")
    check([x["diff_net"] for x in d["rows"]] == [-300_000, -200_000] and d["rows"][0]["after"]["quantity"] == 0
          and d["rows"][1]["note"] == "Giảm số lượng từ 2 xuống 1" and d["total_diff"] == -550_000, "dòng bảng kê điều chỉnh: sau = trước + chênh lệch")
    call("POST", f"/einvoices/{a}/issue", {"issue_date": "2026-12-12", "agreement_desc": "Biên bản xác nhận sai sót", "agreement_date": "2026-12-11"})
    check(status(e["e5"]) == "accepted" and status(e["e6"]) == "accepted" and status(a) == "accepted", "điều chỉnh: hoá đơn gốc vẫn hiệu lực")
    call("POST", f"/einvoices/{e['e5']}/replace", None, 409)                                                  # đã điều chỉnh → lần sau điều chỉnh (6a)
    lst("replace", "BK-R09", "2026-12-12", kh, [(e["e5"], None), (e["e7"], None)], expect=400)

    # 4) Nhà cung cấp chưa hỗ trợ (Viettel — chưa có tài liệu tích hợp): chặn lập / phát hành theo bảng kê.
    vc = call("POST", "/einvoice/connections", {"name": "Viettel thu", "provider": "viettel", "environment": "test",
                                                 "api_url": "http://127.0.0.1:9444/services/einvoiceapplication/api/", "username": "0101112219-509",
                                                 "secret_env": "EINV_T217_PW", "supplier_tax_code": None, "timeout_seconds": 15, "is_default": False,
                                                 "is_active": True, "note": None})["id"]
    vs = call("POST", "/einvoice/series", {"template_code": "1", "serial": "C26TVT", "name": None, "is_default": False, "is_active": True, "note": None,
                                           "connection_id": vc, "provider_template": "1/001", "provider_invoice_type": None})["id"]
    l3 = lst("replace", "BK-R03", "2026-12-09", kh, [(e["e7"], None), (e["e8"], None)])
    m = call("POST", f"/einvoice/error-lists/{l3}/prepare", {"series_id": vs}, 409)
    check(sql(f"select count(*) from einvoices where error_list_id = {l3}") == "0", "Viettel: không lập bản nháp theo bảng kê")
    r3 = call("POST", f"/einvoice/error-lists/{l3}/prepare", {"series_id": None})["id"]
    call("POST", f"/einvoices/{r3}/issue", {"issue_date": "2026-12-12", "series_id": vs}, 409)
    call("POST", f"/einvoices/{r3}/cancel", {"reason": "Bo ban nhap"})                                       # bỏ bản nháp
    call("DELETE", f"/einvoice/error-lists/{l3}")
    check(status(e["e7"]) == "accepted", "bỏ bảng kê chưa xử lý")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"update einvoices set error_list_id = null where company_id = {cid}; delete from einvoice_error_lists where company_id = {cid}; "
                  f"delete from einvoices where company_id = {cid}; delete from einvoice_series where company_id = {cid}; "
                  f"delete from einvoice_connections where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
