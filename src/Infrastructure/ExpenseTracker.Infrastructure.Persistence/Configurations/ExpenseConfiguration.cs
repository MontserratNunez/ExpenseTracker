using ExpenseTracker.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseTracker.Infrastructure.Persistence.Configurations;

public class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.AmountInBase).HasPrecision(18, 2);
        builder.Property(e => e.ExchangeRateUsed).HasPrecision(18, 6);
        builder.Property(e => e.ChargedAmount).HasPrecision(18, 2);
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.PaymentMethod).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Notes).HasMaxLength(500);

        builder.HasOne(e => e.Category)
            .WithMany()
            .HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(e => e.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CreditCardBalance>()
            .WithMany()
            .HasForeignKey(e => e.CreditCardBalanceId)
            .OnDelete(DeleteBehavior.Restrict);

        // The expenses an occurrence produced stay when its template is deleted: they are real.
        builder.HasOne<RecurringExpense>()
            .WithMany()
            .HasForeignKey(e => e.RecurringExpenseId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(e => new { e.UserId, e.Date });

        // An occurrence is confirmed once.
        builder.HasIndex(e => new { e.RecurringExpenseId, e.OccurrenceDate })
            .IsUnique()
            .HasFilter("[RecurringExpenseId] IS NOT NULL");
    }
}

public class RecurringExpenseConfiguration : IEntityTypeConfiguration<RecurringExpense>
{
    public void Configure(EntityTypeBuilder<RecurringExpense> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.Frequency).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.DefaultPaymentMethod).HasConversion<string>().HasMaxLength(20);

        builder.HasOne(e => e.Category)
            .WithMany()
            .HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(e => e.DefaultAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.UserId, e.StartDate });
    }
}

public class IncomeConfiguration : IEntityTypeConfiguration<Income>
{
    public void Configure(EntityTypeBuilder<Income> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Description).IsRequired().HasMaxLength(200);
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.AmountInBase).HasPrecision(18, 2);
        builder.Property(e => e.ExchangeRateUsed).HasPrecision(18, 6);
        foreach (var name in new[] { nameof(Income.GrossAmount), nameof(Income.SfsAmount), nameof(Income.AfpAmount), nameof(Income.IsrAmount), nameof(Income.OtherDeductions) })
            builder.Property<decimal>(name).HasPrecision(18, 2);
        builder.Property(e => e.DeductionMode).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.IncomeKind).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(10);

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(e => e.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<IncomeSource>()
            .WithMany()
            .HasForeignKey(e => e.IncomeSourceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.UserId, e.Date });
        builder.HasIndex(e => new { e.IncomeSourceId, e.OccurrenceDate })
            .IsUnique()
            .HasFilter("[IncomeSourceId] IS NOT NULL");
    }
}

public class SkippedOccurrenceConfiguration : IEntityTypeConfiguration<SkippedOccurrence>
{
    public void Configure(EntityTypeBuilder<SkippedOccurrence> builder)
    {
        builder.ConfigureOwned();

        builder.HasOne<RecurringExpense>()
            .WithMany()
            .HasForeignKey(e => e.RecurringExpenseId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<IncomeSource>()
            .WithMany()
            .HasForeignKey(e => e.IncomeSourceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(e => new { e.RecurringExpenseId, e.OccurrenceDate });
        builder.HasIndex(e => new { e.IncomeSourceId, e.OccurrenceDate });
    }
}
