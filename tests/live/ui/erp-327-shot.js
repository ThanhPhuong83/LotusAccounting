// Hỏi giá nhà cung cấp từ đề nghị mua: chọn nhiều nơi, xem thư, gửi, theo dõi, từ chối, Nhập giá mở báo giá điền sẵn nhà cung cấp; so sánh báo giá nêu nơi chưa trả lời.
// Chạy trong lúc `python tests/live/t318.py run ui` còn đợi Enter (đơn vị T318). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1700, height: 1000 } })).newPage();
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/327-${n}.png` }) : null);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/purchase/requests'); await p.reload(); await p.waitForTimeout(2500);
    const bar = p.locator('.toolbar').first();
    await p.locator('tr', { hasText: 'PR26120001' }).first().click(); await p.waitForTimeout(400); await bar.getByRole('button', { name: 'Hỏi giá NCC' }).click(); await p.waitForTimeout(1500);
    const dl = p.locator('.dlg').last();
    await dl.getByRole('button', { name: 'Nhà cung cấp Hai' }).click();
    const combo = dl.locator('.fld', { hasText: 'Thêm nhà cung cấp' }).locator('input'); await combo.click(); await combo.fill('N3'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(400);
    say(await dl.locator('[data-testid="to"] tbody tr').count() === 2 && await dl.locator('input[type=email]').first().inputValue() === 'hai@ncc.vn', 'thêm từ gợi ý và từ danh mục, email điền sẵn');
    await dl.getByRole('button', { name: 'Gửi yêu cầu' }).click(); await p.waitForTimeout(400); say(/Nhập hạn trả lời/.test(flat(await dl.innerText())), 'thiếu hạn trả lời: báo');
    const d = new Date(Date.now() + 3 * 864e5); const by = `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}/${d.getFullYear()}`;
    const di = dl.locator('.fld', { hasText: 'Hạn trả lời' }).locator('input').first(); await di.fill(by); await di.press('Tab');
    await dl.locator('.fld', { hasText: 'Điều khoản thanh toán' }).locator('input').fill('Chuyển khoản 30 ngày');
    await dl.getByRole('button', { name: 'Xem thư' }).first().click(); await p.waitForTimeout(1200); say(/Thư gửi Nhà cung cấp Hai/.test(flat(await dl.innerText())) && (await dl.frameLocator('iframe').locator('body').innerText()).includes(by), 'xem thư trước khi gửi'); await shot('soan');
    await dl.getByRole('button', { name: 'Gửi yêu cầu' }).click(); await p.waitForTimeout(500); say(/Nhà cung cấp Ba.*tự đưa bản in/.test(flat(await p.locator('.dlg').last().innerText())), 'hỏi lại trước khi gửi, nêu nơi không có email');
    await p.locator('.dlg').last().getByRole('button', { name: 'Gửi', exact: true }).click(); await dl.locator('[data-testid="asked"]').waitFor({ timeout: 20000 }); await p.waitForTimeout(600);
    say(await dl.locator('[data-testid="asked"] tbody tr').count() === 2 && (flat(await dl.innerText()).match(/Chưa trả lời/g) ?? []).length === 2, 'theo dõi: hai nơi chưa trả lời'); await shot('theo-doi');
    await dl.locator('[data-testid="asked"] tr', { hasText: 'Nhà cung cấp Ba' }).getByRole('button', { name: 'Từ chối' }).click(); await p.waitForTimeout(400); await p.getByRole('button', { name: 'Ghi từ chối' }).click(); await p.waitForTimeout(1000);
    say(/Bỏ từ chối/.test(flat(await dl.innerText())), 'ghi từ chối');
    await dl.locator('[data-testid="asked"] tr', { hasText: 'Nhà cung cấp Hai' }).getByRole('button', { name: 'Nhập giá' }).click(); await p.waitForTimeout(2500);
    const ed = p.locator('.dlg').last(); const vals = await ed.locator('input').evaluateAll((xs) => xs.map((x) => x.value));
    say(vals.some((v) => v.includes('Nhà cung cấp Hai')) && vals.includes('A'), 'Nhập giá: báo giá điền sẵn nhà cung cấp, mặt hàng'); await shot('nhap-gia'); await p.keyboard.press('Escape'); await p.waitForTimeout(500);
    await p.goto(E + '/#/purchase/requests'); await p.reload(); await p.waitForTimeout(2200); await p.locator('tr', { hasText: 'PR26120001' }).first().click(); await bar.getByRole('button', { name: 'So sánh báo giá' }).click(); await p.waitForTimeout(1200);
    say(/Chưa trả lời: Nhà cung cấp Hai/.test(flat(await p.locator('.dlg').last().innerText())), 'so sánh báo giá: nêu nơi chưa trả lời');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
