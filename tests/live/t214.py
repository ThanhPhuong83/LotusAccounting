# Thử live (167): giao dịch nội bộ giữa các đơn vị.
#   Quan hệ cấp trên – đơn vị trực thuộc (136 / 336, vốn 1361 ↔ 3361) và công ty cùng tập đoàn (131 / 331), đối tượng đại diện, bảng ánh xạ TK mặc định
#   (TK đối ứng có vế Nợ / Có); chứng từ nội bộ → phiếu nháp đối ứng bên kia (cập nhật khi gốc sửa, xoá khi gốc xoá, báo "đã đổi" khi bên kia đã ghi sổ,
#   về khớp khi gốc trả lại như cũ); kỳ bên kia đã khoá → lỗi, lập lại với ngày khác; bỏ qua / bỏ đánh dấu; ghép tay chứng từ bên kia lập tay;
#   việc cần làm, kiểm tra trước khoá sổ; biên bản đối chiếu (chênh lệch phải ghi ý kiến, hai bên xác nhận, số dư đổi thì phải lập lại), phiếu bù trừ 136 / 336
#   hai bên, kết xuất Excel / PDF; báo cáo tổng hợp loại trừ 136 / 336 theo quan hệ khi đơn vị trực thuộc không có mã số thuế riêng; quyền.
# Chạy: python -I tests/live/t214.py run | clean (run để lại dữ liệu cho ui/erp-214-shot.js).
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state214.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cids": []}
M = 1_000_000
TOKEN = {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, cid=None, tok=None):
    headers = {"Authorization": tok or TOKEN["admin"], "X-Company-Id": str(cid or st.get("A") or 1)}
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
    if path.endswith("format=pdf") or "format=xlsx" in path:
        ok = code == expect
        print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} ({len(out)} byte)")
        if not ok:
            save(); sys.exit(1)
        return out
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:400] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if code >= 400:
        return json.loads(txt).get("message", txt) if txt.startswith("{") else txt
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw}, tok="x")["token"]


TOKEN["admin"] = login("admin", "Admin@123")
step = sys.argv[1]


def company(code, name, tax):
    cid = call("POST", "/companies", {"code": code, "name": name, "tax_code": tax, "address": "Ha Noi", "phone": None, "email": None, "director": f"Giam doc {code}",
                                      "chief_accountant": f"KTT {code}", "cashier": None, "start_date": "2026-01-01", "is_active": True}, cid=1)["id"]
    st["cids"].append(cid); save()
    return cid


def partner(cid, code, name):
    return call("POST", "/partners", {"code": code, "name": name, "is_customer": True, "is_supplier": True, "is_active": True}, cid=cid)["id"]


def body(date, lines, desc, partner_id=None, post=True):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner_id, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": post,
            "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": desc, "partner_id": p, "job_id": None} for d, c, a, p in lines]}


def pk(cid, date, lines, desc, post=True):
    return call("POST", "/vouchers", body(date, lines, desc, post=post), cid=cid)["id"]


def edit(cid, vid, date, lines, desc):
    call("PUT", f"/vouchers/{vid}", body(date, lines, desc), cid=cid)


def drop(cid, vid):
    call("POST", f"/vouchers/{vid}/unpost", cid=cid)
    call("DELETE", f"/vouchers/{vid}", cid=cid)


def sync():
    return call("POST", "/intra/sync", cid=st["A"])["processed"]


def links(cid, state=None):
    return call("GET", f"/intra/links?from=2026-01-01&to=2026-12-31" + (f"&state={state}" if state else ""), cid=cid)


def link_of(cid, vid):
    return next(x for x in links(cid) if x["source_voucher_id"] == vid)


def lines_of(vid):
    return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ',' order by line_no) from voucher_lines where voucher_id = {vid}")


def todo(cid):
    return {i["key"]: i for i in call("GET", "/todo", cid=cid)["items"]}


