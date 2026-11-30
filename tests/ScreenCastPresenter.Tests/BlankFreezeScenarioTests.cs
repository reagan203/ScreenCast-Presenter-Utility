using ScreenCastPresenter.Core;
using ScreenCastPresenter.Interop;

namespace ScreenCastPresenter.Tests;

/// <summary>
/// "Make sure blank and unblank, freeze and unfreeze work under all scenarios." Every way the
/// picture can change around a blank or a freeze: windows and whole screens, both ways of showing,
/// dimming, words on the black screen, a browser on another page, minimising, moving the output to
/// another screen or a window, an engine failing, quick presses, stopping, and slideshows. A frozen
/// TV never goes live by itself: the presenter may be working privately.
/// </summary>
public class BlankAndFreezeTests
{
    private readonly FakePlatform _platform = new();
    private readonly SessionController _session;
    private readonly List<string> _messages = [];
    private readonly List<string> _lost = [];

    public BlankAndFreezeTests()
    {
        _session = new SessionController(_platform);
        _session.Message += (_, m) => _messages.Add(m);
        _session.FrozenPictureLost += (_, m) => _lost.Add(m);
    }

    private static SourceWindow Notepad => TestData.Window(101, "Notes - Notepad");
    private static SourceWindow Deck => TestData.Window(202, "Deck - PowerPoint", "POWERPNT");
    private static SourceWindow WholeScreen => SourceWindow.ForScreen(TestData.Laptop);
    private static OutputPlacement FloatingWindow => new(TestData.Laptop, true, new Rectangle(100, 100, 800, 450));
    private FakeEngine Engine => _platform.Engines[^1];

    // ───────────── blank ─────────────

    [Theory]
    [InlineData(false, false)] // a window, the light way (DWM)
    [InlineData(true, false)]  // a window, Windows Graphics Capture
    [InlineData(false, true)]  // a whole screen
    public async Task Blank_and_show_again_work_for_windows_and_screens_both_ways(bool wgc, bool screen)
    {
        _platform.EnginesSupportFreeze = wgc;
        await _session.PresentAsync(screen ? WholeScreen : Notepad, TestData.Tv, true);
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.True(_session.IsBlanked);
        Assert.Equal(0, Engine.Opacities[^1]);
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.False(_session.IsBlanked);
        Assert.Equal(1, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task Showing_again_after_a_blank_keeps_the_dimming()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.SetDimAsync(0.2);
        await _session.ToggleBlankAsync(withMessage: false);
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.Equal(0.8, Engine.Opacities[^1], 3);
    }

    [Fact]
    public async Task A_blank_TV_stays_blank_when_the_output_moves_to_another_screen()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleBlankAsync(withMessage: false);
        FakeEngine before = Engine;
        await _session.MoveOutputAsync(TestData.Third, topMost: true);
        Assert.NotSame(before, Engine);
        Assert.True(_session.IsBlanked);
        Assert.DoesNotContain(Engine.Opacities, o => o > 0); // not even for a frame
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.Equal(1, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task A_blank_TV_stays_blank_when_it_moves_into_a_window()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleBlankAsync(withMessage: false);
        await _session.MoveOutputAsync(FloatingWindow);
        Assert.True(_platform.Outputs[^1].IsFloating);
        Assert.True(_session.IsBlanked);
        Assert.DoesNotContain(Engine.Opacities, o => o > 0);
    }

    [Fact]
    public async Task Words_on_the_black_screen_move_with_it_and_a_countdown_keeps_counting()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.BlankWithMessageAsync("Back in 5:00");
        await _session.MoveOutputAsync(TestData.Third, topMost: true);
        Assert.True(_session.IsBlanked);
        Assert.Equal("Back in 5:00", _platform.Outputs[^1].Message);
        Assert.Equal("Back in 5:00", Engine.IdleMessage);
        _session.UpdateIdleMessage("Back in 4:59");
        Assert.Equal("Back in 4:59", _platform.Outputs[^1].Message);
    }

    [Fact]
    public async Task A_blank_with_words_stays_so_when_the_engine_fails()
    {
        _platform.EnginesSupportFreeze = true; // WGC covers the window, so the engine draws the words
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.BlankWithMessageAsync("We'll be right back");
        _platform.Engines[0].RaiseFailed();
        FakeEngine fallback = Engine;
        Assert.True(fallback.IsFallback);
        Assert.True(_session.IsBlanked);
        Assert.Equal("We'll be right back", fallback.IdleMessage);
        Assert.DoesNotContain(fallback.Opacities, o => o > 0);
    }

