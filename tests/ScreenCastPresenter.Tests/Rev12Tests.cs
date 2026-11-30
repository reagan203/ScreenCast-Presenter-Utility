using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ScreenCastPresenter.Core;
using ScreenCastPresenter.Interop;
using ScreenCastPresenter.UI;

namespace ScreenCastPresenter.Tests;

/// <summary>
/// From a manager's review: "when I refresh a tab it acts as if it is a new tab". Many web apps
/// show a short title while they load ("MyApp") and their real one after ("Dashboard – MyApp"),
/// so a refresh looked like another page: the TV went black and the presenter got a warning. The
/// address bar now decides (FR-24a): the same address comes straight back with no message,
/// another one stays black. The cut still comes first, so another tab is never seen.
/// </summary>
public class PageKeeperTests
{
    private const string Dashboard = "Dashboard – MyApp - Google Chrome", Loading = "MyApp - Google Chrome";
    private const string DashboardAddress = "app.example.com/dashboard?team=4", OtherAddress = "app.example.com/settings";

    /// <summary>The browser window and the picture, as the keeper sees them; answers wait until the test gives them.</summary>
    private sealed class FakeHost : IPageKeeperHost
    {
        private readonly Queue<Action<string?>> _questions = new();

        public string? Title { get; set; } = Dashboard;
        public string? Address { get; set; } = DashboardAddress;
        public bool Away { get; private set; }
        public int Cuts { get; private set; }
        public int Tells { get; private set; }
        public int Asked { get; private set; }
        public List<bool> ComeBacks { get; } = [];
        public List<bool> AwayWhenAsked { get; } = [];
        public int Unanswered => _questions.Count;

        public void CutAway()
        {
            Cuts++;
            Away = true;
        }

        public void ComeBack(bool fade)
        {
            ComeBacks.Add(fade);
            Away = false;
        }

        public void TellAway() => Tells++;

        public void AskAddress(Action<string?> answer)
        {
            Asked++;
            AwayWhenAsked.Add(Away);
            _questions.Enqueue(answer);
        }

        /// <summary>Answers every question with what the address bar shows now (as the reader does when it gets to them).</summary>
        public void AnswerAll()
        {
            while (_questions.TryDequeue(out Action<string?>? answer)) answer(Address);
        }

        /// <summary>Answers the oldest question with <paramref name="address"/>.</summary>
        public void AnswerOldest(string? address) => _questions.Dequeue()(address);
    }

    private static (PageKeeper Keeper, FakeHost Host) Shown(string? address = DashboardAddress)
    {
        var host = new FakeHost { Address = address };
        var keeper = new PageKeeper(host);
        keeper.Choose(host.Title);
        keeper.Check();
        host.AnswerAll(); // the page's address is learned
        return (keeper, host);
    }

