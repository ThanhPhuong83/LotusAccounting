import { useCallback, useEffect, useRef, useState } from 'react';
import '../styles/xuong.css';
import { BAUDS, connectGauge, disconnectGauge, gaugeState, gaugeSupported, loadGaugeCfg, onGaugeState, onReading, saveGaugeCfg, type GaugeCfg } from './gauge';
import { StationError, call, enqueue, flush, getToken, loadCache, queueSize, saveCache, setToken, uuid } from './stationApi';

// ================================================================ Màn hình tại trạm ở xưởng (274): máy tính bảng cạnh máy, chữ to, nút to

type Worker = { id: number; code: string; name: string; team: string | null };
type Reason = { id: number; code: string; name: string; planned: boolean; maintenance: boolean };
type Run = { run_key: string; status: string; started_at: string; operation_id: number; order_code: string; seq: number; operation_name: string; item_code: string; item_name: string; unit: string; paused: boolean | null };
type Me = { id: number; code: string; name: string; kind: 'station' | 'board'; login_mode?: 'pin' | 'badge'; has_leaders?: boolean; company_name: string; work_center: { code: string; name: string } | null; asset: { code: string; name: string } | null; workers: Worker[];
  run: Run | null; downtime: { down_key: string; started_at: string; reason_id: number | null; reason_name: string | null } | null; reasons: Reason[]; defect_reasons: { id: number; code: string; name: string; repairable: boolean }[];
  andon: { client_id: string; kind: string; called_at: string; accepted_at: string | null }[];
  tools: { id: number; code: string; name: string; mold_life: number | null; shots: number }[]; loads: { client_id: string; item_code: string; item_name: string; lot_no: string; issued: boolean }[];
  machine: { state: 'run' | 'stop' | null; online: boolean; error: string | null; qty_run: number | null } | null; unexplained: { down_key: string; started_at: string; ended_at: string; source: string }[];
  sampling?: Sampling | null };
/** Đo kiểm tại trạm (285): lúc đo của công đoạn, chỉ tiêu, đến hạn, còn chặn kết thúc không. */
type Sampling = { plan_code: string; plan_name: string; first: boolean; minutes: number | null; at_finish: boolean; first_ok: boolean; finish_done: boolean; next_due: string | null; finish_block: string | null;
  criteria: { seq: number; name: string; kind: 'check' | 'measure'; unit: string | null; min_value: number | null; max_value: number | null; method: string | null; subgroup_size: number }[];
  samples: { sample_no: string; kind: string; at: string; passed: boolean }[];
  /** Theo số sản phẩm (300): mỗi N cái; số máy đếm trong lượt (null = trạm chưa nối máy); đếm đến bao nhiêu thì đến hạn. Sau thay dao: lần thay gần nhất, đã đo đạt chưa. */
  every_qty?: number | null; run_count?: number | null; next_qty?: number | null; tool_change?: boolean; last_tool_change?: { at: string; tool: string; reason: string } | null; tool_ok?: boolean };
const SKIND: Record<string, string> = { first: 'Sản phẩm đầu', periodic: 'Định kỳ', finish: 'Khi kết thúc', adhoc: 'Đo thêm', count: 'Theo số sản phẩm', tool: 'Sau thay dao' };
const qtyDue = (s: Sampling) => s.run_count != null && s.next_qty != null && Number(s.run_count) >= Number(s.next_qty);
/** Lúc đo nên chọn sẵn: sản phẩm đầu chưa đạt → sau thay dao chưa đo → đến hạn theo số → đến hạn định kỳ → khi kết thúc. */
const pickKind = (s: Sampling, now: number) => s.first && !s.first_ok ? 'first' : s.tool_change && s.tool_ok === false ? 'tool' : s.every_qty != null && qtyDue(s) ? 'count'
  : s.next_due != null && now >= new Date(s.next_due).getTime() ? 'periodic' : s.at_finish && !s.finish_done ? 'finish' : 'adhoc';
const TC_REASON: [string, string][] = [['wear', 'Mòn'], ['break', 'Gãy, mẻ'], ['planned', 'Định kỳ'], ['other', 'Khác']];
type Job = { operation_id: number; order_code: string; priority: number; due_date: string | null; seq: number; operation_name: string; item_code: string; item_name: string; unit: string; planned: number; good: number; scrap: number;
  pending_rework: number; available: number | null; qc_required: boolean; issued: boolean; planned_start?: string | null; planned_end?: string | null; shift_spill?: boolean };
type Floor = { now: string; stations: { id: number; code: string; name: string; work_center_code: string; state: string; workers: Worker[]; order_code: string | null; seq: number | null; operation_name: string | null; item_code: string | null;
  good_today: number; andon_open: number; down_reason: string | null; down_started: string | null; run_started: string | null; machine_state: string | null; machine_online: boolean | null; machine_qty_today: number | null;
    shift_code: string | null; shift_target: number | null; shift_good: number | null }[];
  andon: { id: number; kind: string; station_code: string; called_at: string; accepted_at: string | null; wait_minutes: number; note: string | null }[] };

const KIND: Record<string, string> = { material: 'Vật tư', quality: 'Chất lượng', maintenance: 'Bảo trì', leader: 'Tổ trưởng' };
const n = (v: number | null | undefined) => Number(v ?? 0).toLocaleString('vi-VN', { maximumFractionDigits: 3 });
const hm = (iso: string) => new Date(iso).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' });
const dmy = (iso: string) => { const d = new Date(iso); return `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}`; };
function since(iso: string, now: number) { const m = Math.max(0, Math.floor((now - new Date(iso).getTime()) / 60000)); return m >= 60 ? `${Math.floor(m / 60)} giờ ${m % 60} phút` : `${m} phút`; }

export function StationApp() {
  const [token, setTok] = useState(() => {
    const m = /[?&]t=([^&]+)/.exec(window.location.hash);
    if (m) { setToken(decodeURIComponent(m[1])); window.history.replaceState(null, '', '/#/xuong'); }
    return getToken();
  });
  if (!token) return <Setup onDone={(t) => { setToken(t); setTok(t); }} />;
  return <Station onReset={() => { setToken(null); setTok(null); }} />;
}

function Setup({ onDone }: { onDone: (t: string) => void }) {
  const [t, setT] = useState('');
  const [err, setErr] = useState('');
  async function go() {
    setToken(t);
    try { await call('/me'); onDone(t); } catch (e) { setToken(null); setErr((e as Error).message); }
  }
  return (
    <div className="xg xg-setup">
      <h1>Gắn trạm</h1>
      <p>Nhập mã trạm do quản trị cấp ở Điều hành xưởng, thẻ Trạm. Mỗi máy tính bảng gắn một lần.</p>
      <input className="xg-input" value={t} onChange={(e) => setT(e.target.value)} placeholder="Mã trạm" data-testid="xg-token" autoFocus />
      {err && <div className="xg-err">{err}</div>}
      <button className="xg-btn xg-primary" disabled={!t.trim()} onClick={() => void go()} data-testid="xg-token-save">Gắn trạm</button>
    </div>
  );
}

