namespace ScreenCastPresenter.Core;

/// <summary>
/// How long a message stays at the top of the screen. A message without buttons, and the status
/// pill when it pops up, show for half a second (<see cref="Brief"/>, rev 12): a glance, so they
/// never sit over the presenter's work. A message with buttons stays long enough to read and
/// decide (<see cref="For"/>: about 2.5 words a second, a moment to notice it, more per button),
/// or a button would be gone before it could be clicked. Hovering keeps any of them open (PresentingBadge).
/// </summary>
internal static class MessageTiming
{
    /// <summary>A message without buttons, and the status pill when it pops up.</summary>
    public static readonly TimeSpan Brief = TimeSpan.FromMilliseconds(500);

    public static readonly TimeSpan Minimum = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Maximum = TimeSpan.FromSeconds(15);

    private const double WordsPerSecond = 2.5, NoticeSeconds = 2, PerButtonSeconds = 1.5;

    /// <summary>How long a message with <paramref name="buttons"/> buttons stays: <see cref="Brief"/> without any.</summary>
    public static TimeSpan Shown(string? text, int buttons) => buttons > 0 ? For(text, buttons) : Brief;

    /// <summary>Long enough to read <paramref name="text"/> and decide on its buttons.</summary>
    public static TimeSpan For(string? text, int buttons = 0)
    {
        int words = string.IsNullOrWhiteSpace(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        double seconds = NoticeSeconds + words / WordsPerSecond + Math.Max(0, buttons) * PerButtonSeconds;
        return TimeSpan.FromSeconds(Math.Clamp(seconds, Minimum.TotalSeconds, Maximum.TotalSeconds));
    }
}