    [Fact]
    public void The_chosen_pages_address_is_learned_while_it_is_shown()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        Assert.Equal(DashboardAddress, keeper.ChosenAddress);
        Assert.Equal(0, host.Cuts);
        Assert.False(host.Away);
    }

    [Fact]
    public void A_refresh_that_shows_a_loading_title_comes_straight_back_with_no_message()
    {
        (PageKeeper keeper, FakeHost host) = Shown();

        host.Title = Loading; // F5: the web app's short title while it loads
        keeper.Check();
        Assert.Equal(1, host.Cuts);
        Assert.True(keeper.Waiting);
        host.AnswerAll(); // the address bar still shows the dashboard
        Assert.False(host.Away);
        Assert.Equal([false], host.ComeBacks); // at once, no fade
        Assert.True(keeper.ShownByAddress);
        Assert.False(keeper.Waiting);

        host.Title = Dashboard; // loaded: its real title again
        keeper.Check();
        Assert.Equal(1, host.Cuts);
        Assert.Equal(0, host.Tells);
        Assert.False(keeper.ShownByAddress);
    }

    [Fact]
    public void Refreshing_again_and_again_never_tells_the_presenter()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        for (int i = 0; i < 10; i++)
        {
            host.Title = Loading;
            keeper.Check();
            host.AnswerAll();
            host.Title = Dashboard;
            keeper.Check();
        }
        Assert.Equal(0, host.Tells);
        Assert.False(host.Away);
        Assert.All(host.ComeBacks, fade => Assert.False(fade));
    }

    [Fact]
    public void Another_tab_stays_black_and_the_presenter_is_told()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = "Inbox - Gmail - Google Chrome";
        host.Address = "mail.google.com/mail/u/0/#inbox";
        keeper.Check();
        host.AnswerAll();
        Assert.True(host.Away);
        Assert.Equal(1, host.Tells);
        Assert.Empty(host.ComeBacks);

        host.Title = Dashboard; // back to the tab chosen
        host.Address = DashboardAddress;
        keeper.Check();
        Assert.Equal([true], host.ComeBacks); // with the usual short fade
        Assert.False(host.Away);
    }

    [Fact]
    public void The_picture_is_black_before_the_address_is_asked()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        int learned = host.Asked;
        host.Title = "Inbox - Gmail - Google Chrome";
        keeper.Check();
        Assert.Equal(learned + 1, host.Asked);
        Assert.True(host.AwayWhenAsked[^1], "asking takes a moment: another tab must already be black");
    }

    [Fact]
    public void A_new_tab_with_an_empty_address_bar_is_never_the_same_page()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = "New Tab - Google Chrome";
        host.Address = "";
        keeper.Check();
        host.AnswerAll();
        Assert.True(host.Away);
        Assert.Equal(1, host.Tells);
    }

    [Fact]
    public void No_answer_means_black_and_the_presenter_is_told()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = Loading;
        keeper.Check();
        host.AnswerOldest(null); // the browser didn't say
        Assert.True(host.Away);
        Assert.Equal(1, host.Tells);
    }

    [Fact]
    public void A_late_answer_tells_the_presenter_and_a_late_same_page_still_comes_back()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = Loading;
        keeper.Check();
        keeper.AnswerLate(); // 0.4 s and the browser hasn't answered
        Assert.Equal(1, host.Tells);
        Assert.True(host.Away);
        host.AnswerAll(); // it's the dashboard after all
        Assert.False(host.Away);
        Assert.Equal([false], host.ComeBacks);
    }

    [Fact]
    public void An_answer_about_an_older_title_is_ignored()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = Loading;
        keeper.Check();                                 // question 1
        host.Title = "Inbox - Gmail - Google Chrome";
        keeper.Check();                                 // question 2
        host.AnswerOldest(DashboardAddress);            // the answer to question 1 arrives late
        Assert.True(host.Away);
        Assert.Empty(host.ComeBacks);
        host.AnswerOldest("mail.google.com/mail/u/0/#inbox");
        Assert.True(host.Away);
        Assert.Equal(1, host.Tells);
    }

    [Fact]
    public void Back_to_its_title_while_asking_comes_back_once()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = Loading;
        keeper.Check();
        host.Title = Dashboard;
        keeper.Check(); // back by its title before the answer
        host.AnswerAll();
        Assert.Equal([true], host.ComeBacks);
        Assert.False(keeper.Waiting);
        Assert.Equal(0, host.Tells);
    }

    [Fact]
    public void Each_change_of_state_doesnt_cut_or_ask_or_tell_again()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = "Inbox - Gmail - Google Chrome";
        host.Address = OtherAddress;
        keeper.Check();
        int asked = host.Asked;
        keeper.Check(); // the app calls it on every state change too
        keeper.Check();
        Assert.Equal(asked, host.Asked);
        host.AnswerAll();
        keeper.Check();
        keeper.Check();
        Assert.Equal(1, host.Cuts);
        Assert.Equal(1, host.Tells);
        Assert.Equal(asked, host.Asked);
    }

    [Fact]
    public void Moving_to_a_third_page_tells_only_once()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = "Inbox - Gmail - Google Chrome";
        host.Address = OtherAddress;
        keeper.Check();
        host.AnswerAll();
        host.Title = "Calendar - Google Chrome";
        host.Address = "calendar.google.com";
        keeper.Check();
        host.AnswerAll();
        Assert.Equal(1, host.Tells);
        Assert.True(host.Away);
    }

    [Fact]
    public void Rechecks_catch_another_tab_with_the_very_same_title()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = Loading;
        keeper.Check();
        host.AnswerAll();
        Assert.True(keeper.ShownByAddress);

        keeper.Recheck();
        host.AnswerAll();
        Assert.False(host.Away); // still the dashboard

        host.Address = "app.example.com/home"; // a tab whose title is also just "MyApp": no title changes
        keeper.Recheck();
        host.AnswerAll();
        Assert.True(host.Away);
        Assert.Equal(1, host.Tells);
        Assert.False(keeper.ShownByAddress);
    }

    [Fact]
    public void A_slow_browser_isnt_asked_again_before_it_answers()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = Loading;
        keeper.Check();
        host.AnswerAll();
        keeper.Recheck();
        int asked = host.Asked;
        keeper.Recheck();
        keeper.Recheck();
        Assert.Equal(asked, host.Asked);
        host.AnswerAll();
        keeper.Recheck();
        Assert.Equal(asked + 1, host.Asked);
    }

    [Fact]
    public void Without_an_address_bar_it_works_as_before_by_title()
    {
        // Firefox and installed web apps have no address bar to read.
        (PageKeeper keeper, FakeHost host) = Shown(address: null);
        Assert.Null(keeper.ChosenAddress);
        int asked = host.Asked;
        host.Title = Loading;
        keeper.Check();
        Assert.True(host.Away);
        Assert.Equal(1, host.Tells); // told at once: there's nothing to ask
        Assert.Equal(asked, host.Asked);
        host.Title = Dashboard;
        keeper.Check();
        Assert.Equal([true], host.ComeBacks);
    }

    [Fact]
    public void Without_an_address_bar_it_stops_asking_after_three_tries()
    {
        (PageKeeper keeper, FakeHost host) = Shown(address: null);
        for (int i = 0; i < 10; i++)
        {
            keeper.Check();
            host.AnswerAll();
        }
        Assert.Equal(3, host.Asked);
    }

    [Fact]
    public void An_address_read_after_the_tab_changed_isnt_learned()
    {
        var host = new FakeHost();
        var keeper = new PageKeeper(host);
        keeper.Choose(host.Title);
        keeper.Check();
        host.Title = "Inbox - Gmail - Google Chrome"; // switched before the answer came
        host.Address = OtherAddress;
        host.AnswerAll();
        Assert.Null(keeper.ChosenAddress);
    }

    [Fact]
    public void Choosing_another_page_forgets_the_old_address_and_learns_the_new_one()
    {
        (PageKeeper keeper, FakeHost host) = Shown();
        host.Title = "Settings – MyApp - Google Chrome";
        host.Address = OtherAddress;
        keeper.Choose(host.Title); // "Show this page instead"
        Assert.Null(keeper.ChosenAddress);
        keeper.Check();
        host.AnswerAll();
        Assert.Equal(OtherAddress, keeper.ChosenAddress);
        host.Address = DashboardAddress; // the old page is now "another page"
        host.Title = Dashboard;
        keeper.Check();
        host.AnswerAll();
        Assert.True(host.Away);
    }

    [Fact]
    public void An_answer_for_a_page_no_longer_chosen_is_ignored()
    {
        var host = new FakeHost();
        var keeper = new PageKeeper(host);
        keeper.Choose(host.Title);
        keeper.Check(); // learning…
        keeper.Choose(null); // stopped showing the browser
        host.AnswerAll();
        Assert.Null(keeper.ChosenAddress);
    }
}

