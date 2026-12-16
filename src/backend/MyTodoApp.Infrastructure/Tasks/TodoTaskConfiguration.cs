using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Infrastructure.Tasks;

/// <summary>Table <c>Tasks</c>: columns per SPEC 3.3, indexes and delete behaviour per SPEC 10.4.</summary>
internal sealed class TodoTaskConfiguration : IEntityTypeConfiguration<TodoTask>
{
    public void Configure(EntityTypeBuilder<TodoTask> builder)
    {
        builder.ToTable("Tasks");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Title).HasMaxLength(TodoTask.TitleMaxLength);
        builder.Property(x => x.Notes).HasMaxLength(TodoTask.NotesMaxLength);
        // time(0): whole minutes are all the domain allows (ADR-037), so no fractional seconds are stored.
        builder.Property(x => x.DueTime).HasPrecision(0);

        // Today / Upcoming.
        builder.HasIndex(x => new { x.UserId, x.IsCompleted, x.DueDate });
        // Completed view.
        builder.HasIndex(x => new { x.UserId, x.IsCompleted, x.CompletedAt });
        // List view and openTaskCount.
        builder.HasIndex(x => new { x.ListId, x.IsCompleted });

        // No database cascade (ADR-029): SQL Server runs cascades as serializable range scans, whose key-range
        // locks also block other users' inserts next to the deleted keys. List and account deletion delete the
        // tasks explicitly first.
        builder.HasOne<TaskList>()
            .WithMany()
            .HasForeignKey(x => x.ListId)
            .OnDelete(DeleteBehavior.NoAction);

        // Denormalised owner (ADR-015). No cascade (ADR-029): account deletion removes tasks explicitly.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
