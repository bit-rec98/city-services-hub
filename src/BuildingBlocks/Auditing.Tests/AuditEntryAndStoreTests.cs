using CityServicesHub.BuildingBlocks.Common.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CityServicesHub.BuildingBlocks.Auditing.Tests;

public class AuditEntryAndStoreTests
{
    private class TestDbContext : DbContext
    {
        public TestDbContext(DbContextOptions<TestDbContext> options) : base(options) { }
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyAuditing();
    }

    private sealed class FixedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static TestDbContext NewDb(string name) =>
        new(new DbContextOptionsBuilder<TestDbContext>().UseInMemoryDatabase(name).Options);

    private static EfAuditStore<TestDbContext> StoreFor(TestDbContext db, Guid? userId, string[] roles, FixedClock clock)
    {
        var user = new Mock<ICurrentUserService>();
        user.SetupGet(u => u.IsAuthenticated).Returns(userId.HasValue);
        user.SetupGet(u => u.UserId).Returns(userId?.ToString());
        user.SetupGet(u => u.Roles).Returns(roles);

        var http = new DefaultHttpContext { TraceIdentifier = "trace-1" };
        http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.1.2.3");
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.SetupGet(a => a.HttpContext).Returns(http);

        return new EfAuditStore<TestDbContext>(db, user.Object, accessor.Object, clock);
    }

    [Fact]
    public void Create_TruncatesLongValues()
    {
        var entry = AuditEntry.Create(DateTime.UtcNow, null, "",
            new AuditRecord("A", "T", new string('x', 500), AuditOutcome.Success, new string('r', 500), new string('d', 5000)),
            null, null);

        entry.ResourceId!.Length.Should().Be(100);
        entry.Reason!.Length.Should().Be(100);
        entry.Details!.Length.Should().Be(AuditEntry.MaxDetailsLength);
    }

    [Fact]
    public async Task Record_AddsUserRolesTimeIpAndTraceFromTheContext()
    {
        using var db = NewDb(nameof(Record_AddsUserRolesTimeIpAndTraceFromTheContext));
        var userId = Guid.NewGuid();
        var clock = new FixedClock();
        var store = StoreFor(db, userId, new[] { "SuperAdmin", "Administrator" }, clock);

        await store.RecordAsync(new AuditRecord("ViewThing", "Thing", "1"));

        var entry = await db.Set<AuditEntry>().SingleAsync();
        entry.UserId.Should().Be(userId);
        entry.Roles.Should().Be("Administrator,SuperAdmin");
        entry.OccurredAtUtc.Should().Be(clock.Now.UtcDateTime);
        entry.RemoteIp.Should().Be("10.1.2.3");
        entry.TraceId.Should().Be("trace-1");
        entry.Action.Should().Be("ViewThing");
    }

    [Fact]
    public async Task Record_WhenNotAuthenticated_HasNoUser()
    {
        using var db = NewDb(nameof(Record_WhenNotAuthenticated_HasNoUser));
        var store = StoreFor(db, null, Array.Empty<string>(), new FixedClock());

        await store.RecordAsync(new AuditRecord("A", "T"));

        (await db.Set<AuditEntry>().SingleAsync()).UserId.Should().BeNull();
    }

    [Fact]
    public async Task Search_FiltersAndPagesFromNewestToOldest()
    {
        using var db = NewDb(nameof(Search_FiltersAndPagesFromNewestToOldest));
        var clock = new FixedClock();
        var user = Guid.NewGuid();
        var store = StoreFor(db, user, new[] { "Administrator" }, clock);
        for (var i = 0; i < 5; i++)
        {
            clock.Now = clock.Now.AddMinutes(1);
            await store.RecordAsync(new AuditRecord(i % 2 == 0 ? "View" : "Edit", "Thing", i.ToString(),
                i == 4 ? AuditOutcome.Denied : AuditOutcome.Success));
        }

        var (all, total) = await store.SearchAsync(new AuditSearchCriteria(), 1, 2);
        total.Should().Be(5);
        all.Select(e => e.ResourceId).Should().Equal("4", "3");

        var (views, viewTotal) = await store.SearchAsync(new AuditSearchCriteria(Action: "View"), 1, 10);
        viewTotal.Should().Be(3);

        var (denied, _) = await store.SearchAsync(new AuditSearchCriteria(Outcome: AuditOutcome.Denied), 1, 10);
        denied.Should().ContainSingle().Which.ResourceId.Should().Be("4");

        var (byUser, byUserTotal) = await store.SearchAsync(new AuditSearchCriteria(UserId: Guid.NewGuid()), 1, 10);
        byUserTotal.Should().Be(0);
        byUser.Should().BeEmpty();
    }
}
