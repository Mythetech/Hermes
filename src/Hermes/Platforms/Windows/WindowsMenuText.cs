// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Hermes.Platforms.Windows;

[SupportedOSPlatform("windows")]
internal static class WindowsMenuText
{
    // ModifyMenu would also enable and uncheck the item.
    public static unsafe void Set(HMENU menu, uint itemId, string text)
    {
        fixed (char* chars = text)
        {
            var info = new MENUITEMINFOW
            {
                cbSize = (uint)Marshal.SizeOf<MENUITEMINFOW>(),
                fMask = MENU_ITEM_MASK.MIIM_STRING,
                dwTypeData = chars
            };
            PInvoke.SetMenuItemInfo(menu, itemId, false, in info);
        }
    }
}
