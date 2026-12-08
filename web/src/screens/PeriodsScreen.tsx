import { useCallback, useEffect, useState } from 'react';
import { Lock, LockOpen } from 'lucide-react';
import { confirmDialog, toast } from '../components/ui';
import { errorText, get, put } from '../lib/api';
import { fmtDateTime } from '../lib/format';
import { can } from '../lib/session';

type Period = { month: number; is_locked: boolean; locked_at: string | null; locked_by_name: string | null; voucher_count: number };

export function PeriodsScreen() {
  const [year, setYear] = useState(new Date().getFullYear());
  const [rows, setRows] = useState<Period[]>([]);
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

  async function toggle(p: Period) {
    const lock = !p.is_locked;
    const ok = await confirmDialog(
      lock
        ? `Khoá sổ tháng ${p.month}/${year}? Sau khi khoá sẽ không thêm, sửa, xoá hay ghi sổ chứng từ trong tháng này được.`
        : `Mở khoá sổ tháng ${p.month}/${year}? Số liệu tháng này sẽ sửa được trở lại.`,
      { okText: lock ? 'Khoá sổ' : 'Mở khoá', danger: !lock },
    );
    if (!ok) return;
    try {
      await put(`/periods/${year}/${p.month}`, { locked: lock });
      toast(lock ? 'Đã khoá sổ.' : 'Đã mở khoá.');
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
        <span className="muted small">{canLock ? 'Khoá sổ tháng đã chốt số liệu để tránh sửa nhầm.' : 'Bạn chỉ có quyền xem. Kế toán trưởng mới khoá/mở khoá được.'}</span>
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
            <button className="btn btn-sm" disabled={!canLock} onClick={() => toggle(p)}>
              {p.is_locked ? <><LockOpen size={14} /> Mở khoá</> : <><Lock size={14} /> Khoá sổ</>}
            </button>
          </div>
        ))}
      </div>
    </div>
  );
}
