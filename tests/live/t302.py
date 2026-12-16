import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live 247: nhập kho từ ảnh phiếu — đọc tại máy chủ (PDF có chữ, ảnh in, ảnh chụp nghiêng, phiếu giao hàng), soát, gợi ý mã, tạo chứng từ nháp kèm ảnh; đọc bằng AI
# (máy chủ AI giả) theo tuỳ chọn đơn vị. Cần Tesseract + vie.traineddata (Ocr__Tesseract, Ocr__Tessdata); không có thì bỏ qua phần nhận dạng chữ.
# Chạy: python tests/live/t302.py run | clean (không dùng -I: cần scan_samples.py cùng thư mục, Pillow). Giao diện: ui/erp-309-shot.js sau run.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state302.json")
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


sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import time
import scan_samples

IMG, AIP, AILOG = "C:/temp/uicheck/scan", 5398, "C:/temp/uicheck/fake_ai_302.jsonl"


def up(name, mode="local", expect=200):
    ext = name.rsplit(".", 1)[1]
    return call("POST", f"/receipt-scans/upload?mode={mode}", files=(name, open(f"{IMG}/{name}", "rb").read(), {"pdf": "application/pdf", "png": "image/png"}.get(ext, "image/jpeg")), expect=expect)


def scan(i):
    return next((r for r in call("GET", "/receipt-scans") if r["id"] == i), None)


def form(r, **kw):
    """Dữ liệu màn gửi lại: các ô trên form + mã đã chọn."""
    d = {k: v for k, v in r["data"].items() if k != "lines"}
    d["lines"] = [{k: l[k] for k in ("code", "name", "unit", "qty_doc", "quantity", "price", "amount", "lot_no", "expiry_date", "bin_id", "unsure")} | {"item_id": l["chosen"]} for l in r["data"]["lines"]]
    d.update(kw)
    return d


def nums(r):
    return [(float(l["quantity"] or 0), float(l["price"] or 0), float(l["amount"] or 0)) for l in r["data"]["lines"]]


def settings(**kw):
    s = call("GET", "/system/settings")
    call("PUT", "/system/settings", {**s, **kw})


