import io, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid, zipfile, hashlib
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-PINV-ZIP: nhập gói hoá đơn mua (ZIP lồng ZIP, thư mục xml/ + pdf/, tệp rác, tệp lạ, XML hỏng, trùng nội dung),
# ghép PDF với XML (cùng tên / số hoá đơn / thư mục một hoá đơn), PDF chưa ghép, giữ tạm có token (chỉ người tải lên xem / dùng được),
# lập hoá đơn mua kèm attachment_tokens → tệp đính kèm chứng từ (XML gốc + PDF, đúng nội dung), token dùng rồi / của người khác,
# ZIP hỏng, ZIP bom, /parse + /create cũ vẫn chạy (t056).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state089.json")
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


def multipart(files):
    boundary = uuid.uuid4().hex
    data = b""
    for name, content in files:
        disp = f"form-data; name=\"files\"; filename=\"{name}\"".encode("utf-8")
        data += f"--{boundary}\r\n".encode() + b"Content-Disposition: " + disp + b"\r\nContent-Type: application/octet-stream\r\n\r\n" + content + b"\r\n"
    data += f"--{boundary}--\r\n".encode()
    return data, {"Content-Type": f"multipart/form-data; boundary={boundary}"}


def call(method, path, body=None, expect=200, files=None, h=None, field="file"):
    data, headers = None, {}
    if files is not None:
        if field == "files":
            data, headers = multipart(files)
        else:
            boundary = uuid.uuid4().hex
            name, content = files[0]
            disp = f"form-data; name=\"file\"; filename=\"{name}\"".encode("utf-8")
            data = (f"--{boundary}\r\n".encode() + b"Content-Disposition: " + disp + b"\r\nContent-Type: application/octet-stream\r\n\r\n" +
                    content + f"\r\n--{boundary}--\r\n".encode())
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
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=[(f"{kind}.xlsx", content)])


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


def zipped(entries):
    b = io.BytesIO()
    with zipfile.ZipFile(b, "w", zipfile.ZIP_DEFLATED) as z:
        for name, content in entries:
            z.writestr(name, content)
    return b.getvalue()


def batch(files, expect=200, h=None):
    return call("POST", "/purchase-xml/parse-batch", files=files, field="files", expect=expect, h=h)


src = open("D:/Aplication/LotusAccounting/tests/ScarletSails.Erp.Tests/EInvoiceReaderTests.cs", encoding="utf-8").read()
SAMPLE = "\n".join(l[8:] for l in src.split('Sample = """')[1].split('"""')[0].strip("\n").splitlines())


def inv(no, seller="0109876543", series="C26TAB"):
    return SAMPLE.replace("<SHDon>123</SHDon>", f"<SHDon>{no}</SHDon>").replace("<MST>0109876543</MST>", f"<MST>{seller}</MST>") \
        .replace("<KHHDon>C26TAB</KHHDon>", f"<KHHDon>{series}</KHHDon>").encode("utf-8")


def pdf(tag):
    return b"%PDF-1.4\n% " + tag.encode() + b"\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n"


