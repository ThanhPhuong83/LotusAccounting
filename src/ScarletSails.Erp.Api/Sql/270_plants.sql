-- =====================================================================
-- 270_plants: nhiều nhà máy cùng một pháp nhân, chung sổ kế toán (tuỳ chọn, mặc định tắt).
--   * company_settings.multi_plant: bật tính năng. Tắt thì các cột plant_id để trống và không nơi nào đọc.
--     plant_costing: giá thành riêng từng nhà máy (mỗi nhà máy một vụ việc tập hợp chi phí), tắt = tính chung.
--   * plants: nhà máy; một nhà máy mặc định nhận đơn, kho, trung tâm chưa chỉ định. Kho, trung tâm công việc, lệnh, kế hoạch thuộc đúng một nhà máy.
--   * item_plants: mặt hàng ở từng nhà máy lấy hàng bằng cách nào (sản xuất, mua, điều chuyển từ nhà máy khác + số ngày đi đường), bộ định mức riêng.
--   * routing_operations.plant_id: quy trình riêng của nhà máy; null = quy trình chung.
--   * plant_transfers: lệnh điều chuyển; mỗi lần xuất, nhận, trả lại là một phiếu chuyển kho qua kho hàng đi đường, hao hụt là phiếu xuất kho. Hàng đi đường vẫn là tồn kho.
-- =====================================================================

alter table company_settings add column multi_plant boolean not null default false;
alter table company_settings add column plant_costing boolean not null default true;

create table plants (
    id                    serial primary key,
    company_id            int          not null references companies(id) on delete cascade,
    code                  varchar(20)  not null,
    name                  varchar(200) not null,
    address               varchar(500),
    is_default            boolean      not null default false,
    is_active             boolean      not null default true,
    job_id                int          references jobs(id),
    material_warehouse_id int,
    finished_warehouse_id int,
    note                  varchar(500),
    unique (company_id, code)
);
create unique index ux_plants_default on plants (company_id) where is_default;
create unique index ux_plants_job on plants (job_id) where job_id is not null;

alter table warehouses add column plant_id int references plants(id);
alter table warehouses add column is_transit boolean not null default false;
alter table work_centers add column plant_id int references plants(id);
alter table production_orders add column plant_id int references plants(id);
alter table production_plans add column plant_id int references plants(id);
create index ix_warehouses_plant on warehouses (plant_id) where plant_id is not null;
create index ix_production_orders_plant on production_orders (plant_id) where plant_id is not null;
alter table plants add foreign key (material_warehouse_id) references warehouses(id) on delete set null;
alter table plants add foreign key (finished_warehouse_id) references warehouses(id) on delete set null;

-- Kho, trung tâm, lệnh, kế hoạch thêm mới từ mọi đường (nhập tay, Excel, hoạch định) chưa ghi nhà máy thì vào nhà máy mặc định khi đơn vị đang bật.
create function plant_fill() returns trigger language plpgsql as $$
begin
    if new.plant_id is null then
        select p.id into new.plant_id from plants p join company_settings s on s.company_id = p.company_id and s.multi_plant
        where p.company_id = new.company_id and p.is_default;
    end if;
    return new;
end $$;
create trigger tr_plant_fill before insert on warehouses for each row execute function plant_fill();
create trigger tr_plant_fill before insert on work_centers for each row execute function plant_fill();
create trigger tr_plant_fill before insert on production_orders for each row execute function plant_fill();
create trigger tr_plant_fill before insert on production_plans for each row execute function plant_fill();

alter table routing_operations add column plant_id int references plants(id) on delete cascade;
alter table routing_operations drop constraint routing_operations_item_id_seq_key;
create unique index ux_routing_operations on routing_operations (item_id, coalesce(plant_id, 0), seq);

create table item_plants (
    id              serial primary key,
    company_id      int         not null references companies(id) on delete cascade,
    item_id         int         not null references items(id) on delete cascade,
    plant_id        int         not null references plants(id) on delete cascade,
    source          varchar(10) not null default 'auto' check (source in ('auto', 'make', 'buy', 'transfer')),
    source_plant_id int         references plants(id),
    transfer_days   int         not null default 0 check (transfer_days between 0 and 365),
    bom_id          int         references boms(id) on delete set null,
    unique (item_id, plant_id),
    check ((source = 'transfer') = (source_plant_id is not null)),
    check (source_plant_id is null or source_plant_id <> plant_id)
);
create index ix_item_plants_company on item_plants (company_id, plant_id);

