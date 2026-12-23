using Microsoft.Extensions.Options;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services.Media;

/// <summary>
/// Makes the short-lived public link Instagram downloads a picture from. Instagram's servers fetch each picture
/// themselves, so SocialSphere has to be reachable at a public https address (Meta__PublicBaseUrl, usually a tunnel
/// pointed at this API). The link names exactly one picture of one user, is signed (see <see cref="MediaTicketService"/>)
/// and stops working after a few minutes, so nothing else in the upload folder is ever exposed.
/// </summary>
public sealed class PublicImageLinks(MediaTicketService tickets, IOptions<MetaOptions> meta)
{
    /// <summary>True when a public address is set, so links can be made.</summary>
    public bool Configured => meta.Value.EffectivePublicBaseUrl is not null;

    /// <summary>A link to one of the user's stored pictures, or null when no public address is set or the name isn't a picture.</summary>
    public string? Create(Guid userId, string imageName)
    {
        if (meta.Value.EffectivePublicBaseUrl is not { } baseUrl || !MediaStore.IsImageName(imageName)) return null;
        var (ticket, _) = tickets.IssueImageLink(userId, imageName);
        // The file name at the end is only there so the address looks like a picture; it isn't used.
        return $"{baseUrl}/api/media/public/{ticket}/picture.jpg";
    }
}
