import 'dart:convert';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_riverpod/legacy.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'api.dart';

class Company {
  const Company({required this.id, required this.code, required this.name});
  final int id;
  final String code;
  final String name;

  factory Company.fromJson(Map<String, dynamic> j) =>
      Company(id: (j['id'] as num).toInt(), code: '${j['code'] ?? ''}', name: '${j['name'] ?? ''}');
  Map<String, dynamic> toJson() => {'id': id, 'code': code, 'name': name};
}

/// Phiên đăng nhập: khoá, người dùng, quyền, các đơn vị được vào và đơn vị đang làm việc.
class Session {
  const Session({
    required this.token,
    required this.expires,
    required this.userId,
    required this.username,
    required this.fullName,
    required this.isAdmin,
    required this.perms,
    required this.companies,
    this.companyId,
  });

  final String token;
  final DateTime expires;
  final int userId;
  final String username;
  final String fullName;
  final bool isAdmin;
  final Set<String> perms;
  final List<Company> companies;
  final int? companyId;

  bool can(String perm) => isAdmin || perms.contains(perm);
  Company? get company => companies.where((c) => c.id == companyId).firstOrNull;

  Session withCompany(int? id) => Session(
      token: token, expires: expires, userId: userId, username: username, fullName: fullName,
      isAdmin: isAdmin, perms: perms, companies: companies, companyId: id);

  /// Từ kết quả đăng nhập của máy chủ (`token, expires, user, companies`).
  factory Session.fromLogin(Map<String, dynamic> r, {int? keepCompany}) {
    final u = r['user'] as Map<String, dynamic>;
    final cs = ((r['companies'] as List?) ?? []).map((e) => Company.fromJson(e as Map<String, dynamic>)).toList();
    final pick = cs.any((c) => c.id == keepCompany) ? keepCompany : (cs.length == 1 ? cs.first.id : null);
    return Session(
      token: r['token'] as String,
      expires: DateTime.tryParse('${r['expires']}') ?? DateTime.now().add(const Duration(hours: 8)),
      userId: (u['id'] as num).toInt(),
      username: '${u['username']}',
      fullName: '${u['full_name'] ?? u['username']}',
      isAdmin: u['is_admin'] == true,
      perms: ((u['permissions'] as List?) ?? []).map((e) => '$e').toSet(),
      companies: cs,
      companyId: pick,
    );
  }

  Map<String, dynamic> toJson() => {
        'token': token, 'expires': expires.toIso8601String(), 'user_id': userId, 'username': username,
        'full_name': fullName, 'is_admin': isAdmin, 'perms': perms.toList(),
        'companies': companies.map((c) => c.toJson()).toList(), 'company_id': companyId,
      };

  factory Session.fromJson(Map<String, dynamic> j) => Session(
        token: j['token'] as String,
        expires: DateTime.parse(j['expires'] as String),
        userId: (j['user_id'] as num).toInt(),
        username: j['username'] as String,
        fullName: j['full_name'] as String,
        isAdmin: j['is_admin'] == true,
        perms: ((j['perms'] as List?) ?? []).map((e) => '$e').toSet(),
        companies: ((j['companies'] as List?) ?? []).map((e) => Company.fromJson(e as Map<String, dynamic>)).toList(),
        companyId: (j['company_id'] as num?)?.toInt(),
      );
}

/// Mã quyền dùng trong app (trùng mã quyền của máy chủ).
class Perm {
  static const voucherView = 'voucher.view';
  static const voucherEdit = 'voucher.edit';
  static const reportView = 'report.view';
  static const catView = 'cat.view';
  static const einvoiceIssue = 'einvoice.issue';
  static const dmsField = 'dms.field';
  static const dmsDeliver = 'dms.deliver';
}

const _storage = FlutterSecureStorage();
const _sessionKey = 'erp.session';

/// Bộ nhớ an toàn không dùng được (Web ESS mở qua http ngoài localhost — trình duyệt không cho mã hoá): không lưu,
/// phiên chỉ giữ trong bộ nhớ, tải lại trang thì đăng nhập lại. Không để lỗi lưu trữ chặn đăng nhập.
Future<String?> _read(String key) async {
  try {
    return await _storage.read(key: key);
  } catch (_) {
    return null;
  }
}

Future<void> _write(String key, String value) async {
  try {
    await _storage.write(key: key, value: value);
  } catch (_) {}
}

Future<void> _delete(String key) async {
  try {
    await _storage.delete(key: key);
  } catch (_) {}
}

final apiProvider = Provider<Api>((ref) => Api(
      auth: () {
        final s = ref.read(sessionProvider);
        return s == null ? null : ApiAuth(token: s.token, companyId: s.companyId);
      },
      onUnauthorized: () => ref.read(sessionProvider.notifier).expired(),
    ));

final sessionProvider = NotifierProvider<SessionController, Session?>(SessionController.new);

/// Lý do vừa về màn đăng nhập (hết phiên…), hiện một lần ở màn đăng nhập.
final logoutReasonProvider = StateProvider<String?>((ref) => null);

class SessionController extends Notifier<Session?> {
  @override
  Session? build() => null;

  /// Mở app: đọc phiên đã lưu (còn hạn).
  Future<void> restore() async {
    try {
      final raw = await _read(_sessionKey);
      if (raw == null) return;
      final s = Session.fromJson(jsonDecode(raw) as Map<String, dynamic>);
      if (s.expires.isAfter(DateTime.now())) {
        state = s;
      } else {
        await _delete(_sessionKey);
      }
    } catch (_) {
      await _delete(_sessionKey);
    }
  }

  Future<void> signIn(Map<String, dynamic> loginResult) async {
    final old = state ?? await _saved();
    final s = Session.fromLogin(loginResult, keepCompany: old?.username == loginResult['user']?['username'] ? old?.companyId : null);
    state = s;
    await _save(s);
  }

  Future<void> selectCompany(int id) async {
    final s = state;
    if (s == null) return;
    state = s.withCompany(id);
    await _save(state!);
  }

  /// Máy chủ báo hết phiên.
  void expired() {
    if (state == null) return;
    ref.read(logoutReasonProvider.notifier).state = 'Phiên đăng nhập đã hết — đăng nhập lại.';
    state = null;
    _delete(_sessionKey);
  }

  /// Đăng xuất: [beforeLogout] (gỡ máy nhận thông báo) chạy khi còn khoá đăng nhập.
  Future<void> signOut({Future<void> Function()? beforeLogout}) async {
    if (state != null) {
      try {
        await beforeLogout?.call();
      } catch (_) {}
      try {
        await ref.read(apiProvider).post('/auth/logout');
      } catch (_) {}
    }
    state = null;
    await _delete(_sessionKey);
  }

  Future<Session?> _saved() async {
    try {
      final raw = await _read(_sessionKey);
      return raw == null ? null : Session.fromJson(jsonDecode(raw) as Map<String, dynamic>);
    } catch (_) {
      return null;
    }
  }

  Future<void> _save(Session s) => _write(_sessionKey, jsonEncode(s.toJson()));
}

/// Mã "tin cậy thiết bị" theo tài khoản (máy chủ chỉ giữ bản băm) — có thì đăng nhập lần sau không hỏi mã lớp 2.
class TrustedDevice {
  static String _key(String u) => 'erp.mfaDevice.${u.trim().toLowerCase()}';
  static Future<String?> read(String username) => _read(_key(username));
  static Future<void> write(String username, String token) => _write(_key(username), token);
  static Future<void> clear(String username) => _delete(_key(username));
}