function Station({ onReset }: { onReset: () => void }) {
  const [me, setMe] = useState<Me | null>(() => loadCache<Me>('me'));
  const [jobs, setJobs] = useState<Job[]>(() => loadCache<Job[]>('jobs') ?? []);
  const [online, setOnline] = useState(true);
  const [pending, setPending] = useState(queueSize());
  const [msg, setMsg] = useState<{ text: string; bad?: boolean } | null>(null);
  const [now, setNow] = useState(Date.now());
  const [dlg, setDlg] = useState<'login' | 'finish' | 'down' | 'andon' | 'scan' | 'mount' | 'load' | 'explain' | 'sample' | 'leader' | 'toolchange' | null>(null);
  const [sampleKind, setSampleKind] = useState<string | null>(null);
  const busy = useRef(false);
  const [lotPick, setLotPick] = useState<{ code: string; items: { item_id: number; item_code: string; item_name: string; issued: boolean }[] } | null>(null);
  async function loadLot(code: string, itemId: number) {
    if (!me?.run) return;
    try {
      const r = await call<{ item_code: string; issued: boolean }>(`/runs/${me.run.run_key}/loads`, { client_id: uuid(), code, item_id: itemId, quantity: null, at: new Date().toISOString() });
      say(r.issued ? `Đã ghi ${r.item_code} lô ${code}.` : `Đã ghi ${r.item_code} lô ${code}. Lô này chưa xuất kho cho lệnh, báo thủ kho.`, !r.issued); void refresh();
    } catch (e) { say((e as Error).message, true); }
  }

  const say = (text: string, bad = false) => { setMsg({ text, bad }); window.setTimeout(() => setMsg(null), bad ? 8000 : 3000); };
  const refresh = useCallback(async () => {
    if (busy.current) return;
    busy.current = true;
    try {
      const { errors: errs, notices } = await flush();
      errs.forEach((e) => say(e, true));
      notices.forEach((n) => say(n, true));
      setPending(queueSize());
      if (queueSize() > 0) { setOnline(false); return; }
      const m = await call<Me>('/me');
      setMe(m); saveCache('me', m);
      if (m.kind === 'station') { const j = await call<Job[]>('/jobs'); setJobs(j); saveCache('jobs', j); }
      setOnline(true);
    } catch (e) {
      const err = e as StationError;
      if (err.status === 401 || err.status === 403) { say(err.message, true); if (err.status === 401) onReset(); }
      setOnline(false);
    } finally { busy.current = false; }
  }, [onReset]);
  useEffect(() => { void refresh(); const a = window.setInterval(() => void refresh(), 15000); const b = window.setInterval(() => setNow(Date.now()), 1000); return () => { clearInterval(a); clearInterval(b); }; }, [refresh]);

  /** Ghi một thao tác: đổi màn hình ngay, gửi qua hàng đợi. */
  function act(path: string, body: unknown, label: string, local: (m: Me) => Me) {
    enqueue(path, body, label);
    setMe((m) => { const x = m ? local(m) : m; if (x) saveCache('me', x); return x; });
    setPending(queueSize());
    void refresh();
  }

  if (!me) return <div className="xg xg-setup"><h1>Đang kết nối…</h1>{!online && <p>Chưa kết nối được máy chủ. Kiểm tra mạng.</p>}<button className="xg-btn" onClick={onReset}>Gắn lại mã trạm</button></div>;
  if (me.kind === 'board') return <Board me={me} onReset={onReset} />;
  const run = me.run;
  const down = me.downtime;
  const iso = () => new Date().toISOString();
  const start = (j: Job) => {
    if (me.workers.length === 0) return say('Đăng nhập trước khi bắt đầu.', true);
    const key = uuid();
    act('/runs', { client_id: key, operation_id: j.operation_id, at: iso() }, `Bắt đầu ${j.order_code} công đoạn ${j.seq}`, (m) => ({ ...m, run: { run_key: key, status: 'running', started_at: iso(), operation_id: j.operation_id, order_code: j.order_code, seq: j.seq,
      operation_name: j.operation_name, item_code: j.item_code, item_name: j.item_name, unit: j.unit, paused: false } }));
  };
  return (
    <div className="xg">
      <header className="xg-head">
        <div><b>{me.name}</b> <span className="xg-muted">{me.work_center?.code}{me.asset ? ` · ${me.asset.code}` : ''} · {me.company_name}</span></div>
        <div className="xg-workers" data-testid="xg-workers">
          {me.workers.map((w) => <button key={w.id} className="xg-chip" title="Đăng xuất" onClick={() => void call('/logout', { worker_id: w.id }).then(refresh, (e) => say((e as Error).message, true))}>{w.name} ✕</button>)}
          <button className="xg-btn xg-sm" onClick={() => setDlg('login')} data-testid="xg-login">+ Đăng nhập</button>
        </div>
        <div className="xg-right"><span className={online ? 'xg-on' : 'xg-off'} data-testid="xg-online">{online ? 'Đã kết nối' : 'Mất mạng'}</span>{pending > 0 && <span className="xg-off"> · chờ gửi {pending}</span>}
          <span className="xg-clock">{new Date(now).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit' })}</span></div>
      </header>
      {msg && <div className={msg.bad ? 'xg-toast xg-bad' : 'xg-toast'} data-testid="xg-msg">{msg.text}</div>}
      <div className="xg-toolbar" data-testid="xg-tools">
        <span className="xg-muted">Khuôn:</span>
        {(me.tools ?? []).map((t) => <button key={t.id} className={'xg-chip xg-chip-light' + (t.mold_life && t.shots >= t.mold_life ? ' xg-chip-bad' : '')} title="Tháo khuôn"
          onClick={() => act(`/tools/${encodeURIComponent(t.code)}/remove`, { client_id: uuid(), at: iso() }, `Tháo khuôn ${t.code}`, (m) => ({ ...m, tools: m.tools.filter((x) => x.id !== t.id) }))}>{t.code} ✕</button>)}
        {(me.tools ?? []).length === 0 && <span className="xg-muted">chưa lắp</span>}
        <button className="xg-btn xg-sm" onClick={() => setDlg('mount')} data-testid="xg-mount">+ Lắp khuôn</button>
        <button className="xg-btn xg-sm" onClick={() => setDlg('toolchange')} data-testid="xg-toolchange">Thay dao</button>
        {me.machine && <span className="grow" style={{ flex: 1 }} />}
        {me.machine && <span className={'xg-mstate ' + (!me.machine.online ? 'xg-m-off' : me.machine.state === 'run' ? 'xg-m-run' : 'xg-m-stop')} data-testid="xg-machine" title={me.machine.error ?? ''}>
          Máy: {!me.machine.online ? 'mất tín hiệu' : me.machine.state === 'run' ? 'đang chạy' : 'đang dừng'}{run && me.machine.qty_run != null ? ` · đếm ${n(me.machine.qty_run)}` : ''}</span>}
      </div>
      {(me.unexplained ?? []).length > 0 && !down && <button className="xg-explain" onClick={() => setDlg('explain')} data-testid="xg-explain">Máy đã dừng {me.unexplained.length} lần chưa ghi lý do. Bấm để chọn lý do.</button>}
      <main className="xg-main">
        {down ? (
          <section className="xg-panel xg-down" data-testid="xg-down">
            <h2>Máy đang dừng · {since(down.started_at, now)}</h2>
            <p>Từ {hm(down.started_at)}. {down.reason_name ? `Lý do: ${down.reason_name}` : 'Chọn lý do rồi bấm Chạy lại.'}</p>
            <div className="xg-grid">{me.reasons.map((r) => <button key={r.id} className={'xg-btn' + (down.reason_id === r.id ? ' xg-primary' : '')}
              onClick={() => setMe((m) => (m && m.downtime ? { ...m, downtime: { ...m.downtime, reason_id: r.id, reason_name: r.name } } : m))}>{r.name}</button>)}</div>
            <button className="xg-btn xg-go xg-big" disabled={!down.reason_id} data-testid="xg-up"
              onClick={() => act(`/downtimes/${down.down_key}/end`, { client_id: uuid(), at: iso(), reason_id: down.reason_id }, 'Chạy lại máy', (m) => ({ ...m, downtime: null }))}>Chạy lại</button>
          </section>
        ) : run ? (
          <section className="xg-panel" data-testid="xg-run">
            <div className="xg-muted">Đang làm · lệnh {run.order_code}</div>
            <h2>{run.item_code} {run.item_name}</h2>
            <h3>Công đoạn {run.seq}: {run.operation_name}</h3>
            <div className="xg-timer">{run.paused ? 'Tạm dừng' : since(run.started_at, now)}</div>
            <div className="xg-row">
              {run.paused
                ? <button className="xg-btn xg-go xg-big" data-testid="xg-resume" onClick={() => act(`/runs/${run.run_key}/resume`, { client_id: uuid(), at: iso() }, 'Tiếp tục', (m) => ({ ...m, run: m.run && { ...m.run, paused: false, status: 'running' } }))}>Tiếp tục</button>
                : <button className="xg-btn xg-big" data-testid="xg-pause" onClick={() => act(`/runs/${run.run_key}/pause`, { client_id: uuid(), at: iso() }, 'Tạm dừng', (m) => ({ ...m, run: m.run && { ...m.run, paused: true, status: 'paused' } }))}>Tạm dừng</button>}
              <button className="xg-btn xg-primary xg-big" data-testid="xg-finish" onClick={() => {
                const b = me.sampling?.finish_block;
                if (b) { const sm = me.sampling!; say(b, true); setSampleKind(sm.first && !sm.first_ok ? 'first' : sm.tool_change && sm.tool_ok === false ? 'tool' : 'finish'); setDlg('sample'); } else setDlg('finish');
              }}>Kết thúc, báo số</button>
              {me.sampling && <button className="xg-btn xg-big" onClick={() => { setSampleKind(null); setDlg('sample'); }} data-testid="xg-sample">Đo kiểm</button>}
              <button className="xg-btn xg-big" onClick={() => setDlg('load')} data-testid="xg-load">Nạp vật tư</button>
            </div>
            {me.sampling && <SampleStrip s={me.sampling} now={now} />}
            {(me.loads ?? []).length > 0 && <div className="xg-muted" data-testid="xg-loads">Vật tư đã nạp: {me.loads.map((l) => `${l.item_code} lô ${l.lot_no}${l.issued ? '' : ' (chưa xuất cho lệnh)'}`).join(' · ')}</div>}
          </section>
        ) : (
          <section data-testid="xg-jobs">
            <div className="xg-row"><h2 style={{ margin: 0 }}>Việc của trạm</h2><span className="grow" /><button className="xg-btn" onClick={() => setDlg('scan')} data-testid="xg-scan">Quét phiếu</button></div>
            {jobs.length === 0 && <p className="xg-muted">Không có việc. Hỏi tổ trưởng hoặc quét phiếu công đoạn.</p>}
            <div className="xg-jobs">{jobs.map((j) => (
              <button key={j.operation_id} className="xg-job" onClick={() => start(j)} data-testid={`xg-job-${j.seq}`}>
                <div className="xg-job-top"><b>{j.order_code}</b>{j.priority <= 2 && <span className="xg-tag">Gấp</span>}{j.qc_required && <span className="xg-tag">Phải kiểm</span>}{!j.issued && <span className="xg-tag xg-warn">Chưa xuất vật tư</span>}</div>
                <div className="xg-job-name">{j.item_code} · CĐ {j.seq} {j.operation_name}</div>
                {j.planned_start && <div className={'xg-plan' + (j.shift_spill ? ' xg-plan-late' : '')} data-testid={`xg-plan-${j.seq}`}>Dự kiến {dmy(j.planned_start)} {hm(j.planned_start)}–{j.planned_end ? `${dmy(j.planned_end) !== dmy(j.planned_start) ? `${dmy(j.planned_end)} ` : ''}${hm(j.planned_end)}` : ''}{j.shift_spill ? ' · không vừa ca' : ''}</div>}
                <div className="xg-muted">Đã đạt {n(j.good)} / {n(j.planned)} {j.unit}{j.available != null ? ` · sẵn sàng ${n(j.available)}` : ''}{Number(j.pending_rework) > 0 ? ` · chờ làm lại ${n(j.pending_rework)}` : ''}</div>
              </button>))}</div>
          </section>
        )}
      </main>
      <footer className="xg-foot">
        <button className="xg-btn xg-stop xg-big" disabled={!!down} onClick={() => setDlg('down')} data-testid="xg-stop">Dừng máy</button>
        <button className="xg-btn xg-big" onClick={() => setDlg('andon')} data-testid="xg-andon">Gọi hỗ trợ{me.andon.length ? ` (${me.andon.length})` : ''}</button>
        {me.has_leaders && <><span className="grow" style={{ flex: 1 }} /><button className="xg-btn xg-big" disabled={!online} onClick={() => setDlg('leader')} data-testid="xg-leader">Tổ trưởng duyệt</button></>}
      </footer>
      {dlg === 'leader' && <LeaderDialog onClose={() => setDlg(null)} />}
      {dlg === 'toolchange' && <ToolChangeDialog me={me} onClose={() => setDlg(null)} onDone={(text, bad, measure) => {
        setDlg(null); say(text, bad);
        if (measure && run && me.sampling) { setSampleKind('tool'); setDlg('sample'); }
        void refresh(); }} />}
      {dlg === 'login' && me.login_mode === 'badge' && <ScanDialog title="Quét thẻ nhân viên" hint="Đưa thẻ vào máy đọc, hoặc quét mã trên thẻ" ok="Vào" onClose={() => setDlg(null)} onCode={async (code) => {
        try { const r = await call<{ name: string }>('/login', { code: null, pin: null, badge: code }); setDlg(null); say(`Chào ${r.name}.`); void refresh(); } catch (e) { say((e as Error).message, true); } }} />}
      {dlg === 'login' && me.login_mode !== 'badge' && <LoginDialog onClose={() => setDlg(null)} onDone={(name) => { setDlg(null); say(`Chào ${name}.`); void refresh(); }} />}
      {dlg === 'finish' && run && <FinishDialog run={run} me={me} onClose={() => setDlg(null)} onDone={(b) => { setDlg(null); act(`/runs/${run.run_key}/finish`, { client_id: uuid(), at: iso(), ...b }, `Kết thúc ${run.order_code}`, (m) => ({ ...m, run: null })); say('Đã ghi số.'); }} />}
      {dlg === 'sample' && run && me.sampling && <SampleDialog run={run} me={me} s={me.sampling} initial={sampleKind} now={now} onClose={() => setDlg(null)}
        onDone={(text, bad) => { setDlg(null); say(text, bad); void refresh(); }} />}
      {dlg === 'down' && <Pick title="Dừng máy vì" items={me.reasons.map((r) => ({ key: String(r.id), label: r.name }))} extra="Chưa rõ, chọn sau" onClose={() => setDlg(null)}
        onPick={(k) => { setDlg(null); const key = uuid(); const r = me.reasons.find((x) => String(x.id) === k);
          act('/downtimes', { client_id: key, at: iso(), reason_id: r?.id ?? null }, 'Dừng máy', (m) => ({ ...m, downtime: { down_key: key, started_at: iso(), reason_id: r?.id ?? null, reason_name: r?.name ?? null }, run: m.run && { ...m.run, paused: true } })); }} />}
      {dlg === 'andon' && <Pick title="Gọi hỗ trợ" items={Object.entries(KIND).map(([k, v]) => ({ key: k, label: v }))} onClose={() => setDlg(null)}
        onPick={(k) => { setDlg(null); const id = uuid(); act('/andon', { client_id: id, kind: k, note: null }, `Gọi ${KIND[k]}`, (m) => ({ ...m, andon: [...m.andon, { client_id: id, kind: k, called_at: iso(), accepted_at: null }] })); say(`Đã gọi ${KIND[k].toLowerCase()}.`); }}
        footer={me.andon.length > 0 ? <div className="xg-muted">Đang chờ: {me.andon.map((a) => `${KIND[a.kind]} ${since(a.called_at, now)}${a.accepted_at ? ' (đã nhận)' : ''}`).join(' · ')}</div> : null} />}
      {dlg === 'explain' && me.unexplained[0] && <Pick title={`Máy dừng ${hm(me.unexplained[0].started_at)}–${hm(me.unexplained[0].ended_at)} vì`} items={me.reasons.map((r) => ({ key: String(r.id), label: r.name }))} onClose={() => setDlg(null)}
        onPick={(k) => { const d = me.unexplained[0]; setDlg(null); act(`/downtimes/${d.down_key}/reason`, { client_id: uuid(), at: null, reason_id: Number(k), note: null }, 'Ghi lý do dừng máy', (m) => ({ ...m, unexplained: m.unexplained.filter((x) => x.down_key !== d.down_key) })); }} />}
      {dlg === 'mount' && <ScanDialog title="Lắp khuôn" hint="Quét mã trên khuôn (KH:…) hoặc gõ mã khuôn" ok="Lắp khuôn" onClose={() => setDlg(null)} onCode={async (code) => {
        try { const r = await call<{ code: string; over_life: boolean }>('/tools/mount', { client_id: uuid(), code, at: iso() }); setDlg(null); say(r.over_life ? `Đã lắp ${r.code}. Khuôn đã quá tuổi thọ, báo tổ trưởng.` : `Đã lắp khuôn ${r.code}.`, r.over_life); void refresh(); }
        catch (e) { say((e as Error).message, true); } }} />}
      {dlg === 'load' && run && <ScanDialog title="Nạp vật tư" hint="Quét số lô trên nhãn vật tư" ok="Ghi lô" onClose={() => setDlg(null)} onCode={async (code) => {
        try {
          const c = await call<{ item_id: number; item_code: string; item_name: string; issued: boolean }[]>(`/runs/${run.run_key}/lots?code=${encodeURIComponent(code)}`);
          if (c.length === 0) return say(`Không tìm thấy lô ${code} của mặt hàng theo dõi lô.`, true);
          const issued = c.filter((x) => x.issued);
          if (issued.length !== 1 && c.length > 1) { setDlg(null); setLotPick({ code, items: c }); return; }
          setDlg(null); await loadLot(code, (issued[0] ?? c[0]).item_id);
        } catch (e) { say((e as Error).message, true); } }} />}
      {lotPick && <Pick title={`Lô ${lotPick.code} của mặt hàng nào?`} items={lotPick.items.map((x) => ({ key: String(x.item_id), label: `${x.item_code} ${x.item_name}${x.issued ? ' (đã xuất cho lệnh)' : ''}` }))}
        onClose={() => setLotPick(null)} onPick={(k) => { const p = lotPick; setLotPick(null); void loadLot(p.code, Number(k)); }} />}
      {dlg === 'scan' && <ScanDialog onClose={() => setDlg(null)} onCode={async (code) => {
        try { const r = await call<{ operation_id: number }>('/scan', { code }); setDlg(null); const j = jobs.find((x) => x.operation_id === r.operation_id); if (j) start(j); else say('Công đoạn đã xong hoặc chưa đến lượt.', true); }
        catch (e) { say((e as Error).message, true); } }} />}
    </div>
  );
}

/** Dải trạng thái đo của lượt đang làm: sản phẩm đầu, hạn đo định kỳ, đo khi kết thúc, các lần đo gần đây. */
function SampleStrip({ s, now }: { s: Sampling; now: number }) {
  const due = s.next_due ? new Date(s.next_due).getTime() : null;
  const late = due != null && now >= due;
  return (
    <div className="xg-sample" data-testid="xg-sampling">
      <b>Đo kiểm ({s.plan_code}):</b>
      {s.first && <span className={'xg-tag' + (s.first_ok ? '' : ' xg-warn')}>Sản phẩm đầu: {s.first_ok ? 'đạt' : s.samples.some((x) => x.kind === 'first') ? 'chưa đạt — đo lại' : 'chưa đo'}</span>}
      {s.minutes != null && due != null && <span className={'xg-tag' + (late ? ' xg-warn' : '')} data-testid="xg-due">{late ? `Đến hạn đo định kỳ (quá ${since(s.next_due!, now)})` : `Đo định kỳ lúc ${hm(s.next_due!)}`}</span>}
      {s.every_qty != null && (s.run_count == null
        ? <span className="xg-tag" data-testid="xg-due-qty">Đo mỗi {n(s.every_qty)} SP: trạm chưa nối máy đếm</span>
        : <span className={'xg-tag' + (qtyDue(s) ? ' xg-warn' : '')} data-testid="xg-due-qty">{qtyDue(s) ? `Đến hạn đo theo số sản phẩm (đếm ${n(s.run_count)} / ${n(s.next_qty!)})` : `Đo khi đếm đến ${n(s.next_qty!)} (đang ${n(s.run_count)})`}</span>)}
      {s.tool_change && s.last_tool_change && <span className={'xg-tag' + (s.tool_ok ? '' : ' xg-warn')} data-testid="xg-tool-state">Thay dao {hm(s.last_tool_change.at)} ({s.last_tool_change.tool}): {s.tool_ok ? 'đã đo đạt' : 'chưa đo đạt'}</span>}
      {s.at_finish && <span className={'xg-tag' + (s.finish_done ? '' : ' xg-warn')}>Đo khi kết thúc: {s.finish_done ? 'đã đo' : 'chưa đo'}</span>}
      {s.samples.slice(0, 3).map((x) => <span key={x.sample_no} className="xg-muted">{hm(x.at)} {SKIND[x.kind]} {x.passed ? '✓' : '✗'}</span>)}
    </div>
  );
}

/** Nhập số đo: chọn lúc đo, người đo (khi trạm có nhiều người), từng giá trị của chỉ tiêu định lượng, đạt / không cho chỉ tiêu định tính. */
function SampleDialog({ run, me, s, initial, now, onClose, onDone }: { run: Run; me: Me; s: Sampling; initial: string | null; now: number; onClose: () => void; onDone: (text: string, bad: boolean) => void }) {
  const kinds = [...(s.first ? ['first'] : []), ...(s.minutes != null ? ['periodic'] : []), ...(s.every_qty != null ? ['count'] : []), ...(s.tool_change ? ['tool'] : []), ...(s.at_finish ? ['finish'] : []), 'adhoc'];
  const [kind, setKind] = useState(initial ?? pickKind(s, now));
  const [worker, setWorker] = useState<number | null>(me.workers.length === 1 ? me.workers[0].id : null);
  const [vals, setVals] = useState<Record<number, string[]>>(() => Object.fromEntries(s.criteria.filter((c) => c.kind === 'measure').map((c) => [c.seq, Array.from({ length: c.subgroup_size }, () => '')])));
  const [checks, setChecks] = useState<Record<number, boolean | null>>({});
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  // Thước điện tử: các ô đo theo thứ tự; số thước gửi vào ô đang chọn (nếu trống) hoặc ô trống kế tiếp, rồi sang ô trống sau.
  const cells = s.criteria.filter((c) => c.kind === 'measure').flatMap((c) => Array.from({ length: c.subgroup_size }, (_, k) => `${c.seq}-${k}`));
  const refs = useRef<Record<string, HTMLInputElement | null>>({});
  const valsRef = useRef(vals);
  valsRef.current = vals;
  const focused = useRef<string | null>(null);
  const [gauge, setGauge] = useState(gaugeState());
  const [gaugeMsg, setGaugeMsg] = useState('');
  const [gaugeCfg, setGaugeCfg] = useState(false);
  const coarse = typeof matchMedia !== 'undefined' && matchMedia('(pointer: coarse)').matches;
  useEffect(() => onGaugeState(() => setGauge(gaugeState())), []);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { if (cells.length && gaugeSupported()) void connectGauge(false); }, []); // nối lại cổng đã cho phép trên máy này
  useEffect(() => onReading((v, raw) => {
    if (v == null) { setGaugeMsg(`Không đọc được số từ thước: "${raw.slice(0, 40)}"`); return; }
    const cur = valsRef.current;
    const f = focused.current; const fi = f ? cells.indexOf(f) : -1;
    const target = f && fi >= 0 && cellText(cur, f).trim() === '' ? f : firstEmpty(cur, cells, fi + 1) ?? firstEmpty(cur, cells, 0);
    if (!target) { setGaugeMsg(`Đã đủ số đo — số ${decText(v)} chưa ghi vào ô nào. Xoá ô cần đo lại rồi gửi lại.`); return; }
    const [a, b] = target.split('-').map(Number);
    const next = { ...cur, [a]: cur[a].map((y, j) => (j === b ? decText(v) : y)) };
    valsRef.current = next; setVals(next); setGaugeMsg('');
    const go = firstEmpty(next, cells, cells.indexOf(target) + 1) ?? firstEmpty(next, cells, 0);
    if (go) refs.current[go]?.focus();
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }), []);
  const num = (t: string) => (t.trim() === '' ? null : Number(t.replace(',', '.')));
  const out = (c: Sampling['criteria'][number], v: number | null) => v != null && ((c.min_value != null && v < Number(c.min_value)) || (c.max_value != null && v > Number(c.max_value)));
  const ready = worker != null && s.criteria.every((c) => (c.kind === 'measure' ? (vals[c.seq] ?? []).every((t) => num(t) != null && !Number.isNaN(num(t))) : checks[c.seq] != null));
  async function save() {
    setBusy(true); setErr('');
    const body = { client_id: uuid(), at: new Date().toISOString(), kind, worker_id: worker, note: null,
      results: s.criteria.map((c) => c.kind === 'measure'
        ? (c.subgroup_size > 1 ? { seq: c.seq, measured: null, passed: null, note: null, values: vals[c.seq].map((t) => num(t)) } : { seq: c.seq, measured: num(vals[c.seq][0]), passed: null, note: null, values: null })
        : { seq: c.seq, measured: null, passed: checks[c.seq], note: null, values: null }) };
    try {
      const r = await call<{ sample_no: string; passed: boolean; failed: string[]; spc_signals: { message: string }[] }>(`/runs/${run.run_key}/samples`, body);
      const sig = r.spc_signals.length ? ` Bất thường: ${r.spc_signals.map((x) => x.message).join(' | ')} — báo tổ trưởng, kiểm tra máy.` : '';
      onDone(r.passed ? `Phiếu đo ${r.sample_no}: đạt.${sig}` : `Phiếu đo ${r.sample_no}: KHÔNG ĐẠT (${r.failed.join(', ')}). Chỉnh máy rồi đo lại.${sig}`, !r.passed || r.spc_signals.length > 0);
    } catch (e) {
      const x = e as StationError;
      if (x.status === 0) { enqueue(`/runs/${run.run_key}/samples`, body, `Phiếu đo ${SKIND[kind]}`); onDone('Mất mạng: đã giữ phiếu đo, sẽ gửi khi có mạng.', true); }
      else setErr(x.message);
    } finally { setBusy(false); }
  }
  return (
    <Modal title={`Đo kiểm · ${run.item_code} · CĐ ${run.seq}`} onClose={onClose}>
      <div className="xg-grid" data-testid="xg-sample-kind">{kinds.map((k) => <button key={k} className={'xg-btn' + (kind === k ? ' xg-primary' : '')} onClick={() => setKind(k)}>{SKIND[k]}</button>)}</div>
      {me.workers.length > 1 && <><div className="xg-muted">Người đo</div><div className="xg-grid">{me.workers.map((w) => <button key={w.id} className={'xg-btn' + (worker === w.id ? ' xg-primary' : '')} onClick={() => setWorker(w.id)}>{w.name}</button>)}</div></>}
      {cells.length > 0 && <div className="xg-gauge" data-testid="xg-gauge">
        {gaugeSupported() ? <>
          <span className={gauge.state === 'on' ? 'xg-tag' : gauge.state === 'error' ? 'xg-tag xg-warn' : 'xg-muted'} data-testid="xg-gauge-state">{gauge.state === 'on'
            ? 'Thước đã nối: bấm nút gửi trên thước — số vào ô đang chọn rồi sang ô kế.'
            : gauge.state === 'error' ? gauge.error : 'Thước kiểu bàn phím: chọn ô, bấm nút gửi trên thước. Thước cổng COM: bấm Nối thước.'}</span>
          {gauge.state === 'on'
            ? <button className="xg-btn xg-sm" onClick={() => void disconnectGauge()} data-testid="xg-gauge-off">Ngắt thước</button>
            : <button className="xg-btn xg-sm" onClick={() => void connectGauge(true)} data-testid="xg-gauge-on">Nối thước</button>}
          <button className="xg-btn xg-sm" onClick={() => setGaugeCfg(!gaugeCfg)} data-testid="xg-gauge-cfg">Cài cổng</button>
        </> : <span className="xg-muted">Thước kiểu bàn phím (USB): chọn ô rồi bấm nút gửi trên thước — số vào ô, tự sang ô kế.</span>}
        {gaugeCfg && <GaugeSettings on={gauge.state === 'on'} />}
        {gaugeMsg && <div className="xg-err" data-testid="xg-gauge-msg">{gaugeMsg}</div>}
      </div>}
      {s.criteria.map((c) => (
        <div key={c.seq} className="xg-crit" data-testid={`xg-crit-${c.seq}`}>
          <div><b>{c.name}</b> <span className="xg-muted">{c.kind === 'measure'
            ? `${c.min_value != null ? Number(c.min_value).toLocaleString('vi-VN') : ''} – ${c.max_value != null ? Number(c.max_value).toLocaleString('vi-VN') : ''} ${c.unit ?? ''}${c.subgroup_size > 1 ? ` · đo ${c.subgroup_size} sản phẩm` : ''}`
            : 'đạt / không đạt'}{c.method ? ` · ${c.method}` : ''}</span></div>
          {c.kind === 'measure'
            ? <div className="xg-row xg-wrap">{vals[c.seq].map((t, k) => <input key={k} className={'xg-input xg-num' + (out(c, num(t)) ? ' xg-out' : '')} inputMode="decimal" value={t} placeholder={c.subgroup_size > 1 ? `SP ${k + 1}` : 'Giá trị đo'}
                ref={(el) => { refs.current[`${c.seq}-${k}`] = el; }} autoFocus={!coarse && `${c.seq}-${k}` === cells[0]} onFocus={() => { focused.current = `${c.seq}-${k}`; }}
                onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); const nx = cells[cells.indexOf(`${c.seq}-${k}`) + 1]; if (nx) refs.current[nx]?.focus(); else e.currentTarget.blur(); } }}
                onChange={(e) => setVals({ ...vals, [c.seq]: vals[c.seq].map((y, j) => (j === k ? e.target.value : y)) })} data-testid={`xg-val-${c.seq}-${k}`} />)}</div>
            : <div className="xg-row"><button className={'xg-btn xg-big' + (checks[c.seq] === true ? ' xg-go' : '')} onClick={() => setChecks({ ...checks, [c.seq]: true })} data-testid={`xg-ok-${c.seq}`}>Đạt</button>
                <button className={'xg-btn xg-big' + (checks[c.seq] === false ? ' xg-stop' : '')} onClick={() => setChecks({ ...checks, [c.seq]: false })} data-testid={`xg-ng-${c.seq}`}>Không đạt</button></div>}
        </div>
      ))}
      {err && <div className="xg-err" data-testid="xg-sample-err">{err}</div>}
      <button className="xg-btn xg-primary xg-big" disabled={!ready || busy} onClick={() => void save()} data-testid="xg-sample-ok">Ghi phiếu đo</button>
    </Modal>
  );
}

