import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (100): thoái vốn MẤT QUYỀN KIỂM SOÁT — M mua 80% S (01/2026, giá 800 tr = 80% VCSH 1.000 tr); S lãi 100 tr (03), 30/06 M bán 50% thu 700 tr
# (sổ riêng: lãi 200 tr, còn giá phí 300 tr chuyển 222), còn 30% → công ty liên kết; S lãi thêm 100 tr (09). Kỳ vọng: B01 31/12 không cộng S, 252 = 30% ×
# 1.100 + 30% × 100 = 360 tr, LNST = 80 + 150 (lãi thoái vốn hợp nhất 700 − 50% × 1.100) + 30 = 260 tr, cân; B02 năm: lãi tài chính 200 → 150, phần lãi
# liên kết 30 tr, CĐKKS 20 tr, công ty mẹ 260 tr; B02 6 tháng cuối chỉ 30 tr; kiểm các ràng buộc khi ghi.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state133.json")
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
    ok = code == expect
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


COLS = ["Số chứng từ", "Ngày chứng từ", "Mã nhà cung cấp", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán", "Chứng từ nhập",
        "Mã hàng", "Nội dung chi phí", "Số tiền", "Thuế suất GTGT", "Phân bổ theo", "Loại tiền", "Tỷ giá"]




def company(code, name, tax):
    return call("POST", "/companies", {"code": code, "name": name, "tax_code": tax, "address": None, "phone": None, "email": None, "director": None,
                                       "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]


def pk(date, debit, credit, amount, desc, partner=None):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]})["id"]


M = 1_000_000

if step == "run":
    m = company("T133M", "Cong ty me M", "0101000051"); st["cids"] = [m]; save()
    s = company("T133S", "Cong ty con S", "0101000052"); st["cids"] = [m, s]; save()
    H["X-Company-Id"] = str(m)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Mã số thuế"], [["CTS", "Cong ty con S", "x", "0101000052"]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 2_000 * M, ""], ["4111", "", 2_000 * M]]))
    ps = int(sql(f"select id from partners where company_id = {m} and code = 'CTS'"))
    pk("2026-01-02", "221", "1111", 800 * M, "Mua 80% S", ps)
    # 30/06 bán 50% (giá phí 500 tr) thu 700 tr; phần còn lại 300 tr chuyển sang đầu tư vào công ty liên kết.
    pk("2026-06-30", "1111", "221", 500 * M, "Ban 50% S - gia phi", ps)
    pk("2026-06-30", "1111", "515", 200 * M, "Ban 50% S - lai")
    pk("2026-06-30", "222", "221", 300 * M, "Con 30% S thanh lien ket", ps)
    H["X-Company-Id"] = str(s)
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 1_000 * M, ""], ["4111", "", 1_000 * M]]))
    pk("2026-03-01", "1111", "711", 100 * M, "Lai truoc thoai von")
    pk("2026-09-01", "1111", "711", 100 * M, "Lai sau thoai von")
    H.pop("X-Company-Id", None)
    call("POST", "/consolidation-links", {"parent_company_id": m, "subsidiary_company_id": s, "ownership_percent": 80, "acquisition_date": "2026-01-01",
                                          "investment_cost": None, "equity_at_acquisition": 1_000 * M, "goodwill_years": 10, "method": "full"})
    link = next(x["id"] for x in call("GET", "/consolidation-links") if x["parent_company_id"] == m and x["subsidiary_company_id"] == s)
    ids = f"{m},{s}"

    def rep(code, frm="2026-01-01", to="2026-12-31"):
        r = call("GET", f"/reports/financial-combined?code={code}&from={frm}&to={to}&companies={ids}&eliminate=true")
        return {x["code"]: x for x in r["lines"] if x["code"]}, r

    # Trước khi ghi thoái vốn: 30/06 vẫn hợp nhất đầy đủ.
    B1, _ = rep("B01", to="2026-06-29")
    check(B1["429"]["consolidated"] == 220 * M and B1["251"]["consolidated"] == 0, "trước thoái vốn: hợp nhất đầy đủ, CĐKKS 20% × 1.100 tr = 220 tr")

    # Ràng buộc khi ghi.
    call("POST", f"/consolidation-links/{link}/changes", {"change_date": "2026-06-30", "ownership_percent": 80, "consideration": 0, "loses_control": True}, expect=400)
    call("POST", f"/consolidation-links/{link}/changes", {"change_date": "2026-06-30", "ownership_percent": 0, "consideration": 0}, expect=400)
    call("POST", f"/consolidation-links/{link}/changes", {"change_date": "2026-06-30", "ownership_percent": 30, "consideration": 700 * M, "loses_control": True,
                                                         "note": "Ban 50%"})
    call("POST", f"/consolidation-links/{link}/changes", {"change_date": "2026-08-01", "ownership_percent": 40, "consideration": 0}, expect=400)
    call("POST", f"/consolidation-links/{link}/changes", {"change_date": "2026-05-01", "ownership_percent": 10, "consideration": 0, "loses_control": True}, expect=400)
    ch = call("GET", f"/consolidation-links/{link}/changes")
    check(len(ch) == 1 and ch[0]["loses_control"] is True, "ghi một lần thoái vốn mất quyền kiểm soát; sau đó / lần thứ hai / tỷ lệ không giảm → từ chối")

    B1, r = rep("B01")
    v = {k: B1[k]["consolidated"] for k in ("251", "252", "421b", "429", "270", "440")}
    print("   B01:", v, [c["code"] for c in r["companies"]])
    check([c["code"] for c in r["companies"]] == ["T133M"] and any("không còn là công ty con" in w for w in r["warnings"]), "B01 31/12: không cộng S (cảnh báo)")
    check(v["251"] == 0 and v["252"] == 360 * M and v["429"] == 0, "B01: khoản đầu tư còn lại theo vốn chủ sở hữu 360 tr (30% × 1.100 + 30% × 100), không còn CĐKKS")
    check(v["421b"] == 260 * M and v["270"] == v["440"] == 2_260 * M, f"B01: LNST 260 tr = 80 + 150 (lãi thoái vốn hợp nhất) + 30; cân {v['270']:,.0f}")
    check(any("lãi / lỗ thoái vốn hợp nhất 150.000.000" in n for n in r["elimination_notes"]), "ghi chú: lãi thoái vốn hợp nhất 150 tr")

    B2, r = rep("B02")
    v = {k: B2[k]["consolidated"] for k in ("21", "24", "60", "61", "62")}
    print("   B02:", v)
    check(v["21"] == 150 * M and v["24"] == 30 * M, "B02 năm: doanh thu tài chính 200 → 150 tr (lãi thoái vốn hợp nhất), phần lãi liên kết 30 tr")
    check(v["62"] == 20 * M and v["61"] == 260 * M and v["60"] == 280 * M, "B02 năm: kết quả S chỉ đến 30/06 — CĐKKS 20 tr, công ty mẹ 260 tr (khớp B01)")
    B2, r = rep("B02", frm="2026-07-01")
    check([c["code"] for c in r["companies"]] == ["T133M"] and B2["24"]["consolidated"] == 30 * M and B2["61"]["consolidated"] == 30 * M,
          "B02 6 tháng cuối: không cộng S, chỉ phần lãi liên kết 30 tr")
    print("XONG")

elif step == "clean":
    for cid in st.get("cids", []):
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from consolidation_links"))
    if os.path.exists(SP):
        os.remove(SP)