    [Fact]
    public async Task Showing_again_on_another_browser_page_stays_black_until_it_comes_back()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        _session.CutAway();
        await _session.ToggleBlankAsync(withMessage: false);
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.False(_session.IsBlanked);
        Assert.Equal(0, Engine.Opacities[^1]); // still on the other page
        await _session.ComeBackAsync();
        Assert.Equal(1, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task Showing_again_while_minimised_waits_for_the_window()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true); // the light way: black while minimised
        await _session.ToggleBlankAsync(withMessage: false);
        _platform.Watchers[^1].Minimize();
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.False(_session.IsBlanked);
        Assert.Equal(0, Engine.Opacities[^1]);
        _platform.Watchers[^1].Restore();
        Assert.Equal(1, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task Stopping_while_blank_and_frozen_starts_the_next_show_live()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleFreezeAsync();
        await _session.ToggleBlankAsync(withMessage: false);
        await _session.StopAsync();
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        Assert.False(_session.IsBlanked);
        Assert.False(_session.IsFrozen);
        Assert.False(Engine.Frozen);
        Assert.Equal(1, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task A_slideshow_never_switches_a_blank_or_frozen_TV()
    {
        _platform.EnginesSupportFreeze = true;
        var tv = new OutputPlacement(TestData.Tv, true);
        await _session.PresentAsync(Notepad, tv);
        await _session.ToggleFreezeAsync();
        await _session.PresentAsync(Deck, tv, onlyIfLive: true);
        Assert.Equal(Notepad.Handle, _session.Source!.Handle);
        Assert.True(_session.IsFrozen);
        await _session.ToggleFreezeAsync();
        await _session.ToggleBlankAsync(withMessage: false);
        await _session.PresentAsync(Deck, tv, onlyIfLive: true);
        Assert.Equal(Notepad.Handle, _session.Source!.Handle);
        Assert.True(_session.IsBlanked);
    }

    // ───────────── freeze ─────────────

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Freeze_and_go_live_work_for_windows_and_screens_both_ways(bool wgc, bool screen)
    {
        _platform.EnginesSupportFreeze = wgc;
        await _session.PresentAsync(screen ? WholeScreen : Notepad, TestData.Tv, true);
        Assert.Null(await _session.ToggleFreezeAsync());
        Assert.True(_session.IsFrozen);
        Assert.True(Engine.Frozen);
        Assert.Equal(1, Engine.Opacities[^1]); // the frozen picture is on, not black
        int engines = _platform.Engines.Count;
        Assert.Null(await _session.ToggleFreezeAsync());
        Assert.False(_session.IsFrozen);
        Assert.False(Engine.Frozen);
        Assert.Equal(engines, _platform.Engines.Count); // going live needs no new engine
        Assert.Equal(1, Engine.Opacities[^1]);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(5, true)]
    [InlineData(8, false)]
    public async Task Quick_presses_of_freeze_end_where_the_count_says(int presses, bool frozenAtEnd)
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true); // the light way: the first press hands over
        await Task.WhenAll(Enumerable.Range(0, presses).Select(_ => _session.ToggleFreezeAsync()));
        Assert.Equal(frozenAtEnd, _session.IsFrozen);
        Assert.Equal(frozenAtEnd, Engine.Frozen);
        Assert.Equal(2, _platform.Engines.Count); // one hand-over, then toggles
    }

    [Fact]
    public async Task Blank_and_show_again_while_frozen_keeps_the_frozen_picture()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleFreezeAsync();
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.Equal(0, Engine.Opacities[^1]);
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.True(_session.IsFrozen);
        Assert.True(Engine.Frozen);
        Assert.Equal(1, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task Going_live_while_blank_stays_blank()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleBlankAsync(withMessage: false);
        await _session.ToggleFreezeAsync();
        await _session.ToggleFreezeAsync();
        Assert.False(_session.IsFrozen);
        Assert.True(_session.IsBlanked);
        Assert.Equal(0, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task Freezing_the_light_way_while_blank_stays_blank()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleBlankAsync(withMessage: false);
        await _session.ToggleFreezeAsync(); // hands over to a frozen engine
        Assert.True(_session.IsFrozen);
        Assert.DoesNotContain(Engine.Opacities, o => o > 0);
    }

    [Fact]
    public async Task Dimming_a_frozen_picture_dims_it_and_going_live_keeps_it()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleFreezeAsync();
        await _session.SetDimAsync(0.3);
        Assert.Equal(0.7, Engine.Opacities[^1], 3);
        await _session.ToggleFreezeAsync();
        Assert.Equal(0.7, Engine.Opacities[^1], 3);
    }

