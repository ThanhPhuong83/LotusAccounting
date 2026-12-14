// CRM — phiếu yêu cầu / khiếu nại có SLA (228) trên trình duyệt; chạy sau `python -I tests/live/t269.py run`, trước clean: node erp-269-shot.js <id đơn vị T269>.
// Nhân viên t269s1: tạo phiếu khẩn, trả lời khách (phản hồi đầu), giải quyết (nhập cách giải quyết), chấm hài lòng, đóng; quản trị: sửa chính sách SLA.
// Dữ liệu thuộc đơn vị T269 — `t269.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T269') { console.log('Cần id đơn vị T269 (chạy t269.py run trước).'); process.exit(1); }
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
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', user === 'admin' ? 'Admin@123' : 'T269@pass1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    return p;
  };
  const pick = async (p, testid, text) => {
    const inp = p.locator(`[data-testid=${testid}] input`).first();
    await inp.click(); await inp.fill(text); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  };
  try {
    // 1. Nhân viên: danh sách + KPI, tạo phiếu, xử lý tới đóng.
    const s = await enter('t269s1');
    await s.goto(E + '/#/crm/cases'); await s.reload(); await s.waitForTimeout(1500);
    say(flat(await s.locator('[data-testid=case-kpi]').innerText()).includes('Đang mở 1'), 'KPI đang mở = 1');
    say(await s.locator('[data-testid=sla-open]').count() === 0, 'nhân viên không có nút chính sách SLA');
    await s.locator('[data-testid=case-add]').click(); await s.waitForTimeout(600);
    await s.fill('[data-testid=case-subject]', 'Mat ket noi may chu');
    await pick(s, 'case-partner', 'Khach mot');
    await s.selectOption('[data-testid=case-priority]', 'urgent');
    await s.locator('[data-testid=case-save]').click(); await s.waitForTimeout(1200);
    const id = sql(`select id from crm_cases where company_id = ${cid} and subject = 'Mat ket noi may chu'`);
    say(id && sql(`select p.code || '|' || c.priority || '|' || round(extract(epoch from c.resolve_due - c.received_at) / 3600) from crm_cases c join partners p on p.id = c.partner_id where c.id = ${id}`) === 'KH01|urgent|8',
      'tạo phiếu khẩn: hạn giải quyết 8h');
    say(flat(await s.locator('[data-testid=case-sla]').innerText()).includes('Mới'), 'thanh SLA hiện trạng thái');
    await s.fill('[data-testid=case-msg]', 'Da nhan yeu cau, dang kiem tra');
    await s.locator('[data-testid=case-send]').click(); await s.waitForTimeout(1000);
    say(sql(`select status || '|' || (first_responded_at is not null)::text from crm_cases where id = ${id}`) === 'in_progress|true', 'trả lời khách → phản hồi đầu, đang xử lý');
    await s.locator('[data-testid=case-resolve]').click(); await s.waitForTimeout(1000);
    await s.locator('[data-testid=case-star-5]').click(); await s.waitForTimeout(800);
    await s.locator('[data-testid=case-close]').click(); await s.waitForTimeout(1000);
    say(sql(`select status || '|' || resolution || '|' || satisfaction from crm_cases where id = ${id}`) === 'closed|Da thay linh kien|5', 'giải quyết (cách giải quyết) → hài lòng 5 → đóng');
    const ev = flat(await s.locator('[data-testid=case-events]').innerText());
    say(ev.includes('Da nhan yeu cau') && ev.includes('Mới → Đang xử lý') && ev.includes('Da thay linh kien'), 'dòng thời gian có trao đổi + cách giải quyết');
    say(await s.locator('[data-testid=case-save]').isDisabled(), 'phiếu đã đóng không sửa được');
    await s.screenshot({ path: 'erp/erp-269-case.png', fullPage: true });

    // 2. Quản trị: sửa chính sách SLA.
    const a = await enter('admin');
    await a.goto(E + '/#/crm/cases'); await a.reload(); await a.waitForTimeout(1500);
    await a.locator('[data-testid=sla-open]').click(); await a.waitForTimeout(600);
    await a.fill('[data-testid=sla-resp-low]', '12');
    await a.fill('[data-testid=sla-res-low]', '120');
    await a.locator('[data-testid=sla-save]').click(); await a.waitForTimeout(1000);
    say(sql(`select first_response_hours || '/' || resolve_hours from crm_sla_policies where company_id = ${cid} and priority = 'low'`) === '12/120', 'quản trị sửa SLA mức thấp');
    await a.screenshot({ path: 'erp/erp-269-list.png', fullPage: true });
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
