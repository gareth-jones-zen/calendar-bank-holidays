using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using BackgroundTools.WriteDoor;
using M365Graph;
using WinBackground;

namespace CalendarBankHolidays;

/// <summary>Everything the command line touches outside itself, so tests can give it fakes.</summary>
public sealed class CliHost
{
    public TextWriter Out { get; init; } = Console.Out;
    public TextWriter Err { get; init; } = Console.Error;
    public Func<string, string?> Env { get; init; } = Config.Environment;
    public Func<DateTime> Now { get; init; } = () => DateTime.Now;
    public Func<string, string> Download { get; init; } = Feed.Download;
    public Func<Config, ICalendar> Calendar { get; init; } = config => new GraphCalendar(GraphCalendar.Client(config), config.TimeZone);
    public Action<Config> SignIn { get; init; } = config =>
        GraphCalendar.Client(config).TokenAsync(GraphCalendar.Scopes, true).GetAwaiter().GetResult();
    public Action<string, IEnumerable<string>> Notify { get; init; } = Toast.Notify;
    public Func<ITask> Task { get; init; } = () => new ScheduledTask(Cli.TaskName,
        "Keeps the bank holidays in your calendar (calendar-bank-holidays run).");
    public string ProgramDir { get; init; } = AppContext.BaseDirectory;
    public bool Lock { get; init; } = true;
    /// <summary>How a run retries just after a wake or logon (background-tools-lib's Settle): the machine's own wakes,
    /// within the task's time limit.</summary>
    public SettleOptions Settle { get; init; } = Cli.RunSettle(Cli.TaskTimeLimit);
    /// <summary>How long the run has taken, for its done line in the log (0.8.1); null: timed from the start of Cli.Run,
    /// in time awake (0.8.3, background-tools-lib's AwakeClock).</summary>
    public Func<TimeSpan>? Elapsed { get; init; }
    /// <summary>How long the machine slept during the run, for the done line's ", plus 35 h 31 min asleep" (0.8.3); null:
    /// the same clock's.</summary>
    public Func<TimeSpan>? Asleep { get; init; }
}

/// <summary>calendar-bank-holidays: every bank holiday for the months ahead in your calendar, from GOV.UK's list. Exit codes: 0
/// done; 1 failed; 2 settings, arguments or sign-in.</summary>
public static class Cli
{
    public const string Prog = "calendar-bank-holidays";
    public const string TaskName = "calendar-bank-holidays run";
    public const string BackgroundExe = "calendar-bank-holidays-background.exe";

    private const string Usage = "usage: calendar-bank-holidays [-h] [--version] [--config CONFIG] {plan,run,remove,autostart,sign-in,config,capabilities} ...";

    // Explicit "\n" throughout (a raw literal would take the .cs file's line endings).
    public const string Help =
        Usage + "\n\n" +
        "calendar-bank-holidays: every bank holiday for the months ahead in your Outlook calendar, from GOV.UK's list, so you\n" +
        "never type them in and anything reading your calendar sees the same days. It changes only its own entries,\n" +
        "and takes over a \"Bank holiday\" entry you made by hand on the day. With [family_days] in the settings, also\n" +
        "Mother's Day, Father's Day and Valentine's Day, each with a reminder to get a card and present.\n\n" +
        "    calendar-bank-holidays plan               each bank holiday, and what a run would change\n" +
        "    calendar-bank-holidays run                make the calendar match (--dry-run: say what, change nothing)\n" +
        "    calendar-bank-holidays remove             take out its entries from today on (--dry-run)\n" +
        "    calendar-bank-holidays autostart on       run daily and at logon (off, restart, status)\n" +
        "    calendar-bank-holidays sign-in            sign in to Microsoft (once; opens a browser)\n" +
        "    calendar-bank-holidays config             create the settings file (if missing) and say where it is\n" +
        "    calendar-bank-holidays capabilities       what it honours, one per line (pause)\n\n" +
        "While right-hand pause is in force (pause_file), a run writes nothing and says what it would have done;\n" +
        "remove, run by hand, goes through a soft pause and is refused (exit 2) by a hard one.\n\n" +
        "options:\n" +
        "  -h, --help       show this help message and exit\n" +
        "  --version        show program's version number and exit\n" +
        "  --config CONFIG  settings file (default %APPDATA%\\calendar-bank-holidays\\config.toml)\n";

