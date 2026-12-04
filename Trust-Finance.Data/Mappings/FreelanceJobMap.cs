using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrustFinance.Domain.Entities;

namespace TrustFinance.Data.Mappings;

public class FreelanceJobMap : IEntityTypeConfiguration<FreelanceJob>
{
    public void Configure(EntityTypeBuilder<FreelanceJob> builder)
    {
        builder.ToTable("FreelanceJobs");
        builder.HasKey(j => j.Id);
        builder.Property(j => j.Client).IsRequired().HasMaxLength(FreelanceJob.MaxClientLength);
        builder.Property(j => j.Title).IsRequired().HasMaxLength(FreelanceJob.MaxTitleLength);
        builder.Property(j => j.Notes).HasMaxLength(FreelanceJob.MaxNotesLength);
        builder.Property(j => j.Amount).IsRequired().HasPrecision(18, 2);
        builder.Property(j => j.Status).IsRequired();

        // The screen lists one user's jobs grouped by where they stand.
        builder.HasIndex(j => new { j.UserId, j.Status });

        // The income row a payment produced. Deleting that row by hand leaves the job
        // paid but no longer pointing at it, rather than taking the job with it.
        builder.HasOne(j => j.Transaction)
            .WithMany()
            .HasForeignKey(j => j.TransactionId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(j => j.User)
            .WithMany()
            .HasForeignKey(j => j.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(j => j.Version).IsConcurrencyToken();
    }
}
