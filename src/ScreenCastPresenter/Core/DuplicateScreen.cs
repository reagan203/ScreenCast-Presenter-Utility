using ScreenCastPresenter.Interop;

namespace ScreenCastPresenter.Core;

/// <summary>
/// "Duplicate my screen" (rev 12, a manager's request): the whole screen the presenter works on,
/// on the TV, as Windows' Duplicate (Win+P) does. SCP never lets Windows itself duplicate a screen
/// onto the TV (the TV would show everything: notifications, private windows, password managers),
/// so it's shown through SCP instead, which keeps those out: the taskbar is left out, never-show
/// apps and Open or Save boxes go black. With several screens it's the one with the mouse,
/// never the TV itself or a virtual Zoom screen; the others are offered as "instead".
/// </summary>
internal static class DuplicateScreen
{
    /// <summary>
    /// The screens that can be duplicated onto <paramref name="output"/> (the TV the presentation
    /// fills; null for a window): all but that one, and no virtual Zoom screen, which nobody works on.
    /// </summary>
    public static IReadOnlyList<DisplayMonitor> Candidates(IReadOnlyList<DisplayMonitor> monitors, DisplayMonitor? output) =>
        monitors.Where(m => !m.IsVirtual && (output is null || !m.IsSameScreen(output))).ToList();

    /// <summary>The screen to duplicate: the one with the mouse, else the main one, else the first; null when there's none.</summary>
    public static DisplayMonitor? Choose(IReadOnlyList<DisplayMonitor> candidates, DisplayMonitor? underMouse) =>
        candidates.FirstOrDefault(m => underMouse is not null && m.IsSameScreen(underMouse))
        ?? candidates.FirstOrDefault(m => m.IsPrimary)
        ?? candidates.FirstOrDefault();
}
