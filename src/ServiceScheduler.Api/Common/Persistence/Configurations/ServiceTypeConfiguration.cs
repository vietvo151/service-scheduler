using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Common.Persistence.Configurations;

public sealed class ServiceTypeConfiguration : IEntityTypeConfiguration<ServiceType>
{
    public void Configure(EntityTypeBuilder<ServiceType> builder)
    {
        builder.HasKey(serviceType => serviceType.Id);
        builder.Property(serviceType => serviceType.Id).ValueGeneratedNever();
        builder.Property(serviceType => serviceType.Name).IsRequired();
        builder.HasOne(serviceType => serviceType.RequiredSkill)
            .WithMany()
            .HasForeignKey(serviceType => serviceType.RequiredSkillId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}