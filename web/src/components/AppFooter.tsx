import { useEffect, useState } from 'react';
import { BookOpen, Building, CalendarCheck, Lock, Mail, Phone, Search, User, Wifi, WifiOff } from 'lucide-react';
import { BACKGROUND, get } from '../lib/api';
import { fmtDate } from '../lib/format';
import { can, currentCompany, getSession } from '../lib/session';
import { useSupport, type SupportInfo } from '../lib/support';

type Period = { month: number; is_locked: boolean };

/** Hotline (bấm để gọi) và link hướng dẫn sử dụng (mở thẻ mới) — dùng ở footer và trang đăng nhập; chưa thiết lập thì không hiện. */
export function SupportLinks({ info, className = 'foot-item foot-keep', showNote = false }: { info: SupportInfo | null; className?: string; showNote?: boolean }) {
  if (!info) return null;
  return (
    <>
      {info.hotline && (
        <a className={className + ' foot-link'} href={`tel:${info.hotline_dial ?? info.hotline}`} data-testid="foot-hotline"
          title={info.hotline_note ? `Hotline hỗ trợ — ${info.hotline_note}` : 'Hotline hỗ trợ'}>
          <Phone size={12} /> Hotline <b>{info.hotline}</b>{info.hotline_note ? <span className={'foot-note' + (showNote ? '' : ' foot-hide-narrow')}> ({info.hotline_note})</span> : null}
        </a>
      )}
      {info.support_email && (
        <a className={className + ' foot-link'} href={`mailto:${info.support_email}`} data-testid="foot-email" title="Email hỗ trợ — bấm để soạn thư">
          <Mail size={12} /> {info.support_email}
        </a>
      )}
      {info.guide_url && (
        <a className={className + ' foot-link'} href={info.guide_url} target="_blank" rel="noopener noreferrer" data-testid="foot-guide" title={info.guide_url}>
          <BookOpen size={12} /> {info.guide_label ?? 'Hướng dẫn sử dụng'}
        </a>
      )}
    </>
  );
}

/** Phiên bản + năm bản quyền (dùng cả ở trang đăng nhập). */
export function AppCredit() {
  const built = new Date(__BUILD_TIME__);
  return (
    <span className="foot-credit" title={`Bản dựng ${built.toLocaleString('vi-VN')}`}>
      © {new Date().getFullYear()} Scarlet Sails ERP · Phiên bản {__APP_VERSION__}
    </span>
  );
}

/**
 * Thanh trạng thái cuối màn hình: đơn vị đang làm việc (mã, tên, MST), ngày bắt đầu dùng phần mềm, tình trạng khoá sổ năm nay, người đăng nhập; kết nối máy chủ
 * (hỏi /api/ping mỗi phút và theo sự kiện mạng của trình duyệt), phím tắt tìm nhanh, phiên bản. companyVer đổi khi chọn đơn vị khác.
 */
export function AppFooter({ companyVer }: { companyVer: number }) {
  const s = getSession();
  const company = currentCompany();
  const year = new Date().getFullYear();
  const [lockedTo, setLockedTo] = useState<number | null | undefined>(undefined);
  const [online, setOnline] = useState(true);
  const support = useSupport();
  const noSupport = !!support && !support.hotline && !support.guide_url && !support.support_email;

  useEffect(() => {
    if (!company || !can('voucher.view')) return setLockedTo(undefined);
    let alive = true;
    const load = () => get<Period[]>('/periods', { year }, BACKGROUND).then(
      (ps) => alive && setLockedTo(ps.filter((p) => p.is_locked).reduce<number | null>((m, p) => Math.max(m ?? 0, p.month), null)),
      () => alive && setLockedTo(undefined));
    load();
    const t = window.setInterval(load, 5 * 60_000);
    return () => {
      alive = false;
      window.clearInterval(t);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [company?.id, companyVer, year]);

  useEffect(() => {
    let alive = true;
    const ping = () => {
      if (!navigator.onLine) return setOnline(false);
      const ctl = new AbortController();
      const t = window.setTimeout(() => ctl.abort(), 8000);
      fetch('/api/ping', { signal: ctl.signal, cache: 'no-store' })
        .then((r) => alive && setOnline(r.ok), () => alive && setOnline(false))
        .finally(() => window.clearTimeout(t));
    };
    ping();
    const t = window.setInterval(ping, 60_000);
    window.addEventListener('online', ping);
    window.addEventListener('offline', ping);
    return () => {
      alive = false;
      window.clearInterval(t);
      window.removeEventListener('online', ping);
      window.removeEventListener('offline', ping);
    };
  }, []);

  return (
    <footer className="app-footer" data-testid="app-footer">
      {company && (
        <span className="foot-item" title={`Đơn vị đang làm việc: ${company.code} – ${company.name}${company.tax_code ? ` · MST ${company.tax_code}` : ''}`}>
          <Building size={12} /> <span className="foot-txt"><b>{company.code}</b> – {company.name}{company.tax_code ? ` · MST ${company.tax_code}` : ''}</span>
        </span>
      )}
      {company && (
        <span className="foot-item foot-xwide" title="Ngày bắt đầu dùng phần mềm (số dư đầu kỳ)">
          <CalendarCheck size={12} /> Bắt đầu dùng {fmtDate(company.start_date)}
        </span>
      )}
      {lockedTo !== undefined && (
        <a className="foot-item foot-wide foot-link" href="#/gl/periods" title="Tháng đã khoá sổ không thêm / sửa chứng từ được — bấm để mở Khoá sổ kỳ kế toán">
          <Lock size={12} /> <span className="foot-txt">{lockedTo ? `Đã khoá sổ đến tháng ${String(lockedTo).padStart(2, '0')}/${year}` : `Chưa khoá sổ tháng nào năm ${year}`}</span>
        </a>
      )}
      {s && (
        <span className="foot-item foot-wide" title={`Người đăng nhập: ${s.user.full_name}${s.user.is_admin ? ' (quản trị)' : ''}`}>
          <User size={12} /> <span className="foot-txt">{s.user.full_name}{s.user.is_admin ? ' (quản trị)' : ''}</span>
        </span>
      )}
      <span className="grow" />
      <SupportLinks info={support} />
      {noSupport && s?.user.is_admin && (
        <a className="foot-item foot-link foot-note" href="#/sys/support" title="Chưa có hotline / link hướng dẫn — bấm để thiết lập (chỉ quản trị thấy dòng này)">
          <Phone size={12} /> Thiết lập hotline, email, hướng dẫn
        </a>
      )}
      <span className={'foot-item foot-keep ' + (online ? 'foot-ok' : 'foot-err')} role="status" data-testid="foot-conn"
        title={online ? 'Đang kết nối máy chủ' : 'Không kết nối được máy chủ — số liệu chưa lưu có thể bị mất, kiểm tra mạng'}>
        {online ? <Wifi size={12} /> : <WifiOff size={12} />} {online ? 'Đã kết nối' : 'Mất kết nối máy chủ'}
      </span>
      <span className="foot-item foot-wide foot-keep" title="Ctrl K: tìm nhanh chức năng, báo cáo"><Search size={12} /> <kbd>Ctrl K</kbd></span>
      <AppCredit />
    </footer>
  );
}
