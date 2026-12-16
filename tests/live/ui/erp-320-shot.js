// Đơn vị tính trên hoá đơn khác đơn vị kho: ô khai hệ số ở việc chờ của agent và ở màn Nhập hoá đơn mua từ tệp.
// Chạy trong lúc `python tests/live/t308.py run ui` còn đợi Enter (đơn vị T308; tệp C:/temp/uicheck/hd-bao.xml). Tham số: <company_id> <thư mục ảnh>.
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
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/320-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1500);
    const it = t('agent-items').locator('.agent-item', { hasText: '-65,' });
    say(flat(await it.innerText()).includes('1 Bao =') && await it.getByRole('button', { name: 'Lập và ghi sổ' }).isDisabled(), 'việc chờ: hỏi hệ số, chưa nhập thì không ghi sổ được'); await it.scrollIntoViewIfNeeded(); await shot('viec-cho');
    await p.goto(E + '/#/purchase/xml-import'); await p.waitForTimeout(1500);
    await p.locator('input[type=file]').first().setInputFiles('C:/temp/uicheck/hd-bao.xml'); await p.waitForTimeout(2500);
    const ask = t('unit-ask'); say(await ask.count() === 1 && flat(await ask.innerText()).includes('1 Bao ='), 'màn nhập từ tệp: hỏi hệ số');
    await ask.locator('input').fill('5'); await ask.locator('input').blur(); await p.waitForTimeout(500);
    say(flat(await t('file-card').innerText()).includes('nhập kho 50 Chai'), 'hiện số nhập kho sau quy đổi'); await shot('nhap-tep');
    const row = t('file-card'); await row.getByRole('button', { name: /^Lập hoá đơn mua/ }).click(); await p.waitForTimeout(2500);
    say(flat(await row.innerText()).includes('Đã lập'), 'lập được hoá đơn'); await shot('da-lap');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
