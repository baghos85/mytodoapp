using MyTodoApp.Domain.Common;

namespace MyTodoApp.Domain.UnitTests.Common;

public sealed class OptionalTests
{
    [Fact]
    public void Missing_SameAsDefault_IsNotSetAndValueThrows()
    {
        var missing = Optional<int?>.Missing;

        Assert.False(missing.IsSet);
        Assert.Equal(default, missing);
        Assert.Equal(7, missing.GetValueOrDefault(7));
        Assert.Throws<InvalidOperationException>(() => missing.Value);
    }

    [Fact]
    public void Of_Null_IsSetWithNullValue()
    {
        var clear = Optional<int?>.Of(null);

        Assert.True(clear.IsSet);
        Assert.Null(clear.Value);
        Assert.Null(clear.GetValueOrDefault(7));
    }
}
