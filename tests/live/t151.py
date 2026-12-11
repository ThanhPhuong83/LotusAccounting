import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (sổ ngoại tệ S32-DN / S33-DN): hoá đơn bán USD, thu một phần bằng tiền mặt USD tỷ giá khác, đánh giá lại tỷ giá cuối tháng —
# sổ 131 / 1112 theo USD: tỷ giá, nguyên tệ, quy đổi, dòng đánh giá lại chỉ VNĐ, số dư luỹ kế khớp sổ cái, tổng hợp theo đối tượng, lọc đối tượng.
# Không đổi CSDL. Chạy: python -I tests/live/t151.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state151.json")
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
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


if step == "run":
    cid = call("POST", "/companies", {"code": "T151", "name": "Don vi thu so ngoai te", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng"], [["KH01", "Khach ngoai", "x"], ["KH02", "Khach VND", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    sv = call("POST", "/items", {"code": "DV151", "name": "Dich vu xuat khau", "unit": "Lần", "item_type": "service", "vat_rate": 10, "is_active": True,
                                 "cost_method": "average"})["id"]
    # Bảng tỷ giá dùng chung mọi đơn vị: chỉ thêm ngày chưa có (clean xoá đúng các ngày này).
    check(sql("select count(*) from exchange_rates where currency = 'USD' and rate_date in ('2026-11-01', '2026-11-30')") == "0", "tháng 11/2026 chưa có tỷ giá USD")
    for d, rt in (("2026-11-01", 25_000), ("2026-11-30", 26_000)):
        call("POST", "/exchange-rates", {"currency": "USD", "rate_date": d, "rate": rt})
    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_date": "2026-11-10", "posting_date": "2026-11-10", "partner_id": pid["KH01"], "header_account": "131",
                                     "currency": "USD", "exchange_rate": 25_000, "post": True, "description": "Ban dich vu USD",
                                     "invoice_series": "C26TYY", "invoice_no": "151", "invoice_date": "2026-11-10",
                                     "lines": [{"item_id": sv, "warehouse_id": None, "quantity": 1, "unit_price": 100, "vat_rate": 10}]})
    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_date": "2026-11-12", "posting_date": "2026-11-12", "partner_id": pid["KH02"], "header_account": "131",
                                     "currency": "VND", "exchange_rate": 1, "post": True, "description": "Ban VND",
                                     "invoice_series": "C26TYY", "invoice_no": "152", "invoice_date": "2026-11-12",
                                     "lines": [{"item_id": sv, "warehouse_id": None, "quantity": 1, "unit_price": 1_000_000, "vat_rate": 10}]})
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_no": None, "voucher_date": "2026-11-20", "posting_date": "2026-11-20", "partner_id": pid["KH01"],
                               "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu USD", "currency": "USD",
                               "exchange_rate": 25_500, "bank_account_id": None, "header_account": "1112", "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": None, "credit_account": "131", "amount": 50, "description": "Thu USD", "partner_id": None, "job_id": None}]})
    call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 11})

    check(call("GET", "/reports/fx-ledger/currencies?account=131") == ["USD"], "131 chỉ có USD (hoá đơn VND không vào sổ ngoại tệ)")
    r = call("GET", "/reports/fx-ledger?account=131&currency=USD&from=2026-11-01&to=2026-11-30")
    gl = sql(f"select sum(debit_fc - credit_fc)::numeric(18,2) || '|' || sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account like '131%' and trim(currency) = 'USD'")
    check(f"{r['closing']['fc']:.2f}|{int(r['closing']['vnd'])}" == gl, f"cuối kỳ khớp sổ cái: {r['closing']} / {gl}")
    rows = r["rows"]
    hds = [x for x in rows if x["voucher_type"] == "HD"]   # một dòng mỗi TK đối ứng: doanh thu 100 USD, thuế 10 USD
    hd = {"debit_fc": sum(x["debit_fc"] for x in hds), "debit": sum(x["debit"] for x in hds), "rate": hds[0]["rate"]}
    check(sorted(x["contra_account"][:4] for x in hds) == ["3331", "5113"] and all(x["rate"] == 25_000 for x in hds), "hoá đơn: 2 dòng theo TK đối ứng")
    pt = next(x for x in rows if x["voucher_type"] == "PT")
    tg = [x for x in rows if x["voucher_type"] == "TG"]
    check((hd["debit_fc"], hd["debit"], hd["rate"]) == (110, 2_750_000, 25_000), f"hoá đơn: 110 USD × 25.000 = {hd['debit']}")
    check((pt["credit_fc"], pt["rate"]) == (50, 25_500), f"thu 50 USD tỷ giá {pt['rate']}")
    check(len(tg) == 1 and tg[0]["rate"] is None and tg[0]["debit_fc"] == 0 and r["closing"]["fc"] == 60 and r["closing"]["vnd"] == 1_560_000,
          f"đánh giá lại: chỉ VNĐ, cuối kỳ 60 USD = 1.560.000 ({r['closing']})")
    check(rows[-1]["balance_fc"] == 60 and rows[-1]["balance_vnd"] == 1_560_000, "số dư luỹ kế dòng cuối = cuối kỳ")
    check([(p["partner_code"], p["close_fc"]) for p in r["partners"]] == [("KH01", 60)], "tổng hợp theo đối tượng: chỉ KH01")
    f = call("GET", f"/reports/fx-ledger?account=131&currency=USD&from=2026-11-15&to=2026-11-30&partnerId={pid['KH01']}")
    check(f["opening"] == {"fc": 110, "vnd": 2_750_000} and len(f["rows"]) == 2, f"lọc KH01 từ 15/11: đầu kỳ 110 USD, 2 dòng")
    c = call("GET", "/reports/fx-ledger?account=1112&currency=USD&from=2026-11-01&to=2026-11-30")
    check(c["closing"] == {"fc": 50, "vnd": 1_300_000} and c["partners"][0]["partner_code"] == "KH01", f"1112: 50 USD = 1.300.000 ({c['closing']})")
    call("GET", "/reports/fx-ledger?account=131&currency=VND&from=2026-11-01&to=2026-11-30", expect=400)
    call("GET", "/reports/fx-ledger?account=999&currency=USD&from=2026-11-01&to=2026-11-30", expect=400)
    print("XONG t151")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from exchange_rates where currency = 'USD' and rate_date in ('2026-11-01', '2026-11-30'); "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
