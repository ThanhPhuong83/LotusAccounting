// Vật tư thay thế, hao cố định: khai trên định mức, so sánh khi lưu, hộp xuất vật tư khi thiếu tồn, phiếu xuất điền sẵn, hoạch định ghi chú vật tư thay.
// Chạy trong lúc `python tests/live/t322.py run ui` còn đợi Enter (đơn vị T322). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/332-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // Định mức
    await p.goto(E + '/#/costing/boms'); await p.reload(); await p.waitForTimeout(2500);
    await p.locator('.dg-table tbody tr', { hasText: 'Bàn bọc vải' }).click(); await p.waitForTimeout(1200);
    say(/thay bằng VB, VC/.test(await id('bom-sub-0').innerText()) && /thêm vật tư thay/.test(await id('bom-sub-1').innerText()), 'dòng định mức nêu vật tư thay');
    await id('bom-sub-1').click(); await p.waitForTimeout(500);
    const c = id('bom-subs').locator('tbody tr').first().locator('input'); await c.nth(0).click(); await p.keyboard.type('VC'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await c.nth(1).fill('0,5'); await p.keyboard.press('Tab'); await shot('khai-thay');
    await id('bom-sub-ok').click(); await p.waitForTimeout(300); say(/thay bằng VC/.test(await id('bom-sub-1').innerText()), 'thêm vật tư thay cho vít');
    await p.locator('.plain-table').first().locator('tbody tr').nth(1).locator('input').nth(3).fill('20'); await p.keyboard.press('Tab'); await shot('dinh-muc');
    await id('bom-save').click(); await p.waitForTimeout(1200);
    let t = flat(await dlg().innerText()); say(/VIT: hao cố định mỗi lệnh 0 → 20/.test(t) && /VIT: vật tư thay không có → VC × 0,5/.test(t), 'so sánh nêu hao cố định, vật tư thay'); await shot('so-sanh');
    await id('bom-reason').fill('Thêm vật tư thay'); await id('bom-save-ok').click(); await p.waitForTimeout(1800);
    if (await p.locator('.dlg').count()) { await dlg().getByRole('button', { name: 'Để sau' }).click(); await p.waitForTimeout(400); }

    // Xuất vật tư khi thiếu
    await p.goto(E + '/#/costing/production-orders'); await p.waitForTimeout(2000); await p.locator('.dg-table tbody tr', { hasText: 'LSX' }).first().click(); await p.waitForTimeout(1200);
    await p.getByRole('button', { name: 'Xuất NVL' }).click(); await p.waitForTimeout(1200);
    t = flat(await id('po-issue').innerText()); say(/VA — Vải A/.test(t) && /vượt tồn 50/.test(t) && /gợi ý 55/.test(t), 'thiếu tồn: mở hộp chọn, chưa tự thay'); await shot('thieu');
    await id('po-issue-suggest').click(); await p.waitForTimeout(400); t = flat(await id('po-issue').innerText()); say(/thay được 50 Mét/.test(t) && !/còn thiếu/.test(t) && /đủ định mức/.test(t), 'theo gợi ý: đủ định mức'); await shot('goi-y');
    await id('po-issue-ok').click(); await p.waitForTimeout(2500); t = flat(await dlg().innerText()); const vals = await dlg().locator('input').evaluateAll((a) => a.map((x) => x.value));
    say(vals.includes('208') && vals.includes('55') && vals.includes('400') && /VB|Vải B/.test(t + vals.join(' ')), 'phiếu xuất điền sẵn 208 A, 55 B, 400 vít'); await shot('phieu'); await p.keyboard.press('Escape'); await p.waitForTimeout(500);

    // Hoạch định
    await p.goto(E + '/#/costing/mrp'); await p.waitForTimeout(2000); await p.getByRole('button', { name: /Chạy/ }).first().click(); await p.waitForTimeout(800);
    if (await p.locator('.dlg').count()) { await dlg().locator('.btn-primary').click(); }
    await p.waitForTimeout(3000); t = flat(await p.locator('body').innerText()); say(/có vật tư thay: VB còn 500 Mét/.test(t), 'hoạch định ghi chú vật tư thay còn tồn'); await shot('hoach-dinh');
  } catch (e) { say(false, e.message); }
  await browser.close();
  say(errs.length === 0, 'không lỗi trang: ' + errs.slice(0, 6).join(' | '));
  process.exit(ok ? 0 : 1);
})();
