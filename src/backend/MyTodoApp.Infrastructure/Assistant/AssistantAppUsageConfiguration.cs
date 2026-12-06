using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>Table <c>AssistantAppUsage</c>: one row per month for the whole app, no user data (SPEC 11.3).</summary>
internal sealed class AssistantAppUsageConfiguration : IEntityTypeConfiguration<AssistantAppUsage>
{
    public void Configure(EntityTypeBuilder<AssistantAppUsage> builder)
    {
        builder.ToTable("AssistantAppUsage");

        builder.HasKey(x => x.Month);
        builder.Property(x => x.Month).HasColumnType("date");
    }
}
