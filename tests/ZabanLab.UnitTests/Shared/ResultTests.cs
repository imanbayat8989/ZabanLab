using ZabanLab.Shared.Errors;
using ZabanLab.Shared.Results;

namespace ZabanLab.UnitTests.Shared;

public sealed class ResultTests
{
    [Fact]
    public void Success_ExposesValue()
    {
        var result = Result.Success(42);

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void Failure_CarriesErrorAndHidesValue()
    {
        var error = Error.NotFound("Project does not exist.");
        var result = Result.Failure<int>(error);

        Assert.True(result.IsFailure);
        Assert.Equal(error.Code, result.Error.Code);
        Assert.Throws<InvalidOperationException>(() => _ = result.Value);
    }

    [Fact]
    public void SuccessfulResult_CannotCarryAnError()
    {
        Assert.Throws<ArgumentException>(() => Result.Failure(Error.None));
    }
}
