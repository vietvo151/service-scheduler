using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Common.Persistence.Configurations;

public sealed class BayConfiguration : IEntityTypeConfiguration<Bay>
{
    public void Configure(EntityTypeBuilder<Bay> builder)
    {
        builder.HasKey(bay => bay.Id);
        builder.Property(bay => bay.Id).ValueGeneratedNever();
        builder.Property(bay => bay.Name).IsRequired();
        builder.HasOne<Dealership>()
            .WithMany()
            .HasForeignKey(bay => bay.DealershipId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}