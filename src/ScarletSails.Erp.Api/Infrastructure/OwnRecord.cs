using System.Data;
using Dapper;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Kiểm bản ghi thuộc đơn vị đang làm việc TRƯỚC khi báo bất kỳ lý do nào khác (đã có chứng từ, đã dùng…): người đơn vị khác đoán mã số
/// chỉ nhận "không tìm thấy", không biết bản ghi có thật hay số chứng từ của nó.
/// </summary>
public static class OwnRecord
{
    /// <param name="table">Tên bảng — hằng trong mã nguồn, không lấy từ yêu cầu.</param>
    public static async Task EnsureAsync(IDbConnection conn, IDbTransaction? tx, string table, long id, int companyId, string notFound)
    {
        if (!await conn.ExecuteScalarAsync<bool>($"select exists(select 1 from {table} where id = @id and company_id = @companyId)", new { id, companyId }, tx))
            throw new ErpException(notFound, 404);
    }
}
