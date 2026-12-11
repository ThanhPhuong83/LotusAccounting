// Ảnh + kiểm tra bảng kê mua vào không có hoá đơn 01/TNDN (sau `python tests/live/t143.py run`, trước clean): quý 1/2026 có 4 dòng, tổng 3.450.000,
// dòng chưa có CCCD báo đỏ; In bảng kê tải PDF (truyền nơi thu mua / người phụ trách); form nhà cung cấp có ô Số CCCD / CMND. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-143';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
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

  await p.goto(E + '/#/tax/no-invoice'); await p.waitForTimeout(1200);
  await p.fill('.report-params input:not(.date-native) >> nth=0', '01/01/2026'); await p.keyboard.press('Tab');
  await p.fill('.report-params input:not(.date-native) >> nth=1', '31/03/2026'); await p.keyboard.press('Tab');
  await p.fill('.report-params input:not(.date-native) >> nth=2', 'Cho Dau Moi');
  await p.fill('.report-params input:not(.date-native) >> nth=3', 'Nguyen Van Mua');
  await p.click('button:has-text("Xem")'); await p.waitForTimeout(1500);
  const txt = (await p.locator('.dg-table tbody').innerText()).replace(/\s+/g, ' ');
  say((await p.locator('.dg-table tbody tr').count()) >= 4 && txt.includes('001190000099') && txt.includes('Ca tuoi'), 'bảng kê có 4 dòng, CCCD, mặt hàng theo diễn giải dòng');
  say((await p.locator('.report-head').innerText()).includes('Tổng giá trị hàng hoá mua vào: 3.450.000'), 'tổng 3.450.000');
  say(await p.locator('.report-head .text-err').count() === 1, 'báo dòng người bán chưa có CCCD');
  await p.screenshot({ path: `erp/${name}-list.png` });
  const [res] = await Promise.all([
    p.waitForResponse((r) => r.url().includes('/no-invoice-purchases/pdf'), { timeout: 15000 }),
    p.getByRole('button', { name: /In bảng kê/ }).click(),
  ]);
  const ct = (await res.allHeaders())['content-type'] ?? '';
  say(res.status() === 200 && ct.includes('pdf') && res.url().includes('buyer=Nguyen'), `In bảng kê tải PDF (${res.status()}, ${ct})`);
  await p.waitForTimeout(500);

  await p.goto(E + '/#/purchase/suppliers'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr', { hasText: 'Ba Nguyen Thi A' }).first().dblclick(); await p.waitForTimeout(1200);
  const card = await p.locator('.dlg input').evaluateAll((xs) => xs.map((x) => x.value));
  say(card.includes('001190000099') && (await p.locator('.dlg', { hasText: 'Số CCCD / CMND' }).count()) > 0, 'form nhà cung cấp có ô Số CCCD / CMND');
  await p.screenshot({ path: `erp/${name}-partner.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
