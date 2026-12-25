// Copyright (c) Mythetech. Licensed under the MIT License.
#if WINDOWS
using System.Runtime.Versioning;
using Hermes.DataTransfer;
using Hermes.Platforms.Windows;
using Xunit;

namespace Hermes.Tests.Platforms;

[SupportedOSPlatform("windows")]
public sealed class WindowsStatusIconBackendTests
{
    private static readonly byte[] Png = PngEncoder.EncodeRgba(16, 16, Enumerable.Repeat((byte)200, 16 * 16 * 4).ToArray());

    [Fact]
    public void Tooltip_SetBeforeShow_IsShown()
    {
        using var backend = new WindowsStatusIconBackend();

        backend.SetTooltip("Pokedex");

        Assert.Equal("Pokedex", ShownTooltip(backend));
    }

    [Fact]
    public void Tooltip_LongerThanWindowsAllows_IsCut()
    {
        using var backend = new WindowsStatusIconBackend();

        backend.SetTooltip(new string('x', 200));

        Assert.Equal(new string('x', 127), ShownTooltip(backend));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Icon_SetBeforeShow_IsShown(bool asIco)
    {
        using var backend = new WindowsStatusIconBackend();
        var defaultIcon = backend.CreateShowData().hIcon;

        backend.SetIconFromStream(new MemoryStream(asIco ? WrapInIco(Png) : Png));

        Assert.NotEqual(0, defaultIcon);
        Assert.NotEqual(0, backend.CreateShowData().hIcon);
        Assert.NotEqual(defaultIcon, backend.CreateShowData().hIcon);
    }

    [Fact]
    public void Icon_FromAFileThatIsNotAnImage_KeepsTheLastOne()
    {
        using var backend = new WindowsStatusIconBackend();
        backend.SetIconFromStream(new MemoryStream(Png));
        var icon = backend.CreateShowData().hIcon;

        backend.SetIconFromStream(new MemoryStream([1, 2, 3]));

        Assert.Equal(icon, backend.CreateShowData().hIcon);
    }

    private static string ShownTooltip(WindowsStatusIconBackend backend)
    {
        var data = backend.CreateShowData();
        return new string(data.szTip).TrimEnd('\0');
    }

    private static byte[] WrapInIco(byte[] png)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write((byte)16);
        writer.Write((byte)16);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(png.Length);
        writer.Write(22);
        writer.Write(png);
        return stream.ToArray();
    }
}
#endif
