using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenCastPresenter.Interop;

/// <summary>A camera, by Windows' id for it and its name (FR-68).</summary>
/// <param name="BuiltIn">Built into the PC, facing the presenter (a laptop's own camera): Windows says it's on the front panel.</param>
internal sealed record CameraDevice(string Id, string Name, bool BuiltIn = false);

/// <summary>
/// Something the user can present: a window (<see cref="Handle"/>), a whole screen
/// (<see cref="Screen"/>, FR-02) or a camera (<see cref="Camera"/>, FR-68), optionally cropped
/// (<see cref="Crop"/>, FR-04).
/// </summary>
internal sealed record SourceWindow(nint Handle, string Title, string AppName, bool IsMinimized)
{
    /// <summary>The app name a camera is listed under.</summary>
    public const string CameraApp = "Camera";

    /// <summary>Set for a whole-screen source; then <see cref="Handle"/> is 0.</summary>
    public DisplayMonitor? Screen { get; init; }

    /// <summary>Set for a camera (a webcam or document camera); then <see cref="Handle"/> is 0 and there's nothing on screen.</summary>
    public CameraDevice? Camera { get; init; }

    public bool IsCamera => Camera is not null;

    /// <summary>The app name a picture is listed under.</summary>
    public const string PictureApp = "Picture";

    /// <summary>Set for a picture file (FR-103); then <see cref="Handle"/> is 0 and there's nothing on screen.</summary>
    public string? Picture { get; init; }

    public bool IsPicture => Picture is not null;

    /// <summary>Set for a video file (FR-116); then <see cref="Handle"/> is 0 and there's nothing on screen.</summary>
    public string? Video { get; init; }

    public bool IsVideo => Video is not null;

    /// <summary>Set for a page of a PDF (FR-115): the PDF's path; <see cref="Picture"/> is the page made into a picture.</summary>
    public string? Document { get; init; }

    /// <summary>The page shown, from 1, and how many there are (a PDF).</summary>
    public int Page { get; init; }
    public int Pages { get; init; }

    public bool IsDocument => Document is not null;

    /// <summary>The whiteboard (FR-117): a blank board shown as a picture, drawn on from the presenter's own screen.</summary>
    public bool IsBoard { get; init; }

    /// <summary>The room sign (FR-125): the room's bookings made into a picture, kept up to date.</summary>
    public bool IsRoomSign { get; init; }

    /// <summary>
    /// A crop made for the presenter rather than chosen by them: a whole screen's part clear of its
    /// taskbar (FR-112), or a browser's page without its tabs and address bar (FR-133). A crop the
    /// presenter chooses is kept inside it; when the crop is exactly this, "all of it" is showing.
    /// </summary>
    public Core.CropRegion? AutoCrop { get; init; }

    /// <summary>The crop the presenter chose, not counting <see cref="AutoCrop"/>.</summary>
    public Core.CropRegion? ChosenCrop => AutoCrop is not null && Crop == AutoCrop ? null : Crop;

    /// <summary>A camera, a picture or a video: its picture isn't on the presenter's screen (nothing to point at, crop by dragging, or hide by dragging).</summary>
    public bool IsOffScreen => IsCamera || IsPicture || IsVideo;

    /// <summary>A window: something on the presenter's screen with a handle (not a whole screen, not a camera, not a picture, not a video).</summary>
    public bool IsWindow => Screen is null && Camera is null && Picture is null && Video is null;

    /// <summary>The part of the source to show; null shows all of it.</summary>
    public Core.CropRegion? Crop { get; init; }

    public bool IsScreen => Screen is not null;

    /// <summary>Same window or same screen, whatever the crop or title.</summary>
    public bool IsSameSource(SourceWindow? other) =>
        other is not null && (IsScreen ? other.Screen?.DeviceName == Screen!.DeviceName && other.IsScreen
            : IsCamera ? other.Camera?.Id == Camera!.Id
            : IsPicture ? string.Equals(other.Picture, Picture, StringComparison.OrdinalIgnoreCase)
            : IsVideo ? string.Equals(other.Video, Video, StringComparison.OrdinalIgnoreCase)
            : other.IsWindow && other.Handle == Handle);