/// <summary>From a manager's review: notifications show for half a second, unless they have buttons to click.</summary>
[Collection(DesktopWindowsCollection.Name)]
public class BriefMessageTests
{
    [Fact]
    public void Messages_without_buttons_show_for_half_a_second_however_long()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), MessageTiming.Brief);
        Assert.Equal(MessageTiming.Brief, MessageTiming.Shown("Saved.", 0));
        Assert.Equal(MessageTiming.Brief, MessageTiming.Shown(string.Join(' ', Enumerable.Repeat("word", 60)), 0));
        Assert.Equal(MessageTiming.Brief, MessageTiming.Shown(null, 0));
        Assert.Equal(MessageTiming.Brief, MessageTiming.Shown("Saved.", -2)); // nonsense counts are no buttons
    }

    [Fact]
    public void Messages_with_buttons_stay_long_enough_to_read_and_click()
    {
        const string text = "You moved to another tab or page, so the audience sees black.";
        Assert.Equal(MessageTiming.For(text, 1), MessageTiming.Shown(text, 1));
        Assert.True(MessageTiming.Shown("Undo?", 1) >= MessageTiming.Minimum);
    }

    [Fact]
    public void The_pill_hides_a_plain_message_after_half_a_second_but_keeps_one_with_a_button()
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var badge = new PresentingBadge(() => TestData.Laptop);

        var clock = Stopwatch.StartNew();
        badge.ShowMessage("Saved.");
        Assert.True(badge.Visible);
        // Timed loosely, so a busy PC can't make it fail: seen for about half a second, gone well
        // before the 5 s plain messages used to stay.
        Assert.True(PumpUntil(() => !badge.Visible, TimeSpan.FromSeconds(2)), "a plain message is gone after about half a second");
        Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(450), $"it was there long enough to be seen ({clock.ElapsedMilliseconds} ms)");

        badge.ShowMessage("You moved to another tab or page.", BadgeDot.Warning, [new BadgeButton("Show this page instead", true, () => { })]);
        Assert.False(PumpUntil(() => !badge.Visible, TimeSpan.FromMilliseconds(1500)), "a message with a button waits to be clicked");
    }

    private static bool PumpUntil(Func<bool> done, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > limit) return false;
            Application.DoEvents();
            Thread.Sleep(10);
        }
        return true;
    }
}

