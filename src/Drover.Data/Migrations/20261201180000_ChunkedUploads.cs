using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Drover.Data.Migrations;

/// <inheritdoc />
public partial class _20261201180000_ChunkedUploads : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "upload_sessions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                space_id = table.Column<Guid>(type: "uuid", nullable: false),
                audience_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                creator_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                thread_id = table.Column<Guid>(type: "uuid", nullable: true),
                project_id = table.Column<Guid>(type: "uuid", nullable: true),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                declared_length = table.Column<long>(type: "bigint", nullable: true),
                length_deferred = table.Column<bool>(type: "boolean", nullable: false),
                committed_offset = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                reserved_bytes = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                chunk_bytes = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                idle_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                absolute_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                writer_attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                writer_lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                finalizer_lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                refusal = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                cleanup_claim_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_upload_sessions", x => x.id);
                table.UniqueConstraint("ak_upload_sessions_space_id_id_audience_user_id", x => new { x.space_id, x.id, x.audience_user_id });
                table.CheckConstraint("ck_upload_sessions_state", "state IN ('open', 'completing', 'completed', 'failed', 'aborted', 'expired')");
                table.CheckConstraint("ck_upload_sessions_destination", "(thread_id IS NOT NULL AND project_id IS NULL) OR (thread_id IS NULL AND project_id IS NOT NULL)");
                table.CheckConstraint("ck_upload_sessions_project_audience", "project_id IS NULL OR audience_user_id = sys.everyone()");
                table.CheckConstraint("ck_upload_sessions_offset", "committed_offset >= 0 AND reserved_bytes >= 0");
                table.CheckConstraint("ck_upload_sessions_chunk", "chunk_bytes >= 262144");
                table.CheckConstraint("ck_upload_sessions_length", "(length_deferred AND declared_length IS NULL) OR (NOT length_deferred AND declared_length >= 0)");
            });

        migrationBuilder.CreateTable(
            name: "upload_chunks",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                space_id = table.Column<Guid>(type: "uuid", nullable: false),
                audience_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                start = table.Column<long>(type: "bigint", nullable: false),
                length = table.Column<long>(type: "bigint", nullable: false),
                sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                object_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_upload_chunks", x => x.id);
                table.CheckConstraint("ck_upload_chunks_range", "start >= 0 AND length > 0");
            });

        migrationBuilder.CreateTable(
            name: "upload_objects",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                space_id = table.Column<Guid>(type: "uuid", nullable: false),
                audience_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                byte_count = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                cleanup_claim_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_upload_objects", x => x.id);
                table.CheckConstraint("ck_upload_objects_role", "role IN ('attempt', 'chunk', 'assembly')");
                table.CheckConstraint("ck_upload_objects_state", "state IN ('writing', 'committed', 'delete_pending', 'deleted')");
                table.CheckConstraint("ck_upload_objects_bytes", "byte_count >= 0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_upload_sessions_creator_user_id",
            table: "upload_sessions",
            column: "creator_user_id");

        migrationBuilder.CreateIndex(
            name: "ix_upload_sessions_space_id_creator_user_id",
            table: "upload_sessions",
            columns: new[] { "space_id", "creator_user_id" });

        migrationBuilder.CreateIndex(
            name: "ix_upload_sessions_space_id_project_id",
            table: "upload_sessions",
            columns: new[] { "space_id", "project_id" });

        migrationBuilder.CreateIndex(
            name: "ix_upload_sessions_space_id_thread_id_audience_user_id",
            table: "upload_sessions",
            columns: new[] { "space_id", "thread_id", "audience_user_id" });

        migrationBuilder.CreateIndex(
            name: "ix_upload_chunks_space_id_session_id_audience_user_id",
            table: "upload_chunks",
            columns: new[] { "space_id", "session_id", "audience_user_id" });

        migrationBuilder.CreateIndex(
            name: "ix_upload_chunks_space_id_session_id_start",
            table: "upload_chunks",
            columns: new[] { "space_id", "session_id", "start" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_upload_objects_space_id_session_id_audience_user_id",
            table: "upload_objects",
            columns: new[] { "space_id", "session_id", "audience_user_id" });

        migrationBuilder.AddForeignKey(
            name: "fk_upload_sessions_users",
            table: "upload_sessions",
            column: "creator_user_id",
            principalTable: "asp_net_users",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_upload_sessions_projects",
            table: "upload_sessions",
            columns: new[] { "space_id", "project_id" },
            principalTable: "projects",
            principalColumns: new[] { "space_id", "id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_upload_sessions_threads",
            table: "upload_sessions",
            columns: new[] { "space_id", "thread_id", "audience_user_id" },
            principalTable: "threads",
            principalColumns: new[] { "space_id", "id", "audience_user_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_upload_chunks_sessions",
            table: "upload_chunks",
            columns: new[] { "space_id", "session_id", "audience_user_id" },
            principalTable: "upload_sessions",
            principalColumns: new[] { "space_id", "id", "audience_user_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_upload_objects_sessions",
            table: "upload_objects",
            columns: new[] { "space_id", "session_id", "audience_user_id" },
            principalTable: "upload_sessions",
            principalColumns: new[] { "space_id", "id", "audience_user_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.IsolateBySpace("upload_sessions", audience: true);
        migrationBuilder.IsolateBySpace("upload_chunks", audience: true);
        migrationBuilder.IsolateBySpace("upload_objects", audience: true);

        migrationBuilder.Sql(
            """
            GRANT SELECT (id, space_id, audience_user_id, creator_user_id, state, reserved_bytes, idle_expires_at, absolute_expires_at, finalizer_lease_until, cleanup_claim_until)
              ON upload_sessions TO drover_system;
            GRANT UPDATE (cleanup_claim_until) ON upload_sessions TO drover_system;
            GRANT SELECT (id, space_id, audience_user_id, state, created_at, cleanup_claim_until) ON upload_objects TO drover_system;
            GRANT UPDATE (cleanup_claim_until) ON upload_objects TO drover_system;
            """);

        migrationBuilder.CreateSystemFunction(
            "member_upload_admission",
            [("person", "uuid")],
            "TABLE (active_sessions integer, staged_bytes bigint)",
            """
            BEGIN
              IF person IS DISTINCT FROM sys.current_user_id() AND session_user IS DISTINCT FROM 'drover_system' THEN
                RAISE EXCEPTION 'upload admission is only for the caller';
              END IF;

              RETURN QUERY
              WITH found AS (
                SELECT count(*)::integer AS active_sessions,
                       coalesce(sum(s.reserved_bytes), 0)::bigint AS staged_bytes
                FROM public.upload_sessions s
                WHERE s.creator_user_id = person
                  AND s.state IN ('open', 'completing')),
              logged AS (
                INSERT INTO sys.audit (function_name, caller, row_count)
                SELECT 'member_upload_admission', session_user, 1)
              SELECT found.active_sessions, found.staged_bytes FROM found;
            END;
            """);

        migrationBuilder.CreateSystemFunction(
            "space_upload_accounting",
            [],
            "TABLE (active_sessions integer, staged_bytes bigint)",
            """
            BEGIN
              IF sys.current_space() IS NULL THEN
                RAISE EXCEPTION 'upload accounting needs a space';
              END IF;

              RETURN QUERY
              WITH found AS (
                SELECT count(*)::integer AS active_sessions,
                       coalesce(sum(s.reserved_bytes), 0)::bigint AS staged_bytes
                FROM public.upload_sessions s
                WHERE s.space_id = sys.current_space()
                  AND s.state IN ('open', 'completing')),
              logged AS (
                INSERT INTO sys.audit (function_name, caller, row_count)
                SELECT 'space_upload_accounting', session_user, 1)
              SELECT found.active_sessions, found.staged_bytes FROM found;
            END;
            """);

        migrationBuilder.CreateSystemFunction(
            "upload_sessions_due",
            [("as_of", "timestamp with time zone"), ("max_rows", "integer")],
            "TABLE (space_id uuid, audience_user_id uuid, session_id uuid)",
            """
            #variable_conflict use_column
            BEGIN
              RETURN QUERY
              WITH due AS (
                SELECT s.id
                FROM public.upload_sessions s
                WHERE (s.cleanup_claim_until IS NULL OR s.cleanup_claim_until <= as_of)
                  AND (s.idle_expires_at <= as_of OR s.absolute_expires_at <= as_of)
                  AND (s.state = 'open'
                    OR (s.state = 'completing'
                      AND (s.finalizer_lease_until IS NULL OR s.finalizer_lease_until <= as_of)))
                ORDER BY least(s.idle_expires_at, s.absolute_expires_at), s.id
                LIMIT greatest(max_rows, 0)
                FOR UPDATE OF s SKIP LOCKED),
              claimed AS (
                UPDATE public.upload_sessions
                SET cleanup_claim_until = as_of + interval '5 minutes'
                FROM due
                WHERE upload_sessions.id = due.id
                RETURNING upload_sessions.space_id AS claimed_space,
                          upload_sessions.audience_user_id AS claimed_audience,
                          upload_sessions.id AS claimed_session),
              logged AS (
                INSERT INTO sys.audit (function_name, caller, row_count)
                SELECT 'upload_sessions_due', session_user, count(*)::integer FROM claimed)
              SELECT claimed_space, claimed_audience, claimed_session FROM claimed;
            END;
            """);

        migrationBuilder.CreateSystemFunction(
            "claim_upload_object_deletions",
            [("as_of", "timestamp with time zone"), ("max_rows", "integer")],
            "TABLE (space_id uuid, audience_user_id uuid, object_id uuid)",
            """
            #variable_conflict use_column
            BEGIN
              RETURN QUERY
              WITH due AS (
                SELECT o.id
                FROM public.upload_objects o
                WHERE o.state = 'delete_pending'
                  AND (o.cleanup_claim_until IS NULL OR o.cleanup_claim_until <= as_of)
                ORDER BY o.created_at, o.id
                LIMIT greatest(max_rows, 0)
                FOR UPDATE OF o SKIP LOCKED),
              claimed AS (
                UPDATE public.upload_objects
                SET cleanup_claim_until = as_of + interval '5 minutes'
                FROM due
                WHERE upload_objects.id = due.id
                RETURNING upload_objects.space_id AS claimed_space,
                          upload_objects.audience_user_id AS claimed_audience,
                          upload_objects.id AS claimed_object),
              logged AS (
                INSERT INTO sys.audit (function_name, caller, row_count)
                SELECT 'claim_upload_object_deletions', session_user, count(*)::integer FROM claimed)
              SELECT claimed_space, claimed_audience, claimed_object FROM claimed;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropSystemFunction("claim_upload_object_deletions", "timestamp with time zone, integer");
        migrationBuilder.DropSystemFunction("upload_sessions_due", "timestamp with time zone, integer");
        migrationBuilder.DropSystemFunction("space_upload_accounting", "");
        migrationBuilder.DropSystemFunction("member_upload_admission", "uuid");
        migrationBuilder.DropTable(name: "upload_chunks");
        migrationBuilder.DropTable(name: "upload_objects");
        migrationBuilder.DropTable(name: "upload_sessions");
    }
}
