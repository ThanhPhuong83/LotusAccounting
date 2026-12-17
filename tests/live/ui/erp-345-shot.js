// Kiểm theo lô lấy mẫu (281): kế hoạch kiểm khai AQL, mức kiểm; phiếu kiểm hiện chữ mã, cỡ mẫu, Ac/Re, nhập số không phù hợp thì báo lô đạt / không đạt; thẻ Mức độ kiểm.
// Chạy trong lúc `python tests/live/t335.py run ui` còn đợi Enter (đơn vị T335). Tham số: "<company_id>|<số phiếu chờ kiểm>" <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const [cidText, inspNo] = process.argv[2].split('|'); const cid = Number(cidText); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message)); p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => dir && p.screenshot({ path: `${dir}/345-${n}.png`, fullPage: true });
    const id = (x) => p.locator(`[data-testid="${x}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const dlg = () => p.locator('.dlg').last();
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/inventory/quality'); await p.reload(); await p.waitForTimeout(2500);
    await p.locator('.dg-row, tbody tr', { hasText: inspNo }).first().dblclick(); await p.waitForTimeout(1800);
    const box = flat(await id('qc-aql').innerText());
    say(/AQL 1/.test(box) && /Kiểm thường/.test(box) && /chữ mã K/.test(box) && /Cỡ mẫu 125/.test(box) && /không quá 3/.test(box) && /từ 4/.test(box), 'phiếu kiểm: AQL 1, kiểm thường, chữ mã K, cỡ mẫu 125, Ac 3, Re 4');
    await id('qc-defectives').fill('2'); await p.waitForTimeout(300); say(/Lô đạt/.test(await id('qc-aql-result').innerText()), 'nhập 2 không phù hợp: lô đạt'); await shot('dat');
    await id('qc-defectives').fill('4'); await p.waitForTimeout(300); say(/không đạt/.test(await id('qc-aql-result').innerText()), 'nhập 4 không phù hợp: lô không đạt'); await shot('khong-dat');
    await p.keyboard.press('Escape'); await p.waitForTimeout(600);
    await p.getByRole('button', { name: 'Mức độ kiểm' }).click(); await p.waitForTimeout(1800);
    const b = await body(); say(/OC/.test(b) && /NCC/.test(b) && /Kiểm thường/.test(b) && /Cho kiểm giảm/.test(b), 'thẻ mức độ kiểm: dòng ốc / nhà cung cấp, kiểm thường'); await shot('muc-do');
    await p.getByRole('button', { name: 'Kế hoạch kiểm' }).click(); await p.waitForTimeout(1500);
    await p.locator('.dg-row, tbody tr', { hasText: 'KOC' }).first().dblclick(); await p.waitForTimeout(1500);
    say((await id('qc-plan-aql').inputValue()) === '1.0' && (await id('qc-plan-level').inputValue()) === 'II', 'kế hoạch kiểm: AQL 1,0, mức kiểm II'); await shot('ke-hoach');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
