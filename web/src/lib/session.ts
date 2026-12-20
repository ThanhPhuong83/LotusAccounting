export type Company = {
  id: number; code: string; name: string; tax_code?: string | null; address?: string | null; start_date: string;
  director?: string | null; chief_accountant?: string | null; cashier?: string | null;
};
export type User = { id: number; username: string; full_name: string; is_admin: boolean; permissions: string[] };
export type ScopeRef = { id: number; code: string; name: string };
/** Phạm vi dữ liệu của người dùng trong đơn vị đang làm việc (164); null ở từng chiều = không giới hạn chiều đó. */
export type DataScopeInfo = {
  company_id: number; restricted: boolean; warehouses: ScopeRef[] | null; stat_codes: ScopeRef[] | null; jobs: ScopeRef[] | null;
  /** Phân hệ đơn vị đã tắt (262) và các màn bị ẩn theo: mã màn hoặc nhóm mã (kết thúc bằng "/"); shown_screens = ngoại lệ trong nhóm. */
  modules_off?: string[]; hidden_screens?: string[]; shown_screens?: string[];
  /** Chức năng đơn vị đánh dấu phân hệ khác mặc định (319, screens/suites.ts). */
  screen_suites?: Record<string, string[]> | null;
};
export type Session = { token: string; expires: string; user: User; companies: Company[]; companyId: number | null; scope?: DataScopeInfo | null };

const KEY = 'erp.session';
const listeners = new Set<() => void>();
let current: Session | null = load();

function load(): Session | null {
  try {
    const raw = localStorage.getItem(KEY);
    if (!raw) return null;
    const s = JSON.parse(raw) as Session;
    if (new Date(s.expires).getTime() < Date.now()) return null;
    return s;
  } catch {
    return null;
  }
}

export function getSession() {
  return current;
}

export function setSession(s: Session | null) {
  current = s;
  if (s) localStorage.setItem(KEY, JSON.stringify(s));
  else localStorage.removeItem(KEY);
  listeners.forEach((l) => l());
}

export function subscribeSession(l: () => void) {
  listeners.add(l);
  return () => listeners.delete(l);
}

export function currentCompany(): Company | null {
  const s = current;
  if (!s) return null;
  return s.companies.find((c) => c.id === s.companyId) ?? null;
}

/** Có quyền; "a|b" = có một trong các quyền (màn dùng chung cho hai nhóm người, vd cổng nhà phân phối). */
export function can(perm: string) {
  const u = current?.user;
  return !!u && (u.is_admin || perm.split('|').some((p) => u.permissions.includes(p)));
}

/** Phạm vi dữ liệu đã nạp cho đơn vị đang làm việc (undefined = chưa nạp). */
export function dataScope(): DataScopeInfo | undefined {
  const s = current;
  return s?.scope && s.scope.company_id === s.companyId ? s.scope : undefined;
}

/** Phân hệ có đang bật ở đơn vị không (262). Mã: Domain/AppModules.cs. */
export function moduleOn(code: string) {
  return !dataScope()?.modules_off?.includes(code);
}

/** Màn thuộc phân hệ đơn vị đã tắt. */
export function screenHidden(key: string) {
  const s = dataScope();
  return !s?.shown_screens?.includes(key) && !!s?.hidden_screens?.some((h) => h === key || (h.endsWith('/') && key.startsWith(h)));
}

/** Người dùng bị giới hạn phạm vi dữ liệu trong đơn vị đang làm việc. */
export function restricted() {
  return !!dataScope()?.restricted;
}
