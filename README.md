# calendar-bank-holidays

Keeps every bank holiday for the months ahead in your Outlook calendar, from
[GOV.UK's list](https://www.gov.uk/bank-holidays.json), so you never type them in, and anything that reads your
calendar sees the same days. **And, if you want them, Mother's Day, Father's Day and Valentine's Day**, each with a
reminder a few weeks before to get a card and present ([Family days](#family-days-080), 0.8.0). Outlook's own holiday calendar is an import that goes stale, mixes regions (Northern
Ireland's days turn up for England), and puts a holiday on the weekend rather than its substitute day.

**What it writes is up to you**, as people differ: an **all-day entry** naming the day (on by default, and not
added where one is already there), a **block of time** during the day so you show as off (off by default, hours of
your choosing), or both; each with its own title, show-as and category.

```
calendar-bank-holidays plan
```

```
england-and-wales, 19/11/2026 to 19/11/2027 (GOV.UK's list, read now):
  Fri 25 Dec 2026  all day  Christmas Day                         none added: "Christmas Day" is already there
  Fri 25 Dec 2026  block    Bank holiday                          add
  Mon 28 Dec 2026  all day  Boxing Day (substitute day)           add
  Mon 28 Dec 2026  block    Bank holiday                          add
  Fri 26 Mar 2027  all day  Good Friday                           unchanged
  Fri 26 Mar 2027  block    Bank holiday                          take over "Bank holiday"
19/11/2026 to 19/11/2027: 3 to add, 1 to take over, 0 to update, 0 to remove, 1 unchanged, 1 already there (nothing changed)
```

## Install

Windows (x64) only; nothing else is needed.

1. Download `calendar-bank-holidays-<version>-win-x64.zip` from [Releases](https://github.com/gareth-jones-zen/calendar-bank-holidays/releases).
2. Unzip it to a folder that will stay put, such as `%LOCALAPPDATA%\Programs\calendar-bank-holidays`.
3. `calendar-bank-holidays config` creates the settings file; `calendar-bank-holidays sign-in` signs you in (once).
4. `calendar-bank-holidays plan` shows what it would do; `calendar-bank-holidays run` does it; `calendar-bank-holidays autostart on` keeps it up
   to date (when `[schedule]` says: daily at 07:00 and at logon by default).

**It needs Calendars.ReadWrite** on Microsoft's "Graph Command Line Tools" app; `sign-in` asks for it.

## What it does

- **Each bank holiday from today to `months_ahead` months on (if unset, `long_range_months_ahead`; default 12), on the day GOV.UK gives** (so a
  substitute day, not the weekend), gets:
  - **`[all_day]`, on by default:** an all-day entry, by default its name ("Good Friday", "Boxing Day (substitute
    day)"), shown as free, in a "Bank holiday" category. **Not added when an all-day entry with that name is already
    there on the day** (`skip_if_exists`, default true), such as one from Outlook's holiday calendar; names match
    ignoring case, the kind of apostrophe and "(observed)".
  - **`[block]`, off by default:** time blocked out during the day, `hours` (default 09:00-17:00), titled "Bank
    holiday", shown as out of office, in the same category.
  - Titles are templates: `{name}` is GOV.UK's name, `{short}` without a trailing "bank holiday" ("Early May"),
    `{note}` " (substitute day)" when it is one.
- **Switching a kind off takes its entries out** at the next run.
- **Your region** is `region`: `england-and-wales` (default), `scotland` or `northern-ireland`. **`extra`** adds
  days (a company closure day), **`skip`** leaves some out.
- **A "Bank holiday" block you made by hand on the day is taken over** as the `[block]` (when it's on): rewritten as
  the tool's own, not deleted and not duplicated. Only your own timed entries with no one else invited, whose subject
  matches `[adopt] subjects` (default: starting "Bank holiday"). Outlook's own holiday entries are never changed.
- **It only ever changes its own entries**, which carry a hidden property (the day, and a hash of what was written).
  The calendar is the only record: one deleted by hand is written again, one edited is put back, and a day that stops
  being a bank holiday (GOV.UK moves one) loses its entry. Past days are never touched.
- **GOV.UK's list is read at most once a day**, and the last good copy is kept: if it can't be read, the copy is used
  (and the log says so); with no copy at all, the run fails.
- **Safety:** a run that would remove more than `max_deletes` (default 5) entries changes nothing and says why. A run that fails is logged, and
  notified on the third failure in a row (a run on waking can find the network not up yet), or at once for a
  sign-in or a safety stop; once only, until a run succeeds.
- **Just after a wake or logon (0.7.0), a network or sign-in failure is tried again quietly** (background-tools-lib's
  Settle): after 15 seconds, then every 30, until it works or `settle_minutes` (default 5) have passed, and never later than three minutes into the run, so the last try and its notification finish inside the task's five-minute limit. Each held try
  is one log line (`settle: held, not notified: ...`); only a failure still there after the window counts, and its
  log line and notification add when it started ("also failing since 08:44, just after waking"). At any other time a
  failure counts at once, as before. Graph throttling (a 429, or a 503 with a `Retry-After`) is held the same way
  (0.7.3): every tool runs at once on a wake, and Graph's own tries now wait at most a minute for its `Retry-After`.
  From 0.7.4 that throttling is mostly avoided: at most three Outlook requests are in flight at once across all the
  tools (background-tools-lib's cap; Exchange allows about four per app per mailbox), so this tool's calendar reads
  and writes each wait for a slot, held for the call alone; a wait over 5 seconds is logged, and after 2 minutes the
  call goes ahead anyway. **A run that sleeps partway through its retries isn't failed for it (0.8.2):** the three
  minutes are time awake, as Task Scheduler's limit is (background-tools-lib's `SettleOptions.ForRun` and
  `AwakeClock`), and a failure after a wake during the retries is settled from that wake (`settle: the machine slept
  during the retries and woke at 19:30:41; settling run again from then`); before, a run that slept 85 minutes in a
  15-second wait was taken for one about to be stopped, and a passing "no such host" on waking was notified.
  **From 0.8.1 each calendar is read once a run**: with `[family_days]`, the default calendar's one read serves the
  bank holidays and the family days (it was read twice), and the family days' reads start 90 days before the nearest
  day rather than 90 days before today (from today when no day is that close). A daily run on a busy calendar
  (about 1,000 events a year) went from 38-46 seconds to about 20; every write is still sent once, after every read.
  Each run's done line in the log says how long it took ("... 3 already there (took 19.8 s)"), and Graph's retries,
  slow calls and waits for an Outlook slot are logged there too. **From 0.8.3 that time is the run's time awake**
  (background-tools-lib's `AwakeClock`; a stopwatch counted a weekend asleep as part of the run), and a run the machine
  slept through says so on the end: "(took 12.4 s, plus 35 h 31 min asleep)". The number keeps its place, with no sleep
  the line is as before, and a line with "asleep" in it is approximate (up to 15 s of each sleep counts as awake).
  The state file and the list's copy are replaced with a retry if another program
  has them open for a moment, and a replace that still fails names the file.
- **A 401 gets one fresh token and one more send (0.8.3, the library's).** A token is checked and then used, and a run
  suspended between the two (a laptop asleep mid-run) woke and sent one hours expired: "run failed: ... Graph 401 ...
  Invalid token lifetime". Now the Graph client drops the held token, asks for a new one silently and sends the same
  request once more, logged as `Graph 401 (InvalidAuthenticationToken: Invalid token lifetime.): token renewed, sending
  again`. Once per call, for any method (a 401 is a refusal before any service sees the request); with no new token to
  be had, or a 401 again, the first 401 fails the run as before. It never opens a browser, a write that got a 5xx or
  lost its answer is still never sent again, and an address with a control character in it is refused before anything
  is sent.
- **A write that may have reached Microsoft is never resent.** Reads, updates and removals are retried on a 429, a
  5xx or a dropped connection (an update rewrites one of its own entries, or a taken-over one of yours with no
  attendees, so a repeat tells nobody). A new entry is sent once: only a 429 or a request that never connected is tried
  again. If adding one gets a 5xx, times out or loses its connection, the run stops there and fails (logged as
  "couldn't confirm ... may have gone"), and the next run reads the calendar back by the hidden property: an entry that
  landed is kept, one that didn't is added, and a second one for a day is removed.

## Family days (0.8.0)

**Mother's Day, Father's Day and Valentine's Day**, each an all-day entry on the day and a reminder some weeks before
to get a card and present, from your country's dates. **Off unless the settings have a `[family_days]` section**, so
an upgrade adds nothing you didn't ask for; not everyone marks these days, so each is switched off with one line.

```
Family days (GB, in the default calendar):
  Fri 05 Feb 2027  reminder  12:00    Get a Mother's Day card and present   add
  Fri 05 Feb 2027  reminder  12:30    Get a Valentine's Day card and present  add
  Sun 14 Feb 2027  day       all day  Valentine's Day                       add
  Sun 07 Mar 2027  day       all day  Mother's Day                          add
  Fri 21 May 2027  reminder  12:00    Get a Father's Day card and present   add
  Sun 20 Jun 2027  day       all day  Father's Day                          add
```

- **The day:** an all-day entry, **shown as free, private, no pop-up**, titled the day's name. Never the "Bank
  holiday" or "Holiday" categories, which other tools read as days off.
- **The reminder:** a **30-minute slot at 12:00, shown as free, private, with a pop-up 15 minutes before**, on the
  date `weeks_before` weeks before the day, or **the working day before that** when it isn't one (for a Sunday, the
  Friday; a Friday that's a bank holiday, from this tool's own list, the Thursday). Working days are Monday to
  Friday. Shown as free, so nothing that finds free time or checks double bookings counts it. `reminder_at = ""`
  makes it an all-day entry with no pop-up (an all-day pop-up would fire the evening before). **Two reminders on one
  day** (in 2027, Mother's Day's 4 weeks and Valentine's Day's 1 week are both Fri 5 Feb) **don't stack**: the second
  goes in the next free half-hour (12:30), in the order Mother's Day, Father's Day, Valentine's Day.
- **The months ahead are rolling**, as for the bank holidays: each day from today to `months_ahead` on, and its
  reminder. **A first run after a reminder's date** (installed on 20 Feb, Mother's Day on 7 Mar) puts the reminder on
  the next working day, if that's at least two days before the day, written once and left there; otherwise there's
  none, and `plan` says why. Past entries are never touched.
- **An entry of yours already there counts:** no day entry where any entry on the day matches the day's `match`
  pattern ("Mothering Sunday"), and no reminder where an entry of yours in the 8 weeks before matches it ("Get
  Mother's Day card"; "Collect mum" doesn't), **looked for in all your own calendars**, not only the one it writes
  in. Case and the kind of apostrophe don't matter.
- **Your edits are kept, and a deletion stays deleted** (unlike the bank holidays, which are put back): retitle the
  day "Mother's Day: lunch at the Fox", or delete the reminder once the card's bought, and the next run leaves it.
  The state file records each entry written (the day, the kind, its id, how it looked); one gone from the calendar
  isn't written again. **A change of settings** (the text, the time, the category) **rewrites the tool's own future
  entries, never one you've changed.** A lost state file can bring back a deleted future entry.
- **Which calendar:** `calendar`, an Outlook calendar of yours by name; `""` (the default) is your default calendar.
  A name that isn't one of yours is a settings error listing yours. **Changing it moves the future entries** at the
  next run (written in the new calendar first, then removed from the old; `max_deletes` applies). No new permission:
  Calendars.ReadWrite covers your other calendars.
- **Switching a day, or its reminder, off** takes its future entries out at the next run; a day whose date changes
  (a new country or rule) moves. **A day without its own section is off.** `enabled = false` at the top stops the
  whole tool; **`remove` takes out the family days' entries too**, in any of your calendars (and forgets the record,
  so a run puts them back). Deleting the `[family_days]` section leaves the entries where they are: switch the days
  off first. `max_deletes` counts the bank holidays' removals and these together.
- **Its own marker:** each entry carries the tool's hidden property set, but **a separate property**
  (`calendar-bank-holidays.family`, value the day and the kind: `2027-03-07 mothers_day` or
  `2027-03-07 mothers_day_reminder`) and the hash of what was written. A version before 0.8.0 treats any entry with
  its day property as a bank holiday's, and would remove one that isn't; these don't carry it, so **an older version
  (a rollback) sees them as yours and never touches them**. It does refuse a settings file with `[family_days]` in it,
  though (an unknown setting): take the section out to roll back.
- **Nobody is invited** (no attendees, ever) and **private**, so colleagues who can see your calendar see "Private
  appointment".
- **Reads:** only with the section there, the run also lists your calendars and reads each, once (the default
  calendar's read serves the bank holidays too, 0.8.1), from 90 days before the nearest day (or today, if later) to
  `months_ahead` on (for the skip check and its own entries); a create is sent once, as for the bank holidays.

### The dates

| `country` | Mother's Day | Father's Day | Valentine's Day |
|---|---|---|---|
| `GB`, `IE` | Mothering Sunday: the 4th Sunday in Lent, 3 weeks before Easter (`easter-21`) | 3rd Sunday in June | 14 February |
| `US`, `CA`, `IN`, `NL` | 2nd Sunday in May | 3rd Sunday in June | 14 February |
| `AU`, `NZ` | 2nd Sunday in May | 1st Sunday in September | 14 February |
| `DE` | 2nd Sunday in May | Ascension Day, Easter + 39 (Vatertag) | 14 February |
| `IT` | 2nd Sunday in May | 19 March | 14 February |
| `ES` | 1st Sunday in May | 19 March | 14 February |
| `FR` | Last Sunday in May; the 1st Sunday in June when that's Whit Sunday (next in 2034: Sun 4 Jun) | 3rd Sunday in June | 14 February |

Easter is the Gregorian computus (the anonymous algorithm). The tests pin every built-in country's dates for 2026 to
2030, and France's 2034. **The name** (`{name}`) is the English one everywhere ("Mother's Day"); set `title` for
another ("Mothering Sunday", "Fête des mères"). The default `match` adds the country's own name where it has one
(Muttertag, Moederdag, fête des mères, festa della mamma, día de la madre, and the fathers' and Valentine's).

**Sources** (checked 3 Dec 2026):
- **US:** set in law: 36 U.S.C. §117, "The second Sunday in May is Mother's Day"
  ([law.cornell.edu/uscode/text/36/117](https://www.law.cornell.edu/uscode/text/36/117)) and §109, "The third Sunday
  in June is Father's Day" ([law.cornell.edu/uscode/text/36/109](https://www.law.cornell.edu/uscode/text/36/109)).
- **FR:** Code de l'action sociale et des familles, article D. 215-2: "La fête des mères est fixée au dernier dimanche
  de mai. Si cette date coïncide avec celle de la Pentecôte, la fête des mères a lieu le premier dimanche de juin."
  ([Légifrance](https://www.legifrance.gouv.fr/jorf/article_jo/JORFARTI000001868856)). Father's Day in France is
  custom, not law.
- **GB, IE:** Mothering Sunday, the fourth Sunday in Lent
  ([timeanddate.com](https://www.timeanddate.com/holidays/uk/mothering-sunday),
  [officeholidays.com](https://www.officeholidays.com/holidays/united-kingdom/mothering-sunday)).
- **DE:** Muttertag, the 2nd Sunday in May, isn't set in law ("Der Muttertag ist nicht gesetzlich verankert",
  [de.wikipedia.org/wiki/Muttertag](https://de.wikipedia.org/wiki/Muttertag)); moving it when it falls on Whit Sunday
  is a florists' convention only (2008 kept it on the day), so the tool doesn't (next: 2035). Vatertag is Ascension
  Day, a public holiday.
- **CA, IN, NL, AU, NZ, IT, ES** (none set in law), and a second source for the others: Wikipedia's date tables,
  [Mother's Day](https://en.wikipedia.org/wiki/Mother%27s_Day) and
  [Father's Day](https://en.wikipedia.org/wiki/Father%27s_Day).

A country not in the table needs a `rule` for each day it has on; an explicit `rule` overrides the country's:
`easter-21`, `easter+39`, `2nd sunday may` (1st to 4th, or `last`; the month in full or its first three letters),
`last sunday may unless whit sunday`, or a date, `03-19`.

### The settings

```toml
[family_days]
country = "GB"                  # whose dates: the table above; or a rule for each day
calendar = ""                   # an Outlook calendar of yours by name; "" the default calendar
categories = []                 # e.g. ["Personal"]
sensitivity = "private"         # or normal, personal, confidential
reminder_at = "12:00"           # the reminder's slot; "" for an all-day reminder
reminder_minutes = 30           # 5 to 240
popup = true                    # the reminder pops up 15 minutes before; the day's entry never does
# body = "..."                  # the day's entry's text (default: who wrote it, and where to switch it off)
# reminder_body = "..."         # the reminder's (default: "{name} is {date}. ...")

[family_days.mothers_day]       # and [family_days.fathers_day], [family_days.valentines_day]: the same keys
enabled = true                  # a day without its section is off
title = "{name}"
reminder = true
weeks_before = 4                # 1 to 12; Valentine's Day's default is 1
reminder_title = "Get a {name} card and present"
# rule = "easter-21"            # only to override the country
# match = "mother'?s day|mothering sunday"   # an entry already there that counts as this one
# calendar = "Family"           # this day only
# body = "..."                  # this day only; reminder_body too
```

**Text is read strictly:** `{name}` is the day's name and `{date}` its date ("Sun 7 Mar"); any other `{placeholder}`
is a settings error naming the setting, as is an unknown key, a `weeks_before` outside 1 to 12, a `reminder_at` that
isn't `HH:MM` or `""`, a `rule` or `match` that doesn't read, or a country it doesn't know for a day without a rule.

## The shared activity journal (0.6.0)

With **`journal_file`** set (top level, or in the base file so every tool shares it: by convention
`journal_file = "%EA_LOCAL%/journal.jsonl"`), each entry it adds, takes over, updates or removes is also **one JSON line
in a journal shared by the tools**, written through background-tools-lib's
[ActivityJournal](https://github.com/gareth-jones-zen/background-tools-lib#activityjournal), for a "while you were
away" view. Without it, nothing is written (the default).

```json
{"id":"c2e94b0f7a15","when":"2026-11-19T07:00:03.441+00:00","tool":"calendar-bank-holidays","what":"add","by":"auto","subject":"Boxing Day (substitute day), Mon 28 Dec 2026","rule":"all_day","why":"Boxing Day","item":"AAMkAD...","sensitivity":"normal"}
```

| `what` | When | `undo` |
|---|---|---|
| `add`, `take-over`, `update`, `remove` | `run` (by the task, or by hand: the same rules), `by` `auto` | none: the next run would put it back as the rules say |
| `remove` | `remove`, `by` `hand`, `rule` `by hand` | `calendar-bank-holidays run` (acts at once; `plan` shows what it would write) |

- **Only what was sent**: never `plan` or a `--dry-run`. A change whose answer was lost (it may or may not have
  landed) has `"outcome": "unconfirmed"`; the next run reads the calendar back as always.
- `subject` is the entry's title and its day; `rule` is `all_day` or `block`; `why` is GOV.UK's name for the day, with
  the reason for a removal (`not a bank holiday`, `switched off`, `a second one for the day`) or the entry of yours
  taken over;
  `item` is the event id.
- **A bank holiday's line is `"sensitivity": "normal"`** (they're public); **a family day's is `"private"`**, its
  `rule` the day's key (`mothers_day`, or `mothers_day_reminder`).
- **Writing it never fails the run**: a problem is logged (`journal: couldn't write to ...`) and the run carries on.

## Pause

**Every write to the calendar goes through the pause gate first** (background-tools-lib's
[WriteDoor](https://github.com/gareth-jones-zen/background-tools-lib#writedoor-v01-11-dec-2026)), so `right-hand pause`
stops it without touching the scheduled task. It reads `pause_file` (top level, usually from the base file: by
convention `pause_file = "%EA_LOCAL%/pause.json"`) afresh before each entry it adds, takes over, updates or removes.
Without `pause_file` it's never paused.

| Command | Who | Soft pause (`all` or `calendar-bank-holidays`) | Hard pause, or a pause file that won't read |
|---|---|---|---|
| `run` (the task, or the same rules by hand) | `auto` | Held: nothing written | Held: nothing written |
| `remove` | `hand` | Goes, with one line saying so | Refused, exit 2, nothing removed |
| `plan`, `--dry-run` | | Write nothing, so never asked; `plan` says a run would write nothing | The same |

- **A held run isn't replayed.** It prints and logs the pause once ("Paused (all) since Wed 16 Dec 17:30, until Mon 4
  Jan 09:00: leave: held, nothing sent."), logs each entry held (`bank-holiday entry: held, nothing sent (...)`,
  `family-day entry: ...`), and ends its done line with `paused: would add 2, remove 1, nothing written`. The first run
  after the pause works out what's true then and does that; nothing from the pause is kept. Exit 0: it ran as asked.
- **No review item**: nothing is lost, as the next run re-derives everything.
- **No outbound guard**: the entries are the owner's own, from GOV.UK's list and the settings, with no text of theirs.
- **`calendar-bank-holidays capabilities`** prints `pause`, one capability a line, for right-hand's `pause status`.

## Commands

```
calendar-bank-holidays plan               each bank holiday, and what a run would change
calendar-bank-holidays run [--dry-run]    make the calendar match
calendar-bank-holidays remove [--dry-run] take out its entries from today on (family days' too)
calendar-bank-holidays autostart on       run daily and at logon (off, restart, status)
calendar-bank-holidays sign-in            sign in to Microsoft (once; opens a browser)
calendar-bank-holidays config             create the settings file (if missing) and say where it is
calendar-bank-holidays capabilities       what it honours, one per line (pause)
```

**Exit codes:** 0 done (a run held by a pause included); 1 failed, or stopped for safety; 2 settings, arguments or
sign-in, or `remove` refused by a hard pause (nothing removed).

## Settings

`%APPDATA%\calendar-bank-holidays\config.toml` by default (`--config` or `CALENDAR_BANK_HOLIDAYS_CONFIG` for another). Read strictly:
an unknown setting, or one of the wrong type, is an error that names it.

```toml
base = "base-config.toml"         # optional: settings shared with other tools (background-tools-lib's BaseSettings)
login_hint = "you@example.com"
tenant = "organizations"
msal_cache = "..."                # optional: another tool's token cache, to share its sign-in
time_zone = "GMT Standard Time"   # optional (a Windows name); default this PC's
log_file = "..."                  # default %LOCALAPPDATA%\calendar-bank-holidays\calendar-bank-holidays.log
state_file = "..."                # whether runs are failing, and the day the list was last read
cache_file = "..."                # the last good copy of GOV.UK's list
journal_file = "..."              # optional: the shared activity journal (0.6.0; usually from the base file)
pause_file = "..."                # optional: right-hand's pause file, read before every write (usually from the base file); none: never paused
enabled = true                    # false: runs do nothing (`remove` takes its entries out)
region = "england-and-wales"      # or scotland, northern-ireland
months_ahead = 12
feed_url = "https://www.gov.uk/bank-holidays.json"
notify = true
max_deletes = 5
settle_minutes = 5                # optional (0.7.0; top level, usually from the base file): how long after a wake or logon a failure is retried quietly; 0 to 60, 0 off
body = "Written by calendar-bank-holidays from GOV.UK's list. Changes made here are overwritten."
extra = [ { date = 2027-12-24, name = "Christmas Eve closure" } ]
skip = []

[all_day]
enabled = true
title = "{name}{note}"
show_as = "free"                  # free, tentative, busy, oof or workingElsewhere
categories = ["Bank holiday"]
skip_if_exists = true

[block]
enabled = false
title = "Bank holiday"
hours = "09:00-17:00"
show_as = "oof"
categories = ["Bank holiday"]

[adopt]
subjects = '^\s*bank holiday\b'   # "" to take over nothing (only ever as the block)

[schedule]                        # when the task runs: see below
daily_at = "07:00"

[family_days]                     # optional (0.8.0): see "Family days"
country = "GB"
```

### [schedule]

When the task runs, in the keys every background-tools-lib tool shares (`every_minutes`, `daily_at`, `hours`, `days`,
`at_logon`, `after_unlock_minutes`, `end_date`): see background-tools-lib's README, "[schedule]: the shared scheduling
settings". This tool's defaults:

```toml
[schedule]
daily_at = "07:00"
at_logon = true
after_unlock_minutes = 0          # 0: no run after unlocking
```

`autostart on` registers the task from it and records it; `autostart status` says when the settings have changed since
(run `autostart on` again). A change Task Scheduler refuses, or another copy's task, is one line and exit 1 (0.7.2),
with "Run `autostart on` again in a minute." where trying again may help. A run outside `hours` or `days`, or after
`end_date`, does nothing. Before 0.4.0,
`daily_at` and `after_unlock_minutes` were top-level settings: they still work, logged as deprecated, but not together
with `[schedule]`.

## Building

.NET 11 (see `global.json`), with the shared libraries from
[background-tools-lib](https://github.com/gareth-jones-zen/background-tools-lib) checked out beside this repo:

```
dotnet test -c Release
dotnet publish src/CalendarBankHolidays.Console -c Release -r win-x64 -o out    # Native AOT
```

A tag `vX.Y.Z` builds a release (`.github/workflows/release.yml`), against the library commit pinned there.

GOV.UK's bank holiday data is published under the [Open Government Licence v3.0](https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/).
