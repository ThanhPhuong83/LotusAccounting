import 'package:flutter/material.dart';

/// Hướng dẫn sử dụng app (mục Tôi › Hướng dẫn) — cùng nội dung docs/HUONG_DAN_APP_DIEN_THOAI.md.
class HelpPage extends StatelessWidget {
  const HelpPage({super.key});

  static const _sections = <(IconData, String, List<String>)>[
    (Icons.login, 'Đăng nhập', [
      'Dùng tài khoản ERP như trên web. Tài khoản bật xác thực 2 lớp thì nhập mã 6 số từ ứng dụng xác thực, mã qua email hoặc mã khôi phục.',
      'Đánh dấu "Tin cậy máy này" để lần sau trên máy này không hỏi mã lớp 2 (trong số ngày quản trị đặt).',
      'Được vào nhiều đơn vị: chọn đơn vị khi vào; đổi ở mục Tôi › Đơn vị làm việc.',
    ]),
    (Icons.home_outlined, 'Trang chủ', [
      'Thanh dưới có các thẻ Trang chủ, Duyệt, Chức năng, Tôi. Thẻ Chức năng gom mọi chức năng theo nhóm; trang chủ có lối tắt cho việc hay dùng.',
      'Số dư tiền mặt, tiền gửi, phải thu, phải trả tới hôm nay và doanh thu / chi phí 6 tháng (cần quyền xem báo cáo). Số gọn (tr = triệu) kèm số đầy đủ bên dưới.',
      'Việc cần làm của đơn vị: chứng từ chờ duyệt, nợ quá hạn, hạn nộp thuế… Kéo xuống để tải lại.',
      'Chuông góc trên: thông báo của bạn (chờ bạn duyệt, kết quả duyệt…) và của đơn vị. Mở chuông là đánh dấu đã đọc.',
    ]),
    (Icons.fact_check_outlined, 'Duyệt chứng từ', [
      'Thẻ "Chờ tôi duyệt": chứng từ, đề nghị thu chi, đơn hàng đang chờ đúng cấp bạn giữ (kể cả khi được người khác uỷ quyền).',
      'Bấm một dòng để xem nội dung, các cấp duyệt, lịch sử và tệp đính kèm; bấm Duyệt hoặc Từ chối (từ chối phải ghi lý do).',
      'Duyệt nhiều chứng từ: giữ lâu một dòng để chọn, chọn thêm dòng khác rồi bấm Duyệt / Từ chối ở dưới.',
      'Thẻ "Tôi đã gửi": theo dõi chứng từ bạn gửi duyệt; nút ⋮ ở màn chi tiết để rút lại khi còn chờ duyệt.',
      'Đi vắng: mục Tôi › Uỷ quyền duyệt khi vắng — chọn người duyệt thay và khoảng ngày.',
    ]),
    (Icons.request_quote_outlined, 'Đề nghị thu / chi', [
      'Chức năng › Lập đề nghị (hoặc lối tắt ở trang chủ): chọn đề nghị chi / thu, nhập số tiền, lý do, đối tượng (bắt buộc khi tài khoản theo dõi đối tượng), TK đối ứng.',
      'Chụp / chọn ảnh hoá đơn, chứng từ giấy để đính kèm (ảnh tự thu nhỏ, tối đa 10 MB mỗi tệp).',
      '"Lưu và gửi duyệt" gửi ngay theo quy trình duyệt; "Lưu nháp" để sửa sau. Đề nghị bị từ chối sửa được rồi gửi lại.',
      'Chức năng › Đề nghị thu chi: danh sách "Của tôi" hiện trạng thái và đang chờ ai duyệt; "Cả đơn vị" xem đề nghị trong phạm vi dữ liệu của bạn.',
    ]),
    (Icons.search, 'Tra cứu', [
      'Chức năng › Công nợ: gõ mã, tên, mã số thuế hoặc số điện thoại — xem phải thu (TK 131), phải trả (TK 331) tới hôm nay và hạn mức nợ.',
      'Chức năng › Tồn kho, giá: gõ mã, tên hoặc mã vạch — xem tồn theo từng kho, giá bán danh mục; bấm "Xem giá theo bảng giá" để xem giá bảng giá bán đang hiệu lực cho số lượng 1 (chưa theo khách cụ thể).',
    ]),
    (Icons.notifications_active_outlined, 'Thông báo, bảo mật', [
      'App trên điện thoại báo ngay khi có chứng từ chờ bạn duyệt và khi chứng từ bạn gửi được duyệt / bị từ chối, cả khi app đóng. Bấm thông báo để mở đúng chứng từ.',
      'Mục Tôi › Khoá bằng vân tay / khuôn mặt: hỏi khi mở app và khi quay lại sau 2 phút.',
      'Đăng xuất thì máy này thôi nhận thông báo của tài khoản.',
      'Bản web (Web ESS) mở ở địa chỉ ERP thêm /ess/ — dùng trên máy tính hoặc điện thoại chưa cài app; bản web không có thông báo đẩy và khoá vân tay.',
    ]),
  ];

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Hướng dẫn sử dụng')),
        body: ListView(padding: const EdgeInsets.only(bottom: 24), children: [
          for (final (icon, title, lines) in _sections)
            ExpansionTile(
              leading: Icon(icon),
              title: Text(title, style: const TextStyle(fontWeight: FontWeight.w600)),
              childrenPadding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
              expandedCrossAxisAlignment: CrossAxisAlignment.start,
              children: [
                for (final l in lines)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 8),
                    child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                      const Text('•  '),
                      Expanded(child: Text(l)),
                    ]),
                  ),
              ],
            ),
        ]),
      );
}
