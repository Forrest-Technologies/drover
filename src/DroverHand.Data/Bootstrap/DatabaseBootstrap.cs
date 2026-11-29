namespace DroverHand.Data.Bootstrap;

/// <summary>
/// Creates the three database roles and the schema-level grants they need. Run once per start, before the
/// migrations, over a connection that may create roles and grant <c>BYPASSRLS</c> (a superuser). Safe to run
/// again and from several servers at once: it holds an advisory lock and every step is idempotent.
/// </summary>
public static class DatabaseBootstrap
{
    #region Private Fields

    private const long AdvisoryLockKey = 0x44524F56_45520001;

    private const string RolesSql =
        """
        DO $$ BEGIN
          CREATE ROLE droverhand_owner LOGIN;
        EXCEPTION WHEN duplicate_object THEN NULL; END $$;
        DO $$ BEGIN
          CREATE ROLE droverhand_app LOGIN;
        EXCEPTION WHEN duplicate_object THEN NULL; END $$;
        DO $$ BEGIN
          CREATE ROLE droverhand_system NOLOGIN;
        EXCEPTION WHEN duplicate_object THEN NULL; END $$;

        ALTER ROLE droverhand_owner LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION;
        ALTER ROLE droverhand_app LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION;
        ALTER ROLE droverhand_system NOLOGIN NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION;

        GRANT droverhand_system TO droverhand_owner;
        """;

    private const string DatabaseSql =
        """
        DO $$ BEGIN
          EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC', current_database());
          EXECUTE format('GRANT CONNECT ON DATABASE %I TO droverhand_app', current_database());
          EXECUTE format('GRANT CONNECT, TEMPORARY ON DATABASE %I TO droverhand_owner', current_database());
        END $$;

        REVOKE ALL ON SCHEMA public FROM PUBLIC;
        GRANT USAGE, CREATE ON SCHEMA public TO droverhand_owner;
        GRANT USAGE ON SCHEMA public TO droverhand_app, droverhand_system;

        CREATE SCHEMA IF NOT EXISTS sys AUTHORIZATION droverhand_owner;
        ALTER SCHEMA sys OWNER TO droverhand_owner;
        REVOKE ALL ON SCHEMA sys FROM PUBLIC;
        GRANT USAGE ON SCHEMA sys TO droverhand_app, droverhand_system;
        """;

    #endregion

    #region Public Methods

    /// <summary>
    /// <paramref name="adminConnectionString"/> is a superuser connection to the DroverHand database.
    /// <paramref name="ownerPassword"/> belongs to <c>droverhand_owner</c>, used only by the migrator, and
    /// <paramref name="appPassword"/> to <c>droverhand_app</c>, used by every request and job.
    /// </summary>
    public static async Task Run(
        string adminConnectionString,
        string ownerPassword,
        string appPassword,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await Execute(connection, "SELECT pg_advisory_lock(@key)", cancellationToken, ("key", AdvisoryLockKey));

        try
        {
            await Execute(connection, RolesSql, cancellationToken);
            await SetPassword(connection, "droverhand_owner", ownerPassword, cancellationToken);
            await SetPassword(connection, "droverhand_app", appPassword, cancellationToken);
            await Execute(connection, DatabaseSql, cancellationToken);
        }
        finally
        {
            await Execute(connection, "SELECT pg_advisory_unlock(@key)", CancellationToken.None, ("key", AdvisoryLockKey));
        }
    }

    #endregion

    #region Private Methods

    private static async Task SetPassword(
        NpgsqlConnection connection,
        string role,
        string password,
        CancellationToken cancellationToken)
    {
        // CREATE and ALTER ROLE take no parameters, so the server builds the statement and quotes the value.
        await using var build = new NpgsqlCommand("SELECT format('ALTER ROLE %I PASSWORD %L', @role, @password)", connection);
        build.Parameters.AddWithValue("role", role);
        build.Parameters.AddWithValue("password", password);
        var statement = (string)(await build.ExecuteScalarAsync(cancellationToken))!;
        await Execute(connection, statement, cancellationToken);
    }

    private static async Task Execute(
        NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);

        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    #endregion
}
