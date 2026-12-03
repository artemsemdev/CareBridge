using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using static CareManagement.Domain.Tests.Support.Synthetic;

namespace CareManagement.Domain.Tests.Common;

public sealed class ResultTests
{
    [Fact]
    public void Success_HoldsTheValue()
    {
        Result<Transition<CaseStatus>> result = new Transition<CaseStatus>(CaseStatus.Open, CaseStatus.Active);

        result.IsSuccess.ShouldBeTrue();
        result.Error.ShouldBeNull();
        result.Value.ShouldBe(new Transition<CaseStatus>(CaseStatus.Open, CaseStatus.Active));
    }

    [Fact]
    public void Failure_HoldsTheError()
    {
        var error = new DomainError.NotFound("Milestone", Guid.CreateVersion7(Now));
        Result<Transition<CaseStatus>> result = error;

        result.IsSuccess.ShouldBeFalse();
        result.Error.ShouldBe(error);
    }

    [Theory]
    [InlineData(CaseStatus.OnHold, 200)]
    [InlineData(CaseStatus.Open, 409)]
    public void Switch_OverTheUnionCases_IsExhaustiveAndMapsToStatusCodes(CaseStatus from, int expected)
    {
        var @case = CaseIn(from);

        var statusCode = @case.Resume(Now) switch
        {
            Transition<CaseStatus> => 200,
            DomainError.ValidationFailed => 400,
            DomainError.NotFound => 404,
            DomainError.InvalidTransition or DomainError.RuleViolated => 409,
            DomainError => 500,
        };

        statusCode.ShouldBe(expected);
    }
}
