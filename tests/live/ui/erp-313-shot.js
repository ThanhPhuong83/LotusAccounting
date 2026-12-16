// Agent tự động (252): thẻ Agent, cấu hình + hộp thư, thử kết nối, chạy ngay, việc chờ (đường dẫn, bỏ qua), nhật ký, thư đã đọc; hộp hoá đơn đầu vào có Nguồn + bản PDF.
// Chạy trong lúc `python tests/live/t307.py run ui` còn giữ máy chủ thư giả (đơn vị T307). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true; let expect400 = false;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400 && !expect400) errs.push(r.status() + ' ' + r.url()); });
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/313-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await p.goto(E + '/#/' + k); await p.reload(); await p.waitForTimeout(2200); };
    const t = (id) => p.locator(`[data-testid="${id}"]`);

    await go('ai/agents');
    const card = t('agent-invoice-fetch');
    say(flat(await card.innerText()).includes('Lấy hoá đơn') && flat(await card.innerText()).includes('Đang bật'), 'ô agent Lấy hoá đơn đang bật'); await shot('agent');
    await card.getByRole('button', { name: 'Cấu hình' }).click(); await p.waitForTimeout(1000);
    const dlg = p.locator('.dlg').last();
    await dlg.getByRole('button', { name: 'Thử kết nối' }).click(); await p.waitForTimeout(1500);
    say(await t('mailbox-err').count() === 0, 'thử kết nối hộp thư được'); await shot('cau-hinh');
    await dlg.getByRole('button', { name: 'Sửa', exact: true }).click(); await p.waitForTimeout(400);
    say(await dlg.locator('input[type=password]').inputValue() === '', 'mật khẩu không hiện lại');
    await t('mailbox-kind').selectOption('microsoft'); await p.waitForTimeout(300);
    say(flat(await dlg.innerText()).includes('Mã thư mục (tenant)') && flat(await dlg.innerText()).includes('IMAP.AccessAsApp'), 'Microsoft 365: hiện ô và hướng dẫn riêng'); await shot('hop-thu');
    await t('mailboxes').getByRole('button', { name: 'Huỷ', exact: true }).click();
    await t('agent-save').click(); await p.waitForTimeout(1200);
    await card.getByRole('button', { name: 'Chạy ngay' }).click(); await p.waitForTimeout(4500);
    say(flat(await card.innerText()).includes('Không có thư mới'), 'chạy ngay: có kết quả mới'); await shot('da-chay');

    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1200);
    const list = t('agent-items');
    const n = await list.locator('.agent-item').count();
    say(n === 4 && flat(await list.innerText()).includes('https://tracuu.ncc.vn/?ma=ABC&k=1'), `4 việc chờ, có đường dẫn (${n})`); await shot('viec-cho');
    await list.locator('.agent-item', { hasText: 'quá lớn' }).getByRole('button', { name: 'Bỏ qua' }).click(); await p.waitForTimeout(1200);
    say(await list.locator('.agent-item').count() === 3, 'bỏ qua một việc');
    await t('agent-tabs').getByRole('button', { name: 'Nhật ký chạy' }).click(); await p.waitForTimeout(1200);
    say(flat(await p.locator('.dg-table').last().innerText()).includes('Theo lịch'), 'nhật ký chạy'); await shot('nhat-ky');
    await t('agent-tabs').getByRole('button', { name: 'Thư đã đọc' }).click(); await p.waitForTimeout(1200);
    say(flat(await p.locator('.dg-table').last().innerText()).includes('Chỉ có đường dẫn'), 'sổ thư đã đọc'); await shot('thu');

    await go('purchase/input-invoices');
    await p.locator('input[placeholder="dd/mm/yyyy"]').first().fill('01/01/2026'); await p.keyboard.press('Tab'); await p.waitForTimeout(1800);
    say(flat(await p.locator('.dg-table').last().innerText()).includes('Hộp thư'), 'hộp hoá đơn đầu vào: Nguồn = Hộp thư'); await shot('hop-hoa-don');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
