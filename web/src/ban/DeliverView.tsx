import { useCallback, useEffect, useRef, useState } from 'react';
import { call, compress, directions, flush, loadCache, queued, queueSize, saveCache, send, uuid } from './banApi';
import { dmy, hm, money, num, qty, type Say } from './banFormat';

// ================================================================ Giao hàng (318): người giao xác nhận số khách nhận, lý do thiếu, người nhận, ảnh; làm được khi mất mạng

type DLine = { line_no: number; code: string; name: string; unit: string; shipped: number; lot_no: string | null; serials: string | null };
type Row = { id: number; status: 'assigned' | 'confirmed'; plan_date: string; note: string | null; voucher_type: string; voucher_no: string; voucher_date: string; ready: boolean; partner_code: string;
  partner_name: string; address: string | null; phone: string | null; lat: number | null; lng: number | null; total_amount: number | null; confirmed_at: string | null; receiver: string | null;
  confirm_note: string | null; photos: number; lines: DLine[]; received: { line_no: number; received: number; reason: string | null; note: string | null }[] };
type Data = { user: { id: number; name: string }; company: string; today: string; photo_required: boolean; reasons: { id: number; code: string; name: string }[]; rows: Row[] };
type Edit = { received: string; reason_id: number | null; note: string };
type Draft = { receiver: string; note: string; lines: Record<number, Edit>; photos: number };

const doc = (r: Row) => `${r.voucher_type === 'XK' ? 'Phiếu giao' : 'Hoá đơn'} ${r.voucher_no}`;

export function DeliverView({ say, tick, afterSend }: { say: Say; tick: number; afterSend: () => void }) {
  const [data, setData] = useState<Data | null>(() => loadCache<Data>('deliver'));
  const [err, setErr] = useState('');
  const [open, setOpen] = useState<number | null>(null);
  const load = useCallback(() => {
    call<Data>('/deliver', undefined, true).then((d) => { setData(d); saveCache('deliver', d); setErr(''); }, (e) => setErr((e as Error).message));
  }, []);
  useEffect(() => { load(); }, [load, tick]);
  if (!data) return <div className="xg-muted">{err || 'Đang tải…'}</div>;
  // Đã xác nhận trên máy nhưng còn chờ gửi (mất mạng).
  const waiting = new Set(queued().map((q) => /^\/deliver\/(\d+)\/confirm$/.exec(q.path)?.[1]).filter(Boolean).map(Number));
  const row = data.rows.find((r) => r.id === open);
  if (row) return <ConfirmView key={row.id} data={data} row={row} waiting={waiting.has(row.id)} say={say} afterSend={() => { afterSend(); load(); }} onBack={() => setOpen(null)} />;
  const todo = data.rows.filter((r) => r.status === 'assigned');
  const done = data.rows.filter((r) => r.status === 'confirmed');
  return (
    <div className="kh-col">
      <div className="bn-stats" data-testid="bn-dlv-stats">
        <div><b>{todo.filter((r) => !waiting.has(r.id)).length}</b><span>phải giao</span></div>
        <div><b>{done.filter((r) => new Date(r.confirmed_at ?? 0).toDateString() === new Date().toDateString()).length}</b><span>đã giao hôm nay</span></div>
        <div><b>{waiting.size}</b><span>chờ gửi</span></div>
      </div>
      {todo.length === 0 && <div className="xg-muted">Chưa có chứng từ nào giao cho bạn.</div>}
      <div className="kh-items" data-testid="bn-dlv-list">
        {todo.map((r) => (
          <button key={r.id} className={`kh-item bn-left ${waiting.has(r.id) ? 'kh-done' : ''}`} onClick={() => setOpen(r.id)} data-testid={`bn-dlv-${r.voucher_no}`}>
            <b>{r.partner_name}</b>
            <div className="xg-muted bn-small">{r.address ?? ''}</div>
            <div className="bn-small">{doc(r)} · {r.lines.length} mặt hàng · {r.plan_date.slice(0, 10) < data.today.slice(0, 10) ? <span className="bn-bad">hẹn {dmy(r.plan_date)}</span> : r.plan_date.slice(0, 10) === data.today.slice(0, 10) ? 'giao hôm nay' : `giao ${dmy(r.plan_date)}`}
              {waiting.has(r.id) ? ' · đã xác nhận, chờ gửi' : r.ready ? '' : ' · văn phòng đang sửa'}</div>
            {r.note && <div className="bn-small">{r.note}</div>}
          </button>))}
      </div>
      {done.length > 0 && <><h3 className="bn-small">Đã giao 7 ngày qua</h3>
        <div className="kh-items">{done.map((r) => <button key={r.id} className="kh-item kh-done bn-left" onClick={() => setOpen(r.id)} data-testid={`bn-dlv-done-${r.voucher_no}`}>
          <b>{r.partner_name}</b><div className="bn-small">{doc(r)} · {dmy(r.confirmed_at)} {hm(r.confirmed_at)} · {r.receiver}{r.received.some((x) => x.reason) ? ' · giao thiếu' : ''}</div></button>)}</div></>}
    </div>
  );
}

