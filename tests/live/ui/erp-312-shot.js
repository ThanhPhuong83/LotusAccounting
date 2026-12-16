// Nhập hoá đơn mua từ Excel chờ mã hàng (251): thẻ Chờ mã hàng, gợi ý mã gần giống, thêm mặt hàng điền sẵn, đủ mã thì lập; bảng kết quả hiện Chờ mã.
// Chạy sau `python -I tests/live/t306.py run ui` (đơn vị T306), trước clean — có thêm mặt hàng, lập chứng từ thật. Tham số: <company_id> <thư mục ảnh> [tệp xlsx].
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3]; const xlsx = process.argv[4];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/312-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/purchase/excel-import'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    const tabs = t('trade-import-tabs');

    say(flat(await tabs.innerText()).includes('Chờ mã hàng (2)'), 'thẻ Chờ mã hàng hiện số chứng từ');
    if (xlsx) {
      await p.locator('input[type=file][accept=".xlsx"]').setInputFiles(xlsx);
      await p.getByRole('button', { name: 'Kiểm tra', exact: true }).click(); await p.waitForTimeout(1800);
      say(flat(await p.locator('.check-strip').first().innerText()).includes('1 chứng từ có mã hàng chưa khai — sẽ lưu ở thẻ Chờ mã hàng'), 'kiểm tra: báo chứng từ sẽ chờ mã hàng');
      await shot('kiem-tra');
      await p.getByRole('button', { name: 'Nhập vào phần mềm' }).click(); await p.waitForTimeout(2000);
      say(flat(await tabs.innerText()).includes('Chờ mã hàng (3)'), 'nhập: số chờ tăng lên 3'); await shot('da-nhap');
    }
    await tabs.getByRole('button', { name: /Chờ mã hàng/ }).click(); await p.waitForTimeout(1500);
    const codes = t('parked-codes'); const docs = t('parked-docs');
    say(flat(await codes.innerText()).includes('GHE9') && await t('parked-create-all').isDisabled(), 'liệt kê mã thiếu; chưa lập được');
    if (xlsx) say(await codes.getByRole('button', { name: 'Dùng BAN01' }).count() === 1, 'mã gõ nhầm có gợi ý');
    await docs.locator('tbody tr').first().locator('button').first().click(); await p.waitForTimeout(400);
    await shot('cho-ma');
    if (xlsx) { await codes.getByRole('button', { name: 'Dùng BAN01' }).click(); await p.waitForTimeout(1200); say(flat(await codes.innerText()).includes('→ BAN01'), 'ghép mã có sẵn'); }
    await codes.locator('tr', { hasText: 'GHE9' }).getByRole('button', { name: 'Thêm mặt hàng' }).click(); await p.waitForTimeout(1200);
    const dlg = p.locator('.dlg').last();
    const vals = await dlg.locator('input').evaluateAll((l) => l.map((x) => x.value));
    say(vals.includes('GHE9') && vals.includes('Ghế xoay'), 'form thêm mặt hàng điền sẵn mã, tên'); await shot('them-mat-hang');
    const unit = dlg.locator('label', { hasText: 'Đơn vị tính' }).locator('input').first();
    if (await unit.count() && !(await unit.inputValue())) await unit.fill('Cái');
    await dlg.getByRole('button', { name: /^(Lưu|Thêm|Lưu và đóng)$/ }).first().click(); await p.waitForTimeout(2000);
    say(!(await docs.innerText()).includes('Thiếu mã') && !(await t('parked-create-all').isDisabled()), 'thêm xong: mọi chứng từ đủ mã'); await shot('du-ma');
    await t('parked-create-all').click(); await p.waitForTimeout(2500);
    const body = flat(await p.locator('.page-pad').first().innerText());
    say(body.includes('Đã lập:') && body.includes('Không có chứng từ nào chờ mã hàng') && body.includes('MH2'), 'lập xong, hết danh sách chờ'); await shot('da-lap');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
