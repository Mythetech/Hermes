// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Abstractions;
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

    [Fact]
    public void ToMacExtensions_AcceptsEveryWayAppsWriteAnExtension() =>
        Assert.Equal(["dll", "zip", "gz", "png"], DialogFilterExtensions.ToMacExtensions(
            [new DialogFilter("Plugins", ["*.dll", ".zip", "*.tar.gz"]), new DialogFilter("Images", ["png"])]));

    [Theory]
    [InlineData("*")]
    [InlineData("*.*")]
    [InlineData("*.xls*")]
    [InlineData("db?")]
    public void ToMacExtensions_IsEmpty_WhenAnyFilterShowsEveryFile(string extension) =>
        Assert.Empty(DialogFilterExtensions.ToMacExtensions(
            [new DialogFilter("Text", ["txt"]), new DialogFilter("All files", [extension])]));

    [Fact]
    public void ToMacExtensions_IsEmpty_ForAFilterWithoutExtensionsOrNoFilters()
    {
        Assert.Empty(DialogFilterExtensions.ToMacExtensions([new DialogFilter("Text", ["txt"]), new DialogFilter("All files", [])]));
        Assert.Empty(DialogFilterExtensions.ToMacExtensions(null));
    }
}
