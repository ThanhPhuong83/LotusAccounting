import io, json, zipfile, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (252): khung agent tự động + agent Lấy hoá đơn từ hộp thư (máy chủ IMAP giả fake_imap.py, cổng 2143).
# API phải chạy với Agents__AllowPlainImap=true (máy chủ giả không có TLS). Chạy: python tests/live/t307.py run | clean (không -I vì nạp fake_imap).
# run ui: để lại dữ liệu + giữ máy chủ giả chạy tới khi Enter, cho ui/erp-313-shot.js.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state307.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def xml(no, date, tax, name, lines, series="1C26TAA", buyer="0101112223", cqt=True):
    rows, net, vat = "", 0, 0
    for i, (item, qty, price, rate) in enumerate(lines, 1):
        amt = qty * price
        net += amt
        vat += round(amt * (rate or 0) / 100)
        rows += (f"<HHDVu><TChat>1</TChat><STT>{i}</STT><MHHDVu>{item}</MHHDVu><THHDVu>Hang {item}</THHDVu><DVTinh>Cai</DVTinh><SLuong>{qty}</SLuong>"
                 f"<DGia>{price}</DGia><STCKhau>0</STCKhau><ThTien>{amt}</ThTien><TSuat>{'KCT' if rate is None else f'{rate}%'}</TSuat></HHDVu>")
    return (f"<?xml version=\"1.0\" encoding=\"UTF-8\"?><HDon><DLHDon><TTChung><KHMSHDon>1</KHMSHDon><KHHDon>{series}</KHHDon><SHDon>{no}</SHDon><NLap>{date}</NLap>"
            f"<DVTTe>VND</DVTTe><TGia>1</TGia><HTTToan>TM/CK</HTTToan></TTChung><NDHDon><NBan><Ten>{name}</Ten><MST>{tax}</MST><DChi>Ha Noi</DChi></NBan>"
            f"<NMua><Ten>Don vi thu</Ten><MST>{buyer}</MST></NMua><DSHHDVu>{rows}</DSHHDVu><TToan><TgTCThue>{net}</TgTCThue><TgTThue>{vat}</TgTThue>"
            f"<TgTTTBSo>{net + vat}</TgTTTBSo></TToan></NDHDon></DLHDon>{'<MCCQT>00ABC</MCCQT>' if cqt else ''}</HDon>")


import time
from email.message import EmailMessage
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fake_imap import FakeImap
PDF = b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"
OUR = "0101112223"
F = "invoice-fetch"


def mail(subject, files=(), text="Kinh gui quy khach", html=None, mid=None, sender="hoadon@ncc-a.vn"):
    m = EmailMessage()
    m["From"], m["To"], m["Subject"], m["Date"], m["Message-ID"] = sender, "hoadon@donvi.vn", subject, "Tue, 10 Mar 2026 08:00:00 +0700", mid or f"<{uuid.uuid4().hex}@ncc>"
    m.set_content(text)
    if html:
        m.add_alternative(html, subtype="html")
    for n, c in files:
        if isinstance(c, EmailMessage):
            m.add_attachment(c)
        else:
            m.add_attachment(c, maintype="application", subtype="octet-stream", filename=n)
    return m


def zipped(files):
    b = io.BytesIO()
    with zipfile.ZipFile(b, "w") as z:
        for n, c in files:
            z.writestr(n, c)
    return b.getvalue()


def inv(no, buyer=OUR, tax="0109999999", name="Nha cung cap A", rows=(("A1", 10, 10000, 10),)):
    return xml(no, "2026-03-05", tax, name, list(rows), series="C26TAA", buyer=buyer).encode()


def put(enabled=True, run_as=None, minutes=30, mode="draft", expect=200, agent=F, config=None):
    return call("PUT", f"/agents/settings/{agent}", {"enabled": enabled, "mode": mode, "run_as": run_as, "interval_minutes": minutes, "config": config}, expect=expect)


def agent(code=F):
    return next(x for x in call("GET", "/agents")["agents"] if x["code"] == code)


