import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/session.dart';
import '../home/home_page.dart' show watchCompany;

/// Tách khoá kỳ "yyyy-MM-dd|yyyy-MM-dd" thành tham số from / to.
Map<String, String> _range(String key) {
  final p = key.split('|');
  return {'from': p[0], 'to': p[1]};
}

Map<String, dynamic> _map(Object? v) => (v as Map?)?.cast<String, dynamic>() ?? <String, dynamic>{};
List<Map<String, dynamic>> rowsOf(Object? v) => ((v as List?) ?? const []).map(_map).toList();
num n(Object? v) => v is num ? v : num.tryParse('${v ?? ''}') ?? 0;

/// Bán hàng trong kỳ: doanh thu thuần, giá vốn, 12 tháng, từng ngày, khách / mặt hàng nhiều nhất, tuổi nợ phải thu (máy chủ: /reports/sales-dashboard).
final salesDashProvider = FutureProvider.family<Map<String, dynamic>, String>((ref, key) async {
  watchCompany(ref);
  return _map(await ref.read(apiProvider).get<Map<String, dynamic>>('/reports/sales-dashboard', _range(key)));
});

/// Mua hàng trong kỳ — dùng phần phải trả 331 và tuổi nợ.
final purchaseDashProvider = FutureProvider.family<Map<String, dynamic>, String>((ref, key) async {
  watchCompany(ref);
  return _map(await ref.read(apiProvider).get<Map<String, dynamic>>('/reports/purchase-dashboard', _range(key)));
});

/// Báo cáo kết quả hoạt động kinh doanh (B02) của kỳ — cùng số liệu báo cáo tài chính trên web.
final plProvider = FutureProvider.family<Map<String, dynamic>, String>((ref, key) async {
  watchCompany(ref);
  return _map(await ref.read(apiProvider).get<Map<String, dynamic>>('/reports/financial', {'code': 'B02', ..._range(key)}));
});

/// Tồn quỹ từng tài khoản tiền (tiền mặt, từng tài khoản ngân hàng, tiền đang chuyển): đầu kỳ, thu, chi, cuối kỳ.
final cashBalancesProvider = FutureProvider.family<List<Map<String, dynamic>>, String>((ref, key) async {
  watchCompany(ref);
  return rowsOf(await ref.read(apiProvider).get<List<dynamic>>('/reports/cash-balances', _range(key)));
});

/// Thu / chi / tồn quỹ từng ngày trong kỳ (tối đa 1 năm).
final cashDailyProvider = FutureProvider.family<Map<String, dynamic>, String>((ref, key) async {
  watchCompany(ref);
  return _map(await ref.read(apiProvider).get<Map<String, dynamic>>('/reports/cash-daily', _range(key)));
});

/// Tuổi nợ theo đối tượng tại một ngày: khoá "131|yyyy-MM-dd" hoặc "331|…".
final debtAgingProvider = FutureProvider.family<Map<String, dynamic>, String>((ref, key) async {
  watchCompany(ref);
  final p = key.split('|');
  return _map(await ref.read(apiProvider).get<Map<String, dynamic>>('/reports/debt-aging', {'account': p[0], 'date': p[1]}));
});

/// Chứng từ còn nợ của một đối tượng: khoá "131|yyyy-MM-dd|partnerId".
final debtDocsProvider = FutureProvider.family<Map<String, dynamic>, String>((ref, key) async {
  watchCompany(ref);
  final p = key.split('|');
  return _map(await ref.read(apiProvider).get<Map<String, dynamic>>('/reports/debt-aging', {'account': p[0], 'date': p[1], 'partnerId': p[2]}));
});
