// CRM — người liên hệ (224) trên trình duyệt; chạy sau `python -I tests/live/t265.py run`, trước clean: node erp-265-shot.js <id đơn vị T265>.
// Màn Người liên hệ: danh sách (người chính, vai trò, tìm theo số điện thoại), thêm người liên hệ (kiểm lỗi email); hồ sơ cơ hội: ô người liên hệ của khách,
// nút Thêm người liên hệ ngay trong cơ hội → chọn sẵn. Dữ liệu thuộc đơn vị T265 — `t265.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T265') { console.log('Cần id đơn vị T265 (chạy t265.py run trước).'); process.exit(1); }
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const pick = async (scope, text) => {   // chọn trong Combo: gõ rồi Enter
    const inp = scope.locator('input').first();
    await inp.click(); await inp.fill(text); await scope.page().waitForTimeout(400); await scope.page().keyboard.press('Enter'); await scope.page().waitForTimeout(300);
  };
  try {
    const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/crm/contacts')) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/crm/contacts'); await p.reload(); await p.waitForTimeout(1500);
    const body = flat(await p.locator('.split-fill').innerText());
    say(body.includes('Tran Thi B') && body.includes('Nguyen Van A') && body.includes('Người quyết định'), 'danh sách người liên hệ: vai trò khi mua');
    await p.fill('[data-testid=ct-q]', '0903123'); await p.keyboard.press('Enter'); await p.waitForTimeout(1000);
    const filtered = flat(await p.locator('.split-fill').innerText());
    say(filtered.includes('Nguyen Van A') && !filtered.includes('Tran Thi B'), 'tìm theo số điện thoại');
    await p.fill('[data-testid=ct-q]', ''); await p.keyboard.press('Enter'); await p.waitForTimeout(800);

    await p.locator('[data-testid=ct-add]').click(); await p.waitForTimeout(500);
    await pick(p.locator('[data-testid=ct-form] .fld').first(), 'KH02');
    await p.fill('[data-testid=ct-name]', 'Hoang Thi E');
    await p.fill('[data-testid=ct-title]', 'Truong phong mua hang');
    await p.selectOption('[data-testid=ct-role]', 'influencer');
    await p.fill('[data-testid=ct-email]', 'sai-email');
    await p.locator('[data-testid=ct-save]').click(); await p.waitForTimeout(800);
    say((await p.locator('[data-testid=ct-error]').innerText()).includes('Email không hợp lệ'), 'email sai → báo lỗi');
    await p.fill('[data-testid=ct-email]', 'e@haicty.vn');
    await p.locator('[data-testid=ct-primary]').check();
    await p.locator('[data-testid=ct-save]').click(); await p.waitForTimeout(1000);
    say(sql(`select title || '|' || decision_role || '|' || is_primary from crm_contacts where company_id = ${cid} and full_name = 'Hoang Thi E'`) === 'Truong phong mua hang|influencer|true',
      'thêm người liên hệ chính cho KH02');
    await p.screenshot({ path: 'erp/erp-265-contacts.png' });

    // Hồ sơ cơ hội: ô người liên hệ + thêm nhanh.
    await p.goto(E + '/#/crm/pipeline'); await p.waitForTimeout(1500);
    await p.locator('.seg button', { hasText: 'Danh sách' }).click(); await p.waitForTimeout(800);
    await p.locator('.split-fill', { hasText: 'Ban may in' }).locator('text=Ban may in').first().dblclick(); await p.waitForTimeout(1200);
    say((await p.locator('[data-testid=opp-contact] input').inputValue()).includes('Nguyen Van A'), 'hồ sơ cơ hội: người liên hệ đã gắn');
    await p.locator('[data-testid=opp-contact-add]').click(); await p.waitForTimeout(500);
    await p.locator('[data-testid=ct-name]').last().fill('Vo Van F');
    await p.locator('[data-testid=ct-mobile]').last().fill('0988 777 666');
    await p.locator('[data-testid=ct-save]').last().click(); await p.waitForTimeout(1200);
    say((await p.locator('[data-testid=opp-contact] input').inputValue()).includes('Vo Van F'), 'thêm người liên hệ trong cơ hội → chọn sẵn');
    await p.locator('.dlg-foot .btn-primary, .dialog-footer .btn-primary').filter({ hasText: 'Lưu' }).first().click().catch(() => undefined);
    await p.waitForTimeout(1000);
    say(sql(`select c.full_name from crm_opportunities o join crm_contacts c on c.id = o.contact_id where o.company_id = ${cid} and o.name = 'Ban may in'`) === 'Vo Van F',
      'lưu cơ hội với người liên hệ mới');
    await p.screenshot({ path: 'erp/erp-265-opportunity.png' });
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
