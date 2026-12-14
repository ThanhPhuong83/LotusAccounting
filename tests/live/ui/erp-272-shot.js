// CRM — chỉ tiêu và dự báo doanh số (231) trên trình duyệt; chạy sau `python -I tests/live/t272.py run`, trước clean: node erp-272-shot.js <id đơn vị T272>.
// Giám đốc: bảng chỉ tiêu (thực hiện, % đạt), giao chỉ tiêu mới cho người phụ trách t272s2 (thước đo cơ hội thắng), bảng dự báo theo tháng / người phụ trách;
// nhân viên t272s1: không giao được chỉ tiêu. Dữ liệu thuộc đơn vị T272 — `t272.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T272') { console.log('Cần id đơn vị T272 (chạy t272.py run trước).'); process.exit(1); }
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const enter = async (user) => {
    const ctx = await browser.newContext({ viewport: { width: 1450, height: 950 } });
    const p = await ctx.newPage();
    p.on('dialog', (d) => d.accept(d.type() === 'prompt' ? 'Da thay linh kien' : undefined));
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', user === 'admin' ? 'Admin@123' : 'T272@pass1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    return p;
  };
  const pick = async (p, testid, text) => {
    const inp = p.locator(`[data-testid=${testid}] input`).first();
    await inp.click(); await inp.fill(text); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  };
  try {
    const b = await enter('t272boss');
    await b.goto(E + '/#/crm/targets'); await b.reload(); await b.waitForTimeout(1800);
    const grid = flat(await b.locator('[data-testid=tg-grid]').innerText());
    say(grid.includes('Cả đơn vị') && grid.includes('3.000.000') && grid.includes('1.500.000') && grid.includes('50%'), 'bảng chỉ tiêu: đơn vị 1.500.000 / 3.000.000 = 50%');
    say(grid.includes('Nhân viên bán hàng: NV01') && grid.includes('125%'), 'nhân viên bán hàng NV01 vượt 125%');
    say(await b.locator('[data-testid=tg-months] tbody tr').count() === 6, 'dự báo 6 tháng');
    say(flat(await b.locator('[data-testid=tg-owners]').innerText()).includes('T272S1'), 'dự báo theo người phụ trách');
    await b.locator('[data-testid=tg-add]').click(); await b.waitForTimeout(800);
    await b.selectOption('[data-testid=tg-metric]', 'won_value');
    await b.selectOption('[data-testid=tg-scope]', 'owner');
    await pick(b, 'tg-subject', 't272s2');
    await b.locator('[data-testid=tg-amount] input').fill('1500000');
    await b.locator('[data-testid=tg-save]').click(); await b.waitForTimeout(1200);
    const t = sql(`select t.metric || '|' || t.scope || '|' || u.username || '|' || t.amount::bigint || '|' || t.period_kind from crm_targets t join users u on u.id = t.subject_id
      where t.company_id = ${cid} and t.scope = 'owner' and u.username = 't272s2'`);
    say(t === 'won_value|owner|t272s2|1500000|month', 'giao chỉ tiêu mới: ' + t);
    say(flat(await b.locator('[data-testid=tg-grid]').innerText()).includes('T272S2'), 'bảng có chỉ tiêu mới');
    await b.screenshot({ path: 'erp/erp-272-targets.png', fullPage: true });

    const s = await enter('t272s1');
    await s.goto(E + '/#/crm/targets'); await s.reload(); await s.waitForTimeout(1500);
    say(await s.locator('[data-testid=tg-add]').isDisabled(), 'nhân viên: không giao chỉ tiêu');
    say(!flat(await s.locator('[data-testid=tg-grid]').innerText()).includes('NV01'), 'nhân viên: không thấy chỉ tiêu nhân viên bán hàng');
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
