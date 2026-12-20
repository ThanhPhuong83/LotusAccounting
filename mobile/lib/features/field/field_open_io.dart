import 'package:flutter/material.dart';

import 'field_apps.dart';
import 'field_web_page.dart';

/// App cài đặt: trang hiện trường trong trình duyệt nhúng, toàn màn hình (không có thanh thẻ của app).
Future<void> openField(BuildContext context, FieldApp app, Future<Map<String, dynamic>> Function()? session) => Navigator.of(context, rootNavigator: true).push(
  MaterialPageRoute(
    builder: (_) => FieldWebPage(app: app, session: session),
  ),
);
