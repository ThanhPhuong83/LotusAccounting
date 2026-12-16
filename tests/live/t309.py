import io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (254): agent Đối chiếu ngân hàng — nhận ra khách theo số tài khoản / mã số thuế / tên, hoá đơn theo số và tiền, đối trừ luôn; phí, thói quen; chặn gần trùng, chuyển nội bộ, nộp thuế;
# mức chỉ gợi ý / tự ghi sổ; AI gợi ý (máy chủ giả trong tệp, cổng 9557). Chạy: python tests/live/t309.py run | clean (run ui: để lại việc chờ, đợi Enter — ui/erp-315-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state309.json")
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


import openpyxl
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
A = "bank-match"
asked = []


class Ai(BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def do_POST(self):
        req = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        t = req["messages"][-1]["content"]
        t = t if isinstance(t, str) else " ".join(x.get("text", "") for x in t)
        asked.append(t)
        out = [{"id": l["id"], "account": "6428" if "hoi nghi" in l["description"] else "9999", "partner_code": None, "reason": "Chi phí hội nghị"} for l in json.loads(t)["lines"]]
        b = json.dumps({"choices": [{"message": {"role": "assistant", "content": json.dumps({"lines": out})}, "finish_reason": "stop"}], "usage": {"prompt_tokens": 80, "completion_tokens": 15}}).encode()
        self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)


def put(mode="suggest", expect=200, **cfg):
    return call("PUT", f"/agents/settings/{A}", {"enabled": True, "mode": mode, "run_as": st["me"], "interval_minutes": 60, "config": {"days": 400, **cfg}}, expect=expect)


def run():
    call("POST", f"/agents/settings/{A}/run", {})
    for _ in range(200):
        time.sleep(0.15)
        r = call("GET", f"/agents/runs?agent={A}")
        if r and r[0]["status"] != "running" and not next(x for x in call("GET", "/agents")["agents"] if x["code"] == A)["running"]:
            return r[0]
    check(False, "agent chạy quá lâu")


def item(sid, status="open"):
    return next((i for i in call("GET", f"/agents/items?agent={A}&status={status}") if i["payload"].get("statement_id") == sid), None)


def lines(sid):
    """diễn giải đầy đủ → dòng gợi ý."""
    return {l["description"]: l for l in (item(sid) or {"payload": {"lines": []}})["payload"]["lines"]}


def stmt(rows, closing=None):
    """rows: (ngày, diễn giải, tiền ± , đối tác)."""
    cols = ["Ngày giao dịch", "Số tham chiếu", "Diễn giải", "Ghi nợ", "Ghi có", "Số dư", "Đối tác"]
    data = [[d, "", t, -a if a < 0 else None, a if a > 0 else None, None, c] for d, t, a, c in rows]
    if closing is not None:
        data[-1][5] = closing
    return call("POST", f"/bank-statements/import?bankAccountId={st['bank']}", files=("sk.xlsx", xlsx(cols, data), "application/octet-stream"))["id"]


