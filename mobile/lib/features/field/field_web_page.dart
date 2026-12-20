import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';
import 'package:permission_handler/permission_handler.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:webview_flutter/webview_flutter.dart';
import 'package:webview_flutter_android/webview_flutter_android.dart';

import '../../core/config.dart';
import '../../core/widgets.dart';
import 'field_apps.dart';

/// Trang hiện trường của ERP trong trình duyệt nhúng (app Android / iPhone).
/// Trang cần tài khoản: nạp một trang tạm cùng địa chỉ máy chủ để ghi phiên của app vào bộ nhớ trang web ("erp.session"), rồi chuyển sang
/// trang hiện trường — dùng chung phiên, không đăng nhập lại. Chỉ mở trang của máy chủ ERP; liên kết khác (bản đồ, gọi điện) mở bằng ứng dụng
/// của máy. Quyền vị trí (vào điểm bán) và máy ảnh (chụp ảnh, quét mã) xin khi trang cần.
class FieldWebPage extends StatefulWidget {
  const FieldWebPage({super.key, required this.app, this.session});

  final FieldApp app;
  final Future<Map<String, dynamic>> Function()? session;

  @override
  State<FieldWebPage> createState() => _FieldWebPageState();
}

class _FieldWebPageState extends State<FieldWebPage> {
  late final WebViewController _c;
  var _progress = 0;
  String? _error;

  String get _origin => Uri.parse(AppConfig.server).origin;

  @override
  void initState() {
    super.initState();
    _c = WebViewController(onPermissionRequest: _onPermission)
      ..setJavaScriptMode(JavaScriptMode.unrestricted)
      ..setNavigationDelegate(
        NavigationDelegate(
          onProgress: (p) => mounted ? setState(() => _progress = p) : null,
          onNavigationRequest: _onNavigate,
          onWebResourceError: (e) {
            if (e.isForMainFrame == true && mounted) setState(() => _error = 'Không mở được trang (${e.description}). Kiểm tra kết nối rồi bấm Tải lại.');
          },
        ),
      );
    final p = _c.platform;
    if (p is AndroidWebViewController) {
      p.setMediaPlaybackRequiresUserGesture(false); // xem trước máy ảnh khi quét mã
      p.setGeolocationPermissionsPromptCallbacks(
        onShowPrompt: (r) async {
          final ok = r.origin.startsWith(_origin) && (await Permission.locationWhenInUse.request()).isGranted;
          return GeolocationPermissionsResponse(allow: ok, retain: false);
        },
      );
      p.setOnShowFileSelector(_pickFile);
    }
    _load();
  }

  Future<void> _load() async {
    setState(() => _error = null);
    final get = widget.session;
    if (get == null) {
      await _c.loadRequest(Uri.parse(widget.app.url));
      return;
    }
    try {
      final m = await get();
      final s = jsonEncode(m).replaceAll('<', r'\u003c'); // chuỗi JSON đặt trong thẻ script
      final target = jsonEncode(widget.app.url);
      final cid = jsonEncode('${m['companyId'] ?? ''}');
      await _c.loadHtmlString(
        '<!doctype html><meta name="viewport" content="width=device-width"><body><script>'
        'localStorage.setItem("erp.session", JSON.stringify($s));'
        'if ($cid) localStorage.setItem("erp.lastCompany", $cid);'
        'location.replace($target);</script></body>',
        // Địa chỉ của trang tạm phải khác đường dẫn trang đích ("/"): chỉ khác phần # thì trình duyệt không nạp trang mới.
        baseUrl: '$_origin/app-handoff',
      );
    } catch (e) {
      if (mounted) setState(() => _error = '$e');
    }
  }

  NavigationDecision _onNavigate(NavigationRequest r) {
    final u = Uri.tryParse(r.url);
    if (u == null || r.url.startsWith('$_origin/') || r.url == _origin || u.scheme == 'about' || u.scheme == 'data' || u.scheme == 'blob') {
      return NavigationDecision.navigate;
    }
    launchUrl(u, mode: LaunchMode.externalApplication);
    return NavigationDecision.prevent;
  }

  // Máy ảnh cho trang (quét mã ở kho / trạm). Android: app phải được cấp quyền máy ảnh trước; iPhone: hệ thống tự hỏi người dùng
  // (lời nhắn NSCameraUsageDescription), không xin qua permission_handler.
  Future<void> _onPermission(WebViewPermissionRequest r) async {
    final camera = r.types.contains(WebViewPermissionResourceType.camera);
    if (camera && Platform.isAndroid && !(await Permission.camera.request()).isGranted) return r.deny();
    return r.grant();
  }

  // Ô chọn tệp của trang (Android): chụp ảnh khi trang yêu cầu chụp, không thì chọn ảnh có sẵn.
  Future<List<String>> _pickFile(FileSelectorParams p) async {
    final x = await ImagePicker().pickImage(source: p.isCaptureEnabled ? ImageSource.camera : ImageSource.gallery, maxWidth: 2560, imageQuality: 85);
    return x == null ? [] : [Uri.file(x.path).toString()];
  }

  @override
  Widget build(BuildContext context) {
    return PopScope(
      canPop: false,
      onPopInvokedWithResult: (didPop, _) async {
        if (didPop) return;
        if (await _c.canGoBack()) {
          await _c.goBack();
        } else if (context.mounted) {
          Navigator.of(context).pop();
        }
      },
      child: Scaffold(
        appBar: AppBar(
          toolbarHeight: 48,
          leading: IconButton(tooltip: 'Đóng', icon: const Icon(Icons.close), onPressed: () => Navigator.of(context).pop()),
          title: Text(widget.app.title),
          actions: [IconButton(tooltip: 'Tải lại', icon: const Icon(Icons.refresh), onPressed: _load)],
          bottom: _progress > 0 && _progress < 100
              ? PreferredSize(
                  preferredSize: const Size.fromHeight(2),
                  child: LinearProgressIndicator(value: _progress / 100, minHeight: 2),
                )
              : null,
        ),
        body: _error != null ? ErrorView(message: _error!, onRetry: _load) : WebViewWidget(controller: _c),
      ),
    );
  }
}
