// Ảnh + kiểm tra phê duyệt đơn hàng / báo giá (sau `python tests/live/t141.py run`, trước clean): form báo giá có thanh phê duyệt (chờ cấp 1/1),
// Lập đơn đặt hàng từ báo giá chưa duyệt → báo lỗi, không mở form đơn; màn Phê duyệt chứng từ (Tất cả) có dòng Báo giá, Mở chứng từ → form báo giá;
// danh sách quy trình hiện "Đơn hàng, báo giá". Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-141';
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

  await p.goto(E + '/#/sales/quotes'); await p.waitForTimeout(2000);
  const row = p.locator('.dg-table tbody tr', { hasText: 'Bao gia cho UI 141' }).first();
  await row.dblclick(); await p.waitForTimeout(1800);
  const apv = (await p.locator('.dlg .apv').innerText().catch(() => '')).replace(/\s+/g, ' ');
  say(apv.includes('Đang chờ duyệt cấp 1/1') && apv.includes('Duyet don ban'), `form báo giá có thanh phê duyệt (${apv.slice(0, 120)})`);
  await p.screenshot({ path: `erp/${name}-quote.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(500);

  await row.click(); await p.waitForTimeout(300);
  await p.getByRole('button', { name: /Lập đơn đặt hàng/ }).click(); await p.waitForTimeout(1500);
  const toastTxt = (await p.locator('.toast').allInnerTexts()).join(' | ');
  say(toastTxt.includes('cần được duyệt') && (await p.locator('.dlg').count()) === 0, `báo giá chưa duyệt: báo lỗi, không mở form đơn (${toastTxt.slice(0, 120)})`);

  await p.goto(E + '/#/overview/approvals'); await p.waitForTimeout(1500);
  await p.locator('button', { hasText: 'Tất cả' }).first().click(); await p.waitForTimeout(1500);
  const arow = p.locator('.dg-table tbody tr', { hasText: 'Bao gia cho UI 141' }).first();
  const atext = (await arow.innerText()).replace(/\s+/g, ' ');
  say(atext.includes('Báo giá') && atext.includes('Khach hang 01') && atext.includes('7.700.000'), `màn Phê duyệt có dòng báo giá (${atext.slice(0, 140)})`);
  await p.screenshot({ path: `erp/${name}-list.png` });
  await arow.click(); await p.waitForTimeout(300);
  await p.locator('button', { hasText: 'Mở chứng từ' }).click(); await p.waitForTimeout(2500);
  const title = await p.locator('.dlg .dlg-title, .dlg h2, .dlg header').first().innerText().catch(() => '');
  say(/báo giá/i.test(title) && (await p.locator('.dlg .apv').count()) === 1, `Mở chứng từ → form báo giá (${title.slice(0, 60)})`);
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  await p.goto(E + '/#/sys/approval-rules'); await p.waitForTimeout(1500);
  const rules = (await p.locator('.dg-table tbody').innerText()).replace(/\s+/g, ' ');
  say(rules.includes('Đơn hàng, báo giá') && rules.includes('Đơn đặt hàng, Báo giá'), `danh sách quy trình (${rules.slice(0, 120)})`);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
