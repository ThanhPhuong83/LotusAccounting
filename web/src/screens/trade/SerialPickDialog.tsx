import { useEffect, useMemo, useState } from 'react';
import { Check, Hash } from 'lucide-react';
import { Dialog, toast } from '../../components/ui';
import { errorText, get } from '../../lib/api';

/**
 * Ghi serial cho một dòng (144). in: nhập mới (gõ / dán mỗi dòng một serial, hoặc tạo dãy); out: chọn serial đang ở kho xuất;
 * return: chọn serial đã bán cho khách (hàng bán bị trả lại).
 */
export function SerialPickDialog({ itemId, itemLabel, mode, warehouseId, date, voucherId, partnerId, quantity, value, onOk, onClose }: {
  itemId: number; itemLabel: string; mode: 'in' | 'out' | 'return'; warehouseId: number | null; date: string | null; voucherId: number | null;
  partnerId: number | null; quantity: number; value: string[]; onOk: (serials: string[]) => void; onClose: () => void;
}) {
  const [text, setText] = useState(value.join('\n'));
  const [avail, setAvail] = useState<string[] | null>(null);
  const [chosen, setChosen] = useState<Set<string>>(new Set(value));
  const [filter, setFilter] = useState('');
  const [gen, setGen] = useState({ prefix: '', from: 1, width: 4 });

  useEffect(() => {
    if (mode === 'in') return;
    get<string[]>('/serials/available', { itemId, warehouseId, date, voucherId, mode, partnerId: mode === 'return' ? partnerId : null })
      .then(setAvail, (e) => { toast(errorText(e), 'error'); setAvail([]); });
  }, [mode, itemId, warehouseId, date, voucherId, partnerId]);

  const typed = useMemo(() => text.split(/[\r\n,;\t]+/).map((s) => s.trim()).filter(Boolean), [text]);
  const list = mode === 'in' ? typed : [...chosen];
  const shown = (avail ?? []).filter((s) => !filter || s.toLowerCase().includes(filter.toLowerCase()));
  const toggle = (s: string) => setChosen((c) => { const n = new Set(c); if (n.has(s)) n.delete(s); else n.add(s); return n; });

  function scan(s: string) {
    const v = s.trim();
    if (!v) return;
    if (!(avail ?? []).includes(v)) return toast(`Serial ${v} không có trong danh sách chọn được.`, 'error');
    setChosen((c) => new Set(c).add(v));
    setFilter('');
  }

  function generate() {
    const need = Math.max(0, quantity - typed.length);
    if (need === 0) return toast('Đã đủ số serial.', 'error');
    const add = Array.from({ length: need }, (_, k) => `${gen.prefix}${String(gen.from + k).padStart(gen.width, '0')}`);
    setText([...typed, ...add].join('\n'));
  }

  const ok = list.length === quantity;
  return (
    <Dialog title={`Serial — ${itemLabel}`} onClose={onClose} width={620}
      footer={<>
        <span className={'small grow ' + (ok ? 'muted' : 'text-err')}>{list.length} / {quantity} serial{ok ? '' : ' — ghi sổ cần đủ serial bằng số lượng'}</span>
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" onClick={() => onOk(list)}><Check size={15} /> Chọn</button>
      </>}>
      {mode === 'in' ? (
        <div data-testid="serial-in">
          <div className="muted small" style={{ marginBottom: 6 }}>Mỗi dòng một serial (dán từ Excel / máy quét được).</div>
          <textarea className="inp" rows={10} style={{ width: '100%', fontFamily: 'monospace' }} value={text} onChange={(e) => setText(e.target.value)} />
          <div className="toolbar" style={{ marginTop: 6 }}>
            <span className="muted small">Tạo dãy:</span>
            <input className="inp" style={{ width: 110 }} placeholder="Tiền tố" value={gen.prefix} onChange={(e) => setGen({ ...gen, prefix: e.target.value })} />
            <input className="inp" style={{ width: 80 }} type="number" title="Số bắt đầu" value={gen.from} onChange={(e) => setGen({ ...gen, from: Number(e.target.value) || 0 })} />
            <input className="inp" style={{ width: 60 }} type="number" title="Số chữ số" value={gen.width} onChange={(e) => setGen({ ...gen, width: Number(e.target.value) || 0 })} />
            <button className="btn btn-sm" onClick={generate}><Hash size={14} /> Thêm cho đủ {quantity}</button>
          </div>
        </div>
      ) : (
        <div data-testid="serial-out">
          <input className="inp" style={{ width: '100%', marginBottom: 6 }} placeholder="Quét / gõ serial rồi Enter, hoặc lọc danh sách…" value={filter}
            onChange={(e) => setFilter(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && scan(filter)} autoFocus />
          {avail === null ? <div className="muted">Đang tải…</div> : avail.length === 0 ? (
            <div className="muted">{mode === 'return' ? 'Không có serial nào đã bán cho khách này.' : 'Kho xuất không còn serial nào của mặt hàng tới ngày chứng từ.'}</div>
          ) : (
            <div style={{ maxHeight: 320, overflowY: 'auto', display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: '2px 12px' }}>
              {shown.map((s) => (
                <label key={s} className="fld-check"><input type="checkbox" checked={chosen.has(s)} onChange={() => toggle(s)} /> {s}</label>
              ))}
            </div>
          )}
        </div>
      )}
    </Dialog>
  );
}
