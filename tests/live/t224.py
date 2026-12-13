# Thử live: mục 6 "Đăng ký ủy nhiệm lập hóa đơn" mẫu 01/ĐKTĐ-HĐĐT (khoản 3 Điều 9 TT 91/2026; XML QĐ 1233/QĐ-CT Phần II mục I.2) — 180.
# Tờ khai ủy nhiệm / nhận ủy nhiệm là tờ khai thay đổi thông tin riêng: LDKUNhiem 1 / 2, DSCTSSDung + DSDKUNhiem; không làm đổi "đăng ký hiện hành".
# Chạy: python -I tests/live/t224.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state224.json")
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
    cid = call("POST", "/companies", {"code": "T224", "name": "Don vi thu uy nhiem lap hoa don", "tax_code": "0101112224", "address": "1 Duong Thu, Ha Noi",
                                      "phone": "0241234567", "email": "ketoan@example.com", "director": "Nguyen Van A", "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("PUT", "/tax-filings/settings", {"tax_office_code": "10113", "tax_office_name": "Thue co so 1 Ha Noi", "tax_agent_tax_code": None,
                                          "tax_agent_name": None, "tax_agent_contract": None, "tax_signer": None})
    df = call("GET", "/einvoice/registrations/defaults")
    check(df["delegation_role"] is None and df["delegations"] == [], "điền sẵn: không phải tờ khai ủy nhiệm")
    cert = {"issuer": "CA thu", "serial": "5404FFFE", "from": "2026-01-01T08:30:15", "to": "2027-12-31T23:59:59", "action": "add"}
    base = dict(df, reg_date="2026-12-10", note=None, place="Ha Noi", rep_phone="0912345678", rep_id_no="001090012345", rep_birth_date="1980-05-20",
                certificates=[cert])
    # Đăng ký sử dụng (tờ khai thường) được chấp nhận trước.
    r0 = call("POST", "/einvoice/registrations", dict(base, kind="new", with_code=True, invoice_types=["vat"]))["id"]
    check(call("GET", f"/einvoice/registrations/{r0}")["errors"] == [], "tờ khai đăng ký đủ thông tin")
    row = {"invoice_type_name": "Hoa don gia tri gia tang", "template_code": "1", "serial": "c26tab", "party_tax_code": "0109998887",
           "party_name": "Cong ty Nhan Uy Nhiem", "purpose": "Lap hoa don ban hang qua san", "from": "2026-12-15", "to": "2027-12-14",
           "payment_method": "Ben nhan uy nhiem thu tien"}
    deleg = dict(base, kind="change", delegation_role="delegator", with_code=True, invoice_types=["vat"], delegations=[row],
                 certificates=[cert, dict(cert, serial="5404AAAA")])
    # Ủy nhiệm phải là thay đổi thông tin, theo mẫu TT 91, vai trò hợp lệ.
    call("POST", "/einvoice/registrations", dict(deleg, kind="new"), expect=400)
    call("POST", "/einvoice/registrations", dict(deleg, reg_date="2026-06-30"), expect=400)
    call("POST", "/einvoice/registrations", dict(deleg, delegation_role="boss"), expect=400)
    r1 = call("POST", "/einvoice/registrations", dict(deleg, delegations=[dict(row, serial="C26T", party_tax_code="0101112224", to=None, payment_method="")]))["id"]
    er = " | ".join(call("GET", f"/einvoice/registrations/{r1}")["errors"])
    check("6 ký tự" in er and "không được là chính đơn vị" in er and "thời hạn" in er and "phương thức thanh toán" in er, f"kiểm tra mục 6: {er}")
    call("POST", f"/einvoice/registrations/{r1}/submit", {"date": "2026-12-11", "reference": None}, expect=400)
    call("PUT", f"/einvoice/registrations/{r1}", deleg)
    d1 = call("GET", f"/einvoice/registrations/{r1}")
    check(d1["errors"] == [] and d1["delegation_role"] == "delegator" and d1["delegations"][0]["serial"] == "C26TAB", f"đủ thông tin, ký hiệu in hoa ({d1['errors']})")
    check(not d1["with_code"] and d1["invoice_types"] == [], "tờ khai ủy nhiệm không giữ mục 1–4")
    x = call("GET", f"/einvoice/registrations/{r1}/xml", raw=True).decode("utf-8")
    for frag in ("<PBan>2.1.1</PBan>", "<MSo>01/ĐKTĐ-HĐĐT</MSo>", "<LDKUNhiem>1</LDKUNhiem>", "<MST>0101112224</MST>", "<DSCTSSDung>",
                 "<Seri>5404AAAA</Seri>", "<DSDKUNhiem>", "<TLHDon>Hoa don gia tri gia tang</TLHDon>", "<KHMSHDon>1</KHMSHDon>", "<KHHDon>C26TAB</KHHDon>",
                 "<MST>0109998887</MST>", "<TTChuc>Cong ty Nhan Uy Nhiem</TTChuc>", "<MDich>Lap hoa don ban hang qua san</MDich>",
                 "<TNgay>2026-12-15</TNgay>", "<DNgay>2027-12-14</DNgay>", "<PThuc>Ben nhan uy nhiem thu tien</PThuc>"):
        check(frag in x, "XML " + frag)
    check("<HThuc>1</HThuc>" in x and "<HTHDon>" not in x and "<LHDSDung>" not in x, "XML mục I.2: không có hình thức / loại hoá đơn")
    tags = ["<LDKUNhiem>", "<TNNT>", "<NLap>", "<DSCTSSDung>", "<DSDKUNhiem>"]
    check(all(x.index(a) < x.index(b) for a, b in zip(tags, tags[1:])), "thứ tự thẻ")
    # Chưa có đăng ký được chấp nhận → không gửi được tờ khai thay đổi (ủy nhiệm).
    call("POST", f"/einvoice/registrations/{r1}/submit", {"date": "2026-12-11", "reference": None}, expect=409)
    call("POST", f"/einvoice/registrations/{r0}/submit", {"date": "2026-12-10", "reference": "GD-224-0"})
    call("POST", f"/einvoice/registrations/{r0}/accept", {"date": "2026-12-11", "reference": "TB-224-0"})
    call("POST", f"/einvoice/registrations/{r1}/submit", {"date": "2026-12-11", "reference": "GD-224-1"})
    call("POST", f"/einvoice/registrations/{r1}/accept", {"date": "2026-12-12", "reference": "TB-224-1"})
    # Tờ khai ủy nhiệm được chấp nhận không thay đăng ký hiện hành (trạng thái, điền sẵn).
    rs = call("GET", "/einvoice/registrations/status")
    check(rs["accepted"]["notice_no"] == "TB-224-0" and rs["warnings"] == [], f"đăng ký hiện hành vẫn là tờ khai đăng ký ({rs})")
    df2 = call("GET", "/einvoice/registrations/defaults")
    check(df2["with_code"] and df2["invoice_types"] == ["vat"] and df2["delegation_role"] is None, "điền sẵn theo tờ khai đăng ký, không theo tờ khai ủy nhiệm")
    # Nhận ủy nhiệm: cột 5 là bên ủy nhiệm (số định danh cá nhân của cá nhân kinh doanh được).
    r2 = call("POST", "/einvoice/registrations", dict(deleg, delegation_role="receiver", delegations=[
        dict(row, party_tax_code="001090012399", party_name="Ho kinh doanh B", serial="K26MAA", template_code="2", invoice_type_name="Hoa don ban hang")]))["id"]
    d2 = call("GET", f"/einvoice/registrations/{r2}")
    check(d2["errors"] == [], f"nhận ủy nhiệm đủ thông tin ({d2['errors']})")
    x2 = call("GET", f"/einvoice/registrations/{r2}/xml", raw=True).decode("utf-8")
    check("<LDKUNhiem>2</LDKUNhiem>" in x2 and "<MST>001090012399</MST>" in x2 and "<KHHDon>K26MAA</KHHDon>" in x2, "XML nhận ủy nhiệm")
    call("POST", f"/einvoice/registrations/{r2}/submit", {"date": "2026-12-12", "reference": "GD-224-2"})
    call("POST", f"/einvoice/registrations/{r2}/reject", {"reason": "MST ben uy nhiem khong hop le"})
    # Sổ thông báo của CQT: kết quả tờ khai ủy nhiệm ghi rõ nội dung.
    nb = call("GET", "/einvoice/tax-notices?year=2026")
    items = nb if isinstance(nb, list) else nb.get("items", [])
    texts = " | ".join(str(i.get("content", "")) for i in items)
    check("01/ĐKTĐ-HĐĐT ủy nhiệm lập hoá đơn" in texts and "01/ĐKTĐ-HĐĐT nhận ủy nhiệm lập hoá đơn" in texts, "sổ thông báo: dòng kết quả tờ khai ủy nhiệm / nhận ủy nhiệm")
    if len(sys.argv) > 2 and sys.argv[2] == "keep":
        print("cid", cid)
        sys.exit(0)
    print("TẤT CẢ OK")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoice_registrations where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