def close_check(cid, y, m):
    return {i["key"]: i for i in call("GET", f"/periods/{y}/{m}/close-check", cid=cid)["items"]}


def relation(kind, a, b, pa, pb, cap=None, auto=True, expect=200, rid=None):
    r = call("PUT" if rid else "POST", f"/intra/relations/{rid}" if rid else "/intra/relations",
             {"kind": kind, "company_a_id": a, "company_b_id": b, "partner_a_id": pa, "partner_b_id": pb, "capital_account": cap, "from_date": "2026-01-01",
              "auto_draft": auto, "is_active": True, "note": None}, expect=expect)
    return r["id"] if isinstance(r, dict) else r


if step == "run":
    A = company("T214A", "Tong cong ty thu noi bo", "0109214001")
    st["A"] = A; save()
    Bc = company("T214B", "Chi nhanh hach toan phu thuoc", None)
    C = company("T214C", "Cong ty con cung tap doan", "0109214003")
    st.update(B=Bc, C=C); save()
    acc = sql(f"select string_agg(code, ',' order by code) from accounts where company_id = {Bc} and code in ('1361','1362','1363','1368','3361','3362','3363','3368')")
    check(acc == "1361,1362,1363,1368,3361,3362,3363,3368", f"đơn vị mới có đủ TK con 136 / 336 theo TT 99: {acc}")

    P = {"CN": partner(A, "CN", "Chi nhanh phu thuoc"), "CTY": partner(A, "CTY", "Cong ty con"), "KH": partner(A, "KH", "Khach hang ngoai"),
         "TS": partner(Bc, "TS", "Tru so chinh"), "ME": partner(C, "ME", "Cong ty me")}
    st["P"] = P; save()

    # ---------------- Quan hệ ----------------
    msg = relation("branch", A, Bc, P["CN"], P["TS"], cap="999", expect=400)
    check("3361 hoặc TK 411" in msg, f"TK vốn của đơn vị trực thuộc chỉ 3361 / 411: {msg}")
    msg = relation("branch", A, Bc, P["TS"], P["CN"], expect=400)
    check("thuộc danh mục đối tượng" in msg, f"đối tượng đại diện phải thuộc sổ của đơn vị đó: {msg}")
    RB = relation("branch", A, Bc, P["CN"], P["TS"], cap="3361")
    msg = relation("group", A, C, P["CN"], P["ME"], expect=409)
    check("đã đại diện" in msg, f"một đối tượng chỉ đại diện một quan hệ: {msg}")
    msg = relation("group", Bc, A, P["TS"], P["CN"], expect=409)
    check("đã đại diện" in msg or "đã có quan hệ" in msg, f"hai đơn vị chỉ một quan hệ: {msg}")
    RG = relation("group", A, C, P["CTY"], P["ME"])
    st.update(RB=RB, RG=RG); save()
    rb = call("GET", f"/intra/relations/{RB}")
    accm = {(m["side"], m["prefix"]): m["target"] for m in rb["accounts"]}
    check(accm[("a", "1361")] == "3361" and accm[("b", "3361")] == "1361" and accm[("a", "1368")] == "3368" and accm[("b", "3368")] == "1368",
          f"ánh xạ TK nội bộ mặc định cấp trên – trực thuộc: {len(accm)} dòng")
    con = {(m["side"], m["prefix"], m["dir"]): m["target"] for m in rb["contra"]}
    check(con.get(("a", "5111", "c")) == "1561" and con.get(("a", "156", "d")) == "5111", f"ánh xạ TK đối ứng có vế Nợ / Có: {len(con)} dòng")
    rg = call("GET", f"/intra/relations/{RG}")
    check(not any(m["prefix"].startswith("136") or m["prefix"].startswith("336") for m in rg["accounts"]), "công ty cùng tập đoàn không dùng 136 / 336")
    msg = call("PUT", f"/intra/relations/{RB}/maps", {"accounts": [{"side": "a", "prefix": "1368", "target": "3368", "dir": "d"}], "contra": []}, expect=400)
    check("không chọn vế" in msg, f"TK nội bộ không chọn vế: {msg}")
    msg = call("PUT", f"/intra/relations/{RB}/maps", {"accounts": [{"side": "a", "prefix": "1368", "target": "9999"}], "contra": []}, expect=400)
    check("không có TK chi tiết 9999" in msg, f"TK đích phải là TK chi tiết của bên kia: {msg}")
    lst = call("GET", "/intra/relations", cid=A)
    check(len(lst) == 2, f"đơn vị A thấy 2 quan hệ ({len(lst)})")
    check(len(call("GET", "/intra/relations", cid=C)) == 1, "đơn vị C chỉ thấy quan hệ của mình")

    # ---------------- Chứng từ nội bộ → phiếu nháp đối ứng ----------------
    v1 = pk(A, "2026-11-05", [("1361", "1121", 500 * M, P["CN"])], "Cap von kinh doanh cho chi nhanh")
    v2 = pk(A, "2026-11-06", [("1368", "1561", 40 * M, P["CN"])], "Chuyen hang cho chi nhanh")
    v3 = pk(A, "2026-11-07", [("131", "5111", 100 * M, P["CTY"]), ("131", "33311", 10 * M, P["CTY"])], "Ban hang cho cong ty con")
    vx = pk(A, "2026-11-07", [("131", "5111", 30 * M, P["KH"])], "Ban hang khach ngoai")
    st["V"] = {"v1": v1, "v2": v2, "v3": v3}; save()
    n = sync()
    check(n >= 4, f"hàng đợi xử lý các chứng từ vừa ghi sổ ({n})")
    l1, l2, l3 = link_of(A, v1), link_of(A, v2), link_of(A, v3)
    check(all(x["state"] == "ok" and x["target_status"] == "draft" for x in (l1, l2, l3)), "3 chứng từ nội bộ đã có phiếu nháp đối ứng")
    check(not any(x["source_voucher_id"] == vx for x in links(A)), "chứng từ với khách ngoài không phải nội bộ")
    check(lines_of(l1["target_voucher_id"]) == "1121/3361:500000000", f"cấp vốn: B ghi Nợ 1121 / Có 3361 ({lines_of(l1['target_voucher_id'])})")
    check(lines_of(l2["target_voucher_id"]) == "1561/3368:40000000", f"chuyển hàng: B ghi Nợ 1561 / Có 3368 ({lines_of(l2['target_voucher_id'])})")
    check(lines_of(l3["target_voucher_id"]) == "1561/331:100000000,1331/331:10000000", f"bán cho công ty con: C ghi mua hàng + thuế đầu vào ({lines_of(l3['target_voucher_id'])})")
    t1 = sql(f"select company_id || '|' || status || '|' || partner_id || '|' || posting_date from vouchers where id = {l1['target_voucher_id']}")
    check(t1 == f"{Bc}|draft|{P['TS']}|2026-11-05", f"phiếu đối ứng ở B, nháp, đối tượng trụ sở, cùng ngày: {t1}")
    check(l1["state_name"] == "Phiếu đối ứng chưa ghi sổ" and l1["direction"] == "out", "A thấy chứng từ chiều đi, phiếu bên kia chưa ghi sổ")
    check(link_of(Bc, v1)["direction"] == "in", "B thấy chứng từ chiều đến")

    td = todo(Bc)
    check(td.get("intra-drafts", {}).get("count") == 2, f"việc cần làm B: 2 phiếu đối ứng chưa ghi sổ ({td.get('intra-drafts')})")
    cc = close_check(Bc, 2026, 11)
    check(cc["intra"]["severity"] == "warn" and cc["intra"]["count"] == 2, f"kiểm tra trước khoá sổ B tháng 11: {cc['intra']['title']}")
    check("intra" not in close_check(1, 2026, 11), "đơn vị không có quan hệ nội bộ: không có mục này")

    # Sửa gốc khi bên kia còn nháp → cập nhật phiếu nháp (giữ số).
    edit(A, v2, "2026-11-06", [("1368", "1561", 45 * M, P["CN"])], "Chuyen hang cho chi nhanh (sua)")
    sync()
    l2b = link_of(A, v2)
    check(l2b["target_voucher_id"] == l2["target_voucher_id"] and lines_of(l2b["target_voucher_id"]) == "1561/3368:45000000",
          "gốc sửa 45 tr → phiếu nháp đối ứng cập nhật, giữ nguyên phiếu")

    # Gốc xoá khi bên kia còn nháp → xoá phiếu nháp.
    v4 = pk(A, "2026-11-08", [("1368", "1121", 7 * M, P["CN"])], "Chuyen tien tam")
    sync()
    t4 = link_of(A, v4)["target_voucher_id"]
    drop(A, v4)
    sync()
    check(sql(f"select count(*) from vouchers where id = {t4}") == "0" and not any(x["source_voucher_id"] == v4 for x in links(A)),
          "gốc huỷ → phiếu nháp đối ứng xoá theo")

    # Bên kia ghi sổ; gốc đổi → "đã đổi"; gốc trả như cũ → khớp lại.
    for vid, cid in ((l1["target_voucher_id"], Bc), (l2["target_voucher_id"], Bc), (l3["target_voucher_id"], C)):
        call("POST", f"/vouchers/{vid}/post", cid=cid)
    sync()
    check("intra-drafts" not in todo(Bc), "B ghi sổ hết → hết việc phiếu nháp")
    edit(A, v1, "2026-11-05", [("1361", "1121", 600 * M, P["CN"])], "Cap von kinh doanh cho chi nhanh")
    sync()
    s1 = link_of(A, v1)
    check(s1["state"] == "changed" and "bỏ ghi sổ phiếu đối ứng" in s1["message"], f"bên kia đã ghi sổ → báo gốc đã đổi: {s1['state']}")
    check(lines_of(l1["target_voucher_id"]) == "1121/3361:500000000", "không tự sửa phiếu đã ghi sổ của bên kia")
    check(todo(Bc).get("intra-issues", {}).get("severity") == "high", "việc cần làm: giao dịch nội bộ lệch (cần xử lý ngay)")
    check(close_check(A, 2026, 11)["intra"]["severity"] == "high", "kiểm tra trước khoá sổ A: có chứng từ gốc đã đổi")
    msg = call("POST", f"/intra/links/{s1['id']}/accept", {"reason": "ngắn"}, expect=400, cid=Bc)
    check("lý do" in msg, f"xác nhận đã xử lý phải ghi lý do: {msg}")
    edit(A, v1, "2026-11-05", [("1361", "1121", 500 * M, P["CN"])], "Cap von kinh doanh cho chi nhanh")
    sync()
    check(link_of(A, v1)["state"] == "ok", "gốc trả về như cũ → khớp lại")

    # Kỳ bên kia đã khoá → lỗi; lập lại với ngày trong kỳ mở.
    call("PUT", "/periods/2026/10", {"locked": True}, cid=Bc)
    v5 = pk(A, "2026-10-20", [("1368", "1121", 12 * M, P["CN"])], "Chuyen tien thang 10")
    sync()
    l5 = link_of(A, v5)
    check(l5["state"] == "error" and "Chưa lập được" in (l5["message"] or ""), f"kỳ 10 của B đã khoá → chưa lập được: {l5['message']}")
    check(todo(A).get("intra-issues") is not None, "việc cần làm A: chứng từ chưa lập được đối ứng")
    r = call("POST", f"/intra/links/{l5['id']}/retry", {"reason": None, "date": "2026-11-01", "voucher_id": None}, cid=A)
    check(r["state"] == "ok" and r["target_status"] == "draft", f"lập lại với ngày 01/11 → có phiếu nháp ({r['state']})")
    l5 = link_of(A, v5)
    check(sql(f"select posting_date from vouchers where id = {l5['target_voucher_id']}") == "2026-11-01", "phiếu đối ứng ngày 01/11")
    edit(A, v5, "2026-10-20", [("1368", "1121", 12 * M, P["CN"])], "Chuyen tien thang 10 (ghi chu)")
    sync()
    check(sql(f"select posting_date from vouchers where id = {l5['target_voucher_id']}") == "2026-11-01" and link_of(A, v5)["state"] == "ok",
          "sửa diễn giải gốc (chữ ký không đổi) → giữ ngày đã chọn")
    call("POST", f"/vouchers/{l5['target_voucher_id']}/post", cid=Bc)
    call("PUT", "/periods/2026/10", {"locked": False}, cid=Bc)

    # Bỏ qua / bỏ đánh dấu (ở đơn vị nhận).
    v6 = pk(A, "2026-11-10", [("1368", "1121", 3 * M, P["CN"])], "Chi ho chi nhanh")
    sync()
    l6 = link_of(A, v6)
    msg = call("POST", f"/intra/links/{l6['id']}/ignore", {"reason": "Chi nhanh da tu lap chung tu", "date": None, "voucher_id": None}, expect=403, cid=A)
    check("đơn vị nhận" in msg, f"bỏ qua làm ở đơn vị nhận: {msg}")
    msg = call("POST", f"/intra/links/{l6['id']}/ignore", {"reason": "ngắn", "date": None, "voucher_id": None}, expect=400, cid=Bc)
    check("lý do" in msg, "bỏ qua phải ghi lý do")
    r = call("POST", f"/intra/links/{l6['id']}/ignore", {"reason": "Chi nhanh se tu lap chung tu rieng", "date": None, "voucher_id": None}, cid=Bc)
    check(r["state"] == "ignored" and sql(f"select count(*) from vouchers where id = {l6['target_voucher_id']}") == "0", "bỏ qua → xoá phiếu nháp")
    edit(A, v6, "2026-11-10", [("1368", "1121", 4 * M, P["CN"])], "Chi ho chi nhanh")
    sync()
    check(link_of(A, v6)["state"] == "ignored", "đã bỏ qua: gốc sửa vẫn giữ bỏ qua")
    r = call("POST", f"/intra/links/{l6['id']}/unignore", {"reason": None, "date": None, "voucher_id": None}, cid=Bc)
    l6 = link_of(A, v6)
    check(r["state"] == "ok" and lines_of(l6["target_voucher_id"]) == "1121/3368:4000000", "bỏ đánh dấu → lập lại phiếu nháp theo số mới")
    call("POST", f"/vouchers/{l6['target_voucher_id']}/post", cid=Bc)

    # Ghép tay: A lập chứng từ, B tự lập chứng từ riêng (đã ghi sổ) → ghép, xoá phiếu nháp hai chiều.
    v7 = pk(A, "2026-11-12", [("1368", "1121", 9 * M, P["CN"])], "Chuyen tien dot 2")
    m7 = pk(Bc, "2026-11-12", [("1121", "3368", 9 * M, P["TS"])], "Nhan tien tru so dot 2")
    sync()
    l7 = link_of(A, v7)
    back = link_of(Bc, m7)
    check(back["target_company_id"] == A and back["target_status"] == "draft", "chứng từ B lập tay cũng sinh phiếu nháp ở A")
    cand = call("GET", f"/intra/candidates?linkId={l7['id']}", cid=Bc)
    check(any(c["id"] == m7 for c in cand), f"B thấy chứng từ của mình để ghép ({len(cand)})")
    call("GET", f"/intra/candidates?linkId={l7['id']}", expect=403, cid=A)
    r = call("POST", f"/intra/links/{l7['id']}/match", {"reason": "Chi nhanh da lap chung tu thu tien", "date": None, "voucher_id": m7}, cid=Bc)
    check(r["state"] == "ok" and r["target_status"] == "posted", "ghép tay → khớp với chứng từ đã ghi sổ")
    check(sql(f"select count(*) from vouchers where id in ({l7['target_voucher_id']}, {back['target_voucher_id']})") == "0",
          "xoá phiếu nháp B của chứng từ A và phiếu nháp A của chứng từ B")
    check(not any(x["source_voucher_id"] == m7 for x in links(Bc)), "liên kết ngược của chứng từ B bị bỏ")
    msg = call("POST", f"/intra/links/{l7['id']}/match", {"reason": "Ghep lai lan nua de thu", "date": None, "voucher_id": m7}, expect=409, cid=Bc)
    check("đã là" in msg, f"không ghép lại chứng từ đã ghép: {msg}")

    # Khoản B trả hộ A: B lập, A ghi sổ phiếu đối ứng — để A và B đều có 1368 và 3368.
    v8 = pk(Bc, "2026-11-20", [("1368", "1121", 20 * M, P["TS"])], "Chi nhanh tra ho tru so")
    sync()
    l8 = link_of(Bc, v8)
    check(lines_of(l8["target_voucher_id"]) == "1121/3368:20000000", "A nhận phiếu nháp Nợ 1121 / Có 3368")

    # ---------------- Biên bản đối chiếu ----------------
    rc = call("GET", f"/intra/recon?relationId={RB}&asOf=2026-11-30", cid=A)
    print("   recon:", rc.get("a_balance"), rc.get("b_balance"), rc.get("diff"), len(rc.get("items", [])))
    check(rc["diff"] == 20 * M and any(i["kind"] == "draft" for i in rc["items"]), "chưa ghi sổ phiếu đối ứng ở A → chênh 20 tr, có chứng từ chưa đối ứng")
    x = call("POST", "/intra/recons", {"relation_id": RB, "as_of": "2026-11-30", "from": None}, cid=A)
    msg = call("POST", f"/intra/recons/{x['id']}/confirm", {"note": None}, expect=400, cid=A)
    check("ý kiến" in msg, f"còn chênh lệch → xác nhận phải ghi ý kiến: {msg}")
    call("DELETE", f"/intra/recons/{x['id']}", cid=A)
    call("POST", f"/vouchers/{l8['target_voucher_id']}/post", cid=A)
    sync()
    rc = call("GET", f"/intra/recon?relationId={RB}&asOf=2026-11-30", cid=Bc)
    check(rc["diff"] == 0 and len(rc["items"]) == 0, f"ghi sổ hết → khớp, không còn chứng từ chưa đối ứng ({rc['diff']}, {len(rc['items'])})")
    x = call("POST", "/intra/recons", {"relation_id": RB, "as_of": "2026-11-30", "from": None}, cid=A)
    st["recon"] = x["id"]; save()
    call("POST", f"/intra/recons/{x['id']}/confirm", {"note": None}, cid=A)
    msg = call("POST", f"/intra/recons/{x['id']}/offset", expect=409, cid=A)
    check("cả hai bên" in msg, f"chưa đủ hai bên xác nhận → chưa bù trừ: {msg}")
    msg = call("POST", f"/intra/recons/{x['id']}/confirm", {"note": None}, expect=409, cid=A)
    check("đã xác nhận" in msg, "không xác nhận hai lần")
    xt = pk(Bc, "2026-11-25", [("1368", "1121", 1 * M, P["TS"])], "Phat sinh sau khi lap bien ban")
    msg = call("POST", f"/intra/recons/{x['id']}/confirm", {"note": None}, expect=409, cid=Bc)
    check("đã thay đổi" in msg, f"số dư đổi sau khi lập biên bản → không xác nhận được: {msg}")
    drop(Bc, xt)
    sync()
    call("POST", f"/intra/recons/{x['id']}/confirm", {"note": None}, cid=Bc)
    o = call("POST", f"/intra/recons/{x['id']}/offset", cid=A)
    check(o["amount"] == 20 * M, f"A bù trừ 3368 với 1368: {o['amount']}")
    check(lines_of(o["voucher_id"]) == "3368/1368:20000000", f"phiếu bù trừ A Nợ 3368 / Có 1368 ({lines_of(o['voucher_id'])})")
    o2 = call("POST", f"/intra/recons/{x['id']}/offset", cid=Bc)
    check(o2["amount"] == 20 * M, f"B bù trừ 20 tr: {o2['amount']}")
    call("POST", f"/intra/recons/{x['id']}/offset", expect=409, cid=A)
    sync()
    check(not any(k["source_voucher_id"] in (o["voucher_id"], o2["voucher_id"]) for k in links(A)), "phiếu bù trừ không sinh đối ứng bên kia")
    rc = call("GET", f"/intra/recon?relationId={RB}&asOf=2026-11-30", cid=A)
    check(rc["diff"] == 0 and len(rc["items"]) == 0, "sau bù trừ hai bên vẫn khớp, phiếu bù trừ không bị coi là chưa đối ứng")
    msg = call("POST", f"/intra/recons/{x['id']}/unconfirm", {"note": "Can xem lai so lieu"}, expect=409, cid=A)
    check("phiếu bù trừ" in msg, f"đã bù trừ → không bỏ xác nhận: {msg}")
    lst = call("GET", f"/intra/recons?relationId={RB}", cid=Bc)
    check(len(lst) == 1 and lst[0]["a_confirmed_at"] and lst[0]["b_confirmed_at"] and lst[0]["offset_done"], "danh sách biên bản: hai bên xác nhận, B đã bù trừ")
    xl = call("GET", f"/intra/recons/{x['id']}/export?format=xlsx", cid=A)
    pdf = call("GET", f"/intra/recons/{x['id']}/export?format=pdf", cid=Bc)
    check(xl[:2] == b"PK" and pdf[:4] == b"%PDF", f"kết xuất biên bản Excel ({len(xl)}) / PDF ({len(pdf)})")
    call("GET", f"/intra/recons/{x['id']}/export?format=pdf", expect=404, cid=C)
    msg = call("POST", "/intra/recons", {"relation_id": RG, "as_of": "2026-11-30", "from": None}, cid=C)
    rg2 = call("GET", f"/intra/recon?relationId={RG}&asOf=2026-11-30", cid=C)
    check(rg2["diff"] == 0, f"tập đoàn: 131 của A khớp 331 của C ({rg2['diff']})")
    msg = call("POST", f"/intra/recons/{msg['id']}/offset", expect=400, cid=C)
    check("cấp trên – đơn vị trực thuộc" in msg, "bù trừ 136 / 336 chỉ cho cấp trên – trực thuộc")

    cc = close_check(A, 2026, 11)
    check(cc["intra"]["severity"] == "ok", f"kiểm tra trước khoá sổ A: giao dịch nội bộ khớp ({cc['intra']['title']})")
    check("intra-issues" not in todo(A) and "intra-drafts" not in todo(Bc), "hết việc cần làm giao dịch nội bộ")

    # ---------------- Báo cáo tổng hợp: loại trừ 136 / 336 theo quan hệ (B không có mã số thuế) ----------------
    r1 = call("GET", f"/reports/financial-combined?code=B01&from=2026-01-01&to=2026-12-31&companies={A},{Bc}&eliminate=true", cid=A)
    rows = r1["intercompany"]["rows"]
    print("   intercompany:", [(x["company_code"], x["account"], x["counterpart"], x["debit"], x["credit"]) for x in rows])
    check(r1["intercompany"]["kind"] == "balances" and any(x["counterpart"] == "T214B" for x in rows), "nhận ra đơn vị trực thuộc qua quan hệ dù không có MST")
    check(not any("Chưa nhận ra giao dịch nội bộ" in w for w in r1["warnings"]), "không còn cảnh báo thiếu mã số thuế")
    L1 = {l["code"]: l for l in r1["lines"] if l["code"]}
    check(sorted((e["company"], e["line"], e["amount"]) for e in r1["eliminations"]) == [("T214A", "136", 550 * M), ("T214B", "319", 550 * M)],
          f"loại trừ phải thu nội bộ 136 (1361 + 1368) và phải trả nội bộ 336 (3361 + 3368) 550 tr: {r1['eliminations']}")
    check(L1["136"]["consolidated"] == 0 and L1["270"]["consolidated"] == L1["440"]["consolidated"], "hợp nhất: 136 về 0, tổng tài sản = tổng nguồn vốn")

    # ---------------- Quyền ----------------
    rr = call("POST", "/roles", {"code": "XEM214", "name": "Xem 214", "permissions": ["report.view", "voucher.view", "cat.view"]})
    st["roles"] = [rr["id"]]; save()
    u = call("POST", "/users", {"must_change_password": False, "username": "xem214", "full_name": "Xem 214", "email": None, "password": "Thu@123456", "role_id": rr["id"], "is_admin": False,
                                "is_active": True, "company_ids": [A]})
    st["users"] = [u["id"]]; save()
    ro = login("xem214", "Thu@123456")
    check(len(call("GET", "/intra/links?from=2026-01-01&to=2026-12-31", tok=ro, cid=A)) > 0, "người xem thấy chứng từ nội bộ")
    call("GET", "/intra/relations?all=true", expect=403, tok=ro, cid=A)
    call("POST", "/intra/relations", {"kind": "group", "company_a_id": A, "company_b_id": C, "partner_a_id": P["KH"], "partner_b_id": P["ME"], "capital_account": None,
                                      "from_date": "2026-01-01", "auto_draft": True, "is_active": True, "note": None}, expect=403, tok=ro, cid=A)
    call("POST", f"/intra/links/{l1['id']}/retry", {"reason": None, "date": None, "voucher_id": None}, expect=403, tok=ro, cid=A)
    call("POST", "/intra/recons", {"relation_id": RB, "as_of": "2026-11-30", "from": None}, expect=403, tok=ro, cid=A)
    msg = call("DELETE", f"/intra/relations/{RB}", expect=409)
    check("ngừng dùng" in msg, f"quan hệ đã có chứng từ → không xoá: {msg}")
    n = int(sql(f"select count(*) from audit_log where company_id in ({A}, {Bc}) and entity in ('intra-relation', 'intra-link', 'intra-recon')"))
    check(n >= 10, f"nhật ký giao dịch nội bộ ({n})")
    print("TẤT CẢ OK")

elif step == "clean":
    cids = st.get("cids", [])
    if cids:
        ids = ",".join(map(str, cids))
        print(sql(f"delete from intra_recons where relation_id in (select id from intra_relations where company_a_id in ({ids}) or company_b_id in ({ids})); "
                  f"delete from intra_links where source_company_id in ({ids}) or target_company_id in ({ids}); "
                  f"delete from intra_queue where company_id in ({ids}); "
                  f"delete from intra_relations where company_a_id in ({ids}) or company_b_id in ({ids}); "
                  f"delete from vouchers where company_id in ({ids}); delete from intra_queue where company_id in ({ids}); "
                  f"delete from fiscal_periods where company_id in ({ids}); delete from partners where company_id in ({ids}); "
                  f"delete from audit_log where company_id in ({ids}); delete from company_settings where company_id in ({ids}); "
                  f"delete from companies where id in ({ids})"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid} or (entity = 'user' and entity_id = '{uid}'); delete from user_companies where user_id = {uid}; "
                  f"delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cids or sql(f"select count(*) from companies where id in ({','.join(map(str, cids))})") == "0") and os.path.exists(SP):
        os.remove(SP)
