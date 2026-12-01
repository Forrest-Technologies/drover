namespace Drover.Engine.Tests.Files;

/// <summary>A resumable upload's deadlines and its finalizer, on the engine clock.</summary>
public sealed class UploadSessionTests(PostgresServer postgres)
{
    #region Public Methods

    [Fact]
    public async Task Idle_and_absolute_expiry_release_a_session_exactly_once()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-06-01T00:00:00Z"));
        await using var world = await RunWorld.Create(postgres, new ScriptedModel(), everyHost: services =>
        {
            services.AddSingleton<TimeProvider>(clock);
        });
        var sessions = world.Hosts[0].Services.GetRequiredService<UploadSessionService>();
        var threadId = await world.NewThread();
        var idleId = await Append(sessions, world, threadId, [1, 2, 3, 4, 5]);
        var idleDeadline = await world.Read(db => db.UploadSessions.Where(item => item.Id == idleId).Select(item => item.IdleExpiresAt).SingleAsync(RunWorld.Token));
        var absoluteDeadline = await world.Read(db => db.UploadSessions.Where(item => item.Id == idleId).Select(item => item.AbsoluteExpiresAt).SingleAsync(RunWorld.Token));

        clock.Advance(TimeSpan.FromMinutes(31));
        clock.GetUtcNow().Should().BeOnOrAfter(idleDeadline);
        absoluteDeadline.Should().BeAfter(clock.GetUtcNow());
        (await sessions.Sweep(RunWorld.Token)).Should().Be(1);
        (await sessions.Sweep(RunWorld.Token)).Should().Be(0);
        var expired = await world.Read(db => db.UploadSessions.SingleAsync(item => item.Id == idleId, RunWorld.Token));
        expired.State.Should().Be(UploadSessionState.Expired);
        expired.ReservedBytes.Should().Be(0);

        var laterId = await Append(sessions, world, threadId, [6, 7, 8, 9, 10]);
        clock.Advance(TimeSpan.FromHours(25));
        (await sessions.Sweep(RunWorld.Token)).Should().Be(1);
        (await sessions.Sweep(RunWorld.Token)).Should().Be(0);
        var absolute = await world.Read(db => db.UploadSessions.SingleAsync(item => item.Id == laterId, RunWorld.Token));
        absolute.State.Should().Be(UploadSessionState.Expired);
        absolute.ReservedBytes.Should().Be(0);
        expired = await world.Read(db => db.UploadSessions.SingleAsync(item => item.Id == idleId, RunWorld.Token));
        expired.ReservedBytes.Should().Be(0);
    }

    [Fact]
    public async Task A_completion_blocks_a_late_chunk_an_abort_and_the_sweeper()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-06-01T00:00:00Z"));
        await using var world = await RunWorld.Create(postgres, new ScriptedModel(), everyHost: services =>
        {
            services.AddSingleton<TimeProvider>(clock);
        });
        var sessions = world.Hosts[0].Services.GetRequiredService<UploadSessionService>();
        var threadId = await world.NewThread();
        var sessionId = await Append(sessions, world, threadId, [1, 2, 3, 4, 5]);
        await world.Transact(async services =>
        {
            var session = await services.GetRequiredService<DroverDbContext>().UploadSessions.SingleAsync(item => item.Id == sessionId, RunWorld.Token);
            session.State = UploadSessionState.Completing;
            session.FinalizerLeaseUntil = clock.GetUtcNow().AddMinutes(5);
            return true;
        });

        var late = await sessions.Append(
            world.SpaceId,
            world.UserId,
            sessionId,
            5,
            Checksum([9]),
            1,
            1,
            true,
            false,
            true,
            new MemoryStream([9]),
            RunWorld.Token);
        late.Problem.Should().Be(UploadProblem.Conflict);
        late.Refusal.Should().Be(FileRefusals.UploadBusy);
        var aborted = await sessions.Abort(world.SpaceId, world.UserId, sessionId, RunWorld.Token);
        aborted.Problem.Should().Be(UploadProblem.Conflict);
        aborted.Refusal.Should().Be(FileRefusals.UploadBusy);
        (await sessions.Sweep(RunWorld.Token)).Should().Be(0);
    }

    #endregion

    #region Private Methods

    private static async Task<Guid> Append(UploadSessionService sessions, RunWorld world, Guid threadId, byte[] bytes)
    {
        var created = await sessions.Create(
            world.SpaceId, world.UserId, threadId, null, "notes.txt", null, true, true, RunWorld.Token);
        created.Problem.Should().Be(UploadProblem.None);
        var sessionId = created.View!.Id;
        await using var body = new MemoryStream(bytes);
        var appended = await sessions.Append(
            world.SpaceId,
            world.UserId,
            sessionId,
            0,
            Checksum(bytes),
            bytes.Length,
            bytes.Length,
            true,
            false,
            true,
            body,
            RunWorld.Token);
        appended.Problem.Should().Be(UploadProblem.None);
        appended.View!.Offset.Should().Be(bytes.Length);
        return sessionId;
    }

    private static string Checksum(byte[] bytes) => $"sha256 {Convert.ToBase64String(SHA256.HashData(bytes))}";

    #endregion
}
