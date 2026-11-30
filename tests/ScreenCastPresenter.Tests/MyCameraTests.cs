using ScreenCastPresenter.Core;
using ScreenCastPresenter.Interop;
using Xunit.Abstractions;

namespace ScreenCastPresenter.Tests;

/// <summary>
/// A user request: "the integrated camera at the same time I present, so I present on the screen
/// and a window to my camera on the screen". "My camera" puts the camera small in a corner of what
/// the audience sees in one click: Camera on the now-showing bar, the tray, Search and help.
/// </summary>
public class MyCameraTests(ITestOutputHelper output)
{
    private static readonly CameraDevice Usb = new("usb", "Logitech BRIO"), Integrated = new("int", "Integrated Camera"),
        Front = new("front", "HD User Facing", BuiltIn: true), Obs = new("obs", "OBS Virtual Camera");

    [Fact]
    public void The_camera_used_last_comes_first_then_the_PCs_own()
    {
        Assert.Equal("usb", MyCamera.Choose([Integrated, Usb], "usb")?.Id);
        Assert.Equal("front", MyCamera.Choose([Usb, Front], null)?.Id);         // Windows says it's on the front panel
        Assert.Equal("int", MyCamera.Choose([Usb, Integrated], null)?.Id);      // or it's called "Integrated…"
        Assert.Equal("int", MyCamera.Choose([Usb, Integrated], "unplugged")?.Id); // the last one isn't there now
    }

    [Fact]
    public void A_real_camera_comes_before_a_virtual_one_and_none_is_none()
    {
        Assert.Equal("usb", MyCamera.Choose([Obs, Usb], null)?.Id);
        Assert.Equal("obs", MyCamera.Choose([Obs], null)?.Id); // only a virtual one: that one
        Assert.Null(MyCamera.Choose([], "usb"));
    }

    [Fact]
    public void Camera_is_on_the_bar_lit_while_on_and_not_when_a_camera_is_the_main_picture()
    {
        var state = new PresenterToolsState(Presenting: true, OnScreen: true, Drawable: true, Laser: false, Drawing: false, Highlighting: false, Spotlight: false, CameraAllowed: true);
        BarTool camera = Assert.Single(PresenterTools.For(state), t => t.Command == "camera");
        Assert.Equal("Camera", camera.Label);
        Assert.False(camera.On);
        Assert.True(Assert.Single(PresenterTools.For(state with { CameraOn = true }), t => t.Command == "camera").On);
        Assert.DoesNotContain(PresenterTools.For(state with { CameraAllowed = false }), t => t.Command == "camera");
        Assert.True(TrayMenuPlan.IsKnownCommand("camera"));
    }

    [Fact]
    public void It_is_in_the_tray_and_in_search_and_help()
    {
        IReadOnlyList<MenuEntry> menu = TrayMenuPlan.Build(new TrayMenuState { Session = SessionState.Presenting, CameraInCorner = true });
        MenuEntry entry = menu.Where(e => e.Children is not null).SelectMany(e => e.Children!).Single(e => e.Command == "camera");
        Assert.Equal("My camera in the corner", entry.Text);
        Assert.True(entry.Checked);
        Assert.NotNull(ShortcutCatalog.Find("camera"));
        Assert.Contains(HelpTopics.All, t => t.Command == "camera");
    }

    [Fact]
    public async Task This_PCs_cameras_are_listed_without_opening_any()
    {
        // Only lists them: no camera is opened, so its light stays off.
        List<CameraDevice> cameras = await Cameras.ListAsync(fresh: true);
        foreach (CameraDevice c in cameras) output.WriteLine($"{c.Name} (built in: {c.BuiltIn})");
        if (cameras.Count > 0) Assert.NotNull(MyCamera.Choose(cameras, null));
    }
}
