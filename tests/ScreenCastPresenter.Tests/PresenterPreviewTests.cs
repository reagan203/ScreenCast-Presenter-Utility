using ScreenCastPresenter.Core;
using ScreenCastPresenter.UI;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenCastPresenter.Tests;

/// <summary>
/// From a user report: "I don't see the floating small window of what I'm presenting". Shown in a
/// window, the presentation is that small window, and "Keep the window on top" now keeps it in
/// front even when it shows its own screen. On a TV or the Zoom screen, a small live preview sits
/// in the corner of the presenter's screen instead.
/// </summary>
public class PreviewPlanTests
{
    [Theory]
    [InlineData(true, true, true, true, true)]    // a window on the TV: the preview shows
    [InlineData(false, true, true, true, false)]  // switched off
    [InlineData(true, false, true, true, false)]  // nothing shown
    [InlineData(true, true, false, true, false)]  // shown in a window: that window is the preview
    [InlineData(true, true, true, false, false)]  // a whole screen: what the presenter is looking at anyway
    public void It_shows_while_a_window_fills_a_TV_or_the_Zoom_screen(bool on, bool presenting, bool elsewhere, bool window, bool wanted) =>
        Assert.Equal(wanted, PreviewPlan.Wanted(on, presenting, elsewhere, window));

    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, false, false, false, true)]
    [InlineData(false, true, false, false, true)]
    [InlineData(false, false, true, false, true)]
    [InlineData(false, false, false, true, true)]
    public void It_never_shows_a_live_picture_the_audience_isnt_seeing(bool blank, bool held, bool frozen, bool minimised, bool dark) =>
        Assert.Equal(dark, PreviewPlan.Dark(blank, held, frozen, minimised));

    [Fact]
    public void It_starts_in_the_bottom_right_corner_and_a_spot_on_the_TV_isnt_kept()
    {
        var work = new Rectangle(0, 0, 1920, 1152);
        var size = new Size(268, 176);
        Point spot = PreviewPlan.DefaultSpot(work, size, 16);
        Assert.Equal(new Point(1920 - 268 - 16, 1152 - 176 - 16), spot);
        Assert.True(PreviewPlan.Fits(new Rectangle(spot, size), [work]));
        Assert.True(PreviewPlan.Fits(new Rectangle(new Point(1700, 100), size), [work]));  // mostly on it (82%)
        Assert.False(PreviewPlan.Fits(new Rectangle(new Point(1800, 100), size), [work])); // less than half on it
        Assert.False(PreviewPlan.Fits(new Rectangle(new Point(2000, 100), size), [work])); // on the TV beside it
        Assert.False(PreviewPlan.Fits(new Rectangle(spot, size), []));
    }

    [Theory]
    [InlineData(true, true, false)]   // "Keep the window on top" (the default): stays in front
    [InlineData(true, false, true)]   // switched off: steps behind your work, as in rev 11
    [InlineData(false, false, false)] // a window meetings can share never steps behind
    [InlineData(false, true, false)]
    public void A_private_preview_steps_behind_only_without_keep_on_top(bool privatePreview, bool keepOnTop, bool applies) =>
        Assert.Equal(applies, FloatingStepBack.Applies(privatePreview, keepOnTop));

    [Fact]
    public void It_is_on_by_default_and_in_the_tray_and_search_while_on_a_TV()
    {
        Assert.True(new AppSettings().ShowPreview);
        Assert.True(new AppSettings().FloatingOnTop);
        IReadOnlyList<MenuEntry> onTv = TrayMenuPlan.Build(new TrayMenuState { Session = SessionState.Presenting, PreviewOn = true });
        Assert.Contains(onTv, e => e is { Text: "Small preview on my screen", Command: "preview", Checked: true });
        IReadOnlyList<MenuEntry> inWindow = TrayMenuPlan.Build(new TrayMenuState { Session = SessionState.Presenting, WindowChosen = true });
        Assert.DoesNotContain(inWindow, e => e.Command == "preview");
        Assert.NotNull(ShortcutCatalog.Find("preview"));
        Assert.True(TrayMenuPlan.IsKnownCommand("preview"));
    }
}

[Collection(DesktopWindowsCollection.Name)]
public class PresenterPreviewWindowTests
{
    private const uint WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;

    [Fact]
    public void It_shows_the_window_live_goes_dark_when_the_audience_cant_see_it_and_never_takes_focus()
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var shown = new Form { Text = "Preview source", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(40, 40, 400, 300), ShowInTaskbar = false };
        shown.Show();
        using var preview = new PresenterPreview { Location = new Point(500, 40) };
        preview.SetState(new PreviewState(shown.Handle, null, "Showing on TV · Preview source", Dark: false));
        preview.Show();
        Application.DoEvents();

        Assert.True(preview.ShowsLivePicture, "a live picture of the window");
        Assert.Equal(preview.Measure(), preview.Size);

        preview.SetState(new PreviewState(shown.Handle, null, "TV is blank", Dark: true));
        Assert.False(preview.ShowsLivePicture, "blank on the TV: no live picture here either");
        preview.SetState(new PreviewState(shown.Handle, new Rectangle(0, 0, 200, 100), "Showing on TV · part of it", Dark: false));
        Assert.True(preview.ShowsLivePicture);

        var ex = (WINDOW_EX_STYLE)PInvoke.GetWindowLong((HWND)preview.Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        Assert.True(ex.HasFlag(WINDOW_EX_STYLE.WS_EX_TOPMOST), "on top of the presenter's work");
        Assert.True(ex.HasFlag(WINDOW_EX_STYLE.WS_EX_NOACTIVATE), "a click never takes focus");
        Assert.True(ex.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW), "out of Alt+Tab");
        Assert.True(Interop.DwmHelpers.IsExcludedFromCapture((HWND)preview.Handle), "meetings and recordings never see it");

        int clicked = 0, closed = 0;
        preview.Clicked += (_, _) => clicked++;
        preview.CloseClicked += (_, _) => closed++;
        Click(preview, Centre(preview.PictureBounds));
        Click(preview, Centre(preview.CloseBounds));
        Assert.Equal(1, clicked);
        Assert.Equal(1, closed);

        preview.Hide();
        Assert.False(preview.ShowsLivePicture, "no live preview while hidden");
    }

    private static Point Centre(Rectangle r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);

    private static void Click(Control control, Point client)
    {
        nint lParam = (client.Y << 16) | (client.X & 0xFFFF);
        PInvoke.SendMessage((HWND)control.Handle, WM_LBUTTONDOWN, 1, lParam);
        PInvoke.SendMessage((HWND)control.Handle, WM_LBUTTONUP, 0, lParam);
    }
}
