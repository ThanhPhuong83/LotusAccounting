import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
from decimal import Decimal, ROUND_HALF_UP
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-FX-BOOK-DIRTY-PER-CUR (083): dấu "cần tính lại" lưu RIÊNG từng loại tiền; tính lại riêng một loại tiền chỉ xoá dấu loại đó;
# kiểm tra trước khoá sổ đếm chứng từ theo ngày của chính loại tiền; việc cần làm nêu từng loại tiền. (Phần trợ giúp chép từ t107.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state112.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-v", "ON_ERROR_STOP=1", "-Atc", q],
                       capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        print("BAD sql:", q, r.stderr.strip()); save(); sys.exit(1)
    return r.stdout.strip()


def call(method, path, body=None, expect=200, files=None):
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
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else (txt if code >= 400 else None)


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


def R(x):
    return int(Decimal(x).quantize(Decimal(1), rounding=ROUND_HALF_UP))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(t, date, lines, rate, bank=None, header=None, post=True, cur="USD"):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": None, "description": "x", "currency": cur, "exchange_rate": rate,
                                      "bank_account_id": bank, "header_account": header, "attachments_count": 0, "post": post,
                                      "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": p, "job_id": None}
                                                for d, c, a, p in lines]})["id"]


NO = [0]


def tv(t, date, header, rate, partner, lines, post=True):
    NO[0] += 1
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_date": date, "posting_date": date, "partner_id": partner, "header_account": header,
                                            "currency": "USD", "exchange_rate": rate, "post": post, "description": "x",
                                            "invoice_series": "C26TYY", "invoice_no": str(NO[0]), "invoice_date": date,
                                            "lines": [{"item_id": i, "warehouse_id": None, "quantity": q, "unit_price": p, "vat_rate": 10} for i, q, p in lines]})["id"]


def vlines(vid, adj_only=False):
    w = " and fx_adjust" if adj_only else ""
    return sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::numeric(18,2)||':'||amount_vnd::bigint||(case when fx_adjust then ':adj' else '' end), ' ' "
               f"order by line_no) from voucher_lines where voucher_id = {vid}{w}")


def bal(acc, pid=None):
    w = f" and partner_id = {pid}" if pid else ""
    return sql(f"select (sum(debit_fc-credit_fc))::numeric(18,2)||'|'||sum(debit-credit)::bigint from ledger_entries where company_id = {st['cid']} and account = '{acc}' "
               f"and trim(currency) = 'USD'{w}")


def gl(vid):
    return sql(f"select string_agg(account||':'||(sum)::bigint, ' ' order by account) from (select account, sum(debit-credit) from ledger_entries where voucher_id = {vid} "
               f"group by account) x")


def recalc(frm, apply, to=None, expect=200, cur=None):
    return call("POST", "/fx-book/recalc", {"from": frm, "to": to, "apply": apply, "currency": cur}, expect=expect)


def resave(vid):
    d = call("GET", f"/vouchers/{vid}")
    body = {k: d["header"].get(k) for k in ("voucher_type", "voucher_no", "voucher_date", "posting_date", "partner_id", "partner_name", "partner_address",
                                             "contact_person", "description", "currency", "exchange_rate", "bank_account_id", "header_account", "attachments_count")}
    body["post"] = True
    body["lines"] = [{"debit_account": l["debit_account"], "credit_account": l["credit_account"], "amount": l["amount"], "description": l["description"],
                      "partner_id": l["partner_id"], "job_id": None} for l in d["lines"] if not l.get("fx_adjust")]
    return body


def state():
    return call("GET", "/fx-book/state")


def dirty():
    d = state()["dirty_from"]
    return d[:10] if d else None


def cc(y, m):
    return {i["key"]: i for i in call("GET", f"/periods/{y}/{m}/close-check")["items"]}


def todo_keys():
    return [i["key"] for i in call("GET", "/todo")["items"]]


def flipped(v):
    return " ".join(sorted(f"{a.split('/')[1]}/{a.split('/')[0]}:{rest}" for a, rest in (l.split(":", 1) for l in v.split())))


def curs():
    return [(c["currency"], c["dirty_from"][:10]) for c in state()["currencies"]]