create table plant_transfers (
    id                   serial primary key,
    company_id           int         not null references companies(id) on delete cascade,
    transfer_no          varchar(30) not null,
    order_date           date        not null,
    ship_date            date        not null,
    due_date             date        not null,
    from_plant_id        int         not null references plants(id),
    to_plant_id          int         not null references plants(id),
    from_warehouse_id    int         not null references warehouses(id),
    to_warehouse_id      int         not null references warehouses(id),
    transit_warehouse_id int         not null references warehouses(id),
    status               varchar(10) not null default 'open' check (status in ('open', 'done', 'cancelled')),
    note                 varchar(500),
    created_by           int,
    created_at           timestamptz not null default now(),
    unique (company_id, transfer_no),
    check (from_plant_id <> to_plant_id),
    check (due_date >= ship_date)
);
create index ix_plant_transfers_status on plant_transfers (company_id, status);

create table plant_transfer_lines (
    id          serial primary key,
    transfer_id int           not null references plant_transfers(id) on delete cascade,
    line_no     int           not null,
    item_id     int           not null references items(id),
    quantity    numeric(18,3) not null check (quantity > 0),
    note        varchar(300),
    unique (transfer_id, item_id)
);

create table plant_transfer_moves (
    id          serial primary key,
    transfer_id int         not null references plant_transfers(id) on delete cascade,
    kind        varchar(8)  not null check (kind in ('ship', 'receive', 'return', 'loss')),
    move_date   date        not null,
    voucher_id  bigint      not null references vouchers(id),
    reason      varchar(500),
    created_by  int,
    created_at  timestamptz not null default now(),
    check (kind not in ('return', 'loss') or reason is not null)
);
create index ix_plant_transfer_moves_transfer on plant_transfer_moves (transfer_id);
create unique index ux_plant_transfer_moves_voucher on plant_transfer_moves (voucher_id);

alter table mrp_planned_orders add column plant_id int references plants(id) on delete set null;
alter table mrp_planned_orders add column source_plant_id int references plants(id) on delete set null;
alter table mrp_planned_orders add column transfer_id int references plant_transfers(id) on delete set null;
alter table mrp_advices add column plant_id int references plants(id) on delete set null;

-- Phạm vi dữ liệu theo nhà máy: người dùng thấy mọi kho thuộc nhà máy, kể cả kho thêm sau.
alter table user_data_scopes add column plant_id int references plants(id) on delete cascade;
alter table user_data_scopes drop constraint user_data_scopes_one_dim;
alter table user_data_scopes add constraint user_data_scopes_one_dim check (num_nonnulls(warehouse_id, stat_code_id, job_id, plant_id) = 1);
drop index ux_user_data_scopes;
create unique index ux_user_data_scopes on user_data_scopes (company_id, user_id, coalesce(warehouse_id, 0), coalesce(stat_code_id, 0), coalesce(job_id, 0), coalesce(plant_id, 0));

create or replace function user_scope_ids(p_company int, p_user int, p_dim text) returns int[]
language sql stable as $$
    with recursive base as (
        select case p_dim when 'warehouse' then s.warehouse_id when 'job' then s.job_id else s.stat_code_id end as id
        from user_data_scopes s
        where s.company_id = p_company and s.user_id = p_user
          and case p_dim when 'warehouse' then s.warehouse_id when 'job' then s.job_id else s.stat_code_id end is not null
        union
        select w.id from user_data_scopes s join warehouses w on w.plant_id = s.plant_id
        where p_dim = 'warehouse' and s.company_id = p_company and s.user_id = p_user
        union
        -- Nhà máy chưa có kho nào: vẫn là bị giới hạn, không phải thấy hết.
        select 0 from user_data_scopes s where p_dim = 'warehouse' and s.company_id = p_company and s.user_id = p_user and s.plant_id is not null
    ), tree as (
        select id from base
        union
        select c.id from stat_codes c join tree t on c.parent_id = t.id where p_dim = 'stat_code'
    )
    select array_agg(distinct id order by id) from tree
$$;