const cellText = (v: Record<number, string[]>, key: string) => { const [a, b] = key.split('-').map(Number); return v[a]?.[b] ?? ''; };
const firstEmpty = (v: Record<number, string[]>, cells: string[], from: number) => cells.slice(Math.max(0, from)).find((k) => cellText(v, k).trim() === '') ?? null;
const decText = (v: number) => String(v).replace('.', ',');

/** Thông số cổng nối thước (theo tài liệu thước / bộ chuyển), nhớ trên máy; đang nối thì nối lại theo thông số mới. */
function GaugeSettings({ on }: { on: boolean }) {
  const [c, setC] = useState<GaugeCfg>(loadGaugeCfg());
  const set = async (x: GaugeCfg) => { setC(x); saveGaugeCfg(x); if (on) { await disconnectGauge(); await connectGauge(false); } };
  const sel = (label: string, value: string | number, opts: [string | number, string][], f: (v: string) => GaugeCfg, id: string) => (
    <label className="xg-muted">{label} <select className="xg-input xg-sel" value={value} onChange={(e) => void set(f(e.target.value))} data-testid={id}>
      {opts.map(([v, t]) => <option key={v} value={v}>{t}</option>)}</select></label>);
  return (
    <div className="xg-row xg-wrap" data-testid="xg-gauge-settings">
      {sel('Tốc độ', c.baud, BAUDS.map((b) => [b, String(b)]), (v) => ({ ...c, baud: Number(v) }), 'xg-gauge-baud')}
      {sel('Bit dữ liệu', c.dataBits, [[8, '8'], [7, '7']], (v) => ({ ...c, dataBits: Number(v) as 7 | 8 }), 'xg-gauge-bits')}
      {sel('Chẵn lẻ', c.parity, [['none', 'Không'], ['even', 'Chẵn'], ['odd', 'Lẻ']], (v) => ({ ...c, parity: v as GaugeCfg['parity'] }), 'xg-gauge-parity')}
      {sel('Bit dừng', c.stopBits, [[1, '1'], [2, '2']], (v) => ({ ...c, stopBits: Number(v) as 1 | 2 }), 'xg-gauge-stop')}
    </div>
  );
}

