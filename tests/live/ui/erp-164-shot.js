// Ảnh + kiểm tra Nhập hoá đơn bán từ XML (sau `python tests/live/t164.py run`, trước clean; tệp C:/temp/uicheck/hd54.xml do kịch bản dựng): đọc tệp, ghép sẵn, lập
// hoá đơn bán; màn hoá đơn điện tử hiện "Xuất ngoài phần mềm". Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-164';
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

  await p.goto(E + '/#/sales/xml-import'); await p.waitForTimeout(1500);
  await p.locator('input[type=file]').setInputFiles('C:/temp/uicheck/hd54.xml'); await p.waitForTimeout(2000);
  const card = await p.locator('.card').first().innerText();
  say(card.includes('1C26TXX-0000054') && card.includes('Khách hàng có sẵn: KH01') && card.includes('ghép theo'), `thẻ hoá đơn: số, khách có sẵn, dòng ghép theo mã (${card.replace(/\s+/g, ' ').slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-xml.png` });
  await p.locator('.card button', { hasText: 'Lập hoá đơn bán' }).click(); await p.waitForTimeout(2000);
  say((await p.locator('.card').first().innerText()).includes('HD26'), 'đã lập: nút mở chứng từ HD…');
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(1500);
  const di = p.locator('.toolbar input:not(.date-native)');
  if (await di.count() >= 2) { await di.nth(0).fill('01/01/2026'); await di.nth(0).press('Tab'); await p.waitForTimeout(1500); }
  const t = await p.locator('.dg-table').first().innerText();
  say(t.includes('Xuất ngoài phần mềm'), 'màn hoá đơn điện tử: trạng thái Xuất ngoài phần mềm');
  await p.screenshot({ path: `erp/${name}-einv.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
