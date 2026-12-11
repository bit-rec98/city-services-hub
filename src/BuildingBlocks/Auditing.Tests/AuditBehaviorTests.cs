using CityServicesHub.BuildingBlocks.Common.Application;
using MediatR;

namespace CityServicesHub.BuildingBlocks.Auditing.Tests;

public class AuditBehaviorTests
{
    private record Created(Guid Id);

    private record Ping(string? ResourceId = null) : IRequest<Result>, IAuditedRequest
    {
        public string AuditAction => "Ping";
        public string AuditResourceType => "Thing";
        public string? AuditResourceId => ResourceId;
        public string? AuditDetails => "x=1";
    }

    private record Create : IRequest<Result<Created>>, IAuditedRequest
    {
        public string AuditAction => "Create";
        public string AuditResourceType => "Thing";
    }

    private readonly Mock<IAuditLog> _audit = new();
    private AuditRecord? _recorded;

    public AuditBehaviorTests() =>
        _audit.Setup(a => a.RecordAsync(It.IsAny<AuditRecord>(), It.IsAny<CancellationToken>()))
            .Callback<AuditRecord, CancellationToken>((r, _) => _recorded = r)
            .Returns(Task.CompletedTask);

    [Fact]
    public async Task Success_IsRecordedWithTheRequestData()
    {
        var behavior = new AuditBehavior<Ping, Result>(_audit.Object);

        await behavior.Handle(new Ping("42"), () => Task.FromResult(Result.Success()), default);

        _recorded.Should().BeEquivalentTo(new AuditRecord("Ping", "Thing", "42", AuditOutcome.Success, null, "x=1"));
    }

    [Fact]
    public async Task Failure_IsRecordedWithItsErrorCode()
    {
        var behavior = new AuditBehavior<Ping, Result>(_audit.Object);

        await behavior.Handle(new Ping("42"), () => Task.FromResult(Result.Failure(new Error("Thing.NotFound", "x"))), default);

        _recorded!.Outcome.Should().Be(AuditOutcome.Failure);
        _recorded.Reason.Should().Be("Thing.NotFound");
    }

    [Theory]
    [InlineData("Appointment.Forbidden")]
    [InlineData("Thing.Unauthorized")]
    public async Task PermissionErrors_AreRecordedAsDenied(string code)
    {
        var behavior = new AuditBehavior<Ping, Result>(_audit.Object);

        await behavior.Handle(new Ping(), () => Task.FromResult(Result.Failure(new Error(code, "x"))), default);

        _recorded!.Outcome.Should().Be(AuditOutcome.Denied);
        _recorded.Reason.Should().Be(code);
    }

    [Fact]
    public async Task CreatedResourceId_IsTakenFromTheResponseValue()
    {
        var id = Guid.NewGuid();
        var behavior = new AuditBehavior<Create, Result<Created>>(_audit.Object);

        await behavior.Handle(new Create(), () => Task.FromResult(Result.Success(new Created(id))), default);

        _recorded!.ResourceId.Should().Be(id.ToString());
    }

    [Fact]
    public async Task UnexpectedException_IsRecordedAsFailureAndRethrown()
    {
        var behavior = new AuditBehavior<Ping, Result>(_audit.Object);

        var act = () => behavior.Handle(new Ping(), () => throw new InvalidOperationException("boom"), default);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _recorded!.Outcome.Should().Be(AuditOutcome.Failure);
        _recorded.Reason.Should().Be(nameof(InvalidOperationException));
    }

    [Fact]
    public async Task WhenTheAuditLogFails_TheOperationFailsToo()
    {
        _audit.Setup(a => a.RecordAsync(It.IsAny<AuditRecord>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("sin base de datos"));
        var behavior = new AuditBehavior<Ping, Result>(_audit.Object);

        var act = () => behavior.Handle(new Ping(), () => Task.FromResult(Result.Success()), default);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
