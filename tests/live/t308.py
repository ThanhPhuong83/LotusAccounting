import base64, hashlib, io, json, re, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (253): agent Kiểm tra, hạch toán hoá đơn mua — chữ ký số (ký thật bằng openssl), người mua, rủi ro, hoá đơn điều chỉnh, kỳ khoá; ghép mã, dịch vụ theo kỳ, đơn mua;
# mức chỉ gợi ý / lập nháp / tự ghi sổ; AI gợi ý (máy chủ AI giả trong tệp này, cổng 9556) chỉ để người duyệt; không lập lại nháp đã xoá.
# Chạy: python tests/live/t308.py run | clean (run ui: để lại việc chờ duyệt cho ui/erp-314-shot.js, giữ AI giả tới khi Enter).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state308.json")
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


from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from xml.sax.saxutils import escape
OUR, A = "0101112223", "invoice-post"
KEYS = {}
TMP = os.path.join(os.environ.get("TEMP", "."), "t308")
DS = "http://www.w3.org/2000/09/xmldsig#"
asked = []


def openssl(*a, data=None):
    r = subprocess.run(["C:/Program Files/Git/usr/bin/openssl.exe", *a], input=data, capture_output=True, env={**os.environ, "MSYS_NO_PATHCONV": "1", "OPENSSL_CONF": "C:/Program Files/Git/usr/ssl/openssl.cnf"})
    if r.returncode:
        raise RuntimeError(r.stderr.decode("utf-8", "replace"))
    return r.stdout


def key(tax):
    if tax not in KEYS:
        os.makedirs(TMP, exist_ok=True)
        k, c = f"{TMP}/{tax}.key", f"{TMP}/{tax}.crt"
        openssl("req", "-x509", "-newkey", "rsa:2048", "-nodes", "-keyout", k, "-out", c, "-days", "3650", "-subj", f"/CN=Cong ty {tax}/UID=MST:{tax}")
        KEYS[tax] = (k, "".join(open(c).read().split("-----")[2].split()))
    return KEYS[tax]


def inv(no, rows, date="2026-03-05", tax="0109999999", name="Nha cung cap A", buyer=OUR, series="1C26TAA", cqt=True, signer="own", extra="", tamper=False, currency="VND", unit="Cái", vat=None):
    """Hoá đơn dạng chuẩn tắc (C14N) để ký được bằng chuỗi; rows: (mã, tên, SL, giá, thuế suất)."""
    net = sum(q * p for _, _, q, p, _ in rows); vat = sum(round(q * p * (r or 0) / 100) for _, _, q, p, r in rows) if vat is None else vat
    ls = "".join(f"<HHDVu><TChat>1</TChat><STT>{i}</STT><MHHDVu>{escape(c)}</MHHDVu><THHDVu>{escape(n)}</THHDVu><DVTinh>{unit}</DVTinh><SLuong>{q}</SLuong><DGia>{p}</DGia><STCKhau>0</STCKhau>"
                 f"<ThTien>{q * p}</ThTien><TSuat>{'KCT' if r is None else f'{r}%'}</TSuat></HHDVu>" for i, (c, n, q, p, r) in enumerate(rows, 1))
    dl = (f'<DLHDon Id="data"><TTChung><KHMSHDon>1</KHMSHDon><KHHDon>{series[1:] if series[0] == "1" else series}</KHHDon><SHDon>{no}</SHDon><NLap>{date}</NLap><DVTTe>{currency}</DVTTe><TGia>1</TGia>{extra}</TTChung>'
          f"<NDHDon><NBan><Ten>{name}</Ten><MST>{tax}</MST><DChi>Ha Noi</DChi></NBan><NMua><Ten>Don vi</Ten><MST>{buyer}</MST></NMua><DSHHDVu>{ls}</DSHHDVu><TToan><TgTCThue>{net}</TgTCThue>"
          f"<TgTThue>{vat}</TgTThue><TgTTTBSo>{net + vat}</TgTTTBSo></TToan></NDHDon></DLHDon>")
    sig = ""
    if signer:
        k, crt = key(tax if signer == "own" else signer)
        dg = base64.b64encode(hashlib.sha256(dl.encode()).digest()).decode()
        si = (f'<SignedInfo xmlns="{DS}"><CanonicalizationMethod Algorithm="http://www.w3.org/TR/2001/REC-xml-c14n-20010315"></CanonicalizationMethod><SignatureMethod Algorithm="http://www.w3.org/2001/04/xmldsig-more#rsa-sha256">'
              f'</SignatureMethod><Reference URI="#data"><DigestMethod Algorithm="http://www.w3.org/2001/04/xmlenc#sha256"></DigestMethod><DigestValue>{dg}</DigestValue></Reference></SignedInfo>')
        sv = base64.b64encode(openssl("dgst", "-sha256", "-sign", k, data=si.encode())).decode()
        sig = f'<DSCKS><NBan><Signature xmlns="{DS}">{si}<SignatureValue>{sv}</SignatureValue><KeyInfo><X509Data><X509Certificate>{crt}</X509Certificate></X509Data></KeyInfo></Signature></NBan></DSCKS>'
    if tamper:
        dl = dl.replace(f"<SHDon>{no}</SHDon>", f"<SHDon>{no}</SHDon><KHMSHDon2>x</KHMSHDon2>")
    return f'<?xml version="1.0" encoding="UTF-8"?><HDon>{dl}{"<MCCQT>00ABC</MCCQT>" if cqt else ""}{sig}</HDon>'