function ConfirmView({ data, row, waiting, say, afterSend, onBack }: { data: Data; row: Row; waiting: boolean; say: Say; afterSend: () => void; onBack: () => void }) {
  const draftKey = `deliver.${row.id}`;
  const [f, setF] = useState<Draft>(() => {
    const d = loadCache<Draft>(draftKey);
    const lines = Object.fromEntries(row.lines.map((l) => [l.line_no, d?.lines[l.line_no] ?? { received: num(l.shipped).replace(/\./g, ''), reason_id: null, note: '' }]));
    return { receiver: d?.receiver ?? '', note: d?.note ?? '', lines, photos: d?.photos ?? 0 };
  });
  const [busy, setBusy] = useState(false);
  const file = useRef<HTMLInputElement>(null);
  const edit = row.status === 'assigned' && !waiting;
  useEffect(() => { if (edit) saveCache(draftKey, f); }, [draftKey, f, edit]);
  const set = (n: number, p: Partial<Edit>) => setF((x) => ({ ...x, lines: { ...x.lines, [n]: { ...x.lines[n], ...p } } }));
  const photos = Math.max(row.photos, f.photos);
  async function run(fn: () => Promise<void>) { if (busy) return; setBusy(true); try { await fn(); } catch (e) { say((e as Error).message, true); } finally { setBusy(false); } }
  const shot = (x: File | undefined) => x && run(async () => {
    const r = await send(`/deliver/${row.id}/photos`, { client_id: uuid(), file_name: `giao-${Date.now()}.jpg`, data: await compress(x) }, `Ảnh giao ${row.partner_name}`);
    setF((v) => ({ ...v, photos: Math.max(v.photos, row.photos) + 1 })); afterSend();
    say(r.queued ? 'Đã lưu ảnh, sẽ gửi khi có mạng.' : 'Đã gửi ảnh.');
  });
  const confirm = () => run(async () => {
    const lines = row.lines.map((l) => {
      const e = f.lines[l.line_no];
      const got = e.received.trim() === '' ? NaN : qty(e.received);
      if (!Number.isFinite(got) || got < 0) throw new Error(`${l.name}: nhập số khách nhận (không nhận thì ghi 0).`);
      if (got > Number(l.shipped)) throw new Error(`${l.name}: nhận nhiều hơn số giao.`);
      const short = got < Number(l.shipped);
      if (short && !e.reason_id) throw new Error(`${l.name}: giao thiếu — chọn lý do.`);
      return { line_no: l.line_no, received: got, reason_id: short ? e.reason_id : null, note: short ? e.note.trim() || null : null };
    });
    if (!f.receiver.trim()) throw new Error('Nhập tên người nhận hàng.');
    if (data.photo_required && photos === 0) throw new Error('Chụp ít nhất một ảnh giao hàng trước khi xác nhận.');
    const r = await send(`/deliver/${row.id}/confirm`, { client_id: uuid(), receiver: f.receiver.trim(), note: f.note.trim() || null, lines, at: new Date().toISOString() }, `Xác nhận giao ${row.partner_name}`);
    saveCache(draftKey, null); afterSend();
    say(r.queued ? 'Mất mạng — đã ghi xác nhận, sẽ gửi khi có mạng.' : 'Đã xác nhận giao hàng.'); onBack();
  });
  const map = directions(row.lat, row.lng, row.address);
  return (
    <div className="kh-col" data-testid="bn-dlv-confirm">
      <div className="kh-top"><button className="xg-btn xg-sm" onClick={onBack}>‹ Quay lại</button><h2>{row.partner_name}</h2></div>
      <div className="xg-muted">{doc(row)}{row.address ? ` · ${row.address}` : ''}</div>
      {row.note && <div className="kh-item">{row.note}</div>}
      <div className="xg-row bn-actions">
        {map && <a className="xg-btn xg-sm" href={map} target="_blank" rel="noreferrer">Chỉ đường</a>}
        {row.phone && <a className="xg-btn xg-sm" href={`tel:${row.phone.replace(/\s/g, '')}`}>Gọi</a>}
        {row.total_amount != null && <span className="grow" style={{ textAlign: 'right' }}>Giá trị hoá đơn <b>{money(row.total_amount)}</b></span>}
      </div>
      {!row.ready && <div className="bn-bad">Văn phòng đang sửa chứng từ này — chưa xác nhận được.</div>}
      {waiting && <div className="kh-item kh-done">Đã xác nhận trên máy, chờ gửi khi có mạng.</div>}
      {row.lines.map((l) => {
        const e = f.lines[l.line_no]; const done = row.received.find((x) => x.line_no === l.line_no);
        const short = edit && e.received.trim() !== '' && qty(e.received) < Number(l.shipped);
        return (
          <div key={l.line_no} className={`kh-item ${short || done?.reason ? 'kh-part' : ''}`} data-testid={`bn-dlv-line-${l.code}`}>
            <b>{l.name}</b><div className="xg-muted bn-small">{l.code}{l.lot_no ? ` · lô ${l.lot_no}` : ''}{l.serials ? ` · ${l.serials}` : ''}</div>
            <div className="xg-row"><span className="grow">Giao <b>{num(l.shipped)}</b> {l.unit}, khách nhận</span>
              {edit ? <><input className="xg-input bn-qty" inputMode="decimal" value={e.received} aria-label={`Khách nhận ${l.name}`} onChange={(x) => set(l.line_no, { received: x.target.value })} data-testid={`bn-dlv-qty-${l.code}`} /><span className="bn-small">{l.unit}</span></>
                : <b>{done ? num(done.received) : waiting ? '…' : ''} {l.unit}</b>}</div>
            {short && <div className="kh-col">
              <select className="xg-input" value={e.reason_id ?? ''} aria-label={`Lý do thiếu ${l.name}`} onChange={(x) => set(l.line_no, { reason_id: x.target.value ? Number(x.target.value) : null })} data-testid={`bn-dlv-reason-${l.code}`}>
                <option value="">Lý do giao thiếu…</option>{data.reasons.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}</select>
              <input className="xg-input" value={e.note} maxLength={300} placeholder="Ghi thêm (không bắt buộc)" onChange={(x) => set(l.line_no, { note: x.target.value })} /></div>}
            {done?.reason && <div className="bn-small bn-bad">{done.reason}{done.note ? ` — ${done.note}` : ''}</div>}
          </div>);
      })}
      {edit && data.reasons.length === 0 && <div className="xg-muted bn-small">Đơn vị chưa khai lý do giao thiếu — khách nhận thiếu thì báo văn phòng khai ở Thiết lập bán hàng hiện trường.</div>}
      {row.status === 'confirmed' ? <div className="kh-item">Đã giao {dmy(row.confirmed_at)} {hm(row.confirmed_at)}, người nhận <b>{row.receiver}</b>{row.confirm_note ? ` — ${row.confirm_note}` : ''}</div> : edit && <>
        <input className="xg-input" value={f.receiver} maxLength={100} placeholder="Tên người nhận hàng" onChange={(e) => setF({ ...f, receiver: e.target.value })} data-testid="bn-dlv-receiver" />
        <input className="xg-input" value={f.note} maxLength={500} placeholder="Ghi chú (không bắt buộc)" onChange={(e) => setF({ ...f, note: e.target.value })} data-testid="bn-dlv-note" /></>}
      {!waiting && <input ref={file} type="file" accept="image/*" capture="environment" hidden onChange={(e) => { void shot(e.target.files?.[0]); e.target.value = ''; }} data-testid="bn-dlv-file" />}
      <div className="xg-row">
        {!waiting && <button className="xg-btn grow" disabled={busy} onClick={() => file.current?.click()} data-testid="bn-dlv-photo">Chụp ảnh{photos ? ` (${photos})` : data.photo_required ? ' (bắt buộc)' : ''}</button>}
        {edit && <button className="xg-btn xg-primary grow" disabled={busy || !row.ready} onClick={() => void confirm()} data-testid="bn-dlv-save">Xác nhận đã giao</button>}
      </div>
    </div>
  );
}

