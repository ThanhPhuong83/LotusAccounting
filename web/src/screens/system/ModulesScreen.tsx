import { useEffect, useMemo, useState } from 'react';
import { ListChecks, Lock, RotateCcw, Save } from 'lucide-react';
import { MODULES_CHANGED } from '../../components/Shell';
import { confirmDialog, Empty, toast } from '../../components/ui';
import { errorText, get, put } from '../../lib/api';
import { currentCompany, screenHidden } from '../../lib/session';
import { plantsChanged, usePlants } from '../../lib/plants';
import { SCREENS } from '../registry';
import { alwaysShown, defaultSuites, SUITES, type SuiteKey } from '../suites';
import { SuiteMarks, type Marks, type MarkFilter } from './SuiteMarks';

type Mod = { code: string; name: string; hint: string; screens: string[]; requires: string[]; enabled: boolean; has_data: boolean; data: string };
type Data = { all: boolean; modules: Mod[]; packages: { code: string; name: string; modules: string[] }[]; suites: Marks };

/** Tính năng thêm (bật riêng, không nằm trong danh sách nhóm chức năng) và các màn của nó. */
const EXTRAS: { code: string; name: string; screens: string[] }[] = [
  { code: 'multi-plant', name: 'Nhiều nhà máy', screens: ['costing/plants', 'inventory/plant-transfers'] },
  { code: 'toll', name: 'Nhận gia công cho khách', screens: ['costing/toll-orders'] },
  { code: 'shopfloor', name: 'Điều hành xưởng', screens: ['costing/shopfloor', 'costing/oee', 'costing/worker-output'] },
];

/** Thẻ, bộ lọc đang xem: lưu xong màn nạp lại thì vẫn ở chỗ cũ. */
let view: { tab: 'use' | 'marks'; suite: SuiteKey | null; filter: MarkFilter } = { tab: 'use', suite: null, filter: { q: '', owner: '', only: '' } };

