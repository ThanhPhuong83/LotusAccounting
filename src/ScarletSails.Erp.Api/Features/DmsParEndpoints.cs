using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record DmsParLine(int ItemId, decimal ParQty);
public sealed record DmsParInput(int? OutletTypeId, int? PartnerId, List<DmsParLine>? Lines);

/// <summary>
/// Tồn chuẩn (316): mức hàng cần có trên kệ, khai theo loại điểm bán; từng điểm bán có thể khai riêng (thay mức của loại, 0 = không cần mặt hàng đó).
/// Điện thoại gợi ý số đặt = tồn chuẩn − số đếm trên kệ của lần ghé.
/// </summary>
public static class DmsParEndpoints
{
    public sealed record ParRow(int ItemId, string Code, string Name, string Unit, decimal? TypePar, decimal? OwnPar);

    /// <summary>Mức của một loại điểm bán, hoặc của một điểm bán (mức theo loại của điểm kèm mức riêng).</summary>
    public static async Task<List<ParRow>> RowsAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int? typeId, int? partnerId, bool activeOnly)
        => (await conn.QueryAsync<ParRow>("""
            with t as (select coalesce(@typeId::int, (select outlet_type_id from dms_outlets where partner_id = @partnerId::int)) as type_id),
            ty as (select item_id, par_qty from dms_par_levels, t where company_id = @companyId and outlet_type_id = t.type_id),
            ow as (select item_id, par_qty from dms_par_levels where company_id = @companyId and partner_id = @partnerId::int)
            select i.id as "ItemId", i.code as "Code", i.name as "Name", i.unit as "Unit", ty.par_qty as "TypePar", ow.par_qty as "OwnPar"
            from ty full join ow on ow.item_id = ty.item_id join items i on i.id = coalesce(ty.item_id, ow.item_id)
            where not @activeOnly or i.is_active
            order by i.code
            """, new { companyId, typeId, partnerId, activeOnly }, tx)).ToList();

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/dms").RequireAuthorization().CompanyScope();

        g.MapGet("/par-levels", async (HttpContext ctx, Db db, int? outletTypeId, int? partnerId) =>
        {
            var companyId = ctx.CompanyId();
            if (outletTypeId is null == partnerId is null) throw new ErpException("Chọn loại điểm bán hoặc một điểm bán.");
            await using var conn = await db.OpenAsync();
            await EnsureOwnerAsync(conn, null, companyId, outletTypeId, partnerId);
            if (partnerId is int p) await DmsStore.EnsureOwnerAreaAsync(ctx, conn, null, "dms_outlet_id", p);
            return Results.Ok(await RowsAsync(conn, null, companyId, outletTypeId, partnerId, activeOnly: false));
        }).RequirePerm(Perm.DmsView);

        // Thay toàn bộ mức của loại điểm bán / mức riêng của điểm bán.
        g.MapPut("/par-levels", async (HttpContext ctx, Db db, DmsParInput i) =>
        {
            var companyId = ctx.CompanyId();
            if (i.OutletTypeId is null == i.PartnerId is null) throw new ErpException("Chọn loại điểm bán hoặc một điểm bán.");
            var lines = i.Lines ?? [];
            if (lines.Count > 300) throw new ErpException("Tối đa 300 mặt hàng.");
            if (lines.GroupBy(l => l.ItemId).Any(x => x.Count() > 1)) throw new ErpException("Mặt hàng lặp lại.");
            if (lines.Any(l => l.ParQty < 0 || l.ParQty > 1_000_000 || decimal.Round(l.ParQty, 3) != l.ParQty)) throw new ErpException("Tồn chuẩn không âm, tối đa 1.000.000 và 3 số lẻ.");
            if (i.OutletTypeId is not null && lines.Any(l => l.ParQty == 0)) throw new ErpException("Tồn chuẩn của loại điểm bán phải lớn hơn 0 — không cần mặt hàng nào thì bỏ dòng đó.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var label = await EnsureOwnerAsync(conn, tx, companyId, i.OutletTypeId, i.PartnerId, forUpdate: true);
            var ids = lines.Select(l => l.ItemId).ToArray();
            if (await conn.ExecuteScalarAsync<int>("select count(*)::int from items where company_id = @companyId and id = any(@ids) and item_type in ('goods', 'finished')",
                    new { companyId, ids }, tx) != ids.Length)
                throw new ErpException("Tồn chuẩn chỉ khai cho hàng hoá, thành phẩm của đơn vị.");
            await conn.ExecuteAsync("delete from dms_par_levels where company_id = @companyId and (outlet_type_id = @OutletTypeId or partner_id = @PartnerId)",
                new { companyId, i.OutletTypeId, i.PartnerId }, tx);
            foreach (var l in lines)
                await conn.ExecuteAsync("insert into dms_par_levels(company_id, outlet_type_id, partner_id, item_id, par_qty) values (@companyId, @OutletTypeId, @PartnerId, @ItemId, @ParQty)",
                    new { companyId, i.OutletTypeId, i.PartnerId, l.ItemId, l.ParQty }, tx);
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "dms_par_levels", i.OutletTypeId ?? i.PartnerId, $"Tồn chuẩn {label}: {lines.Count} mặt hàng");
            await tx.CommitAsync();
            return Results.Ok();
        }).RequirePerm(Perm.DmsManage);
    }

    /// <summary>Loại điểm bán / điểm bán thuộc đơn vị; trả tên để ghi nhật ký. Khoá dòng khi ghi: hai người lưu cùng lúc không lẫn dòng.</summary>
    private static async Task<string> EnsureOwnerAsync(IDbConnection conn, IDbTransaction? tx, int companyId, int? typeId, int? partnerId, bool forUpdate = false)
        => await conn.ExecuteScalarAsync<string?>((typeId is not null
               ? "select 'loại điểm bán ' || t.code from dms_outlet_types t where t.id = @typeId and t.company_id = @companyId"
               : "select 'điểm bán ' || p.code from dms_outlets t join partners p on p.id = t.partner_id where t.partner_id = @partnerId and t.company_id = @companyId")
               + (forUpdate ? " for update of t" : ""), new { typeId, partnerId, companyId }, tx)
           ?? throw new ErpException(typeId is not null ? "Không tìm thấy loại điểm bán." : "Không tìm thấy điểm bán.", 404);
}
