import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live 080: tệp đính kèm cho đề nghị thu / chi — tải lên / xem / tải về, cột Tệp ở danh sách, người duyệt chỉ xem, đã gửi duyệt / đã duyệt thì
# khoá bộ tệp (thêm / xoá đều bị chặn), từ chối thì sửa lại được, xoá đề nghị thì xoá tệp; màn dung lượng có loại chủ mới.
# Hạn mức dung lượng tệp của đơn vị (Tuỳ chọn đơn vị): vượt thì không nhận tệp mới, gói hoá đơn mua bỏ qua tệp vượt (cảnh báo, vẫn lập hoá đơn),
# 0 = bỏ hạn mức, giá trị sai bị chặn, nhật ký ghi hạn mức.
# màn dung lượng tệp (theo chủ, loại chứng từ, tháng, tệp lớn nhất lọc theo quyền, toàn hệ thống chỉ quản trị).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state104.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def psql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8")


def sql(q):
    return psql(q).stdout.strip()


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


def pdf(tag):
    return b"%PDF-1.4\n% " + tag.encode() + b"\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n" + os.urandom(64)


PNG = bytes([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) + os.urandom(3000)


def att(route, oid, name, content, ctype="application/octet-stream", expect=200, h=None):
    return call("POST", f"/{route}/{oid}/attachments", files=(name, content, ctype), expect=expect, h=h)


def files(route, oid, expect=200, h=None):
    return call("GET", f"/{route}/{oid}/attachments", expect=expect, h=h)


def count_of(rows, oid):
    return [r.get("file_count") for r in rows if r["id"] == oid]




def user(code, perms, cid):
    rid = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})["id"]
    st.setdefault("roles", []).append(rid); save()
    uid = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": None, "password": "Thu@123456", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st.setdefault("users", []).append(uid); save()
    return {"X-Company-Id": str(cid), "Authorization": login(code.lower(), "Thu@123456")}


def batch(parts):
    boundary = uuid.uuid4().hex
    data = b""
    for name, content in parts:
        disp = f"form-data; name=\"files\"; filename=\"{name}\"".encode("utf-8")
        data += f"--{boundary}\r\n".encode() + b"Content-Disposition: " + disp + b"\r\nContent-Type: application/octet-stream\r\n\r\n" + content + b"\r\n"
    data += f"--{boundary}--\r\n".encode()
    code, out, _ = raw("POST", "/purchase-xml/parse-batch", data, {"Content-Type": f"multipart/form-data; boundary={boundary}"})
    check(code == 200, f"đọc gói hoá đơn ({code} {out[:200]!r})")
    return json.loads(out)


src = open("D:/Aplication/LotusAccounting/tests/ScarletSails.Erp.Tests/EInvoiceReaderTests.cs", encoding="utf-8").read()
SAMPLE = "\n".join(l[8:] for l in src.split('Sample = """')[1].split('"""')[0].strip("\n").splitlines())


def inv(no):
    return SAMPLE.replace("<SHDon>123</SHDon>", f"<SHDon>{no}</SHDon>").encode("utf-8")


def big_pdf(tag, kb):
    return b"%PDF-1.4\n% " + tag.encode() + b"\n" + os.urandom(kb * 1024) + b"\n%%EOF\n"


def settings(quota, expect=200):
    s = call("GET", "/system/settings")
    s["attachment_quota_mb"] = quota
    return call("PUT", "/system/settings", s, expect=expect)


def req(kind="payment", amount=5_000_000, reason="Thanh toan tien thue van phong T03"):
    return call("POST", "/cash-requests", {"id": None, "kind": kind, "request_date": "2026-03-05", "due_date": "2026-03-10", "partner_id": st["pid"],
                                           "requester": "Nguyen Van A", "account": "331" if kind == "payment" else "131", "amount": amount, "reason": reason})["id"]


def row(rid):
    return next(r for r in call("GET", "/cash-requests") if r["id"] == rid)


