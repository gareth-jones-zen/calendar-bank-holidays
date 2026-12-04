using System.Text.Json.Nodes;
using ActivityJournal;

namespace CalendarBankHolidays.Tests;

/// <summary>0.8.0: [family_days], Mother's Day, Father's Day and Valentine's Day with a reminder to get a card and
/// present (the design of 3 Dec 2026, decisions 1-15).</summary>
public sealed class FamilyDaysTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "calendar-bank-holidays-family-" + Guid.NewGuid().ToString("N"));
    private readonly FakeCalendar calendar = new();
    private DateTime now = new(2026, 12, 3, 7, 0, 0);

    // No bank holidays near the family days, unless a test adds one with extra.
    private const string Feed = """
        {"england-and-wales": {"division": "england-and-wales", "events": [
          {"title": "Christmas Day", "date": "2026-12-25", "notes": "", "bunting": true}]}}
        """;

    /// <summary>The kit's template section, as a new install gets it (GB).</summary>
    private const string Family = """
        [family_days]
        country = "GB"
        categories = []
        sensitivity = "private"
        reminder_at = "12:00"
        reminder_minutes = 30
        popup = true

        [family_days.mothers_day]
        enabled = true
        title = "{name}"
        reminder = true
        weeks_before = 4
        reminder_title = "Get a {name} card and present"

        [family_days.fathers_day]
        enabled = true
        title = "{name}"
        reminder = true
        weeks_before = 4
        reminder_title = "Get a {name} card and present"

        [family_days.valentines_day]
        enabled = true
        title = "{name}"
        reminder = true
        weeks_before = 1
        reminder_title = "Get a {name} card and present"

        """;

    private const string Top = "time_zone = \"GMT Standard Time\"\n";

    public FamilyDaysTests() => Directory.CreateDirectory(dir);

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

    private (int Code, string Out, string Err) Run(string settings, params string[] args)
    {
        var path = Path.Combine(dir, "config.toml");
        File.WriteAllText(path, $"log_file = '{dir}\\bh.log'\nstate_file = '{dir}\\state.json'\ncache_file = '{dir}\\cache.json'\njournal_file = '{dir}\\journal.jsonl'\n" + settings);
        var output = new StringWriter { NewLine = "\n" };
        var errors = new StringWriter { NewLine = "\n" };
        var code = Cli.Run(["--config", path, .. args], new CliHost
        {
            Out = output, Err = errors, Env = _ => null, Now = () => now, Calendar = _ => calendar, Lock = false,
            Notify = (_, _) => { }, Settle = SettleTests.Off, Download = _ => Feed,
        });
        return (code, output.ToString(), errors.ToString());
    }

    private List<string> FamilyWrites() => calendar.Writes.Where(w => !w.Contains("Christmas Day")).ToList();

    // ---- The dates ----------------------------------------------------------------------------------------------

    /// <summary>Each built-in country's three days, 2026-2030, worked out independently (Easter by the computus, then
    /// the weekday rules by hand) and checked against the sources in the README.</summary>
    public static TheoryData<string, string, string> Table => new()
    {
        { "GB", "mothers_day", "2026-03-15 2027-03-07 2028-03-26 2029-03-11 2030-03-31" },
        { "GB", "fathers_day", "2026-06-21 2027-06-20 2028-06-18 2029-06-17 2030-06-16" },
        { "IE", "mothers_day", "2026-03-15 2027-03-07 2028-03-26 2029-03-11 2030-03-31" },
        { "IE", "fathers_day", "2026-06-21 2027-06-20 2028-06-18 2029-06-17 2030-06-16" },
        { "US", "mothers_day", "2026-05-10 2027-05-09 2028-05-14 2029-05-13 2030-05-12" },
        { "US", "fathers_day", "2026-06-21 2027-06-20 2028-06-18 2029-06-17 2030-06-16" },
        { "CA", "mothers_day", "2026-05-10 2027-05-09 2028-05-14 2029-05-13 2030-05-12" },
        { "CA", "fathers_day", "2026-06-21 2027-06-20 2028-06-18 2029-06-17 2030-06-16" },
        { "IN", "mothers_day", "2026-05-10 2027-05-09 2028-05-14 2029-05-13 2030-05-12" },
        { "IN", "fathers_day", "2026-06-21 2027-06-20 2028-06-18 2029-06-17 2030-06-16" },
        { "NL", "mothers_day", "2026-05-10 2027-05-09 2028-05-14 2029-05-13 2030-05-12" },
        { "NL", "fathers_day", "2026-06-21 2027-06-20 2028-06-18 2029-06-17 2030-06-16" },
        { "AU", "mothers_day", "2026-05-10 2027-05-09 2028-05-14 2029-05-13 2030-05-12" },
        { "AU", "fathers_day", "2026-09-06 2027-09-05 2028-09-03 2029-09-02 2030-09-01" },
        { "NZ", "mothers_day", "2026-05-10 2027-05-09 2028-05-14 2029-05-13 2030-05-12" },
        { "NZ", "fathers_day", "2026-09-06 2027-09-05 2028-09-03 2029-09-02 2030-09-01" },
        { "DE", "mothers_day", "2026-05-10 2027-05-09 2028-05-14 2029-05-13 2030-05-12" },
        { "DE", "fathers_day", "2026-05-14 2027-05-06 2028-05-25 2029-05-10 2030-05-30" },
        { "IT", "mothers_day", "2026-05-10 2027-05-09 2028-05-14 2029-05-13 2030-05-12" },
        { "IT", "fathers_day", "2026-03-19 2027-03-19 2028-03-19 2029-03-19 2030-03-19" },
        { "ES", "mothers_day", "2026-05-03 2027-05-02 2028-05-07 2029-05-06 2030-05-05" },
        { "ES", "fathers_day", "2026-03-19 2027-03-19 2028-03-19 2029-03-19 2030-03-19" },
        { "FR", "mothers_day", "2026-05-31 2027-05-30 2028-05-28 2029-05-27 2030-05-26" },
        { "FR", "fathers_day", "2026-06-21 2027-06-20 2028-06-18 2029-06-17 2030-06-16" },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Each_countrys_dates_2026_to_2030(string country, string key, string dates)
    {
        var rule = DateRule.Parse(FamilyDays.Countries[country][Array.IndexOf(FamilyDays.Keys, key)]);
        Assert.Equal(dates, string.Join(" ", Enumerable.Range(2026, 5).Select(y => rule.In(y).ToString("yyyy-MM-dd"))));
    }

    [Fact]
    public void Valentines_Day_is_14_February_everywhere_and_the_table_has_the_twelve_countries()
    {
        Assert.Equal(["AU", "CA", "DE", "ES", "FR", "GB", "IE", "IN", "IT", "NL", "NZ", "US"], FamilyDays.Countries.Keys.Order().ToList());
        foreach (var rules in FamilyDays.Countries.Values)
            Assert.Equal(new DateOnly(2028, 2, 14), DateRule.Parse(rules[2]).In(2028));
    }

    [Fact]
    public void Easter_and_the_rules_read_as_written()
    {
        Assert.Equal(["2026-04-05", "2027-03-28", "2028-04-16", "2029-04-01", "2030-04-21"],
            Enumerable.Range(2026, 5).Select(y => DateRule.Easter(y).ToString("yyyy-MM-dd")).ToList());
        // France: the last Sunday in May, a week later when that's Whit Sunday (2034: Pentecost is 28 May).
        Assert.Equal(new DateOnly(2034, 6, 4), DateRule.Parse("last sunday may unless whit sunday").In(2034));
        Assert.Equal(new DateOnly(2034, 5, 28), DateRule.Parse("last sunday may").In(2034));
        Assert.Equal(new DateOnly(2027, 5, 9), DateRule.Parse("2nd Sunday in May").In(2027));
        Assert.Equal(new DateOnly(2027, 3, 7), DateRule.Parse("easter - 21").In(2027));
        Assert.Equal(new DateOnly(2027, 5, 6), DateRule.Parse("easter+39").In(2027));
        foreach (var bad in new[] { "5th sunday may", "02-29", "13-01", "easter+200", "sometime in spring", "2nd sunday maytime" })
            Assert.Throws<FormatException>(() => DateRule.Parse(bad));
    }

    // ---- What a run writes --------------------------------------------------------------------------------------

    [Fact]
    public void Without_the_section_nothing_is_written_and_no_other_calendar_is_read()
    {
        var (code, output, error) = Run(Top, "plan");
        Assert.True(code == 0, error);
        Assert.DoesNotContain("Family days", output);
        Run(Top, "run");
        Assert.Equal(["create 2026-12-25 all-day Christmas Day free [Bank holiday]"], calendar.Writes);
    }

    [Fact]
    public void The_first_run_on_3_December_writes_the_three_days_and_their_reminders()
    {
        var (code, output, error) = Run(Top + Family, "plan");
        Assert.True(code == 0, error);
        Assert.Contains("Family days (GB, in the default calendar):", output);
        Assert.Contains("  Fri 05 Feb 2027  reminder  12:00    Get a Mother's Day card and present", output);
        (code, _, error) = Run(Top + Family, "run");
        Assert.True(code == 0, error);
        Assert.Equal([
            "create 2027-02-05 12:00-12:30 Get a Mother's Day card and present free []",
            "create 2027-02-05 12:30-13:00 Get a Valentine's Day card and present free []",   // the same day: the next half-hour
            "create 2027-02-14 all-day Valentine's Day free []",
            "create 2027-03-07 all-day Mother's Day free []",
            "create 2027-05-21 12:00-12:30 Get a Father's Day card and present free []",
            "create 2027-06-20 all-day Father's Day free []",
        ], FamilyWrites().Order(StringComparer.Ordinal).ToList());

        var reminder = calendar.Bodies[calendar.Find("Get a Mother's").Id];
        Assert.Equal("private", (string)reminder["sensitivity"]!);
        Assert.True((bool)reminder["isReminderOn"]!);
        Assert.Equal(15, (int)reminder["reminderMinutesBeforeStart"]!);
        Assert.Equal("free", (string)reminder["showAs"]!);
        Assert.StartsWith("Mother's Day is Sun 7 Mar. Added by calendar-bank-holidays", (string)reminder["body"]!["content"]!);
        var day = calendar.Bodies[calendar.Find("Mother's Day").Id];
        Assert.False((bool)day["isReminderOn"]!);
        Assert.Equal("2027-03-07 mothers_day", calendar.Find("Mother's Day").FamilyKey);
        Assert.Equal("2027-03-07 mothers_day_reminder", calendar.Find("Get a Mother's").FamilyKey);
        Assert.Null(calendar.Find("Mother's Day").OwnedDay);   // never the bank holidays' property

        calendar.Writes.Clear();
        now = now.AddDays(1);
        Assert.Equal(0, Run(Top + Family, "run").Code);
        Assert.Empty(calendar.Writes);
    }

    [Fact]
    public void A_reminder_on_a_bank_holiday_moves_to_the_working_day_before()
    {
        Run(Top + "extra = [ { date = 2027-02-05, name = \"Closure day\" } ]\n" + Family, "run");
        Assert.Contains("create 2027-02-04 12:00-12:30 Get a Mother's Day card and present free []", calendar.Writes);
        Assert.Contains("create 2027-02-04 12:30-13:00 Get a Valentine's Day card and present free []", calendar.Writes);
    }

    [Fact]
    public void The_settings_choose_the_category_time_calendar_text_and_an_all_day_reminder()
    {
        calendar.CalendarList.Add(new CalendarInfo("cal-family", "Family", false));
        var settings = Family.Replace("categories = []", "categories = [\"Personal\"]\ncalendar = \"family\"\nbody = \"Mine: {name}\"")
            .Replace("reminder_at = \"12:00\"", "reminder_at = \"\"")
            .Replace("[family_days.fathers_day]\nenabled = true\ntitle = \"{name}\"", "[family_days.fathers_day]\nenabled = true\ntitle = \"Dad ({date})\"");
        var (code, _, error) = Run(Top + settings, "run");
        Assert.True(code == 0, error);
        Assert.Contains("create 2027-02-05 all-day Get a Mother's Day card and present free [Personal] in cal-family", calendar.Writes);
        Assert.Contains("create 2027-06-20 all-day Dad (Sun 20 Jun) free [Personal] in cal-family", calendar.Writes);
        Assert.Equal("Mine: Mother's Day", (string)calendar.Bodies[calendar.Find("Mother's Day").Id]["body"]!["content"]!);
        Assert.False((bool)calendar.Bodies[calendar.Find("Get a Mother's").Id]["isReminderOn"]!);   // all day: no pop-up the evening before
    }

    [Fact]
    public void A_day_switched_off_has_its_future_entries_taken_out_and_a_day_not_in_the_section_is_off()
    {
        Run(Top + Family, "run");
        calendar.Writes.Clear();
        var off = Family.Replace("[family_days.valentines_day]\nenabled = true", "[family_days.valentines_day]\nenabled = false");
        var (code, output, error) = Run(Top + off, "plan");
        Assert.True(code == 0, error);
        Assert.Contains("remove (switched off)", output);
        Run(Top + off, "run");
        Assert.Equal(["delete 2027-02-05 Get a Valentine's Day card and present", "delete 2027-02-14 Valentine's Day"], calendar.Writes.Order().ToList());

        calendar.Writes.Clear();
        Run(Top + off.Replace("[family_days.fathers_day]\nenabled = true\ntitle = \"{name}\"\nreminder = true", "[family_days.fathers_day]\nenabled = true\ntitle = \"{name}\"\nreminder = false"), "run");
        Assert.Equal(["delete 2027-05-21 Get a Father's Day card and present"], calendar.Writes);

        (_, output, _) = Run(Top + Family.Split("[family_days.valentines_day]")[0], "plan");
        Assert.DoesNotContain("Valentine", output);
    }

    [Fact]
    public void An_owners_edit_is_kept_and_a_deletion_stays_deleted_but_a_change_of_settings_rewrites_the_rest()
    {
        Run(Top + Family, "run");
        calendar.Edit("Mother's Day", e => e with { Subject = "Mother's Day: lunch at the Fox" });
        calendar.Items.Remove(calendar.Find("Get a Father's"));   // the card's bought
        calendar.Writes.Clear();
        now = now.AddDays(1);
        var (_, output, _) = Run(Top + Family, "plan");
        Assert.Contains("unchanged (you've changed it, so it's left as it is)", output);
        Assert.Contains("none added: you deleted it, so it isn't added again", output);
        Run(Top + Family, "run");
        Assert.Empty(calendar.Writes);

        // The text changes: the tool's untouched entries are rewritten, never the owner's edit, nor the deleted one.
        Run(Top + Family.Replace("title = \"{name}\"", "title = \"{name}!\""), "run");
        Assert.Equal(["update 2027-02-14 all-day Valentine's Day! free []", "update 2027-06-20 all-day Father's Day! free []"], calendar.Writes.Order().ToList());
        Assert.Contains(calendar.Items, e => e.Subject == "Mother's Day: lunch at the Fox");
    }

    [Fact]
    public void An_entry_already_there_in_any_of_the_owners_calendars_stops_another()
    {
        calendar.CalendarList.Add(new CalendarInfo("cal-family", "Family", false));
        calendar.Items.Add(FakeCalendar.Hand("Mothering Sunday", "2027-03-07T00:00", "2027-03-08T00:00", allDay: true, calendar: "cal-family"));
        calendar.Items.Add(FakeCalendar.Hand("Get Mother’s Day card", "2027-02-01T09:00", "2027-02-01T09:15"));
        calendar.Items.Add(FakeCalendar.Hand("Get Valentine's card and gift", "2027-02-12T12:00", "2027-02-12T12:30", calendar: "cal-family"));
        calendar.Items.Add(FakeCalendar.Hand("Collect mum", "2027-06-01T09:00", "2027-06-01T10:00"));
        var (_, output, _) = Run(Top + Family, "plan");
        Assert.Contains("none added: \"Mothering Sunday\" is already there", output);
        Assert.Contains("none added: \"Get Mother’s Day card\" is already there", output);
        Run(Top + Family, "run");
        Assert.Equal([
            "create 2027-02-14 all-day Valentine's Day free []",
            "create 2027-05-21 12:00-12:30 Get a Father's Day card and present free []",
            "create 2027-06-20 all-day Father's Day free []",
        ], FamilyWrites().Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public void A_first_run_after_a_reminders_day_puts_it_on_the_next_working_day_once_or_none_if_too_late()
    {
        now = new DateTime(2027, 2, 20, 7, 0, 0);   // a Saturday; Mother's Day is Sun 7 Mar, its reminder was Fri 5 Feb
        var (_, output, _) = Run(Top + Family, "plan");
        Assert.Contains("  Mon 22 Feb 2027  reminder  12:00    Get a Mother's Day card and present   add (late: Fri 5 Feb has passed)", output);
        Run(Top + Family, "run");
        Assert.Contains("create 2027-02-22 12:00-12:30 Get a Mother's Day card and present free []", calendar.Writes);
        calendar.Writes.Clear();
        now = new DateTime(2027, 2, 23, 7, 0, 0);   // the next run would say the 23rd: it's left where it was written
        Run(Top + Family, "run");
        Assert.Empty(FamilyWrites());

        calendar.Items.Clear();
        File.Delete(Path.Combine(dir, "state.json"));
        now = new DateTime(2027, 3, 4, 13, 0, 0);   // Thursday after 12:00: Friday, two days before, still works
        Run(Top + Family, "run");
        Assert.Contains("create 2027-03-05 12:00-12:30 Get a Mother's Day card and present free []", calendar.Writes);

        calendar.Items.Clear();
        File.Delete(Path.Combine(dir, "state.json"));
        now = new DateTime(2027, 3, 5, 13, 0, 0);   // Friday afternoon: Monday is after the day
        (_, output, _) = Run(Top + Family, "plan");
        Assert.Contains("none added: too late for a reminder: Mother's Day is Sun 7 Mar", output);
    }

    [Fact]
    public void Changing_the_calendar_moves_the_future_entries_new_one_first()
    {
        calendar.CalendarList.Add(new CalendarInfo("cal-family", "Family", false));
        Run(Top + Family, "run");
        calendar.Writes.Clear();
        var (code, _, error) = Run("max_deletes = 10\n" + Top + Family.Replace("popup = true", "popup = true\ncalendar = \"Family\""), "run");
        Assert.True(code == 0, error);
        Assert.Equal(12, calendar.Writes.Count);
        Assert.All(calendar.Writes.Take(6), w => Assert.Matches(@"^create .* in cal-family$", w));
        Assert.All(calendar.Writes.Skip(6), w => Assert.StartsWith("delete ", w));
        Assert.All(calendar.Items.Where(e => e.FamilyKey is not null), e => Assert.Equal("cal-family", e.CalendarId));

        // max_deletes counts the family days' removals too.
        calendar.Writes.Clear();
        (code, _, error) = Run(Top + Family, "run");
        Assert.Equal(1, code);
        Assert.Contains("more than max_deletes (5)", error);
        Assert.Empty(calendar.Writes);
    }

    [Fact]
    public void A_calendar_that_isnt_one_of_the_owners_is_a_settings_error_listing_theirs()
    {
        var (code, _, error) = Run(Top + Family.Replace("popup = true", "popup = true\ncalendar = \"Family\""), "plan");
        Assert.Equal(2, code);
        Assert.Contains("family_days.calendar \"Family\" isn't one of your calendars (yours: \"Calendar\"", error);
    }

    [Theory]
    [InlineData("country = \"GB\"", "country = \"XX\"", "family_days.country \"XX\" isn't one the tool knows")]
    [InlineData("country = \"GB\"\n", "", "family_days.country is missing")]
    [InlineData("weeks_before = 4\n", "weeks_before = 13\n", "family_days.mothers_day.weeks_before should be a whole number from 1 to 12")]
    [InlineData("reminder_at = \"12:00\"", "reminder_at = \"noon\"", "family_days.reminder_at should be a time")]
    [InlineData("title = \"{name}\"", "title = \"{nmae}\"", "family_days.mothers_day.title has {nmae}")]
    [InlineData("sensitivity = \"private\"", "sensitivity = \"secret\"", "family_days.sensitivity should be one of")]
    [InlineData("popup = true", "popup = true\ncolour = 1", "[family_days] has an unknown setting 'colour'")]
    [InlineData("weeks_before = 4\n", "weeks_before = 4\nrule = \"whenever\"\n", "family_days.mothers_day.rule \"whenever\" doesn't read")]
    [InlineData("weeks_before = 4\n", "weeks_before = 4\nmatch = \"(\"\n", "family_days.mothers_day.match isn't a valid pattern")]
    public void The_section_is_read_strictly(string from, string to, string message)
    {
        var settings = Family;
        var at = settings.IndexOf(from, StringComparison.Ordinal);
        settings = settings[..at] + to + settings[(at + from.Length)..];
        var (code, _, error) = Run(Top + settings, "plan");
        Assert.Equal(2, code);
        Assert.Contains(message, error);
    }

    [Fact]
    public void A_rule_stands_in_for_a_country_the_tool_doesnt_know()
    {
        var settings = Family.Replace("country = \"GB\"", "country = \"PT\"")
            .Replace("weeks_before = 4\n", "weeks_before = 4\nrule = \"1st sunday may\"\n")
            .Replace("[family_days.fathers_day]\nenabled = true", "[family_days.fathers_day]\nenabled = false")
            .Replace("weeks_before = 1\n", "weeks_before = 1\nrule = \"02-14\"\n");
        var (code, _, error) = Run(Top + settings, "run");
        Assert.True(code == 0, error);
        Assert.Contains("create 2027-05-02 all-day Mother's Day free []", calendar.Writes);
    }

    // ---- Rollback, remove and the journal -----------------------------------------------------------------------

    [Fact]
    public void An_older_version_leaves_the_family_entries_alone()
    {
        Run(Top + Family, "run");
        var family = calendar.Items.Where(e => e.FamilyKey is not null).ToList();
        Assert.Equal(6, family.Count);
        calendar.Writes.Clear();

        // What a version before 0.8.0 reads back: it expands only its day and hash properties, so an entry carrying the
        // family property and a hash has no day: someone else's.
        var asOlderReads = GraphCalendar.Read(new JsonObject
        {
            ["id"] = "x", ["subject"] = "Mother's Day", ["isAllDay"] = true,
            ["start"] = new JsonObject { ["dateTime"] = "2027-03-07T00:00:00.0000000" }, ["end"] = new JsonObject { ["dateTime"] = "2027-03-08T00:00:00.0000000" },
            ["singleValueExtendedProperties"] = new JsonArray(new JsonObject { ["id"] = GraphCalendar.HashProp, ["value"] = "0123456789abcdef" }),
        });
        Assert.Null(asOlderReads.OwnedDay);
        var stamped = GraphCalendar.FamilyStamped(new JsonObject { ["start"] = new JsonObject { ["dateTime"] = "2027-03-07T00:00:00" }, ["isAllDay"] = true }, "2027-03-07 mothers_day");
        Assert.DoesNotContain(stamped["singleValueExtendedProperties"]!.AsArray(), p => (string)p!["id"]! == GraphCalendar.DayProp);

        // The bank holidays' planning, unchanged since 0.7.4, with the family entries on a bank holiday's day too, and
        // the block on: nothing of theirs is removed, updated or taken over.
        var feedDays = new List<Holiday> { new(new DateOnly(2027, 3, 7), "Mother's Day"), new(new DateOnly(2027, 2, 5), "Bank holiday") };
        var config = Config.Load(Path.Combine(dir, "config.toml"), _ => null);
        var plans = Planner.Plan(config, feedDays, calendar.Items.Select(e => e with { FamilyKey = null }).ToList(), new DateOnly(2026, 12, 3), new DateOnly(2027, 12, 3));
        Assert.DoesNotContain(plans, p => p.Have is { } h && family.Any(f => f.Id == h.Id) && p.Action is Action.Delete or Action.Update or Action.Adopt);

        // And a run with no [family_days] (as an older version's settings) touches none of them.
        Run(Top, "run");
        Assert.Empty(calendar.Writes);
        Assert.Equal(6, calendar.Items.Count(e => e.FamilyKey is not null));
    }

    [Fact]
    public void Remove_takes_out_the_family_entries_too_and_a_run_puts_them_back()
    {
        Run(Top + Family, "run");
        var (_, output, _) = Run(Top, "remove");
        Assert.Contains("7 removed", output);
        Assert.Empty(calendar.Items);
        calendar.Writes.Clear();
        Run(Top + Family, "run");
        Assert.Equal(6, FamilyWrites().Count);   // forgotten by remove, so not taken as deleted by the owner
    }

    // ---- Reading each calendar once (0.8.1) ---------------------------------------------------------------------

    [Fact]
    public void Each_calendar_is_read_once_from_90_days_before_the_nearest_day()
    {
        // 3 Dec 2026: Valentine's Day (14 Feb) is the nearest day, so the read starts 90 days before it (16 Nov), not
        // 90 days before today; the default calendar's one read serves the bank holidays and the family days.
        calendar.CalendarList.Add(new CalendarInfo("cal-family", "Family", false));
        calendar.Items.Add(FakeCalendar.Hand("Get Valentine's card and gift", "2027-02-12T12:00", "2027-02-12T12:30", calendar: "cal-family"));
        var (code, output, error) = Run(Top + Family, "plan");
        Assert.True(code == 0, error);
        Assert.Equal(["default 2026-11-16..2027-12-03", "calendar cal-family 2026-11-16..2027-12-03"], calendar.Reads);
        Assert.Contains("none added: \"Get Valentine's card and gift\" is already there", output);   // other calendars still count

        // An entry of the tool's from before today, in the default calendar's read, is still seen as its own.
        Run(Top + Family, "run");
        now = new DateTime(2027, 2, 10, 7, 0, 0);   // the reminders (5 Feb) have passed
        calendar.Reads.Clear();
        calendar.Writes.Clear();
        (code, output, error) = Run(Top + Family, "plan");
        Assert.True(code == 0, error);
        Assert.Equal(["default 2026-11-16..2028-02-10", "calendar cal-family 2026-11-16..2028-02-10"], calendar.Reads);
        Assert.Matches(@"Fri 05 Feb 2027  reminder  12:00\s+Get a Mother's Day card and present\s+unchanged \(in the past\)", output);
        Assert.DoesNotContain("2027-02-05", string.Join("\n", calendar.Writes));
    }

    [Fact]
    public void With_no_day_within_90_days_nothing_before_today_is_read()
    {
        now = new DateTime(2027, 6, 25, 7, 0, 0);   // Father's Day has passed; Valentine's Day 2028 is 234 days on
        var (code, _, error) = Run(Top + Family, "plan");
        Assert.True(code == 0, error);
        Assert.Equal(["default 2027-06-25..2028-06-25"], calendar.Reads);
    }

    [Fact]
    public void Remove_reads_the_default_calendar_once()
    {
        calendar.CalendarList.Add(new CalendarInfo("cal-family", "Family", false));
        Run(Top + Family, "run");
        calendar.Reads.Clear();
        var (_, output, _) = Run(Top, "remove");
        Assert.Contains("7 removed", output);
        Assert.Equal(["default 2026-12-03..2030-01-03", "calendar cal-family 2026-12-03..2030-01-03"], calendar.Reads);
    }

    [Fact]
    public void The_journal_has_a_private_line_for_each_family_entry()
    {
        Run(Top + Family, "run");
        var lines = new Journal(Path.Combine(dir, "journal.jsonl")).Read();
        var mothers = lines.Single(l => l.Rule == "mothers_day");
        Assert.Equal(("add", "private", "Mother's Day, Sun 7 Mar 2027"), (mothers.What, mothers.Sensitivity, mothers.Subject));
        Assert.Contains(lines, l => l.Rule == "valentines_day_reminder" && l.Subject == "Get a Valentine's Day card and present, Fri 5 Feb 2027");
        Assert.Equal("normal", lines.Single(l => l.Rule == "all_day").Sensitivity);
    }

    [Fact]
    public void A_create_whose_answer_is_lost_is_read_back_by_its_property_not_sent_again()
    {
        now = new DateTime(2026, 12, 28, 7, 0, 0);   // after Christmas: the first create is the family days'
        calendar.CreateFail = new M365Graph.GraphDeliveryUnknownException("POST", "/me/calendars/x/events", System.Net.HttpStatusCode.BadGateway, "busy");
        calendar.CreateLands = true;
        var (code, _, _) = Run(Top + Family, "run");
        Assert.Equal(1, code);
        Assert.Equal(["create 2027-02-05 12:00-12:30 Get a Mother's Day card and present free []"], calendar.Writes);   // sent once; the run stopped
        calendar.Writes.Clear();
        Assert.Equal(0, Run(Top + Family, "run").Code);
        Assert.Single(calendar.Items, e => e.FamilyKey == "2027-03-07 mothers_day_reminder");
        Assert.DoesNotContain(calendar.Writes, w => w.Contains("Get a Mother's"));
    }
}
