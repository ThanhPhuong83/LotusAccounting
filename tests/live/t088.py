import io, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-ATTACH: tệp đính kèm chứng từ — tải lên (PDF, ảnh, XML), chặn trùng / đổi đuôi / HTML / SVG / quá 10 MB,
# tải về đúng nội dung + loại + tên tiếng Việt, số tệp ở danh sách chứng từ (cả mua bán), kỳ khoá không thêm / xoá,
# quyền xoá (người tải lên / người ghi sổ), đơn vị khác không xem được, xoá chứng từ thì xoá tệp, nhật ký.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state088.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def raw(method, path, data=None, headers=None, h=None):
    hh = dict(h or H)
    hh.update(headers or {})
    req = urllib.request.Request(B + path, method=method, headers=hh, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read(), dict(r.headers)
    except urllib.error.HTTPError as e:
        return e.code, e.read(), dict(e.headers)


def call(method, path, body=None, expect=200, files=None, h=None):
    data, headers = None, {}
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        disp = f"form-data; name=\"file\"; filename=\"{name}\"".encode("utf-8")
        data = (f"--{boundary}\r\n".encode() + b"Content-Disposition: " + disp + b"\r\n" +
                f"Content-Type: {ctype}\r\n\r\n".encode() + content + f"\r\n--{boundary}--\r\n".encode())
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    code, out, _ = raw(method, path, data, headers, h)
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if txt and txt[0] in "[{":
        return json.loads(txt)
    return out if code < 400 else None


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


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]

