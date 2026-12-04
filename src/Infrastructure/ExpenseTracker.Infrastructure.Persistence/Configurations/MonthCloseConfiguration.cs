using ExpenseTracker.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseTracker.Infrastructure.Persistence.Configurations;

public class MonthCloseConfiguration : IEntityTypeConfiguration<MonthClose>
{
    public void Configure(EntityTypeBuilder<MonthClose> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Income).HasPrecision(18, 2);
        builder.Property(e => e.GrossIncome).HasPrecision(18, 2);
        builder.Property(e => e.Deductions).HasPrecision(18, 2);
        builder.Property(e => e.Used).HasPrecision(18, 2);
        builder.Property(e => e.Saved).HasPrecision(18, 2);
        builder.Property(e => e.SavingsTarget).HasPrecision(18, 2);
        builder.Property(e => e.NetWorth).HasPrecision(18, 2);
        builder.HasIndex(e => new { e.UserId, e.Year, e.Month }).IsUnique();
    }
}

public class AccountMonthBalanceConfiguration : IEntityTypeConfiguration<AccountMonthBalance>
{
    public void Configure(EntityTypeBuilder<AccountMonthBalance> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Balance).HasPrecision(18, 2);
        builder.HasIndex(e => new { e.UserId, e.Year, e.Month });
    }
}
