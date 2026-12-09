import io, json, os, subprocess, sys, threading, time, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: lưu chứng từ trong lúc đang tính lại (giao dịch dài) không bị mất dấu "cần tính lại".
#  Một phiên psql giữ khoá dòng của chứng từ cuối khoảng tính → phiên tính dừng giữa chừng; trong lúc đó lưu chứng từ lùi ngày (tháng / ngày đã tính qua).
#  1) Tính giá xuất kho tháng 01–03: mua lùi ngày 15/01 trong lúc tính → vẫn cần tính lại từ 15/01 (trước đây bị xoá dấu), kết quả báo changed_from,
#     tính lần hai trong lúc đang tính → 409; tính lại → giá vốn tháng 1 gồm lô mua 15/01, hết dấu.
#  2) Tính lại tỷ giá ghi sổ (USD): ghi giấy báo có 07/03 trong lúc tính → vẫn cần tính lại từ 07/03; tính lại → hết dấu.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state097.json")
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


if step == "run":
    cid = call("POST", "/companies", {"code": "T097", "name": "Don vi thu luu chung tu trong luc tinh lai", "tax_code": None, "address": None, "phone": None,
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
    h3 = tv("HD", "2026-03-10", "131", kh, [(it, 10, 150_000)])
    call("POST", "/inventory/recalc-cost", {"from": "2026-01-01", "to": "2026-03-31"})
    check(cost_dirty() == "2026-04-01" and cogs(h1) == "1000000", f"tính giá 01–03: giá vốn HĐ 10/01 = 10 × 100.000, hết dấu đến 31/03 ({cost_dirty()})")
    tv("MH", "2026-01-06", "331", ncc, [(it, 10, 120_000)])
    check(cost_dirty() == "2026-01-06", "mua lùi ngày 06/01 → cần tính lại từ 06/01")

    p = hold(h3, 5)
    time.sleep(0.8)
    th, res = background("/inventory/recalc-cost", {"from": "2026-01-01", "to": "2026-03-31"})
    time.sleep(1.5)
    t0 = time.time()
    tv("MH", "2026-01-15", "331", ncc, [(it, 50, 200_000)])
    saved = time.time() - t0
    code2, out2 = raw("POST", "/inventory/recalc-cost", {"from": "2026-01-01", "to": "2026-03-31"}) if SECOND else (409, "đang (bỏ qua)")
    th.join(); p.wait()
    print(f"   tính giá: {res['code']} sau {res['secs']:.1f}s, lưu phiếu mua 15/01 mất {saved:.1f}s; tính lần hai: {code2} {str(out2)[:160]}")
    check(res["code"] == 200 and res["secs"] > 3 and saved < 2.5, "phiên tính chờ khoá dòng HĐ tháng 3, phiếu mua 15/01 lưu xong trong lúc đó (không phải chờ)")
    check(code2 == 409 and "đang" in str(out2).lower(), "tính giá lần hai trong lúc đang tính → 409")
    check(cogs(h1) == "1018182", f"giá vốn HĐ 10/01 tính theo bình quân chưa gồm lô 15/01: 10 × 11.200.000 / 110 ({cogs(h1)})")
    check(cost_dirty() == "2026-01-15", f"lô mua 15/01 lưu trong lúc tính → vẫn cần tính lại từ 15/01 ({cost_dirty()})")
    check((res["out"].get("changed_from") or "")[:10] == "2026-01-15", f"kết quả tính báo có chứng từ kho đổi trong lúc tính ({res['out']})")
    r = call("POST", "/inventory/recalc-cost", {"from": "2026-01-01", "to": "2026-03-31"})
    check(cost_dirty() == "2026-04-01" and cogs(h1) == "1325000" and r.get("changed_from") is None,
          f"tính lại: giá vốn HĐ 10/01 = 10 × 21.200.000 / 160 = 1.325.000, hết dấu ({cost_dirty()}, {cogs(h1)})")

    # ---------- 2) Tính lại tỷ giá ghi sổ ----------
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB-USD", "0011000977", "Vietcombank", "1122", "USD"]]))
    bk = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    call("PUT", "/system/settings", {"fx_rate_mode": "book"})
    vou("BC", "2026-03-01", [("1122", "4111", 10000, None)], 25000, bk, "1122")
    vou("PK", "2026-03-02", [("6427", "331", 2000, ncc)], 25000)
    bn = vou("BN", "2026-03-10", [("331", "1122", 500, ncc)], 25500, bk, "1122")
    call("POST", "/fx-book/recalc", {"from": "2026-03-01", "to": None, "apply": True})
    check(fx_dirty() is None, "tỷ giá ghi sổ: tính lại từ đầu, hết dấu")
    vou("BC", "2026-03-05", [("1122", "4111", 1000, None)], 26000, bk, "1122")
    check(fx_dirty() == "2026-03-05", "giấy báo có lùi ngày 05/03 → cần tính lại từ 05/03")

    p = hold(bn, 5)
    time.sleep(0.8)
    th, res = background("/fx-book/recalc", {"from": "2026-03-05", "to": None, "apply": True})
    time.sleep(1.5)
    t0 = time.time()
    vou("BC", "2026-03-07", [("1122", "4111", 300, None)], 26200, bk, "1122")
    saved = time.time() - t0
    code2, out2 = raw("POST", "/fx-book/recalc", {"from": "2026-03-05", "to": None, "apply": False}) if SECOND else (409, "đang (bỏ qua)")
    th.join(); p.wait()
    print(f"   tính tỷ giá: {res['code']} sau {res['secs']:.1f}s, lưu BC 07/03 mất {saved:.1f}s; xem trước lần hai: {code2} {str(out2)[:160]}")
    check(res["code"] == 200 and res["secs"] > 3 and saved < 2.5 and [c["voucher_id"] for c in res["out"]["changed"]] == [bn],
          "phiên tính chờ khoá dòng phiếu trả NCC, BC 07/03 lưu xong trong lúc đó")
    check(code2 == 409 and "đang" in str(out2).lower(), "tính tỷ giá lần hai trong lúc đang tính → 409")
    check(fx_dirty() == "2026-03-07", f"BC 07/03 lưu trong lúc tính → vẫn cần tính lại từ 07/03 ({fx_dirty()})")
    check((res["out"].get("changed_from") or "")[:10] == "2026-03-07", f"kết quả báo có chứng từ đổi trong lúc tính ({res['out'].get('changed_from')})")
    r = call("POST", "/fx-book/recalc", {"from": "2026-03-07", "to": None, "apply": False})
    check([c["voucher_id"] for c in r["changed"]] == [bn] and fx_dirty() == "2026-03-07", "xem trước: phiếu trả NCC đổi theo BC 07/03, chưa xoá dấu")
    call("POST", "/fx-book/recalc", {"from": "2026-03-07", "to": None, "apply": True})
    r = call("POST", "/fx-book/recalc", {"from": "2026-03-07", "to": None, "apply": False})
    check(fx_dirty() is None and r["changed"] == [] and r.get("changed_from") is None, "tính lại: hết dấu, xem trước không còn thay đổi")
    check(sql("select count(*) from cost_recalc_pending") == "0" and sql("select count(*) from fx_book_pending") == "0", "không còn dòng chờ sau khi commit")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from cost_recalc_state where company_id not in (select id from companies)"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
