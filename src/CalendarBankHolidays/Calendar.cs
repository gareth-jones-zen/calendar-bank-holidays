using System.Globalization;
using System.Text.Json.Nodes;
using M365Graph;
using WinBackground;

namespace CalendarBankHolidays;

/// <summary>What a run reads and writes in your calendar. GraphCalendar is the real one; tests give a fake.</summary>
public interface ICalendar
{
    /// <summary>Every event in the default calendar from first to last (inclusive), with the tool's properties (the
    /// bank holidays' and, from 0.8.1, the family days').</summary>
    IReadOnlyList<CalEvent> Events(DateOnly first, DateOnly last);

    string Create(JsonObject body);

    /// <summary>Rewrite an entry, stamping it as calendar-bank-holidays' own (also how a hand-made one is taken over).</summary>
    void Update(string id, JsonObject body);

    void Delete(string id);

    /// <summary>The owner's own calendars (not other people's shared with them), the default marked.</summary>
    IReadOnlyList<CalendarInfo> Calendars();

    /// <summary>Every event in one calendar from first to last, with the tool's properties (the family days' too).</summary>
    IReadOnlyList<CalEvent> CalendarEvents(CalendarInfo calendar, DateOnly first, DateOnly last);

    /// <summary>A family day's entry, created in a calendar and stamped with its own property (value: "2027-03-07
    /// mothers_day") and the hash of what was written. Sent once, as <see cref="Create"/>.</summary>
    string CreateFamily(string calendarId, JsonObject body, string property);

    /// <summary>A family day's entry rewritten, stamped again.</summary>
    void UpdateFamily(string id, JsonObject body, string property);
}

/// <summary>Your Outlook calendar through Microsoft Graph (Calendars.ReadWrite). An entry is calendar-bank-holidays' only if it
/// carries its extended property (the day it stands for), plus a hash of what was written; the calendar is the only
/// record. Nothing without the property is changed, except a hand-made entry on a bank holiday that the [adopt]
/// pattern matches, which is taken over: rewritten as the tool's own, not deleted.</summary>
public sealed class GraphCalendar(GraphClient graph, TimeZoneInfo zone) : ICalendar
{
    public static readonly string[] Scopes = ["Calendars.ReadWrite"];
    public const string PropertySet = "{2c8e5b41-7d3a-4f19-a6e2-91b0d4c37f58}";   // calendar-bank-holidays' own; never change it
    public const string DayProp = $"String {PropertySet} Name calendar-bank-holidays.day";
    public const string HashProp = $"String {PropertySet} Name calendar-bank-holidays.hash";
    /// <summary>A family day's entry (0.8.0): its own property, so a version before 0.8.0, which treats any entry with
    /// DayProp as a bank holiday's, never sees one as its own.</summary>
    public const string FamilyProp = $"String {PropertySet} Name calendar-bank-holidays.family";

    /// <summary>attendees must stay (found 4 Dec 2026): with only simple fields selected, Graph answers from a lighter
    /// read that silently leaves out the singleValueExtendedProperties asked for in $expand, so every entry would look
    /// like someone else's. A complex field (attendees, organizer, location, responseStatus) makes Exchange load each
    /// item, properties and all; that load, not the attendee lists, is what a read costs (a year of a busy calendar,
    /// about 1,000 events: 11-13 s with attendees or without, though without them it's half the bytes). attendees is
    /// also what a take-over needs.</summary>
    private const string Select = "subject,start,end,isAllDay,isOrganizer,attendees,isCancelled";

    private Dictionary<string, string> Headers => new() { ["Prefer"] = $"outlook.timezone=\"{zone.Id}\"" };

