using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>A document that hangs in the queue (superuser.com/questions/387682, 223950).</summary>
public class PrintCheckTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
    private const uint ErrorWhilePrinting = 8210; // what a server really told about a printer that is not there
    private static WaitingJob Job(double minutesAgo, uint status = ErrorWhilePrinting, int id = 1, string printer = "Office") => new(printer, id, status, Now.AddMinutes(-minutesAgo));
    private static string Kind(PrinterFacts p, uint status = ErrorWhilePrinting, bool answers = true) => Assert.Single(PrintCheck.Judge([Job(20, status)], [p], Now, (_, _) => answers)).Kind;

    [Fact]
    public void The_reason_why_a_document_hangs_is_named()
    {
        var office = new PrinterFacts("Office", 2, false, "192.168.1.20", 9100);
        Assert.Equal("address", Kind(office, answers: false));
        Assert.Equal("stuck", Kind(office));
        Assert.Equal("paused", Kind(office with { State = 1 }, answers: false));
        Assert.Equal("paused", Kind(office, status: 1));
        Assert.Equal("itself", Kind(office with { State = 0x10 }));
        Assert.Equal("offline", Kind(new("Office", 0, true)));
        Assert.Equal("stuck", Kind(new("Another", 0, true))); // the printer has been removed, its document has not
    }

    [Fact]
    public void Only_a_queue_that_does_not_get_on_is_trouble()
    {
        Assert.Empty(PrintCheck.Waiting([Job(5)], Now));
        Assert.Empty(PrintCheck.Waiting([Job(500, status: 0x80), Job(400, status: 0x1000)], Now)); // printed and kept on purpose
        var q = Assert.Single(PrintCheck.Waiting([Job(5, status: 0, id: 3), Job(20), Job(15, status: 0, id: 2)], Now));
        Assert.Equal((1, 3), (q.First.Id, q.Count));
        Assert.Equal(2, PrintCheck.Waiting([Job(20), Job(20, printer: "Home")], Now).Count);
    }

    /// <summary>Windows tries a missing printer again and again and says "printing" for a minute each time (seen on a server).</summary>
    [Fact]
    public void A_long_document_is_told_from_a_printer_that_is_not_there()
    {
        const uint printing = 8208;
        var office = new PrinterFacts("Office", 1024, false, "192.168.1.20", 9100);
        WaitingJob[] jobs = [Job(20, printing), Job(15, status: 0, id: 2)];
        Assert.Empty(PrintCheck.Judge(jobs, [office], Now, (_, _) => true));
        Assert.Empty(PrintCheck.Judge(jobs, [office with { Host = "" }], Now, (_, _) => false)); // over USB
        Assert.Equal(("address", 2), PrintCheck.Judge(jobs, [office], Now, (_, _) => false).Select(t => (t.Kind, t.Jobs)).Single());
    }

    [Fact]
    public void A_printer_is_asked_over_the_network_only_when_something_waits_for_it()
    {
        Assert.Empty(PrintCheck.Judge([Job(1)], [new("Office", 0, false, "192.168.1.20", 9100)], Now, (_, _) => throw new InvalidOperationException()));
        Assert.NotNull(PrintCheck.Read()); // the queue of this PC, whatever is in it
    }

    [Theory]
    [InlineData("Stopped", 4, 60, "disabled")]
    [InlineData("Stopped", 2, 60, "stopped")]
    [InlineData("Stopped", 2, 1, "")] // Windows is still starting
    [InlineData("Stopped", 3, 60, "")] // starts when it is needed
    [InlineData("Start Pending", 2, 60, "")]
    public void A_service_that_rests_is_told_from_one_that_is_missing(string state, int start, int minutes, string expected) => Assert.Equal(expected, PrintCheck.ServiceTrouble(state, start, TimeSpan.FromMinutes(minutes)));

    [Theory]
    [InlineData("paused")]
    [InlineData("itself")]
    [InlineData("address")]
    [InlineData("offline")]
    [InlineData("stuck")]
    public void Every_reason_has_its_words(string kind)
    {
        var items = new List<HealthItem>();
        HealthCheck.Printing(items, new("", [new(kind, "Office", 3, Now, "192.168.1.20")]));
        var row = new HealthRow(Assert.Single(items));
        Assert.Contains("Office", row.Title);
        Assert.DoesNotContain("health.print", row.Title);
        Assert.Contains("3", row.Detail);
        Assert.True(row.HasAdvice);
        Assert.Equal("ms-settings:printers", row.Destination); // there is the queue; the list of drivers would not help
    }

    [Theory]
    [InlineData("disabled", HealthLevel.Info)]
    [InlineData("stopped", HealthLevel.Warning)]
    public void The_service_is_told(string service, HealthLevel level)
    {
        var items = new List<HealthItem>();
        HealthCheck.Printing(items, new(service, []));
        Assert.Equal(level, Assert.Single(items).Level);
        Assert.DoesNotContain("health.print", new HealthRow(items[0]).Title);
        items.Clear();
        HealthCheck.Printing(items, new("", []));
        Assert.Empty(items);
    }
}