    /// <summary>A video file (FR-116); <paramref name="title"/> defaults to its file name.</summary>
    public static SourceWindow ForVideo(string path, string? title = null) =>
        new(0, title is { Length: > 0 } ? title : Core.VideoSource.Name(path), Core.VideoSource.App, false) { Video = path };

    public static SourceWindow ForScreen(DisplayMonitor screen) =>
        new(0, $"{screen.Name} · {screen.ShortName}", "Screen", false) { Screen = screen };

    public static SourceWindow ForCamera(CameraDevice camera) =>
        new(0, camera.Name.Length > 0 ? camera.Name : "Camera", CameraApp, false) { Camera = camera };

    /// <summary>A picture file; <paramref name="title"/> defaults to its file name.</summary>
    public static SourceWindow ForPicture(string path, string? title = null) =>
        new(0, title is { Length: > 0 } ? title : Core.PictureSource.Name(path), PictureApp, false) { Picture = path };

    public override string ToString() => Title;
}

/// <summary>Raw facts about a top-level window, gathered once so the filter can be a pure (testable) function.</summary>
internal readonly record struct WindowCandidate(
    nint Handle,
    string Title,
    uint ProcessId,
    WINDOW_EX_STYLE ExStyle,
    bool IsVisible,
    bool IsCloaked,
    bool HasOwner,
    bool IsShellWindow,
    bool IsMinimized,
    int Width,
    int Height);

internal static class WindowFilter
{
    /// <summary>
    /// Roughly the same rules Alt+Tab uses (FR-01): visible, not cloaked, has a title, is not a
    /// tool or owned popup window (unless it forces itself onto the taskbar with WS_EX_APPWINDOW),
    /// and is not one of SCP's own windows, which also keeps the output window out of the list (FR-14).
    /// </summary>
    public static bool IsPresentable(in WindowCandidate w, uint ownProcessId)
    {
        if (!w.IsVisible || w.IsCloaked || w.IsShellWindow) return false;
        if (w.ProcessId == ownProcessId) return false;
        if (string.IsNullOrWhiteSpace(w.Title)) return false;
        if (!w.IsMinimized && (w.Width <= 0 || w.Height <= 0)) return false;

        bool forcedOnTaskbar = w.ExStyle.HasFlag(WINDOW_EX_STYLE.WS_EX_APPWINDOW);
        if (forcedOnTaskbar) return true;

        if (w.ExStyle.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW)) return false;
        if (w.ExStyle.HasFlag(WINDOW_EX_STYLE.WS_EX_NOACTIVATE)) return false;
        return !w.HasOwner;
    }
}

internal static class WindowEnumerator
{
    /// <summary>Presentable windows in z-order (most recently used first).</summary>
    public static List<SourceWindow> GetPresentableWindows()
    {
        var handles = new List<HWND>();
        PInvoke.EnumWindows((hwnd, _) =>
        {
            handles.Add(hwnd);
            return true;
        }, default);

        uint ownPid = (uint)Environment.ProcessId;
        HWND shell = PInvoke.GetShellWindow();
        var appNames = new Dictionary<uint, string>();
        var result = new List<SourceWindow>();

        foreach (HWND hwnd in handles)
        {
            if (!PInvoke.IsWindowVisible(hwnd)) continue; // cheap early-out; most windows are hidden

            WindowCandidate c = Describe(hwnd, shell);
            if (!WindowFilter.IsPresentable(c, ownPid)) continue;
            result.Add(ToSource(c, appNames));
        }
        return result;
    }