def run(code=F):
    """Chạy tay và đợi xong, trả lượt chạy."""
    call("POST", f"/agents/settings/{code}/run", {})
    for _ in range(100):
        time.sleep(0.15)
        r = call("GET", f"/agents/runs?agent={code}")
        if r and r[0]["status"] != "running" and not agent(code)["running"]:
            return r[0]
    check(False, "agent chạy quá lâu")


def items(status="open", code=F):
    return call("GET", f"/agents/items?agent={code}&status={status}")


def box(**k):
    return {"name": "Hộp hoá đơn", "auth": "password", "host": "127.0.0.1", "port": 2143, "use_tls": False, "username": "hoadon@donvi.vn", "secret": "app-pass-1", "tenant_id": None, "client_id": None,
            "folder": "INBOX", "after_read": "keep", "move_to": None, "since": "2026-01-01", "is_active": True, **k}


if step == "run":
    srv = FakeImap(2143, "hoadon@donvi.vn", "app-pass-1"); srv.start()
    cid = call("POST", "/companies", {"code": "T307", "name": "Don vi thu agent lay hoa don", "tax_code": OUR, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    me = int(sql("select id from users where username = 'admin'"))

    # ---- Cấu hình
    a = agent()
    check(not a["configured"] and not a["enabled"], "mặc định: agent tắt")
    put(run_as=None, expect=400); put(run_as=me, minutes=1, expect=400); put(run_as=me, mode="auto", expect=400); put(run_as=999999, expect=400)
    call("POST", f"/agents/settings/{F}/run", {}, expect=400)
    put(run_as=me)
    check(agent()["enabled"] and agent()["run_as"] == me, "bật agent, người chịu quyền = mình")
    r = run()
    check(r["status"] == "error" and "Chưa khai hộp thư" in r["message"], "chưa khai hộp thư: báo lỗi rõ")

    # ---- Hộp thư
    call("POST", "/agents/mailboxes", box(secret=""), expect=400); call("POST", "/agents/mailboxes", box(after_read="move"), expect=400)
    call("POST", "/agents/mailboxes", box(auth="microsoft"), expect=400)
    bid = call("POST", "/agents/mailboxes", box(secret="sai"))["id"]
    check("không nhận đăng nhập" in call("POST", f"/agents/mailboxes/{bid}/test", {}, expect=400)["message"], "sai mật khẩu: thử kết nối báo rõ")
    check("nhập lại mật khẩu" in call("PUT", f"/agents/mailboxes/{bid}", box(secret="", host="127.0.0.2"), expect=400)["message"], "đổi máy chủ phải nhập lại mật khẩu")
    call("PUT", f"/agents/mailboxes/{bid}", box())
    m = call("GET", "/agents/mailboxes")[0]
    check(m["has_secret"] and "secret" not in m and "secret_enc" not in m and "app-pass-1" not in sql(f"select secret_enc from agent_mailboxes where id = {bid}"), "mật khẩu lưu mã hoá, không trả về")
    call("POST", "/agents/mailboxes", box(), expect=409)
    check("không có thư mục" in (call("PUT", f"/agents/mailboxes/{bid}", box(folder="KhongCo")) and call("POST", f"/agents/mailboxes/{bid}/test", {}, expect=400))["message"], "thư mục không có: báo rõ")
    call("PUT", f"/agents/mailboxes/{bid}", box())

    # ---- Thư các kiểu
    srv.add(mail("Hoa don 701", [("701.xml", inv("701")), ("701.pdf", PDF)]).as_bytes())
    srv.add(mail("Goi hoa don", [("goi.zip", zipped([("702.xml", inv("702")), ("702.pdf", PDF + b"2"), ("703.xml", inv("703")), ("doc.txt", "x")]))]).as_bytes())
    srv.add(mail("Fwd: hoa don 704", [("", mail("Hoa don 704", [("704.xml", inv("704"))]))]).as_bytes())
    srv.add(mail("Hóa đơn điện tử 705", html='<p>Hóa đơn: <a href="https://tracuu.ncc.vn/?ma=ABC&amp;k=1">tải</a> <img src="https://ncc.vn/logo.png"></p>', text="Hóa đơn điện tử, tra cứu tại https://tracuu.ncc.vn/?ma=ABC&k=1").as_bytes())
    srv.add(mail("Hoa don dich vu", [("hd.pdf", PDF + b"3")]).as_bytes())
    srv.add(mail("Hoa don cua don vi khac", [("x.xml", inv("706", buyer="0305550001"))]).as_bytes())
    srv.add(mail("Ban sao hoa don ban ra", [("y.xml", inv("1", buyer="0305550001", tax=OUR))]).as_bytes())
    srv.add(mail("Moi hop tuan sau", text="Hop luc 9h").as_bytes())
    srv.add(mail("Hoa don loi", [("z.xml", b"<HDon><DLHDon>")]).as_bytes())
    srv.add(mail("Hoa don 701 gui lai", [("701.xml", inv("701"))]).as_bytes())
    big = srv.add(mail("Hoa don rat lon", []).as_bytes()); srv.boxes["INBOX"][-1]["size"] = 60 * 1024 * 1024
    check(call("POST", f"/agents/mailboxes/{bid}/test", {})["messages"] == 11, "thử kết nối: đếm được 11 thư")
    r = run()
    check(r["status"] == "ok" and (r["found"], r["done"]) == (11, 4), f"đọc 11 thư, thêm 4 hoá đơn ({r['message']})")
    inbox = {x["invoice_no"]: x for x in call("GET", "/input-invoices?from=2026-01-01&to=2026-12-31")}
    check(sorted(inbox) == ["701", "702", "703", "704"] and all(x["source"] == "email" for x in inbox.values()), "hộp có 701–704 (tệp rời, ZIP, thư chuyển tiếp); không có hoá đơn của đơn vị khác, hoá đơn bán ra")
    check((inbox["701"]["files"], inbox["702"]["files"], inbox["703"]["files"]) == (1, 1, 0), "PDF ghép đúng hoá đơn")
    fid = call("GET", f"/input-invoices/{inbox['701']['id']}/files")[0]["id"]
    check(call("GET", f"/input-invoices/files/{fid}", raw=True) == PDF, "tải được bản PDF")
    ms = {x["subject"]: x for x in call("GET", "/agents/mails")}
    check({k: v["status"] for k, v in ms.items()} == {"Hoa don 701": "invoice", "Goi hoa don": "invoice", "Fwd: hoa don 704": "invoice", "Hóa đơn điện tử 705": "link", "Hoa don dich vu": "pdf_only",
          "Hoa don cua don vi khac": "other", "Ban sao hoa don ban ra": "other", "Moi hop tuan sau": "other", "Hoa don loi": "error", "Hoa don 701 gui lai": "duplicate", "Hoa don rat lon": "error"}, f"phân loại thư ({ {k: v['status'] for k, v in ms.items()} })")
    check(ms["Hóa đơn điện tử 705"]["links"] == ["https://tracuu.ncc.vn/?ma=ABC&k=1"], f"giữ đường dẫn, bỏ ảnh, bỏ trùng ({ms['Hóa đơn điện tử 705']['links']})")
    it = items()
    check(len(it) == 6 and any("chỉ có đường dẫn" in x["title"] for x in it) and any("chưa có tệp XML" in x["title"] for x in it) and any("không phải của đơn vị" in x["title"] for x in it)
          and any("quá lớn" in x["title"] for x in it), f"việc để lại cho người: {[x['title'] for x in it]}")
    check(all(not m["flags"] for m in srv.boxes["INBOX"]), "chế độ giữ nguyên: không đánh dấu đã đọc thư nào")

    # ---- Chạy lại: không đọc lại; đánh số lại thư: không trùng
    r = run()
    check(r["found"] == 0 and "Không có thư mới" in r["message"], "chạy lại: không có thư mới")
    srv.validity = 2000
    r = run()
    check(r["done"] == 0 and len(call("GET", "/agents/mails")) == 11 and len(items()) == 6, f"máy chủ đánh số lại thư: đọc lại, không sinh trùng ({r['message']})")

    # ---- Bỏ qua việc; việc bỏ qua không hiện lại
    call("POST", "/agents/items/dismiss", {"ids": [x["id"] for x in it if "không phải của đơn vị" in x["title"]], "note": "gửi nhầm"})
    call("POST", "/agents/items/dismiss", {"ids": []}, expect=400)
    srv.validity = 3000; run()
    check(len(items()) == 4 and len(items("dismissed")) == 2, "việc đã bỏ qua không hiện lại")
    call("POST", f"/agents/items/{items()[0]['id']}/approve", {"input": None}, expect=400)

    # ---- Sau khi đọc: chuyển thư có hoá đơn sang thư mục khác, thư khác giữ nguyên
    call("PUT", f"/agents/mailboxes/{bid}", box(after_read="move", move_to="DaDoc", secret=""))
    srv.add(mail("Hoa don 707", [("707.xml", inv("707"))]).as_bytes()); srv.add(mail("Thu thuong", text="abc").as_bytes())
    r = run()
    check(r["done"] == 1 and len(srv.boxes["DaDoc"]) == 1 and "\\Seen" in srv.boxes["DaDoc"][0]["flags"] and not srv.boxes["INBOX"][-1]["flags"], "thư có hoá đơn chuyển sang DaDoc, thư thường giữ nguyên")

    # ---- (LD05) Lỗi CSDL khi lưu PDF: không báo đã lấy được, không chuyển thư; lượt sau thử lại, không trùng
    sql("create or replace function t307_fail() returns trigger language plpgsql as $$ begin if new.file_name in ('708.pdf', '710.pdf') then raise exception 'loi thu nghiem'; end if; return new; end $$; "
        "drop trigger if exists t307_fail on input_invoice_files; create trigger t307_fail before insert on input_invoice_files for each row execute function t307_fail()")
    try:
        srv.add(mail("Hoa don 708", [("708.xml", inv("708")), ("708.pdf", PDF + b"8")]).as_bytes())
        srv.add(mail("Hoa don 709 710", [("709.xml", inv("709")), ("710.xml", inv("710")), ("710.pdf", PDF + b"10")]).as_bytes())
        r = run()
        nos = lambda: sorted(x["invoice_no"] for x in call("GET", "/input-invoices?from=2026-01-01&to=2026-12-31"))
        ms = {x["subject"]: x for x in call("GET", "/agents/mails")}
        check("708" not in nos() and "709" in nos() and "710" not in nos() and r["done"] == 1, f"chỉ đếm hoá đơn đã lưu được ({r['message']})")
        check(ms["Hoa don 708"]["status"] == "error" and ms["Hoa don 709 710"]["status"] == "error" and len(srv.boxes["DaDoc"]) == 1, f"thư lỗi, lỗi một phần: ghi lỗi, không chuyển thư ({ms['Hoa don 708']['status']}, {ms['Hoa don 709 710']['status']})")
        check(len([i for i in items() if "chưa lưu được" in i["title"].lower()]) == 2, "có việc chờ cho từng thư lỗi")
    finally:
        sql("drop trigger if exists t307_fail on input_invoice_files; drop function if exists t307_fail()")
    r = run()
    check(all(nos().count(k) == 1 for k in ("708", "709", "710")) and r["done"] == 2 and len(srv.boxes["DaDoc"]) == 3, f"lượt sau thử lại: đủ ba hoá đơn, không trùng, chuyển thư ({r['message']})")
    check(not [i for i in items() if "chưa lưu được" in i["title"].lower()], "việc tự đóng")

    # ---- Hoá đơn đã ghi sổ chưa có tệp
    ncc = call("POST", "/partners", {"code": "NCCB", "name": "Nha cung cap B", "tax_code": "0108888888", "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    it1 = call("POST", "/items", {"unit": "Cái", "item_type": "service", "vat_rate": 10, "is_active": True, "cost_method": "average", "code": "DV1", "name": "Dich vu"})["id"]
    day = sql("select to_char((now() at time zone 'Asia/Ho_Chi_Minh')::date - 3, 'YYYY-MM-DD')")
    call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_no": None, "voucher_date": day, "posting_date": day, "partner_id": ncc, "partner_name": None, "partner_address": None, "contact_person": None, "description": "dv",
                            "header_account": "331", "invoice_series": "C26TBB", "invoice_no": "88", "invoice_date": day, "invoice_template": None, "bank_account_id": None, "attachments_count": 0, "post": True,
                            "lines": [{"item_id": it1, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": 1, "unit_price": 500000, "discount_rate": None, "discount_amount": None, "vat_rate": 10,
                                       "account": "6427", "job_id": None, "source_line_id": None}]})
    run()
    x = next(i for i in items() if i["kind"] == "missing")
    check(float(x["amount"]) == 550000 and "88" in x["detail"] and "Nha cung cap B" in x["detail"], f"báo hoá đơn đã ghi sổ chưa có tệp ({x['title']})")
    srv.add(mail("Hoa don 88", [("88.xml", xml("88", day, "0108888888", "Nha cung cap B", [("DV1", 1, 500000, 10)], series="C26TBB", buyer=OUR).encode())]).as_bytes())
    run()
    check(not [i for i in items() if i["kind"] == "missing"], "nhận đủ tệp: việc tự đóng")

    # ---- Lịch: đến hạn thì tác vụ nền chạy
    n = len(call("GET", f"/agents/runs?agent={F}"))
    sql(f"update agent_settings set next_run_at = now() - interval '1 minute' where company_id = {cid}")
    call("POST", "/admin/ops/jobs/agents/run", {}, expect=(200, 202, 204))
    for _ in range(60):
        time.sleep(0.3)
        rs = call("GET", f"/agents/runs?agent={F}")
        if len(rs) > n and rs[0]["status"] != "running":
            break
    check(len(rs) == n + 1 and rs[0]["trigger"] == "schedule", "đến hạn: tác vụ nền chạy agent")

    # ---- Quyền
    role = call("POST", "/roles", {"code": "T307R", "name": "Ke toan 307", "permissions": ["voucher.view", "voucher.edit", "ai.use", "ai.agent", "ai.admin"]})["id"]
    st["role"] = role; save()
    u = call("POST", "/users", {"must_change_password": False, "username": "t307u", "full_name": "Ke toan 307", "password": "Abc@12345x", "email": None, "role_id": role, "is_admin": False, "is_active": True, "company_ids": [cid]})
    uid = int(sql("select id from users where username = 't307u'")); st["uid"] = uid; save()
    sql(f"update users set must_change_password = false where id = {uid}")
    adm = H["Authorization"]
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t307u", "password": "Abc@12345x"})["token"]
    put(run_as=me, expect=403); put(run_as=uid)
    check([x["id"] for x in call("GET", "/agents/users")] == [uid], "không phải quản trị hệ thống: chỉ chọn được chính mình")
    H["Authorization"] = adm
    sql(f"update roles set permissions = array['voucher.view','ai.admin'] where id = {role}")
    r = run()
    check(r["status"] == "stopped" and "thiếu quyền" in r["message"] and not agent()["enabled"], f"người chịu quyền mất quyền: agent tự tắt ({r['message']})")
    put(run_as=me)
    check(call("POST", "/agents/stop", {})["stopped"] == 1 and not agent()["enabled"], "Dừng tất cả: tắt agent")
    print("XONG", cid)
    if len(sys.argv) > 2:
        put(run_as=me); print("CID", cid, "— máy chủ thư giả đang chạy, Enter để tắt", flush=True); sys.stdin.readline()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from agent_items where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from input_invoices where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from user_companies where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("uid"):
        print(sql(f"delete from audit_log where user_id = {st['uid']}; delete from users where id = {st['uid']}"))
    if st.get("role"):
        print(sql(f"delete from roles where id = {st['role']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
