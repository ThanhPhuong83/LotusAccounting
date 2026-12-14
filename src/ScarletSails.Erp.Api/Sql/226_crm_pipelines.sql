-- 226: CRM — quy trình bán hàng và giai đoạn cấu hình được (theo đơn vị; nhiều quy trình, VD bán lẻ / dự án), lịch sử chuyển giai đoạn.
--   crm_stages.code: mã giai đoạn lưu ở crm_opportunities.stage. Mọi quy trình có hai giai đoạn kết thúc cố định mã 'won' (thành công) / 'lost' (không thành)
--   — báo cáo / đơn hàng đang dùng hai mã này giữ nguyên; tên hiển thị đổi được. Giai đoạn đang mở: mã tuỳ đặt, xác suất mặc định, thứ tự, màu,
--   số ngày "đứng yên" tối đa (quá thì cảnh báo trên bảng cơ hội).
--   Mỗi đơn vị có sẵn quy trình "Mặc định" với 6 giai đoạn như trước (mới, đủ điều kiện, đã báo giá, thương lượng, thành công, không thành);
--   cơ hội cũ gắn quy trình mặc định. Đơn vị tạo sau: phần mềm tự tạo quy trình mặc định khi dùng CRM lần đầu.
--   crm_stage_history: mỗi lần cơ hội đổi giai đoạn (mọi đường: màn hình, kéo thẻ, lập đơn hàng tự thắng…) — trigger, người đổi lấy từ erp.user_id.
create table if not exists crm_pipelines (
    id          serial        primary key,
    company_id  int           not null references companies(id) on delete cascade,
    code        varchar(20)   not null,
    name        varchar(100)  not null,
    is_default  boolean       not null default false,
    is_active   boolean       not null default true,
    sort        int           not null default 0,
    created_at  timestamptz   not null default now(),
    unique (company_id, code)
);
create unique index if not exists ux_crm_pipelines_default on crm_pipelines(company_id) where is_default;

create table if not exists crm_stages (
    id           serial        primary key,
    pipeline_id  int           not null references crm_pipelines(id) on delete cascade,
    code         varchar(20)   not null,
    name         varchar(100)  not null,
    kind         varchar(5)    not null default 'open' check (kind in ('open', 'won', 'lost')),
    probability  int           not null default 10 check (probability between 0 and 100),
    sort         int           not null default 0,
    color        varchar(7)    check (color ~ '^#[0-9a-fA-F]{6}$'),
    stale_days   int           check (stale_days is null or stale_days between 1 and 3650),
    is_active    boolean       not null default true,
    unique (pipeline_id, code),
    check ((kind = 'won') = (code = 'won') and (kind = 'lost') = (code = 'lost'))
);

-- Quy trình mặc định cho đơn vị đang có.
insert into crm_pipelines(company_id, code, name, is_default, sort)
select id, 'MD', 'Mặc định', true, 0 from companies c where not exists(select 1 from crm_pipelines p where p.company_id = c.id);
insert into crm_stages(pipeline_id, code, name, kind, probability, sort, color)
select p.id, s.code, s.name, s.kind, s.prob, s.sort, s.color
from crm_pipelines p cross join (values
    ('new', 'Mới', 'open', 10, 1, '#8a948c'), ('qualified', 'Đủ điều kiện', 'open', 30, 2, '#5b7fa6'), ('proposal', 'Đã báo giá', 'open', 50, 3, '#4f8f88'),
    ('negotiation', 'Thương lượng', 'open', 75, 4, '#b8893a'), ('won', 'Thành công', 'won', 100, 90, '#3f8f4f'), ('lost', 'Không thành', 'lost', 0, 91, '#c0504d')
) as s(code, name, kind, prob, sort, color)
where p.code = 'MD' and not exists(select 1 from crm_stages x where x.pipeline_id = p.id);

alter table crm_opportunities drop constraint if exists crm_opportunities_stage_check;
alter table crm_opportunities alter column stage type varchar(20);
alter table crm_opportunities add column if not exists pipeline_id int references crm_pipelines(id);
alter table crm_opportunities add column if not exists stage_changed_at timestamptz;
update crm_opportunities o set pipeline_id = p.id from crm_pipelines p where p.company_id = o.company_id and p.is_default and o.pipeline_id is null;
update crm_opportunities set stage_changed_at = coalesce(closed_at, updated_at, created_at) where stage_changed_at is null;

create table if not exists crm_stage_history (
    id              bigserial     primary key,
    opportunity_id  int           not null references crm_opportunities(id) on delete cascade,
    from_stage      varchar(20),
    to_stage        varchar(20)   not null,
    changed_at      timestamptz   not null default now(),
    user_id         int references users(id) on delete set null
);
create index if not exists ix_crm_stage_history_opp on crm_stage_history(opportunity_id, changed_at);

create or replace function crm_stage_stamp_trg() returns trigger language plpgsql as $$
begin
    if TG_OP = 'INSERT' or OLD.stage is distinct from NEW.stage then NEW.stage_changed_at := now(); end if;
    return NEW;
end $$;
create trigger trg_crm_stage_stamp before insert or update of stage on crm_opportunities
    for each row execute function crm_stage_stamp_trg();

-- Ghi lịch sử sau khi dòng cơ hội đã có (khoá ngoại crm_stage_history → crm_opportunities).
create or replace function crm_stage_history_trg() returns trigger language plpgsql as $$
begin
    if TG_OP = 'INSERT' or OLD.stage is distinct from NEW.stage then
        insert into crm_stage_history(opportunity_id, from_stage, to_stage, user_id)
        values (NEW.id, case when TG_OP = 'UPDATE' then OLD.stage end, NEW.stage, nullif(current_setting('erp.user_id', true), '')::int);
    end if;
    return null;
end $$;
create trigger trg_crm_stage_history after insert or update of stage on crm_opportunities
    for each row execute function crm_stage_history_trg();

create trigger trg_change_log after insert or update or delete on crm_pipelines
    for each row execute function erp_change_log('id', '', '');
create trigger trg_change_log after insert or update or delete on crm_stages
    for each row execute function erp_change_log('id', 'pipeline_id', 'crm_pipelines');
