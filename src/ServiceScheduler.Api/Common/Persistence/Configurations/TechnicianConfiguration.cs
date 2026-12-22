using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Common.Persistence.Configurations;

public sealed class TechnicianConfiguration : IEntityTypeConfiguration<Technician>
{
    public void Configure(EntityTypeBuilder<Technician> builder)
    {
        builder.HasKey(technician => technician.Id);
        builder.Property(technician => technician.Id).ValueGeneratedNever();
        builder.Property(technician => technician.Name).IsRequired();
        builder.HasOne<Dealership>()
            .WithMany()
            .HasForeignKey(technician => technician.DealershipId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(technician => technician.Skills)
            .WithMany()
            .UsingEntity(
                "technician_skills",
                skill => skill.HasOne(typeof(Skill)).WithMany().HasForeignKey("skill_id").OnDelete(DeleteBehavior.Restrict),
                technician => technician.HasOne(typeof(Technician)).WithMany().HasForeignKey("technician_id").OnDelete(DeleteBehavior.Restrict),
                join => join.HasKey("technician_id", "skill_id"));
    }
}