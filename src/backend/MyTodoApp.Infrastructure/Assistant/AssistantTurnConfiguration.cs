using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>Table <c>AssistantTurns</c>: columns and indexes per SPEC 11.3.</summary>
internal sealed class AssistantTurnConfiguration : IEntityTypeConfiguration<AssistantTurn>
{
    /// <summary>Unique <c>(UserId, ClientMessageId)</c>: a resent message never runs twice.</summary>
    public const string UniqueClientMessageIndex = "IX_AssistantTurns_UserId_ClientMessageId";

    /// <summary>Unique <c>(UserId) WHERE Status = Running</c>: at most one running turn per user.</summary>
    public const string UniqueRunningTurnIndex = "IX_AssistantTurns_UserId_Running";

    public void Configure(EntityTypeBuilder<AssistantTurn> builder)
    {
        builder.ToTable("AssistantTurns");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.UserText).HasMaxLength(AssistantTurn.UserTextMaxLength);
        builder.Property(x => x.AssistantText).HasMaxLength(AssistantTurn.AssistantTextMaxLength);
        builder.Property(x => x.ActionsDone).HasMaxLength(AssistantTurn.ActionsDoneMaxLength);

        builder.HasIndex(x => new { x.UserId, x.ClientMessageId })
            .IsUnique()
            .HasDatabaseName(UniqueClientMessageIndex);

        builder.HasIndex(x => x.UserId)
            .IsUnique()
            .HasFilter($"[Status] = {(int)AssistantTurnStatus.Running}")
            .HasDatabaseName(UniqueRunningTurnIndex);

        // The conversation, in order.
        builder.HasIndex(x => new { x.UserId, x.CreatedAt });

        // No database cascade (ADR-029): account deletion deletes the turns explicitly before the user.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
