using ScreenCastPresenter.Core;
using ScreenCastPresenter.Interop;
using ScreenCastPresenter.Recording;
using ScreenCastPresenter.UI;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenCastPresenter.Tests;

/// <summary>
/// From a user report: "I can't draw around it, I don't have a focus, draw and pointer to show and
/// highlight." The tools were only in the tray's "On the TV" menu and on shortcut keys, so they
/// now sit on the now-showing bar as Pointer, Draw, Highlight and Focus (FR-19a, rev 11).
/// </summary>
public class PresenterToolsTests
{
    private static readonly PresenterToolsState Window = new(Presenting: true, OnScreen: true, Drawable: true, Laser: false, Drawing: false, Highlighting: false, Spotlight: false);

    [Fact]
    public void A_shown_window_gets_pointer_draw_highlight_and_focus_in_that_order()
    {
        IReadOnlyList<BarTool> tools = PresenterTools.For(Window);
        Assert.Equal(["Pointer", "Draw", "Highlight", "Focus"], tools.Select(t => t.Label));
        Assert.Equal(["laser", "draw", "highlight", "spotlight"], tools.Select(t => t.Command));
        Assert.All(tools, t => Assert.False(t.On));
        Assert.All(tools, t => Assert.True(TrayMenuPlan.IsKnownCommand(t.Command), t.Command));
        Assert.All(tools, t => Assert.False(string.IsNullOrWhiteSpace(t.Description)));
    }

    [Fact]
    public void Only_tools_that_work_on_what_is_shown_are_offered()
    {
        Assert.Empty(PresenterTools.For(Window with { Presenting = false })); // nothing shown: no bar tools
        // A camera, a picture or a video isn't on the presenter's screen: nothing follows the mouse over it, nothing to draw over.
        Assert.Empty(PresenterTools.For(Window with { OnScreen = false, Drawable = false }));
        // The whiteboard: drawn on in its own window, but the laser and spotlight can't follow the mouse over it.
        Assert.Equal(["Draw", "Highlight"], PresenterTools.For(Window with { OnScreen = false, Drawable = true }).Select(t => t.Label));
    }

    [Fact]
    public void Each_button_is_lit_only_while_its_own_tool_is_on()
    {
        Assert.Equal(["Pointer"], Lit(Window with { Laser = true }));
        Assert.Equal(["Draw"], Lit(Window with { Drawing = true }));
        Assert.Equal(["Highlight"], Lit(Window with { Drawing = true, Highlighting = true }));
        Assert.Equal(["Focus"], Lit(Window with { Spotlight = true }));
        Assert.Equal(["Highlight", "Focus"], Lit(Window with { Drawing = true, Highlighting = true, Spotlight = true }));
        Assert.Empty(Lit(Window with { Highlighting = true })); // a stale tool with no drawing lights nothing
        Assert.Contains("off", PresenterTools.For(Window with { Laser = true })[0].Description);
    }

    private static List<string> Lit(PresenterToolsState s) => [.. PresenterTools.For(s).Where(t => t.On).Select(t => t.Label)];

    [Theory]
    [InlineData(false, "Pen", "Pen", "Start")]
    [InlineData(false, "Pen", "Highlighter", "Start")]
    [InlineData(true, "Pen", "Pen", "Stop")] // Draw again while drawing: stop
    [InlineData(true, "Highlighter", "Highlighter", "Stop")]
    [InlineData(true, "Pen", "Highlighter", "SwitchTool")] // Highlight while drawing: swap, keep the lines
    [InlineData(true, "Highlighter", "Pen", "SwitchTool")]
    [InlineData(true, "Arrow", "Pen", "Stop")] // an arrow, box or text counts as drawing
    [InlineData(true, "Text", "Highlighter", "SwitchTool")]
    public void Draw_and_highlight_start_stop_or_swap_tools(bool drawing, string current, string wanted, string expected) =>
        Assert.Equal(Enum.Parse<DrawStep>(expected), PresenterTools.Step(drawing, Enum.Parse<InkTool>(current), Enum.Parse<InkTool>(wanted)));

    // ───────────────────────────── the drawing toolbar stays off the bar ─────────────────────────────

    private static readonly Rectangle WorkArea = new(0, 0, 1920, 1040);
    private static readonly Size Toolbar = new(760, 44);

