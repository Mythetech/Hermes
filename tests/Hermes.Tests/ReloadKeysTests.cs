// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Platforms;
using Xunit;

namespace Hermes.Tests;

public class ReloadKeysTests
{
    private const uint F5 = 0x74, R = 0x52, BrowserRefresh = 0xA8, F12 = 0x7B;

    [Theory]
    [InlineData(F5, false, true)]
    [InlineData(F5, true, true)]
    [InlineData(BrowserRefresh, false, true)]
    [InlineData(R, true, true)]
    [InlineData(R, false, false)]
    [InlineData(F12, false, false)]
    public void Reloads_OnlyForTheKeysThatReloadAPage(uint virtualKey, bool control, bool expected) =>
        Assert.Equal(expected, ReloadKeys.Reloads(virtualKey, control));
}
