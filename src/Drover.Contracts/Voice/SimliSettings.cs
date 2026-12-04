namespace Drover.Contracts.Voice;

public sealed record SimliSettings(bool Available, bool Connected);

public sealed record SetSimliKeyRequest(string ApiKey);

public sealed record SimliFace(Guid Id, string Name);
