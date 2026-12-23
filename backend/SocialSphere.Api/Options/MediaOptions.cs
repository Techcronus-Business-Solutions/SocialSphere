namespace SocialSphere.Api.Options;

/// <summary>Bound from the "Media" configuration section. Controls where uploaded images and videos are kept and how big they may be.</summary>
public sealed class MediaOptions
{
    public const string Section = "Media";

    /// <summary>Largest accepted image file. The API enforces an absolute ceiling of 10 MB whatever is set here.</summary>
    public const long CeilingBytes = 10 * 1024 * 1024;

    /// <summary>Folder for uploads. A relative path is resolved against the API project folder. Never inside wwwroot, so files are only reachable through the signed-in API.</summary>
    public string RootPath { get; set; } = "App_Data/uploads";

    public long MaxBytes { get; set; } = 8 * 1024 * 1024;

    /// <summary>Largest accepted video file, whatever is set below. 100 MB is also Instagram's own limit for story videos.</summary>
    public const long VideoCeilingBytes = 200L * 1024 * 1024;

    /// <summary>
    /// Largest video this server accepts. A plan can allow less (never more). Needs Kestrel, the web server the
    /// API uses when started with "dotnet run"; IIS has its own, smaller request limit.
    /// </summary>
    public long MaxVideoBytes { get; set; } = 100L * 1024 * 1024;

    /// <summary>Uploaded images that no post uses are removed after this many hours.</summary>
    public int UnusedHours { get; set; } = 24;

    /// <summary>
    /// Leave unset to let each user's plan decide how many pictures they can keep. Setting it applies that cap to
    /// everyone who would otherwise be allowed more (a plan's own limit still applies if it is lower).
    /// </summary>
    public int? MaxFilesPerUser { get; set; }

    /// <summary>How long a video playback link works, in seconds (see <c>MediaTicketService</c>). 15 minutes by default.</summary>
    public int TicketSeconds { get; set; } = 900;

    /// <summary>
    /// How long a public picture link for Instagram works, in seconds (Media__PublicLinkSeconds). Instagram downloads the
    /// picture while the post is being published, so a few minutes is plenty. 10 minutes by default.
    /// </summary>
    public int PublicLinkSeconds { get; set; } = 600;

    public long EffectiveMaxBytes => Math.Clamp(MaxBytes, 100 * 1024, CeilingBytes);

    public long EffectiveMaxVideoBytes => Math.Clamp(MaxVideoBytes, 1024 * 1024, VideoCeilingBytes);
}
