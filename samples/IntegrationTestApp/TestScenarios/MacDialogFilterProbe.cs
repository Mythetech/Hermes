// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hermes;
using Hermes.Abstractions;

namespace IntegrationTestApp.TestScenarios;

/// <summary>Asks the macOS file panels which types their filters allow, then cancels them.</summary>
public static unsafe partial class MacDialogFilterProbe
{
    private const string ObjC = "/usr/lib/libobjc.dylib";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private static readonly List<string> Allowed = [];
    private static int _panels;

    /// <summary>Null when each Open panel allows the files its filters name, and a Save panel still allows any name.</summary>
    public static Task<string?> RunAsync(HermesWindow window)
    {
        var text = new DialogFilter("Text", ["*.txt"]);
        var everyFile = new DialogFilter("All files", ["*.*"]);

        window.Invoke(() =>
        {
            var dialogs = window.Dialogs;
            Inspect(() => dialogs.ShowOpenFile("Filter probe", null, false, [new DialogFilter("Plugins", ["*.dll", ".zip", "*.tar.gz", "png"])]));
            Inspect(() => dialogs.ShowOpenFile("Filter probe", null, false, [text, everyFile]));
            Inspect(() => dialogs.ShowOpenFile("Filter probe", null, false, [new DialogFilter("All files", ["*"])]));
            Inspect(() => dialogs.ShowSaveFile("Filter probe", null, [text, everyFile], null));
            Inspect(() => dialogs.ShowSaveFile("Filter probe", null, [text], null));
        });

        var allowed = string.Join(", ", Allowed);
        const string expected = "open:dll zip gz png, open:every file, open:every file, save:every file, save:every file";
        return Task.FromResult(allowed == expected ? null : $"the panels allow '{allowed}', expected '{expected}'");
    }

    // The panel blocks its caller, so a timer that also fires during a modal session looks at it.
    private static void Inspect(Action showPanel)
    {
        _panels++;
        var timer = CFRunLoopTimerCreate(0, CFAbsoluteTimeGetCurrent() + 1, 0.5, 0, 0, &InspectPanel, 0);
        var commonModes = Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(CoreFoundation), "kCFRunLoopCommonModes"));
        CFRunLoopAddTimer(CFRunLoopGetMain(), timer, commonModes);
        showPanel();
        CFRunLoopTimerInvalidate(timer);
        CFRelease(timer);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void InspectPanel(nint timer, nint info)
    {
        var panel = Send(Send(objc_getClass("NSApplication"), "sharedApplication"), "modalWindow");
        if (panel == 0)
            return;

        if (Allowed.Count < _panels)
            Allowed.Add(Describe(panel));

        // Sent again on the next tick if the panel was not ready for it.
        Send(panel, "cancel:", 0);
    }

    private static string Describe(nint panel)
    {
        var kind = IsKind(panel, "NSOpenPanel") ? "open" : "save";
        var types = Send(panel, "allowedContentTypes");
        var extensions = Enumerable.Range(0, (int)Send(types, "count"))
            .Select(index => Marshal.PtrToStringUTF8(Send(Send(Send(types, "objectAtIndex:", index), "preferredFilenameExtension"), "UTF8String")) ?? "?")
            .ToArray();
        return $"{kind}:{(extensions.Length == 0 ? "every file" : string.Join(' ', extensions))}";
    }

    private static bool IsKind(nint instance, string className) =>
        (byte)Send(instance, "isKindOfClass:", objc_getClass(className)) != 0;

    private static nint Send(nint receiver, string selector) => objc_msgSend(receiver, sel_registerName(selector));

    private static nint Send(nint receiver, string selector, nint argument) => objc_msgSend(receiver, sel_registerName(selector), argument);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint sel_registerName(string name);

    [LibraryImport(ObjC)]
    private static partial nint objc_msgSend(nint receiver, nint selector);

    [LibraryImport(ObjC)]
    private static partial nint objc_msgSend(nint receiver, nint selector, nint argument);

    [LibraryImport(CoreFoundation)]
    private static partial double CFAbsoluteTimeGetCurrent();

    [LibraryImport(CoreFoundation)]
    private static partial nint CFRunLoopGetMain();

    [LibraryImport(CoreFoundation)]
    private static partial nint CFRunLoopTimerCreate(
        nint allocator, double fireDate, double interval, nuint flags, nint order,
        delegate* unmanaged[Cdecl]<nint, nint, void> callout, nint context);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRunLoopAddTimer(nint runLoop, nint timer, nint mode);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRunLoopTimerInvalidate(nint timer);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRelease(nint value);
}
