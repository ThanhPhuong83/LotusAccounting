// Kiểm tra giao diện chặn vượt ngân sách khuyến mại: sửa tay chiết khấu trên đơn bán — người không có quyền bị chặn, người có quyền được hỏi Duyệt vượt (huỷ / đồng ý), mở lại đơn đã huỷ
// — sau `python tests/live/t388.py run`, trước clean. Tham số: <company_id>.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const E = process.env.ERP_WEB ?? 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  const open = async (user) => {
    const p = await (await browser.newContext({ viewport: { width: 1500, height: 950 } })).newPage();
    p.setDefaultTimeout(8000);
    p.on('pageerror', (e) => errs.push(user + ' pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400 && r.status() !== 409) errs.push(user + ' ' + r.status() + ' ' + r.url()); });
    await p.goto(E); await p.waitForTimeout(800);
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', 'T388@pass1x'); await p.keyboard.press('Enter'); await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/sales/orders'); await p.reload(); await p.waitForTimeout(2000);
    return p;
  };
  // Đơn đang thực hiện có khuyến mại K1 (45.000 + thuế 4.500): sửa chiết khấu 10% → 50%.
  const edit = async (p) => {
    await p.locator('tbody tr', { hasText: '49.500' }).filter({ hasText: 'Đang thực hiện' }).first().dblclick(); await p.waitForTimeout(1500);
    const dlg = p.locator('.voucher-body');
    const col = await dlg.locator('table').last().locator('th').evaluateAll((xs) => xs.findIndex((x) => /^(CK|Chiết khấu)/.test(x.innerText.trim())));
    const inp = dlg.locator('table').last().locator('tbody tr').first().locator('td').nth(col).locator('input').first();
    await inp.fill('50'); await inp.press('Tab'); await p.waitForTimeout(300);
    await p.locator('button', { hasText: /^\s*Lưu\s*$/ }).last().click(); await p.waitForTimeout(1500);
  };
  try {
    const a = await open('t388nv');
    await edit(a);
    say((await a.locator('.form-error').first().innerText()).includes('Vượt ngân sách khuyến mại') && await a.locator('.confirm-text').count() === 0, 'không có quyền: báo vượt ngân sách, không hỏi duyệt vượt');
    await a.screenshot({ path: 'erp/erp-promo-block.png' });
    const b = await open('t388ql');
    await edit(b);
    say(flat(await b.locator('.confirm-text').innerText()).includes('Duyệt vượt ngân sách khuyến mại và vẫn lưu?'), 'có quyền: hỏi duyệt vượt');
    await b.screenshot({ path: 'erp/erp-promo-ask.png' });
    await b.locator('button', { hasText: /^Huỷ$/ }).last().click(); await b.waitForTimeout(500);
    say((await b.locator('.form-error').first().innerText()).includes('Vượt ngân sách khuyến mại'), 'chọn Huỷ: không lưu, giữ form');
    await b.locator('button', { hasText: /^\s*Lưu\s*$/ }).last().click(); await b.waitForTimeout(1500);
    await b.locator('button', { hasText: 'Duyệt vượt' }).click(); await b.waitForTimeout(1800);
    say(await b.locator('.voucher-body').count() === 0 && flat(await b.locator('tbody').first().innerText()).includes('27.500'), 'duyệt vượt: đã lưu đơn 27.500');
    // Mở lại đơn đã huỷ (đơn 1, 44.000).
    await b.locator('tbody tr', { hasText: 'Huỷ' }).first().click(); await b.waitForTimeout(300);
    await b.selectOption('select[aria-label="Đổi trạng thái đơn"], .tb-select >> nth=0', 'open'); await b.waitForTimeout(1200);
    say(await b.locator('.confirm-text').count() === 1, 'mở lại đơn đã huỷ: hỏi duyệt vượt');
    await b.locator('button', { hasText: /^Huỷ$/ }).last().click(); await b.waitForTimeout(500);
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 700)); for (const [i, c] of browser.contexts().entries()) await c.pages()[0]?.screenshot({ path: `erp/erp-promo-fail-${i}.png` }); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();
