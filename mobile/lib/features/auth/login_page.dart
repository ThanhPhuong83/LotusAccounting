import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/config.dart';
import '../../core/session.dart';
import '../../core/ui.dart';
import '../../core/widgets.dart';

/// Đăng nhập bằng tài khoản ERP: mật khẩu → (lớp 2: ứng dụng xác thực / mã qua email / mã khôi phục) → (đổi mật khẩu nếu bị yêu cầu).
/// Chọn "Tin cậy thiết bị" thì lần sau trên máy này không hỏi mã lớp 2 (trong số ngày quản trị đặt).
class LoginPage extends ConsumerStatefulWidget {
  const LoginPage({super.key});

  @override
  ConsumerState<LoginPage> createState() => _LoginPageState();
}

enum _Step { password, mfa, enroll, change, recovery }

class _LoginPageState extends ConsumerState<LoginPage> {
  final _user = TextEditingController();
  final _pw = TextEditingController();
  final _code = TextEditingController();
  final _newPw = TextEditingController();
  final _newPw2 = TextEditingController();
  var _step = _Step.password;
  var _busy = false;
  var _hidePw = true;
  String? _error;
  String? _info;

  Map<String, dynamic>? _mfa;
  String _method = 'totp';
  var _trust = true;
  Map<String, dynamic>? _enroll;
  Map<String, dynamic>? _change;
  Map<String, dynamic>? _done;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final why = ref.read(logoutReasonProvider);
      if (why != null) {
        setState(() => _info = why);
        ref.read(logoutReasonProvider.notifier).state = null;
      }
    });
  }

  @override
  void dispose() {
    for (final c in [_user, _pw, _code, _newPw, _newPw2]) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _run(Future<void> Function() f) async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await f();
    } catch (e) {
      if (mounted) setState(() => _error = '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _next(Map<String, dynamic> r) async {
    if (r['password_change'] is Map) {
      setState(() {
        _change = (r['password_change'] as Map).cast<String, dynamic>();
        _step = _Step.change;
        _newPw.clear();
        _newPw2.clear();
      });
    } else if (r['mfa'] is Map) {
      final m = (r['mfa'] as Map).cast<String, dynamic>();
      final methods = ((m['methods'] as List?) ?? []).cast<String>();
      setState(() {
        _mfa = m;
        _trust = (m['trusted_days'] as num? ?? 0) > 0;
        _code.clear();
      });
      if (m['must_enroll'] == true || methods.isEmpty) {
        await _startEnroll();
      } else {
        await _choose(methods.contains('totp') ? 'totp' : methods.first);
      }
    } else if (r['token'] is String) {
      if (r['device_token'] is String) await TrustedDevice.write(_user.text, r['device_token'] as String);
      final codes = (r['recovery_codes'] as List?) ?? (_change?['recovery_codes'] as List?);
      if (codes != null && codes.isNotEmpty) {
        setState(() {
          _done = {...r, 'recovery_codes': codes};
          _step = _Step.recovery;
        });
        return;
      }
      await ref.read(sessionProvider.notifier).signIn(r);
    }
  }

  Future<void> _login() => _run(() async {
        if (_user.text.trim().isEmpty || _pw.text.isEmpty) throw 'Nhập tên đăng nhập và mật khẩu.';
        final r = await ref.read(apiProvider).post<Map<String, dynamic>>('/auth/login', {
          'username': _user.text.trim(),
          'password': _pw.text,
          'device_token': await TrustedDevice.read(_user.text),
        });
        await _next(r);
      });

  Future<void> _choose(String m) async {
    setState(() {
      _method = m;
      _step = _Step.mfa;
      _info = null;
      _code.clear();
    });
    if (m == 'email') await _sendEmail();
  }

  Future<void> _sendEmail() => _run(() async {
        final r = await ref.read(apiProvider).post<Map<String, dynamic>>('/auth/mfa/send-email', {'challenge': _mfa!['challenge']});
        setState(() => _info = '${r['message'] ?? 'Đã gửi mã.'}');
      });

  Future<void> _startEnroll() => _run(() async {
        final r = await ref.read(apiProvider).post<Map<String, dynamic>>('/auth/mfa/enroll', {'challenge': _mfa!['challenge']});
        setState(() {
          _enroll = r;
          _method = 'enroll';
          _step = _Step.enroll;
        });
      });

  Future<void> _verify() => _run(() async {
        final r = await ref.read(apiProvider).post<Map<String, dynamic>>('/auth/mfa/verify', {
          'challenge': _mfa!['challenge'],
          'method': _method,
          'code': _code.text.trim(),
          'trust_device': _trust,
        });
        await _next(r);
      });

  Future<void> _completeChange() => _run(() async {
        if (_newPw.text != _newPw2.text) throw 'Mật khẩu nhập lại không khớp.';
        final r = await ref.read(apiProvider).post<Map<String, dynamic>>('/auth/password-change/complete', {
          'challenge': _change!['challenge'],
          'new_password': _newPw.text,
        });
        await _next(r);
      });

  @override
  Widget build(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final h = MediaQuery.sizeOf(context).height;
    return Scaffold(
      body: Stack(children: [
        Container(
          height: h * .42,
          decoration: const BoxDecoration(
            gradient: LinearGradient(begin: Alignment.topLeft, end: Alignment.bottomRight, colors: [Brand.greenDark, Brand.green]),
            borderRadius: BorderRadius.vertical(bottom: Radius.circular(36)),
          ),
        ),
        SafeArea(
          child: Center(
            child: SingleChildScrollView(
              padding: const EdgeInsets.fromLTRB(20, 24, 20, 24),
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 420),
                child: AutofillGroup(
                  child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                    Center(
                      child: Container(
                        padding: const EdgeInsets.all(10),
                        decoration: BoxDecoration(color: Colors.white, shape: BoxShape.circle, boxShadow: [BoxShadow(color: Colors.black.withValues(alpha: .15), blurRadius: 16)]),
                        child: Image.asset('assets/images/logo.png', height: 72),
                      ),
                    ),
                    const SizedBox(height: 14),
                    Text(AppConfig.appName, textAlign: TextAlign.center, style: const TextStyle(color: Colors.white, fontSize: 24, fontWeight: FontWeight.w800)),
                    const SizedBox(height: 4),
                    const Text('Duyệt · Đề nghị · Báo cáo · Tra cứu', textAlign: TextAlign.center, style: TextStyle(color: Colors.white70)),
                    const SizedBox(height: 24),
                    Panel(
                      margin: EdgeInsets.zero,
                      padding: const EdgeInsets.fromLTRB(20, 24, 20, 20),
                      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                        if (_step == _Step.password) ...[
                          Text('Đăng nhập', style: Theme.of(context).textTheme.titleLarge?.copyWith(fontWeight: FontWeight.w800)),
                          const SizedBox(height: 4),
                          Text('Dùng tài khoản ERP của bạn', style: TextStyle(color: cs.onSurfaceVariant)),
                          const SizedBox(height: 20),
                        ],
                        ..._body(),
                        if (_info != null) ...[
                          const SizedBox(height: 12),
                          Text(_info!, textAlign: TextAlign.center, style: TextStyle(color: cs.primary)),
                        ],
                        if (_error != null) ...[
                          const SizedBox(height: 12),
                          Container(
                            padding: const EdgeInsets.all(10),
                            decoration: BoxDecoration(color: cs.errorContainer, borderRadius: BorderRadius.circular(12)),
                            child: Text(_error!, key: const Key('login-error'), textAlign: TextAlign.center, style: TextStyle(color: cs.onErrorContainer)),
                          ),
                        ],
                      ]),
                    ),
                    const SizedBox(height: 16),
                    Text(AppConfig.server, textAlign: TextAlign.center, style: Theme.of(context).textTheme.bodySmall),
                  ]),
                ),
              ),
            ),
          ),
        ),
      ]),
    );
  }

  Widget _button(String text, VoidCallback? onTap) => FilledButton(
        onPressed: _busy ? null : onTap,
        style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(48)),
        child: _busy ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)) : Text(text),
      );

  Widget _back() => TextButton(
        onPressed: _busy ? null : () => setState(() {
          _step = _Step.password;
          _error = null;
          _info = null;
        }),
        child: const Text('Quay lại đăng nhập'),
      );

  List<Widget> _body() {
    switch (_step) {
      case _Step.password:
        return [
          TextField(
            key: const Key('login-user'),
            controller: _user,
            autofillHints: const [AutofillHints.username],
            textInputAction: TextInputAction.next,
            decoration: const InputDecoration(labelText: 'Tên đăng nhập', prefixIcon: Icon(Icons.person_outline)),
          ),
          const SizedBox(height: 12),
          TextField(
            key: const Key('login-pass'),
            controller: _pw,
            obscureText: _hidePw,
            autofillHints: const [AutofillHints.password],
            onSubmitted: (_) => _login(),
            decoration: InputDecoration(
              labelText: 'Mật khẩu',
              prefixIcon: const Icon(Icons.lock_outline),
              suffixIcon: IconButton(
                tooltip: _hidePw ? 'Hiện mật khẩu' : 'Ẩn mật khẩu',
                icon: Icon(_hidePw ? Icons.visibility_outlined : Icons.visibility_off_outlined),
                onPressed: () => setState(() => _hidePw = !_hidePw),
              ),
            ),
          ),
          const SizedBox(height: 20),
          _button('Đăng nhập', _login),
        ];
      case _Step.mfa:
        final methods = ((_mfa?['methods'] as List?) ?? []).cast<String>();
        const labels = {'totp': 'Ứng dụng xác thực', 'email': 'Mã qua email', 'recovery': 'Mã khôi phục'};
        return [
          Text('Xác thực lớp 2', style: Theme.of(context).textTheme.titleMedium, textAlign: TextAlign.center),
          const SizedBox(height: 12),
          if (methods.length > 1)
            Wrap(spacing: 8, alignment: WrapAlignment.center, children: [
              for (final m in methods)
                ChoiceChip(label: Text(labels[m] ?? m), selected: _method == m, onSelected: _busy ? null : (_) => _choose(m)),
            ]),
          const SizedBox(height: 12),
          Text(
            switch (_method) {
              'email' => 'Nhập mã 6 số gửi tới email ${_mfa?['email_masked'] ?? ''}.',
              'recovery' => 'Nhập một mã khôi phục đã lưu khi cài ứng dụng xác thực.',
              _ => 'Nhập mã 6 số trong ứng dụng xác thực trên điện thoại.',
            },
            textAlign: TextAlign.center,
          ),
          const SizedBox(height: 12),
          TextField(
            key: const Key('mfa-code'),
            controller: _code,
            autofocus: true,
            keyboardType: _method == 'recovery' ? TextInputType.text : TextInputType.number,
            autofillHints: const [AutofillHints.oneTimeCode],
            onSubmitted: (_) => _verify(),
            decoration: const InputDecoration(labelText: 'Mã xác thực'),
          ),
          if (_method == 'email')
            Align(alignment: Alignment.centerRight, child: TextButton(onPressed: _busy ? null : _sendEmail, child: const Text('Gửi lại mã'))),
          if ((_mfa?['trusted_days'] as num? ?? 0) > 0)
            CheckboxListTile(
              contentPadding: EdgeInsets.zero,
              value: _trust,
              onChanged: (v) => setState(() => _trust = v ?? false),
              title: Text('Tin cậy máy này ${_mfa!['trusted_days']} ngày (không hỏi mã lại)'),
            ),
          const SizedBox(height: 12),
          _button('Xác nhận', _verify),
          _back(),
        ];
      case _Step.enroll:
        final qr = '${_enroll?['qr'] ?? ''}';
        final png = qr.startsWith('data:image/png;base64,') ? base64Decode(qr.split(',').last) : null;
        return [
          Text('Cài ứng dụng xác thực', style: Theme.of(context).textTheme.titleMedium, textAlign: TextAlign.center),
          const SizedBox(height: 8),
          const Text('Tài khoản bắt buộc xác thực lớp 2. Mở ứng dụng xác thực (Google Authenticator, Microsoft Authenticator…), '
              'thêm tài khoản bằng mã bí mật dưới đây rồi nhập mã 6 số.'),
          const SizedBox(height: 12),
          if (png != null) Center(child: Image.memory(png, width: 180)),
          SelectableText('${_enroll?['secret'] ?? ''}', textAlign: TextAlign.center, style: const TextStyle(fontFamily: 'monospace', fontSize: 16)),
          TextButton.icon(
            onPressed: () => Clipboard.setData(ClipboardData(text: '${_enroll?['secret'] ?? ''}')),
            icon: const Icon(Icons.copy, size: 18),
            label: const Text('Chép mã bí mật'),
          ),
          TextField(controller: _code, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Mã 6 số')),
          const SizedBox(height: 12),
          _button('Xác nhận', _verify),
          _back(),
        ];
      case _Step.change:
        return [
          Text('Đặt mật khẩu mới', style: Theme.of(context).textTheme.titleMedium, textAlign: TextAlign.center),
          const SizedBox(height: 8),
          Text('${_change?['rules'] ?? ''}', textAlign: TextAlign.center),
          const SizedBox(height: 12),
          TextField(controller: _newPw, obscureText: true, decoration: const InputDecoration(labelText: 'Mật khẩu mới')),
          const SizedBox(height: 12),
          TextField(controller: _newPw2, obscureText: true, decoration: const InputDecoration(labelText: 'Nhập lại mật khẩu mới')),
          const SizedBox(height: 16),
          _button('Đổi mật khẩu và vào', _completeChange),
          _back(),
        ];
      case _Step.recovery:
        final codes = ((_done?['recovery_codes'] as List?) ?? []).cast<Object>().map((e) => '$e').toList();
        return [
          Text('Lưu mã khôi phục', style: Theme.of(context).textTheme.titleMedium, textAlign: TextAlign.center),
          const SizedBox(height: 8),
          const Text('Mỗi mã dùng được một lần khi mất điện thoại có ứng dụng xác thực. Mã chỉ hiện lần này — hãy chép và cất giữ.'),
          const SizedBox(height: 12),
          SelectableText(codes.join('\n'), textAlign: TextAlign.center, style: const TextStyle(fontFamily: 'monospace', fontSize: 16)),
          TextButton.icon(
            onPressed: () {
              Clipboard.setData(ClipboardData(text: codes.join('\n')));
              toast(context, 'Đã chép mã khôi phục.');
            },
            icon: const Icon(Icons.copy, size: 18),
            label: const Text('Chép tất cả'),
          ),
          const SizedBox(height: 12),
          _button('Tôi đã lưu, vào ERP', () => ref.read(sessionProvider.notifier).signIn(_done!)),
        ];
    }
  }
}