    /// <summary>
    /// Every visible top-level window on screen, front to back, with what clicking it would show
    /// (FR-05). SCP's own windows (the click layer, the outline, the output) and click-through
    /// overlays are left out: a click never lands on them. Minimised and cloaked windows aren't on screen.
    /// </summary>
    public static List<Core.PickTarget> GetPickTargets()
    {
        var handles = new List<HWND>();
        PInvoke.EnumWindows((hwnd, _) =>
        {
            handles.Add(hwnd);
            return true;
        }, default);

        uint ownPid = (uint)Environment.ProcessId;
        HWND shell = PInvoke.GetShellWindow();
        var appNames = new Dictionary<uint, string>();
        var roots = new Dictionary<nint, SourceWindow?>();
        var result = new List<Core.PickTarget>();
        foreach (HWND hwnd in handles)
        {
            if (!PInvoke.IsWindowVisible(hwnd) || PInvoke.IsIconic(hwnd) || DwmHelpers.IsCloaked(hwnd)) continue;
            PInvoke.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == ownPid) continue;
            var ex = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
            if (ex.HasFlag(WINDOW_EX_STYLE.WS_EX_TRANSPARENT)) continue; // clicks pass through it
            Rectangle bounds = DwmHelpers.GetVisibleBounds(hwnd);
            if (bounds.Width <= 0 || bounds.Height <= 0) continue;

            HWND root = PInvoke.GetAncestor(hwnd, GET_ANCESTOR_FLAGS.GA_ROOTOWNER);
            if (root.IsNull) root = hwnd;
            if (!roots.TryGetValue(root, out SourceWindow? window))
            {
                WindowCandidate c = Describe(root, shell);
                window = PInvoke.IsWindowVisible(root) && WindowFilter.IsPresentable(c, ownPid) ? ToSource(c, appNames) : null;
                roots[root] = window;
            }
            result.Add(new Core.PickTarget(window, bounds));
        }
        return result;
    }

    /// <summary>
    /// Every top-level window that is on screen right now (visible, not minimised, not cloaked),
    /// front to back, with its program name: main windows, dialogs, pop-ups and tool windows alike.
    /// For the never-show check (NeverShow): a password manager's pop-up counts as much as its
    /// main window. SCP's own windows are left out. <paramref name="names"/> caches program names
    /// between calls (a process keeps its name).
    /// </summary>
    public static List<Core.VisibleWindow> GetVisibleWindows(Dictionary<uint, string> names)
    {
        var handles = new List<HWND>();
        PInvoke.EnumWindows((hwnd, _) =>
        {
            handles.Add(hwnd);
            return true;
        }, default);

        uint ownPid = (uint)Environment.ProcessId;
        var result = new List<Core.VisibleWindow>();
        foreach (HWND hwnd in handles)
        {
            if (!PInvoke.IsWindowVisible(hwnd) || PInvoke.IsIconic(hwnd) || DwmHelpers.IsCloaked(hwnd)) continue;
            PInvoke.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == ownPid) continue;
            // The visible frame, not GetWindowRect: its invisible resize border reaches a few
            // pixels onto a neighbouring screen and would blank that screen for nothing.
            Rectangle bounds = DwmHelpers.GetVisibleBounds(hwnd);
            if (bounds.Width <= 0 || bounds.Height <= 0) continue;
            uint app = AppProcessId(hwnd, pid);
            if (!names.TryGetValue(app, out string? name))
            {
                name = GetAppName(app);
                names[app] = name;
            }
            result.Add(new Core.VisibleWindow(hwnd, name, bounds));
        }
        return result;
    }

    /// <summary>
    /// The top-level window the user is working in, if it can be presented (used by "Show the
    /// window I am in"). Returns null for SCP's own windows, the desktop and the taskbar.
    /// </summary>
    public static SourceWindow? GetActiveWindow()
    {
        HWND foreground = PInvoke.GetForegroundWindow();
        if (foreground.IsNull) return null;
        HWND root = PInvoke.GetAncestor(foreground, GET_ANCESTOR_FLAGS.GA_ROOTOWNER);
        if (root.IsNull) root = foreground;

        WindowCandidate c = Describe(root, PInvoke.GetShellWindow());
        if (!PInvoke.IsWindowVisible(root)) return null;
        return WindowFilter.IsPresentable(c, (uint)Environment.ProcessId) ? ToSource(c, new()) : null;
    }

    /// <summary>The top-level window the user is working in (its root owner), or 0.</summary>
    public static nint ForegroundRoot()
    {
        HWND foreground = PInvoke.GetForegroundWindow();
        if (foreground.IsNull) return 0;
        HWND root = PInvoke.GetAncestor(foreground, GET_ANCESTOR_FLAGS.GA_ROOTOWNER);
        return root.IsNull ? foreground : root;
    }

    /// <summary>Re-reads a window's title and state, or null if it no longer exists.</summary>
    public static SourceWindow? Refresh(SourceWindow window)
    {
        var hwnd = (HWND)window.Handle;
        if (!PInvoke.IsWindow(hwnd)) return null;
        return window with { Title = GetTitle(hwnd) is { Length: > 0 } t ? t : window.Title, IsMinimized = PInvoke.IsIconic(hwnd) };
    }

    public static bool IsAlive(nint hwnd) => PInvoke.IsWindow((HWND)hwnd);

    /// <summary>
    /// The top-level window the pointer is over at <paramref name="point"/> (what a click would
    /// land on), or 0. SCP's click-through overlays (the outline) are passed through.
    /// </summary>
    public static nint RootAt(Point point)
    {
        HWND hit = PInvoke.WindowFromPoint(point);
        if (hit.IsNull) return 0;
        HWND root = PInvoke.GetAncestor(hit, GET_ANCESTOR_FLAGS.GA_ROOT);
        return root.IsNull ? hit : root;
    }

    public static bool IsMinimized(nint hwnd) => PInvoke.IsIconic((HWND)hwnd);

    /// <summary>
    /// Brings a window to the front, restoring it if minimised. Works because it runs in response
    /// to the user clicking SCP (Windows only lets the app that got the last input do this).
    /// </summary>
    public static bool BringToFront(nint hwnd)
    {
        var h = (HWND)hwnd;
        if (!PInvoke.IsWindow(h)) return false;
        if (PInvoke.IsIconic(h)) PInvoke.ShowWindow(h, SHOW_WINDOW_CMD.SW_RESTORE);
        return PInvoke.SetForegroundWindow(h);
    }

    /// <summary>
    /// Puts a top-most window at the top of the top-most windows, without activating, moving or
    /// resizing it. For a floating bar or palette that must stay above one of our own top-most
    /// layers (the drawing layer) after that layer is activated, which lifts it above them.
    /// </summary>
    public static void RaiseTopMost(nint hwnd)
    {
        var h = (HWND)hwnd;
        if (!PInvoke.IsWindow(h)) return;
        const SET_WINDOW_POS_FLAGS Flags = SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE |
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER;
        PInvoke.SetWindowPos(h, (HWND)(nint)(-1), 0, 0, 0, 0, Flags); // HWND_TOPMOST
    }

    /// <summary>
    /// Makes <paramref name="hwnd"/> the foreground window and activates it, even when another
    /// process holds the foreground. After one of our own top-most windows (a drawing layer, an
    /// overlay) closes, our process is usually no longer the foreground process, and Windows then
    /// refuses a plain <c>SetForegroundWindow</c>. The quick-actions panel closes itself the moment
    /// it loses activation, so without this it would flash open and vanish on the first click, and
    /// the next action would seem to do nothing. Briefly sharing input state with the thread that
    /// owns the current foreground window lifts that restriction.
    /// </summary>
    public static void ForceForeground(nint hwnd)
    {
        var h = (HWND)hwnd;
        if (!PInvoke.IsWindow(h)) return;
        HWND fore = PInvoke.GetForegroundWindow();
        uint mine = PInvoke.GetCurrentThreadId();
        uint theirs = fore.IsNull ? 0 : PInvoke.GetWindowThreadProcessId(fore, out _);
        bool attached = theirs != 0 && theirs != mine && PInvoke.AttachThreadInput(theirs, mine, true);
        try
        {
            PInvoke.BringWindowToTop(h);
            PInvoke.SetForegroundWindow(h);
        }
        finally
        {
            if (attached) PInvoke.AttachThreadInput(theirs, mine, false);
        }
    }

    /// <summary>The process behind a window, looking through the UWP frame host to the real app; 0 if gone.</summary>
    public static uint ProcessOf(nint hwnd)
    {
        if (PInvoke.GetWindowThreadProcessId((HWND)hwnd, out uint pid) == 0) return 0;
        return AppProcessId((HWND)hwnd, pid);
    }

    /// <summary>The client area in screen coordinates (physical pixels); empty if the window is gone.</summary>
    public static Rectangle ClientBoundsOnScreen(nint hwnd)
    {
        var h = (HWND)hwnd;
        if (!PInvoke.GetClientRect(h, out RECT r)) return Rectangle.Empty;
        var origin = new Point(0, 0);
        if (!PInvoke.ClientToScreen(h, ref origin)) return Rectangle.Empty;
        return new Rectangle(origin.X, origin.Y, r.right - r.left, r.bottom - r.top);
    }

    /// <summary>Client-area size in physical pixels (what a client-only DWM thumbnail shows). No message is sent.</summary>
    public static Size ClientSize(nint hwnd) =>
        PInvoke.GetClientRect((HWND)hwnd, out RECT r) ? new Size(r.right - r.left, r.bottom - r.top) : Size.Empty;

    private static SourceWindow ToSource(in WindowCandidate c, Dictionary<uint, string> appNames)
    {
        uint pid = AppProcessId((HWND)c.Handle, c.ProcessId);
        if (!appNames.TryGetValue(pid, out string? app))
        {
            app = GetAppName(pid);
            appNames[pid] = app;
        }
        return new SourceWindow(c.Handle, c.Title, app, c.IsMinimized);
    }

    private static WindowCandidate Describe(HWND hwnd, HWND shell)
    {
        PInvoke.GetWindowThreadProcessId(hwnd, out uint pid);
        PInvoke.GetWindowRect(hwnd, out RECT rect);
        return new WindowCandidate(
            Handle: hwnd,
            Title: GetTitle(hwnd),
            ProcessId: pid,
            ExStyle: (WINDOW_EX_STYLE)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE),
            IsVisible: true,
            IsCloaked: DwmHelpers.IsCloaked(hwnd),
            HasOwner: !PInvoke.GetWindow(hwnd, GET_WINDOW_CMD.GW_OWNER).IsNull,
            IsShellWindow: hwnd == shell,
            IsMinimized: PInvoke.IsIconic(hwnd),
            Width: rect.right - rect.left,
            Height: rect.bottom - rect.top);
    }

    /// <summary>
    /// InternalGetWindowText reads the stored caption without sending a message to the window,
    /// so a hung app can never freeze the picker (GetWindowText/GetWindowTextLength can block).
    /// </summary>
    private static string GetTitle(HWND hwnd)
    {
        Span<char> buffer = stackalloc char[512];
        int copied = PInvoke.InternalGetWindowText(hwnd, buffer);
        return copied > 0 ? new string(buffer[..copied]) : string.Empty;
    }

    /// <summary>
    /// Store (UWP) apps live inside an ApplicationFrameHost window owned by another process; the
    /// real app is the process that owns the child CoreWindow. Use that for the app name.
    /// </summary>
    private static uint AppProcessId(HWND hwnd, uint framePid)
    {
        Span<char> cls = stackalloc char[64];
        int length = PInvoke.GetClassName(hwnd, cls);
        if (!cls[..Math.Max(length, 0)].SequenceEqual("ApplicationFrameWindow")) return framePid;

        uint appPid = framePid;
        PInvoke.EnumChildWindows(hwnd, (child, _) =>
        {
            PInvoke.GetWindowThreadProcessId(child, out uint pid);
            if (pid != framePid)
            {
                appPid = pid;
                return false; // stop
            }
            return true;
        }, default);
        return appPid;
    }

    /// <summary>Executable name without extension, e.g. "notepad". Avoids Process.GetProcessById, which snapshots every process.</summary>
    private static string GetAppName(uint pid)
    {
        using var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsInvalid) return "App";

        Span<char> path = stackalloc char[1024];
        uint size = (uint)path.Length;
        if (!PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, ref size))
            return "App";
        return Path.GetFileNameWithoutExtension(path[..(int)size].ToString());
    }
}
