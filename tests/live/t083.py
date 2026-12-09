import email, email.policy, glob, io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-ADVANCE-141: theo dõi tạm ứng TK 141, hạn hoàn ứng, nhắc quá hạn, giấy thanh toán tạm ứng (hoàn ứng / thu hồi / trừ lương / chi bù).
# Cần máy chủ SMTP thử: python tests/live/smtp_sink.py tests/live/mail083 2527
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state083.json")
MAILDIR = os.path.join(os.path.dirname(SP), "mail083")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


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


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


def mails():
    out = []
    for f in sorted(glob.glob(os.path.join(MAILDIR, "*.eml"))):
        m = email.message_from_bytes(open(f, "rb").read(), policy=email.policy.default)
        body = m.get_body(preferencelist=("html", "plain"))
        out.append({"to": m["X-To"], "subject": str(m["Subject"]), "html": body.get_content() if body else ""})
    return out


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(t, date, lines, partner, header=None, bank=None, due=None, expect=200):
    r = call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
                                   "partner_address": None, "contact_person": None, "description": "Tạm ứng công tác", "currency": "VND", "exchange_rate": 1,
                                   "bank_account_id": bank, "header_account": header, "attachments_count": 0, "post": True, "due_date": due,
                                   "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": partner, "job_id": None}
                                             for d, c, a in lines]}, expect=expect)
    return r["id"] if r and "id" in r else None


def vlines(vid):
    return sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::bigint||coalesce(':'||vat_rate::int, ''), ' ' order by line_no) "
               f"from voucher_lines where voucher_id = {vid}")


def bal(acc, pid):
    return int(sql(f"select coalesce(sum(debit-credit),0)::bigint from ledger_entries where company_id = {st['cid']} and account like '{acc}%' and partner_id = {pid}"))


def links(vid):
    return sql(f"select string_agg(coalesce(invoice_voucher_id::text, 'o'||opening_invoice_id)||':'||amount::bigint, ' ' order by invoice_voucher_id) "
               f"from debt_settlements where payment_voucher_id = {vid}")


def report(date="2026-12-09"):
    r = call("GET", f"/advances?date={date}")
    return r, {x["partner_code"]: x for x in r["rows"]}


def settle(pid, date, lines, diff, advances=None, cash=None, bank=None, payroll=None, expect=200, desc=None):
    return call("POST", "/advances/settle", {"partner_id": pid, "account": None, "date": date, "description": desc, "advances": advances,
                                             "lines": [{"account": a, "amount": m, "vat_rate": r, "vat": v, "description": d, "job_id": None} for a, m, r, v, d in lines],
                                             "diff_action": diff, "cash_account": cash, "bank_account_id": bank, "payroll_account": payroll, "attachments": 2}, expect=expect)


def mail_settings(advance=True):
    call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2527, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "ketoan@test083.vn", "from_name": "Ke toan", "remind_overdue": False, "remind_debt": False,
                                   "remind_debt_days": 7, "notify_recurring": False, "remind_advance": advance, "remind_advance_days": 7})


