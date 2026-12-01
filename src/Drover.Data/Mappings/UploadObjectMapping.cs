namespace Drover.Data.Mappings;

public sealed class UploadObjectMapping : IEntityTypeConfiguration<UploadObject>
{
    #region Public Methods

    public void Configure(EntityTypeBuilder<UploadObject> builder)
    {
        builder.ToTable("upload_objects");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(item => item.ByteCount).HasDefaultValue(0L);
        builder.HasEnumColumn(item => item.Role);
        builder.HasEnumColumn(item => item.State);
        builder.ToTable(table => table.HasCheckConstraint("ck_upload_objects_bytes", "byte_count >= 0"));
        builder.WithinSpace<UploadObject, UploadSession>(nameof(UploadObject.SessionId), audience: true, constraintName: "fk_upload_objects_sessions");
    }

    #endregion
}
