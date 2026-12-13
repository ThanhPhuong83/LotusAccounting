# Thử live: lịch sử nhập dữ liệu (194) — ghi mọi lần gửi tệp nhập (kiểm tra thử / ghi / bị từ chối) kèm số dòng, lỗi, chứng từ tạo ra, mã X-Import-Run;
# tệp gốc lưu theo cấu hình (kiểm tra thử chỉ lưu khi lỗi), tải lại đúng SHA-256; người nhập chỉ xem của mình, quản trị xem tất cả; hoàn tác chứng từ đã
# tạo (bỏ qua chứng từ đã sửa / ghi sổ lại, loại danh mục không hoàn tác), hoá đơn đầu vào, hoá đơn mua XML (lần đọc + lần lập gắn theo X-Import-Run);
# cấu hình + nhật ký thay đổi; tác vụ nền dọn tệp hết hạn (410 khi tải).
# Đơn vị thử riêng T238 (xoá khi clean). Chạy: python -I tests/live/t238.py run | clean.
import hashlib, io, json, os, subprocess, sys, time, urllib.parse, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state238.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}
src = open(os.path.join(HERE, "..", "ScarletSails.Erp.Tests", "EInvoiceReaderTests.cs"), encoding="utf-8").read()
SAMPLE = "\n".join(l[8:] for l in src.split('Sample = """')[1].split('"""')[0].strip("\n").splitlines())


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def req(method, path, body=None, token=None, files=None, headers=None, field="file"):
    h = {"User-Agent": "t238-script", "X-Company-Id": str(st.get("cid", 1))}
    if token:
        h["Authorization"] = "Bearer " + token
    h.update(headers or {})
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        data = b""
        for name, content in files:
            data += (f"--{boundary}\r\nContent-Disposition: form-data; name=\"{field}\"; filename=\"{name}\"\r\n"
                     "Content-Type: application/octet-stream\r\n\r\n").encode() + content + b"\r\n"
        data += f"--{boundary}--\r\n".encode()
        h["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        h["Content-Type"] = "application/json"
    r = urllib.request.Request(B + urllib.parse.quote(path, safe="/?=&:%,*"), method=method, headers=h, data=data)
    try:
        with urllib.request.urlopen(r) as resp:
            return resp.status, resp.read(), dict(resp.headers)
    except urllib.error.HTTPError as e:
        return e.code, e.read(), dict(e.headers)


def call(method, path, body=None, expect=200, token=None, files=None, headers=None, field="file", raw=False):
    code, out, hdr = req(method, path, body, token, files, headers, field)
    txt = out.decode("utf-8", "replace") if not raw else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:250] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out, hdr
    val = json.loads(txt) if txt and txt[0] in "[{" else None
    return (val, hdr) if headers is not None or files is not None else val


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p})["token"]


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def run(rid):
    return json.loads(sql(f"select row_to_json(r) from import_runs r where id = {rid}"))


def last_run():
    return run(int(sql(f"select max(id) from import_runs where company_id = {st['cid']}")))


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Người nộp / nhận", "Diễn giải", "TK Nợ", "TK Có", "Số tiền",
      "Tài khoản ngân hàng", "Thuế suất GTGT", "Giá trị chưa thuế"]
PARTNERS = ["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"]

step = sys.argv[1]

