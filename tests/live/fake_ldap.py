# Máy chủ LDAP giả (LDAPv3, BER tự mã hoá) cho kiểm thử đăng nhập LDAP / AD (189). Chỉ thư viện chuẩn Python.
# Chạy: python -I tests/live/fake_ldap.py <cổng> <tệp thư mục .json> <tệp ghi .jsonl> [<chứng chỉ PEM> <khoá PEM>]
# Có chứng chỉ → nhận StartTLS (ExtendedRequest 1.3.6.1.4.1.1466.20037): trả thành công rồi bắt tay TLS trên cùng kết nối (215); bind ghi "tls": có / không.
# Tệp thư mục: {"base": "dc=lotus,dc=test", "service": {"dn": "...", "password": "..."},
#               "entries": [{"dn": "...", "password": "...", "attrs": {"objectClass": ["user"], "sAMAccountName": "...", "mail": "...", ...}}]}
# Hỗ trợ: BindRequest (simple; sai mật khẩu → 49 invalidCredentials), UnbindRequest, AbandonRequest, SearchRequest (bộ lọc and / or / not / so bằng /
# có thuộc tính / chuỗi con; khớp không phân biệt hoa thường; phạm vi = mọi mục dưới base). Tìm khi chưa bind (ẩn danh) → 50 insufficientAccessRights.
# Đọc lại tệp thư mục mỗi yêu cầu (kịch bản sửa tệp để vô hiệu tài khoản). Ghi mỗi thao tác: {"op": "bind"|"search", ...}.
import json, socket, socketserver, ssl, sys

PORT, DIR, LOG = int(sys.argv[1]), sys.argv[2], sys.argv[3]
TLS = None
if len(sys.argv) > 5:
    TLS = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    TLS.load_cert_chain(sys.argv[4], sys.argv[5])
STARTTLS_OID = b"1.3.6.1.4.1.1466.20037"


def log(obj):
    with open(LOG, "a", encoding="utf-8") as f:
        f.write(json.dumps(obj, ensure_ascii=False) + "\n")


def directory():
    with open(DIR, encoding="utf-8") as f:
        return json.load(f)


# ---------------- BER ----------------
def read_tlv(b, i):
    tag = b[i]; i += 1
    ln = b[i]; i += 1
    if ln & 0x80:
        n = ln & 0x7F
        ln = int.from_bytes(b[i:i + n], "big"); i += n
    return tag, b[i:i + ln], i + ln


def children(v):
    out, i = [], 0
    while i < len(v):
        t, val, i = read_tlv(v, i)
        out.append((t, val))
    return out


