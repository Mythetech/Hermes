// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Platforms;
using Xunit;

namespace Hermes.Tests;

public class MenuShortcutKeysTests
{
    private const uint Backspace = 0x08, Left = 0x25, Insert = 0x2D, Delete = 0x2E, F5 = 0x74;

    [Theory]
    [InlineData('S', true, false, false, true)]
    [InlineData('S', true, true, false, true)]
    [InlineData('F', false, false, true, true)]
    [InlineData(F5, false, false, false, true)]
    [InlineData('C', true, false, false, false)]
    [InlineData('Z', true, true, false, false)]
    [InlineData('C', true, true, false, true)]
    [InlineData('C', true, false, true, true)]
    [InlineData(Delete, false, false, false, false)]
    [InlineData(Backspace, true, false, false, false)]
    [InlineData(Left, true, true, false, false)]
    [InlineData(Insert, true, false, false, false)]
    [InlineData('S', false, false, false, false)]
    public void GoToMenu_LeavesTypingAndEditingToThePage(uint key, bool control, bool shift, bool alt, bool expected) =>
        Assert.Equal(expected, MenuShortcutKeys.GoToMenu(key, control, shift, alt));
}
