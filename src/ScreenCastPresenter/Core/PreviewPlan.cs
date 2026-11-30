namespace ScreenCastPresenter.Core;

/// <summary>
/// The small preview on the presenter's screen (rev 12, from a user report: "I don't see the
/// floating small window of what I'm presenting"). Shown in a window, the presentation is itself
/// that small window; on a TV or the Zoom screen it fills that screen, and the presenter, facing
/// the room, had only the now-showing bar's tiny thumbnail. So while a window is shown full screen
/// elsewhere, a small live preview sits in the corner of the presenter's own screen: a DWM
/// thumbnail of the window, which costs almost nothing and never changes how it's shown. It never
/// takes focus, never goes on the TV, and meetings and recordings can't see it.
/// </summary>
internal static class PreviewPlan
{
    /// <summary>Its size (logical pixels): the picture, 16 by 9, and a strip for its words.</summary>
    public static readonly Size Picture = new(256, 144);
    public const int Strip = 26;
    public const int Margin = 16;

    /// <param name="on">The presenter wants it (on unless switched off).</param>
    /// <param name="presenting">Something is shown.</param>
    /// <param name="fullScreenElsewhere">The presentation fills a TV or Zoom screen that isn't the presenter's own: in a window, that window is the preview.</param>
    /// <param name="window">A window is shown (a live thumbnail needs one; a whole screen is what the presenter is looking at anyway).</param>
    public static bool Wanted(bool on, bool presenting, bool fullScreenElsewhere, bool window) =>
        on && presenting && fullScreenElsewhere && window;

    /// <summary>
    /// The audience doesn't see the live window now (blank, black for privacy, frozen, minimised):
    /// the preview shows dark with words, never a live picture they aren't seeing.
    /// </summary>
    public static bool Dark(bool blanked, bool held, bool frozen, bool minimised) => blanked || held || frozen || minimised;

    /// <summary>The bottom right of the presenter's work area, clear of its edges.</summary>
    public static Point DefaultSpot(Rectangle workArea, Size size, int margin) =>
        new(workArea.Right - size.Width - margin, workArea.Bottom - size.Height - margin);

    /// <summary>A remembered spot is used while the preview fits mostly on one of the presenter's screens.</summary>
    public static bool Fits(Rectangle bounds, IEnumerable<Rectangle> presenterWorkAreas) =>
        presenterWorkAreas.Any(area => Rectangle.Intersect(area, bounds) is { Width: > 0 } r && (long)r.Width * r.Height * 2 >= (long)bounds.Width * bounds.Height);
}
