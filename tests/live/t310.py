import email, email.policy, glob, io, json, shutil, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (254): agent Thu hồi công nợ — xếp mức, lý do; gửi thư có lời nhắn (máy chủ SMTP giả smtp_sink.py, cổng 2610), không nhắc dồn; lời hẹn trả giữ / thất hẹn; khiếu nại mở; việc gọi điện;
# AI viết lời nhắn (máy chủ giả cổng 9558), số bịa thì bỏ. Chạy: python tests/live/t310.py run | clean (run ui: đợi Enter — ui/erp-316-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state310.json")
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
A = "debt-collect"
HERE = os.path.dirname(os.path.abspath(__file__))
BOX = os.path.join(HERE, "mail310")
asked = []
bad_note = [False]


class Ai(BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def do_POST(self):
        req = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        t = req["messages"][-1]["content"]
        asked.append(t if isinstance(t, str) else " ".join(x.get("text", "") for x in t))
        note = "Chúng tôi sẽ tính phạt 5% sau 3 ngày nếu Quý khách không trả." if bad_note[0] else "Chúng tôi trân trọng sự hợp tác lâu dài và kính nhờ Quý khách kiểm tra các khoản dưới đây."
        b = json.dumps({"choices": [{"message": {"role": "assistant", "content": json.dumps({"note": note})}, "finish_reason": "stop"}], "usage": {"prompt_tokens": 80, "completion_tokens": 15}}).encode()
        self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)


def put(expect=200, **cfg):
    return call("PUT", f"/agents/settings/{A}", {"enabled": True, "mode": "suggest", "run_as": st["me"], "interval_minutes": 1440, "config": cfg}, expect=expect)


def run():
    call("POST", f"/agents/settings/{A}/run", {})
    for _ in range(200):
        time.sleep(0.15)
        r = call("GET", f"/agents/runs?agent={A}")
        if r and r[0]["status"] != "running" and not next(x for x in call("GET", "/agents")["agents"] if x["code"] == A)["running"]:
            return r[0]
    check(False, "agent chạy quá lâu")


def items(status="open"):
    return {i["title"].split(" ")[0]: i for i in call("GET", f"/agents/items?agent={A}&status={status}")}


def act(code, expect=200, **inp):
    return call("POST", f"/agents/items/{items()[code]['id']}/approve", {"input": inp}, expect=expect)