PDF = b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n" + os.urandom(64)
PNG = bytes([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) + os.urandom(200)
XML = "\ufeff<?xml version=\"1.0\" encoding=\"UTF-8\"?><HDon><TTChung><KHHDon>C26TAA</KHHDon></TTChung></HDon>".encode("utf-8")


def att(vid, name, content, ctype="application/octet-stream", expect=200, h=None):
    return call("POST", f"/vouchers/{vid}/attachments", files=(name, content, ctype), expect=expect, h=h)


if step == "run":
    cid = call("POST", "/companies", {"code": "T088", "name": "Don vi thu tep dinh kem", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "Nha cung cap", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["HANG", "Hang", "Cái", "Hàng hoá", 10]]))
    ncc = int(sql(f"select id from partners where company_id = {cid}"))
    it = int(sql(f"select id from items where company_id = {cid}"))
    pc = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": "2026-03-10", "posting_date": "2026-03-10", "partner_id": None,
                                    "partner_name": "Cua hang", "partner_address": None, "contact_person": None, "description": "Chi mua van phong pham",
                                    "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": "1111", "attachments_count": 1, "post": True,
                                    "lines": [{"debit_account": "6423", "credit_account": None, "amount": 500000, "description": "x", "partner_id": None, "job_id": None}]})["id"]
    st["pc"] = pc; save()

    # 1) Tải lên PDF tên tiếng Việt, ảnh, XML hoá đơn.
    a1 = att(pc, "Hoá đơn mua VPP.pdf", PDF, "application/pdf")
    check(a1["preview"] == "pdf" and a1["file_name"] == "Hoá đơn mua VPP.pdf" and a1["can_delete"] and a1["size_bytes"] == len(PDF), f"PDF: {a1}")
    a2 = att(pc, "anh-chup.PNG", PNG, "image/png")
    a3 = att(pc, "C:\\fakepath\\hd.xml", XML, "text/xml")
    check(a2["preview"] == "image" and a3["preview"] == "text" and a3["file_name"] == "hd.xml", "ảnh xem được, XML xem dạng chữ, bỏ đường dẫn trong tên")
    lst = call("GET", f"/vouchers/{pc}/attachments")
    check(len(lst["files"]) == 3 and not lst["locked"] and lst["can_add"] and lst["max_bytes"] == 10 * 1024 * 1024, "liệt kê 3 tệp")

    # 2) Chặn: trùng nội dung (tên khác), HTML đổi đuôi .pdf, SVG, đuôi lạ, quá 10 MB.
    e = att(pc, "ban-sao.pdf", PDF, expect=400)
    check("đã đính kèm" in e["message"] and "Hoá đơn mua VPP.pdf" in e["message"], f"trùng nội dung ({e['message']})")
    e = att(pc, "hoa-don.pdf", b"<html><script>alert(1)</script></html>", "application/pdf", expect=400)
    check("không đúng định dạng .pdf" in e["message"], f"HTML đổi đuôi ({e['message']})")
    e = att(pc, "logo.svg", b"<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>", "image/svg+xml", expect=400)
    check("chỉ đính kèm PDF" in e["message"], "không nhận SVG")
    att(pc, "trang.html", b"<html></html>", "text/html", expect=400)
    big = b"%PDF-1.4\n" + b"0" * (10 * 1024 * 1024)
    e = att(pc, "lon.pdf", big, "application/pdf", expect=400)
    check("lớn hơn 10 MB" in e["message"], f"quá 10 MB ({e['message']})")

    # 3) Tải về: đúng byte, loại theo danh sách cho phép, không cho đoán loại, tên tiếng Việt.
    code, body, hd = raw("GET", f"/attachments/{a1['id']}/content")
    hl = {k.lower(): v for k, v in hd.items()}
    check(code == 200 and body == PDF and hl["content-type"] == "application/pdf" and hl.get("x-content-type-options") == "nosniff",
          f"nội dung PDF ({code}, {hl.get('content-type')})")
    check("filename*=UTF-8''Ho%C3%A1%20%C4%91%C6%A1n" in hl.get("content-disposition", ""), f"tên tệp UTF-8 ({hl.get('content-disposition')})")
    code, body, hd = raw("GET", f"/attachments/{a3['id']}/content")
    check(body == XML and {k.lower(): v for k, v in hd.items()}["content-type"].startswith("application/xml"), "XML: loại application/xml (không phải text/html)")

    # 4) Số tệp ở danh sách chứng từ; chứng từ mua bán cũng đính kèm được.
    rows = call("GET", "/vouchers?type=PC&from=2026-03-01&to=2026-03-31")
    check([r["file_count"] for r in rows if r["id"] == pc] == [3], "danh sách phiếu chi: 3 tệp")
    mh = call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_date": "2026-03-12", "posting_date": "2026-03-12", "partner_id": ncc, "header_account": "331",
                                          "currency": "VND", "exchange_rate": 1, "post": True, "description": "x", "invoice_series": "C26TAA", "invoice_no": "88",
                                          "invoice_date": "2026-03-12", "lines": [{"item_id": it, "warehouse_id": None, "quantity": 2, "unit_price": 100000, "vat_rate": 10}]})["id"]
    att(mh, "hd-88.xml", XML, "text/xml")
    att(mh, "hd-88.pdf", PDF, "application/pdf")     # cùng nội dung nhưng chứng từ khác: được
    rows = call("GET", "/trade-vouchers?type=MH&from=2026-03-01&to=2026-03-31")
    check([r["file_count"] for r in rows if r["id"] == mh] == [2], "danh sách hoá đơn mua: 2 tệp")

    # 5) Đơn vị khác không xem / xoá được.
    other = dict(H); other["X-Company-Id"] = "1"
    call("GET", f"/attachments/{a1['id']}/content", expect=404, h=other)
    call("DELETE", f"/attachments/{a1['id']}", expect=404, h=other)
    call("GET", f"/vouchers/{pc}/attachments", expect=404, h=other)

    # 6) Quyền xoá: nhân viên (xem + sửa chứng từ, không ghi sổ) xoá được tệp mình tải, không xoá được tệp người khác; người ghi sổ xoá được tệp nhân viên.
    rid = call("POST", "/roles", {"code": "T088CLERK", "name": "Nhan vien thu tep", "permissions": ["voucher.view", "voucher.edit"]})["id"]
    st["role"] = rid; save()
    uid = call("POST", "/users", {"must_change_password": False, "username": "t088clerk", "full_name": "Nhan vien T088", "email": None, "password": "Clerk@12345", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["user"] = uid; save()
    clerk = {"X-Company-Id": str(cid), "Authorization": login("t088clerk", "Clerk@12345")}
    lst = call("GET", f"/vouchers/{pc}/attachments", h=clerk)
    check(lst["can_add"] and not any(f["can_delete"] for f in lst["files"]), "nhân viên: thêm được, không xoá được tệp của người khác")
    c1 = att(pc, "bien-nhan.jpg", bytes([0xFF, 0xD8, 0xFF, 0xE0]) + os.urandom(100), "image/jpeg", h=clerk)
    check(c1["can_delete"], "tệp của mình: xoá được")
    e = call("DELETE", f"/attachments/{a2['id']}", expect=403, h=clerk)
    check("người tải tệp lên" in e["message"], f"xoá tệp người khác: 403 ({e['message']})")
    call("DELETE", f"/attachments/{c1['id']}", h=clerk)
    c2 = att(pc, "bien-nhan-2.jpg", bytes([0xFF, 0xD8, 0xFF, 0xE1]) + os.urandom(100), "image/jpeg", h=clerk)
    call("DELETE", f"/attachments/{c2['id']}")          # người ghi sổ (quản trị) xoá tệp của nhân viên

    # 7) Khoá sổ tháng 3: chỉ xem, không thêm / xoá.
    call("PUT", "/periods/2026/3", {"locked": True})
    lst = call("GET", f"/vouchers/{pc}/attachments")
    check(lst["locked"] and not lst["can_add"] and not any(f["can_delete"] for f in lst["files"]), "kỳ khoá: chỉ xem")
    e = att(pc, "them.pdf", PDF + b"x", "application/pdf", expect=400)
    check("đã khoá sổ" in e["message"], f"kỳ khoá: không thêm ({e['message']})")
    call("DELETE", f"/attachments/{a2['id']}", expect=400)
    call("GET", f"/attachments/{a2['id']}/content")      # vẫn xem / tải được
    call("PUT", "/periods/2026/3", {"locked": False})

    # 8) Xoá tệp, nhật ký; xoá chứng từ → xoá luôn tệp (cả nội dung).
    call("DELETE", f"/attachments/{a2['id']}")
    check(len(call("GET", f"/vouchers/{pc}/attachments")["files"]) == 2, "còn 2 tệp sau khi xoá ảnh")
    log = sql(f"select string_agg(action, ',' order by id) from audit_log where company_id = {cid} and action in ('attach', 'detach')")
    check(log.count("attach") >= 7 and log.count("detach") == 3, f"nhật ký đính kèm / xoá ({log})")
    call("DELETE", f"/vouchers/{pc}")
    left = sql(f"select count(*) || '/' || (select count(*) from attachment_data d join attachments a on a.id = d.attachment_id where a.company_id = {cid}) "
               f"from attachments where company_id = {cid}")
    check(left == "2/2", f"xoá phiếu chi → còn 2 tệp của hoá đơn mua ({left})")
    call("GET", f"/attachments/{a1['id']}/content", expect=404)
    call("GET", "/vouchers/999999999/attachments", expect=404)
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("user"):
        print(sql(f"delete from audit_log where user_id = {st['user']}; delete from user_companies where user_id = {st['user']}; delete from users where id = {st['user']}"))
    if st.get("role"):
        print(sql(f"delete from roles where id = {st['role']}"))
    print(sql("delete from audit_log where entity in ('user', 'role') and entity_id in (select x::text from unnest(array[" +
              f"{st.get('user') or 0}, {st.get('role') or 0}]) x)"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from users"), sql("select count(*) from roles"), sql("select count(*) from attachments"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
