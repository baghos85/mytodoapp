using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>Table <c>AssistantUsage</c>: one row per user and month (SPEC 11.3).</summary>
internal sealed class AssistantUsageConfiguration : IEntityTypeConfiguration<AssistantUsage>
{
    public void Configure(EntityTypeBuilder<AssistantUsage> builder)
    {
        builder.ToTable("AssistantUsage");

        builder.HasKey(x => new { x.UserId, x.Month });
        builder.Property(x => x.Month).HasColumnType("date");

        // No database cascade (ADR-029): account deletion deletes the usage rows explicitly before the user.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
