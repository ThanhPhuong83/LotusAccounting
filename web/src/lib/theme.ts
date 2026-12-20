/**
 * Giao diện: sáng / tối / theo hệ thống (html[data-theme]) và TÔNG MÀU (bộ biến màu nhấn, thanh trên).
 * Lưu trên máy (localStorage). Tông màu dùng đúng 4 bộ của web HRM Scarlet Sails (ScarletSails.React/src/template.ts) —
 * sửa bên nào thì sửa cả bên kia để hai sản phẩm cùng màu.
 */
export type ThemePref = 'light' | 'dark' | 'system';
const KEY = 'erp-theme';
const SKIN_KEY = 'erp-skin';
const media = () => window.matchMedia('(prefers-color-scheme: dark)');

export type Skin = {
  key: string; label: string; topNav: string; topNav2: string; brand: string; primary: string; primaryLight: string; primaryOnDark: string; panelSoft: string;
};

export const SKINS: Skin[] = [
  { key: 'moss', label: 'Xanh rêu', topNav: '#1f2a16', topNav2: '#26331b', brand: '#6b7f3a', primary: '#55692e', primaryLight: '#f1f4e9', primaryOnDark: '#9bb366', panelSoft: '#f8f9f4' },
  { key: 'lotus', label: 'Scarlet Sails', topNav: '#0b111c', topNav2: '#101828', brand: '#0760c3', primary: '#0760c3', primaryLight: '#e8f1fd', primaryOnDark: '#3d8ef0', panelSoft: '#f8f8fa' },
  { key: 'slate', label: 'Graphite', topNav: '#1e293b', topNav2: '#1e293b', brand: '#475569', primary: '#475569', primaryLight: '#f1f5f9', primaryOnDark: '#7c8ba1', panelSoft: '#f8fafc' },
  { key: 'teal', label: 'Teal', topNav: '#134e4a', topNav2: '#134e4a', brand: '#0d9488', primary: '#0f766e', primaryLight: '#f0fdfa', primaryOnDark: '#14b8a6', panelSoft: '#f5fdfb' },
];

export function themePref(): ThemePref {
  const v = localStorage.getItem(KEY);
  return v === 'dark' || v === 'light' ? v : v === 'system' ? 'system' : 'light';
}

/** Tông đang chọn; tông lạ / đã bỏ → tông đầu (Xanh rêu). */
export function skinPref(): Skin {
  const k = localStorage.getItem(SKIN_KEY);
  return SKINS.find((s) => s.key === k) ?? SKINS[0];
}

const isDarkNow = (pref: ThemePref) => pref === 'dark' || (pref === 'system' && media().matches);

/** Biến màu theo tông + chế độ. Nền tối: màu nhấn pha sáng (primaryOnDark) để đủ tương phản; --primary-dark là màu CHỮ nhấn. */
export function skinVars(s: Skin, dark: boolean): Record<string, string> {
  const panel = '#1a1f26';
  return dark
    ? {
        '--top-nav': `color-mix(in srgb, ${s.topNav} 70%, #000000)`,
        '--top-nav-2': `color-mix(in srgb, ${s.topNav2} 70%, #000000)`,
        '--brand': s.brand,
        '--primary': `color-mix(in srgb, ${s.primary} 85%, ${s.primaryOnDark})`, // nền nút chính: chữ trắng đủ 4.5:1 với cả 4 tông
        '--primary-hover': `color-mix(in srgb, ${s.primary} 70%, ${s.primaryOnDark})`,
        '--primary-dark': `color-mix(in srgb, ${s.primaryOnDark} 75%, #ffffff)`,
        '--primary-light': `color-mix(in srgb, ${s.primaryOnDark} 16%, ${panel})`,
        '--primary-soft': `color-mix(in srgb, ${s.primaryOnDark} 28%, ${panel})`,
        '--primary-on-dark': s.primaryOnDark,
        '--row-hover': `color-mix(in srgb, ${s.primaryOnDark} 10%, ${panel})`,
        '--row-sel': `color-mix(in srgb, ${s.primaryOnDark} 24%, ${panel})`,
        '--row-total': `color-mix(in srgb, ${s.primaryOnDark} 14%, ${panel})`,
      }
    : {
        '--top-nav': s.topNav,
        '--top-nav-2': s.topNav2,
        '--brand': s.brand,
        '--primary': s.primary,
        '--primary-hover': `color-mix(in srgb, ${s.primary} 80%, #000000)`,
        '--primary-dark': `color-mix(in srgb, ${s.primary} 78%, #000000)`,
        '--primary-light': s.primaryLight,
        '--primary-soft': `color-mix(in srgb, ${s.primary} 20%, #ffffff)`,
        '--primary-on-dark': s.primaryOnDark,
        '--panel-soft': s.panelSoft,
        '--row-hover': `color-mix(in srgb, ${s.primary} 9%, #ffffff)`,
        '--row-sel': `color-mix(in srgb, ${s.primary} 20%, #ffffff)`,
        '--row-total': `color-mix(in srgb, ${s.primary} 10%, #ffffff)`,
      };
}

let applied: string[] = [];

export function applyTheme(pref: ThemePref = themePref(), skin: Skin = skinPref()) {
  const dark = isDarkNow(pref);
  const root = document.documentElement;
  root.dataset.theme = dark ? 'dark' : 'light';
  root.dataset.skin = skin.key;
  // Xoá biến của lần áp trước (vd --panel-soft chỉ đặt ở nền sáng) rồi đặt bộ mới.
  for (const k of applied) root.style.removeProperty(k);
  const vars = skinVars(skin, dark);
  for (const [k, v] of Object.entries(vars)) root.style.setProperty(k, v);
  applied = Object.keys(vars);
}

export function setThemePref(pref: ThemePref) {
  localStorage.setItem(KEY, pref);
  applyTheme(pref);
}

export function setSkinPref(key: string) {
  localStorage.setItem(SKIN_KEY, key);
  applyTheme();
}

/** Gọi một lần lúc khởi động: áp giao diện và theo dõi hệ thống đổi sáng/tối. */
export function initTheme() {
  applyTheme();
  media().addEventListener('change', () => themePref() === 'system' && applyTheme());
}