if step == "run":
    os.makedirs(MAILDIR, exist_ok=True)
    for f in glob.glob(os.path.join(MAILDIR, "*.eml")):
        os.remove(f)
    cid = call("POST", "/companies", {"code": "T083", "name": "Don vi thu tam ung", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": "Giam Doc", "chief_accountant": "Ke Toan Truong", "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Email", "Nhân viên", "Khách hàng"],
                         [["NV01", "Nguyen Van An", "nv01@test083.vn", "x", ""], ["NV02", "Tran Thi Binh", "nv02@test083.vn", "x", ""],
                          ["NV03", "Le Van Cuong", "", "x", ""], ["KH01", "Khach hang 083", "kh01@test083.vn", "", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB", "0011000083", "Vietcombank", "1121", "VND"]]))
    bk = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    nv1, nv2, nv3, kh = pid["NV01"], pid["NV02"], pid["NV03"], pid["KH01"]
    st.update(pid=pid); save()

    # 0) Thiết lập số ngày hoàn ứng mặc định.
    s = call("GET", "/system/settings")
    check(s["advance_days"] == 30, "mặc định hoàn ứng 30 ngày")
    call("PUT", "/system/settings", {"advance_days": 0}, expect=400)
    call("PUT", "/system/settings", {"advance_days": 366}, expect=400)
    s = call("PUT", "/system/settings", {"advance_days": 20})
    check(s["advance_days"] == 20, "đổi số ngày hoàn ứng = 20")
    s = call("PUT", "/system/settings", {"fx_rate_mode": "transaction"})
    check(s["advance_days"] == 20, "lưu thiết lập khác không đổi số ngày hoàn ứng")
    check("hoàn ứng 20 ngày" in sql(f"select string_agg(detail, ' ') from audit_log where company_id = {cid}"), "nhật ký thiết lập ghi số ngày hoàn ứng")

    # 1) Vốn + các phiếu chi tạm ứng.
    vou("PT", "2026-01-05", [("1111", "4111", 500_000_000)], None, "1111")
    vou("BC", "2026-01-05", [("1121", "4111", 200_000_000)], None, "1121", bk)
    a1 = vou("PC", "2026-09-01", [("141", "1111", 10_000_000)], nv1, "1111")              # hạn 21/09 (20 ngày)
    a2 = vou("PC", "2026-11-20", [("141", "1111", 5_000_000)], nv1, "1111", due="2026-12-31")
    b1 = vou("BN", "2026-10-15", [("141", "1121", 8_000_000)], nv2, "1121", bk)             # hạn 04/11
    c1 = vou("PC", "2026-11-01", [("141", "1111", 3_000_000)], nv3, "1111")                # hạn 21/11
    vou("PC", "2026-11-05", [("141", "1111", 1_000_000)], nv3, "1111", due="2026-11-01", expect=400)
    st.update(a1=a1, a2=a2, b1=b1, c1=c1); save()
    check(call("GET", f"/vouchers/{a2}")["header"]["due_date"][:10] == "2026-12-31" and call("GET", f"/vouchers/{a1}")["header"]["due_date"] is None,
          "phiếu chi lưu hạn hoàn ứng (trống = theo số ngày mặc định)")
    # Bán chịu cho khách — sổ 131 không bị ảnh hưởng bởi số ngày hoàn ứng.
    sale = vou("PK", "2026-09-01", [("131", "5111", 7_000_000)], kh)

    r, rows = report()
    check(r["advance_days"] == 20 and set(rows) == {"NV01", "NV02", "NV03"}, f"báo cáo tạm ứng: 3 nhân viên ({sorted(rows)})")
    n1, n2, n3 = rows["NV01"], rows["NV02"], rows["NV03"]
    check(n1["balance"] == 15_000_000 and n1["overdue"] == 10_000_000 and n1["not_due"] == 5_000_000 and n1["max_days_overdue"] == 79,
          f"NV01: 15tr, quá hạn 10tr (79 ngày), chưa đến hạn 5tr ({n1['balance']}, {n1['overdue']}, {n1['not_due']}, {n1['max_days_overdue']})")
    check(n1["next_due"][:10] == "2026-12-31" and n1["is_employee"] and n1["email"] == "nv01@test083.vn", "NV01: hạn kế tiếp 31/12, là nhân viên, có email")
    check(n2["overdue"] == 8_000_000 and n2["max_days_overdue"] == 35 and n3["overdue"] == 3_000_000 and n3["max_days_overdue"] == 18,
          f"NV02 quá 35 ngày, NV03 quá 18 ngày ({n2['max_days_overdue']}, {n3['max_days_overdue']})")
    docs = {d["voucher_id"]: d for d in r["docs"]}
    check(docs[a1]["due_date"][:10] == "2026-09-21" and not docs[a1]["due_set"] and docs[a2]["due_date"][:10] == "2026-12-31" and docs[a2]["due_set"],
          "hạn từng khoản: mặc định ngày chứng từ + 20 / hạn ghi trên phiếu")
    check(docs[a1]["key"] == f"v{a1}" and docs[a1]["description"] == "Tạm ứng công tác", "khoá khoản tạm ứng + diễn giải")
    aging131 = call("GET", f"/reports/debt-aging?account=131&date=2026-12-09&partnerId={kh}")
    d131 = aging131["docs"][0]
    check(d131["voucher_id"] == sale and d131["due_date"][:10] != "2026-09-21", f"131 không dùng số ngày hoàn ứng (hạn {d131['due_date'][:10]})")

    # 2) Gia hạn / đặt lại hạn.
    call("POST", "/advances/due", {"voucher_id": a1, "due_date": "2026-08-31"}, expect=400)
    call("POST", "/advances/due", {"voucher_id": sale, "due_date": "2026-12-31"}, expect=404)
    call("POST", "/advances/due", {"voucher_id": a1, "due_date": "2026-12-15"})
    _, rows = report()
    check(rows["NV01"]["overdue"] == 0 and rows["NV01"]["not_due"] == 15_000_000, "gia hạn đến 15/12: NV01 hết quá hạn")
    check("advance-due" in sql(f"select string_agg(action, ' ') from audit_log where company_id = {cid}"), "nhật ký gia hạn")
    call("POST", "/advances/due", {"voucher_id": a1, "due_date": None})
    _, rows = report()
    check(rows["NV01"]["overdue"] == 10_000_000, "bỏ hạn riêng: về hạn mặc định, quá hạn lại")

    # 3) Việc cần làm.
    todo = {i["key"]: i for i in call("GET", "/todo")["items"]}
    t = todo.get("advance-overdue")
    check(t is not None and t["count"] == 3 and t["severity"] == "high" and t["amount"] == 21_000_000 and t["route"] == "cash/advances",
          f"việc cần làm: 3 nhân viên quá hạn hoàn ứng, 21tr ({t and (t['count'], t['severity'], t['amount'])})")
    check("Nguyen Van An" in t["detail"], "việc cần làm nêu người quá hạn lâu nhất")

    # 4) Nhắc hoàn ứng qua email.
    mail_settings(advance=True)
    ms = call("GET", "/mail/settings")
    check(ms["remind_advance"] and ms["remind_advance_days"] == 7, "thiết lập thư: bật nhắc hoàn ứng, nhắc lại sau 7 ngày")
    pv = call("GET", f"/advances/reminders/preview?partnerId={nv1}")
    check(pv["to"] == "nv01@test083.vn" and pv["count"] == 1 and pv["overdue"] == 10_000_000, f"xem trước thư NV01: 1 khoản 10tr ({pv['count']}, {pv['overdue']})")
    check("Nhắc hoàn ứng tạm ứng quá hạn" in pv["subject"] and "Don vi thu tam ung" in pv["subject"], "tiêu đề thư nhắc")
    a1no = call("GET", f"/vouchers/{a1}")["header"]["voucher_no"]
    check(a1no in pv["html"] and "10.000.000" in pv["html"] and "21/09/2026" in pv["html"], "thân thư: số chứng từ, số tiền, hạn")
    call("POST", "/advances/reminders/send", {"partner_id": nv3, "to": None}, expect=400)
    call("POST", "/advances/reminders/send", {"partner_id": kh, "to": None}, expect=400)
    s3 = call("POST", "/advances/reminders/send", {"partner_id": nv3, "to": "cuong@test083.vn"})
    check(s3["count"] == 1 and len(mails()) == 1 and mails()[0]["to"] == "<cuong@test083.vn>", f"gửi tay NV03 tới địa chỉ nhập ({mails()[0]['to'] if mails() else None})")
    run = call("POST", "/debt-reminders/run")
    check(run["sent"] == 2 and len(mails()) == 3, f"lượt nhắc tự động: gửi NV01, NV02 (NV03 vừa nhắc) ({run['sent']})")
    check({m["to"] for m in mails()} == {"<cuong@test083.vn>", "<nv01@test083.vn>", "<nv02@test083.vn>"}, "người nhận đúng")
    check(call("POST", "/debt-reminders/run")["sent"] == 0 and len(mails()) == 3, "chạy lại trong 7 ngày: không gửi lại")
    log141 = call("GET", "/debt-reminders?account=141")
    log131 = call("GET", "/debt-reminders")
    check(len(log141) == 3 and all(x["account"] == "141" for x in log141) and len(log131) == 0, "nhật ký nhắc: 3 dòng TK 141, sổ nhắc nợ 131 không lẫn")
    check(sql(f"select count(*) from mail_log where company_id = {cid} and kind = 'advance-reminder' and status = 'sent'") == "3", "nhật ký gửi thư: 3 thư advance-reminder")
    _, rows = report()
    check(rows["NV01"]["last_reminded_at"] is not None, "báo cáo có ngày nhắc gần nhất")
    mail_settings(advance=False)

    # 5) Lỗi nhập giấy thanh toán.
    settle(nv1, "2026-12-05", [], "keep", [f"v{a1}"], expect=400)
    settle(nv1, "2026-12-05", [("6428", 1_000_000, None, 0, "x")], "keep", ["v999999"], expect=400)
    settle(nv1, "2026-12-05", [("1331", 1_000_000, None, 0, "x")], "keep", [f"v{a1}"], expect=400)
    settle(nv1, "2026-12-05", [("6428", 12_000_000, None, 0, "x")], "refund", [f"v{a1}"], "1111", expect=400)
    settle(nv1, "2026-12-05", [("6428", 1_000_000, None, 0, "x")], "refund", [f"v{a1}"], "331", expect=400)
    settle(nv1, "2026-12-05", [("6428", 1_000_000, None, 0, "x")], "refund", [f"v{a1}"], "1121", expect=400)
    settle(nv1, "2026-12-05", [("6428", 1_000_000, None, 0, "x")], "payroll", [f"v{a1}"], payroll="1388", expect=400)
    check(sql(f"select count(*) from advance_settlements where company_id = {cid}") == "0" and sql(f"select count(*) from vouchers where company_id = {cid} and voucher_date >= '2026-12-01'") == "0",
          "lỗi nhập: không lập chứng từ nào")

    # 6) NV01 thanh toán khoản A1 (10tr): chi 4tr + 2tr VAT 10% → thu hồi tiền mặt 3,8tr.
    r1 = settle(nv1, "2026-12-05", [("6428", 4_000_000, None, 0, "Cong tac phi"), ("6423", 2_000_000, 10, 200_000, "Van phong pham")], "refund", [f"v{a1}"], "1111",
                desc="Thanh toan tam ung dot thang 9")
    check(r1["target"] == 10_000_000 and r1["spent"] == 6_200_000 and r1["diff_kind"] == "refund" and r1["diff_amount"] == 3_800_000 and r1["diff_voucher_type"] == "PT",
          f"giấy thanh toán 1: tạm ứng 10tr, chi 6,2tr, thu hồi 3,8tr bằng phiếu thu ({r1['spent']}, {r1['diff_amount']})")
    check(vlines(r1["voucher_id"]) == "6428/141:4000000 6423/141:2000000 1331/141:200000:10", f"phiếu kế toán: chi phí + thuế GTGT 10% ({vlines(r1['voucher_id'])})")
    check(vlines(r1["diff_voucher_id"]) == "1111/141:3800000", f"phiếu thu hồi ({vlines(r1['diff_voucher_id'])})")
    check(links(r1["voucher_id"]) == f"{a1}:6200000" and links(r1["diff_voucher_id"]) == f"{a1}:3800000", "đối trừ đích danh với A1")
    check(sql(f"select status||'|'||attachments_count||'|'||description from vouchers where id = {r1['voucher_id']}") == "posted|2|Thanh toan tam ung dot thang 9",
          "phiếu kế toán đã ghi sổ, số chứng từ gốc kèm theo, diễn giải")
    _, rows = report()
    check(rows["NV01"]["balance"] == 5_000_000 and rows["NV01"]["overdue"] == 0 and rows["NV01"]["count"] == 1, "NV01 còn A2 5tr chưa đến hạn")

    # PDF 04-TT.
    code, data = raw_get(f"/advances/settlements/{r1['id']}/pdf")
    import pypdf
    text = "\n".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(data)).pages)
    for s_ in ["GIẤY THANH TOÁN TIỀN TẠM ỨNG", "Mẫu số 04-TT", "Nguyen Van An (NV01)", "Chứng từ số " + a1no, "10.000.000", "6.200.000", "3.800.000",
               r1["diff_voucher_no"], "Người đề nghị thanh toán", "Giam Doc"]:
        check(s_ in text, f"PDF có: {s_}")

    # 7) NV02 chi quá 1,5tr: chi bù qua ngân hàng (BN), không chọn TK ngân hàng → lỗi.
    settle(nv2, "2026-12-06", [("6428", 9_500_000, None, 0, "Tiep khach")], "pay", None, "1121", expect=400)
    r2 = settle(nv2, "2026-12-06", [("6428", 9_500_000, None, 0, "Tiep khach")], "pay", None, "1121", bk)
    check(r2["diff_kind"] == "pay" and r2["diff_amount"] == 1_500_000 and r2["diff_voucher_type"] == "BN", "chi bù 1,5tr bằng báo nợ")
    check(vlines(r2["diff_voucher_id"]) == "141/1121:1500000" and links(r2["voucher_id"]) == " ".join(sorted([f"{b1}:8000000", f"{r2['diff_voucher_id']}:1500000"])),
          f"báo nợ Nợ 141/Có 1121; phiếu kế toán trừ B1 8tr + khoản chi bù 1,5tr ({links(r2['voucher_id'])})")
    check(bal("141", nv2) == 0 and bal("1121", nv2) == -1_500_000 - 8_000_000, "NV02 hết số dư tạm ứng")

    # 8) NV03 chi 1tr, phần còn lại 2tr trừ lương (PK Nợ 3341/Có 141).
    r3 = settle(nv3, "2026-12-07", [("6427", 1_000_000, None, 0, "Sua chua")], "payroll")
    check(r3["diff_kind"] == "payroll" and r3["diff_voucher_type"] == "PK" and vlines(r3["diff_voucher_id"]) == "3341/141:2000000", "trừ lương 2tr: Nợ 3341 / Có 141")
    check(links(r3["diff_voucher_id"]) == f"{c1}:2000000" and bal("141", nv3) == 0 and bal("334", nv3) == 2_000_000, "NV03 hết tạm ứng, 334 ghi nợ 2tr")

    # 9) NV01 khoản A2: chi một phần, giữ lại số dư; rồi thu hồi phần còn lại (không có khoản chi).
    r4 = settle(nv1, "2026-12-07", [("6428", 1_500_000, None, 0, "Xang xe")], "keep", [f"v{a2}"])
    check(r4["diff_kind"] == "none" and r4["diff_voucher_id"] is None and links(r4["voucher_id"]) == f"{a2}:1500000", "giữ lại số dư: chỉ phiếu kế toán")
    r, rows = report()
    d2 = [d for d in r["docs"] if d["voucher_id"] == a2][0]
    check(d2["paid"] == 1_500_000 and d2["remaining"] == 3_500_000, "A2 đã hoàn ứng 1,5tr, còn 3,5tr")
    r5 = settle(nv1, "2026-12-08", [], "refund", None, "1111")
    check(r5["voucher_id"] is None and r5["diff_voucher_type"] == "PT" and r5["target"] == 3_500_000 and links(r5["diff_voucher_id"]) == f"{a2}:3500000",
          "thu hồi không có khoản chi: chỉ phiếu thu 3,5tr")
    check(bal("141", nv1) == 0 and "NV01" not in report()[1], "NV01 hết tạm ứng")
    code, data = raw_get(f"/advances/settlements/{r5['id']}/pdf")
    text = "\n".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(data)).pages)
    check("Số tạm ứng các đợt trước chưa chi hết" in text and "3.500.000" in text, "PDF thu hồi: khoản đã hoàn ứng một phần nằm ở mục các đợt trước")

    # 10) Thanh toán khi không còn tạm ứng: chi bù toàn bộ.
    r6 = settle(nv2, "2026-12-08", [("6428", 500_000, None, 0, "Gui xe")], "pay", [], "1111")
    check(r6["target"] == 0 and r6["diff_voucher_type"] == "PC" and links(r6["voucher_id"]) == f"{r6['diff_voucher_id']}:500000" and bal("141", nv2) == 0,
          "không có tạm ứng: phiếu chi bù 500.000, 141 về 0")

    lst = call("GET", "/advances/settlements?from=2026-12-01&to=2026-12-31")
    check(len(lst) == 6 and {x["diff_kind"] for x in lst} == {"refund", "pay", "payroll", "none"}, f"danh sách giấy thanh toán: 6 ({len(lst)})")
    check(len(call("GET", f"/advances/settlements?from=2026-12-01&to=2026-12-31&partnerId={nv1}")) == 3, "lọc theo nhân viên")
    call("GET", "/advances/settlements?from=2026-12-31&to=2026-12-01", expect=400)

    # 11) Huỷ giấy thanh toán 1: xoá phiếu kế toán + phiếu thu, A1 lại phải hoàn ứng; việc cần làm còn NV01.
    call("DELETE", f"/advances/settlements/{r1['id']}")
    check(sql(f"select count(*) from vouchers where id in ({r1['voucher_id']},{r1['diff_voucher_id']})") == "0" and links(r1["voucher_id"]) == "", "huỷ: xoá chứng từ + đối trừ")
    _, rows = report()
    check(rows["NV01"]["balance"] == 10_000_000 and rows["NV01"]["overdue"] == 10_000_000, "A1 trở lại quá hạn 10tr")
    call("DELETE", f"/advances/settlements/{r1['id']}", expect=404)
    t = {i["key"]: i for i in call("GET", "/todo")["items"]}.get("advance-overdue")
    check(t is not None and t["count"] == 1 and t["amount"] == 10_000_000, "việc cần làm: còn 1 nhân viên quá hạn")
    # Sửa tay phiếu tạm ứng: hạn gửi kèm được lưu lại.
    d = call("GET", f"/vouchers/{a1}")
    body = {k: d["header"].get(k) for k in ("voucher_type", "voucher_no", "voucher_date", "posting_date", "partner_id", "partner_name", "partner_address",
                                             "contact_person", "description", "currency", "exchange_rate", "bank_account_id", "header_account", "attachments_count")}
    body.update(post=True, due_date="2026-12-20", lines=[{"debit_account": l["debit_account"], "credit_account": l["credit_account"], "amount": l["amount"],
                                                          "description": l["description"], "partner_id": l["partner_id"], "job_id": None} for l in d["lines"]])
    call("PUT", f"/vouchers/{a1}", body)
    _, rows = report()
    check(rows["NV01"]["overdue"] == 0 and call("GET", f"/vouchers/{a1}")["header"]["due_date"][:10] == "2026-12-20", "sửa phiếu chi: lưu hạn hoàn ứng mới")
    st.update(done=True); save()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from debt_reminders where company_id = {cid}; delete from mail_log where company_id = {cid}; delete from mail_settings where company_id = {cid}; "
                  f"delete from advance_settlements where company_id = {cid}; delete from debt_settlements where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
    for f in glob.glob(os.path.join(MAILDIR, "*.eml")):
        os.remove(f)
    if os.path.isdir(MAILDIR) and not os.listdir(MAILDIR):
        os.rmdir(MAILDIR)
