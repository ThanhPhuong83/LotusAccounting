// Kiểm tra khai báo TSCĐ đầu kỳ + chuyển TSCĐ thuê tài chính thành sở hữu (sau `python tests/live/t171.py ui`, trước clean). Tham số: <company_id> [tiền tố].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-171';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  await p.goto(E + '/#/assets/opening'); await p.waitForTimeout(1800);
  const body = await p.locator('main, .content, body').first().innerText();
  say(/TSCĐ, CCDC đầu kỳ\s+Tài sản cố định, công cụ dụng cụ/.test(body) && body.includes('Tải tệp mẫu'), 'màn khai báo đầu kỳ chọn sẵn loại TSCĐ, CCDC đầu kỳ');
  say(/TSCĐ, CCDC ↔ số dư TK[\s\S]*2112[\s\S]*120\.000\.000[\s\S]*242/.test(body) && !body.includes('Chưa có tài sản đầu kỳ'), 'đối chiếu tài sản ↔ số dư hiện các TK');
  await p.screenshot({ path: `erp/${name}-opening.png` });

  await p.goto(E + '/#/assets/fixed'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: 'TS01' }).first().click();
  say((await p.locator('.toolbar button', { hasText: 'Chuyển sở hữu' }).count()) === 0, 'TS01 (2112) không có nút Chuyển sở hữu');
  await p.locator('.dg-table tbody tr', { hasText: 'TS02' }).first().click();
  await p.locator('.toolbar button', { hasText: 'Chuyển sở hữu' }).click(); await p.waitForTimeout(800);
  const dd = p.locator('.dlg label.fld', { hasText: 'Ngày chuyển' }).locator('input:not(.date-native)');
  await dd.click(); await dd.fill('10/03/2026'); await dd.press('Tab');
  const ex = p.locator('.dlg label.fld', { hasText: 'Giá mua lại (nếu có)' }).locator('input');
  await ex.click(); await ex.fill('10000000'); await ex.press('Tab'); await p.waitForTimeout(300);
  let d = await p.locator('.dlg').innerText();
  const accA = await p.locator('.dlg label.fld', { hasText: 'TK nguyên giá mới' }).locator('input').inputValue();
  const accD = await p.locator('.dlg label.fld', { hasText: 'TK hao mòn mới' }).locator('input').inputValue();
  say(accA === '2112' && accD === '2141' && d.includes('240.000.000'), `hộp chuyển sở hữu: TK mới mặc định ${accA} / ${accD}`);
  await p.screenshot({ path: `erp/${name}-lease.png` });
  const popup = ctx.waitForEvent('page', { timeout: 4000 }).catch(() => null);
  await p.locator('.dlg button', { hasText: 'Chuyển sở hữu' }).last().click(); await p.waitForTimeout(1800);
  const pg = await popup; if (pg) await pg.close();
  await p.locator('.dg-table tbody tr', { hasText: 'TS02' }).first().click();
  const g = await p.locator('.dg-table').first().innerText();
  say(/TS02[\s\S]*250\.000\.000/.test(g), 'TS02 nguyên giá 250tr sau chuyển');
  await p.locator('.toolbar button', { hasText: 'Đã chuyển sở hữu' }).click(); await p.waitForTimeout(600);
  d = await p.locator('.dlg').innerText();
  say(d.includes('Đã chuyển từ tháng 03/2026') && d.includes('TK 212 → 2112') && d.includes('Huỷ chuyển sở hữu'), `hộp đã chuyển (${d.replace(/\s+/g, ' ').slice(0, 220)})`);
  await p.screenshot({ path: `erp/${name}-converted.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
