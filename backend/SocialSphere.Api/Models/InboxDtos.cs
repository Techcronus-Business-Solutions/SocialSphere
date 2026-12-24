using System.ComponentModel.DataAnnotations;

namespace SocialSphere.Api.Models;

/// <summary>What the AI needs to suggest an answer to one comment or message.</summary>
public sealed class ReplySuggestRequest
{
    /// <summary>The comment or message to answer.</summary>
    [Required, StringLength(3_000, MinimumLength = 1)]
    public string Text { get; set; } = "";

    /// <summary>The post it was written under, if any.</summary>
    [StringLength(2_000)]
    public string? Post { get; set; }

    [StringLength(100)]
    public string? Author { get; set; }

    /// <summary>Facts the person wants used ("we open at 8", "delivery is free over 500").</summary>
    [StringLength(500)]
    public string? Notes { get; set; }

    [RegularExpression(Tones.Pattern, ErrorMessage = "Tone must be friendly, professional, playful or urgent.")]
    public string Tone { get; set; } = "friendly";
}

/// <summary>Whether one part of the Inbox (comments or messages) works for a channel, and what to do when it doesn't.</summary>
/// <param name="TurnOn">The feature to turn on, when that is all that is missing.</param>
/// <param name="CanAnswer">Answers can really be sent. Reading works without this.</param>
public sealed record InboxChannelDto(SocialPlatform Platform, bool Ready, bool CanAnswer, string? Why, string? TurnOn);

public sealed record InboxReplyDto(string Id, string Text, string? Author, DateTimeOffset At, bool ByUs, bool Hidden, bool CanHide);

/// <summary>One comment somebody left under a post, with the answers under it.</summary>
/// <param name="Answered">The Page or account has replied to it.</param>
/// <param name="Done">Marked as done here.</param>
public sealed record InboxCommentDto(
    SocialPlatform Platform, string Id, string Text, string? Author, DateTimeOffset At, int Likes, bool Hidden, bool CanHide, bool CanLike, bool LikedByUs,
    bool Answered, bool Done, string PostText, string? PostLink, IReadOnlyList<InboxReplyDto> Replies);

public sealed record InboxCommentsDto(IReadOnlyList<InboxChannelDto> Channels, IReadOnlyList<InboxCommentDto> Comments, DateTimeOffset ReadAt);

public sealed record InboxConversationDto(SocialPlatform Platform, string Id, string Person, string LastText, bool LastByUs, DateTimeOffset At, int Unread, bool Done);

public sealed record InboxConversationsDto(IReadOnlyList<InboxChannelDto> Channels, IReadOnlyList<InboxConversationDto> Conversations, DateTimeOffset ReadAt);

public sealed record InboxMessageDto(string Id, string Text, bool ByUs, DateTimeOffset At, bool HasAttachment);

/// <param name="AnswerUntil">Facebook and Instagram only allow an answer within 24 hours of the person's last message. Null when that time is over.</param>
public sealed record InboxThreadDto(SocialPlatform Platform, string Id, IReadOnlyList<InboxMessageDto> Messages, DateTimeOffset? AnswerUntil);

public sealed class InboxAnswerRequest
{
    [Required(ErrorMessage = "Write your answer first."), StringLength(2_000, MinimumLength = 1)]
    public string Text { get; set; } = "";
}

public sealed class InboxSwitchRequest
{
    public bool On { get; set; }
}

public sealed class InboxDoneRequest
{
    [Required]
    public SocialPlatform Platform { get; set; }

    [Required, RegularExpression("^(comment|conversation)$", ErrorMessage = "Kind must be comment or conversation.")]
    public string Kind { get; set; } = "comment";

    [Required, RegularExpression(Services.InboxService.IdPattern, ErrorMessage = "That isn't a valid comment or conversation.")]
    public string Id { get; set; } = "";

    public bool Done { get; set; } = true;
}
