// Hộp chat hướng dẫn (241): kho hướng dẫn, Hỏi AI (AI giả), Tra dữ liệu thật, Mở màn hình, Lỗi vừa gặp → Giải thích, kéo di chuyển.
// Chạy sau `python tests/live/t281.py run` (đơn vị T281 trỏ AI giả cổng 9581 — kịch bản tự chạy lại AI giả), trước clean.
// Tham số: <company_id>. API=http://localhost:5191 để chạy với API khác cổng của web; WEB=http://localhost:5181 nếu web không ở 5180.
const { chromium } = require('playwright');
const { spawn } = require('child_process');
const path = require('path');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]);
  const fake = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ai.py'), '9581', 'sk-test-281-abcdWXYZ', path.join(__dirname, '..', 'fake_ai_281.jsonl')]);
  await new Promise((r) => fake.stdout.once('data', r));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const ctx = await browser.newContext({ viewport: { width: 1500, height: 950 } });
    const pg = await ctx.newPage();
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    if (process.env.API) await pg.route('**/api/**', async (r) => {
      try { await r.fulfill({ response: await r.fetch({ url: r.request().url().replace(E, process.env.API) }) }); } catch { await r.abort().catch(() => {}); }
    });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => {
      const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s));
      for (const k of ['erp.helpChat.mode', 'erp.helpChat.data', 'erp.helpChat.position', 'erp.helpChat.size']) localStorage.removeItem(k);
    }, cid);
    await pg.goto(E + '/#/cash/payments'); await pg.reload(); await pg.waitForTimeout(2000);

    const launcher = pg.locator('[data-testid="help-chat-launcher"]');
    say(await launcher.count() === 1, 'nút hộp chat hiện ở góc màn');
    await launcher.click(); await pg.waitForTimeout(600);
    const box = pg.locator('[data-testid="help-chat"]');
    say(await box.count() === 1 && (await box.innerText()).includes('Trợ lý hướng dẫn'), 'mở hộp chat');
    // Gửi rồi chờ có thêm một câu trả lời (không phải câu của người dùng), tối đa 20 giây.
    const answers = () => pg.locator('[data-testid^="help-chat-msg-"]:not([data-testid="help-chat-msg-user"])').count();
    const send = async (q) => {
      const n = await answers();
      await pg.fill('[data-testid="help-chat-input"]', q); await pg.click('[data-testid="help-chat-send"]');
      for (let i = 0; i < 80 && await answers() <= n; i++) await pg.waitForTimeout(250);
      await pg.waitForTimeout(200);
    };
    const last = (from) => pg.locator(`[data-testid="help-chat-msg-${from}"]`).last();

    // 1. Kho hướng dẫn: trả lời bằng đúng đoạn hướng dẫn, không gọi AI.
    await send('Cách lập phiếu chi');
    say((await last('kb').innerText()).includes('Phiếu chi tiền mặt'), 'kho hướng dẫn: ' + (await last('kb').innerText()).slice(0, 80).replace(/\n/g, ' '));
    await send('Sao lưu dữ liệu');
    const open = last('kb').locator('[data-testid="help-chat-open"]');
    say(await open.count() === 1 && (await open.innerText()).includes('Sao lưu dữ liệu đơn vị'), 'có nút Mở màn hình');
    await pg.screenshot({ path: 'erp/erp-289-kb.png' });
    await open.click(); await pg.waitForTimeout(1200);
    say(pg.url().endsWith('#/sys/backup'), 'Mở màn hình → ' + pg.url().split('#')[1]);

    // 2. Hỏi AI (AI giả trả "OK"), kèm nguồn.
    const aiBtn = pg.locator('[data-testid="help-chat-mode-ai"]');
    say(!(await aiBtn.isDisabled()), 'Hỏi AI dùng được (có quyền, đã cấu hình)');
    await aiBtn.click(); await pg.waitForTimeout(300);
    await pg.locator('[data-testid="help-chat-data"]').uncheck();
    await send('Cách lập phiếu chi tiền mặt');
    const a1 = await last('ai').innerText();
    say(a1.includes('AI trả lời') && a1.includes('OK') && !a1.includes('có tra dữ liệu') && await last('ai').locator('details').count() > 0, 'AI trả lời kèm nguồn: ' + a1.slice(0, 80).replace(/\n/g, ' '));

    // 3. Tra dữ liệu thật: AI giả gọi find_accounts.
    await pg.locator('[data-testid="help-chat-data"]').check();
    await send('Số dư tài khoản 131 bao nhiêu?');
    const a2 = await last('ai').innerText();
    say(a2.includes('có tra dữ liệu') && a2.includes('Đã tra: Tìm tài khoản'), 'tra dữ liệu thật: ' + a2.slice(0, 120).replace(/\n/g, ' '));
    await pg.screenshot({ path: 'erp/erp-289-ai.png' });

    // 4. Lỗi vừa gặp: lỗi API (404) → chấm đỏ trên nút, thẻ lỗi, Giải thích hỏi AI.
    await pg.click('[data-testid="help-chat-close"]'); await pg.waitForTimeout(300);
    await pg.evaluate(async () => { const m = await import('/src/lib/api.ts'); try { await m.get('/crm/opportunities/987654321'); } catch { /* lỗi cố ý */ } });
    await pg.waitForTimeout(500);
    say(await pg.locator('[data-testid="help-chat-badge"]').count() === 1, 'nút hộp chat có chấm đỏ sau lỗi');
    await launcher.click(); await pg.waitForTimeout(500);
    const card = pg.locator('[data-testid="help-chat-error"]');
    say(await card.count() === 1, 'thẻ Lỗi vừa gặp: ' + (await card.innerText().catch(() => '')).slice(0, 80).replace(/\n/g, ' '));
    await pg.screenshot({ path: 'erp/erp-289-error.png' });
    const n0 = await answers();
    await pg.click('[data-testid="help-chat-explain"]');
    for (let i = 0; i < 80 && await answers() <= n0; i++) await pg.waitForTimeout(250);
    const q = await last('user').innerText();
    say(q.includes('Mình vừa gặp lỗi ở màn Sao lưu dữ liệu đơn vị') && /\(mã 4\d\d\)/.test(q), 'Giải thích: ' + q.slice(0, 110));
    say(await card.count() === 0 && await pg.locator('[data-testid="help-chat-msg-ai"]').count() === 3, 'đã hỏi AI, thẻ lỗi được xoá');

    // 5. Kéo thanh tiêu đề để di chuyển; vị trí nhớ lại.
    const before = await box.boundingBox();
    const h = await pg.locator('.hc-drag').boundingBox();
    await pg.mouse.move(h.x + 20, h.y + 10); await pg.mouse.down(); await pg.mouse.move(h.x - 180, h.y - 60, { steps: 8 }); await pg.mouse.up();
    await pg.waitForTimeout(300);
    const after = await box.boundingBox();
    say(Math.abs(after.x - before.x + 200) < 6 && Math.abs(after.y - before.y + 70) < 6, `kéo di chuyển: ${Math.round(after.x - before.x)}, ${Math.round(after.y - before.y)}`);
    say(await pg.evaluate(() => !!localStorage.getItem('erp.helpChat.position')), 'nhớ vị trí');
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(300);
    say(await box.count() === 0, 'Esc đóng hộp chat');
    await pg.evaluate(() => { for (const k of ['erp.helpChat.mode', 'erp.helpChat.data', 'erp.helpChat.position', 'erp.helpChat.size']) localStorage.removeItem(k); });
  } catch (e) { ok = false; console.log('BAD ' + e.message.slice(0, 400)); }
  if (errs.length) { ok = false; console.log('LỖI:', errs.slice(0, 5).join(' | ')); }
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close(); fake.kill(); process.exit(ok ? 0 : 1);
})();
