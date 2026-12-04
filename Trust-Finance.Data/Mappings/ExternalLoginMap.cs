using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrustFinance.Domain.Entities;

namespace TrustFinance.Data.Mappings;

public class ExternalLoginMap : IEntityTypeConfiguration<ExternalLogin>
{
    public void Configure(EntityTypeBuilder<ExternalLogin> builder)
    {
        builder.ToTable("ExternalLogins");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Provider).IsRequired().HasMaxLength(ExternalLogin.MaxProviderLength);
        builder.Property(l => l.ProviderKey).IsRequired().HasMaxLength(ExternalLogin.MaxKeyLength);
        builder.Property(l => l.Email).IsRequired().HasMaxLength(ExternalLogin.MaxEmailLength);

        // One identity opens one account — the database is the last word on that.
        builder.HasIndex(l => new { l.Provider, l.ProviderKey }).IsUnique();

        // And one account has at most one identity per provider, so "Desconectar Google"
        // is never ambiguous.
        builder.HasIndex(l => new { l.UserId, l.Provider }).IsUnique();

        builder.HasOne(l => l.User)
            .WithMany()
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
