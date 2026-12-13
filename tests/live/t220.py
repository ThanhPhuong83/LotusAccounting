# Thử live: tờ khai 01/ĐKTĐ-HĐĐT mẫu Phụ lục III Thông tư 91/2026/TT-BTC, XML 2.1.1 (QĐ 1233/QĐ-CT) — 175.
# Người đại diện theo pháp luật, hình thức / phương thức / loại hoá đơn mới, chứng thư số đến giây, tổ chức cung cấp dịch vụ / đơn vị truyền nhận;
# tờ khai trước 01/7/2026 giữ mẫu cũ (2.1.0).
# Chạy: python -I tests/live/t220.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state220.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
if step == "run":
    cid = call("POST", "/companies", {"code": "T220", "name": "Don vi thu to khai 01/DKTD", "tax_code": "0101112220", "address": "1 Duong Thu, Ha Noi",
                                      "phone": "0241234567", "email": "ketoan@example.com", "director": "Nguyen Van A", "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("PUT", "/tax-filings/settings", {"tax_office_code": "10113", "tax_office_name": "Thue co so 1 Ha Noi", "tax_agent_tax_code": None,
                                          "tax_agent_name": None, "tax_agent_contract": None, "tax_signer": None})
    df = call("GET", "/einvoice/registrations/defaults")
    check(df["rep_nationality_code"] == "VN" and df["rep_nationality"] == "Việt Nam" and df["data_modes"] == [] and df["providers"] == [],
          "điền sẵn: quốc tịch VN, chưa có phương thức / tổ chức cung cấp")
    df.update(reg_date="2026-12-10", note=None, place="Ha Noi")
    r1 = call("POST", "/einvoice/registrations", df)["id"]
    d1 = call("GET", f"/einvoice/registrations/{r1}")
    check(not d1["legacy"] and d1["format_version"] == "2.1.1", "tờ khai từ 01/7/2026: mẫu TT 91, XML 2.1.1")
    er = " | ".join(d1["errors"])
    check("điện thoại của người đại diện" in er and "định danh cá nhân" in er and "ngày sinh" in er and "chứng thư" in er, f"thiếu thông tin người đại diện: {er}")
    call("POST", f"/einvoice/registrations/{r1}/submit", {"date": "2026-12-11", "reference": None}, expect=400)
    full = dict(df, rep_phone="0912345678", rep_id_no="001090012345", rep_birth_date="1980-05-20", contact_name=None, contact_phone=None,
                without_code=True, cash_register_no_code=True, send_method="provider", data_modes=["full", "transactions"],
                invoice_types=["vat", "commercial"],
                certificates=[{"issuer": "CA thu", "serial": "5404FFFE", "from": "2026-01-01T08:30:15", "to": "2027-12-31T23:59:59", "action": "add"}],
                providers=[{"name": "Cong ty Dich vu HDDT", "tax_code": "0102030405", "from": "2026-07-01", "to": None, "note": "HD 01/2026"}],
                transmitters=[])
    call("PUT", f"/einvoice/registrations/{r1}", dict(full, rep_nationality_code="VNM"), expect=400)
    call("PUT", f"/einvoice/registrations/{r1}", dict(full, data_modes=["bogus"]), expect=400)
    call("PUT", f"/einvoice/registrations/{r1}", dict(full, providers=[{"name": "", "tax_code": "12", "from": "2026-07-01", "to": "2026-06-01", "note": None}]))
    er = " | ".join(call("GET", f"/einvoice/registrations/{r1}")["errors"])
    check("Tổ chức cung cấp dịch vụ dòng 1" in er and "đến ngày trước từ ngày" in er, "kiểm tra tổ chức cung cấp dịch vụ")
    call("PUT", f"/einvoice/registrations/{r1}", full)
    d1 = call("GET", f"/einvoice/registrations/{r1}")
    check(d1["errors"] == [], f"đủ thông tin ({d1['errors']})")
    check(d1["certificates"][0]["from"].startswith("2026-01-01T08:30:15"), f"giữ giờ chứng thư ({d1['certificates'][0]['from']})")
    x = call("GET", f"/einvoice/registrations/{r1}/xml", raw=True).decode("utf-8")
    for frag in ("<PBan>2.1.1</PBan>", "<MSo>01/ĐKTĐ-HĐĐT</MSo>", "<CQTQLy>Thue co so 1 Ha Noi</CQTQLy>", "<MCQTQLy>10113</MCQTQLy>",
                 "<TNDDPLuat>Nguyen Van A</TNDDPLuat>", "<DTDDPLuat>0912345678</DTDDPLuat>", "<CCCDan>001090012345</CCCDan>",
                 "<MQTNDDPLuat>VN</MQTNDDPLuat>", "<QTDDPLuat>Việt Nam</QTDDPLuat>", "<NSDDPLuat>1980-05-20</NSDDPLuat>",
                 "<KCMTMTTien>1</KCMTMTTien>", "<KCMa>1</KCMa>", "<CDLQTCTN>1</CDLQTCTN>", "<TCNNgoai>0</TCNNgoai>", "<CDDu>1</CDDu>",
                 "<CDLTHDThu>0</CDLTHDThu>", "<CTTCTGDich>1</CTTCTGDich>", "<HDTMai>1</HDTMai>", "<HDGTGTTHBLai>0</HDGTGTTHBLai>",
                 "<TNgay>2026-01-01T08:30:15</TNgay>", "<DNgay>2027-12-31T23:59:59</DNgay>", "<TTCGP>Cong ty Dich vu HDDT</TTCGP>",
                 "<MSTTCGP>0102030405</MSTTCGP>", "<TNgay>2026-07-01</TNgay>", "<GChu>HD 01/2026</GChu>"):
        check(frag in x, "XML " + frag)
    check("<NLHe>" not in x and "<SHChieu>" not in x and "<TTTCTN>" not in x, "bỏ thẻ không bắt buộc khi trống")
    tags = ["<TNDDPLuat>", "<CCCDan>", "<MQTNDDPLuat>", "<NSDDPLuat>", "<DCLHe>", "<DCTDTu>", "<DDanh>", "<NLap>"]
    check(all(x.index(a) < x.index(b) for a, b in zip(tags, tags[1:])), "thứ tự thẻ TTChung")
    # Người đại diện nước ngoài: hộ chiếu.
    call("PUT", f"/einvoice/registrations/{r1}", dict(full, rep_nationality_code="JP", rep_nationality="Nhat Ban", rep_id_no=None))
    check(any("hộ chiếu" in e for e in call("GET", f"/einvoice/registrations/{r1}")["errors"]), "nước ngoài: thiếu hộ chiếu")
    call("PUT", f"/einvoice/registrations/{r1}", dict(full, rep_nationality_code="JP", rep_nationality="Nhat Ban", rep_id_no=None, rep_passport="TR1234567"))
    x2 = call("GET", f"/einvoice/registrations/{r1}/xml", raw=True).decode("utf-8")
    check("<SHChieu>TR1234567</SHChieu>" in x2 and "<CCCDan>" not in x2 and "<MQTNDDPLuat>JP</MQTNDDPLuat>" in x2, "XML hộ chiếu")
    call("PUT", f"/einvoice/registrations/{r1}", full)
    call("POST", f"/einvoice/registrations/{r1}/submit", {"date": "2026-12-11", "reference": "GD-220"})
    call("POST", f"/einvoice/registrations/{r1}/accept", {"date": "2026-12-12", "reference": "TB-220"})
    # Thay đổi thông tin: điền sẵn theo tờ khai đã chấp nhận.
    df2 = call("GET", "/einvoice/registrations/defaults")
    check(df2["kind"] == "change" and df2["rep_id_no"] == "001090012345" and df2["rep_phone"] == "0912345678" and df2["cash_register_no_code"]
          and df2["data_modes"] == ["full", "transactions"] and df2["providers"][0]["tax_code"] == "0102030405"
          and df2["certificates"][0]["from"].startswith("2026-01-01T08:30:15"), "thay đổi: điền sẵn từ tờ khai đã chấp nhận")
    rs = call("GET", "/einvoice/registrations/status")
    check(rs["accepted"]["notice_no"] == "TB-220", "được chấp nhận")
    # Tờ khai lập trước 01/7/2026: mẫu cũ — không nhận mục chỉ có trên mẫu TT 91.
    old = dict(full, kind="change", reg_date="2026-06-30", cash_register_no_code=False, data_modes=["full"], invoice_types=["vat"], providers=[])
    call("POST", "/einvoice/registrations", dict(old, invoice_types=["commercial"]), expect=400)
    call("POST", "/einvoice/registrations", dict(old, data_modes=["full", "summary"]), expect=400)
    call("POST", "/einvoice/registrations", dict(old, cash_register_no_code=True), expect=400)
    r2 = call("POST", "/einvoice/registrations", dict(old, contact_name="Nguyen Van A", contact_phone="0241234567"))["id"]
    d2 = call("GET", f"/einvoice/registrations/{r2}")
    check(d2["legacy"] and d2["format_version"] == "2.1.0" and d2["errors"] == [], f"mẫu cũ ({d2['errors']})")
    x3 = call("GET", f"/einvoice/registrations/{r2}/xml", raw=True).decode("utf-8")
    check("<PBan>2.1.0</PBan>" in x3 and "TNDDPLuat" not in x3 and "<TNgay>2026-01-01</TNgay>" in x3 and "HDTMai" not in x3, "XML mẫu cũ 2.1.0")
    call("DELETE", f"/einvoice/registrations/{r2}")
    if len(sys.argv) > 2 and sys.argv[2] == "keep":
        r3 = call("POST", "/einvoice/registrations", dict(df2, reg_date="2026-12-13", note=None))["id"]
        print("cid", cid, "draft", r3)
        sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoice_registrations where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
