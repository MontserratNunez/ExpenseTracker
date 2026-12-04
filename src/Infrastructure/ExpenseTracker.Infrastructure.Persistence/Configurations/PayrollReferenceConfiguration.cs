using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseTracker.Infrastructure.Persistence.Configurations;

/// <summary>
/// Reference data of the "ref" schema. The initial values are seeded here; later ones are inserted by an administrator
/// with the scripts of database/reference-data, never with migrations.
/// </summary>
public class PayrollDeductionRateConfiguration : IEntityTypeConfiguration<PayrollDeductionRate>
{
    public void Configure(EntityTypeBuilder<PayrollDeductionRate> builder)
    {
        builder.ToTable("PayrollDeductionRates", "ref", t =>
        {
            t.HasCheckConstraint("CK_PayrollDeductionRates_Rate", "[EmployeeRate] >= 0 AND [EmployeeRate] < 1");
            t.HasCheckConstraint("CK_PayrollDeductionRates_Cap", "[MonthlySalaryCap] > 0");
        });
        builder.Property(e => e.Code).HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.EmployeeRate).HasPrecision(9, 6);
        builder.Property(e => e.MonthlySalaryCap).HasPrecision(18, 2);
        builder.Property(e => e.LegalReference).HasMaxLength(200);
        builder.Property(e => e.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(e => e.CreatedBy).HasMaxLength(128).HasDefaultValueSql("SUSER_SNAME()");
        builder.HasIndex(e => new { e.Code, e.EffectiveFrom }).IsUnique();

        var from = new DateOnly(2026, 2, 1);
        builder.HasData(
            new { Id = 1, Code = PayrollDeductionCode.SFS, EmployeeRate = 0.0304m, MonthlySalaryCap = 232230m, EffectiveFrom = from, LegalReference = "Resolución TSS 01-2025" },
            new { Id = 2, Code = PayrollDeductionCode.AFP, EmployeeRate = 0.0287m, MonthlySalaryCap = 464460m, EffectiveFrom = from, LegalReference = "Resolución TSS 01-2025" });
    }
}

public class IncomeTaxBracketConfiguration : IEntityTypeConfiguration<IncomeTaxBracket>
{
    private const string Scale2026 = "DGII DDG-AR1-2026-00001";
    private const string Law2027 = "Ley 30-26 — verificar resolución DGII";

    public void Configure(EntityTypeBuilder<IncomeTaxBracket> builder)
    {
        builder.ToTable("IncomeTaxBrackets", "ref", t =>
        {
            t.HasCheckConstraint("CK_IncomeTaxBrackets_Rate", "[Rate] >= 0 AND [Rate] < 1");
            t.HasCheckConstraint("CK_IncomeTaxBrackets_Range", "[ToAmount] IS NULL OR [ToAmount] > [FromAmount]");
        });
        builder.Property(e => e.FromAmount).HasPrecision(18, 2);
        builder.Property(e => e.ToAmount).HasPrecision(18, 2);
        builder.Property(e => e.Rate).HasPrecision(9, 6);
        builder.Property(e => e.FixedAmount).HasPrecision(18, 2);
        builder.Property(e => e.LegalReference).HasMaxLength(200);
        builder.Property(e => e.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(e => e.CreatedBy).HasMaxLength(128).HasDefaultValueSql("SUSER_SNAME()");
        builder.HasIndex(e => new { e.EffectiveFrom, e.Order }).IsUnique();

        builder.HasData(
            Step(1, 2026, 1, 0m, 416220m, 0m, 0m, Scale2026),
            Step(2, 2026, 2, 416220m, 624329m, 0.15m, 0m, Scale2026),
            Step(3, 2026, 3, 624329m, 867123m, 0.20m, 31216m, Scale2026),
            Step(4, 2026, 4, 867123m, null, 0.25m, 79776m, Scale2026),
            Step(5, 2027, 1, 0m, 480000m, 0m, 0m, Law2027),
            Step(6, 2027, 2, 480000m, 685000m, 0.15m, 0m, Law2027),
            Step(7, 2027, 3, 685000m, 910000m, 0.20m, 30750m, Law2027),
            Step(8, 2027, 4, 910000m, 4800000m, 0.25m, 75750m, Law2027),
            Step(9, 2027, 5, 4800000m, null, 0.27m, 1048250m, Law2027));
    }

    private static object Step(int id, int year, int order, decimal from, decimal? to, decimal rate, decimal fixedAmount, string reference)
        => new { Id = id, EffectiveFrom = new DateOnly(year, 1, 1), Order = order, FromAmount = from, ToAmount = to, Rate = rate, FixedAmount = fixedAmount, LegalReference = reference };
}
