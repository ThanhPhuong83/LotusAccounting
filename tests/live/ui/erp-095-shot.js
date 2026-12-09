// Ảnh khấu trừ thuế TTĐB nguyên liệu (ERP-GAPS A3): màn Thuế TTĐB tháng 03/2026 — tờ khai có cột Được khấu trừ / Phải nộp, bảng nguyên liệu,
// bút toán khấu trừ đã lập (lập lại / xoá); tháng 04/2026 chưa lập bút toán; hoá đơn mua trong nước có bảng TTĐB nguyên liệu; giao diện tối.
// Chạy t092.py run trước (đơn vị thử T092, để nguyên dữ liệu), xong chạy t092.py clean. Tham số: <tên ảnh> <id đơn vị> <id hoá đơn mua trong nước>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'excise-deduction';
  const cid = Number(process.argv[3]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const excise = async (from, to) => {
    await p.evaluate(([f, t]) => sessionStorage.setItem('erp.drill.tax/excise', JSON.stringify({ from: f, to: t })), [from, to]);
    await p.goto(E + '/#/'); await p.waitForTimeout(300);
    await p.goto(E + '/#/tax/excise'); await p.waitForTimeout(2000);
  };
  const info = async () => {
    const strip = await p.locator('.panel-title + .toolbar').first().innerText().catch(() => '');
    const kpi = await p.locator('.kpi').first().innerText().catch(() => '');
    console.log('kpi:', kpi.replace(/\s+/g, ' '), '| deduction:', strip.replace(/\s+/g, ' '));
  };

  await excise('2026-03-01', '2026-03-31');
  await p.screenshot({ path: `erp/${name}-1-march.png` }); await info();
  await excise('2026-04-01', '2026-04-30');
  await p.screenshot({ path: `erp/${name}-2-april.png` }); await info();

  // Hoá đơn mua trong nước có TTĐB nguyên liệu.
  const mh = Number(process.argv[4]);
  await p.evaluate((id) => sessionStorage.setItem('erp.drill.purchase/invoices', JSON.stringify({ select: id })), mh);
  await p.goto(E + '/#/'); await p.waitForTimeout(300);
  await p.goto(E + '/#/purchase/invoices'); await p.waitForTimeout(2500);
  await p.locator('.toolbar button', { hasText: 'Sửa' }).first().click(); await p.waitForTimeout(1500);
  const mt = p.locator('text=TTĐB nguyên liệu (được khấu trừ)').first();
  if (await mt.count()) await mt.scrollIntoViewIfNeeded();
  await p.screenshot({ path: `erp/${name}-3-purchase.png` });
  console.log('material table:', await p.locator('text=TTĐB nguyên liệu (được khấu trừ)').count());
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await excise('2026-03-01', '2026-03-31');
  await p.screenshot({ path: `erp/${name}-4-dark.png` });
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
