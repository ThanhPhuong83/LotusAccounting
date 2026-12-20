import 'package:intl/intl.dart';

final _money = NumberFormat('#,##0', 'vi_VN');
final _qty = NumberFormat('#,##0.###', 'vi_VN');
final _date = DateFormat('dd/MM/yyyy');
final _dateTime = DateFormat('dd/MM/yyyy HH:mm');

num _num(Object? v) => v is num ? v : num.tryParse('${v ?? ''}') ?? 0;

/// 1.234.000
String money(Object? v) => _money.format(_num(v));

/// 1.234.000 đ
String moneyVnd(Object? v) => '${money(v)} đ';

final _c1 = NumberFormat('#,##0.#', 'vi_VN');
final _c2 = NumberFormat('#,##0.##', 'vi_VN');

/// Số tiền gọn cho ô số liệu: 63,96 tỷ · 150 tr · 950.000.
String compactMoney(Object? v) {
  final n = _num(v);
  final a = n.abs();
  if (a >= 1e9) return '${_c2.format(n / 1e9)} tỷ';
  if (a >= 1e6) return '${_c1.format(n / 1e6)} tr';
  return money(n);
}

/// Số lượng: bỏ số 0 thừa sau dấu phẩy.
String qty(Object? v) => _qty.format(_num(v));

DateTime? parseDate(Object? v) => v == null ? null : DateTime.tryParse('$v')?.toLocal();

String date(Object? v) {
  final d = v is DateTime ? v : parseDate(v);
  return d == null ? '' : _date.format(d);
}

String dateTime(Object? v) {
  final d = v is DateTime ? v : parseDate(v);
  return d == null ? '' : _dateTime.format(d);
}

/// yyyy-MM-dd để gửi máy chủ.
String isoDate(DateTime d) => DateFormat('yyyy-MM-dd').format(d);

/// Tên loại chứng từ / đề nghị thường gặp trong danh sách duyệt.
String docTypeName(String kind, String? type) {
  if (kind == 'cash_request') return type == 'receipt' ? 'Đề nghị thu' : 'Đề nghị chi';
  if (kind == 'order') {
    return switch (type) {
      'SO' => 'Đơn đặt hàng',
      'PO' => 'Đơn mua hàng',
      'QT' => 'Báo giá',
      'PR' => 'Đề nghị mua hàng',
      _ => 'Đơn hàng ${type ?? ''}',
    };
  }
  return 'Chứng từ ${type ?? ''}';
}

/// Trạng thái phê duyệt / đề nghị → chữ hiển thị.
String statusName(String? s) => switch (s) {
      'pending' => 'Chờ duyệt',
      'submitted' => 'Chờ duyệt',
      'approved' => 'Đã duyệt',
      'rejected' => 'Từ chối',
      'recalled' => 'Đã rút lại',
      'cancelled' => 'Đã huỷ',
      'draft' => 'Nháp',
      'done' => 'Đã lập phiếu',
      'posted' => 'Đã ghi sổ',
      _ => s ?? '',
    };
