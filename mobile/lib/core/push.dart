import 'dart:async';

import 'package:firebase_core/firebase_core.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/foundation.dart';
import 'package:package_info_plus/package_info_plus.dart';

import 'api.dart';

/// Thông báo đẩy qua Firebase Cloud Messaging: điện thoại báo cả khi app đóng (chứng từ chờ duyệt, kết quả duyệt…).
///
/// Cấu hình Firebase của ERP truyền lúc build, không cần tệp google-services.json / GoogleService-Info.plist trong repo:
///
///     --dart-define=FIREBASE_PROJECT_ID=... --dart-define=FIREBASE_SENDER_ID=... --dart-define=FIREBASE_API_KEY=...
///     --dart-define=FIREBASE_ANDROID_APP_ID=... --dart-define=FIREBASE_IOS_APP_ID=... --dart-define=FIREBASE_IOS_BUNDLE_ID=...
///
/// Thiếu cấu hình (hoặc chạy trên web) thì [configured] = false, mọi hàm không làm gì — app vẫn dùng chuông thông báo trong app.
/// Máy chủ cần khoá tài khoản dịch vụ Firebase (`Push:FcmServiceAccountFile`).
class PushService {
  PushService._();
  static final instance = PushService._();

  static const _projectId = String.fromEnvironment('FIREBASE_PROJECT_ID');
  static const _senderId = String.fromEnvironment('FIREBASE_SENDER_ID');
  static const _apiKey = String.fromEnvironment('FIREBASE_API_KEY');
  static const _androidAppId = String.fromEnvironment('FIREBASE_ANDROID_APP_ID');
  static const _iosAppId = String.fromEnvironment('FIREBASE_IOS_APP_ID');
  static const _iosBundleId = String.fromEnvironment('FIREBASE_IOS_BUNDLE_ID');

  static String get _appId => defaultTargetPlatform == TargetPlatform.iOS ? _iosAppId : _androidAppId;

  static bool get configured =>
      !kIsWeb && _projectId.isNotEmpty && _senderId.isNotEmpty && _apiKey.isNotEmpty && _appId.isNotEmpty;

  bool _ready = false;
  String? _token;
  final _subs = <StreamSubscription<dynamic>>[];

  Future<bool> _init() async {
    if (_ready) return true;
    if (!configured) return false;
    try {
      if (Firebase.apps.isEmpty) {
        await Firebase.initializeApp(
          options: FirebaseOptions(
            apiKey: _apiKey,
            appId: _appId,
            messagingSenderId: _senderId,
            projectId: _projectId,
            iosBundleId: _iosBundleId.isEmpty ? null : _iosBundleId,
          ),
        );
      }
      _ready = true;
    } catch (e) {
      debugPrint('Firebase lỗi: $e');
    }
    return _ready;
  }

  /// Sau khi đăng nhập: xin quyền, lấy mã máy, đăng ký với máy chủ; nghe tin khi app đang mở / khi bấm thông báo.
  Future<void> start(Api api, {required void Function(RemoteMessage m) onMessage, required void Function(Map<String, dynamic> data) onOpen}) async {
    if (!await _init()) return;
    try {
      final fm = FirebaseMessaging.instance;
      final perm = await fm.requestPermission(alert: true, badge: true, sound: true);
      if (perm.authorizationStatus == AuthorizationStatus.denied) return;
      await fm.setForegroundNotificationPresentationOptions(alert: true, badge: true, sound: true);
      // Gửi theo mã máy (registration token) — cách mặc định của Firebase; cách gửi theo mã cài đặt (FID, register / onRegistered)
      // phải bật riêng trên máy và máy chủ gửi khác, chưa dùng.
      // ignore: deprecated_member_use
      final token = await fm.getToken();
      if (token != null) await _register(api, token);
      for (final s in _subs) {
        await s.cancel();
      }
      _subs
        ..clear()
        // ignore: deprecated_member_use
        ..add(fm.onTokenRefresh.listen((t) => _register(api, t)))
        ..add(FirebaseMessaging.onMessage.listen(onMessage))
        ..add(FirebaseMessaging.onMessageOpenedApp.listen((m) => onOpen(m.data)));
      final first = await fm.getInitialMessage();
      if (first != null) onOpen(first.data);
    } catch (e) {
      debugPrint('Đăng ký thông báo đẩy lỗi: $e');
    }
  }

  Future<void> _register(Api api, String token) async {
    final info = await PackageInfo.fromPlatform();
    await api.post('/push/devices', {
      'token': token,
      'platform': defaultTargetPlatform == TargetPlatform.iOS ? 'ios' : 'android',
      'app_version': '${info.version}+${info.buildNumber}',
      'device_name': defaultTargetPlatform.name,
    });
    _token = token;
  }

  /// Đăng xuất: máy này thôi nhận thông báo của tài khoản.
  Future<void> stop(Api api) async {
    for (final s in _subs) {
      await s.cancel();
    }
    _subs.clear();
    final t = _token;
    _token = null;
    if (t != null) await api.post('/push/devices/remove', {'token': t});
  }
}
