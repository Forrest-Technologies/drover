namespace Drover.Data.Repositories;

/// <summary>Stores outbound phone calls inside the short tenant transaction that recorded them.</summary>
public sealed class PhoneCallRepository(DroverDbContext db)
{
    #region Public Methods

    public void Add(PhoneCall call) => db.PhoneCalls.Add(call);

    #endregion
}