if step == "run":
    A = login("admin", "Admin@123")
    st.update({"audit_from": int(sql("select coalesce(max(id), 0) from audit_log")), "cl_from": int(sql("select coalesce(max(id), 0) from change_log")),
               "settings": sql("select row_to_json(s) from import_settings s where id = 1"),
               "jr_from": int(sql("select coalesce(max(id), 0) from job_runs"))})
    save()
    cid = call("POST", "/companies", {"code": "T238", "name": "Don vi thu lich su nhap", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A)["id"]
    st["cid"] = cid; save()
    rid = call("POST", "/roles", {"code": "T238N", "name": "Thu nhap 238", "permissions": ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "cat.edit"]}, token=A)["id"]
    st["roles"] = [rid]; save()
    users = []
    for u in ("t238a", "t238b"):
        users.append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T238@pass1",
                                             "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
    st["users"] = users; save()
    U1, U2 = login("t238a", "T238@pass1"), login("t238b", "T238@pass1")

    # 1. Danh mục: kiểm tra thử không lỗi → ghi lịch sử, không lưu tệp; ghi thật → lưu tệp (CSDL), mã X-Import-Run trả về.
    pfile = xlsx(PARTNERS, [["KH01", "Cong ty A", "x", ""], ["NCC01", "Nha cung cap B", "", "x"]])
    r, h = call("POST", "/import/partners?apply=false&replace=false", token=U1, files=[("doi-tuong.xlsx", pfile)])
    p1 = last_run()
    check(h.get("X-Import-Run") == str(p1["id"]), "kiểm tra thử trả mã lần nhập X-Import-Run")
    check((p1["source"], p1["mode"], p1["status"], p1["total_rows"], p1["created_count"], p1["user_id"], p1["file_name"]) ==
          ("import:partners", "preview", "ok", 2, 2, users[0], "doi-tuong.xlsx"), "kiểm tra thử: nguồn / chế độ / 2 dòng sẽ tạo / người / tên tệp")
    check(p1["file_storage"] is None and "không lỗi" in p1["file_note"] and p1["file_sha256"] == hashlib.sha256(pfile).hexdigest(),
          "kiểm tra thử không lỗi: không lưu tệp (ghi lý do), vẫn giữ SHA-256")
    r, h = call("POST", "/import/partners?apply=true&replace=false", token=U1, files=[("doi-tuong.xlsx", pfile)])
    p2 = last_run()
    st["p2"] = p2["id"]; save()
    check(r["applied"] and (p2["mode"], p2["status"], p2["file_storage"], p2["options"]["apply"]) == ("apply", "ok", "db", "true"),
          "ghi danh mục: chế độ ghi, lưu tệp trong CSDL, ghi tham số lần nhập")
    check(sql(f"select length(content) from import_run_data where run_id = {p2['id']}") == str(len(pfile)), "nội dung tệp lưu đủ")

    # 2. Bị từ chối (thiếu cột) → ghi lần lỗi kèm thông báo, lưu tệp.
    bad = xlsx(["Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["X", "x", ""]])
    call("POST", "/import/partners?apply=true&replace=false", token=U1, files=[("thieu-cot.xlsx", bad)], expect=400)
    p3 = last_run()
    check((p3["status"], p3["http_status"], p3["mode"]) == ("failed", 400, "apply") and "thiếu cột" in p3["message"] and p3["file_storage"] == "db",
          f"bị từ chối: failed / 400 / thông báo \"{p3['message'][:40]}\", lưu tệp")

    # 3. Chứng từ: kiểm tra thử có lỗi → lưu tệp + danh sách lỗi theo dòng.
    vbad = xlsx(HD, [["PT", "", "05/03/2026", "KH01", "", "Dung", "1111", "131", 1_000_000, "", "", ""],
                     ["PC", "", "06/03/2026", "", "", "Thieu so tien", "6427", "1111", "", "", "", ""]])
    call("POST", "/voucher-import?apply=false&post=true", token=U1, files=[("ct-loi.xlsx", vbad)])
    v1 = last_run()
    check((v1["source"], v1["mode"], v1["status"], v1["error_count"], v1["file_storage"]) == ("voucher-import", "preview", "error", 1, "db")
          and v1["errors"][0]["row"] == "3" and v1["errors"][0]["level"] == "error", "kiểm tra thử có lỗi: 1 lỗi ghi dòng 3, lưu tệp")
    st["v1"] = v1["id"]; save()

    # 4. Ghi 3 chứng từ (ghi sổ) → lịch sử ghi 3 chứng từ tạo ra để hoàn tác.
    vok = xlsx(HD, [["PT", "", "05/03/2026", "KH01", "", "Thu 1", "1111", "131", 1_000_000, "", "", ""],
                    ["PT", "", "06/03/2026", "KH01", "", "Thu 2", "1111", "131", 2_000_000, "", "", ""],
                    ["PC", "", "07/03/2026", "", "", "Chi 3", "6427", "1111", 300_000, "", "", ""]])
    r, h = call("POST", "/voucher-import?apply=true&post=true", token=U1, files=[("ct-dung.xlsx", vok)])
    v2 = last_run()
    st["v2"] = v2["id"]; save()
    vids = sorted(i["voucher_id"] for i in r["items"])
    st["vids"] = vids; save()
    check(h.get("X-Import-Run") == str(v2["id"]) and (v2["mode"], v2["status"], v2["created_count"], v2["file_storage"]) == ("apply", "ok", 3, "db"),
          "ghi chứng từ: 3 chứng từ, lưu tệp, trả mã lần nhập")
    check(sql(f"select string_agg(doc_kind || ':' || doc_id, ',' order by doc_id) from import_run_docs where run_id = {v2['id']}")
          == ",".join(f"voucher:{x}" for x in vids), "ghi danh sách chứng từ tạo ra")

    # 5. Tải lại tệp gốc: đúng nội dung, ghi nhật ký kiểm toán.
    out, hdr = call("GET", f"/import-history/{v2['id']}/file", token=U1, raw=True)
    check(out == vok and "ct-dung.xlsx" in hdr.get("Content-Disposition", ""), "tải tệp gốc đúng nội dung + tên")
    check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and action = 'download' and entity = 'import_run' and entity_id = '{v2['id']}'") == "1",
          "tải tệp ghi nhật ký kiểm toán")

    # 6. Quyền xem: người nhập thấy của mình; người khác không thấy (404); chỉ quản trị xem tất cả.
    mine = call("GET", "/import-history?source=voucher-import", token=U1)
    check([x["id"] for x in mine["rows"]] == [v2["id"], v1["id"]] and mine["rows"][0]["source_label"] == "Nhập chứng từ từ Excel"
          and mine["rows"][0]["docs"] == 3 and mine["rows"][0]["undoable"], "người nhập: 2 lần nhập chứng từ của mình (mới trước), số chứng từ, hoàn tác được")
    cats = call("GET", "/import-history?source=import:*", token=U1)
    check({x["id"] for x in cats["rows"]} == {p1["id"], p2["id"], p3["id"]}, "lọc mọi loại danh mục (import:*)")
    check(call("GET", "/import-history?status=failed", token=U1)["total"] == 1, "lọc lần bị từ chối")
    check(call("GET", "/import-history?q=ct-loi", token=U1)["total"] == 1, "tìm theo tên tệp")
    check(call("GET", "/import-history", token=U2)["total"] == 0, "người khác: không thấy lần nhập của người kia")
    call("GET", f"/import-history/{v2['id']}", token=U2, expect=404)
    call("GET", f"/import-history/{v2['id']}/file", token=U2, expect=404)
    call("POST", f"/import-history/{v2['id']}/undo", {}, token=U2, expect=404)
    call("GET", "/import-history?all=true", token=U2, expect=403)
    allr = call("GET", "/import-history?all=true", token=A)
    check(allr["total"] >= 5 and {x["username"] for x in allr["rows"]} >= {"t238a"}, f"quản trị xem tất cả: {allr['total']} lần")
    check(call("GET", f"/import-history?all=true&user={users[1]}", token=A)["total"] == 0, "quản trị lọc theo người")
    d = call("GET", f"/import-history/{v1['id']}", token=A)
    check(d["run"]["issues"][0]["message"] and d["run"]["options"]["post"] == "true", "chi tiết: danh sách lỗi + tham số")
    srcs = call("GET", "/import-history/sources", token=U1)
    check(any(s["code"] == "import:partners" and not s["undoable"] for s in srcs) and any(s["code"] == "bank-statement" and s["undoable"] for s in srcs),
          "danh sách nguồn: danh mục không hoàn tác, sao kê hoàn tác được")

    # 7. Hoàn tác: danh mục không hoàn tác; chứng từ đã bỏ ghi sổ sau khi nhập → bỏ qua; còn lại xoá qua luồng xoá thường.
    call("POST", f"/import-history/{p2['id']}/undo", {}, token=U1, expect=400)
    call("POST", f"/vouchers/{vids[0]}/unpost", {}, token=A)
    u = call("POST", f"/import-history/{v2['id']}/undo", {}, token=U1)
    check((u["deleted"], u["skipped"], u["gone"]) == (2, 1, 0), f"hoàn tác: xoá 2, bỏ qua 1 ({u['summary']})")
    check(sql(f"select string_agg(id::text, ',' order by id) from vouchers where id in ({','.join(map(str, vids))})") == str(vids[0]),
          "chỉ còn chứng từ đã sửa sau khi nhập")
    check(sql(f"select undo_status || ':' || coalesce(undo_note, '') from import_run_docs where run_id = {v2['id']} and doc_id = {vids[0]}").startswith("skipped:Chứng từ đã sửa"),
          "ghi lý do bỏ qua từng chứng từ")
    rv2 = run(v2["id"])
    check(rv2["undone_at"] and rv2["undone_by"] == users[0] and "đã xoá 2" in rv2["undo_summary"], "lần nhập ghi đã hoàn tác + người + tóm tắt")
    check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and action = 'undo' and entity = 'import_run'") == "1"
          and sql(f"select count(*) from audit_log where id > {st['audit_from']} and action = 'delete' and entity = 'voucher'") == "2",
          "nhật ký kiểm toán: hoàn tác + 2 lần xoá chứng từ")
    u = call("POST", f"/import-history/{v2['id']}/undo", {}, token=U1)
    check((u["deleted"], u["skipped"]) == (0, 1), "hoàn tác lại: chỉ thử lại chứng từ bị bỏ qua")
    call("DELETE", f"/vouchers/{vids[0]}", token=A)
    u = call("POST", f"/import-history/{v2['id']}/undo", {}, token=U1)
    check((u["deleted"], u["skipped"], u["gone"]) == (0, 0, 1), "chứng từ đã xoá tay → không còn")
    call("POST", f"/import-history/{v2['id']}/undo", {}, token=U1, expect=400)

    # 8. Hoá đơn đầu vào: 1 tệp đúng + 1 tệp hỏng → một phần; hoàn tác xoá hoá đơn đã thêm.
    r, h = call("POST", "/input-invoices/upload", token=U1, files=[("hd123.xml", SAMPLE.encode()), ("hong.xml", b"khong phai xml")], field="files")
    ii = last_run()
    check((ii["source"], ii["mode"], ii["status"], ii["created_count"], ii["error_count"], ii["file_count"], ii["file_storage"]) ==
          ("input-invoices", "apply", "partial", 1, 1, 2, "db") and ii["file_name"].startswith("2 tệp:"), "hoá đơn đầu vào: một phần, 2 tệp nén chung")
    out, hdr = call("GET", f"/import-history/{ii['id']}/file", token=U1, raw=True)
    check(out[:2] == b"PK" and f"nhap-{ii['id']}.zip" in hdr.get("Content-Disposition", ""), "nhiều tệp tải về dạng ZIP")
    iid = r["results"][0]["id"]
    u = call("POST", f"/import-history/{ii['id']}/undo", {}, token=U1)
    check(u["deleted"] == 1 and sql(f"select count(*) from input_invoices where id = {iid}") == "0", "hoàn tác xoá hoá đơn đầu vào đã thêm")

    # 9. Hoá đơn mua XML: lần đọc (luôn lưu tệp) + lần lập gắn theo X-Import-Run; lập không kèm mã → lần riêng.
    call("POST", "/import/warehouses?apply=true&replace=false", token=U1, files=[("kho.xlsx", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))])
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    p, h = call("POST", "/purchase-xml/parse", token=U1, files=[("hd123.xml", SAMPLE.encode())])
    px = last_run()
    check(h.get("X-Import-Run") == str(px["id"]) and (px["source"], px["mode"], px["file_storage"]) == ("purchase-xml", "preview", "db"),
          "đọc hoá đơn XML: lưu tệp dù không lỗi")
    lines = [{"stt": l["stt"], "item_id": None, "new_type": "goods", "expense_account": None} for l in p["lines"]]
    body = {"xml": p["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None, "lines": lines}
    call("POST", "/purchase-xml/create", body, token=U1, headers={"X-Import-Run": str(px["id"])})
    px2 = run(px["id"])
    check((px2["mode"], px2["created_count"]) == ("apply", 1) and sql(f"select count(*) from import_run_docs where run_id = {px['id']} and doc_kind = 'trade'") == "1",
          "lập chứng từ gắn vào lần đọc tệp: chế độ ghi, 1 chứng từ")
    call("POST", "/purchase-xml/create", body, token=U1, headers={"X-Import-Run": str(px["id"])}, expect=409)
    px3 = run(px["id"])
    check(px3["error_count"] == 1 and px3["status"] == "partial" and "đã nhập" in px3["errors"][-1]["message"], "lập trùng: ghi lỗi vào lần đọc tệp")
    call("POST", "/purchase-xml/create", body, token=U2, headers={"X-Import-Run": str(px["id"])}, expect=409)
    check(run(px["id"])["error_count"] == 1 and last_run()["user_id"] == users[1] and last_run()["file_storage"] is None,
          "mã lần nhập của người khác không gắn được → ghi lần riêng")
    u = call("POST", f"/import-history/{px['id']}/undo", {}, token=U1)
    check(u["deleted"] == 1, "hoàn tác xoá chứng từ mua hàng lập từ XML")

    # 10. Cấu hình (chỉ quản trị) + nhật ký thay đổi.
    call("GET", "/admin/import-history/settings", token=U1, expect=403)
    call("PUT", "/admin/import-history/settings", {"file_retention_days": 30, "run_retention_days": 10, "max_store_mb": 50, "store_preview": "errors"}, token=A, expect=400)
    call("PUT", "/admin/import-history/settings", {"file_retention_days": 30, "run_retention_days": None, "max_store_mb": 50, "store_preview": "x"}, token=A, expect=400)
    s = call("PUT", "/admin/import-history/settings", {"file_retention_days": 30, "run_retention_days": None, "max_store_mb": 50, "store_preview": "always"}, token=A)
    check(s["file_retention_days"] == 30 and s["store_preview"] == "always", "lưu cấu hình")
    check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name = 'import_settings'") == "1", "nhật ký thay đổi cấu hình")
    call("POST", "/import/partners?apply=false&replace=false", token=U1, files=[("doi-tuong.xlsx", pfile)])
    check(last_run()["file_storage"] == "db", "cấu hình lưu mọi lần kiểm tra thử")

    # 11. Dọn tệp hết hạn (tác vụ nền): đánh dấu đã xoá, xoá nội dung; tải → 410; dòng lịch sử giữ lại.
    jobs = call("GET", "/admin/ops/status", token=A)["jobs"]
    check(any(j["key"] == "import-purge" and j["enabled"] for j in jobs), "tác vụ nền Dọn tệp nhập dữ liệu có trong Vận hành hệ thống")
    sql(f"update import_runs set started_at = started_at - interval '40 days' where id = {st['p2']}")
    call("POST", "/admin/ops/jobs/import-purge/run", {}, token=A, expect=202)
    end = time.time() + 10
    while time.time() < end and not run(st["p2"])["file_deleted_at"]:
        time.sleep(0.3)
    check(run(st["p2"])["file_deleted_at"] is not None and sql(f"select count(*) from import_run_data where run_id = {st['p2']}") == "0",
          "tệp quá 30 ngày: đánh dấu đã xoá, xoá nội dung")
    call("GET", f"/import-history/{st['p2']}/file", token=U1, expect=410)
    check(run(v1["id"])["file_deleted_at"] is None, "tệp còn hạn giữ nguyên")
    print("DONE t238")

elif step == "clean":
    cid = st.get("cid")
    if st.get("settings"):
        s = json.loads(st["settings"])
        sql(f"update import_settings set file_retention_days = {s['file_retention_days']}, run_retention_days = {s['run_retention_days'] or 'null'}, "
            f"max_store_mb = {s['max_store_mb']}, store_preview = '{s['store_preview']}', updated_at = {repr(s['updated_at']) if s['updated_at'] else 'null'}, "
            f"updated_by = {s['updated_by'] or 'null'} where id = 1")
    if cid:
        print(sql(f"delete from import_runs where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from input_invoices where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; delete from user_companies where user_id = {u}; delete from users where id = {u}")
    for r in st.get("roles", []):
        sql(f"delete from roles where id = {r}")
    if "audit_from" in st:
        sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('import_settings', 'role', 'user', 'company', 'job')")
    if "cl_from" in st:
        sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('import_settings', 'roles', 'users', 'user_companies', 'companies') or company_id = {cid or 0})")
    if "jr_from" in st:
        sql(f"delete from job_runs where id > {st['jr_from']} and trigger = 'manual' and job = 'import-purge'")
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from import_runs"), sql("select row_to_json(s) from import_settings s"))
