import 'dart:math';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'config.dart';

/// Lỗi máy chủ trả về (thông điệp tiếng Việt lấy từ `message`).
class ApiException implements Exception {
  ApiException(this.message, {this.status, this.code});
  final String message;
  final int? status;
  final String? code;

  @override
  String toString() => message;
}

/// Thông tin đăng nhập hiện tại mà mọi lượt gọi API cần.
class ApiAuth {
  const ApiAuth({required this.token, this.companyId});
  final String token;
  final int? companyId;
}

/// Gọi API ERP: gắn khoá đăng nhập, đơn vị đang làm việc (X-Company-Id), mã thiết bị (X-Erp-Device, cho bước tin cậy thiết bị khi đăng nhập).
/// Hết phiên (401) thì báo [onUnauthorized] để về màn đăng nhập.
class Api {
  Api({required this.auth, required this.onUnauthorized}) {
    _dio = Dio(BaseOptions(
      baseUrl: AppConfig.apiBase,
      connectTimeout: const Duration(seconds: 15),
      receiveTimeout: const Duration(seconds: 60),
      sendTimeout: const Duration(seconds: 120),
    ));
    _dio.interceptors.add(InterceptorsWrapper(onRequest: (o, h) async {
      final a = auth();
      if (a != null) {
        o.headers['Authorization'] = 'Bearer ${a.token}';
        if (a.companyId != null) o.headers['X-Company-Id'] = '${a.companyId}';
      }
      o.headers['X-Screen'] = 'mobile';
      if (o.path.startsWith('/auth/')) o.headers['X-Erp-Device'] = await deviceId();
      h.next(o);
    }));
  }

  late final Dio _dio;
  final ApiAuth? Function() auth;
  final void Function() onUnauthorized;

  static String? _device;

  /// Mã ngẫu nhiên của máy / trình duyệt này, giữ lâu dài.
  static Future<String> deviceId() async {
    if (_device != null) return _device!;
    final p = await SharedPreferences.getInstance();
    var d = p.getString('erp.device');
    if (d == null) {
      final r = Random.secure();
      d = List.generate(16, (_) => r.nextInt(256).toRadixString(16).padLeft(2, '0')).join();
      await p.setString('erp.device', d);
    }
    return _device = d;
  }

  Future<T> get<T>(String path, [Map<String, dynamic>? query]) =>
      _run(() => _dio.get(path, queryParameters: _clean(query)), path);

  Future<T> post<T>(String path, [Object? body]) => _run(() => _dio.post(path, data: body ?? {}), path);

  Future<T> delete<T>(String path) => _run(() => _dio.delete(path), path);

  /// Tải tệp lên (multipart, trường `file`).
  Future<T> upload<T>(String path, Uint8List bytes, String fileName) => _run(
      () => _dio.post(path, data: FormData.fromMap({'file': MultipartFile.fromBytes(bytes, filename: fileName)})), path);

  /// Tải nội dung tệp (tệp đính kèm).
  Future<Uint8List> bytes(String path) async {
    final r = await _run<dynamic>(() => _dio.get<List<int>>(path, options: Options(responseType: ResponseType.bytes)), path);
    return Uint8List.fromList((r as List).cast<int>());
  }

  static Map<String, dynamic>? _clean(Map<String, dynamic>? q) =>
      q == null ? null : (Map.of(q)..removeWhere((_, v) => v == null || v == ''));

  Future<T> _run<T>(Future<Response<dynamic>> Function() call, String path) async {
    try {
      final r = await call();
      return r.data as T;
    } on DioException catch (e) {
      final res = e.response;
      if (res == null) {
        throw ApiException(e.type == DioExceptionType.connectionTimeout || e.type == DioExceptionType.receiveTimeout
            ? 'Máy chủ không trả lời — kiểm tra mạng rồi thử lại.'
            : 'Không kết nối được máy chủ — kiểm tra mạng rồi thử lại.');
      }
      final data = res.data;
      final msg = data is Map && data['message'] is String ? data['message'] as String : null;
      final code = data is Map && data['code'] is String ? data['code'] as String : null;
      if (res.statusCode == 401 && !path.startsWith('/auth/login') && !path.startsWith('/auth/mfa') && !path.startsWith('/auth/password-change')) {
        onUnauthorized();
        throw ApiException(msg ?? 'Phiên đăng nhập đã hết — đăng nhập lại.', status: 401);
      }
      throw ApiException(msg ?? _statusText(res.statusCode), status: res.statusCode, code: code);
    }
  }

  static String _statusText(int? s) => switch (s) {
        403 => 'Bạn không có quyền thực hiện thao tác này.',
        404 => 'Không tìm thấy dữ liệu.',
        413 => 'Tệp quá lớn.',
        429 => 'Thao tác quá nhanh — chờ một chút rồi thử lại.',
        _ => 'Máy chủ lỗi ($s) — thử lại sau.',
      };
}
