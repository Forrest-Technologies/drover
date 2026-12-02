namespace Drover.Data.Repositories;

/// <summary>
/// The space's phone connection. Every method runs inside a tenant scope the service has opened, so the space
/// is the one the scope is for and no other.
/// </summary>
public sealed class PhoneConnectionRepository(DroverDbContext db)
{
    #region Public Methods

    /// <summary>The space's connection, untracked, or null when it has none.</summary>
    public Task<PhoneConnection?> FindConnection(CancellationToken cancellationToken) =>
        db.PhoneConnections.AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    /// <summary>The space's connection, tracked so the caller can change it, or null.</summary>
    public Task<PhoneConnection?> GetConnection(CancellationToken cancellationToken) =>
        db.PhoneConnections.SingleOrDefaultAsync(cancellationToken);

    public void Add(PhoneConnection connection) => db.PhoneConnections.Add(connection);

    public void Remove(PhoneConnection connection) => db.PhoneConnections.Remove(connection);

    #endregion
}
