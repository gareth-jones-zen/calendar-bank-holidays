using M365Graph;
using WinBackground;

namespace CalendarBankHolidays.Tests;

/// <summary>The machine's wakes, made up: the last wake and no logon.</summary>
internal sealed class FakeWakes(Func<DateTime?> wake) : IWakeSource
{
    public DateTime? LastWakeUtc() => wake();
    public DateTime? LogonUtc() => null;
}

/// <summary>Settling.Window is one per process (from settle_minutes), so these run on their own.</summary>
[CollectionDefinition("Settling", DisableParallelization = true)]
public sealed class SettlingCollection;

/// <summary>A run just after a wake or logon (background-tools-lib's Settle): a network or sign-in failure is tried
/// again quietly within settle_minutes, and counted only once they've passed.</summary>
[Collection("Settling")]
public sealed class SettleTests : IDisposable
{
    /// <summary>For tests that aren't about settling: never a window, whatever the machine did a moment ago.</summary>
    internal static readonly SettleOptions Off = new() { Window = TimeSpan.Zero };

    private readonly string dir = Path.Combine(Path.GetTempPath(), "calendar-bank-holidays-settle-" + Guid.NewGuid().ToString("N"));
    private readonly FakeCalendar calendar = new();
    private readonly DateTime now = new(2026, 12, 3, 7, 0, 0);
    private DateTime utc = new(2026, 12, 3, 7, 0, 0, DateTimeKind.Utc);
    private readonly List<TimeSpan> waits = [];
    private readonly List<string> notes = [];

    private const string Feed = """
        {"england-and-wales": {"division": "england-and-wales", "events": [
          {"title": "Christmas Day", "date": "2026-12-25", "notes": "", "bunting": true}]}}
        """;

