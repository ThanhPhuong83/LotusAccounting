import 'package:flutter/foundation.dart';

/// Cấu hình lúc build (`--dart-define`).
///
/// - Web ESS chạy cùng tên miền với ERP (`/ess/`) nên gọi thẳng `/api` của trang.
/// - App điện thoại: `--dart-define=API_BASE_URL=https://erp.canhbuomdo.com` (mặc định là địa chỉ này).
class AppConfig {
  AppConfig._();

  static const appName = 'Scarlet Sails ERP';
  static const _apiBase = String.fromEnvironment('API_BASE_URL');
  static const _defaultServer = 'https://erp.canhbuomdo.com';

  static String get server {
    if (_apiBase.isNotEmpty) return _apiBase.replaceAll(RegExp(r'/+$'), '');
    if (kIsWeb) return Uri.base.origin;
    return _defaultServer;
  }

  static String get apiBase => '$server/api';
}
