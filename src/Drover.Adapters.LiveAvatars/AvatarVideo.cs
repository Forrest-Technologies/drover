namespace Drover.Adapters.LiveAvatars;

/// <summary>Decodes the provider's H.264 and sends small JPEG frames every client can display.</summary>
internal sealed class AvatarVideo
{
    #region Private Fields

    private readonly H264Decoder decoder = new([]) { ConcealErrors = true };

    private uint? lastFrame;

    #endregion

    #region Constants

    private const int Edge = 256;

    private const int MinFrameTicks = 6000; // At most 15 frames per second on a 90 kHz RTP clock.

    #endregion

    #region Public Methods

    public async IAsyncEnumerable<byte[]> Read(
        PeerConnection peer, ILogger logger, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var waitingForKeyFrame = true;
        var canRequestKeyFrame = true;
        var loggedDecodeFailure = false;
        long? lastRequest = null;
        await foreach (var frame in peer.ReceiveVideoAsync(cancellationToken))
        {
            byte[]? jpeg = null;
            try
            {
                // Decode even before an IDR so the decoder can retain separately transmitted parameter sets.
                jpeg = Decode(frame, out var damaged, show: !waitingForKeyFrame || frame.IsKeyFrame);
                waitingForKeyFrame = damaged || (waitingForKeyFrame && !frame.IsKeyFrame);
            }
            catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
            {
                if (!loggedDecodeFailure)
                {
                    logger.LogDebug("Live avatar could not decode a frame ({Reason})", error.GetType().Name);
                    loggedDecodeFailure = true;
                }

                waitingForKeyFrame = true;
            }

            var now = Environment.TickCount64;
            if (waitingForKeyFrame && canRequestKeyFrame && (lastRequest is not { } requested || now - requested >= 1000))
            {
                try
                {
                    peer.RequestVideoKeyFrame(frame.SynchronizationSource);
                    lastRequest = now;
                }
                catch (NotSupportedException)
                {
                    // Picture-loss feedback is optional in the provider's SDP.
                    canRequestKeyFrame = false;
                    logger.LogDebug("The live avatar stream does not support keyframe requests");
                }
            }

            if (jpeg is not null)
            {
                loggedDecodeFailure = false;
                yield return jpeg;
            }
        }
    }

    internal byte[]? Decode(EncodedVideoFrame packet, out bool damaged, bool show = true)
    {
        if (packet.Codec is not VideoCodec.H264)
        {
            throw new NotSupportedException("The avatar video must be H.264.");
        }

        damaged = false;
        byte[]? latest = null;
        foreach (var frame in decoder.Decode(packet.Payload, packet.Timestamp))
        {
            using (frame)
            {
                if (frame.IsDamaged)
                {
                    damaged = true;
                    continue;
                }

                var timestamp = (uint)frame.Pts;
                if (show && (lastFrame is not { } last || unchecked(timestamp - last) >= MinFrameTicks))
                {
                    latest = Encode(frame);
                    lastFrame = timestamp;
                }
            }
        }

        return latest;
    }

    #endregion

    #region Private Methods

    private static byte[] Encode(VideoFrame frame)
    {
        if (frame.Format is not PixelFormat.Yuv420P)
        {
            throw new NotSupportedException("The avatar video must use 8-bit YUV 4:2:0.");
        }

        var scale = Math.Min(1.0, (double)Edge / Math.Max(frame.Width, frame.Height));
        var width = Math.Max(1, (int)(frame.Width * scale));
        var height = Math.Max(1, (int)(frame.Height * scale));
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pixels = bitmap.GetPixelSpan();
        var fullRange = frame.ColorRange is ColorRange.Full;
        for (var row = 0; row < height; row++)
        {
            var y = row * frame.Height / height;
            var luma = frame.GetRow(0, y);
            var cb = frame.GetRow(1, y / 2);
            var cr = frame.GetRow(2, y / 2);
            for (var column = 0; column < width; column++)
            {
                var x = column * frame.Width / width;
                var offset = (row * bitmap.RowBytes) + (column * 4);
                var light = fullRange ? 256 * luma[x] : 298 * (luma[x] - 16);
                var blue = cb[x / 2] - 128;
                var red = cr[x / 2] - 128;
                pixels[offset] = Color(light + (blue * (fullRange ? 454 : 516)));
                pixels[offset + 1] = Color(light - (blue * (fullRange ? 88 : 100)) - (red * (fullRange ? 183 : 208)));
                pixels[offset + 2] = Color(light + (red * (fullRange ? 359 : 409)));
                pixels[offset + 3] = 255;
            }
        }

        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 75);
        return jpeg.ToArray();
    }

    private static byte Color(int fixedPoint) => (byte)Math.Clamp((fixedPoint + 128) >> 8, 0, 255);

    #endregion
}