/** Tài khoản chỉ có quyền giao hàng: chỉ phần giao hàng, không có tuyến, điểm bán, đơn. */
export function DriverPhone({ userName, company }: { userName: string; company: string }) {
  const [online, setOnline] = useState(true);
  const [pending, setPending] = useState(queueSize());
  const [tick, setTick] = useState(0);
  const [msg, setMsg] = useState<{ text: string; bad?: boolean } | null>(null);
  const timer = useRef(0);
  const busy = useRef(false);
  const say = useCallback<Say>((text, bad = false) => {
    setMsg({ text, bad }); window.clearTimeout(timer.current); timer.current = window.setTimeout(() => setMsg(null), bad ? 9000 : 3000);
    if (bad) navigator.vibrate?.(300);
  }, []);
  const refresh = useCallback(async () => {
    if (busy.current) return;
    busy.current = true;
    try { (await flush()).forEach((e) => say(e, true)); setPending(queueSize()); setOnline(queueSize() === 0 && navigator.onLine); setTick((x) => x + 1); } finally { busy.current = false; }
  }, [say]);
  useEffect(() => { void refresh(); const a = window.setInterval(() => void refresh(), 30000); return () => clearInterval(a); }, [refresh]);
  return (
    <div className="xg kh bn">
      <header className="xg-head kh-head"><div><b>{userName}</b> <span className="xg-muted">{company}</span></div>
        <span className={online ? 'xg-on' : 'xg-off'} data-testid="bn-online">{online ? 'Đã kết nối' : 'Mất mạng'}{pending > 0 ? ` · chờ gửi ${pending}` : ''}</span></header>
      {msg && <div className={msg.bad ? 'xg-toast xg-bad' : 'xg-toast'} data-testid="bn-msg">{msg.text}</div>}
      <main className="xg-main kh-main"><DeliverView say={say} tick={tick} afterSend={() => void refresh()} /></main>
    </div>
  );
}
