// Kiểm tra giao diện đề nghị giá tại điểm bán (317): tuỳ chọn ngưỡng, thẻ Giá đề nghị (duyệt), điện thoại (nhập giá + lý do, báo chờ duyệt, tin đã duyệt, lịch sử)
// — sau `python tests/live/t386.py run`, trước clean. Tham số: <company_id>.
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

  const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  await login(p, 'admin', 'Admin@123');
  await p.goto(E + '/#/sales/dms-setup'); await p.waitForTimeout(1500);
  say(await p.locator('[data-testid=dms-price-request]').isChecked() && await p.inputValue('[data-testid=dms-tolerance]') === '0', 'tuỳ chọn: cho đề nghị giá, ngưỡng 0%');
  await p.fill('[data-testid=dms-tolerance]', '2,5'); await p.locator('[data-testid=dms-opts-save]').click(); await p.waitForTimeout(1200);
  await p.reload(); await p.waitForTimeout(1500);
  say(await p.inputValue('[data-testid=dms-tolerance]') === '2,5', 'lưu ngưỡng 2,5%');
  await p.screenshot({ path: 'erp/erp-dms-price-opts.png' });

  const ctx = await browser.newContext({ viewport: { width: 400, height: 840 }, geolocation: { latitude: 21.0285, longitude: 105.8542 }, permissions: ['geolocation'] });
  const m = await ctx.newPage();
  m.on('pageerror', (e) => errs.push('ban pageerror: ' + e.message));
  m.on('response', (r) => { if (r.status() >= 400) errs.push('ban ' + r.status() + ' ' + r.url()); });
  m.on('dialog', (d) => d.accept());
  await login(m, 't386nv', 'T386@pass1x');
  say(await m.locator('[data-testid=bn-price-news]').count() === 1, 'điện thoại: báo giá đã duyệt / bị từ chối');
  await m.screenshot({ path: 'erp/erp-ban-price-news.png' });
  await m.locator('[data-testid=bn-price-seen]').click(); await m.waitForTimeout(400);
  say(await m.locator('[data-testid=bn-price-news]').count() === 0, 'bấm Đã xem: hết báo');
  await m.locator('[data-testid=bn-nav-outlets]').click(); await m.waitForTimeout(1200);
  await m.locator('[data-testid=bn-outlet-KH2]').click(); await m.waitForTimeout(1500);
  await m.locator('[data-testid=bn-checkin]').click(); await m.waitForTimeout(2500);
  await m.locator('[data-testid=bn-p-order]').click(); await m.waitForTimeout(500);
  await m.locator('[data-testid=bn-order-pick]').fill('Sữa'); await m.waitForTimeout(600);
  await m.screenshot({ path: 'erp/erp-ban-price-pick.png' });
  await m.locator('[data-testid=bn-order-pick-A]').click(); await m.waitForTimeout(400);
  // Gõ từng phím: dấu phẩy thập phân không bị mất (1,5 không thành 15).
  await m.fill('[data-testid=bn-order-qty-A]', ''); await m.locator('[data-testid=bn-order-qty-A]').pressSequentially('1,5');
  say(await m.inputValue('[data-testid=bn-order-qty-A]') === '1,5', 'gõ số lẻ 1,5 giữ nguyên');
  await m.locator('[data-testid=bn-order-qty-A]').blur(); await m.waitForTimeout(200);
  say(await m.inputValue('[data-testid=bn-order-qty-A]') === '1,5', 'rời ô: vẫn 1,5');
  await m.fill('[data-testid=bn-order-qty-A]', '12');
  await m.locator('[data-testid=bn-order-ask-A]').click(); await m.waitForTimeout(300);
  await m.fill('[data-testid=bn-order-price-A]', '9.500');
  await m.locator('[data-testid=bn-quote-btn]').click(); await m.waitForTimeout(800);
  say(await m.locator('[data-testid=bn-quote]').count() === 0, 'thiếu lý do: không tính đơn');
  await m.fill('[data-testid=bn-order-reason-A]', 'Đối thủ bán 9.500');
  await m.locator('[data-testid=bn-quote-btn]').click(); await m.waitForTimeout(1500);
  const q = flat(await m.locator('[data-testid=bn-quote]').innerText());
  say(q.includes('đề nghị 9.500, giá quy định 10.000') && q.includes('chờ duyệt giá'), 'tính đơn: giá đề nghị so giá quy định, sẽ chờ duyệt');
  await m.screenshot({ path: 'erp/erp-ban-price-quote.png', fullPage: true });
  await m.locator('[data-testid=bn-order-send]').click(); await m.waitForTimeout(2000);
  say(flat(await m.locator('[data-testid=bn-order-done]').innerText()).includes('chờ duyệt'), 'đặt hàng: đơn chờ duyệt giá');
  await m.screenshot({ path: 'erp/erp-ban-price-done.png', fullPage: true });
  await m.locator('[data-testid=bn-checkout]').click(); await m.waitForTimeout(2000);
  await m.locator('[data-testid=bn-nav-history]').click(); await m.waitForTimeout(1500);
  say(flat(await m.locator('[data-testid=bn-history]').innerText()).includes('Giá đề nghị'), 'lịch sử: giá đề nghị');
  await m.screenshot({ path: 'erp/erp-ban-price-history.png', fullPage: true });

  await p.goto(E + '/#/sales/dms-visits'); await p.waitForTimeout(1200);
  await p.locator('[data-testid=dms-tab-prices]').click(); await p.waitForTimeout(1200);
  const g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('Tạp hoá Lan') && g.includes('-5%') && g.includes('-10%'), 'thẻ Giá đề nghị: 2 đơn chờ duyệt, lệch -5%, -10%');
  await p.screenshot({ path: 'erp/erp-dms-prices.png' });
  await p.locator('.dg-table').first().locator('text=Tạp hoá Lan').first().dblclick(); await p.waitForTimeout(1200);
  say((await p.locator('[data-testid=dms-price-lines]').innerText()).includes('Đối thủ bán 9.500'), 'hộp duyệt: lý do, giá quy định, giá đề nghị');
  await p.screenshot({ path: 'erp/erp-dms-price-dlg.png' });
  await p.locator('[data-testid=dms-price-reject]').click(); await p.waitForTimeout(500);
  say((await p.locator('[data-testid=dms-price-err]').innerText()).includes('lý do'), 'từ chối thiếu lý do: báo');
  await p.locator('[data-testid=dms-price-approve]').click(); await p.waitForTimeout(1500);
  say(await p.locator('.dlg').count() === 0 && !flat(await p.locator('.dg-table').first().innerText()).includes('Tạp hoá Lan'), 'duyệt: hết khỏi danh sách chờ');

  const real = errs.filter((e) => !e.includes('/auth/'));
  say(real.length === 0, 'không lỗi trang / API: ' + real.join(' | '));
  await browser.close();
  console.log(ok ? '\nKẾT QUẢ: 0 BAD' : '\nKẾT QUẢ: CÓ BAD');
})();
