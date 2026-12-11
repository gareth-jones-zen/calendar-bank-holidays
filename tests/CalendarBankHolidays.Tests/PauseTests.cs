using ActivityJournal;
using WinBackground;

namespace CalendarBankHolidays.Tests;

/// <summary>0.9.0: the pause gate (background-tools-lib's WriteDoor) before every calendar write. A run is unattended
/// (Actor.Auto): paused, it writes nothing, says what it would have done, and the first run after the pause works it
/// out again. remove is by hand (Actor.Hand): a soft pause lets it go, a hard one refuses it with exit 2.</summary>
public sealed class PauseTests : IDisposable
{
    private readonly string dir = TestTemp.NewFolder("pause");
    private readonly FakeCalendar calendar = new();
    private readonly DateTime now = new(2026, 12, 3, 9, 0, 0);

    private const string Feed = """
        {"england-and-wales": {"division": "england-and-wales", "events": [
          {"title": "Christmas Day", "date": "2026-12-25", "notes": "", "bunting": true},
          {"title": "Boxing Day", "date": "2026-12-28", "notes": "Substitute day", "bunting": true}]}}
        """;

    private const string Settings = "time_zone = \"GMT Standard Time\"\n[block]\nenabled = true\n";

    private const string Family = """
        [family_days]
        country = "GB"

        [family_days.valentines_day]
        enabled = true
        reminder = true
        weeks_before = 1

        """;

    public void Dispose() => TestTemp.Delete(dir);

    private string PausePath => Path.Combine(dir, "state", "pause.json");
    private string LogText => File.Exists(Path.Combine(dir, "bh.log")) ? File.ReadAllText(Path.Combine(dir, "bh.log")) : "";
    private string JournalPath => Path.Combine(dir, "journal.jsonl");

    private DateTimeOffset At(DateTime local) => new(local);