    public SettleTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(dir, true);
        }
        catch (IOException)
        {
        }
    }

    private string Log => File.Exists(Path.Combine(dir, "bh.log")) ? File.ReadAllText(Path.Combine(dir, "bh.log")) : "";

    /// <param name="sleep">Asleep this long in the first wait (the machine's clock runs on, its time awake doesn't, and
    /// the System log has the wake at its end); the run's time is then an AwakeClock's, as a scheduled run's is.</param>
    private (int Code, string Err) Run(string settings, Func<string> download, Func<Config, ICalendar>? calendarFor = null,
        DateTime? wokeUtc = null, bool taskLimit = false, TimeSpan? sleep = null)
    {
        var path = Path.Combine(dir, "config.toml");
        File.WriteAllText(path, $"log_file = '{dir}\\bh.log'\nstate_file = '{dir}\\state.json'\ncache_file = '{dir}\\cache.json'\n"
                                + "time_zone = \"GMT Standard Time\"\n" + settings);
        var errors = new StringWriter();
        var woke = wokeUtc ?? utc.AddMinutes(-1);
        var elapsed = TimeSpan.Zero;
        var monotonic = TimeSpan.Zero;
        using var clock = new AwakeClock(() => monotonic, tick: TimeSpan.Zero);
        var settling = new Settling(new FakeWakes(() => woke), () => utc, TimeSpan.Zero);
        Task Delay(TimeSpan wait, CancellationToken cancel)
        {
            waits.Add(wait);
            if (sleep is { } asleep && waits.Count == 1)
            {
                utc += asleep;
                monotonic += asleep;
                woke = utc;
            }
            for (var second = TimeSpan.Zero; second < wait; second += TimeSpan.FromSeconds(1))
            {
                monotonic += TimeSpan.FromSeconds(1);
                _ = clock.Elapsed;   // the clock's own tick
            }
            utc += wait;
            elapsed += wait;
            return Task.CompletedTask;
        }
        var code = Cli.Run(["--config", path, "run"], new CliHost
        {
            Out = new StringWriter(), Err = errors, Env = _ => null, Now = () => now, Lock = false,
            Calendar = calendarFor ?? (_ => calendar), Notify = (title, lines) => notes.Add(title + ": " + string.Join(" | ", lines)),
            Download = _ => download(),
            Settle = taskLimit
                ? Cli.RunSettle(Cli.TaskTimeLimit, sleep is null ? () => elapsed : () => clock.Elapsed, settling, Delay)
                : new SettleOptions { What = "run", Settling = settling, Delay = Delay },
        });
        return (code, errors.ToString());
    }

    [Fact]
    public void A_run_that_slept_85_minutes_mid_retry_is_settled_from_the_new_wake_not_failed()
    {
        // 3 Dec 2026, 18:05: two calendar tools' runs started in a battery-budget blip, failed, slept 85 minutes in
        // the 15-second wait, and on waking got "no such host": logged "run failed" and counted, because the guard's
        // Stopwatch counted the sleep. 0.8.2: the guard counts time awake (as Task Scheduler's limit does) and Settle
        // settles again from the new wake.
        var tries = 0;
        var (code, error) = Run("", () => Feed, _ => ++tries < 3
            ? throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known. (graph.microsoft.com:443)")
            : calendar, wokeUtc: utc.AddSeconds(-4), taskLimit: true, sleep: TimeSpan.FromMinutes(85));
        Assert.True(code == 0, error);
        Assert.Equal(3, tries);
        Assert.Equal([TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)], waits);
        Assert.Contains("settle: the machine slept during the retries and woke at", Log);
        Assert.Contains("settle: run worked on try 3", Log);
        Assert.DoesNotContain("run failed:", Log.Replace("settle: held, not notified: run failed", ""));
        Assert.Empty(notes);
        Assert.Single(calendar.Writes);
    }

    [Fact]
    public void A_network_failure_just_after_waking_is_retried_quietly_and_the_run_goes_through()
    {
        var tries = 0;
        var (code, error) = Run("", () => ++tries < 3 ? throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known. (login.microsoftonline.com:443)") : Feed);
        Assert.True(code == 0, error);
        Assert.Equal(3, tries);
        Assert.Equal([TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)], waits);
        Assert.Contains("settle: held, not notified: run failed", Log);
        Assert.Contains("settle: run worked on try 3", Log);
        Assert.DoesNotContain("run failed:", Log.Replace("settle: held, not notified: run failed", ""));
        Assert.Empty(notes);
        Assert.Single(calendar.Writes);
    }

    [Fact]
    public void Graph_throttling_just_after_waking_is_held_and_the_run_goes_through()
    {
        // 3 Dec 2026: a 429 on GET /me/calendarView seconds after a wake, when every tool runs at once. Through the
        // run's own Settle options (the task limit's Classify), as a scheduled run has them.
        var tries = 0;
        var (code, error) = Run("", () => Feed, _ => ++tries < 3
            ? throw new GraphRequestException(System.Net.HttpStatusCode.TooManyRequests, "GET", "/me/calendarView",
                """{"error":{"code":"TooManyRequests","message":"ApplicationThrottled"}}""", TimeSpan.FromSeconds(10))
            : calendar, taskLimit: true);
        Assert.True(code == 0, error);
        Assert.Equal(3, tries);
        Assert.Equal([TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)], waits);
        Assert.Contains("settle: held, not notified: run failed", Log);
        Assert.Contains("(throttled: ", Log);
        Assert.Contains("settle: run worked on try 3", Log);
        Assert.Empty(notes);
        Assert.Single(calendar.Writes);
    }

    [Fact]
    public void A_sign_in_still_failing_after_the_window_is_notified_once_with_when_it_started()
    {
        var (code, _) = Run("", () => Feed, _ => throw new SignInNeededException("No cached sign-in."));
        Assert.Equal(2, code);
        Assert.True(utc >= new DateTime(2026, 12, 3, 7, 4, 0, DateTimeKind.Utc), "kept trying until the window had passed");
        Assert.Contains("run failed: SignInNeededException: No cached sign-in. (also failing since", Log);
        var note = Assert.Single(notes);
        Assert.Contains("No cached sign-in. (also failing since", note);
    }

    [Fact]
    public void Retries_stop_in_time_for_the_last_try_to_finish_inside_the_tasks_time_limit()
    {
        // The task stops a run after 5 minutes: nothing is held once 3 minutes (less the next wait) have gone.
        var (code, _) = Run("settle_minutes = 10\n", () => Feed, _ => throw new SignInNeededException("No cached sign-in."), taskLimit: true);
        Assert.Equal(2, code);
        Assert.Equal([15, 30, 30, 30, 30, 30], waits.Select(w => (int)w.TotalSeconds));
        Assert.Contains("run failed: SignInNeededException: No cached sign-in. (also failing since", Log);
        Assert.Single(notes);
    }

    [Fact]
    public void Outside_the_window_a_failure_is_counted_at_once_and_settle_minutes_0_turns_it_off()
    {
        var (code, _) = Run("", () => throw new HttpRequestException(HttpRequestError.NameResolutionError, "no network"), wokeUtc: utc.AddMinutes(-20));
        Assert.Equal(1, code);
        Assert.Empty(waits);
        Assert.Contains("run failed: HttpRequestException: no network", Log);

        (code, _) = Run("settle_minutes = 0\n", () => throw new HttpRequestException(HttpRequestError.NameResolutionError, "no network"));
        Assert.Equal(1, code);
        Assert.Empty(waits);
    }

    [Fact]
    public void Settle_minutes_out_of_range_is_a_settings_error()
    {
        var (code, error) = Run("settle_minutes = 61\n", () => Feed);
        Assert.Equal(2, code);
        Assert.Contains("settle_minutes should be a whole number of minutes from 0 to 60", error);
        Settling.Window = TimeSpan.FromMinutes(Settling.DefaultMinutes);
    }
}