def up(*xs):
    b = uuid.uuid4().hex
    data = b"".join((f"--{b}\r\nContent-Disposition: form-data; name=\"files\"; filename=\"h{i}.xml\"\r\nContent-Type: text/xml\r\n\r\n").encode() + x.encode() + b"\r\n" for i, x in enumerate(xs)) + f"--{b}--\r\n".encode()
    req = urllib.request.Request(B + "/input-invoices/upload", method="POST", headers={**H, "Content-Type": f"multipart/form-data; boundary={b}"}, data=data)
    r = json.loads(urllib.request.urlopen(req).read())["results"]
    check(all(x["ok"] and x["added"] for x in r), f"tải {len(xs)} hoá đơn vào hộp {[x['message'] for x in r if not x['ok']]}")


def put(mode="draft", enabled=True, expect=200, **cfg):
    return call("PUT", f"/agents/settings/{A}", {"enabled": enabled, "mode": mode, "run_as": st["me"], "interval_minutes": 60, "config": {"since": "2026-03-01", **cfg}}, expect=expect)


def run():
    call("POST", f"/agents/settings/{A}/run", {})
    for _ in range(200):
        time.sleep(0.15)
        r = call("GET", f"/agents/runs?agent={A}")
        if r and r[0]["status"] != "running" and not next(x for x in call("GET", "/agents")["agents"] if x["code"] == A)["running"]:
            return r[0]
    check(False, "agent chạy quá lâu")


def items(status="open"):
    return {(m.group(1) if (m := re.search(r"-(\d+)[,:]", i["title"])) else i["title"]): i for i in call("GET", f"/agents/items?agent={A}&status={status}")}


def it(no, status="open"):
    return items(status).get(no)


def approve(no, expect=200, **inp):
    return call("POST", f"/agents/items/{it(no)['id']}/approve", {"input": inp or None}, expect=expect)


def v(no):
    """status|số dòng|order_line có không|tệp đính kèm của hoá đơn mua theo số hoá đơn."""
    return sql(f"select v.status || '|' || count(t.id) || '|' || count(t.order_line_id) || '|' || (select count(*) from attachments a where a.voucher_id = v.id) from vouchers v join trade_lines t on t.voucher_id = v.id "
               f"where v.company_id = {st['cid']} and v.voucher_type = 'MH' and v.invoice_no = '{no}' group by v.id, v.status")


def item(c, name, **kw):
    return call("POST", "/items", {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "code": c, "name": name, **kw})["id"]


class Ai(BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def do_POST(self):
        req = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        text = req["messages"][-1]["content"]
        text = text if isinstance(text, str) else " ".join(x.get("text", "") for x in text)
        asked.append(text)
        d = json.loads(text)
        out = []
        for l in d.get("lines", []):
            if "vận chuyển" in l["name"]:
                out.append({"stt": l["stt"], "item_code": None, "kind": "service", "account": "6427", "reason": "Cước vận chuyển dùng ngay"})
            elif "bịa" in l["name"]:
                out.append({"stt": l["stt"], "item_code": "MA-BIA", "kind": "service", "account": "9999", "reason": "x"})
            else:
                c = next((x for x in l["candidates"]), None)
                out.append({"stt": l["stt"], "item_code": c and c["code"], "kind": None, "account": None, "reason": "Cùng loại bàn"})
        body = json.dumps({"choices": [{"message": {"role": "assistant", "content": "Kết quả: " + json.dumps({"lines": out}, ensure_ascii=False)}, "finish_reason": "stop"}], "usage": {"prompt_tokens": 80, "completion_tokens": 15}}).encode()
        self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(body))); self.end_headers(); self.wfile.write(body)


