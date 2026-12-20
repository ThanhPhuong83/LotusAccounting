import 'package:flutter/foundation.dart';
import 'package:local_auth/local_auth.dart';
import 'package:shared_preferences/shared_preferences.dart';

/// Khoá app bằng vân tay / khuôn mặt / mã máy khi mở lại (người dùng tự bật ở mục Tôi). Không có trên web.
class AppLock {
  static const _key = 'erp.lock';
  static final _auth = LocalAuthentication();

  static Future<bool> supported() async {
    if (kIsWeb) return false;
    try {
      return await _auth.isDeviceSupported();
    } catch (_) {
      return false;
    }
  }

  static Future<bool> enabled() async => !kIsWeb && ((await SharedPreferences.getInstance()).getBool(_key) ?? false);

  static Future<void> setEnabled(bool on) async => (await SharedPreferences.getInstance()).setBool(_key, on);

  static Future<bool> unlock() async {
    try {
      return await _auth.authenticate(localizedReason: 'Mở khoá Scarlet Sails ERP', persistAcrossBackgrounding: true);
    } catch (_) {
      return false;
    }
  }
}
