using ExpenseTracker.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseTracker.Infrastructure.Persistence.Configurations;

public class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.Property(e => e.AccountType).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Purpose).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.OpeningBalance).HasPrecision(18, 2);
        builder.HasIndex(e => new { e.UserId, e.Name }).IsUnique();
    }
}

public class TransferConfiguration : IEntityTypeConfiguration<Transfer>
{
    public void Configure(EntityTypeBuilder<Transfer> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.AmountFrom).HasPrecision(18, 2);
        builder.Property(e => e.AmountTo).HasPrecision(18, 2);
        builder.Property(e => e.Description).HasMaxLength(200);

        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.FromAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.ToAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.UserId, e.Date });
    }
}

public class AccountAdjustmentConfiguration : IEntityTypeConfiguration<AccountAdjustment>
{
    public void Configure(EntityTypeBuilder<AccountAdjustment> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.Reason).IsRequired().HasMaxLength(200);

        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.UserId, e.Date });
    }
}
