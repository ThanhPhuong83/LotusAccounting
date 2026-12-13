# Thử live: quản lý hoá đơn điện tử — danh mục mẫu số / ký hiệu (130), chọn ký hiệu khi lập / phát hành; tờ khai đăng ký sử dụng 01/ĐKTĐ-HĐĐT (131);
# thông báo hoá đơn đã lập sai 04/SS-HĐĐT (132, rà lại 172 theo NĐ 70/2025 + TT 91/2026: thông báo / giải trình, mẫu Excel, không huỷ hoá đơn đã phát hành);
# hoá đơn cần xử lý, lịch sử truyền nhận;
# email gửi hoá đơn (133: mẫu thư, CC, tự gửi; bước gửi thật cần SMTP_SINK=1 + smtp_sink.py C:/temp/smtp177 2525).
# Chạy: python -I tests/live/t177.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state177.json")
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


def ser(t, s, name=None, default=False, active=True, expect=200, sid=None):
    body = {"template_code": t, "serial": s, "name": name, "is_default": default, "is_active": active, "note": None}
    return call("PUT" if sid else "POST", f"/einvoice/series/{sid}" if sid else "/einvoice/series", body, expect)


def rows():
    return {x["voucher_id"]: x for x in call("GET", "/einvoices?from=2026-01-01&to=2026-12-31")}