/// <summary>
/// The real thing: Edge (or Chrome) with a throwaway profile, on a page served here that shows a
/// short title while it reloads every 1.5 s, as many web apps do. Checks that the address bar is
/// read (UI Automation, raw COM slots) and that refreshes never count as another page.
/// Does nothing on a PC without either browser.
/// </summary>
[Collection(DesktopWindowsCollection.Name)]
public class BrowserAddressTests
{
    private const string Path = "/team/reports/q3?view=summary&id=42#totals";

    [Fact]
    public void The_address_bar_is_read_and_a_refresh_is_never_another_page()
    {
        string? browser = FindBrowser();
        if (browser is null) return;

        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var server = new ReloadingPage();
        string profile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scp-test-browser-" + Guid.NewGuid().ToString("N"));
        string url = $"http://127.0.0.1:{server.Port}{Path}";
        using Process process = Process.Start(new ProcessStartInfo(browser)
        {
            ArgumentList = { $"--user-data-dir={profile}", "--no-first-run", "--no-default-browser-check", "--disable-sync", "--new-window", "--window-position=60,60", "--window-size=640,420", url },
            UseShellExecute = false,
        })!;
        using var reader = new BrowserAddressReader();
        try
        {
            nint window = WaitForWindow("Probe Dashboard", TimeSpan.FromSeconds(30));
            Assert.True(window != 0, "the browser window opened");

            string? address = Ask(reader, window);
            Assert.Equal($"127.0.0.1:{server.Port}{Path}", address);
            Assert.Null(Ask(reader, 0));

            // Keep to the page through several refreshes, with the real title and the real address bar.
            var host = new LiveHost(window, reader);
            var keeper = new PageKeeper(host);
            keeper.Choose(host.Title);
            keeper.Check();
            Assert.True(PumpUntil(() => keeper.ChosenAddress is not null, TimeSpan.FromSeconds(5)), "the page's address is learned");

            string? last = host.Title;
            int loadingTitles = 0;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(6))
            {
                Application.DoEvents();
                string? now = host.Title;
                if (now != last)
                {
                    last = now;
                    if (now?.StartsWith("MyApp", StringComparison.Ordinal) == true) loadingTitles++;
                    keeper.Check(); // what the title watcher does in the app
                }
                Thread.Sleep(5);
            }
            PumpUntil(() => !keeper.Waiting, TimeSpan.FromSeconds(2));

            Assert.True(loadingTitles >= 2, $"the page reloaded with its short title ({loadingTitles} times)");
            Assert.Equal(0, host.Tells);
            Assert.False(host.Away);
            Assert.True(host.ComeBacks.Count >= 1, "each short title was a cut, brought straight back");
            Assert.All(host.ComeBacks, fade => Assert.False(fade));
        }
        finally
        {
            try
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            catch (InvalidOperationException)
            {
            }
            for (int i = 0; i < 10 && Directory.Exists(profile); i++)
            {
                try
                {
                    Directory.Delete(profile, recursive: true);
                }
                catch (IOException)
                {
                    Thread.Sleep(300);
                }
                catch (UnauthorizedAccessException)
                {
                    Thread.Sleep(300);
                }
            }
        }
    }

    private sealed class LiveHost(nint window, BrowserAddressReader reader) : IPageKeeperHost
    {
        public string? Title => TitleOf(window);
        public bool Away { get; private set; }
        public int Tells { get; private set; }
        public List<bool> ComeBacks { get; } = [];
        public void CutAway() => Away = true;

        public void ComeBack(bool fade)
        {
            ComeBacks.Add(fade);
            Away = false;
        }

        public void TellAway() => Tells++;
        public void AskAddress(Action<string?> answer) => reader.Ask(window, answer);
    }

    private static string? Ask(BrowserAddressReader reader, nint window)
    {
        bool answered = false;
        string? address = null;
        reader.Ask(window, a =>
        {
            address = a;
            answered = true;
        });
        Assert.True(PumpUntil(() => answered, TimeSpan.FromSeconds(10)), "the reader answered");
        return address;
    }

    private static bool PumpUntil(Func<bool> done, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > limit) return false;
            Application.DoEvents();
            Thread.Sleep(10);
        }
        return true;
    }

    private static string? FindBrowser()
    {
        string x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), x64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] candidates =
        [
            System.IO.Path.Combine(x86, @"Microsoft\Edge\Application\msedge.exe"),
            System.IO.Path.Combine(x64, @"Microsoft\Edge\Application\msedge.exe"),
            System.IO.Path.Combine(x64, @"Google\Chrome\Application\chrome.exe"),
            System.IO.Path.Combine(x86, @"Google\Chrome\Application\chrome.exe"),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? TitleOf(nint window)
    {
        var text = new StringBuilder(512);
        return GetWindowText(window, text, text.Capacity) > 0 ? text.ToString() : null;
    }

    private static nint WaitForWindow(string titlePart, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < limit)
        {
            nint found = 0;
            EnumWindows((hwnd, _) =>
            {
                if (IsWindowVisible(hwnd) && TitleOf(hwnd)?.Contains(titlePart, StringComparison.Ordinal) == true)
                {
                    found = hwnd;
                    return false;
                }
                return true;
            }, 0);
            if (found != 0) return found;
            Thread.Sleep(100);
        }
        return 0;
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, StringBuilder text, int max);

    /// <summary>
    /// A page like many web apps: "MyApp" while it loads, "Probe Dashboard – MyApp" once its script
    /// runs, and it reloads itself every 1.5 s. Served on 127.0.0.1 only.
    /// </summary>
    private sealed class ReloadingPage : IDisposable
    {
        private const string Html = "<!doctype html><html><head><meta charset=utf-8><title>MyApp</title></head>"
            + "<body style='font:32px sans-serif'>Probe page<script>setTimeout(function(){document.title='Probe Dashboard – MyApp'},300);"
            + "setTimeout(function(){location.reload()},1500)</script></body></html>";

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();

        public ReloadingPage()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(ServeAsync);
        }

        public int Port { get; }

        private async Task ServeAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    return;
                }
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            NetworkStream stream = client.GetStream();
                            byte[] buffer = new byte[8192];
                            int read = await stream.ReadAsync(buffer, _stop.Token);
                            string request = Encoding.ASCII.GetString(buffer, 0, read);
                            byte[] body = Encoding.UTF8.GetBytes(Html);
                            string head = request.StartsWith("GET /team/", StringComparison.Ordinal)
                                ? $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"
                                : "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), _stop.Token);
                            if (head.StartsWith("HTTP/1.1 200", StringComparison.Ordinal)) await stream.WriteAsync(body, _stop.Token);
                        }
                        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
                        {
                        }
                    }
                });
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _stop.Dispose();
        }
    }
}
