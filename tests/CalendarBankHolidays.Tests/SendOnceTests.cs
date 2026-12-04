using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using M365Graph;

namespace CalendarBankHolidays.Tests;

/// <summary>Graph stood in for: each request gets the next queued answer, and is recorded.</summary>
internal sealed class FakeGraph : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> answers = new();
    public List<string> Seen { get; } = [];
    public List<string> Queries { get; } = [];

    public void Reply(HttpStatusCode status, string body = "{}") =>
        answers.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    public void Fail(Exception error) => answers.Enqueue(() => throw error);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Seen.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
        Queries.Add(Uri.UnescapeDataString(request.RequestUri.Query));
        return Task.FromResult(answers.Dequeue()());
    }

    public GraphCalendar Calendar() => new(new GraphClient(new GraphClientOptions { Log = _ => { } }, this,
        token: (_, _) => Task.FromResult("tok"), delay: (_, _) => Task.CompletedTask), TimeZoneInfo.Utc);
}

/// <summary>A write that may have reached Microsoft is never resent: a create is sent once and a 5xx or a lost answer
/// is "may have gone"; an update of an entry it owns, and reads, still retry a 5xx.</summary>
public sealed class SendOnceTests
{
    private static readonly JsonObject Body = new()
    {
        ["subject"] = "Christmas Day", ["isAllDay"] = true,
        ["start"] = new JsonObject { ["dateTime"] = "2026-12-25T00:00:00", ["timeZone"] = "UTC" },
    };

    [Fact]
    public void A_create_that_gets_a_5xx_is_sent_once_and_may_have_gone()
    {
        var graph = new FakeGraph();
        graph.Reply(HttpStatusCode.ServiceUnavailable, "{\"error\": \"busy\"}");
        var error = Assert.Throws<GraphDeliveryUnknownException>(() => graph.Calendar().Create(Body));
        Assert.Equal(["POST /v1.0/me/events"], graph.Seen);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.Status);
    }

    [Fact]
    public void A_create_that_times_out_after_sending_is_sent_once_and_may_have_gone()
    {
        var graph = new FakeGraph();
        graph.Fail(new TaskCanceledException("timed out", new TimeoutException()));
        var error = Assert.Throws<GraphDeliveryUnknownException>(() => graph.Calendar().Create(Body));
        Assert.Single(graph.Seen);
        Assert.Null(error.Status);
    }

    [Fact]
    public void An_update_of_its_own_entry_retries_a_5xx()
    {
        var graph = new FakeGraph();
        graph.Reply(HttpStatusCode.BadGateway);
        graph.Reply(HttpStatusCode.OK);
        graph.Calendar().Update("abc", Body);
        Assert.Equal(["PATCH /v1.0/me/events/abc", "PATCH /v1.0/me/events/abc"], graph.Seen);
    }

    [Fact]
    public void Reading_the_calendar_retries_a_5xx()
    {
        var graph = new FakeGraph();
        graph.Reply(HttpStatusCode.ServiceUnavailable);
        graph.Reply(HttpStatusCode.OK, "{\"value\": []}");
        Assert.Empty(graph.Calendar().Events(new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29)));
        Assert.Equal(2, graph.Seen.Count);
    }

    [Fact]
    public void The_default_calendars_read_carries_all_three_properties_and_keeps_attendees_selected()
    {
        var graph = new FakeGraph();
        graph.Reply(HttpStatusCode.OK, """
            {"value": [{"id": "a", "subject": "Mother's Day", "isAllDay": true, "isOrganizer": true,
              "start": {"dateTime": "2027-03-07T00:00:00.0000000"}, "end": {"dateTime": "2027-03-08T00:00:00.0000000"},
              "attendees": [{"type": "required"}, {"type": "resource"}],
              "singleValueExtendedProperties": [{"id": "String {2c8e5b41-7d3a-4f19-a6e2-91b0d4c37f58} Name calendar-bank-holidays.family", "value": "2027-03-07 mothers_day"}]}]}
            """);
        var read = Assert.Single(graph.Calendar().Events(new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 31)));
        Assert.Equal("2027-03-07 mothers_day", read.FamilyKey);   // 0.8.1: the default's one read serves the family days too
        Assert.Equal(1, read.Attendees);                          // rooms aside
        Assert.Equal(["GET /v1.0/me/calendarView"], graph.Seen);
        // Graph leaves out the expanded properties when only simple fields are selected (4 Dec 2026): attendees, a
        // complex field, must stay, or every entry of the tool's would look like someone else's.
        Assert.Contains("$select=subject,start,end,isAllDay,isOrganizer,attendees,isCancelled&", graph.Queries[0]);
        foreach (var property in new[] { "calendar-bank-holidays.day", "calendar-bank-holidays.hash", "calendar-bank-holidays.family" })
            Assert.Contains(property, graph.Queries[0]);
    }

    [Fact]
    public void A_delete_retries_a_5xx()
    {
        var graph = new FakeGraph();
        graph.Reply(HttpStatusCode.InternalServerError);
        graph.Reply(HttpStatusCode.NoContent, "");
        graph.Calendar().Delete("abc");
        Assert.Equal(["DELETE /v1.0/me/events/abc", "DELETE /v1.0/me/events/abc"], graph.Seen);
    }
}
