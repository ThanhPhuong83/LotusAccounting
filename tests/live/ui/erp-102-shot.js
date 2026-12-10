// Ảnh nhập chi phí mua hàng từ Excel: màn Mua hàng → Nhập chi phí mua hàng từ Excel — tải tệp mẫu, Kiểm tra tệp đúng (2 chứng từ, cột số dòng nhập,
// diễn giải nêu chứng từ nhập + cách phân bổ), Kiểm tra tệp lỗi (danh sách lỗi theo dòng Excel), giao diện tối.
// Chạy t100.py run trước (đơn vị thử T100, ghi tệp C:/temp/uicheck/erp/t100-good.xlsx + t100-bad.xlsx), xong chạy t100.py clean.
// Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'cost-import';
  const cid = Number(process.argv[3]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 950 }, acceptDownloads: true });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('console', (m) => { if (m.type() === 'error') errs.push('console: ' + m.text()); });
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const shot = async (n) => p.screenshot({ path: `erp/${name}-${n}.png` });
  const go = async () => { await p.goto(E + '/#/'); await p.waitForTimeout(200); await p.goto(E + '/#/purchase/cost-import'); await p.waitForTimeout(1200); };
  const check = async (file) => {
    await p.setInputFiles('.toolbar input[type=file]', file);
    await p.waitForTimeout(300);
    const resp = p.waitForResponse((r) => r.url().includes('/api/cost-import?'));
    await p.click('.toolbar .btn:has-text("Kiểm tra")');
    await resp; await p.waitForTimeout(800);
  };

  await go();
  await shot('1-intro');
  const dl = p.waitForEvent('download');
  await p.click('.toolbar .btn:has-text("Tải tệp mẫu")');
  const f = await dl;
  console.log('template:', f.suggestedFilename(), f.suggestedFilename() === 'Mau_nhap_chi_phi_mua_hang.xlsx' ? 'OK' : 'BAD');

  await check('erp/t100-good.xlsx');
  const strip = await p.locator('.check-strip').innerText();
  console.log('good file:', strip, strip.includes('2 chứng từ hợp lệ') ? 'OK' : 'BAD');
  console.log('import enabled:', await p.locator('.toolbar .btn-primary').isEnabled() ? 'OK' : 'BAD');
  await shot('2-good');

  await go();
  await check('erp/t100-bad.xlsx');
  const notes = await p.locator('.card .text-err').count();
  console.log('bad file errors listed:', notes, notes === 12 ? 'OK' : 'BAD', 'import disabled:', await p.locator('.toolbar .btn-primary').isDisabled() ? 'OK' : 'BAD');
  await shot('3-bad');

  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await go();
  await check('erp/t100-good.xlsx');
  await shot('4-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log('errors:', JSON.stringify(errs));
  await browser.close();
})();
