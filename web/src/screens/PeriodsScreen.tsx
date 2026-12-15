import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { AlertOctagon, AlertTriangle, CheckCircle2, ChevronRight, Info, ListChecks, Lock, LockOpen, RefreshCw } from 'lucide-react';
import { confirmDialog, Dialog, Spinner, toast } from '../components/ui';
import { ApiError, errorText, get, put } from '../lib/api';
import { fmtDateTime, fmtMoney } from '../lib/format';
import { can, getSession } from '../lib/session';

type Period = { month: number; is_locked: boolean; locked_at: string | null; locked_by_name: string | null; voucher_count: number };

type Severity = 'high' | 'warn' | 'info' | 'ok';
type CheckItem = { key: string; severity: Severity; title: string; detail: string; count: number; amount: number | null; route: string | null };
type CheckResult = { year: number; month: number; locked: boolean; items: CheckItem[]; high: number; warn: number; info: number };

const ICON: Record<Severity, ReactNode> = {
  high: <AlertOctagon size={16} />,
  warn: <AlertTriangle size={16} />,
  info: <Info size={16} />,
  ok: <CheckCircle2 size={16} />,
};

export function PeriodsScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [rows, setRows] = useState<Period[]>([]);
  const [checking, setChecking] = useState<number | null>(null);
  const canLock = can('period.lock');

  const load = useCallback(async () => {
    try {
      setRows(await get<Period[]>('/periods', { year }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }, [year]);
  useEffect(() => {
    load();
  }, [load]);

  async function unlock(p: Period) {
    const ok = await confirmDialog(`Mở khoá sổ tháng ${p.month}/${year}? Số liệu tháng này sẽ sửa được trở lại.`, { okText: 'Mở khoá', danger: true });
    if (!ok) return;
    try {
      await put(`/periods/${year}/${p.month}`, { locked: false });
      toast('Đã mở khoá.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  return (
    <div className="page-pad">
      <div className="toolbar">
        <label className="tb-field">
          Năm
          <select className="inp tb-select" value={year} onChange={(e) => setYear(Number(e.target.value))}>
            {Array.from({ length: 6 }, (_, i) => new Date().getFullYear() + 1 - i).map((y) => <option key={y}>{y}</option>)}
          </select>
        </label>
        <span className="muted small">
          {canLock
            ? 'Trước khi khoá, phần mềm kiểm tra chứng từ nháp, giá xuất kho, tồn kho / công nợ khớp sổ cái và bút toán cuối kỳ.'
            : 'Bạn chỉ có quyền xem. Người có quyền khoá sổ mới khoá / mở khoá được.'}
        </span>
      </div>
      <div className="period-grid">
        {rows.map((p) => (
          <div key={p.month} className={'period' + (p.is_locked ? ' is-locked' : '')}>
            <div className="period-head">
              <b>Tháng {p.month}</b>
              {p.is_locked ? <span className="badge badge-ok"><Lock size={12} /> Đã khoá</span> : <span className="badge">Đang mở</span>}
            </div>
            <div className="muted small">{p.voucher_count} chứng từ</div>
            {p.is_locked && <div className="muted small">{p.locked_by_name} · {fmtDateTime(p.locked_at)}</div>}
            <div className="period-actions">
              {p.is_locked ? (
                <button className="btn btn-sm" disabled={!canLock} onClick={() => unlock(p)}><LockOpen size={14} /> Mở khoá</button>
              ) : (
                <button className="btn btn-sm" disabled={!canLock} onClick={() => setChecking(p.month)}><Lock size={14} /> Khoá sổ</button>
              )}
              <button className="btn btn-sm" title="Xem danh sách kiểm tra cuối kỳ" onClick={() => setChecking(p.month)}>
                <ListChecks size={14} /> Kiểm tra
              </button>
            </div>
          </div>
        ))}
      </div>
      {checking !== null && (
        <CloseCheckDialog
          year={year}
          month={checking}
          canLock={canLock && !rows.find((r) => r.month === checking)?.is_locked}
          onClose={() => setChecking(null)}
          onLocked={() => {
            setChecking(null);
            load();
          }}
        />
      )}
    </div>
  );
}

/** Danh sách kiểm tra trước khi khoá sổ: mục chưa đạt (bấm để mở màn xử lý), mục đã đạt; khoá khi còn mục mức cao phải xác nhận. */
function CloseCheckDialog(props: { year: number; month: number; canLock: boolean; onClose: () => void; onLocked: () => void }) {
  const { year, month } = props;
  const [data, setData] = useState<CheckResult | null>(null);
  const [err, setErr] = useState('');
  const [ack, setAck] = useState(false);
  const [busy, setBusy] = useState(false);
  const [showOk, setShowOk] = useState(false);
  // Danh mục khoá sổ (163) còn việc bắt buộc chưa xong: thông báo chặn; quản trị hệ thống khoá vượt phải ghi lý do.
  const [blocked, setBlocked] = useState('');
  const [reason, setReason] = useState('');
  const isAdmin = !!getSession()?.user.is_admin;

  const run = useCallback(() => {
    setErr('');
    setData(null);
    setAck(false);
    get<CheckResult>(`/periods/${year}/${month}/close-check`).then(setData, (e) => setErr(errorText(e)));
  }, [year, month]);
  useEffect(run, [run]);

  async function lock() {
    setBusy(true);
    try {
      await put(`/periods/${year}/${month}`, { locked: true, reason: blocked ? reason.trim() : null });
      toast(`Đã khoá sổ tháng ${month}/${year}.`);
      props.onLocked();
    } catch (e) {
      if (e instanceof ApiError && e.status === 409 && e.message.startsWith('Danh mục khoá sổ')) setBlocked(e.message);
      else toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  const open = data?.items.filter((i) => i.severity !== 'ok') ?? [];
  const passed = data?.items.filter((i) => i.severity === 'ok') ?? [];
  const blocking = (data?.high ?? 0) > 0;
  const mm = String(month).padStart(2, '0');

  return (
    <Dialog
      title={<><ListChecks size={18} /> Kiểm tra trước khi khoá sổ tháng {mm}/{year}</>}
      onClose={props.onClose}
      width={720}
      bodyClass="close-check"
      footer={
        <>
          <button className="btn" onClick={run} disabled={!data && !err}><RefreshCw size={14} /> Kiểm tra lại</button>
          <span className="grow" />
          <button className="btn" onClick={props.onClose}>Đóng</button>
          {props.canLock && (
            <button className={'btn ' + (blocking || blocked ? 'btn-danger' : 'btn-primary')} data-testid="cc-lock"
              disabled={!data || busy || (blocking && !ack) || (!!blocked && (!isAdmin || reason.trim().length < 10))} onClick={lock}>
              <Lock size={14} /> {blocked ? 'Khoá vượt danh mục' : blocking ? 'Vẫn khoá sổ' : 'Khoá sổ'}
            </button>
          )}
        </>
      }
    >
      {err && <div className="form-error">{err}</div>}
      {blocked && (
        <div className="form-error" data-testid="cc-blocked" style={{ marginBottom: 8 }}>
          {blocked} <a href="#/gl/close-checklist" onClick={props.onClose}>Mở Danh mục khoá sổ</a>
          {isAdmin && (
            <label className="fld" style={{ marginTop: 6 }}>
              <span>Lý do khoá vượt (quản trị hệ thống, ít nhất 10 ký tự — ghi nhật ký)</span>
              <textarea className="inp" rows={2} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} data-testid="cc-reason" />
            </label>
          )}
        </div>
      )}
      {!data && !err && <div className="cc-loading"><Spinner /> Đang kiểm tra số liệu tháng {mm}/{year}…</div>}
      {data && (
        <>
          <div className={'cc-summary ' + (blocking ? 'is-high' : data.warn > 0 ? 'is-warn' : 'is-ok')}>
            {blocking ? <AlertOctagon size={20} /> : data.warn > 0 ? <AlertTriangle size={20} /> : <CheckCircle2 size={20} />}
            <div>
              <b>
                {blocking
                  ? `Còn ${data.high} mục nên xử lý trước khi khoá`
                  : data.warn > 0
                    ? `Đạt các mục chính — còn ${data.warn} mục nên xem lại`
                    : 'Số liệu tháng đã sẵn sàng khoá sổ'}
              </b>
              <small>
                {data.high} cần xử lý · {data.warn} cảnh báo · {data.info} lưu ý · {passed.length} đạt
                {data.locked ? ' · tháng này đang khoá' : ''}
              </small>
            </div>
          </div>
          {open.length > 0 && (
            <ul className="todo-list cc-list">
              {open.map((i) => (
                <li key={i.key} className={'todo-' + i.severity}>
                  <a href={i.route ? `#/${i.route}` : undefined} onClick={i.route ? props.onClose : undefined}>
                    <span className="todo-icon">{ICON[i.severity]}</span>
                    <span className="todo-main">
                      <b>{i.title}</b>
                      <small className="cc-detail">{i.detail}</small>
                    </span>
                    {i.amount != null && i.amount !== 0 && <span className="num todo-amount">{fmtMoney(i.amount)}</span>}
                    {i.route && <ChevronRight size={15} className="muted" />}
                  </a>
                </li>
              ))}
            </ul>
          )}
          {passed.length > 0 && (
            <div className="cc-passed">
              <button className="link-btn" onClick={() => setShowOk(!showOk)}>
                <CheckCircle2 size={14} /> {passed.length} mục đạt {showOk ? '— thu gọn' : '— xem chi tiết'}
              </button>
              {showOk ? (
                <ul className="cc-ok-list">
                  {passed.map((i) => (
                    <li key={i.key}><CheckCircle2 size={14} /><span><b>{i.title}</b> <small>{i.detail}</small></span></li>
                  ))}
                </ul>
              ) : (
                <div className="cc-ok-chips">{passed.map((i) => <span key={i.key} className="badge badge-ok"><CheckCircle2 size={11} /> {i.title}</span>)}</div>
              )}
            </div>
          )}
          {props.canLock && blocking && (
            <label className="fld-check cc-ack">
              <input type="checkbox" checked={ack} onChange={(e) => setAck(e.target.checked)} />
              Tôi đã xem các mục cần xử lý và vẫn khoá sổ (nhật ký ghi lại các mục chưa đạt lúc khoá).
            </label>
          )}
        </>
      )}
    </Dialog>
  );
}
