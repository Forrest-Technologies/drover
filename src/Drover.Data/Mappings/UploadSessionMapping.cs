namespace Drover.Data.Mappings;

public sealed class UploadSessionMapping : IEntityTypeConfiguration<UploadSession>
{
    #region Public Methods

    public void Configure(EntityTypeBuilder<UploadSession> builder)
    {
        builder.ToTable("upload_sessions");
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).ValueGeneratedNever();
        builder.Property(session => session.Name).HasMaxLength(200);
        builder.Property(session => session.Refusal).HasMaxLength(64);
        builder.Property(session => session.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(session => session.CommittedOffset).HasDefaultValue(0L);
        builder.Property(session => session.ReservedBytes).HasDefaultValue(0L);
        builder.HasEnumColumn(session => session.State);
        builder.HasAlternateKey(session => new { session.SpaceId, session.Id, session.AudienceUserId });
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_upload_sessions_destination",
            "(thread_id IS NOT NULL AND project_id IS NULL) OR (thread_id IS NULL AND project_id IS NOT NULL)"));
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_upload_sessions_project_audience",
            "project_id IS NULL OR audience_user_id = sys.everyone()"));
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_upload_sessions_offset",
            "committed_offset >= 0 AND reserved_bytes >= 0"));
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_upload_sessions_chunk",
            "chunk_bytes >= 262144"));
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_upload_sessions_length",
            "(length_deferred AND declared_length IS NULL) OR (NOT length_deferred AND declared_length >= 0)"));
        builder.WithinSpace<UploadSession, ChatThread>(nameof(UploadSession.ThreadId), audience: true, constraintName: "fk_upload_sessions_threads");
        builder.WithinSpace<UploadSession, Project>(nameof(UploadSession.ProjectId), constraintName: "fk_upload_sessions_projects");
        builder.ReferencesUser(nameof(UploadSession.CreatorUserId), "fk_upload_sessions_users");
        builder.HasIndex(session => new { session.SpaceId, session.CreatorUserId });
    }

    #endregion
}