/** Thay dao (300): dao / dụng cụ đã thay (gợi ý các tên đã dùng trên máy này), lý do, người thay; công đoạn đặt đo sau thay dao thì mở luôn phiếu đo. */
function ToolChangeDialog({ me, onClose, onDone }: { me: Me; onClose: () => void; onDone: (text: string, bad: boolean, measure: boolean) => void }) {
  const KEY = 'xg.tools';
  const recent: string[] = (() => { try { return JSON.parse(localStorage.getItem(KEY) ?? '[]'); } catch { return []; } })();
  const [tool, setTool] = useState(recent[0] ?? '');
  const [reason, setReason] = useState<string | null>(null);
  const [worker, setWorker] = useState<number | null>(me.workers.length === 1 ? me.workers[0].id : null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  async function save() {
    setBusy(true); setErr('');
    const t = tool.trim();
    const body = { client_id: uuid(), at: new Date().toISOString(), tool: t, reason, worker_id: worker, note: null };
    localStorage.setItem(KEY, JSON.stringify([t, ...recent.filter((x) => x !== t)].slice(0, 8)));
    try {
      const r = await call<{ measure?: boolean }>('/tools/change', body);
      onDone(r.measure ? `Đã ghi thay dao ${t}. Đo sau thay dao trước khi làm tiếp.` : `Đã ghi thay dao ${t}.`, false, !!r.measure);
    } catch (e) {
      const x = e as StationError;
      if (x.status === 0) { enqueue('/tools/change', body, `Thay dao ${t}`); onDone('Mất mạng: đã giữ lần thay dao, sẽ gửi khi có mạng. Đo sau thay dao khi có mạng.', true, false); }
      else setErr(x.message);
    } finally { setBusy(false); }
  }
  return (
    <Modal title="Thay dao" onClose={onClose}>
      <div className="xg-muted">Dao / dụng cụ đã thay</div>
      <input className="xg-input" list="xg-tool-list" value={tool} maxLength={100} onChange={(e) => setTool(e.target.value)} placeholder="Ví dụ Dao phay D10" data-testid="xg-tc-tool" />
      <datalist id="xg-tool-list">{recent.map((x) => <option key={x} value={x} />)}</datalist>
      <div className="xg-muted">Lý do</div>
      <div className="xg-grid">{TC_REASON.map(([k, v]) => <button key={k} className={'xg-btn' + (reason === k ? ' xg-primary' : '')} onClick={() => setReason(k)} data-testid={`xg-tc-${k}`}>{v}</button>)}</div>
      {me.workers.length > 1 && <><div className="xg-muted">Người thay</div><div className="xg-grid">{me.workers.map((w) => <button key={w.id} className={'xg-btn' + (worker === w.id ? ' xg-primary' : '')} onClick={() => setWorker(w.id)}>{w.name}</button>)}</div></>}
      {err && <div className="xg-err" data-testid="xg-tc-err">{err}</div>}
      <button className="xg-btn xg-primary xg-big" disabled={busy || !tool.trim() || !reason || (me.workers.length > 1 && worker == null)} onClick={() => void save()} data-testid="xg-tc-ok">Ghi thay dao</button>
    </Modal>
  );
}

function Modal({ title, children, onClose, wide }: { title: string; children: React.ReactNode; onClose: () => void; wide?: boolean }) {
  return <div className="xg-modal" onClick={onClose}><div className={'xg-box' + (wide ? ' xg-wide' : '')} onClick={(e) => e.stopPropagation()}><div className="xg-row"><h2 style={{ margin: 0 }}>{title}</h2><span className="grow" /><button className="xg-btn xg-sm" onClick={onClose}>Đóng</button></div>{children}</div></div>;
}

function Pick({ title, items, extra, onPick, onClose, footer }: { title: string; items: { key: string; label: string }[]; extra?: string; onPick: (k: string) => void; onClose: () => void; footer?: React.ReactNode }) {
  return <Modal title={title} onClose={onClose}><div className="xg-grid" data-testid="xg-pick">{items.map((i) => <button key={i.key} className="xg-btn xg-big" onClick={() => onPick(i.key)}>{i.label}</button>)}
    {extra && <button className="xg-btn xg-big" onClick={() => onPick('')}>{extra}</button>}</div>{footer}</Modal>;
}

function Keypad({ value, onChange, mask }: { value: string; onChange: (v: string) => void; mask?: boolean }) {
  return (<>
    <div className="xg-display">{mask ? '•'.repeat(value.length) : value || ' '}</div>
    <div className="xg-keys">{['1', '2', '3', '4', '5', '6', '7', '8', '9', 'Xoá', '0', '⌫'].map((k) => (
      <button key={k} className="xg-btn xg-key" onClick={() => onChange(k === 'Xoá' ? '' : k === '⌫' ? value.slice(0, -1) : value + k)}>{k}</button>))}</div>
  </>);
}

function LoginDialog({ onClose, onDone }: { onClose: () => void; onDone: (name: string) => void }) {
  const [code, setCode] = useState('');
  const [pin, setPin] = useState('');
  const [err, setErr] = useState('');
  async function go() {
    try { const r = await call<{ name: string }>('/login', { code, pin }); onDone(r.name); } catch (e) { setErr((e as Error).message); setPin(''); }
  }
  return (
    <Modal title="Đăng nhập" onClose={onClose}>
      <input className="xg-input" value={code} onChange={(e) => setCode(e.target.value)} placeholder="Mã nhân viên (hoặc quét thẻ)" autoFocus data-testid="xg-code" />
      <Keypad value={pin} onChange={setPin} mask />
      {err && <div className="xg-err" data-testid="xg-login-err">{err}</div>}
      <button className="xg-btn xg-primary xg-big" disabled={!code || pin.length < 4} onClick={() => void go()} data-testid="xg-login-ok">Vào</button>
    </Modal>
  );
}

type LeaderLine = { id: number; work_date: string; shift_code: string | null; qty: number; defect_qty: number; hours: number; status: 'draft' | 'confirmed'; edited: boolean; worker_code: string; worker_name: string;
  order_code: string; item_code: string; seq: number; operation_name: string; unit: string; confirmed_name: string | null; self: boolean };
type LeaderData = { leader: { id: number; name: string; team: string }; days: number; rows: LeaderLine[] };

/** Tổ trưởng duyệt sản lượng (296): mã (hoặc quét thẻ) + PIN, xem sản lượng của tổ trong 7 ngày, xác nhận / bỏ xác nhận / sửa có lý do. Không giữ phiên:
 *  mỗi lần gửi kèm mã, PIN; để yên 2 phút thì tự đóng (máy tính bảng dùng chung). Cần mạng: không đưa vào hàng đợi. */
function LeaderDialog({ onClose }: { onClose: () => void }) {
  const [code, setCode] = useState('');
  const [pin, setPin] = useState('');
  const [d, setD] = useState<LeaderData | null>(null);
  const [all, setAll] = useState(false);
  const [pick, setPick] = useState<number[]>([]);
  const [edit, setEdit] = useState<{ id: number; qty: string; defect: string; hours: string; reason: string } | null>(null);
  const [err, setErr] = useState('');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const idle = useRef<number | undefined>(undefined);
  const touch = useCallback(() => { window.clearTimeout(idle.current); idle.current = window.setTimeout(onClose, 120000); }, [onClose]);
  useEffect(() => { touch(); return () => window.clearTimeout(idle.current); }, [touch]);
  async function load() {
    const r = await call<LeaderData>('/leader/lines', { code, pin });
    setD(r); setPick((p) => p.filter((id) => r.rows.some((x) => x.id === id)));
  }
  async function run(f: () => Promise<string>) {
    setBusy(true); setErr(''); setNote('');
    try { setNote(await f()); await load(); } catch (e) { setErr((e as Error).message); if ((e as StationError).status === 401 || (e as StationError).status === 429) { setD(null); setPin(''); } } finally { setBusy(false); }
  }
  async function open() {
    setBusy(true); setErr('');
    try { await load(); } catch (e) { setErr((e as Error).message); setPin(''); } finally { setBusy(false); }
  }
  const confirm = (ids: number[], undo: boolean) => run(async () => {
    const r = await call<{ count: number; skipped: number }>('/leader/confirm', { code, pin, ids, undo });
    setPick([]);
    return `Đã ${undo ? 'bỏ xác nhận' : 'xác nhận'} ${r.count} dòng.${r.skipped ? ` Bỏ qua ${r.skipped} dòng (đã đổi trạng thái, của chính tổ trưởng, hoặc ngoài phạm vi).` : ''}`;
  });
  const num = (t: string) => Number(t.replace(',', '.'));
  const saveEdit = () => edit && run(async () => {
    const r = await call<{ changed: boolean }>('/leader/edit', { code, pin, id: edit.id, qty: num(edit.qty), defect_qty: num(edit.defect), hours: num(edit.hours), reason: edit.reason });
    setEdit(null); setPick([]);
    return r.changed ? 'Đã sửa. Dòng trở về chưa xác nhận: kiểm lại rồi xác nhận.' : 'Số không đổi.';
  });
  if (!d) return (
    <Modal title="Tổ trưởng duyệt sản lượng" onClose={onClose}>
      <div onPointerDown={touch} style={{ display: 'contents' }}>
        <input className="xg-input" value={code} onChange={(e) => setCode(e.target.value)} placeholder="Mã tổ trưởng (hoặc quét thẻ)" autoFocus data-testid="xg-ld-code" />
        <Keypad value={pin} onChange={setPin} mask />
        {err && <div className="xg-err" data-testid="xg-ld-err">{err}</div>}
        <button className="xg-btn xg-primary xg-big" disabled={!code.trim() || pin.length < 4 || busy} onClick={() => void open()} data-testid="xg-ld-open">Mở sổ duyệt</button>
      </div>
    </Modal>
  );
  const rows = d.rows.filter((r) => all || r.status === 'draft');
  const draftIds = d.rows.filter((r) => r.status === 'draft' && !r.self).map((r) => r.id);
  const sel = d.rows.filter((r) => pick.includes(r.id));
  const one = sel.length === 1 ? sel[0] : null;
  return (
    <Modal title={`Duyệt sản lượng · tổ ${d.leader.team}`} onClose={onClose} wide>
      <div onPointerDown={touch} style={{ display: 'contents' }}>
        <div className="xg-muted" data-testid="xg-ld-who">Tổ trưởng {d.leader.name} · {d.days} ngày gần nhất, tháng chưa chốt · chưa xác nhận {d.rows.filter((r) => r.status === 'draft').length} / {d.rows.length} dòng. Dòng của chính mình do tổ trưởng khác hoặc văn phòng xác nhận.</div>
        <div className="xg-row xg-wrap">
          <button className={'xg-btn xg-sm' + (!all ? ' xg-primary' : '')} onClick={() => setAll(false)} data-testid="xg-ld-draft">Chưa xác nhận</button>
          <button className={'xg-btn xg-sm' + (all ? ' xg-primary' : '')} onClick={() => setAll(true)} data-testid="xg-ld-all">Tất cả</button>
          <span className="grow" style={{ flex: 1 }} />
          <button className="xg-btn xg-go" disabled={busy || draftIds.length === 0} onClick={() => void confirm(draftIds, false)} data-testid="xg-ld-confirm-all">Xác nhận tất cả ({draftIds.length})</button>
          <button className="xg-btn xg-primary" disabled={busy || !sel.some((r) => r.status === 'draft')} onClick={() => void confirm(sel.filter((r) => r.status === 'draft').map((r) => r.id), false)} data-testid="xg-ld-confirm">Xác nhận đã chọn</button>
          <button className="xg-btn" disabled={busy || !sel.some((r) => r.status === 'confirmed')} onClick={() => void confirm(sel.filter((r) => r.status === 'confirmed').map((r) => r.id), true)} data-testid="xg-ld-undo">Bỏ xác nhận</button>
          <button className="xg-btn" disabled={busy || !one} onClick={() => one && setEdit({ id: one.id, qty: String(one.qty), defect: String(one.defect_qty), hours: String(one.hours), reason: '' })} data-testid="xg-ld-edit">Sửa số</button>
        </div>
        {note && <div className="xg-ok" data-testid="xg-ld-note">{note}</div>}
        {err && <div className="xg-err" data-testid="xg-ld-err">{err}</div>}
        {edit && (() => { const r = d.rows.find((x) => x.id === edit.id); return (
          <div className="xg-panel" data-testid="xg-ld-form">
            <b>Sửa số của {r?.worker_name} · {r ? `${dmy(r.work_date)} · ${r.order_code} CĐ ${r.seq}` : ''}</b>
            <div className="xg-row xg-wrap">
              <label>Số làm <input className="xg-input xg-num" inputMode="decimal" value={edit.qty} onChange={(e) => setEdit({ ...edit, qty: e.target.value })} data-testid="xg-ld-qty" /></label>
              <label>Số lỗi <input className="xg-input xg-num" inputMode="decimal" value={edit.defect} onChange={(e) => setEdit({ ...edit, defect: e.target.value })} data-testid="xg-ld-defect" /></label>
              <label>Giờ <input className="xg-input xg-num" inputMode="decimal" value={edit.hours} onChange={(e) => setEdit({ ...edit, hours: e.target.value })} data-testid="xg-ld-hours" /></label>
            </div>
            <input className="xg-input" value={edit.reason} maxLength={300} onChange={(e) => setEdit({ ...edit, reason: e.target.value })} placeholder="Lý do sửa (bắt buộc)" data-testid="xg-ld-reason" />
            <div className="xg-row"><button className="xg-btn xg-primary" disabled={busy || edit.reason.trim().length < 3} onClick={() => void saveEdit()} data-testid="xg-ld-save">Ghi số sửa</button><button className="xg-btn" onClick={() => setEdit(null)}>Thôi</button></div>
          </div>); })()}
        <div className="xg-line-head"><span /><span>Ngày</span><span>Công nhân</span><span>Lệnh · công đoạn</span><span>Số làm</span><span>Lỗi</span><span>Giờ</span><span>Trạng thái</span></div>
        <div className="xg-lines" data-testid="xg-ld-lines">
          {rows.length === 0 && <div className="xg-muted">{all ? 'Tổ chưa có sản lượng trong mấy ngày này.' : 'Đã xác nhận hết.'}</div>}
          {rows.map((r) => (
            <label key={r.id} className={'xg-line' + (r.self ? ' xg-line-self' : pick.includes(r.id) ? ' xg-line-on' : '')} data-testid={`xg-ld-line-${r.id}`}>
              <input type="checkbox" disabled={r.self} checked={pick.includes(r.id)} onChange={() => setPick((p) => (p.includes(r.id) ? p.filter((x) => x !== r.id) : [...p, r.id]))} />
              <span>{dmy(r.work_date)}{r.shift_code ? ` ${r.shift_code}` : ''}</span>
              <span>{r.worker_name}{r.self ? ' (bạn)' : ''}</span>
              <span>{r.order_code} · CĐ {r.seq} {r.operation_name}</span>
              <span>{n(r.qty)} {r.unit}</span><span>{n(r.defect_qty)}</span><span>{n(r.hours)}</span>
              <span>{r.status === 'confirmed' ? <span className="xg-ok">✓ {r.confirmed_name ?? 'đã xác nhận'}</span> : 'Chưa xác nhận'}{r.edited ? ' · đã sửa' : ''}</span>
            </label>))}
        </div>
      </div>
    </Modal>
  );
}

function Counter({ label, value, onChange, testid }: { label: string; value: number; onChange: (v: number) => void; testid: string }) {
  // Giữ chữ đang gõ: nếu đổi ngay ra số thì gõ "1,5" mất dấu phẩy thành 15.
  const [text, setText] = useState<string | null>(null);
  return (
    <div className="xg-counter" data-testid={testid}>
      <div>{label}</div>
      <div className="xg-row"><button className="xg-btn xg-key" onClick={() => { setText(null); onChange(Math.max(0, value - 1)); }}>−</button>
        <input className="xg-input xg-num" inputMode="decimal" value={text ?? String(value).replace('.', ',')}
          onChange={(e) => { const s = e.target.value.replace(/[^\d.,]/g, ''); setText(s); onChange(Number(s.replace(',', '.')) || 0); }} onBlur={() => setText(null)} />
        <button className="xg-btn xg-key" onClick={() => { setText(null); onChange(value + 1); }}>+</button></div>
    </div>
  );
}

function FinishDialog({ run, me, onClose, onDone }: { run: Run; me: Me; onClose: () => void; onDone: (b: object) => void }) {
  // Máy có bộ đếm (277): số làm lấy từ máy, công nhân chỉ ghi số hỏng, làm lại; số đạt = số máy đếm trừ đi.
  const counted = me.machine?.qty_run ?? null;
  const [good, setGoodRaw] = useState(counted ?? 0);
  const [manual, setManual] = useState(false);
  const [scrap, setScrapRaw] = useState(0);
  const [rework, setReworkRaw] = useState(0);
  const auto = (s: number, r: number) => { if (counted != null && !manual) setGoodRaw(Math.max(0, counted - s - r)); };
  const setGood = (v: number) => { setManual(true); setGoodRaw(v); };
  const setScrap = (v: number) => { setScrapRaw(v); auto(v, rework); };
  const setRework = (v: number) => { setReworkRaw(v); auto(scrap, v); };
  const [sr, setSr] = useState<number | null>(null);
  const [rr, setRr] = useState<number | null>(null);
  const reasons = me.defect_reasons;
  return (
    <Modal title={`Kết thúc ${run.order_code} · CĐ ${run.seq}`} onClose={onClose}>
      {counted != null && <div className="xg-muted" data-testid="xg-counted">Máy đếm được {n(counted)} {run.unit}. Số đạt = số máy đếm trừ hỏng, làm lại; sửa nếu máy đếm sai.</div>}
      <div className="xg-row xg-wrap">
        <Counter label={`Đạt (${run.unit})`} value={good} onChange={setGood} testid="xg-good" />
        <Counter label="Hỏng" value={scrap} onChange={setScrap} testid="xg-scrap" />
        <Counter label="Cần làm lại" value={rework} onChange={setRework} testid="xg-rework" />
      </div>
      {scrap > 0 && reasons.length > 0 && <><div className="xg-muted">Hỏng vì</div><div className="xg-grid">{reasons.map((r) => <button key={r.id} className={'xg-btn' + (sr === r.id ? ' xg-primary' : '')} onClick={() => setSr(r.id)}>{r.name}</button>)}</div></>}
      {rework > 0 && reasons.some((r) => r.repairable) && <><div className="xg-muted">Làm lại vì</div><div className="xg-grid">{reasons.filter((r) => r.repairable).map((r) => <button key={r.id} className={'xg-btn' + (rr === r.id ? ' xg-primary' : '')} onClick={() => setRr(r.id)}>{r.name}</button>)}</div></>}
      <button className="xg-btn xg-primary xg-big" disabled={good + scrap + rework <= 0} data-testid="xg-finish-ok"
        onClick={() => onDone({ good, scrap, rework, note: null, defects: [...(scrap > 0 && sr ? [{ kind: 'scrap', reason_id: sr, quantity: scrap }] : []), ...(rework > 0 && rr ? [{ kind: 'rework', reason_id: rr, quantity: rework }] : [])] })}>Ghi số</button>
    </Modal>
  );
}

function ScanDialog({ onClose, onCode, title = 'Quét phiếu công đoạn', hint = 'Bấm máy quét vào phiếu, hoặc gõ mã', ok = 'Mở công đoạn' }: { onClose: () => void; onCode: (c: string) => void; title?: string; hint?: string; ok?: string }) {
  const [code, setCode] = useState('');
  const video = useRef<HTMLVideoElement>(null);
  const [cam, setCam] = useState(false);
  useEffect(() => {
    if (!cam) return;
    const Detector = (window as unknown as { BarcodeDetector?: new (o: object) => { detect: (v: HTMLVideoElement) => Promise<{ rawValue: string }[]> } }).BarcodeDetector;
    if (!Detector) return;
    let stream: MediaStream | null = null; let stop = false;
    const det = new Detector({ formats: ['qr_code'] });
    void navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } }).then(async (s) => {
      stream = s; if (video.current) { video.current.srcObject = s; await video.current.play(); }
      while (!stop) { const r = video.current ? await det.detect(video.current).catch(() => []) : []; if (r[0]) { onCode(r[0].rawValue); return; } await new Promise((x) => setTimeout(x, 300)); }
    }, () => setCam(false));
    return () => { stop = true; stream?.getTracks().forEach((t) => t.stop()); };
  }, [cam, onCode]);
  const hasDetector = 'BarcodeDetector' in window;
  return (
    <Modal title={title} onClose={onClose}>
      <input className="xg-input" value={code} autoFocus placeholder={hint} onChange={(e) => setCode(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && code && onCode(code)} data-testid="xg-scan-input" />
      {hasDetector && (cam ? <video ref={video} className="xg-video" muted playsInline /> : <button className="xg-btn xg-big" onClick={() => setCam(true)}>Quét bằng camera</button>)}
      <button className="xg-btn xg-primary xg-big" disabled={!code} onClick={() => onCode(code)} data-testid="xg-scan-ok">{ok}</button>
    </Modal>
  );
}

