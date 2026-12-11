import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (136): thông tin hỗ trợ dùng chung (hotline, link hướng dẫn) — đọc không cần đăng nhập, kiểm tra dữ liệu, chỉ quản trị hệ thống sửa.
# BẢNG DÙNG CHUNG (mặc định 137: 1900 6868, https://huongdan.scarletsails.vn): run lưu giá trị đang có rồi khôi phục; `ui` lưu vào state rồi đặt số thử cho
# ui/erp-181-shot.js — PHẢI chạy clean để khôi phục. Chạy: python -I tests/live/t181.py run | ui | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state181.json")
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
EMPTY = {"hotline": None, "hotline_note": None, "guide_url": None, "guide_label": None, "support_email": None}
KEYS = ("hotline", "hotline_note", "guide_url", "guide_label", "support_email")


def anon_support():
    with urllib.request.urlopen(B + "/support") as r:
        return json.loads(r.read().decode("utf-8"))


def current():
    a = anon_support()
    return {k: a[k] for k in KEYS}


if step == "run":
    saved = current()
    call("PUT", "/support", dict(EMPTY, hotline="abc"), expect=400)
    call("PUT", "/support", dict(EMPTY, hotline="12"), expect=400)
    call("PUT", "/support", dict(EMPTY, guide_url="javascript:alert(1)"), expect=400)
    call("PUT", "/support", dict(EMPTY, guide_url="www.example.com"), expect=400)
    call("PUT", "/support", dict(EMPTY, support_email="hotro@"), expect=400)
    call("PUT", "/support", dict(EMPTY, support_email="a b@x.vn"), expect=400)
    call("PUT", "/support", {"hotline": " +84 (24) 3999-8888 ", "hotline_note": "8h-17h30", "guide_url": "https://example.com/huong-dan", "guide_label": None,
                             "support_email": " HoTro@Example.COM "})
    a = anon_support()
    check(a["hotline"] == "+84 (24) 3999-8888" and a["hotline_dial"] == "+842439998888" and a["guide_label"] == "Hướng dẫn sử dụng"
          and a["hotline_note"] == "8h-17h30" and a["support_email"] == "hotro@example.com", f"đọc không cần đăng nhập ({a})")
    check(sql("select count(*) from audit_log where entity = 'support_settings' and company_id is null") != "0", "ghi nhật ký (không thuộc đơn vị)")
    call("PUT", "/support", EMPTY)
    check(anon_support()["hotline"] is None and anon_support()["guide_label"] is None, "để trống: không hiện")
    call("PUT", "/support", saved)
    check(current() == saved, f"khôi phục giá trị trước khi thử ({saved['hotline']})")
    print("XONG")
elif step == "ui":
    st["saved"] = current(); save()
    call("PUT", "/support", {"hotline": "1900 1234", "hotline_note": "8h-17h30, T2-T6", "guide_url": "https://example.com/huong-dan", "guide_label": "Hướng dẫn sử dụng",
                             "support_email": "hotro@example.com"})
    print("UI: đã đặt hotline thử — chạy ui/erp-181-shot.js rồi `t181.py clean`")
elif step == "clean":
    if "saved" in st:
        call("PUT", "/support", st["saved"])
    if os.path.exists(SP):
        os.remove(SP)
    print(sql("select coalesce(hotline, '-') || '/' || coalesce(guide_url, '-') from support_settings"))
