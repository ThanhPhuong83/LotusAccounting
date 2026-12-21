using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Báo cáo từ chi tiết lương theo nhân viên (payroll_employee_lines, gửi kèm bảng lương): bảng thanh toán tiền lương của một tháng,
/// tổng hợp lương nhân viên cả năm, khấu trừ thuế TNCN (số liệu tờ khai theo kỳ, danh sách theo nhân viên, bản in chứng từ khấu trừ).
/// Tháng đã hạch toán nhưng không có chi tiết nhân viên được báo riêng (months_without_detail).
/// </summary>
public static class PayrollEmployeeEndpoints
{
    internal sealed record EmpRow(int Month, string EmployeeCode, string EmployeeName, string? TaxCode, string? IdCardNo, string Department, string Residency,
        decimal? WorkDays, decimal BaseSalary, decimal Gross, decimal Taxable, decimal EmpSi, decimal EmpHi, decimal EmpUi, decimal EmpUnion, int Dependents,
        decimal FamilyDeduction, decimal Assessable, decimal Pit, decimal OtherDeduct, decimal Net, decimal CoSi, decimal CoHi, decimal CoUi, decimal CoUnion)
    {
        public decimal Insurance => EmpSi + EmpHi + EmpUi;
    }

    internal static async Task<(List<EmpRow> Rows, List<int> Missing)> Load(Db db, int companyId, int year, int from, int to)
    {
        await using var conn = await db.OpenAsync();
        return await Load(conn, companyId, year, from, to);
    }