    private void Pause(string scope = "all", bool hard = false, DateTime? until = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PausePath)!);
        var state = PauseState.Empty.With(scope, At(now.AddHours(-2)), until is { } u ? At(u) : null, "Kestrel week", hard);
        File.WriteAllBytes(PausePath, state.ToBytes());
    }

    private (int Code, string Out, string Err) Run(string settings, params string[] args)
    {
        var path = Path.Combine(dir, "config.toml");
        File.WriteAllText(path, $"log_file = '{dir}\\bh.log'\nstate_file = '{dir}\\state.json'\ncache_file = '{dir}\\cache.json'\n"
                                + $"journal_file = '{dir}\\journal.jsonl'\npause_file = '{PausePath}'\n" + settings);
        var output = new StringWriter();
        var error = new StringWriter();
        var code = Cli.Run(["--config", path, .. args], new CliHost
        {
            Out = output, Err = error, Env = _ => null, Now = () => now, Calendar = _ => calendar, Lock = false,
            Notify = (_, _) => { }, Download = _ => Feed, Settle = SettleTests.Off,
        });
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Paused_a_run_writes_nothing_and_says_what_it_would_have_done_and_after_the_pause_works_it_out_again()
    {
        Pause();
        var (code, output, _) = Run(Settings + Family, "run");
        Assert.Equal(0, code);
        Assert.Empty(calendar.Writes);
        Assert.Contains("Paused (all) since 07:00, until resumed: Kestrel week: held, nothing sent.", output);
        Assert.Contains("0 added", output);
        Assert.Contains("paused: would add 6, nothing written", output);   // 2 days x (all day + block), Valentine's day and reminder
        Assert.Contains("bank-holiday entry: held, nothing sent (paused (all) since 07:00, until resumed: Kestrel week; by auto)", LogText);
        Assert.Contains("family-day entry: held, nothing sent", LogText);
        Assert.False(File.Exists(JournalPath));

        // The plan says so too, and writes nothing.
        (code, output, _) = Run(Settings + Family, "plan");
        Assert.Equal(0, code);
        Assert.StartsWith("Paused (all) since 07:00, until resumed: Kestrel week: a run writes nothing until it ends.", output);

        // Resumed: the next run writes what's true now, once.
        File.Delete(PausePath);
        (code, output, _) = Run(Settings + Family, "run");
        Assert.Equal(0, code);
        Assert.Equal(6, calendar.Writes.Count);
        Assert.Contains("6 added", output);
        Assert.DoesNotContain("paused", output);
        Assert.Equal(6, new Journal(JournalPath).Read().Count);
    }

    [Fact]
    public void Another_tools_pause_and_an_ended_one_hold_nothing()
    {
        Pause("calendar-room-booking");
        Assert.Equal(0, Run(Settings, "run").Code);
        Assert.Equal(4, calendar.Writes.Count);

        calendar.Writes.Clear();
        calendar.Items.Clear();
        Pause(until: now.AddMinutes(-1));
        Assert.Equal(0, Run(Settings, "run").Code);
        Assert.Equal(4, calendar.Writes.Count);
    }

    [Fact]
    public void Its_own_pause_holds_it()
    {
        Pause("calendar-bank-holidays");
        var (code, output, _) = Run(Settings, "run");
        Assert.Equal(0, code);
        Assert.Empty(calendar.Writes);
        Assert.Contains("Paused (calendar-bank-holidays) since 07:00", output);
    }

    [Fact]
    public void A_pause_file_that_wont_read_holds_every_write_by_hand_too()
    {
        Assert.Equal(0, Run(Settings, "run").Code);
        calendar.Writes.Clear();
        calendar.Items.Remove(calendar.Find("Boxing Day"));   // a run would put it back
        Directory.CreateDirectory(Path.GetDirectoryName(PausePath)!);
        File.WriteAllText(PausePath, "{ not json");

        var (code, output, _) = Run(Settings, "run");
        Assert.Equal(0, code);
        Assert.Empty(calendar.Writes);
        Assert.Contains("The pause file", output);
        Assert.Contains("paused: would add 1, nothing written", output);

        var (removeCode, _, error) = Run(Settings, "remove");
        Assert.Equal(2, removeCode);
        Assert.Empty(calendar.Writes);
        Assert.Contains("`right-hand resume` rewrites it.", error);
    }

    [Fact]
    public void Remove_by_hand_goes_through_a_soft_pause_and_a_hard_one_refuses_it_with_exit_2()
    {
        Assert.Equal(0, Run(Settings, "run").Code);
        calendar.Writes.Clear();

        Pause(hard: true);
        var (code, output, error) = Run(Settings, "remove");
        Assert.Equal(2, code);
        Assert.Empty(calendar.Writes);
        Assert.Contains("Paused hard (all) since 07:00, until resumed: Kestrel week: held, nothing sent. `right-hand resume` first.", error);
        Assert.Contains("Nothing removed.", error);
        Assert.Contains("removal: held, nothing sent", LogText);
        Assert.DoesNotContain("  Fri 25 Dec", output);

        // --dry-run writes nothing, so it isn't asked.
        Assert.Equal(0, Run(Settings, "remove", "--dry-run").Code);

        Pause();
        (code, output, _) = Run(Settings, "remove");
        Assert.Equal(0, code);
        Assert.Equal(4, calendar.Writes.Count);
        Assert.Single(output.Split('\n'), l => l.Contains("this goes because you ran it by hand", StringComparison.Ordinal));
        Assert.Contains("goes because it was run by hand", LogText);
        Assert.All(new Journal(JournalPath).Read().Where(l => l.What == "remove"), l => Assert.Equal(By.Hand, l.By));
    }

    [Fact]
    public void Pause_file_comes_from_the_base_and_capabilities_says_pause()
    {
        File.WriteAllText(Path.Combine(dir, "base-config.toml"), $"pause_file = '{PausePath}'\norg_domains = [\"example.com\"]\n");
        Pause();
        var path = Path.Combine(dir, "own.toml");
        File.WriteAllText(path, $"base = \"base-config.toml\"\nlog_file = '{dir}\\bh.log'\nstate_file = '{dir}\\state.json'\ncache_file = '{dir}\\cache.json'\n" + Settings);
        var output = new StringWriter();
        Assert.Equal(0, Cli.Run(["--config", path, "run"], new CliHost
        {
            Out = output, Err = new StringWriter(), Env = _ => null, Now = () => now, Calendar = _ => calendar, Lock = false,
            Notify = (_, _) => { }, Download = _ => Feed, Settle = SettleTests.Off,
        }));
        Assert.Empty(calendar.Writes);
        Assert.Equal(CalendarBankHolidays.Config.Load(path, _ => null).PauseFile, PausePath);

        var caps = new StringWriter();
        Assert.Equal(0, Cli.Run(["capabilities"], new CliHost { Out = caps, Err = new StringWriter(), Env = _ => null }));
        Assert.Equal("pause\n", caps.ToString().ReplaceLineEndings("\n"));
    }
}
