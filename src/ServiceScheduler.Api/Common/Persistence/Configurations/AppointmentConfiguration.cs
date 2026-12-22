using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using ServiceScheduler.Domain.Appointments;
using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Customers;

namespace ServiceScheduler.Api.Common.Persistence.Configurations;

public sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.HasKey(appointment => appointment.Id);
        builder.Property(appointment => appointment.Id).ValueGeneratedNever();
        builder.Property(appointment => appointment.CreatedBy).IsRequired();
        builder.Property(appointment => appointment.IdempotencyKey).IsRequired();
        builder.Property(appointment => appointment.RequestHash).IsRequired();
        builder.Property(appointment => appointment.Version).IsRowVersion();
        builder.HasIndex(appointment => new { appointment.DealershipId, appointment.StartUtc });
        builder.HasIndex(appointment => new { appointment.CreatedBy, appointment.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName(AppointmentConstraints.IdempotencyKey);
        builder.ToTable(table => table.HasCheckConstraint(AppointmentConstraints.EndAfterStart, "end_utc > start_utc"));
        builder.HasOne<Customer>().WithMany().HasForeignKey(appointment => appointment.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Vehicle>().WithMany().HasForeignKey(appointment => appointment.VehicleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Dealership>().WithMany().HasForeignKey(appointment => appointment.DealershipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ServiceType>().WithMany().HasForeignKey(appointment => appointment.ServiceTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Technician>().WithMany().HasForeignKey(appointment => appointment.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Bay>().WithMany().HasForeignKey(appointment => appointment.BayId).OnDelete(DeleteBehavior.Restrict);
    }
}