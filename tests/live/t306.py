import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (251): nhập hoá đơn mua, phiếu nhập kho từ Excel có mã hàng chưa khai → lưu danh sách Chờ mã hàng, chưa lập chứng từ; thêm mặt hàng / ghép mã có sẵn thì dò lại,
# đủ mã mới lập và ghi sổ; loại khác vẫn báo lỗi; chặn trùng số, trùng hoá đơn; việc cần làm, kiểm tra khoá sổ, quy trình duyệt, lịch sử nhập.
# Chạy: python -I tests/live/t306.py run | clean (run để lại dữ liệu cho ui/erp-312-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state306.json")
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


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


COLS = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Thuế suất GTGT", "Diễn giải"]


def rule(kind, auto, skip):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']} and name = 'R{kind}'")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": f"R{kind}", "doc_kind": "voucher", "doc_types": [kind], "min_amount": 0, "is_active": True,
                                     "note": None, "auto_post": True, "auto_submit": auto, "skip_submitter": skip, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


def imp(rows, apply=False, post=True):
    return call("POST", f"/trade-import?apply={str(apply).lower()}&post={str(post).lower()}", files=("mua.xlsx", xlsx(COLS, rows), "application/octet-stream"))


def act(r):
    return [i["action"] for i in r["items"]]


def parked():
    return call("GET", "/trade-import/parked")


def doc(no):
    return next((d for d in parked()["docs"] if d["no"] == no), None)


def code(c):
    return next((x for x in parked()["codes"] if x["code"] == c), None)


def make(ids, post=True, expect=200):
    return call("POST", "/trade-import/parked/create", {"ids": ids, "post": post}, expect=expect)


def count(t, w=""):
    return int(sql(f"select count(*) from {t} where company_id = {st['cid']} {w}"))


