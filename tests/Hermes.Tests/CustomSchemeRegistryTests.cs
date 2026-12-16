// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Infrastructure;
using Xunit;

namespace Hermes.Tests;

public sealed class CustomSchemeRegistryTests
{
    [Fact]
    public void Fix_ReturnsEachSchemeOnceInLowercaseAndOrdinalOrder()
    {
        var registry = new CustomSchemeRegistry();
        registry.Add("Media");
        registry.Add("art");
        registry.Add("ART");

        Assert.Equal(["art", "media"], registry.Fix());
    }

    [Theory]
    [InlineData("http")]
    [InlineData("HTTPS")]
    public void Add_IgnoresWebSchemes(string scheme)
    {
        var registry = new CustomSchemeRegistry();
        registry.Add(scheme);

        Assert.Empty(registry.Fix());
    }

    [Fact]
    public void Add_AfterFix_AcceptsASchemeAlreadyRegistered()
    {
        var registry = new CustomSchemeRegistry();
        registry.Add("art");
        registry.Fix();

        registry.Add("Art");
        registry.Add("http");
    }

    [Fact]
    public void Add_AfterFix_RefusesANewSchemeAndNamesPrewarm()
    {
        var registry = new CustomSchemeRegistry();
        registry.Fix();

        var error = Assert.Throws<InvalidOperationException>(() => registry.Add("art"));

        Assert.Contains("'art'", error.Message, StringComparison.Ordinal);
        Assert.Contains("HermesWindow.Prewarm(\"art\")", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Add_RefusesAnEmptyName(string scheme)
    {
        Assert.Throws<ArgumentException>(() => new CustomSchemeRegistry().Add(scheme));
    }
}