    [Fact]
    public async Task Choosing_part_of_a_frozen_picture_keeps_it_frozen()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleFreezeAsync();
        var part = new CropRegion(0.1, 0.1, 0.5, 0.5);
        await _session.SetCropAsync(part);
        Assert.True(_session.IsFrozen);
        Assert.True(Engine.Frozen);
        Assert.Equal(part, Engine.Crop);
    }

    [Fact]
    public async Task A_frozen_TV_moved_to_another_screen_is_blank_never_live()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleFreezeAsync();
        await _session.MoveOutputAsync(TestData.Third, topMost: true);
        Assert.False(_session.IsFrozen);
        Assert.True(_session.IsBlanked);
        Assert.DoesNotContain(Engine.Opacities, o => o > 0); // what the presenter is doing now is never shown
        Assert.Single(_lost);
        await _session.ToggleBlankAsync(withMessage: false); // "Show it live"
        Assert.Equal(1, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task A_frozen_TV_switched_into_a_window_is_blank_never_live()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleFreezeAsync();
        await _session.MoveOutputAsync(FloatingWindow);
        Assert.True(_session.IsBlanked);
        Assert.DoesNotContain(Engine.Opacities, o => o > 0);
        Assert.Single(_lost);
    }

    [Fact]
    public async Task An_engine_failing_while_frozen_blanks_the_TV_instead_of_going_live()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        await _session.ToggleFreezeAsync();
        _platform.Engines[0].RaiseFailed();
        FakeEngine fallback = Engine;
        Assert.True(fallback.IsFallback);
        Assert.False(_session.IsFrozen);
        Assert.True(_session.IsBlanked);
        Assert.DoesNotContain(fallback.Opacities, o => o > 0);
        Assert.Single(_lost);
        Assert.Equal(SessionState.Presenting, _session.State);
    }

    [Fact]
    public async Task An_engine_failing_while_live_still_comes_back_live()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        _platform.Engines[0].RaiseFailed();
        Assert.False(_session.IsBlanked);
        Assert.Equal(1, Engine.Opacities[^1]);
        Assert.Empty(_lost);
    }

    [Fact]
    public async Task A_freeze_that_cant_start_says_why_and_stays_live_on_the_same_engine()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        FakeEngine live = Engine;
        _platform.FailNextEngine = true; // the frozen copy can't start
        string? problem = await _session.ToggleFreezeAsync();
        Assert.Contains("still shows what you do", problem);
        Assert.False(_session.IsFrozen);
        Assert.False(live.Disposed);
        Assert.Equal(1, live.Opacities[^1]);
    }

    [Fact]
    public async Task Freezing_a_minimised_window_the_light_way_says_why()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        _platform.Watchers[^1].Minimize();
        string? problem = await _session.ToggleFreezeAsync();
        Assert.Contains("minimised", problem);
        Assert.False(_session.IsFrozen);
    }

    [Fact]
    public async Task Freeze_with_nothing_showing_says_so_and_returns_no_problem()
    {
        Assert.Null(await _session.ToggleFreezeAsync());
        Assert.Contains(_messages, m => m.Contains("Nothing is being shown"));
    }

    [Fact]
    public async Task A_last_check_runs_before_going_live_and_can_keep_it_black()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        int checks = 0;
        bool frozenWhenChecked = false;
        _session.BeforeGoingLive = () =>
        {
            checks++;
            frozenWhenChecked = Engine.Frozen;
            _session.CutAway(); // the browser is on another tab by now
        };
        await _session.ToggleFreezeAsync();
        Assert.Equal(0, checks); // not when freezing
        await _session.ToggleFreezeAsync();
        Assert.Equal(1, checks);
        Assert.True(frozenWhenChecked, "checked while the picture was still frozen");
        Assert.False(_session.IsFrozen);
        Assert.Equal(0, Engine.Opacities[^1]);
    }

    [Fact]
    public async Task A_page_held_black_comes_up_live_when_unfrozen_on_it()
    {
        _platform.EnginesSupportFreeze = true;
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        _session.CutAway(); // on another tab: black
        await _session.ToggleFreezeAsync();
        _session.BeforeGoingLive = _session.DropPageHold; // going live shows the tab it's on
        await _session.ToggleFreezeAsync();
        Assert.False(_session.IsAwayFromPage);
        Assert.Equal(1, Engine.Opacities[^1]); // not dark
    }

    [Fact]
    public async Task Showing_again_after_a_blank_asks_the_last_check_too_and_shows_the_tab_its_on()
    {
        await _session.PresentAsync(Notepad, TestData.Tv, true);
        int checks = 0;
        _session.BeforeGoingLive = () =>
        {
            checks++;
            _session.DropPageHold();
        };
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.Equal(0, checks);
        _session.CutAway(); // a tab switch while blank
        await _session.ToggleBlankAsync(withMessage: false);
        Assert.Equal(1, checks);
        Assert.False(_session.IsAwayFromPage);
        Assert.Equal(1, Engine.Opacities[^1]);
    }
}

