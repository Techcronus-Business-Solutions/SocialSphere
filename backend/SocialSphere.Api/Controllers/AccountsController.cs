using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// Account configuration. Tokens go IN through PUT (write-only) and never come back OUT:
/// every response is an AccountStatusDto, which has no token field.
/// </summary>
[ApiController]
[Route("api/accounts")]
public sealed class AccountsController(
    AccountStore store,
    AccountStatusService status,
    MetaGraphClient graph,
    PublishingService publisher,
    MetaTokenKeeper keeper,
    TestPostThrottle testPosts,
    CurrentUser current) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<AccountStatusDto>> GetAll(CancellationToken ct) =>
    [
        await status.GetStatusAsync(SocialPlatform.Instagram, ct),
        await status.GetStatusAsync(SocialPlatform.Facebook, ct)
    ];

    [HttpGet("{platform}")]
    public Task<AccountStatusDto> Get(SocialPlatform platform, CancellationToken ct) => status.GetStatusAsync(platform, ct);

    [HttpPut("{platform}")]
    public async Task<ActionResult<AccountStatusDto>> Save(SocialPlatform platform, SaveAccountRequest req, CancellationToken ct)
    {
        // A token is optional here: the user can save account details first and add a token later.
        await store.SaveAsync(platform, req, ct);

        // A new Facebook token is turned into a long-lived Page token and checked straight away, so the card shows the truth.
        if (platform == SocialPlatform.Facebook && !string.IsNullOrWhiteSpace(req.AccessToken))
            await keeper.KeepLiveAsync(ct);

        return await status.GetStatusAsync(platform, ct);
    }

    [HttpPost("{platform}/verify")]
    public async Task<ActionResult<AccountStatusDto>> Verify(SocialPlatform platform, CancellationToken ct)
    {
        // For Facebook this also renews a token that is running out (or replaces one that stopped working, if a renewal
        // token is kept) and checks the account again. If Meta can't be reached it falls through to the plain check below.
        if (platform == SocialPlatform.Facebook &&
            (await keeper.KeepLiveAsync(ct)).Outcome is KeepOutcome.Ok or KeepOutcome.Renewed or KeepOutcome.Expired)
            return await status.GetStatusAsync(platform, ct);

        var acc = await store.GetAsync(platform, ct);
        if (acc is null) return NotFound(Problem404(platform));

        var token = store.UnprotectToken(acc);
        if (token is null)
        {
            await store.UpdateVerificationAsync(platform, new VerificationResult
            {
                State = VerificationState.Failed,
                CheckedAt = DateTimeOffset.UtcNow,
                Error = "No usable access token is saved for this account."
            }, ct);
            return await status.GetStatusAsync(platform, ct);
        }

        var result = await graph.VerifyAsync(platform, acc.AccountId, token, ct);
        await store.UpdateVerificationAsync(platform, result, ct);
        return await status.GetStatusAsync(platform, ct);
    }

    /// <summary>
    /// Sends one clearly labeled test post to the account, to prove the connection end to end before real content goes
    /// out. It follows exactly the same live/simulated rules as any other publish, so on an account that isn't live it
    /// is only simulated and the result says why.
    /// </summary>
    [HttpPost("{platform}/test-post")]
    public async Task<ActionResult<PublishResultDto>> TestPost(SocialPlatform platform, CancellationToken ct)
    {
        if (platform != SocialPlatform.Facebook)
            return Problem(title: "Test posts are only available for Facebook. Instagram posts need a picture at a public web address.", statusCode: 400);
        if (await store.GetAsync(platform, ct) is null) return NotFound(Problem404(platform));

        var wait = testPosts.TryUse(current.Id);
        if (wait > 0)
            return Problem(title: $"A test post was just sent. Wait {wait} seconds before sending another.", statusCode: StatusCodes.Status429TooManyRequests);

        var text = $"SocialSphere AI test post. If you can see this, publishing from SocialSphere works. ({DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC) You can delete this post.";
        return await publisher.PublishAsync(new PublishRequest { Platform = platform, Text = text, IsDemoContent = false }, ct);
    }

    [HttpDelete("{platform}")]
    public async Task<ActionResult<AccountStatusDto>> Delete(SocialPlatform platform, CancellationToken ct)
    {
        await store.DeleteAsync(platform, ct);
        return await status.GetStatusAsync(platform, ct);
    }

    private static ProblemDetails Problem404(SocialPlatform p) =>
        new() { Title = $"No {p} account is configured.", Status = 404 };
}
