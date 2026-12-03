namespace Drover.Native.Controls;

/// <summary>How an avatar cuts an animated look. A picture and the character keep their own shapes.</summary>
public enum AvatarShape
{
    /// <summary>The cut-out on whatever is behind it, clipped to the square of its frame. The default.</summary>
    Square,

    /// <summary>The cut-out on a plate in a circle, as the small floating head is drawn.</summary>
    Circle,
}
