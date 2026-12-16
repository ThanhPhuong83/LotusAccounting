import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live 246: hoá đơn mua từ tệp XML có mã hàng chưa có trong danh mục — lưu vào danh sách chờ, không lập / ghi sổ được; thêm mã, sửa mã, sửa bảng ghép mã
# thì hoá đơn chờ tự cập nhật; đủ mã mới lập và ghi sổ. Chạy: python -I tests/live/t301.py run | clean. Giao diện: ui/erp-308-shot.js sau run.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state301.json")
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


def rule(kind, auto, skip):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']} and name = 'R{kind}'")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": f"R{kind}", "doc_kind": "voucher", "doc_types": [kind], "min_amount": 0, "is_active": True,
                                     "note": None, "auto_post": True, "auto_submit": auto, "skip_submitter": skip, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


def batch(files):
    boundary = uuid.uuid4().hex
    data = b""
    for n, t, ct in files:
        data += (f"--{boundary}\r\nContent-Disposition: form-data; name=\"files\"; filename=\"{n}\"\r\nContent-Type: {ct}\r\n\r\n").encode() + t + b"\r\n"
    data += f"--{boundary}--\r\n".encode()
    req = urllib.request.Request(B + "/purchase-xml/parse-batch", method="POST", headers={**H, "Content-Type": f"multipart/form-data; boundary={boundary}"}, data=data)
    with urllib.request.urlopen(req) as r:
        return json.loads(r.read())


def create(x=None, lines=None, parked=None, post=True, expect=200, tokens=None):
    return call("POST", "/purchase-xml/create", {"xml": x or "", "parked_id": parked, "warehouse_id": st["wh"], "header_account": "331", "post": post, "description": None,
                                                 "lines": lines or [], "attachment_tokens": tokens}, expect=expect)


def park(x, lines=None, expect=200, tokens=None):
    return call("POST", "/purchase-xml/parked", {"xml": x, "warehouse_id": st["wh"], "header_account": "331", "lines": lines or [], "attachment_tokens": tokens}, expect=expect)


def parked(no=None):
    rows = call("GET", "/purchase-xml/parked")
    return rows if no is None else next((r for r in rows if r["data"]["invoice"]["number"] == no), None)


def got(no):
    """Mã hàng đang ghép cho từng dòng của hoá đơn chờ."""
    return [l["item_code"] for l in parked(no)["data"]["lines"]]


def by(no):
    return [l["matched_by"] for l in parked(no)["data"]["lines"]]


def ready(no):
    """Dòng gửi khi lập: theo mã đang ghép."""
    r = parked(no)
    return r["id"], [{"stt": l["stt"], "item_id": l["item_id"]} for l in r["data"]["lines"]]


def count(t):
    return int(sql(f"select count(*) from {t} where company_id = {st['cid']}"))


def todo(key="purchase-parked"):
    return next((i for i in call("GET", "/todo")["items"] if i["key"] == key), None)


