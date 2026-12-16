// Nhập kho thành phẩm khi báo hoàn thành (242): tuỳ chọn đơn vị, hộp Báo hoàn thành có giá tạm tính, cột giá ở thẻ Báo hoàn thành, màn Tính giá thành tháng 3 (theo vụ việc).
// Chạy sau `python tests/live/t297.py run` (đơn vị T297), trước clean — có báo hoàn thành và tính giá thành thật, chụp lại thì clean + run. Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1500, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/costing/preview')) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/304-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await p.goto(E + '/#/' + k); await p.reload(); await p.waitForTimeout(2200); };
    const t = (id) => p.locator(`[data-testid="${id}"]`);

    await go('sys/settings');
    await t('completion-receipt').scrollIntoViewIfNeeded(); await p.waitForTimeout(300); await shot('tuy-chon');
    say(await t('completion-receipt').isChecked() && await t('completion-price').inputValue() === 'standard', 'tuỳ chọn: đang bật, giá định mức');

    await go('costing/production-orders');
    await p.locator('.dg-table tbody tr', { hasText: 'LSX2603-001' }).first().click(); await p.waitForTimeout(800);
    await p.getByRole('button', { name: /Báo hoàn thành/ }).first().click(); await p.waitForTimeout(1200);
    const dlg = p.locator('.dlg').last();
    say(flat(await dlg.innerText()).includes('giá thành định mức'), 'hộp báo hoàn thành: giá gợi ý theo định mức');
    const inp = dlg.locator('table input');
    await inp.nth(0).fill('5'); await inp.nth(0).blur();
    const date = dlg.locator('.form-grid input').first(); await date.fill('25/03/2026'); await date.blur(); await p.waitForTimeout(800);
    await shot('bao-hoan-thanh');
    await dlg.getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(1800);
    const tab = flat(await p.locator('.dg-table').last().innerText());
    say(tab.includes('9.500') && tab.includes('NK2603'), `thẻ báo hoàn thành: phiếu nhập, giá tạm tính (${tab.slice(0, 260)})`);
    await shot('the-bao-hoan-thanh');

    await go('costing/run');
    const sel = p.locator('.toolbar input, .toolbar select');
    for (let i = 0; i < await sel.count(); i++) console.log('   ô', i, await sel.nth(i).evaluate((e) => `${e.tagName} ${e.type} ${e.value}`));
    const num = p.locator('.toolbar input[type=number], .toolbar select').first();
    if (await p.locator('.toolbar input[type=month]').count()) await p.locator('.toolbar input[type=month]').fill('2026-03');
    else if ((await num.evaluate((e) => e.tagName)) === 'SELECT') await num.selectOption({ label: /3/.test('3') ? (await num.locator('option').allInnerTexts()).find((x) => /(^|\D)0?3$/.test(x.trim())) : '3' });
    await p.waitForTimeout(1500); await shot('gia-thanh-truoc');
    say(await t('costing-provisional').count() === 1, 'tính giá thành: báo có phiếu nhập giá tạm tính');
    await p.locator('select', { hasText: 'Theo đối tượng' }).first().selectOption('job').catch(() => {}); await p.waitForTimeout(800);
    await p.getByRole('button', { name: /Lấy SL hoàn thành từ lệnh sản xuất/ }).click(); await p.waitForTimeout(1800);
    say(await t('costing-receipt').count() === 3, `3 dòng đã nhập kho (${await t('costing-receipt').count()})`);
    await shot('gia-thanh-bang');
    await p.getByRole('button', { name: /Tính giá thành và nhập kho/ }).click(); await p.waitForTimeout(3500);
    await shot('gia-thanh-sau');
    say(flat(await p.locator('body').innerText()).includes('Đã tính:'), 'đã tính giá thành từ màn hình');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
