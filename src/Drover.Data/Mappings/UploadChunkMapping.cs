namespace Drover.Data.Mappings;

public sealed class UploadChunkMapping : IEntityTypeConfiguration<UploadChunk>
{
    #region Public Methods

    public void Configure(EntityTypeBuilder<UploadChunk> builder)
    {
        builder.ToTable("upload_chunks");
        builder.HasKey(chunk => chunk.Id);
        builder.Property(chunk => chunk.Id).ValueGeneratedNever();
        builder.Property(chunk => chunk.Sha256).HasMaxLength(64);
        builder.ToTable(table => table.HasCheckConstraint("ck_upload_chunks_range", "start >= 0 AND length > 0"));
        builder.HasIndex(chunk => new { chunk.SpaceId, chunk.SessionId, chunk.Start }).IsUnique();
        builder.WithinSpace<UploadChunk, UploadSession>(nameof(UploadChunk.SessionId), audience: true, constraintName: "fk_upload_chunks_sessions");
    }

    #endregion
}
