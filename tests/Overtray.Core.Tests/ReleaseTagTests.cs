using Overtray.Core.Updates;

namespace Overtray.Core.Tests;

public sealed class ReleaseTagTests
{
    [Theory]
    [InlineData("v0.3.0", true)]
    [InlineData("v0.2.1", true)]
    [InlineData("v1.0.0", true)]
    [InlineData("v0.2.0", false)]
    [InlineData("v0.1.9", false)]
    [InlineData("v0.3.0-beta.1", false)]
    [InlineData("0.3.0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Newer_than_the_four_part_assembly_version(string? tag, bool newer) =>
        Assert.Equal(newer, ReleaseTag.IsNewer(tag, new Version(0, 2, 0, 0)));

    [Fact]
    public void Parses_three_parts() => Assert.Equal(new Version(1, 12, 3), ReleaseTag.Parse("v1.12.3"));
}
