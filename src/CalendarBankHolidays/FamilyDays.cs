using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CalendarBankHolidays;

/// <summary>When a day falls in a year: Easter and some days either side ("easter-21"), a weekday of a month ("2nd sunday
/// may", "last sunday may"), or a fixed date ("03-19"). France's Mother's Day is "last sunday may unless whit sunday":
/// a week later when the last Sunday in May is Whit Sunday (Pentecost).</summary>
public sealed partial class DateRule
{
    private static readonly string[] Months =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    private static readonly string[] Ordinals = ["1st", "2nd", "3rd", "4th"];

    private readonly Func<int, DateOnly> at;

    private DateRule(string text, Func<int, DateOnly> at)
    {
        Text = text;
        this.at = at;
    }

    /// <summary>The rule as written in the settings.</summary>
    public string Text { get; }

    /// <summary>The day in a year.</summary>
    public DateOnly In(int year) => at(year);

    public override string ToString() => Text;

    /// <summary>Easter Sunday in the Gregorian calendar (the anonymous algorithm, as Meeus gives it).</summary>
    public static DateOnly Easter(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }

    /// <summary>A rule from its text. Throws FormatException saying what's accepted.</summary>
    public static DateRule Parse(string text)
    {
        var t = Spaces().Replace(text.Trim().ToLowerInvariant(), " ");
        var easter = EasterRule().Match(t);
        if (easter.Success)
        {
            var offset = easter.Groups[1].Success ? int.Parse(easter.Groups[1].Value.Replace(" ", ""), CultureInfo.InvariantCulture) : 0;
            if (offset is < -100 or > 100)
                throw new FormatException("an Easter rule is easter-N or easter+N, N up to 100 days");
            return new DateRule(text, year => Easter(year).AddDays(offset));
        }
        var fixedDay = FixedRule().Match(t);
        if (fixedDay.Success)
        {
            var month = int.Parse(fixedDay.Groups[1].Value, CultureInfo.InvariantCulture);
            var day = int.Parse(fixedDay.Groups[2].Value, CultureInfo.InvariantCulture);
            if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2027, month))
                throw new FormatException($"\"{text}\" isn't a date in every year (MM-DD, as \"03-19\")");
            return new DateRule(text, year => new DateOnly(year, month, day));
        }
        var nth = WeekdayRule().Match(t);
        if (nth.Success)
        {
            var which = nth.Groups[1].Value;
            var weekday = Enum.Parse<DayOfWeek>(nth.Groups[2].Value, ignoreCase: true);
            var name = nth.Groups[3].Value;
            var month = Array.FindIndex(Months, m => m == name || (name.Length == 3 && m.StartsWith(name, StringComparison.Ordinal))) + 1;
            if (month == 0)
                throw new FormatException($"\"{nth.Groups[3].Value}\" isn't a month");
            var notWhit = nth.Groups[4].Success;
            return new DateRule(text, year =>
            {
                DateOnly day;
                if (which == "last")
                {
                    day = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
                    while (day.DayOfWeek != weekday)
                        day = day.AddDays(-1);
                }
                else
                {
                    day = new DateOnly(year, month, 1);
                    while (day.DayOfWeek != weekday)
                        day = day.AddDays(1);
                    day = day.AddDays(7 * Array.IndexOf(Ordinals, which));
                }
                return notWhit && day == Easter(year).AddDays(49) ? day.AddDays(7) : day;
            });
        }
        throw new FormatException("a rule is easter-N or easter+N (\"easter-21\"), a weekday of a month (\"2nd sunday may\", "
                                  + "\"last sunday may\", 1st to 4th or last), or a date (\"03-19\")");
    }

    [GeneratedRegex(@"^easter\s*([+-]\s*\d{1,3})?$", RegexOptions.CultureInvariant)]
    private static partial Regex EasterRule();

    [GeneratedRegex(@"^(\d{2})-(\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex FixedRule();

    [GeneratedRegex(@"^(1st|2nd|3rd|4th|last) (monday|tuesday|wednesday|thursday|friday|saturday|sunday) (?:in |of )?([a-z]+)( unless whit sunday)?$", RegexOptions.CultureInvariant)]
    private static partial Regex WeekdayRule();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>One of the days in [family_days]: its key (mothers_day), its name ("Mother's Day"), and how its entries
/// look. <see cref="Calendar"/> is the Outlook calendar it goes in, by name ("" for the default calendar).</summary>
public sealed record FamilyDay(string Key, string Name, bool Enabled, DateRule Rule, string Title, bool Reminder, int WeeksBefore,
    string ReminderTitle, Regex Match, string Calendar, string Body, string ReminderBody);

/// <summary>[family_days]: Mother's Day, Father's Day and Valentine's Day, each an all-day entry on the day and a
/// reminder some weeks before, from a country's dates. Null in <see cref="Config"/> when the section is missing (then
/// the tool writes none).</summary>
public sealed partial record FamilyDays(string Country, IReadOnlyList<string> Categories, string Sensitivity, TimeOnly? ReminderAt, int ReminderMinutes,
    bool Popup, IReadOnlyList<FamilyDay> Days)
{
    /// <summary>The days, in this order always (a reminder's slot on a shared day follows it).</summary>
    public static readonly string[] Keys = ["mothers_day", "fathers_day", "valentines_day"];

    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["mothers_day"] = "Mother's Day", ["fathers_day"] = "Father's Day", ["valentines_day"] = "Valentine's Day",
    };

    /// <summary>Each country's rules: Mother's Day, Father's Day, Valentine's Day. Sources in the README.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Countries = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["GB"] = ["easter-21", "3rd sunday june", "02-14"],
        ["IE"] = ["easter-21", "3rd sunday june", "02-14"],
        ["US"] = ["2nd sunday may", "3rd sunday june", "02-14"],
        ["CA"] = ["2nd sunday may", "3rd sunday june", "02-14"],
        ["IN"] = ["2nd sunday may", "3rd sunday june", "02-14"],
        ["NL"] = ["2nd sunday may", "3rd sunday june", "02-14"],
        ["AU"] = ["2nd sunday may", "1st sunday september", "02-14"],
        ["NZ"] = ["2nd sunday may", "1st sunday september", "02-14"],
        ["DE"] = ["2nd sunday may", "easter+39", "02-14"],
        ["IT"] = ["2nd sunday may", "03-19", "02-14"],
        ["ES"] = ["1st sunday may", "03-19", "02-14"],
        ["FR"] = ["last sunday may unless whit sunday", "3rd sunday june", "02-14"],
    };

    /// <summary>What an entry already there must match to count as the day's, or its reminder (decision 7): the
    /// English name, and the country's own where it has one. Apostrophes are made straight before matching.</summary>
    public static string DefaultMatch(string key, string? country)
    {
        var english = key switch
        {
            "mothers_day" => "mother'?s day|mothering sunday",
            "fathers_day" => "father'?s day",
            _ => "valentine'?s",
        };
        var local = (key, country) switch
        {
            ("mothers_day", "DE") => "muttertag",
            ("fathers_day", "DE") => "vatertag",
            ("mothers_day", "NL") => "moederdag",
            ("fathers_day", "NL") => "vaderdag",
            ("mothers_day", "FR") => "f[eê]te des m[eè]res",
            ("fathers_day", "FR") => "f[eê]te des p[eè]res",
            ("mothers_day", "IT") => "festa della mamma",
            ("fathers_day", "IT") => "festa del pap[aà]",
            ("mothers_day", "ES") => "d[ií]a de la madre",
            ("fathers_day", "ES") => "d[ií]a del padre",
            ("valentines_day", "FR") => "saint[- ]valentin",
            ("valentines_day", "IT") => "san valentino",
            ("valentines_day", "ES") => "san valent[ií]n",
            _ => null,
        };
        return local is null ? english : $"{english}|{local}";
    }

    public const string DefaultTitle = "{name}";
    public const string DefaultReminderTitle = "Get a {name} card and present";
    public const string DefaultBody = "Added by calendar-bank-holidays from [family_days] in its settings, where the day can be switched off. A change you make here is kept.";
    public const string DefaultReminderBody = "{name} is {date}. Added by calendar-bank-holidays from [family_days] in its settings, where the reminder can be switched off.";
    public static readonly string[] SensitivityValues = ["normal", "personal", "private", "confidential"];
    public static readonly string[] Placeholders = ["name", "date"];

    /// <summary>Text with {name} and {date} filled ({date} as "Sun 7 Mar").</summary>
    public static string Fill(string template, string name, DateOnly date) =>
        template.Replace("{name}", name, StringComparison.Ordinal)
            .Replace("{date}", date.ToString("ddd d MMM", CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>The first placeholder in a text that isn't {name} or {date}, or null.</summary>
    public static string? UnknownPlaceholder(string text) =>
        Braces().Matches(text).Select(m => m.Groups[1].Value).FirstOrDefault(p => !Placeholders.Contains(p));

    [GeneratedRegex(@"\{([^{}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Braces();
}

/// <summary>One of the owner's own Outlook calendars.</summary>
public sealed record CalendarInfo(string Id, string Name, bool IsDefault);

/// <summary>One family-day entry (the day, or its reminder) and what to do. <see cref="Key"/> is the day's key, with
/// "_reminder" for a reminder; <see cref="When"/> the entry's own date; <see cref="Calendar"/> where it's written.</summary>
public sealed record FamilyPlan(DateOnly Day, string Key, string Name, DateOnly When, JsonObject? Want, CalEvent? Have, Action Action,
    string Note = "", CalendarInfo? Calendar = null)
{
    /// <summary>The value of the entry's own property: "2027-03-07 mothers_day".</summary>
    public string Property => FamilyPlanner.PropertyValue(Day, Key);

    public bool IsReminder => Key.EndsWith(FamilyPlanner.ReminderSuffix, StringComparison.Ordinal);

    /// <summary>A removal that ends the entry (switched off, or not the day any more), so its record goes too; not a
    /// second copy, nor the old one of a move.</summary>
    public bool Ends { get; init; }
}

/// <summary>What to write for [family_days] (decisions 4-15 of the design of 3 Dec 2026). Pure: the calendar's entries
/// and the state file's record of what was written come in, the plans go out.</summary>
public static class FamilyPlanner
{
    public const string ReminderSuffix = "_reminder";
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    /// <summary>How far back the calendar is read: the longest reminder (12 weeks) and a little.</summary>
    public const int DaysBack = 90;

    /// <summary>The first day the calendars are read from for the family days (0.8.1): DaysBack before the earliest
    /// day switched on from first to last, or first when that's later. A day's reminder and an entry of yours that
    /// counts as it fall within DaysBack before the day, so nothing earlier is needed, and when no day is within
    /// DaysBack of today (most of the year) nothing before today is read at all. Until 0.8.1 every run read from
    /// DaysBack before today.</summary>
    public static DateOnly ReadFrom(FamilyDays settings, DateOnly first, DateOnly last)
    {
        var from = first;
        foreach (var day in settings.Days.Where(d => d.Enabled))
            for (var year = first.Year; year <= last.Year; year++)
                if (day.Rule.In(year) is var d && d >= first && d <= last && d.AddDays(-DaysBack) < from)
                    from = d.AddDays(-DaysBack);
        return from;
    }

    public static string PropertyValue(DateOnly day, string key) => $"{day:yyyy-MM-dd} {key}";

    /// <summary>The calendar a day's entries go in: the default calendar for "", else the owner's calendar of that name.</summary>
    public static CalendarInfo Target(string name, IReadOnlyList<CalendarInfo> calendars)
    {
        if (name.Length == 0)
            return calendars.FirstOrDefault(c => c.IsDefault) ?? calendars.FirstOrDefault()
                ?? throw new UsageException("family_days: no calendar of yours could be found to write in.");
        return calendars.FirstOrDefault(c => string.Equals(c.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? throw new UsageException($"family_days.calendar \"{name}\" isn't one of your calendars (yours: {string.Join(", ", calendars.Select(c => $"\"{c.Name}\""))}; \"\" is the default calendar).");
    }

    /// <summary>Monday to Friday, and not a bank holiday.</summary>
    public static bool Working(DateOnly day, ISet<DateOnly> holidays) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.Contains(day);

    /// <summary>The reminder's day: N weeks before, or the working day before that when it isn't one (a Sunday's is the
    /// Friday; a Friday that's a bank holiday, the Thursday).</summary>
    public static DateOnly ReminderDay(DateOnly day, int weeks, ISet<DateOnly> holidays)
    {
        var at = day.AddDays(-7 * weeks);
        while (!Working(at, holidays))
            at = at.AddDays(-1);
        return at;
    }

    /// <summary>What an entry looks like, for telling an owner's edit apart: its title, times and whether it's all day.</summary>
    public static string Seen(string subject, DateTime start, DateTime end, bool allDay) =>
        $"{subject}|{start.ToString("yyyy-MM-ddTHH:mm", En)}|{end.ToString("yyyy-MM-ddTHH:mm", En)}|{(allDay ? "all-day" : "timed")}";

    public static string Seen(CalEvent e) => Seen(e.Subject, e.Start, e.End, e.AllDay);

    public static string Seen(JsonObject body) =>
        Seen((string)body["subject"]!, DateTime.Parse((string)body["start"]!["dateTime"]!, En), DateTime.Parse((string)body["end"]!["dateTime"]!, En), (bool)body["isAllDay"]!);

    private static string Plain(string text) => text.Replace('’', '\'').Replace('‘', '\'').Replace('`', '\'');

    /// <summary>The plans, from first (today) to last. events: every entry in the owner's own calendars from DaysBack
    /// before first to last; state: the record of what was written ("2027-03-07 mothers_day": { id, calendar, seen }).</summary>
    public static List<FamilyPlan> Plan(Config config, FamilyDays settings, IReadOnlyList<Holiday> holidays, IReadOnlyList<CalendarInfo> calendars,
        IReadOnlyList<CalEvent> events, JsonObject state, DateTime now, DateOnly first, DateOnly last)
    {
        var today = first;
        var bankHolidays = holidays.Select(h => h.Date).ToHashSet();
        var owned = events.Where(e => e.FamilyKey is not null).GroupBy(e => e.FamilyKey!).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var others = events.Where(e => e.FamilyKey is null && e.OwnedDay is null && !e.Cancelled).ToList();
        var plans = new List<FamilyPlan>();
        var wanted = new HashSet<string>(StringComparer.Ordinal);

        // The days in the window, in the fixed order of the days, then by date.
        var occasions = new List<(FamilyDay Day, DateOnly Date)>();
        foreach (var day in settings.Days)
            for (var year = first.Year; year <= last.Year; year++)
                if (day.Rule.In(year) is var d && d >= first && d <= last)
                    occasions.Add((day, d));

        // Pass 1: each wanted entry's own facts (where it goes, what's there).
        var pending = new List<Pending>();
        foreach (var (day, date) in occasions)
        {
            if (!day.Enabled)
                continue;
            var target = Target(day.Calendar, calendars);
            pending.Add(new Pending(day, date, day.Key, date, target));
            if (day.Reminder)
            {
                var normal = ReminderDay(date, day.WeeksBefore, bankHolidays);
                pending.Add(new Pending(day, date, day.Key + ReminderSuffix, normal, target));
            }
        }

        // Pass 2: what to do with each, before the reminders' slots (a skipped or kept one takes no slot).
        foreach (var p in pending)
        {
            var key = PropertyValue(p.Date, p.Key);
            wanted.Add(key);
            var record = state[key] as JsonObject;
            var have = (owned.GetValueOrDefault(key) ?? []).OrderBy(e => e.CalendarId == p.Target.Id ? 0 : 1).ThenBy(e => e.Start).ToList();
            foreach (var extra in have.Skip(1).Where(e => DateOnly.FromDateTime(e.Start) >= today))
                plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, DateOnly.FromDateTime(extra.Start), null, extra, Action.Delete, "a second one for the day"));
            p.Record = record;
            if (have.FirstOrDefault() is { } current)
            {
                p.Have = current;
                if (DateOnly.FromDateTime(current.Start) < today)
                    p.Decided = (Action.Keep, "in the past");
                else if (p.IsReminder && p.When < today)
                    p.Decided = (Action.Keep, "written late, and left there");
                continue;
            }
            if (record is not null)
            {
                p.Decided = (Action.Skip, "you deleted it, so it isn't added again");
                continue;
            }
            if (Existing(p, others) is { } there)
            {
                p.Decided = (Action.Skip, $"\"{there.Subject}\" is already there");
                continue;
            }
            if (p.IsReminder && p.When < today)
            {
                // A first run after the reminder's day: the next working day, if that's at least two days before.
                var late = today;
                var timePassed = settings.ReminderAt is { } at && TimeOnly.FromDateTime(now) >= at;
                while (!Working(late, bankHolidays) || (late == today && timePassed))
                    late = late.AddDays(1);
                if (late > p.Date.AddDays(-2))
                {
                    p.Decided = (Action.Skip, $"too late for a reminder: {p.Day.Name} is {p.Date.ToString("ddd d MMM", En)}");
                    continue;
                }
                p.LateNote = $"late: {p.When.ToString("ddd d MMM", En)} has passed";
                p.When = late;
            }
        }

        // Pass 3: the reminders' times. Two on one day take the next free slot after the first, in the days' order.
        var step = Math.Max(30, (settings.ReminderMinutes + 29) / 30 * 30);
        foreach (var group in pending.Where(p => p.IsReminder && p.Decided is null).GroupBy(p => p.When))
        {
            var i = 0;
            foreach (var p in group.OrderBy(p => Array.IndexOf(FamilyDays.Keys, p.Day.Key)).ThenBy(p => p.Date))
                p.Slot = i++;
        }
        foreach (var p in pending)
        {
            var want = Body(config, settings, p);
            if (p.Have is { } current)
            {
                var edited = p.Record is { } r && r["seen"]?.GetValue<string>() is { } seen && seen != Seen(current);
                if (p.Decided is { } decided)
                    plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, DateOnly.FromDateTime(current.Start), want, current, decided.Item1, decided.Item2, p.Target));
                else if (current.CalendarId != p.Target.Id)
                {
                    if (edited)
                        plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, DateOnly.FromDateTime(current.Start), want, current, Action.Keep,
                            "you've changed it, so it stays in its calendar", p.Target));
                    else
                    {
                        plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, p.When, want, null, Action.Create, $"moved from \"{CalendarName(current.CalendarId, calendars)}\"", p.Target));
                        plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, DateOnly.FromDateTime(current.Start), null, current, Action.Delete, $"moved to \"{p.Target.Name}\""));
                    }
                }
                else if (current.Hash == Planner.Digest(want!))
                    plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, DateOnly.FromDateTime(current.Start), want, current, Action.Keep,
                        Seen(current) != Seen(want!) ? "you've changed it, so it's left as it is" : "", p.Target));
                else if (edited)
                    plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, DateOnly.FromDateTime(current.Start), want, current, Action.Keep,
                        "you've changed it, so it's left as it is", p.Target));
                else
                    plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, p.When, want, current, Action.Update, "", p.Target));
                continue;
            }
            if (p.Decided is { } skip)
                plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, p.When, want, null, skip.Item1, skip.Item2, p.Target));
            else
                plans.Add(new FamilyPlan(p.Date, p.Key, p.Day.Name, p.When, want, null, Action.Create, p.LateNote ?? "", p.Target));
        }

        // The tool's own entries no one wants any more: a day or reminder switched off, or a day that moved (a new
        // country or rule). Only from today on, and only for days in the window.
        foreach (var (key, entries) in owned)
        {
            if (wanted.Contains(key) || !TryKey(key, out var day, out var kind) || day < first || day > last)
                continue;
            var baseKey = kind.EndsWith(ReminderSuffix, StringComparison.Ordinal) ? kind[..^ReminderSuffix.Length] : kind;
            var setting = settings.Days.FirstOrDefault(d => d.Key == baseKey);
            var why = setting is not null && setting.Rule.In(day.Year) == day ? "switched off" : "not the day any more";
            foreach (var e in entries.Where(e => DateOnly.FromDateTime(e.Start) >= today))
                plans.Add(new FamilyPlan(day, kind, setting?.Name ?? FamilyDays.Names.GetValueOrDefault(baseKey, baseKey), DateOnly.FromDateTime(e.Start), null, e,
                    Action.Delete, why) { Ends = true });
        }
        return plans.OrderBy(p => p.When).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>"2027-03-07 mothers_day_reminder" read back.</summary>
    public static bool TryKey(string value, out DateOnly day, out string kind)
    {
        kind = "";
        day = default;
        var space = value.IndexOf(' ');
        if (space != 10 || !DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", En, DateTimeStyles.None, out day))
            return false;
        kind = value[11..].Trim();
        return kind.Length > 0;
    }

    private static string CalendarName(string id, IReadOnlyList<CalendarInfo> calendars) =>
        calendars.FirstOrDefault(c => c.Id == id)?.Name ?? "another calendar";

    /// <summary>An entry of the owner's already there that counts as this one (decision 7): for the day, any entry on it
    /// matching the day's pattern; for the reminder, one of theirs in the 8 weeks before the day.</summary>
    private static CalEvent? Existing(Pending p, IReadOnlyList<CalEvent> others)
    {
        bool Matches(CalEvent e) => p.Day.Match.IsMatch(Plain(e.Subject));
        if (!p.IsReminder)
            return others.FirstOrDefault(e => DateOnly.FromDateTime(e.Start) <= p.Date && DateOnly.FromDateTime(e.AllDay ? e.End.AddMinutes(-1) : e.End) >= p.Date && Matches(e));
        var from = p.Date.AddDays(-56);
        return others.FirstOrDefault(e => e.Mine && DateOnly.FromDateTime(e.Start) >= from && DateOnly.FromDateTime(e.Start) < p.Date && Matches(e));
    }

    /// <summary>The entry to write: the day all day, its reminder a slot at reminder_at (or all day), both free.</summary>
    private static JsonObject Body(Config config, FamilyDays settings, Pending p)
    {
        var day = p.Day;
        DateTime start, end;
        var allDay = !p.IsReminder || settings.ReminderAt is null;
        if (allDay)
            (start, end) = (p.When.ToDateTime(TimeOnly.MinValue), p.When.AddDays(1).ToDateTime(TimeOnly.MinValue));
        else
        {
            start = p.When.ToDateTime(settings.ReminderAt!.Value).AddMinutes(p.Slot * Math.Max(30, (settings.ReminderMinutes + 29) / 30 * 30));
            end = start.AddMinutes(settings.ReminderMinutes);
        }
        var popup = p.IsReminder && !allDay && settings.Popup;
        var body = new JsonObject
        {
            ["subject"] = FamilyDays.Fill(p.IsReminder ? day.ReminderTitle : day.Title, day.Name, p.Date),
            ["start"] = new JsonObject { ["dateTime"] = start.ToString("yyyy-MM-ddTHH:mm:ss", En), ["timeZone"] = config.TimeZone.Id },
            ["end"] = new JsonObject { ["dateTime"] = end.ToString("yyyy-MM-ddTHH:mm:ss", En), ["timeZone"] = config.TimeZone.Id },
            ["isAllDay"] = allDay,
            ["showAs"] = "free",
            ["categories"] = new JsonArray(settings.Categories.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
            ["sensitivity"] = settings.Sensitivity,
            ["isReminderOn"] = popup,
        };
        if (popup)
            body["reminderMinutesBeforeStart"] = 15;
        body["body"] = new JsonObject { ["contentType"] = "text", ["content"] = FamilyDays.Fill(p.IsReminder ? day.ReminderBody : day.Body, day.Name, p.Date) };
        return body;
    }

    private sealed class Pending(FamilyDay day, DateOnly date, string key, DateOnly when, CalendarInfo target)
    {
        public FamilyDay Day { get; } = day;
        public DateOnly Date { get; } = date;
        public string Key { get; } = key;
        public DateOnly When { get; set; } = when;
        public CalendarInfo Target { get; } = target;
        public bool IsReminder => Key.EndsWith(ReminderSuffix, StringComparison.Ordinal);
        public CalEvent? Have { get; set; }
        public JsonObject? Record { get; set; }
        public (Action, string)? Decided { get; set; }
        public string? LateNote { get; set; }
        public int Slot { get; set; }
    }
}
