// Kiểm tra màn trưng bày, khuyến mại theo kênh (312) — sau `python tests/live/t383.py run`, trước clean. Tham số: <company_id>.
// Điện thoại (t383nv): vào KH1, Trưng bày (chưa có ảnh → báo, chụp ảnh, mặt kệ, bỏ tích hàng thiếu) → văn phòng: Chương trình trưng bày (chương trình, mức,
// đăng ký, chấm đạt lần chụp hôm nay, thưởng tháng trước đã quyết toán trừ trên hoá đơn), danh mục khuyến mại (đối tượng, ngân sách còn, số thông báo),
// bảng giá bán theo kênh / khu vực, mặt hàng không được khuyến mại.
const { chromium } = require('playwright');
const fs = require('fs');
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
  const pngB64 = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==';
  fs.writeFileSync('erp/ke.png', Buffer.from(pngB64, 'base64'));

  // ---------------- điện thoại
  const ctx = await browser.newContext({ viewport: { width: 400, height: 840 }, geolocation: { latitude: 21.0285, longitude: 105.8542 }, permissions: ['geolocation'] });
  const m = await ctx.newPage();
  m.on('pageerror', (e) => errs.push('ban pageerror: ' + e.message));
  m.on('response', (r) => { if (r.status() >= 400) errs.push('ban ' + r.status() + ' ' + r.url()); });
  m.on('dialog', (d) => d.accept());
  await login(m, 't383nv', 'T383@pass1x');
  await m.waitForSelector('[data-testid=bn-today-stats]', { timeout: 8000 });
  await m.locator('[data-testid=bn-nav-outlets]').click(); await m.waitForTimeout(1200);
  await m.locator('[data-testid=bn-outlet-KH1]').click(); await m.waitForTimeout(1500);
  await m.locator('[data-testid=bn-checkin]').click(); await m.waitForTimeout(2500);
  say(await m.locator('[data-testid=bn-visit]').count() === 1, 'vào điểm KH1');
  say((await m.locator('[data-testid=bn-p-display]').innerText()).includes('(1)'), 'nút trưng bày: 1 chương trình chưa ghi');
  await m.locator('[data-testid=bn-p-display]').click(); await m.waitForTimeout(600);
  say(flat(await m.locator('[data-testid=bn-display]').innerText()).includes('3 mặt kệ'), 'bảng trưng bày: yêu cầu 3 mặt kệ');
  await m.fill('[data-testid=bn-display-facings]', '2');
  await m.locator('[data-testid=bn-display-send]').click(); await m.waitForTimeout(800);
  say(flat(await m.locator('body').innerText()).includes('Chụp ảnh trưng bày trước'), 'chưa chụp ảnh: không ghi');
  await m.setInputFiles('[data-testid=bn-photo-file]', 'erp/ke.png'); await m.waitForTimeout(2000);
  await m.locator('[data-testid=bn-display-item-A]').uncheck();
  await m.screenshot({ path: 'erp/erp-ban-display.png', fullPage: true });
  await m.locator('[data-testid=bn-display-send]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('body').innerText()).includes('Đã ghi trưng bày'), 'ghi trưng bày (thiếu hàng A)');
  await m.selectOption('[data-testid=bn-reason]', { label: 'Đóng cửa' });
  await m.locator('[data-testid=bn-checkout]').click(); await m.waitForTimeout(2000);
  say(await m.locator('[data-testid=bn-visit]').count() === 0, 'ra điểm');

  // ---------------- văn phòng
  const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  p.on('dialog', (d) => d.accept());
  await login(p, 'admin', 'Admin@123');
  await p.goto(E + '/#/sales/dms-display'); await p.waitForTimeout(1800);
  const pg = flat(await p.locator('.dg-table').first().innerText());
  say(pg.includes('D1') && pg.includes('D2'), 'chương trình trưng bày: D1, D2');
  await p.screenshot({ path: 'erp/erp-dms-display-programs.png' });
  await p.locator('.dg-table').first().locator('text=D1').first().dblclick(); await p.waitForTimeout(1500);
  say(await p.locator('[data-testid=dms-lv-name-1]').count() === 1, 'soạn chương trình D1: 2 mức');
  await p.screenshot({ path: 'erp/erp-dms-display-program.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('[data-testid=dms-tab-regs]').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Tạp hoá Hồng'), 'đăng ký: KH1');
  await p.screenshot({ path: 'erp/erp-dms-display-regs.png' });
  await p.locator('[data-testid=dms-tab-checks]').click(); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('2 / 3'), 'chấm trưng bày: lần chụp hôm nay 2 / 3 mặt kệ');
  await p.screenshot({ path: 'erp/erp-dms-display-checks.png' });
  await p.locator('.dg-table').first().locator('text=Tạp hoá Hồng').first().dblclick(); await p.waitForTimeout(1500);
  say(flat(await p.locator('[data-testid=dms-chk-info]').innerText()).includes('thiếu A'), 'hộp chấm: thiếu hàng A, có ảnh');
  await p.screenshot({ path: 'erp/erp-dms-display-check.png' });
  await p.locator('[data-testid=dms-chk-fail]').click(); await p.waitForTimeout(800);
  say(await p.locator('[data-testid=dms-chk-err]').count() === 1, 'không đạt chưa ghi nhận xét: báo');
  await p.fill('[data-testid=dms-chk-note]', 'Thiếu mặt kệ, thiếu sữa A');
  await p.locator('[data-testid=dms-chk-fail]').click(); await p.waitForTimeout(1200);
  say(await p.locator('[data-testid=dms-chk-info]').count() === 0, 'chấm không đạt');
  await p.locator('[data-testid=dms-tab-rewards]').click(); await p.waitForTimeout(1800);
  const rw = flat(await p.locator('[data-testid=dms-rw-KH1]').innerText());
  say(rw.includes('100.000') && rw.includes('trừ trên HD'), 'thưởng tháng trước: KH1 100.000 đã trừ trên hoá đơn');
  await p.screenshot({ path: 'erp/erp-dms-display-rewards.png' });

  await p.goto(E + '/#/sales/promotions'); await p.waitForTimeout(1800);
  const pr = flat(await p.locator('.dg-table').first().innerText());
  say(pr.includes('123/TB-SCT') && pr.includes('3.000'), 'danh mục khuyến mại: số thông báo, ngân sách còn 3.000');
  await p.screenshot({ path: 'erp/erp-promotions-target.png' });
  await p.locator('.dg-table').first().locator('text=P1').first().dblclick(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/erp-promotion-edit.png', fullPage: true });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/sales/price-lists'); await p.waitForTimeout(1800);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Khu vực Miền Bắc'), 'bảng giá bán: đối tượng kênh + khu vực');
  await p.locator('.dg-table').first().locator('text=BMB').first().dblclick(); await p.waitForTimeout(1500);
  say((await p.inputValue('#pl-area')).includes('Miền Bắc'), 'sửa bảng giá: ô khu vực Miền Bắc');
  await p.screenshot({ path: 'erp/erp-price-list-target.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/sales/items'); await p.waitForTimeout(1800);
  await p.locator('.dg-table').first().locator('text=Rượu vang C').first().dblclick(); await p.waitForTimeout(1500);
  say(flat(await p.locator('body').innerText()).includes('Không được khuyến mại'), 'mặt hàng: ô Không được khuyến mại');
  await p.screenshot({ path: 'erp/erp-item-nopromo.png', fullPage: true });

  const real = errs.filter((e) => !e.includes('/auth/') && !/^4\d\d .*\/review$/.test(e));
  say(real.length === 0, 'không lỗi trang / API: ' + real.join(' | '));
  await browser.close();
  console.log(ok ? '\nKẾT QUẢ: 0 BAD' : '\nKẾT QUẢ: CÓ BAD');
})();