/** Phân hệ sử dụng của đơn vị đang làm việc: bật / tắt nhóm chức năng (262), đánh dấu chức năng thuộc Kế toán, DMS, WMS, MES (319). Nhóm đã có số liệu thì khoá ở trạng thái bật. */
export function ModulesScreen() {
  const [d, setD] = useState<Data | null>(null);
  const [on, setOn] = useState<string[]>([]);
  const [marks, setMarks] = useState<Marks>({});
  const [{ tab, suite, filter }, setViewState] = useState(view);
  const setView = (v: Partial<typeof view>) => { view = { ...view, ...v }; setViewState(view); };
  const [busy, setBusy] = useState(false);
  // Chức năng đánh dấu được (Tổng quan, Báo cáo, Trợ lý, Hệ thống luôn hiện nên không có). Tính lúc hiện màn: registry nạp tệp này trước khi có SCREENS.
  const markable = useMemo(() => SCREENS.filter((s) => !alwaysShown(s.key)), []);
  const plants = usePlants();
  const [toll, setToll] = useState(false);
  useEffect(() => { get<{ enabled: boolean }>('/toll-orders/settings').then((r) => setToll(r.enabled), () => undefined); }, []);
  const [floor, setFloor] = useState(false);
  useEffect(() => { get<{ enabled: boolean }>('/shopfloor/settings').then((r) => setFloor(r.enabled), () => undefined); }, []);
  const load = () => get<Data>('/system/modules').then((x) => { setD(x); setOn(x.modules.filter((m) => m.enabled).map((m) => m.code)); setMarks(x.suites); }, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, []);
  if (!d) return <Empty text="Đang tải…" />;

  const name = (c: string) => d.modules.find((m) => m.code === c)?.name ?? c;
  /** Phân hệ đang bật có số liệu thì không tắt được; kéo theo phân hệ nó cần. */
  const locked = new Set(d.modules.filter((m) => m.enabled && m.has_data).flatMap((m) => [m.code, ...m.requires]));
  const same = (a: string[], b: string[]) => a.length === b.length && a.every((x) => b.includes(x));
  const before = d.modules.filter((m) => m.enabled).map((m) => m.code);
  const all = d.modules.map((m) => m.code);
  const onDirty = !same(on, before);
  /** Đánh dấu vừa đổi so với bản đã lưu; null = về mặc định. */
  const changes: Record<string, SuiteKey[] | null> = {};
  for (const k of new Set([...Object.keys(marks), ...Object.keys(d.suites)]))
    if (!marks[k] || !d.suites[k] || !same(marks[k], d.suites[k])) changes[k] = marks[k] ?? null;
  const dirty = onDirty || Object.keys(changes).length > 0;

  /** Nhóm bật / tắt chứa chức năng; mã ghi đích danh thắng nhóm mã (như Domain/AppModules.cs). */
  const ownerOf = (key: string) => EXTRAS.find((x) => x.screens.includes(key)) ?? d!.modules.find((m) => m.screens.includes(key)) ?? d!.modules.find((m) => m.screens.some((s) => s.endsWith('/') && key.startsWith(s)));
  const suitesOf = (key: string) => marks[key] ?? defaultSuites(key);
  const ownCount: Record<string, number> = {};
  const ownSuites: Record<string, Set<SuiteKey>> = {};
  for (const s of markable) {
    const code = ownerOf(s.key)?.code ?? '';
    ownCount[code] = (ownCount[code] ?? 0) + 1;
    for (const x of suitesOf(s.key)) (ownSuites[code] ??= new Set()).add(x);
  }
  const inView = (code: string) => !suite || ownCount[code] === undefined || !!ownSuites[code]?.has(suite);
  /** Nhãn phân hệ của một nhóm chức năng + nút xem từng chức năng. */
  const owned = (code: string) => (ownCount[code] === undefined ? <small className="muted">Hiện ở mọi phân hệ.</small> : (
    <small className="mod-suites">
      {SUITES.filter((x) => ownSuites[code]?.has(x.key)).map((x) => <i key={x.key} className={`suite-tag suite-${x.key}`}>{x.title}</i>)}
      <button type="button" className="link-btn" onClick={(e) => { e.preventDefault(); setView({ tab: 'marks', filter: { q: '', owner: code, only: '' } }); }} data-testid={`mod-list-${code}`}>Xem {ownCount[code]} chức năng</button>
    </small>
  ));

  function toggle(m: Mod) {
    if (on.includes(m.code)) setOn(on.filter((c) => c !== m.code && !d!.modules.find((x) => x.code === c)!.requires.includes(m.code)));
    else setOn([...new Set([...on, m.code, ...m.requires])]);
  }
  /** Chọn gói: phân hệ đã có số liệu vẫn giữ bật. */
  const pick = (codes: string[]) => setOn([...new Set([...codes, ...locked])]);

  async function save() {
    const off = before.filter((c) => !on.includes(c));
    if (off.length && !(await confirmDialog(`Tắt ${off.map(name).join('; ')} ở ${currentCompany()?.name ?? 'đơn vị này'}? Màn hình và báo cáo của nhóm bị ẩn với mọi người dùng của đơn vị. Bật lại lúc nào cũng được.`,
      { okText: 'Tắt và lưu' }))) return;
    setBusy(true);
    try {
      if (onDirty) await put('/system/modules', { modules: same(on, all) ? null : on });
      if (Object.keys(changes).length) await put('/system/modules/suites', { changes });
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
        <button className="btn" disabled={busy || !dirty} onClick={() => { setOn(before); setMarks(d.suites); }}><RotateCcw size={14} /> Bỏ thay đổi</button>
        <div className="seg" role="group" aria-label="Phần thiết lập">
          <button className={tab === 'use' ? 'on' : ''} onClick={() => setView({ tab: 'use' })} data-testid="mod-tab-use">Bật, tắt chức năng</button>
          <button className={tab === 'marks' ? 'on' : ''} onClick={() => setView({ tab: 'marks' })} data-testid="mod-tab-marks"><ListChecks size={14} /> Chức năng thuộc phân hệ nào</button>
        </div>
        <span className="toolbar-sep" />
        <span className="muted">Phân hệ:</span>
        <div className="seg" role="group" aria-label="Xem theo phân hệ">
          <button className={suite ? '' : 'on'} onClick={() => setView({ suite: null })} data-testid="mod-suite-all">Tất cả</button>
          {SUITES.map((x) => <button key={x.key} className={suite === x.key ? 'on' : ''} title={x.hint} onClick={() => setView({ suite: x.key })} data-testid={`mod-suite-${x.key}`}>{x.title}</button>)}
        </div>
      </div>
      {tab === 'marks' ? (
        <SuiteMarks screens={markable} owners={[...d.modules, ...EXTRAS]} ownerOf={ownerOf} isOff={(k) => screenHidden(k)} suite={suite} saved={d.suites} marks={marks} onMarks={setMarks} disabled={busy}
          filter={filter} onFilter={(f) => setView({ filter: f })} />
      ) : (
      <div className="split-fill page-pad">
        <div className="card">
          <div className="card-title">Luôn bật</div>
          <p className="muted">Kế toán tổng hợp, tiền, phải thu, phải trả, mua và bán theo hoá đơn, hoá đơn điện tử, kho, thuế, báo cáo tài chính, hệ thống.</p>
        </div>
        <div className="card">
          <div className="card-title">Bật khi cần</div>
          <div className="mod-quick">
            <span className="muted">Chọn nhanh:</span>
            <div className="seg">
              <button className={same(on, all) ? 'on' : ''} onClick={() => setOn(all)} data-testid="mod-all">Tất cả</button>
              {d.packages.map((p) => (
                <button key={p.code} className={same(on, p.modules) ? 'on' : ''} onClick={() => pick(p.modules)} data-testid={`mod-pack-${p.code}`}>{p.name}</button>
              ))}
            </div>
            <span className="toolbar-sep" />
            <span className="muted small">Đang chọn {on.length} / {all.length} nhóm</span>
          </div>
          <div className="mod-list">
            {d.modules.filter((m) => inView(m.code)).map((m) => {
              const isOn = on.includes(m.code);
              const lock = isOn && locked.has(m.code);
              const by = lock && !m.has_data ? d.modules.find((x) => x.enabled && x.has_data && x.requires.includes(m.code)) : undefined;
              return (
                <label key={m.code} className={'fld-check mod-row' + (isOn ? ' is-on' : '')}>
                  <input type="checkbox" checked={isOn} disabled={lock || busy} onChange={() => toggle(m)} data-testid={`mod-${m.code}`} />
                  <span>
                    <b>{m.name}</b>
                    {owned(m.code)}
                    <small className="muted">{m.hint}</small>
                    {m.requires.length > 0 && <small className="muted">Cần bật cả {m.requires.map(name).join(', ')}.</small>}
                    {lock && <small className="mod-lock"><Lock size={11} /> Không tắt được: {by ? `${by.name} đang có số liệu và cần nhóm này` : `đã có ${m.data}`}.</small>}
                  </span>
                </label>
              );
            })}
          </div>
        </div>
        <div className="card">
          <div className="card-title">Tính năng thêm, mặc định tắt</div>
          <p className="muted">Bật, tắt có hiệu lực ngay, không cần bấm Lưu.{dirty && ' Lưu hoặc bỏ phần đang đổi ở trên trước.'}</p>
          <div className="mod-list">
            <label hidden={!inView('multi-plant')} className={'fld-check mod-row' + (plants.enabled ? ' is-on' : '')}>
              <input type="checkbox" checked={plants.enabled} disabled={busy || dirty} onChange={(e) => void multiPlant(e.target.checked)} data-testid="mod-multi-plant" />
              <span><b>Nhiều nhà máy</b>{owned('multi-plant')}<small className="muted">Kho, máy, quy trình, hoạch định, giá thành theo từng nhà máy; điều chuyển hàng giữa các nhà máy. Dùng khi các nhà máy chung một sổ kế toán.</small>
                {plants.enabled && plants.plants.filter((p) => p.is_active).length > 1 && <small className="mod-lock"><Lock size={11} /> Đang dùng {plants.plants.filter((p) => p.is_active).length} nhà máy, gom về một mới tắt được.</small>}</span>
            </label>
            <label hidden={!inView('toll')} className={'fld-check mod-row' + (toll ? ' is-on' : '')}>
              <input type="checkbox" checked={toll} disabled={busy || dirty} onChange={(e) => void tollOrders(e.target.checked)} data-testid="mod-toll" />
              <span><b>Nhận gia công cho khách</b>{owned('toll')}<small className="muted">Khách giao vật tư, đơn vị làm và thu tiền công: sổ vật tư của khách tách khỏi tồn kho, hoá đơn tiền công, quyết toán vật tư. Chiều ngược lại, thuê ngoài gia công, đã có sẵn ở phân hệ Kho.</small></span>
            </label>
            <label hidden={!inView('shopfloor')} className={'fld-check mod-row' + (floor ? ' is-on' : '')}>
              <input type="checkbox" checked={floor} disabled={busy || dirty} onChange={(e) => void shopfloor(e.target.checked)} data-testid="mod-shopfloor" />
              <span><b>Điều hành xưởng</b>{owned('shopfloor')}<small className="muted">Máy tính bảng tại máy: công nhân đăng nhập bằng mã và PIN, bấm bắt đầu, kết thúc, báo số, dừng máy, gọi hỗ trợ; màn hình tổng xưởng; OEE. Hệ thống ghi giờ làm và sản lượng của từng công nhân: báo cho người lao động biết trước khi dùng.</small></span>
            </label>
          </div>
        </div>
      </div>
      )}
    </div>
  );
}
