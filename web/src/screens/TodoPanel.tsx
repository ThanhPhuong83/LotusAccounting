import { useEffect, useState } from 'react';
import { AlertOctagon, AlertTriangle, CheckCircle2, ChevronRight, Info, ListChecks, RefreshCw } from 'lucide-react';
import { errorText, get } from '../lib/api';
import { fmtMoney } from '../lib/format';

// ================================================================ Việc cần làm hôm nay (dùng ở Tổng quan và màn riêng)

type Item = { key: string; severity: 'high' | 'warn' | 'info'; title: string; detail: string; count: number; amount: number | null; route: string };

const ICON = {
  high: <AlertOctagon size={16} />,
  warn: <AlertTriangle size={16} />,
  info: <Info size={16} />,
};

export function TodoPanel({ compact = false }: { compact?: boolean }) {
  const [items, setItems] = useState<Item[] | null>(null);
  const [err, setErr] = useState('');
  const load = () => {
    setErr('');
    get<{ items: Item[] }>('/todo').then((r) => setItems(r.items), (e) => setErr(errorText(e)));
  };
  useEffect(load, []);

  const shown = compact && items ? items.slice(0, 6) : items;
  return (
    <div className="card todo-card">
      <div className="card-title" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
        <ListChecks size={16} /> Việc cần làm
        {items && items.length > 0 && <span className="badge badge-warn">{items.length}</span>}
        <span className="grow" />
        {compact && items && items.length > 6 && <a className="link-btn" href="#/overview/todo">Xem tất cả</a>}
        <button className="icon-btn" title="Tải lại" onClick={load}><RefreshCw size={13} /></button>
      </div>
      {err && <div className="form-error">{err}</div>}
      {items === null && !err && <div className="muted small">Đang kiểm tra…</div>}
      {items?.length === 0 && (
        <div className="todo-clear"><CheckCircle2 size={18} /> Không có việc tồn đọng — chứng từ đã ghi sổ, công nợ trong hạn, chứng từ định kỳ đã lập đủ.</div>
      )}
      <ul className="todo-list">
        {shown?.map((i) => (
          <li key={i.key} className={'todo-' + i.severity}>
            <a href={`#/${i.route}`}>
              <span className="todo-icon">{ICON[i.severity]}</span>
              <span className="todo-main">
                <b>{i.title}</b>
                <small>{i.detail}</small>
              </span>
              {i.amount != null && i.amount > 0 && <span className="num todo-amount">{fmtMoney(i.amount)}</span>}
              <ChevronRight size={15} className="muted" />
            </a>
          </li>
        ))}
      </ul>
    </div>
  );
}

export function TodoScreen() {
  return (
    <div className="page-pad" style={{ maxWidth: 1100 }}>
      <TodoPanel />
      <div className="muted small" style={{ marginTop: 8 }}>
        Danh sách tự cập nhật theo số liệu: việc màu đỏ cần làm ngay (nợ quá hạn, hạn nộp thuế, hoá đơn điện tử lỗi), màu vàng nên làm trong tuần, màu xanh là nhắc việc.
        Bấm vào từng việc để mở màn xử lý.
      </div>
    </div>
  );
}
