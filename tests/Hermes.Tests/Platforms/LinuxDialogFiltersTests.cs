// Copyright (c) Mythetech. Licensed under the MIT License.
#if LINUX
using Hermes.Abstractions;
using Hermes.Platforms.Linux;
using Xunit;

namespace Hermes.Tests.Platforms;

public class LinuxDialogFiltersTests
{
    [Fact]
    public void ToNamePatternPairs_SendsANameAndItsPatternsForEachFilter()
    {
        var pairs = LinuxDialogFilters.ToNamePatternPairs(
            [new DialogFilter("Data", ["7z", "001"]), new DialogFilter("All files", ["*"])]);

        Assert.Equal(["Data", "*.7[zZ];*.001", "All files", "*"], pairs);
    }

    [Theory]
    [InlineData("sln", "*.[sS][lL][nN]")]
    [InlineData(".sln", "*.[sS][lL][nN]")]
    [InlineData("*.sln", "*.[sS][lL][nN]")]
    [InlineData("*.*", "*")]
    [InlineData("tar.gz", "*.[tT][aA][rR].[gG][zZ]")]
    public void ToNamePatternPairs_AcceptsEveryWayAppsWriteAnExtension(string extension, string expected)
    {
        var pairs = LinuxDialogFilters.ToNamePatternPairs([new DialogFilter("Files", [extension])]);

        Assert.Equal(expected, pairs[1]);
    }

    [Fact]
    public void ToNamePatternPairs_ShowsEveryFile_ForAFilterWithoutExtensions() =>
        Assert.Equal(["Any", "*"], LinuxDialogFilters.ToNamePatternPairs([new DialogFilter("Any", [])]));

    [Fact]
    public void ToNamePatternPairs_IsEmpty_WithoutFilters() =>
        Assert.Empty(LinuxDialogFilters.ToNamePatternPairs(null));
}
#endif
