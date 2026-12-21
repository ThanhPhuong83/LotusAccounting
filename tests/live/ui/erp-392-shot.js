// Kiểm tra màn Mua hàng › Hành trình đơn mua hàng — sau `python tests/live/t392.py ui` (để lại dữ liệu), trước clean. Tham số: <company_id> <po_id>.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('console', (m) => { if (m.type() === 'error') errs.push('console: ' + m.text()); });
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  // Từ danh sách đơn mua: chọn đơn, bấm Hành trình → mở thẳng đơn đó.
  await p.goto(E + '/#/purchase/orders'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr', { hasText: 'DM392' }).first().click(); await p.waitForTimeout(300);
  await p.locator('[data-testid=order-journey]').click(); await p.waitForTimeout(1800);
  say(p.url().endsWith('#/purchase/order-journey'), 'nút Hành trình mở màn Hành trình đơn mua hàng');
  say((await p.locator('[data-testid=oj-order-no]').innerText()) === 'DM392', 'mở đúng đơn DM392');
  const cur = flat(await p.locator('[data-testid=oj-current]').innerText());
  say(cur.includes('Đơn đang ở bước Nhận hàng') && cur.includes('giao trễ'), 'dòng bước đang dừng: Nhận hàng, NCC giao trễ: ' + cur);
  const steps = flat(await p.locator('[data-testid=oj-steps]').innerText());
  say(['Đề nghị mua', 'Báo giá NCC', 'Đơn hàng', 'Phê duyệt', 'Nhận hàng', 'Kiểm tra chất lượng', 'Hoá đơn', 'Trả tiền'].every((x) => steps.includes(x)), 'đủ 8 bước');
  say(await p.locator('[data-testid=oj-step-request].is-done').count() === 1 && await p.locator('[data-testid=oj-step-qc].is-done').count() === 1
      && await p.locator('[data-testid=oj-step-receive].is-problem').count() === 1 && await p.locator('[data-testid=oj-step-payment].is-problem').count() === 1,
    'trạng thái bước: đề nghị xong, kiểm CL xong, nhận hàng vướng, trả tiền quá hạn');
  const grid = flat(await p.locator('.oj-lines .dg-table').innerText());
  say(grid.includes('Đã nhận') && grid.includes('Chờ hoá đơn') && grid.includes('Còn phải nhận') && !grid.includes('Đưa vào SX') && !grid.includes('Đã giao'),
    'cột đơn mua: đã nhận, chờ hoá đơn, còn phải nhận; không cột sản xuất / giao');
  const tl = flat(await p.locator('[data-testid=oj-timeline]').innerText());
  say(tl.includes('Đề nghị mua DN392') && tl.includes('BGN392') && tl.includes('Duyệt xong') && tl.includes('Phiếu kiểm') && tl.includes('hàng không đạt, phiếu kiểm')
      && tl.includes('Nhận hoá đơn') && tl.includes('Trả tiền') && tl.includes('Hoá đơn mua hàng'), 'dòng thời gian: đề nghị, báo giá, duyệt, kiểm, trả NCC hàng không đạt, hoá đơn, nhận HĐ, trả tiền: ' + tl);
  say(!tl.includes('Thu tiền'), 'nhãn bước trên dòng thời gian là Trả tiền (không Thu tiền)');
  const pay = flat(await p.locator('.oj-pay').innerText());
  say(pay.includes('1.760.000') && pay.includes('550.000') && pay.includes('1.210.000'), 'trả tiền: 1.760.000 / 550.000 / 1.210.000');
  await p.screenshot({ path: 'erp/erp-392-journey.png', fullPage: true });

  // Bấm mốc phiếu kiểm → mở màn kiểm tra chất lượng.
  await p.locator('[data-testid=oj-timeline] button.link', { hasText: 'Phiếu kiểm' }).first().click(); await p.waitForTimeout(1500);
  say(p.url().endsWith('#/inventory/quality'), 'bấm mốc phiếu kiểm mở màn kiểm tra chất lượng: ' + p.url());

  // Tìm đơn ở ô bên trái: chỉ đơn mua.
  await p.goto(E + '/#/purchase/order-journey'); await p.waitForTimeout(1200);
  await p.locator('[data-testid=oj-search]').fill('hành trình'); await p.waitForTimeout(1200);
  say(await p.locator('[data-testid=oj-order-DM392]').count() === 1, 'tìm theo tên nhà cung cấp ra DM392');
  await p.locator('[data-testid=oj-order-DM392]').click(); await p.waitForTimeout(1500);
  say(await p.locator('[data-testid=oj-view]').count() === 1, 'bấm đơn trong danh sách: hiện hành trình');

  // Hướng dẫn "?" của màn.
  await p.locator('button[title*="Hướng dẫn"], button[aria-label*="Hướng dẫn"]').first().click().catch(() => {}); await p.waitForTimeout(900);
  say(flat(await p.locator('body').innerText()).includes('Các bước của đơn'), 'hướng dẫn màn mở được');
  await p.keyboard.press('Escape');

  // Màn hẹp (điện thoại 400 px): không tràn ngang.
  await p.setViewportSize({ width: 400, height: 900 }); await p.waitForTimeout(800);
  const over = await p.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  say(over <= 1, `màn hẹp không tràn ngang (${over}px)`);
  await p.screenshot({ path: 'erp/erp-392-journey-narrow.png', fullPage: true });

  const real = errs.filter((e) => !e.includes('favicon'));
  say(real.length === 0, 'không lỗi trang / API: ' + real.join(' | '));
  await browser.close();
  process.exit(ok ? 0 : 1);
})();