def enc_len(n):
    if n < 0x80:
        return bytes([n])
    s = n.to_bytes((n.bit_length() + 7) // 8, "big")
    return bytes([0x80 | len(s)]) + s


def tlv(tag, val):
    return bytes([tag]) + enc_len(len(val)) + val


def integer(n, tag=0x02):
    return tlv(tag, n.to_bytes(max(1, (n.bit_length() + 8) // 8), "big", signed=True))


def octets(s, tag=0x04):
    return tlv(tag, s.encode("utf-8") if isinstance(s, str) else s)


def result(app_tag, code, msg=""):
    return tlv(app_tag, integer(code, 0x0A) + octets("") + octets(msg))


def message(msgid, op):
    return tlv(0x30, integer(msgid) + op)


# ---------------- Bộ lọc ----------------
def get(entry, attr):
    for k, v in entry["attrs"].items():
        if k.lower() == attr.lower():
            return [str(x) for x in (v if isinstance(v, list) else [v])]
    return []


def parse_filter(t, v):
    if t in (0xA0, 0xA1):
        return ("and" if t == 0xA0 else "or", [parse_filter(ct, cv) for ct, cv in children(v)])
    if t == 0xA2:
        ct, cv = children(v)[0]
        return ("not", parse_filter(ct, cv))
    if t == 0xA3:
        (_, a), (_, val) = children(v)
        return ("eq", a.decode(), val.decode())
    if t == 0x87:
        return ("present", v.decode())
    if t == 0xA4:
        (_, a), (_, subs) = children(v)
        return ("sub", a.decode(), [(st, sv.decode()) for st, sv in children(subs)])
    return ("unknown", t)


def show(f):
    k = f[0]
    if k in ("and", "or"):
        return "(" + ("&" if k == "and" else "|") + "".join(show(x) for x in f[1]) + ")"
    if k == "not":
        return "(!" + show(f[1]) + ")"
    if k == "eq":   # giá trị có "*" thật (đã thoát \2a ở phía gửi) ghi lại dạng thoát để phân biệt với bộ lọc "có thuộc tính"
        return f"({f[1]}=" + f[2].replace("\\", "\\5c").replace("*", "\\2a").replace("(", "\\28").replace(")", "\\29") + ")"
    if k == "present":
        return f"({f[1]}=*)"
    if k == "sub":
        return f"({f[1]}=" + "*".join(v for _, v in f[2]) + "*)"
    return "(?)"


def match(f, e):
    k = f[0]
    if k == "and":
        return all(match(x, e) for x in f[1])
    if k == "or":
        return any(match(x, e) for x in f[1])
    if k == "not":
        return not match(f[1], e)
    if k == "eq":
        return any(v.lower() == f[2].lower() for v in get(e, f[1]))
    if k == "present":
        return f[1].lower() == "objectclass" or bool(get(e, f[1]))
    if k == "sub":
        for v in get(e, f[1]):
            s, ok, pos = v.lower(), True, 0
            for st, part in f[2]:
                p = part.lower()
                if st == 0x80:
                    ok = s.startswith(p); pos = len(p)
                elif st == 0x81:
                    j = s.find(p, pos); ok = j >= 0; pos = j + len(p)
                else:
                    ok = s.endswith(p) and len(s) - len(p) >= pos
                if not ok:
                    break
            if ok:
                return True
        return False
    return False


class H(socketserver.BaseRequestHandler):
    def handle(self):
        bound = None
        buf = b""
        sock = self.request
        tls = False
        while True:
            try:
                data = sock.recv(65536)
            except OSError:
                return
            if not data:
                return
            buf += data
            while len(buf) >= 2:
                try:
                    t, v, end = read_tlv(buf, 0)
                except IndexError:
                    break
                if end > len(buf):
                    break
                buf = buf[end:]
                parts = children(v)
                msgid = int.from_bytes(parts[0][1], "big", signed=True)
                op_tag, op = parts[1]
                d = directory()
                if op_tag == 0x60:   # BindRequest
                    p = children(op)
                    dn, pw = p[1][1].decode(), p[2][1].decode()
                    ok = False
                    if dn == "":
                        ok = True
                    elif d.get("service") and dn.lower() == d["service"]["dn"].lower():
                        ok = pw == d["service"]["password"]
                    else:
                        ok = any(e["dn"].lower() == dn.lower() and e.get("password") == pw and pw != "" for e in d["entries"])
                    log({"op": "bind", "dn": dn, "ok": ok, "tls": tls})
                    bound = (dn or None) if ok else None
                    sock.sendall(message(msgid, result(0x61, 0 if ok else 49, "" if ok else "80090308: LdapErr: invalid credentials")))
                elif op_tag == 0x42:   # Unbind
                    return
                elif op_tag == 0x50:   # Abandon
                    continue
                elif op_tag == 0x63:   # SearchRequest
                    p = children(op)
                    base = p[0][1].decode()
                    size = int.from_bytes(p[3][1], "big")
                    f = parse_filter(p[6][0], p[6][1])
                    attrs = [a.decode() for _, a in children(p[7][1])]
                    log({"op": "search", "base": base, "filter": show(f), "bound": bound, "size": size})
                    if bound is None:
                        sock.sendall(message(msgid, result(0x65, 50, "anonymous search not allowed")))
                        continue
                    n = 0
                    for e in d["entries"]:
                        if not e["dn"].lower().endswith(base.lower()) or not match(f, e):
                            continue
                        if size and n >= size:
                            sock.sendall(message(msgid, result(0x65, 4, "size limit exceeded")))
                            break
                        n += 1
                        al = b"".join(tlv(0x30, octets(k) + tlv(0x31, b"".join(octets(str(x)) for x in (vv if isinstance(vv, list) else [vv]))))
                                      for k, vv in e["attrs"].items() if not attrs or any(k.lower() == a.lower() for a in attrs))
                        sock.sendall(message(msgid, tlv(0x64, octets(e["dn"]) + tlv(0x30, al))))
                    else:
                        sock.sendall(message(msgid, result(0x65, 0)))
                elif op_tag == 0x77 and TLS is not None and not tls and children(op) and children(op)[0][1] == STARTTLS_OID:
                    # StartTLS: trả thành công (kèm responseName) rồi bắt tay TLS; dữ liệu sau đó đi trong TLS.
                    sock.sendall(message(msgid, tlv(0x78, integer(0, 0x0A) + octets("") + octets("") + octets(STARTTLS_OID, 0x8A))))
                    try:
                        sock = TLS.wrap_socket(sock, server_side=True)
                    except (ssl.SSLError, OSError) as e:
                        log({"op": "starttls", "ok": False, "error": str(e)[:200]})
                        return
                    tls = True
                    buf = b""
                    log({"op": "starttls", "ok": True})
                else:
                    log({"op": "unsupported", "tag": op_tag})
                    sock.sendall(message(msgid, result(0x78 if op_tag == 0x77 else 0x65, 2, "unsupported")))


class S(socketserver.ThreadingTCPServer):
    allow_reuse_address = True
    daemon_threads = True


class S6(S):
    """Nghe cả IPv4 lẫn IPv6 (tên "localhost" có thể phân giải ra ::1 trước) — dùng cho bước chứng chỉ cấp cho localhost."""
    address_family = socket.AF_INET6

    def server_bind(self):
        self.socket.setsockopt(socket.IPPROTO_IPV6, socket.IPV6_V6ONLY, 0)
        super().server_bind()


print(f"fake LDAP on {PORT}", flush=True)
(S6(("::", PORT), H) if TLS is not None else S(("127.0.0.1", PORT), H)).serve_forever()
