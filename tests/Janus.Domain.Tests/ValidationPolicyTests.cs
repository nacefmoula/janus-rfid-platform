using Janus.Domain.Validations;

namespace Janus.Domain.Tests;

public class ValidationPolicyTests
{
    [Theory]
    [InlineData("04a1b2c3d4e5f6", "04A1B2C3D4E5F6")]
    [InlineData("  04A1B2  ", "04A1B2")]
    public void NormalizeCardUid_TrimsAndUppercases(string input, string expected)
    {
        Assert.Equal(expected, ValidationPolicy.NormalizeCardUid(input));
    }
}