    private string Utc(DateOnly day) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), zone).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    /// <summary>All three of the tool's properties, so one read of the default calendar serves the bank holidays and
    /// the family days (0.8.1).</summary>
    private static string Expand => Uri.EscapeDataString(
        $"singleValueExtendedProperties($filter=id eq '{DayProp}' or id eq '{HashProp}' or id eq '{FamilyProp}')");

    public IReadOnlyList<CalEvent> Events(DateOnly first, DateOnly last)
    {
        var url = $"/me/calendarView?startDateTime={Utc(first)}&endDateTime={Utc(last.AddDays(1))}&$select={Select}&$expand={Expand}&$top=250";
        return graph.PagesAsync(url, Scopes, Headers).ToBlockingEnumerable().OfType<JsonObject>().Select(Read).ToList();
    }

    public string Create(JsonObject body)
    {
        var reply = graph.RequestAsync("/me/events", HttpMethod.Post, Stamped(body), Scopes, Headers).GetAwaiter().GetResult();
        return Text(reply, "id") ?? "";
    }

    /// <summary>A create is sent once (the library's default for a POST): a 5xx or a lost answer throws
    /// <see cref="GraphDeliveryUnknownException"/>, and the next run reads the calendar back by the stamp, so an entry
    /// that did land is kept, never added twice. An update is retried like a read: it rewrites the whole of one of the
    /// tool's own entries, or a hand-made one of yours with no attendees, so a repeat lands the same and tells nobody.</summary>
    public void Update(string id, JsonObject body) =>
        graph.RequestAsync($"/me/events/{Uri.EscapeDataString(id)}", HttpMethod.Patch, Stamped(body), Scopes, Headers,
            policy: GraphRetryPolicy.Read).GetAwaiter().GetResult();

    public void Delete(string id) =>
        graph.RequestAsync($"/me/events/{Uri.EscapeDataString(id)}", HttpMethod.Delete, null, Scopes, Headers).GetAwaiter().GetResult();

    public IReadOnlyList<CalendarInfo> Calendars()
    {
        var all = graph.PagesAsync("/me/calendars?$select=id,name,isDefaultCalendar,owner&$top=100", Scopes, Headers)
            .ToBlockingEnumerable().OfType<JsonObject>().ToList();
        var defaultId = all.FirstOrDefault(c => c["isDefaultCalendar"] is JsonValue v && v.TryGetValue<bool>(out var d) && d) is { } dc
            ? Text(dc, "id")
            : Text(graph.RequestAsync("/me/calendar?$select=id", HttpMethod.Get, null, Scopes, Headers).GetAwaiter().GetResult(), "id");
        string? Owner(JsonObject c) => c["owner"] is JsonObject o ? Text(o, "address")?.ToLowerInvariant() : null;
        var me = all.FirstOrDefault(c => Text(c, "id") == defaultId) is { } mine ? Owner(mine) : null;
        // The owner's own: those with the default calendar's owner (a calendar shared with them has its owner's).
        return all.Where(c => Text(c, "id") is { Length: > 0 } && (me is null || Owner(c) is null || Owner(c) == me))
            .Select(c => new CalendarInfo(Text(c, "id")!, Text(c, "name") ?? "", Text(c, "id") == defaultId))
            .OrderBy(c => c.IsDefault ? 0 : 1).ToList();
    }

    public IReadOnlyList<CalEvent> CalendarEvents(CalendarInfo calendar, DateOnly first, DateOnly last)
    {
        var url = $"/me/calendars/{Uri.EscapeDataString(calendar.Id)}/calendarView?startDateTime={Utc(first)}&endDateTime={Utc(last.AddDays(1))}&$select={Select}&$expand={Expand}&$top=250";
        return graph.PagesAsync(url, Scopes, Headers).ToBlockingEnumerable().OfType<JsonObject>().Select(o => Read(o) with { CalendarId = calendar.Id }).ToList();
    }

    public string CreateFamily(string calendarId, JsonObject body, string property)
    {
        var reply = graph.RequestAsync($"/me/calendars/{Uri.EscapeDataString(calendarId)}/events", HttpMethod.Post, FamilyStamped(body, property), Scopes, Headers)
            .GetAwaiter().GetResult();
        return Text(reply, "id") ?? "";
    }

    public void UpdateFamily(string id, JsonObject body, string property) =>
        graph.RequestAsync($"/me/events/{Uri.EscapeDataString(id)}", HttpMethod.Patch, FamilyStamped(body, property), Scopes, Headers,
            policy: GraphRetryPolicy.Read).GetAwaiter().GetResult();

    /// <summary>A family day's entry with its own property and the hash, never DayProp.</summary>
    public static JsonObject FamilyStamped(JsonObject body, string property)
    {
        var output = (JsonObject)body.DeepClone();
        output["singleValueExtendedProperties"] = new JsonArray(
            new JsonObject { ["id"] = FamilyProp, ["value"] = property },
            new JsonObject { ["id"] = HashProp, ["value"] = Planner.Digest(body) });
        return output;
    }

    public static JsonObject Stamped(JsonObject body)
    {
        var output = (JsonObject)body.DeepClone();
        output["singleValueExtendedProperties"] = new JsonArray(
            new JsonObject { ["id"] = DayProp, ["value"] = ((string)body["start"]!["dateTime"]!)[..10] + ((bool)body["isAllDay"]! ? " all-day" : " block") },
            new JsonObject { ["id"] = HashProp, ["value"] = Planner.Digest(body) });
        return output;
    }

    internal static CalEvent Read(JsonObject o)
    {
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (o["singleValueExtendedProperties"] is JsonArray list)
            foreach (var p in list.OfType<JsonObject>())
                if (Text(p, "id") is { } id)
                    props[id] = Text(p, "value") ?? "";
        // "2027-03-26 all-day" or "2027-03-26 block": the day it stands for, and which kind of entry.
        DateOnly? owned = props.TryGetValue(DayProp, out var d) && d.Length >= 10
                          && DateOnly.TryParseExact(d[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
        var kind = d is not null && d.EndsWith(" block", StringComparison.Ordinal) ? Kind.Block : Kind.AllDay;
        return new CalEvent(Text(o, "id") ?? "", Text(o, "subject") ?? "", Time(o["start"]), Time(o["end"]), Flag(o, "isAllDay"),
            o["isOrganizer"] is not JsonValue v || !v.TryGetValue<bool>(out var organiser) || organiser,
            (o["attendees"] as JsonArray)?.OfType<JsonObject>().Count(a => Text(a, "type") != "resource") ?? 0,
            Flag(o, "isCancelled"))
        {
            OwnedDay = owned,
            OwnedKind = kind,
            Hash = props.GetValueOrDefault(HashProp, ""),
            FamilyKey = props.TryGetValue(FamilyProp, out var family) && family.Length > 0 ? family : null,
        };
    }

    internal static DateTime Time(JsonNode? node)
    {
        var text = (node as JsonObject) is { } o ? Text(o, "dateTime") : null;
        return text is null ? default : DateTime.Parse(text[..Math.Min(19, text.Length)], CultureInfo.InvariantCulture, DateTimeStyles.None);
    }

    internal static string? Text(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool Flag(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static GraphClient Client(Config config) => new(new GraphClientOptions
    {
        CachePath = config.MsalCache ?? M365Graph.Graph.DefaultCachePath,
        Tenant = config.Tenant,
        LoginHint = config.LoginHint,
        Scopes = Scopes,
        SignInHint = "At a console, run: calendar-bank-holidays sign-in",
        Log = Logger.Create(config.LogFile),
    });
}
