// Ảnh kết xuất bảng lớn: sổ chi tiết TK 1111 cả năm nhận JSON nén gzip; bấm Xuất Excel → thân gửi nén gzip, lưới hiện "Đang tạo tệp Excel…"
// và khoá nút trong lúc chờ (giữ yêu cầu 2,5 giây để kịp chụp), tải tệp về; sổ giả 11.000 dòng → bấm PDF báo ngay "PDF tối đa 10.000 dòng"
// không gửi đi; giao diện tối.
// Chạy t098.py run trước (đơn vị thử T098, để nguyên dữ liệu), xong chạy t098.py clean. Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'big-export';
  const cid = Number(process.argv[3]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 950 }, acceptDownloads: true });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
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
  const open = async () => {
    await p.goto(E + '/#/'); await p.waitForTimeout(300);
    await p.evaluate(() => sessionStorage.setItem('erp.drill.gl/account-ledger', JSON.stringify({ account: '1111', from: '2026-01-01', to: '2026-12-31' })));
    const resp = p.waitForResponse((r) => r.url().includes('/api/reports/account-ledger'));
    await p.goto(E + '/#/gl/account-ledger');
    const r = await resp;
    await p.waitForTimeout(1200);
    return r;
  };

  // 1) Sổ chi tiết nhận phản hồi nén.
  const r1 = await open();
  const enc = (await r1.allHeaders())['content-encoding'];
  console.log('account-ledger content-encoding:', enc, enc === 'gzip' ? 'OK' : 'BAD');
  await shot('1-ledger');

  // 2) Xuất Excel: thân nén gzip, lưới báo đang tạo tệp, nút khoá.
  let exportReq = null;
  await p.route('**/api/export/xlsx', async (route) => {
    const req = route.request();
    exportReq = { enc: (await req.allHeaders())['content-encoding'], bytes: (req.postDataBuffer() || Buffer.alloc(0)).length };
    await new Promise((res) => setTimeout(res, 2500));
    await route.continue();
  });
  const dl = p.waitForEvent('download');
  await p.click('.dg-pager button[title="Xuất Excel (.xlsx)"]');
  await p.waitForTimeout(800);
  const busy = await p.locator('.dg-exporting').count();
  const disabled = await p.locator('.dg-pager button[title="Xuất Excel (.xlsx)"]').isDisabled();
  console.log('busy indicator:', busy, 'button disabled:', disabled, busy && disabled ? 'OK' : 'BAD');
  await shot('2-exporting');
  const file = await dl;
  await file.saveAs(`erp/${name}.xlsx`);
  await p.waitForTimeout(500);
  console.log('export request:', JSON.stringify(exportReq), exportReq && exportReq.enc === 'gzip' ? 'OK' : 'BAD');
  console.log('download:', file.suggestedFilename(), 'busy after:', await p.locator('.dg-exporting').count());
  await p.unroute('**/api/export/xlsx');

  // 3) Sổ giả 11.000 dòng: PDF bị chặn ngay ở trình duyệt (không gửi yêu cầu).
  await p.route('**/api/reports/account-ledger*', async (route) => {
    const resp = await route.fetch();
    const j = await resp.json();
    j.rows = Array.from({ length: 11000 }, (_, i) => j.rows[i % j.rows.length]);
    await route.fulfill({ response: resp, json: j, headers: { 'content-type': 'application/json' } });
  });
  let pdfSent = 0;
  p.on('request', (r) => { if (r.url().includes('/api/export/pdf')) pdfSent++; });
  await open();
  await p.click('.dg-pager button[title="Xuất PDF"]');
  await p.waitForTimeout(600);
  const toastText = await p.locator('.toast').allInnerTexts();
  console.log('pdf toast:', JSON.stringify(toastText), 'requests sent:', pdfSent, pdfSent === 0 && toastText.join(' ').includes('10.000') ? 'OK' : 'BAD');
  await shot('3-pdf-limit');
  await p.unroute('**/api/reports/account-ledger*');

  // 4) Giao diện tối, đang xuất.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1500);
  await open();
  await p.route('**/api/export/xlsx', async (route) => { await new Promise((res) => setTimeout(res, 2000)); await route.continue(); });
  const dl2 = p.waitForEvent('download');
  await p.click('.dg-pager button[title="Xuất Excel (.xlsx)"]');
  await p.waitForTimeout(700);
  await shot('4-dark');
  await dl2;
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
