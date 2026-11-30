namespace ScreenCastPresenter.Core;

/// <summary>What <see cref="PageKeeper"/> needs from the app: the shown browser window and the picture.</summary>
internal interface IPageKeeperHost
{
    /// <summary>The shown browser window's title now.</summary>
    string? Title { get; }

    /// <summary>The picture is black because the browser is on another page.</summary>
    bool Away { get; }

    /// <summary>Black this instant, no fade.</summary>
    void CutAway();

    /// <summary>Show the page again: with the usual short fade, or at once (the same page under another title).</summary>
    void ComeBack(bool fade);

    /// <summary>Tell the presenter the audience sees black, and how to get the page back.</summary>
    void TellAway();

    /// <summary>Read the window's address bar; the answer (null: no address bar, or no answer) comes on the app's thread.</summary>
    void AskAddress(Action<string?> answer);
}

/// <summary>
/// Keeps a shown browser window to the page chosen (FR-24a). A browser window shows whichever tab
/// is active, and its title says which page that is, so when the title stops matching the page
/// chosen, the picture cuts to black at once. A title alone can't tell another tab from the same
/// page reloading, though: many web apps show a short title ("MyApp") while they load and their
/// real one ("Dashboard – MyApp") after. So in Chrome, Edge and the other Chromium browsers, the
/// address bar decides: the same address as the page chosen brings the picture straight back,
/// with no message; another address keeps it black and tells the presenter. Privacy comes first
/// throughout: the cut always happens before the question, and no answer means black.
/// Runs on the app's thread; the app calls <see cref="Check"/> when the title changes,
/// <see cref="AnswerLate"/> when an answer takes too long, and <see cref="Recheck"/> a few times a
/// second while <see cref="ShownByAddress"/>.
/// </summary>
internal sealed class PageKeeper(IPageKeeperHost host)
{
    /// <summary>A page chosen in a window without an address bar is asked about this many times at most.</summary>
    private const int LearnTries = 3;

    private string? _chosenTitle;
    private string? _chosenAddress;
    private string? _handledTitle;  // a title that isn't the chosen page's, already acted on
    private int _question;          // the newest question about a title; answers to older ones are ignored
    private int _recheck;           // the recheck question still unanswered, if any
    private int _page;              // which choice of page a question to learn its address belongs to
    private int _learnTries;
    private bool _learning;         // asking the chosen page's address
    private bool _told;             // the presenter was told about this time away

    public string? ChosenTitle => _chosenTitle;

    /// <summary>The page's address as the address bar shows it; null until known, or in a browser without one.</summary>
    public string? ChosenAddress => _chosenAddress;

    /// <summary>A new title's address is being asked about (the picture is black meanwhile).</summary>
    public bool Waiting { get; private set; }

    /// <summary>Shown under another title because the address says it's the page chosen: worth asking again often.</summary>
    public bool ShownByAddress { get; private set; }

    /// <summary>A page was chosen: a browser window just shown, or "Show this page instead".</summary>
    public void Choose(string? title)
    {
        _chosenTitle = title;
        _chosenAddress = null;
        _handledTitle = null;
        _learnTries = 0;
        _learning = _told = false;
        Waiting = ShownByAddress = false;
        _question++;
        _page++;
    }

    /// <summary>The title changed, or something else did (Go live after a freeze): still the page chosen?</summary>
    public void Check()
    {
        string? now = host.Title;
        if (BrowserTab.SamePage(_chosenTitle, now))
        {
            _handledTitle = null;
            _told = false;
            Waiting = ShownByAddress = false;
            _question++; // a question about another title is moot now
            if (host.Away) host.ComeBack(fade: true);
            else if (_chosenAddress is null && !_learning && _learnTries < LearnTries) Learn();
            return;
        }
        // The app also calls this on every change of state: a title already acted on stays acted on.
        if (now == _handledTitle && (host.Away || Waiting || ShownByAddress)) return;
        _handledTitle = now;
        ShownByAddress = false;
        host.CutAway(); // first, this instant: what appeared must not be seen even while asking
        if (_chosenAddress is null)
        {
            Waiting = false;
            Tell();
            return;
        }
        Waiting = true;
        int question = ++_question;
        host.AskAddress(address => Answered(question, address));
    }

    /// <summary>
    /// A frozen or blank picture is about to go live (rev 12, the presenter's choice: "show the new
    /// tab"): the tab the browser is on now is shown and becomes the page chosen, so freezing,
    /// moving to the next tab and going live shows that tab. Its address is learned afresh (another
    /// tab may even have the same title). True when it's another page than the one chosen.
    /// </summary>
    public bool Reveal()
    {
        string? now = host.Title;
        bool other = !BrowserTab.SamePage(_chosenTitle, now);
        Choose(now);
        return other;
    }

    /// <summary>No answer in time (the browser is busy): the presenter is told now; the picture is already black.</summary>
    public void AnswerLate()
    {
        if (Waiting) Tell(); // still Waiting: a late "same page" can bring it back
    }

    /// <summary>While shown by its address under another title: still that address? Another tab with the very same title changes no title.</summary>
    public void Recheck()
    {
        if (!ShownByAddress || host.Away || _recheck == _question) return; // one at a time: a slow browser isn't asked again and again
        int question = _recheck = ++_question;
        host.AskAddress(address =>
        {
            if (question != _question || !ShownByAddress || host.Away) return;
            _recheck = 0;
            if (BrowserTab.SameAddress(_chosenAddress, address)) return;
            ShownByAddress = false;
            _handledTitle = host.Title;
            host.CutAway();
            Tell();
        });
    }

    private void Answered(int question, string? address)
    {
        if (question != _question) return; // the title changed again since: a newer question decides
        Waiting = false;
        if (!host.Away || BrowserTab.SamePage(_chosenTitle, host.Title)) return; // already back
        if (BrowserTab.SameAddress(_chosenAddress, address))
        {
            ShownByAddress = true;
            _told = false;
            host.ComeBack(fade: false);
        }
        else Tell();
    }

    /// <summary>The page's address, read while its title shows it's the page chosen.</summary>
    private void Learn()
    {
        _learnTries++;
        _learning = true;
        int page = _page;
        host.AskAddress(address =>
        {
            if (page != _page) return; // another page was chosen meanwhile
            _learning = false;
            // Only while the title still says it's the page chosen: then the address read is its address.
            if (host.Away || !BrowserTab.SamePage(_chosenTitle, host.Title)) return;
            if (address?.Trim() is { Length: > 0 } known) _chosenAddress = known;
        });
    }

    private void Tell()
    {
        if (_told) return;
        _told = true;
        host.TellAway();
    }
}