def item(c, name=None, **kw):
    return call("POST", "/items", {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "code": c, "name": name or f"Hang {c}", **kw})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T306", "name": "Don vi thu Excel cho ma hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    ncc = call("POST", "/partners", {"code": "NCC1", "name": "Nha cung cap mot", "tax_code": None, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    call("POST", "/partners", {"code": "KH1", "name": "Khach mot", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})
    a = item("BAN01", "Bàn gỗ 1m2")
    M = lambda no, inv, it, q=10, p=100000, d="05/03/2026", dg=None, ncc="NCC1", t="MH", kho="": [t, no, d, ncc, "C26TAA" if inv else "", inv, it, kho, q, p, 10 if t == "MH" else "", dg or f"Hang {it}"]

    # ---- Kiểm tra: thiếu mã ở MH, NK là chờ; ở XK, HD vẫn là lỗi
    r = imp([M("MH1", "101", "BAN01"), M("MH2", "102", "BAN01"), M("MH2", "102", "GHE9", 4, 50000, dg="Ghế xoay"), M("NK1", "", "GHE9", 2, 50000, t="NK", ncc="")])
    check(act(r) == ["create", "wait", "wait"] and (r["errors"], r["waiting"], r["vouchers"]) == (0, 2, 1) and not r["applied"], f"kiểm tra: 1 hợp lệ, 2 chờ mã hàng ({[i['message'] for i in r['items']]})")
    check("GHE9" in r["items"][1]["message"] and "BAN01" not in r["items"][1]["message"] and count("trade_import_parked") == 0, "nói rõ mã thiếu; kiểm tra không lưu gì")
    r = imp([M("HD1", "", "GHE9", t="HD", ncc="KH1"), M("XK1", "", "GHE9", t="XK", ncc="", p="")])
    check(act(r) == ["error", "error"] and all("không có mặt hàng mã" in i["message"] for i in r["items"]), "hoá đơn bán, phiếu xuất thiếu mã: vẫn là lỗi")
    r = imp([M("MH2", "102", "GHE9", ncc="NCCX"), M("MH3", "103", "GHE9", p=""), M("MH4", "104", "GHE9", kho="KHOX")])
    check(act(r) == ["error"] * 3, f"thiếu mã nhưng sai đối tượng, thiếu đơn giá, sai kho: báo lỗi ngay ({[i['message'] for i in r['items']]})")
    r = imp([M("MH5", "105", "GHE9"), M("MH6", "0105", "GHE8")])
    check(act(r) == ["wait", "error"] and "hai chứng từ trong tệp" in r["items"][1]["message"], "cùng hoá đơn ở hai chứng từ thiếu mã: lỗi")
    r = imp([M("MH1", "101", "BAN01"), M("MH2", "102", "GHE9"), M("", "", "GHE9", t="HD", ncc="KH1")], apply=True)
    check(not r["applied"] and count("vouchers") == 0 and count("trade_import_parked") == 0, "có lỗi khác: không lập, không lưu chờ")

    # ---- Nhập: chứng từ đủ mã lập ngay, thiếu mã lưu chờ
    r = imp([M("MH1", "101", "BAN01"), M("MH2", "102", "BAN01"), M("MH2", "102", "GHE9", 4, 50000, dg="Ghế xoay"), M("NK1", "", "ghe9", 2, 50000, t="NK", ncc=""), M("MH3", "103", "BANO1", 3, 100000, dg="Bàn gỗ")], apply=True)
    check(r["applied"] and (r["vouchers"], r["waiting"]) == (1, 3) and count("vouchers") == 1 and count("trade_import_parked") == 3, "nhập: 1 chứng từ ghi sổ, 3 chứng từ chờ")
    check(sql(f"select count(*) from items where company_id = {cid}") == "1", "không tự tạo mặt hàng")
    h = call("GET", "/import-history?source=trade-import")
    h = (h if isinstance(h, list) else h.get("rows") or h.get("items"))[0]
    check("3 chờ mã hàng" in json.dumps(h, ensure_ascii=False), "lịch sử nhập ghi số chứng từ chờ")
    p = parked()
    check([x["code"] for x in p["codes"]] == ["BANO1", "GHE9"] and code("GHE9")["docs"] == 2 and float(code("GHE9")["quantity"]) == 6 and code("GHE9")["name"] == "Ghế xoay", f"gom theo mã, không phân biệt hoa thường ({p['codes']})")
    check([s["code"] for s in code("BANO1")["suggestions"]] == ["BAN01"], "mã gõ nhầm BANO1 → gợi ý BAN01")
    d = doc("MH2")
    check(d["missing"] == ["GHE9"] and float(d["amount"]) == 1320000 and d["partner_name"] == "Nha cung cap mot" and d["invoice"] == "C26TAA-102" and d["file"] == "mua.xlsx", f"chứng từ chờ đủ thông tin ({d['missing']}, {d['amount']})")

    # ---- Trùng
    r = imp([M("MH2", "902", "BAN01"), M("MH9", "102", "BAN01"), M("MH9B", "0103", "GHE9")])
    check(act(r) == ["error"] * 3 and all("đang chờ mã hàng" in i["message"] for i in r["items"]), "trùng số / trùng hoá đơn với chứng từ chờ: lỗi")
    # ---- Việc cần làm, kiểm tra khoá sổ
    t = next((i for i in call("GET", "/todo")["items"] if i["key"] == "trade-parked"), None)
    check(t and t["count"] == 3 and t["route"] == "purchase/excel-import", "việc cần làm: 3 chứng từ chờ mã hàng")
    K = lambda m: [i for i in call("GET", f"/periods/2026/{m}/close-check")["items"] if i["key"] == "trade-parked"]
    check(len(K(3)) == 1 and K(3)[0]["severity"] == "high" and not K(4), "kiểm tra khoá sổ tháng 3 báo, tháng 4 không")

    # ---- Còn thiếu mã thì không lập được
    r = make([doc("MH2")["id"]])
    check(r["created"] == 0 and r["items"][0]["action"] == "wait" and count("vouchers") == 1, "còn thiếu mã: không lập")
    make([999999999], expect=404); make([], expect=400)

    # ---- Ghép mã có sẵn
    call("PUT", "/trade-import/parked/codes", {"code": "BANO1", "item_id": 999999999}, expect=400)
    call("PUT", "/trade-import/parked/codes", {"code": "KHONGCO", "item_id": a}, expect=404)
    call("PUT", "/trade-import/parked/codes", {"code": "bano1", "item_id": a})
    check(doc("MH3")["missing"] == [] and code("BANO1")["item"]["code"] == "BAN01", "ghép BANO1 → BAN01: đủ mã, vẫn hiện để sửa lại")
    call("PUT", "/trade-import/parked/codes", {"code": "BANO1", "item_id": None})
    check(doc("MH3")["missing"] == ["BANO1"], "bỏ ghép: lại thiếu mã")
    call("PUT", "/trade-import/parked/codes", {"code": "BANO1", "item_id": a})
    r = make([doc("MH3")["id"]])
    v = r["items"][0]["voucher_id"]
    check(r["created"] == 1 and sql(f"select v.voucher_no || '|' || v.status || '|' || i.code || '|' || t.quantity::int || '|' || v.invoice_no from vouchers v join trade_lines t on t.voucher_id = v.id join items i on i.id = t.item_id where v.id = {v}")
          == "MH3|posted|BAN01|3|103", "lập MH3 đúng số, đúng hoá đơn, mặt hàng đã ghép, ghi sổ")
    check(doc("MH3") is None and code("BANO1") is None, "lập xong: hết trong danh sách chờ")

    # ---- Thêm mặt hàng ở danh mục: chứng từ chờ tự cập nhật; lập nhiều chứng từ, một chứng từ lỗi không kéo chứng từ khác
    if len(sys.argv) < 3:
        g = item("GHE9", "Ghế xoay")
        p = parked()
        check(p["codes"] == [] and all(x["missing"] == [] for x in p["docs"]), "thêm mặt hàng GHE9: cả hai chứng từ đủ mã")
        sql(f"insert into vouchers(company_id, voucher_type, voucher_no, voucher_date, posting_date, status) values ({cid}, 'NK', 'NK1', '2026-03-05', '2026-03-05', 'draft')")
        ids = {x["no"]: x["id"] for x in p["docs"]}
        r = make(list(ids.values()))
        m = {x["id"]: x for x in r["items"]}
        check(r["created"] == 1 and m[ids["MH2"]]["voucher_id"] and "đã có trong phần mềm" in m[ids["NK1"]]["message"], f"MH2 lập, NK1 trùng số ở lại kèm lý do ({m[ids['NK1']]['message']})")
        check([x["no"] for x in parked()["docs"]] == ["NK1"], "chỉ còn NK1 chờ")
        sql(f"delete from vouchers where company_id = {cid} and voucher_no = 'NK1'")
        # Quy trình duyệt: lưu nháp, gửi duyệt
        rule("NK", True, False)
        r = make([ids["NK1"]])
        check(r["created"] == 1 and r["pending"] == 1 and sql(f"select status from vouchers where id = {r['items'][0]['voucher_id']}") == "draft", f"có quy trình duyệt phiếu nhập: lưu nháp, gửi duyệt ({r['items'][0]['message']})")
        q = sql(f"select sum(qty_in)::int from stock_entries where company_id = {cid} and item_id = {g}")
        check(q == "4" and parked()["docs"] == [], f"kho: ghế 4 từ MH2, NK1 chờ duyệt chưa vào ({q})")
        # Xoá khỏi danh sách chờ
        imp([M("MH8", "108", "TU1")], apply=True)
        i8 = doc("MH8")["id"]
        call("DELETE", f"/trade-import/parked/{i8}"); call("DELETE", f"/trade-import/parked/{i8}", expect=404)
        check(parked()["docs"] == [], "xoá khỏi danh sách chờ")
        # Nhiều kho: thiếu mã kho là lỗi ngay
        call("POST", "/warehouses", {"code": "KHO2", "name": "Kho 2", "is_active": True})
        r = imp([M("MH10", "110", "TU1")])
        check(act(r) == ["error"] and "nhiều kho" in r["items"][0]["message"], "đơn vị nhiều kho, dòng thiếu mã không ghi kho: lỗi")
        # Ghi nháp
        w = sql(f"select code from warehouses where company_id = {cid} order by id limit 1")
        imp([M("MH11", "111", "BANX", kho=w)], apply=True, post=False)
        call("PUT", "/trade-import/parked/codes", {"code": "BANX", "item_id": a})
        r = make([doc("MH11")["id"]], post=False)
        check(sql(f"select status from vouchers where id = {r['items'][0]['voucher_id']}") == "draft", "bỏ Ghi sổ luôn: lưu nháp")
    print("XONG", cid)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from trade_import_parked where company_id = {cid}; "
                  f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
