import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:web/web.dart' as web;

import 'field_apps.dart';

/// Web ESS (cùng máy chủ với trang web ERP): mở thẻ mới ngay trong lúc bấm (trình duyệt không chặn), ghi phiên vào bộ nhớ của trang web
/// ("erp.session" — cùng token với Web ESS) rồi chuyển thẻ đó sang trang hiện trường. Trình duyệt chặn thẻ mới thì mở ngay tại thẻ này.
Future<void> openField(BuildContext context, FieldApp app, Future<Map<String, dynamic>> Function()? session) async {
  final tab = web.window.open('', '_blank');
  try {
    if (session != null) {
      final s = await session();
      web.window.localStorage.setItem('erp.session', jsonEncode(s));
      final cid = s['companyId'];
      if (cid != null) web.window.localStorage.setItem('erp.lastCompany', '$cid');
    }
  } catch (_) {
    tab?.close();
    rethrow;
  }
  if (tab != null) {
    tab.location.href = app.url;
  } else {
    web.window.location.href = app.url;
  }
}
