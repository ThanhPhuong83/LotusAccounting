// Kiểm tra giao diện giao hàng điểm bán (318): phân người giao, điện thoại của người giao (xác nhận thiếu, mất mạng), nhập lại kho, đề nghị trả hàng, tuỳ chọn, lý do
// — sau `python tests/live/t387.py run`, trước clean. Tham số: <company_id>.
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
  p.setDefaultTimeout(8000);
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  await login(p, 'admin', 'Admin@123');
  await p.goto(E + '/#/sales/dms-setup'); await p.waitForTimeout(1200);
  await p.locator('[data-testid=dms-delivery-photo]').scrollIntoViewIfNeeded();
  await p.locator('[data-testid=dms-tab-reasons]').click(); await p.waitForTimeout(900);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Giao thiếu, khách không nhận'), 'thẻ Lý do: cột Dùng cho');
  await p.screenshot({ path: 'erp/erp-dlv-reasons.png' });

  await p.goto(E + '/#/sales/dms-deliveries'); await p.waitForTimeout(1500);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Tạp hoá Lan'), 'thẻ Chờ phân người giao');
  await p.locator('[data-testid=dlv-all]').click(); await p.locator('[data-testid=dlv-assign]').click(); await p.waitForTimeout(600);
  await p.locator('[data-testid=dlv-assign-save]').click(); await p.waitForTimeout(400);
  say((await p.locator('[data-testid=dlv-assign-err]').innerText()).includes('người giao'), 'chưa chọn người giao: báo');
  await p.locator('#dlv-user').click(); await p.waitForTimeout(400); await p.keyboard.type('t387tx'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  await p.screenshot({ path: 'erp/erp-dlv-assign.png' });
  await p.locator('[data-testid=dlv-assign-save]').click(); await p.waitForTimeout(1500);
  await p.locator('[data-testid=dlv-tab-assigned]').click(); await p.waitForTimeout(1200);
  say((flat(await p.locator('.dg-table').first().innerText()).match(/Người giao hàng/g) ?? []).length === 2, 'thẻ Đang giao: 2 phiếu của người giao');
  await p.screenshot({ path: 'erp/erp-dlv-assigned.png' });

  const ctx = await browser.newContext({ viewport: { width: 400, height: 840 } });
  const m = await ctx.newPage();
  m.setDefaultTimeout(8000);
  m.on('pageerror', (e) => errs.push('ban pageerror: ' + e.message));
  m.on('response', (r) => { if (r.status() >= 400) errs.push('ban ' + r.status() + ' ' + r.url()); });
  await login(m, 't387tx', 'T387@pass1x');
  say(await m.locator('[data-testid=bn-dlv-list] button').count() === 2 && await m.locator('.bn-nav').count() === 0, 'người giao: chỉ phần giao hàng, 2 điểm phải giao');
  await m.screenshot({ path: 'erp/erp-ban-dlv-list.png', fullPage: true });
  await m.locator('[data-testid=bn-dlv-list] button', { hasText: 'Tạp hoá Hồng' }).click(); await m.waitForTimeout(600);
  say(await m.inputValue('[data-testid=bn-dlv-qty-A]') === '1' && flat(await m.locator('[data-testid=bn-dlv-line-B]').innerText()).includes('lô L1'), 'mở điểm: số nhận điền sẵn, số lô');
  await m.fill('[data-testid=bn-dlv-qty-A]', '0,5'); await m.waitForTimeout(300);
  await m.locator('[data-testid=bn-dlv-save]').click(); await m.waitForTimeout(400);
  say((await m.locator('[data-testid=bn-msg]').innerText()).includes('chọn lý do'), 'thiếu mà chưa chọn lý do: báo');
  await m.selectOption('[data-testid=bn-dlv-reason-A]', { label: 'Hàng hỏng, vỡ' });
  await m.locator('[data-testid=bn-dlv-save]').click(); await m.waitForTimeout(400);
  say((await m.locator('[data-testid=bn-msg]').innerText()).includes('người nhận'), 'chưa nhập người nhận: báo');
  await m.fill('[data-testid=bn-dlv-receiver]', 'Chị Hồng');
  const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64');
  await m.setInputFiles('[data-testid=bn-dlv-file]', { name: 'a.png', mimeType: 'image/png', buffer: png }); await m.waitForTimeout(1500);
  say((await m.locator('[data-testid=bn-dlv-photo]').innerText()).includes('(1)'), 'chụp ảnh: đã gửi 1 ảnh');
  await m.screenshot({ path: 'erp/erp-ban-dlv-confirm.png', fullPage: true });
  await ctx.setOffline(true);
  await m.locator('[data-testid=bn-dlv-save]').click(); await m.waitForTimeout(1200);
  const off = flat(await m.locator('.bn').innerText());
  say(off.includes('chờ gửi 1') && off.includes('đã xác nhận, chờ gửi'), 'mất mạng: giữ xác nhận trong hàng đợi');
  await m.screenshot({ path: 'erp/erp-ban-dlv-offline.png', fullPage: true });
  await ctx.setOffline(false); await m.reload(); await m.waitForTimeout(2500);
  say(await m.locator('[data-testid=bn-dlv-list] button').count() === 1 && flat(await m.locator('.bn').innerText()).includes('Chị Hồng · giao thiếu'), 'có mạng: gửi xong, vào mục Đã giao');

  await p.locator('[data-testid=dlv-tab-diff]').click(); await p.waitForTimeout(1200);
  const d = flat(await p.locator('.dg-table').first().innerText());
  say(d.includes('A: 12/24 Hộp (Hàng hỏng, vỡ)') && d.includes('S: 1/2 Hộp'), 'thẻ Giao thiếu: 2 phiếu, số nhận / giao, lý do');
  await p.screenshot({ path: 'erp/erp-dlv-diff.png' });
  await p.locator('.dg-table').first().locator('text=Tạp hoá Lan').first().dblclick(); await p.waitForTimeout(1200);
  await p.locator('[data-testid=dlv-return]').click(); await p.waitForTimeout(800);
  say((await p.locator('[data-testid=dlv-err]').innerText()).includes('serial'), 'chưa chọn serial mang về: báo');
  await p.locator('[data-testid=dlv-serials-S] label', { hasText: 'S2' }).click(); await p.waitForTimeout(300);
  await p.screenshot({ path: 'erp/erp-dlv-detail.png' });
  await p.locator('[data-testid=dlv-return]').click(); await p.waitForTimeout(2000);
  say(await p.locator('.dlg').count() === 0 && !flat(await p.locator('.dg-table').first().innerText()).includes('Tạp hoá Lan'), 'nhập lại kho: hết khỏi Giao thiếu');
  await p.locator('[data-testid=dlv-tab-confirmed]').click(); await p.waitForTimeout(1200);
  say(/Đã nhập lại NK/.test(flat(await p.locator('.dg-table').first().innerText())), 'thẻ Đã xác nhận: số phiếu nhập lại');
  await p.screenshot({ path: 'erp/erp-dlv-confirmed.png' });

  await p.goto(E + '/#/sales/dms-visits'); await p.waitForTimeout(1000);
  await p.locator('[data-testid=dms-tab-returns]').click(); await p.waitForTimeout(500); await p.selectOption('[data-testid=dms-ret-status]', 'done'); await p.waitForTimeout(1000);
  say(flat(await p.locator('.dg-table').first().innerText()).includes('Giao thiếu HĐ'), 'đề nghị trả hàng: nguồn giao thiếu hoá đơn');
  await p.screenshot({ path: 'erp/erp-dlv-returns.png' });

  const real = errs.filter((e) => !e.includes('/auth/') && !/400 .*\/return$/.test(e));
  say(real.length === 0, 'không lỗi trang / API: ' + real.join(' | '));
  await browser.close();
  console.log(ok ? '\nKẾT QUẢ: 0 BAD' : '\nKẾT QUẢ: CÓ BAD');
})();
