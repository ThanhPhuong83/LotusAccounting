// Kiểm tra màn Bán hàng hiện trường (310) và ứng dụng điện thoại /#/ban — sau `python tests/live/t381.py run`, trước clean. Tham số: <company_id>.
// Văn phòng: Thiết lập (tuỳ chọn, khu vực, tuyến), Điểm bán / đề xuất, Ghé thăm / tiền thu. Điện thoại (t381nv): hôm nay, vào điểm KH2 (vị trí giả lập), đặt hàng, ảnh, ra điểm, lịch sử.
const { chromium } = require('playwright');
const zlib = require('zlib');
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

  // ---------------- văn phòng
  const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  await login(p, 'admin', 'Admin@123');
  await p.goto(E + '/#/sales/dms-setup'); await p.waitForTimeout(1500);
  say((await p.locator('[data-testid=dms-radius]').inputValue()) === '200', 'thiết lập: khoảng cách 200 m');
  await p.screenshot({ path: 'erp/erp-dms-setup-opts.png' });
  await p.locator('[data-testid=dms-tab-areas]').click(); await p.waitForTimeout(1200);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Giám sát Miền Bắc'), 'khu vực: người phụ trách Miền Bắc');
  await p.screenshot({ path: 'erp/erp-dms-setup-areas.png' });
  await p.locator('[data-testid=dms-tab-routes]').click(); await p.waitForTimeout(1200);
  await p.locator('.dg-table').first().locator('text=T1').first().dblclick(); await p.waitForTimeout(1500);
  const lines = (await p.locator('[data-testid=dms-route-lines] input').evaluateAll((xs) => xs.map((x) => x.value))).join(' ') + ' ' + flat(await p.locator('[data-testid=dms-route-lines]').innerText());
  say(lines.includes('Tạp hoá Hồng') && lines.includes('Tạp hoá Mới'), 'tuyến T1: lịch ghé có KH1 và điểm mới đã duyệt');
  say(flat(await p.locator('.dlg').innerText()).includes('(bởi admin') || flat(await p.locator('.dlg').innerText()).includes('(bởi Quản'), 'lịch sử giao tuyến: người sửa là người thiết lập');
  await p.screenshot({ path: 'erp/erp-dms-route.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('[data-testid=dms-tab-types]').click(); await p.waitForTimeout(1200);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Tạp hoá'), 'loại điểm bán');
  await p.locator('[data-testid=dms-tab-par]').click(); await p.waitForTimeout(1200);
  await p.fill('[data-testid=dms-par-qty-B]', '10,5'); await p.locator('[data-testid=dms-par-save]').click(); await p.waitForTimeout(1200);
  say(await p.inputValue('[data-testid=dms-par-qty-A]') === '30' && await p.inputValue('[data-testid=dms-par-qty-B]') === '10,5', 'tồn chuẩn theo loại: A 30, sửa B 10,5 đã lưu');
  await p.screenshot({ path: 'erp/erp-dms-par.png' });

  await p.goto(E + '/#/sales/dms-outlets'); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('KH5'), 'điểm bán: KH5 (đã duyệt)');
  await p.screenshot({ path: 'erp/erp-dms-outlets.png' });
  await p.locator('.dg-table').first().locator('tr', { hasText: 'KH5' }).locator('.att-count').click(); await p.waitForTimeout(1200);
  say(await p.locator('.dlg .att-chip').count() === 2, 'ảnh mặt tiền KH5: 2 ảnh (một từ đề xuất, một gửi sau khi duyệt)');
  await p.screenshot({ path: 'erp/erp-dms-outlet-photos.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('.dg-table').first().locator('text=Tạp hoá Lan').first().click(); await p.waitForTimeout(300);
  await p.locator('[data-testid=dms-outlet-par]').click(); await p.waitForTimeout(1200);
  say(await p.inputValue('[data-testid=dms-par-qty-A]') === '15' && flat(await p.locator('[data-testid=dms-par-list]').innerText()).includes('30'), 'tồn chuẩn riêng Tạp hoá Lan: A 15 (theo loại 30)');
  await p.screenshot({ path: 'erp/erp-dms-outlet-par.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('.dg-table').first().locator('text=Tạp hoá Hồng').first().dblclick(); await p.waitForTimeout(1200);
  say((await p.locator('.dlg').innerText()).includes('Ảnh mặt tiền') && await p.locator('.dlg .att-chip').count() === 1, 'hộp Sửa điểm bán: ảnh mặt tiền');
  await p.screenshot({ path: 'erp/erp-dms-outlet-edit.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('[data-testid=dms-tab-requests]').click(); await p.waitForTimeout(1000);
  await p.selectOption('[data-testid=dms-req-status]', ''); await p.waitForTimeout(1200);
  const rq = flat(await p.locator('.dg-table').first().innerText());
  say(rq.includes('Đã duyệt') && rq.includes('Từ chối'), 'đề xuất: đã duyệt, từ chối');
  await p.locator('.dg-table').first().locator('text=Tạp hoá Mới').first().dblclick(); await p.waitForTimeout(1500);
  say((await p.locator('.dlg').innerText()).includes('Đã duyệt'), 'hộp đề xuất: kết quả duyệt');
  await p.screenshot({ path: 'erp/erp-dms-request.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  await p.goto(E + '/#/sales/dms-visits'); await p.waitForTimeout(1500);
  const sum = await p.locator('[data-testid=dms-visit-sum]').innerText();
  say(/\d+ lần ghé/.test(sum), 'ghé thăm hôm nay: ' + sum);
  await p.screenshot({ path: 'erp/erp-dms-visits.png' });
  await p.locator('.dg-table').first().locator('text=Tạp hoá Lan').first().dblclick(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/erp-dms-visit-detail.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('[data-testid=dms-tab-cash]').click(); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/erp-dms-cash.png' });

  // ---------------- điện thoại
  const ctx = await browser.newContext({ viewport: { width: 400, height: 840 }, geolocation: { latitude: 21.0301, longitude: 105.8505 }, permissions: ['geolocation'] });
  const m = await ctx.newPage();
  m.on('pageerror', (e) => errs.push('ban pageerror: ' + e.message));
  m.on('response', (r) => { if (r.status() >= 400) errs.push('ban ' + r.status() + ' ' + r.url()); });
  m.on('dialog', (d) => d.accept());
  await login(m, 't381nv', 'T381@pass1x');
  await m.waitForSelector('[data-testid=bn-today-stats]', { timeout: 8000 });
  say(flat(await m.locator('[data-testid=bn-today]').innerText()).includes('Tạp hoá Hồng'), 'điện thoại: hôm nay có Tạp hoá Hồng');
  await m.screenshot({ path: 'erp/erp-ban-today.png' });
  await m.locator('[data-testid=bn-nav-outlets]').click(); await m.waitForTimeout(1200);
  await m.locator('[data-testid=bn-outlet-KH2]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('[data-testid=bn-debt]').innerText()).includes('Công nợ'), 'chi tiết điểm bán: công nợ');
  await m.screenshot({ path: 'erp/erp-ban-outlet.png' });
  await m.locator('[data-testid=bn-checkin]').click(); await m.waitForTimeout(2500);
  say(await m.locator('[data-testid=bn-visit]').count() === 1, 'vào điểm KH2 (vị trí giả lập đúng điểm)');
  await m.locator('[data-testid=bn-p-stock]').click(); await m.waitForTimeout(400);
  say(await m.locator('[data-testid=bn-stock-line-A]').count() === 1 && await m.locator('[data-testid=bn-stock-line-B]').count() === 0, 'hàng trên kệ: liệt kê sẵn mặt hàng có tồn chuẩn (A), không có B (riêng điểm này = 0)');
  say(await m.locator('[data-testid=bn-stock-order]').count() === 0, 'chưa đếm: không gợi ý');
  await m.fill('[data-testid=bn-stock-qty-A]', '3'); await m.waitForTimeout(300);
  say(flat(await m.locator('[data-testid=bn-stock-line-A]').innerText()).includes('gợi ý đặt 12'), 'gợi ý = tồn chuẩn 15 − trên kệ 3 = 12');
  await m.screenshot({ path: 'erp/erp-ban-shelf.png', fullPage: true });
  await m.locator('[data-testid=bn-stock-order]').click(); await m.waitForTimeout(1500);
  say(await m.inputValue('[data-testid=bn-order-qty-A]') === '12', 'gợi ý đã vào đơn: A 12');
  await m.screenshot({ path: 'erp/erp-ban-pick.png', fullPage: true });
  await m.fill('[data-testid=bn-order-qty-A]', '12');
  await m.locator('[data-testid=bn-quote-btn]').click(); await m.waitForTimeout(1500);
  const q = flat(await m.locator('[data-testid=bn-quote]').innerText());
  say(q.includes('Quà tặng') && q.includes('Cộng'), 'tính đơn: có hàng tặng, tổng cộng — ' + (await m.locator('[data-testid=bn-quote-total]').innerText()));
  await m.screenshot({ path: 'erp/erp-ban-quote.png', fullPage: true });
  await m.locator('[data-testid=bn-order-send]').click(); await m.waitForTimeout(2000);
  const od = flat(await m.locator('[data-testid=bn-order-done]').innerText());
  say(/Đơn \S+/.test(od), 'đặt hàng: ' + od);
  const png = (() => {
    const chunk = (t, d) => { const len = Buffer.alloc(4); len.writeUInt32BE(d.length); const td = Buffer.concat([Buffer.from(t), d]); const crc = Buffer.alloc(4); crc.writeUInt32BE(zlib.crc32 ? zlib.crc32(td) >>> 0 : 0); return Buffer.concat([len, td, crc]); };
    const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(8, 0); ihdr.writeUInt32BE(8, 4); ihdr[8] = 8; ihdr[9] = 2;
    const raw = Buffer.alloc(8 * (1 + 8 * 3), 0x80); for (let y = 0; y < 8; y++) raw[y * 25] = 0;
    return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
  })();
  await m.setInputFiles('[data-testid=bn-photo-file]', { name: 'mat-tien.png', mimeType: 'image/png', buffer: png }); await m.waitForTimeout(2500);
  say((await m.locator('[data-testid=bn-photo]').innerText()).includes('(1)'), 'chụp ảnh: 1 ảnh đã gửi');
  await m.setInputFiles('[data-testid=bn-front-file]', { name: 'mat-tien.png', mimeType: 'image/png', buffer: png }); await m.waitForTimeout(2500);
  say((await m.locator('[data-testid=bn-front-btn]').innerText()).includes('Đã chụp'), 'chụp ảnh mặt tiền tại điểm');
  await m.screenshot({ path: 'erp/erp-ban-visit.png', fullPage: true });
  await m.locator('[data-testid=bn-checkout]').click(); await m.waitForTimeout(2000);
  say(await m.locator('[data-testid=bn-visit]').count() === 0, 'ra điểm');
  await m.locator('[data-testid=bn-nav-history]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('[data-testid=bn-history]').innerText()).includes('Tạp hoá Lan'), 'lịch sử: lần ghé Tạp hoá Lan');
  await m.screenshot({ path: 'erp/erp-ban-history.png', fullPage: true });
  await m.locator('[data-testid=bn-nav-outlets]').click(); await m.waitForTimeout(1200);
  await m.locator('[data-testid=bn-outlet-KH2]').click(); await m.waitForTimeout(2000);
  say(await m.locator('[data-testid=bn-front]').count() === 1, 'mở điểm bán: thấy ảnh mặt tiền');
  await m.screenshot({ path: 'erp/erp-ban-front.png' });
  await m.locator('[data-testid=bn-front]').click(); await m.waitForTimeout(500);
  await m.screenshot({ path: 'erp/erp-ban-front-big.png' });
  await m.locator('[data-testid=bn-front-big]').click(); await m.waitForTimeout(300);
  say(await m.locator('[data-testid=bn-front-big]').count() === 0, 'ảnh to: bấm để đóng');
  await m.locator('[data-testid=bn-nav-new]').click(); await m.waitForTimeout(800);
  await m.screenshot({ path: 'erp/erp-ban-new.png' });

  const real = errs.filter((e) => !e.includes('/auth/'));
  say(real.length === 0, 'không lỗi trang / API: ' + real.join(' | '));
  await browser.close();
  console.log(ok ? '\nKẾT QUẢ: 0 BAD' : '\nKẾT QUẢ: CÓ BAD');
})();