/** Màn hình tổng xưởng cho TV: trạng thái từng máy, lời gọi đang chờ. */
function Board({ me, onReset }: { me: Me; onReset: () => void }) {
  const [f, setF] = useState<Floor | null>(null);
  const [now, setNow] = useState(Date.now());
  useEffect(() => {
    const load = () => call<Floor>('/floor').then(setF, (e) => { if ((e as StationError).status === 401) onReset(); });
    void load(); const a = window.setInterval(load, 15000); const b = window.setInterval(() => setNow(Date.now()), 1000);
    return () => { clearInterval(a); clearInterval(b); };
  }, [onReset]);
  const ST: Record<string, [string, string]> = { running: ['Đang chạy', 'xg-s-run'], paused: ['Tạm dừng', 'xg-s-pause'], down: ['Máy dừng', 'xg-s-down'], idle: ['Chờ việc', 'xg-s-idle'] };
  return (
    <div className="xg xg-board">
      <header className="xg-head"><b>{me.company_name} · Tình hình xưởng</b><span className="xg-clock">{new Date(now).toLocaleTimeString('vi-VN')}</span></header>
      {f && f.andon.length > 0 && <div className="xg-andon" data-testid="xg-board-andon">{f.andon.map((a) => <span key={a.id} className={a.accepted_at ? 'xg-a-acc' : 'xg-a-new'}>{a.station_code}: {KIND[a.kind]} · {a.wait_minutes} phút{a.accepted_at ? ' · đã nhận' : ''}</span>)}</div>}
      <div className="xg-tiles" data-testid="xg-board">{f?.stations.map((s) => (
        <div key={s.id} className={'xg-tile ' + ST[s.state][1]}>
          <div className="xg-row"><b>{s.code}</b><span className="grow" />{ST[s.state][0]}</div>
          <div className="xg-muted">{s.name} · {s.work_center_code}</div>
          {s.state === 'down' ? <div>{s.down_reason ?? 'Chưa ghi lý do'} · {s.down_started ? since(s.down_started, now) : ''}</div>
            : s.order_code ? <div>{s.order_code} · {s.item_code} · CĐ {s.seq} {s.operation_name}</div> : <div className="xg-muted">Không có việc đang làm</div>}
          {s.shift_code && <div className="xg-m-tile" data-testid={`xg-target-${s.code}`}>Ca {s.shift_code}: đạt {n(s.shift_good)}{s.shift_target != null ? ` / chỉ tiêu ${n(s.shift_target)}${s.shift_target > 0 ? ` (${Math.round((Number(s.shift_good) / s.shift_target) * 100)}%)` : ''}` : ''}</div>}
          {s.machine_qty_today != null && <div className="xg-m-tile">Máy: {!s.machine_online ? 'mất tín hiệu' : s.machine_state === 'run' ? 'đang chạy' : 'đang dừng'} · đếm hôm nay {n(s.machine_qty_today)}</div>}
          <div className="xg-row"><span>Đạt hôm nay: <b>{n(s.good_today)}</b></span><span className="grow" /><span className="xg-muted">{s.workers.map((w) => w.name).join(', ')}</span></div>
        </div>))}</div>
    </div>
  );
}
