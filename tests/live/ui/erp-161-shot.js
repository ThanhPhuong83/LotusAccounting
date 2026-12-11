// Ảnh + kiểm tra Hộp hoá đơn đầu vào (sau `python tests/live/t161.py run` rồi `t161.py ui`, trước clean): bộ lọc đối chiếu, Nhận hoá đơn từ hộp (điền sẵn,
// chọn sẵn hoá đơn mua khớp tiền) → đã hạch toán; Lập hoá đơn mua → màn nhập XML đọc sẵn tệp. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-161';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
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

  await p.goto(E + '/#/purchase/input-invoices'); await p.waitForTimeout(2000);
  const seg = await p.locator('.toolbar').nth(1).innerText();
  say(seg.includes('Chưa hạch toán (1)') && seg.includes('Có hàng chờ hoá đơn (1)') && seg.includes('Lệch tiền / thuế (1)') && seg.includes('Hạch toán trùng (1)') && seg.includes('Đã hạch toán (3)'),
    `bộ lọc đối chiếu: ${seg.replace(/\s+/g, ' ').slice(0, 200)}`);
  await p.screenshot({ path: `erp/${name}-inbox.png` });
  // Nhận hoá đơn từ hộp → màn Nhận hoá đơn mở sẵn hộp thoại, chọn sẵn hoá đơn mua khớp tiền.
  await p.locator('.dg-table tbody tr', { hasText: '0000203' }).first().click();
  await p.locator('.toolbar button', { hasText: 'Nhận hoá đơn' }).click(); await p.waitForTimeout(2500);
  const dlg = p.locator('.dlg');
  const no = await dlg.locator('label', { hasText: 'Số hoá đơn' }).locator('input').inputValue();
  const checked = await dlg.locator('.plain-table tbody input[type=checkbox]:checked').count();
  const foot = await dlg.locator('.plain-table tfoot').innerText().catch(() => '');
  say(no === '0000203' && checked === 1 && foot.includes('200.000') && foot.includes('20.000'), `hộp nhận hoá đơn điền sẵn số 0000203, chọn sẵn 1 hoá đơn mua 200.000 / 20.000 (${no}, ${checked}, ${foot.replace(/\s+/g, ' ')})`);
  await p.screenshot({ path: `erp/${name}-receipt.png` });
  await dlg.locator('button', { hasText: 'Nhận hoá đơn' }).last().click(); await p.waitForTimeout(2000);
  await p.goto(E + '/#/purchase/input-invoices'); await p.waitForTimeout(1800);
  say((await p.locator('.dg-table tbody tr', { hasText: '0000203' }).first().innerText()).includes('Đã hạch toán'), 'sau khi nhận: 0000203 đã hạch toán');
  // Lập hoá đơn mua từ hộp → màn nhập XML đọc sẵn tệp.
  await p.locator('.dg-table tbody tr', { hasText: '0000103' }).first().click();
  await p.locator('.toolbar button', { hasText: 'Lập hoá đơn mua' }).click(); await p.waitForTimeout(3000);
  const xmlScreen = await p.locator('.split, .page-pad').first().innerText();
  say(xmlScreen.includes('0000103') && xmlScreen.includes('Cong ty cung cap A'), 'màn nhập hoá đơn từ XML đọc sẵn hoá đơn 0000103');
  await p.screenshot({ path: `erp/${name}-xml.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
