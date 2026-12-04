namespace Drover.Domain.Voice;

/// <summary>A live face driven by the bot's mono PCM16 speech at 16 kHz.</summary>
public interface ILiveAvatar : IAsyncDisposable
{
    Task Speak(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken);

    Task Interrupt(CancellationToken cancellationToken);

    IAsyncEnumerable<byte[]> Video(CancellationToken cancellationToken);
}