if step == "run":
    cid = call("POST", "/companies", {"code": "T301", "name": "Don vi thu hoa don cho ma hang", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}

    def item(code, name=None, **kw):
        return call("POST", "/items", {**base, "code": code, "name": name or f"Hang {code}", **kw})["id"]

    def buy(no, rows, date="2026-03-05", tax="0109999999"):
        return xml(no, date, tax, "Nha cung cap A", rows, series="C26TAA")

    a = item("A1")

    # ---- Thiếu mã: không lập chứng từ, không tự tạo mặt hàng
    x1 = buy("501", [("A1", 10, 10_000, 10), ("B1", 5, 20_000, 10), ("C1", 2, 30_000, 8)])
    e = create(x1, [{"stt": 1, "item_id": a}, {"stt": 2, "item_id": None}], expect=400)
    check("2 dòng chưa có mã hàng" in e["message"] and "dòng 2 (Hang B1)" in e["message"] and count("items") == 1 and count("vouchers") == 0, f"thiếu mã → báo dòng, không tạo gì ({e['message']})")
    b = batch([("501.xml", x1.encode(), "text/xml"), ("501.pdf", b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF", "application/pdf")])["invoices"][0]
    toks = [f["token"] for f in b["attachments"]]
    check(len(toks) == 2 and [l["item_code"] for l in b["data"]["lines"]] == ["A1", None, None] and b["data"]["parked_id"] is None, "đọc tệp: A1 ghép theo mã, B1 C1 chưa có mã")

    # ---- Lưu chờ
    pid = park(x1, tokens=toks)["id"]
    r = parked("501")
    check(count("vouchers") == 0 and count("stock_entries") == 0 and count("items") == 1 and len(r["attachments"]) == 2, "lưu chờ: chưa có chứng từ, chưa vào kho, giữ 2 tệp")
    check(got("501") == ["A1", None, None] and count("input_invoices") == 1, "danh sách chờ: còn 2 dòng thiếu mã; có trong hộp hoá đơn đầu vào")
    box = call("GET", "/input-invoices?from=2026-01-01&to=2026-12-31")[0]
    check(box["parked"] and box["status"] == "missing", "hộp hoá đơn đầu vào: đánh dấu chờ mã hàng")
    check("danh sách Chờ" in park(x1, expect=409)["message"], "lưu chờ lần hai → báo đang chờ")
    check("danh sách Chờ" in create(x1, [{"stt": i, "item_id": a} for i in (1, 2, 3)], expect=409)["message"], "lập thẳng hoá đơn đang chờ → chặn")
    check(batch([("501.xml", x1.encode(), "text/xml")])["invoices"][0]["data"]["parked_id"] == pid, "đọc lại tệp: báo đang ở danh sách chờ")
    t = todo()
    check(t and t["count"] == 1 and t["route"] == "purchase/xml-import", "việc cần làm: 1 hoá đơn chờ mã hàng")
    chk = [i for i in call("GET", "/periods/2026/3/close-check")["items"] if i["key"] == "purchase-parked"]
    check(len(chk) == 1 and chk[0]["severity"] == "high", "kiểm tra khoá sổ tháng 3: báo hoá đơn chờ")
    check(not [i for i in call("GET", "/periods/2026/4/close-check")["items"] if i["key"] == "purchase-parked"], "tháng 4 không có")
    sql(f"update attachment_staging set created_at = now() - interval '3 days' where company_id = {cid}")
    batch([("x.xml", buy("599", [("A1", 1, 1000, 10)]).encode(), "text/xml")])
    check(len(parked("501")["attachments"]) == 2, "tệp của hoá đơn chờ không bị dọn sau 1 ngày")

    # ---- Thêm mã ở danh mục: hoá đơn chờ tự cập nhật
    i2, lines = ready("501")
    check("2 dòng chưa có mã hàng" in create(None, lines, parked=pid, expect=400)["message"], "còn thiếu mã → không ghi sổ được")
    bid = item("B1", "Banh mi")
    check(got("501") == ["A1", "B1", None] and by("501")[1] == "code", "thêm B1 (mã trùng hoá đơn) → dòng 2 tự ghép")
    c = item("KHAC", "Ten khac")
    check(got("501")[2] is None, "mặt hàng mã, tên khác hẳn → dòng 3 vẫn chờ")
    it = next(x for x in call("GET", "/items") if x["id"] == c)
    call("PUT", f"/items/{c}", {**it, "code": "C1"})
    check(got("501") == ["A1", "B1", "C1"], "sửa mã mặt hàng thành C1 → dòng 3 tự ghép")
    it = next(x for x in call("GET", "/items") if x["id"] == c)
    call("PUT", f"/items/{c}", {**it, "is_active": False})
    check(got("501")[2] is None, "ngừng dùng mặt hàng → dòng 3 lại chờ")
    call("PUT", f"/items/{c}", {**it, "is_active": True})

    # ---- Chọn mã tay: nhớ theo người bán, mọi hoá đơn chờ cùng tên cập nhật; sửa bảng ghép mã
    park(buy("502", [("XX", 3, 5_000, 10)]))
    park(buy("503", [("XX", 4, 5_000, 10), ("A1", 1, 10_000, 10)]))
    p2 = parked("502")["id"]
    body = lambda lines: {"warehouse_id": st["wh"], "header_account": "331", "lines": lines}
    call("PUT", f"/purchase-xml/parked/{p2}", body([{"stt": 1, "item_id": bid}]))
    check(got("502") == ["B1"] and got("503") == ["B1", "A1"] and by("503")[0] == "remembered", "chọn B1 cho XX ở 502 → 503 cùng người bán cập nhật theo")
    m = next(x for x in call("GET", "/purchase-xml/maps") if x["line_name"] == "Hang XX")
    check(m["item_code"] == "B1" and m["seller_tax_code"] == "0109999999", "bảng ghép mã có dòng Hang XX → B1")
    call("PUT", "/purchase-xml/maps", {"seller_tax_code": m["seller_tax_code"], "line_key": m["line_key"], "item_id": c})
    check(got("502") == ["C1"] and got("503") == ["C1", "A1"], "sửa bảng ghép mã XX → C1: cả hai hoá đơn chờ cập nhật")
    call("DELETE", f"/purchase-xml/maps?seller={m['seller_tax_code']}&key={urllib.request.quote(m['line_key'])}")
    check(got("502") == [None] and got("503") == [None, "A1"], "bỏ ghép → lại thiếu mã")
    call("PUT", f"/purchase-xml/parked/{p2}", body([{"stt": 1, "item_id": 999999999}]), expect=400)
    call("PUT", f"/purchase-xml/parked/{parked('503')['id']}", body([{"stt": 2, "item_id": 0}]))
    check(got("503") == [None, None] and parked("503")["data"]["lines"][1]["cleared"], "bỏ mã tự ghép của một dòng → dòng đó chờ")
    call("PUT", f"/purchase-xml/parked/{parked('503')['id']}", body([]))

    # ---- Hai mặt hàng trùng tên: không tự chọn
    item("T1", "Trung ten"); item("T2", "Trùng tên")
    r = call("POST", "/purchase-xml/match", {"invoices": [{"seller_tax_code": "0109999999", "lines": [{"stt": 1, "code": None, "name": "TRUNG TEN"}, {"stt": 2, "code": "a1", "name": "?"}]}]})[0]
    check(r[0]["item_id"] is None and r[1]["item_code"] == "A1", "trùng tên → chờ chọn; mã không phân biệt hoa thường")

    # ---- Đủ mã: lập, ghi sổ
    i1, lines = ready("501")
    v = create(None, lines, parked=i1)
    check(sql(f"select status from vouchers where id = {v['voucher_id']}") == "posted" and v["attachments_added"] == 2 and parked("501") is None, "đủ mã → lập, ghi sổ, đính kèm 2 tệp, ra khỏi danh sách chờ")
    check(sql(f"select string_agg(i.code||' '||t.quantity::float, ', ' order by t.line_no) from trade_lines t join items i on i.id = t.item_id where t.voucher_id = {v['voucher_id']}") == "A1 10, B1 5, C1 2",
          "chứng từ đúng mã hàng")
    check(count("items") == 5, "không tạo thêm mặt hàng")
    create(None, lines, parked=i1, expect=404)
    check("đã nhập" in park(x1, expect=409)["message"], "hoá đơn đã lập → không lưu chờ nữa")

    # ---- Chọn tạo mới theo hoá đơn; hai dòng cùng mã tên tạo một mặt hàng
    r = create(buy("504", [("N1", 1, 1_000, 10), ("N1", 2, 1_000, 10)]), [{"stt": 1, "item_id": None, "new_type": "goods"}, {"stt": 2, "item_id": None, "new_type": "goods"}])
    check(r["items_created"] == 1, "tạo mới theo hoá đơn: hai dòng cùng mã tên → một mặt hàng")
    x5 = buy("505", [("N2", 1, 1_000, 10)])
    park(x5, [{"stt": 1, "item_id": None, "new_type": "goods"}])
    r = parked("505")
    check(r["maps"][0]["new_type"] == "goods", "lựa chọn tạo mới được giữ ở hoá đơn chờ")
    call("DELETE", f"/purchase-xml/parked/{r['id']}")
    check(parked("505") is None and count("input_invoices") == 5, "xoá hoá đơn chờ: vẫn còn trong hộp hoá đơn đầu vào")

    # ---- Quy trình duyệt: đủ mã mới gửi duyệt
    rule("MH", True, False)
    i3 = parked("503")["id"]
    check("chưa có mã hàng" in create(None, ready("503")[1], parked=i3, expect=400)["message"], "thiếu mã → không gửi duyệt được")
    call("PUT", "/purchase-xml/maps", {"seller_tax_code": "0109999999", "name": "Hang XX", "item_id": bid})
    i3, lines = ready("503")
    v = create(None, lines, parked=i3)
    check(v["approval"]["status"] == "pending" and sql(f"select status from vouchers where id = {v['voucher_id']}") == "draft", "đủ mã → lưu nháp, gửi duyệt")
    sql(f"update approval_rules set is_active = false where company_id = {cid}")

    # ---- Số thứ tự dòng trùng nhau trên XML
    x6 = buy("506", [("A1", 1, 1_000, 10), ("B1", 1, 1_000, 10)]).replace("<STT>2</STT>", "<STT>1</STT>")
    check([l["stt"] for l in batch([("506.xml", x6.encode(), "text/xml")])["invoices"][0]["data"]["lines"]] == [1, 2], "XML trùng số thứ tự dòng → đánh lại")

    # ---- Đơn vị khác không thấy
    H["X-Company-Id"] = "1"
    check(not [r for r in parked() if r["data"]["invoice"]["seller_name"] == "Nha cung cap A"], "đơn vị khác không thấy hoá đơn chờ")
    H["X-Company-Id"] = str(cid)
    # Để lại cho kịch bản giao diện: 502 (đã đủ mã theo bảng ghép), 507 thiếu 2 mã.
    park(buy("507", [("U1", 2, 12_000, 10), ("U2", 3, 8_000, 8)], date="2026-03-09"))
    open(os.path.join(OUT, "308-a.xml"), "w", encoding="utf-8").write(buy("508", [("A1", 1, 10_000, 10), ("U1", 5, 12_000, 10)], date="2026-03-10"))
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from purchase_xml_parked where company_id = {cid}; "
                  f"delete from stock_entries where company_id = {cid}; delete from purchase_xml_maps where company_id = {cid}; delete from input_invoices where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