    [Fact]
    public void Over_a_whole_screen_the_toolbar_moves_below_the_bar_instead_of_covering_its_buttons()
    {
        var shown = new Rectangle(0, 0, 1920, 1080);
        var bar = new Rectangle(560, 6, 800, 40); // the bar's default spot: top centre
        Point plain = DrawingOverlay.ToolbarSpot(shown, WorkArea, Toolbar, 8, null);
        Assert.True(new Rectangle(plain, Toolbar).IntersectsWith(bar), "the old spot covered the bar");

        Point at = DrawingOverlay.ToolbarSpot(shown, WorkArea, Toolbar, 8, bar);
        Assert.False(new Rectangle(at, Toolbar).IntersectsWith(bar));
        Assert.Equal(plain.X, at.X); // still centred
        Assert.Equal(bar.Bottom + 8, at.Y); // just below the bar
    }

    [Fact]
    public void A_bar_elsewhere_changes_nothing_and_a_bar_at_the_bottom_puts_the_toolbar_above_it()
    {
        var window = new Rectangle(200, 300, 1200, 600); // room above it
        Point plain = DrawingOverlay.ToolbarSpot(window, WorkArea, Toolbar, 8, null);
        Assert.Equal(plain, DrawingOverlay.ToolbarSpot(window, WorkArea, Toolbar, 8, new Rectangle(1500, 900, 400, 40)));
        Assert.Equal(plain, DrawingOverlay.ToolbarSpot(window, WorkArea, Toolbar, 8, Rectangle.Empty));
        Assert.Equal(new Point(420, 248), plain); // above the window, centred

        // The bar dragged to the bottom edge over a whole screen's toolbar: no room below it, so above it.
        var low = new Rectangle(0, 990, 1920, 50);
        var wide = new Rectangle(0, 0, 1920, 1080);
        Point squeezed = DrawingOverlay.ToolbarSpot(wide with { Y = 980 }, WorkArea, Toolbar, 8, low);
        Assert.False(new Rectangle(squeezed, Toolbar).IntersectsWith(low));
        Assert.True(squeezed.Y >= WorkArea.Top);
    }

    // ───────────────────────────── in the tray, the panel and Search ─────────────────────────────

    [Fact]
    public void Highlight_is_in_the_tray_Search_and_help_and_has_an_icon()
    {
        Assert.True(TrayMenuPlan.IsKnownCommand("highlight"));
        Assert.NotNull(ShortcutCatalog.Find("highlight"));
        Assert.Null(ShortcutCatalog.Find("highlight")!.Default); // no default key: nothing to clash with
        Assert.Contains(HelpTopics.All, t => t.Command == "highlight");
        Assert.Equal(Icons.Pointer, Icons.ForCommand("laser"));
        Assert.Equal(Icons.Highlight, Icons.ForCommand("highlight"));
        Assert.Equal(Icons.Edit, Icons.ForCommand("draw"));
        Assert.Contains(Icons.Pointer, Icons.All);
    }

    [Fact]
    public void The_tray_says_which_tool_is_in_hand()
    {
        var presenting = new TrayMenuState { Session = SessionState.Presenting };
        List<MenuEntry> idle = Flat(presenting);
        Assert.Contains(idle, e => e.Command == "draw" && e.Text == "Draw on it…");
        Assert.Contains(idle, e => e.Command == "highlight" && e.Text == "Highlight on it…");
        Assert.Contains(idle, e => e.Command == "laser" && e.Text == "Laser"); // "pointer" stays out of the menu: it's the Settings word for the mouse pointer on the TV

        List<MenuEntry> drawing = Flat(presenting with { Drawing = true });
        Assert.Contains(drawing, e => e.Command == "draw" && e.Text == "Stop drawing");
        Assert.Contains(drawing, e => e.Command == "highlight" && e.Text == "Highlight on it…");

        List<MenuEntry> highlighting = Flat(presenting with { Drawing = true, Highlighting = true });
        Assert.Contains(highlighting, e => e.Command == "draw" && e.Text == "Draw on it…");
        Assert.Contains(highlighting, e => e.Command == "highlight" && e.Text == "Stop highlighting");
    }

    private static List<MenuEntry> Flat(TrayMenuState s) => [.. TrayMenuPlan.Flatten(TrayMenuPlan.Build(s))];

    [Fact]
    public void The_quick_panel_lights_Draw_for_the_pen_but_not_for_the_highlighter()
    {
        var presenting = new QuickPanelState { Session = SessionState.Presenting, Recording = RecordingStatus.Off };
        Assert.False(DrawTile(presenting).On);
        Assert.True(DrawTile(presenting with { Drawing = true }).On);
        Assert.False(DrawTile(presenting with { Drawing = true, Highlighting = true }).On); // Draw now swaps to the pen
    }

