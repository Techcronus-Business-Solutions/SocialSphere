using Npgsql;

namespace SocialSphere.Api.Persistence;

/// <summary>
/// Lets only one running copy of the server send the scheduled posts, however many of them use the same database. IIS starts a
/// new copy before the old one has stopped whenever it recycles, and without this both would find the same post due and send it.
/// <para>
/// The database keeps track of whose turn it is (PostgreSQL advisory locks). A turn ends by itself when the copy that has it
/// stops, crashes or loses its connection, and the next one to ask gets it. A development server steps back for as long as a
/// published one is running on its database: the accounts were connected there, and only that copy can read their tokens.
/// </para>
/// </summary>
public sealed class SchedulerTurn(IConfiguration configuration, IHostEnvironment environment, ILogger<SchedulerTurn> logger) : IAsyncDisposable
{
    /// <summary>Held by the copy that sends. Any number will do, as long as every copy uses the same one.</summary>
    private const long Turn = 7_305_912_246_108_512;

    /// <summary>Shared by every published copy for as long as it runs.</summary>
    private const long Published = Turn + 1;

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    // A connection of its own that stays open: the locks belong to it, so it must not go back to the pool.
    private NpgsqlConnection? _line;
    private bool _mine;
    private string? _told;

    /// <summary>Whether this copy is the one that sends. Takes the turn when nobody has it.</summary>
    public async Task<bool> IsMineAsync(CancellationToken ct)
    {
        await _oneAtATime.WaitAsync(ct);
        try
        {
            if (_line is null && !await ConnectAsync(ct)) return false;

            if (environment.IsDevelopment() && await PublishedCopyRunsAsync(ct))
            {
                if (_mine) await AskAsync("SELECT pg_advisory_unlock(@id)", Turn, ct);
                _mine = false;
                Tell("A published copy of the server uses this database and takes care of the scheduled posts. This development server leaves them alone.");
                return false;
            }

            // Asking is also how a lost connection is noticed, and the turn with it.
            _mine = _mine ? await AskAsync("SELECT @id IS NOT NULL", Turn, ct) : await AskAsync("SELECT pg_try_advisory_lock(@id)", Turn, ct);
            Tell(_mine
                ? "This server takes care of scheduled and interrupted posts."
                : "Another copy of the server is running and takes care of the scheduled posts. This one takes over when it stops.");
            return _mine;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await HangUpAsync();
            Tell($"Could not ask the database whether another copy of the server is running: {ex.Message} It keeps asking.", LogLevel.Warning);
            return false;
        }
        finally { _oneAtATime.Release(); }
    }

    /// <summary>Lets another copy have the turn. It can be asked for again.</summary>
    public async Task GiveBackAsync()
    {
        await _oneAtATime.WaitAsync();
        try { await HangUpAsync(); }
        finally { _oneAtATime.Release(); }
    }

    private async Task<bool> ConnectAsync(CancellationToken ct)
    {
        var address = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(address)) return false;

        _line = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(address) { Pooling = false, ApplicationName = "SocialSphere scheduler" }.ConnectionString);
        await _line.OpenAsync(ct);
        if (!environment.IsDevelopment()) await AskAsync("SELECT pg_advisory_lock_shared(@id) IS NOT NULL", Published, ct);
        return true;
    }

    private async Task<bool> PublishedCopyRunsAsync(CancellationToken ct)
    {
        // Only possible while no published copy shares it. It is given back at once.
        if (!await AskAsync("SELECT pg_try_advisory_lock(@id)", Published, ct)) return true;
        await AskAsync("SELECT pg_advisory_unlock(@id)", Published, ct);
        return false;
    }

    private async Task<bool> AskAsync(string question, long id, CancellationToken ct)
    {
        await using var ask = new NpgsqlCommand(question, _line);
        ask.Parameters.AddWithValue("id", id);
        return await ask.ExecuteScalarAsync(ct) is true;
    }

    /// <summary>Notes something once, not every time it is found to be still so.</summary>
    private void Tell(string news, LogLevel level = LogLevel.Information)
    {
        if (_told == news) return;
        _told = news;
        logger.Log(level, "{News}", news);
    }

    private async Task HangUpAsync()
    {
        _mine = false;
        if (_line is null) return;
        try { await _line.DisposeAsync(); } catch (Exception) { /* it is broken anyway, and the database ends the turn itself */ }
        _line = null;
    }

    public async ValueTask DisposeAsync()
    {
        await HangUpAsync();
        _oneAtATime.Dispose();
    }
}
