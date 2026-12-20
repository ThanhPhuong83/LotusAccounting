import 'package:flutter/widgets.dart';

import 'field_apps.dart';
import 'field_open_io.dart' if (dart.library.js_interop) 'field_open_web.dart' as impl;

/// Mở trang hiện trường [app]; [session] (nếu có) trả phiên dạng trang web để dùng chung, không đăng nhập lại.
Future<void> openField(BuildContext context, FieldApp app, Future<Map<String, dynamic>> Function()? session) => impl.openField(context, app, session);
