using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Common.Persistence.Configurations;

public sealed class DealershipConfiguration : IEntityTypeConfiguration<Dealership>
{
    public void Configure(EntityTypeBuilder<Dealership> builder)
    {
        builder.HasKey(dealership => dealership.Id);
        builder.Property(dealership => dealership.Id).ValueGeneratedNever();
        builder.Property(dealership => dealership.Name).IsRequired();
        builder.Property(dealership => dealership.TimeZone).IsRequired();
        builder.HasMany(dealership => dealership.OpeningHours)
            .WithOne()
            .HasForeignKey(openingHours => openingHours.DealershipId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class OpeningHoursConfiguration : IEntityTypeConfiguration<OpeningHours>
{
    public void Configure(EntityTypeBuilder<OpeningHours> builder) =>
        builder.HasKey(openingHours => new { openingHours.DealershipId, openingHours.DayOfWeek });
}