import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live A5 còn (079): mẫu thư riêng cho từng loại thư nhắc — nhắc nợ khách hàng 131, phải thu nội bộ / khác 136 / 138, trả trước nhà cung cấp 331;
# hạn giao hàng / hoá đơn ghi trên giấy báo nợ trả trước. Chỉ xem trước thư (không cần máy nhận thư).
# Dọn: xoá dữ liệu công ty thử, KHÔNG xoá audit_log.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state102.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
TODAY = "2026-12-09"


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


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
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(t, date, lines, partner, header=None, bank=None, due=None, expect=200, desc="Chung tu"):
    r = call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
                                   "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1,
                                   "bank_account_id": bank, "header_account": header, "attachments_count": 0, "post": True, "due_date": due,
                                   "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": partner, "job_id": None}
                                             for d, c, a in lines]}, expect=expect)
    return r["id"] if r and "id" in r else None


def pv(pid, acc):
    return call("GET", f"/debt-reminders/preview?partnerId={pid}&account={acc}&date={TODAY}")


def tpl(kind, templates, expect=200):
    return call("PUT", f"/mail-templates/{kind}", {"templates": templates}, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T102", "name": "Don vi thu mau thu nhac", "tax_code": "0109400102", "address": "So 102 Ha Noi", "phone": "0240102",
                                      "email": "ketoan@test102.vn", "director": "Giam Doc", "chief_accountant": "Ke Toan Truong", "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Email", "Khách hàng", "Nhà cung cấp"],
                         [["KH01", "Khach hang 102", "kh01@test102.vn", "x", ""], ["NB01", "Chi nhanh noi bo 102", "nb01@test102.vn", "x", ""],
                          ["DT01", "Doi tac phai thu khac 102", "dt01@test102.vn", "x", ""], ["NCC1", "Nha cung cap tra truoc 102", "ncc1@test102.vn", "", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB", "0011000102", "Vietcombank", "1121", "VND"]]))
    bk = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    vou("PT", "2026-01-05", [("1111", "4111", 500_000_000)], None, "1111")
    vou("BC", "2026-01-05", [("1121", "4111", 200_000_000)], None, "1121", bk)
    vou("PK", "2026-09-01", [("131", "5111", 7_000_000)], pid["KH01"])                                         # 131 quá hạn
    vou("PK", "2026-10-01", [("1388", "711", 20_000_000)], pid["DT01"], due="2026-10-31")                     # 1388 quá 39 ngày
    vou("PC", "2026-11-15", [("1368", "1111", 15_000_000)], pid["NB01"], "1111", due="2026-11-30")            # 136 quá 9 ngày
    # Giấy báo nợ trả trước NCC1 ghi hạn giao hàng / hoá đơn ngay trên chứng từ.
    call("POST", "/vouchers", {"voucher_type": "BN", "voucher_date": "2026-09-15", "posting_date": "2026-09-15", "partner_id": pid["NCC1"], "description": "Tra truoc hop dong",
                               "currency": "VND", "exchange_rate": 1, "bank_account_id": bk, "header_account": "1121", "post": True, "due_date": "2026-09-10",
                               "lines": [{"debit_account": "331", "credit_account": "1121", "amount": 50_000_000, "partner_id": pid["NCC1"]}]}, expect=400)
    p1 = vou("BN", "2026-09-15", [("331", "1121", 50_000_000)], pid["NCC1"], "1121", bk, due="2026-10-20", desc="Tra truoc hop dong 102")
    r = call("GET", f"/reports/debt-aging?account=331&date={TODAY}&partnerId={pid['NCC1']}")
    pp = r["prepaid"][0]
    check(pp["voucher_id"] == p1 and pp["due_set"] and pp["due_date"][:10] == "2026-10-20" and pp["days_overdue"] == 50,
          f"hạn giao hàng ghi trên giấy báo nợ trả trước: 20/10, quá 50 ngày ({pp['due_date'][:10]}, {pp['days_overdue']})")

    # 1) Danh sách loại thư.
    kinds = call("GET", "/mail-templates")
    check([k["key"] for k in kinds] == ["debt-reminder", "other-reminder", "prepay-reminder", "invoice-request", "einvoice", "order", "quote-request"] and all(k["levels"] == 0 for k in kinds),
          "7 loại mẫu thư, chưa soạn mức nào")
    call("GET", "/mail-templates/bogus", expect=404)
    g = call("GET", "/mail-templates/other-reminder")
    keys = [f["key"] for f in g["fields"]]
    check(g["is_default"] and "bang_khoan" in keys and "loai_khoan" in keys and "bang_hoa_don" not in keys and "TK 136, 138" in g["title"],
          "mẫu phải thu khác: mặc định, trường riêng (bảng khoản, loại khoản)")
    g = call("GET", "/mail-templates/prepay-reminder")
    keys = [f["key"] for f in g["fields"]]
    check(g["is_default"] and "bang_tra_truoc" in keys and "ten_ncc" in keys and "{{bang_tra_truoc}}" in g["templates"][0]["body"], "mẫu trả trước: mặc định, trường riêng")

    # 2) Mẫu mặc định theo loại.
    x = pv(pid["DT01"], "1388")
    check("phải thu khác" in x["subject"] and "Còn phải thu" in x["html"] and "Số hoá đơn" not in x["html"] and "Doi tac phai thu khac 102" in x["html"]
          and "0011000102" in x["html"], f"1388: thư phải thu khác mặc định, không cột số hoá đơn, có tài khoản nhận tiền ({x['subject']})")
    x = pv(pid["NB01"], "136")
    check("phải thu nội bộ" in x["subject"] and x["overdue"] == 15_000_000, f"136: thư phải thu nội bộ ({x['subject']})")
    x = pv(pid["KH01"], "131")
    check("công nợ quá hạn" in x["subject"] and "Số hoá đơn" in x["html"], "131: thư nhắc nợ khách hàng như cũ")
    x = pv(pid["NCC1"], "331")
    check("giao hàng" in x["subject"] and "Tra truoc hop dong 102" in x["html"] and "20/10/2026" in x["html"] and x["template_min_days"] == 0,
          "331: thư trả trước theo mẫu mặc định")

    # 3) Soạn mẫu phải thu khác 2 mức; trường của loại khác bị chặn.
    tpl("other-reminder", [{"min_days": 0, "subject": "Nhac {{ten_khach}}", "body": "x"}], expect=400)
    tpl("other-reminder", [{"min_days": 0, "subject": "{{bang_khoan}}", "body": "x"}], expect=400)
    tpl("other-reminder", [{"min_days": 0, "subject": "Nhắc nhẹ {{loai_khoan}} TK {{tai_khoan}}", "body": "Kính gửi {{ten_doi_tuong}}\n\n{{bang_khoan}}\n\n{{chu_ky}}"},
                           {"min_days": 30, "subject": "Nhắc lần cuối {{loai_khoan}} {{tong_qua_han}}", "body": "Gửi {{ten_doi_tuong}} ({{ma_doi_tuong}})\n\n{{bang_khoan}}"}])
    x = pv(pid["DT01"], "1388")
    check(x["subject"] == "Nhắc lần cuối phải thu khác 20.000.000" and x["template_min_days"] == 30
          and "Gửi Doi tac phai thu khac 102 (DT01)" in x["html"], f"DT01 quá 39 ngày → mức từ 30 ngày ({x['subject']})")
    x = pv(pid["NB01"], "1368")
    check(x["subject"] == "Nhắc nhẹ phải thu nội bộ TK 1368" and x["template_min_days"] == 0, f"NB01 quá 9 ngày → mức mặc định ({x['subject']})")
    x = pv(pid["KH01"], "131")
    check("công nợ quá hạn" in x["subject"], "mẫu phải thu khác không ảnh hưởng thư nhắc nợ khách hàng")
    kinds = {k["key"]: k["levels"] for k in call("GET", "/mail-templates")}
    check(kinds == {"debt-reminder": 0, "other-reminder": 2, "prepay-reminder": 0, "invoice-request": 0, "einvoice": 0, "order": 0, "quote-request": 0}, f"số mức theo loại ({kinds})")
    check("other-reminder: 2 mức" in sql(f"select string_agg(detail, ' ') from audit_log where company_id = {cid} and entity = 'mail_templates'"), "nhật ký lưu mẫu theo loại")

    # 4) Mẫu trả trước tuỳ chỉnh + xem thử.
    tpl("prepay-reminder", [{"min_days": 0, "subject": "{{ten_don_vi}} đề nghị {{ten_ncc}} giao hàng", "body": "{{bang_tra_truoc}}\n\nTổng {{tong_tra_truoc}}"}])
    x = pv(pid["NCC1"], "331")
    check(x["subject"] == "Don vi thu mau thu nhac đề nghị Nha cung cap tra truoc 102 giao hàng" and "Tổng 50.000.000" in x["html"],
          f"331 dùng mẫu trả trước của đơn vị ({x['subject']})")
    t = call("POST", "/mail-templates/prepay-reminder/preview", {"partner_id": pid["NCC1"], "date": TODAY, "subject": "Thử {{ma_ncc}}", "body": "{{so_khoan}} khoản"})
    check(t["subject"] == "Thử NCC1" and "1 khoản" in t["html"] and t["overdue"] == 50_000_000, "xem thử mẫu trả trước đang soạn")
    call("POST", "/mail-templates/prepay-reminder/preview", {"partner_id": pid["NCC1"], "subject": "x", "body": "{{ten_khach}}"}, expect=400)
    call("POST", "/mail-templates/prepay-reminder/preview", {"partner_id": pid["DT01"], "subject": "x", "body": "y", "account": "1388"}, expect=400)
    t = call("POST", "/mail-templates/other-reminder/preview", {"partner_id": pid["NB01"], "date": TODAY, "subject": "{{loai_khoan}}", "body": "y", "account": "136"})
    check(t["subject"] == "phải thu nội bộ" and t["overdue"] == 15_000_000, "xem thử mẫu phải thu khác với TK 136")
    t = call("POST", "/mail-templates/debt-reminder/preview", {"partner_id": pid["KH01"], "date": TODAY, "subject": "{{ten_khach}}", "body": "y"})
    check(t["subject"] == "Khach hang 102", "xem thử mẫu nhắc nợ khách hàng (URL cũ) như trước")

    # 5) Trở về mặc định.
    tpl("other-reminder", [])
    check(call("GET", "/mail-templates/other-reminder")["is_default"] and "phải thu khác" in pv(pid["DT01"], "1388")["subject"], "danh sách trống → mẫu mặc định")
    print("ALL OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from mail_templates where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
