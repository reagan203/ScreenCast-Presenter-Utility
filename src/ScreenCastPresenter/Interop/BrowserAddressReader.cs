namespace ScreenCastPresenter.Interop;

/// <summary>
/// Reads the address in a Chromium browser window's address bar (Chrome, Edge, Brave, Opera…),
/// for keeping to the page chosen (FR-24a). Asked on its own thread, so a browser that hangs
/// can't hang the app, and answered on the thread that asked. The address bar is found once per
/// window (about 20 ms) and then read directly (a fraction of a millisecond). The answer is null
/// when the window has no address bar (Firefox, an installed web app) or the browser didn't say.
/// </summary>
internal sealed class BrowserAddressReader : IDisposable
{
    /// <summary>Questions a browser that stopped answering can pile up; older ones are dropped (their askers time out).</summary>
    private const int MaxWaiting = 8;

    /// <summary>A window with no address bar is looked at again at most this often (Chrome may still be starting).</summary>
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(2);

    private readonly SynchronizationContext _ui;
    private readonly Queue<(nint Window, Action<string?> Answer)> _questions = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _sync = new();
    private Thread? _thread;
    private volatile bool _stop;

    public BrowserAddressReader()
    {
        _ui = SynchronizationContext.Current ?? new SynchronizationContext();
    }

    /// <summary>Reads <paramref name="window"/>'s address; <paramref name="answer"/> runs on the asking thread.</summary>
    public void Ask(nint window, Action<string?> answer)
    {
        lock (_sync)
        {
            if (_stop) return;
            if (_questions.Count >= MaxWaiting) _questions.Dequeue();
            _questions.Enqueue((window, answer));
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "SCP browser address" };
                _thread.SetApartmentState(ApartmentState.MTA);
                _thread.Start();
            }
        }
        _wake.Set();
    }

    private void Run()
    {
        using UiAutomation? uia = UiAutomation.Create();
        nint window = 0, bar = 0;
        DateTime lookedAt = DateTime.MinValue;
        try
        {
            while (!_stop)
            {
                (nint Window, Action<string?> Answer) question;
                lock (_sync)
                {
                    if (!_questions.TryDequeue(out question)) question = default;
                }
                if (question.Answer is null)
                {
                    _wake.WaitOne();
                    continue;
                }

                string? address = null;
                if (uia is not null && question.Window != 0 && WindowEnumerator.IsAlive(question.Window))
                {
                    if (question.Window != window || (bar == 0 && DateTime.UtcNow - lookedAt > LookAgain))
                    {
                        UiAutomation.Release(bar);
                        window = question.Window;
                        bar = uia.AddressBarIn(window);
                        lookedAt = DateTime.UtcNow;
                    }
                    address = UiAutomation.ValueOf(bar);
                    if (address is null && bar != 0)
                    {
                        // The browser rebuilt its toolbar (full screen and back, a new profile window): find it again, once.
                        UiAutomation.Release(bar);
                        bar = uia.AddressBarIn(window);
                        lookedAt = DateTime.UtcNow;
                        address = UiAutomation.ValueOf(bar);
                    }
                }
                Action<string?> answer = question.Answer;
                _ui.Post(_ =>
                {
                    if (!_stop) answer(address);
                }, null);
            }
        }
        finally
        {
            UiAutomation.Release(bar);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _stop = true;
            _questions.Clear();
        }
        _wake.Set();
        _thread?.Join(TimeSpan.FromSeconds(2));
        _wake.Dispose();
    }
}