    private static readonly string[] Commands = ["plan", "run", "remove", "autostart", "sign-in", "config", "capabilities"];

    /// <summary>What this version honours, for right-hand's manifest and <c>pause status</c>: the pause gate at every
    /// calendar write (it sends no text, so no outbound guard).</summary>
    public static readonly IReadOnlyList<string> Capabilities = [Pause.Capability];
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    public static string Version =>
        typeof(Cli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    internal sealed class Options
    {
        public string? Config;
        public string Command = "";
        public List<string> Args = [];
        public bool DryRun;
    }

    private sealed class ArgumentsException(string message) : Exception(message);

    /// <summary>A run that stopped itself rather than write something that looks wrong.</summary>
    public sealed class SafetyStop(string message) : Exception(message);

    /// <summary>How long the scheduled task lets a run take before Task Scheduler stops it.</summary>
    public static readonly TimeSpan TaskTimeLimit = TimeSpan.FromMinutes(5);

    /// <summary>Settle's options for a run: no try is held once the run has gone on for two minutes less than the task's
    /// time limit (less the next wait), so the last try, and its notification, finish before Task Scheduler stops the run.
    /// Without it a failure that lasts the whole settling window (an expired sign-in at logon) could be stopped
    /// mid-run and never notified. The run's time is its time awake, as Task Scheduler's limit is (0.8.2,
    /// background-tools-lib's SettleOptions.ForRun and AwakeClock): on 3 Dec 2026 a run slept 85 minutes in the
    /// middle of its retries, a Stopwatch counted them, and a passing "no such host" on waking was notified.</summary>
    /// <param name="elapsed">The run's time awake so far; an AwakeClock started now when null (tests give their own).</param>
    public static SettleOptions RunSettle(TimeSpan taskLimit, Func<TimeSpan>? elapsed = null, Settling? settling = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null) =>
        SettleOptions.ForRun(taskLimit, "run", elapsed, settling, delay);

    public static int Run(IReadOnlyList<string> argv, CliHost? host = null)
    {
        host ??= new CliHost();
        // Time awake, not a Stopwatch (0.8.3): the other tools' done lines counted a weekend asleep ("took 127719.9 s", 6 Dec 2026).
        using var awake = AwakeClock.StartNew();
        Func<(TimeSpan Awake, TimeSpan Asleep)> elapsed = () => (host.Elapsed?.Invoke() ?? awake.Elapsed, host.Asleep?.Invoke() ?? awake.Asleep);
        Options options;
        try
        {
            var parsed = Parse(argv, host);
            if (parsed is null)
                return 0;
            options = parsed;
        }
        catch (ArgumentsException error)
        {
            host.Err.WriteLine(Usage);
            host.Err.WriteLine($"{Prog}: error: {error.Message}");
            return 2;
        }

        Config? config = null;
        try
        {
            if (options.Command == "capabilities")
            {
                foreach (var capability in Capabilities)
                    host.Out.WriteLine(capability);
                return 0;
            }
            if (options.Command == "config")
            {
                host.Out.WriteLine(CalendarBankHolidays.Config.CreateDefault(options.Config ?? host.Env(CalendarBankHolidays.Config.EnvConfig), host.Env));
                return 0;
            }
            config = CalendarBankHolidays.Config.Load(options.Config, host.Env);
            switch (options.Command)
            {
                case "sign-in":
                    host.SignIn(config);
                    host.Out.WriteLine("Signed in.");
                    return 0;
                case "autostart":
                    return Autostart(config, options.Args[0], host);
            }
            var loaded = config;
            int Work()
            {
                // The lock is taken inside, so it's free while Settle waits between tries.
                using var held = host.Lock ? Locks.Exclusive("calendar-bank-holidays-" + Locks.Key(loaded.Path), 300) : null;
                return options.Command switch
                {
                    "plan" => Apply(loaded, host, dryRun: true, show: true, elapsed),
                    "run" => Apply(loaded, host, options.DryRun, show: options.DryRun, elapsed),
                    _ => Remove(loaded, host, options.DryRun),
                };
            }
            // A run just after a wake or logon that fails on the network or the sign-in is tried again quietly (after
            // 15 s, then every 30 s) until settle_minutes have passed, and only then counted as a failure.
            var code = options.Command == "run" && !options.DryRun
                ? Settle.Run(Work, Logger.Create(config.LogFile, null, clock: host.Now), host.Settle)
                : Work();
            if (options.Command == "run" && !options.DryRun)
                ForgetFailure(config);
            return code;
        }
        catch (Exception error) when (error is UsageException or SignInNeededException)
        {
            host.Err.WriteLine(error.Message);
            if (options.Command == "run" && config is not null && !options.DryRun)
                Failed(config, host, error);
            return 2;
        }
        catch (Exception error)
        {
            host.Err.WriteLine(error is SafetyStop ? error.Message : $"{error.GetType().Name}: {error.Message}");
            if (options.Command == "run" && config is not null && !options.DryRun)
                Failed(config, host, error);
            return 1;
        }
    }

    private static int Apply(Config config, CliHost host, bool dryRun, bool show, Func<(TimeSpan Awake, TimeSpan Asleep)> elapsed)
    {
        var log = dryRun ? (_ => { }) : Logger.Create(config.LogFile, null, clock: host.Now);
        if (!config.Enabled)
        {
            host.Out.WriteLine("Switched off (enabled = false in the settings): nothing done. `calendar-bank-holidays remove` takes its entries out.");
            return 0;
        }
        if (config.DeprecatedScheduleKeys.Count > 0)
            log($"settings: {string.Join(" and ", config.DeprecatedScheduleKeys)} at the top level are deprecated: move them to [schedule]");
        if (!dryRun && !config.Schedule.IsActive(host.Now(), out var why))
        {
            host.Out.WriteLine($"Outside the [schedule] ({why}): nothing done.");
            return 0;
        }
        var first = DateOnly.FromDateTime(host.Now());
        var last = first.AddMonths(config.MonthsAhead);
        var (holidays, note) = Feed.Get(config, host.Download, host.Now());
        if (note.Contains("couldn't", StringComparison.Ordinal))
            log(note);
        var calendar = host.Calendar(config);
        // Each calendar is read once (0.8.1). [family_days] (0.8.0) lists the calendars, and reads them, only when the
        // section is there; then the default calendar's one read, from the family days' first day needed, serves the
        // bank holidays too (until 0.8.1 it was read twice). Everything is read before anything is written.
        var calendars = config.FamilyDays is not null ? calendar.Calendars() : null;
        var home = calendars?.FirstOrDefault(c => c.IsDefault);
        var familyFrom = config.FamilyDays is { } settings ? FamilyPlanner.ReadFrom(settings, first, last) : first;
        var defaultEvents = calendar.Events(home is null ? first : familyFrom, last);
        var plans = Planner.Plan(config, holidays, Within(defaultEvents, first, last), first, last);
        var family = new List<FamilyPlan>();
        var records = LoadState(config.StateFile)["family"]?.DeepClone() as JsonObject ?? [];
        if (config.FamilyDays is { } fd)
        {
            var events = calendars!.SelectMany(c => c == home
                ? defaultEvents.Select(e => e with { CalendarId = c.Id })
                : calendar.CalendarEvents(c, familyFrom, last)).ToList();
            family = FamilyPlanner.Plan(config, fd, holidays, calendars!, events, records, host.Now(), first, last);
        }
        var deletes = plans.Count(p => p.Action == Action.Delete) + family.Count(p => p.Action == Action.Delete);
        if (deletes > config.MaxDeletes)
            throw new SafetyStop($"A run would remove {deletes} entries, more than max_deletes ({config.MaxDeletes}), so nothing was "
                                 + "changed. Check `calendar-bank-holidays plan`; raise max_deletes if it's right.");
        if (show)
        {
            var gate = Pause.Read(config.PauseFile).For(Prog, Clock(host)());
            if (gate.Holds(Actor.Auto))
                host.Out.WriteLine($"{Capital(gate.Describe(Clock(host)(), config.TimeZone)!)}: a run writes nothing until it ends.");
            host.Out.WriteLine($"{config.Region}, {first:dd/MM/yyyy} to {last:dd/MM/yyyy} ({note}):");
            foreach (var p in plans)
                host.Out.WriteLine(Line(p, dryRun));
            if (config.FamilyDays is { } shown)
            {
                var where = string.Join(", ", shown.Days.Where(d => d.Enabled).Select(d => d.Calendar).Distinct()
                    .Select(n => n.Length == 0 ? "the default calendar" : $"\"{n}\""));
                host.Out.WriteLine($"Family days ({(shown.Country.Length > 0 ? shown.Country : "own rules")}{(where.Length > 0 ? ", in " + where : "")}):");
                if (family.Count == 0)
                    host.Out.WriteLine("  none in these months");
                foreach (var p in family)
                    host.Out.WriteLine(Line(p, dryRun));
            }
        }

        var counts = new Dictionary<Action, int>();
        // The pause gate before every write (0.9.0, see Door): a write held is counted, not made; the first run after the
        // pause works out what's true then and does that, so nothing is replayed.
        var door = dryRun ? null : Door(config, host, log);
        var held = new Dictionary<Action, int>();
        bool Held(Action action, string what)
        {
            if (door is null)
                return false;
            var pass = door.Check(Actor.Auto, what);
            if (pass.Go)
                return false;
            if (held.Count == 0)
                pass.Say(host.Out);
            held[action] = held.GetValueOrDefault(action) + 1;
            return true;
        }
        foreach (var p in plans.OrderBy(p => p.Action == Action.Delete ? 0 : 1))
        {
            if (p.Action is Action.Keep or Action.Skip)
                continue;
            if (Held(p.Action, "bank-holiday entry"))
                continue;
            counts[p.Action] = counts.GetValueOrDefault(p.Action) + 1;
            if (dryRun)
                continue;
            try
            {
                var item = Write(calendar, p, log);
                Activity.Changed(config, host.Now, log, p, item);
            }
            catch (GraphDeliveryUnknownException)
            {
                // It may have landed: not sent again. The next run reads the calendar back by the stamp, so it is
                // kept if it did, and written if it didn't. The run stops here and fails, through Failed.
                log($"couldn't confirm: {p.Action.ToString().ToLowerInvariant()} {p.Day:yyyy-MM-dd} \"{(string?)p.Want?["subject"] ?? p.Have?.Subject}\" "
                    + "may have gone; not sent again, and the next run reads the calendar back to check");
                Activity.Changed(config, host.Now, log, p, p.Have?.Id, unconfirmed: true);
                throw;
            }
        }
        // Family days: written first, removed after, so a move between calendars writes the new one before taking out the
        // old. The state file records each entry written, so one the owner deletes isn't written again.
        foreach (var p in family.OrderBy(p => p.Action == Action.Delete ? 1 : 0))
        {
            if (p.Action is Action.Keep or Action.Skip)
            {
                if (!dryRun && p.Action == Action.Keep && p.Have is { } kept && records[p.Property] is null && p.Want is { } w && kept.Hash == Planner.Digest(w))
                {
                    // Written by this tool before a record was kept (or the record was lost): its hash says it was written
                    // with these settings, so that's what it looked like, and an edit since can still be told apart.
                    records[p.Property] = Record(kept.Id, kept.CalendarId, w);
                    SaveFamily(config, records);
                }
                continue;
            }
            if (Held(p.Action, "family-day entry"))
                continue;
            counts[p.Action] = counts.GetValueOrDefault(p.Action) + 1;
            if (dryRun)
                continue;
            try
            {
                string item;
                switch (p.Action)
                {
                    case Action.Create:
                        item = calendar.CreateFamily(p.Calendar!.Id, p.Want!, p.Property);
                        records[p.Property] = Record(item, p.Calendar.Id, p.Want!);
                        log($"added {p.When:yyyy-MM-dd} \"{p.Want!["subject"]}\" ({p.Property}{(p.Note.Length > 0 ? "; " + p.Note : "")})");
                        break;
                    case Action.Update:
                        calendar.UpdateFamily(p.Have!.Id, p.Want!, p.Property);
                        item = p.Have.Id;
                        records[p.Property] = Record(item, p.Have.CalendarId, p.Want!);
                        log($"updated {p.When:yyyy-MM-dd} \"{p.Want!["subject"]}\" ({p.Property})");
                        break;
                    default:
                        calendar.Delete(p.Have!.Id);
                        item = p.Have.Id;
                        if (p.Ends)
                            records.Remove(p.Property);
                        log($"removed {p.When:yyyy-MM-dd} \"{p.Have.Subject}\" ({p.Property}; {p.Note})");
                        break;
                }
                SaveFamily(config, records);
                Activity.FamilyChanged(config, host.Now, log, p, item);
            }
            catch (GraphDeliveryUnknownException)
            {
                log($"couldn't confirm: {p.Action.ToString().ToLowerInvariant()} {p.When:yyyy-MM-dd} \"{(string?)p.Want?["subject"] ?? p.Have?.Subject}\" "
                    + "may have gone; not sent again, and the next run reads the calendar back to check");
                Activity.FamilyChanged(config, host.Now, log, p, p.Have?.Id, unconfirmed: true);
                throw;
            }
        }
        if (!dryRun && config.FamilyDays is not null)
        {
            // Days gone by need no record.
            foreach (var key in records.Select(kv => kv.Key).ToList())
                if (FamilyPlanner.TryKey(key, out var day, out _) && day < first)
                    records.Remove(key);
            SaveFamily(config, records);
        }

        var all = plans.Select(p => p.Action).Concat(family.Select(p => p.Action)).ToList();
        var summary = $"{first:dd/MM/yyyy} to {last:dd/MM/yyyy}: {counts.GetValueOrDefault(Action.Create)} to add, "
                      + $"{counts.GetValueOrDefault(Action.Adopt)} to take over, {counts.GetValueOrDefault(Action.Update)} to update, "
                      + $"{counts.GetValueOrDefault(Action.Delete)} to remove, {all.Count(a => a == Action.Keep)} unchanged, "
                      + $"{all.Count(a => a == Action.Skip)} already there";
        if (dryRun)
            host.Out.WriteLine(summary + " (nothing changed)");
        else
        {
            var done = summary.Replace(" to add", " added").Replace(" to take over", " taken over").Replace(" to update", " updated").Replace(" to remove", " removed");
            if (held.Count > 0)
            {
                var would = string.Join(", ", new[] { (Action.Create, "add"), (Action.Adopt, "take over"), (Action.Update, "update"), (Action.Delete, "remove") }
                    .Where(a => held.ContainsKey(a.Item1)).Select(a => $"{a.Item2} {held[a.Item1]}"));
                done += $"; paused: would {would}, nothing written (the first run after the pause works it out again)";
            }
            host.Out.WriteLine(done);
            var (took, asleep) = elapsed();
            log($"{done} (took {Took(took)}{AwakeClock.AsleepNote(asleep)})");
        }
        return 0;
    }

    /// <summary>The write door (background-tools-lib's WriteDoor, 0.9.0): the pause gate, read afresh before every write to
    /// the calendar. A pause_file that's there but won't read holds every write. No outbound guard: the entries are the
    /// owner's own and carry no text of theirs.</summary>
    internal static WriteDoor Door(Config config, CliHost host, System.Action<string> log) => WriteDoor.Open(new DoorOptions
    {
        Tool = Prog,
        PauseFile = config.PauseFile,
        Log = log,
        Clock = Clock(host),
        Zone = config.TimeZone,
    });

    private static Func<DateTimeOffset> Clock(CliHost host) => () => new DateTimeOffset(host.Now());

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>"19.8 s": how long a run took, for its done line in the log (0.8.1).</summary>
    internal static string Took(TimeSpan time) => $"{time.TotalSeconds.ToString("0.0", En)} s";

    /// <summary>The events that overlap first to last (a read from earlier serves the bank holidays too).</summary>
    internal static List<CalEvent> Within(IReadOnlyList<CalEvent> events, DateOnly first, DateOnly last)
    {
        var from = first.ToDateTime(TimeOnly.MinValue);
        var to = last.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return events.Where(e => e.Start < to && (e.End > from || e.Start >= from)).ToList();
    }

    /// <summary>The family days' records saved, the rest of the state file read again first (GOV.UK's read day and the
    /// failure count share it).</summary>
    private static void SaveFamily(Config config, JsonObject records)
    {
        var state = LoadState(config.StateFile);
        state["family"] = records.DeepClone();
        SaveState(config.StateFile, state);
    }

    private static JsonObject Record(string id, string calendarId, JsonObject want) =>
        new() { ["id"] = id, ["calendar"] = calendarId, ["seen"] = FamilyPlanner.Seen(want) };

    internal static string Line(FamilyPlan p, bool dryRun)
    {
        // What's there for an entry kept (perhaps the owner's edit), else what would be written.
        var shown = p.Action == Action.Keep && p.Have is { } kept ? kept : null;
        var what = shown?.Subject ?? (p.Want is { } w ? (string)w["subject"]! : p.Have?.Subject ?? p.Name);
        var time = shown is not null ? shown.AllDay ? "all day" : shown.Start.ToString("HH:mm", En)
            : p.Want is { } tw && !(bool)tw["isAllDay"]! ? ((string)tw["start"]!["dateTime"]!)[11..16] : "all day";
        var note = p.Note.Length > 0 ? $" ({p.Note})" : "";
        var doing = p.Action switch
        {
            Action.Create => (dryRun ? "add" : "added") + note,
            Action.Update => dryRun ? $"update (now \"{p.Have!.Subject}\")" : "updated",
            Action.Delete => dryRun ? $"remove ({p.Note})" : "removed",
            Action.Skip => $"none added: {p.Note}",
            _ => "unchanged" + note,
        };
        var kind = p.IsReminder ? "reminder" : "day";
        return $"  {p.When.ToString("ddd dd MMM yyyy", En)}  {kind,-8}  {time,-7}  {what,-36}  {doing}";
    }

    /// <summary>Makes one change; the entry's id.</summary>
    private static string? Write(ICalendar calendar, DayPlan p, System.Action<string> log)
    {
        switch (p.Action)
        {
            case Action.Delete:
                calendar.Delete(p.Have!.Id);
                log($"removed {p.Day:yyyy-MM-dd} \"{p.Have.Subject}\" ({p.Note})");
                return p.Have.Id;
            case Action.Update or Action.Adopt:
                calendar.Update(p.Have!.Id, p.Want!);
                log($"{(p.Action == Action.Adopt ? $"took over \"{p.Have.Subject}\" as" : "updated")} {p.Day:yyyy-MM-dd} \"{p.Want!["subject"]}\"");
                return p.Have.Id;
            case Action.Create:
                var id = calendar.Create(p.Want!);
                log($"added {p.Day:yyyy-MM-dd} \"{p.Want!["subject"]}\"");
                return id;
        }
        return null;
    }

    internal static string Line(DayPlan p, bool dryRun)
    {
        var what = p.Want is { } w ? (string)w["subject"]! : p.Have?.Subject ?? "";
        var doing = p.Action switch
        {
            Action.Create => dryRun ? "add" : "added",
            Action.Adopt => dryRun ? $"take over \"{p.Have!.Subject}\"" : "taken over",
            Action.Update => dryRun ? $"update (now \"{p.Have!.Subject}\")" : "updated",
            Action.Delete => dryRun ? $"remove ({p.Note})" : "removed",
            Action.Skip => $"none added: {p.Note}",
            _ => "unchanged",
        };
        var kind = p.Kind == Kind.AllDay ? "all day" : "block";
        return $"  {p.Day.ToString("ddd dd MMM yyyy", En)}  {kind,-7}  {what,-36}  {doing}";
    }

    private static int Remove(Config config, CliHost host, bool dryRun)
    {
        var log = dryRun ? (_ => { }) : Logger.Create(config.LogFile, null, clock: host.Now);
        var first = DateOnly.FromDateTime(host.Now());
        var calendar = host.Calendar(config);
        var events = calendar.Events(first, first.AddMonths(37));
        var owned = events.Where(e => e.OwnedDay is not null).ToList();
        // Family days' entries too (0.8.0), in any of the owner's calendars, with or without [family_days]; the default
        // calendar's from the read above (0.8.1), which carries their property.
        bool Future(CalEvent e) => e.FamilyKey is not null && DateOnly.FromDateTime(e.Start) >= first;
        var calendars = calendar.Calendars();
        var home = calendars.FirstOrDefault(c => c.IsDefault);
        foreach (var c in calendars)
            owned.AddRange(c == home
                ? events.Where(e => e.OwnedDay is null && Future(e)).Select(e => e with { CalendarId = c.Id })
                : calendar.CalendarEvents(c, first, first.AddMonths(37)).Where(Future));
        owned = owned.OrderBy(e => e.Start).ToList();
        var removedFamily = false;
        // Run by hand: a soft pause lets it go (said once), a hard one (or a pause file that won't read) refuses it with
        // exit 2, checked before each delete (0.9.0).
        var door = dryRun ? null : Door(config, host, log);
        var said = false;
        var removed = 0;
        foreach (var e in owned)
        {
            if (door is not null)
            {
                var pass = door.Check(Actor.Hand, "removal");
                if (!pass.Go)
                {
                    pass.Say(host.Err);
                    host.Err.WriteLine(removed == 0 ? "Nothing removed." : $"{removed} removed before the pause; the rest left.");
                    if (removedFamily)
                        ForgetFamily(config);
                    return pass.ExitCode;
                }
                if (!said && pass.Lines.Count > 0)
                    pass.Say(host.Out);
                said = true;
            }
            host.Out.WriteLine($"  {(e.OwnedDay ?? DateOnly.FromDateTime(e.Start)).ToString("ddd dd MMM yyyy", En)}  {e.Subject}");
            if (!dryRun)
            {
                calendar.Delete(e.Id);
                removed++;
                log($"removed {e.OwnedDay ?? DateOnly.FromDateTime(e.Start):yyyy-MM-dd} \"{e.Subject}\" (remove)");
                Activity.Removed(config, host.Now, log, e);
                removedFamily |= e.FamilyKey is not null;
            }
        }
        if (removedFamily)
            ForgetFamily(config);
        host.Out.WriteLine(owned.Count == 0 ? "None of its entries from today on." : $"{owned.Count} {(dryRun ? "to remove (nothing changed)" : "removed")}.");
        return 0;
    }

    /// <summary>The family days' records forgotten after a remove, so a run puts them back (the undo), rather than taking
    /// them as deleted by the owner.</summary>
    private static void ForgetFamily(Config config)
    {
        var state = LoadState(config.StateFile);
        state.Remove("family");
        SaveState(config.StateFile, state);
    }

    private static void Failed(Config config, CliHost host, Exception error)
    {
        try
        {
            Logger.Create(config.LogFile, null, clock: host.Now)($"run failed: {FailureText.Line(error)}{Settle.Note(error)}");
            // Notified on the third failure in a row (0.1.1), as the other tools do: a run on waking can find the network
            // not up yet (19 Nov 2026, 21:54: "Couldn't find login.microsoftonline.com"), and the next run is fine. A sign-in
            // or a safety stop won't clear by itself, so those are notified at once. Once only, until a run succeeds.
            var state = LoadState(config.StateFile);
            var failures = (state["failures"]?.GetValue<int>() ?? 0) + 1;
            state["failures"] = failures;
            if (state["notified"] is null && (failures >= 3 || error is SignInNeededException or SafetyStop))
            {
                if (config.Notify)
                    host.Notify("calendar-bank-holidays couldn't run", [error.Message + Settle.Note(error), $"Log: {config.LogFile}"]);
                state["notified"] = host.Now().ToString("yyyy-MM-ddTHH:mm:ss", En);
            }
            SaveState(config.StateFile, state);
        }
        catch (Exception)
        {
            // nothing more can be done: the exit code says it failed
        }
    }

    private static void ForgetFailure(Config config)
    {
        var state = LoadState(config.StateFile);
        if (state.Remove("failures") | state.Remove("notified") | state.Remove("failing"))
            SaveState(config.StateFile, state);
    }

    internal static JsonObject LoadState(string path)
    {
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : [];
        }
        catch (Exception error) when (error is IOException or System.Text.Json.JsonException)
        {
            return [];
        }
    }

    internal static void SaveState(string path, JsonObject state)
    {
        AtomicFile.Write(path, System.Text.Encoding.UTF8.GetBytes(state.ToJsonString()), "calendar-bank-holidays' state");
    }

    private static int Autostart(Config config, string action, CliHost host)
    {
        // A change Task Scheduler refused (or another copy's task) is one line, with "run it again in a minute" where
        // that may help, never a stack trace.
        try
        {
            return AutostartAction(config, action, host);
        }
        catch (TaskChangeException error)
        {
            return TaskChangeException.Report(error, host.Err, $"autostart {action}");
        }
    }

    private static int AutostartAction(Config config, string action, CliHost host)
    {
        var task = host.Task();
        switch (action)
        {
            case "on":
                var background = Path.Combine(host.ProgramDir, BackgroundExe);
                var exe = File.Exists(background) ? background : Path.Combine(host.ProgramDir, "calendar-bank-holidays.exe");
                var schedule = config.Schedule.ToTaskSchedule(TaskKind.Job, TaskTimeLimit);
                var line = task.Enable(exe, ["--config", config.Path, "run"], Path.GetDirectoryName(config.Path), schedule);
                host.Out.WriteLine($"Autostart is on: '{TaskName}' runs {Describe(config.Schedule)}, and has run now. GOV.UK's list is read at most once a day.\n  {line}");
                return 0;
            case "off":
                host.Out.WriteLine(task.Disable() ? "Autostart is off." : "Autostart was already off.");
                return 0;
            case "restart":
                try
                {
                    host.Out.WriteLine(task.Restart() ? $"Started '{TaskName}' now." : "Autostart is off, so there's nothing to restart.");
                }
                catch (InvalidOperationException error) when (error is not TaskChangeException)
                {
                    host.Err.WriteLine(error.Message);
                    return 1;
                }
                return 0;
            default:
                var info = task.Status();
                if (info is null)
                    host.Out.WriteLine("Autostart is off. `calendar-bank-holidays autostart on` turns it on.");
                else
                {
                    host.Out.WriteLine($"Autostart is on ('{TaskName}').");
                    foreach (var name in new[] { "state", "last_run", "last_result", "next_run", "command" })
                        host.Out.WriteLine($"  {name.Replace('_', ' '),-12} {info.GetValueOrDefault(name, "")}");
                    if (ScheduleDrift.Advice(ScheduleDrift.Check(info, config.Schedule.Fingerprint(TaskKind.Job)), "calendar-bank-holidays") is { } advice)
                        host.Out.WriteLine($"  {advice}");
                }
                return 0;
        }
    }

    /// <summary>The task's triggers in words: "daily at 07:00, at logon" (and the unlock run, when there is one).</summary>
    internal static string Describe(ScheduleSettings s)
    {
        var parts = new List<string>();
        if (s.EveryMinutes is > 0 and var m)
            parts.Add($"every {m} minutes");
        else if (s.DailyAt is { } at)
            parts.Add($"daily at {at}");
        if (s.AtLogon)
            parts.Add("at logon");
        if (s.AfterUnlockMinutes > 0)
            parts.Add($"{s.AfterUnlockMinutes} minute(s) after each unlock");
        return string.Join(", ", parts);
    }

    private static Options? Parse(IReadOnlyList<string> argv, CliHost host)
    {
        var options = new Options();
        var i = 0;
        for (; i < argv.Count && argv[i].StartsWith('-'); i++)
        {
            var arg = argv[i];
            if (arg is "-h" or "--help")
            {
                host.Out.Write(Help);
                return null;
            }
            if (arg == "--version")
            {
                host.Out.WriteLine(Version);
                return null;
            }
            if (arg == "--config")
            {
                if (++i >= argv.Count)
                    throw new ArgumentsException("argument --config: expected one argument");
                options.Config = argv[i];
            }
            else if (arg.StartsWith("--config=", StringComparison.Ordinal))
                options.Config = arg["--config=".Length..];
            else
                throw new ArgumentsException($"unrecognized arguments: {arg}");
        }
        if (i >= argv.Count)
            throw new ArgumentsException("the following arguments are required: command");
        options.Command = argv[i++];
        if (!Commands.Contains(options.Command))
            throw new ArgumentsException($"argument command: invalid choice: '{options.Command}' (choose from {string.Join(", ", Commands.Select(c => $"'{c}'"))})");
        for (; i < argv.Count; i++)
        {
            var arg = argv[i];
            switch (options.Command, arg)
            {
                case (_, "-h" or "--help"):
                    host.Out.Write(Help);
                    return null;
                case ("run" or "remove", "--dry-run"):
                    options.DryRun = true;
                    break;
                default:
                    if (arg.StartsWith('-') && arg != "-")
                        throw new ArgumentsException($"unrecognized arguments: {arg}");
                    options.Args.Add(arg);
                    break;
            }
        }
        var max = options.Command == "autostart" ? 1 : 0;
        if (options.Command == "autostart" && options.Args.Count == 0)
            throw new ArgumentsException("the following arguments are required: action");
        if (options.Args.Count > max)
            throw new ArgumentsException($"unrecognized arguments: {string.Join(" ", options.Args.Skip(max))}");
        if (options.Command == "autostart" && options.Args[0] is not ("on" or "off" or "restart" or "status"))
            throw new ArgumentsException($"argument action: invalid choice: '{options.Args[0]}' (choose from 'on', 'off', 'restart', 'status')");
        return options;
    }
}
