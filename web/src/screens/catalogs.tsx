import { useEffect, useState } from 'react';
import { get, post } from '../lib/api';
import { confirmDialog } from '../components/ui';
import { AssetActions } from './period/AssetActions';
import { OwnershipChangesButton } from './period/OwnershipChanges';
import { fmtDateTime, fmtMoney } from '../lib/format';
import { loadCatalog } from '../lib/catalog';
import { getSession, screenHidden, setSession, type Company } from '../lib/session';
import type { CatalogSpec, Row } from './CatalogScreen';
import type { MyPassword } from '../lib/password';
import { REPAYMENT_METHODS } from './cash/loanTypes';
import { ItemUnitsButton } from './inventory/ItemUnitsDialog';
import { StockLevelsButton } from './inventory/StockLevelsDialog';

const yes = (r: Row, k: string) => (r[k] ? 'Có' : '');

type Role = 'customer' | 'supplier' | 'employee';
const ROLE_TITLE: Record<Role, string> = { customer: 'Khách hàng', supplier: 'Nhà cung cấp', employee: 'Nhân viên' };

export function partnerCatalog(role: Role): CatalogSpec {
  return {
    key: 'partners.' + role,
    title: ROLE_TITLE[role],
    endpoint: '/partners',
    history: 'partners',
    filter: (r) => !!r['is_' + role],
    editPerm: 'cat.edit',
    invalidates: 'partners',
    attachments: 'partner',
    defaults: { is_customer: role === 'customer', is_supplier: role === 'supplier', is_employee: role === 'employee', is_active: true },
    columns: [
      { key: 'code', title: 'Mã', width: 110 },
      { key: 'name', title: 'Tên', width: 300 },
      { key: 'tax_code', title: 'Mã số thuế', width: 120 },
      { key: 'group_name', title: 'Nhóm', width: 140 },
      { key: 'address', title: 'Địa chỉ', width: 280 },
      { key: 'phone', title: 'Điện thoại', width: 120 },
      { key: 'contact_person', title: 'Người liên hệ', width: 150 },
      { key: 'email', title: 'Email', width: 180 },
      { key: 'is_customer', title: 'KH', type: 'bool', width: 50 },
      { key: 'is_supplier', title: 'NCC', type: 'bool', width: 50 },
      { key: 'is_employee', title: 'NV', type: 'bool', width: 50 },
      { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
    ],
    fields: [
      { key: 'code', label: 'Mã', required: true, placeholder: role === 'customer' ? 'VD: KH001' : role === 'supplier' ? 'VD: NCC001' : 'VD: NV001' },
      { key: 'name', label: 'Tên', required: true, span: 2 },
      { key: 'tax_code', label: 'Mã số thuế' },
      { key: 'id_card_no', label: 'Số CCCD / CMND', placeholder: 'Người bán là cá nhân' },
      {
        key: 'group_id', label: 'Nhóm', type: 'select',
        options: async () => (await get<Row[]>('/partner-groups')).map((g) => ({ value: String(g.id), code: String(g.code), label: String(g.name) })),
      },
      { key: 'address', label: 'Địa chỉ', span: 2 },
      { key: 'phone', label: 'Điện thoại' },
      { key: 'email', label: 'Email' },
      { key: 'contact_person', label: 'Người liên hệ' },
      { key: 'bank_account_no', label: 'Số tài khoản ngân hàng' },
      { key: 'bank_name', label: 'Tại ngân hàng', span: 2 },
      { key: 'payment_terms_days', label: 'Hạn thanh toán (ngày)', type: 'int' },
      { key: 'credit_limit', label: 'Hạn mức công nợ', type: 'money' },
      { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
      { key: 'is_customer', label: 'Là khách hàng', type: 'bool' },
      { key: 'is_supplier', label: 'Là nhà cung cấp', type: 'bool' },
      { key: 'is_employee', label: 'Là nhân viên', type: 'bool' },
      { key: 'qc_delivery', module: 'quality', label: 'Yêu cầu kiểm trước khi giao', type: 'bool', help: 'Mọi mặt hàng giao cho khách này phải kiểm đạt rồi mới ghi sổ phiếu giao.' },
      { key: 'is_active', label: 'Đang sử dụng', type: 'bool' },
    ],
  };
}

export const partnerGroupCatalog: CatalogSpec = {
  key: 'partner-groups',
  title: 'Nhóm khách hàng, nhà cung cấp',
  endpoint: '/partner-groups',
  history: 'partner_groups',
  editPerm: 'cat.edit',
  defaults: {},
  deleteWarning: (r) => (Number(r.partners) > 0
    ? <>Nhóm đang có <b>{Number(r.partners)}</b> đối tượng. Xoá nhóm thì các đối tượng này không còn nhóm: mất hạn mức nợ theo nhóm (khách chưa đặt hạn mức riêng sẽ không còn bị kiểm hạn mức). Nhóm đang dùng ở khuyến mại hoặc quy tắc chăm sóc khách thì không xoá được.</>
    : null),
  columns: [
    { key: 'code', title: 'Mã nhóm', width: 120 },
    { key: 'name', title: 'Tên nhóm', width: 300 },
    { key: 'credit_limit', title: 'Hạn mức nợ mỗi khách', type: 'money', width: 150 },
    { key: 'group_limit', title: 'Hạn mức chung cả nhóm', type: 'money', width: 160 },
    { key: 'partners', title: 'Số đối tượng', type: 'number', width: 110 },
  ],
  fields: [
    { key: 'code', label: 'Mã nhóm', required: true },
    { key: 'name', label: 'Tên nhóm', required: true, span: 2 },
    { key: 'credit_limit', label: 'Hạn mức nợ mỗi khách', type: 'money', help: 'Áp dụng cho khách trong nhóm chưa đặt hạn mức riêng.' },
    { key: 'group_limit', label: 'Hạn mức chung cả nhóm', type: 'money', help: 'Tổng nợ (dư nợ + đơn bán chưa lập hoá đơn) của mọi khách trong nhóm không vượt mức này.' },
  ],
};

export const bankCatalog: CatalogSpec = {
  key: 'banks',
  title: 'Tài khoản ngân hàng',
  endpoint: '/bank-accounts',
  history: 'bank_accounts',
  editPerm: 'cat.edit',
  invalidates: 'bank-accounts',
  defaults: { gl_account: '1121', currency: 'VND', is_active: true },
  columns: [
    { key: 'code', title: 'Mã', width: 90 },
    { key: 'account_no', title: 'Số tài khoản', width: 160 },
    { key: 'bank_name', title: 'Ngân hàng', width: 300 },
    { key: 'branch', title: 'Chi nhánh', width: 160 },
    { key: 'gl_account', title: 'TK kế toán', width: 90, align: 'center' },
    { key: 'gl_account_name', title: 'Tên TK', width: 200 },
    { key: 'currency', title: 'Loại tiền', width: 80, align: 'center' },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã', required: true, placeholder: 'VD: VCB' },
    { key: 'account_no', label: 'Số tài khoản', required: true },
    // TK 1121 tiền Việt, 1122 ngoại tệ, 1123 vàng gửi ngân hàng (máy chủ kiểm tra khớp TK ↔ loại tiền).
    { key: 'currency', label: 'Loại tiền / loại vàng', type: 'select', required: true,
      options: async () => (await loadCatalog('currencies')).map((c) => ({ value: c.code, label: c.kind === 'gold' ? `${c.name} — vàng tiền tệ (${c.unit ?? ''}, TK 1123)` : c.name })) },
    { key: 'bank_name', label: 'Ngân hàng', required: true, span: 2 },
    { key: 'branch', label: 'Chi nhánh' },
    {
      key: 'gl_account', label: 'TK kế toán (112x)', type: 'select', required: true,
      options: async () => (await loadCatalog('accounts')).filter((a) => a.code.startsWith('112') && a.is_detail).map((a) => ({ value: a.code, label: a.name })),
    },
    { key: 'is_active', label: 'Đang sử dụng', type: 'bool' },
  ],
};

const JOB_STATUS: Record<string, string> = { planned: 'Kế hoạch', active: 'Đang thực hiện', done: 'Hoàn thành', cancelled: 'Huỷ' };

export const jobCatalog: CatalogSpec = {
  key: 'jobs',
  title: 'Dự án, vụ việc, hợp đồng',
  endpoint: '/jobs',
  history: 'jobs',
  editPerm: 'cat.edit',
  invalidates: 'jobs',
  attachments: 'job',
  defaults: { is_active: true, status: 'active', contract_value: 0 },
  dialogWidth: 760,
  columns: [
    { key: 'code', title: 'Mã', width: 110 },
    { key: 'name', title: 'Tên dự án, vụ việc', width: 320 },
    { key: 'partner_name', title: 'Khách hàng', width: 220 },
    { key: 'manager', title: 'Phụ trách', width: 140 },
    { key: 'contract_value', title: 'Giá trị hợp đồng', type: 'money', width: 140, total: true },
    { key: 'status', title: 'Trạng thái', width: 120, value: (r) => JOB_STATUS[String(r.status)] ?? String(r.status ?? '') },
    { key: 'start_date', title: 'Bắt đầu', type: 'date', width: 100 },
    { key: 'end_date', title: 'Kết thúc', type: 'date', width: 100 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã', required: true },
    { key: 'name', label: 'Tên dự án, vụ việc', required: true, span: 2 },
    {
      key: 'partner_id', label: 'Khách hàng', type: 'select', span: 2,
      options: async () => (await loadCatalog('partners')).filter((p) => p.is_customer).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    },
    { key: 'manager', label: 'Người phụ trách' },
    { key: 'contract_value', label: 'Giá trị hợp đồng', type: 'money' },
    { key: 'status', label: 'Trạng thái', type: 'select', required: true, options: async () => Object.entries(JOB_STATUS).map(([value, label]) => ({ value, label })) },
    { key: 'is_active', label: 'Đang sử dụng', type: 'bool' },
    { key: 'start_date', label: 'Ngày bắt đầu', type: 'date' },
    { key: 'end_date', label: 'Ngày kết thúc', type: 'date' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

export const payrollMappingCatalog: CatalogSpec = {
  key: 'payroll-mappings',
  title: 'Bộ phận → TK chi phí lương',
  endpoint: '/payroll/mappings',
  history: 'payroll_mappings',
  editPerm: 'cat.edit',
  defaults: { expense_account: '6421' },
  dialogWidth: 620,
  columns: [
    { key: 'department', title: 'Bộ phận (đúng tên trong bảng lương HRM)', width: 300 },
    { key: 'expense_account', title: 'TK chi phí', width: 100, align: 'center' },
    { key: 'account_name', title: 'Tên tài khoản', width: 260 },
    { key: 'job_code', title: 'Dự án, vụ việc', width: 140 },
    { key: 'deduct_account', title: 'TK khấu trừ khác', width: 120, align: 'center', value: (r) => (r.deduct_account as string | null) ?? '3388' },
    { key: 'deduct_partner_code', title: 'Đối tượng khấu trừ', width: 140 },
  ],
  fields: [
    { key: 'department', label: 'Bộ phận', required: true, span: 2, help: 'Không phân biệt hoa thường, bỏ khoảng trắng thừa.' },
    {
      key: 'expense_account', label: 'TK chi phí', type: 'select', required: true,
      options: async () => (await loadCatalog('accounts')).filter((a) => a.is_detail && /^(154|241|622|627|641|642|811)/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    },
    {
      key: 'job_id', label: 'Dự án, vụ việc (nếu có)', type: 'select', span: 2,
      options: async () => (await loadCatalog('jobs')).map((j) => ({ value: String(j.id), code: j.code, label: j.name })),
    },
    {
      key: 'deduct_account', label: 'TK khấu trừ khác', type: 'select',
      help: 'Khoản khấu trừ khác của bộ phận (tạm ứng, bồi thường…). Để trống = 3388.',
      options: async () => (await loadCatalog('accounts')).filter((a) => a.is_detail && /^(141|1388|3388|3348)/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    },
    {
      key: 'deduct_partner_id', label: 'Đối tượng (TK theo dõi đối tượng, vd 141)', type: 'select',
      options: async () => (await loadCatalog('partners')).filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    },
  ],
};

export const loanCatalog: CatalogSpec = {
  key: 'loans',
  title: 'Khế ước vay',
  endpoint: '/loans',
  history: 'loan_contracts',
  editPerm: 'cat.edit',
  attachments: 'loan',
  defaults: { account: '3411', currency: 'VND', is_active: true, accrue_interest: true, repayment_method: 'none' },
  dialogWidth: 680,
  columns: [
    { key: 'code', title: 'Mã khế ước', width: 110 },
    { key: 'contract_no', title: 'Số hợp đồng', width: 130 },
    { key: 'lender_name', title: 'Bên cho vay', width: 220 },
    { key: 'account', title: 'TK vay', width: 80, align: 'center' },
    { key: 'currency', title: 'Loại tiền', width: 76, align: 'center' },
    { key: 'amount', title: 'Số tiền vay', type: 'money', decimals: 2, width: 140 },
    { key: 'interest_rate', title: 'Lãi suất %/năm', type: 'number', width: 100 },
    { key: 'start_date', title: 'Ngày vay', type: 'date', width: 95 },
    { key: 'end_date', title: 'Đáo hạn', type: 'date', width: 95 },
    { key: 'opening_balance', title: 'Dư nợ gốc đầu kỳ', type: 'money', decimals: 2, width: 140 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã khế ước', required: true },
    { key: 'contract_no', label: 'Số hợp đồng vay', span: 2 },
    {
      key: 'lender_id', label: 'Bên cho vay', type: 'select', span: 2,
      options: async () => (await loadCatalog('partners')).filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    },
    {
      key: 'account', label: 'TK vay', type: 'select', required: true,
      options: async () => (await loadCatalog('accounts')).filter((a) => a.is_detail && a.code.startsWith('341')).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    },
    {
      key: 'currency', label: 'Loại tiền', type: 'select', help: 'Vay ngoại tệ: số tiền, dư nợ, lãi theo nguyên tệ; giải ngân / trả gốc lập chứng từ cùng loại tiền.',
      options: async () => (await loadCatalog('currencies')).filter((c) => c.kind !== 'gold').map((c) => ({ value: c.code, code: c.code, label: c.name })),
    },
    { key: 'amount', label: 'Số tiền vay theo hợp đồng', type: 'money', decimals: 2 },
    { key: 'interest_rate', label: 'Lãi suất (%/năm)', type: 'money', decimals: 2 },
    { key: 'overdue_rate', label: 'Lãi suất quá hạn (%/năm)', type: 'money', decimals: 2, help: 'Áp dụng cho gốc trả chậm so với lịch; để trống = 150% lãi suất trong hạn.' },
    {
      key: 'late_interest_rate', label: 'Lãi chậm trả trên tiền lãi (%/năm)', type: 'money', decimals: 2,
      help: 'Tiền lãi đến hạn theo lịch mà chưa trả chịu thêm lãi này (tối đa 10%/năm); để trống = không tính.',
    },
    { key: 'opening_balance', label: 'Dư nợ gốc tại ngày bắt đầu dùng phần mềm', type: 'money', decimals: 2, help: 'Phần này chia số dư đầu kỳ TK 341 cho từng khế ước.' },
    { key: 'start_date', label: 'Ngày vay', type: 'date' },
    { key: 'end_date', label: 'Ngày đáo hạn', type: 'date' },
    {
      key: 'repayment_method', label: 'Cách trả nợ gốc', type: 'select', span: 2, help: 'Dùng để lập lịch trả nợ (Tiền › Lịch trả nợ vay).',
      options: async () => Object.entries(REPAYMENT_METHODS).map(([value, label]) => ({ value, label })),
    },
    { key: 'term_months', label: 'Số tháng vay', type: 'int' },
    { key: 'payment_day', label: 'Ngày trả nợ hằng tháng', type: 'int', help: 'Để trống = trùng ngày vay.' },
    { key: 'accrue_interest', label: 'Trích lãi vay cuối tháng (Nợ 635 / Có 335)', type: 'bool', span: 2 },
    {
      key: 'cap_exempt', label: 'Không áp dụng khống chế lãi vay 30% (điểm c khoản 3 Điều 16 NĐ 255/2026)', type: 'select', span: 3,
      help: 'Chỉ chọn khi khoản vay thuộc trường hợp được loại trừ; lãi vay của khế ước này không tính vào chi phí lãi vay chịu khống chế (Giao dịch liên kết).',
      options: async () => Object.entries(LOAN_CAP_EXEMPT).map(([value, label]) => ({ value, label })),
    },
    { key: 'is_active', label: 'Đang dùng', type: 'bool' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

/** Khoản vay không chịu khống chế lãi vay (điểm c khoản 3 Điều 16 Nghị định 255/2026/NĐ-CP) — khớp RelatedParty.CapExempt ở máy chủ. */
const LOAN_CAP_EXEMPT: Record<string, string> = {
  oda: 'Vay ODA / vay ưu đãi nước ngoài của Chính phủ cho doanh nghiệp vay lại',
  national_program: 'Vay thực hiện chương trình mục tiêu quốc gia (nông thôn mới, giảm nghèo bền vững)',
  social_project: 'Vay thực hiện dự án đầu tư an sinh xã hội của Nhà nước (tái định cư, nhà ở công nhân / sinh viên / xã hội, công cộng)',
};

/** Khế ước cho vay (121): cùng bảng khế ước, TK gốc 128x / 228x, lãi 515, lãi dự thu 1388. */
export const lendingCatalog: CatalogSpec = {
  key: 'lendings',
  title: 'Khế ước cho vay',
  endpoint: '/lendings',
  history: 'loan_contracts',
  editPerm: 'cat.edit',
  attachments: 'loan',
  defaults: { account: '1283', currency: 'VND', is_active: true, accrue_interest: true, repayment_method: 'none' },
  dialogWidth: 680,
  columns: [
    { key: 'code', title: 'Mã khế ước', width: 110 },
    { key: 'contract_no', title: 'Số hợp đồng', width: 130 },
    { key: 'lender_name', title: 'Bên vay', width: 220 },
    { key: 'account', title: 'TK cho vay', width: 90, align: 'center' },
    { key: 'currency', title: 'Loại tiền', width: 76, align: 'center' },
    { key: 'amount', title: 'Số tiền cho vay', type: 'money', decimals: 2, width: 140 },
    { key: 'interest_rate', title: 'Lãi suất %/năm', type: 'number', width: 100 },
    { key: 'start_date', title: 'Ngày cho vay', type: 'date', width: 95 },
    { key: 'end_date', title: 'Đáo hạn', type: 'date', width: 95 },
    { key: 'opening_balance', title: 'Dư nợ gốc đầu kỳ', type: 'money', decimals: 2, width: 140 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã khế ước', required: true },
    { key: 'contract_no', label: 'Số hợp đồng cho vay', span: 2 },
    {
      key: 'lender_id', label: 'Bên vay', type: 'select', span: 2,
      options: async () => (await loadCatalog('partners')).filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    },
    {
      key: 'account', label: 'TK cho vay', type: 'select', required: true, help: '1283 cho vay ngắn hạn, 2288 dài hạn.',
      options: async () => (await loadCatalog('accounts')).filter((a) => a.is_detail && /^(128|228)/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    },
    {
      key: 'currency', label: 'Loại tiền', type: 'select', help: 'Cho vay ngoại tệ: số tiền, dư nợ, lãi theo nguyên tệ; giải ngân / thu gốc lập chứng từ cùng loại tiền.',
      options: async () => (await loadCatalog('currencies')).filter((c) => c.kind !== 'gold').map((c) => ({ value: c.code, code: c.code, label: c.name })),
    },
    { key: 'amount', label: 'Số tiền cho vay theo hợp đồng', type: 'money', decimals: 2 },
    { key: 'interest_rate', label: 'Lãi suất (%/năm)', type: 'money', decimals: 2 },
    { key: 'overdue_rate', label: 'Lãi suất quá hạn (%/năm)', type: 'money', decimals: 2, help: 'Áp dụng cho gốc trả chậm so với lịch; để trống = 150% lãi suất trong hạn.' },
    {
      key: 'late_interest_rate', label: 'Lãi chậm trả trên tiền lãi (%/năm)', type: 'money', decimals: 2,
      help: 'Tiền lãi đến hạn theo lịch mà chưa trả chịu thêm lãi này (tối đa 10%/năm); để trống = không tính.',
    },
    { key: 'opening_balance', label: 'Dư nợ gốc tại ngày bắt đầu dùng phần mềm', type: 'money', decimals: 2, help: 'Phần này chia số dư đầu kỳ TK cho vay cho từng khế ước.' },
    { key: 'start_date', label: 'Ngày cho vay', type: 'date' },
    { key: 'end_date', label: 'Ngày đáo hạn', type: 'date' },
    {
      key: 'repayment_method', label: 'Cách trả nợ gốc', type: 'select', span: 2, help: 'Dùng để lập lịch thu nợ (Tiền › Lịch thu nợ cho vay).',
      options: async () => Object.entries(REPAYMENT_METHODS).map(([value, label]) => ({ value, label })),
    },
    { key: 'term_months', label: 'Số tháng cho vay', type: 'int' },
    { key: 'payment_day', label: 'Ngày thu nợ hằng tháng', type: 'int', help: 'Để trống = trùng ngày cho vay.' },
    { key: 'accrue_interest', label: 'Trích lãi dự thu cuối tháng (Nợ 1388 / Có 515)', type: 'bool', span: 2 },
    { key: 'is_active', label: 'Đang dùng', type: 'bool' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

export const HR_COST_CATEGORY: Record<string, string> = { canteen: 'Suất ăn ca', outsourcing: 'Lao động thuê ngoài', transport: 'Xe đưa đón' };

export const hrCostMappingCatalog: CatalogSpec = {
  key: 'hr-cost-mappings',
  title: 'Chi phí nhân sự từ HRM → TK',
  endpoint: '/hr-costs/mappings',
  history: 'hr_cost_mappings',
  editPerm: 'cat.edit',
  defaults: { expense_account: '6278', payable_account: '331' },
  dialogWidth: 620,
  columns: [
    { key: 'category', title: 'Loại chi phí', width: 180, value: (r) => HR_COST_CATEGORY[String(r.category)] ?? String(r.category) },
    { key: 'department', title: 'Bộ phận (mã TTCP HRM)', width: 170, value: (r) => (r.department as string | null) ?? '— mặc định —' },
    { key: 'expense_account', title: 'TK chi phí', width: 100, align: 'center' },
    { key: 'account_name', title: 'Tên tài khoản', width: 240 },
    { key: 'payable_account', title: 'TK phải trả', width: 100, align: 'center' },
    { key: 'partner_code', title: 'NCC mặc định', width: 130 },
    { key: 'job_code', title: 'Dự án, vụ việc', width: 130 },
  ],
  fields: [
    { key: 'category', label: 'Loại chi phí', type: 'select', required: true, options: async () => Object.entries(HR_COST_CATEGORY).map(([value, label]) => ({ value, label })) },
    { key: 'department', label: 'Bộ phận', help: 'Mã trung tâm chi phí bên HRM (như ở Bộ phận → TK chi phí lương). Để trống = TK mặc định của loại, dùng cho bộ phận chưa khai.' },
    {
      key: 'expense_account', label: 'TK chi phí', type: 'select', required: true,
      options: async () => (await loadCatalog('accounts')).filter((a) => a.is_detail && /^(154|241|622|627|641|642|811)/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    },
    {
      key: 'payable_account', label: 'TK phải trả', type: 'select', required: true, help: 'Thường là 331 — phải trả nhà cung cấp.',
      options: async () => (await loadCatalog('accounts')).filter((a) => a.is_detail && /^3/.test(a.code)).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    },
    {
      key: 'partner_id', label: 'Nhà cung cấp mặc định', type: 'select', span: 2,
      help: 'Dùng khi tên / mã số thuế nhà cung cấp HRM gửi không khớp đối tượng nào.',
      options: async () => (await loadCatalog('partners')).filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    },
    {
      key: 'job_id', label: 'Dự án, vụ việc (nếu có)', type: 'select', span: 2,
      options: async () => (await loadCatalog('jobs')).map((j) => ({ value: String(j.id), code: j.code, label: j.name })),
    },
  ],
};

/** Sau khi sửa đơn vị/người dùng: nạp lại danh sách đơn vị của phiên (đổi tên, thêm đơn vị mới). */
async function refreshSessionCompanies() {
  const s = getSession();
  if (!s) return;
  const me = await get<{ companies: Company[] }>('/auth/me');
  setSession({ ...s, companies: me.companies });
}

/** Gói chọn nhanh phân hệ (Domain/AppModules.cs giữ danh sách từng gói). */
export const MODULE_PACKAGES = [
  { code: 'basic', name: 'Kế toán + Kho', hint: 'kế toán, hoá đơn mua bán, kho, tài sản' },
  { code: 'trade', name: 'Thương mại', hint: 'thêm đơn hàng, giá, hợp đồng, bảo hành, kho nâng cao, CRM' },
  { code: 'factory', name: 'Nhà máy', hint: 'thêm đơn hàng, giá, hợp đồng, kho nâng cao, sản xuất, chất lượng, bảo trì' },
];

/** Nút sang màn khác; màn thuộc phân hệ đã tắt (262) thì không hiện. */
function GoTo({ k, children }: { k: string; children: string }) {
  return screenHidden(k) ? null : <button className="btn" onClick={() => (window.location.hash = '#/' + k)}>{children}</button>;
}

export const companyCatalog: CatalogSpec = {
  key: 'companies',
  title: 'Đơn vị',
  endpoint: '/companies',
  history: 'companies',
  editPerm: 'sys.admin',
  canDelete: false,
  defaults: { is_active: true, cost_by_warehouse: false, start_date: `${new Date().getFullYear()}-01-01`, package: 'all' },
  onSaved: refreshSessionCompanies,
  columns: [
    { key: 'code', title: 'Mã', width: 80 },
    { key: 'name', title: 'Tên đơn vị', width: 320 },
    { key: 'tax_code', title: 'Mã số thuế', width: 120 },
    { key: 'address', title: 'Địa chỉ', width: 280 },
    { key: 'start_date', title: 'Bắt đầu dùng', type: 'date', width: 110 },
    { key: 'director', title: 'Giám đốc', width: 150 },
    { key: 'chief_accountant', title: 'Kế toán trưởng', width: 150 },
    { key: 'is_active', title: 'Hoạt động', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã đơn vị', required: true },
    { key: 'name', label: 'Tên đơn vị', required: true, span: 2 },
    { key: 'tax_code', label: 'Mã số thuế' },
    { key: 'address', label: 'Địa chỉ', span: 2 },
    { key: 'phone', label: 'Điện thoại' },
    { key: 'email', label: 'Email' },
    { key: 'start_date', label: 'Ngày bắt đầu sử dụng', type: 'date', required: true },
    { key: 'director', label: 'Giám đốc' },
    { key: 'chief_accountant', label: 'Kế toán trưởng' },
    { key: 'cashier', label: 'Thủ quỹ' },
    {
      key: 'package', label: 'Phân hệ sử dụng', type: 'select', required: true, createOnly: true, span: 2,
      help: 'Phân hệ không chọn thì ẩn khỏi menu, báo cáo. Đổi từng phân hệ ở màn Phân hệ sử dụng.',
      options: async () => [{ value: 'all', label: 'Tất cả phân hệ' }, ...MODULE_PACKAGES.map((p) => ({ value: p.code, label: p.name, sub: p.hint }))],
    },
    {
      key: 'cost_by_warehouse', label: 'Tính giá xuất kho theo từng kho', type: 'bool',
      help: 'Bình quân / nhập trước xuất trước riêng từng kho; chuyển kho xuất theo giá kho đi. Đổi xong chạy lại Tính giá xuất kho các tháng chưa khoá.',
    },
    { key: 'is_active', label: 'Đang hoạt động', type: 'bool' },
  ],
};

type SodHit = { company_code: string; code: string; name: string; perm_a: string; perm_b: string; risk: string | null };

/** Cảnh báo xung đột quyền (phân tách nhiệm vụ — 164) trước khi lưu người dùng / vai trò: vẫn lưu được, nhật ký ghi lại cảnh báo. */
async function sodConfirm(body: { is_admin: boolean; role_id?: number | null; permissions?: string[]; company_ids?: number[] | null }, who: string) {
  let hits: SodHit[] = [];
  try {
    hits = await post<SodHit[]>('/sod/preview', body);
  } catch {
    return true;
  }
  if (!hits.length) return true;
  const byRule = new Map<string, { h: SodHit; companies: string[] }>();
  for (const h of hits) {
    const x = byRule.get(h.code) ?? { h, companies: [] };
    x.companies.push(h.company_code);
    byRule.set(h.code, x);
  }
  return confirmDialog(
    <div data-testid="sod-warning">
      <p>{who} vi phạm {byRule.size} quy tắc xung đột quyền:</p>
      <ul style={{ margin: '4px 0 8px 18px', maxHeight: 260, overflow: 'auto' }}>
        {[...byRule.values()].map(({ h, companies }) => (
          <li key={h.code}><b>{h.code}</b> {h.name} <span className="muted">({h.perm_a} + {h.perm_b}; đơn vị {companies.join(', ')})</span>{h.risk ? <div className="muted small">{h.risk}</div> : null}</li>
        ))}
      </ul>
      <p className="muted small">Vẫn lưu được — nhật ký hệ thống ghi lại cảnh báo. Ghi lý do chấp nhận rủi ro và biện pháp bù đắp ở Hệ thống → Phạm vi dữ liệu, xung đột quyền.</p>
    </div>,
    { title: 'Cảnh báo xung đột quyền', okText: 'Vẫn lưu' },
  );
}

/** Quy tắc + chính sách mật khẩu (184) — giữ trong phiên trang, nạp lại sau 60 giây. */
let pwInfo: { at: number; p: Promise<MyPassword> } | null = null;
function myPasswordInfo() {
  if (!pwInfo || Date.now() - pwInfo.at > 60_000) pwInfo = { at: Date.now(), p: get<MyPassword>('/auth/me/password') };
  return pwInfo.p;
}

export const userCatalog: CatalogSpec = {
  key: 'users',
  title: 'Người dùng',
  endpoint: '/users',
  history: 'users',
  editPerm: 'sys.admin',
  canDelete: false,
  defaults: { is_active: true, is_admin: false, role_id: null, company_ids: [], must_change_password: true },
  // Chính sách mật khẩu (184): mật khẩu do quản trị đặt (thêm mới / đặt lại) mặc định bắt đổi ở lần đăng nhập đầu — quản trị bỏ chọn được.
  loadDefaults: async () => ({ must_change_password: (await myPasswordInfo()).policy.force_change }),
  onFieldChange: async (key, value, values) => {
    if (key === 'password' && value && !values.password) return { must_change_password: (await myPasswordInfo()).policy.force_change };
  },
  onSaved: refreshSessionCompanies,
  confirmSave: (v) => (!v.is_active ? Promise.resolve(true) : sodConfirm({
    is_admin: !!v.is_admin, role_id: v.role_id ? Number(v.role_id) : null,
    company_ids: v.is_admin ? null : ((v.company_ids as unknown[]) ?? []).map(Number),
  }, 'Người dùng này')),
  columns: [
    { key: 'username', title: 'Tên đăng nhập', width: 140 },
    { key: 'full_name', title: 'Họ tên', width: 200 },
    { key: 'email', title: 'Email', width: 200 },
    { key: 'role_name', title: 'Vai trò', width: 150 },
    { key: 'is_admin', title: 'Quản trị', type: 'bool', width: 80, value: (r) => r.is_admin, render: (r) => yes(r, 'is_admin') },
    { key: 'company_codes', title: 'Đơn vị được vào', width: 160 },
    { key: 'last_login_at', title: 'Đăng nhập gần nhất', width: 150, value: (r) => fmtDateTime(r.last_login_at) },
    { key: 'login_state', title: 'Đăng nhập', width: 150,
      value: (r) => (r.locked ? (r.locked_until ? `Khoá đến ${fmtDateTime(r.locked_until)}` : 'Khoá — chờ mở khoá') : r.online ? 'Đang online' : ''),
      cellClass: (r) => (r.locked ? 'text-err' : undefined) },
    { key: 'must_change_password', title: 'Phải đổi mật khẩu', type: 'bool', width: 110 },
    { key: 'password_changed_at', title: 'Đổi mật khẩu lần cuối', width: 150, value: (r) => fmtDateTime(r.password_changed_at) },
    { key: 'is_active', title: 'Hoạt động', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'username', label: 'Tên đăng nhập', required: true },
    { key: 'full_name', label: 'Họ tên', required: true },
    { key: 'email', label: 'Email' },
    { key: 'password', label: 'Mật khẩu', type: 'password', required: true, help: 'Theo chính sách mật khẩu.', helpAsync: async () => (await myPasswordInfo()).rules },
    { key: 'must_change_password', label: 'Bắt đổi mật khẩu ở lần đăng nhập tới', type: 'bool', span: 2 },
    {
      key: 'role_id', label: 'Vai trò', type: 'select',
      options: async () => (await get<Row[]>('/roles')).map((r) => ({ value: String(r.id), code: String(r.code), label: String(r.name) })),
    },
    { key: 'is_admin', label: 'Quản trị hệ thống (mọi quyền, mọi đơn vị)', type: 'bool', span: 2 },
    { key: 'is_active', label: 'Đang hoạt động', type: 'bool' },
    {
      key: 'company_ids', label: 'Được làm việc với đơn vị', type: 'multi', span: 3,
      options: async () => (await get<Row[]>('/companies')).map((c) => ({ value: String(c.id), label: `${c.code} - ${c.name}` })),
    },
  ],
};

export const roleCatalog: CatalogSpec = {
  key: 'roles',
  title: 'Vai trò',
  endpoint: '/roles',
  history: 'roles',
  editPerm: 'sys.admin',
  defaults: { permissions: [] },
  dialogWidth: 640,
  confirmSave: (v) => sodConfirm({ is_admin: false, permissions: (v.permissions as string[]) ?? [], company_ids: null }, 'Vai trò này'),
  columns: [
    { key: 'code', title: 'Mã', width: 100 },
    { key: 'name', title: 'Tên vai trò', width: 220 },
    { key: 'permissions', title: 'Quyền', width: 460, value: (r) => (r.permissions as string[]).join(', ') },
    { key: 'user_count', title: 'Số người dùng', type: 'number', decimals: 0, width: 110 },
    { key: 'is_system', title: 'Mặc định', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã vai trò', required: true, lockOnEdit: true },
    { key: 'name', label: 'Tên vai trò', required: true, span: 2 },
    {
      key: 'permissions', label: 'Quyền', type: 'multi', span: 3,
      options: async () => (await get<{ code: string; name: string }[]>('/permissions')).map((p) => ({ value: p.code, label: p.name, sub: p.code })),
      help: 'Có "Xem sổ sách, báo cáo" thì nên chọn kèm "Xem danh mục" — thiếu thì ô lọc Tài khoản, Đối tượng, Mặt hàng, Kho của báo cáo để trống.',
    },
  ],
};

// ---------------------------------------------------------------- hàng hoá, kho

export const ITEM_TYPE_LABEL: Record<string, string> = {
  goods: 'Hàng hoá', material: 'Nguyên vật liệu', finished: 'Thành phẩm', tool: 'Công cụ dụng cụ', service: 'Dịch vụ',
};

const detailAccounts = (prefixes: string[]) => async () =>
  (await loadCatalog('accounts'))
    .filter((a) => a.is_detail && a.is_active && prefixes.some((p) => a.code.startsWith(p)))
    .map((a) => ({ value: a.code, label: a.name }));

export const SUPPLY_TYPE_LABEL: Record<string, string> = { auto: 'Tự động', buy: 'Mua', make: 'Sản xuất' };

export const COST_METHOD_LABEL: Record<string, string> = { average: 'Bình quân', fifo: 'Nhập trước xuất trước', specific: 'Đích danh' };

export const itemCatalog: CatalogSpec = {
  key: 'items',
  title: 'Mặt hàng, vật tư',
  endpoint: '/items',
  history: 'items',
  editPerm: 'cat.edit',
  invalidates: 'items',
  dialogWidth: 820,
  toolbar: (sel) => <><ItemUnitsButton sel={sel} /><StockLevelsButton sel={sel} /></>,
  defaults: {
    unit: 'Cái', item_type: 'goods', group_id: null, vat_rate: 10, sale_price: 0, purchase_price: 0, min_stock: 0, max_stock: 0, supplier_id: null, is_active: true, cost_method: 'average',
    track_serial: false, qc_required: false, qc_delivery: false, warranty_months: 0, lead_time_days: 0, min_order_qty: 0, order_multiple: 0, supply_type: 'auto',
    inventory_account: '', revenue_account: '', cogs_account: '', expense_account: '',
  },
  columns: [
    { key: 'code', title: 'Mã hàng', width: 100 },
    { key: 'name', title: 'Tên hàng', width: 280 },
    { key: 'unit', title: 'ĐVT', width: 70 },
    { key: 'item_type', title: 'Loại', width: 130, value: (r) => ITEM_TYPE_LABEL[String(r.item_type)] ?? '' },
    { key: 'group_name', title: 'Nhóm', width: 160 },
    { key: 'sale_price', title: 'Giá bán', type: 'money', width: 120 },
    { key: 'purchase_price', title: 'Giá mua', type: 'money', width: 120 },
    { key: 'vat_rate', title: 'Thuế GTGT', width: 84, align: 'center', value: (r) => (r.vat_rate === null ? 'KCT' : `${r.vat_rate}%`) },
    { key: 'min_stock', title: 'Tồn tối thiểu', type: 'number', decimals: 0, width: 100 },
    { key: 'max_stock', title: 'Tồn tối đa', type: 'number', decimals: 0, width: 90 },
    { key: 'supplier_name', title: 'NCC thường mua', width: 180 },
    { key: 'cost_method', title: 'Tính giá xuất', width: 120, value: (r) => COST_METHOD_LABEL[String(r.cost_method)] ?? '' },
    { key: 'track_serial', module: 'stock-plus', title: 'Serial', type: 'bool', width: 70 },
    { key: 'warranty_months', module: 'service', title: 'Bảo hành (tháng)', type: 'number', decimals: 0, width: 100 },
    { key: 'qc_required', module: 'quality', title: 'Kiểm tra khi nhập', type: 'bool', width: 90 },
    { key: 'supply_type', module: 'planning', title: 'Cung ứng (MRP)', width: 110, value: (r) => SUPPLY_TYPE_LABEL[String(r.supply_type)] ?? '' },
    { key: 'lead_time_days', module: 'planning', title: 'Thời gian mua / SX (ngày)', type: 'number', decimals: 0, width: 110 },
    { key: 'inventory_account', title: 'TK kho', width: 70, align: 'center' },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã hàng', required: true, placeholder: 'VD: BAN01' },
    { key: 'name', label: 'Tên hàng', required: true, span: 2 },
    {
      key: 'item_type', label: 'Loại', type: 'select', required: true,
      options: async () => Object.entries(ITEM_TYPE_LABEL).map(([value, label]) => ({ value, label })),
    },
    { key: 'unit', label: 'Đơn vị tính', required: true },
    {
      key: 'group_id', label: 'Nhóm hàng', type: 'select',
      options: async () => (await loadCatalog('item-groups')).filter((g) => g.is_active).map((g) => ({ value: String(g.id), code: g.code, label: g.name })),
    },
    { key: 'sale_price', label: 'Giá bán', type: 'money' },
    { key: 'purchase_price', label: 'Giá mua (dùng khi chưa có giá vốn)', type: 'money' },
    {
      key: 'vat_rate', label: 'Thuế suất GTGT', type: 'select', help: 'Để trống = không chịu thuế (KCT).',
      options: async () => [0, 5, 8, 10].map((r) => ({ value: String(r), label: `${r}%` })),
    },
    {
      key: 'excise_rate', module: 'special-tax', label: 'Thuế suất TTĐB (%)', type: 'money', decimals: 2,
      help: 'Hàng chịu thuế tiêu thụ đặc biệt (rượu, bia, thuốc lá, ô tô, nước ngọt…): khi bán tự tách thuế TTĐB khỏi doanh thu. Để trống = không chịu TTĐB.',
    },
    { key: 'min_stock', label: 'Tồn tối thiểu', type: 'int', help: 'Mức chung cả đơn vị: tồn + đang đặt mua − đã nhận đặt bán dưới mức này thì vào Gợi ý đặt hàng. Mức riêng từng kho khai ở nút Tồn tối thiểu theo kho.' },
    { key: 'max_stock', label: 'Tồn tối đa', type: 'int', help: 'Gợi ý đặt bù lên mức này; 0 = đặt bù lên tồn tối thiểu.' },
    {
      key: 'supplier_id', label: 'Nhà cung cấp thường mua', type: 'select', help: 'Để trống = lấy NCC của lần mua gần nhất.',
      options: async () => (await loadCatalog('partners')).filter((p) => p.is_active && p.is_supplier).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    },
    {
      key: 'cost_method', label: 'Tính giá xuất kho', type: 'select', required: true,
      help: 'Đích danh: khi xuất phải chọn lô nhập. Đổi cách tính thì chạy lại Tính giá xuất kho các tháng chưa khoá.',
      options: async () => Object.entries(COST_METHOD_LABEL).map(([value, label]) => ({ value, label })),
    },
    {
      key: 'track_expiry', module: 'stock-plus', label: 'Theo dõi hạn dùng theo lô', type: 'bool',
      help: 'Dược phẩm, thực phẩm…: nhập hàng ghi số lô + hạn dùng. Tính giá đích danh: xuất chọn lô (gợi ý hết hạn sớm nhất), không bán lô hết hạn. Cách tính khác: lô còn tồn suy theo nhập trước xuất trước.',
    },
    {
      key: 'track_lot', module: 'stock-plus', label: 'Theo dõi lô (truy xuất, thu hồi)', type: 'bool',
      help: 'Mỗi lần nhập là một lô có số lô (ghi tay, trống thì tự sinh theo mẫu ở Tuỳ chọn đơn vị); mọi lần xuất, chuyển kho, kiểm kê thiếu, xuất NVL phải chọn lô (gợi ý hết hạn sớm nhất / nhập trước). Giá xuất kho vẫn theo cách tính ở trên. Dùng để truy xuất lô và thu hồi sản phẩm. Chỉ bật / tắt khi mặt hàng chưa có phát sinh kho.',
    },
    {
      key: 'track_serial', module: 'stock-plus', label: 'Theo dõi số serial', type: 'bool',
      help: 'Máy móc, thiết bị điện tử…: nhập / xuất / chuyển kho / trả lại phải ghi đủ số serial (số serial = số lượng) mới ghi sổ được; tra cứu serial, bảo hành theo serial. Chỉ bật cho mặt hàng chưa có phát sinh kho.',
    },
    {
      key: 'qc_required', module: 'quality', label: 'Kiểm tra chất lượng khi nhập', type: 'bool',
      help: 'Ghi sổ phiếu nhập (loại chọn ở Tuỳ chọn) sinh phiếu kiểm tra chất lượng theo kế hoạch kiểm của mặt hàng / nhóm; hàng chờ kiểm và không đạt bị khoá, không xuất được đến khi kết luận / xử lý. Không áp dụng cho dịch vụ.',
    },
    { key: 'qc_delivery', module: 'quality', label: 'Kiểm trước khi giao', type: 'bool', help: 'Hoá đơn kiêm xuất kho, phiếu giao hàng có mặt hàng này phải lưu nháp, kiểm đạt ở Kiểm công đoạn, giao hàng rồi mới ghi sổ được.' },
    { key: 'warranty_months', module: 'service', label: 'Bảo hành (tháng)', type: 'int', help: 'Hạn bảo hành tính từ ngày bán / giao hàng; 0 = không bảo hành.' },
    {
      key: 'supply_type', module: 'planning', label: 'Cách cung ứng (hoạch định nhu cầu vật tư)', type: 'select', required: true,
      help: 'Tự động: có định mức NVL thì sản xuất, không thì mua. Tồn an toàn khi hoạch định = tồn tối thiểu.',
      options: async () => Object.entries(SUPPLY_TYPE_LABEL).map(([value, label]) => ({ value, label })),
    },
    { key: 'lead_time_days', module: 'planning', label: 'Thời gian mua / sản xuất (ngày)', type: 'int', help: 'Ngày phải đặt mua / bắt đầu sản xuất = ngày cần − số ngày này.' },
    { key: 'fence_days', module: 'planning', label: 'Số ngày giữ nguyên kế hoạch', type: 'int', help: 'Trong số ngày này tính từ ngày chạy, hoạch định không tự đề xuất mặt hàng này. Để trống: theo đơn vị; 0: không giữ.' },
    { key: 'min_order_qty', module: 'orders', label: 'SL đặt tối thiểu', type: 'money', decimals: 3, help: 'Lệnh dự kiến không nhỏ hơn số này; 0 = đặt đúng số thiếu.' },
    { key: 'order_multiple', module: 'orders', label: 'Bội số đặt', type: 'money', decimals: 3, help: 'Làm tròn lên theo bội số (thùng, kiện…); 0 = không làm tròn.' },
    { key: 'barcode', label: 'Mã vạch' },
    {
      key: 'no_promotion', module: 'pricing', label: 'Không được khuyến mại', type: 'bool',
      help: 'Hàng hoá không được dùng để khuyến mại / không được khuyến mại theo quy định (rượu, thuốc lá, sữa thay thế sữa mẹ, thuốc kê đơn…): không khai chương trình khuyến mại cho mặt hàng này, Áp khuyến mại bỏ qua dòng của mặt hàng.',
    },
    { key: 'inventory_account', label: 'TK kho (để trống = theo loại)', type: 'select', options: detailAccounts(['15']) },
    { key: 'revenue_account', label: 'TK doanh thu', type: 'select', options: detailAccounts(['511', '711']) },
    { key: 'cogs_account', label: 'TK giá vốn', type: 'select', options: detailAccounts(['632']) },
    { key: 'expense_account', label: 'TK chi phí (dịch vụ mua vào)', type: 'select', options: detailAccounts(['15', '24', '62', '63', '64', '81']) },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 2 },
    { key: 'is_active', label: 'Đang sử dụng', type: 'bool' },
  ],
};

export const itemGroupCatalog: CatalogSpec = {
  key: 'item-groups',
  title: 'Nhóm hàng',
  endpoint: '/item-groups',
  history: 'item_groups',
  editPerm: 'cat.edit',
  invalidates: 'item-groups',
  dialogWidth: 560,
  defaults: { is_active: true },
  columns: [
    { key: 'code', title: 'Mã nhóm', width: 110 },
    { key: 'name', title: 'Tên nhóm', width: 320 },
    { key: 'item_count', title: 'Số mặt hàng', type: 'number', decimals: 0, width: 110 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã nhóm', required: true },
    { key: 'name', label: 'Tên nhóm', required: true, span: 2 },
    { key: 'is_active', label: 'Đang sử dụng', type: 'bool' },
  ],
};

export const warehouseCatalog: CatalogSpec = {
  key: 'warehouses',
  title: 'Kho',
  endpoint: '/warehouses',
  history: 'warehouses',
  editPerm: 'cat.edit',
  invalidates: 'warehouses',
  dialogWidth: 620,
  defaults: { is_active: true },
  columns: [
    { key: 'code', title: 'Mã kho', width: 100 },
    { key: 'name', title: 'Tên kho', width: 260 },
    { key: 'plant_code', module: 'multi-plant', title: 'Nhà máy', width: 90 },
    { key: 'address', title: 'Địa chỉ', width: 300 },
    { key: 'keeper', title: 'Thủ kho', width: 160 },
    { key: 'inventory_account', title: 'TK kho riêng', width: 96, align: 'center' },
    { key: 'partner_name', title: 'Đại lý / bên gia công', width: 180 },
    { key: 'is_subcontract', title: 'Tại bên gia công', type: 'bool', width: 96 },
    { key: 'bin_count', module: 'stock-plus', title: 'Số vị trí', type: 'number', decimals: 0, width: 80 },
    { key: 'require_bin', module: 'stock-plus', title: 'Bắt buộc vị trí', type: 'bool', width: 96 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  toolbar: () => <GoTo k="inventory/bins">Vị trí trong kho</GoTo>,
  fields: [
    { key: 'code', label: 'Mã kho', required: true },
    { key: 'name', label: 'Tên kho', required: true, span: 2 },
    { key: 'address', label: 'Địa chỉ', span: 2 },
    { key: 'keeper', label: 'Thủ kho' },
    {
      key: 'inventory_account', label: 'TK kho riêng (để trống = theo mặt hàng)', type: 'select', options: detailAccounts(['15']),
      help: 'Kho hàng gửi bán đại lý: chọn 157 — chuyển kho sang đây ghi Nợ 157 / Có 156, bán từ kho này giá vốn ghi Có 157. Kho tại bên gia công: để trống (giữ TK của NVL) hoặc chọn TK 154 theo quy định của đơn vị. Cần bật tính giá xuất theo từng kho.',
    },
    {
      key: 'partner_id', label: 'Đối tượng (đại lý nhận bán / bên gia công)', type: 'select',
      options: async () => (await loadCatalog('partners')).filter((p) => p.is_active).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    },
    {
      key: 'require_bin', module: 'stock-plus', label: 'Bắt buộc ghi vị trí (ngăn / kệ) trên phiếu nhập, xuất, chuyển', type: 'bool', span: 2,
      help: 'Khai báo vị trí ở danh mục Vị trí trong kho. Chứng từ nhập từ Excel / XML và lệnh lắp ráp cũng phải ghi; phiếu tự lập của tính giá thành, kiểm kê, gia công ngoài không bị chặn — hàng vào "chưa xếp vị trí".',
    },
    {
      key: 'is_subcontract', label: 'Kho tại bên gia công (NVL giao gia công ngoài)', type: 'bool', span: 2,
      help: 'Hàng ở kho này là NVL đang nằm ở bên nhận gia công (đối tượng của kho) — lệnh gia công ngoài giao / nhận lại NVL bằng phiếu chuyển kho sang kho này.',
    },
    { key: 'is_active', label: 'Đang sử dụng', type: 'bool' },
  ],
};

/** Vị trí trong kho (148): ngăn / kệ / ô theo kho — mã duy nhất trong kho. */
export const warehouseBinCatalog: CatalogSpec = {
  key: 'warehouse-bins',
  title: 'Vị trí trong kho',
  endpoint: '/warehouse-bins',
  history: 'warehouse_bins',
  editPerm: 'cat.edit',
  invalidates: ['warehouse-bins', 'warehouses'],
  dialogWidth: 600,
  defaults: { is_active: true },
  toolbar: () => (
    <>
      <GoTo k="inventory/bin-moves">Điều chuyển vị trí</GoTo>
      <GoTo k="inventory/bin-stock">Tồn kho theo vị trí</GoTo>
      <GoTo k="inventory/bin-import">Nhập từ Excel</GoTo>
    </>
  ),
  columns: [
    { key: 'warehouse_code', title: 'Kho', width: 90 },
    { key: 'code', title: 'Mã vị trí', width: 110 },
    { key: 'name', title: 'Tên / mô tả', width: 240 },
    { key: 'items', title: 'Số mặt hàng', type: 'number', decimals: 0, width: 96 },
    { key: 'quantity', title: 'Tổng số lượng', type: 'number', decimals: 3, width: 120 },
    { key: 'capacity', title: 'Sức chứa', type: 'number', decimals: 3, width: 100 },
    { key: 'free', title: 'Còn trống', type: 'number', decimals: 3, width: 100 },
    { key: 'fill_pct', title: '% đầy', type: 'number', decimals: 1, width: 72 },
    { key: 'capacity_block', title: 'Chặn khi đầy', type: 'bool', width: 96 },
    { key: 'note', title: 'Ghi chú', width: 220 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    {
      key: 'warehouse_id', label: 'Kho', type: 'select', required: true, span: 2,
      options: async () => (await loadCatalog('warehouses')).filter((w) => w.is_active).map((w) => ({ value: String(w.id), code: w.code, label: w.name })),
    },
    { key: 'code', label: 'Mã vị trí (vd K1-T2-O3)', required: true },
    { key: 'name', label: 'Tên / mô tả' },
    { key: 'capacity', label: 'Sức chứa (tổng số lượng)', type: 'money', decimals: 3,
      help: 'Cộng mọi mặt hàng theo đơn vị cơ bản; trống = không giới hạn' },
    { key: 'capacity_block', label: 'Chặn khi vượt sức chứa', type: 'bool', help: 'Không bật: chỉ hiện còn trống / đầy khi chọn vị trí' },
    { key: 'note', label: 'Ghi chú', span: 2 },
    { key: 'is_active', label: 'Đang sử dụng', type: 'bool' },
  ],
};

// ================================================================ Tài sản (đợt 3)

/** TSCĐ (Có 214x khi khấu hao) và CCDC / chi phí trả trước (Có 242 khi phân bổ). Cùng bảng fixed_assets, lọc theo kind. */
export function assetCatalog(kind: 'fixed' | 'tool'): CatalogSpec {
  const fixed = kind === 'fixed';
  return {
    key: 'assets.' + kind,
    title: fixed ? 'Tài sản cố định' : 'Công cụ dụng cụ, chi phí trả trước',
    endpoint: '/assets',
    history: 'fixed_assets',
    filter: (r) => r.kind === kind,
    editPerm: 'cat.edit',
    attachments: 'asset',
    dialogWidth: 820,
    defaults: fixed
      ? { kind, asset_account: '2112', dep_account: '2141', expense_account: '6424', months: 60, accumulated_opening: 0, prorate_by_day: true }
      : { kind, asset_account: '242', dep_account: null, expense_account: '6423', months: 12, accumulated_opening: 0, prorate_by_day: false, quantity: 1 },
    toolbar: (sel, reload) => <AssetActions sel={sel} kind={kind} reload={reload} />,
    columns: [
      { key: 'code', title: fixed ? 'Mã TSCĐ' : 'Mã CCDC', width: 96 },
      { key: 'name', title: fixed ? 'Tên tài sản' : 'Tên công cụ, khoản chi phí', width: 250 },
      { key: 'category', title: 'Nhóm', width: 120 },
      { key: 'department', title: 'Bộ phận sử dụng', width: 130 },
      ...(fixed ? [] : [
        { key: 'quantity', title: 'Số lượng', type: 'number' as const, decimals: 0, width: 76, total: true },
        { key: 'unit', title: 'ĐVT', width: 56 },
      ]),
      { key: 'original_cost', title: fixed ? 'Nguyên giá' : 'Giá trị', type: 'money', width: 125, total: true },
      { key: 'start_date', title: 'Bắt đầu tính', type: 'date', width: 96 },
      { key: 'months', title: 'Số tháng', type: 'number', decimals: 0, width: 72 },
      { key: 'monthly', title: fixed ? 'Khấu hao tháng' : 'Phân bổ tháng', type: 'money', width: 118, total: true },
      { key: 'accumulated', title: fixed ? 'Hao mòn luỹ kế' : 'Đã phân bổ', type: 'money', width: 125, total: true },
      { key: 'residual', title: 'Giá trị còn lại', type: 'money', width: 125, total: true },
      { key: 'last_period', title: 'Đã tính đến', width: 86, align: 'center' },
      { key: 'expense_account', title: 'TK chi phí', width: 76, align: 'center' },
      { key: 'disposal_date', title: 'Ngày ghi giảm', type: 'date', width: 96 },
      { key: 'prorate_by_day', title: 'Theo ngày', type: 'bool', width: 72 },
      { key: 'increase_voucher_no', title: 'CT ghi tăng', width: 104 },
      { key: 'disposal_voucher_no', title: 'CT ghi giảm', width: 104 },
      ...(fixed ? [] : [{ key: 'split_from_code', title: 'Tách từ', width: 90 }]),
    ],
    fields: [
      { key: 'code', label: fixed ? 'Mã TSCĐ' : 'Mã CCDC', required: true, placeholder: fixed ? 'VD: TS001' : 'VD: CC001' },
      { key: 'name', label: 'Tên', required: true, span: 2 },
      { key: 'category', label: 'Nhóm', placeholder: fixed ? 'Nhà cửa, máy móc, phương tiện…' : 'Dụng cụ văn phòng…' },
      { key: 'department', label: 'Bộ phận sử dụng' },
      {
        key: 'job_id', label: 'Vụ việc, hợp đồng', type: 'select',
        options: async () => (await loadCatalog('jobs')).filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })),
      },
      ...(fixed ? [] : [
        { key: 'quantity', label: 'Số lượng', type: 'int' as const, help: 'Điều chuyển / ghi giảm một phần số lượng thì phần đó được tách thành CCDC mới.' },
        { key: 'unit', label: 'Đơn vị tính', placeholder: 'cái, bộ…' },
      ]),
      { key: 'original_cost', label: fixed ? 'Nguyên giá' : 'Giá trị cần phân bổ', type: 'money', required: true },
      { key: 'start_date', label: fixed ? 'Ngày bắt đầu khấu hao' : 'Ngày bắt đầu phân bổ', type: 'date', required: true, lockOnEdit: true },
      { key: 'months', label: fixed ? 'Thời gian khấu hao (tháng)' : 'Số tháng phân bổ', type: 'int', required: true },
      { key: 'accumulated_opening', label: fixed ? 'Hao mòn luỹ kế trước khi dùng phần mềm' : 'Đã phân bổ trước khi dùng phần mềm', type: 'money', lockOnEdit: true },
      { key: 'asset_account', label: fixed ? 'TK nguyên giá' : 'TK chờ phân bổ', type: 'select', required: true, options: detailAccounts(fixed ? ['211', '212', '213', '217'] : ['242', '153']) },
      ...(fixed ? [{ key: 'dep_account', label: 'TK hao mòn', type: 'select' as const, required: true, options: detailAccounts(['214']) }] : []),
      { key: 'expense_account', label: 'TK chi phí', type: 'select', required: true, options: detailAccounts(['154', '241', '62', '63', '64', '81']),
        help: 'Bộ phận sản xuất 627x, bán hàng 641x, quản lý 642x.' },
      { key: 'prorate_by_day', label: 'Tính theo số ngày sử dụng trong tháng bắt đầu / tháng ghi giảm (bỏ chọn: trọn tháng)', type: 'bool', span: 2 },
      { key: 'disposal_date', label: 'Ngày ghi giảm (thanh lý, hỏng)', type: 'date', help: 'Nên dùng nút Ghi giảm để lập luôn chứng từ. Trọn tháng: thôi tính từ tháng này; theo ngày: tính đến hết ngày hôm trước.' },
      { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
    ],
  };
}

export const cashRecurringCatalog: CatalogSpec = {
  key: 'cash-recurring',
  title: 'Khoản thu, chi định kỳ',
  endpoint: '/cash-recurring',
  history: 'cash_recurring',
  editPerm: 'cat.edit',
  defaults: { direction: 'out', frequency: 'monthly', day_of_month: 1, is_active: true },
  dialogWidth: 640,
  columns: [
    { key: 'name', title: 'Tên khoản', width: 240 },
    { key: 'direction', title: 'Thu / chi', width: 80, value: (r) => (r.direction === 'in' ? 'Thu' : 'Chi') },
    { key: 'amount', title: 'Số tiền mỗi lần', type: 'money', width: 140 },
    { key: 'frequency', title: 'Lặp lại', width: 100, value: (r) => RECUR_FREQ[String(r.frequency)] ?? String(r.frequency) },
    { key: 'day_of_month', title: 'Ngày', width: 60, align: 'center' },
    { key: 'start_date', title: 'Từ ngày', type: 'date', width: 95 },
    { key: 'end_date', title: 'Đến ngày', type: 'date', width: 95 },
    { key: 'account', title: 'TK', width: 70, align: 'center' },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'name', label: 'Tên khoản', required: true, span: 2, placeholder: 'VD: Lương nhân viên, Thuê văn phòng' },
    { key: 'direction', label: 'Thu / chi', type: 'select', required: true, options: async () => [{ value: 'out', label: 'Chi' }, { value: 'in', label: 'Thu' }] },
    { key: 'amount', label: 'Số tiền mỗi lần', type: 'money', required: true },
    { key: 'frequency', label: 'Lặp lại', type: 'select', options: async () => Object.entries(RECUR_FREQ).map(([value, label]) => ({ value, label })) },
    { key: 'day_of_month', label: 'Ngày trong tháng', type: 'int', help: 'Tháng ngắn hơn thì lấy ngày cuối tháng.' },
    { key: 'start_date', label: 'Từ ngày', type: 'date', required: true },
    { key: 'end_date', label: 'Đến ngày', type: 'date', help: 'Để trống = không thời hạn.' },
    {
      key: 'account', label: 'TK đối ứng dự kiến', type: 'select',
      options: async () => (await loadCatalog('accounts')).filter((a) => a.is_detail).map((a) => ({ value: a.code, code: a.code, label: a.name })),
    },
    { key: 'is_active', label: 'Đang dùng', type: 'bool' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

const RECUR_FREQ: Record<string, string> = { monthly: 'Hằng tháng', quarterly: 'Hằng quý', yearly: 'Hằng năm' };

const PROMO_KIND: Record<string, string> = { percent: 'Chiết khấu %', amount: 'Giảm tiền trên hoá đơn', gift: 'Tặng hàng' };

/** Chương trình khuyến mại bán hàng (C6): áp ở hoá đơn bán bằng nút "Áp khuyến mại". */
export const promotionCatalog: CatalogSpec = {
  key: 'promotions',
  title: 'Chương trình khuyến mại',
  endpoint: '/promotions',
  history: 'promotions',
  editPerm: 'cat.edit',
  defaults: { is_active: true, kind: 'percent', min_qty: 0, min_amount: 0 },
  dialogWidth: 760,
  columns: [
    { key: 'code', title: 'Mã', width: 100 },
    { key: 'name', title: 'Tên chương trình', width: 260 },
    { key: 'valid_from', title: 'Từ ngày', type: 'date', width: 95 },
    { key: 'valid_to', title: 'Đến ngày', type: 'date', width: 95 },
    { key: 'kind', title: 'Ưu đãi', width: 160, value: (r) => PROMO_KIND[String(r.kind)] ?? String(r.kind) },
    { key: 'benefit', title: 'Mức', width: 170, value: (r) => r.kind === 'percent' ? `${Number(r.discount_rate)}%` : r.kind === 'amount' ? `${Number(r.discount_amount).toLocaleString('vi-VN')} đ`
      : `tặng ${Number(r.gift_qty)} ${String(r.gift_item_code ?? '')}${Number(r.per_qty) > 0 ? ` / mỗi ${Number(r.per_qty)}` : ''}` },
    { key: 'scope', title: 'Hàng mua', width: 160, value: (r) => String(r.item_code ?? r.item_group_name ?? 'Mọi hàng') },
    { key: 'partner_group_name', title: 'Nhóm khách', width: 140, value: (r) => String(r.partner_group_name ?? 'Mọi khách') },
    { key: 'target', title: 'Kênh / khu vực / loại điểm', width: 180, value: (r) => [r.channel_code, r.area_name, r.outlet_type_name].filter(Boolean).join(' · ') },
    { key: 'budget_left', title: 'Ngân sách còn', width: 150, value: (r) => r.budget_amount != null ? `${(Number(r.budget_amount) - Number(r.budget_used ?? 0)).toLocaleString('vi-VN')} / ${Number(r.budget_amount).toLocaleString('vi-VN')} đ`
      : r.budget_gift_qty != null ? `${(Number(r.budget_gift_qty) - Number(r.gift_used ?? 0)).toLocaleString('vi-VN')} / ${Number(r.budget_gift_qty).toLocaleString('vi-VN')}` : '' },
    { key: 'notice_no', title: 'Số thông báo', width: 110 },
    { key: 'is_active', title: 'Đang áp dụng', type: 'bool', width: 90 },
  ],
  fields: [
    { key: 'code', label: 'Mã chương trình', required: true },
    { key: 'name', label: 'Tên chương trình', required: true, span: 2 },
    { key: 'valid_from', label: 'Từ ngày', type: 'date', required: true },
    { key: 'valid_to', label: 'Đến ngày', type: 'date', required: true },
    { key: 'is_active', label: 'Đang áp dụng', type: 'bool' },
    {
      key: 'partner_group_id', label: 'Nhóm khách (trống = mọi khách)', type: 'select',
      options: async () => (await get<{ id: number; code: string; name: string }[]>('/partner-groups')).map((g) => ({ value: String(g.id), code: g.code, label: g.name })),
    },
    {
      key: 'item_id', label: 'Mặt hàng mua (trống = theo nhóm / mọi hàng)', type: 'select',
      options: async () => (await loadCatalog('items')).filter((i) => i.is_active).map((i) => ({ value: String(i.id), code: i.code, label: i.name })),
    },
    {
      key: 'item_group_id', label: 'Nhóm hàng mua', type: 'select',
      options: async () => (await loadCatalog('item-groups')).map((g) => ({ value: String(g.id), code: g.code, label: g.name })),
    },
    { key: 'min_qty', label: 'Số lượng mua tối thiểu', type: 'money' },
    { key: 'min_amount', label: 'Tiền hàng tối thiểu (đ)', type: 'money' },
    { key: 'kind', label: 'Loại ưu đãi', type: 'select', required: true, options: async () => Object.entries(PROMO_KIND).map(([value, label]) => ({ value, label })) },
    { key: 'discount_rate', label: 'Chiết khấu (%) — loại chiết khấu %', type: 'money', decimals: 2 },
    { key: 'discount_amount', label: 'Số tiền giảm (đ) — loại giảm tiền', type: 'money' },
    {
      key: 'gift_item_id', label: 'Hàng tặng — loại tặng hàng', type: 'select',
      options: async () => (await loadCatalog('items')).filter((i) => i.is_active && i.item_type !== 'service').map((i) => ({ value: String(i.id), code: i.code, label: i.name })),
    },
    { key: 'gift_qty', label: 'Số lượng tặng', type: 'money' },
    { key: 'per_qty', label: 'Mua mỗi (số lượng) — trống = tặng một lần', type: 'money', help: 'VD mua 10 tặng 1: Mua mỗi 10, Số lượng tặng 1.' },
    { key: 'notice_no', label: 'Số thông báo / đăng ký khuyến mại', help: 'Số văn bản thông báo / đăng ký chương trình với Sở Công Thương (nếu có).' },
    { key: 'notice_date', label: 'Ngày thông báo / đăng ký', type: 'date' },
    {
      key: 'budget_amount', label: 'Ngân sách tiền giảm (đ) — trống = không giới hạn', type: 'money',
      help: 'Chiết khấu % / giảm tiền: tổng tiền giảm trên đơn bán chưa huỷ và hoá đơn bán (không lập từ đơn). Lần áp vượt phần còn lại thì không áp chương trình này.',
    },
    { key: 'budget_gift_qty', label: 'Ngân sách hàng tặng (số lượng) — trống = không giới hạn', type: 'money', decimals: 3, help: 'Tặng hàng: tổng số hàng tặng đã đưa vào đơn / hoá đơn.' },
    {
      key: 'channel_id', module: 'dms', label: 'Kênh (mã thống kê) — trống = mọi kênh', type: 'select',
      help: 'Theo kênh của điểm bán (không có thì mã thống kê của khu vực bán hàng). Khách chưa là điểm bán không được áp.',
      options: async () => (await get<{ id: number; code: string; name: string }[]>('/stat-codes')).map((c) => ({ value: String(c.id), code: c.code, label: c.name })),
    },
    {
      key: 'area_id', module: 'dms', label: 'Khu vực bán hàng (gồm khu vực con)', type: 'select',
      // Người sửa danh mục không có quyền xem bán hàng hiện trường: danh sách trống.
      options: async () => (await get<{ id: number; code: string; name: string }[]>('/dms/areas').catch(() => [])).map((c) => ({ value: String(c.id), code: c.code, label: c.name })),
    },
    {
      key: 'outlet_type_id', module: 'dms', label: 'Loại điểm bán', type: 'select',
      // Người sửa danh mục không có quyền xem bán hàng hiện trường: danh sách trống.
      options: async () => (await get<{ id: number; code: string; name: string }[]>('/dms/outlet-types').catch(() => [])).map((c) => ({ value: String(c.id), code: c.code, label: c.name })),
    },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

const companyOpts = async () => (await get<{ id: number; code: string; name: string }[]>('/companies')).map((c) => ({ value: String(c.id), code: c.code, label: c.name }));

/** Quan hệ công ty mẹ – con cho BCTC hợp nhất đầy đủ (C7): tỷ lệ sở hữu, ngày mua, giá phí, vốn chủ sở hữu tại ngày mua, phân bổ lợi thế thương mại. */
export const consolidationLinkCatalog: CatalogSpec = {
  key: 'consolidation-links',
  title: 'Công ty mẹ – công ty con (hợp nhất)',
  endpoint: '/consolidation-links',
  history: 'consolidation_links',
  editPerm: 'sys.admin',
  defaults: { goodwill_years: 10, method: 'full' },
  dialogWidth: 720,
  toolbar: (sel) => <OwnershipChangesButton sel={sel} />,
  columns: [
    { key: 'parent_code', title: 'Công ty mẹ', width: 110 },
    { key: 'subsidiary_code', title: 'Công ty con', width: 110 },
    { key: 'subsidiary_name', title: 'Tên công ty con', width: 240 },
    { key: 'method', title: 'Cách hợp nhất', width: 130, value: (r) => (r.method === 'equity' ? 'Vốn chủ sở hữu (liên kết)' : 'Toàn bộ (công ty con)') },
    { key: 'ownership_percent', title: 'Sở hữu (%)', type: 'number', decimals: 2, width: 95 },
    { key: 'acquisition_date', title: 'Ngày mua', type: 'date', width: 95 },
    { key: 'investment_cost', title: 'Giá phí', type: 'money', width: 130, value: (r) => (r.investment_cost === null ? 'theo TK 221' : r.investment_cost) },
    { key: 'equity_at_acquisition', title: 'VCSH tại ngày mua', type: 'money', width: 140, value: (r) => (r.equity_at_acquisition === null ? 'theo sổ' : r.equity_at_acquisition) },
    { key: 'goodwill_years', title: 'Phân bổ LTTM (năm)', type: 'number', decimals: 0, width: 120 },
  ],
  fields: [
    { key: 'parent_company_id', label: 'Công ty mẹ', type: 'select', required: true, options: companyOpts },
    { key: 'subsidiary_company_id', label: 'Công ty con / công ty liên kết', type: 'select', required: true, options: companyOpts },
    {
      key: 'method', label: 'Cách hợp nhất', type: 'select', required: true,
      options: async () => [{ value: 'full', label: 'Hợp nhất toàn bộ — công ty con' }, { value: 'equity', label: 'Vốn chủ sở hữu — công ty liên kết, liên doanh' }],
      help: 'Công ty liên kết: không cộng báo cáo, chỉ điều chỉnh khoản đầu tư (TK 222) theo phần lãi / lỗ — bỏ chọn công ty liên kết ở BCTC tổng hợp.',
    },
    { key: 'ownership_percent', label: 'Tỷ lệ sở hữu (%)', type: 'money', decimals: 2, required: true, help: 'Tỷ lệ lợi ích của công ty mẹ — phần còn lại là cổ đông không kiểm soát.' },
    { key: 'acquisition_date', label: 'Ngày mua (nắm quyền kiểm soát)', type: 'date', required: true },
    { key: 'investment_cost', label: 'Giá phí khoản đầu tư (đ)', type: 'money', help: 'Trống = số dư TK 221 của công ty mẹ ghi theo đối tượng là công ty con.' },
    { key: 'equity_at_acquisition', label: 'Vốn chủ sở hữu công ty con tại ngày mua (đ)', type: 'money', help: 'Theo giá trị hợp lý nếu có; trống = theo sổ công ty con tại ngày mua.' },
    { key: 'goodwill_years', label: 'Số năm phân bổ lợi thế thương mại', type: 'int', help: 'Tối đa 10 năm, phân bổ đều từ tháng sau tháng mua.' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

/** Quản trị phí: khoản mục phí (cây — khoản mục cha gom báo cáo), chọn ở dòng chứng từ có TK chi phí. */
export const expenseItemCatalog: CatalogSpec = {
  key: 'expense-items',
  title: 'Khoản mục phí',
  endpoint: '/expense-items',
  history: 'expense_items',
  editPerm: 'cat.edit',
  defaults: { is_active: true },
  dialogWidth: 620,
  columns: [
    { key: 'code', title: 'Mã', width: 110 },
    { key: 'name', title: 'Tên khoản mục phí', width: 300 },
    { key: 'parent_code', title: 'Khoản mục cha', width: 120 },
    { key: 'used', title: 'Số dòng chứng từ', type: 'number', decimals: 0, width: 120 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã khoản mục phí', required: true },
    { key: 'name', label: 'Tên khoản mục phí', required: true, span: 2 },
    {
      key: 'parent_id', label: 'Khoản mục cha (trống = cấp cao nhất)', type: 'select',
      options: async () => (await get<{ id: number; code: string; name: string }[]>('/expense-items')).map((e) => ({ value: String(e.id), code: e.code, label: e.name })),
    },
    { key: 'is_active', label: 'Đang dùng', type: 'bool' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

/** Mã thống kê: tiêu chí theo dõi riêng của đơn vị (kênh bán, khu vực…), chọn ở cột Mã thống kê của dòng chứng từ tiền / phiếu kế toán. */
export const statCodeCatalog: CatalogSpec = {
  key: 'stat-codes',
  title: 'Mã thống kê',
  endpoint: '/stat-codes',
  history: 'stat_codes',
  editPerm: 'cat.edit',
  defaults: { is_active: true },
  dialogWidth: 620,
  columns: [
    { key: 'code', title: 'Mã', width: 110 },
    { key: 'name', title: 'Tên mã thống kê', width: 300 },
    { key: 'parent_code', title: 'Mã cha', width: 120 },
    { key: 'used', title: 'Số chứng từ', type: 'number', decimals: 0, width: 110 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 84 },
  ],
  fields: [
    { key: 'code', label: 'Mã thống kê', required: true },
    { key: 'name', label: 'Tên mã thống kê', required: true, span: 2 },
    {
      key: 'parent_id', label: 'Mã cha (trống = cấp cao nhất)', type: 'select',
      options: async () => (await get<{ id: number; code: string; name: string }[]>('/stat-codes')).map((e) => ({ value: String(e.id), code: e.code, label: e.name })),
    },
    { key: 'is_active', label: 'Đang dùng', type: 'bool' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

// ================================================================ NCC có rủi ro về thuế

const RISK_KINDS = [
  { value: 'high_risk', label: 'Rủi ro cao về thuế' }, { value: 'abandoned', label: 'Bỏ địa chỉ kinh doanh' },
  { value: 'closed', label: 'Ngừng hoạt động / chấm dứt MST' }, { value: 'invoice_stopped', label: 'Ngừng sử dụng hoá đơn' }, { value: 'other', label: 'Rủi ro khác' },
];

/** Danh sách NCC có rủi ro về thuế (theo thông báo của cơ quan thuế) — cảnh báo khi lập chứng từ mua, báo cáo hoá đơn mua vào. */
export const riskyTaxpayerCatalog: CatalogSpec = {
  key: 'risky-taxpayers',
  title: 'Danh sách NCC có rủi ro về thuế',
  endpoint: '/risky-taxpayers',
  history: 'risky_taxpayers',
  editPerm: 'cat.edit',
  defaults: { risk_kind: 'high_risk', is_active: true },
  dialogWidth: 680,
  toolbar: () => (
    <>
      <button className="btn" onClick={() => (window.location.hash = '#/tax/risky-import')}>Nhập từ Excel</button>
      <button className="btn" onClick={() => (window.location.hash = '#/tax/risky-purchases')}>Hoá đơn mua của NCC rủi ro</button>
    </>
  ),
  columns: [
    { key: 'tax_code', title: 'Mã số thuế', width: 120 },
    { key: 'name', title: 'Tên doanh nghiệp', width: 260 },
    { key: 'risk_kind', title: 'Loại rủi ro', width: 190, value: (r) => RISK_KINDS.find((k) => k.value === r.risk_kind)?.label ?? String(r.risk_kind ?? '') },
    { key: 'effective_date', title: 'Ngày thông báo', type: 'date', width: 105 },
    { key: 'source', title: 'Nguồn / số văn bản', width: 180 },
    { key: 'is_active', title: 'Còn trong DS', type: 'bool', width: 90 },
    { key: 'removed_date', title: 'Ngày gỡ', type: 'date', width: 95 },
    { key: 'partner_codes', title: 'Đối tượng trùng MST', width: 150 },
    { key: 'purchases_after', title: 'HĐ mua từ ngày TB', type: 'number', width: 115 },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ],
  fields: [
    { key: 'tax_code', label: 'Mã số thuế', required: true, placeholder: '10 số, 10 số-3 số hoặc 12 số', help: 'MST 10 số khớp cả đơn vị phụ thuộc (10 số-3 số).' },
    { key: 'name', label: 'Tên doanh nghiệp', span: 2 },
    { key: 'risk_kind', label: 'Loại rủi ro', type: 'select', required: true, options: async () => RISK_KINDS },
    { key: 'effective_date', label: 'Ngày thông báo', type: 'date', help: 'Hoá đơn từ ngày này trở đi được cảnh báo; trống = mọi hoá đơn.' },
    { key: 'source', label: 'Nguồn / số văn bản' },
    { key: 'is_active', label: 'Còn trong danh sách', type: 'bool' },
    { key: 'removed_date', label: 'Ngày gỡ khỏi danh sách', type: 'date', help: 'Khi cơ quan thuế thông báo khôi phục / gỡ: bỏ chọn "Còn trong danh sách".' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

// ================================================================ Giá thành định mức / kế hoạch (134)

export const standardCostCatalog: CatalogSpec = {
  key: 'standard-costs',
  title: 'Giá thành định mức / kế hoạch',
  endpoint: '/standard-costs',
  history: 'standard_costs',
  editPerm: 'cat.edit',
  defaults: { effective_from: `${new Date().getFullYear()}-01-01`, material: 0, labor: 0, machine: 0, overhead: 0 },
  dialogWidth: 680,
  toolbar: () => <GoTo k="costing/cost-variance">So sánh thực tế với định mức</GoTo>,
  columns: [
    { key: 'item_code', title: 'Mã sản phẩm', width: 110 },
    { key: 'item_name', title: 'Tên sản phẩm', width: 230 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'effective_from', title: 'Áp dụng từ', type: 'date', width: 96 },
    { key: 'is_current', title: 'Đang áp dụng', type: 'bool', width: 96 },
    { key: 'material', title: 'NVL trực tiếp', type: 'money', decimals: 2, width: 120 },
    { key: 'labor', title: 'Nhân công', type: 'money', decimals: 2, width: 110 },
    { key: 'machine', title: 'Máy thi công', type: 'money', decimals: 2, width: 110 },
    { key: 'overhead', title: 'Sản xuất chung', type: 'money', decimals: 2, width: 120 },
    { key: 'total', title: 'Giá thành định mức / SP', type: 'money', decimals: 2, width: 150 },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ],
  fields: [
    {
      key: 'item_id', label: 'Sản phẩm', type: 'select', required: true, span: 2,
      options: async () => (await loadCatalog('items')).filter((i) => i.is_active && (i.item_type === 'finished' || i.item_type === 'goods'))
        .map((i) => ({ value: String(i.id), code: i.code, label: i.name })),
    },
    { key: 'effective_from', label: 'Áp dụng từ ngày', type: 'date', required: true, help: 'Định mức mới từ ngày khác thì thêm dòng mới — giữ lịch sử.' },
    { key: 'material', label: 'NVL trực tiếp / 1 SP', type: 'money', decimals: 2 },
    { key: 'labor', label: 'Nhân công trực tiếp / 1 SP', type: 'money', decimals: 2 },
    { key: 'machine', label: 'Máy thi công / 1 SP', type: 'money', decimals: 2 },
    { key: 'overhead', label: 'Sản xuất chung / 1 SP', type: 'money', decimals: 2 },
    { key: 'note', label: 'Ghi chú', span: 2 },
  ],
};

// ================================================================ Mẫu số, ký hiệu hoá đơn điện tử (130)

export const einvoiceSeriesCatalog: CatalogSpec = {
  key: 'einvoice-series',
  title: 'Mẫu số, ký hiệu hoá đơn điện tử',
  endpoint: '/einvoice/series',
  history: 'einvoice_series',
  editPerm: 'sys.admin',
  defaults: { template_code: '1', serial: `C${String(new Date().getFullYear()).slice(2)}TAA`, is_active: true, is_default: false },
  dialogWidth: 640,
  toolbar: () => <button className="btn" onClick={() => (window.location.hash = '#/sales/einvoice-connections')}>Kết nối nhà cung cấp</button>,
  columns: [
    { key: 'code', title: 'Mẫu số + ký hiệu', width: 120 },
    { key: 'template_code', title: 'Loại hoá đơn', width: 150, value: (r) => (r.template_code === '2' ? 'Hoá đơn bán hàng' : r.template_code === '6' ? (String(r.serial)[3] === 'B' ? 'PXK gửi bán đại lý' : 'PXK vận chuyển nội bộ') : 'Hoá đơn GTGT') },
    { key: 'with_code', title: 'Có mã CQT', type: 'bool', width: 90 },
    { key: 'summary_transfer', title: 'Gửi theo bảng TH', type: 'bool', width: 100 },
    { key: 'year', title: 'Năm', width: 64, align: 'center' },
    { key: 'name', title: 'Tên gọi', width: 200 },
    { key: 'is_default', title: 'Mặc định', type: 'bool', width: 80 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 80 },
    { key: 'issued', title: 'Đã cấp số', type: 'number', width: 90 },
    { key: 'last_no', title: 'Số cuối', type: 'number', width: 80 },
    { key: 'last_date', title: 'Ngày HĐ cuối', type: 'date', width: 100 },
    { key: 'drafts', title: 'Bản nháp', type: 'number', width: 80 },
    { key: 'connection_name', title: 'Kết nối', width: 160, value: (r) => (r.connection_name ? `${r.connection_name}${r.connection_id ? '' : ' (mặc định)'}` : '—') },
    { key: 'provider_template', title: 'Mã mẫu (NCC)', width: 110 },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ],
  fields: [
    { key: 'template_code', label: 'Mẫu số', type: 'select', required: true,
      options: async () => [{ value: '1', label: '1 — Hoá đơn giá trị gia tăng' }, { value: '2', label: '2 — Hoá đơn bán hàng' },
        { value: '6', label: '6 — Phiếu xuất kho điện tử (kiêm vận chuyển nội bộ / gửi bán đại lý)' }] },
    { key: 'serial', label: 'Ký hiệu', required: true, placeholder: 'C26TAA',
      help: 'C/K (có / không mã CQT) · 2 số cuối năm · loại (T = đã đăng ký với CQT; mẫu 6: N = phiếu xuất kho kiêm vận chuyển nội bộ, B = phiếu xuất kho hàng gửi bán đại lý) · 2 chữ tự đặt. Ký hiệu đã cấp số không đổi được.' },
    { key: 'name', label: 'Tên gọi', placeholder: 'VD: Hoá đơn bán lẻ cửa hàng 1' },
    { key: 'is_default', label: 'Mặc định khi lập hoá đơn', type: 'bool' },
    { key: 'is_active', label: 'Đang dùng', type: 'bool' },
    { key: 'summary_transfer', label: 'Chuyển dữ liệu theo Bảng tổng hợp (01/TH-HĐĐT)', type: 'bool', span: 2,
      help: 'Chỉ hoá đơn không mã (chữ K) của dịch vụ bưu chính, viễn thông, bảo hiểm, tài chính ngân hàng, vận tải hàng không, chứng khoán, tài sản mã hoá, sàn các-bon; '
        + 'điện, nước có mã khách hàng / MST; tổ chức nước ngoài qua nền tảng số (điểm a.1 khoản 3 Điều 16 NĐ 254/2026). Khai phương thức này trên tờ khai 01/ĐKTĐ.' },
    { key: 'connection_id', label: 'Kết nối nhà cung cấp', type: 'select', span: 2,
      help: 'Trống = kết nối mặc định. Một ký hiệu chỉ phát hành qua một kết nối; đã cấp số qua nhà cung cấp thì không đổi.',
      options: async () => (await get<Row[]>('/einvoice/connections')).filter((c) => c.is_active)
        .map((c) => ({ value: String(c.id), label: `${c.name} — ${c.provider_name}${c.environment === 'production' ? '' : ' (thử)'}` })) },
    { key: 'provider_template', label: 'Mã mẫu trên hệ thống nhà cung cấp', placeholder: 'VD: 1/001',
      help: 'Mã mẫu hoá đơn đã khai trên trang của nhà cung cấp (bắt buộc với kết nối Viettel).' },
    { key: 'provider_invoice_type', label: 'Loại hoá đơn (nhà cung cấp)', placeholder: 'Trống = theo mẫu số',
      help: 'Chỉ nhập khi nhà cung cấp dùng mã loại khác mẫu số (1 = GTGT, 2 = bán hàng).' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 3 },
  ],
};

// ================================================================ Chi phí dở dang đầu kỳ theo đối tượng (128)

type WipCheck = { rows: { account: string; objects: number; declared: number; balance: number; matched: boolean }[]; locked: boolean };

/** Dải đối chiếu tổng dở dang đầu kỳ đã khai với số dư đầu kỳ TK 154x. */
function WipCheckStrip({ version }: { version: unknown }) {
  const [c, setC] = useState<WipCheck | null>(null);
  useEffect(() => {
    get<WipCheck>('/wip-openings/check').then(setC, () => setC(null));
  }, [version]);
  if (!c) return null;
  const bad = c.rows.filter((r) => !r.matched);
  return (
    <span className={'small ' + (bad.length ? 'text-err' : 'muted')}>
      {c.rows.length === 0 ? 'Chưa khai báo — tính giá thành dùng số dư đầu kỳ TK 154 (không theo đối tượng, dồn vào 621).'
        : bad.length ? `Lệch số dư đầu kỳ: ${bad.map((r) => `TK ${r.account} khai ${fmtMoney(r.declared)} ≠ số dư ${fmtMoney(r.balance)}`).join('; ')}`
          : `Khớp số dư đầu kỳ ${c.rows.map((r) => `TK ${r.account} ${fmtMoney(r.balance)}`).join(', ')}.`}
      {c.locked ? ' Đã tính giá thành — không sửa được.' : ''}
    </span>
  );
}

/** Chi phí SXKD dở dang đầu kỳ (số dư 154 ngày bắt đầu dùng phần mềm) theo đối tượng tập hợp chi phí và khoản mục. */
export const wipOpeningCatalog: CatalogSpec = {
  key: 'wip-openings',
  title: 'Chi phí dở dang đầu kỳ',
  endpoint: '/wip-openings',
  history: 'wip_openings',
  editPerm: 'cat.edit',
  defaults: { account: '154', material: 0, labor: 0, machine: 0, overhead: 0 },
  dialogWidth: 680,
  toolbar: (sel) => <WipCheckStrip version={sel} />,
  columns: [
    { key: 'job_code', title: 'Đối tượng THCP', width: 110, value: (r) => String(r.job_code ?? '(Không theo đối tượng)') },
    { key: 'job_name', title: 'Tên đối tượng', width: 220 },
    { key: 'account', title: 'TK', width: 70, align: 'center' },
    { key: 'material', title: 'NVL trực tiếp (621)', type: 'money', width: 130, total: true },
    { key: 'labor', title: 'Nhân công (622)', type: 'money', width: 120, total: true },
    { key: 'machine', title: 'Máy thi công (623)', type: 'money', width: 120, total: true },
    { key: 'overhead', title: 'Sản xuất chung (627)', type: 'money', width: 130, total: true },
    { key: 'total', title: 'Cộng', type: 'money', width: 130, total: true },
    { key: 'note', title: 'Ghi chú', width: 200 },
  ],
  fields: [
    {
      key: 'job_id', label: 'Đối tượng tập hợp chi phí (vụ việc, công trình, hợp đồng, đơn hàng)', type: 'select', span: 2,
      options: async () => (await loadCatalog('jobs')).filter((j) => j.is_active).map((j) => ({ value: String(j.id), code: j.code, label: j.name })),
      help: 'Trống = không theo đối tượng (tính giá thành giản đơn).',
    },
    { key: 'account', label: 'TK dở dang', type: 'select', required: true, options: detailAccounts(['154']) },
    { key: 'material', label: 'NVL trực tiếp (621)', type: 'money' },
    { key: 'labor', label: 'Nhân công trực tiếp (622)', type: 'money' },
    { key: 'machine', label: 'Máy thi công (623)', type: 'money' },
    { key: 'overhead', label: 'Sản xuất chung (627)', type: 'money' },
    { key: 'note', label: 'Ghi chú', span: 2 },
  ],
};

const COMMISSION_BASIS: Record<string, string> = { revenue: 'Doanh thu thuần', gross: 'Lãi gộp' };

/** Chính sách hoa hồng nhân viên bán hàng (145): dòng hoá đơn lấy chính sách khớp cụ thể nhất (NV + mặt hàng > NV + nhóm > NV > mặt hàng > nhóm > chung). */
export const commissionRuleCatalog: CatalogSpec = {
  key: 'commission-rules',
  title: 'Chính sách hoa hồng',
  endpoint: '/commission-rules',
  history: 'commission_rules',
  editPerm: 'cat.edit',
  defaults: { is_active: true, basis: 'revenue' },
  dialogWidth: 720,
  columns: [
    { key: 'name', title: 'Tên chính sách', width: 240 },
    { key: 'salesperson_name', title: 'Nhân viên', width: 170, value: (r) => String(r.salesperson_name ?? 'Mọi nhân viên') },
    { key: 'scope', title: 'Hàng', width: 170, value: (r) => String(r.item_code ? `${r.item_code} – ${r.item_name}` : r.item_group_name ?? 'Mọi hàng') },
    { key: 'basis', title: 'Căn cứ', width: 120, value: (r) => COMMISSION_BASIS[String(r.basis)] ?? '' },
    { key: 'rate', title: 'Tỷ lệ %', type: 'number', decimals: 3, width: 80 },
    { key: 'from_date', title: 'Từ ngày', type: 'date', width: 95 },
    { key: 'to_date', title: 'Đến ngày', type: 'date', width: 95 },
    { key: 'is_active', title: 'Đang áp dụng', type: 'bool', width: 90 },
  ],
  fields: [
    { key: 'name', label: 'Tên chính sách', required: true, span: 2 },
    { key: 'is_active', label: 'Đang áp dụng', type: 'bool' },
    {
      key: 'salesperson_id', label: 'Nhân viên bán hàng (trống = mọi NV)', type: 'select',
      options: async () => (await loadCatalog('partners')).filter((p) => p.is_active && p.is_employee).map((p) => ({ value: String(p.id), code: p.code, label: p.name })),
    },
    {
      key: 'item_id', label: 'Mặt hàng (trống = theo nhóm / mọi hàng)', type: 'select',
      options: async () => (await loadCatalog('items')).filter((i) => i.is_active).map((i) => ({ value: String(i.id), code: i.code, label: i.name })),
    },
    {
      key: 'item_group_id', label: 'Nhóm hàng', type: 'select',
      options: async () => (await loadCatalog('item-groups')).map((g) => ({ value: String(g.id), code: g.code, label: g.name })),
    },
    {
      key: 'basis', label: 'Căn cứ tính', type: 'select', required: true, options: async () => Object.entries(COMMISSION_BASIS).map(([value, label]) => ({ value, label })),
      help: 'Doanh thu thuần = tiền hàng sau chiết khấu, chưa thuế. Lãi gộp = doanh thu thuần − giá vốn (cần tính giá xuất kho trước khi tính hoa hồng).',
    },
    { key: 'rate', label: 'Tỷ lệ hoa hồng (%)', type: 'money', decimals: 2, required: true },
    { key: 'from_date', label: 'Hiệu lực từ ngày', type: 'date' },
    { key: 'to_date', label: 'Đến ngày', type: 'date' },
    { key: 'note', label: 'Ghi chú', type: 'textarea', span: 2 },
  ],
};

// ================================================================ Nhu cầu dự kiến cho hoạch định nhu cầu vật tư (147)

export const mrpForecastCatalog: CatalogSpec = {
  key: 'mrp-forecasts',
  title: 'Dự báo nhu cầu',
  endpoint: '/mrp-forecasts',
  history: 'mrp_forecasts',
  editPerm: 'cat.edit',
  defaults: { need_date: null, quantity: null, note: '' },
  dialogWidth: 640,
  toolbar: () => <GoTo k="costing/mrp">Hoạch định nhu cầu vật tư</GoTo>,
  columns: [
    { key: 'need_date', title: 'Ngày cần', type: 'date', width: 100 },
    { key: 'item_code', title: 'Mã hàng', width: 110 },
    { key: 'item_name', title: 'Tên hàng', width: 260 },
    { key: 'unit', title: 'ĐVT', width: 60 },
    { key: 'quantity', title: 'Số lượng', type: 'number', decimals: 3, width: 110 },
    { key: 'note', title: 'Ghi chú', width: 260 },
  ],
  fields: [
    {
      key: 'item_id', label: 'Mặt hàng', type: 'select', required: true, span: 2,
      options: async () => (await loadCatalog('items')).filter((i) => i.is_active && i.item_type !== 'service')
        .map((i) => ({ value: String(i.id), code: i.code, label: i.name })),
    },
    { key: 'need_date', label: 'Ngày cần', type: 'date', required: true },
    {
      key: 'quantity', label: 'Số lượng', type: 'money', decimals: 3, required: true,
      help: 'Khi hoạch định có thể trừ đơn bán cùng mặt hàng cùng tháng (đơn bán là một phần dự báo).',
    },
    { key: 'note', label: 'Ghi chú', span: 2 },
  ],
};
