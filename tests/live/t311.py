import datetime, io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: agent Soát sổ, khoá kỳ — mục kiểm tra chưa đạt kèm chứng từ gây ra, tự đóng khi sửa xong, mở lại khi hỏng thêm; biến động so với ba tháng trước; hoá đơn dịch vụ còn thiếu; khoá sổ thì đóng hết;
# AI giải thích (máy chủ giả cổng 9559), số bịa thì bỏ. Ngày tính theo tháng trước của hôm nay. Chạy: python tests/live/t311.py run | clean (run ui: đợi Enter — ui/erp-317-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state311.json")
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


from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
A = "close-review"
asked = []


class Ai(BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def do_POST(self):
        req = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        t = req["messages"][-1]["content"]
        asked.append(t if isinstance(t, str) else " ".join(x.get("text", "") for x in t))
        out = [{"account": "6427", "reason": "Chi sửa văn phòng 60.000.000 theo hợp đồng"}, {"account": "6428", "reason": "Giảm 99% do bịa"}]
        b = json.dumps({"choices": [{"message": {"role": "assistant", "content": json.dumps({"items": out})}, "finish_reason": "stop"}], "usage": {"prompt_tokens": 80, "completion_tokens": 15}}).encode()
        self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)


def put(expect=200, **cfg):
    return call("PUT", f"/agents/settings/{A}", {"enabled": True, "mode": "suggest", "run_as": st["me"], "interval_minutes": 1440, "config": {"current_from_day": 0, **cfg}}, expect=expect)


def run():
    call("POST", f"/agents/settings/{A}/run", {})
    for _ in range(300):
        time.sleep(0.15)
        r = call("GET", f"/agents/runs?agent={A}")
        if r and r[0]["status"] != "running" and not next(x for x in call("GET", "/agents")["agents"] if x["code"] == A)["running"]:
            return r[0]
    check(False, "agent chạy quá lâu")


def items(status="open"):
    """Khoá mục (phần sau tháng) → việc, đọc qua CSDL để lấy khoá."""
    keys = dict(x.split("|") for x in sql(f"select id || '|' || split_part(item_key, ':', 2) from agent_items where company_id = {st['cid']} and status = '{status}'").split("\n") if x)
    return {keys[str(i["id"])]: i for i in call("GET", f"/agents/items?agent={A}&status={status}") if str(i["id"]) in keys}


def m(k, d=15):
    """Ngày d của tháng thứ k trước tháng này."""
    t = datetime.date.today().replace(day=1)
    for _ in range(k):
        t = (t - datetime.timedelta(days=1)).replace(day=1)
    return t.replace(day=d).isoformat()


