using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using ServiceScheduler.Domain.Customers;

namespace ServiceScheduler.Api.Common.Persistence.Configurations;

public sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public const string VinIndex = "ix_vehicles_vin";

    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.HasKey(vehicle => vehicle.Id);
        builder.Property(vehicle => vehicle.Id).ValueGeneratedNever();
        builder.Property(vehicle => vehicle.Vin).IsRequired();
        builder.Property(vehicle => vehicle.Make).IsRequired();
        builder.Property(vehicle => vehicle.Model).IsRequired();
        builder.HasIndex(vehicle => vehicle.Vin).IsUnique().HasDatabaseName(VinIndex);
        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(vehicle => vehicle.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}