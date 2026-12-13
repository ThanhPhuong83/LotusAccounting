// Kiểm tra module "Hoá đơn" trên thanh bên: 4 nhóm (đầu ra, xử lý sai sót, đầu vào, đăng ký / thiết lập); khoá màn cũ vẫn mở đúng module. Không cần dữ liệu.
const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.locator('.rail-btn', { hasText: 'Hoá đơn' }).first().click(); await p.waitForTimeout(800);
  const groups = (await p.locator('.side-group > .side-group-title').allInnerTexts()).map((t) => t.split('\n')[0].trim().toUpperCase());
  const want = ['HOÁ ĐƠN ĐẦU RA', 'XỬ LÝ SAI SÓT', 'HOÁ ĐƠN ĐẦU VÀO', 'ĐĂNG KÝ, THIẾT LẬP'];
  say(JSON.stringify(groups) === JSON.stringify(want), `nhóm theo thứ tự (${groups.join(' | ')})`);
  const side = await p.locator('.side-group').allInnerTexts();
  const all = side.join('\n');
  for (const t of ['Hoá đơn điện tử', 'cần xử lý', 'Lịch sử truyền nhận', '04/SS-HĐĐT', '01/BK-ĐCTT', 'Hoá đơn đầu vào', 'Nhập hoá đơn mua từ tệp XML',
    '01/ĐKTĐ-HĐĐT', 'Mẫu số, ký hiệu', 'Kết nối nhà cung cấp', 'Cấu hình hoá đơn điện tử']) say(all.includes(t), 'có màn: ' + t);
  await p.screenshot({ path: 'erp/erp-invoice-menu.png' });
  // Bán hàng / Mua hàng không còn các màn đã chuyển.
  await p.locator('.rail-btn', { hasText: 'Bán hàng' }).first().click(); await p.waitForTimeout(600);
  const sales = (await p.locator('.side-group').allInnerTexts()).join('\n');
  say(!sales.includes('01/ĐKTĐ') && !sales.includes('Kết nối nhà cung cấp') && sales.includes('Hoá đơn bán hàng') && sales.includes('Nhập hoá đơn bán từ tệp XML'),
      'Bán hàng: còn hoá đơn bán hàng, không còn nhóm hoá đơn điện tử');
  await p.locator('.rail-btn', { hasText: 'Mua hàng' }).first().click(); await p.waitForTimeout(600);
  const pur = (await p.locator('.side-group').allInnerTexts()).join('\n');
  say(!pur.includes('Hoá đơn đầu vào') && pur.includes('Hoá đơn mua hàng'), 'Mua hàng: còn hoá đơn mua hàng, không còn hoá đơn đầu vào');
  // Địa chỉ cũ vẫn mở được, thanh bên chuyển sang module Hoá đơn.
  await p.goto(E + '/#/sales/einvoice-registration'); await p.waitForTimeout(1500);
  say((await p.locator('.rail-btn.is-on').innerText()).includes('Hoá đơn'), 'địa chỉ cũ → module Hoá đơn');
  await p.goto(E + '/#/purchase/input-invoices'); await p.waitForTimeout(1500);
  say((await p.locator('.rail-btn.is-on').innerText()).includes('Hoá đơn'), 'hoá đơn đầu vào → module Hoá đơn');
  say(errs.length === 0, 'không lỗi trang' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
