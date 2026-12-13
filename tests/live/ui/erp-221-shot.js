// Kiểm tra màn Hoá đơn › Phiếu xuất kho điện tử (sau `python tests/live/t221.py ui`, trước clean). Tham số: <company_id>.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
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

  await p.goto(E + '/#/invoice/stock-transfers'); await p.waitForTimeout(1500);
  const side = await p.locator('body').innerText();
  say(side.includes('Phiếu xuất kho điện tử'), 'menu Hoá đơn có Phiếu xuất kho điện tử');
  const g = await p.locator('.dg-table').first().innerText();
  say(g.includes('03/XKNB') && g.includes('04/HGĐL') && g.includes('6K26NAA') && g.includes('00000001') && g.includes('29C-123.45'),
    'danh sách: loại phiếu, ký hiệu / số, phương tiện');
  say(g.includes('Đã lập XML') && g.includes('Chưa lập'), 'danh sách: phiếu nháp và phiếu chưa lập');
  await p.screenshot({ path: 'erp/erp-221-list.png' });

  await p.locator('.dg-table tbody tr', { hasText: '04/HGĐL' }).first().click(); await p.waitForTimeout(300);
  await p.locator('[data-testid=pxk-edit]').click(); await p.waitForTimeout(900);
  const dl = await p.locator('.dlg').innerText();
  say((await p.locator('[data-testid=pxk-kind]').innerText()).includes('TK 157'), 'hộp lập: nhận ra kho hàng gửi bán đại lý');
  say(dl.includes('Hợp đồng kinh tế số') && dl.includes('Đại lý nhận hàng') && !dl.includes('Lệnh điều động'), 'hộp lập 04/HGĐL: trường theo mẫu');
  say(await p.locator('[data-testid=pxk-receiver_tax_code]').inputValue() === '0102223334', 'MST đại lý điền sẵn');
  await p.screenshot({ path: 'erp/erp-221-agency.png' });
  await p.locator('.dlg button', { hasText: 'Đóng' }).click(); await p.waitForTimeout(300);

  await p.locator('.dg-table tbody tr', { hasText: 'Chưa lập' }).first().click(); await p.waitForTimeout(300);
  say(await p.locator('[data-testid=pxk-edit]').isDisabled(), 'phiếu chuyển kho chưa ghi sổ → không lập phiếu');
  await p.locator('.dg-table tbody tr', { hasText: '00000001' }).first().click(); await p.waitForTimeout(300);
  say(await p.locator('[data-testid=pxk-issue]').isDisabled(), 'phiếu đã phát hành → không phát hành lại');
  await p.locator('.toolbar button', { hasText: 'Chi tiết' }).click(); await p.waitForTimeout(900);
  await p.screenshot({ path: 'erp/erp-221-detail.png' });

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