if step == "run":
    cid = call("POST", "/companies", {"code": "T104", "name": "Don vi thu tep de nghi thu chi", "tax_code": "0101112223", "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["DT01", "Cong ty Thue Nha", "x", "x"]]))
    st["pid"] = int(sql(f"select id from partners where company_id = {cid} and code = 'DT01'")); save()

    # 1) Đề nghị chi nháp: đính kèm hoá đơn + báo giá, cột Tệp, tải về đúng nội dung, chặn trùng.
    r1 = req()
    f = files("cash-requests", r1)
    check(f["locked"] is False and f["locked_reason"] is None and f["can_add"] and f["files"] == [], "đề nghị nháp: thêm được tệp")
    hd = pdf("hd")
    a1 = att("cash-requests", r1, "Hoá đơn tiền thuê.pdf", hd, "application/pdf")
    att("cash-requests", r1, "bao-gia.png", PNG, "image/png")
    check(a1["can_delete"] and a1["preview"] == "pdf", "tải PDF, xoá được")
    check(row(r1)["file_count"] == 2, "danh sách đề nghị: cột Tệp = 2")
    code, body, _ = raw("GET", f"/attachments/{a1['id']}/content")
    check(code == 200 and body == hd, "tải về đúng nội dung")
    e = att("cash-requests", r1, "ban-sao.pdf", hd, "application/pdf", expect=400)
    check("đã đính kèm vào đề nghị thu / chi" in json.dumps(e, ensure_ascii=False), "chặn tệp trùng nội dung")

    # 2) Người duyệt (xem chứng từ + duyệt, không sửa): xem / tải được, không thêm / xoá.
    ap = user("T104AP", ["voucher.view", "cash.approve"], cid)
    fa = files("cash-requests", r1, h=ap)
    check(len(fa["files"]) == 2 and not fa["can_add"] and not any(x["can_delete"] for x in fa["files"]), "người duyệt: chỉ xem")
    code, _, _ = raw("GET", f"/attachments/{a1['id']}/content", h=ap)
    check(code == 200, "người duyệt tải được tệp")
    att("cash-requests", r1, "x.pdf", pdf("x"), "application/pdf", expect=403, h=ap)
    call("DELETE", f"/attachments/{a1['id']}", expect=403, h=ap)

    # 3) Gửi duyệt → khoá bộ tệp: không thêm, không xoá (kể cả người tải lên / quản trị).
    call("POST", f"/cash-requests/{r1}/submit")
    f = files("cash-requests", r1)
    check(f["locked"] and not f["can_add"] and "gửi duyệt" in (f["locked_reason"] or "") and not any(x["can_delete"] for x in f["files"]),
          f"đã gửi duyệt: chỉ xem ({f['locked_reason']})")
    e = att("cash-requests", r1, "them.pdf", pdf("them"), "application/pdf", expect=400)
    check("nháp hoặc bị từ chối" in json.dumps(e, ensure_ascii=False), "đã gửi duyệt: chặn thêm tệp")
    call("DELETE", f"/attachments/{a1['id']}", expect=400)
    call("POST", f"/cash-requests/{r1}/approve", {"note": "Dong y"}, h=ap)
    check(files("cash-requests", r1)["locked"], "đã duyệt: vẫn khoá")

    # 4) Từ chối → sửa lại được: thêm / xoá tệp; gửi lại thì khoá lại.
    call("POST", f"/cash-requests/{r1}/reject", {"note": "Thieu bien ban nghiem thu"}, h=ap)
    f = files("cash-requests", r1)
    check(not f["locked"] and f["can_add"], "bị từ chối: mở lại bộ tệp")
    att("cash-requests", r1, "Biên bản nghiệm thu.pdf", pdf("bb"), "application/pdf")
    png_id = next(x["id"] for x in f["files"] if x["file_name"] == "bao-gia.png")
    call("DELETE", f"/attachments/{png_id}")
    check([x["file_name"] for x in files("cash-requests", r1)["files"]] == ["Hoá đơn tiền thuê.pdf", "Biên bản nghiệm thu.pdf"], "bộ tệp sau khi sửa")
    call("POST", f"/cash-requests/{r1}/submit")
    check(files("cash-requests", r1)["locked"], "gửi lại: khoá lại")

    # 5) Đơn vị khác không thấy; đề nghị thu cũng đính kèm được; dung lượng tệp có loại chủ mới.
    files("cash-requests", r1, expect=404, h={**H, "X-Company-Id": "1"})
    r2 = req("receipt", 2_000_000, "Thu tien coc")
    att("cash-requests", r2, "phieu-coc.pdf", pdf("coc"), "application/pdf")
    u = call("GET", "/attachments/usage")
    by = {o["kind"]: o for o in u["by_owner"]}
    check(by["cash_request"]["files"] == 3 and by["cash_request"]["label"] == "đề nghị thu / chi", f"dung lượng theo chủ: {by['cash_request']}")
    names = {b["owner_name"] for b in u["largest"] if b["owner_kind"] == "cash_request"}
    check(len(names) == 2 and any(n.startswith("Đề nghị chi DNC") for n in names) and any(n.startswith("Đề nghị thu DNT") for n in names), f"tên nơi gắn: {names}")
    check(u["quota_bytes"] is None, "chưa đặt hạn mức")
    log = sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'cash_requests' and action in ('attach', 'detach')")
    check(log == "5", f"nhật ký đính kèm / gỡ tệp theo đề nghị ({log})")

    # 6) Xoá đề nghị nháp → xoá tệp (cả nội dung).
    call("DELETE", f"/cash-requests/{r2}")
    check(sql(f"select count(*) from attachments where company_id = {cid} and cash_request_id = {r2}") == "0", "xoá đề nghị → xoá tệp")
    check(sql("select count(*) from attachment_data d where not exists (select 1 from attachments a where a.id = d.attachment_id)") == "0", "không còn nội dung mồ côi")

    # 7) Hạn mức dung lượng: 1 MB. Giá trị sai bị chặn; tệp 600 KB nhận, tệp thứ hai vượt → chặn.
    e = settings(2_000_000, expect=400)
    check("Hạn mức dung lượng" in json.dumps(e, ensure_ascii=False), "hạn mức quá lớn: chặn")
    s = settings(1)
    check(s["attachment_quota_mb"] == 1, "lưu hạn mức 1 MB")
    check("hạn mức tệp 1 MB" in sql(f"select detail from audit_log where company_id = {cid} and entity = 'settings' order by id desc limit 1"), "nhật ký ghi hạn mức")
    r3 = req(amount=1_000_000, reason="Mua van phong pham")
    att("cash-requests", r3, "lon-1.pdf", big_pdf("l1", 600), "application/pdf")
    e = att("cash-requests", r3, "lon-2.pdf", big_pdf("l2", 600), "application/pdf", expect=400)
    check("vượt hạn mức" in json.dumps(e, ensure_ascii=False) and "/ 1 MB" in json.dumps(e, ensure_ascii=False), f"vượt hạn mức: chặn ({e})")
    u = call("GET", "/attachments/usage")
    check(u["quota_bytes"] == 1024 * 1024 and u["bytes"] < u["quota_bytes"], f"màn dung lượng: hạn mức {u['quota_bytes']}, đã dùng {u['bytes']}")

    # 8) Gói hoá đơn mua: tệp giữ tạm tính vào hạn mức ngay lúc tải gói — XML nhỏ giữ được, PDF lớn vượt hạn mức không giữ (báo ở danh sách bỏ qua),
    #    hoá đơn vẫn đọc / lập được.
    def create(x):
        lines = [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in x["data"]["lines"]]
        return call("POST", "/purchase-xml/create", {"xml": x["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                     "lines": lines, "attachment_tokens": [a["token"] for a in x["attachments"]]})

    r = batch([("hd501.xml", inv(501)), ("hd501.pdf", big_pdf("501", 600))])
    x = r["invoices"][0]
    sk = {k["path"]: k["reason"] for k in r["skipped"]}
    check([a["name"] for a in x["attachments"]] == ["hd501.xml"] and "vượt hạn mức dung lượng" in sk.get("hd501.pdf", ""),
          f"gói: PDF vượt hạn mức không giữ tạm, báo bỏ qua ({sk})")
    c = create(x)
    check(c["attachments_added"] == 1 and not any("hạn mức" in w for w in c["warnings"]), f"lập hoá đơn: đính kèm XML ({c['warnings']})")
    check([f["file_name"] for f in files("vouchers", c["voucher_id"])["files"]] == ["hd501.xml"], "chỉ XML được đính kèm")

    # Gói vừa đủ chỗ: giữ tạm cả hai tệp → tải tệp khác (vừa chỗ nếu không tính giữ tạm) bị chặn, thông báo nêu phần giữ tạm.
    u = call("GET", "/attachments/usage")
    room = u["quota_bytes"] - u["bytes"] - u["staging_bytes"]
    r = batch([("hd502.xml", inv(502)), ("hd502.pdf", big_pdf("502", room // 1024 - 20))])
    x = r["invoices"][0]
    check([a["name"] for a in x["attachments"]] == ["hd502.xml", "hd502.pdf"], f"gói vừa hạn mức: giữ tạm XML + PDF (còn {room} byte trước khi tải)")
    u = call("GET", "/attachments/usage")
    check(u["staging_bytes"] > room - 25 * 1024 and u["bytes"] + u["staging_bytes"] <= u["quota_bytes"], f"màn dung lượng: tính phần giữ tạm ({u['staging_bytes']})")
    e = att("cash-requests", r3, "nho.pdf", big_pdf("n1", 30), "application/pdf", expect=400)
    check("đang giữ tạm" in json.dumps(e, ensure_ascii=False), f"tải tệp khi phần còn lại đã giữ tạm: chặn, nêu phần giữ tạm ({e})")
    c = create(x)
    check(c["attachments_added"] == 2 and not any("hạn mức" in w for w in c["warnings"]),
          f"lập hoá đơn: chuyển 2 tệp giữ tạm thành đính kèm, không tính hai lần ({c['warnings']})")
    u = call("GET", "/attachments/usage")
    check(u["staging_bytes"] == 0 and u["bytes"] <= u["quota_bytes"], "hết giữ tạm, dung lượng vẫn trong hạn mức")

    # 9) Bỏ hạn mức (0) → nhận lại tệp.
    s = settings(0)
    check(s["attachment_quota_mb"] is None, "0 = không giới hạn")
    att("cash-requests", r3, "lon-2.pdf", big_pdf("l2b", 600), "application/pdf")
    s = settings(None)
    check(s["attachment_quota_mb"] is None, "trống = giữ nguyên")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from roles where id = {rid}"))
    ids = st.get("users", []) + st.get("roles", [])
    if ids:
        print(sql("delete from audit_log where entity in ('user', 'role') and entity_id in (" + ",".join(f"'{i}'" for i in ids) + ")"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from users"), sql("select count(*) from roles"), sql("select count(*) from attachments"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