    /// <summary>Như trên, trên kết nối người gọi đang giữ (không mở kết nối thứ hai).</summary>
    internal static async Task<(List<EmpRow> Rows, List<int> Missing)> Load(System.Data.IDbConnection conn, int companyId, int year, int from, int to)
    {
        if (year is < 2000 or > 2100 || from is < 1 or > 12 || to is < 1 or > 12 || from > to) throw new ErpException("Kỳ không hợp lệ.");
        var rows = (await conn.QueryAsync<EmpRow>("""
            select b.month as "Month", e.employee_code as "EmployeeCode", e.employee_name as "EmployeeName", e.tax_code as "TaxCode", e.id_card_no as "IdCardNo",
                   e.department as "Department", e.residency as "Residency", e.work_days as "WorkDays", e.base_salary as "BaseSalary", e.gross as "Gross",
                   e.taxable as "Taxable", e.emp_si as "EmpSi", e.emp_hi as "EmpHi", e.emp_ui as "EmpUi", e.emp_union as "EmpUnion", e.dependents as "Dependents",
                   e.family_deduction as "FamilyDeduction", e.assessable as "Assessable", e.pit as "Pit", e.other_deduct as "OtherDeduct", e.net as "Net",
                   e.co_si as "CoSi", e.co_hi as "CoHi", e.co_ui as "CoUi", e.co_union as "CoUnion"
            from payroll_employee_lines e join payroll_batches b on b.id = e.batch_id
            where b.company_id = @companyId and b.year = @year and b.month between @from and @to
            order by b.month, e.department, e.employee_code
            """, new { companyId, year, from, to })).ToList();
        var missing = (await conn.QueryAsync<int>("""
            select b.month from payroll_batches b where b.company_id = @companyId and b.year = @year and b.month between @from and @to
              and not exists(select 1 from payroll_employee_lines e where e.batch_id = b.id)
            order by b.month
            """, new { companyId, year, from, to })).ToList();
        return (rows, missing);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/payroll").RequireAuthorization().CompanyScope();

        // Bảng thanh toán tiền lương của một tháng (theo nhân viên).
        g.MapGet("/employees", async (HttpContext ctx, Db db, int year, int month) =>
        {
            var (rows, missing) = await Load(db, ctx.CompanyId(), year, month, month);
            return Results.Ok(new
            {
                year, month, without_detail = missing.Count > 0,
                rows = rows.Select(r => new
                {
                    employee_code = r.EmployeeCode, employee_name = r.EmployeeName, tax_code = r.TaxCode, id_card_no = r.IdCardNo, department = r.Department,
                    residency = r.Residency, work_days = r.WorkDays, base_salary = r.BaseSalary, gross = r.Gross, taxable = r.Taxable, emp_si = r.EmpSi,
                    emp_hi = r.EmpHi, emp_ui = r.EmpUi, emp_union = r.EmpUnion, dependents = r.Dependents, family_deduction = r.FamilyDeduction,
                    assessable = r.Assessable, pit = r.Pit, other_deduct = r.OtherDeduct, net = r.Net, co_si = r.CoSi, co_hi = r.CoHi, co_ui = r.CoUi,
                    co_union = r.CoUnion,
                }),
            });
        }).RequirePerm(Perm.ReportView);

        // Tổng hợp lương nhân viên cả năm: tổng thu nhập, bảo hiểm, thuế, thực lĩnh, tổng thu nhập từng tháng.
        g.MapGet("/employee-summary", async (HttpContext ctx, Db db, int year) =>
        {
            var (rows, missing) = await Load(db, ctx.CompanyId(), year, 1, 12);
            var list = rows.GroupBy(r => r.EmployeeCode, StringComparer.OrdinalIgnoreCase).Select(gr =>
            {
                var last = gr.Last();
                var months = new decimal[12];
                foreach (var r in gr) months[r.Month - 1] += r.Gross;
                return new
                {
                    employee_code = last.EmployeeCode, employee_name = last.EmployeeName, department = last.Department,
                    tax_code = gr.LastOrDefault(r => r.TaxCode is not null)?.TaxCode,
                    residency = last.Residency, months_paid = gr.Select(r => r.Month).Distinct().Count(),
                    gross = gr.Sum(r => r.Gross), taxable = gr.Sum(r => r.Taxable), insurance = gr.Sum(r => r.Insurance), emp_union = gr.Sum(r => r.EmpUnion),
                    pit = gr.Sum(r => r.Pit), other_deduct = gr.Sum(r => r.OtherDeduct), net = gr.Sum(r => r.Net),
                    employer = gr.Sum(r => r.CoSi + r.CoHi + r.CoUi + r.CoUnion), m = months,
                };
            }).OrderBy(x => x.department, StringComparer.CurrentCulture).ThenBy(x => x.employee_code, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(new { year, months_without_detail = missing, rows = list });
        }).RequirePerm(Perm.ReportView);

        // Khấu trừ thuế TNCN của kỳ (tháng / quý / năm): số liệu tờ khai + danh sách theo nhân viên.
        g.MapGet("/pit", async (HttpContext ctx, Db db, int year, int from, int to) =>
        {
            var (rows, missing) = await Load(db, ctx.CompanyId(), year, from, to);
            var d = PayrollEmployees.Declare(rows.Select(r => new PitRow(r.EmployeeCode, r.Residency, r.Taxable, r.Pit)).ToList());
            var list = rows.GroupBy(r => r.EmployeeCode, StringComparer.OrdinalIgnoreCase).Select(gr =>
            {
                var last = gr.Last();
                return new
                {
                    employee_code = last.EmployeeCode, employee_name = last.EmployeeName, tax_code = gr.LastOrDefault(r => r.TaxCode is not null)?.TaxCode,
                    id_card_no = gr.LastOrDefault(r => r.IdCardNo is not null)?.IdCardNo,
                    department = last.Department, residency = last.Residency, residency_label = PayrollEmployees.ResidencyLabel(last.Residency),
                    months = gr.Select(r => r.Month).Distinct().Count(), from_month = gr.Min(r => r.Month), to_month = gr.Max(r => r.Month),
                    gross = gr.Sum(r => r.Gross), taxable = gr.Sum(r => r.Taxable), insurance = gr.Sum(r => r.Insurance), dependents = last.Dependents,
                    family_deduction = gr.Sum(r => r.FamilyDeduction), assessable = gr.Sum(r => r.Assessable), pit = gr.Sum(r => r.Pit),
                };
            }).OrderBy(x => x.employee_code, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(new
            {
                year, from, to, months_without_detail = missing,
                declaration = new
                {
                    employees = d.Employees, contract_employees = d.ContractEmployees, withheld = d.Withheld, withheld_resident = d.WithheldResident,
                    withheld_nonresident = d.WithheldNonResident, taxable = d.Taxable, taxable_contract = d.TaxableContract, taxable_casual = d.TaxableCasual,
                    taxable_nonresident = d.TaxableNonResident, taxable_withheld = d.TaxableWithheld, taxable_withheld_resident = d.TaxableWithheldResident,
                    taxable_withheld_nonresident = d.TaxableWithheldNonResident, pit = d.Pit, pit_resident = d.PitResident, pit_nonresident = d.PitNonResident,
                },
                rows = list,
            });
        }).RequirePerm(Perm.ReportView);

        // Bản in chứng từ khấu trừ thuế TNCN của một nhân viên cho kỳ.
        g.MapGet("/pit-certificate", async (HttpContext ctx, Db db, int year, int from, int to, string code) =>
        {
            var companyId = ctx.CompanyId();
            var (rows, _) = await Load(db, companyId, year, from, to);
            var mine = rows.Where(r => string.Equals(r.EmployeeCode, code?.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Count == 0) throw new ErpException($"Không có lương của nhân viên {code} trong kỳ.", 404);
            await using var conn = await db.OpenAsync();
            var company = await conn.QuerySingleAsync<PrintCompany>("""
                select name as "Name", address as "Address", tax_code as "TaxCode", director as "Director", chief_accountant as "ChiefAccountant",
                       cashier as "Cashier" from companies where id = @companyId
                """, new { companyId });
            var phone = await conn.ExecuteScalarAsync<string?>("select phone from companies where id = @companyId", new { companyId });
            var last = mine[^1];
            var pdf = VoucherPrint.PitCertificate(new PitCertificateDoc(company, phone, last.EmployeeCode, last.EmployeeName,
                mine.LastOrDefault(r => r.TaxCode is not null)?.TaxCode, mine.LastOrDefault(r => r.IdCardNo is not null)?.IdCardNo,
                last.Residency, year, mine.Min(r => r.Month), mine.Max(r => r.Month), mine.Sum(r => r.Taxable), mine.Sum(r => r.Insurance),
                mine.Sum(r => r.Assessable), mine.Sum(r => r.Pit)));
            return Results.File(pdf, Pdf.ContentType, $"Chung_tu_khau_tru_TNCN_{last.EmployeeCode}_{year}.pdf");
        }).RequirePerm(Perm.ReportView);
    }
}