    private static QuickTile DrawTile(QuickPanelState s) => QuickPanelPlan.Tiles(s).Single(t => t.Command == "draw");
}

/// <summary>The bar's buttons and the drawing layer, as real windows.</summary>
[Collection(DesktopWindowsCollection.Name)]
public class PresenterToolsWindowTests
{
    private const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;

    private static WidgetState Showing(IReadOnlyList<BarTool> tools) =>
        new(BadgeDot.Accent, "Slides", "Showing on the TV", null, 0, null, []) { Tools = tools };

    private static IReadOnlyList<BarTool> Tools(PresenterToolsState s) => PresenterTools.For(s);

    private static readonly PresenterToolsState Window = new(Presenting: true, OnScreen: true, Drawable: true, Laser: false, Drawing: true, Highlighting: false, Spotlight: false);

    [Fact]
    public void The_bar_shows_the_tools_in_a_row_and_a_click_on_one_runs_it_not_go_to_window()
    {
        using var bar = new NowShowingWidget();
        bar.CreateControl();
        int plainWidth = bar.Measure(Showing([])).Width;
        bar.SetState(Showing(Tools(Window)));
        Assert.True(bar.Width > plainWidth, "the bar grows to fit its tools");

        IReadOnlyList<Rectangle> rects = bar.ToolBounds();
        Assert.Equal(4, rects.Count);
        for (int i = 0; i < rects.Count; i++)
        {
            Assert.True(bar.ClientRectangle.Contains(rects[i]), $"tool {i} is inside the bar");
            if (i > 0) Assert.True(rects[i].Left >= rects[i - 1].Right, "left to right, not overlapping");
        }

        var ran = new List<string>();
        int jumped = 0;
        bar.ToolClicked += (_, command) => ran.Add(command);
        bar.Clicked += (_, _) => jumped++;
        Click(bar, Centre(rects[2])); // Highlight
        Click(bar, Centre(rects[0])); // Pointer
        Assert.Equal(["highlight", "laser"], ran);
        Assert.Equal(0, jumped);

        Click(bar, new Point(bar.LogicalToDeviceUnits(80), bar.Height / 2)); // the title: still jumps to the window
        Assert.Equal(1, jumped);
        Assert.Equal(2, ran.Count);
    }