def vch(t, date, dr, cr, amount, partner=None, desc="x", bank=None):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None,
        "description": desc, "currency": None, "exchange_rate": None, "bank_account_id": bank, "header_account": None, "attachments_count": 0, "post": True,
        "lines": [{"debit_account": dr, "credit_account": cr, "amount": amount, "description": desc, "partner_id": partner, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]


def party(code, name, tax=None, bank=None, cust=True):
    return call("POST", "/partners", {"code": code, "name": name, "tax_code": tax, "is_customer": cust, "is_supplier": not cust, "is_active": True, "bank_account_no": bank})["id"]


def opening(partner, account, no, amount):
    call("POST", "/opening-invoices", {"id": None, "account": account, "partner_id": partner, "invoice_no": no, "invoice_date": "2025-12-01", "due_date": "2025-12-31", "amount": amount})


if step == "run":
    threading.Thread(target=ThreadingHTTPServer(("127.0.0.1", 9557), Ai).serve_forever, daemon=True).start()
    cid = call("POST", "/companies", {"code": "T309", "name": "Don vi thu agent ngan hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
    H["X-Company-Id"] = str(cid)
    bk = lambda c, n: call("POST", "/bank-accounts", {"code": c, "account_no": n, "bank_name": "Ngan hang " + c, "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    st["bank"] = bk("VCB", "0011001234567"); other = bk("ACB", "998877665")
    a = party("KHA", "Công ty TNHH Thương mại Minh Anh", tax="0102030405", bank="19031234567890"); b = party("KHB", "Công ty Cổ phần Hoàng Gia"); n = party("NCC1", "Công ty TNHH Thép Việt Long", cust=False)
    sql(f"insert into opening_balances(company_id, account, partner_id, debit, credit) values ({cid}, '131', {a}, 30000000, 0), ({cid}, '131', {b}, 12500000, 0), ({cid}, '331', {n}, 0, 8000000)")
    opening(a, "131", "0000123", 10000000); opening(a, "131", "0000124", 20000000); opening(b, "131", "7", 12500000); opening(n, "331", "5566", 8000000)
    vch("BC", "2026-03-04", "1121", "4111", 50000000, desc="Gop von", bank=st["bank"])
    vch("BC", "2026-03-05", "1121", "131", 5000000, partner=b, desc="Hoang Gia ung truoc don hang", bank=st["bank"])
    put(mode="draft", expect=400); put(days=0, expect=400); put()

    # ---- Chỉ gợi ý
    s1 = stmt([("04/03/2026", "Gop von", 50000000, ""), ("06/03/2026", "MINH ANH TT HD 0000123", 10000000, ""), ("06/03/2026", "CK tu 19031234567890", 20000000, ""), ("06/03/2026", "Hoang Gia ung truoc don hang", 4989000, ""),
               ("07/03/2026", "Phi SMS thang 3/2026", -11000, ""), ("07/03/2026", "Chuyen den TK 998877665", -3000000, ""), ("07/03/2026", "Nop thue GTGT NSNN", -2000000, ""),
               ("08/03/2026", "Thanh toan THEP VIET LONG dot 1", -5000000, ""), ("08/03/2026", "Nop tien", 12500000, ""), ("09/03/2026", "Chi to chuc hoi nghi", -700000, "")], closing=86778000)
    r = run()
    L = lines(s1)
    check(r["status"] == "ok" and len(L) == 9 and int(sql(f"select count(*) from vouchers where company_id = {cid}")) == 2, f"khớp Góp vốn, còn 9 dòng, không lập gì ({r['message']})")
    x = L["MINH ANH TT HD 0000123"]
    check(x["sure"] and x["account"] == "131" and x["partner_id"] == a and len(x["docs"]) == 1, f"nhận ra theo tên + số hoá đơn + số tiền ({x['reason']})")
    x = L["CK tu 19031234567890"]
    check(x["sure"] and x["partner_id"] == a and "số tài khoản" in x["reason"] and "0000124" in x["reason"], f"nhận ra theo số tài khoản ({x['reason']})")
    x = L["Hoang Gia ung truoc don hang"]
    check(x["manual"] and "Gần trùng chứng từ" in x["reason"] and "11.000" in x["reason"], f"lệch phí 11.000 so với chứng từ đã ghi: không lập thêm ({x['reason']})")
    check(L["Phi SMS thang 3/2026"]["account"] == "6427" and L["Phi SMS thang 3/2026"]["sure"], "phí ngân hàng")
    check(L["Chuyen den TK 998877665"]["manual"] and L["Nop thue GTGT NSNN"]["manual"], "chuyển nội bộ, nộp ngân sách: xử lý ở màn khác")
    x = L["Thanh toan THEP VIET LONG dot 1"]
    check((x["account"], x["partner_id"], x["sure"]) == ("331", n, False), f"trả một phần: gợi ý, không tự chắc ({x['reason']})")
    x = L["Nop tien"]
    check(x["partner_id"] == b and not x["sure"] and "diễn giải không nêu tên" in x["reason"], f"chỉ đúng số tiền: cần xem ({x['reason']})")
    check(L["Chi to chuc hoi nghi"]["account"] is None, "không có căn cứ: để trống, không đoán")

    # ---- Duyệt một phần
    it = item(s1); P = lambda *ls: {"input": {"lines": [{"line_id": l["line_id"], "account": l["account"], "partner_id": l["partner_id"]} for l in ls]}}
    call("POST", f"/agents/items/{it['id']}/approve", {"input": None}, expect=400)
    call("POST", f"/agents/items/{it['id']}/approve", P(L["Nop thue GTGT NSNN"]), expect=400); call("POST", f"/agents/items/{it['id']}/approve", P(L["Chi to chuc hoi nghi"]), expect=400)
    call("POST", f"/agents/items/{it['id']}/approve", P(L["MINH ANH TT HD 0000123"], L["CK tu 19031234567890"]))
    check(sql(f"select count(*) || '|' || sum(amount) from debt_settlements where company_id = {cid} and partner_id = {a}") == "2|30000000.00", "lập báo có và đối trừ đúng hai hoá đơn")
    check(item(s1)["id"] == it["id"] and len(lines(s1)) == 7, "duyệt một phần: việc vẫn chờ, còn 7 dòng")
    ql = lambda: next(q for q in call("GET", "/agents/quality")["agents"] if q["agent"] == "bank-match"); q = ql(); check((q["total"], q["kept"], q["edited"]) == (2, 2, 0), f"hai giấy báo lập đúng gợi ý: giữ nguyên ({q})")
    call("POST", f"/agents/items/{it['id']}/approve", P(L["MINH ANH TT HD 0000123"]), expect=409)

    # ---- Thói quen + tự ghi sổ
    for d in ("01/04/2026", "01/05/2026"):
        s = stmt([(d, f"Tra cuoc FPT thang {d[3:5]} ma {d[:2]}99", -330000, "")])
        run(); l = list(lines(s).values())[0]
        call("POST", f"/agents/items/{item(s)['id']}/approve", {"input": {"lines": [{"line_id": l["line_id"], "account": "6427", "partner_id": None}]}})
        check(item(s) is None and item(s, "done"), "lập hết dòng: việc xong")
    put("auto", max_amount=15000000)
    s2 = stmt([("02/06/2026", "Tra cuoc FPT thang 06 ma 1299", -335000, ""), ("02/06/2026", "Phi quan ly tai khoan", -22000, ""), ("02/06/2026", "HOANG GIA TT HOA DON SO 7", 12500000, ""), ("03/06/2026", "Phi bao lanh", -9000000, ""), ("03/06/2026", "Tien vao khong ro", 777000, "")])
    r = run()
    L = lines(s2)
    check(sorted(L) == ["Phi bao lanh", "Tien vao khong ro"] and "ghi sổ 4" in r["message"] and "Phi SMS thang 3/2026" not in lines(s1), f"tự ghi sổ: theo thói quen, phí nhỏ, đúng hoá đơn; phí lớn và dòng lạ chờ người ({r['message']})")
    check(sql(f"select sum(amount) from debt_settlements where company_id = {cid} and partner_id = {b}") == "12500000.00", "tự đối trừ hoá đơn số 7")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and status <> 'posted'") == "0", "giấy báo đều đã ghi sổ")

    # ---- (LD02) Lịch sử của khách A không lấn số tài khoản, số hoá đơn của khách B
    ka = party("HA", "Cong ty Song Da"); kb = party("HB", "Cong ty Bien Xanh", bank="444555666"); opening_ = lambda p, no, a: (sql(f"insert into opening_balances(company_id, account, partner_id, debit, credit) values ({cid}, '131', {p}, {a}, 0)"), opening(p, "131", no, a))
    opening_(kb, "8888", 1000000); put("suggest")
    for d, ma in (("10/06/2026", "1201"), ("11/06/2026", "1202")):
        s = stmt([(d, f"THANH TOAN HD {ma} 111222333", 500000, "")]); run(); l = list(lines(s).values())[0]
        call("POST", f"/agents/items/{item(s)['id']}/approve", {"input": {"lines": [{"line_id": l["line_id"], "account": "131", "partner_id": ka}]}})
    s = stmt([("12/06/2026", "THANH TOAN HD 8888 444555666", 1000000, ""), ("13/06/2026", "THANH TOAN HD 9999 777888999", 2000000, "")]); run(); L = lines(s)
    x, y = L["THANH TOAN HD 8888 444555666"], L["THANH TOAN HD 9999 777888999"]
    check(x["partner_id"] == kb and len(x["docs"]) == 1, f"đúng số tài khoản, số hoá đơn, số tiền của B: chọn B, không theo lịch sử của A ({x['partner_name']}: {x['reason']})")
    check(not y["sure"], f"chỉ giống nội dung chung của A, không có căn cứ trực tiếp: không chọn sẵn ({y['partner_name']}: {y['reason']})")

    # ---- (LD07) Lập được giấy báo nhưng không đối trừ được: có việc để làm tiếp, thử lại không lập giấy báo thứ hai
    P2 = lambda l: {"input": {"lines": [{"line_id": l["line_id"], "account": l["account"], "partner_id": l["partner_id"]}]}}
    settle = lambda status="open": [i for i in call("GET", f"/agents/items?agent={A}&status={status}") if i["kind"] == "settle"]
    sql(f"create or replace function t309_fail() returns trigger language plpgsql as $$ begin if new.company_id = {cid} then raise exception 'dang bi chan'; end if; return new; end $$; "
        "drop trigger if exists t309_fail on debt_settlements; create trigger t309_fail before insert on debt_settlements for each row execute function t309_fail()")
    try:
        r = call("POST", f"/agents/items/{item(s)['id']}/approve", P2(x))
        check(len(settle()) == 1 and "8888" in settle()[0]["detail"] and "chưa đối trừ" in r["result"], f"duyệt tay: báo chưa đối trừ, có việc tiếp theo ({r['result']})")
        opening_(party("HC", "Cong ty Nui Do", bank="666777888"), "8889", 1700000); put("auto"); s4 = stmt([("14/06/2026", "Nui Do TT HD 8889 666777888", 1700000, "")]); run()
        check(item(s4) is None and len(settle()) == 2, f"tự ghi sổ: sao kê khớp hết vẫn còn việc đối trừ ({len(settle())})")
        n = sql(f"select count(*) from vouchers where company_id = {cid}")
        call("POST", f"/agents/items/{settle()[0]['id']}/approve", {"input": None}, expect=(400, 409)); check(len(settle()) == 2, "thử lại vẫn bị chặn: việc còn nguyên")
    finally:
        sql("drop trigger if exists t309_fail on debt_settlements; drop function if exists t309_fail()")
    call("POST", f"/agents/items/{settle()[0]['id']}/approve", {"input": None}); run()
    check(len(settle()) == 1 and sql(f"select count(*) from vouchers where company_id = {cid}") == n, "thử lại: đối trừ xong, không lập giấy báo thứ hai")
    pay = settle()[0]; call("DELETE", f"/vouchers/{pay['voucher_id']}", expect=(200, 204)); run(); check(settle() == [], "giấy báo bị xoá: việc tự đóng")

    # ---- Quy trình duyệt chặn thì để người xử lý
    call("POST", "/approval-rules", {"id": None, "name": "RBN", "doc_kind": "voucher", "doc_types": ["BN"], "min_amount": 0, "is_active": True, "note": None, "auto_post": True, "auto_submit": False,
                                     "skip_submitter": False, "auto_recurring": False, "steps": [{"name": "Ke toan truong", "user_ids": [st["me"]]}]})
    s3 = stmt([("05/06/2026", "Phi kiem dem", -15000, "")])
    r = run()
    check(item(s3) and "chưa lập được" in r["message"], f"giấy báo nợ phải duyệt: agent không lách, dòng chờ người ({r['message']})")
    sql(f"delete from approval_rules where company_id = {cid}")

    # ---- Bỏ qua sao kê; AI
    if item(s3): call("POST", "/agents/items/dismiss", {"ids": [item(s3)["id"]]})
    put("suggest", use_ai=True)
    call("PUT", f"/admin/ai/providers/{cid}", {"kind": "openai", "model": "gpt-x", "endpoint": "http://127.0.0.1:9557/v1/chat/completions", "api_key": "k", "effort": None, "max_output_tokens": 4000, "is_active": True, "clear_key": False}, expect=(200, 204))
    run()
    l = lines(s1)["Chi to chuc hoi nghi"]; l2 = lines(s2)["Tien vao khong ro"]
    check(item(s3) is None, "sao kê đã bỏ qua không hiện lại")
    check(l["ai"] and l["account"] == "6428" and not l["sure"] and l2["account"] is None, f"AI gợi ý cho dòng trống, không đánh dấu chắc; tài khoản bịa bị bỏ ({l['reason']})")
    k = len(asked); run()
    check(lines(s1)["Chi to chuc hoi nghi"]["ai"], "lượt sau giữ gợi ý AI")
    print("XONG", cid)
    if len(sys.argv) > 2:
        print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_providers where company_id = {cid}; delete from ai_usage where company_id = {cid}; delete from agent_items where company_id = {cid}; delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; "
                  f"delete from debt_settlements where company_id = {cid}; delete from bank_statements where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from opening_invoices where company_id = {cid}; "
                  f"delete from opening_balances where company_id = {cid}; delete from bank_accounts where company_id = {cid}; delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
