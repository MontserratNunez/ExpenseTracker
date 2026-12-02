using ExpenseTracker.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseTracker.Infrastructure.Persistence.Configurations;

public class CreditCardConfiguration : IEntityTypeConfiguration<CreditCard>
{
    public void Configure(EntityTypeBuilder<CreditCard> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.Property(e => e.Issuer).HasMaxLength(100);
        builder.HasIndex(e => new { e.UserId, e.Name }).IsUnique();

        builder.HasMany(e => e.Balances)
            .WithOne()
            .HasForeignKey(b => b.CreditCardId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class CreditCardBalanceConfiguration : IEntityTypeConfiguration<CreditCardBalance>
{
    public void Configure(EntityTypeBuilder<CreditCardBalance> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.CreditLimit).HasPrecision(18, 2);
        builder.Property(e => e.OverLimitAllowance).HasPrecision(18, 2);
        builder.Property(e => e.OpeningBalance).HasPrecision(18, 2);
        builder.Property(e => e.AnnualInterestRate).HasPrecision(8, 4);
        builder.Property(e => e.MinimumPaymentPercent).HasPrecision(8, 4);
        builder.HasIndex(e => new { e.CreditCardId, e.Currency }).IsUnique();
    }
}

public class CreditCardPaymentConfiguration : IEntityTypeConfiguration<CreditCardPayment>
{
    public void Configure(EntityTypeBuilder<CreditCardPayment> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.AmountDebited).HasPrecision(18, 2);
        builder.Property(e => e.AmountCredited).HasPrecision(18, 2);
        builder.Property(e => e.Notes).HasMaxLength(200);

        builder.HasOne<CreditCardBalance>().WithMany().HasForeignKey(e => e.CreditCardBalanceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.FromAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.UserId, e.Date });
    }
}
