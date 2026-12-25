// Copyright (c) Mythetech. Licensed under the MIT License.
using Hermes.Platforms;
using Xunit;

namespace Hermes.Tests.Platforms;

public sealed class PageMenuShortcutsTests
{
    private readonly PageMenuShortcuts _shortcuts = new();

    public PageMenuShortcutsTests()
    {
        _shortcuts.Add("File", "save", "Ctrl+S");
        _shortcuts.Add("File/Recent", "one", "Ctrl+1");
        _shortcuts.Add("Files", "find", "Ctrl+F");
        _shortcuts.Add("File", "plain", null);
    }

    [Fact]
    public void ChangedShortcut_ReplacesTheOldKey()
    {
        _shortcuts.SetAccelerator("save", "Ctrl+B");

        Assert.Equal("""{"ctrl+1":"one","ctrl+f":"find","ctrl+b":"save"}""", _shortcuts.ToJson());
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void ClearedShortcut_LeavesNoKey(string? accelerator)
    {
        _shortcuts.SetAccelerator("save", accelerator);

        Assert.Equal("""{"ctrl+1":"one","ctrl+f":"find"}""", _shortcuts.ToJson());
        Assert.False(_shortcuts.CanRun("save"));
    }

    [Fact]
    public void DisabledItem_HasNoKeyUntilItIsEnabled()
    {
        _shortcuts.SetEnabled("save", false);

        Assert.Equal("""{"ctrl+1":"one","ctrl+f":"find"}""", _shortcuts.ToJson());
        Assert.False(_shortcuts.CanRun("save"));

        _shortcuts.SetEnabled("save", true);

        Assert.Equal("""{"ctrl+s":"save","ctrl+1":"one","ctrl+f":"find"}""", _shortcuts.ToJson());
        Assert.True(_shortcuts.CanRun("save"));
    }

    [Fact]
    public void DisabledItem_GivenAShortcut_StaysWithoutAKey()
    {
        _shortcuts.SetEnabled("plain", false);
        _shortcuts.SetAccelerator("plain", "Ctrl+P");

        Assert.False(_shortcuts.CanRun("plain"));
        Assert.DoesNotContain("ctrl+p", _shortcuts.ToJson());
    }

    [Fact]
    public void RemovedItem_LeavesItsKeyToAnother()
    {
        _shortcuts.Add("File", "save-all", "Ctrl+S");
        Assert.Contains("\"ctrl+s\":\"save-all\"", _shortcuts.ToJson());

        _shortcuts.Remove("save-all");

        Assert.Contains("\"ctrl+s\":\"save\"", _shortcuts.ToJson());
        Assert.False(_shortcuts.CanRun("save-all"));
    }

    [Fact]
    public void ItemsWithTheSameId_EachHaveTheirShortcut()
    {
        _shortcuts.Add("Files", "find", "F3");
        Assert.Contains("""
            "ctrl+f":"find","f3":"find"
            """, _shortcuts.ToJson());

        _shortcuts.SetEnabled("find", false);
        Assert.False(_shortcuts.CanRun("find"));
    }

    [Fact]
    public void RemovedMenu_TakesTheKeysOfItsItemsAndSubmenus()
    {
        _shortcuts.RemoveMenu("File");

        Assert.Equal("""{"ctrl+f":"find"}""", _shortcuts.ToJson());
    }

    [Theory]
    [InlineData("Ctrl+Shift+Alt+S", "ctrl+alt+shift+s")]
    [InlineData("Ctrl++", "ctrl++")]
    [InlineData("Return", "enter")]
    [InlineData("Esc", "escape")]
    [InlineData("Del", "delete")]
    [InlineData("F5", "f5")]
    public void Keys_AreNamedAsThePageNamesThem(string accelerator, string keys)
    {
        _shortcuts.RemoveMenu("File");
        _shortcuts.RemoveMenu("Files");
        _shortcuts.Add("Edit", "item", accelerator);

        Assert.Equal($$"""{"{{keys}}":"item"}""", _shortcuts.ToJson());
    }

    [Theory]
    [InlineData("Win+S")]
    [InlineData("Ctrl")]
    public void ShortcutThePageCannotRecognize_HasNoKey(string accelerator)
    {
        _shortcuts.SetAccelerator("save", accelerator);

        Assert.False(_shortcuts.CanRun("save"));
    }
}
