import 'package:erp_mobile/features/sales/order_form_page.dart';
import 'package:erp_mobile/features/sales/order_journey_page.dart';
import 'package:erp_mobile/features/sales/sales_data.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('dòng hàng: tiền hàng, chiết khấu, thuế GTGT làm tròn như máy chủ; dữ liệu gửi đi', () {
    final l = OrderLine(item: {'id': 7, 'code': 'TP-BO'}, quantity: 3, price: 1234567, discountRate: 2.5, vatRate: 10);
    expect(l.goods, 3703701);
    expect(l.discount, 92593); // 3.703.701 × 2,5% = 92.592,525 → 92.593
    expect(l.vat, 361111); // (3.703.701 − 92.593) × 10% = 361.110,8 → 361.111
    expect(l.total, 3703701 - 92593 + 361111);
    expect(l.toJson(), {'item_id': 7, 'quantity': 3, 'unit_price': 1234567, 'discount_rate': 2.5, 'vat_rate': 10});
    final free = OrderLine(item: {'id': 8}, quantity: 2, price: 500000);
    expect(free.vat, 0);
    expect(free.toJson()['discount_rate'], isNull);
    expect(free.toJson()['vat_rate'], isNull);
  });

  test('trạng thái đơn hàng, hoá đơn điện tử; liên kết gọi / bản đồ', () {
    expect(orderStatus('open').$1, 'Đang thực hiện');
    expect(orderStatus('done').$1, 'Hoàn thành');
    expect(einvoiceStatus('accepted').$1, 'Đã có mã CQT');
    expect(einvoiceLive('issued'), isTrue);
    expect(einvoiceLive('external'), isFalse); // xuất ngoài phần mềm — không gửi lại từ ERP
    expect(telUri('0903 123.456').toString(), 'tel:0903123456');
    expect(mapsUri('12 Nguyễn Huệ, Q.1').queryParameters['query'], '12 Nguyễn Huệ, Q.1');
  });

  test('hành trình đơn: số từng dòng theo loại đơn, mở mốc trên dòng thời gian, trạng thái bước', () {
    // Đơn mua: luôn có đã nhận / đã nhận HĐ / còn phải nhận; ô khác chỉ khi có số.
    final po = journeyLineFacts('PO', {'delivered_qty': 60, 'draft_delivered_qty': 0, 'invoiced_qty': 0, 'await_invoice_qty': 60, 'draft_invoiced_qty': 0, 'remaining_qty': 40});
    expect(po.map((x) => x.$1), ['Đã nhận', 'Đã nhận HĐ', 'Chờ hoá đơn', 'Còn phải nhận']);
    expect(po.first.$2, '60');
    // Đơn bán: cột sản xuất / soạn / khách nhận chỉ khi có; null (không giao hiện trường) thì ẩn.
    final so = journeyLineFacts('SO', {'production_qty': 5, 'produced_qty': 2, 'pick_qty': 0, 'picked_qty': 0, 'short_qty': 0, 'delivered_qty': 1.5,
      'draft_delivered_qty': 0, 'received_qty': null, 'invoiced_qty': 0, 'draft_invoiced_qty': 1, 'remaining_qty': 3.5});
    expect(so.map((x) => x.$1), ['Đưa vào SX', 'Đã SX', 'Đã giao', 'Đã lập HĐ', 'HĐ nháp', 'Còn phải giao']);
    expect(so[2].$2, '1,5');
    expect(journeyEventRoute({'open': 'voucher', 'id': 12}, 9), '/doc/voucher/12');
    expect(journeyEventRoute({'open': 'invoice-receipt', 'id': 30}, 9), '/doc/voucher/30');
    expect(journeyEventRoute({'open': 'invoice-receipt', 'id': null}, 9), isNull);
    expect(journeyEventRoute({'open': 'order', 'id': 4}, 9), '/doc/order/4');
    expect(journeyEventRoute({'open': 'approval', 'id': 77}, 9), '/doc/order/9');
    expect(journeyEventRoute({'open': 'qc', 'id': 5}, 9), isNull); // phiếu kiểm chỉ xem trên web
    expect(journeyEventRoute({'open': null, 'id': null}, 9), isNull);
    expect(journeyState('problem').$1, 'Có vướng');
    expect(journeyState('skip').$1, 'Không áp dụng');
    expect(journeyEventStatus('rejected-open'), 'Không đạt, chưa xử lý');
  });
}
