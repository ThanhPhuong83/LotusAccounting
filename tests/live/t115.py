import io, json, os, subprocess, sys, threading, time, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: sửa / xoá đúng chứng từ mà phiên tính lại (giá xuất kho, tỷ giá ghi sổ) đã ghi lại và còn giữ khoá dòng → không treo đến hết phiên tính
# mà báo 409 sau ~3 giây (lock_timeout); chứng từ khác vẫn sửa bình thường; tính xong sửa được; khi không có phiên tính thì không giới hạn.
# Tính lại mỗi tháng một giao dịch: chứng từ của tháng đã tính xong (đã commit) sửa được ngay, dấu "cần tính lại" lùi về ngày chứng từ đó.
# Một phiên psql giữ khoá dòng chứng từ cuối khoảng tính để phiên tính dừng giữa chừng. (Phần trợ giúp chép từ t097.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state115.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def raw(method, path, body=None, files=None):
    headers = dict(H)
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    return code, (json.loads(txt) if txt and txt[0] in "[{" else txt)


def call(method, path, body=None, expect=200, files=None):
    code, out = raw(method, path, body, files)
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {str(out)[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return out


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
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
NO = [0]
# T097_SECOND=0: không thử tính lần hai trong lúc đang tính (dùng khi tái hiện lỗi trên bản cũ — bản cũ không có khoá, lần hai chờ rồi tính lại đè lên).
SECOND = os.environ.get("T097_SECOND", "1") == "1"


def tv(t, date, header, partner, lines):
    NO[0] += 1
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_date": date, "posting_date": date, "partner_id": partner, "header_account": header,
                                            "currency": "VND", "exchange_rate": 1, "post": True, "description": "x",
                                            "invoice_series": "C26TRR", "invoice_no": str(NO[0]), "invoice_date": date,
                                            "lines": [{"item_id": i, "warehouse_id": None, "quantity": q, "unit_price": p, "vat_rate": 10} for i, q, p in lines]})["id"]


def vou(t, date, lines, rate, bank=None, header=None):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": None, "description": "x", "currency": "USD", "exchange_rate": rate,
                                      "bank_account_id": bank, "header_account": header, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": p, "job_id": None}
                                                for d, c, a, p in lines]})["id"]


def cost_dirty():
    return sql(f"select coalesce(dirty_from::text, '-') from cost_recalc_state where company_id = {st['cid']}")


def fx_dirty():
    d = call("GET", "/fx-book/state")["dirty_from"]
    return d[:10] if d else None


def cogs(vid):
    return sql(f"select coalesce(sum(debit), 0)::bigint from ledger_entries where voucher_id = {vid} and account like '632%'")


