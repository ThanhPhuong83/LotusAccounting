import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
from decimal import Decimal, ROUND_HALF_UP
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-FX-BOOK-DIRTY-CUR (082): dấu "cần tính lại" chỉ khi có chứng từ CÙNG LOẠI TIỀN về sau.
# (Phần trợ giúp chép từ t090.) Thử live ERP-GAPS A1: tỷ giá ghi sổ "cần tính lại" (072) — đánh dấu khi xoá / ghi lùi ngày / cùng ngày / bỏ ghi sổ / huỷ / số dư đầu kỳ ngoại tệ,
# không đánh dấu khi nhập tuần tự hoặc đơn vị dùng tỷ giá giao dịch; kiểm tra trước khoá sổ + việc cần làm; tính lại xoá dấu (cả xem trước không đổi gì),
# tính một khoảng chuyển dấu sang sau khoảng; bút toán huỷ sao lại đúng phiếu gốc sau khi tính lại (triệt tiêu trên sổ cái), huỷ cùng ngày, bút toán huỷ bị sửa tay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state107.json")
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


def recalc(frm, apply, to=None, expect=200):
    return call("POST", "/fx-book/recalc", {"from": frm, "to": to, "apply": apply}, expect=expect)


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


if step == "run":
    cid = call("POST", "/companies", {"code": "T107", "name": "Don vi thu dau can tinh lai theo loai tien", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "NCC ngoai te", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"],
                              [["VCB-USD", "0011000901", "Vietcombank", "1122", "USD"], ["VCB-EUR", "0011000902", "Vietcombank", "1122", "EUR"]]))
    usd = int(sql(f"select id from bank_accounts where company_id = {cid} and currency = 'USD'"))
    eur = int(sql(f"select id from bank_accounts where company_id = {cid} and currency = 'EUR'"))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    call("PUT", "/system/settings", {"fx_rate_mode": "book"})

    # 1) USD: thu 01/03, trả NCC 10/03 (nhập tuần tự — không đánh dấu).
    vou("BC", "2026-03-01", [("1122", "4111", 10000, None)], 25000, usd, "1122")
    bn = vou("BN", "2026-03-10", [("331", "1122", 500, ncc)], 25500, usd, "1122")
    check(dirty() is None, "USD nhập tuần tự: không đánh dấu")

    # 2) EUR lùi ngày trước phiếu USD 10/03 → không liên quan, không đánh dấu (trước 082: đánh dấu 05/03).
    vou("BC", "2026-03-05", [("1122", "4111", 3000, None)], 27000, eur, "1122", cur="EUR")
    check(dirty() is None, f"EUR ghi trước chứng từ USD về sau: không đánh dấu ({dirty()})")
    bne = vou("BN", "2026-03-08", [("331", "1122", 200, ncc)], 27500, eur, "1122", cur="EUR")
    check(dirty() is None, "EUR nhập tuần tự: không đánh dấu")

    # 3) EUR lùi ngày trước phiếu EUR 08/03 → đánh dấu; tính lại chỉ đổi phiếu EUR.
    vou("BC", "2026-03-06", [("1122", "4111", 1000, None)], 28000, eur, "1122", cur="EUR")
    check(dirty() == "2026-03-06", f"EUR lùi ngày trước phiếu EUR 08/03: đánh dấu ({dirty()})")
    p = recalc("2026-03-06", False)
    check([c["voucher_id"] for c in p["changed"]] == [bne], f"xem trước: chỉ phiếu trả EUR đổi ({p['changed']})")
    recalc("2026-03-06", True)
    check(dirty() is None, "tính lại: xoá dấu")

    # 4) USD lùi ngày trước phiếu USD 10/03 → vẫn đánh dấu như cũ.
    bc7 = vou("BC", "2026-03-07", [("1122", "4111", 2000, None)], 26500, usd, "1122")
    check(dirty() == "2026-03-07", f"USD lùi ngày: đánh dấu ({dirty()})")
    p = recalc("2026-03-07", False)
    check([c["voucher_id"] for c in p["changed"]] == [bn], f"xem trước: chỉ phiếu trả USD đổi ({p['changed']})")
    recalc("2026-03-01", True)
    check(dirty() is None, "tính lại: xoá dấu")

    # 5) Xoá chứng từ EUR cuối cùng → không còn chứng từ EUR về sau: không đánh dấu (dù có phiếu USD 10/03).
    call("DELETE", f"/vouchers/{bne}")
    check(dirty() is None, f"xoá phiếu EUR cuối cùng: không đánh dấu ({dirty()})")
    call("POST", f"/vouchers/{bc7}/unpost")
    check(dirty() == "2026-03-07", "bỏ ghi sổ USD 07/03: đánh dấu")
    recalc("2026-03-01", True)

    # 6) Số dư đầu kỳ: EUR → đánh dấu từ chứng từ EUR đầu tiên (05/03), không phải chứng từ ngoại tệ đầu tiên (01/03); loại tiền chưa có chứng từ: không đánh dấu.
    sql(f"insert into opening_balances(company_id, account, debit, credit, debit_fc, credit_fc, currency) values ({cid}, '1122', 2700000, 0, 100, 0, 'EUR')")
    check(dirty() == "2026-03-05", f"số dư đầu kỳ EUR: đánh dấu từ chứng từ EUR đầu tiên 05/03 ({dirty()})")
    recalc("2026-03-05", True)
    sql(f"insert into opening_balances(company_id, account, partner_id, debit, credit, debit_fc, credit_fc, currency) values ({cid}, '131', {ncc}, 170000, 0, 1000, 0, 'JPY')")
    check(dirty() is None, "số dư đầu kỳ JPY (chưa có chứng từ JPY): không đánh dấu")
    # Đổi loại tiền dòng số dư đầu kỳ JPY → USD: đánh dấu theo loại mới (USD từ 01/03).
    sql(f"update opening_balances set currency = 'USD', debit = 2500000, debit_fc = 100 where company_id = {cid} and currency = 'JPY'")
    check(dirty() == "2026-03-01", f"đổi dòng số dư đầu kỳ sang USD: đánh dấu từ 01/03 ({dirty()})")
    recalc("2026-03-01", True)
    check(dirty() is None and recalc("2026-03-01", False)["changed"] == [], "tính lại xong")
    print("XONG", state())

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"),
          sql("select count(*) from fx_book_state"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