if step == "run":
    threading.Thread(target=ThreadingHTTPServer(("127.0.0.1", 9556), Ai).serve_forever, daemon=True).start()
    cid = call("POST", "/companies", {"code": "T308", "name": "Don vi thu agent hach toan", "tax_code": OUR, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
    H["X-Company-Id"] = str(cid)
    a = item("BAN01", "Bàn gỗ 1m2"); item("GHE01", "Ghế xoay"); dien = item("DIEN", "Tiền điện", item_type="service", expense_account="6427")
    ncc = call("POST", "/partners", {"code": "NCCA", "name": "Nha cung cap A", "tax_code": "0109999999", "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    G = ("BAN01", "Bàn gỗ 1m2", 2, 100000, 10)
    put(new_supplier="x", expect=400); put(min_history=0, expect=400)

    # ---- Các hoá đơn phải chặn
    sql(f"insert into risky_taxpayers(company_id, tax_code, name, risk_kind, effective_date, is_active) values ({cid}, '0107777777', 'Rui ro', 'high_risk', '2026-01-01', true)")
    up(inv("1", [G], tamper=True), inv("2", [G], tax="0107777777"), inv("3", [G], extra="<TTHDLQuan><TCHDon>2</TCHDon></TTHDLQuan>"), inv("4", [G], buyer="0305550001"),
       inv("5", [(G[0], G[1], 1, 100000, 7)]), inv("6", [G], date="2027-03-05"))
    put("draft")
    r = run()
    want = {"1": "đã bị sửa sau khi ký", "2": "danh sách rủi ro", "3": "điều chỉnh", "4": "không phải đơn vị", "5": "thuế suất"}
    xs = items()
    check(all(xs[k]["kind"] == "blocked" and xs[k]["level"] == "high" and t in xs[k]["detail"] for k, t in want.items()), f"chặn đúng lý do: { {k: x['detail'][:70] for k, x in xs.items()} }")
    check("6" not in xs and int(sql(f"select count(*) from vouchers where company_id = {cid}")) == 0, "hoá đơn ngày tương lai chưa tới lượt; không lập chứng từ nào")

    # ---- Lập nháp
    up(inv("11", [G]), inv("12", [G], signer=None), inv("13", [G], signer="0301234567"), inv("14", [G], tax="0108888888", name="Nha cung cap moi"), inv("15", [("X9", "Tủ sắt", 1, 500000, 10)]))
    r = run()
    xs = items()
    check(v("11") == "draft|1|0|1" and xs["11"]["kind"] == "review" and xs["11"]["level"] == "info", f"đủ thông tin: lập nháp kèm tệp XML ({v('11')}, {xs['11']['detail']})")
    check(v("12") == "draft|1|0|1" and "không có chữ ký số" in xs["12"]["detail"] and xs["12"]["level"] == "warn", "không có chữ ký: vẫn lập nháp, có cảnh báo")
    check("không ghi mã số thuế người bán" in xs["13"]["detail"], "chứng thư của đơn vị khác: cảnh báo")
    check(xs["14"]["kind"] == "post" and "Nhà cung cấp mới" in xs["14"]["detail"] and v("14") == "" and xs["15"]["kind"] == "post" and "1 dòng chưa có mã hàng" in xs["15"]["detail"], "nhà cung cấp mới, thiếu mã: chờ người")
    check("lập nháp 3" in r["message"] and r["done"] == 3, r["message"])
    n = run()
    check(n["found"] == 7 and int(sql(f"select count(*) from vouchers where company_id = {cid}")) == 3, "chạy lại: không lập trùng")

    # ---- Duyệt: ghi sổ nháp; lập với nhà cung cấp mới
    call("POST", f"/agents/items/{xs['11']['id']}/approve", {"input": None})
    check(v("11").startswith("posted") and it("11") is None and it("11", "done")["voucher_no"], "duyệt nháp: ghi sổ")
    r = approve("14", post=True)
    check(v("14").startswith("posted") and sql(f"select count(*) from partners where company_id = {cid} and tax_code = '0108888888'") == "1", f"duyệt: thêm nhà cung cấp, ghi sổ ({r['result']})")
    e = approve("15", expect=400)
    check("chưa có mã hàng" in e["message"] and it("15"), "còn thiếu mã: không lập, việc vẫn chờ")
    approve("15", lines=[{"stt": 1, "item_id": None, "new_type": "goods", "expense_account": None}])
    check(v("15") == "draft|1|0|1" and sql(f"select count(*) from items where company_id = {cid} and code = 'X9'") == "1", "duyệt, chọn tạo hàng hoá: lập nháp")

    # ---- Nháp bị xoá: không lập lại; ghi sổ ở màn khác: việc tự đóng
    vid = sql(f"select id from vouchers where company_id = {cid} and invoice_no = '12'"); call("DELETE", f"/trade-vouchers/{vid}")
    vid = sql(f"select id from vouchers where company_id = {cid} and invoice_no = '13'"); call("POST", f"/trade-vouchers/{vid}/post", {}, expect=(200, 204))
    run()
    check(v("12") == "" and it("12", "dismissed") and it("13", "done"), "xoá nháp: không lập lại; ghi sổ ở màn hoá đơn: việc tự đóng")

    # ---- Tỷ lệ giữ nguyên (261): 11, 13, 14 đã ghi sổ; 12 đã xoá; 15 còn nháp
    def ql(): return next(q for q in call("GET", "/agents/quality")["agents"] if q["agent"] == A)
    q = ql(); check((q["total"], q["kept"], q["edited"], q["deleted"], q["pending"], float(q["kept_pct"])) == (5, 3, 0, 1, 1, 75.0) and q["docs"][0]["voucher_id"] is None, f"giữ nguyên 3, xoá 1, chờ 1: 75% ({q})")
    v15 = int(sql(f"select id from vouchers where company_id = {cid} and invoice_no = '15'"))
    def resave(head=None, line=None):
        d = call("GET", f"/trade-vouchers/{v15}"); h, l = d["header"], d["lines"][0]
        b = {k: h.get(k) for k in ("voucher_type", "voucher_no", "voucher_date", "posting_date", "partner_id", "partner_name", "partner_address", "contact_person", "header_account", "invoice_series", "invoice_no", "invoice_date", "due_date", "order_id", "currency", "exchange_rate")}
        call("PUT", f"/trade-vouchers/{v15}", {**b, "description": "Da xem lai", "attachments_count": 1, "post": False, "lines": [{**{k: l.get(k) for k in ("item_id", "warehouse_id", "quantity", "unit_price", "vat_rate", "account")}, "description": "ghi chu", **(line or {})}], **(head or {})})
    resave(); q = ql(); check((q["edited"], q["pending"]) == (0, 1), f"lưu lại, chỉ đổi diễn giải: không tính là phải sửa ({q['docs']})")
    resave(line={"unit_price": 510000}); q = ql(); e15 = next(x for x in q["docs"] if x["state"] == "edited")
    check((q["kept"], q["edited"], q["deleted"], q["pending"], float(q["kept_pct"])) == (3, 1, 1, 0, 60.0) and e15["fields"] == ["Đơn giá"] and e15["voucher_id"] == v15 and q["fields"][0] == {"name": "Đơn giá", "count": 1}, f"sửa đơn giá: phải sửa, 60% ({q['docs']})")
    call("GET", "/agents/quality?days=0", expect=400)

    # ---- Dịch vụ đổi tên theo kỳ; đơn mua
    up(inv("21", [("", "Tiền điện tháng 2/2026", 1, 900000, 8)]))
    run()
    approve("21", post=True, lines=[{"stt": 1, "item_id": dien, "new_type": None, "expense_account": None}])
    po = call("POST", "/orders", {"kind": "PO", "order_no": None, "order_date": "2026-03-01", "delivery_date": None, "partner_id": ncc, "description": "mua ban", "valid_until": None,
                                  "lines": [{"item_id": a, "description": None, "quantity": 5, "unit_price": 100000, "discount_rate": None, "vat_rate": 10}]})["id"]
    up(inv("22", [("", "Tiền điện tháng 3 năm 2026", 1, 950000, 8)]), inv("23", [G]))
    run()
    check(sql(f"select i.code from vouchers v join trade_lines t on t.voucher_id = v.id join items i on i.id = t.item_id where v.company_id = {cid} and v.invoice_no = '22'") == "DIEN", "tiền điện tháng sau: tự nhận dịch vụ đã ghép")
    check(v("23") == "draft|1|1|1", f"ghép dòng đơn mua đang mở ({v('23')})")

    # ---- Tự ghi sổ khi đủ điều kiện
    put("auto", max_amount=1500000, min_history=3, require_order=True)
    check(int(sql(f"select count(*) from vouchers where company_id = {cid} and status = 'posted' and partner_id = {ncc}")) == 3, "người bán đã có 3 hoá đơn ghi sổ")
    up(inv("31", [G]), inv("32", [(G[0], G[1], 9, 100000, 10)]), inv("33", [(G[0], G[1], 1, 2000000, 10)]), inv("34", [G], signer=None), inv("35", [("", "Tiền điện tháng 4 năm 2026", 1, 970000, 8)]))
    r = run()
    xs = items()
    check(v("31") == "posted|1|1|1" and it("31", "done")["kind"] == "posted", f"khớp đơn mua, dưới mức tiền: tự ghi sổ ({r['message']})")
    check(v("35").startswith("posted"), "dịch vụ quen: tự ghi sổ")
    check(v("32").startswith("draft") and "chưa khớp đơn mua" in xs["32"]["detail"], "vượt số lượng đơn mua: chỉ lập nháp, nêu lý do")
    check(v("33").startswith("draft") and "vượt mức" in xs["33"]["detail"] and v("34").startswith("draft") and "có điểm cần xem" in xs["34"]["detail"], "vượt mức tiền, không chữ ký: chỉ lập nháp")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and created_by is distinct from {st['me']}") == "0", "chứng từ ghi tên người chịu quyền")

    # ---- (LD01) Thuế tính lại theo dòng khác hoá đơn, vượt mức tiền: không tự ghi sổ
    put("auto", max_amount=5000000, min_history=3, require_order=False)
    up(inv("36", [(G[0], G[1], 2, 2300000, 10)], vat=368000)); run()
    check(v("36").startswith("draft") and "thuế" in (it("36") or {"detail": ""})["detail"].lower(), f"hoá đơn ghi thuế 368.000, dòng 10% ra 460.000 (tổng 5.060.000 > mức 5.000.000): chỉ lập nháp, nêu lý do ({v('36')})")
    put("auto", max_amount=220000, min_history=3, require_order=False); up(inv("37", [G])); run(); check(v("37").startswith("posted"), "đúng mức tiền: tự ghi sổ")
    put("auto", max_amount=219999, min_history=3, require_order=False); up(inv("38", [G])); run(); check(v("38").startswith("draft"), "vượt mức 1 đồng: lập nháp")

    # ---- (LD03) Đơn vị tính trên hoá đơn khác đơn vị kho
    chai = item("CHAI", "Nước chai", unit="Chai"); call("PUT", f"/items/{chai}/units", {"units": [{"unit": "Thùng", "factor": 24, "is_sale_default": False, "is_purchase_default": False, "barcode": None}]})
    call("POST", "/orders", {"kind": "PO", "order_no": None, "order_date": "2026-03-01", "delivery_date": None, "partner_id": ncc, "description": "mua chai", "valid_until": None,
                             "lines": [{"item_id": chai, "description": None, "quantity": 20, "unit_price": 10000, "discount_rate": None, "vat_rate": 10}]})
    put("draft"); C = ("CHAI", "Nước chai", 10, 240000, 10)
    up(inv("61", [C], unit="Thùng"), inv("62", [C], unit="Kiện")); run()
    ln = lambda no: sql(f"select t.quantity::int || '|' || t.amount::int || '|' || coalesce(t.uom, '-') || '|' || (t.order_line_id is not null) from trade_lines t join vouchers x on x.id = t.voucher_id where x.company_id = {cid} and x.invoice_no = '{no}'")
    check(ln("61") == "240|2400000|Thùng|false", f"10 thùng × 24: nhập 240 chai, giữ 2.400.000, không khớp đơn chỉ còn 20 chai ({ln('61')})")
    x = it("62"); check(x and "Kiện" in x["detail"] and x["level"] == "warn", f"chưa có hệ số Kiện → Chai: cảnh báo ({x and x['detail']})")
    sup = next(w["id"] for w in call("GET", "/warehouses") if w["is_active"])
    man = lambda no, unit, expect=200, **m: call("POST", "/purchase-xml/create", {"xml": inv(no, [C], unit=unit), "warehouse_id": sup, "header_account": "331", "post": True, "description": None, "lines": [{"stt": 1, "item_id": chai, "new_type": None, "expense_account": None, **m}]}, expect=expect)
    man("63", "Thùng"); check(ln("63").startswith("240|2400000|Thùng"), "nhập tay từ tệp: cũng quy đổi")
    e = man("64", "Kiện", expect=400); check("Kiện" in e["message"], f"nhập tay, ghi sổ khi chưa có hệ số: hỏi lại ({e['message']})")
    man("64", "Kiện", unit_factor=12); check(ln("64").startswith("120|2400000|Kiện") and sql(f"select count(*) from item_units where item_id = {chai} and factor = 12") == "1", "khai 1 Kiện = 12 Chai: quy đổi và nhớ cho lần sau")

    call("POST", "/sales-xml/create", {"xml": inv("5001", [("CHAI", "Nước chai", 2, 300000, 10)], tax=OUR, buyer="0301112224", unit="Thùng", date="2026-03-25"), "customer_id": None, "warehouse_id": sup, "header_account": "131", "post": True, "lines": [{"stt": 1, "item_id": chai}]})
    check(ln("5001").startswith("48|600000|Thùng") and sql(f"select sum(s.qty_out)::int from stock_entries s join vouchers x on x.id = s.voucher_id where x.company_id = {cid} and x.invoice_no = '5001'") == "48", f"hoá đơn bán từ tệp: 2 thùng xuất 48 chai ({ln('5001')})")

    # ---- (258) Đơn mua có kho nhận: hoá đơn khớp đơn nhập về kho đó, không theo kho mặc định
    k2 = call("POST", "/warehouses", {"code": "K2", "name": "Kho hai", "address": None, "is_active": True})["id"]; ghe = int(sql(f"select id from items where company_id = {cid} and code = 'GHE01'"))
    call("POST", "/orders", {"kind": "PO", "order_no": None, "order_date": "2026-03-01", "delivery_date": None, "partner_id": ncc, "description": "ghe", "valid_until": None,
                             "lines": [{"item_id": ghe, "description": None, "quantity": 4, "unit_price": 50000, "discount_rate": None, "vat_rate": 10, "warehouse_id": k2}]})
    put("draft", warehouse_id=sup); up(inv("68", [("GHE01", "Ghế xoay", 3, 50000, 10), G])); run()
    w = sql(f"select string_agg(t.warehouse_id::text, ',' order by t.line_no) from trade_lines t join vouchers x on x.id = t.voucher_id where x.company_id = {cid} and x.invoice_no = '68'")
    check(w == f"{k2},{sup}", f"dòng khớp đơn mua về kho của đơn, dòng khác về kho mặc định ({w})")
    sql(f"update warehouses set is_active = false where id = {k2}")      # các bước sau: đơn vị lại chỉ có một kho

    # ---- (LD06) Đổi khoảng ngày không đóng nhầm việc; 200 hoá đơn chờ không chặn hoá đơn mới
    up(inv("70", [("Z9", "Hàng lạ", 1, 1000, 10)])); run(); check(it("70"), "thiếu mã: có việc")
    put("draft", since=None); run(); check(it("70") is not None and it("70", "done") is None, "chuyển sang tháng sau (ngoài khoảng quét): việc chưa xử lý vẫn mở")
    put("draft"); run(); check(it("70"), "mở rộng lại khoảng ngày: việc vẫn còn")
    up(*[inv(str(2000 + k), [("Z9", "Hàng lạ", 1, 1000, 10)], date="2026-03-06", signer=None) for k in range(200)]); run()
    up(inv("901", [G], date="2026-03-20"), inv("902", [G], date="2026-03-06")); run()
    check(v("901").startswith("draft") and v("902").startswith("draft"), f"200 việc cũ còn mở: hoá đơn mới vẫn được xét ({v('901')}, {v('902')})")
    n = sql(f"select count(*) from vouchers where company_id = {cid}"); run(); check(sql(f"select count(*) from vouchers where company_id = {cid}") == n, "chạy lại không lập trùng")
    sql(f"delete from input_invoices where company_id = {cid} and (invoice_no = '70' or (length(invoice_no) = 4 and invoice_no like '2%'))"); run()

    # ---- Kỳ khoá sổ
    sql(f"insert into fiscal_periods(company_id, year, month, is_locked) values ({cid}, 2026, 4, true) on conflict do nothing"); sql(f"update fiscal_periods set is_locked = true where company_id = {cid} and month = 4")
    up(inv("41", [G], date="2026-04-02")); run()
    check("đã khoá sổ" in it("41")["detail"], "kỳ đã khoá sổ: chặn")

    # ---- Chỉ gợi ý + AI
    r = put("suggest", use_ai=True); up(inv("51", [("BG", "Bàn gỗ loại 1m2", 1, 120000, 10), ("", "Cước vận chuyển nội thành", 1, 50000, 8), ("", "Dòng bịa đặt", 1, 1000, 8)]), inv("52", [G]))
    r = run()
    check("Không dùng được AI" in r["message"] and it("51")["kind"] == "post" and v("52") == "" and it("52")["kind"] == "post", f"chưa cấu hình AI: báo rõ, vẫn làm việc; mức chỉ gợi ý không lập gì ({r['message']})")
    call("PUT", f"/admin/ai/providers/{cid}", {"kind": "openai", "model": "gpt-x", "endpoint": "http://127.0.0.1:9556/v1/chat/completions", "api_key": "k", "effort": None, "max_output_tokens": 4000, "is_active": True, "clear_key": False}, expect=(200, 204))
    r = run()
    L = {l["stt"]: l for l in it("51")["payload"]["lines"]}
    check(L[1]["ai_item"].startswith("BAN01") and L[1]["item_id"] is None and L[1]["ai_reason"], f"AI gợi ý mã có thật, chưa tự dùng ({L[1]['ai_item']}: {L[1]['ai_reason']})")
    check((L[2]["ai_new"], L[2]["ai_account"]) == ("service", "6427") and (L[3]["ai_item"], L[3]["ai_account"]) == (None, None), "gợi ý tài khoản chi phí; mã và tài khoản AI bịa ra bị bỏ")
    k = len(asked); run()
    check(len(asked) == k == 1 and "0109999999" not in asked[0], f"chạy lại không hỏi AI lần nữa; không gửi mã số thuế ({k})")
    check(sql(f"select feature || '|' || status from ai_usage where company_id = {cid}") == "agent|ok", "có nhật ký dùng AI")
    if len(sys.argv) < 3:
        approve("51", post=False, lines=[{"stt": 1, "item_id": a, "new_type": None, "expense_account": None}, {"stt": 2, "item_id": None, "new_type": "service", "expense_account": "6427"}, {"stt": 3, "item_id": None, "new_type": "service", "expense_account": "6427"}])
        check(v("51") == "draft|3|0|1", f"duyệt theo gợi ý: lập nháp ({v('51')})")
        # Người dùng tự lập ở màn khác: việc tự đóng
        call("POST", f"/input-invoices/{it('52')['payload']['invoice_id']}/ignore", {"ignored": True, "note": "khong can"}); run()
        check(it("52") is None and it("52", "done"), "hoá đơn bị bỏ qua ở hộp: việc tự đóng")
    print("XONG", cid)
    if len(sys.argv) > 2:
        put("suggest"); up(inv("65", [C], unit="Bao")); run()
        open("C:/temp/uicheck/hd-bao.xml", "w", encoding="utf-8").write(inv("66", [C], unit="Bao"))
        print("CID", cid, "— AI giả đang chạy, Enter để tắt", flush=True); sys.stdin.readline()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_providers where company_id = {cid}; delete from ai_usage where company_id = {cid}; delete from agent_items where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  f"delete from input_invoices where company_id = {cid}; delete from purchase_xml_maps where company_id = {cid}; delete from risky_taxpayers where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from attachment_staging where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
