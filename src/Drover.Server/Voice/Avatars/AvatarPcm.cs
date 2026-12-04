namespace Drover.Server.Voice.Avatars;

/// <summary>Converts mono PCM16 from the call's 24 kHz to the avatar's 16 kHz, keeping phase across chunks.</summary>
internal sealed class AvatarPcm
{
    #region Private Fields

    private readonly short[] pending = new short[3];

    private int held;

    #endregion

    #region Public Methods

    public byte[] FromCall(ReadOnlySpan<byte> pcm)
    {
        var input = new byte[((held + (pcm.Length / 2)) / 3) * 4];
        var written = 0;
        while (pcm.Length >= 2)
        {
            pending[held++] = BinaryPrimitives.ReadInt16LittleEndian(pcm);
            pcm = pcm[2..];
            if (held != pending.Length)
            {
                continue;
            }

            // Average over each output sample's 1.5 input samples.
            BinaryPrimitives.WriteInt16LittleEndian(input.AsSpan(written), (short)(((2 * pending[0]) + pending[1]) / 3));
            BinaryPrimitives.WriteInt16LittleEndian(input.AsSpan(written + 2), (short)((pending[1] + (2 * pending[2])) / 3));
            written += 4;
            held = 0;
        }

        return input;
    }

    public void Reset() => held = 0;

    #endregion
}