/// <summary>Going live after a freeze or a blank, in a browser: the tab it's on is shown and becomes the page chosen.</summary>
public class BrowserGoingLiveTests
{
    private const string Dashboard = "Dashboard – MyApp - Google Chrome";

    private sealed class Host : IPageKeeperHost
    {
        private readonly Queue<Action<string?>> _questions = new();
        public string? Title { get; set; } = Dashboard;
        public string? Address { get; set; } = "app.example.com/dashboard";
        public bool Away { get; private set; }
        public int Cuts { get; private set; }
        public int Tells { get; private set; }
        public bool AwayWhenAsked { get; private set; }

        public void CutAway()
        {
            Cuts++;
            Away = true;
        }

        public void ComeBack(bool fade) => Away = false;
        public void TellAway() => Tells++;

        public void AskAddress(Action<string?> answer)
        {
            AwayWhenAsked = Away;
            _questions.Enqueue(answer);
        }

        public void AnswerAll()
        {
            while (_questions.TryDequeue(out Action<string?>? answer)) answer(Address);
        }
    }

    private static (PageKeeper Keeper, Host Host) Shown()
    {
        var host = new Host();
        var keeper = new PageKeeper(host);
        keeper.Choose(host.Title);
        keeper.Check();
        host.AnswerAll();
        return (keeper, host);
    }

    // "When I freeze, move to another tab and unfreeze, the screen goes dark": the presenter chose
    // that going live (from a freeze or a blank) shows the tab the browser is on.

    [Fact]
    public void Going_live_on_the_page_chosen_changes_nothing()
    {
        (PageKeeper keeper, Host host) = Shown();
        Assert.False(keeper.Reveal());
        keeper.Check();
        host.AnswerAll();
        Assert.Equal(0, host.Cuts);
        Assert.False(host.Away);
        Assert.Equal(Dashboard, keeper.ChosenTitle);
        Assert.Equal("app.example.com/dashboard", keeper.ChosenAddress);
    }

    [Fact]
    public void Going_live_after_moving_to_another_tab_shows_that_tab_and_keeps_to_it()
    {
        (PageKeeper keeper, Host host) = Shown();
        host.Title = "Q3 Report - Google Chrome"; // moved while frozen or blank: the next thing to show
        host.Address = "app.example.com/reports/q3";
        Assert.True(keeper.Reveal());
        keeper.Check(); // the app checks as the picture goes live
        host.AnswerAll();
        Assert.Equal(0, host.Cuts);
        Assert.Equal(0, host.Tells);
        Assert.False(host.Away);
        Assert.Equal("Q3 Report - Google Chrome", keeper.ChosenTitle);
        Assert.Equal("app.example.com/reports/q3", keeper.ChosenAddress); // learned for the new page

        host.Title = Dashboard; // now the old page is "another page"
        host.Address = "app.example.com/dashboard";
        keeper.Check();
        host.AnswerAll();
        Assert.True(host.Away);
        Assert.Equal(1, host.Tells);
    }

    [Fact]
    public void Going_live_on_another_tab_with_the_very_same_title_learns_its_address()
    {
        (PageKeeper keeper, Host host) = Shown();
        host.Title = "MyApp - Google Chrome";
        keeper.Check();
        host.AnswerAll(); // a reload: shown by its address under the short title
        host.Address = "app.example.com/home"; // frozen, then another tab also called "MyApp"
        keeper.Reveal();
        keeper.Check();
        host.AnswerAll();
        Assert.False(host.Away);
        Assert.Equal("app.example.com/home", keeper.ChosenAddress);
    }
}

/// <summary>A user request: a way out of "part of it" that's in sight while presenting.</summary>
public class ShowAllAgainTests
{
    private static readonly PresenterToolsState Cropped = new(Presenting: true, OnScreen: true, Drawable: true, Laser: false, Drawing: false, Highlighting: false, Spotlight: false, Cropped: true);

    [Fact]
    public void Showing_part_of_it_puts_show_all_on_the_bar()
    {
        BarTool last = PresenterTools.For(Cropped)[^1];
        Assert.Equal("Show all", last.Label);
        Assert.Equal("remove-crop", last.Command);
        Assert.True(TrayMenuPlan.IsKnownCommand(last.Command));
        Assert.False(string.IsNullOrWhiteSpace(last.Description));
    }

    [Fact]
    public void Show_all_is_only_there_while_showing_part_of_it()
    {
        Assert.DoesNotContain(PresenterTools.For(Cropped with { Cropped = false }), t => t.Command == "remove-crop");
        Assert.Empty(PresenterTools.For(Cropped with { Presenting = false }));
        // A camera or a picture can be cropped too: show all is offered there as well.
        Assert.Contains(PresenterTools.For(Cropped with { OnScreen = false, Drawable = false }), t => t.Command == "remove-crop");
    }
}
