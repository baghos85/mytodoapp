using System.ComponentModel.DataAnnotations;
using MyTodoApp.Application.Common.Time;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Api.Assistant.SendMessage;

/// <summary>
/// Body of <c>POST /api/v1/assistant/messages</c> (SPEC 11.4 endpoint 22):
/// <c>{ "clientMessageId": uuid, "message": string, "timeZone": string }</c>, all required. <c>message</c> is 1 to 2000
/// characters after trimming; <c>timeZone</c> is an IANA id known to the system. A <c>clientMessageId</c> that is not a
/// uuid is a JSON binding error: <c>400</c> without a field key.
/// </summary>
public sealed record SendMessageRequest(
    [property: Required(ErrorMessage = SendMessageRequest.ClientMessageIdMessage)] Guid? ClientMessageId,
    [property: Required(ErrorMessage = SendMessageRequest.MessageMessage)] string? Message,
    [property: Required(ErrorMessage = UserTimeZone.InvalidMessage)] string? TimeZone) : IValidatableObject
{
    public const string ClientMessageIdMessage = "The client message id is required.";

    // The same text as the domain rule (AssistantTurn.Start), which checks it again.
    public const string MessageMessage = "The message must be between 1 and 2000 characters.";

    /// <summary>
    /// The trimmed message length (<c>[Required]</c> rejects missing and blank messages) and the time zone, which the
    /// handler checks again first.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Message is not null && Message.Trim().Length > AssistantTurn.UserTextMaxLength)
        {
            yield return new ValidationResult(MessageMessage, [nameof(Message)]);
        }

        if (TimeZone is not null && !UserTimeZone.TryResolve(TimeZone, out _))
        {
            yield return new ValidationResult(UserTimeZone.InvalidMessage, [nameof(TimeZone)]);
        }
    }
}
