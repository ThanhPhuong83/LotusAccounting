// Kiểm tra bán trên xe (313) — sau `python tests/live/t384.py run`, trước clean. Tham số: <company_id>.
// Văn phòng: Xe bán hàng (xe X1), huỷ xác nhận quyết toán hôm nay → điện thoại (t384nv): vào KH2, Bán trên xe 2 B (hoá đơn + HĐĐT thử nghiệm), thu tiền điền sẵn,
// ra điểm, mục Xe: đếm, tiền mặt, nộp quyết toán → văn phòng: mở quyết toán, xác nhận; chứng từ / tồn trên xe; xuất lên xe.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const E = process.env.ERP_WEB ?? 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  const login = async (p, user, pass) => {
    await p.goto(E + (user === 'admin' ? '' : '/#/ban'));
    await p.waitForTimeout(800);
    if (await p.locator('input[autocomplete=username]').count()) {
      await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', pass); await p.keyboard.press('Enter');
      await p.waitForTimeout(1500);
    }
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.reload(); await p.waitForTimeout(1500);
  };

  // ---------------- văn phòng: xe, huỷ xác nhận quyết toán hôm nay
  const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  p.on('dialog', (d) => d.accept());
  await login(p, 'admin', 'Admin@123');
  await p.goto(E + '/#/sales/dms-vans'); await p.waitForTimeout(1800);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('X1'), 'thẻ Xe: X1');
  await p.screenshot({ path: 'erp/erp-dms-vans.png' });
  await p.locator('.dg-table').first().locator('text=X1').first().dblclick(); await p.waitForTimeout(1200);
  say(await p.inputValue('#van-series') !== '', 'hộp xe: có ký hiệu hoá đơn điện tử');
  await p.screenshot({ path: 'erp/erp-dms-van-edit.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('[data-testid=van-tab-settle]').click(); await p.waitForTimeout(1200);
  await p.selectOption('[data-testid=van-st-status]', ''); await p.waitForTimeout(1200);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Đã xác nhận'), 'quyết toán hôm nay: đã xác nhận');
  await p.locator('.dg-table').first().locator('text=Đã xác nhận').first().dblclick(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/erp-dms-van-settle-done.png' });
  await p.locator('[data-testid=van-st-undo]').click(); await p.waitForTimeout(400);
  await p.locator('button:has-text("Đồng ý")').last().click();
  await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Chờ xác nhận'), 'huỷ xác nhận: trở lại chờ xác nhận');

  // ---------------- điện thoại: bán trên xe, quyết toán
  const ctx = await browser.newContext({ viewport: { width: 400, height: 840 }, geolocation: { latitude: 21.0300, longitude: 105.8542 }, permissions: ['geolocation'] });
  const m = await ctx.newPage();
  m.on('pageerror', (e) => errs.push('ban pageerror: ' + e.message));
  m.on('response', (r) => { if (r.status() >= 400) errs.push('ban ' + r.status() + ' ' + r.url()); });
  m.on('dialog', (d) => d.accept());
  await login(m, 't384nv', 'T384@pass1x');
  await m.waitForSelector('[data-testid=bn-today-stats]', { timeout: 8000 });
  say(await m.locator('[data-testid=bn-nav-van]').count() === 1, 'điện thoại: có mục Xe');
  await m.locator('[data-testid=bn-nav-outlets]').click(); await m.waitForTimeout(1200);
  await m.locator('[data-testid=bn-outlet-KH2]').click(); await m.waitForTimeout(1500);
  await m.locator('[data-testid=bn-checkin]').click(); await m.waitForTimeout(2500);
  say(await m.locator('[data-testid=bn-sale]').count() === 1, 'vào KH2: mở sẵn Bán trên xe');
  await m.fill('[data-testid=bn-sale-pick]', 'B'); await m.waitForTimeout(400);
  await m.locator('[data-testid=bn-sale-pick-B]').click(); await m.waitForTimeout(300);
  await m.fill('[data-testid=bn-sale-qty-B]', '2');
  say(flat(await m.locator('[data-testid=bn-sale-stock]').innerText()).includes('B 30'), 'trên xe còn B 30');
  await m.locator('[data-testid=bn-sale-quote-btn]').click(); await m.waitForTimeout(1500);
  say(await m.locator('[data-testid=bn-sale-quote]').count() === 1, 'tính tiền theo khách');
  await m.screenshot({ path: 'erp/erp-ban-van-sale.png', fullPage: true });
  await m.locator('[data-testid=bn-sale-send]').click();
  await m.waitForSelector('[data-testid=bn-msg]', { timeout: 15000 });
  say(flat(await m.locator('[data-testid=bn-msg]').innerText()).includes('Đã bán, hoá đơn'), 'bán: báo số hoá đơn');
  say((await m.inputValue('[data-testid=bn-amount]')).length > 0, 'thu tiền: điền sẵn tổng hoá đơn');
  await m.locator('[data-testid=bn-collect]').click(); await m.waitForTimeout(1500);
  await m.locator('[data-testid=bn-p-sale]').click(); await m.waitForTimeout(400);
  say(await m.locator('[data-testid=bn-sale-einvoice]').count() === 1, 'đã phát hành hoá đơn điện tử');
  await m.screenshot({ path: 'erp/erp-ban-van-sold.png', fullPage: true });
  await m.locator('[data-testid=bn-checkout]').click(); await m.waitForTimeout(2000);
  say(await m.locator('[data-testid=bn-visit]').count() === 0, 'ra điểm (có đơn, không cần lý do)');
  await m.locator('[data-testid=bn-nav-van]').click(); await m.waitForTimeout(2000);
  say(flat(await m.locator('[data-testid=bn-van]').innerText()).includes('Chờ văn phòng xác nhận') || flat(await m.locator('[data-testid=bn-van]').innerText()).includes('Đã nộp quyết toán'), 'mục Xe: quyết toán đã nộp chờ xác nhận');
  await m.fill('[data-testid=bn-van-count-A]', '3');
  await m.fill('[data-testid=bn-van-count-B]', '28');
  await m.fill('[data-testid=bn-van-cash]', '150000');
  await m.screenshot({ path: 'erp/erp-ban-van-settle.png', fullPage: true });
  await m.locator('[data-testid=bn-van-settle]').click(); await m.waitForSelector('[data-testid=bn-msg]', { timeout: 8000 });
  say(flat(await m.locator('[data-testid=bn-msg]').innerText()).includes('số đếm khớp sổ'), 'nộp quyết toán: khớp sổ');

  // ---------------- văn phòng: xác nhận, chứng từ, xuất lên xe
  await p.locator('button:has(svg.lucide-refresh-cw)').first().click(); await p.waitForTimeout(1500);
  await p.locator('.dg-table').first().locator('text=Chờ xác nhận').first().dblclick(); await p.waitForTimeout(1500);
  const ret = await p.inputValue('[data-testid=van-st-ret-B]');
  say(ret === '28', `trả về kho mặc định bằng số đếm (B ${ret})`);
  await p.screenshot({ path: 'erp/erp-dms-van-settle.png' });
  await p.locator('[data-testid=van-st-confirm]').click(); await p.waitForTimeout(2000);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Đã xác nhận'), 'xác nhận quyết toán');
  await p.locator('[data-testid=van-tab-moves]').click(); await p.waitForTimeout(1800);
  const mv = flat(await p.locator('.dg-table').first().innerText());
  say(mv.includes('Bán trên xe') && mv.includes('Trả về kho') && mv.includes('Xuất lên xe'), 'chứng từ của xe: lên xe, bán, trả về');
  await p.screenshot({ path: 'erp/erp-dms-van-moves.png' });
  await p.locator('[data-testid=van-tab-load]').click(); await p.waitForTimeout(1500);
  await p.locator('#van-load-item-0').click(); await p.keyboard.type('B'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  await p.fill('[data-testid=van-load-qty-0]', '5');
  await p.locator('[data-testid=van-load-save]').click(); await p.waitForTimeout(2000);
  say(flat(await p.locator('[data-testid=van-load-stock]').innerText()).includes('B'), 'xuất lên xe B 5: tồn xe có B');
  await p.screenshot({ path: 'erp/erp-dms-van-load.png' });

  console.log(errs.length ? 'LỖI:\n' + errs.join('\n') : 'Không lỗi trang');
  console.log(ok && !errs.length ? '0 BAD' : 'CÓ BAD');
  await browser.close();
})();
