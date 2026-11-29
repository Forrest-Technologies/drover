namespace DroverHand.Data;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model. It never connects, so the string is a placeholder.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<DroverHandDbContext>
{
    #region Public Methods

    public DroverHandDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DroverHandDbContext>();
        options.UseDroverHandNpgsql("Host=localhost;Database=droverhand_design_time");
        return new DroverHandDbContext(options.Options);
    }

    #endregion
}