def party(code, name, mail=None, limit=None, phone=None):
    return call("POST", "/partners", {"code": code, "name": name, "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True, "email": mail, "credit_limit": limit, "phone": phone})["id"]


def day(n):
    return sql(f"select to_char((now() at time zone 'Asia/Ho_Chi_Minh')::date + ({n}), 'YYYY-MM-DD')")


def opening(partner, no, amount, due):
    sql(f"insert into opening_balances(company_id, account, partner_id, debit, credit) values ({st['cid']}, '131', {partner}, {amount}, 0)")
    call("POST", "/opening-invoices", {"id": None, "account": "131", "partner_id": partner, "invoice_no": no, "invoice_date": "2025-01-01", "due_date": due, "amount": amount})


def receive(partner, amount, at=0):
    return call("POST", "/vouchers", {"voucher_type": "PT", "voucher_no": None, "voucher_date": day(at), "posting_date": day(at), "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None, "description": "thu no",
        "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
        "lines": [{"debit_account": "1111", "credit_account": "131", "amount": amount, "description": "thu no", "partner_id": partner, "job_id": None, "vat_rate": None, "vat_base": None}]})


def mails():
    return [email.message_from_bytes(open(f, "rb").read(), policy=email.policy.default) for f in sorted(glob.glob(BOX + "/*.eml"), key=os.path.getmtime)]


if step == "run":
    shutil.rmtree(BOX, ignore_errors=True); os.makedirs(BOX)
    sink = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), BOX, "2610"]); time.sleep(0.5)
    threading.Thread(target=ThreadingHTTPServer(("127.0.0.1", 9558), Ai).serve_forever, daemon=True).start()
    try:
        cid = call("POST", "/companies", {"code": "T310", "name": "Don vi thu thu hoi cong no", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
        st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
        H["X-Company-Id"] = str(cid)
        call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2610, "use_tls": False, "username": None, "password_env": None, "from_address": "ketoan@t310.vn", "from_name": "Ke toan", "remind_overdue": False,
             "remind_debt": False, "remind_debt_days": 7, "notify_recurring": False, "todo_digest": False, "remind_advance": False, "remind_advance_days": 7, "remind_other": False, "remind_prepay": False, "remind_prepay_days": 7})
        k1 = party("K1", "Cong ty Mot", "k1@x.vn"); k2 = party("K2", "Cong ty Hai", None, phone="0901234567"); k3 = party("K3", "Cong ty Ba", "k3@x.vn", limit=1000000); k4 = party("K4", "Cong ty Bon", "k4@x.vn"); k5 = party("K5", "Cong ty Nam", "k5@x.vn")
        opening(k1, "101", 10000000, day(-10)); opening(k2, "102", 5000000, day(-100)); opening(k3, "103", 3000000, day(-20)); opening(k4, "104", 50000, day(-50)); opening(k5, "105", 2000000, day(5))
        put(min_days=0, expect=400); put(remind_days=100, expect=400); put(min_amount=100000, remind_days=7)

        # ---- Xếp mức, lý do
        r = run(); xs = items()
        check(sorted(xs) == ["K1", "K2", "K3"], f"nhắc khách quá hạn; bỏ khoản dưới mức tối thiểu, khoản chưa đến hạn ({r['message']})")
        check((xs["K1"]["level"], xs["K1"]["payload"]["next"]) == ("info", "email") and "lâu nhất 10 ngày" in xs["K1"]["detail"], f"K1: gửi thư ({xs['K1']['detail']})")
        check((xs["K2"]["level"], xs["K2"]["payload"]["next"]) == ("high", "call") and "chưa có email: nên gọi điện" in xs["K2"]["detail"], f"K2 quá 90 ngày, không email: gọi điện ({xs['K2']['detail']})")
        check(xs["K3"]["level"] == "high" and "Vượt hạn mức nợ" in xs["K3"]["detail"], "K3 vượt hạn mức nợ")

        # ---- Gửi thư có lời nhắn
        act("K1", expect=400); act("K1", action="send", to="khong-phai-email", expect=400)
        act("K1", action="send", to="lan@x.vn", note="Chào chị Lan,\n<b>nhờ chị</b> xem giúp.", attach=True)
        time.sleep(0.5); m = mails()[-1]; h = m.get_body(("html",)).get_content()
        check(m["To"] == "lan@x.vn" and "&lt;b&gt;nhờ chị&lt;/b&gt; xem giúp" in h and h.index("Kính gửi") < h.index("nhờ chị") < h.index("<table") and len(list(m.iter_attachments())) == 1, "thư có lời nhắn (chữ thường) sau câu chào, trước bảng, kèm biên bản")
        check("K1" not in items() and "đã gửi thư nhắc" in items("done")["K1"]["result"].lower(), "gửi xong: việc đóng")
        run()
        check("K1" not in items() and len(mails()) == 1, "chưa hết số ngày nhắc lại: không đề xuất, agent không tự gửi thư")
        sql(f"update debt_reminders set sent_at = now() - interval '8 days' where company_id = {cid}; update agent_items set decided_at = now() - interval '8 days' where company_id = {cid} and status = 'done'")
        run(); check("K1" in items() and "Đã gửi 1 thư nhắc" in items()["K1"]["detail"], "hết số ngày: đề xuất lại, nêu số thư đã gửi")

        # ---- Lời hẹn trả
        act("K1", action="promise", amount=4000000, expect=400); act("K1", action="promise", date=day(-1), amount=4000000, expect=400); act("K1", action="promise", date=day(3), amount=0, expect=400)
        act("K1", action="promise", date=day(3), amount=4000000, note="chi Lan hen")
        run(); check("K1" not in items(), "đã hẹn trả: chờ đến ngày hẹn")
        sql(f"update debt_promises set promised_date = '{day(-1)}', created_at = now() - interval '5 days' where company_id = {cid} and partner_id = {k1}")
        receive(k1, 1000000, -2)
        r = run(); x = items().get("K1")
        check(x and x["level"] == "high" and "Hẹn trả 4.000.000" in x["detail"] and "mới nhận 1.000.000" in x["detail"] and "đã hẹn thanh toán 4.000.000 đồng" in x["payload"]["note"], f"thất hẹn: báo ngay, không đợi 7 ngày ({x and x['detail']})")
        check("1 khách chưa trả đủ" in r["message"], r["message"])
        act("K3", action="promise", date=day(10), amount=3000000); receive(k3, 3000000); r = run()
        check("1 khách giữ lời" in r["message"] and sql(f"select status from debt_promises where company_id = {cid} and partner_id = {k3}") == "kept" and "K3" not in items(), "trả đủ trước hẹn: ghi nhận giữ lời")
        p = call("GET", "/debt-promises"); check(len(p) == 2 and {q["status"] for q in p} == {"kept", "broken"}, "danh sách lời hẹn")

        # ---- (LD08) Chỉ tiền về đến ngày hẹn mới tính là giữ lời
        def hen(code, *thu, huy=False):
            p = party(code, "Cong ty " + code); opening(p, code, 1000000, day(-30)); call("POST", "/debt-promises", {"partner_id": p, "date": day(1), "amount": 1000000, "note": None})
            sql(f"update debt_promises set promised_date = '{day(-6)}', created_at = now() - interval '11 days' where company_id = {cid} and partner_id = {p}")
            for d, a in thu:
                vid = receive(p, a, d)["id"]
                if huy: call("POST", f"/vouchers/{vid}/reverse", {"date": day(-5), "description": "Huy"})
            return p
        ps = {"TRE": hen("TRE", (-1, 1000000)), "DUNG": hen("DUNG", (-8, 400000), (-6, 600000)), "MAI": hen("MAI", (5, 1000000)), "HUY": hen("HUY", (-7, 1000000), huy=True)}
        run(); kq = {k: sql(f"select status || '|' || coalesce(received, 0)::int from debt_promises where company_id = {cid} and partner_id = {p}") for k, p in ps.items()}
        check(kq == {"TRE": "broken|0", "DUNG": "kept|1000000", "MAI": "broken|0", "HUY": "broken|0"}, f"trả muộn, chứng từ ngày mai, phiếu thu bị huỷ: không tính giữ lời ({kq})")
        check("TRE" not in items() and "DUNG" not in items(), "khách đã hết nợ: không nhắc")

        # ---- Khiếu nại đang mở; gọi điện; trả hết
        sql(f"insert into crm_cases(company_id, code, partner_id, subject, category, priority, channel, status, first_response_due, resolve_due) values ({cid}, 'YC1', {k1}, 'Hang loi', 'complaint', 'normal', 'phone', 'new', now(), now())")
        run(); check(items()["K1"]["payload"]["next"] == "resolve" and "khiếu nại" in items()["K1"]["detail"], "đang có khiếu nại: giải quyết trước khi nhắc")
        call("POST", "/debt-reminders/send", {"partner_id": k1, "to": None, "attach": False, "account": "131", "date": None}); run()
        check("K1" not in items() and any("Đã gửi thư nhắc ngày" in (i["result"] or "") for i in call("GET", f"/agents/items?agent={A}&status=done")), "gửi thư nhắc ở màn khác: việc tự đóng")
        act("K2", action="call", date=day(1))
        check(sql(f"select kind || '|' || partner_id || '|' || to_char(due_at at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24') from crm_activities where company_id = {cid}") == f"call|{k2}|{day(1)} 17", "tạo việc gọi điện đúng ngày")
        k7 = party("K7", "Cong ty Bay", "k7@x.vn"); opening(k7, "107", 900000, day(-5)); run(); check("K7" in items(), "khách mới quá hạn: có việc"); receive(k7, 900000); run()
        check("K7" not in items() and "không còn khoản quá hạn" in items("done")["K7"]["result"], "khách trả hết: việc tự đóng")

        # ---- AI viết lời nhắn
        sql(f"delete from agent_items where company_id = {cid}; delete from debt_reminders where company_id = {cid}")
        opening(party("K6", "Cong ty Sau", "k6@x.vn"), "106", 7000000, day(-40))
        put(use_ai=True, min_amount=100000, remind_days=7)
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "openai", "model": "gpt-x", "endpoint": "http://127.0.0.1:9558/v1/chat/completions", "api_key": "k", "effort": None, "max_output_tokens": 4000, "is_active": True, "clear_key": False}, expect=(200, 204))
        run(); x = items()["K6"]["payload"]
        check(x["note_ai"] and "trân trọng sự hợp tác" in x["note"], f"AI viết lời nhắn ({x['note']})")
        n = len(asked); run(); check(len(asked) == n and items()["K6"]["payload"]["note_ai"], "số liệu không đổi: không hỏi AI lại")
        bad_note[0] = True; sql(f"delete from agent_items where company_id = {cid}"); run(); x = items()["K6"]["payload"]
        check(not x["note_ai"] and "phạt" not in x["note"], "AI bịa con số, doạ phạt: bỏ, dùng lời nhắn soạn sẵn")
        print("XONG", cid)
        if len(sys.argv) > 2:
            bad_note[0] = False; sql(f"delete from agent_items where company_id = {cid}"); run()
            print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()
    finally:
        sink.kill()

elif step == "clean":
    cid = st.get("cid")
    shutil.rmtree(BOX, ignore_errors=True)
    if cid:
        print(sql(f"delete from ai_providers where company_id = {cid}; delete from ai_usage where company_id = {cid}; delete from agent_items where company_id = {cid}; delete from crm_activities where company_id = {cid}; delete from crm_cases where company_id = {cid}; "
                  f"delete from debt_promises where company_id = {cid}; delete from debt_reminders where company_id = {cid}; delete from mail_log where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from opening_invoices where company_id = {cid}; "
                  f"delete from opening_balances where company_id = {cid}; delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from mail_settings where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
