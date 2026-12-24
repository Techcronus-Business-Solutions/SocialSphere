using Microsoft.Extensions.Options;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services.Media;

/// <summary>
/// Makes the short-lived public link Instagram downloads a picture from (and a video, when it can't be sent directly).
/// Instagram's servers fetch each file themselves, so SocialSphere has to be reachable at a public https address
/// (Meta__PublicBaseUrl, usually a tunnel pointed at this API). The link names exactly one file of one user, is signed (see
/// <see cref="MediaTicketService"/>) and stops working after a few minutes, so nothing else in the upload folder is ever exposed.
/// </summary>
public sealed class PublicImageLinks(MediaTicketService tickets, IOptions<MetaOptions> meta)
{
    /// <summary>True when a public address is set, so links can be made.</summary>
    public bool Configured => meta.Value.EffectivePublicBaseUrl is not null;

    /// <summary>A link to one of the user's stored pictures or videos, or null when no public address is set or the name isn't one of ours.</summary>
    public string? Create(Guid userId, string name)
    {
        if (meta.Value.EffectivePublicBaseUrl is not { } baseUrl) return null;
        // The file name at the end is only there so the address looks like a picture or video; it isn't used.
        if (MediaStore.IsImageName(name)) return $"{baseUrl}/api/media/public/{tickets.IssueImageLink(userId, name).Ticket}/picture.jpg";
        if (MediaStore.IsVideoName(name)) return $"{baseUrl}/api/media/public-video/{tickets.IssueVideoLink(userId, name).Ticket}/video{Path.GetExtension(name)}";
        return null;
    }
}
