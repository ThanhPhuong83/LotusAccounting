// CRM — quyền xem theo người phụ trách / nhóm (227) trên trình duyệt; chạy sau `python -I tests/live/t268.py run`, trước clean: node erp-268-shot.js <id đơn vị T268>.
// Giám đốc (crm.all): màn Nhóm bán hàng — tạo nhóm (trưởng nhóm + thành viên), chuyển giao khách; nhân viên t268s2: bảng cơ hội chỉ có của mình, màn nhóm chỉ xem.
// Dữ liệu thuộc đơn vị T268 — `t268.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T268') { console.log('Cần id đơn vị T268 (chạy t268.py run trước).'); process.exit(1); }
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const enter = async (user) => {
    const ctx = await browser.newContext({ viewport: { width: 1450, height: 950 } });
    const p = await ctx.newPage();
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', 'T268@pass1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    return p;
  };
  const pick = async (p, testid, text) => {
    const inp = p.locator(`[data-testid=${testid}] input`).first();
    await inp.click(); await inp.fill(text); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  };
  try {
    // 1. Giám đốc: tạo nhóm, chuyển giao.
    const b = await enter('t268boss');
    await b.goto(E + '/#/crm/teams'); await b.reload(); await b.waitForTimeout(1500);
    await b.fill('[data-testid=team-name]', 'Nhom B');
    await pick(b, 'team-manager', 't268m');
    await b.locator('[data-testid=team-member-t268s2]').check();
    await b.locator('[data-testid=team-save]').click(); await b.waitForTimeout(1000);
    const t = sql(`select t.name || '|' || u.username || '|' || (select string_agg(x.username, ',') from crm_team_members mm join users x on x.id = mm.user_id where mm.team_id = t.id)
      from crm_teams t join users u on u.id = t.manager_id where t.company_id = ${cid} and t.name = 'Nhom B'`);
    say(t === 'Nhom B|t268m|t268s2', 'tạo nhóm: ' + t);
    await pick(b, 'tr-from', 't268s2');
    await pick(b, 'tr-to', 't268s1');
    await b.locator('[data-testid=tr-go]').click();
    await b.getByRole('button', { name: 'Chuyển giao', exact: true }).last().click(); await b.waitForTimeout(1200);
    const s1 = sql("select id from users where username = 't268s1'");
    say(sql(`select count(*) from crm_opportunities where company_id = ${cid} and stage not in ('won','lost') and owner_id = (select id from users where username = 't268s2')`) === '0'
      && sql(`select count(*) from crm_opportunities where company_id = ${cid} and owner_id = ${s1}`) !== '0', 'chuyển giao s2 → s1');
    await b.screenshot({ path: 'erp/erp-268-teams.png', fullPage: true });

    // 2. Nhân viên s2: không còn cơ hội đang mở; màn nhóm chỉ xem.
    const s = await enter('t268s2');
    await s.goto(E + '/#/crm/pipeline'); await s.reload(); await s.waitForTimeout(1500);
    await s.locator('.seg button', { hasText: 'Danh sách' }).click(); await s.waitForTimeout(800);
    const body = flat(await s.locator('.split-fill').innerText());
    say(!body.includes('O1 cua s1') && !body.includes('O2 cua s2'), 's2: không thấy cơ hội của người khác (đã chuyển giao)');
    await s.goto(E + '/#/crm/teams'); await s.waitForTimeout(1200);
    say(await s.locator('[data-testid=team-save]').count() === 0 && await s.locator('[data-testid=crm-transfer]').count() === 0, 's2: màn nhóm chỉ xem');
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