def lines_of(p, wh):
    return [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in p["data"]["lines"]]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T089", "name": "Don vi thu goi hoa don", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))

    # 1) Gói tháng: NCC A trong thư mục riêng (XML + PDF cùng tên + biên bản), ZIP lồng mỗi hoá đơn một ZIP,
    #    thư mục xml/ + pdf/ tách riêng (ghép theo cùng tên), PDF đặt tên theo số hoá đơn, tệp rác macOS, tệp Excel, XML không phải hoá đơn, XML trùng.
    nested = zipped([("1C26TAB_00000201.xml", inv(201)), ("1C26TAB_00000201.pdf", pdf("201"))])
    pack = zipped([
        ("NCC A/HD_101.xml", inv(101, "0100000001", "C26TAA")),
        ("NCC A/HD_101.pdf", pdf("101")),
        ("NCC A/Bien ban giao hang.pdf", pdf("bb101")),
        ("NCC B/hd201.zip", nested),
        ("xml/K26_301.xml", inv(301, "0300000003", "K26TCC")),
        ("pdf/K26_301.pdf", pdf("301")),
        ("tong/hd401.xml", inv(401, "0400000004", "C26TDD")),
        ("tong/hd402.xml", inv(402, "0400000004", "C26TDD")),
        ("tong/Ban the hien so 0000402.pdf", pdf("402")),
        ("tong/scan khong ro.pdf", pdf("lac")),
        ("__MACOSX/NCC A/._HD_101.pdf", b"junk"),
        ("NCC A/.DS_Store", b"junk"),
        ("bang ke thang 12.xlsx", b"PK\x03\x04xx"),
        ("khac/khong-phai-hd.xml", "<?xml version=\"1.0\"?><Root/>".encode()),
        ("khac/hong.pdf", b"khong phai pdf"),
        ("tong/hd401 - ban sao.xml", inv(401, "0400000004", "C26TDD")),
    ])
    r = batch([("Hoá đơn tháng 12.zip", pack)])
    by = {x["data"]["invoice"]["number"]: x for x in r["invoices"]}
    names = lambda n: [a["name"] for a in by[n]["attachments"]]
    check(sorted(by) == ["101", "201", "301", "401", "402"], f"5 hoá đơn đọc được: {sorted(by)}")
    check(names("101") == ["HD_101.xml", "HD_101.pdf", "Bien ban giao hang.pdf"], f"NCC A: XML gốc + PDF cùng tên + biên bản cùng thư mục: {names('101')}")
    check(names("201") == ["1C26TAB_00000201.xml", "1C26TAB_00000201.pdf"] and by["201"]["file"].endswith("NCC B/hd201.zip/1C26TAB_00000201.xml"),
          f"ZIP lồng: {by['201']['file']}")
    check(names("301") == ["K26_301.xml", "K26_301.pdf"], "thư mục xml/ + pdf/: ghép theo cùng tên")
    check(names("402") == ["hd402.xml", "Ban the hien so 0000402.pdf"] and names("401") == ["hd401.xml"], "ghép theo số hoá đơn trong tên PDF")
    check([u["name"] for u in r["unmatched"]] == ["scan khong ro.pdf"], f"PDF chưa ghép: {r['unmatched']}")
    check([f["file"] for f in r["failed"]] == ["Hoá đơn tháng 12.zip/khac/khong-phai-hd.xml"], f"XML không phải hoá đơn: {r['failed']}")
    sk = {s["path"].split("/")[-1]: s["reason"] for s in r["skipped"]}
    check(set(sk) == {"bang ke thang 12.xlsx", "hong.pdf", "hd401 - ban sao.xml"} and "trùng nội dung" in sk["hd401 - ban sao.xml"], f"bỏ qua: {sk}")
    check(all(x["data"]["duplicate"] is None for x in r["invoices"]) and all("lines" in x["data"] and x["data"]["xml"] for x in r["invoices"]), "dữ liệu đọc thử như /parse")
    tokens = [a["token"] for x in r["invoices"] for a in x["attachments"]] + [u["token"] for u in r["unmatched"]]
    check(sql(f"select count(*) from attachment_staging where company_id = {cid}") == str(len(tokens)) == "11", f"giữ tạm {len(tokens)} tệp")

    # 2) Xem tệp giữ tạm: đúng nội dung + loại; token lạ / đơn vị khác → 404.
    t402pdf = by["402"]["attachments"][1]["token"]
    code, body, hdr = raw("GET", f"/purchase-xml/staged/{t402pdf}")
    check(code == 200 and body == pdf("402") and hdr.get("Content-Type") == "application/pdf" and hdr.get("X-Content-Type-Options") == "nosniff", "xem PDF giữ tạm")
    call("GET", f"/purchase-xml/staged/{uuid.uuid4()}", expect=404)
    call("GET", f"/purchase-xml/staged/{t402pdf}", expect=(403, 404), h={**H, "X-Company-Id": "1"})

    # 3) Lập HĐ 402 kèm XML + PDF + gán thêm PDF chưa ghép (người dùng tự chọn) → 3 tệp đính kèm chứng từ, đúng nội dung, nhật ký.
    lost = r["unmatched"][0]["token"]
    toks = [a["token"] for a in by["402"]["attachments"]] + [lost]
    c402 = call("POST", "/purchase-xml/create", {"xml": by["402"]["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": True, "description": None,
                                                 "lines": lines_of(by["402"], wh), "attachment_tokens": toks})
    check(c402["attachments_added"] == 3, f"đính kèm 3 tệp: {c402}")
    files = call("GET", f"/vouchers/{c402['voucher_id']}/attachments")["files"]
    check([f["file_name"] for f in files] == ["hd402.xml", "Ban the hien so 0000402.pdf", "scan khong ro.pdf"], f"tệp chứng từ: {[f['file_name'] for f in files]}")
    check(files[0]["preview"] == "text" and files[1]["preview"] == "pdf" and all(f["can_delete"] for f in files), "loại tệp + quyền xoá")
    code, body, _ = raw("GET", f"/attachments/{files[0]['id']}/content")
    check(code == 200 and body == inv(402, "0400000004", "C26TDD"), "XML gốc đính kèm đúng từng byte")
    check(sql(f"select count(*) from attachment_staging where token in ('{toks[0]}', '{toks[1]}', '{lost}')") == "0", "token đã dùng: xoá khỏi vùng giữ tạm")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'attach' and entity_id = '{c402['voucher_id']}' and detail like 'MH %: 3 t%'") == "1",
          "nhật ký đính kèm")
    rows = call("GET", "/trade-vouchers?type=MH&from=2026-03-01&to=2026-03-31")
    check(any(x["id"] == c402["voucher_id"] and x["file_count"] == 3 for x in rows), "danh sách hoá đơn mua: cột Tệp = 3")

    # 4) Token đã dùng / token lạ → vẫn lập được, cảnh báo; không đính kèm.
    toks401 = [a["token"] for a in by["401"]["attachments"]]
    c401 = call("POST", "/purchase-xml/create", {"xml": by["401"]["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                 "lines": lines_of(by["401"], wh), "attachment_tokens": toks401 + [toks[1], str(uuid.uuid4())]})
    check(c401["attachments_added"] == 1 and any("không còn trong vùng giữ tạm" in w and w.startswith("2 tệp") for w in c401["warnings"]), f"token hết hạn: {c401['warnings']}")

    # 5) Người dùng khác (cùng đơn vị) không dùng / xem được token của mình.
    role = call("POST", "/roles", {"code": "T089KT", "name": "Ke toan T089", "permissions": ["voucher.view", "voucher.edit", "voucher.post"]})["id"]
    st["role"] = role; save()
    user = call("POST", "/users", {"must_change_password": False, "username": "t089kt", "full_name": "Ke toan T089", "email": None, "password": "T089@pass1", "role_id": role,
                                   "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["user"] = user; save()
    H2 = {"X-Company-Id": str(cid), "Authorization": login("t089kt", "T089@pass1")}
    t101 = [a["token"] for a in by["101"]["attachments"]]
    call("GET", f"/purchase-xml/staged/{t101[0]}", expect=404, h=H2)
    c101 = call("POST", "/purchase-xml/create", {"xml": by["101"]["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                 "lines": lines_of(by["101"], wh), "attachment_tokens": t101}, h=H2)
    check(c101["attachments_added"] == 0 and sql(f"select count(*) from attachment_staging where token = '{t101[0]}'") == "1", "token của người khác: không dùng được, không bị xoá")

    # 6) Hoá đơn đã lập: đọc lại gói báo trùng; lập lại 409 và token giữ nguyên.
    r2 = batch([("hd402.xml", inv(402, "0400000004", "C26TDD")), ("hd402.pdf", pdf("402"))])
    d = r2["invoices"][0]
    check(d["data"]["duplicate"]["voucher_id"] == c402["voucher_id"] and [a["name"] for a in d["attachments"]] == ["hd402.xml", "hd402.pdf"], "tệp rời: ghép + báo trùng")
    call("POST", "/purchase-xml/create", {"xml": d["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                          "lines": lines_of(d, wh), "attachment_tokens": [a["token"] for a in d["attachments"]]}, expect=409)
    check(sql(f"select count(*) from attachment_staging where token = '{d['attachments'][0]['token']}'") == "1", "lập lỗi: tệp giữ tạm còn nguyên (rollback)")

    # 7) Tệp hỏng / quá lớn / loại lạ / ZIP bom / quá nhiều tệp.
    r3 = batch([("hong.zip", b"PK\x03\x04 khong phai zip"), ("anh.png", b"\x89PNG\r\n\x1a\n" + b"0" * 20), ("hd.pdf", pdf("x"))])
    check([s["reason"] for s in r3["skipped"]][0].startswith("chỉ nhận") and any("ZIP hợp lệ" in s["reason"] for s in r3["skipped"]), f"tệp lạ / ZIP hỏng: {r3['skipped']}")
    check(r3["invoices"] == [] and [u["name"] for u in r3["unmatched"]] == ["hd.pdf"], "chỉ có PDF → chưa ghép")
    big = b"\0" * (9 * 1024 * 1024)
    layer = zipped([(f"p{i}.pdf", big) for i in range(6)])
    bomb = zipped([(f"l{i}.zip", layer) for i in range(5)])
    print(f"   ZIP bom {len(bomb):,} byte nén → {5 * 6 * 9} MB giải nén")
    e = batch([("bom.zip", bomb)], expect=400)
    check("200 MB" in e["message"], f"ZIP bom: {e['message']}")
    many = zipped([(f"f{i}.txt", b"x") for i in range(1001)])
    check("quá nhiều tệp" in batch([("nhieu.zip", many)], expect=400)["message"], "ZIP quá 1000 tệp")
    check(sql(f"select count(*) from attachment_staging where company_id = {cid}") == str(11 - 3 - 1 + 2 + 1), "lỗi giữa chừng: không giữ tạm gì thêm")

    # 8) /parse + /create cũ vẫn chạy (không token).
    p = call("POST", "/purchase-xml/parse", files=[("hd301.xml", inv(301, "0300000003", "K26TCC"))])
    c301 = call("POST", "/purchase-xml/create", {"xml": p["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                 "lines": [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in p["lines"]]})
    check(c301["attachments_added"] == 0 and call("GET", f"/vouchers/{c301['voucher_id']}/attachments")["files"] == [], "/parse + /create cũ: không đính kèm")
    print("XONG — giữ tạm còn", sql(f"select count(*) from attachment_staging where company_id = {cid}"), "tệp")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    if st.get("user"):
        print(sql(f"delete from user_companies where user_id = {st['user']}; delete from users where id = {st['user']}"))
    if st.get("role"):
        print(sql(f"delete from roles where id = {st['role']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from users"), sql("select count(*) from roles"), sql("select count(*) from attachments"), sql("select count(*) from attachment_staging"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