if step == "run":
    cid = call("POST", "/companies", {"code": "T112", "name": "Don vi thu dau can tinh lai rieng tung loai tien", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "NCC ngoai te", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"],
                              [["VCB-USD", "0011000911", "Vietcombank", "1122", "USD"], ["VCB-EUR", "0011000912", "Vietcombank", "1122", "EUR"]]))
    usd = int(sql(f"select id from bank_accounts where company_id = {cid} and currency = 'USD'"))
    eur = int(sql(f"select id from bank_accounts where company_id = {cid} and currency = 'EUR'"))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    call("PUT", "/system/settings", {"fx_rate_mode": "book"})

    # Nhập tuần tự: USD thu 01/03, trả 10/03; EUR thu 02/03, trả 08/03, trả 20/03.
    vou("BC", "2026-03-01", [("1122", "4111", 10000, None)], 25000, usd, "1122")
    bn10 = vou("BN", "2026-03-10", [("331", "1122", 500, ncc)], 25500, usd, "1122")
    vou("BC", "2026-03-02", [("1122", "4111", 3000, None)], 27000, eur, "1122", cur="EUR")
    vou("BN", "2026-03-08", [("331", "1122", 100, ncc)], 27200, eur, "1122", cur="EUR")
    bn20 = vou("BN", "2026-03-20", [("331", "1122", 200, ncc)], 27500, eur, "1122", cur="EUR")
    check(dirty() is None and curs() == [], "nhập tuần tự: không đánh dấu")

    # 1) USD lùi ngày 05/03, EUR lùi ngày 15/03 → mỗi loại tiền một ngày; ngày chung = sớm nhất.
    vou("BC", "2026-03-05", [("1122", "4111", 2000, None)], 26500, usd, "1122")
    vou("BC", "2026-03-15", [("1122", "4111", 1000, None)], 28000, eur, "1122", cur="EUR")
    check(curs() == [("USD", "2026-03-05"), ("EUR", "2026-03-15")] and dirty() == "2026-03-05", f"dấu theo loại tiền: USD 05/03, EUR 15/03 ({curs()}, {dirty()})")
    t = next(i for i in call("GET", "/todo")["items"] if i["key"] == "fx-book")
    check("USD từ 05/03/2026" in t["title"] and "EUR từ 15/03/2026" in t["title"], f"việc cần làm nêu từng loại tiền ({t['title']})")
    # Kiểm tra trước khoá sổ tháng 03: USD từ 05/03 (05, 10) + EUR từ 15/03 (15, 20) = 4 — phiếu EUR 08/03 không tính (trước 083: 5).
    c = cc(2026, 3)["fx-book"]
    check(c["severity"] == "high" and c["count"] == 4, f"kiểm tra khoá sổ: 4 chứng từ cần tính lại ({c["severity"]}, {c["count"]})")

    # 2) Tính lại riêng EUR từ 15/03: chỉ chứng từ EUR, chỉ xoá dấu EUR.
    p = recalc("2026-03-15", False, cur="EUR")
    check([x["voucher_id"] for x in p["changed"]] == [bn20] and p["currency"] == "EUR" and p["dirty_from"].startswith("2026-03-15"),
          f"xem trước EUR: chỉ phiếu trả EUR 20/03 đổi ({p['changed']})")
    check(curs() == [("USD", "2026-03-05"), ("EUR", "2026-03-15")], "xem trước có thay đổi: giữ dấu")
    p = recalc("2026-03-15", True, cur="eur")
    check(p["currency"] == "EUR" and curs() == [("USD", "2026-03-05")] and dirty() == "2026-03-05", f"tính lại EUR: chỉ còn dấu USD ({curs()})")
    c = cc(2026, 3)["fx-book"]
    check(c["count"] == 2, f"kiểm tra khoá sổ: còn 2 chứng từ USD ({c['count']})")
    # Xem trước EUR không còn gì đổi: không đụng dấu USD.
    check(recalc("2026-03-01", False, cur="EUR")["changed"] == [] and curs() == [("USD", "2026-03-05")], "xem trước EUR không đổi gì: dấu USD giữ nguyên")

    # 3) Tính lại USD → hết dấu.
    p = recalc("2026-03-05", False, cur="USD")
    check([x["voucher_id"] for x in p["changed"]] == [bn10], f"xem trước USD: chỉ phiếu trả USD 10/03 ({p['changed']})")
    recalc("2026-03-05", True, cur="USD")
    check(dirty() is None and curs() == [] and sql(f"select count(*) from fx_book_dirty where company_id = {cid}") == "0", "tính lại USD: hết dấu")
    check(cc(2026, 3)["fx-book"]["severity"] == "ok" and "fx-book" not in todo_keys(), "kiểm tra khoá sổ / việc cần làm: đã khớp")

    # 4) Tính lại mọi loại tiền một khoảng: dấu trong khoảng chuyển sang sau khoảng, từng loại tiền.
    vou("BC", "2026-03-04", [("1122", "4111", 500, None)], 26000, usd, "1122")
    vou("BC", "2026-03-03", [("1122", "4111", 500, None)], 27800, eur, "1122", cur="EUR")
    check(curs() == [("EUR", "2026-03-03"), ("USD", "2026-03-04")], f"đánh dấu lại EUR 03/03, USD 04/03 ({curs()})")
    recalc("2026-03-01", True, to="2026-03-03")
    check(curs() == [("EUR", "2026-03-04"), ("USD", "2026-03-04")], f"tính 01–03/03 mọi loại tiền: EUR chuyển sang 04/03, USD giữ 04/03 ({curs()})")
    recalc("2026-03-01", True)
    check(dirty() is None and curs() == [] and recalc("2026-03-01", False)["changed"] == [], "tính lại mọi loại tiền: hết dấu, không còn gì đổi")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"),
          sql("select count(*) from fx_book_state"), sql("select count(*) from fx_book_dirty"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
