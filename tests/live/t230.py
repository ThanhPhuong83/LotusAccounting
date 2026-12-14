# Thử live: cấu hình trợ lý + kho kiến thức (186) — chung hệ thống / riêng đơn vị (tên, lời chào, gợi ý thay; hướng dẫn nối; công cụ tắt hợp lại), kiểm tra nhập,
# đọc tệp Word / PDF / .md (từ chối .doc, ảnh, UTF-8 hỏng, PDF hỏng), tài liệu chung / riêng, ghim vào chỉ dẫn (giới hạn ký tự, có che), công cụ knowledge_search
# (tìm không dấu, đúng phạm vi đơn vị), trích nguồn, kho trống không gửi công cụ. Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9558.
# Chạy: python -I tests/live/t230.py run | clean.
import datetime, io, json, os, subprocess, sys, time, urllib.request, urllib.error, uuid, zipfile
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state230.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9558, "sk-test-230-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_230.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=1, raw=False):
    headers = {"User-Agent": "t230-script", "X-Company-Id": str(company)}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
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
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return txt
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p})["token"]


def fake_log():
    if not os.path.exists(LOG):
        return []
    return [json.loads(l) for l in open(LOG, encoding="utf-8") if l.strip()]




def upload(path, name, data, token, expect=200):
    bnd = uuid.uuid4().hex
    body = (f"--{bnd}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: application/octet-stream\r\n\r\n").encode() + data + f"\r\n--{bnd}--\r\n".encode()
    req = urllib.request.Request(B + path, method="POST", data=body, headers={"Authorization": "Bearer " + token, "X-Company-Id": "1",
                                                                              "Content-Type": f"multipart/form-data; boundary={bnd}"})
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} UPLOAD {name} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] == "{" else None


def docx(paragraphs, table):
    W = 'xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"'
    ps = "".join(f"<w:p><w:r><w:t>{p}</w:t></w:r></w:p>" for p in paragraphs)
    rows = "".join("<w:tr>" + "".join(f"<w:tc><w:p><w:r><w:t>{c}</w:t></w:r></w:p></w:tc>" for c in r) + "</w:tr>" for r in table)
    xml = f'<?xml version="1.0" encoding="UTF-8"?><w:document {W}><w:body>{ps}<w:tbl>{rows}</w:tbl></w:body></w:document>'
    b = io.BytesIO()
    with zipfile.ZipFile(b, "w") as z:
        z.writestr("[Content_Types].xml", '<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"/>')
        z.writestr("word/document.xml", xml)
    return b.getvalue()


