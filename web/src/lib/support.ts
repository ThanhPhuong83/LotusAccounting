import { useEffect, useState } from 'react';

/** Thông tin hỗ trợ dùng chung (hotline, trang hướng dẫn) — /api/support, không cần đăng nhập. */
export type SupportInfo = { hotline: string | null; hotline_dial: string | null; hotline_note: string | null; guide_url: string | null; guide_label: string | null;
  support_email: string | null };

const EVENT = 'erp:support-changed';
let cache: Promise<SupportInfo | null> | null = null;

function load(): Promise<SupportInfo | null> {
  cache ??= fetch('/api/support', { cache: 'no-store' }).then((r) => (r.ok ? (r.json() as Promise<SupportInfo>) : null), () => null);
  return cache;
}

/** Gọi sau khi lưu thiết lập để footer / trang đăng nhập đọc lại. */
export function supportChanged() {
  cache = null;
  window.dispatchEvent(new Event(EVENT));
}

export function useSupport(): SupportInfo | null {
  const [info, setInfo] = useState<SupportInfo | null>(null);
  useEffect(() => {
    let alive = true;
    const read = () => load().then((x) => alive && setInfo(x));
    read();
    window.addEventListener(EVENT, read);
    return () => {
      alive = false;
      window.removeEventListener(EVENT, read);
    };
  }, []);
  return info;
}