def vch(t, date, dr, cr, amount, partner=None, desc="x", post=True):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None,
        "description": desc, "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": post,
        "lines": [{"debit_account": dr, "credit_account": cr, "amount": amount, "description": desc, "partner_id": partner, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]


if step == "run":
    threading.Thread(target=ThreadingHTTPServer(("127.0.0.1", 9559), Ai).serve_forever, daemon=True).start()
    cid = call("POST", "/companies", {"code": "T311", "name": "Don vi thu soat so", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": m(5, 1), "is_active": True})["id"]
    st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
    H["X-Company-Id"] = str(cid)
    put(min_percent=1, expect=400); put(min_change=1, expect=400); put(current_from_day=40, expect=400); put()
    r = run(); check(r["found"] == 0 and "Không có kỳ nào cần soát" in r["message"], "tháng trước chưa có chứng từ: không có gì để soát")
    viet = call("POST", "/partners", {"code": "VT", "name": "Vien thong", "tax_code": None, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    for k in (4, 3, 2):
        vch("PT", m(k, 2), "1111", "4111", 100000000, desc="Gop von")
        vch("PK", m(k), "6427", "331", 20000000, viet, f"Cuoc vien thong {k}")
        vch("PC", m(k), "6428", "1111", 5000000, desc="Thue van phong")
    # Tháng trước: nháp, tồn kho ghi thẳng sổ cái, 6427 tăng, 6428 chưa có, viễn thông chưa có hoá đơn
    d1 = vch("PC", m(1), "6427", "1111", 1000000, desc="Nhap chua ghi", post=False)
    s1 = vch("PK", m(1), "1561", "4111", 7000000, desc="Ghi thang 156")
    vch("PC", m(1), "6427", "1111", 60000000, desc="Sua van phong theo hop dong")
    # Dữ liệu cũ thiếu đối tượng (nay phần mềm không cho ghi): chèn thẳng một cặp bút toán.
    for ac, ct, dr, cr in (("131", "4111", 900000, 0), ("4111", "131", 0, 900000)):
        sql(f"insert into ledger_entries(company_id, voucher_id, line_id, voucher_type, voucher_no, voucher_date, posting_date, account, contra_account, debit, credit, currency, description) "
            f"select v.company_id, v.id, l.id, v.voucher_type, v.voucher_no, v.voucher_date, v.posting_date, '{ac}', '{ct}', {dr}, {cr}, 'VND', 'thieu doi tuong' from vouchers v join voucher_lines l on l.voucher_id = v.id where v.id = {s1}")
    r = run(); xs = items()
    check({"drafts", "stock-gl", "partner-gl", "change", "bills"} <= set(xs), f"nêu đủ việc ({sorted(xs)}; {r['message']})")
    check(xs["drafts"]["level"] == "high" and xs["drafts"]["payload"]["docs"][0]["voucher_id"] == d1 and "Ghi sổ chứng từ đúng" in xs["drafts"]["detail"], "chứng từ nháp: nêu chứng từ, cách sửa")
    check(xs["stock-gl"]["payload"]["docs"][0]["voucher_id"] == s1 and "không qua phiếu kho" in xs["stock-gl"]["detail"], "tồn kho lệch sổ cái: chỉ đúng bút toán ghi thẳng 1561")
    check("TK 131" in xs["partner-gl"]["payload"]["docs"][0]["text"], "công nợ thiếu đối tượng: nêu chứng từ")
    c = {x["account"]: x for x in xs["change"]["payload"]["rows"]}
    check((c["6427"]["kind"], float(c["6427"]["current"]), float(c["6427"]["average"]), c["6427"]["percent"]) == ("up", 60000000, 20000000, 200) and c["6427"]["docs"][0]["text"] == "Sua van phong theo hop dong", "6427 tăng 200%, kèm chứng từ lớn nhất")
    check(c["6428"]["kind"] == "missing" and c["6428"]["docs"][0]["text"] == "Thue van phong" and xs["change"]["level"] == "warn", "6428 tháng nào cũng có, tháng này chưa có")
    check("Vien thong" in xs["bills"]["payload"]["docs"][0]["text"] and float(xs["bills"]["amount"]) == 20000000, "nhà cung cấp dịch vụ chưa có hoá đơn tháng này")
    check("phải xong trước khi khoá" in r["message"], r["message"])

    # ---- Sửa xong thì tự đóng; bỏ qua; hỏng thêm thì mở lại
    call("DELETE", f"/vouchers/{d1}"); call("POST", "/agents/items/dismiss", {"ids": [xs["bills"]["id"], xs["change"]["id"]]})
    run(); check("drafts" not in items() and items("done")["drafts"]["result"] == "Đã đạt." and "bills" not in items(), "xoá nháp: việc tự đóng; việc đã bỏ qua không hiện lại")
    vch("PC", m(1), "6427", "1111", 2000000, desc="Nhap moi", post=False); run()
    check("drafts" in items(), "lại có nháp: việc mở lại")
    check(int(sql(f"select count(*) from vouchers where company_id = {cid}")) == 12, "agent không lập, không sửa chứng từ")

    # ---- AI giải thích
    sql(f"delete from agent_items where company_id = {cid}")
    put(use_ai=True); r = run(); check("Không dùng được AI" in r["message"], "chưa cấu hình AI: báo rõ")
    call("PUT", f"/admin/ai/providers/{cid}", {"kind": "openai", "model": "gpt-x", "endpoint": "http://127.0.0.1:9559/v1/chat/completions", "api_key": "k", "effort": None, "max_output_tokens": 4000, "is_active": True, "clear_key": False}, expect=(200, 204))
    run(); c = {x["account"]: x for x in items()["change"]["payload"]["rows"]}
    check("sửa văn phòng" in (c["6427"]["reason"] or "") and c["6428"]["reason"] is None, f"giữ lời giải thích đúng số liệu, bỏ lời có số bịa ({c['6427']['reason']})")
    n = len(asked); run(); check(len(asked) == n and {x["account"]: x for x in items()["change"]["payload"]["rows"]}["6427"]["reason"], "số liệu không đổi: không hỏi AI lại")

    print("XONG", cid)
    if len(sys.argv) > 2:
        print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()
    else:
        sql(f"insert into fiscal_periods(company_id, year, month, is_locked) values ({cid}, {m(1)[:4]}, {int(m(1)[5:7])}, true) on conflict (company_id, year, month) do update set is_locked = true")
        r = run(); check(items() == {} and "đã khoá sổ" in r["message"], "khoá sổ: mọi việc của tháng đóng lại")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_providers where company_id = {cid}; delete from ai_usage where company_id = {cid}; delete from agent_items where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
