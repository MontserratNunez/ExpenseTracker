using ExpenseTracker.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseTracker.Infrastructure.Persistence.Configurations;

public class CertificateConfiguration : IEntityTypeConfiguration<Certificate>
{
    public void Configure(EntityTypeBuilder<Certificate> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Institution).HasMaxLength(100);
        builder.Property(e => e.InitialAmount).HasPrecision(18, 2);
        builder.Property(e => e.OpeningPrincipal).HasPrecision(18, 2);
        builder.Property(e => e.PriorInterest).HasPrecision(18, 2);
        builder.Property(e => e.BankEffectiveAnnualRate).HasPrecision(9, 4);
        builder.Property(e => e.PaymentFrequency).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.PayoutMode).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.DayCountBasis).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(e => e.StartPrincipal);
        builder.Ignore(e => e.StartDate);

        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.PayoutAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(e => e.Rates).WithOne().HasForeignKey(r => r.CertificateId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(e => e.Payments).WithOne().HasForeignKey(p => p.CertificateId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class CertificateRateConfiguration : IEntityTypeConfiguration<CertificateRate>
{
    public void Configure(EntityTypeBuilder<CertificateRate> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.AnnualRate).HasPrecision(9, 4);
        builder.Property(e => e.Note).HasMaxLength(200);
        builder.HasIndex(e => new { e.CertificateId, e.EffectiveFrom }).IsUnique();
    }
}

public class CertificateInterestPaymentConfiguration : IEntityTypeConfiguration<CertificateInterestPayment>
{
    public void Configure(EntityTypeBuilder<CertificateInterestPayment> builder)
    {
        builder.ConfigureOwned();
        foreach (var name in new[]
                 {
                     nameof(CertificateInterestPayment.PrincipalBase), nameof(CertificateInterestPayment.GrossInterest),
                     nameof(CertificateInterestPayment.Withholding), nameof(CertificateInterestPayment.NetInterest)
                 })
            builder.Property<decimal>(name).HasPrecision(18, 2);
        builder.Property(e => e.AppliedRate).HasPrecision(9, 4);
        builder.Property(e => e.WithholdingRate).HasPrecision(9, 6);
        builder.Property(e => e.PayoutMode).HasConversion<string>().HasMaxLength(20);

        // A date is paid once.
        builder.HasIndex(e => new { e.CertificateId, e.PaymentDate }).IsUnique();
    }
}

public class InterestWithholdingRateConfiguration : IEntityTypeConfiguration<InterestWithholdingRate>
{
    public void Configure(EntityTypeBuilder<InterestWithholdingRate> builder)
    {
        builder.ToTable("InterestWithholdingRates", "ref", t =>
            t.HasCheckConstraint("CK_InterestWithholdingRates_Rate", "[Rate] >= 0 AND [Rate] < 1"));
        builder.Property(e => e.Rate).HasPrecision(9, 6);
        builder.Property(e => e.LegalReference).HasMaxLength(200);
        builder.Property(e => e.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(e => e.CreatedBy).HasMaxLength(128).HasDefaultValueSql("SUSER_SNAME()");
        builder.HasIndex(e => e.EffectiveFrom).IsUnique();

        builder.HasData(new
        {
            Id = 1, Rate = 0.10m, EffectiveFrom = new DateOnly(2012, 11, 9),
            LegalReference = "Ley 253-12, art. 306 bis; NG 07-2019"
        });
    }
}

public class BankHolidayConfiguration : IEntityTypeConfiguration<BankHoliday>
{
    public void Configure(EntityTypeBuilder<BankHoliday> builder)
    {
        builder.ToTable("BankHolidays", "ref");
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.HasIndex(e => e.Date).IsUnique();
    }
}