if step == "run":
    scan_samples.make(IMG)
    cid = call("POST", "/companies", {"code": "T302", "name": "Don vi thu doc anh phieu", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    ban = call("POST", "/items", {**base, "code": "BAN01", "name": "Bàn gỗ làm việc 1m2"})["id"]
    ghe = call("POST", "/items", {**base, "code": "GHE02", "name": "Ghế xoay văn phòng"})["id"]
    ncc = call("POST", "/partners", {"code": "NCC1", "name": "Công ty TNHH Thiết bị Minh Long", "tax_code": "0109999999", "is_supplier": True, "is_customer": False, "is_employee": False, "is_active": True})["id"]

    op = call("GET", "/receipt-scans/options")
    check(op["ai"] is False and "chưa bật" in op["ai_reason"], "mặc định: không dùng AI")
    up("phieu-in.png", mode="ai", expect=403)
    check(sql(f"select count(*) from receipt_scans where company_id = {cid}") == "0", "chưa bật AI → từ chối, không giữ ảnh")
    up("phieu-in.png", mode="xyz", expect=400)
    want = [(8.0, 1_250_000.0, 10_000_000.0), (20.0, 480_000.0, 9_600_000.0), (150.0, 12_500.0, 1_875_000.0)]
    if op["ocr"]:
        # ---- Phiếu in, PDF quét, ảnh chụp nghiêng: số liệu phải đúng hết
        ids = {}
        for n in ("phieu-in.png", "phieu-chup.jpg", "phieu-quet.pdf"):
            r = up(n); ids[n] = r["id"]
            s = scan(r["id"]); d = s["data"]
            check(s["read_by"] == "ocr" and nums(s) == want and float(d["total"]) == 21_475_000, f"{n}: đúng số thực nhập, đơn giá, thành tiền, dòng cộng ({nums(s)})")
            check((d["doc_no"], d["doc_date"][:10], d["partner_tax"], d["credit_account"]) == ("PNK015", "2026-03-05", "0109999999", "331"), f"{n}: số, ngày, MST, TK Có")
            check(d["partner_id"] == ncc and d["warehouse_id"] == st["wh"] and d["target"] == "MH" and d["deliverer"] == "Nguyễn Văn Bình", f"{n}: điền sẵn nhà cung cấp, kho, loại chứng từ, người giao")
            check(any("Dòng 1: thực nhập 8 khác số theo chứng từ 10" in w for w in s["warnings"]), f"{n}: cảnh báo thực nhập khác chứng từ")
        check("đang có" in up("phieu-in.png", expect=409)["message"], "tải lại cùng ảnh → báo đang chờ soát")

        # ---- Soát, tạo chứng từ
        i = ids["phieu-in.png"]; s = scan(i)
        print("   mã đọc được:", [(l["code"], l["name"], l["item_code"], [x["code"] for x in l["suggest"]]) for l in s["data"]["lines"]])
        e = call("POST", f"/receipt-scans/{i}/create", form(s), expect=400)
        check("chưa có mã hàng" in e["message"] and "dòng 3" in e["message"], f"thiếu mã → chưa tạo ({e['message'][:90]})")
        day = call("POST", "/items", {**base, "code": "DAY03", "name": "Dây điện Cadivi 2x2.5", "unit": "Mét"})["id"]
        check(scan(i)["data"]["lines"][2]["item_code"] == "DAY03", "thêm mã DAY03 ở danh mục → dòng 3 tự ghép")
        f = form(scan(i))
        for k, it in enumerate((ban, ghe, day)):
            f["lines"][k]["item_id"] = it
        call("PUT", f"/receipt-scans/{i}", f)
        check([l["item_code"] for l in scan(i)["data"]["lines"]] == ["BAN01", "GHE02", "DAY03"], "chọn mã tay, lưu lại")
        call("PUT", f"/receipt-scans/{i}", {**f, "lines": [{**f["lines"][0], "item_id": 999999999}]}, expect=400)
        call("PUT", f"/receipt-scans/{i}", {**f, "lines": [{**f["lines"][0], "quantity": -1}]}, expect=400)
        call("POST", f"/receipt-scans/{i}/create", {**f, "partner_id": None}, expect=400)
        v = call("POST", f"/receipt-scans/{i}/create", f)
        vid = v["voucher_id"]
        check(v["voucher_type"] == "MH" and sql(f"select status||' '||invoice_later from vouchers where id = {vid}") == "draft true", "tạo hoá đơn mua hàng về trước, NHÁP")
        check(sql(f"select string_agg(quantity::float||'x'||unit_price::float, ',' order by line_no) from trade_lines where voucher_id = {vid}") == "8x1250000,20x480000,150x12500", "dòng hàng đúng số thực nhập")
        check(sql(f"select file_name from attachments where voucher_id = {vid}") == "phieu-in.png" and scan(i) is None, "ảnh gốc đính kèm chứng từ, phiếu ra khỏi danh sách")
        check(sql(f"select count(*) from stock_entries where company_id = {cid}") == "0", "nháp: chưa vào kho")
        call("POST", f"/trade-vouchers/{vid}/post", {}, expect=(200, 204))
        check(sql(f"select sum(qty_in)::float from stock_entries where company_id = {cid}") == "178", "ghi sổ ở màn chứng từ: vào kho 178")
        check("đã nhập" in up("phieu-in.png", expect=409)["message"], "tải lại ảnh đã nhập → báo chứng từ")
        s = scan(ids["phieu-chup.jpg"])
        check(any("có thể đã nhập" in w for w in s["warnings"]), "phiếu cùng số, cùng đối tượng → cảnh báo có thể đã nhập")

        # ---- Phiếu nhập kho NK, TK Có 154
        f = form(s, target="NK", header_account="154", partner_id=None)
        for k, it in enumerate((ban, ghe, day)):
            f["lines"][k]["item_id"] = it
        v = call("POST", f"/receipt-scans/{s['id']}/create", f)
        check(v["voucher_type"] == "NK" and sql(f"select header_account||' '||status from vouchers where id = {v['voucher_id']}") == "154 draft", "tạo phiếu nhập kho NK / Có 154, nháp")
        call("DELETE", f"/receipt-scans/{ids['phieu-quet.pdf']}")

        # ---- Phiếu giao hàng của người bán, phiếu cộng sai
        s = scan(up("giao-hang.png")["id"]); d = s["data"]
        check(nums(s) == [(50.0, 72_000.0, 3_600_000.0), (4.0, 350_000.0, 1_400_000.0)] and d["doc_no"] == "GH-0215" and d["doc_date"][:10] == "2026-03-07", f"phiếu giao hàng: {nums(s)} {d['doc_no']}")
        check(d["partner_id"] == ncc and d["target"] == "MH" and d["deliverer"] is not None, "phiếu giao hàng: nhận nhà cung cấp theo MST → hàng mua")
        s = scan(up("phieu-lech.png")["id"])
        check(any("khác số tổng trên phiếu" in w for w in s["warnings"]) and "total" in s["data"]["unsure"] and nums(s) == [(8.0, 1_250_000.0, 10_000_000.0)], "phiếu một dòng đọc đúng số; cộng các dòng khác dòng Cộng → cảnh báo")
        call("DELETE", f"/receipt-scans/{s['id']}")
    else:
        print("BỎ QUA phần nhận dạng chữ: máy chủ không có Tesseract")

    # ---- AI: theo tuỳ chọn đơn vị
    if os.path.exists(AILOG): os.remove(AILOG)
    json.dump({"doc_no": "VT-77", "doc_date": "2026-03-09", "partner_name": None, "partner_tax": None, "deliverer": "Anh Tư", "warehouse": None, "credit_account": "154", "total": 260000,
               "unsure": ["deliverer"], "lines": [{"code": "BAN01", "name": "Bàn gỗ", "unit": "Cái", "qty_doc": None, "quantity": 2, "price": 100000, "amount": 200000, "unsure": ["price"]},
                                                  {"code": None, "name": "Ghế xoay van phong", "unit": "Cái", "qty_doc": None, "quantity": 1, "price": 60000, "amount": 60000, "unsure": []}]},
              open(AILOG + ".scan", "w", encoding="utf-8"), ensure_ascii=False)
    ai = subprocess.Popen([sys.executable, "-I", os.path.join(os.path.dirname(os.path.abspath(__file__)), "fake_ai.py"), str(AIP), "khoa-302", AILOG])
    try:
        time.sleep(1.2)
        settings(scan_ai="local")
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "openai", "model": "doc-anh", "endpoint": "https://ai.example.invalid/v1/chat/completions", "api_key": "khoa-302", "clear_key": False,
                                                   "effort": None, "max_output_tokens": 4000, "is_active": True, "note": None})
        op = call("GET", "/receipt-scans/options")
        check(not op["ai"] and "ra dịch vụ bên ngoài" in op["ai_reason"], "chỉ cho AI trên máy chủ mà khai dịch vụ ngoài → không gửi ảnh")
        up("phieu-chup.jpg", mode="ai", expect=(403, 409))
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "openai", "model": "doc-anh", "endpoint": f"http://localhost:{AIP}/v1/chat/completions", "api_key": "khoa-302", "clear_key": False,
                                                   "effort": None, "max_output_tokens": 4000, "is_active": True, "note": None})
        op = call("GET", "/receipt-scans/options")
        check(op["ai"] and op["ai_local"], "AI trên máy chủ → dùng được")
        s = scan(up("phieu-quet.pdf", mode="ai")["id"]); d = s["data"]
        check(s["read_by"] == "ai" and nums(s) == [(2.0, 100_000.0, 200_000.0), (1.0, 60_000.0, 60_000.0)] and d["target"] == "NK" and d["header_account"] == "154", "AI (chuẩn OpenAI): đọc đúng, TK Có 154 → phiếu nhập kho")
        check(d["lines"][0]["unsure"] == ["price"] and d["unsure"] == ["deliverer"], "giữ dấu chưa chắc của AI")
        check(d["lines"][1]["item_code"] == "GHE02" or "GHE02" in [x["code"] for x in d["lines"][1]["suggest"]], "tên đọc thiếu dấu → vẫn ra / gợi ý GHE02")
        req = [json.loads(l) for l in open(AILOG, encoding="utf-8")][-1]["body"]["messages"][-1]["content"]
        check(req[0]["type"] == "image_url" and req[0]["image_url"]["url"].startswith("data:image/jpeg;base64,"), "gửi ảnh JPEG")
        check(sql(f"select feature||' '||status||' '||input_tokens from ai_usage where company_id = {cid} order by id desc limit 1") == "scan ok 900", "ghi nhật ký sử dụng AI")
        open(AILOG + ".scan", "w", encoding="utf-8").write("Xin lỗi, tôi không xem được ảnh.")
        r = up("phieu-lech.png", mode="ai")
        check(r["read_by"] is None and "không đọc được" in r["message"] and scan(r["id"])["data"]["lines"] == [], "AI trả linh tinh → giữ ảnh, không bịa số liệu")
        call("POST", f"/receipt-scans/{r['id']}/read?mode=ai", expect=502)
        if op["ocr"]:
            check(call("POST", f"/receipt-scans/{r['id']}/read?mode=local")["read_by"] == "ocr", "đọc lại bằng máy chủ")
        settings(scan_ai="sai") if False else call("PUT", "/system/settings", {**call("GET", "/system/settings"), "scan_ai": "xx"}, expect=400)
        settings(scan_ai="off")
        check(not call("GET", "/receipt-scans/options")["ai"], "tắt AI ở tuỳ chọn")
        call("POST", f"/receipt-scans/{r['id']}/read?mode=ai", expect=403)
    finally:
        ai.kill()
    H["X-Company-Id"] = "1"
    check(not [x for x in call("GET", "/receipt-scans") if x["id"] == r["id"]], "đơn vị khác không thấy")
    call("GET", f"/receipt-scans/{r['id']}/content", expect=404)
    H["X-Company-Id"] = str(cid)
    # Để lại danh sách trống cho kịch bản giao diện tự tải ảnh.
    for x in call("GET", "/receipt-scans"):
        call("DELETE", f"/receipt-scans/{x['id']}")
    sql(f"delete from items where company_id = {cid} and code = 'DAY03' and not exists (select 1 from trade_lines t where t.item_id = items.id)")
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from receipt_scans where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from purchase_xml_maps where company_id = {cid}; "
                  f"delete from ai_usage where company_id = {cid}; delete from ai_providers where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
