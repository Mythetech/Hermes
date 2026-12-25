// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Platforms;
using Xunit;

namespace Hermes.Tests.Platforms;

public class DialogFilterExtensionsTests
{
    [Theory]
    [InlineData("dll", "*.dll")]
    [InlineData(".dll", "*.dll")]
    [InlineData("*.dll", "*.dll")]
    [InlineData("tar.gz", "*.tar.gz")]
    [InlineData("*", "*.*")]
    [InlineData("*.*", "*.*")]
    public void ToWindowsPattern_AcceptsEveryWayAppsWriteAnExtension(string extension, string expected) =>
        Assert.Equal(expected, DialogFilterExtensions.ToWindowsPattern([extension]));

    [Fact]
    public void ToWindowsPattern_JoinsTheExtensionsOfAFilter() =>
        Assert.Equal("*.png;*.jpg", DialogFilterExtensions.ToWindowsPattern(["png", "*.jpg"]));

    [Fact]
    public void ToWindowsPattern_ShowsEveryFile_ForAFilterWithoutExtensions() =>
        Assert.Equal("*.*", DialogFilterExtensions.ToWindowsPattern([]));
}