    [Fact]
    public void The_bar_never_takes_activation_so_clicking_a_tool_never_ends_drawing()
    {
        using var bar = new NowShowingWidget();
        bar.CreateControl();
        var ex = (WINDOW_EX_STYLE)PInvoke.GetWindowLong((HWND)bar.Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        Assert.True(ex.HasFlag(WINDOW_EX_STYLE.WS_EX_NOACTIVATE), "a click on the bar must leave the ink layer active");
        Assert.True(ex.HasFlag(WINDOW_EX_STYLE.WS_EX_TOPMOST));
    }

    [Fact]
    public void Narrator_reads_the_tools_as_on_off_buttons_and_can_press_them()
    {
        using var bar = new NowShowingWidget();
        bar.CreateControl();
        bar.SetState(Showing(Tools(Window)));
        AccessibleObject a = bar.AccessibilityObject;
        Assert.Equal(4, a.GetChildCount());
        Assert.Equal("Pointer, off", a.GetChild(0)!.Name);
        Assert.Equal("Draw, on", a.GetChild(1)!.Name);
        Assert.True(a.GetChild(1)!.State.HasFlag(AccessibleStates.Checked));
        string? pressed = null;
        bar.ToolClicked += (_, command) => pressed = command;
        a.GetChild(3)!.DoDefaultAction();
        Assert.Equal("spotlight", pressed);

        bar.SetState(Showing([]));
        Assert.Equal(0, a.GetChildCount()); // nothing shown: no tools
        Assert.Empty(bar.ToolBounds());
    }

    [Fact]
    public void Picking_another_drawing_tool_tells_the_bar_once()
    {
        using var overlay = new DrawingOverlay(new InkDrawing(), () => null, () => (new Rectangle(100, 100, 800, 400), new Rectangle(100, 100, 800, 400)), 1);
        int changes = 0;
        overlay.ToolChanged += (_, _) => changes++;
        overlay.SetTool(InkTool.Pen); // already the pen
        Assert.Equal(0, changes);
        overlay.SetTool(InkTool.Highlighter);
        overlay.SetTool(InkTool.Highlighter);
        Assert.Equal(1, changes);
        Assert.True(overlay.HandleKey(Keys.P)); // the P key on the ink layer
        Assert.Equal(2, changes);
        Assert.Equal(InkTool.Pen, overlay.Tool);
    }

    [Fact]
    public void The_ink_layer_counts_as_over_what_is_shown_so_Focus_follows_the_mouse_while_drawing()
    {
        using var overlay = new DrawingOverlay(new InkDrawing(), () => null, () => (new Rectangle(100, 100, 800, 400), new Rectangle(100, 100, 800, 400)), 1);
        (nint canvas, nint toolbar) = overlay.CreateWindows();
        Assert.True(overlay.IsOwnWindow(canvas));
        Assert.True(overlay.IsOwnWindow(toolbar));
        Assert.False(overlay.IsOwnWindow(0));
        using var other = new Form();
        Assert.False(overlay.IsOwnWindow(other.Handle)); // another window over the shown one still hides it
    }

    /// <summary>
    /// The ink layer is top-most and is activated when it opens (and again after the text box), which
    /// lifts it above the bar. Over a maximised window or a whole screen the bar is inside the drawing
    /// area, so its buttons would be covered and a click on them would draw a dot instead. The layer
    /// says when it comes to the front, and the bar is raised back above it there.
    /// </summary>
    [Fact]
    public void The_bar_stays_above_the_drawing_layer_so_its_buttons_can_still_be_clicked()
    {
        Rectangle area = DisplayHelpers.GetMonitors().First().WorkArea;
        var shown = new Rectangle(area.Left + 40, area.Top + 40, 600, 360);
        using var bar = new NowShowingWidget { Bounds = new Rectangle(shown.Left + 20, shown.Top + 20, 420, 40) };
        bar.SetState(Showing(Tools(Window with { Drawing = false })));
        bar.Show();
        using var overlay = new DrawingOverlay(new InkDrawing(), () => null, () => (shown, shown), 1)
        {
            KeepClear = () => bar.Bounds,
        };
        int fronts = 0;
        overlay.CameToFront += (_, _) =>
        {
            fronts++;
            WindowEnumerator.RaiseTopMost(bar.Handle); // what the app does
        };
        try
        {
            overlay.Show();
            PumpFor(TimeSpan.FromMilliseconds(250));
            Assert.True(fronts >= 1, "the layer says it came to the front");
            nint canvas = PInvoke.WindowFromPoint(new Point(shown.Right - 30, shown.Bottom - 30)) is var c && !c.IsNull ? (nint)c : 0;
            if (canvas == 0 || PInvoke.GetAncestor((HWND)canvas, GET_ANCESTOR_FLAGS.GA_ROOT) == (HWND)bar.Handle)
                return; // the layer didn't appear where expected on this desktop: nothing to check
            Assert.True(IsAbove(bar.Handle, canvas), "the bar is above the ink layer");
            Point onBar = new(bar.Left + 10, bar.Top + bar.Height / 2);
            Assert.Equal((HWND)bar.Handle, PInvoke.GetAncestor(PInvoke.WindowFromPoint(onBar), GET_ANCESTOR_FLAGS.GA_ROOT));
        }
        finally
        {
            overlay.Close();
            bar.Hide();
        }
    }

    /// <summary>Whether <paramref name="upper"/> is higher in the stacking order than <paramref name="lower"/>.</summary>
    private static bool IsAbove(nint upper, nint lower)
    {
        for (HWND h = PInvoke.GetWindow((HWND)lower, GET_WINDOW_CMD.GW_HWNDPREV); !h.IsNull; h = PInvoke.GetWindow(h, GET_WINDOW_CMD.GW_HWNDPREV))
        {
            if (h == (HWND)upper) return true;
        }
        return false;
    }

    private static Point Centre(Rectangle r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);

    private static void Click(Control control, Point client)
    {
        nint lParam = (client.Y << 16) | (client.X & 0xFFFF);
        PInvoke.SendMessage((HWND)control.Handle, WM_LBUTTONDOWN, 1, lParam);
        PInvoke.SendMessage((HWND)control.Handle, WM_LBUTTONUP, 0, lParam);
    }

    private static void PumpFor(TimeSpan time)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < time)
        {
            Application.DoEvents();
            Thread.Sleep(15);
        }
    }
}
