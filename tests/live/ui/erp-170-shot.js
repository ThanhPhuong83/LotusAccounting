// Kiểm tra lập hoá đơn gộp (sau `python tests/live/t170.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-170';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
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

  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(1500);
  await p.locator('.toolbar button', { hasText: 'Lập HĐ gộp' }).click(); await p.waitForTimeout(600);
  let d = await p.locator('.dlg').innerText();
  say(d.includes('Khach mot (2 chứng từ)') && !d.includes('Khach hai') && d.includes('2 chứng từ · tổng thanh toán 2.200.000'),
    `hộp gộp: KH01 2 chứng từ, 2,2tr (${d.replace(/\s+/g, ' ').slice(0, 260)})`);
  await p.screenshot({ path: `erp/${name}-combine.png` });
  await p.locator('.dlg tbody tr').nth(1).locator('input[type=checkbox]').click();
  say((await p.locator('.dlg button', { hasText: 'Lập XML gộp' }).isDisabled()), 'bỏ chọn còn 1 chứng từ: không lập được');
  await p.locator('.dlg tbody tr').nth(1).click();
  await p.locator('.dlg button', { hasText: 'Lập XML gộp' }).click(); await p.waitForTimeout(1200);
  d = await p.locator('.dlg').innerText();
  say(d.includes('Phát hành hoá đơn điện tử') && d.includes('Hoá đơn gộp các chứng từ HD26030001, HD26030002') && d.includes('2.200.000'),
    `hộp phát hành hoá đơn gộp (${d.replace(/\s+/g, ' ').slice(0, 220)})`);
  await p.screenshot({ path: `erp/${name}-issue.png` });
  await p.locator('.dlg button', { hasText: 'Phát hành' }).last().click(); await p.waitForTimeout(1800);
  const g = await p.locator('.dg-table').first().innerText();
  say((g.match(/HD26030001, HD26030002 · 2\.200\.000/g) || []).length === 2, `lưới: hai dòng cùng hoá đơn gộp (${g.replace(/\s+/g, ' ').slice(0, 400)})`);
  await p.screenshot({ path: `erp/${name}-list.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
