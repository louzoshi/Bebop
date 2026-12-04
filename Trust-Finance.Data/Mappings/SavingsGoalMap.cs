using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrustFinance.Domain.Entities;

namespace TrustFinance.Data.Mappings;

public class SavingsGoalMap : IEntityTypeConfiguration<SavingsGoal>
{
    public void Configure(EntityTypeBuilder<SavingsGoal> builder)
    {
        builder.ToTable("SavingsGoals");
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Name).IsRequired().HasMaxLength(SavingsGoal.MaxNameLength);
        builder.Property(g => g.TargetAmount).IsRequired().HasPrecision(18, 2);
        builder.Property(g => g.SavedAmount).IsRequired().HasPrecision(18, 2);

        builder.HasIndex(g => g.UserId);

        builder.HasOne(g => g.User)
            .WithMany()
            .HasForeignKey(g => g.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(g => g.Version).IsConcurrencyToken();
    }
}
