// Vật tư khách giao vào bảng định mức thực tế nộp hải quan (không đổi CSDL): dòng "khách giao" tách khỏi cùng vật tư tự mua, sửa số dở dang của dòng khách giao,
// bảng theo mẫu hai dòng vải (nhập khẩu trống, mua trong nước X), dải nhắc lệnh gia công thiếu phiếu đưa vật tư.
// Chạy trong lúc `python tests/live/t344.py run ui` còn đợi Enter (đơn vị T344). Tham số: "<company_id>|<id bảng định mức>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2].split('|')[0]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/354-${n}.png`, fullPage: true });
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await p.goto(E + '/#/costing/customs-norms'); await p.reload(); await p.waitForTimeout(2500);
    say(/AO — Áo sơ mi/.test(flat(await id('cn-products').innerText())), 'áo có trong danh sách sản phẩm');
    await id('cn-products').locator('tr', { hasText: 'AO' }).click(); await p.waitForTimeout(500);
    const rows = id('cn-materials').locator('tbody tr', { hasText: 'VAI' });
    say(await rows.count() === 2 && await id('cn-supplied').count() === 1, 'hai dòng vải: một dòng khách giao, một dòng tự mua');
    const sup = id('cn-materials').locator('tbody tr', { has: id('cn-supplied') });
    say(/220/.test(flat(await sup.innerText())) && /210/.test(flat(await sup.innerText())), 'dòng khách giao: đưa vào 220, đã dùng 210');
    say(/chưa có phiếu đưa vật tư khách giao/.test(flat((await p.locator('.check-strip').allInnerTexts()).join(' '))), 'dải nhắc lệnh gia công thiếu phiếu đưa vật tư');
    await shot('vat-tu');
    await sup.locator('input').fill('15'); await p.keyboard.press('Tab'); await id('cn-wip-save').click(); await p.waitForTimeout(1500);
    say(/195/.test(flat(await id('cn-materials').locator('tbody tr', { has: id('cn-supplied') }).innerText())), 'dở dang 15 m của dòng khách giao: đã dùng 195');
    await shot('do-dang');
    await id('cn-tab-form').click(); await p.waitForTimeout(500);
    const f = flat(await id('cn-form').innerText());
    say((f.match(/NPL-V/g) || []).length === 2 && /NPL-V Vải cotton Yard [\d,]+ X/.test(f), 'bảng theo mẫu: hai dòng vải NPL-V, dòng mua trong nước ghi X');
    await shot('mau');
  } catch (e) { say(false, String(e).slice(0, 600)); }
  await browser.close();
  say(errs.length === 0, 'không lỗi trang: ' + errs.slice(0, 6).join(' | '));
  process.exit(ok ? 0 : 1);
})();
