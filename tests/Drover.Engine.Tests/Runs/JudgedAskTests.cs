namespace Drover.Engine.Tests.Runs;

/// <summary>
/// A rule written as a sentence, inside a real run: which calls it holds for a person, which it clears, and what a
/// clear is not. The decision model and the bot's model are scripted. The database is real PostgreSQL.
/// </summary>
public sealed class JudgedAskTests(PostgresServer postgres)
{
    #region Private Fields

    private const string AskFirst = "Always ask me before a tool that writes.";

    #endregion

    #region Acceptance

    [Fact]
    public async Task A_read_only_call_never_pauses_and_is_never_sent_to_the_decision_model()
    {
        var tools = new TestTools().Add("notes.read", ToolSensitivity.Read);
        var script = new ScriptedModel([new ToolCallOutput("c1", "notes_read")], [new TextOutput("Read.")]);
        var judge = new ScriptedDecisionModel { Applies = 0.92 };
        await using var world = await RunWorld.Create(postgres, script, tools);
        await AddRule(world, "Ask before writes", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
        world.StartHost(replaceServices: judge.InEverySpace());

        var runId = await world.Post(await world.NewThread(), "Read it");
        var run = await world.WaitForStatus(runId, RunStatus.Completed, RunStatus.Failed, RunStatus.Waiting);

        run.Status.Should().Be(RunStatus.Completed, run.Error?.Message);
        tools.Count("notes.read").Should().Be(1);
        judge.Requests.Should().BeEmpty("a read tool outside the rule is never sent to the decision model");
        (await world.ReadEvents(runId)).Should().NotContain(stored => stored.Type == RunEventTypes.ToolApprovalRequested);
    }

    [Fact]
    public async Task A_write_the_rule_does_not_apply_to_runs_with_no_person_and_records_the_clear()
    {
        var (world, tools, judge) = await WriteWorld(0.05);
        await using var held = world;

        var runId = await world.Post(await world.NewThread(), "Send it");
        var run = await world.WaitForStatus(runId, RunStatus.Completed, RunStatus.Failed, RunStatus.Waiting);

        run.Status.Should().Be(RunStatus.Completed, run.Error?.Message);
        tools.Count("email.send").Should().Be(1);
        judge.Requests.Should().ContainSingle("the call is judged once and that verdict clears it");
        var row = (await world.ReadToolCalls(runId)).Should().ContainSingle().Subject;
        row.Status.Should().Be(ToolCallStatus.Completed);
        row.ClearedAt.Should().NotBeNull();
        row.DecidedByUserId.Should().BeNull();
        (await world.ReadEvents(runId)).Should().NotContain(stored => stored.Type == RunEventTypes.ToolApprovalRequested);
    }

    [Fact]
    public async Task A_write_the_rule_applies_to_waits_and_the_rule_is_written_before_the_question()
    {
        var (world, tools, judge) = await WriteWorld(0.92);
        await using var held = world;

        var runId = await world.Post(await world.NewThread(), "Send it");
        var run = await world.WaitForStatus(runId, RunStatus.Completed, RunStatus.Failed, RunStatus.Waiting);

        run.Status.Should().Be(RunStatus.Waiting, run.Error?.Message);
        tools.Count("email.send").Should().Be(0);
        judge.Requests.Should().ContainSingle();
        var events = await world.ReadEvents(runId);
        Fired(events).Should().ContainSingle().Which.Effect.Should().Be("ask");
        Checked(events).Should().ContainSingle().Which.Outcome.Should().Be("applies");
        FiredBeforeTheQuestion(events);
        (await world.ReadToolCalls(runId)).Should().ContainSingle().Which.ClearedAt.Should().BeNull();
    }

    [Fact]
    public async Task Unsure_a_timeout_and_a_provider_failure_each_wait_for_a_person()
    {
        var unsure = new ScriptedDecisionModel { Applies = 0.61 };
        await using (var world = await Asked(unsure))
        {
            await ExpectAPersonIsAsked(world, "unsure");
        }

        var timeout = new ScriptedDecisionModel { Answer = async (_, cancellationToken) => { await Task.Delay(Timeout.Infinite, cancellationToken); return null!; } };
        await using (var world = await Asked(timeout, policy => policy with { MaxJudgedRuleSeconds = 1 }))
        {
            await ExpectAPersonIsAsked(world, "failed");
        }

        var provider = new ScriptedDecisionModel { Answer = (_, _) => throw ModelProviderException.FromStatus(503) };
        await using (var world = await Asked(provider))
        {
            await ExpectAPersonIsAsked(world, "failed");
        }
    }

    [Fact]
    public async Task A_cleared_record_does_not_approve_other_arguments_a_tool_that_always_asks_or_a_grant_of_ask()
    {
        var tools = new TestTools().Add("email.send", ToolSensitivity.Write);
        var script = new ScriptedModel([new ToolCallOutput("c1", "email_send", """{"to":"sam"}""")], [new TextOutput("Sent.")]);
        var judge = new ScriptedDecisionModel { Applies = 0.05 };
        await using (var world = await RunWorld.Create(postgres, script, tools))
        {
            await world.Grant("email.send", GrantEffect.Allow);
            await AddRule(world, "Ask before writes", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
            var host = world.StartHost(replaceServices: judge.InEverySpace());
            var runId = await world.Post(await world.NewThread(), "Send it");
            await using (var held = await PendingCallLock.Take(world, host, runId))
            {
                await held.WaitUntilClearIsBlocked(world);
                await held.ReplaceArguments("""{"to":"other"}""");
            }

            var run = await world.WaitForStatus(runId, RunStatus.Waiting, RunStatus.Completed, RunStatus.Failed);
            run.Status.Should().Be(RunStatus.Waiting, run.Error?.Message);
            tools.Count("email.send").Should().Be(0, "other arguments are not the call the clear would have covered");
            (await world.ReadToolCalls(runId)).Should().ContainSingle().Which.ClearedAt.Should().BeNull();
            (await world.ReadEvents(runId)).Should().Contain(stored => stored.Type == RunEventTypes.ToolApprovalRequested);
        }

        var crew = new ScriptedModel(
            [new ToolCallOutput("c1", "crew_add", """{"name":"Scout","description":"Finds sources.","instructions":"Search."}""")],
            [new TextOutput("Scout is ready.")]);
        var crewJudge = new ScriptedDecisionModel { Applies = 0.05 };
        await using (var world = await RunWorld.Create(postgres, crew))
        {
            await world.Grant("crew.add", GrantEffect.Allow);
            await AddRule(world, "Ask before writes", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
            world.StartHost(replaceServices: crewJudge.InEverySpace());
            var runId = await world.Post(await world.NewThread(), "Make a scout.");
            var run = await world.WaitForStatus(runId, RunStatus.Waiting, RunStatus.Completed, RunStatus.Failed);

            run.Status.Should().Be(RunStatus.Waiting, "a tool that always asks is not cleared");
            (await world.Read(db => db.Bots.CountAsync(RunWorld.Token))).Should().Be(1);
            (await world.ReadToolCalls(runId)).Should().ContainSingle().Which.ClearedAt.Should().BeNull();
        }

        var askTools = new TestTools().Add("email.send", ToolSensitivity.Write);
        var askScript = new ScriptedModel([new ToolCallOutput("c1", "email_send")], [new TextOutput("Sent.")]);
        var askJudge = new ScriptedDecisionModel { Applies = 0.05 };
        await using (var world = await RunWorld.Create(postgres, askScript, askTools))
        {
            await world.Grant("email.send", GrantEffect.Ask);
            await AddRule(world, "Ask before writes", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
            world.StartHost(replaceServices: askJudge.InEverySpace());
            var runId = await world.Post(await world.NewThread(), "Send it");
            var run = await world.WaitForStatus(runId, RunStatus.Waiting, RunStatus.Completed, RunStatus.Failed);

            run.Status.Should().Be(RunStatus.Waiting, "a grant of ask is not cleared");
            askTools.Count("email.send").Should().Be(0);
            (await world.ReadToolCalls(runId)).Should().ContainSingle().Which.ClearedAt.Should().BeNull();
        }
    }

    [Fact]
    public async Task Killing_the_server_between_the_check_and_the_resume_runs_the_call_exactly_once()
    {
        var tools = new TestTools().Add("email.send", ToolSensitivity.Write);
        var script = new ScriptedModel([new ToolCallOutput("c1", "email_send", """{"to":"sam"}""")], [new TextOutput("Sent.")]);
        var judge = new ScriptedDecisionModel { Applies = 0.05 };
        await using var world = await RunWorld.Create(postgres, script, tools);
        await world.Grant("email.send", GrantEffect.Allow);
        await AddRule(world, "Ask before writes", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
        var first = world.StartHost(replaceServices: judge.InEverySpace());
        var runId = await world.Post(await world.NewThread(), "Send it");

        // The session is saved before the clear. The lock is held until the clear is the thing waiting, so the
        // restart finds that session and the call has not run.
        string deadWorker;
        await using (var held = await PendingCallLock.Take(world, first, runId))
        {
            await held.WaitUntilClearIsBlocked(world);
            deadWorker = first.WorkerId;
            await first.Kill();
        }

        world.StartHost(replaceServices: judge.InEverySpace());
        await world.ExpireLeaseOf(deadWorker, runId);
        var run = await world.WaitForStatus(runId, RunStatus.Completed, RunStatus.Failed, RunStatus.Waiting);

        run.Status.Should().Be(RunStatus.Completed, run.Error?.Message);
        tools.Count("email.send").Should().Be(1);
        judge.Requests.Should().HaveCount(2, "the new process checks the call again, and the first check is not repeated");
        script.Requests.Should().HaveCount(2, "the model call that asked for the tool is not repeated");
        var row = (await world.ReadToolCalls(runId)).Should().ContainSingle().Subject;
        row.Status.Should().Be(ToolCallStatus.Completed);
        row.ClearedAt.Should().NotBeNull();
        row.DecidedByUserId.Should().BeNull();
        (await world.ReadEvents(runId)).Should().NotContain(stored => stored.Type == RunEventTypes.ToolApprovalRequested);
    }

    [Fact]
    public async Task A_child_bots_calls_are_held_by_an_ancestors_judged_rule()
    {
        var tools = new TestTools().Add("email.send", ToolSensitivity.Write);
        var script = new ScriptedModel([new ToolCallOutput("c1", "email_send")], [new TextOutput("Sent.")]);
        var judge = new ScriptedDecisionModel { Applies = 0.92 };
        await using var world = await RunWorld.Create(postgres, script, tools);
        await world.Grant("email.send", GrantEffect.Allow);
        await AddRule(world, "Parent asks", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
        var childId = await world.NewBotBeneath(world.BotId, "Child");
        await world.GrantTo(childId, "email.send", GrantEffect.Allow);
        world.StartHost(replaceServices: judge.InEverySpace());
        var threadId = (await world.Transact(services => services.GetRequiredService<ThreadService>().Create(childId, null, world.UserId, RunWorld.Token)))!.Id;

        var runId = await world.Post(threadId, "Send it");
        var run = await world.WaitForStatus(runId, RunStatus.Waiting, RunStatus.Completed, RunStatus.Failed);

        run.Status.Should().Be(RunStatus.Waiting, run.Error?.Message);
        tools.Count("email.send").Should().Be(0);
        var events = await world.ReadEvents(runId);
        Fired(events).Should().ContainSingle().Which.Effect.Should().Be("ask");
        FiredBeforeTheQuestion(events);
    }

    [Fact]
    public async Task A_mixed_stop_answers_the_cleared_call_and_the_asked_call_together()
    {
        var tools = new TestTools().Add("email.send", ToolSensitivity.Write).Add("notes.save", ToolSensitivity.Write);
        var script = new ScriptedModel(
            [new ToolCallOutput("c1", "email_send", """{"to":"sam"}"""), new ToolCallOutput("c2", "notes_save", """{"text":"hi"}""")],
            [new TextOutput("Done.")]);
        var judge = new ScriptedDecisionModel
        {
            Answer = (request, _) =>
            {
                var applies = request.State["action"].Contains("email.send", StringComparison.Ordinal) ? 0.92 : 0.05;
                return Task.FromResult(new DecisionAnswer(
                    request.Questions.ToDictionary(
                        question => question.Name,
                        question => new DecisionResult
                        {
                            Yes = question.Name.EndsWith(JudgedChecks.AppliesQuestion, StringComparison.Ordinal) ? applies : 0,
                        }),
                    10));
            },
        };
        await using var world = await RunWorld.Create(postgres, script, tools);
        await world.Grant("email.send", GrantEffect.Allow);
        await world.Grant("notes.save", GrantEffect.Allow);
        await AddRule(world, "Ask before writes", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
        world.StartHost(replaceServices: judge.InEverySpace());

        var runId = await world.Post(await world.NewThread(), "Do both");
        var waiting = await world.WaitForStatus(runId, RunStatus.Waiting, RunStatus.Completed, RunStatus.Failed);

        waiting.Status.Should().Be(RunStatus.Waiting, waiting.Error?.Message);
        script.Requests.Should().ContainSingle("neither call runs, so the model is not called again yet");
        tools.Count("email.send").Should().Be(0);
        tools.Count("notes.save").Should().Be(0);
        var held = await world.ReadToolCalls(runId);
        var email = held.Should().ContainSingle(row => row.ModelCallId == "c1").Subject;
        var notes = held.Should().ContainSingle(row => row.ModelCallId == "c2").Subject;
        email.Status.Should().Be(ToolCallStatus.PendingApproval);
        email.ClearedAt.Should().BeNull();
        notes.ClearedAt.Should().NotBeNull();
        notes.DecidedByUserId.Should().BeNull();

        (await world.Decide(email.Id, approved: true)).Outcome.Should().Be(DecisionOutcome.Recorded);
        var run = await world.WaitForStatus(runId, RunStatus.Completed, RunStatus.Failed);

        run.Status.Should().Be(RunStatus.Completed, run.Error?.Message);
        tools.Count("email.send").Should().Be(1);
        tools.Count("notes.save").Should().Be(1);
        script.Requests.Should().HaveCount(2);
        script.Requests[1].Should().Contain(seen => seen.Role == "tool" && seen.Summary.Contains("c1 = ", StringComparison.Ordinal));
        script.Requests[1].Should().Contain(seen => seen.Role == "tool" && seen.Summary.Contains("c2 = ", StringComparison.Ordinal));
        var done = await world.ReadToolCalls(runId);
        done.Single(row => row.ModelCallId == "c1").DecidedByUserId.Should().Be(world.UserId);
        done.Single(row => row.ModelCallId == "c2").DecidedByUserId.Should().BeNull();
    }

    #endregion

    #region Private Methods

    private async Task<(RunWorld World, TestTools Tools, ScriptedDecisionModel Judge)> WriteWorld(double applies)
    {
        var tools = new TestTools().Add("email.send", ToolSensitivity.Write);
        var script = new ScriptedModel([new ToolCallOutput("c1", "email_send", """{"to":"sam"}""")], [new TextOutput("Sent.")]);
        var judge = new ScriptedDecisionModel { Applies = applies };
        var world = await RunWorld.Create(postgres, script, tools);
        await world.Grant("email.send", GrantEffect.Allow);
        await AddRule(world, "Ask before writes", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
        world.StartHost(replaceServices: judge.InEverySpace());
        return (world, tools, judge);
    }

    private async Task<RunWorld> Asked(ScriptedDecisionModel judge, Func<DeploymentPolicy, DeploymentPolicy>? policy = null)
    {
        var tools = new TestTools().Add("email.send", ToolSensitivity.Write);
        var script = new ScriptedModel([new ToolCallOutput("c1", "email_send")], [new TextOutput("Done.")]);
        var world = await RunWorld.Create(postgres, script, tools);
        await world.Grant("email.send", GrantEffect.Allow);
        await AddRule(world, "Ask before writes", RuleCheckpoint.BeforeTool, RuleEffect.Ask, Kind(ToolSensitivity.Write), Sentence(AskFirst));
        world.StartHost(replaceServices: services =>
        {
            judge.InEverySpace()(services);

            if (policy is not null)
            {
                services.AddSingleton<IOptions<DeploymentPolicyOptions>>(Options.Create(new DeploymentPolicyOptions { Rules = policy(DeploymentPolicy.SelfHosted) }));
            }
        });
        return world;
    }

    private static async Task ExpectAPersonIsAsked(RunWorld world, string outcome)
    {
        var runId = await world.Post(await world.NewThread(), "Send it");
        var run = await world.WaitForStatus(runId, RunStatus.Waiting, RunStatus.Completed, RunStatus.Failed);

        run.Status.Should().Be(RunStatus.Waiting, run.Error?.Message);
        world.Tools.Count("email.send").Should().Be(0);
        var events = await world.ReadEvents(runId);
        Fired(events).Should().ContainSingle().Which.Effect.Should().Be("ask");
        Checked(events).Should().ContainSingle().Which.Outcome.Should().Be(outcome);
        FiredBeforeTheQuestion(events);
        (await world.ReadToolCalls(runId)).Should().ContainSingle().Which.ClearedAt.Should().BeNull();
    }

    private static Task<Guid> AddRule(RunWorld world, string name, RuleCheckpoint checkpoint, RuleEffect effect, params RuleCondition[] conditions) =>
        world.Read(async db =>
        {
            RuleValidator.FindProblem(name, checkpoint, effect, conditions).Should().BeNull("the test's rule is one a person could save");
            var position = await db.BotRules.CountAsync(rule => rule.BotId == world.BotId, RunWorld.Token);
            var rule = new BotRule { BotId = world.BotId, Name = name, Position = position, Checkpoint = checkpoint, Effect = effect, Conditions = [.. conditions] };
            db.BotRules.Add(rule);
            return rule.Id;
        });

    private static RuleCondition Sentence(string statement) => new() { Kind = RuleConditionKind.Judged, Statement = statement };

    private static RuleCondition Kind(ToolSensitivity kind) => new() { Kind = RuleConditionKind.ToolKind, ToolKinds = [kind] };

    private static List<RuleChecked> Checked(IReadOnlyList<RunEventResponse> events) =>
        [.. events.Where(stored => stored.Type == RunEventTypes.RuleChecked).Select(RunWorld.Data<RuleChecked>)];

    private static List<RuleFired> Fired(IReadOnlyList<RunEventResponse> events) =>
        [.. events.Where(stored => stored.Type == RunEventTypes.RuleFired).Select(RunWorld.Data<RuleFired>)];

    private static void FiredBeforeTheQuestion(IReadOnlyList<RunEventResponse> events)
    {
        var fired = IndexOf(events, RunEventTypes.RuleFired);
        var asked = IndexOf(events, RunEventTypes.ToolApprovalRequested);
        fired.Should().BeGreaterThanOrEqualTo(0);
        asked.Should().BeGreaterThan(fired, "the rule is written down before the person is asked");
    }

    private static int IndexOf(IReadOnlyList<RunEventResponse> events, string type)
    {
        for (var index = 0; index < events.Count; index++)
        {
            if (events[index].Type == type)
            {
                return index;
            }
        }

        return -1;
    }

    #endregion

    #region Pending Call Lock

    /// <summary>
    /// Holds the pending tool-call row until the test says so. <see cref="ToolCallLedger.Clear"/> locks that row, so
    /// it waits here, and it then reads whatever this lock committed.
    /// </summary>
    private sealed class PendingCallLock : IAsyncDisposable
    {
        #region Private Fields

        private readonly NpgsqlConnection connection;

        private readonly NpgsqlTransaction transaction;

        private readonly int blocker;

        private readonly Guid callId;

        private bool committed;

        #endregion

        #region Constructors

        private PendingCallLock(NpgsqlConnection connection, NpgsqlTransaction transaction, int blocker, Guid callId)
        {
            this.connection = connection;
            this.transaction = transaction;
            this.blocker = blocker;
            this.callId = callId;
        }

        #endregion

        #region Public Methods

        public static async Task<PendingCallLock> Take(RunWorld world, EngineHost host, Guid runId)
        {
            var connection = new NpgsqlConnection(ConnectionString(host));
            await connection.OpenAsync(RunWorld.Token);
            var transaction = await connection.BeginTransactionAsync(RunWorld.Token);

            try
            {
                await SetTenant(connection, transaction, world);
                var id = await WaitForPending(connection, transaction, runId);
                var blocker = await BackendPid(connection, transaction);
                return new PendingCallLock(connection, transaction, blocker, id);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await transaction.DisposeAsync();
                await connection.DisposeAsync();
                throw;
            }
        }

        public async Task WaitUntilClearIsBlocked(RunWorld world)
        {
            var watch = Stopwatch.StartNew();

            while (!await world.Read(db => db.Database.SqlQuery<bool>(
                $"""
                SELECT EXISTS (
                    SELECT 1
                    FROM pg_stat_activity
                    WHERE {blocker} = ANY(pg_blocking_pids(pid))
                ) AS "Value"
                """).SingleAsync(RunWorld.Token)))
            {
                watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15), "the clear should wait on the held tool call row");
                await Task.Delay(5, RunWorld.Token);
            }
        }

        public async Task ReplaceArguments(string argumentsJson)
        {
            await using var update = new NpgsqlCommand(
                "UPDATE tool_calls SET arguments = @arguments::jsonb WHERE id = @id",
                connection,
                transaction);
            update.Parameters.AddWithValue("arguments", argumentsJson);
            update.Parameters.AddWithValue("id", callId);
            (await update.ExecuteNonQueryAsync(RunWorld.Token)).Should().Be(1);
            await transaction.CommitAsync(RunWorld.Token);
            committed = true;
        }

        #endregion

        #region Interface Implementations

        public async ValueTask DisposeAsync()
        {
            if (!committed)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }

        #endregion

        #region Private Methods

        private static async Task<Guid> WaitForPending(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid runId)
        {
            var watch = Stopwatch.StartNew();

            while (true)
            {
                await using var command = new NpgsqlCommand(
                    """
                    SELECT id
                    FROM tool_calls
                    WHERE run_id = @run
                      AND status = 'pending_approval'
                    FOR UPDATE
                    """,
                    connection,
                    transaction);
                command.Parameters.AddWithValue("run", runId);
                var found = await command.ExecuteScalarAsync(RunWorld.Token);

                if (found is Guid id)
                {
                    return id;
                }

                if (watch.Elapsed >= TimeSpan.FromSeconds(20))
                {
                    var seen = await Statuses(connection, transaction, runId);
                    watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20), $"a pending approval row should be locked before it is cleared; saw [{seen}]");
                }

                await Task.Delay(2, RunWorld.Token);
            }
        }

        private static async Task<string> Statuses(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid runId)
        {
            await using var command = new NpgsqlCommand("SELECT status FROM tool_calls WHERE run_id = @run", connection, transaction);
            command.Parameters.AddWithValue("run", runId);
            await using var reader = await command.ExecuteReaderAsync(RunWorld.Token);
            List<string> statuses = [];

            while (await reader.ReadAsync(RunWorld.Token))
            {
                statuses.Add(reader.GetString(0));
            }

            return string.Join(", ", statuses);
        }

        private static async Task<int> BackendPid(NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction);
            return (int)(await command.ExecuteScalarAsync(RunWorld.Token))!;
        }

        private static async Task SetTenant(NpgsqlConnection connection, NpgsqlTransaction transaction, RunWorld world)
        {
            await using var set = new NpgsqlCommand(
                "SELECT set_config('drover.space_id', @space, true), set_config('drover.user_id', @user, true)",
                connection,
                transaction);
            set.Parameters.AddWithValue("space", world.SpaceId.ToString());
            set.Parameters.AddWithValue("user", world.UserId.ToString());
            await set.ExecuteScalarAsync(RunWorld.Token);
        }

        private static string ConnectionString(EngineHost host)
        {
            using var scope = host.Services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<DroverDbContext>().Database.GetConnectionString()
                ?? throw new InvalidOperationException("The host has no database connection string.");
        }

        #endregion
    }

    #endregion
}
