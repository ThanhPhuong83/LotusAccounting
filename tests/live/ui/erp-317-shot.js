// Agent Soát sổ, khoá kỳ: việc chờ có chứng từ gây ra (bấm mở được), bảng biến động có lời giải thích AI; năm agent trên thẻ Agent; hướng dẫn mở được.
// Chạy trong lúc `python tests/live/t311.py run ui` còn đợi Enter (đơn vị T311). Tham số: <company_id> <thư mục ảnh>.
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
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/317-${n}.png` }) : null);
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(2200);
    const t = (id) => p.locator(`[data-testid="${id}"]`);
    say(await t('agent-list').locator('.agent-card').count() === 6, 'thẻ Agent: đủ sáu agent'); await shot('nam-agent');
    await t('agent-close-review').getByRole('button', { name: 'Cấu hình' }).click(); await p.waitForTimeout(900); await shot('cau-hinh');
    await p.locator('.dlg').last().getByRole('button', { name: 'Huỷ', exact: true }).click();
    await t('agent-tabs').getByRole('button', { name: /Việc chờ/ }).click(); await p.waitForTimeout(1500);
    const list = t('agent-items');
    const ch = list.locator('.agent-item', { hasText: 'biến động nhiều' });
    say(flat(await ch.innerText()).includes('Tăng 200%') && flat(await ch.innerText()).includes('Chi sửa văn phòng') && flat(await ch.innerText()).includes('Tháng này chưa có'), 'bảng biến động có lời giải thích'); await shot('viec-cho');
    await list.locator('.agent-item', { hasText: 'chưa ghi sổ trong tháng' }).locator('.agent-docs .link-btn').first().click(); await p.waitForTimeout(2500);
    say(p.url().includes('cash/payments') && flat(await p.locator('body').innerText()).includes('Nhap moi'), 'bấm số chứng từ: mở đúng phiếu chi'); await shot('mo-chung-tu');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
