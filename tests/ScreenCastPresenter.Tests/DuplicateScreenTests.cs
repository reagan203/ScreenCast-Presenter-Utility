using ScreenCastPresenter.Core;
using ScreenCastPresenter.Interop;

namespace ScreenCastPresenter.Tests;

/// <summary>
/// "My manager would like the option to do a duplicate screen", and "what happens if someone is
/// displaying from multiple monitors". Windows' own Duplicate is never allowed onto the TV (it
/// shows everything), so "Duplicate my screen" shows the presenter's whole screen through SCP:
/// the one with the mouse, never the TV itself or a virtual Zoom screen.
/// </summary>
public class DuplicateScreenTests
{
    private static readonly DisplayMonitor Laptop = TestData.Laptop, Tv = TestData.Tv, Monitor = TestData.Third;
    private static DisplayMonitor ZoomScreen => new(@"\\.\DISPLAY4", new Rectangle(3840, 0, 1920, 1080), new Rectangle(3840, 0, 1920, 1080), false, 1.0, "Virtual Display", "Virtual");

    private static DisplayMonitor? Pick(IReadOnlyList<DisplayMonitor> monitors, DisplayMonitor? output, DisplayMonitor? mouse) =>
        DuplicateScreen.Choose(DuplicateScreen.Candidates(monitors, output), mouse);

    [Fact]
    public void A_laptop_and_a_TV_duplicates_the_laptop_wherever_the_mouse_is()
    {
        Assert.Equal(Laptop.DeviceName, Pick([Laptop, Tv], Tv, Laptop)?.DeviceName);
        Assert.Equal(Laptop.DeviceName, Pick([Laptop, Tv], Tv, Tv)?.DeviceName); // the mouse is on the TV: never the TV itself
        Assert.Equal(Laptop.DeviceName, Pick([Laptop, Tv], Tv, null)?.DeviceName);
    }

    [Fact]
    public void With_two_screens_of_your_own_it_is_the_one_with_the_mouse()
    {
        Assert.Equal(Monitor.DeviceName, Pick([Laptop, Monitor, Tv], Tv, Monitor)?.DeviceName);
        Assert.Equal(Laptop.DeviceName, Pick([Laptop, Monitor, Tv], Tv, Laptop)?.DeviceName);
        Assert.Equal(Laptop.DeviceName, Pick([Laptop, Monitor, Tv], Tv, Tv)?.DeviceName); // then the main one
        Assert.Equal(2, DuplicateScreen.Candidates([Laptop, Monitor, Tv], Tv).Count); // the other is offered "instead"
    }

    [Fact]
    public void A_virtual_Zoom_screen_is_never_duplicated_but_can_be_duplicated_onto()
    {
        Assert.DoesNotContain(DuplicateScreen.Candidates([Laptop, ZoomScreen], ZoomScreen), m => m.IsVirtual);
        Assert.Equal(Laptop.DeviceName, Pick([Laptop, ZoomScreen], ZoomScreen, ZoomScreen)?.DeviceName);
        Assert.DoesNotContain(DuplicateScreen.Candidates([Laptop, ZoomScreen, Tv], Tv), m => m.IsVirtual);
    }

    [Fact]
    public void Shown_in_a_window_any_of_your_screens_can_be_duplicated()
    {
        Assert.Equal(Monitor.DeviceName, Pick([Laptop, Monitor], null, Monitor)?.DeviceName);
        Assert.Equal(Laptop.DeviceName, Pick([Laptop, Monitor], null, null)?.DeviceName);
    }

    [Fact]
    public void One_screen_that_the_presentation_covers_has_nothing_to_duplicate()
    {
        Assert.Null(Pick([Laptop], Laptop, Laptop));
        Assert.Null(Pick([], null, null));
    }

    [Fact]
    public void It_is_in_the_tray_the_quick_panel_search_and_on_a_shortcut()
    {
        ShortcutAction action = ShortcutCatalog.Find("duplicate-screen")!;
        Assert.Equal(Hotkey.CtrlAlt(Keys.M).WithShift(), action.Default);
        Assert.Single(ShortcutCatalog.All, a => a.Default == action.Default);

        IReadOnlyList<MenuEntry> idle = TrayMenuPlan.Build(new TrayMenuState { Session = SessionState.Off });
        Assert.Contains(idle, e => e is { Text: "Duplicate my screen", Command: "duplicate-screen" });
        IReadOnlyList<MenuEntry> showingWindow = TrayMenuPlan.Build(new TrayMenuState { Session = SessionState.Presenting });
        Assert.Contains(showingWindow, e => e is { Text: "Duplicate my screen", Command: "duplicate-screen" });
        IReadOnlyList<MenuEntry> duplicating = TrayMenuPlan.Build(new TrayMenuState { Session = SessionState.Presenting, Duplicating = true });
        Assert.Contains(duplicating, e => e is { Text: "Stop duplicating my screen", Command: "duplicate-screen" });
        Assert.True(TrayMenuPlan.IsKnownCommand("duplicate-screen"));

        Assert.Contains(QuickPanelPlan.Tiles(new QuickPanelState { Session = SessionState.Off }), t => t.Command == "duplicate-screen");
        Assert.Contains(HelpTopics.All, t => t.Command == "duplicate-screen");
        Assert.Contains(HelpTopics.All, t => t.Command == "freeze");
        Assert.Contains(HelpTopics.All, t => t.Command == "remove-crop");
    }
}
