// Kiểm tra màn kết nối nhà cung cấp hoá đơn điện tử (sau `python tests/live/t217.py run`, trước clean; máy chủ giả lập fake_sinvoice.py đang chạy):
//   * Kết nối: 2 kết nối (Mặc định giả lập, Viettel thu — biến mật khẩu đã đặt, 5 hoá đơn đã cấp số); thêm kết nối Viettel chi nhánh (gợi ý, bắt buộc),
//     thử kết nối (đăng nhập được), xoá.
//   * Mẫu số, ký hiệu: cột Kết nối / Mã mẫu (NCC).
//   * Hoá đơn điện tử: hộp Huỷ có văn bản thoả thuận; chi tiết hoá đơn đứt kết nối có bước "Tra theo mã giao dịch", "Lấy XML có chữ ký".
// Tham số: <company_id> [tiền tố tên ảnh]. Ảnh thêm / xoá kết nối thật (xoá lại ngay).
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-217';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');

  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  const p = await ctx.newPage();
  const errs = [];
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.request().method() + ' ' + r.url().replace(E, '')); });
  await p.goto(E);
  await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
  await p.waitForTimeout(1500);
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; s.scope = null; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1500);
  const rows = () => p.locator('.dg-table').first().locator('tbody tr');

  // 1) Kết nối nhà cung cấp.
  await p.goto(E + '/#/sales/einvoice-connections'); await p.waitForTimeout(2500);
  let g = flat(await p.locator('.dg-table').first().innerText());
  say(await rows().count() === 2 && g.includes('Viettel thu') && g.includes('Mặc định') && g.includes('EINV_T217_PW') && !g.includes('(chưa đặt)'),
    `danh sách 2 kết nối, biến mật khẩu đã đặt: ${g.slice(0, 200)}`);
  await p.screenshot({ path: `erp/${name}-connections.png`, fullPage: true });
  await p.locator('.toolbar button', { hasText: 'Thêm kết nối' }).click(); await p.waitForTimeout(800);
  await p.fill('[data-testid=conn-name]', 'Viettel chi nhanh');
  await p.selectOption('[data-testid=conn-provider]', 'viettel'); await p.waitForTimeout(300);
  const dlg = flat(await p.locator('.dlg').last().innerText());
  say(dlg.includes('api-vinvoice.viettel.vn') && dlg.includes('mã mẫu') && dlg.includes('văn bản thoả thuận'), 'hộp thêm kết nối Viettel: gợi ý địa chỉ, mã mẫu, văn bản thoả thuận');
  await p.fill('[data-testid=conn-url]', 'http://127.0.0.1:9444/services/einvoiceapplication/api/');
  await p.fill('[data-testid=conn-user]', '0101112217-509');
  await p.fill('[data-testid=conn-secret]', 'EINV_T217_PW');
  await p.locator('.dlg input.mono').first().fill('0101112217-001');
  await p.screenshot({ path: `erp/${name}-add.png` });
  await p.locator('.dlg button', { hasText: 'Lưu' }).click(); await p.waitForTimeout(1500);
  say(await rows().count() === 3, 'đã thêm kết nối chi nhánh');
  await rows().filter({ hasText: 'Viettel chi nhanh' }).first().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Thử kết nối' }).click(); await p.waitForTimeout(2000);
  say(flat(await p.locator('body').innerText()).includes('Đăng nhập Viettel được'), 'thử kết nối: đăng nhập được');
  await p.locator('.toolbar button', { hasText: 'Xoá' }).click(); await p.waitForTimeout(600);
  await p.locator('.dlg button', { hasText: 'Xoá' }).last().click(); await p.waitForTimeout(1500);
  say(await rows().count() === 2, 'đã xoá kết nối chi nhánh');

  // 2) Mẫu số, ký hiệu: kết nối + mã mẫu.
  await p.goto(E + '/#/sales/einvoice-series'); await p.waitForTimeout(2500);
  g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('Viettel thu') && g.includes('1/001') && g.includes('Mặc định (mặc định)'), `ký hiệu: kết nối / mã mẫu: ${g.slice(0, 220)}`);
  await p.screenshot({ path: `erp/${name}-series.png`, fullPage: true });

  // 3) Hoá đơn điện tử: hoá đơn đã phát hành không huỷ (TT 91/2026) — chỉ còn "Bỏ nháp"; chi tiết có tra theo mã giao dịch.
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(2500);
  const r3 = rows().filter({ hasText: '2.200.000' }).first();
  await r3.click(); await p.waitForTimeout(300);
  say(await p.locator('.toolbar button', { hasText: 'Huỷ HĐ' }).count() === 0
      && await p.locator('.toolbar button', { hasText: 'Bỏ nháp' }).isDisabled(), 'không còn nút huỷ hoá đơn đã phát hành');
  await r3.click({ button: 'right' }); await p.waitForTimeout(400);
  say(await p.getByText('Huỷ hoá đơn…').count() === 0, 'menu dòng: không còn huỷ hoá đơn');
  await p.screenshot({ path: `erp/${name}-cancel.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Chi tiết' }).click(); await p.waitForTimeout(1500);
  const det = flat(await p.locator('.dlg').last().innerText());
  say(det.includes('Tra theo mã giao dịch') && det.includes('Lấy XML có chữ ký') && det.includes('C26TVT'), `chi tiết: tra mã giao dịch, XML có chữ ký: ${det.slice(0, 160)}`);
  await p.screenshot({ path: `erp/${name}-detail.png` });
  say(errs.length === 0, `không lỗi: ${errs.join(' | ')}`);
  await ctx.close();
  await browser.close();
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
