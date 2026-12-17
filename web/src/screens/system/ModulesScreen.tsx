import { useEffect, useState } from 'react';
import { Lock, RotateCcw, Save } from 'lucide-react';
import { MODULES_CHANGED } from '../../components/Shell';
import { confirmDialog, Empty, toast } from '../../components/ui';
import { errorText, get, put } from '../../lib/api';
import { currentCompany } from '../../lib/session';
import { plantsChanged, usePlants } from '../../lib/plants';

type Mod = { code: string; name: string; hint: string; requires: string[]; enabled: boolean; has_data: boolean; data: string };
type Data = { all: boolean; modules: Mod[]; packages: { code: string; name: string; modules: string[] }[] };

/** Phân hệ sử dụng của đơn vị đang làm việc (262): chọn gói hoặc từng phân hệ; phân hệ đã có số liệu thì khoá ở trạng thái bật. */
export function ModulesScreen() {
  const [d, setD] = useState<Data | null>(null);
  const [on, setOn] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const plants = usePlants();
  const [toll, setToll] = useState(false);
  useEffect(() => { get<{ enabled: boolean }>('/toll-orders/settings').then((r) => setToll(r.enabled), () => undefined); }, []);
  const [floor, setFloor] = useState(false);
  useEffect(() => { get<{ enabled: boolean }>('/shopfloor/settings').then((r) => setFloor(r.enabled), () => undefined); }, []);
  const load = () => get<Data>('/system/modules').then((x) => { setD(x); setOn(x.modules.filter((m) => m.enabled).map((m) => m.code)); }, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  if (!d) return <Empty text="Đang tải…" />;

  const name = (c: string) => d.modules.find((m) => m.code === c)?.name ?? c;
  /** Phân hệ đang bật có số liệu thì không tắt được; kéo theo phân hệ nó cần. */
  const locked = new Set(d.modules.filter((m) => m.enabled && m.has_data).flatMap((m) => [m.code, ...m.requires]));
  const same = (a: string[], b: string[]) => a.length === b.length && a.every((x) => b.includes(x));
  const before = d.modules.filter((m) => m.enabled).map((m) => m.code);
  const all = d.modules.map((m) => m.code);
  const dirty = !same(on, before);

  function toggle(m: Mod) {
    if (on.includes(m.code)) setOn(on.filter((c) => c !== m.code && !d!.modules.find((x) => x.code === c)!.requires.includes(m.code)));
    else setOn([...new Set([...on, m.code, ...m.requires])]);
  }
  /** Chọn gói: phân hệ đã có số liệu vẫn giữ bật. */
  const pick = (codes: string[]) => setOn([...new Set([...codes, ...locked])]);

  async function save() {
    const off = before.filter((c) => !on.includes(c));
    if (off.length && !(await confirmDialog(`Tắt ${off.map(name).join('; ')} ở ${currentCompany()?.name ?? 'đơn vị này'}? Màn hình và báo cáo của phân hệ bị ẩn với mọi người dùng của đơn vị. Bật lại lúc nào cũng được.`,
      { okText: 'Tắt và lưu' }))) return;
    setBusy(true);
    try {
      await put('/system/modules', { modules: same(on, all) ? null : on });
      toast('Đã lưu phân hệ sử dụng.');
      window.dispatchEvent(new Event(MODULES_CHANGED));
    } catch (e) {
      toast(errorText(e), 'error');
      await load();
    } finally {
      setBusy(false);
    }
  }

  async function multiPlant(enabled: boolean) {
    if (enabled && !(await confirmDialog('Bật nhiều nhà máy? Phần mềm lập một nhà máy mặc định nhận toàn bộ kho, trung tâm công việc, lệnh sản xuất đang có. Sau đó thêm nhà máy ở Giá thành › Nhà máy.', { okText: 'Bật' }))) return;
    setBusy(true);
    try {
      await put('/plants/settings', { enabled, costing: plants.costing });
      toast(enabled ? 'Đã bật nhiều nhà máy.' : 'Đã tắt nhiều nhà máy.');
      plantsChanged();
      window.dispatchEvent(new Event(MODULES_CHANGED));
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }

  async function tollOrders(enabled: boolean) {
    setBusy(true);
    try {
      await put('/toll-orders/settings', { enabled });
      setToll(enabled);
      toast(enabled ? 'Đã bật nhận gia công. Mở ở Giá thành › Nhận gia công.' : 'Đã tắt nhận gia công.');
      window.dispatchEvent(new Event(MODULES_CHANGED));
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }

  async function shopfloor(enabled: boolean) {
    setBusy(true);
    try {
      await put('/shopfloor/settings', { enabled });
      setFloor(enabled);
      toast(enabled ? 'Đã bật điều hành xưởng. Mở ở Giá thành › Điều hành xưởng.' : 'Đã tắt điều hành xưởng.');
      window.dispatchEvent(new Event(MODULES_CHANGED));
    } catch (e) { toast(errorText(e), 'error'); } finally { setBusy(false); }
  }

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={busy || !dirty} onClick={save} data-testid="mod-save"><Save size={15} /> Lưu</button>
        <button className="btn" disabled={busy || !dirty} onClick={() => setOn(before)}><RotateCcw size={14} /> Bỏ thay đổi</button>
        <span className="toolbar-sep" />
        <span className="muted">Chọn nhanh:</span>
        <div className="seg">
          <button className={same(on, all) ? 'on' : ''} onClick={() => setOn(all)} data-testid="mod-all">Tất cả</button>
          {d.packages.map((p) => (
          <button key={p.code} className={same(on, p.modules) ? 'on' : ''} onClick={() => pick(p.modules)} data-testid={`mod-pack-${p.code}`}>{p.name}</button>
          ))}
        </div>
        <span className="toolbar-sep" />
        <span className="muted small">Đang chọn {on.length} / {all.length} phân hệ</span>
      </div>
      <div className="split-fill page-pad">
        <div className="card">
          <div className="card-title">Luôn bật</div>
          <p className="muted">Kế toán tổng hợp, tiền, phải thu, phải trả, mua và bán theo hoá đơn, hoá đơn điện tử, kho, thuế, báo cáo tài chính, hệ thống.</p>
        </div>
        <div className="card">
          <div className="card-title">Bật khi cần</div>
          <div className="mod-list">
            {d.modules.map((m) => {
              const isOn = on.includes(m.code);
              const lock = isOn && locked.has(m.code);
              const by = lock && !m.has_data ? d.modules.find((x) => x.enabled && x.has_data && x.requires.includes(m.code)) : undefined;
              return (
                <label key={m.code} className={'fld-check mod-row' + (isOn ? ' is-on' : '')}>
                  <input type="checkbox" checked={isOn} disabled={lock || busy} onChange={() => toggle(m)} data-testid={`mod-${m.code}`} />
                  <span>
                    <b>{m.name}</b>
                    <small className="muted">{m.hint}</small>
                    {m.requires.length > 0 && <small className="muted">Cần bật cả {m.requires.map(name).join(', ')}.</small>}
                    {lock && <small className="mod-lock"><Lock size={11} /> Không tắt được: {by ? `${by.name} đang có số liệu và cần phân hệ này` : `đã có ${m.data}`}.</small>}
                  </span>
                </label>
              );
            })}
          </div>
        </div>
        <div className="card">
          <div className="card-title">Tính năng thêm, mặc định tắt</div>
          <p className="muted">Bật, tắt có hiệu lực ngay, không cần bấm Lưu.</p>
          <div className="mod-list">
            <label className={'fld-check mod-row' + (plants.enabled ? ' is-on' : '')}>
              <input type="checkbox" checked={plants.enabled} disabled={busy} onChange={(e) => void multiPlant(e.target.checked)} data-testid="mod-multi-plant" />
              <span><b>Nhiều nhà máy</b><small className="muted">Kho, máy, quy trình, hoạch định, giá thành theo từng nhà máy; điều chuyển hàng giữa các nhà máy. Dùng khi các nhà máy chung một sổ kế toán.</small>
                {plants.enabled && plants.plants.filter((p) => p.is_active).length > 1 && <small className="mod-lock"><Lock size={11} /> Đang dùng {plants.plants.filter((p) => p.is_active).length} nhà máy, gom về một mới tắt được.</small>}</span>
            </label>
            <label className={'fld-check mod-row' + (toll ? ' is-on' : '')}>
              <input type="checkbox" checked={toll} disabled={busy} onChange={(e) => void tollOrders(e.target.checked)} data-testid="mod-toll" />
              <span><b>Nhận gia công cho khách</b><small className="muted">Khách giao vật tư, đơn vị làm và thu tiền công: sổ vật tư của khách tách khỏi tồn kho, hoá đơn tiền công, quyết toán vật tư. Chiều ngược lại, thuê ngoài gia công, đã có sẵn ở phân hệ Kho.</small></span>
            </label>
            <label className={'fld-check mod-row' + (floor ? ' is-on' : '')}>
              <input type="checkbox" checked={floor} disabled={busy} onChange={(e) => void shopfloor(e.target.checked)} data-testid="mod-shopfloor" />
              <span><b>Điều hành xưởng</b><small className="muted">Máy tính bảng tại máy: công nhân đăng nhập bằng mã và PIN, bấm bắt đầu, kết thúc, báo số, dừng máy, gọi hỗ trợ; màn hình tổng xưởng; OEE. Hệ thống ghi giờ làm và sản lượng của từng công nhân: báo cho người lao động biết trước khi dùng.</small></span>
            </label>
          </div>
        </div>
      </div>
    </div>
  );
}
