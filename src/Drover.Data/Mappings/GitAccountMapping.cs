namespace Drover.Data.Mappings;

public sealed class GitAccountMapping : IEntityTypeConfiguration<GitAccount>
{
    #region Public Methods

    public void Configure(EntityTypeBuilder<GitAccount> builder)
    {
        builder.ToTable("git_accounts", table =>
        {
            table.HasCheckConstraint("ck_git_accounts_login", $"login ~ '{GitRules.LoginPattern}'");
            table.HasCheckConstraint("ck_git_accounts_host", "host ~ '^[a-z][a-z0-9_]{0,31}$'");
        });
        builder.HasKey(account => account.Id);
        builder.Property(account => account.Id).ValueGeneratedNever();
        builder.Property(account => account.Host).HasMaxLength(32);
        builder.Property(account => account.ExternalId).HasMaxLength(64);
        builder.Property(account => account.Login).HasMaxLength(GitRules.MaxLoginCharacters);
        builder.Property(account => account.ConnectedAt).HasDefaultValueSql("now()");
        builder.HasEnumColumn(account => account.Kind);
        builder.HasAlternateKey(account => new { account.SpaceId, account.Id });

        // A space connects an account at a host once.
        builder.HasIndex(account => new { account.SpaceId, account.Host, account.ExternalId }).IsUnique();
        builder.ReferencesUser(nameof(GitAccount.ConnectedByUserId));
    }

    #endregion
}
