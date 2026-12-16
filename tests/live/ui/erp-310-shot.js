// AI trên máy của tôi (248): trạng thái máy, thử kết nối, ghép máy, thu hồi; hỏi trợ lý; chính sách ở Quản trị AI.
// Chạy sau `python -I tests/live/t303.py run` (đơn vị T303, chương trình trên máy đang chạy với lệnh claude giả), trước clean. Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const p = await (await browser.newContext({ viewport: { width: 1500, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/310-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 't303a'); await p.fill('input[type=password]', 'T303@pass1x'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    await p.goto(E + '/#/ai/my-machine'); await p.reload(); await t('ai-mine').waitFor(); await p.waitForTimeout(1200);
    say(await t('ai-mine-on').count() === 1 && await t('ai-mine-runner').count() === 1, 'máy đang chạy: dải xanh, 1 máy'); await shot('may');
    await t('ai-mine-test').click(); await p.getByText(/trả lời "OK"/).waitFor({ timeout: 20000 });
    say(true, 'thử kết nối: có trả lời');
    await t('ai-mine-pair').click(); await p.waitForTimeout(1200);
    const cmd = await t('ai-mine-cmd').inputValue();
    say(/-Server "http:\/\/localhost:5180" -Token "sserp_/.test(cmd) && await t('ai-mine-runner').count() === 2, 'ghép máy: hiện lệnh có mã'); await shot('ghep');
    await t('ai-mine-runner').filter({ hasText: 'chưa chạy lần nào' }).locator('button').click(); await p.getByRole('button', { name: 'Thu hồi', exact: true }).last().click(); await p.waitForTimeout(1200);
    say(await t('ai-mine-runner').count() === 1, 'thu hồi máy vừa ghép');
    const [dl] = await Promise.all([p.waitForEvent('download'), t('ai-mine-download').click()]);
    say(dl.suggestedFilename() === 'scarlet-ai-runner.ps1', 'tải chương trình');

    await p.goto(E + '/#/ai/assistant'); await p.waitForTimeout(1500);
    await p.locator('textarea').first().fill('Tra danh mục tài khoản 131'); await p.keyboard.press('Enter');
    await p.getByText('Đã tra xong').first().waitFor({ timeout: 30000 });
    say(await p.getByText(/claude-cli:haiku/).count() >= 1, 'trợ lý trả lời qua máy, ghi rõ đang dùng claude-cli'); await shot('hoi');

    await p.goto(E + '/#/ai/admin'); await p.waitForTimeout(1200); await t('ai-tab-providers').click(); await p.waitForTimeout(1000);
    await t('ai-cli-policy').scrollIntoViewIfNeeded();
    say(await t('ai-cli-allow-T303').isChecked() && await t('ai-cli-allow-01').count() === 1, 'quản trị: T303 cho phép, có danh sách đơn vị khác'); await shot('chinh-sach');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
