// Agent tự động: thẻ agent hiện tỷ lệ giữ nguyên, hộp chi tiết chứng từ phải sửa, nhắc khi chọn mức tự ghi sổ.
// Chạy trong lúc `python tests/live/t308.py run ui` còn đợi Enter (đơn vị T308). Tham số: <company_id> <thư mục ảnh>.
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
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/ai/agents'); await p.reload(); await p.waitForTimeout(3000);
    const q = p.locator('[data-testid="quality-invoice-post"]'); let t = flat(await q.innerText());
    say(/90 ngày qua lập \d+ chứng từ: giữ nguyên \d+\/\d+ \([\d,]+%\)/.test(t), 'thẻ agent: ' + t); if (dir) await p.screenshot({ path: `${dir}/328-the.png` });
    await q.click(); await p.waitForTimeout(700); t = flat(await p.locator('.dlg').last().innerText());
    say(/phải sửa 1/.test(t) && /Hay phải sửa: Đơn giá \(1\)/.test(t) && await p.locator('[data-testid="quality-docs"] tbody tr').count() >= 2, 'chi tiết: chứng từ phải sửa, đã xoá, trường hay sửa'); if (dir) await p.screenshot({ path: `${dir}/328-chi-tiet.png` });
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);
    await p.locator('[data-testid="agent-invoice-post"]').getByRole('button', { name: 'Cấu hình' }).click(); await p.waitForTimeout(1200);
    const was = await p.locator('[data-testid="agent-mode"]').inputValue(); await p.locator('[data-testid="agent-mode"]').selectOption('draft'); await p.locator('[data-testid="agent-mode"]').selectOption('auto'); await p.waitForTimeout(300);
    say(was === 'auto' || /Trước khi bật tự ghi sổ: 90 ngày qua/.test(flat(await p.locator('.dlg').last().innerText())), 'chọn tự ghi sổ: nhắc tỷ lệ (mức đang lưu: ' + was + ')');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
