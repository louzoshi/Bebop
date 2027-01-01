using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrustFinance.Domain.Entities;

namespace TrustFinance.Data.Mappings;

public class StudyItemMap : IEntityTypeConfiguration<StudyItem>
{
    public void Configure(EntityTypeBuilder<StudyItem> builder)
    {
        builder.ToTable("StudyItems");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Title).IsRequired().HasMaxLength(StudyItem.MaxTitleLength);
        builder.Property(s => s.Institution).HasMaxLength(StudyItem.MaxInstitutionLength);
        builder.Property(s => s.Link).HasMaxLength(StudyItem.MaxLinkLength);

        builder.HasIndex(s => s.UserId);

        builder.HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(s => s.Version).IsConcurrencyToken();
    }
}