def hold(vid, seconds):
    """Phiên psql giữ khoá dòng của chứng từ vid trong `seconds` giây (phiên tính lại phải chờ khi ghi lại chứng từ đó)."""
    q = (f"begin; select 1 from vouchers where id = {vid} for update; select 1 from voucher_lines where voucher_id = {vid} for update; "
         f"select 1 from ledger_entries where voucher_id = {vid} for update; select 1 from stock_entries where voucher_id = {vid} for update; "
         f"select pg_sleep({seconds}); commit;")
    return subprocess.Popen([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def background(path, body):
    res = {}

    def run():
        t0 = time.time()
        res["code"], res["out"] = raw("POST", path, body)
        res["secs"] = time.time() - t0
    th = threading.Thread(target=run)
    th.start()
    return th, res


def tv_body(t, date, header, partner, lines, no):
    return {"voucher_type": t, "voucher_date": date, "posting_date": date, "partner_id": partner, "header_account": header,
            "currency": "VND", "exchange_rate": 1, "post": True, "description": "sua", "invoice_series": "C26TRR", "invoice_no": str(no), "invoice_date": date,
            "lines": [{"item_id": i, "warehouse_id": None, "quantity": q, "unit_price": p, "vat_rate": 10} for i, q, p in lines]}


def timed(method, path, body=None):
    t0 = time.time()
    code, out = raw(method, path, body)
    return code, out, time.time() - t0


if step == "run":
    cid = call("POST", "/companies", {"code": "T115", "name": "Don vi thu sua chung tu dang tinh lai", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Khach le", "x", ""], ["NCC01", "Nha cung cap", "", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["HANG", "Hang binh quan", "Cái", "Hàng hoá", 10]]))
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    it = int(sql(f"select id from items where company_id = {cid}"))

    # ---------- 1) Tính giá xuất kho ----------
    tv("MH", "2026-01-05", "331", ncc, [(it, 100, 100_000)])
    h1 = tv("HD", "2026-01-10", "131", kh, [(it, 10, 150_000)])
    tv("HD", "2026-02-10", "131", kh, [(it, 10, 150_000)])
    h2b = tv("HD", "2026-03-05", "131", kh, [(it, 5, 150_000)])
    h3 = tv("HD", "2026-03-10", "131", kh, [(it, 10, 150_000)])
    tv("MH", "2026-01-06", "331", ncc, [(it, 10, 120_000)])
    pk = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-01-20", "posting_date": "2026-01-20", "partner_id": None,
                                    "partner_name": None, "partner_address": None, "contact_person": None, "description": "x", "currency": "VND", "exchange_rate": 1,
                                    "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                    "lines": [{"debit_account": "6427", "credit_account": "1111", "amount": 100_000, "description": "x", "partner_id": None, "job_id": None}]})["id"]

    p = hold(h3, 12)
    time.sleep(0.8)
    th, res = background("/inventory/recalc-cost", {"from": "2026-01-01", "to": "2026-03-31"})
    time.sleep(2)
    code, out, secs = timed("PUT", f"/trade-vouchers/{h2b}", tv_body("HD", "2026-03-05", "131", kh, [(it, 6, 150_000)], 102))
    print(f"   sửa HĐ 05/03 (tháng đang tính, phiên tính đã ghi lại, còn giữ khoá): {code} sau {secs:.1f}s {str(out)[:160]}")
    check(code == 409 and "đang được tính lại" in out["message"] and 2.5 <= secs < 6, "sửa HĐ đang bị phiên tính giữ khoá: 409 sau ~3 giây (không treo đến hết phiên tính)")
    code, out, secs = timed("DELETE", f"/trade-vouchers/{h2b}")
    check(code == 409 and secs < 6, f"xoá HĐ đó: 409 ({code}, {secs:.1f}s)")
    code, out, secs = timed("PUT", f"/trade-vouchers/{h1}", tv_body("HD", "2026-01-10", "131", kh, [(it, 11, 150_000)], 101))
    check(code == 200 and secs < 2, f"sửa HĐ 10/01 (tháng 01 đã tính xong, đã commit): được ngay ({code}, {secs:.1f}s)")
    body = call("GET", f"/vouchers/{pk}")
    upd = {k: body["header"].get(k) for k in ("voucher_type", "voucher_no", "voucher_date", "posting_date", "partner_id", "partner_name", "partner_address",
                                               "contact_person", "currency", "exchange_rate", "bank_account_id", "header_account", "attachments_count")}
    upd.update({"description": "sua trong luc tinh", "post": True,
                "lines": [{"debit_account": "6427", "credit_account": "1111", "amount": 120_000, "description": "x", "partner_id": None, "job_id": None}]})
    code, out, secs = timed("PUT", f"/vouchers/{pk}", upd)
    check(code == 200 and secs < 2, f"sửa phiếu kế toán không liên quan trong lúc tính: được ngay ({code}, {secs:.1f}s)")
    th.join(); p.wait()
    check(res["code"] == 200, f"phiên tính vẫn xong ({res['code']}, {res['secs']:.1f}s)")
    check(res["out"].get("changed_from", "")[:10] == "2026-01-10", f"kết quả tính báo có chứng từ đổi trong lúc tính từ 10/01 ({res['out']})")
    check(cost_dirty() == "2026-01-10", f"dấu cần tính lại lùi về 10/01 (HĐ sửa sau khi tháng 01 đã tính xong): {cost_dirty()}")
    code, out, secs = timed("PUT", f"/trade-vouchers/{h2b}", tv_body("HD", "2026-03-05", "131", kh, [(it, 6, 150_000)], 102))
    check(code == 200, f"tính xong: sửa HĐ 05/03 được ({code} {str(out)[:120]})")

    # ---------- 2) Không có phiên tính: khoá dòng bởi giao dịch khác vẫn chờ như thường (không giới hạn 3 giây) ----------
    p = hold(h3, 5)
    time.sleep(0.8)
    code, out, secs = timed("PUT", f"/trade-vouchers/{h3}", tv_body("HD", "2026-03-10", "131", kh, [(it, 9, 150_000)], 103))
    p.wait()
    check(code == 200 and secs > 3.5, f"không có phiên tính: chờ giao dịch kia xong rồi lưu ({code}, {secs:.1f}s)")

    # ---------- 3) Lỗi giữa chừng (tháng 03 đã khoá sổ): tháng 01, 02 đã commit vẫn giữ, dấu chỉ còn từ 01/03; khoá phiên được mở ----------
    check(cost_dirty() == "2026-01-10", f"trước khi tính: dấu từ 10/01 ({cost_dirty()})")
    call("PUT", "/periods/2026/3", {"locked": True})
    code, out = raw("POST", "/inventory/recalc-cost", {"from": "2026-01-01", "to": "2026-03-31"})
    check(code == 400, f"tính 01–03 khi tháng 03 khoá sổ: báo lỗi ({code} {str(out)[:120]})")
    check(cost_dirty() == "2026-03-01", f"tháng 01, 02 tính xong vẫn giữ — dấu còn từ 01/03 ({cost_dirty()})")
    call("PUT", "/periods/2026/3", {"locked": False})
    code, out = raw("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    check(code == 200 and cost_dirty() == "2026-04-01", f"mở sổ, tính tiếp tháng 03 được ngay (khoá phiên đã mở): {code}, dấu sang {cost_dirty()}")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
