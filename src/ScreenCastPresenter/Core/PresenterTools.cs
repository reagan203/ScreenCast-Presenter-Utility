using ScreenCastPresenter.UI;

namespace ScreenCastPresenter.Core;

/// <summary>One button on the now-showing bar: an icon, a short label, the command it runs, and whether it is on.</summary>
internal sealed record BarTool(string Label, char Icon, string Command, bool On, string Description);

/// <summary>What decides the bar's tools, captured each time the bar is drawn.</summary>
internal readonly record struct PresenterToolsState(
    bool Presenting,
    bool OnScreen,
    bool Drawable,
    bool Laser,
    bool Drawing,
    bool Highlighting,
    bool Spotlight,
    bool Cropped = false,
    bool CameraAllowed = false,
    bool CameraOn = false);

/// <summary>
/// The presenting tools on the now-showing bar (FR-19a, rev 11, from a user report): Pointer
/// (the laser), Draw, Highlight and Focus (the spotlight), one click each while something is
/// shown, lit while on. A user looked for them on screen and couldn't find them: they were only
/// in the tray's "On the TV" menu and on shortcut keys. Only the tools that work on what's shown
/// are offered: the laser and the spotlight follow the mouse over a window or screen, so a camera,
/// a picture or a video gets none, and the whiteboard gets Draw and Highlight.
/// </summary>
internal static class PresenterTools
{
    public static IReadOnlyList<BarTool> For(PresenterToolsState s)
    {
        if (!s.Presenting) return [];
        var tools = new List<BarTool>();
        bool drawing = s.Drawing && !s.Highlighting;
        bool highlighting = s.Drawing && s.Highlighting;
        if (s.OnScreen)
            tools.Add(new("Pointer", Icons.Pointer, "laser", s.Laser,
                s.Laser ? "Laser pointer on. Click to turn it off" : "Laser pointer: a red dot follows your mouse on the TV"));
        if (s.Drawable)
        {
            tools.Add(new("Draw", Icons.Edit, "draw", drawing,
                drawing ? "Drawing. Click to stop and clear it" : "Draw on what you show"));
            tools.Add(new("Highlight", Icons.Highlight, "highlight", highlighting,
                highlighting ? "Highlighting. Click to stop and clear it" : "Highlight part of what you show"));
        }
        if (s.OnScreen)
            tools.Add(new("Focus", Icons.Spotlight, "spotlight", s.Spotlight,
                s.Spotlight ? "Spotlight on. Click to turn it off" : "Spotlight: dim the TV except around your mouse"));
        // From a user request: "the integrated camera at the same time I present" (MyCamera).
        if (s.CameraAllowed)
            tools.Add(new("Camera", Icons.Camera, "camera", s.CameraOn,
                s.CameraOn ? "Your camera is in the corner. Click to take it off" : "Put your camera in a corner of what you show"));
        // From a user request: a way out of "part of it" that's always in sight while presenting.
        if (s.Cropped)
            tools.Add(new("Show all", Icons.Crop, "remove-crop", false, "Showing part of it. Click to show all of it again"));
        return tools;
    }

    /// <summary>
    /// What "draw" or "highlight" does now. Each one starts drawing with its own tool, and stops it
    /// when that's the tool in hand. With the other tool in hand it swaps tools and keeps the lines.
    /// </summary>
    public static DrawStep Step(bool drawing, InkTool current, InkTool wanted) =>
        !drawing ? DrawStep.Start
        : IsHighlighter(current) == IsHighlighter(wanted) ? DrawStep.Stop
        : DrawStep.SwitchTool;

    private static bool IsHighlighter(InkTool tool) => tool == InkTool.Highlighter;
}

internal enum DrawStep { Start, Stop, SwitchTool }
