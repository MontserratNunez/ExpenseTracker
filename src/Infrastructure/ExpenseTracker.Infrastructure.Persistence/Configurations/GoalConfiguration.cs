using ExpenseTracker.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ExpenseTracker.Infrastructure.Persistence.Configurations;

public class GoalConfiguration : IEntityTypeConfiguration<Goal>
{
    public void Configure(EntityTypeBuilder<Goal> builder)
    {
        builder.ConfigureOwned();
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.Property(e => e.TargetAmount).HasPrecision(18, 2);
        builder.Property(e => e.Period).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Icon).HasMaxLength(50);
        builder.Property(e => e.TrackingMode).HasConversion<string>().HasMaxLength(20);
    }
}

public class GoalAccountConfiguration : IEntityTypeConfiguration<GoalAccount>
{
    public void Configure(EntityTypeBuilder<GoalAccount> builder)
    {
        builder.ConfigureOwned();

        // A link disappears with its goal or its account.
        builder.HasOne<Goal>().WithMany().HasForeignKey(e => e.GoalId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(e => new { e.GoalId, e.AccountId }).IsUnique();
    }
}