def pdf(lines):
    # PDF tối thiểu một trang, phông Helvetica, chữ ASCII.
    stream = "BT /F1 12 Tf 72 720 Td " + " ".join(f"({l}) Tj 0 -18 Td" for l in lines) + " ET"
    objs = ["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            f"<< /Length {len(stream)} >>\nstream\n{stream}\nendstream", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    out, offs = b"%PDF-1.4\n", []
    for i, o in enumerate(objs, 1):
        offs.append(len(out))
        out += f"{i} 0 obj\n{o}\nendobj\n".encode()
    x = len(out)
    out += f"xref\n0 {len(objs) + 1}\n0000000000 65535 f \n".encode() + "".join(f"{o:010d} 00000 n \n" for o in offs).encode()
    out += f"trailer\n<< /Size {len(objs) + 1} /Root 1 0 R >>\nstartxref\n{x}\n%%EOF\n".encode()
    return out


def restore(A):
    sql("delete from ai_assistant_settings; delete from ai_knowledge where title like 'T230%'")
    call("PUT", "/admin/ai/settings", {"enabled": True, "default_monthly_tokens": 0}, token=A)
    sql("delete from ai_providers where note = 't230'")


def cfg(name=None, greeting=None, sugg=None, instr=None, disabled=None, pinned=None):
    return {"assistant_name": name, "greeting": greeting, "suggestions": sugg or [], "instructions": instr, "disabled_tools": disabled or [], "pinned_max_chars": pinned}


def doc(title, content, company=None, pinned=False, active=True, kind=None, fname=None):
    return {"company_id": company, "title": title, "content": content, "source_kind": kind, "file_name": fname, "pinned": pinned, "is_active": active}


step = sys.argv[1]
if step == "run":
    if os.path.exists(LOG):
        os.remove(LOG)
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ai.py"), str(PORT), KEY, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")
        st["usage_from"] = int(sql("select coalesce(max(id), 0) from ai_usage"))
        st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log")); save()
        check(sql("select count(*) from ai_assistant_settings") == "0" and sql("select count(*) from ai_knowledge") == "0", "chưa có cấu hình / tài liệu")
        restore(A)
        cid2 = call("POST", "/companies", {"code": "T230", "name": "Don vi thu tro ly 230", "tax_code": None, "address": None, "phone": None, "email": None,
                                           "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A)["id"]
        st["cid2"] = cid2; save()
        call("PUT", "/admin/ai/providers/0", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY, "clear_key": False,
                                              "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t230"}, token=A)
        r = call("POST", "/roles", {"code": "T230R", "name": "Thu tro ly 230", "permissions": ["voucher.view", "report.view", "cat.view", "crm.view", "ai.use"]}, token=A)
        st["role"] = r["id"]; save()
        uid = call("POST", "/users", {"must_change_password": False, "username": "t230u", "full_name": "t230u", "email": None, "password": "T230@pass1",
                                      "role_id": st["role"], "is_admin": False, "is_active": True, "company_ids": [1, cid2]}, token=A)["id"]
        st["users"] = [uid]; save()
        U = login("t230u", "T230@pass1")

        # 1. Mặc định.
        d = call("GET", "/admin/ai/assistant-config", token=A)
        check(d["system"] is None and len(d["tools"]) == 23 and d["limits"]["instructions"] == 8000, "mặc định: chưa cấu hình, 23 công cụ (233: +5 CRM)")
        s = call("GET", "/assistant/status", token=U)
        check(s["assistant"]["name"] == "Trợ lý AI" and len(s["assistant"]["suggestions"]) == 5 and s["knowledge"]["documents"] == 0
              and s["tools"] == {"allowed": 21, "total": 22}, f"trạng thái mặc định (195: payroll_summary theo báo cáo lương bảo mật — chưa cấp vai trò): {s['assistant']['name']}, {s['tools']}")

        # 2. Kiểm tra nhập.
        call("PUT", "/admin/ai/assistant-config/0", cfg(sugg=[f"q{i}" for i in range(7)]), token=A, expect=400)
        call("PUT", "/admin/ai/assistant-config/0", cfg(disabled=["khong_co"]), token=A, expect=400)
        call("PUT", "/admin/ai/assistant-config/0", cfg(instr="x" * 8001), token=A, expect=400)
        call("PUT", "/admin/ai/assistant-config/0", cfg(pinned=60000), token=A, expect=400)
        call("PUT", "/admin/ai/assistant-config/999999", cfg(), token=A, expect=404)
        call("PUT", "/admin/ai/assistant-config/0", cfg(), token=U, expect=403)

        # 3. Cấu hình chung + riêng đơn vị 1.
        call("PUT", "/admin/ai/assistant-config/0", cfg("Lotus AI", "Xin chào, hỏi em về sổ sách nhé.", ["Lãi tháng này?", "Tồn quỹ?"],
                                                        "Gọi người dùng là anh/chị. Khách Công ty TNHH Thương mại An Phát liên hệ 0912345678.", ["payroll_summary"], 3000), token=A)
        call("PUT", "/admin/ai/assistant-config/1", cfg("Trợ lý Kế toán", None, [], "Riêng đơn vị 1: nêu số ngày quá hạn khi nói công nợ.", ["find_vouchers"]), token=A)
        s = call("GET", "/assistant/status", token=U)
        a = s["assistant"]
        check(a["name"] == "Trợ lý Kế toán" and a["greeting"] == "Xin chào, hỏi em về sổ sách nhé." and a["suggestions"] == ["Lãi tháng này?", "Tồn quỹ?"],
              f"đơn vị 1: tên riêng, lời chào / gợi ý theo chung: {a}")
        check(s["tools"] == {"allowed": 20, "total": 20}, f"tắt payroll_summary (chung) + find_vouchers (riêng): {s['tools']}")
        s2 = call("GET", "/assistant/status", token=U, company=cid2)
        check(s2["assistant"]["name"] == "Lotus AI" and s2["tools"]["total"] == 21, "đơn vị 2: theo chung")
        d = call("GET", "/admin/ai/assistant-config", token=A)
        c1 = next(c for c in d["companies"] if c["id"] == 1)
        check(c1["row"]["assistant_name"] == "Trợ lý Kế toán" and c1["effective"]["instructions"] == 2 and c1["effective"]["disabled_tools"] == ["find_vouchers", "payroll_summary"],
              "màn quản trị: hiệu lực đơn vị 1")
        check(d["system"]["pinned_max_chars"] == 3000 and c1["row"]["pinned_max_chars"] == 12000, "giới hạn ghim chỉ ở cấu hình chung")

        # 4. Kho kiến thức: đọc tệp.
        x = upload("/admin/ai/knowledge/extract", "Quy che cong tac phi.docx",
                   docx(["T230 Quy chế công tác phí", "Điều 3. Định mức tiền phòng nghỉ tối đa 1.000.000 đ/đêm, phải có hoá đơn."],
                        [["Chức danh", "Phụ cấp lưu trú"], ["Giám đốc", "300.000"]]), A)
        check(x["source_kind"] == "docx" and x["title"] == "Quy che cong tac phi" and "Định mức tiền phòng nghỉ" in x["content"]
              and "Giám đốc | 300.000" in x["content"] and not x["truncated"], f"đọc Word: {x['content'][:120]!r}")
        p = upload("/admin/ai/knowledge/extract", "quy-trinh.pdf", pdf(["T230 Quy trinh thanh toan", "Thanh toan tren 20 trieu phai chuyen khoan"]), A)
        check(p["source_kind"] == "pdf" and "Thanh toan tren 20 trieu phai chuyen khoan" in p["content"], f"đọc PDF: {p['content']!r}")
        t = upload("/admin/ai/knowledge/extract", "chinh-sach.md", "# T230 Chính sách\n\nChiết khấu 2% nếu trả trong 10 ngày.".encode("utf-8"), A)
        check(t["source_kind"] == "md" and t["content"].startswith("# T230"), "đọc .md")
        upload("/admin/ai/knowledge/extract", "cu.doc", b"\xd0\xcf\x11\xe0", A, expect=400)
        upload("/admin/ai/knowledge/extract", "anh.png", b"\x89PNG", A, expect=400)
        upload("/admin/ai/knowledge/extract", "sai.txt", b"Qu\xe1 \xff", A, expect=400)
        upload("/admin/ai/knowledge/extract", "x.pdf", b"%PDF-1.4 hong", A, expect=400)

        # 5. Lưu tài liệu: chung ghim (có tên đối tượng → phải che), riêng đơn vị 1 từ Word, riêng đơn vị 2.
        call("POST", "/admin/ai/knowledge", doc("", "x"), token=A, expect=400)
        call("POST", "/admin/ai/knowledge", doc("T230 x", "x", company=999999), token=A, expect=404)
        k1 = call("POST", "/admin/ai/knowledge", doc("T230 Quy chế chi tiêu chung", "Mọi khoản chi trên 5 triệu phải được giám đốc duyệt. Khách quen: Công ty TNHH Thương mại An Phát.",
                                                     pinned=True), token=A)["id"]
        k2 = call("POST", "/admin/ai/knowledge", doc("T230 Quy chế công tác phí", x["content"], company=1, kind="docx", fname=x["file_name"]), token=A)["id"]
        k3 = call("POST", "/admin/ai/knowledge", doc("T230 Quy chế đơn vị 2", "Định mức tiền phòng nghỉ đơn vị 2 là 700.000 đ/đêm.", company=cid2), token=A)["id"]
        st["docs"] = [k1, k2, k3]; save()
        lst = call("GET", "/admin/ai/knowledge", token=A)
        check(len([r for r in lst if r["title"].startswith("T230")]) == 3 and next(r for r in lst if r["id"] == k2)["company_code"] == "01", "danh sách tài liệu")
        check(call("GET", f"/admin/ai/knowledge/{k2}", token=A)["file_name"] == "Quy che cong tac phi.docx", "giữ tên tệp")
        check(call("GET", "/assistant/status", token=U)["knowledge"]["documents"] == 2 and call("GET", "/assistant/status", token=U)["tools"]["total"] == 21,
              "đơn vị 1 thấy 2 tài liệu (chung + riêng), có thêm công cụ tra kho")

        # 6. Thử tìm (quản trị).
        r = call("POST", "/admin/ai/knowledge/search", {"company_id": 1, "query": "dinh muc tien phong nghi"}, token=A)
        check(r["results"] and r["results"][0]["doc_id"] == k2 and all(h["doc_id"] != k3 for h in r["results"]), "tìm không dấu, không lẫn tài liệu đơn vị khác")
        check(r["pinned"]["used"] == 1 and r["pinned"]["documents"] == 1 and r["pinned"]["max_chars"] == 3000, "tài liệu ghim đưa vào chỉ dẫn")
        r = call("POST", "/admin/ai/knowledge/search", {"company_id": cid2, "query": "định mức tiền phòng nghỉ"}, token=A)
        check(r["results"][0]["doc_id"] == k3 and all(h["doc_id"] != k2 for h in r["results"]), "đơn vị 2 chỉ thấy tài liệu của mình + chung")

        # 7. Hỏi đáp đơn vị 1: chỉ dẫn hệ thống có tên, hướng dẫn chung + riêng (đã che), tài liệu ghim (đã che); công cụ đã tắt không gửi; tra kho kiến thức.
        n0 = len(fake_log())
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "Định mức tiền phòng nghỉ khi đi công tác là bao nhiêu?"}, token=U)
        check(r["answer"] == "Theo [Nguồn: T230 Quy chế công tác phí] đoạn 1" and r["tools"][0]["name"] == "knowledge_search", f"trả lời trích nguồn: {r['answer']}")
        reqs = fake_log()[n0:]
        sysp = reqs[0]["body"]["system"]
        sysp = sysp if isinstance(sysp, str) else " ".join(b.get("text", "") for b in sysp)
        check('"Trợ lý Kế toán"' in sysp and "<huong_dan_chung>" in sysp and "<huong_dan_don_vi>" in sysp and sysp.index("<huong_dan_chung>") < sysp.index("<huong_dan_don_vi>"),
              "chỉ dẫn: tên + hướng dẫn chung trước, đơn vị sau")
        check(sysp.index("Cách làm việc") < sysp.index("<huong_dan_chung>") and "quy tắc ở trên được ưu tiên" in sysp, "hướng dẫn đặt sau quy tắc cố định, ghi rõ cấp dưới")
        check("T230 Quy chế chi tiêu chung" in sysp and "giám đốc duyệt" in sysp and "An Phát" not in sysp and "0912345678" not in sysp and "[ĐT:KH001]" in sysp,
              "tài liệu ghim + hướng dẫn đã che")
        names = [t["name"] for t in reqs[0]["body"]["tools"]]
        check("knowledge_search" in names and "payroll_summary" not in names and "find_vouchers" not in names and len(names) == 21, f"công cụ gửi: {len(names)}")
        res = reqs[1]["body"]["messages"][-1]["content"][0]["content"]
        check("1.000.000" in res and "700.000" not in res and "T230 Quy chế công tác phí" in res, "kết quả tra kho: đúng đơn vị")
        # Đơn vị 2: theo chung, tra thấy tài liệu của đơn vị 2.
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "Định mức tiền phòng nghỉ?"}, token=U, company=cid2)
        check(r["answer"] == "Theo [Nguồn: T230 Quy chế đơn vị 2] đoạn 1", f"đơn vị 2: {r['answer']}")
        sysp2 = json.dumps(fake_log()[-2]["body"]["system"], ensure_ascii=False)
        check('Lotus AI' in sysp2 and "huong_dan_don_vi" not in sysp2, "đơn vị 2: không có hướng dẫn riêng đơn vị 1")

        # 8. Giới hạn ghim 0 → không gửi tài liệu ghim; tắt tài liệu → không gửi công cụ tra kho.
        call("PUT", "/admin/ai/assistant-config/0", cfg("Lotus AI", None, [], None, [], 0), token=A)
        n0 = len(fake_log())
        call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=U)
        sysp = json.dumps(fake_log()[n0]["body"]["system"], ensure_ascii=False)
        check("T230 Quy chế chi tiêu chung" not in sysp and "huong_dan_chung" not in sysp and "huong_dan_don_vi" in sysp, "ghim 0: không gửi tài liệu ghim; bỏ hướng dẫn chung")
        for k in (k1, k2):
            body = call("GET", f"/admin/ai/knowledge/{k}", token=A)
            call("PUT", f"/admin/ai/knowledge/{k}", doc(body["title"], body["content"], company=body["company_id"], pinned=body["pinned"], active=False), token=A)
        n0 = len(fake_log())
        call("POST", "/assistant/chat", {"conversation_id": None, "message": "Quy chế công tác phí?"}, token=U)
        names = [t["name"] for t in fake_log()[n0]["body"]["tools"]]
        check("knowledge_search" not in names and call("GET", "/assistant/status", token=U)["knowledge"]["documents"] == 0, "kho trống: không gửi công cụ tra kho")

        # 9. Xoá cấu hình riêng → theo chung; xoá tài liệu; nhật ký.
        call("DELETE", "/admin/ai/assistant-config/1", token=A)
        call("DELETE", "/admin/ai/assistant-config/1", token=A, expect=404)
        check(call("GET", "/assistant/status", token=U)["assistant"]["name"] == "Lotus AI", "xoá cấu hình riêng: theo chung")
        call("DELETE", f"/admin/ai/knowledge/{k3}", token=A)
        call("DELETE", f"/admin/ai/knowledge/{k3}", token=A, expect=404)
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity in ('ai_assistant_config', 'ai_knowledge')") == "10", "nhật ký kiểm toán (4 cấu hình + 6 tài liệu)")
        restore(A)
        print("TẤT CẢ OK")
    finally:
        srv.terminate()
elif step == "clean":
    A = login("admin", "Admin@123")
    restore(A)
    for uid in st.get("users", []):
        print(sql(f"delete from ai_conversations where user_id = {uid}; delete from login_failures where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    if st.get("role"):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}"))
    if st.get("cid2"):
        print(sql(f"delete from audit_log where company_id = {st['cid2']}; delete from companies where id = {st['cid2']}"))
    if "usage_from" in st:
        print(sql(f"delete from ai_usage where id > {st['usage_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('ai_provider', 'ai_settings', 'ai_assistant_config', 'ai_knowledge', 'role', 'company')"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select count(*) from ai_assistant_settings"), sql("select count(*) from ai_knowledge"), sql("select count(*) from roles"))
    if os.path.exists(SP):
        os.remove(SP)
