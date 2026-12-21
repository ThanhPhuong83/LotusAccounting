// Kiểm tra màn Bán hàng › Hành trình đơn hàng — sau `python tests/live/t391.py ui` (để lại dữ liệu), trước clean. Tham số: <company_id> <so_id>.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const so = Number(process.argv[3]);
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

  // Từ danh sách đơn: chọn đơn, bấm Hành trình → mở thẳng đơn đó.
  await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr', { hasText: 'DH391' }).first().click(); await p.waitForTimeout(300);
  await p.locator('[data-testid=order-journey]').click(); await p.waitForTimeout(1800);
  say(p.url().endsWith('#/sales/order-journey'), 'nút Hành trình mở màn Hành trình đơn hàng');
  say((await p.locator('[data-testid=oj-order-no]').innerText()) === 'DH391', 'mở đúng đơn DH391');
  const cur = flat(await p.locator('[data-testid=oj-current]').innerText());
  say(cur.includes('Đơn đang ở bước Sản xuất') && cur.includes('quá ngày hoàn thành'), 'dòng bước đang dừng: Sản xuất, lệnh trễ');
  const steps = flat(await p.locator('[data-testid=oj-steps]').innerText());
  say(['Báo giá', 'Đơn hàng', 'Phê duyệt', 'Sản xuất', 'Soạn kho', 'Giao hàng', 'Hoá đơn', 'Thu tiền'].every((x) => steps.includes(x)), 'đủ 8 bước');
  say(await p.locator('[data-testid=oj-step-production].is-problem').count() === 1 && await p.locator('[data-testid=oj-step-approval].is-done').count() === 1
      && await p.locator('[data-testid=oj-step-pick].is-skip').count() === 1 && await p.locator('[data-testid=oj-step-payment].is-problem').count() === 1,
    'trạng thái bước: duyệt xong, sản xuất vướng, soạn kho không áp dụng, thu tiền quá hạn');
  const grid = flat(await p.locator('.oj-lines .dg-table').innerText());
  say(grid.includes('Đưa vào SX') && grid.includes('Đã sản xuất') && !grid.includes('Cần soạn') && !grid.includes('Khách đã nhận'), 'cột: có sản xuất, ẩn soạn kho / khách nhận');
  const tl = flat(await p.locator('[data-testid=oj-timeline]').innerText());
  say(tl.includes('Báo giá BG391') && tl.includes('Duyệt xong') && tl.includes('Lệnh sản xuất') && tl.includes('Phiếu giao hàng') && tl.includes('Hoá đơn bán hàng')
      && tl.includes('Thu tiền'), 'dòng thời gian: báo giá, duyệt, lệnh SX, phiếu giao, hoá đơn, thu tiền');
  const pay = flat(await p.locator('.oj-pay').innerText());
  say(pay.includes('440.000') && pay.includes('100.000') && pay.includes('340.000'), 'thu tiền: 440.000 / 100.000 / 340.000');
  await p.screenshot({ path: 'erp/erp-391-journey.png', fullPage: true });

  // Bấm mốc lệnh sản xuất → mở lệnh.
  await p.locator('[data-testid=oj-timeline] button.link', { hasText: 'Lệnh sản xuất' }).first().click(); await p.waitForTimeout(1500);
  say(p.url().endsWith('#/costing/production-orders'), 'bấm mốc lệnh sản xuất mở màn lệnh sản xuất');

  // Tìm đơn ở ô bên trái.
  await p.goto(E + '/#/sales/order-journey'); await p.waitForTimeout(1200);
  await p.locator('[data-testid=oj-search]').fill('hành trình'); await p.waitForTimeout(1200);
  say(await p.locator('[data-testid=oj-order-DH391]').count() === 1, 'tìm theo tên khách ra DH391');
  await p.locator('[data-testid=oj-order-DH391]').click(); await p.waitForTimeout(1500);
  say(await p.locator('[data-testid=oj-view]').count() === 1, 'bấm đơn trong danh sách: hiện hành trình');

  // Hướng dẫn "?" của màn.
  await p.locator('button[title*="Hướng dẫn"], button[aria-label*="Hướng dẫn"]').first().click().catch(() => {}); await p.waitForTimeout(900);
  say(flat(await p.locator('body').innerText()).includes('Các bước của đơn'), 'hướng dẫn màn mở được');
  await p.keyboard.press('Escape');

  // Màn hẹp (điện thoại 400 px): không tràn ngang.
  await p.setViewportSize({ width: 400, height: 900 }); await p.waitForTimeout(800);
  const over = await p.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  say(over <= 1, `màn hẹp không tràn ngang (${over}px)`);
  await p.screenshot({ path: 'erp/erp-391-journey-narrow.png', fullPage: true });

  const real = errs.filter((e) => !e.includes('favicon'));
  say(real.length === 0, 'không lỗi trang / API: ' + real.join(' | '));
  await browser.close();
  process.exit(ok ? 0 : 1);
})();