def series():
    return {x["code"]: x for x in call("GET", "/einvoice/series")}


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T177", "name": "Don vi thu quan ly hoa don", "tax_code": "0101112224", "address": "1 Duong Thu, Ha Noi",
                                      "phone": None, "email": None, "director": "Nguyen Van A", "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng", "Mã số thuế", "Địa chỉ", "Email"],
                         [["KH01", "Khach mot", "", "x", "0300000001", "2 Duong Mua", "kh01@example.com"]]))
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    st["dv"] = call("POST", "/items", {"code": "DV177", "name": "Dich vu bao tri", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average"})["id"]; save()
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    h1 = hd("2026-03-02", kh, 1, 1_000_000)
    h2 = hd("2026-03-05", kh, 2, 500_000)
    if step == "ui":
        ser("1", "K26TBB", "Khong ma - cua hang")
        df = call("GET", "/einvoice/registrations/defaults")
        call("POST", "/einvoice/registrations", dict(df, reg_date="2026-03-10", note=None))
        e1 = call("POST", "/einvoices/prepare", {"voucher_id": h1})["id"]
        call("POST", f"/einvoices/{e1}/issue", {"issue_date": "2026-03-02"})
        call("POST", "/einvoice/error-notices", {"kind": 1, "notice_date": "2026-03-15", "place": None, "tax_notice_no": None, "tax_notice_date": None,
                                                 "note": None, "lines": [{"einvoice_id": e1, "nature": "explain", "reason": "ab"}]})
        stg = call("GET", "/einvoice/settings")
        call("PUT", "/einvoice/settings", dict({k: stg[k] for k in ("provider", "environment", "template_code", "serial", "api_url", "username", "secret_env",
                                                                     "payment_method")}, email_cc="ketoan@test.local", auto_email=True))
        e2 = call("POST", "/einvoices/prepare", {"voucher_id": h2})["id"]
        sql(f"update einvoices set status = 'error', error = 'Ma so thue nguoi mua khong ton tai' where id = {e2}")
        print("cid", cid)
        sys.exit(0)
    # 1) Danh mục ký hiệu: ký hiệu cấu hình là mặc định; thêm, kiểm tra, đổi mặc định.
    s = series()
    check(list(s) == ["1C26TAA"] and s["1C26TAA"]["is_default"] and s["1C26TAA"]["with_code"] and s["1C26TAA"]["year"] == 2026, "cấu hình → ký hiệu mặc định")
    ser("1", "C26XAA", expect=400)
    ser("3", "C26TAA", expect=400)
    ser("1", "c26taa", expect=409)
    kb = ser("1", "K26TBB", "Khong ma - cua hang")["id"]
    tc = ser("2", "C26TCC", "Ban hang", default=True)["id"]
    stg = call("GET", "/einvoice/settings")
    check(stg["template_code"] == "2" and stg["serial"] == "C26TCC" and not series()["1C26TAA"]["is_default"], "đổi mặc định → cấu hình theo")
    ser("2", "C26TCC", default=False, sid=tc, expect=400)                       # bỏ mặc định của ký hiệu đang mặc định
    ser("2", "C26TCC", default=True, active=False, sid=tc, expect=400)
    aa = series()["1C26TAA"]["id"]
    ser("1", "C26TAA", default=True, sid=aa)
    check(call("GET", "/einvoice/settings")["serial"] == "C26TAA", "mặc định lại C26TAA")
    # 2) Lập / phát hành theo ký hiệu chọn; số hoá đơn riêng từng ký hiệu.
    e1 = call("POST", "/einvoices/prepare", {"voucher_id": h1, "series_id": kb})["id"]
    check(sql(f"select template_code || serial from einvoices where id = {e1}") == "1K26TBB", "bản nháp theo ký hiệu chọn")
    call("POST", "/einvoices/prepare", {"voucher_id": h1})
    check(sql(f"select serial from einvoices where id = {e1}") == "K26TBB", "lập lại giữ ký hiệu của bản nháp")
    i1 = call("POST", f"/einvoices/{e1}/issue", {"issue_date": "2026-03-02"})
    e2 = call("POST", "/einvoices/prepare", {"voucher_id": h2})["id"]
    i2 = call("POST", f"/einvoices/{e2}/issue", {"issue_date": "2026-03-05"})
    check(i1["invoice_no"] == 1 and i1["serial"] == "K26TBB" and i2["invoice_no"] == 1 and i2["serial"] == "C26TAA", "mỗi ký hiệu cấp số từ 1")
    check(sql(f"select string_agg(invoice_series || '/' || invoice_no, ',' order by id) from vouchers where id in ({h1}, {h2})") == "1K26TBB/00000001,1C26TAA/00000001",
          "chứng từ ghi đúng ký hiệu")
    s = series()
    check(s["1K26TBB"]["issued"] == 1 and s["1K26TBB"]["last_no"] == 1 and s["2C26TCC"]["issued"] == 0, "danh mục: số đã cấp, số cuối")
    # 3) Ký hiệu đã dùng: không đổi, không xoá; ngừng dùng thì không chọn được; xoá ký hiệu chưa dùng.
    ser("1", "K26TBD", sid=kb, expect=409)
    ser("1", "K26TBB", "Doi ten", sid=kb)
    call("DELETE", f"/einvoice/series/{kb}", expect=409)
    call("DELETE", f"/einvoice/series/{aa}", expect=409)                         # mặc định
    ser("1", "K26TBB", active=False, sid=kb)
    check(len(call("GET", "/einvoice/series?active=true")) == 2, "lọc ký hiệu đang dùng")
    h3 = hd("2026-03-09", kh, 1, 200_000)
    call("POST", "/einvoices/prepare", {"voucher_id": h3, "series_id": kb}, expect=400)
    c27 = ser("1", "C27TAA")["id"]
    call("POST", "/einvoices/prepare", {"voucher_id": h3, "series_id": c27}, expect=400)   # ký hiệu năm 2027, lập năm 2026
    call("DELETE", f"/einvoice/series/{c27}")
    call("DELETE", f"/einvoice/series/{tc}")
    check(sorted(series()) == ["1C26TAA", "1K26TBB"], "xoá ký hiệu chưa dùng")
    # 4) Tờ khai 01/ĐKTĐ-HĐĐT: điền sẵn, lưu nháp thiếu thông tin, kiểm tra khi gửi, XML, chấp nhận / không chấp nhận, cảnh báo ký hiệu.
    rs = call("GET", "/einvoice/registrations/status")
    check(rs["accepted"] is None and any("Chưa có tờ khai" in w for w in rs["warnings"]), "chưa đăng ký: cảnh báo")
    df = call("GET", "/einvoice/registrations/defaults")
    check(df["kind"] == "new" and df["with_code"] and not df["without_code"] and df["invoice_types"] == ["vat"] and df["signer"] == "Nguyen Van A"
          and df["contact_name"] == "Nguyen Van A", f"điền sẵn từ đơn vị, ký hiệu ({df['kind']}, {df['invoice_types']}, {df['signer']})")
    df["reg_date"] = "2026-03-10"; df["note"] = None
    r1 = call("POST", "/einvoice/registrations", df)["id"]
    d1 = call("GET", f"/einvoice/registrations/{r1}")
    check(any("cơ quan thuế" in e for e in d1["errors"]) and any("chứng thư" in e for e in d1["errors"]) and any("Thư điện tử" in e for e in d1["errors"]),
          f"nháp thiếu: {len(d1['errors'])} lỗi")
    call("POST", f"/einvoice/registrations/{r1}/submit", {"date": "2026-03-11", "reference": None}, expect=400)
    call("PUT", "/tax-filings/settings", {"tax_office_code": "10113", "tax_office_name": "Chi cuc Thue quan Ba Dinh", "tax_agent_tax_code": None,
                                          "tax_agent_name": None, "tax_agent_contract": None, "tax_signer": None})
    full = dict(df, contact_email="ketoan@example.com", contact_phone="0241234567", place="Ha Noi",
                certificates=[{"issuer": "CA thu", "serial": "5404FFFE", "from": "2026-01-01", "to": "2027-12-31", "action": "add"}])
    call("PUT", f"/einvoice/registrations/{r1}", dict(full, certificates=[dict(full["certificates"][0], to="2026-02-01")]))
    check(any("hết hạn" in e for e in call("GET", f"/einvoice/registrations/{r1}")["errors"]), "chứng thư hết hạn")
    call("PUT", f"/einvoice/registrations/{r1}", full)
    check(call("GET", f"/einvoice/registrations/{r1}")["errors"] == [], "đủ thông tin")
    x = call("GET", f"/einvoice/registrations/{r1}/xml", raw=True).decode("utf-8")
    check("<MSo>01/ĐKTĐ-HĐĐT</MSo>" in x and "<HThuc>1</HThuc>" in x and "<CMa>1</CMa>" in x and "<KCMa>0</KCMa>" in x and "<HDGTGT>1</HDGTGT>" in x
          and "<Seri>5404FFFE</Seri>" in x and "<MCQTQLy>10113</MCQTQLy>" in x and "<MST>0101112224</MST>" in x, "XML tờ khai")
    call("POST", f"/einvoice/registrations/{r1}/submit", {"date": "2026-03-09", "reference": None}, expect=400)   # trước ngày lập
    call("POST", f"/einvoice/registrations/{r1}/submit", {"date": "2026-03-11", "reference": "GD-0001"})
    call("PUT", f"/einvoice/registrations/{r1}", full, expect=409)
    call("DELETE", f"/einvoice/registrations/{r1}", expect=409)
    call("POST", f"/einvoice/registrations/{r1}/accept", {"date": "2026-03-10", "reference": None}, expect=400)  # trước ngày gửi
    call("POST", f"/einvoice/registrations/{r1}/accept", {"date": "2026-03-12", "reference": "TB-01"})
    rs = call("GET", "/einvoice/registrations/status")
    check(rs["accepted"]["notice_no"] == "TB-01" and rs["warnings"] == [], "được chấp nhận, ký hiệu khớp")
    # Đăng ký mới lần nữa → 409; thay đổi thông tin; ký hiệu không mã chưa đăng ký → cảnh báo.
    r2 = call("POST", "/einvoice/registrations", full)["id"]
    call("POST", f"/einvoice/registrations/{r2}/submit", {"date": None, "reference": None}, expect=409)
    call("DELETE", f"/einvoice/registrations/{r2}")
    check(call("GET", "/einvoice/registrations/defaults")["kind"] == "change", "đã đăng ký → điền sẵn thay đổi thông tin")
    ser("1", "K26TBB", active=True, sid=kb)
    rs = call("GET", "/einvoice/registrations/status")
    check(any("K26TBB" in w and "không mã" in w for w in rs["warnings"]), f"ký hiệu không mã chưa đăng ký ({rs['warnings']})")
    r3 = call("POST", "/einvoice/registrations", dict(full, kind="change", without_code=True))["id"]
    check(any("Hoá đơn không mã" in e for e in call("GET", f"/einvoice/registrations/{r3}")["errors"]), "không mã: phải chọn cách gửi")
    call("PUT", f"/einvoice/registrations/{r3}", dict(full, kind="change", without_code=True, send_method="provider", data_mode="full"))
    call("POST", f"/einvoice/registrations/{r3}/submit", {"date": None, "reference": "GD-0002"})
    call("POST", f"/einvoice/registrations/{r3}/reject", {"date": None, "reason": "sai"}, expect=400)
    call("POST", f"/einvoice/registrations/{r3}/reject", {"date": None, "reason": "Sai so se-ri chung thu"})
    call("POST", f"/einvoice/registrations/{r3}/reopen")
    call("POST", f"/einvoice/registrations/{r3}/accept", {"date": None, "reference": "TB-02"})
    rs = call("GET", "/einvoice/registrations/status")
    check(rs["accepted"]["id"] == r3 and rs["warnings"] == [], "thay đổi được chấp nhận: hết cảnh báo không mã")
    call("POST", f"/einvoice/registrations/{r3}/reopen")
    call("POST", f"/einvoice/registrations/{r3}/reopen")
    call("POST", f"/einvoice/registrations/{r3}/reopen", expect=409)
    call("DELETE", f"/einvoice/registrations/{r3}")
    check(len(call("GET", "/einvoice/registrations")) == 1, "danh sách tờ khai")
    # 5) Thông báo hoá đơn đã lập sai 04/SS-HĐĐT (mẫu từ 01/6/2025: cột (8) Thông báo / Giải trình).
    cands = {c["id"]: c for c in call("GET", "/einvoice/error-notices/candidates?from=2026-01-01&to=2026-12-31")}
    check(sorted(cands) == sorted([e1, e2]), "hoá đơn đã cấp số để chọn")
    nb = lambda lines, kind=1, date="2026-03-15", tno=None, tdate=None: {"kind": kind, "notice_date": date, "place": "Ha Noi", "tax_notice_no": tno,
                                                                         "tax_notice_date": tdate, "note": None, "lines": lines}
    e3 = call("POST", "/einvoices/prepare", {"voucher_id": h3})["id"]
    call("POST", "/einvoice/error-notices", nb([{"einvoice_id": e3, "nature": "notify", "reason": "Lap nham"}]), expect=400)        # chưa cấp số
    call("POST", "/einvoice/error-notices", nb([{"einvoice_id": e1, "nature": "x", "reason": "Lap nham"}]), expect=400)
    for nat in ("cancel", "adjust", "replace"):                                                                                      # không còn trên mẫu mới
        call("POST", "/einvoice/error-notices", nb([{"einvoice_id": e1, "nature": nat, "reason": "Sai ten nguoi mua"}]), expect=400)
    call("POST", "/einvoice/error-notices", nb([{"einvoice_id": e1, "nature": "notify", "reason": "a"}] * 2), expect=400)
    n1 = call("POST", "/einvoice/error-notices", nb([{"einvoice_id": e1, "nature": "notify", "reason": "Sai ten nguoi mua"},
                                                    {"einvoice_id": e2, "nature": "explain", "reason": "abc"}], kind=2, date="2026-03-03"))["id"]
    g1 = call("GET", f"/einvoice/error-notices/{n1}")
    errs = g1["errors"]
    check(any("lý do" in e for e in errs) and any("số thông báo của cơ quan thuế" in e for e in errs) and any("sau ngày thông báo" in e for e in errs)
          and any("giải trình" in e for e in errs), f"nháp thiếu: {errs}")
    check(g1["legacy"] is False and g1["form_name"] == "Thông báo hóa đơn điện tử đã lập sai" and "70/2025" in g1["legal_basis"], "mẫu theo NĐ 70/2025")
    call("POST", f"/einvoice/error-notices/{n1}/submit", {"date": None, "reference": None}, expect=400)
    call("PUT", f"/einvoice/error-notices/{n1}", nb([{"einvoice_id": e1, "nature": "explain", "reason": "Hoa don lap dung hop dong"},
                                                    {"einvoice_id": e2, "nature": "explain", "reason": "Sai dia chi, da giai trinh"}], kind=2,
                                                   tno="123/TB-CCT", tdate="2026-03-14"))
    check(call("GET", f"/einvoice/error-notices/{n1}")["errors"] == [], "đủ thông tin")
    x = call("GET", f"/einvoice/error-notices/{n1}/xml", raw=True).decode("utf-8")                                                  # XML 2.1.1 (QĐ 1233/QĐ-CT)
    check("<PBan>2.1.1</PBan>" in x and "<MSo>04/SS-HĐĐT</MSo>" in x and "<Loai>2</Loai>" in x and "<So>123/TB-CCT</So>" in x and "<MCQT>10113</MCQT>" in x
          and "<DDanh>Ha Noi</DDanh>" in x and x.count("<LADHDDT>1</LADHDDT>") == 2 and "TCTBao" not in x and "<KHHDon>K26TBB</KHHDon>" in x, "XML 04/SS 2.1.1")
    wb = openpyxl.load_workbook(io.BytesIO(call("GET", f"/einvoice/error-notices/{n1}/xlsx", raw=True)))
    cells = [str(c.value) for r in wb.active.iter_rows() for c in r if c.value is not None]
    hdr = cells.index("STT")
    check(cells[hdr:hdr + 9] == ["STT", "Mã CQT cấp", "Ký hiệu mẫu hóa đơn", "Ký hiệu hóa đơn", "Số hóa đơn điện tử", "Ngày lập hóa đơn",
                                  "Loại hóa đơn điện tử", "Thông báo/ Giải trình", "Lý do/Thông báo của CQT"]
          and "THÔNG BÁO HÓA ĐƠN ĐIỆN TỬ ĐÃ LẬP SAI" in cells and "K26TBB" in cells and cells.count("Giải trình") == 2
          and "Kính gửi: Chi cuc Thue quan Ba Dinh" in cells
          and cells.count("Hóa đơn điện tử theo Nghị định 123/2020/NĐ-CP, Nghị định 70/2025/NĐ-CP") == 2
          and "Sai dia chi, da giai trinh (Thông báo của CQT số 123/TB-CCT ngày 14/03/2026)" in cells, f"mẫu Excel 9 cột ({cells[hdr:hdr + 9]})")
    call("POST", f"/einvoice/error-notices/{n1}/submit", {"date": "2026-03-16", "reference": "GD-SS-1"})
    call("PUT", f"/einvoice/error-notices/{n1}", nb([]), expect=409)
    check(rows()[h1]["error_notice"] == "Đã gửi · giải trình", f"màn hoá đơn: cột thông báo sai sót ({rows()[h1]['error_notice']})")
    call("POST", f"/einvoice/error-notices/{n1}/accept", {"date": "2026-03-17", "reference": "TB-SS-1"})
    check(rows()[h2]["error_notice"] == "CQT đã tiếp nhận · giải trình", "tiếp nhận")
    check(call("GET", "/einvoice/error-notices/candidates?from=2026-01-01&to=2026-12-31")[0]["notices"] == str(n1), "hoá đơn đã có thông báo")
    n2 = call("POST", "/einvoice/error-notices", nb([{"einvoice_id": e2, "nature": "explain", "reason": "Sai dia chi nguoi mua"}]))["id"]
    check(any("chỉ thông báo" in e for e in call("GET", f"/einvoice/error-notices/{n2}")["errors"]), "người bán tự phát hiện: chỉ thông báo")
    call("PUT", f"/einvoice/error-notices/{n2}", nb([{"einvoice_id": e2, "nature": "notify", "reason": "Sai dia chi nguoi mua"}]))
    check(rows()[h2]["error_notice"] == "Nháp · thông báo", f"nhãn thông báo ({rows()[h2]['error_notice']})")
    call("POST", f"/einvoice/error-notices/{n2}/submit", {"date": None, "reference": None})
    call("POST", f"/einvoice/error-notices/{n2}/reject", {"date": None, "reason": "Khong dung mau"})
    call("POST", f"/einvoice/error-notices/{n2}/reopen")
    call("POST", f"/einvoice/error-notices/{n2}/reopen")
    call("DELETE", f"/einvoice/error-notices/{n2}")
    call("DELETE", f"/einvoice/error-notices/{n1}", expect=409)
    check(len(call("GET", "/einvoice/error-notices?from=2026-01-01&to=2026-12-31")) == 1, "danh sách thông báo")
    # 6) Hoá đơn cần xử lý + lịch sử truyền nhận.
    sql(f"update einvoices set created_at = now() - interval '4 days' where id = {e3}")
    h4, h5, h6 = hd("2026-03-20", kh, 1, 100_000), hd("2026-03-21", kh, 1, 150_000), hd("2026-03-22", kh, 1, 170_000)
    e4 = call("POST", "/einvoices/prepare", {"voucher_id": h4})["id"]
    sql(f"update einvoices set status = 'error', error = 'Ma so thue nguoi mua khong ton tai' where id = {e4}")
    e5 = call("POST", "/einvoices/prepare", {"voucher_id": h5})["id"]
    call("POST", f"/einvoices/{e5}/issue", {"issue_date": "2026-03-21"})
    call("POST", f"/einvoices/{e5}/cancel", {"reason": "Khach huy don hang"}, expect=409)                 # TT 91/2026: không huỷ hoá đơn đã phát hành
    # Dữ liệu cũ: hoá đơn lập trước 01/6/2025 đã huỷ (mẫu 04/SS cũ còn tính chất huỷ) — nhắc lập thông báo.
    sql(f"update einvoices set status = 'cancelled', cancel_reason = 'Khach huy don hang', issue_date = '2025-05-21' where id = {e5}")
    e6 = call("POST", "/einvoices/prepare", {"voucher_id": h6})["id"]
    call("POST", f"/einvoices/{e6}/issue", {"issue_date": "2026-03-22"})
    sql(f"update einvoices set status = 'sent', updated_at = now() - interval '2 days' where id = {e6}; update einvoices set tax_auth_code = null where id = {e2}")
    pr = call("GET", "/einvoices/problems")
    codes = {x["id"]: x["code"] for x in pr}
    check(codes == {e3: "stale_draft", e4: "error", e5: "cancel_notice", e6: "pending", e2: "no_code"} and pr[0]["id"] == e4
          and pr[0]["error"] == "Ma so thue nguoi mua khong ton tai", f"phân loại hoá đơn cần xử lý ({codes})")
    td = [i for i in call("GET", "/todo")["items"] if i["key"] == "einvoice"]
    check(len(td) == 1 and td[0]["count"] == 5 and td[0]["route"] == "sales/einvoice-problems" and td[0]["severity"] == "high", f"việc cần làm ({td})")
    rf = call("POST", "/einvoices/refresh-pending")
    check(rf["checked_count"] == 2 and rf["changed"] == 0, f"cập nhật hàng loạt ({rf})")
    ev = call("GET", f"/einvoices/events?from=2026-01-01&to=2026-12-31")
    acts = {x["action"] for x in ev}
    check({"prepare", "issue", "refresh"} <= acts and "cancel" not in acts and ev[0]["id"] > ev[-1]["id"], f"lịch sử truyền nhận ({sorted(acts)})")
    iss = call("GET", "/einvoices/events?from=2026-01-01&to=2026-12-31&action=issue")
    check(iss and all(x["action"] == "issue" for x in iss), "lọc thao tác phát hành")
    call("POST", "/einvoice/error-notices", nb([{"einvoice_id": e5, "nature": "cancel", "reason": "Khach huy don hang"}], date="2026-03-22"), expect=400)
    call("POST", "/einvoice/error-notices", nb([{"einvoice_id": e5, "nature": "cancel", "reason": "Khach huy don hang"}], date="2025-05-22"))
    check(e5 not in {x["id"] for x in call("GET", "/einvoices/problems")}, "đã lập thông báo: hết nhắc")
    # 7) Email gửi hoá đơn: mẫu thư, CC, tự gửi khi phát hành.
    call("PUT", "/mail-templates/invoice-request", {"templates": [{"min_days": 0, "subject": "De nghi {{ten_ncc}}", "body": "{{bang_hang}}"}]})  # trước lỗi ràng buộc
    mt = call("GET", "/mail-templates/einvoice")
    check(mt["is_default"] and any(f["key"] == "so_hoa_don" for f in mt["fields"]), "mẫu thư hoá đơn: mặc định, trường")
    call("PUT", "/mail-templates/einvoice", {"templates": [{"min_days": 30, "subject": "x", "body": "y"}]}, expect=400)
    call("PUT", "/mail-templates/einvoice", {"templates": [{"min_days": 0, "subject": "{{khong_co}}", "body": "y"}]}, expect=400)
    call("PUT", "/mail-templates/einvoice", {"templates": [{"min_days": 0, "subject": "HĐ {{so_hoa_don}} - {{ten_khach_hang}}",
                                                           "body": "Ma tra cuu {{ma_tra_cuu}}, {{loai_hoa_don}}\n\n{{chu_ky}}"}]})
    pv = call("POST", "/mail-templates/einvoice/preview", {"partner_id": kh, "subject": "HĐ {{so_hoa_don}} - {{ten_khach_hang}}", "body": "{{chu_ky}}"})
    check(pv["subject"].startswith("HĐ 0000000") and pv["subject"].endswith("- Khach mot") and "Don vi thu quan ly hoa don" in pv["html"], f"xem thử ({pv['subject']})")
    stg = call("GET", "/einvoice/settings")
    base = {k: stg[k] for k in ("provider", "environment", "template_code", "serial", "api_url", "username", "secret_env", "payment_method")}
    call("PUT", "/einvoice/settings", dict(base, email_cc="sai-dia-chi", auto_email=True), expect=400)
    call("PUT", "/einvoice/settings", dict(base, email_cc="a@test.local, b@test.local", auto_email=True))
    stg = call("GET", "/einvoice/settings")
    check(stg["email_cc"] == "a@test.local; b@test.local" and stg["auto_email"] is True, "thiết lập CC, tự gửi")
    h7 = hd("2026-03-25", kh, 1, 120_000)
    e7 = call("POST", "/einvoices/prepare", {"voucher_id": h7})["id"]
    i7 = call("POST", f"/einvoices/{e7}/issue", {"issue_date": "2026-03-25"})
    check(i7["invoice_no"] and i7["emailed"] is None and i7["email_error"], f"chưa cấu hình SMTP: phát hành được, báo lỗi email ({i7['email_error']})")
    check(sql(f"select status from einvoice_events where einvoice_id = {e7} and action = 'email'") == "error", "lịch sử: lỗi gửi email")
    if os.environ.get("SMTP_SINK"):
        box = "C:/temp/smtp177"
        before = len(os.listdir(box))
        call("PUT", "/mail/settings", {"enabled": True, "host": "127.0.0.1", "port": 2525, "use_tls": False, "username": None, "password_env": None,
                                       "from_address": "erp@test.local", "from_name": "Thu ERP", "remind_overdue": False})
        check(call("POST", f"/einvoices/{e7}/email", {"to": None})["to"] == "kh01@example.com", "gửi email hoá đơn")
        h8 = hd("2026-03-26", kh, 1, 130_000)
        e8 = call("POST", "/einvoices/prepare", {"voucher_id": h8})["id"]
        i8 = call("POST", f"/einvoices/{e8}/issue", {"issue_date": "2026-03-26"})
        check(i8["emailed"] == "kh01@example.com" and i8["email_error"] is None, "tự gửi email khi phát hành")
        files = sorted(os.listdir(box))[before:]
        mails = [open(os.path.join(box, f), "rb").read().decode("latin-1") for f in files]
        check(len(mails) == 2 and all("kh01@example.com" in m and "a@test.local" in m and "b@test.local" in m for m in mails)
              and all("HDDT_C26TAA_" in m for m in mails), f"thư có CC, đính kèm ({len(mails)} thư)")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from mail_settings where company_id = {cid}; delete from mail_log where company_id = {cid}; "
                  f"delete from einvoice_error_notices where company_id = {cid}; delete from einvoices where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
