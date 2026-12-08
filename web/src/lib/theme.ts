/** Giao diện sáng / tối / theo hệ thống — lưu trên máy (localStorage), áp bằng html[data-theme]. */
export type ThemePref = 'light' | 'dark' | 'system';
const KEY = 'erp-theme';
const media = () => window.matchMedia('(prefers-color-scheme: dark)');

export function themePref(): ThemePref {
  const v = localStorage.getItem(KEY);
  return v === 'dark' || v === 'light' ? v : v === 'system' ? 'system' : 'light';
}

export function applyTheme(pref: ThemePref = themePref()) {
  const dark = pref === 'dark' || (pref === 'system' && media().matches);
  document.documentElement.dataset.theme = dark ? 'dark' : 'light';
}

export function setThemePref(pref: ThemePref) {
  localStorage.setItem(KEY, pref);
  applyTheme(pref);
}

/** Gọi một lần lúc khởi động: áp giao diện và theo dõi hệ thống đổi sáng/tối. */
export function initTheme() {
  applyTheme();
  media().addEventListener('change', () => themePref() === 'system' && applyTheme());
}
