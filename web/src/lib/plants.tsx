import { useEffect, useState } from 'react';
import { get } from './api';
import { getSession } from './session';

export type Plant = {
  id: number; code: string; name: string; address: string | null; note: string | null; is_default: boolean; is_active: boolean; job_id: number | null; job_code: string | null;
  material_warehouse_id: number | null; finished_warehouse_id: number | null; warehouses: { id: number; code: string }[]; work_centers: { id: number; code: string }[];
};
export type PlantInfo = { enabled: boolean; costing: boolean; plants: Plant[] };

const OFF: PlantInfo = { enabled: false, costing: true, plants: [] };
const CHANGED = 'erp-plants-changed';
let cache: { company: number; data: Promise<PlantInfo> } | null = null;

function load(): Promise<PlantInfo> {
  const company = getSession()?.companyId ?? 0;
  if (cache?.company !== company) {
    const data = get<PlantInfo>('/plants');
    cache = { company, data };
    data.catch(() => { cache = null; });
  }
  return cache!.data;
}

/** Gọi sau khi sửa nhà máy để mọi ô chọn nạp lại. */
export function plantsChanged() {
  cache = null;
  window.dispatchEvent(new Event(CHANGED));
}

/** Nhà máy của đơn vị (270). enabled = false khi đơn vị không bật: mọi ô nhà máy phải ẩn. */
export function usePlants(): PlantInfo {
  const [data, setData] = useState<PlantInfo>(OFF);
  useEffect(() => {
    let live = true;
    const read = () => { load().then((d) => { if (live) setData(d); }, () => undefined); };
    read();
    window.addEventListener(CHANGED, read);
    return () => { live = false; window.removeEventListener(CHANGED, read); };
  }, []);
  return data;
}

/** Ô lọc nhà máy trên thanh công cụ; không hiện khi đơn vị không bật. */
export function PlantFilter({ value, onChange, all = 'Mọi nhà máy' }: { value: number | null; onChange: (v: number | null) => void; all?: string }) {
  const { enabled, plants } = usePlants();
  if (!enabled) return null;
  return (
    <select className="inp tb-select" aria-label="Nhà máy" data-testid="plant-filter" value={value ?? ''} onChange={(e) => onChange(e.target.value ? Number(e.target.value) : null)}>
      <option value="">{all}</option>
      {plants.filter((p) => p.is_active || p.id === value).map((p) => <option key={p.id} value={p.id}>{p.code} – {p.name}</option>)}
    </select>
  );
}
